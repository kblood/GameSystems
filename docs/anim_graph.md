# anim-graph: layered animation graph + character–vehicle interaction

`extensions/anim-graph` is an engine-agnostic animation graph for the canonical humanoid (the humanoid extension's
joint names; character frame +X = the character's left, +Y up, +Z forward). Everything works on flat typed-array poses and
allocates no objects per update; `three-binding.js` writes a pose onto any character that implements the humanoid
character contract (character-cc, character-vrm). Depends only on `humanoid`. No three.js import.

All motion content here is original: procedural avatar locomotion (avatar extension) and keyed actions authored in this
repo (`vehicle-actions.js`). No mocap, no animation library data.

## Pieces

| Module | What |
| --- | --- |
| `skeleton.js` | `createSkeleton(rig)` from avatar `prepareRig()`: heads, parents, limb table; `fk`, `fkFrom` |
| `pose.js` | `createPose()` = `{ q: Float32Array(J*4), root: Float32Array(3) }`; `blendPose`, `addPose`, `diffPose`, `mirrorPose`, canonical conversion |
| `masks.js` | per-bone masks (`MASKS.upperBody` feathered into the spine, `arms`, `legs`, `head`, `fingers`, …), `createMask`, `combineMasks` |
| `clip.js` | `bakeClip` (pose, root motion, effector tracks, events, markers, curves, `.mirrored`), `sampleClip`, `eventsBetween`, `fromAvatarClip` (avatar procedural clips → baked, with `foot_plant_l/r` events) |
| `keyed.js` | `bakeKeyed(skel, spec)`: actions written as pelvis / wrist / ankle / angle keys, posed by the runtime IK while baking, so one spec fits every body |
| `nodes.js` | `clipNode`, `blend1D` (speed-matched), `blend2D` (gradient band), `fnNode`; samples share one normalised phase |
| `state-machine.js` | states, `when` conditions, triggers, exit time, one-shot `next`, sync groups (foot phase carried over), crossfade curves / inertialization / snap, timeline events |
| `inertial.js` | per-joint quintic offset decay (inertialization), root as a decaying vector |
| `additive.js` | spring-driven additive deltas: breathing, lean, recoil, flinch |
| `ik.js` | two-bone limb IK with pole + end orientation, hand frames, finger grips, look-at, ground-following feet |
| `warp.js` | motion warping as an eased offset curve |
| `action.js` | action runner (anchors, warp, contact/plant/look IK with weight ramps, events) and paired actions |
| `approach.js` | steer a root onto an interaction point at locomotion speed |
| `graph.js` | `createAnimator`: state machine + override/additive layers + additives + action + game IK + tiers |
| `tiers.js` | `ANIM_TIERS` |
| `three-binding.js` | `bindCharacter(character)` → `{ apply(pose), place(position, quaternion, pose) }` |
| `vehicle-actions.js` | keyed vehicle actions + `bakeVehicleActions(skel)` |

### Animator

```js
import * as AG from './vendor/extensions/anim-graph/index.js';
const skel = AG.createSkeleton(prepareRig(character.restHeads()));
const loco = AG.blend1D({ samples: [{ clip: idle, at: 0 }, { clip: walk, at: walk.speed }, { clip: run, at: run.speed }], param: 'speed', matchSpeed: true });
const sm = AG.createStateMachine({ states: { move: { node: loco, sync: 'feet' }, hit: { node: AG.clipNode(hit), next: 'move' } },
  transitions: [{ from: '*', to: 'hit', trigger: 'hit', blend: 0.1 }] });
const anim = AG.createAnimator({ skeleton: skel, stateMachine: sm, tier: 'HIGH',
  layers: [{ name: 'aim', mask: AG.MASKS.upperBody, weight: 0, source: aimNode }] });
const bind = AG.bindCharacter(character);
// per frame
sm.set('speed', v); anim.update(dt); bind.apply(anim.pose); bind.place(rootPos, rootQuat, anim.pose);
```

`anim.additives.recoil(1)`, `.flinch(x, z)`, `.lean(lat, fwd)`, `.breathe(rate, depth)`; `anim.setLayerWeight(name, w, fade)`;
`anim.setIK(effector, target, w, pole)`, `anim.lookAt(p, w)`, `anim.setGround(hl, hr, w)`.

### Actions, anchors and motion warping

An action clip lives in an *action space*: for vehicles the car's local frame (driver door on −X). Markers on the clip:

- `align` `{ t, anchor, effector = 'root'|hand|hips, axes, offset, from }`: at `t` the effector must be on the anchor. The
  runner measures the baked effector there and adds a warp key; the offset eases in over `[from, t]`. The first key is
  the real start root minus the authored one, so an action starts wherever locomotion left the character.
- `contact` `{ effector, anchor | '@grab', t0..t3, offset, rot: [fingers, back], grip, pole }`: two-bone IK onto the
  live anchor with a trapezoid weight (`t0→t1` in, `t2→t3` out). Anchors are read every frame (a swinging door handle,
  a turning steering wheel).
- `plant` `{ effector, t0..t3 }`: pin the foot where the baked clip has it at `t1` (no sliding while turning).
- `look` `{ anchor, t0..t3 }`.

```js
const seat = createVehicleAnchors(json).forSeat('driver'), st = { doorFraction: 0, steer: 0 };
anim.playAction(actions.enter, { anchors: seat.provider(st), frame: { position, quaternion } /* car world transform, read each frame */,
  from: { position: rootPos, yaw }, onEvent: e => { if (e.name === 'door_open') … }, then: 'move' });
// per frame: st.doorFraction = anim.runner.curve('door'); door visual from the same number; anim.update(dt)
```

`createPairedAction(leaderRunner, followerRunner, { leaderClip, followerClip, anchors, frame })` shares one timeline:
the leader's `@grab` contacts target the follower's exposed joint (upper chest), and whatever the leader's hands cannot
close pulls the follower's root (`meta.follow` weights). After the leader finishes, the follower runs on its own clock.

### Vehicle anchors

`extensions/vehicle/anchors.js` reads `export/vehicles/<asset>.anchors.json` (`gamesystems.vehicle-anchors.v1`), generated
for all five cars by `node extensions/vehicle/tools/derive_anchors.mjs` (`--check` in the tests) from the GLB door bounds,
the door hinges in `<asset>.vehicle.json`, `<asset>.seats.json` and a small tuning table (steering wheel placement, the
Tolvan's step, grab handle and handle height). Per seat: `handle`, `innerHandle` (door-mounted, swung by
`doorFraction`), `sill`, `floor`, `seat` (hip joint target), `roofEdge`, `approach` + `approachYaw`, `exitPoint`, `pedals`,
`wheel` (driver; `wheelL/wheelR` grips turn with `steer`), `step`/`grab` (truck; fall back to sill/roof edge elsewhere).
`forSeat(id).mirror` says to play the `.mirrored` clip (front passenger).

### Vehicle actions (vehicle-actions.js)

| Clip | Length | Events |
| --- | --- | --- |
| `vehicle_enter` (driver) / `_passenger` | 5.25 s | door_handle_grab, door_open, door_release, foot_in, seat_contact, door_close, door_latch, done |
| `vehicle_drive_idle` / `vehicle_ride_idle` | 4 s loop | — (hands on `wheelL/wheelR`) |
| `vehicle_exit` / `_passenger` | 4.2 s | door_unlatch, door_open, foot_out, stand, door_close, door_latch, done |
| `vehicle_jack` (attacker) | 3.2 s | door_handle_grab, door_open, grab, release, done (`meta.enterFrom` to chain into enter) |
| `vehicle_jacked` / `_passenger` (victim) | 5.2 s | grabbed, release, fall_land, recovered, done |

Each clip carries a `door` curve (fraction 0..1) the game drives the door visual and anchors with.

## Quality tiers

| Tier | Contact IK | Look / foot ground | Fingers | Additives | Blends | Rate |
| --- | --- | --- | --- | --- | --- | --- |
| HIGH | hands + feet | yes | yes | yes | inertialized | every frame (far: 30 Hz) |
| MEDIUM | hands | no | yes | yes | inertialized | every frame (far: 20 Hz) |
| LOW | none (baked pose + root warp) | no | no | no | crossfade ×0.6 | every frame (far: 15 Hz) |
| MINIMAL | none | no | no | no | crossfade ×0.35 | 30 Hz (far: 8 Hz); held frames report `changed = false` |

Per-character cost, µs per 60 Hz update (`node webxr-demo/scripts/anim-graph-bench.mjs`, node 24, one desktop core; excludes
the bone write and skinning):

| Tier | locomotion animator | enter car | seated idle | far locomotion |
| --- | --- | --- | --- | --- |
| HIGH | 8.2 | 6.5 | 1.7 | 4.1 |
| MEDIUM | 5.6 | 5.2 | 1.7 | 1.9 |
| LOW | 4.9 | 2.0 | 1.7 | 1.2 |
| MINIMAL | 1.6 | 2.0 | 1.7 | 0.4 |

Allocation: `tests/anim-graph-alloc.test.js` holds every tier under 64 B per runner update; the heap sampling profiler
shows ~16 B (one boxed number at the call boundary). `Math.hypot` is avoided on purpose: V8 does not inline it and boxes
its result.

## Review page

`npm run sync` (with `CONTRACTS_DIR`), then `npx vite --port 5491` in `webxr-demo` and open
`http://localhost:5491/anim-graph.html` (`?car=halden_suv&act=jack&anchors&tier=LOW&cam=rear`). Scenarios: walk up +
enter, enter, seated idle (steering sweep), exit, enter → idle → exit, carjack (driver), passenger enter, passenger
pull-out. Replay, pause/step, speed 0.05–1×, timeline scrub (deterministic re-simulation), tier, anchor + IK target
overlay, camera presets. `node scripts/anim-graph-review-shots.mjs --car aster_sedan,halden_suv --act enter --cam side,rear --step 0.25`
writes image sequences to `test-results/anim-graph/`. The car models have no steering wheel node; the page draws a stand-in
rim at the anchors' wheel.

## Review status (image sequences, looked at frame by frame)

- Aster: enter, exit, passenger enter (mirrored), carjack and passenger pull-out read correctly: handle grab with the
  door following the hand, roof-edge hand while ducking in, seat contact, door pulled shut, hands on the wheel. Stiff:
  a strong forward hunch while ducking in (~2.1 s), and the victim's throw out of the seat (2.4 → 2.8 s) is a fast root
  slide rather than a stagger.
- Halden: the same enter clip fits (warped to the taller sill and seat); reads as well as the Aster.
- Tolvan: the high-cab entry works mechanically (handle, step, grab handle, seat), but the trailing leg stretches back
  into a near split while the hips climb (0.4–2.0 s). It needs an authored truck climb.

## Not done yet (full P6)

An authored truck climb (Tolvan), rear seats (anchors exist; clips need the front-seat fold on the Vireo), bail-out at speed, NPC carjacks driven by AI,
police extraction, interrupting an action mid-way (shot, car drives off) with hand-off to hitreact, entering a moving or
damaged car (jammed door), save/load mid-action, OpenCity integration.
