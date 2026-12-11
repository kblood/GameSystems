// Character realism tiers (GameSystems extensions/character-cc/realism.js): tier presets, the deterministic detail texture,
// per-character skin variation and the shader patches' anchors against three r170's chunks. No GLB, no browser: the
// GLSL itself is compiled by the look-dev lab (scripts/character-lookdev-shots.mjs) through gpu-run.
import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import {
  qualityFor, CHARACTER_TIERS, CHARACTER_QUALITY, TIER_FEATURES, REALISM_PARAMS, tierLevel, skinVariation, makeSkinDetailData,
  realismSkin, realismHair, realismEye, realismLashes, setSkinVariation, hairCrown, upgradeRealism, CURLY_HAIR,
} from '../src/vendor/extensions/character-cc/index.js';
import { skinMasks, SKIN_MASKS, rasterise, dilate, encodePNG } from '../../extensions/character-cc/tools/bake_skin_maps.mjs';
import { inflateSync } from 'node:zlib';
import { readFileSync, existsSync } from 'node:fs';

const physicalShader = () => ({ uniforms: {}, defines: { STANDARD: '' }, vertexShader: THREE.ShaderLib.physical.vertexShader,
  fragmentShader: THREE.ShaderLib.physical.fragmentShader });
const resolveIncludes = s => s.replace(/^[ \t]*#include +<([\w\d./]+)>/gm, (m, name) => resolveIncludes(THREE.ShaderChunk[name] ?? `// missing ${name}`));

test('tiers: one setting picks the realism tier, the legacy presets keep their meaning', () => {
  assert.deepEqual(CHARACTER_TIERS, ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']);
  for (const tier of CHARACTER_TIERS) assert.ok(CHARACTER_QUALITY.includes(tier));
  assert.equal(tierLevel('HIGH'), 3); assert.equal(tierLevel('MINIMAL'), 0); assert.equal(tierLevel('low'), null);
  assert.equal(qualityFor('HIGH', 'npc').realism, 'HIGH');
  assert.equal(qualityFor('HIGH', 'npc').morphs, 'baked', 'tiers keep the per-kind morph defaults');
  assert.equal(qualityFor('LOW', 'npc').castShadows, false);
  assert.equal(qualityFor('LOW', 'npc').receiveShadows, true);
  assert.equal(qualityFor('MINIMAL', 'npc').realism, null);
  assert.equal(qualityFor('MINIMAL', 'npc').skinUpgrade, false);
  assert.equal(qualityFor('low', 'npc').realism, null);
  assert.equal(qualityFor('low', 'npc').skinUpgrade, false);
  assert.equal(qualityFor({}, 'player').realism, null, 'no tier: the old defaults');
  assert.equal(qualityFor({ tier: 'LOW', player: { tier: 'HIGH' } }, 'player').realism, 'HIGH');
  assert.equal(qualityFor({ tier: 'LOW', player: { tier: 'HIGH' } }, 'npc').realism, 'LOW');
  assert.equal(qualityFor('MEDIUM', 'npc', { castShadows: false }).castShadows, false, 'overrides win');
  assert.equal(qualityFor('LOW', 'npc', 'HIGH').realism, 'HIGH', 'a per-character tier string overrides');
  assert.equal(TIER_FEATURES.HIGH.hairCollision, true);
});

test('skin detail texture: deterministic, full range, every channel used', () => {
  const a = makeSkinDetailData(64, 3), b = makeSkinDetailData(64, 3), c = makeSkinDetailData(64, 4);
  assert.deepEqual(a.data, b.data);
  assert.notDeepEqual(a.data, c.data);
  for (let k = 0; k < 4; k++) {
    let min = 255, max = 0;
    for (let i = k; i < a.data.length; i += 4) { min = Math.min(min, a.data[i]); max = Math.max(max, a.data[i]); }
    assert.ok(max - min > 60, `channel ${k} spans ${min}..${max}`);
  }
});

test('skin variation: seeded, in range, fair skin freckles more often than deep skin', () => {
  assert.deepEqual(skinVariation('#ecc3a8', {}, 5), skinVariation('#ecc3a8', {}, 5));
  let fair = 0, deep = 0;
  for (let s = 0; s < 400; s++) {
    const f = skinVariation('#ecc3a8', {}, s), d = skinVariation('#3b2519', {}, s);
    for (const v of [f, d]) for (const key of ['redness', 'freckles', 'age', 'oil', 'seed']) assert.ok(v[key] >= 0 && v[key] <= 1, `${key} ${v[key]}`);
    fair += f.freckles > 0.2; deep += d.freckles > 0.2;
  }
  assert.ok(fair > deep * 3, `freckled: fair ${fair}, deep ${deep}`);
  assert.equal(skinVariation('#c99a80', { freckles: 0.9 }).freckles, 0.9);
});

test('shader patches apply to three r170 chunks, one program key per kind and tier', () => {
  const keys = new Set();
  for (const tier of ['LOW', 'MEDIUM', 'HIGH']) {
    const skin = realismSkin(new THREE.MeshStandardMaterial({ name: 'Skin' }), { tier });
    const shader = physicalShader();
    skin.onBeforeCompile(shader);
    const f = resolveIncludes(shader.fragmentShader);
    assert.equal((f.match(/void RE_Direct_Physical\(/g) || []).length, 1);
    assert.ok(f.includes('rzSmoothN = nonPerturbedNormal'));
    assert.equal(shader.defines.RZ_LEVEL, tierLevel(tier));
    assert.ok(skin.aoMap, 'the skin maps are the occlusion map');
    keys.add(skin.customProgramCacheKey());
    const hair = realismHair(new THREE.MeshStandardMaterial({ name: 'Hair_short02' }), null, { tier });
    const hs = physicalShader();
    hair.onBeforeCompile(hs);
    assert.ok(hs.vertexShader.includes('vRzStrand'));
    keys.add(hair.customProgramCacheKey());
  }
  assert.equal(keys.size, 6);
  const eye = realismEye(new THREE.MeshStandardMaterial({ name: 'Eye' }), { tier: 'HIGH' }), es = physicalShader();
  eye.onBeforeCompile(es);
  assert.ok(es.fragmentShader.includes('rzEye'));
  const lash = realismLashes(new THREE.MeshStandardMaterial({ name: 'Eyelash' }), { tier: 'LOW' }), ls = physicalShader();
  lash.onBeforeCompile(ls);
  assert.ok(ls.fragmentShader.includes('rzLash'));
  const untouched = new THREE.MeshStandardMaterial({ name: 'Skin' });
  assert.equal(upgradeRealism(untouched, { role: 'skin', tier: 'MINIMAL' }), untouched);
  assert.equal(untouched.aoMap, null, 'MINIMAL leaves the glTF material alone');
});

test('a chained hair patch keeps the previous upgrade and its program key', () => {
  const m = new THREE.MeshStandardMaterial({ name: 'Hair_long01' });
  let previous = 0;
  m.onBeforeCompile = () => { previous++; };
  m.customProgramCacheKey = () => 'ccHair1';
  realismHair(m, null, { tier: 'MEDIUM', rootTip: false });
  m.onBeforeCompile(physicalShader());
  assert.equal(previous, 1);
  assert.match(m.customProgramCacheKey(), /^ccHair1\|rzHair2/);
});

test('coily hair gets a dim broad sheen instead of the band, with the same program', () => {
  const straight = realismHair(new THREE.MeshStandardMaterial({ name: 'Hair_short02' }), null, { tier: 'HIGH' });
  const afro = realismHair(new THREE.MeshStandardMaterial({ name: 'Hair_afro01' }), null, { tier: 'HIGH' });
  const A = m => m.userData.pluginUniforms.rzHairA.value;
  assert.equal(straight.userData.rzCurly, false);
  assert.equal(afro.userData.rzCurly, true);
  assert.ok(A(afro).x < A(straight).x && A(afro).y < A(straight).y, 'weaker, broader primary lobe');
  assert.equal(afro.customProgramCacheKey(), straight.customProgramCacheKey());
  for (const name of ['Hair_curly02', 'Hair_locs01', 'Hair_dreadlocks']) assert.match(name, CURLY_HAIR);
  for (const name of ['Hair_long01', 'Hair_bob02', 'Hair_ponytail01', 'Hair_braid01']) assert.doesNotMatch(name, CURLY_HAIR);
  const hs = physicalShader();
  afro.onBeforeCompile(hs);
  assert.match(hs.fragmentShader, /textureLod\( map, vMapUv, 16\.0 \)/);
  assert.ok(hs.uniforms.rzHairC, 'strand contrast uniform bound');
});

test('skin variation uniforms follow the tint (melanin) and per-character values', () => {
  const fair = realismSkin(new THREE.MeshStandardMaterial({ color: new THREE.Color('#ecc3a8') }), { tier: 'MEDIUM' });
  const deep = realismSkin(new THREE.MeshStandardMaterial({ color: new THREE.Color('#3b2519') }), { tier: 'MEDIUM' });
  assert.ok(fair.userData.pluginUniforms.rzSkin2.value.x < 0.2);
  assert.ok(deep.userData.pluginUniforms.rzSkin2.value.x > 0.9);
  assert.ok(setSkinVariation(fair, { freckles: 0.8 }));
  assert.equal(fair.userData.pluginUniforms.rzSkin.value.y, 0.8);
  assert.equal(REALISM_PARAMS.skin.specularF0, fair.userData.pluginUniforms.rzSpec.value.x);
});

test('hair crown: top centre of the hair, slightly behind the middle', () => {
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute([0, 1.66, 0.1, 0, 1.6, -0.1, 0.08, 1.5, 0, 0, 1.5, 0.12], 3));
  const crown = hairCrown(g);
  assert.ok(Math.abs(crown.y - 1.648) < 1e-6);
  assert.ok(crown.z < 0.01 && crown.z > -0.05, `z ${crown.z}`);
});

test('bake tooling: masks land on the measured landmarks, rasterise covers the triangle, PNG round-trips', () => {
  const P = new Float32Array([0.047, 1.522, 0.12, 0, 1.0, 0, 0, 1.517, 0.158]), N = new Float32Array([0, 0, 1, 0, 0, 1, 0, 0, 1]);
  const { red, oil } = skinMasks(P, N);
  assert.ok(red[0] > 0.85, 'cheek centre is red');
  assert.equal(red[1], 0, 'the belly is not');
  assert.ok(oil[2] > 0.95, 'nose tip is oily');
  assert.ok(SKIN_MASKS.every(m => m.r.every(r => r > 0) && m.w > 0 && m.w <= 1));
  const S = 16, uv = new Float32Array([0.1, 0.1, 0.9, 0.1, 0.1, 0.9]), { out: [ch], covered } = rasterise(uv, new Uint32Array([0, 1, 2]), [new Float32Array([1, 1, 1])], S);
  const count = covered.reduce((a, b) => a + b, 0);
  assert.ok(count > 70 && count < 110, `${count} texels`);
  dilate([ch], covered, S, 2);
  assert.ok(covered.reduce((a, b) => a + b, 0) > count);
  const png = encodePNG(2, 1, 4, new Uint8Array([1, 2, 3, 4, 250, 6, 7, 8]));
  const idat = png.indexOf('IDAT'), length = png.readUInt32BE(idat - 4), raw = inflateSync(png.subarray(idat + 4, idat + 4 + length));
  assert.deepEqual([...raw], [1, 1, 2, 3, 4, 249, 4, 4, 4]);
});

test('the committed skin maps are 1024² RGBA PNG (when present)', { skip: !existsSync(new URL('../../extensions/character-cc/data/skin_maps.png', import.meta.url)) }, () => {
  const png = readFileSync(new URL('../../extensions/character-cc/data/skin_maps.png', import.meta.url));
  assert.equal(png.readUInt32BE(16), 1024); assert.equal(png.readUInt32BE(20), 1024); assert.equal(png[25], 6);
});

test('data/realism.json is the generated engine-neutral copy (tools/export_engine_maps.mjs; rerun it after a change)', async () => {
  const { realismJSON } = await import('../../extensions/character-cc/tools/export_engine_maps.mjs');
  const doc = JSON.parse(readFileSync(new URL('../../extensions/character-cc/data/realism.json', import.meta.url), 'utf8'));
  assert.deepEqual(doc, JSON.parse(JSON.stringify(realismJSON())));
  assert.deepEqual(doc.params, JSON.parse(JSON.stringify(REALISM_PARAMS)));
  for (const [tier, features] of Object.entries(TIER_FEATURES)) {
    const { level, ...rest } = doc.tiers[tier];
    assert.equal(level, tierLevel(tier));
    assert.deepEqual(rest, JSON.parse(JSON.stringify(features)));
  }
});

test('fabric: garment ids map to fabrics, the patch chains after the tint-mask upgrade, weaves tile', async () => {
  const { realismFabric, GARMENT_FABRIC, FABRICS, weaveHeight } = await import('../src/vendor/extensions/character-cc/index.js');
  for (const fabric of Object.values(GARMENT_FABRIC)) assert.ok(FABRICS[fabric], fabric);
  const m = new THREE.MeshStandardMaterial({ name: 'Cloth_jeans' });
  m.onBeforeCompile = shader => { shader.fragmentShader = `uniform float ccMaskMark;\n${shader.fragmentShader}`; };
  m.customProgramCacheKey = () => 'ccClothMask';
  realismFabric(m, { tier: 'MEDIUM' });
  assert.equal(m.userData.rzFabric, FABRICS.denim);
  const shader = physicalShader();
  m.onBeforeCompile(shader);
  assert.ok(shader.fragmentShader.includes('ccMaskMark') && shader.fragmentShader.includes('rzCotangent'));
  assert.equal(m.customProgramCacheKey(), 'ccClothMask|rzFabric2');
  for (const weave of ['twill', 'plain', 'knit', 'fleece', 'leather']) {
    const N = 32, h = weaveHeight(weave, N);
    let edge = 0, inner = 0;
    for (let y = 0; y < N; y++) { edge += Math.abs(h[y * N] - h[y * N + N - 1]); inner += Math.abs(h[y * N + 1] - h[y * N]); }
    assert.ok(edge < inner * 3 + 1, `${weave} wraps (${edge.toFixed(2)} vs ${inner.toFixed(2)})`);
  }
});

test('distance LOD numbers: higher tiers keep face detail and shadows further out; legacy presets never hide', () => {
  const order = ['MINIMAL', 'LOW', 'MEDIUM', 'HIGH'].map(t => qualityFor(t, 'npc'));
  for (let i = 1; i < order.length; i++) {
    assert.ok(order[i].faceDetailDistance > order[i - 1].faceDetailDistance);
    assert.ok(order[i].shadowDistance >= order[i - 1].shadowDistance);
  }
  assert.equal(qualityFor('low', 'npc').faceDetailDistance, undefined);
  assert.equal(qualityFor('high', 'player').shadowDistance, undefined);
});

test('engine export: seamless tiles, OpenGL normal maps with unit length, HDRP detail packing', async () => {
  const { skinDetailImages, weaveImage } = await import('../../extensions/character-cc/tools/export_engine_maps.mjs');
  const skin = skinDetailImages(64), N = 64;
  for (let i = 0; i < N * N; i += 97) {
    const [r, g, b] = skin.normal.subarray(i * 3, i * 3 + 3), v = [r, g, b].map(c => c / 127.5 - 1);
    assert.ok(Math.abs(Math.hypot(...v) - 1) < 0.03, `normal ${i} length ${Math.hypot(...v)}`);
    assert.equal(skin.hdrp[i * 4 + 3], r); assert.equal(skin.hdrp[i * 4 + 1], g); assert.equal(skin.hdrp[i * 4 + 2], 128);
    assert.ok(b >= 128, "z points out");
  }
  const w = weaveImage('twill', 32);
  assert.equal(w.length, 32 * 32 * 4);
});
