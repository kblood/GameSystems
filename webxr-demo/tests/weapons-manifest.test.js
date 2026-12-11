// The weapon asset manifest (extensions/weapons/manifest.js, export/weapons/manifest.json): LODs measured on the GLBs,
// anchors, frames for BladeArena and Unity, parry profiles, quality tiers with costs, and the credits file.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { MANIFEST_SCHEMA, TIERS, TIER_NAMES, FRAMES, buildManifest, validateManifest, pickLod, anchor, toFrame, parryProfile,
  quaternionToUnity, meleeSounds } from '../../extensions/weapons/manifest.js';
import { render, measureGlb, PATHS } from '../../extensions/weapons/tools/manifest.mjs';
import { buildCredits } from '../../extensions/weapons/tools/credits.mjs';
import { validateCatalog } from '../../extensions/weapons/index.js';

const json = path => JSON.parse(readFileSync(path, 'utf8'));
const catalog = json(PATHS.catalog);
const shipped = json(PATHS.manifest);
const close = (a, b, eps = 1e-9) => assert.ok(Math.abs(a - b) < eps, `${a} vs ${b}`);

test('the committed manifest is current and valid', () => {
  const { manifest, text } = render();
  assert.deepEqual(validateManifest(manifest).errors, []);
  assert.equal(readFileSync(PATHS.manifest, 'utf8').replace(/\r\n/g, '\n'), text, 'run node extensions/weapons/tools/manifest.mjs');
  assert.equal(shipped.schema, MANIFEST_SCHEMA);
  assert.equal(shipped.weapons.length, catalog.weapons.length);
});

test('catalog with parry blocks and LOD2 entries validates', () => {
  assert.deepEqual(validateCatalog(catalog).errors, []);
  const bad = structuredClone(catalog);
  bad.weapons.find(w => w.id === 'rapier').melee.parry.window = 2;
  assert.ok(validateCatalog(bad).errors.some(e => e.includes('melee.parry.window')));
});

test('every weapon ships three LODs and each coarser LOD is cheaper', () => {
  for (const w of shipped.weapons) {
    assert.deepEqual(w.lods.map(l => l.level), [0, 1, 2], `${w.id} LOD levels`);
    for (let i = 1; i < w.lods.length; i++) assert.ok(w.lods[i].triangles < w.lods[i - 1].triangles, `${w.id} LOD${i} triangles`);
    const far = w.lods[2];
    assert.equal(far.drawCalls, 1, `${w.id} LOD2 must be one draw call`);
    assert.equal(far.materials, 1, `${w.id} LOD2 must be one material`);
    assert.ok(far.triangles <= 2600, `${w.id} LOD2 ${far.triangles} triangles`);
  }
});

test('blades and the new melee props draw in one call per LOD with baked textures', () => {
  for (const id of ['dagger', 'gladius', 'short_sword', 'arming_sword', 'longsword', 'saber', 'rapier', 'falchion', 'shear', 'bat']) {
    const w = shipped.weapons.find(x => x.id === id);
    for (const lod of w.lods) {
      assert.equal(lod.drawCalls, 1, `${id} LOD${lod.level} draw calls`);
      assert.ok(lod.textures >= 2, `${id} LOD${lod.level} textures`);
    }
    assert.ok(w.lods[1].triangles <= 1400, `${id} LOD1 ~1k triangles (${w.lods[1].triangles})`);
    assert.equal(w.licence, 'CC0-1.0', `${id} licence`);
  }
});

test('the short sword is a real short sword now, not the arming sword again', () => {
  const short = shipped.weapons.find(w => w.id === 'short_sword');
  const arming = shipped.weapons.find(w => w.id === 'arming_sword');
  assert.ok(short.bounds.length < arming.bounds.length - 0.25, `${short.bounds.length} vs ${arming.bounds.length}`);
  assert.notDeepEqual(short.anchors.contact_tip.position, arming.anchors.contact_tip.position);
});

test('anchors: grip, muzzle, derived ejection port, and aliases', () => {
  const kestrel = shipped.weapons.find(w => w.id === 'kestrel');
  assert.deepEqual(anchor(kestrel, 'grip').position, kestrel.anchors.grip_primary.position);
  const ej = anchor(kestrel, 'ejection');
  assert.ok(ej, 'ejection anchor');
  assert.ok(ej.position[0] > 0, 'ejection port on the right side');
  const muzzle = anchor(kestrel, 'muzzle').position;
  assert.ok(muzzle[2] < kestrel.anchors.grip_primary.position[2], 'muzzle is forward (-Z) of the grip');
  for (const w of shipped.weapons.filter(x => x.kind === 'melee')) assert.ok(anchor(w, 'tip'), `${w.id} tip`);
});

test('frames: W1 to the blade generator frame and to Unity', () => {
  close(toFrame([0, 0, -1], 'blade-up')[1], 1);     // a blade tip (-Z) is +Y in the generator frame
  close(toFrame([0, -1, 0], 'blade-up')[0], 1);     // the edge (-Y) is +X
  assert.deepEqual(toFrame([0.1, 0.2, -0.3], 'unity'), [-0.1, 0.2, -0.3]);
  assert.deepEqual(quaternionToUnity([0.1, 0.2, 0.3, 0.9]), [0.1, -0.2, -0.3, 0.9]);
  const det = m => m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
  close(det(FRAMES['blade-up']), 1);
  close(det(FRAMES.unity), -1);
  assert.throws(() => toFrame([0, 0, 0], 'nope'));
  // the dagger's tip in the generator frame sits at BladeArena's tipY (0.40)
  const dagger = shipped.weapons.find(w => w.id === 'dagger');
  close(toFrame(dagger.anchors.contact_tip.position, 'blade-up')[1], 0.4, 0.002);
});

test('LOD selection follows the tier table', () => {
  const w = shipped.weapons.find(x => x.id === 'corvid');
  assert.equal(pickLod(w, { tier: 'HIGH', held: true }).level, 0);
  assert.equal(pickLod(w, { tier: 'MINIMAL', held: true }).level, 1);
  assert.equal(pickLod(w, { tier: 'HIGH', distance: 5 }).level, 0);
  assert.equal(pickLod(w, { tier: 'HIGH', distance: 30 }).level, 1);
  assert.equal(pickLod(w, { tier: 'HIGH', distance: 100 }).level, 2);
  assert.equal(pickLod(w, { tier: 'HIGH', distance: 500 }), null);
  assert.equal(pickLod(w, { tier: 'LOW', distance: 10 }).level, 1);
  const lod0only = { lods: [{ level: 0, file: 'a.glb' }] };
  assert.equal(pickLod(lod0only, { tier: 'HIGH', distance: 100 }).file, 'a.glb');
});

test('tiers carry settings and their measured cost, cheaper down the ladder', () => {
  assert.deepEqual(TIER_NAMES, ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']);
  for (const name of TIER_NAMES) {
    const t = shipped.tiers[name];
    assert.deepEqual(t.lod, [...TIERS[name].lod]);
    assert.ok(t.cost.heldTriangles.max > 0);
  }
  const at20 = name => shipped.tiers[name].cost.tenWeaponsAt['20m'].triangles;
  assert.ok(at20('HIGH') >= at20('MEDIUM') && at20('MEDIUM') >= at20('LOW') && at20('LOW') >= at20('MINIMAL'));
  assert.ok(shipped.tiers.MINIMAL.cost.heldTriangles.median < shipped.tiers.HIGH.cost.heldTriangles.median);
});

test('parry: explicit BladeArena profiles, derived ones for the rest', () => {
  const rapier = shipped.weapons.find(w => w.id === 'rapier');
  assert.equal(rapier.parry.derived, false);
  close(rapier.parry.window, 0.25);
  assert.equal(rapier.parry.thrustParry, 'beat');
  assert.ok(rapier.melee.duel, 'rapier keeps its duel balance');
  const derived = parryProfile({ kind: 'blade', mass: 1.1, length: 1.0, thrust: 1 });
  close(derived.window, 0.2, 1e-3); close(derived.strength, 1, 1e-3); assert.equal(derived.derived, true);
  const heavy = parryProfile({ kind: 'blunt', mass: 1.4, length: 0.6 });
  assert.ok(heavy.window < derived.window && heavy.strength > derived.strength);
  for (const w of shipped.weapons.filter(x => x.kind === 'melee')) assert.ok(w.parry.window > 0, w.id);
  assert.equal(meleeSounds({ kind: 'blunt', mass: 0.9 }).impact, 'melee-impact-blunt');
});

test('sounds: firearms name their gunshot bank and mechanism', () => {
  for (const w of shipped.weapons.filter(x => x.kind === 'firearm')) {
    assert.ok(w.sounds.bank, `${w.id} bank`);
    assert.ok(w.sounds.mechanism, `${w.id} mechanism`);
  }
});

test('credits list every asset with an allowed licence and are current', () => {
  const credits = buildCredits(catalog);
  for (const [id, a] of Object.entries(credits.assets)) assert.ok(['MIT', 'CC0-1.0', 'CC-BY-4.0'].includes(a.licence), id);
  assert.ok(existsSync(fileURLToPath(new URL('../../export/weapons/CREDITS.json', import.meta.url))));
  const shippedCredits = json(fileURLToPath(new URL('../../export/weapons/CREDITS.json', import.meta.url)));
  assert.deepEqual(shippedCredits, credits);
});

test('buildManifest skips weapons without assets and measureGlb reads a GLB', () => {
  const m = buildManifest({ catalog, glbs: {}, validation: { assets: {} } });
  assert.equal(m.weapons.length, 0);
  const stats = measureGlb(fileURLToPath(new URL('../../export/weapons/dagger.glb', import.meta.url)));
  assert.equal(stats.drawCalls, 1);
  assert.ok(stats.triangles > 5000);
});
