import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { createWaterWorld } from '../../extensions/water/core.js';
import { createWaterVisuals } from '../../extensions/water/three-layer.js';
import { createWaterSurface, WATER_LOOK } from '../../extensions/water/three-surface.js';
import { waveWeight, WAVES_GLSL, FILTER_PIXEL, FILTER_SPACING } from '../../extensions/water/waves.js';

const bodies = () => [
  { id: 'sea', kind: 'sea', level: -2, shape: { type: 'rect', min: [0, -100], max: [300, 100] },
    bed: { type: 'regions', regions: [{ shape: { type: 'rect', min: [0, -100], max: [40, 100] }, bed: { type: 'flat', depth: -3 } }],
      fallback: { type: 'plane', origin: [40, 0], height: -2.5, slope: [-0.05, 0] } } },
  { id: 'pond', kind: 'lake', style: 'pond', level: 0.1, shape: { type: 'ellipse', center: [-50, 0], radius: [10, 7] }, bed: { type: 'bowl', depth: 1.5 } },
];
const camera = (x = 60, y = 4, z = 0) => { const c = new THREE.PerspectiveCamera(60, 16 / 9, 0.1, 400); c.position.set(x, y, z); c.lookAt(x + 10, -2, z); c.updateMatrixWorld(); return c; };

test('surface: tiles skip dry land, vertices carry the bed and the same modulation the physics uses', () => {
  const world = createWaterWorld({ seed: 2, wind: [7, 1], bodies: bodies() });
  const surface = createWaterSurface({ THREE, world, tile: 96 });
  assert.ok(surface.tiles.every(t => t.x1 > 40 || t.body.id === 'pond'), 'the all-land strip (bed above the level) has no tile');
  surface.update(camera(), 0);
  const tile = surface.tiles.find(t => t.body.id === 'sea' && t.lod === 0) ?? surface.tiles[0];
  const g = tile.mesh.geometry;
  const pos = g.getAttribute('position'), mod = g.getAttribute('aMod'), bed = g.getAttribute('aBed');
  for (let i = 0; i < pos.count; i += 97) {
    const x = pos.getX(i), z = pos.getZ(i);
    assert.ok(Math.abs(mod.getX(i) - world.modulation(x, z, tile.body.id)) < 1e-6);
    assert.ok(Math.abs(bed.getX(i) - world.getBedHeight(x, z)) < 1e-5 || !tile.body.shape.contains(x, z));
  }
  // The uniforms carry the world's waves with phases already reduced.
  const A = surface.uniforms.uWaveA.value, B = surface.uniforms.uWaveB.value;
  assert.ok(A[3] >= 0 && A[3] < Math.PI * 2 && B[0] > 0);
  assert.equal(surface.materials.size, 2, 'one material per style');
  const keys = new Set([...surface.materials.values()].map(m => m.customProgramCacheKey()));
  assert.equal(keys.size, 1, 'one program for every style');
  // Every style knows its bed's colour (the non-refracting tiers tint the bed seen through with it); a game's own wins.
  for (const [style, look] of Object.entries(WATER_LOOK)) assert.match(look.bed, /^#[0-9a-f]{6}$/, `${style} bed`);
  for (const [style, material] of surface.materials) {
    assert.equal(`#${material.uniforms.uBed.value.getHexString()}`, (WATER_LOOK[style] ?? WATER_LOOK.lake).bed);
    assert.equal(material.uniforms.uLook.value.z, (WATER_LOOK[style] ?? WATER_LOOK.lake).sheen ?? 0, `${style} sheen`);
  }
  // Small still water mirrors a little sky (it has no mirrored banks to read as water); open water keeps plain Fresnel.
  assert.ok(WATER_LOOK.pond.sheen > 0 && WATER_LOOK.swamp.sheen > 0);
  for (const style of ['sea', 'harbour', 'canal', 'pool']) assert.equal(WATER_LOOK[style].sheen ?? 0, 0, style);
});

test('surface: LODs follow the camera within a build budget; a tier change rebuilds geometry, never materials', () => {
  const world = createWaterWorld({ seed: 2, wind: [7, 1], bodies: bodies(), quality: 'high' });
  const surface = createWaterSurface({ THREE, world, tile: 48 });
  const before = [...surface.materials.values()];
  for (let i = 0; i < 30; i++) surface.update(camera(60, 4, 0));
  const near = surface.tiles.filter(t => t.lod === 0).length;
  assert.ok(near >= 1, 'a fine tile under the camera');
  const v1 = surface.stats().vertices;
  world.setQuality('minimal');
  surface.setQuality('minimal');
  for (let i = 0; i < 30; i++) surface.update(camera(60, 4, 0));
  assert.ok(surface.stats().vertices < v1, 'coarser on minimal');
  assert.deepEqual([...surface.materials.values()], before);
  assert.equal(surface.uniforms.uTier.value.x, 0, 'no detail normals on minimal');
  assert.equal(surface.uniforms.uTier.value.w, 0, 'no refraction copy on minimal');
  surface.dispose();
});

test('visuals: splashes, rings, underwater camera event, fog and bed material hook', async () => {
  const events = [];
  const world = createWaterWorld({ seed: 3, wind: [5, 0], bodies: bodies(), quality: 'high', emit: (n, d) => events.push([n, d]),
    obstacles: [{ type: 'segment', a: [96, -5], b: [96, 5] }, { type: 'circle', center: [400, 0], radius: 1 }] });
  const scene = new THREE.Scene();
  scene.fog = new THREE.Fog(0xffffff, 10, 200);
  const cam = camera(100, 3, 0);
  const visuals = createWaterVisuals({ THREE, scene, camera: cam, world });
  world.disturb({ x: 104, z: 1, radius: 1, strength: 2, kind: 'splash' });
  visuals.update(0.016);
  assert.ok(visuals.splashes.spawned > 0, 'droplets spawned');
  assert.equal(visuals.surface.uniforms.uRingCount.value, 1, 'one ring in the shader');
  assert.equal(visuals.surface.uniforms.uEdgeCount.value, 1, 'the near wall has a foam lip, the far pillar does not');
  assert.deepEqual(visuals.surface.uniforms.uEdgeA.value[0].toArray(), [96, -5, 96, 5]);
  assert.equal(visuals.underwater, false);
  assert.equal(visuals.backdrop.mesh.visible, false);
  cam.position.y = -4;
  visuals.update(0.016);
  assert.equal(visuals.underwater, true);
  assert.ok(events.some(([n, d]) => n === 'water:camera' && d.underwater && d.body === 'sea'));
  assert.ok(visuals.overlay.mesh.visible);
  assert.ok(visuals.applyFog(scene.fog) && scene.fog.far < 40, 'underwater fog');
  // The backdrop is the fog colour and drawn first, so nothing under water shows the sky. Like three's fog it is encoded
  // for the target it draws into (sRGB on the canvas, linear inside a render target), never tone mapped.
  const backdrop = visuals.backdrop;
  assert.ok(backdrop.mesh.visible && backdrop.mesh.renderOrder < 0);
  assert.equal(backdrop.color.getHex(), scene.fog.color.getHex());
  const uColor = backdrop.material.uniforms.uColor.value;
  const canvas = { getRenderTarget: () => null, outputColorSpace: THREE.SRGBColorSpace, toneMapping: THREE.ACESFilmicToneMapping };
  backdrop.mesh.onBeforeRender(canvas);
  const encoded = new THREE.Color().copy(backdrop.color).convertLinearToSRGB();
  assert.deepEqual(uColor.toArray(), encoded.toArray(), 'sRGB on the canvas');
  assert.ok(uColor.g > backdrop.color.g, 'encoded is brighter than linear');
  backdrop.mesh.onBeforeRender({ ...canvas, getRenderTarget: () => ({ texture: { colorSpace: THREE.SRGBColorSpace } }) });
  assert.deepEqual(uColor.toArray(), backdrop.color.toArray(), 'linear inside a render target');
  cam.position.y = 5;
  visuals.update(0.016);
  assert.equal(visuals.overlay.mesh.visible, false);
  assert.equal(visuals.backdrop.mesh.visible, false);
  // The camera never straddles the surface: inside the band it keeps to the side it came from, and the rig's own
  // position is remembered, so the offset never sticks once the rig moves it clear again.
  const surfaceY = () => world.getSurfaceHeight(cam.position.x, cam.position.z);
  assert.equal(visuals.keepCameraClear(cam), 0, 'well above: untouched');
  cam.position.y = surfaceY() + 0.05;
  visuals.keepCameraClear(cam);
  assert.ok(Math.abs(cam.position.y - (surfaceY() + 0.3)) < 1e-9, 'just over the surface: lifted clear');
  visuals.keepCameraClear(cam);
  assert.ok(Math.abs(cam.position.y - (surfaceY() + 0.3)) < 1e-9, 'a rig that did not move: still clear, no drift');
  cam.position.y = surfaceY() - 0.1;
  visuals.keepCameraClear(cam);
  assert.ok(Math.abs(cam.position.y - (surfaceY() + 0.3)) < 1e-9, 'within the band it keeps to the side it was on');
  cam.position.y = surfaceY() - 0.8;
  assert.equal(visuals.keepCameraClear(cam), 0, 'past the band: it crosses');
  cam.position.y = surfaceY() - 0.05;
  visuals.keepCameraClear(cam);
  assert.ok(Math.abs(cam.position.y - (surfaceY() - 0.3)) < 1e-9, 'now it keeps under');
  cam.position.y = 5;
  assert.equal(visuals.keepCameraClear(cam), 0);
  assert.equal(cam.position.y, 5, 'the rig moved it clear: no offset left');
  // A diver's camera goes under even from above; a surface swimmer's stays over even from below.
  cam.position.y = surfaceY() + 0.1;
  visuals.keepCameraClear(cam, 0.3, -1);
  assert.ok(Math.abs(cam.position.y - (surfaceY() - 0.3)) < 1e-9, 'prefer under');
  cam.position.y = surfaceY() - 0.1;
  visuals.keepCameraClear(cam, 0.3, 1);
  assert.ok(Math.abs(cam.position.y - (surfaceY() + 0.3)) < 1e-9, 'prefer over');
  cam.position.y = 5;
  assert.equal(visuals.keepCameraClear(cam, 0.3, -1), 0, 'a preference never pulls a camera that is clear');
  // Bed hook: patches a standard material's shader once and shares one program key.
  const a = visuals.beds.apply(new THREE.MeshStandardMaterial(), { level: -2 });
  const b = visuals.beds.apply(new THREE.MeshStandardMaterial({ color: '#c2b280' }), { level: 0.1 });
  assert.equal(a.customProgramCacheKey(), b.customProgramCacheKey());
  // a pond's bank takes none of the sea's swell; a beach all of it
  const bank = visuals.beds.apply(new THREE.MeshStandardMaterial(), { level: 0.05, swell: 0.04 });
  assert.equal(bank.userData.waterBed.uBedSwellScale.value, 0.04);
  assert.equal(a.userData.waterBed.uBedSwellScale.value, 1);
  // a park bed turns to its lawn above the waterline, per pixel (uniforms only: the same program)
  const lawn = visuals.beds.apply(new THREE.MeshStandardMaterial(), { level: 0.05, bank: '#718658' });
  assert.equal(lawn.userData.waterBed.uBedBankOn.value, 1);
  assert.equal(`#${lawn.userData.waterBed.uBedBank.value.getHexString()}`, '#718658');
  assert.equal(a.userData.waterBed.uBedBankOn.value, 0);
  assert.equal(lawn.customProgramCacheKey(), a.customProgramCacheKey());
  // a murky pond's bed: a share of the caustics and the water's tint within a metre or so
  const murky = visuals.beds.apply(new THREE.MeshStandardMaterial(), { level: 0.05, caustics: 0.3, tintDepth: 1.2 });
  assert.equal(murky.userData.waterBed.uBedCausticScale.value, 0.3);
  assert.equal(murky.userData.waterBed.uBedTintDepth.value, 1.2);
  assert.equal(a.userData.waterBed.uBedCausticScale.value, 1);
  assert.equal(murky.customProgramCacheKey(), a.customProgramCacheKey());
  const shader = { uniforms: {}, vertexShader: '#include <common>\n#include <project_vertex>', fragmentShader: '#include <common>\n#include <color_fragment>\n#include <roughnessmap_fragment>\n#include <emissivemap_fragment>' };
  a.onBeforeCompile(shader);
  assert.ok(shader.fragmentShader.includes('bedWet') && shader.uniforms.uBedLevel.value === -2);
  assert.ok(shader.fragmentShader.includes('uBedBankOn') && shader.uniforms.uBedBankOn.value === 0);
  assert.ok(shader.fragmentShader.includes('uBedCausticScale') && shader.uniforms.uBedTintDepth.value === 3);
  const geo = visuals.bedGeometry({ body: 'pond', min: [-60, -7], max: [-40, 7], step: 1 });
  assert.ok(geo.getAttribute('position').count === 21 * 15);
  // Minimal: no particles at all.
  world.setQuality('minimal');
  visuals.setQuality('minimal');
  assert.equal(visuals.splashes.mesh.visible, false);
  visuals.dispose();
});

test('shaders: no ShaderMaterial re-includes the chunks three prepends; toneMapping() is guarded for render targets', () => {
  const world = createWaterWorld({ seed: 2, bodies: bodies() });
  const visuals = createWaterVisuals({ THREE, world, scene: new THREE.Scene() });
  // The underwater overlay is raw: its program key holds no light, shadow, fog or tone-mapping state, so the program
  // prewarm compiled is the one it draws with after the game changed any of those (it linked in play on minimal and low).
  const overlay = visuals.overlay.mesh.material;
  assert.ok(overlay.isRawShaderMaterial, 'raw underwater overlay');
  assert.ok(visuals.backdrop.material.isRawShaderMaterial, 'raw underwater backdrop');
  assert.match(overlay.vertexShader, /attribute vec3 position;/);
  assert.match(overlay.fragmentShader, /precision mediump float;/);
  const materials = [...visuals.surface.materials.values(), visuals.splashes.mesh.material];
  for (const material of materials) {
    assert.ok(material.isShaderMaterial && !material.isRawShaderMaterial, material.name);
    // three adds tonemapping_pars_fragment and colorspace_pars_fragment to every ShaderMaterial's fragment prefix:
    // including them again is a GLSL redefinition (the program fails to link on every GPU).
    assert.doesNotMatch(material.fragmentShader, /#include <(tonemapping|colorspace)_pars_fragment>/, material.name);
    // toneMapping() is only defined when the target is tone mapped, so every call sits under #ifdef TONE_MAPPING.
    const code = material.fragmentShader.replace(/\/\/[^\n]*/g, '');
    for (const { index } of code.matchAll(/toneMapping\(/g)) {
      const before = code.slice(0, index);
      assert.ok(before.lastIndexOf('#ifdef TONE_MAPPING') > before.lastIndexOf('#endif'), `${material.name}: unguarded toneMapping()`);
    }
  }
  visuals.dispose();
});

test('surface: far water fades the waves its vertices or pixels cannot carry; near the camera the drawing is the query', () => {
  const world = createWaterWorld({ seed: 2, wind: [7, 1], bodies: bodies() });
  const surface = createWaterSurface({ THREE, world, tile: 96 });
  // The default wave set's shortest wave is 6 m (+-6 %): on low, mid and high the near mesh and a near pixel keep every wave whole.
  const shortest = 6 * 0.94;
  for (const spacing of [0.8, 1, 1.5]) {
    for (const wavelength of [shortest, 8, 20, 120]) assert.deepEqual(waveWeight(wavelength, spacing, 0.5), { displacement: 1, normal: 1 });
  }
  // Minimal's 2 m mesh draws the shortest wave at about 0.8 and every longer one whole.
  const minimal = waveWeight(shortest, 2, 0.5);
  assert.ok(minimal.displacement > 0.75 && minimal.displacement < 1, `minimal shortest ${minimal.displacement}`);
  assert.equal(waveWeight(8, 2, 0.5).displacement, 1);
  // Far out (6.4 m LOD, 10 m pixel footprint) the short waves are gone, the long swell stays in the geometry.
  assert.deepEqual(waveWeight(shortest, 6.4, 10), { displacement: 0, normal: 0 });
  assert.equal(waveWeight(120, 6.4, 10).displacement, 1);
  assert.equal(waveWeight(120, 6.4, 60).normal, 0, 'a wave the pixels cannot carry leaves the normal');
  // The shader uses the same edges.
  assert.ok(WAVES_GLSL.includes(`${FILTER_SPACING[0].toFixed(3)}, ${FILTER_SPACING[1].toFixed(3)}, spacing`));
  assert.ok(WAVES_GLSL.includes(`${FILTER_PIXEL[0].toFixed(3)}, ${FILTER_PIXEL[1].toFixed(3)}, footprint`));
  // The filter's spacing follows the tier; the LOD distances and factors are the surface's own.
  const filter = surface.uniforms.uFilter.value;
  assert.equal(filter.x, 0.8);
  world.setQuality('minimal');
  surface.setQuality('minimal');
  assert.equal(filter.x, 2);
  assert.deepEqual([filter.y, filter.z], [56, 150]);
  assert.deepEqual(surface.uniforms.uLodFactor.value.toArray(), [1, 2.5, 8]);
  surface.dispose();
});
