# com.gamesystems.radio licence notes

- All code here is original and MIT, like the rest of GameSystems. It ports OpenCity's own MIT JS: `src/game/sound/radio-schedule.js`
  (manifest validation, the live schedule) and the tuning of `src/game/sound/radio.js` (the dial ring, the per-car memory).
- The shuffle's generator is the public-domain mulberry32 (Tommy Ettinger); `HashText` is FNV-1a.
- No assets. OpenCity's stations (ACE-Step v1 output, Apache-2.0, with their provenance) stay in the host game.
