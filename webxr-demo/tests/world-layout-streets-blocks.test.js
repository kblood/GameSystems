import test from 'node:test';
import assert from 'node:assert/strict';
import {
  STREET_PROFILES, DISTRICT_PROFILES, BLOCK_LIMITS, ROW_SHARE_RANGE, LANE_WIDTHS, SOURCES,
  buildStreet, analyseSection, stripAt, offsetPolyline, rightOfWay, kerbToKerb,
  layoutDistrict, profileRanges, districtSeed, resolveProfile,
  segmentDistance, polylineDistance, pointInPolygon, polygonArea, tileSeed,
} from '../../extensions/world-layout/index.js';

const CLASSES = ['arterial', 'downtown', 'collector', 'local', 'alley'];
const EAST = [[0, 0], [100, 0]];
const close = (a, b, eps = 0.011, msg = '') => assert.ok(Math.abs(a - b) <= eps, `${msg} ${a} vs ${b}`);
/** Distance between two parallel polylines' first points. */
const gap = (a, b) => Math.hypot(a[0][0] - b[0][0], a[0][1] - b[0][1]);

// --- streets ---------------------------------------------------------------------------------------------------------

test('streets: right-of-way and kerb-to-kerb match the R7 cross-sections', () => {
  const row = { arterial: 30.3, downtown: 18.9, collector: 21.8, local: 14.8, alley: 6.1 };
  // R7 §3.2 prints 24.3 m kerb to kerb for the arterial; its own strips (walk 3 + verge 1.5 each side) give 21.3.
  const kerb = { arterial: 21.3, downtown: 11.5, collector: 14.6, local: 8.2, alley: 6.1 };
  for (const c of CLASSES) {
    const section = STREET_PROFILES[c];
    close(rightOfWay(section), row[c], 0.051, `${c} ROW`);
    close(kerbToKerb(section), kerb[c], 0.051, `${c} kerb to kerb`);
    const street = buildStreet({ section: c, line: EAST });
    assert.equal(street.row, rightOfWay(section));
    close(gap(street.propertyLines.left, street.propertyLines.right), street.row, 1e-9, `${c} property lines`);
    close(gap(street.kerbs.left, street.kerbs.right), street.kerbToKerb, 1e-9, `${c} kerbs`);
    close(street.propertyLines.left[0][1], -street.row / 2, 1e-9, `${c} left is north`);
    assert.equal(street.length, 100);
  }
  assert.deepEqual([...Object.keys(STREET_PROFILES)], CLASSES);
});

test('streets: strips tile the right-of-way exactly and widths stay in the sourced ranges', () => {
  for (const c of CLASSES) {
    const street = buildStreet({ section: c, line: [[0, 0], [60, 20], [120, 20]] });
    assert.equal(street.strips.length, STREET_PROFILES[c].strips.length);
    const total = street.strips.reduce((s, x) => s + x.width, 0);
    close(total, street.row, 0.011, `${c} strips`);
    for (let i = 0; i + 1 < street.strips.length; i++) {
      assert.deepEqual(street.strips[i].edges.right, street.strips[i + 1].edges.left, `${c} strip ${i} meets ${i + 1}`);
    }
    for (const s of street.strips) {
      if (s.kind === 'lane' && c !== 'alley') assert.ok(s.width >= 3.0 && s.width <= 3.7, `${c} lane ${s.width}`);
      if (s.kind === 'sidewalk') assert.ok(s.width >= 1.5 && s.width <= 3.7, `${c} sidewalk ${s.width}`);
    }
  }
  assert.ok(LANE_WIDTHS.highway <= 3.7 && Object.keys(SOURCES).length >= 10);
});

test('streets: lane counts per direction, centre lines, parking, sidewalks, medians', () => {
  const lanes = c => buildStreet({ section: c, line: EAST }).lanes;
  const perDir = c => { const l = lanes(c); return [l.filter(x => x.direction === 1).length, l.filter(x => x.direction === -1).length, l.filter(x => x.direction === 0).length]; };
  assert.deepEqual(perDir('arterial'), [2, 2, 0]);
  assert.deepEqual(perDir('downtown'), [1, 1, 0]);
  assert.deepEqual(perDir('collector'), [1, 1, 0]);            // the centre turn lane is not a travel lane
  assert.deepEqual(perDir('local'), [1, 1, 0]);
  assert.deepEqual(perDir('alley'), [0, 0, 1]);                // one shared lane
  for (const c of CLASSES) assert.equal(buildStreet({ section: c, line: EAST }).lanesPerDirection, STREET_PROFILES[c].lanesPerDirection, c);

  // Traffic keeps right: travelling east, forward lanes are south of the axis (+z), opposing lanes north (-z).
  const col = buildStreet({ section: 'collector', line: EAST });
  const fwd = col.lanes.find(l => l.direction === 1), back = col.lanes.find(l => l.direction === -1);
  close(fwd.centre[0][1], 3.05 / 2 + 3.35 / 2, 1e-9, 'collector forward lane centre');
  close(back.centre[0][1], -(3.05 / 2 + 3.35 / 2), 1e-9, 'collector opposing lane centre');
  assert.equal(col.turns.length, 1);
  assert.equal(col.parking.length, 2);
  assert.equal(col.sidewalks.length, 2);
  assert.equal(col.verges.length, 2);
  const art = buildStreet({ section: 'arterial', line: EAST });
  assert.deepEqual(art.lanes.filter(l => l.direction === 1).map(l => l.lane), [0, 1]);   // 0 is nearest the axis
  close(art.lanes.find(l => l.direction === 1 && l.lane === 0).centre[0][1], 4.9 / 2 + 3.35 / 2, 1e-9);
  assert.equal(art.medians.length, 1);
  close(art.medians[0].width, 4.9, 1e-9);
  assert.equal(art.bikes.length, 2);
  assert.equal(buildStreet({ section: 'downtown', line: EAST }).parking.length, 2);
  assert.equal(buildStreet({ section: 'local', line: EAST }).parking.length, 1);
  assert.equal(buildStreet({ section: 'alley', line: EAST }).sidewalks.length, 0);
  // Left-hand traffic mirrors the directions.
  const lh = buildStreet({ section: 'downtown', line: EAST, driveOn: 'left' });
  assert.equal(lh.lanes.find(l => l.centre[0][1] > 0).direction, -1);
  // Kerbs sit outside parking and bike lanes, inside sidewalks and verges.
  close(Math.abs(art.kerbs.left[0][1]), art.kerbToKerb / 2, 1e-9);
  assert.ok(Math.abs(art.kerbs.left[0][1]) < Math.abs(art.propertyLines.left[0][1]));
});

test('streets: offsets of a curve keep their distance and tight curves warn', () => {
  const arc = Array.from({ length: 25 }, (_, i) => [150 * Math.sin(i / 24 * Math.PI / 2), 150 * (1 - Math.cos(i / 24 * Math.PI / 2))]);
  const street = buildStreet({ section: 'arterial', line: arc });
  assert.deepEqual(street.warnings, []);
  // A mitred vertex on the outside of a bend sits 1/cos(half the turn) further out: 0.06 % for this 3.75 degree step.
  for (const s of street.strips) {
    for (const [edge, d] of [[s.edges.left, Math.abs(s.from)], [s.edges.right, Math.abs(s.to)]]) {
      for (const p of edge) close(polylineDistance(p[0], p[1], arc), d, d * 0.0006 + 1e-6, `${s.kind} edge`);
    }
  }
  const tight = Array.from({ length: 13 }, (_, i) => [8 * Math.sin(i / 12 * Math.PI), 8 * (1 - Math.cos(i / 12 * Math.PI))]);
  assert.ok(buildStreet({ section: 'arterial', line: tight }).warnings.length > 0);
  assert.throws(() => buildStreet({ section: 'arterial', line: [[1, 1], [1, 1]] }), /two distinct points/);
  assert.throws(() => buildStreet({ section: 'nope', line: EAST }), /unknown street class/);
  // A closed ring offsets without end effects.
  const ring = Array.from({ length: 32 }, (_, i) => [200 * Math.cos(i / 32 * Math.PI * 2), 200 * Math.sin(i / 32 * Math.PI * 2)]);
  const loop = buildStreet({ section: 'collector', line: ring, closed: true });
  assert.equal(loop.propertyLines.left.length, 32);
  for (const p of loop.propertyLines.left) close(polylineDistance(p[0], p[1], ring, true), loop.row / 2, loop.row / 2 * 0.005);   // mitre on an 11 degree step
  assert.deepEqual(offsetPolyline([[0, 0], [10, 0]], 2), [[0, -2], [10, -2]]);
});

test('streets: stripAt finds the strip under an offset; the output is a pure function of its input', () => {
  const info = analyseSection('downtown');
  assert.equal(stripAt('downtown', 0).kind, 'lane');
  assert.equal(stripAt(info, 0).kind, 'lane');
  assert.equal(stripAt('downtown', 9.4).kind, 'sidewalk');
  assert.equal(stripAt('downtown', -4).kind, 'parking');
  assert.equal(stripAt('downtown', -7).kind, 'sidewalk');
  assert.equal(stripAt('downtown', 9.5), null);
  assert.equal(stripAt('arterial', 0).kind, 'median');
  const a = JSON.stringify(buildStreet({ section: 'local', line: [[0, 0], [30, 40], [90, 40]] }));
  assert.equal(a, JSON.stringify(buildStreet({ section: 'local', line: [[0, 0], [30, 40], [90, 40]] })));
  // A custom cross-section works the same as a named one.
  const custom = buildStreet({ section: { strips: [{ kind: 'sidewalk', width: 2 }, { kind: 'lane', width: 3 }, { kind: 'lane', width: 3 }, { kind: 'sidewalk', width: 2 }] }, line: EAST });
  assert.equal(custom.row, 10);
  assert.equal(custom.lanesPerDirection, 1);
});

// --- profiles --------------------------------------------------------------------------------------------------------

test('profiles: every district profile names a real street class and keeps inside the sourced ranges', () => {
  assert.deepEqual(Object.keys(DISTRICT_PROFILES), ['downtown', 'midrise', 'corridor', 'suburb', 'industrial']);
  for (const [name, p] of Object.entries(DISTRICT_PROFILES)) {
    assert.ok(STREET_PROFILES[p.street], `${name} street`);
    const r = profileRanges(name);
    for (const [lo, hi] of [r.short, r.long]) assert.ok(lo >= BLOCK_LIMITS.min && hi <= BLOCK_LIMITS.max, `${name} block ${lo}-${hi}`);
    for (const k of ['short', 'long']) assert.ok(p.block.nominal[k === 'short' ? 0 : 1] >= p.block[k][0] && p.block.nominal[k === 'short' ? 0 : 1] <= p.block[k][1], `${name} nominal ${k}`);
    assert.ok(r.depth[0] > 0 && r.depth[1] <= BLOCK_LIMITS.max, `${name} depth`);
    // The profile's lot area range covers every frontage x depth it can produce, corner lots included.
    assert.ok(r.frontage[0] * r.depth[0] >= p.lot.area[0] - 1e-6 && r.cornerFrontage[1] * r.depth[1] <= p.lot.area[1] + 1e-6 || name === 'industrial', `${name} lot area range`);
    assert.ok(p.sources.length >= 1 && p.sources.every(s => SOURCES[s]), `${name} sources`);
    // The share of land a street takes at the smallest and the largest block of the range.
    const share = (short, long) => 1 - short * long / ((short + r.row) * (long + r.row));
    for (const [s, l] of [[r.short[0], r.long[0]], [r.short[1], r.long[1]], [r.short[0], r.long[1]], [r.short[1], r.long[0]]]) {
      const v = share(s, l);
      assert.ok(v >= ROW_SHARE_RANGE.min - 0.005 && v <= ROW_SHARE_RANGE.max + 0.005, `${name} street share ${v.toFixed(3)} at ${s} x ${l}`);
    }
  }
  for (const c of CLASSES) assert.equal(analyseSection(c).lanesPerDirection, STREET_PROFILES[c].lanesPerDirection);
  assert.equal(resolveProfile('suburb').id, 'suburb');
  assert.throws(() => resolveProfile('nope'), /unknown district profile/);
});

// --- blocks and lots -------------------------------------------------------------------------------------------------

const rect = (w, h, deg = 0, [cx, cz] = [0, 0]) => {
  const a = deg * Math.PI / 180, c = Math.cos(a), s = Math.sin(a);
  return [[0, 0], [w, 0], [w, h], [0, h]].map(([x, z]) => [Math.round(((x - w / 2) * c - (z - h / 2) * s + cx) * 1000) / 1000, Math.round(((x - w / 2) * s + (z - h / 2) * c + cz) * 1000) / 1000]);
};
const NAMES = Object.keys(DISTRICT_PROFILES);
const layouts = [];       // { name, seed, deg, angle, polygon, layout }
for (const name of NAMES) {
  for (const seed of [1, 2, 3, 4, 5]) {
    for (const [deg, angle] of [[0, 0], [17, 17], [17, 'auto']]) {
      const polygon = rect(1100, 900, deg, [500, 400]);
      layouts.push({ name, seed, deg, angle, polygon, layout: layoutDistrict({ polygon, profile: name, seed, angle }) });
    }
  }
}

/** Convex polygons overlap by more than `eps` metres along every axis (separating axis theorem). */
function overlaps(p, q, eps = 0.005) {
  for (const poly of [p, q]) {
    for (let i = 0; i < poly.length; i++) {
      const a = poly[i], b = poly[(i + 1) % poly.length];
      const nx = b[1] - a[1], nz = a[0] - b[0], l = Math.hypot(nx, nz);
      const proj = pts => { const v = pts.map(([x, z]) => (x * nx + z * nz) / l); return [Math.min(...v), Math.max(...v)]; };
      const [p0, p1] = proj(p), [q0, q1] = proj(q);
      if (p1 <= q0 + eps || q1 <= p0 + eps) return false;
    }
  }
  return true;
}
const bboxOf = poly => [Math.min(...poly.map(p => p[0])), Math.min(...poly.map(p => p[1])), Math.max(...poly.map(p => p[0])), Math.max(...poly.map(p => p[1]))];

test('blocks: the same seed gives the same layout, a different seed another', () => {
  const polygon = rect(900, 700, 9);
  for (const name of NAMES) {
    const a = layoutDistrict({ polygon, profile: name, seed: 77, angle: 'auto' });
    const b = layoutDistrict({ polygon, profile: name, seed: 77, angle: 'auto' });
    assert.equal(JSON.stringify(a), JSON.stringify(b), name);
    const c = layoutDistrict({ polygon, profile: name, seed: 78, angle: 'auto' });
    assert.notEqual(JSON.stringify(a.lots.map(l => l.uv)), JSON.stringify(c.lots.map(l => l.uv)), `${name} seed changes lots or lattice`);
    assert.ok(a.blocks.length > 0 && a.lots.length >= a.blocks.length, name);
  }
  assert.throws(() => layoutDistrict({ polygon, profile: 'suburb', seed: 1.5 }), /seed must be an integer/);
  assert.equal(districtSeed(1704, 'A1', 'west'), districtSeed(1704, 'A1', 'west'));
  assert.notEqual(districtSeed(1704, 'A1', 'west'), districtSeed(1704, 'A1', 'east'));
  assert.notEqual(districtSeed(1704, 'A1', 'west'), districtSeed(1705, 'A1', 'west'));
  assert.equal(typeof tileSeed(1704, 'A1', 3, 4, 2), 'number');
});

test('blocks: tiles agree; the union of per-tile layouts is the whole district, each block made once', () => {
  const polygon = rect(1000, 800, 0, [500, 400]);
  for (const name of NAMES) {
    const whole = layoutDistrict({ polygon, profile: name, seed: 5 });
    const tile = 192, parts = [];
    for (let i = -1; i < 6; i++) for (let j = -1; j < 5; j++) {
      parts.push(layoutDistrict({ polygon, profile: name, seed: 5, tile: { minX: i * tile, maxX: (i + 1) * tile, minZ: j * tile, maxZ: (j + 1) * tile } }));
    }
    const blockIds = parts.flatMap(p => p.blocks.map(b => b.id));
    assert.equal(new Set(blockIds).size, blockIds.length, `${name} no block twice`);
    assert.deepEqual([...blockIds].sort(), whole.blocks.map(b => b.id).sort(), `${name} every block once`);
    const byId = new Map(whole.blocks.map(b => [b.id, JSON.stringify(b)]));
    for (const p of parts) for (const b of p.blocks) assert.equal(JSON.stringify(b), byId.get(b.id), `${name} ${b.id} identical in a tile`);
    const streetIds = new Set(whole.streets.map(s => s.id));
    for (const p of parts) for (const s of p.streets) assert.ok(streetIds.has(s.id), `${name} street ${s.id}`);
    assert.deepEqual(new Set(parts.flatMap(p => p.streets.map(s => s.id))), streetIds, `${name} streets cover the district`);
    assert.deepEqual(parts[0].frame.lattice, whole.frame.lattice);
  }
});

test('blocks: block and lot dimensions stay inside the profile ranges, for every profile, seed and angle', () => {
  for (const { name, seed, deg, angle, layout } of layouts) {
    const r = profileRanges(name), p = DISTRICT_PROFILES[name], tag = `${name} seed ${seed} angle ${angle}/${deg}`;
    assert.ok(layout.blocks.length >= 8, `${tag} has blocks`);
    assert.equal(layout.stats.outOfRange, 0, tag);
    for (const b of layout.blocks) {
      assert.ok(b.long >= r.long[0] - 1e-3 && b.long <= r.long[1] + 1e-3, `${tag} block long ${b.long}`);
      assert.ok(b.short >= r.short[0] - 1e-3 && b.short <= r.short[1] + 1e-3, `${tag} block short ${b.short}`);
      assert.ok(b.long >= BLOCK_LIMITS.min && b.long <= BLOCK_LIMITS.max && b.short >= BLOCK_LIMITS.min && b.short <= BLOCK_LIMITS.max);
      assert.ok(b.lots.length >= 1);
    }
    for (const lot of layout.lots) {
      assert.ok(lot.depth >= r.depth[0] - 1e-3 && lot.depth <= r.depth[1] + 1e-3, `${tag} lot depth ${lot.depth}`);
      const extra = p.lot.corner?.extra ?? 0, ends = lot.sides.length;
      assert.ok(lot.width >= r.frontage[0] - 1e-3 && lot.width <= r.frontage[1] + extra * Math.max(1, ends) + 1e-3, `${tag} lot width ${lot.width}`);
      assert.ok(lot.area >= p.lot.area[0] - 1e-3 && lot.area <= p.lot.area[1] + 1e-3, `${tag} lot area ${lot.area}`);
    }
    if (p.lot.count) {
      const perRow = new Map();
      for (const lot of layout.lots) perRow.set(`${lot.block}.${lot.row}`, (perRow.get(`${lot.block}.${lot.row}`) ?? 0) + 1);
      for (const n of perRow.values()) assert.ok(n >= p.lot.count[0] && n <= p.lot.count[1], `${tag} parcels per block ${n}`);
    }
  }
  // The shipped numbers the R7 table names: the suburb median lot, the downtown 4-lot rows, the midrise alley.
  const sub = layouts.find(x => x.name === 'suburb').layout.lots;
  const median = sub.map(l => l.area).sort((a, b) => a - b)[sub.length >> 1];
  assert.ok(median > 700 && median < 900, `suburb median lot ${median} m2 (NAHB 780 to 794)`);
  for (const { layout } of layouts.filter(x => x.name === 'downtown')) {
    for (const b of layout.blocks) assert.ok(b.lots.length >= 8 && b.lots.length <= 10, `downtown block of ${b.lots.length} lots (2 rows of 4 or 5)`);
  }
});

test('blocks: no lot overlaps another, and lots and alleys tile each block face', () => {
  for (const { name, seed, deg, angle, layout } of layouts.filter(x => x.seed <= 2)) {
    const tag = `${name} seed ${seed} angle ${angle}/${deg}`;
    const items = [...layout.lots.map(l => ({ id: l.id, poly: l.poly })), ...layout.alleys.map(a => ({ id: a.id, poly: a.poly }))];
    const boxes = items.map(i => bboxOf(i.poly));
    for (let i = 0; i < items.length; i++) {
      for (let j = i + 1; j < items.length; j++) {
        const a = boxes[i], b = boxes[j];
        if (a[2] < b[0] || b[2] < a[0] || a[3] < b[1] || b[3] < a[1]) continue;
        assert.ok(!overlaps(items[i].poly, items[j].poly), `${tag}: ${items[i].id} overlaps ${items[j].id}`);
      }
    }
    for (const b of layout.blocks) {
      const lotArea = b.lots.reduce((s, l) => s + l.area, 0), alley = layout.alleys.find(a => a.block === b.id);
      close(lotArea + (alley ? alley.width * b.long : 0), b.area, 0.5, `${tag} ${b.id} lots + alley = face`);
    }
  }
});

test('blocks: every lot fronts a street at the right-of-way edge, facing it; corner lots front two', () => {
  for (const { name, seed, deg, angle, layout } of layouts.filter(x => x.seed <= 2)) {
    const tag = `${name} seed ${seed} angle ${angle}/${deg}`, half = profileRanges(name).row / 2;
    const streets = new Map(layout.streets.map(s => [s.id, s]));
    const fronts = (street, edge, facing, what) => {
      assert.ok(streets.has(street), `${tag} ${what}: street ${street} exists`);
      const s = streets.get(street), [a, b] = edge;
      for (const p of edge) close(segmentDistance(p[0], p[1], s.line[0], s.line[1]), half, 0.01, `${tag} ${what} edge on the property line`);
      const m = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
      // Step towards the street: the centre line is nearer to m + facing * (half) than to m.
      close(segmentDistance(m[0] + facing.x * half, m[1] + facing.z * half, s.line[0], s.line[1]), 0, 0.02, `${tag} ${what} faces the street`);
      assert.equal(s.class, DISTRICT_PROFILES[name].street);
    };
    for (const lot of layout.lots) {
      fronts(lot.front.street, lot.front.edge, lot.front.facing, `${lot.id} front`);
      close(Math.hypot(lot.front.facing.x, lot.front.facing.z), 1, 0.01);
      close(Math.hypot(lot.front.edge[1][0] - lot.front.edge[0][0], lot.front.edge[1][1] - lot.front.edge[0][1]), lot.width, 0.01, `${lot.id} front edge is the width`);
      assert.equal(lot.corner, lot.sides.length > 0);
      for (const side of lot.sides) {
        fronts(side.street, side.edge, side.facing, `${lot.id} side`);
        assert.notEqual(side.street, lot.front.street);
      }
    }
    // Every row end is a corner: two rows give a block its four corners, one row of parcels two.
    for (const b of layout.blocks) {
      const total = b.lots.filter(l => l.corner).reduce((s, l) => s + l.sides.length, 0);
      assert.equal(total, DISTRICT_PROFILES[name].rows * 2, `${tag} ${b.id} corner sides`);
    }
  }
});

test('blocks: midrise blocks get a 6.1 m alley between two rows of 37 m lots; other districts have none', () => {
  for (const { name, layout } of layouts.filter(x => x.seed === 1 && x.angle === 17)) {
    if (name !== 'midrise') { assert.equal(layout.alleys.length, 0, name); assert.ok(layout.lots.every(l => !l.rear)); continue; }
    assert.equal(layout.alleys.length, layout.blocks.length);
    for (const b of layout.blocks) {
      const alley = layout.alleys.find(a => a.block === b.id);
      assert.equal(alley.width, 6.1);
      assert.equal(b.alley, alley.id);
      close(Math.hypot(alley.line[1][0] - alley.line[0][0], alley.line[1][1] - alley.line[0][1]), b.long, 0.01);
      const mid = [(alley.line[0][0] + alley.line[1][0]) / 2, (alley.line[0][1] + alley.line[1][1]) / 2];
      for (const lot of b.lots) {
        assert.equal(lot.rear.alley, alley.id);
        for (const p of lot.rear.edge) close(segmentDistance(p[0], p[1], alley.line[0], alley.line[1]), 3.05, 0.01, 'rear edge on the alley edge');
        assert.ok(lot.depth > 36.9 && lot.depth < 43);
      }
      assert.ok(pointInPolygon(b.poly, mid[0], mid[1]));
    }
    // An alley is a street class of its own: the kit lays it out like any other.
    const built = buildStreet({ section: 'alley', line: layout.alleys[0].line });
    assert.equal(built.row, 6.1);
  }
});

test('blocks: the street share of every profile stays inside R7 16 to 29 %', () => {
  // R7 states whole percentages (15.9 % for industrial is "16 %"), so allow half a point each way.
  for (const name of NAMES) {
    const p = DISTRICT_PROFILES[name];
    for (const seed of [1, 2, 3, 4, 5, 6]) {
      const polygon = rect(1200, 1000, 0, [600, 500]);
      const { stats } = layoutDistrict({ polygon, profile: name, seed });
      assert.ok(stats.streetShare >= ROW_SHARE_RANGE.min - 0.005 && stats.streetShare <= ROW_SHARE_RANGE.max + 0.005, `${name} seed ${seed} street share ${stats.streetShare}`);
      assert.ok(Math.abs(stats.junctionsPerKm2 - p.junctionsPerKm2) / p.junctionsPerKm2 < 0.25, `${name} ${stats.junctionsPerKm2} junctions/km2 against R7 ${p.junctionsPerKm2}`);
      assert.ok(stats.junctionsPerKm2 < 434 / 5, 'at least 5x fewer junctions than the legacy 434 per km2');
    }
  }
  // Alleys sit inside the block and are reported apart.
  const mid = layoutDistrict({ polygon: rect(1200, 1000), profile: 'midrise', seed: 1 }).stats;
  assert.ok(mid.alleyShare > 0.03 && mid.alleyShare < 0.07);
});

test('blocks: only cells wholly inside the polygon are built; odd shapes and tiny districts are fine', () => {
  const ell = [[0, 0], [800, 0], [800, 300], [400, 300], [400, 800], [0, 800]];
  for (const name of NAMES) {
    const layout = layoutDistrict({ polygon: ell, profile: name, seed: 3 });
    for (const b of layout.blocks) for (const [x, z] of b.poly) assert.ok(pointInPolygon(ell, x, z) || Math.abs(x) < 1e-6 || Math.abs(z) < 1e-6 || Math.abs(x - 800) < 1e-6, `${name} ${b.id} corner inside`);
    for (const b of layout.blocks) { const [cx, cz] = b.centre; assert.ok(pointInPolygon(ell, cx, cz), `${name} ${b.id} centre inside`); }
    assert.ok(layout.stats.blockArea + layout.stats.streetArea <= polygonArea(ell) + 1);
  }
  const tiny = layoutDistrict({ polygon: rect(60, 60), profile: 'downtown', seed: 1 });
  assert.equal(tiny.blocks.length, 0);
  assert.equal(tiny.stats.streetShare, 0);
  assert.deepEqual(tiny.streets, []);
  // A custom profile works, and an impossible one reports its lots instead of failing.
  const custom = layoutDistrict({
    polygon: rect(600, 400), seed: 4,
    profile: { id: 'tight', street: 'local', block: { short: [60, 70], long: [100, 110] }, rows: 2, lot: { frontage: [40, 45] } },
  });
  assert.ok(custom.blocks.length > 0 && custom.stats.outOfRange > 0 && custom.lots.every(l => l.outOfRange || l.width >= 40));
});
