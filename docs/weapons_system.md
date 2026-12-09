# Weapons system (W2)

One library of original weapons, attachments and finishes for every GameSystems consumer. Code and data live in
`extensions/weapons/` (see its README for the API and the asset contract); models are built by Blender scripts and
exported to `export/weapons/`. This page covers how the pieces fit, how to add a weapon, the licence audit, and how
each existing game moves onto the library.

## Single source of truth

```
scripts/bpy/weapons/designs/<id>.py ──build.py──▶ src/weapons/<id>.blend
                                                  export/weapons/<id>.glb, <id>_lod1.glb, <id>.report.json
                                                  export/weapons/attachments.glb (every mountable part, one root each)
                                    collect-reports.mjs ▶ export/weapons/validation.json (sockets, parts, triangles)
extensions/weapons/catalog.json ──godot-catalog.mjs──▶ godot/addons/gs_weapon_catalog/weapons.catalog.json
                                 ──validate.mjs──▶ schema + licence + trademark check, GLB report vs catalog
catalog.json (repo root) ── one entry per GLB: file, lod1, blend, licence, provenance
```

- `extensions/weapons/catalog.json` is the only hand-edited weapon data: ammunition, classes (slot, handling, W1
  animation class), weapons (dimensions, mass, firearm or melee or throwable stats, sockets the GLB must carry,
  compatible attachment slots, finish set, provenance, licence), attachments (slot, stat modifiers, model root) and
  finishes (colour, metalness and roughness per material role).
- The Godot catalog is generated; `node extensions/weapons/tools/godot-catalog.mjs --check` fails when it is stale.
  Godot games take it with `python godot/tools/sync_addons.py <game> gs_weapon_catalog`.
- Web games vendor `extensions/weapons/` and copy `export/weapons/*.glb` (LOD0 plus `attachments.glb`) and
  `validation.json` with their sync script. OpenCity's `tools/sync.mjs` does this and records the GameSystems commit
  in `vendor.lock.json`.

## Build and check

```powershell
# one weapon (LOD0 + LOD1 + .blend + report), with look-target renders
C:/Tools/Blender/blender.exe -b --factory-startup -t 4 -P scripts/bpy/weapons/build.py -- --only tern --look-target docs/evidence/w2 --views three-quarter,side
# every weapon and the attachment library
C:/Tools/Blender/blender.exe -b --factory-startup -t 4 -P scripts/bpy/weapons/build.py
# mount parts on a weapon and check every part touches its socket (no floating, no deep intersection)
C:/Tools/Blender/blender.exe -b --factory-startup -P scripts/bpy/weapons/fitcheck.py -- --weapon tern --attach scope4,supp-rifle,vgrip,light --out docs/evidence/w2
node extensions/weapons/tools/collect-reports.mjs
node extensions/weapons/tools/godot-catalog.mjs
node extensions/weapons/tools/validate.mjs        # "Weapon library OK: 25 weapons, 17 attachments."
cd webxr-demo; node --test tests/weapons-*.test.js
```

`scripts/bpy/weapons/wlib.py` holds the shared modelling kit: materials by role, bevelled boxes and tubes, rails,
sockets, the `part_*` grouping, LOD decimation and the report. `designs/blades.py` converts the BladeArena blades and
reads them from `C:/Devstuff/GameDev/BladeArena/assets/weapons` (`SRC`); change that path to rebuild on another machine.

## Adding a weapon

1. Write `scripts/bpy/weapons/designs/<id>.py` with `wlib`, in W1 axes (metres, +Y up, -Z forward, sights on x = 0),
   at the real dimensions of its class. Name the sockets and parts as in the README's asset contract.
2. Add the catalog entry: class, `dimensions` (length, height, width, mass), stats, `sockets`, `slots` for
   attachments, `finishes`, `provenance` (`origin: original`, `source` script, `blend`) and `licence`.
3. Build it with `--look-target` and score the renders (below) before going further.
4. Run `collect-reports`, `godot-catalog`, `validate` and the tests; commit the script, `.blend`, GLBs, report,
   `validation.json`, both catalogs and the root `catalog.json` entry together.

## Visual rubric

Every new design is scored 1–5 on: realistic proportions for its class; attachments seat with no floating or deep
intersection (`fitcheck.py`); a silhouette that reads at game distance; consistency with the rest of the pack
(materials, bevel size, detail density); and originality (no real model's recognisable outline or markings). A 3 or
below on any line is reworked before the weapon ships. Evidence for W2 is in `docs/evidence/w2/` (look-target,
side and three-quarter renders, fit checks, the contact sheet).

## Attachments

| Slot | Parts | Effect (data only) |
| --- | --- | --- |
| optic | reddot, holo, scope4, scope8 | aim spread, aim time; scopes carry `magnification` and the overlay reticle |
| muzzle | supp-pistol, supp-rifle, brake, comp, choke | suppressors: sound kind, loudness, flash energy, range; brake and comp: recoil; choke: shotgun spread |
| under | vgrip, agrip | recoil, aim time; vgrip carries its own `attach_grip_support` |
| side | light, laser, combo | a light block (`kind`, colour, angle, range) the game turns into one persistent light and a beam |
| mag | extmag | capacity, reload time; the model stretches `part_magazine` along its insertion axis |
| stock | stock-brace, stock-precision | recoil, aim time; hides `part_stock` |

Parts mount by socket name with no offsets, so mounting never moves geometry by hand. Finishes recolour the shared
material roles: mounting a part or changing a finish never creates a new shader program, and `warmRoot()` puts every
part and every finish variant in front of the renderer once at load time.

## Licence audit (December 2026)

- Allowed licences: MIT (the owner's own code and models), CC0-1.0, CC-BY-4.0. `validateCatalog` rejects anything
  else and rejects names containing a real make, model or accessory brand (`TRADEMARK_WORDS` in `schema.js`).
- All 25 weapons and 17 attachments are MIT and original. Firearms, the grenade, the knife, the improvised melee
  weapons and every attachment are designed from scratch in `scripts/bpy/weapons/designs/`. Kestrel, Morrow, Tern,
  Rook and Shear are re-authorings of the owner's own Nightfall Contracts designs (`provenance.derivedFrom`); the eight
  blades are converted from the owner's BladeArena project.
- No third-party meshes, textures or sounds are used. Materials are texture-free PBR; the BladeArena blades keep their
  own baked textures, which are the owner's work.
- Names are fictional (birds for firearms, plain descriptions for parts) and carry no markings, logos or serials that
  imitate a real product.

## Migration notes

None of these projects has been changed by W2; each note says what moving it onto the library involves.

### OpenCity (done in W2)

`tools/sync.mjs` vendors `extensions/weapons` and copies the weapon GLBs to `public/weapon-assets/`. The game's
`src/game/combat/arsenal.js` wraps `createLoadout` and `resolveWeapon`; `weapon-view.js` uses `createWeaponModels`.
A held firearm's pose descriptor for the `weapon-pose` extension is `weaponDescriptor(entry, sockets)` with the
instance's `socketPosition()` for every `SOCKET_NAMES` socket, so mounted parts move the sight line and the support hand.
Save data moved to version 2 with a migration from the old two-gun arrays. See OpenCity `docs/W2_WEAPONS_NOTES.md`.

### NightfallContracts (WebXR, three.js)

`src/weapons/model.js` builds the Kestrel procedurally and `src/weapons/state.js` holds Kestrel-15 mechanics with
slide-rack and press-check states.

- Replace the procedural model with `createWeaponModels` and `export/weapons/kestrel.glb`. The GLB keeps the Nightfall
  names (`part_mechanism` for the slide, `part_magazine`, `part_trigger`, the `attach_*` sockets), so the grab and
  rack interactions can find the same nodes. Check `SLIDE_TRAVEL` against `firearm.mechanism_axis_local`.
- Keep the game's slide, rack and press-check mechanics in `state.js`; the library's `createWeaponState` is the
  simpler arcade model. Read capacity, interval and recoil from `resolveWeapon` so attachments apply.
- Add the vendor copy to the game's sync and the GLBs to its public assets.

### NightfallContractsGodot

`runtime/weapon_catalog_adapter.gd` loads `res://assets/weapons/catalog.json` with the `gs_weapon_catalog` addon.

- Sync the addon (`python godot/tools/sync_addons.py ../NightfallContractsGodot gs_weapon_catalog`); it now ships
  `weapons.catalog.json` generated from the shared catalog. Point `CATALOG_PATH` at
  `res://addons/gs_weapon_catalog/weapons.catalog.json`, or keep the game catalog and merge entries by id.
- Copy the GLBs it uses from `export/weapons/`. Sockets and `part_*` names match `catalog_firearm_model.gd` and
  `catalog_melee_model.gd`, which already read Nightfall names.
- Attachments are not in the Godot catalog format yet; mounting needs a Godot port of `three-models.js`
  `configure()` (find `attach_<slot>`, parent the part's root, hide `part_stock` or `part_sight_folding`).

### BladeArena

`src/sim/weapons.js` and `assets/weapons/weapons.json` describe the eight blades with their origin at the grip hold
point, blade along +Y.

- The library holds the same eight blades in W1 axes (blade along -Z, edge -Y), with `contact_*` sockets at the guard,
  edge and tip. To use them, either convert at load time with the inverse of the rotation in `designs/blades.py`
  (library to BladeArena: -Z to +Y, -Y to +X, +X to +Z), or keep BladeArena's own GLBs and read only names and masses
  from the catalog.
- Blade physics numbers (`bladeLength`, `radius`, mass) stay in BladeArena; the catalog's `melee` block holds only
  OpenCity's damage, reach and impulse scales.

### ZombieGame

`src/pistol.js` builds a procedural pistol with a laser module and holster logic for desktop and XR.

- Vendor `extensions/weapons` in `tools/sync.mjs` (`EXTENSIONS`) and copy `kestrel.glb` plus `attachments.glb`.
- Build the pistol with `createWeaponModels` and mount `laser` at `attach_side`: the part's `attach_emit` socket gives
  the beam origin that `pistol.js` now computes by hand. Its grip pitch for XR stays in the game.
- Optional: `createLoadout` for owned weapons and `createWeaponState` for ammunition.

## Known limits

- The Godot catalog does not carry attachments, finishes or throwables yet.
- Extended magazines stretch the stock magazine instead of using a modelled long magazine.
- The vertical grip's `attach_grip_support` gives a hand position but no hand rotation; W1's support-hand pose picks it
  up as a position target only.
