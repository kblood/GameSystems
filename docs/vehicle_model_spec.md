# Vehicle model spec v2 (realistic car family)

> Schema 3 and the other vehicle classes (motorcycle, bicycle, boat, helicopter, plane, bus, rail) are specified in [vehicle_class_spec.md](vehicle_class_spec.md); a v2 file stays valid under it.

Contract between the Blender car generators (`scripts/car_<id>.py`) and the runtime
(`extensions/vehicle`, `extensions/vehicle-dynamics`, `vehicle/visuals.js`). The Aster sedan
(schema 1) stays valid; new cars use schema 2. All designs are original: no real make, model,
logo, badge, grille signature or licence plate text.

## Units, axes, origin
- Metres; GLB +Y up, +Z forward (Blender: +Z up, -Y forward, same as `car_aster.py`).
- Root origin on the ground at the centre of the wheelbase/track. Closed pose at frame 1.

## Required nodes (glTF names)
- `Body` (chassis root for heave/pitch/roll), and for each wheel `<label>`:
  `Steer_<label>` (steering carrier, rotates +Y; rear wheels have one too, unrotated)
  containing `Wheel_<label>` (spin pivot, rotates +X). Labels: `FL FR RL RR`.
- One pivot node per openable part, named in `vehicle.json` `parts[*].node`, origin exactly on
  the hinge axis. Children move with it (glass, handles, trim, interior door card).
- Lamps: `Lamp_Head_L/R`, `Lamp_Tail_L/R`, `Lamp_Brake_L/R`, `Lamp_Reverse_L/R`,
  `Lamp_Indicator_{FL,FR,RL,RR}` — emissive materials with emissive strength 0 when off
  (runtime raises it); separate material per lamp function.
- `Seat_<seatId>` empties at the hip (H-point) of each seat.
- `Cargo` empty at the centre of the trunk/boot floor; `CargoVolume` box mesh (hidden,
  material `__cargo_volume`, excluded from rendering by the runtime) with the usable volume.
- `Glass_*` meshes for every pane (shoot/break later), `Tire_<label>` mesh under each wheel.

## Parts (schema 2: data-driven, no hard-coded list)
`vehicle.json` `parts` is a map `id -> { node, kind, side, pivot, axis, openAngleRad,
openSeconds?, lockable?, slide? }`.
- `kind`: `door | hood | trunk | hatch | tailgate | fuel_flap`. `side`: `left | right | rear | front | null`.
- At least 2 doors (`door_fl`, `door_fr`); 4-door cars add `door_rl`, `door_rr`.
- Exactly one rear load opening (`trunk`, `hatch` or `tailgate`) which must actually open
  to reveal a modelled, lined cargo area (carpet, side trim, latch, gas struts or hinges,
  boot lamp) with real empty space — not a solid block.
- `hood` opens to an engine bay with plausible modelled detail (engine cover, strut tops,
  reservoirs, battery). `fuel_flap` optional but recommended.
- Each part also gets a glTF animation clip `Open_<node>` (frame 1 closed, frame 31 open).

## Cargo (usable trunk)
`vehicle.json` `cargo: { node: 'Cargo', part: '<trunk part id>', sizeM: [x,y,z],
offsetM: [x,y,z], capacityL, accessFraction: 0.6, maxItemM: [x,y,z] }` — local box of usable
space; items can be stored/taken only while that part is open ≥ accessFraction. The runtime
stores contents via the existing container ledger (backpack/furniture) — not part of the model.

## Seats
`<id>.seats.json` (`gamesystems.vehicle-seats.v1`, same as `aster_sedan.seats.json`): seat
position/quaternion at H-point, `door`, `entry`, `exit` ground points ≥ 0.35 m outside the body.
2-door cars: rear seats (if any) use the front door with `requiresFrontSeatFolded: true`.

## Dynamics sidecar
`vehicle.json` `dynamics` with the same keys as `ASTER_DYNAMICS` in
`extensions/vehicle-dynamics/tuning.js` (mass, wheelbase, track, radius, centre of mass,
chassis box, suspension, grip, brakes, gear ratios, torque curve…), plausible for the class.

## LODs and budgets (realism with tiers)
| File | Use | Triangles | Materials | Textures |
|---|---|---:|---:|---|
| `<id>.glb` LOD0 | player car, close-ups | ≤ 160k | ≤ 24 | baked 2k maps |
| `<id>_lod1.glb` | nearby traffic | ≤ 45k | ≤ 12 | 1k |
| `<id>_lod2.glb` | far traffic | ≤ 8k | ≤ 4 | 512, interior as flat dark glass |
All LODs keep the same wheel, steer, Body and part pivot node names (LOD2 may omit interior
and cargo detail but keeps pivots). Hyper-realism comes from shape and shading, not triangles:
accurate proportions, consistent panel gaps (3–5 mm), bevels with weighted normals, baked
AO/normal/curvature maps, clearcoat metallic paint with flake normal, rubber with sidewall
lettering baked to normal map (original text only), tread pattern, brake discs/calipers,
layered headlamps (reflector, lens, projector), tinted laminated glass with transmission,
interior with dashboard, gauges, steering wheel, seats with stitching normal detail, belts,
pedals, mirrors. Paint colour must be a single tintable base-colour material (`Paint`).
KTX2 optional later; PNG/JPEG in GLB now. Report actual counts per LOD.

## Outputs per car
`scripts/car_<id>.py` (deterministic, headless, same style as `car_aster.py`),
`src/vehicles/<id>.blend`, `export/vehicles/<id>.glb`, `<id>_lod1.glb`, `<id>_lod2.glb`,
`<id>.vehicle.json` (schema 2), `<id>.seats.json`, Cycles QA renders in
`tests/out/vehicle/<id>_{closed,open,trunk,interior}.png` (gitignored), and an entry in `catalog.json`.

## Schema 3 (superset of 2)
`"schema": 3` adds a vehicle `class` (`car`, `motorcycle`, `bicycle`, `boat`, `helicopter`, `plane`, `bus`, `rail`; v1/v2 are `car`), an
optional `platform` link, per-part metadata (`slot`, `joint`, `massKg`, `attach`, `zone`, `deform`, `glass`, `component`, `material`,
`repair`, `collider`; the schema-2 closure kinds stay valid plus class-specific kinds) and per-seat `pose`, `hPoint`, `mountSide`, `ik`,
`helmet`, `ejectable`, `carjack`. The car body rules still hold for `class: 'car'`; other classes drop door, cargo and 4-wheel requirements.
Structural checks: `extensions/vehicle/schema3.js`; the full JSON Schemas belong to the vehicle-spec extension. Rendering: `vehicle_render.md`.
