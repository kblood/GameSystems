// Visibility: which parts of LOD0 can be seen from outside at all.
//
// A far level gains nothing from geometry nobody sees (the underside of a closed hood, a cavity shell behind a panel),
// and loses something: simplified, the outer panel moves by up to the level's error and the hidden layer underneath
// pokes through it as dark patches. `visibleParts` rasterizes LOD0 from a sphere of directions (the lower half left out:
// nobody looks at a car from under the road) with an id buffer; see-through (alphaMode BLEND) parts do not hide what is
// behind them. A level with `dropHidden` drops the parts that no direction sees.
import { add, cross, normalize, scale } from './math.mjs';

/** Directions over the upper hemisphere and a band below the horizon (Fibonacci sphere). */
export function viewDirections(count = 48, minUp = -0.25) {
  const out = [];
  const golden = Math.PI * (3 - Math.sqrt(5));
  for (let i = 0, n = Math.round(count / (1 - minUp) * 2); out.length < count && i < n; i++) {
    const y = 1 - (2 * (i + 0.5)) / n;
    if (y < minUp) continue;
    const r = Math.sqrt(1 - y * y), phi = i * golden;
    out.push([Math.cos(phi) * r, y, Math.sin(phi) * r]);
  }
  return out;
}

/**
 * parts: sceneParts(LOD0) (name, material, positions, blend). up: the asset's up axis (views use it for the camera up).
 * Returns Map(`${name}|${material}` -> { visible, area }): pixels where the part is the nearest opaque surface (or a
 * see-through part in front of it), and pixels the part covers at all, both summed over every direction.
 */
export function visibleParts(parts, { center, radius }, { size = 256, directions = 48, up = [0, 1, 0] } = {}) {
  const keyOf = p => `${p.name}|${p.material ?? ''}`;
  const seen = new Map(parts.map(p => [keyOf(p), { visible: 0, area: 0 }]));
  const own = new Float64Array(parts.length), shown = new Float64Array(parts.length);
  const u = normalize(up);
  // directions are drawn around +Y; turn them so that +Y is the asset's up
  const ref = Math.abs(u[1]) > 0.9 ? [1, 0, 0] : [0, 1, 0];
  const ax = normalize(cross(ref, u)), az = cross(ax, u);
  const toAsset = d => add(add(scale(ax, d[0]), scale(u, d[1])), scale(az, d[2]));
  const n = size * size, k = size / (2 * radius * 1.04);
  const depth = new Float32Array(n), id = new Int32Array(n);
  for (const raw of viewDirections(directions)) {
    const back = normalize(toAsset(raw));
    const right = normalize(cross(Math.abs(back[0] * u[0] + back[1] * u[1] + back[2] * u[2]) > 0.98 ? ax : u, back));
    const camUp = cross(back, right);
    depth.fill(-Infinity); id.fill(-1);
    const project = (p, i) => {
      const x = p[i] - center[0], y = p[i + 1] - center[1], z = p[i + 2] - center[2];
      return [(x * right[0] + y * right[1] + z * right[2]) * k + size / 2, size / 2 - (x * camUp[0] + y * camUp[1] + z * camUp[2]) * k,
        x * back[0] + y * back[1] + z * back[2]];
    };
    const raster = (part, index, blend) => {
      const p = part.positions;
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
            own[index]++;
            if (blend) { if (z >= depth[i]) shown[index]++; }
            else if (z > depth[i]) { depth[i] = z; id[i] = index; }
          }
        }
      }
    };
    parts.forEach((part, index) => { if (!part.blend) raster(part, index, false); });
    parts.forEach((part, index) => { if (part.blend) raster(part, index, true); });
    for (let i = 0; i < n; i++) if (id[i] >= 0) shown[id[i]]++;
  }
  parts.forEach((part, index) => { const s = seen.get(keyOf(part)); s.visible += shown[index]; s.area += own[index]; });
  return seen;
}
