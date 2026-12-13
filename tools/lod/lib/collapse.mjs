// Quadric edge collapse for a closed skin with painted parts (`solid.mjs` contour): one vertex per position whatever the faces
// round it are painted, so the skin cannot open, and the outline between two parts is held by its own quadrics, so a window keeps
// its corners and a tail lamp does not shrink away. Vertices move to the point of least error (Garland and Heckbert 1997).
// meshoptimizer does the levels made from the model's own sheets; here it would have to treat every outline as a seam it may
// not cross, which stops it at twice the budget.

const tri = (p, a, b, c) => {
  const x = p[b] - p[a], y = p[b + 1] - p[a + 1], z = p[b + 2] - p[a + 2], u = p[c] - p[a], v = p[c + 1] - p[a + 1], w = p[c + 2] - p[a + 2];
  const n = [y * w - z * v, z * u - x * w, x * v - y * u], l = Math.hypot(n[0], n[1], n[2]);
  return { n: l > 0 ? [n[0] / l, n[1] / l, n[2] / l] : [0, 0, 0], area: l / 2 };
};

/** Paints every patch smaller than `minM2` in the part most of its border touches: specks the labelling left. */
export function despeckle(positions, index, facePart, minM2) {
  const part = facePart.slice();
  for (let round = 0; round < 3; round++) {
    const { of, patches } = findPatches(positions, index, part);
    const touch = patches.map(() => new Map());
    eachEdge(index, (t, o) => { if (of[t] !== of[o]) { const m = touch[of[t]]; m.set(part[o], (m.get(part[o]) ?? 0) + 1); const k = touch[of[o]]; k.set(part[t], (k.get(part[t]) ?? 0) + 1); } });
    let changed = 0;
    for (let t = 0; t < part.length; t++) { const id = of[t]; if (patches[id].area >= minM2 || !touch[id].size) continue; const to = [...touch[id]].sort((a, b) => b[1] - a[1])[0][0]; if (to !== part[t]) { part[t] = to; changed++; } }
    if (!changed) break;
  }
  return part;
}

/**
 * The skin without what never shows: patches of faces marked `unseen` that are at least `minM2` (smaller ones are closed over with
 * `fill`), and bodies smaller than `looseM2` in all (a drop of solid that hangs beside the model).
 */
export function trimUnseen(positions, index, facePart, unseen, { minM2 = 0.04, looseM2 = 0.01, fill = 1 } = {}) {
  const part = facePart.slice(), marks = Uint8Array.from(part, v => (v === unseen ? 1 : 0)), { of, patches } = findPatches(positions, index, marks);
  const drop = new Uint8Array(part.length);
  for (let t = 0; t < part.length; t++) if (marks[t]) { if (patches[of[t]].area >= minM2) drop[t] = 1; else part[t] = fill; }
  const rest = [...part.keys()].filter(t => !drop[t]), cut = list => Uint32Array.from(list.flatMap(t => [index[t * 3], index[t * 3 + 1], index[t * 3 + 2]]));
  const bodies = findPatches(positions, cut(rest), new Uint8Array(rest.length));
  const keep = rest.filter((_, i) => bodies.patches[bodies.of[i]].area >= looseM2);
  return { positions, index: cut(keep), part: Uint8Array.from(keep, t => part[t]) };
}

function eachEdge(index, visit) {
  const open = new Map();
  for (let i = 0; i < index.length; i++) { const t = (i / 3) | 0, a = index[i], b = index[t * 3 + ((i + 1) % 3)], k = a < b ? a * 4194304 + b : b * 4194304 + a; if (open.has(k)) visit(t, open.get(k), a, b); else open.set(k, t); }
}

/** Connected patches of one part: { of: patch per face, patches: [{ part, faces, area }] }. */
export function findPatches(positions, index, part) {
  const n = part.length, root = Int32Array.from({ length: n }, (_, i) => i), find = i => { while (root[i] !== i) i = root[i] = root[root[i]]; return i; };
  eachEdge(index, (t, o) => { if (part[t] === part[o]) root[find(t)] = find(o); });
  const of = new Int32Array(n), ids = new Map(), patches = [];
  for (let t = 0; t < n; t++) { const r = find(t); if (!ids.has(r)) { ids.set(r, patches.length); patches.push({ part: part[t], faces: 0, area: 0 }); } const p = patches[(of[t] = ids.get(r))]; p.faces++; p.area += tri(positions, index[t * 3] * 3, index[t * 3 + 1] * 3, index[t * 3 + 2] * 3).area; }
  return { of, patches };
}

/**
 * Collapses to `target` triangles. `outline` weighs the lines between parts (and open borders) against the surface, a metre of line as 250 cm2 of it; `partWeights`
 * can raise it per part id (lamps); `allow(face)` (nine numbers) can refuse a face. Returns { positions, index, part, errorM }, where errorM is the root of the largest mean squared distance.
 */
export function collapse({ positions, index, part }, target, { outline = 1.5, partWeights = {}, maxErrorM = 0.2, minTurn = 0.25, allow = null } = {}) {
  const p = Float64Array.from(positions), face = Int32Array.from(index), count = p.length / 3, faces = part.length;
  const { of, patches } = findPatches(p, face, part), left = patches.map(x => x.faces);
  const around = Array.from({ length: count }, () => new Set()), alive = new Uint8Array(faces).fill(1);
  for (let i = 0; i < face.length; i++) around[face[i]].add((i / 3) | 0);
  const Q = new Float64Array(count * 11); // the symmetric 4x4 and its weight
  const plane = (v, n, d, w) => { const o = v * 11; Q[o] += w * n[0] * n[0]; Q[o + 1] += w * n[0] * n[1]; Q[o + 2] += w * n[0] * n[2]; Q[o + 3] += w * n[0] * d; Q[o + 4] += w * n[1] * n[1]; Q[o + 5] += w * n[1] * n[2]; Q[o + 6] += w * n[1] * d; Q[o + 7] += w * n[2] * n[2]; Q[o + 8] += w * n[2] * d; Q[o + 9] += w * d * d; Q[o + 10] += w; };
  for (let t = 0; t < faces; t++) { const [a, b, c] = [face[t * 3], face[t * 3 + 1], face[t * 3 + 2]], { n, area } = tri(p, a * 3, b * 3, c * 3), d = -(n[0] * p[a * 3] + n[1] * p[a * 3 + 1] + n[2] * p[a * 3 + 2]); for (const v of [a, b, c]) plane(v, n, d, area / 3); }
  // outline edges: a plane through the edge, square to the surface
  const edges = new Map(), key = (a, b) => (a < b ? a * 4194304 + b : b * 4194304 + a);
  for (let t = 0; t < faces; t++) for (let k = 0; k < 3; k++) { const e = key(face[t * 3 + k], face[t * 3 + (k + 1) % 3]); if (!edges.has(e)) edges.set(e, []); edges.get(e).push(t); }
  const onLine = new Uint8Array(count);
  const lined = list => list.length === 1 || list.some(t => part[t] !== part[list[0]]);
  for (const [e, list] of edges) {
    if (!lined(list)) continue;
    const a = Math.floor(e / 4194304), b = e % 4194304, len = [p[b * 3] - p[a * 3], p[b * 3 + 1] - p[a * 3 + 1], p[b * 3 + 2] - p[a * 3 + 2]], l = Math.hypot(...len);
    onLine[a] = onLine[b] = 1;
    if (!l) continue;
    const weight = outline * Math.max(...list.map(t => partWeights[part[t]] ?? 1));
    for (const t of list) { const { n } = tri(p, face[t * 3] * 3, face[t * 3 + 1] * 3, face[t * 3 + 2] * 3), s = [(len[1] * n[2] - len[2] * n[1]) / l, (len[2] * n[0] - len[0] * n[2]) / l, (len[0] * n[1] - len[1] * n[0]) / l], d = -(s[0] * p[a * 3] + s[1] * p[a * 3 + 1] + s[2] * p[a * 3 + 2]); for (const v of [a, b]) plane(v, s, d, (weight * l * 0.025) / list.length); }
  }
  const stamp = new Int32Array(count), gone = new Uint8Array(count);
  const q = new Float64Array(11);
  const at = (x, y, z) => q[0] * x * x + 2 * q[1] * x * y + 2 * q[2] * x * z + 2 * q[3] * x + q[4] * y * y + 2 * q[5] * y * z + 2 * q[6] * y + q[7] * z * z + 2 * q[8] * z + q[9];
  const plan = (a, b) => { // the cheapest place for the joined vertex
    for (let k = 0; k < 11; k++) q[k] = Q[a * 11 + k] + Q[b * 11 + k];
    const A = [p[a * 3], p[a * 3 + 1], p[a * 3 + 2]], B = [p[b * 3], p[b * 3 + 1], p[b * 3 + 2]], M = A.map((v, k) => (v + B[k]) / 2), l = Math.hypot(B[0] - A[0], B[1] - A[1], B[2] - A[2]);
    const spots = [A, B, M];
    const r = q[10] * 1e-4, [a0, b0, d0, e0, f0, g0] = [q[0] + r, q[1], q[2], q[4] + r, q[5], q[7] + r]; // pulled slightly to the middle: a flat patch has no single answer
    const R = [-q[3] + r * M[0], -q[6] + r * M[1], -q[8] + r * M[2]], det = a0 * (e0 * g0 - f0 * f0) - b0 * (b0 * g0 - f0 * d0) + d0 * (b0 * f0 - e0 * d0);
    if (Math.abs(det) > 1e-30) {
      const s = [(R[0] * (e0 * g0 - f0 * f0) - b0 * (R[1] * g0 - f0 * R[2]) + d0 * (R[1] * f0 - e0 * R[2])) / det, (a0 * (R[1] * g0 - f0 * R[2]) - R[0] * (b0 * g0 - f0 * d0) + d0 * (b0 * R[2] - R[1] * d0)) / det, (a0 * (e0 * R[2] - R[1] * f0) - b0 * (b0 * R[2] - R[1] * d0) + R[0] * (b0 * f0 - e0 * d0)) / det];
      if (Math.hypot(s[0] - M[0], s[1] - M[1], s[2] - M[2]) < l * 1.5) spots.push(s);
    }
    const ranked = spots.map(s => ({ s, c: Math.max(0, at(...s)) })).sort((x, y) => x.c - y.c);
    return { spots: ranked, cost: ranked[0].c + q[10] * 1e-5 * l * l, mean: Math.sqrt(ranked[0].c / (q[10] || 1)), weight: q[10] };
  };
  // a binary heap of candidate edges; stale ones are recognised by their stamps
  const heap = [];
  const push = e => { let i = heap.length; heap.push(e); while (i) { const j = (i - 1) >> 1; if (heap[j].cost <= e.cost) break; heap[i] = heap[j]; i = j; } heap[i] = e; };
  const pop = () => { const top = heap[0], e = heap.pop(); if (heap.length) { let i = 0; for (;;) { let j = i * 2 + 1; if (j >= heap.length) break; if (j + 1 < heap.length && heap[j + 1].cost < heap[j].cost) j++; if (heap[j].cost >= e.cost) break; heap[i] = heap[j]; i = j; } heap[i] = e; } return top; };
  const offer = (a, b) => push({ a, b, ...plan(a, b), sa: stamp[a], sb: stamp[b] });
  const ring = v => { const s = new Set(); for (const t of around[v]) for (let k = 0; k < 3; k++) if (face[t * 3 + k] !== v) s.add(face[t * 3 + k]); return s; };
  const fits = (a, b, to, turn, sliver) => {
    const c = new Float64Array(9);
    for (const [v, other] of [[a, b], [b, a]]) for (const t of around[v]) {
      if (around[other].has(t)) continue;
      const i = [face[t * 3], face[t * 3 + 1], face[t * 3 + 2]], old = tri(p, i[0] * 3, i[1] * 3, i[2] * 3), k = i.indexOf(v) * 3;
      for (let j = 0; j < 3; j++) for (let m = 0; m < 3; m++) c[j * 3 + m] = p[i[j] * 3 + m];
      for (let m = 0; m < 3; m++) c[k + m] = to[m];
      const fresh = tri(c, 0, 3, 6), longest = Math.max(Math.hypot(c[0] - c[3], c[1] - c[4], c[2] - c[5]), Math.hypot(c[3] - c[6], c[4] - c[7], c[5] - c[8]), Math.hypot(c[6] - c[0], c[7] - c[1], c[8] - c[2]));
      if (old.area > 1e-10 && fresh.n[0] * old.n[0] + fresh.n[1] * old.n[1] + fresh.n[2] * old.n[2] < turn) return false;
      if (fresh.area < longest * longest * sliver && fresh.area < old.area) return false;
      if (allow && !allow(c)) return false;
    }
    return true;
  };
  let now = faces, errorM = 0;
  // a refused edge is offered again once the rest is done, under looser rules: how far a face may turn, how thin it may be
  for (const [turn, sliver] of [[minTurn, 0.012], [minTurn, 0.006], [0.05, 0.003], [-0.2, 0.001]]) {
    for (let before = Infinity; now > target && now < before;) {
      before = now;
      heap.length = 0;
      const seen = new Set();
      for (let t = 0; t < faces; t++) if (alive[t]) for (let k = 0; k < 3; k++) { const a = face[t * 3 + k], b = face[t * 3 + (k + 1) % 3], e = key(a, b); if (!seen.has(e)) { seen.add(e); offer(a, b); } }
      while (now > target && heap.length) {
        const { a, b, spots, mean, weight, sa, sb } = pop();
        if (gone[a] || gone[b] || stamp[a] !== sa || stamp[b] !== sb) continue;
        if (mean > maxErrorM) break;
        const shared = [...around[a]].filter(t => around[b].has(t));
        if (!shared.length || shared.length > 2) continue;
        if (onLine[a] && onLine[b] && shared.length === 2 && part[shared[0]] === part[shared[1]]) continue; // joins two outlines across a panel
        const last = new Map(); // a patch keeps its last face
        for (const t of shared) last.set(of[t], (last.get(of[t]) ?? 0) + 1);
        if ([...last].some(([patch, n]) => left[patch] <= n)) continue;
        const ra = ring(a), rb = ring(b);
        let common = 0;
        for (const v of ra) if (rb.has(v)) common++;
        if (common !== shared.length) continue;
        const place = spots.find(({ s }) => fits(a, b, s, turn, sliver));
        if (!place || Math.sqrt(place.c / (weight || 1)) > maxErrorM) continue;
        // the best place may fold a face over while the next one is far worse: it waits for its own turn, or it pulls a spike into an outline
        if (place !== spots[0]) { push({ a, b, spots: spots.slice(spots.indexOf(place)), cost: place.c + weight * 1e-9, mean: Math.sqrt(place.c / (weight || 1)), weight, sa, sb }); continue; }
        for (const t of shared) { alive[t] = 0; left[of[t]]--; now--; for (let k = 0; k < 3; k++) around[face[t * 3 + k]].delete(t); }
        for (const t of around[b]) { for (let k = 0; k < 3; k++) if (face[t * 3 + k] === b) face[t * 3 + k] = a; around[a].add(t); }
        for (let k = 0; k < 11; k++) Q[a * 11 + k] += Q[b * 11 + k];
        for (let k = 0; k < 3; k++) p[a * 3 + k] = place.s[k];
        onLine[a] |= onLine[b]; gone[b] = 1; stamp[a]++; around[b].clear();
        errorM = Math.max(errorM, mean);
        for (const v of ring(a)) offer(a, v);
      }
    }
    if (now <= target) break;
  }
  const map = new Map(), out = { positions: [], index: [], part: [], errorM };
  for (let t = 0; t < faces; t++) if (alive[t]) { for (let k = 0; k < 3; k++) { const v = face[t * 3 + k]; if (!map.has(v)) { map.set(v, map.size); out.positions.push(p[v * 3], p[v * 3 + 1], p[v * 3 + 2]); } out.index.push(map.get(v)); } out.part.push(part[t]); }
  return out;
}
