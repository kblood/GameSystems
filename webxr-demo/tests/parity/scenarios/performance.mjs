// Straight-line performance: acceleration, top speed, 100-0 braking, reverse governor.
import { makeRig, H, G, KMH, SHORT, loadModel, planar, attitude, window as avgWindow, wrap } from '../lib/rig.mjs';
import { topSpeed, brakeStop } from '../lib/analytic.mjs';

const deg = 180 / Math.PI;

export const scenarios = [
  { id: 'accel', perModel: true, async run({ backend }, model) {
    const p = SHORT[model], d = loadModel(model).dynamics;
    const rig = await makeRig(backend, { cars: [{ id: 'car', model }] });
    const car = rig.car();
    car.controls({ throttle: 1 });
    let t60 = null, t100 = null, d100 = null, peakPitch = 0, peakSlip = 0, maxLateral = 0;
    const tail = avgWindow(5), start = car.state().position;
    rig.run(80, r => {
      const s = car.state(), v = planar(s), t = r.seconds();
      if (t60 === null && v >= 60 * KMH) t60 = t;
      if (t100 === null && v >= 100 * KMH) { t100 = t; d100 = Math.hypot(s.position[0] - start[0], s.position[2] - start[2]); }
      if (t < 6) { peakPitch = Math.max(peakPitch, Math.abs(attitude(s.quaternion).pitch));
        for (const w of s.wheels.slice(0, 2)) peakSlip = Math.max(peakSlip, Math.abs(w.slipRatio)); }
      maxLateral = Math.max(maxLateral, Math.abs(s.position[0]));
      tail.push(v);
    });
    const metrics = { [`${p}.accel.t0_60`]: t60 ?? 99, [`${p}.accel.t0_100`]: t100 ?? 99, [`${p}.accel.d0_100`]: d100 ?? 9999,
      [`${p}.accel.topKmh`]: tail.mean() / KMH, [`${p}.accel.launchPitchDeg`]: peakPitch * deg,
      [`${p}.accel.launchSlip`]: peakSlip, [`${p}.accel.driftM`]: maxLateral };
    rig.dispose();
    // The car must reach the torque/drag balance (within 3 % below, never above it): a shift point above the torque fall-off
    // used to pin the vireo in a gear that topped out at 238.6 km/h against 275.9.
    const top = topSpeed(d) / KMH;
    return { metrics, refs: { [`${p}.accel.topKmh`]: top }, bounds: { [`${p}.accel.topKmh`]: [0.97 * top, 1.005 * top] } };
  } },

  { id: 'brake100', perModel: true, async run({ backend }, model) {
    const p = SHORT[model], d = loadModel(model).dynamics, v0 = 100 * KMH;
    const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, v0] } }] });
    const car = rig.car();
    car.controls({ brake: 1 });
    let dist = 0, prev = car.state().position, peakPitch = 0, peakG = 0, driftX = 0, yaw = 0, minY = Infinity;
    let stopT = null, lastV = v0, lastT = 0;
    const heading0 = attitude(car.state().quaternion).heading;
    rig.run(12, r => {
      const s = car.state(), v = planar(s);
      dist += Math.hypot(s.position[0] - prev[0], s.position[2] - prev[2]); prev = s.position;
      const a = attitude(s.quaternion);
      peakPitch = Math.max(peakPitch, Math.abs(a.pitch)); driftX = Math.max(driftX, Math.abs(s.position[0]));
      yaw = Math.max(yaw, Math.abs(wrap(a.heading - heading0))); minY = Math.min(minY, s.position[1]);
      if (r.tick % 12 === 0) { peakG = Math.max(peakG, (lastV - v) / ((r.seconds() - lastT) || 1) / G); lastV = v; lastT = r.seconds(); }
      if (v < 0.05) { stopT = r.seconds(); return true; }
    });
    const ref = brakeStop(d, v0);
    const metrics = { [`${p}.brake100.distanceM`]: dist, [`${p}.brake100.timeS`]: stopT ?? 99, [`${p}.brake100.peakDecelG`]: peakG,
      [`${p}.brake100.pitchDeg`]: peakPitch * deg, [`${p}.brake100.driftM`]: driftX, [`${p}.brake100.yawDeg`]: yaw * deg,
      [`${p}.brake100.minRootY`]: minY };
    rig.dispose();
    return { metrics, refs: { [`${p}.brake100.distanceM`]: ref.distance, [`${p}.brake100.peakDecelG`]: ref.peakG } };
  } },

  { id: 'reverse', perModel: true, async run({ backend }, model) {
    const p = SHORT[model], d = loadModel(model).dynamics, cap = Math.min(12, d.reverseLimitMps);
    const rig = await makeRig(backend, { cars: [{ id: 'car', model }] });
    const car = rig.car();
    car.controls({ gear: -1, throttle: 1 });
    let peak = 0, drift = 0;
    rig.run(12, () => { const s = car.state(); peak = Math.max(peak, -s.speed); drift = Math.max(drift, Math.abs(s.position[0])); });
    const metrics = { [`${p}.reverse.peakMps`]: peak, [`${p}.reverse.capMargin`]: cap - peak, [`${p}.reverse.driftM`]: drift,
      [`${p}.reverse.distanceM`]: -car.state().position[2] };
    rig.dispose();
    // The governor fades torque to the cap: the car must approach it (>= cap - 0.5) and never exceed it.
    return { metrics, refs: { [`${p}.reverse.peakMps`]: cap }, bounds: { [`${p}.reverse.peakMps`]: [cap - 0.5, cap + 1e-6] } };
  } },
];
