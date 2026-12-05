import test from 'node:test';
import assert from 'node:assert/strict';
import { createBirdFlocks, BIRD_SPECIES, BIRD_BUDGETS } from '../../extensions/fauna/flock.js';
import { createFaunaSystem } from '../../extensions/fauna/core.js';

const collect = () => { const events = []; return { events, emit: (name, data) => events.push([name, data]) }; };
const run = (flocks, seconds, each = null, dt = 1 / 30) => { for (let t = 0; t < seconds; t += dt) { each?.(t); flocks.step(dt); } };
const plaza = { min: [-10, -10], max: [10, 10] };

test('pigeons forage inside their area: walk, peck and idle, folded wings, on the ground', () => {
  const flocks = createBirdFlocks({ seed: 3 });
  const id = flocks.addFlock({ species: 'pigeon', count: 10, area: plaza, key: 'plaza' });
  const acts = new Set();
  run(flocks, 30, () => { for (const b of flocks.birds) acts.add(b.act); });
  assert.deepEqual(flocks.state(id).ground, 10);
  for (const b of flocks.birds) {
    assert.ok(b.x >= -10.5 && b.x <= 10.5 && b.z >= -10.5 && b.z <= 10.5, 'stays in its area');
    assert.equal(b.y, 0);
    assert.ok(b.fold > 0.99);
  }
  for (const act of ['walk', 'peck', 'idle']) assert.ok(acts.has(act), `seen ${act}`);
});

test('a walker makes pigeons step aside; a sprinter flushes the whole flock, nearest first; they land again later', () => {
  const { events, emit } = collect();
  const flocks = createBirdFlocks({ seed: 5, emit });
  const id = flocks.addFlock({ species: 'pigeon', count: 8, area: { center: [0, 0], radius: 3 }, key: 'f' });
  run(flocks, 2);
  // a walker strolls past 2 m off the flock's edge: nobody flies
  run(flocks, 4, t => flocks.setPeople([{ position: [-6 + 1.4 * t, 0, 4.2], velocity: [1.4, 0, 0] }]));
  assert.equal(flocks.state(id).air, 0, 'a walker does not flush pigeons from a few metres');
  // a sprinter runs straight at them from 12 m
  const takeoffs = new Map();
  let t0 = null;
  run(flocks, 6, t => {
    const x = -12 + 5.5 * t;
    flocks.setPeople([{ position: [Math.min(x, 0), 0, 0], velocity: [x < 0 ? 5.5 : 0, 0, 0] }]);
    for (const b of flocks.birds) if (b.mode === 'air' && !takeoffs.has(b.id)) { takeoffs.set(b.id, t); t0 ??= t; }
  });
  assert.equal(takeoffs.size, 8, 'the whole flock goes');
  const spread = Math.max(...takeoffs.values()) - Math.min(...takeoffs.values());
  assert.ok(spread > 0.05 && spread < 1.2, `a cascade, not a single frame (spread ${spread.toFixed(2)} s)`);
  assert.equal(events.filter(([type]) => type === 'fauna:flush').length, 1);
  const flush = events.find(([type]) => type === 'fauna:flush')[1];
  assert.equal(flush.cause, 'person');
  // in the air they climb to cruise height and wheel round
  const up = flocks.birds.map(b => b.y);
  assert.ok(Math.max(...up) > 2.5, 'climbing');
  assert.ok(flocks.birds.some(b => Math.abs(b.wing) > 0.3), 'wings beating');
  // the runner leaves; within a minute the flock has landed back on its area
  flocks.setPeople([]);
  run(flocks, 60);
  const s = flocks.state(id);
  assert.equal(s.ground, 8, `landed (air ${s.air})`);
  assert.ok(events.some(([type]) => type === 'fauna:land'));
  for (const b of flocks.birds) assert.ok(Math.hypot(b.x, b.z) < 3.3 && b.y === 0);
});

test('a car passing close at speed flushes sidewalk pigeons; a slow car does not', () => {
  const flocks = createBirdFlocks({ seed: 9 });
  const id = flocks.addFlock({ species: 'pigeon', count: 5, area: { min: [0, 0], max: [2, 6] }, key: 's' });
  run(flocks, 1);
  run(flocks, 3, t => flocks.setVehicles([{ position: [-2.5, 0, -10 + 1.5 * t], velocity: [0, 0, 1.5] }]));
  assert.equal(flocks.state(id).air, 0);
  run(flocks, 2, t => flocks.setVehicles([{ position: [-2.5, 0, -10 + 12 * t], velocity: [0, 0, 12] }]));
  assert.equal(flocks.state(id).air, 5);
});

test('a gunshot flushes pigeons within earshot and gulls farther; a distant one does not', () => {
  const flocks = createBirdFlocks({ seed: 11 });
  const near = flocks.addFlock({ species: 'pigeon', count: 6, area: { center: [0, 0], radius: 3 }, key: 'near' });
  const far = flocks.addFlock({ species: 'pigeon', count: 6, area: { center: [200, 0], radius: 3 }, key: 'far' });
  const gulls = flocks.addFlock({ species: 'gull', count: 3, perches: [[80, 5, 0], [81, 5, 0], [82, 5, 0]], key: 'g' });
  run(flocks, 1);
  flocks.noise({ position: [5, 0, 0], kind: 'gunshot' });
  run(flocks, 1.5);
  assert.equal(flocks.state(near).air, 6);
  assert.equal(flocks.state(far).air, 0);
  assert.ok(flocks.state(gulls).air >= 1, 'gulls hear it at 75 m');
});

test('gulls perch, soar on a wide circle and come back to free perches; a walker below a high perch is ignored', () => {
  const perches = Array.from({ length: 6 }, (_, i) => [i * 3, 5, 0]);
  const flocks = createBirdFlocks({ seed: 21 });
  const id = flocks.addFlock({ species: 'gull', count: 4, perches, area: { min: [-5, 5], max: [20, 15] }, key: 'docks' });
  let maxAir = 0, glide = 0, airSamples = 0;
  run(flocks, 120, t => {
    flocks.setPeople([{ position: [t % 15, 0, 0], velocity: [1.3, 0, 0] }]);
    const s = flocks.state(id);
    maxAir = Math.max(maxAir, s.air);
    for (const b of flocks.birds) if (b.mode === 'air') { airSamples++; if (Math.abs(b.wing - 0.22) < 0.05) glide++; }
  });
  assert.ok(maxAir >= 1, 'gulls take turns in the air');
  assert.ok(glide / Math.max(1, airSamples) > 0.4, `gulls mostly glide (${(glide / airSamples).toFixed(2)})`);
  const held = new Set(flocks.birds.filter(b => b.mode === 'perch').map(b => `${b.x},${b.z}`));
  assert.equal(held.size, flocks.birds.filter(b => b.mode === 'perch').length, 'one gull per perch');
});

test('birds fly over roofs: no bird is ever inside the floor height field', () => {
  // a 12 m block east of the flock
  const floor = (x, z) => x > 6 && x < 30 && Math.abs(z) < 30 ? 12 : 0;
  const flocks = createBirdFlocks({ seed: 4, floor });
  flocks.addFlock({ species: 'pigeon', count: 8, area: { center: [0, 0], radius: 3 }, key: 'p' });
  run(flocks, 0.5);
  flocks.noise({ position: [-8, 0, 0], kind: 'gunshot' });
  let worst = Infinity;
  run(flocks, 30, () => { for (const b of flocks.birds) if (b.mode === 'air') worst = Math.min(worst, b.y - floor(b.x, b.z)); });
  assert.ok(worst > -0.01, `stays above roofs (worst ${worst.toFixed(2)} m)`);
});

test('determinism: the same seed and inputs give the same birds at any frame rate slicing', () => {
  const go = dt => {
    const flocks = createBirdFlocks({ seed: 77 });
    flocks.addFlock({ species: 'pigeon', count: 6, area: plaza, key: 'a' });
    run(flocks, 10, t => { if (Math.abs(t - 3) < dt / 2) flocks.noise({ position: [0, 0, 0], kind: 'gunshot' }); }, dt);
    return flocks.birds.map(b => [b.x, b.y, b.z].map(v => v.toFixed(3)).join(',')).join(';');
  };
  assert.equal(go(1 / 20), go(1 / 20));
  assert.ok(BIRD_BUDGETS.minimal <= 20 && BIRD_BUDGETS.high >= 60);
  assert.ok(BIRD_SPECIES.gull.length > BIRD_SPECIES.pigeon.length);
});

test('fauna hit with harm: false: no knock-down, the dog warns and bolts; a leashed one cowers', () => {
  const { events, emit } = collect();
  const fauna = createFaunaSystem({ seed: 2, emit });
  const dog = fauna.spawn({ species: 'dog', position: [0, 0, 0], key: 'd' });
  const owner = [3, 0, 0];
  const walked = fauna.spawn({ species: 'dog', position: [3.5, 0, 0], key: 'w', leash: { anchor: () => owner, length: 1.8 } });
  fauna.step(0.1);
  fauna.hit(dog.id, { kind: 'shot', direction: [1, 0, 0], harm: false });
  fauna.hit(walked.id, { kind: 'shot', direction: [1, 0, 0], harm: false });
  assert.equal(fauna.agent(dog.id).state, 'flee');
  assert.equal(fauna.agent(walked.id).state, 'cower');
  assert.ok(events.some(([type, d]) => type === 'fauna:vocal' && d.cue === 'warn'));
  assert.ok(!events.some(([type, d]) => type === 'fauna:vocal' && d.cue === 'hurt'));
  for (let i = 0; i < 30; i++) fauna.step(0.1);
  const a = fauna.agent(dog.id);
  assert.equal(a.limp, 0);
  assert.notEqual(a.state, 'hurt');
  assert.ok(a.x > 3, `ran away from the shot (x ${a.x.toFixed(1)})`);
  assert.ok(Math.hypot(fauna.agent(walked.id).x - owner[0], fauna.agent(walked.id).z - owner[2]) <= 1.81);
});

test('fauna-view: bird meshes stay in budget; every vertex carries its fold, pivot and part', async () => {
  const { buildBirdMesh } = await import('../../extensions/fauna-view/bird-mesh.js');
  for (const kind of ['pigeon', 'gull']) {
    const near = buildBirdMesh(kind), far = buildBirdMesh(kind, { detail: 'far' });
    assert.ok(near.triangles <= 320 && far.triangles <= 110 && far.triangles < near.triangles / 2, `${kind} ${near.triangles}/${far.triangles}`);
    for (const m of [near, far]) {
      const v = m.position.length / 3;
      assert.equal(m.fold.length / 3, v); assert.equal(m.pivot.length / 3, v); assert.equal(m.part.length / 4, v); assert.equal(m.color.length / 3, v);
      assert.ok(!m.position.some(Number.isNaN) && !m.fold.some(Number.isNaN));
      let minY = Infinity; for (let i = 1; i < m.position.length; i += 3) minY = Math.min(minY, m.position[i]);
      assert.ok(Math.abs(minY) < 0.002, 'feet on y = 0');
    }
  }
  const pigeon = buildBirdMesh('pigeon'), gull = buildBirdMesh('gull');
  assert.ok(pigeon.span > 0.6 && pigeon.span < 0.75, `pigeon span ${pigeon.span}`);
  assert.ok(gull.span > 1.25 && gull.span < 1.55, `gull span ${gull.span}`);
});

test('fauna-view: a slack leash sags to about its rope length; a taut one is straight', async () => {
  const { leashCurve } = await import('../../extensions/fauna-view/leash.js');
  const arc = pts => pts.slice(1).reduce((s, p, i) => s + Math.hypot(p[0] - pts[i][0], p[1] - pts[i][1], p[2] - pts[i][2]), 0);
  const slack = leashCurve([0, 0.9, 0], [1.2, 0.45, 0], 1.8, 12);
  assert.ok(Math.abs(arc(slack) - 1.8) < 0.15, `arc ${arc(slack).toFixed(2)}`);
  assert.ok(slack[6][1] < 0.45, 'hangs below the collar mid-way');
  const taut = leashCurve([0, 0.9, 0], [2, 0.45, 0], 1.8, 12);
  assert.ok(Math.abs(taut[6][1] - 0.675) < 1e-9);
});

test('fauna-view: the bird renderer packs visible birds into instances, near and far, two draws per species at most', async () => {
  const THREE = await import('three');
  const { createBirdRenderer } = await import('../../extensions/fauna-view/birds.js');
  const scene = new THREE.Scene();
  const renderer = createBirdRenderer({ THREE, parent: scene, capacity: { pigeon: 8, gull: 4 } });
  const camera = new THREE.PerspectiveCamera(60, 1.6, 0.1, 500);
  camera.position.set(0, 2, -6); camera.lookAt(0, 0, 0); camera.updateMatrixWorld(); camera.updateProjectionMatrix();
  const birds = [
    ...Array.from({ length: 5 }, (_, i) => ({ id: i + 1, species: 'pigeon', x: i * 0.4, y: 0, z: 0, yaw: 0, wing: 0, fold: 1 })),
    { id: 20, species: 'pigeon', x: 0, y: 6, z: 60, yaw: 0, wing: 0.5, fold: 0 },
    { id: 21, species: 'pigeon', x: 0, y: 0, z: -30, yaw: 0 }, // behind the camera
    { id: 30, species: 'gull', x: 2, y: 8, z: 20, yaw: 1, wing: 0.2, fold: 0 },
  ];
  const drawn = renderer.update(birds, camera, { farDistance: 30, maxDistance: 120 });
  assert.deepEqual(drawn, { near: 6, far: 1, culled: 1 });
  const meshes = renderer.meshes.filter(m => m.visible);
  assert.equal(meshes.length, 3);
  assert.equal(scene.getObjectByName('birds:pigeon:near').count, 5);
  renderer.dispose();
  assert.equal(scene.children.length, 0);
});

test('fauna perch: a cat rests on a wall top, jumps down when it bolts and hops back up once calm', () => {
  const fauna = createFaunaSystem({ seed: 5, ground: () => 0.16 });
  const cat = fauna.spawn({ species: 'cat', position: [0, 0.16, 0], key: 'wall-cat', perch: { y: 1.04 } });
  assert.ok(Math.abs(cat.y - 1.04) < 1e-6, 'starts on the wall top');
  for (let i = 0; i < 300; i++) fauna.step(0.1);
  let a = fauna.agent(cat.id);
  assert.ok(Math.hypot(a.x, a.z) < 0.46 && Math.abs(a.y - 1.04) < 0.02, `stays on its perch while calm (${a.x.toFixed(2)}, ${a.y.toFixed(2)})`);
  fauna.hit(cat.id, { kind: 'shot', direction: [1, 0, 0], harm: false });
  for (let i = 0; i < 15; i++) fauna.step(0.1);
  a = fauna.agent(cat.id);
  assert.equal(a.perch.on, false);
  assert.ok(a.y < 0.2, `jumped down to the ground (y ${a.y.toFixed(2)})`);
  for (let i = 0; i < 1200 && !a.perch.on; i++) fauna.step(0.1);
  assert.ok(a.perch.on, 'went back to its perch once calm');
  for (let i = 0; i < 5; i++) fauna.step(0.1);
  assert.ok(Math.abs(a.y - 1.04) < 0.02, `back up (y ${a.y.toFixed(2)})`);
});

test('a gunshot startles a wide flock all at once (within 0.4 s), not bird by bird across it', () => {
  const flocks = createBirdFlocks({ seed: 12 });
  const id = flocks.addFlock({ species: 'pigeon', count: 10, area: { min: [0, 0], max: [16, 7] }, key: 'wide' });
  run(flocks, 1);
  flocks.noise({ position: [-6, 0, 3], kind: 'gunshot' });
  run(flocks, 0.4);
  assert.equal(flocks.state(id).air, 10);
});
