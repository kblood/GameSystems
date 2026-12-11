// A tiny CPU rasterizer (orthographic, z-buffer, flat Lambert) for review tiles and silhouette masks. No GPU, no browser:
// deterministic, fast enough for a 100k-triangle car (a few hundred ms per level), and testable with node --test.
// The shaded tiles are for reading shape (base colour x light), not for judging materials: the Blender path
// (tools/blender/lod_sheet.py through OpenCity's gpu-run) renders the same cameras with real shading.
import { drawnNodes, floats, transformPoint } from './inspect.mjs';
import { add, cross, dot, normalize, scale } from './math.mjs';

const toSrgb = c => Math.round(255 * (c <= 0.0031308 ? 12.92 * c : 1.055 * c ** (1 / 2.4) - 0.055));

/**
 * World-space triangles of a document, grouped per drawn node (`hidden(name)` leaves out helper geometry):
 *   [{ name, mesh, positions: Float32Array (9 per triangle), color: [r,g,b] sRGB 0-255, alpha, blend }]
 */
export function sceneParts(doc, { hidden = null } = {}) {
  const parts = [];
  for (const node of drawnNodes(doc)) {
    if (hidden && (hidden(node.getName()) || hidden(node.getMesh().getName()))) continue; // markers the game never draws
    const world = node.getWorldMatrix();
    for (const prim of node.getMesh().listPrimitives()) {
      if (prim.getMode() !== 4) continue;
      if (hidden && hidden(prim.getMaterial()?.getName() ?? '')) continue;
      const position = floats(prim.getAttribute('POSITION'));
      if (!position) continue;
      const indices = prim.getIndices()?.getArray() ?? Uint32Array.from({ length: position.length / 3 }, (_, i) => i);
      const out = new Float32Array(indices.length * 3);
      const cache = new Map();
      for (let i = 0; i < indices.length; i++) {
        const v = indices[i];
        let p = cache.get(v);
        if (!p) { p = transformPoint(world, position[v * 3], position[v * 3 + 1], position[v * 3 + 2]); cache.set(v, p); }
        out[i * 3] = p[0]; out[i * 3 + 1] = p[1]; out[i * 3 + 2] = p[2];
      }
      const material = prim.getMaterial();
      const base = material?.getBaseColorFactor() ?? [0.8, 0.8, 0.8, 1];
      parts.push({
        name: node.getName() || node.getMesh().getName() || '(unnamed)', mesh: node.getMesh().getName() || null,
        material: material?.getName() ?? null, positions: out,
        color: base.slice(0, 3).map(toSrgb), alpha: material?.getAlphaMode() === 'BLEND' ? base[3] : 1,
        blend: material?.getAlphaMode() === 'BLEND',
      });
    }
  }
  return parts;
}

/** Bounds of a parts list (world AABB) and its bounding-sphere centre / radius. */
export function partsBounds(parts) {
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  for (const part of parts) {
    const p = part.positions;
    for (let i = 0; i < p.length; i += 3) for (let c = 0; c < 3; c++) { if (p[i + c] < min[c]) min[c] = p[i + c]; if (p[i + c] > max[c]) max[c] = p[i + c]; }
  }
  if (!Number.isFinite(min[0])) return { min: [0, 0, 0], max: [0, 0, 0], center: [0, 0, 0], radius: 1e-3 };
  const center = [(min[0] + max[0]) / 2, (min[1] + max[1]) / 2, (min[2] + max[2]) / 2];
  const radius = Math.max(1e-4, Math.hypot(max[0] - min[0], max[1] - min[1], max[2] - min[2]) / 2);
  return { min, max, center, radius };
}

/**
 * The fixed review cameras: front 3/4, side, rear 3/4, top. `forward`/`up`/`side` say where the asset's front, top and
 * reviewed side point (a carkit car: forward +Z, up +Y, the driver's side -X). Orthographic, framed on the LOD0 bounding
 * sphere so every level is seen through exactly the same camera.
 */
export function makeViews({ center, radius }, { forward = [0, 0, 1], up = [0, 1, 0], side = [-1, 0, 0] } = {}) {
  const f = normalize(forward), u = normalize(up), s = normalize(side);
  const view = (name, eyeDir, camUp = u) => {
    const back = normalize(eyeDir);
    const right = normalize(cross(camUp, back));
    return { name, center, back, right, up: cross(back, right), halfSize: radius * 1.04, eye: add(center, scale(back, radius * 4)) };
  };
  return [
    view('front34', add(add(scale(f, 0.72), scale(s, 0.62)), scale(u, 0.32))),
    view('side', add(s, scale(u, 0.06))),
    view('rear34', add(add(scale(f, -0.72), scale(s, -0.62)), scale(u, 0.32))),
    view('top', add(u, scale(f, -0.001)), f),
  ];
}

/** A camera framed on a part's own bounds, looking the same way as `view` (for per-part silhouette comparisons). */
export const fitView = (view, bounds) => ({ ...view, center: bounds.center, halfSize: bounds.radius * 1.04 });

/**
 * Rasterize parts through an orthographic view at size x size.
 * Returns { rgba (Uint8ClampedArray, transparent background), mask (Uint8Array 0/1) }. `shade: false` = mask only.
 */
export function render(parts, view, size, { shade = true, depth: wantDepth = false } = {}) {
  const n = size * size;
  const depth = new Float32Array(n).fill(-Infinity);
  const mask = new Uint8Array(n);
  const rgba = shade ? new Uint8ClampedArray(n * 4) : null;
  const k = size / (2 * view.halfSize);
  const { center, right, up, back } = view;
  const light = normalize(add(add(back, scale(up, 0.9)), scale(right, -0.5)));
  const project = (p, i) => {
    const x = p[i] - center[0], y = p[i + 1] - center[1], z = p[i + 2] - center[2];
    return [(x * right[0] + y * right[1] + z * right[2]) * k + size / 2, size / 2 - (x * up[0] + y * up[1] + z * up[2]) * k,
      x * back[0] + y * back[1] + z * back[2]];
  };
  const pass = blendPass => {
    for (const part of parts) {
      if (shade && Boolean(part.blend) !== blendPass) continue;
      const p = part.positions;
      for (let t = 0; t < p.length; t += 9) {
        const a = project(p, t), b = project(p, t + 3), c = project(p, t + 6);
        const area = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
        if (!area) continue;
        const minX = Math.max(0, Math.floor(Math.min(a[0], b[0], c[0]))), maxX = Math.min(size - 1, Math.ceil(Math.max(a[0], b[0], c[0])));
        const minY = Math.max(0, Math.floor(Math.min(a[1], b[1], c[1]))), maxY = Math.min(size - 1, Math.ceil(Math.max(a[1], b[1], c[1])));
        if (minX > maxX || minY > maxY) continue;
        let r = 0, g = 0, bl = 0;
        if (shade) {
          const e1 = [p[t + 3] - p[t], p[t + 4] - p[t + 1], p[t + 5] - p[t + 2]], e2 = [p[t + 6] - p[t], p[t + 7] - p[t + 1], p[t + 8] - p[t + 2]];
          const normal = normalize(cross(e1, e2));
          const lit = 0.32 + 0.68 * Math.abs(dot(normal, light));
          [r, g, bl] = part.color.map(v => v * lit);
        }
        const inv = 1 / area;
        for (let y = minY; y <= maxY; y++) {
          const py = y + 0.5;
          for (let x = minX; x <= maxX; x++) {
            const px = x + 0.5;
            const w0 = ((b[0] - px) * (c[1] - py) - (b[1] - py) * (c[0] - px)) * inv;
            const w1 = ((c[0] - px) * (a[1] - py) - (c[1] - py) * (a[0] - px)) * inv;
            const w2 = 1 - w0 - w1;
            if (w0 < 0 || w1 < 0 || w2 < 0) continue;
            const i = y * size + x;
            mask[i] = 1;
            if (!shade) {
              // depth only (shade: false, depth: true): the nearest surface of any part, see-through or not (larger = nearer)
              if (wantDepth) { const z = w0 * a[2] + w1 * b[2] + w2 * c[2]; if (z > depth[i]) depth[i] = z; }
              continue;
            }
            const z = w0 * a[2] + w1 * b[2] + w2 * c[2];
            if (blendPass) {
              if (z < depth[i]) continue;
              const al = Math.max(0.25, part.alpha);
              const o = i * 4, under = rgba[o + 3] ? 1 : 0;
              rgba[o] = under ? rgba[o] * (1 - al) + r * al : r; rgba[o + 1] = under ? rgba[o + 1] * (1 - al) + g * al : g;
              rgba[o + 2] = under ? rgba[o + 2] * (1 - al) + bl * al : bl; rgba[o + 3] = 255;
            } else if (z > depth[i]) {
              depth[i] = z;
              const o = i * 4;
              rgba[o] = r; rgba[o + 1] = g; rgba[o + 2] = bl; rgba[o + 3] = 255;
            }
          }
        }
      }
    }
  };
  pass(false);
  if (shade) pass(true);
  return { rgba, mask, size, ...(wantDepth ? { depth } : {}) };
}

export const maskArea = mask => { let a = 0; for (let i = 0; i < mask.length; i++) a += mask[i]; return a; };

/** Symmetric difference of two masks, in % of the reference area, and IoU %. */
export function maskDiff(reference, other) {
  let ref = 0, both = 0, lost = 0, gained = 0;
  for (let i = 0; i < reference.length; i++) {
    const a = reference[i], b = other[i];
    ref += a; if (a && b) both++; else if (a) lost++; else if (b) gained++;
  }
  const union = both + lost + gained;
  return { changePct: ref ? ((lost + gained) / ref) * 100 : (gained ? 100 : 0), lostPct: ref ? (lost / ref) * 100 : 0,
    iouPct: union ? (both / union) * 100 : 100, area: ref };
}

/** RGBA overlay of two masks: both grey, lost (in reference only) red, gained blue, background transparent. */
export function diffImage(reference, other, size) {
  const out = new Uint8ClampedArray(size * size * 4);
  for (let i = 0; i < reference.length; i++) {
    const a = reference[i], b = other[i], o = i * 4;
    if (a && b) out.set([150, 150, 150, 255], o);
    else if (a) out.set([228, 26, 28, 255], o);
    else if (b) out.set([30, 90, 230, 255], o);
  }
  return out;
}
