# com.gamesystems.vehicles licence notes

- All code here is original and MIT, like the rest of GameSystems: ports of `extensions/vehicle-dynamics`,
  `extensions/vehicle/dynamics-tuning.js` and `extensions/vehicle-damage` (both `index.js` and `crumple.js`).
- `JsMath.Hypot` reimplements the algorithm of V8's `Math.hypot` (scale by the largest magnitude, Kahan-compensated sum)
  so results match the browser build bit for bit; no V8 source is copied.
- The slice car tunings used by the tests come from `export/vehicles/*.vehicle.json` (GameSystems, MIT) via the goldens.
- `Runtime/Unity` (0.2.0) is original MIT code: the PhysX adapter for the ported solver, written for OpenCity Unity lane U5.
- No third-party or Asset Store content.
- `Runtime/Core/CarBurn.cs` (0.7.0) is original MIT code: the engine stages, fire fuse and wreck of `extensions/vehicle-damage/index.js`
  carried on to the fuel tank leak, the explosion and its falloff, written for OpenCity Unity lane car-damage.
- `Runtime/Core/CarPanels.cs` and `Runtime/Core/CarSeats.cs` (0.8.0) are original MIT code: the panel, ride-seat and escape rules of OpenCity
  `src/game/vehicles/index.js` and `interaction.js`, written for OpenCity Unity lane doors-passengers.
- The tail-lid and daytime running lamp channels of `Runtime/Unity/CarkitVisual.cs` (0.10.0) are original MIT code, written for OpenCity Unity lane night-manifest.
