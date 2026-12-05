// The shared weapon catalog (extensions/weapons): schema validation, licence and trademark rules, attachment stat
// resolution, the generic ammunition state, the versioned loadout save and the Godot export.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { assertCatalog, validateCatalog, trademarkHits, indexCatalog, resolveWeapon, statBars, compareBars, canMount,
  createWeaponState, createLoadout, LOADOUT_VERSION, SLOTS, capabilities, animProfile } from '../../extensions/weapons/index.js';
import { toGodotCatalog, validateGodotCatalog, render, PATHS } from '../../extensions/weapons/tools/godot-catalog.mjs';

const catalogURL = new URL('../../extensions/weapons/catalog.json', import.meta.url);
const load = () => JSON.parse(readFileSync(fileURLToPath(catalogURL), 'utf8'));
const close = (a, b, eps = 1e-9) => assert.ok(Math.abs(a - b) < eps, `${a} vs ${b}`);

test('the shipped catalog validates with no errors', () => {
  const { ok, errors } = validateCatalog(load());
  assert.deepEqual(errors, []);
  assert.ok(ok);
});

test('catalog covers the brief: Nightfall five, BladeArena eight, improvised melee and every firearm class', () => {
  const index = indexCatalog(load());
  for (const id of ['kestrel', 'morrow', 'tern', 'rook', 'shear']) assert.ok(index.weapons.has(id), id);
  for (const id of ['arming_sword', 'dagger', 'falchion', 'gladius', 'longsword', 'rapier', 'saber', 'short_sword']) assert.ok(index.weapons.has(id), id);
  for (const id of ['bat', 'crowbar', 'shear']) assert.ok(index.weapons.has(id), id);
  const classes = new Set([...index.weapons.values()].map(weapon => weapon.class));
  for (const kind of ['pistol', 'revolver', 'smg', 'shotgun', 'assault-rifle', 'battle-rifle', 'marksman', 'sniper', 'lmg', 'throwable']) {
    assert.ok(classes.has(kind), kind);
  }
  for (const category of ['suppressor', 'optic', 'muzzle-brake', 'compensator', 'foregrip', 'flashlight', 'laser', 'magazine', 'stock']) {
    assert.ok([...index.attachments.values()].some(attachment => attachment.category === category), category);
  }
  assert.ok(index.catalog.finishes.firearm.length >= 6);
  assert.equal(capabilities.id, 'weapons');
});

test('every entry is original with a permitted licence and real-world dimensions', () => {
  const catalog = load();
  for (const entry of [...catalog.weapons, ...catalog.attachments]) {
    assert.ok(['MIT', 'CC0-1.0', 'CC-BY-4.0'].includes(entry.licence), entry.id);
    assert.deepEqual(trademarkHits(`${entry.name} ${entry.description ?? ''}`), [], entry.id);
  }
  const length = id => catalog.weapons.find(weapon => weapon.id === id).dimensions.length;
  assert.ok(length('kestrel') > 0.17 && length('kestrel') < 0.22, 'full-size pistol is 17-22 cm');
  assert.ok(length('heron') > 1 && length('heron') < 1.3, 'bolt rifle is 1-1.3 m');
  assert.ok(length('pipit') < length('kestrel'));
});

test('validation rejects trademarks, bad licences, broken slots and burst without a count', () => {
  const base = load();
  const mutate = fn => { const copy = structuredClone(base); fn(copy); return validateCatalog(copy); };
  assert.deepEqual(trademarkHits('Glock-style pistol'), ['glock']);
  assert.ok(!mutate(c => { c.weapons[0].name = 'Kestrel Beretta'; }).ok);
  assert.ok(!mutate(c => { c.weapons[0].licence = 'CC-BY-NC-4.0'; }).ok);
  assert.ok(!mutate(c => { c.weapons[0].provenance.origin = 'ripped'; }).ok);
  assert.ok(!mutate(c => { c.weapons[0].slots.optic = ['brake']; }).ok, 'brake is not an optic');
  assert.ok(!mutate(c => { c.weapons.find(w => w.id === 'tern').slots.muzzle = ['supp-pistol']; }).ok, 'pistol can on a rifle');
  assert.ok(!mutate(c => { const f = c.weapons.find(w => w.id === 'harrier').firearm; delete f.burst; }).ok);
  assert.ok(!mutate(c => { c.weapons[0].dimensions.length = 4; }).ok);
  assert.ok(!mutate(c => { c.weapons.push(structuredClone(c.weapons[0])); }).ok, 'duplicate id');
  assert.ok(!mutate(c => { c.schema = 'other'; }).ok);
  assert.ok(!validateCatalog(null).ok);
  assert.throws(() => assertCatalog({ schema: 'x' }), /Invalid weapon catalog/);
});

test('resolveWeapon applies attachments in slot order and reports optic, light and suppressor', () => {
  const index = indexCatalog(load());
  const base = resolveWeapon(index, 'kestrel');
  const built = resolveWeapon(index, 'kestrel', { muzzle: 'supp-pistol', optic: 'reddot', side: 'combo', mag: 'extmag' });
  close(built.range, base.range * 0.85);
  close(built.sound.loudness, base.sound.loudness * 0.3);
  close(built.flash.energy, base.flash.energy * 0.12);
  assert.equal(built.sound.kind, 'suppressed-pistol');
  assert.equal(built.suppressed, true);
  assert.equal(built.optic.id, 'reddot');
  assert.equal(built.light.kind, 'combo');
  assert.equal(built.capacity, 24);
  assert.ok(built.magazineStretch > 1 && built.magazineStretch <= 1.8);
  assert.equal(built.reserveMax, 75, 'reserve stays sized by the standard magazine');
  assert.ok(built.value > 0);
  assert.equal(base.suppressed, false);
  assert.equal(base.magazineStretch, 1);
  assert.throws(() => resolveWeapon(index, 'kestrel', { muzzle: 'supp-rifle' }), /does not fit/);
  assert.ok(!canMount(index, 'kestrel', 'scope8'));
  assert.ok(canMount(index, 'tern', 'scope4'));
  const melee = resolveWeapon(index, 'longsword');
  assert.equal(melee.melee.kind, 'blade');
  assert.equal(index.weapon('heron').defaults.optic, 'scope8');
});

test('foregrips and stocks improve control; a scope trades handling for aimed accuracy', () => {
  const index = indexCatalog(load());
  const bare = resolveWeapon(index, 'corvid');
  const gripped = resolveWeapon(index, 'corvid', { under: 'vgrip' });
  const scoped = resolveWeapon(index, 'corvid', { optic: 'scope4' });
  assert.ok(gripped.recoil.vertical < bare.recoil.vertical);
  const bars = compareBars(bare, gripped);
  assert.ok(bars.control > 0);
  assert.ok(scoped.handling.aimTime > bare.handling.aimTime);
  assert.ok(scoped.optic.magnification === 4);
  for (const value of Object.values(statBars(bare))) assert.ok(value >= 0 && value <= 1);
  assert.equal(statBars(resolveWeapon(index, 'bat')), null);
});

test('weapon state: semi needs a press, burst completes, auto holds, per-round reload can be interrupted', () => {
  const index = indexCatalog(load());
  const semi = createWeaponState(resolveWeapon(index, 'kestrel'));
  assert.equal(semi.fire(0, true), 'shot');
  assert.equal(semi.fire(1, false), null, 'holding does not refire semi');
  assert.equal(semi.fire(1, true), 'shot');

  const smg = resolveWeapon(index, 'harrier');
  const burst = createWeaponState({ ...smg, defaultMode: 'burst' });
  assert.equal(burst.mode, 'burst');
  let t = 0, shots = 0;
  if (burst.fire(t, true) === 'shot') shots++;
  for (let i = 0; i < 20; i++) { t += smg.interval; if (burst.fire(t, false) === 'shot') shots++; }
  assert.equal(shots, smg.burst, 'a burst fires exactly its count from one press');
  assert.equal(burst.toggleMode(), 'auto');
  shots = 0;
  for (let i = 0; i < 5; i++) { t += smg.interval; if (burst.fire(t, i === 0) === 'shot') shots++; }
  assert.equal(shots, 5, 'auto fires while held');

  const shotgun = createWeaponState(resolveWeapon(index, 'brant'), { rounds: 2, reserve: 10 });
  assert.ok(shotgun.reload(0));
  shotgun.update(0.5);
  assert.equal(shotgun.snapshot().rounds, 3, 'one shell per step');
  assert.equal(shotgun.fire(0.6, true), 'shot', 'a press fires mid-reload');
  assert.equal(shotgun.snapshot().reloadAt, null);

  const rifle = createWeaponState(resolveWeapon(index, 'tern'), { rounds: 0, reserve: 5 });
  assert.equal(rifle.fire(0, true), 'empty');
  rifle.reload(0);
  assert.equal(rifle.fire(0.5, true), null, 'a magazine change cannot be interrupted');
  rifle.update(10);
  assert.equal(rifle.snapshot().rounds, 5);
});

test('weapon state: extended magazine stats, overflow back to reserve, capped pickups', () => {
  const index = indexCatalog(load());
  const ext = resolveWeapon(index, 'kestrel', { mag: 'extmag' });
  const state = createWeaponState(ext);
  assert.equal(state.capacity, 24);
  state.setStats(resolveWeapon(index, 'kestrel'));
  assert.equal(state.capacity, 15);
  const snap = state.snapshot();
  assert.equal(snap.rounds, 15);
  assert.equal(snap.reserve, 48 + 9);
  assert.equal(state.pickup(1000), 75 - 57);
  state.restoreAmmo({ rounds: 40, reserve: 3, mode: 'semi' });
  assert.deepEqual([state.snapshot().rounds, state.snapshot().reserve], [15, 28]);
});

test('loadout: grant, buy, mount, finish, serialize and tolerant restore', () => {
  const index = indexCatalog(load());
  const loadout = createLoadout(index);
  assert.ok(loadout.grant('kestrel'));
  assert.ok(!loadout.grant('kestrel'));
  assert.ok(loadout.grant('heron'));
  assert.deepEqual(loadout.attachments('heron'), { optic: 'scope8' }, 'catalog defaults come mounted');
  assert.ok(loadout.addPart('kestrel', 'supp-pistol'));
  assert.ok(!loadout.addPart('kestrel', 'scope8'), 'does not fit');
  assert.throws(() => loadout.mount('kestrel', 'reddot'), /not owned/);
  assert.equal(loadout.mount('kestrel', 'supp-pistol'), 'muzzle');
  assert.ok(loadout.addFinish('kestrel', 'olive'));
  loadout.setFinish('kestrel', 'olive');
  const saved = JSON.parse(JSON.stringify(loadout.serialize()));
  assert.equal(saved.version, LOADOUT_VERSION);

  const restored = createLoadout(index, saved);
  assert.deepEqual(restored.serialize(), saved);
  assert.equal(restored.finish('kestrel'), 'olive');
  assert.deepEqual(restored.attachments('kestrel'), { muzzle: 'supp-pistol' });
  assert.ok(restored.unmount('kestrel', 'muzzle'));
  assert.ok(restored.ownsPart('kestrel', 'supp-pistol'), 'unmounting keeps the part');

  saved.weapons.ghost = { parts: [] };
  saved.weapons.kestrel.parts.push('teleporter');
  saved.weapons.kestrel.finish = 'gold';
  const tolerant = createLoadout(index, saved);
  assert.ok(!tolerant.owns('ghost'));
  assert.equal(tolerant.finish('kestrel'), 'factory', 'an unowned finish falls back to factory');
  assert.ok(tolerant.ownsFinish('kestrel', 'olive'));
  assert.equal(tolerant.warnings.length, 3);
  assert.throws(() => createLoadout(index, { version: 99, weapons: {} }), /Unsupported/);
  for (const slot of Object.keys(restored.attachments('heron'))) assert.ok(SLOTS.includes(slot));

  // A factory part taken off (the Heron's scope) stays off after a save and load; the part is still owned.
  assert.ok(restored.unmount('heron', 'optic'));
  const stripped = JSON.parse(JSON.stringify(restored.serialize()));
  assert.equal(stripped.weapons.heron.attachments.optic, null);
  const reloaded = createLoadout(index, stripped);
  assert.deepEqual(reloaded.attachments('heron'), {});
  assert.ok(reloaded.ownsPart('heron', 'scope8'));
  assert.deepEqual(reloaded.warnings, []);
  reloaded.mount('heron', 'scope8');
  assert.deepEqual(createLoadout(index, JSON.parse(JSON.stringify(reloaded.serialize()))).attachments('heron'), { optic: 'scope8' });

  // Weapons without a finish set (melee, throwables) round-trip their implicit 'factory' without a warning.
  const plain = createLoadout(index);
  plain.grant('bat');
  plain.grant('pip');
  assert.deepEqual(createLoadout(index, JSON.parse(JSON.stringify(plain.serialize()))).warnings, []);
});

test('Godot export follows nightfall.weapon-catalog.v1 and the gs_weapon_catalog parser limits', () => {
  const godot = toGodotCatalog(load());
  assert.equal(godot.schema, 'nightfall.weapon-catalog.v1');
  assert.deepEqual(validateGodotCatalog(godot), []);
  const byId = Object.fromEntries(godot.weapons.map(weapon => [weapon.id, weapon]));
  assert.equal(byId.tern.kind, 'rifle');
  assert.equal(byId.kestrel.kind, 'pistol');
  assert.equal(byId.longsword.kind, 'melee');
  assert.equal(byId.longsword.capacity, undefined);
  assert.deepEqual(byId.harrier.fire_modes, ['semi', 'auto'], 'burst is not a Godot enum yet');
  assert.equal(byId.pip, undefined, 'throwables are not a Godot kind yet');
  assert.ok(godot.omitted.includes('pip'));
  assert.equal(byId.morrow.shot_profile.range_m, 60);
  const stale = structuredClone(godot);
  stale.weapons[0].fire_modes = ['burst'];
  assert.ok(validateGodotCatalog(stale).length > 0);
});

test('the committed Godot catalog is generated from catalog.json (run tools/godot-catalog.mjs after editing it)', () => {
  const committed = readFileSync(PATHS.output, 'utf8').replaceAll('\r\n', '\n');
  assert.equal(committed, render());
});

test('animProfile gives W1 its flat fields; every weapon declares an animation class, hands and a holster', () => {
  const index = indexCatalog(load());
  assert.deepEqual(animProfile(index, 'tern'), { id: 'tern', animClass: 'rifle', hands: 2, massKg: 2.9, holster: 'back',
    recoil: 0.01, recovery: 0.36, reload: 1.55, mechanism_axis_local: [0, 0, 1], magazine_insertion_axis_local: [0, 1, 0] });
  const gripped = resolveWeapon(index, 'corvid', { under: 'vgrip' });
  assert.ok(animProfile(index, 'corvid', gripped).recoil < animProfile(index, 'corvid').recoil);
  assert.equal(animProfile(index, 'longsword').animClass, 'sword');
  assert.equal(animProfile(index, 'bat').hands, 2);
  assert.equal(animProfile(index, 'longsword').mechanism_axis_local, null);
});
