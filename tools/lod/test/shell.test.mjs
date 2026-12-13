// The shell pipeline (lib/shell.mjs): closed, one-material levels, and the oriented coverage check that fails a lost panel.
import assert from 'node:assert/strict';
import { mkdtemp, readdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { buildShell, compareCoverage, packReference, referenceViews, soup, unpackReference } from '../index.mjs';
import { collapse } from '../lib/collapse.mjs';
import { collect, only, resolveShellSpec } from '../lib/shell.mjs';
import { findWheels, wheelDisc, wheelRing } from '../lib/wheels.mjs';
import { main } from '../shell.mjs';
import { slitVan, sphere, writeGlb } from './fixtures.mjs';

// coarser cameras and cells than the defaults: the van has no detail, and the tests build it five times
const SPEC = { see: { azimuths: 12, elevations: [-3, 18, 56], metresPerPixel: 0.02 }, liner: { cellM: 0.05, closeM: 0.06, triangles: 200 }, wrap: { cellM: 0.05, closeM: 0.06 }, defaultPart: 1, parts: [{ part: 0, material: 'Paint' }], levels: [{ name: 'near', triangles: 900 }, { name: 'far', method: 'wrap', triangles: 300, coverage: { maxPieceCm2: 200 } }] };
const triangles = doc => collect(doc, resolveShellSpec(SPEC));
const judge = (tris, reference, limit = SPEC.levels[1].coverage) => { const c = compareCoverage(tris, reference); return { ...c, ok: c.lostPct <= 1 && c.largestCm2 <= limit.maxPieceCm2 }; };
/** A van whose tail is one sheet that faces inwards: a double-sided material hides that in the full model. */
const turned = () => {
  const doc = slitVan(), prim = doc.getRoot().listMeshes().find(m => m.getName() === 'Tail').listPrimitives()[0], index = prim.getIndices(), p = prim.getAttribute('POSITION').getArray(), a = index.getArray(), sheet = [];
  for (let i = 0; i < a.length; i += 3) if ([0, 1, 2].every(k => p[a[i + k] * 3 + 2] > 0)) sheet.push(a[i], a[i + 1], a[i + 2]);
  index.setArray(Uint32Array.from(sheet));
  return doc;
};
const built = buildShell(turned(), SPEC);

test('both levels of a van cover the full model with back faces culled, within budget and inside its bounds', async () => {
  const { levels, full } = await built;
  for (const [i, l] of levels.entries()) {
    assert.ok(l.ok, `${l.name}: ${l.coverage.lostPct} % ${l.coverage.largestCm2} cm2`);
    assert.ok(l.triangles <= SPEC.levels[i].triangles * 1.05, `${l.name}: ${l.triangles}`);
    assert.equal(l.positions.length, l.part.length * 3);
    for (let k = 0; k < l.normals.length; k += 3) assert.ok(Math.abs(Math.hypot(l.normals[k], l.normals[k + 1], l.normals[k + 2]) - 1) < 1e-3);
  }
  const max = full.positions.reduce((m, v) => Math.max(m, v), 0);
  for (const l of levels) assert.ok(l.positions.reduce((m, v) => Math.max(m, v), 0) < max + 0.06);
});

test('a panel wound the wrong way is turned round, not lost', async () => {
  const { reference, full, report } = await built;
  assert.ok(report.source.turned > 0);
  const raw = judge(full, reference);
  assert.equal(raw.ok, false); // the model itself, one-sided: its tail is open
  assert.ok(raw.views.find(v => v.name === 'rear').lostPct > 50);
});

test('what nothing sees from outside is dropped', async () => {
  const { report, full } = await built;
  assert.ok(report.source.shell < full.part.length / 2, `${report.source.shell} of ${full.part.length}`);
});

test('taking one door off a level fails the check, in the view that shows it', async () => {
  const { levels, reference } = await built;
  for (const l of levels) {
    const whole = soup(l), open = only({ ...whole, normals: new Float32Array(whole.positions.length), group: new Uint8Array(whole.part.length) }, t => {
      const c = [0, 1, 2].map(k => (whole.positions[t * 9 + k] + whole.positions[t * 9 + 3 + k] + whole.positions[t * 9 + 6 + k]) / 3);
      return !(c[0] > 0.8 && c[2] > 0.05 && c[2] < 1.45);
    });
    assert.ok(open.part.length < whole.part.length);
    const c = judge(open, reference);
    assert.equal(c.ok, false);
    assert.ok(c.views.find(v => v.name === 'left').lostPct > 20, `${l.name}: ${c.views.find(v => v.name === 'left').lostPct}`);
    assert.ok(c.views.find(v => v.name === 'right').lostPct < 1);
  }
});

test('a panel in the wrong part is lost paint', () => {
  const tris = triangles(slitVan()), reference = referenceViews(tris);
  assert.equal(judge(tris, reference).ok, true);
  const wrong = { ...tris, part: tris.part.slice() };
  for (let t = 0; t < wrong.part.length; t++) if (tris.positions[t * 9 + 1] > 1.3 && tris.positions[t * 9 + 4] > 1.3 && tris.positions[t * 9 + 7] > 1.3) wrong.part[t] = 1; // the roof
  const c = judge(wrong, reference);
  assert.equal(c.ok, false);
  assert.equal(c.views.reduce((a, b) => (b.lostPct > a.lostPct ? b : a)).name, 'top');
});

test('a reference survives its file and judges the same', () => {
  const tris = triangles(slitVan()), reference = referenceViews(tris), bytes = packReference(reference), back = unpackReference(bytes);
  assert.ok(bytes.length < 60_000, `${bytes.length}`);
  assert.deepEqual(back.map(v => v.name), reference.map(v => v.name));
  back.forEach((v, n) => { assert.deepEqual(v.part, reference[n].part); v.depth.forEach((d, i) => assert.ok(d === reference[n].depth[i] || Math.abs(d - reference[n].depth[i]) < 0.0025)); });
  assert.equal(judge(tris, back).ok, true);
  assert.throws(() => unpackReference(Buffer.from('not a reference file')), /GSCOV1/);
});

test('the build is the same every time', async () => {
  const a = await built, b = await buildShell(turned(), SPEC);
  for (const [i, l] of a.levels.entries()) { assert.deepEqual(l.positions, b.levels[i].positions); assert.deepEqual(l.index, b.levels[i].index); assert.deepEqual(l.part, b.levels[i].part); }
});

test('a lathed tyre is round and closed at every budget, and its disc faces both ways', () => {
  const tube = { positions: [], part: [] }; // two tyres, as their points
  for (const side of [-1, 1]) for (let i = 0; i < 64; i++) for (const [x, r] of [[-0.1, 0.22], [-0.11, 0.3], [-0.08, 0.34], [0.08, 0.34], [0.11, 0.3], [0.1, 0.22]]) {
    const a = (i / 64) * Math.PI * 2, p = [side * 0.7 + x, 0.34 + r * Math.sin(a), 1.2 + r * Math.cos(a)];
    tube.positions.push(...p, ...p, ...p); tube.part.push(1);
  }
  const wheels = findWheels(tube);
  assert.equal(wheels.length, 2);
  for (const w of wheels) for (const segments of [12, 24]) {
    assert.ok(Math.abs(w.radius - 0.34) < 1e-3 && Math.abs(w.bore - 0.22) < 1e-3);
    const ring = wheelRing(w, { segments, bands: 3 });
    assert.equal(ring.index.length / 3, segments * 3 * 2);
    for (let i = 0; i < ring.positions.length; i += 3) { const r = Math.hypot(ring.positions[i + 1] - w.centre[1], ring.positions[i + 2] - w.centre[2]); assert.ok(r > 0.21 && r < 0.341); }
    const disc = soup(wheelDisc(w, { segments })); let left = 0, right = 0;
    for (let t = 0; t < disc.part.length; t++) { const o = t * 9, p = disc.positions; const nx = (p[o + 4] - p[o + 1]) * (p[o + 8] - p[o + 2]) - (p[o + 5] - p[o + 2]) * (p[o + 7] - p[o + 1]); if (nx > 0) left++; else right++; }
    assert.equal(left, right);
  }
});

test('the collapse keeps the outline between two parts', () => {
  const s = sphere(32, 48, [1, 1, 1]), seen = new Map(), positions = [], remap = [], index = [], part = [];
  for (let i = 0; i < s.positions.length; i += 3) { const key = [0, 1, 2].map(k => s.positions[i + k].toFixed(5).replace('-0.00000', '0.00000')).join(); if (!seen.has(key)) { seen.set(key, positions.length / 3); positions.push(...s.positions.slice(i, i + 3)); } remap.push(seen.get(key)); }
  for (let t = 0; t < s.indices.length; t += 3) { const v = [0, 1, 2].map(k => remap[s.indices[t + k]]); if (new Set(v).size < 3) continue; index.push(...v); part.push(v.every(i => positions[i * 3 + 1] > 0.195 - 1e-6) ? 2 : 0); }
  const small = collapse({ positions: Float32Array.from(positions), index: Uint32Array.from(index), part: Uint8Array.from(part) }, 220, { outline: 3, maxErrorM: 0.2 });
  assert.ok(small.part.length <= 226, `${small.part.length}`);
  const of = (p, i, partOf) => { let area = 0; for (let t = 0; t < partOf.length; t++) if (partOf[t] === 2) { const [a, b, c] = [0, 1, 2].map(k => Array.from(p.slice(i[t * 3 + k] * 3, i[t * 3 + k] * 3 + 3))); const e = b.map((v, k) => v - a[k]), f = c.map((v, k) => v - a[k]); area += Math.hypot(e[1] * f[2] - e[2] * f[1], e[2] * f[0] - e[0] * f[2], e[0] * f[1] - e[1] * f[0]) / 2; } return area; };
  const before = of(positions, index, part), after = of(small.positions, small.index, small.part);
  assert.ok(Math.abs(after / before - 1) < 0.08, `${before} -> ${after}`);
});

test('the CLI writes the levels, checks them, and refuses a level that lost a panel', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'gs-shell-'));
  try {
    const glb = await writeGlb(slitVan(), join(dir, 'van.glb')), spec = join(dir, 'shell.json');
    await writeFile(spec, JSON.stringify(SPEC));
    assert.equal(await main(['build', glb, '--spec', spec, '--out-dir', dir]), 0);
    assert.deepEqual((await readdir(dir)).sort(), ['shell.json', 'van.coverage.bin', 'van.far.glb', 'van.glb', 'van.near.glb']);
    assert.equal(await main(['check', glb, join(dir, 'van.near.glb'), join(dir, 'van.far.glb'), '--spec', spec]), 0);
    const open = slitVan(); open.getRoot().listNodes().find(n => n.getName() === 'Door_FL').dispose();
    const other = join(dir, 'open'); // a van that never had that door is not what the full one shows
    await main(['build', await writeGlb(open, join(dir, 'open.glb')), '--spec', spec, '--out-dir', other, '--keep-failed']);
    assert.equal(await main(['check', glb, join(other, 'open.near.glb'), '--spec', spec]), 2);
    await writeFile(spec, JSON.stringify({ ...SPEC, levels: [{ ...SPEC.levels[0], coverage: { maxLostPct: -1 } }] })); // no level can pass this
    const none = join(dir, 'none');
    assert.equal(await main(['build', glb, '--spec', spec, '--out-dir', none]), 2); // nothing is written but the reference
    assert.deepEqual(await readdir(none), ['van.coverage.bin']);
    await assert.rejects(buildShell(slitVan(), { ...SPEC, levels: [{ name: 'near', triangles: 40 }] }), /leave nothing for the body/);
    assert.equal(await main(['build']), 1);
  } finally { await rm(dir, { recursive: true, force: true }); }
});
