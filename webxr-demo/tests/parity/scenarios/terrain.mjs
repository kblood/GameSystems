// Terrain traversal: 0.15 m curb and kerbed ramp climbs (the geometry of tests/vehicle-dynamics-stress.test.js, per model).
import { makeRig, H, G, SHORT, planar, attitude } from '../lib/rig.mjs';

const deg = 180 / Math.PI;
const GROUND = { contacts: false, group: 1 };

function track(car) {
  const t = { minSpeed: Infinity, peakPitch: 0, peakAng: 0, peakVz: 0, prevVy: 0, peakMax: 0, minUp: 1, finite: true };
  return { t, sample(initial) {
    const s = car.state(), a = attitude(s.quaternion);
    t.minSpeed = Math.min(t.minSpeed, s.speed / initial);
    t.peakPitch = Math.max(t.peakPitch, Math.abs(a.pitch)); t.minUp = Math.min(t.minUp, a.up);
    t.peakAng = Math.max(t.peakAng, Math.hypot(...s.angular));
    t.peakVz = Math.max(t.peakVz, Math.abs(s.linear[1] - t.prevVy) / H); t.prevVy = s.linear[1];
    t.peakMax = Math.max(t.peakMax, ...s.linear.map(Math.abs), ...s.angular.map(Math.abs));
    if (![...s.position, ...s.linear, ...s.angular].every(Number.isFinite)) t.finite = false;
    return s;
  } };
}

export const scenarios = [
  { id: 'curb', perModel: true, async run({ backend }, model) {
    const p = SHORT[model], metrics = {};
    for (const speed of [3, 10]) {
      const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, speed] } }] });
      rig.physics.addBody({ type: 'box', size: [10, 0.15, 16] }, 0, { position: [0, 0.075, 12] }, GROUND);
      const car = rig.car(), tr = track(car);
      car.controls({ throttle: 0.2 });
      rig.run(4, () => { const s = tr.sample(speed); return s.position[2] >= 10; });
      const s = car.state(), k = `${p}.curb${speed}`;
      metrics[`${k}.crossed`] = s.position[2] >= 10 ? 1 : 0;
      metrics[`${k}.minSpeedRatio`] = tr.t.minSpeed;
      metrics[`${k}.rootLiftM`] = s.position[1];
      metrics[`${k}.peakPitchDeg`] = tr.t.peakPitch * deg;
      metrics[`${k}.peakVertAccelG`] = tr.t.peakVz / G;
      metrics[`${k}.damage`] = 1 - s.health;
      metrics[`${k}.events`] = rig.events.filter(e => e.name === 'vehicle:damaged').length;
      rig.dispose();
    }
    return { metrics, refs: { [`${p}.curb3.rootLiftM`]: 0.15, [`${p}.curb10.rootLiftM`]: 0.15 } };
  } },

  { id: 'ramp', perModel: true, async run({ backend }, model) {
    const p = SHORT[model], metrics = {}, refs = {};
    for (const degrees of [14, 20]) {
      for (const speed of [10, 25]) {
        const angle = degrees / deg, crestZ = 20 + 6 * Math.cos(angle) - 0.1 * Math.sin(angle), crestY = 0.15 + 12 * Math.sin(angle);
        const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, speed] } }] });
        rig.physics.addBody({ type: 'box', size: [10, 0.2, 12] }, 0,
          { position: [0, 0.15 + 6 * Math.sin(angle) - 0.1 * Math.cos(angle), 20], quaternion: [-Math.sin(angle / 2), 0, 0, Math.cos(angle / 2)] }, GROUND);
        rig.physics.addBody({ type: 'box', size: [10, 0.2, 30] }, 0, { position: [0, crestY - 0.1, crestZ + 15 - 0.001] }, GROUND);
        const car = rig.car(), tr = track(car);
        car.controls({ throttle: 0 });
        let aligned = false, airtime = 0;
        rig.run(5, () => {
          const s0 = car.state();
          if (speed === 10 && s0.position[2] > 13) car.controls({ throttle: 0.65 });
          const s = tr.sample(speed);
          if (s.position[2] >= 19 && s.position[2] <= 23) aligned ||= s.quaternion[0] < -0.08 && s.position[1] > 1;
          if (s.wheels.every(w => !w.grounded)) airtime += H;
          return s.position[2] >= crestZ + 3;
        });
        const s = car.state(), k = `${p}.ramp${degrees}_${speed}`;
        metrics[`${k}.passed`] = s.position[2] >= crestZ + 3 && s.position[1] >= crestY - 0.25 ? 1 : 0;
        metrics[`${k}.followedGrade`] = aligned ? 1 : 0;
        metrics[`${k}.minSpeedRatio`] = tr.t.minSpeed;
        metrics[`${k}.peakAngRate`] = tr.t.peakAng;
        metrics[`${k}.peakPitchDeg`] = tr.t.peakPitch * deg;
        metrics[`${k}.airtimeS`] = airtime;
        metrics[`${k}.damage`] = 1 - s.health;
        metrics[`${k}.finite`] = tr.t.finite && tr.t.peakMax < 50 ? 1 : 0;
        refs[`${k}.passed`] = 1; refs[`${k}.damage`] = 0;
        rig.dispose();
      }
    }
    return { metrics, refs };
  } },
];
