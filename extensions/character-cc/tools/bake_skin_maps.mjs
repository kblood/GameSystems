// GameSystems character-cc offline tooling (MIT). Bakes the realism skin maps of the CharacterCreator body into one RGBA
// texture in the body's UV layout (MakeHuman hm08 UVs), shared by every character (data/skin_maps.png, CC0):
//   R  ambient occlusion x cavity (1 = open)        Blender Cycles bake (bake_skin_ao.py), the glTF occlusion convention
//   G  thinness (1 = thin: ears, nostrils, fingers)  Blender "inside" AO bake: back-light transmission / SSS strength
//   B  blood flow / redness (cheeks, nose, ears, lips, knuckles, elbows, knees, heels)   SKIN_MASKS below, per vertex
//   A  oiliness / wetness (forehead, nose, chin T-zone; lips and the inner eye corners)   SKIN_MASKS below, per vertex
// The masks are smooth ellipsoids around measured hm08 landmarks (neutral base, metres, glTF frame: +x the character's
// left, +y up, +z forward), mirrored in x, rasterised in UV space and dilated over the seams.
//   node bake_skin_maps.mjs --glb <base_body.glb> --out <skin_maps.png> [--size 1024] [--samples 64]
//                           [--blender C:/Tools/Blender/blender.exe] [--preview <channels.png>] [--work <dir>]
// No dependencies: a minimal GLB reader (glb.mjs) and PNG writer (below).
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';
import { deflateSync } from 'node:zlib';
import { tmpdir } from 'node:os';
import { readGLB, meshPrimitive } from './glb.mjs';
import { REGIONS } from '../face.js';

const here = dirname(fileURLToPath(import.meta.url));
const argv = process.argv.slice(2);
const arg = (name, fallback) => { const i = argv.indexOf(`--${name}`); return i >= 0 ? argv[i + 1] : fallback; };
const size = Number(arg('size', 1024)), samples = Number(arg('samples', 64));
const glbPath = resolve(arg('glb', '')), outPath = resolve(arg('out', resolve(here, '../data/skin_maps.png')));
const blender = arg('blender', process.env.BLENDER || 'C:/Tools/Blender/blender.exe');
const work = resolve(arg('work', resolve(tmpdir(), 'cc-skin-bake')));

/** Mask ellipsoids: channel 'red' (B) or 'oil' (A); centre and radii in metres; weight 0..1; mirrored in x unless center x is 0. */
export const SKIN_MASKS = [
  // blood flow
  { ch: 'red', name: 'cheek', c: [0.047, 1.522, 0.12], r: [0.022, 0.018, 0.03], w: 0.9 },
  { ch: 'red', name: 'noseTip', c: [0, 1.518, 0.155], r: [0.015, 0.014, 0.02], w: 0.75 },
  { ch: 'red', name: 'noseWing', c: [0.016, 1.511, 0.135], r: [0.009, 0.008, 0.015], w: 0.8 },
  { ch: 'red', name: 'ear', c: [0.075, 1.535, 0.03], r: [0.02, 0.042, 0.035], w: 0.85 },
  { ch: 'red', name: 'aroundLips', c: [0, 1.484, 0.14], r: [0.032, 0.017, 0.03], w: 0.35 },
  { ch: 'red', name: 'chin', c: [0, 1.455, 0.135], r: [0.02, 0.014, 0.03], w: 0.3 },
  { ch: 'red', name: 'innerEye', c: [0.014, 1.551, 0.125], r: [0.006, 0.005, 0.01], w: 0.6 },
  { ch: 'red', name: 'lids', c: [0.031, 1.553, 0.12], r: [0.022, 0.011, 0.03], w: 0.3 },
  { ch: 'red', name: 'forehead', c: [0, 1.595, 0.14], r: [0.032, 0.02, 0.03], w: 0.18 },
  { ch: 'red', name: 'throat', c: [0, 1.4, 0.08], r: [0.04, 0.03, 0.05], w: 0.2 },
  { ch: 'red', name: 'hand', c: [0.49, 0.95, 0.225], r: [0.07, 0.09, 0.08], w: 0.45 },
  { ch: 'red', name: 'fingertips', c: [0.52, 0.89, 0.27], r: [0.03, 0.03, 0.03], w: 0.4 },
  { ch: 'red', name: 'elbow', c: [0.33, 1.19, 0.06], r: [0.04, 0.04, 0.04], w: 0.35 },
  { ch: 'red', name: 'knee', c: [0.135, 0.54, 0.1], r: [0.045, 0.05, 0.04], w: 0.45 },
  { ch: 'red', name: 'toes', c: [0.16, 0.02, 0.18], r: [0.05, 0.03, 0.05], w: 0.4 },
  { ch: 'red', name: 'heel', c: [0.185, 0.03, -0.03], r: [0.04, 0.04, 0.03], w: 0.45 },
  // oil / wetness
  { ch: 'oil', name: 'foreheadT', c: [0, 1.592, 0.14], r: [0.03, 0.022, 0.04], w: 0.8 },
  { ch: 'oil', name: 'noseBridge', c: [0, 1.54, 0.15], r: [0.012, 0.03, 0.03], w: 0.8 },
  { ch: 'oil', name: 'noseTip', c: [0, 1.517, 0.158], r: [0.016, 0.014, 0.025], w: 1 },
  { ch: 'oil', name: 'chin', c: [0, 1.458, 0.14], r: [0.018, 0.012, 0.03], w: 0.5 },
  { ch: 'oil', name: 'innerEye', c: [0.0135, 1.551, 0.12], r: [0.0045, 0.004, 0.008], w: 0.8 },
];
const smooth = (a, b, x) => { const t = Math.max(0, Math.min(1, (x - a) / (b - a))); return t * t * (3 - 2 * t); };

/** Per-vertex { red, oil } (Float32Array each) from the neutral positions. Lips are fully wet (face.js lips region). */
export function skinMasks(positions, normals) {
  const n = positions.length / 3, red = new Float32Array(n), oil = new Float32Array(n);
  for (let i = 0; i < n; i++) {
    const x = positions[i * 3], y = positions[i * 3 + 1], z = positions[i * 3 + 2];
    for (const m of SKIN_MASKS) {
      const dx = (Math.abs(x) - Math.abs(m.c[0])) / m.r[0], dy = (y - m.c[1]) / m.r[1], dz = (z - m.c[2]) / m.r[2];
      if (m.c[0] === 0 && Math.abs(dx) > 1) continue;
      const v = m.w * (1 - smooth(0.25, 1, Math.hypot(m.c[0] === 0 ? x / m.r[0] : dx, dy, dz)));
      if (m.ch === 'red') red[i] = Math.max(red[i], v); else oil[i] = Math.max(oil[i], v);
    }
    if (y > 1.38 && y < 1.6) {
      const lip = REGIONS.lips([x, y, z], [normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]]);
      oil[i] = Math.max(oil[i], lip); red[i] = Math.max(red[i], lip * 0.5);
    }
  }
  return { red, oil };
}

/** Rasterises per-vertex scalar channels over the triangles' UVs (glTF convention: v down, row 0 at the top). */
export function rasterise(uv, index, channels, S) {
  const out = channels.map(() => new Float32Array(S * S)), covered = new Uint8Array(S * S);
  for (let t = 0; t < index.length; t += 3) {
    const a = index[t], b = index[t + 1], c = index[t + 2];
    const ax = uv[a * 2] * S, ay = uv[a * 2 + 1] * S, bx = uv[b * 2] * S, by = uv[b * 2 + 1] * S, cx = uv[c * 2] * S, cy = uv[c * 2 + 1] * S;
    const area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
    if (Math.abs(area) < 1e-12) continue;
    const x0 = Math.max(0, Math.floor(Math.min(ax, bx, cx))), x1 = Math.min(S - 1, Math.ceil(Math.max(ax, bx, cx)));
    const y0 = Math.max(0, Math.floor(Math.min(ay, by, cy))), y1 = Math.min(S - 1, Math.ceil(Math.max(ay, by, cy)));
    for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
      const px = x + 0.5, py = y + 0.5;
      const w0 = ((bx - px) * (cy - py) - (by - py) * (cx - px)) / area;
      const w1 = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) / area;
      const w2 = 1 - w0 - w1;
      if (w0 < -1e-4 || w1 < -1e-4 || w2 < -1e-4) continue;
      const o = y * S + x;
      channels.forEach((ch, k) => { out[k][o] = ch[a] * w0 + ch[b] * w1 + ch[c] * w2; });
      covered[o] = 1;
    }
  }
  return { out, covered };
}

/** Grows covered texels into empty ones (seam margin), `passes` texels wide. */
export function dilate(channels, covered, S, passes = 8) {
  for (let p = 0; p < passes; p++) {
    const next = covered.slice();
    for (let y = 0; y < S; y++) for (let x = 0; x < S; x++) {
      const o = y * S + x;
      if (covered[o]) continue;
      let n = 0;
      const sums = channels.map(() => 0);
      for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const X = x + dx, Y = y + dy;
        if (X < 0 || Y < 0 || X >= S || Y >= S || !covered[Y * S + X]) continue;
        n++; channels.forEach((ch, k) => { sums[k] += ch[Y * S + X]; });
      }
      if (n) { channels.forEach((ch, k) => { ch[o] = sums[k] / n; }); next[o] = 1; }
    }
    covered.set(next);
  }
}

const CRC = new Uint32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
const crc32 = buffer => { let c = 0xffffffff; for (const b of buffer) c = CRC[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
/** 8-bit PNG (channels 1 = grey, 3 = RGB, 4 = RGBA) from interleaved bytes, rows top first. */
export function encodePNG(width, height, channels, bytes) {
  const type = { 1: 0, 3: 2, 4: 6 }[channels];
  const stride = width * channels, raw = Buffer.alloc((stride + 1) * height);
  for (let y = 0; y < height; y++) {
    raw[y * (stride + 1)] = 1; // Sub filter
    for (let i = 0; i < stride; i++) {
      const v = bytes[y * stride + i], left = i >= channels ? bytes[y * stride + i - channels] : 0;
      raw[y * (stride + 1) + 1 + i] = (v - left) & 0xff;
    }
  }
  const chunk = (tag, data) => {
    const length = Buffer.alloc(4); length.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(tag, 'ascii'), data]);
    const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(body));
    return Buffer.concat([length, body, crc]);
  };
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0); header.writeUInt32BE(height, 4); header[8] = 8; header[9] = type;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', header),
    chunk('IDAT', deflateSync(raw, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}

/** Blender float rows (bottom row first) -> glTF texel order (top row first). */
function fromBlender(file, S) {
  const data = new Float32Array(readFileSync(file).buffer.slice(0));
  if (data.length !== S * S) throw new Error(`${file}: ${data.length} texels, expected ${S * S}`);
  const out = new Float32Array(S * S);
  for (let y = 0; y < S; y++) out.set(data.subarray((S - 1 - y) * S, (S - y) * S), y * S);
  return out;
}

async function main() {
  if (!existsSync(glbPath)) throw new Error(`--glb ${glbPath} not found`);
  mkdirSync(work, { recursive: true });
  const glb = readGLB(readFileSync(glbPath));
  const body = meshPrimitive(glb, 'base');
  const P = body.attributes.POSITION.array, N = body.attributes.NORMAL.array, UV = body.attributes.TEXCOORD_0.array;
  const { red, oil } = skinMasks(P, N);
  const { out: [R, O], covered } = rasterise(UV, body.index, [red, oil], size);
  dilate([R, O], covered, size, 12);
  console.log(`masks: ${P.length / 3} vertices, ${covered.reduce((a, b) => a + b, 0)} texels`);

  if (!arg('skip-blender')) {
    const run = spawnSync(blender, ['-b', '--python', resolve(here, 'bake_skin_ao.py'), '--', '--glb', glbPath, '--out', work,
      '--size', String(size), '--samples', String(samples)], { encoding: 'utf8', maxBuffer: 64 << 20 });
    const lines = `${run.stdout}\n${run.stderr}`.split('\n').filter(l => /^BAKE|Error|Traceback/.test(l));
    console.log(lines.join('\n'));
    if (run.status !== 0) throw new Error(`blender exited ${run.status}`);
  }
  const ao = fromBlender(resolve(work, 'ao.f32'), size), thin = fromBlender(resolve(work, 'thin.f32'), size);
  const bytes = new Uint8Array(size * size * 4), q = v => Math.round(Math.max(0, Math.min(1, v)) * 255);
  for (let i = 0; i < size * size; i++) {
    bytes[i * 4] = q(ao[i]); bytes[i * 4 + 1] = q(thin[i]); bytes[i * 4 + 2] = q(R[i]); bytes[i * 4 + 3] = q(O[i]);
  }
  mkdirSync(dirname(outPath), { recursive: true });
  writeFileSync(outPath, encodePNG(size, size, 4, bytes));
  console.log(`wrote ${outPath}`);
  const preview = arg('preview');
  if (preview) {   // the four channels side by side, grey
    const W = size * 4, grey = new Uint8Array(W * size);
    for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) for (let k = 0; k < 4; k++) grey[y * W + k * size + x] = bytes[(y * size + x) * 4 + k];
    writeFileSync(resolve(preview), encodePNG(W, size, 1, grey));
  }
}
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main().catch(error => { console.error(error); process.exit(1); });
