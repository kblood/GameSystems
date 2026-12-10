// perception (shared stimulus channel), social (temperament, interactions, conversations, following, initiative) and
// barks (manifest, voice choice, scheduler, web-audio player with a fake context). All pure, all in node.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createPerceptionSystem, createSpatialHash, STIMULUS_KINDS } from '../../extensions/perception/index.js';
import { rollTemperament, temperamentLabel, createPerson, respond, witnessReaction, createConversation, stepConversation, spoke,
  observeConversation, createFollowTracker, updateFollow, pickInitiative, createShortMemory, stepMood } from '../../extensions/social/index.js';
import { parseVoiceManifest, voiceLines, pickVoice, createBarkScheduler, categoryChain, BARK_CATEGORIES, createBarkPlayer }
  from '../../extensions/barks/index.js';
import { createRng } from '../../extensions/ai/math.js';

const rng = seed => createRng(seed).next;
const T = (over = {}) => ({ boldness: 0.5, nerves: 0.5, warmth: 0.5, temper: 0.5, chattiness: 0.5, label: 'reserved', ...over });

test('spatial hash: set, move across cells, query and nearest, remove', () => {
  const h = createSpatialHash(10);
  h.set('a', 1, 1); h.set('b', 25, 0); h.set('c', -3, 4);
  assert.deepEqual(h.query(0, 0, 6).sort(), ['a', 'c']);
  h.set('a', 50, 50);
  assert.deepEqual(h.query(0, 0, 6), ['c']);
  assert.equal(h.nearest(24, 1, 5), 'b');
  assert.equal(h.remove('b'), true);
  assert.equal(h.nearest(24, 1, 5), null);
  assert.equal(h.size, 2);
});

test('perception: a gunshot is heard inside its radius, not beyond; one notice per perceiver per one-shot stimulus', () => {
  const notices = [];
  const p = createPerceptionSystem({ quality: 'high', onPerceive: e => notices.push(e) });
  p.addPerceiver('near', { x: 10, z: 0, yaw: Math.PI });
  p.addPerceiver('far', { x: 200, z: 0 });
  p.emit({ kind: 'gunshot', position: [0, 0, 0], sourceId: 'player' });
  p.step(0.1); p.step(0.1);
  assert.deepEqual(notices.map(n => n.perceiver.id), ['near']);
  assert.ok(notices[0].strength > 0.5);
  assert.equal(p.witnesses(0, 0, 40, { kind: 'gunshot' }).length, 1);
  assert.equal(p.recall('near').kind, 'gunshot');
});

test('perception: a weapon is seen only inside the view cone and with line of sight; walls block it', () => {
  const notices = [];
  let wall = false;
  const p = createPerceptionSystem({ raycast: () => wall, onPerceive: e => notices.push(e.perceiver.id) });
  p.addPerceiver('facing', { x: 0, z: 6, yaw: Math.PI });   // looks towards -z, at the origin
  p.addPerceiver('away', { x: 0, z: -6, yaw: Math.PI });    // looks away from the origin
  p.emit({ kind: 'weapon', position: [0, 0, 0], sourceId: 'player', key: 'player:weapon' });
  p.step(0.1);
  assert.deepEqual(notices, ['facing']);
  // Continuous: re-emitting refreshes, and it is reported again only after the profile's repeat time.
  notices.length = 0;
  for (let i = 0; i < 10; i++) { p.emit({ kind: 'weapon', position: [0, 0, 0], sourceId: 'player', key: 'player:weapon' }); p.step(0.1); }
  assert.deepEqual(notices, []);
  for (let i = 0; i < 40; i++) { p.emit({ kind: 'weapon', position: [0, 0, 0], sourceId: 'player', key: 'player:weapon' }); p.step(0.1); }
  assert.ok(notices.includes('facing'));
  const q = createPerceptionSystem({ raycast: () => true, onPerceive: e => notices.push('walled:' + e.perceiver.id) });
  q.addPerceiver('facing', { x: 0, z: 6, yaw: Math.PI });
  q.emit({ kind: 'weapon', position: [0, 0, 0], sourceId: 'player' });
  q.step(0.1);
  assert.ok(!notices.includes('walled:facing'));
});

test('perception: time slicing visits a budget of perceivers per step and the ray budget defers, never drops', () => {
  const seen = new Set();
  let rays = 0;
  const p = createPerceptionSystem({ quality: 'minimal', raycast: () => { rays++; return false; }, onPerceive: e => seen.add(e.perceiver.id) });
  for (let i = 0; i < 30; i++) p.addPerceiver(`p${i}`, { x: Math.cos(i) * 8, z: Math.sin(i) * 8, yaw: Math.atan2(-Math.cos(i), -Math.sin(i)) });
  p.emit({ kind: 'aim', position: [0, 0, 0], sourceId: 'player', duration: 10 });
  p.step(0.016);
  assert.equal(p.stats().visits, 6, 'minimal visits 6 per step');
  assert.ok(rays <= 2, 'minimal casts at most 2 rays per step');
  for (let i = 0; i < 60; i++) p.step(0.016);
  assert.equal(seen.size, 30, 'everyone is reached within a few steps');
});

test('perception: darkness and fog shorten sight; the source never perceives itself', () => {
  const p = createPerceptionSystem({});
  const self = p.addPerceiver('player', { x: 0, z: 0 });
  p.setEnvironment({ visibility: 0.2 });
  p.addPerceiver('watcher', { x: 0, z: 10, yaw: Math.PI });
  const notices = [];
  p.on(e => notices.push(e.perceiver.id));
  p.emit({ kind: 'weapon', position: [0, 0, 0], sourceId: 'player' });
  p.step(0.1);
  assert.deepEqual(notices, [], 'fog: 16 m x 0.2 = 3.2 m');
  assert.equal(self.memory.length, 0);
  assert.ok(STIMULUS_KINDS.gunshot.crime);
});

test('temperament: seeded, labelled, and body hints shift boldness', () => {
  const a = rollTemperament(rng(5), { age: 0.3 }), b = rollTemperament(rng(5), { age: 0.3 });
  assert.deepEqual(a, b);
  let bold = 0, slight = 0;
  for (let i = 1; i <= 200; i++) { bold += rollTemperament(rng(i), { build: 1 }).boldness; slight += rollTemperament(rng(i), { build: -1 }).boldness; }
  assert.ok(bold > slight);
  assert.equal(temperamentLabel(T({ temper: 0.8, boldness: 0.7 })), 'hothead');
  assert.equal(temperamentLabel(T({ nerves: 0.8, boldness: 0.2 })), 'timid');
  const labels = new Set(Array.from({ length: 300 }, (_, i) => rollTemperament(rng(i + 1)).label));
  assert.ok(labels.size >= 5, [...labels].join());
});

test('respond: a friendly person smiles at a greeting, a grumpy one brushes it off, greeting spam annoys', () => {
  const friendly = createPerson(T({ warmth: 0.9, chattiness: 0.7 }));
  assert.equal(respond(friendly, 'greet', {}, 0, () => 0.5).outcome, 'smile');
  const grumpy = createPerson(T({ warmth: 0.1 }));
  assert.equal(respond(grumpy, 'greet', {}, 0, () => 0.5).outcome, 'brush_off');
  const spammed = createPerson(T({ warmth: 0.9 }));
  respond(spammed, 'greet', {}, 0, () => 0.5); respond(spammed, 'greet', {}, 2, () => 0.5);
  assert.equal(respond(spammed, 'greet', {}, 4, () => 0.5).outcome, 'brush_off');
});

test('respond: compliments build rapport; an earlier insult sours them', () => {
  const p = createPerson(T({ warmth: 0.6 }));
  const r = respond(p, 'compliment', {}, 0, () => 0.5);
  assert.ok(['smile', 'nod'].includes(r.outcome));
  assert.ok(p.mood.rapport > 0);
  const q = createPerson(T({ warmth: 0.6 }));
  respond(q, 'insult', {}, 0, () => 0.5);
  assert.ok(['retort', 'brush_off'].includes(respond(q, 'compliment', {}, 5, () => 0.5).outcome));
});

test('respond: insults escalate by temperament: a hothead fights on the second, a timid person flees or calls the police', () => {
  const hot = createPerson(T({ temper: 0.9, boldness: 0.8, nerves: 0.2, warmth: 0.3 }));
  assert.ok(['threaten', 'retort'].includes(respond(hot, 'insult', {}, 0, () => 0.5).outcome));
  assert.equal(respond(hot, 'insult', {}, 3, () => 0.5).outcome, 'fight');
  const fromCar = createPerson(T({ temper: 0.9, boldness: 0.8, nerves: 0.2 }));
  respond(fromCar, 'insult', { inVehicle: true }, 0, () => 0.5);
  assert.equal(respond(fromCar, 'insult', { inVehicle: true }, 3, () => 0.5).outcome, 'threaten', 'no fist fight through a car window');
  const timid = createPerson(T({ nerves: 0.85, boldness: 0.2 }));
  respond(timid, 'insult', {}, 0, () => 0.5);
  const second = respond(timid, 'insult', {}, 3, () => 0.1);
  assert.equal(second.outcome, 'call_police');
  assert.equal(second.report, 'harassment');
});

test('respond: a drawn weapon changes everything; aiming makes people cower or flee and report menacing', () => {
  const p = createPerson(T({ warmth: 0.9 }));
  const armed = respond(p, 'greet', { armed: true }, 0, () => 0.5);
  assert.notEqual(armed.outcome, 'smile');
  const q = createPerson(T());
  const aimed = respond(q, 'greet', { armed: true, aiming: true }, 0, () => 0.5);
  assert.ok(['cower', 'flee'].includes(aimed.outcome));
  assert.equal(aimed.report, 'menacing');
});

test('witness reactions: gunfire panics, a weapon on a passer-by makes the nervous step aside and the calm stare', () => {
  const nervous = createPerson(T({ nerves: 0.8, boldness: 0.3 }));
  assert.equal(witnessReaction(nervous, { kind: 'gunshot', threat: 1, strength: 0.8 }, {}, 0, () => 0.9).bark, 'gunfire_panic');
  const calm = createPerson(T({ nerves: 0.2, boldness: 0.7, chattiness: 0.1 }));
  const r = witnessReaction(calm, { kind: 'weapon', threat: 0.65, strength: 0.3 }, {}, 0, () => 0.9);
  assert.equal(r.action, 'look');
  const timid = createPerson(T({ nerves: 0.75, boldness: 0.3 }));
  assert.ok(['step_aside', 'flee'].includes(witnessReaction(timid, { kind: 'weapon', threat: 0.65, strength: 0.4 }, {}, 0, () => 0.9).action));
  const bystander = createPerson(T({ warmth: 0.9, chattiness: 0.9 }));
  assert.equal(witnessReaction(bystander, { kind: 'presence', threat: 0, strength: 0.2 }, { sourceIsPlayer: true }, 0, () => 0.1).bark, 'greeting');
});

test('mood relaxes and short memory expires', () => {
  const p = createPerson(T());
  p.mood.fear = 1; p.mood.anger = 1;
  for (let i = 0; i < 600; i++) stepMood(p.mood, p.temperament, 0.1);
  assert.ok(p.mood.fear < 0.1 && p.mood.anger < 0.1);
  const m = createShortMemory({ ttl: 10, limit: 3 });
  m.note('insult', 0, 'player'); m.note('insult', 1, 'player'); m.note('greet', 2); m.note('greet', 3);
  assert.equal(m.count('insult', 3), 1, 'bounded to 3 records');
  assert.equal(m.count('insult', 30), 0, 'expired');
});

test('conversation: turns alternate with pairs; lingering close draws "mind your business", then they leave', () => {
  const c = createConversation('a1', 'b1', { random: () => 0.2 });
  let req = null, t = 0;
  while (!req && t < 5) { req = stepConversation(c, 0.1); t += 0.1; }
  assert.ok(req);
  assert.equal(req.category, 'smalltalk');
  const first = req.speaker;
  spoke(c, 1.2);
  req = null;
  while (!req) req = stepConversation(c, 0.1);
  assert.notEqual(req.speaker, first);
  spoke(c, 1);
  let warn = null, leave = null;
  for (let i = 0; i < 200 && !leave; i++) {
    const e = observeConversation(c, 2.5, 0.2, 0.1, { a: T({ boldness: 0.2 }), b: T({ boldness: 0.9 }) });
    if (e?.type === 'warn') warn = e;
    if (e?.type === 'leave') leave = e;
  }
  assert.equal(warn.by, 'b', 'the bolder one speaks up');
  assert.ok(leave);
  assert.equal(c.ended, true);
  const passer = createConversation('a', 'b');
  for (let i = 0; i < 200; i++) assert.equal(observeConversation(passer, 6, 1.4, 0.1), null, 'overhearing from 6 m is fine');
  assert.equal(passer.overheard, true);
});

test('following: behind and pacing builds glance, uneasy, then a temperament-driven reaction', () => {
  const tracker = createFollowTracker();
  const person = { x: 0, z: 0, yaw: 0, speed: 1.3 };
  const phases = [];
  for (let i = 0; i < 200; i++) {
    person.z += 0.13;
    const e = updateFollow(tracker, person, { x: 0, z: person.z - 5, speed: 1.3 }, 0.1, T({ boldness: 0.2, nerves: 0.9 }), () => 0.3);
    if (e) phases.push(e.phase + (e.action ? ':' + e.action : ''));
  }
  assert.deepEqual(phases, ['glance', 'uneasy', 'react:flee']);
  const side = createFollowTracker();
  for (let i = 0; i < 200; i++) assert.equal(updateFollow(side, { x: 0, z: 0, yaw: 0, speed: 1.3 }, { x: 0, z: 5, speed: 1.3 }, 0.1), null, 'in front is not following');
});

test('following: near someone who has stood still all along only lurking up close counts; a follow carries on through a stop', () => {
  const queue = createFollowTracker();
  for (let i = 0; i < 600; i++) assert.equal(updateFollow(queue, { x: 0, z: 0, yaw: 0, speed: 0 }, { x: 0, z: -9, speed: 0 }, 0.1), null,
    'a still bystander 9 m behind a still person (a bus queue, a bench) is not following');
  const lurker = createFollowTracker();
  const phases = [];
  for (let i = 0; i < 200; i++) {
    const e = updateFollow(lurker, { x: 0, z: 0, yaw: 0, speed: 0 }, { x: 0, z: -3, speed: 0 }, 0.1, T({ boldness: 0.2, nerves: 0.9 }), () => 0.3);
    if (e) phases.push(e.phase);
  }
  assert.deepEqual(phases, ['glance', 'uneasy', 'react'], 'lurking 3 m behind a still person still builds up');
  const trail = createFollowTracker();
  const person = { x: 0, z: 0, yaw: 0, speed: 1.3 }, seen = [];
  for (let i = 0; i < 60; i++) {
    person.z += 0.13;
    const e = updateFollow(trail, person, { x: 0, z: person.z - 8, speed: 1.3 }, 0.1, T({ boldness: 0.2, nerves: 0.9 }), () => 0.3);
    if (e) seen.push(e.phase);
  }
  person.speed = 0;
  for (let i = 0; i < 200; i++) {
    const e = updateFollow(trail, person, { x: 0, z: person.z - 8, speed: 0 }, 0.1, T({ boldness: 0.2, nerves: 0.9 }), () => 0.3);
    if (e) seen.push(e.phase);
  }
  assert.deepEqual(seen, ['glance', 'uneasy', 'react'], 'a follower who stops 8 m behind a walker who stopped (a red light) is still following');
});

test('initiative: rare, temperament-shaped, and silent when afraid', () => {
  const chatty = createPerson(T({ chattiness: 1, warmth: 1 }));
  let hits = 0;
  const random = rng(3);
  for (let i = 0; i < 2000; i++) if (pickInitiative(chatty, { distance: 4, facing: true }, 0.1, random)) hits++;
  assert.ok(hits > 3 && hits < 80, `hits ${hits}`);
  const scared = createPerson(T({ chattiness: 1 }));
  scared.mood.fear = 0.9;
  for (let i = 0; i < 500; i++) assert.equal(pickInitiative(scared, { distance: 3, facing: true }, 0.1, random), null);
  const beggar = createPerson(T());
  let beg = null;
  for (let i = 0; i < 4000 && !beg; i++) beg = pickInitiative(beggar, { distance: 3, beggar: true }, 0.1, random);
  assert.equal(beg?.kind, 'beg');
});

const MANIFEST = {
  voices: [
    { id: 'f_young_1', sex: 'female', age: 'young', lines: { greeting: [{ file: 'g1.opus', text: 'Hi there.', duration: 0.7 }, 'g2.opus', 'g3.opus'],
      smalltalk: ['pair01_a.opus', 'pair01_b.opus'] } },
    { id: 'm_old_heavy', lines: [{ category: 'insult_reply', file: 'm_old_heavy/insult_reply/r1.opus' }] },
  ],
  files: ['m_young_2/greeting/x1.opus'],
};

test('manifest: several shapes normalise to voices, categories, urls, pairs; ids give hints', () => {
  const m = parseVoiceManifest(MANIFEST, { baseURL: '/audio/voices/' });
  assert.equal(m.voices.size, 3);
  assert.equal(m.lines, 7);
  const f = m.voices.get('f_young_1');
  assert.equal(f.sex, 'female');
  assert.equal(f.categories.get('greeting')[0].url, '/audio/voices/f_young_1/greeting/g1.opus');
  assert.equal(f.categories.get('greeting')[0].text, 'Hi there.');
  assert.deepEqual(f.categories.get('smalltalk').map(l => [l.pair, l.role]), [[1, 'a'], [1, 'b']]);
  const old = m.voices.get('m_old_heavy');
  assert.equal(old.sex, 'male'); assert.ok(old.age > 0.7); assert.ok(old.build > 0.5);
  assert.equal(old.categories.get('insult_reply')[0].url, '/audio/voices/m_old_heavy/insult_reply/r1.opus');
  assert.equal(m.voices.get('m_young_2').categories.get('greeting').length, 1);
  assert.deepEqual(categoryChain(BARK_CATEGORIES, 'trouble'), ['trouble', 'threaten', 'insult_reply']);
  assert.equal(voiceLines(m, 'm_old_heavy', categoryChain(BARK_CATEGORIES, 'threaten')).category, 'insult_reply');
});

test('pickVoice: sex, age and build decide; stable per seed; spread over close voices', () => {
  const m = parseVoiceManifest(MANIFEST, { baseURL: '' });
  assert.equal(pickVoice(m, { sex: 'male', age: 0.85, build: 0.6, seed: 1 }), 'm_old_heavy');
  assert.equal(pickVoice(m, { sex: 'female', age: 0.2, seed: 9 }), 'f_young_1');
  assert.equal(pickVoice(m, { sex: 'male', age: 0.25, seed: 4 }), pickVoice(m, { sex: 'male', age: 0.25, seed: 4 }));
  assert.equal(pickVoice(parseVoiceManifest({ voices: [] }), {}), null);
});

test('scheduler: cooldowns, per-speaker cooldown, range, concurrency with priority preemption, falloff', () => {
  const started = [], ended = [];
  const s = createBarkScheduler({ maxConcurrent: 2, random: () => 0, onStart: b => started.push(b), onEnd: b => ended.push(b.ended) });
  s.setListener(0, 0, 0);
  assert.equal(s.request({ speakerId: 'a', category: 'greeting', x: 2, y: 0, z: 0 }).ok, true);
  assert.equal(s.request({ speakerId: 'b', category: 'greeting', x: 2, y: 0, z: 0 }).reason, 'cooldown');
  assert.equal(s.request({ speakerId: 'a', category: 'insult_reply', x: 2, y: 0, z: 0 }).reason, 'speaking');
  assert.equal(s.request({ speakerId: 'c', category: 'insult_reply', x: 200, y: 0, z: 0 }).reason, 'range');
  assert.equal(s.request({ speakerId: 'c', category: 'smalltalk', x: 5, y: 0, z: 0 }).ok, true);
  const panic = s.request({ speakerId: 'd', category: 'gunfire_panic', x: 10, y: 0, z: 0 });
  assert.equal(panic.ok, true, 'a scream preempts small talk');
  assert.deepEqual(ended, ['preempted']);
  assert.equal(s.request({ speakerId: 'e', category: 'greeting', x: 1, y: 0, z: 0, force: true }).reason, 'busy');
  assert.ok(panic.bark.gain < 1 && panic.bark.gain > 0, 'falloff');
  assert.equal(started[0].text, 'Hello.', 'caption-only line uses the category caption');
  for (let i = 0; i < 13; i++) s.step(0.1);
  assert.equal(s.active.length, 0);
  assert.equal(s.request({ speakerId: 'a', category: 'greeting', x: 2, y: 0, z: 0 }).reason, 'speaker-cooldown');
  const q = s.request({ speakerId: 'p', category: 'greeting', self: true, delay: 0.5, force: true });
  assert.equal(q.queued, true);
  s.step(0.6);
  assert.equal(s.speaking('p')?.category, 'greeting');
});

test('scheduler: the player own lines never take a voice slot (a reply follows them on the 1-slot tier)', () => {
  const s = createBarkScheduler({ quality: 'minimal', random: () => 0 });
  s.setListener(0, 0, 0);
  assert.equal(s.request({ speakerId: 'player', category: 'greeting', self: true, force: true }).ok, true);
  assert.equal(s.request({ speakerId: 'npc', category: 'insult_reply', x: 2, y: 0, z: 0, force: true }).ok, true, 'reply while the player speaks');
  assert.equal(s.request({ speakerId: 'npc2', category: 'insult_reply', x: 2, y: 0, z: 0, force: true }).reason, 'busy', 'the one voice slot is used');
  assert.equal(s.request({ speakerId: 'player', category: 'insult', self: true, force: true, interrupt: true }).ok, true, 'the player can always speak');
});

test('scheduler: no repeats from the same voice and category until the pool is used up; fallbacks resolve', () => {
  const m = parseVoiceManifest({ voices: [{ id: 'v', lines: { greeting: ['1.opus', '2.opus', '3.opus', '4.opus'] } }] });
  const s = createBarkScheduler({ random: rng(7), noRepeat: 3, resolve: (voice, chain) => voiceLines(m, voice, chain) });
  const picks = [];
  for (let i = 0; i < 12; i++) {
    const r = s.request({ speakerId: `s${i}`, voice: 'v', category: 'greeting', force: true, self: true });
    picks.push(r.bark.line.index);
    s.stopAll();
  }
  for (let i = 3; i < picks.length; i++) assert.ok(!picks.slice(i - 3, i).includes(picks[i]), picks.join());
  const t = s.request({ speakerId: 'x', voice: 'v', category: 'comment_player', force: true, self: true });
  assert.equal(t.bark.category, 'greeting', 'comment_player falls back to greeting');
});

function fakeContext() {
  const nodes = [];
  const node = () => { const n = { connect() {}, disconnect() {}, gain: { value: 1, setTargetAtTime() {} }, pan: { value: 0, setTargetAtTime() {} } }; nodes.push(n); return n; };
  const ctx = {
    state: 'running', currentTime: 0, nodes,
    createGain: node, createStereoPanner: node,
    createBufferSource() { const n = node(); n.playbackRate = { value: 1 }; n.start = () => { ctx.started = (ctx.started ?? 0) + 1; }; n.stop = () => {}; n.context = ctx; return n; },
    decodeAudioData(bytes) {
      const length = bytes.byteLength * 100, data = new Float32Array(length);
      for (let i = 0; i < length; i++) data[i] = Math.sin(i / 20) * (i < length / 2 ? 1 : 0.1);
      return Promise.resolve({ length, numberOfChannels: 1, sampleRate: 24000, duration: length / 24000, getChannelData: () => data });
    },
  };
  return ctx;
}

test('bark player: lazy decode, de-duplicated loads, byte-bounded LRU, envelope level, late lines skipped', async () => {
  const ctx = fakeContext();
  let fetches = 0;
  const player = createBarkPlayer({ context: () => ctx, output: () => ({}), maxBytes: 4 * 24000 * 3,
    fetchBytes: async () => { fetches++; return new ArrayBuffer(240); } });
  await Promise.all([player.load('a'), player.load('a')]);
  assert.equal(fetches, 1);
  await player.load('b'); await player.load('c'); await player.load('d');
  assert.ok(player.stats().bytes <= 4 * 24000 * 3);
  assert.ok(player.stats().evicted >= 1);
  const h = player.play({ url: 'b', gain: 0.8 });
  await new Promise(r => setTimeout(r, 5));
  assert.equal(h.started, true);
  ctx.currentTime = 0.05;
  assert.ok(h.level() > 0.5, 'loud first half');
  ctx.currentTime = h.duration * 0.8;
  assert.ok(h.level() < 0.3, 'quiet second half');
  h.stop();
  const late = createBarkPlayer({ context: () => ctx, output: () => ({}), lateness: 0.1,
    fetchBytes: async () => { ctx.currentTime += 1; return new ArrayBuffer(10); } });
  const lh = late.play({ url: 'slow' });
  await new Promise(r => setTimeout(r, 5));
  assert.equal(lh.started, false);
  assert.equal(late.stats().late, 1);
});
