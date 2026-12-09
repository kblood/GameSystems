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
The host ticks a car's skin through the damage visual (`enforce()`, or `skin.tick()`), and may do that only while the car moves or
its damage changes. `update` ticks any car the host skipped for a whole frame while that car still has work (a stroke half painted,
a field not uploaded, a pane still to burst), so a car parked after a crash finishes its marks and `busy` falls back to false.
`stats.catchUpTicks` counts those ticks.

Without an env map the paint mirrors an analytic sky: `materials.setSky({ zenith, horizon, ground, fill, base, coat })`, or
`materials.setSkyFromHemisphere(hemisphereLight, { base, coat })` each time the host's sky light changes. `coat` (default 0.45) is
the clear coat's share of that sky, `base` (default 1) scales the metallic flakes' own sky under a coat. A flat fill sky has nothing
in it to mirror, so a host whose sky is one hemisphere colour turns `base` down (OpenCity uses 0.3): at 1 a pristine metallic body
read 5-15 % lighter and milky in its first blind review. Both are shared uniforms, so they cost nothing to change. An env map
(`scene.environment` or the material's own) replaces all of it.

`prewarm` is optional: before the first bake `update` compiles the bake programs with `compileAsync` itself and bakes a few frames
later. The compile binds a render target, because three keys a program on the output colour space and tone mapping: compiled for
the canvas, every bake pass linked again inside the first bake's frame. MINIMAL bakes only the dirt and mud affinities (no AO directions: six full-target passes at 256²), so its grime follows
the sills and the wheels instead of only the surface's facing. Its R holds a shelter term instead of AO: the wheel wells (a face in the
ring round a tyre turned to its axle: the arch liner, the lip's return) and the underbody (flat faces low and inside the footprint: the
floor pan, a plate over the axle; upright faces such as a truck box's skin stay open), so what shows through an arch sits in shade instead of taking the full sky fill; when the tier rises past MINIMAL those models bake again with AO,
and their affinity map serves until the new one lands. `release(root)` forgets a source the host unloaded and frees its map.

Without vehicle-render, call `materials.prepare(gltfScene, { distant })` once per loaded file. Then call `materials.attach(carRoot)`,
or pass `scratches: materials.hooks.scratches()` to `createDamageVisual`, to get the per-car skin.

## What it draws
| Part | File | How |
|---|---|---|
| Paint finishes | `finishes.js`, `paint-material.js` | `solid`, `metallic`, `pearl`, `satin`, `matte`, `chrome` and `wrap` on MeshPhysicalMaterial. They compile to three programs: coat, pearl (coat + iridescence) and bare. Flake glints per direct light (each flake a small disc in its cell with a filtered edge, so a close door shows pinpoints, not pixel blocks; a body paint's own baked flake normal map, named for it, is dropped at prepare, since its per-texel tilt lit whole panels as grain), orange peel in the clear coat, a flop (a metallic darkens edge-on, a pearl turns from a warm face to cool lilac across the whole turn, not only at the rim), and a sky fill when the scene has no env map. The flakes mirror an open sky (sky, a darker skyline up to ~9°, then ground). Chrome mirrors a sharper open sky with more contrast than the fill sky has (OpenCity's is nearly white): a deeper blue zenith over a broken skyline of dark blocks, a thin bright haze line at the horizon, then ground darkening straight down, so it reads as a mirror, not as pale grey paint. The clear coat mirrors a street: a skyline of buildings in shade up to ~25°, then 0.45 of the sky. Faces turned to the ground (a sill underside, an arch lip) see little of the sky (`ocUnder`), so they read dark, not as a grey slab. A fill sky has no detail, so a clear coat mirroring all of it lays a grey veil over the body (deep blue reads as dusty pale blue, solid red as pink); this way the base stays deep and the coat still draws a sharp line where the sky meets the skyline. Under a clear coat the base layer's own sky reflection is the pigment's only: none for a solid colour (its 4 % Fresnel of the open sky read as a milky veil in the first blind review), the flakes' and the mica's for metallic and pearl, strongest face-on |
| Wear | `wear.js`, `wear-paint.js` | Scratch strokes (the vehicle-damage stroke format, unchanged) are painted on the CPU into a per-car RGBA8 field in UV1. R holds scuff, G gouge, BA the stroke's across coordinate as a phase (lines run straight over triangles and UV seams; the shader takes their direction from the phase's gradient). The phase is absolute, measured along the stroke's across direction up to sign and snapped to a model axis within 10°, so the strokes of one hit, and two level hits on one panel slid either way, draw one set of lines; a texel's phase changes hands only to a clearly stronger mark. A surface index addresses the field, so marks follow dents. A per-bin contact plane keeps recesses clean. A scrape brush paints scuff for a light touch and gouge from about 0.45 strength on (`gouge = (s − 0.45)·1.3`), so a firm scrape drags a few grooves through the scuffs. The shader draws two families of lines: fine clear-coat scuffs (spacing 4 mm, bright, fading in with the scuff) and gouges (a 28 mm cell, 4–11 mm wide, so a gash reads as a few cuts rather than a comb of thin lines, and resolves from a few
metres) whose walls show primer and whose floor shows rough bare steel once the gouge is deep; where a mark gouges, its fine lines thin
out. Charts are painted two texels past their edges (the shader's spline filter reads a 4×4 footprint), so lines run up to a crease. Plastic takes grime and AO but no scratches |
| Grime and AO | `ao-bake.js` | One GPU bake per model into UV1: R ambient occlusion, G dirt affinity (crevices, low panels, the tail), B mud affinity (sills, behind the wheels). The paint turns the film into a light, even road film with a gentle breakup, and the mud into specks that thin upwards. It is time-sliced at 2 view directions per frame. Dirt and mud amounts are per fleet (`setFleetGrime`) or per car (`skin.setGrime`) |
| Glass | `glass.js` | **Laminated** windscreens get a crushed core, radial cracks and spider-web rings made of straight chords between the radials (never circles), and stay in place (up to 4 hits). **Tempered** side, rear and roof glass crazes evenly over the whole pane (~5 cm plates and ~12 mm cubes inside them, no star: tempered glass has no impact centre once it lets go), hangs in the frame for 250–700 ms, then drops out as an instanced burst of cubes and leaves a few on the sill. A crack keeps the pane's normal at the hit and draws only on glass that faces the same way, so a star on a windscreen never wraps onto a quarter light in the same mesh (a lamp cover is small and curves round the corner, so its crack reaches further round the curve). **Acrylic** lamp covers craze, then break with a jagged hole about 0.14 m across. The plastic round the hit is stress-whitened too: fine crazing in ~2 cm cells out to most of the crack, with a wandering edge. A hole alone shows the chrome reflector behind it, which is what an intact headlamp shows, and read as a whole lamp from the street (OpenCity blind review M1-E 2). Any hit on one cracks it at a crash's severity, half way between the hit (pulled onto the cover) and the cover's centre: a crumple reaching it from outside its box was pulled onto a corner, often one hidden behind the bumper. A pane with nothing in its name to go by that lies over a lamp is that lamp's cover (the Mote's headlamps sit behind a mesh whose only material is `Glass`): most of its area within ~8 cm of a lamp's surface, found through a hash of 8 cm cells built once per car. A pane named as a window (door, quarter, rear, hatch, roof...) never counts. Lamps count as glass by name too (`lamp`, `light`, `indicator`, `beacon`, `led` on a lamp part), so an opaque lamp body breaks the same way, with a sparser web of dark fractures (no cover to scatter white: a white web over a whole pod read as a paper lamp): its hole shows the dark housing (no discard, the emissive cut) instead of the road behind it. Tint (`applyTint`) uses colour and opacity only |
| Liveries | `livery.js` | A colour run (`fade`, the usual print of a wrap), a roof or lower second colour, stripes and decal images, written in model metres. A double-sided panel takes a decal from either side. They are painted on the CPU into a UV1 texture in slices. Each texel takes the design at its own point; gutter texels extrapolate in the triangle's plane, with 1.5 texels of slack per edge, so a bevel strip laid almost edge-on in UV1 still paints its own texels (no seam lines of the base colour). The texture holds premultiplied sRGB, stored raw, and the paint patch decodes it after filtering, so a mask edge or decal rim blends straight to the paint with no dark line. The paint sharpens the design's alpha to about one texel on screen (from the UV1 derivatives), so a decal edge stays crisp up close at 512 and a far one still filters; this assumes the design's alpha is a mask (0 or 1 inside the art). Stripes go on tops only (faces with a normal more than ~17° up), so they run straight over the bonnet and roof and never smear down a flank. Use `setModelLivery` for a whole model (batched cars too) or `skin.setLivery` for one car |
| UV1 | `uv1.js` | `analyseUV1` checks an authored atlas against the A8 contract. `generateBoxUV1` builds one when a model has none, or when its authored one fails. Plastic packs at a third of the paint's density, and the cargo bay of a load box takes none. When the generated atlas replaces an authored UV1, the authored one moves to `uv2` and the maps baked into it (an occlusion map on texCoord 1) read channel 2, so they keep their place (`keepAuthoredUV1`) |

## Tiers (`tiers.js`, `MATERIAL_TIERS`)
| Tier | Wear field | Livery | Live fields | AO bake | Bake directions | Burst cubes | Flake | Peel | Grime breakup | Budget |
|---|---|---|---|---|---|---|---|---|---|---|
| HIGH | 768 | 1024 | 10 | 512 | 96 | 160 | 1 | on | on | 2 ms |
| MEDIUM | 512 | 1024 | 8 | 512 | 64 | 90 | 0.8 | on | on | 1.5 ms |
| LOW | 512 | 512 | 6 | 256 | 64 | 36 | 0.5 | off | on | 1 ms |
| MINIMAL | 384 | 512 | 4 | 256 (affinities only) | 0 (no AO) | — (crazes only) | 0 | off | off | 0.75 ms |

32 directions on LOW mottled a hood in blind review 8; MINIMAL without any map had only the facing to go by, and its grime read as
clean.

The budget covers every CPU paint, upload, bake step and livery slice of the frame (`createFrameBudget`). The first job of a
frame always runs, so work never stalls. 384 is the floor for the wear field: at 256 a texel is about 3 cm on a car and the
scuff lines (4 mm apart) have only a blurred band to ride on; at 128 a scrape smears over the whole door. A wear field is uploaded
whole when a stroke lands: 768² is 2.25 MB and about 0.9 ms on HIGH, inside its 2 ms. 512 is the floor for a livery: a 0.55 m decal is about 28 texels across at 512 on a car at ~10 m per
UV unit, and a texture's size costs memory (1 MB at 512, 4 MB at 1024), not shading time. Each livery texel averages the decal
image over its own footprint, so a decal edge is smooth rather than stepped. A livery job is 0.1 to 0.3 s of CPU on the five cars
(1024), cut into slices of about 0.2 to 0.7 ms.

Most cars in a city carry no wear field, no livery and (until their model's bake lands) no grime map. The paint skips each of
those reads, and the maths that goes with them, behind its material's own switch (`uOcWear.x`, `uOcFinish.w`, `uOcModel.y`; a map
without AO, or MINIMAL, is one bilinear read instead of the bicubic one, `uOcModel.z`). The switches are uniforms, so a plain car pays for none of it, nothing compiles when one turns on, and the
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
  chrome, cavities, interiors, wheels and the inside of a load box are excluded.
- The wear surfaces fill at least 30 % of the atlas (`UV1_COVERAGE_MIN`). An atlas laid out for a baked texture (the Mote's packs its
  body into a corner) leaves a scratch a few texels wide; the runtime then generates its own atlas and moves the authored one to
  `uv2`.
- Plastic may pack sparser than paint (the generated atlas uses a third of the density); give each material one density.
- No overlap: under 2 % of texels claimed twice at 512².
- Even texel density: the coefficient of variation of metres per UV across triangles stays under 0.35.
- Gutters are at least 2 texels at 512.
- A mirrored or instanced part gets a chart of its own for each placement (the runtime clones shared geometry, but an authored
  atlas must not share it).
- Report the density as `metresPerUV`. `analyseUV1` measures it, and the wear brushes and flakes are sized from it.
- **LOD1 and further LODs reuse LOD0's atlas** (the same UV1 layout on the decimated mesh). Without that, a far LOD draws the
  finish and grime but no wear lines. A generated atlas exists on LOD0 only, so a host whose middle LOD starts within a few
  metres keeps a car with marks on LOD0 out to the middle range (OpenCity: `visualLOD({ marked })` in vehicles/parking.js);
  otherwise a crashed car's scrapes vanish as the player steps back from it.

When a model has no `uv1`, or one that fails the contract, `prepare` generates a box-projected atlas (the authored one, if any, moves to `uv2`, and the maps that read it follow). That takes 80–130 ms for
each model at load, on the main thread.

A mesh left out of the atlas (trim in a wheel arch, a caliper, the cargo bay) that shares a material with charted meshes gets a
constant `uv1` (and `uv2` where those meshes have one) at (0, 0), which reads as no attribute did (`stats.filledUV` counts them).
The vehicle renderer batches by material and vertex layout, so without it each such material split into one more instanced draw
per car (+23 draws in OpenCity's drive bench).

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
  Like the game (vehicle `visuals.js`), the lab hides each car's `CargoVolume` helper box. Its lamp step strikes the headlamp on
  the camera's side from ahead and breaks the first visible glazing a ray meets there: the lamp's own cover when it has one (the
  Tolvan's lens, the Mote's `Glass` cover), otherwise the lamp itself (the Aster's opaque LED unit). It picks lamps by node name
  first, so a bumper's lens strip or a reflector in the engine bay never stands in for the headlamp. `?baseline` draws the cars as
  the game did before vehicle-materials (the old side of an A/B), `?crashdv=<m/s>` sets the lab crash's delta-v (default 11, a
  40 km/h wall), and the A/B shots paint each car's authored finish (metallic above metalness 0.3, otherwise solid).
