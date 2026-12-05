# Vehicle requirements traceability

Generated from `extensions/vehicle-spec/traceability.json` by `extensions/vehicle-spec/tools/traceability-md.mjs`. Do not edit by hand. Source: docs/VEHICLE_SYSTEM_DIRECTION_2026-12.md section 2 (plus the bus and rail scope addition).

Every requirement of the direction plan section 2 maps to at least one field for every one of the eight classes, or to an explicit n/a with a reason. `webxr-demo/tests/vehicle-spec.test.js` resolves each reference against the schemas, data tables and dynamics interface, so a renamed field breaks the gate.

A reference is `<doc>:<path>`:

- `platform:` platform schema (package.* resolves in the class package)
- `vehicle:` vehicle.v3 schema
- `seats:` seats.v1 schema
- `build:` build.v1 schema
- `modifiers:` modifiers schema
- `components:` components schema
- `component:` a component id of the class
- `param:` a modifier parameter of the class
- `dynamics:` a dynamics key of the class
- `class:` a path in data/classes.json for the class
- `iface:` a method of the class dynamics interface
- `pose:` a seat pose of the class

## Summary (number of fields, or n/a)

| id | requirement | car | motorcycle | bicycle | boat | helicopter | plane | bus | rail |
|---|---|---|---|---|---|---|---|---|---|
| R2.1 | Hard points and crash structure (§2.1) | 6 | 6 | 6 | 6 | 6 | 6 | 6 | 6 |
| R2.2 | Closures on real hinges (and slides) (§2.1) | 6 | 6 | 6 | 6 | 6 | 6 | 6 | 6 |
| R2.3 | An engine bay (the power unit and its mounts) (§2.1) | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 |
| R2.4 | Glass panes (§2.1) | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| R2.5 | An interior (seats, cab, standing room) (§2.1) | 2 | 2 | 2 | 2 | 2 | 2 | 3 | 3 |
| R2.6 | Lamp assemblies (§2.1) | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| R2.7 | Bumpers, wings, mirrors and other body parts (§2.1) | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| R2.8 | Wheels with brakes (or the class equivalent) (§2.1) | 4 | 4 | 4 | 2 | 2 | 4 | 4 | 4 |
| R2.9 | Every part can open, deform, detach, shatter, be repaired or swapped (§2.1) | 8 | 8 | 8 | 8 | 8 | 8 | 8 | 8 |
| R2.10 | Platforms are shared between models (§2.1) | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| R3.1 | Per-panel deformation and crumple zones (§2.2) | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| R3.2 | Parts detach (and hang) (§2.2) | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| R3.3 | Per-pane glass cracks and shatters (§2.2) | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 |
| R3.4 | Tyres deflate and the vehicle runs on rims (class equivalent where there are no tyres) (§2.2) | 5 | 5 | 5 | 2 | 2 | 5 | 5 | 2 |
| R3.5 | Fuel-tank and engine damage affect the simulation (§2.2) | 5 | 5 | 2 | 5 | 5 | 5 | 5 | 3 |
| R3.6 | Scratches, dirt and mud are material layers (§2.2) | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| R4.1 | LODs, impostors, a fidelity ladder and quality tiers (§2.3) | 7 | 7 | 7 | 7 | 7 | 7 | 7 | 7 |
| R5.1 | Decals and liveries (§2.4) | 1 | 1 | 1 | 1 | 1 | 1 | 1 | 1 |
| R5.2 | Paint finishes (metallic, matte, pearl, chrome) and wraps (§2.4) | 1 | 1 | 1 | 1 | 1 | 1 | 1 | 1 |
| R5.3 | Body kits, wheels and tyres, tint, lights (§2.4) | 6 | 6 | 6 | 5 | 5 | 6 | 6 | 6 |
| R5.4 | Performance tuning that changes the physics (§2.4) | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 |
| R5.5 | A garage flow, with saves through the SaveService (§2.4) | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| R6.1 | Engine damage lowers power and top speed, then misfire, hesitation, overheating, smoke and a stall (§2.5) | 8 | 8 | n/a | 8 | 3 | 3 | 8 | 2 |
| R6.2 | Flat tyres pull and cut grip; rims give very low grip and sparks (§2.5) | 5 | 5 | 5 | n/a | n/a | 5 | 5 | 3 |
| R6.3 | Bent suspension changes alignment (pull, wobble); damaged steering is slow (§2.5) | 7 | 5 | 5 | 3 | 4 | 4 | 7 | 4 |
| R6.4 | Dragging parts add drag and noise (§2.5) | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 |
| R6.5 | All of it gradual: per-component health feeds one tunable mapping shared with tuning (§2.5) | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| R6.6 | A test-drive gate per milestone (§2.5) | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| R7.1 | Each class has its own dynamics (§2.6) | 7 | 7 | 7 | 7 | 7 | 7 | 7 | 7 |
| R7.2 | Rider animation: mount and dismount, sitting, lean, pedalling, pilot pose (§2.6) | 7 | 9 | 10 | 7 | 7 | 7 | 7 | 7 |
| R7.3 | Its own hero vehicle (a worked example platform, vehicle, seats and build) (§2.6) | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 |
| R7.4 | Boats build on the C15 water extension (§2.6) | n/a | n/a | n/a | 5 | n/a | n/a | n/a | n/a |
| R8.1 | Bus: heavy road platform with optional articulation (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | 6 | n/a |
| R8.2 | Many seats, including standing room with handholds (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | 5 | 5 |
| R8.3 | Door sets that open at stops (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | 7 | 6 |
| R8.4 | Bus: rear engine and air brakes (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | 6 | n/a |
| R8.5 | Rail: bogies on splines (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | n/a | 6 |
| R8.6 | Rail: couplings and consists (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | n/a | 8 |
| R8.7 | Rail: pantograph or third rail (cosmetic) (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | n/a | 2 |
| R8.8 | Rail: derailment thresholds (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | n/a | 4 |
| R8.9 | Collision between rail and road vehicles (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | 1 | 3 |
| R8.10 | A driver cab (scope addition (T1)) | n/a | n/a | n/a | n/a | n/a | n/a | 2 | 3 |

42 requirements x 8 classes = 336 cells; 260 map to fields and 76 are n/a with a reason (listed below).

## Detail

### R2.1 Hard points and crash structure

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `platform:hardPoints`, `platform:structure.safetyCell`, `platform:structure.crashRails`, `platform:structure.crumpleZones`, `platform:structure.foldLines`, `class:requiredHardPoints`

### R2.2 Closures on real hinges (and slides)

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `platform:structure.mounts`, `vehicle:parts.*.joint`, `vehicle:parts.*.pivot`, `vehicle:parts.*.axis`, `vehicle:parts.*.openAngleRad`, `vehicle:parts.*.slide`

### R2.3 An engine bay (the power unit and its mounts)

- **car, motorcycle, boat, helicopter, plane, bus**: `platform:systems.engine`, `platform:systems.drive`, `component:engine`
- **bicycle**: `platform:systems.engine`, `platform:systems.drive`, `component:chain`
- **rail**: `platform:systems.engine`, `platform:systems.drive`, `component:traction_motor`

### R2.4 Glass panes

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `platform:glass`, `vehicle:parts.*.glass`, `component:glass`, `build:condition.glass`

### R2.5 An interior (seats, cab, standing room)

- **car, motorcycle, bicycle, boat, helicopter, plane**: `platform:seats`, `seats:seats`
- **bus, rail**: `platform:seats`, `seats:seats`, `platform:standingZones`

### R2.6 Lamp assemblies

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `platform:lamps`, `vehicle:lamps`, `component:lamp`, `build:lights`

### R2.7 Bumpers, wings, mirrors and other body parts

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `vehicle:parts.*.kind`, `platform:slots`, `vehicle:slots`, `component:panel_attach`

### R2.8 Wheels with brakes (or the class equivalent)

- **car, motorcycle, bicycle, plane, bus**: `platform:wheels`, `platform:systems.brakes`, `component:brake`, `param:brakeScale`
- **boat**: `platform:systems.brakes`, `component:propeller`
- **helicopter**: `platform:systems.brakes`, `component:main_rotor`
- **rail**: `platform:package.bogies`, `platform:systems.brakes`, `component:brake_system`, `param:brakeScale`

### R2.9 Every part can open, deform, detach, shatter, be repaired or swapped

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `vehicle:parts.*.attach`, `vehicle:parts.*.deform`, `vehicle:parts.*.repair`, `vehicle:parts.*.slot`, `build:parts`, `build:condition.detached`, `component:panel_dent`, `component:panel_attach`

### R2.10 Platforms are shared between models

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `vehicle:platform`, `platform:id`, `platform:dynamics.base`, `platform:package`

### R3.1 Per-panel deformation and crumple zones

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `platform:structure.crumpleZones`, `vehicle:parts.*.deform`, `component:panel_dent`, `build:condition.dents`

### R3.2 Parts detach (and hang)

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `vehicle:parts.*.attach`, `component:panel_attach`, `component:body`, `build:condition.detached`, `build:condition.hanging`

### R3.3 Per-pane glass cracks and shatters

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `component:glass`, `build:condition.glass`, `vehicle:parts.*.glass`

### R3.4 Tyres deflate and the vehicle runs on rims (class equivalent where there are no tyres)

- **car, motorcycle, bicycle, plane, bus**: `component:tyre`, `component:rim`, `param:gripScale`, `param:extraRollingN`, `param:radiusScale`
- **boat**: `component:hull_section`, `param:ingressLps`
- **helicopter**: `component:landing_gear`, `param:legCollapse`
- **rail**: `component:wheelset`, `param:derailThresholdScale`

### R3.5 Fuel-tank and engine damage affect the simulation

- **car, motorcycle, bus**: `component:fuel_tank`, `component:fuel_line`, `component:engine`, `param:torqueScale`, `param:fuelLeakLps`
- **bicycle**: `component:chain`, `param:driveScale`
- **boat**: `component:fuel_tank`, `component:fuel_line`, `component:engine`, `param:thrustScale`, `param:fuelLeakLps`
- **helicopter**: `component:fuel_tank`, `component:fuel_line`, `component:engine`, `param:engineMaxKw`, `param:fuelLeakLps`
- **plane**: `component:fuel_tank`, `component:fuel_line`, `component:engine`, `param:thrustMaxN`, `param:fuelLeakLps`
- **rail**: `component:traction_motor`, `param:tractionScale`, `param:fuelLeakLps`

### R3.6 Scratches, dirt and mud are material layers

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `build:condition.scratches`, `build:condition.wear`, `vehicle:parts.*.material`, `build:paint`

### R4.1 LODs, impostors, a fidelity ladder and quality tiers

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `class:fidelity`, `class:lodTriangles`, `vehicle:lods`, `vehicle:lodStats`, `iface:setTier`, `iface:setQuality`, `platform:fidelity`

### R5.1 Decals and liveries

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `build:livery`

### R5.2 Paint finishes (metallic, matte, pearl, chrome) and wraps

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `build:paint`

### R5.3 Body kits, wheels and tyres, tint, lights

- **car, motorcycle, bicycle, plane, bus**: `build:parts`, `build:glassTint`, `build:lights`, `build:accessories`, `vehicle:slots`, `build:wheels`
- **boat, helicopter**: `build:parts`, `build:glassTint`, `build:lights`, `build:accessories`, `vehicle:slots`
- **rail**: `build:parts`, `build:glassTint`, `build:lights`, `build:accessories`, `vehicle:slots`, `build:consist`

### R5.4 Performance tuning that changes the physics

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `build:upgrades`, `modifiers:upgrades`, `modifiers:params`

### R5.5 A garage flow, with saves through the SaveService

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `build:schema`, `class:ownable`, `class:garageSlotKinds`, `iface:capture`, `iface:restore`

### R6.1 Engine damage lowers power and top speed, then misfire, hesitation, overheating, smoke and a stall

- **car, motorcycle, bus**: `component:engine`, `component:cooling`, `param:torqueScale`, `param:revLimitScale`, `param:throttleLagS`, `param:misfireDuty`, `param:coolantHeatScale`, `param:stallChancePerS`
- **bicycle**: n/a: Human powered: no engine. The chain and gears (param:driveScale, param:gearRangeScale) are the equivalent.
- **boat**: `component:engine`, `component:cooling`, `param:thrustScale`, `param:revLimitScale`, `param:throttleLagS`, `param:misfireDuty`, `param:coolantHeatScale`, `param:stallChancePerS`
- **helicopter**: `component:engine`, `param:engineMaxKw`, `param:misfireDuty`
- **plane**: `component:engine`, `param:thrustMaxN`, `param:misfireDuty`
- **rail**: `component:traction_motor`, `param:tractionScale`

### R6.2 Flat tyres pull and cut grip; rims give very low grip and sparks

- **car, motorcycle, bicycle, plane, bus**: `component:tyre`, `param:gripScale`, `param:longStiffnessScale`, `param:corneringStiffnessScale`, `param:extraRollingN`
- **boat**: n/a: No tyres. A breached hull section pulls and slows the boat (component:hull_section, param:ingressLps).
- **helicopter**: n/a: No tyres. Skid or gear damage is covered by component:landing_gear.
- **rail**: `component:wheelset`, `param:derailThresholdScale`, `param:extraRollingN`

### R6.3 Bent suspension changes alignment (pull, wobble); damaged steering is slow

- **car, bus**: `component:alignment`, `component:suspension`, `component:steering`, `param:toeRad`, `param:camberRad`, `param:steerRatioScale`, `param:steerLagS`
- **motorcycle, bicycle**: `component:fork`, `component:frame`, `param:wobbleGain`, `param:forkOffsetRad`, `param:steerLagS`
- **boat**: `component:rudder`, `param:rudderAuthority`, `param:steerLagS`
- **helicopter**: `component:controls`, `param:controlLagS`, `param:cyclicAuthority`, `param:pedalAuthority`
- **plane**: `component:aileron`, `component:elevator`, `component:rudder`, `param:authorityScale`
- **rail**: `component:bogie_suspension`, `param:derailThresholdScale`, `component:cab_controls`, `param:controlLagS`

### R6.4 Dragging parts add drag and noise

- **car, motorcycle, bicycle, bus**: `build:condition.hanging`, `param:dragExtraN`, `component:body`
- **boat**: `build:condition.hanging`, `param:dragLinear`, `component:body`
- **helicopter**: `build:condition.hanging`, `param:dragCdA`, `component:body`
- **plane**: `build:condition.hanging`, `param:cd0`, `component:body`
- **rail**: `build:condition.hanging`, `param:davisC`, `component:body`

### R6.5 All of it gradual: per-component health feeds one tunable mapping shared with tuning

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `components:components.*.stages`, `modifiers:damage`, `modifiers:upgrades`, `modifiers:environment`, `build:condition.components`

### R6.6 A test-drive gate per milestone

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `class:testDrive.metrics`, `class:testDrive.damageCases`

### R7.1 Each class has its own dynamics

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `class:dynamicsDef`, `class:dynamics.factory`, `class:controls`, `class:state`, `iface:setControls`, `iface:step`, `platform:dynamics.base`

### R7.2 Rider animation: mount and dismount, sitting, lean, pedalling, pilot pose

- **car, boat, helicopter, plane, bus, rail**: `seats:seats.*.pose`, `seats:seats.*.ik`, `seats:seats.*.entry`, `seats:seats.*.exit`, `iface:enter`, `iface:exit`, `class:seatPoses`
- **motorcycle**: `seats:seats.*.pose`, `seats:seats.*.ik`, `seats:seats.*.entry`, `seats:seats.*.exit`, `iface:enter`, `iface:exit`, `class:seatPoses`, `dynamics:maxLeanRad`, `seats:seats.*.helmet`
- **bicycle**: `seats:seats.*.pose`, `seats:seats.*.ik`, `seats:seats.*.entry`, `seats:seats.*.exit`, `iface:enter`, `iface:exit`, `class:seatPoses`, `dynamics:maxLeanRad`, `dynamics:crankLengthM`, `seats:seats.*.helmet`

### R7.3 Its own hero vehicle (a worked example platform, vehicle, seats and build)

- **car, motorcycle, bicycle, boat, helicopter, plane, bus, rail**: `platform:status`, `class:lodTriangles`, `platform:package`

### R7.4 Boats build on the C15 water extension

- **car, motorcycle, bicycle, helicopter, plane, bus, rail**: n/a: Not a water vehicle.
- **boat**: `class:dynamics.needs`, `platform:package.hullSections`, `dynamics:buoyancyPointsPerSection`, `component:hull_section`, `param:ingressLps`

### R8.1 Bus: heavy road platform with optional articulation

- **car, motorcycle, bicycle, boat, helicopter, plane, rail**: n/a: Bus only.
- **bus**: `platform:package.axles`, `platform:package.articulation`, `dynamics:articulation`, `component:articulation`, `param:articulationStiffnessScale`, `class:dynamics.wraps`

### R8.2 Many seats, including standing room with handholds

- **car, motorcycle, bicycle, boat, helicopter, plane**: n/a: Seated vehicle; platform.seats lists the seats and no standing room is modelled.
- **bus, rail**: `platform:seats`, `platform:standingZones`, `seats:seats.*.standingHold`, `seats:seats.*.priority`, `pose:stand`

### R8.3 Door sets that open at stops

- **car, motorcycle, bicycle, boat, helicopter, plane**: n/a: No passenger door sets (class closures are in platform.structure.mounts).
- **bus**: `platform:package.doorSets`, `dynamics:doorCycleS`, `seats:seats.*.doorSet`, `iface:setDoors`, `iface:boardingState`, `component:door_mechanism`, `param:doorJam`
- **rail**: `platform:package.doors`, `seats:seats.*.doorSet`, `iface:setDoors`, `iface:boardingState`, `component:door_mechanism`, `param:doorJam`

### R8.4 Bus: rear engine and air brakes

- **car, motorcycle, bicycle, boat, helicopter, plane, rail**: n/a: Bus only.
- **bus**: `platform:package.engineLocation`, `dynamics:airBrakes`, `component:air_system`, `param:airBrakeLagS`, `param:airPressureLossKpaPerS`, `dynamics:kneel`

### R8.5 Rail: bogies on splines

- **car, motorcycle, bicycle, boat, helicopter, plane, bus**: n/a: Rail only.
- **rail**: `platform:package.bogies`, `iface:setTrack`, `class:dynamics.needs`, `dynamics:tractionCurve`, `dynamics:serviceBrakeCurve`, `dynamics:emergencyBrakeCurve`

### R8.6 Rail: couplings and consists

- **car, motorcycle, bicycle, boat, helicopter, plane, bus**: n/a: Rail only.
- **rail**: `platform:package.couplers`, `platform:package.consist`, `build:consist`, `iface:couple`, `iface:uncouple`, `component:coupler`, `param:couplerBreakN`, `dynamics:couplerStiffnessNPerM`

### R8.7 Rail: pantograph or third rail (cosmetic)

- **car, motorcycle, bicycle, boat, helicopter, plane, bus**: n/a: Rail only.
- **rail**: `platform:package.currentCollection`, `component:current_collector`

### R8.8 Rail: derailment thresholds

- **car, motorcycle, bicycle, boat, helicopter, plane, bus**: n/a: Rail only.
- **rail**: `dynamics:derailLateralAccelMps2`, `dynamics:derailLoadTransferMax`, `param:derailThresholdScale`, `class:state`

### R8.9 Collision between rail and road vehicles

- **car, motorcycle, bicycle, boat, helicopter, plane**: n/a: Road-versus-rail contact is reported to the rail class (reportRoadCollision); this class needs no extra field.
- **bus**: `iface:damageBody`
- **rail**: `iface:occupancy`, `iface:reportRoadCollision`, `class:state`

### R8.10 A driver cab

- **car, motorcycle, bicycle, boat, helicopter, plane**: n/a: Controlling seat is an ordinary driver, pilot or rider seat (platform.seats.role).
- **bus**: `pose:cab_driver`, `platform:seats`
- **rail**: `pose:cab_driver`, `platform:package.cab`, `component:cab_controls`
