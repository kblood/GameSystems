// Pure scratch model: projection layout, stroke placement, painting and the mask pool (the OpenCity suite covers the shader and visual).
import assert from 'node:assert/strict';
import test from 'node:test';
import { createMaskPool } from '../../extensions/vehicle-damage/scratch-gpu.js';
import { markedTexels, paintAll } from '../../extensions/vehicle-damage/scratch-paint.js';
import { faceTexel, faceWeights, makeStroke, newTrail, sanitizeStroke, scratchLayout, scrapeSample } from '../../extensions/vehicle-damage/scratch-model.js';
import { scrapeMarks } from '../../extensions/vehicle-dynamics/scratch-marks.js';

test('layout tiles stay inside the atlas and the +x face maps z along its width', () => {
  const layout = scratchLayout([-0.9, 0.2, -2.2], [1.8, 1.3, 4.4], 256);
  for (const t of layout.tiles) assert.ok(t.x >= 0 && t.y >= 0 && t.x + t.w <= 256 && t.y + t.h <= 256);
  assert.ok(faceTexel(layout, 0, [0.9, 0.5, 2.2])[0] > faceTexel(layout, 0, [0.9, 0.5, -2.2])[0]);
  assert.deepEqual(faceWeights(0, -1, 0), []);
});

test('a scrape along +z leaves a stroke whose older end is ahead, and painting marks the mask', () => {
  const { stroke } = scrapeSample(newTrail(), { point: [0.9, 0.7, 0], normal: [1, 0, 0], slide: [0, 0, 1], speed: 10, dt: 0.1, serial: 1 });
  assert.ok(stroke.a[2] > stroke.b[2]);
  assert.deepEqual(sanitizeStroke(JSON.parse(JSON.stringify(stroke))), stroke);
  const layout = scratchLayout([-0.9, 0.2, -2.2], [1.8, 1.3, 4.4], 256);
  const mask = { size: 256, data: new Uint8Array(256 * 256 * 4) };
  paintAll(mask, layout, [makeStroke(0, [0.9, 0.7, 1.5], [0.9, 0.7, -1.5], [1, 0, 0], 0.04, 0.9, 5)]);
  assert.ok(markedTexels(mask) > 30);
});

test('the pool never holds more than its cap and evicts the oldest owner', () => {
  const pool = createMaskPool({ make: size => ({ size, data: new Uint8Array(size * size * 4) }), capacity: 2 });
  const owners = [0, 1, 2].map(() => ({ gone: false, evicted() { this.gone = true; } }));
  owners.forEach(owner => pool.acquire(owner, 4));
  assert.equal(pool.live, 2);
  assert.ok(owners[0].gone && !owners[1].gone && !owners[2].gone);
  assert.equal(pool.created, 2);
});

test('scrapeMarks stores strokes in the car damage record', () => {
  const car = { id: 'a', motion: { quaternion: [0, 0, 0, 1] }, damage: {} };
  const events = scrapeMarks(car, { point: [1, 0.5, 0], normal: [1, 0, 0], speed: 5 }, [0, 0, 10], [0.9, 0.7, 0.3], 60);
  assert.equal(events[0][0], 'vehicle:scratch');
  assert.equal(car.damage.scratches.length, 1);
});
