# Browser physics backend spike

Keep cannon-es in production while building a Jolt host adapter. Jolt is the leading migration candidate for heavy vehicles and dense traffic. Its 25:1 collision result matched the zero-restitution momentum reference, CCD stopped the thin-barrier probe, and the 200-car idle step dropped below the Chrome timer's resolution for most frames. Rapier is a viable fallback if adapter simplicity or tighter hitch error wins out. This spike exercises engine-level benchmark shims and a native Jolt rig. The full GameSystems host adapters and vehicle-dynamics parity runs remain open, so the results do not yet justify a production cutover.

## Reproduce

From the repository root with Node 24 and Google Chrome installed:

```powershell
npm --prefix webxr-demo install
node webxr-demo/scripts/physics-spike.mjs
node webxr-demo/scripts/physics-spike-chrome.mjs
```

[Node results](physics_backends_node.json) and [Chrome results](physics_backends_chrome.json) were recorded on Windows with a Ryzen 7 5700G. Chrome 158 reported ANGLE D3D11 on an NVIDIA GeForce RTX 3080 Ti. The WebGL probe verifies the browser's GPU path. Physics runs on the CPU. All simulations use 120 Hz, one thread, and fixed initial conditions. The scale fixture contains the 185 boxes from OpenCity commit `aea2557`, seed 1704, expanded into individual static bodies. OpenCity uses compound chunk bodies. The timings therefore characterize this fixture and do not estimate OpenCity's full frame time.

## Collision results

Node and Chrome reproduced the collision numbers below to the displayed precision. Scenes 1–5 use frictionless boxes with zero requested restitution. Axial overlap is the maximum overlap of adjacent bodies projected onto the initial line using nominal half-lengths. It includes a step's approach distance before solver correction and can overstate physical contact manifold depth. Peak energy here means translational kinetic energy. The JSON files preserve per-body displacement, speed, and the other recorded fields.

| Scene and metric | cannon-es 0.20.0 | Rapier 0.21.0 | Jolt 1.1.1 |
| --- | ---: | ---: | ---: |
| 1. 30 t truck at 30 km/h into three 1.2 t cars, truck speed lost after 2 s (m/s) | 0.974 | 0.961 | 0.904 |
| 1. Car travel after 2 s (m) | 14.94 / 15.22 / 16.91 | 14.87 / 15.34 / 16.28 | 14.66 / 14.63 / 14.46 |
| 1. Peak overlap (mm) / late lateral speed of leading pair (m/s) | 38.09 / 0.00007 | 29.89 / 0.04274 | 27.78 / 0.00208 |
| 2. 1.2 t car at 50 km/h into stationary truck, truck Δv (m/s) / displacement after 2 s (m) | 0.633 / 1.239 | 0.543 / 1.066 | 0.534 / 1.048 |
| 2. Car final signed velocity (m/s) | −1.940 | +0.304 | +0.534 |
| 3. 40 kN sustained wall push for 5 s, peak overlap (mm) / peak late speed (m/s) | 11.45 / 0.00004 | 4.58 / 0.479 | 5.02 / 0.0982 |
| 3. Peak linear energy / total input work (kJ) | 10.56 / 12.19 | 10.03 / 11.35 | 10.28 / 12.12 |
| 4. Box tractor and trailer, brake plus lateral force, peak articulation (deg) / anchor error (mm) | 30.21 / 3.203 | 30.23 / 0.012 | 18.19 / 0.318 |
| 5. Ten-car chain, final speed range (m/s) / peak axial overlap (mm) | 1.302–1.519 / 97.22 | 1.311–1.562 / 0.20 | 1.349–1.423 / 30.09 |
| 6. 200 km/h compact proxy versus 25 mm wall, CCD off / on | crossed / unavailable | stopped / stopped | crossed / stopped |
| 8. Scenario 1 state hash, two repeats in each runtime | 72d9d609 | 75e42a7c | f14d4e05 |

For scene 1, perfectly inelastic momentum sharing predicts 7.440 m/s after all three cars join the truck, a loss of 0.893 m/s. Sequential impacts and separation allow different final speeds. None of the three runs exceeded the starting linear energy. Scene 2 predicts 0.53419 m/s for both bodies at zero restitution. The corresponding ideal truck travel is 1.049 m after the initial 0.5 m gap closes. The truck speed errors were approximately 18.5%, 1.7% and 0.002% for cannon-es, Rapier and Jolt. cannon-es produced a measurable rebound. In scene 3 all poses and velocities stayed finite, while Rapier's lower overlap came with the largest late velocity fluctuations. Scene 4 produced articulation without a full jack-knife. The Jolt box hinge also leaves adjacent body collision enabled, whereas the other box hinges disable it, so articulation magnitudes are weak evidence for engine ranking. For scene 5 the equal-speed momentum reference is 1.389 m/s. Scene 6 uses a 0.30 m long 1.2 t proxy to expose tunneling at this timestep. Rapier also stopped it with CCD off in this particular placement. Scene 8 tests the final state of scene 1 only.

## Scene 7. Scaling and idle time

Median / p95 milliseconds per world step. The active phase runs 360 samples after 120 warm-up frames. Time spent issuing the drive impulses, rendering, and evaluating raycast wheels is excluded. The idle phase cancels forward motion and allows 600 frames for natural sleep before measuring. Chrome timing has approximately 0.1 ms granularity here. Idle cost is the arithmetic mean across 360 frames.

| Cars | cannon Node | Rapier Node | Jolt Node | cannon Chrome | Rapier Chrome | Jolt Chrome |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 50 | 2.264 / 9.175 | 0.412 / 0.757 | 0.275 / 0.454 | 1.3 / 1.8 | 0.4 / 0.5 | 0.3 / 0.4 |
| 100 | 4.341 / 9.334 | 0.749 / 1.188 | 0.615 / 0.905 | 1.3 / 2.4 | 0.5 / 0.7 | 0.5 / 0.7 |
| 200 | 9.111 / 17.815 | 1.222 / 1.977 | 1.261 / 1.989 | 3.3 / 5.6 | 0.8 / 1.6 | 1.1 / 1.3 |

| Cars | cannon Chrome idle ms / asleep | Rapier Chrome idle ms / asleep | Jolt Chrome idle ms / asleep |
| ---: | ---: | ---: | ---: |
| 50 | 0.312 / 50 | 0.181 / 21 | below timer resolution / 50 |
| 100 | 0.390 / 100 | 0.271 / 37 | 0.0006 / 100 |
| 200 | 0.694 / 200 | 0.549 / 73 | 0.0006 / 200 |

At 200 active cars, observed Node process RSS was 102.3 / 139.6 / 156.3 MB for cannon-es / Rapier / Jolt. That is a sequential process measurement and includes prior engines, allocator retention and GC effects. The corresponding deltas from immediately before each 200-car world were 19.1 / 8.5 / 0.3 MB. Chrome reported 17.0 / 35.8 / 59.7 MB of JS heap and deltas of 6.7 / 2.6 / 5.5 MB. Browser JS heap does not measure WASM linear memory. Use isolated process runs and explicit WASM heap instrumentation before making a memory-budget decision.

## Packages and browser deployment

Sizes are decimal MB for the published production entry, raw / gzip level 9, before bundling. Load time is one observed import and initialization in Node / local Chrome with a fresh browser session. Cannon is imported statically and its startup is outside this timer. Browser timings include local dev server work and are unsuitable as estimates of production network latency.

| Package | Tested release / latest observed release | License | Entry raw / gzip | Load Node / Chrome |
| --- | --- | --- | ---: | ---: |
| cannon-es 0.20.0 | 2022-08-12 / same | MIT | 0.346 / 0.075 MB | static import |
| @dimforge/rapier3d-compat 0.21.0 | 2026-09-25 / same | Apache-2.0 | 4.340 / 1.644 MB | 126 / 198 ms |
| jolt-physics 1.1.1 | 2026-10-23 / 1.1.2 on 2026-11-21 | MIT | 3.232 / 0.919 MB | 203 / 365 ms |

Jolt 1.1.2 was under two weeks old on the test date. Rapier's compat entry embeds a 3.082 MB WASM binary. Jolt's separately fetched alternative ships a 0.970 MB JS loader and 2.024 MB WASM file. Single-thread builds ran without cross-origin isolation. Jolt offers pthread builds that require browser SharedArrayBuffer access through COOP/COEP and compatible resource headers. The tested Rapier compat package exposes no threaded entry. cannon-es is plain JS and needs neither WASM nor isolation. [Jolt package and builds](https://github.com/jrouwe/JoltPhysics.js), [Rapier JavaScript changelog](https://github.com/dimforge/rapier.js/blob/master/CHANGELOG.md), [cannon-es releases](https://github.com/pmndrs/cannon-es/releases).

The latest cannon-es release is substantially older than the active Jolt and Rapier JavaScript lines. cannon-es has direct access to JS objects and the existing adapter. Rapier presents ergonomic world, body and collider descriptors, event queues and explicit world cleanup. Jolt gives control over layers, step listeners, construction settings and WASM allocation lifetime. Its generated bindings require explicit ownership rules, especially when constructors return reference-counted or borrowed objects. The optional Babylon Havok binary is distributed as MIT and qualifies on license. It was omitted from the benchmarks to focus on the three requested primary candidates. [Babylon Havok license](https://github.com/BabylonJS/Babylon.js/blob/master/packages/tools/babylonServer/public/havok/LICENSE), [Babylon Havok integration documentation](https://doc.babylonjs.com/features/featuresDeepDive/physics/havokPlugin/).

## Jolt native vehicle option

A separate native `VehicleConstraint` probe used six wheels on a 12 t tractor and four on an 18 t trailer, with a vertical hinge, ray collision testers and powered differentials on the two rear tractor axles. In both runtimes the two rigs reached six and four simultaneous wheel contacts respectively, the tractor reached 9.374 m/s, and its horizontal travel was 55.81 m over the 12-second drive, steer and brake sequence. This verifies multi-axle construction and traction in the tested JavaScript package. The native probe does not quantify yaw, hitch error, trailer brake performance or frame cost. A production truck would need pitch/roll articulation limits for slopes, trailer braking and separate tuning of suspension, torque and tires. Each vehicle constraint also adds a native step listener that must be cleaned up on despawn. [Jolt wheeled vehicle example](https://github.com/jrouwe/JoltPhysics.js/blob/main/Examples/vehicle_wheeled.html).

## Migration plan

1. **Host adapter, 4–6 engineering days.** Add a Jolt adapter implementing all existing shapes, compound offsets, group/mask filtering, hold/release, mass and inertia updates, raycasts, one-step forces, impulses and lifecycle. Deliver contacts after stepping, preserve both orientations of the callback and include pre-impact relative speed at the contact point. Confirm normal impulse availability in the binding and document any reduced-mass estimate. Add opt-in capabilities for joint creation/removal, per-body CCD, position/velocity iteration overrides, activation and sleeping. Define behavior for engines without each feature. Run the existing bottle, grasp and vehicle contact cases plus shape and cleanup parity tests.
2. **Vehicle-dynamics, 3–5 days.** Keep the existing wheel solver for the first parity pass. Exercise it through the real adapter with the 30 t crashes and add axle and hitch capabilities above rigid bodies. Verify self-filtered wheel rays, terrain normals, chassis pose interpolation and towed-body collision filtering. Start native Jolt as a separate truck experiment so its tire and suspension tuning can be compared on the same road course.
3. **OpenCity integration, 3–5 days.** Put engine selection behind `createCityPhysics`, preserve the compound city layout, and replace direct Cannon handle access in player and pedestrian integration with adapter operations. Switch between 120 Hz full simulation near the player, reduced wheel rays/updates for midrange traffic, and coarse lane-following plus sleep or body removal for distant traffic. Promote before impact becomes possible, transferring all linear and angular state. Parked vehicles should cease wheel work while asleep.
4. **Browser and gameplay validation, 2–4 days.** Profile real traffic and compound colliders at 50, 100 and 200 vehicles. Check browser startup, memory lifetime, contacts, streaming handoff and 72/90 Hz WebXR frame budgets on the target headset. Sweep trailer tire grip, brake bias and steering to exercise jack-knifing. Track persistent creep by mass ratio and verify tunneling sensitivity across starting offsets and barrier thicknesses.

The estimate is **12–20 engineering days** for a Jolt production candidate behind an engine switch, with an additional **4–7 days** for a native Jolt vehicle parity experiment. These are engineering estimates. Major risks are collision-filter mapping, reentrant contact listeners, WASM ownership, XR device CPU headroom, and preserving handling across swaps between simulated and lane-following traffic.
