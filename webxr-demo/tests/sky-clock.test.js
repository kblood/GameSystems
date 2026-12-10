// sky kit clock: the day clock and the sun/moon maths lifted from OpenCity's time-weather.js (engine-free).
import test from 'node:test';
import assert from 'node:assert/strict';
import {
  baseSkyColour, clockLabel, createDayClock, dayFactors, hexToLinear, lampsOn, moonDirection, skyNight, streetDensity, sunColour,
  sunDirection, sunVisible, wrapHour,
} from '../../extensions/sky/clock.js';

test('sky clock: the sun rises in the east at 06:00, peaks at noon, sets at 18:00 and the moon is opposite', () => {
  const at = h => sunDirection(h);
  assert.ok(Math.abs(at(6)[1]) < 1e-12 && at(6)[0] > 0.9);
  assert.ok(at(12)[1] > 0.9 && Math.abs(at(12)[0]) < 1e-12);
  assert.ok(Math.abs(at(18)[1]) < 1e-12 && at(18)[0] < -0.9);
  assert.ok(at(0)[1] < -0.9);
  for (const h of [0, 3.3, 7.25, 12, 19.9]) {
    const s = at(h), m = moonDirection(h);
    assert.ok(Math.abs(Math.hypot(...s) - 1) < 1e-12);
    assert.deepEqual(m, s.map(v => -v));
    assert.ok(s[2] < 0, 'the sun path leans south (-z)');
  }
});

test('sky clock: day factors, lamps and density follow the sun', () => {
  const noon = dayFactors(sunDirection(12)[1]), night = dayFactors(sunDirection(0)[1]), dusk = dayFactors(sunDirection(18.2)[1]);
  assert.equal(noon.daylight, 1); assert.equal(noon.dark, 0); assert.equal(noon.sunMix, 1);
  assert.equal(night.daylight, 0); assert.equal(night.dark, 1);
  assert.ok(dusk.twilight > 0.9);
  assert.equal(lampsOn(12), false);
  assert.equal(lampsOn(23), true);
  assert.equal(lampsOn(12, { rain: 0.5 }), true);
  assert.equal(lampsOn(12, { fog: 0.6 }), true);
  assert.ok(Math.abs(streetDensity(12) - 1) < 1e-12);
  assert.ok(Math.abs(streetDensity(0) - 0.62) < 1e-12);
  assert.ok(streetDensity(12, 1) < 0.67);
  assert.equal(skyNight(-0.5), 1);
  assert.ok(Math.abs(skyNight(-0.5, 1) - 0.1) < 1e-12);
  assert.equal(sunVisible(0.5, 0.3), 0.3);
});

test('sky clock: colours decode sRGB like three.js and blend by the sun height', () => {
  assert.deepEqual(hexToLinear('#ffffff'), [1, 1, 1]);
  assert.deepEqual(hexToLinear('#000000'), [0, 0, 0]);
  const day = baseSkyColour(1), night = baseSkyColour(-1);
  assert.deepEqual(day, hexToLinear('#a8c9df'));
  assert.deepEqual(night, hexToLinear('#14213e'));
  assert.deepEqual(sunColour(1), hexToLinear('#fff0d6'));
  assert.deepEqual(sunColour(-0.2), hexToLinear('#ffd4a1'));
});

test('sky clock: the day clock wraps, caps the weather step and labels the time', () => {
  const clock = createDayClock({ hour: 23.5, daySeconds: 1440 });
  assert.equal(clock.tick(60), 30);
  assert.equal(clock.hour, 0.5);
  assert.equal(clock.tick(-1), 0);
  assert.equal(clockLabel(0.5), '00:30');
  assert.equal(clockLabel(13.999), '13:59');
  assert.equal(wrapHour(-1), 23);
  assert.equal(wrapHour(48.25), 0.25);
  clock.setDaySeconds(-5);
  assert.equal(clock.daySeconds, 1440);
});
