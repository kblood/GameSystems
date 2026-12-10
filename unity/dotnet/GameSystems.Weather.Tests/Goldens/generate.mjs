// Goldens for com.gamesystems.weather, generated from the JS source of truth in this repository:
//   extensions/weather/core.js   createWeatherSystem (states, blending, schedule, wind, surfaces, lightning, checkpoint)
//   extensions/sky/clock.js      the day clock and the sun/moon maths (lifted from OpenCity's time-weather.js;
//                                check-opencity.mjs compares the two)
//   extensions/sky/core.js       skyLighting (sun, skylight, moon, ambient, exposure, environment from the sun's height)
//
//   node generate.mjs            rewrites weather.golden.json and sky.golden.json next to this file
//
// Three seeds, each driven through long runs with irregular frame times so the internal 1 s slicing, the seeded schedule,
// lightning and thunder, wetness, puddles, snow and ice are all exercised.
import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createWeatherSystem } from '../../../../extensions/weather/core.js';
import { SURFACE_GRIP } from '../../../../extensions/weather/presets.js';
import * as clock from '../../../../extensions/sky/clock.js';
import { skyLighting } from '../../../../extensions/sky/core.js';

const here = dirname(fileURLToPath(import.meta.url));
export const SEEDS = [1, 1704, 20261209];
const FRAMES = [0.016, 0.033, 0.25, 1.7, 3.3, 0.5, 0.0167, 7.25];   // seconds; mixes sub-slice, multi-slice and ragged steps
const SURFACES = Object.keys(SURFACE_GRIP);

// Infinity and NaN do not survive JSON; the C# side reads null as "none".
const clean = value => JSON.parse(JSON.stringify(value, (_, v) => (typeof v === 'number' && !Number.isFinite(v) ? null : v)));

function sample(w) {
  return {
    ...w.state(),
    windSpeed: w.windSpeed, gust: w.gust, stormLevel: w.stormLevel, lightning: w.lightning, transitioning: w.transitioning,
    grip: SURFACES.map(s => w.gripScale(s)), gripFloor: w.gripScale('asphalt', { min: 0.95 }),
    fire: w.fireSuppression(), fireSheltered: w.fireSuppression({ sheltered: true }), shelter: w.shelterUrgency(),
    visibility: w.visibility(), forecast: w.forecast(3),
  };
}

/** Steps w by the FRAMES pattern for `seconds`, sampling every `every` simulated seconds. Returns samples. */
function run(w, seconds, every, { frames = FRAMES, onFrame = null, start = 0 } = {}) {
  const out = [];
  let t = 0, next = every, i = start;
  while (t < seconds - 1e-9) {
    const dt = Math.min(frames[i++ % frames.length], seconds - t);
    onFrame?.(w, t);
    w.step(dt);
    t += dt;
    if (t >= next - 1e-9) { out.push(sample(w)); next += every; }
  }
  return out;
}

function weatherScenarios(seed) {
  const scenarios = {};

  // 1. The seeded schedule over three hours of game time, the clock turning with it.
  {
    const events = [];
    const w = createWeatherSystem({ seed, auto: true, hour: 9, emit: (name, data) => events.push([name, data]) });
    let hour = 9;
    const samples = run(w, 3 * 3600, 60, { onFrame: (sys, t) => { hour = 9 + t / 600; sys.setTimeOfDay(hour); } });
    scenarios.auto = { samples, events, capture: w.capture() };
  }

  // 2. Manual control in a cold climate: a storm, a snowfall at night, a thaw in the afternoon sun, ice on the way.
  {
    const events = [];
    const w = createWeatherSystem({ seed, kind: 'clear', hour: 14, climate: { baseC: 1, diurnalC: 5 }, emit: (name, data) => events.push([name, data]) });
    const samples = [];
    w.setWeather('storm', { transitionS: 20 });
    samples.push(...run(w, 600, 10, { frames: [0.25] }));
    w.setTimeOfDay(3);
    w.setWeather('rain', { transitionS: 30 });
    samples.push(...run(w, 300, 20));
    w.setWeather('overcast', { transitionS: 10 });
    samples.push(...run(w, 900, 30));
    w.setWeather('snow', { transitionS: 30, holdS: 600 });
    samples.push(...run(w, 1200, 30));
    w.setWeather('snow', { transitionS: 0 });
    w.setTimeOfDay(15);
    w.setWeather('clear', { transitionS: 0 });
    samples.push(...run(w, 2400, 40, { frames: [2.5, 0.1, 4] }));
    const budgets = {};
    for (const tier of ['minimal', 'low', 'mid', 'high']) { w.setQuality(tier); budgets[tier] = { quality: w.quality, budget: w.budget }; }
    scenarios.manual = { samples, events, capture: w.capture(), budgets };
  }

  // 3. Schedule control: a held override that runs out, a release, cycling, a custom table with fewer states.
  {
    const events = [];
    const w = createWeatherSystem({
      seed, auto: true, hour: 18, states: ['clear', 'cloudy', 'overcast', 'rain', 'storm'],
      presets: { rain: { rain: 0.8, wind: 7 }, drizzle: { cloud: 0.8, rain: 0.25, fog: 0.1, wind: 3, minC: 1 } },
      schedule: { dwell: { clear: [60, 120], cloudy: [40, 90], overcast: [40, 90], rain: [60, 120], storm: [30, 60] },
        next: { clear: { cloudy: 1, rain: 0.5 }, cloudy: { overcast: 1, clear: 0.4, drizzle: 0.3 }, overcast: { rain: 1, storm: 0.6, cloudy: 0.2 },
          rain: { storm: 1, overcast: 1 }, storm: { rain: 1, clear: 0.2 } } },
      autoTransitionS: [20, 40], defaultTransitionS: 12, emit: (name, data) => events.push([name, data]),
    });
    const samples = [];
    samples.push(...run(w, 400, 10));
    w.setWeather('fog', { holdS: 150 });
    samples.push(...run(w, 400, 10));
    w.setWeather('storm', { transitionS: 5 });
    samples.push(...run(w, 120, 2, { frames: [0.05, 0.4] }));
    w.releaseOverride();
    samples.push(...run(w, 600, 10));
    w.setAuto(false);
    samples.push(...run(w, 100, 10));
    w.cycle(1);
    samples.push(...run(w, 60, 10));
    w.cycle(-1, { transitionS: 0 });
    samples.push(sample(w));
    w.cycle(-1, { transitionS: 3 });
    w.setAuto(true);
    samples.push(...run(w, 900, 15));
    scenarios.control = { samples, events, capture: w.capture() };
  }

  // 4. Checkpoint: a save taken mid-storm and restored into a fresh system continues the same weather.
  {
    const w = createWeatherSystem({ seed, auto: true, hour: 20, kind: 'overcast' });
    w.setWeather('storm', { transitionS: 15, holdS: 400 });
    run(w, 700, 50);
    const saved = clean(w.capture());
    const events = [];
    const restored = createWeatherSystem({ seed: seed + 99, auto: false, hour: 1, emit: (name, data) => events.push([name, data]) });
    restored.restore(saved);
    const samples = run(restored, 1800, 15);
    scenarios.checkpoint = { saved, samples, events, capture: restored.capture() };
  }
  return scenarios;
}

/** One frame of the time-of-day maths from a clock hour and the weather's sky channels. */
function skyFrame(hour, sky, envIrradiance) {
  const sun = clock.sunDirection(hour), moon = clock.moonDirection(hour);
  const factors = clock.dayFactors(sun[1]);
  const weather = { rain: sky.rain, snow: sky.snow, fog: sky.fog, storm: sky.storm };
  const state = { sunHeight: sun[1], sunlight: sky.sunlight, cloudCover: sky.cloud, stormLevel: sky.storm, envIrradiance };
  const realistic = skyLighting(state, 'realistic');
  const legacy = skyLighting(state, 'legacy');
  return {
    hour, label: clock.clockLabel(hour), angle: clock.sunAngle(hour), elevation: clock.sunElevation(hour), sun, moon, ...factors,
    night: clock.skyNight(sun[1], sky.fog), sunVisible: clock.sunVisible(sun[1], sky.sunlight),
    lampsOn: clock.lampsOn(hour, weather), density: clock.streetDensity(hour, sky.shelter),
    baseSky: clock.baseSkyColour(sun[1]), sunColour: clock.sunColour(sun[1]),
    realistic, legacy, ground: clock.groundColour(realistic.sun, sun[1], realistic, envIrradiance), envIrradiance,
  };
}

function skyScenarios(seed) {
  // A game day of 10 real minutes, starting at a seeded hour, with the seeded weather schedule driving the sky.
  const start = (seed % 2400) / 100;
  const dayClock = clock.createDayClock({ hour: start, daySeconds: 600 });
  const w = createWeatherSystem({ seed, auto: true, hour: start });
  const frames = [];
  const dts = [0.016, 0.033, 0.25, 1.7, 45, 0.5];   // one 45 s stall per cycle: the weather step is capped at 30
  for (let i = 0; i < 2400; i++) {
    const dt = dts[i % dts.length];
    const step = dayClock.tick(dt);
    w.setTimeOfDay(dayClock.hour);
    w.step(step);
    if (i % 8 === 0) {
      const sky = { rain: w.rainIntensity, snow: w.snowIntensity, fog: w.fogDensity, storm: w.stormLevel, cloud: w.cloudCover,
        sunlight: w.sunlight, shelter: w.shelterUrgency() };
      frames.push({ i, dt, step, weatherKind: w.kind, ...skyFrame(dayClock.hour, sky, i % 16 === 0 ? 0 : 0.05 + (i % 7) * 0.06) });
    }
  }
  return { start, daySeconds: 600, dts, frames };
}

function sweep() {
  // Every quarter of an hour plus odd offsets, under three fixed skies.
  const skies = [
    { rain: 0, snow: 0, fog: 0, storm: 0, cloud: 0.06, sunlight: 1, shelter: 0 },
    { rain: 0.55, snow: 0, fog: 0.08, storm: 0, cloud: 0.92, sunlight: 0.2164, shelter: 0.44 },
    { rain: 0, snow: 0.6, fog: 0.22, storm: 0, cloud: 0.95, sunlight: 0.1870, shelter: 0.43 },
  ];
  const out = [];
  for (let i = 0; i <= 24 * 4; i++) for (const [k, sky] of skies.entries()) {
    const hour = clock.wrapHour(i / 4 + k * 0.0313);
    out.push({ sky, ...skyFrame(hour, sky, k === 0 ? 0 : 0.21) });
  }
  return out;
}

const weather = { generator: 'extensions/weather/core.js', seeds: SEEDS, frames: FRAMES, surfaces: SURFACES, runs: {} };
const sky = { generator: 'extensions/sky/clock.js + extensions/sky/core.js', seeds: SEEDS, runs: {}, sweep: sweep() };
for (const seed of SEEDS) {
  weather.runs[seed] = weatherScenarios(seed);
  sky.runs[seed] = skyScenarios(seed);
}
writeFileSync(join(here, 'weather.golden.json'), JSON.stringify(clean(weather)) + '\n');
writeFileSync(join(here, 'sky.golden.json'), JSON.stringify(clean(sky)) + '\n');
const count = Object.values(weather.runs).reduce((n, r) => n + Object.values(r).reduce((m, s) => m + s.samples.length, 0), 0);
const events = Object.values(weather.runs).reduce((n, r) => n + Object.values(r).reduce((m, s) => m + s.events.length, 0), 0);
console.log(`weather: ${count} samples, ${events} events; sky: ${Object.values(sky.runs).reduce((n, r) => n + r.frames.length, 0)} frames + ${sky.sweep.length} sweep`);
