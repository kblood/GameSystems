// Shading difference against LOD0, measured on rendered normals.
//
// A reduced level can keep every vertex normal "on its face" (the off-60 check) and still shade unlike LOD0: a long
// triangle that cuts across a curved door, a collapse that tilted a sliver against the panel, a hard edge the normal
// rebuild put where LOD0 has a smooth surface. In game those read as high-contrast wedges in the paint's reflections.
// What the eye compares is the shading normal at each point of the surface, so that is what this measures: LOD0 and the
// level are rasterized from the same fixed views with interpolated vertex normals (opaque parts, nearest surface), and
// where both show a surface at about the same depth the angle between the two normals is taken per pixel.
//
//   normalParts(doc)                 world-space triangles with their corner normals, per drawn primitive
//   renderNormals(parts, view, size) per-pixel normal, depth and part index (opaque parts)
//   shadingDiff(ref, level, views)   per view and overall: mean angle, share of pixels over 20 / 35 degrees, worst parts
//   shadingViews(bounds, views)      the fixed views: both sides, front, rear, both 3/4s, rear 3/4s, top
import { drawnNodes, floats, transformPoint } from './inspect.mjs';
import { add, cross, invert, normalize, scale } from './math.mjs';

const DEG = 180 / Math.PI;

/** The inverse transpose of a 4x4's upper 3x3 (column-major), as 9 numbers: n' = [r0 . n, r1 . n, r2 . n]. */
function normalMatrix(m) {
  const inv = invert(m); // (M^-1)^T n: row r of the transpose is column r of the inverse
  return [inv[0], inv[1], inv[2], inv[4], inv[5], inv[6], inv[8], inv[9], inv[10]];
}

/**
 * World-space triangles of a document with their corner normals:
 *   [{ name, material, positions: Float32Array (9 per triangle), normals: Float32Array (9 per triangle, unit), blend }]
 * Primitives without normals get their face normal at every corner.
 */
export function normalParts(doc, { hidden = null } = {}) {
  const parts = [];
  for (const node of drawnNodes(doc)) {
    if (hidden && (hidden(node.getName()) || hidden(node.getMesh().getName()))) continue;
    const world = node.getWorldMatrix();
    let nm;
    try { nm = normalMatrix(world); } catch { continue; } // a pivot scaled to zero: nothing on screen
    for (const prim of node.getMesh().listPrimitives()) {
      if (prim.getMode() !== 4) continue;
      const material = prim.getMaterial();
      if (hidden && hidden(material?.getName() ?? '')) continue;
      const position = floats(prim.getAttribute('POSITION'));
      if (!position) continue;
      const normal = floats(prim.getAttribute('NORMAL'));
      const indices = prim.getIndices()?.getArray() ?? Uint32Array.from({ length: position.length / 3 }, (_, i) => i);
      const out = new Float32Array(indices.length * 3), outN = new Float32Array(indices.length * 3);
      for (let i = 0; i < indices.length; i++) {
        const v = indices[i];
        const p = transformPoint(world, position[v * 3], position[v * 3 + 1], position[v * 3 + 2]);
        out[i * 3] = p[0]; out[i * 3 + 1] = p[1]; out[i * 3 + 2] = p[2];
        if (normal) {
          const x = normal[v * 3], y = normal[v * 3 + 1], z = normal[v * 3 + 2];
          const n = normalize([nm[0] * x + nm[1] * y + nm[2] * z, nm[3] * x + nm[4] * y + nm[5] * z, nm[6] * x + nm[7] * y + nm[8] * z]);
          outN[i * 3] = n[0]; outN[i * 3 + 1] = n[1]; outN[i * 3 + 2] = n[2];
        }
      }
      if (!normal) {
        for (let t = 0; t < out.length; t += 9) {
          const n = normalize(cross([out[t + 3] - out[t], out[t + 4] - out[t + 1], out[t + 5] - out[t + 2]], [out[t + 6] - out[t], out[t + 7] - out[t + 1], out[t + 8] - out[t + 2]]));
          for (let k = 0; k < 9; k += 3) { outN[t + k] = n[0]; outN[t + k + 1] = n[1]; outN[t + k + 2] = n[2]; }
        }
      }
      parts.push({ name: node.getName() || node.getMesh().getName() || '(unnamed)', material: material?.getName() ?? null,
        positions: out, normals: outN, blend: material?.getAlphaMode() === 'BLEND' });
    }
  }
  return parts;
}

/**
 * The fixed views for shading: both sides, front, rear, the four 3/4 views from slightly above, and the top. Each is an
 * orthographic camera like makeViews' (center, back, right, up, halfSize).
 */
export function shadingViews({ center, radius }, { forward = [0, 0, 1], up = [0, 1, 0], side = [-1, 0, 0] } = {}) {
  const f = normalize(forward), u = normalize(up), s = normalize(side);
  const view = (name, eyeDir, camUp = u) => {
    const back = normalize(eyeDir);
    const right = normalize(cross(camUp, back));
    return { name, center, back, right, up: cross(back, right), halfSize: radius * 1.04 };
  };
  const mix = (a, b, c) => add(add(a, b), c);
  return [
    view('side', add(s, scale(u, 0.12))),
    view('otherSide', add(scale(s, -1), scale(u, 0.12))),
    view('front', add(f, scale(u, 0.25))),
    view('rear', add(scale(f, -1), scale(u, 0.25))),
    view('front34', mix(scale(f, 0.72), scale(s, 0.62), scale(u, 0.32))),
    view('otherFront34', mix(scale(f, 0.72), scale(s, -0.62), scale(u, 0.32))),
    view('rear34', mix(scale(f, -0.72), scale(s, 0.62), scale(u, 0.32))),
    view('otherRear34', mix(scale(f, -0.72), scale(s, -0.62), scale(u, 0.32))),
    view('top', add(u, scale(f, -0.001)), f),
  ];
}

/**
 * Rasterize the opaque parts through an orthographic view: per pixel the interpolated (unit) normal of the nearest
 * surface, its depth (larger = nearer) and the part index (-1 = background). Faces turned away from the camera are drawn
 * too (a car's panels are closed shells; a back face in front is what the eye would see through a hole).
 */
export function renderNormals(parts, view, size) {
  const n = size * size;
  const depth = new Float32Array(n).fill(-Infinity), normal = new Float32Array(n * 3), id = new Int32Array(n).fill(-1);
  const k = size / (2 * view.halfSize);
  const { center, right, up, back } = view;
  const project = (p, i) => {
    const x = p[i] - center[0], y = p[i + 1] - center[1], z = p[i + 2] - center[2];
    return [(x * right[0] + y * right[1] + z * right[2]) * k + size / 2, size / 2 - (x * up[0] + y * up[1] + z * up[2]) * k,
      x * back[0] + y * back[1] + z * back[2]];
  };
  parts.forEach((part, index) => {
    if (part.blend) return;
    const p = part.positions, nn = part.normals;
    for (let t = 0; t < p.length; t += 9) {
      const a = project(p, t), b = project(p, t + 3), c = project(p, t + 6);
      const area = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
      if (!area) continue;
      const minX = Math.max(0, Math.floor(Math.min(a[0], b[0], c[0]))), maxX = Math.min(size - 1, Math.ceil(Math.max(a[0], b[0], c[0])));
      const minY = Math.max(0, Math.floor(Math.min(a[1], b[1], c[1]))), maxY = Math.min(size - 1, Math.ceil(Math.max(a[1], b[1], c[1])));
      if (minX > maxX || minY > maxY) continue;
      const inv = 1 / area;
      for (let y = minY; y <= maxY; y++) {
        const py = y + 0.5;
        for (let x = minX; x <= maxX; x++) {
          const px = x + 0.5;
          const w0 = ((b[0] - px) * (c[1] - py) - (b[1] - py) * (c[0] - px)) * inv;
          const w1 = ((c[0] - px) * (a[1] - py) - (c[1] - py) * (a[0] - px)) * inv;
          const w2 = 1 - w0 - w1;
          if (w0 < 0 || w1 < 0 || w2 < 0) continue;
          const i = y * size + x, z = w0 * a[2] + w1 * b[2] + w2 * c[2];
          if (z <= depth[i]) continue;
          depth[i] = z; id[i] = index;
          let nx = w0 * nn[t] + w1 * nn[t + 3] + w2 * nn[t + 6];
          let ny = w0 * nn[t + 1] + w1 * nn[t + 4] + w2 * nn[t + 7];
          let nz = w0 * nn[t + 2] + w1 * nn[t + 5] + w2 * nn[t + 8];
          const l = Math.hypot(nx, ny, nz) || 1;
          normal[i * 3] = nx / l; normal[i * 3 + 1] = ny / l; normal[i * 3 + 2] = nz / l;
        }
      }
    }
  });
  return { normal, depth, id, size };
}

/**
 * Shading difference of `levelParts` against `referenceParts` (both normalParts) through `views`, at size x size.
 * A pixel counts where both show an opaque surface within `depthTol` (fraction of the view's half size) of each other:
 * the same patch of surface, not a part that moved in front of another. Pixels within `edgePx` of an edge in LOD0's own
 * render (a depth step, a part boundary, or a crease over `edgeDeg`) are left out: there a shift of a pixel or two in
 * where the level draws its edge would count as a wrong normal, and outlines are the silhouette checks' job. Returns
 *   { meanDeg, over20Pct, over35Pct, px, views: { name: {...} }, worstParts: [{ part, over35Pct, px }], images? }
 * `over35Pct` (share of compared pixels whose normal is more than 35 degrees off LOD0's) is the headline: a wedge in the
 * paint is a patch of those. `images: true` also returns a heat map per view (RGBA, grey = agrees, yellow > 20, red > 35).
 */
export function shadingDiff(referenceParts, levelParts, views, { size = 384, depthTol = 0.02, edgeDeg = 25, edgePx = 2, seamDeg = 8, images = false } = {}) {
  const per = {}, byPart = new Map(), out = { views: per };
  let sum = 0, px = 0, over20 = 0, over35 = 0, seams = 0;
  const cosSeam = Math.cos(seamDeg / DEG), cosHalfSeam = Math.cos(seamDeg / 2 / DEG);
  const heat = images ? {} : null;
  for (const view of views) {
    const ref = renderNormals(referenceParts, view, size), lev = renderNormals(levelParts, view, size);
    const tol = depthTol * view.halfSize;
    const edge = edgeMask(ref, tol, edgeDeg, edgePx);
    let vs = 0, vp = 0, v20 = 0, v35 = 0, vSeam = 0;
    const img = images ? new Uint8ClampedArray(size * size * 4) : null;
    for (let i = 0; i < size * size; i++) {
      if (ref.id[i] < 0 || lev.id[i] < 0 || edge[i] || Math.abs(ref.depth[i] - lev.depth[i]) > tol) {
        if (img && (ref.id[i] >= 0 || lev.id[i] >= 0)) img.set([40, 40, 48, 255], i * 4);
        continue;
      }
      const d = ref.normal[i * 3] * lev.normal[i * 3] + ref.normal[i * 3 + 1] * lev.normal[i * 3 + 1] + ref.normal[i * 3 + 2] * lev.normal[i * 3 + 2];
      const deg = Math.acos(Math.max(-1, Math.min(1, d))) * DEG;
      vs += deg; vp++;
      if (deg > 20) v20++;
      if (deg > 35) v35++;
      // a seam: the level's shading steps by more than seamDeg to the next pixel (same part, same surface) where LOD0's
      // steps by less than half that: a hard edge the level made on a smooth surface (the outline of a wedge)
      let seam = false;
      for (const j of [i + 1, i + size]) {
        if (j >= size * size || edge[j] || lev.id[j] !== lev.id[i] || Math.abs(lev.depth[j] - lev.depth[i]) > tol) continue;
        const dl = lev.normal[i * 3] * lev.normal[j * 3] + lev.normal[i * 3 + 1] * lev.normal[j * 3 + 1] + lev.normal[i * 3 + 2] * lev.normal[j * 3 + 2];
        if (dl >= cosSeam) continue;
        const dr = ref.normal[i * 3] * ref.normal[j * 3] + ref.normal[i * 3 + 1] * ref.normal[j * 3 + 1] + ref.normal[i * 3 + 2] * ref.normal[j * 3 + 2];
        if (dr > cosHalfSeam) { seam = true; break; }
      }
      if (seam) vSeam++;
      const part = levelParts[lev.id[i]], key = `${part.name}|${part.material ?? ''}`;
      const rec = byPart.get(key) ?? { px: 0, over35: 0, seam: 0 };
      rec.px++; if (deg > 35) rec.over35++; if (seam) rec.seam++;
      byPart.set(key, rec);
      if (img) {
        const g = Math.round(90 + 120 * Math.max(0, d));
        img.set(seam ? [40, 110, 240, 255] : deg > 35 ? [230, 40, 30, 255] : deg > 20 ? [235, 200, 40, 255] : [g, g, g, 255], i * 4);
      }
    }
    per[view.name] = { px: vp, meanDeg: r2(vp ? vs / vp : 0), over20Pct: r2(vp ? 100 * v20 / vp : 0), over35Pct: r2(vp ? 100 * v35 / vp : 0), seamPct: r2(vp ? 100 * vSeam / vp : 0) };
    if (heat) heat[view.name] = img;
    sum += vs; px += vp; over20 += v20; over35 += v35; seams += vSeam;
  }
  out.px = px;
  out.meanDeg = r2(px ? sum / px : 0);
  out.over20Pct = r2(px ? 100 * over20 / px : 0);
  out.over35Pct = r2(px ? 100 * over35 / px : 0);
  out.seamPct = r2(px ? 100 * seams / px : 0);
  out.worstParts = [...byPart].filter(([, r]) => r.over35 + r.seam >= 20)
    .map(([part, r]) => ({ part, px: r.px, over35Px: r.over35, seamPx: r.seam }))
    .sort((a, b) => b.over35Px + b.seamPx - a.over35Px - a.seamPx).slice(0, 6);
  if (heat) out.images = heat;
  return out;
}

/** Pixels within `px` of an edge of a normal render: background, a depth step over `tol`, a part change or a crease over `deg`. */
function edgeMask({ normal, depth, id, size }, tol, deg, px) {
  const cos = Math.cos(deg / DEG), n = size * size, edge = new Uint8Array(n);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    const i = y * size + x;
    if (id[i] < 0) continue;
    for (const j of [x + 1 < size ? i + 1 : -1, y + 1 < size ? i + size : -1]) {
      if (j < 0) continue;
      const step = id[j] < 0 || id[j] !== id[i] || Math.abs(depth[i] - depth[j]) > tol ||
        normal[i * 3] * normal[j * 3] + normal[i * 3 + 1] * normal[j * 3 + 1] + normal[i * 3 + 2] * normal[j * 3 + 2] < cos;
      if (step) { edge[i] = 1; edge[j] = 1; }
    }
    if (x === 0 || y === 0 || x === size - 1 || y === size - 1) edge[i] = 1;
  }
  if (!px) return edge;
  // dilate by px (square)
  const out = new Uint8Array(n);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    if (!edge[y * size + x]) continue;
    for (let dy = -px; dy <= px; dy++) {
      const yy = y + dy; if (yy < 0 || yy >= size) continue;
      for (let dx = -px; dx <= px; dx++) { const xx = x + dx; if (xx >= 0 && xx < size) out[yy * size + xx] = 1; }
    }
  }
  return out;
}

const r2 = v => Math.round(v * 100) / 100;
