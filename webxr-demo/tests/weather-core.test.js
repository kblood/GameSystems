import test from 'node:test';
import assert from 'node:assert/strict';
import { createWeatherSystem } from '../../extensions/weather/core.js';
import { WEATHER_KINDS, WEATHER_PRESETS } from '../../extensions/weather/presets.js';
import { WEATHER_BUDGETS, SURFACE_GRIP } from '../../extensions/weather/presets.js';
import { createHost } from '../../extensions/host/index.js';
import weatherExtension from '../../extensions/weather/index.js';

const run = (w, seconds, dt = 0.5) => { for (let t = 0; t < seconds; t += dt) w.step(dt); };
const collect = () => { const events = []; return { events, emit: (name, data) => events.push([name, data]) }; };

test('weather: starts in the requested kind and every preset is a valid target', () => {
  const w = createWeatherSystem({ kind: 'storm', seed: 4 });
  assert.equal(w.kind, 'storm');
  assert.equal(w.rainIntensity, 1);
  for (const kind of WEATHER_KINDS) {
    const p = createWeatherSystem({ kind });
    assert.equal(p.cloudCover, WEATHER_PRESETS[kind].cloud);
  }
  assert.throws(() => createWeatherSystem({ kind: 'monsoon' }), /Unknown weather kind/);
});

test('weather: a manual change blends smoothly, rain follows the cloud, and events fire once', () => {
  const { events, emit } = collect();
  const w = createWeatherSystem({ emit });
  w.setWeather('rain', { transitionS: 40 });
  assert.equal(w.kind, 'rain');
  assert.equal(w.transitioning, true);
  assert.equal(events.filter(([n]) => n === 'weather:change').length, 1);
  assert.deepEqual(events[0][1], { from: 'clear', to: 'rain', transitionS: 40, cause: 'manual', time: 0 });
  let last = w.cloudCover, lastRain = 0, maxJump = 0;
  for (let i = 0; i < 80; i++) {
    w.step(0.5);
    maxJump = Math.max(maxJump, Math.abs(w.cloudCover - last), Math.abs(w.rainIntensity - lastRain));
    assert.ok(w.cloudCover >= last - 1e-9, 'cloud builds monotonically');
    last = w.cloudCover; lastRain = w.rainIntensity;
    if (i === 8) assert.ok(w.rainIntensity < 0.02 && w.cloudCover > WEATHER_PRESETS.clear.cloud, 'rain starts after the cloud');
  }
  assert.ok(maxJump < 0.1, `smooth: ${maxJump}`);
  assert.equal(w.transitioning, false);
  assert.ok(Math.abs(w.rainIntensity - 0.55) < 1e-9);
  assert.equal(events.filter(([n]) => n === 'weather:settled').length, 1);
  assert.deepEqual(events.filter(([n]) => n === 'weather:precipitation').map(([, d]) => d.type), ['rain']);
});

test('weather: retargeting mid-transition starts from the current values (no jump)', () => {
  const w = createWeatherSystem();
  w.setWeather('storm', { transitionS: 60 });
  run(w, 30);
  const before = { cloud: w.cloudCover, rain: w.rainIntensity, wind: w.windSpeed };
  w.setWeather('fog', { transitionS: 60 });
  w.step(0.001);
  assert.ok(Math.abs(w.cloudCover - before.cloud) < 0.01);
  assert.ok(Math.abs(w.rainIntensity - before.rain) < 0.01);
  assert.ok(Math.abs(w.windSpeed - before.wind) < 1.5, 'gust field may move a little');
  assert.throws(() => w.setWeather('nope'), /Unknown weather kind/);
});

test('weather: the schedule is seeded and deterministic, independent of the step size', () => {
  const log = (seed, dt) => {
    const { events, emit } = collect();
    const w = createWeatherSystem({ seed, auto: true, emit });
    run(w, 6000, dt);
    return events.filter(([n]) => n === 'weather:change').map(([, d]) => `${d.to}@${Math.round(d.time)}`);
  };
  const a = log(11, 1), b = log(11, 0.1), c = log(12, 1), d = log(11, 7);
  assert.ok(a.length >= 4, a.join());
  assert.deepEqual(a, b);
  assert.deepEqual(a, d);
  assert.notDeepEqual(a, c);
});

test('weather: forecast predicts the schedule without consuming it', () => {
  const { events, emit } = collect();
  const w = createWeatherSystem({ seed: 9, auto: true, emit });
  const forecast = w.forecast(3);
  assert.equal(forecast.length, 3);
  assert.deepEqual(w.forecast(3), forecast);
  run(w, forecast[2].at + 5, 0.5);
  const changes = events.filter(([n]) => n === 'weather:change').map(([, d]) => ({ kind: d.to, at: d.time }));
  assert.deepEqual(changes.slice(0, 3).map(c => c.kind), forecast.map(f => f.kind));
  for (let i = 0; i < 3; i++) assert.ok(Math.abs(changes[i].at - forecast[i].at) < 1e-6);
});

test('weather: a manual override pauses the schedule; a timed hold resumes it', () => {
  const { events, emit } = collect();
  const w = createWeatherSystem({ seed: 3, auto: true, emit });
  w.setWeather('fog', { transitionS: 1, holdS: 300 });
  assert.equal(w.overridden, true);
  assert.deepEqual(w.forecast(2), []);
  run(w, 299, 1);
  assert.equal(w.kind, 'fog');
  run(w, 5, 1);
  assert.equal(w.overridden, false);
  assert.equal(w.forecast(1).length, 1);
  w.setWeather('clear', { transitionS: 0 });
  run(w, 4000, 1);
  assert.equal(w.kind, 'clear', 'forever override never changes by itself');
  w.releaseOverride();
  run(w, 4000, 1);
  assert.ok(events.some(([n, d]) => n === 'weather:change' && d.cause === 'schedule'));
});

test('weather: auto off by default and the cycle visits every kind', () => {
  const w = createWeatherSystem();
  run(w, 5000, 5);
  assert.equal(w.kind, 'clear');
  const seen = new Set();
  for (let i = 0; i < WEATHER_KINDS.length; i++) seen.add(w.cycle(1, { transitionS: 0 }));
  assert.equal(seen.size, WEATHER_KINDS.length);
  assert.equal(w.kind, 'clear', 'a full cycle returns to the start');
  assert.equal(w.cycle(-1, { transitionS: 0 }), WEATHER_KINDS[WEATHER_KINDS.length - 1]);
});

test('weather: wetness rises in rain, puddles need real rain, both dry over time', () => {
  const { events, emit } = collect();
  const w = createWeatherSystem({ kind: 'rain', emit });
  run(w, 30);
  assert.ok(w.wetness > 0.3 && w.wetness < 1, `wetness ${w.wetness}`);
  run(w, 90);
  assert.ok(w.wetness > 0.95);
  assert.ok(w.puddles > 0.05 && w.puddles < 0.6, `puddles ${w.puddles}`);
  w.setWeather('storm', { transitionS: 0 });
  run(w, 200);
  assert.ok(w.puddles > 0.9);
  w.setWeather('clear', { transitionS: 0 });
  run(w, 120);
  assert.ok(w.wetness > 0.5 && w.puddles > 0.7, 'puddles keep the road wet');
  run(w, 2400);
  assert.ok(w.wetness < 0.02 && w.puddles < 0.02, `${w.wetness} ${w.puddles}`);
  assert.deepEqual(events.filter(([n]) => n === 'weather:wetness').map(([, d]) => d.wet), [true, false]);
  assert.deepEqual(events.filter(([n]) => n === 'weather:puddles').map(([, d]) => d.formed), [true, false]);
  const drizzle = createWeatherSystem({ presets: { drizzle: { rain: 0.15, cloud: 0.8 } } });
  drizzle.setWeather('drizzle', { transitionS: 0 });
  run(drizzle, 1500);
  assert.ok(drizzle.wetness > 0.2 && drizzle.puddles === 0, 'light rain wets the road but leaves no puddles');
});

test('weather: snow settles when cold and melts when it warms up; rain never snows', () => {
  const { events, emit } = collect();
  const w = createWeatherSystem({ kind: 'snow', emit });
  assert.ok(w.temperatureC <= -0.5);
  assert.equal(w.precipitationType, 'none', 'type is reported after the first step');
  run(w, 400);
  assert.equal(w.precipitationType, 'snow');
  assert.ok(w.snowCover > 0.9, `cover ${w.snowCover}`);
  assert.equal(w.rainIntensity, 0);
  w.setWeather('clear', { transitionS: 10 });
  run(w, 100);
  assert.ok(w.snowCover < 0.8 && w.snowCover > 0, 'melting takes time');
  run(w, 2000);
  assert.equal(w.snowCover, 0);
  assert.ok(events.some(([n, d]) => n === 'weather:snow-cover' && d.covered === true));
  assert.ok(events.some(([n, d]) => n === 'weather:snow-cover' && d.covered === false));
  const rain = createWeatherSystem({ kind: 'rain' });
  rain.setTimeOfDay(3);
  assert.ok(rain.temperatureC >= 1.5, 'rain is clamped above freezing');
});

test('weather: wind has direction, gusts and follows the weather', () => {
  const calm = createWeatherSystem({ kind: 'clear', seed: 2 }), storm = createWeatherSystem({ kind: 'storm', seed: 2 });
  let maxCalm = 0, maxStorm = 0, minStorm = Infinity;
  for (let i = 0; i < 600; i++) {
    calm.step(0.5); storm.step(0.5);
    maxCalm = Math.max(maxCalm, calm.windSpeed);
    maxStorm = Math.max(maxStorm, storm.windSpeed);
    minStorm = Math.min(minStorm, storm.windSpeed);
    assert.ok(Math.abs(Math.hypot(storm.wind[0], storm.wind[2]) - storm.windSpeed) < 1e-9);
    assert.equal(storm.wind[1], 0);
  }
  assert.ok(maxCalm < 6 && maxStorm > 14 && minStorm > 8, `${maxCalm} ${maxStorm} ${minStorm}`);
  assert.ok(storm.gust >= 0 && storm.gust <= 1);
});

test('weather: lightning and thunder are events with a physical delay; only storms strike', () => {
  const { events, emit } = collect();
  const w = createWeatherSystem({ kind: 'storm', seed: 5, emit });
  run(w, 600, 0.25);
  const strikes = events.filter(([n]) => n === 'weather:lightning').map(([, d]) => d);
  const thunders = events.filter(([n]) => n === 'weather:thunder').map(([, d]) => d);
  assert.ok(strikes.length >= 20 && strikes.length <= 120, `strikes ${strikes.length}`);
  for (const s of strikes) {
    assert.ok(s.intensity > 0 && s.intensity <= 1 && s.distanceM >= 250 && s.strokes >= 1 && s.strokes <= 3);
    assert.equal(typeof s.cloudToGround, 'boolean');
  }
  assert.ok(thunders.length > 10);
  for (const t of thunders) assert.ok(Math.abs(t.delayS - t.distanceM / 343) < 1e-9);
  const quiet = collect();
  const rain = createWeatherSystem({ kind: 'rain', seed: 5, emit: quiet.emit });
  run(rain, 600);
  assert.equal(quiet.events.filter(([n]) => n === 'weather:lightning').length, 0);
  assert.equal(rain.lightning, 0);
});

test('weather: the lightning flash is a short multi-stroke pulse', () => {
  const w = createWeatherSystem({ kind: 'storm', seed: 8 });
  let peak = 0, frames = 0, flashing = 0;
  for (let i = 0; i < 6000; i++) {
    w.step(1 / 60);
    const f = w.lightning;
    assert.ok(f >= 0 && f <= 1);
    peak = Math.max(peak, f);
    if (f > 0) flashing++;
    frames++;
  }
  assert.ok(peak > 0.5, `peak ${peak}`);
  assert.ok(flashing / frames < 0.12, 'flashes are brief');
});

test('weather: lightning does not move the schedule (separate streams)', () => {
  const seq = presets => {
    const { events, emit } = collect();
    const w = createWeatherSystem({ seed: 21, auto: true, presets, emit });
    run(w, 60000, 5);
    return events.filter(([n]) => n === 'weather:change').map(([, d]) => `${d.to}@${Math.round(d.time)}`);
  };
  const withLightning = seq(null), without = seq({ storm: { storm: 0 } });
  assert.ok(withLightning.some(entry => entry.startsWith('storm')), withLightning.join());
  assert.deepEqual(withLightning, without);
});

test('weather: visibility, fog and sunlight follow the weather', () => {
  const clear = createWeatherSystem({ kind: 'clear' }), fog = createWeatherSystem({ kind: 'fog' }), storm = createWeatherSystem({ kind: 'storm' });
  assert.ok(clear.visibilityM > 1900);
  assert.ok(fog.visibilityM <= 40.001 && fog.fogDensity === 1);
  assert.ok(storm.visibilityM < clear.visibilityM && storm.visibilityM > 800);
  assert.ok(clear.sunlight > 0.9 && storm.sunlight < 0.2 && storm.sunlight >= 0.08);
  assert.equal(fog.visibility(), fog.visibilityM);
});

test('weather: grip, fire and shelter accessors', () => {
  const w = createWeatherSystem({ kind: 'clear' });
  assert.equal(w.gripScale(), 1);
  assert.equal(w.fireSuppression(), 0);
  assert.equal(w.shelterUrgency(), 0);
  w.setWeather('storm', { transitionS: 0 });
  run(w, 200);
  const wet = w.gripScale('asphalt');
  assert.ok(wet < 0.85 && wet > 0.6, `wet asphalt ${wet}`);
  assert.ok(w.gripScale('dirt') < wet);
  assert.ok(w.fireSuppression() > 0.8 && w.fireSuppression({ sheltered: true }) === 0);
  assert.ok(w.shelterUrgency() > 0.8);
  assert.equal(w.gripScale('asphalt', { min: 0.95 }), 0.95);
  const snow = createWeatherSystem({ kind: 'snow' });
  run(snow, 500);
  assert.ok(snow.gripScale('asphalt') < 0.7);
  for (const surface of Object.keys(SURFACE_GRIP)) assert.ok(snow.gripScale(surface) >= 0.4);
});

test('weather: capture and restore resume the same future', () => {
  const a = createWeatherSystem({ seed: 31, auto: true, kind: 'rain' });
  run(a, 700, 0.5);
  const saved = JSON.parse(JSON.stringify(a.capture()));
  const b = createWeatherSystem({ seed: 99, auto: true });
  b.restore(saved);
  const { events, emit } = collect();
  b.setEmitter(emit);
  for (let i = 0; i < 4000; i++) {
    a.step(1); b.step(1);
    assert.equal(a.kind, b.kind);
    assert.ok(Math.abs(a.wetness - b.wetness) < 1e-12 && Math.abs(a.windSpeed - b.windSpeed) < 1e-9);
  }
  assert.throws(() => b.restore({ ...saved, schema: 'x' }), /Invalid weather state/);
  assert.throws(() => b.restore({ ...saved, kind: 'lava' }), /Invalid weather state/);
});

test('weather: validation, dispose and state snapshot', () => {
  const w = createWeatherSystem({ kind: 'rain' });
  assert.throws(() => w.step(-1), RangeError);
  assert.throws(() => w.step(NaN), TypeError);
  assert.throws(() => w.step(4000), /exceeds/);
  const s = w.state();
  assert.equal(s.kind, 'rain');
  assert.deepEqual(Object.keys(s.precipitation).sort(), ['intensity', 'rain', 'snow', 'type']);
  s.wind.vector[0] = 999;
  assert.notEqual(w.wind[0], 999, 'state() copies');
  w.dispose();
  w.step(1);
  assert.throws(() => w.setWeather('clear'), /disposed/);
  assert.throws(() => createWeatherSystem({ presets: { bad: { cloud: 2 } } }), /0\.\.1/);
  const custom = createWeatherSystem({ presets: { dust: { cloud: 0.3, wind: 15, fog: 0.4 } } });
  custom.setWeather('dust', { transitionS: 0 });
  assert.equal(custom.windSpeed >= 0, true);
  assert.ok(custom.kinds.includes('dust'));
});

test('weather: quality only changes the adapter budget, never the simulation', () => {
  const sims = ['minimal', 'low', 'mid', 'high'].map(quality => {
    const w = createWeatherSystem({ seed: 6, auto: true, quality, kind: 'rain' });
    run(w, 2000, 1);
    return { w, quality };
  });
  for (const { w } of sims) {
    assert.equal(w.kind, sims[0].w.kind);
    assert.equal(w.wetness, sims[0].w.wetness);
    assert.equal(w.windSpeed, sims[0].w.windSpeed);
  }
  const budgets = sims.map(({ w }) => w.budget);
  assert.equal(budgets[0].rain, 0);
  assert.ok(budgets[1].rain < budgets[2].rain && budgets[2].rain < budgets[3].rain);
  assert.ok(budgets[1].splashes === 0 && budgets[2].splashes < budgets[3].splashes);
  assert.deepEqual(budgets[3], WEATHER_BUDGETS.high);
  assert.throws(() => sims[0].w.setQuality('ultra'), RangeError);
  const custom = createWeatherSystem({ quality: 'low', budgets: { low: { rain: 10 } } });
  assert.equal(custom.budget.rain, 10);
  assert.equal(custom.budget.snow, WEATHER_BUDGETS.low.snow);
});

test('weather: host extension emits events, follows the host tier and can adopt a system', async () => {
  const host = createHost({ quality: 3 });
  const seen = [];
  host.on('weather:change', e => seen.push(e));
  host.on('weather:lightning', e => seen.push(e));
  const api = await host.load(weatherExtension, { seed: 2 });
  assert.equal(host.tier('weather'), 'high');
  api.setWeather('storm', { transitionS: 10 });
  for (let i = 0; i < 400; i++) host.update(0.5);
  assert.ok(seen.some(e => e.to === 'storm'));
  assert.ok(seen.some(e => e.intensity > 0 && e.distanceM > 0), 'lightning reached the host bus');
  host.setQuality(0);
  assert.equal(api.quality, 'minimal');
  assert.equal(api.budget.rain, 0);
  host.dispose();

  const own = createWeatherSystem({ kind: 'rain' });
  const host2 = createHost({ quality: 1 });
  const got = [];
  host2.on('weather:change', e => got.push(e));
  const adopted = await host2.load(weatherExtension, { system: own });
  assert.equal(adopted, own);
  assert.equal(own.quality, 'low');
  own.setWeather('fog', { transitionS: 5 });
  assert.equal(got.length, 1);
  host2.dispose();
  own.step(1);
});
