// Fast checks of the parity harness itself (node --test). The full cannon-vs-Jolt table is `node scripts/parity-compare.mjs`.
import test from 'node:test';
import assert from 'node:assert/strict';
import { judge, compare, failing, markdown } from './lib/compare.mjs';
import { specFor } from './lib/specs.mjs';
import { resolveBackend, BackendUnavailable } from './lib/backends.mjs';
import { runBackend } from './lib/run.mjs';

const verdict = (key, base, cand, ref, bounds) => judge(key, base, cand, ref, bounds).verdict;

test('judge: tolerance, direction, reference and bounds', () => {
  // within 3% -> pass; outside with no direction -> regression
  assert.equal(verdict('aster.brake100.distanceM', 40, 40.5), 'pass');
  assert.equal(verdict('aster.corner40.latG', 0.5, 0.6), 'regression');
  // closer to a trusted analytic ref -> better; further -> regression
  assert.equal(verdict('aster.wall30.reboundMps', 1.1, 0.1, 0), 'better');
  assert.equal(verdict('aster.wall30.reboundMps', 0.1, 1.1, 0), 'regression');
  // lower is better without a ref
  assert.equal(verdict('aster.slope10.brakedCreepM', 0.2, 0.0), 'better');
  assert.equal(verdict('aster.slope10.brakedCreepM', 0.0, 0.2), 'regression');
  // informational metrics never fail
  assert.equal(verdict('aster.sine80.offsetM', 5, 9), 'info');
  // pass flags: passing where the baseline fails is better, the reverse is a regression
  assert.equal(verdict('vireo.ramp20_25.passed', 0, 1, 1), 'better');
  assert.equal(verdict('vireo.ramp20_25.passed', 1, 0, 1), 'regression');
  // bounds win over tolerance, and JSON null means open
  assert.equal(verdict('aster.wall30.maxZ', 8, 9.5, undefined, [-Infinity, 9]), 'regression');
  assert.equal(verdict('aster.wall30.maxZ', 9.5, 8, undefined, [null, 9]), 'better');
  // missing or non-finite candidate is a regression
  assert.equal(verdict('aster.corner40.latG', 0.5, undefined), 'regression');
  assert.equal(verdict('aster.corner40.latG', 0.5, NaN), 'regression');
});

test('every metric key resolves to a documented tolerance rule', () => {
  for (const key of ['aster.accel.t0_100', 'halden.corner60.usGradDegPerG', 'crash.headon.dvA', 'determinism.repeatError', 'adapter.ray.hitY',
    'vireo.ramp14_25.airtimeS', 'mote.trip.rollSpeedMps']) {
    const spec = specFor(key);
    assert.ok(spec.matched, `${key} fell through to the default rule`);
    assert.ok(spec.why.length > 10);
  }
});

test('known issues demote a regression but --strict still fails', () => {
  const base = { backend: 'a', metrics: { 'aster.corner40.latG': 0.5 }, refs: {}, bounds: {} };
  const cand = { backend: 'b', metrics: { 'aster.corner40.latG': 0.7 }, refs: {}, bounds: {} };
  const plain = compare(base, cand);
  assert.equal(failing(plain).length, 1);
  const withKnown = compare(base, cand, { knownIssues: [{ match: 'corner40', reason: 'tracked' }] });
  assert.equal(withKnown.counts.known, 1);
  assert.equal(failing(withKnown).length, 0);
  assert.equal(failing(withKnown, { strict: true }).length, 1);
  assert.match(markdown(withKnown), /known/);
});

test('cannon is deterministic and compares clean against itself; the bouncy self-test backend is caught', { timeout: 120000 }, async () => {
  const only = ['adapter', 'stress.tier-switch', 'damage.wall'];
  const models = ['aster_sedan'];
  const run = async name => runBackend(await resolveBackend(name), { only, models });
  const a = await run('cannon'), b = await run('cannon');
  assert.deepEqual(a.errors, []);
  assert.ok(Object.keys(a.metrics).length > 50);
  assert.equal(failing(compare(a, b)).length, 0, 'identical runs must not regress');
  assert.deepEqual(a.metrics, b.metrics, 'cannon runs are bit-identical');
  const bouncy = await run('cannon-bouncy');
  const bad = failing(compare(a, bouncy));
  assert.ok(bad.length > 3, 'a bouncy backend must fail the comparator');
  assert.ok(bad.some(row => /reboundMps|bounce/.test(row.key)));
});

test('jolt: no regressions on the adapter probes and braking when the backend is available', { timeout: 120000 }, async t => {
  let jolt;
  try { jolt = await resolveBackend('jolt'); } catch (error) {
    if (error instanceof BackendUnavailable) return t.skip(error.message.split('\n')[0]);
    throw error;
  }
  const only = ['adapter', 'performance.brake'], models = ['aster_sedan'];
  const [a, b] = [await runBackend(await resolveBackend('cannon'), { only, models }), await runBackend(jolt, { only, models })];
  assert.deepEqual(b.errors, []);
  const bad = failing(compare(a, b));
  assert.deepEqual(bad.map(row => `${row.key}: ${row.note}`), []);
});
