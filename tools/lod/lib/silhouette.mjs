// Silhouette metrics: how much of the outline a level changes, for the whole model (per review view) and per part
// (each part framed on its own LOD0 bounds, so a lamp is judged at its own scale), plus the screen-size "pop" at a
// level's switch distance: both levels drawn at the pixel size the player will actually see them.
import { fitView, maskArea, maskDiff, partsBounds, render } from './raster.mjs';

const PART_SIZE = 64;

/** Whole-model outline change per view: { [view]: { changePct, iouPct } } and the masks (for the sheet). */
export function modelSilhouette(referenceParts, levelParts, views, size) {
  const out = {};
  for (const view of views) {
    const a = render(referenceParts, view, size, { shade: false }).mask;
    const b = render(levelParts, view, size, { shade: false }).mask;
    const d = maskDiff(a, b);
    out[view.name] = { changePct: round(d.changePct), iouPct: round(d.iouPct) };
  }
  return out;
}

const groupByName = parts => {
  const map = new Map();
  for (const part of parts) { if (!map.has(part.name)) map.set(part.name, []); map.get(part.name).push(part); }
  return map;
};

/**
 * Per-part outline change of `levelParts` against `referenceParts` (both lists from sceneParts), judged only for parts
 * whose LOD0 screen area is at least `minAreaPct` of the model's in some view. `ignore(name)` skips parts that were
 * dropped or merged on purpose. Returns [{ part, changePct, areaPct, missing }] sorted worst first.
 */
export function partSilhouettes(referenceParts, levelParts, views, { size = 160, minAreaPct = 0.4, ignore = () => false } = {}) {
  const reference = groupByName(referenceParts), level = groupByName(levelParts);
  const modelAreas = views.map(view => maskArea(render(referenceParts, view, size, { shade: false }).mask) || 1);
  const out = [];
  for (const [name, parts] of reference) {
    if (ignore(name)) continue;
    const areaPct = Math.max(...views.map((view, i) => (maskArea(render(parts, view, size, { shade: false }).mask) / modelAreas[i]) * 100));
    if (areaPct < minAreaPct) continue;
    const other = level.get(name);
    if (!other) { out.push({ part: name, changePct: 100, areaPct: round(areaPct), missing: true }); continue; }
    const bounds = partsBounds(parts);
    let changed = 0, area = 0;
    for (const view of views) {
      const framed = fitView(view, bounds);
      const a = render(parts, framed, PART_SIZE, { shade: false }).mask;
      const b = render(other, framed, PART_SIZE, { shade: false }).mask;
      const d = maskDiff(a, b);
      changed += (d.changePct / 100) * d.area; area += d.area;
    }
    out.push({ part: name, changePct: round(area ? (changed / area) * 100 : 0), areaPct: round(areaPct), missing: false });
  }
  return out.sort((a, b) => b.changePct - a.changePct);
}

/** `mask` eroded by `radius` pixels (a pixel stays only when the whole cross of that radius around it is covered). */
export function erode(mask, size, radius) {
  const out = new Uint8Array(mask.length);
  for (let y = radius; y < size - radius; y++) for (let x = radius; x < size - radius; x++) {
    let ok = mask[y * size + x];
    for (let d = 1; d <= radius && ok; d++) ok = mask[(y + d) * size + x] && mask[(y - d) * size + x] && mask[y * size + x + d] && mask[y * size + x - d];
    out[y * size + x] = ok ? 1 : 0;
  }
  return out;
}

/** Background pixels of `mask` reachable from the image border (4-connected): everything else uncovered is a hole. */
function outside(mask, size) {
  const out = new Uint8Array(mask.length), stack = [];
  const seed = i => { if (!mask[i] && !out[i]) { out[i] = 1; stack.push(i); } };
  for (let i = 0; i < size; i++) { seed(i); seed((size - 1) * size + i); seed(i * size); seed(i * size + size - 1); }
  while (stack.length) {
    const k = stack.pop(), x = k % size;
    if (x > 0) seed(k - 1); if (x < size - 1) seed(k + 1); if (k >= size) seed(k - size); if (k < mask.length - size) seed(k + size);
  }
  return out;
}

/**
 * See-through: holes in the level's own outline where LOD0 is solid. A pixel counts when LOD0 covers it well inside its
 * outline (eroded by `erodePx`), the level leaves it uncovered, and the level's coverage closes around it (the uncovered
 * pixel does not connect to the image border): a door shut line whose cabin is gone, a dropped panel, a gap between
 * pieces. An outline that only shrinks is not see-through (the outline metrics judge that). Connected pieces of at least
 * `minPx` pixels are reported. Returns { px, pct (of the eroded area), components: [{ n, box: [x0, y0, x1, y1] }] }.
 */
export function seeThrough(referenceParts, levelParts, view, size, { erodePx = 3, minPx = 3, referenceMask = null } = {}) {
  const inner = referenceMask ?? erode(render(referenceParts, view, size, { shade: false }).mask, size, erodePx);
  const { mask } = render(levelParts, view, size, { shade: false });
  const exterior = outside(mask, size);
  const lost = new Uint8Array(mask.length);
  let area = 0;
  for (let i = 0; i < mask.length; i++) { area += inner[i]; lost[i] = inner[i] && !mask[i] && !exterior[i] ? 1 : 0; }
  const components = [];
  const stack = [];
  for (let j = 0; j < lost.length; j++) {
    if (lost[j] !== 1) continue;
    let n = 0, x0 = size, x1 = -1, y0 = size, y1 = -1;
    lost[j] = 2; stack.push(j);
    while (stack.length) {
      const k = stack.pop(); n++;
      const x = k % size, y = (k / size) | 0;
      if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
      for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
        const xx = x + dx, yy = y + dy;
        if (xx < 0 || yy < 0 || xx >= size || yy >= size) continue;
        const m = yy * size + xx;
        if (lost[m] === 1) { lost[m] = 2; stack.push(m); }
      }
    }
    if (n >= minPx) components.push({ n, box: [x0, y0, x1, y1] });
  }
  components.sort((a, b) => b.n - a.n);
  const px = components.reduce((sum, c) => sum + c.n, 0);
  return { px, pct: area ? Math.round((px / area) * 1e6) / 1e4 : 0, components, lost };
}

/** Pixel height of an object of `diameterM` at `distanceM` on a `viewportHeightPx` screen with vertical `fovDeg`. */
export const screenPixels = (diameterM, distanceM, { fovDeg = 60, viewportHeightPx = 1080 } = {}) =>
  (viewportHeightPx * diameterM) / (2 * distanceM * Math.tan((fovDeg * Math.PI) / 360));

/**
 * The switch from `previousParts` to `levelParts` at `distanceM`, seen through `view` at true screen size.
 * Returns { px, popPct, previous, next } where previous / next are { rgba, mask, size } at that pixel size.
 */
export function popAtDistance(previousParts, levelParts, view, distanceM, screen) {
  const px = Math.max(4, Math.min(512, Math.round(screenPixels(view.halfSize * 2, distanceM, screen))));
  const previous = render(previousParts, view, px), next = render(levelParts, view, px);
  return { px, popPct: popFromImages(previous, next), previous, next };
}

/** % of covered pixels that differ between two same-size shots (coverage, or a colour step > 40 of 255). */
export function popFromImages(previous, next) {
  const n = previous.mask.length;
  let union = 0, differ = 0;
  for (let i = 0; i < n; i++) {
    const a = previous.mask[i], b = next.mask[i];
    if (!a && !b) continue;
    union++;
    if (a !== b) { differ++; continue; }
    const o = i * 4;
    const delta = Math.max(Math.abs(previous.rgba[o] - next.rgba[o]), Math.abs(previous.rgba[o + 1] - next.rgba[o + 1]), Math.abs(previous.rgba[o + 2] - next.rgba[o + 2]));
    if (delta > 40) differ++;
  }
  return round(union ? (differ / union) * 100 : 0);
}

const round = v => Math.round(v * 100) / 100;
