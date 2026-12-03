// anim-graph hot path: no per-update object/array allocation in the action runner on any tier. Own file = own process,
// so the measurement sees the runner's steady state, not code paths other tests left polymorphic.
import test from 'node:test';
import assert from 'node:assert/strict';
import { skel, vehicleAnchors } from './anim-graph-fixture.js';
import * as AG from '../src/vendor/extensions/anim-graph/index.js';

const ACTIONS = { driveIdle: AG.bakeKeyed(skel, AG.vehicleDriveIdleSpec(skel)) };

test('hot path allocates no objects (runner update, every tier): under 64 B per update once optimized', () => {
  // The heap sampling profiler shows ~16 B/update (one boxed double at the update() boundary); anything that allocates an array or object per
  // update (Math.hypot, subarray, destructuring a returned array) shows up as hundreds of bytes per update.
  const seat = vehicleAnchors('aster_sedan').forSeat('driver'), st = { doorFraction: 0, steer: 0 }, prov = seat.provider(st);
  const run = AG.createActionRunner(skel);
  run.start(ACTIONS.driveIdle, { anchors: prov });
  for (const tier of AG.TIER_NAMES) {
    run.setTier(tier);
    for (let i = 0; i < 30000; i++) { st.steer = Math.sin(i * 0.01); run.update(1 / 60); }
    globalThis.gc?.();
    const h0 = process.memoryUsage().heapUsed, N = 4000;
    for (let i = 0; i < N; i++) { st.steer = Math.sin(i * 0.01); run.update(1 / 60); }
    const per = (process.memoryUsage().heapUsed - h0) / N;
    assert.ok(per < 64, `${tier}: ${per.toFixed(1)} B/update`);
  }
});
