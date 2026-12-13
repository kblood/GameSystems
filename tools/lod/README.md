# tools/lod: generated LODs and the LOD kit

A level of detail is the **same model with fewer triangles**: meshoptimizer's attribute-aware simplifier (normals and UVs weigh
in, under an error bound) applied to every primitive of the full model. Node hierarchy, node names, meshes, materials, UVs,
skins (JOINTS_0/WEIGHTS_0) and animations are kept, so game code that finds wheels, doors, lamps or bones by name works at every
level. Nothing is hand-modelled and there are no silhouette stand-ins; the only geometry the kit adds is optional `backers`,
dark boxes inside the shell that close gaps a reduced level opens (below). Far away, an octahedral impostor baked from the same
model takes over (`extensions/impostors`).

Three entry points:

- **`lod-kit.mjs`, the LOD kit.** One command turns a LOD0 GLB and a small hints file into LOD1..N GLBs, **one compact JSON report**
  and **one contact sheet PNG**, and exits 2 when a hard check fails. An agent reviews a whole asset in one read, and steers it by
  editing a few lines of hints instead of iterating in Blender.
- **`shell.mjs`, the shell** (0.6.0): a full model becomes one closed mesh with one material per level, for things drawn many at a
  time (traffic, parked cars). See [Shell](#shell).
- `lod.mjs`: the original batch tool (`--manifest vehicles`, the profiles below). It is unchanged.

```
cd tools/lod && npm ci
node lod-kit.mjs build  <lod0.glb> [--hints <file>] [--levels N] [--out-dir D] [--report-dir D] [--no-sheet] [--dry-run] [--keep-failed] [--force] [--json]
node lod-kit.mjs check  <lod0.glb> <lod1.glb> [<lod2.glb> ...] [--hints <file>] [--report-dir D] [--no-sheet] [--json]
node lod-kit.mjs hints  <lod0.glb> [--preset vehicle|prop|person] [--write [--force]]   # starter hints from the asset's names (--write: <stem>.lod.json beside it)
node lod-kit.mjs render <report.json> --opencity <OpenCity checkout> [--blender <exe>] [--move-to D] [--farm-arg=X ...]   # Blender sheet via gpu-run (default --remote --lane=lod-kit)
npm test
```

Exit codes: `0` every check passed, `2` a hard check failed (the report says which, and suggests a hint change), `1` usage or error.
LOD files are **written only when every check passes** (`--keep-failed` writes them anyway, for inspection); the report always is,
and each level says `written`. The kit stamps `asset.generator` (`gamesystems-lod-kit@<version>`) and refuses to overwrite an
existing LOD file another tool wrote (carkit's hand-made LODs, say) unless `--force`. `--levels` takes 1-6.
Without `--hints`, the kit uses `<stem>.lod.json` next to the LOD0 file, else defaults (profile `prop`, two levels).
LOD files are written as `<stem>_lod<n>.glb` beside the input (or `--out-dir`, or `output.dir`); the report and the sheet go to
`--report-dir` (default: the output directory) as `<stem>.lod-report.json` and `<stem>.lod-sheet.png`. `check` judges levels built
elsewhere (carkit builds each LOD in Blender) with the same checks, report and sheet. A car takes 2-3 s on the CPU.

## Hints (`<asset>.lod.json`)

Every key is optional. [`hints.schema.json`](hints.schema.json) is the editor schema; `validateHints` in `lib/hints.mjs` is the
authority and lists every problem at once. Patterns are globs (`Door_*`, anchored, case-sensitive) or `/regex/flags`.

| Key | What it steers |
|---|---|
| `hidden` | node / mesh / material patterns that are not geometry (markers, cargo volumes; `__*` always): left out of bounds, outlines and sheets |
| `extends` | a preset (`vehicle`, `prop`, `person` in `presets/`) or a path. Lists append (preset first, so the asset's rules win), objects merge, `levels` merge per index |
| `profile` | base simplifier settings from `extensions/lod/simplify.js` `LOD_PROFILES` (`car`, `person`, `prop`) |
| `levels[i]` | LOD(i+1): `ratio`, `error` (bound, fraction of each part's extent), `maxTriangles` (budget: ratios shrink, then the error grows up to `maxError`, until it fits), `maxPrimitives` (draw calls), `textureSize`, `showFromM` (switch distance), `sloppy` (default true: parts that resist the budget may fall back to meshopt's sloppy simplifier, accepted only when smaller), `swapMaterials` (`{"Glass_*": "Glass_Dark"}` or `{"Glass_*": {name, baseColorFactor, alphaMode, metallicFactor, roughnessFactor, emissiveFactor, dropTextures}}`: a cloned, cheaper material from this level on), `lamps` (`{ maxTriangles, ratio?, error?, maxError? }`: the emissive parts get a budget of their own and are reduced instead of kept whole; every lit island survives (no Prune) and none is simplified away; the rest of the level fits under `maxTriangles` minus what the lamps use), `quantize` (`{ normal: 8\|16, tangent, texcoord: 16 }`, KHR_mesh_quantization: normals / tangents as normalized integers, texcoords in [0,1] as normalized 16-bit; positions stay float, because consumers bake node transforms into them; locked meshes stay byte-identical), `normals` (`"clamp"`, default since 0.5.1: corners within `repairNormalsDeg` of their faces keep the authored LOD0 normal untouched, the others are grouped by crease and turned from the authored normal towards their faces only as far as it takes to come within `repairNormalsDeg`, so a door or haunch shades like LOD0 with no hard steps and nothing is far off its face; `"crease"`: the 0.5.0 rebuild below, whose face-based normals left high-contrast wedges on curved panels), `repairNormalsDeg` (default 45 with `clamp`, 25 with `crease`: a simplified vertex whose authored normal is more than this off the coarser faces it now belongs to gets their area-weighted normal, shared across UV seams, never across hard edges, so long triangles on a curved panel do not shade in streaks; 0 turns it off), `creaseNormalsDeg` (default 40: where a vertex's corners are over `repairNormalsDeg` off their faces, the faces around it are grouped by this crease angle and each group gets its own normal, the vertex split at the fold, so a collapse that folded a panel shades as a hard edge instead of a dark crumple; faces wound against all their corner normals are removed; 0 keeps the 0.4.1 repair), `fit` (`"error"`, default: under `maxTriangles` every part goes to its ratio floor and one error scale is searched for all of them, so triangles go where the shape needs them; `"ratio"`: the 0.4 order, ratios first), `dropHidden` (default 0.25 from LOD2: primitives of which LOD0 shows less than this % of their own area from outside, in an id-buffer pass over the upper hemisphere, are dropped, so a cavity shell under the hood cannot poke through the simplified hood; parts with rules, locks, floors or emission stay) |
| `simplify` | `normalWeight`, `uvWeight`, `lockBorder`, `flags`, `keepBelow`, `weldPositions` (`"compact"`, default: simplify a one-vertex-per-position copy, so meshoptimizer can collapse across hard-edge splits, then give each corner back the split vertex whose normal fits; `true`: the 0.4 shadow index, which still sees coincident copies as seams; `false`: off), `corners` (`"smooth"`, default since 0.5.2: the new faces meeting at a welded position are grouped by `creaseNormalsDeg` and each group takes the one split vertex that fits it best, so a hard edge the level simplified flat, such as a handle pocket's rim, leaves no shading step; `"face"`: each corner picks for its own face, as in 0.5.1), `symmetry` (default true: a primitive that is the exact mirror image of another across the side axis takes its partner's result, mirrored, so a left and a right door come out the same; a near mirror image, same material, triangle counts within 3 % and 97 % of the vertices of each mirrored in the other (a door or a pane meshed a little differently), takes the partner's whole simplified geometry, mirrored through the plane the matched vertices agree on; `"exact"`: exact images only, as in 0.5.0), `creaseAngleDeg` (lock vertices on sharper edges: keeps hard edges sharp), `lockUVSeams`, `keepEmissive` (emissive primitives are never simplified or dropped), `errorSpace` (`model`, default: the error bound is a fraction of the whole model, so small parts are not over-kept; `part`: of each part's extent) |
| `lock.nodes` | must exist at every level with the same name, parent and transform: pivots (doors, hood, wheels), anchors, damage-rig nodes, lamp channels. `{ "match", "toLevel" }` limits a lock to the first levels |
| `lock.meshes` | geometry stays untouched (never simplified, dropped or merged) |
| `lock.materials` | slots consumers find by name (the tintable `Paint`, lamp LEDs): must exist at every level, never merged or reassigned |
| `rules[]` | per mesh, in order, later wins: `match` (node / mesh name) and/or `material`; `keep`, `ratio`, `ratioScale` (also divides the error bound, so it really biases the budget), `error`, `dropFromLevel`, `sloppy`, `prune` (`false`: keep every island of these parts, e.g. door mirrors, and never simplify them away; the primitives of the same mesh that touch them are protected too, so a mirror's housing in the door's trim primitive stays with its glass), `minTriangles` (a floor per primitive, also no Prune; the touching islands get it on their own, so a long sill strip in the same primitive cannot use it up), `keepMaterials` (the part keeps its own materials through merge groups: a wheel stays alloy, gloss black and chrome), `near` (`{ material, within (0.01 m), maxSize (1.5) }` with `dropFromLevel`: drop only the islands of the matched primitives that sit next to a primitive of the same mesh with that material, followed from island to island, none larger than `maxSize` x the largest anchor island: the wiper arms in the body's satin-black trim beside the `Wiper_*` blades), `levels`. A `material` rule acts per primitive (drop the calipers' primitive, keep the wheel). Drops happen before the budget fit and never count toward it; a drop that hits a lock or a kept emissive is refused and reported as a conflict |
| `merge.groups[]` | `{ name, match?, materials?, material?, fromLevel, note? }`: joins static primitives into one per (pivot, material) to cut draw calls. `match` picks nodes, `materials` picks primitives by material (either or both; groups claim primitives in order, so list the wider LOD2 groups first); `material` moves them onto one shared material first, `"@largest"` = the matched material with the most indices. A bucket on a single node is joined in place. Never merged: locked / `merge.never` materials, emissive materials, alpha-blended ones (unless `merge.blend`), locked, skinned, animated, morphing, instanced or shared meshes. A merged part is baked into its pivot's space (nearest locked / animated / joint ancestor), so it still moves with the door. A group that matches but merges nothing is reported once, at its `fromLevel` |
| `backers[]` | `{ name, auto: true \| box: { min, max }, fromLevel (1), material ("@darkest"), parent, margin (0.02 m), reach (0.12 m), minPx (8), region, throughGlass (false) }`: dark boxes inside the shell behind the gaps a level opens (a door shut line whose cabin lining is dropped shows the street behind it). `auto` finds the gaps in a 1536 px side view against LOD0 (`seeThrough` below), lays a 4 cm grid of cells on the model's mid-plane over each gap (widened by `reach`), keeps the cells whose rays hit the level's own surfaces sideways and up or down (inside the shell), sizes each box to stop `margin` short of the panels, drops any cell that would show outside LOD0's outline in a review view or, seen from above, in front of a surface the level shares with LOD0 (a dark bar poking out of the cowl) or, unless `throughGlass`, through the level's glass from any review or shading view but the top or a high front / rear chase view, wherever LOD0 has nothing within 4 cm in front of it (a dark slab behind the windscreen where LOD0 shows the cabin; since 0.5.2 also for a cell right behind a gap, which instead gets thin plugs 1 cm inside each side's shell when those pass), and joins the cells into as few boxes as it can (12 triangles each). The box takes the darkest opaque mergeable material and that material's vertex layout, so a merge group usually absorbs it with no extra draw call. Backer triangles count toward `maxTriangles`; when they push a level over, it is rebuilt with them reserved |
| `checks` | `boundsDriftPct` (3), `transformTolerance`, warning thresholds (`silhouetteWarnPct`, `modelSilhouetteWarnPct`, `popWarnPct`, `minPartAreaPct`, `seeThroughWarnPct` (0.1), `shadingSeamWarnPct` (1)), switches for `requireValid`, `strictDecrease`, `drawCallsNotHigher`, `animations` |
| `screen` | `fovDeg`, `viewportHeightPx`, `distancesM` (switch distances when `levels[].showFromM` is not set) |
| `views` | `forward`, `up`, `side` of the asset (carkit: +Z, +Y, driver side -X) and the sheet `tile` size |

Example: a carkit car on top of the vehicle preset (budgets, locks, LOD2 interior drop, OpenCity switch distances):

```json
{
  "extends": "vehicle",
  "levels": [{}, { "maxTriangles": 14000 }],
  "rules": [
    { "match": "Interior_Mesh", "dropFromLevel": 2 },
    { "match": ["Wheel_??_Mesh", "Tire_*"], "ratioScale": 1.5, "levels": [2] }
  ],
  "merge": { "groups": [{ "name": "Trim", "match": ["Body_Mesh", "Door_F?_Mesh", "Bumper_*_Mesh"], "material": "Trim_SatinBlack", "fromLevel": 2 }] }
}
```

With just `{ "extends": "vehicle" }` (0.3.0 preset: material-scoped merge groups, emissive lamps kept, darker cheap glass at LOD2),
Skarv GT gives LOD1 35,948 triangles / 86 draw calls and LOD2 11,938 / 68 (carkit's hand LODs: 44,529 / 115 and 7,913 / 83), every
check passing, in about 4 s. See [`examples/`](examples/) for the OpenCity pilot sheets and reports.

`node lod-kit.mjs hints <lod0.glb>` writes a starter from the asset itself: it picks the preset (vehicle when carkit's door and wheel
pivots are present), says which locks match, and proposes material-scoped merge groups: tight colour clusters (`Merge1_*`, from LOD1) and looser ones (`Merge2_*`, from LOD2), each
onto its biggest material.

## Checks (exit 2 on any failure)

Per level against LOD0 and the level before: Khronos glTF-Validator has no errors; triangles strictly decrease; the triangle and
draw-call budgets hold; the output file is the kit's own or `--force` (`outputWritable`); world bounds drift at most `boundsDriftPct` of the LOD0 extent; every locked node exists with the same name,
parent and transform (rotation compared as |q1·q2|, so q and -q agree; the failure says mm moved, degrees turned and scale change); every locked mesh (by node or mesh name) is byte-identical; every locked material slot exists; draw calls (primitives per drawn node)
are not higher than the level before; skins and animation names are unchanged.

## Report

One JSON file, read once: `summary` (one line), `settings` (the resolved levels), then per level `written`, `triangles`, `primitives` (draw calls), `materials`, `bytes`, `ratio`,
`boundsDriftPct`, `valid`, `error` (max / mean relative simplification error and the max in metres), `fit` (how the budget was met),
`dropped`, `collapsed` (primitives simplified to nothing and removed), `swapped`, `sloppy` and `resistant` parts, `merged` (`{ into, pivot, material, from[] }`), `conflicts` (refused hints, each with a `suggest`), `kept`, `outlineChangePct` per view, `seeThrough` per view (`px`, `pct`, `gaps` at 1024 px: holes in the level's own outline where LOD0 is solid, i.e. background showing through a gap, not an outline that only shrinks; a level over `seeThroughWarnPct` warns with a `backers` suggestion), `backers` (`boxes`, `triangles`, `material`, `gaps`, `cells`, `rejected`, `plugs`), `normals` (`maxDeg`, `creaseDeg`, `vertices`, `repaired`, `split`, `flipsRemoved`: the normal rebuild), `shading` (`normalOff60Pct`: share of the level's area whose vertex normal is more than 60 degrees off the face it shades, `inverted`: faces whose corner normals all point away; both 0 on the pilot cars), `shadingDiff` (`meanDeg`, `over20Pct`, `over35Pct`, `seamPct`, `worstParts`: LOD0 and the level rasterized with interpolated vertex normals from nine fixed views at 384 px, opaque parts; where both show a surface at the same depth, away from LOD0's own edges, the angle between the two normals per pixel; `seamPct` is the share of compared pixels where the level steps more than 8 degrees between neighbours and LOD0 under 4, the hard wedges a reduced door can show; a level over `shadingSeamWarnPct` warns. Pilot LOD2s: carkit 0.11-0.13 %, kit 0.5.0 1.42-1.80 %, 0.5.1 0.48-0.52 %, 0.5.2 see examples/opencity-pilot), `hidden` (parts `dropHidden` removed, with the % LOD0 shows), `protected` (primitives kept whole for a `prune: false` / floor neighbour), `mirrored` (`follower = leader` pairs), `quantized` (`accessors`, bits, `bytesBefore` / `bytesAfter`), `worstParts`, `switch`
(`distanceM`, `px` on screen, `popPct`). `checks.failed` lists only the failures. `warnings[]` each carry a `suggest` object: the hint
change to try, e.g. `part Lamp_TailLid_L_Lens changed 43% of its outline at LOD2 -> {"rules":[{"match":"Lamp_TailLid_L_Lens",
"ratioScale":2,"levels":[2]}]}`. Every `suggest` is paste-able hints (levels as a `levels` array patch); a budget warning names the
fit phase, the parts that took the triangles and the resistant ones, with a drop rule as `suggest` and a raised budget as `orSuggest`.
A part dropped by a rule is not reported as missing; a missing part warns only when the whole model's outline changes. Rules or locks in the asset's own hints that match nothing are reported (typos).

## Contact sheet

Rows LOD0..N; columns the four fixed review views (front 3/4, side, rear 3/4, top; orthographic, the same camera for every level),
then the same views as a silhouette overlay against LOD0 (grey both, red lost, blue gained, with the % of outline changed). The bottom
row shows each switch at the **distance it is shown and the pixel size it really has** (from `showFromM`, `fovDeg`,
`viewportHeightPx`), outgoing and incoming level side by side, zoomed nearest-neighbour, with the share of pixels that pop.

The built-in sheet comes from a small CPU rasterizer (`lib/raster.mjs`: flat Lambert, base colours, z-buffer): no GPU, no browser,
deterministic, part of every `build` / `check`. Per-part outline change is measured the same way, each part framed on its own
bounds. For a shaded look, `render` sends the same cameras to Blender (Workbench, `tools/blender/lod_sheet.py`) through OpenCity's
GPU farm client (`scripts/gpu-run.mjs`, one job); the level GLBs travel in `renders/lod-kit/<job>/`, which is moved out of the
checkout after the job (`--move-to`), and `<stem>.lod-sheet-blender.png` is written beside the report.

## Shell

The LOD kit keeps nodes, materials and cavities, because doors open and wheels turn. A traffic car needs none of that: it is one
draw with one material and a small part id per vertex (paint, trim, glass, lamps). `shell.mjs` builds that straight from LOD0:

```
node shell.mjs build <lod0.glb> --spec <shell.json> [--out-dir D] [--report r.json] [--keep-failed]
node shell.mjs check <lod0.glb> <level.glb> [...] --spec <shell.json>
```

```json
{
  "parts": [ { "part": 0, "material": "Paint" }, { "part": 2, "node": "Glass_*" }, { "part": 4, "material": "Lens_Red", "rear": true } ],
  "wheels": { "node": ["Wheel_*"], "tyre": ["Tire_*"], "rimPart": 10 },
  "levels": [ { "name": "near", "triangles": 12000 }, { "name": "far", "method": "wrap", "triangles": 2000 } ]
}
```

`parts` rules are tried in order (`node`, `material` globs; `front` / `rear` by the sign of z; `within`, a box all three corners
of a triangle lie in, for sheet that shares its mesh and material with the outside, like an inner wing), the rest is `defaultPart` (1).
`move` (`{ "material": "Paint", "within": [[x, y, z], [x, y, z]], "by": [x, y, z] }`) puts right a point that stands wrong in the model
itself, where no level could do better than its source. Every other key and its default is `SHELL_DEFAULTS` in `lib/shell.mjs`. What happens, in order:

1. Every drawn triangle goes to world space with its part id. What no outside camera sees (an id buffer from 120 directions) is
   dropped, a triangle that shows its back is turned round, and a flap that shows both sides gets a twin. So the result is complete
   with **back faces culled**, also where the model relied on double-sided materials. "Not seen" means under `see.minShare` of itself
   and in under `see.minViews` of the views it faces; needles finer than the pixel grid follow the sheet they lie in. Where a view would
   then look out through the model (into an intake and on through the back of the bumper's skin), the face it lacks is put back.
2. Tyres are lathed again from their own cross-section (a ring stays round at any budget), a dark disc stands behind the spokes and
   dark wells close the arches, 3 cm inside the body's own side. `hubM` (metres) on a level's `wheels` caps the rim's bore.
3. A dark closed skin a few centimetres inside the body (`liner`) shows through the gaps between panels, never the street.
4. `collapse` (default) reduces the panels with meshoptimizer, one vertex per position and part, so two parts that meet stay
   joined. The needle triangles that leaves are turned away (`lib/needles.mjs`: their noise normal draws a dark scratch), and a flat
   panel keeps a near flat normal at its outline (of the model's normals within `nearM`, 6 mm, the one that fits the new faces best). `"method": "wrap"` is for budgets where separate sheets tear (about 2,000 triangles
   for a car): the body's solid is contoured as one closed surface, the parts are painted on, and the outlines between parts are held
   during the collapse.
5. **The check** (`lib/coverage.mjs`). Nine fixed inspection views (four sides, top, four raised quarters) at 2 cm a pixel, the level
   drawn one-sided against LOD0. A pixel is lost when the level shows nothing there, something more than 8 cm behind, or another
   part inside a uniform area. Over `coverage.maxLostPct` (1 % of a view), `maxPieceCm2` (60 cm2 in one piece) or `maxThroughCm2`
   (120 cm2 of a view where the background shows through the model, for slits too narrow to be a piece), the level is not written and
   the exit code is 2. The outline checks above cannot see this: `lib/raster.mjs` draws both sides of a triangle, so a panel that only
   exists as its inner face passes there.

How many triangles a car needs is for the eye: a 4.5 m body holds its panels, bevels and lamps at 12,000 (near); at 9,000 the
bevels start to facet in a close-up; 2,000 is for beyond about 40 m.

`build` also writes `<stem>.coverage.bin`, the reference views (`packReference`, about 100 kB for a car; the format is in the
function's comment), so an engine's own test can hold what it really imported to the full model. A car takes 30 to 60 s on one core.

## API

```js
import { runKit } from './tools/lod/index.mjs';
const report = await runKit({ input: 'export/vehicles/skarv_gt.glb', hints: 'export/vehicles/skarv_gt.lod.json', outDir, reportDir });
```

Also exported: `buildLevel`, `mergeGroups`, `runChecks`, `loadHints` / `resolveHints` / `validateHints`, `summarize`, `sceneParts`,
`render`, `makeViews`, `modelSilhouette`, `partSilhouettes`, `popAtDistance`, `composeSheet`, `starterHints`; for shells `buildShell`,
`shellGlb`, `soup`, `referenceViews`, `compareCoverage`, `covers`, `packReference` / `unpackReference`.

## `lod.mjs` and the profiles

```
node lod.mjs --manifest vehicles --report tests/out/lod/vehicles.json   # every car LOD from its LOD0
node lod.mjs --in a.glb --out a_lod1.glb --profile car|person|prop --level 1 [--ratio 0.3] [--error 0.01]
```

Profiles live in `extensions/lod/simplify.js` (`LOD_PROFILES`), shared with the run-time `geometryLODs` (index-only levels of a
three.js geometry; the vertex buffers, skin weights and morph targets are shared, so a person's LODs cost only index memory).
`simplifyTriangles` takes an optional `vertexLock` (the kit's crease and UV-seam locks).

| Profile | Ratio per level | Error per level | Notes |
|---|---|---|---|
| car | 1, 0.30, 0.08 | 0, 0.8 %, 2.5 % | `Permissive` + `Prune`; glass, lamps, badges and plates keep 2x; textures 1024 / 512 px |
| person | 1, 0.42, 0.16 | 0, 0.8 %, 2.4 % | garment borders locked; skin weights kept |
| prop | 1, 0.5, 0.25 | 0, 1 %, 3 % | |

## Origin and licences

Ported and generalised from IWSDK `tools/assetctl` (`lod.mjs`, `optimize.mjs`, `gltf.mjs`; MIT, same author): the per-level
simplify-then-check loop, the inventory and Khronos validation, bounds-drift and "smaller than the level before" checks.
Dependencies, pinned: gltf-transform 4.4.1 (MIT), meshoptimizer 0.25.0 (MIT), sharp 0.35.2 (Apache-2.0),
gltf-validator 2.0.0-dev.3.10 (Apache-2.0). The kit itself is MIT (see `GameSystems/LICENSE`).
