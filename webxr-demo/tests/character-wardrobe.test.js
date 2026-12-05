// character-cc wardrobe: the pure parts (the saved look, face regions, facial hair selection, accessory fit maths). The
// runtime parts (wardrobe.js on a live character) are covered by the games' browser smokes.
import test from 'node:test';
import assert from 'node:assert/strict';
import { LOOK_SCHEMA, defaultLook, migrateLook, normalizeLook, lookToCreateOptions, lookItems } from '../../extensions/character-cc/look.js';
import { FACE, FACIAL_HAIR, faceRegionWeights, facialHairSelection } from '../../extensions/character-cc/face.js';
import { SELECT, crownOf, eyesOf, lobeOf, neckOf, wristOf } from '../src/vendor/extensions/character-cc/fit.js';

const clothing = { items: [
  { id: 'tshirt', slot: 'top' }, { id: 'jeans', slot: 'bottom' }, { id: 'shoes', slot: 'shoes' },
  { id: 'jacket', slot: 'outerwear' }, { id: 'dress', slot: 'top', occupies: ['top', 'bottom'] },
] };
const accessories = { items: { glasses_round: { slot: 'glasses' }, helmet_open: { slot: 'helmet' } } };
const catalogs = { hairStyles: ['short02', 'bob02'], facialHair: Object.keys(FACIAL_HAIR), clothing, accessories, sliders: ['height', 'weight'] };

test('defaultLook is a complete v1 look', () => {
  const look = defaultLook('female');
  assert.equal(look.schema, LOOK_SCHEMA);
  assert.equal(look.sex, 'female');
  assert.deepEqual(Object.keys(look.outfit), ['top', 'outer', 'bottom', 'shoes']);
  assert.deepEqual(Object.keys(look.accessories), ['hat', 'helmet', 'glasses', 'neck', 'wrist', 'ears']);
  assert.deepEqual(normalizeLook(look, catalogs), { look, problems: [] });
});

test('normalizeLook keeps what the game ships and reports the rest', () => {
  const { look, problems } = normalizeLook({
    schema: LOOK_SCHEMA, sex: 'male', body: { height: 3, weight: '0.25', wings: 1 }, skin: '#C99A80', eyeColor: 'blue',
    hair: { style: 'mohawk', color: '#112233' }, facialHair: { style: 'shortBeard', color: '#222222' },
    makeup: { lips: { color: '#aa2233', amount: 2 }, lids: { color: '#000000', amount: 0 } },
    outfit: { top: { id: 'dress', primary: '#ff0000', secondary: 'red' }, outer: { id: 'cape' }, shoes: 'shoes' },
    accessories: { glasses: { id: 'glasses_round', color: '#123456' }, hat: { id: 'helmet_open' } },
  }, catalogs);
  assert.deepEqual(look.body, { height: 1, weight: 0.25 });
  assert.equal(look.skin, '#c99a80');
  assert.equal(look.eyeColor, defaultLook().eyeColor);
  assert.deepEqual(look.hair, { style: null, color: '#112233' });
  assert.deepEqual(look.facialHair, { style: 'shortBeard', color: '#222222' });
  assert.deepEqual(look.makeup.lips, { color: '#aa2233', amount: 1 });
  assert.equal(look.makeup.lids, null);
  // The dress fills top and bottom; the bad secondary colour is dropped, the unknown cape reported.
  assert.deepEqual(look.outfit.top, { id: 'dress', primary: '#ff0000' });
  assert.equal(look.outfit.bottom, look.outfit.top);
  assert.deepEqual(look.outfit.shoes, { id: 'shoes' });
  assert.equal(look.outfit.outer, null);
  assert.deepEqual(look.accessories.glasses, { id: 'glasses_round', color: '#123456' });
  assert.equal(look.accessories.hat, null, 'a helmet does not go in the hat slot');
  for (const fragment of ['body.wings', 'eyeColor', 'hair.style', 'outfit.top.secondary', 'outfit.outer', 'accessories.hat']) {
    assert.ok(problems.some(problem => problem.startsWith(fragment)), `${fragment} reported in ${JSON.stringify(problems)}`);
  }
  // Normalising a normalised look changes nothing.
  assert.deepEqual(normalizeLook(look, catalogs), { look, problems: [] });
});

test('older shapes migrate and garbage becomes the default look', () => {
  const v0 = { sex: 'female', hair: 'bob02', hairColor: '#aa8844', outfit: ['dress', 'shoes'], colors: { dress: { primary: '#334455' } } };
  assert.equal(migrateLook(v0).migrated, 'v0');
  const { look, problems } = normalizeLook(v0, catalogs);
  assert.deepEqual(problems, []);
  assert.deepEqual(look.hair, { style: 'bob02', color: '#aa8844' });
  assert.deepEqual(look.outfit.top, { id: 'dress', primary: '#334455' });
  assert.deepEqual(look.outfit.shoes, { id: 'shoes' });
  for (const junk of [null, 42, 'look', { schema: 'other.v9' }]) {
    const out = normalizeLook(junk, catalogs);
    assert.deepEqual(out.look, defaultLook());
    assert.equal(out.problems.length, 1);
  }
});

test('lookToCreateOptions wears a two-slot garment once; lookItems lists what to preload', () => {
  const { look } = normalizeLook({ ...defaultLook('female'), outfit: { top: { id: 'dress', primary: '#ff0000' }, shoes: { id: 'shoes' } },
    accessories: { glasses: { id: 'glasses_round' } }, facialHair: { style: null } }, catalogs);
  const options = lookToCreateOptions(look);
  assert.deepEqual(options.outfit, ['dress', 'shoes']);
  assert.deepEqual(options.colors, { dress: { primary: '#ff0000', secondary: undefined } });
  assert.deepEqual(lookItems(look), { garments: ['dress', 'shoes'], accessories: ['glasses_round'], hair: 'short02', facialHair: null });
  assert.deepEqual(lookToCreateOptions(defaultLook()).outfit, ['none']);
});

test('face regions pick the right skin', () => {
  // Points on a stylised face (neutral hm08, metres): lip centre, upper lip, chin, an eyelid, and the forehead.
  const points = [[0, FACE.mouth.y, 0.115], [0.008, 1.5005, 0.118], [0, 1.458, 0.105], [FACE.eyes.x, FACE.eyes.y + 0.006, 0.12], [0, 1.6, 0.11]];
  const positions = Float32Array.from(points.flat()), normals = Float32Array.from(points.flatMap(() => [0, 0, 1]));
  const regions = faceRegionWeights(positions, normals);
  const weight = (region, vertex) => { const i = Array.from(regions[region].indices).indexOf(vertex); return i < 0 ? 0 : regions[region].weights[i]; };
  assert.ok(weight('lips', 0) > 0.5, 'lip centre is lips');
  assert.ok(weight('moustache', 1) > 0.5, 'upper lip is moustache');
  assert.ok(weight('chin', 2) > 0.5, 'chin is chin');
  assert.ok(weight('lids', 3) > 0.3, 'upper lid is lids');
  for (const region of Object.keys(regions)) assert.equal(weight(region, 4), 0, `forehead is not ${region}`);
});

test('facialHairSelection merges regions by their strongest weight and averages length', () => {
  const regions = { jaw: { indices: Uint32Array.of(1, 2), weights: Float32Array.of(1, 0.5) }, chin: { indices: Uint32Array.of(2, 3), weights: Float32Array.of(0.5, 1) } };
  const selection = facialHairSelection(regions, { regions: { jaw: 1, chin: 2 }, length: 0.01 });
  assert.deepEqual(Array.from(selection.indices), [1, 2, 3]);
  assert.deepEqual(Array.from(selection.weights), [1, 0.5, 1]);
  assert.deepEqual(Array.from(selection.lengths, v => +v.toFixed(5)), [0.01, 0.015, 0.02]);
});

test('fit maths measure plain points', () => {
  const ring = (y, r, z0 = 0, n = 24) => Array.from({ length: n }, (_, i) => ({ x: Math.sin(i / n * 2 * Math.PI) * r, y, z: z0 + Math.cos(i / n * 2 * Math.PI) * r }));
  const head = [...ring(1.66, 0.01, 0.03), ...ring(1.6, 0.07, 0.03), ...ring(1.5, 0.075, 0.03)];
  const crown = crownOf(head);
  assert.equal(crown.top.y, 1.66);
  assert.ok(Math.abs(crown.halfWidth - 0.07) < 1e-6, 'half-width of the top 10 cm');
  const lifted = crownOf(head, ring(1.69, 0.06, 0.03));
  assert.ok(Math.abs(lifted.top.y - (1.66 + 0.026)) < 1e-6, 'hair lifts the crown (minus 4 mm)');
  assert.equal(crownOf(head, ring(1.8, 0.06, 0.03)).top.y, 1.66 + 0.035, 'by at most 3.5 cm');
  const eyes = eyesOf([...ring(1.55, 0.012, 0.12).map(p => ({ ...p, x: p.x + 0.03 })), ...ring(1.55, 0.012, 0.12).map(p => ({ ...p, x: p.x - 0.03 }))]);
  assert.ok(Math.abs(eyes.span - 0.03) < 1e-6 && Math.abs(eyes.mid.x) < 1e-9 && Math.abs(eyes.front - 0.132) < 1e-6);
  assert.deepEqual(lobeOf([{ x: 0.07, y: 1.5, z: 0.05 }, { x: 0.074, y: 1.502, z: 0.04 }, { x: 0.072, y: 1.52, z: 0.04 }], 1).toArray().map(v => +v.toFixed(4)), [0.072, 1.501, 0.045]);
  const neck = neckOf(ring(1.43, 0.06, 0.02));
  assert.ok(Math.abs(neck.rx - 0.06) < 1e-6 && Math.abs(neck.rz - 0.06) < 1e-6 && Math.abs(neck.center.z - 0.02) < 1e-6);
  const wrist = wristOf([{ x: 0, y: 1, z: 0.03 }, { x: 0, y: 1.02, z: 0 }], { x: 0.1, y: 1, z: 0 }, { x: 0.2, y: 1, z: 0 });
  assert.deepEqual(wrist.axis.toArray(), [1, 0, 0]);
  assert.ok(Math.abs(wrist.center.x - 0.155) < 1e-9, 'centre 4.5 cm before the hand');
  assert.ok(Math.abs(wrist.radius - 0.03) < 1e-9, 'radius across the arm, not along it');
  // The neck selection is the neck column: not the trapezius beside it, nor the jaw above it.
  assert.equal(SELECT.neck(0.05, 1.43, 0.02), true);
  assert.equal(SELECT.neck(0.09, 1.41, 0.0), false);
  assert.equal(SELECT.neck(0.0, 1.45, 0.1), false);
});
