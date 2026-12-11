// Normal repair for simplified primitives.
//
// Simplification keeps the authored normal of every vertex it keeps, but the faces round that vertex are now far larger and
// can lean another way: on a curved panel the shading then runs in streaks across the long triangles (the paint's
// reflections show it most). The repair measures each kept vertex against the faces it now belongs to and, where the authored
// normal is off by more than `maxDeg`, replaces it with the area-weighted normal of those faces.
//
// Vertices at one position whose authored normals agree (within `smoothDeg`) are one smoothing group: a UV or material seam
// splits vertices without splitting the shading, so they share one repaired normal and no seam appears. Vertices whose normals
// disagree there (a hard edge) stay apart. Vertices within `maxDeg` keep their authored normal untouched.
const DEG = Math.PI / 180;

/**
 * @param {import('@gltf-transform/core').Primitive} prim a triangle primitive with float POSITION and NORMAL
 * @param {{ maxDeg?: number, smoothDeg?: number }} options
 * @returns {{ vertices: number, repaired: number, inverted: boolean } | null} null when the primitive has nothing to repair
 */
export function repairNormals(prim, { maxDeg = 25, smoothDeg = 45 } = {}) {
  const position = prim.getAttribute('POSITION'), normal = prim.getAttribute('NORMAL');
  if (!position || !normal || prim.getMode() !== 4 || normal.getComponentType() !== 5126) return null;
  const count = position.getCount();
  const indices = prim.getIndices()?.getArray() ?? Uint32Array.from({ length: count }, (_, i) => i);
  const p = position.getArray(), n = normal.getArray();
  const face = new Float64Array(count * 3);
  for (let t = 0; t + 2 < indices.length; t += 3) {
    const a = indices[t] * 3, b = indices[t + 1] * 3, c = indices[t + 2] * 3;
    const ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2];
    const vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
    const x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx; // |cross| = 2 x area: area weighting
    for (const i of [a, b, c]) { face[i] += x; face[i + 1] += y; face[i + 2] += z; }
  }
  // A primitive wound the other way round (its faces face away from its normals overall) is compared with flipped faces.
  let agree = 0;
  for (let i = 0; i < count * 3; i += 3) agree += Math.sign(face[i] * n[i] + face[i + 1] * n[i + 1] + face[i + 2] * n[i + 2]);
  const sign = agree < 0 ? -1 : 1;
  // Smoothing groups: vertices at the same position with agreeing authored normals.
  const byPosition = new Map(), group = new Int32Array(count), sums = [];
  const cosSmooth = Math.cos(smoothDeg * DEG);
  for (let v = 0; v < count; v++) {
    const key = `${p[v * 3]},${p[v * 3 + 1]},${p[v * 3 + 2]}`;
    const list = byPosition.get(key) ?? [];
    let found = -1;
    for (const g of list) {
      const r = sums[g].rep;
      if (n[r] * n[v * 3] + n[r + 1] * n[v * 3 + 1] + n[r + 2] * n[v * 3 + 2] >= cosSmooth) { found = g; break; }
    }
    if (found < 0) { found = sums.length; sums.push({ rep: v * 3, x: 0, y: 0, z: 0 }); list.push(found); byPosition.set(key, list); }
    group[v] = found;
    sums[found].x += face[v * 3]; sums[found].y += face[v * 3 + 1]; sums[found].z += face[v * 3 + 2];
  }
  const cosMax = Math.cos(maxDeg * DEG);
  const out = Float32Array.from(n);
  let repaired = 0;
  for (let v = 0; v < count; v++) {
    const s = sums[group[v]], length = Math.hypot(s.x, s.y, s.z);
    if (!length) continue; // a vertex no triangle uses any more
    const fx = sign * s.x / length, fy = sign * s.y / length, fz = sign * s.z / length;
    const i = v * 3, nl = Math.hypot(n[i], n[i + 1], n[i + 2]) || 1;
    if ((n[i] * fx + n[i + 1] * fy + n[i + 2] * fz) / nl >= cosMax) continue;
    out[i] = fx; out[i + 1] = fy; out[i + 2] = fz;
    repaired++;
  }
  if (repaired) {
    // A fresh accessor: the authored one may still be read by another primitive.
    const fresh = normal.clone().setArray(out);
    prim.setAttribute('NORMAL', fresh);
    if (!normal.listParents().some(parent => parent.propertyType !== 'Root')) normal.dispose();
  }
  return { vertices: count, repaired, inverted: sign < 0 };
}

/** Unit face normals and corner angles of an indexed triangle list (degenerate faces get a zero normal). */
function faceFrames(p, indices) {
  const faces = indices.length / 3, normal = new Float64Array(faces * 3), area = new Float64Array(faces), angle = new Float64Array(indices.length);
  for (let f = 0; f < faces; f++) {
    const v = [indices[f * 3] * 3, indices[f * 3 + 1] * 3, indices[f * 3 + 2] * 3];
    const ux = p[v[1]] - p[v[0]], uy = p[v[1] + 1] - p[v[0] + 1], uz = p[v[1] + 2] - p[v[0] + 2];
    const vx = p[v[2]] - p[v[0]], vy = p[v[2] + 1] - p[v[0] + 1], vz = p[v[2] + 2] - p[v[0] + 2];
    const x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx, l = Math.hypot(x, y, z);
    if (l) { normal[f * 3] = x / l; normal[f * 3 + 1] = y / l; normal[f * 3 + 2] = z / l; }
    area[f] = l / 2;
    for (let k = 0; k < 3; k++) {
      const a = v[k], b = v[(k + 1) % 3], c = v[(k + 2) % 3];
      const ex = p[b] - p[a], ey = p[b + 1] - p[a + 1], ez = p[b + 2] - p[a + 2], gx = p[c] - p[a], gy = p[c + 1] - p[a + 1], gz = p[c + 2] - p[a + 2];
      const d = Math.hypot(ex, ey, ez) * Math.hypot(gx, gy, gz);
      angle[f * 3 + k] = d ? Math.acos(Math.max(-1, Math.min(1, (ex * gx + ey * gy + ez * gz) / d))) : 0;
    }
  }
  return { normal, area, angle };
}

/** Faces whose corner normals agree but whose winding points against them (see removeFlippedFaces). */
export const countFlippedFaces = (positions, normals, indices, { agreeDeg = 45, flipDeg = 120 } = {}) =>
  flippedFaces(positions, normals, indices, agreeDeg, flipDeg).reduce((a, v) => a + v, 0);

/** Per face: 1 when its three corner normals agree (within agreeDeg) and its winding points against them (beyond flipDeg). */
function flippedFaces(p, n, indices, agreeDeg, flipDeg) {
  const { normal: face } = faceFrames(p, indices);
  const cosAgree = Math.cos(agreeDeg * DEG), cosFlip = Math.cos(flipDeg * DEG);
  const out = new Uint8Array(indices.length / 3);
  for (let f = 0; f < out.length; f++) {
    const c = [indices[f * 3] * 3, indices[f * 3 + 1] * 3, indices[f * 3 + 2] * 3];
    let agree = true, mx = 0, my = 0, mz = 0;
    for (let i = 0; i < 3 && agree; i++) for (let j = i + 1; j < 3; j++) {
      if (n[c[i]] * n[c[j]] + n[c[i] + 1] * n[c[j] + 1] + n[c[i] + 2] * n[c[j] + 2] < cosAgree) { agree = false; break; }
    }
    for (const i of c) { mx += n[i]; my += n[i + 1]; mz += n[i + 2]; }
    const ml = Math.hypot(mx, my, mz) || 1;
    const fx = face[f * 3], fy = face[f * 3 + 1], fz = face[f * 3 + 2];
    if (agree && (fx || fy || fz) && (fx * mx + fy * my + fz * mz) / ml < cosFlip) out[f] = 1;
  }
  return out;
}

/**
 * Flipped faces after a simplification: a triangle whose three authored corner normals agree with each other (a smooth
 * stretch of surface, within `agreeDeg`) but whose own winding points against them (more than `flipDeg` off) has been
 * folded over by a collapse. It shows as a dark notch or a hole (culled from the front) and is never what the source
 * looked like, so it is removed. Hems and thin edges, where authored normals disagree, are left alone. With `source`
 * (the indices before simplification, into the same vertices), a primitive whose source already has such faces (over 1%:
 * normals authored against the winding, double-sided cards) is left alone too.
 * Returns the number of triangles removed (the primitive gets a fresh index accessor when any are).
 */
export function removeFlippedFaces(prim, { agreeDeg = 45, flipDeg = 120, source = null } = {}) {
  const position = prim.getAttribute('POSITION'), normal = prim.getAttribute('NORMAL'), index = prim.getIndices();
  if (!position || !normal || !index || prim.getMode() !== 4) return 0;
  const p = position.getArray(), n = normal.getArray(), indices = index.getArray();
  if (!(p instanceof Float32Array) || !(n instanceof Float32Array)) return 0;
  if (source) {
    const before = flippedFaces(p, n, source, agreeDeg, flipDeg).reduce((a, v) => a + v, 0);
    if (before > Math.max(1, 0.01 * source.length / 3)) return 0;
  }
  const flipped = flippedFaces(p, n, indices, agreeDeg, flipDeg);
  const keep = [];
  let removed = 0;
  for (let f = 0; f < flipped.length; f++) {
    if (flipped[f]) { removed++; continue; }
    keep.push(indices[f * 3], indices[f * 3 + 1], indices[f * 3 + 2]);
  }
  if (removed && keep.length) prim.setIndices(index.clone().setArray(new (indices.constructor)(keep)));
  return keep.length ? removed : 0; // never empty a primitive here
}

/**
 * Normals for a simplified primitive, split by crease angle. Simplification keeps every surviving vertex's authored LOD0
 * normal, which is right while the coarser faces still lie along it and wrong where a collapse tilted them: the panel then
 * shades against its own facets (dark folds, light streaks, "inverted" faces whose corners all point away).
 *
 * Per position (UV-seam and hard-edge copies of one point together): when every corner there is within `keepDeg` of its
 * face, the authored normals stay (a smooth LOD0 surface keeps its smooth shading). Otherwise the corners are grouped by
 * crease: a face joins a group whose normal is within `creaseDeg` of its own, and each group gets the angle-weighted normal
 * of its faces. A vertex whose corners fall in two groups is split (a copy with every attribute, the other normal), so the
 * fold is shaded as the hard edge it now is. Every corner then lies within `creaseDeg` of its face (or `keepDeg` where the
 * authored normal stayed). Primitives with morph targets are left to repairNormals.
 * Returns { vertices, repaired, split } or null when the primitive has no float normals.
 */
export function rebuildNormals(prim, { keepDeg = 25, creaseDeg = 40, clamp = false } = {}) {
  const position = prim.getAttribute('POSITION'), normal = prim.getAttribute('NORMAL'), index = prim.getIndices();
  if (!position || !normal || !index || prim.getMode() !== 4 || normal.getComponentType() !== 5126 || prim.listTargets().length) return null;
  const p = position.getArray(), n = normal.getArray(), indices = index.getArray();
  if (!(p instanceof Float32Array)) return null;
  const count = position.getCount();
  const frames = faceFrames(p, indices), angle = frames.angle;
  let face = frames.normal;
  // a primitive wound against its normals throughout (an inverted shell: the authored normals, not the winding, say
  // which way it faces) is compared with its flipped faces, as repairNormals does, so it is not turned inside out
  let facing = 0;
  for (let c = 0; c < indices.length; c++) {
    const v = indices[c] * 3, f = Math.floor(c / 3) * 3;
    facing += angle[c] * (n[v] * face[f] + n[v + 1] * face[f + 1] + n[v + 2] * face[f + 2]);
  }
  if (facing < 0) face = face.map(x => -x);
  const cosKeep = Math.cos(keepDeg * DEG), cosCrease = Math.cos(creaseDeg * DEG);
  // corners per position
  const byPosition = new Map(), groupOf = new Int32Array(count);
  const groups = [];
  for (let v = 0; v < count; v++) {
    const key = `${p[v * 3]},${p[v * 3 + 1]},${p[v * 3 + 2]}`;
    let g = byPosition.get(key);
    if (g === undefined) { g = groups.length; groups.push([]); byPosition.set(key, g); }
    groupOf[v] = g;
  }
  for (let c = 0; c < indices.length; c++) groups[groupOf[indices[c]]].push(c);
  const outNormals = [];
  const extra = []; // [source vertex] per new vertex
  const corner = Uint32Array.from(indices);
  let repaired = 0, split = 0;
  const offFace = (v, f) => !(face[f] || face[f + 1] || face[f + 2]) ? false : n[v] * face[f] + n[v + 1] * face[f + 1] + n[v + 2] * face[f + 2] < cosKeep;
  // clamp: the corners already within keepDeg of their face keep the authored (LOD0) normal untouched; the others are
  // grouped by crease, and each group's normal is the authored one turned towards the group's faces only as far as it
  // takes to come within keepDeg of every one of them. The level then shades as LOD0 wherever it can, and nowhere is a
  // normal further off its face than keepDeg (no dark crumples), without the hard face-normal steps a full rebuild leaves.
  const clampCorners = corners => {
    const keep = new Set(), off = [];
    for (const c of corners) { if (offFace(indices[c] * 3, Math.floor(c / 3) * 3)) off.push(c); else keep.add(c); }
    const clusters = [];
    for (const c of off.sort((a, b) => angle[b] - angle[a])) {
      const f = Math.floor(c / 3) * 3, w = angle[c], v = indices[c] * 3;
      let home = null;
      for (const k of clusters) {
        const l = Math.hypot(k.x, k.y, k.z);
        if (l && (k.x * face[f] + k.y * face[f + 1] + k.z * face[f + 2]) / l >= cosCrease) { home = k; break; }
      }
      if (!home) { home = { x: 0, y: 0, z: 0, ax: 0, ay: 0, az: 0, corners: [] }; clusters.push(home); }
      home.x += face[f] * w; home.y += face[f + 1] * w; home.z += face[f + 2] * w;
      home.ax += n[v] * w; home.ay += n[v + 1] * w; home.az += n[v + 2] * w;
      home.corners.push(c);
    }
    const owned = new Set([...keep].map(c => indices[c]));
    let rep = 0, spl = 0;
    for (const k of clusters) {
      const cl = Math.hypot(k.x, k.y, k.z), al = Math.hypot(k.ax, k.ay, k.az);
      if (cl < 1e-12 && al < 1e-12) continue; // nothing to steer by: the corners keep their normals
      const ax = al >= 1e-12 ? k.ax / al : k.x / cl, ay = al >= 1e-12 ? k.ay / al : k.y / cl, az = al >= 1e-12 ? k.az / al : k.z / cl;
      const cx = cl >= 1e-12 ? k.x / cl : ax, cy = cl >= 1e-12 ? k.y / cl : ay, cz = cl >= 1e-12 ? k.z / cl : az;
      // the turn from the authored normal towards the faces; where the two are opposite the blend passes through zero, so
      // a blend shorter than 1e-3 takes the face normal
      const at = t => {
        const x = ax + (cx - ax) * t, y = ay + (cy - ay) * t, z = az + (cz - az) * t, l = Math.hypot(x, y, z);
        return l < 1e-3 ? [cx, cy, cz] : [x / l, y / l, z / l];
      };
      const fits = m => k.corners.every(c => { const f = Math.floor(c / 3) * 3; return !(face[f] || face[f + 1] || face[f + 2]) || m[0] * face[f] + m[1] * face[f + 1] + m[2] * face[f + 2] >= cosKeep; });
      let lo = 0, hi = 1;
      if (fits(at(0))) hi = 0; else for (let i = 0; i < 12; i++) { const mid = (lo + hi) / 2; if (fits(at(mid))) hi = mid; else lo = mid; }
      const [nx, ny, nz] = at(hi);
      const copies = new Map();
      for (const c of k.corners) {
        const v = indices[c];
        if (!owned.has(v)) { owned.add(v); copies.set(v, v); outNormals.push([v, nx, ny, nz]); rep++; continue; }
        let copy = copies.get(v);
        if (copy === undefined) { copy = count + extra.length; extra.push(v); copies.set(v, copy); outNormals.push([copy, nx, ny, nz]); spl++; }
        corner[c] = copy;
      }
    }
    return { repaired: rep, split: spl };
  };
  for (const corners of groups) {
    if (!corners.length) continue;
    let consistent = true;
    for (const c of corners) {
      const v = indices[c] * 3, f = Math.floor(c / 3) * 3;
      if (!(face[f] || face[f + 1] || face[f + 2])) continue;
      if (n[v] * face[f] + n[v + 1] * face[f + 1] + n[v + 2] * face[f + 2] < cosKeep) { consistent = false; break; }
    }
    if (consistent) continue;
    if (clamp) {
      const r = clampCorners(corners);
      repaired += r.repaired; split += r.split;
      continue;
    }
    // crease groups, heaviest corners first so a sliver does not seed a group
    const order = corners.slice().sort((a, b) => angle[b] - angle[a]);
    const clusters = [];
    for (const c of order) {
      const f = Math.floor(c / 3) * 3, w = angle[c];
      if (!(face[f] || face[f + 1] || face[f + 2])) { (clusters[0] ??= { x: 0, y: 0, z: 0, corners: [] }).corners.push(c); continue; }
      let home = null;
      for (const k of clusters) {
        const l = Math.hypot(k.x, k.y, k.z);
        if (l && (k.x * face[f] + k.y * face[f + 1] + k.z * face[f + 2]) / l >= cosCrease) { home = k; break; }
      }
      if (!home) { home = { x: 0, y: 0, z: 0, corners: [] }; clusters.push(home); }
      home.x += face[f] * w; home.y += face[f + 1] * w; home.z += face[f + 2] * w;
      home.corners.push(c);
    }
    // one normal per cluster; a vertex keeps the cluster of its heaviest corner, other clusters get a copy of it
    const owner = new Map(); // vertex -> cluster index
    clusters.forEach((k, ki) => {
      const l = Math.hypot(k.x, k.y, k.z);
      const nx = l ? k.x / l : 0, ny = l ? k.y / l : 1, nz = l ? k.z / l : 0;
      const copies = new Map(); // vertex -> new vertex for this cluster
      for (const c of k.corners) {
        const v = indices[c];
        if (!owner.has(v)) {
          owner.set(v, ki);
          outNormals.push([v, nx, ny, nz]);
          repaired++;
          continue;
        }
        if (owner.get(v) === ki) continue;
        let copy = copies.get(v);
        if (copy === undefined) { copy = count + extra.length; extra.push(v); copies.set(v, copy); outNormals.push([copy, nx, ny, nz]); split++; }
        corner[c] = copy;
      }
    });
  }
  if (!repaired && !split) return { vertices: count, repaired: 0, split: 0 };
  const total = count + extra.length;
  // every attribute grows by the copies (raw storage copied, so normalized / integer attributes stay exact)
  for (const semantic of prim.listSemantics()) {
    const accessor = prim.getAttribute(semantic);
    const raw = accessor.getArray(), size = accessor.getElementSize();
    const grown = new (raw.constructor)(total * size);
    grown.set(raw.subarray(0, count * size));
    extra.forEach((v, i) => grown.set(raw.subarray(v * size, v * size + size), (count + i) * size));
    if (semantic === 'NORMAL') for (const [v, x, y, z] of outNormals) { grown[v * 3] = x; grown[v * 3 + 1] = y; grown[v * 3 + 2] = z; }
    const fresh = accessor.clone().setArray(grown);
    prim.setAttribute(semantic, fresh);
    if (!accessor.listParents().some(parent => parent.propertyType !== 'Root')) accessor.dispose();
  }
  const IndexArray = total > 65535 ? Uint32Array : indices.constructor === Uint8Array ? Uint16Array : indices.constructor;
  prim.setIndices(index.clone().setArray(new IndexArray(corner)));
  return { vertices: total, repaired, split };
}

/**
 * Shading checks on any triangle primitive (float or quantized normals): the share of surface area whose stored vertex
 * normal is more than `offDeg` off the face it shades, and the faces whose corner normals all point away from them
 * ("inverted": they shade as if seen from behind). Returns { area, offArea, inverted, triangles }.
 */
export function shadingStats(positions, normals, indices, { offDeg = 60 } = {}) {
  const cosOff = Math.cos(offDeg * DEG);
  // per face: area and its three corners' cosines to the face normal as wound
  const faces = [];
  let facing = 0;
  for (let t = 0; t + 2 < indices.length; t += 3) {
    const a = indices[t] * 3, b = indices[t + 1] * 3, c = indices[t + 2] * 3;
    const ux = positions[b] - positions[a], uy = positions[b + 1] - positions[a + 1], uz = positions[b + 2] - positions[a + 2];
    const vx = positions[c] - positions[a], vy = positions[c + 1] - positions[a + 1], vz = positions[c + 2] - positions[a + 2];
    const x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx, l = Math.hypot(x, y, z);
    if (!l) continue;
    const d = [a, b, c].map(i => (normals[i] * x + normals[i + 1] * y + normals[i + 2] * z) / (l * (Math.hypot(normals[i], normals[i + 1], normals[i + 2]) || 1)));
    faces.push(l / 2, d[0], d[1], d[2]);
    facing += (l / 2) * (d[0] + d[1] + d[2]);
  }
  // a shell wound against its normals throughout is judged against its flipped faces (as repairNormals does): what
  // counts is a face that shades unlike the rest of its primitive
  const sign = facing < 0 ? -1 : 1;
  let area = 0, offArea = 0, inverted = 0;
  for (let f = 0; f < faces.length; f += 4) {
    const fa = faces[f];
    let sum = 0, off = 0;
    for (let k = 1; k <= 3; k++) { const d = sign * faces[f + k]; sum += d; if (d < cosOff) off++; }
    area += fa; offArea += fa * off / 3;
    if (sum < 0) inverted++;
  }
  return { area, offArea, inverted, triangles: indices.length / 3 };
}
