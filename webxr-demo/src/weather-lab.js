// Weather lab (C13): a small street with the weather extension driving everything. The core (extensions/weather/core.js) is
// engine-agnostic; this page is the three.js side: rain/snow around the camera, a wet-surface hook on the road and walls, fog and sky
// tint, a lightning flash on the lights that already exist, optional WebAudio. Docs: docs/weather_system.md.
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { createHost } from './vendor/extensions/host/index.js';
import weatherExtension, { WEATHER_KINDS } from './vendor/extensions/weather/index.js';
import { createWeatherVisuals } from './vendor/extensions/weather/three-layer.js';
import { createWeatherAudio } from './vendor/extensions/weather/audio.js';

const $ = id => document.getElementById(id);
const params = new URLSearchParams(location.search);
const TIERS = ['minimal', 'low', 'mid', 'high'];
const scene = new THREE.Scene();
scene.background = new THREE.Color('#a8c9df');
scene.fog = new THREE.Fog('#a8c9df', 60, 300);
const renderer = new THREE.WebGLRenderer({ antialias: true });
renderer.setSize(innerWidth, innerHeight);
renderer.setPixelRatio(Math.min(devicePixelRatio, 1.5));
renderer.toneMapping = THREE.ACESFilmicToneMapping;
document.body.prepend(renderer.domElement);
const camera = new THREE.PerspectiveCamera(58, innerWidth / innerHeight, 0.1, 400);
camera.position.set(9, 3.2, 22);
const controls = new OrbitControls(camera, renderer.domElement);
controls.target.set(0, 1.5, 4);
controls.update();
const hemisphere = new THREE.HemisphereLight('#e0eef0', '#8f7e68', 2.1);
const sun = new THREE.DirectionalLight('#fff0d6', 2.4);
sun.position.set(-30, 50, 20);
scene.add(hemisphere, sun);

const host = createHost({ THREE, scene, renderer, camera, quality: Number(params.get('quality') ?? 3) });
const weather = await host.load(weatherExtension({ seed: Number(params.get('seed') ?? 1704), defaultTransitionS: 6, visuals: true }));
if (!weather) throw new Error('weather extension failed');
const visuals = weather.visuals;

// Street: a road with lane marks, pavements and boxy buildings. wet.apply() before the first render, never after.
const road = new THREE.MeshStandardMaterial({ color: '#4a4d52', roughness: 0.93 });
const pavement = new THREE.MeshStandardMaterial({ color: '#8a8d88', roughness: 0.9 });
const wall = new THREE.MeshStandardMaterial({ color: '#b4a58f', roughness: 0.85 });
const paint = new THREE.MeshStandardMaterial({ color: '#d8d6c4', roughness: 0.8 });
for (const material of [road, pavement, wall, paint]) visuals.wet.apply(material);
const add = (geometry, material, x, y, z) => { const m = new THREE.Mesh(geometry, material); m.position.set(x, y, z); scene.add(m); return m; };
add(new THREE.PlaneGeometry(260, 260).rotateX(-Math.PI / 2), pavement, 0, -0.02, 0);
add(new THREE.PlaneGeometry(10, 260).rotateX(-Math.PI / 2), road, 0, 0, 0);
for (let z = -120; z < 120; z += 8) add(new THREE.PlaneGeometry(0.25, 3).rotateX(-Math.PI / 2), paint, 0, 0.01, z);
let seed = 7;
const random = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
for (let i = 0; i < 36; i++) {
  const side = i % 2 ? 1 : -1, height = 6 + random() * 24, depth = 8 + random() * 8;
  add(new THREE.BoxGeometry(9 + random() * 5, height, depth), wall, side * (11 + random() * 6), height / 2, -110 + (i >> 1) * 12.5);
}
for (let i = 0; i < 6; i++) add(new THREE.CylinderGeometry(0.4, 0.4, 3, 8), wall, i % 2 ? 4 : -4, 1.5, -5 + i * 6);

await visuals.prewarm(renderer, camera);

// ---- UI
const kindsRow = $('kinds');
for (const kind of WEATHER_KINDS) {
  const button = document.createElement('button');
  button.textContent = kind;
  button.dataset.kind = kind;
  button.addEventListener('click', () => { weather.setAuto(false); weather.setWeather(kind); });
  kindsRow.append(button);
}
$('auto').addEventListener('click', () => { weather.releaseOverride(); weather.setAuto(!weather.auto); });
$('cycle').addEventListener('click', () => { weather.setAuto(false); weather.cycle(1); });
let speed = 1;
$('speed').addEventListener('click', () => { speed = speed === 1 ? 20 : speed === 20 ? 120 : 1; $('speed').textContent = `Time ×${speed}`; });
$('quality').addEventListener('change', () => host.setQuality(Number($('quality').value)));
const hourInput = $('hour');
const logLines = [];
const log = text => { logLines.unshift(`${weather.timeS.toFixed(0)}s ${text}`); logLines.length = Math.min(logLines.length, 8); $('log').textContent = logLines.join('\n'); };
host.on('weather:change', e => log(`${e.from} → ${e.to} (${e.cause})`));
host.on('weather:lightning', e => log(`lightning ${e.distanceM.toFixed(0)} m, ${e.strokes} stroke(s)`));
host.on('weather:thunder', e => log(`thunder after ${e.delayS.toFixed(1)} s`));
host.on('weather:precipitation', e => log(`precipitation: ${e.type} ${e.intensity.toFixed(2)}`));

let audio = null;
if (params.has('audio')) {
  const resume = () => {
    if (audio) return;
    const context = new AudioContext();
    audio = createWeatherAudio({ context, destination: context.destination, weather, on: host.on });
  };
  addEventListener('pointerdown', resume, { once: true });
}

// ---- frame
const sky = new THREE.Color(), base = new THREE.Color(), dayColor = new THREE.Color('#a8c9df'), nightColor = new THREE.Color('#14213e');
const clock = new THREE.Clock();
renderer.setAnimationLoop(() => {
  const dt = Math.min(clock.getDelta(), 0.1);
  let hour = Number(hourInput.value);
  hour = (hour + dt * speed / 60) % 24;
  hourInput.value = hour;
  weather.setTimeOfDay(hour);
  host.update(dt);
  if (speed > 1) weather.step(dt * (speed - 1)); // fast-forward the weather clock without speeding up the particles
  const daylight = THREE.MathUtils.smoothstep(Math.sin((hour - 6) / 24 * Math.PI * 2), -0.18, 0.24);
  base.copy(nightColor).lerp(dayColor, daylight);
  visuals.env.tintSky(sky, base, daylight);
  scene.background.copy(sky);
  visuals.env.tintFog(scene.fog.color, sky, daylight);
  visuals.env.fogRange(scene.fog, 60, 300);
  const hemi = (0.5 + 1.6 * daylight) * (1 - 0.3 * weather.cloudCover);
  visuals.env.flashLight(hemisphere, hemi, 2.4);
  sun.intensity = 2.4 * daylight * weather.sunlight;
  visuals.wet.setSky(scene.background);
  visuals.precip.setLightLevel(0.25 + 0.75 * daylight + weather.lightning);
  controls.update();
  audio?.update(dt);
  renderer.render(scene, camera);
  for (const button of kindsRow.children) button.classList.toggle('on', button.dataset.kind === weather.kind);
  $('auto').classList.toggle('on', weather.auto);
  const w = weather.wind;
  $('status').textContent = [`kind ${weather.kind}${weather.transitioning ? ` (from ${weather.previousKind})` : ''}`,
    `${weather.precipitationType} ${weather.precipitationIntensity.toFixed(2)} · cloud ${weather.cloudCover.toFixed(2)} · fog ${weather.fogDensity.toFixed(2)}`,
    `wind ${weather.windSpeed.toFixed(1)} m/s (${w[0].toFixed(1)}, ${w[2].toFixed(1)}) · ${weather.temperatureC.toFixed(1)} °C`,
    `wet ${weather.wetness.toFixed(2)} · puddles ${weather.puddles.toFixed(2)} · snow ${weather.snowCover.toFixed(2)}`,
    `grip ${weather.gripScale('asphalt').toFixed(2)} · visibility ${weather.visibility().toFixed(0)} m · tier ${weather.quality}`].join('\n');
});
addEventListener('resize', () => { renderer.setSize(innerWidth, innerHeight); camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); });
window.__weather = { weather, host, visuals, THREE, scene, renderer, camera, setQuality: tier => host.setQuality(TIERS.indexOf(tier)) };
