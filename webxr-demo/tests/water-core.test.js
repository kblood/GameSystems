import test from 'node:test';
import assert from 'node:assert/strict';
import { createWaterWorld, WATER_BUDGETS } from '../../extensions/water/core.js';
import { gridHeight, bakeGrid, createShape } from '../../extensions/water/bathymetry.js';
import { createBuoyancy, createFlooding, boxPoints } from '../../extensions/water/buoyancy.js';
import { createSwimmer } from '../../extensions/water/swim.js';
import { SWIM_CLIPS, CLIMB_PHASES, CLIMB_EDGE } from '../../extensions/water/swim-clips.js';
import { restGeometry, fkPositions } from '../../extensions/humanoid/index.js';
import { terrainMesh } from '../../extensions/host/physics-shapes.js';
import { createHost } from '../../extensions/host/index.js';
import waterExtension, { capabilities } from '../../extensions/water/index.js';

const SEA = { id: 'sea', kind: 'sea', level: -2, shape: { type: 'rect', min: [-400, -400], max: [400, 400] }, bed: { type: 'flat', depth: 18 } };
const collect = () => { const events = []; return { events, emit: (name, data) => events.push([name, data]) }; };
const close = (a, b, eps, msg) => assert.ok(Math.abs(a - b) <= eps, `${msg ?? ''} ${a} vs ${b} (eps ${eps})`);

test('water: the queried surface is exactly the displaced rest surface the renderer draws', () => {
  const w = createWaterWorld({ seed: 5, wind: [11, -4], bodies: [SEA] });
  let worst = 0;
  for (let i = 0; i < 400; i++) {
    const x0 = Math.sin(i * 1.7) * 300, z0 = Math.cos(i * 2.3) * 300, t = 13 + i * 0.731;
    const p = w.displaced(x0, z0, t);
    worst = Math.max(worst, Math.abs(w.getSurfaceHeight(p[0], p[2], t) - p[1]));
  }
  assert.ok(worst < 1e-6, `inversion error ${worst}`);
});

test('water: deterministic for a seed and time, independent of the step size and of the tier', () => {
  const a = createWaterWorld({ seed: 9, bodies: [SEA] }), b = createWaterWorld({ seed: 9, bodies: [SEA] });
  a.setWind(8, 2); b.setWind(8, 2);
  for (let i = 0; i < 1200; i++) a.step(1 / 120);
  for (let i = 0; i < 10; i++) b.step(1);
  close(a.time, b.time, 1e-9);
  b.setQuality('minimal');
  for (const [x, z] of [[10, 4], [-120, 77], [250, -300]]) close(a.getSurfaceHeight(x, z), b.getSurfaceHeight(x, z), 1e-9, 'same surface');
  const c = createWaterWorld({ seed: 10, bodies: [SEA], wind: [8, 2] });
  c.settle();
  assert.notEqual(c.getSurfaceHeight(10, 4, 5), a.getSurfaceHeight(10, 4, 5), 'another seed, another sea');
});

test('water: wind builds the sea gradually, calm keeps a low swell, phases stay continuous when the wind turns', () => {
  const w = createWaterWorld({ seed: 2, bodies: [SEA] });
  const spread = () => { let lo = Infinity, hi = -Infinity; for (let i = 0; i < 300; i++) { const h = w.getSurfaceHeight(i * 2.6 - 390, i * 1.3 - 200); lo = Math.min(lo, h); hi = Math.max(hi, h); } return hi - lo; };
  const calm = spread();
  assert.ok(calm > 0.02 && calm < 0.5, `calm swell ${calm}`);
  w.setWind(13, 0);
  w.step(2);
  const early = spread();
  for (let i = 0; i < 120; i++) w.step(1);
  const storm = spread();
  assert.ok(early < storm * 0.6, `builds over time ${early} -> ${storm}`);
  assert.ok(storm > 1.5, `storm sea ${storm}`);
  const before = w.getSurfaceHeight(33, 44);
  w.setWind(0, 13);
  w.step(1 / 120);
  close(w.getSurfaceHeight(33, 44), before, 0.05, 'no jump when the wind turns');
});

test('water: bodies, kinds, density, depth, beds and currents', () => {
  const w = createWaterWorld({ seed: 1, bodies: [
    SEA,
    { id: 'canal', kind: 'river', style: 'canal', level: -2, shape: { type: 'rect', min: [500, 0], max: [600, 10] }, bed: { type: 'flat', depth: 3 }, flow: { velocity: [0.4, 0], profile: 'channel' }, priority: 1 },
    { id: 'pond', kind: 'lake', style: 'pond', level: 0.1, shape: { type: 'ellipse', center: [700, 0], radius: [10, 6] }, bed: { type: 'bowl', depth: 1.5 } },
    { id: 'pool', kind: 'pool', level: 0, shape: { type: 'rect', min: [800, 0], max: [820, 10] }, bed: { type: 'plane', origin: [800, 0], height: -1.2, slope: [-0.05, 0] } },
  ] });
  assert.deepEqual(w.bodyAt(0, 0), { id: 'sea', kind: 'sea', style: 'sea', density: 1025, level: -2, exposure: 1 });
  assert.equal(w.bodyAt(700, 0).density, 1000);
  assert.equal(w.bodyAt(1000, 1000), null);
  close(w.getDepth(0, 0), 18, 1e-9);
  close(w.getDepth(700, 0), 1.5, 1e-9, 'bowl centre');
  close(w.getDepth(709.99, 0), 0, 0.01, 'bowl rim');
  close(w.getBedHeight(810, 5), -1.7, 1e-9, 'pool floor slopes');
  assert.equal(w.getDepth(1000, 1000), 0);
  const centre = w.getFlow(550, 5), bank = w.getFlow(550, 9.8);
  close(centre[0], 0.6, 1e-6, 'channel peak 1.5 x mean');
  assert.ok(bank[0] < 0.05 && bank[0] >= 0, 'still at the banks');
  assert.deepEqual(w.getFlow(0, 0), [0, 0]);
  assert.ok(Number.isNaN(w.getSurfaceHeight(1000, 1000)));
  assert.ok(w.isUnderwater([0, -5, 0]) && !w.isUnderwater([0, 3, 0]) && !w.isUnderwater([0, -30, 0]));
  assert.throws(() => w.addBody({ kind: 'ocean', shape: SEA.shape }), /Unknown water kind/);
});

test('water: a grid bed agrees with the physics heightfield triangles exactly', () => {
  const heights = [[0, -1, -0.5], [-2, -3, -1], [0.2, -1.5, -0.25]];
  const { vertices, indices } = terrainMesh({ type: 'heightfield', heights, elementSize: 2 });
  for (let k = 0; k < 200; k++) {
    const x = (k * 0.37) % 4, z = (k * 0.71) % 4;
    let found = false;
    for (let i = 0; i < indices.length; i += 3) {
      const [a, b, c] = [0, 1, 2].map(j => vertices.slice(indices[i + j] * 3, indices[i + j] * 3 + 3));
      const d = (b[2] - c[2]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[2] - c[2]);
      const l1 = ((b[2] - c[2]) * (x - c[0]) + (c[0] - b[0]) * (z - c[2])) / d;
      const l2 = ((c[2] - a[2]) * (x - c[0]) + (a[0] - c[0]) * (z - c[2])) / d;
      const l3 = 1 - l1 - l2;
      if (l1 < -1e-9 || l2 < -1e-9 || l3 < -1e-9) continue;
      close(gridHeight(heights, [0, 0], 2, x, z), l1 * a[1] + l2 * b[1] + l3 * c[1], 1e-9, `at ${x},${z}`);
      found = true;
      break;
    }
    assert.ok(found);
  }
  const shape = createShape({ type: 'ellipse', center: [0, 0], radius: [4, 3] });
  assert.ok(shape.contains(3.9, 0) && !shape.contains(4.1, 0));
  const w = createWaterWorld({ bodies: [{ id: 'p', level: 0, shape: { type: 'ellipse', center: [0, 0], radius: [4, 3] }, bed: { type: 'bowl', depth: 1 } }] });
  const baked = bakeGrid(w.body('p').bed, [-4, -3], 1, 9, 7);
  close(baked[3][4], -1, 1e-9, 'baked centre');
});

test('water: sampleSurface is batched, matches single queries and flags dry points with NaN', () => {
  const w = createWaterWorld({ seed: 4, wind: [6, 6], bodies: [SEA] });
  const xz = new Float32Array([0, 0, 12.5, -3, 900, 900, -40, 60]);
  const out = new Float32Array(16);
  assert.equal(w.sampleSurface(xz, 7.5, out), 3);
  close(out[0], w.getSurfaceHeight(0, 0, 7.5), 1e-5);
  const n = w.getSurfaceNormal(12.5, -3, 7.5);
  close(out[5], n[0], 1e-5); close(out[6], n[1], 1e-5); close(out[7], n[2], 1e-5);
  assert.ok(Number.isNaN(out[8]) && out[10] === 1);
});

test('water: shelter zones calm a harbour smoothly; shallow water damps waves towards the shore', () => {
  const w = createWaterWorld({ seed: 3, wind: [12, 0], bodies: [{ ...SEA, bed: { type: 'plane', origin: [0, 0], height: -2.5, slope: [-0.02, 0] } }],
    shelter: [{ shape: { type: 'rect', min: [-400, 100], max: [-100, 400] }, factor: 0.2, feather: 30 }] });
  close(w.modulation(-250, 250), 0.2 * w.modulation(-250, -250) / (w.modulation(-250, -250) ? 1 : 1), 0.05, 'sheltered');
  assert.ok(w.modulation(-115, 250) > w.modulation(-250, 250), 'feathered edge');
  assert.ok(w.modulation(20, -200) < w.modulation(300, -200), 'shallower: smaller waves');
});

test('water: shelter murk feathers in; obstacles become edges; bad obstacles throw', () => {
  const w = createWaterWorld({ seed: 3, bodies: [SEA],
    shelter: [{ shape: { type: 'rect', min: [-400, 100], max: [-100, 400] }, factor: 0.2, feather: 30, murk: 0.6 }],
    obstacles: [{ type: 'segment', a: [0, 0], b: [10, 0] }, { type: 'circle', center: [5, 5], radius: 1.5 },
      { type: 'rect', min: [20, 20], max: [24, 30] }] });
  close(w.murk(-250, 250), 0.6, 1e-9, 'deep inside');
  assert.equal(w.murk(-250, -250), 0, 'outside');
  const edge = w.murk(-110, 250);
  assert.ok(edge > 0 && edge < 0.6, 'feathered edge');
  assert.equal(w.edges.length, 1 + 1 + 4);
  assert.deepEqual([...w.edges[0]], [0, 0, 10, 0, 0]);
  assert.deepEqual([...w.edges[1]], [5, 5, 5, 5, 1.5]);
  assert.ok(Object.isFrozen(w.edges) && Object.isFrozen(w.edges[2]));
  assert.equal(createWaterWorld({ bodies: [SEA] }).murk(0, 0), 0, 'no shelter: no murk');
  assert.throws(() => createWaterWorld({ bodies: [SEA], obstacles: [{ type: 'blob' }] }), /obstacle/);
  assert.throws(() => createWaterWorld({ bodies: [SEA], obstacles: [{ type: 'circle', center: [0, 0], radius: -1 }] }));
});

test('water: disturbances live for their life and survive capture / restore', () => {
  const w = createWaterWorld({ seed: 1, wind: [5, 0], bodies: [SEA] });
  assert.equal(w.disturb({ x: 1000, z: 0 }), null, 'no water there');
  const id = w.disturb({ x: 3, z: 4, radius: 2, strength: 1, velocity: [1, 0] });
  assert.equal(w.disturbances.length, 1);
  w.step(1);
  const saved = JSON.parse(JSON.stringify(w.capture()));
  w.step(5);
  assert.equal(w.disturbances.length, 0);
  w.restore(saved);
  assert.equal(w.disturbances[0].id, id);
  close(w.time, 1, 1e-12);
  const h = w.getSurfaceHeight(5, 5);
  const fresh = createWaterWorld({ seed: 1, wind: [5, 0], bodies: [SEA] });
  fresh.restore(saved);
  close(fresh.getSurfaceHeight(5, 5), h, 1e-12, 'restored sea state');
  assert.throws(() => w.restore({ schema: 'nope' }), /Invalid water state/);
});

// A minimal rigid-body integrator on the host physics contract, for buoyancy tests.
function fakePhysics(mass, inertia) {
  const bodies = new Map();
  return {
    bodies,
    add(position) { const h = { p: [...position], q: [0, 0, 0, 1], v: [0, 0, 0], w: [0, 0, 0], f: [0, 0, 0], t: [0, 0, 0] }; bodies.set(h, true); return h; },
    pose(h, out = { position: [0, 0, 0], quaternion: [0, 0, 0, 1] }) { out.position = [...h.p]; out.quaternion = [...h.q]; return out; },
    velocity(h, out = { linear: [0, 0, 0], angular: [0, 0, 0] }) { out.linear = [...h.v]; out.angular = [...h.w]; return out; },
    applyForce(h, f) { for (let i = 0; i < 3; i++) h.f[i] += f[i]; },
    applyTorque(h, t) { for (let i = 0; i < 3; i++) h.t[i] += t[i]; },
    step(dt) {
      for (const h of bodies.keys()) {
        h.v[1] -= 9.81 * dt;
        for (let i = 0; i < 3; i++) { h.v[i] += h.f[i] / mass * dt; h.w[i] += h.t[i] / inertia * dt; h.p[i] += h.v[i] * dt; h.f[i] = 0; h.t[i] = 0; }
      }
    },
  };
}

test('buoyancy: a half-density box floats half submerged; drag settles it; enter fires a splash', () => {
  const { events, emit } = collect();
  const w = createWaterWorld({ seed: 1, bodies: [{ ...SEA, exposure: 0, shape: { type: 'rect', min: [-50, -50], max: [50, 50] } }], emit });
  w.setWind(0, 0); w.settle();
  const size = [1, 1, 1], volume = 1, density = 500;
  const phys = fakePhysics(volume * density, 100);
  const buoy = createBuoyancy(w, phys);
  const h = phys.add([0, 1, 0]);
  const points = boxPoints([0.5, 0.5, 0.5], [3, 4, 3]);
  for (let i = 0; i < 120 * 20; i++) {
    buoy.applyPoints(h, points, { volumePerPoint: volume / points.length, id: 'crate', mass: volume * density });
    phys.step(1 / 120);
    w.step(1 / 120);
  }
  const draft = (w.getSurfaceHeight(0, 0) - (h.p[1] - size[1] / 2));
  close(draft, 0.5, 0.08, 'half submerged');
  close(h.v[1], 0, 0.05, 'settled');
  assert.ok(events.some(([n]) => n === 'water:enter'), 'water:enter');
  assert.ok(w.disturbances.length === 0 || w.disturbances.some(d => d.kind === 'splash'));
});

test('flooding: a car floats, floods through its inlets, sinks; the intake event is the stall hook', () => {
  const { events, emit } = collect();
  const flood = createFlooding({ id: 'car-1', airVolume: 3.4, solidVolume: 0.35, fillS: 20, emit });
  close(flood.volume, 3.75, 1e-9);
  let t = 0;
  while (flood.flooded < 0.99 && t < 120) { flood.step(0.5, { inlet: 0.5, intake: t > 5 ? 0.2 : 0 }); t += 0.5; }
  assert.ok(t > 15 && t < 60, `floods in ${t} s`);
  close(flood.volume, 0.35, 0.05);
  assert.deepEqual(events.map(([n]) => n), ['water:flooding', 'water:intake', 'water:flooded']);
  // 1400 kg: 3.75 m^3 of buoyant volume floats it, 0.35 m^3 does not.
  assert.ok(3.75 * 1000 > 1400 && 0.35 * 1000 < 1400);
});

test('swimmer: wade, swim, dive spends breath, surfacing recovers it, drowning ticks, soaking reports', () => {
  const { events, emit } = collect();
  const s = createSwimmer({ id: 'p', emit, breathS: 10, recoverS: 2 });
  const run = (seconds, args) => { let st; for (let i = 0; i < seconds * 60; i++) st = s.step(1 / 60, args); return st; };
  let st = run(0.5, { feet: [0, 0, 0], surface: NaN });
  assert.equal(st.mode, 'dry');
  st = run(0.5, { feet: [0, -0.6, 0], surface: 0, bed: -0.6 });
  assert.equal(st.mode, 'wading');
  assert.ok(st.speedScale < 0.8 && st.speedScale > 0.5, `wade speed ${st.speedScale}`);
  st = run(0.5, { feet: [0, -1.4, 0], surface: 0, bed: -3 });
  assert.equal(st.mode, 'swimming');
  assert.ok(Number.isFinite(st.targetFeetY) && st.animation === 'tread');
  st = run(1, { feet: [0, -1.4, 0], surface: 0, bed: -3, input: { moving: true } });
  assert.equal(st.animation, 'swim');
  st = run(3, { feet: [0, -2.5, 0], surface: 0, bed: -3, input: { dive: true } });
  assert.equal(st.mode, 'diving');
  assert.ok(st.breath < 0.75 && st.breath > 0.6, `breath ${st.breath}`);
  st = run(1, { feet: [0, -1.4, 0], surface: 0, bed: -3 });
  assert.equal(st.mode, 'swimming');
  st = run(14, { feet: [0, -2.8, 0], surface: 0, bed: -3 });
  assert.equal(st.mode, 'drowning');
  const names = events.map(([n]) => n);
  for (const name of ['water:enter', 'swim:start', 'swim:dive', 'swim:surface', 'swim:breath-low', 'swim:drowning', 'water:soaked']) {
    assert.ok(names.includes(name), `${name} in ${[...new Set(names)]}`);
  }
  assert.equal(s.state.soaked.head, 1);
});

test('swim clips: every joint is a unit quaternion, loops are seamless, the haul-out is a one-shot on CLIMB_PHASES', () => {
  const ctx = { rig: null, speedScale: 1 };
  for (const clip of Object.values(SWIM_CLIPS)) {
    const T = clip.timing(ctx).duration;
    for (const t of [0, T * 0.3, T * 0.71]) {
      const pose = clip.sample(t, ctx);
      assert.equal(pose.root.length, 3);
      for (const [name, q] of Object.entries(pose.joints)) {
        assert.ok(q.every(Number.isFinite), `${clip.name}.${name}`);
        close(Math.hypot(...q), 1, 1e-6, `${clip.name}.${name} unit`);
      }
    }
    if (clip.loop === false) continue;
    const a = clip.sample(0, ctx), b = clip.sample(T, ctx);
    for (const name of Object.keys(a.joints)) a.joints[name].forEach((v, i) => close(Math.abs(v), Math.abs(b.joints[name][i]), 1e-6, `${clip.name} loop ${name}`));
  }
  const { reach, press, knee, stand } = CLIMB_PHASES;
  assert.equal(SWIM_CLIPS.climb.loop, false);
  close(SWIM_CLIPS.climb.timing(ctx).duration, reach + press + knee + stand, 1e-9, 'climb duration is its phases');
  assert.ok(SWIM_CLIPS.ladder.loop !== false);
  // on a rig, the wrists sit on the edge from the end of the reach to the end of the press while the body rises between
  // CLIMB_EDGE's heights (the game moves it so), and hang straight down at the end
  const side = {
    hips: [0, 0.98, 0], spine: [0, 1.08, 0], chest: [0, 1.22, 0], upperChest: [0, 1.34, 0], neck: [0, 1.5, 0], head: [0, 1.6, 0.02],
    leftShoulder: [0.03, 1.43, 0], leftUpperArm: [0.17, 1.42, -0.02], leftLowerArm: [0.375, 1.215, -0.02], leftHand: [0.559, 1.031, -0.02],
    leftMiddleProximal: [0.6, 0.98, -0.02], leftUpperLeg: [0.09, 0.93, 0], leftLowerLeg: [0.09, 0.5, 0], leftFoot: [0.09, 0.08, 0],
    leftToes: [0.09, 0.02, 0.14],
  };
  const heads = {};
  for (const [k, v] of Object.entries(side)) { heads[k] = v; if (k.startsWith('left')) heads[`right${k.slice(4)}`] = [-v[0], v[1], v[2]]; }
  const rigged = { rig: restGeometry(heads), speedScale: 1 };
  for (let i = 0; i <= 6; i++) {
    const t = reach + (press * i) / 6;
    const edge = CLIMB_EDGE.reach + (CLIMB_EDGE.press - CLIMB_EDGE.reach) * (i / 6);
    const P = fkPositions(heads, SWIM_CLIPS.climb.sample(t, rigged));
    for (const hand of ['leftHand', 'rightHand']) {
      close(P[hand][2], CLIMB_EDGE.forward, 0.04, `${hand} on the edge (forward) at ${t.toFixed(2)} s`);
      close(P[hand][1], edge + 0.05, 0.04, `${hand} on the edge (height) at ${t.toFixed(2)} s`);
    }
  }
  const end = fkPositions(heads, SWIM_CLIPS.climb.sample(reach + press + knee + stand, rigged));
  assert.ok(end.leftHand[1] < end.leftLowerArm[1] && end.leftLowerArm[1] < end.leftUpperArm[1], 'arms down when standing');
});

test('water: budgets per tier and the host extension with capabilities', async () => {
  assert.equal(WATER_BUDGETS.minimal.splashes, 0);
  assert.ok(WATER_BUDGETS.low.splashes === 0 && WATER_BUDGETS.low.wakes > 0, 'droplets from mid, rings from low');
  assert.ok(WATER_BUDGETS.high.caustics === 1 && WATER_BUDGETS.low.caustics === 0);
  assert.ok(capabilities.sampleSurface && capabilities.buoyancyPoints && capabilities.tierIndependentSurface);
  const host = createHost({ quality: 1 });
  const seen = [];
  host.on('water:enter', e => seen.push(e));
  const water = await host.load(waterExtension, { bodies: [SEA], wind: [4, 0] });
  assert.equal(host.tier('water'), 'low');
  assert.equal(water.quality, 'low');
  host.update(0.5);
  close(water.time, 0.5, 1e-12);
  water.emit('water:enter', { id: 'x' });
  assert.equal(seen.length, 1, 'events reach the host bus');
  host.setQuality(3);
  assert.equal(water.quality, 'high');
  host.dispose();
});
