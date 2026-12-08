// vehicle-render kit: the 12 m metro car and the instanced train fleet. Real size, both end versions in one geometry, four
// levels of detail that get cheaper, and a fleet that draws every car of every train in a handful of draws.
import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { buildMetroCar, trainLayout, trainTriangles, METRO_CAR_12M, TRAIN_LOD_COUNT, createTrainFleet, cityBusVehicle, cityBusCabEye, buildCityBus }
  from '../src/vendor/extensions/vehicle-render/index.js';
import { loadVehicleDefinition } from '../src/vendor/extensions/vehicle/index.js';

const lods = buildMetroCar(METRO_CAR_12M);
const box = geometry => { geometry.computeBoundingBox(); return geometry.boundingBox; };

test('a car is 12 x 2.5 m, stands on the track bed and carries a pantograph that reaches the wire', () => {
  const b = box(lods[0].body);
  assert.ok(b.min.y >= 0.1 && b.min.y < 0.2, `wheels on the rails ${b.min.y}`);
  assert.ok(Math.abs(b.max.y - METRO_CAR_12M.pantograph.head) < 0.02, `pantograph head ${b.max.y}`);
  const position = lods[0].body.getAttribute('position');
  const part = lods[0].body.getAttribute('trainPart');
  let halfWidth = 0, roof = 0;
  for (let i = 0; i < position.count; i++) {
    if (Math.abs(position.getZ(i)) < 2) halfWidth = Math.max(halfWidth, Math.abs(position.getX(i)));
    if (part.getX(i) !== 5) roof = Math.max(roof, position.getY(i));
  }
  assert.ok(Math.abs(halfWidth * 2 - 2.5) < 0.06, `width ${halfWidth * 2}`);
  assert.ok(roof > 3.25 && roof < 3.6, `roof and its equipment ${roof}`);
  assert.ok(b.max.z - b.min.z > 12 && b.max.z - b.min.z < 12.8, `length with couplers and bellows ${b.max.z - b.min.z}`);
});

test('both ends exist as a cab and as a gangway, and the doors are leaves of their own side', () => {
  for (const level of lods) {
    const parts = new Set(level.body.getAttribute('trainPart').array);
    for (const id of [0, 1, 2, 3, 4, 5, 6, 7]) assert.ok(parts.has(id), `part ${id}`);
  }
  // a door leaf of the left side (+X) is part 6, of the right side part 7, and slides along the body
  const { body } = lods[0];
  const position = body.getAttribute('position'), part = body.getAttribute('trainPart'), door = body.getAttribute('busDoor');
  for (let i = 0; i < position.count; i++) {
    const p = part.getX(i);
    if (p === 6) assert.ok(position.getX(i) > 1, 'left leaf on +X');
    if (p === 7) assert.ok(position.getX(i) < -1, 'right leaf on -X');
    if (p === 6 || p === 7) assert.ok(Math.abs(door.getY(i)) > 0.5 && door.getX(i) === 0, 'slides along z');
  }
});

test('each level of detail is cheaper, only the near levels carry glass, the far ones carry their shadow', () => {
  const triangles = trainTriangles(lods);
  assert.equal(lods.length, TRAIN_LOD_COUNT);
  for (let i = 1; i < lods.length; i++) assert.ok(triangles[i] < triangles[i - 1] * 0.75, `LOD${i} ${triangles[i]} after ${triangles[i - 1]}`);
  assert.ok(triangles[0] < 9000, `LOD0 ${triangles[0]}`);
  assert.ok(lods[0].glass && lods[1].glass === lods[0].glass && !lods[2].glass && !lods[3].glass);
  for (const level of [2, 3]) assert.ok(lods[level].body.getAttribute('busShade').array.some(value => value > 1), `LOD${level} shadow`);
  for (const level of [0, 1]) assert.ok(!lods[level].body.getAttribute('busShade').array.some(value => value > 1), `LOD${level} no body shadow`);
});

test('the layout keeps the window bays clear of the doors', () => {
  const layout = trainLayout(METRO_CAR_12M);
  assert.equal(layout.doors.length, 2);
  for (const [z0, z1] of layout.windows) for (const door of layout.doors) assert.ok(z1 <= door.z0 || z0 >= door.z1, `window ${z0}..${z1}`);
});

test('a fleet draws every car of every train in at most five draws, and shows each car its own ends', () => {
  const parent = new THREE.Group();
  const fleet = createTrainFleet({ parent, capacity: 32 });
  const poses = (x0, n) => Array.from({ length: n }, (_, i) => ({ x: x0 - i * 12.4, y: 7.5, z: 0, yaw: Math.PI / 2, pitch: 0 }));
  fleet.add('a', { cars: 3, accent: '#d23c3c', route: 'M1', destination: 'Harbour' });
  fleet.add('b', { cars: 4, accent: '#2f6fd0', route: 'M2', destination: 'Airport', pantograph: 'all' });
  fleet.set('a', { cars: poses(0, 3), lod: 0, doors: true, doorSide: 'right' });
  fleet.set('b', { cars: poses(200, 4), lods: [1, 1, 2, 3] });
  fleet.update(1);
  assert.deepEqual(fleet.levels, [3, 2, 1, 1]);
  assert.ok(fleet.draws <= 5, `draws ${fleet.draws}`);
  const lod0 = parent.getObjectByName('Metro car LOD0');
  const state = lod0.geometry.getAttribute('busState');
  const flags = [0, 1, 2].map(i => state.getZ(i));
  assert.equal(flags[0] & 3, 1, 'front car: front cab only');
  assert.equal(flags[1] & 3, 0, 'middle car: gangways at both ends');
  assert.equal(flags[2] & 3, 2, 'last car: rear cab only');
  assert.deepEqual(flags.map(f => (f & 4) > 0), [false, true, false], 'one pantograph on the middle car');
  assert.ok(flags.every(f => (f & 16) && !(f & 8)), 'the right-hand doors open');
  assert.ok(state.getX(0) > 0.4, 'doors opening');
  const lod3 = parent.getObjectByName('Metro car LOD3');
  assert.ok(lod3.geometry.getAttribute('busState').getZ(0) & 2, 'the far last car shows its rear cab');
  fleet.remove('a');
  fleet.remove('b');
  fleet.update(0.1);
  assert.equal(fleet.draws, 0);
  fleet.dispose();
});

test('the city bus is a drivable schema 2 vehicle with the driver behind the windscreen', () => {
  const { definition, seats } = cityBusVehicle();
  const vehicle = loadVehicleDefinition(definition, seats);
  assert.deepEqual(vehicle.dimensionsM, [2.55, 3.1, 12]);
  const driver = vehicle.seats.seats.find(seat => seat.id === 'driver');
  assert.ok(driver.position[0] > 0.5 && driver.position[2] > 4, `driver ${driver.position}`);
  assert.ok(driver.entry[0] < -1.3, 'the driver boards at the kerb-side front door');
  const eye = cityBusCabEye();
  const layout = buildCityBus().layout;
  assert.ok(eye[1] > layout.windscreen.y0 + 0.3 && eye[1] < layout.windscreen.y1 - 0.3, `eye ${eye[1]} in the windscreen`);
});

test('the far bus levels carry their own contact shadow (no glass draw there)', () => {
  const bus = buildCityBus();
  for (const level of [2, 3]) assert.ok(bus[level].body.getAttribute('busShade').array.some(value => value > 1), `LOD${level}`);
  assert.ok(!bus[0].body.getAttribute('busShade').array.some(value => value > 1));
});

test('every fleet mesh fits the 16 vertex attributes WebGL guarantees, and the packed part still hides the right ends', () => {
  const parent = new THREE.Group();
  const fleet = createTrainFleet({ parent, capacity: 4 });
  const meshes = [];
  parent.traverse(object => { if (object.isInstancedMesh) meshes.push(object); });
  assert.ok(meshes.length >= 5);
  for (const mesh of meshes) {
    // instanceMatrix takes four slots, instanceColor one; every geometry attribute one (they are all <= vec4)
    const slots = Object.keys(mesh.geometry.attributes).length + 4 + (mesh.instanceColor ? 1 : 0);
    assert.ok(slots <= 16, `${mesh.name}: ${slots} attributes`);
    assert.equal(mesh.geometry.getAttribute('trainPart'), undefined, `${mesh.name}: trainPart rides in busHub.x`);
  }
  // busHub.x = hub flag + 2 * part: the same parts as the unpacked geometry
  const packed = meshes.find(mesh => mesh.name === 'Metro car LOD0').geometry.getAttribute('busHub');
  const part = lods[0].body.getAttribute('trainPart'), hub = lods[0].body.getAttribute('busHub');
  for (let i = 0; i < part.count; i += 97) {
    assert.equal(Math.floor(packed.getX(i) / 2 + 0.01), part.getX(i));
    assert.equal(packed.getX(i) % 2 > 0.5, hub.getX(i) > 0.5);
  }
  fleet.dispose?.();
});
