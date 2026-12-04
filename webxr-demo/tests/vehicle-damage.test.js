import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { accumulateDamage, captureDamage, crushExcess, engineMisfire, engineStage, impactAmount, newDamage, restoreDamage } from '../../extensions/vehicle-damage/index.js';
import { dentVertices, partDamage, patchVertexNormals } from '../../extensions/vehicle-damage/deformation.js';
import { createDamageDebris, createDamageVisual } from '../../extensions/vehicle-damage/visuals.js';
import { createEngineSmoke } from '../../extensions/vehicle-damage/engine-smoke.js';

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

test('dentJobs split a dent into one job per mesh and give the same result as dent, even after the vehicle moved', () => {
  const build = () => {
    const root = new THREE.Group();
    const front = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1, 4, 4, 4), new THREE.MeshStandardMaterial());
    const door = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1, 4, 4, 4), new THREE.MeshStandardMaterial());
    door.position.set(0, 0, -0.2);
    root.add(front, door);
    return { root, front, door, visual: createDamageVisual({ THREE, root, quality: 'HIGH' }) };
  };
  const hit = { localPoint: [0, 0, 0.5], localNormal: [0, 0, 1], damage: 0.6, zone: 'front' };
  const whole = build();
  whole.visual.dent(hit);
  const sliced = build();
  const jobs = sliced.visual.dentJobs(hit);
  assert.equal(jobs.length, 2);
  assert.equal(sliced.visual.stats.dentedMeshes, 0, 'planning a dent touches no mesh');
  sliced.root.position.set(40, 0, -12); // the vehicle drives on before the jobs run
  sliced.root.rotation.y = 0.9;
  jobs[0]();
  assert.equal(sliced.visual.stats.dentedMeshes, 1);
  jobs[1]();
  for (const name of ['front', 'door']) {
    assert.deepEqual([...sliced[name].geometry.attributes.position.array], [...whole[name].geometry.attributes.position.array]);
  }
  assert.deepEqual(sliced.visual.dentJobs({ ...hit, damage: 0 }), []);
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

test('crash damage curve has a smooth onset and keeps the wall curve above it', () => {
  const hard = dv => Math.min(1, Math.max(0, dv - 4) ** 2 * 0.0024);
  // Beyond threshold + knee it is exactly the documented curve: the wall 30 and 50 km/h values and everything above them.
  for (const kmh of [30, 50, 60, 120]) {
    const dv = kmh / 3.6;
    assert.equal(impactAmount(dv), hard(dv));
  }
  for (let dv = 5; dv <= 40; dv += 0.37) assert.ok(Math.abs(impactAmount(dv) - hard(dv)) < 1e-12);
  // Below threshold - knee there is none; between them it rises monotonically from 0 to the curve at threshold + knee.
  for (const dv of [0, 1, 2.5, 3]) assert.equal(impactAmount(dv), 0);
  let previous = 0;
  for (let dv = 3; dv <= 6; dv += 0.01) {
    const amount = impactAmount(dv);
    assert.ok(amount >= previous - 1e-15, `monotonic at ${dv}`);
    previous = amount;
  }
  assert.equal(impactAmount(5), hard(5));
  // Continuous with continuous slope: finite differences stay bounded and never jump (the hard curve's slope is 0 at 4 and
  // 0.0048 at 5; the soft one reaches the same slope with no step at either end of the knee).
  const slope = dv => (impactAmount(dv + 1e-6) - impactAmount(dv - 1e-6)) / 2e-6;
  assert.ok(Math.abs(slope(3) - 0) < 1e-6 && Math.abs(slope(5) - 0.0048) < 1e-6 && Math.abs(slope(5 - 1e-3) - 0.0048) < 1e-4);
  // A 0.75 m/s difference of delta-v at the old cliff moves the damage by 0.15 points of health, where the hard threshold
  // turned damage and its event on and off (a crash with 3.99 m/s of delta-v against one with 4.75).
  assert.ok(impactAmount(4.75) - impactAmount(3.99) < 0.0015);
  assert.ok(impactAmount(4.75) > impactAmount(3.99) && impactAmount(3.99) > 0);
  // crushKneeMps 0 restores the hard threshold; threshold, coefficient and strength still apply.
  assert.equal(impactAmount(4.5, { crushKneeMps: 0 }), hard(4.5));
  assert.equal(impactAmount(3.99, { crushKneeMps: 0 }), 0);
  assert.equal(impactAmount(10, { crushThresholdMps: 6, crushStrength: 2 }), 0.0024 * 16 / 2);
  assert.equal(crushExcess(9, 4, 1), 25);
  assert.equal(impactAmount(100), 1);
});

test('engine smoke can build and draw its puff mesh ahead of the first puff', () => {
  const scene = new THREE.Scene();
  const smoke = createEngineSmoke({ THREE, scene, vehicles: () => [], visibleAt: () => true, engineOffset: () => [0, 0, 0] });
  assert.equal(scene.children.length, 0);
  const drawn = [];
  smoke.warm(mesh => drawn.push({ name: mesh.name, visible: mesh.visible, instances: mesh.geometry.instanceCount }));
  assert.deepEqual(drawn, [{ name: 'Damaged engine smoke', visible: true, instances: 0 }]);
  const [mesh] = scene.children;
  assert.equal(mesh.visible, false);
  smoke.warm(() => {});
  assert.equal(scene.children.length, 1, 'a second warm reuses the mesh');
  assert.equal(smoke.stats().particles, 0);
  smoke.dispose();
});

test('patched vertex normals match a full recompute, indexed or not', () => {
  for (const geometry of [new THREE.SphereGeometry(1, 24, 16), new THREE.SphereGeometry(1, 24, 16).toNonIndexed(), new THREE.BoxGeometry(1, 1, 1, 6, 6, 6)]) {
    geometry.computeVertexNormals();
    const dented = geometry.clone();
    const moved = [];
    dentVertices(dented.attributes.position, [0, 0, 1], [0, 0, -1], { radius: 0.7, depth: 0.2, limit: 40, write(i, x, y, z) { dented.attributes.position.setXYZ(i, x, y, z); moved.push(i); } });
    assert.ok(moved.length > 0);
    const reference = dented.clone();
    reference.computeVertexNormals();
    assert.ok(patchVertexNormals(geometry, dented, moved));
    const patched = dented.attributes.normal.array, expected = reference.attributes.normal.array;
    for (let i = 0; i < expected.length; i++) assert.ok(Math.abs(patched[i] - expected[i]) < 1e-5, `normal component ${i}: ${patched[i]} vs ${expected[i]}`);
  }
  assert.equal(patchVertexNormals(new THREE.BoxGeometry(), new THREE.BufferGeometry().setAttribute('position', new THREE.BufferAttribute(new Float32Array(9), 3)), [0]), false);
});
