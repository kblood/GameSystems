// sky kit: the light budget (sun against skylight by day and by night, the environment's share), the env-rebake
// thresholds, the per-tier features, and the three.js dome and environment objects (built, not rendered).
import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import {
  LIGHTING_PRESETS, SKY_FEATURES, createSkyDome, envChanged, envSignature, lightingPreset, skyDefines, skyFeatures, skyIrradiance, skyLighting,
} from '../../extensions/sky/index.js';

const colour = (r, g, b) => ({ r, g, b });

test('realistic daylight: a strong sun against a dim sky, so shadow sides read darker than sunlit ones', () => {
  const day = skyLighting({ sunHeight: 0.87 }, 'realistic');
  assert.ok(day.sun >= 3.5 && day.sun <= 4, `sun ${day.sun}`);
  assert.ok(Math.abs(day.sky - 1) < 0.05, `skylight ${day.sky}`);
  // A sunlit wall facing the sun at 45 degrees against one in shade: irradiance sun*cos + sky (hemisphere units).
  const lit = day.sun * Math.SQRT1_2 + day.sky, shade = day.sky;
  assert.ok(lit / shade > 3, `sun/shade ratio ${lit / shade}`);
  const legacy = skyLighting({ sunHeight: 0.87 }, 'legacy');
  assert.ok((legacy.sun * Math.SQRT1_2 + legacy.sky) / legacy.sky < 2, 'the legacy preset is the flat look');
});

test('night: the skylight drops to about 0.2, the sun is gone, the moon is up', () => {
  const night = skyLighting({ sunHeight: -0.7 });
  assert.equal(night.sun, 0);
  assert.ok(Math.abs(night.sky - 0.2) < 0.02, `night sky ${night.sky}`);
  assert.ok(night.moon > 0.3);
  assert.ok(night.exposure > 0 && night.exposure <= 1.1);
  const cloudy = skyLighting({ sunHeight: -0.7, cloudCover: 1 });
  assert.ok(cloudy.moon < night.moon, 'cloud hides the moon');
});

test('overcast: the direct sun goes with the weather, the skylight dims less', () => {
  const clear = skyLighting({ sunHeight: 0.7 });
  const overcast = skyLighting({ sunHeight: 0.7, sunlight: 0.2, cloudCover: 0.9 });
  assert.ok(overcast.sun < clear.sun * 0.25);
  assert.ok(overcast.sky > clear.sky * 0.7 && overcast.sky < clear.sky);
});

test('with an environment map the skylight is shared: the total fill stays the preset\'s', () => {
  const env = 0.4;
  const shared = skyLighting({ sunHeight: 0.8, envIrradiance: env });
  const alone = skyLighting({ sunHeight: 0.8 });
  assert.ok(shared.environment > 0);
  // Hemisphere I gives a white surface I / pi; the environment k * E.
  const total = shared.sky / Math.PI + shared.environment * env;
  assert.ok(Math.abs(total - alone.sky / Math.PI) < 1e-6, `fill ${total} vs ${alone.sky / Math.PI}`);
  assert.ok(shared.sky < alone.sky);
  // A very dark environment clamps its intensity; the hemisphere then carries the rest.
  const dark = skyLighting({ sunHeight: -0.6, envIrradiance: 0.0005 });
  assert.equal(dark.environment, LIGHTING_PRESETS.realistic.envMax);
  assert.ok(dark.sky > 0 && dark.sky <= skyLighting({ sunHeight: -0.6 }).sky);
  assert.throws(() => lightingPreset('nope'), RangeError);
});

test('skyIrradiance weighs the zenith and the sky above the horizon; cloud pulls it towards the cloud colour', () => {
  const blue = { zenith: colour(0.1, 0.25, 0.7), sky: colour(0.3, 0.5, 0.8), horizon: colour(0.7, 0.75, 0.8) };
  const e = skyIrradiance(blue);
  assert.ok(e > 0.2 && e < 0.6, `${e}`);
  const grey = skyIrradiance({ ...blue, cloud: colour(0.2, 0.2, 0.2) }, 1);
  assert.ok(grey < e);
});

test('envChanged: the sun moving a few degrees, a colour shift or the clouds trigger a rebake; noise does not', () => {
  const base = { sunDirection: { x: 0, y: 0.8, z: 0.6 }, moonDirection: { x: 0, y: -0.8, z: -0.6 }, zenith: colour(0.1, 0.2, 0.6),
    sky: colour(0.3, 0.5, 0.8), horizon: colour(0.7, 0.75, 0.8), ground: colour(0.1, 0.1, 0.1), cloudCover: 0.1, night: 0 };
  const a = envSignature(base);
  assert.equal(envChanged(null, a), true);
  assert.equal(envChanged(a, envSignature({ ...base })), false);
  assert.equal(envChanged(a, envSignature({ ...base, sunDirection: { x: 0, y: 0.801, z: 0.5987 } })), false, 'a hair of sun motion');
  const turned = Math.atan2(0.6, 0.8) + 0.06;
  assert.equal(envChanged(a, envSignature({ ...base, sunDirection: { x: 0, y: Math.cos(turned), z: Math.sin(turned) } })), true);
  assert.equal(envChanged(a, envSignature({ ...base, sky: colour(0.3, 0.42, 0.7) })), true);
  assert.equal(envChanged(a, envSignature({ ...base, cloudCover: 0.3 })), true);
  // A dark night sky is judged on its own scale: a 50 % brightening shows.
  const night = { ...base, zenith: colour(0.004, 0.006, 0.02), sky: colour(0.006, 0.01, 0.03), night: 1 };
  assert.equal(envChanged(envSignature(night), envSignature({ ...night, sky: colour(0.009, 0.015, 0.045) })), true);
});

test('tiers: MINIMAL draws the gradient only and has no environment map; LOW and up reflect the sky', () => {
  assert.deepEqual(skyDefines(SKY_FEATURES.MINIMAL), { SKY_CLOUDS: 0 });
  for (const tier of ['LOW', 'MEDIUM', 'HIGH']) {
    const f = skyFeatures(tier);
    assert.ok(f.sun && f.moon && f.stars && f.clouds > 0 && f.envSize >= 64, tier);
  }
  assert.equal(skyFeatures('minimal').envSize, 0);
});

test('the dome: one far-plane draw after the opaque scene, uniforms only per frame, a relink only when the features change', () => {
  const dome = createSkyDome({ THREE, tier: 'HIGH' });
  assert.equal(dome.mesh.frustumCulled, false);
  assert.equal(dome.material.depthWrite, false);
  assert.ok(dome.mesh.renderOrder > 1000);
  assert.ok('SKY_SUN' in dome.material.defines && 'SKY_STARS' in dome.material.defines);
  const version = dome.material.version;
  dome.update({ sunDirection: new THREE.Vector3(1, 1, 0), zenith: new THREE.Color(0.1, 0.2, 0.5), sky: new THREE.Color(0.3, 0.4, 0.6),
    horizon: new THREE.Color(0.7, 0.7, 0.7), cloudCover: 0.5, night: 0.2, time: 12 });
  assert.equal(dome.material.version, version, 'update touches uniforms only');
  assert.ok(Math.abs(dome.uniforms.skySunDir.value.length() - 1) < 1e-6);
  assert.ok(dome.uniforms.skyMoonDir.value.dot(dome.uniforms.skySunDir.value) < -0.99, 'the moon opposite the sun by default');
  assert.equal(dome.uniforms.skyState.value.x, 0.5);
  assert.equal(dome.setTier('MEDIUM'), true, 'fewer cloud octaves relink the dome');
  assert.equal(dome.setTier('MEDIUM'), false);
  assert.equal(dome.setTier('MINIMAL'), true);
  assert.deepEqual(dome.material.defines, { SKY_CLOUDS: 0 });
  dome.dispose();
});

test('sky dome: bandTop moves the haze-to-sky height and stays above zero', async () => {
  const THREE = await import('three');
  const { createSkyDome } = await import('../../extensions/sky/index.js');
  const dome = createSkyDome({ THREE, tier: 'LOW' });
  assert.equal(dome.uniforms.skyBandTop.value, 0.42);
  dome.update({ bandTop: 0.21 });
  assert.equal(dome.uniforms.skyBandTop.value, 0.21);
  dome.update({ bandTop: 0 });
  assert.ok(dome.uniforms.skyBandTop.value > 0);
  dome.dispose();
});
