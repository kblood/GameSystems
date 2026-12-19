# com.gamesystems.weather licence notes

- All code here is original and MIT, like the rest of GameSystems. It ports GameSystems' own MIT JS:
  `extensions/weather/core.js`, `presets.js` and `rng.js` (the weather core), `extensions/sky/clock.js` (the day clock and the
  sun/moon maths, lifted from OpenCity's MIT `src/game/time-weather.js`) and `extensions/sky/core.js` (`skyLighting`).
- `WeatherRng` ports the public-domain mulberry32 generator (Tommy Ettinger) and an FNV-1a sub-seed hash, as in
  `extensions/weather/rng.js`.
- `Runtime/Unity` (`PrecipitationLayer`, `Shaders/GSPrecipitation.hlsl`, `Shaders/SG_Precipitation.shadergraph`) ports the rain
  streaks of GameSystems' own MIT `extensions/weather/three-precip.js`, by way of OpenCityUnity's MIT `RainLayer`.
- `PlayWeather.cs` (0.3.0, the play cycle, sky blend, lamp switch and wet grip) is original to this package.
- No assets.
