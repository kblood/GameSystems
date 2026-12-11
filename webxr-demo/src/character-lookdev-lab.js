// Character look-dev lab: the CharacterCreator character (GameSystems character-cc) under fixed cameras and lights, for the
// character realism work (docs/CHARACTER_REALISM_AUDIT.md). A lineup of eight people (both sexes, young to old, very light to
// very deep skin, the MakeHuman hair styles and garments) or a street crowd, posed by the avatar extension's NPC idle.
// URL: ?look=realism|cc|baseline &tier=HIGH|MEDIUM|LOW|MINIMAL &light=day|evening|overcast &scene=lineup|crowd
//      &camera=face|face34|bust|full|group|gta|street &person=0..7 &seed=n &shots (no panel, deterministic time)
//   look=baseline: what OpenCity draws today (ccCharacters quality 'low' for every character).
//   look=cc:       the old CharacterCreator upgrade (quality 'high': wrap skin, pores, hair gradient; NPC flags forced on).
//   look=realism:  the tiered realism materials (quality = the tier name).
// window.__lab: { ready, THREE, scene, camera, renderer, people, setCamera(name, person), setLight(name), stats(), step(n),
//   gpuTime(frames) } for scripts/character-lookdev-shots.mjs.
import * as THREE from 'three';
import { createCharacterPlugin } from './vendor/extensions/avatar/index.js';
import { ccCharacters } from './contracts.js';

const $ = id => document.getElementById(id);
const params = new URLSearchParams(location.search);
const LOOK = ['realism', 'cc', 'baseline'].includes(params.get('look')) ? params.get('look') : 'realism';
const TIER = ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL'].includes(params.get('tier')) ? params.get('tier') : 'HIGH';
const SCENE = params.get('scene') === 'crowd' ? 'crowd' : 'lineup';
const SHOTS = params.has('shots');
for (const [id, value] of [['look', LOOK], ['tier', TIER], ['light', params.get('light') ?? 'day'], ['scene', SCENE], ['camera', params.get('camera') ?? 'full'], ['person', params.get('person') ?? '0']]) $(id).value = value;
const status = text => { $('status').textContent = text; };

// ---- renderer: the game's settings (OpenCity main.js: ACES, exposure 1.12, PCF soft shadows)
const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
renderer.setPixelRatio(SHOTS ? 1 : Math.min(devicePixelRatio, 1.5)); renderer.setSize(innerWidth, innerHeight);
renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.toneMappingExposure = 1.12;
renderer.shadowMap.enabled = TIER !== 'MINIMAL'; renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.xr.enabled = true; renderer.info.autoReset = false;
document.body.prepend(renderer.domElement);
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(40, innerWidth / innerHeight, 0.05, 200);
scene.add(camera);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });

// ---- environment: a gradient sky, PMREM-filtered for reflections, plus the game's hemisphere + sun
const LIGHTS = {
  day: { zenith: '#5d8fc9', horizon: '#cfe0ec', ground: '#6f6656', sun: '#fff0d6', sunI: 2.5, sunDir: [-0.45, 0.72, 0.53], hemiSky: '#e0eef0', hemiGround: '#8f7e68', hemiI: 2.15, fog: '#c4d6e2', lamp: 0 },
  evening: { zenith: '#2c3a63', horizon: '#e39a62', ground: '#3a3028', sun: '#ffa65c', sunI: 1.7, sunDir: [-0.85, 0.16, 0.5], hemiSky: '#8d9cc4', hemiGround: '#4a3a30', hemiI: 0.9, fog: '#8a7f86', lamp: 18 },
  overcast: { zenith: '#9aa4ae', horizon: '#c9ced2', ground: '#5d5a54', sun: '#f2f4f6', sunI: 0.55, sunDir: [-0.2, 0.9, 0.35], hemiSky: '#dfe4e8', hemiGround: '#6e6a62', hemiI: 2.6, fog: '#c2c7cb', lamp: 0 },
};
const skyUniforms = { zenith: { value: new THREE.Color() }, horizon: { value: new THREE.Color() }, ground: { value: new THREE.Color() }, sunDir: { value: new THREE.Vector3() }, sunColor: { value: new THREE.Color() } };
const sky = new THREE.Mesh(new THREE.SphereGeometry(150, 32, 16), new THREE.ShaderMaterial({
  side: THREE.BackSide, depthWrite: false, fog: false, uniforms: skyUniforms,
  vertexShader: 'varying vec3 vDir; void main(){ vDir = normalize(position); gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }',
  fragmentShader: `uniform vec3 zenith, horizon, ground, sunDir, sunColor; varying vec3 vDir;
    void main(){ float h = vDir.y; vec3 c = h > 0.0 ? mix(horizon, zenith, pow(clamp(h, 0.0, 1.0), 0.55)) : mix(horizon, ground, clamp(-h * 4.0, 0.0, 1.0));
      float s = max(dot(normalize(vDir), normalize(sunDir)), 0.0); c += sunColor * (pow(s, 900.0) * 18.0 + pow(s, 12.0) * 0.25);
      gl_FragColor = vec4(c, 1.0); }`,
}));
scene.add(sky);
const hemi = new THREE.HemisphereLight(); scene.add(hemi);
const sun = new THREE.DirectionalLight(); scene.add(sun, sun.target);
sun.castShadow = renderer.shadowMap.enabled;
sun.shadow.mapSize.set(TIER === 'HIGH' ? 2048 : 1024, TIER === 'HIGH' ? 2048 : 1024);
sun.shadow.normalBias = 0.02; sun.shadow.bias = -0.0002;
const lamp = new THREE.PointLight('#ffc98a', 0, 14, 1.6); lamp.position.set(1.6, 3.4, 1.8); scene.add(lamp);
const lampPost = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.07, 3.5, 10), new THREE.MeshStandardMaterial({ color: '#2c2f33', roughness: 0.6, metalness: 0.4 }));
lampPost.position.set(1.9, 1.75, 1.8); scene.add(lampPost);
const pmrem = new THREE.PMREMGenerator(renderer);
let envRT = null;
function setLight(name) {
  const L = LIGHTS[name] ?? LIGHTS.day;
  skyUniforms.zenith.value.set(L.zenith); skyUniforms.horizon.value.set(L.horizon); skyUniforms.ground.value.set(L.ground);
  skyUniforms.sunColor.value.set(L.sun); skyUniforms.sunDir.value.fromArray(L.sunDir).normalize();
  hemi.color.set(L.hemiSky); hemi.groundColor.set(L.hemiGround); hemi.intensity = L.hemiI;
  sun.color.set(L.sun); sun.intensity = L.sunI;
  lamp.intensity = L.lamp; lampPost.visible = L.lamp > 0;
  scene.fog = new THREE.Fog(L.fog, 60, 180);
  // MINIMAL draws without an environment map (the game's MINIMAL has none either).
  envRT?.dispose(); envRT = null; scene.environment = null;
  if (TIER !== 'MINIMAL') {
    const envScene = new THREE.Scene(); envScene.add(sky.clone());
    envRT = pmrem.fromScene(envScene, 0, 0.1, 300); scene.environment = envRT.texture;
  }
  lightName = name;
  placeSun();
}
let lightName = 'day';
function placeSun(target = new THREE.Vector3()) {
  const dir = new THREE.Vector3().fromArray((LIGHTS[lightName] ?? LIGHTS.day).sunDir).normalize();
  sun.target.position.copy(target); sun.position.copy(target).addScaledVector(dir, 30);
  const half = SCENE === 'crowd' ? 26 : 6;
  Object.assign(sun.shadow.camera, { left: -half, right: half, top: half, bottom: -half, near: 1, far: 70 });
  sun.shadow.camera.updateProjectionMatrix();
}

// ---- ground: a pavement slab with a kerb, and an asphalt road beyond (crowd)
const ground = new THREE.Mesh(new THREE.PlaneGeometry(400, 400), new THREE.MeshStandardMaterial({ color: '#77736d', roughness: 0.92 }));
ground.rotation.x = -Math.PI / 2; ground.receiveShadow = true; scene.add(ground);
const road = new THREE.Mesh(new THREE.PlaneGeometry(9, 400), new THREE.MeshStandardMaterial({ color: '#3b3d40', roughness: 0.85 }));
road.rotation.x = -Math.PI / 2; road.position.set(-7.5, 0.005, 0); road.receiveShadow = true; scene.add(road);
// A facade row behind the pavement (varied blocks), so close-ups have a backdrop and the street has depth.
const facadeColors = ['#9b8f80', '#7d6f62', '#a59a8a', '#6f6a66', '#8c7b6b'];
for (let k = 0; k < 14; k++) {
  const h = 7 + (k * 37 % 9), w = 6 + (k * 13 % 4);
  const block = new THREE.Mesh(new THREE.BoxGeometry(w, h, 6), new THREE.MeshStandardMaterial({ color: facadeColors[k % facadeColors.length], roughness: 0.9 }));
  block.position.set(5.5 + 3, h / 2, 8 - k * 7.5); block.receiveShadow = true; block.castShadow = true; scene.add(block);
}
const backdrop = new THREE.Mesh(new THREE.BoxGeometry(30, 9, 0.5), new THREE.MeshStandardMaterial({ color: '#8d8275', roughness: 0.9 }));
backdrop.position.set(0, 4.5, -9); backdrop.receiveShadow = true; backdrop.visible = SCENE === 'lineup'; scene.add(backdrop);

// ---- the cast: eight people (OpenCity's pedestrian cast shapes), skin spread over the game's twelve tones
const SKIN = ['#ecc3a8', '#e0b294', '#d2a083', '#c99a80', '#bb8a6c', '#ab7a5c', '#98684a', '#86583c', '#724a31', '#5e3b26', '#4b2f1f', '#3b2519'];
export const LOOKDEV_CAST = [
  { sex: 'female', hair: 'long01', outfit: ['dress', 'shoes'], age: 0.15, skin: 1, realism: { freckles: 0.75, redness: 0.6 }, hairColor: '#6f4d33', body: { height: -0.15, weight: -0.2, proportions: 0.4 }, colors: { dress: { primary: '#5b1a2e' }, shoes: { primary: '#101010' } } },
  { sex: 'male', hair: 'short02', outfit: ['tshirt', 'jeans', 'shoes'], age: 0.1, skin: 9, hairColor: '#151110', body: { height: 0.35, muscle: 0.35, weight: -0.1 }, colors: { tshirt: { primary: '#f1efe9' }, jeans: { primary: '#3d5f8c' }, shoes: { primary: '#ececec' } } },
  { sex: 'female', hair: 'ponytail01', outfit: ['shirt', 'skirt', 'boots'], age: 0.3, skin: 4, hairColor: '#2b1e16', body: { height: 0.2, weight: 0.05 }, colors: { shirt: { primary: '#a9c4de' }, skirt: { primary: '#33353b' }, boots: { primary: '#4a2e1d' } } },
  { sex: 'male', hair: 'none', outfit: ['hoodie', 'jeans', 'shoes'], age: 0.55, skin: 2, hairColor: '#87837e', body: { height: -0.25, weight: 0.55, muscle: -0.1 }, colors: { hoodie: { primary: '#59606b' }, jeans: { primary: '#2c3f5c' }, shoes: { primary: '#141416' } } },
  { sex: 'female', hair: 'bob02', outfit: ['tshirt', 'jeans', 'jacket', 'shoes'], age: 0.4, skin: 6, hairColor: '#6b2f1e', body: { height: -0.4, weight: 0.3 }, colors: { tshirt: { primary: '#d8b24a' }, jeans: { primary: '#1e2026' }, jacket: { primary: '#5a4632' }, shoes: { primary: '#5a3a22' } } },
  { sex: 'male', hair: 'afro01', outfit: ['shirt', 'jeans', 'shoes'], age: 0.2, skin: 11, hairColor: '#151110', body: { height: 0.6, weight: -0.3, muscle: 0.1 }, colors: { shirt: { primary: '#f4f3ef' }, jeans: { primary: '#59779e' }, shoes: { primary: '#161515' } } },
  { sex: 'female', hair: 'braid01', outfit: ['hoodie', 'shorts', 'shoes'], age: 0.05, skin: 7, hairColor: '#151110', body: { height: -0.05, muscle: 0.2, weight: -0.25 }, colors: { hoodie: { primary: '#1f6f74' }, shorts: { primary: '#d9ccb0' }, shoes: { primary: '#efefef' } } },
  { sex: 'male', hair: 'short04', outfit: ['shirt', 'jeans', 'trenchcoat', 'boots'], age: 0.8, skin: 0, hairColor: '#cdc9c2', body: { height: 0.05, weight: 0.2 }, colors: { shirt: { primary: '#f0e6d2' }, jeans: { primary: '#33353b' }, trenchcoat: { primary: '#a5835a' }, boots: { primary: '#4a301f' } } },
];
const bodySliders = cast => ({ ...cast.body, age: 0.05 + 0.75 * cast.age, ...(cast.sex === 'female' ? { breastSize: 0.25 + 0.3 * ((cast.body?.weight ?? 0) + 0.5) } : {}) });
const castOptions = (cast, i) => ({ id: `p${i}`, seed: `lookdev-${i}`, sex: cast.sex, hair: cast.hair, outfit: cast.outfit, skin: SKIN[cast.skin],
  hairColor: cast.hairColor, eyeColor: ['#4a2f19', '#2f4a5c', '#3b2a1e', '#56704a'][i % 4], body: bodySliders(cast), colors: cast.colors, realism: cast.realism });

// Quality per look (see the header). 'cc' forces the old upgrade on NPCs too, so the lab can compare it.
function lookQuality() {
  if (LOOK === 'baseline') return 'low';
  if (LOOK === 'cc') return { npc: { skinUpgrade: true, hairUpgrade: true, shadows: true } };
  return TIER;
}
const plugin = createCharacterPlugin({ scene, renderer, character: ccCharacters({ assetsURL: new URL('avatar-assets/', location.href).href, quality: lookQuality() }) });

// Lineup: x spacing 0.95 m, all facing the camera (+z). Crowd: the cast repeated on a pavement grid out to ~40 m, varied yaw.
const people = [];
let seed = Number(params.get('seed') ?? 7);
const rnd = () => ((seed = (seed * 16807) % 2147483647) / 2147483647);
function placements() {
  if (SCENE === 'lineup') return LOOKDEV_CAST.map((cast, i) => ({ cast, i, position: [(i - 3.5) * 0.95, 0, 0], yaw: 0 }));
  const out = [];
  for (let k = 0; k < 32; k++) {
    const row = Math.floor(k / 4), col = k % 4;
    out.push({ cast: LOOKDEV_CAST[k % 8], i: k % 8, position: [-1.6 + col * 1.25 + (rnd() - 0.5) * 0.6, 0, 2 - row * 4.6 - (rnd() - 0.5) * 1.5], yaw: (rnd() - 0.5) * 2.4 });
  }
  return out;
}
const t0 = performance.now();
for (const p of placements()) {
  const opts = castOptions(p.cast, p.i);
  const entity = await plugin.createNPC({ ...opts, id: `${opts.id}-${people.length}`, seed: `${opts.seed}-${people.length}`, position: p.position, yaw: p.yaw });
  people.push({ entity, cast: p.cast, index: p.i, position: p.position, yaw: p.yaw });
  status(`Loading ${people.length}`);
}
const loadMs = performance.now() - t0;

// ---- cameras (character frame: +z forward, eyes at ~1.55 m)
const v3 = a => new THREE.Vector3(...a);
function eyeOf(person) {
  const c = person.entity.character, head = c.headBone;
  const p = new THREE.Vector3();
  if (head) head.getWorldPosition(p); else p.set(person.position[0], 1.5, person.position[2]);
  return p;
}
function setCamera(name, index = 0) {
  const person = people[Math.max(0, Math.min(people.length - 1, index))];
  const head = eyeOf(person), base = v3(person.position);
  const at = (from, to, fov) => { camera.fov = fov; camera.position.copy(from); camera.lookAt(to); camera.updateProjectionMatrix(); };
  const faceAt = head.clone().add(new THREE.Vector3(0, 0.07, 0.06));
  switch (name) {
    case 'face': at(faceAt.clone().add(v3([0, 0.01, 0.62])), faceAt, 28); placeSun(base); break;
    case 'face34': at(faceAt.clone().add(v3([0.42, 0.03, 0.45])), faceAt, 28); placeSun(base); break;
    case 'bust': at(head.clone().add(v3([0.1, -0.05, 1.25])), head.clone().add(v3([0, -0.18, 0])), 34); placeSun(base); break;
    case 'full': at(base.clone().add(v3([0.3, 1.05, 3.4])), base.clone().add(v3([0, 0.9, 0])), 38); placeSun(base); break;
    case 'group': at(v3([0, 1.45, 6.2]), v3([0, 0.95, 0]), 40); placeSun(); break;
    // GTA chase camera: 59 degree fov (the game's), ~5.5 m behind and 2.4 m up, the subject 6-9 m away.
    case 'gta': at(v3([1.2, 2.4, 8.5]), v3([0, 1.0, 0]), 59); placeSun(); break;
    case 'street': at(v3([2.6, 1.75, 6.5]), v3([-0.8, 1.1, -20]), 59); placeSun(v3([0, 0, -12])); break;
    default: at(base.clone().add(v3([0, 1.0, 3.4])), base.clone().add(v3([0, 0.9, 0])), 38);
  }
  camera.updateMatrixWorld(true);
}

// ---- time: the NPC idle at a fixed dt in shot mode (same pose every run)
let time = 0, last = performance.now();
function tick(dt) {
  time += dt;
  for (const p of people) p.entity.updateNPC({ state: 'idle', moving: false, speed: 0, attentionPoint: camera.position.toArray() }, dt);
}
const _lod = new THREE.Vector3();
function render() {
  // distance LOD (realism tiers): what a game calls per character per frame
  for (const p of people) p.entity.character.setViewDistance?.(p.entity.root.getWorldPosition(_lod).distanceTo(camera.position));
  renderer.info.reset(); renderer.render(scene, camera);
}
function step(n = 1, dt = 1 / 60) { for (let k = 0; k < n; k++) tick(dt); render(); }

// ---- measurements
function textureBytes() {
  const seen = new Set(); let bytes = 0;
  // Texture.clone shares its source (one GPU upload per source in three r170+): count each source once.
  const add = t => {
    const key = t?.source ?? t;
    if (!t || seen.has(key)) return; seen.add(key);
    const img = t.image; const w = img?.width ?? 0, h = img?.height ?? 0;
    bytes += w * h * 4 * (t.generateMipmaps === false ? 1 : 1.333);
  };
  for (const p of people) p.entity.character.root.parent?.traverse(o => {
    for (const m of [].concat(o.material || [])) for (const v of Object.values(m)) if (v?.isTexture) add(v);
    for (const m of [].concat(o.material || [])) for (const u of Object.values(m.userData?.pluginUniforms ?? {})) if (u?.value?.isTexture) add(u.value);
  });
  return bytes;
}
function characterStats() {
  let meshes = 0, tris = 0; const materials = new Set();
  for (const p of people) p.entity.root.traverse(o => {
    if (!o.isMesh || !o.visible) return;
    meshes++; materials.add(o.material);
    const idx = o.geometry.index; tris += (idx ? idx.count : o.geometry.attributes.position.count) / 3;
  });
  return { meshes, tris: Math.round(tris), materials: materials.size };
}
function stats() {
  render();
  const info = renderer.info;
  return { look: LOOK, tier: TIER, scene: SCENE, light: lightName, people: people.length, loadMs: Math.round(loadMs),
    drawCalls: info.render.calls, triangles: info.render.triangles, programs: info.programs?.length ?? 0,
    geometries: info.memory.geometries, textures: info.memory.textures, characterTextureMB: +(textureBytes() / 1048576).toFixed(1),
    ...characterStats() };
}
// GPU time of `frames` renders (EXT_disjoint_timer_query_webgl2), ms per frame; null when the extension is missing.
async function gpuTime(frames = 60) {
  const gl = renderer.getContext(), ext = gl.getExtension('EXT_disjoint_timer_query_webgl2');
  const cpu = [];
  if (!ext) { for (let k = 0; k < frames; k++) { const a = performance.now(); render(); gl.finish(); cpu.push(performance.now() - a); } return { gpuMs: null, cpuMs: median(cpu) }; }
  const queries = [];
  for (let k = 0; k < frames; k++) {
    const q = gl.createQuery(); const a = performance.now();
    gl.beginQuery(ext.TIME_ELAPSED_EXT, q); render(); gl.endQuery(ext.TIME_ELAPSED_EXT);
    cpu.push(performance.now() - a); queries.push(q);
    await new Promise(r => requestAnimationFrame(r));
  }
  const times = [];
  for (const q of queries) {
    for (let w = 0; w < 200 && !gl.getQueryParameter(q, gl.QUERY_RESULT_AVAILABLE); w++) await new Promise(r => setTimeout(r, 5));
    if (!gl.getParameter(ext.GPU_DISJOINT_EXT)) times.push(gl.getQueryParameter(q, gl.QUERY_RESULT) / 1e6);
    gl.deleteQuery(q);
  }
  return { gpuMs: times.length ? +median(times).toFixed(3) : null, gpuP95: times.length ? +pct(times, 0.95).toFixed(3) : null, cpuMs: +median(cpu).toFixed(3), samples: times.length };
}
const median = a => pct(a, 0.5);
function pct(a, p) { const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(p * s.length))] ?? 0; }

setLight(params.get('light') ?? 'day');
setCamera(params.get('camera') ?? (SCENE === 'crowd' ? 'street' : 'group'), Number(params.get('person') ?? 0));
step(30);
// Prewarm: every program compiled now, so a shot never waits on a link.
renderer.compile(scene, camera);

window.__lab = { ready: true, THREE, scene, camera, renderer, people, setCamera, setLight, stats, step, gpuTime, look: LOOK, tier: TIER };
status(`${LOOK} ${TIER} ${SCENE}: ${people.length} people, ${Math.round(loadMs)} ms\n${JSON.stringify(stats())}`);

$('reload').onclick = () => {
  const q = new URLSearchParams({ look: $('look').value, tier: $('tier').value, light: $('light').value, scene: $('scene').value, camera: $('camera').value, person: $('person').value });
  location.search = q.toString();
};
$('camera').onchange = () => setCamera($('camera').value, Number($('person').value));
$('person').onchange = () => setCamera($('camera').value, Number($('person').value));
$('light').onchange = () => setLight($('light').value);
if (!SHOTS) renderer.setAnimationLoop(() => { const now = performance.now(); tick(Math.min(0.05, (now - last) / 1000)); last = now; render(); });
