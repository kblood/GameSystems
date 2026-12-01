import test from 'node:test';
import assert from 'node:assert/strict';
import asterSeats from '../../export/vehicles/aster_sedan.seats.json' with { type: 'json' };
import vehicleExtension, { createVehicleSystem, createBatteryStore, createFuelStore } from '../../extensions/vehicle/index.js';
import dynamicsExtension, { createVehicleDynamicsSystem, VEHICLE_DYNAMICS_STEP as H } from '../../extensions/vehicle-dynamics/index.js';
import { createHost } from '../../extensions/host/index.js';
import { createCannonPhysics } from '../src/vendor/extensions/adapters/physics-cannon.js';
import { fakeVehiclePhysics } from './helpers/vehicle-dynamics-physics.js';

function cannonTrack() {
  const physics = createCannonPhysics();
  physics.addBody({ type: 'box', size: [400, 0.2, 400] }, 0, { position: [0, -0.1, 0] },
    { contacts: false, group: 1, userData: { surface: 'asphalt' } });
  return physics;
}

function setup({ physics = cannonTrack(), core, car, ...options } = {}) {
  const events = [];
  const emit = (name, detail) => { events.push([name, detail]); };
  const vehicle = createVehicleSystem({ emit });
  vehicle.add('car', core);
  const drive = createVehicleDynamicsSystem({ vehicle, physics, emit, ...options });
  drive.add('car', { terrainMask: 1, seats: asterSeats, ...car });
  return { physics, vehicle, drive, events, state: () => drive.state('car'),
    inputs: controls => vehicle.setControls('car', { handbrake: false, ...controls }) };
}

const frames = (drive, seconds, fps = 60) => {
  for (let i = 0; i < seconds * fps; i++) drive.step(1 / fps);
};
const magnitude = a => Math.hypot(...a);
const separation = (a, b) => magnitude(a.map((x, i) => x - b[i]));

test('real Cannon path, orientation, linear/angular velocity and fuel match at 30, 60 and 90 FPS', () => {
  function run(fps, tier) {
    const { drive, vehicle, inputs, state } = setup({ car: { tier } });
    vehicle.start('car');
    const trace = [];
    for (const [throttle, steer, brake, handbrake] of [[1, 0, 0, false], [0.6, 0.36, 0, false],
      [0.4, -0.5, 0, true], [0, -0.2, 0.7, false]]) {
      inputs({ throttle, steer, brake, handbrake });
      for (let i = 0; i < 1.5 * 30; i++) {
        for (let j = 0; j < fps / 30; j++) drive.step(1 / fps);
        trace.push(state());
      }
    }
    return { trace, fuel: vehicle.state('car').fuel.amountL };
  }
  for (const tier of ['high', 'medium', 'low', 'minimal']) {
    const baseline = run(60, tier);
    for (const fps of [30, 90]) {
      const other = run(fps, tier);
      for (const [i, s] of baseline.trace.entries()) {
        for (const key of ['position', 'quaternion', 'linear', 'angular'])
          assert.ok(separation(s[key], other.trace[i][key]) <= 1e-8, `${tier} ${fps} FPS sample ${i} ${key}`);
      }
      assert.equal(other.fuel, baseline.fuel);
    }
  }
});

test('HIGH accelerates, upshifts and brakes in plausible distances without reversing at rest', () => {
  const { drive, vehicle, inputs, state } = setup();
  vehicle.start('car');
  inputs({ throttle: 1 });
  frames(drive, 4);
  const moving = state();
  assert.ok(moving.speed > 13 && moving.speed < 18);
  assert.ok(moving.position[2] > 26 && moving.position[2] < 37);
  assert.equal(moving.wheels.filter(w => w.grounded).length, 4);
  inputs({ throttle: 0, brake: 1 });
  frames(drive, 2.5);
  const stopped = state();
  assert.ok(stopped.position[2] - moving.position[2] > 7 && stopped.position[2] - moving.position[2] < 13);
  assert.ok(Math.abs(stopped.speed) < 0.015);
  assert.ok(Math.abs(stopped.position[0]) < 0.03);
  const fast = setup();
  fast.vehicle.start('car');
  fast.inputs({ throttle: 1 });
  frames(fast.drive, 8);
  assert.ok(fast.state().gear > 1);
});

test('steady-state steering at 13 m/s stays upright and the rear handbrake increases rear slip', () => {
  const { drive, vehicle, inputs, state } = setup();
  vehicle.start('car');
  let minimumUp = 1;
  for (let frame = 0; frame < 360; frame++) {
    const current = state();
    inputs({ throttle: Math.max(0, Math.min(1, (14 - current.speed) * 0.35)), steer: frame > 120 ? 0.5 : 0 });
    drive.step(1 / 60);
    const [x, , z] = state().quaternion;
    minimumUp = Math.min(minimumUp, 1 - 2 * (x * x + z * z));
  }
  const corner = state();
  assert.ok(corner.speed > 11 && corner.speed < 15);
  assert.ok(corner.angular[1] > 0.35);
  assert.ok(minimumUp > 0.95);
  inputs({ throttle: 0.6, steer: 0.5, handbrake: true });
  frames(drive, 0.5);
  assert.ok(Math.abs(state().wheels[2].slipRatio) > Math.abs(corner.wheels[2].slipRatio) + 0.2);
});

test('wheel rays reach past the rest length and end at full droop', () => {
  const lowered = setup({ core: { position: [0, 0.21, 0] } });
  lowered.drive.step(H);
  assert.ok(lowered.state().wheels.every(wheel => wheel.grounded && wheel.compressionM < -0.07));
  const airborne = setup({ core: { position: [0, 0.35, 0] } });
  airborne.drive.step(H);
  assert.ok(airborne.state().wheels.every(wheel => !wheel.grounded && wheel.compressionM < -0.15));
  assert.ok(airborne.state().linear[1] < 0);
});

test('empty reserves deliver zero drive and partial engine intervals deliver fractionally less torque', () => {
  const full = setup();
  full.vehicle.start('car');
  full.inputs({ throttle: 1 });
  full.drive.step(H);
  const fullForce = full.state().driveForceN;
  for (const core of [
    { fuel: createFuelStore({ amountL: 0.000002 }) },
    { alternatorW: 0, power: createBatteryStore({ energyWh: 0.35008 }) },
  ]) {
    const { drive, vehicle, inputs, state } = setup({ core });
    assert.equal(vehicle.start('car').started, true);
    inputs({ throttle: 1 });
    drive.step(H);
    assert.equal(vehicle.state('car').running, false);
    assert.ok(state().driveForceN > 0 && state().driveForceN < fullForce);
    drive.step(H);
    assert.equal(state().driveForceN, 0);
  }
  const empty = setup({ core: { fuel: createFuelStore({ amountL: 0 }) } });
  assert.deepEqual(empty.vehicle.start('car'), { started: false, reason: 'fuel-empty' });
  empty.inputs({ throttle: 1 });
  frames(empty.drive, 1);
  assert.equal(empty.state().driveForceN, 0);
  assert.ok(Math.abs(empty.state().position[2]) < 1e-5);
});

test('dynamic and kinematic tiers transfer full pose and momentum in both directions', () => {
  const { drive, physics, state } = setup({ car: { motion: { linear: [2, 1, 10], angular: [0.3, 0.8, 0.4],
    quaternion: [0, Math.sin(0.3), 0, Math.cos(0.3)] } } });
  const body = drive.body('car');
  physics.applyImpulse(body, [300, 0, 0]);
  const original = state();
  assert.ok(original.linear[0] > 2.1);
  drive.setTier('car', 'medium');
  assert.equal(drive.body('car'), body);
  drive.setTier('car', 'minimal');
  assert.equal(drive.body('car'), null);
  for (const key of ['position', 'quaternion', 'linear', 'angular']) assert.ok(separation(original[key], state()[key]) < 1e-10);
  drive.step(H);
  const kinematic = state();
  assert.ok(magnitude(kinematic.linear) > 9);
  assert.ok(separation(kinematic.position, original.position) < 0.1);
  drive.setTier('car', 'low');
  assert.notEqual(drive.body('car'), body);
  assert.deepEqual(physics.velocity(drive.body('car')), { linear: kinematic.linear, angular: kinematic.angular });
  for (const key of ['position', 'quaternion', 'linear', 'angular']) assert.ok(separation(state()[key], kinematic[key]) < 1e-10);
});

test('flat-ground query costs scale with tier and movement, and LOD hysteresis respects pins', () => {
  for (const [tier, parked, moving] of [['high', 480, 960], ['medium', 240, 480], ['low', 60, 120], ['minimal', 120, 120]]) {
    const physics = fakeVehiclePhysics();
    const { drive, inputs, vehicle } = setup({ physics, car: { tier } });
    frames(drive, 1);
    assert.equal(physics.rays, parked, tier);
    assert.equal(physics.bodyCount, Number(tier !== 'minimal'));
    assert.equal(physics.ticks, 120);
    vehicle.start('car');
    inputs({ throttle: 1 });
    frames(drive, 2);
    physics.rays = 0;
    frames(drive, 1);
    assert.equal(physics.rays, moving, tier);
  }
  const noTerrain = fakeVehiclePhysics();
  frames(setup({ physics: noTerrain, car: { tier: 'minimal', terrainMask: 0 } }).drive, 1);
  assert.equal(noTerrain.rays, 0);
  const { drive, state } = setup({ physics: fakeVehiclePhysics() });
  drive.updateLOD([0, 0, 29]);
  assert.equal(state().tier, 'high');
  drive.updateLOD([0, 0, 31]);
  assert.equal(state().tier, 'medium');
  drive.updateLOD([0, 0, 23]);
  assert.equal(state().tier, 'medium');
  drive.updateLOD([0, 0, 19]);
  assert.equal(state().tier, 'high');
  drive.updateLOD([0, 0, 200]);
  assert.equal(state().tier, 'minimal');
  drive.setQuality('low');
  drive.setTier('car', 'high');
  assert.equal(state().tier, 'high');
  drive.setTier('car', null);
  drive.updateLOD([0, 0, 0]);
  assert.equal(state().tier, 'low');
});

test('the host steps through the core once for managed cars and tears down its dynamics dependency', async () => {
  const physics = cannonTrack(), host = createHost({ physics });
  const core = await host.load(vehicleExtension);
  const drive = await host.load(dynamicsExtension);
  core.add('car', { idleLps: 0.012 });
  core.add('plain', { idleLps: 0.012 });
  drive.add('car', { tier: 'minimal' });
  core.start('car');
  core.start('plain');
  host.update(1 / 30);
  assert.ok(Math.abs(core.state('car').consumedL - core.state('plain').consumedL) < 1e-14);
  host.dispose('vehicle');
  assert.equal(host.get('vehicle-dynamics'), null);
});

test('a core observer failure still finishes the world tick and other managed vehicles', () => {
  const physics = fakeVehiclePhysics();
  const vehicle = createVehicleSystem({ emit(name) {
    if (name === 'vehicle:stopped') throw new Error('test observer');
  } });
  vehicle.add('low-fuel', { fuel: createFuelStore({ amountL: 0.000002 }) });
  vehicle.add('other');
  const drive = createVehicleDynamicsSystem({ vehicle, physics });
  for (const id of ['low-fuel', 'other']) {
    drive.add(id);
    vehicle.start(id);
    vehicle.setControls(id, { throttle: 1, handbrake: false });
  }
  assert.throws(() => drive.step(2 * H), /test observer/);
  assert.equal(physics.ticks, 2);
  assert.ok(drive.state('other').speed > 0);
  assert.equal(vehicle.state('low-fuel').running, false);
  assert.doesNotThrow(() => drive.step(H));
});

test('Cannon additive queries, force and impulse use world points, closest hits and filter masks', () => {
  const physics = createCannonPhysics();
  physics.world.gravity.set(0, 0, 0);
  const lower = physics.addBody({ type: 'box', size: [2, 0.2, 2] }, 0, { position: [0, -0.1, 0] }, { group: 1 });
  const upper = physics.addBody({ type: 'box', size: [2, 0.2, 2] }, 0, { position: [0, 0.9, 0] }, { group: 2, userData: { surface: 'ramp' } });
  const start = [0, 2, 0], end = [0, -1, 0];
  assert.equal(physics.raycast(start, end).handle, upper);
  const hit = physics.raycast(start, end, { ignore: upper });
  assert.equal(hit.handle, lower);
  assert.ok(separation(hit.point, [0, 0, 0]) < 1e-9);
  assert.deepEqual(hit.normal, [0, 1, 0]);
  assert.ok(Math.abs(hit.fraction - 2 / 3) < 1e-9);
  assert.equal(physics.raycast(start, end, { mask: 2 }).surface, 'ramp');
  assert.equal(physics.raycast(start, end, { mask: 4 }), null);
  assert.equal(physics.raycast(start, start), null);
  const body = physics.addBody({ type: 'box', size: [1, 1, 1] }, 2, { position: [3, 1, 0] }, { linearDamping: 0, angularDamping: 0 });
  physics.applyForce(body, [120, 0, 0], [3, 1.5, 0]);
  assert.deepEqual(physics.velocity(body).linear, [0, 0, 0]);
  physics.stepFixed(H);
  assert.ok(Math.abs(physics.velocity(body).linear[0] - 0.5) < 1e-10);
  assert.ok(physics.velocity(body).angular[2] < 0);
  const spin = physics.velocity(body).angular;
  physics.applyImpulse(body, [2, 0, 0]);
  assert.deepEqual(physics.velocity(body), { linear: [1.5, 0, 0], angular: spin });
  physics.remove(body);
  physics.applyForce(body, [100, 0, 0]);
  physics.applyImpulse(body, [100, 0, 0]);
  assert.deepEqual(physics.velocity(body).linear, [1.5, 0, 0]);
});

test('seat occupancy, locked doors, stopped pose and blocked exits use the core and physics', () => {
  const { drive, vehicle, physics, state } = setup({ physics: fakeVehiclePhysics() });
  vehicle.add('second', { position: [12, 0, 0] });
  drive.add('second', { seats: asterSeats });
  assert.equal(drive.nearestEntry([-1.45, 0, 0.37]).seat, 'driver');
  assert.equal(drive.nearestEntry([50, 0, 50]), null);
  vehicle.setLocked('car', 'door_fl', true);
  assert.deepEqual(drive.enter('car', 'alex', 'driver'), { ok: false, reason: 'door' });
  vehicle.setLocked('car', 'door_fl', false);
  const entered = drive.enter('car', 'alex', 'driver');
  assert.equal(entered.ok, true);
  assert.deepEqual(entered.position, [-0.43, 0.66, 0.15]);
  assert.equal(vehicle.state('car').parts.door_fl.target, 1);
  assert.equal(drive.enter('car', 'blair', 'driver').ok, false);
  assert.equal(drive.enter('second', 'alex', 'front-passenger').ok, false);
  assert.equal(drive.exit('second', 'alex').ok, false);
  physics.blocked = true;
  assert.deepEqual(drive.exit('car', 'alex'), { ok: false, reason: 'blocked-exit' });
  assert.equal(state().occupants.driver, 'alex');
  physics.blocked = false;
  physics.ground = false;
  assert.equal(drive.exit('car', 'alex').ok, false);
  physics.ground = true;
  const exited = drive.exit('car', 'alex');
  assert.equal(exited.ok, true);
  assert.deepEqual(exited.position, [-1.77, 0, 0.374]);
  assert.deepEqual(state().occupants, {});
  physics.applyImpulse(drive.body('car'), [1600, 0, 0]);
  assert.equal(drive.enter('car', 'alex', 'driver').reason, 'unsafe-pose');
});

test('real Cannon wall collision emits front damage and stops the chassis', () => {
  const { drive, physics, vehicle, inputs, state, events } = setup();
  const wall = physics.addBody({ type: 'box', size: [6, 2, 1] }, 0, { position: [0, 1, 22] }, { group: 1, contacts: false });
  vehicle.start('car');
  inputs({ throttle: 1 });
  frames(drive, 4);
  const impact = events.find(([name]) => name === 'vehicle:impact')[1];
  assert.equal(impact.other, wall);
  assert.ok(impact.speed > 10);
  assert.ok(state().position[2] < 20 && state().health < 1 && state().zones.front > 0 && state().speed < 1);
});

test('impacts emit one strongest report per pair with damage, smoke, fire and pedestrian/ejection hooks', () => {
  const physics = fakeVehiclePhysics(), pedestrian = { id: 'pedestrian' };
  const { drive, vehicle, inputs, state, events } = setup({ physics, isPedestrian: handle => handle === pedestrian });
  vehicle.start('car');
  drive.enter('car', 'alex', 'driver');
  inputs({ throttle: 1 });
  drive.step(H);
  const undamagedForce = state().driveForceN;
  const bump = (speed, localPoint, b = pedestrian) => physics.contact({ a: drive.body('car'), b, speed,
    point: localPoint, localPoint, normal: [0, 0, 1], impulse: 500, surface: null });
  bump(14, [0, 0, 2]);
  bump(17, [0, 0, 2]);
  drive.step(H);
  assert.ok(state().engineSmoke && !state().engineFire);
  assert.ok(state().zones.front > 0 && state().zones.right === 0);
  assert.equal(events.filter(([name]) => name === 'vehicle:impact').length, 1);
  assert.deepEqual(events.find(([name]) => name === 'vehicle:pedestrian-hit')[1].impulse, [0, 0, 500]);
  assert.equal(events.find(([name]) => name === 'vehicle:occupant-eject')[1].occupantId, 'alex');
  drive.step(H);
  assert.ok(state().driveForceN < undamagedForce);
  bump(16, [0, 0, 2], null);
  bump(10, [2, 0, 0], {});
  drive.step(H);
  assert.ok(state().engineFire && state().zones.right > 0);
  bump(30, [0, 0, 2], null);
  drive.step(H);
  assert.equal(state().destroyed, true);
  assert.equal(vehicle.state('car').lastStop, 'destroyed');
  assert.equal(drive.releaseOccupant('car', 'alex'), true);
  assert.deepEqual(state().occupants, {});
  vehicle.start('car');
  drive.step(H);
  assert.equal(vehicle.state('car').running, false);
  assert.equal(state().driveForceN, 0);
  for (const name of ['vehicle:engine-smoke', 'vehicle:engine-fire', 'vehicle:destroyed'])
    assert.equal(events.filter(([event]) => event === name).length, 1);
  assert.ok(events.findIndex(([name]) => name === 'vehicle:stopped') < events.findIndex(([name]) => name === 'vehicle:destroyed'),
    'the core stop notification is synchronous; dynamics damage notifications flush after the fixed tick');
});

test('checkpoint restores dynamics state and occupancy silently with the core neutralizing input', () => {
  const { drive, vehicle, inputs, state, events } = setup();
  drive.enter('car', 'alex', 'driver');
  vehicle.start('car');
  inputs({ throttle: 0.8, steer: 0.23 });
  frames(drive, 2);
  drive.step(H / 3);
  const snapshot = drive.capture(), coreSnapshot = vehicle.capture();
  const saved = state();
  drive.setTier('car', 'minimal');
  frames(drive, 1);
  const bad = structuredClone(snapshot);
  bad.vehicles[0].treadSpeed[0] = 'invalid';
  const before = drive.capture();
  assert.throws(() => drive.restore(bad), /tread/);
  assert.deepEqual(drive.capture(), before);
  const legacy = structuredClone(snapshot);
  delete legacy.vehicles[0].tuning.reverseLimitMps;
  const plan = drive.prepareRestore(legacy);
  plan.state('car').motion.position[0] = 999;
  const count = events.length;
  vehicle.prepareRestore(coreSnapshot).commit();
  plan.commit();
  assert.equal(events.length, count);
  assert.deepEqual(drive.capture(), snapshot);
  for (const key of ['position', 'quaternion', 'linear', 'angular', 'occupants', 'tier']) assert.deepEqual(state()[key], saved[key]);
  assert.equal(vehicle.state('car').controls.throttle, 0);
  plan.notify();
  assert.equal(events.at(-1)[0], 'vehicle:dynamics-restored');
});
