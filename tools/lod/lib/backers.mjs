// Backers: cheap dark boxes inside a level that close see-through gaps.
//
// A reduced level can show the background through a gap that LOD0 hides: a door shut line whose cabin (trim, B-pillar
// lining, seats) is dropped at that level, or panel returns the simplifier pulled back. A backer fills the space behind
// such a gap, so the eye meets something dark instead of the far side of the street.
//
// `{ "box": { min, max } }` places one box (model space). `{ "auto": true }` finds the gaps itself:
//   1. see-through pixels in the side view: inside LOD0's outline (eroded, so edge pixels do not count), not covered by
//      anything at this level (lib/silhouette.mjs seeThrough);
//   2. each gap's rectangle in the side plane, widened by `reach` along the forward axis (default 12 cm): the box's
//      faces sit just inside the panels, so a gap seen at 3/4 meets the box a few centimetres in;
//   3. that rectangle as a grid of cells (about 4 cm) on the model's mid-plane; a cell is kept only when rays from it hit
//      the level's own geometry sideways (a door, a tyre, a bumper side) and up or down (the roof, the floor, the hood):
//      it lies inside the shell, never beside or above the car;
//   4. kept cells joined into rectangles, each a box whose half width stops `margin` short of the nearest surface its
//      cells' side rays hit, so the box never pokes through a door or the body;
//   5. a cell whose box would show outside LOD0's outline in any review view (under the sills, between the tyres), or,
//      seen from above, in front of a surface the level shares with LOD0 (poking out through the cowl or the hood), is
//      left out before the cells are joined; so is a cell whose box would show through the level's glass (a dark slab behind
//      the windscreen where LOD0 shows the cabin), seen from any of the review and shading views but the top (front, rear,
//      both sides and all four 3/4 views, plus higher front and rear views) where LOD0 has nothing nearer than the box,
//      unless the backer sets `"throughGlass": true`;
//   6. a cell right behind a gap (its side-view footprint covers one) whose full-width box shows through glass is closed
//      with plugs instead: a short box 1 cm inside each side's shell (`reach` deep, then a half, a quarter, an eighth), kept
//      only where it does not show through glass either. Since 0.5.2 nothing a backer adds is visible through glass (0.5.1 let
//      such cells through whole, which left a full-width slab at roof height behind Linden's windscreen).
// The boxes take an existing dark material (`"@darkest"`, default) or a named one, and the vertex layout of that
// material's primitives, so a merge group at the same level can join them into a draw call that is there anyway.
import { drawnNodes, isEmissive } from './inspect.mjs';
import { locked } from './hints.mjs';
import { invert } from './math.mjs';
import { partsBounds, render, sceneParts } from './raster.mjs';
import { shadingViews } from './shading.mjs';
import { seeThrough } from './silhouette.mjs';

const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const luminance = c => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];

/** Möller-Trumbore against every triangle; nearest positive t (Infinity on a miss). */
function nearestHit(tris, origin, dir, maxT) {
  let best = maxT;
  for (let t = 0; t < tris.length; t += 9) {
    const e1x = tris[t + 3] - tris[t], e1y = tris[t + 4] - tris[t + 1], e1z = tris[t + 5] - tris[t + 2];
    const e2x = tris[t + 6] - tris[t], e2y = tris[t + 7] - tris[t + 1], e2z = tris[t + 8] - tris[t + 2];
    const px = dir[1] * e2z - dir[2] * e2y, py = dir[2] * e2x - dir[0] * e2z, pz = dir[0] * e2y - dir[1] * e2x;
    const det = e1x * px + e1y * py + e1z * pz;
    if (Math.abs(det) < 1e-12) continue;
    const inv = 1 / det;
    const sx = origin[0] - tris[t], sy = origin[1] - tris[t + 1], sz = origin[2] - tris[t + 2];
    const u = (sx * px + sy * py + sz * pz) * inv;
    if (u < 0 || u > 1) continue;
    const qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
    const v = (dir[0] * qx + dir[1] * qy + dir[2] * qz) * inv;
    if (v < 0 || u + v > 1) continue;
    const d = (e2x * qx + e2y * qy + e2z * qz) * inv;
    if (d > 1e-5 && d < best) best = d;
  }
  return best;
}

/** The triangles (flat, 9 floats each) whose bounds come within `pad` of the box [lo, hi] in model space. */
function trianglesNear(parts, lo, hi, pad) {
  const out = [];
  for (const part of parts) {
    const p = part.positions;
    for (let t = 0; t < p.length; t += 9) {
      let skip = false;
      for (let c = 0; c < 3 && !skip; c++) {
        const a = p[t + c], b = p[t + 3 + c], d = p[t + 6 + c];
        if (Math.max(a, b, d) < lo[c] - pad || Math.min(a, b, d) > hi[c] + pad) skip = true;
      }
      if (!skip) for (let k = 0; k < 9; k++) out.push(p[t + k]);
    }
  }
  return Float32Array.from(out);
}

/** The darkest opaque, non-emissive, unlocked material the level draws (null when there is none). */
function darkestMaterial(doc, settings, level) {
  let best = null, bestLum = Infinity;
  for (const node of drawnNodes(doc)) for (const prim of node.getMesh().listPrimitives()) {
    const m = prim.getMaterial();
    if (!m || m.getAlphaMode() === 'BLEND' || isEmissive(m) || locked(settings.lock.materials, m.getName(), level) || settings.merge.never(m.getName())) continue;
    const lum = luminance(m.getBaseColorFactor());
    if (lum < bestLum) { best = m; bestLum = lum; }
  }
  return best;
}

function resolveMaterial(doc, settings, level, spec) {
  const root = doc.getRoot();
  if (spec === '@darkest') return darkestMaterial(doc, settings, level);
  if (typeof spec === 'string') return root.listMaterials().find(m => m.getName() === spec) ?? null;
  const existing = root.listMaterials().find(m => m.getName() === spec.name);
  if (existing) return existing;
  const m = doc.createMaterial(spec.name).setBaseColorFactor(spec.baseColorFactor ?? [0.02, 0.02, 0.02, 1])
    .setMetallicFactor(spec.metallicFactor ?? 0).setRoughnessFactor(spec.roughnessFactor ?? 1);
  if (spec.alphaMode) m.setAlphaMode(spec.alphaMode);
  return m;
}

/** `mask` grown by one pixel (8-neighbourhood). */
function dilate(mask, size) {
  const out = new Uint8Array(mask.length);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    if (!mask[y * size + x]) continue;
    for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
      const xx = x + dx, yy = y + dy;
      if (xx >= 0 && yy >= 0 && xx < size && yy < size) out[yy * size + xx] = 1;
    }
  }
  return out;
}

/**
 * The pixels a closed box (8 corners) covers through an orthographic view at size x size, with the nearest depth of the box
 * there (larger = nearer): { x0, y0, w, h, depth } over the box's screen rectangle only (-Infinity = not covered).
 */
function rasterBox(corners, view, size) {
  const k = size / (2 * view.halfSize), { center, right, up, back } = view;
  const pr = corners.map(p => {
    const x = p[0] - center[0], y = p[1] - center[1], z = p[2] - center[2];
    return [(x * right[0] + y * right[1] + z * right[2]) * k + size / 2, size / 2 - (x * up[0] + y * up[1] + z * up[2]) * k, x * back[0] + y * back[1] + z * back[2]];
  });
  const x0 = Math.max(0, Math.floor(Math.min(...pr.map(q => q[0])))), x1 = Math.min(size - 1, Math.ceil(Math.max(...pr.map(q => q[0]))));
  const y0 = Math.max(0, Math.floor(Math.min(...pr.map(q => q[1])))), y1 = Math.min(size - 1, Math.ceil(Math.max(...pr.map(q => q[1]))));
  const w = Math.max(0, x1 - x0 + 1), h = Math.max(0, y1 - y0 + 1), depth = new Float32Array(w * h).fill(-Infinity);
  for (const face of BOX_FACES) for (const [i, j, l] of [[face[0], face[1], face[2]], [face[0], face[2], face[3]]]) {
    const a = pr[i], b = pr[j], c = pr[l];
    const area = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
    if (!area) continue;
    const minX = Math.max(x0, Math.floor(Math.min(a[0], b[0], c[0]))), maxX = Math.min(x1, Math.ceil(Math.max(a[0], b[0], c[0])));
    const minY = Math.max(y0, Math.floor(Math.min(a[1], b[1], c[1]))), maxY = Math.min(y1, Math.ceil(Math.max(a[1], b[1], c[1])));
    for (let y = minY; y <= maxY; y++) for (let x = minX; x <= maxX; x++) {
      const px = x + 0.5, py = y + 0.5;
      const w0 = ((b[0] - px) * (c[1] - py) - (b[1] - py) * (c[0] - px)) / area, w1 = ((c[0] - px) * (a[1] - py) - (c[1] - py) * (a[0] - px)) / area;
      if (w0 < 0 || w1 < 0 || w0 + w1 > 1) continue;
      const z = w0 * a[2] + w1 * b[2] + (1 - w0 - w1) * c[2], o = (y - y0) * w + (x - x0);
      if (z > depth[o]) depth[o] = z;
    }
  }
  return { x0, y0, w, h, depth };
}

/** Greedy rectangles over a boolean grid (rows x cols): [{ r0, r1, c0, c1 }] inclusive. */
export function gridRectangles(grid, rows, cols) {
  const used = new Uint8Array(rows * cols), out = [];
  for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
    if (!grid[r * cols + c] || used[r * cols + c]) continue;
    let c1 = c;
    while (c1 + 1 < cols && grid[r * cols + c1 + 1] && !used[r * cols + c1 + 1]) c1++;
    let r1 = r;
    for (;;) {
      if (r1 + 1 >= rows) break;
      let full = true;
      for (let k = c; k <= c1; k++) if (!grid[(r1 + 1) * cols + k] || used[(r1 + 1) * cols + k]) { full = false; break; }
      if (!full) break;
      r1++;
    }
    for (let rr = r; rr <= r1; rr++) for (let k = c; k <= c1; k++) used[rr * cols + k] = 1;
    out.push({ r0: r, r1, c0: c, c1 });
  }
  return out;
}

/** Box corners in model space for centre `o`, axes (right, up, back) and half sizes. */
function boxCorners(o, axes, half) {
  const corners = [];
  for (const sz of [-1, 1]) for (const sy of [-1, 1]) for (const sx of [-1, 1]) {
    corners.push([0, 1, 2].map(c => o[c] + axes[0][c] * half[0] * sx + axes[1][c] * half[1] * sy + axes[2][c] * half[2] * sz));
  }
  return corners;
}

/** Append one box (8 corners, model space) to `geo` as 6 flat faces, outward winding. */
const BOX_FACES = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]];
function pushBox(geo, corners, center) {
  for (const face of BOX_FACES) {
    const q = face.map(i => corners[i]);
    const e1 = [0, 1, 2].map(c => q[1][c] - q[0][c]), e2 = [0, 1, 2].map(c => q[2][c] - q[0][c]);
    let n = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]];
    const mid = [0, 1, 2].map(c => (q[0][c] + q[2][c]) / 2 - center[c]);
    let order = [0, 1, 2, 0, 2, 3];
    if (dot(n, mid) < 0) { n = n.map(v => -v); order = [0, 2, 1, 0, 3, 2]; }
    const l = Math.hypot(...n) || 1;
    const base = geo.positions.length / 3;
    for (const p of q) { geo.positions.push(...p); geo.normals.push(n[0] / l, n[1] / l, n[2] / l); }
    for (const k of order) geo.indices.push(base + k);
  }
}

/**
 * Adds the level's backers to `doc` (before merging). context: { parts0, views } from the kit (LOD0 parts, review views).
 * Returns [{ name, boxes, triangles, material, gaps, cells }].
 */
export function addBackers(doc, settings, level, { parts0 = null, views = [] } = {}) {
  const backers = settings.backers.filter(b => b.fromLevel <= level);
  if (!backers.length) return [];
  const log = [];
  const side = parts0 ? views.find(v => v.name === 'side') : null;
  const levelParts = sceneParts(doc, { hidden: settings.hidden });
  for (const spec of backers) {
    const entry = { name: spec.name, boxes: 0, triangles: 0, material: null, gaps: 0, cells: 0 };
    log.push(entry);
    const geo = { positions: [], normals: [], indices: [] };
    if (spec.box) {
      const center = spec.box.min.map((v, c) => (v + spec.box.max[c]) / 2);
      const half = spec.box.min.map((v, c) => Math.abs(spec.box.max[c] - v) / 2);
      pushBox(geo, boxCorners(center, [[1, 0, 0], [0, 1, 0], [0, 0, 1]], half), center);
      entry.boxes++;
    }
    if (spec.auto && !side) entry.note = 'auto needs the LOD0 reference (run through the kit)';
    if (spec.auto && side) {
      const axes = [side.right, side.up, side.back];
      const size = 1536;
      const { components: gaps, lost } = seeThrough(parts0, levelParts, side, size, { minPx: spec.minPx });
      const k = size / (2 * side.halfSize);
      // does the side-view footprint of the cell at (r, u) cover a gap pixel?
      const nearGap = (r, u, half) => {
        const x0 = Math.max(0, Math.floor((r - half) * k + size / 2)), x1 = Math.min(size - 1, Math.ceil((r + half) * k + size / 2));
        const y0 = Math.max(0, Math.floor(size / 2 - (u + half) * k)), y1 = Math.min(size - 1, Math.ceil(size / 2 - (u - half) * k));
        for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) if (lost[y * size + x]) return true;
        return false;
      };
      // the shell's half width across the side axis (LOD0), for the default reach
      let lo = Infinity, hi = -Infinity;
      for (const part of parts0) for (let i = 0; i < part.positions.length; i += 3) {
        const d = (part.positions[i] - side.center[0]) * side.back[0] + (part.positions[i + 1] - side.center[1]) * side.back[1] + (part.positions[i + 2] - side.center[2]) * side.back[2];
        if (d < lo) lo = d; if (d > hi) hi = d;
      }
      const mid = (lo + hi) / 2;
      const reach = spec.reach;
      // LOD0's outline per review view, grown by a pixel: a box may only fill what LOD0 already covers
      const CHECK = 512, SKIN = 0.05;
      const outlines = views.filter(v => v.name !== 'top').map(view => ({ view, mask: dilate(render(parts0, view, CHECK, { shade: false }).mask, CHECK) }));
      // from above, the level's and LOD0's nearest surfaces (glass included); where the two agree the level shows LOD0's own
      // outer skin (hood, cowl, roof), and a box in front of it pokes out of the car. Only from above: from the side a box
      // behind wheel spokes sits in front of the brake it stands in for, which is what it is for
      const skins = views.filter(v => v.name === 'top').map(view => {
        const near = render(levelParts, view, CHECK, { shade: false, depth: true }).depth, ref = render(parts0, view, CHECK, { shade: false, depth: true }).depth;
        const skin = new Float32Array(near.length).fill(Infinity);
        for (let i = 0; i < near.length; i++) if (near[i] > -Infinity && ref[i] > -Infinity && Math.abs(near[i] - ref[i]) <= SKIN) skin[i] = near[i];
        return { view, skin };
      });
      // through the level's glass: a box seen through a window reads as a dark slab where LOD0 shows the cabin. Checked from
      // the review views and the shading views (both sides, front, rear, all four 3/4s, top) plus a high front and rear
      // view (a chase camera looks down through the windscreen and the rear window)
      const glass = levelParts.filter(p => p.blend), solid = levelParts.filter(p => !p.blend);
      // (not from straight above: no game camera looks down through a rear window to the road under the car)
      const glassViews = views.filter(v => v.name !== 'top');
      if (!spec.throughGlass && glass.length) {
        const sv = shadingViews(partsBounds(parts0), settings.views ?? {});
        glassViews.push(...sv.filter(v => v.name !== 'top' && !views.some(r => r.name === v.name)));
        const f = sv.find(v => v.name === 'front'), r = sv.find(v => v.name === 'rear');
        const steep = (name, from) => {
          const u = settings.views?.up ?? [0, 1, 0], ul = Math.hypot(...u), b = from.back.map((v, c) => v + 0.6 * u[c] / ul), bl = Math.hypot(...b);
          const back = b.map(v => v / bl), cr = (x, y) => [x[1] * y[2] - x[2] * y[1], x[2] * y[0] - x[0] * y[2], x[0] * y[1] - x[1] * y[0]];
          const right = cr(u, back), rl = Math.hypot(...right);
          return { name, center: from.center, back, right: right.map(v => v / rl), up: cr(back, right.map(v => v / rl)), halfSize: from.halfSize };
        };
        if (f) glassViews.push(steep('frontHigh', f));
        if (r) glassViews.push(steep('rearHigh', r));
      }
      // A box counts as seen through the glass where it is behind the level's glass, in front of the level's opaque surfaces,
      // and in front of LOD0's opaque surfaces too: where LOD0 has a seat or a pillar trim nearer than the box, the box only
      // stands in for what LOD0 shows there; where LOD0 shows the cabin beyond it (the headlining, the rear window), it is a
      // dark slab that was never there.
      // (a box within LOD0_TOL of LOD0's surface reads as that surface: the plug just inside a pillar, in front of its lining)
      const opaque0 = parts0.filter(p => !p.blend), LOD0_TOL = 0.04;
      const panes = spec.throughGlass || !glass.length ? [] : glassViews.map(view => ({ view,
        glass: render(glass, view, CHECK, { shade: false, depth: true }).depth, solid: render(solid, view, CHECK, { shade: false, depth: true }).depth,
        reference: render(opaque0, view, CHECK, { shade: false, depth: true }).depth }));
      // why a box may not stay: 'outline' (outside LOD0's outline), 'glass' (seen through the glass), 'skin' (in front of the
      // outer skin from above), or null
      const showsOutside = corners => {
        for (const { view, mask } of outlines) {
          const b = rasterBox(corners, view, CHECK);
          for (let y = 0; y < b.h; y++) for (let x = 0; x < b.w; x++) if (b.depth[y * b.w + x] > -Infinity && !mask[(b.y0 + y) * CHECK + b.x0 + x]) return 'outline';
        }
        for (const { view, glass: g, solid: o, reference: ref } of panes) {
          const b = rasterBox(corners, view, CHECK);
          let seen = 0;
          for (let y = 0; y < b.h; y++) for (let x = 0; x < b.w; x++) {
            const z = b.depth[y * b.w + x], i = (b.y0 + y) * CHECK + b.x0 + x;
            if (z > -Infinity && z > o[i] + 0.002 && g[i] > z && z > ref[i] + LOD0_TOL && ++seen > 2) return 'glass';
          }
        }
        for (const { view, skin } of skins) {
          const b = rasterBox(corners, view, CHECK);
          let front = 0;
          for (let y = 0; y < b.h; y++) for (let x = 0; x < b.w; x++) {
            const z = b.depth[y * b.w + x];
            if (z > -Infinity && z > skin[(b.y0 + y) * CHECK + b.x0 + x] + 0.002 && ++front > 2) return 'skin';
          }
        }
        return null;
      };
      const cell = 0.04;
      // gap rectangles in (right, up) model units, widened; overlapping ones joined
      let rects = gaps.map(g => ({ r0: (g.box[0] - size / 2) / k - reach, r1: (g.box[2] + 1 - size / 2) / k + reach,
        u0: (size / 2 - g.box[3] - 1) / k - spec.margin, u1: (size / 2 - g.box[1]) / k + spec.margin }));
      if (spec.region) {
        const inRegion = (r, u) => {
          const p = [0, 1, 2].map(c => side.center[c] + side.right[c] * r + side.up[c] * u + side.back[c] * mid);
          return p.every((v, c) => v >= spec.region.min[c] && v <= spec.region.max[c]);
        };
        rects = rects.filter(q => inRegion((q.r0 + q.r1) / 2, (q.u0 + q.u1) / 2));
      }
      for (let changed = true; changed;) {
        changed = false;
        outer: for (let i = 0; i < rects.length; i++) for (let j = i + 1; j < rects.length; j++) {
          const a = rects[i], b = rects[j];
          if (a.r0 <= b.r1 && b.r0 <= a.r1 && a.u0 <= b.u1 && b.u0 <= a.u1) {
            rects[i] = { r0: Math.min(a.r0, b.r0), r1: Math.max(a.r1, b.r1), u0: Math.min(a.u0, b.u0), u1: Math.max(a.u1, b.u1) };
            rects.splice(j, 1); changed = true; break outer;
          }
        }
      }
      entry.gaps = gaps.length;
      const at = (r, u, d) => [0, 1, 2].map(c => side.center[c] + side.right[c] * r + side.up[c] * u + side.back[c] * d);
      for (const rect of rects) {
        const cols = Math.max(1, Math.ceil((rect.r1 - rect.r0) / cell)), rows = Math.max(1, Math.ceil((rect.u1 - rect.u0) / cell));
        // candidate triangles: everything within the rectangle's slab, plus the far-away up / down shell
        const corners = [at(rect.r0, rect.u0, lo), at(rect.r1, rect.u1, hi), at(rect.r0, -side.halfSize * 2, lo), at(rect.r1, side.halfSize * 2, hi)];
        const bmin = [0, 1, 2].map(c => Math.min(...corners.map(p => p[c]))), bmax = [0, 1, 2].map(c => Math.max(...corners.map(p => p[c])));
        const tris = trianglesNear(levelParts, bmin, bmax, cell);
        const grid = new Uint8Array(rows * cols), halfAt = new Float32Array(rows * cols);
        const far = side.halfSize * 4;
        const origin = (r, c) => at(rect.r0 + (c + 0.5) * cell, rect.u0 + (r + 0.5) * cell, mid);
        const sideAt = new Float32Array(rows * cols).fill(-1), shell = new Uint8Array(rows * cols);
        const reachAt = [new Float32Array(rows * cols), new Float32Array(rows * cols)]; // per side: mid-plane to the shell, less the margin
        for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
          const o = origin(r, c);
          if (nearestHit(tris, o, side.up, far) >= far && nearestHit(tris, o, side.up.map(v => -v), far) >= far) continue;
          shell[r * cols + c] = 1;
          // side rays from points across the cell and its neighbours: the one at the centre may pass straight out through the gap
          const sideHit = dir => Math.min(...[-1.5, -0.75, 0, 0.75, 1.5].map(k => nearestHit(tris, o.map((v, i) => v + side.right[i] * k * cell), dir, far)));
          let out = sideHit(side.back), back = sideHit(side.back.map(v => -v));
          if (out >= far && back >= far) continue;
          if (out >= far) out = back; if (back >= far) back = out;
          sideAt[r * cols + c] = Math.min(out, back) - spec.margin;
          reachAt[0][r * cols + c] = out - spec.margin; reachAt[1][r * cols + c] = back - spec.margin;
        }
        // a cell inside the shell whose side rays all leave through a wide gap borrows the depth of the cells either side
        for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
          const i = r * cols + c;
          if (!shell[i] || sideAt[i] >= 0) continue;
          let left = -1, right = -1;
          for (let k = 1; k <= 6 && left < 0; k++) if (c - k >= 0 && sideAt[i - k] >= 0) left = sideAt[i - k];
          for (let k = 1; k <= 6 && right < 0; k++) if (c + k < cols && sideAt[i + k] >= 0) right = sideAt[i + k];
          if (left >= 0 && right >= 0) { sideAt[i] = -2 - Math.min(left, right); reachAt[0][i] = reachAt[1][i] = Math.min(left, right); } // borrowed (decoded below)
        }
        // plugs: per side, the depth tier (index into PLUG) of each cell closed by a plug instead of a full-width box
        const PLUG = [spec.reach, spec.reach / 2, spec.reach / 4, spec.reach / 8].filter(d => d >= 0.01);
        // a plug sits 1 cm inside the shell's inner face (not `margin` inside, as a full box does): flush behind the panel it
        // reads as the panel's own thickness through the glass, where LOD0 shows that panel's inside too
        const flush = Math.max(0, spec.margin - 0.01);
        const plugAt = [new Int8Array(rows * cols).fill(-1), new Int8Array(rows * cols).fill(-1)];
        const plugCorners = (r, c, sideIndex, outer, d) => {
          const sign = sideIndex ? -1 : 1, o = origin(r, c), shift = sign * (outer + flush - d / 2);
          return boxCorners(o.map((v, k) => v + side.back[k] * shift), axes, [cell / 2, cell / 2, d / 2]);
        };
        for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
          const i = r * cols + c;
          const half = sideAt[i] <= -2 ? -2 - sideAt[i] : sideAt[i];
          if (half < cell) continue;
          // the cell's own box must stay inside LOD0's outline from every review view; a rectangle of such cells (at
          // their smallest depth) is then inside the union of their boxes, so it stays inside too
          const why = showsOutside(boxCorners(origin(r, c), axes, [cell / 2, cell / 2, half]));
          if (!why) { grid[i] = 1; halfAt[i] = half; continue; }
          // a cell right behind a gap whose full-width box shows through the glass: a plug just inside each side's shell,
          // as deep as it can be without showing through the glass either
          let plugged = false;
          if (why === 'glass' && nearGap(rect.r0 + (c + 0.5) * cell, rect.u0 + (r + 0.5) * cell, cell / 2)) {
            for (const sideIndex of [0, 1]) {
              const outer = reachAt[sideIndex][i];
              if (!(outer > cell)) continue;
              const tier = PLUG.findIndex(d => d < outer && !showsOutside(plugCorners(r, c, sideIndex, outer, d)));
              if (tier >= 0) { plugAt[sideIndex][i] = tier; plugged = true; }
            }
          }
          if (!plugged) entry.rejected = (entry.rejected ?? 0) + 1;
        }
        for (const q of gridRectangles(grid, rows, cols)) {
          let half = Infinity;
          for (let r = q.r0; r <= q.r1; r++) for (let c = q.c0; c <= q.c1; c++) half = Math.min(half, halfAt[r * cols + c]);
          const r0 = rect.r0 + q.c0 * cell, r1 = rect.r0 + (q.c1 + 1) * cell, u0 = rect.u0 + q.r0 * cell, u1 = rect.u0 + (q.r1 + 1) * cell;
          const center = at((r0 + r1) / 2, (u0 + u1) / 2, mid);
          pushBox(geo, boxCorners(center, axes, [(r1 - r0) / 2, (u1 - u0) / 2, half]), center);
          entry.boxes++;
          entry.cells += (q.r1 - q.r0 + 1) * (q.c1 - q.c0 + 1);
        }
        // the plugs, joined per side and depth tier; a joined plug that shows through the glass (it sits at its cells'
        // shallowest reach) falls back to one plug per cell, each of which passed on its own
        for (const sideIndex of [0, 1]) for (let tier = 0; tier < PLUG.length; tier++) {
          const g = plugAt[sideIndex].map(v => (v === tier ? 1 : 0));
          for (const q of gridRectangles(g, rows, cols)) {
            let outer = Infinity;
            for (let r = q.r0; r <= q.r1; r++) for (let c = q.c0; c <= q.c1; c++) outer = Math.min(outer, reachAt[sideIndex][r * cols + c]);
            const d = PLUG[tier], sign = sideIndex ? -1 : 1;
            const r0 = rect.r0 + q.c0 * cell, r1 = rect.r0 + (q.c1 + 1) * cell, u0 = rect.u0 + q.r0 * cell, u1 = rect.u0 + (q.r1 + 1) * cell;
            const center = at((r0 + r1) / 2, (u0 + u1) / 2, mid + sign * (outer + flush - d / 2));
            const joined = boxCorners(center, axes, [(r1 - r0) / 2, (u1 - u0) / 2, d / 2]);
            const cellsIn = (q.r1 - q.r0 + 1) * (q.c1 - q.c0 + 1);
            if (cellsIn === 1 || !showsOutside(joined)) {
              pushBox(geo, joined, center);
              entry.boxes++; entry.plugs = (entry.plugs ?? 0) + 1; entry.cells += cellsIn;
              continue;
            }
            for (let r = q.r0; r <= q.r1; r++) for (let c = q.c0; c <= q.c1; c++) {
              const corners = plugCorners(r, c, sideIndex, reachAt[sideIndex][r * cols + c], d);
              pushBox(geo, corners, corners.reduce((a, p) => a.map((v, k) => v + p[k] / 8), [0, 0, 0]));
              entry.boxes++; entry.plugs = (entry.plugs ?? 0) + 1; entry.cells++;
            }
          }
        }
      }
    }
    if (!geo.indices.length) continue;
    const material = resolveMaterial(doc, settings, level, spec.material);
    entry.material = material?.getName() ?? null;
    entry.triangles = geo.indices.length / 3;
    // the backer's node: under `parent` (default: the hierarchy's top node), vertices in that node's space
    const root = doc.getRoot();
    const scene = root.listScenes()[0];
    const parent = spec.parent ? root.listNodes().find(n => n.getName() === spec.parent) : scene?.listChildren().length === 1 ? scene.listChildren()[0] : null;
    const toLocal = parent ? invert(parent.getWorldMatrix()) : null;
    const positions = new Float32Array(geo.positions), normals = new Float32Array(geo.normals);
    if (toLocal) for (let i = 0; i < positions.length; i += 3) {
      const [x, y, z] = [positions[i], positions[i + 1], positions[i + 2]];
      for (let c = 0; c < 3; c++) positions[i + c] = toLocal[c] * x + toLocal[4 + c] * y + toLocal[8 + c] * z + toLocal[12 + c];
      const [nx, ny, nz] = [normals[i], normals[i + 1], normals[i + 2]];
      // rigid pivots: the rotation part is enough for the normals
      const n = [0, 1, 2].map(c => toLocal[c] * nx + toLocal[4 + c] * ny + toLocal[8 + c] * nz), l = Math.hypot(...n) || 1;
      for (let c = 0; c < 3; c++) normals[i + c] = n[c] / l;
    }
    const buffer = root.listBuffers()[0];
    const acc = (type, array) => doc.createAccessor().setType(type).setArray(array).setBuffer(buffer);
    const count = positions.length / 3;
    const prim = doc.createPrimitive().setAttribute('POSITION', acc('VEC3', positions)).setAttribute('NORMAL', acc('VEC3', normals))
      .setIndices(acc('SCALAR', count > 65535 ? new Uint32Array(geo.indices) : new Uint16Array(geo.indices)));
    if (material) {
      prim.setMaterial(material);
      // the vertex layout of the material's own primitives, so a merge group can join the backer into them
      const sample = drawnNodes(doc).flatMap(n => n.getMesh().listPrimitives()).find(p => p.getMaterial() === material && p !== prim);
      for (const semantic of sample?.listSemantics() ?? []) {
        if (semantic === 'POSITION' || semantic === 'NORMAL') continue;
        const like = sample.getAttribute(semantic), size = like.getElementSize();
        const fill = new Float32Array(count * size);
        if (semantic === 'TANGENT') for (let i = 0; i < count; i++) { fill[i * 4] = 1; fill[i * 4 + 3] = 1; }
        if (semantic.startsWith('COLOR_')) fill.fill(1);
        prim.setAttribute(semantic, acc(like.getType(), fill));
      }
    }
    const node = doc.createNode(spec.name).setMesh(doc.createMesh(spec.name).addPrimitive(prim));
    if (parent) parent.addChild(node); else scene?.addChild(node);
  }
  return log;
}
