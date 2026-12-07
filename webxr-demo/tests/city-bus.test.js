// vehicle-render kit: the 12 m low-floor city bus and its instanced fleet. Real size, four levels of detail that get cheaper,
// doors on the kerb side, and a fleet that draws every bus within its budget. Extracted from OpenCity's transit bus tests.
import assert from 'node:assert/strict';
import test from 'node:test';
import * as THREE from 'three';
import { buildCityBus, busLayout, busTriangles, CITY_BUS_12M, createBusFleet, BUS_LOD_COUNT } from '../src/vendor/extensions/vehicle-render/index.js';

const lods = buildCityBus(CITY_BUS_12M);
const box = geometry => { geometry.computeBoundingBox(); return geometry.boundingBox; };

test('the bus is 12 x 2.55 x 3.1 m (mirrors aside) and stands on the ground', () => {
  const b = box(lods[0].body);
  assert.ok(b.min.y >= -0.01 && b.min.y < 0.05, `floor ${b.min.y}`);
  assert.ok(Math.abs(b.max.y - 3.1) < 0.08, `height ${b.max.y}`);
  // the body without the mirrors: the vertices within 2 m of mid-length
  const position = lods[0].body.getAttribute('position');
  let halfWidth = 0, front = -Infinity, rear = Infinity;
  for (let i = 0; i < position.count; i++) {
    const x = position.getX(i), z = position.getZ(i);
    if (Math.abs(z) < 2) halfWidth = Math.max(halfWidth, Math.abs(x));
    if (Math.abs(x) < 1) { front = Math.max(front, z); rear = Math.min(rear, z); }
  }
  assert.ok(Math.abs(halfWidth * 2 - 2.55) < 0.06, `width ${halfWidth * 2}`);
  assert.ok(Math.abs(front - rear - 12) < 0.2, `length ${front - rear}`);
});

test('each level of detail is cheaper than the one before, and only the near levels carry glass', () => {
  const triangles = busTriangles(lods);
  assert.equal(lods.length, BUS_LOD_COUNT);
  for (let i = 1; i < lods.length; i++) assert.ok(triangles[i] < triangles[i - 1] * 0.7, `LOD${i} ${triangles[i]} after ${triangles[i - 1]}`);
  assert.ok(triangles[0] < 10_000, `LOD0 ${triangles[0]}`);
  assert.ok(triangles[3] < 600, `LOD3 ${triangles[3]}`);
  assert.ok(lods[0].glass && lods[1].glass);
  for (const lod of lods) for (const geometry of [lod.body, lod.glass].filter(Boolean)) {
    const array = geometry.getAttribute('position').array;
    assert.ok(array.every(Number.isFinite), 'finite positions');
  }
});

test('the doors open towards the kerb: the right of travel, the bus frame -X', () => {
  assert.equal(CITY_BUS_12M.kerbSide, -1);
  const door = lods[0].body.getAttribute('busDoor');
  const position = lods[0].body.getAttribute('position');
  let moving = 0;
  for (let i = 0; i < door.count; i++) {
    if (door.getX(i) === 0 && door.getY(i) === 0) continue;
    moving++;
    assert.ok(position.getX(i) < 0, 'door leaves on the kerb side');
  }
  assert.ok(moving > 0, 'door leaves animate');
});

test('the fleet draws every bus in at most six calls and opens doors over about a second', () => {
  const parent = new THREE.Group();
  const fleet = createBusFleet({ parent, capacity: 8 });
  const ids = ['R2#1', 'R2#2', 'R3#1', 'R3#2', 'D1#1', 'R1#4'];
  ids.forEach((id, i) => {
    fleet.add(id, { accent: '#2a7de1', route: 'R2', destination: 'Southfield' });
    fleet.set(id, { x: i * 20, z: 0, yaw: 0, lod: i % 4, doors: i === 0, cutaway: i === 5 });
  });
  fleet.update(0);
  assert.deepEqual(fleet.levels, [2, 1, 1, 1, 1]);
  assert.ok(fleet.draws <= 6, `draws ${fleet.draws}`);
  assert.equal(fleet.signRows, 1);
  for (let t = 0; t < 12; t++) fleet.update(0.1);
  assert.ok(fleet.pose('R2#1').door > 0.99);
  assert.equal(fleet.pose('R2#2').door, 0);
  // wheels roll with the distance covered, a teleport does not spin them
  fleet.set('R2#2', { x: 20, z: 3, yaw: 0, lod: 1 });
  fleet.update(0.1);
  assert.ok(Math.abs(fleet.pose('R2#2').wheel - 3 / CITY_BUS_12M.wheelRadius) < 1e-6);
  fleet.set('R2#2', { x: 20, z: 300, yaw: 0, lod: 1 });
  fleet.update(0.1);
  assert.ok(Math.abs(fleet.pose('R2#2').wheel - 3 / CITY_BUS_12M.wheelRadius) < 1e-6);
  fleet.remove('R2#1');
  fleet.update(0);
  assert.equal(fleet.count, 5);
  fleet.dispose();
  assert.equal(parent.children.length, 0);
});

test('window bays never overlap each other or a door, whatever order the doors are listed in', () => {
  for (const doors of [CITY_BUS_12M.doors, [...CITY_BUS_12M.doors].reverse()]) {
    const layout = busLayout({ ...CITY_BUS_12M, doors });
    for (const side of [-1, 1]) {
      const bays = [...layout.windows[side]].sort((p, q) => p[0] - q[0]);
      bays.forEach(([z0, z1], i) => {
        assert.ok(z1 > z0, `side ${side} bay ${i} is empty`);
        if (i) assert.ok(z0 >= bays[i - 1][1], `side ${side} bays ${i - 1} and ${i} overlap`);
        if (side === CITY_BUS_12M.kerbSide) for (const door of layout.doors) assert.ok(z1 <= door.z0 || z0 >= door.z1, `bay ${i} crosses a door`);
      });
    }
  }
});
