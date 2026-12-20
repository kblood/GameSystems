# GameSystems for Unity

Engine-free C# kits for the OpenCity Unity client (`kblood/OpenCityUnity`), following the `godot/` pattern. The JS
extensions and their goldens are the source of truth for browser ports. Unity-only kits use their own contracts and reference tests.

```
unity/
  Packages/com.gamesystems.<kit>/
    package.json
    Runtime/Core/      asmdef with noEngineReferences: true; plain C# (double maths, no Burst, no Unity.Collections)
    Runtime/Unity/     the Unity adapter (MonoBehaviours, Burst jobs), when the kit has one
    Tests/             Unity tests or package fixtures, when present
    LICENSE-NOTES.md
  dotnet/<Kit>/        hand-written SDK-style project (netstandard2.1, C# 9 like Unity) globbing Runtime/Core/**/*.cs
  dotnet/<Kit>.Tests/  NUnit tests over it, run with `dotnet test` (no editor, no Unity licence)
```

The `dotnet/` projects live outside the packages, so Unity never sees them. The "never commit `*.csproj`" rule of the
Unity repo applies to Unity-generated project files only.

## Kits

| Kit | What | Test |
|---|---|---|
| `com.gamesystems.core` | `Mulberry32` (bit-exact with `extensions/world-layout/geometry.js`), `OriginShift` (768 m floating-origin bookkeeping in doubles), `JsFrame` (JS right-handed world to Unity left-handed: negate x, yaw to -yaw) | `cd unity/dotnet/GameSystems.Core.Tests && dotnet test` |
| `com.gamesystems.vehicles` | `ChassisSolver` (solver.js `stepChassis`: raycast suspension, gearbox, Pacejka-lite tyres, static hold; HIGH/MEDIUM/LOW tiers), `TireModel` (tyre damage states), `VehicleDamage` (zones, impact damage, engine stages), `Crumple`/`CrumpleMath` (dent maths), `ReferencePhysics` (the JS test physics), `CrashTracker` (index.js onContact: contact aggregation, impact onset, crumple trigger), `DentBacklog` (dent-queue.js createDentBacklog: crash + 0.5 m cell merge), `DamageParts` (rig.js partRig, visuals.js crushMode: parts that open, crack or fall off), `ChassisShape` (chassis boxes and inertia), `TuningJson` (resolved tuning JSON), `CarBurn` (damage stages; 0.7.1 `Repair` with `DamageState.Repair` for a garage); `Runtime/Unity` (0.6.2): `VehicleRig` (a PhysX Rigidbody driven by the solver: contacts copied in the physics step and reported after it, to crashes at the centroid of the fastest-closing manifold as physics-jolt.js reports them, a manifold being a chassis box's supporting corner, edge or face clipped to one face of the other shape as Jolt clips it, on a mesh collider to one triangle (Jolt's mesh sub-shape), with the pair's impulse from Jolt's EstimateCollisionResponse over its manifolds (`CollisionEstimate`), after Jolt's manifold reduction (a pair's manifolds within 5° merge, so a wall's two triangles give one estimate; a later tick leaves out the closing speed PhysX's speculative contact let through for the last gap), so a wall hit is one crumple as in the browser; `ContactLog` keeps each point's face for a host that studies a crash, odometer, model pose interpolation, floating-origin shift), `PhysxVehiclePhysics` (the solver's physics interface on PhysX raycasts and forces), `DentBinding` (crumple on imported carkit meshes, with crumple.js's crash marks in a mark vertex stream for the paint shader: crushed on a worker thread, uploaded over frames within a millisecond budget, at most 8192 vertices per upload; twin back faces kept in step), `CarkitVisual` (wheel poses, lamp emission, dark body-embedded lamps, per-car paint, lamps broken in a crash stay dark), `BreakPaint` (glass.js cracked glass map and the visuals.js onBreak paint for glass and lamps), `DamagePartsBinding` (damage parts on carkit nodes: hinge turn, cracked glass, hidden when detached), `JsMirror` (JS to Unity frame) | `cd unity/dotnet/GameSystems.Vehicles.Tests && dotnet test` |
| `com.gamesystems.traffic` | `TrafficSystem` (OpenCity `src/systems/traffic/index.js` createTrafficSystem: ambient spawn ring, IDM driving, MOBIL lane changes, junction conflict rules, stop / yield gap acceptance, physics-body and proxy LOD through a `TrafficAdapter`), `TrafficModel` (IDM, MOBIL, pursuit steering, physics tiers), `TrafficGraph` (lane graph, arcs, A* routes with closures), `SignalController` (the `extensions/traffic-signals` actuated controller), `ActuatedSignals` (the SIG-1 junction side: plans, detectors, green wave), `FixedSignals` (fixed-time plans, gap acceptance), `SimulationScheduler` (bands, spatial hash, path budget), `TrafficRun` (OpenCity `tools/real-traffic-sim.mjs` as a library: entries, conflicts, red-light runs and a stuck-car monitor on any lane graph, deterministic per seed), `SignalFaces` (what a signal face shows: red, green, the protected-left arrow on the turning approach only, amber on the clearance interval) | `cd unity/dotnet/GameSystems.Traffic.Tests && dotnet test`; goldens from `Goldens/generate.mjs` (see below) |
| `com.gamesystems.crowd` | `CrowdSim` (the civilian walkers of OpenCity `src/game/combat/pedestrians.js` on the population system of `src/systems/population`: seeding, trim, refill and recycling, follower pairs, plaza spots, itineraries, walk lines with corner and portal handling, crossings through an `ICrossingGate` with jaywalking, separation and sidestep avoidance, the knee-ray step-back and stall count, flee escape paths, district densities, per-band update rates, social hold / look / hurry and ambient `Conversation`s), `WalkGraph` (the exported walk graph, nearest point), `SidewalkMotion` (`motion.js`), `Steering` / `NeighbourGrid` (`extensions/ai` pushToward with bit-exact sums on a grid), `SpawnField` (selectPersonSpawn without the full scan), `Looks` (`appearance.js`: seeded looks per slot and generation, far silhouettes), `DistrictMap`, `ObstacleField` (circles and turned boxes for the step-back and spawn clearance, and a capsule clearance through `IObstacleClearance`), `Bodies` (off unless `CrowdOptions.Bodies` is set: a capsule gap kept from other walkers, the player and solids by hard step constraints with slides, lanes round street furniture, squeezing past in a jam and keep-right files on crossings; wait, queue and aside spots; making way and turning back from a jam; the player shouldering walkers aside and `ClipPlayer` sliding it round them; `GroundAt` over the kerb; `Bodies.Audit`), `GaitCurve` / `GaitFollower` (the drawn near walker: a speed-warped stride that stays root-motion consistent, starts and stops at mid-stance and turns about its planted foot), `DrawnSpacing` (drawn bodies, the player and solids kept from overlapping where they are drawn; `Steer`/`Carry` aim walkers about to touch apart by an offset of their gait target, so the hard push that slides planted feet is rare), `CrowdOptions.SmoothGlide` (C# only: a constant glide length a little past the next tick, so a near walker keeps its speed when frames are longer than its tick) | `cd unity/dotnet/GameSystems.Crowd.Tests && dotnet test`; goldens from `Goldens/generate.mjs <OpenCity repo>` (see below) |
| `com.gamesystems.weather` | `WeatherSystem` (port of `extensions/weather/core.js`: kinds, blending, seeded schedule, wind, wetness, puddles, snow, ice, lightning and thunder, checkpoints that load browser saves), `DayClock` / `SkyClock` (the day clock and the sun/moon maths of `extensions/sky/clock.js`), `SkyLighting` (`extensions/sky/core.js` `skyLighting`), `WeatherBudget.PrecipitationCount` (the streak count of `three-precip.js`), `PlayWeather` / `LampSwitch` / `WetRoad` (0.3.0: a game's clear / overcast / rain cycle, the sky blend weights, lamps on in gloom with hysteresis, the wet road grip curve); `Runtime/Unity` (URP 17 + Shader Graph): `PrecipitationLayer` (the `three-precip.js` rain streaks: one static mesh of quads that `SG_Precipitation`'s vertex stage drops through a box round the camera, wind and camera lean, one draw and six globals a frame) | `cd unity/dotnet/GameSystems.Weather.Tests && dotnet test`; goldens for seeds 1, 1704, 20261209 from `Goldens/generate.mjs` (agree to about 1e-15 relative, checked at 1e-12) |
| `com.gamesystems.missions` | `MissionEngine` (port of `extensions/missions/index.js`: the timed objective, clear hold, limits, condition and timeout failures, events, browser-compatible checkpoints), `MissionRunner` (`extensions/missions/runner.js`, lifted from OpenCity's C1 runner: objectives in order, checkpoint retry, cancel), `Objectives.Evaluate` (go, enter, deliver, follow, chase, escape, loseWanted, eliminate, survive; V8 `Math.hypot`), `MissionOutcomes` (payouts, condition failures), `MissionCatalog` (loads OpenCity's `opencity.missions-export.v1`, anchors by name), `MissionJson` (strict engine-free JSON) | `cd unity/dotnet/GameSystems.Missions.Tests && dotnet test`; exact-match goldens from `Goldens/generate.mjs` over every exported mission; `Goldens/check-opencity.mjs <OpenCity>` replays them through OpenCity's own runner |
| `com.gamesystems.cover` | The cover system core of OpenCity `docs/COVER_PLAN.md` (no JS source; spec tests): `CoverGenerator` (cover rails and NPC slots from boxes, wall segments, props and car OBBs: faces, panel merge, clipping, height classes, corners, vault depth, sector masks), `CarCover` (car rails from the vehicle shape), `CoverStore` (tiles, cars, reservations, invalidation, exact `protects`), `CoverQuery` (cheapest-first NPC search with a ray budget, threat-side and flank filters, scoring, hysteresis), `PlayerCoverController` (snap, slide, corners, pop, lean, blind fire, vault, wrap, dash), `Exposure` (the posture table), `CoverConfig` / `CoverProfiles` (`Runtime/Data/*.data.json`) | `cd unity/dotnet/GameSystems.Cover.Tests && dotnet test`; city bench: set `COVER_CITY_EXPORT` to an OpenCity `CityExport~` folder and run `--filter FullyQualifiedName~AllRealTiles` |
| `com.gamesystems.twowheel` | `TwoWheelSolver` (bicycle and motorcycle ride dynamics, drivetrains, weight transfer, countersteer and crashes), `TwoWheelSpec` (OpenCityUnity shared JSON), `TwoWheelReferencePhysics` (planar reference), `TwoWheelRig` (script-clock PhysX and model/node poses) | `cd unity/dotnet/GameSystems.TwoWheel.Tests && dotnet test` |
| `com.gamesystems.radio` | The car radio core of OpenCity `src/game/sound/radio-schedule.js` and `radio.js` (goal C9): `RadioManifest` (stations.json validation, `HashText` FNV-1a), `RadioSchedule` (the live schedule: a seeded shuffle per cycle with DJ and ad breaks at fixed slots, `Locate` any wall-clock moment, `Next`), `RadioTuner` (the dial ring of off and every station, a station per car). The host plays the clips | `cd unity/dotnet/GameSystems.Radio.Tests && dotnet test`; goldens from `Goldens/generate.mjs <OpenCity repo>` (bit-exact) |
| `com.gamesystems.soundscape` | The sound mix of an open city (OpenCityUnity BACKLOG 31/33/34): `MixBus` (Master, Music, SFX, Vehicles, Ambience, Voice with default levels, labels, dB conversion), `MixLevels` (a persisted level set with a mute), `Ambience` (traffic hum, birds, insects and rain by district, hour, rain and shelter), `Thunder` (delay, fall-off, low-pass and a seeded clip per strike), `Horns` (a horn per car class and a held-key `HornEnvelope`). The host plays the clips | `cd unity/dotnet/GameSystems.Soundscape.Tests && dotnet test` |
| `com.gamesystems.playerstate` | Player state of the OpenCity browser build: `Vitals` (health 100, armour 40, armour takes 65 % of each hit while it lasts: `src/game/combat/resolve.js` damagePlayer; heal, armour, restore, a `Damaged` event), `CrashInjury` (a modest driver injury per crash from its delta-v: none below 7 m/s, 2.2 points per m/s above, at most 40, each crash paid once at its largest report), `Wallet` (cash from $350, credit, spend and partial spend, `$1,050` formatting: `src/game/economy/model.js`), `HospitalRules` (going down: the nearest hospital, the $75 bill as a partial spend, 1.8 s from the blow to the hospital, guns kept: `src/game/combat/index.js`, `src/game/economy`), `CashTicker` (the HUD's rolling counter, the `+$115` popup that holds and fades, the 650 ms gain/loss flash); 0.3.0 `CashDrops` (cash on the street: lies 35 s, taken within 1 m on foot, 20/14/9/5 at once by tier, the oldest goes first; a purse by district and luck: `src/game/economy`) | `cd unity/dotnet/GameSystems.PlayerState.Tests && dotnet test` |
| `com.gamesystems.weapons` | The weapon core for a third-person game: `WeaponManifest` (export/weapons/manifest.json reader: classes, slot groups, sockets such as grip_primary and muzzle, model files per LOD, firearm handling), `WeaponSlots` (GTA-style slots: keys draw or holster, wheel cycling round holstered and the filled slots, holstered by default), `AimState` (over-the-shoulder aim weight eased in and out, shoulder swap) and `ShoulderView` (OpenCity camera.js follow and aim framings, zoomedFov). No models: hosts ship the export/weapons GLBs they use | `cd unity/dotnet/GameSystems.Weapons.Tests && dotnet test` (reads export/weapons/manifest.json) |
| `com.gamesystems.wanted` | The player's wanted level of the OpenCity browser build (`src/systems/wanted/index.js`, police-response `search.js`): `Crimes` (kinds and heat: carjack 36, gunshot 24, killing 46...; stars at 20/52/94/146/205, cap 230), `WitnessRules` (30 m with a line of sight; civilians call after 1.25-1.9 s, victims 2.05 s, officers 0.32 s, shots heard 1.15-2.05 s; 0.2.0 staged calls `Staged`/`Victim`: react, phone out, talk, about 6-12 s), `WantedLevel` (pending calls, several callers per crime with the first through counting, `Cancel` by threat or harm, no call from a witness who loses sight of the player before the phone is out, `Calls` for a HUD, valid-witness check, pursuit/search/cooling/clear, escape radius 56 m x range scale, 12 s quiet, 20 heat/s cool-down, broken description, events), `VehicleDescription` (model, paint, colour word), `WantedQuality` (police per tier, demand per star); 0.5.0 `MuggingRules` / `MuggingEncounter` (a gun held on someone: hands up after 0.3 s, after 1.4 s the browser's archetypes pay, run, fight back or pay and call it in; `src/game/economy/model.js`) | `cd unity/dotnet/GameSystems.Wanted.Tests && dotnet test` |
| `com.gamesystems.police` | The police of the OpenCity browser build (`life.js` updatePolice, traffic `dispatch` / `approachLane`, crime-world PURSUIT, economy `arrestEligible` and bail) over `com.gamesystems.traffic`: `PoliceForce` (patrol cars in traffic, a unit to the last sighting with the nearest patrol by road lent first else a lane 40-190 m out, pursuit pace 1.3 running signals, approach lane every 1.2 s 14 m ahead of a fleeing car, arrival, officer out, the siren a listener hears, all back on patrol when the stars clear), `PoliceDispatch`, `PoliceRules` (arrest 2.6 m, bail $150, busted 1.9 s), `SirenSound` (640 Hz tone, wail / yelp / hi-lo, doppler) | `cd unity/dotnet/GameSystems.Police.Tests && dotnet test` |
| `com.gamesystems.hitreact` | People taking damage in the OpenCity browser build (`combat/pedestrians.js`, vendor `hitreact` config/reaction): `PersonHealth` (100, head x1.6, regions by hit height), `CarImpact` (knock-down above 2.5 m/s, damage min(115, 4.9 x speed), impulse, footprint and time to contact, dodge window), `HitReaction` (instability, stagger, down after 3.2 or 7 hits in 3 s, get-up, dead), `Spring3` (flinch spring), `InjuryQuality` (ragdolls/bodies/hitboxes/stains per tier), `BodyRules` (body despawn out of sight), `PanicRules` | `cd unity/dotnet/GameSystems.HitReact.Tests && dotnet test` |
| `com.gamesystems.saves` | Minimal GTA-style save games: `SaveGame` (where the player stands, cash, health and armour, guns and ammunition by slot, story missions passed, cars with where they are parked; a `version` field, any other version refused, no migration), `SaveJson` (strict reader, indented reflection-free writer), `SaveStore` (an autosave and three slots as `<id>.json` in one folder, written through a temporary file; missing, corrupt and other-version files reported as `SaveStatus`, never thrown; `List`, `Latest` for Continue), `SaveRules` (a save refused while wanted, during a mission or while busy); 0.2.0: `SaveGame.Flags` (per-save marks, written only when there are any, same version) and `FirstRunTips` (show-once tips: priority, quiet, fade, gap, dismiss, done-by-action; marked in the flags as they show) | `cd unity/dotnet/GameSystems.Saves.Tests && dotnet test` |
| `com.gamesystems.parking` | Parked cars of an open city (OpenCityUnity BACKLOG 18, 30), a port of the JS kit `extensions/parking/fill.js`: `ParkingFill` (who is parked on a slot, deterministic per seed and slot id: model, paint, shade, locked, alarmed, a small scatter; district density and security, the fill following the hour and a quality tier and never above 0.9; `Unit`/`Stream` bit-exact with the kit), `SlotGeometry` (car footprints, convex overlap and clearance, for keeping junctions and crossings clear), `SlotGrid` (a uniform grid over the slots), `ParkedStream` (the pool round the player: the nearest occupied slots drawn up to a per-tier bound, the few nearest promoted to real cars while on foot, an occupant fixed while in range, refused and taken slots kept empty; `ParkingTier` HIGH 150 m/160/4 to MINIMAL 60 m/36/2), `CarAlarm` (20 s, flashing lamps and a horn pattern, quiet a few seconds after the car is driven), `BreakIn` (the window at 0.45 s, the door at 1.1 s) | `cd unity/dotnet/GameSystems.Parking.Tests && dotnet test` |
| `com.gamesystems.shops` | Interaction dialogs for shops, ATMs and garages: `ShopDialog` (a title, rows with prices, a selection the keys, d-pad or mouse move over every row, rows the player cannot afford or cannot have now shown with the reason, a confirm step before money changes hands, a Leave row and Back to close; the host draws it and does the purchase), `GarageRules` (OpenCity's Slant Motor Works: repair $90, respray $120 with the repair, six colours; a respray while wanted and unseen loses the police, seen by an officer the garage refuses, a wreck is past repair), `CounterRules` (a corner market: first aid $25 for +50 health, a vest $60 for full armour, shut while wanted) | `cd unity/dotnet/GameSystems.Shops.Tests && dotnet test` |
| `com.gamesystems.smashables` | Breakable street furniture (OpenCityUnity BACKLOG 85), a port of the JS kit `extensions/smashables`: `SmashKinds` (lamp snaps at 5 m/s, hydrant pops at 4.5, bin tumbles at 0.8, bench at 1.5, a light sign at 2.5; bollards and signal poles solid; masses, footprints, piece shapes), `SmashRules` (who breaks, the approach speed of a graze, what the car pays: min(3, speed x loss) of its speed, a dent and min(0.12, speed x damage) of damage; the loose piece's launch, snapped posts hinged at the base so they fall away from the car; hydrant jets 20 to 30 s by id; settling), `SweptFootprint` (the car's box swept one step ahead against a capsule footprint), `SmashTier` (live pieces, pooled pieces, jets, spill bits, arm radius: HIGH 24/36/6/18/16 m to MINIMAL 3/6/1/6/10 m), `SmashReset` (back whole 60 m away, 2.5 s unseen, not before 8 s), `DebrisLedger` (the pool: the oldest live piece rests, the oldest unseen piece at rest is taken back, a resting piece wakes when knocked); 0.2 adds `RiderJolt` (a bike rider's jolt from a prop) and `BumpOf` (a fallen piece in the road bumps a car or bike lightly); goldens from the JS kit | `cd unity/dotnet/GameSystems.Smashables.Tests && dotnet test` |

### Vehicles goldens

`unity/dotnet/GameSystems.Vehicles.Tests/Goldens/*.json` come from the JS: `node unity/dotnet/GameSystems.Vehicles.Tests/Goldens/generate-goldens.mjs`
(the crumple hits need three.js: `webxr-demo/node_modules`, or `THREE_MODULE=<path>/three.module.js`). The script first proves
its one-car tick bit-identical to `createVehicleDynamicsSystem` on the test physics. Errors are measured as
`|actual - expected| / max(|expected|, 1)`. Tolerances: 1e-6 per solver step, tyre and dent value; 1e-4 on scripted run end
states. In practice the port is bit-exact or within a few ulps (doubles everywhere the JS uses numbers, Float32 vertex
buffers where three.js uses them, V8's `Math.hypot` algorithm in `JsMath.Hypot`). An IL2CPP player may contract `a*b+c` into
FMA, which can move long runs by ulps; the goldens are a dotnet (RyuJIT) check.

### Traffic goldens

`unity/dotnet/GameSystems.Traffic.Tests/Goldens/*.json` come from the JS: `node unity/dotnet/GameSystems.Traffic.Tests/Goldens/generate.mjs <OpenCity repo> [ref]`.
The traffic core's source of truth is the OpenCity browser build (`src/systems/traffic`, `src/systems/scheduler`) plus the
`extensions/traffic-signals` kit at the commit OpenCity's `vendor.lock.json` pins; `stage.mjs` reads both from git objects, so
no checkout is touched. The scheduler runs on a fixed clock, so the runs are deterministic, and the generator proves its
harness report equal to `tools/real-traffic-sim.mjs` for each seed. Checked: IDM (random cases and every 11th call made by the
scenario runs) within 1e-6 relative (in practice bit-exact or one ulp), MOBIL decisions exactly; the signal controller's tick,
green group, stage, interval, remaining time, sinceGreen, history and snapshot / restore exactly for seeds 1, 1704, 20261210 over
five plans; the real lane graph's edges, samples and A* routes; and nine scenario runs (the ambient real graph, a scripted
arterial junction, the legacy grid with lane changes and scripted API calls) for seeds 7, 1704, 20261210, whose junction entries,
entry log and conflicts must match exactly and car states within 1e-6. Not ported yet (U6 or later): the police layer of
`index.js` (dispatch, dispatchResponse, releaseResponse), the intercept planners, carjack and telemetry.

### Crowd goldens

`unity/dotnet/GameSystems.Crowd.Tests/Goldens/*.json` come from the JS: `node unity/dotnet/GameSystems.Crowd.Tests/Goldens/generate.mjs <OpenCity repo> [ref]`.
`stage.mjs` reads OpenCity's `src/systems/population`, `src/systems/scheduler`, `appearance.js`, `districts.js` and `real-graph.js` and
the `extensions/ai` kit at the commit OpenCity's `vendor.lock.json` pins from git objects. `pedestrians.js` needs three.js, rigs and
physics, so `harness.mjs` transcribes its civilian path line by line (line references in the file) around the real population,
scheduler, motion, steering and appearance code; the host hooks (obstacle ray, crossing gate, view, loaded area) are callbacks on
both sides. Checked: the real-profile walk graph (seed 1704) and nearest-point queries, 3000 motion cases, steering with neighbours,
spawn picks, itineraries and escape paths with their generator states, 30 000 look values, districtAt; and three crowd runs (browser
HIGH 180 s across two districts with plaza spots and social holds, hurries and flees; 300 people in the rain 120 s; browser MINIMAL)
at 60 frames a second, every slot and counter at each snapshot. All of it matches bit for bit except yaw (`Math.Atan2` differs from
V8 by an ulp; checked at 1e-6). `CrowdBehaviourTests` covers what the browser does not have: the Unity HIGH crowd (1860 walkers)
staying inside its walk strips and out of solids, its frame cost, `RefillPerTick`, `SpawnClear`, `StaggerMoves`,
`SeedOnTierChange`, `ReseedJump` (a teleport seeds the tier around the new spot) and the conversations.

### Missions goldens

`unity/dotnet/GameSystems.Missions.Tests/Goldens/missions.export.json` (and its lock) is OpenCity's mission export:
`node tools/mission-export.mjs --out <dir>` in OpenCity, then `node Goldens/generate.mjs --export <dir>` here copies it and
regenerates `engine.golden.json`, `evaluate.golden.json` and `runner.golden.json` from `extensions/missions/`. The runner
goldens record every input (frame times, the world the host reports, failure reasons, retries and cancels) and every
output (returned values, world reads, host calls, events, objective state) per frame; the C# port must match them
exactly. `node Goldens/check-opencity.mjs <OpenCity checkout>` replays the same frames through OpenCity's
`src/game/missions/runner.js` and checks the export still carries `src/game/missions/data.js`.

### Cover open questions

COVER_PLAN lists 14 owner questions. All 14 were decided on 2026-12-11: every recommended default was accepted, so the
config keys below hold decided values (`CoverQuestions.Pending` lists them, and a test checks every key exists):

| Question | Config keys |
|---|---|
| Q2 entry mode | `cover.player.entryMode`, `cover.player.exit.pull` |
| Q3 auto-crouch | `cover.player.autoCrouch`, `cover.player.autoCrouchRadius` |
| Q4 cars stop bullets | `cover.sources.vehicle.blocksBullets`, `cover.sources.vehicle.glassStopsBullets` |
| Q5 new box props | `cover.sources.props.barrier`, `.dumpster`, `.crate_stack`, `.planter_tall`, `.utility_box` |
| Q6 hiding and wanted | `cover.player.exposeAfterFireS`, `cover.npc.flushAfterS`, `profiles.hostility` |
| Q7 blind fire | `cover.postures.blind.damageMul`, `cover.postures.blind.handsAboveLip`, `cover.player.blind.handsExposed` |
| Q8 abilities per tier | `cover.player.abilities.dash`, `.vault`, `.wrap`, `cover.tiers.MINIMAL.dashScanHz` |
| Q9 police arrest flow | `profiles.profiles.police.arrestOnQuietS`, `profiles.profiles.police.contactCover` |
| Q10 armed criminals | `profiles.profiles.criminal`, `profiles.hostility` |
| Q11 thin props | `cover.sources.props.bin`, `.fence`, `.bench` |
| Q14 prompts | `cover.hud.promptPolicy`, `cover.hud.promptRadius` |

Q1 (Cover on Q, gamepad B), Q12 (cover lands in Unity only; the web build is maintenance-only) and Q13 (the Unity port
starts now) have no key in the core.

City bench (50 real tiles of the OpenCity export, solid boxes only, props sized by kind; best of several runs on a shared
machine): 20,859 rails and 49,763 slots, median 303 rails per tile, tile build median about 9 ms and the busiest tile
(10,164 boxes, 972 rails, 2,256 slots, about 620 KiB) about 38-40 ms, `protects` about 1.1 us, a K=8 query with stub rays
about 0.08 ms; 0 slots inside solid boxes and 0 rails from pitched boxes. The export has no water or ground-coverage data
and no building footprints, so the on-water, off-ground and interior-face checks run on fixtures only.

## Using a kit from OpenCityUnity

GameSystems is too large (over 300 MB) for a Unity git-URL dependency, which clones the whole repository. OpenCityUnity
fetches the pinned `unity/Packages/<kit>` folders instead, with `tools/fetch-kits.mjs`:

- `kits.lock.json` in OpenCityUnity pins a GameSystems commit and the sha256 of every file of every kit it uses.
- `node tools/fetch-kits.mjs` takes a shallow, blob-filtered, sparse checkout of just those folders at that commit and
  copies them to `Packages/<name>/` (embedded packages, gitignored there). It is a no-op when the files already match.
  `--check` only verifies; `--from <dir>` reads a local clone instead of the network.
- `node tools/fetch-kits.mjs --update <commit-or-tag> [name..]` re-pins, for example to a per-package tag such as
  `com.gamesystems.core/v0.2.0`.
- OpenCityUnity's `tools/unity-run.mjs` copies the locked files into its editor slots, so slots never build against
  unpinned kit code.

So a kit change reaches the Unity client in three steps: land it here with its `dotnet test` project green, tag the
package (`<package>/v<version>`), then re-pin it in OpenCityUnity. The kits carry stable-GUID `.meta` files, so the
fetched copy imports identically in every checkout.
