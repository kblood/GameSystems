import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { createWeatherSystem } from '../../extensions/weather/core.js';
import { createPrecipitation } from '../../extensions/weather/three-precip.js';
import { createWetSurfaces } from '../../extensions/weather/three-wet.js';
import { createWeatherEnvironment, fogRange, tintFog, tintSky } from '../../extensions/weather/three-environment.js';
import { createWeatherAudio } from '../../extensions/weather/audio.js';
import { createWeatherVisuals } from '../../extensions/weather/three-layer.js';

const run = (w, seconds, dt = 0.5) => { for (let t = 0; t < seconds; t += dt) w.step(dt); };
const camera = () => { const c = new THREE.PerspectiveCamera(60, 16 / 9, 0.1, 500); c.position.set(10, 3, -4); c.updateMatrixWorld(); return c; };

test('precipitation: particle counts follow weather and tier; clear weather draws nothing', () => {
  const counts = {};
  for (const quality of ['minimal', 'low', 'mid', 'high']) {
    const weather = createWeatherSystem({ kind: 'clear', quality });
    const scene = new THREE.Scene();
    const p = createPrecipitation({ THREE, scene, camera: camera(), weather });
    p.update(0.016);
    assert.equal(p.visible, false);
    assert.deepEqual(p.counts, { rain: 0, snow: 0, splashes: 0 });
    weather.setWeather('storm', { transitionS: 0 });
    p.update(0.016);
    counts[quality] = p.counts;
    p.dispose();
  }
  assert.equal(counts.minimal.rain + counts.minimal.snow + counts.minimal.splashes, 0, 'MINIMAL draws no particles');
  assert.ok(counts.low.rain > 300 && counts.low.splashes === 0);
  assert.ok(counts.mid.rain > counts.low.rain && counts.mid.splashes > 0);
  assert.ok(counts.high.rain > counts.mid.rain && counts.high.splashes > counts.mid.splashes);
  assert.ok(counts.high.rain <= 2000 && counts.high.snow === 0);
});

test('precipitation: light rain draws fewer streaks than a storm, snow uses the snow mesh, warm splashes only', () => {
  const weather = createWeatherSystem({ kind: 'rain', quality: 'high' });
  const p = createPrecipitation({ THREE, camera: camera(), weather });
  p.update(0.016);
  const rain = p.counts.rain;
  weather.setWeather('storm', { transitionS: 0 });
  p.update(0.016);
  assert.ok(p.counts.rain > rain * 1.4);
  weather.setWeather('snow', { transitionS: 0 });
  run(weather, 1);
  p.update(0.016);
  assert.equal(p.counts.rain, 0);
  assert.equal(p.counts.splashes, 0);
  assert.ok(p.counts.snow > 400);
  assert.equal(p.meshes.snow.visible, true);
  assert.equal(p.meshes.rain.visible, false);
  p.dispose();
});

test('precipitation: per frame only uniforms change: no buffer uploads, no new programs', () => {
  const weather = createWeatherSystem({ kind: 'storm', quality: 'high' });
  const cam = camera();
  const p = createPrecipitation({ THREE, camera: cam, weather });
  p.update(0.016);
  const versions = Object.values(p.meshes).map(m => m.geometry.getAttribute('aSeed').version);
  const sources = new Set(p.materials.map(m => m.vertexShader + m.fragmentShader));
  assert.equal(sources.size, 2, 'rain and snow share one program; splashes are the second');
  for (let i = 0; i < 120; i++) { cam.position.x += 0.4; cam.updateMatrixWorld(); weather.step(1 / 60); p.update(1 / 60); }
  assert.deepEqual(Object.values(p.meshes).map(m => m.geometry.getAttribute('aSeed').version), versions);
  const u = p.meshes.rain.material.uniforms;
  assert.ok(u.uCenter.value.x > 50, 'the volume follows the camera');
  assert.ok(u.uStreakDir.value.y < 0 && u.uStreakDir.value.length() > 0);
  assert.ok(u.uPixel.value > 0);
  p.setLightLevel(0.05);
  p.update(0.016);
  const night = u.uAlpha.value;
  p.setLightLevel(1);
  p.update(0.016);
  assert.ok(night < u.uAlpha.value, 'rain is dimmer at night');
  p.dispose();
  p.update(0.016);
});

test('precipitation: prewarm compiles with a renderer and leaves the meshes hidden', async () => {
  const weather = createWeatherSystem({ kind: 'clear' });
  const p = createPrecipitation({ THREE, camera: camera(), weather });
  let compiled = null;
  await p.prewarm({ compileAsync: async (object) => { compiled = [...object.children].map(m => m.visible); } });
  assert.deepEqual(compiled, [true, true, true]);
  assert.equal(Object.values(p.meshes).some(m => m.visible), false);
  await p.prewarm(null);
});

function patchedShader(material) {
  const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
  material.onBeforeCompile(shader, null);
  return shader;
}

test('wet surfaces: a material is patched once, keeps one program per base shader and shares uniforms', () => {
  const weather = createWeatherSystem({ kind: 'clear', quality: 'high' });
  const wet = createWetSurfaces({ THREE, weather });
  const a = wet.apply(new THREE.MeshStandardMaterial({ roughness: 0.9 }));
  const b = wet.apply(new THREE.MeshStandardMaterial({ roughness: 0.4 }));
  assert.equal(wet.apply(a), a);
  assert.equal(wet.patched, 2);
  assert.equal(a.customProgramCacheKey(), b.customProgramCacheKey());
  assert.notEqual(a.customProgramCacheKey(), new THREE.MeshStandardMaterial().customProgramCacheKey());
  const shader = patchedShader(a);
  assert.ok(shader.vertexShader.includes('vWxWorld = ( modelMatrix * wxP ).xyz'));
  assert.ok(shader.fragmentShader.includes('wxNoise') && shader.fragmentShader.includes('roughnessFactor = mix'));
  assert.equal(shader.uniforms.uWxWet, wet.uniforms.uWxWet, 'uniform objects are shared, so one write updates every material');
  assert.equal(wet.apply(new THREE.MeshBasicMaterial()).onBeforeCompile.toString(), new THREE.MeshBasicMaterial().onBeforeCompile.toString(), 'unlit materials are left alone');
});

test('wet surfaces: chains with an existing onBeforeCompile and keeps its cache key', () => {
  const wet = createWetSurfaces({ THREE });
  const material = new THREE.MeshStandardMaterial();
  let calls = 0;
  material.onBeforeCompile = shader => { calls++; shader.fragmentShader = 'flat varying float facadeSeed;\n' + shader.fragmentShader; };
  const before = material.customProgramCacheKey();
  wet.apply(material);
  const shader = patchedShader(material);
  assert.equal(calls, 1);
  assert.ok(shader.fragmentShader.startsWith('flat varying float facadeSeed;'));
  assert.ok(shader.fragmentShader.includes('wxNoise'));
  assert.ok(material.customProgramCacheKey().startsWith(before));
  const lambert = wet.apply(new THREE.MeshLambertMaterial());
  const s2 = { uniforms: {}, vertexShader: THREE.ShaderLib.lambert.vertexShader, fragmentShader: THREE.ShaderLib.lambert.fragmentShader };
  lambert.onBeforeCompile(s2, null);
  assert.ok(s2.fragmentShader.includes('wxNoise'), 'Lambert gets the darkening and snow');
});

test('wet surfaces: uniforms follow the weather and the tier, and never touch the material version', () => {
  const weather = createWeatherSystem({ kind: 'rain', quality: 'high' });
  const wet = createWetSurfaces({ THREE, weather });
  const material = wet.apply(new THREE.MeshStandardMaterial());
  const version = material.version;
  wet.update(0.1);
  assert.equal(wet.active, false);
  run(weather, 300);
  wet.update(0.1);
  assert.ok(wet.uniforms.uWxWet.value > 0.9 && wet.uniforms.uWxPuddle.value >= 0);
  assert.deepEqual(wet.uniforms.uWxMode.value.toArray(), [1, 1, 1, 1], 'HIGH: darken, puddles, ripples, reflection');
  assert.equal(wet.active, true);
  weather.setQuality('mid'); wet.update(0.1);
  assert.deepEqual(wet.uniforms.uWxMode.value.toArray(), [1, 1, 0, 0.5]);
  weather.setQuality('low'); wet.update(0.1);
  assert.deepEqual(wet.uniforms.uWxMode.value.toArray(), [1, 0, 0, 0]);
  assert.equal(wet.uniforms.uWxPuddle.value, 0);
  weather.setQuality('minimal'); wet.update(0.1);
  assert.deepEqual(wet.uniforms.uWxMode.value.toArray(), [0, 0, 0, 0], 'MINIMAL: fog and tint only');
  assert.equal(material.version, version, 'no recompile');
  const snowy = createWeatherSystem({ kind: 'snow', quality: 'high' });
  const wet2 = createWetSurfaces({ THREE, weather: snowy });
  run(snowy, 500);
  wet2.update(0.1);
  assert.ok(wet2.uniforms.uWxSnow.value > 0.9);
  wet2.applyTo(new THREE.Group().add(new THREE.Mesh(new THREE.BoxGeometry(), material)), () => true);
});

test('environment: sky, fog and light hooks', () => {
  const weather = createWeatherSystem({ kind: 'clear' });
  const env = createWeatherEnvironment({ THREE, weather });
  const base = new THREE.Color('#a8c9df');
  const out = new THREE.Color();
  env.tintSky(out, base, 1);
  assert.ok(Math.abs(out.r - base.r) < 0.05, 'clear sky is barely touched');
  weather.setWeather('storm', { transitionS: 0 });
  env.tintSky(out, base, 1);
  assert.ok(out.r < base.r && out.b < base.b, 'storm dulls the sky');
  const fog = new THREE.Fog('#fff', 40, 200);
  env.fogRange(fog, 40, 200);
  assert.ok(fog.near < 40 && fog.far < 200 && fog.far > fog.near);
  weather.setWeather('fog', { transitionS: 0 });
  env.fogRange(fog, 40, 200);
  assert.ok(fog.far < 60 && fog.near < 3, `${fog.near} ${fog.far}`);
  const fogOut = new THREE.Color();
  env.tintFog(fogOut, base, 1);
  assert.ok(fogOut.r > 0.4);
  // A storm's haze takes the storm sky's shade, so the horizon melts: never a pale band under a dark sky.
  const stormy = createWeatherSystem({ kind: 'storm' });
  const stormyEnv = createWeatherEnvironment({ THREE, weather: stormy });
  const stormSky = stormyEnv.tintSky(new THREE.Color(), base, 1);
  const stormFog = stormyEnv.tintFog(new THREE.Color(), stormSky, 1);
  for (const c of ['r', 'g', 'b']) assert.ok(Math.abs(stormFog[c] - stormSky[c]) < 0.05, `storm fog ${c} ${stormFog[c]} vs sky ${stormSky[c]}`);
  const exp2 = new THREE.FogExp2('#fff', 0.01);
  fogRange(exp2, weather, 0, 0);
  assert.ok(exp2.density > 0.01);
  const sun = new THREE.DirectionalLight('#fff', 2);
  const hemi = new THREE.HemisphereLight('#fff', '#000', 1);
  const lights = [sun, hemi];
  const storm = createWeatherSystem({ kind: 'storm', seed: 8 });
  const stormEnv = createWeatherEnvironment({ THREE, weather: storm });
  let flashed = 0;
  for (let i = 0; i < 4000; i++) {
    storm.step(1 / 60);
    stormEnv.flashLight(sun, 1, 3);
    stormEnv.flashLight(hemi, 0.5, 1.2);
    if (sun.intensity > 1.5) flashed++;
    assert.ok(sun.intensity >= 1 && sun.intensity <= 4);
  }
  assert.ok(flashed > 3, `flashes ${flashed}`);
  assert.equal(lights.length, 2);
  assert.ok(stormEnv.sunScale < 0.2 && stormEnv.skyScale < 0.75);
  assert.ok(tintSky && tintFog);
});

function fakeContext() {
  const log = { nodes: [], starts: 0, stops: 0 };
  const param = () => ({ value: 0, setTargetAtTime(v) { this.value = v; }, setValueAtTime() {}, linearRampToValueAtTime() {}, exponentialRampToValueAtTime() {} });
  const node = (kind) => { const n = { kind, connect() { return n; }, disconnect() {}, gain: param(), frequency: param(), Q: param(), playbackRate: param(), start() { log.starts++; }, stop() { log.stops++; } }; log.nodes.push(n); return n; };
  return { log, sampleRate: 8000, currentTime: 0, destination: node('destination'), createGain: () => node('gain'), createBiquadFilter: () => node('filter'),
    createBufferSource: () => node('source'), createBuffer: (c, length) => ({ getChannelData: () => new Float32Array(length) }) };
}

test('audio: rain, wind and thunder follow the weather and the host event; it cleans up', () => {
  const context = fakeContext();
  const weather = createWeatherSystem({ kind: 'storm', quality: 'high' });
  const handlers = {};
  const audio = createWeatherAudio({ context, weather, on: (name, cb) => { handlers[name] = cb; return () => { delete handlers[name]; }; } });
  run(weather, 3);
  audio.update(0.016);
  const gains = context.log.nodes.filter(n => n.kind === 'gain').map(n => n.gain.value);
  assert.ok(gains.filter(v => v > 0.1).length >= 3, gains.join());
  const before = context.log.nodes.length;
  handlers['weather:thunder']({ intensity: 1, distanceM: 800 });
  assert.ok(context.log.nodes.length > before, 'thunder adds a one-shot voice');
  weather.setQuality('minimal');
  weather.setWeather('clear', { transitionS: 0 });
  audio.update(0.016);
  audio.dispose();
  assert.equal(handlers['weather:thunder'], undefined);
  audio.update(0.016);
  assert.throws(() => createWeatherAudio({ weather }), TypeError);
});

test('layer: one object wires precipitation, wet hook and environment together', async () => {
  const weather = createWeatherSystem({ kind: 'storm', quality: 'mid' });
  const scene = new THREE.Scene();
  const visuals = createWeatherVisuals({ THREE, scene, camera: camera(), weather });
  await visuals.prewarm({ compile() {} });
  assert.ok(scene.children.includes(visuals.precip.group));
  run(weather, 5);
  visuals.update(0.1);
  assert.ok(visuals.precip.counts.rain > 0);
  assert.ok(visuals.wet.uniforms.uWxWet.value > 0);
  visuals.dispose();
  assert.equal(scene.children.length, 0);
});
