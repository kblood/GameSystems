// tools/lod normal repair (lib/normals.mjs) on hand-made primitives.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { Document } from '@gltf-transform/core';
import { repairNormals } from '../index.mjs';

// A flat 3 x 3 vertex grid in the xz plane facing +y (indices wound counter-clockwise seen from above), as one primitive.
function grid(normals, { duplicate = false } = {}) {
  const doc = new Document();
  const buffer = doc.createBuffer();
  const positions = [], indices = [];
  for (let z = 0; z < 3; z++) for (let x = 0; x < 3; x++) positions.push(x, 0, z);
  for (let z = 0; z < 2; z++) for (let x = 0; x < 2; x++) {
    const a = z * 3 + x, b = a + 1, c = a + 3, d = a + 4;
    indices.push(a, c, b, b, c, d);
  }
  if (duplicate) {
    // A UV seam through the middle vertex: a copy at the same position takes over the last two triangles.
    positions.push(1, 0, 1);
    normals = [...normals, ...normals.slice(12, 15)];
    for (let i = indices.length - 6; i < indices.length; i++) if (indices[i] === 4) indices[i] = 9;
  }
  const prim = doc.createPrimitive()
    .setAttribute('POSITION', doc.createAccessor().setType('VEC3').setArray(new Float32Array(positions)).setBuffer(buffer))
    .setAttribute('NORMAL', doc.createAccessor().setType('VEC3').setArray(new Float32Array(normals)).setBuffer(buffer))
    .setIndices(doc.createAccessor().setType('SCALAR').setArray(new Uint16Array(indices)).setBuffer(buffer));
  doc.createMesh('Grid').addPrimitive(prim);
  return prim;
}
const up = Array.from({ length: 9 }, () => [0, 1, 0]).flat();
const tilt = deg => [Math.sin(deg * Math.PI / 180), Math.cos(deg * Math.PI / 180), 0];

test('repairNormals: a normal far off its faces is replaced, the rest stay byte for byte', () => {
  const normals = up.slice();
  normals.splice(12, 3, ...tilt(60)); // the middle vertex leans 60 degrees
  normals.splice(0, 3, ...tilt(10)); // a corner leans 10 degrees: authored, within the limit
  const prim = grid(normals);
  const result = repairNormals(prim, { maxDeg: 25 });
  assert.deepEqual(result, { vertices: 9, repaired: 1, inverted: false });
  const out = prim.getAttribute('NORMAL').getArray();
  assert.deepEqual([...out.slice(12, 15)].map(v => Math.round(v * 1e6) / 1e6), [0, 1, 0]);
  assert.deepEqual([...out.slice(0, 3)], [...new Float32Array(tilt(10))]);
});

test('repairNormals: vertices split by a seam share one repaired normal; 0 degrees of error repairs nothing', () => {
  const normals = up.slice();
  normals.splice(12, 3, ...tilt(70));
  const prim = grid(normals, { duplicate: true });
  const result = repairNormals(prim, { maxDeg: 25 });
  assert.equal(result.repaired, 2);
  const out = prim.getAttribute('NORMAL').getArray();
  assert.deepEqual([...out.slice(12, 15)], [...out.slice(27, 30)]);
  assert.equal(repairNormals(grid(up), { maxDeg: 25 }).repaired, 0);
});

test('repairNormals: a primitive wound the other way is compared with its flipped faces, not turned inside out', () => {
  const prim = grid(Array.from({ length: 9 }, () => [0, -1, 0]).flat()); // faces up, normals down: an inverted shell
  const result = repairNormals(prim, { maxDeg: 25 });
  assert.equal(result.inverted, true);
  assert.equal(result.repaired, 0);
});
