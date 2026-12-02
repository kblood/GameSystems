# Vehicle damage

Copy `extensions/vehicle-damage` into a project to use the headless damage state and optional visual layer. Vehicle dynamics invokes the same accumulation rules for contacts and `damageBody` for external hits.

1. Initialize `newDamage()`. Apply `accumulateDamage(state, hit)` with a normalized amount, chassis dimensions, and a point in the model's local coordinate system and, for contacts, the contact normal in that frame (`localNormal`, pointing out of the car). The zone is the dominant horizontal axis of the normal when there is one (a flat nose or flank is reported at a box corner, so the point alone would file it under a side zone), otherwise the point (`damageZone(localPoint, size, localNormal)`). The model's front points along positive Z. Convert collision delta-v in m/s to amount with `impactAmount(deltaV, tuning)`. The default curve is `min(1, 0.0024 * excess(deltaV - 4)^2 / crushStrength)`, where `excess` is the plain `max(0, u)` above `u = +crushKneeMps` (default 1 m/s) and a soft knee below it: for `-k < u < k` the squared term is `(u + k)^4 / (16 k^2)`, which meets 0 at `u = -k` and `u^2` at `u = k` with the same slope at both ends, and is 0 below `u = -k`. Divide by `crushStrength` before clamping to make a vehicle more resistant.

| delta-v | 3 | 3.5 | 3.99 | 4.75 | 5 | 8.33 (30 km/h wall) | 13.89 (50 km/h wall) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| health lost | 0 | 0.00001 | 0.00014 | 0.00141 | 0.0024 | 0.0451 | 0.2347 |
| old hard threshold | 0 | 0 | 0 | 0.00135 | 0.0024 | 0.0451 | 0.2347 |

Everything from threshold + knee up (5 m/s and above) is exactly the documented quadratic, so the wall 30 and 50 km/h values and the mass-split table (hatch/SUV 2.4 ratio, 100 km/h wall) are unchanged. Only the knee region differs, and there the old curve switched a damage event on and off: two physics backends whose first-contact impulse estimates differ by 5 % reported 3.99 and 4.75 m/s for the same 40 km/h T-bone, so one reported damage and the other did not. They now report 0.00014 and 0.00141 health, and the event exists on both. Set `crushKneeMps` to 0 to restore the hard threshold. `crushExcess(deltaV, threshold, knee)` exports the squared term.
2. Compute the current stage with `engineStage(engine, wrecked, previous)`. Use `enginePowerScale` for base engine output and `engineMisfire` for the intermittent torque cut. Call `reportDamage` with id, zone, health, engineDamage and impact detail to publish zone, stage and wreck events.
3. Arm a vehicle's engine thermal source with `startEngineFuse(thermal, id, options)`. Drive flames and explosion effects from thermal through the game's fire-fx integration. The smoke renderer accepts injected Three.js, scene, vehicle lookup and engine offsets.
4. Save `captureDamage(state, stage, fuse)` and validate/copy it with `restoreDamage(snapshot)`. The shape uses the existing health, engine, zones, stage and optional fuse values. Dynamics persists detached wheels in its existing tire array.
5. For rendered cars, call `createDamageVisual({ THREE, root, rig, quality, debris, emit })`, then `apply(detail, zones, true, tires)` on impacts. On model replacement apply the current zone and tire state with effects disabled. Call `enforce()` after the host writes panel poses. Dispose the binding before releasing a model. Create one debris manager per world and step it with the physics clock.

The rig is a plain descriptor with optional `body` mesh or group names, optional `bodyMaterials` names to restrict denting to matching materials, and a `parts` array. Use each glTF node's unique name in `node`, specify its `kind` (panel, glass, light or wheel), and select a `zone` or array of zones. `open` and `detach` are normalized zone thresholds. Glass cracks at `open`. A hinged panel also takes a local `axis` and opening `angle` in radians. A wheel uses its tire label in `wheel`. Name panels at their hinge pivots. A missing node is skipped. An omitted rig allows denting eligible body meshes.

The visual layer publishes `damage:glass` and `damage:part-detached`. Headless notifications are `damage:zone`, `damage:stage` and `damage:wrecked`. Keep debris in a collision group whose mask only includes terrain if it should pass through cars and players.

| Quality | Dent writes per impact | Concurrent debris cap |
|---|---:|---:|
| HIGH | 768 | 24 |
| MEDIUM | 256 | 10 |
| LOW | 0 | 3 |
| MINIMAL | 0 | 0 |

Dent radius and depth scale with the damage at a spot along a configurable curve (`DENT_CURVES` in `deformation.js`): the visible dent is `min(1, dentScale * sqrt(damage))` (damage accumulated within ~0.4 m of the same spot and zone, so follow-up reports of one crash deepen one dent), depth is `min(maxDepthM, dent * depthM)` and radius `radiusM + dent * radiusGainM`. The default `dentScale` of 2.5 turns the ~1 % damage of a 40 km/h car-vs-car hit into a quarter-strength dent (about 10 cm deep, 0.7 m wide) instead of a sub-centimetre mark; 16 % damage saturates. Override any key per tier (`DENT_CURVES`), per vehicle (`rig.dent`) or per call (`createDamageVisual({ dent })`, later sources win); the curve is visual only and never changes damage amounts, zones or part thresholds. A collision dents inward along the local contact normal. Dent writes and sampling are bounded. Cloning and normal recomputation cost scale with the affected mesh size. Use dedicated outer shell meshes to limit the cost. Debris expires after five seconds. The demo is at `webxr-demo/vehicle-damage.html` and uses procedural meshes and a repeatable barrier impact.
