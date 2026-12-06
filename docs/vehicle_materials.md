# vehicle-materials (extension)

Car paint, wear, grime, glass and liveries for any three.js vehicle (M1-E). It is engine-free: it takes `THREE` as a parameter
and depends only on `vehicle-damage` (scratch strokes, crumple, damage visual). Every switch is a uniform or a texture: a finish,
a tier, a crack, dirt, mud or a livery never links a shader in play. `warm()` and `prewarm()` compile all of it while loading.

```js
import { createVehicleMaterials } from './extensions/vehicle-materials/index.js';
const materials = createVehicleMaterials({ THREE, scene, quality: 'MEDIUM', groundY });
createVehicleRenderer(baseURL, onLOD, { ..., materialHooks: materials.hooks });  // vehicle-render
await materials.prewarm(renderer);                     // the AO-bake programs, off the frame
// every frame:
materials.update(renderer, dt);                        // bakes, livery paints and glass bursts, all inside the frame budget
if (materials.busy) requestAnotherFrame();             // on-demand hosts: true only while work still needs frames
```
`prewarm` is optional: before the first bake `update` compiles the bake programs with `compileAsync` itself and bakes a few frames
later. Models loaded on MINIMAL keep their place in the bake queue and bake if the tier rises. `release(root)` forgets a source the
host unloaded.

Without vehicle-render, call `materials.prepare(gltfScene, { distant })` once per loaded file. Then call `materials.attach(carRoot)`,
or pass `scratches: materials.hooks.scratches()` to `createDamageVisual`, to get the per-car skin.

## What it draws
| Part | File | How |
|---|---|---|
| Paint finishes | `finishes.js`, `paint-material.js` | `solid`, `metallic`, `pearl`, `satin`, `matte`, `chrome` and `wrap` on MeshPhysicalMaterial. They compile to three programs: coat, pearl (coat + iridescence) and bare. Flake glints per direct light, orange peel in the clear coat, a flop (a metallic darkens edge-on, a pearl turns warm towards the edges), and a sky fill when the scene has no env map. The flakes and chrome mirror an open sky (sky, a darker skyline up to ~9°, then ground). The clear coat mirrors a street: a skyline of buildings in shade up to ~25°, then 0.3 of the sky. A fill sky has no detail, so a clear coat mirroring all of it lays a grey veil over the body (deep blue reads as dusty pale blue, solid red as pink); this way the base stays deep and the coat still draws a sharp line where the sky meets the skyline. Under a clear coat the base layer's own sky reflection is the pigment's only: none for a solid colour (its 4 % Fresnel of the open sky read as a milky veil in the first blind review), the flakes' and the mica's for metallic and pearl, strongest face-on |
| Wear | `wear.js`, `wear-paint.js` | Scratch strokes (the vehicle-damage stroke format, unchanged) are painted on the CPU into a per-car RGBA8 field in UV1. R holds scuff, G gouge, BA the stroke's across coordinate as a phase (lines run straight over triangles and UV seams; the shader takes their direction from the phase's gradient). The phase is absolute, measured along the stroke's across direction up to sign and snapped to a model axis within 10°, so the strokes of one hit, and two level hits on one panel slid either way, draw one set of lines; a texel's phase changes hands only to a clearly stronger mark. A surface index addresses the field, so marks follow dents. A per-bin contact plane keeps recesses clean |
| Grime and AO | `ao-bake.js` | One GPU bake per model into UV1: R ambient occlusion, G dirt affinity (crevices, low panels, the tail), B mud affinity (sills, behind the wheels). It is time-sliced at 2 view directions per frame. Dirt and mud amounts are per fleet (`setFleetGrime`) or per car (`skin.setGrime`) |
| Glass | `glass.js` | **Laminated** windscreens get a crushed star, radial cracks and spider-web rings, and stay in place (up to 4 hits). **Tempered** side, rear and roof glass crazes all over (cracks running out from the hit, ~5 cm plates and ~12 mm cubes inside them), hangs in the frame for 250–700 ms, then drops out as an instanced burst of cubes and leaves a few on the sill. A crack keeps the pane's normal at the hit and draws only on glass that faces the same way, so a star on a windscreen never wraps onto a quarter light in the same mesh. **Acrylic** lamp covers craze, then break with a jagged hole. Tint (`applyTint`) uses colour and opacity only |
| Liveries | `livery.js` | A colour run (`fade`, the usual print of a wrap), a roof or lower second colour, stripes and decal images, written in model metres. A double-sided panel takes a decal from either side. They are painted on the CPU into a UV1 texture in slices. Each texel takes the design at its own point; gutter texels extrapolate in the triangle's plane, with 1.5 texels of slack per edge, so a bevel strip laid almost edge-on in UV1 still paints its own texels (no seam lines of the base colour). The texture holds premultiplied sRGB, stored raw, and the paint patch decodes it after filtering, so a mask edge or decal rim blends straight to the paint with no dark line. Use `setModelLivery` for a whole model (batched cars too) or `skin.setLivery` for one car |
| UV1 | `uv1.js` | `analyseUV1` checks an authored atlas against the A8 contract. `generateBoxUV1` builds one when a model has none |

## Tiers (`tiers.js`, `MATERIAL_TIERS`)
| Tier | Wear field | Livery | Live fields | AO bake | Bake directions | Burst cubes | Flake | Peel | Grime breakup | Budget |
|---|---|---|---|---|---|---|---|---|---|---|
| HIGH | 512 | 1024 | 10 | 512 | 96 | 160 | 1 | on | on | 2 ms |
| MEDIUM | 384 | 1024 | 8 | 512 | 64 | 90 | 0.8 | on | on | 1.5 ms |
| LOW | 256 | 512 | 6 | 256 | 32 | 36 | 0.5 | off | on | 1 ms |
| MINIMAL | 256 | 512 | 4 | — (flat) | — | — (crazes only) | 0 | off | off | 0.75 ms |

The budget covers every CPU paint, upload, bake step and livery slice of the frame (`createFrameBudget`). The first job of a
frame always runs, so work never stalls. 256 is the floor for the wear field: at 128 a texel is about 6 cm on a car, and a scrape
smears over the whole door. 512 is the floor for a livery: a 0.55 m decal is about 28 texels across at 512 on a car at ~10 m per
UV unit, and a texture's size costs memory (1 MB at 512, 4 MB at 1024), not shading time. Each livery texel averages the decal
image over its own footprint, so a decal edge is smooth rather than stepped. A livery job is 0.1 to 0.3 s of CPU on the five cars
(1024), cut into slices of about 0.2 to 0.7 ms.

Most cars in a city carry no wear field, no livery and (on MINIMAL, or until their model's bake lands) no grime map. The paint
skips each of those reads, and the maths that goes with them, behind its material's own switch (`uOcWear.x`, `uOcFinish.w`,
`uOcModel.y`). The switches are uniforms, so a plain car pays for none of it, nothing compiles when one turns on, and the
derivatives inside stay in uniform flow.

### Compile cost (cold start on Windows)
On Windows, Chrome draws WebGL through ANGLE's D3D11 back end, and FXC compiles every program from HLSL on a cold start (a fresh
profile or a new driver). FXC inlines and optimises every function call. With the wear lines, streaks, dirt breakup and peel noise
written out once per call, one paint program took 2-5 s to compile, where stock physical paint takes about 0.1 s. OpenCity compiles
19 patched paint and plastic programs, so its warm-up ran past a minute (WARP measure: 130 s against 65 s without the kit). Now each
costly function has one call site, and its repeats are loop bodies whose trip count runs through a uniform (`ocLoops`), so FXC
cannot unroll them. The maths is the same and the image is identical (CPU previews diff to at most 1/255). A program now compiles
2.3 times faster, and OpenCity's warm-up is back to its pre-kit length (58 s on WARP). A test caps the call sites. To measure a
shader, dump it with `WEBGL_debug_shaders` and time D3DCompile on the "compiler input" HLSL, by CPU time.

## Which materials take what
- **Wear** (scratches, grime, AO): every body material `isWearMaterial` accepts: paint, plastic, skin, bumper, body, panel, wrap and
  livery, minus cavities, chassis, chrome, glass, lamps, interiors and tyres.
- **The car's finish and colour** (`setCarPaint`, `finishFor`): only the body paint. `prepare` marks the paint-kind wear materials
  named as paint (`isBodyPaintName`: `paint` or `body colour`, but not calipers, accents, stripes, trim, skins or bumpers). A model
  with none named so marks all its paint-kind wear materials. The mark rides in `userData.ocBodyPaint`, so a car's copies keep it
  (`isBodyPaint`). A box van's white box, a steel bumper and a red caliper keep their authored look.
- **Double-sided materials are two-sided for wear.** The cars ship everything double-sided, and some panels are wound inwards (the
  Tolvan's box skin has normals pointing into the box). A contact normal from the physics always points out of the car, so the
  stroke painter accepts a double-sided triangle from either side, and the AO bake tests both sides of a double-sided texel and
  keeps the more exposed one. Without that, the box read pure black (its inside sees only the liner) and took no scrapes.

## The A8 UV1 contract (for authored vehicles)
- `uv1` covers every paint, plastic, bumper and panel mesh of LOD0. These are the materials `isWearMaterial` accepts. Glass, lamps,
  chrome, cavities, interiors and wheels are excluded.
- No overlap: under 2 % of texels claimed twice at 512².
- Even texel density: the coefficient of variation of metres per UV across triangles stays under 0.35.
- Gutters are at least 2 texels at 512.
- A mirrored or instanced part gets a chart of its own for each placement (the runtime clones shared geometry, but an authored
  atlas must not share it).
- Report the density as `metresPerUV`. `analyseUV1` measures it, and the wear brushes and flakes are sized from it.
- **LOD1 and further LODs reuse LOD0's atlas** (the same UV1 layout on the decimated mesh). Without that, a far LOD draws the
  finish and grime but no wear lines.

When a model has no `uv1`, or one that fails the contract, `prepare` generates a box-projected atlas. That takes 80–130 ms for
each model at load, on the main thread.

## Integration with vehicle-render (`materials.hooks`)
- `onSourceLoaded`: prepares every LOD. It installs the paint patch, the model's finish (`finishFor`, by default taken from the
  authored material), UV1 and the surface index (near LOD), the glass patch, and queues the bake.
- `scratches`: replaces the scratch system with the wear skin. That skin keeps the `createScratchSystem` interface and adds
  `paintPart`, `setGrime`, `setLivery` and `glass`.
- `warm`: yields the burst cubes once, plus the other finish programs when `finishVariants: true`.
- Batched pristine cars draw the source materials. Finish, fleet grime, model livery and the AO bake therefore live there and
  reach every instance. A per-car finish or livery shows once the car draws on its own (damaged, or not batched).

## Damage-layer hook (vehicle-damage, additive)
`createDamageVisual` `paint(node, color, crack, hit)` asks `skin.paintPart(mesh, { color, crack, kind, point, depth })` first.
If that returns true, the skin has drawn the change itself (a crack as uniforms), so the default map-based crack never links its
variant. The crumple's `onBreak(node, kind, hit)` now passes the hit point and the pane's crush depth.

## Tests and lab
- Tests: `webxr-demo/tests/vehicle-materials.test.js`. They cover finishes, tiers, the budget, UV1 on all five shipped cars, the
  painter, both shader patches against three r170, glass kinds and cracks, the whole system on a toy car, fleet grime and liveries.
- Lab: `webxr-demo/vehicle-materials.html`, driven by `node scripts/vehicle-materials-shots.mjs --plan look|finishes|damage|all`. It
  writes fixed-camera PNGs and a report.json with the program count around every action, and fails if a program compiles in play.
