// Paints car scratch strokes into an RGBA8 mask (scratch-model.js lays it out). Channels, all max-blended so painting a stroke twice
// changes nothing:
//   R bare metal: thin bright lines          G primer and gouges: darker, wider, chipped edges          B scuff: dull paint haze
// Every shape is a function of the stroke's seed and of the distance along it, so replaying a save or growing a scrape stroke
// repaints the same marks. Brush sizes are in metres and scale with the mask density, with a floor so thin lines survive a low tier.
import { STROKE_KINDS, faceTexel, faceWeights, hash01, noise1 } from './scratch-model.js';

const R = 0, G = 1, B = 2;

function splat(mask, tile, cx, cy, radius, channel, amount) {
  if (amount <= 0.004) return;
  const { data, size } = mask;
  const x0 = Math.max(tile.x, Math.floor(cx - radius)), x1 = Math.min(tile.x + tile.w - 1, Math.ceil(cx + radius));
  const y0 = Math.max(tile.y, Math.floor(cy - radius)), y1 = Math.min(tile.y + tile.h - 1, Math.ceil(cy + radius));
  const reach = 1 / Math.max(radius, 1e-3);
  for (let y = y0; y <= y1; y++) {
    for (let x = x0; x <= x1; x++) {
      const fall = 1 - Math.hypot(x - cx, y - cy) * reach;
      if (fall <= 0) continue;
      const value = Math.round(255 * Math.min(1, amount * Math.min(1, fall * 1.7)));
      const at = (y * size + x) * 4 + channel;
      if (value > data[at]) data[at] = value;
    }
  }
}

// A scratch line in tile texels from (x0, y0) to (x1, y1): a bright metal core inside a wider dark gouge, broken by noise and
// chipped at the edges.
function streak(mask, tile, [x0, y0], [x1, y1], { seed, radius, strength, gouge = 0.75, metal = 0.95, chips = 0.05, breaks = 0.28 }) {
  const dx = x1 - x0, dy = y1 - y0, length = Math.hypot(dx, dy);
  const steps = Math.max(1, Math.ceil(length * 1.6));
  const ux = length > 1e-6 ? dx / length : 1, uy = length > 1e-6 ? dy / length : 0;
  const px = -uy, py = ux;
  const grain = Math.max(3, radius * 7); // texels per noise cell
  for (let i = 0; i <= steps; i++) {
    const t = i / steps, along = t * length;
    // Broken: the line fades in and out along its length, never ending on a hard edge.
    const wear = noise1(seed ^ 0x51ed, along / grain) * 0.6 + noise1(seed ^ 0x2f1, along / (grain * 3.1)) * 0.4;
    const gate = Math.min(1, Math.max(0, (wear - breaks) / 0.22)) * Math.min(1, along / 3 + 0.35, (length - along) / 3 + 0.35);
    if (gate <= 0) continue;
    const wobble = (noise1(seed ^ 0x77, along / (grain * 2.6)) - 0.5) * radius * 1.6;
    const cx = x0 + dx * t + px * wobble, cy = y0 + dy * t + py * wobble;
    splat(mask, tile, cx, cy, radius * 1.45, G, strength * gouge * gate * 0.85);
    splat(mask, tile, cx, cy, Math.max(0.7, radius * 0.62), R, strength * metal * gate * (0.55 + 0.45 * wear));
    if (hash01(seed, Math.floor(along * 1.5), 9) < chips * gate) {
      // A chip: paint flaked off beside the line, with primer underneath and sometimes metal.
      const side = (hash01(seed, i, 4) < 0.5 ? -1 : 1) * radius * (1.7 + hash01(seed, i, 5) * 2.6);
      const bite = Math.max(0.8, radius * (0.5 + hash01(seed, i, 6) * 0.9));
      splat(mask, tile, cx + px * side, cy + py * side, bite, G, strength * 0.9);
      if (hash01(seed, i, 7) < 0.45) splat(mask, tile, cx + px * side, cy + py * side, bite * 0.5, R, strength * 0.7);
    }
  }
}

function haze(mask, tile, [cx, cy], radius, strength, seed) {
  // A scuff blotch: overlapping soft discs with a ragged outline.
  const lumps = 7;
  for (let i = 0; i < lumps; i++) {
    const angle = hash01(seed, i, 1) * Math.PI * 2, spread = radius * 0.55 * Math.sqrt(hash01(seed, i, 2));
    splat(mask, tile, cx + Math.cos(angle) * spread, cy + Math.sin(angle) * spread, radius * (0.4 + hash01(seed, i, 3) * 0.35), B,
      strength * (0.45 + hash01(seed, i, 8) * 0.4));
  }
}

function paintOnFace(mask, layout, stroke, face) {
  const tile = layout.tiles[face];
  const d = layout.density;
  const [ax, ay] = faceTexel(layout, face, stroke.a), [bx, by] = faceTexel(layout, face, stroke.b);
  const { seed, w, s } = stroke;
  if (stroke.k === STROKE_KINDS.scrape) {
    const dx = bx - ax, dy = by - ay, length = Math.hypot(dx, dy) || 1;
    const px = -dy / length, py = dx / length;
    const lines = 2 + (seed % 3);
    const core = Math.max(0.75, w * d * 0.5);
    for (let i = 0; i < lines; i++) {
      const offset = ((i + hash01(seed, i, 11)) / lines - 0.5) * w * d * 4.2;
      const trimStart = hash01(seed, i, 12) * Math.min(length * 0.15, 0.2 * d);
      const trimEnd = hash01(seed, i, 13) * Math.min(length * 0.2, 0.3 * d);
      const t0 = trimStart / length, t1 = 1 - trimEnd / length;
      if (t1 <= t0) continue;
      streak(mask, tile, [ax + dx * t0 + px * offset, ay + dy * t0 + py * offset], [ax + dx * t1 + px * offset, ay + dy * t1 + py * offset],
        { seed: seed + i * 131, radius: core * (0.8 + hash01(seed, i, 14) * 0.5), strength: s * (0.7 + hash01(seed, i, 15) * 0.3) });
    }
    // The paint dulls in a band along the whole scrape.
    const bandSteps = Math.max(1, Math.ceil(length / Math.max(1.5, w * d * 1.2)));
    for (let i = 0; i <= bandSteps; i++) {
      const t = i / bandSteps;
      splat(mask, tile, ax + dx * t, ay + dy * t, Math.max(1.6, w * d * 2.4), B, s * 0.42 * (0.6 + noise1(seed, i * 0.6) * 0.4));
    }
    return;
  }
  const radius = w * d;
  if (stroke.k === STROKE_KINDS.scuff) {
    haze(mask, tile, [ax, ay], radius, s * 0.85, seed);
    const marks = 3 + (seed % 3);
    for (let i = 0; i < marks; i++) {
      const angle = (hash01(seed, i, 21) - 0.5) * 0.7 + (hash01(seed, i, 22) < 0.25 ? Math.PI / 2 : 0);
      const length = radius * (0.5 + hash01(seed, i, 23) * 0.9);
      const ox = (hash01(seed, i, 24) - 0.5) * radius * 1.1, oy = (hash01(seed, i, 25) - 0.5) * radius * 1.1;
      const cx = ax + ox, cy = ay + oy;
      streak(mask, tile, [cx - Math.cos(angle) * length * 0.5, cy - Math.sin(angle) * length * 0.5],
        [cx + Math.cos(angle) * length * 0.5, cy + Math.sin(angle) * length * 0.5],
        { seed: seed + i * 17, radius: Math.max(0.75, d * 0.011), strength: s * 0.9, gouge: 0.4, chips: 0.02, breaks: 0.2 });
    }
    return;
  }
  // Gash: deep scratches fanning out around the dent, mostly along the panel's long direction, with chipped edges.
  haze(mask, tile, [ax, ay], radius * 0.9, s * 0.75, seed);
  const lines = 5 + (seed % 4);
  for (let i = 0; i < lines; i++) {
    const angle = (hash01(seed, i, 31) - 0.5) * 2.2 + (hash01(seed, i, 32) < 0.3 ? Math.PI / 2 : 0);
    const reach = radius * (0.45 + hash01(seed, i, 33) * 0.75);
    const spread = radius * 0.8 * Math.sqrt(hash01(seed, i, 34)), around = hash01(seed, i, 35) * Math.PI * 2;
    const cx = ax + Math.cos(around) * spread, cy = ay + Math.sin(around) * spread;
    streak(mask, tile, [cx - Math.cos(angle) * reach, cy - Math.sin(angle) * reach], [cx + Math.cos(angle) * reach, cy + Math.sin(angle) * reach],
      { seed: seed + i * 29, radius: Math.max(0.85, d * (0.012 + hash01(seed, i, 36) * 0.01)), strength: s, gouge: 0.95, chips: 0.14, breaks: 0.18 });
  }
}

// Paint one stroke into the mask on every face its normal samples.
const scratchFaces = [];
export function paintStroke(mask, layout, stroke) {
  for (const { face } of faceWeights(stroke.n[0], stroke.n[1], stroke.n[2], scratchFaces)) paintOnFace(mask, layout, stroke, face);
}

export function clearMask(mask) { mask.data.fill(0); }

export function paintAll(mask, layout, strokes) {
  clearMask(mask);
  for (const stroke of strokes) paintStroke(mask, layout, stroke);
}

// How much of the mask is marked, for tests and probes: texels with any channel above a quarter.
export function markedTexels(mask) {
  let count = 0;
  const { data } = mask;
  for (let i = 0; i < data.length; i += 4) if (data[i] > 64 || data[i + 1] > 64 || data[i + 2] > 64) count++;
  return count;
}
