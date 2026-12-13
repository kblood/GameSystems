// Needle triangles: long ones a hair wide. A simplifier leaves them where a run of outline points collapsed onto one line. They
// cost a triangle, and their normal is noise, so one right across a bumper is drawn as a dark scratch. Turning the long edge
// they share with a neighbour round (the pair A B C + B A D becomes C A D + D B C) does away with them: C lies on the edge but
// for the needle's height, so the surface moves by less than that.
import { cross } from './math.mjs';

const face = (p, a, b, c) => {
  const u = [p[b * 3] - p[a * 3], p[b * 3 + 1] - p[a * 3 + 1], p[b * 3 + 2] - p[a * 3 + 2]], v = [p[c * 3] - p[a * 3], p[c * 3 + 1] - p[a * 3 + 1], p[c * 3 + 2] - p[a * 3 + 2]];
  const n = cross(u, v), twice = Math.hypot(...n), longest = Math.max(Math.hypot(...u), Math.hypot(...v), Math.hypot(u[0] - v[0], u[1] - v[1], u[2] - v[2]));
  return { n: twice > 0 ? n.map(x => x / twice) : [0, 0, 0], height: longest > 0 ? twice / longest : 0, longest };
};

/**
 * Turns the long edges of needles narrower than `heightM` and `ratio` times their length, while that makes the thinner of the
 * two triangles wider and folds neither over. `index` is edited in place. Returns how many edges were turned.
 */
export function turnNeedles(positions, index, { heightM = 0.004, ratio = 0.04, rounds = 8 } = {}) {
  const key = (a, b) => a * 4194304 + b;
  let turned = 0;
  for (let round = 0; round < rounds; round++) {
    const open = new Map(), crowded = new Set(); // directed edge -> triangle
    for (let i = 0; i < index.length; i++) { const t = (i / 3) | 0, k = key(index[i], index[t * 3 + ((i + 1) % 3)]); if (open.has(k)) crowded.add(k); else open.set(k, t); }
    const done = new Uint8Array(index.length / 3);
    let now = 0;
    for (let t = 0; t < done.length; t++) {
      if (done[t]) continue;
      const own = face(positions, index[t * 3], index[t * 3 + 1], index[t * 3 + 2]);
      if (own.height > Math.min(heightM, own.longest * ratio)) continue;
      const length = k => { const a = index[t * 3 + k] * 3, b = index[t * 3 + (k + 1) % 3] * 3; return Math.hypot(positions[a] - positions[b], positions[a + 1] - positions[b + 1], positions[a + 2] - positions[b + 2]); };
      const k = [0, 1, 2].reduce((m, j) => (length(j) > length(m) ? j : m), 0);
      const a = index[t * 3 + k], b = index[t * 3 + (k + 1) % 3], c = index[t * 3 + (k + 2) % 3], o = open.get(key(b, a));
      if (o === undefined || done[o] || o === t || crowded.has(key(a, b)) || crowded.has(key(b, a))) continue;
      const d = [0, 1, 2].map(j => index[o * 3 + j]).find(v => v !== a && v !== b);
      if (d === c || open.has(key(c, d)) || open.has(key(d, c))) continue;
      const other = face(positions, b, a, d), one = face(positions, c, a, d), two = face(positions, d, b, c);
      const along = f => f.n[0] * other.n[0] + f.n[1] * other.n[1] + f.n[2] * other.n[2];
      if (Math.min(one.height, two.height) <= own.height || along(one) < 0.8 || along(two) < 0.8) continue;
      index.set([c, a, d], t * 3); index.set([d, b, c], o * 3);
      done[t] = done[o] = 1; now++;
    }
    turned += now;
    if (!now) break;
  }
  return turned;
}
