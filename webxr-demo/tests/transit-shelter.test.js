// transit kit: the bus stop's furniture as data. The shelter stands with its back to the buildings, its glass walls are solid to
// walk into, and the pole stands by the bus's front door.
import assert from 'node:assert/strict';
import test from 'node:test';
import { busStopFurniture, BUS_SHELTER } from '../../extensions/transit/index.js';

const local = (stop, item) => {
  // across (+ toward the back = right of travel) and along travel
  const [dx, dz] = stop.dir;
  const ox = item.x - stop.at[0], oz = item.z - stop.at[1];
  return { across: ox * -dz + oz * dx, along: ox * dx + oz * dz };
};

test('the shelter backs onto the buildings, to the right of travel', () => {
  const stop = { id: 's', name: 'Elm Street', at: [10, 20], dir: [1, 0] };
  const { boxes } = busStopFurniture(stop, { lines: [{ id: 'R2', color: '#2f6fd0' }] });
  const back = boxes.find(item => item.hidden && item.solid && item.depth > 3);
  assert.ok(back, 'a hidden collider behind the back wall');
  assert.ok(local(stop, back).across > 0.5, `back wall across ${local(stop, back).across}`);
  // heading +X, the right of travel is +Z
  assert.ok(back.z > stop.at[1]);
});

test('glass, lit panels and the flag are panes; the frame is boxes; nothing floats', () => {
  const stop = { id: 's', name: 'Elm Street', at: [0, 0], dir: [0, 1] };
  const { boxes, panes } = busStopFurniture(stop, { lines: [{ id: 'R1', color: '#d23c3c' }, { id: 'D1', color: '#333333' }] });
  const kinds = panes.reduce((n, pane) => ({ ...n, [pane.kind]: (n[pane.kind] ?? 0) + 1 }), {});
  assert.equal(kinds.glass, BUS_SHELTER.bays * 2 + 2);
  assert.equal(kinds.map, 1);
  assert.equal(kinds.advert, 1);
  assert.equal(kinds.flag, 2);
  assert.deepEqual(panes.find(pane => pane.kind === 'flag').row, { stop: 'Elm Street', lines: [{ id: 'R1', color: '#d23c3c' }, { id: 'D1', color: '#333333' }] });
  for (const item of boxes) assert.ok(item.y - item.height / 2 >= -1e-9, `box floats below the pavement ${item.y} ${item.height}`);
  // every visible box touches the ground or rests on something below it (the bench slats on the legs, the roof on the posts)
  const visible = boxes.filter(item => !item.hidden);
  const legs = visible.filter(item => item.y - item.height / 2 < 0.01);
  assert.ok(legs.length >= 8, 'posts, legs and the pole stand on the pavement');
  const roof = visible.reduce((p, q) => (q.y > p.y && q.width > 1 ? q : p));
  assert.ok(Math.abs(roof.y - roof.height / 2 - BUS_SHELTER.height) < 0.01, 'the roof sits on the frame');
});

test('the pole stands ahead of the shelter, by the front door of a stopped bus', () => {
  const stop = { id: 's', at: [0, 0], dir: [1, 0] };
  const { boxes } = busStopFurniture(stop);
  const pole = boxes.find(item => Math.abs(item.height - BUS_SHELTER.pole.height) < 1e-9);
  assert.ok(Math.abs(local(stop, pole).along - BUS_SHELTER.pole.along) < 1e-9);
  assert.ok(local(stop, pole).across < 0, 'kerb side of the shelter');
});

test('a stop without a shelter keeps only its pole', () => {
  const { boxes, panes } = busStopFurniture({ id: 's', at: [0, 0], dir: [1, 0] }, { shelter: false });
  assert.ok(boxes.length <= 6);
  assert.ok(panes.every(pane => pane.kind === 'flag' || pane.kind === 'timetable'));
});

test('the pane shader declares what it uses before it uses it (a program that fails to link draws nothing)', async () => {
  const THREE = await import('three');
  const { createShelterPanes } = await import('../../extensions/transit/shelter-view.js');
  const view = createShelterPanes({ THREE });
  const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.physical.vertexShader, fragmentShader: THREE.ShaderLib.physical.fragmentShader };
  view.mesh.material.onBeforeCompile(shader);
  for (const [source, names] of [[shader.vertexShader, ['paneCell', 'vPaneUv', 'vPaneMetres', 'vPaneKind']],
    [shader.fragmentShader, ['paneArt', 'paneAtlas', 'paneLights', 'vPaneUv', 'vPaneMetres', 'vPaneKind']]]) {
    for (const name of names) {
      const declared = source.search(new RegExp(`(attribute|uniform|varying|vec2|vec3|float|sampler2D)\\s+${name}\\b`));
      const used = source.search(new RegExp(`\\b${name}\\b`));
      assert.ok(declared >= 0 && declared <= used, `${name} declared before use`);
    }
  }
  view.dispose();
});
