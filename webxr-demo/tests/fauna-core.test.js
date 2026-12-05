import test from 'node:test';
import assert from 'node:assert/strict';
import { createFaunaSystem, FAUNA_SCHEMA } from '../../extensions/fauna/core.js';
import { FAUNA_SPECIES, FAUNA_BUDGETS, FAUNA_CUES } from '../../extensions/fauna/species.js';
import { comfortRadius, personThreat, bodyLanguage, FEAR } from '../../extensions/fauna/temperament.js';
import { rectZone, circleZone, stripZone, polygonZone } from '../../extensions/fauna/zones.js';
import { planPopulation } from '../../extensions/fauna/population.js';
import { createRng } from '../../extensions/fauna/rng.js';
import { createHost } from '../../extensions/host/index.js';
import faunaExtension from '../../extensions/fauna/index.js';

const collect = () => { const events = []; return { events, emit: (name, data) => events.push([name, data]) }; };
const traits = { boldness: 0.5, curiosity: 0.7 };

/** Walks the player in a straight line toward (tx, tz) at `speed`, stepping the world; stops `stop` m short of it. */
function approach(world, from, to, { speed, stop = 0, crouched = false, dt = 0.05, onStep = null }) {
  let [x, z] = from;
  for (let k = 0; k < 4000; k++) {
    const dx = to[0] - x, dz = to[1] - z, d = Math.hypot(dx, dz);
    if (d <= stop) break;
    const s = Math.min(speed, (d - stop) / dt);
    x += dx / d * s * dt; z += dz / d * s * dt;
    world.setPlayer({ position: [x, 0, z], velocity: [dx / d * s, 0, dz / d * s], crouched });
    world.step(dt);
    if (onStep?.(world, [x, z]) === false) break;
  }
  return [x, z];
}
const wait = (world, at, seconds, { crouched = false, dt = 0.05 } = {}) => {
  for (let t = 0; t < seconds; t += dt) { world.setPlayer({ position: [at[0], 0, at[1]], velocity: [0, 0, 0], crouched }); world.step(dt); }
};

test('fauna: a slow, crouched approach lets the cat come close and be petted; trust shrinks its comfort radius', () => {
  const { events, emit } = collect();
  const w = createFaunaSystem({ seed: 3, emit });
  assert.equal(w.schema, FAUNA_SCHEMA);
  const cat = w.spawn({ species: 'cat', position: [0, 0, 0], traits, id: 'cat' });
  const R0 = comfortRadius(cat.spec, cat.trust, cat.boldness);
  // walk slowly to 2.5 m, crouch and wait: the curious cat closes the last metres itself
  const at = approach(w, [0, 15], [cat.x, cat.z], { speed: 0.6, stop: 2.5 });
  assert.ok(cat.fear < FEAR.backoff, `slow approach keeps fear low (${cat.fear.toFixed(2)})`);
  assert.notEqual(cat.state, 'flee');
  wait(w, at, 14, { crouched: true });
  const near = w.interactable([at[0], 0, at[1]]);
  assert.equal(near.id, 'cat');
  assert.equal(near.action, 'pet');
  assert.equal(near.ready, true, `ready to pet (${near.hint.code}, fear ${cat.fear.toFixed(2)}, d ${near.distance.toFixed(2)})`);
  assert.equal(near.hint.code, 'pet');
  const res = w.interact('cat', 'pet');
  assert.deepEqual(res, { ok: true, reason: null });
  assert.equal(cat.state, 'pet');
  assert.ok(cat.trust > 0.1);
  assert.ok(comfortRadius(cat.spec, cat.trust, cat.boldness) < R0, 'trust shrinks the comfort radius');
  assert.ok(events.some(([n, d]) => n === 'fauna:vocal' && d.sound === 'purr'), 'purrs');
  assert.ok(events.some(([n, d]) => n === 'fauna:pet' && d.ok));
  w.step(0.1);
  assert.equal(cat.cue, 'friendly');
  assert.ok(cat.expression.tail > 0.5 && cat.expression.wag === 0, 'a cat greets tail up, it does not wag');
});

test('fauna: running straight at the cat makes it bolt; petting a scared cat fails and it hisses', () => {
  const { events, emit } = collect();
  const w = createFaunaSystem({ seed: 3, emit });
  const cat = w.spawn({ species: 'cat', position: [0, 0, 0], traits, id: 'cat' });
  let fledAt = null;
  approach(w, [0, 15], [0, 0], { speed: 5.5, stop: 0.8, onStep: (world, p) => { if (cat.state === 'flee' && fledAt === null) fledAt = Math.hypot(p[0] - cat.x, p[1] - cat.z); } });
  assert.ok(fledAt !== null && fledAt > 3, `bolted well before contact (at ${fledAt?.toFixed(1)} m)`);
  assert.equal(cat.gait, 'run');
  assert.equal(cat.cue, 'afraid');
  assert.ok(cat.expression.ears < -0.9 && cat.expression.crouch > 0.5, 'ears flat, body low');
  assert.equal(w.interact('cat', 'pet').ok, false);
  assert.ok(events.some(([n]) => n === 'fauna:flee'));
  // a second cat, cornered: the player walks up briskly and tries to pet it before it trusts them
  const w2 = createFaunaSystem({ seed: 5, emit });
  const c2 = w2.spawn({ species: 'cat', position: [0, 0, 0], traits: { boldness: 0.9, curiosity: 0.2 }, id: 'c2' });
  approach(w2, [0, 4], [0, 0], { speed: 1.6, stop: 1 });
  const r = w2.interact('c2', 'pet');
  assert.equal(r.ok, false);
  assert.equal(r.reason, 'scared');
  assert.ok(events.some(([n, d]) => n === 'fauna:vocal' && d.sound === 'hiss'), 'hisses');
  assert.ok(c2.fear >= FEAR.backoff);
});

test('fauna: fear decays while the player is still or crouched, faster than while they walk around', () => {
  const run = crouched => {
    const w = createFaunaSystem({ seed: 1 });
    const d = w.spawn({ species: 'dog', position: [0, 0, 0], traits, id: 'd' });
    d.fear = 0.6;
    wait(w, [0, 5], 1.5, { crouched });
    return d.fear;
  };
  assert.ok(run(true) < run(false), 'crouching calms faster');
  assert.ok(run(false) < 0.4);
  const w = createFaunaSystem({ seed: 1 });
  const d = w.spawn({ species: 'dog', position: [0, 0, 0], traits, id: 'd' });
  d.fear = 0.6;
  // pacing back and forth at a run nearby keeps it up
  for (let t = 0; t < 3; t += 0.05) { const x = 3 * Math.sin(t * 2); w.setPlayer({ position: [x, 0, 4], velocity: [6 * Math.cos(t * 2), 0, 0] }); w.step(0.05); }
  assert.ok(d.fear > 0.4, `running nearby keeps the dog on edge (${d.fear.toFixed(2)})`);
  // direct approach is worse than passing by at the same pace
  const R = 3;
  const direct = personThreat({ d: 6, speed: 2, closing: 2, R, awareness: 20 }), passing = personThreat({ d: 6, speed: 2, closing: 0, R, awareness: 20 });
  assert.ok(direct > passing * 1.5);
  assert.ok(personThreat({ d: 6, speed: 2, closing: 2, R, awareness: 20, noise: 1 }) > direct, 'noise adds');
});

test('fauna: gunfire scatters everything within earshot; birds fly and land again', () => {
  const { events, emit } = collect();
  const w = createFaunaSystem({ seed: 9, emit });
  const cat = w.spawn({ species: 'cat', position: [5, 0, 0], id: 'cat' });
  const birds = [0, 1, 2, 3].map(i => w.spawn({ species: 'pigeon', position: [i * 0.5, 0, 8], id: `p${i}` }));
  const far = w.spawn({ species: 'cat', position: [200, 0, 0], id: 'far' });
  w.step(0.1);
  w.noise({ position: [0, 0, 0], kind: 'gunshot' });
  w.step(0.1); w.step(0.1);
  assert.equal(cat.state, 'flee');
  assert.ok(birds.every(b => b.state === 'flee' && b.flying));
  assert.notEqual(far.state, 'flee', 'out of earshot');
  for (let t = 0; t < 2; t += 0.05) w.step(0.05);
  assert.ok(birds.every(b => b.gait === 'fly' && b.altitude > 1), 'birds in the air');
  assert.ok(Math.hypot(cat.x, cat.z) > 7, 'cat ran off');
  for (let t = 0; t < 40; t += 0.1) w.step(0.1);
  assert.ok(birds.every(b => !b.flying && b.altitude === 0), 'birds landed');
  assert.ok(events.filter(([n]) => n === 'fauna:flee').length >= 5);
});

test('fauna: a fast car closing in makes a dog bolt; a parked car does not', () => {
  const w = createFaunaSystem({ seed: 2 });
  const d = w.spawn({ species: 'dog', position: [0, 0, 0], traits, id: 'd' });
  w.setVehicles([{ position: [0, 0, 12], velocity: [0, 0, 0] }]);
  for (let t = 0; t < 2; t += 0.1) w.step(0.1);
  assert.notEqual(d.state, 'flee');
  for (let z = 14; z > 2; z -= 12 * 0.05) { w.setVehicles([{ position: [0, 0, z], velocity: [0, 0, -12] }]); w.step(0.05); }
  assert.equal(d.state, 'flee');
});

test('fauna: a fed dog follows the player, keeps up, sits when they stop, and can be dismissed', () => {
  const { events, emit } = collect();
  const w = createFaunaSystem({ seed: 4, emit });
  const dog = w.spawn({ species: 'dog', position: [0, 0, 0], traits: { boldness: 0.7, curiosity: 0.8 }, id: 'dog' });
  const at = approach(w, [0, 10], [0, 0], { speed: 0.6, stop: 2 });
  wait(w, at, 6, { crouched: true });
  w.setPlayer({ position: [at[0], 0, at[1]], velocity: [0, 0, 0], crouched: true, food: true });
  const near = w.interactable([at[0], 0, at[1]]);
  assert.equal(near.action, 'feed');
  assert.equal(w.interact('dog', 'feed').ok, true);
  assert.equal(dog.state, 'eat');
  assert.ok(dog.follow, 'follows after being fed');
  assert.ok(events.some(([n, e]) => n === 'fauna:follow' && e.following));
  for (let t = 0; t < 6; t += 0.05) w.step(0.05);
  // the player walks off at 1.4 m/s for 20 s: the dog keeps within a few metres
  let x = at[0], z = at[1];
  for (let t = 0; t < 20; t += 0.05) { x += 1.4 * 0.05; w.setPlayer({ position: [x, 0, z], velocity: [1.4, 0, 0] }); w.step(0.05); }
  assert.ok(Math.hypot(dog.x - x, dog.z - z) < 4, `kept up (${Math.hypot(dog.x - x, dog.z - z).toFixed(1)} m)`);
  assert.equal(dog.state, 'follow');
  assert.ok(dog.expression.wag > 0.5, 'wags while following');
  assert.equal(w.dismiss('dog'), true);
  w.step(0.1);
  assert.notEqual(dog.state, 'follow');
});

test('fauna: a stray cat remembers the player across despawn and respawn', () => {
  const w = createFaunaSystem({ seed: 6 });
  const cat = w.spawn({ species: 'cat', position: [0, 0, 0], traits, key: 'yard-7:cat:0', id: 'a' });
  const at = approach(w, [0, 10], [0, 0], { speed: 0.5, stop: 2.5 });
  wait(w, at, 14, { crouched: true });
  assert.equal(w.interact('a', 'pet').ok, true);
  const trust = cat.trust;
  w.remove('a');
  const memory = w.memory();
  assert.ok(memory['yard-7:cat:0'].trust > 0);
  const w2 = createFaunaSystem({ seed: 6, memory: JSON.parse(JSON.stringify(memory)) });
  const again = w2.spawn({ species: 'cat', position: [0, 0, 0], key: 'yard-7:cat:0', id: 'b' });
  assert.equal(again.remembered, true);
  assert.ok(Math.abs(again.trust - trust) < 1e-3);
  assert.equal(again.petted, 1);
});

test('fauna: farm and wild animals are fear-only; a pen keeps fleeing sheep inside', () => {
  const w = createFaunaSystem({ seed: 7 });
  const pen = w.addZone(rectZone({ id: 'pen-1', kind: 'pen', min: [-5, -5], max: [5, 5] }));
  assert.equal(pen.bounded, true);
  const sheep = [0, 1, 2, 3].map(i => w.spawn({ species: 'sheep', position: [i - 1.5, 0, 0], zone: 'pen-1', id: `s${i}` }));
  const deer = w.spawn({ species: 'deer', position: [40, 0, 0], id: 'deer' });
  approach(w, [0, 12], [0, 0], { speed: 5, stop: 1 });
  for (let t = 0; t < 4; t += 0.05) w.step(0.05);
  assert.ok(sheep.some(s => s.state === 'flee' || s.state === 'backoff' || s.state === 'hide'));
  assert.ok(sheep.every(s => pen.contains(s.x, s.z)), 'stayed in the pen');
  const near = w.interactable([0, 0, 1]);
  assert.equal(near.action, null);
  assert.equal(near.hint.code, 'wild');
  const r = w.interact('s0', 'pet', { position: [sheep[0].x, 0, sheep[0].z] });
  assert.deepEqual(r, { ok: false, reason: 'wild' });
  assert.equal(deer.state === 'flee' || deer.state === 'hide', true, 'the deer left too');
  // a deer notices a running person at 30-40 m and leaves
  const w2 = createFaunaSystem({ seed: 7 });
  const doe = w2.spawn({ species: 'deer', position: [40, 0, 0], id: 'doe' });
  approach(w2, [0, 0], [40, 0], { speed: 5, stop: 25 });
  assert.equal(doe.state, 'flee');
});

test('fauna: a leashed dog stays within its leash while the owner walks, and cowers instead of bolting', () => {
  const w = createFaunaSystem({ seed: 8 });
  let owner = [0, 0, 0];
  const dog = w.spawn({ species: 'dog', position: [0.5, 0, 0.5], leash: { anchor: () => owner, length: 1.8 }, id: 'leashed' });
  for (let t = 0; t < 15; t += 0.05) {
    owner = [owner[0] + 1.0 * 0.05, 0, 0];
    w.step(0.05);
    assert.ok(Math.hypot(dog.x - owner[0], dog.z - owner[2]) <= 1.8 + 1e-6, 'leash length');
  }
  assert.ok(Math.hypot(dog.x - owner[0], dog.z - owner[2]) < 1.5, 'walks beside the owner');
  assert.equal(dog.gait, 'walk');
  w.noise({ position: [owner[0] + 5, 0, 0], kind: 'gunshot' });
  w.step(0.05);
  assert.equal(dog.state, 'cower');
  assert.equal(dog.cue, 'afraid');
  for (let t = 0; t < 2; t += 0.05) { w.step(0.05); assert.ok(Math.hypot(dog.x - owner[0], dog.z - owner[2]) <= 1.8 + 1e-6); }
});

test('fauna: a hit knocks the animal down with a cry, then it limps away; it is never removed', () => {
  const { events, emit } = collect();
  const w = createFaunaSystem({ seed: 2, emit });
  const dog = w.spawn({ species: 'dog', position: [0, 0, 0], traits, id: 'd' });
  w.hit('d', { kind: 'car', direction: [1, 0, 0], strength: 1 });
  assert.equal(dog.state, 'hurt');
  assert.ok(dog.x > 0.5, 'knocked aside');
  w.step(0.1);
  assert.equal(dog.gait, 'lie');
  assert.ok(events.some(([n, e]) => n === 'fauna:vocal' && e.sound === 'yelp'));
  assert.ok(events.some(([n, e]) => n === 'fauna:hit' && e.kind === 'car'));
  for (let t = 0; t < 3; t += 0.1) w.step(0.1);
  assert.equal(dog.state, 'flee');
  assert.ok(dog.limp > 0);
  for (let t = 0; t < 2; t += 0.1) w.step(0.1);
  assert.ok(dog.speed <= FAUNA_SPECIES.dog.speeds.run * 0.56, 'limps');
  assert.ok(w.agent('d'));
});

test('fauna: gaits follow the clip speeds; wandering never skates, flight caps the playback rate', () => {
  const w = createFaunaSystem({ seed: 11, maxRate: 2.2 });
  w.addZone(circleZone({ id: 'yard', kind: 'yard', center: [0, 0], radius: 6 }));
  const cat = w.spawn({ species: 'cat', position: [0, 0, 0], zone: 'yard', clipSpeeds: { walk: 0.37, run: 0.83 }, id: 'cat' });
  const seen = new Set();
  for (let t = 0; t < 120; t += 0.1) {
    w.step(0.1); seen.add(cat.gait);
    if (cat.gait === 'walk') assert.ok(cat.rate > 0.4 && cat.rate <= 1.12, `walk rate ${cat.rate}`);
    assert.ok(Math.hypot(cat.x, cat.z) <= 6 + 1e-6, 'wanders inside its yard');
  }
  assert.ok(seen.has('walk') && (seen.has('sit') || seen.has('lie') || seen.has('idle')), [...seen].join());
  w.noise({ position: [3, 0, 0], kind: 'explosion' });
  for (let t = 0; t < 1; t += 0.05) w.step(0.05);
  assert.equal(cat.gait, 'run');
  assert.equal(cat.rate, 2.2);
});

test('fauna: zones sample inside themselves and clamp onto their edge', () => {
  const rng = createRng(4);
  for (const z of [rectZone({ id: 'r', kind: 'yard', min: [0, 0], max: [4, 2] }), circleZone({ id: 'c', kind: 'park', center: [1, 1], radius: 3 }),
    stripZone({ id: 's', kind: 'sidewalk', from: [0, 0], to: [10, 10], width: 2 }), polygonZone({ id: 'p', kind: 'pen', points: [[0, 0], [6, 0], [6, 2], [2, 2], [2, 6], [0, 6]] })]) {
    for (let i = 0; i < 200; i++) { const [x, zz] = z.sample(rng); assert.ok(z.contains(x, zz), `${z.id} sample inside`); }
    const [cx, cz] = z.clamp(50, -40);
    assert.ok(z.contains(cx, cz) || z.shape === 'polygon', `${z.id} clamp`);
    assert.ok(z.area > 0);
  }
  assert.throws(() => rectZone({ id: 'x', kind: 'yard', min: [1, 1], max: [0, 2] }), /max must exceed/);
  assert.throws(() => circleZone({ id: '', kind: 'yard', center: [0, 0], radius: 1 }), /zone id/);
});

test('fauna: population follows the tier budget, is deterministic, and keys individuals stably', () => {
  const zones = [
    { shape: 'rect', id: 'yard-a', kind: 'yard', min: [0, 0], max: [12, 10] },
    { shape: 'strip', id: 'walk-1', kind: 'sidewalk', from: [0, -3], to: [80, -3], width: 2.5 },
    { shape: 'circle', id: 'park', kind: 'park', center: [40, 40], radius: 20 },
    { shape: 'rect', id: 'pen-1', kind: 'pen', min: [100, 0], max: [130, 20], fauna: [['sheep', 3], ['chicken', 1]] },
  ];
  const a = planPopulation({ zones, tier: 'mid', seed: 3 }), b = planPopulation({ zones, tier: 'mid', seed: 3 });
  assert.deepEqual(a, b);
  for (const tier of ['minimal', 'low', 'mid', 'high']) {
    const plan = planPopulation({ zones, tier, seed: 3 });
    for (const cls of ['pet', 'urban', 'farm']) {
      const n = plan.filter(p => FAUNA_SPECIES[p.species].class === cls).length;
      assert.ok(n <= FAUNA_BUDGETS[tier][cls], `${tier} ${cls} ${n}`);
    }
  }
  assert.ok(planPopulation({ zones, tier: 'high', seed: 3 }).length > planPopulation({ zones, tier: 'minimal', seed: 3 }).length);
  assert.ok(a.filter(p => p.zone === 'pen-1').every(p => p.species === 'sheep' || p.species === 'chicken'));
  assert.equal(new Set(a.map(p => p.key)).size, a.length, 'unique keys');
  const near = planPopulation({ zones, tier: 'high', seed: 3, center: [0, 0], radius: 30 });
  assert.ok(near.every(p => p.zone !== 'pen-1' && p.zone !== 'park'));
  const w = createFaunaSystem({ seed: 3, quality: 'minimal' });
  for (const p of a) w.spawn({ species: p.species, position: [p.position[0], 0, p.position[1]], key: p.key, seed: p.seed });
  w.setFocus([0, 0, 0]);
  const extra = w.excess();
  assert.ok(extra.length > 0);
  for (const id of extra) w.remove(id);
  assert.ok(w.count('pet') <= FAUNA_BUDGETS.minimal.pet);
});

test('fauna: deterministic per seed whatever the step size slicing', () => {
  const run = dt => {
    const w = createFaunaSystem({ seed: 21 });
    w.addZone(circleZone({ id: 'park', kind: 'park', center: [0, 0], radius: 10 }));
    const s = w.spawn({ species: 'squirrel', position: [1, 0, 1], zone: 'park', id: 'sq' });
    for (let t = 0; t < 30 - 1e-9; t += dt) w.step(dt);
    return [s.x, s.z, s.state];
  };
  assert.deepEqual(run(0.1), run(0.1));
  const coarse = run(0.3), fine = run(0.1);
  assert.ok(Math.hypot(coarse[0] - fine[0], coarse[1] - fine[1]) < 1e-6, 'a 0.3 s step slices into the same 0.1 s substeps');
});

test('fauna: body language orders the cues and the host extension follows the host tier', async () => {
  for (const kind of ['cat', 'dog']) {
    const spec = FAUNA_SPECIES[kind];
    let last = 2;
    for (const fear of [0, 0.3, 0.45, 0.6, 0.9]) {
      const { cue, expression } = bodyLanguage(spec, { fear, trust: 0, state: 'rest' });
      assert.ok(FAUNA_CUES.includes(cue));
      assert.ok(expression.ears <= last + 1e-9 || fear <= 0.3, `${kind} ears fall with fear`);
      last = expression.ears;
    }
  }
  assert.throws(() => createFaunaSystem({ quality: 'ultra' }), /Unknown quality/);
  const w = createFaunaSystem();
  assert.throws(() => w.spawn({ species: 'unicorn', position: [0, 0, 0] }), /Unknown fauna species/);
  assert.throws(() => w.spawn({ species: 'cat', position: [0, 0] }), /position/);

  const host = createHost({ quality: 3 });
  const seen = [];
  host.on('fauna:flee', e => seen.push(e));
  const api = await host.load(faunaExtension, { seed: 2 });
  assert.equal(host.tier('fauna'), 'high');
  api.spawn({ species: 'pigeon', position: [0, 0, 0] });
  api.noise({ position: [1, 0, 0], kind: 'gunshot' });
  host.update(0.1);
  assert.equal(seen.length, 1);
  host.setQuality(0);
  assert.equal(api.quality, 'minimal');
  assert.equal(api.budget.pet, FAUNA_BUDGETS.minimal.pet);
  host.dispose();
});
