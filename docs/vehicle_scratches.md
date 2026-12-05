# Vehicle scratches: events, looks and placement

This is the design for paint damage on cars (`extensions/vehicle-damage/scratch-*.js`, `extensions/vehicle-dynamics/scratch-marks.js`).
It describes which events cause marks, how each one looks on a real car, and how to place marks naturally on any vehicle shape.
It replaces the A3d look, where marks were white blotches and dots projected through the car's bounding box.

## 1. What a scratch is

A painted steel panel has four layers. A mark is defined by how deep it reaches.

| Depth | Close up | From the chase camera |
| --- | --- | --- |
| Clear-coat scuff | Very fine parallel hairlines that flash only when they catch the light. | The surface stops reflecting. It reads as a matte, slightly paler strip in an otherwise glossy panel. |
| Through the clear coat | Paler, wider lines in the colour coat. | Streaks inside the matte strip. |
| Primer | Grey or off-white lines with rough edges. | Light streaks. These are visible on dark cars. |
| Bare metal | Thin, dark lines with a sharp glint along their length and dirty, darkened edges. | Dark lines that sparkle when they face the sun. |

Two other materials matter:
- **Plastic bumpers and trim** have no primer or metal. Paint on plastic scuffs to a pale, stress-whitened smear. Gouges show black or grey plastic.
- **Transfer.** Whatever rubbed against the panel leaves its own material on it: another car's paint colour, black tyre rubber, grey concrete dust or the zinc grey of a guardrail. On real cars transfer is often more visible than the scratch itself.

Gloss carries the visual signal more than colour does. **A scuff is visible because it breaks the clear coat's reflection.** In a scene with no environment reflections, car paint has nothing to break, so a scuff can only be drawn as grey or white lines on top. That is why the A3d scratches looked pasted on. Car reflections (section 6) are part of this design, not an extra.

## 2. Events and their marks

| Event | Detected from (today's contact data) | Where it lands on the car | How it looks |
| --- | --- | --- | --- |
| **Passing scrape against another car** (sideswipe, lane merge, squeezing past) | Car–car contact with tangential slide over 2.4 m/s. `scrapeMarks` gets the relative velocity and the other body. | Only where **both** bodies are proud at the same height. These are usually the wheel-arch lips, the door belly or the widest shoulder, the bumper corners and the mirror. Each protrusion on the *other* car draws its own streak along the path of the relative motion. | 1–3 horizontal bands, not one even strip. Each band starts with a deeper bite (a small gouge and dent where contact began) and thins out towards the end. The other car's colour is transferred along the bands. The other car gets matching marks running the opposite way. |
| **Wall or barrier grind** (driving along a wall) | Flank hold (`scrapeFlank`), refreshed by raycast every sixth tick. | The outermost points of the flank within the wall's height range. Wheel-arch flares, bumper corners and mirrors mark first and deepest. Recessed panels get marked only under higher pressure, and the space under the skirts and inside the arches is never marked. | Long, dense, parallel streaks crossing panel gaps. Primer and metal show on the high points. Grey concrete dust is transferred. Wear builds with duration and repeats (already in `wear` and `reinforce`). |
| **Guardrail, kerb wall** | As above. The other body's height band is the rail (about 0.5–0.8 m) or the kerb (0–0.15 m). | A narrow band at rail height. Kerb contact marks the lower bumper lip and the wheel rims. | Sharp-edged band with zinc-grey transfer. Kerb rash on rims shows as a silver scuffed rim edge. |
| **Pole, bollard, tree** | Impact with a narrow body. | A vertical strip as wide as the pole, at the struck station, on the dent. | Vertical scuff with a crease. If the car slid along it, short horizontal gouges radiate from the crease. |
| **Corner or front/rear crash** | `impactMarks` with crash delta-v stages. | The contact patch only: 10–25 cm on a corner or the bumper face that hit. **Not the whole panel.** | Scuffed patch with transfer. Short gouges point along the slide at impact, and only the very centre is chaotic. Paint cracks and flakes **along the dent's creases**, where the metal bent sharply, exposing primer. Bumper plastic stress-whitens. |
| **Low-speed bump** (parking) | `bumpStroke` for a light contact over 0.9 m/s. | The bumper corner or bumper face that touched. | Small matte scuff, 5–15 cm, with transfer and a few short hairlines. No primer. |
| **Sliding on the side or roof** (rollover, flip) | Contact with the ground on a roof or flank face (the normal is not "up" in the car frame) while sliding. | Roof, pillars, door tops and mirror. The high points take the most. | Large, very dense parallel abrasion in the slide direction. Bare metal shows on roof edges and pillars. Asphalt is very abrasive. |
| **Bottoming out, kerb strike** | Underbody or lower-lip contact. | Front lip, lower bumper edge and rims. | Short, deep front-to-back gouges on the lip, plus rim rash. |
| *Later:* stone chips | Distance driven at speed. | Nose, hood leading edge, mirror fronts. | Tiny dots through to primer. They accumulate slowly. |
| *Out of scope:* bullets | Weapon hits. | — | Holes are decals, not scratches. |

## 3. Placing marks on any vehicle shape: relief maps

Today a mark is painted into one tile per bounding-box face. The shader projects that tile straight through the car onto every surface facing that way, and a half-space gate keeps it from reaching the far side. This works for any model, but it has three problems:
1. A mark lands at the physics collider's contact height, and the collider is a box. The visual body's widest points (the parts that would really touch) are ignored.
2. The projection cannot tell a proud surface from a recessed one. A door's lower tuck, the glass, the inside of a wheel arch and the interior behind a window all take the same mark.
3. The half-space gate only fixes the far side.

**Relief maps** fix all three for any model, with no per-model authoring:
- For each of a model's five faces (±x, top, ±z), a small depth map holds the **outermost surface depth** along the face axis, at the same face-tile coordinates the scratch mask uses. A 2 cm cell gives about 230 × 80 cells for a flank.
- The maps come straight from the mesh: rasterise its triangles into each face's depth buffer. `tools/sync.mjs` can do this at asset-copy time, or the loader can do it once per model in a few milliseconds, then share it across every car of that model.

How they are used:
- **Contact plane.** When a body touches the car, the CPU computes the plane it touches along. For a flat wall it is the maximum relief over the wall's height range at each station. For another car it is the maximum of *my relief + its relief* over the heights where both exist: the two bulges meet first. Steps in the contact path then become exactly the points that stick out.
- **Proud test while painting.** A texel takes the stroke only if its relief is within `reach` of the contact plane. `reach` grows with pressure, so a light rub marks only the arch lips and a hard grind reaches into the door's gentle hollow. Marks follow wheel arches, skip recessed glass and handles, and never land under the skirts or on the interior.
- **Occlusion gate in the shader.** The shader compares a fragment's depth with the relief at its face coordinates. Anything more than about 1.5 cm behind the outer skin never shows the mark: the far flank, seats, inner door panels and engine. This replaces the half-space gate on HIGH and MEDIUM. LOW and MINIMAL keep the cheaper half-space gate.
- **Model frame.** Everything is in the model frame, as strokes already are. Strokes stay compact and replayable, and saves and replays repaint the same marks on the same model.

The relief maps also give a curvature estimate for free: the second difference of depth. Edges and creases are where paint chips first, so impacts can bias gouges and flakes towards them.

## 4. Strokes

A stroke stays a small record in the model frame. Saves, replays and retired traffic cars keep using `damage.scratches`.

| Field | Today | Adds |
| --- | --- | --- |
| `k` | Kind: scrape, scuff, gash. | `slide` (rollover abrasion), `kerb`. |
| `a`, `b` | Ends (a scrape's path; an impact's point). | An impact also stores `b = a + slide × 5 cm`, so its gouges know their direction. |
| `n`, `w`, `s` | Normal, width, strength. | — |
| — | — | `h0`, `h1`: height range of the contacting body in the model frame (wall top, rail band, other car's body). |
| — | — | `c`: transfer colour as 24-bit RGB, 0 for none. It comes from the other car's paint or the surface type. |

The painter writes a coarse **field**, not lines. It is at 1–2 cm per texel and stores R scuff, G gouge, and BA as direction × coherence. The shader draws the fine lines procedurally at any scale (section 5). An optional second texture, at half resolution, holds transfer colour and amount on HIGH and MEDIUM.

## 5. The shader (implemented in A3e)

- **Lines.** Fine lines are procedural, in model-frame metres. There are two families: hairlines (4 mm cells) and deep gouges (14 mm cells). Their direction is snapped to 15° bins, and the two nearest bins are blended. Coherence sets the run length: long for scrapes, short and chaotic for impacts. Lines are antialiased from screen derivatives. Their inside (metal core, groove normal) appears only once the line is at least about 1.5 px wide, so lines never dot or shimmer.
- **Pressure streaks.** Broad streaks of heavier and lighter wear (about 6 cm across) vary the scuff inside a band. This is what still reads as streaks at chase distance, where single lines have blurred into their mean.
- **Layers.**
  - Haze and hairlines raise roughness and kill clear coat.
  - Deep lines show primer.
  - Gouge cores turn to bare metal, which has low roughness and a groove normal for the glint.
  - Halos darken the edges.
  - Albedo moves only a little, and nothing goes to pure white.
- **Cost.** The mask texture is sampled once. When it is empty, nothing else runs. A clean car is unchanged pixel for pixel.

## 6. The paint it relies on

1. **Car reflections** (`extensions/vehicle/reflections.js`, implemented). A small procedural surround: the sky the player sees, deeper towards the zenith with a soft glow around the sun; two rows of facades at the horizon, lit by the sun and the sky, with windows that mirror the sky by day and glow at night; the street below. It is drawn into a 128² cube and prefiltered with PMREM into one fixed-size texture, set as `envMap` on every car material outside the cabin (`REFLECTION_SKIP` keeps leather, carpet, displays, cavities and engine bays out), so the rest of the city is unchanged. `specularOnlyEnvironment(THREE)` removes the environment's diffuse term from the shader chunk once at start-up: the hemisphere light stays the diffuse sky, and the surround only adds reflections. The game redraws it when the sky, hemisphere, sun, lit windows or fog change enough to show (at most four times a second). The texture object never changes, so a car material compiles once with it. Without it, a car had no reflected light at all: chrome and machined rims rendered near black, metallic paint went flat and a scuff had no reflection to break.
2. **Shared car paint.** It has layers for clear coat (orange peel on HIGH), a colour coat with metallic flake normal (procedural, HIGH and MEDIUM), primer and bare metal. A material "substrate" (paint over steel, paint over plastic, bare plastic, chrome, glass, rubber) decides what the deep layers look like, using the material and node names the models already have (`Paint`, `Bumper_*`, `Trim_*`, `Plastic_*`).
3. **Baked AO and curvature**, which `vehicle_model_spec.md` already asks for. Dirt settles in crevices and in old scratches, and chips start on edges. Relief maps provide a curvature fallback until the generators bake it.
4. **Crease cracks.** The crumple deformer knows where metal bent. It writes a per-vertex strain value alongside the dent, and the shader cracks and flakes the clear coat where strain is high. Crash marks then follow the dent on any model.

## 7. Tiers

| | HIGH | MEDIUM | LOW | MINIMAL |
| --- | --- | --- | --- | --- |
| Field mask per damaged car | 512² | 384² | 256² | 128² |
| Line families / direction bins | 2 / 2 | 2 / 2 | 2 / 1 | 2 / 1 |
| Groove normals | yes | yes | no | no |
| Relief gate | yes | yes | half-space | half-space |
| Transfer colour | texture | texture | per stroke, averaged | no |
| Reflections | 128 PMREM | 128 PMREM | 128 PMREM | 128 PMREM (one texture fetch per car pixel; one program set for every tier) |

Shader programs are prewarmed, so the program count stays constant. A hit costs a CPU repaint of the stroke's bounding box (under 0.5 ms for a scrape band on HIGH), and a growing scrape repaints at the 90 ms upload cadence.

## 8. Phases

| Phase | Content | Status |
| --- | --- | --- |
| A3e-1 | Field mask, procedural lines, layered look, accumulation, tier detail, CPU paint speed-up. Impacts are small and local, with gouges along the slide. | committed; visual gate pending |
| A3e-2 | Relief maps (sync or load), proud test in the painter, relief gate in the shader. Impacts become small, local and aligned with the slide. | next |
| A3e-3 | Car–car contact bands from both reliefs, multiple streaks from protrusions, the bite where contact starts, `h0`/`h1` heights. | |
| A3e-4 | Transfer colour (stroke `c`, second texture on HIGH and MEDIUM). | |
| P-1 | Car reflections (PMREM, car materials only, tiered, follows time of day). | |
| P-2 | Shared car paint with substrates, flake and orange peel. Crease strain cracks from the crumple deformer. | |
| P-3 | Baked AO and curvature in the Blender generators (spec). The A8 lane owns the generators and is rebuilding all five cars with real automotive surfacing; OpenCity `docs/P6A_DAMAGE_NOTES.md`, "Mesh requirements for A8", lists what paint and scratches need from the meshes. | A8 |
| V | One scripted player smoke per event (sideswipe, wall, guardrail, pole, corner, bump, rollover, kerb) on all tiers and models, with close, mid and chase shots and a clean-car A/B. | |
