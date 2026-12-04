import test from 'node:test';
import assert from 'node:assert/strict';
import asterSeats from '../../export/vehicles/aster_sedan.seats.json' with { type: 'json' };
import { createVehicleSystem } from '../../extensions/vehicle/index.js';
import { CRASH_TILT_HOLD_S, CRASH_TILT_RATE, createVehicleDynamicsSystem, VEHICLE_DYNAMICS_STEP as H } from '../../extensions/vehicle-dynamics/index.js';
import { rotate } from '../../extensions/vehicle-dynamics/math.js';
import { fakeVehiclePhysics } from './helpers/vehicle-dynamics-physics.js';

// A head-on pair of box chassis meets above both centres of mass and pivots into a wedge (one nose climbs the other): while a car
// touches another vehicle its pitch and roll rate is limited, its yaw rate is not, and a car touching anything else is never limited.
function pair(options = {}) {
  const physics = fakeVehiclePhysics();
  const vehicle = createVehicleSystem({ emit() {} });
  const drive = createVehicleDynamicsSystem({ vehicle, physics, ...options });
  for (const [id, x] of [['a', 0], ['b', 6]]) {
    vehicle.add(id);
    drive.add(id, { terrainMask: 1, seats: asterSeats, motion: { position: [x, 0.3, 0] } });
  }
  return { physics, drive, a: drive.body('a'), b: drive.body('b') };
}

// Spins car a nose-up (about its right axis) at 3 rad/s and yaws it at 2 rad/s, reports `contact` and returns the spin after one tick.
function spinAfter({ physics, drive, a }, contact) {
  physics.setVelocity(a, [0, 0, 0], [3, 2, 0]);
  if (contact) physics.contact({ a, speed: 1, point: [0, 0.9, 2.3], normal: [0, 0, -1], ...contact });
  drive.step(H);
  const { angular } = physics.velocity(a);
  const up = rotate(physics.pose(a).quaternion, [0, 1, 0]);
  const yaw = angular.reduce((sum, w, i) => sum + w * up[i], 0);
  return { tilt: Math.hypot(...angular.map((w, i) => w - yaw * up[i])), yaw };
}

test('contact with another vehicle limits pitch and roll rate but keeps the yaw rate', () => {
  const world = pair();
  const { tilt, yaw } = spinAfter(world, { b: world.b });
  assert.ok(tilt <= CRASH_TILT_RATE + 1e-9, `tilt rate ${tilt}`);
  assert.ok(Math.abs(yaw - 2) < 0.05, `yaw rate ${yaw}`);
});

test('a vehicle tagged by its userData (a kinematic stand-in) counts as another vehicle', () => {
  const world = pair();
  assert.ok(spinAfter(world, { b: { userData: { vehicleId: 'proxy' } } }).tilt <= CRASH_TILT_RATE + 1e-9);
});

test('contact with the ground, a wall or nothing never limits the tilt (jumps, ramps and rollovers stay free)', () => {
  for (const contact of [null, { b: null }, { b: { userData: { surface: 'concrete' } } }]) {
    assert.ok(spinAfter(pair(), contact).tilt > 2.5, JSON.stringify(contact));
  }
});

test('the limit holds briefly after the contact ends, then releases', () => {
  const world = pair();
  spinAfter(world, { b: world.b });
  assert.ok(spinAfter(world).tilt <= CRASH_TILT_RATE + 1e-9, 'still held on the next tick');
  for (let t = 0; t < CRASH_TILT_HOLD_S + 0.05; t += H) world.drive.step(H);
  assert.ok(spinAfter(world).tilt > 2.5, 'released after the hold');
});

test('crashTiltRate null turns the guard off and a custom rate is honoured', () => {
  const off = pair({ crashTiltRate: null });
  assert.ok(spinAfter(off, { b: off.b }).tilt > 2.5);
  const custom = pair({ crashTiltRate: 0.25 });
  assert.ok(spinAfter(custom, { b: custom.b }).tilt <= 0.25 + 1e-9);
  assert.throws(() => pair({ crashTiltRate: -1 }), RangeError);
});
