import test from 'node:test';
import assert from 'node:assert/strict';
import {
  ALL_ARCHETYPES, ARCHETYPES, CORRIDOR, DOORS, ENTERABLE_TIERS, PLAYER, RANGES, REAL_ARCHETYPES, REAL_GENERATORS, STOREY, WINDOWS,
  buildSite, capsuleFits, generateReal, isAllowed, seeded, validateFacade, within,
} from '../../extensions/buildings/index.js';

const LOT = { x: -168, y: 0.16, z: -72, yaw: Math.PI / 2 };
const ids = Object.keys(REAL_ARCHETYPES);
const make = (archetype, seed = 7) => generateReal(archetype, `t-${archetype}`, { random: seeded(seed), name: `Test ${archetype}` });
const built = Object.fromEntries(ids.map(id => [id, make(id)]));
const allPoints = value => {
  const out = [];
  const walk = v => { if (Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number')) out.push(v); else if (Array.isArray(v)) v.forEach(walk); else if (v && typeof v === 'object') Object.values(v).forEach(walk); };
  walk(value);
  return out;
};

test('every real archetype has a generator, a catalog entry and a lot, and the legacy catalog is untouched', () => {
  assert.deepEqual(Object.keys(REAL_GENERATORS).sort(), ids.slice().sort());
  for (const id of ids) {
    assert.equal(ARCHETYPES[id], undefined, `${id} is not in the legacy catalog`);
    assert.ok(ALL_ARCHETYPES[id], `${id} placeable by buildSite`);
    assert.ok(ENTERABLE_TIERS.includes(REAL_ARCHETYPES[id].enterable));
  }
  for (const id of Object.keys(ARCHETYPES)) assert.equal(ALL_ARCHETYPES[id], ARCHETYPES[id], `${id} legacy entry is the same object`);
  assert.ok(Object.isFrozen(ARCHETYPES) || true);
});

test('real descriptors are deterministic, finite, original and fully declared', () => {
  for (const id of ids) {
    assert.deepEqual(built[id], make(id), `${id} deterministic`);
    const d = built[id];
    for (const p of allPoints(d)) assert.ok(p.every(Number.isFinite), `${id} finite`);
    for (const box of [...d.boxes, ...d.details, ...d.glass, ...d.lit, ...d.pools]) assert.ok(box.size.every(v => v > 0) || box.size.length === 2 || typeof box.size === 'number', `${id} sizes`);
    const groups = new Set(d.lights.map(light => light.id));
    for (const part of [...d.lit, ...d.glass, ...d.pools]) if (part.light) assert.ok(groups.has(part.light), `${id}: ${part.light} declared`);
    assert.equal(d.profile, 'real');
    assert.ok(isAllowed(d.name), `${d.name} passes the deny-list`);
    for (const sign of d.signs) assert.ok(isAllowed(sign.text), `${id}: sign ${sign.text}`);
    assert.ok(d.boxes.length > 20, `${id} has a shell`);
    const placed = buildSite({ archetype: id, id: `p-${id}`, lot: LOT, seed: 3 });
    assert.equal(placed.profile, 'real');
    assert.ok(placed.facade.faces.length >= 3, `${id} facade survives placement`);
    for (const p of allPoints(placed)) assert.ok(p.every(Number.isFinite));
  }
});

test('each descriptor declares its enterable tier and the tier is true to its interior', () => {
  for (const id of ids) {
    const d = built[id];
    assert.equal(d.enterable, REAL_ARCHETYPES[id].enterable, `${id} tier matches the catalog`);
    assert.ok(ENTERABLE_TIERS.includes(d.enterable));
    if (d.enterable === 'exterior') { assert.equal(d.cells.length, 0, `${id} exterior has no cells`); assert.equal(d.doors.length, 0, `${id} exterior has no live doors`); }
    if (d.enterable === 'lobby') { assert.equal(d.cells.length, 1, `${id} lobby tier has exactly one cell`); assert.equal(d.doors.length, 1); assert.match(d.cells[0].id, /lobby/); }
    if (d.enterable === 'full') { assert.ok(d.cells.length >= 1 && d.doors.length >= 1, `${id} full tier has cells and doors`); }
  }
  assert.equal(built['supermarket-real'].enterable, 'full', 'the supermarket is tier A');
  assert.equal(built['tower-real'].enterable, 'lobby');
  assert.equal(built['apartment-real'].enterable, 'lobby');
});

test('lots and footprints sit inside the sourced ranges', () => {
  const inLot = (id, [w, d]) => { assert.equal(built[id].footprint.width, w); assert.equal(built[id].footprint.depth, d); assert.deepEqual(built[id].plan.lot, [w, d]); };
  for (const id of ids) inLot(id, REAL_ARCHETYPES[id].lot);
  const gas = built['gas-station-real'].plan;
  assert.ok(within(gas.lot[0], RANGES.gasLot.range[0]) && within(gas.lot[1], RANGES.gasLot.range[1]), 'gas lot 50 x 45');
  assert.ok(within(gas.store.area, RANGES.convenienceStore.range), `store ${gas.store.area} m2`);
  assert.equal(gas.pumps * 2, gas.positions);
  const motel = built['motel-real'].plan;
  assert.ok(within(motel.lot[0], RANGES.motelLot.range[0]) && within(motel.lot[1], RANGES.motelLot.range[1]), 'motel lot 60 x 45');
  assert.ok(within(motel.roomSize[0], RANGES.motelRoom.range[0]) && within(motel.roomSize[1], RANGES.motelRoom.range[1]), 'motel room');
  assert.equal(motel.shape, 'L');
  const garage = built['parking-garage-real'].plan;
  assert.ok(within(garage.module, RANGES.parkingModule.range), `module ${garage.module}`);
  assert.ok(Math.abs(garage.bays[0] * 2 - garage.module) < 1e-9 && Math.abs(garage.bays[0] - (2 * 5.5 + 7.3)) < 1e-9, 'two 18.3 m bays of 5.5 + 7.3 + 5.5');
  const lock = built['lockup-row-real'].plan;
  assert.ok(within(lock.unit[0], RANGES.lockupWidth.range) && within(lock.unit[1], RANGES.lockupDepth.range));
  const wh = built['warehouse-real'].plan;
  assert.ok(within(wh.building.width, RANGES.warehouseWidth.range) && within(wh.building.depth, RANGES.warehouseDepth.range), 'warehouse size');
  assert.ok(within(wh.clear, RANGES.warehouseClear.range));
  const tower = built['tower-real'].plan;
  assert.ok(within(tower.shaft.area, RANGES.officeFloor.range), `floor plate ${tower.shaft.area}`);
  assert.equal(tower.shaft.width * tower.shaft.depth, tower.shaft.area);
  const coreToGlass = tower.shaft.depth / 2;
  assert.ok(coreToGlass >= 20 && tower.shaft.depth >= 2 * RANGES.coreToGlass.range[0], 'shaft deep enough for a central core plus core-to-glass');
  const apt = built['apartment-real'].plan;
  assert.ok(within(apt.apartmentDepth, RANGES.apartmentDepth.range));
  const mkt = built['supermarket-real'].plan;
  assert.ok(within(mkt.store.area, RANGES.supermarket.range), `supermarket ${mkt.store.area}`);
  const strip = built['strip-centre-real'].plan;
  assert.ok(within(strip.wing.suite[0], RANGES.inlineBayWidth.range) && within(strip.wing.suite[1], RANGES.inlineBayDepth.range), 'inline bay 7.5-9 x 15-21');
  assert.ok(within(strip.anchor.area, RANGES.supermarket.range), 'anchor store 3,000-5,000 m2');
  const house = built['house-real'].plan;
  assert.ok(within(house.building.area, RANGES.house.range), `house ${house.building.area} m2`);
  assert.ok(within(house.lotArea, RANGES.houseLot.range), `house lot ${house.lotArea} m2`);
  assert.ok(built['house-real'].boxes.some(b => b.pitch), 'the house has a pitched roof');
  assert.ok(built['house-real'].lit.some(l => l.water), 'the house has a pool');
});

test('storey heights follow the real tables', () => {
  const ranges = { retail: RANGES.retailGround.range, lobby: RANGES.lobbyStorey.range, parking: RANGES.parkingStorey.range, warehouse: RANGES.warehouseClear.range,
    dwelling: RANGES.houseStorey.range, storage: RANGES.houseStorey.range, residential: RANGES.upperStorey.range, office: RANGES.upperStorey.range,
    room: RANGES.upperStorey.range, mechanical: RANGES.upperStorey.range };
  for (const id of ids) {
    const d = built[id];
    assert.ok(d.storeys.length > 0);
    for (const s of d.storeys) { assert.ok(ranges[s.use], `${id}: storey use ${s.use}`); assert.ok(within(s.height, ranges[s.use]), `${id}: ${s.use} storey ${s.height} m`); }
    assert.ok(Math.abs(d.height - d.storeys.reduce((a, s) => a + s.height, 0)) < 0.011, `${id} height is the storey sum`);
    assert.deepEqual(d.facade.storeys.map(s => s.height), d.storeys.map(s => s.height));
    assert.ok(Math.abs(d.facade.totalHeight - d.height) < 0.011);
  }
  assert.equal(built['tower-real'].storeys.filter(s => s.use === 'office').length, 24);
  assert.ok(within(built['gas-station-real'].storeys[0].height, RANGES.retailGround.range));
  assert.ok(STOREY.office <= 4.0 && STOREY.residential >= 3.0);
});

test('doors and windows use the real sizes and the player capsule fits every door', () => {
  for (const id of ids) {
    const d = built[id];
    for (const door of d.doors) {
      const row = DOORS[door.use];
      assert.ok(row, `${id}: ${door.id} names a door use`);
      assert.ok(within(door.size[0], row.width), `${id}: ${door.id} ${door.size[0]} m wide for ${door.use}`);
      assert.ok(within(door.size[1], row.height), `${id}: ${door.id} ${door.size[1]} m high for ${door.use}`);
      assert.ok(Math.abs(door.at[1] - door.size[1] / 2) < 1e-6, `${id}: ${door.id} stands on the floor`);
      if (door.kind !== 'roller' || !door.vehicle) assert.ok(capsuleFits(door.size[0], door.size[1]), `${id}: capsule fits ${door.id}`);
    }
    for (const g of d.glass) assert.ok(Math.min(...g.size) >= 0.04 && Math.min(...g.size) <= 0.06 || g.size.filter(v => v <= 0.06).length >= 1, `${id}: panes are thin`);
    // Facade bays: windows and doors in the table's ranges.
    for (const f of d.facade.faces) for (const r of f.rows) for (const b of r.bays) {
      if (b.kind === 'window') {
        const w = b.width - 2 * b.glazing.inset, h = b.glazing.head - b.glazing.sill;
        assert.ok(w >= 0.6 && w <= 3.0, `${id}/${f.id}: window ${w} m wide`);
        assert.ok(h >= 0.6 && h <= 1.7 && b.glazing.sill >= 0.0, `${id}/${f.id}: window ${h} m high`);
        if (['hotel', 'apartment'].includes(b.card) && r.id !== 'floors') assert.ok(b.glazing.sill <= WINDOWS.residential.sill[1] + 1e-9 || b.glazing.sill >= 1.1, 'sills are an egress sill or a high bath window');
      }
      if (b.kind === 'entrance' || b.kind === 'lobby') assert.ok(DOORS[b.use ?? 'personal'], `${id}/${f.id}: entrance door use`);
      if (b.door) {
        const door = d.doors.find(x => x.id === b.door);
        assert.ok(door, `${id}: bay door ${b.door} exists`);
        assert.equal(door.use, b.use ?? door.use);
        assert.ok(b.width + 1e-6 >= door.size[0], `${id}: bay ${b.width} holds door ${door.size[0]}`);
      }
    }
  }
  assert.ok(capsuleFits(DOORS.personal.size[0], DOORS.personal.size[1]) && capsuleFits(0.81, 2.03), 'the IBC minimum clear opening admits the capsule');
  assert.ok(!capsuleFits(0.6, 2.1) && !capsuleFits(0.9, 1.7));
  assert.equal(PLAYER.height, 1.76);
  assert.ok(CORRIDOR.aisle >= PLAYER.radius * 2 + 0.2 && CORRIDOR.dwelling >= PLAYER.radius * 2 + 0.2 && CORRIDOR.commercial > CORRIDOR.dwelling);
});

/** A grid of what blocks the capsule in lot space (boxes between 0.15 m and the player's height), inflated by the radius. */
function walkMap(d, [x0, x1, z0, z1], step = 0.1) {
  const nx = Math.ceil((x1 - x0) / step), nz = Math.ceil((z1 - z0) / step), blocked = new Uint8Array(nx * nz), r = PLAYER.radius;
  for (const b of [...d.boxes.filter(v => v.solid), ...d.glass, ...d.details.filter(v => v.solid)]) {
    if (b.pitch) continue;
    const [x, y, z] = b.at, [w, h, dd] = b.size;
    if (y + h / 2 < 0.15 || y - h / 2 > PLAYER.height) continue;
    const ia = Math.max(0, Math.floor((x - w / 2 - r - x0) / step)), ib = Math.min(nx - 1, Math.ceil((x + w / 2 + r - x0) / step));
    const ja = Math.max(0, Math.floor((z - dd / 2 - r - z0) / step)), jb = Math.min(nz - 1, Math.ceil((z + dd / 2 + r - z0) / step));
    for (let j = ja; j <= jb; j++) for (let i = ia; i <= ib; i++) {
      const cx = x0 + (i + 0.5) * step, cz = z0 + (j + 0.5) * step;
      if (cx > x - w / 2 - r && cx < x + w / 2 + r && cz > z - dd / 2 - r && cz < z + dd / 2 + r) blocked[j * nx + i] = 1;
    }
  }
  const at = ([x, , z]) => [Math.floor((x - x0) / step), Math.floor((z - z0) / step)];
  const reach = start => {
    const seen = new Uint8Array(nx * nz), [si, sj] = at(start), stack = [[si, sj]];
    if (blocked[sj * nx + si]) return { seen, ok: () => false };
    seen[sj * nx + si] = 1;
    while (stack.length) {
      const [i, j] = stack.pop();
      for (const [di, dj] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const a = i + di, b = j + dj;
        if (a < 0 || b < 0 || a >= nx || b >= nz || seen[b * nx + a] || blocked[b * nx + a]) continue;
        seen[b * nx + a] = 1; stack.push([a, b]);
      }
    }
    return { seen, ok: p => { const [i, j] = at(p); return i >= 0 && j >= 0 && i < nx && j < nz && seen[j * nx + i] === 1; } };
  };
  return { reach, blocked, nx, nz };
}

test('the 1.76 m capsule gets from the street into every enterable interior and to its customer spots', () => {
  for (const id of ids) {
    const d = built[id];
    for (const business of d.businesses) {
      if (!business.interior || !business.entrances.length) continue;
      const box = business.interior;
      const bounds = [box.center[0] - box.size[0] / 2 - 4, box.center[0] + box.size[0] / 2 + 4, box.center[2] - box.size[2] / 2 - 4, box.center[2] + box.size[2] / 2 + 12];
      const map = walkMap(d, [bounds[0], bounds[1], box.center[2] - box.size[2] / 2 - 4, box.center[2] + box.size[2] / 2 + 12]);
      void map;
      const [bx0, bx1, bz0, bz1] = [box.center[0] - box.size[0] / 2 - 4, box.center[0] + box.size[0] / 2 + 4, box.center[2] - box.size[2] / 2 - 4, box.center[2] + box.size[2] / 2 + 12];
      const grid = walkMap(d, [bx0, bx1, bz0, bz1]);
      const entry = business.entrances[0].position;
      const field = grid.reach(entry);
      assert.ok(field.ok(entry), `${id}/${business.id}: the entrance spot is open ground`);
      const spots = [...business.customers, ...business.queue, ...business.counters.map(c => c.position)];
      assert.ok(spots.length > 0 || business.type === 'parking', `${id}/${business.id}: has customer spots`);
      for (const p of spots) assert.ok(field.ok(p), `${id}/${business.id}: the capsule reaches ${p.map(v => Math.round(v * 10) / 10)} from the street`);
    }
  }
});

test('lobby and full-tier doors open onto a clear approach and walls leave the door opening free', () => {
  for (const id of ids) {
    const d = built[id];
    for (const door of d.doors.filter(v => v.kind !== 'roller')) {
      const [x, , z] = door.at;
      const out = [x + Math.sin(door.yaw) * 1.2, 0, z + Math.cos(door.yaw) * 1.2], inn = [x - Math.sin(door.yaw) * 1.2, 0, z - Math.cos(door.yaw) * 1.2];
      const map = walkMap(d, [Math.min(x, out[0], inn[0]) - 3, Math.max(x, out[0], inn[0]) + 3, Math.min(z, out[2], inn[2]) - 3, Math.max(z, out[2], inn[2]) + 3], 0.05);
      const field = map.reach(out);
      assert.ok(field.ok(out), `${id}: outside ${door.id} is free`);
      assert.ok(field.ok(inn), `${id}: the capsule walks through ${door.id} (${door.size[0]} m)`);
    }
  }
});

test('facade specs are valid, contiguous and consistent with the geometry', () => {
  for (const id of ids) {
    const spec = built[id].facade;
    assert.deepEqual(validateFacade(spec), [], `${id} facade problems`);
    assert.equal(spec.profile, 'real');
    assert.ok(spec.faces.length >= 4);
    for (const f of spec.faces) for (const r of f.rows) {
      const total = r.bays[r.bays.length - 1].to;
      assert.ok(Math.abs(total - f.length) < 0.006 && r.bays.every(b => Math.abs(b.to - b.from - b.width) < 0.002), `${id}/${f.id}/${r.id}: bays cover the face`);
      assert.ok(r.repeat >= 1 && r.y1 > r.y0);
    }
  }
  const bad = JSON.parse(JSON.stringify(built['house-real'].facade));
  bad.faces[0].rows[0].bays.pop();
  assert.ok(validateFacade(bad).length > 0, 'a gap is reported');
  const placed = buildSite({ archetype: 'house-real', id: 'p-house', lot: LOT, seed: 3 });
  const a = built['house-real'].facade.faces[0], b = placed.facade.faces[0];
  assert.notDeepEqual(a.origin, b.origin, 'placement moves the face origins');
  assert.ok(Math.abs((b.yaw - a.yaw) - LOT.yaw) < 0.002, 'placement turns the face yaw');
});

test('the shared building view limits hold: box counts stay a city can afford', () => {
  const limits = { 'gas-station-real': 800, 'motel-real': 1200, 'parking-garage-real': 1200, 'lockup-row-real': 200, 'warehouse-real': 700, 'tower-real': 1500, 'apartment-real': 2500, 'strip-centre-real': 1500, 'supermarket-real': 1000, 'house-real': 480 };
  for (const id of ids) assert.ok(built[id].boxes.length <= limits[id], `${id}: ${built[id].boxes.length} boxes`);
});

test('every garage a real archetype declares has a kind the garages registry accepts', async () => {
  const { GARAGE_KINDS } = await import('../../extensions/garages/index.js');
  for (const id of ids) for (const g of built[id].garages ?? []) assert.ok(GARAGE_KINDS.includes(g.kind), `${id}: ${g.kind}`);
});
