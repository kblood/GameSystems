// far-field kit: massing from building descriptors, the region fill, the terrain ring, tier batching within the draw
// budget, and the tile hand-off flags of the runtime.
import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import {
  FAR_TIERS, MACRO_CELL, boxVolumes, createFarField, deckAlong, descriptorVolumes, fillRegion, groupByCell, hillField, lightsAlong, mass, planBatches,
  ringGrid, shadeRing, shoreline, tierMasses, farFogFactor, installFarFog, setFarFog,
} from '../../extensions/far-field/index.js';
import { buildSite } from '../../extensions/buildings/index.js';

const square = (cx, cz, r) => [[cx - r, cz - r], [cx + r, cz - r], [cx + r, cz + r], [cx - r, cz + r]];

test('a real-size descriptor becomes oriented volumes inside its lot, with its facade numbers', () => {
  for (const yaw of [0, Math.PI / 2, 0.4]) {
    const site = buildSite({ archetype: 'tower-real', id: `t${yaw}`, lot: { x: 100, y: 0.16, z: -40, yaw }, seed: 7 });
    assert.ok(site.facade?.faces?.length, 'the tower has a facade spec');
    const volumes = descriptorVolumes(site, { inset: 0.3 });
    assert.ok(volumes.length >= 1);
    const top = Math.max(...site.boxes.map(b => b.at[1] + b.size[1] / 2));
    const tallest = Math.max(...volumes.map(v => v.y1));
    assert.ok(tallest > top - 6 && tallest <= top + 0.01, `the far tower is as tall as the tower (${tallest} / ${top})`);
    for (const v of volumes) {
      assert.ok(v.facade && v.facade.layer !== undefined, 'facade spec');
      assert.ok(Math.abs(Math.sin(2 * (v.yaw - yaw))) < 2e-3 || v.kind === 'gable', `box follows the lot (${v.yaw} vs ${yaw})`);
      // Corners inside the site's footprint.
      const { min, max } = site.bounds;
      for (const [u, w] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) {
        const lx = u * v.width / 2, lz = w * v.depth / 2;
        const x = v.x + lx * Math.cos(v.yaw) + lz * Math.sin(v.yaw), z = v.z - lx * Math.sin(v.yaw) + lz * Math.cos(v.yaw);
        assert.ok(x >= min[0] - 0.05 && x <= max[0] + 0.05 && z >= min[1] - 0.05 && z <= max[1] + 0.05, `corner ${x}, ${z} in the lot`);
      }
    }
  }
  const house = buildSite({ archetype: 'house-real', id: 'h', lot: { x: 0, y: 0.16, z: 0, yaw: 0 }, seed: 3, options: { vegetation: false } });
  const parts = descriptorVolumes(house, { inset: 0.3 });
  if (['gable', 'hip', 'pitched'].includes(house.facade?.roof?.kind)) assert.ok(parts.some(p => p.kind === 'gable'), 'a pitched roof');
});

test('boxVolumes and mass: the solid shell of a site without a facade spec, shrunk by the inset', () => {
  const boxes = [
    { at: [0, 3, 0], size: [20, 6, 0.3], solid: true }, { at: [0, 3, 10], size: [20, 6, 0.3], solid: true },
    { at: [-10, 3, 5], size: [0.3, 6, 10], solid: true }, { at: [10, 3, 5], size: [0.3, 6, 10], solid: true },
    { at: [0, 0.05, 5], size: [20, 0.1, 10], solid: true }, { at: [0, 4, 5], size: [1, 1, 1], solid: false },
  ];
  const [m] = boxVolumes(boxes, { inset: 0.3 });
  assert.ok(Math.abs(m.width - 19.7) < 1e-9 && Math.abs(m.depth - 9.7) < 1e-9 && Math.abs(m.y1 - 5.7) < 1e-9, JSON.stringify(m));
  assert.equal(mass({ x: 0, z: 0, y0: 0, y1: 1, width: 0.6, depth: 4 }, 0.3).width, 0.5, 'never thinner than half a metre');
});

test('fillRegion: buildings by profile inside their zone, none where blocked, standing on the ground', () => {
  const zones = [{ id: 'cbd', poly: square(0, 0, 600), profile: 'cbd' }, { id: 'sub', poly: square(2000, 0, 600), profile: 'suburb' }];
  const blocked = (x, z) => Math.hypot(x, z) < 200;
  const ground = (x, z) => 10 + x * 0.001;
  const { masses, lights } = fillRegion(zones, { seed: 4, blocked, ground });
  const cbd = masses.filter(m => Math.abs(m.x) < 700 && m.kind !== 'gable');
  const sub = masses.filter(m => m.x > 1300);
  assert.ok(cbd.length > 50 && sub.length > 100);
  assert.ok(cbd.some(m => m.y1 - m.y0 > 80), 'towers downtown');
  assert.ok(sub.filter(m => m.kind === 'gable').length > 40, 'pitched roofs in the suburb');
  assert.ok(Math.max(...sub.filter(m => m.kind === 'box').map(m => m.y1 - m.y0)) < 16, 'low-rise suburb');
  for (const m of masses) {
    if (m.kind === 'box') {
      assert.ok(!blocked(m.x, m.z), 'nothing where blocked');
      assert.ok(Math.abs(m.y0 - (ground(m.x, m.z) - 1)) < 1e-9 || m.type === 'podium', 'sunk a metre into the ground');
    }
  }
  assert.ok(lights.length > 300 && lights.length % 3 === 0);
  const line = lightsAlong([[0, 0], [1000, 0]], { spacing: 50, offset: 10, height: 9, ground: () => 3 });
  assert.equal(line.length / 3, 40);
  assert.equal(line[1], 12);
  // Same seed, same region.
  assert.deepEqual(fillRegion(zones, { seed: 4, blocked, ground }).masses.slice(0, 20), masses.slice(0, 20));
});

test('ringGrid and shadeRing: the ring meets the ground plane, the sea floor keeps its depth, normals point up', () => {
  const grid = ringGrid({ inner: 700, outer: 16000, rings: 40, segments: 128 });
  const hills = hillField([{ at: [-6000, -4000], radius: 2500, height: 420 }]);
  const height = (x, z) => (x > 2000 ? -8 : 2 + hills(x, z));
  const t = shadeRing(grid, { height, cover: () => [0.3, 0.3, 0.2], edgeHeight: 0.1, blend: 400 });
  for (let s = 0; s < grid.segments; s++) {
    const i = s, x = t.positions[i * 3];
    if (x > 2000) continue;
    assert.ok(Math.abs(t.positions[i * 3 + 1] - 0.1) < 1e-6, 'inner edge at the ground plane');
    assert.ok(Math.max(Math.abs(t.positions[i * 3]), Math.abs(t.positions[i * 3 + 2])) - 700 < 1e-3, 'inner edge is the square');
  }
  for (let i = 0; i < t.water.length; i++) if (t.water[i]) assert.equal(t.positions[i * 3 + 1], -8);
  const peak = Math.max(...Array.from({ length: t.water.length }, (_, i) => t.positions[i * 3 + 1]));
  assert.ok(peak > 250, `a hill on the horizon (${peak})`);
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.BufferAttribute(t.positions, 3));
  geometry.setIndex(new THREE.BufferAttribute(t.index, 1));
  geometry.computeVertexNormals();
  const n = geometry.attributes.normal;
  let up = 0;
  for (let i = 0; i < n.count; i++) if (n.getY(i) > 0.5) up++;
  assert.ok(up / n.count > 0.98, 'the land faces the sky');
});

test('deckAlong: a causeway deck over the water only, along the road, kept by every tier', () => {
  const line = [[0, 0], [1000, 0], [1000, 600]];
  const wet = (x, z) => x > 200 && x < 1100 && z < 400;
  const decks = deckAlong(line, { keep: wet, y0: -1, y1: 3 });
  assert.ok(decks.length > 5 && decks.every(m => m.type === 'deck' && m.y0 === -1 && m.y1 === 3 && m.depth === 26), 'deck boxes');
  // Along x the pieces are unturned, along z a quarter turn (three.js: local +x to (cos yaw, -sin yaw)).
  assert.ok(decks.filter(m => m.z === 0).every(m => Math.abs(m.yaw) < 1e-9));
  assert.ok(decks.filter(m => m.x === 1000).every(m => Math.abs(Math.abs(m.yaw) - Math.PI / 2) < 1e-9));
  assert.ok(!decks.some(m => m.x < 150), 'none on dry land');
  for (const settings of Object.values(FAR_TIERS)) assert.equal(tierMasses(decks, settings).length, decks.length);
});

test('shoreline: the height crosses the sea surface where the water really ends', () => {
  const wet = (x, z) => x + 0.3 * z > 700;
  const height = shoreline(wet, (x, z) => (wet(x, z) ? -9 : 4), { level: -2 });
  // Two ring vertices either side of the shore: the straight line between them meets the sea surface on the shore.
  for (const [a, b] of [[[660, 10], [730, 40]], [[690, -50], [720, -30]], [[620, 200], [700, 10]]]) {
    const ha = height(...a), hb = height(...b);
    assert.ok(ha > -2 && hb < -2, `${ha} ${hb}`);
    const t = (ha + 2) / (ha - hb);
    const x = a[0] + (b[0] - a[0]) * t, z = a[1] + (b[1] - a[1]) * t;
    assert.ok(Math.abs(x + 0.3 * z - 700) < 4, `crossing ${x.toFixed(1)}, ${z.toFixed(1)}`);
  }
  assert.equal(height(0, 0), 4, 'inland keeps its height');
  assert.equal(height(2000, 0), -9, 'open water keeps its depth');
});

test('tiers: city masses by 768 m cell, sparse region cells merged, draws within budget', () => {
  const masses = [];
  for (let i = 0; i < 400; i++) masses.push(mass({ x: -600 + (i % 20) * 60, z: -600 + Math.floor(i / 20) * 60, y0: 0, y1: 20 + i % 30, width: 20, depth: 20, group: 'city', tile: i % 9 }));
  const zones = [{ id: 'a', poly: square(-4000, -3000, 1500), profile: 'cbd' }, { id: 'b', poly: square(5000, 2000, 2500), profile: 'suburb' },
    { id: 'c', poly: square(0, -8000, 900), profile: 'village' }];
  masses.push(...fillRegion(zones, { seed: 2 }).masses);
  for (const [name, settings] of Object.entries(FAR_TIERS)) {
    const batches = planBatches(tierMasses(masses, settings), settings);
    const draws = batches.length + 1 + (settings.sea ? 1 : 0) + (settings.lights ? 1 : 0);
    assert.ok(draws <= settings.maxDraws, `${name}: ${draws} draws`);
    if (settings.city === MACRO_CELL) {
      const cells = groupByCell(masses.filter(m => m.group === 'city'), MACRO_CELL);
      assert.equal(batches.filter(b => b.key.startsWith('city:')).length, cells.size, `${name}: one batch per 768 m cell`);
    }
  }
  assert.equal(planBatches(tierMasses(masses, FAR_TIERS.MINIMAL), FAR_TIERS.MINIMAL).length, 1, 'MINIMAL draws one batch');
});

test('createFarField: tile hand-off flags, tier rebuilds, the sea at its level, disposal', () => {
  const scene = new THREE.Scene();
  const far = createFarField({ THREE, parent: scene, tier: 'HIGH', seaLevel: -2 });
  const masses = [];
  for (let i = 0; i < 60; i++) masses.push(mass({ x: (i % 10) * 40, z: Math.floor(i / 10) * 40, y0: 0, y1: 30, width: 20, depth: 20, group: 'city', tile: `t${i % 4}` }));
  masses.push(mass({ x: 3000, z: 0, y0: 0, y1: 50, width: 20, depth: 20, group: 'region' }));
  const grid = ringGrid({ inner: 500, outer: 8000, rings: 12, segments: 32 });
  const terrain = shadeRing(grid, { height: x => (x > 1000 ? -6 : 3), cover: () => [0.3, 0.3, 0.2] });
  far.setContent({ masses, lights: new Float32Array([0, 6, 0, 100, 6, 0]), terrain });
  let stats = far.stats();
  assert.ok(stats.meshes <= FAR_TIERS.HIGH.maxDraws && stats.lights === 2);
  const sea = far.root.children.find(c => c.name === 'Far sea');
  assert.ok(sea && Array.from({ length: sea.geometry.attributes.position.count }, (_, i) => sea.geometry.attributes.position.getY(i)).every(y => y === -2));
  const flags = () => far.root.children.flatMap(m => (m.userData.farTiles ? m.userData.farTiles.tiles.map((t, i) => [t, m.userData.farTiles.groups[i]]) : []));
  assert.ok(far.setNearTiles(new Set(['t1', 't2'])) > 0);
  for (const [tile, flag] of flags()) assert.equal(flag, tile === 't1' || tile === 't2' ? 2 : 0);
  assert.equal(far.setNearTiles(new Set(['t1', 't2'])), 0, 'unchanged: no upload');
  far.setTier('MINIMAL');
  for (const [tile, flag] of flags()) assert.equal(flag, tile === 't1' || tile === 't2' ? 2 : 0, 'kept across a rebuild');
  stats = far.stats();
  assert.ok(stats.meshes <= FAR_TIERS.MINIMAL.maxDraws, JSON.stringify(stats));
  assert.ok(!far.root.children.some(c => c.name === 'Far sea'), 'MINIMAL paints the sea into the land');
  const fog = new THREE.Fog('#fff', 0, 750);
  far.update({ fog, clearFar: 1500, dark: 1 });
  assert.equal(far.uniforms.farAerial.value.x, FAR_TIERS.MINIMAL.aerial * 0.5, 'the haze closes in with the fog');
  far.dispose();
  assert.equal(scene.children.length, 0);
});

test('far fog: the near scene hazes like the far field on a clear day and keeps the fog wall in a fog bank', () => {
  const fog = new THREE.Fog(0xffffff, 0, 1);
  setFarFog(fog, { haze: 2400, wall: 214, weight: 0 });
  for (const d of [100, 1200, 3000]) assert.ok(Math.abs(farFogFactor(fog, d) - (1 - Math.exp(-d / 2400))) < 1e-9, `clear at ${d} m`);
  setFarFog(fog, { haze: 2400, wall: 214, weight: 0.5 });
  const half = farFogFactor(fog, 150);
  assert.ok(half > 1 - Math.exp(-150 / 2400) && half < 1, 'a fog bank thickens it');
  setFarFog(fog, { haze: 2400, wall: 214, weight: 1, near: 90 });
  assert.deepEqual([fog.near, fog.far], [90, 214], 'a full fog bank is the plain linear fog');
  assert.equal(farFogFactor(fog, 214), 1);
  const chunk = THREE.ShaderChunk.fog_fragment;
  assert.equal(installFarFog(THREE), true);
  assert.equal(installFarFog(THREE), false, 'idempotent');
  assert.match(THREE.ShaderChunk.fog_fragment, /fogNear < 0\.0/);
  THREE.ShaderChunk.fog_fragment = chunk;
});
