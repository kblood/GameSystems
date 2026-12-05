// The build record: `gamesystems.vehicle-build.v1`, the saved unit of an owned vehicle. Plain JSON, no runtime handles.
// It holds what the player chose (paint, livery, parts per slot, wheels, upgrades) and the condition (damage, components,
// glass, detached and hanging parts, dents, scratches, wear, fuel). Garages store it opaquely; the vehicle runtime applies it.
//
// Versioning: every record names its schema ("gamesystems.vehicle-build.v1"). `migrateBuild` walks the chain from any older
// version to CURRENT_BUILD_VERSION and refuses a newer one. Golden fixtures for each step live in examples/builds.
import { classInfo, componentsFor, damageOf, stagesOfCondition } from './components.js';
import { evaluateParams, resolveUpgrades } from './evaluate.js';
import { validateBuild } from './validate.js';

export { validateBuild };
export const BUILD_SCHEMA = 'gamesystems.vehicle-build.v1';
export const CURRENT_BUILD_VERSION = 1;
export const BUILD_EVENTS = Object.freeze({ changed: 'vehicle:build-changed' });
export const FIDELITY_LEVELS = Object.freeze(['F0', 'F1', 'F2', 'F3']);

const clone = value => structuredClone(value);
const ZERO_WEAR = Object.freeze({ dirt: 0, mud: 0, wet: 0, salt: 0 });

/** A fresh build for a model: stock parts, no upgrades, a new vehicle (no damage). */
export function createBuild({ class: cls, model, platform, label, color = '#808080', finish = 'solid', parts = {}, wheels, upgrades = {}, consist } = {}) {
  classInfo(cls);
  const build = {
    schema: BUILD_SCHEMA, class: cls, model, platform, ...(label ? { label } : {}),
    paint: { primary: { color, finish }, secondary: null, wrap: null }, livery: [], parts: clone(parts),
    ...(wheels ? { wheels: clone(wheels) } : {}), upgrades: clone(upgrades), ...(consist ? { consist: clone(consist) } : {}),
    condition: { damage: {}, components: {}, wear: { ...ZERO_WEAR } },
  };
  return build;
}

// -------------------------------------------------------------- migration chain
const versionOf = record => {
  if (record && typeof record.schema === 'string') {
    const m = /^gamesystems\.vehicle-build\.v(\d+)$/.exec(record.schema);
    if (m) return Number(m[1]);
  }
  if (record && record.version === 0) return 0;
  return null;
};

/**
 * Each step turns a version N record into N + 1 and never mutates its input. v0 is the pre-spec garage-prototype shape
 * ({ version: 0, type, modelId, platformId, name, colour, mods, damage: { engine, tyres: { FL: d } }, fuelL }); it is kept so
 * early saves still load.
 */
export const MIGRATIONS = Object.freeze([
  {
    from: 0, to: 1, note: 'prototype garage record -> gamesystems.vehicle-build.v1',
    up(old) {
      const components = {};
      const damage = {};
      if (typeof old.damage?.engine === 'number') { components.engine = old.damage.engine; damage.engine = old.damage.engine; }
      for (const [wheel, d] of Object.entries(old.damage?.tyres ?? {})) components[`tyre@${wheel}`] = d;
      return {
        schema: BUILD_SCHEMA, class: old.type ?? 'car', model: old.modelId, platform: old.platformId ?? old.modelId,
        ...(old.name ? { label: old.name } : {}),
        paint: { primary: { color: old.colour ?? '#808080', finish: 'solid' }, secondary: null, wrap: null }, livery: [],
        parts: {}, upgrades: clone(old.mods ?? {}),
        condition: { damage, components, wear: { ...ZERO_WEAR }, ...(typeof old.fuelL === 'number' ? { fuel: { amountL: old.fuelL } } : {}) },
      };
    },
  },
]);

/**
 * Bring a stored record up to the current version.
 * @returns {{ build: object, from: number, to: number, steps: string[] }}
 * @throws when the record is not a build record or is newer than this code understands
 */
export function migrateBuild(record) {
  let version = versionOf(record);
  if (version === null) throw new TypeError('Not a vehicle build record (no gamesystems.vehicle-build.vN schema)');
  if (version > CURRENT_BUILD_VERSION) throw new RangeError(`Build record version ${version} is newer than this code (${CURRENT_BUILD_VERSION}); update before loading`);
  const from = version;
  let current = clone(record);
  const steps = [];
  while (version < CURRENT_BUILD_VERSION) {
    const step = MIGRATIONS.find(m => m.from === version);
    if (!step) throw new Error(`No migration from build version ${version}`);
    current = step.up(current);
    steps.push(step.note);
    version = step.to;
  }
  return { build: current, from, to: version, steps };
}

// -------------------------------------------------------------- repair / insurance
/**
 * A copy of the build with its damage cleared. `repair: 'full'` clears every component, glass, part loss, dent and scratch and
 * keeps fuel and mileage; `'cosmetic'` clears only dents, scratches, wear and glass. Paint, parts and upgrades never change.
 * This is what an insurance claim, a garage repair and a respray-and-repair do.
 */
export function resetCondition(build, { repair = 'full' } = {}) {
  const next = clone(build);
  const keep = next.condition ?? {};
  const condition = { damage: {}, components: {}, wear: { ...ZERO_WEAR } };
  if (keep.fuel) condition.fuel = keep.fuel;
  if (keep.battery) condition.battery = keep.battery;
  if (keep.odometerM !== undefined) condition.odometerM = keep.odometerM;
  if (repair === 'cosmetic') {
    condition.damage = keep.damage ?? {};
    condition.components = Object.fromEntries(Object.entries(keep.components ?? {}).filter(([key]) => {
      const def = componentsFor(build.class).find(c => c.id === key.split('@')[0]);
      return def && def.effect === 'parameters';
    }));
    condition.detached = keep.detached ?? [];
    condition.hanging = keep.hanging ?? [];
  } else {
    condition.glass = {}; condition.detached = []; condition.hanging = []; condition.dents = []; condition.scratches = [];
  }
  next.condition = condition;
  return next;
}

// -------------------------------------------------------------- preview
/** Instance ids of every scope, from a platform; evaluateParams needs them for wheel, section, surface, gear, bogie, door and coupler params. */
export function instancesOf(platform) {
  const p = platform.package ?? {};
  return {
    wheel: (platform.wheels ?? []).map(w => w.label),
    section: (p.hullSections ?? []).map(h => h.id),
    surface: [...(platform.class === 'plane' ? ['wing_l', 'wing_r'] : []), ...(p.controlSurfaces ?? []).map(c => c.id)],
    gear: (p.gear ?? []).map(g => g.id).concat(platform.class === 'helicopter' ? ['skid_l', 'skid_r'] : []),
    bogie: (p.bogies ?? []).map(b => b.id),
    door: (p.doorSets ?? p.doors ?? []).map(d => d.id),
    coupler: (p.couplers ?? []).map(c => c.end),
    axle: (p.axles ?? []).map(a => a.id),
  };
}

/**
 * What the garage shows for a build: stock parameters with the chosen upgrades, the chosen part variants, the price and mass of the
 * chosen options, and (when the build carries damage) the stage of each damaged component.
 * `vehicle` is the vehicle definition (schema 3), `platform` its platform.
 */
export function previewBuild(build, { vehicle, platform }) {
  const base = { ...(platform.dynamics.base), ...(vehicle.dynamics ?? {}) };
  const instances = instancesOf(platform);
  const common = { base, deltas: vehicle.deltas ?? {}, upgrades: build.upgrades ?? {}, instances };
  const upgrade = resolveUpgrades(build.class, build.upgrades ?? {});
  const parts = {};
  let price = upgrade.price, massKg = upgrade.massKg;
  for (const [slot, variantId] of Object.entries(build.parts ?? {})) {
    const def = vehicle.slots?.find(s => s.id === slot);
    const variant = def?.variants.find(v => v.id === variantId);
    parts[slot] = { variant: variantId, node: variant?.node ?? null, known: !!variant };
    if (variant) { price += variant.price; massKg += variant.massKg; }
  }
  return {
    class: build.class, model: build.model, platform: build.platform, label: build.label ?? null, paint: clone(build.paint), livery: clone(build.livery),
    wheels: build.wheels ? clone(build.wheels) : null, consist: build.consist ? clone(build.consist) : null,
    parts, price, massKg,
    params: evaluateParams(build.class, common),
    currentParams: evaluateParams(build.class, { ...common, damage: build.condition?.components ?? {} }),
    stages: stagesOfCondition(build.class, build.condition?.components ?? {}),
    damaged: Object.values(build.condition?.components ?? {}).some(e => damageOf(e) > 0),
  };
}

// -------------------------------------------------------------- garage API
const NOT_WIRED = name => () => { throw new Error(`vehicles.${name}: no runtime is connected (pass { runtime } to createGarageApi)`); };

/**
 * The surface a garage or a save system calls (direction plan §9a). `builds.*` are pure and always work. `vehicles.*` delegate to a
 * runtime the host provides (the vehicle lane); each runtime method receives plain data:
 *   runtime.spawn(build, { position, quaternion, fidelity }) -> vehicleId
 *   runtime.captureCondition(vehicleId) -> build.condition
 *   runtime.despawn(vehicleId) -> void
 *   runtime.setFidelity(vehicleId, 'F0'..'F3') -> void
 * `vehicles.capture` returns the stored build with the live condition and emits `vehicle:build-changed`.
 */
export function createGarageApi({ runtime = null, emit = () => {}, resolve = () => ({}) } = {}) {
  const live = new Map(); // vehicleId -> build as spawned
  const fire = (id, build, reason) => emit(BUILD_EVENTS.changed, { id, build: clone(build), reason });
  return {
    builds: {
      create: createBuild,
      validate: (build, ctx) => validateBuild(build, ctx ?? resolve(build)),
      migrate: migrateBuild,
      preview: (build, ctx) => previewBuild(build, ctx ?? resolve(build)),
      resetCondition,
    },
    vehicles: {
      spawn(build, options = {}) {
        const { build: current } = migrateBuild(build);
        const check = validateBuild(current, resolve(current));
        if (!check.ok) throw new Error(`Cannot spawn: ${check.errors.slice(0, 3).map(e => `${e.path} ${e.message}`).join('; ')}`);
        if (options.fidelity !== undefined && !FIDELITY_LEVELS.includes(options.fidelity)) throw new RangeError(`fidelity must be one of ${FIDELITY_LEVELS.join(', ')}`);
        const id = (runtime?.spawn ?? NOT_WIRED('spawn'))(clone(current), options);
        live.set(id, clone(current));
        return id;
      },
      capture(id) {
        const stored = live.get(id);
        if (!stored) throw new RangeError(`Unknown vehicle ${id}`);
        const condition = (runtime?.captureCondition ?? NOT_WIRED('capture'))(id);
        const build = { ...clone(stored), condition: clone(condition) };
        const check = validateBuild(build, resolve(build));
        if (!check.ok) throw new Error(`Captured condition is not valid: ${check.errors.slice(0, 3).map(e => `${e.path} ${e.message}`).join('; ')}`);
        live.set(id, build);
        fire(id, build, 'capture');
        return clone(build);
      },
      despawn(id) { (runtime?.despawn ?? NOT_WIRED('despawn'))(id); live.delete(id); },
      setFidelity(id, level) {
        if (!FIDELITY_LEVELS.includes(level)) throw new RangeError(`fidelity must be one of ${FIDELITY_LEVELS.join(', ')}`);
        (runtime?.setFidelity ?? NOT_WIRED('setFidelity'))(id, level);
      },
    },
    /** Tell listeners a stored build changed outside a capture (paint, upgrade, repair). */
    notifyChanged: (id, build, reason) => fire(id, build, reason),
  };
}
