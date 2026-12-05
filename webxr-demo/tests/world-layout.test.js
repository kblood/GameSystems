import test from 'node:test';
import assert from 'node:assert/strict';
import {
  SCHEMA, migrate, compileLayout, createGrid, createFloatingOrigin, tileSeed, hashParts, contentHash, stableStringify,
  sectionCoverage, findPortals, buildManifest, buildWorldIndex, cmpSection, sampleAreas, sampleCoverage, validateLayout,
  ellipse, cluster, polygonArea, pointInPolygon,
} from '../../extensions/world-layout/index.js';

const GRID = { tile: 100, cell: 400, tileAnchor: [0, 0], cellAnchor: [0, 0] };

// Two square sections side by side on one island, a lake, a river, two roads joined at a junction, one rail line.
function fixture() {
  return {
    bounds: { minX: -400, maxX: 2400, minZ: -400, maxZ: 1400 },
    land: [{ id: 'main', kind: 'mainland', poly: [[0, 0], [2000, 0], [2000, 1000], [0, 1000]] }],
    water: [
      { id: 'pond', kind: 'lake', ellipse: [500, 500, 100, 80, 0] },
      { id: 'creek', kind: 'river', line: [[1500, 0], [1500, 1000]], widths: [20] },
    ],
    regions: [{ id: 'r', name: 'R' }],
    sections: [{ id: 'A1', name: 'West', order: 1 }, { id: 'A2', name: 'East', order: 2, requires: ['A1'] }],
    districts: [
      { id: 'west', name: 'West', region: 'r', section: 'A1', poly: [[0, 0], [1000, 0], [1000, 1000], [0, 1000]] },
      { id: 'east', name: 'East', region: 'r', section: 'A2', poly: [[1000, 0], [2000, 0], [2000, 1000], [1000, 1000]] },
    ],
    roads: [
      { id: 'main-st', class: 'arterial', line: [[50, 300], [1950, 300]] },
      { id: 'north-rd', class: 'rural', line: [[800, 300], [800, 900], [1800, 900]] },
    ],
    rail: [{ id: 'line-1', kind: 'regional', line: [[50, 700], [1950, 700]] }],
    stations: [{ id: 'st', name: 'St', at: [900, 700], lines: ['line-1'] }],
    pois: [{ id: 'mill', kind: 'industry', at: [1700, 600] }, { id: 'tower', kind: 'landmark', at: [300, 600] }],
    services: [{ kind: 'police', at: [400, 350] }],
    terrain: { hills: [{ id: 'knoll', at: [1700, 150], radius: 200, height: 10 }] },
  };
}

test('geometry: ellipse area, deterministic clusters, point tests', () => {
  const e = ellipse([0, 0, 100, 50, 0], 256, 0);
  assert.ok(Math.abs(polygonArea(e) - Math.PI * 100 * 50) < 60);
  const a = cluster({ center: [0, 0], spread: [500, 200], count: 5, size: [20, 40], seed: 3 });
  const b = cluster({ center: [0, 0], spread: [500, 200], count: 5, size: [20, 40], seed: 3 });
  assert.deepEqual(a, b);
  assert.equal(a.length, 5);
  assert.ok(pointInPolygon([[0, 0], [10, 0], [10, 10], [0, 10]], 5, 5));
  assert.ok(!pointInPolygon([[0, 0], [10, 0], [10, 10], [0, 10]], 15, 5));
});

test('schema: unversioned documents migrate, need a grid and keep their own fields', () => {
  const doc = { ...fixture(), version: 'macro-7', custom: { keep: true } };
  delete doc.sections;
  for (const d of doc.districts) delete d.section;
  assert.throws(() => migrate(doc), /needs opts.grid/);
  const out = migrate(doc, { grid: GRID, seed: 42 });
  assert.equal(out.schema, SCHEMA);
  assert.equal(out.source, 'macro-7');
  assert.equal(out.seed, 42);
  assert.deepEqual(out.custom, { keep: true });
  assert.deepEqual(out.sections.map(s => s.id), ['main']);
  assert.ok(out.districts.every(d => d.section === 'main'));
  assert.equal(doc.schema, undefined, 'input is not mutated');
  assert.equal(migrate(out), out, 'current documents pass through');
  assert.throws(() => migrate({ schema: 'world-layout/999' }), /no migration/);
});

test('grid: canonical tile and cell indices with anchors, negative coordinates included', () => {
  const g = createGrid({ tile: 96, cell: 768, tileAnchor: [-48, -48], cellAnchor: [-432, -432] });
  assert.deepEqual(g.tileOf(0, 0), [0, 0]);
  assert.deepEqual(g.tileBounds(0, 0), [-48, -48, 48, 48]);
  assert.deepEqual(g.tileOf(-49, 47.9), [-1, 0]);
  assert.deepEqual(g.cellOfTile(0, 0), [0, 0]);
  assert.deepEqual(g.cellOfTile(-4, 3), [0, 0]);
  assert.deepEqual(g.cellOfTile(-5, 4), [-1, 1]);
  assert.deepEqual(g.cellBounds(0, 0), [-432, -432, 336, 336]);
  assert.deepEqual(g.tilesOfCell(0, 0), [-4, -4, 3, 3]);
  assert.deepEqual(g.tilesIn([-48, -48, 144, 48]), [0, 0, 1, 0]);
  assert.throws(() => createGrid({ tile: 96, cell: 700 }), /whole number/);
  assert.throws(() => createGrid({ tile: 96, cell: 768, tileAnchor: [0, 0], cellAnchor: [10, 0] }), /tile corner/);
});

test('floating origin: whole-step rebases past the threshold, round trips, listeners and periodic offsets', () => {
  const fo = createFloatingOrigin({ step: 768, threshold: 1536 });
  const seen = [];
  fo.onRebase(s => seen.push(s));
  assert.equal(fo.update(1500, -1536), null);
  const s = fo.update(1600, 20);
  assert.deepEqual(s.origin, [1536, 0]);
  assert.deepEqual([s.dx, s.dz], [-1536, 0]);
  assert.deepEqual(fo.toLocal(1600, 20), [64, 20]);
  assert.deepEqual(fo.toWorld(64, 20), [1600, 20]);
  assert.equal(seen.length, 1);
  // a far teleport snaps once, and local positions stay small
  fo.moveTo(-11000, 3300);
  const [lx, lz] = fo.toLocal(-11000, 3300);
  assert.ok(Math.abs(lx) <= 384 && Math.abs(lz) <= 384);
  assert.equal(fo.rebases, 2);
  const [px] = fo.periodicOffset(1000);
  assert.ok(px >= 0 && px < 1000);
  assert.equal(fo.moveTo(...fo.origin), null);
});

test('hash: tile seeds are stable, separated by section and stage, and refuse float positions', () => {
  const a = tileSeed(1704, 'S1', 3, -2, 'lots');
  assert.equal(a, tileSeed(1704, 'S1', 3, -2, 'lots'));
  assert.notEqual(a, tileSeed(1704, 'S2', 3, -2, 'lots'));
  assert.notEqual(a, tileSeed(1704, 'S1', 3, -2, 'props'));
  assert.notEqual(a, tileSeed(1704, 'S1', -2, 3, 'lots'));
  assert.notEqual(tileSeed(1, 'S', 0, 1, 'x'), tileSeed(1, 'S', 1, 0, 'x'));
  assert.throws(() => hashParts(1.5), /not an integer/);
  assert.equal(stableStringify({ b: 1, a: [2, { d: 1, c: 0 }] }), '{"a":[2,{"c":0,"d":1}],"b":1}');
  assert.equal(contentHash({ x: 1, y: 2 }), contentHash({ y: 2, x: 1 }));
  assert.match(contentHash('abc'), /^[0-9a-f]{16}$/);
  // a spread check: 4096 neighbouring tiles give 4096 distinct seeds
  const set = new Set();
  for (let i = -32; i < 32; i++) for (let j = -32; j < 32; j++) set.add(tileSeed(7, 'S1', i, j, 'lots'));
  assert.equal(set.size, 4096);
});

test('layout: land, inland water, districts, sections, terrain and tile ownership', () => {
  const L = compileLayout(fixture(), { grid: GRID });
  assert.ok(L.isLand(100, 100));
  assert.ok(!L.isLand(-100, 100));
  assert.equal(L.inlandWaterAt(500, 500), 'pond');
  assert.equal(L.inlandWaterAt(1505, 500), 'creek');
  assert.equal(L.inlandWaterAt(1540, 500), null);
  assert.equal(L.districtAt(1200, 500).id, 'east');
  assert.equal(L.sectionAt(-200, 500), 'A1', 'points in the sea belong to the nearest district');
  assert.equal(L.sectionAt(2300, 500), 'A2');
  assert.ok(Math.abs(L.heightAt(1700, 150) - 10) < 1e-9);
  assert.equal(L.heightAt(0, 0), 0);
  assert.equal(L.tileOwner(9, 5), 'A1');
  assert.equal(L.tileOwner(10, 5), 'A2');
});

test('sample: areas by section and coverage gaps', () => {
  const L = compileLayout(fixture(), { grid: GRID });
  const a = sampleAreas(L, { step: 10 });
  assert.ok(Math.abs(a.inlandKm2 - (Math.PI * 0.1 * 0.08 + 0.02)) < 0.01, `inland ${a.inlandKm2}`);
  assert.ok(Math.abs(a.landKm2 + a.inlandKm2 - 2) < 0.01);
  assert.ok(a.section.A1 > 0.9 && a.section.A2 > 0.9);
  assert.equal(a.unassignedKm2, 0);
  const cov = sampleCoverage(L, { step: 20 });
  assert.ok(cov.A1.max <= 400 && cov.A2.max <= 400, JSON.stringify(cov));
  assert.ok(cov.A1.p95 > 0);
});

test('sections: ownership, cells, stable portals, manifests and world index', () => {
  const L = compileLayout(fixture(), { grid: GRID });
  const cov = sectionCoverage(L, { landOnly: true });
  assert.equal(cov.A1.tiles + cov.A2.tiles, 200);
  assert.deepEqual(cov.A1.cells[0], [0, 0]);
  const portals = findPortals(L);
  assert.deepEqual(portals.map(p => p.id).sort(), ['p:A1-A2:line-1', 'p:A1-A2:main-st', 'p:A1-A2:north-rd']);
  const main = portals.find(p => p.line === 'main-st');
  assert.ok(Math.abs(main.at[0] - 1000) <= 24 && main.at[1] === 300);
  const m1 = buildManifest(L, 'A1', { version: 2, generator: 'gen-3' });
  assert.equal(m1.version, 2);
  assert.deepEqual(m1.districts, ['west']);
  assert.equal(m1.portals.length, 3);
  assert.deepEqual(m1.bounds, [0, 0, 1000, 1000]);
  // editing A2 never changes A1's hash; editing A1 does
  const edited = fixture();
  edited.pois.find(p => p.id === 'mill').name = 'Old mill';
  const m1b = buildManifest(compileLayout(edited, { grid: GRID }), 'A1');
  const m2a = buildManifest(L, 'A2'), m2b = buildManifest(compileLayout(edited, { grid: GRID }), 'A2');
  assert.equal(m1b.contentHash, m1.contentHash);
  assert.notEqual(m2a.contentHash, m2b.contentHash);
  const idx = buildWorldIndex(L, { shipped: ['A1'] });
  assert.deepEqual(idx.shipped, ['A1']);
  assert.equal(idx.sections.length, 2);
  assert.match(idx.overlayHash, /^[0-9a-f]{16}$/);
  assert.deepEqual(['S10', 'S2', 'S1', 'T'].sort(cmpSection), ['S1', 'S2', 'S10', 'T']);
});

test('validate: a good layout passes; broken references, disconnected roads and empty sections fail', () => {
  const ok = validateLayout(compileLayout(fixture(), { grid: GRID }));
  assert.deepEqual(ok.errors, []);
  assert.ok(ok.ok);

  const bad = migrate(fixture(), { grid: GRID });
  bad.districts[1].section = 'Z9';
  bad.roads.push({ id: 'main-st', class: 'freeway', line: [[0, 0]] });
  bad.stations[0].lines = ['nope'];
  const r = validateLayout(bad);
  assert.ok(!r.ok);
  for (const want of [/duplicate id main-st/, /unknown section Z9/, /unknown class freeway/, /2\+ \[x, z\] points/, /unknown line nope/]) {
    assert.ok(r.errors.some(e => want.test(e)), `missing ${want}: ${r.errors.join(' | ')}`);
  }

  const island = migrate(fixture(), { grid: GRID });
  island.roads.push({ id: 'lonely', class: 'local', line: [[600, 950], [700, 950]] });
  const r2 = validateLayout(island);
  assert.ok(r2.errors.some(e => /\[lonely\] are not joined/.test(e)), r2.errors.join(' | '));

  const offMap = migrate(fixture(), { grid: GRID });
  offMap.roads.push({ id: 'exit', class: 'rural', line: [[1900, 50], [2390, 50]] });
  const r3 = validateLayout(offMap);
  assert.ok(!r3.errors.some(e => /exit/.test(e)) && r3.warnings.some(w => /exit.*off-map/.test(w)));

  const empty = migrate(fixture(), { grid: GRID });
  empty.roads = [{ id: 'edge', class: 'rural', line: [[0, 10], [2000, 10]] }];
  empty.rail = []; empty.stations = []; empty.pois = []; empty.services = []; empty.water = [];
  const r4 = validateLayout(empty);
  assert.ok(r4.errors.some(e => /coverage gap p95 \d+ m exceeds/.test(e)), r4.errors.join(' | '));

  const steep = migrate(fixture(), { grid: GRID });
  steep.terrain.hills.push({ id: 'cliff', at: [400, 300], radius: 100, height: 60 });
  assert.ok(validateLayout(steep).warnings.some(w => /main-st: authored terrain/.test(w)));
});
