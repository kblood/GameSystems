// Where a real car-vs-car crash is filed and dented: the contact point is reported in the physics body's frame (centerM above the
// model origin) and a flat nose or flank is reported at a box corner, so the extension converts the point to the model frame and
// picks the zone from the contact normal. Runs on every physics backend the build has (cannon, and Jolt when installed).
import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { resolveBackend, BackendUnavailable } from './parity/lib/backends.mjs';
import { makeRig, KMH, rotate, yawQ } from './parity/lib/rig.mjs';
import { damageZone } from '../../extensions/vehicle-damage/index.js';
import { DENT_CURVES, dentCurve, dentIncrement, visibleDent } from '../../extensions/vehicle-damage/deformation.js';
import { createDamageVisual } from '../../extensions/vehicle-damage/visuals.js';

const backends = [];
for (const name of ['cannon', 'jolt']) {
  try { backends.push(await resolveBackend(name)); } catch (error) { if (!(error instanceof BackendUnavailable)) throw error; }
}
assert.ok(backends.some(b => b.name === 'cannon'));
const each = (title, fn) => { for (const backend of backends) test(`${title} [${backend.name}]`, () => fn(backend)); };

const CENTER_Y = 0.66; // the default centerM[1] of every shipped car

// Run a crash until both cars have reported damage and a few ticks have passed; returns the rig, first hit per car and the pose
// each car had when the event was emitted (the event is flushed at the end of the fixed tick that saw the contact).
async function crash(backend, cars) {
  const rig = await makeRig(backend, { cars: cars.map(c => ({ ...c, motion: { linear: c.v } })) });
  const hits = new Map(), poses = new Map();
  let settle = 0;
  rig.run(6, () => {
    for (const e of rig.events) {
      if (e.name === 'vehicle:damaged' && !hits.has(e.detail.id)) {
        hits.set(e.detail.id, e.detail);
        const state = rig.car(e.detail.id).state();
        poses.set(e.detail.id, { position: state.position, quaternion: state.quaternion });
      }
    }
    if (hits.size === cars.length && ++settle > 40) return true;
  });
  return { rig, hits, poses };
}

// The contact point in each car's model frame, derived from the world point and the car's pose alone.
const modelPoint = (pose, point) => rotate([-pose.quaternion[0], -pose.quaternion[1], -pose.quaternion[2], pose.quaternion[3]],
  point.map((value, i) => value - pose.position[i]));

each('a head-on crash is filed under the front zone on both cars and opens no side door', async backend => {
  const { rig, hits, poses } = await crash(backend, [
    { id: 'a', model: 'aster_sedan', position: [-0.08, 0, 0], heading: 0, v: [0, 0, 50 * KMH] },
    { id: 'b', model: 'halden_suv', position: [0.08, 0, 38], heading: Math.PI, v: [0, 0, -50 * KMH] }]);
  assert.equal(hits.size, 2, 'both cars report vehicle:damaged');
  const rig2 = {
    parts: [{ node: 'Door_L', kind: 'panel', zone: 'left', open: 0.1, detach: 0.6, axis: [0, 1, 0] },
      { node: 'Door_R', kind: 'panel', zone: 'right', open: 0.1, detach: 0.6, axis: [0, 1, 0] }] };
  for (const id of ['a', 'b']) {
    const hit = hits.get(id), state = rig.car(id).state();
    assert.equal(hit.zone, 'front', `${id}: zone ${hit.zone}, local point ${hit.localPoint}, normal ${hit.localNormal}`);
    assert.ok(state.zones.front > 0 && state.zones.left === 0 && state.zones.right === 0 && state.zones.rear === 0,
      `${id}: zones ${JSON.stringify(state.zones)}`);
    const root = new THREE.Group();
    for (const part of rig2.parts) { const node = new THREE.Object3D(); node.name = part.node; root.add(node); }
    const visual = createDamageVisual({ THREE, root, rig: rig2 });
    visual.apply({ ...hit, health: state.health }, state.zones, true);
    assert.deepEqual(visual.stats.parts, {}, `${id}: a side door opened on a head-on crash`);
    visual.dispose();
    // The point is in the model frame: at the nose, at bumper height, not a body-frame point 0.66 m too low.
    assert.ok(Math.abs(hit.localPoint[2]) > 1.2, `${id}: nose contact z ${hit.localPoint[2]}`);
    assert.ok(hit.localPoint[1] > 0.1, `${id}: contact height ${hit.localPoint[1]}`);
    assert.ok(Math.abs(hit.localPoint[1] - modelPoint(poses.get(id), hit.point)[1]) < 0.12,
      `${id}: event point y ${hit.localPoint[1]} vs world-derived ${modelPoint(poses.get(id), hit.point)[1]}`);
  }
  rig.dispose();
});

each('a side hit is filed under the struck flank of the victim and the nose of the rammer', async backend => {
  for (const [name, side, heading, x] of [['from -X', 'left', Math.PI / 2, -14], ['from +X', 'right', -Math.PI / 2, 14]]) {
    const { rig, hits } = await crash(backend, [
      { id: 'a', model: 'aster_sedan', position: [x, 0, 30], heading, v: [-Math.sign(x) * 40 * KMH, 0, 0] },
      { id: 'b', model: 'halden_suv', position: [0, 0, 30], heading: 0, v: [0, 0, 0] }]);
    assert.equal(hits.size, 2, `${name}: both cars report vehicle:damaged`);
    assert.equal(hits.get('b').zone, side, `${name}: victim zone, local point ${hits.get('b').localPoint}`);
    assert.equal(hits.get('a').zone, 'front', `${name}: rammer zone, local point ${hits.get('a').localPoint}`);
    const zones = rig.car('b').state().zones;
    const other = side === 'left' ? 'right' : 'left';
    assert.ok(zones[side] > 0 && zones[other] === 0 && zones.front === 0, `${name}: victim zones ${JSON.stringify(zones)}`);
    rig.dispose();
  }
});

test('the zone follows the dominant horizontal axis of the contact normal and falls back to the point', () => {
  const size = [1.8, 1.4, 4.4];
  // A flat nose reported at the box corner: the point says side, the normal says front.
  assert.equal(damageZone([0.9, 0.5, 2.0], size), 'right');
  assert.equal(damageZone([0.9, 0.5, 2.0], size, [0.05, 0, 1]), 'front');
  assert.equal(damageZone([-0.9, 0.5, -2.2], size, [-0.05, 0, -1]), 'rear');
  assert.equal(damageZone([0.9, 0.5, 2.0], size, [1, 0, 0.1]), 'right');
  assert.equal(damageZone([-0.9, 0.5, 2.0], size, [-1, 0, 0.1]), 'left');
  // No normal or a vertical one (roof, underbody): the point decides.
  assert.equal(damageZone([-0.9, 0.5, 0.2], size, undefined), 'left');
  assert.equal(damageZone([0, 0.5, -2.2], size, [0, 1, 0.05]), 'rear');
});

test('a dent lands at the contact height and a 40 km/h hit leaves a clearly visible dent', () => {
  // A 40 km/h car-vs-car crash costs the victim ~1 % of health (the gameplay numbers are not touched by the dent curve).
  const damage = 0.012, size = [1.8, 1.2, 4.4];
  const geometry = new THREE.BoxGeometry(size[0], size[1], size[2], 18, 12, 44);
  geometry.translate(0, 0.2 + size[1] / 2, 0);
  const root = new THREE.Group();
  root.add(new THREE.Mesh(geometry, new THREE.MeshStandardMaterial()));
  const visual = createDamageVisual({ THREE, root });
  const height = 0.62;
  visual.dent({ localPoint: [0.2, height, 2.2], localNormal: [0, 0, 1], damage, zone: 'front' });
  const before = geometry.attributes.position, after = root.children[0].geometry.attributes.position;
  let moved = 0, sumY = 0, peak = 0;
  for (let i = 0; i < before.count; i++) {
    const d = Math.hypot(after.getX(i) - before.getX(i), after.getY(i) - before.getY(i), after.getZ(i) - before.getZ(i));
    if (d < 1e-6) continue;
    moved++;
    sumY += before.getY(i);
    peak = Math.max(peak, d);
  }
  assert.ok(moved > 40, `${moved} vertices dented`);
  assert.ok(Math.abs(sumY / moved - height) < 0.2, `dent centre y ${sumY / moved} vs contact height ${height}`);
  assert.ok(peak > 0.05 && peak <= DENT_CURVES.HIGH.maxDepthM, `dent depth ${peak} m is not clearly visible (> 5 cm)`);
  // The dent is pushed inward (-z) along the contact normal.
  let push = 0;
  for (let i = 0; i < before.count; i++) push += after.getZ(i) - before.getZ(i);
  assert.ok(push < 0);
  visual.dispose();
});

test('the dent curve is configurable per tier, per vehicle and per call, and never touches damage amounts', () => {
  assert.equal(dentCurve('HIGH').dentScale, DENT_CURVES.HIGH.dentScale);
  assert.equal(dentCurve('HIGH', { dentScale: 4 }, { maxDepthM: 0.1 }).dentScale, 4);
  assert.equal(dentCurve('HIGH', { dentScale: 4 }, { maxDepthM: 0.1 }).maxDepthM, 0.1);
  assert.throws(() => dentCurve('HIGH', { dentSale: 1 }), RangeError);
  assert.throws(() => dentCurve('HIGH', { dentScale: -1 }), RangeError);
  // Square-root curve: 1 % damage is a quarter dent, 16 % saturates; increments add along the curve rather than per hit.
  const curve = DENT_CURVES.HIGH;
  assert.equal(visibleDent(0.01, curve), 0.25);
  assert.equal(visibleDent(0.16, curve), 1);
  assert.equal(visibleDent(0.5, curve), 1);
  const first = dentIncrement(0, 0.01, curve), second = dentIncrement(0.01, 0.01, curve);
  assert.ok(Math.abs(first.dent + second.dent - visibleDent(0.02, curve)) < 1e-12);
  assert.equal(dentIncrement(0.2, 0.2, curve), null, 'a saturated dent does not deepen');
  // A softer vehicle curve dents less for the same damage.
  const soft = dentCurve('HIGH', { dentScale: 1 });
  assert.ok(dentIncrement(0, 0.01, soft).depth < first.depth);
  // The dent is visual only: a rig or option curve changes nothing in the damage state.
  const root = new THREE.Group();
  root.add(new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1, 8, 8, 8), new THREE.MeshStandardMaterial()));
  const rigged = createDamageVisual({ THREE, root, rig: { dent: { dentScale: 0 } } });
  rigged.dent({ localPoint: [0, 0, 0.5], localNormal: [0, 0, 1], damage: 0.05, zone: 'front' });
  assert.equal(rigged.stats.dentedMeshes, 0);
  rigged.dispose();
});
