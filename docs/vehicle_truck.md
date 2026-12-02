# Tolvan T75 box truck

`tolvan_box` is an original two-axle, medium-duty cab-over box truck for the schema 2 vehicle system. It reuses the car pipeline: `scripts/car_tolvan_box.py` builds `src/vehicles/tolvan_box.blend`, the three GLB LODs, and the `.vehicle.json` and `.seats.json` sidecars. QA stills go to `tests/out/vehicle/tolvan_box_*.png`.

```
C:\Tools\Blender\blender.exe --factory-startup -b --python scripts/car_tolvan_box.py -- [--quick] [--no-render] [--renders=closed,rear,side,front,cargo,interior,service,wheel]
```

## Specification

| | |
|---|---|
| Layout | Cab-over, two doors, two runtime seats (a fold-down middle jump seat is visual only) |
| Size | 7.62 m long, 2.44 m wide over the box (3.11 m over mirrors), 3.40 m high |
| Wheelbase / track | 4.20 m; steer track 2.00 m, rear duals centred at ±0.94 m (one physics wheel per side, `trackM` 1.94) |
| Tyres | 245/70 R19.5 rib tyres on 10-hole steel discs (r 0.42 m); duals on the rear axle |
| Mass | 6,000 kg kerb, 1,500 kg payload, 7,500 kg gross |
| Drive | Rear-wheel drive (`rearDrive: 1`), 640 Nm diesel, six speeds, direct top gear runs out of revs near 95 km/h |
| Cargo | 2.28 × 2.05 × 5.34 m hold (≈25 m³), overhead roll-up door (`RollDoor`, `tailgate` kind) |
| Fuel / battery | 150 L diesel, 12.6 V 1,680 Wh |
| Crash | `crushThresholdMps` 5, `crushStrength` 3.5: the same delta-v produces under a third of a car's chassis damage |

The centre of mass sits 1.20 m above the ground and 0.21 m ahead of mid-wheelbase, giving a static stability factor (`trackM / 2h`) of 0.81. Tyre grip of 0.78 is just under it. Steady cornering slides the tyres. An abrupt full-lock turn above about 65 km/h, or a hard swerve at 90 km/h, overshoots in roll and tips the laden truck. Cargo raises the operating mass but not the authored centre of mass. The heavier truck compresses its springs and anti-roll further, so the laden truck tips sooner than the empty one.

## Model nodes

The model follows [vehicle_model_spec.md](vehicle_model_spec.md). Movable and breakable parts are authored as separate nodes, so OpenCity's vehicle-rig split rules do not need to cut it.

- Parts: `Door_FL`, `Door_FR` (front-edge hinges), `Hood` (front service flap, top hinge), `RollDoor`, `FuelCap` (on the right-hand diesel tank).
- Breakables: `Bumper_Front`, `Bumper_Rear` (underrun bar), `Mirror_L`, `Mirror_R` (pivots on the cab corners), `Glass_Windshield`, `Glass_Door_FL`, `Glass_Door_FR`, `Glass_Rear`, and every lamp node.
- Dentable skins: the cab and fairing use `Paint`, and the box sides, front and roof use `Box_Skin`. Both are refined to edges of about 0.11 m so the runtime dent layer has vertices to move.
- Wheels: `Steer_<FL|FR|RL|RR>` > `Wheel_<label>` > `Tire_<label>`. Each rear `Wheel` node carries both dual tyres, so one physics wheel drives both visuals.
- LOD budgets are scaled for size: LOD0 ≈165k triangles and 23 materials, LOD1 ≈52k and 11, LOD2 ≈9.3k and 4 (Paint, head, tail, palette atlas).

## Dynamics keys used by the truck

These keys are additive. Their defaults reproduce the existing cars.

- `rearDrive` sets the share of drive torque at the rear axle.
- `chassisClearance`, `chassisBelly`, and `chassisBellyLength` shape the two-box collider. The truck uses 0.2, 0.2, and 1.75. The upper box then spans the full cab and box from 0.59 m to 3.40 m, and the belly covers the frame between the axles.

The definition also records `vehicleClass: "truck"`, `payloadKg`, and an `axles` list (position, wheel names, steer, driven, track, tyres per hub, and dual spacing). The loader ignores these fields. Hosts can use them for traffic profiles, and they anchor a future multi-axle solver.

## Extending to three axles or a trailer

The solver, tyre state, and checkpoints assume exactly four wheels (`WHEEL_NAMES`, `treadSpeed[4]`, `tireProfiles[0..3]`, and the 4-wide arrays in tire damage and checkpoints). A tandem rear axle needs:

1. A wheel list built from `axles` instead of `WHEEL_NAMES`, with per-axle `zM`, `trackM`, `steer`, and drive share. Suspension load would then be split by each axle's spring.
2. Tire state, damage, and checkpoints sized by wheel count, with a schema bump for saved games that carry four-tire arrays.
3. A steering model for a non-steered tandem: the effective wheelbase runs to the tandem centre, and tandem scrub adds yaw resistance in tight turns.
4. In the visuals, `Steer_`/`Wheel_`/`Tire_` nodes for the extra labels, such as `RL2` and `RR2`.

A trailer needs:

1. A hitch point on the tractor (`hitchM` in the definition) and a kingpin or drawbar point on the trailer.
2. A second dynamics body with its own axles. The host physics adapter needs a ball or hinge constraint, with a yaw limit for jack-knife, which `extensions/host/physics.js` does not expose yet.
3. Brake and lamp signals forwarded from tractor to trailer, and coupled checkpoints so both bodies restore together.
4. Traffic support: path following that tracks the trailer's off-tracking, and gap and junction checks that use the combined length.

Cargo can stay per-body. A trailer is another `cargo` hold whose mass applies to its own body.

## cannon-es at 7.5 t

Measured against the 1.1 t Aster on the same flat track and in OpenCity:

- Resting stability is unaffected. Braked to a stop from 8 m/s, the truck comes to rest in 1.37 s and the Aster in 1.15 s, in all three tiers. Neither shows residual body motion afterwards, with or without the brake held. The springs (150 kN/m, 9 kN·s/m per corner) give a damping ratio of about 0.3, close to the cars'.
- The raycast suspension carries the gross mass within its travel. Laden static compression is 0.08 to 0.2 m on every wheel, and no chassis box contacts the ground.
- In contacts, the mass ratio dominates. At 12 km/h the truck shoves a parked Aster 1.7 m sideways with no damage on either body. At 45 km/h into a 2 t SUV's flank, the SUV loses about 45 % health and can be rolled onto its roof, while the truck's mass-aware delta-v stays under its 5 m/s threshold and it takes no damage. Contact solving stays stable at this ratio, with no penetration or jitter, but the lighter body takes almost all of the impulse. That is physically right, but dramatic in play.
- Rollover is the main behavioural difference. The car slides in an abrupt full-lock turn at 20 m/s, while the laden truck lifts its inside wheels and tips.

## Jolt parity

The same authored compound collider, centre of mass, rear-drive split and crush strength run through both physics adapters. The truck tests exercise payload changes, acceleration, braking, lane changes, rollover and wall damage on each backend.

In the 45 km/h Tolvan-versus-Aster parity fixture, the Aster gained 11.34 m/s forward speed on Cannon and 9.65 m/s on Jolt. Its health fell by 13.0% and 11.7% respectively. The Tolvan lost 2.96 m/s on Cannon and 2.53 m/s on Jolt, with no chassis damage on either. The laden full-lock test first tipped at 19 m/s on both backends, using 1 m/s increments.
