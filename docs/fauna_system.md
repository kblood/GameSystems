# Fauna system (`extensions/fauna`)

Real-world animals that live in a game world and react to the player: cats, dogs, city birds, rats and squirrels, farm
animals in pens, and deer, foxes and rabbits at the edges. The core is an engine-free simulation the host steps with `dt`
and reads; drawing is the host's job (OpenCity draws creature-kit real-species GLBs from it). MIT.

Tests: `cd webxr-demo && node --test tests/fauna-core.test.js`.

```
species.js      behaviour data per species, per-tier budgets, zone table, cue names     (pure data)
temperament.js  threat, fear, trust, comfort radius, body language, HUD hint             (pure functions)
zones.js        rect, circle, strip and polygon wander zones; a pen is bounded
population.js   planPopulation(): deterministic spawn list within the tier budget, stable keys
core.js         createFaunaSystem(): perception, states, locomotion, pet / feed, leash, follow, hits
rng.js          seeded streams
index.js        re-exports + default faunaExtension(options)   (host lifecycle)
```

## The calm-approach mechanic

Each animal has per-individual traits (boldness, curiosity, drawn from the species ranges) and three live values:
**fear**, **trust** (tameable species only) and a curiosity drive.

- **Fear rises** with the player's pace (a slow walk is fine, a run is not), how fast and how *directly* they close in,
  noise (footsteps, shouting), and crowding inside the **comfort radius**. Crouching cuts the person's threat to 40 %.
  Vehicles that are fast and closing, and noises (gunshot ~60 m, explosion ~120 m, horn ~25 m) add to it; a noise is an
  instant startle.
- **Fear decays** while nothing threatens, faster the calmer the scene: someone moving about, still (or nobody near), or
  crouched (fastest). Bold individuals settle faster and rise slower.
- **Trust** shrinks the comfort radius (a cat from 3 m to 0.6 m) and damps every threat term. A calm person nearby earns
  up to half trust by habituation; feeding (+30 % of the remaining) and petting (+18 %, more for bold animals) earn the
  rest.
- Thresholds: **alert** at 0.25 (stops, watches), **wary** at 0.4, **back off** at 0.5 (retreats at a walk; hisses or
  barks when crowded), **bolt** at 0.75 (flees; birds fly). A flight ends when fear is below 0.3 and the animal is past
  its flee distance; it then **hides** (rests, wary) for a few seconds.
- A tameable animal that is not afraid becomes **curious** when the player stands still or crouches within 9 m
  (curiosity x (0.4 + trust), +0.15 crouched, +0.15 with food) and walks up to stop within reach. That is the intended
  way in: approach slowly, stop a couple of metres off, crouch, wait.
- **Pet** needs fear below 0.35 and the player within reach (cat 0.9 m, dog 1.1 m, +0.3 m); **feed** tolerates fear up to
  0.55 and 0.9 m more distance. Trying while it is scared fails: fear +0.35, it warns and backs off.
- A **fed dog follows** the player for four minutes (keeps up at a walk or run, waits when they stop; `dismiss(id)` ends
  it). A **stray cat remembers**: spawn with a `key` and pass the saved `memory()` back to a new system, and the same cat
  keeps its trust, feed and pet counts.
- **Farm and wild animals are fear-only**: no trust, no pet or feed; the HUD hint says to keep your distance.

Reference distances (flight initiation, for tuning): urban pigeons 2-3 m, sparrows 3-4 m (Møller 2008); squirrels
4-6 m; deer 30-60 m and foxes 12-30 m in suburban areas (Stankowich 2008 review; Blumstein 2006). Domestic cat and dog
comfort radii follow handbook approach guidance (approach side-on, stop at 2-3 m, crouch, let the animal come; Bradshaw
2012; Horwitz & Mills 2009).

## Core API

```js
import { createFaunaSystem, rectZone, planPopulation } from './extensions/fauna/index.js';
const fauna = createFaunaSystem({ seed: 1, quality: 'high', emit: (type, detail) => bus.emit(type, detail),
  ground: (x, z) => terrainHeight(x, z),          // optional: y of the ground
  blocked: (x0, z0, x1, z1) => wallBetween(...),  // optional: true if a step is blocked (steers around it)
  memory: savedMemory });                          // optional: stray memory from a previous session
fauna.addZone(rectZone({ id: 'yard-3', kind: 'yard', min: [10, 4], max: [22, 14] }));
const cat = fauna.spawn({ species: 'cat', position: [12, 0, 6], zone: 'yard-3', key: 'yard-3:cat:0',
  clipSpeeds: { walk: 0.37, run: 0.83 } });      // the rendered clips' speeds, so playback never skates
fauna.setPlayer({ position, velocity, crouched, noise, food });   // every frame
fauna.setVehicles([{ position, velocity }, ...]);                  // every frame (nearby cars)
fauna.noise({ position, kind: 'gunshot' });                        // gunshot | explosion | horn | shout | crash
fauna.step(dt);
```

Per animal (read only): `x, y, z, heading` (faces `(sin h, cos h)`: three.js `rotation.y = h` for a model facing +Z),
`speed`, `gait` (`idle | sit | lie | eat | walk | run | fly`) and `rate` (clip playback rate, capped at `maxRate`, default
2.5), `state`, `cue` and `expression` (below), `fear`, `trust`, `vocal` (last cue), `follow`, `altitude` (birds).

Interaction: `interactable(playerPos, { food })` returns the animal a context key would act on, its `action` (`pet`,
`feed`, or `null` for fear-only species), whether it is `ready`, and a `hint` (`{ code, text }`: `pet`, `feed`, `closer`,
`crouch`, `slow`, `back-off`, `fleeing`, `wild`, `wait`). `interact(id, action)` returns `{ ok, reason }`; `dismiss(id)`;
`hit(id, { kind, direction, strength })` knocks the animal down with a cry, then it limps away (it is never removed: a
host that wants more may do so). `memory()` returns the stray memory to persist.

Events: `fauna:spawn`, `fauna:despawn`, `fauna:state` `{id, from, to}`, `fauna:flee`, `fauna:vocal`
`{id, species, cue, sound, position}` (cue `warn | calm | greet | hurt`; sound the species' name for it: hiss, purr,
bark, yelp, coo, ...), `fauna:pet` / `fauna:feed` `{id, ok, reason?|trust}`, `fauna:follow` `{id, following}`,
`fauna:hit`.

## Body language

`bodyLanguage(spec, {fear, trust, state})` gives a cue (`relaxed, friendly, curious, alert, wary, afraid`) and
continuous expression values in creature-kit's `ComposerExpression` ranges: `ears` -1 flattened back .. +1 pricked,
`tail` -1 tucked .. +1 raised, `wag` 0..1, `crouch` 0..1, `head` -1 low .. +1 high. A cat greets tail-up and never wags;
a dog's friendly ears soften back while it wags. `FAUNA_CUE_CLIPS` names the baked clip per cue (`idle`, `idle-happy`,
`idle-alert`, `idle-fear`); a renderer cross-fades between them.

## Leashes, pens, birds

- `spawn({ leash: { anchor: () => [x, y, z], length: 1.8 } })`: walks beside the owner (anchor) when they move, sniffs
  around within the leash when they stop, never leaves the leash circle, and cowers behind the owner instead of bolting.
- `spawn({ perch: { y: 1.04, radius: 0.45 } })`: a raised resting spot at the spawn point (a garden wall, a doorstep, a
  bin lid). Calm, the animal rests there (sit, lie, idle) instead of wandering; it jumps down when it bolts, backs off or
  walks up to the player (`agent.perch.on` false, `agent.y` drops to the ground in about a quarter second), and once calm
  again it walks back and hops up. `agent.lift` is the height above the ground it is drawn at.
- A zone of kind `pen` (or `bounded: true`) keeps its animals inside even while they flee.
- Flying species (pigeon, sparrow) take off when they bolt, climb to 3-8 m, glide down at a landing point past their
  flee distance and settle.

## Tiers and population

`FAUNA_BUDGETS` caps live animals per class (`pet / urban / farm / wild`) per tier: minimal 2/4/6/1, low 4/8/10/2,
mid 8/14/16/4, high 14/24/24/6. Animals beyond the tier's `simRadius` from the focus (the player) step every fourth call
with the accumulated time; `excess()` lists animals over budget or past `cullRadius`, farthest first, for the host to
despawn. `planPopulation({ zones, tier, seed, center, radius })` returns a deterministic spawn list within budget, using
`ZONE_FAUNA` (yard: cats; sidewalk: pigeons, a cat, a dog; park: squirrels, pigeons, dogs, sparrows; alley: rats and
cats; field and woods: rabbits, foxes, deer) or a zone's own `fauna: [[species, weight], ...]` (a pen's sheep). Flock
species come in groups of 3-6. Every spawn has a stable `key` and `seed`.

## Determinism

Each animal draws from its own seeded stream (seed + id + key); a step is sliced into substeps of at most 0.1 s, so the
same seed and inputs give the same world whatever the frame rate.

## Bird flocks (`flock.js`)

The core simulates each animal on its own with fear and trust: right for a cat or a dog, too much for sixty pigeons.
`createBirdFlocks()` is the cheap path for city birds. A flock shares its decisions (where to wheel, when to land), and each
bird keeps only its position, a small routine and its wing and head pose.

```js
import { createBirdFlocks, BIRD_BUDGETS } from './extensions/fauna/index.js';
const flocks = createBirdFlocks({ seed, ground: (x, z) => h, floor: (x, z) => roofOrGround, emit });
flocks.addFlock({ species: 'pigeon', count: 8, area: { min: [x0, z0], max: [x1, z1] }, key: 'plaza' });
flocks.addFlock({ species: 'gull', count: 4, perches: [[x, y, z], ...], area: { center: [x, z], radius: 12 }, key: 'quay' });
flocks.setPeople([{ position, velocity }, ...]);   // the player and nearby walkers
flocks.setVehicles([{ position, velocity }, ...]);
flocks.noise({ position, kind: 'gunshot' });       // gunshot | explosion | horn | crash
flocks.step(dt);
for (const b of flocks.birds) draw(b);             // x y z yaw pitch bank wing fold head headFwd scale mode act
```

- **Ground**: idle, walk with the pigeon head-bob (thrust, then hold), peck. A walker inside a couple of metres makes
  them hurry aside on foot.
- **Flush**: a person inside the flight-initiation distance (pigeon 1.2 m + 1.3 m per m/s of the person's pace toward
  the bird: about 3 m for a walker, 8 m for a sprinter, who flushes them at once), a car passing within 3.5 m + 0.22 m
  per m/s at 3 m/s or more, a gunshot within 70 m (gulls 90 m), an explosion within 150 m. Flockmates follow within
  0.06-1 s, nearest first, so a flock goes up as a ripple, not in one frame. Event `fauna:flush` `{flock, species,
  position, cause}`.
- **Flee and circle**: climb away from the threat to cruise height (pigeons 4-9 m, gulls 8-18 m), always over the host's
  `floor(x, z)` height field (roofs, containers, trees), then wheel over open ground (or over the roofs where it is
  built up all round).
- **Land**: once the area has been quiet for 4 s and they have been up 7-16 s (gulls 14-40 s, never longer than 40 / 80
  s), each bird picks a spot away from people standing in the area, comes in on a 1-in-2.5 glide slope, flares with
  braking beats and folds its wings. Event `fauna:land`.
- **Gulls** perch (one bird per perch point), take turns soaring on a wide circle with long glides and slow beats, and
  ignore a walker below a perch more than 2.5 m up.
- `BIRD_BUDGETS` (live birds per tier): minimal 20, low 30, mid 44, high 60.

`hit(id, { harm: false })` on the core is the harmless variant: no knock-down, no limp; the animal warns (bark, hiss) and
bolts away from the blow, or cowers behind its owner when leashed. Event `fauna:hit` with `harm: false`.

## Drawing birds and leashes (`extensions/fauna-view`)

three.js is passed in (`{ THREE }`), so the extension has no three import of its own.

- `buildBirdMesh(kind, { detail })`: a procedural low-poly pigeon (260 triangles near, 96 far) or herring-type gull, from
  published proportions (rock dove span 0.66 m; gull 1.36 m). Per vertex: the spread pose, the folded pose, the pivot
  (shoulder or neck) and the part. Original geometry, CC0 with the code.
- `createBirdRenderer({ THREE, parent, capacity: { pigeon, gull }, castShadow })`: every bird of a species in one
  instanced draw per level (near, far). The vertex shader beats and folds the wings, pitches the head (peck, head-bob)
  and tucks the legs from one instanced vec4 per bird; one program for every species and level (and one depth program
  for shadows). Frustum and distance culling per bird. Pigeons get a stable plumage morph each (blue-bar, checker, pale,
  red, dark) through the instance colour.
- `createLeashLines({ THREE, parent, capacity, radius, color, style })`: every leash in one draw, a thin flat strap (4 sides, 32 triangles a leash; `style: 'line'` for 1-px lines, which vanish against dark walls at a few metres); a slack leash sags to about its rope
  length (`leashCurve`), a taut one runs straight.

Tests: `webxr-demo/tests/fauna-flock.test.js` (flocks, the harmless hit, meshes, leashes, the renderer's packing).
