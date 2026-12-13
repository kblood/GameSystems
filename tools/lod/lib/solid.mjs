// A model as a solid: what the outside cameras cannot see through, on a grid. Panels, trims, glass and lamps of a car are
// separate sheets with gaps between them; as a solid they are one closed body, which gives two things the sheets cannot:
//   liner    a dark closed skin a few centimetres under the surface, so a gap between two panels shows a dark shut line and
//            never the far side of the street
//   wrap     the surface itself as one closed mesh (dual contouring: every grid edge that leaves the solid takes its point and
//            normal from the model's own triangle), for far levels, where collapsing 70,000 triangles of separate sheets to a
//            thousand tears them apart
import { bounds as boundsOf, direction, frame, rasterize } from './coverage.mjs';
import { dot, normalize } from './math.mjs';

/** The ring of outside directions everything here looks from: `azimuths` steps round the model at each elevation, and the top. */
export const outside = ({ azimuths, elevations }) => [...elevations.flatMap(e => Array.from({ length: azimuths }, (_, i) => direction((i + 0.5) * (360 / azimuths), e))), direction(0, 89.9)];

/** The depth and id buffers from every outside direction: [{ frame, depth, triangle }]. */
export function look(tris, { azimuths, elevations, metresPerPixel }) {
  const box = boundsOf(tris);
  return outside({ azimuths, elevations }).map(dir => { const f = frame(box, dir, metresPerPixel); return { frame: f, ...rasterize(tris, f, { sides: 'both' }) }; });
}

const pixel = (f, x, y, z) => [Math.floor((x * f.right[0] + y * f.right[1] + z * f.right[2] - f.originX) / f.metresPerPixel), Math.floor((f.originY - (x * f.up[0] + y * f.up[1] + z * f.up[2])) / f.metresPerPixel)];

/**
 * Which grid points are inside. A point is outside when some camera sees past it with `closeM` of clear view all round the line
 * of sight, so gaps narrower than twice that are closed. Returns { inside, size, origin, cellM } with a free border.
 */
export function solidGrid(box, views, { cellM, closeM }) {
  const size = [0, 1, 2].map(k => Math.ceil((box.max[k] - box.min[k]) / cellM) + 4);
  const origin = [0, 1, 2].map(k => (box.min[k] + box.max[k]) / 2 - ((size[k] - 1) * cellM) / 2);
  const inside = new Uint8Array(size[0] * size[1] * size[2]).fill(1);
  for (const v of views) {
    const f = v.frame, r = Math.max(1, Math.round(closeM / f.metresPerPixel)), q = Math.round(r * 0.7);
    const ring = [[0, 0], [r, 0], [-r, 0], [0, r], [0, -r], [q, q], [-q, q], [q, -q], [-q, -q]];
    for (let z = 0, i = 0; z < size[2]; z++) for (let y = 0; y < size[1]; y++) for (let x = 0; x < size[0]; x++, i++) {
      if (!inside[i]) continue;
      const wx = origin[0] + x * cellM, wy = origin[1] + y * cellM, wz = origin[2] + z * cellM;
      const [px, py] = pixel(f, wx, wy, wz), d = wx * f.back[0] + wy * f.back[1] + wz * f.back[2] - 0.002;
      let clear = true;
      for (const [dx, dy] of ring) {
        const X = px + dx, Y = py + dy;
        if (X >= 0 && Y >= 0 && X < f.width && Y < f.height && v.depth[Y * f.width + X] >= d) { clear = false; break; }
      }
      if (clear) inside[i] = 0;
    }
  }
  return { inside, size, origin, cellM };
}

/**
 * The grid without what a contour cannot use: pits and pores (a point with `pit` of its 6 neighbours inside becomes inside),
 * spikes (one with a single inside neighbour goes), and then every place where two solid corners touch only across a diagonal
 * is filled, so the contour is a proper surface: each edge has exactly two faces.
 */
export function settle(grid, { rounds = 3, pit = 4 } = {}) {
  const [nx, ny, nz] = grid.size, g = grid.inside.slice(), sy = nx, sz = nx * ny, six = [1, -1, sy, -sy, sz, -sz];
  const each = visit => { for (let z = 1; z < nz - 1; z++) for (let y = 1; y < ny - 1; y++) for (let x = 1; x < nx - 1; x++) visit((z * ny + y) * nx + x); };
  for (let r = 0; r < rounds; r++) {
    const before = g.slice();
    each(i => { let n = 0; for (const d of six) n += before[i + d]; if (!before[i] && n >= pit) g[i] = 1; else if (before[i] && n <= 1) g[i] = 0; });
  }
  for (let changed = 1, guard = 0; changed && guard < 40; guard++) {
    changed = 0;
    each(i => {
      for (const [a, b] of [[1, sy], [1, sz], [sy, sz]]) {
        const p = g[i], q = g[i + a], r = g[i + b], s = g[i + a + b];
        if (p === s && q === r && p !== q) { if (p) g[i + a] = 1; else g[i] = 1; changed++; }
      }
      for (const d of [1 + sy + sz, 1 + sy - sz, 1 - sy + sz, 1 - sy - sz]) { // two corners that share nothing but the middle of their cube
        const j = i + d, parts = d === 1 + sy + sz ? [1, sy, sz] : d === 1 + sy - sz ? [1, sy, -sz] : d === 1 - sy + sz ? [1, -sy, sz] : [1, -sy, -sz];
        const mid = [parts[0], parts[1], parts[2], parts[0] + parts[1], parts[0] + parts[2], parts[1] + parts[2]].map(o => g[i + o]);
        if (g[i] && g[j] && !mid.some(Boolean)) { g[i + parts[0]] = 1; g[i + parts[0] + parts[1]] = 1; changed++; } else if (!g[i] && !g[j] && mid.every(Boolean)) { g[i] = 1; changed++; }
      }
    });
  }
  return { ...grid, inside: g };
}

/** The grid with everything nearer than `steps` cells to the outside taken away (6-neighbour steps and the diagonals between). */
export function erode(grid, steps) {
  const [nx, ny, nz] = grid.size;
  let now = grid.inside;
  for (let s = 0; s < steps; s++) {
    const next = new Uint8Array(now.length);
    for (let z = 1; z < nz - 1; z++) for (let y = 1; y < ny - 1; y++) for (let x = 1; x < nx - 1; x++) {
      const i = (z * ny + y) * nx + x;
      if (!now[i]) continue;
      let all = true;
      for (let dz = -1; dz <= 1 && all; dz++) for (let dy = -1; dy <= 1 && all; dy++) for (let dx = -1; dx <= 1; dx++) if (!now[i + (dz * ny + dy) * nx + dx]) { all = false; break; }
      if (all) next[i] = 1;
    }
    now = next;
  }
  return { ...grid, inside: now };
}

/** Where the triangles cross the grid lines of each axis, keyed by the edge (grid point below the crossing): { at, n }. */
function crossings(tris, grid) {
  const { size, origin, cellM } = grid, p = tris.positions;
  return [0, 1, 2].map(axis => {
    const u = (axis + 1) % 3, v = (axis + 2) % 3, hits = new Map();
    const stride = [1, size[0], size[0] * size[1]];
    for (let o = 0; o < p.length; o += 9) {
      const A = [p[o], p[o + 1], p[o + 2]], B = [p[o + 3], p[o + 4], p[o + 5]], C = [p[o + 6], p[o + 7], p[o + 8]];
      const n = [(B[1] - A[1]) * (C[2] - A[2]) - (B[2] - A[2]) * (C[1] - A[1]), (B[2] - A[2]) * (C[0] - A[0]) - (B[0] - A[0]) * (C[2] - A[2]), (B[0] - A[0]) * (C[1] - A[1]) - (B[1] - A[1]) * (C[0] - A[0])];
      if (Math.abs(n[axis]) < 1e-14) continue;
      const lo = k => Math.max(0, Math.ceil((Math.min(A[k], B[k], C[k]) - origin[k]) / cellM)), hi = k => Math.min(size[k] - 1, Math.floor((Math.max(A[k], B[k], C[k]) - origin[k]) / cellM));
      for (let iv = lo(v); iv <= hi(v); iv++) for (let iu = lo(u); iu <= hi(u); iu++) {
        const pu = origin[u] + iu * cellM, pv = origin[v] + iv * cellM;
        const e = (P, Q) => (Q[u] - P[u]) * (pv - P[v]) - (Q[v] - P[v]) * (pu - P[u]);
        const a = e(B, C), b = e(C, A), c = e(A, B);
        if (!((a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0)) || a + b + c === 0) continue;
        const s = a + b + c, x = (a * A[axis] + b * B[axis] + c * C[axis]) / s, k = Math.floor((x - origin[axis]) / cellM);
        if (k < 0 || k >= size[axis] - 1) continue;
        const key = iu * stride[u] + iv * stride[v] + k * stride[axis];
        if (!hits.has(key)) hits.set(key, []);
        hits.get(key).push({ x, n: normalize(n) });
      }
    }
    return { hits, stride: stride[axis] };
  });
}

/**
 * Dual contouring of the solid. With `tris` (wound outwards) each vertex sits where the model's own surfaces meet, so flat panels
 * come out flat and creases sharp; without, it is the grid's smoothed outline. Returns { positions, index } wound outwards.
 */
export function contour(grid, tris = null) {
  const { inside, size, origin, cellM } = grid, [nx, ny, nz] = size;
  const cut = tris ? crossings(tris, grid) : null, stride = [1, nx, nx * ny];
  const id = new Map(), positions = [], index = [];
  const point = i => [origin[0] + (i % nx) * cellM, origin[1] + (Math.floor(i / nx) % ny) * cellM, origin[2] + Math.floor(i / (nx * ny)) * cellM];
  const crossing = (axis, i, out) => { // the edge i .. i+stride; `out` = +1 when the far end is outside
    const p = point(i), mid = p[axis] + cellM / 2;
    let best = null;
    for (const k of [0, out, -out]) {
      for (const h of cut?.[axis].hits.get(i + k * stride[axis]) ?? []) {
        if (h.n[axis] * out <= 0.02) continue; // it faces the other way: an inner skin
        if (!best || (h.x - best.x) * out > 0) best = h;
      }
      if (best) break;
    }
    p[axis] = best ? best.x : mid;
    return { p, n: best?.n ?? null };
  };
  const vertex = c => { // the cell whose lowest corner is grid point c
    if (id.has(c)) return id.get(c);
    const found = [];
    for (let axis = 0; axis < 3; axis++) { const u = stride[(axis + 1) % 3], v = stride[(axis + 2) % 3];
      for (const e of [c, c + u, c + v, c + u + v]) if (inside[e] !== inside[e + stride[axis]]) found.push(crossing(axis, e, inside[e] ? 1 : -1)); }
    const mass = [0, 1, 2].map(k => found.reduce((s, f) => s + f.p[k], 0) / found.length), base = point(c);
    let x = mass;
    if (cut) {
      const l = 0.06, M = [l, 0, 0, l, 0, l], r = [0, 0, 0];
      for (const { p, n } of found) if (n) { const d = dot(n, [p[0] - mass[0], p[1] - mass[1], p[2] - mass[2]]); M[0] += n[0] * n[0]; M[1] += n[0] * n[1]; M[2] += n[0] * n[2]; M[3] += n[1] * n[1]; M[4] += n[1] * n[2]; M[5] += n[2] * n[2]; for (let k = 0; k < 3; k++) r[k] += n[k] * d; }
      const [a, b, d, e, f, g] = M, det = a * (e * g - f * f) - b * (b * g - f * d) + d * (b * f - e * d);
      const s = [(r[0] * (e * g - f * f) - b * (r[1] * g - f * r[2]) + d * (r[1] * f - e * r[2])) / det, (a * (r[1] * g - f * r[2]) - r[0] * (b * g - f * d) + d * (b * r[2] - r[1] * d)) / det, (a * (e * r[2] - r[1] * f) - b * (b * r[2] - r[1] * d) + r[0] * (b * f - e * d)) / det];
      x = mass.map((m, k) => Math.max(base[k] - cellM * 0.5, Math.min(base[k] + cellM * 1.5, m + s[k])));
    }
    const v = positions.length / 3;
    positions.push(...x); id.set(c, v);
    return v;
  };
  const at = v => [positions[v * 3], positions[v * 3 + 1], positions[v * 3 + 2]];
  const gap = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);
  for (let z = 1; z < nz - 1; z++) for (let y = 1; y < ny - 1; y++) for (let x = 1; x < nx - 1; x++) {
    const i = (z * ny + y) * nx + x;
    for (let axis = 0; axis < 3; axis++) {
      const j = i + stride[axis];
      if (inside[i] === inside[j]) continue;
      const u = stride[(axis + 1) % 3], v = stride[(axis + 2) % 3];
      const q = [vertex(i - u - v), vertex(i - v), vertex(i), vertex(i - u)];
      if (!inside[i]) q.reverse();
      const [a, b, c, d] = q.map(at);
      if (gap(a, c) <= gap(b, d)) index.push(q[0], q[1], q[2], q[0], q[2], q[3]); else index.push(q[0], q[1], q[3], q[1], q[2], q[3]);
    }
  }
  return { positions: Float32Array.from(positions), index: Uint32Array.from(index) };
}

/** A test for a flat face (three points): true while it runs inside the solid, every `stepM` of it. For `collapse`'s `allow`. */
export function staysInside(grid, stepM = 0.04) {
  const { inside, size, origin, cellM } = grid, [nx, ny] = size;
  const within = (x, y, z) => {
    const i = Math.floor((x - origin[0]) / cellM), j = Math.floor((y - origin[1]) / cellM), k = Math.floor((z - origin[2]) / cellM);
    if (i < 0 || j < 0 || k < 0 || i >= size[0] - 1 || j >= size[1] - 1 || k >= size[2] - 1) return false;
    const o = (k * ny + j) * nx + i, s = nx * ny;
    return Boolean(inside[o] && inside[o + 1] && inside[o + nx] && inside[o + nx + 1] && inside[o + s] && inside[o + s + 1] && inside[o + s + nx] && inside[o + s + nx + 1]);
  };
  return c => {
    const n = Math.max(1, Math.ceil(Math.max(Math.hypot(c[0] - c[3], c[1] - c[4], c[2] - c[5]), Math.hypot(c[3] - c[6], c[4] - c[7], c[5] - c[8]), Math.hypot(c[6] - c[0], c[7] - c[1], c[8] - c[2])) / stepM));
    for (let i = 0; i <= n; i++) for (let j = 0; i + j <= n; j++) { const u = i / n, v = j / n, w = 1 - u - v; if (!within(u * c[0] + v * c[3] + w * c[6], u * c[1] + v * c[4] + w * c[7], u * c[2] + v * c[5] + w * c[8])) return false; }
    return true;
  };
}

/**
 * The part each face of a wrap shows: read from the id buffer that looks at it most squarely and is not blocked there. `fallback` where no camera sees it (the underside). Triangles past the end of
 * `part` only block. The skin may lie `depthM` behind the model and `frontM` before it (where it closes a recess).
 */
export function labelFaces(mesh, views, part, { depthM = 0.05, frontM = depthM, fallback = 1 } = {}) {
  const out = new Uint8Array(mesh.index.length / 3);
  for (let t = 0; t < out.length; t++) {
    const [a, b, c] = [0, 1, 2].map(k => { const v = mesh.index[t * 3 + k] * 3; return [mesh.positions[v], mesh.positions[v + 1], mesh.positions[v + 2]]; });
    const m = [0, 1, 2].map(k => (a[k] + b[k] + c[k]) / 3);
    const n = normalize([(b[1] - a[1]) * (c[2] - a[2]) - (b[2] - a[2]) * (c[1] - a[1]), (b[2] - a[2]) * (c[0] - a[0]) - (b[0] - a[0]) * (c[2] - a[2]), (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])]);
    let best = 0.1, label = fallback;
    for (const v of views) {
      const f = v.frame, facing = dot(n, f.back);
      if (facing <= best) continue;
      const [x, y] = pixel(f, ...m);
      if (x < 1 || y < 1 || x >= f.width - 1 || y >= f.height - 1) continue;
      const d = dot(m, f.back), votes = new Map();
      for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) { const i = (y + dy) * f.width + x + dx; const t = Math.abs(v.triangle[i]) - 1; if (t >= 0 && t < part.length && v.depth[i] - d < depthM && d - v.depth[i] < frontM) { const id = part[t]; votes.set(id, (votes.get(id) ?? 0) + 1); } }
      if (!votes.size) continue;
      best = facing; label = [...votes].sort((p, q) => q[1] - p[1])[0][0];
    }
    out[t] = label;
  }
  return out;
}

/** Straightens the outlines between parts on a wrap (their steps are the grid's): each outline vertex moves between its two neighbours on the outline. */
export function straighten(mesh, facePart, rounds = 4) {
  const sides = new Map(), next = new Map();
  for (let t = 0; t < facePart.length; t++) for (let k = 0; k < 3; k++) { const a = mesh.index[t * 3 + k], b = mesh.index[t * 3 + (k + 1) % 3], key = a < b ? `${a},${b}` : `${b},${a}`; if (!sides.has(key)) sides.set(key, { a, b, parts: new Set() }); sides.get(key).parts.add(facePart[t]); }
  for (const { a, b, parts } of sides.values()) if (parts.size > 1) { for (const [p, q] of [[a, b], [b, a]]) { if (!next.has(p)) next.set(p, []); next.get(p).push(q); } }
  const p = Float32Array.from(mesh.positions);
  for (let r = 0; r < rounds; r++) {
    const before = Float32Array.from(p);
    for (const [v, list] of next) if (list.length === 2) for (let k = 0; k < 3; k++) p[v * 3 + k] = before[v * 3 + k] * 0.5 + (before[list[0] * 3 + k] + before[list[1] * 3 + k]) * 0.25;
  }
  return { ...mesh, positions: p };
}
