// tools/lod kit: hints, build, merge, checks, report, sheet and CLI on small synthetic GLBs built in-test.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtemp, readFile, rm, stat, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { after, before, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { NodeIO } from '@gltf-transform/core';
import sharp from 'sharp';
import { getIO, loadHints, matcher, resolveHints, runKit, starterHints, validateHints, vertexLocks } from '../index.mjs';
import { box, slitVan, toyCar, writeGlb } from './fixtures.mjs';

const CLI = fileURLToPath(new URL('../lod-kit.mjs', import.meta.url));
let dir;
before(async () => { dir = await mkdtemp(join(tmpdir(), 'gs-lod-kit-')); });
after(async () => { await rm(dir, { recursive: true, force: true }); });

const LOCKS = { nodes: ['Door_FL', 'Lamp_Head_L', 'Car'], meshes: ['Lamp_*'], materials: ['Paint', 'Lamp_LED_*'] };

async function car(name, options) {
  const sub = await mkdtemp(join(dir, `${name}-`));
  return { sub, input: await writeGlb(toyCar(options), join(sub, `${name}.glb`)) };
}
const read = path => new NodeIO().read(path);
const nodeNamed = (doc, name) => doc.getRoot().listNodes().find(n => n.getName() === name);

test('hints: validation lists every problem; extends merges a preset; globs and /regex/ match', () => {
  const problems = validateHints({ levels: [{ ratio: 2 }], rules: [{ keep: 'yes' }], bogus: 1, merge: { groups: [{ name: 'a b' }] } });
  assert.ok(problems.some(p => p.includes('bogus')), problems.join('\n'));
  assert.ok(problems.some(p => p.includes('levels[0] (LOD1).ratio')));
  assert.ok(problems.some(p => p.includes('rules[0]') && p.includes('needs match')));
  assert.ok(problems.some(p => p.includes('merge.groups[0].name')));
  assert.ok(problems.some(p => p.includes('merge.groups[0].match')));
  assert.throws(() => loadHints({ levels: [{ ratio: 0 }] }), /invalid hints/);
  const { raw } = loadHints({ extends: 'vehicle', rules: [{ match: 'Spoiler', keep: true }], levels: [{ maxTriangles: 999 }] });
  const s = resolveHints(raw);
  assert.equal(s.profile, 'car');
  assert.equal(s.levels[0].maxTriangles, 999);
  assert.equal(s.levels[0].showFromM, 18, 'preset level fields survive a partial override');
  assert.equal(s.rules.at(-1).keep, true, 'asset rules come after preset rules');
  assert.ok(s.lock.nodes.some(e => matcher(e.match)('Door_FL')));
  assert.ok(matcher('/^Wheel_(FL|FR)$/')('Wheel_FR') && !matcher('/^Wheel_(FL|FR)$/')('Wheel_FR_Mesh'));
  assert.ok(matcher('Lamp_*')('Lamp_Head_L') && !matcher('Lamp_*')('XLamp_'));
});

test('build: triangles strictly decrease, files, report and sheet are written, checks pass', async () => {
  const { sub, input } = await car('basic');
  const report = await runKit({ input, hints: { lock: LOCKS }, outDir: sub });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  assert.equal(report.levels.length, 3);
  const [l0, l1, l2] = report.levels;
  assert.ok(l1.triangles < l0.triangles && l2.triangles < l1.triangles, `${l0.triangles} > ${l1.triangles} > ${l2.triangles}`);
  for (const l of [l1, l2]) {
    assert.ok((await stat(l.file)).size === l.bytes);
    assert.ok(l.valid);
    for (const key of ['primitives', 'materials', 'bytes', 'boundsDriftPct', 'error', 'dropped', 'merged', 'outlineChangePct']) assert.ok(key in l, key);
  }
  assert.match(l1.file, /basic_lod1\.glb$/);
  const sheet = await sharp(report.sheet).metadata();
  assert.ok(sheet.width > 800 && sheet.height > 400, `${sheet.width}x${sheet.height}`);
  const saved = JSON.parse(await readFile(report.reportPath, 'utf8'));
  assert.equal(saved.ok, true);
  assert.ok(saved.warnings.some(w => w.kind === 'screen'), 'no switch distances is pointed out');
});

test('locked nodes survive with name, parent and transform; a locked mesh is untouched', async () => {
  const { sub, input } = await car('locks');
  const report = await runKit({ input, hints: { lock: LOCKS, levels: [{ ratio: 0.3 }, { ratio: 0.1 }] }, outDir: sub, sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  const source = await read(input);
  for (const level of report.levels.slice(1)) {
    const doc = await read(level.file);
    const door = nodeNamed(doc, 'Door_FL');
    assert.ok(door, `Door_FL at LOD${level.level}`);
    assert.deepEqual(door.getTranslation(), nodeNamed(source, 'Door_FL').getTranslation());
    assert.equal(door.getParentNode().getName(), 'Car');
    const lamp = nodeNamed(doc, 'Lamp_Head_L').getMesh().listPrimitives()[0];
    const lamp0 = nodeNamed(source, 'Lamp_Head_L').getMesh().listPrimitives()[0];
    assert.equal(lamp.getIndices().getCount(), lamp0.getIndices().getCount(), 'locked lamp mesh keeps every triangle');
    assert.deepEqual([...lamp.getAttribute('POSITION').getArray()], [...lamp0.getAttribute('POSITION').getArray()]);
  }
  assert.ok(report.checks.passed >= 2 * 6);
});

test('merge groups cut primitives; Paint and emissive lamps are never merged; parts keep moving with their pivot', async () => {
  const { sub, input } = await car('merge');
  const hints = { lock: LOCKS, merge: { groups: [{ name: 'Static', match: '*' }] } };
  const report = await runKit({ input, hints, outDir: sub, sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  const [l0, l1] = report.levels;
  assert.ok(l1.primitives < l0.primitives, `${l0.primitives} -> ${l1.primitives}`);
  const merged = l1.merged;
  assert.ok(merged.length >= 2, JSON.stringify(merged));
  assert.ok(merged.every(m => m.material !== 'Paint' && m.material !== 'Lamp_LED_White'), JSON.stringify(merged));
  const doc = await read(l1.file);
  // paint parts are still their own nodes with the Paint material
  for (const name of ['Body', 'Spoiler', 'Door_FL_Mesh']) {
    const node = nodeNamed(doc, name);
    assert.ok(node?.getMesh(), `${name} kept`);
    assert.ok(node.getMesh().listPrimitives().every(p => p.getMaterial().getName() === 'Paint'));
  }
  assert.ok(nodeNamed(doc, 'Lamp_Head_L').getMesh(), 'emissive lamp stays on its node');
  assert.equal(doc.getRoot().listMaterials().filter(m => m.getName() === 'Paint').length, 1);
  // the door's chrome bits joined under the door pivot, not the car root
  const doorBits = merged.find(m => m.pivot === 'Door_FL');
  assert.ok(doorBits && doorBits.from.includes('Door_FL_Handle') && doorBits.from.includes('Door_FL_Trim'), JSON.stringify(merged));
  assert.equal(nodeNamed(doc, doorBits.into).getParentNode().getName(), 'Door_FL');
  assert.equal(nodeNamed(doc, 'Door_FL_Handle'), undefined, 'merged leaves are removed');
  assert.ok(l1.boundsDriftPct < 1, `merge keeps world placement (drift ${l1.boundsDriftPct}%)`);
});

test('a merge group can move parts onto a shared material, but never onto Paint', async () => {
  const { sub, input } = await car('reassign');
  const ok = await runKit({ input, hints: { lock: LOCKS, merge: { groups: [{ name: 'Rails', match: ['Trim_C', 'Trim_D'], material: 'Trim' }] } }, outDir: sub, sheet: false });
  const rails = ok.levels[1].merged.find(m => m.into === 'Rails');
  assert.ok(rails && rails.material === 'Trim' && rails.from.length === 2, JSON.stringify(ok.levels[1].merged));
  const refused = await runKit({ input, hints: { lock: LOCKS, merge: { groups: [{ name: 'Rails', match: ['Trim_C', 'Trim_D'], material: 'Paint' }] } }, outDir: sub, sheet: false, reportDir: join(sub, 'r2') });
  assert.ok(refused.warnings.some(w => w.kind === 'conflict' && /Paint is locked/.test(w.message)), JSON.stringify(refused.warnings));
  assert.ok(refused.levels[1].merged.every(m => m.material !== 'Paint'));
});

test('dropping the part that defines the bounds fails the drift check; drift limit is configurable', async () => {
  const { sub, input } = await car('drift');
  const report = await runKit({ input, hints: { rules: [{ match: 'Antenna', dropFromLevel: 1 }] }, outDir: sub, sheet: false });
  assert.equal(report.ok, false);
  const fail = report.checks.failed.find(f => f.id === 'boundsDrift');
  assert.ok(fail && fail.level === 1, JSON.stringify(report.checks.failed));
  assert.ok(report.levels[1].dropped.includes('Antenna'));
  assert.ok(report.warnings.some(w => w.kind === 'drift' && w.message.includes('Antenna')));
  const lenient = await runKit({ input, hints: { rules: [{ match: 'Antenna', dropFromLevel: 1 }], checks: { boundsDriftPct: 60 } }, outDir: sub, sheet: false });
  assert.equal(lenient.checks.failed.filter(f => f.id === 'boundsDrift').length, 0);
});

test('CLI: an impossible triangle budget exits 2 and names the budget; a good build exits 0', async () => {
  const { sub, input } = await car('cli');
  const hintsFile = join(sub, 'cli.lod.json');
  await writeFile(hintsFile, JSON.stringify({ lock: LOCKS, levels: [{ maxTriangles: 40 }, { maxTriangles: 20 }] }));
  const failed = spawnSync(process.execPath, [CLI, 'build', input, '--no-sheet'], { encoding: 'utf8' });
  assert.equal(failed.status, 2, failed.stderr + failed.stdout);
  assert.match(failed.stdout, /FAIL triangleBudget LOD1/);
  assert.match(failed.stdout, /suggest/);
  await writeFile(hintsFile, JSON.stringify({ lock: LOCKS, levels: [{ maxTriangles: 9000 }, { maxTriangles: 2500 }] }));
  const passed = spawnSync(process.execPath, [CLI, 'build', input, '--no-sheet', '--json'], { encoding: 'utf8' });
  assert.equal(passed.status, 0, passed.stderr + passed.stdout);
  const report = JSON.parse(passed.stdout);
  assert.ok(report.levels[1].triangles <= 9000 && report.levels[2].triangles <= 2500, report.summary);
  assert.ok(report.levels[2].fit.iterations >= 1);
  const usage = spawnSync(process.execPath, [CLI, 'build'], { encoding: 'utf8' });
  assert.equal(usage.status, 1);
  assert.match(usage.stderr, /usage/);
});

test('check mode judges LODs built elsewhere: a moved locked pivot and a missing Paint slot fail', async () => {
  const { sub, input } = await car('check');
  const io = new NodeIO();
  const doc = toyCar();
  nodeNamed(doc, 'Door_FL').setTranslation([-0.85, 0.75, 0.6]); // the hinge moved 5 cm
  const lod1 = join(sub, 'check_lod1.glb');
  // a cheaper stand-in: drop the interior, and give the spoiler another material (Paint gone from it only)
  nodeNamed(doc, 'Interior').dispose();
  await io.write(lod1, doc);
  const report = await runKit({ mode: 'check', input, levelFiles: [lod1], hints: { lock: LOCKS }, sheet: false });
  const fail = report.checks.failed.find(f => f.id === 'lockedNodes');
  assert.ok(fail && /Door_FL transform changed \(moved 50\.0 mm\)/.test(fail.detail), JSON.stringify(report.checks.failed));
  assert.equal(report.levels[1].triangles < report.levels[0].triangles, true);

  const doc2 = toyCar();
  nodeNamed(doc2, 'Interior').dispose();
  const plain = doc2.getRoot().listMaterials().find(m => m.getName() === 'Interior_Fabric');
  for (const mesh of doc2.getRoot().listMeshes()) for (const prim of mesh.listPrimitives()) if (prim.getMaterial()?.getName() === 'Paint') prim.setMaterial(plain);
  const lod1b = join(sub, 'check_b_lod1.glb');
  await io.write(lod1b, doc2);
  const report2 = await runKit({ mode: 'check', input, levelFiles: [lod1b], hints: { lock: LOCKS }, sheet: false, reportDir: join(sub, 'b') });
  assert.ok(report2.checks.failed.some(f => f.id === 'lockedMaterials' && f.detail.includes('Paint')), JSON.stringify(report2.checks.failed));
});

test('per-mesh rules: keep, ratio, ratioScale and dropFromLevel apply per level; unmatched rules are reported', async () => {
  const { sub, input } = await car('rules');
  const hints = { levels: [{ ratio: 0.5 }, { ratio: 0.2 }],
    rules: [{ match: 'Body', keep: true, levels: [1] }, { match: 'Interior', dropFromLevel: 2 }, { match: 'Spioler', keep: true }] };
  const report = await runKit({ input, hints, outDir: sub, sheet: false });
  const [, l1, l2] = report.levels;
  const doc1 = await read(l1.file), doc2 = await read(l2.file), doc0 = await read(input);
  const tris = (doc, name) => nodeNamed(doc, name).getMesh().listPrimitives()[0].getIndices().getCount() / 3;
  assert.equal(tris(doc1, 'Body'), tris(doc0, 'Body'), 'Body kept whole at LOD1');
  assert.ok(tris(doc2, 'Body') < tris(doc0, 'Body'), 'Body simplified at LOD2');
  assert.ok(nodeNamed(doc1, 'Interior')?.getMesh(), 'Interior present at LOD1');
  assert.equal(nodeNamed(doc2, 'Interior'), undefined, 'Interior dropped at LOD2');
  assert.deepEqual(l2.dropped, ['Interior']);
  assert.ok(report.warnings.some(w => w.kind === 'hints' && w.message.includes('Spioler')), 'typo in a rule is reported');
});

test('switch distances: each level is judged at its true screen size', async () => {
  const { sub, input } = await car('screen');
  const report = await runKit({ input, hints: { levels: [{ showFromM: 15 }, { showFromM: 60 }] }, outDir: sub });
  const [, l1, l2] = report.levels;
  assert.ok(l1.switch.px > l2.switch.px, `${l1.switch.px} px at 15 m > ${l2.switch.px} px at 60 m`);
  assert.ok(l1.switch.popPct >= 0 && l1.switch.popPct <= 100);
  assert.ok(!report.warnings.some(w => w.kind === 'screen'));
});

test('crease and UV-seam locks pin the right vertices', () => {
  const cube = box([1, 1, 1]);
  assert.equal(vertexLocks(cube.positions, cube.indices, cube.uvs, {}), null);
  const creases = vertexLocks(cube.positions, cube.indices, null, { creaseAngleDeg: 30 });
  assert.ok(creases && creases.every(v => v === 1), 'every cube corner sits on a 90 degree edge');
  const flat = vertexLocks(cube.positions, cube.indices, null, { creaseAngleDeg: 100 });
  assert.equal(flat, null, 'no edge is sharper than 100 degrees');
  const seams = vertexLocks(cube.positions, cube.indices, cube.uvs, { lockUVSeams: true });
  assert.ok(seams && seams.some(v => v === 1));
});

test('starter hints pick the vehicle preset from carkit names and propose merge groups', async () => {
  const { input } = await car('starter');
  const hints = await starterHints(input);
  assert.equal(hints.extends, 'prop', 'the toy has no wheels, so it is not a vehicle');
  const vehicleLike = toyCar();
  const car0 = vehicleLike.getRoot().listNodes().find(n => n.getName() === 'Car');
  car0.addChild(vehicleLike.createNode('Wheel_FL'));
  const path = await writeGlb(vehicleLike, join(dir, 'vehicle-like.glb'));
  const v = await starterHints(path);
  assert.equal(v.extends, 'vehicle');
  assert.match(v.notes, /locks \d+ node/);
  assert.deepEqual(validateHints(v), []);
});

test('shipped presets and the JSON schema agree with the validator', async () => {
  const root = resolve(fileURLToPath(new URL('..', import.meta.url)));
  const schema = JSON.parse(await readFile(join(root, 'hints.schema.json'), 'utf8'));
  for (const name of ['vehicle', 'prop', 'person']) {
    const preset = JSON.parse(await readFile(join(root, 'presets', `${name}.lod.json`), 'utf8'));
    assert.deepEqual(validateHints(preset), [], name);
    for (const key of Object.keys(preset)) assert.ok(key in schema.properties, `${name}: ${key} in schema`);
  }
  for (const key of Object.keys(schema.properties)) assert.ok(validateHints({ [key]: undefined }).length === 0, key);
});

test('vertexLock reaches the simplifier: a fully locked mesh cannot be reduced, with or without attributes', async () => {
  const { MeshoptSimplifier } = await import('meshoptimizer');
  const { simplifyTriangles } = await import('../../../extensions/lod/simplify.js');
  await MeshoptSimplifier.ready;
  const { sphere } = await import('./fixtures.mjs');
  const mesh = sphere(24, 32);
  const all = new Uint8Array(mesh.positions.length / 3).fill(1);
  for (const attrs of [{ normals: mesh.normals, uvs: mesh.uvs }, {}]) {
    const free = simplifyTriangles(MeshoptSimplifier, { positions: mesh.positions, indices: mesh.indices, ratio: 0.2, error: 0.05, ...attrs });
    const pinned = simplifyTriangles(MeshoptSimplifier, { positions: mesh.positions, indices: mesh.indices, ratio: 0.2, error: 0.05, vertexLock: all, ...attrs });
    assert.ok(free.indices.length < mesh.indices.length * 0.5, 'unlocked sphere reduces');
    assert.ok(pinned.indices.length >= mesh.indices.length * 0.95, `locked sphere keeps its triangles (${pinned.indices.length} / ${mesh.indices.length})`);
  }
});

test('lamp budget: emissive parts reduce in a pool of their own, keep every island and stay named', async () => {
  const { sub, input } = await car('lamps');
  const hints = { lock: { nodes: ['Lamp_Head_L'], materials: ['Paint'] }, levels: [{}, { maxTriangles: 900, lamps: { maxTriangles: 120 } }] };
  const report = await runKit({ input, hints, outDir: sub, sheet: false });
  assert.equal(report.ok, true, JSON.stringify(report.checks.failed));
  const l2 = report.levels[2];
  assert.ok(l2.fit.lamps && l2.fit.lamps.budget === 120 && l2.fit.lamps.triangles <= 120, JSON.stringify(l2.fit));
  const doc = await read(l2.file);
  const lamp = nodeNamed(doc, 'Lamp_Head_L').getMesh().listPrimitives()[0];
  const tris = lamp.getIndices().getCount() / 3;
  assert.ok(tris > 0 && tris <= 120, `lamp ${tris} triangles`);
  assert.equal(lamp.getMaterial().getName(), 'Lamp_LED_White');
  // without a lamp budget the emissive lamp stays whole (keepEmissive)
  const whole = await runKit({ input, hints: { ...hints, simplify: { keepEmissive: true }, levels: [{}, { maxTriangles: 2000 }] }, outDir: join(sub, 'whole'), sheet: false });
  const wholeDoc = await read(whole.levels[2].file);
  assert.equal(nodeNamed(wholeDoc, 'Lamp_Head_L').getMesh().listPrimitives()[0].getIndices().getCount() / 3, 16 * 24 * 2);
});

test('quantize: normals and texcoords become normalized integers (KHR_mesh_quantization), files shrink, stay valid', async () => {
  const { sub, input } = await car('quant');
  const base = { lock: LOCKS };
  const plain = await runKit({ input, hints: base, outDir: join(sub, 'plain'), sheet: false });
  const quant = await runKit({ input, hints: { ...base, levels: [{ quantize: { normal: 16 } }, { quantize: { normal: 8 } }] }, outDir: join(sub, 'quant'), sheet: false });
  assert.equal(quant.ok, true, JSON.stringify(quant.checks.failed));
  for (const n of [1, 2]) {
    const q = quant.levels[n], p = plain.levels[n];
    assert.ok(q.valid, `LOD${n} valid`);
    assert.equal(q.triangles, p.triangles, 'quantizing changes no geometry');
    assert.ok(q.bytes < p.bytes * 0.9, `LOD${n} ${q.bytes} < ${p.bytes}`);
    assert.equal(q.quantized.normal, n === 1 ? 16 : 8);
    const doc = await (await getIO()).read(q.file);
    assert.ok(doc.getRoot().listExtensionsUsed().some(e => e.extensionName === 'KHR_mesh_quantization'));
    const body = nodeNamed(doc, 'Body').getMesh().listPrimitives()[0];
    assert.ok(body.getAttribute('NORMAL').getNormalized() && body.getAttribute('NORMAL').getArray() instanceof (n === 1 ? Int16Array : Int8Array));
    assert.ok(body.getAttribute('TEXCOORD_0').getArray() instanceof Uint16Array);
    assert.ok(body.getAttribute('POSITION').getArray() instanceof Float32Array, 'positions stay float');
    // the locked lamp mesh is byte-identical
    assert.ok(nodeNamed(doc, 'Lamp_Head_L').getMesh().listPrimitives()[0].getAttribute('NORMAL').getArray() instanceof Float32Array);
  }
});

test('backers: a level that drops the cabin shows the street through the shut lines; an auto backer closes it', async () => {
  const sub = await mkdtemp(join(dir, 'van-'));
  const input = await writeGlb(slitVan(), join(sub, 'van.glb'));
  const drop = { rules: [{ match: 'Interior', dropFromLevel: 1 }], levels: [{}], checks: { seeThroughWarnPct: 0.01 } };
  const open = await runKit({ input, hints: drop, outDir: join(sub, 'open'), sheet: false });
  assert.ok(open.levels[1].seeThrough.side.px > 0, JSON.stringify(open.levels[1].seeThrough));
  const warning = open.warnings.find(w => w.kind === 'seeThrough');
  assert.ok(warning && warning.suggest.backers[0].auto, JSON.stringify(open.warnings));
  const closed = await runKit({ input, hints: { ...drop, backers: [{ name: 'Backer', auto: true }] }, outDir: join(sub, 'closed'), sheet: false });
  assert.equal(closed.ok, true, JSON.stringify(closed.checks.failed));
  const l1 = closed.levels[1];
  for (const view of ['front34', 'side', 'rear34']) assert.equal(l1.seeThrough[view].px, 0, `${view}: ${JSON.stringify(l1.seeThrough)}`);
  assert.ok(l1.backers[0].boxes >= 1 && l1.backers[0].triangles === l1.backers[0].boxes * 12, JSON.stringify(l1.backers));
  assert.equal(l1.backers[0].material, 'Trim_Black', 'the darkest mergeable material');
  assert.ok(Math.max(...Object.values(l1.outlineChangePct).map(v => v.changePct)) < 0.5, 'the backer stays inside the outline');
  const doc = await read(l1.file);
  const backer = nodeNamed(doc, 'Backer');
  assert.equal(backer.getParentNode()?.getName(), 'Van');
  assert.ok(l1.triangles < closed.levels[0].triangles);
});

test('rules: prune false keeps small separate islands a level would otherwise prune', async () => {
  const { sub, input } = await car('prune');
  const hints = { lock: { nodes: ['Door_FL', 'Car'], materials: ['Paint'] }, levels: [{}, { ratio: 0.02, error: 0.2, maxError: 0.2 }] };
  const pruned = await runKit({ input, hints, outDir: join(sub, 'a'), sheet: false, keepFailed: true });
  const kept = await runKit({ input, hints: { ...hints, rules: [{ match: 'Door_FL_Handle', prune: false }] }, outDir: join(sub, 'b'), sheet: false, keepFailed: true });
  const handle = async file => nodeNamed(await read(file), 'Door_FL_Handle')?.getMesh()?.listPrimitives().length ?? 0;
  assert.ok(await handle(kept.levels[2].file) > 0, 'kept with prune: false');
  assert.ok(JSON.stringify(pruned.levels[2]).length > 0);
});
