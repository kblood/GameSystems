# Vehicle damage: crumple any car model

`extensions/vehicle-damage` makes a vehicle model crumple where it is hit. It works on any three.js `Object3D`. The model does not need named panels, a split GLB or a damage rig.

## Attach it to a car

```js
import { attachVehicleDamage } from './vendor/extensions/vehicle-damage/visuals.js';
const damage = attachVehicleDamage(carRoot, { THREE, mass: 1400, quality: 'HIGH' });
physics.onContact(c => c.a === carBody && damage.hit({ point: c.point, normal: c.normal, impulse: c.impulse }));
```

- `point` and `normal` are in world space. The normal points out of this car, towards what it hit. This is the `a` side of a GameSystems physics contact.
- The severity is the car's delta-v, in one of three forms:
  - `deltaV` in m/s.
  - `impulse` in N·s, divided by `mass`.
  - `speed`, the closing speed in m/s. Half of it is used, which matches a hit on a car of equal mass.
- Several contact reports from one crash should pass the same `crash` id. They then deepen one dent instead of stacking up. Without an id, every call is treated as its own crash.
- `damage.dispose()` restores the original geometry and materials.
- `damage.reset()` removes the dents and keeps the attachment.

If the host already has model-frame values, it can pass `localPoint` and `localNormal` instead of world values. vehicle-dynamics does this.

## What it does by itself

**Discovery.** `createCrumple` (in `crumple.js`) walks every mesh under the root, including all LOD levels and hidden, skinned or cloned meshes, and sorts each one:

| Kind | Matched by | Behaviour |
|---|---|---|
| Skipped | The node or one of its ancestors is named like a wheel, tire, rim, hub, brake, caliper or `Steer_*`, or appears in the `wheels` list. Also skipped: interior names (seat, dash, steering) and `InstancedMesh`. | Never deformed. |
| Glass | `transmission > 0`, transparent with opacity below 0.95, or named glass, window or windshield. | Crushed like the body. Cracks once it is pushed in more than 3 cm. |
| Lamp | Named lamp, light, LED or indicator. | Crushed like the body. Goes dark once it is pushed in more than 1.5 cm. |
| Body | Everything else. | Crushed. |

**Crush model.** The work is done in model space. For a hit at point `P` with outward normal `n`:

- Each vertex `v` has a height over the contact plane, `h = (v − P)·n`.
- It also has a lateral distance from the contact axis, `l`. Horizontal offsets count `1 / widthRatio` (1.5): what strikes a car (another car's bumper and nose, a wall) meets it in a band that is wider along the ground than it is tall, so the dent reaches 1.5 times further along a door or across a nose than up and down. A hit from above or below stays round.
- Only vertices up to `max(0.3 m, 1.5·D)` in front of the contact plane take part. The contact is on the surface, so metal far ahead of it, such as the nose when the contact is on a door, is not part of this dent.
- Every vertex in front of the crushed plane is pushed back onto it: `v' = v − n·max(0, h + D·f(l/R)·(1 + w·wrinkle(v)))`, where `f(t) = (1 − t²)²`.

**Onto the skin.** Every hit is first slid inwards along `−n` onto the outermost undented body vertex within `max(0.12 m, 0.35·R)` of the axis. A physics host reports a car-to-car contact on its collision box, which sits 5–10 cm outside a door's skin (the Vireo's box face is at x = 0.94 m, its door at 0.88 m), and a dent measured from that plane lost those centimetres: a 21 cm crush left a 15 cm dent, less on a curved door. The undented surface is used so an earlier dent cannot pull a later contact in. A bumper that sticks out past the contact is not moved outwards: it is crushed back to the contact and beyond.

**Hits without a normal.** Some hosts report a point without a normal, often computed from the body origin (a staged police PIT, for example). For these, `n` is the dominant axis from the car's centre to the point, and it never points down. The point is then moved:

1. Onto the bounding-box face along `n`, and up to the panel area.
2. Onto the skin, as above. A curved body sits inside its widest point (door tumblehome, arches, mirrors), often by more than a light scrape's 1–2 cm dent reaches. Without this step, such a hit dents nothing.

Crushed vertices on surfaces that run along `n`, such as a hood or roof in a frontal hit or a sill in a side hit, also buckle sideways. They move along their own normal, with the `n` part removed, by `min(amount, D) · buckle · fold(v)`. Downward-facing panels, such as an undertray or lower valance, do not buckle, so they never fold into the road. The fold pattern is smooth and runs from −0.25 to 1, so the metal mostly bulges out with a few creases pulled in. Faces that point into the hit, such as a door skin or bumper face, have nothing left once the `n` part is removed, so they dish in cleanly.

The effect:

- A bumper, nose or door flattens and caves in.
- The hood and wings behind a crushed nose ripple up and down.
- Smooth position-based folds (`wrinkle`) crease the crushed metal.
- Vertices that are already crushed deeper do not move again.

**Depth and radius.** The crash dissipates `e = (Δv − 0.8)² / 2` J per kg above the elastic threshold (`crumpleEnergy`). A crush zone of constant stiffness `k` per kg stores `k·x² / 2`, so the crush is `x = √(2e / k)`, linear in Δv: `0.052 · (Δv − 0.8)` m for a nose or tail. A flank (doors, sills, B-pillar) is far softer: a normal straight across the car crushes `sideSoftness` = 1.5 times deeper, blended by `n.x²` (`crumpleSoftness`), so a corner gets part of it.

**Corners.** A physics host reports a contact with the normal of one box face, so a hit on the front corner arrives as a flank normal or as a nose normal. A plane along either one crushes the wing, or the bumper, and slides along the other, which reads as a folded wing seen straight on and not at all from the chase or a 3/4 view. `cornerNormal` turns the normal towards the neighbouring face by how near the contact is to that face (`cornerZone` = 0.22 of the car's extent along it, smoothstep, up to 45� at the corner), but only when the contact is also near the face the normal points at; a flank contact reported with a lengthwise normal, a mid-face hit and a hit from above are left alone. A corner is also the softest part of the structure, so the depth grows by `cornerGain` (0.6) at the corner (still capped). The wing, the bumper corner and the lamp then cave in along the diagonal and read from every side.

When a hit has to shrink to fit the tier's vertex cap and the first fit leaves the cap less than 70 % used, one more pass tries a radius half way back up to the one that was too big.

- `D = 0.052 · softness · (Δv − 0.8)` m. It is capped at 0.7 m, and at 36 % of the car's extent along `n` (about 0.65 m into the side of a 1.8 m wide car).
- `R = 0.4 + 0.9·D` m (vertically; 1.5 R along the ground).

Δv is per car. In a hit on a parked car of the same mass each car takes half the closing speed, a quarter of the wall energy each.

| Hit | Δv | Nose crush | Door crush | Radius |
|---|---|---|---|---|
| 40 km/h into a parked car of the same mass | ≈ 5.5 m/s each | ≈ 24 cm | ≈ 37 cm | ≈ 0.62 / 0.73 m |
| 70 km/h into a parked car of the same mass | ≈ 9.7 m/s each | ≈ 46 cm | ≈ 69 cm (near the cap) | ≈ 0.81 / 1.02 m |
| 40 km/h into a wall | ≈ 11 m/s | ≈ 53 cm | – | ≈ 0.88 m |
| 70 km/h into a wall | ≈ 19 m/s | Saturated at 0.7 m | – | ≈ 1.03 m |

Before this curve (and before hits were slid onto the skin), a 40 km/h T-bone on the Vireo dented the door 15 cm in a probe on the real GLB (17–20 cm in the game) over a 0.7 m dish; it now dents 40 cm (41 cm in the game on HIGH), and the area crushed over 10 cm is three to six times larger.

Shots and blasts have no Δv. They dent `0.3·√damage` m instead.

**Accumulation.**

- Within one crash (same `crash` id, same 0.5 m cell), the largest Δv is kept.
- A new crash at the same spot adds to the earlier depth as √(a² + b²).

**Shading.** Normals are recomputed only for the touched vertices, from the triangles around them (a vertex-to-triangle table cached per source geometry), so a crush costs in proportion to the dent, not to the mesh. Vertices split along a seam keep one smooth normal when their original normals agree. Hard edges stay hard.

**Spreading a crash over frames.** `visual.dent(detail)` (and `crumple.hit`) crush at once. `visual.dentJobs(detail)` (`crumple.hitJobs`) returns the same crush as a list of jobs, about one struck mesh each (gather, then clone and write), for a host with a per-frame budget. The spot bookkeeping happens when the jobs are made; each job reads the car's pose when it runs, so a car that drove on is crushed in the right place. Run a car's jobs in order, one hit after the other; running them all gives exactly what `dent` gives.

**Instances.** Geometry is cloned the first time a vertex is written. Instances that share a loaded GLB never share dents.

**Visual only.** Health, zones, the engine and gameplay never read the crush.

## Quality tiers

Every tier crumples. `vertices` is the most vertices one hit may move. When a hit would move more, the dent shrinks to fit (`R` is reduced to the largest radius whose vertices fit) rather than thinning out into spikes. Small, dense detail (under 0.3 m across with 400 or more vertices: plate lettering, lamp reflectors, badges) moves as one piece with the crush at its centre and does not count, so it cannot spend the cap on a few centimetres of the nose and shrink the dent around it to nothing; on the Aster at MINIMAL that took a 40 km/h wall dent from a 0.27 m to the full 0.96 m radius.

| Tier | Vertices per hit | Folds | Buckle | Debris pool |
|---|---|---|---|---|
| HIGH | 14 000 | 0.32 | 0.50 | 24 |
| MEDIUM | 9 000 | 0.30 | 0.45 | 10 |
| LOW | 5 000 | 0.22 | 0.38 | 3 |
| MINIMAL | 3 000 | none | 0.30 | 0 |

LOW and MINIMAL normally render lighter LOD meshes, so their smaller caps still cover the whole dent. All the work happens inside `hit()`, so an idle car costs nothing.

## Optional descriptors

A `rig` passed to `createDamageVisual` or `attachVehicleDamage` only adds behaviour on top of the crumple. Without one, the car still crumples everywhere it is hit.

| Key | Effect |
|---|---|
| `rig.parts` | Named nodes that pop open, sag, crack or fall off. A part reacts to whichever is worse: the zone damage from physics, or the crush measured at its centre (`crushMode`). |
| `rig.wheels` | Extra node names to keep rigid. |
| `rig.dent` | Overrides keys of `CRUMPLE_CURVE` for this vehicle. |

Each entry in `rig.parts` takes these fields:

| Field | Meaning |
|---|---|
| `node` | The node name. |
| `kind` | `panel`, `glass`, `light` or `wheel`. |
| `zone` | The zone the part belongs to. |
| `axis`, `angle` | The hinge. |
| `open`, `detach` | Zone-damage thresholds. |
| `crushOpen`, `crushDetach` | Crush thresholds in metres. |

Default crush thresholds by part kind:

| Part | Opens or cracks at | Falls off at |
|---|---|---|
| Panel (hood, trunk, bumper) | 8 cm | 30 cm |
| Door or mirror (vertical hinge) | 36 cm (they jam rather than swing) | Never |
| Glass pane | 3.5 cm | 17 cm |
| Light | — | 12 cm |

## vehicle-dynamics

vehicle-dynamics emits `vehicle:crumple` as `{ id, crash, deltaV, localPoint, localNormal, point, speed, other, surface }`.

- The event is first sent once a crash's Δv reaches 1.2 m/s, and again each time it grows by 0.4 m/s. Health damage starts only around 3 m/s, so a 30–40 km/h knock now folds metal while costing almost no health.
- `vehicle:damaged` from a crash carries the same `crash` id.
- Contacts are reported at the centroid of the contact manifold, on both Jolt and Cannon. Before this change they used one corner, which put the dent of a head-on crash on a headlamp.

A host forwards both events to `createDamageVisual(...).apply(detail, zones, true, tires)` or `.dent(detail)`.

## Damage state (headless)

The gameplay side (health, zones, engine stages, fire) is separate from the crumple and is unchanged:

1. Initialize `newDamage()`. Apply `accumulateDamage(state, hit)` with a normalized amount, chassis dimensions, and a point in the model's local coordinate system and, for contacts, the contact normal in that frame (`localNormal`, pointing out of the car). The zone is the dominant horizontal axis of the normal when there is one (a flat nose or flank is reported at a box corner, so the point alone would file it under a side zone), otherwise the point (`damageZone(localPoint, size, localNormal)`). The model's front points along positive Z. Convert collision delta-v in m/s to amount with `impactAmount(deltaV, tuning)`. The default curve is `min(1, 0.0024 * excess(deltaV - 4)^2 / crushStrength)`, where `excess` is the plain `max(0, u)` above `u = +crushKneeMps` (default 1 m/s) and a soft knee below it: for `-k < u < k` the squared term is `(u + k)^4 / (16 k^2)`, which meets 0 at `u = -k` and `u^2` at `u = k` with the same slope at both ends, and is 0 below `u = -k`. Divide by `crushStrength` before clamping to make a vehicle more resistant.

| delta-v | 3 | 3.5 | 3.99 | 4.75 | 5 | 8.33 (30 km/h wall) | 13.89 (50 km/h wall) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| health lost | 0 | 0.00001 | 0.00014 | 0.00141 | 0.0024 | 0.0451 | 0.2347 |
| old hard threshold | 0 | 0 | 0 | 0.00135 | 0.0024 | 0.0451 | 0.2347 |

Everything from threshold + knee up (5 m/s and above) is exactly the documented quadratic, so the wall 30 and 50 km/h values and the mass-split table (hatch/SUV 2.4 ratio, 100 km/h wall) are unchanged. Only the knee region differs, and there the old curve switched a damage event on and off: two physics backends whose first-contact impulse estimates differ by 5 % reported 3.99 and 4.75 m/s for the same 40 km/h T-bone, so one reported damage and the other did not. They now report 0.00014 and 0.00141 health, and the event exists on both. Set `crushKneeMps` to 0 to restore the hard threshold. `crushExcess(deltaV, threshold, knee)` exports the squared term.
2. Compute the current stage with `engineStage(engine, wrecked, previous)`. Use `enginePowerScale` for base engine output and `engineMisfire` for the intermittent torque cut. Call `reportDamage` with id, zone, health, engineDamage and impact detail to publish zone, stage and wreck events.
3. Arm a vehicle's engine thermal source with `startEngineFuse(thermal, id, options)`. Drive flames and explosion effects from thermal through the game's fire-fx integration. The smoke renderer accepts injected Three.js, scene, vehicle lookup and engine offsets.
4. Save `captureDamage(state, stage, fuse)` and validate/copy it with `restoreDamage(snapshot)`. The shape uses the existing health, engine, zones, stage and optional fuse values. Dynamics persists detached wheels in its existing tire array.

## Events and lifecycle

The visual layer publishes `damage:glass`, `damage:lamp` (auto-detected lamps that go dark) and `damage:part-detached`. Headless notifications are `damage:zone`, `damage:stage` and `damage:wrecked`. Keep debris in a collision group whose mask only includes terrain if it should pass through cars and players. Create one debris manager (`createDamageDebris`) per world and step it with the physics clock. Call `enforce()` after the host writes panel poses, and dispose the binding before releasing a model. On a model replacement (LOD change), replay the recorded hits with `dent(detail)` in their original order: the crumple is deterministic, so the replay rebuilds the same shape.

The demo is at `webxr-demo/vehicle-damage.html`.
