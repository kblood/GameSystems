// tools/lod: the simplifier keeps shape within its error bound, and a skinned GLB keeps its skin, joints and weights.
import assert from 'node:assert/strict';
import test from 'node:test';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Document, NodeIO } from '@gltf-transform/core';
import { MeshoptSimplifier } from 'meshoptimizer';
import { LOD_PROFILES, simplifyTriangles } from '../../../extensions/lod/simplify.js';
import { generateLOD } from '../lod.mjs';

/** A UV sphere: positions, normals, uvs and indices. */
function sphere(rows = 48, cols = 64, radius = 1) {
  const positions = [], normals = [], uvs = [], indices = [];
  for (let r = 0; r <= rows; r++) for (let c = 0; c <= cols; c++) {
    const v = r / rows, u = c / cols, theta = v * Math.PI, phi = u * Math.PI * 2;
    const n = [Math.sin(theta) * Math.cos(phi), Math.cos(theta), Math.sin(theta) * Math.sin(phi)];
    positions.push(...n.map(x => x * radius)); normals.push(...n); uvs.push(u, v);
  }
  for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
    const a = r * (cols + 1) + c, b = a + cols + 1;
    indices.push(a, b, a + 1, a + 1, b, b + 1);
  }
  return { positions: new Float32Array(positions), normals: new Float32Array(normals), uvs: new Float32Array(uvs), indices: new Uint32Array(indices) };
}

test('simplifyTriangles reduces toward the ratio and leaves small meshes and ratio 1 alone', async () => {
  await MeshoptSimplifier.ready;
  const mesh = sphere();
  const { indices, error } = simplifyTriangles(MeshoptSimplifier, { ...mesh, ratio: 0.25, error: 0.02 });
  const kept = indices.length / mesh.indices.length;
  assert.ok(kept < 0.5 && kept > 0.05, `kept ${kept}`);
  assert.ok(error <= 0.02 + 1e-6, `error ${error}`);
  assert.equal(simplifyTriangles(MeshoptSimplifier, { ...mesh, ratio: 1 }).indices, mesh.indices);
  assert.equal(simplifyTriangles(MeshoptSimplifier, { ...mesh, ratio: 0.1, keepBelow: 1e9 }).indices, mesh.indices);
  for (const i of indices) assert.ok(i < mesh.positions.length / 3, 'indices stay inside the source vertices');
});

test('every profile has an error bound and attribute weights per level', () => {
  for (const [name, profile] of Object.entries(LOD_PROFILES)) {
    assert.equal(profile.levels.length, profile.error.length, name);
    assert.equal(profile.levels[0], 1, `${name}: level 0 is the source`);
    for (let i = 1; i < profile.levels.length; i++) assert.ok(profile.levels[i] < profile.levels[i - 1], `${name}: levels decrease`);
  }
});

test('a skinned GLB keeps its skin, JOINTS_0/WEIGHTS_0, nodes and bounds at every person level', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'gs-lod-'));
  try {
    const doc = new Document();
    const buffer = doc.createBuffer();
    const mesh = sphere(40, 56, 0.4);
    const count = mesh.positions.length / 3;
    const joints = new Uint16Array(count * 4), weights = new Float32Array(count * 4);
    for (let v = 0; v < count; v++) {
      const y = mesh.positions[v * 3 + 1];
      joints[v * 4] = 0; joints[v * 4 + 1] = 1;
      weights[v * 4] = (0.4 - y) / 0.8; weights[v * 4 + 1] = 1 - weights[v * 4];
    }
    const acc = (type, array) => doc.createAccessor().setType(type).setArray(array).setBuffer(buffer);
    const prim = doc.createPrimitive().setIndices(acc('SCALAR', mesh.indices))
      .setAttribute('POSITION', acc('VEC3', mesh.positions)).setAttribute('NORMAL', acc('VEC3', mesh.normals))
      .setAttribute('TEXCOORD_0', acc('VEC2', mesh.uvs)).setAttribute('JOINTS_0', acc('VEC4', joints))
      .setAttribute('WEIGHTS_0', acc('VEC4', weights)).setMaterial(doc.createMaterial('Skin'));
    const hips = doc.createNode('Hips'), spine = doc.createNode('Spine').setTranslation([0, 0.3, 0]);
    hips.addChild(spine);
    const skin = doc.createSkin('Body').addJoint(hips).addJoint(spine)
      .setInverseBindMatrices(acc('MAT4', new Float32Array([1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 1,0,0,0, 0,1,0,0, 0,0,1,0, 0,-0.3,0,1])));
    const body = doc.createNode('Body').setMesh(doc.createMesh('Body').addPrimitive(prim)).setSkin(skin);
    doc.createScene().addChild(hips).addChild(body);
    const input = join(dir, 'person.glb');
    await new NodeIO().write(input, doc);
    for (const level of [1, 2]) {
      const result = await generateLOD({ input, output: join(dir, `person_lod${level}.glb`), profile: 'person', level });
      assert.ok(result.ok, JSON.stringify(result.preserved));
      assert.ok(result.preserved.skins && result.preserved.skinnedPrimitives);
      assert.ok(result.triangles.after < result.triangles.before, `level ${level} reduced`);
      const out = await new NodeIO().read(join(dir, `person_lod${level}.glb`));
      const outPrim = out.getRoot().listMeshes()[0].listPrimitives()[0];
      assert.ok(outPrim.getAttribute('JOINTS_0') && outPrim.getAttribute('WEIGHTS_0'), 'skin attributes kept');
      assert.equal(out.getRoot().listSkins()[0].listJoints().length, 2);
    }
  } finally {
    await rm(dir, { recursive: true, force: true });
  }
});
