#!/usr/bin/env node
// GameSystems character-cc: exports the realism tiers' procedural textures as PNGs for other engines (Unity URP/HDRP,
// Godot, Unreal). MIT, GameSystems. Output CC0-1.0 (generated). The web runtime makes the same bytes at load
// (realism-data.js), so these files are only for engines that cannot run it. Mapping: docs/CHARACTER_REALISM.md.
//
//   node extensions/character-cc/tools/export_engine_maps.mjs [--out export/characters/realism]
//
// Writes (all linear data, no sRGB; PNG rows top = v 1, the Unity/OpenGL convention; every tile is seamless):
//   skin_detail_normal.png   256² tangent-space normal (OpenGL / Y+), pores + micro relief; tile skin.detailRepeat times
//   skin_detail_masks.png    256² R mottling (0.5 neutral), G speckles with random levels (freckles / age spots)
//   skin_detail_hdrp.png     256² HDRP detail map layout: R albedo (0.5 neutral) G normal Y, B smoothness (0.5), A normal X
//   fabric_<weave>_normal.png 64² weave normal (OpenGL / Y+) for twill, plain, knit, fleece, leather; A = height
//   skin_maps.png            copy of data/skin_maps.png (glTF UVs: use as-is with a glTF-imported body)
//   realism.json             the engine-neutral parameters, tiers and fabrics; also written to data/realism.json
import { writeFileSync, mkdirSync, copyFileSync, existsSync, readFileSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createHash } from 'node:crypto';
import { makeSkinDetailData, weaveHeight, TIER_FEATURES, tierLevel, REALISM_PARAMS, FABRICS, GARMENT_FABRIC, FACE_DETAIL_MATERIALS, CURLY_HAIR } from '../realism-data.js';
import { encodePNG } from './bake_skin_maps.mjs';

const here = dirname(fileURLToPath(import.meta.url)), extension = resolve(here, '..');
const argv = process.argv.slice(2), arg = (name, fallback) => { const i = argv.indexOf(`--${name}`); return i >= 0 ? argv[i + 1] : fallback; };
const out = resolve(arg('out', resolve(extension, '../../export/characters/realism')));
export const WEAVES = ['twill', 'plain', 'knit', 'fleece', 'leather'];

/** Rows flipped: the generators write row 0 = v 0 (GL upload order), a PNG's first row is the top (v 1). */
function flipRows(bytes, N, channels) {
  const outBytes = new Uint8Array(bytes.length), row = N * channels;
  for (let y = 0; y < N; y++) outBytes.set(bytes.subarray(y * row, (y + 1) * row), (N - 1 - y) * row);
  return outBytes;
}
// The runtime adds the stored XY slope to the surface normal (normalize(N + k (x T + y B))); the same direction in a
// unit normal map is normalize(x, y, 1), and an engine's normal scale k then matches the runtime strength exactly.
const unitNormal = (r, g) => {
  const x = r / 127.5 - 1, y = g / 127.5 - 1, l = Math.hypot(x, y, 1);
  return [x / l, y / l, 1 / l].map(c => Math.round((c * 0.5 + 0.5) * 255));
};

export function skinDetailImages(N = 256) {
  const { data } = makeSkinDetailData(N);
  const normal = new Uint8Array(N * N * 3), masks = new Uint8Array(N * N * 3), hdrp = new Uint8Array(N * N * 4);
  for (let i = 0; i < N * N; i++) {
    const r = data[i * 4], g = data[i * 4 + 1];
    const n = unitNormal(r, g);
    normal.set(n, i * 3);
    masks.set([data[i * 4 + 2], data[i * 4 + 3], 0], i * 3);
    hdrp.set([data[i * 4 + 2], n[1], 128, n[0]], i * 4);
  }
  return { normal: flipRows(normal, N, 3), masks: flipRows(masks, N, 3), hdrp: flipRows(hdrp, N, 4), size: N };
}

export function weaveImage(weave, N = 64) {
  const h = weaveHeight(weave, N), bytes = new Uint8Array(N * N * 4), wrap = i => ((i % N) + N) % N;
  const q = v => Math.round(Math.max(0, Math.min(1, v)) * 255);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const o = y * N + x, gx = h[y * N + wrap(x + 1)] - h[y * N + wrap(x - 1)], gy = h[wrap(y + 1) * N + x] - h[wrap(y - 1) * N + x];
    bytes.set([...unitNormal(q(0.5 - gx * 0.9), q(0.5 - gy * 0.9)), q(h[o])], o * 4);
  }
  return flipRows(bytes, N, 4);
}

/** data/realism.json: everything another engine needs to match the web tiers (realism-data.js is the source). */
export function realismJSON() {
  return {
    schema: 'gamesystems.character-realism/1',
    note: 'Engine-neutral character realism parameters, generated from GameSystems extensions/character-cc/realism-data.js by tools/export_engine_maps.mjs. Linear colour values, metres. Mapping to Unity URP/HDRP: docs/CHARACTER_REALISM.md.',
    tiers: Object.fromEntries(Object.entries(TIER_FEATURES).map(([k, v]) => [k, { ...v, level: tierLevel(k) }])),
    lod: { faceDetailMaterials: FACE_DETAIL_MATERIALS, note: 'beyond tiers.*.faceDetailDistance (m) hide the face detail meshes; beyond shadowDistance (m) stop casting shadows' },
    textures: {
      skinMaps: { file: 'skin_maps.png', size: 1024, uv: 'TEXCOORD_0 of the CharacterCreator body (MakeHuman hm08 UVs), glTF image convention (first row = v 0)', colorSpace: 'linear',
        channels: { r: 'ambient occlusion x cavity (1 = open); also the glTF occlusion map', g: 'thinness (1 = thin: ears, nostrils, fingers) for transmission / SSS strength', b: 'blood flow (redness) mask', a: 'oiliness / wetness mask (T-zone, lips, inner eye corners)' } },
      skinDetail: { files: ['skin_detail_normal.png', 'skin_detail_masks.png', 'skin_detail_hdrp.png'], size: 256, tiling: 'params.skin.detailRepeat over the body UVs', colorSpace: 'linear',
        runtime: 'RG detail normal slope, B mottling (0.5 neutral), A speckles with random levels (threshold by density)' },
      fabricWeave: { files: Object.values(FABRICS).map(f => `fabric_${f.weave}_normal.png`).filter((f, i, all) => all.indexOf(f) === i), size: 64, tiling: 'fabrics.*.repeat over the garment UVs', colorSpace: 'linear' },
    },
    params: REALISM_PARAMS,
    fabrics: FABRICS,
    garmentFabric: GARMENT_FABRIC,
    curlyHairPattern: { regex: CURLY_HAIR.source, flags: CURLY_HAIR.flags, appliesTo: 'hair material name; params.hair.curly scales both lobes' },
  };
}

function main() {
  mkdirSync(out, { recursive: true });
  const files = [];
  const write = (name, png, note) => { writeFileSync(resolve(out, name), png); files.push({ file: name, bytes: png.length, sha256: createHash('sha256').update(png).digest('hex'), note }); };
  const skin = skinDetailImages();
  write('skin_detail_normal.png', encodePNG(skin.size, skin.size, 3, skin.normal), 'tangent-space normal, OpenGL (Y+)');
  write('skin_detail_masks.png', encodePNG(skin.size, skin.size, 3, skin.masks), 'R mottling, G speckles');
  write('skin_detail_hdrp.png', encodePNG(skin.size, skin.size, 4, skin.hdrp), 'HDRP detail map (R albedo, G normal Y, B smoothness, A normal X)');
  for (const weave of WEAVES) write(`fabric_${weave}_normal.png`, encodePNG(64, 64, 4, weaveImage(weave)), 'weave normal, OpenGL (Y+); A height');
  const json = `${JSON.stringify(realismJSON(), null, 2)}\n`;
  writeFileSync(resolve(extension, 'data', 'realism.json'), json);
  write('realism.json', Buffer.from(json), 'engine-neutral parameters (same as extensions/character-cc/data/realism.json)');
  for (const name of ['skin_maps.png']) {
    const from = resolve(extension, 'data', name);
    if (!existsSync(from)) { console.warn(`skip ${name}: ${from} missing`); continue; }
    copyFileSync(from, resolve(out, name));
    const bytes = readFileSync(from);
    files.push({ file: name, bytes: bytes.length, sha256: createHash('sha256').update(bytes).digest('hex'), note: `copy of extensions/character-cc/data/${name}` });
  }
  const licences = {
    schema: 'gamesystems.asset-licences.v1',
    note: 'Character realism maps for other engines. Generated by extensions/character-cc/tools/export_engine_maps.mjs (procedural, no third-party input) except skin_maps.png, baked by tools/bake_skin_maps.mjs from the CharacterCreator body (MakeHuman hm08 mesh and UVs, CC0-1.0). All CC0-1.0.',
    files: files.map(f => ({ ...f, licence: 'CC0-1.0', author: 'GameSystems contributors', sources: f.file === 'skin_maps.png' ? ['MakeHuman base mesh hm08 (CC0-1.0) via CharacterCreator output/base_body.glb'] : ['procedural'] })),
  };
  writeFileSync(resolve(out, 'licences.json'), `${JSON.stringify(licences, null, 1)}\n`);
  console.log(`wrote ${files.length} files to ${out}`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main();
