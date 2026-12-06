// Top-down PNG plans of the streets and blocks kit, so a person can look at the layout.
//   node extensions/world-layout/tools/plan-png.mjs [outDir]
// Writes one plan per district profile (`<profile>.png`: streets with their sidewalk, verge, parking, lane and median
// bands, blocks, lots with their front direction, alleys) and `street-sections.png` (the five cross-sections drawn to
// scale, left to right: arterial, downtown, collector, local, alley). No dependencies: a small polygon rasteriser and a
// PNG writer on node:zlib. Output is deterministic.
import { deflateSync } from 'node:zlib';
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildStreet, layoutDistrict, districtSeed, DISTRICT_PROFILES, STREET_PROFILES } from '../index.js';

const SS = 2;                                                  // supersampling per axis

const COLOUR = {
  ground: [214, 222, 196], sidewalk: [206, 203, 196], verge: [150, 178, 120], lane: [86, 88, 92], turn: [76, 78, 84],
  parking: [112, 114, 118], bike: [70, 120, 96], median: [168, 164, 150], alley: [96, 98, 102],
  block: [232, 226, 210], lotA: [243, 228, 190], lotB: [236, 214, 176], corner: [244, 190, 150], line: [70, 60, 50],
  axis: [235, 190, 40], laneLine: [190, 190, 195], front: [200, 40, 40], district: [150, 30, 150], bar: [20, 20, 20],
};

class Raster {
  constructor(w, h, background) {
    this.w = w * SS; this.h = h * SS; this.outW = w; this.outH = h;
    this.px = new Uint8Array(this.w * this.h * 3);
    for (let i = 0; i < this.px.length; i += 3) this.px.set(background, i);
  }
  fill(poly, colour) {                                          // even-odd scanline fill, coordinates in supersampled pixels
    let y0 = Infinity, y1 = -Infinity;
    for (const [, y] of poly) { y0 = Math.min(y0, y); y1 = Math.max(y1, y); }
    y0 = Math.max(0, Math.floor(y0)); y1 = Math.min(this.h - 1, Math.ceil(y1));
    for (let y = y0; y <= y1; y++) {
      const yc = y + 0.5, xs = [];
      for (let i = 0; i < poly.length; i++) {
        const a = poly[i], b = poly[(i + 1) % poly.length];
        if ((a[1] > yc) !== (b[1] > yc)) xs.push(a[0] + (yc - a[1]) / (b[1] - a[1]) * (b[0] - a[0]));
      }
      xs.sort((p, q) => p - q);
      for (let k = 0; k + 1 < xs.length; k += 2) {
        const x0 = Math.max(0, Math.round(xs[k])), x1 = Math.min(this.w, Math.round(xs[k + 1]));
        for (let x = x0; x < x1; x++) this.px.set(colour, (y * this.w + x) * 3);
      }
    }
  }
  /** Thick line segment as a quad. */
  line(a, b, width, colour) {
    const dx = b[0] - a[0], dy = b[1] - a[1], l = Math.hypot(dx, dy) || 1, nx = -dy / l * width / 2, ny = dx / l * width / 2;
    this.fill([[a[0] + nx, a[1] + ny], [b[0] + nx, b[1] + ny], [b[0] - nx, b[1] - ny], [a[0] - nx, a[1] - ny]], colour);
  }
  polyline(points, width, colour, closed = false, dash = 0) {
    for (let i = 0; i < points.length - (closed ? 0 : 1); i++) {
      const a = points[i], b = points[(i + 1) % points.length];
      if (!dash) { this.line(a, b, width, colour); continue; }
      const l = Math.hypot(b[0] - a[0], b[1] - a[1]), n = Math.max(1, Math.round(l / dash));
      for (let k = 0; k < n; k += 2) {
        const t0 = k / n, t1 = Math.min(1, (k + 1) / n);
        this.line([a[0] + (b[0] - a[0]) * t0, a[1] + (b[1] - a[1]) * t0], [a[0] + (b[0] - a[0]) * t1, a[1] + (b[1] - a[1]) * t1], width, colour);
      }
    }
  }
  /** Box-filter down to the output size, as raw RGB rows. */
  resolve() {
    const out = Buffer.alloc(this.outW * this.outH * 3);
    for (let y = 0; y < this.outH; y++) {
      for (let x = 0; x < this.outW; x++) {
        const sum = [0, 0, 0];
        for (let j = 0; j < SS; j++) for (let i = 0; i < SS; i++) {
          const p = ((y * SS + j) * this.w + x * SS + i) * 3;
          sum[0] += this.px[p]; sum[1] += this.px[p + 1]; sum[2] += this.px[p + 2];
        }
        out.set(sum.map(v => Math.round(v / (SS * SS))), (y * this.outW + x) * 3);
      }
    }
    return out;
  }
}

const CRC = (() => {
  const t = new Uint32Array(256);
  for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; }
  return t;
})();
const crc32 = buf => { let c = 0xffffffff; for (const b of buf) c = CRC[(c ^ b) & 255] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
function chunk(type, data) {
  const head = Buffer.alloc(8); head.writeUInt32BE(data.length, 0); head.write(type, 4, 'ascii');
  const tail = Buffer.alloc(4); tail.writeUInt32BE(crc32(Buffer.concat([head.subarray(4), data])), 0);
  return Buffer.concat([head, data, tail]);
}
export function encodePng(rgb, w, h) {
  const rows = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) { rows[y * (w * 3 + 1)] = 0; rgb.copy(rows, y * (w * 3 + 1) + 1, y * w * 3, (y + 1) * w * 3); }
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(rows, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}

/** World to supersampled pixels for a view `[x0, z0]` at `k` pixels per metre. */
const view = (x0, z0, k) => ([x, z]) => [(x - x0) * k * SS, (z - z0) * k * SS];

function drawStreets(r, toPx, built, k) {
  const band = (s) => [...s.edges.left, ...[...s.edges.right].reverse()].map(toPx);
  for (const st of built) for (const s of st.strips) if (s.kind === 'sidewalk') r.fill(band(s), COLOUR.sidewalk);
  for (const st of built) for (const s of st.strips) if (s.kind === 'verge') r.fill(band(s), COLOUR.verge);
  for (const st of built) for (const s of st.strips) if (['lane', 'turn', 'parking', 'bike'].includes(s.kind)) r.fill(band(s), COLOUR[s.kind === 'lane' && st.class === 'alley' ? 'alley' : s.kind]);
  for (const st of built) for (const s of st.strips) if (s.kind === 'median') r.fill(band(s), COLOUR.median);
  for (const st of built) {
    for (const lane of st.lanes) if (st.class !== 'alley') r.polyline(lane.centre.map(toPx), 0.12 * k * SS, COLOUR.laneLine, false, 2.4 * k * SS);
    if (st.class !== 'alley' && !st.medians.length) r.polyline(st.line.map(toPx), 0.2 * k * SS, COLOUR.axis, false, 4 * k * SS);
  }
}

function render(file, { width, height, k, x0, z0, built, layout, polygon, bar = 100 }) {
  const r = new Raster(Math.ceil(width * k), Math.ceil(height * k), COLOUR.ground);
  const toPx = view(x0, z0, k);
  if (layout) {
    for (const b of layout.blocks) r.fill(b.poly.map(toPx), COLOUR.block);
  }
  drawStreets(r, toPx, built, k);
  if (layout) {
    for (const a of layout.alleys) r.fill(a.poly.map(toPx), COLOUR.alley);
    for (const lot of layout.lots) {
      r.fill(lot.poly.map(toPx), lot.corner ? COLOUR.corner : (lot.index + lot.row) % 2 ? COLOUR.lotA : COLOUR.lotB);
      r.polyline(lot.poly.map(toPx), 0.35 * k * SS, COLOUR.line, true);
      const [a, b] = lot.front.edge, m = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
      r.line(toPx(m), toPx([m[0] + lot.front.facing.x * 4, m[1] + lot.front.facing.z * 4]), 0.5 * k * SS, COLOUR.front);
    }
  }
  if (polygon) r.polyline(polygon.map(toPx), 0.8 * k * SS, COLOUR.district, true, 6 * k * SS);
  const bx = 10 * SS, by = (height * k - 12) * SS;              // scale bar: thin line, a tick every 10 m
  r.line([bx, by], [bx + bar * k * SS, by], 3 * SS, COLOUR.bar);
  for (let m = 0; m <= bar; m += 10) r.line([bx + m * k * SS, by - 6 * SS], [bx + m * k * SS, by + 6 * SS], 1.5 * SS, COLOUR.bar);
  const png = encodePng(r.resolve(), r.outW, r.outH);
  writeFileSync(file, png);
  return { file, bytes: png.length, size: [r.outW, r.outH] };
}

/** A district outline: a rectangle with its north-east corner cut, rotated about its centre. */
function outline(w, h, deg, cut) {
  const pts = [[0, 0], [w - cut, 0], [w, cut], [w, h], [0, h]];
  const a = deg * Math.PI / 180, c = Math.cos(a), s = Math.sin(a), cx = w / 2, cz = h / 2;
  return pts.map(([x, z]) => [Math.round(((x - cx) * c - (z - cz) * s) * 100) / 100, Math.round(((x - cx) * s + (z - cz) * c) * 100) / 100]);
}

const PLANS = {
  downtown: { size: [560, 480], deg: 0, cut: 90 },
  midrise: { size: [600, 480], deg: 0, cut: 90 },
  corridor: { size: [820, 560], deg: 0, cut: 120 },
  suburb: { size: [640, 520], deg: 14, cut: 110 },
  industrial: { size: [980, 680], deg: 0, cut: 200 },
};

export function writePlans(outDir) {
  mkdirSync(outDir, { recursive: true });
  const written = [];
  for (const [name, { size, deg, cut }] of Object.entries(PLANS)) {
    const polygon = outline(size[0], size[1], deg, cut);
    const layout = layoutDistrict({ polygon, profile: name, seed: districtSeed(1704, 'plan', name), angle: 'auto' });
    const built = layout.streets.map(s => buildStreet({ section: s.class, line: s.line }));
    const xs = polygon.map(p => p[0]), zs = polygon.map(p => p[1]), pad = 24;
    const x0 = Math.min(...xs) - pad, z0 = Math.min(...zs) - pad, width = Math.max(...xs) - x0 + pad, height = Math.max(...zs) - z0 + pad;
    const k = 1500 / width;
    written.push({ name, stats: layout.stats, ...render(resolve(outDir, `${name}.png`), { width, height, k, x0, z0, built, layout, polygon, bar: 100 }) });
  }
  // The five cross-sections side by side, 10 px per metre, seen from above along a 48 m stretch.
  const classes = Object.keys(STREET_PROFILES), gap = 8;
  const rows = classes.map(c => buildStreet({ section: c, line: [[0, 0], [0, 48]] }));
  const total = rows.reduce((sum, s) => sum + s.row, 0) + gap * (classes.length + 1);
  let x = gap;
  const placed = rows.map(s => { const cx = x + s.row / 2; x += s.row + gap; return buildStreet({ section: s.class, line: [[cx, 0], [cx, 48]] }); });
  written.push({ name: 'street-sections', ...render(resolve(outDir, 'street-sections.png'), { width: total, height: 58, k: 10, x0: 0, z0: -5, built: placed, bar: 20 }) });
  return written;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const outDir = resolve(process.argv[2] ?? resolve(dirname(fileURLToPath(import.meta.url)), '../../../docs/evidence/world_layout_streets_blocks'));
  for (const w of writePlans(outDir)) {
    const s = w.stats;
    console.log(`${w.file}  ${w.size.join('x')}  ${(w.bytes / 1024).toFixed(0)} KiB${s ? `  blocks ${s.blocks} lots ${s.lots} street share ${(s.streetShare * 100).toFixed(1)}%` : ''}`);
  }
}
