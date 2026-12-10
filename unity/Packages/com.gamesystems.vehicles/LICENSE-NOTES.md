# com.gamesystems.vehicles licence notes

- All code here is original and MIT, like the rest of GameSystems: ports of `extensions/vehicle-dynamics`,
  `extensions/vehicle/dynamics-tuning.js` and `extensions/vehicle-damage` (both `index.js` and `crumple.js`).
- `JsMath.Hypot` reimplements the algorithm of V8's `Math.hypot` (scale by the largest magnitude, Kahan-compensated sum)
  so results match the browser build bit for bit; no V8 source is copied.
- The slice car tunings used by the tests come from `export/vehicles/*.vehicle.json` (GameSystems, MIT) via the goldens.
- No third-party or Asset Store content.
