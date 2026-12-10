# com.gamesystems.crowd licence notes

- All code here is original and MIT, like the rest of GameSystems: ports of the OpenCity browser build's crowd
  (`src/systems/population/{index,motion}.js`, the scheduler slice of `src/systems/scheduler/index.js`, the civilian walkers of
  `src/game/combat/pedestrians.js`, `src/game/people/appearance.js`, `src/game/city/districts.js`, all MIT) and of
  `extensions/ai/{steering,world,math}.js` (GameSystems, MIT). The conversations follow `src/game/social/index.js` (MIT).
- `JsMath.Hypot` reimplements the algorithm of V8's `Math.hypot` (scale by the largest magnitude, Kahan-compensated sum)
  so results match the browser build bit for bit; no V8 source is copied.
- The test goldens are generated from that JS by `unity/dotnet/GameSystems.Crowd.Tests/Goldens/generate.mjs`; the walk graph
  in them is procedural (OpenCity `real-graph.js`, seed 1704).
- The colour tables (skin tones, hair, palettes) are OpenCity's own values. No third-party or Asset Store content.
