import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import {
  ATTRIBUTES, CARD_KIND, CHUNKS, FACADE_TIERS, FLAGS, KIND_CARDS, LAYER, LAYERS, ROOM_KIND, ROOM_KINDS, ROOMS, SCHEMES, STRIDE,
  STYLES, SHADER_VERSION, facadeSpec, fitGrid, kitFacade, kitPane, kitSite, packFacade, patchFacadeMaterial, patchShaderSource,
  splitPacked, streetBit,
} from '../../extensions/facades/index.js';
import { FACADE_STYLES, ROOM_CARDS, buildSite, createNamer, seeded, REAL_ARCHETYPES } from '../../extensions/buildings/index.js';
import { isAllowed } from '../../extensions/buildings/names.js';

const exportDir = new URL('../../export/facades/', import.meta.url);

test('packFacade writes the documented 16-float layout and null clears an instance', () => {
  const out = new Float32Array(STRIDE * 2).fill(9);
  const spec = facadeSpec({ layer: 'brick', scheme: 'ribbon', seed: 1.25, flags: FLAGS.retail | streetBit(0, 1), bay: 3.2, storey: 3.3,
    ground: 4.5, parapet: 1.1, window: { width: 1.4, sill: 0.8, head: 2.5 }, lit: 0.4, room: 'office', roof: 'membrane', wear: 0.7, trim: 0.2 });
  packFacade(out, 0, spec);
  assert.deepEqual([...out.subarray(0, STRIDE)].map(v => Math.round(v * 1000) / 1000), [
    LAYER.brick + 1, SCHEMES.ribbon, 0.25, FLAGS.retail | FLAGS.streetPZ,
    3.2, 3.3, 4.5, 1.1,
    1.4, 0.8, 2.5, 0.4,
    ROOM_KIND.office + 1, LAYER.membrane + 1, 0.7, 0.2,
  ]);
  packFacade(out, STRIDE, null);
  assert.ok(out.subarray(STRIDE).every(v => v === 0), 'a null spec leaves the instance unfaceted (facadeA.x = 0)');
  const split = splitPacked(out);
  assert.deepEqual(Object.keys(split), [...ATTRIBUTES]);
  assert.equal(split.facadeB[0], out[4]);
  assert.equal(split.facadeD[3], out[15]);
});

test('facadeSpec rejects unknown ids and out-of-range numbers', () => {
  assert.throws(() => facadeSpec({ layer: 'marble' }), /unknown facade layer/);
  assert.throws(() => facadeSpec({ scheme: 'gothic' }), /unknown facade scheme/);
  assert.throws(() => facadeSpec({ room: 'ballroom' }), /unknown room kind/);
  assert.throws(() => facadeSpec({ bay: 0.1 }), /bay/);
  assert.throws(() => facadeSpec({ lit: 2 }), /lit/);
  assert.equal(facadeSpec({ room: null, roof: null }).room, null);
});

test('fitGrid never cuts a window: whole bays and storeys that fill the wall exactly', () => {
  for (const [length, height] of [[7.3, 12], [15.55, 31], [24, 63], [3, 6], [40.2, 9.4]]) {
    const g = fitGrid(length, height, { bay: 3.6, storey: 3.1, ground: 4.2, parapet: 0.9 });
    assert.ok(g.bays >= 1 && Number.isInteger(g.bays));
    assert.ok(Math.abs(g.edge * 2 + g.bays * g.bayWidth - length) < 1e-9);
    if (g.storeys > 0) assert.ok(Math.abs(4.2 + g.storeys * g.storeyHeight - g.top) < 1e-9);
    assert.ok(g.bayWidth > 3.6 * 0.66 && g.bayWidth < 3.6 * 1.5 || g.bays === 1);
  }
});

test('the shader source carries the same layout constants as the tables', () => {
  assert.match(CHUNKS.FRAGMENT_HEAD, new RegExp(`#define FC_LAYERS ${LAYERS.length}\\b`));
  assert.match(CHUNKS.FRAGMENT_HEAD, new RegExp(`#define FC_KINDS ${ROOM_KINDS.length}\\b`));
  assert.match(CHUNKS.FRAGMENT_HEAD, new RegExp(`#define FC_TRIM ${LAYER.trim}\\b`));
  for (const name of ATTRIBUTES) assert.match(CHUNKS.VERTEX_HEAD, new RegExp(`attribute vec4 ${name};`));
  // The window grid in GLSL mirrors fitGrid: same edge, bay and storey rounding.
  assert.match(CHUNKS.FRAGMENT_HEAD, /float edge = min\( 0\.6, L \* 0\.08 \);/);
  assert.match(CHUNKS.FRAGMENT_HEAD, /floor\( \( L - 2\.0 \* edge \) \/ vFcB\.x \+ 0\.5 \)/);
  assert.match(CHUNKS.FRAGMENT_HEAD, /floor\( \( top - gnd \) \/ vFcB\.y \+ 0\.5 \)/);
  // Scheme numbers the shader switches on.
  for (const [name, number] of Object.entries({ coping: 6, awning: 7, pane: 5 })) {
    assert.equal(SCHEMES[name], number);
    assert.match(CHUNKS.FRAGMENT_HEAD, new RegExp(`scheme == ${number}`));
  }
});

// three r170 chunk anchors (a stand-in shader: the test keeps the kit free of a three.js dependency).
const ANCHORS = {
  vertex: ['#include <common>', '#include <project_vertex>'],
  fragment: ['#include <common>', '#include <color_fragment>', '#include <roughnessmap_fragment>', '#include <metalnessmap_fragment>',
    '#include <normal_fragment_maps>', '#include <emissivemap_fragment>', '#include <aomap_fragment>'],
};

test('patchShaderSource injects after every anchor and keeps the include text for later hooks', () => {
  const shader = { vertexShader: ANCHORS.vertex.join('\n'), fragmentShader: ANCHORS.fragment.join('\n') };
  patchShaderSource(shader);
  for (const anchor of ANCHORS.fragment) assert.ok(shader.fragmentShader.includes(anchor), anchor);
  const order = ['#include <color_fragment>', 'fcFacade( diffuseColor.rgb )', '#include <normal_fragment_maps>', 'if ( fcOn > 0.5 ) normal =',
    '#include <emissivemap_fragment>', 'totalEmissiveRadiance += fcEmit'];
  let at = -1;
  for (const piece of order) {
    const next = shader.fragmentShader.indexOf(piece, at + 1);
    assert.ok(next > at, `${piece} in order`);
    at = next;
  }
  assert.throws(() => patchShaderSource({ vertexShader: '', fragmentShader: '' }), /no "#include <common>"/);
});

test('patchFacadeMaterial chains the previous hook and extends the program cache key once', () => {
  const calls = [];
  const material = {
    isMeshStandardMaterial: true, userData: {},
    customProgramCacheKey: () => 'base',
    onBeforeCompile: () => calls.push('previous'),
  };
  const uniforms = { fcTier: { value: 1 } };
  patchFacadeMaterial(material, uniforms);
  patchFacadeMaterial(material, uniforms);
  assert.equal(material.customProgramCacheKey(), `base|${SHADER_VERSION}`);
  const shader = { uniforms: {}, vertexShader: ANCHORS.vertex.join('\n'), fragmentShader: ANCHORS.fragment.join('\n') };
  material.onBeforeCompile(shader, null);
  assert.deepEqual(calls, ['previous']);
  assert.equal(shader.uniforms.fcTier, uniforms.fcTier);
  assert.ok(shader.fragmentShader.includes('fcFacade'));
  assert.throws(() => patchFacadeMaterial({ userData: {} }, uniforms), /MeshStandardMaterial/);
});

test('room cards, kinds and the R7-3 tables agree', () => {
  for (const [index, kind] of ROOM_KINDS.entries()) {
    const [first, count] = KIND_CARDS[index];
    assert.ok(count >= 1, `${kind} has a card`);
    for (let i = first; i < first + count; i++) assert.equal(ROOMS[i].kind, kind);
  }
  assert.deepEqual(Object.keys(STYLES).sort(), [...FACADE_STYLES].sort(), 'every kit style maps to a layer');
  for (const style of Object.values(STYLES)) { assert.ok(style.layer in LAYER); assert.ok(style.scheme in SCHEMES); }
  assert.deepEqual(Object.keys(CARD_KIND).sort(), [...ROOM_CARDS].sort(), 'every kit room card maps to a kind');
  for (const tier of Object.values(FACADE_TIERS)) assert.ok(tier.materials >= 128 && tier.rooms >= 128);
});

test('kitSite maps a real descriptor: world-space walls, a roof slab, interior-mapped panes only where no room is modelled', () => {
  const namer = createNamer(seeded(3));
  const results = {};
  for (const archetype of Object.keys(REAL_ARCHETYPES)) {
    const site = buildSite({ archetype, id: `t-${archetype}`, lot: { x: 0, y: 0, z: 0, yaw: 0 }, seed: 7, namer });
    const mapped = kitSite(site);
    assert.equal(mapped.boxes.length, site.boxes.length);
    assert.equal(mapped.panes.length, site.glass.length);
    const walls = mapped.boxes.filter(Boolean);
    assert.ok(walls.length > 0, `${archetype}: some wall pieces take the facade`);
    for (const wall of walls) assert.ok(wall.flags & FLAGS.worldUV, 'walls map in world space');
    mapped.panes.forEach((pane, i) => {
      if (!pane) return;
      assert.equal(pane.scheme, 'pane');
      if (site.enterable !== 'exterior') assert.ok(!['shop', 'lobby'].includes(pane.room), `${archetype}: a modelled ${pane.room} keeps its glass`);
      assert.ok(pane.bay >= 0.5 && pane.storey >= 1 && pane.parapet > 2, 'room width, height and depth');
      assert.ok(site.glass[i].facade.card, 'only carded panes are mapped');
    });
    results[archetype] = { site, mapped };
  }
  const tower = Object.values(results).find(({ site }) => site.enterable === 'lobby');
  if (tower) assert.ok(tower.mapped.panes.some(Boolean), 'a lobby tower maps its upper-floor windows');
  const spec = kitFacade({ style: 'brick', roof: { kind: 'flat' } });
  assert.equal(spec.layer, 'brick');
  assert.equal(spec.scheme, 'none');
  assert.equal(kitPane({ id: 'x', size: [1, 1, 0.05] }), null, 'a pane without a card stays glass');
  assert.equal(kitPane({ id: 'x', size: [1, 1, 0.05], facade: { card: 'shop', room: [3, 4, 0.5] } }, { enterable: 'full' }), null);
  assert.equal(kitPane({ id: 'x', size: [1, 1, 0.05], facade: { card: 'shop', room: [3, 4, 0.5] } }, { enterable: 'exterior' }).room, 'shop');
  // Office glass: tinted, open-plan rooms wider than a bay, one seed per building so a run of panes shares its rooms.
  const office = id => kitPane({ id, size: [1.5, 2.7, 0.05], facade: { card: 'office', room: [1.5, 3.9, 0.1] } }, { siteSeed: 0.25 });
  assert.ok(office('a').flags & FLAGS.openPlan && office('a').flags & FLAGS.tinted);
  assert.ok(office('a').bay >= 6);
  assert.equal(office('a').seed, office('b').seed);
  const flat = kitPane({ id: 'a', size: [1.2, 1.4, 0.05], facade: { card: 'apartment', room: [3, 3.1, 0.9] } }, { siteSeed: 0.25 });
  assert.equal(flat.flags & (FLAGS.openPlan | FLAGS.tinted), 0, 'a flat keeps a room per window');
});

test('the exported atlas matches the layer table (when built)', { skip: !existsSync(new URL('manifest.json', exportDir)) }, () => {
  const manifest = JSON.parse(readFileSync(new URL('manifest.json', exportDir), 'utf8'));
  assert.deepEqual(manifest.layers.map(layer => layer.id), [...LAYERS]);
  for (const size of manifest.sizes) {
    assert.ok(existsSync(new URL(`materials-${size}-albedo.webp`, exportDir)));
    assert.ok(existsSync(new URL(`materials-${size}-normal.webp`, exportDir)));
  }
  if (manifest.rooms) {
    assert.deepEqual(manifest.rooms.map(room => room.id), ROOMS.map(room => room.id));
    for (const size of manifest.roomSizes) assert.ok(existsSync(new URL(`rooms-${size}.webp`, exportDir)));
  }
  const licences = JSON.parse(readFileSync(new URL('licences.json', exportDir), 'utf8'));
  for (const record of [...licences.sources, ...(licences.rooms ?? [])]) assert.equal(record.licence, 'CC0-1.0', JSON.stringify(record));
});

test('the sign atlas spells allowed shop names in OFL fonts, and the shader reads it (never made-up glyphs)', { skip: !existsSync(new URL('manifest.json', exportDir)) }, () => {
  const manifest = JSON.parse(readFileSync(new URL('manifest.json', exportDir), 'utf8'));
  assert.ok(manifest.signs?.length >= 32, 'a sign atlas with enough names');
  assert.equal(manifest.signAspect, 8);
  for (const size of manifest.signSizes) assert.ok(existsSync(new URL(`signs-${size}.webp`, exportDir)), `signs-${size}.webp`);
  for (const size of new Set(Object.values(FACADE_TIERS).map(tier => tier.signs))) assert.ok(manifest.signSizes.includes(size), `tier sign size ${size}`);
  for (const { name } of manifest.signs) assert.ok(isAllowed(name) && /^[\p{L} &'-]+$/u.test(name), name);
  assert.equal(new Set(manifest.signs.map(sign => sign.name)).size, manifest.signs.length, 'no name twice');
  const licences = JSON.parse(readFileSync(new URL('licences.json', exportDir), 'utf8'));
  assert.ok(licences.fonts.length >= 1);
  for (const font of licences.fonts) assert.equal(font.licence, 'OFL-1.1', font.font);
  for (const file of licences.signFiles) assert.equal(file.licence, 'CC0-1.0');
  assert.match(CHUNKS.FRAGMENT_HEAD, /uniform highp sampler2DArray fcSigns;/);
  assert.match(CHUNKS.FRAGMENT_HEAD, /textureGrad\( fcSigns,/);
  assert.doesNotMatch(CHUNKS.FRAGMENT_HEAD, /stems|bars \*/, 'the stroke-glyph lettering is gone');
});

test('kitPane clamps a wall-length room to the shader bay limit instead of throwing', () => {
  const pane = { id: 'p', at: [0, 0, 0], size: [3, 2.5, 0.05], facade: { card: 'office', room: [196.864, 4.06, 83.281] } };
  assert.doesNotThrow(() => kitPane(pane));
  assert.ok(kitPane(pane).bay <= 40);
});
