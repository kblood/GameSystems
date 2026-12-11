# Weapons audit (OpenCity, GameSystems, BladeArena) - December 2026

This audit covers every weapon made for OpenCity or used by it, plus the related weapons in BladeArena and the other
GameSystems consumers. It is the starting point for the weapons upgrade on branch `feature/weapons-upgrade`. What
changed, and how to use it, is in `docs/WEAPONS.md`.

**Method.**

- Triangle and draw-call numbers are measured from the GLB files (`extensions/weapons/tools/manifest.mjs`).
- Positions come from `export/weapons/validation.json`.
- The visual verdicts come from screenshots and renders that were looked at. OpenCity's W2 library contact sheet
  (`OpenCity/docs/evidence/w2/library_contact-sheet.jpg`) shows the state before this work. The contact sheets from this
  lane are listed in section 4.
- The code was read in:
  - OpenCity `src/` (police and combat, grenades, melee, sync);
  - GameSystems `extensions/weapons` and `scripts/bpy/weapons`;
  - BladeArena `tools/blender`, `assets/weapons` and `src/sim/weapons.js`.

## 1. Where weapons live

| Place | What is there | Generic or project-specific |
| --- | --- | --- |
| GameSystems `extensions/weapons` + `export/weapons` | One catalog (`gamesystems.weapons.v1`): 25 weapons, 17 attachments and finishes. GLBs at LOD0 and LOD1, built by `scripts/bpy/weapons` | Generic: the shared library |
| OpenCity | Vendors the library through `tools/sync.mjs` (GLBs into `public/weapon-assets`, code into `vendor/extensions/weapons`). Police use the Kestrel. Grenades and melee are handled in OpenCity's own code | Integration is project-specific; see section 3 |
| BladeArena | Its own sword generator (`tools/blender/make_short_sword.py` + `make_weapons.py`), 7 swords plus a short-sword alias, and parry profiles in `src/sim/weapons.js`. Not a git repository | Project-specific until this lane (now ported to GameSystems) |
| ZombieGame | Its own box pistol, a flamethrower and the only molotov. GLB licences are not documented | Project-specific; not part of this lane, see section 5 |
| NightfallContracts / NightfallGodot / WebXR-interaction | Their own procedural weapons or catalogs. The Godot catalog is generated from GameSystems (`tools/godot-catalog.mjs`) | Partly generic |
| GameSystems `audio/gunshots` | 84 procedural CC0 gunshot oggs used by `extensions/gunshot-audio` | Generic |
| Unity (`GameSystems/unity/Packages`) | No weapons package (only core, cover, crowd, missions, traffic, vehicles, weather) | Missing |

## 2. Per-weapon audit (state before the upgrade)

LOD0 and LOD1 are given as triangles, with draw calls (glTF primitives) in brackets. Firearm materials are the
texture-free role materials.

| Weapon | Class | LOD0 tris (draws) | LOD1 tris (draws) | Materials / textures | Verdict |
| --- | --- | --- | --- | --- | --- |
| kestrel | pistol | 7,172 (13) | 2,288 (13) | 5 roles, no textures | Blocky kitbash slide and frame; flat uniform grey; correct sockets |
| pipit | pistol | 5,420 (13) | 1,762 (13) | roles | Same look as the Kestrel |
| morrow | pistol | 10,702 (14) | 3,366 (14) | roles | Better silhouette, still flat |
| vesper | revolver | 7,938 (12) | 2,464 (12) | roles | Acceptable silhouette, flat |
| harrier | smg | 17,982 (15) | 5,388 (15) | roles | Detailed geometry, flat material |
| brant | shotgun | 15,378 (10) | 4,610 (10) | roles + walnut | Plain; wood without grain |
| tern | carbine | 15,676 (17) | 4,260 (15) | roles | Flat |
| corvid | assault rifle | 10,672 (21) | 3,341 (21) | roles | Looks like the Osprey (W2 notes, section 7) |
| osprey | battle rifle | 12,908 (21) | 4,011 (21) | roles | Looks like the Corvid |
| rook | marksman | 18,124 (15) | 4,944 (15) | roles + walnut | Flat |
| heron | sniper | 9,324 (13) | 2,937 (13) | roles | Flat |
| auk | lmg | 22,220 (14) | 6,663 (14) | roles | Heaviest held asset; flat |
| pip | grenade | 2,916 (5) | 800 (5) | roles | OK. In OpenCity the thrown grenade is an olive cylinder, not this GLB |
| shear | knife | 3,172 (5) | 1,268 (5) | roles | **Worst asset**: blocky handle, a flat slab blade with no grind or edge, no texture. **Rebuilt** |
| bat | blunt | 2,722 (2) | 540 (2) | 2 roles | Plastic-looking lathe body; tape is a flat band. **Rebuilt** |
| crowbar | blunt | 1,628 (2) | 208 (2) | roles | Good hex-bar geometry, but the shaft is white `Paint_ivory`. **Re-surfaced** |
| pipe | blunt | 3,008 (3) | 744 (3) | roles | Good geometry (bore, threads, elbow), but the tape is white `Paint_ivory`. **Re-surfaced** |
| dagger | blade | 8,824 (1) | 944 (1) | 1 baked material | Good (BladeArena pipeline) |
| gladius | blade | 8,568 (1) | 788 (1) | 1 baked material | Good |
| short_sword | blade | 10,672 (1) | 932 (1) | 1 baked material | **A duplicate of the arming sword** (identical mesh, 1.22 m); BladeArena kept it as an alias. **Fixed** |
| arming_sword | blade | 10,672 (1) | 932 (1) | 1 baked material | Good |
| longsword | blade | 10,512 (1) | 904 (1) | 1 baked material | Good |
| saber | blade | 11,528 (1) | 1,064 (1) | 1 baked material | Good |
| rapier | blade | 9,960 (1) | 1,248 (1) | 1 baked material | Good |
| falchion | blade | 8,688 (1) | 956 (1) | 1 baked material | Good |

**Model quality.**

- Scale is real metres and the origin and grip convention is consistent: W1, -Z forward, sockets at real landmarks.
  This is the library's strength.
- The weakness is the look. Every firearm is texture-free flat PBR (finish recolours only) with no wear, no machining
  marks and no normal map, so up close it reads as grey boxes.
- The knife and the bat are the poorest assets of all.
- The blades are the best-looking weapons in the ecosystem.

**LODs.**

- Firearm LOD1 is a 30% collapse that keeps every primitive, so the draw calls stay the same (10-21).
- No weapon had a far LOD, and nothing was culled. A crowd of ten armed NPCs cost about 98,500 triangles and 81 draw
  calls close up. At 60 m and beyond they still cost 22,945 triangles and 80 draw calls.

**Animation and grip.**

- The sockets exist (`grip_primary`, `grip_support`, `grip_reverse`, contact points, magazine and mechanism parts).
- OpenCity uses the firearm sockets. Melee weapons hang on the wrist and play fist animations. The weapon-pose swing and
  block API is unused, and there is no parry outside BladeArena.
- `grasp` has no weapon grips. Hit reactions and gore are weapon-agnostic.
- The vertical grip has a position but no rotation, and extended magazines are stretched (W2 notes, section 7).

**Sound.**

- The gunshot banks are good: procedural, CC0, per profile.
- These are missing everywhere:
  - melee swing;
  - per-material melee impact;
  - casings (defined but never played);
  - grenade pin;
  - flamethrower;
  - revolver and shotgun reload foley.
- OpenCity police hard-code the `'pistol'` sound.

**Damage and balance data.**

- The catalog has complete firearm stats.
- OpenCity police ignore them: a flat 8 damage. The legacy `profiles.js` duplicates the stats.
- The grenade blast numbers are hard-coded in OpenCity's `index.js`.
- Melee scales (damage, reach, speed, thrust, cut, balance) are in the catalog. Parry profiles existed only in BladeArena.

## 3. What changed in this lane (`feature/weapons-upgrade`)

See `docs/WEAPONS.md` for formats and use.

1. **Weapon manifest** (`gamesystems.weapon-manifest.v1`, `export/weapons/manifest.json`). It covers:
   - LODs measured on the files;
   - anchors, including an estimated ejection port flagged `derived`;
   - the W1, blade-up and Unity frames;
   - mass and balance;
   - damage, parry and speed scales;
   - sound ids;
   - licence and credits;
   - the tiers with their measured cost.

   It is engine-neutral, so three.js, Godot and a Unity importer all read the same file.
2. **BladeArena sword pipeline ported upstream** (`tools/blender/weapons/blades`). It is CC0, keeps BladeArena's
   conventions, adds a 300-triangle LOD2, makes the short sword a real 0.68 m sword, and puts the parry and duel profiles
   in the catalog.
3. **Knife and bat rebuilt; crowbar and pipe re-surfaced** with `tools/blender/weapons/props/make_melee_prop.py`:
   - The knife and bat are new geometry.
   - The crowbar and pipe keep the W2 geometry from `src/weapons/props/*_geometry.glb`.
   - All four have baked PBR, three LODs, one draw call per LOD, and the same socket positions as before. The white
     `Paint_ivory` tape and shaft are gone.
4. **LOD2 for every weapon.** Authored for the blades and props; generated for the rest by `make_lod2.py` (palette atlas,
   one draw call).
5. **Tiers** HIGH, MEDIUM, LOW and MINIMAL, with numbers (section 4).
6. **Credits** (`export/weapons/CREDITS.json`), tests (`webxr-demo/tests/weapons-manifest.test.js`) and a contact-sheet
   renderer (`tools/blender/weapons/contact_sheet.py`).

## 4. Numbers and screenshots

### Rebuilt melee weapons (triangles / draw calls / bytes per LOD)

| Weapon | Before: LOD0 / LOD1 | After: LOD0 | LOD1 | LOD2 | Textures |
| --- | --- | --- | --- | --- | --- |
| shear (knife) | 3,172 (5) / 1,268 (5), no textures | 6,302 / 1 / 605 KB | 1,100 / 1 / 198 KB | 458 / 1 / 63 KB | 1024 / 512 / 256 px: base colour, ORM, normal (no normal at LOD2) |
| bat | 2,722 (2) / 540 (2) | 10,576 / 1 / 475 KB | 850 / 1 / 92 KB | 260 / 1 / 28 KB | same |
| crowbar | 1,628 (2) / 208 (2) | 1,628 / 1 / 336 KB (same geometry) | 700 / 1 / 136 KB | 200 / 1 / 40 KB | same |
| pipe | 3,008 (3) / 744 (3) | 3,008 / 1 / 498 KB (same geometry) | 1,000 / 1 / 290 KB | 280 / 1 / 72 KB | same |
| short_sword | duplicate of arming_sword, 1.22 m | 10,672 / 1, 0.87 m | 932 / 1 | 298 / 1 | 2048 / 512 / 256 px |

The LOD1 of the bat and the crowbar have more triangles than before, by design: they were 540 and 208, too coarse for a
held weapon at mid range. All the props have one draw call per LOD (before: 2-5).

### LOD2 for all 25 weapons

- The blades and props have authored LOD2s of 200-460 triangles.
- The firearms and the grenade have generated LOD2s of 239-1,960 triangles (auk 1,960, kestrel 675). Each is **one draw
  call** instead of 10-21.
- All three LODs of every weapon total 10.3 MB, 3.1 MB and 0.95 MB.

### Tiers: measured cost on this library

The crowd column is ten random library weapons on NPCs at a distance; triangles / draw calls.

| Tier | Held LOD | Held tris median / max | Held draws max | 10 at 10 m | 10 at 40 m | 10 at 100 m |
| --- | --- | --- | --- | --- | --- | --- |
| HIGH | 0 | 10,512 / 22,220 | 21 | 102,948 / 78 | 23,301 / 77 | 6,887 / **10** |
| MEDIUM | 0 | 10,512 / 22,220 | 21 | 23,301 / 77 | 6,887 / **10** | culled |
| LOW | 0 | 10,512 / 22,220 | 21 | 23,301 / 77 | 6,887 / **10** | culled |
| MINIMAL | 1 | 1,248 / 6,663 | 21 | 6,887 / **10** | culled | culled |

Before this work there was no LOD2 and no culling distance in the library. Ten weapons at 60-100 m cost 22,945
triangles and 80 draw calls; now they cost 6,887 triangles and 10 draw calls on HIGH.

MEDIUM and LOW cost the same triangles at these sample distances. They differ in:

| | MEDIUM | LOW |
| --- | --- | --- |
| Weapon shadows | held only | none |
| Texture cap | 1024 | 512 |
| Casing pool | 12 | 4 |
| Attachments drawn | yes | no |

The held draw-call maximum stays at 21 on every tier. Held firearms need fewer primitives at LOD0 and LOD1 (next steps).

### Screenshots looked at

The renders are from `tools/blender/weapons/contact_sheet.py` (Cycles CPU, through OpenCity `gpu-run.mjs`):

- `docs/evidence/weapons/props_detail.jpg`: knife, bat, crowbar and pipe, 3/4 view, LOD0, LOD1 and LOD2.
  - **Knife:** dark laminate scales with visible layers, pins, a lanyard hole, a satin blade with a visible grind line
    and edge bevel, and a finger guard. LOD1 holds up, with a faint streak in the blade's normal map. LOD2 is boxy but
    keeps the silhouette.
  - **Bat:** ash grain, lacquer, black spiral tape; good on all LODs.
  - **Crowbar:** chipped red enamel and forged steel ends; good. LOD2 has a soft highlight smear on the shaft.
  - **Pipe:** LOD0 is good (galvanised steel, cloth tape). LOD1 has some smearing on the tape. **LOD2 is poor**: the
    elbow is crumpled and the tape helix becomes texture noise. That is acceptable only because LOD2 starts at 45 m
    (HIGH) or 30 m (MEDIUM).
- `docs/evidence/weapons/lods_side.jpg`: Kestrel, Corvid and Brant (firearms, unchanged LOD0 and LOD1, new LOD2), and the
  short sword, arming sword and rapier.
  - The firearms are still flat grey blocks.
  - Their **existing** LOD1 has smeared shading from the decimation (dark reflective patches on slide and receiver); the
    generated LOD2 inherits it.
  - The swords are consistent across all three LODs, and the short sword is now clearly shorter than the arming sword.
  - The pistol cells are cropped at the top. The renderer framed by length only, which has since been fixed in
    `contact_sheet.py`; the sheet was not re-rendered.
- `docs/evidence/weapons/lods_side_first_build.jpg`: the first build, kept as evidence of two bugs that were found and
  fixed:
  - The knife's LOD2 bake was black where rays missed, and the pipe tape's LOD1 was noise. The bake rays and cage now
    scale with the decimation error.
  - The renderer was over-exposed: a 0.04-albedo polymer rendered light grey. The lights were reduced.


## 5. Next steps (not done in this lane)

**Firearm look (largest remaining gap).** The pistol, rifle and shotgun still use flat role materials. Two options need
the owner's decision:

- **(a)** Per-weapon baked atlases like the props. This gives the best look but loses the cheap finish recolouring,
  because finishes then need texture variants or a tint mask.
- **(b)** Keep the role materials and add a shared greyscale detail and normal atlas (machining, wear, stippling) per
  role, tinted by the finish colour. This keeps finishes and costs one extra texture set for the whole library.

Option (b) is the recommendation. It fits "cheap and switchable", and the HIGH tier could enable the detail maps while
LOW and MINIMAL drop them.

**Firearm draw calls.** LOD0 and LOD1 have 10-21 primitives. Merging the static parts per material at LOD1 (the moving
parts stay separate) would bring LOD1 to about 5-8 draw calls.

**Pipe LOD2 and the firearm LOD1 shading.**

- Give the pipe's LOD2 its own simplified mesh (straight tube, elbow and a tape sleeve) instead of a collapse of the helix.
- Recompute the normals of the firearm LOD1s after decimation (or rebuild them per part), so the shading smears go away.

**Envmap-black metals.** The firearm role `Steel_bead_blast` is base 0.19 with metallic 0.88, and `Steel_machined` is
0.38 with 0.95. Without an environment map these render nearly black in three.js. The props and blades follow the
BladeArena rule (base 0.5-0.7, metallic 0.82 or lower). Raise the role values, or give OpenCity a small PMREM
environment.

**Corvid and Osprey look-alike** (W2 section 7). Give them a distinct handguard, stock and magazine.

**Ejection port.** Author `attach_ejection_port` in the firearm designs instead of the derived estimate.

**Sound.** Melee swing, impact and parry banks, casings, grenade pin, and reload foley:

- CC0, generated procedurally like `audio/gunshots`;
- the ids are already in the manifest (`melee-swing-*`, `melee-impact-*`, `melee-parry-*`, `casing-tap`, `grenade-pin`).

**OpenCity integration** (OpenCity code, not the library):

- police should read damage and sound from the catalog, not the flat 8 and `'pistol'`;
- grenades should use the `pip` GLB and catalog blast numbers;
- melee should use weapon-pose swing and block with parry from the manifest;
- LOD2 for NPC weapons at a distance via `pickLod`;
- `tools/sync.mjs` syncs from GameSystems **main**, so nothing reaches OpenCity until `feature/weapons-upgrade` is
  merged. After the merge, a plain sync brings:
  - the rebuilt knife, bat, crowbar, pipe and short sword;
  - `three-models.js` with LOD2 support;
  - the 25 `*_lod2.glb` files. The sync filter skips only `_lod1`; that is about 1 MB that OpenCity does not load yet.

  Its weapons filter should also copy `manifest.json` and `CREDITS.json` (today it copies `*.glb` and `validation.json`).
  The held placement does not move, because the socket positions are unchanged except the knife's `contact_edge` and
  `contact_tip`, which now sit on the real edge and tip.

**Unity.** A `com.gamesystems.weapons` package with a manifest importer (`WeaponDefinition` ScriptableObjects, a
`LODGroup` from the tiers, anchors, URP material mapping). Docs: `docs/WEAPONS.md` section 5. This lane did not start
Unity work on purpose.

**ZombieGame flamethrower and molotov.** Undocumented licences. Rebuild them as CC0 library entries if OpenCity needs
them.

**Design sources.** The `.blend` files and texture sources of the 8 blades and 4 props are in the private asset-source
repository (`$OPENCITY_ASSET_REMOTE`, `weapons/<id>/` with `ASSET.json`). The public repository keeps the GLB exports,
the generators and the two W2 geometry sources.
