// Goldens for com.gamesystems.crowd, generated from the JS source of truth: OpenCity's population system
// (src/systems/population: the walk graph, spawning, itineraries, escape paths, recycling, motion.js), the scheduler slice it
// runs on, the civilian walkers of src/game/combat/pedestrians.js (transcribed without three.js in harness.mjs), the looks of
// src/game/people/appearance.js and districts.js; plus GameSystems extensions/ai (steering, rng, stepBody) at the commit
// OpenCity's vendor.lock.json pins. stage.mjs reads them from git objects; nothing is checked out or modified.
//
//   node generate.mjs <OpenCity repo> [<OpenCity ref, default origin/master>]
//
// Files written next to this script:
//   units.json      the walk graph of the real-profile city (createRealLaneGraph seed 1704: its walk section, the built links and
//                   nearest-point queries); approachCorner / keepWalkProgress / stepSidewalk / pedestrianMotion cases on its
//                   links; pushToward through finishVelocity with neighbours; selectPersonSpawn, itinerary and escapePath
//                   cases with seeded generators; lookFor / rollLook / adoptLook / castMatch; districtAt on the real frame
//   scenario.json   three crowd runs on that graph at 60 frames a second (browser HIGH 180 s, a 300-person crowd 120 s,
//                   browser MINIMAL 60 s): a scripted observer route across two districts, a timed crossing gate, knee-height
//                   posts beside and on some walk lines, a view cone, social holds / hurries / flees; snapshots of every slot
//                   and the system's counters
import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { stageSources } from './stage.mjs';
import { createCrowdHarness } from './harness.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const [openCity, ref = 'origin/master'] = process.argv.slice(2);
if (!openCity) { console.error('usage: node generate.mjs <OpenCity repo> [ref]'); process.exit(2); }

const sources = stageSources(openCity, ref);
const mods = {
  population: await sources.load('src/systems/population/index.js'),
  motion: await sources.load('src/systems/population/motion.js'),
  scheduler: await sources.load('src/systems/scheduler/index.js'),
  steering: await sources.load('src/vendor/extensions/ai/steering.js'),
  world: await sources.load('src/vendor/extensions/ai/world.js'),
  math: await sources.load('src/vendor/extensions/ai/math.js'),
  districts: await sources.load('src/game/city/districts.js'),
  appearance: await sources.load('src/game/people/appearance.js'),
};
const { createRealLaneGraph, REAL_FRAME } = await sources.load('src/game/city/real-graph.js');
const { createRng } = mods.math;
const CURB = 0.16;
const meta = { openCity: sources.openCityCommit, gameSystems: sources.gameSystemsCommit, curb: CURB };

const real = createRealLaneGraph({ seed: 1704 });
const laneGraph = { walk: real.laneGraph.walk };
const walk = { nodes: real.laneGraph.walk.nodes.map(({ id, x, z }) => ({ id, x, z })),
  edges: real.laneGraph.walk.edges.map(({ a, b, kind, id, width }) => ({ a, b, kind, id: id ?? null, width: width ?? null })) };
const districts = REAL_FRAME.districts.map(({ id, polygon }) => ({ id, polygon }));
const graph = mods.population.createSidewalkGraph(laneGraph, { curb: CURB });
const linkRef = link => link ? [link.from.id, link.to.id] : null;

// ---- units -----------------------------------------------------------------------------------------------------------------------
const rng = createRng(20261210);
const r = rng.next;
const span = (a, b) => a + (b - a) * r();
const pickOf = list => list[Math.floor(r() * list.length)];
const units = { meta, walk, districts };

units.graph = {
  edges: graph.edges.map(e => [e.id, e.from.id, e.to.id, e.length, e.crossing, e.width]),
  walks: graph.walks.length,
  nearest: Array.from({ length: 300 }, () => {
    const p = { x: span(-560, 560), y: CURB, z: span(-560, 560) };
    const hit = graph.nearest(p);
    return [p.x, p.z, ...linkRef(hit.edge), hit.position.x, hit.position.y, hit.position.z, hit.gap];
  }),
};

const links = [];
for (const node of graph.nodes.values()) links.push(...node.links);
const pointNear = link => {
  const t = span(-0.1, 1.1), off = span(-2, 2);
  const ux = (link.to.x - link.from.x) / link.length, uz = (link.to.z - link.from.z) / link.length;
  return { x: link.from.x + (link.to.x - link.from.x) * t - uz * off, y: CURB, z: link.from.z + (link.to.z - link.from.z) * t + ux * off };
};
units.motion = Array.from({ length: 3000 }, (_, i) => {
  const link = pickOf(links);
  const p = i % 3 === 0 ? (() => { const d = span(0, 0.9), a = span(0, Math.PI * 2); return { x: link.to.x + Math.sin(a) * d, y: CURB, z: link.to.z + Math.cos(a) * d }; })()
    : i % 3 === 1 ? (() => { const d = span(0, 0.8), a = span(0, Math.PI * 2); return { x: link.from.x + Math.sin(a) * d, y: CURB, z: link.from.z + Math.cos(a) * d }; })()
    : pointNear(link);
  const v = { x: span(-3, 3), z: span(-3, 3) };
  const dt = i % 50 === 0 ? 0 : span(0.005, 0.35);
  const speed = span(0.4, 3.5);
  const approach = mods.motion.approachCorner(p, v, link.to, dt, speed);
  const keep = mods.motion.keepWalkProgress(p, approach, link, speed);
  const step = mods.motion.stepSidewalk(p, keep, dt, link);
  const motion = mods.motion.pedestrianMotion(p, step, dt, 0.3);
  return [link.from.id, link.to.id, p.x, p.z, v.x, v.z, dt, speed, approach.x, approach.z, keep.x, keep.z, step.x, step.y, step.z,
    motion.speed, motion.moving, motion.yaw];
});

units.steering = Array.from({ length: 800 }, () => {
  const count = Math.floor(span(0, 9));
  const agents = Array.from({ length: count + 1 }, (_, i) => ({
    index: Math.floor(span(0, 64)), position: i === 0 ? { x: 0, y: 0, z: 0 } : { x: span(-1.3, 1.3), y: 0, z: span(-1.3, 1.3) },
    moveConfig: mods.steering.MOVE_DEFAULTS, dead: false, intent: { velocity: { x: 0, z: 0 }, speed: span(0, 2.5), moving: false, face: 0 },
  }));
  if (count > 2 && r() < 0.2) agents[2].position = { x: 0, y: 0, z: 0 };
  const target = { x: span(-6, 6), y: 0, z: span(-6, 6) };
  if (r() < 0.05) target.x = target.z = 0;
  const speed = span(0.2, 3.5);
  const ctx = { agents, player: { active: false }, nav: null, tickDt: 0.05 };
  mods.steering.pushToward(agents[0], ctx, target, speed);
  const me = agents[0];
  return { agents: agents.map(a => [a.index, a.position.x, a.position.z, a.intent.speed]), target: [target.x, target.z], speed,
    out: [me.intent.velocity.x, me.intent.velocity.z, me.intent.speed, me.intent.moving] };
});

const actorOn = (link, index) => {
  const t = r();
  return { id: `a${index}`, edge: link, agent: { position: { x: link.from.x + (link.to.x - link.from.x) * t, y: CURB, z: link.from.z + (link.to.z - link.from.z) * t } } };
};
units.spawn = Array.from({ length: 120 }, (_, i) => {
  const observer = { x: span(-300, 300), y: CURB, z: span(-300, 300) };
  const actors = Array.from({ length: Math.floor(span(0, 60)) }, (_, k) => actorOn(pickOf(graph.walks), k));
  const seed = Math.floor(span(1, 2 ** 31));
  const inner = i % 2 ? 4.5 : span(8, 60), outer = inner + span(20, 200), preferred = span(inner, outer);
  const view = i % 3 === 0 ? { x: span(-1, 1), z: span(-1, 1) } : null;
  const visible = view ? p => (p.x - observer.x) * view.x + (p.z - observer.z) * view.z > 0 : () => false;
  const eligible = i % 4 === 0 ? p => Math.abs(p.x) < 400 : undefined;
  const gen = createRng(seed);
  const pick = mods.population.selectPersonSpawn(graph.walks, actors, observer, { inner, outer, preferred, visible, eligible, random: gen.next });
  return { observer: [observer.x, observer.z], actors: actors.map(a => [...linkRef(a.edge), a.agent.position.x, a.agent.position.z]),
    seed, inner, outer, preferred, view: view ? [view.x, view.z] : null, eligible: Boolean(eligible),
    pick: pick ? [...linkRef(pick.edge), pick.position.x, pick.position.y, pick.position.z] : null, state: gen.state };
});

const nodes = [...graph.nodes.values()].filter(node => node.links.length);
units.itinerary = Array.from({ length: 400 }, (_, i) => {
  const start = pickOf(nodes);
  const previous = i % 5 === 0 ? null : pickOf(start.links).to;
  const seed = Math.floor(span(1, 2 ** 31));
  const center = i % 2 ? { x: start.x + span(-60, 60), y: CURB, z: start.z + span(-60, 60) } : null;
  const radius = span(20, 150);
  const gen = createRng(seed);
  const path = mods.population.itinerary(start, previous, gen.next, center ? { center, radius } : {});
  return { start: start.id, previous: previous?.id ?? null, seed, center: center ? [center.x, center.z] : null, radius,
    path: path.map(linkRef), state: gen.state };
});
units.escape = Array.from({ length: 150 }, () => {
  const start = pickOf(nodes);
  const danger = { x: start.x + span(-30, 30), y: CURB, z: start.z + span(-30, 30) };
  return { start: start.id, danger: [danger.x, danger.z], path: mods.population.escapePath(start, danger).map(linkRef) };
});

const lookJson = look => look && ({ sex: look.sex, age: look.age, skin: look.skin, skinIndex: look.skinIndex, hairColor: look.hairColor,
  colors: Object.fromEntries(Object.entries(look.colors).map(([k, v]) => [k, [v.primary ?? null, v.secondary ?? null]])),
  hat: look.hat ? [look.hat.color ?? null, look.hat.band ?? null, look.hat.kind ?? null] : null, silhouette: look.silhouette,
  role: look.role });
const { PEDESTRIAN_CAST, lookRandom, lookSeed, rollLook, adoptLook, castMatch, bodySliders } = mods.appearance;
units.looks = {
  lookFor: [1704, 7, 20261210].flatMap(seed => Array.from({ length: 64 }, (_, i) => [0, 1, 2, 9, 1234].map(generation => {
    const id = `pedestrian-${i + 1}`;
    const castIndex = i >= 8 && i < 12 ? i : i % 8;
    return { seed, id, generation, castIndex, look: lookJson(rollLook(lookRandom(lookSeed(id, (seed ^ generation * 7919) >>> 0)), PEDESTRIAN_CAST[castIndex])) };
  })).flat()),
  free: Array.from({ length: 300 }, (_, i) => ({ seed: i * 7919 + 13, role: i % 17 === 0 ? 'police' : null,
    look: lookJson(rollLook(lookRandom(i * 7919 + 13), null, i % 17 === 0 ? 'police' : null)) })),
  adopt: Array.from({ length: 60 }, (_, i) => {
    const from = rollLook(lookRandom(i + 1), null);
    const cast = i % 12;
    return { from: i + 1, cast, seed: i * 31 + 5, look: lookJson(adoptLook(PEDESTRIAN_CAST[cast], from, i * 31 + 5)), match: castMatch(PEDESTRIAN_CAST[cast], from) };
  }),
  lookSeed: ['pedestrian-1', 'traffic-12:driver', '', 'Ünïcödé', 'x'.repeat(40)].map(text => [text, 0, lookSeed(text)])
    .concat([['pedestrian-7', 1704, lookSeed('pedestrian-7', 1704)], ['a', 0xffffffff, lookSeed('a', 0xffffffff)]]),
  sliders: PEDESTRIAN_CAST.map(cast => bodySliders(cast)),
};
const { districtAt } = mods.districts;
const realCity = { real: true, districts };
units.districtAt = Array.from({ length: 400 }, () => {
  const p = { x: span(-700, 700), z: span(-700, 700) };
  return [p.x, p.z, districtAt(realCity, p)];
});
writeFileSync(join(here, 'units.json'), JSON.stringify(units));

// ---- scenarios ---------------------------------------------------------------------------------------------------------------------
const gateHash = id => { let h = 0; for (const ch of id) h = (h * 31 + ch.charCodeAt(0)) % 1000003; return h; };
function obstacles() {
  const posts = [];
  graph.walks.forEach((edge, i) => {
    const ux = (edge.to.x - edge.from.x) / edge.length, uz = (edge.to.z - edge.from.z) / edge.length;
    if (i % 4 === 1 && edge.length > 6) {
      // a post just beside the line (inside the strip), like a shelter's end wall
      const t = 0.37, off = Math.min(0.8, edge.width) * (i % 8 === 1 ? 1 : -1);
      posts.push([edge.from.x + (edge.to.x - edge.from.x) * t - uz * off, edge.from.z + (edge.to.z - edge.from.z) * t + ux * off, 0.32]);
    }
    if (i % 29 === 3 && edge.length > 10) posts.push([edge.from.x + (edge.to.x - edge.from.x) * 0.61, edge.from.z + (edge.to.z - edge.from.z) * 0.61, 0.25]);
  });
  return posts;
}
const segmentCircle = (a, b, [cx, cz, radius]) => {
  const dx = b.x - a.x, dz = b.z - a.z, fx = a.x - cx, fz = a.z - cz;
  const len2 = dx * dx + dz * dz;
  let t = len2 > 0 ? -(fx * dx + fz * dz) / len2 : 0;
  t = t < 0 ? 0 : t > 1 ? 1 : t;
  const px = fx + dx * t, pz = fz + dz * t;
  return px * px + pz * pz < radius * radius;
};
function route(waypoints, t) {
  for (let i = 1; i < waypoints.length; i++) {
    const [t0, x0, z0] = waypoints[i - 1], [t1, x1, z1] = waypoints[i];
    if (t <= t1) { const k = t1 > t0 ? (t - t0) / (t1 - t0) : 1; return { x: x0 + (x1 - x0) * k, y: CURB, z: z0 + (z1 - z0) * k }; }
  }
  const [, x, z] = waypoints.at(-1);
  return { x, y: CURB, z };
}

function runScenario(spec) {
  const posts = obstacles();
  let now = 0;
  const cell = 8, grid = new Map();
  posts.forEach((post, i) => {
    for (let cx = Math.floor((post[0] - post[2]) / cell); cx <= Math.floor((post[0] + post[2]) / cell); cx++)
      for (let cz = Math.floor((post[1] - post[2]) / cell); cz <= Math.floor((post[1] + post[2]) / cell); cz++) {
        const key = `${cx}:${cz}`;
        if (!grid.has(key)) grid.set(key, []);
        grid.get(key).push(i);
      }
  });
  const blocked = (a, b) => {
    for (let cx = Math.floor(Math.min(a.x, b.x) / cell); cx <= Math.floor(Math.max(a.x, b.x) / cell); cx++)
      for (let cz = Math.floor(Math.min(a.z, b.z) / cell); cz <= Math.floor(Math.max(a.z, b.z) / cell); cz++)
        for (const i of grid.get(`${cx}:${cz}`) ?? []) if (segmentCircle(a, b, posts[i])) return true;
    return false;
  };
  let observer = route(spec.route, 0);
  const g = spec.gate;
  const sim = createCrowdHarness(mods, {
    laneGraph, curb: CURB, seed: spec.seed, ambient: spec.ambient, origin: { x: spec.origin[0], y: CURB, z: spec.origin[1] },
    plazaSpots: spec.spots.map(([x, z, mode, yaw]) => ({ x, z, mode, yaw })), districts,
    canCross: (id, jaywalk = false) => jaywalk ? (now + gateHash(id)) % g.jayPeriod < g.jayWindow
      : (now + gateHash(id) % g.walkPeriod) % g.walkPeriod < g.walkWindow,
    blocked,
    visibleAt: p => (p.x - observer.x) * spec.view[0] + (p.z - observer.z) * spec.view[1] > 0 && Math.hypot(p.x - observer.x, p.z - observer.z) < spec.view[2],
    isLoaded: p => Math.abs(p.x) < spec.loaded && Math.abs(p.z) < spec.loaded,
  });
  const [name, people, near, far, hz] = spec.quality;
  sim.setQuality({ name, people, near, far, hz });
  const snapshots = [];
  const frames = Math.round(spec.seconds * 60);
  for (let frame = 0; frame <= frames; frame++) {
    now = frame / 60;
    observer = route(spec.route, now);
    for (const event of spec.events) {
      if (event[0] !== frame) continue;
      const [, kind, rank, value] = event;
      const actor = sim.visible[rank];
      if (!actor) continue;
      if (kind === 'hold') sim.social.hold(actor.id, value, now, observer);
      if (kind === 'hurry') sim.social.hurry(actor.id, value, now + 20);
      if (kind === 'flee') sim.social.flee(actor.id, observer, now);
    }
    sim.tick(now, observer, true, 1, spec.rain);
    if (frame % spec.every === 0) {
      snapshots.push({ frame, stats: sim.stats(), visible: sim.visible.map(a => a.agent.index), simulated: sim.simulated.length,
        actors: sim.actors.map(a => a.expired ? [a.agent.index, 1, a.generation ?? 0] : [a.agent.index, 0, a.generation,
          a.agent.position.x, a.agent.position.y, a.agent.position.z, a.root.position.x, a.root.position.y, a.root.position.z,
          a.edge.from.id, a.edge.to.id, a.goal.id, a.destination?.id ?? null, a.route.length, a.mode, a.activity, a.activityUntil,
          a.idleUntil, a.crossing, a.pace, a.lackProgress, a.visible ? 1 : 0, a.hiddenSimulated ? 1 : 0, a.nextMove, a.yaw,
          a.groundSpeed, a.agent.intent.velocity.x, a.agent.intent.velocity.z, a.escape.length, a.look.skin, a.look.silhouette.top]) });
    }
  }
  return { spec, posts, snapshots };
}

const gate = { walkPeriod: 37, walkWindow: 11, jayPeriod: 9, jayWindow: 6 };
const scenarios = [
  { name: 'browser-high', seed: 1704, ambient: 60, quality: ['HIGH', 56, 24, 130, 24], seconds: 180, every: 120, rain: 0, gate,
    origin: [35, 30], view: [0.6, 0.8, 70], loaded: 520,
    route: [[0, 35, 30], [60, 119, 30], [90, 119, 250], [150, -60, 250], [180, -60, 250]],
    spots: [[44, 22, 'sit', 0], [36.5, 18, 'talk', Math.PI / 2], [37.6, 18, 'talk', -Math.PI / 2]],
    events: [[1200, 'hold', 0, 6], [1500, 'hurry', 1, 1.45], [2700, 'flee', 2], [2700, 'flee', 3], [2701, 'flee', 4]] },
  { name: 'big-crowd', seed: 7, ambient: 300, quality: ['BIG', 300, 30, 170, 24], seconds: 120, every: 300, rain: 0.6, gate,
    origin: [150, 120], view: [-0.8, 0.6, 90], loaded: 520,
    route: [[0, 150, 120], [80, 210, 160], [100, 210, 400], [120, 210, 400]], spots: [], events: [[600, 'flee', 0]] },
  { name: 'browser-minimal', seed: 20261210, ambient: 60, quality: ['MINIMAL', 8, 9, 48, 8], seconds: 60, every: 120, rain: 0, gate,
    origin: [-120, -80], view: [1, 0, 50], loaded: 520,
    route: [[0, -120, -80], [60, -40, -80]], spots: [[-118, -78, 'sit', 0]], events: [] },
];
const runs = scenarios.map(runScenario);
writeFileSync(join(here, 'scenario.json'), JSON.stringify({ meta, walk, districts, runs }));
for (const run of runs) {
  const last = run.snapshots.at(-1);
  console.log(run.spec.name, 'posts', run.posts.length, 'snapshots', run.snapshots.length, JSON.stringify(last.stats), 'visible', last.visible.length);
}
sources.dispose();
