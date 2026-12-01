import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import * as THREE from 'three';
import { createVehiclePhysicsAdapter, createVehicleSystem, loadVehicleDefinition, vehicleDefinition, VEHICLE_PARTS } from '../../extensions/vehicle/index.js';
import { bindVehicleVisual, createVehicleVisualLOD, vehicleModelFile, vehicleVisualNodes } from '../../extensions/vehicle/visuals.js';
import { ASTER_DYNAMICS, createVehicleDynamicsSystem, VEHICLE_DYNAMICS_STEP as H } from '../../extensions/vehicle-dynamics/index.js';
import { createCheckpointSystem } from '../../extensions/checkpoint/index.js';
import { createCannonPhysics } from '../src/vendor/extensions/adapters/physics-cannon.js';
import { fakeVehiclePhysics } from './helpers/vehicle-dynamics-physics.js';

const assets = new URL('../../export/vehicles/', import.meta.url);
const json = file => JSON.parse(readFileSync(new URL(file, assets), 'utf8'));
const near = (a, b) => assert.ok(Math.abs(a - b) < 1e-8, `${a} vs ${b}`);
const aster = () => loadVehicleDefinition(json('aster_sedan.vehicle.json'), json('aster_sedan.seats.json'));

function fixture(type) {
  const count = type === 'suv' ? 4 : 2;
  const doors = ['door_fl', 'door_fr', 'door_rl', 'door_rr'].slice(0, count);
  const part = (node, kind, side, axis = [0, 1, 0]) =>
    ({ node, kind, side, axis, pivot: [0, 1, 0], openAngleRad: 1.15 });
  const parts = Object.fromEntries(doors.map(id => [id, part(id.toUpperCase(), 'door', id.endsWith('l') ? 'left' : 'right')]));
  const loadPart = { coupe: 'trunk', hatch: 'hatch', suv: 'tailgate' }[type];
  const flap = type === 'hatch' ? null : 'petrol_port';
  parts.hood = { ...part('Bonnet', 'hood', 'front', [1, 0, 0]), lockable: false };
  parts.rear_load = { ...part('RearLoad', loadPart, 'rear', [1, 0, 0]), openSeconds: 1,
    ...(type === 'suv' ? { slide: [0, 0.1, 0] } : {}) };
  if (flap) parts[flap] = part('PetrolDoor', 'fuel_flap', 'left');
  const dynamics = { ...ASTER_DYNAMICS, massKg: type === 'suv' ? 1750 : 1200, wheelbaseM: type === 'suv' ? 2.98 : 2.46,
    trackM: 1.64, radiusM: 0.31, maxSteerRad: 0.41, reverseLimitMps: 8.5 };
  const raw = { schema: 2, asset: `test_${type}`, parts, dynamics,
    cargo: { node: 'Cargo', part: 'rear_load', sizeM: [1, 0.5, 0.8], offsetM: [0, 0.25, 0],
      maxItemM: [0.6, 0.35, 0.5], capacityL: 65, accessFraction: 0.6 },
    fuel: { capacityL: 38, amountL: 12, kind: 'petrol' } };
  const seat = (id, door, side, z, fold) => ({ id, door, position: [side * 0.4, 0.63, z],
    quaternion: [0, 0, 0, 1], entry: [side * 1.45, 0, Math.max(z, 0)], exit: [side * 1.75, 0, Math.max(z, 0)],
    ...(fold ? { requiresFrontSeatFolded: true } : {}) });
  const seats = { schema: 'gamesystems.vehicle-seats.v1', seats: [
    seat('driver', 'door_fl', -1, 0.3), seat('front-right', 'door_fr', 1, 0.3),
    seat('rear-left', count === 4 ? 'door_rl' : 'door_fl', -1, -0.5, count === 2),
    seat('rear-right', count === 4 ? 'door_rr' : 'door_fr', 1, -0.5, count === 2),
  ] };
  return { raw, seats, flap, count, loadPart };
}

for (const type of ['coupe', 'hatch', 'suv']) {
  test(`schema 2 ${type} uses authored doors, load opening, timing, fuel and lock policy`, () => {
    const { raw, seats, flap, count, loadPart } = fixture(type);
    const definition = loadVehicleDefinition(JSON.stringify(raw), JSON.stringify(seats));
    assert.equal(definition.parts.rear_load.kind, loadPart);
    assert.equal(Object.values(definition.parts).filter(p => p.kind === 'door').length, count);
    assert.equal(definition.fuelFlap, flap);
    assert.equal(vehicleDefinition(definition), definition);
    raw.parts.rear_load.openSeconds = 5;
    assert.equal(definition.parts.rear_load.openSeconds, 1);
    assert.throws(() => { definition.parts.rear_load.axis[0] = 3; }, TypeError);

    const car = createVehicleSystem();
    car.add('first', { definition });
    assert.equal(car.state('first').definitionId, definition.id);
    assert.equal(car.state('first').fuel.amountL, 12);
    assert.deepEqual(Object.keys(car.state('first').parts), Object.keys(raw.parts));
    assert.equal(car.refuel('first', 2), flap ? 0 : 2);
    if (flap) car.setPart('first', flap, 1);
    assert.equal(car.setLocked('first', 'hood', true), false);
    assert.equal(car.setPart('first', 'hood', 1), true);
    assert.equal(car.setPart('first', 'rear_load', 1), true);
    car.step(0.5);
    near(car.state('first').parts.rear_load.fraction, 0.5);
    assert.equal(car.canAccessCargo('first'), false);
    car.step(0.1);
    assert.equal(car.canAccessCargo('first'), true);
    if (flap) assert.equal(car.refuel('first', 2), 2);
    car.setLocked('first', 'rear_load', true);
    car.step(1);
    near(car.state('first').parts.rear_load.fraction, 0.6);
  });
}

test('invalid parts, cargo, tuning and two-door seat references fail during definition loading', () => {
  const changes = [
    [raw => delete raw.parts.door_fr, /front doors/],
    [raw => { raw.parts.rear_load.kind = 'unrecognized'; }, /kind or side/],
    [raw => { raw.parts.hood.node = raw.parts.rear_load.node; }, /unique/],
    [raw => { raw.parts.hood.axis = [0, 0, 0]; }, /zero/],
    [raw => { raw.parts.hood.openSeconds = 0; }, /positive/],
    [raw => { raw.cargo.part = 'hood'; }, /rear load part/],
    [raw => { raw.cargo.accessFraction = 1.1; }, /access fraction/],
    [raw => { raw.dynamics.springNPerM = 1; }, /cannot support/],
    [(_raw, layout) => { layout.seats[2].requiresFrontSeatFolded = false; }, /fold flag/],
    [(_raw, layout) => { layout.seats[2].door = 'hood'; }, /seat door/],
    [(_raw, layout) => { layout.seats[2].quaternion = [0, 0, 0, 0]; }, /quaternion/],
  ];
  for (const [mutate, expected] of changes) {
    const { raw, seats } = fixture('coupe');
    mutate(raw, seats);
    assert.throws(() => loadVehicleDefinition(raw, seats), expected);
  }
});

test('Aster sidecars keep legacy parts, resources and motion and can restore old snapshots', () => {
  const definition = aster(), vehicle = createVehicleSystem();
  vehicle.add('default');
  vehicle.add('loaded', { definition });
  for (const id of ['default', 'loaded']) {
    vehicle.start(id);
    vehicle.setPart(id, 'hood', 1);
    vehicle.setControls(id, { throttle: 0.6, steer: 0.2, handbrake: false });
  }
  vehicle.step(0.1);
  const first = vehicle.state('default'), second = vehicle.state('loaded');
  assert.deepEqual(first, { ...second, id: first.id });
  assert.deepEqual(Object.keys(second.parts), Object.keys(VEHICLE_PARTS));
  const saved = vehicle.capture();
  for (const car of saved.vehicles) {
    delete car.definitionId;
    delete car.cargo;
    delete car.indicators;
    delete car.indicatorPhase;
  }
  vehicle.restore(saved);
  assert.equal(vehicle.state('loaded').definitionId, definition.id);
  assert.equal(vehicle.cargoState('loaded').items.length, 0);
  const drive = createVehicleDynamicsSystem({ vehicle, quality: 'minimal' });
  drive.add('loaded');
  const dynamics = drive.capture();
  delete dynamics.vehicles[0].definitionId;
  drive.restore(dynamics);
  assert.equal(drive.capture().vehicles[0].definitionId, definition.id);
});

test('cargo fits rotatable boxes, enforces capacity, speed and ownership, and restores silently', () => {
  const { raw, seats } = fixture('suv');
  const definition = loadVehicleDefinition(raw, seats);
  const events = [], car = createVehicleSystem({ emit: (name, value) => events.push([name, value]) });
  car.add('one', { definition });
  car.add('two', { definition });
  const box = { id: 'toolbox', sizeM: [0.25, 0.6, 0.3], massKg: 32 };
  assert.equal(car.storeCargo('one', box).reason, 'cargo-inaccessible');
  for (const id of ['one', 'two']) car.setPart(id, 'rear_load', 1);
  car.step(1);
  assert.equal(car.storeCargo('one', { ...box, sizeM: [0.1, 0.61, 0.1] }).reason, 'too-large');
  assert.equal(car.storeCargo('one', box).ok, true);
  assert.equal(car.storeCargo('two', box).reason, 'duplicate-item');
  assert.equal(car.storeCargo('one', { ...box, id: 'other' }).reason, 'full');
  const cargo = car.cargoState('one');
  near(cargo.usedL, 45);
  near(cargo.massKg, 32);
  cargo.items[0].sizeM[0] = 10;
  assert.equal(car.cargoState('one').items[0].sizeM[0], 0.25);
  const driver = car.attachMotion('one');
  driver.sync({ position: [0, 0, 0], heading: 0, speed: 0, travelSpeed: 0.51 });
  assert.equal(car.takeCargo('one', box.id).reason, 'cargo-inaccessible');
  driver.detach();

  car.setIndicators('one', 'hazard');
  car.step(0.1);
  const saved = car.capture();
  const tampered = structuredClone(saved);
  tampered.vehicles[0].definitionId = 'other-car';
  assert.throws(() => car.prepareRestore(tampered), /definition differs/);
  tampered.vehicles[0].definitionId = definition.id;
  tampered.vehicles[0].cargo[0].sizeM[0] = 100;
  assert.throws(() => car.prepareRestore(tampered), /Invalid saved cargo/);
  assert.deepEqual(car.capture(), saved);
  assert.deepEqual(car.takeCargo('one', box.id), { ok: true, item: box });
  const plan = car.prepareRestore(saved);
  const eventCount = events.length;
  plan.commit();
  assert.equal(events.length, eventCount);
  assert.deepEqual(car.capture(), saved);
  assert.deepEqual(events.filter(([name]) => name.startsWith('vehicle:cargo')).map(([name]) => name),
    ['vehicle:cargo-stored', 'vehicle:cargo-taken']);
});

test('two-door rear seats fold only an empty front seat and use its authored doorway', () => {
  const { raw, seats } = fixture('coupe');
  const car = createVehicleSystem(), physics = fakeVehiclePhysics();
  car.add('one', { definition: loadVehicleDefinition(raw, seats), position: [4, 0, 2] });
  const drive = createVehicleDynamicsSystem({ vehicle: car, physics });
  drive.add('one', { tier: 'minimal' });

  assert.equal(drive.enter('one', 'driver', 'driver').ok, true);
  assert.equal(drive.enter('one', 'rear', 'rear-left').reason, 'front-seat-occupied');
  const anchor = drive.seatPose('one', 'rear-left');
  assert.deepEqual(anchor.entry, [2.55, 0, 2]);
  assert.equal(anchor.door, 'door_fl');
  assert.equal(anchor.requiresFrontSeatFolded, true);
  assert.equal(drive.nearestEntry(anchor.entry, { maxDistance: 0.1 }), null);
  assert.equal(drive.exit('one', 'driver').ok, true);
  car.setLocked('one', 'door_fl', true);
  assert.equal(drive.enter('one', 'rear', 'rear-left').reason, 'door');
  car.setLocked('one', 'door_fl', false);
  assert.equal(drive.enter('one', 'rear', 'rear-left').foldedFrontSeat, 'driver');
  assert.equal(car.state('one').parts.door_fl.target, 1);
  assert.equal(drive.enter('one', 'driver', 'driver').ok, true);
  assert.equal(drive.exit('one', 'rear').reason, 'front-seat-occupied');
  assert.equal(drive.state('one').occupants['rear-left'], 'rear');
  assert.equal(drive.exit('one', 'driver').ok, true);
  physics.blocked = true;
  assert.equal(drive.exit('one', 'rear').reason, 'blocked-exit');
  physics.blocked = false;
  const exit = drive.exit('one', 'rear');
  assert.equal(exit.foldedFrontSeat, 'driver');
  assert.deepEqual(exit.position, [2.25, 0, 2]);
});

test('Cannon and kinematic dynamics use the model tuning and gain and lose cargo mass', () => {
  const { raw, seats } = fixture('hatch'), box = { id: 'payload', sizeM: [0.3, 0.3, 0.4], massKg: 120 };
  const definition = loadVehicleDefinition(raw, seats);
  const physics = createCannonPhysics();
  const vehicle = createVehicleSystem();
  vehicle.add('car', { definition });
  const drive = createVehicleDynamicsSystem({ vehicle, physics });
  drive.add('car', { tier: 'high' });
  assert.equal(drive.body('car').mass, 1200);
  assert.equal(drive.capture().vehicles[0].tuning.wheelbaseM, 2.46);
  assert.equal(drive.capture().vehicles[0].seats.length, 4);
  vehicle.setPart('car', 'rear_load', 1);
  drive.setTier('car', 'minimal');
  for (let i = 0; i < 121; i++) drive.step(H);
  vehicle.storeCargo('car', box);
  drive.setTier('car', 'high');
  const handle = drive.body('car');
  assert.equal(handle.body.mass, 1320);
  const checkpoint = createCheckpointSystem({ sceneId: 'cars' });
  checkpoint.register('vehicle', vehicle);
  checkpoint.register('dynamics', drive);
  checkpoint.register('test-guard', {
    capture: () => ({ reject: false }),
    prepareRestore: ({ reject }) => ({ commit() { if (reject) throw new Error('test rollback'); } }),
  });
  const loaded = checkpoint.capture();
  assert.equal(vehicle.takeCargo('car', box.id).ok, true);
  drive.step(H);
  assert.equal(drive.body('car'), handle);
  assert.equal(handle.body.mass, 1200);
  const unloaded = checkpoint.capture();
  checkpoint.restore(loaded);
  assert.equal(drive.body('car').body.mass, 1320);
  assert.equal(vehicle.cargoState('car').massKg, 120);
  unloaded.state['test-guard'].reject = true;
  assert.throws(() => checkpoint.restore(unloaded), /test rollback/);
  assert.equal(drive.body('car').body.mass, 1320);
  assert.equal(vehicle.cargoState('car').massKg, 120);

  const speed = withCargo => {
    const core = createVehicleSystem();
    core.add('car', { definition });
    const dyn = createVehicleDynamicsSystem({ vehicle: core, quality: 'minimal' });
    dyn.add('car');
    core.setPart('car', 'rear_load', 1);
    for (let i = 0; i < 121; i++) dyn.step(H);
    if (withCargo) assert.equal(core.storeCargo('car', box).ok, true);
    core.start('car');
    core.setControls('car', { throttle: 1, handbrake: false, steer: 0.5 });
    for (let i = 0; i < 120; i++) dyn.step(H);
    const state = core.state('car');
    near(state.heading / state.distanceM, Math.tan(0.5 * definition.dynamics.maxSteerRad) / definition.dynamics.wheelbaseM);
    near(state.wheelAngle, state.distanceM / definition.dynamics.radiusM);
    return state.speed;
  };
  assert.ok(speed(true) < speed(false));
});

test('the kinematic contact adapter uses the schema 2 chassis and wheel geometry', () => {
  const { raw, seats } = fixture('suv'), definition = loadVehicleDefinition(raw, seats);
  const rays = [];
  let sweep;
  const adapter = createVehiclePhysicsAdapter({ definition,
    sweepChassis(query) { sweep = query; return null; },
    raycastWheel(query) { rays.push(query); return { distanceM: query.origin[1] }; },
  });
  const result = adapter.resolve({ position: [0, 0, 0], heading: 0 }, { position: [0, 0, 1], heading: 0 }, 1 / 60);
  assert.deepEqual(sweep.halfExtentsM, definition.dynamics.chassisSizeM.map(size => size / 2));
  assert.deepEqual(sweep.from.position, definition.dynamics.chassisOffsetM);
  near(rays[0].origin[0], -definition.dynamics.trackM / 2);
  near(rays[0].origin[2], 1 + definition.dynamics.wheelbaseM / 2);
  near(rays[0].maxDistanceM, definition.dynamics.restM + definition.dynamics.radiusM);
  assert.equal(result.suspension.groundedWheels, 4);
});

function visualFixture(definition, lod, nestedWheels = false) {
  const root = new THREE.Group(), paint = new THREE.MeshStandardMaterial({ color: 0x103030, name: 'Paint' });
  const sharedLamp = new THREE.MeshStandardMaterial({ color: 0xffc040, emissive: 0xffc040, emissiveIntensity: 0 });
  const body = new THREE.Mesh(new THREE.BoxGeometry(), paint);
  body.name = 'Body';
  root.add(body);
  const names = vehicleVisualNodes(definition, lod).filter(name => name !== 'Body');
  for (const name of names) {
    let parent = body, object = new THREE.Group();
    if (name.startsWith('Steer_')) parent = nestedWheels ? body : root;
    else if (name.startsWith('Wheel_')) parent = root.getObjectByName(name.replace('Wheel_', 'Steer_'));
    else if (name.startsWith('Tire_')) parent = root.getObjectByName(name.replace('Tire_', 'Wheel_'));
    else if (name.startsWith('Lamp_')) object = new THREE.Mesh(new THREE.BoxGeometry(), sharedLamp);
    object.name = name;
    parent.add(object);
  }
  return root;
}

test('strict schema 2 visual bind reports missing nodes and drives each lamp function independently', () => {
  const { raw, seats } = fixture('suv'), definition = loadVehicleDefinition(raw, seats);
  const root = visualFixture(definition, 0, true);
  const body = root.getObjectByName('Body'), part = root.getObjectByName('RearLoad');
  const wheel = root.getObjectByName('Steer_FL');
  const cargo = root.getObjectByName('CargoVolume'), head = root.getObjectByName('Lamp_Head_L');
  const originalLamp = head.material, originalPaint = body.material;
  const car = createVehicleSystem();
  car.add('car', { definition });
  const visual = bindVehicleVisual(root, { THREE, definition });
  assert.equal(wheel.parent, root);
  assert.equal(cargo.visible, false);
  car.setPart('car', 'rear_load', 1);
  car.setLights('car', true);
  car.setIndicators('car', 'left');
  car.setControls('car', { gear: -1, brake: 1, steer: 0.4 });
  car.step(0.1);
  const state = car.state('car');
  visual.update(state);
  visual.update(state);
  near(part.rotation.x, 0.115);
  near(part.position.y, 0.01);
  near(wheel.rotation.y, 0.4 * 0.41);
  const glow = name => root.getObjectByName(`Lamp_${name}`).material.emissiveIntensity;
  for (const name of ['Head_L', 'Tail_R', 'Brake_R', 'Reverse_L', 'Indicator_FL', 'Indicator_RL'])
    assert.ok(glow(name) > 0, name);
  assert.equal(glow('Indicator_FR'), 0);
  assert.equal(glow('Indicator_RR'), 0);
  car.step(0.3);
  visual.update(car.state('car'));
  assert.equal(glow('Indicator_FL'), 0);
  visual.update({ ...state, electrics: false });
  assert.equal(glow('Tail_R'), 0);
  visual.setPaintTint(0x1020ff);
  assert.equal(body.material.color.getHex(), 0x1020ff);
  assert.equal(originalPaint.color.getHex(), 0x103030);
  visual.dispose();
  assert.equal(body.material.color.getHex(), 0x103030);
  assert.equal(head.material, originalLamp);
  assert.equal(cargo.visible, true);
  assert.equal(wheel.parent, body);
  near(part.position.y, 0);
  near(part.rotation.x, 0);
  root.getObjectByName('Lamp_Head_L').removeFromParent();
  root.getObjectByName('Wheel_FL').removeFromParent();
  assert.throws(() => bindVehicleVisual(root, { THREE, definition }), /missing Wheel_FL, Lamp_Head_L/);
});

test('LOD swaps preserve pose, tint and open parts, and release superseded load results', async () => {
  const { raw, seats } = fixture('coupe'), definition = loadVehicleDefinition(raw, seats);
  const scene = new THREE.Group(), released = [], files = [], completing = new Map();
  const visual = createVehicleVisualLOD({ definition, THREE, parent: scene, release: root => released.push(root), load(file, lod) {
    files.push(file);
    return new Promise(resolve => completing.set(lod, () => resolve(visualFixture(definition, lod))));
  } });
  const vehicle = createVehicleSystem();
  vehicle.add('car', { definition, position: [4, 0, 7] });
  vehicle.setPart('car', 'rear_load', 1);
  vehicle.step(0.7);
  visual.update(vehicle.state('car'), { moveRoot: true });
  visual.setPaintTint(0x801040);
  const initial = visual.setLOD(0);
  completing.get(0)();
  assert.equal(await initial, true);
  const first = visual.root;
  const stale = visual.setLOD(1), current = visual.setLOD(2);
  completing.get(2)();
  assert.equal(await current, true);
  completing.get(1)();
  assert.equal(await stale, false);
  assert.deepEqual(files, ['test_coupe.glb', 'test_coupe_lod1.glb', 'test_coupe_lod2.glb']);
  assert.deepEqual(visual.root.position.toArray(), [4, 0, 7]);
  near(visual.root.getObjectByName('RearLoad').rotation.x, 1.15 * 0.7);
  assert.equal(visual.root.getObjectByName('Body').material.color.getHex(), 0x801040);
  assert.equal(scene.children.length, 1);
  assert.equal(released[0], first);
  visual.dispose();
  assert.equal(released.length, 3);
  assert.equal(scene.children.length, 0);
});

const expected = ['vireo_coupe', 'mote_hatch', 'halden_suv'];
const discovered = readdirSync(assets).filter(name => name.endsWith('.vehicle.json'))
  .map(name => name.replace(/\.vehicle\.json$/, '')).filter(id => id !== 'aster_sedan');
for (const id of new Set([...expected, ...discovered])) {
  const sidecar = `${id}.vehicle.json`, seats = `${id}.seats.json`;
  const exists = file => existsSync(new URL(file, assets));
  const haveSidecars = exists(sidecar) && exists(seats);
  for (let lod = 0; lod <= 2; lod++) {
    const filename = `${id}${lod ? `_lod${lod}` : ''}.glb`;
    test(`real sidecars and LOD${lod} node structure validate for ${id}`, { skip: !haveSidecars || !exists(filename) }, () => {
      const definition = loadVehicleDefinition(json(sidecar), json(seats));
      assert.equal(definition.id, id);
      assert.equal(vehicleModelFile(definition, lod), filename);
      const glb = readFileSync(new URL(filename, assets));
      assert.equal(glb.readUInt32LE(0), 0x46546c67);
      const gltf = JSON.parse(glb.subarray(20, 20 + glb.readUInt32LE(12)).toString());
      const byName = new Map(gltf.nodes.map(node => [node.name, node]));
      const missing = vehicleVisualNodes(definition, lod).filter(name => !byName.has(name));
      assert.deepEqual(missing, [], `${filename} missing nodes`);
      for (const wheel of ['FL', 'FR', 'RL', 'RR']) {
        assert.ok(byName.get(`Steer_${wheel}`).children?.some(index => gltf.nodes[index].name === `Wheel_${wheel}`), wheel);
      }
      if (lod === 0) {
        for (const part of Object.values(definition.parts))
          assert.ok(gltf.animations?.some(animation => animation.name === `Open_${part.node}`), part.node);
        assert.ok(gltf.materials?.some(material => material.name === 'Paint'), 'Paint material');
        assert.ok(gltf.materials?.some(material => material.name === '__cargo_volume'), 'cargo volume material');
      }
    });
  }
}
