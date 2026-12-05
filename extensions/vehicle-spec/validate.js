// Validators. Each returns { ok, errors: [{ path, message }] } (the shape vehicle/schema3.js and the loaders expect).
// Two layers: the JSON Schemas (structure, ranges, enums) and semantic checks the schema language cannot say (cross
// references, unit-length vectors, monotone damage curves, traceable seats).
import { createSchemaValidator } from './json-schema.js';
import { SCHEMAS } from './schemas.js';
import { CLASSES, COMPONENT_SETS, MODIFIERS } from './data.js';
import { resolveUpgrades } from './evaluate.js';
import { classInfo, componentsFor, findComponent, parseComponentKey } from './components.js';

const validator = createSchemaValidator(SCHEMAS);
export const SCHEMA_IDS = Object.freeze({
  classes: 'gamesystems:vehicle/classes.v1', platform: 'gamesystems:vehicle/platform.v1', vehicle: 'gamesystems:vehicle/vehicle.v3',
  seats: 'gamesystems:vehicle/seats.v1', components: 'gamesystems:vehicle/components.v1', modifiers: 'gamesystems:vehicle/modifiers.v1',
  build: 'gamesystems:vehicle/build.v1', dynamics: 'gamesystems:vehicle/dynamics.v1', common: 'gamesystems:vehicle/common.v1',
});
export const schemaFor = kind => validator.schema(SCHEMA_IDS[kind]);

const result = errors => ({ ok: errors.length === 0, errors });
const fail = (errors, path, message) => errors.push({ path, message });
const len = v => Math.hypot(...v);
const near = (a, b, eps) => Math.abs(a - b) <= eps;
const FUEL_ENGINES = new Set(['ice', 'diesel', 'piston_aero', 'outboard', 'turbine', 'inboard', 'hybrid']);
const BATTERY_ENGINES = new Set(['electric', 'hybrid']);

/** JSON Schema check only. kind: classes | platform | vehicle | seats | components | modifiers | build. */
export function validateSchema(kind, data) {
  if (!SCHEMA_IDS[kind]) throw new RangeError(`Unknown schema kind "${kind}"`);
  return validator.validate(SCHEMA_IDS[kind], data);
}

const DYNAMICS_DEFS = [...new Set(Object.values(CLASSES.classes).map(c => c.dynamicsDef))];
const dynamicsProbe = createSchemaValidator([...SCHEMAS, ...DYNAMICS_DEFS.map(def => ({ $id: `gamesystems:vehicle/dynamics-probe/${def}`, $ref: `${SCHEMA_IDS.dynamics}#/$defs/${def}` }))]);

/** Validate the dynamics block of a class against its key set (the keys of the class's createXDynamics tuning). */
export function validateDynamics(cls, dynamics) {
  return dynamicsProbe.validate(`gamesystems:vehicle/dynamics-probe/${classInfo(cls).dynamicsDef}`, dynamics);
}

function walkRanges(value, path, errors) {
  if (Array.isArray(value)) { value.forEach((v, i) => walkRanges(v, `${path}/${i}`, errors)); return; }
  if (value === null || typeof value !== 'object') return;
  const keys = Object.keys(value);
  if (keys.length === 2 && keys.includes('min') && keys.includes('max')) {
    const { min, max } = value;
    if (typeof min === 'number' && typeof max === 'number' && min > max) fail(errors, path, 'min is greater than max');
    if (Array.isArray(min) && Array.isArray(max) && min.length === max.length && min.some((m, i) => m > max[i])) fail(errors, path, 'min is greater than max on an axis');
  }
  for (const [k, v] of Object.entries(value)) walkRanges(v, `${path}/${k}`, errors);
}

/** Increasing x, finite numbers; used by every curve in the specs. */
export function checkCurve(points, path, errors, { domain = null } = {}) {
  for (let i = 1; i < points.length; i++) if (!(points[i][0] > points[i - 1][0])) fail(errors, `${path}/${i}`, 'curve x must be strictly increasing');
  if (domain && (points[0][0] < domain[0] || points[points.length - 1][0] > domain[1])) fail(errors, path, `curve x must stay in [${domain[0]}, ${domain[1]}]`);
}

// ------------------------------------------------------------------ classes, components, modifiers
export function validateClasses(data = CLASSES) {
  const r = validateSchema('classes', data);
  const errors = [...r.errors];
  if (!r.ok) return result(errors);
  for (const [id, c] of Object.entries(data.classes)) {
    const at = `/classes/${id}`;
    for (const set of c.componentSets) if (!(set in COMPONENT_SETS)) fail(errors, `${at}/componentSets`, `unknown component set "${set}"`);
    for (const pose of c.seatPoses) if (!data.poses.includes(pose)) fail(errors, `${at}/seatPoses`, `unknown pose "${pose}"`);
    if (c.fidelity.f1MaxM >= c.fidelity.f3MinM) fail(errors, `${at}/fidelity`, 'f1MaxM must be below f3MinM');
    const lods = [c.lodTriangles.lod0, c.lodTriangles.lod1, c.lodTriangles.lod2];
    if (lods.some(v => v === null) && !lods.every(v => v === null)) fail(errors, `${at}/lodTriangles`, 'budgets are either all set or all null (set at the class hero model)');
    else if (lods[0] !== null && (lods[0] <= lods[1] || lods[1] <= lods[2])) fail(errors, `${at}/lodTriangles`, 'lod triangle budgets must decrease');
    if (!c.ownable && c.garageSlotKinds.length) fail(errors, `${at}/garageSlotKinds`, 'a class that is not ownable has no garage slots');
    if (c.ownable && !c.garageSlotKinds.length) fail(errors, `${at}/garageSlotKinds`, 'an ownable class needs a garage slot kind');
    if (!MODIFIERS[id]) fail(errors, at, 'no modifier table');
    else if (new Set(Object.keys(MODIFIERS[id].upgrades)).size !== c.upgradeCategories.length || c.upgradeCategories.some(k => !(k in MODIFIERS[id].upgrades)))
      fail(errors, `${at}/upgradeCategories`, 'must list exactly the upgrade categories of the modifier table');
  }
  return result(errors);
}
export function validateComponentSet(data) {
  const r = validateSchema('components', data);
  const errors = [...r.errors];
  if (!r.ok) return result(errors);
  const ids = new Set();
  data.components.forEach((c, i) => {
    const at = `/components/${i}`;
    if (ids.has(c.id)) fail(errors, `${at}/id`, `duplicate component id ${c.id}`);
    ids.add(c.id);
    for (let s = 1; s < c.stages.length; s++) if (!(c.stages[s].from > c.stages[s - 1].from)) fail(errors, `${at}/stages/${s}`, 'stage thresholds must increase');
    if (c.stages[0].from !== 0) fail(errors, `${at}/stages/0`, 'the first stage starts at 0');
  });
  return result(errors);
}

/** Cross-checks one class's modifier table against its component sets and class entry. */
export function validateModifiers(data) {
  const r = validateSchema('modifiers', data);
  const errors = [...r.errors];
  if (!r.ok) return result(errors);
  const cls = data.class;
  const comps = new Map(componentsFor(cls).map(c => [c.id, c]));
  const entry = classInfo(cls);
  for (const [name, p] of Object.entries(data.params)) {
    if (p.min > p.max) fail(errors, `/params/${name}`, 'min is greater than max');
    if (p.base.source === 'virtual' && (p.base.default < p.min || p.base.default > p.max)) fail(errors, `/params/${name}/base/default`, 'default is outside [min, max]');
  }
  const seen = new Set();
  const used = new Set();
  data.damage.forEach((m, i) => {
    const at = `/damage/${i}`;
    if (seen.has(m.id)) fail(errors, `${at}/id`, `duplicate modifier id ${m.id}`);
    seen.add(m.id);
    if (!(m.param in data.params)) fail(errors, `${at}/param`, `unknown parameter ${m.param}`);
    if (!!m.component === !!m.state) fail(errors, at, 'needs exactly one of component and state');
    const component = m.component ? comps.get(m.component) : null;
    if (m.component && !component) fail(errors, `${at}/component`, `component ${m.component} is not a component of ${cls}`);
    if (component) used.add(component.id);
    if (m.signedBy && !(component?.signed)) fail(errors, `${at}/signedBy`, 'only a signed component can drive a signed modifier');
    checkCurve(m.curve, `${at}/curve`, errors, { domain: [0, 1] });
    const y0 = m.curve[0][1];
    if (m.curve[0][0] !== 0) fail(errors, `${at}/curve`, 'a damage curve starts at x = 0');
    else if (m.op === 'mul' ? y0 !== 1 : y0 !== 0) fail(errors, `${at}/curve`, `must be the identity at damage 0 (${m.op === 'mul' ? 1 : 0}), starts at ${y0}`);
    for (let k = 1; k < m.curve.length; k++) {
      const d = m.curve[k][1] - m.curve[k - 1][1];
      if (m.worse === 'down' ? d > 1e-12 : d < -1e-12) fail(errors, `${at}/curve/${k}`, `not monotone: ${m.worse === 'down' ? 'must not rise' : 'must not fall'} as damage grows`);
    }
    if (m.op === 'mul' && m.curve.some(p => p[1] < 0)) fail(errors, `${at}/curve`, 'a mul curve cannot be negative');
  });
  for (const c of comps.values()) {
    if (c.effect === 'parameters' && !used.has(c.id) && !c.derived) fail(errors, '/damage', `component ${c.id} has no damage modifier (mark it effect:"visual" or "structural" if it only changes looks or attachment)`);
    if (c.derived && !used.has(c.id)) fail(errors, '/damage', `derived component ${c.id} has no damage modifier`);
  }
  if (new Set(Object.keys(data.upgrades)).size !== entry.upgradeCategories.length || entry.upgradeCategories.some(k => !(k in data.upgrades)))
    fail(errors, '/upgrades', `must hold exactly the class upgrade categories: ${entry.upgradeCategories.join(', ')}`);
  const upMods = [];
  for (const [cat, def] of Object.entries(data.upgrades)) {
    const items = def.kind === 'levels' ? def.levels : def.kind === 'variants' ? Object.values(def.variants) : [];
    for (const it of items) upMods.push([`/upgrades/${cat}`, ...it.modifiers]);
    if (def.kind === 'continuous') for (const [name, ctl] of Object.entries(def.controls)) {
      if (ctl.range.min > ctl.range.max) fail(errors, `/upgrades/${cat}/controls/${name}/range`, 'min is greater than max');
      upMods.push([`/upgrades/${cat}/controls/${name}`, ...ctl.modifiers]);
    }
    if (def.kind === 'levels') def.levels.forEach((l, i) => { if (i && l.price < def.levels[i - 1].price) fail(errors, `/upgrades/${cat}/levels/${i}/price`, 'a higher level costs at least as much as the one below'); });
  }
  for (const [at, ...mods] of upMods) for (const m of mods) {
    if (!(m.param in data.params)) fail(errors, at, `upgrade modifier targets unknown parameter ${m.param}`);
    if (m.op === 'mul' && typeof m.value === 'number' && m.value <= 0) fail(errors, at, 'a mul upgrade must be above 0');
    if (m.value === undefined && m.perUnit === undefined) fail(errors, at, 'a modifier needs value or perUnit');
  }
  data.environment.forEach((m, i) => {
    if (!(m.param in data.params)) fail(errors, `/environment/${i}/param`, `unknown parameter ${m.param}`);
    checkCurve(m.curve, `/environment/${i}/curve`, errors);
  });
  return result(errors);
}

// ------------------------------------------------------------------ platform
export function validatePlatform(p) {
  const r = validateSchema('platform', p);
  const errors = [...r.errors];
  if (!r.ok) return result(errors);
  const cls = classInfo(p.class);
  walkRanges(p, '', errors);
  for (const hp of cls.requiredHardPoints) if (!(hp in p.hardPoints)) fail(errors, '/hardPoints', `missing hard point "${hp}" required for class ${p.class}`);
  for (const z of cls.defaultZones) if (!p.zones.includes(z)) fail(errors, '/zones', `missing zone "${z}" required for class ${p.class}`);
  for (const [i, z] of p.structure.crumpleZones.entries()) if (!p.zones.includes(z.zone)) fail(errors, `/structure/crumpleZones/${i}/zone`, `unknown zone "${z.zone}"`);
  if (p.dynamics.model !== cls.dynamicsDef) fail(errors, '/dynamics/model', `class ${p.class} uses the "${cls.dynamicsDef}" dynamics, not "${p.dynamics.model}"`);

  const labels = (p.wheels ?? []).map(w => w.label);
  if (new Set(labels).size !== labels.length) fail(errors, '/wheels', 'wheel labels must be unique');
  if (cls.wheelLabelsFrom === 'none') { if (labels.length) fail(errors, '/wheels', `class ${p.class} has no road wheels`); }
  else if (labels.length !== cls.wheelLabels.length || cls.wheelLabels.some(l => !labels.includes(l))) fail(errors, '/wheels', `class ${p.class} needs wheels ${cls.wheelLabels.join(', ')}`);

  const mounts = p.structure.mounts ?? {};
  const seatIds = new Set();
  p.seats.forEach((s, i) => {
    if (seatIds.has(s.id)) fail(errors, `/seats/${i}/id`, `duplicate seat id ${s.id}`);
    seatIds.add(s.id);
    if (!cls.seatPoses.includes(s.pose)) fail(errors, `/seats/${i}/pose`, `pose "${s.pose}" is not allowed in class ${p.class} (${cls.seatPoses.join(', ')})`);
    if (s.door && !(s.door in mounts)) fail(errors, `/seats/${i}/door`, `door mount "${s.door}" is not in structure.mounts`);
  });
  if (!p.seats.some(s => ['driver', 'pilot', 'rider'].includes(s.role))) fail(errors, '/seats', 'needs a controlling seat (role driver, pilot or rider)');
  const slotIds = new Set();
  p.slots.forEach((s, i) => {
    if (slotIds.has(s.id)) fail(errors, `/slots/${i}/id`, `duplicate slot id ${s.id}`);
    slotIds.add(s.id);
    if (!(s.mount in mounts)) fail(errors, `/slots/${i}/mount`, `mount "${s.mount}" is not in structure.mounts`);
  });
  const lampIds = p.lamps.map(l => l.id);
  if (new Set(lampIds).size !== lampIds.length) fail(errors, '/lamps', 'lamp ids must be unique');
  if (p.standingZones?.length && !cls.seatPoses.includes('stand')) fail(errors, '/standingZones', `class ${p.class} has no standing pose`);
  const fuel = FUEL_ENGINES.has(p.systems.engine.kind);
  if (fuel && !p.systems.fuelTank) fail(errors, '/systems/fuelTank', `a ${p.systems.engine.kind} engine needs a fuel tank`);
  if (BATTERY_ENGINES.has(p.systems.engine.kind) && !p.systems.battery) fail(errors, '/systems/battery', `a ${p.systems.engine.kind} engine needs a battery`);
  for (const [name, mount] of Object.entries(mounts)) {
    if (mount.hingeRange) for (const [i, axis] of mount.hingeRange.axes.entries()) if (!near(len(axis), 1, 1e-3)) fail(errors, `/structure/mounts/${name}/hingeRange/axes/${i}`, 'axis must be a unit vector');
  }

  const pkg = p.package;
  if (p.class === 'boat') {
    const share = pkg.hullSections.reduce((s, h) => s + h.volumeShare, 0);
    if (!near(share, 1, 0.01)) fail(errors, '/package/hullSections', `volume shares add up to ${share.toFixed(3)}, not 1`);
    const ids = pkg.hullSections.map(h => h.id);
    if (new Set(ids).size !== ids.length) fail(errors, '/package/hullSections', 'hull section ids must be unique');
  }
  if (p.class === 'plane') {
    const kinds = pkg.controlSurfaces.map(c => c.kind);
    for (const need of ['aileron', 'elevator', 'rudder']) if (!kinds.includes(need)) fail(errors, '/package/controlSurfaces', `needs a ${need}`);
    if (!pkg.gear.some(g => g.kind === 'nose' || g.kind === 'tail')) fail(errors, '/package/gear', 'needs a nose or tail wheel');
  }
  if (p.class === 'bus') {
    if (!pkg.doorSets.some(d => d.side === 'right')) fail(errors, '/package/doorSets', 'needs a kerb-side (right) door set');
    if (!p.standingZones?.length) fail(errors, '/standingZones', 'a bus has standing room');
    if (pkg.articulation && pkg.axles.length < 3) fail(errors, '/package/axles', 'an articulated bus has at least three axles');
    if (!p.systems.brakes.kind.startsWith('air')) fail(errors, '/systems/brakes/kind', 'a bus has air brakes');
  }
  if (p.class === 'rail') {
    const ends = pkg.couplers.map(c => c.end);
    if (!(ends.includes('front') && ends.includes('rear'))) fail(errors, '/package/couplers', 'needs a front and a rear coupler');
    for (const side of ['left', 'right']) if (!pkg.doors.some(d => d.side === side)) fail(errors, '/package/doors', `needs a door on the ${side}`);
    if (!p.standingZones?.length) fail(errors, '/standingZones', 'a rail car has standing room');
    if (!p.seats.some(s => s.pose === 'cab_driver')) fail(errors, '/seats', 'needs a driver cab seat');
    if (pkg.consist.minCars > pkg.consist.maxCars) fail(errors, '/package/consist', 'minCars is greater than maxCars');
    const bogieIds = pkg.bogies.map(b => b.id);
    if (new Set(bogieIds).size !== bogieIds.length) fail(errors, '/package/bogies', 'bogie ids must be unique');
  }
  return result(errors);
}

// ------------------------------------------------------------------ vehicle definition
/**
 * Validate a vehicle definition (schema 1, 2 or 3). With `platform`, schema 3 files are cross-checked against it. With `seats`,
 * the seats file is validated too, and its doors are looked up in the vehicle's parts.
 */
export function validateVehicleDefinition(raw, seats = null, { platform = null } = {}) {
  const r = validateSchema('vehicle', raw);
  const errors = [...r.errors];
  if (!r.ok) return result(errors);
  const parts = raw.parts ?? {};
  for (const [id, part] of Object.entries(parts)) {
    if (part.axis && !near(len(part.axis), 1, 1e-3)) fail(errors, `/parts/${id}/axis`, 'axis must be a unit vector');
    if (part.joint?.axis && !near(len(part.joint.axis), 1, 1e-3)) fail(errors, `/parts/${id}/joint/axis`, 'axis must be a unit vector');
    if (part.joint?.limits && part.joint.limits[0] > part.joint.limits[1]) fail(errors, `/parts/${id}/joint/limits`, 'min is greater than max');
  }
  if (raw.schema === 3) {
    const cls = classInfo(raw.class);
    if (raw.wheels) {
      const labels = raw.wheels.map(w => w.label);
      if (cls.wheelLabelsFrom === 'none' && labels.length) fail(errors, '/wheels', `class ${raw.class} has no road wheels`);
      for (const [i, w] of raw.wheels.entries()) {
        if (w.wheelNode !== `Wheel_${w.label}` || w.tireNode !== `Tire_${w.label}` || (w.steerNode !== undefined && w.steerNode !== `Steer_${w.label}`))
          fail(errors, `/wheels/${i}`, `nodes must be Steer_${w.label}, Wheel_${w.label} and Tire_${w.label}`);
      }
      if (cls.wheelLabelsFrom === 'platform' && cls.wheelLabels.some(l => !labels.includes(l))) fail(errors, '/wheels', `class ${raw.class} needs wheels ${cls.wheelLabels.join(', ')}`);
    } else if (cls.wheelLabelsFrom === 'platform') fail(errors, '/wheels', `class ${raw.class} needs a wheels list`);
    const known = new Set(componentsFor(raw.class).map(c => c.id));
    for (const [id, part] of Object.entries(parts)) if (part.component && !known.has(part.component)) fail(errors, `/parts/${id}/component`, `"${part.component}" is not a component of class ${raw.class}`);
    for (const id of raw.components?.disabled ?? []) if (!known.has(id)) fail(errors, '/components/disabled', `"${id}" is not a component of class ${raw.class}`);
    for (const [name] of Object.entries(raw.deltas ?? {})) if (!(name in MODIFIERS[raw.class].params)) fail(errors, `/deltas/${name}`, `not a parameter of class ${raw.class}`);
    const slotIds = new Set();
    (raw.slots ?? []).forEach((s, i) => {
      if (slotIds.has(s.id)) fail(errors, `/slots/${i}/id`, `duplicate slot id ${s.id}`);
      slotIds.add(s.id);
      if (!s.variants.some(v => v.id === s.default)) fail(errors, `/slots/${i}/default`, `default "${s.default}" is not one of the variants`);
    });
    for (const [id, part] of Object.entries(parts)) if (part.slot && !slotIds.has(part.slot) && raw.slots) fail(errors, `/parts/${id}/slot`, `slot "${part.slot}" is not declared in slots`);
    if (platform) {
      if (platform.class !== raw.class) fail(errors, '/class', `platform ${platform.id} is class ${platform.class}`);
      if (platform.id !== raw.platform) fail(errors, '/platform', `platform id is ${platform.id}`);
      for (const [id, part] of Object.entries(parts)) {
        if (part.zone && !platform.zones.includes(part.zone)) fail(errors, `/parts/${id}/zone`, `zone "${part.zone}" is not in the platform`);
        if (part.slot && !platform.slots.some(s => s.id === part.slot)) fail(errors, `/parts/${id}/slot`, `slot "${part.slot}" is not in the platform`);
      }
      (raw.slots ?? []).forEach((s, i) => {
        const ps = platform.slots.find(x => x.id === s.id);
        if (!ps) fail(errors, `/slots/${i}/id`, `slot "${s.id}" is not in the platform`);
        else if (ps.mount !== s.mount || ps.kind !== s.kind) fail(errors, `/slots/${i}`, `must match the platform slot (kind ${ps.kind}, mount ${ps.mount})`);
      });
      const base = platform.dynamics.base;
      for (const key of Object.keys(raw.dynamics)) if (!(key in base) && classInfo(raw.class)) { /* the vehicle may add keys the platform does not set */ }
      const compSet = new Set(componentsFor(raw.class, platform).map(c => c.id));
      for (const [id, part] of Object.entries(parts)) if (part.component && known.has(part.component) && !compSet.has(part.component)) fail(errors, `/parts/${id}/component`, `the platform has no ${componentsFor(raw.class).find(c => c.id === part.component).requires}`);
    }
  }
  if (seats) {
    const sr = validateSeats(seats, { vehicle: raw, platform });
    errors.push(...sr.errors.map(e => ({ path: `seats${e.path}`, message: e.message })));
  }
  return result(errors);
}

// ------------------------------------------------------------------ seats
export function validateSeats(file, { vehicle = null, platform = null } = {}) {
  const r = validateSchema('seats', file);
  const errors = [...r.errors];
  if (!r.ok) return result(errors);
  const ids = new Set();
  const parts = vehicle?.parts ?? null;
  const cls = vehicle?.schema === 3 ? classInfo(vehicle.class) : platform ? classInfo(platform.class) : null;
  file.seats.forEach((s, i) => {
    const at = `/seats/${i}`;
    if (ids.has(s.id)) fail(errors, `${at}/id`, `duplicate seat id ${s.id}`);
    ids.add(s.id);
    if (!near(len(s.quaternion), 1, 1e-3)) fail(errors, `${at}/quaternion`, 'must be a unit quaternion');
    if (s.hPoint && s.position.some((v, k) => !near(v, s.hPoint[k], 1e-3))) fail(errors, `${at}/hPoint`, 'the seat position is the H-point; hPoint must equal it when given');
    if (s.door && parts && !(s.door in parts)) fail(errors, `${at}/door`, `door "${s.door}" is not a part of the vehicle`);
    if (s.pose && cls && !cls.seatPoses.includes(s.pose)) fail(errors, `${at}/pose`, `pose "${s.pose}" is not allowed in class ${vehicle?.class ?? platform?.class}`);
    for (const [name, target] of Object.entries(s.ik ?? {})) if (target.quaternion && !near(len(target.quaternion), 1, 1e-3)) fail(errors, `${at}/ik/${name}/quaternion`, 'must be a unit quaternion');
    if (s.pose === 'stand' && !s.standingHold) fail(errors, `${at}/standingHold`, 'a standing seat needs a handhold to hold');
    if (s.carjack && ['pilot_heli', 'pilot_plane', 'cab_driver'].includes(s.pose)) fail(errors, `${at}/carjack`, 'a pilot or cab seat cannot be car-jacked');
    if (s.doorSet && platform) {
      const sets = platform.package?.doorSets ?? platform.package?.doors ?? [];
      if (!sets.some(d => d.id === s.doorSet)) fail(errors, `${at}/doorSet`, `door set "${s.doorSet}" is not in the platform`);
    }
  });
  if (platform) {
    for (const ps of platform.seats) {
      const s = file.seats.find(x => x.id === ps.id);
      if (!s) fail(errors, '/seats', `platform seat "${ps.id}" is missing`);
      else {
        if (ps.hPoint.some((v, k) => !near(v, s.position[k], 0.01))) fail(errors, `/seats/${ps.id}/position`, `differs from the platform H-point ${JSON.stringify(ps.hPoint)}`);
        if (s.pose !== ps.pose) fail(errors, `/seats/${ps.id}/pose`, `platform pose is ${ps.pose}`);
      }
    }
    const planned = new Set(platform.seats.map(s => s.id));
    for (const s of file.seats) if (!planned.has(s.id) && s.pose !== 'stand') fail(errors, `/seats/${s.id}`, 'only standing seats may be missing from the platform');
  }
  return result(errors);
}

// ------------------------------------------------------------------ build record
const CAPS = {
  wheeled: ['car', 'motorcycle', 'bicycle', 'plane', 'bus'],
  fuel: ['car', 'motorcycle', 'boat', 'helicopter', 'plane', 'bus'],
};
export function validateBuild(build, { platform = null, vehicle = null } = {}) {
  const r = validateSchema('build', build);
  const errors = [...r.errors];
  if (!r.ok) return result(errors);
  const cls = build.class;
  if (build.wheels && !CAPS.wheeled.includes(cls)) fail(errors, '/wheels', `class ${cls} has no road wheels`);
  if (build.consist && cls !== 'rail') fail(errors, '/consist', 'only a rail build has a consist');
  if (build.condition.fuel && !CAPS.fuel.includes(cls)) fail(errors, '/condition/fuel', `class ${cls} has no fuel tank`);
  if (build.condition.battery && !['bicycle', 'rail', 'car', 'motorcycle', 'bus', 'boat', 'helicopter', 'plane'].includes(cls)) fail(errors, '/condition/battery', 'no battery');
  for (const [key, entry] of Object.entries(build.condition.components)) {
    const { id, instance } = parseComponentKey(key);
    const def = findComponent(cls, id);
    if (!def) { fail(errors, `/condition/components/${key}`, `"${id}" is not a component of class ${cls}`); continue; }
    if (def.scope === 'vehicle' && instance !== null) fail(errors, `/condition/components/${key}`, `${id} is a whole-vehicle component and takes no @instance`);
    if (def.scope !== 'vehicle' && instance === null) fail(errors, `/condition/components/${key}`, `${id} needs an instance ("${id}@<${def.scope.replace('per_', '')}>")`);
    if (typeof entry === 'object' && !def.signed && entry.bias !== undefined) fail(errors, `/condition/components/${key}/bias`, `${id} is not a signed component`);
  }
  const up = Object.keys(build.upgrades ?? {});
  for (const k of up) if (!(k in MODIFIERS[cls].upgrades)) fail(errors, `/upgrades/${k}`, `not an upgrade category of ${cls}`);
  const cats = Object.fromEntries(Object.entries(build.upgrades ?? {}).filter(([k]) => k in MODIFIERS[cls].upgrades));
  for (const e of resolveUpgrades(cls, cats).errors) fail(errors, '/upgrades', e);
  if (platform) {
    if (platform.class !== cls) fail(errors, '/class', `platform ${platform.id} is class ${platform.class}`);
    if (platform.id !== build.platform) fail(errors, '/platform', `platform id is ${platform.id}`);
    for (const slot of Object.keys(build.parts)) if (!platform.slots.some(s => s.id === slot)) fail(errors, `/parts/${slot}`, `slot "${slot}" is not in the platform`);
    if (build.condition.fuel && !platform.systems.fuelTank) fail(errors, '/condition/fuel', 'the platform has no fuel tank');
    if (build.condition.fuel && platform.systems.fuelTank && build.condition.fuel.amountL > platform.systems.fuelTank.capacityL) fail(errors, '/condition/fuel/amountL', `exceeds the ${platform.systems.fuelTank.capacityL} L tank`);
    for (const g of build.condition.detached ?? []) if (!vehicle || !vehicle.parts?.[g]) { if (vehicle) fail(errors, '/condition/detached', `"${g}" is not a part of the vehicle`); }
  }
  if (vehicle) {
    for (const [slot, variant] of Object.entries(build.parts)) {
      const s = vehicle.slots?.find(x => x.id === slot);
      if (!s) fail(errors, `/parts/${slot}`, `slot "${slot}" is not in the vehicle`);
      else if (!s.variants.some(v => v.id === variant)) fail(errors, `/parts/${slot}`, `"${variant}" is not a variant of slot ${slot}`);
    }
    for (const h of build.condition.hanging ?? []) if (!vehicle.parts?.[h]) fail(errors, '/condition/hanging', `"${h}" is not a part of the vehicle`);
    if (build.model !== (vehicle.asset ?? vehicle.id)) fail(errors, '/model', `the vehicle is ${vehicle.asset ?? vehicle.id}`);
  }
  return result(errors);
}

const CLASS_LIST = Object.keys(CLASSES.classes);

/** The traceability file ties every requirement of the direction plan to a field. */
export function validateTraceability(trace) {
  const errors = [];
  if (!trace || !Array.isArray(trace.requirements)) { fail(errors, '', 'needs a requirements list'); return result(errors); }
  const ids = new Set();
  for (const [i, row] of trace.requirements.entries()) {
    if (ids.has(row.id)) fail(errors, `/requirements/${i}/id`, `duplicate requirement ${row.id}`);
    ids.add(row.id);
    for (const cls of CLASS_LIST) {
      const cell = row.classes?.[cls];
      if (cell === undefined) fail(errors, `/requirements/${i}/classes/${cls}`, 'every class needs a field or an explicit n/a with a reason');
      else if (Array.isArray(cell)) {
        if (!cell.length) fail(errors, `/requirements/${i}/classes/${cls}`, 'needs at least one field reference');
        for (const ref of cell) if (typeof ref !== 'string' || !/^[a-z]+:[^\s]+$/.test(ref)) fail(errors, `/requirements/${i}/classes/${cls}`, `bad field reference ${JSON.stringify(ref)}`);
      } else if (cell && typeof cell === 'object' && 'na' in cell) { if (!String(cell.na).trim()) fail(errors, `/requirements/${i}/classes/${cls}`, 'n/a needs a reason'); }
      else fail(errors, `/requirements/${i}/classes/${cls}`, 'must be a list of field references or { na: reason }');
    }
  }
  return result(errors);
}
