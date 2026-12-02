// Damage: tire damage handling, rigid-wall crash damage vs the promised curve, and car-vs-car crash damage split by mass.
import { makeRig, H, G, KMH, SHORT, loadModel, planar, hyp } from '../lib/rig.mjs';
import { wallDamage, inelastic } from '../lib/analytic.mjs';

const GROUND = { contacts: false, group: 1 };

async function tireRun(backend, model, { speed, damage, controls, seconds, tuning = { tireDamage: { deflateSeconds: H } } }) {
  const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, speed] }, tuning }] });
  const car = rig.car();
  if (damage) rig.drive.damageTire('car', 'FL', { amount: damage });
  car.controls(controls);
  let dist = 0, prev = car.state().position;
  rig.run(seconds, () => {
    const s = car.state();
    dist += hyp(s.position[0] - prev[0], s.position[2] - prev[2]); prev = s.position;
    return controls.brake && planar(s) < 0.05;
  });
  const s = car.state();
  const out = { x: s.position[0], y: s.position[1], speed: s.speed, dist, tires: s.tires };
  rig.dispose();
  return out;
}

export const scenarios = [
  { id: 'tires', models: ['aster_sedan', 'halden_suv'], perModel: true, async run({ backend }, model) {
    const p = SHORT[model], metrics = {}, refs = {};
    const cruise = { throttle: 0.45, steer: 0 };
    const healthy = await tireRun(backend, model, { speed: 10, controls: cruise, seconds: 2 });
    const healthyStop = await tireRun(backend, model, { speed: 100 * KMH, controls: { brake: 1 }, seconds: 10 });
    for (const [kind, amount] of [['flat', 0.25], ['rim', 1]]) {
      const run = await tireRun(backend, model, { speed: 10, damage: amount, controls: cruise, seconds: 2 });
      const parked = await tireRun(backend, model, { speed: 0, damage: amount, controls: {}, seconds: 2 });
      const stop = await tireRun(backend, model, { speed: 100 * KMH, damage: amount, controls: { brake: 1 }, seconds: 12 });
      metrics[`${p}.${kind}.driftM`] = run.x;
      metrics[`${p}.${kind}.speedLossMps`] = healthy.speed - run.speed;
      metrics[`${p}.${kind}.rideDropM`] = -parked.y;
      metrics[`${p}.${kind}.brakeRatio`] = stop.dist / healthyStop.dist;
    }
    metrics[`${p}.healthy.driftM`] = healthy.x;
    refs[`${p}.healthy.driftM`] = 0;
    return { metrics, refs };
  } },

  { id: 'tire-strike', models: ['aster_sedan'], perModel: true, async run({ backend }, model) {
    // Hard curb and wall strikes puncture the contacted tire when impactSpeedMps is enabled (raycast probes + contact reports).
    const p = SHORT[model], metrics = {};
    const strike = async (speed, impactSpeedMps, side = false) => {
      const linear = side ? [-speed, 0, 3] : [0, 0, speed];
      const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear }, tuning: { tireDamage: { impactSpeedMps } } }] });
      rig.physics.addBody({ type: 'box', size: side ? [0.2, 2, 100] : [0.36, 0.15, 1] }, 0,
        { position: side ? [-3, 1, 0] : [-1.03, 0.075, 4] }, GROUND);
      rig.car().controls({});
      rig.run(0.5, () => {});
      const hits = rig.events.filter(e => e.name === 'vehicle:tire-punctured').map(e => e.detail.wheel);
      rig.dispose();
      return hits;
    };
    metrics[`${p}.strike.curbFL`] = (await strike(17, 12)).includes('FL') ? 1 : 0;
    metrics[`${p}.strike.sideLeft`] = (await strike(16, 12, true)).some(w => w.endsWith('L')) ? 1 : 0;
    metrics[`${p}.strike.disabled`] = (await strike(17, 0)).length;
    metrics[`${p}.strike.slow`] = (await strike(5, 12)).length;
    return { metrics, refs: { [`${p}.strike.curbFL`]: 1, [`${p}.strike.sideLeft`]: 1, [`${p}.strike.disabled`]: 0, [`${p}.strike.slow`]: 0 } };
  } },

  { id: 'wall', models: ['aster_sedan', 'halden_suv'], perModel: true, async run({ backend }, model) {
    const p = SHORT[model], d = loadModel(model).dynamics, metrics = {}, refs = {}, bounds = {};
    for (const kmh of [30, 50, 60, 120]) {
      const v0 = kmh * KMH;
      const rig = await makeRig(backend, { cars: [{ id: 'car', model, motion: { linear: [0, 0, v0] } }] });
      rig.physics.addBody({ type: 'box', size: [10, 5, 1] }, 0, { position: [0, 2.5, 10] }, GROUND);
      const car = rig.car();
      car.controls({});
      let maxZ = 0, rebound = 0, spike = 0, finite = true, damaged = 0;
      rig.run(1.5, () => {
        const s = car.state();
        maxZ = Math.max(maxZ, s.position[2]); rebound = Math.max(rebound, -s.speed);
        spike = Math.max(spike, ...s.linear.map(Math.abs), ...s.angular.map(Math.abs));
        if (![...s.position, ...s.linear, ...s.angular].every(Number.isFinite)) finite = false;
      });
      const s = car.state(), k = `${p}.wall${kmh}`;
      damaged = rig.events.filter(e => e.name === 'vehicle:damaged').length;
      metrics[`${k}.maxZ`] = maxZ; metrics[`${k}.damage`] = 1 - s.health; metrics[`${k}.reboundMps`] = rebound;
      metrics[`${k}.velocitySpikeRatio`] = spike / v0; metrics[`${k}.finalSpeed`] = Math.abs(s.speed);
      metrics[`${k}.damagedEvents`] = damaged > 0 ? 1 : 0; metrics[`${k}.finite`] = finite ? 1 : 0;
      refs[`${k}.damage`] = wallDamage(v0, d); refs[`${k}.reboundMps`] = 0;
      bounds[`${k}.maxZ`] = [-Infinity, 9]; bounds[`${k}.velocitySpikeRatio`] = [0, 1.5];
      rig.dispose();
    }
    return { metrics, refs, bounds };
  } },

  { id: 'thin-wall', async run({ backend }) {
    // Tunnelling: a 0.3 m barrier against a 1.5 t car. Discrete stepping at 120 Hz moves a 50 m/s car 0.42 m per tick.
    const metrics = {}, bounds = {};
    for (const kmh of [120, 180]) {
      const rig = await makeRig(backend, { cars: [{ id: 'car', model: 'aster_sedan', motion: { linear: [0, 0, kmh * KMH] } }] });
      rig.physics.addBody({ type: 'box', size: [10, 5, 0.3] }, 0, { position: [0, 2.5, 12] }, GROUND);
      rig.car().controls({});
      rig.run(1, () => {});
      const z = rig.car().state().position[2];
      metrics[`thinwall${kmh}.tunneled`] = z > 12.2 ? 1 : 0;
      bounds[`thinwall${kmh}.tunneled`] = [0, 0];
      rig.dispose();
    }
    return { metrics, refs: {}, bounds };
  } },

  { id: 'crash', async run({ backend }) {
    const metrics = {}, refs = {}, bounds = {};
    const cases = [
      { id: 'headon', a: { model: 'aster_sedan', position: [0, 0, 0], heading: 0, v: [0, 0, 50 * KMH] },
        b: { model: 'halden_suv', position: [0, 0, 38], heading: Math.PI, v: [0, 0, -50 * KMH] }, axis: 2 },
      { id: 'rearend', a: { model: 'halden_suv', position: [0, 0, 0], heading: 0, v: [0, 0, 60 * KMH] },
        b: { model: 'mote_hatch', position: [0, 0, 12], heading: 0, v: [0, 0, 0] }, axis: 2 },
      { id: 'tbone', a: { model: 'aster_sedan', position: [-14, 0, 30], heading: Math.PI / 2, v: [55 * KMH, 0, 0] },
        b: { model: 'halden_suv', position: [0, 0, 30], heading: 0, v: [0, 0, 0] }, axis: 0 },
      // The same T-bone just above the 4 m/s crush threshold, where the old hard threshold made one backend report damage
      // and the other none: with the soft onset both must report it.
      { id: 'tbone40', a: { model: 'aster_sedan', position: [-14, 0, 30], heading: Math.PI / 2, v: [40 * KMH, 0, 0] },
        b: { model: 'halden_suv', position: [0, 0, 30], heading: 0, v: [0, 0, 0] }, axis: 0 },
    ];
    for (const c of cases) {
      const rig = await makeRig(backend, { cars: [
        { id: 'a', model: c.a.model, position: c.a.position, heading: c.a.heading, motion: { linear: c.a.v } },
        { id: 'b', model: c.b.model, position: c.b.position, heading: c.b.heading, motion: { linear: c.b.v } }] });
      const ma = rig.car('a').state().massKg, mb = rig.car('b').state().massKg, axis = c.axis;
      let impactTick = null, pre = null, post = null;
      rig.run(6, () => {
        if (impactTick === null) {
          if (rig.events.some(e => e.name === 'vehicle:impact')) impactTick = rig.tick;
          else pre = [rig.car('a').state().linear[axis], rig.car('b').state().linear[axis]];
        } else if (rig.tick - impactTick === 12) { post = [rig.car('a').state().linear[axis], rig.car('b').state().linear[axis]]; return true; }
      });
      const sa = rig.car('a').state(), sb = rig.car('b').state();
      post ??= [sa.linear[axis], sb.linear[axis]];
      pre ??= post;
      const damage = id => {
        const events = rig.events.filter(e => e.name === 'vehicle:damaged' && e.detail.id === id);
        return { dv: Math.max(0, ...events.map(e => e.detail.deltaV ?? 0)), n: events.length };
      };
      const da = damage('a'), db = damage('b');
      const va0 = c.a.v[axis], vb0 = c.b.v[axis], ref = inelastic(ma, va0, mb, vb0);
      const k = c.id;
      const scale = ma * Math.abs(va0) + mb * Math.abs(vb0);
      metrics[`crash.${k}.impact`] = impactTick === null ? 0 : 1;
      metrics[`crash.${k}.dvA`] = da.dv; metrics[`crash.${k}.dvB`] = db.dv;
      metrics[`crash.${k}.dvRatioAB`] = db.dv ? da.dv / db.dv : NaN;
      metrics[`crash.${k}.healthLossA`] = 1 - sa.health; metrics[`crash.${k}.healthLossB`] = 1 - sb.health;
      metrics[`crash.${k}.momentumErr`] = Math.abs(ma * post[0] + mb * post[1] - ma * pre[0] - mb * pre[1]) / scale;
      metrics[`crash.${k}.measuredDvA`] = Math.abs(post[0] - pre[0]); metrics[`crash.${k}.measuredDvB`] = Math.abs(post[1] - pre[1]);
      metrics[`crash.${k}.damagedEvents`] = da.n > 0 && db.n > 0 ? 1 : 0;
      bounds[`crash.${k}.damagedEvents`] = [1, 1];
      refs[`crash.${k}.impact`] = 1;
      refs[`crash.${k}.dvA`] = ref.dv1; refs[`crash.${k}.dvB`] = ref.dv2;
      refs[`crash.${k}.dvRatioAB`] = mb / ma; refs[`crash.${k}.momentumErr`] = 0;
      refs[`crash.${k}.measuredDvA`] = ref.dv1; refs[`crash.${k}.measuredDvB`] = ref.dv2;
      refs[`crash.${k}.healthLossA`] = wallDamage(ref.dv1); refs[`crash.${k}.healthLossB`] = wallDamage(ref.dv2);
      if (c.axis === 2) bounds[`crash.${k}.momentumErr`] = [0, 0.15];
      rig.dispose();
    }
    return { metrics, refs, bounds };
  } },
];
