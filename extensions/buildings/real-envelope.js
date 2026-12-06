// Builds the exterior shell of a real-profile building FROM its facade spec, so the massing a player walks past and the
// bays R7-4's renderer reads can never disagree: every opening, pane and door below is a bay of a face row.
import { DOORS, WINDOWS } from './real-scale.js';
import { C, leaf } from './real-parts.js';

const GLAZED = new Set(['window', 'storefront', 'curtain', 'ribbon', 'balcony']);
const DEFAULT_GLAZING = {
  window: { inset: 0.8, sill: 0.9, head: 2.3 }, storefront: { inset: 0.04, sill: 0.45, head: 3.2 }, curtain: { inset: 0.02, sill: 0.9, head: 3.5 },
  ribbon: { inset: 0.02, sill: 0.9, head: 3.5 }, balcony: { inset: 0.3, sill: 0.0, head: 2.1 },
};

/** The sill and head of a glazed bay, filled from the defaults for its kind (heights from the storey base). */
export const glazingOf = b => ({ ...DEFAULT_GLAZING[b.kind], ...b.glazing });

/**
 * Walls, openings, panes, door leaves and mullions for every face row. `opts`: wall colour, `thick`, the light id the
 * lit panes glow with, `random` (which panes are lit), `lit` the fraction of glazed bays lit at night, `frame` colour,
 * `doorExtra(bay)` extra door options (lock, business, property). Returns the doors it made.
 */
export function envelope(s, id, faces, { wall, thick = 0.25, light = null, random = null, lit = 0.45, frame = C.FRAME, doorExtra = () => ({}), litBand = 0.42 } = {}) {
  const made = [];
  for (const f of faces) {
    const [ox, , oz] = f.origin, ux = Math.round(Math.cos(f.yaw)), uz = -Math.round(Math.sin(f.yaw)), nx = Math.round(Math.sin(f.yaw)), nz = Math.round(Math.cos(f.yaw));
    const pos = (t, y, out = 0) => [ox + ux * t + nx * out, y, oz + uz * t + nz * out];
    const alongX = Math.abs(ux) === 1;
    const paneSize = (w, h) => alongX ? [w, h, 0.05] : [0.05, h, w];
    const trimSize = (w, h) => alongX ? [w, h, 0.12] : [0.12, h, w];
    for (const r of f.rows) for (let k = 0; k < r.repeat; k++) {
      const h = r.y1 - r.y0, base = r.y0 + k * h;
      const holes = [], leaves = [];
      // Runs of ribbon and curtain bays make ONE opening (the mullions are the facade renderer's, not geometry).
      const bays = [];
      for (const b of r.bays) {
        const last = bays[bays.length - 1];
        if ((b.kind === 'ribbon' || b.kind === 'curtain') && last && last.kind === b.kind && last.to === b.from && !last.door) bays[bays.length - 1] = { ...last, to: b.to, width: last.width + b.width, merged: (last.merged ?? 1) + 1 };
        else bays.push(b);
      }
      for (const b of bays) {
        if (b.kind === 'blank' || b.kind === 'spandrel') continue;
        if (GLAZED.has(b.kind)) {
          const g = glazingOf(b);
          holes.push({ from: b.from + g.inset, to: b.to - g.inset, bottom: g.sill, top: Math.min(g.head, h - 0.05), b, g });
        } else if (b.kind === 'entrance' || b.kind === 'lobby') {
          const dw = DOORS[b.use ?? 'personal'].size, top = Math.min(b.glazing?.head ?? Math.max(dw[1] + 0.3, 2.6), h - 0.05);
          if (b.door) holes.push({ from: b.from, to: b.to, bottom: 0, top, b, door: true });
          else leaves.push({ b, dw });
        } else if (b.kind === 'garage-door' || b.kind === 'loading-door') {
          const dw = DOORS[b.use ?? 'garageDouble'].size;
          if (b.door) holes.push({ from: b.from + (b.width - dw[0]) / 2, to: b.to - (b.width - dw[0]) / 2, bottom: 0, top: dw[1], b, door: true });
          else leaves.push({ b, dw });
        } else if (b.kind === 'open' || b.kind === 'louvre' || b.kind === 'screen') {
          holes.push({ from: b.from, to: b.to, bottom: b.sill ?? 1.0, top: h - 0.5, b, open: true });
        }
      }
      for (const { b, dw } of leaves) {   // a door that is only a picture of one (exterior tier): a flat leaf on the wall
        const mid = (b.from + b.to) / 2, w = Math.min(dw[0], b.width - 0.05);
        s.trim(pos(mid, base + dw[1] / 2, 0.09), trimSize(w, dw[1]), b.color ?? '#5b6670');
        s.trim(pos(mid, base + dw[1] + 0.05, 0.1), trimSize(w + 0.2, 0.1), '#e9e5da');
      }
      s.wall(ox, oz, ox + ux * f.length, oz + uz * f.length, base, h, thick, wall, holes.map(({ from, to, bottom, top }) => ({ from, to, bottom, top })));
      for (const o of holes) {
        const { b } = o, w = o.to - o.from, mid = (o.from + o.to) / 2, ph = o.top - o.bottom;
        const glow = light ? (random ? random() < lit : true) : false;
        const paneExtra = glow ? { light, level: litBand * (0.7 + (random ? random() * 0.6 : 0.3)) } : {};
        if (o.open) { if (b.kind !== 'open') s.detail(pos(mid, base + (o.bottom + o.top) / 2, 0), trimSize(w - 0.1, ph - 0.1), '#8d949a'); continue; }
        if (o.door) {
          const row = DOORS[b.use ?? (b.kind === 'entrance' || b.kind === 'lobby' ? 'personal' : 'garageDouble')];
          const dwid = Math.min(row.size[0], w), dl = mid - dwid / 2, dr = mid + dwid / 2;
          if (b.kind === 'entrance' || b.kind === 'lobby') {
            if (dl - o.from > 0.1) s.pane(`${id}:${f.id}-${r.id}-${b.from}-l`, pos((o.from + dl) / 2, base + o.top / 2, 0), paneSize(dl - o.from - 0.04, o.top - 0.04), paneExtra);
            if (o.to - dr > 0.1) s.pane(`${id}:${f.id}-${r.id}-${b.from}-r`, pos((dr + o.to) / 2, base + o.top / 2, 0), paneSize(o.to - dr - 0.04, o.top - 0.04), paneExtra);
            if (o.top - row.size[1] > 0.15) s.pane(`${id}:${f.id}-${r.id}-${b.from}-t`, pos(mid, base + (row.size[1] + o.top) / 2, 0), paneSize(dwid, o.top - row.size[1] - 0.04), paneExtra);
          }
          if (b.door) made.push(leaf(s, b.door, b.use ?? (b.kind === 'garage-door' ? 'garageDouble' : 'personal'), pos(mid, base, 0), { yaw: f.yaw, ...(b.doorKind ? { kind: b.doorKind } : {}), ...doorExtra(b) }));
          continue;
        }
        s.pane(`${id}:${f.id}-${r.id}-${k}-${b.from}`, pos(mid, base + o.bottom + ph / 2, 0), paneSize(w - 0.08, ph - 0.08), paneExtra);
        if (b.kind === 'storefront' || b.kind === 'curtain') {
          s.trim(pos(o.from, base + o.bottom + ph / 2, 0), trimSize(0.08, ph), frame);
          s.trim(pos(o.to, base + o.bottom + ph / 2, 0), trimSize(0.08, ph), frame);
        } else {
          s.trim(pos(mid, base + o.bottom - 0.04, 0.06), trimSize(w + 0.2, 0.08), '#e9e5da');   // sill
          s.trim(pos(o.from, base + o.bottom + ph / 2, 0), trimSize(0.06, ph), frame); s.trim(pos(o.to, base + o.bottom + ph / 2, 0), trimSize(0.06, ph), frame);
        }
        if (b.kind === 'balcony') {
          const depth = b.balcony ?? 1.6;
          s.box(pos(mid, base - 0.1, depth / 2), alongX ? [w + 0.8, 0.2, depth] : [depth, 0.2, w + 0.8], '#d8d3c6');
          const L = w + 0.8; // rail front and ends
          s.trim(pos(mid, base + 0.55, depth), trimSize(L, 1.0), '#9aa3a7');
        }
      }
    }
  }
  return made;
}

/** Floor slabs between storeys and a roof slab with a parapet, over a box footprint. `levels` are the slab tops (y). */
export function floors(s, [x0, x1, zb, zf], levels, color = C.CONCRETE, { holes = [], inset = 0.1, slab = 0.3 } = {}) {
  for (const y of levels) s.slab(x0 + inset, x1 - inset, zb + inset, zf - inset, y, slab, color, holes);
}

export function roofEdge(s, [x0, x1, zb, zf], y, parapet, color, thickness = 0.25) {
  s.slab(x0 - 0.1, x1 + 0.1, zb - 0.1, zf + 0.1, y + 0.3, 0.3, C.CONCRETE);
  for (const [a, b, c, e] of [[x0, zb, x1, zb], [x0, zf, x1, zf], [x0, zb, x0, zf], [x1, zb, x1, zf]]) s.rail(a, b, c, e, y + 0.3, parapet, color, thickness);
}
