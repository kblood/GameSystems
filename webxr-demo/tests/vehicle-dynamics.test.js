import test from 'node:test';
import assert from 'node:assert/strict';
import asterSeats from '../../export/vehicles/aster_sedan.seats.json' with { type: 'json' };
import vehicleExtension, { createVehicleSystem, createBatteryStore, createFuelStore } from '../../extensions/vehicle/index.js';
import dynamicsExtension, { ASTER_DYNAMICS, createVehicleDynamicsSystem, VEHICLE_DYNAMICS_STEP as H,
  VEHICLE_DYNAMICS_TIERS, WHEEL_NAMES } from '../../extensions/vehicle-dynamics/index.js';
import { createHost } from '../../extensions/host/index.js';
import { createCannonPhysics } from '../src/vendor/extensions/adapters/physics-cannon.js';
import { fakeVehiclePhysics } from './helpers/vehicle-dynamics-physics.js';
import { impactAmount } from '../../extensions/vehicle-damage/index.js';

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

test('direct body damage updates one car and preserves its chassis, tires and damage snapshot', () => {
  const { drive, vehicle, events, state } = setup();
  const body = drive.body('car');
  vehicle.start('car');
  const hit = { point: [0, 0.8, 2], localPoint: [0, 0.8, 2], cause: 'shot' };
  assert.throws(() => drive.damageBody('car', { ...hit, amount: 1.01 }), RangeError);
  assert.equal(drive.damageBody('car', { ...hit, amount: 0 }), false);
  const before = state();
  const first = events.length;
  assert.equal(drive.damageBody('car', { ...hit, amount: 0.32 }), true);
  assert.equal(drive.damageBody('car', { ...hit, amount: 0.27 }), true);
  assert.equal(drive.body('car'), body);
  assert.deepEqual(state().tires, before.tires);
  assert.ok(Math.abs(state().zones.front - (0.32 + 0.27) * 1.35) < 1e-12);
  assert.equal(state().engineDamage, 0.32 * 1.25 + 0.27 * 1.25);
  assert.deepEqual(events.slice(first).map(([name]) => name),
    ['vehicle:damaged', 'vehicle:engine-smoke', 'vehicle:damaged', 'vehicle:engine-fire']);
  assert.equal(events.at(-1)[1].cause, 'shot');

  const saved = drive.capture();
  const changed = drive.setBodyDamage('car', { health: 1, engine: 0, zones: before.zones });
  assert.equal(drive.body('car'), body);
  assert.equal(changed.engineSmoke, false);
  drive.prepareRestore(saved).commit();
  assert.equal(state().engineFire, true);
  drive.damageBody('car', { ...hit, amount: 1, cause: 'blast', destroy: true });
  assert.equal(state().destroyed, true);
  assert.equal(vehicle.state('car').running, false);
  assert.equal(events.at(-1)[0], 'vehicle:destroyed');
});

test('the host multiplier can cut power for one fixed step on a damaged engine', () => {
  const calls = [];
  const { drive, vehicle, inputs, state } = setup({ enginePowerMultiplier(damage, tick, id) {
    calls.push([damage, tick, id]);
    return tick === 1 ? 0 : 1;
  } });
  vehicle.start('car');
  inputs({ throttle: 1 });
  drive.step(H);
  assert.deepEqual(calls, []);
  drive.setBodyDamage('car', { health: 0.8, engine: 0.6, zones: state().zones });
  drive.step(H);
  assert.equal(state().driveForceN, 0);
  drive.step(H);
  assert.ok(state().driveForceN > 0);
  assert.deepEqual(calls, [[0.6, 1, 'car'], [0.6, 2, 'car']]);
});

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
  for (const [tier, parked, moving] of [['high', 480, 960], ['medium', 240, 480], ['low', 60, 120], ['minimal', 90, 120]]) {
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

test('a running entry claims the seat of a car rolling up to maxSpeed; its locked door still refuses', () => {
  const { drive, vehicle, physics, state } = setup({ physics: fakeVehiclePhysics() });
  physics.applyImpulse(drive.body('car'), [0, 0, 2200]);
  const speed = Math.hypot(...drive.state('car').linear);
  assert.ok(speed > 0.5, `rolling at ${speed} m/s`);
  assert.equal(drive.enter('car', 'alex', 'driver').reason, 'unsafe-pose', 'a stopped-only entry refuses');
  assert.equal(drive.enter('car', 'alex', 'driver', { maxSpeed: speed * 0.5 }).reason, 'unsafe-pose', 'too fast for the limit');
  vehicle.setLocked('car', 'door_fl', true);
  assert.deepEqual(drive.enter('car', 'alex', 'driver', { maxSpeed: speed + 1 }), { ok: false, reason: 'door' });
  vehicle.setLocked('car', 'door_fl', false);
  const entered = drive.enter('car', 'alex', 'driver', { maxSpeed: speed + 1 });
  assert.equal(entered.ok, true);
  assert.equal(state().occupants.driver, 'alex');
  // the moving door is the caller's to swing: it is not asked to open
  assert.equal(vehicle.state('car').parts.door_fl.target, 0);
});

test('real Cannon wall collision emits front damage and stops the chassis', () => {
  const { drive, physics, vehicle, inputs, state, events } = setup();
  const wall = physics.addBody({ type: 'box', size: [6, 2, 1] }, 0, { position: [0, 1, 22] }, { group: 1, contacts: false });
  vehicle.start('car');
  inputs({ throttle: 1 });
  let slowestAfterImpact = Infinity;
  for (let frame = 0; frame < 240; frame++) {
    drive.step(1 / 60);
    if (events.some(([name]) => name === 'vehicle:impact')) {
      slowestAfterImpact = Math.min(slowestAfterImpact, Math.abs(state().speed));
    }
  }
  const impact = events.find(([name]) => name === 'vehicle:impact')[1];
  assert.equal(impact.other, wall);
  assert.ok(impact.speed > 10);
  assert.ok(state().position[2] < 20 && state().health < 1 && state().zones.front > 0);
  assert.ok(slowestAfterImpact < 1, 'the collision arrests the car before it can accelerate again');
});

test('Cannon rigid-wall damage stays within one percentage point of the speed curve', () => {
  for (const kmh of [30, 50]) {
    const speed = kmh / 3.6;
    const physics = createCannonPhysics(undefined, { restitution: 0 });
    physics.world.gravity.setZero();
    const { drive, state } = setup({ physics, car: { terrainMask: 0, motion: { linear: [0, 0, speed] } } });
    physics.addBody({ type: 'box', size: [8, 5, 1] }, 0, { position: [0, 1, 3] }, { contacts: false });
    for (let i = 0; i < 30; i++) drive.step(H);
    assert.ok(Math.abs((1 - state().health) - 0.0024 * (speed - 4) ** 2) < 0.01);
  }
});

test('crash delta-v splits by mass and preserves the rigid-wall curve', () => {
  function collide(own, other, speed) {
    const physics = fakeVehiclePhysics();
    const { drive, state, events } = setup({ physics, car: { tuning: { massKg: own, springNPerM: 50000 } } });
    physics.contact({ a: drive.body('car'), b: {}, speed, otherMass: other, point: [0, 0, 2], normal: [0, 0, 1] });
    drive.step(H);
    return { loss: 1 - state().health, deltaV: events.find(([name]) => name === 'vehicle:damaged')?.[1].deltaV };
  }
  const speed = 100 / 3.6;
  assert.deepEqual(collide(1000, 1000, speed), collide(2400, 2400, speed));
  const hatch = collide(1000, 2400, speed), suv = collide(2400, 1000, speed);
  assert.ok(Math.abs(hatch.deltaV / suv.deltaV - 2.4) < 1e-10);
  assert.ok(hatch.loss > suv.loss * 2.4);
  for (const kmh of [30, 50]) {
    const v = kmh / 3.6;
    assert.ok(Math.abs(collide(1000, Infinity, v).loss - 0.0024 * (v - 4) ** 2) < 1e-10);
  }
  assert.equal(collide(1000, 80, 50 / 3.6).loss, 0);
  assert.equal(collide(1000, 20, 50 / 3.6).loss, 0);
  // Soft onset around the 4 m/s threshold: no damage below 3 m/s, a little from 3, and a small change of delta-v near 4 m/s
  // changes the damage a little (it used to switch on at exactly 4).
  assert.equal(collide(1000, Infinity, 2.9).loss, 0);
  const slow = collide(1000, Infinity, 3.6), nearly = collide(1000, Infinity, 3.99), over = collide(1000, Infinity, 4.2);
  assert.ok(slow.loss > 0 && slow.deltaV !== undefined, 'damage and its event start below the old threshold');
  assert.ok(Math.abs(slow.loss - impactAmount(3.6)) < 1e-12 && Math.abs(over.loss - impactAmount(4.2)) < 1e-12);
  assert.ok(slow.loss < nearly.loss && nearly.loss < over.loss && over.loss - slow.loss < 5e-4);
});

test('one collision sums substep impulses and ignores sustained resting contacts', () => {
  function replay(samples) {
    const physics = fakeVehiclePhysics();
    const { drive, state } = setup({ physics });
    const contact = { a: drive.body('car'), b: {}, point: [0, 0, 2], normal: [0, 0, 1] };
    for (const [index, fraction] of samples.entries()) {
      physics.contact({ ...contact, speed: index ? 0 : 10, impulse: state().massKg * 10 * fraction, continuation: index > 0 });
      drive.step(H);
    }
    for (let i = samples.length; i < 4; i++) drive.step(H);
    const afterCrash = state().health;
    for (let i = 0; i < 120; i++) {
      physics.contact({ ...contact, speed: 0, impulse: state().massKg, continuation: true });
      drive.step(H);
    }
    assert.equal(state().health, afterCrash);
    return afterCrash;
  }
  assert.equal(replay([0.5, 0.25, 0.25]), replay([0.5, 0.25, 0.25]));
  assert.ok(Math.abs(replay([0.5, 0.25, 0.25]) - replay([1])) < 1e-12);
});

test('impacts emit one strongest report per pair with damage, smoke, fire and pedestrian/ejection hooks', () => {
  const physics = fakeVehiclePhysics(), pedestrian = { id: 'pedestrian' };
  const { drive, vehicle, inputs, state, events } = setup({ physics, isPedestrian: handle => handle === pedestrian });
  vehicle.start('car');
  drive.enter('car', 'alex', 'driver');
  inputs({ throttle: 1 });
  drive.step(H);
  const undamagedForce = state().driveForceN;
  // `localPoint` is in the body frame (the model frame sits centerM below it); the normal points out of the struck face.
  const bump = (speed, localPoint, b = null, normal = [0, 0, 1]) => physics.contact({ a: drive.body('car'), b, speed,
    point: localPoint, localPoint, normal, impulse: b === pedestrian ? 500 : undefined, surface: null });
  bump(14, [0, 0, 2], pedestrian);
  bump(17, [0, 0, 2], pedestrian);
  bump(17, [0, 0, 2]);
  drive.step(H);
  assert.ok(state().engineSmoke && !state().engineFire);
  assert.ok(state().zones.front > 0 && state().zones.right === 0);
  assert.equal(events.filter(([name]) => name === 'vehicle:impact').length, 2);
  assert.deepEqual(events.find(([name]) => name === 'vehicle:pedestrian-hit')[1].impulse, [0, 0, 500]);
  assert.equal(events.find(([name]) => name === 'vehicle:occupant-eject')[1].occupantId, 'alex');
  drive.step(H);
  assert.ok(state().driveForceN < undamagedForce);
  bump(16, [0, 0, 2], {});
  bump(10, [2, 0, 0], {}, [1, 0, 0]);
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

test('individual tires lose pressure on fixed ticks, wear only while driving flat, and repair', () => {
  const { drive, vehicle, inputs, state, events } = setup({ physics: null,
    car: { tier: 'minimal', tuning: { tireDamage: { deflateSeconds: 12 * H, flatDriveSeconds: 24 * H, wearSpeedMps: 1 } } } });
  assert.throws(() => drive.damageTire('car', 'unknown'), /wheel/);
  assert.throws(() => drive.damageTire('car', 'FL', { amount: 1.5 }), /damage/);
  assert.throws(() => drive.damageTire('car', 'FL', { point: [0, 0] }), /point/);
  assert.equal(drive.damageTire('car', 'FL', { amount: 0.125 }).state, 'intact');
  const point = [-1, 0.3, 1.4];
  assert.equal(drive.damageTire('car', 'FL', { amount: 0.125, cause: 'test-hit', point }).state, 'punctured');
  point[0] = 9;
  assert.deepEqual(events[0][1].point, [-1, 0.3, 1.4]);
  assert.equal(events[0][1].cause, 'test-hit');
  drive.step(6 * H);
  assert.ok(Math.abs(state().tires.FL.pressure - 0.5) < 1e-12);
  assert.ok(state().tires.FL.radiusM < ASTER_DYNAMICS.radiusM);
  drive.step(5 * H);
  assert.equal(state().tires.FL.state, 'punctured');
  drive.step(H);
  assert.equal(state().tires.FL.state, 'flat');
  assert.equal(state().tires.FL.pressure, 0);
  frames(drive, 0.5);
  assert.equal(state().tires.FL.flatDriveSeconds, 0);
  assert.equal(state().tires.FR.state, 'intact');
  assert.equal(drive.damageTire('car', 'RR', { amount: 0.95 }).state, 'rim');
  assert.equal(state().tires.RR.flatDriveSeconds, 0);
  vehicle.start('car');
  inputs({ throttle: 1 });
  for (let i = 0; i < 120 && Math.abs(state().speed) < 1; i++) drive.step(H);
  assert.ok(state().speed >= 1);
  assert.equal(state().tires.FL.flatDriveSeconds, H);
  drive.step(22 * H);
  assert.equal(state().tires.FL.state, 'flat');
  drive.step(H);
  assert.equal(state().tires.FL.state, 'rim');
  assert.deepEqual(events.filter(([name]) => name.startsWith('vehicle:tire-')).map(([name, detail]) =>
    [name, detail.wheel, detail.cause]), [
    ['vehicle:tire-punctured', 'FL', 'test-hit'], ['vehicle:tire-flat', 'FL', 'deflation'],
    ['vehicle:tire-rim', 'RR', 'damage'], ['vehicle:tire-rim', 'FL', 'wear'],
  ]);
  const repaired = drive.repairTires('car');
  repaired.FL.damage = 1;
  assert.ok(Object.values(state().tires).every(tire => tire.state === 'intact' && tire.pressure === 1 && tire.damage === 0));
  drive.step(H);
  assert.equal(state().position[1], 0);
});

test('wheelAt maps rotated world-space hits to all four hubs with or without rigid samples', () => {
  const { drive, state } = setup({ car: { tier: 'minimal', motion: { position: [10, 0, 20],
    quaternion: [0, Math.SQRT1_2, 0, Math.SQRT1_2] } } });
  const { trackM, wheelbaseM, radiusM } = ASTER_DYNAMICS;
  for (const [i, wheel] of WHEEL_NAMES.entries()) {
    const hub = [10 + (i < 2 ? 1 : -1) * wheelbaseM / 2, radiusM, 20 + (i % 2 ? -1 : 1) * trackM / 2];
    assert.equal(drive.wheelAt('car', hub, 0.001), wheel);
    hub[1] += radiusM;
    assert.equal(drive.wheelAt('car', hub), wheel);
    assert.equal(drive.wheelAt('car', hub, radiusM / 2), null);
  }
  assert.equal(drive.wheelAt('car', [10, 0.5, 20]), null);
  drive.setTier('car', 'high');
  drive.step(H);
  for (const wheel of state().wheels) assert.equal(drive.wheelAt('car', wheel.position, 0.001), wheel.id);
});

test('a flat front-left pulls left, lowers the ride and lengthens a 100 km/h stop in every tier', t => {
  function run(tier, speed, flat, controls, maxTicks) {
    const sim = setup({ car: { tier, motion: { linear: [0, 0, speed] }, tuning: { tireDamage: { deflateSeconds: H } } } });
    if (flat) sim.drive.damageTire('car', 'FL');
    sim.vehicle.start('car');
    sim.inputs(controls);
    let distance = 0, previous = sim.state().position;
    for (let i = 0; i < maxTicks; i++) {
      sim.drive.step(H);
      const { position, linear } = sim.state();
      distance += Math.hypot(position[0] - previous[0], position[2] - previous[2]);
      previous = position;
      if (controls.brake && Math.hypot(linear[0], linear[2]) < 0.05) break;
    }
    return { ...sim.state(), distance };
  }
  for (const tier of VEHICLE_DYNAMICS_TIERS.toReversed()) {
    const steerFree = { throttle: 0.45, steer: 0 }, fullBrake = { brake: 1, steer: 0 };
    const healthy = run(tier, 10, false, steerFree, 240), flat = run(tier, 10, true, steerFree, 240);
    const healthyBrake = run(tier, 100 / 3.6, false, fullBrake, 1200), flatBrake = run(tier, 100 / 3.6, true, fullBrake, 1200);
    const parked = run(tier, 0, true, {}, 240);
    assert.ok(Math.abs(healthy.position[0]) < 0.001 && flat.position[0] < -0.2, tier);
    assert.ok(flat.speed < healthy.speed && parked.position[1] < -0.01, tier);
    assert.ok(Math.hypot(flatBrake.linear[0], flatBrake.linear[2]) < 0.05, tier);
    assert.ok(flatBrake.distance > healthyBrake.distance * 1.12, tier);
    t.diagnostic(`${tier}: ${flat.position[0].toFixed(3)} m lateral drift, ${healthyBrake.distance.toFixed(2)} → ${flatBrake.distance.toFixed(2)} m braking, ${parked.position[1].toFixed(4)} m ride height`);
  }
});

test('MINIMAL limits motor speed on a rim without immediately clipping carried momentum', () => {
  const { drive, vehicle, inputs, state } = setup({ physics: null, car: { tier: 'minimal', motion: { linear: [0, 0, 13] } } });
  drive.damageTire('car', 'RL', { amount: 1 });
  vehicle.start('car');
  inputs({ throttle: 1 });
  drive.step(H);
  assert.ok(state().speed > 12.9);
  frames(drive, 10);
  assert.ok(state().speed > 7 && state().speed < ASTER_DYNAMICS.tireDamage.rim.minimalSpeedLimitMps);
  assert.equal(drive.body('car'), null);
});

test('hard curb and wall strikes can puncture the contacted tires when enabled', () => {
  function strike(speed, impactSpeedMps, side = false) {
    const linear = side ? [-speed, 0, 3] : [0, 0, speed];
    const { drive, inputs, physics, events } = setup({ car: { tier: 'high', motion: { linear }, tuning: { tireDamage: { impactSpeedMps } } } });
    const size = side ? [0.2, 2, 100] : [0.36, 0.15, 1];
    const position = side ? [-3, 1, 0] : [-1.03, 0.075, 4];
    physics.addBody({ type: 'box', size }, 0, { position }, { group: 1, contacts: false });
    inputs({});
    frames(drive, 0.5);
    return events.filter(([name]) => name === 'vehicle:tire-punctured').map(([, detail]) => detail);
  }
  assert.deepEqual(strike(17, 0), []);
  assert.deepEqual(strike(5, 12), []);
  for (const strikes of [strike(17, 12), strike(16, 12, true)]) {
    assert.ok(strikes.some(({ wheel }) => wheel === 'FL'));
    assert.ok(strikes.every(({ wheel, cause, point }) => wheel.endsWith('L') && cause === 'impact' && point[0] < 0));
    assert.equal(new Set(strikes.map(({ wheel }) => wheel)).size, strikes.length);
  }

  const physics = fakeVehiclePhysics();
  const { drive, state } = setup({ physics, car: { tuning: { tireDamage: { impactSpeedMps: 12 } } } });
  physics.contact({ a: drive.body('car'), speed: 13, point: [-0.92, 0.35, 1.4], normal: [-1, 0, 0], b: null });
  physics.contact({ a: drive.body('car'), speed: 17, point: [0, 1.2, 2.2], normal: [0, 0, 1], b: null });
  drive.step(H);
  assert.equal(state().tires.FL.state, 'punctured');
  assert.equal(state().tires.FR.state, 'intact');
  const { health, engineDamage } = state();
  assert.ok(health < 1);
  drive.repairTires('car');
  assert.equal(state().health, health);
  assert.equal(state().engineDamage, engineDamage);
});

test('tire checkpoints preserve different stages, timers and tier transitions, with intact defaults for legacy data', () => {
  const { drive, vehicle, inputs, state, events } = setup({ car: { tier: 'minimal', motion: { linear: [0, 0, 9] },
    tuning: { tireDamage: { deflateSeconds: 0.2, flatDriveSeconds: 0.4 } } } });
  inputs({});
  drive.damageTire('car', 'FL');
  frames(drive, 0.3);
  drive.damageTire('car', 'FR');
  drive.damageTire('car', 'RR', { amount: 0.95 });
  frames(drive, 0.05);
  drive.step(H / 3);
  const snapshot = drive.capture(), coreSnapshot = vehicle.capture(), tireState = state().tires;
  assert.deepEqual(WHEEL_NAMES.map(wheel => tireState[wheel].state), ['flat', 'punctured', 'intact', 'rim']);
  const bad = structuredClone(snapshot);
  bad.vehicles[0].tires[0].flatDriveSeconds = 99;
  assert.throws(() => drive.prepareRestore(bad), /tire/);
  assert.deepEqual(drive.capture(), snapshot);
  frames(drive, 0.1);
  const continued = state();
  drive.setTier('car', 'low');
  assert.deepEqual(state().tires, continued.tires);
  drive.repairTires('car');
  vehicle.prepareRestore(coreSnapshot).commit();
  const plan = drive.prepareRestore(snapshot);
  plan.state('car').tires[0].state = 'intact';
  const eventCount = events.length;
  plan.commit();
  assert.deepEqual(drive.capture(), snapshot);
  assert.deepEqual(state().tires, tireState);
  assert.equal(events.length, eventCount);
  frames(drive, 0.1);
  assert.deepEqual(state(), continued);

  const defaultTuning = setup({ car: { tier: 'minimal' } });
  const legacy = defaultTuning.drive.capture();
  delete legacy.vehicles[0].tires;
  delete legacy.vehicles[0].minimalRideM;
  delete legacy.vehicles[0].tuning.tireDamage;
  defaultTuning.drive.damageTire('car', 'FL');
  defaultTuning.drive.restore(legacy);
  assert.ok(Object.values(defaultTuning.state().tires).every(tire => tire.state === 'intact'));

  const rigid = setup({ car: { tier: 'high', motion: { linear: [0, 0, 9] },
    tuning: { tireDamage: { deflateSeconds: 0.1 } } } });
  rigid.inputs({});
  rigid.drive.damageTire('car', 'FL');
  frames(rigid.drive, 0.2);
  const rigidSnapshot = rigid.drive.capture(), flatSeconds = rigid.state().tires.FL.flatDriveSeconds;
  rigid.drive.repairTires('car');
  rigid.drive.restore(rigidSnapshot);
  assert.deepEqual(rigid.drive.capture(), rigidSnapshot);
  rigid.drive.step(H);
  assert.equal(rigid.state().tires.FL.flatDriveSeconds, flatSeconds + H);
});

test('damaged driving replays tire timelines, handling and fuel at 30, 60 and 90 FPS in every tier', () => {
  function run(tier, fps) {
    const { drive, vehicle, inputs, events, state } = setup({ car: { tier, tuning: { tireDamage: { deflateSeconds: 0.4, flatDriveSeconds: 0.6 } } } });
    vehicle.start('car');
    inputs({ throttle: 0.8 });
    const trace = [];
    for (let sample = 0; sample < 90; sample++) {
      if (sample === 30) drive.damageTire('car', 'FL');
      if (sample === 55) drive.damageTire('car', 'RR', { amount: 0.95 });
      if (sample === 80) drive.repairTires('car');
      for (let i = 0; i < fps / 30; i++) drive.step(1 / fps);
      const { position, quaternion, linear, angular, tires } = state();
      trace.push({ position, quaternion, linear, angular, tires });
    }
    assert.ok(events.some(([name, detail]) => name === 'vehicle:tire-rim' && detail.wheel === 'FL'));
    return { trace, events, fuel: vehicle.state('car').fuel.amountL };
  }
  for (const tier of VEHICLE_DYNAMICS_TIERS) {
    const baseline = run(tier, 60);
    for (const fps of [30, 90]) assert.deepEqual(run(tier, fps), baseline, `${tier}, ${fps} FPS`);
  }
});

test('wet surface grip lengthens braking without preventing a stop', t => {
  function stop(tier, grip) {
    const sim = setup({ car: { tier, motion: { linear: [0, 0, 100 / 3.6] } } });
    sim.drive.setSurfaceGrip(grip);
    sim.vehicle.start('car');
    sim.inputs({ brake: 1 });
    for (let tick = 0; tick < 1200 && Math.abs(sim.state().speed) > 0.05; tick++) sim.drive.step(H);
    assert.ok(Math.hypot(...sim.state().linear) < 0.15, tier);
    return sim.state().position[2];
  }
  for (const tier of VEHICLE_DYNAMICS_TIERS) {
    const dry = stop(tier, 1);
    const wet = stop(tier, 0.88);
    assert.ok(wet > dry * 1.05, tier);
    t.diagnostic(`${tier}: ${dry.toFixed(2)} m dry, ${wet.toFixed(2)} m wet`);
  }
});

test('wet grip reduces how far the rigid car turns under high cornering load', t => {
  function turn(tier, grip) {
    const sim = setup({ car: { tier, motion: { linear: [0, 0, 21] } } });
    sim.drive.setSurfaceGrip(grip);
    sim.vehicle.start('car');
    sim.inputs({ steer: 0.8 });
    frames(sim.drive, 0.8);
    return Math.abs(sim.state().position[0]);
  }
  for (const tier of ['low', 'medium', 'high']) {
    const dry = turn(tier, 1);
    const wet = turn(tier, 0.88);
    assert.ok(wet < dry && wet > 0.5, tier);
    t.diagnostic(`${tier}: ${dry.toFixed(2)} m dry, ${wet.toFixed(2)} m wet lateral travel`);
  }
});

test('an idle car rests: no chassis solve or probes, its body sleeps, and it wakes on a seat, a contact, input, damage or an outside wake', () => {
  const physics = fakeVehiclePhysics({ sleeping: true });
  const { drive, inputs, vehicle, state } = setup({ physics, car: { tier: 'low' } });
  frames(drive, 2);
  assert.equal(physics.sleeps, 1, 'the settled car goes to sleep');
  const body = drive.body('car');
  assert.ok(physics.isSleeping(body));
  physics.rays = 0;
  physics.forces.length = 0;
  frames(drive, 2);
  assert.equal(physics.rays, 0, 'a resting car casts no wheel rays');
  assert.equal(physics.forces.length, 0, 'and applies no chassis forces');
  assert.equal(state().speed, 0);
  // Input: starting the engine and pressing the throttle is noticed within REST_CHECK ticks.
  vehicle.start('car');
  inputs({ throttle: 1 });
  frames(drive, 1);
  assert.ok(physics.wakes >= 1 && physics.rays > 0 && state().speed > 0.5, 'throttle wakes the car');
  inputs({ throttle: 0, brake: 1 });
  frames(drive, 12);
  vehicle.stop('car', 'test');
  assert.ok(Math.abs(state().speed) < 0.06, 'the car came to a stop');
  frames(drive, 3);
  assert.ok(physics.isSleeping(body), 'and rests again');
  // A contact wakes it on the same tick.
  physics.rays = 0;
  physics.contact({ a: body, b: null, point: [0, 0.5, 2], normal: [0, 0, -1], speed: 0.5, impulse: 1 });
  frames(drive, 0.05);
  assert.ok(physics.rays > 0, 'a contact resumes the chassis solve');
  frames(drive, 3);
  assert.ok(physics.isSleeping(body));
  // Damage wakes it; a seat taken wakes it; an outside wake is noticed.
  physics.rays = 0;
  drive.damageBody('car', { amount: 0.05, point: [0, 0.5, 2], localPoint: [0, 0.5, 2], cause: 'test' });
  frames(drive, 0.05);
  assert.ok(physics.rays > 0, 'damage wakes the car');
  frames(drive, 3);
  assert.ok(physics.isSleeping(body));
  physics.rays = 0;
  assert.ok(drive.enter('car', 'driver', 'driver').ok);
  frames(drive, 0.05);
  assert.ok(physics.rays > 0, 'sitting in a car wakes it');
  drive.exit('car', 'driver');
  frames(drive, 3);
  assert.ok(physics.isSleeping(body));
  physics.wake(body);
  physics.rays = 0;
  frames(drive, 0.5);
  assert.ok(physics.rays > 0, 'a body woken from outside is looked after again');
});

test('a panel opened on a resting car still swings open, and the car rests again once it is there', () => {
  const physics = fakeVehiclePhysics({ sleeping: true });
  const { drive, vehicle } = setup({ physics, car: { tier: 'low' } });
  frames(drive, 2);
  const body = drive.body('car');
  assert.ok(physics.isSleeping(body), 'the parked car rests');
  assert.ok(vehicle.setPart('car', 'trunk', 1));
  frames(drive, 0.25);
  assert.ok(vehicle.state('car').parts.trunk.fraction > 0, 'the trunk starts to open within REST_CHECK ticks');
  frames(drive, 2);
  assert.equal(vehicle.state('car').parts.trunk.fraction, 1, 'and opens fully instead of freezing part-way');
  frames(drive, 2);
  assert.ok(physics.isSleeping(body), 'then the car rests again');
});

test('a running engine, a seated driver or a deflating tire keeps a car out of the rest state; a physics without sleep never rests a body', () => {
  for (const setupCar of [
    ({ vehicle }) => vehicle.start('car'),
    ({ drive }) => drive.enter('car', 'driver', 'driver'),
    ({ drive }) => drive.damageTire('car', 'FL', { amount: 0.5, burst: true, cause: 'test' }),
  ]) {
    const physics = fakeVehiclePhysics({ sleeping: true });
    const ctx = setup({ physics, car: { tier: 'low' } });
    setupCar(ctx);
    frames(ctx.drive, 3);
    assert.equal(physics.sleeps, 0);
  }
  const plain = fakeVehiclePhysics();
  const { drive } = setup({ physics: plain, car: { tier: 'low' } });
  frames(drive, 3);
  plain.rays = 0;
  frames(drive, 1);
  assert.ok(plain.rays > 0, 'no sleep capability, no rest');
});
