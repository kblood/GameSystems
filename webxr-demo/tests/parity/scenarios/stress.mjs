// The existing vehicle-dynamics stress cases (airborne landing, handbrake turn, tier promotion, frame-chunk and run-to-run
// determinism) plus a lateral trip test for rollover.
import { makeRig, H, G, KMH, SHORT, loadModel, planar, attitude, wrap, hyp, rng } from '../lib/rig.mjs';

const deg = 180 / Math.PI;
const STATE_KEYS = ['position', 'quaternion', 'linear', 'angular'];
const distance = (a, b) => Math.max(...STATE_KEYS.map(key => hyp(...a[key].map((v, i) => v - b[key][i]))));

async function scriptedDrive(backend, { seed = 1, chunking = false, ticks = 480 } = {}) {
  const random = rng(seed);
  const rig = await makeRig(backend, { cars: [{ id: 'car', model: 'aster_sedan', motion: { linear: [0, 0, 14], angular: [0.2, 0.3, 0] } }] });
  const car = rig.car();
  car.controls({ throttle: 0.45, steer: 0.3 });
  for (let i = 0; i < ticks; i++) {
    if (i % 60 === 0) car.controls({ throttle: random(), steer: random() * 0.6 - 0.3, brake: random() < 0.2 ? random() : 0 });
    if (chunking) { rig.drive.step(0.003); rig.drive.step(0.005); rig.drive.step(H - 0.008); rig.tick++; } else rig.advance();
  }
  const s = car.state();
  rig.dispose();
  return s;
}

export const scenarios = [
  { id: 'landing', perModel: true, models: ['aster_sedan', 'halden_suv'], async run({ backend }, model) {
    const p = SHORT[model];
    const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 6, 25] } }] });
    const car = rig.car();
    car.controls({});
    let peakY = 0, peak = 0, finite = true, peakPitch = 0;
    rig.run(4, () => {
      const s = car.state();
      peakY = Math.max(peakY, s.position[1]); peak = Math.max(peak, ...s.linear.map(Math.abs), ...s.angular.map(Math.abs));
      peakPitch = Math.max(peakPitch, Math.abs(attitude(s.quaternion).pitch));
      if (![...s.position, ...s.linear, ...s.angular].every(Number.isFinite)) finite = false;
    });
    const s = car.state();
    const metrics = { [`${p}.landing.peakHeightM`]: peakY, [`${p}.landing.peakComponent`]: peak, [`${p}.landing.peakPitchDeg`]: peakPitch * deg,
      [`${p}.landing.finalRootY`]: s.position[1], [`${p}.landing.finalSpeed`]: planar(s), [`${p}.landing.damage`]: 1 - s.health,
      [`${p}.landing.finite`]: finite ? 1 : 0 };
    rig.dispose();
    // Ballistic apex: v^2 / 2g above the launch height, ignoring drag (tires are airborne).
    return { metrics, refs: { [`${p}.landing.peakHeightM`]: 36 / (2 * G), [`${p}.landing.finalRootY`]: 0 }, bounds: { [`${p}.landing.peakComponent`]: [0, 50] } };
  } },

  { id: 'handbrake-turn', perModel: true, models: ['aster_sedan', 'halden_suv'], async run({ backend }, model) {
    const p = SHORT[model];
    const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, 14] } }] });
    const car = rig.car();
    let peakSlide = 0, turned = 0;
    car.controls({ steer: 0.4, throttle: 0.4, handbrake: true });
    rig.run(0.5, () => {
      const s = car.state();
      peakSlide = Math.max(peakSlide, Math.abs(wrap(Math.atan2(s.linear[0], s.linear[2]) - attitude(s.quaternion).heading)));
    });
    turned = Math.abs(attitude(car.state().quaternion).heading);
    car.controls({ steer: 0, throttle: 0.3, handbrake: false });
    rig.run(1, () => {});
    const s = car.state(), a = attitude(s.quaternion);
    const metrics = { [`${p}.hbturn.turnedDeg`]: turned * deg, [`${p}.hbturn.peakSlideDeg`]: peakSlide * deg,
      [`${p}.hbturn.recoveredSpeed`]: Math.abs(s.speed), [`${p}.hbturn.tilt`]: 1 - a.up, [`${p}.hbturn.finite`]: s.position.every(Number.isFinite) ? 1 : 0 };
    rig.dispose();
    return { metrics, refs: {}, bounds: { [`${p}.hbturn.tilt`]: [0, 0.1], [`${p}.hbturn.recoveredSpeed`]: [2, Infinity] } };
  } },

  { id: 'trip', perModel: true, models: ['halden_suv', 'aster_sedan'], async run({ backend }, model) {
    // Sliding sideways into a 0.45 m kerb: the lowest sideways speed that rolls the car over (roll > 60 deg).
    const p = SHORT[model];
    const attempt = async side => {
      const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [side, 0, 0.5] } }] });
      rig.physics.addBody({ type: 'box', size: [0.4, 0.45, 60] }, 0, { position: [1.9, 0.225, 0] }, { contacts: false, group: 1 });
      const car = rig.car();
      car.controls({});
      let maxRoll = 0;
      rig.run(5, () => { maxRoll = Math.max(maxRoll, Math.abs(attitude(car.state().quaternion).roll)); });
      const rolled = attitude(car.state().quaternion).up < 0.5;
      rig.dispose();
      return { rolled, maxRoll };
    };
    let threshold = null, roll10 = 0;
    for (let v = 3; v <= 15; v += 1) {
      const r = await attempt(v);
      if (v === 9) roll10 = r.maxRoll;
      if (r.rolled && threshold === null) { threshold = v; break; }
    }
    return { metrics: { [`${p}.trip.rollSpeedMps`]: threshold ?? 99, [`${p}.trip.rollAt9Deg`]: roll10 * deg }, refs: {} };
  } },

  { id: 'determinism', async run({ backend }) {
    const a = await scriptedDrive(backend), b = await scriptedDrive(backend);
    const chunked = await scriptedDrive(backend, { chunking: true });
    const other = await scriptedDrive(backend, { seed: 2 });
    // Same seed, same world construction: bit-identical. Equal-time irregular frame chunks consume the same fixed ticks.
    return { metrics: { 'determinism.repeatError': distance(a, b), 'determinism.chunkingError': distance(a, chunked),
      'determinism.seedSensitivity': distance(a, other) },
      refs: {}, bounds: { 'determinism.repeatError': [0, 1e-9], 'determinism.chunkingError': [0, 1e-6], 'determinism.seedSensitivity': [1e-3, Infinity] } };
  } },

  { id: 'tier-switch', async run({ backend }) {
    // MINIMAL -> HIGH promotion hands the full pose and momentum to a new rigid body.
    const rig = await makeRig(backend, { cars: [{ id: 'car', model: 'aster_sedan', motion: { linear: [0, 0, 14], angular: [0.2, 0.3, 0] } }] });
    const car = rig.car();
    car.controls({ throttle: 0.45, steer: 0.3 });
    rig.run(1, () => {});
    rig.drive.setTier('car', 'minimal');
    rig.advance(1);
    const before = car.state();
    rig.drive.setTier('car', 'high');
    const after = car.state();
    rig.dispose();
    return { metrics: { 'tier.promotionError': distance(before, after) }, refs: { 'tier.promotionError': 0 },
      bounds: { 'tier.promotionError': [0, 1e-4] } };
  } },
];
