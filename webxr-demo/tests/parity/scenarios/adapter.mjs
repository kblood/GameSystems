// Adapter-level probes. These do not drive a car; they check the physics contract the vehicle stack leans on (force at a
// point, centre of mass, inertia, restitution, friction, rays, contact reports, exact fixed stepping) so a handling difference
// found elsewhere can be traced to its cause quickly.
import { makeRig, H, G, loadModel } from '../lib/rig.mjs';
import { stepper } from '../lib/backends.mjs';
import { compositeInertia } from '../lib/analytic.mjs';

const FREE = { contacts: false, linearDamping: 0, angularDamping: 0 };

async function freeBox(backend, mass = 100, size = [1, 1, 1]) {
  const physics = await backend.create({ gravity: false });
  const body = physics.addBody({ type: 'box', size }, mass, { position: [0, 20, 0] }, FREE);
  return { physics, body, step: stepper(physics) };
}

export const scenarios = [
  { id: 'point-force', async run({ backend }) {
    // 1 kN up at x = +1 m on a 100 kg unit cube: torque 1 kN·m about +Z, I = m/6, so omega = F r dt / I.
    const expected = 1000 * 1 * H / (100 / 6), metrics = {}, refs = {};
    for (const [kind, apply] of [['force', 'applyForce'], ['impulse', 'applyImpulse']]) {
      const { physics, body, step } = await freeBox(backend);
      const origin = physics.pose(body).position;
      const f = kind === 'force' ? 1000 : 1000 * H;
      physics[apply](body, [0, f, 0], [origin[0] + 1, origin[1], origin[2]]);
      step(H);
      const v = physics.velocity(body);
      metrics[`adapter.${kind}.omegaRatio`] = v.angular[2] / expected;
      metrics[`adapter.${kind}.linearRatio`] = v.linear[1] / (1000 * H / 100);
      refs[`adapter.${kind}.omegaRatio`] = 1;
      refs[`adapter.${kind}.linearRatio`] = 1;
      physics.dispose?.();
    }
    return { metrics, refs };
  } },

  { id: 'mass-properties', perModel: true, models: ['aster_sedan', 'halden_suv'], async run({ backend }, model) {
    // The real chassis body (two boxes from vehicle-dynamics createBody) in zero gravity, kicked by impulses at +-1 m levers
    // (impulses on purpose: the point-force path has its own probe, so a force bug cannot hide a mass-property bug).
    const p = model === 'aster_sedan' ? 'aster' : 'halden', d = loadModel(model).dynamics;
    const kick = async (point, force) => {
      const rig = await makeRig(backend, { cars: [{ id: 'car', model, position: [0, 100, 0] }], ground: false, gravity: false });
      const handle = rig.drive.body('car'), origin = rig.physics.pose(handle).position;
      rig.physics.applyImpulse(handle, force.map(n => n * H), [origin[0] + point[0], origin[1] + point[1], origin[2] + point[2]]);
      const v = rig.physics.velocity(handle);
      rig.dispose();
      return v;
    };
    const F = 1e5, k = F * H;
    const [yPz, yMz] = [await kick([0, 0, 1], [0, F, 0]), await kick([0, 0, -1], [0, F, 0])];
    const [yPx, yMx] = [await kick([1, 0, 0], [0, F, 0]), await kick([-1, 0, 0], [0, F, 0])];
    const [zPy, zMy] = [await kick([0, 1, 0], [0, 0, F]), await kick([0, -1, 0], [0, 0, F])];
    const [xPz, xMz] = [await kick([0, 0, 1], [F, 0, 0]), await kick([0, 0, -1], [F, 0, 0])];
    const kx = (yMz.angular[0] - yPz.angular[0]) / 2, kz = (yPx.angular[2] - yMx.angular[2]) / 2, ky = (xPz.angular[1] - xMz.angular[1]) / 2;
    const metrics = {
      [`${p}.adapter.mass.ratio`]: yPz.linear[1] / (k / d.massKg),
      [`${p}.adapter.com.x`]: -(yPx.angular[2] + yMx.angular[2]) / (yPx.angular[2] - yMx.angular[2]),
      [`${p}.adapter.com.y`]: -(zPy.angular[0] + zMy.angular[0]) / (zPy.angular[0] - zMy.angular[0]),
      [`${p}.adapter.com.z`]: (yPz.angular[0] + yMz.angular[0]) / (yMz.angular[0] - yPz.angular[0]),
      [`${p}.adapter.inertia.xx`]: k / kx, [`${p}.adapter.inertia.yy`]: k / ky, [`${p}.adapter.inertia.zz`]: k / kz,
    };
    // Reference: COM exactly at the body origin (centerM is the chassis centre of mass in the dynamics tuning) and the
    // two-box chassis of uniform density.
    const [w, h, l] = d.chassisSizeM, clearance = h * 0.55, belly = h * 0.24;
    const offset = [d.chassisOffsetM[0] - d.centerM[0], d.chassisOffsetM[1] - d.centerM[1], d.chassisOffsetM[2] - d.centerM[2]];
    const boxes = [{ size: [w, h - clearance, l], offset: [offset[0], offset[1] + clearance / 2, offset[2]] },
      { size: [w, belly, Math.min(d.wheelbaseM / 2, l)], offset: [offset[0], offset[1] + clearance - (h + belly) / 2, offset[2]] }];
    const inertia = compositeInertia(boxes, d.massKg);
    const refs = { [`${p}.adapter.mass.ratio`]: 1, [`${p}.adapter.com.x`]: 0, [`${p}.adapter.com.y`]: 0, [`${p}.adapter.com.z`]: 0 };
    return { metrics, refs, notes: { uniformCompositeInertia: inertia } };
  } },

  { id: 'bounce', async run({ backend }) {
    const physics = await backend.create(), step = stepper(physics);
    physics.addBody({ type: 'box', size: [50, 1, 50] }, 0, { position: [0, -0.5, 0] }, { contacts: false, group: 1 });
    const box = physics.addBody({ type: 'box', size: [1, 1, 1] }, 10, { position: [0, 2, 0] },
      { linearDamping: 0, angularDamping: 0, contacts: true, group: 1 });
    let impact = 0, rebound = 0, bounced = false;
    for (let i = 0; i < 240; i++) {
      step(H);
      const v = physics.velocity(box).linear[1];
      if (!bounced) { if (v < impact) impact = v; if (v > 0) bounced = true; }
      if (bounced) rebound = Math.max(rebound, v);
    }
    physics.dispose?.();
    return { metrics: { 'adapter.bounce.ratio': rebound / Math.abs(impact) }, refs: { 'adapter.bounce.ratio': 0 } };
  } },

  { id: 'friction', async run({ backend }) {
    const physics = await backend.create(), step = stepper(physics);
    physics.addBody({ type: 'box', size: [200, 1, 200] }, 0, { position: [0, -0.5, 0] }, { contacts: false, group: 1 });
    const box = physics.addBody({ type: 'box', size: [1, 1, 1] }, 10, { position: [0, 0.5, 0] },
      { linearDamping: 0, angularDamping: 0, velocity: [0, 0, 6], contacts: false, group: 1 });
    for (let i = 0; i < 12; i++) step(H);
    const v0 = physics.velocity(box).linear[2];
    for (let i = 0; i < 24; i++) step(H);
    const v1 = physics.velocity(box).linear[2];
    physics.dispose?.();
    return { metrics: { 'adapter.friction.mu': (v0 - v1) / (24 * H) / G }, refs: { 'adapter.friction.mu': 0.3 } };
  } },

  { id: 'raycast', async run({ backend }) {
    const physics = await backend.create();
    const ground = physics.addBody({ type: 'box', size: [50, 1, 50] }, 0, { position: [0, -0.5, 0] },
      { contacts: false, group: 1, userData: { surface: 'asphalt' } });
    const crate = physics.addBody({ type: 'box', size: [1, 1, 1] }, 0, { position: [0, 0.5, 5] }, { contacts: false, group: 4 });
    const hit = physics.raycast([2, 2, 0], [2, -2, 0], { mask: 1 });
    const masked = physics.raycast([0, 3, 5], [0, -1, 5], { mask: 1 });
    const ignored = physics.raycast([0, 3, 5], [0, -1, 5], { mask: -1, ignore: crate });
    const crateHit = physics.raycast([0, 3, 5], [0, -1, 5], { mask: -1 });
    const metrics = {
      'adapter.ray.hitY': hit?.point[1] ?? NaN, 'adapter.ray.normalY': hit?.normal[1] ?? NaN,
      'adapter.ray.fraction': hit?.fraction ?? NaN, 'adapter.ray.surface': hit?.surface === 'asphalt' ? 1 : 0,
      'adapter.ray.handle': hit?.handle === ground ? 1 : 0,
      'adapter.ray.maskFilter': masked?.handle === ground ? 1 : 0,
      'adapter.ray.ignore': ignored?.handle === ground && crateHit?.handle === crate ? 1 : 0,
      'adapter.ray.crateTop': crateHit?.point[1] ?? NaN,
    };
    physics.dispose?.();
    return { metrics, refs: { 'adapter.ray.hitY': 0, 'adapter.ray.normalY': 1, 'adapter.ray.fraction': 0.5, 'adapter.ray.surface': 1,
      'adapter.ray.handle': 1, 'adapter.ray.maskFilter': 1, 'adapter.ray.ignore': 1, 'adapter.ray.crateTop': 1 } };
  } },

  { id: 'free-fall', async run({ backend }) {
    const physics = await backend.create(), step = stepper(physics);
    const ball = physics.addBody({ type: 'sphere', radius: 0.2 }, 1, { position: [0, 100, 0] },
      { linearDamping: 0, angularDamping: 0, contacts: false });
    step(H);
    const v1 = physics.velocity(ball).linear[1];
    for (let i = 1; i < 120; i++) step(H);
    const drop = 100 - physics.pose(ball).position[1];
    physics.dispose?.();
    return { metrics: { 'adapter.fall.v1': v1, 'adapter.fall.drop1s': drop }, refs: { 'adapter.fall.v1': -G * H, 'adapter.fall.drop1s': 0.5 * G } };
  } },

  { id: 'contact-report', async run({ backend }) {
    const physics = await backend.create(), step = stepper(physics);
    const ground = physics.addBody({ type: 'box', size: [50, 1, 50] }, 0, { position: [0, -0.5, 0] },
      { contacts: false, group: 1, userData: { surface: 'asphalt' } });
    const box = physics.addBody({ type: 'box', size: [1, 1, 1] }, 20, { position: [0, 3.0, 0] },
      { contacts: true, group: 1, linearDamping: 0, collisionImpulse: true });
    const reports = [];
    physics.onContact(c => reports.push({ ...c }));
    for (let i = 0; i < 120 && !reports.length; i++) step(H);
    const r = reports[0], impactSpeed = Math.sqrt(2 * G * 2.5);
    const metrics = { 'adapter.contact.reports': reports.length > 0 ? 1 : 0, 'adapter.contact.speed': r?.speed ?? NaN,
      'adapter.contact.normalY': r?.normal?.[1] ?? NaN, 'adapter.contact.selfIsA': r?.a === box && r?.b === ground ? 1 : 0,
      'adapter.contact.otherMassInf': r && r.otherMass === Infinity ? 1 : 0, 'adapter.contact.pointY': r?.point?.[1] ?? NaN,
      'adapter.contact.impulseRatio': (r?.impulse ?? NaN) / (20 * impactSpeed), 'adapter.contact.surface': r?.surface === 'asphalt' ? 1 : 0 };
    physics.dispose?.();
    return { metrics, refs: { 'adapter.contact.reports': 1, 'adapter.contact.speed': impactSpeed, 'adapter.contact.normalY': -1,
      'adapter.contact.selfIsA': 1, 'adapter.contact.otherMassInf': 1, 'adapter.contact.pointY': 0, 'adapter.contact.impulseRatio': 1,
      'adapter.contact.surface': 1 } };
  } },
];
