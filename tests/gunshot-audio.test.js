import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { createGunshotPlayer, environmentFromProbes, createEnvironmentTracker, fileName, pickTake, resolveProfile,
  shotMix, tailTake, compressorMakeupDb, clipCurve, TIER_LIMITS } from '../extensions/gunshot-audio/index.js';
import { assertCatalog, indexCatalog, resolveWeapon, soundProfile, validateCatalog } from '../extensions/weapons/index.js';

const catalog = JSON.parse(readFileSync(new URL('../extensions/weapons/catalog.json', import.meta.url), 'utf8'));
const banks = JSON.parse(readFileSync(new URL('../audio/gunshots/licences.json', import.meta.url), 'utf8'));
const profiles = catalog.soundProfiles;
const seq = values => { let i = 0; return () => values[i++ % values.length]; };

test('every firearm and suppressor sound kind has a profile, and every profile has its bank files', () => {
  assertCatalog(catalog);
  const files = new Set(banks.files.map(f => f.file));
  const kinds = new Set();
  for (const weapon of catalog.weapons) if (weapon.firearm) kinds.add(weapon.firearm.sound.kind);
  for (const attachment of catalog.attachments) if (attachment.suppressor) kinds.add(attachment.suppressor.sound);
  for (const kind of kinds) {
    const p = profiles[kind];
    assert.ok(p, kind);
    for (let t = 0; t < banks.takes; t++) {
      assert.ok(files.has(fileName('crack', p.bank, t)), `${kind} crack ${t}`);
      assert.ok(files.has(fileName('body', p.bank, t)), `${kind} body ${t}`);
      if (p.mechanism !== 'none') assert.ok(files.has(fileName('mech', p.mechanism, t)), `${kind} mech ${t}`);
    }
  }
  for (const env of ['street', 'open', 'indoor']) for (let t = 0; t < banks.takes; t++) assert.ok(files.has(fileName('tail', env, t)));
  for (const entry of banks.files) {
    assert.equal(entry.licence, 'CC0-1.0');
    assert.ok(existsSync(new URL('../audio/gunshots/' + entry.file, import.meta.url)), entry.file);
  }
});

test('a broken sound profile fails validation', () => {
  const bad = structuredClone(catalog);
  bad.soundProfiles.pistol.mechanism = 'lever';
  delete bad.soundProfiles.shotgun;
  const { ok, errors } = validateCatalog(bad);
  assert.equal(ok, false);
  assert.ok(errors.some(e => e.includes('sound profile pistol: mechanism')));
  assert.ok(errors.some(e => e.includes('no sound profile for shotgun')));
});

test('resolveWeapon carries the profile; a suppressor swaps the blast but keeps the action', () => {
  const index = indexCatalog(catalog);
  const plain = resolveWeapon(index, 'kestrel', {});
  assert.equal(plain.sound.profile.bank, 'pistol');
  assert.equal(plain.sound.profile.mechanism, 'slide');
  const quiet = resolveWeapon(index, 'harrier', { muzzle: 'supp-pistol' });
  assert.equal(quiet.sound.kind, 'suppressed-pistol');
  assert.equal(quiet.sound.profile.bank, 'suppressed-pistol');
  assert.equal(quiet.sound.profile.mechanism, 'carrier');
  assert.ok(quiet.sound.loudness < plain.sound.loudness);
  assert.equal(soundProfile(index, 'nope'), null);
  assert.equal(resolveWeapon(index, 'vesper', {}).sound.profile.mechanism, 'cylinder');
  assert.equal(resolveWeapon(index, 'heron', {}).sound.profile.mechanism, 'bolt');
});

test('distance: dry falls faster than the tail, highs go first, far shots are a band-passed pop, then silence', () => {
  const p = resolveProfile({ kind: 'pistol', loudness: 35 }, profiles);
  const own = shotMix({ profile: p, own: true });
  assert.equal(own.delay, 0);
  assert.equal(own.filter, null);
  assert.ok(own.mech > 0 && own.body > 0);
  const near = shotMix({ profile: p, distance: 10 });
  const mid = shotMix({ profile: p, distance: 80 });
  const far = shotMix({ profile: p, distance: 220 });
  assert.ok(near.crack > mid.crack && mid.crack > 0);
  assert.ok(mid.tail / mid.crack > near.tail / near.crack, 'more echo with distance');
  assert.ok(mid.filter.frequency < near.filter.frequency, 'air absorption');
  assert.equal(mid.mech, 0);
  assert.equal(far.far, true);
  assert.equal(far.body, 0);
  assert.equal(far.filter.type, 'bandpass');
  assert.ok(Math.abs(far.delay - 220 / 343) < 1e-9);
  assert.equal(shotMix({ profile: p, distance: 400 }), null);
  const occluded = shotMix({ profile: p, distance: 10, occluded: true });
  assert.ok(occluded.crack < near.crack && occluded.filter.frequency <= 900);
  // A sniper carries much further than a suppressed pistol.
  assert.ok(shotMix({ profile: resolveProfile({ kind: 'sniper', loudness: 70 }, profiles), distance: 500 }));
  assert.equal(shotMix({ profile: resolveProfile({ kind: 'suppressed-pistol', loudness: 10.5 }, profiles), distance: 120 }), null);
});

test('tiers: minimal and low skip NPC mechanics; minimal leaves near shots unfiltered', () => {
  const p = resolveProfile('rifle', profiles);
  assert.equal(shotMix({ profile: p, distance: 5, tier: 'minimal' }).mech, 0);
  assert.equal(shotMix({ profile: p, distance: 5, tier: 'low' }).mech, 0);
  assert.ok(shotMix({ profile: p, own: true, tier: 'low' }).mech > 0);
  assert.equal(shotMix({ profile: p, distance: 5, tier: 'minimal' }).filter, null);
  assert.ok(TIER_LIMITS.minimal.shots < TIER_LIMITS.high.shots);
});

test('takes never repeat back to back', () => {
  let last = -1;
  const random = seq([0, .1, .5, .9, .3, .7, .2]);
  for (let i = 0; i < 50; i++) { const next = pickTake(3, last, random); assert.notEqual(next, last); last = next; }
});

test('environment from probes: canyon, one facade, open, indoor', () => {
  const street = environmentFromProbes({ walls: [9, null, 11, null] });
  assert.equal(street.kind, 'street');
  assert.equal(street.take, 1);
  assert.equal(environmentFromProbes({ walls: [7, 35, 8, 30] }).take, 0);
  const side = environmentFromProbes({ walls: [12, null, null, null] });
  assert.equal(side.kind, 'street');
  assert.ok(side.gain < street.gain);
  assert.equal(environmentFromProbes({ walls: [null, null, null, null] }).kind, 'open');
  assert.equal(environmentFromProbes({ walls: [3, 4, 3, 5], ceiling: 2.6 }).kind, 'indoor');
  assert.equal(environmentFromProbes({ walls: [], indoor: true }).kind, 'indoor');
  const tracker = createEnvironmentTracker({ hold: 2 });
  tracker.update({ walls: [null, null, null, null] });
  assert.equal(tracker.current.kind, 'street', 'one open probe does not flip the space');
  tracker.update({ walls: [null, null, null, null] });
  assert.equal(tracker.current.kind, 'open');
  assert.ok([0, 1, 2].includes(tailTake({ kind: 'open' }, 0, Math.random)));
});

test('limiter helpers: make-up trim and a curve that never reaches full scale', () => {
  assert.ok(Math.abs(compressorMakeupDb(-3, 1, 20) - 1.14) < 0.05);
  const curve = clipCurve(10 ** (-0.3 / 20));
  assert.ok(Math.max(...curve) < 1 && Math.min(...curve) > -1);
  assert.ok(Math.abs(curve[Math.floor(curve.length * 0.6)] - (0.2 * 2)) < 1e-3, 'linear below the knee');
});

// A minimal fake Web Audio context: enough to count nodes and run the player's lifecycle in Node.
function fakeContext() {
  const created = [];
  const param = value => ({ value, setTargetAtTime() {}, cancelScheduledValues() {} });
  const node = type => {
    const n = { type, connections: [], connect(to) { this.connections.push(to); return to; }, disconnect() { this.connections.length = 0; this.disconnected = true; } };
    created.push(n);
    return n;
  };
  const ctx = {
    currentTime: 0, state: 'running', created,
    createGain() { return Object.assign(node('gain'), { gain: param(1) }); },
    createBiquadFilter() { return Object.assign(node('filter'), { frequency: param(350), Q: param(1), type: 'lowpass' }); },
    createStereoPanner() { return Object.assign(node('stereo'), { pan: param(0) }); },
    createPanner() { return Object.assign(node('panner'), { positionX: param(0), positionY: param(0), positionZ: param(0) }); },
    createBufferSource() {
      return Object.assign(node('source'), { playbackRate: param(1), start(when) { this.when = when; }, stop() { this.stopped = true; } });
    },
    decodeAudioData: async () => ({ duration: 0.5, getChannelData: () => new Float32Array(1) }),
  };
  return ctx;
}

test('player: a near NPC shot builds at most 4 sources and 12 nodes, all released when they end', async () => {
  const loaded = [];
  const shots = createGunshotPlayer({ profiles, load: async file => { loaded.push(file); return new ArrayBuffer(8); }, random: seq([.2, .6, .9]) });
  const ctx = fakeContext();
  const out = ctx.createGain();
  shots.attach(ctx, out);
  await shots.preload([{ kind: 'pistol' }]);
  assert.ok(loaded.includes('crack_pistol_01.ogg') && loaded.includes('mech_slide_03.ogg') && loaded.includes('tail_open_02.ogg'));
  const before = ctx.created.length;
  shots.setListener([0, 0, 0], [0, 0, -1]);
  const mix = shots.fire({ sound: { kind: 'pistol', loudness: 35 }, position: [6, 0, 0] });
  assert.ok(mix && mix.mech > 0);
  const made = ctx.created.slice(before);
  const sources = made.filter(n => n.type === 'source');
  assert.equal(sources.length, 4);
  assert.ok(made.length <= 12, `${made.length} nodes`);
  const pan = made.find(n => n.type === 'stereo');
  assert.ok(pan.pan.value > 0.9, 'a shot to the right pans right');
  for (const s of sources) s.onended();
  assert.ok(made.every(n => n.disconnected || n.type === 'source'));
  // Far: no body or mechanics, a delay, a band-pass.
  const far = shots.fire({ sound: { kind: 'pistol', loudness: 35 }, position: [200, 0, 0] });
  assert.equal(far.body, 0);
  const farSources = ctx.created.filter(n => n.type === 'source').slice(4);
  assert.equal(farSources.length, 2);
  assert.ok(farSources[0].when > 0.5);
  // Own shot on minimal: no panner, no filter.
  shots.setQuality('minimal');
  const n0 = ctx.created.length;
  shots.fire({ sound: 'pistol', own: true });
  const ownNodes = ctx.created.slice(n0);
  assert.equal(ownNodes.filter(n => n.type === 'stereo' || n.type === 'panner').length, 0);
  assert.equal(ownNodes.filter(n => n.type === 'source').length, 3, 'crack, body, tail on minimal');
});

test('player: rapid fire steals the oldest shot past the tier cap and never plays without a context', async () => {
  const shots = createGunshotPlayer({ profiles, load: async () => new ArrayBuffer(8) });
  assert.equal(shots.fire({ sound: 'smg' }), null);
  const ctx = fakeContext();
  shots.attach(ctx, ctx.createGain());
  shots.setQuality('minimal');
  await shots.preload(['smg']);
  for (let i = 0; i < 12; i++) shots.fire({ sound: 'smg', own: true });
  const stats = shots.stats();
  assert.equal(stats.fired, 12);
  assert.ok(stats.stolen >= 8);
  assert.ok(stats.live <= TIER_LIMITS.minimal.shots && stats.liveTails <= TIER_LIMITS.minimal.tails);
});
