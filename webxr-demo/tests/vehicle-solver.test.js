// Solver behaviour of the raycast-wheel vehicle stack on the real exported cars: static friction hold, rollover threshold,
// top speed and launch. Runs on cannon and (when the build has it) Jolt through the parity rig.
import test from 'node:test';
import assert from 'node:assert/strict';
import { resolveBackend, BackendUnavailable } from './parity/lib/backends.mjs';
import { makeRig, loadModel, planar, attitude, axisAngle, qmul, rotate, G, KMH, MODELS } from './parity/lib/rig.mjs';
import { staticStability, topSpeed } from './parity/lib/analytic.mjs';

const deg = 180 / Math.PI;
const backends = [];
for (const name of ['cannon', 'jolt']) {
  try { backends.push(await resolveBackend(name)); } catch (error) { if (!(error instanceof BackendUnavailable)) throw error; }
}
assert.ok(backends.some(b => b.name === 'cannon'));
const each = (title, fn, { only } = {}) => {
  for (const backend of backends) if (!only || only.includes(backend.name)) test(`${title} [${backend.name}]`, () => fn(backend));
};

/** A car resting on a slab through the origin tilted `degrees` (facing uphill, or downhill): distance rolled in `seconds`. */
async function slope(backend, model, degrees, controls, { down = false, grip, seconds = 10, tier = 'high' } = {}) {
  const q = axisAngle([1, 0, 0], -degrees / deg), n = rotate(q, [0, 1, 0]), carQ = down ? qmul(axisAngle(n, Math.PI), q) : q;
  const rig = await makeRig(backend, { cars: [{ id: 'car', model, position: n.map(x => x * 0.03), motion: { quaternion: carQ },
    tierOverride: tier }], ground: false, tuning: grip === undefined ? null : { grip } });
  rig.physics.addBody({ type: 'box', size: [40, 0.4, 400] }, 0, { position: n.map(x => -0.2 * x), quaternion: q },
    { contacts: false, group: 1, userData: { surface: 'asphalt' } });
  const car = rig.car();
  car.controls(controls);
  rig.run(1, () => {});
  const start = car.state().position;
  rig.run(seconds, () => {});
  const s = car.state();
  const out = { moved: Math.hypot(s.position[0] - start[0], s.position[1] - start[1], s.position[2] - start[2]), speed: planar(s) };
  rig.dispose();
  return out;
}

each('static friction: the foot brake and the handbrake hold a car on a slope', async backend => {
  for (const model of ['aster_sedan', 'halden_suv']) {
    for (const degrees of [10, 20]) {
      const braked = await slope(backend, model, degrees, { brake: 1 });
      assert.ok(braked.moved < 0.02 && braked.speed < 0.02, `${model} ${degrees} deg foot brake moved ${braked.moved} m`);
      const hand = await slope(backend, model, degrees, { handbrake: true });
      assert.ok(hand.moved < 0.02 && hand.speed < 0.02, `${model} ${degrees} deg handbrake moved ${hand.moved} m`);
    }
    const downhill = await slope(backend, model, 20, { handbrake: true }, { down: true });
    assert.ok(downhill.moved < 0.02, `${model} handbrake facing downhill moved ${downhill.moved} m`);
  }
});

each('static friction: the handbrake holds 30 % on wet asphalt and slides beyond the friction limit', async backend => {
  for (const model of ['aster_sedan', 'halden_suv']) {
    const wet17 = await slope(backend, model, 17, { handbrake: true }, { grip: 0.7 });
    assert.ok(wet17.moved < 0.02, `${model} wet 17 deg (30 %) moved ${wet17.moved} m`);
    const wet30 = await slope(backend, model, 30, { handbrake: true }, { grip: 0.7 });
    assert.ok(wet30.moved > 5, `${model} wet 30 deg should slide, moved ${wet30.moved} m`);
    // Released it rolls: the hold is the brake, not a parking lock.
    const free = await slope(backend, model, 10, {}, { seconds: 4 });
    assert.ok(free.moved > 5, `${model} free roll moved ${free.moved} m`);
  }
}, { only: ['cannon'] });

each('static friction: a light pedal cannot hold what the brake cannot carry, and the hold is on every rigid tier', async backend => {
  const light = await slope(backend, 'aster_sedan', 10, { brake: 0.1 }, { seconds: 6 });
  assert.ok(light.moved > 1, `brake 0.1 moved only ${light.moved} m`);
  for (const tier of ['medium', 'low']) {
    const held = await slope(backend, 'aster_sedan', 10, { brake: 1 }, { tier });
    assert.ok(held.moved < 0.05, `${tier} tier foot brake moved ${held.moved} m`);
  }
}, { only: ['cannon'] });

each('static friction does not slow a launch from standstill', async backend => {
  async function launch(preBrakeSeconds, degrees = 0) {
    const q = axisAngle([1, 0, 0], -degrees / deg), n = rotate(q, [0, 1, 0]);
    const rig = await makeRig(backend, { cars: [{ id: 'car', model: 'aster_sedan', position: n.map(x => x * 0.03), motion: { quaternion: q } }],
      ground: false });
    rig.physics.addBody({ type: 'box', size: [40, 0.4, 600] }, 0, { position: n.map(x => -0.2 * x), quaternion: q },
      { contacts: false, group: 1, userData: { surface: 'asphalt' } });
    const car = rig.car();
    car.controls({ brake: 1, handbrake: true });
    rig.run(preBrakeSeconds, () => {});
    const held = planar(car.state());
    car.controls({ throttle: 1 });
    let t60 = null;
    const start = rig.seconds();
    rig.run(12, r => { if (planar(car.state()) >= 60 * KMH) { t60 = r.seconds() - start; return true; } });
    rig.dispose();
    return { held, t60 };
  }
  const cold = await launch(0.01), held = await launch(2);
  assert.ok(held.held < 0.02);
  assert.ok(Math.abs(held.t60 - cold.t60) / cold.t60 < 0.03, `0-60 ${held.t60} after a hold against ${cold.t60} without`);
  // Uphill (10 deg costs 1.7 m/s^2 of the launch): a launch out of a 2 s hold matches one that starts the instant the pedal is released.
  const uphillCold = await launch(0.01, 10), uphillHeld = await launch(2, 10);
  assert.ok(uphillHeld.held < 0.02 && uphillHeld.t60 !== null);
  assert.ok(Math.abs(uphillHeld.t60 - uphillCold.t60) / uphillCold.t60 < 0.05, `uphill 0-60 ${uphillHeld.t60} after a hold against ${uphillCold.t60}`);
}, { only: ['cannon'] });

/** Ramps a lateral load through the COM at 0.05 g/s on a car with grip 3 (friction cannot cap it) and holds the heading. */
async function rollover(backend, model) {
  const d = loadModel(model).dynamics;
  const rig = await makeRig(backend, { cars: [{ id: 'car', model }], tuning: { grip: 3 } });
  const car = rig.car(), body = rig.drive.body('car');
  rig.run(1.5, () => {});
  let lift = null, tip = null;
  rig.run(45, r => {
    const aG = 0.05 * Math.max(0, r.seconds() - 1.5), s = car.state(), a = attitude(s.quaternion);
    if (lift === null && s.wheels.filter(w => !w.grounded).length >= 2) lift = aG;
    if (Math.abs(a.roll) > 45 / deg) { tip = aG; return true; }
    const c = rotate(s.quaternion, [0, d.centerM[1], 0]);
    rig.physics.applyForce(body, [d.massKg * G * aG, 0, 0], [s.position[0] + c[0], s.position[1] + c[1], s.position[2] + c[2]]);
    rig.physics.applyTorque(body, [0, -2 * d.massKg * (25 * a.heading + 10 * s.angular[1]), 0]);
  });
  rig.dispose();
  return { lift, tip, ref: staticStability(d.trackM, d.centerM[1]) };
}

each('rollover: wheels lift and the car tips at the static stability factor, and the halden is the most prone', async backend => {
  const results = {};
  for (const model of MODELS) {
    const r = results[model] = await rollover(backend, model);
    assert.ok(r.lift >= 0.97 * r.ref && r.lift <= 1.05 * r.ref, `${model} lifts at ${r.lift} g against ${r.ref}`);
    assert.ok(r.tip >= 0.97 * r.ref && r.tip <= 1.08 * r.ref, `${model} tips at ${r.tip} g against ${r.ref}`);
  }
  const others = MODELS.filter(m => m !== 'halden_suv').map(m => results[m].lift);
  assert.ok(results.halden_suv.lift < Math.min(...others) - 0.15, 'halden lifts first');
}, { only: ['cannon'] });

each('rollover: the same threshold on this backend', async backend => {
  const r = await rollover(backend, 'halden_suv');
  assert.ok(r.lift >= 0.97 * r.ref && r.lift <= 1.05 * r.ref && r.tip <= 1.08 * r.ref, `halden lift ${r.lift} tip ${r.tip} ref ${r.ref}`);
}, { only: ['jolt'] });

async function topKmh(backend, model, tuning = null) {
  const rig = await makeRig(backend, { cars: [{ id: 'car', model }], tuning });
  const car = rig.car();
  car.controls({ throttle: 1 });
  let sum = 0, n = 0;
  rig.run(75, r => { if (r.seconds() > 70) { sum += planar(car.state()); n++; } });
  const out = { kmh: sum / n / KMH, gear: car.state().gear };
  rig.dispose();
  return out;
}

each('top speed reaches the torque/drag balance in the top gear for every model', async backend => {
  for (const model of MODELS) {
    const ref = topSpeed(loadModel(model).dynamics) / KMH, r = await topKmh(backend, model);
    assert.ok(r.kmh >= 0.97 * ref && r.kmh <= 1.005 * ref, `${model} tops out at ${r.kmh} km/h against ${ref}`);
    if (model === 'vireo_coupe') assert.equal(r.gear, 6, 'the vireo reaches its sixth gear (it stayed in fifth at 238.6 km/h)');
  }
}, { only: ['cannon'] });

each('a shift point above the torque fall-off cannot pin the car in a lower gear', async backend => {
  // The vireo shipped with shiftUpRpm 6700 while its 5th gear stops pulling at about 6600 rpm and topped out at 238.6 km/h.
  const ref = topSpeed(loadModel('vireo_coupe').dynamics) / KMH;
  const r = await topKmh(backend, 'vireo_coupe', { shiftUpRpm: 7000 });
  assert.ok(r.kmh >= 0.97 * ref, `vireo with shiftUpRpm 7000 tops out at ${r.kmh} km/h against ${ref}`);
}, { only: ['cannon'] });
