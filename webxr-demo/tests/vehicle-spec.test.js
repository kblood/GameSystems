import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { resolve, dirname } from 'node:path';
import * as spec from '../../extensions/vehicle-spec/index.js';
import { buildModules } from '../../extensions/vehicle-spec/tools/build-modules.mjs';
import { unresolvedRefs, refResolves } from '../../extensions/vehicle-spec/traceability.js';
import { enginePowerScale } from '../../extensions/vehicle-damage/index.js';
import { ASTER_DYNAMICS } from '../../extensions/vehicle/dynamics-tuning.js';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const read = path => JSON.parse(readFileSync(resolve(root, path), 'utf8'));
const { CLASS_IDS, CLASSES, MODIFIERS } = spec;

/** class -> [platform file, example name]. */
const EXAMPLES = { car: ['p1', 'p1_coupe'], motorcycle: ['m1', 'm1_roadster'], bicycle: ['b1', 'b1_city'], boat: ['s1', 's1_skiff'], helicopter: ['h1', 'h1_utility'], plane: ['a1', 'a1_trainer'], bus: ['t1', 't1_citybus'], rail: ['r1', 'r1_metro'] };
const load = cls => {
  const [platformId, name] = EXAMPLES[cls];
  return { platform: read(`platforms/${platformId}.platform.json`), vehicle: read(`extensions/vehicle-spec/examples/${cls}/${name}.vehicle.json`), seats: read(`extensions/vehicle-spec/examples/${cls}/${name}.seats.json`), build: read(`extensions/vehicle-spec/examples/${cls}/${name}.build.json`) };
};
const assertOk = (result, label) => assert.ok(result.ok, `${label}: ${JSON.stringify(result.errors?.slice(0, 4))}`);

test('there are eight classes and an example for each', () => {
  assert.deepEqual([...CLASS_IDS].sort(), Object.keys(EXAMPLES).sort());
  assert.equal(Object.keys(spec).length > 50, true);
});

test('generated schemas.js and data.js are in sync with their sources', () => {
  const generated = buildModules();
  for (const [file, text] of Object.entries(generated)) assert.equal(readFileSync(resolve(root, 'extensions/vehicle-spec', file), 'utf8'), text, `${file} is stale: run node extensions/vehicle-spec/tools/build-modules.mjs`);
});

test('class registry, component sets and modifier tables validate', () => {
  assertOk(spec.validateClasses(CLASSES), 'classes');
  for (const [name, set] of Object.entries(spec.COMPONENT_SETS)) assertOk(spec.validateComponentSet(set), `components ${name}`);
  for (const cls of CLASS_IDS) assertOk(spec.validateModifiers(MODIFIERS[cls]), `modifiers ${cls}`);
});

for (const cls of Object.keys(EXAMPLES)) {
  test(`${cls}: platform, vehicle, seats and build examples validate and cross-check`, () => {
    const { platform, vehicle, seats, build } = load(cls);
    assert.equal(platform.class, cls);
    assertOk(spec.validatePlatform(platform), 'platform');
    assertOk(spec.validateDynamics(cls, platform.dynamics.base), 'dynamics base');
    assertOk(spec.validateVehicleDefinition(vehicle, seats, { platform }), 'vehicle');
    assertOk(spec.validateSeats(seats, { vehicle, platform }), 'seats');
    assertOk(spec.validateBuild(build, { platform, vehicle }), 'build');
    assert.equal(vehicle.schema, 3);
  });
}

test('schema 3 is a superset: the shipped v1 and v2 vehicle files still validate', () => {
  const dir = resolve(root, 'export/vehicles');
  let count = 0;
  for (const file of readdirSync(dir).filter(f => f.endsWith('.vehicle.json'))) {
    const vehicle = JSON.parse(readFileSync(resolve(dir, file), 'utf8'));
    const seatsFile = file.replace('.vehicle.json', '.seats.json');
    const seats = JSON.parse(readFileSync(resolve(dir, seatsFile), 'utf8'));
    assertOk(spec.validateVehicleDefinition(vehicle, seats), file);
    count++;
  }
  assert.ok(count >= 1, 'export/vehicles holds at least one vehicle');
});

test('negative cases are caught', () => {
  const { platform, vehicle, seats, build } = load('car');
  const bad = (fn, base) => { const copy = structuredClone(base); fn(copy); return copy; };
  assert.equal(spec.validateVehicleDefinition(bad(v => { v.surprise = 1; }, vehicle), seats, { platform }).ok, false, 'unknown vehicle key');
  assert.equal(spec.validateVehicleDefinition(bad(v => { v.class = 'submarine'; }, vehicle), seats, { platform }).ok, false, 'unknown class');
  assert.equal(spec.validatePlatform(bad(p => { delete p.hardPoints[Object.keys(p.hardPoints)[0]]; }, platform)).ok, false, 'missing hard point');
  assert.equal(spec.validatePlatform(bad(p => { p.seats[0].pose = 'levitate'; }, platform)).ok, false, 'illegal seat pose');
  assert.equal(spec.validateBuild(bad(b => { b.condition.components['warp_core'] = 0.5; }, build), { platform, vehicle }).ok, false, 'unknown component');
  assert.equal(spec.validateBuild(bad(b => { b.condition.components.engine = 1.5; }, build), { platform, vehicle }).ok, false, 'damage out of range');
  const row = t => t.damage.find(r => r.id === 'engine_torque');
  const table = bad(t => { row(t).curve = [[0, 1], [0.5, 0.2], [1, 0.6]]; }, MODIFIERS.car);
  assert.equal(spec.validateModifiers(table).ok, false, 'non-monotone damage curve');
  const shifted = bad(t => { row(t).curve = [[0, 0.9], [1, 0.1]]; }, MODIFIERS.car);
  assert.equal(spec.validateModifiers(shifted).ok, false, 'damage curve must be identity at zero');
  assert.equal(spec.validateModifiers(MODIFIERS.car).ok, true);
});

test('car dynamics key set equals the engine dynamics tuning (ASTER_DYNAMICS)', () => {
  const keys = Object.keys(spec.SCHEMAS.find(s => s.$id === spec.SCHEMA_IDS.dynamics).$defs.car.properties);
  const spare = keys.filter(k => !Object.hasOwn(ASTER_DYNAMICS, k));
  const missing = Object.keys(ASTER_DYNAMICS).filter(k => !keys.includes(k));
  assert.deepEqual({ spare, missing }, { spare: [], missing: [] });
  assertOk(spec.validateDynamics('car', { ...ASTER_DYNAMICS }), 'ASTER_DYNAMICS validates as the car dynamics block');
});

test('parameter evaluator: identity at zero damage, tyre and engine curves, parity with the shipped damage maths', () => {
  const wheels = ['FL', 'FR', 'RL', 'RR'];
  const base = {};
  const fresh = spec.evaluateParams('car', { base, instances: { wheel: wheels } });
  assert.equal(fresh.torqueScale, 1);
  assert.deepEqual(fresh.gripScale, { FL: 1, FR: 1, RL: 1, RR: 1 });
  const flat = spec.evaluateParams('car', { base, damage: { 'tyre@FL': 0.6 }, instances: { wheel: wheels } });
  assert.ok(Math.abs(flat.gripScale.FL - 0.26) < 1e-9, `flat tyre grip ${flat.gripScale.FL}`);
  assert.equal(flat.gripScale.FR, 1);
  assert.equal(spec.evaluateParams('car', { base, damage: { engine: 1 } }).torqueScale, 0.15);
  for (const d of [0, 0.1, 0.25, 0.5, 0.8, 1]) {
    const expected = enginePowerScale({ health: 1, engine: d });
    assert.ok(Math.abs(spec.evaluateParams('car', { base, damage: { engine: d } }).torqueScale - expected) < 1e-9, `engine ${d}`);
  }
  // monotone: more damage is never better
  let last = 2;
  for (let d = 0; d <= 1; d += 0.05) { const t = spec.evaluateParams('car', { base, damage: { engine: d } }).torqueScale; assert.ok(t <= last + 1e-12); last = t; }
});

test('upgrades: levels are cumulative, variants by id, continuous controls interpolate', () => {
  const stock = spec.evaluateParams('car', { base: {} });
  const tuned = spec.evaluateParams('car', { base: {}, upgrades: { engine: 2 } });
  assert.ok(tuned.torqueScale > stock.torqueScale);
  const res = spec.resolveUpgrades('car', { engine: 2 });
  assert.deepEqual(res.errors, []);
  assert.ok(res.price > 0 && res.massKg > 0);
  assert.ok(spec.resolveUpgrades('car', { engine: 9 }).errors.length > 0, 'level out of range is an error');
  assert.ok(spec.resolveUpgrades('car', { nonsense: 1 }).errors.length > 0, 'unknown category is an error');
});

test('components: instance keys, stages and health', () => {
  assert.deepEqual(spec.parseComponentKey('tyre@FL'), { id: 'tyre', instance: 'FL' });
  assert.equal(spec.componentKey('glass', 'windscreen'), 'glass@windscreen');
  assert.equal(spec.healthOf(0.25), 0.75);
  assert.equal(spec.damageOf({ damage: 0.4, bias: 0.1 }), 0.4);
  const engine = spec.findComponent('car', 'engine');
  assert.equal(spec.stageOf(engine, 0.2), 'clean');
  assert.equal(spec.stageOf(engine, 0.6), 'heavy_smoke');
  assert.deepEqual(spec.stagesOfCondition('car', { engine: 0.8, 'tyre@FL': 0.3 }), { engine: 'fire', 'tyre@FL': spec.stageOf(spec.findComponent('car', 'tyre'), 0.3) });
  assert.ok(spec.componentIds('rail').includes('traction_motor'));
  assert.ok(spec.componentIds('bus').includes('air_system'));
  assert.ok(!spec.componentIds('bicycle').includes('engine'));
});

test('build migration: v0 prototype record reaches v1 and matches the golden file', () => {
  const old = read('extensions/vehicle-spec/examples/builds/legacy-v0.build.json');
  const golden = read('extensions/vehicle-spec/examples/builds/legacy-v0.migrated.json');
  const before = structuredClone(old);
  const { build, from, to } = spec.migrateBuild(old);
  assert.deepEqual(old, before, 'the input is not mutated');
  assert.equal(from, 0); assert.equal(to, spec.CURRENT_BUILD_VERSION);
  assert.deepEqual(build, golden);
  const again = spec.migrateBuild(build);
  assert.equal(again.steps.length, 0, 'migrating a current record is a no-op');
  assert.deepEqual(again.build, golden);
  assert.throws(() => spec.migrateBuild({ ...golden, schema: 'gamesystems.vehicle-build.v2' }), /newer/);
  assert.throws(() => spec.migrateBuild({ hello: 'world' }), /build record/);
  const { platform, vehicle } = load('car');
  assertOk(spec.validateBuild(build, { platform, vehicle }), 'migrated build');
});

test('resetCondition repairs fully or cosmetically and never touches paint, parts or upgrades', () => {
  const { build } = load('car');
  const damaged = structuredClone(build);
  damaged.condition = { damage: { engine: 0.5 }, components: { engine: 0.5, 'tyre@FL': 0.7, 'glass@windscreen': 1 }, glass: { windscreen: 'shattered' }, detached: ['bumper_f'], hanging: [], dents: [], scratches: [], wear: { dirt: 0.5, mud: 0.2, wet: 0, salt: 0 }, fuel: { amountL: 20 } };
  const full = spec.resetCondition(damaged);
  assert.deepEqual(full.condition.components, {});
  assert.deepEqual(full.condition.detached, []);
  assert.equal(full.condition.fuel.amountL, 20);
  assert.deepEqual(full.paint, damaged.paint); assert.deepEqual(full.upgrades, damaged.upgrades);
  const cosmetic = spec.resetCondition(damaged, { repair: 'cosmetic' });
  assert.equal(cosmetic.condition.components.engine, 0.5, 'mechanical damage stays');
  assert.equal(cosmetic.condition.components['glass@windscreen'], undefined, 'glass is cosmetic');
  assert.equal(cosmetic.condition.wear.dirt, 0);
  assert.notEqual(damaged.condition.components.engine, undefined, 'input untouched');
});

test('previewBuild reports params, price, mass and stages', () => {
  const { platform, vehicle, build } = load('car');
  const tuned = { ...structuredClone(build), upgrades: { engine: 2 }, condition: { ...build.condition, components: { engine: 0.6 } } };
  const preview = spec.previewBuild(tuned, { vehicle, platform });
  assert.ok(preview.price > 0 && preview.massKg > 0);
  assert.ok(preview.currentParams.torqueScale < preview.params.torqueScale);
  assert.equal(preview.damaged, true);
  assert.equal(preview.stages.engine, 'heavy_smoke');
});

test('garage api: builds are pure, vehicles delegate to the runtime and announce changes', () => {
  const { platform, vehicle, build } = load('car');
  const events = [];
  const calls = [];
  const runtime = { spawn: (b, o) => { calls.push(['spawn', b.model, o.fidelity]); return 'v1'; }, captureCondition: () => ({ damage: {}, components: { engine: 0.3 }, wear: { dirt: 0.1, mud: 0, wet: 0, salt: 0 } }), despawn: id => calls.push(['despawn', id]), setFidelity: (id, l) => calls.push(['fidelity', id, l]) };
  const api = spec.createGarageApi({ runtime, emit: (name, data) => events.push([name, data]), resolve: () => ({ platform, vehicle }) });
  assertOk(api.builds.validate(build), 'validate');
  assert.ok(api.builds.preview(build).params.torqueScale > 0);
  const id = api.vehicles.spawn(build, { fidelity: 'F1' });
  assert.equal(id, 'v1');
  api.vehicles.setFidelity(id, 'F3');
  assert.throws(() => api.vehicles.setFidelity(id, 'F9'), /fidelity/);
  const saved = api.vehicles.capture(id);
  assert.equal(saved.condition.components.engine, 0.3);
  assert.equal(events.at(-1)[0], 'vehicle:build-changed');
  assert.equal(events.at(-1)[1].id, 'v1');
  api.vehicles.despawn(id);
  assert.deepEqual(calls.map(c => c[0]), ['spawn', 'fidelity', 'despawn']);
  assert.throws(() => spec.createGarageApi().vehicles.spawn(build), /Cannot spawn|no runtime/);
});

test('dynamics interface: every class names its factory, controls validate, a stub is checked for methods', () => {
  for (const cls of CLASS_IDS) {
    const iface = spec.interfaceFor(cls);
    assert.match(iface.factory, /^create[A-Z]\w+Dynamics$/);
    for (const m of spec.COMMON_METHODS) assert.ok(iface.methods.includes(m));
    assertOk(spec.validateControls(cls, spec.neutralControls(cls)), `neutral controls ${cls}`);
    assert.ok(spec.missingMethods(cls, {}).length === iface.methods.length);
  }
  assert.equal(spec.validateControls('car', { throttle: 2 }).ok, false);
  assert.equal(spec.validateControls('car', { warp: 1 }).ok, false);
  assert.equal(spec.validateControls('rail', { traction: 0.5, brake: 0, emergencyBrake: true, reverser: 1 }).ok, true);
  assert.throws(() => spec.assertDynamics('rail', { add() {} }), /must provide/);
});

// ------------------------------------------------------------------ rail stub
function straightTrack(length = 4000, curvature = 0) {
  return { length: () => length, sample: (id, s) => ({ position: [s, 0, 0], tangent: [1, 0, 0], up: [0, 1, 0], curvature: id === 'curve' ? curvature : 0, gradient: 0 }) };
}
function runRail(rail, seconds, dt = 0.05) { for (let t = 0; t < seconds; t += dt) rail.step(dt); }

test('rail stub: accelerates under traction, brakes to a stop, holds at standstill', () => {
  const { platform } = load('rail');
  const rail = spec.createRailDynamicsStub({ track: straightTrack() });
  rail.add('c1', { tuning: platform.dynamics.base, track: { id: 'main', s: 10 } });
  rail.setControls('c1', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 });
  runRail(rail, 20);
  const moving = rail.state('c1');
  assert.ok(moving.speedMps > 8, `speed ${moving.speedMps}`);
  assert.ok(moving.s > 10);
  rail.setControls('c1', { traction: 0, brake: 1 });
  runRail(rail, 60);
  const stopped = rail.state('c1');
  assert.equal(stopped.speedMps, 0);
  const s = stopped.s;
  runRail(rail, 5);
  assert.equal(rail.state('c1').s, s, 'does not creep');
  assert.equal(rail.state('c1').derailed, false);
});

test('rail stub: emergency brake stops faster and announces itself; doors and boarding state', () => {
  const { platform } = load('rail');
  const events = [];
  const rail = spec.createRailDynamicsStub({ track: straightTrack(), emit: (n, d) => events.push([n, d]) });
  const stopDistance = emergency => {
    const r = spec.createRailDynamicsStub({ track: straightTrack(), emit: (n, d) => events.push([n, d]) });
    r.add('c', { tuning: platform.dynamics.base, track: { id: 'main', s: 0 } });
    r.setControls('c', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 });
    runRail(r, 15);
    const start = r.state('c').s;
    r.setControls('c', emergency ? { traction: 0, emergencyBrake: true } : { traction: 0, brake: 1 });
    runRail(r, 90);
    return r.state('c').s - start;
  };
  assert.ok(stopDistance(true) < stopDistance(false));
  assert.ok(events.some(([n]) => n === 'rail:emergency-brake'));
  rail.add('d', { tuning: platform.dynamics.base, track: { id: 'main', s: 0 }, doors: ['door_l1', 'door_r1'] });
  assert.equal(rail.setDoors('d', 'door_l1', true), true);
  assert.equal(rail.setDoors('d', 'nope', true), false);
  assert.deepEqual(rail.boardingState('d'), { stopped: true, doorsOpen: ['door_l1'] });
});

test('rail stub: a tight curve at speed derails; damaged traction and wheelsets matter; road collision slows the car', () => {
  const { platform } = load('rail');
  const events = [];
  const rail = spec.createRailDynamicsStub({ track: straightTrack(4000, 1 / 40), emit: (n, d) => events.push([n, d]) });
  rail.add('fast', { tuning: platform.dynamics.base, track: { id: 'curve', s: 0 } });
  rail.setControls('fast', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 });
  runRail(rail, 40);
  assert.equal(rail.state('fast').derailed, true);
  assert.ok(events.some(([n]) => n === 'rail:derailed'));

  const a = spec.createRailDynamicsStub({ track: straightTrack() });
  const b = spec.createRailDynamicsStub({ track: straightTrack() });
  for (const r of [a, b]) { r.add('c', { tuning: platform.dynamics.base, track: { id: 'main', s: 0 } }); r.setControls('c', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 }); }
  b.setBodyDamage('c', { traction_motor: 0.9 });
  runRail(a, 15); runRail(b, 15);
  assert.ok(b.state('c').speedMps < a.state('c').speedMps, 'a damaged motor accelerates less');

  const hit = spec.createRailDynamicsStub({ track: straightTrack(), emit: (n, d) => events.push([n, d]) });
  hit.add('c', { tuning: platform.dynamics.base, track: { id: 'main', s: 0 } });
  hit.setControls('c', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 });
  runRail(hit, 10);
  const before = hit.state('c').speedMps;
  hit.reportRoadCollision('c', { otherId: 'bus1', otherMassKg: 12000, relativeSpeedMps: before });
  assert.ok(hit.state('c').speedMps < before);
  assert.ok(events.some(([n]) => n === 'rail:road-collision'));
  const occ = hit.occupancy('c');
  assert.ok(occ.halfLengthM > 0 && Array.isArray(occ.position));
});

test('rail stub: capture and restore round-trip; closed tracks wrap', () => {
  const { platform } = load('rail');
  const track = { ...straightTrack(500), closed: () => true };
  const rail = spec.createRailDynamicsStub({ track });
  rail.add('c', { tuning: platform.dynamics.base, track: { id: 'loop', s: 490 } });
  rail.setControls('c', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 });
  runRail(rail, 20);
  assert.ok(rail.state('c').s >= 0 && rail.state('c').s < 500);
  const snapshot = JSON.parse(JSON.stringify(rail.capture()));
  const other = spec.createRailDynamicsStub({ track });
  other.restore(snapshot);
  assert.equal(other.state('c').s, rail.state('c').s);
  assert.equal(other.state('c').speedMps, rail.state('c').speedMps);
  assert.throws(() => spec.createRailDynamicsStub({}), /track provider/);
});

// ------------------------------------------------------------------ traceability
test('traceability: every requirement maps to a field or a reasoned n/a for all eight classes, and every field exists', () => {
  const trace = read('extensions/vehicle-spec/traceability.json');
  assertOk(spec.validateTraceability(trace), 'traceability');
  assert.deepEqual(unresolvedRefs(trace), []);
  assert.ok(trace.requirements.length >= 30);
  const bad = structuredClone(trace);
  bad.requirements[0].classes.car = ['platform:noSuchField'];
  assert.equal(unresolvedRefs(bad).length, 1);
  assert.equal(refResolves('component:engine', 'bicycle'), false);
  assert.equal(refResolves('platform:package.bogies', 'rail'), true);
  assert.equal(refResolves('platform:package.bogies', 'car'), false);
});
