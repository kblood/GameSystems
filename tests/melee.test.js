import test from 'node:test';
import assert from 'node:assert/strict';
import { createMelee, createMeleeReaction, MAX_MELEE_FRAME, MOVES, selectMeleeTarget } from '../extensions/melee/index.js';

function simulate(hz) {
  const times = [];
  const fighter = createMelee({ contact: swing => {
    times.push(swing.t);
    return times.length === 4;
  } });
  assert.equal(fighter.start('jab'), true);
  assert.equal(fighter.start('cross'), false);
  for (let frame = 0; frame < hz * 2; frame++) fighter.update(1 / hz);
  return { times, stamina: fighter.stamina, busy: Boolean(fighter.action) };
}

test('timeline gates queries and resolves one contact per swing at 30, 60 and 90 Hz', () => {
  const reference = simulate(60);
  assert.deepEqual(simulate(30), reference);
  assert.deepEqual(simulate(90), reference);
  assert.equal(reference.times.length, 4);
  assert.ok(reference.times.every(t => t >= MOVES.jab.events[0].t && t < MOVES.jab.events[1].t));
  assert.equal(reference.busy, false);
  assert.equal(reference.stamina, 100);
});

test('long frames are clamped, missed swings close their window and interruption clears it', () => {
  let queries = 0;
  const fighter = createMelee({ contact: () => { queries++; return false; } });
  fighter.start('jab');
  fighter.update(100);
  assert.ok(fighter.action.t <= MAX_MELEE_FRAME + 1e-8);
  assert.equal(queries, 0);
  fighter.update(.1);
  assert.ok(queries > 0);
  fighter.interrupt(.3);
  assert.equal(fighter.action, null);
  assert.equal(fighter.start('jab'), false);
});

test('stamina debits on commitment, regens after delay and breaks a depleted forward guard', () => {
  const fighter = createMelee();
  fighter.start('kick');
  assert.equal(fighter.stamina, 72);
  for (let i = 0; i < 10; i++) fighter.update(.1);
  assert.ok(fighter.stamina > 72 && fighter.stamina < 100);
  fighter.guard(true);
  assert.equal(fighter.receive(MOVES.kick, -1).damage, MOVES.kick.damage);
  assert.ok(fighter.receive(MOVES.kick, 1).blocked);
  assert.ok(fighter.receive(MOVES.kick, 1).blocked);
  assert.ok(fighter.receive(MOVES.kick, 1).broken);
  assert.equal(fighter.stamina, 0);
  assert.equal(fighter.staggered, true);
  fighter.rest(10);
  assert.equal(fighter.stamina, 0);
  for (let i = 0; i < 7; i++) fighter.update(.1);
  fighter.rest(10);
  assert.equal(fighter.stamina, 100);
});

test('dodge avoidance is restricted to its timeline and target cycling is stable', () => {
  const fighter = createMelee();
  fighter.start('dodge', -1);
  assert.equal(fighter.receive(MOVES.jab, 1).evaded, undefined);
  fighter.update(.1);
  assert.equal(fighter.receive(MOVES.jab, 1).evaded, true);
  fighter.update(.1);
  fighter.update(.1);
  assert.equal(fighter.receive(MOVES.jab, 1).evaded, undefined);
  const a = { id: 'a', position: { x: .6, z: 1 } }, b = { id: 'b', position: { x: -.6, z: 1 } };
  const origin = { x: 0, z: 0 };
  assert.equal(selectMeleeTarget([a, b], origin, 0, 'a', true), b);
  assert.equal(selectMeleeTarget([a, b], origin, 0, 'b'), b);
});

test('impacts accumulate into hitreact knockdown and recover to standing', () => {
  const reactor = createMeleeReaction();
  assert.equal(reactor.hit(MOVES.jab).state, 'standing');
  for (let i = 0; i < 5; i++) reactor.update(.08);
  assert.equal(reactor.hit(MOVES.cross).state, 'destabilized');
  assert.equal(reactor.hit(MOVES.hook).state, 'downed');
  assert.equal(reactor.update(.1).collapse > 0, true);
  for (let i = 0; i < 25; i++) reactor.update(.1);
  assert.equal(reactor.state, 'recovering');
  for (let i = 0; i < 10; i++) reactor.update(.1);
  assert.equal(reactor.state, 'standing');
});
