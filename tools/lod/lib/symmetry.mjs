// Symmetric simplification for mirrored parts.
//
// meshoptimizer's result depends on vertex and triangle order, so a left and a right door that are exact mirror images
// can come out of the same ratio very differently (one keeps a chrome strip whole, the other loses it), and the car
// looks lopsided at a distance. Here every primitive is matched against the others through the model's mirror plane
// (the plane through the model's centre across the `side` axis): a partner has the same material, the same triangle count,
// and for every vertex one at the mirrored world position (with the mirrored normal). The first of a pair (in document
// order) is simplified as usual; its result is carried over to the partner through the vertex map, with the winding
// turned the way the partner's own triangles run. Both halves then have the same triangles, the same error and the same
// count.
import { transformPoint } from './inspect.mjs';
import { invert } from './math.mjs';

const key = (x, y, z, q) => `${Math.round(x / q)},${Math.round(y / q)},${Math.round(z / q)}`;

/** World positions (and world-space normal directions) of a work item, through its first drawing node. */
function world(w) {
  const m = w.users[0].getWorldMatrix(), p = w.positions, n = w.normals;
  const out = new Float64Array(p.length), normals = n ? new Float64Array(n.length) : null;
  for (let i = 0; i < p.length; i += 3) {
    const q = transformPoint(m, p[i], p[i + 1], p[i + 2]);
    out[i] = q[0]; out[i + 1] = q[1]; out[i + 2] = q[2];
    if (normals) {
      // rigid / uniformly scaled pivots: the linear part is enough to compare directions
      const x = m[0] * n[i] + m[4] * n[i + 1] + m[8] * n[i + 2], y = m[1] * n[i] + m[5] * n[i + 1] + m[9] * n[i + 2], z = m[2] * n[i] + m[6] * n[i + 1] + m[10] * n[i + 2];
      const l = Math.hypot(x, y, z) || 1;
      normals[i] = x / l; normals[i + 1] = y / l; normals[i + 2] = z / l;
    }
  }
  return { positions: out, normals };
}

const reflect = (v, axis, offset) => {
  const d = v[0] * axis[0] + v[1] * axis[1] + v[2] * axis[2] - offset;
  return [v[0] - 2 * d * axis[0], v[1] - 2 * d * axis[1], v[2] - 2 * d * axis[2]];
};

/**
 * Finds mirror pairs among `work` items (build.mjs work entries with positions, normals, source, users, label).
 * axis: unit vector across the mirror plane (the asset's side axis); center: a point near the plane (the model's centre);
 * tolerance in metres. Each pair is judged against its own mirror plane (half-way between the two parts across `axis`, which
 * must lie within `planeSlack` of the model's centre), so an asset whose bounds are a few millimetres off-centre still pairs.
 * Returns Map(follower -> { leader, map: Uint32Array (leader vertex -> follower vertex), reverse: boolean }); with `near`, also
 * near pairs (follower -> { leader, near: true, axis, plane }): same material, triangle counts within 3 %, and `nearShare` of
 * each one's vertices with a mirror image in the other.
 */
export function mirrorPairs(work, { axis, center, tolerance = 1e-3, planeSlack = 0.05, near = false, nearShare = 0.97 } = {}) {
  const l = Math.hypot(...axis) || 1;
  const a = axis.map(v => v / l);
  const offset = center[0] * a[0] + center[1] * a[1] + center[2] * a[2];
  const pairs = new Map(), leaders = new Set();
  const candidates = work.filter(w => !w.keep && w.source && w.users?.length);
  const bySignature = new Map();
  for (const w of candidates) {
    const signature = `${w.prim.getMaterial()?.getName() ?? ''}|${w.source.length}|${w.lamp ? 1 : 0}`;
    if (!bySignature.has(signature)) bySignature.set(signature, []);
    bySignature.get(signature).push(w);
  }
  const cache = new Map();
  const worldOf = w => { if (!cache.has(w)) cache.set(w, world(w)); return cache.get(w); };
  const along = w => { const p = worldOf(w).positions; let sum = 0; for (let i = 0; i < p.length; i += 3) sum += p[i] * a[0] + p[i + 1] * a[1] + p[i + 2] * a[2]; return sum / (p.length / 3); };
  for (const list of bySignature.values()) {
    if (list.length < 2) continue;
    for (let i = 0; i < list.length; i++) {
      const A = list[i];
      if (pairs.has(A) || leaders.has(A)) continue;
      const sideA = along(A);
      for (let j = i + 1; j < list.length; j++) {
        const B = list[j];
        if (pairs.has(B) || leaders.has(B)) continue;
        const sideB = along(B), plane = (sideA + sideB) / 2;
        // opposite sides of the model, far enough apart not to be one part on the plane, a plane near the model's centre
        if (Math.abs(plane - offset) > planeSlack || Math.abs(sideA - sideB) < tolerance * 8) continue;
        const match = matchMirror(worldOf(A), worldOf(B), A, B, a, plane, tolerance);
        if (match) { pairs.set(B, { leader: A, ...match }); leaders.add(A); break; }
      }
    }
  }
  // near pairs: no exact vertex map (a left door with four more triangles than the right, a pane meshed a little
  // differently), but the same shape: nearly every vertex of each has an image in the other within the tolerance. The
  // follower then takes the leader's whole simplified geometry, mirrored (applyMirror), not just its indices.
  if (near) {
    const free = candidates.filter(w => !pairs.has(w) && !leaders.has(w));
    for (let i = 0; i < free.length; i++) {
      const A = free[i];
      if (pairs.has(A) || leaders.has(A)) continue;
      const sideA = along(A), matA = A.prim.getMaterial()?.getName() ?? '';
      for (let j = i + 1; j < free.length; j++) {
        const B = free[j];
        if (pairs.has(B) || leaders.has(B) || (B.prim.getMaterial()?.getName() ?? '') !== matA || Boolean(B.lamp) !== Boolean(A.lamp)) continue;
        const ta = A.source.length, tb = B.source.length;
        if (Math.abs(ta - tb) > 0.03 * Math.max(ta, tb)) continue;
        if (A.prim.listSemantics().slice().sort().join() !== B.prim.listSemantics().slice().sort().join() || A.prim.listTargets().length || B.prim.listTargets().length) continue;
        const sideB = along(B), plane = (sideA + sideB) / 2;
        if (Math.abs(plane - offset) > planeSlack || Math.abs(sideA - sideB) < tolerance * 8) continue;
        if (covered(worldOf(A).positions, worldOf(B).positions, a, plane, tolerance) < nearShare) continue;
        if (covered(worldOf(B).positions, worldOf(A).positions, a, plane, tolerance) < nearShare) continue;
        pairs.set(B, { leader: A, near: true, axis: a, plane: matchedPlane(worldOf(A).positions, worldOf(B).positions, a, plane, tolerance) });
        leaders.add(A);
        break;
      }
    }
  }
  return pairs;
}

/**
 * The mirror plane the matched points agree on: the median of the half-way points of each of `from`'s points and the
 * point of `to` nearest its mirror image. The centroid plane leans towards the side with extra geometry (a clip only one
 * door has); the median does not.
 */
function matchedPlane(from, to, axis, offset, tolerance) {
  const cells = new Map();
  for (let v = 0; v < to.length; v += 3) {
    const k = key(to[v], to[v + 1], to[v + 2], tolerance);
    if (!cells.has(k)) cells.set(k, []);
    cells.get(k).push(v);
  }
  const mids = [];
  for (let v = 0; v < from.length; v += 3) {
    const m = reflect([from[v], from[v + 1], from[v + 2]], axis, offset);
    const cx = Math.round(m[0] / tolerance), cy = Math.round(m[1] / tolerance), cz = Math.round(m[2] / tolerance);
    let best = -1, bestD = Infinity;
    for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) for (let dz = -1; dz <= 1; dz++) {
      for (const u of cells.get(`${cx + dx},${cy + dy},${cz + dz}`) ?? []) {
        const d = (to[u] - m[0]) ** 2 + (to[u + 1] - m[1]) ** 2 + (to[u + 2] - m[2]) ** 2;
        if (d < bestD) { bestD = d; best = u; }
      }
    }
    if (best < 0) continue;
    const pa = from[v] * axis[0] + from[v + 1] * axis[1] + from[v + 2] * axis[2], pb = to[best] * axis[0] + to[best + 1] * axis[1] + to[best + 2] * axis[2];
    mids.push((pa + pb) / 2);
  }
  if (!mids.length) return offset;
  mids.sort((x, y) => x - y);
  return mids[mids.length >> 1];
}

/** Share of `from`'s points whose mirror image lies within `tolerance` of one of `to`'s points. */
function covered(from, to, axis, offset, tolerance) {
  const grid = new Set();
  for (let v = 0; v < to.length; v += 3) grid.add(key(to[v], to[v + 1], to[v + 2], tolerance));
  let hit = 0;
  for (let v = 0; v < from.length; v += 3) {
    const m = reflect([from[v], from[v + 1], from[v + 2]], axis, offset);
    const cx = Math.round(m[0] / tolerance), cy = Math.round(m[1] / tolerance), cz = Math.round(m[2] / tolerance);
    let found = false;
    for (let dx = -1; dx <= 1 && !found; dx++) for (let dy = -1; dy <= 1 && !found; dy++) for (let dz = -1; dz <= 1 && !found; dz++) {
      if (grid.has(`${cx + dx},${cy + dy},${cz + dz}`)) found = true;
    }
    if (found) hit++;
  }
  return from.length ? hit / (from.length / 3) : 0;
}

/**
 * A near pair's follower takes the leader's final primitive (simplified, normals rebuilt) mirrored through the pair's plane
 * into its own node space: positions and normals reflected, tangents reflected with the handedness flipped, every other
 * attribute copied, each triangle's winding reversed (a reflection turns it inside out).
 */
export function applyMirror(doc, follower, leader, { axis, plane }) {
  const from = leader.prim, to = follower.prim;
  const lm = leader.users[0].getWorldMatrix(), fm = invert(follower.users[0].getWorldMatrix());
  const buffer = doc.getRoot().listBuffers()[0];
  const point = (x, y, z) => { const w = reflect(transformPoint(lm, x, y, z), axis, plane); return transformPoint(fm, w[0], w[1], w[2]); };
  const direction = (x, y, z) => {
    const w = [lm[0] * x + lm[4] * y + lm[8] * z, lm[1] * x + lm[5] * y + lm[9] * z, lm[2] * x + lm[6] * y + lm[10] * z];
    const d = w[0] * axis[0] + w[1] * axis[1] + w[2] * axis[2];
    const r = [w[0] - 2 * d * axis[0], w[1] - 2 * d * axis[1], w[2] - 2 * d * axis[2]];
    const o = [fm[0] * r[0] + fm[4] * r[1] + fm[8] * r[2], fm[1] * r[0] + fm[5] * r[1] + fm[9] * r[2], fm[2] * r[0] + fm[6] * r[1] + fm[10] * r[2]];
    const l = Math.hypot(o[0], o[1], o[2]) || 1;
    return [o[0] / l, o[1] / l, o[2] / l];
  };
  for (const semantic of from.listSemantics()) {
    const source = from.getAttribute(semantic), old = to.getAttribute(semantic);
    const array = source.getArray().slice();
    if (semantic === 'POSITION' || semantic === 'NORMAL' || semantic === 'TANGENT') {
      const size = source.getElementSize(), f = semantic === 'POSITION' ? point : direction;
      for (let i = 0; i < source.getCount(); i++) {
        const o = f(array[i * size], array[i * size + 1], array[i * size + 2]);
        array[i * size] = o[0]; array[i * size + 1] = o[1]; array[i * size + 2] = o[2];
        if (semantic === 'TANGENT') array[i * size + 3] = -array[i * size + 3];
      }
    }
    to.setAttribute(semantic, source.clone().setArray(array).setBuffer(buffer));
    if (old && !old.listParents().some(p => p.propertyType !== 'Root')) old.dispose();
  }
  const indices = from.getIndices().getArray(), flipped = indices.slice();
  for (let t = 0; t + 2 < flipped.length; t += 3) { flipped[t + 1] = indices[t + 2]; flipped[t + 2] = indices[t + 1]; }
  const oldIndex = to.getIndices();
  to.setIndices(from.getIndices().clone().setArray(flipped).setBuffer(buffer));
  if (oldIndex && !oldIndex.listParents().some(p => p.propertyType !== 'Root')) oldIndex.dispose();
}

function matchMirror(wa, wb, A, B, axis, offset, tolerance) {
  const countA = wa.positions.length / 3, countB = wb.positions.length / 3;
  const grid = new Map();
  for (let v = 0; v < countB; v++) {
    const k = key(wb.positions[v * 3], wb.positions[v * 3 + 1], wb.positions[v * 3 + 2], tolerance);
    if (!grid.has(k)) grid.set(k, []);
    grid.get(k).push(v);
  }
  // B's vertices within `tolerance` of each of A's mirrored vertices (several copies of one point: hard edges, UV seams)
  const near = new Array(countA);
  for (let v = 0; v < countA; v++) {
    const m = reflect([wa.positions[v * 3], wa.positions[v * 3 + 1], wa.positions[v * 3 + 2]], axis, offset);
    const cx = Math.round(m[0] / tolerance), cy = Math.round(m[1] / tolerance), cz = Math.round(m[2] / tolerance);
    const list = [];
    let best = Infinity;
    for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) for (let dz = -1; dz <= 1; dz++) {
      for (const u of grid.get(`${cx + dx},${cy + dy},${cz + dz}`) ?? []) {
        const d = Math.hypot(wb.positions[u * 3] - m[0], wb.positions[u * 3 + 1] - m[1], wb.positions[u * 3 + 2] - m[2]);
        if (d <= tolerance) { list.push([u, d]); best = Math.min(best, d); }
      }
    }
    if (!list.length) return null; // a point with no mirror image: not a pair
    // the nearest image and its copies (hard edges, UV seams share the point); farther vertices within the tolerance are
    // neighbours on a fine part, not images
    near[v] = list.filter(([, d]) => d <= best + Math.max(1e-6, tolerance * 0.05)).map(([u]) => u);
  }
  // triangles decide which copy a vertex maps to: each of A's triangles must meet one of B's on mirrored corners
  const s = B.source, byVertex = new Map();
  for (let t = 0; t < s.length; t += 3) for (let k = 0; k < 3; k++) {
    if (!byVertex.has(s[t + k])) byVertex.set(s[t + k], []);
    byVertex.get(s[t + k]).push(t);
  }
  const map = new Int32Array(countA).fill(-1);
  const src = A.source;
  let same = 0, reversed = 0, missing = 0;
  for (let t = 0; t < src.length; t += 3) {
    const [a, b, c] = [src[t], src[t + 1], src[t + 2]];
    const nb = new Set(near[b]), nc = new Set(near[c]);
    let hit = null;
    for (const x of near[a]) {
      for (const u of byVertex.get(x) ?? []) {
        const tri = [s[u], s[u + 1], s[u + 2]], r = tri.indexOf(x);
        const y1 = tri[(r + 1) % 3], z1 = tri[(r + 2) % 3];
        if (nb.has(y1) && nc.has(z1)) { hit = [x, y1, z1, false]; break; }
        if (nb.has(z1) && nc.has(y1)) { hit = [x, z1, y1, true]; break; }
      }
      if (hit) break;
    }
    if (!hit) { missing++; continue; }
    const [x, y, z, rev] = hit;
    for (const [v, u] of [[a, x], [b, y], [c, z]]) {
      if (map[v] >= 0 && map[v] !== u) return null; // one vertex would need two images: not a clean mirror
      map[v] = u;
    }
    if (rev) reversed++; else same++;
  }
  if (missing > src.length / 3 * 0.01 || same === reversed) return null;
  for (let v = 0; v < countA; v++) if (map[v] < 0) map[v] = near[v][0];
  return { map: Uint32Array.from(map), reverse: reversed > same };
}

/** The leader's simplified indices carried over to the follower. */
export function mirrorIndices(indices, { map, reverse }) {
  const out = new Uint32Array(indices.length);
  for (let t = 0; t < indices.length; t += 3) {
    out[t] = map[indices[t]];
    out[t + 1] = map[indices[reverse ? t + 2 : t + 1]];
    out[t + 2] = map[indices[reverse ? t + 1 : t + 2]];
  }
  return out;
}
