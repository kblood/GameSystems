// tools/lod kit: regression tests for the review findings on lane/lod-kit (overwrite safety, drops vs budgets,
// material-scoped drops, locks, quantized / meshopt / degenerate inputs, collapsed parts, sloppy fallback, hidden
// helper geometry, paste-able suggestions, check-mode advice).
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtemp, readFile, rm, stat, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS, EXTMeshoptCompression } from '@gltf-transform/extensions';
import { quantize, reorder } from '@gltf-transform/functions';
import { MeshoptDecoder, MeshoptEncoder } from 'meshoptimizer';
import { loadHints, matcher, resolveHints, runKit, starterHints, validateHints } from '../index.mjs';
import { renderWithBlender } from '../lib/blender-sheet.mjs';
import { toyCar, writeGlb } from './fixtures.mjs';

const CLI = fileURLToPath(new URL('../lod-kit.mjs', import.meta.url));
let dir;
before(async () => { dir = await mkdtemp(join(tmpdir(), 'gs-lod-review-')); });
after(async () => { await rm(dir, { recursive: true, force: true }); });

const LOCKS = { nodes: ['Door_FL', 'Lamp_Head_L', 'Car'], meshes: ['Lamp_*'], materials: ['Paint', 'Lamp_LED_*'] };
async function car(name, options) {
  const sub = await mkdtemp(join(dir, `${name}-`));
  return { sub, input: await writeGlb(toyCar(options), join(sub, `${name}.glb`)) };
}
const nodeNamed = (doc, name) => doc.getRoot().listNodes().find(n => n.getName() === name);
const io = async () => { await MeshoptDecoder.ready; await MeshoptEncoder.ready; return new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder, 'meshopt.encoder': MeshoptEncoder }); };

test('a failing build writes no LOD file, and a hand-made LOD beside the source is never overwritten without force', async () => {
  const { sub, input } = await car('overwrite');
  const handMade = join(sub, 'overwrite_lod1.glb');
  await writeGlb(toyCar(), handMade); // generator glTF-Transform: not the kit's
  const before = (await stat(handMade)).mtimeMs;
  const failing = await runKit({ input, hints: { levels: [{ maxTriangles: 10 }] }, sheet: false, reportDir: join(sub, 'failed') });
  assert.equal(failing.ok, false);
  assert.equal((await stat(handMade)).mtimeMs, before, 'failed build left the hand-made LOD alone');
  assert.equal(failing.levels[1].written, false);
  const refused = await runKit({ input, hints: { levels: [{ ratio: 0.5 }] }, sheet: false });
  assert.ok(refused.checks.failed.some(f => f.id === 'outputWritable'), JSON.stringify(refused.checks.failed));
  assert.equal((await stat(handMade)).mtimeMs, before, 'passing build refused to overwrite a file it did not make');
  const forced = await runKit({ input, hints: { levels: [{ ratio: 0.5 }] }, sheet: false, force: true });
  assert.equal(forced.ok, true, JSON.stringify(forced.checks.failed));
  const again = await runKit({ input, hints: { levels: [{ ratio: 0.4 }] }, sheet: false });
  assert.equal(again.ok, true, 'the kit may replace its own output');
  // render refuses a report whose level files were never written (before touching the checkout)
  const reportPath = failing.reportPath;
  await assert.rejects(renderWithBlender({ report: reportPath, opencity: sub }), /missing/);
});

test('drops are planned before the budget: dropped parts neither count nor force the rest down', async () => {
  const { sub, input } = await car('dropbudget');
  const budget = 6000;
  const plain = await runKit({ input, hints: { levels: [{ maxTriangles: budget }] }, outDir: join(sub, 'a'), sheet: false });
  const dropped = await runKit({ input, hints: { levels: [{ maxTriangles: budget }], rules: [{ match: 'Interior', dropFromLevel: 1 }] }, outDir: join(sub, 'b'), sheet: false });
  assert.equal(dropped.levels[1].fit.triangles, dropped.levels[1].triangles, 'fit.triangles is what the level holds');
  const io0 = new NodeIO();
  const tris = async (file, name) => nodeNamed(await io0.read(file), name).getMesh().listPrimitives()[0].getIndices().getCount() / 3;
  assert.ok(await tris(dropped.levels[1].file, 'Body') >= await tris(plain.levels[1].file, 'Body'), 'dropping the interior leaves more budget for the body');
});

test('a drop rule scoped to a material drops only those primitives; locked, emissive and locked-node drops are refused', async () => {
  const doc = toyCar();
  // give the door panel a second (chrome) primitive
  const door = nodeNamed(doc, 'Door_FL_Mesh').getMesh();
  const chrome = doc.getRoot().listMaterials().find(m => m.getName() === 'Chrome');
  const handle = nodeNamed(doc, 'Door_FL_Handle').getMesh().listPrimitives()[0];
  door.addPrimitive(handle.clone().setMaterial(chrome));
  const sub = await mkdtemp(join(dir, 'matdrop-'));
  const input = await writeGlb(doc, join(sub, 'matdrop.glb'));
  const hints = { lock: { nodes: ['Lamp_Head_L', 'Spoiler'] }, simplify: { keepEmissive: true },
    rules: [{ match: 'Door_FL_Mesh', material: 'Chrome', dropFromLevel: 1 }, { match: ['Lamp_Head_L', 'Spoiler'], dropFromLevel: 1 }] };
  const report = await runKit({ input, hints, outDir: sub, sheet: false });
  const out = await new NodeIO().read(report.levels[1].file);
  const mats = nodeNamed(out, 'Door_FL_Mesh').getMesh().listPrimitives().map(p => p.getMaterial().getName());
  assert.deepEqual(mats, ['Paint'], 'the chrome primitive went, the paint stayed');
  assert.ok(report.levels[1].dropped.includes('Door_FL_Mesh/Chrome'), JSON.stringify(report.levels[1].dropped));
  assert.ok(nodeNamed(out, 'Lamp_Head_L')?.getMesh(), 'emissive lamp on a locked node kept');
  assert.ok(nodeNamed(out, 'Spoiler')?.getMesh(), 'locked node keeps its mesh');
  const conflicts = report.warnings.filter(w => w.kind === 'conflict').map(w => w.message).join('\n');
  assert.match(conflicts, /Lamp_Head_L.*drop refused/);
  assert.match(conflicts, /Spoiler.*drop refused/);
});

test('a mesh lock given by mesh name is verified in check mode', async () => {
  const doc = toyCar();
  nodeNamed(doc, 'Trim_A').setName('TrimNode'); // node TrimNode draws mesh Trim_A
  const sub = await mkdtemp(join(dir, 'meshlock-'));
  const input = await writeGlb(doc, join(sub, 'meshlock.glb'));
  const lod = toyCar();
  nodeNamed(lod, 'Trim_A').setName('TrimNode');
  const position = nodeNamed(lod, 'TrimNode').getMesh().listPrimitives()[0].getAttribute('POSITION');
  position.setElement(0, [9, 9, 9]);
  const lod1 = await writeGlb(lod, join(sub, 'meshlock_lod1.glb'));
  const report = await runKit({ mode: 'check', input, levelFiles: [lod1], hints: { lock: { meshes: ['Trim_A'] }, checks: { boundsDriftPct: 100 } }, sheet: false });
  const fail = report.checks.failed.find(f => f.id === 'lockedMeshes');
  assert.ok(fail && /TrimNode geometry changed/.test(fail.detail), JSON.stringify(report.checks.failed));
});

test('levels merge per index over the longer list; /regex/g matches every time; the vehicle preset keeps emissive parts whole', () => {
  const { raw } = loadHints({ extends: 'vehicle', levels: [{ maxTriangles: 40000 }] });
  const s = resolveHints(raw);
  assert.equal(s.levels.length, 2, 'LOD2 survives a one-level override');
  assert.equal(s.levels[0].maxTriangles, 40000);
  assert.equal(s.simplify.keepEmissive, true);
  const m = matcher('/^Door/g');
  assert.deepEqual([m('Door_FL'), m('Door_FR'), m('Door_RL')], [true, true, true]);
});

test('quantized and meshopt-compressed inputs build valid levels, merges included; maxM is in metres', async () => {
  const kitIO = await io();
  const sub = await mkdtemp(join(dir, 'quant-'));
  const plain = await writeGlb(toyCar(), join(sub, 'plain.glb'));
  const q = toyCar();
  await q.transform(reorder({ encoder: MeshoptEncoder }), quantize());
  const quantized = join(sub, 'quant.glb');
  await kitIO.write(quantized, q);
  const m = toyCar();
  await m.transform(reorder({ encoder: MeshoptEncoder }), quantize());
  m.createExtension(EXTMeshoptCompression).setRequired(true).setEncoderOptions({ method: EXTMeshoptCompression.EncoderMethod.QUANTIZE });
  const compressed = join(sub, 'meshopt.glb');
  await kitIO.write(compressed, m);
  const hints = { merge: { groups: [{ name: 'Trims', match: 'Trim_*', material: 'Trim' }] } };
  const base = await runKit({ input: plain, hints, outDir: join(sub, 'p'), sheet: false });
  for (const input of [quantized, compressed]) {
    const report = await runKit({ input, hints, outDir: join(sub, 'o'), sheet: false });
    assert.equal(report.ok, true, `${input}: ${JSON.stringify(report.checks.failed)}`);
    assert.ok(report.levels[1].merged.length >= 1);
    const ratio = report.levels[1].error.maxM / Math.max(1e-9, base.levels[1].error.maxM);
    assert.ok(ratio > 0.25 && ratio < 4, `maxM in metres: ${report.levels[1].error.maxM} vs float source ${base.levels[1].error.maxM}`);
  }
});

test('a pivot scaled to zero does not crash a merge', async () => {
  const doc = toyCar();
  nodeNamed(doc, 'Door_FL').setScale([0, 0, 0]);
  const sub = await mkdtemp(join(dir, 'zero-'));
  const input = await writeGlb(doc, join(sub, 'zero.glb'));
  const report = await runKit({ input, hints: { lock: { nodes: ['Door_FL'] }, merge: { groups: [{ name: 'All', match: '*' }] }, checks: { boundsDriftPct: 100 } }, outDir: sub, sheet: false });
  assert.ok(report.warnings.some(w => /singular/.test(w.message)), JSON.stringify(report.warnings.map(w => w.message)));
});

test('a part simplified to nothing is removed, never written empty; the level stays valid', async () => {
  const { sub, input } = await car('collapse');
  const report = await runKit({ input, hints: { simplify: { flags: ['Prune'] }, levels: [{ ratio: 0.05, error: 0.4 }] }, outDir: sub, sheet: false, keepFailed: true });
  const l1 = report.levels[1];
  assert.ok(l1.collapsed?.length >= 1, JSON.stringify(l1));
  assert.equal(l1.valid, true);
  const doc = await new NodeIO().read(l1.file);
  for (const mesh of doc.getRoot().listMeshes()) for (const prim of mesh.listPrimitives()) assert.ok(prim.getAttribute('POSITION').getCount() > 0, mesh.getName());
});

test('a budget the attribute-aware pass cannot meet uses the sloppy fallback on the resistant part only', async () => {
  const { sub, input } = await car('sloppy', { grille: true });
  const free = await runKit({ input, hints: { levels: [{ ratio: 0.3 }] }, outDir: join(sub, 'a'), sheet: false });
  const budget = 1100; // below what the rest reaches at its ratio floor plus the grille as the attribute-aware pass leaves it
  // weldPositions false: the split vertices as they are, which the attribute-aware pass cannot reduce on the grille (the
  // default 'compact' weld can, see the weld test)
  const report = await runKit({ input, hints: { levels: [{ maxTriangles: budget }], simplify: { weldPositions: false } }, outDir: join(sub, 'b'), sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  assert.ok(report.levels[1].sloppy?.some(p => p.startsWith('Grille')), JSON.stringify(report.levels[1]));
  assert.ok(!report.levels[1].sloppy.some(p => p.startsWith('Body')), 'the smooth body keeps the attribute-aware result');
  const off = await runKit({ input, hints: { levels: [{ maxTriangles: budget, sloppy: false }], simplify: { weldPositions: false } }, outDir: join(sub, 'c'), sheet: false });
  assert.ok(!off.levels[1].sloppy, 'sloppy: false keeps it off');
});

test('helper geometry (__ materials, hidden) stays out of bounds and silhouettes', async () => {
  const { sub, input } = await car('marker', { marker: true });
  const report = await runKit({ input, hints: { rules: [{ match: 'Marker', dropFromLevel: 1 }] }, outDir: sub, sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  assert.ok(report.levels[1].boundsDriftPct < 1, `drift ${report.levels[1].boundsDriftPct}`);
  assert.ok(!report.warnings.some(w => /Marker/.test(w.message) && w.kind !== 'hints'), JSON.stringify(report.warnings));
});

test('budget suggestions paste straight into the hints and converge', async () => {
  const { sub, input } = await car('paste');
  const hints = { levels: [{ maxTriangles: 300 }] };
  const first = await runKit({ input, hints, outDir: sub, sheet: false });
  const budget = first.warnings.find(w => w.kind === 'budget');
  assert.ok(budget, JSON.stringify(first.warnings));
  for (const patch of [budget.suggest, budget.orSuggest].filter(Boolean)) {
    const { note, ...rest } = patch.rules ? { ...patch, rules: patch.rules.map(({ note: _n, ...r }) => r) } : patch;
    assert.deepEqual(validateHints({ ...hints, ...rest }), [], JSON.stringify(patch));
  }
  const accepted = await runKit({ input, hints: { levels: budget.orSuggest?.levels ?? budget.suggest.levels }, outDir: sub, sheet: false });
  assert.equal(accepted.ok, true, JSON.stringify(accepted.checks.failed));
});

test('check mode: a moved pivot suggests a tolerance, intentional drops are not "missing", -q is the same rotation', async () => {
  const { sub, input } = await car('advice');
  const doc = toyCar();
  nodeNamed(doc, 'Door_FL').setTranslation([-0.85, 0.703, 0.6]);
  const q = nodeNamed(doc, 'Car').getRotation();
  nodeNamed(doc, 'Car').setRotation(q.map(v => -v));
  nodeNamed(doc, 'Interior').dispose();
  const lod1 = await writeGlb(doc, join(sub, 'advice_lod1.glb'));
  const report = await runKit({ mode: 'check', input, levelFiles: [lod1], hints: { lock: { nodes: ['Door_FL', 'Car'] }, rules: [{ match: 'Interior', dropFromLevel: 1 }] }, sheet: false });
  const fail = report.checks.failed.find(f => f.id === 'lockedNodes');
  assert.ok(fail && !/Car/.test(fail.detail) && /Door_FL.*moved 3\.0 mm/.test(fail.detail), JSON.stringify(report.checks.failed));
  const lock = report.warnings.find(w => w.kind === 'lock');
  assert.ok(lock.suggest.checks.transformTolerance >= 0.003, JSON.stringify(lock));
  assert.ok(!report.warnings.some(w => w.kind === 'partMissing' && /Interior/.test(w.message)));
});

test('starter merge groups carry a target material and cut draw calls; the CLI rejects --levels abc', async () => {
  const doc = toyCar();
  doc.getRoot().listMaterials().find(m => m.getName() === 'Interior_Fabric').setBaseColorFactor([0.06, 0.05, 0.05, 1]); // near the trim black
  const sub = await mkdtemp(join(dir, 'starter2-'));
  const input = await writeGlb(doc, join(sub, 'starter2.glb'));
  const hints = await starterHints(input);
  assert.deepEqual(validateHints(hints), []);
  assert.match(hints.$schema, /raw\.githubusercontent\.com\/kblood\/GameSystems\/main\/tools\/lod\/hints\.schema\.json/);
  const groups = hints.merge?.groups ?? [];
  assert.ok(groups.length && groups.every(g => g.material && g.materials?.length >= 2), JSON.stringify(groups));
  const report = await runKit({ input, hints, outDir: sub, sheet: false });
  assert.ok(report.levels[1].merged.length >= 1, JSON.stringify(report.levels[1].merged));
  const bad = spawnSync(process.execPath, [CLI, 'build', input, '--levels', 'abc'], { encoding: 'utf8' });
  assert.equal(bad.status, 1);
  assert.match(bad.stderr, /--levels/);
});

test('swapMaterials creates the far-level material and in-place merges keep the node', async () => {
  const doc = toyCar();
  const body = nodeNamed(doc, 'Body').getMesh();
  const trim = doc.getRoot().listMaterials().find(m => m.getName() === 'Trim');
  body.addPrimitive(nodeNamed(doc, 'Trim_A').getMesh().listPrimitives()[0].clone().setMaterial(trim));
  body.addPrimitive(nodeNamed(doc, 'Trim_B').getMesh().listPrimitives()[0].clone().setMaterial(doc.getRoot().listMaterials().find(m => m.getName() === 'Chrome')));
  const sub = await mkdtemp(join(dir, 'swap-'));
  const input = await writeGlb(doc, join(sub, 'swap.glb'));
  const hints = { levels: [{}, { swapMaterials: { 'Interior_*': { name: 'Interior_Dark', baseColorFactor: [0.01, 0.01, 0.01, 1] } } }],
    merge: { groups: [{ name: 'BodyBits', match: 'Body', materials: ['Trim', 'Chrome'], material: '@largest' }] } };
  const report = await runKit({ input, hints, outDir: sub, sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  const l2 = await new NodeIO().read(report.levels[2].file);
  assert.equal(nodeNamed(l2, 'Interior').getMesh().listPrimitives()[0].getMaterial().getName(), 'Interior_Dark');
  const merged = report.levels[1].merged.find(m => m.into === 'Body');
  assert.ok(merged?.inPlace, JSON.stringify(report.levels[1].merged));
  const l1 = await new NodeIO().read(report.levels[1].file);
  assert.equal(nodeNamed(l1, 'Body').getMesh().listPrimitives().length, 2, 'Paint + one joined trim primitive');
  const saved = JSON.parse(await readFile(report.reportPath, 'utf8'));
  assert.ok(saved.settings.levels[1].swapMaterials, 'the report shows the resolved level settings');
});
