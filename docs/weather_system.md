# Weather system (`extensions/weather`)

A reusable, engine-agnostic weather simulation with optional three.js adapters. The core knows nothing about three.js,
the DOM or Web Audio: it is a deterministic state machine you step with `dt` and query. The adapters are separate modules
that read the core and draw it (rain and snow around the camera, wet surfaces, fog and sky tint, a lightning flash, sound).

Lab: `webxr-demo/weather.html` (`?audio` for sound, `?seed=7` for another schedule). Tests:
`cd webxr-demo && node --test tests/weather-core.test.js tests/weather-adapters.test.js`.

```
core.js         createWeatherSystem()   state machine, scheduler, wetness, lightning, accessors   (no three.js)
presets.js      kinds, channel values, schedule, grip table, per-tier budgets
rng.js          seeded mulberry32 streams
index.js        re-exports + default weatherExtension(options)   (host lifecycle)
three-precip.js rain / snow / splash particles around the camera (GPU driven)
three-wet.js    wet-surface material hook (darker albedo, lower roughness, puddles, snow cover)
three-environment.js  sky tint, fog tint and range, lightning flash on an existing light
audio.js        rain / wind / snow-hush loops and thunder one-shots (Web Audio)
three-layer.js  createWeatherVisuals(): precip + wet + env in one object
```

## Kinds

`clear`, `cloudy`, `overcast`, `rain`, `storm`, `fog`, `snow`. Each is a set of target channel values (`cloud`, `rain`,
`snow`, `fog`, `wind`, `gust`, `storm`, `tempC`, `minC`, `maxC`) in `presets.js`; pass `presets` to override or add kinds
(`states` restricts the available kinds). Changing kind blends every channel from its **current** value, so a retarget in the
middle of a transition never jumps. Precipitation starts late and stops early (rain up over the last 70 % of the blend, down
over the first 70 %) so a front arrives with clouds first and leaves with a dry spell; the storm channel eases in the middle.

## Core API

```js
import { createWeatherSystem } from './extensions/weather/index.js';
const weather = createWeatherSystem({ seed: 1704, quality: 'high', emit: (type, detail) => bus.emit(type, detail),
  kind: 'clear', auto: true, hour: 12 });
weather.step(dt);                           // seconds; slices of at most 1 s internally, so a long dt is safe (cap 3600)
```

Options: `seed`, `quality` (`minimal|low|mid|high`), `emit`, `kind`, `auto` (follow the seeded schedule), `hour` (0..24),
`presets`, `states`, `schedule` (dwell ranges and next-kind weights), `climate` (`baseC`, `diurnalC`, `snowiness`),
`budgets` (per-tier particle/surface budgets), `defaultTransitionS`, `autoTransitionS`, `clearVisibilityM`, and the
wetness rates (`wetRisePerS`, `wetDryPerS`, `puddleRisePerS`, `puddleDryPerS`, `snowRisePerS`, `snowMeltPerCPerS`).

### Query (all plain getters, no allocation)

| getter | meaning |
|---|---|
| `kind`, `previousKind`, `transition` (0..1), `transitioning`, `timeS`, `kinds` | what it is now |
| `precipitationType` (`none/rain/snow`), `precipitationIntensity`, `rainIntensity`, `snowIntensity` | 0..1 |
| `cloudCover`, `fogDensity`, `stormLevel`, `sunlight` (sun multiplier) | 0..1 |
| `wind` (`[x, 0, z]`, a reused array, m/s), `windSpeed`, `windDirection` (radians), `gust` | wind with gusts |
| `visibilityM` | metres to see, from fog, rain and snow |
| `temperatureC` | climate + time of day + kind; snow weather is below freezing |
| `wetness`, `puddles`, `snowCover` | surfaces: rise while it precipitates, dry/melt afterwards (puddles dry slowest) |
| `iceRisk` | 0..1, wet and below freezing |
| `lightning` | 0..1 flash envelope right now (for the flash hook) |
| `lastLightning` | `{ intensity, distanceM, bearing, strokes, cloudToGround, time }` |
| `auto`, `overridden`, `quality`, `budget` | scheduling and tier state |

### Control

- `setWeather(name, { transitionS, holdS })` manual override. `holdS` keeps the override that long before the schedule resumes;
  without it the override holds until `releaseOverride()`.
- `setAuto(bool)`, `releaseOverride()`, `cycle(dir = 1, opts)` (debug: next/previous kind), `setTimeOfDay(hour)`,
  `setQuality(tier)`, `setEmitter(emit)` (adopt into a host later), `forecast(n)` (the next `n` scheduled `{ at, inS, kind }`, empty while overridden or off auto;
  it works on a clone of the schedule's random stream and never consumes it), `state()` (a plain snapshot), `dispose()`.
- `capture()` / `restore(data)` schema `gamesystems.weather.v1`: kind, transition, channel values, schedule position, wetness,
  and the RNG states. A restored system continues exactly as the original would have.

### Determinism

The schedule, the wind and the lightning use separate seeded RNG streams, so the same seed always gives the same sequence
of fronts regardless of frame rate or how often anyone queries the lightning. The scheduler fires at the exact scheduled time
whatever `dt` is. Manual overrides do not advance the schedule's stream.

## Events (through the host event system)

| event | detail |
|---|---|
| `weather:change` | `{ from, to, transitionS, cause, time }` (`cause` is `schedule`, `manual` or `restore`) |
| `weather:settled` | `{ kind, time }` when a transition finishes |
| `weather:precipitation` | `{ type, intensity }` when the type changes or crosses a step |
| `weather:wetness` | `{ wet, wetness, puddles }` when the surfaces become wet or dry (hysteresis, not every frame) |
| `weather:puddles` | `{ formed, puddles }` |
| `weather:snow-cover` | `{ covered, snowCover }` |
| `weather:lightning` | `{ intensity, distanceM, bearing, strokes, cloudToGround, time }` |
| `weather:thunder` | `{ intensity, distanceM, bearing, delayS, time }` — emitted `distance / 343` s after the flash |

Events are queued during a step and flushed after it, so a listener can safely call back into the system.

## Host extension

```js
import weatherExtension from './extensions/weather/index.js';
const weather = await host.load(weatherExtension({ seed: 1704, visuals: true }));   // visuals: three.js layer
// or adopt a system the game steps itself (the host then only provides events and the tier):
const weather = createWeatherSystem({ seed, emit: () => {} });
await host.load({ id: 'weather', init(ctx) { weather.setEmitter(ctx.emit); return weather; } });
```

`weatherExtension(options)` advertises the standard tiers, creates the system (or adopts `options.system`), steps it in
`update(dt)` and follows the host quality. With `visuals` it builds the three.js layer from the host context and sets
`weather.visuals`. If the game steps the system itself, do not also let the host call `update`.

## three.js adapters

All adapters are optional, take `THREE` as an argument (the package does not import it) and are cheap by construction.

### Precipitation (`three-precip.js`)

`createPrecipitation({ THREE, scene, camera, weather, volume = [38, 26, 38], groundY, ... })` returns `{ group, meshes,
setLightLevel, setGround, counts, visible, prewarm(renderer, camera), update(dt), dispose }`.
Rain streaks, snow flakes and ground splashes are three instanced meshes whose positions are computed **in the vertex shader**
from a per-instance seed, a time uniform and the camera-following box: per frame the CPU writes a handful of uniforms and
nothing else (no buffer uploads, no per-particle work). The tier changes `instanceCount` only. Rain streaks stretch along the
velocity relative to the camera (so driving tilts them), never get thinner than ~1.2 px (alpha compensates, which stops
sub-pixel shimmer), and fade in near the lens and out at the box edge. Wind leans the fall direction; gusts sway it.
`prewarm()` compiles the single program with the meshes temporarily visible: call it during loading.

### Wet surfaces (`three-wet.js`)

`createWetSurfaces({ THREE, weather })` → `{ uniforms, apply(material, { recompile }), applyTo(root, filter, opts), setSky(color),
setQuality(), update(dt), active, dispose }`. `apply()` patches a material **once** with `onBeforeCompile` (chaining the
material's own patch and keeping its program cache key). The patched shader always contains the wet code and a shared uniform
decides how much shows, so a weather change is a uniform write: no recompile, no new program. Apply it before the material's
first render. What it does with the uniforms: darkens albedo with wetness, lowers roughness, masks puddles with world-space
noise (puddles are flat and darker and, on STANDARD materials, reflective), adds ripples under rain, and whitens up-facing
surfaces with snow cover. Roughness, reflection and ripples exist only on `MeshStandardMaterial`; Lambert/Phong materials get
the darkening and snow. The surface tier (`budget.surface`: 0 off, 1 darken, 2 + puddles, 3 + ripples and reflection) is read
from the weather system.

### Environment (`three-environment.js`)

`createWeatherEnvironment({ THREE, weather })` →
`tintSky(out, base, daylight)` (pull the game's own sky colour towards a grey that is darker under rain and storm),
`tintFog(out, sky, daylight)` (pull the sky colour towards a fog grey as the fog thickens; under rain and storm cloud the
grey takes the same shade as the sky, so the horizon melts instead of showing a pale band under a dark sky),
`fogRange(fog, near, far)` (linear fog shrinks with fog density; `FogExp2` density grows),
`sunScale`, `skyScale`, `flash`, and `flashLight(light, base, gain)` which sets `intensity = base + lightning * gain`.
Pass the intensity the game has just computed as `base`, so the flash never accumulates. **It changes an existing light's
intensity; it never adds or removes a light** (the light count is part of every lit program's key). Prefer the hemisphere or
ambient light; a sun that casts shadows may key a shadow cache on its intensity.

### Audio (`audio.js`)

`createWeatherAudio({ context, destination, weather, on, volume })` → `{ thunder, update(dt), setVolume, dispose }`: rain, rain
patter, wind and snow-hush loops from one shared noise buffer, level-driven by the weather, and thunder one-shots delayed by the
event's `delayS` (muffled by distance). `budget.audio` turns it off on the lowest tier.

### One object

`createWeatherVisuals({ THREE, scene, camera, renderer, weather })` → `{ precip, wet, env, prewarm(), setQuality(), update(dt),
dispose() }`.

## Quality tiers

The simulation is identical on every tier (same schedule, same wetness, same events) so gameplay never depends on the tier.
Only the drawing changes (`budget`, overridable with `budgets`):

| tier | rain | snow | splashes | wet surface | audio |
|---|---|---|---|---|---|
| minimal | 0 | 0 | 0 | off (fog and sky tint only) | off |
| low | 520 | 420 | 0 | darkening and snow | on |
| mid | 1100 | 760 | 56 | + puddles, a little reflection | on |
| high | 2000 | 1300 | 140 | + ripples, full puddle reflection | on |

## Integration accessors

- **Vehicle grip**: `gripScale(surface = 'asphalt', { min = 0.4 })` returns `1 - loss`, floored at `min`, where the loss is
  the surface's `SURFACE_GRIP` fractions times wetness, puddles, snow cover and ice risk (asphalt: wet 10 %, puddles 7 %,
  snow 36 %, ice 30 %), so a soaked road with puddles is about 0.83 and a snowed-over one about 0.6. Feed it to
  `vehicle-dynamics` `setSurfaceGrip(scale)` (range (0, 1]; it scales the tyre limit and the brake force).
- **Fire / thermal**: `fireSuppression({ sheltered })` is 0..1 — rain puts fire out and slows spread outdoors, nothing under
  a roof. Use it to scale thermal dry-out and flame growth.
- **People and AI**: `shelterUrgency()` 0..1 (rain, storm, cold): fewer pedestrians outside, faster walking, seek shelter.
  `visibility()` metres for AI sight and draw distances.
- **Lights**: street lamps and car headlights can switch on when `precipitationIntensity`, `fogDensity` or `stormLevel`
  is high, whatever the hour (OpenCity does this, see its `docs/C13_WEATHER_NOTES.md`).

## Performance rules

1. Weather change = uniform writes. `wet.apply()` before first render; precipitation `prewarm()` during loading.
2. The tier changes `instanceCount` and one uniform, never a program or a buffer.
3. Constant light count: flash an existing light.
4. Time-slice: the system caps step slices at 1 s; the particles upload nothing per frame.
5. Idle pages: `lightning`, `transitioning`, precipitation and the wetness deltas tell a render-on-demand loop whether it must
   keep drawing.

## Unity port

`unity/Packages/com.gamesystems.weather` is an engine-free C# port of the core (`WeatherSystem`, same options, events,
accessors and checkpoint schema, so a browser save restores in Unity and back), together with the sky kit's day clock and
sun/moon maths (`DayClock`, `SkyClock`, from `extensions/sky/clock.js`) and `SkyLighting`. Its goldens come from this core:
`unity/dotnet/GameSystems.Weather.Tests/Goldens/generate.mjs` (seeds 1, 1704 and 20261209). After changing `core.js`,
`presets.js`, `rng.js` or the sky kit's `clock.js` / `core.js`, regenerate them and run `dotnet test` there; a behaviour change
needs the same change in the C# port.
