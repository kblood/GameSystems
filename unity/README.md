# GameSystems for Unity

Engine-free C# kits for the OpenCity Unity client (`kblood/OpenCityUnity`), following the `godot/` pattern. The JS
extensions stay the source of truth; these are ports with goldens generated from the JS.

```
unity/
  Packages/com.gamesystems.<kit>/
    package.json
    Runtime/Core/      asmdef with noEngineReferences: true; plain C# (double maths, no Burst, no Unity.Collections)
    Runtime/Unity/     the Unity adapter (MonoBehaviours, Burst jobs), when the kit has one
    Tests/             goldens generated from the JS exports
    LICENSE-NOTES.md
  dotnet/<Kit>/        hand-written SDK-style project (netstandard2.1, C# 9 like Unity) globbing Runtime/Core/**/*.cs
  dotnet/<Kit>.Tests/  NUnit tests over it, run with `dotnet test` (no editor, no Unity licence)
```

The `dotnet/` projects live outside the packages, so Unity never sees them. The "never commit `*.csproj`" rule of the
Unity repo applies to Unity-generated project files only.

## Kits

| Kit | What | Test |
|---|---|---|
| `com.gamesystems.core` | `Mulberry32` (bit-exact with `extensions/world-layout/geometry.js`), `OriginShift` (768 m floating-origin bookkeeping in doubles), `JsFrame` (JS right-handed world to Unity left-handed: negate x, yaw to -yaw) | `cd unity/dotnet/GameSystems.Core.Tests && dotnet test` |
| `com.gamesystems.vehicles` | `ChassisSolver` (solver.js `stepChassis`: raycast suspension, gearbox, Pacejka-lite tyres, static hold; HIGH/MEDIUM/LOW tiers), `TireModel` (tyre damage states), `VehicleDamage` (zones, impact damage, engine stages), `Crumple`/`CrumpleMath` (dent maths), `ReferencePhysics` (the JS test physics) | `cd unity/dotnet/GameSystems.Vehicles.Tests && dotnet test` |
| `com.gamesystems.weather` | `WeatherSystem` (port of `extensions/weather/core.js`: kinds, blending, seeded schedule, wind, wetness, puddles, snow, ice, lightning and thunder, checkpoints that load browser saves), `DayClock` / `SkyClock` (the day clock and the sun/moon maths of `extensions/sky/clock.js`), `SkyLighting` (`extensions/sky/core.js` `skyLighting`) | `cd unity/dotnet/GameSystems.Weather.Tests && dotnet test`; goldens for seeds 1, 1704, 20261209 from `Goldens/generate.mjs` (agree to about 1e-15 relative, checked at 1e-12) |
| `com.gamesystems.missions` | `MissionEngine` (port of `extensions/missions/index.js`: the timed objective, clear hold, limits, condition and timeout failures, events, browser-compatible checkpoints), `MissionRunner` (`extensions/missions/runner.js`, lifted from OpenCity's C1 runner: objectives in order, checkpoint retry, cancel), `Objectives.Evaluate` (go, enter, deliver, follow, chase, escape, loseWanted, eliminate, survive; V8 `Math.hypot`), `MissionOutcomes` (payouts, condition failures), `MissionCatalog` (loads OpenCity's `opencity.missions-export.v1`, anchors by name), `MissionJson` (strict engine-free JSON) | `cd unity/dotnet/GameSystems.Missions.Tests && dotnet test`; exact-match goldens from `Goldens/generate.mjs` over every exported mission; `Goldens/check-opencity.mjs <OpenCity>` replays them through OpenCity's own runner |

### Vehicles goldens

`unity/dotnet/GameSystems.Vehicles.Tests/Goldens/*.json` come from the JS: `node unity/dotnet/GameSystems.Vehicles.Tests/Goldens/generate-goldens.mjs`
(the crumple hits need three.js: `webxr-demo/node_modules`, or `THREE_MODULE=<path>/three.module.js`). The script first proves
its one-car tick bit-identical to `createVehicleDynamicsSystem` on the test physics. Errors are measured as
`|actual - expected| / max(|expected|, 1)`. Tolerances: 1e-6 per solver step, tyre and dent value; 1e-4 on scripted run end
states. In practice the port is bit-exact or within a few ulps (doubles everywhere the JS uses numbers, Float32 vertex
buffers where three.js uses them, V8's `Math.hypot` algorithm in `JsMath.Hypot`). An IL2CPP player may contract `a*b+c` into
FMA, which can move long runs by ulps; the goldens are a dotnet (RyuJIT) check.


### Missions goldens

`unity/dotnet/GameSystems.Missions.Tests/Goldens/missions.export.json` (and its lock) is OpenCity's mission export:
`node tools/mission-export.mjs --out <dir>` in OpenCity, then `node Goldens/generate.mjs --export <dir>` here copies it and
regenerates `engine.golden.json`, `evaluate.golden.json` and `runner.golden.json` from `extensions/missions/`. The runner
goldens record every input (frame times, the world the host reports, failure reasons, retries and cancels) and every
output (returned values, world reads, host calls, events, objective state) per frame; the C# port must match them
exactly. `node Goldens/check-opencity.mjs <OpenCity checkout>` replays the same frames through OpenCity's
`src/game/missions/runner.js` and checks the export still carries `src/game/missions/data.js`.

## Using a kit from OpenCityUnity

GameSystems is too large (over 300 MB) for a Unity git-URL dependency, which clones the whole repository. OpenCityUnity
fetches the pinned `unity/Packages/<kit>` folders instead, with `tools/fetch-kits.mjs`:

- `kits.lock.json` in OpenCityUnity pins a GameSystems commit and the sha256 of every file of every kit it uses.
- `node tools/fetch-kits.mjs` takes a shallow, blob-filtered, sparse checkout of just those folders at that commit and
  copies them to `Packages/<name>/` (embedded packages, gitignored there). It is a no-op when the files already match.
  `--check` only verifies; `--from <dir>` reads a local clone instead of the network.
- `node tools/fetch-kits.mjs --update <commit-or-tag> [name..]` re-pins, for example to a per-package tag such as
  `com.gamesystems.core/v0.2.0`.
- OpenCityUnity's `tools/unity-run.mjs` copies the locked files into its editor slots, so slots never build against
  unpinned kit code.

So a kit change reaches the Unity client in three steps: land it here with its `dotnet test` project green, tag the
package (`<package>/v<version>`), then re-pin it in OpenCityUnity. The kits carry stable-GUID `.meta` files, so the
fetched copy imports identically in every checkout.
