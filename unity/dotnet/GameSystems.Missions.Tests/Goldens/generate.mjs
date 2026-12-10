// Goldens for com.gamesystems.missions, generated from the JS source of truth in this repository:
//   extensions/missions/index.js    createMissionSystem: the single timed objective (clear hold, time limit, condition and
//                                   timeout failures, events, checkpoint capture and validated restore)
//   extensions/missions/runner.js   createMissionRunner + evaluateObjective (lifted from OpenCity's src/game/missions/runner.js),
//                                   missionPayout and missionFailure (lifted from OpenCity's src/game/missions/index.js)
// over the missions OpenCity exports (`node tools/mission-export.mjs` in OpenCity), committed next to this file as
// missions.export.json with its lock.
//
//   node generate.mjs [--export <dir with missions.json and missions.lock.json>]
//
// Rewrites engine.golden.json, evaluate.golden.json and runner.golden.json (and, with --export, refreshes the committed export
// first). Every input is recorded in the golden (frame times, the world the host reports each frame, failure reasons, retries),
// so the C# tests replay exactly what the JS saw; every number must match exactly (the runner only adds, compares and takes
// V8's Math.hypot, which the port reproduces).
import { copyFileSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { createMissionSystem } from '../../../../extensions/missions/index.js';
import { createMissionRunner, evaluateObjective, missionFailure, missionPayout } from '../../../../extensions/missions/runner.js';

const here = dirname(fileURLToPath(import.meta.url));
const { values } = parseArgs({ options: { export: { type: 'string' } } });
if (values.export) {
  copyFileSync(join(resolve(values.export), 'missions.json'), join(here, 'missions.export.json'));
  copyFileSync(join(resolve(values.export), 'missions.lock.json'), join(here, 'missions.export.lock.json'));
}
const exported = JSON.parse(readFileSync(join(here, 'missions.export.json'), 'utf8'));
if (exported.schema !== 'opencity.missions-export.v1') throw new Error(`unexpected export schema ${exported.schema}`);
const anchors = new Map(exported.anchors.map(a => [a.name, a]));
// Records one per line below the top level (each run's frames, each scenario's ops, each case): compact, and a
// regeneration still diffs record by record.
const LISTS = new Set(['runs', 'frames', 'scenarios', 'ops', 'cases', 'failures', 'payouts']);
const lines = (value, depth = 0) => {
  const pad = ' '.repeat(depth + 1), close = ' '.repeat(depth);
  const expandable = v => v && typeof v === 'object' && !Array.isArray(v) && Object.keys(v).some(k => LISTS.has(k));
  if (Array.isArray(value)) {
    return value.length ? `[\n${value.map(v => pad + (expandable(v) ? lines(v, depth + 1) : JSON.stringify(v))).join(',\n')}\n${close}]` : '[]';
  }
  return `{\n${Object.entries(value).map(([k, v]) => `${pad}${JSON.stringify(k)}: ${LISTS.has(k) && Array.isArray(v) ? lines(v, depth + 1) : JSON.stringify(v)}`).join(',\n')}\n${close}}`;
};
const write = (file, value) => writeFileSync(join(here, file), `${lines(value)}\n`);
const clean = value => JSON.parse(JSON.stringify(value === undefined ? null : value));

// mulberry32, for the deterministic vector sweeps (the C# side reads the vectors, it never regenerates them)
function rng(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// ---- engine ------------------------------------------------------------------------------------------------------------
/** Runs an op list against one engine and records, per op, what it returned (or that it threw), the state and the events. */
function engineScenario(name, { clearSeconds = 3, quality = 'high' }, ops) {
  const events = [];
  let step = 0, current = null;
  const evaluate = state => {
    const op = current;
    if (op.evaluateThrows) throw new Error('evaluator failed');
    return op.result;
  };
  const m = createMissionSystem({ evaluate, clearSeconds, quality, emit: (event, state) => events.push([event, state]) });
  const out = [];
  for (const op of ops) {
    current = op;
    events.length = 0;
    let value = null, threw = false;
    try {
      switch (op.op) {
        case 'start': value = m.start(op.args); break;
        case 'step': m.step(op.dt); break;
        case 'reset': m.reset(); break;
        case 'capture': value = m.capture(); break;
        case 'restore': m.restore(op.snapshot); break;
        case 'quality': m.setQuality(op.tier); value = m.quality; break;
        case 'dispose': m.dispose(); break;
        default: throw new Error(op.op);
      }
    } catch { threw = true; }
    let state = null;
    try { state = m.state(); } catch { state = 'disposed'; }
    out.push({ ...op, threw, value: clean(value), state, events: clean(events) });
    step++;
  }
  return { name, clearSeconds, quality, ops: out };
}

function engineGoldens() {
  const scenarios = [];
  const r = rng(20261210);
  // 1. Hold, interrupt, hold again; success at the exact boundary; steps after success are ignored.
  scenarios.push(engineScenario('hold-interrupt', {}, [
    { op: 'start', args: { timeLimit: 10 } },
    { op: 'step', dt: 2, result: { clear: true } },
    { op: 'step', dt: 1, result: { clear: false } },
    { op: 'step', dt: 5, result: { clear: true } },
    { op: 'step', dt: 5, result: { clear: true } },
  ]));
  // 2. Timeout, condition failure with a reason, a success/timeout tie, the default reason.
  scenarios.push(engineScenario('timeout', {}, [
    { op: 'start', args: { timeLimit: 1 } },
    { op: 'step', dt: 0.4, result: { clear: false } },
    { op: 'step', dt: 10, result: { clear: false } },
    { op: 'step', dt: 1, result: { clear: true } },
  ]));
  scenarios.push(engineScenario('condition', { clearSeconds: 0.1 }, [
    { op: 'start', args: {} },
    { op: 'step', dt: 0.05, result: { clear: true } },
    { op: 'step', dt: 0.3, result: { clear: false, failed: true, reason: 'east fire' } },
    { op: 'start', args: { timeLimit: 0 } },
    { op: 'step', dt: 0.2, result: { clear: false, failed: true } },
  ]));
  scenarios.push(engineScenario('tie', {}, [
    { op: 'start', args: { timeLimit: 3 } },
    { op: 'step', dt: 10, result: { clear: true } },
  ]));
  // Float sums that miss the hold or the limit by an ulp: the 1e-9 tolerances decide them.
  scenarios.push(engineScenario('epsilon', { clearSeconds: 0.1 }, [
    { op: 'start', args: { timeLimit: 0.3 } },
    ...[1, 2, 3].map(() => ({ op: 'step', dt: 1 / 30, result: { clear: true } })),
    { op: 'start', args: { timeLimit: 0.3 } },
    ...Array.from({ length: 7 }, () => ({ op: 'step', dt: 0.1 / 3, result: { clear: false } })),
    ...Array.from({ length: 3 }, () => ({ op: 'step', dt: 0.1 / 3, result: { clear: true } })),
    { op: 'start', args: { timeLimit: 0.7 } },
    ...Array.from({ length: 6 }, () => ({ op: 'step', dt: 0.1, result: { clear: false } })),
    ...Array.from({ length: 2 }, () => ({ op: 'step', dt: 0.05, result: { clear: true } })),
  ]));
  // 3. Invalid input is rejected atomically: negative, too-large and non-finite steps, a bad reason, bad limits, bad tiers.
  scenarios.push(engineScenario('validation', {}, [
    { op: 'start', args: { timeLimit: -1 } },
    { op: 'start', args: { timeLimit: 86401 } },
    { op: 'start', args: { timeLimit: 30, data: { route: 'north', legs: [1, 2.5], ok: true, none: null } } },
    { op: 'step', dt: -0.1, result: { clear: false } },
    { op: 'step', dt: 10.5, result: { clear: false } },
    { op: 'step', dt: 1, result: { clear: false, failed: true, reason: '   ' } },
    { op: 'step', dt: 1, result: { clear: false, failed: true, reason: 'x'.repeat(257) } },
    { op: 'step', dt: 1, evaluateThrows: true },
    { op: 'step', dt: 0, result: { clear: true } },
    { op: 'quality', tier: 'ultra' },
    { op: 'quality', tier: 'minimal' },
    { op: 'step', dt: 2.5, result: { clear: true } },
    { op: 'capture' },
  ]));
  // 4. Capture, restore and continue; restore of a corrupt or foreign snapshot is refused and leaves the run alone.
  {
    const probe = createMissionSystem({ evaluate: () => ({ clear: true }), clearSeconds: 3 });
    probe.start({ timeLimit: 20, data: { scenario: 'fire' } });
    probe.step(1);
    const saved = probe.capture();
    const variants = {
      good: saved,
      otherSchema: { ...saved, schema: 'gamesystems.missions.v0' },
      otherHold: { ...saved, config: { clearSeconds: 2 } },
      badStatus: { ...saved, run: { ...saved.run, status: 'paused' } },
      holdAhead: { ...saved, run: { ...saved.run, clearElapsed: 2 } },
      overLimit: { ...saved, run: { ...saved.run, elapsed: 25 } },
      succeededShort: { ...saved, run: { ...saved.run, status: 'succeeded' } },
      failedNoKind: { ...saved, run: { ...saved.run, status: 'failed', reason: 'x', failureKind: null } },
      timeoutEarly: { ...saved, run: { ...saved.run, status: 'failed', reason: 'timeout', failureKind: 'timeout' } },
      reasonActive: { ...saved, run: { ...saved.run, reason: 'x' } },
      idleTimers: { ...saved, run: { ...saved.run, status: 'idle' } },
      idle: { ...saved, run: { status: 'idle', elapsed: 0, clearElapsed: 0, timeLimit: 0, data: null, reason: null, failureKind: null } },
      timedOut: { ...saved, run: { ...saved.run, status: 'failed', elapsed: 20, clearElapsed: 0, reason: 'timeout', failureKind: 'timeout' } },
    };
    const ops = [{ op: 'start', args: { timeLimit: 20, data: { scenario: 'fire' } } }, { op: 'step', dt: 0.75, result: { clear: false } }];
    for (const [label, snapshot] of Object.entries(variants)) ops.push({ op: 'restore', label, snapshot: clean(snapshot) });
    ops.push({ op: 'restore', label: 'good-again', snapshot: clean(saved) }, { op: 'step', dt: 3, result: { clear: true } }, { op: 'capture' });
    scenarios.push(engineScenario('checkpoint', {}, ops));
  }
  // 5. A seeded sweep: ragged frames, the clear flag flickering, occasional failures and restarts, many hold lengths.
  for (const clearSeconds of [0.1, 0.5, 3]) {
    const ops = [];
    for (let run = 0; run < 12; run++) {
      ops.push({ op: 'start', args: { timeLimit: [0, 2, 5.5, 17][Math.floor(r() * 4)] } });
      for (let i = 0; i < 40; i++) {
        const dt = [0.016, 1 / 60, 0.033, 0.1, 0.25, 0.7, 1.5][Math.floor(r() * 7)];
        const roll = r();
        ops.push({ op: 'step', dt, result: roll < 0.02 ? { clear: false, failed: true, reason: `seeded ${run}/${i}` } : { clear: roll < 0.6 } });
      }
      if (r() < 0.3) ops.push({ op: 'reset' });
    }
    scenarios.push(engineScenario(`sweep-${clearSeconds}`, { clearSeconds }, ops));
  }
  scenarios.push(engineScenario('dispose', { quality: 'low' }, [
    { op: 'start', args: { timeLimit: 4 } },
    { op: 'dispose' },
    { op: 'step', dt: 1, result: { clear: true } },
    { op: 'capture' },
  ]));
  return { source: 'extensions/missions/index.js createMissionSystem', scenarios };
}

// ---- evaluate ----------------------------------------------------------------------------------------------------------
function evaluateGoldens() {
  const r = rng(1704);
  const types = ['go', 'enter', 'deliver', 'follow', 'chase', 'escape', 'loseWanted', 'eliminate', 'survive'];
  const cases = [];
  const around = (c, spread) => ({ x: c.x + (r() * 2 - 1) * spread, y: 0, z: c.z + (r() * 2 - 1) * spread });
  for (let n = 0; n < 1500; n++) {
    const type = types[n % types.length];
    const point = { x: Math.round((r() * 800 - 400) * 1000) / 1000, y: 0.16, z: Math.round((r() * 800 - 400) * 1000) / 1000 };
    const objective = { type };
    if (r() < 0.5) objective.radius = [2, 5, 11, 18, 52][Math.floor(r() * 5)];
    if (r() < 0.4) objective.target = ['vehicle', 'actor', 'rival'][Math.floor(r() * 3)];
    if (r() < 0.3) objective.inVehicle = true;
    if (type === 'survive' || r() < 0.1) objective.seconds = [5, 25, 30][Math.floor(r() * 3)];
    const spread = [1, 5, 9, 12, 25, 60][Math.floor(r() * 6)];
    const ids = ['car-1', 'car-2', null];
    const id = () => ids[Math.floor(r() * 3)];
    const driving = r() < 0.6 ? { ...(r() < 0.9 ? { id: id() ?? undefined } : {}), speed: [0, 0.5, -1.9, 1.999, 2, -2.5, 12][Math.floor(r() * 7)] } : null;
    const target = r() < 0.75 ? { ...(r() < 0.9 ? { id: id() ?? undefined } : {}), ...(r() < 0.85 ? { position: around(point, spread) } : {}) } : null;
    const world = {
      position: r() < 0.95 ? around(point, spread) : null,
      point: r() < 0.9 ? point : null,
      target, driving,
      stars: [0, 0, 1, 3][Math.floor(r() * 4)],
      wantedSeen: r() < 0.6,
      enemies: r() < 0.15 ? [] : Array.from({ length: 1 + Math.floor(r() * 3) }, () => (r() < 0.1 ? null : { alive: r() < 0.5 })),
    };
    const elapsed = Math.round(r() * 40 * 1000) / 1000;
    cases.push({ objective: clean(objective), world: clean(world), elapsed, result: evaluateObjective(objective, world, elapsed) });
  }
  // exact-boundary distances: (3, 4) is exactly 5 m away; V8's hypot must agree bit for bit
  for (const [dx, dz, radius] of [[3, 4, 5], [6, 8, 10], [5, 12, 13], [0.3, 0.4, 0.5], [8.1, 1.2, 8.188406], [1e-9, 0, 1e-9]]) {
    const world = { position: { x: 100 + dx, y: 0, z: -50 + dz }, point: { x: 100, y: 0, z: -50 }, target: null, driving: null, stars: 0, wantedSeen: false, enemies: [] };
    cases.push({ objective: { type: 'go', radius }, world, elapsed: 0, result: evaluateObjective({ type: 'go', radius }, world, 0) });
  }
  const failures = [];
  const objectives = [{ type: 'go' }, { type: 'go', minHealth: 0.65 }, { type: 'follow', actor: 'contact' }, { type: 'eliminate', actor: 'guard' }, { type: 'deliver', minHealth: 0.65 }];
  for (const objective of objectives) {
    for (const dead of [false, true]) for (const arrested of [false, true]) for (const vehicle of [false, true]) {
      for (const target of [null, { destroyed: false, health: 1 }, { destroyed: false, health: 0.5 }, { destroyed: true, health: 0.9 }]) {
        for (const person of [null, { alive: true }, { alive: false }]) {
          const facts = { dead, arrested, vehicle, target, person };
          let reason, threw = false;
          try { reason = missionFailure(objective, facts); } catch { threw = true; reason = null; }
          failures.push({ objective, facts, reason, threw });
        }
      }
    }
  }
  const payouts = exported.missions.flatMap(mission => [0, 1, 2, 5, 19, 20, 21, 40].map(count => ({ mission: mission.id, count, payout: missionPayout(mission, count) })));
  return { source: 'extensions/missions/runner.js evaluateObjective, missionFailure, missionPayout', cases, failures, payouts };
}

// ---- runner ------------------------------------------------------------------------------------------------------------
const FRAMES = [0.016, 1 / 60, 0.033, 0.1, 0.25, 0.0167, 0.5, 0.05];
const WAIT = [1.5, 2.25, 0.75, 3.1];   // long frames while a script waits out a time limit (keeps the golden small)
const CAR = 'mission-car';
const pointOf = objective => {
  const a = objective.anchor && anchors.get(objective.anchor);
  return a ? { x: a.legacy[0], y: a.legacy[1], z: a.legacy[2] } : null;
};
const lerp = (a, b, t) => ({ x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t, z: a.z + (b.z - a.z) * t });

/**
 * A scripted player: for objective `objective` at frame `k` since it began, the world the host would report. `progress` in
 * [0, 1] walks the facts from "not done" to "done"; `hold` keeps them short of done (a timeout or a stall).
 */
function worldFor(mission, objective, k, { hold = false, base }) {
  const point = pointOf(objective);
  const t = hold ? 0 : Math.min(1, k / 12);
  const origin = base ?? { x: 0, y: 0.16, z: 0 };
  const away = point ? { x: point.x + 45, y: point.y, z: point.z - 30 } : { x: origin.x + 45, y: 0, z: origin.z };
  const carOwned = mission.vehicle !== undefined;
  const world = {
    position: point ? lerp(away, point, t) : away,
    point,
    target: null,
    driving: null,
    stars: 0,
    wantedSeen: false,
    enemies: [null],
  };
  const inCar = objective.inVehicle || ['deliver', 'escape', 'loseWanted', 'survive'].includes(objective.type) || (objective.index > 0 &&
    mission.objectives.slice(0, objective.index).some(o => o.type === 'enter'));
  if (carOwned) world.target = { id: CAR, position: world.position };
  if (inCar) world.driving = { id: CAR, speed: t < 1 ? 9 : 0.5 };
  switch (objective.type) {
    case 'enter':
      world.driving = t < 0.5 ? null : t < 1 ? { id: 'other-car', speed: 0 } : { id: CAR, speed: 0 };
      break;
    case 'follow': {
      const actor = lerp({ x: point.x + 20, y: point.y, z: point.z + 20 }, point, t);
      world.target = { position: actor };
      world.position = { x: actor.x + 3, y: actor.y, z: actor.z - 2 };
      break;
    }
    case 'escape': {
      const rival = hold ? world.position : { x: world.position.x + 80 * t + 2, y: 0, z: world.position.z };
      world.target = { position: rival };
      break;
    }
    case 'loseWanted':
      world.wantedSeen = true;
      world.stars = hold ? 2 : t < 1 ? 1 : 0;
      break;
    case 'eliminate':
      world.enemies = [{ alive: hold || t < 1 }];
      break;
    case 'chase':
      world.target = { position: lerp({ x: world.position.x + 30, y: 0, z: world.position.z }, world.position, t) };
      break;
    default: break;
  }
  return world;
}

/**
 * Plays one mission through a JS runner with a script and records every frame: the op, its inputs (dt, failure reason, the
 * world the host reports), what the host saw (enter, finish, restore), the engine events and the runner state after it.
 */
function playMission(mission, plan, { recordEvents = true, createRunner = createMissionRunner } = {}) {
  let world = null, worldCalls = 0, captureCount = 0;
  const calls = [], events = [];
  const runner = createRunner({
    world: () => { worldCalls++; return world; },
    capture: () => ({ capture: ++captureCount }),
    restore: snapshot => calls.push(['restore', snapshot]),
    enter: (objective, index, retry = false) => calls.push(['enter', index, objective.type, retry]),
    finish: completed => calls.push(['finish', completed.id]),
    ...(recordEvents ? { emit: (event, state) => events.push([event, state]) } : {}),
  });
  const frames = [];
  let since = 0, f = 0, guard = 0;
  const record = (op, extra, value) => {
    const state = runner.state();
    frames.push({ op, ...extra, returned: value === undefined ? null : value, worldCalls, calls: clean(calls), events: clean(events),
      mission: runner.mission?.id ?? null, index: runner.objective ? runner.objective.index : null, state });
    calls.length = 0; events.length = 0; worldCalls = 0;
  };
  for (const action of plan) {
    if (action.op === 'start') { record('start', {}, runner.start(mission)); since = 0; continue; }
    if (action.op === 'retry') { record('retry', {}, runner.retry()); since = 0; continue; }
    if (action.op === 'cancel') { runner.cancel(); record('cancel', {}); continue; }
    // 'run': step until the predicate stops it (or `frames` steps), with the script's world
    const { until, frames: count = Infinity, hold = false, reasonAt = -1, reason = null, pattern = FRAMES } = action;
    for (let i = 0; i < count; i++) {
      if (++guard > 5000) throw new Error(`${mission.id}: runaway script`);
      const objective = runner.objective;
      const dt = pattern[f++ % pattern.length];
      world = objective ? worldFor(mission, objective, since, { hold }) : null;
      const failure = i === reasonAt ? reason : undefined;
      const before = runner.objective;
      runner.step(dt, failure);
      record('step', { dt, reason: failure ?? null, world: clean(world) });
      since = runner.objective === before ? since + 1 : 0;
      if (until?.(runner)) break;
    }
  }
  return frames;
}

const done = runner => !runner.mission;
const failed = runner => runner.state().status === 'failed';

function runnerGoldens() {
  const runs = [];
  for (const mission of exported.missions) {
    const n = mission.objectives.length;
    // clean: every objective met in turn
    runs.push({ mission: mission.id, script: 'clean', frames: playMission(mission, [{ op: 'start' }, { op: 'run', until: done, frames: 2000 }]) });
    // condition failure on each objective in turn (a reason from the host), a retry, then the rest
    for (let at = 0; at < n; at++) {
      const plan = [{ op: 'start' }];
      if (at > 0) plan.push({ op: 'run', until: r => r.objective?.index === at, frames: 2000 });
      plan.push({ op: 'run', frames: 4, hold: true, reasonAt: 2, reason: at % 2 ? 'The mission vehicle was lost.' : 'You were hospitalized.' });
      plan.push({ op: 'run', frames: 2, hold: true }, { op: 'retry' }, { op: 'retry' }, { op: 'run', until: done, frames: 2000 });
      runs.push({ mission: mission.id, script: `fail-${at}`, frames: playMission(mission, plan) });
    }
    // timeout on each timed objective, a retry, then the rest
    mission.objectives.forEach((objective, at) => {
      if (!objective.limit) return;
      const plan = [{ op: 'start' }];
      if (at > 0) plan.push({ op: 'run', until: r => r.objective?.index === at, frames: 4000 });
      plan.push({ op: 'run', until: failed, hold: true, frames: 4000, pattern: WAIT }, { op: 'run', frames: 3, hold: true }, { op: 'retry' }, { op: 'run', until: done, frames: 4000 });
      runs.push({ mission: mission.id, script: `timeout-${at}`, frames: playMission(mission, plan) });
    });
    // cancel mid-way, a second start while running is refused, then a full run
    runs.push({ mission: mission.id, script: 'cancel', frames: playMission(mission, [
      { op: 'start' }, { op: 'run', frames: 5 }, { op: 'start' }, { op: 'retry' }, { op: 'cancel' }, { op: 'run', frames: 2 },
      { op: 'start' }, { op: 'run', until: done, frames: 2000 }, { op: 'run', frames: 2 }, { op: 'retry' },
    ]) });
  }
  return { source: 'extensions/missions/runner.js createMissionRunner over missions.export.json', frames: FRAMES, runs };
}

export { playMission, runnerGoldens };

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const lock = JSON.parse(readFileSync(join(here, 'missions.export.lock.json'), 'utf8'));
  const provenance = { export: { schema: exported.schema, exportSha256: lock.exportSha256, commit: lock.generator?.commit ?? null } };
  const engine = engineGoldens(), evaluate = evaluateGoldens(), runner = runnerGoldens();
  write('engine.golden.json', { ...provenance, ...engine });
  write('evaluate.golden.json', { ...provenance, ...evaluate });
  write('runner.golden.json', { ...provenance, ...runner });
  const frames = runner.runs.reduce((s, run) => s + run.frames.length, 0);
  console.log(`missions goldens: ${engine.scenarios.length} engine scenarios, ${evaluate.cases.length} objective cases, ${evaluate.failures.length} failure cases, ${evaluate.payouts.length} payouts, ${runner.runs.length} runner runs / ${frames} frames`);
}
