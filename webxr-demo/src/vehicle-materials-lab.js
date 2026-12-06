// Vehicle materials lab (M1-E): the real cars from export/vehicles with the vehicle-materials system on them, fixed cameras, every
// finish, every tier, grime, liveries and the damage paths (scrapes, gashes, a crash through the crumple, laminated, tempered and
// lamp glass). `window.__lab` drives it from scripts/vehicle-materials-shots.mjs.
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';
import { createVehicleMaterials, FINISH_NAMES, isBodyPaint, isBodyPaintName, isPaintPatched, isWearMaterial }
  from './vendor/extensions/vehicle-materials/index.js';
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
// The crash's delta-v (m/s). ?crashdv= overrides it.
const crashDeltaV = Number(params.get('crashdv') ?? 11);
// A surface that takes wear: paint, but also cladding, bumpers and a box van's skin (the kit's wear materials, wear.js). The
// baseline side uses the same test, so both sides of an A/B mark the same spot.
const isBody = material => isWearMaterial(material) && (baseline || isPaintPatched(material));
// The body colour (the per-car copy a finish or tint goes to); the baseline goes by name, as the game's tint did.
const takesColour = material => baseline ? isBodyPaintName(material) : isPaintPatched(material) && isBodyPaint(material);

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
// "authored" paints a car the way the game does: the model's own finish (metallic above metalness 0.3, otherwise solid) in the
// lab's colour. The A/B shots use it, since the baseline side keeps each model's authored metalness (the Tolvan is solid; drawn
// metallic it read darker than its baseline for a reason the game never shows).
byId('finish').add(new Option('authored', 'authored'));
for (const name of FINISH_NAMES) byId('finish').add(new Option(name, name));
byId('finish').value = params.get('finish') ?? 'authored';
byId('tier').value = quality;

const sources = new Map();
const baselineScratches = baseline ? createScratchSystem({ THREE }) : null;
let carId = params.get('car') ?? 'aster_sedan', root = null, damage = null, breaks = [], box = new THREE.Box3(), paintCopies = [];
let livery = null, ready = false, seed = 1, frameMs = 0, last = performance.now(), authored = 'metallic';
const status = byId('status');

// A car whose cabin glass is one mesh (the Aster's `<Car>__Glass_*`) gets the game's rig split (OpenCity tools/vehicle-rig): islands
// ahead of the centre become Glass_Windshield (laminated: it cracks in place), the rest Glass_Rear (tempered). Car space is +Z forward.
function splitCabinGlass(model) {
  const panes = [];
  model.traverse(node => { if (node.isMesh && /^[^_]+_[^_]+__Glass_/.test(node.name) && !/display/i.test(node.name) && node.geometry.index) panes.push(node); });
  for (const mesh of panes) {
    const { geometry } = mesh, index = geometry.index.array, position = geometry.attributes.position;
    // Islands by shared positions (welded at 0.1 mm), then each triangle goes to the island's side of z = 0.
    const parent = new Int32Array(position.count).map((_, i) => i), weld = new Map();
    const find = i => { while (parent[i] !== i) i = parent[i] = parent[parent[i]]; return i; };
    for (let i = 0; i < position.count; i++) {
      const key = `${Math.round(position.getX(i) * 1e4)},${Math.round(position.getY(i) * 1e4)},${Math.round(position.getZ(i) * 1e4)}`;
      if (weld.has(key)) parent[find(i)] = find(weld.get(key)); else weld.set(key, i);
    }
    for (let t = 0; t < index.length; t += 3) { parent[find(index[t + 1])] = find(index[t]); parent[find(index[t + 2])] = find(index[t]); }
    const z = new Map(), at = new THREE.Vector3();
    model.updateMatrixWorld(true);
    for (let i = 0; i < position.count; i++) {
      const r = find(i), s = z.get(r) ?? [0, 0];
      s[0] += at.fromBufferAttribute(position, i).applyMatrix4(mesh.matrixWorld).z; s[1]++; z.set(r, s);
    }
    const sides = { Glass_Windshield: [], Glass_Rear: [] };
    for (let t = 0; t < index.length; t += 3) {
      const [sum, count] = z.get(find(index[t]));
      sides[sum / count > 0 ? 'Glass_Windshield' : 'Glass_Rear'].push(index[t], index[t + 1], index[t + 2]);
    }
    if (!sides.Glass_Windshield.length || !sides.Glass_Rear.length) continue;
    for (const [name, triangles] of Object.entries(sides)) {
      // Each pane gets only its own vertices, so its bounding box (where a hit is pulled onto the pane) is its own.
      const remap = new Map(), used = [];
      const local = triangles.map(i => { if (!remap.has(i)) { remap.set(i, used.length); used.push(i); } return remap.get(i); });
      const part = new THREE.BufferGeometry();
      for (const [key, attribute] of Object.entries(geometry.attributes)) {
        const array = new Float32Array(used.length * attribute.itemSize); // getComponent gives denormalised values
        used.forEach((from, to) => { for (let k = 0; k < attribute.itemSize; k++) array[to * attribute.itemSize + k] = attribute.getComponent(from, k); });
        part.setAttribute(key, new THREE.BufferAttribute(array, attribute.itemSize));
      }
      part.setIndex(local);
      const pane = new THREE.Mesh(part, mesh.material);
      pane.name = name;
      pane.position.copy(mesh.position); pane.quaternion.copy(mesh.quaternion); pane.scale.copy(mesh.scale);
      mesh.parent.add(pane);
    }
    mesh.removeFromParent();
  }
}

async function source(id) {
  if (!sources.has(id)) sources.set(id, loader.loadAsync(glbUrls[`../../export/vehicles/${id}.glb`]).then(({ scene: model }) => {
    splitCabinGlass(model);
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
  // The game hides the usable cargo volume (vehicle visuals.js); so does the lab, or the Halden's green helper box shows through
  // the body as a green fringe along the arch and the fuel flap.
  const cargoVolume = root.getObjectByName('CargoVolume');
  if (cargoVolume) cargoVolume.visible = false;
  // The per-car paint copy a host binding makes (vehicle visuals setPaintTint): a clone keeps the paint patch.
  const copies = new Map();
  root.traverse(node => {
    if (!node.isMesh) return;
    const own = material => {
      if (!takesColour(material)) return material;
      if (!copies.has(material)) copies.set(material, material.clone());
      return copies.get(material);
    };
    node.material = Array.isArray(node.material) ? node.material.map(own) : own(node.material);
  });
  paintCopies = [...copies.values()];
  authored = paintCopies.some(material => (material.metalness ?? 0) > 0.3) ? 'metallic' : 'solid';
  scene.add(root);
  root.updateMatrixWorld(true);
  box.setFromObject(root);
  ground.position.y = box.min.y;
  // The glass and lamps a crash breaks, for the report (a pane cracked out of view reads as whole in the shots).
  breaks = [];
  damage = createDamageVisual({ THREE, root, rig: {}, quality, scratches: baseline ? baselineScratches : materials.hooks.scratches(),
    emit: (name, detail) => breaks.push(`${name.replace('damage:', '')}:${detail?.part}`) });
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
  else if (root) materials.setCarPaint(root, { color: colour, finish: finish === 'authored' ? authored : finish });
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
// The glass camera frames the windscreen itself where the car has one (a box van's cab sits low in front of a tall box).
function windscreenView(centre, size) {
  const pane = root && findMesh(node => named(node, /windshield|windscreen/i));
  if (!pane) return null;
  const at = new THREE.Box3().setFromObject(pane).getCenter(new THREE.Vector3());
  const ahead = Math.sign(at.z - centre.z) || 1;
  return { eye: [at.x + size.x * 0.4, at.y + 0.5, at.z + ahead * 1.5], target: [at.x, at.y - 0.05, at.z] };
}
function setCamera(name = byId('camera').value) {
  byId('camera').value = name;
  const centre = box.getCenter(new THREE.Vector3()), size = box.getSize(new THREE.Vector3());
  const { eye, target } = (name === 'glass' && windscreenView(centre, size)) || CAMERAS[name](centre, size);
  camera.position.fromArray(eye);
  camera.lookAt(...target);
}

// ---- damage scenarios --------------------------------------------------------------------------------------------------------
const ray = new THREE.Raycaster();
// The first surface along the ray that a viewer could see: drawn, opaque, not a wheel (a tyre in front of the arch is not the body).
// A damage ray counts only when that outer surface takes wear, so a mark is never painted on paint hidden behind trim or cladding.
const WHEEL = /tyre|tire|wheel|rim|rubber|brake|caliper/i;
function outerHit(origin, direction) {
  ray.set(new THREE.Vector3(...origin), new THREE.Vector3(...direction).normalize());
  return ray.intersectObject(root, true).find(item => {
    const list = materialsOf(item.object);
    return item.object.visible && list.every(material => material.visible !== false && !material.transparent && !material.name?.startsWith('__'))
      && !list.some(material => WHEEL.test(material.name ?? '')) && !named(item.object, WHEEL);
  }) ?? null;
}
// Tries the ray at several heights (fractions of the car's height, best first) and returns the first whose outer surface takes
// wear: the cars differ (an SUV's cladding, a box van's skin), and one fixed height misses some of them.
function bodyHit(make, fractions) {
  for (const fraction of fractions) {
    const [origin, direction] = make(side(fraction));
    const hit = outerHit(origin, direction);
    if (!hit || !materialsOf(hit.object).some(isBody)) continue;
    const normal = hit.face.normal.clone().transformDirection(hit.object.matrixWorld);
    return { point: hit.point.toArray(), normal: normal.toArray() };
  }
  return null;
}
// A flank spot for a round decal of diameter `size`: the first point (z and y as fractions of the box, best first) where the centre
// and a ring of rays at the decal's rim and half-rim all meet one body mesh, facing within 25° of the centre. Doors, hood and trim
// are separate meshes, so the decal never straddles a door gap, runs over a rubbing strip or spills onto the sill below a door.
function panelHit(zs, ys, size) {
  const cast = (y, z) => outerHit([box.max.x + 1, y, z], [-1, 0, 0]);
  const normalOf = hit => hit.face.normal.clone().transformDirection(hit.object.matrixWorld);
  const ring = [];
  for (const [radius, count] of [[0.5, 16], [0.25, 8]]) {
    for (let i = 0; i < count; i++) ring.push([Math.sin(i / count * 2 * Math.PI) * radius * size, Math.cos(i / count * 2 * Math.PI) * radius * size]);
  }
  for (const zf of zs) for (const yf of ys) {
    const y = side(yf), z = along(zf), hit = cast(y, z);
    if (!hit || !materialsOf(hit.object).some(isBody)) continue;
    const normal = normalOf(hit);
    if (!ring.every(([dy, dz]) => {
      const at = cast(y + dy, z + dz);
      return at?.object === hit.object && normalOf(at).dot(normal) > 0.9;
    })) continue;
    return { point: hit.point.toArray(), normal: normal.toArray(), size };
  }
  return null;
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
    const a = bodyHit(y => [[box.max.x + 1, y, along(0.28)], [-1, 0, 0]], [0.42, 0.47, 0.37, 0.52, 0.57]);
    const b = bodyHit(y => [[box.max.x + 1, y, along(0.7)], [-1, 0, 0]], [0.47, 0.42, 0.52, 0.37, 0.57]);
    if (!a || !b) return false;
    const n = a.normal.map((value, i) => value + b.normal[i]);
    damage.scratch.add([makeStroke(STROKE_KINDS.scrape, a.point, b.point, n, 0.05, 0.72, seed++ * 977)]);
    return true;
  },
  scuff() {
    const hit = bodyHit(y => [[box.max.x + 1, y, box.max.z + 1], [-0.6, 0, -0.8]], [0.33, 0.29, 0.38, 0.43, 0.48]);
    if (!hit) return false;
    damage.scratch.add([bumpStroke({ point: hit.point, normal: hit.normal, speed: 4, serial: seed++ })]);
    return true;
  },
  gash() {
    // Inside the close camera's frame, above the scrape (at 20% of the length it sat on the frame's edge, over the door gap, so the
    // close shot showed a cut-off block of it: blind review 8).
    const hit = bodyHit(y => [[box.max.x + 1, y, along(0.37)], [-1, 0, 0]], [0.53, 0.5, 0.56, 0.47]);
    if (!hit) return false;
    damage.scratch.add(gashStrokes({ point: hit.point, normal: hit.normal, deltaV: 7, serial: seed++, stage: 1, slide: [0, 0, -1] }));
    return true;
  },
  crash() {
    // A front-corner hit through the real crumple: the dent, the gashes it leaves and whatever glass or lamp it breaks.
    const hit = bodyHit(y => [[box.max.x + 1, y, box.max.z + 1], [-0.55, 0, -0.83]], [0.4, 0.45, 0.35, 0.5, 0.3]);
    if (!hit) return false;
    // A corner hit at an angle also slides back along the flank: the fender's side takes gashes of its own (the corner's reach ends
    // a few centimetres round the corner, so the side of the crushed fender stayed nearly clean: blind review 8). Cast before the
    // dent moves the panels.
    const flank = bodyHit(y => [[box.max.x + 1, y, along(0.86)], [-1, 0, 0]], [0.55, 0.5, 0.6, 0.45]);
    damage.dent({ localPoint: hit.point, localNormal: hit.normal, deltaV: crashDeltaV });
    damage.scratch.add(gashStrokes({ point: hit.point, normal: hit.normal, deltaV: crashDeltaV, serial: seed++, stage: 1 }));
    if (flank) {
      damage.scratch.add(gashStrokes({ point: flank.point, normal: flank.normal, deltaV: crashDeltaV * 0.6, serial: seed++, stage: 1,
        slide: [0, 0, -1] }));
    }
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
    // A front door's pane on the camera's side (+x), else any door pane there (the Mote's are Glass_Door_L/R), else any.
    const pane = findMesh(node => named(node, /glass_door_f[rl]|door_f[rl].*glass|glass_side/i) && centreOf(node)[0] > 0)
      ?? findMesh(node => named(node, /glass_door|door.*glass/i) && centreOf(node)[0] > 0)
      ?? findMesh(node => named(node, /glass_door|door.*glass/i));
    if (!pane) return false;
    return damage.scratch.paintPart(pane, { crack: true, kind: 'glass', point: centreOf(pane), depth: 0.1 });
  },
  lamp() {
    if (baseline) return false;
    // The front headlamp on the camera's side (+x), struck from ahead, breaking the first glazing a ray from in front of the car
    // meets, as a knock does in play. That is the lamp's own cover when it has one (the Tolvan's lens, the Mote's "Glass" cover
    // over its lamp), else the lamp itself (the Aster's opaque LED unit). Nodes named as headlamps first, so a bumper's lens strip
    // or a reflector in the engine bay never stands in for the headlamp. The aim is where a lamp crack (~0.1 m reach) takes in
    // the most lamp, seen from ahead; among spots within 10 % of the best, the one nearest the middle of the lamp. On a single
    // lens that is its middle; on the Aster's unit (a thin strip over two small round lamps) a round lamp, not the gap between.
    const boxOf = node => new THREE.Box3().setFromObject(node);
    const carFront = boxOf(root).max.z;
    const pick = test => {
      let best = null, bestZ = -Infinity;
      root.traverse(node => {
        if (!node.isMesh || !test(node)) return;
        const box = boxOf(node);
        if (box.max.x > 0.1 && box.max.z > carFront - 0.45 && box.max.z > bestZ) { best = node; bestZ = box.max.z; }
      });
      return best;
    };
    const wears = pattern => node => materialsOf(node).some(material => pattern.test(material.name));
    const lamp = pick(node => named(node, /lamp_head|headl/i)) ?? pick(wears(/lamp_head|lamp_led_(head|white)/i))
      ?? pick(wears(/lens/i)) ?? pick(wears(/lens|lamp|led/i));
    if (!lamp) return 'n/a';
    const position = lamp.geometry.attributes.position, index = lamp.geometry.index;
    const a = new THREE.Vector3(), b = new THREE.Vector3(), c = new THREE.Vector3(), normal = new THREE.Vector3();
    const faces = [], middle = new THREE.Vector3();
    let weight = 0;
    lamp.updateWorldMatrix(true, false);
    for (let t = 0, count = (index ? index.count : position.count) / 3; t < count; t++) {
      const at = k => (index ? index.getX(t * 3 + k) : t * 3 + k);
      a.fromBufferAttribute(position, at(0)).applyMatrix4(lamp.matrixWorld);
      b.fromBufferAttribute(position, at(1)).applyMatrix4(lamp.matrixWorld);
      c.fromBufferAttribute(position, at(2)).applyMatrix4(lamp.matrixWorld);
      normal.subVectors(c, b).cross(a.clone().sub(b));
      const area = normal.length() / 2;
      if (!area || Math.abs(normal.z / (2 * area)) < 0.5 || (a.x + b.x + c.x) / 3 < 0.05) continue;
      const centre = a.add(b).add(c).divideScalar(3).clone();
      faces.push({ centre, area: Math.abs(normal.z) / 2 });     // area as seen from ahead
      middle.addScaledVector(centre, area);
      weight += area;
    }
    middle.divideScalar(weight || 1);
    const reach = 0.1;
    for (const face of faces) {
      face.covered = 0;
      for (const other of faces) {
        if ((face.centre.x - other.centre.x) ** 2 + (face.centre.y - other.centre.y) ** 2 < reach * reach) face.covered += other.area;
      }
    }
    const most = Math.max(0, ...faces.map(face => face.covered));
    const near = face => (face.centre.x - middle.x) ** 2 + (face.centre.y - middle.y) ** 2;
    const aim = faces.filter(face => face.covered >= most * 0.9).sort((p, q) => near(p) - near(q))[0]?.centre
      ?? boxOf(lamp).getCenter(new THREE.Vector3());
    const shown = node => { for (let at = node; at; at = at.parent) if (!at.visible) return false; return true; };
    const ray = new THREE.Raycaster();
    for (const dy of [0, 0.01, -0.01, 0.025, -0.025]) {
      ray.set(new THREE.Vector3(aim.x, aim.y + dy, carFront + 1), new THREE.Vector3(0, 0, -1));
      for (const hit of ray.intersectObject(root, true)) {
        if (!shown(hit.object)) continue;
        if (damage.scratch.paintPart(hit.object, { kind: 'lamp', point: hit.point.toArray(), depth: 0.05 })) return hit.object.name;
        if (hit.object === lamp) break;
      }
    }
    return damage.scratch.paintPart(lamp, { kind: 'lamp', point: [aim.x, aim.y, boxOf(lamp).max.z], depth: 0.05 });
  },
};

function decalImage() {
  const canvas = document.createElement('canvas');
  canvas.width = canvas.height = 128;
  const context = canvas.getContext('2d');
  // A yellow roundel with a dark rim: it reads on a dark paint and on a white box alike.
  context.fillStyle = '#f2c230';
  context.beginPath();
  context.arc(64, 64, 58, 0, Math.PI * 2);
  context.fill();
  context.strokeStyle = '#1a1c1e';
  context.lineWidth = 5;
  context.stroke();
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
  // On the flank near mid-length, on one panel (see panelHit): the largest of a few sizes that fits, since a low sedan's door
  // between its rubbing strip and window line is shallower than an SUV's.
  decal: () => {
    const middle = (box.min.z + box.max.z) / 2;
    const zs = [0.5, 0.44, 0.56, 0.38, 0.62, 0.32, 0.68], ys = [0.45, 0.5, 0.4, 0.55, 0.35, 0.6, 0.3, 0.65];
    let hit = null;
    for (const size of [0.55, 0.46, 0.38, 0.32]) if ((hit = panelHit(zs, ys, size))) break;
    hit ??= bodyHit(y => [[box.max.x + 1, y, middle], [-1, 0, 0]], [0.45, 0.5, 0.4, 0.55, 0.35]);
    const size = hit?.size ?? 0.4;
    return { decals: [{ image: decalImage(), point: hit?.point ?? [box.max.x, side(0.45), middle], normal: [1, 0, 0],
      size: [size, size], mirror: true }] };
  },
  // A printed wrap: a colour run nose to tail with a twin stripe over it (the wrap finish's look shot).
  fade: () => ({ fade: { from: '#f2b01e', to: '#c2185b', axis: 'z' }, stripes: [{ color: '#1a1c1e', width: 0.12, offset: 0, gap: 0.05 }] }),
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
  // Waits until the wear queue, the bake, any livery paint, any crazed pane still hanging and its burst have finished, then a few
  // frames for the uploads. Without the hanging panes a crash shot could catch a side window mid-burst (gate 21 MEDIUM).
  async settle(limit = 600) {
    for (let i = 0; i < limit; i++) {
      const skin = damage?.scratch;
      if (!materials.baking && !(skin?.pending > 0) && !(skin?.glass?.pending > 0) && (!livery || livery.job.done)
        && !(materials.bursts.alive > 0)) break;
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
  // For debugging the damage rays: every surface a ray meets, nearest first.
  hits(origin, direction) {
    ray.set(new THREE.Vector3(...origin), new THREE.Vector3(...direction).normalize());
    return ray.intersectObject(root, true).map(item => ({ object: item.object.name, distance: +item.distance.toFixed(3),
      visible: item.object.visible, materials: materialsOf(item.object).map(material => `${material.name}/${material.side}`),
      body: materialsOf(item.object).some(isBody), normal: item.face.normal.clone().transformDirection(item.object.matrixWorld).toArray().map(v => +v.toFixed(2)) }));
  },
  box: () => ({ min: box.min.toArray(), max: box.max.toArray() }),
  // For debugging the scratch lines: the car's wear field (RGBA8 in UV1, base64) and its phase period.
  wearField() {
    const field = damage?.scratch?.field;
    if (!field) return null;
    let text = '';
    for (let i = 0; i < field.data.length; i += 0x8000) text += String.fromCharCode(...field.data.subarray(i, i + 0x8000));
    return { size: field.size, period: field.period, data: btoa(text) };
  },
  state() {
    return { car: carId, quality, baseline, programs: renderer.info.programs.length, frameMs, calls: renderer.info.render.calls,
      triangles: renderer.info.render.triangles, stats: materials.stats, uv1: damage?.scratch?.record?.uv1,
      metresPerUV: damage?.scratch?.record?.metresPerUV, glassPanes: damage?.scratch?.glass?.panes ?? 0,
      glassPending: damage?.scratch?.glass?.pending ?? 0, bursts: materials.bursts.alive, breaks: breaks.slice() };
  },
};
setEnv(params.get('env') ?? 'sky');
await setCar(carId);
