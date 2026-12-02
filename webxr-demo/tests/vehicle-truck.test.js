import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createVehicleSystem, loadVehicleDefinition } from '../../extensions/vehicle/index.js';
import { createVehicleDynamicsSystem } from '../../extensions/vehicle-dynamics/index.js';
import { dynamicsTuning } from '../../extensions/vehicle/dynamics-tuning.js';
import { resolveBackend } from './parity/lib/backends.mjs';

const json = name => readFileSync(new URL(`../../export/vehicles/${name}`, import.meta.url), 'utf8');
const truck = () => loadVehicleDefinition(json('tolvan_box.vehicle.json'), json('tolvan_box.seats.json'));
const aster = () => loadVehicleDefinition(json('aster_sedan.vehicle.json'), json('aster_sedan.seats.json'));
const PAYLOAD = { id: 'pallets', sizeM: [2.0, 1.6, 4.8], massKg: 1500 };

async function track(backend) {
  const physics = await backend.create();
  physics.addBody({ type: 'box', size: [2000, 0.2, 2000] }, 0, { position: [0, -0.1, 0] },
    { contacts: false, group: 1, userData: { surface: 'asphalt' } });
  return physics;
}

async function setup(backend, definition = truck(), { tier = 'high', motion, payload = false } = {}) {
  const vehicle = createVehicleSystem();
  vehicle.add('v', { definition });
  if (payload) {
    vehicle.setPart('v', definition.cargo.part, 1);
    vehicle.step(3);
    assert.equal(vehicle.storeCargo('v', PAYLOAD).ok, true);
    vehicle.setPart('v', definition.cargo.part, 0);
    vehicle.step(3);
  }
  const physics = await track(backend);
  const drive = createVehicleDynamicsSystem({ vehicle, physics });
  drive.add('v', { terrainMask: 1, tier, motion });
  vehicle.start('v');
  return { vehicle, drive, physics, state: () => drive.state('v'),
    inputs: controls => vehicle.setControls('v', { handbrake: false, ...controls }) };
}

const step = (drive, seconds) => { for (let i = 0; i < Math.round(seconds * 60); i++) drive.step(1 / 60); };
const upness = ([x, , z]) => 1 - 2 * (x * x + z * z);

/** Hold a speed with throttle/brake while applying `steer`; returns the lowest body up-component seen. */
function drive(rig, { speed, steer = () => 0, seconds }) {
  let up = 1, lifted = 0;
  for (let frame = 0; frame < seconds * 60; frame++) {
    const s = rig.state();
    const error = speed - s.speed;
    rig.inputs({ throttle: Math.max(0, Math.min(1, error * 0.5)), brake: Math.max(0, Math.min(1, -error * 0.3)), steer: steer(frame / 60) });
    rig.drive.step(1 / 60);
    const after = rig.state();
    up = Math.min(up, upness(after.quaternion));
    lifted = Math.max(lifted, after.wheels.filter(w => !w.grounded).length);
  }
  return { up, lifted };
}

async function brakingDistance(backend, definition, kmh) {
  const v = kmh / 3.6;
  const rig = await setup(backend, definition, { motion: { linear: [0, 0, v] } });
  rig.inputs({ throttle: 0, brake: 0 });
  step(rig.drive, 0.5);
  const z0 = rig.state().position[2];
  rig.inputs({ throttle: 0, brake: 1 });
  let frames = 0;
  while (rig.state().speed > 0.05 && frames++ < 60 * 20) rig.drive.step(1 / 60);
  return { distance: rig.state().position[2] - z0, lateral: Math.abs(rig.state().position[0]) };
}

test('Tolvan box truck loads as a two-axle, two-door, rear-drive 6 t vehicle with a 1.5 t cargo hold', () => {
  const definition = truck();
  const t = definition.dynamics;
  assert.equal(definition.id, 'tolvan_box');
  assert.equal(t.massKg, 6000);
  assert.equal(t.rearDrive, 1);
  assert.equal(Object.values(definition.parts).filter(part => part.kind === 'door').length, 2);
  assert.equal(definition.parts.tailgate.node, 'RollDoor');
  assert.deepEqual(definition.seats.seats.map(seat => seat.id).sort(), ['driver', 'front-passenger']);
  assert.ok(definition.cargo.capacityL > 20000, 'the box holds over 20 m3');
  assert.equal(definition.fuel.kind, 'diesel');
  // Static stability factor T / 2h: well below a car (~1.4) but above a tip-on-flat-ground hazard (~0.7).
  const ssf = t.trackM / (2 * t.centerM[1]);
  assert.ok(ssf > 0.72 && ssf < 0.95, `SSF ${ssf}`);
  assert.ok(aster().dynamics.trackM / (2 * aster().dynamics.centerM[1]) > 1.3);
  // Defaults keep existing cars front-wheel drive with their old chassis collider.
  assert.equal(aster().dynamics.rearDrive, 0);
  assert.equal(dynamicsTuning().chassisClearance, 0.55);
  assert.throws(() => dynamicsTuning({ rearDrive: 1.2 }), RangeError);
});

for (const name of ['cannon', 'jolt']) {
  const backend = await resolveBackend(name);
  const check = (description, run) => test(description + ' [' + name + ']', t => run({
    async create(options) {
      const physics = await backend.create(options);
      t.after(() => physics.dispose?.());
      return physics;
    },
  }));
  check('loading the cargo hold raises the chassis mass and removing it restores the empty mass', async backend => {
    const definition = truck();
    const vehicle = createVehicleSystem();
    vehicle.add('v', { definition });
    const physics = await track(backend);
    const drive = createVehicleDynamicsSystem({ vehicle, physics });
    drive.add('v', { terrainMask: 1, tier: 'high' });
    vehicle.start('v');
    step(drive, 0.5);
    const bodyMass = () => drive.body('v').mass;
    assert.equal(drive.state('v').massKg, 6000);
    assert.equal(bodyMass(), 6000);
    assert.equal(vehicle.storeCargo('v', PAYLOAD).reason, 'cargo-inaccessible');
    vehicle.setPart('v', 'tailgate', 1);
    step(drive, 3);
    assert.equal(vehicle.storeCargo('v', PAYLOAD).ok, true);
    step(drive, 0.2);
    assert.equal(drive.state('v').massKg, 7500);
    assert.equal(bodyMass(), 7500);
    // Laden, the truck still rides on all four wheels within its suspension travel.
    step(drive, 1.5);
    const laden = drive.state('v');
    assert.equal(laden.wheels.filter(w => w.grounded).length, 4);
    assert.ok(laden.wheels.every(w => w.compressionM > 0.08 && w.compressionM < 0.2), JSON.stringify(laden.wheels.map(w => w.compressionM)));
    assert.equal(vehicle.takeCargo('v', 'pallets').ok, true);
    step(drive, 0.2);
    assert.equal(drive.state('v').massKg, 6000);
  });

  check('rear-wheel drive pulls away slower than a car and tops out below 100 km/h', async backend => {
    const rig = await setup(backend);
    rig.inputs({ throttle: 1 });
    step(rig.drive, 4);
    const early = rig.state();
    assert.ok(early.driveForceN > 0);
    assert.ok(early.speed > 4 && early.speed < 11, `speed after 4 s: ${early.speed}`);
    step(rig.drive, 36);
    const fast = rig.state();
    assert.ok(fast.gear >= 4, `gear ${fast.gear}`);
    assert.ok(fast.speed > 22 && fast.speed < 30, `top speed ${fast.speed}`);
    assert.ok(Math.abs(fast.position[0]) < 0.5, 'tracks straight');
  });

  check('the laden truck is stable at 90 km/h on a straight and through a lane change', async backend => {
    const rig = await setup(backend, truck(), { payload: true, motion: { linear: [0, 0, 25] } });
    const straight = drive(rig, { speed: 25, seconds: 6 });
    assert.ok(straight.up > 0.995 && straight.lifted === 0);
    assert.ok(Math.abs(rig.state().position[0]) < 0.3 && Math.abs(rig.state().angular[1]) < 0.02);
    const change = drive(rig, { speed: 25, seconds: 6, steer: time => time < 1 ? 0.12 : time < 2 ? -0.12 : 0 });
    assert.ok(change.up > 0.96, `lane change up ${change.up}`);
    assert.ok(change.lifted === 0);
    assert.ok(Math.abs(rig.state().angular[1]) < 0.03, 'settles without oscillating');
  });

  check('a gentle corner stays upright but an abrupt full-lock turn at speed tips the laden truck', async backend => {
    const gentle = await setup(backend, truck(), { payload: true, motion: { linear: [0, 0, 9] } });
    const corner = drive(gentle, { speed: 9, seconds: 6, steer: time => time > 1 ? 0.5 : 0 });
    assert.ok(corner.up > 0.95, `gentle corner up ${corner.up}`);
    const harsh = await setup(backend, truck(), { payload: true, motion: { linear: [0, 0, 20] } });
    const swerve = drive(harsh, { speed: 20, seconds: 4, steer: time => time > 0.5 ? 1 : 0 });
    assert.ok(swerve.lifted >= 2, 'the inside wheels leave the road');
    assert.ok(swerve.up < 0.5, `harsh turn up ${swerve.up}`);
    // The car survives the same manoeuvre: it slides instead of rolling.
    const car = await setup(backend, aster(), { motion: { linear: [0, 0, 20] } });
    assert.ok(drive(car, { speed: 20, seconds: 4, steer: time => time > 0.5 ? 1 : 0 }).up > 0.8);
  });

  check('the truck needs a clearly longer stop than a car and stays straight under full braking', async backend => {
    const car = await brakingDistance(backend, aster(), 80);
    const empty = await brakingDistance(backend, truck(), 80);
    assert.ok(empty.distance > car.distance * 1.25, `truck ${empty.distance} m vs car ${car.distance} m`);
    assert.ok(empty.distance > 32 && empty.distance < 55, `truck stop ${empty.distance} m`);
    assert.ok(empty.lateral < 0.3);
  });

  check('the truck chassis is much sturdier than a car in the same rigid-wall hit', async backend => {
    async function wallLoss(definition) {
      const vehicle = createVehicleSystem();
      vehicle.add('v', { definition });
      const physics = await backend.create({ gravity: false });
      const drive = createVehicleDynamicsSystem({ vehicle, physics });
      drive.add('v', { terrainMask: 0, tier: 'high', motion: { linear: [0, 0, 50 / 3.6] } });
      const front = definition.dimensionsM ? definition.dimensionsM[2] / 2 : 2.5;
      physics.addBody({ type: 'box', size: [8, 6, 1] }, 0, { position: [0, 1.5, front + 1.2] }, { contacts: false });
      for (let i = 0; i < 90; i++) drive.step(1 / 120);
      return 1 - drive.state('v').health;
    }
    const car = await wallLoss(aster()), lorry = await wallLoss(truck());
    assert.ok(car > 0.1, `car loss ${car}`);
    assert.ok(lorry > 0 && lorry < car / 3, `truck loss ${lorry} vs car ${car}`);
  });
}
