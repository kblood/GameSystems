import test from 'node:test';
import assert from 'node:assert/strict';
import { createHintSequence, splitPrompt } from '../extensions/onboarding/index.js';

function memory() {
  const data = new Map();
  return { getItem: key => data.get(key) ?? null, setItem: (key, value) => data.set(key, String(value)), data };
}
const steps = () => [
  { id: 'move', text: 'Move', done: ctx => ctx.walked > 4 },
  { id: 'car', text: 'Get in', when: ctx => ctx.nearCar, done: ctx => ctx.inCar },
  { id: 'radio', text: 'Radio', skipIf: ctx => !ctx.hasRadio, done: ctx => ctx.tuned },
  { id: 'info', text: 'F1 shows all controls', maxMs: 5000 },
];

test('tips wait for the player, hold for their minimum time, skip what cannot apply and time out information', () => {
  const storage = memory();
  const tips = createHintSequence({ steps: steps(), storage, key: 't' });
  assert.equal(tips.update({ walked: 0 }, 0).id, 'move');
  assert.equal(tips.update({ walked: 10 }, 1000).id, 'move', 'shown for at least its minimum time');
  assert.equal(tips.update({ walked: 10 }, 3000), null, 'move done; the car tip waits until a car is near');
  assert.equal(tips.update({ nearCar: true }, 4000).id, 'car');
  assert.equal(tips.update({ nearCar: false }, 9000).id, 'car', 'a shown tip stays when its `when` turns false');
  // In the car and no radio in this build: the radio tip is passed over without being shown.
  assert.equal(tips.update({ inCar: true, hasRadio: false }, 9000).id, 'info');
  assert.equal(tips.update({}, 13_000).id, 'info');
  assert.equal(tips.update({}, 14_001), null);
  assert.equal(tips.finished, true);
  assert.deepEqual(JSON.parse(storage.data.get('t')), { finished: true, skipped: false, done: ['move', 'car', 'radio', 'info'] });
  assert.equal(createHintSequence({ steps: steps(), storage, key: 't' }).update({}, 0), null, 'never comes back once done');
});

test('skip ends the sequence for good; a reload resumes at the first unfinished tip; restart begins again', () => {
  const storage = memory();
  let tips = createHintSequence({ steps: steps(), storage, key: 't' });
  tips.update({ walked: 0 }, 0);
  tips.update({ walked: 9 }, 2600);
  tips = createHintSequence({ steps: steps(), storage, key: 't' });
  assert.equal(tips.index, 1, 'resumes after the finished move tip');
  tips.skip();
  assert.equal(tips.update({ nearCar: true }, 0), null);
  assert.equal(createHintSequence({ steps: steps(), storage, key: 't' }).update({ nearCar: true }, 0), null);
  tips.restart();
  assert.equal(tips.update({}, 0).id, 'move');
  tips.suspend();
  assert.equal(tips.update({}, 10), null, 'suspended');
  tips.resume();
  assert.equal(tips.update({}, 20).id, 'move');
});

test('broken storage never breaks the game, and bad steps are refused', () => {
  const broken = { getItem() { throw new Error('denied'); }, setItem() { throw new Error('full'); } };
  const tips = createHintSequence({ steps: steps(), storage: broken });
  assert.equal(tips.update({}, 0).id, 'move');
  tips.skip();
  assert.throws(() => createHintSequence({ steps: [] }), TypeError);
  assert.throws(() => createHintSequence({ steps: [{ id: 'a', text: 'x' }, { id: 'a', text: 'y' }] }), /Duplicate/);
});

test('"KEY · text" prompts split into key caps; plain text stays text', () => {
  assert.deepEqual(splitPrompt('J · Quay Credit ATM'), { keys: ['J'], action: 'Quay Credit ATM' });
  assert.deepEqual(splitPrompt('Shift + F · Passenger seat'), { keys: ['Shift', 'F'], action: 'Passenger seat' });
  assert.deepEqual(splitPrompt('Wren Corner · closed (08:00-22:00)'), { keys: [], action: 'Wren Corner · closed (08:00-22:00)' });
  assert.deepEqual(splitPrompt('Hands up'), { keys: [], action: 'Hands up' });
  assert.deepEqual(splitPrompt(''), { keys: [], action: '' });
});
