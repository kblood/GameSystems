# Weapons: asset manifest, LODs, quality tiers and engine consumption

`extensions/weapons` holds one catalog of original weapons (`catalog.json`, `gamesystems.weapons.v1`, documented in
`docs/weapons_system.md` and `docs/weapon_catalog.md`). This page covers the asset side added by the weapons upgrade:

- the **weapon manifest** (`export/weapons/manifest.json`, `gamesystems.weapon-manifest.v1`), which three.js, Godot and
  the Unity importer all read;
- the **three LODs** every weapon ships with;
- the **quality tiers** HIGH, MEDIUM, LOW and MINIMAL, with the numbers they cost;
- the **generators**: the blade pipeline ported from BladeArena, the realistic melee props, and the generic far LOD;
- **credits and licences**.

The state of every weapon before this work, and the remaining work, is in `docs/WEAPONS_AUDIT.md`.

## 1. The manifest

`node extensions/weapons/tools/manifest.mjs` writes `export/weapons/manifest.json` from three inputs:

- `catalog.json`;
- `export/weapons/validation.json`, which holds the socket positions and bounds measured in Blender;
- the GLB files themselves. Triangles, draw calls (glTF primitives), materials, textures and bytes are measured from each
  file's JSON chunk, so the numbers cannot drift from the assets.

`--check` fails if the committed file is stale. `webxr-demo/tests/weapons-manifest.test.js` runs the same check.

The file is generated: never edit it by hand. Change the catalog or the assets and run the tool again.

```jsonc
{
  "schema": "gamesystems.weapon-manifest.v1",
  "units": "metres, kilograms, seconds, radians",
  "frame": "w1: glTF space, +Y up, -Z forward (muzzle, blade tip, striking end), +X right; origin at the weapon root",
  "frames": { "w1": [...], "blade-up": [...], "unity": [...] },   // 3x3 row-major matrices from W1
  "tiers": { "HIGH": { "held": 0, "lod": [12, 45, 150], ..., "cost": {...} }, ... },
  "weapons": [{
    "id": "kestrel", "name": "Kestrel 9", "kind": "firearm", "class": "pistol", "slot": "sidearm",
    "animClass": "pistol", "hands": 1, "holster": "hip_right",
    "licence": "MIT", "provenance": {...}, "credits": "CREDITS.json#kestrel",
    "lods": [{ "level": 0, "file": "kestrel.glb", "triangles": 7172, "drawCalls": 13, "materials": 5, "textures": 0, "bytes": 412345 },
             { "level": 1, "file": "kestrel_lod1.glb", ... }, { "level": 2, "file": "kestrel_lod2.glb", "drawCalls": 1, ... }],
    "bounds": { "min": [...], "max": [...], "length": 0.19 },
    "anchors": { "grip_primary": { "position": [0, -0.027, 0.0127] }, "muzzle": {...},
                 "ejection_port": { "position": [...], "derived": true }, ... },
    "parts": ["part_mechanism", "part_magazine", "part_trigger"],
    "physics": { "mass": 0.78, "length": 0.19 },
    "firearm": { "ammo": "9mm", "capacity": 15, "damage": 24, ..., "mechanismAxis": [0, 0, 1], "magazineAxis": [0, 0.946, -0.326] },
    "sounds": { "shot": "pistol", "bank": "pistol", "mechanism": "slide", "loudness": 120, "casing": "casing-tap", "dry": "dry-fire" },
    "slots": { "optic": ..., "muzzle": ... }
  }, {
    "id": "rapier", "kind": "melee", ...,
    "physics": { "mass": 1.05, "length": 1.17, "balance": { "position": [0, 0, -0.09] } },
    "melee": { "kind": "blade", "damage": 0.9, "reach": 1.1, "speed": 1.0, "thrust": 1.35, "cut": 0.7, "length": 1.0, "duel": {...} },
    "parry": { "window": 0.25, "speed": 1.2, "recovery": 0.3, "strength": 0.8, "skill": 1.3, "cost": 0.24, "vsCut": 0.85,
               "riposteWindow": 0.65, "riposteDamage": 1.35, "thrustParry": "beat", "derived": false },
    "sounds": { "swing": "melee-swing-light", "impact": "melee-impact-blade", "parry": "melee-parry-steel" }
  }]
}
```

### Anchors

Anchors are the `attach_<name>` empties of the GLB, written as root-space positions in W1 plus an optional quaternion
`[x, y, z, w]`. The names follow the asset contract in `extensions/weapons/README.md`.

- **Firearms:**
  - `grip_primary` is the centre of the grip at middle-finger height;
  - `grip_support` is the support hand;
  - `muzzle` is the bore exit;
  - `ejection_port`: no current GLB authors this socket, so the manifest estimates it on the right side of the receiver
    at the mechanism socket and sets `derived: true`. A design that adds `attach_ejection_port` replaces the estimate;
  - `magazine_well`, `magazine_insert`, `mechanism`, `stock`, `sight_rear`, `sight_front`;
  - the mounting sockets `optic`, `under`, `side`, `stock_mount`.
- **Melee:**
  - `grip_primary`, `grip_support` and `grip_reverse` (knives and short blades; a half turn about X);
  - `contact_base`, `contact_edge` and `contact_tip`, which mark the damage capsule;
  - `holster`.
- **Aliases** accepted by `anchor(entry, name)`:

  | Alias | Anchor |
  | --- | --- |
  | `grip` | `grip_primary` |
  | `support` | `grip_support` |
  | `magazine` | `magazine_well` |
  | `ejection` | `ejection_port` |
  | `sight` | `sight_rear` |
  | `tip` | `contact_tip` |
  | `edge` | `contact_edge` |
  | `base` | `contact_base` |

### Frames

`toFrame(v, frame)` and `anchor(entry, name, frame)` convert positions from W1:

| Frame | Used by | Conversion from W1 |
| --- | --- | --- |
| `w1` | three.js and glTF; every exported GLB | identity |
| `blade-up` | the BladeArena generator and its sim (blade +Y, edge +X, flats ±Z, guard top y = 0.10) | `(x, y, z) -> (-y, -z, x)` |
| `unity` | Unity after glTFast import (left-handed: glTFast negates X) | position `(-x, y, z)`; quaternion `(x, -y, -z, w)` |

### LOD selection

`pickLod(entry, { distance, tier, held })` returns `{ level, file }`, or `null` when the weapon is culled at that
distance:

- A held weapon always uses the tier's `held` level.
- Otherwise the first LOD whose distance limit is at or above `distance` is chosen.
- If the asked level is missing, the next coarser level is used, then the next finer one.

### Parry and sounds

- `parryProfile(melee)` returns the explicit `melee.parry` block. The eight blades carry the profiles from BladeArena's
  `src/sim/weapons.js`.
- Weapons without such a block get BladeArena's mass and length formula (`derived: true`). Blunt weapons have a 15%
  shorter window and lower skill.
- `meleeSounds(melee)` names a swing weight class (`light` below 0.6 kg, `medium` below 1.2 kg, `heavy` from 1.2 kg), a per-kind impact and a
  steel or wood parry.
- Those sound ids are names only. `extensions/gunshot-audio` covers gunshots, but melee and foley banks do not exist yet
  (see the audit).

## 2. LODs

| LOD | Where it is used | Budget | Materials |
| --- | --- | --- | --- |
| 0 | First person, held, close NPCs | per design (blades 8.5-11.5k, firearms up to 22k) | firearms: texture-free role materials (one primitive per role); blades and props: one material with base colour, ORM and normal maps |
| 1 | Third person at mid range | about 30% of LOD0 for firearms; about 1k triangles for blades and props | as LOD0 |
| 2 | Far: crowds, pickups on the ground, at 45-150 m | 250-2,600 triangles | **one material, one draw call**: a palette atlas (firearms, improvised weapons) or a baked 256 px atlas (blades, props); no normal map |

LOD2 is authored for the blades and the new props: `<id>_lod2.glb`, with `model.lod2` and `model.lod2_authored: true`
in the catalog. Every other weapon gets it from `tools/blender/weapons/make_lod2.py`, which takes LOD1 and works like
this:

1. It merges every mesh into one and collapses it to 30% (at least 160 triangles).
2. It replaces the role materials with one material that samples an 8 × 8 texel cell per role from a tiny base-colour
   and ORM atlas (closest filtering).
3. It keeps the `attach_*` sockets under the root, so anchors are identical across LODs.

Moving parts are merged into the body at LOD2. At 45 m no slide or magazine animation is visible.

`createWeaponModels(...).prepare(ids, { lods: [0, 1, 2] })` and `instance(id, { lod: 2 })` load it in three.js.

## 3. Quality tiers

Tier settings are in `TIERS` in `extensions/weapons/manifest.js`. What each tier costs on this library is measured and
written into the manifest as `tiers.<name>.cost`. Run `manifest.mjs` to update both.

| Tier | Held LOD | LOD distance limits (m) for LOD0 / LOD1 / LOD2 | Weapon shadows | Max texture | Casings alive | Attachments drawn |
| --- | --- | --- | --- | --- | --- | --- |
| HIGH | 0 | 12 / 45 / 150 | all | 1024 | 24 | yes |
| MEDIUM | 0 | 6 / 30 / 90 | held only | 1024 | 12 | yes |
| LOW | 0 | 3 / 15 / 50 | none | 512 | 4 | no |
| MINIMAL | 1 | 0 / 8 / 30 | none | 256 | 0 | no |

The measured costs are in the "Numbers" section of `docs/WEAPONS_AUDIT.md`, copied from the manifest at the time of the
commit.

- `textures` (the "Max texture" column) is a cap for runtimes that resize on load. In Unity it is the texture import max size.
- Casings are the spent-case pool of `extensions/weapons`' consumers. OpenCity defines casings but does not spawn them yet.

## 4. Generators

All generators run headless in Blender 5.2 (`C:/Tools/Blender/blender.exe -b --factory-startup ...`). In the OpenCity
ecosystem every Blender job goes through OpenCity's `scripts/gpu-run.mjs`.

| Generator | Output | Notes |
| --- | --- | --- |
| `tools/blender/weapons/blades/build_blades.py` + `make_blade.py` | `build/blades/<id>_{high,low,lod2}.glb`, `blades.json` | BladeArena's sword pipeline, ported and generalised; see below |
| `tools/blender/weapons/props/make_melee_prop.py --id shear\|bat` | `build/props/<id>_{high,low,lod2}.glb` | Realistic melee props; see below |
| `scripts/bpy/weapons/build.py --only <ids>` | `export/weapons/<id>.glb`, `_lod1.glb`, `_lod2.glb`, `reports/<id>.json` | Imports the blade and prop builds (`designs/blades.py`, `designs/props.py`), adds W1 sockets and writes the library files |
| `tools/blender/weapons/make_lod2.py` | `export/weapons/<id>_lod2.glb` | Generic far LOD for the weapons without an authored one |
| `tools/blender/weapons/contact_sheet.py` | PNG contact sheet | Side and 3/4 views per LOD, with triangle and material counts |

### The blade pipeline

The blade pipeline is BladeArena's `make_short_sword.py`. It keeps BladeArena's conventions:

- blade along +Y, edge +X, guard top at y = 0.10, origin at the hold point;
- one material and one draw call per LOD;
- a high LOD of 8.5-11.5k triangles with a 2048 px atlas;
- a low LOD of about 1k triangles with a 512 px atlas and a normal map baked from the high LOD in Cycles.

It adds an LOD2 of about 300 triangles with a 256 px atlas and no normal map.

`build_blades.py` holds the eight blade designs with their parry profiles and duel overrides. The short sword is now a
real 0.68 m short sword. In BladeArena it was an alias of the arming sword.

`designs/blades.py` turns the blade-up frame into W1 and places the contact sockets on the measured edge and tip.

```sh
blender -b --factory-startup --python tools/blender/weapons/blades/build_blades.py          # all eight, or --only rapier
blender -b --factory-startup --python scripts/bpy/weapons/build.py -- --only dagger,gladius,short_sword,arming_sword,longsword,saber,rapier,falchion
node extensions/weapons/tools/collect-reports.mjs && node extensions/weapons/tools/credits.mjs && node extensions/weapons/tools/manifest.mjs
```

### The melee props

`make_melee_prop.py` models in W1 and builds each prop in four steps:

1. It builds the high mesh from parts with procedural materials: brushed and stonewashed steel, laminate scales, ash
   grain with scuffs, spiral grip tape.
2. It bakes those materials into one 1024 px atlas: base colour, ORM, ambient occlusion and a tangent normal map of the
   bump detail.
3. It collapses LOD1 to about 1k triangles and bakes it from the high mesh at 512 px.
4. It collapses LOD2 to about 300 triangles and bakes it at 256 px, without a normal map.

Steel stays at base colour 0.5-0.7 and metallic 0.82 or lower, so it never renders black without an environment map.

`designs/props.py` imports the result and authors the sockets at the positions the old designs used, so held placement
in games does not move. The old designs are kept as `designs/_shear_nightfall.py` and `designs/_bat_v1.py`. Files that
start with `_` are not built.

### Design sources

The `.blend` design sources of new generators are written to `build/**/src/` (ignored by git). They go to the private
asset-source repository (`$OPENCITY_ASSET_REMOTE`, folder `weapons/<id>/`), not to this public repository. Everything can
be rebuilt from the generator scripts. The existing `src/weapons/*.blend` files stay as the public example sources.

## 5. Unity

There is no Unity weapons package yet. OpenCity's Unity client should consume these files as they are:

1. **Import.** Copy `export/weapons/*.glb`, `manifest.json` and `CREDITS.json` into the package (for example
   `com.gamesystems.weapons/Runtime/Weapons~` or a `StreamingAssets` folder) and import the GLBs with glTFast. glTFast
   imports them in Unity's left-handed frame: the muzzle stays toward -Z in the asset's local space and +X becomes the
   left side. The manifest's `unity` frame does exactly that conversion, so anchors line up with the imported meshes. Use
   `anchor(entry, name, 'unity')` in tools, or the same rule in C#: position `(-x, y, z)`, quaternion `(x, -y, -z, w)`.
   - If the package uses Unity's FBX path instead (exported from Blender with "Apply Transform"), the same rule applies
     after the importer's axis conversion. Check with `muzzle.z < grip_primary.z`.
2. **ScriptableObject per weapon.** A small editor importer reads `manifest.json` and creates one `WeaponDefinition`
   asset per entry, holding:
   - the three LOD prefabs (as a `LODGroup` with screen-relative heights computed from the tier distances and the
     weapon's bounds);
   - anchor transforms as child empties (glTFast keeps the `attach_*` nodes, so the importer can also read those
     directly; the manifest is the cross-check);
   - mass and balance for the `Rigidbody` (`centerOfMass` = balance position converted to the Unity frame);
   - damage, parry and speed scales, and sound ids mapped to `AudioClip` banks.
3. **Tiers.** Map HIGH, MEDIUM, LOW and MINIMAL to `QualitySettings` levels:
   - `LODGroup` distances or `QualitySettings.lodBias` from `tiers.<name>.lod`;
   - shadow casting per renderer from `shadows`;
   - `QualitySettings.globalTextureMipmapLimit` from `textures`;
   - the casing pool size from `casings`.
4. **Materials.** LOD0 and LOD1 of the firearms use the seven role materials, which are texture-free: one URP/Lit
   material per role, recoloured by finish. The blades, props and every LOD2 carry baked base colour and ORM textures:
   - ORM is glTF's packing (R occlusion, G roughness, B metalness). URP/Lit needs it remapped. glTFast's
     `Shader Graphs/glTF-pbrMetallicRoughness` reads it directly; otherwise repack to URP's mask map, where R is
     metallic, G is occlusion and A is smoothness (1 - roughness).

Doing this importer is Unity work, which this lane did not start (see the audit's next steps).

## 6. Credits and licences

`node extensions/weapons/tools/credits.mjs` writes `export/weapons/CREDITS.json` from the catalog's `provenance` and
`licence` fields. For every asset it records the title, licence, author, origin, source, what it was derived from, the
changes and the files.

- The blades and the new props are CC0-1.0. The other weapons stay MIT, as before.
- Every design is original and fictional. `validateCatalog` rejects names that contain a real make, model or accessory
  brand.
- Games should copy `CREDITS.json` next to the GLBs. OpenCity's `tools/sync.mjs` copies `export/weapons/*.glb`; the
  JSON files need adding to its copy list (see the audit).
