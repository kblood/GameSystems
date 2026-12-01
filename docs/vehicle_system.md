# Vehicle system and Aster sedan

`extensions/vehicle` provides an engine-independent vehicle gameplay core and an optional Three.js visual binding. It needs no physics engine, liquid system, electricity network, DOM, renderer, or scene globals. The host wrapper registers it as `vehicle` and advances `step(dt)`.

The included original Aster sedan is modeled in Blender, in meters, with a cabin, saddle upholstery, four seats plus rear center cushion, seat belts, steering wheel, gauges, center display, door cards, mirrors, pedals, engine bay, battery, luggage well, wheels, brake rotors and calipers. Metallic paint uses clearcoat; glass uses transmission; rubber, leather, carpet and metal have separate PBR materials. The Blender source also has a procedural microflake bump; this fine procedural detail is not baked into glTF.

## Files and rebuilding

| File | Purpose |
| --- | --- |
| `scripts/car_aster.py` | Deterministic original Blender generator, including studio and cameras |
| `src/vehicles/aster_sedan.blend` | Editable individual components and non-destructive modifiers, closed at frame 1 |
| `export/vehicles/aster_sedan.glb` | Material-merged runtime asset with all opening animations |
| `export/vehicles/aster_sedan_low.glb` | Lower-triangle runtime variant with the same nodes and animations |
| `export/vehicles/aster_sedan.vehicle.json` | Units, axes, pivot positions, angles and resource defaults |
| `tests/out/vehicle/aster_{closed,open,rear_open}.png` | Cycles render QA, regenerated and gitignored |
| `webxr-demo/vehicle.html` | Interactive driving, inspection and fuel-spill lab |

From `GameSystems` in PowerShell:

```powershell
& C:\tools\Blender\blender.exe --factory-startup -b --python scripts/car_aster.py
# Add -- --no-render to export without regenerating preview images.
cd webxr-demo
npm run sync
npm run dev
# Open /vehicle.html
node --test tests/vehicle.test.js
node scripts/vehicle-smoke.mjs --dev
# After npm run build, omit --dev to test the production site.
```

The generator saves the editable `.blend` before joining geometry. The runtime exporter combines geometry by material within each rigid part; it preserves every hinge and wheel transform. High and low both have seven named `Open_<node>` clips (frame 1 closed, frame 31 open). Do not play an opening clip and directly drive the same hinge simultaneously.

Blender uses +Z up and -Y forward. Both GLBs and the metadata use +Y up and +Z forward. The vehicle root is on the ground at its center. Wheels are at 2.82 m wheelbase, with 0.34 m radius. The model is an original design and includes no external meshes, logos or textures.

## Public core

```js
import vehicle, { createVehicleSystem } from './extensions/vehicle/index.js';

// Direct standalone use; default tanks are finite and owned by this car.
const cars = createVehicleSystem({ emit: (type, detail) => {} });
cars.add('player');
cars.start('player'); // { started: true }, or { started: false, reason }
cars.setControls('player', { throttle: 0.5, brake: 0, steer: 0.2, gear: 1, handbrake: false });
cars.step(1 / 60);
const state = cars.state('player');

// Or through the common extension host:
const hostedCars = await host.load(vehicle);
```

Methods: `add`, `state`, `start`, `stop`, `setControls`, `setLights`, `setPart`, `setLocked`, `refuel`, `charge`, `setAdapters`, `setModes`, `step`, `remove`, `setQuality`, `dispose`. Controls use throttle/brake [0, 1], steer [-1, 1], gear -1/0/1 and a boolean parking brake. State is copied, including arrays, part state and resource snapshots. Returned snapshots cannot mutate the simulation.

Fuel and battery are finite by default: 28/52 L petrol and 540/720 Wh at 12.6 V. Starting needs compatible fuel and 0.35 Wh at at least 10.8 V. A running engine consumes an authored idle/throttle fuel rate and drives a 700 W alternator. Lighting and accessory loads drain the battery with the engine off. The alternator supplies running loads first, then charges the battery. Energy and fuel counters report actual transferred amounts. These are tunable gameplay rates, not measured data for a commercial vehicle.

Fuel exhaustion stops the engine and emits `vehicle:stopped`. Start failures distinguish empty or wrong fuel from insufficient starting power. Refueling returns accepted liters and requires a stationary vehicle, engine off, fuel flap at least 80% open, and compatible fuel. A closed or locked panel cannot be opened by refueling. Opening other panels above 0.5 m/s is rejected. Events also include `vehicle:started`, `vehicle:part`, and `vehicle:refueled`.

If a reversible power adapter passes the reserve check but supplies only part of the starter draw,
the vehicle returns that delivered amount before reporting `starter-power`. Its `drawnWh` counter
records the net energy left at the adapter; a short refund violates the reversible-transfer contract
and throws instead of hiding the loss.

## Swappable resources

Adapters are synchronous, public-API objects. Each request returns the actual accepted or supplied quantity, from zero to the requested amount. Invalid negative, non-finite or over-reported transfers throw. Adapters must declare `reversible: true`: the `refill`/`charge` operation must be able to return an immediately preceding `consume`/`draw` when the other resource shortens the engine interval, while the store remains enabled and the released capacity remains available. This lets the vehicle settle fuel and power without burning fuel for an interval its power source could not support. Replacing an adapter does not copy, drain, dispose or reset either store.

The shared supply fuel adapter keeps normal direct transfers synchronous. During a vehicle resource settlement it opens a supply batch, applies fuel use, power draw, and any compensating refund without callbacks, then publishes the settled tank state with `flush()`. This prevents observers from filling freed capacity between draw and refund. Vehicle stepping closes the batch even if an adapter throws; public refuel/spill calls remain immediately observable.

```js
// Fuel adapter: liters
const fuel = {
  reversible: true,
  state: () => ({ amountL, capacityL, kind: 'petrol' }),
  consume: liters => actualLitersConsumed,
  refill: (liters, kind) => actualLitersAccepted,
};
// Power adapter: watt-hours
const power = {
  reversible: true,
  state: () => ({ energyWh, capacityWh, voltage, enabled: true }),
  draw: wh => actualWhSupplied,
  charge: wh => actualWhAccepted,
};
cars.setAdapters('player', { fuel, power });
```

Use the shared systems without importing their internals:

```js
import { createSupplySystem, createFuelAdapter } from './extensions/supply/index.js';
import { createEnergyStore } from './extensions/electricity/storage.js';

const supply = createSupplySystem();
supply.add('tank', { capacityMl: 52000, components: { petrol: 28000 } });
cars.add('shared-car', {
  fuel: createFuelAdapter(supply, 'tank', { kind: 'petrol' }),
  power: createEnergyStore({ capacityWh: 720, energyWh: 540, voltage: 12.6 }),
});
```

The supply adapter converts L to mL and consumes only the specified fuel component. Wrong liquids still occupy tank capacity. A custom fuel system may implement stricter contamination rules behind the same interface.

`createFuelStore` and `createBatteryStore` are the small standalone fallbacks. Disable one or both requirements explicitly with `setModes(id, { fuel: 'disabled', power: 'disabled' })`; resource values then remain unchanged. Re-enable with `'adapter'`. No silent infinite reserve is introduced when an adapter empties or is disconnected.

Disabling the battery itself (`setEnabled(false)`, or `set_enabled(false)` in Godot) rejects both draw and charge, including manual and alternator charge, without changing its energy or capacity. Shared electricity stores and network battery adapters follow the same rule; their charge/supply ledgers also remain unchanged. Re-enabling the battery restores transfers from the preserved state. This differs from disabling a vehicle's power requirement: a disabled battery cannot satisfy the normal starter gate.

During `step`, vehicle, built-in battery and batched fuel observer errors are saved while all vehicles finish resource and motion updates; the first error is rethrown after the batch and the reentrancy guard is cleared. Battery observers see the completed engine/resource state, not a partially applied draw. Adapters without optional batching keep their synchronous behavior. Direct `stop()` calls keep their normal synchronous notification behavior.

## Vehicle definitions

Load the two sidecars once per model. The same validated, immutable definition configures every instance, its dynamics, and each visual LOD.

```js
import { createVehicleSystem, loadVehicleDefinition } from './extensions/vehicle/index.js';

const definition = loadVehicleDefinition(vehicleJson, seatsJson);
const cars = createVehicleSystem();
cars.add('player', { definition });
cars.definition('player'); // The validated definition
cars.state('player').definitionId; // The authored model id
```

`loadVehicleDefinition` accepts parsed objects or JSON strings. `vehicleDefinition()` returns the built-in Aster, and `vehicleDefinition(json, seatsJson)` validates raw data or accepts a previously loaded definition. The Aster sidecars use schema 1. Its seven legacy part descriptors remain available as `VEHICLE_PARTS`. For schema 2, the part map declares the pivots, panel kinds, opening speeds, and lockability. The optional `slide` is a three-component displacement in the hinge parent's local frame, applied in proportion to the open fraction. The [model contract](vehicle_model_spec.md) describes the GLB and sidecar layout.

`setPart` uses each definition's part IDs. Configured locks freeze panel motion, closing remains available while driving, and opening requires a travel speed at or below 0.5 m/s. Refueling requires travel speed at or below 0.1 m/s, an engine that is off, compatible fuel, and at least 80% opening of the part with kind `fuel_flap` when one is present.

## Cargo

Use `cargoState(id)` for the hold dimensions, contents, used volume, payload mass, and current access state. `canAccessCargo(id)` checks the authored trunk, hatch, or tailgate opening fraction and a travel speed at or below 0.5 m/s.

```js
cars.storeCargo('player', { id: 'toolbox', sizeM: [0.36, 0.22, 0.26], massKg: 8 });
cars.takeCargo('player', 'toolbox');
```

Both methods return `{ ok: true, item }` on success or `{ ok: false, reason }` for a rejected transfer. Boxes can turn by 90 degrees to fit the usable dimensions and the maximum item dimensions. The combined item volume is limited by the authored litre capacity and the physical hold volume. Item IDs are unique across the cars in a core. Successful transfers emit `vehicle:cargo-stored` or `vehicle:cargo-taken` with `{ id, item }`. The underlying store uses measured volume and mass. Aster's hold dimensions are based on its modeled luggage well.

Vehicle checkpoints record the model ID, cargo items, and indicator phase. Earlier Aster checkpoints without those fields restore with an empty hold and indicators off.

## Rendering and physical parts

```js
import * as THREE from 'three';
import { bindVehicleVisual } from './extensions/vehicle/visuals.js';

const binding = bindVehicleVisual(gltf.scene, { THREE, definition });
cars.setPart('player', 'hood', 1); // normalized open fraction, smoothed by step
binding.update(cars.state('player')); // panel transforms, wheel spin, steering, lamps
// Optional simple kinematic motion:
binding.update(cars.state('player'), { moveRoot: true });
binding.dispose();
```

| Part id | glTF pivot node | Axis | Open angle |
| --- | --- | --- | --- |
| `door_fl`, `door_rl` | `Door_FL`, `Door_RL` | +Y | +1.18 rad |
| `door_fr`, `door_rr` | `Door_FR`, `Door_RR` | +Y | -1.18 rad |
| `hood` | `Hood` | +X | -1.10 rad |
| `trunk` | `Trunk` | +X | +1.18 rad |
| `fuel_flap` | `FuelFlap` | +Y | -1.40 rad |

Four `Steer_<FL/FR/RL/RR>` nodes contain corresponding `Wheel_*` spin pivots. Front steering rotates around +Y; rolling rotates around +X. Brake calipers remain on the steering carriers. Every render update derives rotation from the saved rest transform, avoiding accumulated errors. A strict bind rejects a model missing a required panel node.

For schema 2, strict binding lists missing nodes. The closest LOD requires the authored seat, cargo, tire and lamp nodes, and every LOD requires `Body`, the panel pivots, and the steering and wheel pivots. The visual binding hides `CargoVolume` and drives head and tail lights from `setLights`, brake and reverse lamps from controls, and signals from `setIndicators(id, 'left' | 'right' | 'hazard' | 'off')`. Apply a per-car tint with `binding.setPaintTint(color)`, or pass `null` to restore the authored colour.

Use `createVehicleVisualLOD({ definition, THREE, parent, load, release })` for asset streaming. Supply an async `load(filename, lod)` that returns a Three.js root and optionally a `release(root)` to dispose assets. Call `update(state, options)` as usual and `await setLOD(0 | 1 | 2)` to swap the model. The binding reapplies the latest gameplay pose, panel state, wheels, lamps, and tint to the new root. Schema 2 uses `<id>.glb`, `<id>_lod1.glb`, and `<id>_lod2.glb`. Aster uses its original `aster_sedan_low.glb` for lower detail.

The lab offers high PBR transmission/shadows and a lower-cost geometry variant with alpha glass and shadows disabled. Quality switches reload only the visual asset; vehicle and adapter state remain alive. The high mesh is suited to close inspection. Browser smoke reports actual draw calls and rendered triangles for both modes in `webxr-demo/test-results/vehicle/report.json`.

The delivered high model is 237,307 triangles / 5.59 MB; low is 79,803 triangles / 2.35 MB. Each has 76 material groups and 92 nodes. Desktop browser QA measured 156 draw calls / 475,386 rendered triangles for high and 83 / 80,261 for low, including the scene and additional render passes. Those are workload counts, not a headset frame-rate measurement.

## Scope and validation

Fuel export now uses `withdrawFuel(id,liters)` and `createVehicleFuelPort` for finite spills/leaks from the active adapter.
The lab demonstrates source-preserving petrol pools and thermal fire with a combined checkpoint; see [vehicle_fuel_spill.md](vehicle_fuel_spill.md).

Panel locks now freeze in-progress motion and pending opening targets pause while travelling.
The longitudinal/bicycle integration now uses bounded RK4 and analytic stop/cap handling. Fuel/power exhaustion
limits engine contribution to the supported interval. Details and measured timestep checks: [vehicle_motion.md](vehicle_motion.md).

The drivetrain uses a lightweight longitudinal/bicycle motion model. `createVehiclePhysicsAdapter()` adds a host-driven chassis sweep and four downward wheel rays per resolve step. Pass a schema 2 definition to use its wheel dimensions, suspension tuning and chassis envelope. The Aster root is at the ground plane; the chassis sweep uses a center offset of `[0, 0.78, 0]` and half extents `[1.14, 0.78, 2.41]`, while wheel rays use the authored 1.834 m track, 2.82 m wheelbase and 0.34 m radius. At the default root height on flat ground, a 0.08 m static sag yields neutral body offset. Rays stop at the full-extension distance; lower terrain therefore produces no contact until the host's suspension model is extended with droop. The adapter returns safe pose travel, damped suspension compression, and body heave/pitch/roll without requiring a particular physics engine. `reset()` clears transient spring position/velocity history; checkpoint restore samples suspension against the current terrain and reapplies both chassis and wheel transforms immediately, including while paused. `applyMotionResolution()` commits the clipped pose to the drivetrain, scales distance/wheel rotation to match accepted travel, and stops/neutralizes controls on a chassis hit. The Three.js binding separates the chassis from wheel pivots so contact and heave/pitch/roll can be shown without accumulated transforms. Positive heave is up; positive pitch and roll follow right-hand rotations around +X and +Z. The host owns collision masks and dynamic obstacles. The WebXR lab raycasts the floor/platform, drives the Aster model, and resolves a swept-box hit against a visible barrier. This remains a kinematic approximation: no tire slip, additional suspension droop, deformable bodywork, transmission simulation, or rigid-body driving solver. Use frame-sized `step(dt)` calls; the lab caps each visual frame to 0.1 s.
The bicycle model requires a wheelbase of at least 0.1 m. Smaller values make the steering curvature singular or physically meaningless and are rejected when adding a vehicle.

The source geometry, PBR exports, all seven pivots, opening clips, supply/power integration, resource conservation, start gates, locking, refueling access, collision resolution and suspension visuals are covered by focused tests. Browser smoke operates the actual lab controls, verifies opening transforms, drives the moving chassis into its barrier, checks four wheel contacts, refuels through the real supply adapter, swaps resource modes and changes mesh quality. Cycles views are inspected separately. No headset performance or tracked-hand interaction claim is made by the desktop lab.

The vehicle core now provides checkpoint capture/prepareRestore/restore with native stores or named external bindings.
The lab persists every registered source, driving state and panel animation, including browser storage and portable files.
See [vehicle_checkpoint.md](vehicle_checkpoint.md) for ownership, validation and input-neutralization contracts.
