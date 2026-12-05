# Vehicle class spec (`extensions/vehicle-spec`)

One specification for every vehicle class: **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**. It is data first: JSON Schemas
(draft 2020-12 subset, also usable with ajv or Python `jsonschema`), a class registry, component and modifier tables, and a small,
dependency-free runtime (validators, parameter evaluator, build record, garage API, dynamics interface). No engine or three.js import.

Plan: `docs/VEHICLE_SYSTEM_DIRECTION_2026-12.md` in OpenCity (sections 2, 5 to 9a, 11, 12). Requirement coverage:
[vehicle_requirements_traceability.md](vehicle_requirements_traceability.md).

```js
import { validatePlatform, validateVehicleDefinition, validateSeats, validateBuild, evaluateParams, migrateBuild,
  createGarageApi, interfaceFor, createRailDynamicsStub } from 'gamesystems/extensions/vehicle-spec/index.js';
```

## Layout

| path | what |
|---|---|
| `schemas/*.schema.json` | JSON Schemas: `common`, `dynamics`, `classes`, `platform`, `vehicle.v3`, `seats`, `components`, `modifiers`, `build`. Ids are `gamesystems:vehicle/<name>.v1` (`vehicle.v3`) |
| `data/classes.json` | class registry: controls, state fields, dynamics factory, required nodes and hard points, seat poses, component sets, upgrade categories, fidelity, LOD budgets, test-drive gate |
| `data/components/*.components.json` | component lists (`common`, `wheeled`, then one per class) |
| `data/modifiers/<class>.modifiers.json` | params registry, damage curves, upgrades, environment curves |
| `schemas.js`, `data.js` | **generated** by `tools/build-modules.mjs` so a browser or node imports plain modules. `--check` fails when stale (a test runs it) |
| `platforms/<id>.platform.json` (repo root) | example platforms: `p1` car, `m1` motorcycle, `b1` bicycle, `s1` skiff, `h1` helicopter, `a1` plane, `t1` city bus, `r1` metro car |
| `examples/<class>/*.{vehicle,seats,build}.json` | a worked example per class; `examples/builds/legacy-v0.*` are migration golden files |
| `traceability.json` | requirement to field table, resolved by tests |

Validators all return `{ ok, errors: [{ path, message }] }` (the shape the vehicle loaders expect). Each has two layers: the JSON Schema
(structure, enums, ranges, unknown keys are errors) and semantic checks a schema cannot say (cross references, unit vectors, monotone
damage curves, a controlling seat, class rules).

## 1. Platform (`platforms/<id>.platform.json`)

A platform is what models of one class share: hard points, crash structure, systems, wheels, seats, slots and dynamics base.
`validatePlatform(platform)`; the schema is `platform.schema.json`.

- `class`, `id`, `name`, `status` (`draft | provisional | final`), `licence`.
- `hardPoints`: named points (`front_axle`, `cowl`, `bumper_front`, `bogie_front`, `coupler_rear`, ...). Each class lists the ones it requires (`classes.json requiredHardPoints`).
- `structure`: `safetyCell` box, `crashRails`, `crumpleZones` (zone, side, stiffness, depth), `foldLines`, `mounts` (every hinge/slide/latch the body parts attach to).
- `zones`: damage zones (default `front, rear, left, right` for road classes; per class in the registry).
- `systems`: `engine` (kind, position, power, cooling), `fuelTank`, `battery`, `electrics`, `exhaust`, `drive`, `brakes`, where the class has them.
- `wheels`: label, position, radius, width, steer, drive, brake. Labels follow the class (`FL FR RL RR`, `F R`, bogie wheelsets for rail).
- `glass`: panes with ids (`windscreen`, `door_l1`, ...), `seats`, `standingZones`, `slots` (swappable parts and their variants), `lamps`.
- `dynamics`: `{ base: {...}, model }`. `base` is the class key set (below) and is validated by `validateDynamics(cls, base)`. For the car it is exactly `ASTER_DYNAMICS`.
- `package`: class specific, see the per class table.
- `fidelity`: LOD triangle budgets (`lod0..lod2`; `null` for boat, helicopter and plane until K2/K3 set them).

### Class packages

| class | `package` holds |
|---|---|
| car | wheelbaseM, trackM, wheelEnvelopes, firewall, pillars, roofRail, sill |
| motorcycle | wheelbaseM, rakeDeg, trailMm, swingarmPivot, seatHeightM, pegPoints, gripPoints, centreOfMass, frame, wheelSizesIn |
| bicycle | frameKind, stackMm, reachMm, headAngleDeg, seatAngleDeg, bottomBracket, crank, wheelSizeIn, gearing, pedalPoints |
| boat | lengthM, beamM, deadriseDeg, displacementKg, `hullSections` (buoyancy sections), prop, rudder, helm |
| helicopter | mast, rotor, tailBoom, tailRotor, landing, cabin |
| plane | wingAreaM2, spanM, aspectRatio, centreOfLiftM, centreOfMassM, `controlSurfaces`, gear, powerplant |
| bus | wheelbaseM, overhangM, floorHeightM, `axles`, wheelEnvelopes, `doorSets`, `engineLocation` (rear), optional `articulation`, kneeling, ramp |
| rail | railKind, gaugeMm, carLengthM, `bogies`, `couplers`, currentCollection, `doors`, cab, loadingGauge, `consist`, minCurveRadiusM, maxGradient |

## 2. Vehicle definition, parts schema 3 (`vehicle.json`)

`validateVehicleDefinition(raw, seats?, { platform? })`. Schema 3 is a strict **superset of v2**: v1 and v2 files in `export/vehicles` still
validate unchanged (a test checks them). Only schema 3 requires `class`, `platform`, `dimensionsM` and a `kind` on every part.

Schema 3 adds to v2 (all optional except the first four): `class`, `platform`, `dimensionsM`, a `kind` on every part (the class list is a superset of `extensions/vehicle/schema3.js` `CLASS_PART_KINDS`; the loader only carries it through), then `components` (part to health component), `deltas` (per-model changes to the platform base), `modifierOverrides`, `slots` with variants, `lamps`, `lods` and `lodStats`, `dynamics` overrides, `vehicleClass`, `axles`, `payloadKg`, `provenance`. Joint types and glass types are the loader's.

## 3. Seats (`seats.json`)

Per seat: `id`, `position` (the H-point), `quaternion`, `door`, `entry` / `exit` points, `pose`, `ik` targets (hands, feet, head), `role` (`driver | passenger | conductor | pilot | copilot | rider | pillion`), `mountSide`, `group`, `facing`, `priority` (`general | reserved | accessible`), `doorSet`, `standingHold`. `hPoint` is accepted as an alias of `position`. Poses per class: car `sit`; motorcycle `straddle`; bicycle `pedal`; boat `sit`, `stand_helm`; helicopter `pilot_heli`, `sit`; plane `pilot_plane`, `sit`; bus and rail `sit`, `stand`, `cab_driver`. `validateSeats(file, { vehicle, platform })` checks that poses are legal for the class, that doors and door sets exist and that the platform has a controlling seat.

## 4. Components and the health model

`componentsFor(cls, platform?)` merges the sets named in `classes.json componentSets` (common, wheeled, then the class), drops what the platform does
not have (`requires`) and returns `{ id, scope, effect, stages, signed, ... }` per component.

- **Health**: `damage` in 0..1, only ever increases; repair resets to 0; `health = 1 - damage`.
- **Instances**: `id@instance` addresses one of several (`tyre@FL`, `glass@windscreen`, `hull_section@bow`, `bogie_suspension@front`).
- **Signed components** carry `{ damage, bias }` (alignment, fork): bias in -1..1 says which way it pulls.
- **Stages** are named damage thresholds (engine: `clean` < 0.38 `light_smoke` < 0.55 `heavy_smoke` < 0.72 `fire`; tyre 0.25 / 0.6 / 0.9). `stageOf`, `stagesOfCondition`.
- **`effect`**: `parameters` (changes physics through the modifier table), or `visual` / `structural` (panel dents, glass, lamps, attachments: no physics row).

## 5. Modifier tables: one parameter set for damage and tuning (plan section 6)

`data/modifiers/<class>.modifiers.json`. A `params` registry names every tunable parameter of the class (scope, unit, min, max, base source), and
four sources change it:

```
effective = clamp(min, max, ((set ?? base) x product(mul)) + sum(add))
```

| source | rows | input |
|---|---|---|
| vehicle deltas | model differences from the platform base | vehicle.json `deltas` |
| upgrades | `levels` (cumulative 1..n), `variants` (by id), `continuous` (a control value) | `build.upgrades` |
| damage | one curve per (component, param): `[[damage, value], ...]`, `op` mul/add/set, `worse: up|down` | `condition.components` |
| environment | state curves (wet, cold, altitude, load) | `evaluateParams(..., { environment })` |

Rules the validator enforces: a damage curve is the **identity at 0** (mul 1; add and set 0) and **monotone** in the `worse` direction; a damage `set`
is a bound toward worse; every component with `effect: parameters` has at least one row; the class's upgrade categories equal the registry list.
Scoped params (`wheel`, `section`, `surface`, `bogie`, `door`, `axle`, `gear`, `coupler`) return `{ instance: value }`; a per-instance component
acting on a vehicle-scope param aggregates (default max). `signedBy: 'bias'` multiplies the curve by the bias. The car table reuses the shipped
numbers (`torqueScale = 1 - 0.85 d`, tyre flat grip 0.26 at damage 0.6, the misfire duty).

```js
evaluateParams('car', { base, deltas, upgrades: { engine: 2 }, damage: { engine: 0.4, 'tyre@FL': 0.6 },
  environment: { wet: 0.5 }, instances: { wheel: ['FL','FR','RL','RR'] } })   // -> { torqueScale, gripScale: { FL: .26, ... }, ... }
```

`resolveUpgrades(cls, selection)` returns `{ modifiers, massKg, price, errors }`; `diffParams` compares two evaluations (the garage "what changed" list).

## 6. Build record (`gamesystems.vehicle-build.v1`, plan section 9a)

Plain JSON, no runtime handles: `schema, class, model, platform, label, paint { primary, secondary, wrap }, livery[], parts { slot: variant }, wheels,
upgrades { category: level|variant|value }, consist (rail), condition { damage, components, glass, detached, hanging, dents, scratches, wear, fuel,
battery, odometerM }`. `createBuild`, `validateBuild(build, { platform, vehicle })`.

**Migration**: `migrateBuild(record)` walks `MIGRATIONS` to `CURRENT_BUILD_VERSION` (1) and returns `{ build, from, to, steps }`. It never mutates its
input, is a no-op on a current record, throws on a newer version, and loads the v0 garage-prototype shape (`{ version: 0, type, modelId, platformId,
name, colour, mods, damage: { engine, tyres: { FL: d } }, fuelL }`). Golden files: `examples/builds/legacy-v0.build.json` to `legacy-v0.migrated.json`.

**Repair**: `resetCondition(build, { repair: 'full' | 'cosmetic' })` for insurance, garage repair and respray. Paint, parts and upgrades never change; fuel,
battery and mileage survive.

**Garage API** (`createGarageApi({ runtime, emit, resolve })`):

| call | |
|---|---|
| `builds.create / validate / migrate / preview / resetCondition` | pure; `preview` returns params with and without damage, price, mass, part variants, stages |
| `vehicles.spawn(build, { position, quaternion, fidelity })` | migrates and validates, then `runtime.spawn` |
| `vehicles.capture(id)` | `runtime.captureCondition(id)` merged into the stored build, emits `vehicle:build-changed` `{ id, build, reason }` |
| `vehicles.despawn(id)`, `vehicles.setFidelity(id, 'F0'..'F3')` | delegate to the runtime |

### Mismatches with B9's garages registry (`docs/B9_BUILDINGS_PLAN.md` section 7 and `extensions/garages`)

Checked against B9 plan section 7 and `extensions/garages/index.js` (commit of 2026-12-05). The build record is compatible: garages stores it opaquely and only reads `class` and `model`, and B9 already names `gamesystems.vehicle-build.v1`. Slot kinds and what fits (`car` for car, motorcycle, bicycle; `bike`; `berth`; `pad`; `hangar`) match `classes.json garageSlotKinds`. The differences:

1. **Default `resetCondition`.** garages drops a top-level `condition` key (`{ condition, ...rest }`), but `condition` is required by `build.schema.json`, so a claimed vehicle's build would stop validating. Pass `resetCondition: (build) => builds.resetCondition(build)` when creating the registry. The second argument garages passes is the vehicle record, which `builds.resetCondition` ignores.
2. **Classes.** `VEHICLE_CLASSES` is the six personal classes. Bus and rail are not in it. Bus is ownable here (slot kind `depot`, `GARAGE_KINDS` would need a depot kind and `SLOT_FITS` a `depot: ['bus']` entry); rail is `ownable: false` and never enters a garage. If buses stay operator-owned, nothing changes in garages.
3. **Event.** garages emits `garages:build { id }` from `updateBuild(id, build)` (no build in the payload). This spec's `vehicle:build-changed { id, build, reason }` comes from the runtime and carries the build. Wiring: the host listens to `vehicle:build-changed`, maps the runtime vehicle id to the garage record id (`byWorld`), and calls `garages.updateBuild(recordId, build)`; `garages:build` then follows as before. Nothing needs renaming.

## 7. Dynamics interface

Every class module exports `create<Class>Dynamics(options)` returning the same multi-vehicle system the car module has (`createVehicleDynamicsSystem`):

- common methods (`COMMON_METHODS`): `add, remove, state, setControls, step, setTier, setQuality, setBodyDamage, capture, restore, dispose`;
- class extras and events in `CLASS_INTERFACE`; `needs` are the providers the factory takes in its options (`physics`, `water`, `track`);
- control and state fields are data (`classes.json`); `validateControls(cls, controls)`, `neutralControls(cls)`, `missingMethods`, `assertDynamics`.

| class | factory | module | controls | needs |
|---|---|---|---|---|
| car | `createCarDynamics` | vehicle-dynamics (exists; gains `setControls`) | throttle brake steer gear handbrake | physics |
| motorcycle, bicycle | `createTwoWheelDynamics` | vehicle-twowheel | throttle/pedal brakeFront brakeRear steer lean gear (hop) | physics |
| boat | `createMarineDynamics` | vehicle-marine | throttle rudder trim | physics, water (C15) |
| helicopter | `createHelicopterDynamics` | vehicle-air | collective cyclic[2] pedals | physics |
| plane | `createPlaneDynamics` | vehicle-air | throttle pitch roll yaw flaps gear brakes | physics |
| bus | `createBusDynamics` | vehicle-dynamics (wraps the car) | car controls + kneel | physics |
| rail | `createRailDynamics` | vehicle-rail | traction brake emergencyBrake reverser | track |

Fidelity ladder F0 (full body) to F3 (impostor); per-class `f1MaxM` / `f3MinM` distances and the F2 behaviour are in `classes.json fidelity`.
Test-drive gate per class: `classes.json testDrive.metrics` and `damageCases` (the checks a hero vehicle must pass before it is called done).

## 8. Transit contract for T1 (bus and rail)

### Bus

A heavy road platform on the car dynamics: the bus key set is the car set plus `airBrakes`, `articulation`, `kneel`, `doorCycleS`,
`dwellStandingMassKgPerPerson`. Platform `package`: `axles`, optional `articulation` (joint yaw limit, stiffness), `doorSets` (id, side, width, `leaves`, `stopOpenSeconds`, `driverControlled`; open at stops), `kneeling`, rear
engine (`engineLocation`), standing zones with handholds. Seats: many `sit`, standing positions as seats with pose `stand` and `standingHold`, one `cab_driver`.
Extra controls and methods: `kneel` control, `setDoors(id, doorSetId, open)`, `boardingState(id) -> { stopped, doorsOpen }`. Events:
`bus:doors`, `bus:kneel`, `bus:air-pressure-low`. State adds `airPressureKpa`, `kneeling`, `articulationYawRad`, `occupants`.
Damage parameters: `airBrakeLagS`, `airPressureLossKpaPerS`, `doorJam` (per door set), `articulationStiffnessScale`, plus the car set (tyres, engine, alignment).
F2: rail or route with a kinematic proxy. Ownable with garage slot kind `depot` (a transit operator's, not the player's home garage).

### Rail

Metro, commuter or tram, one car at a time; a consist is cars coupled front to rear. Platform `package`: `bogies` (id, position, `wheelsets`, `wheelbaseM`, `powered`),
`couplers` (`end` front/rear, `kind`, position, height), `doors` (per car, both sides: id, side, width, `leaves`, `stopOpenSeconds`), `currentCollection` (`kind` pantograph or third_rail, `cosmetic`), `cab` (`ends`, `driverEye`), `consist` (min/max cars), standing
zones. Seat poses `sit`, `stand`, `cab_driver`.

```js
const rail = createRailDynamics({ track, emit });         // you provide the track and the emit callback
rail.add('car1', { tuning: platform.dynamics.base, track: { id: 'blue', s: 0, direction: 1 }, doors: ['door_l1', 'door_r1'] });
rail.setControls('car1', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 });
rail.step(dt); rail.state('car1');
```

**TrackProvider** (what `track` must provide; metres, world space):

```
length(trackId) -> number                 closed?(trackId) -> boolean   (a loop: s wraps)
sample(trackId, s) -> { position:[x,y,z], tangent:[x,y,z], up:[x,y,z], curvature, gradient, speedLimitMps? }
  curvature: 1/radius, positive turning left; gradient: rise/run, positive uphill in the +s direction
```

**Controls**: `traction` 0..1, `brake` 0..1 (service), `emergencyBrake` boolean, `reverser` -1|0|1.
**State**: `trackId, s, direction, speedMps, accelMps2, tractionN, brakeN, carStates[] ({ id, doorsOpen, coupled }), lateralAccelMps2, derailRisk, derailed, tier, effective`.
**Methods** beyond the common set: `setTrack, couple(aId, bId), uncouple(id, end), setDoors(id, doorId, open), boardingState(id), occupancy(id)`
(swept footprint for road-vehicle collision: `{ position, tangent, halfLengthM, halfWidthM, massKg, speedMps }`), `reportRoadCollision(id, { otherId, otherMassKg,
relativeSpeedMps, point })`, plus `enter / exit / nearestEntry / seatPose / releaseOccupant`.
**Events**: `rail:derailed`, `rail:road-collision`, `rail:coupler-broken`, `rail:doors`, `rail:emergency-brake`.
**Dynamics keys**: `carMassKg, maxSpeedMps, tractionCurve, serviceBrakeCurve, emergencyBrakeCurve, regenBrakeShare, davisA, davisB, davisC,
curveResistanceNPerKgPerM, adhesionDry, adhesionWet, wheelslipThreshold, derailLateralAccelMps2, derailLoadTransferMax, derailSpeedMargin,
couplerStiffnessNPerM, couplerDampingNsPerM, couplerSlackM, couplerBreakN, rotatingMassFactor, jerkLimitMps3`. Curves are `[[speedMps, newtons], ...]`.
**Damage parameters** (per bogie, door or coupler): `tractionScale, brakeScale, extraRollingN, derailThresholdScale, adhesionScale, doorJam, couplerBreakN, controlLagS`.

`createRailDynamicsStub({ track, emit, environment })` implements this contract today: a one-degree-of-freedom spline follower with traction, service and
emergency brake curves, Davis resistance, gradient, curve drag, adhesion limit, speed-limit supervision (no power above the limit), derailment when lateral
acceleration `v^2 x curvature` exceeds `derailLateralAccelMps2 x derailThresholdScale` (the car then stops), road collision momentum exchange, coupling flags and
capture/restore. T1 codes against `interfaceFor('rail')`, `assertDynamics('rail', system)` and `TRACK_PROVIDER_METHODS`; the full module replaces the stub behind the same
interface. Rail is not ownable (no garage slot kind); F2 is the spline follower at the scheduled speed.

## 9. Extending

- Add a parameter: add it to the class `params` in `data/modifiers/<class>.modifiers.json`, add the damage rows, run `node extensions/vehicle-spec/tools/build-modules.mjs`, then `node --test webxr-demo/tests/vehicle-spec.test.js`.
- Add a component: add it to `data/components/<set>.components.json` (it needs an `effect`; a `parameters` effect needs a modifier row).
- Add a build version: append a step to `MIGRATIONS`, bump `CURRENT_BUILD_VERSION`, add a golden file pair under `examples/builds`.
- Schemas are authored as JSON in `schemas/`; `json-schema.js` throws on a keyword it does not implement, so a typo cannot silently weaken a check.
