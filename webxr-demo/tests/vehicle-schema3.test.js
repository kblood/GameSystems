import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadVehicleDefinition } from '../../extensions/vehicle/index.js';
import { CLASS_PART_KINDS, VEHICLE_CLASSES, validateSchema3Structure } from '../../extensions/vehicle/schema3.js';

const exported = name => JSON.parse(readFileSync(new URL(`../../export/vehicles/${name}`, import.meta.url), 'utf8'));
const suv = () => ({ raw: exported('halden_suv.vehicle.json'), seats: exported('halden_suv.seats.json') });
const upgrade = (raw, extra = {}) => ({ ...structuredClone(raw), schema: 3, ...extra });

test('every schema 1 and 2 definition reports class car and loads as before', () => {
  const { raw, seats } = suv();
  const v2 = loadVehicleDefinition(raw, seats);
  assert.equal(v2.schema, 2);
  assert.equal(v2.class, 'car');
  assert.ok(!('platform' in v2));
  assert.equal(loadVehicleDefinition(exported('aster_sedan.vehicle.json'), exported('aster_sedan.seats.json')).class, 'car');
});

test('a car at schema 3 is its schema 2 file plus metadata, with the same parts, dynamics, cargo and seats', () => {
  const { raw, seats } = suv();
  const v2 = loadVehicleDefinition(raw, seats);
  const authored = upgrade(raw, { class: 'car', platform: 'p1', description: 'Hero sedan' });
  authored.parts.hood = { ...authored.parts.hood, slot: 'hood', massKg: 11,
    joint: { type: 'hinge', axis: [1, 0, 0], limits: [-1.1, 0], latch: { strength: 800 } },
    attach: { breakImpulseNs: 2400, crushOpenM: 0.08, crushDetachM: 0.3, hingeBendNs: 900 },
    deform: { stiffness: 0.8, maxCrushM: 0.35, foldLines: [] }, zone: 'front', component: 'hood_panel', material: 'paint', repair: 'panel' };
  const v3 = loadVehicleDefinition(authored, seats);
  assert.equal(v3.schema, 3);
  assert.equal(v3.class, 'car');
  assert.equal(v3.platform, 'p1');
  assert.equal(v3.description, 'Hero sedan');
  assert.deepEqual(v3.dynamics, v2.dynamics);
  assert.deepEqual(v3.cargo, v2.cargo);
  assert.deepEqual(v3.seats, v2.seats);
  assert.equal(v3.parts.hood.massKg, 11);
  assert.equal(v3.parts.hood.joint.latch.strength, 800);
  assert.equal(v3.parts.hood.attach.breakImpulseNs, 2400);
  assert.ok(Object.isFrozen(v3.parts.hood.attach));
  // The schema 2 keys are unchanged.
  for (const [key, part] of Object.entries(v2.parts)) {
    const { slot, joint, massKg, attach, deform, zone, component, material, repair, ...base } = v3.parts[key];
    assert.deepEqual(base, part, key);
  }
});

test('schema 3 additions are validated: bad class, joint, attach and glass type are refused with their paths', () => {
  const { raw, seats } = suv();
  assert.throws(() => loadVehicleDefinition(upgrade(raw, { class: 'tank' }), seats), /class: must be one of/);
  const bad = (patch, pattern) => {
    const authored = upgrade(raw);
    Object.assign(authored.parts.hood, patch);
    assert.throws(() => loadVehicleDefinition(authored, seats), pattern);
  };
  bad({ joint: { type: 'weld' } }, /parts\.hood\.joint: type must be one of/);
  bad({ attach: { breakImpulseNs: -1 } }, /attach\.breakImpulseNs/);
  bad({ glass: 'plastic' }, /parts\.hood\.glass/);
  bad({ massKg: 'heavy' }, /parts\.hood\.massKg/);
  assert.deepEqual(validateSchema3Structure(upgrade(raw)).errors, []);
  assert.equal(validateSchema3Structure(null).ok, false);
});

test('an injected validator runs after the loader checks and can refuse a file', () => {
  const { raw, seats } = suv();
  const seen = [];
  const validateSchema3 = json => { seen.push(json.schema); return { ok: false, errors: [{ path: 'platform', message: 'unknown platform' }] }; };
  assert.throws(() => loadVehicleDefinition(upgrade(raw), seats, { validateSchema3 }), /platform: unknown platform/);
  assert.deepEqual(seen, [3]);
  // It is not consulted for schema 2 files.
  loadVehicleDefinition(raw, seats, { validateSchema3 });
  assert.deepEqual(seen, [3]);
});

test('a schema 3 car still needs the schema 2 body: two or four doors, one bonnet, one load opening', () => {
  const { raw, seats } = suv();
  const noHood = upgrade(raw);
  noHood.parts.hood.kind = 'fixed';
  assert.throws(() => loadVehicleDefinition(noHood, seats), /one hood/);
});

test('a bicycle loads without doors, a bonnet, a load opening, car dynamics or seat doors', () => {
  const bicycle = {
    schema: 3, class: 'bicycle', id: 'city_bike', platform: 'bicycle_city', dimensionsM: [0.6, 1.1, 1.8],
    parts: {
      fork: { node: 'Fork', kind: 'fork', side: null, pivot: [0, 0.75, 0.45], axis: [0, 1, 0], openAngleRad: 0.6, joint: { type: 'hinge', axis: [0, 1, 0], limits: [-0.6, 0.6] }, component: 'fork', massKg: 2.2 },
      chain: { node: 'Chain', kind: 'chain', side: 'right', pivot: [0.05, 0.3, 0], component: 'chain' },
      kickstand: { node: 'Kickstand', kind: 'kickstand', side: 'left', pivot: [-0.05, 0.12, -0.2], axis: [0, 0, 1], openAngleRad: 1.2 },
    },
    dynamics: { model: 'twowheel', massKg: 14 },
    fuel: { capacityL: 1, amountL: 0, kind: 'none' },
  };
  const seats = { schema: 'gamesystems.vehicle-seats.v1', seats: [
    { id: 'rider', position: [0, 0.95, -0.1], quaternion: [0, 0, 0, 1], entry: [0.6, 0, -0.1], exit: [0.7, 0, -0.1],
      pose: 'pedal', mountSide: 'left', ik: { handL: [0.2, 1.05, 0.4], handR: [-0.2, 1.05, 0.4], footL: [0.12, 0.3, 0], footR: [-0.12, 0.3, 0] },
      helmet: 'recommended', ejectable: true, carjack: 'knock_off' }] };
  const definition = loadVehicleDefinition(bicycle, seats);
  assert.equal(definition.class, 'bicycle');
  assert.equal(definition.cargo, null);
  assert.deepEqual(definition.dynamics, { model: 'twowheel', massKg: 14 });
  assert.equal(definition.parts.chain.axis[1], 1, 'a part that never opens may omit its axis');
  assert.equal(definition.parts.chain.openAngleRad, 0);
  const [rider] = definition.seats.seats;
  assert.ok(!('door' in rider));
  assert.equal(rider.pose, 'pedal');
  assert.equal(rider.carjack, 'knock_off');
  assert.deepEqual(rider.ik.footL, [0.12, 0.3, 0]);
});

test('the class and part kind lists the planning docs name are all accepted by the loader', () => {
  assert.deepEqual(VEHICLE_CLASSES.slice(0, 6), ['car', 'motorcycle', 'bicycle', 'boat', 'helicopter', 'plane']);
  for (const kind of ['canopy', 'fork', 'swingarm', 'chain', 'handlebar', 'hull_section', 'propeller', 'rudder', 'rotor_main',
    'rotor_tail', 'aileron', 'elevator', 'flap', 'gear', 'kickstand']) assert.ok(CLASS_PART_KINDS.includes(kind), kind);
});

test('every vehicle-spec example loads through the schema 3 loader with the vehicle-spec validator injected', async () => {
  const { readdirSync } = await import('node:fs');
  const { validateVehicleDefinition } = await import('../../extensions/vehicle-spec/index.js');
  const base = new URL('../../extensions/vehicle-spec/examples/', import.meta.url);
  const loaded = [];
  for (const cls of readdirSync(base)) {
    if (cls === 'builds') continue;
    const dir = new URL(`${cls}/`, base);
    for (const file of readdirSync(dir).filter(name => name.endsWith('.vehicle.json'))) {
      const raw = JSON.parse(readFileSync(new URL(file, dir), 'utf8'));
      const seats = JSON.parse(readFileSync(new URL(file.replace('.vehicle.', '.seats.'), dir), 'utf8'));
      const definition = loadVehicleDefinition(raw, seats, { validateSchema3: validateVehicleDefinition });
      assert.equal(definition.class, cls, `${cls}/${file}`);
      loaded.push(`${cls}/${file}`);
    }
  }
  assert.ok(loaded.length >= 8, `loaded ${loaded.join(', ')}`);
});
