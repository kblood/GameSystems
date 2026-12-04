import assert from 'node:assert/strict';
import test from 'node:test';
import { describeVehicle, interceptionSite, matchesDescription, roadblockFormation, searchStatus, stripContact }
  from '../../extensions/police-response/index.js';
import { applyTireDamage, newTires, setTires, tireState } from '../../extensions/vehicle-dynamics/tires.js';
import { ASTER_DYNAMICS } from '../../extensions/vehicle-dynamics/tuning.js';

test('descriptions match model and actual paint, independently of vehicle ID', () => {
  const report = describeVehicle({ id: 'one', modelId: 'sedan', paint: '#2D4664' });
  assert.equal(report.color, 'blue');
  assert.ok(matchesDescription(report, describeVehicle({ id: 'two', modelId: 'sedan', paint: 0x2d4664 })));
  assert.ok(!matchesDescription(report, describeVehicle({ modelId: 'sedan', paint: '#2e4765' })));
  assert.ok(!matchesDescription(report, describeVehicle({ modelId: 'truck', paint: '#2d4664' })));
  assert.equal(describeVehicle({ modelId: 'sedan', paint: 'unknown' }), null);
});

test('evasion requires quiet time and leaving the last sighting radius', () => {
  const status = (x, unseenSeconds, changedDescription = false) => searchStatus({
    origin: { x: 0, z: 0 }, position: { x, z: 0 }, radius: 56, quietSeconds: 12, unseenSeconds, changedDescription,
  });
  assert.equal(status(56, 20).lost, false);
  assert.equal(status(57, 11.99).lost, false);
  assert.equal(status(57, 12).lost, true);
  assert.equal(status(22, 4, true).lost, false);
  assert.equal(status(23, 3.5, true).lost, false);
  assert.equal(status(23, 3.6, true).lost, true);
});

const lane = (id, x, { y = 0, z = 0, yaw = 0 } = {}) => ({ id, x, y, z, yaw, length: 100 });
const sample = ({ x, y, z, yaw }, s) => ({ x, y, z: z + s, yaw });
const project = (edge, point) => ({ s: point.z - edge.z, distance: Math.hypot(edge.x - point.x, edge.y - point.y) });

test('intercepts reject occupied sites, oncoming lanes, overpasses and roads behind the sighting', () => {
  const laneAhead = lane('ahead', 2);
  const lanes = [lane('back', 0, { z: -130 }), lane('deck', 0, { y: 6 }), lane('opposite', 0, { yaw: Math.PI }),
    lane('busy', 0), laneAhead];
  const site = interceptionSite({ origin: { x: 0, y: 0, z: 0 }, heading: 0, distance: 45, minAhead: 20,
    lanes, sample, project, available: edge => edge.id !== 'busy' });
  assert.equal(site.lane, laneAhead);
  assert.equal(site.s, 45);
  assert.equal(site.lateral, 2);
});

test('roadblocks position two parked cars, plus a separated truck at higher heat', () => {
  const own = lane('northbound', 0), opposite = lane('southbound', 5, { yaw: Math.PI });
  const site = { lane: own, s: 45, pose: sample(own, 45) };
  const options = { lanes: [own, opposite], sample, project, available: () => true };
  assert.deepEqual(roadblockFormation(site, options).map(member => member.lane), [opposite, own]);
  const heavy = roadblockFormation(site, { ...options, truck: true });
  assert.equal(heavy.length, 3);
  assert.ok(heavy[0].truck && heavy[0].auxiliary);
  assert.equal(heavy[0].s - site.s, 12);
  assert.equal(heavy.at(-1).yawOffset, Math.PI / 2);
});

test('roadblocks close the same-direction neighbour lane before an oncoming lane across the median', () => {
  const own = lane('inner', 0), outer = lane('outer', -4.3), oncoming = lane('oncoming', 2.2, { yaw: Math.PI });
  const site = { lane: own, s: 45, pose: sample(own, 45) };
  const options = { lanes: [own, oncoming, outer], sample, project, available: () => true };
  assert.deepEqual(roadblockFormation(site, options).map(member => member.lane), [outer, own]);
  // Occupied neighbour: fall back to the oncoming lane rather than leaving the road unblocked.
  const fallback = roadblockFormation(site, { ...options, available: edge => edge.id !== 'outer' });
  assert.deepEqual(fallback.map(member => member.lane), [oncoming, own]);
});

test('spikes hit only wheels that sweep through their span at road height', () => {
  const strip = { x: 0, y: 0, z: 3, yaw: Math.PI / 2, halfWidth: 1.15 };
  assert.deepEqual(stripContact(strip, [-2, 0, 3.6], [3, 0, 3.6]), [0, 0, 3.6]);
  assert.equal(stripContact(strip, [-2, 0, 4.2], [3, 0, 4.2]), null);
  assert.equal(stripContact(strip, [-2, 6, 3], [3, 6, 3]), null);
  assert.equal(stripContact(strip, [-2, 0, 3], [-1, 0, 3]), null);
  assert.equal(stripContact(strip, [0, 0, 3], [0, 0, 3]), null);
});

test('burst immediately deflates one tyre and keeps the remaining grip profiles intact', () => {
  const car = { id: 'sedan', tuning: ASTER_DYNAMICS };
  const events = [];
  setTires(car, newTires());
  applyTireDamage(car, 0, { amount: car.tuning.tireDamage.punctureAmount, burst: true, cause: 'spike-strip' }, events);
  assert.equal(tireState(car, 0).state, 'flat');
  assert.equal(tireState(car, 0).pressure, 0);
  assert.equal(tireState(car, 1).pressure, 1);
  assert.ok(car.tireProfiles[0].extraRollingN > car.tireProfiles[1].extraRollingN);
  assert.equal(events[0][0], 'vehicle:tire-flat');
  assert.equal(events[0][1].cause, 'spike-strip');
});
