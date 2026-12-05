// Vehicle materials lab (M1-E): the real cars from export/vehicles with the vehicle-materials system on them, fixed cameras, every
// finish, every tier, grime, liveries and the damage paths (scrapes, gashes, a crash through the crumple, laminated, tempered and
// lamp glass). `window.__lab` drives it from scripts/vehicle-materials-shots.mjs.
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';
import { createVehicleMaterials, FINISH_NAMES, isPaintPatched } from './vendor/extensions/vehicle-materials/index.js';
import { createDamageVisual } from './vendor/extensions/vehicle-damage/visuals.js';
import { createScratchSystem } from './vendor/extensions/vehicle-damage/scratch-gpu.js';
import { bumpStroke, gashStrokes, makeStroke, STROKE_KINDS } from './vendor/extensions/vehicle-damage/scratch-model.js';
import { prepareVehicleSource } from './vendor/extensions/vehicle-render/glass.js';
import { DEFAULT_RENDER_FLAGS } from './vendor/extensions/vehicle-render/flags.js';

const byId = id => document.getElementById(id);
const params = new URLSearchParams(location.search);
const materialsOf = node => Array.isArray(node.material) ? node.material : node.material ? [node.material] : [];
// ?baseline is the A/B side: the cars as the game drew them before M1-E (vehicle-render's glass prep and its default scratch
// system, no vehicle-materials). Finishes, grime, liveries and the glass actions do nothing there.
const baseline = params.has('baseline');
const isBody = material => (baseline || isPaintPatched(material)) && /paint/i.test(material.name ?? '');

const renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: params.has('shots') });
renderer.setPixelRatio(Math.min(devicePixelRatio, 1.5));
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.12; // the city's (OpenCity main.js)
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
document.body.append(renderer.domElement);
const scene = new THREE.Scene();
scene.background = new THREE.Color('#9db3c6');
const camera = new THREE.PerspectiveCamera(36, 1, 0.05, 200);
function resize() {
  camera.aspect = innerWidth / innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(innerWidth, innerHeight);
}
resize();
addEventListener('resize', resize);

// The city's light (OpenCity main.js): its hemisphere, sun colour and shadow bias. The sun keeps the lab's direction for the cameras.
const hemisphere = new THREE.HemisphereLight('#e0eef0', '#8f7e68', 2.15);
scene.add(hemisphere);
const sun = new THREE.DirectionalLight('#fff0d6', 2.5);
sun.position.set(6, 9, 5);
sun.castShadow = true;
sun.shadow.mapSize.set(2048, 2048);
Object.assign(sun.shadow.camera, { left: -4, right: 4, top: 4, bottom: -4, near: 1, far: 30 });
sun.shadow.normalBias = 0.024;
sun.shadow.bias = -0.00015;
scene.add(sun);
const ground = new THREE.Mesh(new THREE.PlaneGeometry(60, 60), new THREE.MeshStandardMaterial({ color: '#56595b', roughness: 0.92 }));
ground.rotation.x = -Math.PI / 2;
ground.receiveShadow = true;
scene.add(ground);
const pmrem = new THREE.PMREMGenerator(renderer);
const roomEnvironment = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;

let quality = params.get('tier') ?? 'MEDIUM';
const materials = createVehicleMaterials({ THREE, scene, quality, finishVariants: true, groundY: () => 0 });
materials.setSkyFromHemisphere(hemisphere);
const loader = new GLTFLoader();
const glbUrls = import.meta.glob('../../export/vehicles/*.glb', { eager: true, query: '?url', import: 'default' });
const cars = Object.keys(glbUrls).map(path => path.split('/').pop().replace('.glb', '')).filter(id => !/_(?:low|lod\d)$/.test(id));
for (const id of cars) byId('car').add(new Option(id, id));
for (const name of FINISH_NAMES) byId('finish').add(new Option(name, name));
byId('finish').value = params.get('finish') ?? 'metallic';
byId('tier').value = quality;

const sources = new Map();
const baselineScratches = baseline ? createScratchSystem({ THREE }) : null;
let carId = params.get('car') ?? 'aster_sedan', root = null, damage = null, box = new THREE.Box3(), paintCopies = [];
let livery = null, ready = false, seed = 1, frameMs = 0, last = performance.now();
const status = byId('status');

async function source(id) {
  if (!sources.has(id)) sources.set(id, loader.loadAsync(glbUrls[`../../export/vehicles/${id}.glb`]).then(({ scene: model }) => {
    prepareVehicleSource(model, { distant: false, flags: DEFAULT_RENDER_FLAGS });
    if (!baseline) materials.prepare(model, { file: `${id}.glb`, distant: false });
    model.traverse(node => { if (node.isMesh) { node.castShadow = true; node.receiveShadow = true; } });
    return model;
  }));
  return sources.get(id);
}

async function setCar(id = carId) {
  ready = false;
  carId = id;
  byId('car').value = id;
  clearCar();
  const model = await source(id);
  root = model.clone(true);
  // The per-car paint copy a host binding makes (vehicle visuals setPaintTint): a clone keeps the paint patch.
  const copies = new Map();
  root.traverse(node => {
    if (!node.isMesh) return;
    const own = material => {
      if (!isBody(material)) return material;
      if (!copies.has(material)) copies.set(material, material.clone());
      return copies.get(material);
    };
    node.material = Array.isArray(node.material) ? node.material.map(own) : own(node.material);
  });
  paintCopies = [...copies.values()];
  scene.add(root);
  root.updateMatrixWorld(true);
  box.setFromObject(root);
  ground.position.y = box.min.y;
  damage = createDamageVisual({ THREE, root, rig: {}, quality, scratches: baseline ? baselineScratches : materials.hooks.scratches() });
  setFinish();
  // Warm-up as a host does it: the car, then the staged roots the materials system asks for (finish programs, glass bursts).
  await materials.prewarm(renderer);
  for (const staged of materials.warm(model)) await renderer.compileAsync(staged, camera, scene);
  await renderer.compileAsync(scene, camera);
  setCamera();
  ready = true;
}

function clearCar() {
  damage?.dispose();
  damage = null;
  for (const material of paintCopies) material.dispose();
  paintCopies = [];
  root?.removeFromParent();
  root = null;
  livery = null;
}

function setFinish(finish = byId('finish').value, colour = byId('colour').value) {
  byId('finish').value = finish;
  byId('colour').value = colour;
  if (root && baseline) for (const material of paintCopies) material.color.set(colour);
  else if (root) materials.setCarPaint(root, { color: colour, finish });
}

function setTier(next) {
  quality = next;
  byId('tier').value = next;
  materials.setQuality(next);
  damage?.scratch?.setQuality?.(next);
}

function setEnv(mode) {
  byId('env').value = mode;
  scene.environment = mode === 'room' ? roomEnvironment : null;
}

const CAMERAS = {
  front3q: (c, s) => ({ eye: [c.x + s.x * 1.55, c.y + s.y * 0.55, c.z + s.z * 0.78], target: [c.x, c.y - s.y * 0.1, c.z] }),
  rear3q: (c, s) => ({ eye: [c.x + s.x * 1.45, c.y + s.y * 0.5, c.z - s.z * 0.8], target: [c.x, c.y - s.y * 0.1, c.z] }),
  side: (c, s) => ({ eye: [c.x + s.z * 1.45, c.y + 0.1, c.z], target: [c.x, c.y - s.y * 0.12, c.z] }),
  close: (c, s) => ({ eye: [c.x + s.x * 0.5 + 0.85, c.y + 0.05, c.z - s.z * 0.12], target: [c.x + s.x * 0.5, c.y - s.y * 0.08, c.z - s.z * 0.15] }),
  glass: (c, s) => ({ eye: [c.x + s.x * 0.45, c.y + s.y * 0.95, c.z + s.z * 0.72], target: [c.x, c.y + s.y * 0.2, c.z + s.z * 0.18] }),
  top: (c, s) => ({ eye: [c.x + 0.01, c.y + s.z * 1.6, c.z], target: [c.x, c.y, c.z] }),
  // The game's chase camera: about 5.5 m behind and 2.2 m over the road, looking a little ahead of the car.
  chase: (c, s) => ({ eye: [c.x, c.y - s.y / 2 + 2.2, c.z - s.z / 2 - 5.5], target: [c.x, c.y - s.y / 2 + 0.9, c.z + s.z * 0.6] }),
};
function setCamera(name = byId('camera').value) {
  byId('camera').value = name;
  const centre = box.getCenter(new THREE.Vector3()), size = box.getSize(new THREE.Vector3());
  const { eye, target } = CAMERAS[name](centre, size);
  camera.position.fromArray(eye);
  camera.lookAt(...target);
}

// ---- damage scenarios --------------------------------------------------------------------------------------------------------
const ray = new THREE.Raycaster();
function bodyHit(origin, direction) {
  ray.set(new THREE.Vector3(...origin), new THREE.Vector3(...direction).normalize());
  const hit = ray.intersectObject(root, true).find(item => materialsOf(item.object).some(isBody));
  if (!hit) return null;
  const normal = hit.face.normal.clone().transformDirection(hit.object.matrixWorld);
  return { point: hit.point.toArray(), normal: normal.toArray() };
}
const side = fraction => box.min.y + (box.max.y - box.min.y) * fraction;
const along = fraction => box.min.z + (box.max.z - box.min.z) * fraction;
function findMesh(test) {
  let found = null;
  root.traverse(node => { if (!found && node.isMesh && test(node)) found = node; });
  return found;
}
const named = (node, pattern) => { for (let at = node; at && at !== root; at = at.parent) if (pattern.test(at.name)) return true; return false; };
const centreOf = mesh => new THREE.Box3().setFromObject(mesh).getCenter(new THREE.Vector3()).toArray();

const ACTIONS = {
  scrape() {
    const a = bodyHit([box.max.x + 1, side(0.42), along(0.28)], [-1, 0, 0]);
    const b = bodyHit([box.max.x + 1, side(0.47), along(0.7)], [-1, 0, 0]);
    if (!a || !b) return false;
    const n = a.normal.map((value, i) => value + b.normal[i]);
    damage.scratch.add([makeStroke(STROKE_KINDS.scrape, a.point, b.point, n, 0.05, 0.72, seed++ * 977)]);
    return true;
  },
  scuff() {
    const hit = bodyHit([box.max.x + 1, side(0.33), box.max.z + 1], [-0.6, 0, -0.8]);
    if (!hit) return false;
    damage.scratch.add([bumpStroke({ point: hit.point, normal: hit.normal, speed: 4, serial: seed++ })]);
    return true;
  },
  gash() {
    const hit = bodyHit([box.max.x + 1, side(0.5), along(0.2)], [-1, 0, 0]);
    if (!hit) return false;
    damage.scratch.add(gashStrokes({ point: hit.point, normal: hit.normal, deltaV: 9, serial: seed++, stage: 1, slide: [0, 0, -1] }));
    return true;
  },
  crash() {
    // A front-corner hit through the real crumple: the dent, the gashes it leaves and whatever glass or lamp it breaks.
    const hit = bodyHit([box.max.x + 1, side(0.4), box.max.z + 1], [-0.55, 0, -0.83]);
    if (!hit) return false;
    damage.dent({ localPoint: hit.point, localNormal: hit.normal, deltaV: 11 });
    damage.scratch.add(gashStrokes({ point: hit.point, normal: hit.normal, deltaV: 11, serial: seed++, stage: 1 }));
    return true;
  },
  crack() {
    if (baseline) return false;
    const pane = findMesh(node => named(node, /windshield|windscreen/i));
    if (!pane) return false;
    const c = centreOf(pane);
    return damage.scratch.paintPart(pane, { crack: true, kind: 'glass', point: [c[0] - 0.25, c[1] + 0.05, c[2]], depth: 0.09 });
  },
  shatter() {
    if (baseline) return false;
    const pane = findMesh(node => named(node, /glass_door_f[rl]|door_f[rl].*glass|glass_side/i) && centreOf(node)[0] > 0)
      ?? findMesh(node => named(node, /glass_door|door.*glass/i));
    if (!pane) return false;
    return damage.scratch.paintPart(pane, { crack: true, kind: 'glass', point: centreOf(pane), depth: 0.1 });
  },
  lamp() {
    if (baseline) return false;
    const lens = findMesh(node => materialsOf(node).some(material => /lens/i.test(material.name)) && centreOf(node)[2] > 0 && centreOf(node)[0] > 0)
      ?? findMesh(node => materialsOf(node).some(material => /lens/i.test(material.name)));
    if (!lens) return false;
    return damage.scratch.paintPart(lens, { kind: 'lamp', point: centreOf(lens), depth: 0.05 });
  },
};

function decalImage() {
  const canvas = document.createElement('canvas');
  canvas.width = canvas.height = 128;
  const context = canvas.getContext('2d');
  context.fillStyle = '#f4f1e8';
  context.beginPath();
  context.arc(64, 64, 60, 0, Math.PI * 2);
  context.fill();
  context.fillStyle = '#1a1c1e';
  context.font = 'bold 88px system-ui, sans-serif';
  context.textAlign = 'center';
  context.textBaseline = 'middle';
  context.fillText('7', 64, 70);
  const { data } = context.getImageData(0, 0, 128, 128);
  return { width: 128, height: 128, data };
}
const LIVERIES = {
  none: null,
  twotone: () => ({ secondary: { color: '#ece8de', mask: 'roof' } }),
  stripes: () => ({ stripes: [{ color: '#f3f3f0', width: 0.2, offset: 0, gap: 0.07 }] }),
  decal: () => ({ decals: [{ image: decalImage(), point: [box.max.x, side(0.45), (box.min.z + box.max.z) / 2], normal: [1, 0, 0],
    size: [0.55, 0.55], mirror: true }] }),
};
function setLivery(name) {
  const skin = damage?.scratch;
  if (!skin || baseline) return false;
  if (!LIVERIES[name]) { skin.setLivery(null); livery = null; return true; }
  skin.warm();
  livery = materials.paintLivery(skin.record, LIVERIES[name]());
  skin.setLivery(livery.target.texture);
  return true;
}
function setGrime(dirt, mud) {
  byId('dirt').value = dirt;
  byId('mud').value = mud;
  damage?.scratch?.setGrime?.({ dirt: Number(dirt), mud: Number(mud) });
}

// ---- UI --------------------------------------------------------------------------------------------------------------------------
byId('car').onchange = event => setCar(event.target.value);
byId('finish').onchange = () => setFinish();
byId('colour').oninput = () => setFinish();
byId('tier').onchange = event => setTier(event.target.value);
byId('env').onchange = event => setEnv(event.target.value);
byId('camera').onchange = () => setCamera();
byId('dirt').oninput = byId('mud').oninput = () => setGrime(byId('dirt').value, byId('mud').value);
for (const name of Object.keys(ACTIONS)) byId(name).onclick = () => ACTIONS[name]();
for (const button of document.querySelectorAll('[data-livery]')) button.onclick = () => setLivery(button.dataset.livery);
byId('reset').onclick = () => setCar(carId);

renderer.setAnimationLoop(time => {
  const dt = Math.min(0.1, (time - last) / 1000);
  last = time;
  const start = performance.now();
  materials.update(renderer, dt);
  damage?.enforce();
  renderer.render(scene, camera);
  frameMs = frameMs * 0.9 + (performance.now() - start) * 0.1;
  if (Math.floor(time / 250) !== Math.floor((time - dt * 1000) / 250)) {
    const wear = materials.stats.wear;
    status.textContent = `${carId} ${quality}\nprograms ${renderer.info.programs.length}  cpu ${frameMs.toFixed(2)} ms\n` +
      `strokes ${damage?.scratch?.strokes.length ?? 0} pending ${damage?.scratch?.pending ?? 0} uploads ${wear.uploads}\n` +
      `uv1 ${damage?.scratch?.record?.uv1 ?? '-'} bake ${materials.baking ? Math.round(materials.baking.progress * 100) + '%' : 'done'}`;
  }
});

const frames = n => new Promise(done => {
  let left = n;
  const tick = () => (--left <= 0 ? done() : requestAnimationFrame(tick));
  requestAnimationFrame(tick);
});
window.__lab = {
  get ready() { return ready; },
  baseline,
  cars,
  finishes: FINISH_NAMES,
  setCar, setFinish, setTier, setEnv, setCamera, setGrime, setLivery,
  act: name => ACTIONS[name](),
  frames,
  // Waits until the wear queue, the bake and any livery paint have finished, then a few frames for the uploads.
  async settle(limit = 600) {
    for (let i = 0; i < limit; i++) {
      const skin = damage?.scratch;
      if (!materials.baking && !(skin?.pending > 0) && (!livery || livery.job.done) && !(materials.bursts.alive > 0)) break;
      await frames(1);
    }
    await frames(8);
  },
  // Uncapped frame time (the page runs with the frame-rate limit and vsync off): the mean and p95 interval between frames over n
  // frames, plus the CPU time of update + render.
  async measure(n = 120) {
    const intervals = [];
    let previous = performance.now();
    for (let i = 0; i < n; i++) {
      await frames(1);
      const time = performance.now();
      intervals.push(time - previous);
      previous = time;
    }
    intervals.sort((a, b) => a - b);
    return { meanMs: intervals.reduce((sum, value) => sum + value, 0) / n, p95Ms: intervals[Math.floor(n * 0.95)], cpuMs: frameMs };
  },
  // For debugging the A7 rule: the cache key of every linked program (which variant compiled, and when).
  programKeys: () => renderer.info.programs.map(program => program.cacheKey),
  state() {
    return { car: carId, quality, baseline, programs: renderer.info.programs.length, frameMs, calls: renderer.info.render.calls,
      triangles: renderer.info.render.triangles, stats: materials.stats, uv1: damage?.scratch?.record?.uv1,
      metresPerUV: damage?.scratch?.record?.metresPerUV, glassPanes: damage?.scratch?.glass?.panes ?? 0 };
  },
};
setEnv(params.get('env') ?? 'sky');
await setCar(carId);
