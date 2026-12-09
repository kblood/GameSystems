import test from 'node:test';
import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import * as THREE from 'three';
import {
  FINISHES, FINISH_NAMES, FINISH_PROGRAMS, MATERIAL_TIERS, TIER_NAMES, createFrameBudget, materialTier, programsFor, resolveFinish,
  resolvePaint, validatePaint, analyseUV1, generateBoxUV1, createSurfaceIndex, createField, paintStroke, isWearMaterial,
  startStroke, relayoutGeometry, installGlass, crackGlass, clearGlass, glassKind, GLASS_KINDS, createVehicleMaterials, paintLivery, createGlassBursts,
  createGlassSkin,
  syncFollowers, markCarMaterial, isBodyPaint, isBodyPaintName, takesLivery,
  createLiveryTexture, compileLivery, installPaint, paintUniformsOf, isPaintPatched, createPaintShared, applyFinish, applyTint,
} from '../../extensions/vehicle-materials/index.js';
import { patchPaintShader } from '../../extensions/vehicle-materials/paint-material.js';
import { createGrimeBaker } from '../../extensions/vehicle-materials/ao-bake.js';
import { patchGlassShader, glassUniformsOf } from '../../extensions/vehicle-materials/glass.js';
import { modelPositions } from '../../extensions/vehicle-materials/uv1.js';
import { PHASE_UNIT_M, fieldPeriod, phaseAxis, strokeFrame } from '../../extensions/vehicle-materials/wear-paint.js';
import { readGLB } from '../../extensions/vehicle-materials/tools/glb-parts.mjs';
import { makeStroke, STROKE_KINDS } from '../../extensions/vehicle-damage/scratch-model.js';
import { createDamageVisual } from '../../extensions/vehicle-damage/visuals.js';

const glb = name => fileURLToPath(new URL(`../../export/vehicles/${name}`, import.meta.url));
const markedTexels = field => { let n = 0; for (let i = 0; i < field.data.length; i += 4) if (field.data[i] || field.data[i + 1]) n++; return n; };

// ---- finishes and tiers ----------------------------------------------------------------------------------------------------------
test('every finish resolves to one of three programs, and a build record validates', () => {
  for (const name of FINISH_NAMES) assert.ok(FINISH_PROGRAMS.includes(FINISHES[name].program), name);
  assert.deepEqual(programsFor(FINISH_NAMES).sort(), [...FINISH_PROGRAMS].sort());
  const metallic = resolveFinish({ finish: 'metallic', color: '#336699' });
  assert.deepEqual(metallic.errors, []);
  assert.equal(metallic.program, 'coat');
  assert.ok(Math.abs(metallic.color[2] - 0.6) < 1e-9);
  const fallback = resolveFinish({ finish: 'velvet', color: 'blue' });
  assert.equal(fallback.name, 'solid');
  assert.equal(fallback.errors.length, 2);
  assert.ok(validatePaint({ primary: { color: '#ffffff', finish: 'pearl' }, secondary: { color: '#000', finish: 'matte', mask: 'roof' } }).ok);
  assert.equal(resolvePaint({ primary: { color: '#fff' }, secondary: { color: '#000', mask: 'lower' } }).mask, 2);
  assert.equal(validatePaint({ secondary: { color: '#000', mask: 'sideways' } }).ok, false);  // The flop: a metallic darkens edge-on, a pearl turns cool (lilac) by its pearl amount, solid paint has none.
  assert.ok(metallic.flop[3] > 0 && metallic.flop[2] < 1, 'metallic flop');
  assert.deepEqual(resolveFinish({ finish: 'solid' }).flop, [1, 1, 1, 0]);
  const pearl = resolveFinish({ finish: 'pearl' }), flatPearl = resolveFinish({ finish: 'pearl', pearl: 0 });
  assert.ok(pearl.flop[3] > 0 && pearl.flop[2] > pearl.flop[0] && pearl.flop[2] > pearl.flop[1], 'a pearl flops cool');
  assert.equal(flatPearl.flop[3], 0, 'pearl 0 turns the flop off');
});

test('tiers only scale budgets and sizes, and the frame budget always lets one job through', () => {
  assert.deepEqual(TIER_NAMES, ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']);
  for (const key of ['wear', 'strokes', 'uploadMs', 'shards']) {
    const values = TIER_NAMES.map(name => MATERIAL_TIERS[name][key]);
    assert.deepEqual([...values].sort((a, b) => b - a), values, `${key} falls with the tier`);
  }
  assert.equal(materialTier('nonsense'), MATERIAL_TIERS.MEDIUM);
  let clock = 0;
  const budget = createFrameBudget({ now: () => clock, ms: 1 });
  budget.begin(1);
  assert.equal(budget.allows(5), true, 'the first job of a frame always runs');
  budget.run(() => { clock += 5; });
  assert.equal(budget.allows(0.1), false);
  budget.begin(2);
  assert.equal(budget.allows(0.5), true);
});

// ---- UV1 on the shipped cars ---------------------------------------------------------------------------------------------------
const SKIP = /wheel|tire|tyre|rim|hub|brake|caliper|steer|interior|seat|dash|pedal|gauge|cabin_in|glass|window|lamp|light|led|lens|cargo|carpet|leather|headliner|display/i;
const bodyParts = file => readGLB(glb(file)).parts.filter(part => !SKIP.test(part.path.join('/')) && isWearMaterial({ name: part.material }));

for (const car of ['aster_sedan.glb', 'halden_suv.glb', 'mote_hatch.glb', 'tolvan_box.glb', 'vireo_coupe.glb']) {
  test(`${car}: the generated UV1 atlas meets the A8 contract (no overlap, even density)`, () => {
    const parts = bodyParts(car);
    assert.ok(parts.length > 0);
    const generated = generateBoxUV1(parts);
    const laid = parts.map((part, i) => {
      const { remap, uv1, index } = generated.parts[i];
      const positions = new Float32Array(remap.length * 3);
      remap.forEach((old, k) => positions.set(part.positions.subarray(old * 3, old * 3 + 3), k * 3));
      return { positions, index, matrix: part.matrix, uv1 };
    });
    const report = analyseUV1(laid);
    assert.ok(report.ok, report.errors.join('; '));
    assert.ok(report.metresPerUV > 1 && report.metresPerUV < 30, `metres per UV ${report.metresPerUV}`);
  });
}

test('an authored UV1 that leaves most of the atlas empty fails the contract (the Mote: 16 % covered)', () => {
  const report = analyseUV1(bodyParts('mote_hatch.glb'), { minCoverage: 0.3 });
  assert.equal(report.overlap < 0.02 && report.densityCV < 0.35, true, 'it is clean otherwise');
  assert.equal(report.ok, false);
  assert.match(report.errors.join(), /covers 16 %/);
});

test('generateBoxUV1: a part with density 1/3 packs at a third of the scale, the rest gains texels', () => {
  const box = (x, density) => {
    const geometry = new THREE.BoxGeometry(1, 1, 1, 2, 2, 2);
    geometry.translate(x, 0, 0);
    return { positions: geometry.attributes.position.array, index: geometry.index.array, matrix: null, density };
  };
  const scaleOf = (generated, part) => {
    const { uv1, index, remap } = generated.parts[part];
    const p = [box(0, 1), box(3, 1)][part].positions;
    const a = remap[index[0]] * 3, b = remap[index[1]] * 3, ia = index[0] * 2, ib = index[1] * 2;
    return Math.hypot(uv1[ib] - uv1[ia], uv1[ib + 1] - uv1[ia + 1]) / Math.hypot(p[b] - p[a], p[b + 1] - p[a + 1], p[b + 2] - p[a + 2]);
  };
  const even = generateBoxUV1([box(0, 1), box(3, 1)]);
  const sparse = generateBoxUV1([box(0, 1), box(3, 1 / 3)]);
  assert.ok(sparse.metresPerUV < even.metresPerUV * 0.85, `${sparse.metresPerUV} vs ${even.metresPerUV}`);
  assert.ok(Math.abs(scaleOf(sparse, 1) / scaleOf(sparse, 0) - 1 / 3) < 0.01);
  assert.ok(Math.abs(scaleOf(sparse, 0) * sparse.metresPerUV - 1) < 0.01, 'metresPerUV is the full-density scale');
});

// ---- the painter ---------------------------------------------------------------------------------------------------------------
function slab() {
  // A 1.8 x 1.2 x 4 m body (x right, y up, z forward), its own UV1 atlas.
  const geometry = new THREE.BoxGeometry(1.8, 1.2, 4, 8, 4, 16);
  geometry.translate(0, 0.6, 0);
  const part = { positions: geometry.attributes.position.array, index: geometry.index.array, matrix: null };
  const generated = generateBoxUV1([part]);
  relayoutGeometry(THREE, geometry, generated.parts[0]);
  const laid = { positions: geometry.attributes.position.array, index: geometry.index.array, matrix: null, uv1: generated.parts[0].uv1 };
  return { geometry, generated, index: createSurfaceIndex([{ positions: modelPositions(laid), index: laid.index, uv1: laid.uv1, normals: geometry.attributes.normal.array }]) };
}

// The wear field's BA is the stroke's across coordinate as a phase: over every triangle of the flank (several charts' worth of
// texels) the decoded phase is 2 pi (p . t) / period, so its lines run straight, and two strokes with one slide share them.
test('a scrape writes its across coordinate as a phase: one straight set of lines over every triangle', () => {
  const { index, generated } = slab();
  const size = 256;
  const field = createField(size);
  field.period = fieldPeriod(generated.metresPerUV, size);
  assert.ok(Math.abs(field.period / PHASE_UNIT_M - Math.round(field.period / PHASE_UNIT_M)) < 1e-9, 'a whole number of line cells');
  const scrape = makeStroke(STROKE_KINDS.scrape, [0.9, 0.6, -1.2], [0.9, 0.62, 1.1], [1, 0, 0], 0.05, 0.7, 77);
  paintStroke(field, index, scrape);
  const t = phaseAxis(strokeFrame(scrape).t);
  const { P, U, N, count } = index;
  let sx = 0, sy = 0, n = 0, confident = 0;
  for (let k = 0; k < count; k++) {
    if (N[k * 3] < 0.99) continue;
    const X = [0, 1, 2].map(c => U[k * 6 + c * 2] * size - 0.5), Y = [0, 1, 2].map(c => U[k * 6 + c * 2 + 1] * size - 0.5);
    const det = (X[1] - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (Y[1] - Y[0]);
    for (let y = Math.ceil(Math.min(...Y)); y <= Math.floor(Math.max(...Y)); y++) for (let x = Math.ceil(Math.min(...X)); x <= Math.floor(Math.max(...X)); x++) {
      const l1 = ((x - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (y - Y[0])) / det, l2 = ((X[1] - X[0]) * (y - Y[0]) - (x - X[0]) * (Y[1] - Y[0])) / det;
      if (l1 < 0 || l2 < 0 || l1 + l2 > 1) continue;
      const at = (y * size + x) * 4;
      if (field.data[at] < 20) continue;
      const c = field.data[at + 2] / 127.5 - 1, s = field.data[at + 3] / 127.5 - 1;
      if (Math.hypot(c, s) > 0.9) confident++;
      const p = [0, 1, 2].map(i => P[k * 9 + i] * (1 - l1 - l2) + P[k * 9 + 3 + i] * l1 + P[k * 9 + 6 + i] * l2);
      const residual = Math.atan2(s, c) - 2 * Math.PI * (p[0] * t[0] + p[1] * t[1] + p[2] * t[2]) / field.period;
      sx += Math.cos(residual); sy += Math.sin(residual); n++;
    }
  }
  assert.ok(n > 100, `marked texels on the flank ${n}`);
  assert.ok(confident / n > 0.95, `a flat flank is all confident (${confident}/${n}, period ${field.period})`);
  assert.ok(Math.hypot(sx, sy) / n > 0.995, `the phase follows p . t (resultant ${(Math.hypot(sx, sy) / n).toFixed(4)})`);
  assert.ok(Math.abs(Math.atan2(sy, sx)) < 0.05, `no per-stroke offset (${Math.atan2(sy, sx).toFixed(3)})`);
});

// Lines show which way t runs, not its sign: a scrape one way and a gash the other way along a flank, each under its own slightly
// tilted normal, measure the phase along one axis, so where their marks meet the lines join instead of bending into each other.
test('two level hits on a flank, slid opposite ways, share one phase axis', () => {
  const forward = strokeFrame(makeStroke(STROKE_KINDS.scrape, [0.9, 0.6, -1.2], [0.9, 0.62, 1.1], [0.99, 0.12, 0.02], 0.05, 0.7, 1));
  const back = strokeFrame(makeStroke(STROKE_KINDS.gash, [0.9, 0.5, 1.0], [0.9, 0.5, -0.4], [0.98, -0.05, 0.15], 0.04, 0.6, 2));
  assert.ok(forward.t[1] * back.t[1] < 0, 'the frames run opposite ways');
  assert.deepEqual(phaseAxis(forward.t), [0, 1, 0]);
  assert.deepEqual(phaseAxis(back.t), [0, 1, 0]);
  // A slanted slide keeps its own direction, with one sign for t and -t.
  const slant = [0.3, 0.8, 0.52], axis = phaseAxis(slant), flipped = phaseAxis(slant.map(v => -v));
  assert.deepEqual(axis, slant);
  assert.deepEqual(flipped, axis);
});

test('relayoutGeometry keeps every attribute aligned with the new vertex order and adds uv1', () => {
  const { geometry } = slab();
  assert.ok(geometry.attributes.uv1);
  assert.equal(geometry.attributes.uv1.count, geometry.attributes.position.count);
  assert.equal(geometry.attributes.normal.count, geometry.attributes.position.count);
  for (let i = 0; i < geometry.attributes.position.count; i++) {
    const nx = geometry.attributes.normal.getX(i), x = geometry.attributes.position.getX(i);
    if (Math.abs(nx) > 0.99) assert.ok(Math.abs(Math.abs(x) - 0.9) < 1e-6, 'a +-x normal sits on the +-x face');
  }
});

test('a scrape marks the flank it runs along and nothing a metre away', () => {
  const { index } = slab();
  const field = createField(256);
  const scrape = makeStroke(STROKE_KINDS.scrape, [0.9, 0.6, -1.2], [0.9, 0.62, 1.1], [1, 0, 0], 0.05, 0.7, 77);
  const written = paintStroke(field, index, scrape);
  assert.ok(written > 50, `texels written ${written}`);
  assert.ok(markedTexels(field) > 50);
  const empty = createField(256);
  paintStroke(empty, index, makeStroke(STROKE_KINDS.scrape, [1.9, 0.6, -1.2], [1.9, 0.6, 1.1], [1, 0, 0], 0.05, 0.7, 78));
  assert.equal(markedTexels(empty), 0);
});

test('clearing a painted field puts every texel back to neutral, on an aligned buffer and an offset view', async () => {
  const { clearField } = await import('../../extensions/vehicle-materials/wear-paint.js');
  const { index } = slab();
  const field = createField(256);
  paintStroke(field, index, makeStroke(STROKE_KINDS.gash, [0.9, 0.6, 0.4], [0.9, 0.6, 0.4], [1, 0, 0], 0.3, 0.9, 41));
  assert.ok(markedTexels(field) > 0);
  clearField(field);
  assert.equal(markedTexels(field), 0);
  assert.ok(field.data.every((value, i) => value === (i % 4 < 2 ? 0 : 128)));
  const shifted = { size: 4, data: new Uint8Array(4 * 4 * 4 + 1).subarray(1).fill(9) };
  clearField(shifted);
  assert.ok(shifted.data.every((value, i) => value === (i % 4 < 2 ? 0 : 128)));
});

test('a stroke painted a few triangles per frame ends with the same field as one painted in one go', () => {
  const { index } = slab();
  const gash = makeStroke(STROKE_KINDS.gash, [0.9, 0.6, 0.4], [0.9, 0.6, 0.4], [1, 0, 0], 0.3, 0.9, 41);
  const whole = createField(256), sliced = createField(256);
  const written = paintStroke(whole, index, gash);
  const job = startStroke(sliced, index, gash);
  let steps = 0, calls = 0;
  while (!job.step(() => ++calls % 3 !== 0)) steps++;
  assert.ok(steps > 2, `stopped ${steps} times`);
  assert.equal(job.written, written);
  assert.deepEqual(sliced.data, whole.data);
  // A cancelled stroke frees its buffers and paints nothing more.
  const dropped = startStroke(createField(256), index, gash);
  dropped.step(() => false);
  dropped.cancel();
  assert.equal(dropped.done, true);
  assert.equal(dropped.step(), true);
});

test('inside a running job the budget counts the time the job has taken so far', () => {
  let clock = 0;
  const budget = createFrameBudget({ now: () => clock, ms: 1 });
  budget.begin(1);
  let slices = 0;
  budget.run(() => { while (budget.allows(0.1)) { clock += 0.25; slices++; } });
  assert.equal(slices, 4, 'it stops once its own time fills the frame');
  assert.equal(budget.allows(0.5), false, 'the frame is full for the next job');
});

test('a double-sided panel wound inwards still takes a mark from outside; a one-sided one does not', () => {
  // A box van's side skin: one quad at x = 0.9, wound (and its normals pointing) into the box, as the Tolvan's ships.
  const positions = new Float32Array([0.9, 0, -2, 0.9, 2, -2, 0.9, 2, 2, 0.9, 0, 2]);
  const index = new Uint16Array([0, 2, 1, 0, 3, 2]);
  const normals = new Float32Array([-1, 0, 0, -1, 0, 0, -1, 0, 0, -1, 0, 0]);
  const uv1 = new Float32Array([0.05, 0.05, 0.05, 0.45, 0.95, 0.45, 0.95, 0.05]);
  const scrape = () => makeStroke(STROKE_KINDS.scrape, [0.9, 1, -1.2], [0.9, 1.02, 1.1], [1, 0, 0], 0.05, 0.7, 91);
  const one = createField(128), two = createField(128);
  paintStroke(one, createSurfaceIndex([{ positions, index, uv1, normals }]), scrape());
  paintStroke(two, createSurfaceIndex([{ positions, index, uv1, normals, twoSided: true }]), scrape());
  assert.equal(markedTexels(one), 0, 'one-sided: the contact is on its back');
  assert.ok(markedTexels(two) > 20, `two-sided: marked ${markedTexels(two)}`);
});

test('only the body paint takes a car finish and colour; a box skin, a steel bumper and a caliper keep theirs', () => {
  assert.equal(isBodyPaintName({ name: 'Paint' }), true);
  assert.equal(isBodyPaintName({ name: 'Paint_DeepPetrol_MetallicClearcoat' }), true);
  for (const name of ['Box_Skin', 'Bumper_Steel', 'Paint_Caliper', 'Plastic_Textured', 'Trim_GlossBlack']) assert.equal(isBodyPaintName({ name }), false, name);
  const scene = new THREE.Scene();
  const materials = createVehicleMaterials({ THREE, scene, quality: 'HIGH', bake: false });
  const source = new THREE.Group();
  const make = (name, material) => { const mesh = new THREE.Mesh(new THREE.BoxGeometry(1.8, 1, 2, 2, 2, 2), material); mesh.name = name; source.add(mesh); return mesh; };
  make('Body', new THREE.MeshPhysicalMaterial({ name: 'Paint', color: '#335577' }));
  make('Box', new THREE.MeshPhysicalMaterial({ name: 'Box_Skin', color: '#d8d8d4' })).position.z = -2.2;
  make('Bumper', new THREE.MeshPhysicalMaterial({ name: 'Bumper_Steel', color: '#444444', metalness: 0.8 })).position.z = 1.6;
  source.updateMatrixWorld(true);
  materials.prepare(source, { file: 'van.glb' });
  const of = name => source.getObjectByName(name).material;
  assert.equal(isBodyPaint(of('Body')), true);
  assert.equal(isBodyPaint(of('Box')), false);
  assert.ok(isPaintPatched(of('Box')), 'the box skin still takes wear');
  assert.equal(of('Bumper').clearcoat, 0, 'no finish on the bumper');
  const car = source.clone(true);
  car.traverse(node => { if (node.isMesh) node.material = node.material.clone(); });
  materials.setCarPaint(car, { color: '#b3241f', finish: 'metallic' });
  const carOf = name => car.getObjectByName(name).material;
  assert.equal(carOf('Body').color.getHexString(), new THREE.Color('#b3241f').getHexString());
  assert.equal(carOf('Box').color.getHexString(), new THREE.Color('#d8d8d4').getHexString(), 'the box keeps its white');
  assert.equal(carOf('Bumper').color.getHexString(), new THREE.Color('#444444').getHexString());
  materials.dispose();
});

// ---- shader patches against three's own physical shader ------------------------------------------------------------------------
test('the paint and glass patches find every hook in three r170 and chain with a key', () => {
  const shader = () => ({ uniforms: {}, vertexShader: THREE.ShaderLib.physical.vertexShader, fragmentShader: THREE.ShaderLib.physical.fragmentShader });
  const paint = shader();
  patchPaintShader(paint, { uOcModel: { value: new THREE.Vector4() } });
  assert.match(paint.fragmentShader, /RE_Direct_Oc/);
  assert.match(paint.vertexShader, /vOcUv1 = uv1/);
  const glass = shader();
  patchGlassShader(glass, {});
  assert.match(glass.fragmentShader, /ocGlass\(\)/);
  // The crazing (a tempered pane's plates and cubes, a struck cover's whitening) is one loop body: one call site of the dice.
  assert.equal(glass.fragmentShader.split(/\bocGDice\(/).length - 1 - 1, 1);
  // The compile budget on D3D11: FXC inlines every call, so each costly function has one call site and its repeats are loop bodies
  // (ocLoops). Written out per call, the patch took 3-5 s per paint program to compile (stock physical paint: 0.1 s) and held
  // OpenCity's cold-start warm-up past a minute. A new call site of these is a compile-time regression; loop it instead.
  const calls = name => paint.fragmentShader.split(new RegExp(`\\b${name}\\(`)).length - 1 - 1;   // minus the definition
  assert.deepEqual({ ocLines: calls('ocLines'), ocStreaks: calls('ocStreaks'), ocLineFamilies: calls('ocLineFamilies'),
    ocNoise: calls('ocNoise'), ocNoise3: calls('ocNoise3'), ocNoiseGrad: calls('ocNoiseGrad'), ocCubic: calls('ocCubic') },
  // ocNoise: the wear field, the line gaps, the gouge chips and the grime's two loops; ocNoise3: the crash marks' octaves.
  { ocLines: 1, ocStreaks: 1, ocLineFamilies: 1, ocNoise: 5, ocNoise3: 1, ocNoiseGrad: 1, ocCubic: 2 });
  assert.equal(paint.fragmentShader.match(/ocLoops\(/g).length - 1, 6,'the loops run through ocLoops (trip counts FXC cannot unroll)');
  const material = new THREE.MeshPhysicalMaterial({ name: 'Paint' });
  const shared = createPaintShared(THREE);
  installPaint(material, { THREE, shared });
  installGlass(material, { THREE });
  assert.equal(material.customProgramCacheKey(), '|oc-vm-paint-1|oc-vm-glass-1');
  const copy = material.clone();
  assert.ok(isPaintPatched(copy));
  assert.notEqual(paintUniformsOf(copy).uOcField, paintUniformsOf(material).uOcField, 'car-level uniforms are copied');
  assert.equal(paintUniformsOf(copy).uOcGrime, paintUniformsOf(material).uOcGrime, 'the model grime map is shared');
  shared.dispose();
});

test('the sky shares are one shared uniform: the base and coat shares follow setSky and setSkyFromHemisphere without a recompile', () => {
  const shared = createPaintShared(THREE);
  const material = new THREE.MeshPhysicalMaterial({ name: 'Paint', metalness: 0.8, clearcoat: 1 });
  installPaint(material, { THREE, shared });
  const key = material.customProgramCacheKey();
  assert.deepEqual(shared.uOcSkyShare.value.toArray(), [1, 0.45], 'the default keeps the full base layer and 0.45 of the coat');
  assert.equal(paintUniformsOf(material).uOcSkyShare, shared.uOcSkyShare);
  assert.equal(paintUniformsOf(material.clone()).uOcSkyShare, shared.uOcSkyShare, 'a car copy reads the same uniform');
  const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.physical.vertexShader, fragmentShader: THREE.ShaderLib.physical.fragmentShader };
  material.onBeforeCompile(shader, null);
  assert.equal(shader.uniforms.uOcSkyShare, shared.uOcSkyShare);
  assert.match(shader.fragmentShader, /uniform vec2 uOcSkyShare;/);
  assert.match(shader.fragmentShader, /uOcSkyShare\.x, material\.clearcoat\)/, 'the base share scales the base layer only under a coat');
  assert.match(shader.fragmentShader, /uOcSkyZenith\.w \* uOcSkyShare\.y \* ocUnder/);
  const light = new THREE.HemisphereLight('#e0eef0', '#8f7e68', 2.15);
  shared.setSkyFromHemisphere(light, { base: 0.3 });
  assert.deepEqual(shared.uOcSkyShare.value.toArray(), [0.3, 0.45]);
  assert.ok(shared.uOcSkyZenith.value.w === 1 && shared.uOcSkyZenith.value.x > 0.5, 'the sky itself still follows the light');
  shared.setSky({ coat: 0.3 });
  assert.deepEqual(shared.uOcSkyShare.value.toArray(), [1, 0.3], 'setSky resets what it is not given');
  assert.equal(material.customProgramCacheKey(), key, 'no share changes the program');
  shared.dispose();
});

test('the renderer batch, pivot and lamp clones keep the paint patch and follow the model until a car claims them', async () => {
  const { createVehiclePivots } = await import('../src/vendor/extensions/vehicle-render/pivots.js');
  const { instancedLampMaterial } = await import('../src/vendor/extensions/vehicle-render/lamp-batches.js');
  const shared = createPaintShared(THREE);
  const source = new THREE.MeshPhysicalMaterial({ name: 'Paint' });
  installPaint(source, { THREE, shared });
  const batch = source.clone();
  const pivot = createVehiclePivots([]).material(source);
  const lamp = instancedLampMaterial(source);
  for (const [copy, key] of [[pivot, 'vehicle-pivots'], [lamp, 'vehicle-lamp-instances']]) {
    assert.ok(copy.customProgramCacheKey().includes('oc-vm-paint-1') && copy.customProgramCacheKey().includes(key), copy.customProgramCacheKey());
    const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.physical.vertexShader, fragmentShader: THREE.ShaderLib.physical.fragmentShader };
    copy.onBeforeCompile(shader, null);
    assert.match(shader.fragmentShader, /RE_Direct_Oc/, `${key} keeps the paint patch`);
    assert.match(shader.vertexShader, /vOcUv1 = uv1/);
  }
  // Model-level state reaches unclaimed copies (and copies of copies); a car's claimed copy keeps its own.
  const car = batch.clone();
  markCarMaterial(car);
  const tinted = batch.clone();
  paintUniformsOf(source).uOcDirt.value.set(0.4, 0.3, 1, 0);
  paintUniformsOf(car).uOcDirt.value.set(0.9, 0, 1, 0);
  syncFollowers(source);
  for (const copy of [batch, pivot, tinted]) assert.equal(paintUniformsOf(copy).uOcDirt.value.x, 0.4);
  assert.equal(paintUniformsOf(car).uOcDirt.value.x, 0.9, 'the claimed copy keeps the car value');
  tinted.dispose();
  syncFollowers(source);
  shared.dispose();
});

test('finishes switch programs only through clearcoat and iridescence, and tint never compiles', () => {
  const material = new THREE.MeshPhysicalMaterial({ name: 'Paint' });
  installPaint(material, { THREE, shared: createPaintShared(THREE) });
  const version = () => material.version;
  applyFinish(material, resolveFinish({ finish: 'metallic', color: '#123456' }), { THREE });
  const coat = version();
  applyFinish(material, resolveFinish({ finish: 'solid', color: '#654321' }), { THREE });
  assert.equal(version(), coat, 'solid and metallic share the coat program');
  applyFinish(material, resolveFinish({ finish: 'matte' }), { THREE });
  assert.ok(version() > coat, 'matte drops the clear coat (the bare program)');
  const glass = new THREE.MeshStandardMaterial({ name: 'Glass', transparent: true, opacity: 0.3 });
  const before = glass.version;
  applyTint(glass, { tint: 0.7 }, THREE);
  assert.equal(glass.version, before);
  assert.ok(glass.opacity > 0.3);
});

// ---- glass ----------------------------------------------------------------------------------------------------------------------
test('glass kinds: a windscreen is laminated, lamp covers acrylic, the rest tempered; cracks are uniforms', () => {
  const root = new THREE.Group();
  const screen = new THREE.Mesh(new THREE.PlaneGeometry(1.4, 0.8), new THREE.MeshPhysicalMaterial({ name: 'Glass' }));
  screen.name = 'Glass_Windshield';
  const door = new THREE.Mesh(new THREE.PlaneGeometry(0.9, 0.5), new THREE.MeshPhysicalMaterial({ name: 'Glass' }));
  door.name = 'Glass_Door_FL';
  const lens = new THREE.Mesh(new THREE.PlaneGeometry(0.3, 0.1), new THREE.MeshStandardMaterial({ name: 'Lens_Clear' }));
  lens.name = 'Lamp_Head_L';
  root.add(screen, door, lens);
  assert.equal(glassKind(screen, screen.material, root), GLASS_KINDS.laminated);
  assert.equal(glassKind(door, door.material, root), GLASS_KINDS.tempered);
  assert.equal(glassKind(lens, lens.material, root), GLASS_KINDS.acrylic);
  // The A8 carkit names: one shared glass material whose name says laminated, the panes told apart by object name.
  const carkit = new THREE.MeshPhysicalMaterial({ name: 'Glass_Laminated_Smoke' });
  const kitPane = name => Object.assign(new THREE.Mesh(new THREE.PlaneGeometry(1, 1), carkit), { name });
  assert.equal(glassKind(kitPane('Glass_Windshield'), carkit, root), GLASS_KINDS.laminated);
  assert.equal(glassKind(kitPane('Glass_Backlight'), carkit, root), GLASS_KINDS.tempered, 'a backlight is the rear window');
  assert.equal(glassKind(kitPane('Glass_Quarter_L'), carkit, root), GLASS_KINDS.tempered);
  const kitLens = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.MeshPhysicalMaterial({ name: 'Lamp_Lens_Red' }));
  assert.equal(glassKind(kitLens, kitLens.material, root), GLASS_KINDS.acrylic);
  assert.equal(glassKind(Object.assign(kitPane('Tail_Light_L'), {}), carkit, root), GLASS_KINDS.acrylic);
  // A mirror's glass is bonded to its backing: it cracks in place. A lamp in a mirror cap is still a lens.
  assert.equal(glassKind(kitPane('Mirror_L_Glass'), carkit, root), GLASS_KINDS.laminated, 'mirror glass cracks in place');
  const mirrorArm = Object.assign(new THREE.Group(), { name: 'Mirror_R' });
  const mirrorPane = kitPane('Pane'); mirrorArm.add(mirrorPane); root.add(mirrorArm);
  assert.equal(glassKind(mirrorPane, carkit, root), GLASS_KINDS.laminated, 'a pane under a mirror node');
  assert.equal(glassKind(kitPane('Mirror_L_Indicator'), carkit, root), GLASS_KINDS.acrylic);
  const uniforms = installGlass(screen.material, { THREE });
  const version = screen.material.version;
  for (let i = 0; i < 6; i++) crackGlass(screen.material, { point: [0.1 * i, 0, 0], severity: 0.8, seed: i + 1, kind: GLASS_KINDS.laminated });
  assert.equal(uniforms.uOcGlass.value.y, 4, 'four cracks at most');
  assert.equal(screen.material.version, version, 'a crack compiles nothing');
  installGlass(door.material, { THREE });
  crackGlass(door.material, { point: [0, 0, 0], severity: 0.5, kind: GLASS_KINDS.tempered });
  assert.ok(Math.abs(installGlass(door.material, { THREE }).uOcGlass.value.z - 0.9) < 1e-6, 'tempered glass crazes all over');
  clearGlass(screen.material);
  assert.equal(uniforms.uOcGlass.value.y, 0);
});

test('a crack keeps the face normal it hit; a tempered pane crazes evenly (no star) and an opaque lamp keeps its hole dark', () => {
  const screen = new THREE.Mesh(new THREE.PlaneGeometry(1.4, 0.8), new THREE.MeshPhysicalMaterial({ name: 'Glass' }));
  const uniforms = installGlass(screen.material, { THREE });
  crackGlass(screen.material, { point: [0.2, 0.1, 0], normal: [0, 0, 1], severity: 0.6, seed: 5, kind: GLASS_KINDS.laminated });
  assert.deepEqual(uniforms.uOcCrackN.value[0].toArray(), [0, 0, 1, 0]);
  const door = new THREE.Mesh(new THREE.PlaneGeometry(0.9, 0.5), new THREE.MeshPhysicalMaterial({ name: 'Glass' }));
  const pane = installGlass(door.material, { THREE });
  crackGlass(door.material, { point: [0.1, 0.2, 0.3], normal: [1, 0, 0], severity: 0.4, seed: 9, kind: GLASS_KINDS.tempered });
  assert.equal(pane.uOcGlass.value.y, 0, 'no star: tempered glass has no partial cracks');
  assert.ok(Math.abs(pane.uOcGlass.value.z - 0.8) < 1e-6, 'it crazes all over');
  crackGlass(door.material, { point: [-0.3, 0, 0], normal: [1, 0, 0], severity: 0.9, seed: 3, kind: GLASS_KINDS.tempered });
  assert.ok(pane.uOcGlass.value.z > 0.99, 'and harder on the second hit');
  const lamp = new THREE.Mesh(new THREE.PlaneGeometry(0.3, 0.15), new THREE.MeshStandardMaterial({ name: 'Lamp_Head', emissive: '#ffffff' }));
  const lit = installGlass(lamp.material, { THREE, kind: GLASS_KINDS.acrylic });
  crackGlass(lamp.material, { point: [0, 0, 0], normal: [0, 0, 1], severity: 0.85, seed: 2, kind: GLASS_KINDS.acrylic, opaque: true });
  assert.ok(lit.uOcCrackInfo.value[0].w < 0, "an opaque lamp's hole is drawn dark, not cut out");
  // With no cover to scatter white, its fractures draw dark, and its small pod keeps a sparse web (blind review 9: a white pod).
  assert.equal(lit.uOcCrackN.value[0].w, 1, "an opaque lamp's fractures are dark");
  assert.ok(lit.uOcCrackInfo.value[0].y <= 0.6 && lit.uOcCrackInfo.value[0].z <= 3, 'and sparse');
  assert.ok(lit.uOcCrackInfo.value[0].w <= -0.6, 'its emitter is dead across most of the hit');
  assert.deepEqual(lit.uOcCrackN.value[0].toArray().slice(0, 3), [0, 0, 0], 'on every facing (a crumpled strip curls round)');
  const cover = new THREE.MeshPhysicalMaterial({ name: 'Lens_Clear', transparent: true });
  const lens = installGlass(cover, { THREE, kind: GLASS_KINDS.acrylic });
  crackGlass(cover, { point: [0, 0, 0], normal: [0, 0, 1], severity: 0.85, seed: 2, kind: GLASS_KINDS.acrylic });
  assert.ok(lens.uOcCrackInfo.value[0].w > 0, "a lens cover's hole is cut out");
  // A cover's cracks scatter white, and the plastic round the hit is stress-whitened (crazed) too: spokes and a hole over a chrome
  // reflector read as a whole headlamp from the street (blind review M1-E 2).
  assert.equal(lens.uOcCrackN.value[0].w, -1, "a cover's crazing scatters white and whitens round the hit");
  assert.equal(lens.uOcCrackInfo.value[0].y, 1);
});

test('a pane with a plain name over a lamp is its cover (acrylic); a window, even one over a brake lamp, stays tempered', () => {
  // A car whose root is named like a body style ("MoteHatch"): only a pane's own name says it is a window.
  const root = Object.assign(new THREE.Group(), { name: 'MoteHatch' });
  const glass = () => new THREE.MeshPhysicalMaterial({ name: 'Glass', transparent: true });
  const add = (mesh, name, [x, y, z], turn = 0) => {
    Object.assign(mesh, { name });
    mesh.position.set(x, y, z);
    mesh.rotation.x = turn;
    root.add(mesh);
    return mesh;
  };
  add(new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.1, 0.04), new THREE.MeshStandardMaterial({ name: 'Lamp_Head' })), 'Lamp_Head_R', [0.6, 0.7, 1.95]);
  const cover = add(new THREE.Mesh(new THREE.BoxGeometry(0.38, 0.12, 0.12), glass()), 'Body_Mesh_7', [0.6, 0.7, 1.96]);
  add(new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.04, 0.03), new THREE.MeshStandardMaterial({ name: 'Lamp_Brake' })), 'Lamp_Brake_C', [0, 1.38, -1.9]);
  const rear = add(new THREE.Mesh(new THREE.PlaneGeometry(1.2, 0.5), glass()), 'Body_Mesh_9', [0, 1.15, -1.92], -0.3);
  const hatch = add(new THREE.Mesh(new THREE.BoxGeometry(0.38, 0.12, 0.12), glass()), 'Glass_Hatch', [-0.6, 0.7, 1.96]);
  add(new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.1, 0.04), new THREE.MeshStandardMaterial({ name: 'Lamp_Head' })), 'Lamp_Head_L', [-0.6, 0.7, 1.95]);
  for (const pane of [cover, rear, hatch]) installGlass(pane.material, { THREE });
  root.updateMatrixWorld(true);
  const skin = createGlassSkin({ THREE, root, tier: { shards: 0 } });
  for (const pane of [cover, rear, hatch]) assert.equal(skin.paint(pane, { crack: true, kind: 'glass', point: [0, 0, 0], depth: 0.1 }), true);
  assert.equal(glassUniformsOf(cover.material).uOcGlass.value.x, GLASS_KINDS.acrylic, 'the glass over the headlamp is its cover');
  assert.equal(glassUniformsOf(rear.material).uOcGlass.value.x, GLASS_KINDS.tempered, 'a small brake lamp at its edge is not under it');
  assert.equal(glassUniformsOf(hatch.material).uOcGlass.value.x, GLASS_KINDS.tempered, 'named as a window: never a cover');
  skin.dispose();
});

test('a windscreen modelled as a closed slab cracks facing its face, from a crush at its corner', () => {
  // The Aster's windscreen: a thin box of 12 triangles, whose two big faces' normals cancel. Raked back like a windscreen.
  const root = Object.assign(new THREE.Group(), { name: 'Aster' });
  const screen = new THREE.Mesh(new THREE.BoxGeometry(1.7, 0.6, 0.006), new THREE.MeshPhysicalMaterial({ name: 'Glass_Laminated_Smoke' }));
  screen.name = 'Glass_Windshield';
  screen.position.set(0, 1.25, 0.75);
  screen.rotation.x = -0.9;
  root.add(screen);
  installGlass(screen.material, { THREE });
  root.updateMatrixWorld(true);
  const skin = createGlassSkin({ THREE, root, tier: { shards: 0 } });
  assert.equal(skin.paint(screen, { crack: true, kind: 'glass', point: [0.87, 1.06, 0.98], depth: 0.56 }), true);
  const facing = glassUniformsOf(screen.material).uOcCrackN.value[0];
  assert.ok(Math.abs(facing.z) > 0.99, `the crack faces the pane's face, not its edge or nowhere: ${facing.toArray().map(v => v.toFixed(2))}`);
  skin.dispose();
});

test("a crash on one LED pod of a mesh spanning the nose cracks that pod, not the mesh's middle", () => {
  // The Aster's white LEDs: both headlamp pods in one mesh, 1.4 m apart.
  const root = Object.assign(new THREE.Group(), { name: 'Aster' });
  const pods = new THREE.BufferGeometry();
  const quad = (x) => [x - 0.1, 0.6, 2, x + 0.1, 0.6, 2, x + 0.1, 0.7, 2, x - 0.1, 0.6, 2, x + 0.1, 0.7, 2, x - 0.1, 0.7, 2];
  pods.setAttribute('position', new THREE.BufferAttribute(new Float32Array([...quad(-0.7), ...quad(0.7)]), 3));
  pods.computeVertexNormals();
  const leds = new THREE.Mesh(pods, new THREE.MeshStandardMaterial({ name: 'Lamp_LED_White', emissive: '#ffffff' }));
  leds.name = 'Aster__Lamp_LED_White';
  root.add(leds);
  installGlass(leds.material, { THREE, kind: GLASS_KINDS.acrylic });
  root.updateMatrixWorld(true);
  const skin = createGlassSkin({ THREE, root, tier: { shards: 0 } });
  assert.equal(skin.paint(leds, { kind: 'lamp', point: [-0.75, 0.62, 2.1], depth: 0.1 }), true);
  const crack = glassUniformsOf(leds.material).uOcCrack.value[0];
  assert.ok(crack.x < -0.7, `the crack stays where the struck pod was hit (x ${crack.x.toFixed(2)}), not half way to the nose's middle`);
  skin.dispose();
});

test('a burst pane leaves cubes on its sill, in the pane frame, sharing the burst program; dispose takes them away', () => {
  const parent = new THREE.Group(), door = new THREE.Group();
  const pane = new THREE.Mesh(new THREE.PlaneGeometry(0.9, 0.5), new THREE.MeshPhysicalMaterial({ name: 'Glass' }));
  pane.position.set(0.9, 1.2, 0.3);
  pane.rotation.y = Math.PI / 2;
  pane.updateMatrix();
  door.add(pane);
  const bursts = createGlassBursts({ THREE, parent, capacity: 32 });
  const cubes = bursts.sill(pane, 12);
  assert.ok(cubes?.isInstancedMesh && cubes.count === 12);
  assert.equal(cubes.parent, door, 'the cubes ride with the door');
  assert.equal(cubes.material, bursts.mesh.material, 'one program for bursts and sills');
  assert.ok(cubes.matrix.equals(pane.matrix));
  const m = new THREE.Matrix4(), p = new THREE.Vector3();
  for (let k = 0; k < 12; k++) {
    cubes.getMatrixAt(k, m);
    p.setFromMatrixPosition(m);
    assert.ok(p.y < -0.24 && p.y > -0.26, `cube ${k} on the lowest edge (${p.y.toFixed(3)})`);
  }
  bursts.dispose();
  assert.equal(cubes.parent, null);
});

// MINIMAL throws no cubes, and its crazed side window stayed in the frame for good (blind review 12).
test('a tempered pane drops out of its frame on a tier without shards, with no cubes', () => {
  const root = Object.assign(new THREE.Group(), { name: 'Car' });
  const pane = new THREE.Mesh(new THREE.PlaneGeometry(0.9, 0.5), new THREE.MeshPhysicalMaterial({ name: 'Glass' }));
  pane.name = 'Glass_Door_FR';
  pane.position.set(0.9, 1.2, 0.3);
  pane.rotation.y = Math.PI / 2;
  root.add(pane);
  installGlass(pane.material, { THREE });
  root.updateMatrixWorld(true);
  let clock = 0;
  const bursts = createGlassBursts({ THREE, parent: new THREE.Group(), capacity: 8 });
  const skin = createGlassSkin({ THREE, root, tier: { shards: 0 }, bursts, now: () => clock });
  assert.equal(skin.paint(pane, { crack: true, kind: 'glass', point: [0.9, 1.2, 0.3], depth: 0.1 }), true);
  assert.equal(skin.pending, 1, 'it hangs crazed a moment');
  skin.tick();
  assert.equal(pane.visible, true);
  clock += 1000;
  skin.tick();
  assert.equal(skin.pending, 0);
  assert.equal(pane.visible, false, 'then the frame is empty');
  assert.equal(bursts.alive, 0, 'no cubes on a tier without shards');
  skin.dispose();
  assert.equal(pane.visible, true, 'repair shows it again');
  bursts.dispose();
});

// ---- the whole system on a toy car ---------------------------------------------------------------------------------------------
function toyCar() {
  const root = new THREE.Group();
  const body = new THREE.Mesh(new THREE.BoxGeometry(1.8, 1.0, 4, 6, 4, 12), new THREE.MeshPhysicalMaterial({ name: 'Paint', color: '#335577' }));
  body.name = 'Body';
  body.position.y = 0.7;
  const screen = new THREE.Mesh(new THREE.PlaneGeometry(1.4, 0.7), new THREE.MeshPhysicalMaterial({ name: 'Glass', transparent: true, opacity: 0.4 }));
  screen.name = 'Glass_Windshield';
  screen.position.set(0, 1.4, 0.9);
  screen.rotation.x = -1.0;
  const side = new THREE.Mesh(new THREE.PlaneGeometry(0.9, 0.45), new THREE.MeshPhysicalMaterial({ name: 'Glass', transparent: true, opacity: 0.4 }));
  side.name = 'Glass_Door_FR';
  side.position.set(0.91, 1.4, 0.2);
  side.rotation.y = Math.PI / 2;
  root.add(body, screen, side);
  root.updateMatrixWorld(true);
  return root;
}

test('a generated atlas keeps the authored UV1 for the maps baked into it (an occlusion map on texCoord 1 moves to uv2)', () => {
  const source = toyCar();
  const body = source.getObjectByName('Body');
  body.geometry.setAttribute('uv1', body.geometry.attributes.uv.clone()); // an authored UV1 that fails the contract (overlaps)
  const ao = Object.assign(new THREE.Texture(), { channel: 1 });
  body.material.aoMap = ao;
  const materials = createVehicleMaterials({ THREE, scene: new THREE.Scene(), quality: 'HIGH', bake: false });
  materials.prepare(source, { file: 'toy.glb' });
  assert.equal(materials.wear.modelOf(source).uv1, 'generated');
  const { uv, uv2 } = body.geometry.attributes;
  assert.ok(uv2, 'the authored UV1 is kept as uv2');
  for (let i = 0; i < uv.count; i++) assert.ok(uv2.getX(i) === uv.getX(i) && uv2.getY(i) === uv.getY(i), 'on the new vertex layout');
  assert.equal(body.material.aoMap.channel, 2);
  assert.equal(body.material.aoMap.source, ao.source, 'the same image');
  assert.equal(ao.channel, 1, 'the loaded texture is left alone');
  materials.dispose();
});

test('a part outside the atlas keeps its material\'s vertex layout (constant uv1 and uv2), so it batches with the charted parts', () => {
  const source = toyCar();
  const body = source.getObjectByName('Body');
  body.geometry.setAttribute('uv1', body.geometry.attributes.uv.clone()); // authored, fails the contract: moves to uv2
  body.material.aoMap = Object.assign(new THREE.Texture(), { channel: 1 });
  const wheel = new THREE.Group();
  wheel.name = 'Wheel_FL';
  const trim = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.1, 0.6), body.material); // the body's material, in a wheel: not charted
  trim.name = 'Arch_Trim';
  wheel.add(trim);
  source.add(wheel);
  source.updateMatrixWorld(true);
  const layout = mesh => Object.keys(mesh.geometry.attributes).sort().join();
  const materials = createVehicleMaterials({ THREE, scene: new THREE.Scene(), quality: 'HIGH', bake: false });
  materials.prepare(source, { file: 'toy.glb' });
  const record = materials.wear.modelOf(source);
  assert.ok(record.meshes.includes(body) && !record.meshes.includes(trim), 'the trim stays out of the atlas');
  assert.equal(layout(trim), layout(body), 'one layout per material');
  for (const name of ['uv1', 'uv2']) {
    const attribute = trim.geometry.attributes[name];
    for (let i = 0; i < attribute.count; i++) assert.ok(attribute.getX(i) === 0 && attribute.getY(i) === 0, `${name} is constant (0, 0)`);
  }
  assert.ok(materials.wear.stats.filledUV >= 2);
  materials.dispose();
});

test('createVehicleMaterials: a source is prepared once, cars share its programs, damage paints the wear field and cracks glass', () => {
  let clock = 0;
  const scene = new THREE.Scene();
  const materials = createVehicleMaterials({ THREE, scene, quality: 'HIGH', now: () => clock, bake: false });
  const source = toyCar();
  materials.prepare(source, { file: 'toy.glb' });
  const record = materials.wear.modelOf(source);
  assert.equal(record.uv1, 'generated');
  assert.ok(record.index.count > 0);
  assert.ok(isPaintPatched(source.getObjectByName('Body').material));
  assert.equal(source.getObjectByName('Body').material.clearcoat, 1, 'the authored paint gets its finish');
  const car = source.clone(true);
  scene.add(car);
  car.updateMatrixWorld(true);
  const damage = createDamageVisual({ THREE, root: car, rig: {}, quality: 'HIGH', scratches: materials.hooks.scratches() });
  const skin = damage.scratch;
  assert.equal(skin.record, record, 'a car finds its model by geometry');
  assert.equal(materials.busy, false, 'a pristine car needs no frames');
  skin.add([makeStroke(STROKE_KINDS.scrape, [0.9, 0.7, -1.2], [0.9, 0.72, 1.0], [1, 0, 0], 0.05, 0.7, 5)]);
  assert.equal(materials.busy, true, 'a painted field waits for its upload');
  for (let i = 0; i < 20; i++) { clock += 16; materials.update(null, 0.016); damage.enforce(); }
  assert.ok(markedTexels(skin.field) > 20, 'the scrape is in the field');
  assert.equal(materials.busy, false, 'uploaded: back to rest');
  assert.notEqual(car.getObjectByName('Body').material, source.getObjectByName('Body').material, 'the car paints its own copy');
  // Laminated: cracked in place, its own copy, no burst.
  const screen = car.getObjectByName('Glass_Windshield');
  assert.equal(skin.paintPart(screen, { crack: true, kind: 'glass', point: [0, 1.4, 0.9], depth: 0.08 }), true);
  assert.equal(paintUniformsOf(screen.material), null);
  assert.ok(screen.material !== source.getObjectByName('Glass_Windshield').material);
  // Tempered: crazes, then bursts and hides.
  const side = car.getObjectByName('Glass_Door_FR');
  assert.equal(skin.paintPart(side, { crack: true, kind: 'glass', point: [0.91, 1.4, 0.2], depth: 0.1 }), true);
  clock += 1000;
  damage.enforce();
  assert.equal(side.visible, false);
  assert.ok(materials.bursts.alive > 0);
  assert.equal(materials.busy, true, 'falling cubes need frames');
  for (let i = 0; i < 400 && materials.bursts.alive; i++) materials.update(null, 0.02);
  assert.equal(materials.bursts.alive, 0, 'the cubes settle and go');
  assert.equal(materials.busy, false);
  // Not glass: the default tint handles it.
  assert.equal(skin.paintPart(car.getObjectByName('Body'), { crack: false, kind: 'wreck' }), false);
  damage.dispose();
  assert.equal(side.visible, true, 'repair shows the pane again');
  assert.equal(car.getObjectByName('Body').material, source.getObjectByName('Body').material);
  materials.dispose();
});

test('a car the host stops ticking (parked after a crash) is caught up by update(): its mark uploads and a pane still bursts', () => {
  let clock = 0;
  const scene = new THREE.Scene();
  const materials = createVehicleMaterials({ THREE, scene, quality: 'HIGH', now: () => clock, bake: false });
  const source = toyCar();
  materials.prepare(source, { file: 'toy.glb' });
  const car = source.clone(true);
  scene.add(car);
  car.updateMatrixWorld(true);
  const damage = createDamageVisual({ THREE, root: car, rig: {}, quality: 'HIGH', scratches: materials.hooks.scratches() });
  const skin = damage.scratch;
  skin.add([makeStroke(STROKE_KINDS.scrape, [0.9, 0.7, -1.2], [0.9, 0.72, 1.0], [1, 0, 0], 0.05, 0.7, 5)]);
  const side = car.getObjectByName('Glass_Door_FR');
  assert.equal(skin.paintPart(side, { crack: true, kind: 'glass', point: [0.91, 1.4, 0.2], depth: 0.1 }), true);
  assert.equal(materials.stats.glassPanes, 1);
  assert.equal(materials.busy, true);
  // The host never ticks this car again: only the system's own update runs.
  for (let i = 0; i < 400 && materials.busy; i++) { clock += 20; materials.update(null, 0.02); }
  assert.equal(side.visible, false, 'the pane burst without a host tick');
  assert.equal(materials.busy, false, 'the field uploaded and the cubes settled: the city can idle');
  assert.ok(materials.stats.catchUpTicks > 0);
  // A car the host ticks every frame is never ticked twice.
  const before = materials.stats.catchUpTicks;
  skin.add([makeStroke(STROKE_KINDS.scrape, [-0.9, 0.7, -1.2], [-0.9, 0.72, 1.0], [-1, 0, 0], 0.05, 0.7, 6)]);
  for (let i = 0; i < 20; i++) { clock += 16; damage.enforce(); materials.update(null, 0.016); }
  assert.equal(materials.stats.catchUpTicks, before);
  assert.equal(materials.busy, false);
  damage.dispose();
  materials.dispose();
});

test('warm stages the other finish programs and keeps them alive until dispose (three frees a program with its last material)', () => {
  const scene = new THREE.Scene();
  const materials = createVehicleMaterials({ THREE, scene, quality: 'HIGH', bake: false, finishVariants: true });
  const source = toyCar();
  materials.prepare(source, { file: 'toy.glb' });
  const staged = [];
  let disposed = 0;
  for (const root of materials.warm(source)) root.traverse(node => {
    if (!node.isMesh || !isPaintPatched(node.material)) return;
    staged.push(node.material);
    node.material.addEventListener('dispose', () => disposed++);
  });
  const keys = new Set(staged.map(material => `${material.clearcoat > 0}|${material.iridescence > 0}`));
  assert.deepEqual([...keys].sort(), ['false|false', 'true|false', 'true|true'], 'coat, pearl and bare are all staged');
  assert.equal([...materials.warm(source)].filter(root => root.isGroup && root.children.length).length, 0, 'a second warm stages nothing');
  assert.equal(disposed, 0, 'the staged copies outlive the warm-up, so their programs stay linked');
  materials.dispose();
  assert.equal(disposed, staged.length, 'dispose releases them');
});

test('fleet grime reaches the source materials (batched cars) and a car can override it', () => {
  const materials = createVehicleMaterials({ THREE, scene: new THREE.Scene(), bake: false });
  const source = toyCar();
  source.getObjectByName('Body').material.metalness = 0.8; // authored metallic: the metallic finish, with flake
  materials.prepare(source);
  materials.setFleetGrime({ dirt: 0.4, mud: 0.2 });
  const uniforms = paintUniformsOf(source.getObjectByName('Body').material);
  const flake = uniforms.uOcFinish.value.x;
  assert.ok(flake > 0);
  materials.setQuality('MINIMAL');
  assert.equal(uniforms.uOcFinish.value.x, 0, 'MINIMAL drops the flake of an already prepared source');
  materials.setQuality('MEDIUM');
  assert.equal(uniforms.uOcFinish.value.x, flake);
  assert.equal(uniforms.uOcDirt.value.x, 0.4);
  assert.equal(uniforms.uOcDirt.value.y, 0.2);
  const car = source.clone(true);
  const skin = materials.attach(car);
  skin.setGrime({ dirt: 0.9 });
  skin.tick();
  assert.equal(paintUniformsOf(car.getObjectByName('Body').material).uOcDirt.value.x, 0.9);
  assert.equal(paintUniformsOf(car.getObjectByName('Body').material).uOcDirt.value.y, 0.2, 'mud stays the fleet value');
  skin.dispose();
  materials.dispose();
});

test('MINIMAL bakes the affinities alone, the bake programs prewarm off the frame, and release forgets the model', async () => {
  const materials = createVehicleMaterials({ THREE, scene: new THREE.Scene(), quality: 'MINIMAL' });
  const source = toyCar();
  materials.prepare(source);
  assert.equal(materials.busy, true, 'MINIMAL bakes the dirt and mud affinities (no AO directions)');
  assert.deepEqual(materials.baking, { progress: 0, queued: 1 });
  let compiles = 0, target = null;
  const bound = [];
  const renderer = {
    compileAsync: async () => { compiles++; bound.push(target); },
    getRenderTarget: () => target,
    setRenderTarget: next => { target = next; },
  };
  materials.update(renderer, 0.016);
  await new Promise(resolve => setTimeout(resolve, 0));
  assert.ok(compiles >= 1, 'the bake programs compile with compileAsync before the first bake');
  // The bake draws into targets, and three keys programs on the target's colour space and tone mapping: compiled for the
  // canvas, they linked again inside the first bake's frame.
  assert.ok(bound.every(at => at?.isWebGLRenderTarget), 'the bake programs compile against a render target');
  assert.equal(target, null, 'the canvas is bound again after the compile');
  materials.release(source);
  assert.equal(materials.baking, null);
  assert.equal(materials.wear.modelOf(source), null);
  materials.dispose();
});

test("a body paint's baked flake normal map is dropped at prepare (the patch draws the flakes); other normal maps stay", () => {
  const materials = createVehicleMaterials({ THREE, scene: new THREE.Scene(), quality: 'HIGH', bake: false });
  const source = toyCar();
  const paint = source.getObjectByName('Body').material;
  paint.normalMap = Object.assign(new THREE.Texture(), { name: 'T_PaintFlake_N' });
  const trim = new THREE.Mesh(new THREE.BoxGeometry(0.5, 0.1, 0.5), new THREE.MeshPhysicalMaterial({ name: 'Trim_Grain' }));
  trim.name = 'Body_Trim';
  trim.material.normalMap = Object.assign(new THREE.Texture(), { name: 'T_Grain_N' });
  source.add(trim);
  materials.prepare(source);
  assert.equal(paint.normalMap, null, "vireo's T_PaintFlake_N lit the door as a fine grain on every tier (blind review 9)");
  assert.equal(trim.material.normalMap?.name, 'T_Grain_N', 'a textured trim keeps its grain');
  materials.dispose();
});

test("an affinity-only bake writes the wheel wells' occlusion into R; a bake with AO directions does not draw it", () => {
  const baker = createGrimeBaker({ THREE });
  const scene = new THREE.Scene();
  const geometry = new THREE.PlaneGeometry(1, 1);
  geometry.setAttribute('uv1', geometry.attributes.uv.clone());
  const liner = new THREE.Mesh(geometry, new THREE.MeshPhysicalMaterial({ name: 'Trim', side: THREE.DoubleSide }));
  scene.add(liner);
  let target = null;
  const draws = [];
  const renderer = {
    autoClear: true, shadowMap: { autoUpdate: true }, xr: { enabled: false },
    getRenderTarget: () => target, setRenderTarget: next => { target = next; },
    getClearColor: color => color.set(0), getClearAlpha: () => 1, setClearColor() {}, clear() {},
    render: drawn => draws.push({ target, shader: (drawn.overrideMaterial ?? drawn.children[0]?.material)?.fragmentShader ?? '' }),
  };
  const run = directions => {
    draws.length = 0;
    const job = baker.start({ scene, meshes: [liner] }, { size: 16, directions, wheels: [[0, 0, 0, 0.3]] });
    while (!job.step(renderer));
    const wells = draws.filter(draw => /uWheels/.test(draw.shader) && /1\.0 - 0\.8 \* shut/.test(draw.shader));
    const ao = job.ao;
    job.dispose();
    return { wells, ao };
  };
  const minimal = run(0);
  assert.equal(minimal.ao, false, 'no AO directions: R is not a full AO');
  assert.equal(minimal.wells.length, 1, 'the wells pass draws once, into the sum the final pass reads');
  assert.ok(minimal.wells[0].target?.isWebGLRenderTarget);
  const high = run(4);
  assert.equal(high.ao, true);
  assert.equal(high.wells.length, 0, 'the full AO already darkens the wells');
  baker.dispose();
});

test('an affinity-only grime map drives the dirt on every tier; its AO switch is on only for a map with AO on a tier with AO', () => {
  const materials = createVehicleMaterials({ THREE, scene: new THREE.Scene(), quality: 'MINIMAL', bake: false });
  const source = toyCar();
  materials.prepare(source);
  const model = paintUniformsOf(source.getObjectByName('Body').material).uOcModel.value;
  const map = new THREE.Texture();
  materials.wear.setModelGrime(source, map, { ao: false });
  assert.deepEqual([model.y, model.z], [1, 0], 'MINIMAL reads the affinities, bilinear, with no AO');
  materials.setQuality('HIGH');
  assert.deepEqual([model.y, model.z], [1, 0], 'until a bake with AO lands, HIGH reads the affinities alone');
  materials.wear.setModelGrime(source, map);
  assert.deepEqual([model.y, model.z], [1, 1]);
  materials.setQuality('MINIMAL');
  assert.deepEqual([model.y, model.z], [1, 0], "MINIMAL leaves a full map's AO unread (one bilinear read, no AO)");
  materials.dispose();
});

test('a livery prints on the body paint and a box skin; plastic, trim, a steel bumper and a caliper keep their look', () => {
  const takes = name => takesLivery({ name });
  for (const name of ['Paint', 'Paint_DeepPetrol_MetallicClearcoat', 'Box_Skin', 'Panel_Side']) assert.ok(takes(name), name);
  for (const name of ['Plastic_Textured', 'Trim_GlossBlack', 'Bumper_Steel', 'Paint_Caliper', 'Chrome', 'Glass']) assert.ok(!takes(name), name);
});

test('a livery paints a roof colour above the beltline and stripes along the top, in UV1', () => {
  const { index, generated } = slab();
  const target = createLiveryTexture(THREE, 128);
  const job = paintLivery(target, index, { secondary: { color: '#ff0000', mask: 'roof' }, stripes: [{ color: '#00ff00', width: 0.3 }] },
    { metresPerUV: generated.metresPerUV, slice: 16 });
  let steps = 0;
  while (!job.done) { job.step(() => false); steps++; }
  assert.ok(steps > 1, 'the job is sliced');
  let red = 0, green = 0;
  for (let i = 0; i < target.data.length; i += 4) {
    if (target.data[i + 3] > 200 && target.data[i] > 200 && target.data[i + 1] < 50) red++;
    if (target.data[i + 3] > 200 && target.data[i + 1] > 200 && target.data[i] < 50) green++;
  }
  assert.ok(red > 100, `roof texels ${red}`);
  assert.ok(green > 20, `stripe texels ${green}`);
});

// A bevel strip that box projection lays almost edge-on: 1 m long, a quarter texel thick in UV1. Its texels must still take its own
// colour (a fade along z), or the base paint shows through as a seam line along every crease.
test('a livery paints the texels under a sliver triangle (a bevel strip under a texel thick in UV1)', () => {
  const size = 128;
  const positions = new Float32Array([0, 0, -0.5, 0, 0.002, -0.5, 0, 0.002, 0.5, 0, 0, 0.5]);
  const uv1 = new Float32Array([0.1, 0.5, 0.1, 0.5 + 0.25 / size, 0.9, 0.5 + 0.25 / size, 0.9, 0.5]);
  const index = createSurfaceIndex([{ positions, index: new Uint32Array([0, 1, 2, 0, 2, 3]), uv1, normals: new Float32Array([1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0]) }]);
  const target = createLiveryTexture(THREE, size);
  const job = paintLivery(target, index, { fade: { from: '#ff0000', to: '#0000ff', axis: 'z', start: 0, end: 1 } }, { metresPerUV: 1 });
  while (!job.done) job.step();
  // Bilinear samples along the strip's centre line, as the shader reads them: opaque, and red at one end, blue at the other.
  const at = (x, y, c) => target.data[(y * size + x) * 4 + c];
  const sample = (u, c) => {
    const x = u * size - 0.5, y = (0.5 + 0.125 / size) * size - 0.5, x0 = Math.floor(x), y0 = Math.floor(y), fx = x - x0, fy = y - y0;
    return (at(x0, y0, c) * (1 - fx) + at(x0 + 1, y0, c) * fx) * (1 - fy) + (at(x0, y0 + 1, c) * (1 - fx) + at(x0 + 1, y0 + 1, c) * fx) * fy;
  };
  for (const u of [0.15, 0.3, 0.5, 0.7, 0.85]) assert.ok(sample(u, 3) > 250, `opaque at u ${u}: ${sample(u, 3)}`);
  assert.ok(sample(0.15, 0) > 200 && sample(0.15, 2) < 60, 'red at the near end');
  assert.ok(sample(0.85, 2) > 200 && sample(0.85, 0) < 60, `blue at the far end: ${[0, 1, 2].map(c => Math.round(sample(0.85, c)))} near ${[0, 1, 2].map(c => Math.round(sample(0.15, c)))}`);
});

test('a decal paints a two-sided panel wound inwards (a box skin), and skips a one-sided face pointing away', () => {
  const size = 64;
  const positions = new Float32Array([0.9, 0, -0.5, 0.9, 1, -0.5, 0.9, 1, 0.5, 0.9, 0, 0.5]);
  const uv1 = new Float32Array([0.1, 0.1, 0.1, 0.9, 0.9, 0.9, 0.9, 0.1]);
  const inward = new Float32Array([-1, 0, 0, -1, 0, 0, -1, 0, 0, -1, 0, 0]);
  const image = { width: 4, height: 4, data: new Uint8Array(64).fill(255) };
  const painted = twoSided => {
    const index = createSurfaceIndex([{ positions, index: new Uint32Array([0, 1, 2, 0, 2, 3]), uv1, normals: inward, twoSided }]);
    const target = createLiveryTexture(THREE, size);
    const job = paintLivery(target, index, { decals: [{ image, point: [0.9, 0.5, 0], normal: [1, 0, 0], size: [0.6, 0.6] }] }, { metresPerUV: 1.25 });
    while (!job.done) job.step();
    let solid = 0;
    for (let i = 3; i < target.data.length; i += 4) if (target.data[i] > 245) solid++;
    return solid;
  };
  assert.ok(painted(true) > 100, `two-sided ${painted(true)}`);
  assert.equal(painted(false), 0);
});

test('a decal is filtered over each livery texel, so its hard edge paints partial coverage rather than texel-sized steps', () => {
  const { index, generated } = slab();
  const target = createLiveryTexture(THREE, 128);
  // A 64 px image, opaque white on its left half and clear on the right: every texel is either in or out when point-sampled.
  const image = { width: 64, height: 64, data: new Uint8Array(64 * 64 * 4).map((_, i) => (i >> 2) % 64 < 32 ? 255 : 0) };
  const job = paintLivery(target, index, { decals: [{ image, point: [0.9, 0.6, 0], normal: [1, 0, 0], size: [1, 1] }] },
    { metresPerUV: generated.metresPerUV });
  while (!job.done) job.step();
  let solid = 0, partial = 0;
  for (let i = 3; i < target.data.length; i += 4) {
    if (target.data[i] > 245) solid++;
    else if (target.data[i] > 20 && target.data[i] < 235) partial++;
  }
  assert.ok(solid > 20, `decal texels ${solid}`);
  assert.ok(partial >= 4, `edge texels with partial coverage ${partial}`);
});

// The Vireo's tail lamps: one mesh holds both covers, 1.4 m apart. A crash on the corner of one cracked a 14 cm patch there, and the
// lamp read as whole beside the crazed one (blind review 10). The crack centres towards the struck cover and spans most of it.
test('a crash on the corner of one lamp cover of a merged mesh cracks most of that cover, centred on it', () => {
  const root = Object.assign(new THREE.Group(), { name: 'Vireo' });
  const quad = (cx, cy) => [cx - 0.15, cy - 0.1, 2, cx + 0.15, cy - 0.1, 2, cx + 0.15, cy + 0.1, 2,
    cx - 0.15, cy - 0.1, 2, cx + 0.15, cy + 0.1, 2, cx - 0.15, cy + 0.1, 2];
  const covers = new THREE.BufferGeometry();
  covers.setAttribute('position', new THREE.BufferAttribute(new Float32Array([...quad(-0.7, 0.65), ...quad(0.7, 0.65)]), 3));
  covers.computeVertexNormals();
  const lens = new THREE.Mesh(covers, new THREE.MeshStandardMaterial({ name: 'Lamp_Lens_Red', transparent: true, opacity: 0.3 }));
  lens.name = 'Vireo__Lamp_Lens_Red';
  root.add(lens);
  installGlass(lens.material, { THREE, kind: GLASS_KINDS.acrylic });
  root.updateMatrixWorld(true);
  const skin = createGlassSkin({ THREE, root, tier: { shards: 0 } });
  const hit = [-0.83, 0.57, 2.05];
  assert.equal(skin.paint(lens, { kind: 'lamp', point: hit, depth: 0.1 }), true);
  const crack = glassUniformsOf(lens.material).uOcCrack.value[0];
  const offCentre = Math.hypot(crack.x + 0.7, crack.y - 0.65), hitOff = Math.hypot(hit[0] + 0.7, hit[1] - 0.65);
  assert.ok(offCentre < hitOff * 0.6, `towards the cover's centre: ${offCentre.toFixed(3)} m off it, the hit ${hitOff.toFixed(3)}`);
  assert.ok(crack.x < -0.55, 'on the struck cover');
  // Half the cover's diagonal is 0.18 m: the crack reaches most of it from the centre, not a 14 cm patch at the corner.
  assert.ok(crack.w >= 0.14, `radius ${crack.w.toFixed(3)}`);
  skin.dispose();
});

test('a crushed merged lens finds its cover on its rest shape, though the crush tore the cover off its seams', () => {
  const root = Object.assign(new THREE.Group(), { name: 'Vireo' });
  const cover = cx => new THREE.PlaneGeometry(0.5, 0.2, 10, 4).toNonIndexed().translate(cx, 0.65, 2).attributes.position.array;
  const rest = new THREE.BufferGeometry();
  rest.setAttribute('position', new THREE.BufferAttribute(new Float32Array([...cover(-0.7), ...cover(0.7)]), 3));
  rest.computeVertexNormals();
  // The crumple's copy: the corner by the hit pushed in a little further per triangle, so no two of its triangles share a corner.
  const crushed = rest.clone();
  crushed.userData = { restGeometry: rest };
  const position = crushed.attributes.position;
  for (let t = 0; t < position.count / 3; t++) {
    const x = (position.getX(t * 3) + position.getX(t * 3 + 1) + position.getX(t * 3 + 2)) / 3;
    const y = (position.getY(t * 3) + position.getY(t * 3 + 1) + position.getY(t * 3 + 2)) / 3;
    if (x > -0.86 || y > 0.62) continue;
    for (let k = 0; k < 3; k++) position.setZ(t * 3 + k, position.getZ(t * 3 + k) - 0.01 * (1 + (t % 3)));
  }
  const lens = new THREE.Mesh(crushed, new THREE.MeshStandardMaterial({ name: 'Lamp_Lens_Clear', transparent: true, opacity: 0.3 }));
  lens.name = 'Vireo__Lamp_Lens_Clear';
  root.add(lens);
  installGlass(lens.material, { THREE, kind: GLASS_KINDS.acrylic });
  root.updateMatrixWorld(true);
  const skin = createGlassSkin({ THREE, root, tier: { shards: 0 } });
  assert.equal(skin.paint(lens, { kind: 'lamp', point: [-0.94, 0.56, 1.98], depth: 0.1 }), true);
  const crack = glassUniformsOf(lens.material).uOcCrack.value[0];
  // Half the cover's diagonal is 0.27 m: the crack reaches most of it, not a 13 cm patch on a torn scrap in its corner.
  assert.ok(crack.w >= 0.2, `radius ${crack.w.toFixed(3)}`);
  assert.ok(crack.x > -0.86 && crack.x < -0.55, `towards the cover's centre (${crack.x.toFixed(3)})`);
  skin.dispose();
});

// The Tolvan's stripes ran down the nose onto the grille slats and ended ragged where the hood turned down (blind review 10). They
// paint only the top surface, nothing under an overhang, and end in a straight cut a little before the surface turns down.
test('a stripe spans the tops it runs over and ends cleanly: not under the roof, not on a slat in front of the nose', () => {
  const boxes = [[1.8, 0.8, 4, 0, 0.4, 0], [1.4, 0.5, 1.6, 0, 1.05, 0], [1.2, 0.02, 0.05, 0, 0.5, 2.1]].map(([w, h, d, x, y, z]) => {
    const geometry = new THREE.BoxGeometry(w, h, d, 4, 2, 8);
    geometry.translate(x, y, z);
    return geometry;
  });
  const parts = boxes.map(geometry => ({ positions: geometry.attributes.position.array, index: geometry.index.array, matrix: null }));
  const generated = generateBoxUV1(parts);
  const laid = boxes.map((geometry, i) => {
    relayoutGeometry(THREE, geometry, generated.parts[i]);
    const part = { positions: geometry.attributes.position.array, index: geometry.index.array, matrix: null, uv1: generated.parts[i].uv1 };
    return { positions: modelPositions(part), index: part.index, uv1: part.uv1, normals: geometry.attributes.normal.array };
  });
  const index = createSurfaceIndex(laid);
  const { layers, surface } = compileLivery({ stripes: [{ color: '#00ff00', width: 0.3 }, { color: '#0000ff', width: 0.2, from: -0.5, to: 0.5 }] }, index);
  assert.ok(Math.abs(surface.at(0, 0) - 1.3) < 1e-3, 'the roof is the top over the cabin (the hood under it takes no stripe)');
  assert.ok(Math.abs(surface.at(0, 1.5) - 0.8) < 1e-3, 'the hood is the top in front of it');
  const [full, part] = layers.filter(layer => layer.type === 'stripe');
  assert.equal(full.spans.length, 1, `one span over the roof and hood, none on the slat: ${JSON.stringify(full.spans)}`);
  const [a, b] = full.spans[0];
  assert.ok(a > -2 && a < -1.9 && b < 2 && b > 1.9, `ends set back from the nose and tail: ${a.toFixed(3)}..${b.toFixed(3)}`);
  assert.deepEqual(part.spans, [[-0.5, 0.5]], 'from / to cut the span');
});

// A gash is torn along the way the bodies moved: its marks run long along the slide. Round, it read as a pale stamped disc.
test('a gash marks a long narrow patch along its slide; a scuff a round one', () => {
  const { index } = slab();
  const size = 1024;
  const spread = kind => {
    const field = createField(size);
    paintStroke(field, index, makeStroke(kind, [0.9, 0.6, -0.1], [0.9, 0.6, 0.1], [1, 0, 0], 0.2, 0.8, 5));
    const { P, U, N, count } = index;
    const ys = [], zs = [];
    for (let k = 0; k < count; k++) {
      if (N[k * 3] < 0.99) continue;
      const X = [0, 1, 2].map(c => U[k * 6 + c * 2] * size - 0.5), Y = [0, 1, 2].map(c => U[k * 6 + c * 2 + 1] * size - 0.5);
      const det = (X[1] - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (Y[1] - Y[0]);
      for (let y = Math.ceil(Math.min(...Y)); y <= Math.floor(Math.max(...Y)); y++) for (let x = Math.ceil(Math.min(...X)); x <= Math.floor(Math.max(...X)); x++) {
        const l1 = ((x - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (y - Y[0])) / det, l2 = ((X[1] - X[0]) * (y - Y[0]) - (x - X[0]) * (Y[1] - Y[0])) / det;
        if (l1 < 0 || l2 < 0 || l1 + l2 > 1) continue;
        const at = (y * size + x) * 4;
        if (!field.data[at] && !field.data[at + 1]) continue;
        ys.push(P[k * 9 + 1] * (1 - l1 - l2) + P[k * 9 + 4] * l1 + P[k * 9 + 7] * l2);
        zs.push(P[k * 9 + 2] * (1 - l1 - l2) + P[k * 9 + 5] * l1 + P[k * 9 + 8] * l2);
      }
    }
    const deviation = values => { const mean = values.reduce((sum, v) => sum + v, 0) / values.length;
      return Math.sqrt(values.reduce((sum, v) => sum + (v - mean) ** 2, 0) / values.length); };
    assert.ok(ys.length > 30, `marked texels ${ys.length}`);
    return deviation(zs) / deviation(ys);
  };
  const gash = spread(STROKE_KINDS.gash), scuff = spread(STROKE_KINDS.scuff);
  assert.ok(gash > 1.6, `a gash runs along its slide (spread along / across ${gash.toFixed(2)})`);
  assert.ok(gash > scuff * 1.3, `longer than a scuff's (${scuff.toFixed(2)})`);
});
