// The crush depth a crash produces: energy above the elastic threshold, a stiffer nose than flank, per-car delta-v split, and a
// reported contact on a collision box that sits outside the visible skin.
import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { CRUMPLE_CURVE, CRUMPLE_TIERS, createCrumple, crumpleCurve, crumpleDepth, crumpleEnergy, crumpleRadius, crumpleSoftness }
  from '../../extensions/vehicle-damage/deformation.js';

const KMH = 1 / 3.6;
const close = (a, b, tolerance = 1e-9) => Math.abs(a - b) <= tolerance;

test('crush energy is the delta-v above the elastic threshold, per kg', () => {
  assert.equal(crumpleEnergy(CRUMPLE_CURVE.thresholdMps * 0.5), 0);
  assert.equal(crumpleEnergy(CRUMPLE_CURVE.thresholdMps), 0);
  assert.ok(close(crumpleEnergy(CRUMPLE_CURVE.thresholdMps + 4), 8));
  assert.equal(crumpleEnergy(3, crumpleCurve({ thresholdMps: 1 })), 2);
});

test('crush depth grows with the square root of the energy (a crush zone of constant stiffness)', () => {
  const front = [0, 0, 1];
  const above = dv => dv - CRUMPLE_CURVE.thresholdMps;
  // Four times the energy above the threshold, twice the crush.
  const dv1 = CRUMPLE_CURVE.thresholdMps + 2, dv4 = CRUMPLE_CURVE.thresholdMps + 4;
  assert.ok(close(crumpleEnergy(dv4) / crumpleEnergy(dv1), 4));
  assert.ok(close(crumpleDepth(dv4, CRUMPLE_CURVE, front) / crumpleDepth(dv1, CRUMPLE_CURVE, front), 2));
  // depth^2 / energy is the same constant (2 / k) everywhere below the cap.
  for (const dv of [2, 4, 6, 9]) {
    assert.ok(close(crumpleDepth(dv) ** 2 / crumpleEnergy(dv), 2 * CRUMPLE_CURVE.depthPerMps ** 2), `dv ${dv}`);
    assert.ok(close(crumpleDepth(dv), CRUMPLE_CURVE.depthPerMps * above(dv)));
  }
  assert.equal(crumpleDepth(60), CRUMPLE_CURVE.maxDepthM);
  assert.equal(crumpleDepth(60, CRUMPLE_CURVE, [1, 0, 0]), CRUMPLE_CURVE.maxDepthM);
});

test('the flank is softer than the nose, a corner in between, and the softness ignores the normal length', () => {
  assert.equal(crumpleSoftness([0, 0, 1]), 1);
  assert.equal(crumpleSoftness([0, 0, -1]), 1);
  assert.equal(crumpleSoftness([0, 1, 0]), 1);
  assert.equal(crumpleSoftness(undefined), 1);
  assert.ok(close(crumpleSoftness([-1, 0, 0]), CRUMPLE_CURVE.sideSoftness));
  assert.ok(close(crumpleSoftness([3, 0, 0]), CRUMPLE_CURVE.sideSoftness));
  const corner = crumpleSoftness([Math.SQRT1_2, 0, Math.SQRT1_2]);
  assert.ok(corner > 1 && corner < CRUMPLE_CURVE.sideSoftness && close(corner, (1 + CRUMPLE_CURVE.sideSoftness) / 2));
  assert.ok(crumpleDepth(5.5, CRUMPLE_CURVE, [1, 0, 0]) > crumpleDepth(5.5, CRUMPLE_CURVE, [0, 0, 1]));
});

test('a 40 km/h T-bone caves the door in and crumples the nose; a wall at the same speed crushes harder', () => {
  // Equal masses, the target parked: each car takes half the closing speed as delta-v, a quarter of the wall energy each.
  const closing = 40 * KMH;
  const each = closing / 2;
  const door = crumpleDepth(each, CRUMPLE_CURVE, [1, 0, 0]);
  const nose = crumpleDepth(each, CRUMPLE_CURVE, [0, 0, 1]);
  const wall = crumpleDepth(closing, CRUMPLE_CURVE, [0, 0, 1]);
  assert.ok(door >= 0.3, `door ${door.toFixed(3)} m: a struck door must visibly cave in`);
  assert.ok(nose >= 0.2, `nose ${nose.toFixed(3)} m: the rammer's nose must visibly crumple`);
  assert.ok(door > nose, 'the door gives more than the nose');
  assert.ok(wall > nose * 2, `wall ${wall.toFixed(3)} m vs nose ${nose.toFixed(3)} m`);
  // A dent this deep reads as a cave, not a broad shallow dish: depth at least 0.4 of its radius.
  assert.ok(door / crumpleRadius(door) >= 0.45, `door depth/radius ${(door / crumpleRadius(door)).toFixed(2)}`);
  assert.ok(nose / crumpleRadius(nose) >= 0.35, `nose depth/radius ${(nose / crumpleRadius(nose)).toFixed(2)}`);
  // 10 km/h parking knocks stay small.
  assert.ok(crumpleDepth(10 * KMH / 2, CRUMPLE_CURVE, [1, 0, 0]) < 0.1);
});

// A door skin with tumblehome: the collision box face is 6 cm outside it, as a physics host reports a car-to-car contact.
function doorCar() {
  const root = new THREE.Group();
  const geometry = new THREE.BoxGeometry(1.76, 1.0, 4.4, 22, 14, 50);
  geometry.translate(0, 0.8, 0);
  const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial());
  mesh.name = 'Body';
  root.add(mesh);
  return { root, mesh, geometry };
}

for (const quality of ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']) {
  test(`a contact reported on the collision box, outside the skin, still crushes the full depth [${quality}]`, () => {
    const { root, mesh, geometry } = doorCar();
    const crumple = createCrumple({ THREE, root, quality });
    const deltaV = 5.5;
    const result = crumple.hit({ localPoint: [0.94, 0.85, 0], localNormal: [1, 0, 0], deltaV, crash: 1 });
    const before = geometry.attributes.position, after = mesh.geometry.attributes.position;
    let peak = 0;
    for (let i = 0; i < before.count; i++) peak = Math.max(peak, before.getX(i) - after.getX(i));
    const expected = crumpleDepth(deltaV, CRUMPLE_CURVE, [1, 0, 0]);
    assert.ok(close(result.depth, expected), `planned ${result.depth}`);
    // The skin is crushed by the full depth (within the fold amplitude), not depth minus the 6 cm air gap.
    assert.ok(peak >= expected * 0.95, `skin crushed ${peak.toFixed(3)} m of ${expected.toFixed(3)} m`);
    crumple.dispose();
  });
}

test('a soft second knock on a crushed spot does not re-crush it from the dented surface', () => {
  const { root, mesh } = doorCar();
  const crumple = createCrumple({ THREE, root, quality: 'MEDIUM' });
  crumple.hit({ localPoint: [0.94, 0.85, 0], localNormal: [1, 0, 0], deltaV: 6, crash: 'a' });
  const before = mesh.geometry.attributes.position.array.slice();
  crumple.hit({ localPoint: [0.94, 0.85, 0.02], localNormal: [1, 0, 0], deltaV: 1.6, crash: 'b' });
  const after = mesh.geometry.attributes.position.array;
  let changed = 0;
  for (let i = 0; i < before.length; i++) changed = Math.max(changed, Math.abs(after[i] - before[i]));
  assert.ok(changed < 0.05, `a soft knock moved the crushed door by ${changed}`);
  crumple.dispose();
});

test('the dent footprint is wider along the ground than it is tall (a bumper or wall meets the car in a band)', () => {
  const { root, mesh, geometry } = doorCar();
  const crumple = createCrumple({ THREE, root, quality: 'HIGH' });
  const at = [0.94, 0.8, 0];
  crumple.hit({ localPoint: at, localNormal: [1, 0, 0], deltaV: 5.5, crash: 1 });
  const before = geometry.attributes.position, after = mesh.geometry.attributes.position;
  let along = 0, up = 0;
  for (let i = 0; i < before.count; i++) {
    if (before.getX(i) < 0.87 || before.getX(i) - after.getX(i) < 0.01) continue;
    along = Math.max(along, Math.abs(before.getZ(i) - at[2]));
    up = Math.max(up, Math.abs(before.getY(i) - at[1]));
  }
  assert.ok(along > up * 1.3, `crushed ${along.toFixed(2)} m along the door, ${up.toFixed(2)} m up and down`);
  assert.ok(along <= crumpleRadius(crumpleDepth(5.5, CRUMPLE_CURVE, [1, 0, 0])) * CRUMPLE_CURVE.widthRatio + 1e-6);
  crumple.dispose();
});

// A box car 1.8 m wide, 4.4 m long: a physics host reports a front-corner contact with the normal of one box face.
function cornerCar() {
  const root = new THREE.Group();
  const geometry = new THREE.BoxGeometry(1.8, 1.0, 4.4, 24, 12, 48);
  geometry.translate(0, 0.8, 0);
  const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial());
  mesh.name = 'Body';
  root.add(mesh);
  return { root, mesh, geometry };
}
function pushed(geometry, mesh, test) {
  const before = geometry.attributes.position, after = mesh.geometry.attributes.position;
  let peak = 0;
  for (let i = 0; i < before.count; i++) {
    if (!test(before.getX(i), before.getY(i), before.getZ(i))) continue;
    peak = Math.max(peak, Math.hypot(after.getX(i) - before.getX(i), after.getZ(i) - before.getZ(i)));
  }
  return peak;
}

test('a corner contact crumples the nose and the flank together, whichever face normal the host reports', () => {
  const nose = (x, y, z) => z > 2.1 && x < -0.3;
  const wing = (x, y, z) => x < -0.85 && z > 1.4;
  for (const [label, normal] of [['flank normal', [-1, 0, 0]], ['nose normal', [0, 0, 1]]]) {
    const { root, mesh, geometry } = cornerCar();
    const crumple = createCrumple({ THREE, root, quality: 'MEDIUM' });
    const result = crumple.hit({ localPoint: [-0.9, 0.9, 2.2], localNormal: normal, deltaV: 5, crash: 1 });
    const dent = crumple.dents[0];
    assert.ok(Math.abs(dent.normal[0]) > 0.4 && dent.normal[2] > 0.4, `${label}: dent normal ${dent.normal.map(v => v.toFixed(2))}`);
    assert.ok(close(Math.hypot(...dent.normal), 1));
    assert.ok(pushed(geometry, mesh, nose) > 0.1, `${label}: the bumper corner moved ${pushed(geometry, mesh, nose).toFixed(3)} m`);
    assert.ok(pushed(geometry, mesh, wing) > 0.1, `${label}: the wing moved ${pushed(geometry, mesh, wing).toFixed(3)} m`);
    assert.ok(result.depth > crumpleDepth(5, CRUMPLE_CURVE, [0, 0, 1]), `${label}: a corner crushes deeper than the mid-nose, ${result.depth}`);
    crumple.dispose();
  }
});

test('contacts mid-face, on the flank with a lengthwise normal, or from above keep the reported normal', () => {
  for (const [point, normal] of [[[0, 0.9, 2.2], [0, 0, 1]], [[0.9, 0.9, 0], [1, 0, 0]], [[0.9, 0.9, 0.7], [0, 0, 1]], [[-0.7, 1.3, 1.5], [0, 1, 0]]]) {
    const { root } = cornerCar();
    const crumple = createCrumple({ THREE, root, quality: 'MEDIUM' });
    crumple.hit({ localPoint: point, localNormal: normal, deltaV: 5, crash: 1 });
    const [dent] = crumple.dents;
    assert.ok(dent.normal.every((value, i) => close(value, normal[i], 1e-6)), `${point}: ${dent.normal}`);
    crumple.dispose();
  }
});

test('a corner dent stays inside the tier vertex cap', () => {
  const { root, mesh, geometry } = cornerCar();
  const crumple = createCrumple({ THREE, root, quality: 'MINIMAL' });
  const result = crumple.hit({ localPoint: [-0.9, 0.9, 2.2], localNormal: [-1, 0, 0], deltaV: 6, crash: 1 });
  assert.ok(result.vertices <= CRUMPLE_TIERS.MINIMAL.vertices, `${result.vertices} vertices`);
  assert.ok(pushed(geometry, mesh, () => true) > 0.15);
  crumple.dispose();
});
