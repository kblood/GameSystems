// impostors: the hemi-octahedral grid, the yaw-ring atlas layout and its least-recently-used slots (no GPU: a stub renderer
// records the tiles), and the run-time LOD helper of the lod extension on a three.js geometry.
import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { atlasBytes, createAtlasTarget, createOctahedralMaterial, createYawRingAtlas, createYawRingMaterial, hemiOctaGridToDir, PART, renderTiles, withCaptureMaterials }
  from '../src/vendor/extensions/impostors/index.js';
import { geometryLODs, simplifierReady, triangleCount } from '../src/vendor/extensions/lod/index.js';

function stubRenderer() {
  const calls = [];
  let target = null, scissor = false, ratio = 1, color = new THREE.Color(), alpha = 1;
  return {
    calls, autoClear: true, shadowMap: { autoUpdate: true }, xr: { enabled: false },
    getRenderTarget: () => target, setRenderTarget(t) { target = t; },
    getScissorTest: () => scissor, setScissorTest(v) { scissor = v; },
    getClearAlpha: () => alpha, getClearColor: c => c.copy(color), setClearColor(c, a) { color = new THREE.Color(c); alpha = a; },
    getViewport: v => v.set(0, 0, 100, 100), setViewport(...args) { calls.push(['viewport', ...args]); },
    getScissor: v => v.set(0, 0, 100, 100), setScissor() {}, getPixelRatio: () => ratio, setPixelRatio(r) { ratio = r; },
    clear() {}, render(object, camera) { calls.push(['render', object, camera]); },
  };
}

test('hemi-octahedral grid corners and centre map to the horizon and the zenith', () => {
  const v = new THREE.Vector3();
  assert.ok(Math.abs(hemiOctaGridToDir(0.5, 0.5, v).y - 1) < 1e-6, 'centre looks straight down');
  for (const [u, w] of [[0, 0], [1, 0], [0, 1], [1, 1]]) assert.ok(Math.abs(hemiOctaGridToDir(u, w, v).y) < 1e-6, 'corners on the horizon');
  assert.equal(PART.TINT, 1);
  assert.equal(PART.LAMP, 4);
});

test('renderTiles restores the renderer and rebuilds mipmaps only after the last tile', () => {
  const renderer = stubRenderer();
  const target = new THREE.WebGLRenderTarget(64, 64, { count: 2 });
  const flags = [];
  const object = new THREE.Object3D(), camera = new THREE.PerspectiveCamera();
  const original = renderer.render;
  renderer.render = (o, c) => { flags.push(target.textures[0].generateMipmaps); original(o, c); };
  renderTiles(renderer, target, render => { for (let i = 0; i < 3; i++) render(object, camera, i * 16, 0, 16, 16); });
  assert.deepEqual(flags, [false, false, true]);
  assert.equal(renderer.getRenderTarget(), null);
  assert.equal(renderer.autoClear, true);
  assert.equal(renderer.shadowMap.autoUpdate, true);
  assert.equal(target.textures[0].generateMipmaps, false);
});

test('a yaw-ring atlas lays out yaws x phases per slot and recycles the least recently used look', () => {
  const renderer = stubRenderer();
  const atlas = createYawRingAtlas(renderer, { slots: 3, yaws: 8, phases: 4, tile: [16, 32] });
  assert.equal(atlas.width % (8 * 16), 0);
  assert.equal(atlas.height % (4 * 32), 0);
  assert.equal(atlas.bytes, atlasBytes(atlas.width, atlas.height));
  const person = new THREE.Group();
  person.add(new THREE.Mesh(new THREE.BoxGeometry(0.4, 1.7, 0.3), new THREE.MeshStandardMaterial({ name: 'Skin' })));
  const phases = [];
  const a = atlas.bake('a', person, phase => phases.push(phase));
  assert.deepEqual(phases, [0, 1, 2, 3]);
  assert.equal(renderer.calls.filter(([kind]) => kind === 'render').length, 8 * 4);
  const b = atlas.bake('b', person), c = atlas.bake('c', person);
  assert.deepEqual(new Set([a, b, c]).size, 3);
  atlas.slotOf('a');
  const d = atlas.bake('d', person);
  assert.equal(d, b, 'b was used least recently');
  assert.equal(atlas.slotOf('b'), -1);
  assert.equal(atlas.slotOf('a'), a);
  assert.equal(person.children[0].material.name, 'Skin', 'materials restored after capture');
});

test('a yaw-ring atlas with hold never evicts a look drawn in the last frames: the bake is refused instead', () => {
  const renderer = stubRenderer();
  const atlas = createYawRingAtlas(renderer, { slots: 2, yaws: 4, phases: 1, tile: [8, 16], hold: 3 });
  const person = new THREE.Group().add(new THREE.Mesh(new THREE.BoxGeometry(0.4, 1.7, 0.3), new THREE.MeshStandardMaterial()));
  const a = atlas.bake('a', person), b = atlas.bake('b', person);
  assert.ok(a >= 0 && b >= 0);
  atlas.tick();
  atlas.slotOf('a');
  atlas.slotOf('b');
  const renders = renderer.calls.length;
  assert.equal(atlas.canBake('c'), false);
  assert.equal(atlas.bake('c', person), -1, 'both looks are on screen');
  assert.equal(renderer.calls.length, renders, 'a refused bake draws nothing');
  assert.equal(atlas.slotOf('a'), a);
  for (let i = 0; i < 3; i++) { atlas.tick(); atlas.slotOf('a'); }
  assert.equal(atlas.canBake('c'), true, 'b has not been drawn for 3 frames');
  assert.equal(atlas.bake('c', person), b);
  assert.equal(atlas.has('b'), false);
});

test('geometryLODs: index-only levels share every attribute (skin weights included) and keep groups', async () => {
  await simplifierReady();
  const geometry = new THREE.SphereGeometry(0.5, 64, 48);
  const count = geometry.attributes.position.count;
  geometry.setAttribute('skinIndex', new THREE.Uint16BufferAttribute(new Uint16Array(count * 4), 4));
  geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute(new Float32Array(count * 4).fill(0.25), 4));
  geometry.addGroup(0, geometry.index.count / 2, 0);
  geometry.addGroup(geometry.index.count / 2, geometry.index.count / 2, 1);
  const levels = geometryLODs(THREE, geometry);
  assert.equal(levels.length, 3);
  assert.equal(levels[0], geometry);
  for (const level of levels.slice(1)) {
    assert.equal(level.attributes.skinWeight, geometry.attributes.skinWeight);
    assert.equal(level.attributes.skinIndex, geometry.attributes.skinIndex);
    assert.equal(level.groups.length, 2);
  }
  assert.ok(triangleCount(levels[1]) < triangleCount(geometry) * 0.6);
  assert.ok(triangleCount(levels[2]) < triangleCount(levels[1]));
});

test('geometryLODs with morphInfluences: levels carry the morphs applied, not the morph targets', async () => {
  await simplifierReady();
  const geometry = new THREE.SphereGeometry(0.5, 48, 32);
  const count = geometry.attributes.position.count;
  const lift = new Float32Array(count * 3);
  for (let i = 0; i < count; i++) lift[i * 3 + 1] = 0.1;
  geometry.morphAttributes.position = [new THREE.Float32BufferAttribute(lift, 3)];
  geometry.morphTargetsRelative = true;
  const [source, one] = geometryLODs(THREE, geometry, { morphInfluences: [0.5] });
  assert.equal(source, geometry);
  assert.equal(one.morphAttributes.position, undefined, 'no morph texture for the level');
  assert.notEqual(one.attributes.position, geometry.attributes.position);
  assert.ok(Math.abs(one.attributes.position.getY(0) - (geometry.attributes.position.getY(0) + 0.05)) < 1e-6);
  assert.equal(one.attributes.uv, geometry.attributes.uv, 'other attributes still shared');
  const [, plain] = geometryLODs(THREE, geometry, { morphInfluences: [0] });
  assert.equal(plain.attributes.position, geometry.attributes.position, 'zero weights: the source positions');
  assert.equal(plain.morphAttributes.position, undefined);
});

test('both impostor materials patch the standard shader and decode the part class and roughness from the normal alpha', () => {
  const texture = new THREE.Texture();
  const materials = [
    createOctahedralMaterial({ name: 'car', radius: 2, center: new THREE.Vector3(), sprites: 12, albedo: texture, normal: texture }),
    createYawRingMaterial({ name: 'people', yaws: 8, phases: 6, perRow: 8, rows: 6, frame: [1.1, 2.2, -0.05], albedo: texture, normal: texture }),
  ];
  for (const material of materials) {
    const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    material.onBeforeCompile(shader);
    assert.match(shader.fragmentShader, /vec2 impostorPart\(float/, material.name);
    assert.doesNotMatch(shader.fragmentShader, /#include <roughnessmap_fragment>/, material.name);
    assert.ok(shader.uniforms.impostorNormal, material.name);
  }
});

test('capture stand-ins read the source colour on every capture: a rig recoloured in place is photographed in its new colours', () => {
  const material = new THREE.MeshStandardMaterial({ color: 0x112233 });
  const root = new THREE.Group();
  root.add(new THREE.Mesh(new THREE.BoxGeometry(), material));
  const captured = () => {
    let hex = null;
    withCaptureMaterials(root, {}, () => { hex = root.children[0].material.uniforms.diffuse.value.getHex(); });
    return hex;
  };
  assert.equal(captured(), 0x112233);
  material.color.set(0xaa5500);
  assert.equal(captured(), 0xaa5500);
  assert.equal(root.children[0].material, material);
});

test('an octahedral atlas carries a filterable paint and lamp mask beside the nearest-sampled part classes', () => {
  const plain = createAtlasTarget(8, 8), masked = createAtlasTarget(8, 8, 'car', { mask: true });
  try {
    assert.equal(plain.textures.length, 2);
    assert.equal(masked.textures.length, 3);
    assert.equal(masked.textures[2].minFilter, THREE.LinearMipmapLinearFilter, 'the mask filters with the albedo');
    assert.equal(masked.textures[1].minFilter, THREE.NearestFilter);
    assert.ok(Math.abs(atlasBytes(8, 8, true) - atlasBytes(8, 8) - 8 * 8 * 4 * 4 / 3) <= 1);
  } finally {
    plain.dispose();
    masked.dispose();
  }
  const material = createOctahedralMaterial({ name: 'car', center: new THREE.Vector3(), radius: 1, sprites: 4, albedo: null, normal: null, mask: null });
  const shader = { uniforms: {}, vertexShader: '#include <common>\n#include <project_vertex>', fragmentShader: '#include <common>\n#include <map_fragment>\n#include <normal_fragment_begin>' };
  material.onBeforeCompile(shader);
  assert.ok('impostorMask' in shader.uniforms);
  assert.match(shader.fragmentShader, /impMask\.r \* impTintGain/, 'paint is tinted by its filtered share');
});
