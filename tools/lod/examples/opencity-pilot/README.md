# OpenCity pilot (LOD kit 0.3.0)

Four OpenCity assets run through the kit from their vendored LOD0 files. Each folder holds the hints that were used, the kit
report, the Blender Workbench contact sheet (rendered through OpenCity's `scripts/gpu-run.mjs`, one job each, then scaled down to a
JPG) and, for the cars, the same report and sheet for carkit's hand-built LODs (`lod-kit check`). OpenCity still ships carkit's car
LODs; this pilot changes nothing there.

```
node lod-kit.mjs build  skarv_gt.glb                                 # hints: skarv_gt.lod.json beside it
node lod-kit.mjs check  skarv_gt.glb skarv_gt_lod1.glb skarv_gt_lod2.glb --hints base.lod.json   # carkit's levels
node lod-kit.mjs render skarv_gt.lod-report.json --opencity <OpenCity> --farm-arg=--local --blender <blender.exe>
```

## Results

Outline is the largest outline change against LOD0 over the four Blender views. Pop is the share of pixels that change at the
switch distance, at true screen size (LOD1 at 18 m, LOD2 at 70 m for cars; 24 m and 40 m for trees). It comes from the report's CPU
rasterizer. The Blender sheets agree, except at Linden LOD2, where they show 7.54 % for carkit and 7.48 % for the kit, about even.

| Asset | Level | carkit tris / draws | kit tris / draws | carkit KiB | kit KiB | kit drift | outline carkit / kit | pop carkit / kit |
|---|---|---|---|---|---|---|---|---|
| Skarv GT | LOD1 | 44,529 / 115 | 35,948 / 86 | 2,288 | 1,801 | 0.01 % | 0.71 / 0.40 % | 2.57 / 1.07 % |
| Skarv GT | LOD2 | 7,913 / 83 | 11,640 / 68 | 534 | 598 | 0.04 % | 3.42 / 1.14 % | 7.83 / 4.36 % |
| Linden saloon | LOD1 | 44,519 / 139 | 39,956 / 102 | 2,328 | 2,170 | 0.01 % | 0.76 / 0.72 % | 2.64 / 1.98 % |
| Linden saloon | LOD2 | 7,883 / 96 | 11,816 / 84 | 566 | 708 | 1.61 % | 3.28 / 1.66 % | 8.18 / 6.99 % |
| Oak (street tree) | LOD1 | none | 4,238 / 2 (from 4,866) | - | 2,502 | 0 % | - / 0.17 % | - / 0.40 % |
| Oak | LOD2 | none | 3,210 / 2 | - | 2,422 | 0 % | - / 0.61 % | - / 0.98 % |
| Conifer (street tree) | LOD1 | none | 2,374 / 2 (from 3,476) | - | 3,151 | 0 % | - / 0.28 % | - / 0.34 % |
| Conifer | LOD2 | none | 1,780 / 2 | - | 3,113 | 0 % | - / 0.60 % | - / 0.62 % |

All kit levels pass every check. carkit's levels fail `lockedNodes` (pivots move 0.2-5 mm) and `lockedMeshes` (the lamp LED
emitters are decimated) on both cars.

**Cars.** At LOD1 the kit has fewer triangles, 25-27 % fewer draw calls, smaller files and less outline change. At LOD2 it has
13-18 % fewer draw calls and about half the outline change, but 3,700-3,900 more triangles than carkit and 12-25 % more bytes.
About 2,700 of those triangles are the emissive lamp parts, which the vehicle preset keeps whole (`keepEmissive`) so the lamp
channels stay byte-identical. The carkit-style alternative is a per-level lamp budget, not done yet.

**Trees.** These are the only static GLB props OpenCity draws many times. Street furniture (lamps, bollards, signal poles) and
buildings are generated procedurally. The trees are alpha-cut leaf cards: quads of two consecutive triangles that OpenCity's
`pruneTree` and the impostor bake depend on. The hints therefore keep the foliage and reduce only the bark, so the gain is small
(13-49 %) and draw calls stay at 2. A real win needs a card-aware reducer that drops whole leaf quads; the kit does not have one.
Workbench also draws the leaf cards as solid quads, without alpha, so the tree outlines measure the cards, not the leaves.

## Hints used

- Skarv: the vehicle preset, plus three LOD2 fixes that came from the report's own suggestions: keep the tail-lid lamp housing,
  `ratioScale 2` on the tyres, `ratioScale 8` on the tail-lid lenses (a thin curved shell, where 2 and 4 barely moved it).
- Linden: the vehicle preset, plus keeping the fuel flap whole at LOD2.
- Trees: the prop preset with `ratio` 0.5 / 0.25, and the foliage material kept. The preset's `Static` merge group reports a
  harmless conflict here, because bark and foliage use different textures.
