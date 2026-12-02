# Vehicle dynamics

`extensions/vehicle-dynamics` adds a rigid chassis to cars registered with `extensions/vehicle`. The core owns ignition, signed drive direction, throttle, brakes, fuel and battery settlement, lights, and moving parts. Dynamics owns suspension, tires, transmission ratio, chassis pose, damage, and seat occupancy. A fuel or power cutoff partway through a tick reduces that tick's motor output to the supported interval.

## Host setup

```js
import { createHost } from './extensions/host/index.js';
import { createCannonPhysics } from './extensions/adapters/physics-cannon.js';
import vehicle from './extensions/vehicle/index.js';
import vehicleDynamics from './extensions/vehicle-dynamics/index.js';
import asterSeats from './export/vehicles/aster_sedan.seats.json' with { type: 'json' };

const physics = createCannonPhysics();
const host = createHost({ physics });
const core = await host.load(vehicle);
const drive = await host.load(vehicleDynamics);

physics.addBody({ type: 'box', size: [80, 0.2, 200] }, 0, {
  position: [0, -0.1, 0],
}, { group: 1, contacts: false });
core.add('aster', { position: [0, 0, -20] });
drive.add('aster', { seats: asterSeats, terrainMask: 1 });
core.start('aster');
core.setControls('aster', { throttle: 0.8, brake: 0, steer: 0, gear: 1, handbrake: false });

function frame(dt, observerPosition) {
  drive.updateLOD(observerPosition);
  host.update(dt);
  const chassis = drive.state('aster');
  const gameplay = core.state('aster');
  // Use chassis.position/quaternion for the model root.
  // Use chassis.wheels for hub positions and gameplay.parts for the hinges.
  return { chassis, gameplay };
}
```

In standalone code, pass `{ vehicle: core, physics, emit }` to `createVehicleDynamicsSystem()`. Call `drive.step(dt)` once per frame. The core automatically excludes attached cars from its regular `step(dt)`, so unmanaged cars can still advance through that call. To unregister a car, call `drive.remove(id)` before `core.remove(id)`.

The host or standalone dynamics update is the world clock at 120 Hz. Pass `stepPhysics(fixedDt)` for a custom world driver. Cannon uses its additive `stepFixed(fixedDt)` by default, which advances exactly one tick and delivers the adapter's usual contact and step reports. Run other fixed-step world systems via this callback or adapter hooks. Call the world step only through this path when using dynamics. Force application precedes the world tick. Contact and pose updates follow it. `dt` is in seconds, and a single frame advances at most `maxFrameDt` seconds, 0.25 by default.

Rigid tiers use the host's optional world-space `applyForce` and `raycast` methods, plus body creation, pose, velocity, removal, and contact reports. The adapter also exposes `applyImpulse` for game code. The required base host interface is unchanged. For a minimal-only world, `createVehicleDynamicsSystem({ vehicle: core, quality: 'minimal' })` works without a physics adapter. A ray-capable world is needed for safe exits.

## Tiers and cost

| Tier | Suspension and tire update | Rays per car per frame at 60 FPS | Base ms/frame | Current intact ms/frame | Current FL flat ms/frame |
| --- | --- | ---: | ---: | ---: | ---: |
| HIGH | Four wheel samples at 120 Hz, longitudinal wheel inertia, lateral slip angle, friction circle | 16 | 1.558 | 1.436 | 1.281 |
| MEDIUM | Four wheel samples at 60 Hz, direct longitudinal force and lateral slip damping | 8 | 0.971 | 1.013 | 0.811 |
| LOW | Two axle samples at 30 Hz, shared contact plane per axle and arcade lateral grip | 2 | 0.673 | 0.651 | 0.500 |
| MINIMAL | Core bicycle model with a ground ray at 120 Hz, zero rigid bodies | 2 | 0.268 | 0.232 | 0.232 |

On flat roads the rigid tiers cast one suspension ray per sample while parked or below 0.5 m/s and add a lookahead ray while moving. MEDIUM and LOW reuse contact samples between tire updates. They refresh at 120 Hz on inclines and grade transitions when a car can travel more than a tire radius between scheduled samples. All three rigid tiers advance collisions and settle drive permission at 120 Hz. The table excludes entry and exit queries.

The Node v24.6.0 benchmark on an AMD Ryzen 7 5700G ran 12 constantly driven cars on a flat Cannon track with automatic punctures disabled. The table reports the median of five runs of 360 frames after 120 warmup frames per run, including core settlement and world stepping. The base revision is `e654d33` with intact tires. The flat run applies a front-left puncture to each car at spawn and uses a one-tick deflation time. Ray counts were identical in all three conditions. Timing varied across repeated runs, and the flat run changes car speeds and paths. The [test report](vehicle_dynamics_test_report.md) records the earlier ramp and reverse-speed benchmarks.

```powershell
cd webxr-demo
npm run sync
node scripts/vehicle-dynamics-bench.mjs
```

The host's global quality caps the automatic tier. Call `updateLOD(observerPosition)` to select by distance or `setTier(id, 'high')` to pin a car to any tier, even above the cap. `setTier(id, null)` resumes automatic selection. Standalone callers can set the cap with `setQuality(tier)`. Tier names accept upper or lower case. Default boundaries are 25 m, 60 m, and 130 m, with a 5 m hysteresis on either side. Use `lodDistances` and `lodHysteresisM` to tune them.

Switching between rigid tiers keeps the same body. MINIMAL stores the exact position, orientation, linear velocity, and angular velocity at the switch and transfers them to a new body on promotion. During the kinematic interval, the bicycle model drives forward motion and heading. A ray-capable world lets MINIMAL match ride height and tilt to nearby ground up to 30° using the terrain mask. It still has no body, springs, or wall collision response. Set `terrainMask: 0` for a MINIMAL traffic route that supplies its own elevation or needs zero terrain queries. Residual motion decays when there is no support hit.

## Vehicle configuration and state

- `add(id, options)` attaches an existing core car. Options include `tier`, `seats`, `tuning`, `motion`, `group`, `mask`, `terrainMask`, `exitMask`, and `userData`. The default body group is 8. Body, wheel and exit masks default to all groups. Set a terrain mask to keep wheel rays on surfaces intended to support cars.
- `state(id)` provides the ground-origin model pose, centre-of-mass velocity, angular velocity, signed forward speed, automatic gear, RPM, steering angle, motor force, per-wheel contact and slip, tire condition, chassis damage, and seat occupants. Position is in metres, linear velocity is in m/s, angular velocity is in rad/s, and force is in N. `driveForceN` measures available motor force at grounded drive wheels before grip limiting. Core state still exposes its bicycle-model speed bounds, legacy RPM and shared gameplay fields.
- `body(id)` returns the opaque chassis handle, or `null` in MINIMAL. Fetch it again after promotion or checkpoint restore. Games can pass it to the adapter to apply an impulse.
- `remove(id)` detaches the core, removes the body and clears seat claims. `dispose()` detaches all cars and the contact listener.

Dynamics reads tuning and the seat layout from the core car's validated definition. Pass `add(id, { tuning, seats })` to override those fields. For legacy callers configuring a car without a definition, supply matching `massKg` and `wheelbase` to the core when overriding dynamics. The default `ASTER_DYNAMICS` tuning is exported as data. The Aster has a 1,530 kg chassis, 2.82 m wheelbase, 1.834 m track, and 0.34 m wheel radius. Springs use a 0.26 m rest length, 0.17 m maximum compression and 0.16 m droop, a 34,000 N/m spring rate, and a 4,500 N·s/m damper. The anti-roll rate is 7,800 N/m and can be set to zero.

The torque curve is a list of increasing `[rpm, Nm]` points. Five forward ratios, a reverse ratio, final drive, transmission efficiency, and RPM thresholds govern the driven axle and automatic shifting. `reverseLimitMps` defaults to the vehicle core limit of 12 m/s (43.2 km/h) and accepts lower positive values. Rigid tiers fade reverse motor torque near that speed. This preserves physical momentum from gravity, impacts, and game impulses. MINIMAL applies the limit inside the bicycle integrator. The HIGH tier solves virtual tread speed and longitudinal slip from wheel inertia and torque. Rear handbrake combines extra braking with reduced rear grip. Body drag is quadratic in planar speed.

Automatic shifting goes up at `shiftUpRpm`, or earlier once the next gear would deliver at least as much drive force at the current speed (and stay above `shiftDownRpm`), so a shift point above the engine's torque fall-off cannot pin the car in a gear that barely beats drag. Shift points should still sit near the power peak: the Vireo's was 6,700 rpm against a torque curve that reaches zero at 7,200, and it topped out at 238.6 km/h instead of 275.9 until the shift point moved to 6,300.

### Static friction hold

A braked tire that is nearly stopped (contact-patch speed under 0.2 m/s) sticks to the road instead of creeping at the slip speed that its slip stiffness needs to carry the load. In every rigid tier the tire then acts as a stiff damped bristle in the contact plane: the longitudinal and lateral anchor deflection integrates the patch velocity, the force is `-(k x + c v)` with the natural frequency of one wheel's share of the mass at 14 rad/s, and it is capped by the static friction limit `load * grip * staticGripScale` (default 1.1) and by what the brake can carry (the pedal or handbrake force minus the drive force it also has to absorb). Past the cap the bristle slides, and above 0.6 m/s the tire is released into the normal slip model (hysteresis, so it does not chatter). Releasing the brake or applying more drive than the brake absorbs releases the hold at once, so launching from standstill is unchanged.

Foot-brake pedal force acts on all four tires, the handbrake on the rear pair only: it ignores `handbrakeGrip`, which models the lower sliding grip of a locked rear tire, but the rear share of the weight limits it. Measured on the Aster and the Halden (the two behave alike): the foot brake holds 45 degrees on dry asphalt and 37 degrees at `grip` 0.7 (wet asphalt), either way round; the handbrake alone holds 35 to 37 degrees dry facing uphill and 21 to 23 degrees dry facing downhill, and on wet asphalt 24 to 25 degrees uphill and 17 degrees downhill, which is the 30 % grade a parking brake is rated for. Beyond those angles the car slides. `staticGripScale` is an optional tuning key (positive, default 1.1); old `vehicle.json` files do not need it. Set `downforce` above zero to add force along the chassis down axis proportional to speed squared.

Set `rearDrive` (0 to 1, default 0) to move that share of drive torque to the rear axle; 1 is rear-wheel drive and the gearbox then reads engine speed from the rear tires. The chassis collider is an upper box over a belly box. `chassisClearance` (default 0.55) is the fraction of `chassisSizeM` height below the upper box, `chassisBelly` (0.24) is the belly height as a fraction of that height, and `chassisBellyLength` (0.5) is the belly length as a fraction of the wheelbase. The defaults reproduce the car colliders. A tall vehicle such as the Tolvan truck lowers the upper box so the cab and box ends are solid. See [vehicle_truck.md](vehicle_truck.md).

Cargo from the vehicle core increases the operating mass in every tier. The fixed tick updates the rigid body through the host adapter's optional `setMass` method. Adapters without it recreate the chassis with the same pose and velocities when the payload weight changes. The solver uses the loaded mass for suspension and tires while keeping the authored centre of mass. `state(id).massKg` reports combined chassis and payload mass.

### Road geometry

The chassis uses two boxes within the envelope set by `chassisSizeM` and `chassisOffsetM`. The higher underside at the bumpers gives the tires room to climb, and a lower central section preserves contact with shorter obstacles. Wheel and axle samples project the tire radius onto the support plane. Lookahead lets suspension start loading at an upcoming grade or step, and extra spring force past full compression supports the chassis while the visual wheel stays within its travel.

Put the ramp's low end toward approaching traffic, include the ramp and road in the terrain mask, and connect the high end to a deck or continuous road when the route calls for a crest. The Aster tests use a 0.15 m curb, and 14° and 20° ramps with a 0.15 m entry lip. Higher ledges, hard landings, and walls can still contact the chassis and trigger damage.

## Tire damage

The four tire IDs are `FL`, `FR`, `RL`, and `RR`, also exported in `WHEEL_NAMES`. Each tire starts intact. Damage accumulates on a 0–1 scale. At 0.25 it punctures and loses pressure linearly over four seconds, including while parked. A flat becomes a bare rim after 12 cumulative seconds of driving at 2 m/s or more. Rigid tiers count wear while the wheel is grounded. Damage of 0.90 or more goes directly to rim from any earlier stage.

- `wheelAt(id, worldPoint, radius?)` returns the nearest wheel ID within the given distance of its hub, or `null`. The default distance is 1.25 times the nominal tire radius. It uses sampled suspension hubs where available and estimated hubs otherwise, including in MINIMAL.
- `damageTire(id, wheel, { amount, point, cause } = {})` applies normalized damage in `[0, 1]` and returns the resulting tire state. The default amount is the puncture threshold. `point` is an optional world-space hit position and `cause` is a string that defaults to `'damage'`.
- `repairTires(id)` restores all four tires and returns their states.
- `state(id).tires` is keyed by wheel ID in every tier. Each entry contains `state` (`intact`, `punctured`, `flat`, or `rim`), `damage`, `pressure` (0–1), `deflateSeconds`, `flatDriveSeconds`, `radiusM`, `radiusScale`, and `radiusDropM`.

Route a world-space hit between dynamics steps using the wheel ID returned by `wheelAt`.

```js
const wheel = drive.wheelAt('aster', hitPoint);
if (wheel) drive.damageTire('aster', wheel, { point: hitPoint, cause: 'bullet' });
```

`vehicle:tire-punctured`, `vehicle:tire-flat`, and `vehicle:tire-rim` report entry into the named stage. Each payload has `id`, `wheel`, the tire state fields, `amount`, `point`, and `cause`. Automatic transitions use cause `'deflation'` or `'wear'`, amount zero, and a null point. An immediate jump to rim emits the rim event.

Override durations, thresholds, and the `flat` and `rim` profiles through `tuning.tireDamage`. The profiles interpolate from intact as pressure drops, reducing radius, grip, and tire stiffness. A flat uses 78% of the nominal radius and 26% of grip, and a rim uses 61% and 8%. Added rolling resistance acts at the impaired wheel's contact patch, so the car can pull toward that side. The reduced radius lowers the chassis and the grip loss increases stopping distance. MINIMAL approximates this with average ride drop and brake grip, added rolling resistance, curvature from the left/right drag imbalance, and a motor speed limit of 18 m/s on a flat or 9 m/s on a rim.

`tireDamage.impactSpeedMps` defaults to zero, which disables automatic punctures. A positive value enables deterministic punctures from hard contacts near a hub and from lower-tread sweeps against steep obstacle faces, such as curbs and walls. The latter can add up to four rays per rigid car per fixed tick at speed. `impactRadiusScale` sets the range for matching a chassis contact to a hub, in units of nominal tire radius.

Pass `{ tires: chassis.tires, tireRideDropM: chassis.tireRideDropM }` to `bindVehicleVisual(...).update(gameplay, options)` to shrink the authored rubber meshes and adjust the estimated hub offsets. `tireRideDropM` is the part of the drop already applied to the MINIMAL chassis. For rigid tiers, use `chassis.wheels[].position` for the steering pivots after calling the binding, as the drive lab does.

## Damage and seat hooks

A collision starts at a normal contact speed of at least 2 m/s. Dynamics sums normal impulse samples for each car–other pair over the first four fixed ticks and applies only the increase in damage as samples arrive. Continuous reports beyond that window cannot add damage. Cannon reads each manifold's normal equation multiplier after the solver and multiplies by the solver timestep to obtain N·s. The adapter falls back to relative normal speed times reduced mass when there is no solver impulse.

Each car's severity is `deltaV = sum(J) / ownMass`, including cargo in the car's mass. For a central hit, `J ≈ (1 + restitution) * reducedMass * relativeNormalSpeed`. A rigid wall has infinite mass, so with low restitution the car's delta-v is close to its approach speed. For Cannon static barriers, the damage calculation caps delta-v at the onset speed times `1 + restitution` to discount solver impulses from overlap correction. In a car-to-car hit, the same impulse produces more delta-v in the lighter car. Light props transfer little impulse. A recognized pedestrian with no finite physics mass uses 80 kg for the car's damage estimate.

Set `crushThresholdMps` (default 4), `crushKneeMps` (1), `crushCoefficient` (0.0024), and `crushStrength` (1) per vehicle. The curve has a soft onset over `threshold ± crushKneeMps` instead of a hard threshold (see `docs/vehicle_damage.md`); a collision with 3.5 m/s of delta-v now reports a very small `vehicle:damaged` instead of nothing, and two physics backends that estimate the first-contact impulse a few percent apart report nearly the same damage. The impact event carries the onset point, speed and normal. The damage event also carries the accumulated `deltaV` and `localNormal`.

| Host event | Data and trigger |
| --- | --- |
| `vehicle:impact` | `{ id, other, point, normal, speed, impulse, surface }`. `impulse` is an N·s vector pointing toward the other body. |
| `vehicle:damaged` | `{ id, zone, damage, health, engineDamage, point, localPoint, localNormal, deltaV, speed, other }` (`localPoint` is in the model frame, the body-frame contact point plus `centerM`; `zone` follows the contact normal) when delta-v exceeds the tuned threshold. Four zones accumulate independently. Front impacts damage the engine more than other zones. |
| `vehicle:engine-smoke`, `vehicle:engine-fire` | Damage payload when engine damage crosses 38% and 72% respectively. |
| `vehicle:destroyed` | Damage payload when health reaches zero. The core stops with the reason `destroyed`, and the chassis loses motor power. |
| `vehicle:pedestrian-hit` | `{ id, other, point, speed, impulse }` for contacts where the game's `isPedestrian(handle)` returns true. |
| `vehicle:occupant-eject` | `{ id, occupantId, seat, point, speed, impulse }` per occupied seat in an impact of at least 14 m/s. The impulse points back into the car. |

Damage is normalized to 0–1. Engine damage scales motor output in every tier. The game uses these events to trigger smoke, fire, ejection, or knock-down behavior. The game can call `releaseOccupant(id, occupantId)` to clear a claim after resolving an ejection without running a normal door exit.

- `damageBody(id, { amount, point, localPoint, cause, destroy })` applies normalized body damage to one vehicle and returns whether damage changed. Supply the world impact point and its vehicle-local coordinates. It shares zone and engine thresholds with contacts and emits damage events with the supplied cause (default `'damage'`). An explicit `destroy: true` marks the car as a wreck and stops its engine without emitting engine threshold events. It does not generate a physical impact or replace the chassis.
- `setBodyDamage(id, { health, engine, zones })` replaces the normalized damage state for an existing car, for example when moving it from a host's rail simulation back into dynamics. It returns the resulting vehicle state and does not replay damage events.
- Set `enginePowerMultiplier(engineDamage, tick, id)` when constructing dynamics to multiply the built-in engine power scale by a host-defined factor in `[0, 1]`. The callback runs on fixed simulation ticks for damaged engines with surviving chassis. Omit it to use the standard power curve.

The Aster sidecar has four seats authored from the cabin cushions and the four door pivots. Each layout supplies a model-local seat position and quaternion, door id, and ground-level `entry` and `exit` anchors. Load the matching seat sidecar with the vehicle definition. Callers can also supply a layout explicitly when attaching the car. The core animates each accepted door request via `setPart`. The game can request door closure with the same API.

- `nearestEntry(position, { maxDistance = 2 })` finds the closest free entry on an upright, nearly stationary car with an unlocked door. It returns `{ vehicleId, seat, distance, position, quaternion, entry, exit, door }`, or `null`. The game should use the result to enforce player reach before calling `enter`.
- `seatPose(id, seat)` returns a seat pose and door anchors in world space for avatar placement.
- `enter(id, occupantId, seat)` claims a seat only when the car has an openable door and is safe to enter. Occupant IDs are unique across all registered cars. Success returns `{ ok: true, vehicleId, occupantId, seat, position, quaternion, entry, exit, door }` and emits `vehicle:entered`.
- `exit(id, occupantId)` checks for reachable floor and ray clearance around the door and exit. It clears the claim only after an accepted door request. Success returns `{ ok: true, vehicleId, occupantId, seat, position, facing }` and emits `vehicle:exited`. Blockage, a locked door, or an unsafe chassis pose preserves occupancy. Failures from either call return `{ ok: false, reason }`.

A two-door rear seat declares `requiresFrontSeatFolded: true` and points to its front door. Entry lookup skips a rear position with an occupied front seat. Enter and exit return `front-seat-occupied` while that front seat is in use, and a successful rear transfer identifies the empty front seat to fold in `foldedFrontSeat` on the result and event. Hosts can use that field to animate the fold before moving the avatar through the authored door anchors.

Exit rays approximate the clearance of a standing avatar. Games with a capsule overlap query can also verify the returned pose against their character dimensions. The game owns positioning, animation, and recovery of occupants.

## Checkpoints

Save dynamics and the existing vehicle provider together. `capture()` records the fixed tick and remainder, tier selection, pose, velocities, gearbox and tread state, chassis damage, tire stages and timers, occupancy, and core motion alignment. Body handles and wheel ray hits are transient. The dynamics snapshot targets the same vehicle and definition IDs, tuning and seat layouts. It records payload mass to recreate the chassis when restoring or rolling back a checkpoint. Earlier Aster snapshots still restore. Restore rebuilds chassis bodies and resamples ground contacts on the next step. Older snapshots with no tire data restore intact tires with default tire tuning.

```js
const saved = { vehicle: core.capture(), dynamics: drive.capture() };

const vehiclePlan = core.prepareRestore(saved.vehicle);
const dynamicsPlan = drive.prepareRestore(saved.dynamics);
vehiclePlan.commit();
dynamicsPlan.commit();
vehiclePlan.notify();
dynamicsPlan.notify();
```

Use the existing staged resource states when restoring named external adapters. For coordinated saves, register both providers with the checkpoint system in the same commit order. Dynamics plans validate before commit, return a detached staged view through `state(id)`, and emit `vehicle:dynamics-restored` when notified. The core restores reserves and panel state and neutralizes transient driver inputs. Restore other moving bodies through their own world providers.

## Demo and verification

```powershell
cd webxr-demo
npm run sync
node scripts/drive-smoke.mjs --dev
npx vite build --config vite.drive.config.js
node scripts/copy-assets.mjs
node scripts/drive-smoke.mjs
node --test 'tests/vehicle*.test.js' 'tests/*physics*.test.js' 'tests/*checkpoint*.test.js' tests/extension-boundaries.test.js
```

Open `/drive.html` with `npm run dev` to drive on a flat track with two ramps, a barrier, and movable crates. Use the model picker to switch between the Aster and any schema 2 car with a sidecar and GLB in `export/vehicles`. Change Detail to inspect the available visual LODs. At rest, the panel controls open and close every authored part. Open the rear load panel and use Store test box or Take test box to inspect the cargo capacity and payload. Use W to accelerate, S to brake and reverse, A/D to steer, and Space for the rear handbrake. The four puncture buttons apply hits to individual tires. Watch the pressure and stage in the dashboard, or use Repair tires to restore them while driving.

The real Cannon tests replay the same six-second input sequence at 30, 60 and 90 FPS for every tier. They compare position, quaternion, linear velocity, and angular velocity every 1/30 s with a tolerance of `1e-8` in the respective state units, and require exactly matching fuel totals. The separate damaged replay compares tire stages, timers, events, motion and fuel exactly in every tier. The stress tests cover curb traversal at 3 and 10 m/s, ramp traversal at 10 and 25 m/s, wall impacts, and sustained reverse in every tier with either the default or a lower tuned limit.

On the Cannon flat track, a single front-left flat pulls the car left after two seconds from 10 m/s at 45% throttle with zero steer. Braking distances measure planar travel from 100 km/h until speed drops below 0.05 m/s.

| Tier | Drift with FL flat | Braking on intact tires | Braking with FL flat |
| --- | ---: | ---: | ---: |
| HIGH | 1.127 m left | 39.53 m | 49.25 m |
| MEDIUM | 0.908 m left | 39.20 m | 48.83 m |
| LOW | 0.705 m left | 39.23 m | 48.86 m |
| MINIMAL | 0.344 m left | 41.54 m | 48.21 m |

The solver uses rigid shapes and point contacts. Tire rays can miss narrow features between samples, particularly in LOW. Fast obstacle collisions depend on the host's collision solver and geometry. Damage events leave thermal, visual and character reactions to the game.
