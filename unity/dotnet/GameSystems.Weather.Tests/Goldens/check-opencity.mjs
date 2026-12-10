// Cross-check: the sky kit's clock.js (the source of the Unity time-of-day goldens) against OpenCity's own
// src/game/time-weather.js, which still carries its private copy of the same maths. Runs time-weather.js headless with
// ?sky=flat&env=off, the GameSystems extensions as its vendor folder and OpenCity's three.js, sweeps the hour under a few
// weathers and compares the sun and moon, the light intensities, exposure, sky colour, lamps, crowd density and the clock.
//
//   node check-opencity.mjs <OpenCity checkout with node_modules> [<OpenCity git ref, default: the working tree>]
//
// Exit 0 when every value agrees to 1e-12. Writes nothing into either repository (it stages a temp folder).
import { execFileSync } from 'node:child_process';
import { cpSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const gameSystems = resolve(here, '../../../..');
const [openCity, ref] = process.argv.slice(2);
if (!openCity) { console.error('usage: node check-opencity.mjs <OpenCity dir> [ref]'); process.exit(2); }

const stage = mkdtempSync(join(tmpdir(), 'u3w-opencity-'));
let failures = 0, compared = 0, worst = 0;
try {
  const source = ref
    ? execFileSync('git', ['-C', openCity, 'show', `${ref}:src/game/time-weather.js`], { encoding: 'utf8' })
    : readFileSync(join(openCity, 'src/game/time-weather.js'), 'utf8');
  mkdirSync(join(stage, 'src/game'), { recursive: true });
  writeFileSync(join(stage, 'src/game/time-weather.js'), source);
  cpSync(join(gameSystems, 'extensions'), join(stage, 'src/vendor/extensions'), { recursive: true, filter: p => !/\.(glb|png|jpg|bin|blend|wav|ogg|opus)$/i.test(p) });
  writeFileSync(join(stage, 'package.json'), '{"type":"module"}');
  cpSync(join(openCity, 'node_modules/three/package.json'), join(stage, 'node_modules/three/package.json'));
  cpSync(join(openCity, 'node_modules/three/build'), join(stage, 'node_modules/three/build'), { recursive: true });

  globalThis.document = { createElement: () => ({ setAttribute() {}, style: {}, textContent: '', remove() {} }) };
  const THREE = await import(pathToFileURL(join(stage, 'node_modules/three/build/three.module.js')).href);
  const { createTimeWeather } = await import(pathToFileURL(join(stage, 'src/game/time-weather.js')).href);
  const kit = await import(pathToFileURL(join(gameSystems, 'extensions/sky/clock.js')).href);
  const { skyLighting, LIGHTING_PRESETS } = await import(pathToFileURL(join(gameSystems, 'extensions/sky/core.js')).href);
  const { tintSky } = await import(pathToFileURL(join(gameSystems, 'extensions/weather/three-environment.js')).href);

  const near = (what, got, want) => {
    compared++;
    const err = Math.abs(got - want);
    worst = Math.max(worst, err);
    if (!(err <= 1e-12)) { failures++; if (failures < 20) console.error(`MISMATCH ${what}: opencity ${got} kit ${want}`); }
  };
  const same = (what, got, want) => { compared++; if (got !== want) { failures++; console.error(`MISMATCH ${what}: opencity ${got} kit ${want}`); } };

  for (const light of ['realistic', 'legacy']) for (const weather of ['clear', 'overcast', 'rain', 'storm', 'fog', 'snow']) {
    const scene = new THREE.Scene();
    scene.background = new THREE.Color();
    scene.fog = new THREE.Fog(0xffffff, 50, 900);
    const renderer = { domElement: { parentElement: { append() {} }, height: 1080 }, toneMappingExposure: 1 };
    const hemisphere = new THREE.HemisphereLight();
    const sun = new THREE.DirectionalLight();
    const camera = new THREE.PerspectiveCamera();
    const params = new URLSearchParams(`sky=flat&env=off&hour=12&weatherSeed=1704&weather=${weather}&light=${light}`);
    const tw = createTimeWeather({ scene, renderer, hemisphere, sun, params, now: 0, camera, tier: 'HIGH' });
    const moon = scene.children.find(o => o.isDirectionalLight);
    const ambient = scene.children.find(o => o.isAmbientLight);
    const w = tw.system;
    for (let i = 0; i <= 24 * 16; i++) {
      const hour = i / 16 + (i % 3) * 0.0137;
      tw.setHour(hour);
      tw.light(camera, 'HIGH');
      const at = `${light}/${weather}@${hour.toFixed(4)}`;
      const dir = kit.sunDirection(kit.wrapHour(hour));
      near(`${at} sun.x`, tw.direction.x, dir[0]); near(`${at} sun.y`, tw.direction.y, dir[1]); near(`${at} sun.z`, tw.direction.z, dir[2]);
      const moonPos = moon.position.clone().divideScalar(-60);
      const mdir = kit.moonDirection(kit.wrapHour(hour));
      near(`${at} moon.x`, -moonPos.x, mdir[0]); near(`${at} moon.y`, -moonPos.y, mdir[1]); near(`${at} moon.z`, -moonPos.z, mdir[2]);
      const lit = skyLighting({ sunHeight: dir[1], sunlight: w.sunlight, cloudCover: w.cloudCover, stormLevel: w.stormLevel, envIrradiance: 0 }, LIGHTING_PRESETS[light]);
      // Lightning adds a flash on top of these lights; compare only flash-free frames.
      if (w.lightning === 0) {
        near(`${at} sunI`, sun.intensity, lit.sun); near(`${at} moonI`, moon.intensity, lit.moon);
        near(`${at} ambient`, ambient.intensity, lit.ambient); near(`${at} hemi`, hemisphere.intensity, lit.sky);
        const base = kit.baseSkyColour(dir[1]);
        const tinted = tintSky({ r: 0, g: 0, b: 0 }, { r: base[0], g: base[1], b: base[2] }, w, kit.dayFactors(dir[1]).daylight);
        near(`${at} sky.r`, scene.background.r, tinted.r); near(`${at} sky.g`, scene.background.g, tinted.g); near(`${at} sky.b`, scene.background.b, tinted.b);
      }
      near(`${at} exposure`, renderer.toneMappingExposure, lit.exposure);
      const sc = kit.sunColour(dir[1]);
      near(`${at} sunColour.r`, sun.color.r, sc[0]); near(`${at} sunColour.g`, sun.color.g, sc[1]); near(`${at} sunColour.b`, sun.color.b, sc[2]);
      near(`${at} dark`, tw.dark, kit.dayFactors(dir[1]).dark);
      same(`${at} lamps`, tw.lampsOn, kit.lampsOn(tw.hour, { rain: w.rainIntensity, snow: w.snowIntensity, fog: w.fogDensity, storm: w.stormLevel }));
      near(`${at} density`, tw.density, kit.streetDensity(tw.hour, w.shelterUrgency()));
    }
    // The clock: frame times in ms through tick, against createDayClock in seconds.
    tw.setHour(5.5);
    tw.setDaySeconds(600);
    const clock = kit.createDayClock({ hour: 5.5, daySeconds: 600 });
    let t = 0;
    for (let i = 0; i < 400; i++) {
      t += [16, 33, 7, 250, 45000][i % 5];
      tw.tick(t);
      clock.tick([16, 33, 7, 250, 45000][i % 5] / 1000);
      near(`${light}/${weather} tick ${i} hour`, tw.hour, clock.hour);
    }
    tw.dispose();
  }
} finally {
  rmSync(stage, { recursive: true, force: true });
}
console.log(`${compared} values compared, worst |diff| ${worst}, ${failures} mismatches`);
process.exit(failures ? 1 : 0);
