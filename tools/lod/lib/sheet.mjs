// The contact sheet: one PNG an agent (or a person) reads instead of iterating in Blender.
//   rows     LOD0, LOD1, ... (label: triangles, draw calls)
//   columns  the four review views shaded, then the same four as a silhouette overlay against LOD0
//            (grey = both, red = lost, blue = gained; the % is the outline change)
//   bottom   each switch at true screen size: the outgoing and incoming level at the switch distance, scaled up
//            with nearest-neighbour so a pixel is a pixel, and their difference
// Tiles come from the CPU rasterizer (lib/raster.mjs) or from Blender renders (tools/blender/lod_sheet.py): both are
// { rgba, mask, size }, composed here with sharp.
import { mkdir } from 'node:fs/promises';
import { dirname } from 'node:path';
import sharp from 'sharp';
import { diffImage } from './raster.mjs';

const LABEL = 118, HEADER = 30, CAPTION = 18, GAP = 4;
const esc = s => String(s).replace(/[<>&"']/g, c => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;', '"': '&quot;', "'": '&apos;' }[c]));
const kfmt = n => (n >= 10000 ? `${(n / 1000).toFixed(1)}k` : String(n));

async function tilePng(rgba, size, target, background) {
  let img = sharp(Buffer.from(rgba.buffer, rgba.byteOffset, rgba.byteLength), { raw: { width: size, height: size, channels: 4 } });
  if (size !== target) img = img.resize(target, target, { kernel: size < target ? 'nearest' : 'lanczos3' });
  const fg = await img.png().toBuffer();
  return sharp({ create: { width: target, height: target, channels: 4, background } }).composite([{ input: fg }]).png().toBuffer();
}

/**
 * levels: [{ level, triangles, primitives, tiles: [{ rgba, mask, size }] per view }] (LOD0 first)
 * views: [{ name }]; switches: [{ from, to, distanceM, px, popPct, previous, next }] (optional)
 * silhouettes: per level index { [view]: { changePct } } (optional)
 */
export async function composeSheet({ title, levels, views, switches = [], silhouettes = [], tile = 192, out }) {
  const columns = views.length * 2;
  const width = LABEL + columns * (tile + GAP);
  const rowHeight = tile + CAPTION + GAP;
  const switchCols = 3, perRow = Math.max(1, Math.floor(columns / switchCols));
  const switchRows = Math.ceil(switches.length / perRow);
  const height = HEADER + CAPTION + levels.length * rowHeight + (switchRows ? HEADER + switchRows * rowHeight : 0) + GAP;
  const composites = [];
  const text = [];
  const label = (x, y, s, { size = 12, weight = 'normal', anchor = 'start', fill = '#222' } = {}) =>
    text.push(`<text x="${x}" y="${y}" font-family="Segoe UI, DejaVu Sans, Arial, sans-serif" font-size="${size}" font-weight="${weight}" text-anchor="${anchor}" fill="${fill}">${esc(s)}</text>`);
  label(8, 20, title, { size: 15, weight: 'bold' });
  views.forEach((view, i) => {
    label(LABEL + i * (tile + GAP) + tile / 2, HEADER + 13, view.name, { anchor: 'middle' });
    label(LABEL + (views.length + i) * (tile + GAP) + tile / 2, HEADER + 13, `${view.name} vs LOD0`, { anchor: 'middle' });
  });
  const reference = levels[0];
  for (const [r, level] of levels.entries()) {
    const y = HEADER + CAPTION + r * rowHeight;
    label(8, y + 22, `LOD${level.level}`, { size: 16, weight: 'bold' });
    label(8, y + 42, `${kfmt(level.triangles)} tris`);
    label(8, y + 58, `${level.primitives} draws`);
    if (level.note) label(8, y + 74, level.note, { size: 10, fill: '#a33' });
    for (const [c, shot] of level.tiles.entries()) {
      composites.push({ input: await tilePng(shot.rgba, shot.size, tile, '#e6e7e9'), left: LABEL + c * (tile + GAP), top: y });
      const diff = diffImage(reference.tiles[c].mask, shot.mask, shot.size);
      composites.push({ input: await tilePng(diff, shot.size, tile, '#ffffff'), left: LABEL + (views.length + c) * (tile + GAP), top: y });
      const s = silhouettes[r]?.[views[c].name];
      if (r > 0 && s) label(LABEL + (views.length + c) * (tile + GAP) + tile / 2, y + tile + 13, `outline ${s.changePct}% changed`, { size: 11, anchor: 'middle', fill: s.changePct > 6 ? '#c00' : '#333' });
    }
  }
  if (switchRows) {
    const top = HEADER + CAPTION + levels.length * rowHeight;
    label(8, top + 20, 'At the switch distance, true screen size (nearest-neighbour zoom): outgoing | incoming | difference', { size: 13, weight: 'bold' });
    for (const [i, sw] of switches.entries()) {
      const row = Math.floor(i / perRow), col = (i % perRow) * switchCols;
      const y = top + HEADER + row * rowHeight;
      const x = c => LABEL + (col + c) * (tile + GAP);
      composites.push({ input: await tilePng(sw.previous.rgba, sw.px, tile, '#e6e7e9'), left: x(0), top: y });
      composites.push({ input: await tilePng(sw.next.rgba, sw.px, tile, '#e6e7e9'), left: x(1), top: y });
      composites.push({ input: await tilePng(diffImage(sw.previous.mask, sw.next.mask, sw.px), sw.px, tile, '#ffffff'), left: x(2), top: y });
      label(x(0), y + tile + 13, `LOD${sw.from} -> LOD${sw.to} at ${sw.distanceM} m (${sw.px} px): ${sw.popPct}% of pixels change`, { size: 11, fill: sw.popPct > 10 ? '#c00' : '#333' });
    }
  }
  const svg = Buffer.from(`<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}">${text.join('')}</svg>`);
  await mkdir(dirname(out), { recursive: true });
  await sharp({ create: { width, height, channels: 4, background: '#fafafa' } })
    .composite([...composites, { input: svg, left: 0, top: 0 }]).png({ compressionLevel: 9 }).toFile(out);
  return { path: out, width, height };
}
