import test from 'node:test';
import assert from 'node:assert/strict';
import { createMissionRunner, evaluateObjective, missionFailure, missionPayout } from '../../extensions/missions/runner.js';

test('missions runner: objectives enforce target, stopped delivery, distance, timer and wanted state', () => {
  const position = { x: 4, z: 5 };
  const driving = { id: 'target', speed: 0 };
  const target = { id: 'target', position };
  const world = { position, point: position, target, driving, stars: 0, wantedSeen: true, enemies: [{ alive: false }] };
  for (const type of ['go', 'enter', 'deliver', 'follow', 'chase', 'loseWanted', 'eliminate', 'survive']) {
    assert.equal(evaluateObjective({ type, target: 'vehicle', seconds: 5 }, world, 5), true, type);
  }
  assert.equal(evaluateObjective({ type: 'escape', radius: 5 }, { ...world, target: { position: { x: 20, z: 5 } } }), true);
  assert.equal(evaluateObjective({ type: 'deliver', target: 'vehicle' }, { ...world, driving: { ...driving, speed: 3 } }), false);
  assert.equal(evaluateObjective({ type: 'enter', target: 'vehicle' }, { ...world, driving: { id: 'wrong' } }), false);
  assert.equal(evaluateObjective({ type: 'go', inVehicle: true }, { ...world, driving: null }), false);
  assert.equal(evaluateObjective({ type: 'survive', seconds: 5 }, world, 4), false);
  assert.equal(evaluateObjective({ type: 'loseWanted' }, { ...world, wantedSeen: false }), false);
  assert.throws(() => evaluateObjective({ type: 'dance' }, world, 0), /Unknown objective/);
});

test('missions runner: retry restores the current objective and the world, then finishes once; events reach emit', () => {
  let world = { position: { x: 0, z: 0 }, point: { x: 0, z: 0 }, stars: 1, wantedSeen: true };
  let passed = 0;
  const events = [], entered = [];
  const runner = createMissionRunner({
    world: () => world, capture: () => world, restore: snapshot => { world = snapshot; },
    enter: (objective, index, retry = false) => entered.push([index, retry]), finish: () => passed++,
    emit: name => events.push(name),
  });
  runner.start({ objectives: [{ type: 'go' }, { type: 'loseWanted', limit: 1 }] });
  runner.step(.1);
  world.position.x = 100;
  runner.step(1);
  assert.equal(runner.state().reason, 'timeout');
  assert.equal(runner.retry(), true);
  assert.equal(world.position.x, 0);
  assert.equal(runner.objective.type, 'loseWanted');
  world.stars = 0;
  runner.step(.1);
  runner.step(.1);
  assert.equal(passed, 1);
  assert.equal(runner.mission, undefined);
  assert.deepEqual(entered, [[0, false], [1, false], [1, true]]);
  assert.deepEqual(events.filter(e => e !== 'missions:changed'),
    ['missions:started', 'missions:completed', 'missions:started', 'missions:failed', 'missions:completed']);
});

test('missions runner: payout grows by 35 per earlier run of a repeatable mission, capped at 20 runs', () => {
  const courier = { payout: 115, repeat: true };
  assert.deepEqual([0, 1, 2, 20, 21].map(n => missionPayout(courier, n)), [115, 150, 185, 815, 815]);
  assert.equal(missionPayout({ payout: 680 }, 3), 680);
});

test('missions runner: condition failures in the host order', () => {
  const car = { destroyed: false, health: 1 };
  assert.equal(missionFailure({ type: 'go' }, {}), null);
  assert.equal(missionFailure({ type: 'go' }, { dead: true, arrested: true }), 'You were hospitalized.');
  assert.equal(missionFailure({ type: 'go' }, { arrested: true }), 'You were arrested.');
  assert.equal(missionFailure({ type: 'go' }, { vehicle: true, target: null }), 'The mission vehicle was lost.');
  assert.equal(missionFailure({ type: 'go' }, { vehicle: true, target: { ...car, destroyed: true } }), 'The mission vehicle was lost.');
  assert.equal(missionFailure({ type: 'go', minHealth: 0.65 }, { vehicle: true, target: { ...car, health: 0.6 } }), 'The coupe took too much damage.');
  assert.equal(missionFailure({ type: 'follow', actor: 'contact' }, { person: { alive: false } }), 'The mission contact is unavailable.');
  assert.equal(missionFailure({ type: 'eliminate', actor: 'guard' }, { person: { alive: false } }), null);
  assert.equal(missionFailure({ type: 'eliminate', actor: 'guard' }, { person: null }), 'The mission contact is unavailable.');
});
