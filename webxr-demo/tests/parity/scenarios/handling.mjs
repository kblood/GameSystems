// Handling: steady-state cornering (lateral g, understeer gradient, roll), lane change (open- and closed-loop), rollover
// threshold under a ramped lateral load, and resting on slopes.
import { makeRig, H, G, KMH, SHORT, loadModel, planar, attitude, wrap, clamp, window as avgWindow, axisAngle, rotate, qmul } from '../lib/rig.mjs';
import { understeerGradientDeg, staticStability } from '../lib/analytic.mjs';

const deg = 180 / Math.PI;

/** Holds `targetMps` with a PI throttle/brake loop; returns the controls for this tick. */
function speedHold(target, state) {
  const err = target - planar(state.s);
  state.i = clamp(state.i + err * H * 0.4, -1, 1);
  const throttle = clamp(0.2 + 0.5 * err + state.i, 0, 1);
  return { throttle, brake: err < -1 ? clamp(-err * 0.15, 0, 1) : 0 };
}

async function steady(backend, model, kmh, steer, seconds = 12) {
  const target = kmh * KMH, loop = { i: 0.2, s: null };
  const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, target] } }] });
  const car = rig.car(), acc = { r: avgWindow(3), v: avgWindow(3), d: avgWindow(3), roll: avgWindow(3), beta: avgWindow(3), pitch: avgWindow(3) };
  let peakRoll = 0, minUp = 1;
  rig.run(seconds, r => {
    const s = car.state(); loop.s = s;
    car.controls({ ...speedHold(target, loop), steer: steer * Math.min(1, r.seconds() / 1.5) });
    const a = attitude(s.quaternion), v = planar(s);
    acc.r.push(s.angular[1]); acc.v.push(v); acc.d.push(s.steerRad); acc.roll.push(a.roll); acc.pitch.push(a.pitch);
    acc.beta.push(wrap(Math.atan2(s.linear[0], s.linear[2]) - a.heading));
    peakRoll = Math.max(peakRoll, Math.abs(a.roll)); minUp = Math.min(minUp, a.up);
  });
  const out = { v: acc.v.mean(), r: acc.r.mean(), delta: acc.d.mean(), roll: acc.roll.mean(), beta: acc.beta.mean(), pitch: acc.pitch.mean(), peakRoll, minUp };
  rig.dispose();
  return out;
}

async function laneChangeOpenLoop(backend, model, kmh, amplitude) {
  const target = kmh * KMH, loop = { i: 0.2, s: null }, T = 2;
  const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, target] } }] });
  const car = rig.car();
  let peakYaw = 0, peakRoll = 0, peakLat = 0, peakBeta = 0, minUp = 1;
  rig.run(8, r => {
    const s = car.state(), t = r.seconds(); loop.s = s;
    car.controls({ ...speedHold(target, loop), steer: t < T ? amplitude * Math.sin(2 * Math.PI * t / T) : 0 });
    const a = attitude(s.quaternion), v = planar(s);
    peakYaw = Math.max(peakYaw, Math.abs(s.angular[1])); peakRoll = Math.max(peakRoll, Math.abs(a.roll));
    peakLat = Math.max(peakLat, v * Math.abs(s.angular[1]) / G); minUp = Math.min(minUp, a.up);
    peakBeta = Math.max(peakBeta, Math.abs(wrap(Math.atan2(s.linear[0], s.linear[2]) - a.heading)));
  });
  const s = car.state(), a = attitude(s.quaternion);
  const out = { peakYaw, peakRoll, peakLat, peakBeta, minUp, offsetM: s.position[0], headingDeg: a.heading * deg, finalYawRate: Math.abs(s.angular[1]) };
  rig.dispose();
  return out;
}

async function laneChangeClosedLoop(backend, model, kmh) {
  const target = kmh * KMH, loop = { i: 0.2, s: null }, width = 3.5, z0 = 20, z1 = 50;
  const d = loadModel(model).dynamics;
  const ref = z => { const u = clamp((z - z0) / (z1 - z0), 0, 1); return width * u * u * (3 - 2 * u); };
  const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, target] } }] });
  const car = rig.car();
  let maxErr = 0, overshoot = 0, peakRoll = 0, peakLat = 0, minUp = 1, endErr = 0;
  rig.run(10, r => {
    const s = car.state(); loop.s = s;
    const a = attitude(s.quaternion), v = planar(s);
    const look = Math.max(8, 0.8 * v), tz = s.position[2] + look, tx = ref(tz);
    const alpha = wrap(Math.atan2(tx - s.position[0], look) - a.heading);
    const delta = Math.atan2(2 * d.wheelbaseM * Math.sin(alpha), look);
    car.controls({ ...speedHold(target, loop), steer: clamp(delta * (1 + 0.035 * v) / d.maxSteerRad, -1, 1) });
    peakRoll = Math.max(peakRoll, Math.abs(a.roll)); peakLat = Math.max(peakLat, v * Math.abs(s.angular[1]) / G); minUp = Math.min(minUp, a.up);
    if (s.position[2] > z0) {
      const e = s.position[0] - ref(s.position[2]);
      maxErr = Math.max(maxErr, Math.abs(e));
      if (s.position[2] > z1) overshoot = Math.max(overshoot, s.position[0] - width);
    }
    if (s.position[2] > z1 + 25) endErr = Math.abs(s.position[0] - width);
    if (s.position[2] > z1 + 40) return true;
  });
  const out = { maxErr, overshoot, peakRoll, peakLat, minUp, endErr, reached: car.state().position[2] > z1 + 25 ? 1 : 0 };
  rig.dispose();
  return out;
}

export const scenarios = [
  { id: 'cornering', perModel: true, async run({ backend }, model) {
    const p = SHORT[model], d = loadModel(model).dynamics, metrics = {}, refs = {};
    for (const kmh of [40, 60]) {
      const r = await steady(backend, model, kmh, 0.2);
      const latG = r.v * Math.abs(r.r) / G;
      metrics[`${p}.corner${kmh}.latG`] = latG;
      metrics[`${p}.corner${kmh}.usGradDegPerG`] = (r.delta - d.wheelbaseM * r.r / r.v) * deg / (r.v * r.r / G);
      metrics[`${p}.corner${kmh}.rollDeg`] = Math.abs(r.roll) * deg;
      metrics[`${p}.corner${kmh}.sideslipDeg`] = Math.abs(r.beta) * deg;
      metrics[`${p}.corner${kmh}.speedErrMps`] = r.v - kmh * KMH;
      metrics[`${p}.corner${kmh}.yawRate`] = Math.abs(r.r);
      refs[`${p}.corner${kmh}.usGradDegPerG`] = understeerGradientDeg(d, r.v);
    }
    const limit = await steady(backend, model, 60, 0.6, 10);
    metrics[`${p}.corner60.limitLatG`] = limit.v * Math.abs(limit.r) / G;
    metrics[`${p}.corner60.limitRollDeg`] = Math.abs(limit.roll) * deg;
    metrics[`${p}.corner60.limitUpright`] = limit.minUp > 0.8 ? 1 : 0;
    // The friction circle caps lateral acceleration near grip*g.
    refs[`${p}.corner60.limitLatG`] = d.grip;
    return { metrics, refs };
  } },

  { id: 'lane-change', perModel: true, async run({ backend }, model) {
    const p = SHORT[model], metrics = {};
    for (const [kmh, amplitude] of [[60, 0.3], [80, 0.3]]) {
      const r = await laneChangeOpenLoop(backend, model, kmh, amplitude);
      const k = `${p}.sine${kmh}`;
      metrics[`${k}.peakYawRate`] = r.peakYaw; metrics[`${k}.peakRollDeg`] = r.peakRoll * deg; metrics[`${k}.peakLatG`] = r.peakLat;
      metrics[`${k}.peakSideslipDeg`] = r.peakBeta * deg; metrics[`${k}.offsetM`] = r.offsetM; metrics[`${k}.headingDeg`] = r.headingDeg;
      metrics[`${k}.settledYawRate`] = r.finalYawRate; metrics[`${k}.upright`] = r.minUp > 0.8 ? 1 : 0;
    }
    for (const kmh of [60, 80]) {
      const r = await laneChangeClosedLoop(backend, model, kmh);
      const k = `${p}.lane${kmh}`;
      metrics[`${k}.completed`] = r.reached; metrics[`${k}.maxTrackErrM`] = r.maxErr; metrics[`${k}.overshootM`] = r.overshoot;
      metrics[`${k}.endErrM`] = r.endErr; metrics[`${k}.peakRollDeg`] = r.peakRoll * deg; metrics[`${k}.peakLatG`] = r.peakLat;
      metrics[`${k}.upright`] = r.minUp > 0.8 ? 1 : 0;
    }
    return { metrics, refs: {} };
  } },

  { id: 'rollover', perModel: true, async run({ backend }, model) {
    // A lateral load ramps at 0.05 g/s through the centre of mass while the tires have so much grip (grip 3) that friction cannot
    // cap the load before the car tips: wheel lift and tip-over are set by track width, COM height and suspension roll, so they
    // must land on the static stability factor (track / 2 / COM height). The load is applied over the wheelbase centre at COM
    // height, where equal axle stiffnesses react it with no yaw moment, and a yaw spring-damper (an outrigger of the rig, not the
    // car) holds the heading: a car pushed sideways is otherwise directionally unstable, spins to face the push and drives away.
    const p = SHORT[model], d = loadModel(model).dynamics;
    const rig = await makeRig(backend, { cars: [{ id: 'car', model }], tuning: { grip: 3 } });
    const car = rig.car(), body = rig.drive.body('car');
    rig.run(1.5, () => {});
    const comHeight = car.com()[1] - 0, yawInertia = 2 * d.massKg; // ~ the real yaw inertia of these cars (aster 3151 on cannon, 2812 on Jolt for 1530 kg)
    let lift = null, tip = null, maxRoll = 0, maxYaw = 0;
    rig.run(45, r => {
      const t = r.seconds() - 1.5, aG = 0.05 * Math.max(0, t), s = car.state();
      const a = attitude(s.quaternion);
      if (lift === null && s.wheels.filter(w => !w.grounded).length >= 2) lift = aG;
      if (tip === null && Math.abs(a.roll) > 45 / deg) { tip = aG; return true; }
      maxRoll = Math.max(maxRoll, Math.abs(a.roll)); maxYaw = Math.max(maxYaw, Math.abs(a.heading));
      const c = rotate(s.quaternion, [0, d.centerM[1], 0]);
      rig.physics.applyForce(body, [d.massKg * G * aG, 0, 0], [s.position[0] + c[0], s.position[1] + c[1], s.position[2] + c[2]]);
      rig.physics.applyTorque(body, [0, -yawInertia * (25 * a.heading + 10 * s.angular[1]), 0]);
    });
    const ref = staticStability(d.trackM, d.centerM[1]);
    const metrics = { [`${p}.rollover.tipG`]: tip ?? 9, [`${p}.rollover.liftG`]: lift ?? 9, [`${p}.rollover.comHeightM`]: comHeight,
      [`${p}.rollover.stableRollDeg`]: maxRoll * deg };
    rig.dispose();
    // A rigid body lifts its inner wheels at the static limit and tips just after: the solver must agree within suspension
    // compliance (roll lowers the limit, bump-stop travel raises it): lift within -3/+5 %, tip within -3/+8 %.
    return { metrics, refs: { [`${p}.rollover.liftG`]: ref, [`${p}.rollover.tipG`]: ref, [`${p}.rollover.comHeightM`]: d.centerM[1] },
      bounds: { [`${p}.rollover.liftG`]: [0.97 * ref, 1.05 * ref], [`${p}.rollover.tipG`]: [0.97 * ref, 1.08 * ref] } };
  } },

  { id: 'slope-rest', models: ['aster_sedan', 'halden_suv'], perModel: true, async run({ backend }, model) {
    const p = SHORT[model], d = loadModel(model).dynamics, metrics = {}, refs = {};
    const place = async (degrees, controls, seconds = 10, { down = false, grip } = {}) => {
      const theta = degrees / deg, q = axisAngle([1, 0, 0], -theta), n = rotate(q, [0, 1, 0]);
      // The car faces uphill, or downhill (turned half a revolution about the slope normal).
      const carQ = down ? qmul(axisAngle(n, Math.PI), q) : q;
      const rig = await makeRig(backend, { cars: [{ id: 'car', model, position: n.map(x => x * 0.03), motion: { quaternion: carQ } }],
        ground: false, tuning: grip === undefined ? null : { grip } });
      // Sloped slab through the origin: top surface passes through (0,0,0), long enough to roll 60 m either way.
      rig.physics.addBody({ type: 'box', size: [40, 0.4, 400] }, 0, { position: n.map(x => -0.2 * x), quaternion: q },
        { contacts: false, group: 1, userData: { surface: 'asphalt' } });
      const car = rig.car();
      car.controls(controls);
      rig.run(1, () => {});
      const start = car.state().position, v1 = planar(car.state());
      const trace = [];
      rig.run(seconds, r => { if (r.tick % 120 === 0) trace.push(planar(car.state())); });
      const s = car.state();
      const creep = Math.hypot(s.position[0] - start[0], s.position[1] - start[1], s.position[2] - start[2]);
      const out = { creep, v1, speed: planar(s), rollOff: Math.abs(attitude(s.quaternion).heading) * deg };
      rig.dispose();
      return out;
    };
    for (const degrees of [10, 20]) {
      const held = await place(degrees, { brake: 1 });
      metrics[`${p}.slope${degrees}.brakedCreepM`] = held.creep;
      metrics[`${p}.slope${degrees}.brakedSpeed`] = held.speed;
      const hand = await place(degrees, { handbrake: true });
      metrics[`${p}.slope${degrees}.handbrakeCreepM`] = hand.creep;
      refs[`${p}.slope${degrees}.brakedCreepM`] = 0;
      refs[`${p}.slope${degrees}.handbrakeCreepM`] = 0;
    }
    // Static friction hold. Handbrake only (rear wheels), facing downhill, on dry asphalt at 20 deg and on wet asphalt (grip 0.7)
    // at 17 deg (a 30 % grade): it holds. On wet asphalt at 30 deg it is beyond the friction limit and the car slides.
    const downhill = await place(20, { handbrake: true }, 10, { down: true });
    metrics[`${p}.slope20.downhillHandbrakeCreepM`] = downhill.creep;
    refs[`${p}.slope20.downhillHandbrakeCreepM`] = 0;
    const wet17 = await place(17, { handbrake: true }, 10, { grip: 0.7 });
    metrics[`${p}.wet17.handbrakeCreepM`] = wet17.creep;
    refs[`${p}.wet17.handbrakeCreepM`] = 0;
    const wet30 = await place(30, { handbrake: true }, 10, { grip: 0.7 });
    metrics[`${p}.wet30.handbrakeSlideM`] = wet30.creep;
    const free = await place(10, {}, 4);
    // Free roll on 10 degrees: a = g sin(theta) minus rolling resistance (4 x rollingN) and drag, over the first 4 s after settling.
    const freeA = (free.speed - free.v1) / 4;
    metrics[`${p}.slope10.freeRollAccel`] = freeA;
    refs[`${p}.slope10.freeRollAccel`] = G * Math.sin(10 / deg) - 4 * d.rollingN / d.massKg;
    const flat = await place(0, {}, 20);
    metrics[`${p}.flat.idleCreepM`] = flat.creep;
    refs[`${p}.flat.idleCreepM`] = 0;
    // Beyond the friction limit the car must slide (at least 5 m in 10 s: free fall on 30 deg would be 245 m).
    return { metrics, refs, bounds: { [`${p}.wet30.handbrakeSlideM`]: [5, Infinity] } };
  } },
];
