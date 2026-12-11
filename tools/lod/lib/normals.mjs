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
