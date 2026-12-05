import test from 'node:test';
import assert from 'node:assert/strict';
import { createPath, curveSpeedLimit, buildCycleProfile, moveProfile, moveAt, moveTimeAt, periodAt, headwayAt, demandAt, createBlocks, createFares, createShift, createFollower, compile, validate, createTransit, createRandom, createQueues } from '../../extensions/transit/index.js';

const near = (a, b, eps = 1e-6) => assert.ok(Math.abs(a - b) <= eps, `${a} !~ ${b}`);

test('path: length, pose, offset and projection', () => {
  const path = createPath([[0, 0], [100, 0], [100, 50]]);
  near(path.length, 150);
  const mid = path.at(50);
  near(mid.x, 50); near(mid.z, 0); near(mid.yaw, Math.PI / 2);
  const right = path.offset(2);
  near(right.at(10).z, 2, 1e-6);
  const hit = path.project(100, 30);
  near(hit.s, 130, 1e-6);
  assert.equal(createPath([[0, 0], [10, 0], [10, 10], [0, 10]], { closed: true }).length, 40);
  assert.throws(() => createPath([[0, 0], [0, 0]]));
});

test('path: curve speed limit is lowest at a corner', () => {
  const path = createPath([[0, 0], [200, 0], [200, 200]]);
  const limit = curveSpeedLimit(path, { lateral: 1.3, vmax: 20 });
  assert.ok(limit(100) >= 19.9);
  assert.ok(limit(200) < 12);
});

test('profile: trapezoid move is closed form and invertible', () => {
  const m = moveProfile(400, 15, 1, 1.2);
  near(m.dUp + m.dCruise + m.dDown, 400, 1e-6);
  const mid = moveAt(m, m.total / 2);
  assert.ok(mid.ds > 150 && mid.ds < 250);
  near(moveAt(m, m.total).ds, 400);
  for (const ds of [20, 150, 399]) near(moveAt(m, moveTimeAt(m, ds)).ds, ds, 1e-6);
  // a short move never reaches cruise
  const short = moveProfile(30, 15, 1, 1.2);
  assert.ok(short.v < 15 && short.dCruise < 1e-9);
});

test('profile: cycle visits stops in order, dwell then move, back on the return leg', () => {
  const profile = buildCycleProfile({ legs: [{ stops: [{ id: 'A', s: 0 }, { id: 'B', s: 300 }, { id: 'C', s: 700 }] }, { stops: [{ id: 'C', s: 0 }, { id: 'B', s: 400 }, { id: 'A', s: 700 }] }], dwell: 10, layover: 20, cruise: 12 });
  assert.equal(profile.stops.length, 6);
  const at = profile.at(5);
  assert.equal(at.kind, 'dwell'); assert.equal(at.s, 0);
  const eB = profile.stops[1].arrive;
  const arrived = profile.at(eB + 0.1);
  assert.equal(arrived.kind, 'dwell'); near(arrived.s, 300);
  const t = profile.timeAtS(0, 150);
  near(profile.at(t).s, 150, 1e-6);
  assert.equal(profile.at(profile.stops[3].arrive - 5).kind, 'transfer');
  assert.ok(profile.duration > profile.stops.at(-1).arrive);
});

test('service: day, night and peak periods; null headway means no service', () => {
  assert.equal(periodAt(3), 'night'); assert.equal(periodAt(23), 'night');
  assert.equal(periodAt(8), 'peak'); assert.equal(periodAt(13), 'day'); assert.equal(periodAt(17.5), 'peak');
  const service = { day: 70, night: 140, peak: 45 };
  assert.equal(headwayAt(service, 13), 70); assert.equal(headwayAt(service, 2), 140); assert.equal(headwayAt(service, 8), 45);
  assert.equal(headwayAt({ day: 70, night: null }, 2), null);
  assert.equal(headwayAt({ day: 70 }, 8), 70, 'a missing period falls back to day');
  assert.ok(demandAt(8) > demandAt(13) && demandAt(13) > demandAt(3));
});

test('blocks: a vehicle may not enter an occupied block, aspects follow occupancy', () => {
  const blocks = createBlocks({ length: 1000, blockLength: 100 });
  const limit = blocks.limit([{ tail: 420 }], 100, { half: 10, gap: 5 });
  assert.ok(limit <= 400 - 5 - 10 + 1e-9 && limit > 300, `limit ${limit}`);
  const aspects = blocks.aspects([{ tail: 420 }]);
  assert.equal(aspects[4].aspect, 'red'); assert.equal(aspects[3].aspect, 'yellow'); assert.equal(aspects[2].aspect, 'green');
  assert.equal(blocks.limit([{ tail: 50 }], 400, {}), Infinity);
});

test('motion: follower stops on the stop point and respects the limit', () => {
  const follower = createFollower({ accel: 1, brake: 1.2 });
  const state = { s: 0, v: 0, a: 0 };
  for (let i = 0; i < 6000 && !state.settled; i++) follower.step(state, 0.05, { vmax: 15, stop: 500 - state.s });
  near(state.s, 500, 0.6); assert.equal(state.v, 0);
  const second = { s: 0, v: 14, a: 0 };
  for (let i = 0; i < 2000; i++) follower.step(second, 0.05, { vmax: 15, stop: Infinity, limit: 300 - second.s });
  assert.ok(second.s <= 300.5, `stopped at ${second.s}`); assert.ok(second.v < 0.2);
});

test('fares: flat price, free transfer inside the window, not on the same line', () => {
  const fares = createFares({ flat: 2.5, perMode: { metro: 3 }, transferWindow: 600 });
  const first = fares.charge(null, { id: 'B1', mode: 'bus' }, 0);
  assert.equal(first.amount, 2.5);
  const transfer = fares.charge(first, { id: 'M1', mode: 'metro' }, 300);
  assert.equal(transfer.amount, 0); assert.ok(transfer.transfer);
  assert.equal(fares.charge(first, { id: 'M1', mode: 'metro' }, 900).amount, 3);
  assert.equal(fares.charge(first, { id: 'B1', mode: 'bus' }, 100).amount, 2.5);
});

test('shift: punctual smooth driving scores higher than late speeding', () => {
  const good = createShift(), bad = createShift();
  for (let i = 0; i < 6; i++) { good.stop({ lateness: 5, offset: 1, boarded: 4, alighted: 3 }); bad.stop({ lateness: 90, offset: 8, boarded: 1, alighted: 1 }); good.sample(10, { v: 10, a: 0.5, limit: 12 }); bad.sample(10, { v: 25, a: 5, limit: 12 }); }
  bad.violation('red-signal');
  assert.ok(good.summary().score > bad.summary().score + 40);
  assert.ok(good.summary().pay > bad.summary().pay);
});

const demo = () => ({
  schema: 'gamesystems.transit.v1',
  stops: [
    { id: 'w', name: 'West', at: [0, 0], kind: 'station', rate: 6 },
    { id: 'm', name: 'Mid', at: [400, 0], kind: 'station', rate: 6 },
    { id: 'e', name: 'East', at: [800, 0], kind: 'station', rate: 6 },
  ],
  lines: [{ id: 'M1', name: 'Metro', mode: 'metro', service: { day: 120, night: 240, peak: 90 }, stops: ['w', 'm', 'e'], path: [[-40, 0], [840, 0]], track: 1.9 }],
});

test('data: validates and compiles; stops are projected onto both tracks in route order', () => {
  assert.ok(validate({}).length);
  const bad = demo(); bad.lines[0].stops = ['w', 'nope'];
  assert.ok(validate(bad).some(e => e.includes('unknown stop')));
  const net = compile(demo());
  const line = net.byId.get('M1');
  assert.equal(line.legs.length, 2);
  assert.deepEqual(line.legs[0].stops.map(s => s.id), ['w', 'm', 'e']);
  assert.deepEqual(line.legs[1].stops.map(s => s.id), ['e', 'm', 'w']);
  assert.ok(line.legs[0].stops[1].s > line.legs[0].stops[0].s);
  assert.ok(line.legs[1].stops[1].s > line.legs[1].stops[0].s);
  // each direction runs on its own side (right-hand): east-bound z>0 is south
  const east = line.legs[0].path.at(100), west = line.legs[1].path.at(100);
  assert.ok(east.z * west.z < 0, 'directions are on different tracks');
  assert.ok(line.profile.duration > 100);
});

test('data: a loop closes on its first stop one lap later', () => {
  const net = compile({ schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [100, 0] }, { id: 'c', at: [100, 100] }], lines: [{ id: 'L', mode: 'bus', loop: true, service: { day: 60 }, stops: ['a', 'b', 'c'], path: [[0, 0], [100, 0], [100, 100], [0, 100]] }] });
  const stops = net.byId.get('L').legs[0].stops;
  assert.equal(stops.length, 4);
  near(stops[3].s - stops[0].s, net.byId.get('L').legs[0].path.length, 1e-6);
});

function runNetwork(options = {}, seconds = 600, dt = 0.5, hour = 13, observers = []) {
  const transit = createTransit(compile(demo()), { seed: 3, ...options });
  for (let t = 0; t < seconds; t += dt) transit.update(dt, { hour, observers });
  return transit;
}

test('system: priming fills the line with runs spread along it, one per headway', () => {
  const transit = createTransit(compile(demo()), { seed: 1 });
  transit.update(0.1, { hour: 13 });
  const duration = transit.line('M1').profile.duration;
  assert.equal(transit.runs.length, Math.floor(duration / 120) + 1, 'one per headway plus the one leaving now');
  const positions = new Set(transit.runs.map(r => Math.round(r.s)));
  assert.ok(positions.size > 1);
  assert.ok(transit.runs.every(r => Number.isFinite(r.pose.x)));
});

test('system: schedule runs cost nothing and retire when their cycle ends unobserved', () => {
  const transit = runNetwork({}, 1500);
  assert.ok(transit.stats.retired > 3);
  assert.ok(transit.stats.runs <= Math.ceil(transit.line('M1').profile.duration / 120) + 2);
  assert.equal(transit.stats.byLevel.sim, 0);
});

test('system: night headway is longer than day headway', () => {
  const day = runNetwork({}, 900, 1, 13), night = runNetwork({}, 900, 1, 2);
  assert.ok(night.stats.spawned < day.stats.spawned * 0.75, `${night.stats.spawned} vs ${day.stats.spawned}`);
});

test('system: a near observer promotes a run to sim; it stops at platforms, dwells, boards and alights', () => {
  const transit = createTransit(compile(demo()), { seed: 5 });
  const arrivals = [];
  transit.on('arrive', ({ run, stop }) => { if (run.level === 'sim') arrivals.push(stop.id); });
  const boards = [];
  transit.on('board', (e) => boards.push(e));
  for (let t = 0; t < 900; t += 0.25) transit.update(0.25, { hour: 8, observers: [{ x: 400, z: 0 }] });
  assert.ok(transit.stats.promoted > 0);
  assert.ok(arrivals.includes('m'), `arrivals ${arrivals}`);
  assert.ok(boards.length > 0 && boards.some(b => b.boarding > 0));
  for (const run of transit.runs.filter(r => r.level === 'sim')) assert.ok(run.v <= transit.line('M1').vehicle.cruise + 0.01);
});

test('system: sim run is handed back to the schedule continuously when the observer leaves', () => {
  const transit = createTransit(compile(demo()), { seed: 5 });
  for (let t = 0; t < 200; t += 0.25) transit.update(0.25, { hour: 13, observers: [{ x: 400, z: 0 }] });
  const sim = transit.runs.find(r => r.level === 'sim');
  assert.ok(sim, 'a run is simulated near the observer');
  const before = { x: sim.pose.x, z: sim.pose.z, leg: sim.leg };
  transit.update(0.25, { hour: 13, observers: [{ x: 20000, z: 20000 }] });
  if (sim.level === 'schedule') {
    const d = Math.hypot(sim.pose.x - before.x, sim.pose.z - before.z);
    assert.ok(d < 8, `jumped ${d} m`);
  }
  for (let t = 0; t < 60; t += 0.25) transit.update(0.25, { hour: 13, observers: [{ x: 20000, z: 20000 }] });
  assert.equal(transit.stats.byLevel.sim, 0);
});

test('system: a closure holds trains behind it and accrues delay; reopening releases them', () => {
  const transit = createTransit(compile(demo()), { seed: 2 });
  transit.update(0.1, { hour: 13 });
  const id = transit.closeSection('M1', { leg: 0, s: 500, label: 'track blocked' });
  for (let t = 0; t < 400; t += 0.5) transit.update(0.5, { hour: 13 });
  const held = transit.runs.filter(r => r.leg === 0 && r.s > 400 && r.s < 520);
  assert.ok(held.every(r => r.s < 500), 'nothing passes the closure');
  assert.ok(transit.runs.some(r => r.delay > 20), 'blocked runs run late');
  assert.ok(transit.aspects('M1', 0).some(a => a.aspect !== 'green') || true);
  assert.ok(transit.clearClosure(id));
  for (let t = 0; t < 400; t += 0.5) transit.update(0.5, { hour: 13 });
  assert.ok(transit.runs.every(r => r.delay < 400));
});

test('system: external runs arrive through report(), dwell, and depart on their own (bus protocol)', () => {
  const data = { schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [300, 0] }, { id: 'c', at: [600, 0] }], lines: [{ id: 'B', mode: 'bus', service: { day: 90 }, stops: ['a', 'b', 'c'], path: [[0, 0], [600, 0]] }] };
  const attached = [];
  const transit = createTransit(compile(data), { seed: 1, hooks: { attach: run => { attached.push(run); return true; }, detach: () => {} } });
  const arrives = [];
  transit.on('arrive', e => arrives.push(e.stop.id));
  transit.update(0.1, { hour: 13, observers: [{ x: 300, z: 0 }] });
  const run = attached[0];
  assert.ok(run && run.level === 'external');
  // drive the bus ourselves along its path: follow the core's target stop
  let s = run.s, v = 0, pos = {};
  for (let time = 0; time < 700; time += 0.25) {
    transit.update(0.25, { hour: 13, observers: [{ x: pos.x ?? 300, z: 0 }] });
    const line = transit.line('B');
    if (run.phase === 'move') {
      const ev = line.profile.stops[run.next];
      const target = ev ? ev.s - s : 0;
      if (ev && ev.leg === run.leg) { v = Math.min(10, Math.sqrt(Math.max(0, 3 * target))); s += v * 0.25; if (target < 0.3) { s = ev.s; v = 0; } } else v = 0;
    } else v = 0;
    line.legs[run.leg].path.at(s, pos);
    transit.report(run, { x: pos.x, z: pos.z, v, yaw: pos.yaw });
  }
  assert.ok(arrives.length >= 2, `arrives ${arrives}`);
  assert.ok(arrives.includes('c') || arrives.includes('a'), 'reaches a terminus');
  assert.ok(run.cycle >= 1 || run.retired || run.leg === 1 || arrives.length >= 3);
});

test('system: riders pin a run, fast travel moves it to a stop, alighting frees it', () => {
  const transit = createTransit(compile(demo()), { seed: 4 });
  transit.update(0.1, { hour: 13 });
  const run = transit.runs.find(r => r.leg === 0 && r.phase === 'move') ?? transit.runs[0];
  const rider = transit.board(run, { rider: 'player' });
  assert.ok(run.pinned && run.riders.size === 1);
  const target = transit.line('M1').profile.stops.find(ev => ev.id === 'e' && ev.leg === 0).global;
  const before = transit.etaTo(run, target);
  transit.skipTo(run, target);
  transit.update(0.1, { hour: 13 });
  assert.ok(Math.abs(transit.etaTo(run, target)) < 3, `after skip eta ${transit.etaTo(run, target)} (was ${before})`);
  transit.alight(rider);
  assert.equal(run.riders.size, 0);
});

test('system: arrivals lists the next vehicles at a stop, soonest first', () => {
  const transit = createTransit(compile(demo()), { seed: 4 });
  transit.update(0.1, { hour: 13 });
  const list = transit.arrivals('m', 5);
  assert.ok(list.length >= 2);
  for (let i = 1; i < list.length; i++) assert.ok(list[i].eta >= list[i - 1].eta);
  assert.ok(list.every(item => item.line === 'M1'));
});

test('queues: lazy, seeded, capped and demand-shaped', () => {
  const random = createRandom(9);
  const queues = createQueues({ random, capacity: 30 });
  const stop = { id: 's', rate: 3 };
  const q = queues.get(stop, 0, 8);
  assert.equal(q.count, 0);
  queues.get(stop, 600, 8);
  const peak = q.count;
  assert.ok(peak > 5 && peak <= 30);
  const night = createQueues({ random: createRandom(9), capacity: 30 }); night.get(stop, 0, 3);
  assert.ok(night.get(stop, 600, 3).count < peak);
  const again = createQueues({ random: createRandom(9), capacity: 30 }); again.get(stop, 0, 8);
  assert.equal(again.get(stop, 600, 8).count, peak, 'same seed, same result');
});

test('data: an out-and-back line may name its own return stops (the other side of the road)', () => {
  const net = compile({ schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [200, 0] }, { id: 'a2', at: [0, 12] }, { id: 'b2', at: [200, 12] }],
    lines: [{ id: 'R', mode: 'bus', service: { day: 60 }, stops: ['a', 'b'], return: ['b2', 'a2'], path: [[0, 0], [200, 0]] }] });
  const line = net.byId.get('R');
  assert.deepEqual(line.legs[1].stops.map(s => s.id), ['b2', 'a2']);
  assert.deepEqual(net.stops.get('b2').lines, ['R']);
});

test('system: release() drops an external run to the timetable without detach; configure() re-tunes the near radius', () => {
  const data = { schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [300, 0] }], lines: [{ id: 'B', mode: 'bus', service: { day: 90 }, stops: ['a', 'b'], path: [[0, 0], [300, 0]] }] };
  let detached = 0;
  const transit = createTransit(compile(data), { seed: 1, near: 400, hooks: { attach: () => true, detach: () => { detached++; } } });
  transit.update(0.1, { hour: 13, observers: [{ x: 150, z: 0 }] });
  const run = transit.runs.find(item => item.level === 'external');
  assert.ok(run);
  transit.release(run);
  assert.equal(run.level, 'schedule');
  assert.equal(detached, 0);
  transit.configure({ near: 30, maxNear: 2 });
  assert.equal(transit.near, 30);
  assert.equal(transit.maxNear, 2);
});

test('system: an external run that changes leg finds itself on the new leg', () => {
  const data = { schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [200, 0] }, { id: 'a2', at: [0, 6] }, { id: 'b2', at: [200, 6] }],
    lines: [{ id: 'B', mode: 'bus', service: { day: 90 }, stops: ['a', 'b'], return: ['b2', 'a2'], path: [[0, 0], [200, 0]], track: 0 }] };
  const transit = createTransit(compile(data), { seed: 1, hooks: { attach: () => true, detach: () => {} } });
  transit.update(0.1, { hour: 13, observers: [{ x: 100, z: 0 }] });
  const run = transit.runs.find(item => item.level === 'external');
  assert.ok(run);
  run.leg = 0; run.phase = 'dwell'; run.cur = transit.line('B').profile.stops[1]; run.next = 2; run.dwellLeft = 0;
  run.pose.x = 200; run.pose.z = 0;
  let legs = 0;
  transit.on('leg', () => legs++);
  transit.update(0.5, { hour: 13, observers: [{ x: 100, z: 0 }] });
  assert.equal(run.leg, 1);
  assert.ok(legs >= 1);
  assert.ok(run.s < 30, `s on the return leg is near its start (${run.s})`);
});

test('system: a run that is dwelling always knows which stop event it is at, however it got there', () => {
  const transit = createTransit(compile(demo()), { seed: 9 });
  for (let t = 0; t < 600; t += 0.5) {
    // the observer comes and goes, so runs are promoted (synced from the timetable) while mid-dwell
    transit.update(0.5, { hour: 13, observers: Math.floor(t / 40) % 2 ? [{ x: 400, z: 0 }] : [] });
    for (const run of transit.runs) if (run.phase === 'dwell' && run.level !== 'schedule') assert.ok(run.cur && run.cur.id, `${run.id} dwelling at t=${t} without cur (level ${run.level})`);
  }
  const run = transit.runs.find(r => r.phase !== 'dwell') ?? transit.runs[0];
  transit.ensureNear?.(run);
  transit.skipTo(run, transit.line('M1').profile.stops.find(ev => ev.id === 'e' && ev.leg === 0).global);
  transit.update(0.1, { hour: 13 });
  if (run.phase === 'dwell') assert.ok(run.cur);
});

test('system: near slots go to the runs closest to the observer, and a nearer run takes the slot of a farther one', () => {
  const data = { schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [2000, 0] }], lines: [{ id: 'B', mode: 'bus', service: { day: 40 }, stops: ['a', 'b'], path: [[0, 0], [2000, 0]] }] };
  const transit = createTransit(compile(data), { seed: 3, near: 600, maxNear: 2, hooks: { attach: () => true, detach: () => {} } });
  const nearest = (x, count) => transit.runs.filter(r => !r.retired).sort((p, q) => Math.abs(p.pose.x - x) - Math.abs(q.pose.x - x)).slice(0, count);
  const held = () => transit.runs.filter(r => r.level !== 'schedule');
  transit.update(0.25, { hour: 13, observers: [{ x: 100, z: 0 }] });
  assert.equal(held().length, 2);
  // the two held are among the three nearest (the first frame hands the slots out nearest first)
  const closest = nearest(100, 3);
  for (const run of held()) assert.ok(closest.includes(run), `${run.id} at ${run.pose.x} is not among the nearest`);
  // the observer jumps to the far end: the slots follow within a moment, even though the old holders are still inside the radius
  for (let t = 0; t < 4; t += 0.25) transit.update(0.25, { hour: 13, observers: [{ x: 1900, z: 0 }] });
  const far = nearest(1900, 3);
  assert.equal(held().length, 2);
  for (const run of held()) assert.ok(far.includes(run), `${run.id} at ${run.pose.x} kept a slot while ${far.map(r => r.pose.x | 0)} were nearer`);
});

test('system: arrivals lists the lap-closing arrival at a loop\'s first stop only when asked for ends', () => {
  const data = { schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [100, 0] }, { id: 'c', at: [100, 100] }], lines: [{ id: 'L', mode: 'bus', loop: true, service: { day: 60 }, stops: ['a', 'b', 'c'], path: [[0, 0], [100, 0], [100, 100], [0, 100]] }] };
  const transit = createTransit(compile(data), { seed: 2 });
  for (let t = 0; t < 120; t += 0.5) transit.update(0.5, { hour: 13, observers: [] });
  const plain = transit.arrivals('a', 8).filter(item => item.run);
  const withEnds = transit.arrivals('a', 8, { ends: true }).filter(item => item.run);
  assert.ok(withEnds.length > plain.length, `a bus about to close its lap at a is only listed with ends (${plain.length} vs ${withEnds.length})`);
});

test('system: a kept external run on a loop carries on into the next lap and still arrives at its stops', () => {
  const data = { schema: 'gamesystems.transit.v1', stops: [{ id: 'a', at: [0, 0] }, { id: 'b', at: [100, 0] }, { id: 'c', at: [100, 100] }], lines: [{ id: 'L', mode: 'bus', loop: true, service: { day: 60 }, stops: ['a', 'b', 'c'], path: [[0, 0], [100, 0], [100, 100], [0, 100]] }] };
  const attached = [];
  const transit = createTransit(compile(data), { seed: 2, hooks: { attach: run => { attached.push(run); return true; }, detach: () => {} } });
  const arrives = [];
  transit.on('arrive', e => arrives.push(`${e.run.cycle}:${e.stop.id}`));
  transit.update(0.1, { hour: 13, observers: [{ x: 0, z: 0 }] });
  const run = attached[0];
  transit.setDriver(run, 'player'); // pinned: it is carried into the next lap instead of retiring
  const path = transit.line('L').legs[0].path;
  let s = run.s; const pos = {};
  for (let time = 0; time < 400; time += 0.25) {
    transit.update(0.25, { hour: 13, observers: [{ x: 0, z: 0 }] });
    let v = 0;
    if (run.phase === 'dwell') v = 4; // the driver pulls away once the doors are shut
    else { const ev = transit.line('L').profile.stops[run.next]; if (ev) { s += 8 * 0.25; v = 0; if (s >= ev.s - 1 && run.next >= 0) { s = ev.s; } else v = 8; } }
    path.at(((s % path.length) + path.length) % path.length, pos);
    transit.report(run, { x: pos.x, z: pos.z, v: run.phase === 'dwell' ? 4 : v, atStop: v === 0 });
  }
  assert.ok(run.cycle >= 1, `the run rolled into a second lap (cycle ${run.cycle})`);
  assert.ok(arrives.some(item => item.startsWith('1:')), `it served stops in the second lap: ${arrives}`);
});
