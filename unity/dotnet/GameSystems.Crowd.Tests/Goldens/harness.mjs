// The civilian crowd of OpenCity src/game/combat/pedestrians.js, transcribed line for line without three.js, rigs, physics,
// fights, police, scripts, reactions, rides or bodies (none of which a civilian walker on the sidewalk graph touches), so the
// JS source of truth can run in node. Everything it calls is the real staged code: createSidewalkGraph, createPopulationSystem,
// selectPersonSpawn, itinerary, escapePath, pinnedPerson, recyclablePerson (population/index.js), approachCorner,
// keepWalkProgress, stepSidewalk, pedestrianMotion (population/motion.js), simulationBand and createSimulationScheduler
// (scheduler/index.js), pushToward and MOVE_DEFAULTS (GameSystems ai/steering.js), stepBody (ai/world.js), createRng
// (ai/math.js), DISTRICTS (game/city/districts.js) and lookFor's rollLook / lookRandom / lookSeed (game/people/appearance.js).
//
// Line references are pedestrians.js at the OpenCity commit stage.mjs reads. Departures, each mirrored by the C# port:
// - the physics raycast `blocked` is a host callback (the C# IObstacleQuery);
// - city.isLoaded, visibleAt and canCross are host callbacks; districtAt is the real world's (districts.js realDistrictAt);
// - flee plans its escape path at once (the JS queues it on scheduler.paths, drained in the same scheduler tick);
// - the scheduler runs with a fixed clock (`clock: () => 0`), so its time budget never cuts a tick short.

export function createCrowdHarness(mods, {
  laneGraph, curb, seed, ambient = 60, origin, plazaSpots = [], districts = null, canCross = () => true, blocked = () => false,
  visibleAt = () => true, isLoaded = null,
}) {
  const { createPopulationSystem, createSidewalkGraph, escapePath, itinerary, pinnedPerson, recyclablePerson, selectPersonSpawn } = mods.population;
  const { approachCorner, keepWalkProgress, pedestrianMotion, stepSidewalk } = mods.motion;
  const { simulationBand, createSimulationScheduler } = mods.scheduler;
  const { MOVE_DEFAULTS, pushToward } = mods.steering;
  const { stepBody } = mods.world;
  const { createRng } = mods.math;
  const { DISTRICTS, districtAt } = mods.districts;
  const { PEDESTRIAN_CAST, lookRandom, lookSeed, rollLook } = mods.appearance;

  const AMBIENT_SLOTS = 8, RESERVED_SLOTS = 4, STALL_SECONDS = 3;          // :33-47
  const TOTAL_SLOTS = ambient + RESERVED_SLOTS;                              // :42 (60 + RESERVED_SLOTS)
  const flatDistance = (a, b) => Math.hypot(a.x - b.x, a.z - b.z);
  const makePoint = (x, y, z) => ({ x, y, z });
  const city = { seed, real: Boolean(districts), districts, grid: { curb }, isLoaded };
  const scheduler = createSimulationScheduler({ clock: () => 0 });
  const graph = createSidewalkGraph(laneGraph, { curb });                    // :106
  const random = createRng(city.seed + 153).next;                            // :107
  const population = createPopulationSystem({ graph, scheduler, eligible: city.isLoaded, random, emit: () => {} });
  const initial = graph.nearest(origin);                                     // :111
  const lookFor = (id, generation, cast, role = null) =>                     // :119
    rollLook(lookRandom(lookSeed(id, (city.seed ^ generation * 7919) >>> 0)), cast, role);
  const actors = Array.from({ length: TOTAL_SLOTS }, (_, i) => {             // :169
    const reserved = i >= AMBIENT_SLOTS && i < AMBIENT_SLOTS + RESERVED_SLOTS;
    const castIndex = reserved ? i : i % AMBIENT_SLOTS;
    const id = `pedestrian-${i + 1}`;
    const cast = PEDESTRIAN_CAST[castIndex];
    const look = lookFor(id, 0, cast);
    const agent = {
      index: i, position: { ...initial.position }, moveConfig: MOVE_DEFAULTS, dead: false,
      intent: { velocity: { x: 0, z: 0 }, speed: 0, moving: false, face: 0 },
    };
    return {
      id, kind: 'pedestrian', root: { position: { ...initial.position } }, castIndex, cast, look, agent, yaw: 0,
      edge: initial.edge, visible: false, near: false, expired: true, reserved,
      fleeUntil: 0, reportUntil: 0, fightUntil: 0, crossing: null, fixture: null,
      rng: createRng((city.seed + i * 19) >>> 0),
    };
  });
  const byId = new Map(actors.map(actor => [actor.id, actor]));
  const ambientActors = actors.filter(actor => !actor.reserved);           // :208
  const visible = [], simulated = [];
  const steer = { agents: [], player: { active: false }, nav: null, tickDt: 0.05 };   // :212
  const prevObserver = { x: Infinity, y: Infinity, z: Infinity };
  let quality, context, nextJaywalk = 45, moving = false, seededQuality, needsTrim = false;
  let stallEvents = 0, destinationsReached = 0, hiddenDistance = 0, jaywalks = 0;
  let density = 1, rain = 0;                                                 // :352

  function index(actor) {                                                    // :230
    const { x, z } = actor.agent.position;
    scheduler.spatial.set(actor.id, x, z, actor);
  }
  function plan(actor) {                                                     // :235
    actor.route = itinerary(actor.goal, actor.edge.from, actor.rng.next, { center: context?.observer, radius: quality.far - 3 });
    actor.destination = actor.route.at(-1)?.to ?? actor.goal;
  }
  function dress(actor) { actor.look = lookFor(actor.id, actor.generation ?? 0, actor.cast); }   // :243

  function recycle(actor, position, edge, entry = null) {                    // :322
    Object.assign(actor.agent, { position, dead: false });
    const yaw = Math.atan2(edge.to.x - edge.from.x, edge.to.z - edge.from.z);
    Object.assign(actor.agent.intent, { velocity: { x: 0, z: 0 }, moving: false, speed: 0, face: yaw });
    Object.assign(actor, { edge, goal: edge.to, entry, yaw, expired: false,
      fleeUntil: 0, pace: 1.08 + 0.13 * (actor.agent.index % 3), social: null, activity: 'idle', activityUntil: 0, crossingWait: null,
      nextMove: 0, lastMove: null, idleUntil: 0, mode: 'wander', protected: false,
      crossing: null, fixture: null, reportUntil: 0, fightUntil: 0, panicSource: null, escape: [], sample: null,
      travelAttempted: false, groundSpeed: 0, distanceTravelled: 0, lackProgress: 0, generation: (actor.generation ?? 0) + 1 });
    dress(actor);
    plan(actor);
    actor.root.position = { x: position.x, y: position.y, z: position.z };
    scheduler.spatial.remove(actor.id);
  }

  const peopleCap = () => Math.round(quality.people * density);              // :353

  function trimTier(now, observer) {                                         // :355
    const live = ambientActors.filter(actor => !actor.expired).sort((a, b) =>
      flatDistance(b.agent.position, observer) - flatDistance(a.agent.position, observer));
    let excess = live.length - peopleCap();
    for (const actor of live) {
      if (excess <= 0) break;
      if (!actor.agent.dead && !pinnedPerson(actor, now)) {
        expire(actor);
        excess--;
      }
    }
    needsTrim = excess > 0;
  }

  function seedTier(observer, now) {                                         // :369
    const occupied = actors.filter(actor => !actor.expired);
    let remaining = peopleCap() - occupied.filter(actor => !actor.reserved).length;
    let leader;
    for (const slot of ambientActors) {
      if (remaining <= 0) break;
      if (!slot.expired) continue;
      const activityIndex = slot.agent.index === AMBIENT_SLOTS - 1
        ? 0
        : slot.agent.index - AMBIENT_SLOTS - RESERVED_SLOTS + 1;
      const spot = quality.people >= 24 && plazaSpots[activityIndex];
      if (spot && flatDistance(spot, observer) < quality.near + 4) {
        const point = makePoint(spot.x, city.grid.curb, spot.z);
        const { edge, position } = graph.nearest(point);
        recycle(slot, point, edge, position);
        Object.assign(slot, { activity: spot.mode, mode: spot.mode, activityUntil: now + 18, yaw: spot.yaw });
        occupied.push(slot);
        remaining--;
        continue;
      }
      if (leader && slot.agent.index % 5 === 4 && quality.people >= 12) {
        const { edge, agent, goal } = leader;
        const t = 0.85 / edge.length;
        const point = makePoint(agent.position.x - (edge.to.x - edge.from.x) * t,
          agent.position.y, agent.position.z - (edge.to.z - edge.from.z) * t);
        if (flatDistance(agent.position, edge.from) > 1.75 && flatDistance(point, observer) < quality.far - 2 &&
            occupied.every(actor => actor === leader || flatDistance(actor.agent.position, point) > 1.4)) {
          recycle(slot, point, edge);
          Object.assign(slot, { goal, route: [...leader.route], destination: leader.destination });
          slot.pace = leader.pace;
          occupied.push(slot);
          remaining--;
          continue;
        }
      }
      const spawn = selectPersonSpawn(graph.walks, occupied, observer, {
        inner: 4.5, outer: quality.far - 2, preferred: quality.near * 0.58, visible: () => false, eligible: city.isLoaded, random,
      });
      if (!spawn) break;
      const edge = slot.agent.index % 2 ? spawn.edge.to.links.find(link => link.id === spawn.edge.id) : spawn.edge;
      recycle(slot, spawn.position, edge);
      occupied.push(slot);
      leader = slot;
      if (quality.people >= 12 && slot.agent.index % 7 === 5 && !slot.entry) {
        slot.activity = 'phone';
        slot.activityUntil = now + 5 + slot.rng.next() * 4;
      }
      remaining--;
    }
  }

  function expire(actor) {                                                   // :427
    actor.expired = true;
    actor.visible = actor.near = false;
    actor.protected = false;
    actor.crossing = null;
    scheduler.spatial.remove(actor.id);
  }

  function chooseLOD(observer, now) {                                        // :515 (rig hand-over and drawing left out)
    const sorted = actors.filter(actor => !actor.expired && !actor.riding).map(actor => ({
      actor, distance: flatDistance(actor.agent.position, observer),
    })).sort((a, b) => a.distance - b.distance);
    visible.length = 0;
    simulated.length = 0;
    let civilians = 0;
    const live = [];
    for (const { actor, distance } of sorted) {
      const loaded = city.isLoaded?.(actor.agent.position) !== false;
      if (!loaded && !pinnedPerson(actor, now) && !actor.reserved) { expire(actor); continue; }
      actor.visible = loaded && distance < quality.far && (actor.protected || civilians < peopleCap());
      if (actor.visible && !actor.protected) civilians++;
      live.push({ actor, distance, loaded });
    }
    for (const { actor, distance, loaded } of live) {
      actor.hiddenSimulated = !actor.visible || !visibleAt(actor.agent.position);
      if (loaded && !actor.agent.dead && !actor.injury) simulated.push(actor);
      if (actor.visible) visible.push(actor);
      if (loaded && !actor.agent.dead && !actor.injury && (distance < quality.far || actor.crossing)) index(actor);
      else scheduler.spatial.remove(actor.id);
    }
    steer.agents = simulated.map(actor => actor.agent);
  }

  function nextLink(actor, panic, now) {                                     // :577
    const corner = actor.goal;
    if (panic) {
      if (actor.escape[0]?.from === corner) return actor.escape[0];
      return corner.links.filter(link => !link.crossing).reduce((best, link) =>
        !best || flatDistance(link.to, actor.panicSource) > flatDistance(best.to, actor.panicSource) ? link : best, null);
    }
    if (actor.route[0]?.from === corner) return actor.route[0];
    if (actor.destination === corner) {
      if (!actor.idleUntil) {
        if (!actor.reserved && !actor.fixture) destinationsReached++;
        const roll = !actor.reserved && !actor.fixture ? actor.rng.next() : 1;
        actor.activity = quality.people >= 24 && roll < 0.08 ? 'hail' : roll < 0.38 ? 'phone' : 'idle';
        actor.idleUntil = now + (actor.activity === 'hail' ? 3 : actor.activity === 'phone' ? 4 + actor.rng.next() * 5 : 0.6);
      }
      if (actor.idleUntil > now) return null;
    }
    actor.idleUntil = 0;
    actor.activity = 'idle';
    plan(actor);
    return actor.route[0];
  }

  function move(actor, dt, now) {                                            // :600 (civilian path)
    const { agent } = actor;
    const position = agent.position;
    if (!actor.guard && !actor.edge.crossing && actor.reportUntil > now && actor.reportUntil - now < 0.55) {
      actor.mode = 'report';
      return false;
    }
    if (actor.fightUntil > now) {
      actor.mode = 'fight';
      return false;
    }
    const panic = actor.fleeUntil > now;
    if (!panic && actor.activityUntil > now && actor.reportUntil <= now && !actor.scripted) {
      actor.mode = actor.activity;
      return false;
    }
    if (actor.entry) {
      if (flatDistance(position, actor.entry) > 0.06) {
        actor.mode = panic ? 'flee' : 'wander';
        pushToward(agent, steer, actor.entry, panic ? 3.35 : 1.2);
        stepBody(position, agent.intent, Math.min(dt, flatDistance(position, actor.entry) / Math.max(0.01, agent.intent.speed)));
        return true;
      }
      actor.entry = null;
    }
    if (flatDistance(position, actor.goal) < 0.04) {
      if (actor.crossing) {
        population.crossed();
        actor.crossing = null;
      }
      const link = nextLink(actor, panic, now);
      if (!link) {
        actor.mode = actor.activity ?? 'idle';
        return false;
      }
      if (link.crossing && !canCross(link.crossing)) {
        actor.crossingWait ??= now;
        const jaywalk = quality.people >= 24 && now >= nextJaywalk && now - actor.crossingWait > 5 &&
          !actor.fixture && !actor.reserved && !actor.hiddenSimulated && canCross(link.crossing, true);
        if (!jaywalk) {
          actor.mode = 'wait-crossing';
          return false;
        }
        nextJaywalk = now + 55;
        jaywalks++;
      }
      actor.crossingWait = null;
      if (actor.route[0] === link) actor.route.shift();
      if (actor.escape[0] === link) actor.escape.shift();
      actor.edge = link;
      actor.crossing = link.crossing;
      actor.goal = link.to;
    }
    const { goal, edge } = actor;
    const hiding = panic && actor.fleeUntil - now < 1.4 && !actor.crossing;
    if (hiding) {
      actor.mode = 'cower';
      return false;
    }
    actor.mode = panic ? 'flee' : actor.crossing ? 'cross' : actor.reportUntil > now ? 'report' : 'wander';
    const hurry = actor.social?.hurryUntil > now ? actor.social.hurry : 1;
    const speed = panic ? 3.35 : actor.crossing ? 2.2 : actor.pace * hurry * (1 + 0.18 * rain);
    pushToward(agent, steer, goal, speed);
    const velocity = approachCorner(position, agent.intent.velocity, goal, dt, speed);
    const next = stepSidewalk(position, keepWalkProgress(position, velocity, edge, speed), dt, edge);
    if (flatDistance(position, next) > 1e-6) {
      const knee = { ...position, y: position.y + 0.65 };
      if (!blocked(knee, { ...next, y: next.y + 0.65 })) Object.assign(position, next);
      else {
        const ux = (edge.to.x - edge.from.x) / edge.length, uz = (edge.to.z - edge.from.z) / edge.length;
        const lateral = (position.z - edge.from.z) * ux - (position.x - edge.from.x) * uz;
        const shift = Math.sign(lateral) * Math.min(Math.abs(lateral), speed * dt);
        const back = { x: position.x + uz * shift, y: position.y, z: position.z - ux * shift };
        if (Math.abs(shift) > 1e-6 && !blocked(knee, { ...back, y: back.y + 0.65 })) Object.assign(position, back);
      }
    }
    return true;
  }

  function flee(actor, from, now) {                                          // :753 (escape path planned at once)
    if (actor.fleeUntil <= now) {
      const target = actor.goal;
      const { position } = actor.agent;
      if (!actor.edge.crossing && (target.x - position.x) * (position.x - from.x) + (target.z - position.z) * (position.z - from.z) < 0) {
        actor.edge = actor.edge.to.links.find(link => link.id === actor.edge.id);
        actor.goal = actor.edge.to;
      }
      const start = actor.goal;
      actor.escape = [];
      actor.route = [];
      actor.destination = null;
      actor.idleUntil = 0;
      actor.escape = escapePath(start, from);
    }
    actor.activityUntil = 0;
    actor.panicSource = from;
    actor.fleeUntil = now + 5.2;
  }

  function present(actor, now) {                                             // :844
    const sample = actor.sample;
    if (!sample) return;
    const t = Math.max(0, Math.min(1, (now - sample.start) / sample.duration));
    const to = actor.agent.position;
    actor.root.position = { x: sample.from.x + (to.x - sample.from.x) * t, y: sample.from.y + (to.y - sample.from.y) * t,
      z: sample.from.z + (to.z - sample.from.z) * t };
  }

  scheduler.register('pedestrians', {                                        // :995
    rate: ({ observer }) => context && (context.active || (observer.x - prevObserver.x) ** 2 + (observer.y - prevObserver.y) ** 2 +
      (observer.z - prevObserver.z) ** 2 > 0.16 || context.refresh) ? quality.hz : 0,
    update(dt, now) {
      Object.assign(prevObserver, { x: context.observer.x, y: context.observer.y, z: context.observer.z });
      chooseLOD(context.observer, now);
      context.refresh = false;
      moving = context.active && simulated.length > 0;
      for (const actor of simulated) {
        const distance = flatDistance(actor.agent.position, context.observer);
        const band = actor.hiddenSimulated ? 'far' : simulationBand(distance, true, [quality.near, quality.far]);
        const hz = band === 'near' ? quality.hz : band === 'visible' ? Math.min(quality.hz, 10) : 5;
        if (actor.nextMove > now + 1e-8 && !actor.guard && !actor.reactor) continue;
        const elapsed = dt ? Math.min(0.35, now - (actor.lastMove ?? now - dt)) : 0;
        actor.lastMove = now;
        actor.nextMove = now + 1 / hz - 0.002;
        steer.tickDt = Math.max(0.016, elapsed);
        const position = actor.agent.position;
        const before = { ...position };
        present(actor, now);
        const attempted = elapsed > 0 && moving && move(actor, elapsed, now);
        actor.travelAttempted = attempted;
        const motion = pedestrianMotion(before, position, elapsed, actor.yaw);
        actor.yaw = motion.yaw;
        actor.groundSpeed = motion.speed;
        actor.distanceTravelled += elapsed * motion.speed;
        const civilian = !actor.reserved && !actor.fixture;
        if (civilian && actor.hiddenSimulated) hiddenDistance += elapsed * motion.speed;
        Object.assign(actor.agent.intent, { speed: motion.speed, moving: motion.moving, face: actor.yaw });
        if (attempted && motion.speed < 0.08) {
          if (civilian && actor.lackProgress < STALL_SECONDS && actor.lackProgress + elapsed >= STALL_SECONDS) stallEvents++;
          actor.lackProgress += elapsed;
        } else {
          actor.lackProgress = 0;
        }
        if (moving && elapsed) {
          actor.sample = { from: { ...actor.root.position }, start: now, duration: Math.min(elapsed, 1 / hz) };
        } else {
          actor.sample = null;
          actor.root.position = { x: position.x, y: position.y, z: position.z };
        }
        if (distance < quality.far || actor.crossing) index(actor);
      }
    },
  });

  function prepare(now, observer, active, nextDensity = 1, wetness = 0) {    // :1424
    rain = wetness;
    if (city.real) nextDensity *= DISTRICTS[districtAt(city, observer)].people;
    const changed = Math.round(quality.people * nextDensity) !== peopleCap();
    density = nextDensity;
    context = { now, observer, active, refresh: context?.refresh || context?.active !== active };
    if (changed || needsTrim || seededQuality !== quality) trimTier(now, observer);
    if (seededQuality !== quality) {
      if (!seededQuality || !active) seedTier(observer, now);
      seededQuality = quality;
    }
    return { actors: ambientActors, observer, config: { ...quality, people: peopleCap() }, visible: visibleAt, recycle };
  }

  return {
    graph, actors, visible, simulated,
    setQuality(next) {                                                       // :1417
      quality = next;
      if (context) context.refresh = true;
      scheduler.invalidate('pedestrians');
    },
    /** One frame: life.js tick's prepare, then the scheduler. */
    tick(now, observer, active = true, nextDensity = 1, wetness = 0) {
      const prepared = prepare(now, observer, active, nextDensity, wetness);
      scheduler.tick(now, { active, observer, population: prepared });
    },
    social: {                                                                // :1543
      hold(id, seconds, now, face = null, mode = 'talk') {
        const actor = byId.get(id);
        if (!actor || actor.guard || actor.scripted || actor.agent.dead || actor.fleeUntil > now || actor.fightUntil > now) return false;
        actor.activity = mode;
        actor.activityUntil = seconds > 0 ? now + seconds : 0;
        if (face) {
          const { x, z } = actor.agent.position;
          actor.yaw = actor.agent.intent.face = Math.atan2(face.x - x, face.z - z);
        }
        scheduler.invalidate('pedestrians');
        return true;
      },
      hurry(id, factor, until) {
        const actor = byId.get(id);
        if (!actor) return;
        actor.social ??= { look: null, lookUntil: 0, headYaw: 0, talk: 0, talkUntil: 0, hurry: 1, hurryUntil: 0 };
        actor.social.hurry = factor;
        actor.social.hurryUntil = until;
        actor.activityUntil = 0;
      },
      flee(id, from, now) {
        const actor = byId.get(id);
        if (!actor || actor.guard || actor.agent.dead) return false;
        actor.activityUntil = 0;
        flee(actor, makePoint(from.x, actor.agent.position.y, from.z), now);
        return true;
      },
    },
    stats: () => ({ ...population.stats(), stallEvents, destinationsReached, hiddenDistance, jaywalks }),
    lookFor,
  };
}
