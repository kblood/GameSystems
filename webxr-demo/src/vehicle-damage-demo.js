import * as THREE from 'three';
import { createCannonPhysics } from './vendor/extensions/adapters/physics-cannon.js';
import { accumulateDamage, engineStage, impactAmount, newDamage } from './vendor/extensions/vehicle-damage/index.js';
import { createDamageDebris, createDamageVisual } from './vendor/extensions/vehicle-damage/visuals.js';

const scene = new THREE.Scene();
scene.background = new THREE.Color('#a6b8bf');
const camera = new THREE.PerspectiveCamera(48, 1, 0.1, 90);
camera.position.set(-7, 5, 6);
camera.lookAt(0, 0, 2);
const renderer = new THREE.WebGLRenderer({ antialias: true });
document.body.append(renderer.domElement);
scene.add(new THREE.HemisphereLight('#ffffff', '#424c55', 2));
const sun = new THREE.DirectionalLight('#fff1d2', 3);
sun.position.set(-5, 9, 4);
scene.add(sun);
const physics = createCannonPhysics(undefined, { allowSleep: true });
const debris = createDamageDebris({ scene, physics, group: 2, mask: 1 });
const status = document.querySelector('#status');
const quality = document.querySelector('#quality');
const car = new THREE.Group();
scene.add(car);

function box(parent, name, size, position, color, segments = 1) {
  const mesh = new THREE.Mesh(new THREE.BoxGeometry(...size, segments, segments, segments),
    new THREE.MeshStandardMaterial({ color }));
  mesh.name = name;
  mesh.position.fromArray(position);
  parent.add(mesh);
  return mesh;
}
box(scene, 'Track', [12, 0.2, 30], [0, -0.1, 0], '#454d54');
physics.addBody({ type: 'box', size: [12, 0.2, 30] }, 0, { position: [0, -0.1, 0] }, { group: 1 });
box(scene, 'Barrier', [4.5, 1.25, 0.45], [0, 0.625, 5.2], '#f0ab29');
physics.addBody({ type: 'box', size: [4.5, 1.25, 0.45] }, 0, { position: [0, 0.625, 5.2] }, { group: 1 });
const shell = box(car, 'Shell', [1.8, 0.62, 3.4], [0, 0.6, 0], '#07867a', 24);
const hood = box(car, 'Hood', [1.78, 0.07, 1.1], [0, 0.94, 1.12], '#09a292', 12);
const glass = box(car, 'Glass', [1.5, 0.48, 1.6], [0, 1.18, -0.28], '#345c73');
const rig = { body: ['Shell', 'Hood'], parts: [
  { node: 'Hood', zone: 'front', axis: [1, 0, 0], angle: -0.7, open: 0.25, detach: 0.87 },
  { node: 'Glass', zone: 'front', kind: 'glass', open: 0.28, detach: 0.57 },
] };
const original = [shell.material, hood.material, glass.material];
let visual, damage, speed, stage, running, hits;
function reset() {
  visual?.dispose();
  debris.clear();
  [shell.material, hood.material, glass.material] = original;
  glass.visible = hood.visible = true;
  hood.quaternion.identity();
  car.position.z = -5;
  visual = createDamageVisual({ THREE, root: car, rig, quality: quality.value, debris });
  damage = newDamage();
  speed = hits = 0;
  stage = 'clean';
  running = false;
  status.textContent = 'Ready';
}
document.querySelector('#ram').onclick = () => {
  if (running || damage.health === 0) return;
  car.position.z = -5;
  speed = 16 + hits * 3;
  running = true;
};
document.querySelector('#reset').onclick = quality.onchange = reset;
reset();
let last = performance.now();
renderer.setAnimationLoop(time => {
  const dt = Math.min(0.033, Math.max(0, (time - last) / 1000));
  last = time;
  if (running) {
    car.position.z = Math.min(3.28, car.position.z + speed * dt);
    if (car.position.z === 3.28) {
      running = false;
      hits++;
      const amount = impactAmount(speed);
      const localPoint = [0, 0.73, 1.65];
      const zone = accumulateDamage(damage, { amount, size: [1.8, 1.4, 3.4], localPoint });
      stage = engineStage(damage.engine, damage.health === 0, stage);
      status.textContent = `${hits} impacts · ${stage} · ${Math.round(damage.health * 100)}% chassis`;
      visual.apply({ zone, damage: amount, localPoint, health: damage.health }, damage.zones, true);
    }
  }
  physics.step(dt);
  debris.step(dt);
  if (renderer.domElement.width !== innerWidth || renderer.domElement.height !== innerHeight) {
    renderer.setSize(innerWidth, innerHeight);
    camera.aspect = innerWidth / innerHeight;
    camera.updateProjectionMatrix();
  }
  renderer.render(scene, camera);
});
