// An objective-sequence mission runner over the single-objective engine (index.js): a mission is a list of objectives played
// in order, each a timed objective with an optional limit, a host-supplied world view, condition failures and checkpoint
// retry. Lifted from OpenCity's src/game/missions/runner.js (C1), where it was written; only the import paths differ, plus
// an optional `emit` passed through to the engine. OpenCity's payout and failure rules (src/game/missions/index.js) are
// lifted below as missionPayout and missionFailure. The Unity port (unity/Packages/com.gamesystems.missions) takes its
// goldens from this file; unity/dotnet/GameSystems.Missions.Tests/Goldens/check-opencity.mjs compares it with OpenCity's copy.
import { createCheckpointSystem } from '../checkpoint/index.js';
import { createMissionSystem } from './index.js';

const near = (a, b, radius) => Boolean(a && b && Math.hypot(a.x - b.x, a.z - b.z) <= radius);

export function evaluateObjective(objective, world, elapsed) {
  const { position, point, target, driving, stars, enemies } = world;
  const radius = objective.radius ?? 9;
  switch (objective.type) {
    case 'go': return (!objective.inVehicle || driving?.id === target?.id && Boolean(driving)) && near(position, point, radius);
    case 'enter': return Boolean(driving && (!objective.target || driving.id === target?.id));
    case 'deliver': return Boolean(driving && (!objective.target || driving.id === target?.id) &&
      Math.abs(driving.speed) < 2 && near(position, point, radius));
    case 'follow': return near(position, target?.position, radius) && near(target?.position, point, 2);
    case 'chase': return near(position, target?.position, radius);
    case 'escape': return Boolean(point && near(position, point, 18) && !near(position, target?.position, radius));
    case 'loseWanted': return world.wantedSeen && stars === 0;
    case 'eliminate': return enemies.length > 0 && enemies.every(enemy => enemy && !enemy.alive);
    case 'survive': return elapsed >= objective.seconds;
    default: throw new Error(`Unknown objective ${objective.type}`);
  }
}

export function createMissionRunner({ world, capture, restore, enter, finish, evaluate = evaluateObjective, emit }) {
  let mission, index = 0, retryPoint, failure;
  const engine = createMissionSystem({
    clearSeconds: 0.1,
    ...(emit ? { emit } : {}),
    evaluate: state => failure
      ? { clear: false, failed: true, reason: failure }
      : { clear: evaluate(mission.objectives[index], world(), state.elapsed) },
  });
  const checkpoint = capture && createCheckpointSystem({ sceneId: 'opencity-mission' });
  if (checkpoint) {
    checkpoint.register('objective', engine);
    checkpoint.register('world', {
      capture,
      prepareRestore: snapshot => ({ commit: () => restore(snapshot) }),
    });
  }
  function begin() {
    failure = null;
    engine.start({ timeLimit: mission.objectives[index].limit ?? 0 });
    enter(mission.objectives[index], index);
    retryPoint = checkpoint?.capture();
  }
  return {
    get mission() { return mission; },
    get objective() { return mission?.objectives[index]; },
    state: engine.state,
    start(data) {
      if (mission) return false;
      mission = data;
      index = 0;
      try { begin(); }
      catch (error) { mission = undefined; engine.reset(); throw error; }
      return true;
    },
    step(dt, reason) {
      if (!mission || engine.state().status !== 'active') return;
      failure = reason;
      engine.step(dt);
      if (engine.state().status !== 'succeeded') return;
      if (++index < mission.objectives.length) begin();
      else {
        const completed = mission;
        mission = undefined;
        finish(completed);
      }
    },
    retry() {
      if (!retryPoint || engine.state().status !== 'failed') return false;
      checkpoint.restore(retryPoint);
      failure = null;
      enter(mission.objectives[index], index, true);
      return true;
    },
    cancel() { mission = retryPoint = undefined; engine.reset(); },
    dispose() { checkpoint?.dispose(); engine.dispose(); },
  };
}

/** OpenCity index.js finish(): the payout of a mission completed `count` times before (repeatable missions pay 35 more per
 *  earlier run, capped at 20 runs). */
export function missionPayout(mission, count) {
  return mission.payout + (mission.repeat ? Math.min(count, 20) * 35 : 0);
}

/** OpenCity index.js tick(): the condition failure of the current objective, or null. `vehicle` is whether the mission has a
 *  car, `target` that car's state ({ destroyed, health }) or null when it is gone, `person` the scripted actor's state
 *  ({ alive }) or null. */
export function missionFailure(objective, { dead = false, arrested = false, vehicle = false, target = null, person = null } = {}) {
  return dead ? 'You were hospitalized.' : arrested ? 'You were arrested.' :
    vehicle && (!target || target.destroyed) ? 'The mission vehicle was lost.' :
    objective.minHealth && target.health < objective.minHealth ? 'The coupe took too much damage.' :
    objective.actor && (!person || objective.type === 'follow' && !person.alive) ? 'The mission contact is unavailable.' : null;
}
