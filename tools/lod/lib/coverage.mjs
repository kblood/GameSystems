// Oriented coverage: what a camera really sees of a triangle list when back faces are culled, and how that differs from the
// full model. `raster.mjs` draws both sides of every triangle, so a panel that is wound the wrong way, or that only exists as
// its inner face, passes there and is a hole in an engine that culls back faces (Unity, or any one-sided material). This one
// keeps the side, the part id and the depth per pixel, which is what a lost panel changes.
//
// Triangles: { positions: Float32Array (9 per triangle, world), part: Uint8Array (one per triangle) }, counter-clockwise from
// the front, right-handed. Views are orthographic and fixed in metres per pixel, so results compare between models and runs.
import { deflateRawSync, inflateRawSync } from 'node:zlib';
import { cross, dot, normalize } from './math.mjs';

const deg = a => (a * Math.PI) / 180;

/** The direction from the model to the camera for an azimuth (0 = front, +z; 90 = +x) and an elevation in degrees. */
export const direction = (azimuth, elevation) => [Math.sin(deg(azimuth)) * Math.cos(deg(elevation)), Math.sin(deg(elevation)), Math.cos(deg(azimuth)) * Math.cos(deg(elevation))];

/** The nine fixed inspection views: the four sides at eye height, the top and the four raised quarters. */
export const INSPECTION = Object.freeze([
  { name: 'front', azimuth: 0, elevation: 4 }, { name: 'rear', azimuth: 180, elevation: 4 },
  { name: 'left', azimuth: 90, elevation: 4 }, { name: 'right', azimuth: 270, elevation: 4 }, { name: 'top', azimuth: 0, elevation: 89.9 },
  { name: 'front-left', azimuth: 42, elevation: 22 }, { name: 'front-right', azimuth: 318, elevation: 22 },
  { name: 'rear-left', azimuth: 138, elevation: 22 }, { name: 'rear-right', azimuth: 222, elevation: 22 },
]);

/** Camera basis of a direction: `back` towards the camera, `right`, `up`. */
export function basis(dir) {
  const back = normalize(dir);
  const right = normalize(cross(Math.abs(back[1]) > 0.999 ? [0, 0, back[1] > 0 ? -1 : 1] : [0, 1, 0], back));
  return { back, right, up: cross(back, right) };
}

/** An image frame that holds `bounds` in view of `dir` at `metresPerPixel` (plus `pad` pixels of background all round). */
export function frame(bounds, dir, metresPerPixel, pad = 3) {
  const { back, right, up } = basis(dir);
  let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity;
  for (const x of [bounds.min[0], bounds.max[0]]) for (const y of [bounds.min[1], bounds.max[1]]) for (const z of [bounds.min[2], bounds.max[2]]) {
    const r = dot([x, y, z], right), u = dot([x, y, z], up);
    x0 = Math.min(x0, r); x1 = Math.max(x1, r); y0 = Math.min(y0, u); y1 = Math.max(y1, u);
  }
  const width = Math.ceil((x1 - x0) / metresPerPixel) + 2 * pad, height = Math.ceil((y1 - y0) / metresPerPixel) + 2 * pad;
  return { back, right, up, metresPerPixel, width, height, originX: (x0 + x1) / 2 - (width / 2) * metresPerPixel, originY: (y0 + y1) / 2 + (height / 2) * metresPerPixel };
}

/**
 * Rasterizes the triangles into `view` (a frame). `sides`: 'front' (back faces culled) or 'both'.
 * Returns { depth (metres towards the camera, -Infinity = nothing), triangle (index + 1 of the nearest, 0 = nothing; negative = its back) }.
 */
export function rasterize(tris, view, { sides = 'front', into = null } = {}) {
  const { positions: p } = tris, { back, right, up, width, height, originX, originY } = view, k = 1 / view.metresPerPixel;
  const n = width * height;
  const depth = into?.depth ?? new Float32Array(n), triangle = into?.triangle ?? new Int32Array(n);
  depth.fill(-Infinity); triangle.fill(0);
  const count = p.length / 9;
  for (let t = 0; t < count; t++) {
    const o = t * 9;
    const ax = (p[o] * right[0] + p[o + 1] * right[1] + p[o + 2] * right[2] - originX) * k, ay = (originY - (p[o] * up[0] + p[o + 1] * up[1] + p[o + 2] * up[2])) * k;
    const bx = (p[o + 3] * right[0] + p[o + 4] * right[1] + p[o + 5] * right[2] - originX) * k, by = (originY - (p[o + 3] * up[0] + p[o + 4] * up[1] + p[o + 5] * up[2])) * k;
    const cx = (p[o + 6] * right[0] + p[o + 7] * right[1] + p[o + 8] * right[2] - originX) * k, cy = (originY - (p[o + 6] * up[0] + p[o + 7] * up[1] + p[o + 8] * up[2])) * k;
    const area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax); // y runs down: a front face (counter-clockwise) is negative
    if (area === 0 || (area > 0 && sides === 'front')) continue;
    const x0 = Math.max(0, Math.ceil(Math.min(ax, bx, cx) - 0.5)), x1 = Math.min(width - 1, Math.floor(Math.max(ax, bx, cx) - 0.5));
    const y0 = Math.max(0, Math.ceil(Math.min(ay, by, cy) - 0.5)), y1 = Math.min(height - 1, Math.floor(Math.max(ay, by, cy) - 0.5));
    if (x0 > x1 || y0 > y1) continue;
    const az = p[o] * back[0] + p[o + 1] * back[1] + p[o + 2] * back[2], bz = p[o + 3] * back[0] + p[o + 4] * back[1] + p[o + 5] * back[2], cz = p[o + 6] * back[0] + p[o + 7] * back[1] + p[o + 8] * back[2];
    const inv = 1 / area, tag = area < 0 ? t + 1 : -(t + 1);
    const dx0 = (by - cy) * inv, dx1 = (cy - ay) * inv;
    for (let y = y0; y <= y1; y++) {
      const py = y + 0.5, px = x0 + 0.5;
      let w0 = ((bx - px) * (cy - py) - (by - py) * (cx - px)) * inv, w1 = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) * inv;
      for (let x = x0, i = y * width + x0; x <= x1; x++, i++, w0 += dx0, w1 += dx1) {
        const w2 = 1 - w0 - w1;
        if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
        const z = w0 * az + w1 * bz + w2 * cz;
        if (z > depth[i]) { depth[i] = z; triangle[i] = tag; }
      }
    }
  }
  return { depth, triangle };
}

/** World bounds of a triangle list. */
export function bounds(tris) {
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity], p = tris.positions;
  for (let i = 0; i < p.length; i += 3) for (let c = 0; c < 3; c++) { if (p[i + c] < min[c]) min[c] = p[i + c]; if (p[i + c] > max[c]) max[c] = p[i + c]; }
  return { min, max };
}

/**
 * What the full model shows in each inspection view: { name, frame, depth, part (255 = nothing) }. Both sides are drawn, as the
 * full model's double-sided materials are; a level is then held to it with its back faces culled (`compareCoverage`).
 */
export function referenceViews(tris, { views = INSPECTION, metresPerPixel = 0.02 } = {}) {
  const box = bounds(tris);
  return views.map(v => {
    const f = frame(box, direction(v.azimuth, v.elevation), metresPerPixel);
    const { depth, triangle } = rasterize(tris, f, { sides: 'both' });
    const part = new Uint8Array(triangle.length).fill(255);
    for (let i = 0; i < triangle.length; i++) if (triangle[i]) part[i] = tris.part[Math.abs(triangle[i]) - 1];
    return { name: v.name, azimuth: v.azimuth, elevation: v.elevation, frame: f, depth, part };
  });
}

/**
 * Holds a level to the reference, per view and with the level's back faces culled. A pixel is lost when the reference is solid
 * there and the level shows nothing (`hole`), or shows something more than `depthM` behind it (`sunk`: the far wall or a cavity
 * through a missing panel), or shows another part where the reference's part is uniform round the pixel (`part`: a dark patch in
 * the paint). Pixels within `edgePx` of a step in the reference's depth or of its outline are not judged: a level's edges move.
 * A slit is narrower than that, so what shows nothing at all is also counted on its own, off the outline only: `throughCm2` is how
 * much of the background a view shows through the model, the line of street under a roof edge or between a tyre and its rim.
 * Returns per view { name, judged, lost, lostPct, largestCm2 (the largest connected lost piece), throughCm2, box } and the worst of them.
 */
export function compareCoverage(tris, reference, { depthM = 0.08, edgePx = 2, stepM = 0.05, samePart = (a, b) => a === b } = {}) {
  const views = [];
  for (const ref of reference) {
    const { width: w, height: h, metresPerPixel: m } = ref.frame;
    const { depth, triangle } = rasterize(tris, ref.frame, { sides: 'front' });
    const lost = new Uint8Array(w * h);
    let judged = 0, count = 0, through = 0;
    for (let y = edgePx; y < h - edgePx; y++) for (let x = edgePx; x < w - edgePx; x++) {
      const i = y * w + x;
      if (ref.part[i] === 255) continue;
      let flat = true, uniform = true, within = true;
      for (let dy = -edgePx; dy <= edgePx && within; dy++) for (let dx = -edgePx; dx <= edgePx; dx++) {
        const j = i + dy * w + dx;
        if (ref.part[j] === 255) { within = flat = false; break; }
        if (Math.abs(ref.depth[j] - ref.depth[i]) > stepM * (Math.abs(dx) + Math.abs(dy))) flat = false;
        if (ref.part[j] !== ref.part[i]) uniform = false;
      }
      if (within && !triangle[i]) through++;
      if (!flat) continue;
      judged++;
      const t = triangle[i];
      if (!t || depth[i] < ref.depth[i] - depthM || (uniform && !samePart(ref.part[i], tris.part[t - 1]))) { lost[i] = 1; count++; }
    }
    const piece = largestPiece(lost, w, h);
    views.push({ name: ref.name, judged, lost: count, lostPct: judged ? round((count / judged) * 100) : 0, largestCm2: round(piece.n * m * m * 1e4), throughCm2: round(through * m * m * 1e4), box: piece.box, mask: lost });
  }
  return { views, lostPct: Math.max(...views.map(v => v.lostPct)), largestCm2: Math.max(...views.map(v => v.largestCm2)), throughCm2: Math.max(...views.map(v => v.throughCm2)) };
}

/** Whether a comparison stays within a level's limits. */
export const covers = (c, { maxLostPct, maxPieceCm2, maxThroughCm2 = Infinity }) => c.lostPct <= maxLostPct && c.largestCm2 <= maxPieceCm2 && c.throughCm2 <= maxThroughCm2;

const MAGIC = 'GSCOV1\0\0';

/**
 * Reference views as one small file (about 100 kB for a car at 2 cm a pixel), so a consumer's own test can hold what its engine
 * imported to the full model without the full model. Little endian: "GSCOV1\0\0", then raw deflate of u32 views and, per view:
 * u8 name length, name (ascii), f32 x 9 (right, up, back), f32 metresPerPixel, originX, originY, depthBase, depthStep, u16 width,
 * height, u16 x width*height depths (0 = nothing, else base + (v - 1) * step; each stored as the difference to the one before it),
 * u8 x width*height parts (255 = nothing).
 */
export function packReference(reference, { depthStepM = 0.004 } = {}) {
  const chunks = [u32(reference.length)];
  for (const { name, frame: f, depth, part } of reference) {
    let base = Infinity;
    for (const d of depth) if (d !== -Infinity && d < base) base = d;
    if (base === Infinity) base = 0;
    const head = Buffer.alloc(1 + name.length + 14 * 4 + 4);
    let o = head.writeUInt8(name.length, 0);
    o += head.write(name, o, 'latin1');
    for (const v of [...f.right, ...f.up, ...f.back, f.metresPerPixel, f.originX, f.originY, base, depthStepM]) o = head.writeFloatLE(v, o);
    head.writeUInt16LE(f.height, head.writeUInt16LE(f.width, o));
    const depths = Buffer.alloc(depth.length * 2);
    let before = 0;
    for (let i = 0; i < depth.length; i++) { const v = depth[i] === -Infinity ? 0 : Math.min(65535, Math.round((depth[i] - base) / depthStepM) + 1); depths.writeUInt16LE((v - before) & 0xffff, i * 2); before = v; }
    chunks.push(head, depths, Buffer.from(part));
  }
  return Buffer.concat([Buffer.from(MAGIC, 'latin1'), deflateRawSync(Buffer.concat(chunks), { level: 9 })]);
}

/** The views of a `packReference` file, ready for `compareCoverage`. */
export function unpackReference(bytes) {
  if (bytes.toString('latin1', 0, 8) !== MAGIC) throw new Error('not a GSCOV1 reference file');
  const b = inflateRawSync(bytes.subarray(8)), views = [];
  let o = 4;
  const f32 = () => { const v = b.readFloatLE(o); o += 4; return v; }, vec = () => [f32(), f32(), f32()];
  for (let n = b.readUInt32LE(0); n > 0; n--) {
    const length = b[o], name = b.toString('latin1', o + 1, o + 1 + length); o += 1 + length;
    const frame = { right: vec(), up: vec(), back: vec(), metresPerPixel: f32(), originX: f32(), originY: f32() }, base = f32(), step = f32();
    frame.width = b.readUInt16LE(o); frame.height = b.readUInt16LE(o + 2); o += 4;
    const pixels = frame.width * frame.height, depth = new Float32Array(pixels);
    let v = 0;
    for (let i = 0; i < pixels; i++, o += 2) { v = (v + b.readUInt16LE(o)) & 0xffff; depth[i] = v ? base + (v - 1) * step : -Infinity; }
    views.push({ name, frame, depth, part: new Uint8Array(b.subarray(o, o + pixels)) }); o += pixels;
  }
  return views;
}

const u32 = v => { const b = Buffer.alloc(4); b.writeUInt32LE(v); return b; };

/** The largest 4-connected piece of a mask: { n, box: [x0, y0, x1, y1] }. Consumes a copy. */
function largestPiece(mask, w, h) {
  const left = mask.slice(), stack = [];
  let best = { n: 0, box: null };
  for (let s = 0; s < left.length; s++) {
    if (!left[s]) continue;
    let n = 0, x0 = w, x1 = -1, y0 = h, y1 = -1;
    left[s] = 0; stack.push(s);
    while (stack.length) {
      const i = stack.pop(), x = i % w, y = (i / w) | 0;
      n++; x0 = Math.min(x0, x); x1 = Math.max(x1, x); y0 = Math.min(y0, y); y1 = Math.max(y1, y);
      if (x > 0 && left[i - 1]) { left[i - 1] = 0; stack.push(i - 1); }
      if (x < w - 1 && left[i + 1]) { left[i + 1] = 0; stack.push(i + 1); }
      if (y > 0 && left[i - w]) { left[i - w] = 0; stack.push(i - w); }
      if (y < h - 1 && left[i + w]) { left[i + w] = 0; stack.push(i + w); }
    }
    if (n > best.n) best = { n, box: [x0, y0, x1, y1] };
  }
  return best;
}

const round = v => Math.round(v * 100) / 100;
