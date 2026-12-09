# vehicle-render (extension)

Everything that draws, batches and damages vehicle models, independent of any one game. Extracted unchanged from OpenCity's
`src/game/vehicles/*` (M1-C); OpenCity keeps thin adapters that inject its catalog, damage rigs and URL flags.
Depends on `vehicle`, `vehicle-damage` and `vehicle-dynamics` (boundary test `DEPS`). Imports three and `three/addons/GLTFLoader`.

```js
import { createVehicleRenderer, renderFlagsFromSearch, partRig } from './extensions/vehicle-render/index.js';
const renderer = createVehicleRenderer(baseURL, onLOD, {
  scene, physics, group, mask,           // scene for batches and debris; the rest goes to createDamageDebris
  emit, compile,                         // damage events; async (root) => void pre-links a staged root
  resolveModel: id => ({ definition }),  // required
  warmModelIds: () => ids, rigs: { [id]: partRig({...}) }, serviceKit, simplifyFarWheels,
  flags: renderFlagsFromSearch(location.search),    // or a plain object; every default is the shipped behaviour
  materialHooks, loader,                 // loader: { loadAsync(url) => { scene } }, default GLTFLoader
});
renderer.warmRoots(quality, signal)      // async iterable of staged roots to compile one at a time
renderer.warmRoots(quality, signal, { retain: true })  // keeps staged roots until stream.release(): start every compile, then draw (parallel links)
renderer.warmRoots(quality, signal, { phase: 'base' | 'damage' })  // base: each LOD + batched variants; damage: scratch and cracked-glass variants only
const car = renderer.create(modelId, paint, parent, onReady, quality, impacts, replay, id);
renderer.pumpDamage(); renderer.stepDebris(dt); renderer.dispose();
```

`create` returns the same per-car visual OpenCity always had (LOD, paint tint, lamps, wheel pivots, damage, replay, debris, scratches).

## What lives here
`renderer.js` (loading, LOD, per-car visuals, warm-up) · `batches.js` (one `InstancedMesh` per material, paint through `instanceColor`,
glass merged per material, `scene.onBeforeRender` refresh) · `pivots.js` (moving parts through one DataTexture) · `lamp-batches.js`
(emission channels) · `dent-queue.js` (3 ms/frame dent backlog and pump) · `glass.js` (`prepareVehicleSource`: far pane, tinted sky glass,
metalness cap; `setSkyGlass(r, g, b)` / `setSkyGlassFromHemisphere(light)` set the sky the raked panes mirror, one shared uniform, so a
night sky darkens every windscreen instead of leaving it a pale daytime sheet) · `warm.js` (scratch and cracked-glass shader stages) · `dents.js` · `rig.js` (`partRig`) · `flags.js`.

## Flags (`DEFAULT_RENDER_FLAGS`)
`batches`, `mergePivots`, `mergeLamps`, `damageRigs`, `carVisual` (`'raw'` | null), `farGlass`, `nearGlass`, `warmDamage`,
`scratches`. `renderFlagsFromSearch(search)` maps the old query switches; the comparison-only opt-outs need `test=1`.

## Material hooks (all optional, no-ops by default)
`onSourceLoaded(root, { file, distant, lod }) -> resources[]` (replace materials; returned resources are disposed with the file) ·
`onVisualCreated(root, ctx)` / `onVisualDisposed(root, ctx)` (`ctx = { id, modelId, paint, quality, lod }`) · `warm(assetRoot, { quality, id })`
(extra staged roots to compile) · `scratches(THREE)` (replacement scratch system) · `paint(root, tint, ctx)` (return `false` to skip the default tint).

## Schema 3
`loadVehicleDefinition(json, seats, { validateSchema3 })` in `extensions/vehicle` accepts schema 3 (a strict superset of 2): `class`,
`platform` and per-part metadata (`slot, joint, massKg, attach, zone, deform, glass, component, material, repair, collider`) and seat
`pose`/`ik`. `validateSchema3Structure` ships with the loader; pass the vehicle-spec JSON-Schema validator as `validateSchema3` to enforce
the full schema. v1 and v2 definitions gain `class: 'car'` and otherwise load as before. See `vehicle_model_spec.md`.

## City bus (`city-bus.js`, `bus-fleet.js`)
An original, generic 12 m low-floor city bus built in code (no asset file, MIT like the kit): `CITY_BUS_12M` is the spec (12 x 2.55 x
3.1 m, axles, two kerb-side double doors, `kerbSide: -1` = the right of travel, the bus frame's -X, +Z forward). `buildCityBus(spec)`
returns four levels `[{ body, glass }]` (about 7.6k, 3.9k, 1.2k and 0.5k triangles; LOD2 and LOD3 have opaque lit windows and no glass)
and `.cutaway`, LOD0 without its roof and ceiling for a camera inside. Body vertices carry `busAccent` (painted with the route colour),
`busGlow` (saloon light), `busLamp` (1 head, 2 tail+brake, 3 brake, 4 amber, 5 DRL, 6 display), `busDoor` (the leaf's open offset) and
`busHub` (wheel spin).

`createBusFleet({ parent, spec, capacity, shadows, drawSign })` draws every bus in at most six calls: one body `InstancedMesh` per level,
one shared glass mesh (LOD0, LOD1 and the cutaway) and one cutaway body. Per bus: `add(id, { accent, route, destination })`,
`set(id, { x, y, z, yaw, pitch, lod, doors, braking, cutaway, visible })`, `sign(id, route, destination)`, `remove(id)`, `pose(id)`.
Per frame: `setLights({ night, interior, display })` and `update(dt)`, which opens or closes the doors (1.1 s) and rolls the wheels by
the distance moved. The display text is a canvas atlas row per route and destination; `drawSign(g, w, h, { route, destination })`
replaces the amber LED look. `draws`, `levels` and `triangles` report what the fleet costs.
`set` also takes `quaternion` ({ x, y, z, w }) in place of yaw and pitch, for a bus that leans on its suspension (a driven physics
body). LOD2 and LOD3 carry the bus's soft contact shadow in the opaque body (`busShade` > 1), which the body shader draws as a dither:
the far levels keep a shadow under them without a blended draw. `createSignAtlas(drawSign, { width, height })` is the display atlas,
exported for other fleets (a row's key is `sign.key` or route and destination).

`cityBusVehicle(spec)` returns `{ definition, seats }`: a schema 2 vehicle definition and seat layout for the vehicle extension's
`loadVehicleDefinition`, generated from the same spec (12.5 t, the spec's axles and wheel radius, the driver behind the windscreen on
the side away from the kerb, boarding at the kerb-side front door, which the vehicle core knows as `door_fl`). It names no GLB: a host
draws the driven bus with the fleet at the physics body's pose. `cityBusCabEye(spec)` is the driver's eye in the bus frame.

## Metro train (`metro-train.js`, `train-fleet.js`)
An original, generic light-metro car built in code: `METRO_CAR_12M` is the spec (12 x 2.5 m, roof 3.3 m above the track bed, floor at
platform height 0.8 m, two double sliding doors per side, two bogies, a single-arm pantograph to a 4.72 m contact wire). It copies no
operator's train or livery: brushed stainless sides with a dark window band, the line colour on the doors and a waist stripe.
`buildMetroCar(spec)` returns `[{ body, glass }]` for LOD 0..3 (about 5.6k, 3.4k, 1.5k and 0.7k triangles; LOD2 and LOD3 have
opaque windows that glow at night, no glass, and their contact shadow in the body). One geometry holds both versions of each end, a
raked cab (windscreen, destination display, head and tail lamps, driver's desk) and a gangway end (bellows, coupler), plus the
pantograph and the door leaves; the `trainPart` attribute says which: 0 always, 1 front cab, 2 front gangway, 3 rear cab, 4 rear
gangway, 5 pantograph, 6 left door leaf (+X), 7 right door leaf (-X). The other attributes are the bus's.

`createTrainFleet({ parent, spec, capacity, shadows, drawSign })` draws every car of every train in at most five calls (one body mesh per
level and the shared glass); a shadow pass uses a depth material that hides the same parts. Per train: `add(id, { cars, accent, route,
destination, pantograph })` (`pantograph`: 'middle', 'all', 'none' or car indices), `set(id, { cars: poses, lod | lods, doors,
doorSide })` with the car poses front car first ({ x, y, z, yaw, pitch }, y the track bed), `sign`, `remove`, `pose`. The front car shows
its cab at +Z, the last car its cab at -Z, every other end a gangway; `doorSide` 'left', 'right' or 'both' (of the way of travel) says
which leaves slide. `setLights({ night })` dims the head and tail lamps by day and lights the saloon and displays at night.
