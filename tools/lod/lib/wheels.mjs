// Wheels for the shell: a tyre is a ring, and a ring collapsed by a simplifier turns into a lumpy polygon long before its budget
// is spent. These rebuild it from its own cross-section with as many segments as the level can pay for.
//   ring   the tyre, lathed from the outline of the model's tyre
//   disc   a dark plate behind the spokes (both sides), which hides the barrel, the brake and the open axle behind it
//   hub    a small cap over the rim's bore
//   cap    far levels: the rim as one fan whose sectors alternate metal and dark, as many as the wheel has spokes
// Axles run along x (the model faces +z). A wheel's outer face is the one away from the model's middle.
import { normalize } from './math.mjs';

/** The wheels of a tyre triangle list, one per cluster: { centre, side, radius, bore, profile: [[x, r]...] from the outer bead over the tread to the inner one }. */
export function findWheels(tyres, { rimPart = 10, discPart = 1, dishM = 0.075 } = {}) {
  const clusters = new Map(), p = tyres.positions;
  for (let t = 0; t < tyres.part.length; t++) {
    const o = t * 9, key = `${p[o] < 0 ? 'a' : 'b'}${p[o + 2] < 0 ? 'a' : 'b'}`;
    if (!clusters.has(key)) clusters.set(key, { points: [], part: tyres.part[t] });
    for (let c = 0; c < 9; c += 3) clusters.get(key).points.push([p[o + c], p[o + c + 1], p[o + c + 2]]);
  }
  return [...clusters.values()].map(({ points, part }) => {
    const lo = [0, 1, 2].map(k => points.reduce((m, q) => Math.min(m, q[k]), Infinity)), hi = [0, 1, 2].map(k => points.reduce((m, q) => Math.max(m, q[k]), -Infinity));
    const centre = lo.map((v, k) => (v + hi[k]) / 2), side = Math.sign(centre[0]) || 1;
    const section = points.map(q => [(q[0] - centre[0]) * side, Math.hypot(q[1] - centre[1], q[2] - centre[2])]); // x grows outwards
    const hull = outline(section), bore = Math.min(...section.map(s => s[1]));
    return { centre, side, radius: Math.max(...section.map(s => s[1])), bore, half: (hi[0] - lo[0]) / 2, profile: hull, part, rimPart, discPart, dishM };
  });
}

/** The convex outline of the cross-section, from the lowest outer point over the tread to the lowest inner one. */
function outline(section) {
  const pts = [...new Map(section.map(([x, r]) => [`${x.toFixed(4)},${r.toFixed(4)}`, [x, r]])).values()].sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  const turn = (o, a, b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
  const half = list => { const h = []; for (const q of list) { while (h.length > 1 && turn(h[h.length - 2], h[h.length - 1], q) <= 0) h.pop(); h.push(q); } return h; };
  const lower = half(pts), upper = half(pts.slice().reverse()); // counter-clockwise: lower runs inner to outer, upper back over the tread
  const ring = [...lower.slice(0, -1), ...upper.slice(0, -1)];
  const low = (from, sign) => ring.reduce((best, q, i) => (sign * q[0] > 0 && (best < 0 || q[1] < ring[best][1]) ? i : best), from);
  const a = low(-1, 1), b = low(-1, -1), out = [];
  for (let i = a; ; i = (i + 1) % ring.length) { out.push(ring[i]); if (i === b) break; }
  return out;
}

/** Drops the points that change the outline least until `count` are left; the ends stay. */
function thin(profile, count) {
  const p = profile.slice();
  while (p.length > count) {
    let best = 1, least = Infinity;
    for (let i = 1; i < p.length - 1; i++) { const a = Math.abs((p[i][0] - p[i - 1][0]) * (p[i + 1][1] - p[i - 1][1]) - (p[i][1] - p[i - 1][1]) * (p[i + 1][0] - p[i - 1][0])); if (a < least) { least = a; best = i; } }
    p.splice(best, 1);
  }
  return p;
}

const spot = (w, x, r, a) => [w.centre[0] + w.side * x, w.centre[1] + r * Math.sin(a), w.centre[2] + r * Math.cos(a)];

/** The tyre: `segments` round, `bands` across. */
export function wheelRing(w, { segments = 24, bands = 4 } = {}) {
  const profile = thin(w.profile, bands + 1), positions = [], normals = [], part = [], index = [];
  const slope = profile.slice(1).map((q, i) => normalize([q[1] - profile[i][1], -(q[0] - profile[i][0]), 0])).map(n => [n[0], n[1]]); // outward normal of each band, (x, r)
  profile.forEach(([x, r], i) => {
    const a = slope[Math.max(0, i - 1)], b = slope[Math.min(slope.length - 1, i)], n = normalize([a[0] + b[0], a[1] + b[1], 0]);
    for (let s = 0; s < segments; s++) { const t = (s / segments) * Math.PI * 2; positions.push(...spot(w, x, r, t)); normals.push(n[0] * w.side, n[1] * Math.sin(t), n[1] * Math.cos(t)); part.push(w.part); }
  });
  for (let i = 0; i < profile.length - 1; i++) for (let s = 0; s < segments; s++) {
    const a = i * segments + s, b = i * segments + ((s + 1) % segments), c = a + segments, d = b + segments;
    index.push(...(w.side > 0 ? [a, b, d, a, d, c] : [a, d, b, a, c, d]));
  }
  return outwards({ positions, normals, part, index });
}

/**
 * The plate behind the spokes, both sides, `dishM` inside the tyre's outer face. It reaches to just under the tread: a low tyre
 * has so little wall that a camera past the wheel's corner would look over a smaller plate's edge and out through the far side.
 */
export function wheelDisc(w, { segments = 24 } = {}) {
  const positions = [], normals = [], part = [], index = [], n = Math.max(8, Math.round(segments / 2));
  for (const s of [1, -1]) {
    const base = part.length;
    for (let i = 0; i < n; i++) { positions.push(...spot(w, w.half - w.dishM - (s < 0 ? 0.002 : 0), w.radius * 0.96, (i / n) * Math.PI * 2)); normals.push(s * w.side, 0, 0); part.push(w.discPart); }
    for (let i = 1; i < n - 1; i++) index.push(base, base + i, base + i + 1);
  }
  return outwards({ positions, normals, part, index });
}

/** A cap over the bore of a rim, `hubM` in radius: a collapse leaves the round hole there as a ragged dark diamond. It stands on what the rim has round it. */
export function wheelHub(w, rim, { hubM = 0.045, segments = 10 } = {}) {
  let x = -Infinity;
  for (let i = 0; i < rim.positions.length; i += 3) if (Math.hypot(rim.positions[i + 1] - w.centre[1], rim.positions[i + 2] - w.centre[2]) < hubM * 1.5) x = Math.max(x, (rim.positions[i] - w.centre[0]) * w.side);
  const positions = [], normals = [], part = [], index = [], n = Math.max(6, Math.min(segments, 12));
  if (x === -Infinity) return { positions, normals, part, index };
  positions.push(...spot(w, x + 0.006, 0, 0)); normals.push(w.side, 0, 0); part.push(w.rimPart);
  for (let i = 0; i < n; i++) { const a = (i / n) * Math.PI * 2; positions.push(...spot(w, x + 0.001, hubM, a)); normals.push(...normalize([w.side, 0.35 * Math.sin(a), 0.35 * Math.cos(a)])); part.push(w.rimPart); index.push(0, 1 + i, 1 + ((i + 1) % n)); }
  return outwards({ positions, normals, part, index });
}

/** The rim of a far level: a fan with a metal sector per spoke. Its edge lies inside the tyre's wall, or a slanting view looks in between the two. */
export function wheelCap(w, { spokes = 5, segments = 14 } = {}) {
  const positions = [], normals = [], part = [], index = [], n = Math.max(segments, spokes * 2), x = w.profile[0][0] - 0.012, r = (w.bore + w.radius) / 2;
  for (let i = 0; i < n; i++) {
    const p = Math.floor(((i + 0.5) / n) * spokes * 2) % 2 ? w.discPart : w.rimPart, base = part.length;
    for (const q of [spot(w, x - 0.015, 0, 0), spot(w, x, r, (i / n) * Math.PI * 2), spot(w, x, r, ((i + 1) / n) * Math.PI * 2)]) { positions.push(...q); normals.push(w.side, 0, 0); part.push(p); }
    index.push(base, base + 1, base + 2);
  }
  return outwards({ positions, normals, part, index });
}

/**
 * A dark block between the two wheels of each axle: what stands behind the gap between a tyre and its arch. `skin(side, y, z)`,
 * when given, is the x of the body's outermost surface there (null for none): the block stays `behindM` inside every panel it
 * reaches behind, since a side that tucks in towards the sill would otherwise let its corners through.
 */
export function wheelWells(wheels, { gapM = 0.18, drop = 0.3, skin = null, behindM = 0.03, openM = 0.2 } = {}) {
  const out = { positions: [], normals: [], part: [], index: [] };
  for (const left of wheels) for (const right of wheels) {
    if (left.side > 0 || right.side < 0 || Math.abs(left.centre[2] - right.centre[2]) > left.radius) continue;
    const r = Math.max(left.radius, right.radius), [, y] = left.centre, z = (left.centre[2] + right.centre[2]) / 2;
    const lo = [left.centre[0] - left.half + left.dishM + 0.01, y - r * drop, z - r - gapM], hi = [right.centre[0] + right.half - right.dishM - 0.01, y + r + 0.05, z + r + gapM];
    for (const [side, end] of skin ? [[-1, lo], [1, hi]] : []) {
      const face = end[0];
      for (let y = lo[1]; y <= hi[1] + 0.02; y += 0.02) for (let z = lo[2]; z <= hi[2] + 0.02; z += 0.02) { const x = skin(side, y, z); if (x !== null && (face - x) * side < openM && (end[0] - x) * side > -behindM) end[0] = x - side * behindM; }
    }
    for (let axis = 0; axis < 3; axis++) for (const s of [0, 1]) {
      const u = (axis + 1) % 3, v = (axis + 2) % 3, base = out.part.length;
      for (const [a, b] of [[0, 0], [1, 0], [1, 1], [0, 1]]) { const p = [0, 0, 0], n = [0, 0, 0]; p[axis] = s ? hi[axis] : lo[axis]; p[u] = a ? hi[u] : lo[u]; p[v] = b ? hi[v] : lo[v]; n[axis] = s ? 1 : -1; out.positions.push(...p); out.normals.push(...n); out.part.push(left.discPart); }
      out.index.push(base, base + 1, base + 2, base, base + 2, base + 3);
    }
  }
  return outwards(out);
}

/** Turns each triangle to the side its normals point to. */
function outwards(mesh) {
  const { positions: p, normals: n, index } = mesh;
  for (let t = 0; t < index.length; t += 3) {
    const [a, b, c] = [index[t] * 3, index[t + 1] * 3, index[t + 2] * 3];
    const e = [p[b] - p[a], p[b + 1] - p[a + 1], p[b + 2] - p[a + 2]], f = [p[c] - p[a], p[c + 1] - p[a + 1], p[c + 2] - p[a + 2]];
    const d = (e[1] * f[2] - e[2] * f[1]) * (n[a] + n[b] + n[c]) + (e[2] * f[0] - e[0] * f[2]) * (n[a + 1] + n[b + 1] + n[c + 1]) + (e[0] * f[1] - e[1] * f[0]) * (n[a + 2] + n[b + 2] + n[c + 2]);
    if (d < 0) [index[t + 1], index[t + 2]] = [index[t + 2], index[t + 1]];
  }
  return mesh;
}
