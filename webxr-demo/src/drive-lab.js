import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';
import { createCannonPhysics } from './vendor/extensions/adapters/physics-cannon.js';
import { createVehicleSystem, loadVehicleDefinition } from '../../extensions/vehicle/index.js';
import { createVehicleVisualLOD, vehicleModelFile } from '../../extensions/vehicle/visuals.js';
import { createVehicleDynamicsSystem, WHEEL_NAMES } from '../../extensions/vehicle-dynamics/index.js';
import { bindPageLifecycle } from './page-lifecycle.js';

const byId = id => document.getElementById(id);
const scene = new THREE.Scene();
scene.background = new THREE.Color(0xa6c2ce);
scene.fog = new THREE.Fog(0xa6c2ce, 70, 180);
scene.add(new THREE.HemisphereLight(0xfff6e2, 0x7a8990, 2));
const sun = new THREE.DirectionalLight(0xffedd5, 2.4);
sun.position.set(-14, 24, 8);
scene.add(sun);
const renderer = new THREE.WebGLRenderer({ antialias: true });
renderer.setPixelRatio(Math.min(devicePixelRatio, 1.75));
renderer.toneMapping = THREE.ACESFilmicToneMapping;
document.body.appendChild(renderer.domElement);
const envGenerator = new THREE.PMREMGenerator(renderer), room = new RoomEnvironment();
const environment = envGenerator.fromScene(room, 0.035);
scene.environment = environment.texture;
room.dispose();
envGenerator.dispose();
const camera = new THREE.PerspectiveCamera(54, 1, 0.1, 240);
function resize() {
  camera.aspect = innerWidth / innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(innerWidth, innerHeight);
}
resize();
addEventListener('resize', resize);

const physics = createCannonPhysics();
const vehicle = createVehicleSystem();
const reports = [];
const dynamics = createVehicleDynamicsSystem({ vehicle, physics, emit(name, detail) {
  if (name === 'vehicle:impact') {
    reports.push({ speed: detail.speed, surface: detail.surface });
    if (reports.length > 32) reports.shift();
    byId('message').textContent = `Impact · ${(detail.speed * 3.6).toFixed(0)} km/h`;
  } else if (name === 'vehicle:engine-fire') byId('message').textContent = 'Engine fire threshold reached';
  else if (name === 'vehicle:destroyed') byId('message').textContent = 'Vehicle destroyed · reset to continue';
  else if (name.startsWith('vehicle:tire-')) byId('message').textContent = `${detail.wheel} tire · ${detail.state}`;
} });
const obstacles = [];
function block(size, position, color, { angle = 0, mass = 0, solid = true, surface = 'concrete' } = {}) {
  const mesh = new THREE.Mesh(new THREE.BoxGeometry(...size), new THREE.MeshStandardMaterial({ color, roughness: 0.86 }));
  mesh.position.fromArray(position);
  mesh.rotation.x = angle;
  scene.add(mesh);
  if (solid) {
    const body = physics.addBody({ type: 'box', size }, mass, { position, quaternion: mesh.quaternion.toArray() },
      { group: 1, contacts: false, userData: { surface } });
    if (mass) obstacles.push({ mesh, body });
  }
  return mesh;
}
block([130, 0.32, 200], [0, -0.162, 12], 0x84917c);
block([22, 0.012, 164], [0, 0.004, 12], 0x3c474e, { solid: false });
for (let z = -64; z < 94; z += 6) block([0.11, 0.004, 3.2], [0, 0.013, z], 0xcbb984, { solid: false });
for (const x of [-10.7, 10.7]) block([0.13, 0.004, 164], [x, 0.014, 12], 0xf3ead1, { solid: false });
block([4.1, 0.32, 7.5], [-6.6, 0.58, -22], 0xc4793f, { angle: -0.20 });
block([4.1, 0.30, 7.0], [6.3, 0.65, 16], 0xc4793f, { angle: -0.24 });
block([4.6, 1.25, 1.15], [0, 0.625, -7], 0xcb773c);
block([4.6, 0.16, 1.17], [0, 1.0, -7], 0xf5c775, { solid: false });
for (let i = 0; i < 6; i++) block([0.85, 0.85, 0.85], [-2.5 + i, 0.426, 34 + i % 2],
  i % 2 ? 0x9c5e38 : 0xe9aa53, { mass: 38, surface: 'wood' });

const carId = 'aster', spawn = [0, 0.004, -46];
const modelJson = import.meta.glob('../../export/vehicles/*.vehicle.json', { eager: true, import: 'default' });
const seatJson = import.meta.glob('../../export/vehicles/*.seats.json', { eager: true, import: 'default' });
const glbUrls = import.meta.glob('../../export/vehicles/*.glb', { eager: true, query: '?url', import: 'default' });
const asset = filename => `../../export/vehicles/${filename}`;
const catalog = new Map(), picker = byId('model'), lodPicker = byId('model-lod');
for (const raw of Object.values(modelJson)) {
  const id = raw.id ?? raw.asset;
  if (id !== 'aster_sedan' && (raw.schema !== 2 || !glbUrls[asset(`${id}.glb`)])) continue;
  const label = raw.name ?? id.split('_').filter(Boolean).map(word => word[0].toUpperCase() + word.slice(1)).join(' ');
  catalog.set(id, { raw, label });
}
for (const [id, { label }] of catalog) picker.add(new Option(label, id));
let definition = loadVehicleDefinition(catalog.get('aster_sedan').raw, seatJson[asset('aster_sedan.seats.json')]);
const loader = new GLTFLoader();
const testBox = { id: 'lab-box', sizeM: [0.32, 0.18, 0.27], massKg: 24 };
const box = new THREE.Mesh(new THREE.BoxGeometry(...testBox.sizeM), new THREE.MeshStandardMaterial({ color: 0xe9aa53 }));
box.visible = false;
scene.add(box);
let visual, pending, mesh, ready = false, disposed = false, lastTime, wheelPivots = [];
const partButtons = new Map();
const keys = new Set(), driveKeys = new Set(['KeyW', 'KeyA', 'KeyS', 'KeyD', 'Space']);
function keyDown(event) {
  if (!driveKeys.has(event.code) || event.target.matches?.('select, button')) return;
  event.preventDefault();
  keys.add(event.code);
}
function keyUp(event) { keys.delete(event.code); }
function clearInput() { keys.clear(); }
addEventListener('keydown', keyDown);
addEventListener('keyup', keyUp);
addEventListener('blur', clearInput);

function reset() {
  dynamics.remove(carId);
  vehicle.remove(carId);
  vehicle.add(carId, { position: spawn, definition });
  dynamics.add(carId, { tier: byId('tier').value, terrainMask: 1 });
  vehicle.start(carId);
  reports.length = 0;
  camera.position.set(1.5, 3.7, spawn[2] - 7);
  byId('message').textContent = '';
  clearInput();
  byId('reset').blur();
}
byId('reset').onclick = reset;
byId('tier').onchange = () => {
  dynamics.setTier(carId, byId('tier').value);
  byId('tier').blur();
};
for (const button of document.querySelectorAll('[data-wheel]')) {
  button.onclick = () => {
    dynamics.damageTire(carId, button.dataset.wheel, { cause: 'lab' });
    button.blur();
  };
}
byId('repair-tires').onclick = () => {
  dynamics.repairTires(carId);
  byId('message').textContent = 'Tires repaired';
  byId('repair-tires').blur();
};
function refreshParts() {
  const container = byId('parts');
  container.replaceChildren();
  partButtons.clear();
  for (const [id, part] of Object.entries(definition.parts)) {
    const button = document.createElement('button');
    button.type = 'button';
    const name = part.kind === 'door'
      ? `${id.startsWith('door_f') ? 'Front' : 'Rear'} ${part.side ?? (id.endsWith('l') ? 'left' : 'right')} door`
      : part.kind === 'fuel_flap' ? 'Fuel flap' : part.kind[0].toUpperCase() + part.kind.slice(1);
    button.textContent = name;
    button.dataset.part = id;
    button.onclick = () => {
      const current = vehicle.state(carId).parts[id];
      if (!vehicle.setPart(carId, id, current.target >= 0.5 ? 0 : 1))
        byId('message').textContent = current.locked ? 'Panel locked' : 'Slow down to open panels';
      button.blur();
    };
    partButtons.set(id, button);
    container.append(button);
  }
}

function cargoAction(button, action) {
  button.onclick = () => {
    const result = action();
    byId('message').textContent = result.ok ? '' : result.reason.replaceAll('-', ' ');
    button.blur();
  };
}
cargoAction(byId('store-box'), () => vehicle.storeCargo(carId, testBox));
cargoAction(byId('take-box'), () => vehicle.takeCargo(carId, testBox.id));

function showMesh() {
  mesh = visual.root;
  wheelPivots = WHEEL_NAMES.map(id => mesh.getObjectByName(`Steer_${id}`));
}

async function changeModel(id) {
  pending?.dispose();
  pending = undefined;
  const { raw, label } = catalog.get(id);
  let candidate;
  try {
    const next = loadVehicleDefinition(raw, seatJson[asset(`${id}.seats.json`)]);
    const lods = (next.schema === 1 ? [0, 1] : [0, 1, 2]).filter(lod => glbUrls[asset(vehicleModelFile(next, lod))]);
    candidate = createVehicleVisualLOD({ definition: next, THREE, parent: scene, release: releaseModel, async load(filename) {
      const { scene: root } = await loader.loadAsync(glbUrls[asset(filename)]);
      root.traverse(object => {
        const material = object.material;
        if (!object.isMesh || !material?.transmission) return;
        material.transmission = 0;
        material.transparent = true;
        material.opacity = 0.22;
        material.depthWrite = false;
        material.metalness = 0;
        material.needsUpdate = true;
      });
      return root;
    } });
    pending = candidate;
    byId('message').textContent = `Loading ${label}…`;
    const initialLOD = next.schema === 1 && lods.includes(1) ? 1 : 0;
    if (!await candidate.setLOD(initialLOD) || disposed || pending !== candidate) return;
    visual?.dispose();
    visual = candidate;
    pending = undefined;
    definition = next;
    lodPicker.replaceChildren(...lods.map(lod => new Option(`LOD ${lod}`, lod)));
    lodPicker.value = initialLOD;
    reset();
    refreshParts();
    showMesh();
    ready = true;
  } catch (error) {
    if (disposed || (candidate && pending !== candidate)) return;
    candidate?.dispose();
    pending = undefined;
    picker.value = definition.id;
    byId('message').textContent = `Unable to load ${label}. ${error.message}`;
  }
}

picker.value = definition.id;
picker.onchange = () => { picker.blur(); changeModel(picker.value); };
lodPicker.onchange = async () => {
  lodPicker.blur();
  const current = visual;
  if (!current) return;
  try {
    if (await current.setLOD(Number(lodPicker.value)) && current === visual && !disposed) showMesh();
  } catch (error) {
    if (disposed || current !== visual) return;
    lodPicker.value = current.lod;
    byId('message').textContent = error.message;
  }
};
reset();
refreshParts();
changeModel(definition.id);

const p = new THREE.Vector3(), q = new THREE.Quaternion();
const local = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0);
const cameraGoal = new THREE.Vector3(), target = new THREE.Vector3(), forward = new THREE.Vector3();
function renderCar(state, core) {
  p.fromArray(state.position);
  q.fromArray(state.quaternion);
  if (mesh) {
    mesh.position.copy(p);
    mesh.quaternion.copy(q);
    mesh.updateMatrixWorld(true);
    visual.update(core, { tires: state.tires, tireRideDropM: state.tireRideDropM, steerRad: state.steerRad });
    for (let i = 0; i < wheelPivots.length; i++) {
      const node = wheelPivots[i], wheel = state.wheels[i];
      if (node && wheel) node.position.copy(node.parent.worldToLocal(local.fromArray(wheel.position)));
    }
  }
}

function renderCargo(core) {
  for (const [id, button] of partButtons) button.setAttribute('aria-pressed', core.parts[id].target >= 0.5);
  const cargo = vehicle.cargoState(carId);
  const stored = cargo?.items.some(item => item.id === testBox.id);
  byId('store-box').disabled = !cargo?.accessible || stored;
  byId('take-box').disabled = !cargo?.accessible || !stored;
  byId('cargo-status').textContent = cargo ? `${cargo.usedL.toFixed(1)} / ${cargo.capacityL.toFixed(0)} L · ${cargo.massKg.toFixed(0)} kg · ${cargo.accessible ? 'Accessible' : 'Closed or moving'}` : 'No cargo hold';
  const marker = cargo?.node ? mesh?.getObjectByName(cargo.node) : mesh?.getObjectByName('Trunk')?.parent;
  box.visible = !!(marker && stored);
  if (box.visible) {
    local.fromArray(cargo.node ? [0, 0, 0] : cargo.offsetM);
    local.y += testBox.sizeM[1] / 2;
    box.position.copy(marker.localToWorld(local));
    marker.getWorldQuaternion(box.quaternion);
  }
}

function animate(time) {
  const dt = lastTime === undefined ? 0 : Math.min((time - lastTime) / 1000, 0.25);
  lastTime = time;
  const speed = dynamics.state(carId).speed;
  const w = keys.has('KeyW'), s = keys.has('KeyS');
  const reverse = s && !w && speed < 0.45;
  vehicle.setControls(carId, {
    throttle: (w && speed > -0.45 ? 1 : 0) || (reverse ? 0.55 : 0),
    brake: (s && !reverse) || (w && speed <= -0.45) ? 1 : 0,
    gear: reverse ? -1 : 1,
    steer: Number(keys.has('KeyA')) - Number(keys.has('KeyD')),
    handbrake: keys.has('Space'),
  });
  dynamics.step(dt);
  const state = dynamics.state(carId), core = vehicle.state(carId);
  renderCar(state, core);
  renderCargo(core);
  for (const { body, mesh: object } of obstacles) {
    const pose = physics.pose(body);
    object.position.fromArray(pose.position);
    object.quaternion.fromArray(pose.quaternion);
  }
  forward.set(0, 0, 1).applyQuaternion(q);
  forward.y = 0;
  if (forward.lengthSq() > 0) forward.normalize();
  cameraGoal.copy(p).addScaledVector(forward, -7.4).addScaledVector(up, 3.65);
  camera.position.lerp(cameraGoal, 1 - Math.exp(-7 * dt));
  target.copy(p).addScaledVector(forward, 4.5).addScaledVector(up, 0.65);
  camera.lookAt(target);
  renderer.render(scene, camera);
  const gear = state.gear === -1 ? 'R' : state.gear === 0 ? 'N' : state.gear;
  byId('speed').value = Math.round(Math.abs(state.speed) * 3.6);
  byId('readout').textContent = [
    `Gear ${gear}  ·  ${Math.round(state.rpm)} rpm   ·  ${state.tier.toUpperCase()}`,
    `Fuel ${core.fuel.amountL.toFixed(2)} L  ·  Health ${Math.round(state.health * 100)}%`,
    `Grounded wheels ${state.tier === 'minimal' ? '—' : `${state.wheels.filter(wheel => wheel.grounded).length}/4`}`,
  ].join('\n');
  const condition = wheel => {
    const { state: condition, pressure } = state.tires[wheel];
    return `${wheel} ${condition}${condition === 'punctured' ? ` ${Math.round(pressure * 100)}%` : ''}`;
  };
  byId('tire-status').textContent = [WHEEL_NAMES.slice(0, 2), WHEEL_NAMES.slice(2)]
    .map(axle => axle.map(condition).join('  ·  ')).join('\n');
}
renderer.setAnimationLoop(animate);

function releaseModel(root) {
  const materials = new Set(), geometries = new Set(), textures = new Set();
  root.traverse(node => {
    if (node.geometry) geometries.add(node.geometry);
    for (const material of Array.isArray(node.material) ? node.material : node.material ? [node.material] : []) materials.add(material);
  });
  for (const material of materials) {
    for (const value of Object.values(material)) if (value?.isTexture) textures.add(value);
    material.dispose();
  }
  for (const geometry of geometries) geometry.dispose();
  for (const texture of textures) texture.dispose();
}

window.__driveLab = { get ready() { return ready; }, dynamics, vehicle, physics, reports, camera, get mesh() { return mesh; } };
bindPageLifecycle({
  suspend: () => renderer.setAnimationLoop(null),
  resume: () => renderer.setAnimationLoop(animate),
  resetClock: () => { lastTime = undefined; },
  releaseInput: clearInput,
  dispose() {
    disposed = true;
    removeEventListener('resize', resize);
    removeEventListener('keydown', keyDown);
    removeEventListener('keyup', keyUp);
    removeEventListener('blur', clearInput);
    dynamics.dispose();
    vehicle.dispose();
    for (const body of obstacles) physics.remove(body.body);
    pending?.dispose();
    visual?.dispose();
    releaseModel(scene);
    environment.dispose();
    renderer.dispose();
  },
});
