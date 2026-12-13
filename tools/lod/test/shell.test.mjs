// The shell pipeline (lib/shell.mjs): closed, one-material levels, and the oriented coverage check that fails a lost panel.
import assert from 'node:assert/strict';
import { mkdtemp, readdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { buildShell, compareCoverage, covers, packReference, referenceViews, soup, unpackReference } from '../index.mjs';
import { collapse } from '../lib/collapse.mjs';
import { turnNeedles } from '../lib/needles.mjs';
import { collect, only, resolveShellSpec, shade, visibleShell } from '../lib/shell.mjs';
import { findWheels, wheelCap, wheelDisc, wheelHub, wheelRing, wheelWells } from '../lib/wheels.mjs';
import { main } from '../shell.mjs';
import { slitVan, sphere, writeGlb } from './fixtures.mjs';

// coarser cameras and cells than the defaults: the van has no detail, and the tests build it five times
const SPEC = { see: { azimuths: 12, elevations: [-3, 18, 56], metresPerPixel: 0.02 }, liner: { cellM: 0.05, closeM: 0.06, triangles: 200 }, wrap: { cellM: 0.05, closeM: 0.06 }, defaultPart: 1, parts: [{ part: 0, material: 'Paint' }], levels: [{ name: 'near', triangles: 900 }, { name: 'far', method: 'wrap', triangles: 300, coverage: { maxPieceCm2: 200 } }] };
const triangles = doc => collect(doc, resolveShellSpec(SPEC));
const judge = (tris, reference, limit = SPEC.levels[1].coverage) => { const c = compareCoverage(tris, reference); return { ...c, ok: covers(c, { maxLostPct: 1, maxPieceCm2: 60, maxThroughCm2: 120, ...limit }) }; };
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
    const p = l.positions, edge = (a, b) => [0, 1, 2].map(k => p[b * 3 + k] - p[a * 3 + k]);
    for (let t = 0; t < l.index.length; t += 3) { const u = edge(l.index[t], l.index[t + 1]), v = edge(l.index[t], l.index[t + 2]); assert.ok(Math.hypot(u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]) > 1e-10, `${l.name}: triangle ${t / 3} has no area`); }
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

test('a slit too narrow to be a lost piece still fails: the background shows through it', () => {
  const tris = triangles(slitVan()), reference = referenceViews(tris), whole = judge(tris, reference);
  assert.equal(whole.throughCm2, 0);
  // the skin only, with the roof 3 cm short along one side: 1080 cm2 of sky, in no place wider than two pixels
  const shell = only(tris, t => ![0, 1, 2].some(k => Math.hypot(tris.positions[t * 9 + k * 3] / 0.82, (tris.positions[t * 9 + k * 3 + 1] - 0.8) / 0.5) < 1.01 && Math.abs(tris.positions[t * 9 + k * 3 + 2]) < 1.47));
  const slit = { ...shell, positions: shell.positions.slice() };
  for (let i = 0; i < slit.positions.length; i += 3) if (slit.positions[i + 1] > 1.29 && slit.positions[i] > 0.91) slit.positions[i] = 0.85;
  const floorless = only(slit, t => ![0, 1, 2].every(k => slit.positions[t * 9 + k * 3 + 1] < 0.31)), c = judge(floorless, reference);
  assert.ok(c.throughCm2 > 400, `${c.throughCm2} cm2 through`);
  assert.equal(c.ok, false);
});

test('a point that stands wrong in the model is moved for the levels and the reference alike', () => {
  const at = move => collect(slitVan(), resolveShellSpec({ ...SPEC, move })), top = t => t.positions.reduce((m, v, i) => (i % 3 === 1 ? Math.max(m, v) : m), 0);
  const before = at([]), roof = { material: 'Paint', within: [[-2, 1.335, -2], [2, 1.4, 2]], by: [0, 0.05, 0] };
  assert.ok(Math.abs(top(at([roof])) - top(before) - 0.05) < 1e-6);
  assert.deepEqual(at([{ ...roof, material: 'Trim_*' }]).positions, before.positions); // another material's points stay
  assert.throws(() => resolveShellSpec({ ...SPEC, move: [{ material: 'Paint', by: [0, 1, 0] }] }), /move\[0\]/);
});

test('a part rule can take only the triangles inside a box', () => {
  const at = parts => collect(slitVan(), resolveShellSpec({ ...SPEC, parts: [...parts, ...SPEC.parts] })), plain = at([]);
  const box = [[-2, 1.2, -3], [2, 2, 3]], roof = at([{ part: 7, material: 'Paint', within: box }]);
  const held = t => [0, 1, 2].every(c => plain.positions[t * 9 + c * 3 + 1] >= 1.2), paint = SPEC.parts.find(r => r.material === 'Paint').part;
  let moved = 0;
  roof.part.forEach((p, t) => { const want = held(t) && plain.part[t] === paint ? 7 : plain.part[t]; assert.equal(p, want, `triangle ${t}`); moved += p === 7; });
  assert.ok(moved > 0 && moved < plain.part.filter(p => p === paint).length, `${moved} triangles`); // some of the paint, not all
  assert.throws(() => resolveShellSpec({ ...SPEC, parts: [{ part: 1, within: [[0, 0, 0]] }] }), /parts\[0\]/);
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
    // a far level's rim reaches in behind the tyre's wall all the way round: past the bead's chord, short of the tread
    const cap = wheelCap(w, { spokes: 5, segments }), edge = [];
    for (let i = 0; i < cap.positions.length; i += 3) { const r = Math.hypot(cap.positions[i + 1] - w.centre[1], cap.positions[i + 2] - w.centre[2]); if (r > 0.01) edge.push(r); }
    assert.ok(Math.min(...edge) * Math.cos(Math.PI / segments) > 0.25 && Math.max(...edge) < 0.3);
  }
});

test('the dark block between the arches stays behind a side that tucks in', () => {
  const wheel = (side, z) => ({ centre: [side * 0.75, 0.34, z], side, radius: 0.34, bore: 0.22, half: 0.11, dishM: 0.075, discPart: 1 }), pair = [wheel(-1, 1.2), wheel(1, 1.2)];
  const reach = w => [0, 1].map(k => (k ? 1 : -1) * w.positions.filter((_, i) => i % 3 === 0).reduce((m, x) => Math.max(m, (k ? 1 : -1) * x), -Infinity));
  const [left, right] = reach(wheelWells(pair));
  assert.ok(left < -0.77 && right > 0.77);
  const [l, r] = reach(wheelWells(pair, { skin: (side, y) => side * (y < 0.4 ? 0.74 : 0.9) })); // the sill stands further in than the arch
  assert.ok(Math.abs(r - 0.71) < 1e-9 && Math.abs(l + 0.71) < 1e-9, `${l} ${r}`);
  assert.deepEqual(reach(wheelWells(pair, { skin: (side, y) => (y < 0.4 ? side * 0.2 : null) })), [left, right]); // nothing near: the open arch itself
});

/** A flat quad facing +z as a triangle list, cut as `cuts` say (corners as [x, y]). */
const flat = (cuts, z = 0) => ({ positions: Float32Array.from(cuts.flat().flatMap(([x, y]) => [x, y, z])), normals: Float32Array.from(cuts.flat().flatMap(() => [0, 0, 1])), part: new Uint8Array(cuts.length), group: new Uint8Array(cuts.length) });
const SEE = resolveShellSpec(SPEC).see;

test('the needles of a panel corner stay with the panel, and what no camera looks at squarely goes', () => {
  // a square whose corner is closed by a fan of needles a tenth of a millimetre wide: no pixel grid sees them one by one
  const fan = Array.from({ length: 40 }, (_, i) => [[0, 0], [0.1, i * 0.0001], [0.1, (i + 1) * 0.0001]]), panel = flat([[[0, 0], [0.1, 0.004], [0, 1]], [[0.1, 0.004], [0.1, 1], [0, 1]], ...fan]);
  panel.part = Uint8Array.from(panel.part, (_, t) => t);
  const { shell, grown } = visibleShell(panel, { ...SEE, metresPerPixel: 0.005 });
  assert.equal(new Set(shell.part).size, panel.part.length);
  assert.ok(grown > 20, `${grown}`);
  // the same needles standing in the plane behind a wall do not come back through it
  const hidden = flat(fan, -0.2), wall = flat([[[-2, -2], [3, -2], [3, 3]], [[-2, -2], [3, 3], [-2, 3]]]), back = flat([[[-2, -2], [3, 3], [3, -2]], [[-2, -2], [-2, 3], [3, 3]]], -0.4);
  const both = { positions: Float32Array.from([...wall.positions, ...back.positions, ...hidden.positions]), normals: Float32Array.from([...wall.normals, ...back.normals.map(v => -v), ...hidden.normals]), part: Uint8Array.from({ length: 4 + fan.length }, (_, t) => (t < 4 ? 0 : 1)), group: new Uint8Array(4 + fan.length) };
  assert.equal(visibleShell(both, { ...SEE, metresPerPixel: 0.01 }).shell.part.filter(v => v === 1).length, 0);
});

test('the back of a panel seen through an opening is closed there, and nowhere else', () => {
  // a box of one-sided sheets with a hole in its front: the camera looks in through it at the insides of the others
  const quad = (a, b, c, d) => [[a, b, c], [a, c, d]], P = (x, y, z) => [x, y, z], sheets = [
    ...quad(P(-1, 0, 1), P(-0.3, 0, 1), P(-0.3, 1, 1), P(-1, 1, 1)), ...quad(P(0.3, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0.3, 1, 1)), // the front, but for its middle
    ...quad(P(1, 0, -1), P(-1, 0, -1), P(-1, 1, -1), P(1, 1, -1)), ...quad(P(-1, 0, -1), P(-1, 0, 1), P(-1, 1, 1), P(-1, 1, -1)), ...quad(P(1, 0, 1), P(1, 0, -1), P(1, 1, -1), P(1, 1, 1)),
    ...quad(P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1)), ...quad(P(-1, 0, -1), P(1, 0, -1), P(1, 0, 1), P(-1, 0, 1))];
  const tris = { positions: Float32Array.from(sheets.flat(2)), normals: new Float32Array(sheets.length * 9), part: new Uint8Array(sheets.length), group: new Uint8Array(sheets.length) };
  const see = { ...SEE, metresPerPixel: 0.01, twinShare: 9 }; // no twins: the step under test is the only one that can close it
  const { shell, patched } = visibleShell(tris, see, null, 7), reference = referenceViews(tris);
  const backs = [...shell.part.keys()].filter(t => shell.part[t] === 7); // in the part asked for
  assert.ok(backs.length >= 8 && backs.length <= patched && patched <= 10, `${backs.length} of ${patched}`); // the walls behind the hole
  assert.ok(backs.every(t => ![2, 5, 8].every(k => shell.positions[t * 9 + k] > 0.9))); // not the front itself
  assert.ok(compareCoverage(tris, reference).throughCm2 > 400);
  assert.equal(compareCoverage(shell, reference).throughCm2, 0);
});

test('turning a needle closes the same surface without it', () => {
  // a strip whose lower edge carries a point 1 mm above it: the triangle between them is a needle with its normal on end
  const positions = Float32Array.from([0, 0, 0, 1, 0, 0, 0.5, 0.001, 0.0008, 1, 0.5, 0, 0, 0.5, 0, 0.5, -0.4, 0]), index = Uint32Array.from([0, 1, 2, 2, 1, 3, 2, 3, 4, 0, 2, 4, 1, 0, 5]);
  const before = index.slice(), area = ix => { let a = 0; for (let t = 0; t < ix.length; t += 3) { const [p, q, r] = [0, 1, 2].map(k => positions.slice(ix[t + k] * 3, ix[t + k] * 3 + 3)); a += ((q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])) / 2; } return a; };
  assert.equal(turnNeedles(positions, index), 1);
  assert.equal(index.length, before.length);
  assert.ok(Math.abs(area(index) - area(before)) < 1e-6);
  assert.ok(![0, 3, 6, 9, 12].some(t => [0, 1, 2].every(v => index.slice(t, t + 3).includes(v)))); // the needle 0 1 2 is gone
  assert.equal(turnNeedles(positions, index), 0);
  const edges = new Map(); // still one sheet: every inner edge is walked once each way
  for (let t = 0; t < index.length; t += 3) for (let k = 0; k < 3; k++) { const a = index[t + k], b = index[t + (k + 1) % 3]; assert.ok(!edges.has(`${a},${b}`)); edges.set(`${a},${b}`, 1); }
});

test('a flat panel keeps its own normal at an outline that settled on its rolled edge', () => {
  const s = Math.SQRT1_2, positions = [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0], index = Uint32Array.from([0, 1, 2, 0, 2, 3]);
  const { normals } = shade({ positions, index, part: [0, 0, 0, 0], authored: [[[s, 0, s]], [[0, 0, 1]], [[0, 0, 1]], [[0, 0, 1]]] }, null, { creaseDeg: 42, maxNormalDeg: 38 });
  for (let i = 2; i < normals.length; i += 3) assert.ok(normals[i] > Math.cos(0.11), `${normals[i]}`);
  // where the faces do bend, the authored normal is what rounds them
  const bent = shade({ positions: [0, 0, 0, 1, 0, -0.3, 1, 1, -0.3, 0, 1, 0, -1, 0, -0.3, -1, 1, -0.3], index: Uint32Array.from([0, 1, 2, 0, 2, 3, 4, 0, 3, 4, 3, 5]), part: new Array(6).fill(0), authored: [[[0.2, 0, 0.98]], [[0.5, 0, 0.87]], [[0.5, 0, 0.87]], [[0, 0, 1]], [[-0.5, 0, 0.87]], [[-0.5, 0, 0.87]]] }, null, { creaseDeg: 42, maxNormalDeg: 38 });
  const at0 = bent.positions.findIndex((_, i) => i % 3 === 0 && bent.positions[i] === 0 && bent.positions[i + 1] === 0);
  assert.ok(Math.abs(bent.normals[at0] - 0.2) < 0.01, `${bent.normals[at0]}`);
});

test('a corner that stopped on the chamfer of a panel\'s edge takes the panel\'s own normal from 2 mm away', () => {
  // the source: a panel corner (vertex 4) and, 2 mm beside it, the chamfer the collapse kept (vertex 0); vertex 5 is as near, in another part
  const s = Math.sin(0.4), c = Math.cos(0.4), lean = Math.sin(0.05), up = Math.cos(0.05);
  const mesh = { positions: [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 0.002, 0, 0, 0, 0.002, 0], index: Uint32Array.from([0, 1, 2, 0, 2, 3]), part: [0, 0, 0, 0, 0, 1], authored: [[[s, 0, c]], [[0, 0, 1]], [[0, 0, 1]], [[0, 0, 1]], [[lean, 0, up]], [[0, 0, 1]]] };
  const at = nearM => { const r = shade(mesh, null, { creaseDeg: 42, maxNormalDeg: 38, nearM }), v = r.part.findIndex((_, i) => r.positions[i * 3] === 0 && r.positions[i * 3 + 1] === 0); return r.normals[v * 3]; };
  assert.ok(at(0) > 0.09, 'without neighbours the chamfer bends it as far as the limit lets it');
  assert.ok(Math.abs(at(0.006) - lean) < 1e-6, `${at(0.006)}`);
  assert.equal(at(0.001), at(0), 'farther than nearM is not a neighbour');
});

test('the cap of a hub closes the bore of the rim and stands on it', () => {
  const w = { centre: [0.8, 0.35, 1.3], side: 1, rimPart: 10 }, rim = { positions: [0.9, 0.39, 1.3, 0.89, 0.31, 1.3, 0.95, 0.35, 1.6] }; // the last one is the rim's edge, not the hub
  for (const side of [1, -1]) {
    const cap = wheelHub({ ...w, side, centre: [0.8 * side, 0.35, 1.3] }, { positions: rim.positions.map((v, i) => i % 3 ? v : v * side) }, { hubM: 0.045 });
    assert.equal(cap.index.length / 3, 10);
    for (let i = 0; i < cap.positions.length; i += 3) assert.ok((cap.positions[i] * side) >= 0.9 && (cap.positions[i] * side) < 0.91 && Math.hypot(cap.positions[i + 1] - 0.35, cap.positions[i + 2] - 1.3) < 0.0451);
    for (let t = 0; t < cap.index.length; t += 3) { const p = k => cap.positions.slice(cap.index[t + k] * 3, cap.index[t + k] * 3 + 3), [a, b, c] = [p(0), p(1), p(2)]; assert.ok(((b[1] - a[1]) * (c[2] - a[2]) - (b[2] - a[2]) * (c[1] - a[1])) * side > 0, 'faces outwards'); }
  }
  assert.equal(wheelHub(w, { positions: [0.9, 0.35, 1.7] }).index.length, 0);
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

test('the line between two parts keeps its shape however few triangles are left', () => {
  // a wheel arch: a half ring in two parts, folded along the line between them at a radius of 0.4 m. A place that folds a face over must not be
  // traded at once for a far worse one: that pulled spikes of 12 to 87 mm into this line
  const rings = 24, segs = 72, positions = [], index = [], part = [];
  for (let j = 0; j <= rings; j++) for (let i = 0; i <= segs; i++) {
    const r = 0.2 + j * 0.4 / rings, a = Math.PI * i / segs, d = r - 0.4;
    positions.push(r * Math.cos(a), r * Math.sin(a), d < 0 ? -0.5 * d : 0.15 * d * d);
  }
  for (let j = 0; j < rings; j++) for (let i = 0; i < segs; i++) { const a = j * (segs + 1) + i, b = a + 1, c = a + segs + 1, d = c + 1; index.push(a, c, d, a, d, b); part.push(j < rings / 2 ? 0 : 1, j < rings / 2 ? 0 : 1); }
  for (const target of [600, 300, 150, 50]) {
    const small = collapse({ positions: Float32Array.from(positions), index: Uint32Array.from(index), part: Uint8Array.from(part) }, target, { outline: 1.5, maxErrorM: 0.12 });
    let off = 0; // how far a part reaches over the line
    for (let t = 0; t < small.part.length; t++) for (let k = 0; k < 3; k++) { const v = small.index[t * 3 + k] * 3, r = Math.hypot(small.positions[v], small.positions[v + 1]); off = Math.max(off, small.part[t] ? 0.4 - r : r - 0.4); }
    assert.ok(small.part.length <= target && off < 0.005, `${target}: ${small.part.length} triangles, ${(off * 1000).toFixed(1)} mm over the line`);
  }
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
