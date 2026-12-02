import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { createPhysics } from '../src/vendor/extensions/host/physics-backends.js';
import { assertPhysicsAdapter } from '../src/vendor/extensions/host/physics.js';

const dt = 1 / 120;
const box = (size = [1, 1, 1]) => ({ type: 'box', size });
const sphere = radius => ({ type: 'sphere', radius });
const undamped = { linearDamping: 0, angularDamping: 0 };
const tick = (physics, steps) => {
  for (let i = 0; i < steps; i++) physics.stepFixed(dt);
};
const close = (actual, expected, tolerance) =>
  assert.ok(Math.abs(actual - expected) <= tolerance, `${actual} outside ${expected} ± ${tolerance}`);

for (const backend of ['cannon', 'jolt']) {
  async function world(t, options = {}) {
    const physics = assertPhysicsAdapter(await createPhysics({ backend, allowSleep: true, friction: 0, restitution: 0, ...options }));
    t.after(() => physics.dispose());
    return physics;
  }

  test(`${backend}: gravity, resting contact, sleep and wake`, async t => {
    const p = await world(t);
    p.addBody(box([10, 0.2, 10]), 0, { position: [0, -0.1, 0] });
    const body = p.addBody(sphere(0.5), 1, { position: [0, 3, 0] }, undamped);
    tick(p, 30);
    close(p.pose(body).position[1], 3 - 0.5 * 9.81 * 0.25 ** 2, 0.02);
    tick(p, 360);
    const rest = p.pose(body).position;
    close(rest[1], 0.5, 0.03);
    assert.ok(p.isSleeping(body));
    tick(p, 120);
    assert.deepEqual(p.pose(body).position, rest);
    p.wake(body);
    assert.equal(p.isSleeping(body), false);
    p.applyImpulse(body, [0, 1, 0]);
    assert.ok(p.velocity(body).linear[1] > 0.9);
  });

  test(`${backend}: group masks and closest filtered ray`, async t => {
    const p = await world(t);
    const ghost = p.addBody(box([4, 0.2, 4]), 0, { position: [0, 1, 0] }, { group: 4, mask: 8 });
    const floor = p.addBody(box([4, 0.2, 4]), 0, { position: [0, -0.1, 0] }, { group: 1, mask: 2, userData: { surface: 'stone' } });
    const body = p.addBody(sphere(0.2), 1, { position: [0, 2, 0] }, { group: 2, mask: 1 });
    tick(p, 180);
    close(p.pose(body).position[1], 0.2, 0.03);
    assert.equal(p.raycast([0, 3, 0], [0, -1, 0]).handle, ghost);
    const hit = p.raycast([0, 3, 0], [0, -1, 0], { group: 2, mask: 1, ignore: body });
    assert.equal(hit.handle, floor);
    assert.equal(hit.surface, 'stone');
    close(hit.distanceM, 3, 1e-5);
    close(hit.normal[1], 1, 1e-5);
    assert.equal(p.raycast([0, 3, 0], [0, -1, 0], { group: 16 }), null);
  });

  test(`${backend}: car–truck momentum and contact reports`, async t => {
    const p = await world(t, { gravity: [0, 0, 0] });
    const speed = 50 / 3.6;
    const car = p.addBody(box([4, 1.5, 1.8]), 1200, { position: [-2.5, 0, 0] },
      { ...undamped, velocity: [speed, 0, 0], collisionImpulse: true });
    const truck = p.addBody(box([8, 3, 2.5]), 30000, { position: [4, 0, 0] },
      { ...undamped, collisionImpulse: true, userData: { surface: 'steel' } });
    const reports = [];
    p.onContact(report => reports.push([report, p.stepping]));
    tick(p, 120);
    const initial = reports.find(([report]) => report.a === car);
    assert.ok(initial);
    const [report, stepping] = initial;
    assert.equal(stepping, false);
    assert.equal(report.b, truck);
    assert.equal(report.otherMass, 30000);
    assert.equal(report.surface, 'steel');
    close(report.speed, speed, 0.05);
    close(report.normal[0], 1, 0.01);
    close(report.localNormal[0], 1, 0.01);
    close(report.localPoint[0], 2, 0.08);
    close(report.velocity[0], speed, 0.05);
    for (const value of [...report.point, ...report.spin]) assert.ok(Number.isFinite(value));
    const expected = 1200 * speed / 31200;
    const measured = p.velocity(truck).linear[0];
    close(measured, expected, expected * 0.28);
    close(report.impulse, expected * 30000, expected * 30000 * 0.4);
    close(1200 * p.velocity(car).linear[0] + 30000 * measured, 1200 * speed, 10);
  });

  test(`${backend}: setMass, held release and kinematic push`, async t => {
    const p = await world(t, { gravity: [0, 0, 0] });
    const mover = p.addBody(box(), 2, { position: [-1, 0, 0] }, { ...undamped, kinematic: true, velocity: [2, 0, 0] });
    const load = p.addBody(box(), 1, { position: [0.2, 0, 0] }, undamped);
    tick(p, 24);
    assert.ok(p.velocity(load).linear[0] > 0.5);
    p.hold(mover, { position: [-2, 0, 0] });
    p.setMass(mover, 4);
    assert.ok(p.isHeld(mover));
    tick(p, 1);
    p.release(mover);
    p.applyImpulse(mover, [0, 4, 0]);
    close(p.velocity(mover).linear[1], 1, 1e-5);
    p.setMass(mover, 2);
    p.applyImpulse(mover, [0, 4, 0]);
    close(p.velocity(mover).linear[1], 3, 1e-5);
  });

  test(`${backend}: repeatable fixed-step hash`, async t => {
    async function hash() {
      const p = await world(t);
      p.addBody(box([8, 0.2, 8]), 0, { position: [0, -0.1, 0] });
      const bodies = Array.from({ length: 5 }, (_, i) =>
        p.addBody(box(), i + 1, { position: [0, i * 1.1 + 1, 0] }, { velocity: [0.03 * i, 0, 0] }));
      const hash = createHash('sha256');
      for (let i = 0; i < 160; i++) {
        tick(p, 1);
        hash.update(JSON.stringify(bodies.map(body => [p.pose(body), p.velocity(body)].map(entry =>
          Object.values(entry).flat().map(x => x.toFixed(5))))));
      }
      return hash.digest('hex');
    }
    assert.equal(await hash(), await hash());
  });

  test(`${backend}: CCD prevents thin barrier tunneling`, async t => {
    const p = await world(t, { gravity: [0, 0, 0] });
    if (!p.capabilities.ccd) return t.skip('No per-body CCD in cannon-es');
    p.addBody(box([0.025, 4, 4]));
    const fast = p.addBody(box([0.3, 0.4, 0.4]), 1200, { position: [-0.28, 0, 0] }, { ...undamped, velocity: [200 / 3.6, 0, 0] });
    p.setCCD(fast, true);
    tick(p, 20);
    assert.ok(p.pose(fast).position[0] < -0.1);
  });

  test(`${backend}: hitch stability and disposal`, async t => {
    const p = await world(t, { gravity: [0, 0, 0] });
    const tractor = p.addBody(box(), 12000, { position: [-0.6, 0, 0] }, undamped);
    const trailer = p.addBody(box(), 18000, { position: [0.6, 0, 0] }, undamped);
    const joint = p.addJoint(tractor, trailer, { type: 'hitch', pivotA: [0.6, 0, 0], pivotB: [-0.6, 0, 0] });
    assert.ok(joint);
    p.applyImpulse(trailer, [0, 0, 30000], [1, 0, 0]);
    tick(p, 120);
    assert.ok(Math.abs(p.pose(trailer).quaternion[1]) > 0.01);
    const anchor = (body, sign) => {
      const { position: [x, y, z], quaternion: [, qy, , w] } = p.pose(body);
      return [x + 0.6 * sign * (1 - 2 * qy * qy), y, z - 1.2 * sign * qy * w];
    };
    const a = anchor(tractor, 1), b = anchor(trailer, -1);
    close(Math.hypot(...a.map((x, i) => x - b[i])), 0, 0.04);
    p.remove(tractor);
    assert.equal(p.jointCount, 0);
    p.dispose();
    p.dispose();
    assert.equal(p.bodyCount, 0);
    assert.throws(() => p.addBody(box()), /disposed/);
  });

  test(`${backend}: one-step force and explicit inertia`, async t => {
    const p = await world(t, { gravity: [0, 0, 0] });
    const body = p.addBody(box(), 2, {}, { ...undamped, inertia: [2, 3, 4] });
    p.applyForce(body, [120, 0, 0]);
    tick(p, 1);
    close(p.velocity(body).linear[0], 0.5, 1e-5);
    tick(p, 1);
    close(p.velocity(body).linear[0], 0.5, 1e-5);
    p.applyImpulse(body, [1, 0, 0], [p.pose(body).position[0], 1, 0]);
    close(p.velocity(body).angular[2], -0.25, 1e-5);
  });

  test(`${backend}: compound body centre of mass defaults to its origin`, async t => {
    // Equal and opposite impulses at ±1 m around the origin must give no linear velocity and pure spin
    // only if the COM is the origin; a raised COM (volumetric centroid) would also pitch differently.
    const p = await world(t, { gravity: [0, 0, 0] });
    const body = p.addBody([{ ...box([2, 0.6, 4]), offset: [0, 0.8, 0] }, { ...box([2, 0.3, 2]), offset: [0, 0.3, 0] }],
      100, {}, undamped);
    p.applyImpulse(body, [0, 0, 10], [0, 1, 0]);
    p.applyImpulse(body, [0, 0, -10], [0, -1, 0]);
    const { linear, angular } = p.velocity(body);
    close(Math.hypot(...linear), 0, 1e-5);
    assert.ok(Math.abs(angular[0]) > 1e-3);
    // A single impulse through the origin must not spin the body.
    p.applyImpulse(body, [0, 0, 10], [0, 0, 0]);
    const after = p.velocity(body);
    close(after.angular[0], angular[0], 1e-5);
  });

  test(`${backend}: force at a point produces torque`, async t => {
    // 1 kN up at x = +1 m on a 100 kg unit cube (I = m/6 = 16.67): ω_z = τ·dt / I = 1000·(1/120)/16.67 = 0.5.
    const p = await world(t, { gravity: [0, 0, 0] });
    const body = p.addBody(box(), 100, {}, undamped);
    p.applyForce(body, [0, 1000, 0], [1, 0, 0]);
    tick(p, 1);
    close(p.velocity(body).angular[2], 0.5, 1e-3);
  });

  test(`${backend}: compound, capsule and static terrain descriptors`, async t => {
    const p = await world(t);
    const terrain = p.addBody({ type: 'heightfield', heights: [[0, 0], [0, 0]], elementSize: 4 });
    const mesh = p.addBody({ type: 'trimesh', vertices: [0, 0, 0, 0, 0, 4, 4, 0, 0] }, 0, { position: [8, 0, 0] });
    const body = p.addBody([{ ...sphere(0.1), offset: [0, 0.6, 0] }, { type: 'capsule', radius: 0.2, height: 0.4 }],
      1, { position: [2, 1.5, 2] });
    tick(p, 240);
    const hit = p.raycast([2, 2, 2], [2, -1, 2], { ignore: body });
    assert.equal(hit.handle, terrain);
    assert.equal(p.raycast([9, 2, 1], [9, -1, 1]).handle, mesh);
    close(p.pose(body).position[1], 0.4, 0.04);
  });
}
