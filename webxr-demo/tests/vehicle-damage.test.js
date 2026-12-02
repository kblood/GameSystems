import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { accumulateDamage, captureDamage, engineMisfire, engineStage, newDamage, restoreDamage } from '../../extensions/vehicle-damage/index.js';
import { dentVertices, partDamage } from '../../extensions/vehicle-damage/deformation.js';
import { createDamageDebris, createDamageVisual } from '../../extensions/vehicle-damage/visuals.js';

test('zone accumulation retains checkpoint shape and stage hysteresis', () => {
  const state = newDamage();
  assert.equal(accumulateDamage(state, { amount: 0.42, localPoint: [0, 0, 2], size: [2, 1, 4] }), 'front');
  assert.equal(engineStage(state.engine, false, 'dark'), 'dark');
  assert.equal(engineStage(state.engine, false, 'clean'), 'light');
  assert.equal(engineMisfire(state.engine, 0, 'car-0'), 0.30);
  const saved = captureDamage(state, 'dark');
  const restored = restoreDamage(JSON.parse(JSON.stringify(saved)));
  assert.deepEqual(restored, saved);
  restored.damage.zones.front = 0;
  assert.ok(saved.damage.zones.front > 0);
});

test('dent is local, deterministic and constrained by its write limit', () => {
  const values = [0, 0, 0, 0.1, 0, 0, 0.2, 0, 0, 2, 0, 0];
  const a = new THREE.Float32BufferAttribute(values, 3), b = a.clone();
  const options = { radius: 1, depth: 0.2, limit: 2 };
  for (const buffer of [a, b]) assert.equal(dentVertices(buffer, [0, 0, 0], [0, 1, 0], options), 2);
  assert.deepEqual(a.array, b.array);
  assert.equal(a.getY(2), 0);
  assert.equal(a.getY(3), 0);
});

test('threshold boundaries and no-rig visual path', () => {
  const panel = { open: 0.3, detach: 0.8 };
  assert.equal(partDamage(panel, 0.29), null);
  assert.equal(partDamage(panel, 0.3), 'open');
  assert.equal(partDamage(panel, 0.8), 'detached');
  const geometry = new THREE.BoxGeometry(1, 1, 1);
  const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial());
  const visual = createDamageVisual({ THREE, root: mesh });
  assert.equal(mesh.geometry, geometry);
  visual.apply({ localPoint: [0, 0, 0.5], damage: 0.7, zone: 'front', health: 0.3 }, {}, true);
  assert.notEqual(mesh.geometry, geometry);
  assert.notDeepEqual(mesh.geometry.attributes.position.array, geometry.attributes.position.array);
  visual.dispose();
  assert.equal(mesh.geometry, geometry);
});


test('debris expiration removes bodies from the world and resumes pooled bodies', () => {
  const active = new Set();
  let allocated = 0;
  const physics = {
    addBody() { const body = ++allocated; active.add(body); return body; },
    suspendBody(body) { return active.delete(body); },
    resumeBody(body) { active.add(body); return true; },
    remove(body) { active.delete(body); },
  };
  const scene = new THREE.Scene();
  const debris = createDamageDebris({ scene, physics, capacity: 1 });
  const piece = () => new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
  assert.equal(debris.burst(piece(), 1), true);
  assert.equal(active.size, 1);
  debris.step(5);
  assert.equal(active.size, 0);
  assert.equal(scene.children.length, 0);
  assert.equal(debris.burst(piece(), 1), true);
  assert.equal(allocated, 1);
  assert.equal(debris.active, 1);
  debris.dispose();
  assert.equal(active.size, 0);
});

test('named glTF groups dent only the selected paint primitives', () => {
  const panel = new THREE.Group();
  panel.name = 'Body_Mesh';
  const geometry = new THREE.BoxGeometry(1, 1, 1);
  const paint = new THREE.MeshStandardMaterial({ name: 'Paint' });
  const trim = new THREE.MeshStandardMaterial({ name: 'Trim' });
  const painted = new THREE.Mesh(geometry, paint);
  const unpainted = new THREE.Mesh(geometry, trim);
  panel.add(painted, unpainted);
  const visual = createDamageVisual({ THREE, root: panel, rig: { body: ['Body_Mesh'], bodyMaterials: ['Paint'] } });
  visual.apply({ localPoint: [0, 0, 0.5], damage: 0.7, zone: 'front', health: 0.3 }, {}, true);
  assert.notEqual(painted.geometry, geometry);
  assert.equal(unpainted.geometry, geometry);
  visual.dispose();
  assert.equal(painted.geometry, geometry);
});

test('glass cracks without authored UVs and restores the shared geometry on dispose', () => {
  const geometry = new THREE.BoxGeometry(1, 1, 0.03);
  geometry.deleteAttribute('uv');
  const material = new THREE.MeshStandardMaterial({ transparent: true });
  const window = new THREE.Mesh(geometry, material);
  window.name = 'Window';
  const rig = { parts: [{ node: 'Window', kind: 'glass', zone: 'left', open: 0.3, detach: 0.6 }] };
  const damage = createDamageVisual({ THREE, root: window, rig });
  damage.apply({ health: 0.8 }, { left: 0.4 });
  assert.equal(damage.stats.parts.Window, 'cracked');
  assert.equal(window.visible, true);
  assert.notEqual(window.geometry, geometry);
  assert.equal(window.geometry.attributes.uv.count, geometry.attributes.position.count);
  assert.equal(window.material.map.image.width, 64);
  damage.apply({ health: 0.5 }, { left: 0.7 });
  assert.equal(window.visible, false);
  damage.dispose();
  assert.equal(window.geometry, geometry);
  assert.equal(window.material, material);
  assert.equal(window.visible, true);
});
