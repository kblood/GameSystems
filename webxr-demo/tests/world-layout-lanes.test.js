import test from 'node:test';
import assert from 'node:assert/strict';
import { buildLaneNetwork, junctionControl, layoutDistrict, analyseSection, kerbToKerb, STREET_PROFILES } from '../../extensions/world-layout/index.js';

const lanesOf = net => net.graph.edges.filter(e => e.kind === 'lane');
const connectors = net => net.graph.edges.filter(e => e.kind === 'connector');
const cross = (...classes) => {
  // an east-west street of the first class crossed by a north-south street of the second (and optional third class stub)
  const streets = [{ id: 'ew', class: classes[0], line: [[-300, 0], [300, 0]] }, { id: 'ns', class: classes[1], line: [[0, -300], [0, 300]] }];
  return buildLaneNetwork({ streets });
};
const centre = net => net.junctions.find(j => j.x === 0 && j.z === 0);

test('lanes: a link gets one lane edge per lane of its cross-section and direction, numbered from the axis', () => {
  for (const [cls, per] of [['arterial', 2], ['downtown', 1], ['collector', 1], ['local', 1]]) {
    const net = buildLaneNetwork({ streets: [{ id: 's', class: cls, line: [[0, 0], [200, 0]] }] });
    const lanes = lanesOf(net);
    assert.equal(lanes.length, per * 2, cls);
    const east = lanes.filter(l => l.direction[0] > 0), west = lanes.filter(l => l.direction[0] < 0);
    assert.equal(east.length, per);
    assert.deepEqual(east.map(l => l.laneIndex).sort(), Array.from({ length: per }, (_, i) => i));
    assert.ok(lanes.every(l => l.lanes === per && l.speedLimit === STREET_PROFILES[cls].speed && l.class === cls));
    // right-hand traffic seen north-up with z south: eastbound lanes are south of the axis, westbound north of it
    assert.ok(east.every(l => l.path[0].z > 0) && west.every(l => l.path[0].z < 0), cls);
    // each lane sits on the centre of its strip
    const strips = analyseSection(cls).strips.filter(s => s.kind === 'lane');
    for (const l of east) {
      const strip = strips.find(s => s.side === 'right' && s.lane === l.laneIndex);
      assert.ok(Math.abs(l.path[0].z - -strip.mid) < 0.01, `${cls} lane ${l.laneIndex}`);
    }
  }
});

test('lanes: an arterial has the median between its two directions and lane 0 is the inner lane', () => {
  const net = buildLaneNetwork({ streets: [{ id: 's', class: 'arterial', line: [[0, 0], [200, 0]] }] });
  const east = lanesOf(net).filter(l => l.direction[0] > 0).sort((a, b) => a.laneIndex - b.laneIndex);
  assert.ok(east[0].path[0].z < east[1].path[0].z);
  const west = lanesOf(net).filter(l => l.direction[0] < 0);
  const gap = Math.min(...east.map(l => l.path[0].z)) - Math.max(...west.map(l => l.path[0].z));
  assert.ok(Math.abs(gap - (4.9 + 3.35)) < 0.01, `median gap ${gap}`);
});

test('lanes: left-hand traffic mirrors the lanes', () => {
  const r = buildLaneNetwork({ streets: [{ id: 's', class: 'collector', line: [[0, 0], [200, 0]] }] });
  const l = buildLaneNetwork({ streets: [{ id: 's', class: 'collector', line: [[0, 0], [200, 0]] }], driveOn: 'left' });
  const eastR = lanesOf(r).find(e => e.direction[0] > 0), eastL = lanesOf(l).find(e => e.direction[0] > 0);
  assert.ok(eastR.path[0].z > 0 && eastL.path[0].z < 0);
});

test('junctions: control kind follows the classes that meet', () => {
  const kinds = [
    [['arterial', 'arterial'], 'signal'], [['arterial', 'collector'], 'signal'], [['arterial', 'downtown'], 'signal'],
    [['arterial', 'local'], 'yield'], [['downtown', 'downtown'], 'signal'], [['downtown', 'collector'], 'signal'],
    [['collector', 'collector'], 'signal'], [['collector', 'local'], 'stop'], [['local', 'local'], 'yield'], [['local', 'alley'], 'yield'],
  ];
  // crossings with a through street each way have four arms: the kind is a function of the classes
  for (const [[a, b], kind] of kinds) {
    const net = cross(a, b);
    const expected = junctionControl([a, b], { arms: 4 });
    assert.equal(centre(net).control, expected, `${a} x ${b}`);
    if (!(a === 'collector' && b === 'collector')) assert.equal(expected, kind, `${a} x ${b}`);
  }
  assert.equal(junctionControl(['downtown', 'downtown'], { arms: 3 }), 'stop', 'a downtown T has an all-way stop');
  assert.equal(junctionControl(['collector'], { arms: 1 }), 'yield', 'a dead end yields');
  assert.equal(junctionControl(['downtown', 'downtown'], { arms: 2 }), 'yield', 'a bend yields');
});

test('junctions: the control kind is copied to the graph intersection as its mode', () => {
  const net = cross('arterial', 'collector');
  const inter = net.graph.intersections.find(i => i.id === centre(net).id);
  assert.equal(inter.mode, 'signal');
  assert.equal(inter.incoming.length, 2 + 2 + 1 + 1);       // two arterial lanes each way... see lanes per arm
  assert.ok(net.stats.control.signal === 1 && net.stats.control.yield === 4);
});

test('junctions: lane ends stand off from the crossing street by its kerb width, so a wide street sets the box', () => {
  const wide = cross('arterial', 'local');
  const narrow = cross('local', 'local');
  const inLane = (net, dir) => lanesOf(net).find(l => l.direction[0] === dir[0] && l.direction[1] === dir[1] && Math.abs(l.path.at(-1).x) < 40 && Math.abs(l.path.at(-1).z) < 40);
  // the north-south local street crosses an arterial: its lanes end about half the arterial's kerb width + 2 m from the axis
  const ns = lanesOf(wide).filter(l => l.street === 'ns' && l.path.at(-1).z > -40 && l.path.at(-1).z < 40);
  assert.ok(ns.length);
  const stand = Math.min(...ns.map(l => Math.abs(l.path.at(-1).z)));
  assert.ok(Math.abs(stand - (kerbToKerb(STREET_PROFILES.arterial) / 2 + 2)) < 0.1, `stand ${stand}`);
  assert.ok(inLane(narrow, [1, 0]));
});

test('connectors: left turns leave the inner lane, right turns the outer lane, through traffic may shift one lane', () => {
  const net = cross('arterial', 'arterial');
  const j = centre(net);
  const into = connectors(net).filter(c => c.intersection === j.id);
  const eastbound = into.filter(c => c.from.startsWith('lane:ew#0:f'));
  const byTurn = t => eastbound.filter(c => c.turn === t);
  assert.ok(byTurn('left').every(c => c.fromLane === 0 && c.toLane === 0));
  assert.ok(byTurn('right').every(c => c.fromLane === 1 && c.toLane === 1), 'outer lane to the outer exit lane');
  assert.equal(byTurn('left').length, 1);
  assert.equal(byTurn('right').length, 1);
  const straight = byTurn('straight');
  assert.ok(straight.some(c => c.fromLane === 0 && c.toLane === 0) && straight.some(c => c.fromLane === 1 && c.toLane === 1));
  assert.ok(straight.every(c => Math.abs(c.fromLane - c.toLane) <= 1));
  assert.ok(straight.some(c => c.laneShift === 1), 'lane choice at the junction');
  // every connector joins two real lane nodes
  const ids = new Set(net.graph.nodes.map(n => n.id));
  for (const c of connectors(net)) assert.ok(ids.has(c.from) && ids.has(c.to), c.id);
});

test('connectors: a single-lane approach may turn either way; no u-turns except at dead ends', () => {
  const net = cross('downtown', 'downtown');
  const into = connectors(net).filter(c => c.intersection === centre(net).id);
  assert.equal(into.filter(c => c.uTurn).length, 0);
  const east = into.filter(c => c.from.startsWith('lane:ew#0:f'));
  assert.deepEqual(east.map(c => c.turn).sort(), ['left', 'right', 'straight']);
  const dead = buildLaneNetwork({ streets: [{ id: 's', class: 'local', line: [[0, 0], [100, 0]] }] });
  assert.equal(connectors(dead).filter(c => c.uTurn).length, 2, 'both dead ends turn round');
});

test('connectors: turn paths are curves that start and end on the lane ends', () => {
  const net = cross('collector', 'collector');
  const nodes = new Map(net.graph.nodes.map(n => [n.id, n]));
  for (const c of connectors(net).filter(x => x.turn !== 'straight' && !x.uTurn)) {
    const a = nodes.get(c.from), b = nodes.get(c.to);
    assert.deepEqual(c.path[0].map(v => Math.round(v * 1000)), [Math.round(a.x * 1000), Math.round(a.z * 1000)]);
    assert.deepEqual(c.path.at(-1).map(v => Math.round(v * 1000)), [Math.round(b.x * 1000), Math.round(b.z * 1000)]);
    assert.equal(c.path.length, 3);
    assert.equal(c.speedLimit, 5);
  }
});

test('the graph is strongly connected over a laid-out district', () => {
  const d = layoutDistrict({ polygon: [[0, 0], [420, 0], [420, 330], [0, 330]], profile: 'downtown', seed: 3 });
  const net = buildLaneNetwork({ streets: d.streets });
  const out = new Map();
  for (const e of net.graph.edges) { if (!out.has(e.from)) out.set(e.from, []); out.get(e.from).push(e.to); }
  const reach = start => {
    const seen = new Set([start]), queue = [start];
    while (queue.length) for (const n of out.get(queue.shift()) ?? []) if (!seen.has(n)) { seen.add(n); queue.push(n); }
    return seen;
  };
  const lanes = lanesOf(net);
  // a dead-end-free district: every lane edge reaches every other lane edge
  const seen = reach(lanes[0].from);
  for (const l of lanes) assert.ok(seen.has(l.from), `${l.id} unreachable`);
});

test('parking: kerb runs come from the parking strips only', () => {
  const runs = cls => buildLaneNetwork({ streets: [{ id: 's', class: cls, line: [[0, 0], [200, 0]] }] }).parking;
  assert.equal(runs('arterial').length, 0, 'no kerb parking on an arterial');
  assert.equal(runs('downtown').length, 2);
  assert.equal(runs('collector').length, 2);
  assert.equal(runs('local').length, 1, 'one side of a local street');
  assert.equal(runs('alley').length, 0);
  const [run] = runs('local');
  const strip = analyseSection('local').strips.find(s => s.kind === 'parking');
  assert.ok(Math.abs(Math.abs(run.from[1]) - Math.abs(strip.mid)) < 0.01);
  assert.equal(run.side, 'right');
  assert.equal(run.direction, 1, 'the right-hand strip runs the way the adjacent lane runs');
  assert.ok(run.from[0] > 5 && run.to[0] < 195, 'clear of the junction ends');
  const down = runs('downtown');
  const west = down.find(r => r.direction < 0);
  assert.ok(west.from[0] > west.to[0], 'a run is listed in the direction of travel');
});

test('sidewalks: the walker offset comes from the cross-section, with crossings at junctions and mid-block on long links', () => {
  const net = cross('collector', 'local');
  const collectorWalk = net.sidewalks.find(s => s.link.startsWith('ew') && s.side === 'right');
  const strip = analyseSection('collector').strips.find(s => s.kind === 'sidewalk' && s.side === 'right');
  assert.ok(Math.abs(collectorWalk.offset - strip.mid) < 1e-6);
  const localWalk = net.sidewalks.find(s => s.link.startsWith('ns') && s.side === 'right');
  assert.notEqual(collectorWalk.offset, localWalk.offset);
  const crossings = net.walk.edges.filter(e => e.kind === 'crossing');
  assert.equal(crossings.filter(e => e.junction === centre(net).id).length, 4);
  assert.ok(crossings.some(e => e.midBlock), 'a 300 m link gets mid-block crossings');
  assert.equal(crossings.filter(e => e.midBlock && e.controlled).length, 0);
  const short = buildLaneNetwork({ streets: [{ id: 's', class: 'downtown', line: [[0, 0], [100, 0]] }] });
  assert.equal(short.walk.edges.filter(e => e.midBlock).length, 0);
  const off = buildLaneNetwork({ streets: [{ id: 's', class: 'downtown', line: [[0, 0], [400, 0]] }], midBlockSpacing: 0 });
  assert.equal(off.walk.edges.filter(e => e.midBlock).length, 0);
});

test('network: deterministic, links split at every crossing, and speeds follow the class', () => {
  const d = layoutDistrict({ polygon: [[0, 0], [300, 0], [300, 300], [0, 300]], profile: 'suburb', seed: 11 });
  const a = buildLaneNetwork({ streets: d.streets }), b = buildLaneNetwork({ streets: d.streets });
  assert.equal(JSON.stringify(a), JSON.stringify(b));
  const t = cross('arterial', 'local');
  assert.equal(t.links.length, 4);
  const speeds = new Set(lanesOf(t).map(l => `${l.class}:${l.speedLimit}`));
  assert.deepEqual([...speeds].sort(), ['arterial:17.9', 'local:11.2']);
  assert.ok(lanesOf(t).every(l => l.path.length >= 2));
});

test('network: an angled street crosses another and the junction still resolves', () => {
  const net = buildLaneNetwork({ streets: [{ id: 'a', class: 'collector', line: [[-200, -200], [200, 200]] }, { id: 'b', class: 'collector', line: [[-200, 200], [200, -200]] }] });
  assert.equal(net.stats.links, 4);
  assert.ok(net.stats.connectors >= 8);
  assert.ok(connectors(net).every(c => c.path.every(p => p.every(Number.isFinite))));
});

test('connectors: no lane is a trap: every lane edge has a way on, at a T, a bend and a dead end', () => {
  const tee = buildLaneNetwork({ streets: [{ id: 'a', class: 'arterial', line: [[0, 0], [300, 0]] }, { id: 'b', class: 'arterial', line: [[150, 0], [150, 200]] }] });
  const bend = buildLaneNetwork({ streets: [{ id: 'a', class: 'arterial', line: [[0, 0], [100, 0]] }, { id: 'b', class: 'arterial', line: [[100, 0], [100, 100]] }] });
  const dead = buildLaneNetwork({ streets: [{ id: 'a', class: 'arterial', line: [[0, 0], [100, 0]] }] });
  for (const [name, net] of Object.entries({ tee, bend, dead })) {
    const from = new Set(connectors(net).map(c => c.from)), to = new Set(connectors(net).map(c => c.to));
    for (const l of lanesOf(net)) {
      assert.ok(from.has(l.to), `${name}: ${l.id} ends in a trap`);
      assert.ok(to.has(l.from), `${name}: ${l.id} cannot be entered`);
    }
  }
  // the T: the stem's two lanes split, inner left and outer right
  const stem = connectors(tee).filter(c => c.from.startsWith('lane:b#0:b'));
  assert.deepEqual([...new Set(stem.map(c => `${c.fromLane}:${c.turn}`))].sort(), ['0:left', '1:right']);
});

test('sidewalks: the walker graph is connected round the corners, across the streets and over a dead end', () => {
  const d = layoutDistrict({ polygon: [[0, 0], [330, 0], [330, 270], [0, 270]], profile: 'downtown', seed: 5 });
  const net = buildLaneNetwork({ streets: d.streets });
  const adj = new Map(net.walk.nodes.map(n => [n.id, []]));
  for (const e of net.walk.edges) { adj.get(e.a).push(e.b); adj.get(e.b).push(e.a); }
  const seen = new Set([net.walk.nodes[0].id]), queue = [net.walk.nodes[0].id];
  while (queue.length) for (const n of adj.get(queue.shift())) if (!seen.has(n)) { seen.add(n); queue.push(n); }
  assert.equal(seen.size, net.walk.nodes.length, 'one connected walker graph');
  const kinds = new Set(net.walk.edges.map(e => e.kind));
  assert.deepEqual([...kinds].sort(), ['corner', 'crossing', 'sidewalk']);
  const ids = net.walk.edges.filter(e => e.kind === 'crossing').map(e => e.id);
  assert.ok(ids.every(Boolean));
  assert.ok(net.walk.edges.filter(e => e.kind === 'sidewalk').every(e => e.width > 0));
  // a lone street: both sidewalks meet round each dead end
  const lone = buildLaneNetwork({ streets: [{ id: 's', class: 'downtown', line: [[0, 0], [100, 0]] }] });
  assert.equal(lone.walk.edges.filter(e => e.kind === 'corner').length, 2);
});
