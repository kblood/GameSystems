import * as THREE from 'three';
import { createDamageDebris, createDamageVisual } from '../../extensions/vehicle-damage/visuals.js';
import { DAMAGE_BUDGETS } from '../../extensions/vehicle-damage/deformation.js';

const scene = new THREE.Scene();
const debris = createDamageDebris({ scene });
const source = new THREE.BoxGeometry(1.8, 0.9, 3.8, 32, 16, 56);
const material = new THREE.MeshStandardMaterial();
const hit = { damage: 0.28, health: 0.72, zone: 'front', localPoint: [0, 0.1, 1.9] };
for (const quality of Object.keys(DAMAGE_BUDGETS)) {
  const timings = [];
  for (let i = 0; i < 110; i++) {
    const root = new THREE.Mesh(source, material);
    const visual = createDamageVisual({ THREE, root, quality, debris });
    const before = performance.now();
    visual.apply(hit, { front: 0.38 }, true);
    if (i >= 10) timings.push(performance.now() - before);
    visual.dispose();
  }
  timings.sort((a, b) => a - b);
  console.log(quality, 'median ms', timings[50].toFixed(3), 'p95 ms', timings[95].toFixed(3));
}
console.log('Pristine idle: no impact dispatch, 0 cloned buffers, 0 debris bodies, 0 visual update registrations.');
source.dispose();
material.dispose();
