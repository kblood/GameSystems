// social/dialogue.js: talks the player starts with one person, answered by temperament, mood, memory and situation.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createPerson, rollTemperament, openTalk, talkChoices, answerTalk, stepTalk, closeTalk, stanceOf, TALK_CHOICES, TALK_ROLES,
  witnessReaction } from '../../extensions/social/index.js';
import { BARK_CATEGORIES } from '../../extensions/barks/index.js';
import { createRng } from '../../extensions/ai/math.js';

const rng = seed => createRng(seed).next;
const T = (over = {}) => ({ boldness: 0.5, nerves: 0.5, warmth: 0.5, temper: 0.5, chattiness: 0.5, label: 'reserved', ...over });
const still = () => 0.5;   // noise-free random

test('a warm, chatty person opens warmly, gives directions once, chats, and says goodbye when out of patience', () => {
  const p = createPerson(T({ warmth: 0.85, chattiness: 0.7 }));
  const o = openTalk(p, {}, 0, still);
  assert.equal(o.open, true);
  assert.equal(o.stance, 'warm');
  assert.equal(o.bark, 'talk_open_warm');
  assert.deepEqual(talkChoices(o.session), TALK_CHOICES);
  const d = answerTalk(p, o.session, 'directions', {}, 1, still);
  assert.equal(d.bark, 'talk_directions');
  assert.equal(d.effect.kind, 'directions');
  assert.ok(!talkChoices(o.session).includes('directions'), 'asking the way twice is not offered');
  const before = p.mood.rapport;
  const c = answerTalk(p, o.session, 'chat', {}, 2, still);
  assert.equal(c.bark, 'talk_chat');
  assert.ok(p.mood.rapport > before);
  let last = c;
  for (let i = 0; i < 10 && !last.end; i++) last = answerTalk(p, o.session, 'chat', {}, 3 + i, still);
  assert.equal(last.end, true);
  assert.equal(last.outcome, 'leave');
  assert.equal(last.endBark, 'talk_bye_warm');
  assert.equal(answerTalk(p, o.session, 'chat', {}, 20, still), null, 'an ended talk takes no more choices');
});

test('the situation changes the opening: night, rain chat, armed, wanted, clerk, passenger, police', () => {
  const open = (ctx, t = {}) => openTalk(createPerson(T({ warmth: 0.6, ...t })), ctx, 0, still);
  assert.equal(open({ night: true }).bark, 'talk_open_night');
  assert.equal(open({ armed: true }, { warmth: 0.9, boldness: 0.8, nerves: 0.2 }).bark, 'talk_open_armed');
  assert.equal(open({ wanted: 2 }, { warmth: 0.9 }).bark, 'talk_open_wanted');
  assert.equal(open({ role: 'clerk' }).bark, 'talk_clerk_open');
  assert.equal(open({ role: 'passenger' }).bark, 'talk_passenger_open');
  assert.equal(open({ role: 'police' }).bark, 'talk_police_open');
  assert.equal(open({ role: 'police', armed: true }).bark, 'talk_police_armed');
  const p = createPerson(T({ warmth: 0.7, chattiness: 0.8 }));
  const o = openTalk(p, { rain: true }, 0, still);
  assert.equal(answerTalk(p, o.session, 'chat', { rain: true }, 1, still).bark, 'talk_chat_rain');
  const q = createPerson(T({ warmth: 0.7, chattiness: 0.8 }));
  const n = openTalk(q, { night: true }, 0, still);
  assert.equal(answerTalk(q, n.session, 'chat', { night: true }, 1, still).bark, 'talk_chat_night');
});

test('a gun decides first: aimed-at people cower or flee and report menacing; police arrest a wanted player', () => {
  const timid = createPerson(T({ boldness: 0.2, nerves: 0.8 }));
  const a = openTalk(timid, { aiming: true, armed: true }, 0, rng(3));
  assert.equal(a.open, false);
  assert.ok(['cower', 'flee'].includes(a.outcome));
  assert.equal(a.report, 'menacing');
  const officer = createPerson(T());
  const w = openTalk(officer, { role: 'police', wanted: 1 }, 0, still);
  assert.equal(w.open, false);
  assert.equal(w.outcome, 'arrest');
  assert.equal(w.bark, 'talk_police_wanted');
  const threat = openTalk(createPerson(T()), { role: 'police' }, 0, still);
  const r = answerTalk(createPerson(T()), threat.session, 'threaten', { role: 'police' }, 1, still);
  assert.equal(r.outcome, 'arrest');
  assert.equal(r.report, 'menacing');
});

test('what they saw you do: a nervous witness flees, a bold one talks but stays wary', () => {
  const saw = person => witnessReaction(person, { kind: 'gunshot', threat: 0.2, strength: 0.3, sourceId: 'player' }, { sourceIsPlayer: true }, 0, still);
  const nervous = createPerson(T({ nerves: 0.8, boldness: 0.3 }));
  saw(nervous);
  nervous.mood.fear = 0.2;
  const n = openTalk(nervous, {}, 5, still);
  assert.equal(n.open, false);
  assert.equal(n.outcome, 'flee');
  assert.equal(n.bark, 'talk_open_witnessed');
  const bold = createPerson(T({ nerves: 0.2, boldness: 0.8, warmth: 0.7 }));
  saw(bold);
  bold.mood.fear = 0;
  const b = openTalk(bold, {}, 5, still);
  assert.equal(b.open, true);
  assert.equal(b.stance, 'wary');
  assert.equal(b.bark, 'talk_open_witnessed');
  // Memory is session-only: long after, it no longer colours the talk.
  const later = createPerson(T({ nerves: 0.8, boldness: 0.3, warmth: 0.7 }));
  saw(later);
  later.mood.fear = 0; later.mood.suspicion = 0;
  assert.notEqual(openTalk(later, {}, 400, still).bark, 'talk_open_witnessed');
});

test('flirting: a warm clerk gives a discount once; pestering a timid person ends in a harassment call', () => {
  const clerk = createPerson(T({ warmth: 0.9, chattiness: 0.7 }));
  clerk.mood.rapport = 0.4;
  const o = openTalk(clerk, { role: 'clerk' }, 0, still);
  const f = answerTalk(clerk, o.session, 'flirt', { role: 'clerk' }, 1, still);
  assert.equal(f.bark, 'talk_flirt_yes');
  assert.deepEqual(f.effect, { kind: 'discount', factor: 0.9, seconds: 600 });
  const again = answerTalk(clerk, o.session, 'flirt', { role: 'clerk' }, 2, still);
  assert.notEqual(again.effect?.kind, 'discount', 'one discount per talk');

  const timid = createPerson(T({ warmth: 0.45, nerves: 0.8, boldness: 0.3, chattiness: 0.9 }));
  let result = null;
  for (let i = 0; i < 4; i++) {
    const t = openTalk(timid, {}, i * 10, still);
    if (!t.open) break;
    result = answerTalk(timid, t.session, 'flirt', {}, i * 10 + 1, still);
    if (result.outcome === 'call_police') break;
  }
  assert.equal(result.outcome, 'call_police');
  assert.equal(result.report, 'harassment');
});

test('threats: a bold hothead squares up, a clerk complies with a lower price, an armed threat gets money', () => {
  const hot = createPerson(T({ boldness: 0.9, temper: 0.9, warmth: 0.6 }));
  const h = openTalk(hot, {}, 0, still);
  const r = answerTalk(hot, h.session, 'threaten', {}, 1, still);
  assert.equal(r.bark, 'talk_threat_defy');
  assert.equal(r.outcome, 'fight');
  assert.equal(r.end, true);
  assert.equal(hot.state, 'hostile');

  const clerk = createPerson(T({ boldness: 0.3, nerves: 0.2, warmth: 0.6 }));
  const c = openTalk(clerk, { role: 'clerk' }, 0, still);
  const cr = answerTalk(clerk, c.session, 'threaten', { role: 'clerk' }, 1, () => 0.99);
  assert.equal(cr.outcome, 'comply');
  assert.equal(cr.effect.kind, 'discount');
  assert.equal(cr.report, null, 'a calm clerk did not report it this time');

  const meek = createPerson(T({ boldness: 0.2, nerves: 0.9, warmth: 0.9 }));
  meek.mood.rapport = 0.6;
  const m = openTalk(meek, { armed: true }, 0, still);
  assert.equal(m.open, true);
  const mr = answerTalk(meek, m.session, 'threaten', { armed: true }, 1, still);
  assert.equal(mr.effect.kind, 'gift');
  assert.ok(mr.effect.amount >= 10);
  assert.equal(mr.report, 'menacing', 'a nervous person reports an armed threat');
});

test('asking for help: money from the kind, cover when wanted, a clinic when hurt', () => {
  const kind = createPerson(T({ warmth: 0.95 }));
  kind.mood.rapport = 0.3;
  const k = openTalk(kind, {}, 0, still);
  const g = answerTalk(kind, k.session, 'help', {}, 1, still);
  assert.equal(g.bark, 'talk_help_yes');
  assert.equal(g.effect.kind, 'gift');
  assert.equal(answerTalk(kind, k.session, 'help', {}, 2, still).bark, 'talk_help_no', 'money once per talk');

  const friend = createPerson(T({ warmth: 0.95, nerves: 0.1 }));
  friend.mood.rapport = 0.5;
  const f = openTalk(friend, { wanted: 1 }, 0, still);
  const fr = answerTalk(friend, f.session, 'help', { wanted: 1 }, 1, still);
  assert.equal(fr.bark, 'talk_help_hide');
  assert.equal(fr.effect.kind, 'cover');

  const p = createPerson(T({ warmth: 0.7 }));
  const o = openTalk(p, { injured: true }, 0, still);
  const hr = answerTalk(p, o.session, 'help', { injured: true }, 1, still);
  assert.equal(hr.bark, 'talk_help_hurt');
  assert.deepEqual(hr.effect, { kind: 'directions', to: 'medical' });
});

test('grudges and pestering: insulted people refuse, a hothead threatens, a fourth talk in 30 s is brushed off', () => {
  const p = createPerson(T({ temper: 0.3 }));
  p.memory.note('insult', 0, 'player');
  assert.equal(openTalk(p, {}, 5, still).outcome, 'refuse');
  const hot = createPerson(T({ temper: 0.8, boldness: 0.7 }));
  hot.memory.note('insult', 0, 'player');
  assert.equal(openTalk(hot, {}, 5, still).bark, 'threaten');
  const q = createPerson(T({ warmth: 0.9 }));
  for (let i = 0; i < 3; i++) assert.equal(openTalk(q, {}, i, still).open, true);
  assert.equal(openTalk(q, {}, 4, still).outcome, 'brush_off');
});

test('stepTalk ends a talk when the player walks off or keeps them waiting; closeTalk says goodbye', () => {
  const p = createPerson(T({ warmth: 0.8 }));
  const a = openTalk(p, {}, 0, still).session;
  assert.equal(stepTalk(a, 1, { distance: 2 }), null);
  assert.deepEqual(stepTalk(a, 0.1, { distance: 9 }), { end: true, reason: 'walked_off', bark: null });
  const b = openTalk(createPerson(T({ warmth: 0.8 })), {}, 0, still).session;
  let r = null;
  for (let i = 0; i < 20 && !r; i++) r = stepTalk(b, 1, { distance: 1 });
  assert.equal(r.reason, 'idle');
  assert.equal(r.bark, 'talk_bye_curt');
  const c = openTalk(createPerson(T({ warmth: 0.9 })), {}, 0, still).session;
  assert.equal(closeTalk(null, c).bark, 'talk_bye_warm');
  assert.equal(closeTalk(null, c).bark, null, 'closing twice says nothing');
  assert.equal(stanceOf(createPerson(T())), 'neutral');
});

test('deterministic, and every bark it names is a known category (fuzz over people, roles and situations)', () => {
  const run = seed => {
    const random = rng(seed);
    const out = [];
    for (let i = 0; i < 300; i++) {
      const person = createPerson(rollTemperament(random, { age: random(), build: random() * 2 - 1 }));
      if (random() < 0.2) person.mood.fear = random();
      if (random() < 0.2) person.memory.note('saw:assault', 0, 'player');
      const ctx = { role: TALK_ROLES[i % 4], armed: random() < 0.2, aiming: random() < 0.05, wanted: random() < 0.2 ? 1 + (random() * 4 | 0) : 0,
        night: random() < 0.4, rain: random() < 0.3, injured: random() < 0.1 };
      const o = openTalk(person, ctx, 10, random);
      out.push(o.bark);
      assert.ok(BARK_CATEGORIES[o.bark], `open: ${o.bark}`);
      if (!o.open) continue;
      for (let turn = 0; turn < 6 && !o.session.ended; turn++) {
        const choices = talkChoices(o.session);
        const r = answerTalk(person, o.session, choices[(random() * choices.length) | 0], ctx, 11 + turn, random);
        out.push(r.bark, r.effect?.kind ?? '-', r.report ?? '-');
        assert.ok(BARK_CATEGORIES[r.bark], `answer: ${r.bark}`);
        if (r.endBark) assert.ok(BARK_CATEGORIES[r.endBark], `end: ${r.endBark}`);
      }
    }
    return out.join();
  };
  assert.equal(run(11), run(11));
  assert.notEqual(run(11), run(12));
});
