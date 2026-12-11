// tools/lod kit: regression tests for the LOD2 visual review against carkit (OpenCity ?carLods=kit A/B of kit 0.4.1):
// mirrors pruned with their housing, wheels collapsed to one material, crumpled / inverted panel normals, hidden cavity
// shells poking through, backers floating above the cowl, wipers across the windscreen base, left / right asymmetry,
// and the pilot cars' LOD2 numbers against carkit's.
import assert from 'node:assert/strict';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { Document, NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { MeshoptDecoder, MeshoptSimplifier } from 'meshoptimizer';
import { simplifyTriangles } from '../../../extensions/lod/simplify.js';
import {
  countFlippedFaces, decide, loadHints, makeViews, partsBounds, rebuildNormals, removeFlippedFaces, render, resolveHints, runKit,
  sceneParts, shadingStats, visibleParts,
} from '../index.mjs';
import { box, flatSoup, slitVan, sphere, toyCar, writeGlb } from './fixtures.mjs';

let dir;
before(async () => { dir = await mkdtemp(join(tmpdir(), 'gs-lod-lod2-')); await MeshoptSimplifier.ready; await MeshoptDecoder.ready; });
after(async () => { await rm(dir, { recursive: true, force: true }); });

const read = async file => new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder }).read(file);
const nodeNamed = (doc, name) => doc.getRoot().listNodes().find(n => n.getName() === name);
const tris = prim => (prim.getIndices()?.getCount() ?? prim.getAttribute('POSITION').getCount()) / 3;

/** Several geometries (each moved by its offset) as one indexed geometry: separate islands in one primitive. */
function concat(parts) {
  const P = [], N = [], U = [], I = [];
  for (const [g, [ox, oy, oz]] of parts) {
    const base = P.length / 3;
    for (let i = 0; i < g.positions.length; i += 3) P.push(g.positions[i] + ox, g.positions[i + 1] + oy, g.positions[i + 2] + oz);
    N.push(...g.normals); U.push(...g.uvs);
    for (const ix of g.indices) I.push(ix + base);
  }
  return { positions: new Float32Array(P), normals: new Float32Array(N), uvs: new Float32Array(U), indices: new Uint32Array(I) };
}
function primOf(doc, buffer, g, material) {
  const acc = (type, array) => doc.createAccessor().setType(type).setArray(array).setBuffer(buffer);
  return doc.createPrimitive().setIndices(acc('SCALAR', g.indices)).setAttribute('POSITION', acc('VEC3', g.positions))
    .setAttribute('NORMAL', acc('VEC3', g.normals)).setAttribute('TEXCOORD_0', acc('VEC2', g.uvs)).setMaterial(material);
}

// --- position weld --------------------------------------------------------------------------------------------------

test('weld: a flat-shaded panel (a vertex per face corner) reduces with the default compact weld', () => {
  const g = flatSoup();
  const run = weldPositions => simplifyTriangles(MeshoptSimplifier, {
    positions: g.positions, normals: g.normals, uvs: g.uvs, indices: g.indices, ratio: 0.1, error: 0.05, normalWeight: 0.4, uvWeight: 0.1,
    weldPositions, flags: [],
  }).indices.length / 3;
  const source = g.indices.length / 3, split = run(false), shadow = run(true), compact = run('compact');
  assert.ok(split > 0.9 * source, `split vertices are all seams to meshoptimizer: ${split} of ${source}`);
  assert.ok(shadow > 0.9 * source, `the shadow weld still sees the unreferenced copies: ${shadow} of ${source}`);
  assert.ok(compact < 0.3 * source, `compact weld reduces it: ${compact} of ${source}`);
});

// --- normals --------------------------------------------------------------------------------------------------------

/** A primitive from raw arrays. */
function rawPrim(positions, normals, indices) {
  const doc = new Document(), buffer = doc.createBuffer();
  const prim = doc.createPrimitive()
    .setAttribute('POSITION', doc.createAccessor().setType('VEC3').setArray(new Float32Array(positions)).setBuffer(buffer))
    .setAttribute('NORMAL', doc.createAccessor().setType('VEC3').setArray(new Float32Array(normals)).setBuffer(buffer))
    .setIndices(doc.createAccessor().setType('SCALAR').setArray(new Uint32Array(indices)).setBuffer(buffer));
  doc.createMesh('M').addPrimitive(prim);
  return prim;
}

test('normals: a face wound against its corner normals (a collapse folded it over) is found and removed', () => {
  // 3 x 3 grid facing +y, plus one triangle folded over (its winding faces -y, its normals +y)
  const positions = [], indices = [];
  for (let z = 0; z < 3; z++) for (let x = 0; x < 3; x++) positions.push(x, 0, z);
  for (let z = 0; z < 2; z++) for (let x = 0; x < 2; x++) { const a = z * 3 + x; indices.push(a, a + 3, a + 1, a + 1, a + 3, a + 4); }
  const normals = Array.from({ length: 9 }, () => [0, 1, 0]).flat();
  const source = indices.slice();
  indices.push(0, 1, 3); // folded
  const prim = rawPrim(positions, normals, indices);
  assert.equal(countFlippedFaces(new Float32Array(positions), new Float32Array(normals), indices), 1);
  assert.equal(shadingStats(new Float32Array(positions), new Float32Array(normals), indices).inverted, 1);
  assert.equal(removeFlippedFaces(prim, { source }), 1);
  assert.equal(prim.getIndices().getCount(), 24);
  // a source authored with such faces (double-sided cards) is left alone
  const card = rawPrim(positions, normals, indices);
  assert.equal(removeFlippedFaces(card, { source: indices.concat(indices.slice(-3)) }), 0);
});

test('normals: a fold the simplifier left with one smooth normal is split by crease angle (no area > 60 degrees off)', () => {
  // a V: two strips meeting at a ridge at 150 degrees; the ridge vertices carry the average normal, 75 degrees off each face
  const h = Math.tan(75 * Math.PI / 180);
  const positions = [], normals = [], indices = [];
  for (let z = 0; z < 4; z++) {
    positions.push(-1, h, z, 0, 0, z, 1, h, z);
    const l = Math.hypot(h, 1);
    normals.push(h / l, 1 / l, 0, 0, 1, 0, -h / l, 1 / l, 0); // the outer edges carry their faces' normals
  }
  for (let z = 0; z < 3; z++) {
    const a = z * 3;
    indices.push(a, a + 3, a + 1, a + 1, a + 3, a + 4, a + 1, a + 4, a + 2, a + 2, a + 4, a + 5);
  }
  // fix the winding to face up (+y side)
  const P = new Float32Array(positions);
  for (let t = 0; t < indices.length; t += 3) {
    const [a, b, c] = [indices[t], indices[t + 1], indices[t + 2]];
    const e1 = [P[b * 3] - P[a * 3], P[b * 3 + 1] - P[a * 3 + 1], P[b * 3 + 2] - P[a * 3 + 2]], e2 = [P[c * 3] - P[a * 3], P[c * 3 + 1] - P[a * 3 + 1], P[c * 3 + 2] - P[a * 3 + 2]];
    if (e1[2] * e2[0] - e1[0] * e2[2] < 0) [indices[t + 1], indices[t + 2]] = [indices[t + 2], indices[t + 1]];
  }
  const prim = rawPrim(positions, normals, indices);
  const before = shadingStats(P, new Float32Array(normals), indices);
  assert.ok(before.offArea / before.area > 0.1, JSON.stringify(before));
  const result = rebuildNormals(prim, { keepDeg: 25, creaseDeg: 40 });
  assert.ok(result.split >= 4, JSON.stringify(result));
  const after = shadingStats(prim.getAttribute('POSITION').getArray(), prim.getAttribute('NORMAL').getArray(), prim.getIndices().getArray());
  assert.equal(after.offArea, 0, JSON.stringify(after));
  assert.equal(after.inverted, 0);
});

test('normals: every built level reports its shading, and no level has crumpled or inverted panels', async () => {
  const sub = await mkdtemp(join(dir, 'shade-'));
  const input = await writeGlb(toyCar({ grille: true }), join(sub, 'car.glb'));
  const report = await runKit({ input, hints: { levels: [{ ratio: 0.3 }, { ratio: 0.05, error: 0.05, maxError: 0.05 }] }, outDir: sub, sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  for (const L of report.levels.slice(1)) {
    assert.ok(L.shading, `LOD${L.level} reports shading`);
    assert.ok(L.shading.normalOff60Pct < 0.5, JSON.stringify(L.shading));
    assert.equal(L.shading.inverted, 0, JSON.stringify(L.shading));
  }
});

// --- mirrors --------------------------------------------------------------------------------------------------------

/** A door mesh: a Paint panel, a Trim primitive holding a long sill strip and (an island) the mirror housing, and Mirror_Glass. */
function mirrorCar() {
  const doc = new Document(), buffer = doc.createBuffer();
  const mat = (name, color) => doc.createMaterial(name).setBaseColorFactor([...color, 1]);
  const car = doc.createNode('Car');
  car.addChild(doc.createNode('Body').setTranslation([0, 0.7, 0]).setMesh(doc.createMesh('Body').addPrimitive(primOf(doc, buffer, sphere(40, 56, [0.9, 0.6, 2.2]), mat('Paint', [0.1, 0.25, 0.5])))));
  const door = doc.createNode('Door_FL').setTranslation([-0.85, 0.7, 0.6]);
  const mesh = doc.createMesh('Door_FL_Mesh')
    .addPrimitive(primOf(doc, buffer, sphere(24, 32, [0.08, 0.35, 0.55]), mat('Paint', [0.1, 0.25, 0.5])))
    .addPrimitive(primOf(doc, buffer, concat([[sphere(12, 16, [0.03, 0.03, 0.6]), [-0.05, -0.3, 0]], [sphere(10, 14, [0.07, 0.05, 0.09]), [-0.15, 0.3, 0.45]]]), mat('Trim_SatinBlack', [0.03, 0.03, 0.03])))
    .addPrimitive(primOf(doc, buffer, concat([[sphere(6, 8, [0.01, 0.04, 0.07]), [-0.21, 0.3, 0.45]]]), mat('Mirror_Glass', [0.6, 0.7, 0.8])));
  door.addChild(doc.createNode('Door_FL_Mesh').setTranslation([0, 0, -0.5]).setMesh(mesh));
  car.addChild(door);
  doc.createScene('Scene').addChild(car);
  return doc;
}
/** Trim triangles of Door_FL_Mesh inside the housing's box. */
function housingTriangles(doc) {
  const prim = nodeNamed(doc, 'Door_FL_Mesh')?.getMesh()?.listPrimitives().find(p => p.getMaterial()?.getName() === 'Trim_SatinBlack');
  if (!prim) return 0;
  const p = prim.getAttribute('POSITION').getArray(), ix = prim.getIndices().getArray();
  let n = 0;
  for (let t = 0; t < ix.length; t += 3) if (p[ix[t] * 3 + 1] > 0.2 && p[ix[t] * 3 + 2] > 0.3) n++;
  return n;
}

test('mirrors: prune false on Mirror_* also keeps the housing island in the door trim primitive, with a triangle floor', async () => {
  const sub = await mkdtemp(join(dir, 'mirror-'));
  const input = await writeGlb(mirrorCar(), join(sub, 'car.glb'));
  const levels = [{ ratio: 0.3 }, { ratio: 0.05, error: 0.06, maxError: 0.06, dropHidden: 0 }];
  const hints = { profile: 'car', lock: { nodes: ['Door_FL', 'Car'], materials: ['Paint'] }, levels };
  const bare = await runKit({ input, hints, outDir: join(sub, 'a'), sheet: false, keepFailed: true });
  const kept = await runKit({ input, hints: { ...hints, rules: [{ material: 'Mirror_*', prune: false, minTriangles: 48 }] }, outDir: join(sub, 'b'), sheet: false, keepFailed: true });
  const before = housingTriangles(await read(bare.levels[2].file)), now = housingTriangles(await read(kept.levels[2].file));
  assert.ok(now >= 24, `housing kept: ${now} triangles (without the rule: ${before})`);
  assert.ok(kept.levels[2].protected?.some(label => label.includes('Trim_SatinBlack')), JSON.stringify(kept.levels[2].protected));
  const glass = nodeNamed(await read(kept.levels[2].file), 'Door_FL_Mesh').getMesh().listPrimitives().find(p => p.getMaterial()?.getName() === 'Mirror_Glass');
  assert.ok(glass && tris(glass) >= 48, 'the glass keeps its floor');
});

// --- wheels ---------------------------------------------------------------------------------------------------------

function wheelCar() {
  const doc = new Document(), buffer = doc.createBuffer();
  const mat = (name, color, metal = 0) => doc.createMaterial(name).setBaseColorFactor([...color, 1]).setMetallicFactor(metal);
  const car = doc.createNode('Car');
  car.addChild(doc.createNode('Body').setTranslation([0, 0.7, 0]).setMesh(doc.createMesh('Body').addPrimitive(primOf(doc, buffer, sphere(40, 56, [0.9, 0.6, 2.2]), mat('Paint', [0.1, 0.25, 0.5])))));
  for (const [name, x] of [['Wheel_FL', -0.85], ['Wheel_FR', 0.85]]) {
    const mesh = doc.createMesh(`${name}_Mesh`)
      .addPrimitive(primOf(doc, buffer, sphere(16, 24, [0.1, 0.3, 0.3]), mat(`Rubber_Tyre`, [0.02, 0.02, 0.02])))
      .addPrimitive(primOf(doc, buffer, sphere(16, 24, [0.12, 0.2, 0.2]), mat('Metal_Alloy', [0.5, 0.5, 0.5], 1)))
      .addPrimitive(primOf(doc, buffer, sphere(16, 24, [0.13, 0.12, 0.12]), mat('Trim_GlossBlack', [0.01, 0.01, 0.01])))
      .addPrimitive(primOf(doc, buffer, sphere(16, 24, [0.14, 0.04, 0.04]), mat('Chrome_Bright', [0.9, 0.9, 0.9], 1)));
    car.addChild(doc.createNode(name).setTranslation([x, 0.3, 1.3]).setMesh(mesh));
  }
  doc.createScene('Scene').addChild(car);
  return doc;
}

test('wheels: keepMaterials and minTriangles keep alloy, gloss black and chrome apart, each above its floor', async () => {
  const sub = await mkdtemp(join(dir, 'wheel-'));
  const input = await writeGlb(wheelCar(), join(sub, 'car.glb'));
  const levels = [{ ratio: 0.3 }, { ratio: 0.05, error: 0.06, maxError: 0.06, dropHidden: 0 }];
  const merge = { groups: [{ name: 'Dark2', materials: ['Rubber_*', 'Trim_Gloss*', 'Metal_*', 'Chrome_*'], material: '@largest', fromLevel: 2 }] };
  const hints = { profile: 'car', lock: { nodes: ['Car', 'Wheel_*'], materials: ['Paint'] }, levels, merge };
  const merged = await runKit({ input, hints, outDir: join(sub, 'a'), sheet: false, keepFailed: true });
  const wheel = async (report, name) => nodeNamed(await read(report.levels[2].file), name).getMesh().listPrimitives();
  assert.equal((await wheel(merged, 'Wheel_FL')).length, 1, 'without the rule the group folds the wheel onto one material');
  const rule = { match: '/^Wheel_(FL|FR|RL|RR)(_Mesh)?$/', keepMaterials: true, minTriangles: 96, levels: [2] };
  const kept = await runKit({ input, hints: { ...hints, rules: [rule] }, outDir: join(sub, 'b'), sheet: false, keepFailed: true });
  for (const name of ['Wheel_FL', 'Wheel_FR']) {
    const prims = await wheel(kept, name);
    const names = prims.map(p => p.getMaterial()?.getName()).sort();
    assert.deepEqual(names, ['Chrome_Bright', 'Metal_Alloy', 'Rubber_Tyre', 'Trim_GlossBlack'], `${name}: ${names}`);
    for (const p of prims) assert.ok(tris(p) >= 96, `${name}/${p.getMaterial().getName()}: ${tris(p)} triangles`);
  }
});

// --- hidden parts ---------------------------------------------------------------------------------------------------

test('dropHidden: a part no outside direction sees (a cavity shell under the hood) is dropped from far levels', async () => {
  const doc = toyCar();
  const parts = sceneParts(doc);
  const seen = visibleParts(parts, partsBounds(parts), { size: 128, directions: 24 });
  assert.equal(seen.get('Interior|Interior_Fabric').visible, 0, 'inside the closed body');
  assert.ok(seen.get('Interior|Interior_Fabric').area > 0);
  assert.ok(seen.get('Body|Paint').visible > 0 && seen.get('Spoiler|Paint').visible > 0);
  const sub = await mkdtemp(join(dir, 'hidden-'));
  const input = await writeGlb(doc, join(sub, 'car.glb'));
  const report = await runKit({ input, hints: { levels: [{ ratio: 0.5, dropHidden: 0 }, { ratio: 0.2 }] }, outDir: sub, sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  assert.ok(!report.levels[1].hidden, 'dropHidden 0 keeps it');
  assert.ok(report.levels[2].hidden?.some(h => h.startsWith('Interior/')), JSON.stringify(report.levels[2].hidden));
  assert.ok(!nodeNamed(await read(report.levels[2].file), 'Interior')?.getMesh(), 'gone from the file');
});

// --- backers --------------------------------------------------------------------------------------------------------

test('backers: seen from above, no backer box shows in front of the outer skin (the black bar at the cowl)', async () => {
  const sub = await mkdtemp(join(dir, 'cowl-'));
  const doc = slitVan();
  // the roof sits just above the door tops, the way a cowl / hood panel sits just above the shut lines' ends
  nodeNamed(doc, 'Roof').setTranslation([0, 1.31, 0]);
  const input = await writeGlb(doc, join(sub, 'van.glb'));
  const report = await runKit({
    input, hints: { rules: [{ match: 'Interior', dropFromLevel: 1 }], levels: [{}], backers: [{ name: 'Backer', auto: true, margin: 0.04 }] },
    outDir: sub, sheet: false, keepFailed: true,
  });
  const level = await read(report.levels[1].file);
  const parts = sceneParts(level), backer = parts.filter(p => p.name === 'Backer');
  assert.ok(backer.length && report.levels[1].backers[0].boxes > 0, JSON.stringify(report.levels[1].backers));
  const reference = sceneParts(await read(input)).filter(p => p.name !== 'Interior');
  const top = makeViews(partsBounds(reference)).find(v => v.name === 'top');
  const skin = render(reference, top, 256, { shade: false, depth: true }).depth, box = render(backer, top, 256, { shade: false, depth: true }).depth;
  let front = 0;
  for (let i = 0; i < box.length; i++) if (box[i] > -Infinity && box[i] > skin[i] + 0.002) front++;
  assert.equal(front, 0, `${front} backer pixels in front of the roof from above`);
});

// --- vehicle preset -------------------------------------------------------------------------------------------------

test('vehicle preset: LOD2 drops wipers and brake discs, floors mirrors, keeps wheel materials', () => {
  const s = resolveHints(loadHints({ extends: 'vehicle' }).raw);
  const at = (level, names, material) => decide(s, level, names, material);
  assert.equal(at(2, ['Body'], 'Wiper_Rubber').dropFromLevel, 2, 'wipers on the body mesh (dark lines at the windscreen base)');
  assert.equal(at(2, ['Wiper_L'], 'Trim_SatinBlack').dropFromLevel, 2);
  assert.equal(at(2, ['Steer_FL'], 'BrakeRotor_Steel').dropFromLevel, 2);
  assert.equal(at(2, ['Wheel_FL'], 'BrakeRotor_Steel').dropFromLevel, 9, 'a wheel keeps a coarse disc behind its spokes (0.5.2)');
  const mirror = at(2, ['Door_FL_Mesh'], 'Mirror_Glass');
  assert.equal(mirror.prune, false); assert.equal(mirror.minTriangles, 48);
  const wheel = at(2, ['Wheel_FL', 'Wheel_FL_Mesh'], 'Metal_WheelAlloy');
  assert.equal(wheel.keepMaterials, true); assert.equal(wheel.minTriangles, 300);
  assert.equal(at(1, ['Wheel_FL'], 'Chrome_Bright').keepMaterials, false, 'LOD1 merges as before');
  assert.equal(s.levels[1].dropHidden > 0, true, 'far levels drop what nobody sees');
  assert.equal(s.simplify.weldPositions, 'compact');
  assert.equal(s.simplify.symmetry, true);
});

// --- symmetry -------------------------------------------------------------------------------------------------------

test('symmetry: a mirrored door pair stored in a different vertex and triangle order simplifies to mirror images', async () => {
  const doc = new Document(), buffer = doc.createBuffer();
  const paint = doc.createMaterial('Paint').setBaseColorFactor([0.1, 0.25, 0.5, 1]);
  const chrome = doc.createMaterial('Chrome').setBaseColorFactor([0.9, 0.9, 0.9, 1]).setMetallicFactor(1);
  const car = doc.createNode('Car');
  car.addChild(doc.createNode('Body').setTranslation([0, 0.7, 0]).setMesh(doc.createMesh('Body').addPrimitive(primOf(doc, buffer, sphere(30, 40, [0.9, 0.6, 2.2]), paint))));
  // the left strip: an uneven ellipsoid; the right one its mirror image, vertices shuffled and triangles reversed in order
  const left = sphere(20, 30, [0.05, 0.08, 0.7]);
  for (let i = 0; i < left.positions.length; i += 3) left.positions[i + 1] += 0.02 * Math.sin(left.positions[i + 2] * 9);
  // without the pole slivers (two corners on one point), which no mirror map can tell apart
  const P0 = left.positions, solid = [];
  for (let t = 0; t < left.indices.length; t += 3) {
    const [a, b, c] = [left.indices[t], left.indices[t + 1], left.indices[t + 2]];
    const same = (u, v) => Math.hypot(P0[u * 3] - P0[v * 3], P0[u * 3 + 1] - P0[v * 3 + 1], P0[u * 3 + 2] - P0[v * 3 + 2]) < 1e-6;
    if (!same(a, b) && !same(b, c) && !same(a, c)) solid.push(a, b, c);
  }
  left.indices = new Uint32Array(solid);
  const count = left.positions.length / 3, perm = Array.from({ length: count }, (_, i) => (i * 7919) % count);
  assert.equal(new Set(perm).size, count);
  const inverse = new Array(count); perm.forEach((v, i) => { inverse[v] = i; });
  const P = new Float32Array(count * 3), N = new Float32Array(count * 3), U = new Float32Array(count * 2);
  for (let i = 0; i < count; i++) {
    const o = perm[i];
    P.set([-left.positions[o * 3], left.positions[o * 3 + 1], left.positions[o * 3 + 2]], i * 3);
    N.set([-left.normals[o * 3], left.normals[o * 3 + 1], left.normals[o * 3 + 2]], i * 3);
    U.set([left.uvs[o * 2], left.uvs[o * 2 + 1]], i * 2);
  }
  const I = [];
  for (let t = left.indices.length - 3; t >= 0; t -= 3) I.push(inverse[left.indices[t]], inverse[left.indices[t + 2]], inverse[left.indices[t + 1]]);
  const right = { positions: P, normals: N, uvs: U, indices: new Uint32Array(I) };
  car.addChild(doc.createNode('Trim_L').setTranslation([-0.92, 0.4, 0]).setMesh(doc.createMesh('Trim_L').addPrimitive(primOf(doc, buffer, left, chrome))));
  car.addChild(doc.createNode('Trim_R').setTranslation([0.92, 0.4, 0]).setMesh(doc.createMesh('Trim_R').addPrimitive(primOf(doc, buffer, right, chrome))));
  doc.createScene('Scene').addChild(car);
  const sub = await mkdtemp(join(dir, 'mirror-pair-'));
  const input = await writeGlb(doc, join(sub, 'car.glb'));
  const levels = [{ ratio: 0.25 }, { ratio: 0.06 }];
  const on = await runKit({ input, hints: { levels }, outDir: join(sub, 'on'), sheet: false });
  assert.equal(on.ok, true, JSON.stringify(on.checks.failed));
  for (const n of [1, 2]) {
    const L = await read(on.levels[n].file);
    const [l, r] = ['Trim_L', 'Trim_R'].map(name => nodeNamed(L, name).getMesh().listPrimitives()[0]);
    assert.equal(tris(l), tris(r), `LOD${n}: ${tris(l)} vs ${tris(r)}`);
    assert.ok(on.levels[n].mirrored?.some(m => m.includes('Trim_R') && m.includes('Trim_L')), JSON.stringify(on.levels[n].mirrored));
    // the right strip's kept corners are the mirror images of the left strip's
    const key = (p, i, sign) => `${(sign * p[i * 3]).toFixed(4)},${p[i * 3 + 1].toFixed(4)},${p[i * 3 + 2].toFixed(4)}`;
    const corners = (prim, sign) => new Set([...prim.getIndices().getArray()].map(i => key(prim.getAttribute('POSITION').getArray(), i, sign)));
    assert.deepEqual([...corners(r, -1)].sort(), [...corners(l, 1)].sort());
  }
});

// --- pilot cars -----------------------------------------------------------------------------------------------------

test('pilot cars: kit LOD2 beats carkit on triangles, bytes and draws, with clean shading and no part outline warning', async () => {
  const pilot = fileURLToPath(new URL('../examples/opencity-pilot/', import.meta.url));
  for (const [folder, name] of [['linden', 'linden_saloon'], ['skarv', 'skarv_gt']]) {
    const kit = JSON.parse(await readFile(join(pilot, folder, `${name}.kit.lod-report.json`), 'utf8'));
    const carkit = JSON.parse(await readFile(join(pilot, folder, `${name}.carkit.lod-report.json`), 'utf8'));
    const [k, c] = [kit.levels[2], carkit.levels[2]];
    assert.equal(kit.ok, true, `${name}: ${JSON.stringify(kit.checks.failed)}`);
    assert.ok(k.triangles < c.triangles, `${name} tris ${k.triangles} vs ${c.triangles}`);
    assert.ok(k.bytes < c.bytes, `${name} bytes ${k.bytes} vs ${c.bytes}`);
    assert.ok(k.primitives < c.primitives, `${name} draws ${k.primitives} vs ${c.primitives}`);
    assert.ok(k.shading && k.shading.normalOff60Pct < 0.5 && k.shading.inverted === 0, `${name}: ${JSON.stringify(k.shading)}`);
    const outline = kit.warnings.filter(w => w.kind === 'partOutline' && w.level === 2);
    assert.deepEqual(outline, [], `${name}: ${JSON.stringify(outline)}`);
    // the mirror housing (door trim around the mirror glass) is protected, the wheels keep more than one material
    assert.ok(k.protected?.some(p => /^Door_F[LR]/.test(p)), `${name}: ${JSON.stringify(k.protected)}`);
  }
});
