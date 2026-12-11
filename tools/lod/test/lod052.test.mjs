// tools/lod kit 0.5.2: regression tests for the third LOD2 review against carkit (OpenCity zoom A/B of kit 0.5.1): a dark
// slab through the Linden windscreen (backer cells kept "right behind a gap"), the Linden alloy cut to 120 triangles
// without spokes (wheels ratioScale 0.6), the Skarv rear arch open to the road (arch liners dropped), the Linden grille
// slats pruned, and shading seams about 4x carkit's (per-face corner picks across simplified-away hard edges).
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { join } from 'node:path';
import { before, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { MeshoptDecoder, MeshoptSimplifier } from 'meshoptimizer';
import { simplifyTriangles } from '../../../extensions/lod/simplify.js';
import { decide, loadHints, partsBounds, render, resolveHints, sceneParts, shadingViews, validateHints } from '../index.mjs';

before(async () => { await MeshoptSimplifier.ready; await MeshoptDecoder.ready; });

const read = async file => new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder }).read(file);
const EXPORT = fileURLToPath(new URL('../../../export/vehicles/', import.meta.url));
const PILOT = fileURLToPath(new URL('../examples/opencity-pilot/', import.meta.url));
const CARS = [['linden', 'linden_saloon'], ['skarv', 'skarv_gt']];
const tris = prim => (prim.getIndices()?.getCount() ?? prim.getAttribute('POSITION').getCount()) / 3;
const prims = doc => doc.getRoot().listNodes().filter(n => n.getMesh()).flatMap(n => n.getMesh().listPrimitives()
  .map(p => ({ node: n.getName(), material: p.getMaterial()?.getName() ?? '', triangles: tris(p) })));
const W = '/^Wheel_(FL|FR|RL|RR)(_Mesh)?$/';

// --- corner picks ---------------------------------------------------------------------------------------------------

/** A flat panel (x -2..0, normal up) meeting a strip tilted 10 degrees (x 0..1) along a ridge whose vertices are split
 * per side: the way an export splits a vertex at every hard edge, here a shallow feature line the level can smooth over. */
function shallowRidge() {
  const P = [], N = [], U = [], I = [];
  const t = Math.tan(10 * Math.PI / 180), s = Math.sin(10 * Math.PI / 180), c = Math.cos(10 * Math.PI / 180);
  const grid = (cols, xAt, normal) => {
    const base = P.length / 3;
    for (let k = 0; k <= 8; k++) for (let i = 0; i <= cols; i++) {
      const x = xAt(i);
      P.push(x, x > 0 ? x * t : 0, k * 0.5); N.push(...normal); U.push(x, k * 0.5);
    }
    const v = (i, k) => base + k * (cols + 1) + i;
    for (let k = 0; k < 8; k++) for (let i = 0; i < cols; i++) I.push(v(i, k), v(i, k + 1), v(i + 1, k), v(i + 1, k), v(i, k + 1), v(i + 1, k + 1));
  };
  grid(8, i => -2 + i * 0.25, [0, 1, 0]);
  grid(4, i => i * 0.25, [-s, c, 0]);
  return { positions: new Float32Array(P), normals: new Float32Array(N), uvs: new Float32Array(U), indices: new Uint32Array(I) };
}

test('corner picks: "smooth" gives the faces meeting at a ridge vertex one source vertex (no shading step); "face" splits it', () => {
  const g = shallowRidge();
  const ridge = v => Math.abs(g.positions[v * 3]) < 1e-6;
  const split = corners => {
    const r = simplifyTriangles(MeshoptSimplifier, { ...g, ratio: 0.3, error: 0.02, normalWeight: 0.4, uvWeight: 0.1, flags: ['Permissive'], weldPositions: 'compact', corners });
    assert.ok(r.indices.length < g.indices.length, 'simplified');
    const at = new Map();
    for (const v of r.indices) if (ridge(v)) {
      const key = `${g.positions[v * 3 + 1]},${g.positions[v * 3 + 2]}`;
      (at.get(key) ?? at.set(key, new Set()).get(key)).add(v);
    }
    assert.ok(at.size > 0, 'the ridge survives');
    return [...at.values()].filter(s => s.size > 1).length;
  };
  assert.ok(split('face') > 0, 'per-face picks split the ridge');
  assert.equal(split('smooth'), 0);
});

test('hints: simplify.corners is "smooth" by default and validated', () => {
  assert.equal(resolveHints({}).simplify.corners, 'smooth');
  assert.equal(resolveHints({ simplify: { corners: 'face' } }).simplify.corners, 'face');
  assert.ok(validateHints({ simplify: { corners: 'nearest' } }).some(p => /simplify\.corners/.test(p)));
});

// --- vehicle preset -------------------------------------------------------------------------------------------------

test('vehicle preset: LOD2 alloy keeps its spokes, the disc stays (merged with the cap), arch liners and door cards stay, body chrome floored', () => {
  const s = resolveHints(loadHints({ extends: 'vehicle' }).raw);
  const at = (names, material) => decide(s, 2, names, material);
  const wheel = ['Wheel_FL', 'Wheel_FL_Mesh'];
  const alloy = at(wheel, 'Metal_WheelAlloy');
  assert.ok(alloy.minTriangles >= 300 && alloy.ratioScale >= 1 && alloy.keepMaterials, JSON.stringify(alloy));
  assert.ok(at(wheel, 'Trim_GlossBlack').keepMaterials);
  const disc = at(wheel, 'Metal_BrakeRotor');
  assert.ok(!(disc.dropFromLevel <= 2) && disc.minTriangles > 0 && disc.keepMaterials === false, JSON.stringify(disc));
  assert.equal(at(wheel, 'Chrome_Bright').keepMaterials, false, 'the cap chrome takes the disc in (no extra draw)');
  assert.equal(at(['Steer_FL_Mesh'], 'Metal_BrakeRotor').dropFromLevel, 2, 'other discs still drop');
  const liner = at(['ArchLiners_Mesh'], 'Cavity_Black');
  assert.ok(!(liner.dropFromLevel <= 2) && liner.minTriangles > 0, JSON.stringify(liner));
  assert.ok(!(at(['Door_RL_Mesh'], 'Interior_Trim').dropFromLevel <= 2), 'door cards stay');
  assert.equal(at(['Interior_Mesh'], 'Interior_Trim').dropFromLevel, 2, 'the cabin still goes');
  assert.ok(at(['Body', 'Body_Mesh'], 'Chrome_Bright').minTriangles >= 160);
});

// --- the pilot cars (export/vehicles/lod-kit and the pilot reports) --------------------------------------------------

test('pilot LOD2: no backer is seen through the glass from the front, the chase cameras or the sides', async () => {
  for (const [, name] of CARS) {
    const lod0 = sceneParts(await read(join(EXPORT, `${name}.glb`)), { hidden: n => /^(CargoVolume|__)/.test(n) });
    const level = sceneParts(await read(join(EXPORT, 'lod-kit', `${name}_lod2.glb`)));
    const backer = level.filter(p => /^Backer/.test(p.name)), glass = level.filter(p => p.blend), solid = level.filter(p => !p.blend && !/^Backer/.test(p.name));
    assert.ok(backer.length && glass.length, name);
    const views = shadingViews(partsBounds(lod0), {}).filter(v => v.name !== 'top');
    const S = 384;
    for (const view of views) {
      const depth = parts => render(parts, view, S, { shade: false, depth: true }).depth;
      const b = depth(backer), g = depth(glass), o = depth(solid), ref = depth(lod0.filter(p => !p.blend));
      let seen = 0;
      for (let i = 0; i < b.length; i++) if (b[i] > -Infinity && b[i] > o[i] + 0.002 && g[i] > b[i] && b[i] > ref[i] + 0.04) seen++;
      // 0.5.1: 37-1,041 pixels a view on the Linden (the slab at roof height); the kit allows 2 a cell at 512 px, so a few
      // stray pixels deep behind a lamp lens may remain
      assert.ok(seen <= 16, `${name} ${view.name}: ${seen} backer pixels through the glass`);
    }
    // the 0.5.1 slab sat at roof height behind the windscreen: every box now stays below the glass
    const top = Math.max(...backer.flatMap(p => [...p.positions].filter((_, i) => i % 3 === 1)));
    assert.ok(top < 1.0, `${name}: backer up to y ${top.toFixed(3)}`);
  }
});

test('pilot LOD2: alloys keep their spokes, the Skarv keeps its arch liners, the Linden its grille slats', async () => {
  for (const [, name] of CARS) {
    const p = prims(await read(join(EXPORT, 'lod-kit', `${name}_lod2.glb`)));
    const alloys = p.filter(q => /^Wheel_(FL|FR|RL|RR)/.test(q.node) && /Alloy/.test(q.material));
    assert.equal(alloys.length, 4, name);
    for (const a of alloys) assert.ok(a.triangles >= 300, `${name} ${a.node}: ${a.triangles}`);
  }
  const skarv = prims(await read(join(EXPORT, 'lod-kit', 'skarv_gt_lod2.glb')));
  assert.ok(skarv.some(q => /^ArchLiners/.test(q.node) && q.triangles >= 96), JSON.stringify(skarv.filter(q => /Arch/.test(q.node))));
  const linden = prims(await read(join(EXPORT, 'lod-kit', 'linden_saloon_lod2.glb')));
  const chrome = linden.find(q => q.node === 'Body_Mesh' && /^Chrome/.test(q.material));
  assert.ok(chrome && chrome.triangles >= 160, JSON.stringify(chrome));
  // the slats themselves: chrome in the grille opening at the nose
  const parts = sceneParts(await read(join(EXPORT, 'lod-kit', 'linden_saloon_lod2.glb'))).filter(q => q.name === 'Body_Mesh' && /^Chrome/.test(q.material ?? ''));
  const nose = parts.flatMap(q => { const out = []; for (let i = 0; i < q.positions.length; i += 3) if (q.positions[i + 2] > 2.4 && Math.abs(q.positions[i]) < 0.6) out.push(q.positions[i + 1]); return out; });
  assert.ok(new Set(nose.map(y => y.toFixed(2))).size >= 8, `grille slat heights: ${[...new Set(nose.map(y => y.toFixed(2)))].join(' ')}`);
});

test('pilot reports: LOD2 seams below 0.5.1 (0.52 / 0.48 %), no see-through, and under carkit on triangles, bytes and draws', async () => {
  for (const [folder, name] of CARS) {
    const kit = JSON.parse(await readFile(join(PILOT, folder, `${name}.kit.lod-report.json`), 'utf8'));
    const carkit = JSON.parse(await readFile(join(PILOT, folder, `${name}.carkit.lod-report.json`), 'utf8'));
    const k = kit.levels[2], c = carkit.levels[2];
    assert.ok(k.shadingDiff.seamPct < 0.46, `${name}: ${JSON.stringify(k.shadingDiff)}`);
    for (const v of Object.values(k.seeThrough)) assert.ok(v.pct < 0.1, `${name}: ${JSON.stringify(k.seeThrough)}`);
    assert.ok(!kit.warnings.some(w => w.kind === 'seeThrough' || w.kind === 'hints'), `${name}: ${JSON.stringify(kit.warnings)}`);
    assert.ok(k.triangles < c.triangles && k.bytes < c.bytes && k.primitives < c.primitives,
      `${name}: kit ${k.triangles} / ${k.bytes} / ${k.primitives} vs carkit ${c.triangles} / ${c.bytes} / ${c.primitives}`);
  }
});
