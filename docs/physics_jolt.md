# Jolt host physics

GameSystems can construct a Jolt or cannon-es world behind the [host physics contract](../extensions/host/physics.js). The WebXR demo defaults to cannon-es. Add `?physics=jolt` to the room, vehicle lab, vehicle damage demo, zombie lab or fire lab URL to select Jolt 1.1.1. Jolt loads its MIT-licensed single-threaded WASM only when selected. The browser build runs without a worker or cross-origin isolation.

```js
import { createPhysics, preloadPhysics } from './extensions/host/physics-backends.js';

await preloadPhysics('jolt'); // Optional warm-up. Concurrent calls share initialization.
const physics = await createPhysics({ backend: 'jolt', tier: 'medium' });
const chassis = physics.addBody({ type: 'box', size: [2.4, 1.6, 6] }, 12000,
  { position: [0, 1.2, 0] },
  { centerOfMass: [0, -0.25, 0], solverIterations: { velocity: 16, position: 4 } });
physics.setCCD(chassis, true);
physics.step(1 / 60);
physics.dispose();
```

`createPhysics` defaults to `backend: 'cannon'` and accepts an existing Cannon world through `world`. Consumers with their own accumulator can call `stepFixed(dt)` for one exact step. `step(dt)` accumulates time in 1/120 s increments by default, consumes at most eight substeps and clamps each frame contribution to 80 ms. Use one stepping method per world. `onPreStep` runs once before each Jolt substep. Contacts are dispatched after native simulation and before `onStep`. Removing a body from a contact handler also removes its joints. Call `dispose()` on every independently created world, including test fixtures. The initialized module is shared for the lifetime of the JS context.

## Shapes and rigid body controls

- `box`, `sphere`, `cylinder` and `capsule` use metres. A capsule's `height` measures the straight portion between hemisphere centres. An array of shapes forms a compound. Each shape can specify a local `offset` and quaternion `orientation`.
- Static `trimesh` takes flat XYZ vertices and optional triangle indices, or arrays of triples. Wind triangles toward the collidable face. Static `heightfield` takes a rectangular grid of `heights[z][x]` and an optional `elementSize` (default 1 m). Jolt triangulates this grid. Cannon uses its native heightfield. Cannon's trimesh collision support varies by dynamic shape. Sphere–trimesh and ray queries are supported, and box–trimesh collision is unavailable.
- Body and ray filters use bilateral bit groups and masks. Rays return the closest accepted hit with world point, surface normal, distance and fraction. `ignore` skips one body.
- `kinematic: true` creates a velocity-driven kinematic body. `hold(handle, target)` queues a kinematic move on Jolt for the next substep, so moving geometry can push dynamic bodies. Cannon applies the target immediately. `release` applies a pending target before restoring dynamic motion and the last mass set through `setMass`.
- `addJoint(a, b, options)` supports `type: 'hinge' | 'hitch' | 'point' | 'fixed' | 'coneTwist'`. Pivots and axes are expressed in the body frame. Specify `collideConnected: true` to allow contacts between connected bodies. Jolt hinges accept `minAngle` and `maxAngle` in radians. Cannon honours the ragdoll `maxForce` option. Jolt uses its native hard limits.
- `centerOfMass` gives the desired body-local centre of mass while the public pose remains at the body origin. `inertia` gives the diagonal moments in kg·m² about the centre of mass, aligned with the body axes. The override survives `setMass`. With no override, each engine calculates inertia from its shape model.
- `isSleeping`, `sleep` and `wake` control activation. `suspendBody` and `resumeBody` allow unjointed transient Jolt bodies to leave and reenter the broadphase.

## Tiers and capabilities

| Jolt tier | Velocity iterations | Position iterations |
| --- | ---: | ---: |
| `low` | 6 | 1 |
| `medium` | 10 | 2 |
| `high` | 16 | 4 |

World options `velocityIterations` and `positionIterations` override the tier. For a heavy chassis or heavily loaded trailer, set `solverIterations: { velocity, position }` at creation or call `setSolverIterations` on a moving body. Zero uses the world default. `allowSleep`, `sleepTimeLimit` and `sleepSpeedLimit` control world sleep. Jolt uses a world sleep delay and point-speed threshold. Cannon also supports body-specific `sleepTimeLimit`. Jolt supports `maxBodies`, `maxBodyPairs`, `maxContactConstraints` and `tempAllocatorSize` as world capacity options.

| Capability flag | Jolt | Cannon |
| --- | --- | --- |
| `ccd` | Per-body linear cast, opt-in for fast movers | Unavailable |
| `solverIterations` | Per-body velocity and position overrides | World velocity iterations only |
| `centerOfMass` | Explicit body-local offset | Unavailable |
| `inertia` | Diagonal override | Diagonal override |
| `hingeLimits` | Native min/max angle | Unavailable |
| `solvedContactImpulse` | Unavailable in the 1.1.1 JS binding | Opt-in through `collisionImpulse` |

Jolt reports approach speed at a contact point and copies the point, normal, body-local equivalents, velocity and spin before the solver. By default the normal impulse is estimated as approach speed times reduced mass. With `collisionImpulse: true` on either body, Jolt uses its native pre-solve manifold estimate when positive. It reports at most one event per orientation per body pair per substep above the speed threshold. Cannon's opt-in path can also report follow-up solver impulses. The host contract has no world snapshot or restore API. Vehicle checkpoints serialize their own state.

## Verification and remaining parity work

Run `npm run sync` and `node --test tests/physics-conformance.test.js` from `webxr-demo`. In a worktree under `temp`, set `CONTRACTS_DIR` to the existing NightfallContractsWebXR-interaction checkout before syncing for hitreact and gore tests. The conformance suite passed nine Jolt cases and eight Cannon cases. Cannon skipped the CCD case.

A Node run substituted Jolt for the adapter factory in the existing vehicle, vehicle-dynamics, vehicle-damage, hitreact, gore, effects and system-bridge tests. The run translated Cannon-specific setup and diagnostics to equivalent host operations and discarded worlds after each test. It passed 182 of 189 cases. The original expectations were retained.

| Existing test | Jolt result |
| --- | --- |
| Every tier climbs kerbed 14° and 20° slabs | HIGH did not follow the expected grade on the 14° slab at 10 m/s. |
| HIGH accelerates, upshifts and brakes | The stop missed the 7–13 m window. |
| Steady-state steering at 13 m/s | Yaw rate fell below 0.35 rad/s. |
| A flat front-left pulls left, lowers the ride and lengthens a 100 km/h stop | HIGH missed the lateral drift assertion. |
| Dynamic and kinematic tiers transfer full pose and momentum | Strict equality exposed single-precision velocity rounding. |
| Equal-time irregular chunks preserve state through tier changes | The promotion check exceeded its double-precision position tolerance. |
| Cannon additive queries, force and impulse | Its 1e-9 ray-point tolerance exceeds the precision of the single-precision Jolt build. |

Cannon's raw adapter tests also inspect Cannon world, body and material fields. The shared conformance tests cover their portable behaviour. The targeted default-backend run passed 255 cases and skipped the Cannon CCD case. The full default test run reported a separate checked-in checkpoint golden-vector failure. The Vite production build completed. Browser playback, OpenCity integration and XR device performance remain outside these test results.

In a local Node 24 probe, 200 stationary box chassis on a shared floor were all asleep after 600 steps. Mean elapsed time across 3,000 further 120 Hz steps was approximately **0.0022 ms** in Jolt and **0.50 ms** in Cannon. This includes adapter dispatch and world stepping. Rendering and wheel queries were excluded. Jolt allocator usage after each disposal stayed within 24 bytes across 101 create, step and dispose cycles with compound bodies and fixed joints. The upstream bindings and browser build options are documented by [JoltPhysics.js](https://github.com/jrouwe/JoltPhysics.js).
