// lod kit: the matrix cache (compose a local matrix only when the transform changed, multiply a world matrix only when it
// or its parent's changed) must give the same world matrices as three.js for every documented way of moving a node.
import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { installMatrixCache, markRig, skipHidden, unmarkRig } from '../src/vendor/extensions/lod/matrix-cache.js';

/** World matrix three.js would compute from scratch: parent chain of composed (or hand-kept) local matrices. */
function reference(object) {
  const local = object.matrixAutoUpdate
    ? new THREE.Matrix4().compose(object.position, object.quaternion, object.scale)
    : object.matrix.clone();
  return object.parent ? reference(object.parent).multiply(local) : local;
}

function assertWorlds(root) {
  root.traverse((object) => {
    const expected = reference(object).elements, actual = object.matrixWorld.elements;
    for (let i = 0; i < 16; i++) assert.ok(Math.abs(expected[i] - actual[i]) < 1e-9, `${object.name}[${i}] ${actual[i]} vs ${expected[i]}`);
  });
}

function withCache(run) {
  const stats = { visited: 0, composed: 0, multiplied: 0 };
  const uninstall = installMatrixCache(THREE.Object3D, { stats });
  try { run(stats, () => Object.assign(stats, { visited: 0, composed: 0, multiplied: 0 })); } finally { uninstall(); }
}

function chain(depth, name = 'n') {
  const scene = new THREE.Scene();
  let parent = scene;
  const nodes = [];
  for (let i = 0; i < depth; i++) {
    const node = new THREE.Object3D();
    node.name = `${name}${i}`;
    node.position.set(i, 0.5 * i, -i);
    node.rotation.set(0.1 * i, 0.2, 0);
    parent.add(node);
    nodes.push(node);
    parent = node;
  }
  return { scene, nodes };
}

test('install is idempotent and uninstall restores three.js', () => {
  const walk = THREE.Object3D.prototype.updateMatrixWorld, compose = THREE.Object3D.prototype.updateMatrix;
  const a = installMatrixCache(THREE.Object3D), b = installMatrixCache(THREE.Object3D);
  assert.equal(a, b);
  assert.notEqual(THREE.Object3D.prototype.updateMatrixWorld, walk);
  a();
  assert.equal(THREE.Object3D.prototype.updateMatrixWorld, walk);
  assert.equal(THREE.Object3D.prototype.updateMatrix, compose);
});

test('a still graph is composed and multiplied once, then only visited', () => withCache((stats, reset) => {
  const { scene, nodes } = chain(6);
  scene.updateMatrixWorld();
  assertWorlds(scene);
  assert.equal(stats.composed, 7);
  reset();
  scene.updateMatrixWorld();
  assert.deepEqual({ ...stats }, { visited: 7, composed: 0, multiplied: 0 });
  nodes[3].position.x += 2;
  reset();
  scene.updateMatrixWorld();
  assert.equal(stats.composed, 1);
  assert.equal(stats.multiplied, 3, 'the moved node and the two below it');
  assertWorlds(scene);
}));

test('rotation, quaternion, scale, lookAt and applyMatrix4 are all seen', () => withCache(() => {
  const { scene, nodes } = chain(4);
  scene.updateMatrixWorld();
  nodes[1].rotation.y = 1.3; scene.updateMatrixWorld(); assertWorlds(scene);
  nodes[2].quaternion.setFromAxisAngle(new THREE.Vector3(1, 0, 0), 0.7); scene.updateMatrixWorld(); assertWorlds(scene);
  nodes[0].scale.set(2, 1, 0.5); scene.updateMatrixWorld(); assertWorlds(scene);
  nodes[3].lookAt(5, 5, 5); scene.updateMatrixWorld(); assertWorlds(scene);
  nodes[1].applyMatrix4(new THREE.Matrix4().makeTranslation(1, 2, 3)); scene.updateMatrixWorld(); assertWorlds(scene);
}));

test('re-parenting (add, attach, remove) moves the world matrix with the new parent', () => withCache(() => {
  const a = chain(3, 'a'), b = chain(3, 'b');
  a.scene.add(b.scene.children[0]);
  b.scene.updateMatrixWorld();
  a.scene.updateMatrixWorld();
  const leaf = a.nodes[2];
  b.nodes[1].add(leaf); // new parent, same local transform
  a.scene.updateMatrixWorld();
  assertWorlds(a.scene);
  a.nodes[0].attach(leaf); // keeps its world transform, local changes
  a.scene.updateMatrixWorld();
  assertWorlds(a.scene);
  a.nodes[0].remove(leaf);
  leaf.updateMatrixWorld();
  assertWorlds(leaf);
}));

test('a hand-kept matrix (matrixAutoUpdate off) follows applyMatrix4 and matrixWorldNeedsUpdate', () => withCache(() => {
  const { scene, nodes } = chain(3);
  nodes[1].matrixAutoUpdate = false;
  nodes[1].updateMatrix();
  scene.updateMatrixWorld();
  assertWorlds(scene);
  nodes[1].applyMatrix4(new THREE.Matrix4().makeRotationZ(0.4));
  scene.updateMatrixWorld();
  assertWorlds(scene);
  nodes[1].matrix.makeTranslation(9, 0, 0);
  nodes[1].matrixWorldNeedsUpdate = true;
  scene.updateMatrixWorld();
  assertWorlds(scene);
  // Toggling back to automatic composes from the transform again.
  nodes[1].matrixAutoUpdate = true;
  scene.updateMatrixWorld();
  assertWorlds(scene);
  nodes[1].matrixAutoUpdate = false;
  nodes[1].position.set(4, 4, 4); // three ignores the transform of a hand-kept node until it is composed
  nodes[1].updateMatrix();
  scene.updateMatrixWorld();
  assertWorlds(scene);
}));

test('a world matrix held (matrixWorldAutoUpdate off) catches up when it is switched on again', () => withCache((stats, reset) => {
  const { scene, nodes } = chain(3);
  scene.updateMatrixWorld();
  nodes[0].matrixWorldAutoUpdate = false;
  nodes[0].position.x = 12; // moves while held: three keeps the old world matrix, children follow it
  scene.updateMatrixWorld();
  const held = nodes[0].matrixWorld.elements[12];
  assert.equal(held, 0);
  nodes[0].matrixWorldAutoUpdate = true;
  scene.updateMatrixWorld();
  assertWorlds(scene);
  // A node held for good is not walked again every frame.
  nodes[1].matrixWorldAutoUpdate = false;
  scene.updateMatrixWorld();
  reset();
  scene.updateMatrixWorld();
  assert.equal(stats.multiplied, 0);
}));

test('updateWorldMatrix and force still compute what three.js computes', () => withCache(() => {
  const { scene, nodes } = chain(5);
  scene.updateMatrixWorld();
  nodes[1].position.y = 7;
  nodes[4].updateWorldMatrix(true, false);
  assertWorlds(nodes[4]);
  scene.updateMatrixWorld(true);
  assertWorlds(scene);
}));

test('a skinned mesh keeps its bind inverse and bones follow a moving root', () => withCache(() => {
  const scene = new THREE.Scene(), root = new THREE.Group();
  const bones = [new THREE.Bone(), new THREE.Bone()];
  bones[1].position.y = 1;
  bones[0].add(bones[1]);
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.Float32BufferAttribute([0, 0, 0, 0, 1, 0, 1, 0, 0], 3));
  geometry.setAttribute('skinIndex', new THREE.Uint16BufferAttribute([0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0], 4));
  geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0], 4));
  const mesh = new THREE.SkinnedMesh(geometry, new THREE.MeshBasicMaterial());
  mesh.add(bones[0]);
  root.add(mesh);
  scene.add(root);
  scene.updateMatrixWorld();
  mesh.bind(new THREE.Skeleton(bones));
  for (let frame = 0; frame < 4; frame++) {
    root.position.x += 1;
    bones[1].rotation.z = 0.3 * frame;
    scene.updateMatrixWorld();
    assertWorlds(scene);
    const inverse = mesh.matrixWorld.clone().invert().elements;
    mesh.bindMatrixInverse.elements.forEach((value, i) => assert.ok(Math.abs(value - inverse[i]) < 1e-9));
  }
}));

/** A two-bone rig under `root` (Armature -> mesh + hips -> head -> hat) the way glTF characters come. */
function rig() {
  const scene = new THREE.Scene(), root = new THREE.Group(), armature = new THREE.Object3D();
  const hips = new THREE.Bone(), head = new THREE.Bone(), hat = new THREE.Mesh();
  hips.name = 'hips'; head.name = 'head'; hat.name = 'hat';
  head.position.y = 0.6;
  hat.position.y = 0.2;
  hips.add(head);
  head.add(hat);
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.Float32BufferAttribute([0, 0, 0, 0, 1, 0, 1, 0, 0], 3));
  geometry.setAttribute('skinIndex', new THREE.Uint16BufferAttribute([0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0], 4));
  geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0], 4));
  const mesh = new THREE.SkinnedMesh(geometry, new THREE.MeshBasicMaterial());
  mesh.name = 'mesh';
  armature.add(hips, mesh);
  root.add(armature);
  scene.add(root);
  scene.updateMatrixWorld();
  mesh.bind(new THREE.Skeleton([hips, head]));
  return { scene, root, mesh, hips, head, hat };
}

/** What the shader skins with (meshWorld x bindMatrixInverse x boneMatrix) must equal what three would skin with (bone matrices are float32). */
function assertSkinned({ mesh, hat }) {
  const { skeleton } = mesh;
  skeleton.bones.forEach((bone, i) => {
    const boneMatrix = new THREE.Matrix4().fromArray(skeleton.boneMatrices, i * 16);
    const drawn = mesh.matrixWorld.clone().multiply(mesh.bindMatrixInverse).multiply(boneMatrix).elements;
    const expected = reference(bone).multiply(skeleton.boneInverses[i]).elements;
    for (let k = 0; k < 16; k++) assert.ok(Math.abs(drawn[k] - expected[k]) < 1e-5, `${bone.name}[${k}] ${drawn[k]} vs ${expected[k]}`);
  });
  const hatWorld = reference(hat).elements;
  for (let k = 0; k < 16; k++) assert.ok(Math.abs(hat.matrixWorld.elements[k] - hatWorld[k]) < 1e-9, `hat[${k}]`);
}

test('a marked rig is held while its pose stands still and draws as if walked while its root moves', () => {
  const stats = { visited: 0, composed: 0, multiplied: 0, held: 0 };
  const uninstall = installMatrixCache(THREE.Object3D, { stats, Skeleton: THREE.Skeleton });
  try {
    const parts = rig();
    const { scene, root, mesh, head } = parts;
    markRig(root);
    const frame = () => { scene.updateMatrixWorld(); mesh.skeleton.update(); };
    frame();
    assertSkinned(parts);
    let updates = 0;
    const update = mesh.skeleton.update;
    mesh.skeleton.update = function () { updates++; return update.call(this); };
    for (let i = 0; i < 5; i++) {
      root.position.x += 0.7;
      root.rotation.y += 0.4;
      stats.held = 0;
      frame();
      assert.equal(stats.held, 1, 'the rig is held');
      assertSkinned(parts);
    }
    assert.equal(updates, 5);
    assert.equal(mesh.skeleton._lodHeld, true, 'the held bone texture is kept');
    // A new pose walks the whole rig again (bones caught up with the root) and updates the skeleton.
    head.rotation.x = 0.5;
    stats.held = 0;
    frame();
    assert.equal(stats.held, 0);
    assert.equal(mesh.skeleton._lodHeld, false);
    assertSkinned(parts);
    // Crouching the root (a transform of the root itself) still holds; a hat taken off breaks it.
    root.position.y = -0.3;
    frame();
    assertSkinned(parts);
    parts.hat.removeFromParent();
    root.add(parts.hat);
    stats.held = 0;
    frame();
    assert.equal(stats.held, 0);
    unmarkRig(root);
    root.position.x = 3;
    stats.held = 0;
    frame();
    assert.equal(stats.held, 0);
    assert.equal(mesh.skeleton._lodHeld, false);
    assertSkinned(parts);
  } finally { uninstall(); }
});

test('skipHidden: hidden nodes are not walked, and catch up with a moved parent when shown', () => withCache((stats, reset) => {
  const { scene, nodes } = chain(4);
  skipHidden(nodes[0]);
  scene.updateMatrixWorld();
  nodes[2].visible = false;
  nodes[1].position.x = 5; // moves the hidden subtree's parent
  reset();
  scene.updateMatrixWorld();
  assert.equal(stats.visited, 3, 'scene, n0, n1; n2 and n3 skipped');
  nodes[2].visible = true;
  scene.updateMatrixWorld();
  assertWorlds(scene);
  // Outside a skipHidden root, hidden nodes are walked as three does.
  skipHidden(nodes[0], false);
  nodes[3].visible = false;
  nodes[0].position.z = 2;
  scene.updateMatrixWorld();
  assertWorlds(scene);
}));
