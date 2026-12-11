// tools/lod kit 0.5.1: regression tests for the second LOD2 review against carkit (OpenCity zoom A/B of kit 0.5.0):
// high-contrast wedges on the Skarv door and rear haunch (the crease normal rebuild), wiper arms surviving as dark
// lines, a dark cabin backer behind the windscreen, and door glass cut to 3-4 triangles with left / right differing.
import assert from 'node:assert/strict';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, test } from 'node:test';
import { Document, NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { MeshoptDecoder, MeshoptSimplifier } from 'meshoptimizer';
import {
  decide, loadHints, normalParts, partsBounds, rebuildNormals, resolveHints, runKit, shadingDiff, shadingStats, shadingViews, validateHints,
} from '../index.mjs';
import { box, slitVan, sphere, writeGlb } from './fixtures.mjs';

let dir;
before(async () => { dir = await mkdtemp(join(tmpdir(), 'gs-lod-051-')); await MeshoptSimplifier.ready; await MeshoptDecoder.ready; });
after(async () => { await rm(dir, { recursive: true, force: true }); });

const read = async file => new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder }).read(file);
const nodeNamed = (doc, name) => doc.getRoot().listNodes().find(n => n.getName() === name);
const tris = prim => (prim.getIndices()?.getCount() ?? prim.getAttribute('POSITION').getCount()) / 3;
const DEG = 180 / Math.PI;

function primOf(doc, buffer, g, material) {
  const acc = (type, array) => doc.createAccessor().setType(type).setArray(array).setBuffer(buffer);
  return doc.createPrimitive().setIndices(acc('SCALAR', g.indices)).setAttribute('POSITION', acc('VEC3', g.positions))
    .setAttribute('NORMAL', acc('VEC3', g.normals)).setAttribute('TEXCOORD_0', acc('VEC2', g.uvs)).setMaterial(material);
}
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
/** One node, one primitive, in a scene. */
function single(g) {
  const doc = new Document(), buffer = doc.createBuffer();
  const prim = primOf(doc, buffer, g, doc.createMaterial('Paint'));
  doc.createScene('Scene').addChild(doc.createNode('Panel').setMesh(doc.createMesh('Panel').addPrimitive(prim)));
  return { doc, prim };
}
/** A V fold: two strips meeting at a ridge; the ridge vertices carry the average normal, `deg` off each face. */
function fold(deg) {
  const h = Math.tan(deg / DEG);
  const positions = [], normals = [], uvs = [], indices = [];
  for (let z = 0; z < 4; z++) {
    positions.push(-1, h, z, 0, 0, z, 1, h, z);
    const l = Math.hypot(h, 1);
    normals.push(h / l, 1 / l, 0, 0, 1, 0, -h / l, 1 / l, 0); // the outer edges carry their faces' normals
    uvs.push(0, z, 0.5, z, 1, z);
  }
  for (let z = 0; z < 3; z++) { const a = z * 3; indices.push(a, a + 3, a + 1, a + 1, a + 3, a + 4, a + 1, a + 4, a + 2, a + 2, a + 4, a + 5); }
  const P = positions;
  for (let t = 0; t < indices.length; t += 3) {
    const [a, b, c] = [indices[t], indices[t + 1], indices[t + 2]];
    const e1 = [P[b * 3] - P[a * 3], P[b * 3 + 2] - P[a * 3 + 2]], e2 = [P[c * 3] - P[a * 3], P[c * 3 + 2] - P[a * 3 + 2]];
    if (e1[1] * e2[0] - e1[0] * e2[1] < 0) [indices[t + 1], indices[t + 2]] = [indices[t + 2], indices[t + 1]];
  }
  return { positions: new Float32Array(positions), normals: new Float32Array(normals), uvs: new Float32Array(uvs), indices: new Uint32Array(indices) };
}

// --- normals: clamp -------------------------------------------------------------------------------------------------

test('normals clamp: corners within keepDeg keep their authored normals byte for byte (no hard steps on a smooth panel)', () => {
  const g = sphere(24, 32); // a round sphere: its authored normals are the true ones, a few degrees off each flat face
  const { prim } = single(g);
  const before = prim.getAttribute('NORMAL').getArray().slice();
  const r = rebuildNormals(prim, { keepDeg: 45, creaseDeg: 40, clamp: true });
  assert.equal(r.split, 0, JSON.stringify(r));
  assert.deepEqual([...prim.getAttribute('NORMAL').getArray()], [...before]);
});

test('normals clamp: a ridge normal far off its faces is turned only as far as keepDeg, not to the face normal', () => {
  const keepDeg = 25;
  const make = clamp => { const { prim } = single(fold(70)); rebuildNormals(prim, { keepDeg, creaseDeg: 40, clamp }); return prim; };
  const clamped = make(true), crease = make(false);
  for (const prim of [clamped, crease]) {
    const s = shadingStats(prim.getAttribute('POSITION').getArray(), prim.getAttribute('NORMAL').getArray(), prim.getIndices().getArray());
    assert.equal(s.offArea, 0, JSON.stringify(s)); assert.equal(s.inverted, 0);
  }
  // the ridge corners: how far from the authored (0, 1, 0) each mode turned them, and how far from their faces they end
  const ridge = prim => {
    const P = prim.getAttribute('POSITION').getArray(), N = prim.getAttribute('NORMAL').getArray(), out = [];
    for (let i = 0; i < P.length / 3; i++) if (Math.abs(P[i * 3]) < 1e-6 && Math.abs(P[i * 3 + 1]) < 1e-6) out.push([N[i * 3], N[i * 3 + 1], N[i * 3 + 2]]);
    return out;
  };
  const turn = n => Math.acos(Math.min(1, n[1])) * DEG;
  const faceDeg = n => Math.acos(Math.min(1, Math.abs(n[0]) * Math.sin(70 / DEG) + n[1] * Math.cos(70 / DEG))) * DEG;
  for (const n of ridge(clamped)) {
    assert.ok(faceDeg(n) <= keepDeg + 0.5, `within keepDeg of its face: ${faceDeg(n).toFixed(2)}`);
    assert.ok(Math.abs(turn(n) - (70 - keepDeg)) < 1, `turned ${turn(n).toFixed(2)} degrees, not all the way to 70`);
  }
  assert.ok(Math.max(...ridge(crease).map(turn)) > 69, 'crease mode snaps to the face normal');
});

test('hints: levels[].normals (clamp default), simplify.symmetry "exact", rules[].near need their parts', () => {
  assert.equal(resolveHints({ levels: [{}] }).levels[0].normals, 'clamp');
  assert.equal(resolveHints({ levels: [{}] }).levels[0].repairNormalsDeg, 45);
  assert.equal(resolveHints({ levels: [{ normals: 'crease' }] }).levels[0].repairNormalsDeg, 25);
  assert.ok(validateHints({ levels: [{ normals: 'soft' }] }).some(p => p.includes('normals')));
  assert.deepEqual(validateHints({ simplify: { symmetry: 'exact' } }), []);
  assert.ok(validateHints({ simplify: { symmetry: 'near' } }).length > 0);
  assert.ok(validateHints({ rules: [{ material: 'Trim_*', near: { material: 'Wiper_*' } }] }).length > 0, 'near needs dropFromLevel');
  assert.ok(validateHints({ rules: [{ material: 'Trim_*', near: {}, dropFromLevel: 2 }] }).length > 0, 'near needs a material');
  assert.deepEqual(validateHints({ rules: [{ material: 'Trim_*', near: { material: 'Wiper_*', within: 0.02, maxSize: 1 }, dropFromLevel: 2 }] }), []);
  assert.deepEqual(validateHints({ backers: [{ name: 'B', auto: true, throughGlass: true }] }), []);
});

// --- shading metric -------------------------------------------------------------------------------------------------

test('shadingDiff: identical levels measure 0; a wedge of hard normals on a smooth panel shows as seams and over-35 pixels', () => {
  const g = sphere(32, 48, [0.9, 0.6, 2.2]);
  const ref = normalParts(single(g).doc);
  const views = shadingViews(partsBounds(ref));
  const same = shadingDiff(ref, normalParts(single(g).doc), views, { size: 128 });
  assert.ok(same.meanDeg < 0.1, JSON.stringify(same)); assert.equal(same.seamPct, 0); assert.equal(same.over35Pct, 0);
  // a wedge: a band of corners on the +x side gets normals tilted 50 degrees about z
  const w = sphere(32, 48, [0.9, 0.6, 2.2]);
  for (let i = 0; i < w.positions.length / 3; i++) {
    const [x, y, z] = [w.positions[i * 3], w.positions[i * 3 + 1], w.positions[i * 3 + 2]];
    if (x > 0.3 && z > -0.5 && z < 0.8 && y > -0.2) {
      const a = 50 / DEG, [nx, ny] = [w.normals[i * 3], w.normals[i * 3 + 1]];
      w.normals[i * 3] = nx * Math.cos(a) - ny * Math.sin(a); w.normals[i * 3 + 1] = nx * Math.sin(a) + ny * Math.cos(a);
    }
  }
  const wedge = shadingDiff(ref, normalParts(single(w).doc), views, { size: 128 });
  assert.ok(wedge.over35Pct > 1, JSON.stringify(wedge));
  assert.ok(wedge.seamPct > 0.2, JSON.stringify(wedge));
  assert.equal(wedge.worstParts[0].part, 'Panel|Paint');
});

test('kit report: every level carries shadingDiff against LOD0', async () => {
  const sub = await mkdtemp(join(dir, 'shade-'));
  const doc = new Document(), buffer = doc.createBuffer();
  // a round sphere scaled by its node: the normals stay true to the ellipsoid (a scaled fixture's normals would not be)
  doc.createScene('Scene').addChild(doc.createNode('Body').setScale([0.9, 0.6, 2.2]).setMesh(doc.createMesh('Body').addPrimitive(primOf(doc, buffer, sphere(40, 56), doc.createMaterial('Paint')))));
  const input = await writeGlb(doc, join(sub, 'car.glb'));
  const report = await runKit({ input, hints: { levels: [{ ratio: 0.3 }, { ratio: 0.05 }] }, outDir: sub, sheet: false });
  for (const L of report.levels.slice(1)) {
    assert.ok(L.shadingDiff, `LOD${L.level}`);
    for (const k of ['meanDeg', 'over20Pct', 'over35Pct', 'seamPct']) assert.equal(typeof L.shadingDiff[k], 'number');
    assert.ok(L.shadingDiff.seamPct < 1, JSON.stringify(L.shadingDiff));
  }
  assert.ok(!report.warnings.some(w => w.kind === 'shading'), JSON.stringify(report.warnings));
});

// --- near mirror pairs ----------------------------------------------------------------------------------------------

test('symmetry: a near mirror pair (one side has an extra clip) still gets exact mirror geometry', async () => {
  const doc = new Document(), buffer = doc.createBuffer();
  const paint = doc.createMaterial('Paint').setBaseColorFactor([0.1, 0.25, 0.5, 1]);
  const chrome = doc.createMaterial('Chrome').setBaseColorFactor([0.9, 0.9, 0.9, 1]).setMetallicFactor(1);
  const car = doc.createNode('Car');
  car.addChild(doc.createNode('Body').setTranslation([0, 0.7, 0]).setMesh(doc.createMesh('Body').addPrimitive(primOf(doc, buffer, sphere(30, 40, [0.9, 0.6, 2.2]), paint))));
  const left = sphere(20, 30, [0.05, 0.08, 0.7]);
  for (let i = 0; i < left.positions.length; i += 3) left.positions[i + 1] += 0.02 * Math.sin(left.positions[i + 2] * 9);
  const mirrored = { positions: left.positions.slice(), normals: left.normals.slice(), uvs: left.uvs.slice(), indices: left.indices.slice() };
  for (let i = 0; i < mirrored.positions.length; i += 3) { mirrored.positions[i] *= -1; mirrored.normals[i] *= -1; }
  for (let t = 0; t < mirrored.indices.length; t += 3) [mirrored.indices[t + 1], mirrored.indices[t + 2]] = [mirrored.indices[t + 2], mirrored.indices[t + 1]];
  // the right strip carries a small clip the left one does not: not an exact mirror image
  const right = concat([[mirrored, [0, 0, 0]], [sphere(2, 3, [0.01, 0.01, 0.01]), [0.03, 0, 0.3]]]);
  car.addChild(doc.createNode('Trim_L').setTranslation([-0.92, 0.4, 0]).setMesh(doc.createMesh('Trim_L').addPrimitive(primOf(doc, buffer, left, chrome))));
  car.addChild(doc.createNode('Trim_R').setTranslation([0.92, 0.4, 0]).setMesh(doc.createMesh('Trim_R').addPrimitive(primOf(doc, buffer, right, chrome))));
  doc.createScene('Scene').addChild(car);
  const sub = await mkdtemp(join(dir, 'near-pair-'));
  const input = await writeGlb(doc, join(sub, 'car.glb'));
  const levels = [{ ratio: 0.25 }, { ratio: 0.06 }];
  const exact = await runKit({ input, hints: { levels, simplify: { symmetry: 'exact' } }, outDir: join(sub, 'exact'), sheet: false });
  assert.ok(!exact.levels[2].mirrored?.some(m => m.includes('Trim_R')), 'exact symmetry does not pair them');
  const near = await runKit({ input, hints: { levels }, outDir: join(sub, 'near'), sheet: false });
  assert.equal(near.ok, true, JSON.stringify(near.checks.failed));
  for (const n of [1, 2]) {
    assert.ok(near.levels[n].mirrored?.some(m => m.includes('Trim_R') && m.includes('Trim_L') && m.endsWith('(near)')), JSON.stringify(near.levels[n].mirrored));
    const L = await read(near.levels[n].file);
    const [l, r] = ['Trim_L', 'Trim_R'].map(name => nodeNamed(L, name));
    const [pl, pr] = [l, r].map(node => node.getMesh().listPrimitives()[0]);
    assert.equal(tris(pl), tris(pr), `LOD${n}: ${tris(pl)} vs ${tris(pr)}`);
    // world corners of the follower are the mirror images of the leader's
    const corners = (node, prim, sign) => {
      const m = node.getWorldMatrix(), p = prim.getAttribute('POSITION').getArray();
      return new Set([...prim.getIndices().getArray()].map(i => {
        const [x, y, z] = [p[i * 3], p[i * 3 + 1], p[i * 3 + 2]];
        const w = [0, 1, 2].map(c => m[c] * x + m[4 + c] * y + m[8 + c] * z + m[12 + c]);
        return `${(sign * w[0]).toFixed(3)},${w[1].toFixed(3)},${w[2].toFixed(3)}`;
      }));
    };
    assert.deepEqual([...corners(r, pr, -1)].sort(), [...corners(l, pl, 1)].sort());
  }
});

// --- wiper arms: islands next to the blades -------------------------------------------------------------------------

test('rules near: trim islands beside a wiper blade drop at LOD2; a far strip and a big neighbour stay', async () => {
  const doc = new Document(), buffer = doc.createBuffer();
  const mat = (name, color) => doc.createMaterial(name).setBaseColorFactor([...color, 1]);
  const body = doc.createMesh('Body_Mesh')
    .addPrimitive(primOf(doc, buffer, sphere(40, 56, [0.9, 0.6, 2.2]), mat('Paint', [0.1, 0.25, 0.5])))
    .addPrimitive(primOf(doc, buffer, box([0.6, 0.02, 0.02]), mat('Wiper_Rubber', [0.02, 0.02, 0.02])))
    .addPrimitive(primOf(doc, buffer, concat([
      [box([0.5, 0.015, 0.015]), [0, 0.025, 0]], // the arm, lying on the blade
      [box([0.05, 0.05, 3.6]), [0.95, -0.4, 0]], // a sill strip far away
      [box([1.6, 0.02, 0.3]), [0, -0.025, -0.17]], // the cowl panel under the blade: touching, but far bigger
    ]), mat('Trim_SatinBlack', [0.03, 0.03, 0.03])));
  doc.createScene('Scene').addChild(doc.createNode('Car').addChild(doc.createNode('Body').setMesh(body)));
  const sub = await mkdtemp(join(dir, 'wiper-'));
  const input = await writeGlb(doc, join(sub, 'car.glb'));
  const rules = [{ material: 'Trim_*', near: { material: 'Wiper_*' }, dropFromLevel: 2 }];
  const report = await runKit({ input, hints: { levels: [{ ratio: 0.5 }, { ratio: 0.3 }], rules }, outDir: sub, sheet: false, keepFailed: true });
  const trimAt = async n => nodeNamed(await read(report.levels[n].file), 'Body').getMesh().listPrimitives().find(p => p.getMaterial()?.getName() === 'Trim_SatinBlack');
  const regions = prim => {
    const p = prim.getAttribute('POSITION').getArray(), ix = prim.getIndices().getArray(), out = { arm: 0, sill: 0, cowl: 0 };
    for (let t = 0; t < ix.length; t += 3) {
      const [x, y, z] = [0, 1, 2].map(c => (p[ix[t] * 3 + c] + p[ix[t + 1] * 3 + c] + p[ix[t + 2] * 3 + c]) / 3);
      if (x > 0.5) out.sill++; else if (y > 0.015) out.arm++; else if (z < -0.01 || y < -0.02) out.cowl++;
    }
    return out;
  };
  assert.ok(regions(await trimAt(1)).arm > 0, 'LOD1 keeps the arm');
  const lod2 = regions(await trimAt(2));
  assert.equal(lod2.arm, 0, JSON.stringify(lod2));
  assert.ok(lod2.sill > 0 && lod2.cowl > 0, JSON.stringify(lod2));
  assert.ok(report.levels[2].dropped.some(d => d.includes('Trim_SatinBlack') && /\(1 island, /.test(d)), JSON.stringify(report.levels[2].dropped));
});

test('vehicle preset: LOD2 drops trim beside the wipers, floors the door glass, keeps paint finer', () => {
  const s = resolveHints(loadHints({ extends: 'vehicle' }).raw);
  const arms = decide(s, 2, ['Body', 'Body_Mesh'], 'Trim_SatinBlack').islandDrops;
  assert.ok(arms.some(r => r.test('Wiper_Rubber') && r.dropFromLevel === 2), JSON.stringify(arms));
  assert.equal(decide(s, 2, ['Glass_Door_FL'], 'Glass_Dark').minTriangles >= 24, true);
  assert.ok(decide(s, 2, ['Door_FL_Mesh'], 'Paint').ratioScale > 1);
});

// --- backers behind glass -------------------------------------------------------------------------------------------

test('backers: cells seen through the glass are left out, even right behind a gap (0.5.2: the windscreen slab)', async () => {
  const sub = await mkdtemp(join(dir, 'glass-'));
  const doc = slitVan();
  // the nose becomes a windscreen: the backer slab across the shut line is in plain view through it
  const glass = doc.createMaterial('Glass_Dark').setBaseColorFactor([0.02, 0.02, 0.02, 0.6]).setAlphaMode('BLEND');
  for (const prim of nodeNamed(doc, 'Nose').getMesh().listPrimitives()) prim.setMaterial(glass);
  const input = await writeGlb(doc, join(sub, 'van.glb'));
  const hints = backer => ({ rules: [{ match: 'Interior', dropFromLevel: 1 }], levels: [{}], backers: [{ name: 'Backer', auto: true, margin: 0.04, ...backer }] });
  const open = await runKit({ input, hints: hints({ throughGlass: true }), outDir: join(sub, 'a'), sheet: false, keepFailed: true });
  const tinted = await runKit({ input, hints: hints({}), outDir: join(sub, 'b'), sheet: false, keepFailed: true });
  const [a, b] = [open, tinted].map(r => r.levels[1].backers[0]);
  assert.ok(a.cells > 0 && b.cells > 0, `${JSON.stringify(a)} ${JSON.stringify(b)}`);
  assert.ok(b.cells < a.cells, `fewer cells behind glass: ${b.cells} vs ${a.cells}`);
  // 0.5.1 let a full-width box through when it sat right behind a gap; 0.5.2 lets nothing through that shows in front of
  // LOD0's cabin, so a slit with only open cabin behind it stays open here (real cars keep the door cards that close it)
  assert.ok(open.warnings.every(w => w.kind !== 'seeThrough'), JSON.stringify(open.warnings));
});

// --- pilot cars -----------------------------------------------------------------------------------------------------

test('pilot cars: LOD2 adds no wedges (shading seams under carkit-like levels), door glass mirrored, wiper arms dropped', async () => {
  const { readFile } = await import('node:fs/promises');
  const { fileURLToPath } = await import('node:url');
  const pilot = fileURLToPath(new URL('../examples/opencity-pilot/', import.meta.url));
  for (const [folder, name] of [['linden', 'linden_saloon'], ['skarv', 'skarv_gt']]) {
    const kit = JSON.parse(await readFile(join(pilot, folder, `${name}.kit.lod-report.json`), 'utf8'));
    const k = kit.levels[2];
    assert.ok(k.shadingDiff, name);
    assert.ok(k.shadingDiff.seamPct < 1 && k.shadingDiff.over35Pct < 1, `${name}: ${JSON.stringify(k.shadingDiff)}`);
    assert.ok(!kit.warnings.some(w => w.kind === 'shading' || w.kind === 'seeThrough'), `${name}: ${JSON.stringify(kit.warnings)}`);
    assert.ok(k.mirrored.includes('Glass_Door_FR|Glass_Dark = Glass_Door_FL|Glass_Dark (near)'), `${name}: ${JSON.stringify(k.mirrored)}`);
    assert.ok(k.dropped.some(d => /^Body_Mesh\/Trim_SatinBlack \(\d+ islands?, \d+ triangles\)$/.test(d)), `${name}: ${JSON.stringify(k.dropped)}`);
  }
});
