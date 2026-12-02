# Vehicle damage

Copy `extensions/vehicle-damage` into a project to use the headless damage state and optional visual layer. Vehicle dynamics invokes the same accumulation rules for contacts and `damageBody` for external hits.

1. Initialize `newDamage()`. Apply `accumulateDamage(state, hit)` with a normalized amount, chassis dimensions, and a point in the model's local coordinate system. The model's front points along positive Z. Convert collision delta-v in m/s to amount with `impactAmount(deltaV, tuning)`. The default curve is `min(1, 0.0024 * max(0, deltaV - 4)^2)`. Divide by `crushStrength` before clamping to make a vehicle more resistant.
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

Dent radius and depth scale with damage. A collision dents inward along the local contact normal. Dent writes and sampling are bounded. Cloning and normal recomputation cost scale with the affected mesh size. Use dedicated outer shell meshes to limit the cost. Debris expires after five seconds. The demo is at `webxr-demo/vehicle-damage.html` and uses procedural meshes and a repeatable barrier impact.
