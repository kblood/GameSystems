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
