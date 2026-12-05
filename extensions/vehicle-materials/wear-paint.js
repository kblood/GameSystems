// The wear field painter: scratch strokes (vehicle-damage scratch-model.js, unchanged format and events) painted into a per-car RGBA8
// field in UV1. Pure: typed arrays only.
//
// A3e painted the strokes into five box-projected face tiles and the shader projected the fragment's current position onto them, so a
// mark stayed where the metal had been before a dent (and a dent pushed a mark off its own face). Here every texel of the field belongs
// to one point of the model's rest surface (UV1 is never touched by the crumple deformer), so a mark stays on the metal it was painted
// on and follows every dent, on any LOD, at any later time.
//
// Field channels (the same as A3e's mask, so the line shader carries over):
//   R scuff (worn clear coat: fine parallel scratches and a matte haze)
//   G gouge (deep marks through to primer and bare metal)
//   BA the scratch direction in UV1 axes as a doubled angle (cos 2a, sin 2a) times coherence, stored as v * 0.5 + 0.5
//
// Painting works in 3D, against the model's rest triangles: a stroke defines a frame on the surface (origin a, `d` along the slide,
// `t` across it, `n` out of the paint). Only triangles that face the stroke and stand proud of it are painted: the contact plane is
// the outermost surface point near the stroke, and a texel more than `reach` behind it (a recessed door belly, a window, the inside of
// a wheel arch, the far flank) is never marked. A light rub marks the high points only; a hard grind reaches into the hollows.
import { IMPACT_SLIDE_M, STROKE_KINDS, hash01, noise1 } from '../vehicle-damage/scratch-model.js';

export const FIELD_NEUTRAL = 128;
const smooth = (edge0, edge1, x) => {
  const t = Math.min(1, Math.max(0, (x - edge0) / (edge1 - edge0)));
  return t * t * (3 - 2 * t);
};

// ---- surface index ------------------------------------------------------------------------------------------------------------
// The rest triangles of every wear mesh of one model, in the model frame, with their UV1 and a uniform grid for lookups. Built once
// per model and shared by every car of that model. `parts`: [{ positions (model frame), uv1, index | null, normals? }]. A triangle's
// outward side is its winding's, or, with vertex normals (model frame), the side they point to: a mirrored or flipped mesh still
// faces out.
export function createSurfaceIndex(parts, { cell = 0.2 } = {}) {
  let count = 0;
  for (const part of parts) count += (part.index ? part.index.length : part.positions.length / 3) / 3 | 0;
  const P = new Float32Array(count * 9), U = new Float32Array(count * 6), N = new Float32Array(count * 3);
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  let t = 0;
  for (const part of parts) {
    const { positions, uv1, index, normals } = part;
    const tris = (index ? index.length : positions.length / 3) / 3 | 0;
    for (let k = 0; k < tris; k++, t++) {
      for (let c = 0; c < 3; c++) {
        const v = index ? index[k * 3 + c] : k * 3 + c;
        for (let i = 0; i < 3; i++) {
          const value = positions[v * 3 + i];
          P[t * 9 + c * 3 + i] = value;
          if (value < min[i]) min[i] = value;
          if (value > max[i]) max[i] = value;
        }
        U[t * 6 + c * 2] = uv1[v * 2];
        U[t * 6 + c * 2 + 1] = uv1[v * 2 + 1];
      }
      const o = t * 9;
      const e1x = P[o + 3] - P[o], e1y = P[o + 4] - P[o + 1], e1z = P[o + 5] - P[o + 2];
      const e2x = P[o + 6] - P[o], e2y = P[o + 7] - P[o + 1], e2z = P[o + 8] - P[o + 2];
      const nx = e1y * e2z - e1z * e2y, ny = e1z * e2x - e1x * e2z, nz = e1x * e2y - e1y * e2x;
      let length = Math.hypot(nx, ny, nz) || 1;
      if (normals) {
        let sx = 0, sy = 0, sz = 0;
        for (let c = 0; c < 3; c++) {
          const v = index ? index[k * 3 + c] : k * 3 + c;
          sx += normals[v * 3]; sy += normals[v * 3 + 1]; sz += normals[v * 3 + 2];
        }
        if (sx * nx + sy * ny + sz * nz < 0) length = -length;
      }
      N[t * 3] = nx / length; N[t * 3 + 1] = ny / length; N[t * 3 + 2] = nz / length;
    }
  }
  if (!count) return { count: 0, P, U, N, min: [0, 0, 0], dims: [1, 1, 1], cell, start: new Uint32Array(2), items: new Uint32Array(0) };
  const dims = [0, 1, 2].map(i => Math.max(1, Math.ceil((max[i] - min[i]) / cell) + 1));
  const cellOf = (value, i) => Math.min(dims[i] - 1, Math.max(0, Math.floor((value - min[i]) / cell)));
  // Counting pass, then fill (CSR).
  const cells = dims[0] * dims[1] * dims[2];
  const start = new Uint32Array(cells + 1);
  const range = new Int32Array(count * 6);
  for (let k = 0; k < count; k++) {
    const o = k * 9;
    for (let i = 0; i < 3; i++) {
      range[k * 6 + i] = cellOf(Math.min(P[o + i], P[o + 3 + i], P[o + 6 + i]), i);
      range[k * 6 + 3 + i] = cellOf(Math.max(P[o + i], P[o + 3 + i], P[o + 6 + i]), i);
    }
    for (let z = range[k * 6 + 2]; z <= range[k * 6 + 5]; z++) for (let y = range[k * 6 + 1]; y <= range[k * 6 + 4]; y++)
      for (let x = range[k * 6]; x <= range[k * 6 + 3]; x++) start[(z * dims[1] + y) * dims[0] + x + 1]++;
  }
  for (let c = 0; c < cells; c++) start[c + 1] += start[c];
  const items = new Uint32Array(start[cells]);
  const fill = start.slice(0, cells);
  for (let k = 0; k < count; k++) {
    for (let z = range[k * 6 + 2]; z <= range[k * 6 + 5]; z++) for (let y = range[k * 6 + 1]; y <= range[k * 6 + 4]; y++)
      for (let x = range[k * 6]; x <= range[k * 6 + 3]; x++) items[fill[(z * dims[1] + y) * dims[0] + x]++] = k;
  }
  return { count, P, U, N, min, dims, cell, start, items, stamp: new Uint32Array(count), serial: 0 };
}

// Triangles whose cells overlap the box [lo, hi] (model frame). Each triangle once.
function query(index, lo, hi, out) {
  out.length = 0;
  if (!index.count) return out;
  const { min, dims, cell, start, items, stamp } = index;
  const serial = ++index.serial;
  const c0 = [0, 1, 2].map(i => Math.min(dims[i] - 1, Math.max(0, Math.floor((lo[i] - min[i]) / cell))));
  const c1 = [0, 1, 2].map(i => Math.min(dims[i] - 1, Math.max(0, Math.floor((hi[i] - min[i]) / cell))));
  for (let z = c0[2]; z <= c1[2]; z++) for (let y = c0[1]; y <= c1[1]; y++) for (let x = c0[0]; x <= c1[0]; x++) {
    const c = (z * dims[1] + y) * dims[0] + x;
    for (let k = start[c]; k < start[c + 1]; k++) {
      const tri = items[k];
      if (stamp[tri] === serial) continue;
      stamp[tri] = serial;
      out.push(tri);
    }
  }
  return out;
}

// ---- field ----------------------------------------------------------------------------------------------------------------------
export function createField(size) {
  const field = { size, data: new Uint8Array(size * size * 4) };
  clearField(field);
  return field;
}
export function clearField(field) {
  const { data } = field;
  for (let i = 0; i < data.length; i += 4) { data[i] = 0; data[i + 1] = 0; data[i + 2] = FIELD_NEUTRAL; data[i + 3] = FIELD_NEUTRAL; }
  field.dirty = null;
}
// The texel rectangle changed since the last upload (x0, y0, x1, y1), for partial uploads.
function touch(field, x, y) {
  const d = field.dirty ??= [x, y, x, y];
  if (x < d[0]) d[0] = x; if (y < d[1]) d[1] = y; if (x > d[2]) d[2] = x; if (y > d[3]) d[3] = y;
}

// Keep the stronger of what the texel holds and the new (scuff, gouge) pair, with the direction of whichever wins (A3e's rule:
// painting a stroke twice changes nothing; strokes accumulate through their strength).
function put(field, x, y, scuff, gouge, du, dv, coherence) {
  const { data, size } = field;
  const at = (y * size + x) * 4;
  const r = Math.round(255 * Math.min(1, scuff)), g = Math.round(255 * Math.min(1, gouge));
  if (r <= data[at] && g <= data[at + 1]) return;
  touch(field, x, y);
  const old = Math.max(data[at], data[at + 1]);
  if (r > data[at]) data[at] = r;
  if (g > data[at + 1]) data[at + 1] = g;
  if (Math.max(r, g) < old) return;
  const c = du * du - dv * dv, s = 2 * du * dv;
  data[at + 2] = Math.round(255 * (c * coherence * 0.5 + 0.5));
  data[at + 3] = Math.round(255 * (s * coherence * 0.5 + 0.5));
}

// ---- brushes in the stroke's surface frame (metres) -------------------------------------------------------------------------------
// A scrape: a contact band along d with a ragged, wandering edge and tapered ends (A3e's band, in metres instead of tile texels).
function scrapeBrush(stroke, length) {
  const { seed, w, s } = stroke;
  const half = Math.max(0.018, w * 1.6);
  const taper = 0.12, cell = 0.3, step = 0.01;
  const count = Math.ceil((length + taper * 2) / step) + 2;
  const centre = new Float32Array(count), height = new Float32Array(count), weight = new Float32Array(count);
  for (let i = 0; i < count; i++) {
    const along = i * step - taper;
    centre[i] = (noise1(seed ^ 0x3c1, along / (cell * 1.7)) - 0.5) * half * 0.5;
    height[i] = Math.max(0.012, half * (0.6 + 0.55 * noise1(seed ^ 0x9e7, along / cell)));
    weight[i] = (0.7 + 0.3 * noise1(seed ^ 0x51ed, along / (cell * 0.6)))
      * smooth(-taper, taper * 0.6, along) * smooth(length + taper, length - taper * 0.6, along);
  }
  const gouge = Math.max(0, s - 0.55) * 1.1;
  return {
    reach: half * 1.6 + taper,
    radius: Math.max(half * 1.7, 0.05),
    eval(x, y, out) {
      const f = (x + taper) / step;
      if (f < 0 || f > count - 2) return false;
      const i = f | 0, u = f - i;
      const wgt = weight[i] + (weight[i + 1] - weight[i]) * u;
      if (wgt <= 0) return false;
      const across = y - (centre[i] + (centre[i + 1] - centre[i]) * u);
      const off = Math.abs(across) / (height[i] + (height[i + 1] - height[i]) * u);
      if (off >= 1) return false;
      out.scuff = s * smooth(1, 0.3, off) * wgt;
      out.gouge = gouge * smooth(0.65, 0.05, off) * wgt;
      out.angle = 0;
      out.coherence = 1;
      return true;
    },
  };
}

// An impact: lumpy patches of scuff with gouges at their centres (A3e's patch), the lines along the slide when the bodies slid.
const LUMP_STEPS = 64;
function lumpTable(seed, r) {
  const lumps = new Float32Array(LUMP_STEPS + 1);
  for (let i = 0; i <= LUMP_STEPS; i++) {
    const turn = i / LUMP_STEPS;
    lumps[i] = r * (0.65 + 0.5 * (noise1(seed ^ 0x1f, turn * 7) * (1 - turn) + noise1(seed ^ 0x1f, turn * 7 - 7) * turn));
  }
  return lumps;
}
function patchBrush(cx, cy, radius, { strength, gouge, seed, angle, coherence }) {
  const r = Math.max(0.015, radius), lumps = lumpTable(seed, r);
  return { cx, cy, r, eval(x, y, out) {
    const rx = x - cx, ry = y - cy, distance = Math.hypot(rx, ry);
    if (distance >= r * 1.15) return false;
    const f = (Math.atan2(ry, rx) / (Math.PI * 2) + 0.5) * LUMP_STEPS, i = Math.min(LUMP_STEPS - 1, f | 0), t = f - i;
    const off = distance / (lumps[i] + (lumps[i + 1] - lumps[i]) * t);
    if (off >= 1) return false;
    out.scuff = strength * smooth(1, 0.35, off);
    out.gouge = gouge * smooth(0.7, 0.1, off);
    out.angle = angle;
    out.coherence = coherence;
    return true;
  } };
}
function impactBrush(stroke, slid) {
  const { seed, w, s, k } = stroke;
  const course = slid ? 0 : hash01(seed, 1) * Math.PI;
  if (k === STROKE_KINDS.scuff) {
    const patch = patchBrush(0, 0, w * 0.7, { strength: s * 0.8, gouge: s * 0.15, seed, angle: course, coherence: slid ? 0.7 : 0.4 });
    return { reach: patch.r * 1.2, radius: patch.r * 1.2, eval: patch.eval };
  }
  const patches = [];
  const lumps = 2 + (seed % 2);
  for (let i = 0; i < lumps; i++) {
    const around = hash01(seed, i, 35) * Math.PI * 2, spread = w * 0.3 * Math.sqrt(hash01(seed, i, 34));
    const angle = slid ? (hash01(seed, i, 31) - 0.5) * 0.5 : hash01(seed, i, 31) * Math.PI;
    patches.push(patchBrush(Math.cos(around) * spread, Math.sin(around) * spread, w * (0.35 + hash01(seed, i, 33) * 0.2),
      { strength: s * 0.8, gouge: s * (0.45 + hash01(seed, i, 36) * 0.4), seed: seed + i * 29, angle, coherence: slid ? 0.65 : 0.35 }));
  }
  const best = { scuff: 0, gouge: 0, angle: 0, coherence: 0 }, one = { scuff: 0, gouge: 0, angle: 0, coherence: 0 };
  return { reach: w * 1.1, radius: w * 1.1, eval(x, y, out) {
    let hit = false;
    best.scuff = best.gouge = 0;
    for (const patch of patches) {
      if (!patch.eval(x, y, one)) continue;
      if (!hit || Math.max(one.scuff, one.gouge) > Math.max(best.scuff, best.gouge)) Object.assign(best, one);
      else { best.scuff = Math.max(best.scuff, one.scuff); best.gouge = Math.max(best.gouge, one.gouge); }
      hit = true;
    }
    if (hit) Object.assign(out, best);
    return hit;
  } };
}

// ---- painting -------------------------------------------------------------------------------------------------------------------
const dot3 = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const norm3 = v => { const l = Math.hypot(v[0], v[1], v[2]); return l > 1e-9 ? [v[0] / l, v[1] / l, v[2] / l] : null; };
const cross3 = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

// The stroke's frame on the surface: n out of the paint, d along the slide (a scrape's a -> b, an impact's slide), t = n x d.
export function strokeFrame(stroke) {
  const n = norm3(stroke.n) ?? [0, 1, 0];
  const ab = [stroke.b[0] - stroke.a[0], stroke.b[1] - stroke.a[1], stroke.b[2] - stroke.a[2]];
  const along = dot3(ab, n);
  let d = norm3([ab[0] - n[0] * along, ab[1] - n[1] * along, ab[2] - n[2] * along]);
  const length = d ? Math.hypot(ab[0] - n[0] * along, ab[1] - n[1] * along, ab[2] - n[2] * along) : 0;
  const slid = Boolean(d) && length > 0.25 * IMPACT_SLIDE_M;
  if (!d) {
    // No slide: any tangent (a scuff or gash then scatters its lines every way).
    const helper = Math.abs(n[1]) < 0.9 ? [0, 1, 0] : [1, 0, 0];
    d = norm3(cross3(helper, n));
  }
  return { n, d, t: cross3(n, d), length, slid };
}

// How deep behind the contact plane a texel may sit and still take the mark: a light rub reaches the high points only, a hard
// grind the gentle hollows. Impacts reach further (the struck metal was pushed in by the crash).
export const strokeReach = stroke => stroke.k === STROKE_KINDS.scrape ? 0.015 + 0.06 * stroke.s : 0.05 + 0.1 * stroke.s;
const FACING_MIN = 0.2;
const BIN_M = 0.25;          // the contact plane is found per quarter metre along a stroke
const SLAB_M = 0.35;         // how far in front of and behind the stroke's own point the surface may lie
const found = [];
const sample = { scuff: 0, gouge: 0, angle: 0, coherence: 0 };

// Clip a convex polygon of [x, y, h, l0, l1, l2] vertices to x >= lo (sign 1) or x <= lo (sign -1) on coordinate `axis`.
function clip(poly, axis, lo, sign) {
  const out = [];
  for (let i = 0; i < poly.length; i++) {
    const p = poly[i], q = poly[(i + 1) % poly.length];
    const dp = (p[axis] - lo) * sign, dq = (q[axis] - lo) * sign;
    if (dp >= 0) out.push(p);
    if ((dp >= 0) !== (dq >= 0)) {
      const f = dp / (dp - dq);
      out.push(p.map((value, k) => value + (q[k] - value) * f));
    }
  }
  return out;
}
const clipRect = (poly, x0, x1, y0, y1) => {
  let out = clip(poly, 0, x0, 1);
  if (out.length) out = clip(out, 0, x1, -1);
  if (out.length) out = clip(out, 1, y0, 1);
  if (out.length) out = clip(out, 1, y1, -1);
  return out;
};

// Paint one stroke into `field` against the model's `index`. Returns the number of texels written.
export function paintStroke(field, index, stroke) {
  const frame = strokeFrame(stroke);
  const { n, d, t, length } = frame;
  const brush = stroke.k === STROKE_KINDS.scrape ? scrapeBrush(stroke, length) : impactBrush(stroke, frame.slid);
  const a = stroke.a;
  // The footprint in the stroke's frame: x along d, y along t.
  const fx0 = -brush.reach, fx1 = length + brush.reach, fy = brush.radius + 0.02;
  const reach = strokeReach(stroke);
  // Triangles in the oriented box round the footprint.
  const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
  for (let corner = 0; corner < 8; corner++) {
    const x = corner & 1 ? fx1 : fx0, y = corner & 2 ? fy : -fy, h = corner & 4 ? SLAB_M : -SLAB_M - reach;
    for (let i = 0; i < 3; i++) {
      const value = a[i] + d[i] * x + t[i] * y + n[i] * h;
      if (value < lo[i]) lo[i] = value;
      if (value > hi[i]) hi[i] = value;
    }
  }
  const { P, U, N } = index;
  // Facing triangles clipped to the footprint (projected along n), and the contact plane per bin along the stroke: the outermost
  // surface there. A wall rubbing along a flank marks the wheel-arch lip and the door's crease, not the hollow between them.
  const bins = Math.max(1, Math.ceil((fx1 - fx0) / BIN_M));
  const top = new Float64Array(bins).fill(-Infinity);
  found.length = 0;
  for (const tri of query(index, lo, hi, [])) {
    if (N[tri * 3] * n[0] + N[tri * 3 + 1] * n[1] + N[tri * 3 + 2] * n[2] < FACING_MIN) continue;
    const poly = [];
    for (let c = 0; c < 3; c++) {
      const o = tri * 9 + c * 3;
      const rx = P[o] - a[0], ry = P[o + 1] - a[1], rz = P[o + 2] - a[2];
      poly.push([rx * d[0] + ry * d[1] + rz * d[2], rx * t[0] + ry * t[1] + rz * t[2], rx * n[0] + ry * n[1] + rz * n[2],
        c === 0 ? 1 : 0, c === 1 ? 1 : 0, c === 2 ? 1 : 0]);
    }
    const inside = clipRect(poly, fx0, fx1, -fy, fy);
    if (inside.length < 3) continue;
    let minX = Infinity, maxX = -Infinity;
    for (const p of inside) { if (p[0] < minX) minX = p[0]; if (p[0] > maxX) maxX = p[0]; }
    const b0 = Math.max(0, Math.floor((minX - fx0) / BIN_M)), b1 = Math.min(bins - 1, Math.floor((maxX - fx0) / BIN_M));
    for (let b = b0; b <= b1; b++) {
      const part = b0 === b1 ? inside : clipRect(inside, fx0 + b * BIN_M, fx0 + (b + 1) * BIN_M, -fy, fy);
      for (const p of part) if (p[2] > top[b]) top[b] = p[2];
    }
    found.push(tri, inside);
  }
  if (!found.length) return 0;
  // The contact height at x along the stroke, linear between bin centres.
  const topAt = x => {
    const f = Math.min(bins - 1, Math.max(0, (x - fx0) / BIN_M - 0.5)), i = Math.floor(f), j = Math.min(bins - 1, i + 1);
    const u = f - i;
    if (top[i] === -Infinity) return top[j];
    if (top[j] === -Infinity) return top[i];
    return top[i] + (top[j] - top[i]) * u;
  };
  const size = field.size;
  let written = 0;
  for (let k = 0; k < found.length; k += 2) {
    const tri = found[k], inside = found[k + 1];
    let highest = -Infinity;
    for (const p of inside) highest = Math.max(highest, p[2] - topAt(p[0]));
    if (highest < -reach) continue;
    const o = tri * 9, q = tri * 6;
    // UV direction of a surface direction on this triangle: dir = alpha e1 + beta e2 -> uv = alpha f1 + beta f2.
    const e1 = [P[o + 3] - P[o], P[o + 4] - P[o + 1], P[o + 5] - P[o + 2]], e2 = [P[o + 6] - P[o], P[o + 7] - P[o + 1], P[o + 8] - P[o + 2]];
    const f1 = [U[q + 2] - U[q], U[q + 3] - U[q + 1]], f2 = [U[q + 4] - U[q], U[q + 5] - U[q + 1]];
    const g11 = dot3(e1, e1), g12 = dot3(e1, e2), g22 = dot3(e2, e2), det3 = g11 * g22 - g12 * g12;
    if (!(Math.abs(det3) > 1e-14)) continue;
    const toUV = dir => {
      const b1 = dot3(dir, e1), b2 = dot3(dir, e2);
      const alpha = (b1 * g22 - b2 * g12) / det3, beta = (b2 * g11 - b1 * g12) / det3;
      const u = alpha * f1[0] + beta * f2[0], v = alpha * f1[1] + beta * f2[1];
      const l = Math.hypot(u, v) || 1;
      return [u / l, v / l];
    };
    // Rasterise the part of the triangle inside the footprint, in field texels, one texel wider all round so bilinear lookups at
    // chart edges see paint.
    const X0 = U[q] * size - 0.5, Y0 = U[q + 1] * size - 0.5, X1 = U[q + 2] * size - 0.5, Y1 = U[q + 3] * size - 0.5;
    const X2 = U[q + 4] * size - 0.5, Y2 = U[q + 5] * size - 0.5;
    const det = (X1 - X0) * (Y2 - Y0) - (X2 - X0) * (Y1 - Y0);
    if (Math.abs(det) < 1e-9) continue;
    let minU = Infinity, maxU = -Infinity, minV = Infinity, maxV = -Infinity;
    for (const p of inside) {
      const u = X0 * p[3] + X1 * p[4] + X2 * p[5], v = Y0 * p[3] + Y1 * p[4] + Y2 * p[5];
      if (u < minU) minU = u; if (u > maxU) maxU = u; if (v < minV) minV = v; if (v > maxV) maxV = v;
    }
    const x0 = Math.max(0, Math.floor(minU) - 1), x1 = Math.min(size - 1, Math.ceil(maxU) + 1);
    const y0 = Math.max(0, Math.floor(minV) - 1), y1 = Math.min(size - 1, Math.ceil(maxV) + 1);
    // One texel outside an edge, in barycentric units of that edge.
    const slack0 = Math.hypot(X2 - X1, Y2 - Y1) / Math.abs(det), slack1 = Math.hypot(X2 - X0, Y2 - Y0) / Math.abs(det);
    const slack2 = Math.hypot(X1 - X0, Y1 - Y0) / Math.abs(det);
    let cachedAngle = NaN, du = 1, dv = 0;
    for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
      let l1 = ((x - X0) * (Y2 - Y0) - (X2 - X0) * (y - Y0)) / det;
      let l2 = ((X1 - X0) * (y - Y0) - (x - X0) * (Y1 - Y0)) / det;
      let l0 = 1 - l1 - l2;
      if (l0 < -slack0 || l1 < -slack1 || l2 < -slack2) continue;
      l0 = Math.max(0, l0); l1 = Math.max(0, l1); l2 = Math.max(0, l2);
      const total = l0 + l1 + l2;
      l0 /= total; l1 /= total; l2 /= total;
      const px = P[o] * l0 + P[o + 3] * l1 + P[o + 6] * l2 - a[0];
      const py = P[o + 1] * l0 + P[o + 4] * l1 + P[o + 7] * l2 - a[1];
      const pz = P[o + 2] * l0 + P[o + 5] * l1 + P[o + 8] * l2 - a[2];
      const sx = px * d[0] + py * d[1] + pz * d[2], sy = px * t[0] + py * t[1] + pz * t[2];
      const below = topAt(sx) - (px * n[0] + py * n[1] + pz * n[2]);
      if (below > reach || !brush.eval(sx, sy, sample)) continue;
      // Proud surfaces take the full mark; it fades into the hollow over the reach.
      const proud = smooth(reach, reach * 0.4, below);
      if (sample.angle !== cachedAngle) {
        cachedAngle = sample.angle;
        const c = Math.cos(sample.angle), s = Math.sin(sample.angle);
        [du, dv] = toUV([d[0] * c + t[0] * s, d[1] * c + t[1] * s, d[2] * c + t[2] * s]);
      }
      put(field, x, y, sample.scuff * proud, sample.gouge * proud, du, dv, sample.coherence);
      written++;
    }
  }
  return written;
}

export function paintStrokes(field, index, strokes) {
  let written = 0;
  for (const stroke of strokes) written += paintStroke(field, index, stroke);
  return written;
}

// Texels whose scuff or gouge is over a quarter (tests and probes).
export function markedTexels(field) {
  let count = 0;
  const { data } = field;
  for (let i = 0; i < data.length; i += 4) if (data[i] > 64 || data[i + 1] > 64) count++;
  return count;
}
