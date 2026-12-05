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
| `ik.js` | two-bone limb IK with pole + end orientation (limit-aware with `createLimitIK`), hand frames, finger grips, look-at, ground-following feet |
| `limits.js` | joint limits: `limitsFor(skel)` resolves the humanoid profile (`humanoid/joint_limits.js`) on one rig; swing-twist clamp, per-tier views |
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

The car models have no steering-wheel node, so the hands target the anchors' `wheelL` / `wheelR` points on the wheel
circle (`vehicle/anchors.js`, turned by `steer`); games draw their own rim there (the review page draws a stand-in).

## Joint limits

`extensions/humanoid/joint_limits.js` holds the default anatomical profile (degrees, left side; right side mirrored),
engine- and rig-free. `limitsFor(skel)` (`limits.js`) resolves it once per skeleton against the rig's rest geometry (bone
directions, the elbow / knee hinge axes and rest bends), so the same profile fits every body the humanoid bone maps
retarget onto; `createJointLimits(skel, { overrides, scale })` takes per-rig tweaks (`{ leftHand: { twist: [-30, 30] } }`,
`null` to unlimit a joint).

| Joint | Model | Range (deg) |
| --- | --- | --- |
| spine / chest / upperChest | cone + twist | flex 30/28/24, extension 20/18/15, side ±20/18/15, twist ±20/20/18 |
| neck / head | cone + twist | flex 45/30, extension 40/35, side ±35/25, twist ±60/50 |
| clavicle (`*Shoulder`) | cone + twist | protraction 20 / retraction 15, elevation 30 / depression 10, twist ±15 |
| shoulder (`*UpperArm`) | cone from straight out to the side | forward 135 / back 80, up 100 / down 112, twist ±95 |
| elbow (`*LowerArm`) | hinge | flexion −5..150 (absolute, rig rest bend subtracted), side ±5, pronation / supination ±100 |
| wrist (`*Hand`) | cone + twist | palm flexion 80 / extension 70, radial 22 / ulnar 35, twist ±20 (the rest rolls the forearm) |
| hip (`*UpperLeg`) | cone from straight down | flexion 130 / extension 30, abduction 60 / adduction 30, twist ±45 |
| knee (`*LowerLeg`) | hinge | flexion −5..150, side ±10 (the shin is not perpendicular to the hinge axis), twist ±30 |
| ankle (`*Foot`) | cone + twist | dorsiflexion 42 / plantarflexion 50, toe in/out ±20, inversion / eversion ±25 |

Swing-twist: a joint's parent-relative rotation is split about its rest bone direction. Cones clamp the swing (log-map
angles toward the flex and side directions) to a per-quadrant ellipse; hinges clamp the turn about the rig's hinge axis
and the small off-axis wobble independently, so knees and elbows bend one way only. Twist is clamped last; a wrist hands
twist beyond its range to the forearm (pronation) and keeps the hand's world rotation. Clamps take last frame's realised
twist as a reference, so a hand turning past ±180° stays clamped on the same side instead of flipping.

Where limits apply:

- **Bake**: `bakeKeyed` clamps every baked frame (default on; `{ limits: false }` bakes raw).
- **IK** (`createLimitIK`, HIGH / MEDIUM): `solveLimb` turns the pole about the reach axis to the nearest bend direction
  that keeps shoulder / hip, elbow / knee and (with a requested hand orientation) the wrist inside, starting from last
  frame's turn and relaxing back toward the requested pole (bounded steps + bisection, ≤ 8 trial solves; most frames 1–2).
  If nothing fits, the upper joint is clamped and the lower one re-aims at the target. The pole of last frame is blended in
  when the requested pole nears the reach axis, so an elbow / knee does not flip across.
- **Final pass**: after blending, warp, look-at, contacts and game IK, one clamp pass over the tier's limited joints
  (`animator` and stand-alone `runner`; FK is refreshed only when something was clamped). `animator.limitsHit` /
  `limitExcess`, and with `reportLimits = true` a per-joint `limitReport` (excess before clamping, rad).
- Off-screen / far characters that the animator skips cost nothing; a frame whose joints are well inside their limits
  takes a fast path (one dot product + one twist test per joint, no trig).

`animator.setLimits(on)` / `runner.setLimits(on)` toggle at runtime; `createAnimator({ limits: false })` builds without.
The hitreact ragdoll keeps its own tuned symmetric physics cones (`ragdoll.js`); the test suite checks their centres and
twist stay inside this profile.

## Quality tiers

| Tier | Contact IK | Look / foot ground | Fingers | Additives | Blends | Joint limits | Rate |
| --- | --- | --- | --- | --- | --- | --- | --- |
| HIGH | hands + feet | yes | yes | yes | inertialized | all joints, limit-aware IK | every frame (far: 30 Hz) |
| MEDIUM | hands | no | yes | yes | inertialized | all joints, limit-aware IK | every frame (far: 20 Hz) |
| LOW | none (baked pose + root warp) | no | no | no | crossfade ×0.6 | limbs (shoulder…ankle) | every frame (far: 15 Hz) |
| MINIMAL | none | no | no | no | crossfade ×0.35 | knees + elbows | 30 Hz (far: 8 Hz); held frames report `changed = false` |

Per-character cost, µs per 60 Hz update (`node webxr-demo/scripts/anim-graph-bench.mjs [--no-limits]`, node 24, one
desktop core shared with other build lanes, so ±1 µs noise; excludes the bone write and skinning):

| Tier | locomotion | enter car | seated idle | far locomotion | limits off: locomotion / enter / seated / far |
| --- | --- | --- | --- | --- | --- |
| HIGH | 9.8 | 12.2 | 3.3 | 4.8 | 8.7 / 8.5 / 1.7 / 4.2 |
| MEDIUM | 6.9 | 9.5 | 3.1 | 2.4 | 5.9 / 5.2 / 1.7 / 1.9 |
| LOW | 5.9 | 3.7 | 3.7 | 1.7 | 4.9 / 2.1 / 1.7 / 1.2 |
| MINIMAL | 2.0 | 2.8 | 2.3 | 0.6 | 1.7 / 2.1 / 1.7 / 0.4 |

The limits cost ~1 µs per animated character, ~4 µs during an entry on HIGH / MEDIUM (the pole search runs while the hand
is oriented on the handle and roof edge).

Allocation: `tests/anim-graph-alloc.test.js` holds every tier under 64 B per runner update (seated idle, limits on); the
heap sampling profiler shows ~16 B (one boxed number at the call boundary), the same with and without limits. Hot paths
pass doubles through typed scratch arrays instead of call arguments or return values: V8 boxes a double at the boundary
of any call it does not inline (that cost the limit pass ~120 B per update before). `Math.hypot` is avoided for the same
reason. Known: the action runner itself still allocates ~0.5 KB per update while a keyed action with contacts plays
(weight arguments to `solveLimb` / `applyGrip` / `qslerp`, independent of the limits); a few seconds per entry.

## Review page

`npm run sync` (with `CONTRACTS_DIR`), then `npx vite --port 5491` in `webxr-demo` and open
`http://localhost:5491/anim-graph.html` (`?car=halden_suv&act=jack&anchors&tier=LOW&cam=rear`). Scenarios: walk up +
enter, enter, seated idle (steering sweep), exit, enter → idle → exit, carjack (driver), passenger enter, passenger
pull-out. Replay, pause/step, speed 0.05–1×, timeline scrub (deterministic re-simulation), tier, anchor + IK target
overlay, camera presets. `node scripts/anim-graph-review-shots.mjs --car aster_sedan,halden_suv --act enter --cam side,rear --step 0.25`
writes image sequences to `test-results/anim-graph/` (`--limits off` for the raw bakes without the limit pass, `--markers`
for the violation markers, `--out <folder>`, `--port`). The car models have no steering wheel node; the page draws a
stand-in rim at the anchors' wheel.

Joint limits on the page: **Joint limits: on/off** switches both the bakes (clamped / raw) and the runtime pass (re-simulated
from 0, so a scrubbed frame compares directly); **Limit markers** shows a sphere on each limited joint that is outside:
with limits off, how far the raw pose is outside (yellow > 1.5°, orange > 6°, red > 15°, larger = further); with limits on,
what the final clamp pass still had to correct this frame (the IK already solved inside). The readout names the count
and worst joint. `window.__review.setLimits(on)`, `setViolations(on)` and `violations()` drive it from scripts.

## Review status (image sequences, looked at frame by frame)

- Aster: enter, exit, passenger enter (mirrored), carjack and passenger pull-out read correctly: handle grab with the
  door following the hand, roof-edge hand while ducking in, seat contact, door pulled shut, hands on the wheel. Stiff:
  a strong forward hunch while ducking in (~2.1 s), and the victim's throw out of the seat (2.4 → 2.8 s) is a fast root
  slide rather than a stagger.
- Halden: the same enter clip fits (warped to the taller sill and seat); reads as well as the Aster.
- Tolvan: the high-cab entry works mechanically (handle, step, grab handle, seat), but the trailing leg stretches back
  into a near split while the hips climb (0.4–2.0 s). It needs an authored truck climb.

### Joint limits before / after (A6b)

`--limits off` vs `--limits on` with `--markers`, Aster and Tolvan, side + rear, every 0.5 s (enter, exit, carjack,
passenger pull-out, passenger enter, seated idle). Worst joint outside its limits (raw) → still corrected by the final
pass (limits on):

| Clip | Aster raw → on | Tolvan raw → on |
| --- | --- | --- |
| enter | 5–6 joints, left arm over the head into the roof (shoulder red) → 1 joint, wrist 9° | 6 joints, wrist 161° → 2, ankle 32° (planted step foot) |
| exit | arm thrown overhead, wrist bent back → 1 joint, neck 9° | upper arm 80° → wrist 28° |
| carjack (attacker + victim) | wrist 97° → victim ankle 28° | ankle 100° → ankle 42° |
| passenger pull-out | wrist 112° → victim ankle 35° | wrist 106° → ankle 37° |
| passenger enter | wrist 63° → wrist 34° | wrist 126° → ankle 32° |
| seated idle | wrist 5° → wrist 5° | 0 → wrist 3° |

What the images show: with limits on the roof-edge hand during entry and exit is a bent arm gripping the frame above
the head instead of an arm crossed over the head; the seated steering hands stay on the rim; the knees and elbows never
bend backward. Remaining: planted feet of a dragged victim and of the Tolvan step still need up to ~40° of ankle clamp
(the foot visibly rolls off flat instead of the ankle breaking); the head comes close to the door frame while ducking
in (no collision with the car body); the Tolvan climb still needs its own clip, and the victim's throw is a root slide.

## Not done yet (full P6)

Foot placement that respects the ankle limit on planted feet (turn the plant target instead of clamping after), body–car
collision while ducking in, an authored truck climb (Tolvan), rear seats (anchors exist; clips need the front-seat fold on the Vireo), bail-out at speed, NPC carjacks driven by AI,
police extraction, interrupting an action mid-way (shot, car drives off) with hand-off to hitreact, entering a moving or
damaged car (jammed door), save/load mid-action, OpenCity integration.
