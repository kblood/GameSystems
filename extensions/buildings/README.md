# buildings

A data-driven building kit. It is engine-free (no three.js import) and deterministic for a seed. A game turns its
output into meshes and colliders.

```
catalog (archetypes, business types, light kinds, tier rules)
  → grammar (createShell: box, trim, detail, lit, pool, pane, sign, wall-with-openings, slab-with-holes, ramp, stairs, rail,
             door, ladder, cell, spawn, slot, light, business)
  → generators (one per archetype, in lot space; storefronts.js for the storefront row, parts.js for the shared
                palettes, the business-slot factory and facade pieces)
  → layout (placeDescriptor: lot space → world space)
  → runtime (doors, locks, interiors, lights, business open state, NPC spawn points per tier)
property (ledger: buy, rent, safehouse, checkpoint)      signs (atlas layout + paint on an injected Canvas2D)
```

## Quick start

```js
import { buildSite, createNamer, seeded, createBuildingRuntime, createPropertyLedger } from './extensions/buildings/index.js';

const namer = createNamer(seeded(1704));                      // unique, original names city-wide
const station = buildSite({ archetype: 'gas-station', id: 'gas-1', namer,
  lot: { x: -168, y: 0.16, z: -72, yaw: Math.PI / 2 } });     // lot +z (the street side) faces +x

const property = createPropertyLedger({ today: () => clock.day });
const runtime = createBuildingRuntime({
  owns: id => property.owns(id),
  onDoor: (door, openness, passable) => { /* move the door mesh; suspend the blocker body while passable */ },
  onLight: (group, level) => { /* set emissive / light intensity for the group */ },
  emit: (type, detail) => bus.emit(type, detail),
});
runtime.add(station);
// every frame
runtime.frame({ hour, dark, viewer: player.position, vehicle: player.inVehicle });
runtime.step(dt);
```

## Descriptor

All parts are boxes: `{ at, size, color, yaw, pitch }`, with `at` at the centre. A host can therefore draw a whole
city of shells in one instanced draw and collide with the same boxes. Rotation is `Euler(pitch, yaw, 0, 'YXZ')`.

| field | what |
| --- | --- |
| `boxes` | the shell. `solid: true` collides; `solid: false` is trim with no collider; `hidden: true` (from `shell.collider`) collides but is never drawn, e.g. a stair side behind an open breeze-block screen or an open rail. Lot paving, paint and decks on the ground run down to 0.2 m below grade: hosts render shadow maps from back faces, and a centimetre-thin slab puts its back face inside the shadow bias of its own top (acne rings) |
| `details` | interior furnishing, dropped by distance per tier. `solid` ones still collide; `tag` names it (register, bed, …). `cover: true` marks a covered floor or a wall or ceiling lining (soffits under canopies and walkways too): a host keeps those drawn past the detail radius (sort them first and shorten the instance count), so an open roller door or shopfront still shows a room, not the sky-lit ground. Hosts should light details as indoors (direct light scaled down, and faces pointing down lit by a neutral side light rather than a hemisphere's ground colour), so an interior looks the same on tiers with and without shadow maps and a white ceiling stays white |
| `glass` | panes with `id`, `smashable`, and an optional `light` group they glow with. Panes share one dark tint (`#41575f`), so a building's windows read as glass by day. A lit pane should glow one warm interior colour whatever its day tint (OpenCity uses `#ffd9a8`), so a tinted pane does not glow teal at night |
| `lit` | emissive panels in light group `light`, at a `level` share of the group |
| `pools` | light pools: the soft disc a light throws (`size` [2 across, 0.02, 2 along], `at` a few cm off the surface), in light group `light` at a `level` share. `surface` is `floor` (the default), `ceiling` (the halo round a ceiling light, facing down) or `wall` (a wash below a wall lamp, facing the pool's yaw, `along` running up the wall). Hosts draw them as one additive decal batch, so a lit garage, forecourt or facade reads lit at night with no real light |
| `signs` | `{ id, text, at, size, style: box/neon/glyph, color, background, light }`, packed into one atlas by `layoutAtlas` (when the faces do not fit at `pixelsPerMetre`, it steps the density down until they do, so no sign is left blank; the result's `pixelsPerMetre` says what it used, and a host should size its atlas so a city keeps about 96). Without a `color`, `shell.sign` picks the lettering with `ink(background)` (navy or cream, whichever has the higher contrast). `paintAtlas(ctx, atlas, { panelAlpha })` paints the panel at `panelAlpha` (0.5) and the lettering opaque: the alpha is a glow mask, so a host can make a lit sign glow mostly in its lettering. Hosts that ignore alpha see the same colours |
| `doors` | `{ id, kind: hinge/slide/roller, lock: never/always/hours/owner, business?, property?, auto, radius, vehicle?, glass? }`. `glass: true` is a glazed leaf (a shop's sliding door): draw it see-through |
| `cells` | interior volumes `{ id, center, size, yaw, portals: [doorId], light? }` for enter/leave events. `light` names the group that lights the room: a host can give the furnishings inside a little fill from it at night (OpenCity adds `diffuse × level × darkness` to details in the cell), so a lit shop seen through clear glass shows its stock instead of a dark box behind glowing glass |
| `spawns` | NPC spots `{ id, role: staff/customer/resident, at, yaw, business? }` |
| `slots` | vehicle and service spots (`service` pumps, `car` parking stalls) |
| `businesses` | business slots, see below |
| `lights` | groups `{ id, kind, business?, property? }`. The kind (`LIGHT_KINDS`) says how the group follows dark and trading: `shop` (a shop's ceiling panels: on while trading, a few night lights when shut), `fascia` (a shop's name sign: lit through the evening whether it trades or not), `open` (an OPEN placard: lit only while trading), and `sign`, `canopy`, `interior`, `walkway`, `pool`, `window` |
| `garages` | garage declarations for the `garages` extension: `{ id, kind, label, slots, tiers, owned?, door, entry, cell, property? }` |
| `properties` | ownable or rentable units: `{ id, kind: buy/rent/free, label, price?, rentPerDay?, safehouse, bed?, door, garage? }` |
| `ladders` | `{ id, bottom, top, yaw }` |

## Business slot contract (`gamesystems.business-slot.v1`)

One slot per trading unit. The shell provides the places; a binder (for example the `business` extension) provides
what happens there.

```
{ schema, id, building, type, name, district?, interior: { center, size, yaw } | null,
  entrances: [{ door, position, yaw }], counters: [{ id, position, yaw, staff }], service: [{ id, kind, position, yaw, radius, vehicle }],
  queue: [point], staff: [{ id, role, position, yaw }], customers: [point], stock: [{ id, kind, position, size, yaw }],
  seats: [{ id, position, yaw }], robbery: { anchor, register, safe, alarm } | null, hours: { always } | { open, close }, lights: [groupId] }
```

Hours use 0–24, and `close` below `open` crosses midnight. The binder owns the trading truth. It calls
`runtime.setOpen(id, bool | null)` or `setHours`, and the doors with `lock: 'hours'` and the sign and interior lights follow.

## Archetypes

| archetype | lot | hosts | notes |
| --- | --- | --- | --- |
| `gas-station` | 30 × 30 | convenience, fuel | Store with sliding doors, counter, aisles and fridges. Canopy with a light soffit and 4 pumps (vehicle service points), a road-scale price pylon (4.4 × 5 m panel, 10 m high, 0.5 m figures), roof ladder |
| `motel` | 30 × 30 | motel-office | Two-storey L of rooms round the lot (a west-facing wing turns the corner, the stair sits in the inner corner) with walkways (open rail). Office with a roof sign on posts, pool, a two-faced pylon (name and VACANCY on deep navy). Room 1 is rentable (owner door, bed, parking stall) |
| `parking-garage` | 30 × 30 | parking | Three dark asphalt ramps with painted lane edges to the roof; a lit entry band (soffit, drive pools, kerb lamps, an ENTER sign) so the entry reads open. 48 stall slots, a cell per level, a pay booth. Full-height fins stand proud of the parapets on the street face under a name band (cream on navy); open louvres on a sill screen the ramp bands |
| `lockup-garage` | units × 3.4 (6.75 for two-car units) by 9, 3.7 high | (none) | A row of `units` (4) garages, `slotsPerUnit` (1) cars each, behind framed roller doors with `lock: 'owner'`; a number plate above each door, wall packs on the piers (lit lens, a short dim scallop under the lamp, apron pool) and a name fascia with a coping under two gooseneck lamps |
| `garage-warehouse` | 16 × 15 | (none) | 8 display bays opened by capacity tiers |
| `storefront-row` | units' width × `depth` (default 18) | 22 storefront trades | Two storeys at real dimensions (a 5.0 m retail floor with a 3.9 m shop ceiling, a 3.6 m upper storey, 1.1 × 2.2 m doors under a glazed transom, glazing from a 0.45 m riser to a 3.2 m head): walk-in shop units on the ground floor, solid party walls between them (stall riser, glazing, glass hinge door under a transom, eyebrow canopy with a 0.4 m fascia, end returns and downlights, a box sign standing on the canopy slab behind the fascia (kept a metre in from the row's ends) so the canopy never cuts it, an OPEN placard inside one glazing pane that lights only while trading, while the name sign and a few night lights stay on after hours), upper windows you cannot enter, a streamline parapet with a stepped pediment carrying the building name in 0.6 m letters (cream on navy, so only the lettering glows at night). `units: [{ id, type, from, to, door?, name?, accent?, anchor?, mirror?, hours?, slot? }]` places each unit (default: four equal shops); `anchor` is the counter's z for counter trades and the customer's spot for `clothing` and `barber`, which face a mirror on a partition behind `mirror`, so a host's own counter hit boxes and fitting rooms line up. `depth` is the row's depth on plan (real shops are 15 to 25 m deep; deep rooms get an island gondola in a market and a stock room behind a gun store's counter). Dressed types: `convenience` (till counter, fridge wall, gondola, menu board), `gun-store` (glass display case with posts, rails and a strip light over handguns on felt, a long-gun rack on a pale board, ammunition shelving down the side walls past the counter's 3.4 m customer zone, posters beside the counter), `clothing` (rail, folded stock, mannequins, till, a fitting cubicle with side panels and a half-drawn curtain), `barber` (mirror wall, a hydraulic barber's chair, a lettered price board, checker floor, waiting bench, lit pole); the rest get a counter and stocked shelves |
| `safehouse-garage` | 14 × 14 | (none) | Flat over a free 2-car garage |

Facade parts in `parts.js` work on any wall: `faceFrame(axis, plane, facing)` maps `(along, y, out)` onto a wall on the
`z` or `x` axis facing either way, and `hollowWindow(..., { face })` dresses a window on it. `glaze(..., frames, level)`
takes the glass's own glow share: low (about 0.15) in front of a lit, furnished room, higher where nothing is behind.

To add an archetype, add a catalog entry (`ARCHETYPES`, plus `naming` for its name list) and a generator in
`GENERATORS`. A generator receives `{ random, name, ...options }` and returns a lot-space descriptor. Keep every name
original: `isAllowed` checks names against `DENIED` (real brands and other games' businesses).

Build new archetypes at real-world dimensions: a retail ground floor 4.5 to 6 m floor to floor, upper storeys 3 to 4 m,
doors 0.9 to 1.1 m wide and 2.1 to 2.2 m high (shop doors at the top of that, under a glazed transom), real footprints (a convenience store
250 to 400 m², shop depths 15 to 25 m). The B9-1 generators (gas station, motel, parking garage) still have fixed sizes
for a 30 × 30 m lot; their storeys and doors are real, but their stores and decks are smaller than real ones.

## Tiers

`TIER_RULES` sets, per tier (`minimal`, `low`, `mid`, `high`; `medium` is accepted):

- the detail and sign draw radius;
- the NPC spots per building. Staff of an open business always spawn; customers fill the rest;
- the active interior cells;
- whether panes are separate (on every tier now: a window without its pane reads as a hole).

The runtime does no work per frame beyond a distance check per door and cell. A light group reports only when its
level moves by more than 0.02.
