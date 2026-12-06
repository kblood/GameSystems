# world-layout: large open worlds, section by section

`extensions/world-layout` is engine-free. It has no three.js and no imports from other extensions, and the boundary test
enforces this. It describes a large world as one versioned JSON document. The document holds:

- land and water;
- regions and districts;
- the macro road and rail network;
- stations and bus routes;
- airfields, points of interest, services and authored terrain.

The kit also provides the coordinate machinery that a world of tens of kilometres needs:

- a tile/cell grid with canonical integer indices;
- per-section, per-tile seeds;
- a floating origin;
- section manifests and portals;
- raster measurements and validation.

Games supply the generators, rendering, physics and streaming policy.

Street cross-sections and a district-to-blocks-and-lots generator are in [world_layout_streets_blocks.md](world_layout_streets_blocks.md).

```js
import { migrate, compileLayout, validateLayout, createFloatingOrigin, tileSeed, buildWorldIndex } from './extensions/world-layout/index.js';
const doc = migrate(json, { grid: { tile: 96, cell: 768, tileAnchor: [-48, -48], cellAnchor: [-432, -432] }, seed: 1704 });
const L = compileLayout(doc);
L.sectionAt(x, z); L.districtAt(x, z); L.isLand(x, z); L.inlandWaterAt(x, z); L.heightAt(x, z);
const [i, j] = L.grid.tileOf(x, z); const owner = L.tileOwner(i, j);   // every tile has one owning section
const seed = tileSeed(doc.seed, owner, i, j, 0);                       // stable while that section's content is unchanged
const report = validateLayout(L);                                      // { ok, errors, warnings, stats }
const index = buildWorldIndex(L);                                      // manifests + portals + hashes, for the build
```

## Document (`world-layout/1`)

Units are metres. Points are `[x, z]`, with x east and z south (north is -z).

| key | items |
|---|---|
| `seed`, `grid` | world seed; `{ tile, cell, tileAnchor, cellAnchor }`, where a cell is a whole number of tiles |
| `bounds` | `{ minX, maxX, minZ, maxZ }` |
| `land` | `{ id, kind, poly \| ellipse: [cx, cz, rx, rz, rot] \| cluster }`, with seeded wobble and stable ids |
| `water` | `{ id, kind, poly \| ellipse \| line + width(s) \| lines + width }`. Inland kinds: lake, quarry, marsh, reservoir, harbour, pond |
| `sections` | `{ id, name, order, requires? }`: build and ship units |
| `districts` | `{ id, name, region, section, poly }` |
| `roads` | `{ id, class, lanes?, line, closed? }`. Classes: highway, causeway, arterial, rural, local, alley, dirt |
| `rail` | `{ id, kind, line, branch?, closed? }` (`kind: 'metro'` uses the metro grade limit) |
| `stations`, `bus`, `airfields`, `pois`, `services`, `habitats` | point and line features |
| `terrain.hills` | `{ id, at, radius, height }`: dome `h·(1 − d²/r²)` |

Unknown fields are kept, so a game can carry its own data. `migrate(doc, opts)` brings any known document up to the current
schema, and `registerMigration(from, to, fn)` adds a step. An unversioned document needs `opts.grid` (there is no safe
default). Its own `version` is kept as `source`.

## Sections, tiles and portals

- **Ownership.** A tile belongs to the section at its centre. That section comes from the district there, or else the
  nearest district, so every tile has exactly one owner.
- **Seeds.** `tileSeed(worldSeed, sectionId, i, j, stage)` hashes integers and strings only, and throws on floats. Editing
  or adding a section therefore never reseeds another one.
- **Portals.** `findPortals(L)` samples every road and rail line and records where it changes section. The ids are
  `p:<A>-<B>:<lineId>[:<n>]`, sorted so S2 < S10, and stay stable while the line keeps its id. A game joins lane graphs by
  portal id and closes the portals of a section it has not shipped.
- **Manifests.** `buildManifest(L, id, { version, generator })` returns the section's bounds, cells, tile count, portals
  and districts. Its `contentHash` covers only that section's own content.
- **World index.** `buildWorldIndex(L, { shipped })` contains the always-shipped global overlay (land, water, roads, rail,
  regions) with its own hash, plus every manifest and the portal list.

## Floating origin

`createFloatingOrigin({ step = 768, threshold = 1536 })` keeps rendering coordinates small. The origin is always a multiple
of `step`, so a cell-aligned origin never splits a tile. It snaps when the viewer is more than `threshold` from it
(Chebyshev distance).

`update(x, z)` returns a shift `{ dx, dz, origin, previous }` or `null`, and `onRebase(fn)` subscribes to shifts. Use
`toLocal` and `toWorld` for conversions and `periodicOffset(period)` for shader phases.

Canonical (world) doubles are what saves, AI, the minimap and the GPS use. Only render and physics positions are local.

## Validation

`validateLayout(docOrLayout, { limits, coverage, slopes })` runs these checks:

- **Structure** (errors): ids are unique, references resolve, shapes are well formed and road classes are known.
- **Connectivity**: every macro road joins the main network within `joinTolerance` (60 m). A group that reaches the bounds
  continues off-map and is only a warning.
- **Slopes** (warnings): the authored terrain under each road and rail line is checked against its class grade limit.
  Generators grade, cut and bridge.
- **Access** (warnings): every POI, service and station must be within 400 m of a road, rail line or navigable channel.
- **Coverage** (errors): the per-section p95 of the distance from land to the nearest anchor must be under 800 m. This is
  the "no empty filler" rule.

`sampleAreas(L)` measures land, inland water and the area of each district and section. `sampleCoverage(L)` gives the
coverage p50, p95 and max for each section.

## Editor

Open `extensions/world-layout/editor.html?src=<url of a layout JSON>` from any static server (it sits beside the kit so games that vendor the extension get it too). Add `&grid=<json>` for
an unversioned file.

- **View.** Pan and zoom; toggle the layers (land, water, districts, roads, rail, POIs, grid, portals, labels); colour by
  section or district.
- **Select and edit.** Click to select, then edit the item as JSON. Drag a handle to move a vertex, Alt+click a handle to
  delete it, click a red midpoint to insert one, and Shift+drag a POI to move it. Undo with Ctrl+Z.
- **Check and save.** Validation runs live, with an optional coverage pass. A sections table is shown, and Export
  downloads the document.

`window.worldLayoutEditor` exposes `{ doc, layout, select, rebuild }` for scripted tests.

## Cost

Everything is build-time or on-demand. `compileLayout` is O(shapes) and the point queries use per-shape bounding boxes.
`buildWorldIndex` on a 198 km² world with 40 districts, 10 sections and 59 portals takes about 45 ms in Node. At runtime a
game needs only these per frame:

- `sectionAt` and `tileOwner` for the tiles it streams;
- the floating origin's `update`.

Tests: `node --test webxr-demo/tests/world-layout.test.js`.
