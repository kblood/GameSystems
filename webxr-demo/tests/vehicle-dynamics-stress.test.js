import test from 'node:test';
import assert from 'node:assert/strict';
import asterSeats from '../../export/vehicles/aster_sedan.seats.json' with { type: 'json' };
import { createVehicleSystem } from '../../extensions/vehicle/index.js';
import { createVehicleDynamicsSystem } from '../../extensions/vehicle-dynamics/index.js';
import { createCannonPhysics } from '../src/vendor/extensions/adapters/physics-cannon.js';

const FIXED = 1 / 120;
const finiteState = state => [...state.position, ...state.quaternion, ...state.linear, ...state.angular]
  .every(Number.isFinite);

function makeCar({ motion = {}, wallZ = null, seats = undefined } = {}) {
  const physics = createCannonPhysics();
  physics.addBody({ type: 'box', size: [400, 0.2, 400] }, 0, { position: [0, -0.1, 0] },
    { contacts: false, group: 1 });
  if (wallZ !== null) physics.addBody({ type: 'box', size: [10, 5, 1] }, 0,
    { position: [0, 2.5, wallZ] }, { contacts: false, group: 1 });
  const vehicle = createVehicleSystem();
  vehicle.add('car', { massKg: 1530, wheelbase: 2.82 });
  const drive = createVehicleDynamicsSystem({ vehicle, physics });
  drive.add('car', { terrainMask: 1, motion, seats });
  return { physics, vehicle, drive };
}

function step(drive, vehicle, controls) {
  vehicle.setControls('car', { throttle: 0, brake: 0, steer: 0, gear: 1, handbrake: false, ...controls });
  drive.step(1 / 60);
}

test('handling sanity: reaches 100 km/h, stays below 140 km/h, brakes, then reverses', () => {
  const accel = makeCar();
  accel.vehicle.start('car');
  let timeTo100 = null, topSpeed = 0;
  for (let frame = 1; frame <= 60 * 16; frame++) {
    step(accel.drive, accel.vehicle, { throttle: 1 });
    const speed = accel.drive.state('car').speed;
    topSpeed = Math.max(topSpeed, speed);
    if (timeTo100 === null && speed >= 100 / 3.6) timeTo100 = frame / 60;
  }
  assert.ok(timeTo100 > 5 && timeTo100 < 14, `0–100 km/h time was ${timeTo100}s`);
  assert.ok(topSpeed > 27.78 && topSpeed < 38.89, `top speed was ${(topSpeed * 3.6).toFixed(1)} km/h`);

  const brake = makeCar({ motion: { linear: [0, 0, 100 / 3.6] } });
  brake.vehicle.start('car');
  let distance = 0, previousZ = brake.drive.state('car').position[2];
  for (let frame = 0; frame < 60 * 10; frame++) {
    step(brake.drive, brake.vehicle, { brake: 1 });
    const state = brake.drive.state('car');
    distance += Math.abs(state.position[2] - previousZ);
    previousZ = state.position[2];
    if (Math.abs(state.speed) < 0.05) break;
  }
  assert.ok(distance > 7 && distance < 22, `100 km/h braking distance was ${distance.toFixed(2)}m`);
  assert.ok(Math.abs(brake.drive.state('car').speed) < 0.05);

  const reverse = makeCar();
  reverse.vehicle.start('car');
  for (let frame = 0; frame < 60 * 4; frame++) step(reverse.drive, reverse.vehicle, { gear: -1, throttle: 1 });
  assert.ok(reverse.drive.state('car').speed < -2);
  assert.ok(reverse.drive.state('car').position[2] < -5);
});

test('30, 60 and 120 km/h wall impacts do not tunnel or produce non-finite/explosive motion', () => {
  for (const kmh of [30, 60, 120]) {
    const { vehicle, drive } = makeCar({ motion: { linear: [0, 0, kmh / 3.6] }, wallZ: 10 });
    vehicle.start('car');
    let maximumComponent = 0;
    for (let frame = 0; frame < 60; frame++) {
      step(drive, vehicle, {});
      const state = drive.state('car');
      assert.ok(finiteState(state), `${kmh} km/h impact produced non-finite state`);
      maximumComponent = Math.max(maximumComponent, ...state.linear.map(Math.abs), ...state.angular.map(Math.abs));
    }
    const state = drive.state('car');
    assert.ok(state.position[2] < 9, `${kmh} km/h car tunneled through the wall`);
    assert.ok(maximumComponent < 1.5 * (kmh / 3.6), `${kmh} km/h impact velocity spiked to ${maximumComponent}`);
  }
});

test('steady cornering at 8, 14 and 20 m/s stays finite and upright; handbrake turn settles', () => {
  for (const target of [8, 14, 20]) {
    const { vehicle, drive } = makeCar({ motion: { linear: [0, 0, target] } });
    vehicle.start('car');
    let minimumUp = 1;
    for (let frame = 0; frame < 60 * 5; frame++) {
      const current = drive.state('car');
      const error = target - current.speed;
      step(drive, vehicle, { throttle: Math.max(0, Math.min(1, error * 0.4)),
        brake: Math.max(0, Math.min(1, -error * 0.2)), steer: 0.28 });
      const state = drive.state('car');
      assert.ok(finiteState(state));
      const [x, , z] = state.quaternion;
      minimumUp = Math.min(minimumUp, 1 - 2 * (x * x + z * z));
    }
    assert.ok(minimumUp > 0.85, `${target} m/s corner rolled too far: up=${minimumUp}`);
    assert.ok(Math.abs(drive.state('car').speed - target) < 4);
  }

  const { vehicle, drive } = makeCar({ motion: { linear: [0, 0, 14] } });
  vehicle.start('car');
  for (let frame = 0; frame < 30; frame++) step(drive, vehicle, { steer: 0.4, throttle: 0.4, handbrake: true });
  for (let frame = 0; frame < 120; frame++) step(drive, vehicle, { steer: 0, throttle: 0.3 });
  const recovered = drive.state('car');
  assert.ok(finiteState(recovered));
  assert.ok(Math.abs(recovered.speed) > 2);
  assert.ok(recovered.quaternion[0] ** 2 + recovered.quaternion[2] ** 2 < 0.1);
});

test('MINIMAL cars remain finite over a tilted support plane and do not allocate rigid bodies', () => {
  const physics = createCannonPhysics();
  const angle = 8 * Math.PI / 180;
  physics.addBody({ type: 'box', size: [100, 0.2, 100] }, 0,
    { position: [0, -0.1, 0], quaternion: [Math.sin(angle / 2), 0, 0, Math.cos(angle / 2)] },
    { contacts: false, group: 1 });
  const vehicle = createVehicleSystem();
  const drive = createVehicleDynamicsSystem({ vehicle, physics });
  vehicle.add('minimal', { position: [0, 0, 0] });
  drive.add('minimal', { tier: 'minimal', terrainMask: 1 });
  assert.equal(drive.body('minimal'), null);
  for (let frame = 0; frame < 600; frame++) drive.step(FIXED);
  assert.ok(finiteState(drive.state('minimal')));
  assert.equal(drive.body('minimal'), null);
});

test('moving cars refuse entry; remove and dispose are rejected mid-step and succeed after it', () => {
  const { physics, vehicle, drive } = makeCar({ motion: { linear: [0, 0, 3] }, seats: asterSeats });
  assert.deepEqual(drive.enter('car', 'alex', 'driver'), { ok: false, reason: 'unsafe-pose' });
  assert.deepEqual(drive.state('car').occupants, {});
  const body = drive.body('car');
  physics.onStep(() => {
    assert.throws(() => drive.remove('car'), /Vehicle dynamics is stepping/);
    assert.throws(() => drive.dispose(), /Vehicle dynamics is stepping/);
  });
  drive.step(FIXED);
  assert.equal(drive.body('car'), body);
  assert.equal(drive.remove('car'), true);
  drive.dispose();
  vehicle.dispose();
});

test('high-speed ramp contact and airborne landing keep the chassis finite and bounded', () => {
  const { physics, vehicle, drive } = makeCar({ motion: { linear: [0, 0, 25] } });
  const angle = 14 * Math.PI / 180;
  physics.addBody({ type: 'box', size: [10, 0.2, 12] }, 0,
    { position: [0, 1.5, 20], quaternion: [Math.sin(angle / 2), 0, 0, Math.cos(angle / 2)] },
    { contacts: false, group: 1 });
  vehicle.start('car');
  let maximumComponent = 0;
  for (let frame = 0; frame < 60 * 3; frame++) {
    step(drive, vehicle, {});
    const state = drive.state('car');
    assert.ok(finiteState(state));
    maximumComponent = Math.max(maximumComponent, ...state.linear.map(Math.abs), ...state.angular.map(Math.abs));
  }
  assert.ok(maximumComponent < 50, `ramp landing motion spiked to ${maximumComponent}`);

  const jump = makeCar({ motion: { linear: [0, 6, 25] } });
  jump.vehicle.start('car');
  let peakHeight = 0;
  for (let frame = 0; frame < 60 * 3; frame++) {
    step(jump.drive, jump.vehicle, {});
    const state = jump.drive.state('car');
    assert.ok(finiteState(state));
    peakHeight = Math.max(peakHeight, state.position[1]);
    maximumComponent = Math.max(maximumComponent, ...state.linear.map(Math.abs), ...state.angular.map(Math.abs));
  }
  assert.ok(peakHeight > 1, `airborne car did not rise (peak y=${peakHeight})`);
  assert.ok(maximumComponent < 50);
});

test('equal-time irregular frame chunks preserve fixed-step state and tire/body momentum through tier changes', () => {
  function run(irregular) {
    const { vehicle, drive } = makeCar({ motion: { linear: [0, 0, 14], angular: [0.2, 0.3, 0] } });
    vehicle.start('car');
    vehicle.setControls('car', { throttle: 0.45, steer: 0.3, gear: 1 });
    for (let frame = 0; frame < 60; frame++) {
      if (irregular) {
        drive.step(0.003);
        drive.step(0.005);
        drive.step(1 / 60 - 0.008);
      } else drive.step(1 / 60);
    }
    const before = drive.state('car');
    drive.setTier('car', 'minimal');
    drive.step(1 / 120);
    const airborne = drive.state('car');
    drive.setTier('car', 'high');
    const promoted = drive.state('car');
    for (const key of ['position', 'quaternion', 'linear', 'angular']) {
      const error = Math.hypot(...airborne[key].map((value, i) => value - promoted[key][i]));
      assert.ok(error < 1e-8, `${key} momentum changed during MINIMAL → HIGH promotion`);
    }
    return before;
  }
  const regular = run(false), irregular = run(true);
  for (const key of ['position', 'quaternion', 'linear', 'angular']) {
    const error = Math.hypot(...regular[key].map((value, i) => value - irregular[key][i]));
    assert.ok(error < 1e-8, `${key} differed by ${error} across frame chunking`);
  }
});

