# com.gamesystems.weapons licence notes

- All code here is original and MIT, like the rest of GameSystems. `WeaponJson` is a copy of `GameSystems.Missions.MissionJson`.
- The camera numbers are OpenCity's own MIT `src/game/camera.js` (follow camera and AIM_* constants, `zoomedFov`).
- The manifest schema is GameSystems' own (`extensions/weapons/tools/manifest.mjs`). No assets here: the weapon GLBs stay in
  `export/weapons/` (every design original and fictional, MIT or CC0-1.0, see `export/weapons/CREDITS.json`); a host copies
  the ones it ships.
- `FirearmState` ports GameSystems' own MIT `extensions/weapons/state.js`; `GunshotMix` ports `extensions/gunshot-audio/mix.js`;
  `RecoilState` and `ShotCone` follow OpenCity's MIT `src/game/combat` (index.js recoil, arsenal.js shotSpread/firePellet).
  No audio here: a host plays the CC0 layer files of `audio/gunshots/` (procedural, `audio/synth_gunshots.py`).
