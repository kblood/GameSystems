import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createSignalController, normalizePlan } from '../extensions/traffic-signals/index.js';

const plan = () => ({
  rest: 'x',
  stages: [
    { id: 'x', green: 'x', min: 8, max: 20, gap: 2, clear: 2, recall: true },
    { id: 'x:1', green: 'x:1', min: 3, max: 3, gap: 0, clear: 1 },
    { id: 'z', green: 'z', min: 5, max: 12, gap: 2, clear: 2 },
  ],
  pedestrian: { walk: 5, clear: 1, lockout: 20 },
});

/** Step the controller second by second with readings from `feed(time)`; returns the phase log as [time, green|'-'|'ped']. */
function drive(controller, from, to, feed = () => ({}), pedFeed = () => false) {
  const log = [];
  for (let time = from; time <= to + 1e-9; time += 0.1) {
    controller.advance(time, feed(time), pedFeed(time));
    const { green, pedestrian } = controller.phase();
    const shown = pedestrian ? 'ped' : green ?? '-';
    if (!log.length || log.at(-1)[1] !== shown) log.push([+time.toFixed(1), shown]);
  }
  return log;
}

test('the main street rests green with no demand, indefinitely', () => {
  const controller = createSignalController(plan());
  const log = drive(controller, 0, 300);
  assert.deepEqual(log, [[0, 'x']]);
});

test('a side-street call is served after the main street meets its minimum green and gaps out', () => {
  const controller = createSignalController(plan());
  const log = drive(controller, 0, 40, time => time >= 3 ? { z: { call: true } } : {});
  // x has been green since the start (rest), so its minimum is already served: it ends once no actuation arrived for gap seconds
  const toClear = log.find(([, shown]) => shown === '-');
  const toSide = log.find(([, shown]) => shown === 'z');
  assert.ok(toClear[0] >= 3 && toClear[0] <= 5.5, `main ends ${toClear[0]}`);
  assert.ok(toSide[0] - toClear[0] >= 1.9 && toSide[0] - toClear[0] <= 2.2, 'clearance of 2 s between the stages');
});

test('the main street holds its green while vehicles keep extending it, up to its maximum after a conflicting call', () => {
  const controller = createSignalController(plan());
  const log = drive(controller, 0, 60, time => ({ ...(time >= 10 ? { z: { call: true } } : {}), x: { extend: true } }));
  const end = log.find(([, shown]) => shown === '-')[0];
  assert.ok(Math.abs(end - 30) < 0.25, `forced off 20 s after the call at 10 s, got ${end}`);
});

test('minimum green holds even when nothing extends it, and a side stage gaps out when its vehicles are served', () => {
  const controller = createSignalController(plan());
  const feed = time => ({ ...(time < 12 ? { z: { call: true, extend: true } } : {}), ...(time >= 1 ? { z: { call: time < 12, extend: time < 12 } } : {}) });
  const log = drive(controller, 0, 40, feed);
  const side = log.find(([, shown]) => shown === 'z');
  const after = log.find(([time, shown]) => time > side[0] && shown === '-');
  assert.ok(after[0] - side[0] >= 5, `side green lasted ${after[0] - side[0]} s, minimum 5`);
  assert.ok(after[0] - side[0] <= 12.3, 'and was cut at its maximum or earlier');
  assert.equal(log.at(-1)[1], 'x', 'with nobody left the signal returns to the main street');
});

test('a fixed-time stage (gap 0) ends at its minimum, and protected lefts come before the side street in order', () => {
  const controller = createSignalController(plan());
  const log = drive(controller, 0, 60, time => time >= 2 ? { 'x:1': { call: true }, z: { call: true } } : {});
  const shown = log.map(([, name]) => name).filter(name => name !== '-');
  assert.deepEqual(shown.slice(0, 3), ['x', 'x:1', 'z']);
  const left = log.find(([, name]) => name === 'x:1');
  const next = log.find(([time, name]) => time > left[0] && name === '-');
  assert.ok(Math.abs(next[0] - left[0] - 3) < 0.25);
});

test('a pedestrian call is served as an exclusive interval, no more often than the lockout, and rests back on the main street', () => {
  const controller = createSignalController(plan());
  const log = drive(controller, 0, 80, () => ({}), time => time >= 4);
  const peds = log.filter(([, name]) => name === 'ped');
  assert.ok(peds.length >= 3, `served repeatedly while the call persists (${peds.length})`);
  for (let i = 1; i < peds.length; i++) assert.ok(peds[i][0] - peds[i - 1][0] >= 20, 'lockout between pedestrian intervals');
  const start = peds[0][0];
  const end = log.find(([time, name]) => time > start && name !== 'ped');
  assert.ok(Math.abs(end[0] - start - 5) < 0.25, 'walk interval is 5 s');
  assert.equal(controller.phase().green === 'x' || controller.phase().interval !== 'green', true);
  const quiet = drive(createSignalController(plan()), 0, 80, () => ({}), () => false);
  assert.equal(quiet.some(([, name]) => name === 'ped'), false, 'no call, no pedestrian interval');
});

test('never two groups green at once, and a clearance always separates them', () => {
  const controller = createSignalController(plan());
  let seed = 1;
  const random = () => (seed = Math.imul(seed, 1664525) + 1013904223 >>> 0) / 2 ** 32;
  const log = drive(controller, 0, 600, () => ({ x: { extend: random() < 0.3 }, 'x:1': { call: random() < 0.02 }, z: { call: random() < 0.03, extend: random() < 0.3 } }),
    () => random() < 0.01);
  for (let i = 1; i < log.length; i++) {
    const [, a] = log[i - 1], [, b] = log[i];
    if (a !== '-' && a !== 'ped') assert.equal(b, '-', `${a} is followed by a clearance, not ${b}`);
    if (a === '-' && b === '-') assert.fail('duplicate log row');
  }
  const gaps = log.filter(([, name]) => name !== '-' && name !== 'ped').map(([, name]) => name);
  assert.ok(new Set(gaps).size === 3, 'every stage got served over ten minutes');
});

test('deterministic: the same readings on the same schedule give the same phases, whatever the update rate', () => {
  const feed = time => ({ z: { call: Math.floor(time / 17) % 2 === 1, extend: Math.floor(time / 5) % 3 === 0 }, x: { extend: Math.floor(time / 4) % 2 === 0 } });
  const run = (hz) => {
    const controller = createSignalController(plan());
    const rows = [];
    for (let i = 0; i <= 400 * hz; i++) {
      const time = i / hz;
      controller.advance(time, feed(Math.floor(time * 10) / 10), time > 100);
      if (i % hz === 0) rows.push(JSON.stringify(controller.phase().green) + controller.phase().interval);
    }
    return rows.join('|');
  };
  assert.equal(run(10), run(10));
  const a = run(10), b = run(20);
  assert.equal(a.length > 100, true);
  assert.equal(a, b, 'finer updates with the same readings land on the same ticks');
});

test('save and load: a snapshot restored into a fresh controller continues exactly like the original', () => {
  const feed = time => ({ z: { call: Math.floor(time / 13) % 2 === 1 }, x: { extend: Math.floor(time / 6) % 2 === 0 } });
  const original = createSignalController(plan());
  drive(original, 0, 55.3, feed, time => time > 30);
  const saved = JSON.parse(JSON.stringify(original.snapshot()));
  const copy = createSignalController(plan()).restore(saved);
  assert.deepEqual(copy.snapshot(), original.snapshot());
  const a = drive(original, 55.4, 200, feed, time => time > 30), b = drive(copy, 55.4, 200, feed, time => time > 30);
  assert.deepEqual(a, b);
  assert.deepEqual(copy.snapshot(), original.snapshot());
  assert.throws(() => createSignalController({ stages: [{ id: 'a', green: 'a' }] }).restore(saved), /does not match/);
});

test('history answers what was green, and how long since a group last had it', () => {
  const controller = createSignalController(plan());
  const feed = time => time >= 3 ? { z: { call: time < 20 } } : {};
  drive(controller, 0, 7, feed);
  assert.equal(controller.phase().green, 'z');
  assert.equal(controller.sinceGreen('z'), 0);
  assert.ok(controller.sinceGreen('x') > 1.5 && controller.sinceGreen('x') < 5, `x ended ${controller.sinceGreen('x')} s ago`);
  assert.equal(controller.sinceGreen('x:1'), null, 'a group never green is unknown');
  drive(controller, 7.1, 40, feed);
  assert.equal(controller.stateAt(1).green, 'x');
  assert.equal(controller.stateAt(7).green, 'z');
  assert.equal(controller.stateAt(4).green, null);
});

test('a junction nobody watched for two minutes starts again at rest instead of replaying', () => {
  const controller = createSignalController(plan());
  drive(controller, 0, 5, () => ({ z: { call: true } }));
  controller.advance(1000, {});
  assert.equal(controller.phase().green, 'x');
  assert.equal(controller.tick, 10000);
});

test('time that runs backwards (a load) restarts the junction at rest instead of freezing it', () => {
  const controller = createSignalController(plan());
  drive(controller, 0, 60, time => time >= 3 ? { z: { call: true } } : {});
  controller.advance(10, {});
  assert.equal(controller.phase().green, 'x');
  assert.equal(controller.tick, 100);
  const log = drive(controller, 10.1, 30, time => ({ z: { call: true } }));
  assert.ok(log.some(([, shown]) => shown === 'z'), 'and it runs on from there');
});

test('coordination: side stages start only after the yield point and are forced off at the wrap; the main street rests green', () => {
  const coordinated = { ...plan(), coordination: { cycle: 40, offset: 0, yield: 20, stage: 'x' } };
  const controller = createSignalController(coordinated);
  const log = drive(controller, 0, 120, () => ({ z: { call: true, extend: true } }));
  const sides = log.filter(([, name]) => name === 'z');
  assert.ok(sides.length >= 2);
  for (const [time] of sides) assert.ok(time % 40 >= 20 - 0.01 || time % 40 < 0.5, `side green starts at ${time}, inside the window`);
  const quiet = drive(createSignalController(coordinated), 0, 200, () => ({}));
  assert.deepEqual(quiet, [[0, 'x']]);
});

test('a bad plan is refused', () => {
  assert.throws(() => normalizePlan({ stages: [] }), /needs stages/);
  assert.throws(() => normalizePlan({ stages: [{ id: 'a', green: 'a', min: 9, max: 3 }] }), /bad timing/);
  assert.throws(() => normalizePlan({ stages: [{ id: 'a', green: 'a' }, { id: 'a', green: 'b' }] }), /duplicate/);
  assert.throws(() => normalizePlan({ stages: [{ id: 'a', green: 'a' }], rest: 'q' }), /not a stage/);
});

test('engine-free: the kit imports no renderer', async () => {
  for (const file of ['controller.js', 'index.js']) {
    const source = await readFile(new URL(`../extensions/traffic-signals/${file}`, import.meta.url), 'utf8');
    assert.equal(/from\s+['"](three|cannon|jolt)/.test(source), false);
  }
});
