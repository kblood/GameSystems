// The exterior shell: a full model turned into ONE mesh per level that only holds what can be seen from outside, for things drawn
// many at a time with one material (traffic cars, parked cars, crowds of props). Where `build.mjs` keeps nodes, materials and
// cavities because doors open and wheels turn, the shell has one index buffer, a small part id per vertex (what the engine's
// shader tells paint from glass by), and every triangle wound towards the outside, so it is closed with back faces culled.
//
//   1. collect   every drawn triangle in world space, with a part id from the spec's rules
//   2. wheels    tyres become lathed rings (round at any budget) and a dark disc stands behind the spokes (`wheels.mjs`)
//   3. line      a dark closed skin a few centimetres inside the body (`solid.mjs`), so a gap between two panels shows a dark
//                shut line, never the street behind the car
//   4. see       an id buffer from a ring of outside cameras: triangles nothing shows are dropped, a triangle that shows its
//                back is turned round, and one that shows both sides (a thin flap) gets a twin
//   5. reduce    'collapse': meshoptimizer on one vertex per position and part, so a part's outline collapses together with its
//                neighbour's. 'wrap' (far levels): the body's solid as one closed contour with the parts painted on, reduced the
//                same way; sheets with gaps between them tear at a thousand triangles, a closed body cannot
//   6. normals   each corner takes the authored normal that fits its new faces, held to within `maxNormalDeg` of them
//   7. check     `coverage.mjs`: every inspection view against the full model, back faces culled. A lost panel fails the build.
import { bounds as boundsOf, compareCoverage, covers, frame, rasterize, referenceViews } from './coverage.mjs';
import { drawnNodes, floats, transformPoint } from './inspect.mjs';
import { matcher } from './hints.mjs';
import { cross, dot, normalize } from './math.mjs';
import { collapse, despeckle, trimUnseen } from './collapse.mjs';
import { contour, erode, labelFaces, look, outside, settle, solidGrid, staysInside, straighten } from './solid.mjs';
import { turnNeedles } from './needles.mjs';
import { findWheels, wheelRing, wheelDisc, wheelHub, wheelCap, wheelWells } from './wheels.mjs';

export const SHELL_DEFAULTS = Object.freeze({
  hidden: ['CargoVolume', '__*'], defaultPart: 1, parts: [], move: [], wheels: null,
  see: { azimuths: 24, elevations: [-3, 6, 18, 34, 56], metresPerPixel: 0.005, minPixels: 3, minShare: 0.12, minViews: 0.25, twinShare: 0.2, judgePixels: 6, sheetCos: 0.985, throughPixels: 4 },
  liner: { cellM: 0.025, closeM: 0.01, steps: 1, triangles: 480, part: 1 },
  wrap: { cellM: 0.025, closeM: 0.025, speckM2: 0.002 }, outline: [0.7, 1.5, 3], partWeights: {},
  errorM: 0.004, maxErrorM: 0.12, flags: ['Prune', 'Permissive'], normalWeight: [0.1, 0.2, 0.35, 0.6], creaseDeg: 42, maxNormalDeg: 38, nearM: 0.006,
  coverage: { metresPerPixel: 0.02, depthM: 0.08, edgePx: 2, stepM: 0.05, maxLostPct: 1, maxPieceCm2: 60, maxThroughCm2: 120 },
});

const merge = (a, b) => Object.fromEntries(Object.keys({ ...a, ...b }).map(k => [k, b?.[k] === undefined ? a[k] : a[k] && typeof a[k] === 'object' && !Array.isArray(a[k]) ? merge(a[k], b[k]) : b[k]]));

/**
 * A shell spec with the defaults filled in. Rules: `{ part, node?, material?, front?, rear?, within? }`, the first that fits wins;
 * `within: [[x, y, z], [x, y, z]]` takes the triangles with all three corners in the box (body-coloured sheet inside a wheel arch).
 * `move`: `{ node?, material?, within: [[x, y, z], [x, y, z]], by: [x, y, z] }` shifts the model's own points that stand wrong
 * (a spike in a bumper's edge) before anything is measured, so the level and the reference both have them right.
 */
export function resolveShellSpec(raw = {}) {
  const spec = merge(SHELL_DEFAULTS, raw);
  if (!Array.isArray(raw.levels) || !raw.levels.length) throw new Error('shell spec: levels[] is required (each { name, triangles })');
  for (const [i, l] of raw.levels.entries()) if (!(l.triangles > 0)) throw new Error(`shell spec: levels[${i}].triangles must be a positive number`);
  for (const [i, m] of spec.move.entries()) if (![m.within?.[0], m.within?.[1], m.by].every(v => v?.length === 3 && v.every(Number.isFinite))) throw new Error(`shell spec: move[${i}] needs within [[x, y, z], [x, y, z]] and by [x, y, z]`);
  for (const [i, r] of spec.parts.entries()) if (r.within !== undefined && ![r.within?.[0], r.within?.[1]].every(v => v?.length === 3 && v.every(Number.isFinite))) throw new Error(`shell spec: parts[${i}].within must be [[x, y, z], [x, y, z]]`);
  for (const r of [...spec.parts, ...spec.move, ...(spec.wheels ? [{ node: spec.wheels.node }, { node: spec.wheels.tyre }] : [])]) for (const key of ['node', 'material']) if (r[key] !== undefined && !matcher(r[key])) throw new Error(`shell spec: bad pattern ${r[key]}`);
  return spec;
}

/** Step 1. World-space triangles of a gltf-transform document with a part id and a group each: 0 body, 1 wheel metal, 2 tyre. */
export function collect(doc, spec) {
  const hidden = matcher(spec.hidden);
  const test = rule => { const node = rule.node && matcher(rule.node), material = rule.material && matcher(rule.material);
    return (names, mat, z) => (!node || names.some(node)) && (!material || material(mat)) && (!rule.front || z >= 0) && (!rule.rear || z < 0); };
  const inside = ([lo, hi], at) => at.every((v, k) => v >= lo[k] && v <= hi[k]);
  const parts = spec.parts.map(r => { const fits = test(r); return { part: r.part, fits: (names, mat, z, corners) => fits(names, mat, z) && (!r.within || corners.every(at => inside(r.within, at))) }; });
  const moves = spec.move.map(r => ({ ...r, fits: test(r) }));
  const wheel = spec.wheels && matcher(spec.wheels.node), tyre = spec.wheels && matcher(spec.wheels.tyre);
  const positions = [], normals = [], part = [], group = [];
  for (const node of drawnNodes(doc)) {
    const mesh = node.getMesh(), names = [node.getName(), mesh.getName()].filter(Boolean);
    if (names.some(hidden)) continue;
    const kind = tyre && names.some(tyre) ? 2 : wheel && names.some(wheel) ? 1 : 0;
    const w = node.getWorldMatrix();
    const n = [w[5] * w[10] - w[6] * w[9], w[6] * w[8] - w[4] * w[10], w[4] * w[9] - w[5] * w[8], w[2] * w[9] - w[1] * w[10], w[0] * w[10] - w[2] * w[8], w[1] * w[8] - w[0] * w[9], w[1] * w[6] - w[2] * w[5], w[2] * w[4] - w[0] * w[6], w[0] * w[5] - w[1] * w[4]]; // cofactors: normals under any affine matrix
    const flip = w[0] * n[0] + w[1] * n[1] + w[2] * n[2] < 0;
    for (const prim of mesh.listPrimitives()) {
      const material = prim.getMaterial()?.getName() ?? '';
      if (prim.getMode() !== 4 || hidden(material)) continue;
      const p = floats(prim.getAttribute('POSITION')), nn = floats(prim.getAttribute('NORMAL'));
      if (!p) continue;
      const index = prim.getIndices()?.getArray() ?? Uint32Array.from({ length: p.length / 3 }, (_, i) => i);
      const wp = new Float64Array(p.length), wn = new Float64Array(p.length);
      for (let i = 0; i < p.length; i += 3) {
        const at = transformPoint(w, p[i], p[i + 1], p[i + 2]), m = moves.find(m => inside(m.within, at) && m.fits(names, material, at[2]));
        wp.set(m ? at.map((v, k) => v + m.by[k]) : at, i);
        if (nn) { const s = flip ? -1 : 1; wn.set(normalize([s * (n[0] * nn[i] + n[3] * nn[i + 1] + n[6] * nn[i + 2]), s * (n[1] * nn[i] + n[4] * nn[i + 1] + n[7] * nn[i + 2]), s * (n[2] * nn[i] + n[5] * nn[i + 1] + n[8] * nn[i + 2])]), i); }
      }
      for (let t = 0; t + 2 < index.length; t += 3) {
        const v = flip ? [index[t], index[t + 2], index[t + 1]] : [index[t], index[t + 1], index[t + 2]];
        const a = v.map(i => [wp[i * 3], wp[i * 3 + 1], wp[i * 3 + 2]]);
        const face = cross([a[1][0] - a[0][0], a[1][1] - a[0][1], a[1][2] - a[0][2]], [a[2][0] - a[0][0], a[2][1] - a[0][1], a[2][2] - a[0][2]]);
        const l = Math.hypot(...face);
        if (!(l > 1e-12)) continue; // no area: it draws nothing
        const z = (a[0][2] + a[1][2] + a[2][2]) / 3;
        positions.push(...a[0], ...a[1], ...a[2]);
        for (const i of v) { const m = nn ? [wn[i * 3], wn[i * 3 + 1], wn[i * 3 + 2]] : [0, 0, 0]; normals.push(...(Math.hypot(...m) > 0.5 ? m : face.map(x => x / l))); }
        part.push(parts.find(r => r.fits(names, material, z, a))?.part ?? spec.defaultPart);
        group.push(kind);
      }
    }
  }
  if (!part.length) throw new Error('shell: the model has no drawn triangles');
  return { positions: Float32Array.from(positions), normals: Float32Array.from(normals), part: Uint8Array.from(part), group: Uint8Array.from(group) };
}

/** Several triangle lists as one. */
const join = (...lists) => {
  const n = lists.reduce((s, l) => s + l.part.length, 0), out = { positions: new Float32Array(n * 9), normals: new Float32Array(n * 9), part: new Uint8Array(n), group: new Uint8Array(n) };
  let at = 0;
  for (const l of lists) { out.positions.set(l.positions, at * 9); if (l.normals) out.normals.set(l.normals, at * 9); out.part.set(l.part, at); if (l.group) out.group.set(l.group, at); at += l.part.length; }
  return out;
};
export const only = (tris, keep) => { const list = []; for (let t = 0; t < tris.part.length; t++) if (keep(t)) list.push({ t, flip: false }); return pick(tris, list); };
const pick = (tris, list) => {
  const out = { positions: new Float32Array(list.length * 9), normals: new Float32Array(list.length * 9), part: new Uint8Array(list.length), group: new Uint8Array(list.length) };
  list.forEach((item, i) => {
    const t = item.t, o = t * 9;
    const order = item.flip ? [0, 6, 3] : [0, 3, 6], s = item.flip ? -1 : 1;
    for (let c = 0; c < 3; c++) for (let k = 0; k < 3; k++) {
      const n = s * tris.normals[o + order[c] + k];
      out.normals[i * 9 + c * 3 + k] = n;
      out.positions[i * 9 + c * 3 + k] = tris.positions[o + order[c] + k] + (item.twin ? n * 4e-4 : 0);
    }
    out.part[i] = item.part ?? tris.part[t]; out.group[i] = tris.group[t];
  });
  return out;
};

/**
 * Step 4. The triangles of `tris` the outside cameras show, wound towards them; `blockers` (tyres, discs, the liner) only hide.
 * A triangle goes when it shows less than `minShare` of itself over the views it is square to, in fewer than `minViews` of them:
 * the flanges inside a shut line are seen by one camera in a hundred, and the liner stands for them, but the strip of a door that
 * looks out over the sill is seen by half of them. One too small for the pixel grid to judge (the needles of a fan
 * round a panel's corner, less than `judgePixels` over all views) stays when it goes on from a shown one in the same plane,
 * and any (a bevel narrower than a pixel) when two edges join it to shown ones.
 * Last, a view that would look out through what was kept (into an intake and on through the back of the bumper's skin) gets the
 * face it lacks, in `backPart` where the model shows the back of a panel there.
 */
export function visibleShell(tris, see, blockers = null, backPart = null) {
  const scene = blockers ? join(tris, blockers) : tris, box = boundsOf(scene), count = tris.part.length, p = tris.positions;
  const front = new Float64Array(count), back = new Float64Array(count), ahead = new Float64Array(count), behind = new Float64Array(count);
  const seen = [];
  const area = new Float64Array(count * 3), facing = new Uint16Array(count), showing = new Uint16Array(count), now = new Uint32Array(count);
  for (let t = 0, o = 0; t < count; t++, o += 9) {
    const a = [p[o + 3] - p[o], p[o + 4] - p[o + 1], p[o + 5] - p[o + 2]], b = [p[o + 6] - p[o], p[o + 7] - p[o + 1], p[o + 8] - p[o + 2]];
    area.set(cross(a, b).map(v => v / 2 / (see.metresPerPixel * see.metresPerPixel)), t * 3);
  }
  for (const dir of outside(see)) {
    const view = frame(box, dir, see.metresPerPixel), { triangle } = rasterize(scene, view, { sides: 'both' });
    seen.push({ view, triangle });
    now.fill(0);
    for (let i = 0; i < triangle.length; i++) { const t = Math.abs(triangle[i]); if (t && t <= count) { (triangle[i] > 0 ? front : back)[t - 1]++; now[t - 1]++; } }
    for (let t = 0; t < count; t++) {
      const a = area[t * 3] * dir[0] + area[t * 3 + 1] * dir[1] + area[t * 3 + 2] * dir[2];
      if (a > 0) ahead[t] += a; else behind[t] -= a;
      if (Math.abs(a) >= see.minPixels) { facing[t]++; if (now[t] >= see.minPixels) showing[t]++; }
    }
  }
  const state = new Int8Array(count); // 1 front, -1 turned, 2 both
  for (let t = 0; t < count; t++) {
    const turned = back[t] > front[t], shown = turned ? back[t] : front[t], could = turned ? behind[t] : ahead[t];
    if (shown < see.minPixels || (shown < see.minShare * could && showing[t] < see.minViews * facing[t])) continue;
    state[t] = turned ? -1 : 1;
    const other = turned ? front[t] : back[t], otherCould = turned ? ahead[t] : behind[t];
    if (other >= see.twinShare * shown && other >= see.minShare * otherCould && other >= 24) state[t] = 2;
  }
  const key = o => `${Math.round(p[o] * 2e4)},${Math.round(p[o + 1] * 2e4)},${Math.round(p[o + 2] * 2e4)}`;
  const id = new Map(), corner = new Uint32Array(count * 3);
  for (let i = 0; i < corner.length; i++) { const k = key(i * 3); let v = id.get(k); if (v === undefined) { v = id.size; id.set(k, v); } corner[i] = v; }
  const edge = (t, c) => { const a = corner[t * 3 + c], b = corner[t * 3 + (c + 1) % 3]; return a < b ? a * 4194304 + b : b * 4194304 + a; };
  const sharing = new Map();
  for (let t = 0; t < count; t++) for (let c = 0; c < 3; c++) { const e = edge(t, c); if (!sharing.has(e)) sharing.set(e, []); sharing.get(e).push(t); }
  const narrow = t => { const o = t * 9, l = (a, b) => Math.hypot(p[o + a] - p[o + b], p[o + a + 1] - p[o + b + 1], p[o + a + 2] - p[o + b + 2]); // less than a pixel high
    return 2 * Math.hypot(area[t * 3], area[t * 3 + 1], area[t * 3 + 2]) * see.metresPerPixel < Math.max(l(0, 3), l(3, 6), l(6, 0)); };
  const normal = t => { const o = t * 3, l = Math.hypot(area[o], area[o + 1], area[o + 2]) || 1; return [area[o] / l, area[o + 1] / l, area[o + 2] / l]; };
  let grown = 0, twins = 0, turned = 0;
  // a fan's needles go on from the sheet they belong to: shown if a neighbour in the same plane is, as far as that reaches
  for (let queue = [...state.keys()].filter(t => state[t]); queue.length;) {
    const next = [];
    for (const t of queue) for (let c = 0; c < 3; c++) for (const o of sharing.get(edge(t, c))) {
      if (state[o] || Math.max(ahead[o], behind[o]) >= see.judgePixels || !narrow(o)) continue;
      const a = normal(t), b = normal(o), along = dot(a, b);
      if (Math.abs(along) < see.sheetCos) continue;
      state[o] = state[t] === 2 ? 1 : along > 0 ? state[t] : -state[t]; grown++; next.push(o);
    }
    queue = next;
  }
  const edges = new Map();
  for (let t = 0; t < count; t++) if (state[t]) for (let c = 0; c < 3; c++) edges.set(edge(t, c), state[t]);
  const list = [];
  for (let t = 0; t < count; t++) {
    let s = state[t];
    if (!s) {
      const shown = [0, 1, 2].map(c => edges.get(edge(t, c))).filter(Boolean);
      if (shown.length < 2) continue;
      s = Math.sign(shown[0]) || 1; grown++;
    }
    if (s === 2) { list.push({ t, flip: false }, { t, flip: true, twin: true }); twins++; } else { list.push({ t, flip: s < 0 }); if (s < 0) turned++; }
  }
  const dropped = count + twins - list.length, kept = pick(tris, list), closed = blockers ? join(kept, blockers) : kept;
  const through = [new Uint32Array(count), new Uint32Array(count)], patches = []; // pixels with nothing behind, by the side the model shows there
  for (const { view, triangle } of seen) { const { triangle: own } = rasterize(closed, view); for (let i = 0; i < own.length; i++) { const t = Math.abs(triangle[i]); if (!own[i] && t && t <= count) through[triangle[i] > 0 ? 0 : 1][t - 1]++; } }
  for (const side of [0, 1]) for (let t = 0; t < count; t++) if (through[side][t] >= see.throughPixels) patches.push({ t, flip: side === 1, twin: side === 1, part: side === 1 && backPart !== null ? backPart : tris.part[t] });
  return { shell: pick(tris, [...list, ...patches]), dropped, turned, twins, grown, patched: patches.length };
}

/** One vertex per position and part, with its summed normal and the authored corner normals it stands for. */
function weld(tris, list, weldM) {
  const id = new Map(), index = new Uint32Array(list.length * 3), pos = [], sum = [], part = [], authored = [];
  const q = weldM > 0 ? 1 / weldM : 2e4;
  list.forEach((t, i) => {
    for (let c = 0; c < 3; c++) {
      const o = t * 9 + c * 3, p = [tris.positions[o], tris.positions[o + 1], tris.positions[o + 2]], n = [tris.normals[o], tris.normals[o + 1], tris.normals[o + 2]];
      const k = `${Math.round(p[0] * q)},${Math.round(p[1] * q)},${Math.round(p[2] * q)},${tris.part[t]}`;
      let v = id.get(k);
      if (v === undefined) { v = part.length; id.set(k, v); pos.push(...p); sum.push(0, 0, 0); part.push(tris.part[t]); authored.push([]); }
      sum[v * 3] += n[0]; sum[v * 3 + 1] += n[1]; sum[v * 3 + 2] += n[2];
      if (!authored[v].some(a => dot(a, n) > 0.9995)) authored[v].push(n);
      index[i * 3 + c] = v;
    }
  });
  const keep = [];
  for (let t = 0; t < index.length; t += 3) if (index[t] !== index[t + 1] && index[t + 1] !== index[t + 2] && index[t] !== index[t + 2]) keep.push(index[t], index[t + 1], index[t + 2]);
  const normals = new Float32Array(sum.length);
  for (let v = 0; v < part.length; v++) { const m = [sum[v * 3], sum[v * 3 + 1], sum[v * 3 + 2]]; normals.set(Math.hypot(...m) > 1e-6 ? normalize(m) : authored[v][0], v * 3); }
  // a position two parts share is an outline: with `Permissive` a collapse may cross seams, and it must not cross this one
  const places = new Map(), lock = new Uint8Array(part.length);
  for (let v = 0; v < part.length; v++) { const k = `${Math.round(pos[v * 3] * q)},${Math.round(pos[v * 3 + 1] * q)},${Math.round(pos[v * 3 + 2] * q)}`; if (places.has(k)) { lock[v] = 2; lock[places.get(k)] = 2; } else places.set(k, v); }
  return { index: Uint32Array.from(keep), positions: Float32Array.from(pos), normals, part, authored, lock };
}

/** Step 6. Splits each welded vertex by crease and gives every split the authored normal nearest its faces, of all within `nearM` of it. */
export function shade(mesh, index, { creaseDeg, maxNormalDeg, nearM = 0 }) {
  const beside = nearM > 0 ? neighbours(mesh, nearM) : v => mesh.authored[v];
  index ??= mesh.index;
  const p = v => [mesh.positions[v * 3], mesh.positions[v * 3 + 1], mesh.positions[v * 3 + 2]];
  const cosCrease = Math.cos((creaseDeg * Math.PI) / 180), widest = (maxNormalDeg * Math.PI) / 180;
  const corners = new Map(), face = [];
  for (let t = 0; t < index.length; t += 3) {
    const [a, b, c] = [p(index[t]), p(index[t + 1]), p(index[t + 2])];
    face.push(cross([b[0] - a[0], b[1] - a[1], b[2] - a[2]], [c[0] - a[0], c[1] - a[1], c[2] - a[2]]));
    for (let k = 0; k < 3; k++) { if (!corners.has(index[t + k])) corners.set(index[t + k], []); corners.get(index[t + k]).push(t + k); }
  }
  const vertices = { positions: [], normals: [], part: [] }, out = new Uint32Array(index.length);
  for (const [v, list] of corners) {
    const clusters = [], near = beside(v);
    for (const i of list.slice().sort((x, y) => Math.hypot(...face[(y / 3) | 0]) - Math.hypot(...face[(x / 3) | 0]))) {
      const f = face[(i / 3) | 0], l = Math.hypot(...f) || 1;
      let home = clusters.find(k => dot(k.sum, f) / ((Math.hypot(...k.sum) || 1) * l) >= cosCrease);
      if (!home) { home = { sum: [0, 0, 0], corners: [] }; clusters.push(home); }
      for (let k = 0; k < 3; k++) home.sum[k] += f[k];
      home.corners.push(i);
    }
    for (const { sum, corners: own } of clusters) {
      const g = normalize(sum);
      // the authored normals within the crease of this group, averaged: a welded hard edge the level flattened stays smooth
      let best = null, score = -2;
      for (const n of near) { const s = dot(n, g); if (s > score) { score = s; best = n; } }
      let n = best ?? g, bend = 0, all = 0; // how much the faces of the group bend, by area
      for (const i of own) { const f = face[(i / 3) | 0], l = Math.hypot(...f); if (l > 0) { bend += l * Math.acos(Math.max(-1, Math.min(1, dot(f, g) / l))); all += l; } }
      // flat faces keep a near flat normal: where an outline settled on the rolled edge of a panel, the edge's own normal would smudge the panel
      const angle = Math.acos(Math.max(-1, Math.min(1, dot(n, g)))), maxRad = Math.min(widest, (all > 0 ? bend / all : 0) * 2 + 0.1);
      if (angle > maxRad) { // turn it towards the faces until it is within the limit
        const side = normalize([n[0] - g[0] * dot(n, g), n[1] - g[1] * dot(n, g), n[2] - g[2] * dot(n, g)]);
        n = Math.hypot(...side) > 0.5 && angle < Math.PI - 0.05 ? normalize([0, 1, 2].map(k => g[k] * Math.cos(maxRad) + side[k] * Math.sin(maxRad))) : g;
      }
      const id = vertices.part.length;
      vertices.positions.push(...p(v)); vertices.normals.push(...n); vertices.part.push(mesh.part[v]);
      for (const i of own) out[i] = id;
    }
  }
  return { ...vertices, index: out };
}

/** The authored normals of the same part within `nearM` of a vertex: a collapse that stops on the 2 mm chamfer of a panel's edge may take the panel's own. */
function neighbours(mesh, nearM) {
  const p = mesh.positions, cells = new Map(), cell = v => [0, 1, 2].map(k => Math.floor(p[v * 3 + k] / nearM));
  for (let v = 0; v < mesh.part.length; v++) { const k = cell(v).join(); if (!cells.has(k)) cells.set(k, []); cells.get(k).push(v); }
  return v => {
    const [x, y, z] = cell(v), found = [...mesh.authored[v]];
    for (let i = x - 1; i <= x + 1; i++) for (let j = y - 1; j <= y + 1; j++) for (let k = z - 1; k <= z + 1; k++) for (const w of cells.get(`${i},${j},${k}`) ?? []) {
      if (w !== v && mesh.part[w] === mesh.part[v] && Math.hypot(p[w * 3] - p[v * 3], p[w * 3 + 1] - p[v * 3 + 1], p[w * 3 + 2] - p[v * 3 + 2]) <= nearM) found.push(...mesh.authored[w]);
    }
    return found;
  };
}

/** An indexed mesh as a triangle list for `coverage.mjs`. */
export function soup(mesh) {
  const positions = new Float32Array(mesh.index.length * 3), part = new Uint8Array(mesh.index.length / 3);
  for (let i = 0; i < mesh.index.length; i++) for (let k = 0; k < 3; k++) positions[i * 3 + k] = mesh.positions[mesh.index[i] * 3 + k];
  for (let t = 0; t < part.length; t++) part[t] = mesh.part[mesh.index[t * 3]];
  return { positions, part };
}

const UNSEEN = 255;
const meshTris = (mesh, part) => ({ ...soup({ ...mesh, part: new Uint8Array(mesh.positions.length / 3) }), part: typeof part === 'number' ? new Uint8Array(mesh.index.length / 3).fill(part) : part });

/** Face normals for a triangle list that has none. */
function faceted(tris, group = 0) {
  const p = tris.positions, normals = new Float32Array(p.length);
  for (let o = 0; o < p.length; o += 9) { const n = normalize(cross([p[o + 3] - p[o], p[o + 4] - p[o + 1], p[o + 5] - p[o + 2]], [p[o + 6] - p[o], p[o + 7] - p[o + 1], p[o + 8] - p[o + 2]])); for (let c = 0; c < 9; c += 3) normals.set(n, o + c); }
  return { ...tris, normals, group: new Uint8Array(tris.part.length).fill(group) };
}

/** The triangles that cover anything: a collapse onto a straight line leaves some with no area, and no normal. */
function withArea(p, index, least = 1e-9) {
  return index.filter((_, i) => {
    const [a, b, c] = [0, 1, 2].map(k => index[i - i % 3 + k] * 3);
    return Math.hypot(...cross([p[b] - p[a], p[b + 1] - p[a + 1], p[b + 2] - p[a + 2]], [p[c] - p[a], p[c + 1] - p[a + 1], p[c + 2] - p[a + 2]])) > least;
  });
}

/** Step 5 and 6 for one triangle list: welded, collapsed to `target` triangles, shaded. */
function reduce(simplifier, tris, target, options) {
  const welded = weld(tris, Array.from({ length: tris.part.length }, (_, t) => t), options.weldM ?? 0);
  let index = welded.index, error = 0;
  if (index.length / 3 > target) {
    // the error bound starts tight and grows until the budget is met: `Prune` drops loose bits (badges, bolts, wiper arms)
    // smaller than the bound, so a wide one from the start would drop whole panels before it collapsed an edge
    const w = options.normalWeight, extent = simplifier.getScale(welded.positions, 3);
    for (let boundM = options.errorM; ; boundM *= 1.5) {
      [index, error] = simplifier.simplifyWithAttributes(welded.index, welded.positions, 3, welded.normals, 3, [w, w, w], welded.lock, target * 3, Math.min(1, boundM / extent), options.flags);
      error *= extent;
      if (index.length / 3 <= target * 1.02 || boundM > options.maxErrorM) break;
    }
  }
  index = Uint32Array.from(index);
  turnNeedles(welded.positions, index);
  index = withArea(welded.positions, index);
  return { mesh: shade(welded, index, options), error, from: welded.index.length / 3 };
}

/** Step 5 and 6 for the wrap: one vertex per position, split by part and crease only once it is reduced. */
function reduceSkin(skin, target, options) {
  const r = collapse(skin, target, options);
  return { mesh: shade(weld(faceted(meshTris({ positions: r.positions, index: r.index }, Uint8Array.from(r.part))), Array.from(r.part.keys()), 0), null, options), error: r.errorM, from: skin.part.length };
}

function append(mesh, add) {
  const base = mesh.part.length;
  for (const v of add.positions) mesh.positions.push(v);
  for (const v of add.normals) mesh.normals.push(v);
  for (const v of add.part) mesh.part.push(v);
  for (const i of add.index) mesh.index.push(base + i);
}

/**
 * Builds every level of `spec` from a gltf-transform document.
 * Returns { levels: [{ name, positions, normals, part, index, triangles, vertices, coverage, groups, errorM, ok }], reference, full, report }.
 */
export async function buildShell(doc, rawSpec, { simplifier = null } = {}) {
  const spec = resolveShellSpec(rawSpec);
  if (!simplifier) ({ MeshoptSimplifier: simplifier } = await import('meshoptimizer'));
  await simplifier.ready;
  simplifier.useExperimentalFeatures = true;
  const full = collect(doc, spec);
  const reference = referenceViews(full, spec.coverage);
  const body = only(full, t => full.group[t] === 0), metal = only(full, t => full.group[t] === 1);
  const wheels = spec.wheels ? findWheels(only(full, t => full.group[t] === 2), spec.wheels) : [];
  const wells = wheels.length ? wheelWells(wheels, { skin: sideSkin(body) }) : null, filled = wells ? join(body, soup(wells)) : body; // the arches closed: no camera looks past a wheel into the sills
  const views = look(filled, { ...spec.see, metresPerPixel: Math.max(0.01, spec.see.metresPerPixel) });
  const box = boundsOf(body);
  // step 3: the liner, reduced once for every level that uses it
  let liner = null;
  if (spec.liner) {
    const solid = settle(solidGrid(box, views, spec.liner));
    const skin = contour(settle(erode(solid, spec.liner.steps), { rounds: 1 }));
    const small = collapse({ ...skin, part: new Uint8Array(skin.index.length / 3).fill(spec.liner.part) }, spec.liner.triangles, { outline: 1, maxErrorM: 0.06, allow: staysInside(solid) });
    liner = shade(weld(faceted(meshTris(small, spec.liner.part)), Array.from(small.part.keys()), 0), null, { creaseDeg: 60, maxNormalDeg: 40 });
  }
  const standIns = detail => wheels.flatMap(w => [wheelRing(w, detail), wheelDisc(w, detail)]);
  const rolling = wheels.length ? join(...standIns({ segments: 24, bands: 4 }).map(m => soup(m))) : null, outer = rolling && join(rolling, soup(wells)); // what stands before the body
  const blockers = [outer, liner && soup(liner)].filter(Boolean);
  const seen = visibleShell(join(body, metal), spec.see, blockers.length ? join(...blockers) : null, spec.liner?.part ?? null);
  let solid = null; // the wrap's contour, made once
  const levels = [];
  for (const raw of spec.levels) {
    const level = merge(spec, raw), mesh = { positions: [], normals: [], part: [], index: [] }, groups = {};
    const add = (name, m) => { append(mesh, m); groups[name] = (groups[name] ?? 0) + m.index.length / 3; };
    let errorM = 0;
    const wrap = raw.method === 'wrap', detail = { segments: 24, bands: 4, ...level.wheels, ...raw.wheels };
    for (const w of wheels) { add('tyres', wheelRing(w, detail)); if (wrap) add('rims', wheelCap(w, detail)); else add('discs', wheelDisc(w, detail)); }
    if (!wrap && wells) add('wells', wells);
    if (!wrap && liner) add('liner', liner);
    if (!wrap) wheels.forEach((w, i) => {
      const mine = only(seen.shell, t => seen.shell.group[t] === 1 && nearest(wheels, seen.shell, t) === i);
      if (!mine.part.length) return;
      const r = reduce(simplifier, mine, detail.rimTriangles ?? 200, { ...level, normalWeight: 0.35, ...detail });
      add('rims', r.mesh); errorM = Math.max(errorM, r.error);
      if (detail.hubM > 0) add('hubs', wheelHub(w, r.mesh, detail));
    });
    const target = level.triangles - mesh.index.length / 3;
    if (target < 12) throw new Error(`shell: ${mesh.index.length / 3} triangles of wheels and liner leave nothing for the body of ${level.name} (${level.triangles})`);
    let source = null;
    if (wrap) {
      if (!solid) {
        const own = only(seen.shell, t => seen.shell.group[t] === 0), skin = contour(settle(solidGrid(box, views, spec.wrap)), wells ? join(own, soup(wells)) : own);
        const at = { ...spec.see, metresPerPixel: 0.01 }, count = skin.index.length / 3;
        const label = labelFaces(skin, outer ? look(join(body, outer), at) : views, body.part, { fallback: UNSEEN });
        const loose = labelFaces(skin, views, body.part, { fallback: spec.defaultPart, frontM: 0.15 }); // where the skin closes a recess it lies off the model
        const surface = meshTris(skin, 0), shows = new Uint8Array(count);
        for (const v of look(rolling ? join(surface, rolling) : surface, at)) for (const t of v.triangle) if (t > 0 && t <= count) shows[t - 1] = 1;
        for (let t = 0; t < count; t++) if (label[t] === UNSEEN && shows[t]) label[t] = loose[t];
        const cut = trimUnseen(skin.positions, skin.index, label, UNSEEN, { fill: spec.defaultPart });
        const part = despeckle(cut.positions, cut.index, cut.part, spec.wrap.speckM2);
        solid = { ...straighten(cut, part), part };
      }
    } else source = only(seen.shell, t => seen.shell.group[t] === 0);
    // how much the normals should weigh against the outline differs per model: every weight of the list is tried, the best kept
    const tries = [wrap ? level.outline : level.normalWeight].flat().map(normalWeight => {
      const r = wrap ? reduceSkin(solid, target, { ...level, outline: normalWeight }) : reduce(simplifier, source, target, { ...level, normalWeight }), whole = { positions: [...mesh.positions], normals: [...mesh.normals], part: [...mesh.part], index: [...mesh.index] };
      append(whole, r.mesh);
      const coverage = compareCoverage(soup(whole), reference, level.coverage), over = Math.max(0, r.mesh.index.length / 3 / target - 1.03);
      return { r, whole, coverage, normalWeight, score: coverage.lostPct / level.coverage.maxLostPct + coverage.largestCm2 / level.coverage.maxPieceCm2 + coverage.throughCm2 / level.coverage.maxThroughCm2 + over * 100 };
    });
    const { r, whole, coverage, normalWeight } = tries.reduce((a, b) => (b.score < a.score ? b : a));
    Object.assign(mesh, whole); groups.body = r.mesh.index.length / 3; errorM = Math.max(errorM, r.error);
    levels.push({ name: level.name, ...mesh, index: Uint32Array.from(mesh.index), triangles: mesh.index.length / 3, vertices: mesh.part.length, groups, bodyFrom: r.from, normalWeight, errorM: Math.round(errorM * 1e4) / 1e4, coverage,
      ok: covers(coverage, level.coverage) });
  }
  const report = {
    source: { triangles: full.part.length, shell: seen.shell.part.length, dropped: seen.dropped, turned: seen.turned, twins: seen.twins, patched: seen.patched, wheels: wheels.length },
    levels: levels.map(l => ({ name: l.name, triangles: l.triangles, vertices: l.vertices, groups: l.groups, bodyFrom: l.bodyFrom, normalWeight: l.normalWeight, errorM: l.errorM, ok: l.ok, lostPct: l.coverage.lostPct, largestCm2: l.coverage.largestCm2, throughCm2: l.coverage.throughCm2,
      views: l.coverage.views.map(({ name, judged, lostPct, largestCm2, throughCm2 }) => ({ name, judged, lostPct, largestCm2, throughCm2 })) })),
  };
  return { levels, reference, full, report, solid };
}

/** The x of the outermost surface from the left or right side at (y, z), null where there is none. */
function sideSkin(tris) {
  const box = boundsOf(tris), sides = new Map([-1, 1].map(side => { const f = frame(box, [side, 0, 0], 0.01); return [side, { f, depth: rasterize(tris, f, { sides: 'both' }).depth }]; }));
  return (side, y, z) => {
    const { f, depth } = sides.get(side), px = Math.floor((z * f.right[2] - f.originX) / f.metresPerPixel), py = Math.floor((f.originY - y * f.up[1]) / f.metresPerPixel);
    const d = px >= 0 && py >= 0 && px < f.width && py < f.height ? depth[py * f.width + px] : -Infinity;
    return d === -Infinity ? null : d * side;
  };
}

const nearest = (wheels, tris, t) => {
  let best = 0, d = Infinity;
  wheels.forEach((w, i) => { const o = t * 9, l = Math.hypot(tris.positions[o] - w.centre[0], tris.positions[o + 1] - w.centre[1], tris.positions[o + 2] - w.centre[2]); if (l < d) { d = l; best = i; } });
  return best;
};

/** One level as a GLB: one mesh, one primitive, POSITION, NORMAL and the part id in COLOR_0's red (part x `partScale` / 255). */
export async function shellGlb(level, { name = 'shell', partScale = 25 } = {}) {
  const { Document, NodeIO } = await import('@gltf-transform/core');
  const doc = new Document(), buffer = doc.createBuffer(), n = level.part.length, colour = new Uint8Array(n * 4).fill(255);
  for (let i = 0; i < n; i++) { const v = level.part[i] * partScale; if (v > 255) throw new Error(`part ${level.part[i]} does not fit a byte at scale ${partScale}`); colour.set([v, 0, 0], i * 4); }
  const at = (type, array, normalized = false) => doc.createAccessor().setBuffer(buffer).setType(type).setArray(array).setNormalized(normalized);
  const prim = doc.createPrimitive().setMaterial(doc.createMaterial(name)).setIndices(at('SCALAR', n < 65536 ? Uint16Array.from(level.index) : Uint32Array.from(level.index)))
    .setAttribute('POSITION', at('VEC3', Float32Array.from(level.positions))).setAttribute('NORMAL', at('VEC3', Float32Array.from(level.normals))).setAttribute('COLOR_0', at('VEC4', colour, true));
  doc.createScene(name).addChild(doc.createNode(name).setMesh(doc.createMesh(name).addPrimitive(prim)));
  doc.getRoot().getAsset().generator = 'gamesystems-lod-shell';
  return new NodeIO().writeBinary(doc);
}
