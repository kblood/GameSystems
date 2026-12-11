# OpenCity pilot (LOD kit 0.4.1)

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

Kit 0.4.1 for the cars (lamp budget, quantization, backers and normal repair, below); the tree rows are still the 0.3.0 run. 0.4.1
only rewrote normals, so the counts, bytes and CPU-sheet measures are those of the 0.4.0 run, and the car sheets are from that run. Outline is the
largest outline change against LOD0 over the review views. Pop is the share of pixels that change at the switch distance, at true
screen size (LOD1 at 18 m, LOD2 at 70 m for cars; 24 m and 40 m for trees). See-through is the largest share of LOD0's body, in
any of the front 3/4, side and rear 3/4 views, where a level shows the background through a hole in its own outline (a door shut
line whose cabin is gone). All of these come from the report's CPU rasterizer; the car sheets here are the kit's own CPU sheets
(the 0.3.0 car sheets were Blender Workbench renders, the tree sheets still are).

| Asset | Level | carkit tris / draws | kit tris / draws | carkit bytes | kit bytes | kit drift | outline carkit / kit | pop carkit / kit | see-through carkit / kit |
|---|---|---|---|---|---|---|---|---|---|
| Skarv GT | LOD1 | 44,529 / 115 | 35,984 / 86 | 2,342,856 | 1,470,216 | 0.01 % | 0.71 / 0.40 % | 2.57 / 1.07 % | 0.325 / 0.025 % |
| Skarv GT | LOD2 | 7,913 / 83 | **7,676 / 70** | 547,148 | **346,376** | 0.15 % | 3.42 / 1.30 % | 7.83 / 5.99 % | 1.089 / 0.073 % |
| Linden saloon | LOD1 | 44,519 / 139 | 40,100 / 102 | 2,383,504 | 1,757,348 | 0.01 % | 0.74 / 0.65 % | 2.64 / 1.98 % | 0.033 / 0.008 % |
| Linden saloon | LOD2 | 7,883 / 96 | **7,754 / 80** | 579,620 | **410,320** | 0.76 % | 3.26 / 1.94 % | 8.18 / 8.52 % | 0.627 / 0.059 % |
| Oak (street tree) | LOD1 | none | 4,238 / 2 (from 4,866) | - | 2,562,128 | 0 % | - / 0.17 % | - / 0.40 % | - |
| Oak | LOD2 | none | 3,210 / 2 | - | 2,480,432 | 0 % | - / 0.61 % | - / 0.98 % | - |
| Conifer (street tree) | LOD1 | none | 2,374 / 2 (from 3,476) | - | 3,226,468 | 0 % | - / 0.28 % | - / 0.34 % | - |
| Conifer | LOD2 | none | 1,780 / 2 | - | 3,187,616 | 0 % | - / 0.60 % | - / 0.62 % | - |

All kit levels pass every check. carkit's levels fail `lockedNodes` (pivots move 0.2-5 mm) and `lockedMeshes` (the lamp LED
emitters are decimated at LOD1) on both cars, and its LOD2s are over the preset's new 7,800-triangle budget.

**Cars.** The kit now beats carkit at LOD2 on all three counts: 1.7-3.0 % fewer triangles, 16-17 % fewer draw calls and 29-37 %
fewer bytes, with less outline change and about a tenth of the see-through. Three changes did it, all in the vehicle preset:

- **Lamp budget** (`levels[1].lamps: { maxTriangles: 900 }`): the emissive lamp parts are reduced in a pool of their own instead of
  kept whole. They went from about 2,700 triangles to 392 (Linden) and 622 (Skarv); every lit island survives, so each lamp channel
  still lights. The LED / Emit / Guide mesh lock now ends at LOD1 (`toLevel: 1`).
- **Quantization** (`quantize`: 16-bit normals at LOD1, 8-bit at LOD2, 16-bit UVs): KHR_mesh_quantization halves the normal and UV
  bytes at LOD1 and cuts them by 60 % at LOD2. Positions stay float, because OpenCity's batcher bakes node transforms into them.
- **Backers** (`backers: [{ name: "Backer_Cabin", auto: true, fromLevel: 1 }]`): LOD2 drops the cabin lining (`Interior_*` door cards
  included), and the door shut lines would show the street behind. The kit finds those holes against LOD0 and fills the space
  behind them with dark boxes inside the shell: 132 triangles in 11 boxes (Linden LOD2), 264 in 22 (Skarv). They take the darkest
  mergeable material, so a merge group absorbs them with no extra draw call. LOD1 gets a few too (36-144 triangles) where its
  simplified panels open hairline gaps.
- **Normal repair** (`repairNormalsDeg: 25`, the default from 0.4.1): when a collapse moves a vertex, its authored normal no longer
  fits the faces around it, and in game this showed as bright glints and streaks on the LOD2 doors and sills. After simplifying,
  the kit replaces any normal more than 25 degrees off the area-weighted average of its smoothing group (same position, authored
  normals within 45 degrees, so hard edges stay hard). 4,328 / 2,050 vertices on Linden LOD1 / LOD2, 4,118 / 2,186 on Skarv;
  triangles, draws and bytes are unchanged. Some panel crumple at LOD2 is in the geometry itself and stays.

The LOD2 budget dropped from 12,000 to 7,800, and door mirrors keep their islands (`prune: false` on `Mirror_*`). Linden's LOD2 pop is
still 0.3 points above carkit's: its wheels lose the most at this budget.

**Trees.** These are the only static GLB props OpenCity draws many times. Street furniture (lamps, bollards, signal poles) and
buildings are generated procedurally. The trees are alpha-cut leaf cards: quads of two consecutive triangles that OpenCity's
`pruneTree` and the impostor bake depend on. The hints therefore keep the foliage and reduce only the bark, so the gain is small
(13-49 %) and draw calls stay at 2. A real win needs a card-aware reducer that drops whole leaf quads; the kit does not have one.
Workbench also draws the leaf cards as solid quads, without alpha, so the tree outlines measure the cards, not the leaves.

## Hints used

- Skarv: the vehicle preset, plus three LOD2 fixes that came from the report's own suggestions: keep the tail-lid lamp housing,
  `ratioScale 2` on the tyres, `ratioScale 8` on the tail-lid lenses (a thin curved shell, where 2 and 4 barely moved it).
- Linden: the vehicle preset, plus keeping the fuel flap and the tail-lid lamp housing whole at LOD2.
- Trees: the prop preset with `ratio` 0.5 / 0.25, and the foliage material kept. The preset's `Static` merge group reports a
  harmless conflict here, because bark and foliage use different textures.
