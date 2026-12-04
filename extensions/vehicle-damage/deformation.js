export const DAMAGE_BUDGETS = Object.freeze({
  HIGH: Object.freeze({ vertices: 768, debris: 24 }),
  MEDIUM: Object.freeze({ vertices: 256, debris: 10 }),
  LOW: Object.freeze({ vertices: 0, debris: 3 }),
  MINIMAL: Object.freeze({ vertices: 0, debris: 0 }),
});

// Dent depth and radius curves, per quality tier. Crush damage grows with the square of the speed change, so a 40 km/h car-vs-car
// hit (~1 % damage) would otherwise dent ~4 mm. The eye reads dent depth far more slowly than crush energy, so the visible dent is
// a square-root curve of the damage accumulated at one spot, `min(1, dentScale * sqrt(damage))` (dentScale 2.5: 1 % -> 25 %,
// 16 % -> saturated), then depth = min(maxDepthM, dent * depthM) and radius = radiusM + dent * radiusGainM. It is visual only: the
// damage amounts, zones, health and part thresholds never see it. Set a different curve per tier here, per vehicle through the
// damage rig (`rig.dent`), or per call (`createDamageVisual({ dent })`); every key is optional and later sources win.
export const DENT_CURVES = Object.freeze({
  HIGH: Object.freeze({ dentScale: 2.5, depthM: 0.40, maxDepthM: 0.30, radiusM: 0.55, radiusGainM: 0.65 }),
  MEDIUM: Object.freeze({ dentScale: 2.5, depthM: 0.40, maxDepthM: 0.30, radiusM: 0.55, radiusGainM: 0.65 }),
  LOW: Object.freeze({ dentScale: 2.5, depthM: 0.40, maxDepthM: 0.30, radiusM: 0.55, radiusGainM: 0.65 }),
  MINIMAL: Object.freeze({ dentScale: 2.5, depthM: 0.40, maxDepthM: 0.30, radiusM: 0.55, radiusGainM: 0.65 }),
});

export function dentCurve(quality, ...overrides) {
  const curve = { ...(DENT_CURVES[quality] ?? DENT_CURVES.MEDIUM) };
  for (const override of overrides) {
    for (const [key, value] of Object.entries(override ?? {})) {
      if (!(key in curve)) throw new RangeError(`Unknown dent curve key: ${key}`);
      if (!(Number.isFinite(value) && value >= 0)) throw new RangeError(`Dent curve ${key} must be a non-negative number`);
      curve[key] = value;
    }
  }
  return curve;
}

export const visibleDent = (damage, curve = DENT_CURVES.HIGH) => Math.min(1, curve.dentScale * Math.sqrt(Math.max(0, damage)));

// The dent a hit adds on top of `accumulated` (the damage already dented at that spot): depth and radius of the increment.
export function dentIncrement(accumulated, damage, curve) {
  const dent = visibleDent(Math.min(1, accumulated + damage), curve) - visibleDent(accumulated, curve);
  return dent > 0 ? { dent, depth: Math.min(curve.maxDepthM, dent * curve.depthM), radius: curve.radiusM + dent * curve.radiusGainM } : null;
}

// A deterministic strided sample bounds the scan as well as the number of writes.
export function dentVertices(position, point, inward, { radius, depth, limit, write = position.setXYZ.bind(position) }) {
  if (limit <= 0 || radius <= 0 || depth <= 0) return 0;
  let changed = 0;
  const stride = Math.max(1, Math.ceil(position.count / (limit * 8)));
  for (let i = 0; i < position.count && changed < limit; i += stride) {
    const x = position.getX(i), y = position.getY(i), z = position.getZ(i);
    const fraction = Math.hypot(x - point[0], y - point[1], z - point[2]) / radius;
    if (fraction >= 1) continue;
    const push = depth * (1 - fraction) ** 2;
    write(i, x + inward[0] * push, y + inward[1] * push, z + inward[2] * push);
    changed++;
  }
  return changed;
}
// Vertex -> triangles of a geometry, in flat arrays. A dented clone keeps the topology of its source, so the source's table serves
// every clone; it is cached on the source's index (or position) attribute and goes with it.
const adjacencies = new WeakMap();
function adjacencyOf(geometry) {
  const key = geometry.index ?? geometry.attributes.position;
  let table = adjacencies.get(key);
  if (table) return table;
  const vertices = geometry.attributes.position.count;
  const indices = geometry.index?.array;
  const corners = indices ? indices.length : vertices;
  const vertexAt = indices ? corner => indices[corner] : corner => corner;
  const start = new Uint32Array(vertices + 1);
  for (let corner = 0; corner < corners; corner++) start[(indices ? indices[corner] : corner) + 1]++;
  for (let vertex = 0; vertex < vertices; vertex++) start[vertex + 1] += start[vertex];
  const next = start.slice(0, vertices);
  const triangles = new Uint32Array(corners);
  for (let corner = 0; corner < corners; corner++) triangles[next[indices ? indices[corner] : corner]++] = (corner / 3) | 0;
  table = { start, triangles, vertexAt };
  adjacencies.set(key, table);
  return table;
}

// The vertex normals after some vertices moved, without the full-mesh pass of computeVertexNormals: only the vertices of triangles
// that touch a moved vertex are re-summed (area-weighted face normals, as three.js does). `source` supplies the topology and may
// be the geometry the dented `target` was cloned from. Returns false when the target has no normals to patch.
export function patchVertexNormals(source, target, changed) {
  const normal = target.attributes.normal;
  if (!normal || !changed.length) return false;
  const position = target.attributes.position;
  const { start, triangles, vertexAt } = adjacencyOf(source);
  const affected = new Set();
  for (const vertex of changed) {
    for (let i = start[vertex]; i < start[vertex + 1]; i++) {
      const corner = triangles[i] * 3;
      affected.add(vertexAt(corner)).add(vertexAt(corner + 1)).add(vertexAt(corner + 2));
    }
  }
  for (const vertex of affected) {
    let x = 0, y = 0, z = 0;
    for (let i = start[vertex]; i < start[vertex + 1]; i++) {
      const corner = triangles[i] * 3;
      const a = vertexAt(corner), b = vertexAt(corner + 1), c = vertexAt(corner + 2);
      const bx = position.getX(b), by = position.getY(b), bz = position.getZ(b);
      const cx = position.getX(c) - bx, cy = position.getY(c) - by, cz = position.getZ(c) - bz;
      const ax = position.getX(a) - bx, ay = position.getY(a) - by, az = position.getZ(a) - bz;
      x += cy * az - cz * ay;
      y += cz * ax - cx * az;
      z += cx * ay - cy * ax;
    }
    const length = Math.hypot(x, y, z) || 1;
    normal.setXYZ(vertex, x / length, y / length, z / length);
  }
  normal.needsUpdate = true;
  return true;
}

export function partDamage(part, amount) {
  if (amount >= (part.detach ?? Infinity)) return 'detached';
  if (amount >= (part.open ?? Infinity)) return part.kind === 'glass' ? 'cracked' : 'open';
  return null;
}
