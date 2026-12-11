# OpenCity pilot (LOD kit 0.5.2)

Four OpenCity assets run through the kit from their vendored LOD0 files. Each folder holds the hints that were used, the kit
report, the Blender Workbench contact sheet (rendered through OpenCity's `scripts/gpu-run.mjs`, one job each, then scaled down to a
JPG) and, for the cars, the same report and sheet for carkit's hand-built LODs (`lod-kit check`). The kit's car levels are exported to
`export/vehicles/lod-kit/`; OpenCity still ships carkit's car LODs and loads the kit's only with `?carLods=kit` (its A/B evidence).

```
node lod-kit.mjs build  skarv_gt.glb                                 # hints: skarv_gt.lod.json beside it
node lod-kit.mjs check  skarv_gt.glb skarv_gt_lod1.glb skarv_gt_lod2.glb --hints base.lod.json   # carkit's levels
node lod-kit.mjs render skarv_gt.lod-report.json --opencity <OpenCity> --farm-arg=--local --blender <blender.exe>
```

## Results

Kit 0.5.2 for the cars (the third round of LOD2 visual fixes, below, on top of 0.5.1's and 0.5.0's and 0.4's lamp budget, quantization and
backers); the tree rows are still the 0.3.0 run (0.5.0 builds them too and passes every check: oak 3,895 / 3,167, conifer 2,351 / 1,779 triangles). Outline is
the largest outline change against LOD0 over the review views. Pop is the share of pixels that change at the switch distance, at true
screen size (LOD1 at 18 m, LOD2 at 70 m for cars; 24 m and 40 m for trees). See-through is the largest share of LOD0's body, in
any of the front 3/4, side and rear 3/4 views, where a level shows the background through a hole in its own outline (a door shut
line whose cabin is gone). Off-60 is the share of the level's surface whose vertex normal is more than 60 degrees off the face it
shades, inverted the faces whose corner normals all point away. All of these come from the report's CPU rasterizer; the car sheets
here are the kit's own CPU sheets (the 0.3.0 car sheets were Blender Workbench renders, the tree sheets still are).

| Asset | Level | carkit tris / draws | kit tris / draws | carkit bytes | kit bytes | kit drift | outline carkit / kit | pop carkit / kit | see-through carkit / kit |
|---|---|---|---|---|---|---|---|---|---|
| Skarv GT | LOD1 | 44,529 / 115 | 33,137 / 86 | 2,342,856 | 1,149,956 | 0.04 % | 0.71 / 0.27 % | 2.57 / 0.80 % | 0.325 / 0 % |
| Skarv GT | LOD2 | 7,913 / 83 | **7,634 / 72** | 547,148 | **353,012** | 0.13 % | 3.42 / 1.46 % | 7.83 / 4.57 % | 1.089 / 0.047 % |
| Linden saloon | LOD1 | 44,519 / 139 | 35,500 / 102 | 2,383,504 | 1,286,544 | 0.09 % | 0.74 / 0.33 % | 2.64 / 1.56 % | 0.033 / 0.012 % |
| Linden saloon | LOD2 | 7,883 / 96 | **7,488 / 87** | 579,620 | **384,952** | 0.35 % | 3.26 / 2.80 % | 8.18 / 5.95 % | 0.627 / 0.065 % |
| Oak (street tree) | LOD1 | none | 4,238 / 2 (from 4,866) | - | 2,562,128 | 0 % | - / 0.17 % | - / 0.40 % | - |
| Oak | LOD2 | none | 3,210 / 2 | - | 2,480,432 | 0 % | - / 0.61 % | - / 0.98 % | - |
| Conifer (street tree) | LOD1 | none | 2,374 / 2 (from 3,476) | - | 3,226,468 | 0 % | - / 0.28 % | - / 0.34 % | - |
| Conifer | LOD2 | none | 1,780 / 2 | - | 3,187,616 | 0 % | - / 0.60 % | - / 0.62 % | - |

All kit levels pass every check, with no warning (0.4.1 warned on `Lamp_Tail_L_Unit`, 30.69 % of its outline at LOD2). carkit's
levels fail `lockedNodes` (pivots move 0.2-5 mm) and `lockedMeshes` (the lamp LED emitters are decimated at LOD1) on both cars, and
its LOD2s are over the preset's 7,800-triangle budget.

**Cars.** At LOD2 the kit beats carkit on all three counts: 3.5-5.0 % fewer triangles, 9-13 % fewer draw calls and 34-36 % fewer
bytes, with less outline change, 58-73 % of the pop and less than a tenth of the see-through. Shading at LOD2:

| LOD2 | off-60 carkit / 0.4.1 / 0.5.0 | inverted faces carkit / 0.4.1 / 0.5.0 |
|---|---|---|
| Skarv GT | 0.02-0.08 % / 8.4-8.8 % / **0 %** | 0 / 212 / **0** |
| Linden saloon | 0.02-0.08 % / 8.4-8.8 % / **0 %** | 0 / 176 / **0** |

Shading against LOD0 at LOD2 (`shadingDiff`, new in 0.5.1: rendered vertex normals compared per pixel from nine views; mean
angle, share over 35 degrees, and `seamPct`, the hard steps the level adds where LOD0 shades smoothly):

| LOD2 | mean carkit / 0.5.0 / 0.5.1 / 0.5.2 | over 35 deg carkit / 0.5.0 / 0.5.1 / 0.5.2 | seams carkit / 0.5.0 / 0.5.1 / 0.5.2 |
|---|---|---|---|
| Skarv GT | 5.26 / 6.18 / 3.58 / **3.29** | 0.08 / 0.34 / 0.43 / **0** % | 0.11 / 1.80 / 0.48 / **0.41** % |
| Linden saloon | 3.71 / 4.91 / 2.48 / **3.20** | 0.11 / 0.26 / 0.09 / **0.07** % | 0.13 / 1.42 / 0.52 / **0.43** % |

0.5.1's Skarv over-35 share was the cabin backer seen from straight above through the roof glass; 0.5.2's backer stays below
the glass. Linden's mean angle went up with the spokes, discs, door cards and grille slats the level keeps now (more small parts
compared against LOD0), not with the paint. The seams are still 3-4x carkit's: what is left is mostly long triangles on the paint
(the door bottoms, the haunch) that a 7,800-triangle level cannot avoid without giving up the parts above; 0.5.2 takes off the
part that came from corner picks across simplified-away hard edges (the handle pockets).

0.5.2 fixes what the third in-game A/B (OpenCity `docs/LODKIT_AB_NOTES.md`, zoom shots of 0.5.1) found:

- **Dark slab through Linden's windscreen** (backers): 0.5.1 still let a full-width box through when its cell sat right behind a
  gap; two of those, at roof height on the B-pillar, were the slab. No backer cell is kept now that shows through the level's
  glass where LOD0 has nothing within 4 cm in front of it, from any review or shading view but the top, nor from a high front and
  rear chase view; a cell right behind a gap gets thin plugs 1 cm inside each side's shell instead, where those pass. The shut
  line they used to close behind the rear door's window frame is closed by real geometry: the preset keeps the doors' `Interior_*`
  primitives (the inner window frame and card) at LOD2. Every backer box now sits below y 0.64 on both cars.
- **Linden's alloys lost their spokes**: `ratioScale 0.6` on the wheels (to pay for the paint) cut the alloy to 120 triangles.
  The preset floors `*Alloy*` / `Metal_Wheel*` on the wheels at 300 triangles (carkit 206), the caps and bolts at 24, and the
  triangles come out of the budget fit instead (Linden 320, Skarv 300 per wheel). The brake disc stays as a 16-triangle disc
  behind the spokes, merged into the cap chrome (no extra draw), so the road no longer shows through the wheel from the side.
- **Skarv's rear arch** open to the road with dark slivers hanging: the preset no longer drops `ArchLiner*` at LOD2 (Skarv keeps
  445 triangles of liner); the slivers were the arch lip's trim islands and backer boxes, both gone with the liner in place.
- **Linden's grille slats** (pruned in 0.5.1, a black slab): body chrome keeps at least 160 triangles at LOD2, which also stops the
  simplifier pruning the thin slats; they read as 0.5.0's again.
- **Seams** (`simplify.corners: "smooth"`, default): at a welded position, the new faces that meet without a fold now take one
  split vertex between them, the one that fits the group best, instead of each face picking its own; a handle pocket's rim that
  the level simplified flat no longer leaves a crease. `creaseNormalsDeg` is 60 at LOD2 in the preset.


0.5.1 fixed what the second in-game A/B (OpenCity `docs/LODKIT_AB_NOTES.md`, zoom shots of 0.5.0) found:

- **Wedges on Skarv's door and rear haunch** (`normals: "clamp"`, default): 0.5.0 gave every vertex with a corner more than 25
  degrees off its face a face-based normal, which put hard steps across the curved panels. Now a corner within
  `repairNormalsDeg` (45) of its face keeps the LOD0 normal, and the others are turned only as far as it takes to come within it.
  The vehicle preset also gives `Paint*` a `ratioScale` of 3 at LOD2 (paid for by the wheels, 0.6, which cost the Linden alloy
  its spokes: 0.5.2 floors the alloy instead), so long triangles cut less across the haunch; Skarv's tyre `ratioScale 2` went to the paint.
- **Linden's wiper arms** (`rules[].near`): the arms were islands of the body's `Trim_SatinBlack` primitive and survived as six
  dark triangles. The preset drops trim, cavity, plastic, chrome, metal and rubber islands lying next to a `Wiper_*` blade at LOD2
  (486 triangles on Linden, 290 on Skarv); the cowl strip and the sills stay.
- **Dark slab behind Linden's windscreen** (backers): the cabin backer's cells spread across the cabin and showed through the
  windscreen and front side glass. A cell whose box shows through the level's glass was left out unless it sat right behind a
  gap. That exception kept the slab's top (two cells at roof height on the B-pillar), which 0.5.2 removes.
- **Door glass** (`minTriangles: 24` on `Glass_*` at LOD2, near mirror pairs): the side panes were cut to 3-4 triangles and the
  left and right ones differed. They keep their outline now, and a pane or door that is a near mirror image of its partner
  (triangle counts within 3 %) takes the partner's result, mirrored: Linden's front and rear doors and panes, Skarv's doors, panes,
  lamps and wheels.

0.5.0 fixed what the first in-game A/B (OpenCity `docs/LODKIT_AB_NOTES.md`, behind `?carLods=kit`) found on the 0.4.1 LOD2s:

- **Crumpled panels** (`creaseNormalsDeg: 40`, default): a collapse that folds a door or fender panel left one smooth normal across
  the fold, so the panel shaded against its own facets. The kit now regroups the faces around such a vertex by crease angle, gives
  each group its own normal and splits the vertex, so the fold shades as a hard edge; faces wound against all their corner normals
  are removed (not on sources authored that way).
- **Mirrors** (`prune: false`, `minTriangles: 48` on `Mirror_*`): the glass survived but its housing, an island in the door's
  `Trim_SatinBlack` primitive, did not. Primitives of the same mesh that touch a protected part are protected too, and the islands
  that touch it get the floor of their own.
- **Wheels** (`keepMaterials: true`, `minTriangles: 96` on `Wheel_*`, LOD2): the merge groups folded a wheel onto one chrome rhombus
  of 88-92 triangles. It now keeps alloy, gloss black and chrome, each with its spokes; brake discs behind the alloy are dropped.
- **Cowl and windscreen base**: Skarv's black bar was a backer box poking out above the cowl; a backer cell may no longer sit in
  front of LOD0's own outer skin seen from above. The hood cavity shell that poked through the simplified hood is gone with
  `dropHidden` (parts LOD0 shows less than 0.25 % of from outside; 2 per car). Linden's dark lines were the wipers, now dropped at
  LOD2 like carkit does.
- **Left / right** (`symmetry`, `weldPositions: "compact"`, both default): `Door_RR` kept 214 chrome triangles, `Door_RL` 8, which
  lit a strip on the right sill. Simplifying a one-vertex-per-position copy lets meshoptimizer collapse across hard-edge splits on
  both sides alike (now 4 / 3 chrome and 129 / 128 paint triangles), and exact mirror pairs (the mirror glass, Linden's head-lamp reflectors) take one result, mirrored.
- **Budget fit** (`fit: "error"`, default): under `maxTriangles` all parts go to their ratio floor and one error scale is searched
  for all of them, so the triangles go where the shape needs them; this is where the LOD1 savings come from.

From 0.4: the lamp budget (`levels[1].lamps: { maxTriangles: 900 }`, emissive parts reduced in a pool of their own, every lit island
kept), quantization (16-bit normals at LOD1, 8-bit at LOD2, 16-bit UVs; positions stay float because OpenCity's batcher bakes node
transforms into them) and the cabin backers (`Backer_Cabin`, dark boxes behind the door shut lines: 120 triangles in 10 boxes on
Linden LOD2, 204 in 17 on Skarv).

**Trees.** These are the only static GLB props OpenCity draws many times. Street furniture (lamps, bollards, signal poles) and
buildings are generated procedurally. The trees are alpha-cut leaf cards: quads of two consecutive triangles that OpenCity's
`pruneTree` and the impostor bake depend on. The hints therefore keep the foliage and reduce only the bark, so the gain is small
(13-49 %) and draw calls stay at 2. A real win needs a card-aware reducer that drops whole leaf quads; the kit does not have one.
Workbench also draws the leaf cards as solid quads, without alpha, so the tree outlines measure the cards, not the leaves.

## Hints used

- Skarv: the vehicle preset, plus two LOD2 fixes that came from the report's own suggestions: keep the tail-lid lamp housing and
  `ratioScale 8` on the tail-lid lenses (a thin curved shell, where 2 and 4 barely moved it). The 0.4 tyre `ratioScale 2` is gone
  in 0.5.1: the paint needs the triangles more.
- Linden: the vehicle preset, plus keeping the fuel flap and the tail-lid lamp housing whole at LOD2.
- Trees: the prop preset with `ratio` 0.5 / 0.25, and the foliage material kept. The preset's `Static` merge group reports a
  harmless conflict here, because bark and foliage use different textures.
