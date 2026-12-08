// stream-jobs kit: the worker pool (priority order, keyed cancel, transferred buffers, the main-thread fallback, a worker
// that dies) and the per-frame apply queue (budget, cost estimates, nearest first, sliced tasks).
import test from 'node:test';
import assert from 'node:assert/strict';
import { Worker } from 'node:worker_threads';
import { collectTransferables, createApplyQueue, createJobPool, serveJobs } from '../../extensions/stream-jobs/index.js';

/** A Worker-like object over a node worker thread running serveJobs with the handlers in `source`. */
function nodeWorker(source) {
  const kit = new URL('../../extensions/stream-jobs/index.js', import.meta.url).href;
  const code = `
    import { parentPort } from 'node:worker_threads';
    import { serveJobs } from '${kit}';
    const scope = { postMessage: (data, transfer) => parentPort.postMessage(data, transfer),
      addEventListener: (type, fn) => parentPort.on('message', data => fn({ data })), removeEventListener() {} };
    ${source}
    serveJobs(handlers, scope);`;
  const worker = new Worker(new URL(`data:text/javascript,${encodeURIComponent(code)}`));
  return {
    postMessage: (data, transfer) => worker.postMessage(data, transfer),
    addEventListener: (type, fn) => worker.on(type === 'message' ? 'message' : 'error', data => fn(type === 'message' ? { data } : { error: data })),
    terminate: () => worker.terminate(),
  };
}

test('collectTransferables finds each typed array buffer once, in nested results', () => {
  const a = new Float32Array(4), b = new Uint8Array(a.buffer, 4, 4), c = new Float64Array(2);
  const found = collectTransferables({ batches: [{ a, b }, { c, n: 3, s: 'x' }], map: new Map([[1, new ArrayBuffer(8)]]) });
  assert.equal(found.size, 3);
  assert.ok(found.has(a.buffer) && found.has(c.buffer));
});

test('a worker builds a buffer and transfers it back; the pool runs jobs nearest first', async t => {
  const pool = createJobPool({ size: 1, spawn: () => nodeWorker(`
    const handlers = { fill: ({ n, v }) => ({ data: new Float32Array(n).fill(v), n }) };`) });
  t.after(() => pool.terminate());
  const order = [];
  const jobs = [5, 1, 3].map(v => pool.run('fill', { n: 1000, v }, { priority: v }).then(r => { order.push(v); return r; }));
  const results = await Promise.all(jobs);
  assert.deepEqual(results.map(r => r.data[999]), [5, 1, 3]);
  assert.ok(results.every(r => r.data instanceof Float32Array && r.data.length === 1000));
  // The first job was already posted when the others queued; the rest go in priority order.
  assert.deepEqual(order, [5, 1, 3]);
  assert.equal(pool.stats().completed, 3);
});

test('without workers the fallback runs the same handler on this thread, one job per macrotask', async () => {
  const handlers = { square: ({ x }) => ({ y: new Float64Array([x * x]) }) };
  const pool = createJobPool({ size: 0, fallback: (type, payload) => handlers[type](payload) });
  const results = await Promise.all([3, 4].map(x => pool.run('square', { x })));
  assert.deepEqual(results.map(r => r.y[0]), [9, 16]);
  assert.equal(pool.stats().fallback, true);
});

test('a keyed job that has not started can be cancelled or replaced', async () => {
  const pool = createJobPool({ size: 0, fallback: (type, { v }) => v });
  const first = pool.run('v', { v: 1 }, { key: 'a' });
  const second = pool.run('v', { v: 2 }, { key: 'a' });
  await assert.rejects(first, error => error.cancelled);
  assert.equal(await second, 2);
  const third = pool.run('v', { v: 3 }, { key: 'b' });
  assert.equal(pool.cancel('b'), true);
  await assert.rejects(third, error => error.cancelled);
  assert.equal(pool.cancel('b'), false);
});

test('a handler error rejects its job and the pool keeps serving', async t => {
  const pool = createJobPool({ size: 1, spawn: () => nodeWorker(`
    const handlers = { ok: () => 1, bad: () => { throw new Error('boom'); } };`) });
  t.after(() => pool.terminate());
  await assert.rejects(pool.run('bad', {}), /boom/);
  assert.equal(await pool.run('ok', {}), 1);
});

test('a worker that cannot start leaves its jobs to the fallback', async () => {
  const errors = [];
  const pool = createJobPool({ size: 2, spawn: () => { throw new Error('no workers here'); }, fallback: () => 'ran', onError: e => errors.push(e) });
  assert.equal(await pool.run('x', {}), 'ran');
  assert.equal(errors.length, 1);
});

test('the apply queue spends its budget nearest first and leaves the rest for the next frame', () => {
  let clock = 0;
  const queue = createApplyQueue({ budgetMs: 2, now: () => clock });
  const ran = [];
  for (const [key, priority] of [['far', 30], ['near', 5], ['mid', 12]]) queue.push({ key, priority, run: () => { ran.push(key); clock += 1.5; } });
  let frame = queue.drain();
  assert.deepEqual(ran, ['near', 'mid']);
  assert.equal(frame.left, 1);
  frame = queue.drain();
  assert.deepEqual(ran, ['near', 'mid', 'far']);
  assert.equal(queue.stats().ran, 3);
});

test('a task whose cost would overrun waits, unless nothing ran this frame; priorities are read at drain time', () => {
  let clock = 0, focus = 0;
  const queue = createApplyQueue({ budgetMs: 2, now: () => clock });
  const ran = [];
  queue.push({ key: 'big', priority: () => Math.abs(focus - 10), cost: 5, run: () => { ran.push('big'); clock += 5; } });
  queue.push({ key: 'small', priority: () => Math.abs(focus - 0), cost: 1, run: () => { ran.push('small'); clock += 1; } });
  queue.drain();
  assert.deepEqual(ran, ['small'], 'the small near task ran; the big one would overrun');
  focus = 10;
  queue.drain();
  assert.deepEqual(ran, ['small', 'big'], 'nothing else ran this frame, so the big task runs');
});

test('a sliced task returns more and runs again on the next frames', () => {
  let clock = 0, slices = 0;
  const queue = createApplyQueue({ budgetMs: 1, now: () => clock });
  queue.push({ key: 'upload', run: () => { clock += 1; return ++slices < 3 ? 'more' : undefined; } });
  queue.drain(); queue.drain(); queue.drain();
  assert.equal(slices, 3);
  assert.equal(queue.size, 0);
});
