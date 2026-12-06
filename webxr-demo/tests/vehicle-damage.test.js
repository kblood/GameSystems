import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { accumulateDamage, captureDamage, crushExcess, engineMisfire, engineStage, impactAmount, newDamage, restoreDamage } from '../../extensions/vehicle-damage/index.js';
import { DAMAGE_BUDGETS, classifyMesh, createCrumple, crumpleDepth, partDamage } from '../../extensions/vehicle-damage/deformation.js';
import { CRUMPLE_MARK_DEPTH_M, FRAME_BREAK_M } from '../../extensions/vehicle-damage/crumple.js';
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

// A box car with 12 segments a side, model origin on the ground, nose at +z.
function boxCar(size = [1.8, 1.3, 4.4], name = 'Body') {
  const geometry = new THREE.BoxGeometry(size[0], size[1], size[2], 12, 10, 30);
  geometry.translate(0, 0.25 + size[1] / 2, 0);
  const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({ name: 'Paint' }));
  mesh.name = name;
  const root = new THREE.Group();
  root.add(mesh);
  return { root, mesh, geometry };
}
const moved = (before, after) => {
  let count = 0, peak = 0;
  for (let i = 0; i < before.count; i++) {
    const d = Math.hypot(after.getX(i) - before.getX(i), after.getY(i) - before.getY(i), after.getZ(i) - before.getZ(i));
    if (d > 1e-6) { count++; peak = Math.max(peak, d); }
  }
  return { count, peak };
};

test('a crumple is local, deterministic, flattens towards the contact and respects the tier cap', () => {
  const runs = ['HIGH', 'HIGH', 'MINIMAL'].map(quality => {
    const { root, mesh, geometry } = boxCar();
    const visual = createDamageVisual({ THREE, root, quality });
    visual.dent({ localPoint: [0.3, 0.8, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1, zone: 'front' });
    return { result: moved(geometry.attributes.position, mesh.geometry.attributes.position), array: mesh.geometry.attributes.position.array, visual };
  });
  assert.deepEqual(runs[0].array, runs[1].array);
  assert.ok(runs[0].result.peak > 0.25, `wall-speed peak ${runs[0].result.peak}`);
  assert.ok(runs[2].result.count <= DAMAGE_BUDGETS.MINIMAL.vertices && runs[2].result.count > 0);
  // The rear of the car is untouched.
  const position = runs[0].visual.crumple;
  assert.ok(position.crushAt([0, 0.8, -2.2]) === 0);
  for (const { visual } of runs) visual.dispose();
});

test('dense small detail at the contact moves as one piece and does not shrink the dent on a low tier', () => {
  const { root, mesh, geometry } = boxCar();
  // Plate lettering: a few centimetres of the nose with more vertices than the whole MINIMAL cap.
  const lettering = new THREE.Mesh(new THREE.SphereGeometry(0.12, 96, 48), new THREE.MeshStandardMaterial({ name: 'Lettering' }));
  lettering.name = 'Plate_Lettering';
  lettering.position.set(0, 0.9, 2.26);
  root.add(lettering);
  const shared = lettering.geometry;
  assert.ok(shared.attributes.position.count > DAMAGE_BUDGETS.MINIMAL.vertices);
  const visual = createDamageVisual({ THREE, root, quality: 'MINIMAL' });
  const result = visual.dent({ localPoint: [0, 0.9, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1, zone: 'front' });
  assert.equal(lettering.geometry, shared, 'the detail is not cloned or written per vertex');
  assert.ok(lettering.position.z < 2.26 - 0.15, `the detail is pushed back with the crush (${lettering.position.z})`);
  assert.ok(result.radius > 0.6, `the body dent keeps its size (${result.radius})`);
  assert.ok(moved(geometry.attributes.position, mesh.geometry.attributes.position).count > 100);
  visual.dispose();
  assert.equal(lettering.position.z, 2.26, 'dispose puts it back');
});

test('a frontal crush buckles the top surface up and down while the front face only moves back', () => {
  const { root, mesh, geometry } = boxCar();
  const visual = createDamageVisual({ THREE, root, quality: 'HIGH' });
  visual.dent({ localPoint: [0, 1.3, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1, zone: 'front' });
  const before = geometry.attributes.position, after = mesh.geometry.attributes.position;
  let up = 0, down = 0, faceSideways = 0;
  for (let i = 0; i < before.count; i++) {
    const dy = after.getY(i) - before.getY(i);
    // The roof of the box (its "hood") near the nose: folds both ways, mostly outwards.
    if (before.getY(i) > 1.5 && before.getZ(i) > 1.4) { up = Math.max(up, dy); down = Math.min(down, dy); }
    // The nose face: pushed straight back, no sideways buckle.
    if (before.getZ(i) > 2.19 && Math.abs(before.getY(i) - 1.0) < 0.2 && Math.abs(before.getX(i)) < 0.5) faceSideways = Math.max(faceSideways, Math.abs(dy), Math.abs(after.getX(i) - before.getX(i)));
  }
  assert.ok(up > 0.05, `top buckles out ${up}`);
  assert.ok(down < 0, `top creases in somewhere ${down}`);
  assert.ok(faceSideways < 0.01, `face moves only along the hit ${faceSideways}`);
  visual.dispose();
});

test('a hit without a normal reported low in the body frame dents the side or rear, never counts as the underbody', () => {
  // Hosts that compute the point from the body origin (a staged police PIT) report it at sill height or below the model's floor.
  for (const localPoint of [[0.85, 0.5, -1.9], [0.9, 0, -2.2], [0.95, -0.2, 0.4]]) {
    const { root, mesh, geometry } = boxCar();
    const visual = createDamageVisual({ THREE, root, quality: 'MEDIUM' });
    visual.apply({ localPoint, damage: 0.004, cause: 'pit' }, {}, true, []);
    const { count, peak } = moved(geometry.attributes.position, mesh.geometry.attributes.position);
    assert.ok(count > 20 && peak > 0.015, `${localPoint}: ${count} vertices, ${peak} m`);
    visual.dispose();
  }
});

test('a light hit without a normal dents a curved body whose panels sit inside its widest point (mirrors, arches)', () => {
  // The bounding box is set by a mirror-wide flare: the door skin is 6 cm inside the face the guessed point lands on, further than
  // a PIT scrape's ~1.3 cm dent reaches. The point is slid onto the panel first.
  const { root, mesh, geometry } = boxCar();
  const flare = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.2, 0.3), mesh.material);
  flare.name = 'Body_Flare';
  flare.position.set(0.9, 1.1, 1.0);
  root.add(flare);
  root.updateMatrixWorld(true);
  const visual = createDamageVisual({ THREE, root, quality: 'MEDIUM' });
  visual.apply({ localPoint: [0.95, 0.3, -0.5], damage: 0.002, cause: 'pit' }, {}, true, []);
  const { count, peak } = moved(geometry.attributes.position, mesh.geometry.attributes.position);
  assert.ok(count > 10 && peak > 0.008, `${count} vertices, ${peak} m`);
  visual.dispose();
});

test('a contact on the side reported with a lengthwise normal dents near the contact, not the whole nose', () => {
  const { root, mesh, geometry } = boxCar();
  const visual = createDamageVisual({ THREE, root, quality: 'LOW' });
  visual.dent({ localPoint: [0.88, 0.66, 0.71], localNormal: [0, 0, 1], deltaV: 4.6, crash: 1, zone: 'front' });
  const { peak } = moved(geometry.attributes.position, mesh.geometry.attributes.position);
  assert.ok(peak < 0.45, `peak ${peak}`);
  visual.dispose();
});

test('the same crash deepens one dent, a second crash adds to it, a softer one changes nothing', () => {
  const { root, mesh } = boxCar();
  const visual = createDamageVisual({ THREE, root });
  const at = { localPoint: [0, 0.9, 2.2], localNormal: [0, 0, 1], zone: 'front' };
  const depth = () => visual.crumple.dents.at(-1).depth;
  visual.dent({ ...at, deltaV: 4, crash: 'a' });
  const first = depth();
  visual.dent({ ...at, deltaV: 6, crash: 'a' });
  assert.ok(Math.abs(depth() - crumpleDepth(6)) < 1e-9, 'one crash keeps its largest delta-v');
  visual.dent({ ...at, deltaV: 6, crash: 'b' });
  assert.ok(Math.abs(depth() - Math.hypot(crumpleDepth(6), crumpleDepth(6))) < 1e-9);
  assert.ok(first < crumpleDepth(6));
  const before = mesh.geometry.attributes.position.array.slice();
  visual.dent({ ...at, localPoint: [0, 0.9, 2.21], deltaV: 2, crash: 'c' });
  const after = mesh.geometry.attributes.position.array;
  let changed = 0;
  for (let i = 0; i < before.length; i++) changed = Math.max(changed, Math.abs(after[i] - before[i]));
  // A soft knock (a new crash at the same spot adds as a hypot) barely changes a deep dent: well under a fifth of its depth.
  assert.ok(changed < 0.2 * depth(), `a soft knock moved the crushed face by ${changed} (dent ${depth()})`);
  visual.dispose();
});

test('auto-discovery crushes the body, skips wheels and the interior and cracks nearby glass', () => {
  const { root, mesh, geometry } = boxCar();
  const wheel = new THREE.Mesh(new THREE.CylinderGeometry(0.35, 0.35, 0.25, 16), new THREE.MeshStandardMaterial({ name: 'Rubber' }));
  wheel.name = 'Wheel_FL__Rubber_Tire';
  wheel.position.set(0.85, 0.35, 1.45);
  const seat = new THREE.Mesh(new THREE.BoxGeometry(0.5, 0.5, 0.5), new THREE.MeshStandardMaterial({ name: 'Interior_Fabric' }));
  seat.position.set(0.4, 0.8, 1.6);
  const glass = new THREE.Mesh(new THREE.PlaneGeometry(1.4, 0.6, 6, 4), new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.3 }));
  glass.position.set(0, 1.2, 2.21);
  root.add(wheel, seat, glass);
  assert.equal(classifyMesh(mesh, root), 'body');
  assert.equal(classifyMesh(wheel, root), null);
  assert.equal(classifyMesh(seat, root), null);
  assert.equal(classifyMesh(glass, root), 'glass');
  // A brake lamp is a lamp (its node named for the brake channel), a brake rotor a wheel part.
  const stop = new THREE.Group();
  stop.name = 'Lamp_Brake_L';
  const blade = new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.05, 0.02), new THREE.MeshStandardMaterial({ name: 'Lamp_LED_Brake', emissive: '#ff0000' }));
  stop.add(blade);
  const rotor = new THREE.Mesh(new THREE.CylinderGeometry(0.15, 0.15, 0.02, 12), new THREE.MeshStandardMaterial({ name: 'Metal_BrakeRotor' }));
  rotor.name = 'Body__Metal_BrakeRotor';
  root.add(stop, rotor);
  assert.equal(classifyMesh(blade, root), 'lamp');
  assert.equal(classifyMesh(rotor, root), null);
  root.remove(stop, rotor);
  const events = [];
  const visual = createDamageVisual({ THREE, root, emit: (name, detail) => events.push([name, detail]) });
  const wheelGeometry = wheel.geometry, seatGeometry = seat.geometry;
  visual.dent({ localPoint: [0.4, 1.0, 2.2], localNormal: [0, 0, 1], deltaV: 12, crash: 1 });
  assert.notEqual(mesh.geometry, geometry);
  assert.equal(wheel.geometry, wheelGeometry);
  assert.equal(seat.geometry, seatGeometry);
  assert.ok(events.some(([name]) => name === 'damage:glass'), 'the crushed pane cracks');
  visual.dispose();
  assert.equal(mesh.geometry, geometry);
});

test('a panel liner moves behind its bent metal skin', () => {
  const { root, mesh } = boxCar();
  const door = new THREE.Group();
  door.name = 'Door';
  const trim = new THREE.Mesh(new THREE.PlaneGeometry(1.8, 1.3, 2, 2), new THREE.MeshStandardMaterial({ name: 'Interior_Plastic' }));
  trim.position.set(0, 0.9, 2.17);
  door.add(trim);
  root.add(door);
  const trimGeometry = trim.geometry, trimMaterial = trim.material;
  const visual = createDamageVisual({ THREE, root, quality: 'MEDIUM' });
  visual.dent({ localPoint: [0, 0.9, 2.2], localNormal: [0, 0, 1], deltaV: 9, crash: 1 });
  const ray = new THREE.Raycaster(new THREE.Vector3(0, 0.9, 4), new THREE.Vector3(0, 0, -1));
  root.updateMatrixWorld(true);
  const shell = ray.intersectObject(mesh)[0], lining = ray.intersectObject(trim)[0];
  assert.ok(shell.point.z < 2, 'the paint visibly moved inward');
  assert.ok(lining.point.z < shell.point.z - 0.02, 'the lining stayed behind the paint');
  assert.equal(trim.geometry, trimGeometry, 'coarse lining moves as a piece');
  assert.equal(trim.material, trimMaterial, 'panel lining does not break like a lamp');
  visual.dispose();
});

test('attachVehicleDamage takes world-space hits on any model', async () => {
  const { attachVehicleDamage } = await import('../../extensions/vehicle-damage/visuals.js');
  const { root, mesh, geometry } = boxCar();
  root.position.set(10, 0, -4);
  root.rotation.y = Math.PI / 2; // nose along +x
  const damage = attachVehicleDamage(root, { THREE, mass: 1400 });
  // A wall hit at the nose: world point at x = 10 + 2.2, normal +x (out of the car), impulse 1400 kg x 10 m/s.
  const result = damage.hit({ point: [12.2, 0.9, -4], normal: [1, 0, 0], impulse: 14000 });
  assert.ok(result.vertices > 50 && result.depth > 0.25, JSON.stringify(result));
  const { peak } = moved(geometry.attributes.position, mesh.geometry.attributes.position);
  assert.ok(peak > 0.2);
  damage.dispose();
});

test('threshold boundaries and no-rig visual path', () => {
  const panel = { open: 0.3, detach: 0.8 };
  assert.equal(partDamage(panel, 0.29), null);
  assert.equal(partDamage(panel, 0.3), 'open');
  assert.equal(partDamage(panel, 0.8), 'detached');
  // A few segments: an eight-corner cube has no vertex within a 0.7 m dent of its face centre.
  const geometry = new THREE.BoxGeometry(1, 1, 1, 4, 4, 4);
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

test('dentJobs crush one mesh per job and give the same result as dent, even after the vehicle moved', () => {
  const build = () => {
    const root = new THREE.Group();
    const front = new THREE.Mesh(new THREE.BoxGeometry(1.8, 1, 1, 8, 6, 6), new THREE.MeshStandardMaterial());
    const door = new THREE.Mesh(new THREE.BoxGeometry(1.8, 1, 1, 8, 6, 6), new THREE.MeshStandardMaterial());
    front.position.set(0, 0.8, 1.7);
    door.position.set(0, 0.8, 1.0);
    root.add(front, door);
    return { root, front, door, visual: createDamageVisual({ THREE, root, quality: 'HIGH' }) };
  };
  const hit = { localPoint: [0, 0.8, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1, zone: 'front' };
  const whole = build();
  whole.visual.dent(hit);
  const sliced = build();
  const jobs = sliced.visual.dentJobs(hit);
  assert.ok(jobs.length >= 2, `${jobs.length} jobs`);
  assert.equal(sliced.visual.stats.dentedMeshes, 0, 'planning a dent touches no mesh');
  sliced.root.position.set(40, 0, -12); // the vehicle drives on before the jobs run
  sliced.root.rotation.y = 0.9;
  sliced.root.updateMatrixWorld(true);
  let ran = 0;
  for (const job of jobs) {
    job();
    if (++ran === 1) assert.equal(sliced.visual.stats.dentedMeshes, 0, 'the first job only gathers');
  }
  assert.ok(whole.visual.stats.dentedMeshes >= 1);
  assert.equal(sliced.visual.stats.dentedMeshes, whole.visual.stats.dentedMeshes);
  for (const name of ['front', 'door']) {
    const a = sliced[name].geometry.attributes, b = whole[name].geometry.attributes;
    for (let i = 0; i < b.position.array.length; i++) assert.ok(Math.abs(a.position.array[i] - b.position.array[i]) < 1e-5, `${name} position ${i}`);
    for (let i = 0; i < b.normal.array.length; i++) assert.ok(Math.abs(a.normal.array[i] - b.normal.array[i]) < 1e-5, `${name} normal ${i}`);
  }
  assert.deepEqual(sliced.visual.crumple.dents, whole.visual.crumple.dents);
  assert.deepEqual(sliced.visual.dentJobs({ ...hit, deltaV: 0.1, crash: 2 }), [], 'a hit below the crush threshold has no jobs');
  // Running the jobs twice changes nothing; dispose restores the shared geometry.
  for (const job of jobs) job();
  assert.equal(sliced.visual.stats.crumple.hits, 1);
  whole.visual.dispose();
  sliced.visual.dispose();
});

test('fitting a dense dent to MINIMAL keeps the write to one mesh per job', () => {
  const root = new THREE.Group();
  const material = new THREE.MeshStandardMaterial({ name: 'Paint' });
  for (let i = 0; i < 4; i++) {
    const mesh = new THREE.Mesh(new THREE.PlaneGeometry(1.8, 1.4, 60, 60), material);
    mesh.position.set(0, 0.9, 2.2 - i * 0.06);
    root.add(mesh);
  }
  const visual = createDamageVisual({ THREE, root, quality: 'MINIMAL' });
  const hit = { localPoint: [0, 0.9, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1 };
  const expected = visual.dent(hit);
  visual.crumple.reset();
  visual.apply(hit, {}, true, {}, { deform: false });
  assert.equal(visual.stats.crumple.hits, 0, 'applying part effects can leave deformation to the jobs');
  let written = 0;
  for (const job of visual.dentJobs(hit)) {
    job();
    const meshes = visual.stats.dentedMeshes;
    assert.ok(meshes - written <= 1, 'a budget-fitting retry must not batch the remaining writes');
    written = meshes;
  }
  assert.ok(written > 1);
  assert.equal(visual.stats.crumple.vertices, expected.vertices);
  assert.ok(visual.stats.crumple.vertices <= DAMAGE_BUDGETS.MINIMAL.vertices);
  visual.dispose();
});

test('a lamp the planned crush reaches breaks on every tier, however far the vertex cap shrinks the dent', () => {
  const runs = ['HIGH', 'MINIMAL'].map(quality => {
    const { root } = boxCar();
    // A dense grille at the contact: on MINIMAL its vertices alone are over the cap, so the dent shrinks well short of the lamp.
    const grille = new THREE.Mesh(new THREE.PlaneGeometry(1.2, 0.5, 90, 40), new THREE.MeshStandardMaterial({ name: 'Paint' }));
    grille.position.set(0, 0.8, 2.21);
    const lamp = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.12, 0.04, 4, 2, 1), new THREE.MeshStandardMaterial({ name: 'Lamp_Head_Lens' }));
    lamp.name = 'Lamp_Head_L';
    lamp.position.set(0.68, 1.0, 2.2);
    root.add(grille, lamp);
    const events = [];
    const visual = createDamageVisual({ THREE, root, quality, emit: (name, detail) => events.push([name, detail.part]) });
    const result = visual.dent({ localPoint: [0, 0.8, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1, zone: 'front' });
    const broke = events.some(([name, part]) => name === 'damage:lamp' && part === 'Lamp_Head_L');
    visual.dispose();
    return { result, broke };
  });
  assert.ok(runs[1].result.radius < 0.45, `MINIMAL's dent is capped short of the lamp (${runs[1].result.radius})`);
  assert.ok(runs[1].result.radius < runs[0].result.radius);
  assert.ok(runs[0].broke, 'HIGH breaks the lamp');
  assert.ok(runs[1].broke, 'MINIMAL breaks it too');
});

test("a crushed copy names its rest geometry and leaves the shared source's userData alone", () => {
  const { root, mesh, geometry } = boxCar();
  geometry.userData.tag = 'shared';
  const visual = createDamageVisual({ THREE, root, quality: 'HIGH' });
  visual.dent({ localPoint: [0.3, 0.8, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1, zone: 'front' });
  assert.notEqual(mesh.geometry, geometry);
  assert.equal(mesh.geometry.userData.restGeometry, geometry);
  assert.equal(mesh.geometry.userData.tag, 'shared');
  assert.deepEqual(Object.keys(geometry.userData), ['tag']);
  visual.dispose();
});

test('crumple normals are patched around the dent only and match a full recompute away from seams', () => {
  for (const make of [() => new THREE.SphereGeometry(1, 48, 32), () => new THREE.SphereGeometry(1, 48, 32).toNonIndexed()]) {
    const geometry = make();
    geometry.computeVertexNormals(); // the faceted normals a full recompute gives, so untouched vertices compare too
    const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial());
    const root = new THREE.Group();
    root.add(mesh);
    const visual = createDamageVisual({ THREE, root, quality: 'HIGH' });
    visual.dent({ localPoint: [0.2, 0.1, 1], localNormal: [0, 0, 1], deltaV: 8, crash: 1 });
    const dented = mesh.geometry;
    assert.notEqual(dented, geometry);
    const reference = dented.clone();
    reference.computeVertexNormals();
    const position = dented.attributes.position, patched = dented.attributes.normal, expected = reference.attributes.normal;
    let compared = 0, untouched = 0;
    for (let i = 0; i < position.count; i++) {
      // Seam and pole vertices are averaged with their twins on purpose; flat (non-indexed) faces have no twins to compare.
      const x = position.getX(i), y = position.getY(i), z = position.getZ(i);
      if (Math.abs(y) > 0.97 || (Math.abs(z) < 0.02 && x < 0) || !geometry.index) {
        if (!geometry.index && patched.getX(i) === geometry.attributes.normal.getX(i)) untouched++;
        continue;
      }
      compared++;
      for (const axis of ['X', 'Y', 'Z']) assert.ok(Math.abs(patched[`get${axis}`](i) - expected[`get${axis}`](i)) < 1e-4, `vertex ${i} ${axis}`);
    }
    if (geometry.index) assert.ok(compared > 1000);
    else assert.ok(untouched > position.count / 2, 'a non-indexed mesh keeps the normals of faces away from the dent');
    visual.dispose();
  }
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

// The Aster's windscreen stayed whole after a nose crash that folded its scuttle: the pane's own vertices (a few big triangles) sat
// outside the dent while the metal round it crushed. Crushed frame metal breaks the pane (FRAME_BREAK_M).
test('a pane breaks when the metal around it is crushed, even where its own corners did not move', () => {
  const run = (localPoint, localNormal) => {
    const { root } = boxCar();
    const pane = new THREE.Mesh(new THREE.PlaneGeometry(1.6, 0.8), new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.3 }));
    pane.name = 'Windscreen';
    pane.position.set(0, 1.15, 2.21);
    root.add(pane);
    const broke = [];
    const crumple = createCrumple({ THREE, root, onBreak: (node, kind, hit) => broke.push({ node, kind, hit }) });
    const before = pane.geometry.attributes.position.array.slice();
    crumple.hit({ localPoint, localNormal, deltaV: 3, crash: 1 });
    assert.deepEqual(pane.geometry.attributes.position.array, before, 'the pane itself is not crushed');
    assert.deepEqual(pane.position.toArray(), [0, 1.15, 2.21], 'nor moved as one piece');
    crumple.dispose();
    return { pane, broke };
  };
  const { pane, broke } = run([0, 1.15, 2.2], [0, 0, 1]);
  assert.equal(broke.length, 1);
  assert.equal(broke[0].node, pane);
  assert.equal(broke[0].kind, 'glass');
  assert.ok(broke[0].hit.depth >= FRAME_BREAK_M, `frame crush ${broke[0].hit.depth}`);
  // The crack starts where the frame was crushed deepest: on the struck nose, by the pane.
  const [x, y, z] = broke[0].hit.point;
  assert.ok(Math.abs(z - 2.2) < 1e-3 && Math.abs(x) < 0.85 && y > 0.7 && y < 1.6, `crack origin ${broke[0].hit.point}`);
  assert.equal(run([0, 1.0, -2.2], [0, 0, -1]).broke.length, 0, 'a rear hit leaves the windscreen whole');
});

// The paint draws crash marks from the "crumple" attribute (vehicle-materials adds it): x the crush facing the hit, y how sharply it is bent.
test('a crush writes the crash marks into the crumple attribute, the same on both sides of a seam, and only where it exists', () => {
  const { root, mesh, geometry } = boxCar();
  geometry.setAttribute('crumple', new THREE.BufferAttribute(new Uint8Array(geometry.attributes.position.count * 2), 2, true));
  const plain = boxCar([1.8, 1.3, 4.4], 'Bumper');
  plain.mesh.position.z = 3;
  root.add(plain.root);
  const crumple = createCrumple({ THREE, root });
  crumple.hit({ localPoint: [0.3, 0.8, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1 });
  assert.notEqual(mesh.geometry, geometry);
  const marks = mesh.geometry.attributes.crumple, rest = geometry.attributes.position, restNormal = geometry.attributes.normal;
  let facing = 0, folded = 0, deep = 0, sides = 0;
  const groups = new Map();
  for (let i = 0; i < marks.count; i++) {
    const x = marks.getX(i), y = marks.getY(i);
    if (rest.getZ(i) > 2.19 && x > 0) facing++;
    // A face along the push (the flanks, the roof) was shoved back with the nose, not rubbed: no contact marks there.
    if (Math.abs(restNormal.getZ(i)) < 0.1 && rest.getZ(i) > 1.6) { sides++; assert.equal(x, 0, `no contact mark on a flank at ${i}`); }
    if (x >= 0.99) deep++;
    if (y > 0.02) folded++;
    if (rest.getZ(i) < -1.5) assert.equal(x + y, 0, 'the rear is clean');
    const key = [rest.getX(i), rest.getY(i), rest.getZ(i)].map(value => Math.round(value * 1e4)).join();
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(y);
  }
  assert.ok(facing > 20, `front vertices marked ${facing}`);
  assert.ok(sides > 20, `flank vertices checked ${sides}`);
  assert.ok(deep > 0, `a wall-speed crush saturates x at ${CRUMPLE_MARK_DEPTH_M} m`);
  assert.ok(folded > 20, `folded vertices ${folded}`);
  for (const [key, ys] of groups) assert.ok(ys.every(y => y === ys[0]), `one fold mark at ${key}: ${ys}`);
  assert.equal(plain.mesh.geometry.attributes.crumple, undefined, 'a mesh without the attribute gets none');
  crumple.dispose();
});
