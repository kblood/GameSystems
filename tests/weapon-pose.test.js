// weapon-pose extension: grip, sight, stock and aim accuracy per weapon class and quality tier, recoil, reload, draw and
// holster. Rig: tests/fixtures/base_body.joints.json (see tests/fixtures/README.md). Run: node --test tests/weapon-pose.test.js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  createWeaponPose, weaponDescriptor, createRecoil, classOf, CLASSES, WEAPON_TIERS, SOCKET_NAMES,
} from '../extensions/weapon-pose/index.js';
import { createSkeleton, createJointLimits, createPose, JOINT_INDEX, JOINT_COUNT } from '../extensions/anim-graph/index.js';
import { prepareRig } from '../extensions/avatar/rigdata.js';
import { headsFromSidecar } from '../extensions/humanoid/index.js';
import { WEAPON_LIMIT_OVERRIDES } from '../extensions/weapon-pose/layer.js';

const rig = prepareRig(headsFromSidecar(JSON.parse(readFileSync(new URL('./fixtures/base_body.joints.json', import.meta.url), 'utf8'))));
const DEG = Math.PI / 180;

// a pistol with only two sockets (everything else falls back) and a rifle with authored sockets
const PISTOL = weaponDescriptor({ id: 'test_pistol', animClass: 'pistol' }, { attach_grip_primary: [0, -0.05, 0.02], attach_muzzle: [0, 0.05, -0.232] });
const RIFLE = weaponDescriptor({ id: 'test_rifle', animClass: 'rifle' }, {
  attach_grip_primary: [0, -0.052, 0.015], attach_grip_support: [0, 0.023, -0.259], attach_muzzle: [0, 0.052, -0.367],
  attach_sight_front: [0, 0.118, -0.271], attach_sight_rear: [0, 0.118, 0.041], attach_magazine_well: [0, -0.028, -0.125],
  attach_mechanism: [-0.044, 0.059, -0.054],
});
const KNIFE = weaponDescriptor({ id: 'test_knife', animClass: 'knife' }, { attach_grip_primary: [0, 0, 0.05], attach_contact_tip: [0, 0, -0.17] });
const BAT = weaponDescriptor({ id: 'test_bat', animClass: 'bat' }, { attach_grip_primary: [0, 0, 0.3], attach_grip_support: [0, 0, 0.4], attach_contact_tip: [0, 0, -0.42] });
const SWORD = weaponDescriptor({ id: 'test_sword', animClass: 'sword' }, { attach_grip_primary: [0, 0, 0.18], attach_contact_tip: [0, 0, -0.72] });

// targets in the character frame (+X left, +Y up, +Z forward): ahead, high, low, right, left
const TARGETS = [[0.25, 1.45, 12], [0.25, 4, 12], [0.25, -1, 12], [-3, 1.45, 10], [3, 1.45, 10]];

function settle(wp, input, frames = 60, dt = 1 / 60) {
  let o;
  for (let i = 0; i < frames; i++) o = wp.update(null, input, dt);
  return o;
}
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const len = a => Math.hypot(a[0], a[1], a[2]);
/** Distance of point p from the line through a with direction d. */
function lineGap(p, a, d) {
  const n = len(d), v = sub(p, a), t = dot(v, d) / (n * n);
  return len([v[0] - d[0] * t, v[1] - d[1] * t, v[2] - d[2] * t]);
}
/** Angle between the muzzle direction and the line from the muzzle to the target. */
function muzzleError(o, target) {
  const m = o.muzzle.position, d = o.muzzle.direction, to = sub(target, m);
  return Math.acos(Math.min(1, dot(d, to) / (len(d) * len(to))));
}
function allFinite(o) {
  for (const v of o.flat.q) if (!Number.isFinite(v)) return false;
  for (const v of o.weapon.position) if (!Number.isFinite(v)) return false;
  return true;
}

test('descriptor: class fallbacks fill missing sockets and are listed', () => {
  assert.equal(PISTOL.cls, 'pistol');
  assert.ok(PISTOL.fallbacks.includes('support') && PISTOL.fallbacks.includes('sightRear'));
  assert.ok(PISTOL.support[0] < 0, 'the pistol support hand wraps the left side of the grip');
  assert.deepEqual(RIFLE.support, [0, 0.023, -0.259]);
  assert.ok(RIFLE.stock && RIFLE.fallbacks.includes('stock'), 'rifle without attach_stock gets a class stock');
  assert.ok(Object.isFrozen(RIFLE) && Object.isFrozen(RIFLE.grip));
  assert.equal(KNIFE.melee, true);
  assert.equal(KNIFE.muzzle, null);
  assert.equal(SOCKET_NAMES.support, 'attach_grip_support');
  // socket objects with a rotation override the class hand frame (-Z fingers, +Y back of the hand)
  const d = weaponDescriptor({ animClass: 'pistol' }, { attach_grip_primary: { position: [0, -0.05, 0.02], quaternion: [0, 0, 0, 1] } });
  assert.deepEqual([...d.frames.primary.F], [0, 0, -1]);
});

test('classOf: aliases map catalog kinds onto pose classes', () => {
  assert.equal(classOf('smg'), 'rifle');
  assert.equal(classOf('shotgun'), 'rifle');
  assert.equal(classOf('machete'), 'sword');
  assert.equal(classOf('pipe'), 'bat');
  assert.equal(classOf('pistol'), 'pistol');
  for (const cls of Object.keys(CLASSES)) assert.ok(CLASSES[cls].carry, `${cls} has a carry stance`);
});

test('recoil: one shot peaks at the profile rise within 70 ms, the spring settles by `settle`, the climb recovers', () => {
  const profile = { rise: 6, back: 0.03, body: 0.3, settle: 0.22, climb: 0 };
  const r = createRecoil(profile, 7);
  r.kick(1);
  let peak = 0, tPeak = 0;
  for (let t = 1; t <= 300; t++) {
    r.update(1 / 1000);
    if (r.pitch > peak) { peak = r.pitch; tPeak = t; }
  }
  // each shot varies +-10 % (seeded); the 1 ms steps add a few per cent
  assert.ok(Math.abs(peak / (6 * DEG) - 1) <= 0.15, `peak ${peak / DEG} deg`);
  assert.ok(tPeak >= 20 && tPeak <= 70, `peak at ${tPeak} ms`);
  assert.ok(Math.abs(r.pitch) < 0.02 * 6 * DEG + 1e-4, 'settled within 2 % after 300 ms');
  // the slow climb: part of each shot stays up and recovers over `recover`
  const c = createRecoil({ ...profile, climb: 0.25, recover: 0.3 }, 7);
  c.kick(); c.update(0.3);
  assert.ok(c.climb > 0.05 * 6 * DEG && c.pitch > c.climb * 0.5, 'climb still up after 300 ms');
  c.update(0.25); c.update(0.25); c.update(0.25); c.update(0.25);
  assert.ok(c.climb < 0.02 * 6 * DEG, 'climb recovered after 1.3 s');
  // deterministic per seed, and automatic fire climbs
  const a = createRecoil(profile, 3), b = createRecoil(profile, 3);
  a.kick(); b.kick(); a.update(0.03); b.update(0.03);
  assert.equal(a.pitch, b.pitch);
  const auto = createRecoil({ ...profile, climb: 0.2 }, 3);
  let top = 0;
  for (let i = 0; i < 6; i++) { auto.kick(); for (let k = 0; k < 6; k++) { auto.update(1 / 60); top = Math.max(top, auto.pitch); } }
  assert.ok(top > peak * 1.2, 'repeated shots add up');
  auto.reset();
  assert.equal(auto.pitch, 0);
});

for (const tierName of ['HIGH', 'MEDIUM', 'LOW']) {
  test(`pistol ADS (${tierName}): both palms on the grip, rear sight on the eye line, muzzle on target`, () => {
    for (const target of TARGETS) {
      const wp = createWeaponPose(rig, { weapon: PISTOL, tier: tierName });
      const o = settle(wp, { mode: 'ads', aim: target });
      assert.ok(allFinite(o));
      assert.ok(o.stats.palmGap[0] <= 0.015, `right palm ${o.stats.palmGap[0]} at ${target}`);
      assert.ok(o.stats.palmGap[1] <= 0.015, `left palm ${o.stats.palmGap[1]} at ${target}`);
      assert.ok(lineGap(o.sights.rear, o.eye, sub(target, o.eye)) <= 0.015, `rear sight off the eye line at ${target}`);
      assert.ok(muzzleError(o, target) <= 1.5 * DEG, `muzzle ${muzzleError(o, target) / DEG} deg off at ${target}`);
    }
  });

  test(`rifle ADS (${tierName}): stock in the pocket, eye on the sight line, muzzle on target`, () => {
    for (const target of TARGETS) {
      const wp = createWeaponPose(rig, { weapon: RIFLE, tier: tierName });
      const o = settle(wp, { mode: 'ads', aim: target });
      assert.ok(allFinite(o));
      assert.ok(o.stats.palmGap[0] <= 0.015 && o.stats.palmGap[1] <= 0.015, `palms ${[...o.stats.palmGap]} at ${target}`);
      assert.ok(o.stats.stockGap <= 0.04, `stock ${o.stats.stockGap} at ${target}`);
      const sightLine = sub(o.sights.front, o.sights.rear);
      if (WEAPON_TIERS[tierName].weld) assert.ok(lineGap(o.eye, o.sights.rear, sightLine) <= 0.015, `eye ${lineGap(o.eye, o.sights.rear, sightLine)} off the sights at ${target}`);
      assert.ok(muzzleError(o, target) <= 1.5 * DEG, `muzzle ${muzzleError(o, target) / DEG} deg off at ${target}`);
    }
  });
}

test('rifle ADS on HIGH: the cheek weld keeps the neck and head inside the weapon joint limits', () => {
  const skel = createSkeleton(rig);
  const view = createJointLimits(skel, { overrides: WEAPON_LIMIT_OVERRIDES }).view('all');
  const report = new Float32Array(JOINT_COUNT);
  for (const target of TARGETS) {
    const o = settle(createWeaponPose(rig, { weapon: RIFLE, tier: 'HIGH' }), { mode: 'ads', aim: target });
    const p = createPose(); p.q.set(o.flat.q);
    view.apply(p, report, true);
    for (const j of ['neck', 'head']) assert.ok(report[JOINT_INDEX[j]] <= 1 * DEG, `${j} ${report[JOINT_INDEX[j]] / DEG} deg over at ${target}`);
  }
});

test('hip fire and carry: weapon held, hip aims at the target, carry points the muzzle down', () => {
  for (const weapon of [PISTOL, RIFLE]) {
    const hip = settle(createWeaponPose(rig, { weapon, tier: 'HIGH' }), { mode: 'hip', aim: TARGETS[0] });
    assert.ok(hip.stats.palmGap[0] <= 0.015, `${weapon.id} hip palm`);
    assert.ok(muzzleError(hip, TARGETS[0]) <= 1.5 * DEG, `${weapon.id} hip muzzle ${muzzleError(hip, TARGETS[0]) / DEG}`);
    const carry = settle(createWeaponPose(rig, { weapon, tier: 'HIGH' }), { mode: 'carry' });
    assert.ok(carry.stats.palmGap[0] <= 0.015, `${weapon.id} carry palm`);
    const down = Math.asin(-carry.muzzle.direction[1]) / DEG;
    assert.ok(down >= 20 && down <= 60, `${weapon.id} low ready muzzle ${down} deg down`);
    assert.equal(carry.weapon.state, 'hand');
  }
});

test('ADS blend is smooth: no frame jumps the weapon more than 8 cm', () => {
  const wp = createWeaponPose(rig, { weapon: RIFLE, tier: 'HIGH' });
  settle(wp, { mode: 'carry' });
  let prev = null, worst = 0;
  for (let i = 0; i < 40; i++) {
    const o = wp.update(null, { mode: i < 20 ? 'ads' : 'carry', aim: TARGETS[0] }, 1 / 60);
    if (prev) worst = Math.max(worst, len(sub(o.weapon.position, prev)));
    prev = o.weapon.position.slice();
  }
  assert.ok(worst <= 0.08, `largest step ${worst}`);
});

test('fire: recoil lifts the muzzle and returns it', () => {
  const wp = createWeaponPose(rig, { weapon: PISTOL, tier: 'HIGH', seed: 4 });
  const o0 = settle(wp, { mode: 'ads', aim: TARGETS[0] });
  const d0 = o0.muzzle.direction.slice();
  assert.equal(wp.fire(), true);
  let lift = 0;
  for (let i = 0; i < 6; i++) { const o = wp.update(null, { mode: 'ads', aim: TARGETS[0] }, 1 / 60); lift = Math.max(lift, o.muzzle.direction[1] - d0[1]); }
  assert.ok(lift > Math.sin(2 * DEG), `muzzle rise ${lift}`);
  const back = settle(wp, { mode: 'ads', aim: TARGETS[0] }, 40);
  assert.ok(muzzleError(back, TARGETS[0]) <= 1.5 * DEG, 'back on target after the recoil settles');
  assert.equal(createWeaponPose(rig, { weapon: KNIFE }).fire(), false, 'melee weapons do not fire');
});

for (const [weapon, empty, expected] of [
  [PISTOL, false, ['magOut', 'magGrab', 'magIn', 'reloaded']],
  [PISTOL, true, ['magOut', 'magGrab', 'magIn', 'rack', 'reloaded']],
  [RIFLE, false, ['magOut', 'magGrab', 'magIn', 'reloaded']],
  [RIFLE, true, ['magOut', 'magGrab', 'magIn', 'rack', 'reloaded']],
]) {
  test(`reload ${weapon.cls} ${empty ? 'empty' : 'tactical'}: events in order, magazine travels, hands stay on`, () => {
    const wp = createWeaponPose(rig, { weapon, tier: 'HIGH' });
    settle(wp, { mode: 'ads', aim: TARGETS[0] });
    assert.equal(wp.reload({ empty }), true);
    const events = [], states = new Set();
    let maxPalm = 0, o;
    for (let i = 0; i < Math.ceil(weapon.reload * 60) + 30; i++) {
      o = wp.update(null, { mode: 'ads', aim: TARGETS[0] }, 1 / 60);
      events.push(...o.events);
      states.add(o.magazine.state);
      if (o.reloading) maxPalm = Math.max(maxPalm, o.stats.palmGap[0]);
      assert.ok(allFinite(o));
    }
    assert.deepEqual(events, expected);
    assert.ok(states.has('hand') && states.has('weapon'), `magazine states ${[...states]}`);
    assert.ok(maxPalm <= 0.02, `firing hand left the grip by ${maxPalm}`);
    assert.equal(o.reloading, false);
    assert.equal(o.ready, true);
  });
}

test('draw and holster: weapon starts on its mount, reaches the hand, holsters before the next draw', () => {
  const wp = createWeaponPose(rig, { weapon: null, tier: 'HIGH' });
  wp.select(RIFLE);
  let o = wp.update(null, { mode: 'ads', aim: TARGETS[0] }, 1 / 60);
  assert.equal(o.weapon.state, 'holster');
  assert.equal(o.drawing, true);
  assert.equal(o.ready, false);
  let prev = o.weapon.position.slice(), worst = 0, frames = 0;
  while (!o.ready && frames++ < 120) {
    o = wp.update(null, { mode: 'ads', aim: TARGETS[0] }, 1 / 60);
    worst = Math.max(worst, len(sub(o.weapon.position, prev)));
    prev = o.weapon.position.slice();
  }
  assert.equal(o.ready, true);
  assert.equal(o.weapon.state, 'hand');
  assert.ok(frames / 60 <= CLASSES.rifle.draw + 0.1, `draw took ${frames / 60} s`);
  assert.ok(worst <= 0.1, `weapon jumped ${worst} m in one frame`);
  // switch to the pistol: the rifle goes back first, then the pistol comes out
  wp.select(PISTOL);
  const seen = [];
  for (let i = 0; i < 120; i++) {
    o = wp.update(null, { mode: 'carry' }, 1 / 60);
    if (seen[seen.length - 1] !== o.weapon.id) seen.push(o.weapon.id);
    if (o.ready && o.weapon.id === PISTOL.id) break;
  }
  assert.deepEqual(seen, [RIFLE.id, PISTOL.id]);
  assert.equal(o.ready, true);
  // holster only
  wp.select(null);
  for (let i = 0; i < 90; i++) o = wp.update(null, { mode: 'carry' }, 1 / 60);
  assert.notEqual(o.weapon.state, 'hand');
});

test('select, reload and swing mark the output busy before the next update (hosts that only animate a busy layer)', () => {
  const wp = createWeaponPose(rig, { weapon: null, tier: 'LOW' });
  let o = wp.update(null, { mode: 'carry' }, 1 / 60);
  assert.equal(o.busy, false);
  wp.select(PISTOL);
  assert.equal(wp.out.busy, true, 'a draw on an idle body must ask for frames');
  assert.equal(wp.out.ready, false);
  for (let i = 0; i < 120 && o.busy; i++) o = wp.update(null, { mode: 'carry' }, 1 / 60);
  assert.equal(o.ready, true);
  assert.equal(o.busy, false);
  assert.equal(wp.reload({}), true);
  assert.equal(wp.out.busy, true, 'a reload asks for frames');
  for (let i = 0; i < 400 && o.busy; i++) o = wp.update(null, { mode: 'carry' }, 1 / 60);
  assert.equal(o.ready, true);
  assert.equal(o.busy, false);
  wp.select(null);
  assert.equal(wp.out.busy, true, 'a holster asks for frames');
  const knife = createWeaponPose(rig, { weapon: KNIFE, tier: 'LOW' });
  knife.update(null, { mode: 'guard' }, 1 / 60);
  assert.equal(knife.out.busy, true, 'the guard is still blending in');
  for (let i = 0; i < 120 && knife.out.busy; i++) knife.update(null, { mode: 'guard' }, 1 / 60);
  assert.equal(knife.out.busy, false);
  assert.ok(knife.swing());
  assert.equal(knife.out.busy, true, 'a swing asks for frames');
});

test('a host that animates only a busy layer ends the draw with both hands on the gun (hosts that skip idle frames)', () => {
  for (const tier of ['HIGH', 'MINIMAL']) {
    for (const weapon of [PISTOL, RIFLE]) {
      for (const mode of ['carry', 'ads']) {
        const wp = createWeaponPose(rig, { weapon: null, tier });
        wp.update(null, { mode }, 1 / 60);
        wp.select(weapon);
        let o = wp.out, frames = 0;
        while (o.busy && frames < 300) { o = wp.update(null, { mode, aim: TARGETS[0] }, 1 / 60); frames++; }
        assert.ok(frames < 300, `${tier} ${weapon.id} ${mode}: settles`);
        assert.equal(o.ready, true);
        // the frozen pose: hands on their sockets, the support weight where the stance wants it
        assert.ok(o.stats.palmGap[0] <= 0.015 && o.stats.palmGap[1] <= 0.015, `${tier} ${weapon.id} ${mode}: palms ${o.stats.palmGap}`);
        const still = wp.update(null, { mode, aim: TARGETS[0] }, 1 / 60);
        assert.ok(still.stats.palmGap[1] <= 0.015 && !still.busy, `${tier} ${weapon.id} ${mode}: one more frame changes nothing`);
      }
    }
  }
});

test('melee guards: blade forward with the free hand up, bat up over the right shoulder', () => {
  for (const weapon of [KNIFE, SWORD]) {
    const o = settle(createWeaponPose(rig, { weapon, tier: 'HIGH' }), { mode: 'guard', aim: TARGETS[0] });
    assert.ok(o.stats.palmGap[0] <= 0.015, `${weapon.id} palm`);
    const P = o.fk.P, lh = JOINT_INDEX.leftHand * 3, hips = JOINT_INDEX.hips * 3;
    assert.ok(P[lh + 1] - P[hips + 1] > 0.25 && P[lh + 2] > 0.1, `${weapon.id}: free hand raised in front`);
    assert.ok(o.muzzle.direction[2] > 0.3, `${weapon.id} points forward`);
  }
  const bat = settle(createWeaponPose(rig, { weapon: BAT, tier: 'HIGH' }), { mode: 'guard', aim: TARGETS[0] });
  assert.ok(bat.stats.palmGap[0] <= 0.015 && bat.stats.palmGap[1] <= 0.015, `bat palms ${[...bat.stats.palmGap]}`);
  assert.ok(bat.muzzle.direction[1] > 0.6, 'bat tip up');
});

test('melee swings: wind-up, contact in front at the target, follow-through, events in order, feet planted', () => {
  const MELEE = [[KNIFE, 'slash'], [KNIFE, 'thrust'], [SWORD, 'cut'], [SWORD, 'thrust'], [BAT, 'swing']];
  const target = [0, 1.2, 3];
  for (const tierName of ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']) for (const [weapon, kind] of MELEE) {
    const wp = createWeaponPose(rig, { weapon, tier: tierName });
    const input = { mode: 'guard', aim: target };
    const rest = settle(wp, input, 40);
    const feet0 = [JOINT_INDEX.leftFoot, JOINT_INDEX.rightFoot].map(j => [...rest.fk.P.subarray(j * 3, j * 3 + 3)]);
    const sw = wp.swing(kind);
    assert.ok(sw && sw.kind === kind && sw.duration > 0.3, `${weapon.id} ${kind}`);
    assert.ok(sw.contact[0] > 0.3 * sw.duration && sw.contact[1] >= sw.contact[0], `${weapon.id} ${kind}: wind-up before contact`);
    assert.equal(wp.swing(kind), null, 'a swing in progress is not restarted');
    const events = [];
    let contactTip = null, maxPalm = 0, maxFoot = 0, hipsTurn = 0;
    for (let t = 0; t < sw.duration + 0.1; t += 1 / 120) {
      const o = wp.update(null, input, 1 / 120);
      events.push(...o.events);
      assert.ok(allFinite(o), `${tierName} ${weapon.id} ${kind} finite`);
      if (o.swing.contact && !contactTip) contactTip = [...o.muzzle.position];
      maxPalm = Math.max(maxPalm, o.stats.palmGap[0]);
      [JOINT_INDEX.leftFoot, JOINT_INDEX.rightFoot].forEach((j, i) => { maxFoot = Math.max(maxFoot, len(sub(o.fk.P.subarray(j * 3, j * 3 + 3), feet0[i]))); });
      const h = o.fk.W.subarray(JOINT_INDEX.hips * 4, JOINT_INDEX.hips * 4 + 4);
      hipsTurn = Math.max(hipsTurn, 2 * Math.asin(Math.min(1, Math.abs(h[1]))));
    }
    const order = events.filter(e => ['windup', 'contact', 'contactEnd', 'follow', 'swingEnd'].includes(e));
    assert.deepEqual(order, ['windup', 'contact', 'contactEnd', 'follow', 'swingEnd'], `${weapon.id} ${kind}: ${events}`);
    assert.ok(contactTip, `${weapon.id} ${kind}: a contact frame`);
    assert.ok(contactTip[2] > 0.45 && contactTip[1] > 0.7 && contactTip[1] < 1.7, `${weapon.id} ${kind}: contact in front ${contactTip}`);
    assert.ok(Math.abs(Math.atan2(contactTip[0], contactTip[2])) < 0.75, `${weapon.id} ${kind}: contact toward the target ${contactTip}`);
    assert.ok(maxPalm <= 0.02, `${tierName} ${weapon.id} ${kind}: hand on the grip through the swing (${maxPalm.toFixed(3)} m)`);
    assert.ok(maxFoot <= 0.02, `${tierName} ${weapon.id} ${kind}: feet planted (${maxFoot.toFixed(3)} m)`);
    if (tierName === 'MINIMAL') assert.ok(hipsTurn < 0.01, 'MINIMAL keeps the hips');
    else assert.ok(hipsTurn > 0.12, `${tierName} ${weapon.id} ${kind}: the hips lead (${hipsTurn.toFixed(2)} rad)`);
    assert.equal(wp.out.swing.active, false);
    assert.equal(wp.out.ready, true, 'ready again after the swing');
  }
});

test('melee weight: the bat swings slower than the knife, a heavier weapon of a class slower still, firearms do not swing', () => {
  const dur = w => createWeaponPose(rig, { weapon: w }).swing().duration;
  assert.ok(dur(BAT) > 2 * dur(KNIFE), `bat ${dur(BAT)} knife ${dur(KNIFE)}`);
  assert.ok(dur(SWORD) > dur(KNIFE) && dur(BAT) > dur(SWORD));
  const heavy = weaponDescriptor({ id: 'heavy_bat', animClass: 'bat', massKg: 1.5 }, { attach_grip_primary: [0, 0, 0.3], attach_grip_support: [0, 0, 0.4], attach_contact_tip: [0, 0, -0.42] });
  assert.ok(dur(heavy) > dur(BAT) * 1.15, 'a 1.5 kg bat swings slower than the 0.95 kg reference');
  assert.equal(createWeaponPose(rig, { weapon: PISTOL }).swing(), null);
  const drawing = createWeaponPose(rig, {}).select(KNIFE);
  assert.equal(drawing.swing(), null, 'no swing before the draw finishes');
});

test('melee block: the guard blends to the block stance and back; a swing cancels it', () => {
  for (const weapon of [KNIFE, SWORD, BAT]) {
    const wp = createWeaponPose(rig, { weapon, tier: 'MEDIUM' });
    const guard = settle(wp, { mode: 'guard', aim: TARGETS[0] });
    const g = [...guard.weapon.position];
    const blocked = settle(wp, { mode: 'carry', block: 1, aim: TARGETS[0] }, 30);
    assert.ok(blocked.swing.block > 0.95, `${weapon.id} block weight`);
    assert.ok(len(sub(blocked.weapon.position, g)) > 0.05, `${weapon.id} moved into the block`);
    assert.ok(blocked.stats.palmGap[0] <= 0.02 && blocked.stats.palmGap[1] <= 0.02, `${weapon.id} hands on the weapon`);
    assert.ok(allFinite(blocked));
    if (weapon === BAT) assert.ok(blocked.muzzle.direction[0] < -0.7, 'bat barrel across to the right');
    else assert.ok(blocked.muzzle.position[1] > 1.3, `${weapon.id} blade raised`);
    wp.swing();
    const o = settle(wp, { mode: 'guard', block: 1, aim: TARGETS[0] }, 10);
    assert.ok(o.swing.active && o.swing.block < 0.6, 'the swing takes over from the block');
  }
});

test('every GameSystems weapons catalog entry gets a pose class and poses finite', () => {
  const catalog = JSON.parse(readFileSync(new URL('../extensions/weapons/catalog.json', import.meta.url), 'utf8'));
  assert.ok(catalog.weapons.length > 10);
  for (const entry of catalog.weapons) {
    const d = weaponDescriptor(entry);
    assert.ok(classOf(entry.animClass ?? entry.class), `${entry.id}: animClass ${entry.animClass} has a pose class`);
    assert.equal(d.holsterMount, entry.holster);
    if (entry.firearm?.reload) assert.equal(d.reload, entry.firearm.reload);
    const o = settle(createWeaponPose(rig, { weapon: d, tier: 'LOW' }), { mode: d.melee ? 'guard' : 'ads', aim: TARGETS[0] }, 30);
    assert.ok(allFinite(o), entry.id);
    assert.ok(o.stats.palmGap[0] <= 0.02, `${entry.id} palm ${o.stats.palmGap[0]}`);
  }
});

test('every tier and class stays finite through all modes', () => {
  for (const tierName of Object.keys(WEAPON_TIERS)) {
    for (const weapon of [PISTOL, RIFLE, KNIFE, SWORD, BAT]) {
      const wp = createWeaponPose(rig, { weapon, tier: tierName });
      for (const mode of ['carry', 'hip', 'ads', 'guard']) {
        const o = settle(wp, { mode, aim: TARGETS[1], running: mode === 'carry' }, 20);
        assert.ok(allFinite(o), `${tierName} ${weapon.id} ${mode}`);
      }
    }
  }
});
