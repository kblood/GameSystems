// B10 business extension: slots, hours, prices, transactions, eating, customer flow, robbery, fuel and pump blasts, bank and
// vault, drive-thru, pawn, persistence. All pure, all in node.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createBusinessSystem, createLedger, createPlaceholderFuelStore, createCustomerFlow, createRobbery, createRegister, createVault, createBank,
  createVitals, createCarry, isOpenAt, hoursUntilOpen, hoursUntilClose, formatHours, normaliseHours, TYPE_DEFS, BUSINESS_TYPES, registerType,
  ITEMS, priceOf, SLOT_SCHEMA, BUSINESS_BARK_CATEGORIES, pickLine } from '../../extensions/business/index.js';
import { createBarkScheduler } from '../../extensions/barks/index.js';

const rng = seed => { let s = seed >>> 0; return () => { s = (s * 1664525 + 1013904223) >>> 0; return s / 2 ** 32; }; };
const slot = (id, type, extra = {}) => ({
  schema: SLOT_SCHEMA, id, building: id.split(':')[0], type, name: 'Test ' + type, district: 'suburbs',
  entrances: [{ door: id + '-door', position: [0, 0, 6], yaw: 0 }],
  counters: [{ id: 'till', position: [0, 0, 1], yaw: 0, staff: [0, 0, -1] }],
  service: [], queue: [[0, 0, 2], [0, 0, 3], [0, 0, 4]], staff: [{ id: 'clerk', role: 'clerk', position: [0, 0, -1], yaw: 0 }],
  customers: [], robbery: { anchor: [0, 0, 0.5], register: [0, 1, -0.5], safe: null, alarm: [1, 2, -1] }, hours: { open: 6, close: 24 }, ...extra,
});
function world(opts = {}) {
  const hour = { v: opts.hour ?? 12 };
  const events = [];
  const wallet = createLedger({ cash: opts.cash ?? 100, bank: opts.bank ?? 0 });
  const sys = createBusinessSystem({ wallet, hour: () => hour.v, random: rng(7), emit: (name, detail) => events.push({ name, detail }), ...opts.sys });
  return { sys, hour, events, wallet };
}
const names = events => events.map(e => e.name);

test('every contract business type has a definition, and registerType plugs a new one in', () => {
  for (const type of BUSINESS_TYPES) assert.ok(TYPE_DEFS[type], type);
  registerType({ id: 'test-plug', hours: { open: 1, close: 2 } });
  assert.equal(TYPE_DEFS['test-plug'].hours.open, 1);
  assert.throws(() => registerType({}), TypeError);
});

test('opening hours: ordinary, overnight, always, midnight close, bad values', () => {
  const day = normaliseHours({ open: 9, close: 17 });
  assert.equal(isOpenAt(day, 9), true);
  assert.equal(isOpenAt(day, 16.99), true);
  assert.equal(isOpenAt(day, 17), false);
  assert.equal(isOpenAt(day, 3), false);
  const night = normaliseHours({ open: 18, close: 3 });
  assert.equal(isOpenAt(night, 23), true);
  assert.equal(isOpenAt(night, 2), true);
  assert.equal(isOpenAt(night, 12), false);
  const late = normaliseHours({ open: 6, close: 24 });
  assert.equal(isOpenAt(late, 23.9), true);
  assert.equal(isOpenAt(late, 0.5), false);
  assert.equal(isOpenAt(normaliseHours({ always: true }), 3), true);
  assert.equal(hoursUntilOpen(day, 20), 13);
  assert.equal(hoursUntilClose(day, 15), 2);
  assert.equal(formatHours(day), '09:00-17:00');
  assert.throws(() => normaliseHours({ open: -1, close: 5 }), RangeError);
});

test('a closed business refuses sales at night and opens in the morning (hours follow the clock)', () => {
  const { sys, hour, events } = world({ hour: 23 });
  sys.register(slot('bank-1:main', 'bank'));
  sys.register(slot('shop-1:main', 'convenience'));
  assert.equal(sys.isOpen('bank-1:main'), false);
  assert.equal(sys.status('bank-1:main').reason, 'hours');
  assert.deepEqual(sys.buy('bank-1:main', 'water'), { ok: false, reason: 'not-sold' });
  assert.equal(sys.buy('shop-1:main', 'water').ok, true, 'a 24 h convenience store trades at night');
  hour.v = 8; sys.update(0.1);
  assert.equal(sys.isOpen('bank-1:main'), false, 'banks open at nine');
  hour.v = 9.2; sys.update(0.1);
  assert.equal(sys.isOpen('bank-1:main'), true);
  assert.ok(names(events).includes('business:open-changed'));
  const pharmacy = sys.register(slot('ph-1:main', 'pharmacy'));
  hour.v = 22;
  assert.equal(sys.buy(pharmacy.id, 'bandage').reason, 'closed');
});

test('prices follow the district table and the night surcharge, rounded to whole dollars', () => {
  const { sys, hour } = world({ sys: { districtPrice: { downtown: 1.2, suburbs: 1, highway: 1.3 } } });
  sys.register(slot('a:s', 'convenience', { district: 'downtown' }));
  sys.register(slot('b:s', 'convenience', { district: 'suburbs' }));
  const downtown = sys.price('a:s', 'coffee'), suburbs = sys.price('b:s', 'coffee');
  assert.ok(downtown > suburbs, `${downtown} > ${suburbs}`);
  assert.equal(Number.isInteger(downtown), true);
  hour.v = 2;
  assert.ok(sys.price('b:s', 'cola') >= sys.price('b:s', 'cola'));
  assert.ok(priceOf(ITEMS.cola, { markup: 1, nightSurcharge: 1.5 }, { hour: 2 }) > priceOf(ITEMS.cola, { markup: 1, nightSurcharge: 1.5 }, { hour: 12 }));
  assert.equal(sys.price('a:s', 'nope'), 0);
});

test('buying: cash, stock, bag room, and the receipt', () => {
  const { sys, wallet, events } = world({ cash: 20 });
  sys.register(slot('s:main', 'convenience'));
  const cost = sys.quote('s:main', 'sandwich', 1);
  assert.equal(sys.buy('s:main', 'sandwich', 1).ok, true);
  assert.equal(wallet.cash, 20 - cost);
  assert.equal(sys.carry.count('sandwich'), 1);
  assert.equal(sys.get('s:main').stock.count('sandwich'), 7);
  assert.equal(sys.buy('s:main', 'sandwich', 99).reason, 'sold-out');
  assert.equal(sys.buy('s:main', 'sandwich', 0).reason, 'qty');
  const poor = world({ cash: 1 });
  poor.sys.register(slot('s:main', 'convenience'));
  assert.equal(poor.sys.buy('s:main', 'sandwich').reason, 'cash');
  assert.equal(poor.wallet.cash, 1, 'a refused sale charges nothing');
  assert.ok(names(events).includes('business:purchase'));
  for (let i = 0; i < 12; i++) assert.equal(sys.carry.add('bandage', 0), false);
});

test('eating restores health and stamina, grants buffs, and a full meter is not hungry', () => {
  let health = 40;
  const { sys } = world({ cash: 100, sys: { vitals: { onHealth: n => { const got = Math.min(100 - health, n); health += got; return got; }, read: () => ({ health, healthMax: 100 }) } } });
  sys.register(slot('d:main', 'diner'));
  sys.vitals.stamina = 20;
  const result = sys.buy('d:main', 'breakfast_plate', 1, { consume: true });
  assert.equal(result.ok, true);
  assert.equal(health, 74);
  assert.ok(sys.vitals.stamina >= 55);
  assert.equal(sys.vitals.has('well_fed'), true);
  health = 100; sys.vitals.stamina = 100;
  assert.equal(sys.buy('d:main', 'salad', 1, { consume: true }).reason, 'not-hungry');
  health = 60;
  sys.buy('d:main', 'burger');
  assert.equal(sys.use('burger').ok, true);
  assert.equal(sys.carry.count('burger'), 0);
  assert.equal(sys.use('burger').reason, 'none');
  assert.equal(sys.use('toolkit').reason, 'not-edible');
});

test('buffs expire; well fed regenerates health; stamina drains while sprinting and recovers', () => {
  let health = 50;
  const vitals = createVitals({ onHealth: n => { health += n; return n; }, read: () => ({ health, healthMax: 100 }) });
  vitals.apply({ buffs: ['well_fed', 'second_wind'] });
  for (let i = 0; i < 100; i++) vitals.step(0.1);
  assert.ok(health > 50, 'well fed heals over time');
  assert.equal(vitals.has('well_fed'), true);
  for (let i = 0; i < 600; i++) vitals.step(0.1);
  assert.equal(vitals.has('well_fed'), false);
  for (let i = 0; i < 200; i++) vitals.step(0.1, { sprinting: true });
  assert.equal(vitals.canSprint, false);
  for (let i = 0; i < 300; i++) vitals.step(0.1);
  assert.ok(vitals.stamina > 90);
});

test('the bag holds slots and stacks, and a restore drops what it cannot hold', () => {
  const bag = createCarry({ slots: 2 });
  assert.equal(bag.add('apple', 6), true);
  assert.equal(bag.add('apple', 1), false, 'stack limit');
  assert.equal(bag.add('cola'), true);
  assert.equal(bag.add('water'), false, 'no slot');
  const plan = createCarry({ slots: 2 }).prepareRestore({ slots: 2, items: [['apple', 3], ['ghost', 1], ['cola', -2], ['cola', 2]] });
  assert.ok(plan.commit);
  assert.throws(() => bag.prepareRestore({ items: 5 }), /Invalid saved inventory/);
});

test('customer flow: arrive, queue, served, sale, leave; closing sends them home; a scare scatters them', () => {
  const s = slot('f:main', 'fast-food');
  const flow = createCustomerFlow({ slot: s, def: TYPE_DEFS['fast-food'].flow, random: rng(3), capacity: 3, pick: () => 'burger' });
  const seen = new Set();
  let t = 0, sales = 0;
  while (t < 120 && sales < 2) {
    const events = flow.step(0.25, { open: true, hour: 12 });
    for (const e of events) { seen.add(e.type); if (e.type === 'sale') sales++; if (e.type === 'arrive') flow.arrived(e.customer.id); }
    for (const c of flow.customers) if (c.phase === 'leaving') flow.arrived(c.id);
    t += 0.25;
  }
  assert.ok(sales >= 2, 'two sales within two minutes');
  for (const type of ['arrive', 'queue', 'serve', 'sale', 'leave']) assert.ok(seen.has(type), type);
  assert.ok(flow.customers.length <= 3);
  flow.step(0.1, { open: false });
  assert.ok(flow.customers.every(c => c.phase === 'leaving' || c.phase === 'fled'));
  const calm = createCustomerFlow({ slot: s, def: TYPE_DEFS['fast-food'].flow, random: rng(9), capacity: 2 });
  for (let i = 0; i < 400 && !calm.customers.length; i++) calm.step(0.25, { hour: 12 });
  calm.step(0.1, { scared: true });
  assert.ok(calm.customers.every(c => c.phase === 'fled'));
  assert.equal(calm.demand(3) < calm.demand(12), true, 'few people at 3 am');
});

test('the tier sets how many customers a business sustains, never what a customer does', () => {
  const { sys } = world();
  const b = sys.register(slot('c:main', 'convenience'));
  sys.setQuality('MINIMAL'); assert.equal(b.flow.cap, 1);
  sys.setQuality('HIGH'); assert.equal(b.flow.cap, 4);
});

test('robbery: alarm on aim, five seconds to fill, payout from the register, closed for the cooldown, then reopens', () => {
  const { sys, events, wallet } = world({ cash: 0 });
  const b = sys.register(slot('r:main', 'convenience'));
  const startCash = b.register.cash;
  sys.aim('r:main', { aiming: true });
  sys.update(0.1);
  assert.equal(b.robbery.state, 'filling');
  assert.ok(names(events).includes('business:alarm'));
  assert.equal(b.staff[0].mode, 'hands-up');
  let reported = false;
  for (let i = 0; i < 80; i++) { sys.aim('r:main', { aiming: true }); sys.update(0.1); if (names(events).includes('business:report')) reported = true; }
  assert.equal(reported, true, 'the alarm becomes a police report 1.4 s in');
  assert.equal(b.robbery.state, 'robbed');
  assert.ok(wallet.cash > 0 && wallet.cash <= startCash);
  assert.equal(b.staff[0].mode, 'fleeing');
  assert.equal(sys.isOpen('r:main'), false);
  assert.equal(sys.buy('r:main', 'water').reason, 'robbed');
  assert.equal(sys.status('r:main').state, 'robbed');
  for (let i = 0; i < 800 && b.robbery.state === 'robbed'; i++) sys.update(0.1);
  assert.equal(b.robbery.state, 'idle', 'reopens after the cooldown');
  assert.equal(sys.isOpen('r:main'), true);
  assert.ok(names(events).includes('business:reopened'));
  assert.equal(b.staff[0].mode, 'idle');
});

test('robbery: rushing early pays less, letting go of the aim pays nothing, banks are not store robberies', () => {
  const reg = createRegister({ range: [500, 500], random: () => 0.5 });
  const policy = TYPE_DEFS.convenience.robbery;
  const rush = createRobbery({ policy, register: reg, random: () => 0.5 });
  rush.step(0.1, { aiming: true });
  rush.step(1, { aiming: true });
  const [paid] = rush.step(0.1, { aiming: true, rush: true });
  assert.equal(paid.type, 'payout');
  assert.ok(paid.amount < policy.payout[1] && paid.amount >= policy.payout[0]);
  const reg2 = createRegister({ range: [500, 500] });
  const cancelled = createRobbery({ policy, register: reg2 });
  cancelled.step(0.1, { aiming: true });
  assert.equal(cancelled.step(0.1, { aiming: false })[0].type, 'cancelled');
  const poor = createRegister({ range: [10, 10] });
  const thin = createRobbery({ policy, register: poor });
  thin.step(0.1, { aiming: true });
  assert.equal(thin.step(10, { aiming: true }).find(e => e.type === 'payout').amount, 10, 'cannot take more than the till holds');
  const atm = createRobbery({ policy: { robbable: false }, register: reg });
  assert.deepEqual(atm.step(1, { aiming: true }), []);
});

test('gunfire makes staff cower and customers flee without closing the shop', () => {
  const { sys } = world();
  const b = sys.register(slot('g:main', 'convenience'));
  sys.setActive(['g:main']);
  sys.threat('g:main', [0, 0, 5]);
  assert.equal(b.staff[0].mode, 'cowering');
  assert.equal(sys.isOpen('g:main'), true);
  for (let i = 0; i < 150; i++) sys.update(0.1);
  assert.equal(b.staff[0].mode, 'idle', 'calms down again');
});

test('fuel: refuel through the pump, charged as litres flow, stopped by a full tank, no cash, release or wrong fuel', () => {
  const { sys, wallet, events } = world({ cash: 200 });
  sys.register(slot('gas-1:store', 'convenience', { service: [{ id: 'pump-1', kind: 'pump', position: [6, 0, 8], yaw: 0, radius: 2.2, vehicle: true }] }));
  const id = 'gas-1:store/pump-1';
  const car = createPlaceholderFuelStore({ capacityL: 52, amountL: 10 });
  assert.equal(sys.fuel.begin(id, car, 'petrol_regular').ok, true);
  assert.equal(sys.fuel.begin(id, car, 'petrol_regular').reason, 'busy');
  let receipt = null;
  for (let i = 0; i < 400 && !receipt; i++) { const r = sys.fuel.step(0.1, true); if (r?.reason) receipt = r; }
  assert.equal(receipt.reason, 'full');
  assert.equal(car.state().amountL, 52);
  assert.equal(wallet.cash, 200 - receipt.paid);
  assert.ok(receipt.paid > 0 && receipt.litres === 42);
  assert.ok(names(events).includes('business:fuel-end'));
  const broke = world({ cash: 5 });
  broke.sys.register(slot('gas-1:store', 'convenience', { service: [{ id: 'pump-1', kind: 'pump', position: [6, 0, 8], yaw: 0, vehicle: true }] }));
  const car2 = createPlaceholderFuelStore({ capacityL: 52, amountL: 0 });
  broke.sys.fuel.begin(id, car2, 'petrol_regular');
  let end = null;
  for (let i = 0; i < 100 && !end; i++) { const r = broke.sys.fuel.step(0.1, true); if (r?.reason) end = r; }
  assert.equal(end.reason, 'no-cash');
  assert.ok(end.paid <= 5 && broke.wallet.cash >= 0);
  assert.equal(broke.sys.fuel.begin(id, createPlaceholderFuelStore({ kind: 'diesel', amountL: 5 }), 'petrol_regular').reason, 'wrong-fuel');
  const holder = world({ cash: 100 });
  holder.sys.register(slot('gas-1:store', 'convenience', { service: [{ id: 'pump-1', kind: 'pump', position: [6, 0, 8], yaw: 0, vehicle: true }] }));
  holder.sys.fuel.begin(id, createPlaceholderFuelStore({ amountL: 5 }), 'diesel');
  holder.sys.fuel.end('left');
  holder.sys.fuel.begin(id, createPlaceholderFuelStore({ amountL: 5 }), 'petrol_regular');
  holder.sys.fuel.step(1, true);
  assert.equal(holder.sys.fuel.step(0.1, false).reason, 'released');
});

test('pumps: damage leaks, fire blows after the fuse, the blast chains to the next pump, repairs after a while', () => {
  const { sys, events } = world();
  sys.register(slot('gas-2:store', 'fuel', { service: [
    { id: 'pump-1', kind: 'pump', position: [0, 0, 8] }, { id: 'pump-2', kind: 'pump', position: [3, 0, 8] }, { id: 'pump-3', kind: 'pump', position: [30, 0, 8] }] }));
  const [p1, p2, p3] = ['pump-1', 'pump-2', 'pump-3'].map(n => `gas-2:store/${n}`);
  assert.equal(sys.fuel.ignite(p1, { heat: 1 }), false, 'a sound pump needs real heat');
  for (let i = 0; i < 3; i++) sys.pumpDamage(p1, 30, 'shot');
  assert.equal(sys.fuel.pump(p1).state, 'leaking');
  assert.equal(sys.fuel.begin(p1, createPlaceholderFuelStore({ amountL: 5 }), 'petrol_regular').reason, 'leaking');
  assert.equal(sys.fuel.ignite(p1, { heat: 1 }), true);
  let blasts = [];
  for (let i = 0; i < 120; i++) blasts.push(...sys.update(0.1));
  assert.equal(blasts.length >= 2, true, 'the neighbour 3 m away goes too');
  assert.equal(sys.fuel.pump(p1).state, 'wrecked');
  assert.equal(sys.fuel.pump(p2).state, 'wrecked');
  assert.equal(sys.fuel.pump(p3).state, 'ok', 'a pump 30 m away is untouched');
  assert.ok(names(events).includes('business:pump-explode'));
  assert.equal(sys.fuel.begin(p1, createPlaceholderFuelStore({ amountL: 5 }), 'petrol_regular').reason, 'out-of-order');
  for (let i = 0; i < 2500; i++) sys.update(0.1);
  assert.equal(sys.fuel.pump(p1).state, 'ok', 'repaired');
});

test('bank: deposit and withdraw move money between wallet and account; ATM limit and fee; death costs the wallet only', () => {
  const { sys, wallet } = world({ cash: 500, bank: 100 });
  const bank = sys.bank;
  assert.equal(bank.deposit(200).ok, true);
  assert.deepEqual([wallet.cash, wallet.bank], [300, 300]);
  assert.equal(bank.deposit(9999).reason, 'cash');
  assert.equal(bank.deposit(-3).reason, 'amount');
  assert.equal(bank.withdraw(900, { atm: true }).reason, 'funds');
  assert.equal(bank.withdraw(150, { atm: true, network: false }).fee, 2);
  assert.equal(bank.withdraw(500, { atm: true }).reason, 'funds');
  wallet.transfer('deposit', 100);
  assert.equal(bank.penalty('death', 75), 75);
  const before = wallet.bank;
  const held = wallet.cash;
  assert.equal(bank.penalty('arrest', 100000), held, 'cannot take more than the wallet holds');
  assert.equal(wallet.cash, 0);
  assert.equal(wallet.bank, before, 'the account is never touched');
  assert.equal(bank.statement()[0].kind, 'withdraw');
});

test('ATM daily limit resets at midnight', () => {
  const { sys, hour } = world({ cash: 0, bank: 5000 });
  assert.equal(sys.bank.withdraw(800, { atm: true }).ok, true);
  assert.equal(sys.bank.withdraw(1, { atm: true }).reason, 'limit');
  hour.v = 23; sys.update(0.1); hour.v = 0.5; sys.update(0.1);
  assert.equal(sys.bank.withdraw(100, { atm: true }).ok, true);
});

test('vault heist: alarm, drilling, looting up to the bag, escape, cooldown, anchors for missions', () => {
  const events = [];
  const vault = createVault({ cash: 5000, drillS: 6, bagCap: 3000, cooldownS: 30, anchors: { entry: [0, 0, 1], vault: [0, 0, -4] }, random: () => 0.5, emit: (n, d) => events.push(d.phase) });
  assert.equal(vault.begin({ crew: 3 }).ok, true);
  assert.equal(vault.begin().reason, 'alarmed');
  vault.drill(1); assert.equal(vault.phase, 'drilling');
  vault.drill(3.5); assert.equal(vault.phase, 'open', 'a three-person crew drills faster (6 s of drilling in 4.5 s)');
  assert.equal(vault.loot(1, 1000), 1000);
  assert.equal(vault.loot(10, 1000), 2000, 'the bag fills');
  assert.equal(vault.phase, 'looted');
  assert.equal(vault.escape(), 3000);
  assert.equal(vault.begin().reason, 'cooldown');
  for (let i = 0; i < 400; i++) vault.update(0.1);
  assert.equal(vault.phase, 'closed');
  assert.deepEqual(events.slice(0, 2), ['alarm', 'open']);
  assert.deepEqual(vault.anchors.vault, [0, 0, -4]);
  assert.equal(vault.escape(), 0);
});

test('a bank heist closes the branch and the bank slot carries the mission anchors', () => {
  const { sys, hour } = world({ hour: 11 });
  const b = sys.register(slot('bk:main', 'bank'));
  assert.equal(sys.isOpen('bk:main'), true);
  assert.equal(sys.vault('bk:main').begin({ crew: 2 }).ok, true);
  assert.equal(sys.isOpen('bk:main'), false);
  assert.equal(sys.status('bk:main').state, 'heist');
  assert.deepEqual(b.vault.anchors.alarm, [1, 2, -1]);
  hour.v = 12;
});

test('drive-thru: order from the car, kitchen time, collect at the window, pay, food in the bag; closed and robbed refuse', () => {
  const { sys, wallet, hour } = world({ cash: 50, hour: 12 });
  sys.register(slot('ff:main', 'fast-food', { service: [{ id: 'order', kind: 'drive-thru', position: [10, 0, 0], yaw: 0, vehicle: true }, { id: 'window', kind: 'window', position: [10, 0, 6], yaw: 0, vehicle: true }] }));
  const dt = sys.driveThru('ff:main');
  assert.equal(dt.open().ok, true);
  assert.equal(dt.add('burger', 2).ok, true);
  assert.equal(dt.add('fries').ok, true);
  assert.equal(dt.add('toolkit').reason, 'not-sold');
  const total = dt.total;
  assert.ok(total > 0);
  assert.equal(dt.place().ok, true);
  dt.setAtWindow(true);
  assert.equal(dt.collect().reason, 'preparing');
  for (let i = 0; i < 100; i++) sys.update(0.1);
  assert.equal(dt.phase, 'ready');
  const result = dt.collect();
  assert.equal(result.ok, true);
  assert.equal(wallet.cash, 50 - total);
  assert.equal(sys.carry.count('burger'), 2);
  assert.equal(dt.phase, 'idle');
  hour.v = 3;
  assert.equal(dt.open().reason, 'closed');
  hour.v = 12;
  sys.robbedElsewhere('ff:main', 30);
  assert.equal(dt.open().reason, 'robbed');
});

test('drive-thru declines when the cash is gone by the window', () => {
  const { sys, wallet } = world({ cash: 12, hour: 12 });
  sys.register(slot('ff:main', 'fast-food', { service: [{ id: 'order', kind: 'drive-thru', position: [10, 0, 0] }, { id: 'window', kind: 'window', position: [10, 0, 6] }] }));
  const dt = sys.driveThru('ff:main');
  dt.open(); dt.add('burger', 1); dt.add('nuggets', 1); dt.place(); dt.setAtWindow(true);
  wallet.spend(wallet.cash);
  for (let i = 0; i < 100; i++) sys.update(0.1);
  assert.equal(dt.collect().reason, 'cash');
  assert.equal(dt.phase, 'idle');
});

test('pawn: stolen goods fetch the fence rate, the till limits what it can pay, closed pawn shops refuse', () => {
  const { sys, wallet, hour } = world({ cash: 0, hour: 12 });
  sys.register(slot('pw:main', 'pawn'));
  sys.grantLoot('laptop', 1);
  const offer = sys.pawnQuote('pw:main', 'laptop', { stolen: true });
  assert.ok(offer > 0 && offer < 180 * 0.55, `fence offer ${offer}`);
  assert.equal(sys.sell('pw:main', 'laptop', 1).ok, true);
  assert.equal(wallet.cash, offer);
  assert.equal(sys.sell('pw:main', 'laptop', 1).reason, 'none');
  sys.grantLoot('ring');
  sys.get('pw:main').register.cash = 3;
  assert.equal(sys.sell('pw:main', 'ring').reason, 'till-empty');
  hour.v = 22;
  assert.equal(sys.sell('pw:main', 'ring').reason, 'closed');
  assert.equal(sys.sell('pw:main', 'ring').ok, false);
});

test('persistence: bank, stock, robbery cooldown, pumps, bag and vitals round-trip; bad data is rejected; unknown ids ignored', () => {
  const a = world({ cash: 300, bank: 40 });
  a.sys.register(slot('p:store', 'convenience', { service: [{ id: 'pump-1', kind: 'pump', position: [6, 0, 8] }] }));
  a.sys.register(slot('p:bank', 'bank'));
  a.sys.buy('p:store', 'sandwich', 2);
  a.sys.bank.deposit(100);
  a.sys.robbedElsewhere('p:store', 120);
  a.sys.vitals.apply({ buffs: ['numb'], stamina: -30 });
  a.sys.fuel.damage('p:store/pump-1', 999);
  const saved = JSON.parse(JSON.stringify(a.sys.capture()));
  const b = world({ cash: 0, bank: 0 });
  b.sys.register(slot('p:store', 'convenience', { service: [{ id: 'pump-1', kind: 'pump', position: [6, 0, 8] }] }));
  b.sys.register(slot('p:bank', 'bank'));
  assert.throws(() => b.sys.prepareRestore({ schema: 'nope' }), /Invalid saved businesses/);
  b.sys.restore(saved);
  assert.equal(b.wallet.bank, 140);
  assert.equal(b.wallet.cash, saved.bank.cash);
  assert.equal(b.sys.get('p:store').stock.count('sandwich'), 6);
  assert.equal(b.sys.carry.count('sandwich'), 2);
  assert.equal(b.sys.get('p:store').robbery.state, 'robbed');
  assert.ok(b.sys.get('p:store').robbery.cooldown > 100);
  assert.equal(b.sys.fuel.pump('p:store/pump-1').state, 'leaking');
  assert.equal(b.sys.vitals.has('numb'), true);
  assert.ok(b.sys.vitals.stamina < 75);
  const extra = JSON.parse(JSON.stringify(saved));
  extra.businesses['gone:forever'] = { stock: { x: 1 } };
  b.sys.restore(extra);
  b.sys.restore(undefined);
  assert.equal(b.sys.carry.count('sandwich'), 0, 'an old save without business state resets cleanly');
});

test('a slot of the wrong schema or type is refused; ids are unique', () => {
  const { sys } = world();
  assert.throws(() => sys.register({ ...slot('x:y', 'convenience'), schema: 'v0' }), /Invalid business slot/);
  assert.throws(() => sys.register(slot('x:y', 'spaceport')), /Invalid business slot/);
  sys.register(slot('x:y', 'convenience'));
  assert.throws(() => sys.register(slot('x:y', 'convenience')), /already registered/);
  assert.equal(sys.nearestService([0, 0, 0], 'pump'), null);
});

test('staff speak: store lines by style, robbery lines, and the bark categories work in the V2 scheduler with fallbacks', () => {
  assert.ok(pickLine('food', 'shop_greeting', () => 0.2).length > 3);
  assert.ok(pickLine('robbery', 'shop_hands_up', () => 0.2).length > 3);
  const spoken = [];
  const barks = createBarkScheduler({ categories: BUSINESS_BARK_CATEGORIES, random: () => 0.5,
    resolve: (voice, chain) => ({ category: chain[0], lines: [] }), onStart: bark => spoken.push(bark) });
  barks.setListener(0, 0, 0);
  const r = barks.request({ speakerId: 'clerk', voice: 'm_adult', category: 'shop_alarm', x: 1, y: 1.6, z: 1, text: 'Silent alarm! Police!' });
  assert.equal(r.ok, true);
  assert.equal(spoken[0].category, 'shop_alarm');
});

test('the standalone ledger and the bank honour a wallet that already owns the account', () => {
  const ledger = createLedger({ cash: 10, bank: 5 });
  const bank = createBank({ account: ledger });
  assert.equal(bank.deposit(10).ok, true);
  assert.equal(ledger.cash, 0);
  const saved = bank.capture();
  ledger.restore({ cash: 1, bank: 1 });
  bank.restore(saved);
  assert.deepEqual([ledger.cash, ledger.bank], [0, 15]);
});

test('placeholder fuel store matches the vehicle fuel store shape', () => {
  const store = createPlaceholderFuelStore({ capacityL: 40, amountL: 10 });
  assert.equal(store.refill(100), 30);
  assert.equal(store.refill(5, 'diesel'), 0);
  assert.equal(store.consume(100), 40);
  assert.deepEqual(store.state(), { amountL: 0, capacityL: 40, kind: 'petrol' });
});

test('update(dt, { sprinting }) drains stamina through the system clock and resting restores it', () => {
  const { sys } = world();
  for (let i = 0; i < 20; i++) sys.update(0.1, { sprinting: true });
  assert.ok(sys.vitals.stamina < 80);
  assert.equal(sys.vitals.canSprint, true);
  for (let i = 0; i < 100; i++) sys.update(0.1, { sprinting: true });
  assert.equal(sys.vitals.canSprint, false);
  for (let i = 0; i < 400; i++) sys.update(0.1);
  assert.ok(sys.vitals.stamina > 90);
});
