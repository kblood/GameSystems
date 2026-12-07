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
const car = renderer.create(modelId, paint, parent, onReady, quality, impacts, replay, id);
renderer.pumpDamage(); renderer.stepDebris(dt); renderer.dispose();
```

`create` returns the same per-car visual OpenCity always had (LOD, paint tint, lamps, wheel pivots, damage, replay, debris, scratches).

## What lives here
`renderer.js` (loading, LOD, per-car visuals, warm-up) · `batches.js` (one `InstancedMesh` per material, paint through `instanceColor`,
glass merged per material, `scene.onBeforeRender` refresh) · `pivots.js` (moving parts through one DataTexture) · `lamp-batches.js`
(emission channels) · `dent-queue.js` (3 ms/frame dent backlog and pump) · `glass.js` (`prepareVehicleSource`: far pane, tinted sky glass,
metalness cap) · `warm.js` (scratch and cracked-glass shader stages) · `dents.js` · `rig.js` (`partRig`) · `flags.js`.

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
