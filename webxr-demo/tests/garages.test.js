import test from 'node:test';
import assert from 'node:assert/strict';
import { createVehicleRegistry, SLOT_FITS, capabilities } from '../../extensions/garages/index.js';

function setup(options = {}) {
  let time = 0;
  const events = [];
  const registry = createVehicleRegistry({ now: () => time, emit: (name, detail) => events.push([name, detail]), ...options });
  registry.addGarage({ id: 'home', kind: 'safehouse', owned: true, slots: [{ id: 'a' }, { id: 'b', kind: 'bike' }] });
  registry.addGarage({ id: 'unit', kind: 'warehouse', slots: ['1', '2', '3', '4'].map(id => ({ id, position: [Number(id), 0, 0] })),
    tiers: [{ slots: 2, price: 9000 }, { slots: 4, price: 6000 }] });
  registry.addGarage({ id: 'marina', kind: 'berth', owned: true, slots: [{ id: 'b1', kind: 'berth' }] });
  registry.addGarage({ id: 'pound', kind: 'impound', slots: [{ id: 'x' }] });
  return { registry, events, advance: seconds => { time += seconds; } };
}

test('slot kinds fit vehicle classes', () => {
  assert.deepEqual(SLOT_FITS.bike, ['motorcycle', 'bicycle']);
  assert.ok(capabilities.engineFree);
  const { registry } = setup();
  assert.equal(registry.space('car'), 1);
  assert.equal(registry.space('motorcycle'), 2);
  assert.equal(registry.space('boat'), 1);
  assert.equal(registry.space('plane'), 0);
});

test('ownership is bounded by owned capacity and capacity tiers open slots', () => {
  const { registry } = setup();
  assert.equal(registry.register({ class: 'car', model: 'sedan' }).ok, true);
  assert.deepEqual(registry.register({ class: 'car', model: 'coupe' }), { ok: false, reason: 'no-space' });
  assert.deepEqual(registry.quote('unit'), { action: 'purchase', price: 9000, slots: 2 });
  assert.equal(registry.purchase('unit').capacity, 2);
  assert.equal(registry.register({ class: 'car', model: 'coupe' }).garage, 'unit');
  assert.equal(registry.register({ class: 'car', model: 'van' }).ok, true);
  assert.equal(registry.register({ class: 'car', model: 'suv' }).reason, 'no-space');
  assert.deepEqual(registry.quote('unit'), { action: 'upgrade', price: 6000, slots: 4 });
  assert.equal(registry.upgrade('unit').capacity, 4);
  assert.equal(registry.register({ class: 'car', model: 'suv' }).ok, true);
  assert.equal(registry.upgrade('unit').reason, 'max-tier');
  assert.equal(registry.register({ class: 'boat', model: 'skiff' }).garage, 'marina');
  assert.equal(registry.register({ class: 'plane', model: 'prop' }).reason, 'no-space');
});

test('store, retrieve, display slots and world binding', () => {
  const { registry, events } = setup();
  registry.purchase('unit');
  const { id } = registry.register({ class: 'car', model: 'sedan', worldId: 'car-7', build: { schema: 'gamesystems.vehicle-build.v1', paint: { primary: { color: '#123' } } } });
  assert.equal(registry.byWorld('car-7').id, id);
  assert.equal(registry.vehicle(id).garage, 'home');
  // Park it in the warehouse instead: the reservation moves.
  assert.deepEqual(registry.store(id, 'unit', null, { schema: 'gamesystems.vehicle-build.v1', paint: { primary: { color: '#456' } } }),
    { ok: true, garage: 'unit', slot: '1' });
  assert.equal(registry.space('car', 'home'), 1);
  const display = registry.displaySlots('unit');
  assert.equal(display.length, 2);
  assert.equal(display[0].display, true);
  assert.equal(display[0].vehicle.build.paint.primary.color, '#456');
  assert.deepEqual(display[0].slot.position, [1, 0, 0]);
  assert.equal(registry.store(id, 'unit').slot, '1', 'storing again keeps its own slot');
  assert.equal(registry.retrieve(id, 'car-9').ok, true);
  assert.equal(registry.byWorld('car-7'), null);
  assert.equal(registry.byWorld('car-9').status, 'out');
  assert.equal(registry.displaySlots('unit')[0].display, false, 'the reserved slot is empty while the car is out');
  assert.ok(events.some(([name]) => name === 'garages:stored'));
  assert.equal(registry.store(id, 'pound').reason, 'not-owned');
});

test('a bike slot refuses a car and a full garage refuses parking', () => {
  const { registry } = setup();
  const car = registry.register({ class: 'car', model: 'sedan' }).id;
  assert.equal(registry.store(car, 'home', 'b').reason, 'slot-unavailable');
  const bike = registry.register({ class: 'motorcycle', model: 'scrambler' });
  assert.equal(bike.slot, 'b');
  const another = registry.register({ class: 'bicycle', model: 'bmx' });
  assert.equal(another.reason, 'no-space');
});

test('insurance claim, impound and valet run on the injected clock', () => {
  // The host passes the vehicle lane's repair; here it wipes the wear and keeps the rest.
  const repair = build => ({ ...build, condition: { wear: { dirt: 0 } } });
  const { registry, events, advance } = setup({ resetCondition: repair });
  const insured = registry.register({ class: 'car', model: 'sedan', insured: true, worldId: 'w1',
    build: { schema: 'gamesystems.vehicle-build.v1', condition: { wear: { dirt: 0.8 } }, paint: {} } }).id;
  assert.equal(registry.destroyed(insured).insured, true);
  assert.equal(registry.byWorld('w1'), null);
  assert.equal(registry.claim(insured, { fee: 250, delay: 60 }).readyAt, 60);
  assert.deepEqual(registry.vehicle(insured).build.condition, { wear: { dirt: 0 } }, 'the claim repairs through the host');
  advance(30); assert.deepEqual(registry.step(), []);
  advance(31); assert.deepEqual(registry.step(), [insured]);
  assert.equal(registry.vehicle(insured).status, 'stored');
  // Valet: stored → delivered to a street point.
  assert.equal(registry.deliver(insured, { position: [5, 0, 5], yaw: 1, delay: 20 }).ok, true);
  advance(20); registry.step();
  assert.equal(registry.vehicle(insured).status, 'out');
  assert.deepEqual(events.at(-1), ['garages:delivered', { id: insured, position: [5, 0, 5], yaw: 1 }]);
  // Impound and recover.
  assert.equal(registry.impound(insured, { fee: 500, lot: 'pound' }).ok, true);
  assert.deepEqual(registry.recover(insured), { ok: true, fee: 500, lot: 'pound' });
  // Uninsured loss: no claim, then forfeit frees the slot.
  registry.purchase('unit');
  const bare = registry.register({ class: 'car', model: 'coupe' }).id;
  registry.destroyed(bare);
  assert.equal(registry.claim(bare).reason, 'uninsured');
  registry.sell(bare, { reason: 'forfeit' });
  assert.equal(registry.space('car'), 2);
});

test('checkpoint round-trip restores ownership, tiers and records; bad saves throw before commit', () => {
  const { registry } = setup();
  registry.purchase('unit'); registry.upgrade('unit');
  const a = registry.register({ class: 'car', model: 'sedan', garage: 'unit', build: { schema: 'gamesystems.vehicle-build.v1', parts: { spoiler: 'lip' } } }).id;
  registry.store(a, 'unit', '3');
  const saved = registry.capture();
  assert.equal(saved.schema, 'gamesystems.garages.v1');
  const fresh = setup().registry;
  fresh.restore(saved);
  assert.equal(fresh.garage('unit').capacity, 4);
  assert.equal(fresh.vehicle(a).slot, '3');
  assert.equal(fresh.vehicle(a).build.parts.spoiler, 'lip');
  assert.equal(fresh.register({ class: 'car', model: 'x' }).id, 'owned-2', 'the id serial survives');
  const broken = structuredClone(saved);
  broken.vehicles.push({ ...broken.vehicles[0], id: 'dup' });
  const before = fresh.capture();
  assert.throws(() => fresh.prepareRestore(broken), /share a slot/);
  assert.deepEqual(fresh.capture(), before);
  assert.throws(() => fresh.prepareRestore({ schema: 'gamesystems.garages.v0' }), /Unsupported/);
  fresh.restore(null);
  assert.equal(fresh.vehicles().length, 0);
});

test('without a host repair a claim keeps the build (a schema may require its condition)', () => {
  const { registry, advance } = setup();
  const build = { schema: 'gamesystems.vehicle-build.v1', condition: { wear: { dirt: 0.8 } } };
  const id = registry.register({ class: 'car', model: 'sedan', insured: true, build }).id;
  registry.destroyed(id);
  registry.claim(id, { delay: 1 });
  advance(2); registry.step();
  assert.deepEqual(registry.vehicle(id).build, build);
});
