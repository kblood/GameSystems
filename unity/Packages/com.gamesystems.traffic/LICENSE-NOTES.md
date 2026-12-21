# com.gamesystems.traffic licence notes

- All code here is original and MIT, like the rest of GameSystems: ports of the OpenCity browser build's traffic core
  (`src/systems/traffic/{model,signals,graph,actuated,index}.js`, `src/systems/scheduler/index.js`, MIT) and of
  `extensions/traffic-signals/controller.js` (GameSystems, MIT).
- `JsMath.Hypot` reimplements the algorithm of V8's `Math.hypot` (scale by the largest magnitude, Kahan-compensated sum)
  so results match the browser build bit for bit; no V8 source is copied.
- The test goldens are generated from that JS by `unity/dotnet/GameSystems.Traffic.Tests/Goldens/generate.mjs`; the lane
  graphs in them are procedural (OpenCity `real-graph.js`, `lane-graph.js`).
- `CarjackOdds` (0.13.0, stealing a car with its driver in it) is an original rule set for the Unity client; it ports no browser code.
- No third-party or Asset Store content.
