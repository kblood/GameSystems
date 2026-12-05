# parking: parked cars for any engine

`extensions/parking` is engine-free (no three.js; a test enforces it). It holds the parts of street parking that do not depend on
a renderer or a physics engine. The game turns a slot into a car, keeps the damage and does the refill.

- **`createSlotRegistry({ cell })`** (`slots.js`): `register(owner, list)`, `unregister(owner)`, `get`, `has`, `size`, `all`, `owners`,
  `ownedBy`, `near(x, z, radius, filter)`, `onChange`. A slot is normalised and frozen: `{ id: '<owner>:<id>', owner, kind,
  position: [x, y, z], yaw, size: [width, length], lane, district, tags, public }`. `kind` is one of `SLOT_KINDS`
  (`curb`, `angled`, `perpendicular`, `lot`, `driveway`, `garage`).
- **`curbRun({ from, to, lateral, margin, pitch, size, sides, exclusions })`** and **`bayRow({ origin, along, into, count, pitch, size, angle, head })`**
  (`curb.js`): slot positions along a road edge or a lot row. `exclusions` are circles `{ x, z, r, fit }` and rectangles `{ min, max }`
  (hydrants, driveway mouths, bus stops); `blocked(slot, exclusions)` and `footprint(slot)` expose the test.
- **`occupantOf(slot, { seed, pick, density, table })`** (`fill.js`): who is parked in a slot, a pure function of seed and slot id:
  `{ slot, modelId, paint, locked, alarmed, yawJitter, lateralJitter }`. `DENSITY` per district (downtown .72 down to park .12,
  highway 0), `SECURITY` locked and alarm odds per district; tags `reserved` (empty) and `always` (full) override. `refillSlot(candidates,
  { occupied, viewers, minDistance, random, accept })` picks an empty slot out of view for a replacement.

OpenCity's use: `src/game/parking/` (city slots, manager, far instanced silhouettes) and `docs/T2_PARKED_CARS_NOTES.md` there.
