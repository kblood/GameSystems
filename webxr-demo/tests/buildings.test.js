import test from 'node:test';
import assert from 'node:assert/strict';
import {
  ARCHETYPES, BUSINESS_TYPES, BUSINESS_SLOT_SCHEMA, DENIED, buildSite, createNamer, createShell, createBuildingRuntime,
  createPropertyLedger, emptyDescriptor, generate, insideFootprint, isAllowed, layoutAtlas, lightLevel, openAt, paintAtlas,
  placeDescriptor, seeded, lotTransform,
} from '../../extensions/buildings/index.js';

const LOT = { x: -168, y: 0.16, z: -72, yaw: Math.PI / 2 };
const allPoints = value => {
  const out = [];
  const walk = v => { if (Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number')) out.push(v); else if (Array.isArray(v)) v.forEach(walk); else if (v && typeof v === 'object') Object.values(v).forEach(walk); };
  walk(value);
  return out;
};

test('every archetype generates deterministically with finite geometry and original names', () => {
  for (const archetype of Object.keys(ARCHETYPES)) {
    const a = buildSite({ archetype, id: `t-${archetype}`, lot: LOT, seed: 7 });
    const b = buildSite({ archetype, id: `t-${archetype}`, lot: LOT, seed: 7 });
    assert.deepEqual(a, b, `${archetype} is deterministic`);
    assert.ok(a.boxes.length > 5, `${archetype} has a shell`);
    for (const p of allPoints(a)) assert.ok(p.every(Number.isFinite), `${archetype} finite`);
    for (const box of [...a.boxes, ...a.details, ...a.glass, ...a.lit, ...a.pools]) assert.ok(box.size.every(v => v > 0), `${archetype} positive sizes`);
    // Every glowing part belongs to a declared light group, and every downlit room has its floor pool.
    const groups = new Set(a.lights.map(light => light.id));
    for (const part of [...a.lit, ...a.glass, ...a.pools]) if (part.light) assert.ok(groups.has(part.light), `${archetype}: ${part.light} declared`);
    assert.ok(a.pools.length > 0, `${archetype} has light pools`);
    for (const pool of a.pools) assert.ok(pool.light && pool.level > 0 && pool.level <= 1, `${archetype} pool light and level`);
    assert.ok(isAllowed(a.name), `${a.name} passes the deny-list`);
    for (const sign of a.signs) assert.ok(isAllowed(sign.text), `sign ${sign.text}`);
    const c = buildSite({ archetype, id: `t-${archetype}`, lot: LOT, seed: 8 });
    assert.ok(c.name !== a.name || JSON.stringify(c.boxes) !== JSON.stringify(a.boxes), `${archetype} varies with the seed`);
  }
});

test('namer never emits denied words and keeps names unique', () => {
  const namer = createNamer(seeded(3));
  const names = new Set();
  for (let i = 0; i < 60; i++) names.add(namer.name(BUSINESS_TYPES[i % BUSINESS_TYPES.length]));
  assert.equal(names.size, 60);
  for (const name of names) for (const word of DENIED) assert.ok(!name.toLowerCase().includes(word), `${name} contains ${word}`);
  assert.equal(isAllowed('Quick Shell Fuel'), false);
  // The first dozen names in a city use a dozen different place words.
  const fresh = createNamer(seeded(11));
  const places = Array.from({ length: 12 }, (_, i) => fresh.name(BUSINESS_TYPES[i]).split(' ')[0]);
  assert.equal(new Set(places).size, 12);
});

test('walls split around openings into piers, sills and lintels', () => {
  const d = emptyDescriptor('w', 'test');
  const s = createShell(d);
  s.wall(0, 0, 10, 0, 0, 3, 0.2, '#fff', [{ from: 2, to: 4, bottom: 1, top: 2 }, { from: 6, to: 8, bottom: 0, top: 2.5 }]);
  // pier 0–2, sill and lintel 2–4, pier 4–6, lintel 6–8 (door: no sill), pier 8–10.
  assert.equal(d.boxes.length, 6);
  const area = d.boxes.reduce((sum, b) => sum + b.size[0] * b.size[1], 0);
  assert.ok(Math.abs(area - (30 - 2 - 5)) < 1e-6, 'wall area minus the openings');
  for (const b of d.boxes) assert.equal(b.size[2], 0.2);
});

test('slabs leave holes and ramps meet both ends', () => {
  const d = emptyDescriptor('s', 'test');
  const s = createShell(d);
  s.slab(-10, 10, -10, 10, 3, 0.3, '#ccc', [{ x0: 4, x1: 8, z0: -5, z1: 5 }]);
  const area = d.boxes.reduce((sum, b) => sum + b.size[0] * b.size[2], 0);
  assert.ok(Math.abs(area - (400 - 40)) < 1e-6);
  for (const b of d.boxes) {
    const covers = b.at[0] > 4 && b.at[0] < 8 && Math.abs(b.at[2]) < 5 - b.size[2] / 2 + 1e-6;
    assert.ok(!covers, 'nothing over the hole');
  }
  const ramp = s.ramp(6, 4, 9, 0, -7, 3, 0.3, '#aaa');
  // Top surface endpoints: centre + normal·t/2 ± along·length/2.
  const pitch = ramp.pitch, along = [0, Math.sin(-pitch), Math.cos(-pitch)], normal = [0, Math.cos(pitch), Math.sin(pitch)];
  const top = ramp.at.map((v, i) => v + normal[i] * 0.15);
  const ends = [-1, 1].map(k => top.map((v, i) => v + along[i] * k * ramp.size[2] / 2));
  ends.sort((p, q) => p[2] - q[2]);
  assert.ok(Math.abs(ends[0][2] + 7) < 0.01 && Math.abs(ends[0][1] - 3) < 0.01, `low-z end at y 3: ${ends[0]}`);
  assert.ok(Math.abs(ends[1][2] - 9) < 0.01 && Math.abs(ends[1][1]) < 0.01, `high-z end at y 0: ${ends[1]}`);
});

test('placement rotates points and yaws and keeps sizes', () => {
  const d = generate('safehouse-garage', 'home', { random: seeded(1), name: 'Wren Garage' });
  const placed = placeDescriptor(d, { x: 100, y: 0.16, z: 50, yaw: Math.PI / 2 });
  const t = lotTransform({ x: 100, y: 0.16, z: 50, yaw: Math.PI / 2 });
  assert.deepEqual(t.point([0, 0, 1]).map(v => Math.round(v * 1000) / 1000), [101, 0.16, 50], 'lot +z faces +x');
  assert.deepEqual(placed.boxes[0].size, d.boxes[0].size);
  assert.equal(placed.garages[0].slots[0].yaw, Math.round((d.garages[0].slots[0].yaw + Math.PI / 2) * 1000) / 1000);
  assert.ok(insideFootprint(placed, 100, 50) && !insideFootprint(placed, 120, 50));
  assert.throws(() => placeDescriptor(placed, { x: 0, z: 0 }), /already placed/);
  assert.equal(d.lot, undefined, 'lot-space descriptor untouched');
});

test('business slots follow the contract', () => {
  const required = ['schema', 'id', 'building', 'type', 'name', 'entrances', 'counters', 'service', 'queue', 'staff', 'customers', 'stock', 'seats', 'robbery', 'hours', 'lights'];
  let total = 0;
  for (const archetype of Object.keys(ARCHETYPES)) {
    const placed = buildSite({ archetype, id: `b-${archetype}`, lot: LOT });
    for (const slot of placed.businesses) {
      total++;
      for (const key of required) assert.ok(key in slot, `${slot.id} has ${key}`);
      assert.equal(slot.schema, BUSINESS_SLOT_SCHEMA);
      assert.ok(BUSINESS_TYPES.includes(slot.type), slot.type);
      assert.ok(ARCHETYPES[archetype].businesses.includes(slot.type));
      for (const light of slot.lights) assert.ok(placed.lights.some(l => l.id === light), `${slot.id} light ${light}`);
      for (const e of slot.entrances) if (e.door) assert.ok(placed.doors.some(d => d.id === e.door), `${slot.id} door ${e.door}`);
      if (slot.interior) assert.ok(slot.counters.length + slot.service.length > 0 && slot.staff.length > 0, `${slot.id} is staffed`);
    }
  }
  assert.ok(total >= 4);
  const fuel = buildSite({ archetype: 'gas-station', id: 'g', lot: LOT }).businesses.find(b => b.type === 'fuel');
  assert.equal(fuel.service.length, 4);
  assert.ok(fuel.service.every(s => s.vehicle && s.kind === 'pump'));
});

test('hours cross midnight and light levels follow darkness and trading', () => {
  assert.equal(openAt({ always: true }, 3), true);
  assert.equal(openAt({ open: 16, close: 2 }, 1), true);
  assert.equal(openAt({ open: 16, close: 2 }, 2.5), false);
  assert.equal(openAt({ open: 16, close: 2 }, 15.9), false);
  assert.equal(openAt({ open: 11, close: 24 }, 23.5), true);
  assert.equal(openAt({ open: 9, close: 17 }, 17), false);
  assert.equal(lightLevel('sign', 0, true), 0);
  assert.equal(lightLevel('sign', 1, true), 1);
  assert.ok(lightLevel('sign', 1, false) > 0 && lightLevel('sign', 1, false) < 0.2, 'faint glow when shut');
  assert.equal(lightLevel('interior', 1, false), 0);
  assert.equal(lightLevel('canopy', 1, false), 1, 'canopy ignores trading');
});

function world({ owned = new Set() } = {}) {
  const events = [], doorStates = new Map(), lights = new Map();
  const runtime = createBuildingRuntime({
    emit: (type, detail) => events.push([type, detail]), owns: id => owned.has(id),
    onDoor: (door, openness, passable) => doorStates.set(door.id, { openness, passable }), onLight: (id, level) => lights.set(id, level),
  });
  return { runtime, events, doorStates, lights, owned };
}

test('doors open on approach, respect locks and hold a blocker until passable', () => {
  const { runtime, events, doorStates } = world();
  const station = buildSite({ archetype: 'gas-station', id: 'gs', lot: { x: 0, y: 0, z: 0, yaw: 0 } });
  runtime.add(station);
  const door = station.doors.find(d => d.id === 'gs:store-door');
  runtime.frame({ hour: 14, dark: 0, viewer: [door.at[0], 0.9, door.at[2] + 1] });
  for (let i = 0; i < 30; i++) runtime.step(1 / 30);
  assert.equal(runtime.doors.state(door.id).openness, 1);
  assert.equal(doorStates.get(door.id).passable, true);
  assert.ok(events.some(([t, d]) => t === 'door:opened' && d.door === door.id));
  runtime.frame({ viewer: [door.at[0], 0.9, door.at[2] + 12] });
  for (let i = 0; i < 30; i++) runtime.step(1 / 30);
  assert.equal(runtime.doors.state(door.id).openness, 0);
  assert.equal(doorStates.get(door.id).passable, false);
  // A locked door refuses the approach, once per approach.
  runtime.doors.lock(door.id, true);
  runtime.frame({ viewer: [door.at[0], 0.9, door.at[2] + 1] });
  for (let i = 0; i < 10; i++) runtime.step(1 / 30);
  assert.equal(runtime.doors.state(door.id).openness, 0);
  assert.equal(events.filter(([t, d]) => t === 'door:locked' && d.door === door.id).length, 1);
  runtime.doors.lock(door.id, null);
  // The staff door is always locked and never automatic: only a forced open moves it.
  const staff = station.doors.find(d => d.lock === 'always');
  runtime.frame({ viewer: [staff.at[0], 0.9, staff.at[2] - 1] });
  for (let i = 0; i < 10; i++) runtime.step(1 / 30);
  assert.equal(runtime.doors.state(staff.id).openness, 0);
  assert.equal(runtime.doors.open(staff.id), false);
  assert.equal(runtime.doors.open(staff.id, { force: true }), true);
});

test('owner doors open only for the owner; hours doors lock when the business shuts', () => {
  const owned = new Set();
  const { runtime, events } = world({ owned });
  const lockups = buildSite({ archetype: 'lockup-garage', id: 'lu', lot: { x: 0, y: 0, z: 0, yaw: 0 } });
  runtime.add(lockups);
  const door = lockups.doors[0];
  runtime.frame({ hour: 12, viewer: [door.at[0], 0.9, door.at[2] + 3], vehicle: true });
  for (let i = 0; i < 10; i++) runtime.step(0.1);
  assert.equal(runtime.doors.state(door.id).openness, 0);
  assert.ok(events.some(([t]) => t === 'door:locked'));
  owned.add(door.property);
  runtime.refresh();
  for (let i = 0; i < 30; i++) runtime.step(0.1);
  assert.equal(runtime.doors.state(door.id).openness, 1, 'roller opens for the owner in a car');

  const motel = buildSite({ archetype: 'motel', id: 'mo', lot: { x: 100, y: 0, z: 0, yaw: 0 } });
  runtime.add(motel);
  const office = 'mo:office';
  runtime.setHours(office, { open: 7, close: 22 });
  runtime.frame({ hour: 23, viewer: [0, 0, 500] });
  runtime.step(0.1);
  assert.equal(runtime.isOpen(office), false);
  assert.ok(events.some(([t, d]) => t === 'business:closed' && d.business === office));
  assert.equal(runtime.doors.state('mo:office-door').locked, true);
  runtime.setOpen(office, true);
  assert.equal(runtime.doors.state('mo:office-door').locked, false);
  // Closing time with a customer inside: the door still lets them out, and keeps the street out.
  runtime.setOpen(office, false);
  const officeCell = motel.cells.find(cell => cell.id === office), officeDoor = motel.doors.find(d => d.id === 'mo:office-door');
  runtime.frame({ hour: 23, viewer: [officeCell.center[0], 0.9, officeCell.center[2]] });
  for (let i = 0; i < 3; i++) runtime.step(0.1);
  runtime.frame({ hour: 23, viewer: [officeDoor.at[0], 0.9, officeDoor.at[2] - 0.8] });
  for (let i = 0; i < 20; i++) runtime.step(0.1);
  assert.equal(runtime.doors.state('mo:office-door').openness, 1, 'opens from inside after hours');
  runtime.frame({ hour: 23, viewer: [officeDoor.at[0], 0.9, officeDoor.at[2] + 6] });
  for (let i = 0; i < 20; i++) runtime.step(0.1);
  runtime.frame({ hour: 23, viewer: [officeDoor.at[0], 0.9, officeDoor.at[2] + 1.5] });
  for (let i = 0; i < 20; i++) runtime.step(0.1);
  assert.equal(runtime.doors.state('mo:office-door').openness, 0, 'stays shut from the street');
});

test('cells raise enter/leave with hysteresis; spawns follow the tier', () => {
  const { runtime, events } = world();
  const station = buildSite({ archetype: 'gas-station', id: 'gs', lot: { x: 0, y: 0, z: 0, yaw: Math.PI / 2 } });
  runtime.add(station);
  // Every placed door and sign carries a world yaw (the lot's turn plus its local one), so a host can orient its leaf.
  assert.ok(station.doors.every(d => Math.abs(d.yaw - Math.PI / 2) < 1e-3 || Math.abs(Math.abs(d.yaw) - Math.PI / 2) < 1e-3), 'door yaw follows the lot');
  const cell = station.cells[0];
  runtime.frame({ hour: 12, viewer: cell.center });
  runtime.step(0.016);
  assert.deepEqual(runtime.inside(), { building: 'gs', cell: cell.id });
  runtime.frame({ viewer: [cell.center[0], cell.center[1], cell.center[2]] });
  runtime.step(0.016);
  assert.equal(events.filter(([t]) => t === 'building:entered').length, 1);
  runtime.frame({ viewer: [cell.center[0] + 60, cell.center[1], cell.center[2]] });
  runtime.step(0.016);
  assert.equal(runtime.inside(), null);
  assert.equal(events.filter(([t]) => t === 'building:left').length, 1);
  // A viewer given at the feet, standing on the floor (or a hair below it), is inside; one a storey down is not.
  const floor = cell.center[1] - cell.size[1] / 2;
  runtime.frame({ viewer: [cell.center[0], floor - 0.02, cell.center[2]] });
  runtime.step(0.016);
  assert.deepEqual(runtime.inside(), { building: 'gs', cell: cell.id });
  runtime.frame({ viewer: [cell.center[0] + 60, floor, cell.center[2]] });
  runtime.step(0.016);
  runtime.frame({ viewer: [cell.center[0], floor - 3, cell.center[2]] });
  runtime.step(0.016);
  assert.equal(runtime.inside(), null);
  runtime.setQuality('high');
  const high = runtime.spawns('gs');
  runtime.setQuality('minimal');
  const minimal = runtime.spawns('gs');
  assert.ok(high.length > minimal.length && minimal.length >= 1);
  assert.ok(minimal.every(s => s.role === 'staff'));
  runtime.setQuality('medium');
  assert.equal(runtime.quality, 'mid');
});

test('lights report only on change', () => {
  const { runtime, lights } = world();
  runtime.add(buildSite({ archetype: 'parking-garage', id: 'pg', lot: { x: 0, y: 0, z: 0, yaw: 0 } }));
  runtime.frame({ hour: 12, dark: 0 }); runtime.step(0.016);
  assert.equal(lights.get('pg:sign'), 0);
  let calls = 0;
  const counting = createBuildingRuntime({ onLight: () => calls++ });
  counting.add(buildSite({ archetype: 'parking-garage', id: 'pg', lot: { x: 0, y: 0, z: 0, yaw: 0 } }));
  const base = calls;
  for (let i = 0; i < 20; i++) { counting.frame({ dark: 1 }); counting.step(0.016); }
  assert.equal(calls - base, 3, 'three groups (decks, sign, stair) changed once each');
  runtime.frame({ dark: 1 }); runtime.step(0.016);
  assert.equal(lights.get('pg:sign'), 1);
});

test('property ledger: buy, rent lapses, safehouse, checkpoint round-trip and rollback', () => {
  let day = 0;
  const events = [];
  const ledger = createPropertyLedger({ today: () => day, emit: (t, d) => events.push([t, d]) });
  ledger.add({ id: 'room', kind: 'rent', rentPerDay: 120, safehouse: true });
  ledger.add({ id: 'unit', kind: 'buy', price: 12000 });
  ledger.add({ id: 'home', kind: 'free', safehouse: true });
  assert.equal(ledger.owns('home'), true);
  assert.deepEqual(ledger.quote('unit'), { action: 'buy', price: 12000 });
  assert.equal(ledger.quote('room', { days: 3 }).price, 360);
  ledger.buy('unit');
  ledger.rent('room', { days: 2 });
  assert.equal(ledger.setSafehouse('room'), true);
  assert.equal(ledger.setSafehouse('unit'), false, 'no bed');
  const saved = ledger.capture();
  day = 2.5; ledger.step();
  assert.equal(ledger.owns('room'), false);
  assert.equal(ledger.safehouse(), null);
  assert.ok(events.some(([t]) => t === 'property:lapsed'));
  day = 1;
  ledger.restore(saved);
  assert.equal(ledger.owns('room'), true);
  assert.equal(ledger.safehouse(), 'room');
  assert.throws(() => ledger.prepareRestore({ schema: 'gamesystems.property.v1', properties: [{ id: 'x', owned: 'yes', paidUntil: 0 }] }));
  assert.equal(ledger.owns('unit'), true, 'a bad save leaves state alone');
  ledger.restore(null);
  assert.equal(ledger.owns('unit'), false);
  assert.equal(ledger.owns('home'), true, 'free property survives a reset');
});

test('sign atlas packs unique faces and paints through an injected context', () => {
  const signs = ['gas-station', 'motel', 'parking-garage'].flatMap(a => buildSite({ archetype: a, id: a, lot: LOT }).signs);
  const atlas = layoutAtlas([...signs, ...signs]);
  assert.equal(atlas.overflow.length, 0);
  assert.ok(atlas.entries.size <= signs.length);
  assert.ok((atlas.height & (atlas.height - 1)) === 0, 'power-of-two height');
  const rects = [...atlas.entries.values()];
  for (const a of rects) {
    assert.ok(a.uv[0] >= 0 && a.uv[2] <= 1 && a.uv[1] >= 0 && a.uv[3] <= 1);
    for (const b of rects) if (a !== b) assert.ok(a.x + a.w <= b.x || b.x + b.w <= a.x || a.y + a.h <= b.y || b.y + b.h <= a.y, 'no overlap');
  }
  const calls = [];
  const ctx = new Proxy({}, { get: (_, key) => key === 'measureText' ? text => ({ width: text.length * 10 }) : (...args) => calls.push([key, ...args]), set: () => true });
  paintAtlas(ctx, atlas);
  assert.equal(calls.filter(([k]) => k === 'fillText').length, atlas.entries.size);
});

test('a full sign atlas lowers its density instead of dropping signs', () => {
  const signs = Array.from({ length: 60 }, (_, i) => ({ style: 'box', text: `SIGN ${i}`, size: [8, 0.9, 0.04], background: '#1d2a36', color: '#f3ead6' }));
  const roomy = layoutAtlas(signs, { width: 2048, maxHeight: 4096 });
  assert.equal(roomy.pixelsPerMetre, 96, 'room enough: full density');
  const tight = layoutAtlas(signs, { width: 1024, maxHeight: 1024 });
  assert.equal(tight.overflow.length, 0, 'every face placed');
  assert.equal(tight.entries.size, 60);
  assert.ok(tight.pixelsPerMetre < 96 && tight.pixelsPerMetre >= 32, `density stepped down to ${tight.pixelsPerMetre}`);
  const hopeless = layoutAtlas(signs, { width: 256, maxHeight: 256 });
  assert.equal(hopeless.pixelsPerMetre, 32, 'stops at the floor');
  assert.ok(hopeless.overflow.length > 0, 'and reports what still does not fit');
});

test('the business extension binds every kit business slot', async () => {
  const { createBusinessSystem } = await import('../../extensions/business/system.js');
  const system = createBusinessSystem({ random: () => 0.5 });
  for (const archetype of Object.keys(ARCHETYPES)) {
    for (const slot of buildSite({ archetype, id: `k-${archetype}`, lot: LOT }).businesses) assert.ok(system.register(slot), slot.id);
  }
  const fuel = system.get('k-gas-station:fuel');
  assert.ok(fuel);
  assert.ok(system.nearestService(fuel.slot.service[0].position, 'pump'), 'pumps are service points');
  for (let i = 0; i < 20; i++) system.update(0.5);
});

test('storefront row: walk-in units keep their doors, counter zones and mirror spots clear', () => {
  const units = [
    { id: 'guns', type: 'gun-store', from: -14.2, to: -7.0, door: -10.85, anchor: -1.78, hours: { open: 9, close: 21 }, slot: { kiosk: 'armory' } },
    { id: 'cuts', type: 'barber', from: -7.0, to: -0.6, door: -4.6, anchor: -0.55, mirror: -2.37, hours: { always: true } },
    { id: 'mart', type: 'convenience', from: -0.6, to: 7.4, door: 3.4, anchor: -0.75 },
    { id: 'threads', type: 'clothing', from: 7.4, to: 14.2, door: 10.9, anchor: -0.4, mirror: -2.37, hours: { always: true } },
  ];
  const d = generate('storefront-row', 'row', { random: seeded(3), name: 'Test Block', units });
  const solids = [...d.boxes.filter(b => b.solid), ...d.details.filter(b => b.solid)];
  const blocked = (x0, x1, z0, z1, y0 = 0.05, y1 = 2) => solids.filter(b => {
    const [x, y, z] = b.at, [w, h, dd] = b.size;
    return !b.pitch && x + w / 2 > x0 && x - w / 2 < x1 && z + dd / 2 > z0 && z - dd / 2 < z1 && y + h / 2 > y0 && y - h / 2 < y1;
  });
  const lights = new Set(d.lights.map(l => l.id));
  for (const u of units) {
    const door = d.doors.find(item => item.id === `row:${u.id}-door`);
    assert.ok(door && door.kind === 'hinge' && door.lock === 'hours' && door.business === `row:${u.id}`, `${u.id} door`);
    assert.equal(door.at[0], u.door, `${u.id} door on its x`);
    // The way in: from the canopy through the door to the room's middle.
    assert.deepEqual(blocked(u.door - 0.5, u.door + 0.5, -0.2, 4.2).filter(b => b.at[2] > 2.4 || b.at[2] < 2.0 || Math.abs(b.at[0] - u.door) < 0.55), [], `${u.id} door path`);
    const cell = d.cells.find(c => c.id === `row:${u.id}`);
    assert.ok(cell && lights.has(cell.light), `${u.id} cell names its light`);
    const slot = d.businesses.find(b => b.id === `row:${u.id}`);
    assert.equal(slot.type, u.type);
    if (u.hours) assert.deepEqual(slot.hours, u.hours);
  }
  assert.equal(d.businesses.find(b => b.id === 'row:guns').kiosk, 'armory', 'slot extras pass through');
  // Each shop is its own room: a solid party wall closes every unit line from the back wall to the front wall.
  for (const x of [-7.0, -0.6, 7.4]) {
    const wall = solids.filter(b => Math.abs(b.at[0] - x) < 0.01 && b.size[0] >= 0.15 && b.at[1] - b.size[1] / 2 <= 0.01 && b.at[1] + b.size[1] / 2 >= 3);
    const span = wall.reduce((sum, b) => sum + b.size[2], 0);
    assert.ok(span > 6.4, `party wall at x ${x}: ${span.toFixed(2)} m`);
  }
  // Counter trades: the customer side of the counter is free (the host's hit zones live there).
  assert.deepEqual(blocked(-13.8, -7.9, -1.38 + 0.02, 1.6), [], 'armory customer zone');
  assert.deepEqual(blocked(1.22, 5.58, -0.42 + 0.02, 1.2), [], 'market customer zone');
  const mart = d.businesses.find(b => b.id === 'row:mart');
  assert.deepEqual(mart.staff[0].position, [3.4, 0, -1.6], 'clerk behind the counter');
  // Mirror spots: the walk-in area is free and nothing at all stands between the mirror plane and the customer.
  for (const [id, x, half, spot] of [['cuts', -4.6, 1.45, -0.55], ['threads', 10.9, 1.75, -0.4]]) {
    assert.deepEqual(blocked(x - half, x + half, -1.95, 1.85), [], `${id} walk-in area`);
    const between = [...d.boxes, ...d.details].filter(b => !b.cover && b.at[1] > 0.05 && b.at[1] < 3.5
      && Math.abs(b.at[0] - x) < half && b.at[2] + b.size[2] / 2 > -2.37 && b.at[2] - b.size[2] / 2 < spot);
    assert.deepEqual(between, [], `${id}: nothing between the mirror plane and the spot`);
    const fitting = d.businesses.find(b => b.id === `row:${id}`).service.find(s => s.kind === 'mirror');
    assert.deepEqual(fitting.position, [x, 0, spot]);
  }
});

test('facade parts dress walls facing any way', async () => {
  const { faceFrame, hollowWindow } = await import('../../extensions/buildings/index.js');
  const plain = emptyDescriptor('w', 'test'), framed = emptyDescriptor('w', 'test');
  hollowWindow(createShell(plain), 2, 1.5, 4, 1.4, 1.3);
  hollowWindow(createShell(framed), 2, 1.5, null, 1.4, 1.3, { face: faceFrame('z', 4, 1) });
  assert.deepEqual(framed.boxes, plain.boxes, 'a +z frame matches the default');
  const west = emptyDescriptor('w', 'test');
  hollowWindow(createShell(west), 3, 1.5, null, 1.4, 1.3, { face: faceFrame('x', 10, -1) });
  const [frame] = west.boxes, curtain = west.boxes.at(-1);
  assert.ok(frame.at[0] < 10 && curtain.at[0] > 10, 'frame outside (-x), dark room inside');
  assert.equal(frame.at[2], 3);
  assert.ok(frame.size[2] > frame.size[0], 'sizes turn with the wall');
});
