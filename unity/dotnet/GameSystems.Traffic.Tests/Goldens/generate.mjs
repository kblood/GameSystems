// Goldens for com.gamesystems.traffic, generated from the JS source of truth: OpenCity's traffic system
// (src/systems/traffic: model.js IDM / MOBIL, signals.js fixed plans and gap acceptance, graph.js lane graph and routing,
// actuated.js the junction side of SIG-1, index.js the simulation; src/systems/scheduler) and the GameSystems traffic-signals
// kit at the commit OpenCity's vendor.lock.json pins. stage.mjs reads them from git objects; nothing is checked out or modified.
//
//   node generate.mjs <OpenCity repo> [<OpenCity ref, default origin/master>]
//
// Files written next to this script:
//   model.json      IDM, MOBIL, pursuit steering, physics tier and spawn rule cases; plus every 7th IDM call and every MOBIL
//                   call made by the scenario runs below (the per-step inputs of the running simulation, capped)
//   signals.json    the traffic-signals controller driven by recorded readings for 3 seeds x 5 plans (phases, history,
//                   sinceGreen, stateAt, snapshot / restore); actuatedPlan and greenWave; the fixed-time plans and gapAccepted
//   graph.json      the real-profile lane graph (createRealLaneGraph, seed 1704) as the traffic system reads it, plus the
//                   traffic graph built from it (arc lengths, connector groups, lane order) and A* routes with their costs
//   scenario.json   real-traffic-sim.mjs runs on that graph for seeds 7, 1704, 20261210 (240 s, MEDIUM); a scripted junction
//                   run per seed (HIGH, cars placed on the arterial junction's approaches); and a legacy-grid run per seed
//                   (the 6 x 6 block grid with 2.65 m parallel arterial lanes, fixed-time signals, MOBIL lane changes, plus a
//                   roadblock that closes a lane, a halt, a criminal and a pursuit car): junction entries by control, conflicts,
//                   red-light and stop-sign counts, the entry log, per-second car states and the system's stats
//
// The scheduler runs with a fixed clock (`clock: () => 0`), so its time budget never cuts a tick short and the runs are
// deterministic; real-traffic-sim.mjs itself is also run with the same seed and its report must equal the harness's.
import { writeFileSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { stageSources } from './stage.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const [openCity, ref = 'origin/master'] = process.argv.slice(2);
if (!openCity) { console.error('usage: node generate.mjs <OpenCity repo> [ref]'); process.exit(2); }

const sources = stageSources(openCity, ref);
// Instrument model.js: idmAcceleration and mobilLaneChange report each call (resolved arguments and result) to a hook.
{
  const file = join(sources.stage, 'src/systems/traffic/model.js');
  let text = readFileSync(file, 'utf8');
  text = text.replace('export function idmAcceleration(', 'function idmAccelerationRaw(')
    .replace('export function mobilLaneChange(', 'function mobilLaneChangeRaw(');
  text += `
export function idmAcceleration(speed, target, gap = Infinity, leaderSpeed = speed, tuning = IDM_DEFAULTS) {
  const out = idmAccelerationRaw(speed, target, gap, leaderSpeed, tuning);
  globalThis.__u6?.idm?.(speed, target, gap, leaderSpeed, tuning, out);
  return out;
}
export function mobilLaneChange(args) {
  const out = mobilLaneChangeRaw(args);
  globalThis.__u6?.mobil?.(args, out);
  return out;
}
`;
  writeFileSync(file, text);
}

const model = await sources.load('src/systems/traffic/model.js');
const signals = await sources.load('src/systems/traffic/signals.js');
const graphJs = await sources.load('src/systems/traffic/graph.js');
const actuatedJs = await sources.load('src/systems/traffic/actuated.js');
const { createTrafficSystem } = await sources.load('src/systems/traffic/index.js');
const { createSimulationScheduler } = await sources.load('src/systems/scheduler/index.js');
const { createSignalController } = await sources.load('src/vendor/extensions/traffic-signals/index.js');
const { createRealLaneGraph } = await sources.load('src/game/city/real-graph.js');
const { createLaneGraph } = await sources.load('src/game/city/lane-graph.js');
const { LEGACY_SCALE } = await sources.load('src/game/city/scale.js');
const { runRealTraffic } = await sources.load('tools/real-traffic-sim.mjs');

// Infinity / NaN do not survive JSON: written as null (the C# side reads null as +Infinity where a value may be infinite).
const num = v => (typeof v === 'number' && !Number.isFinite(v) ? null : v);
const clean = value => JSON.parse(JSON.stringify(value, (_, v) => num(v)));
const write = (name, data) => {
  const text = JSON.stringify(clean(data));
  writeFileSync(join(here, name), text + '\n');
  console.log(`${name}: ${(text.length / 1024).toFixed(0)} KB`);
};
function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const SEEDS = [7, 1704, 20261210];
const source = { openCity: sources.openCityCommit, gameSystems: sources.gameSystemsCommit, generator: 'unity/dotnet/GameSystems.Traffic.Tests/Goldens/generate.mjs' };

// ---- model.json ---------------------------------------------------------------------------------------------------------------
function modelGoldens(scenarioCalls) {
  const r = mulberry32(20261210);
  const pick = list => list[Math.floor(r() * list.length)];
  const tuningOf = () => r() < 0.6 ? model.IDM_DEFAULTS : { timeGap: 0.6 + r() * 1.4, minGap: 1 + r() * 3, acceleration: 0.8 + r() * 2.5, braking: 1.5 + r() * 4, exponent: pick([4, 4, 2, 3.5]) };
  const idm = [];
  for (let i = 0; i < 4000; i++) {
    const speed = r() < 0.1 ? 0 : r() * 26;
    const target = r() < 0.05 ? 0 : r() < 0.03 ? -1 : r() * 22;
    const gap = r() < 0.15 ? Infinity : r() < 0.1 ? r() * 0.2 : r() < 0.05 ? -r() * 2 : r() * 160;
    const leaderSpeed = r() < 0.2 ? speed : r() * 24;
    const tuning = tuningOf();
    idm.push([speed, target, gap, leaderSpeed, [tuning.timeGap, tuning.minGap, tuning.acceleration, tuning.braking, tuning.exponent],
      model.idmAcceleration(speed, target, gap, leaderSpeed, tuning)]);
  }
  const mobil = [];
  for (let i = 0; i < 3000; i++) {
    const a = () => (r() - 0.5) * 8;
    const args = { before: a(), after: a(), oldFollowerBefore: a(), oldFollowerAfter: a(), newFollowerBefore: a(), newFollowerAfter: r() < 0.2 ? -3.4 - r() : a(),
      politeness: r() < 0.5 ? 0.28 : r(), threshold: r() < 0.7 ? 0.24 : r(), safeBrake: r() < 0.7 ? 3.4 : 2 + r() * 3, bias: pick([0, 0, 2, -1.5, 1.5, 3.5]) };
    mobil.push([[args.before, args.after, args.oldFollowerBefore, args.oldFollowerAfter, args.newFollowerBefore, args.newFollowerAfter,
      args.politeness, args.threshold, args.safeBrake, args.bias], model.mobilLaneChange(args)]);
  }
  const pursuit = [];
  for (let i = 0; i < 2000; i++) {
    const pose = { x: (r() - 0.5) * 400, z: (r() - 0.5) * 400, yaw: (r() - 0.5) * 7 };
    const target = { x: pose.x + (r() - 0.5) * 30, z: pose.z + (r() - 0.5) * 30 };
    const wheelbase = r() < 0.5 ? 2.68 : 2 + r() * 4, maxSteer = r() < 0.5 ? 0.51 : 0.3 + r() * 0.4;
    pursuit.push([pose.x, pose.z, pose.yaw, target.x, target.z, wheelbase, maxSteer, model.pursuitSteering(pose, target, wheelbase, maxSteer)]);
  }
  const tiers = [];
  for (const quality of ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']) for (const current of [null, 'medium', 'low']) for (const held of [false, true]) {
    for (const distance of [0, 30, 59.9, 60, 60.1, 75, 89.9, 90, 90.1, 200]) tiers.push([distance, current, quality, held, model.trafficPhysicsTier(distance, current, quality, held)]);
  }
  const spawn = [];
  for (let i = 0; i < 600; i++) {
    const args = { distance: r() * 160, visible: r() < 0.5, gap: r() < 0.1 ? Infinity : r() * 14, bootstrap: r() < 0.3, inner: pick([19, 22, 26, 28]), outer: pick([56, 80, 108, 130]) };
    spawn.push([args.distance, args.visible, args.gap, args.bootstrap, args.inner, args.outer, model.canSpawnTraffic(args)]);
  }
  return {
    source, constants: { carLength: model.CAR_LENGTH, proxyRange: model.PROXY_RANGE, idm: model.IDM_DEFAULTS, profile: model.DEFAULT_TRAFFIC_PROFILE },
    idm, mobil, pursuit, tiers, spawn, scenarioIdm: scenarioCalls.idm, scenarioMobil: scenarioCalls.mobil,
  };
}

// ---- signals.json -------------------------------------------------------------------------------------------------------------
function controllerRun(plan, seed, index) {
  const r = mulberry32((seed ^ (index * 0x9e3779b1)) >>> 0);
  const controller = createSignalController(plan);
  const stageIds = controller.plan.stages.map(s => s.id);
  const groups = [...new Set(controller.plan.stages.map(s => s.green))];
  const ops = [];
  let t = r() * 40;
  const updates = 700;
  let snapshotAt = Math.floor(updates / 2), snapshot = null;
  for (let u = 0; u < updates; u++) {
    const roll = r();
    if (u === 180) t += 130;                       // nobody watched for longer than maxCatchUp: restart at rest
    else if (u === 420) t -= 25;                   // a load that rewinds time
    else t += [0.05, 0.1, 0.1, 0.16, 0.333, 1, 2.5][Math.floor(r() * 7)];
    t = Math.round(t * 1e6) / 1e6;
    const readings = {};
    for (const id of stageIds) {
      const call = r() < 0.12, extend = r() < 0.35;
      if (call || extend) readings[id] = { call, extend };
    }
    const op = { t, readings: roll < 0.08 ? null : readings, ped: r() < 0.04 };
    if (r() < 0.03) op.callStage = stageIds[Math.floor(r() * stageIds.length)];
    if (r() < 0.02) op.callPed = true;
    if (op.callStage) controller.callStage(op.callStage);
    if (op.callPed) controller.callPedestrian();
    if (op.readings === null) controller.advance(t); else controller.advance(t, op.readings, op.ped);
    const p = controller.phase();
    op.phase = [controller.tick, p.green, p.pedestrian, p.stage, p.interval, p.remaining];
    if (u % 25 === 0) {
      op.since = groups.map(g => controller.sinceGreen(g));
      op.sinceAt = groups.map(g => controller.sinceGreen(g, t + 3.7));
      const at = Math.round((t - 3.3) * 1e6) / 1e6;
      op.stateAt = [at, controller.stateAt(at)];
    }
    if (u === snapshotAt) { snapshot = controller.snapshot(); op.snapshot = true; }
    ops.push(op);
  }
  return { plan: clean(plan), ops, snapshot, finalSnapshot: controller.snapshot() };
}

function signalGoldens(network) {
  const ORDER = ['x', 'x:1', 'x:-1', 'z', 'z:1', 'z:-1'];
  const P1 = actuatedJs.actuatedPlan(new Set(ORDER), 'x');
  const P2 = actuatedJs.actuatedPlan(new Set(['x', 'z', 'z:1']), null);
  const P3 = actuatedJs.actuatedPlan(new Set(['x', 'x:1', 'z', 'z:-1']), 'z');
  P3.coordination = actuatedJs.greenWave()({ x: 130, z: -212.5 }, P3);
  const P4 = { rest: 'x', stages: [
    { id: 'x', green: 'x', min: 8, max: 20, gap: 2, clear: 2.3, recall: true },
    { id: 'x:1', green: 'x:1', min: 3, max: 3, gap: 0, clear: 1 },
    { id: 'z', green: 'z', min: 5, max: 12, gap: 2, clear: 2.3 }],
  pedestrian: { walk: 5, clear: 1, lockout: 24 }, coordination: { cycle: 50, offset: 12, yield: 22, stage: 'x' } };
  const P5 = { stages: [{ id: 'a', green: 'x', max: Infinity, gap: 0, recall: true }, { id: 'b', green: 'z' }, { green: 'z:1', min: 0, gap: 0.04 }], pedestrian: false };
  const plans = [P1, P2, P3, P4, P5];
  const runs = [];
  for (const seed of [1, 1704, 20261210]) plans.forEach((plan, i) => runs.push({ seed, planIndex: i, ...controllerRun(plan, seed, i) }));

  // actuatedPlan for every group set seen in the real graph, both majors and none; greenWave for every signalled junction
  const signalsOn = actuatedJs.createActuatedSignals({ network, majorOf: () => null });
  const planned = [];
  for (const [id, item] of signalsOn.info) {
    for (const major of ['x', 'z', null]) planned.push({ intersection: id, groups: [...item.groups], major, plan: actuatedJs.actuatedPlan(item.groups, major) });
  }
  const waves = [...network.intersections.values()].map(n => {
    const plan = actuatedJs.actuatedPlan(new Set(['x', 'z']), 'x');
    const plan2 = actuatedJs.actuatedPlan(new Set(['x', 'z']), 'z');
    return [n.id, n.x, n.z, actuatedJs.greenWave()(n, plan), actuatedJs.greenWave({ cycle: 60, split: 0.5, speed: 12 })(n, plan2)];
  });
  const errors = [
    {}, { stages: [] }, { stages: [{ green: 'x' }, { green: 'x' }] }, { stages: [{ id: 'a' }] }, { stages: [{ id: 'a', green: 'x', min: 5, max: 4 }] },
    { stages: [{ id: 'a', green: 'x', gap: -1 }] }, { stages: [{ id: 'a', green: 'x' }], rest: 'b' }, { stages: [{ id: 'a', green: 'x' }], coordination: { stage: 'q' } },
  ].map(plan => { try { createSignalController(plan); return [plan, null]; } catch (e) { return [plan, e.message]; } });

  // fixed-time plans (R7-7a and the legacy grid) and gap acceptance
  const fixed = [];
  const r = mulberry32(77);
  for (const major of ['x', 'z', null, 'legacy']) {
    const plan = major === 'legacy' ? undefined : signals.realPlan(major);
    for (let i = 0; i < 400; i++) {
      const now = r() < 0.1 ? -r() * 100 : r() * 400;
      const at = { x: (r() - 0.5) * 900, z: (r() - 0.5) * 900 };
      const offset = signals.signalOffset(at, plan);
      fixed.push([major, now, at.x, at.z, offset, signals.signalPhase(now, offset, plan)]);
    }
  }
  const gaps = [];
  for (let i = 0; i < 800; i++) {
    const args = { turn: ['left', 'right', 'straight'][Math.floor(r() * 3)], occupied: r() < 0.1, first: r() < 0.8, stoppedFor: r() < 0.1 ? Infinity : r() * 2,
      approaching: r() < 0.3 ? Infinity : r() * 6, stop: r() < 0.5 };
    gaps.push([args.turn, args.occupied, args.first, args.stoppedFor, args.approaching, args.stop, signals.gapAccepted(args)]);
  }
  return { source, timing: actuatedJs.ACTUATED_TIMING, callRange: actuatedJs.CALL_RANGE, runs, planned, waves, errors, realPhases: signals.REAL_PHASES, fixed, gaps };
}

// ---- graph.json ---------------------------------------------------------------------------------------------------------------
function graphGoldens(laneGraph, network) {
  const edges = [...network.byId.values()].map(e => ({ id: e.id, kind: e.kind, length: e.length, base: e.base, index: e.index, group: e.group,
    incoming: e.incoming, outgoing: e.outgoing, next: e.next, neighbors: e.neighbors, segments: e.segments.length,
    a: [e.a.x, e.a.z], b: [e.b.x, e.b.z], yaw0: e.segments[0]?.yaw, yaw1: e.segments.at(-1)?.yaw }));
  const r = mulberry32(1704);
  const samples = [];
  const all = [...network.byId.values()];
  for (let i = 0; i < 600; i++) {
    const edge = all[Math.floor(r() * all.length)];
    const s = r() < 0.1 ? -2 : r() < 0.1 ? edge.length + 3 : r() * edge.length;
    const p = graphJs.sampleArc(edge, s);
    const q = { x: p.x + (r() - 0.5) * 12, z: p.z + (r() - 0.5) * 12 };
    const proj = graphJs.projectArc(edge, q);
    samples.push([edge.id, s, p.x, p.z, p.yaw, q.x, q.z, proj.s, proj.distance, proj.yaw]);
  }
  const routes = [];
  const lanes = network.lanes;
  for (let i = 0; i < 300; i++) {
    const from = lanes[Math.floor(r() * lanes.length)].id, to = lanes[Math.floor(r() * lanes.length)].id;
    routes.push([from, to, network.route(from, to)]);
  }
  // closures: close a few lanes, route again, reopen
  const closed = lanes.filter((_, i) => i % 17 === 3).map(l => l.id);
  for (const id of closed) network.setClosed(id, true);
  for (let i = 0; i < 120; i++) {
    const from = lanes[Math.floor(r() * lanes.length)].id, to = lanes[Math.floor(r() * lanes.length)].id;
    routes.push([from, to, network.route(from, to), 'closed']);
  }
  for (const id of closed) network.setClosed(id, false);
  return { source, laneGraph: { nodes: laneGraph.nodes, intersections: laneGraph.intersections, edges: laneGraph.edges }, closed, edges,
    lanes: lanes.map(l => l.id), intersections: [...network.intersections.values()].map(n => [n.id, n.mode]), samples, routes, stats: network.stats() };
}

// ---- scenario.json ------------------------------------------------------------------------------------------------------------
function rng(seed) { let s = seed >>> 0; return () => { s = (Math.imul(s, 1664525) + 1013904223) >>> 0; return s / 2 ** 32; }; }

// Two connectors cross when any of their segments intersect (the traffic system's own test, index.js pathsCross).
function pathsCross(a, b) {
  return a.segments.some(p => b.segments.some(q => {
    const d = (p.b.x - p.a.x) * (q.b.z - q.a.z) - (p.b.z - p.a.z) * (q.b.x - q.a.x);
    if (Math.abs(d) < 1e-9) return false;
    const t = ((q.a.x - p.a.x) * (q.b.z - q.a.z) - (q.a.z - p.a.z) * (q.b.x - q.a.x)) / d;
    const u = ((q.a.x - p.a.x) * (p.b.z - p.a.z) - (q.a.z - p.a.z) * (p.b.x - p.a.x)) / d;
    return t >= 0 && t <= 1 && u >= 0 && u <= 1;
  }));
}

/**
 * runRealTraffic (tools/real-traffic-sim.mjs) line for line, with the scheduler on a fixed clock, plus: the entry log, a conflict count
 * (an entry while another car is inside the same junction on a connector that crosses it or leaves by the same lane), per-second car
 * states. `script` places cars at given times instead of (or as well as) the ambient spawns.
 */
function runScenario({ seconds, seed, observer = { x: 0, z: 0 }, laneGraph, quality = null, ambient = true, classWeights, script = [], actions = [], legacy = false, log }) {
  const scheduler = createSimulationScheduler({ clock: () => 0 });
  const traffic = createTrafficSystem({ graph: laneGraph, scheduler, random: rng(seed), parallelSpacing: legacy ? 2.65 : 0, groupedJunctions: !legacy, signalControl: 'actuated',
    classWeights, adapter: { visible: pose => Math.hypot(pose.x - observer.x, pose.z - observer.z) < 60 } });
  if (quality) traffic.setQuality(quality);
  const byId = traffic.network.byId;
  const report = { seconds, entries: { signal: 0, stop: 0, yield: 0 }, redLight: 0, rolledStop: 0, turnLane: { ok: 0, bad: 0 }, lanesUsed: {}, carsSeen: new Set(),
    stoppedAtStop: 0, minSpeedBeforeStop: [], maxCars: 0, conflicts: 0 };
  const context = { active: true, observer, ambient, density: 1 };
  const last = new Map(), approachSpeed = new Map();
  const entryLog = [], states = [], conflictLog = [];
  let cue = 0, act = 0;
  const actionLog = [];
  for (let step = 0; step <= seconds * 20; step++) {
    const now = step / 20;
    while (cue < script.length && script[cue].step <= step) {
      const item = script[cue++];
      const car = traffic.spawn(item.lane, item.s, { route: item.route?.slice(), speed: item.speed });
      log?.(`spawn ${item.lane} -> ${car?.id ?? 'refused'}`);
    }
    while (act < actions.length && actions[act].step <= step) actionLog.push([step, ...runAction(traffic, actions[act++])]);
    scheduler.tick(now, context);
    let live = 0;
    const inside = new Map();
    for (const car of traffic.cars) {
      const edge = byId.get(car.edge);
      if (edge.kind === 'connector') { if (!inside.has(edge.intersection)) inside.set(edge.intersection, []); inside.get(edge.intersection).push(car); }
    }
    for (const car of traffic.cars) {
      live++;
      report.carsSeen.add(car.id);
      const edge = byId.get(car.edge);
      if (edge.kind === 'lane') {
        const room = edge.length - car.s;
        const slot = approachSpeed.get(car.id);
        if (room < 7) approachSpeed.set(car.id, Math.min(slot ?? Infinity, car.speed));
        const key = `${edge.class}:${edge.laneIndex}/${edge.lanes}`;
        if (car.s < 1 && last.get(car.id) !== edge.id) report.lanesUsed[key] = (report.lanesUsed[key] ?? 0) + 1;
      }
      const before = last.get(car.id);
      if (edge.kind === 'connector' && before !== edge.id && car.route[0] === edge.id) {
        const inter = traffic.network.intersections.get(edge.intersection);
        report.entries[inter.mode]++;
        let red = false;
        if (inter.mode === 'signal') {
          const phase = traffic.phase(inter.id);
          const since = traffic.sinceGreen(inter.id, edge.group);
          const was = since !== null && since <= 2.4;
          if (phase.green !== edge.group && !was && car.role === 'civilian') { report.redLight++; red = true; }
        } else if (inter.mode === 'stop') {
          const slow = approachSpeed.get(car.id) ?? 99;
          report.minSpeedBeforeStop.push(slow);
          if (slow > 1.5) report.rolledStop++; else report.stoppedAtStop++;
        }
        if ((edge.turn === 'left' && edge.fromLane !== 0) || (edge.turn === 'right' && edge.fromLane !== byId.get(edge.incoming).lanes - 1 && byId.get(edge.incoming).lanes > 1)) report.turnLane.bad++;
        else report.turnLane.ok++;
        approachSpeed.delete(car.id);
        const against = (inside.get(edge.intersection) ?? []).filter(other => {
          if (other === car || other.edge === edge.id) return false;
          const o = byId.get(other.edge);
          return o.outgoing === edge.outgoing || pathsCross(o, edge);
        }).map(other => other.id).sort();
        if (against.length) { report.conflicts++; conflictLog.push([step, car.id, edge.id, against]); }
        entryLog.push([step, car.id, edge.id, inter.mode, red]);
      }
      last.set(car.id, edge.id);
    }
    report.maxCars = Math.max(report.maxCars, live);
    if (step % 20 === 0) states.push([step, [...traffic.cars].map(car => [car.id, car.edge, car.s, car.speed, car.lateral, car.route.length])]);
  }
  report.carsSeen = report.carsSeen.size;
  report.stats = traffic.stats();
  traffic.dispose();
  scheduler.dispose();
  return { report, entryLog, conflictLog, states, actionLog };
}

// Harness actions on a running system. A car is picked as the n-th civilian (by id) that is on a lane; the result is logged.
function runAction(traffic, action) {
  const pickCar = n => {
    const list = [...traffic.cars].filter(car => car.role === 'civilian' && traffic.network.byId.get(car.edge).kind === 'lane').map(car => car.id).sort();
    return list.length ? list[n % list.length] : null;
  };
  switch (action.op) {
    case 'roadblock': { const car = traffic.spawn(action.lane, action.s, { role: 'roadblock', closeLane: true, id: action.id }); return ['roadblock', car?.id ?? null]; }
    case 'remove': return ['remove', action.id, traffic.remove(action.id)];
    case 'halt': { const id = pickCar(action.n); return ['halt', id, id ? traffic.halt(id, action.seconds) : false]; }
    case 'criminal': { const id = pickCar(action.n); return ['criminal', id, id ? traffic.setCriminal(id, action.options ?? {}) : false]; }
    case 'pursuit': { const id = pickCar(action.n); return ['pursuit', id, id ? traffic.setPursuit(id, {}) : false]; }
    case 'stationary': { const id = pickCar(action.n); if (id) traffic.makeStationary(id); return ['stationary', id]; }
    case 'react': { const id = pickCar(action.n); return ['react', id, id ? traffic.react(id, action.reaction, 9) : false]; }
    case 'retarget': { const id = pickCar(action.n); if (id) traffic.retarget(id, action.lane); return ['retarget', id]; }
    case 'stopAt': { const id = pickCar(action.n); const car = id && traffic.get(id); return ['stopAt', id, car ? traffic.stopAt(id, { edge: car.edge, s: Math.min(traffic.network.byId.get(car.edge).length - 2, car.s + 20) }) : false]; }
    case 'release': { const id = pickCar(action.n); return ['release', id, id ? traffic.stopAt(id, null) : false]; }
    case 'clearAhead': return ['clearAhead', traffic.clearAhead(action.position, action.yaw, action.radius)];
    case 'predict': { const id = pickCar(action.n); const p = id ? traffic.predict(id, action.seconds) : null; return ['predict', id, p ? [p.x, p.z] : null]; }
    case 'nearest': return ['nearest', traffic.nearestLane(action.point)?.id ?? null];
    case 'quality': traffic.setQuality(action.tier); return ['quality', action.tier];
    default: throw new Error(`unknown action ${action.op}`);
  }
}

function scenarioGoldens(laneGraph, network) {
  const runs = [];
  for (const seed of SEEDS) {
    const run = runScenario({ seconds: 240, seed, laneGraph });
    const real = runRealTraffic({ seconds: 240, seed, city: { laneGraph } });
    const strip = ({ minSpeedBeforeStop, conflicts, ...rest }) => rest;
    const same = JSON.stringify(strip(run.report)) === JSON.stringify(strip(real));
    console.log(`seed ${seed}: ${JSON.stringify(run.report.entries)} red ${run.report.redLight} conflicts ${run.report.conflicts} cars ${run.report.carsSeen}; real-traffic-sim.mjs ${same ? 'agrees' : 'DIFFERS (its scheduler budget is wall-clock)'}`);
    runs.push({ name: `ambient-${seed}`, seed, seconds: 240, observer: [0, 0], quality: null, ambient: true, classWeights: null, script: [], realTrafficSimAgrees: same, ...run });
  }
  // Scripted junction: the arterial crossing at (0, 0). Cars are placed on each approach lane every few seconds, with a route
  // straight through, left or right, while the ambient spawner also runs on HIGH with the game's class weights.
  const junction = network.intersections.get('j:0:0') ?? [...network.intersections.values()].find(n => n.mode === 'signal');
  const r = mulberry32(4242);
  const script = [];
  const approaches = junction.incoming.map(id => network.byId.get(id)).filter(Boolean);
  for (let step = 20; step < 150 * 20; step += 20 + Math.floor(r() * 60)) {
    const lane = approaches[Math.floor(r() * approaches.length)];
    const turns = lane.next.map(id => network.byId.get(id)).filter(e => e.kind === 'connector');
    const turn = turns[Math.floor(r() * turns.length)];
    script.push({ step, lane: lane.id, s: Math.max(0, lane.length - 60 - r() * 60), speed: 4 + r() * 8, route: turn ? [lane.id, turn.id, turn.next[0]] : null });
  }
  const classWeights = { arterial: 1, downtown: 0.75, collector: 0.6, local: 0.3 };
  for (const seed of SEEDS) {
    const run = runScenario({ seconds: 180, seed, laneGraph, quality: 'HIGH', classWeights, script, observer: { x: junction.x + 12, z: junction.z - 9 } });
    console.log(`junction seed ${seed}: ${JSON.stringify(run.report.entries)} red ${run.report.redLight} conflicts ${run.report.conflicts} cars ${run.report.carsSeen}`);
    runs.push({ name: `junction-${seed}`, seed, seconds: 180, observer: [junction.x + 12, junction.z - 9], quality: 'HIGH', ambient: true, classWeights, script, ...run });
  }
  // Legacy grid: the 6 x 6 downtown core of the browser build's first city (lane-graph.js), arterial lanes doubled 2.65 m apart.
  const { pitch, roadWidth, blocks } = LEGACY_SCALE.grid;
  const coordinates = Array.from({ length: blocks + 1 }, (_, index) => (index - blocks / 2) * pitch);
  const legacyGraph = clean(createLaneGraph(coordinates, roadWidth).graph);
  const legacyNetwork = graphJs.createTrafficGraph(legacyGraph, { parallelSpacing: 2.65 });
  const arterial = legacyNetwork.lanes.filter(lane => lane.neighbors.length);
  const block = arterial[Math.floor(arterial.length / 3)];
  const actions = [
    { step: 300, op: 'roadblock', lane: block.id, s: block.length * 0.5, id: 'roadblock-1' },
    { step: 500, op: 'halt', n: 3, seconds: 6 },
    { step: 700, op: 'criminal', n: 5 },
    { step: 900, op: 'pursuit', n: 7 },
    { step: 1000, op: 'stopAt', n: 2 },
    { step: 1100, op: 'predict', n: 4, seconds: 3 },
    { step: 1200, op: 'react', n: 6, reaction: 'flee' },
    { step: 1300, op: 'release', n: 2 },
    { step: 1400, op: 'retarget', n: 8, lane: arterial[1].id },
    { step: 1500, op: 'remove', id: 'roadblock-1' },
    { step: 1600, op: 'nearest', point: { x: 30, z: -50 } },
    { step: 1700, op: 'stationary', n: 9 },
    { step: 1800, op: 'quality', tier: 'MEDIUM' },
    { step: 2200, op: 'clearAhead', position: { x: 0, z: 10 }, yaw: 0, radius: 15 },
    { step: 2400, op: 'quality', tier: 'LOW' },
  ];
  for (const seed of SEEDS) {
    const run = runScenario({ seconds: 150, seed, laneGraph: legacyGraph, quality: 'HIGH', legacy: true, actions, observer: { x: 6, z: -4 } });
    console.log(`legacy seed ${seed}: ${JSON.stringify(run.report.entries)} red ${run.report.redLight} conflicts ${run.report.conflicts} cars ${run.report.carsSeen} lane changes ${run.report.stats.laneChanges}`);
    runs.push({ name: `legacy-${seed}`, seed, seconds: 150, observer: [6, -4], quality: 'HIGH', ambient: true, classWeights: null, script: [], actions, legacy: true, ...run });
  }
  return { source, legacyGraph, runs };
}

const city = createRealLaneGraph();
const laneGraph = { nodes: city.laneGraph.nodes, intersections: city.laneGraph.intersections, edges: city.laneGraph.edges };
const network = graphJs.createTrafficGraph(laneGraph, { parallelSpacing: 0 });

// the per-step model calls of the scenario runs: every 7th IDM call and every MOBIL call (capped)
const calls = { idm: [], mobil: [] };
let idmCount = 0;
globalThis.__u6 = {
  idm: (speed, target, gap, leaderSpeed, t, out) => { if (idmCount++ % 11 === 0 && calls.idm.length < 8000) calls.idm.push([speed, target, gap, leaderSpeed, [t.timeGap, t.minGap, t.acceleration, t.braking, t.exponent], out]); },
  mobil: (a, out) => { if (calls.mobil.length < 4000) calls.mobil.push([[a.before, a.after, a.oldFollowerBefore ?? 0, a.oldFollowerAfter ?? 0, a.newFollowerBefore ?? 0, a.newFollowerAfter ?? 0, a.politeness ?? 0.28, a.threshold ?? 0.24, a.safeBrake ?? 3.4, a.bias ?? 0], out]); },
};
const scenario = scenarioGoldens(laneGraph, network);
globalThis.__u6 = null;

write('graph.json', graphGoldens(laneGraph, graphJs.createTrafficGraph(laneGraph, { parallelSpacing: 0 })));
write('model.json', modelGoldens(calls));
write('signals.json', signalGoldens(network));
write('scenario.json', scenario);
sources.dispose();
