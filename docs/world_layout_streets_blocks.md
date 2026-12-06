# world-layout: streets and blocks

Two engine-free modules in `extensions/world-layout` turn a street class into geometry and a district polygon into
blocks and lots. They came out of OpenCity's R7 plan (real-scale city, `docs/research/R7_CITY_SCALE.md` there): the
generic half of its `REAL_SCALE` table now lives here, with sources, and the game keeps only its own profile (names,
storeys, building footprints, the speeds it tunes). Nothing here knows about three.js, a game or a tile size.

```js
import {
  STREET_PROFILES, DISTRICT_PROFILES, buildStreet, layoutDistrict, districtSeed, profileRanges,
} from './extensions/world-layout/index.js';

const street = buildStreet({ section: 'collector', line: [[0, 0], [120, 0], [200, 60]] });
street.row; street.kerbToKerb; street.lanes; street.sidewalks; street.parking; street.kerbs; street.propertyLines;

const seed = districtSeed(worldSeed, 'A1', 'west');                 // hashParts of strings and integers
const plan = layoutDistrict({ polygon, profile: 'suburb', seed, angle: 'auto', tile: { minX, maxX, minZ, maxZ } });
plan.streets;  // [{ id, class, axis, line }]  -> buildStreet({ section: s.class, line: s.line })
plan.blocks;   // [{ id, long, short, area, poly, lots, alley? }]
plan.lots;     // [{ id, poly, width, depth, area, front: { street, edge, facing, yaw }, sides, corner, rear? }]
plan.stats;    // { streetShare, alleyShare, junctionsPerKm2, blocks, lots, ... }
```

Conventions are the kit's: metres, `[x, z]` points, x east, z south (north is -z). "Left" and "right" are seen along the
direction of travel on a top-down map with north up. Offsets from a street axis are positive to the left.

## streets.js

`buildStreet({ section, line, closed?, driveOn?, miterLimit? })` lays a cross-section along a polyline. `section` is a
class name from `STREET_PROFILES` or `{ strips: [{ kind, width }], speed? }`. The strips run from the left property line
to the right one, so the right-of-way (ROW) is their sum and nothing is typed twice. It returns:

| field | what |
|---|---|
| `row`, `kerbToKerb`, `length`, `speed`, `lanesPerDirection` | numbers; alley counts 0.5 (one shared lane) |
| `propertyLines`, `kerbs` | `{ left, right }` polylines. Kerbs sit on the outer edge of the outermost strip that is not a sidewalk or verge, so parking and bike lanes are inside |
| `strips` | every strip: `{ kind, side, width, from, to, edges: { left, right }, centre, direction?, lane? }`; `from`/`to` are offsets from the axis |
| `lanes` | travel lanes with `direction` (+1 forward on the right of the axis, -1 against, 0 shared) and `lane` (0 nearest the axis); `centre` is the lane centre line |
| `parking`, `sidewalks`, `verges`, `bikes`, `medians`, `turns` | the strips grouped by kind |
| `warnings` | for example the ROW edge folding where a curve is tighter than half the ROW |

Also `analyseSection(section)` (strip offsets without a polyline), `stripAt(section, offset)`, `offsetPolyline(line, d)`
(mitred parallel curve), `rightOfWay`, `kerbToKerb`. There are no random choices, so a street is the same on every tile
and for every seed.

## blocks.js

`layoutDistrict({ polygon, profile, seed, angle, tile })` cuts a district into a street lattice, blocks and lots.

1. **Frame.** A rotated grid (`angle` degrees, or `'auto'` to follow the polygon's longest edge). `u` runs along the
   blocks' long side, `v` across them.
2. **Lattice.** Street centre lines on each axis, spaced by the profile's block-face range plus the street's ROW.
   Slack is split evenly at both ends. Only cells that lie wholly inside the polygon are kept, so a ragged edge drops
   cells (they are not clipped). The lattice depends on the polygon, profile and seed alone.
3. **Blocks.** A block face is the cell minus half a ROW on every side, so its edges are on the property lines.
4. **Lots.** Each row fronts the street on its side; a profile with `rows: 2` puts two rows back to back (with an
   `alley` between them for midrise), `rows: 1` makes 1 to 4 deep parcels that front a randomly chosen side. Widths come
   from the frontage range, split so every lot is inside it; the first and last lot of a row are corner lots (`corner`,
   one `sides` entry each, the street they also front), and may be wider by `lot.corner.extra`.
5. **Output ids** are stable: `b<i>_<j>` blocks, `b<i>_<j>.<row>.<index>` lots, `u<line>.<cell>` / `v<line>.<cell>` street runs.

Seeding: every random choice is keyed by integers (`hashParts(seed, 'block', i, j)`), so a block's lots depend only on the
district seed and the block's lattice index. With `tile`, only blocks whose centre lies in the half-open tile
`[min, max)` are built, while the lattice and street ids stay the whole district's. The union of all tiles equals the
whole district, byte for byte, and no tile can reseed another. `districtSeed(worldSeed, sectionId, districtId, stage)`
gives the district seed from the same strings the kit's `tileSeed` uses.

`profileRanges(profile)` returns the ranges a profile promises (block faces, lot depth, frontage, ROW); the tests check
every generated block and lot against them.

## Profiles and sources

`profiles.js` holds `STREET_PROFILES`, `DISTRICT_PROFILES`, `LANE_WIDTHS`, `BLOCK_LIMITS`, `ROW_SHARE_RANGE` and `SOURCES`
(every profile names its sources by key; the table below is the same data). Everything is deep-frozen.

| Street class | ROW | kerb to kerb | lanes per direction | speed | strips, left to right |
|---|---|---|---|---|---|
| arterial | 30.3 m | 21.3 m | 2 | 17.9 m/s | walk 3.0, verge 1.5, bike 1.5, 2 x 3.35, median 4.9, 2 x 3.35, bike, verge, walk |
| downtown | 18.9 m | 11.5 m | 1 | 11.2 | walk 3.7, parking 2.4, 2 x 3.35, parking, walk |
| collector | 21.8 m | 14.6 m | 1 (+ centre turn lane) | 13.4 | walk 2.4, verge 1.2, parking 2.4, 3.35, turn 3.05, 3.35, parking, verge, walk |
| local | 14.8 m | 8.2 m | 1 | 11.2 | walk 1.5, verge 1.8, 2 x 3.05, parking 2.1, verge, walk (parking on the right of travel) |
| alley | 6.1 m | 6.1 m | 0.5 (shared) | 6.7 | one 6.1 m lane |

R7's table prints 24.3 m kerb to kerb for the arterial. Its own strips (walk 3.0 and verge 1.5 each side of 30.3 m) give
21.3 m, which is what the kit computes and tests.

| District | street | block face (short x long) | rows / alley | lot frontage | lot depth | lot area | street share | junctions per km2 |
|---|---|---|---|---|---|---|---|---|
| downtown | downtown | 90-108 x 120-138 (R7: 90 x 120) | 2 / none | 27-36 | 45-54 | 1,000-2,000 | 25-29 % | 66 |
| midrise | downtown | 80-92 x 160-184 (R7: 80 x 160) | 2 / 6.1 m | 20-30 | 37-43 | 700-1,300 | 25-28 % | 57 |
| corridor | collector | 120-138 x 250-275 (R7: 120 x 250) | 2 / none | 40-60 | 60-69 | 2,400-4,200 | 20-22 % | 26 |
| suburb | local | 75-85 x 220-250 (R7: 75 x 230) | 2 / none | 20-24 (+3 corner) | 37.5-42.5 | 700-1,150 | 20-22 % | 45 |
| industrial | collector | 180-200 x 270-300 (R7: 200 x 300) | 1 / none, 1-4 parcels | 60-330 | 180-200 | 10,000-66,000 | 16-17 % | 14 |

The ranges bracket R7's nominal block on the side that keeps the street share inside R7's 16-29 % estimate (dense
districts only grow, sparse ones only shrink); R7 states whole percentages, so the test allows half a point. "Street
share" counts street ROW only; an alley runs inside the block and is reported apart (`alleyShare`, about 5 % for
midrise). Block sizes stay inside the real range of US grids, 61 m (Portland) to 320 m. Sources: FHWA and FDOT FDM 210
(lanes), NACTO and PSRC (sidewalks), Miami-Dade TPO (arterial and collector ROW), ULI and Wikipedia (blocks), Millard-Ball
(street share), NAHB (lot size), ULI and Matthews (floor plates and strip centres). The URLs are in `SOURCES`.

## Plans

`node extensions/world-layout/tools/plan-png.mjs [outDir]` writes top-down plans (default
`docs/evidence/world_layout_streets_blocks/`). Streets show sidewalk, verge, bike, parking, lane and median bands, lane
centre lines (white, dashed) and the axis (yellow, dashed); lots are tan, corner lots orange, each with a red tick at the
front edge pointing at the street it fronts; the purple dashed line is the district polygon; the scale bar is 100 m (20 m
on the cross-section sheet). The five districts use a rectangle with a cut corner; the suburb is rotated 14 degrees and
uses `angle: 'auto'`.

![downtown](evidence/world_layout_streets_blocks/downtown.png)
![midrise](evidence/world_layout_streets_blocks/midrise.png)
![corridor](evidence/world_layout_streets_blocks/corridor.png)
![suburb](evidence/world_layout_streets_blocks/suburb.png)
![industrial](evidence/world_layout_streets_blocks/industrial.png)
![cross-sections](evidence/world_layout_streets_blocks/street-sections.png)

*Cross-sections, left to right: arterial, downtown, collector, local, alley.*

## Limits

- The lattice is rectilinear. Organic streets, cul-de-sacs and curved blocks are not generated; `buildStreet` does lay a
  cross-section along any polyline, so authored curves work.
- Boundary streets sit on the lattice line at the polygon edge, so half their ROW lies outside the district. Neighbours
  that share an edge share that street (its id is stable per district; reconcile duplicates in the game).
- Streets are straight runs between lattice junctions; junction geometry (kerb returns, crosswalks) is the game's.
- An offset edge folds where the curve radius is below half the ROW; `buildStreet` reports it in `warnings`.
- Tests: `webxr-demo/tests/world-layout-streets-blocks.test.js` (determinism per seed, tile union, ROW widths against the
  cross-sections, block and lot ranges, no lot overlaps, lots front a street, alleys, street share 16-29 %).
