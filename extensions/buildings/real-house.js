// Real-size house (R7-3): a 17.4 x 12 m = 209 m2 single-storey house with a two-car garage, lanai and pool on a 21 x 37.5 m
// = 788 m2 lot (NAHB median new lot 780-794 m2, Census median new home 212 m2). Tier C: exterior only; its doors are flat leaves.
import { createShell, emptyDescriptor } from './grammar.js';
import { STOREY } from './real-scale.js';
import { bay, face, facadeSpec, row, windowBay } from './real-facade.js';
import { envelope } from './real-envelope.js';
import { C, PI, STUCCO, TRIM, driveways, paved, pick, realDescriptor } from './real-parts.js';

export function houseReal(id, { random, name, kerb = 0.16, edge = 21.75 }) {
  const d = emptyDescriptor(id, 'house-real');
  const s = createShell(d);
  const wall = pick(random, STUCCO), accent = pick(random, TRIM), roofColor = pick(random, ['#b5603f', '#8a5a44', '#7d7f84', '#a8553a']);
  const H = 3.2, OV = 0.9,  [x0, x1, zb, zf] = [-8.7, 8.7, -1, 11], W = x1 - x0, D = zf - zb;
  const L = { win: `${id}:windows`, porch: `${id}:porch`, pool: `${id}:pool` };
  s.light(L.win, 'window'); s.light(L.porch, 'walkway'); s.light(L.pool, 'pool');
  paved(s, [0, 0.006, 0], [21, 0.012, 37.5], C.GRASS);
  paved(s, [-5.8, 0.012, 15.0], [5.8, 0.012, 7.8], '#b7b3a8');                    // driveway to the road
  paved(s, [0.7, 0.012, 14.4], [1.4, 0.012, 7.0], '#cfc9bb');                     // front walk
  driveways(s, [-5.8], edge, kerb, 5.8);
  const w = (n, win, card = 'apartment') => windowBay(n, { win, sill: 0.8, head: 2.3, card });
  const faces = [
    face('street', { origin: [x0, zf], yaw: 0, length: W, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] },
      [bay('garage-door', 5.8, { use: 'garageDouble' }), bay('blank', 0.6), w(2.2, 1.8), bay('entrance', 1.6, { use: 'residential', color: accent }), w(2.2, 1.8), bay('blank', 0.6), w(4.4, 1.8)])]),
    face('east', { origin: [x1, zf], yaw: PI / 2, length: D, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('blank', 2.0), w(2.4, 1.8), bay('blank', 3.0), w(2.4, 1.8), bay('blank', 2.2)])]),
    face('back', { origin: [x1, zb], yaw: PI, length: W, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('blank', 1.4), w(3.0, 1.8), bay('storefront', 6.0, { card: 'apartment', glazing: { inset: 0.05, sill: 0.0, head: 2.2 } }), w(3.0, 1.8), w(3.0, 1.8), bay('blank', 1.0)])]),
    face('west', { origin: [x0, zb], yaw: -PI / 2, length: D, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('blank', 2.2), w(2.4, 1.8), bay('blank', 3.0), w(2.4, 1.8), bay('blank', 2.0)])]),
  ];
  envelope(s, id, faces, { wall, thick: 0.25, light: L.win, random, lit: 0.4, litBand: 0.5, frame: '#e9e5da' });
  s.slab(x0, x1, zb, zf, H + 0.1, 0.2, '#e9e5da');                                 // ceiling plate under the roof
  // Gable roof (4:12), ridge along x at z = 5; eaves 0.9 m out; stucco gable ends stacked in six steps.
  const ridge = 5, rise = 2.7;
  for (const [ze, name] of [[zf + OV, 'front'], [zb - OV, 'back']]) s.ramp(0, W + 2 * OV, ze, H, ridge, H + rise, 0.2, roofColor);
  for (const sx of [x0, x1]) for (let i = 0; i < 6; i++) { const half = (D / 2) * (1 - i / 6), top = rise * (1 - half / (D / 2 + OV)) - 0.03; if (top > 0.05) s.box([sx, H + top / 2, ridge], [0.25, top, 2 * half], wall); }
  s.trim([0, H + rise + 0.05, ridge], [W + 2 * OV + 0.1, 0.2, 0.35], roofColor);
  s.trim([0, H + 0.12, zf + OV + 0.02], [W + 2 * OV + 0.1, 0.24, 0.1], '#e9e5da'); s.trim([0, H + 0.12, zb - OV - 0.02], [W + 2 * OV + 0.1, 0.24, 0.1], '#e9e5da');
  // Entry porch, garage door panels, mailbox.
  s.slab(-1.3, 2.7, zf, zf + 1.8, H - 0.1, 0.18, '#d5d2cb'); for (const x of [-1.1, 2.5]) s.box([x, (H - 0.1) / 2, zf + 1.65], [0.2, H - 0.1, 0.2], '#e9e5da');
  s.trim([-5.8, H - 0.45, zf + 0.07], [5.8, 0.1, 0.06], '#e9e5da');
  s.box([8.0, 0.55, 16.6], [0.1, 1.1, 0.1], '#59606a'); s.box([8.0, 1.17, 16.6], [0.46, 0.2, 0.2], '#3c464b');
  s.trim([0.7, H - 0.3, zf + 0.12], [0.3, 0.12, 0.12], '#ffe2b0'); s.pool([0.7, 0.03, zf + 2.0], 1.6, '#ffe2b0', L.porch, { level: 0.35 });
  // Lanai and pool behind: a 17.4 x 6 m deck, a 4.5 x 9 m pool, a screen cage (frame only) 3.4 m high.
  paved(s, [0, 0.03, -7.0], [17.4, 0.04, 12], '#d9d3c4');
  s.lit([0, 0.065, -8.0], [9, 0.02, 4.5], '#5fb6c9', L.pool, { level: 0.75, water: true });
  for (const [x, z, ww, dd] of [[0, -5.65, 9.4, 0.2], [0, -10.35, 9.4, 0.2], [-4.6, -8, 0.2, 4.7], [4.6, -8, 0.2, 4.7]]) s.trim([x, 0.08, z], [ww, 0.1, dd], '#efe9dc');
  const cage = [[-8.7, zb, 8.7, zb], [-8.7, -12.9, 8.7, -12.9], [-8.7, zb, -8.7, -12.9], [8.7, zb, 8.7, -12.9]];
  for (const [a, b, c, e] of cage) { const n = Math.max(1, Math.round(Math.hypot(c - a, e - b) / 3)); for (let i = 0; i <= n; i++) s.trim([a + (c - a) * i / n, 1.7, b + (e - b) * i / n], [0.08, 3.4, 0.08], '#e9e5da'); s.trim([(a + c) / 2, 3.4, (b + e) / 2], [Math.abs(c - a) + 0.1, 0.08, Math.abs(e - b) + 0.1], '#e9e5da'); }
  for (let x = -8.7; x <= 8.7 + 0.01; x += 2.9) s.trim([x, 3.4, -6.95], [0.06, 0.06, 11.9], '#e9e5da');   // the screen roof is open framing, so the pool reads from above
  for (const x of [-2, 2]) s.trim([x, 0.22, -11.6], [0.7, 0.35, 1.9], '#efe9dc', { tag: 'lounger' });
  // A royal palm: a smooth tapering, leaning trunk (fourteen short sections, thin darker growth rings), a crown shaft and fourteen
  // drooping fronds of three segments, each cut as two leaflet panels; shrubs built as stacked, turned boxes so they read rounded.
  const [px, pz] = [6.5, 15.5], TH = 6.6, N = 14, lean = t => 0.35 * t * t;
  for (let i = 0; i < N; i++) {
    const t0 = i / N, w = 0.44 - 0.2 * t0, hgt = TH / N + 0.02;
    s.box([px + lean(t0 + 0.5 / N), 0.15 + (i + 0.5) * TH / N, pz], [w, hgt, w], '#8f7a5e', { yaw: i * 0.3 });
    s.trim([px + lean(t0 + 0.5 / N), 0.15 + i * TH / N, pz], [w + 0.05, 0.05, w + 0.05], '#6f5d46', { yaw: i * 0.3 });
  }
  const cx = px + lean(1), cy = TH + 0.2;
  s.box([cx, cy - 0.35, pz], [0.34, 0.9, 0.34], '#6f9a4a');
  for (let i = 0; i < 14; i++) {
    const yaw = i * 2 * PI / 14 + 0.15, sx = Math.sin(yaw), cz = Math.cos(yaw), k = i % 2 ? 0.85 : 1;
    let [ox, oy, d] = [0, 0, 0];
    for (const [len, pitch, wd] of [[1.7 * k, -0.22, 0.5], [1.7 * k, 0.45, 0.42], [1.3 * k, 1.0, 0.3]]) {
      const mx = cx + sx * (d + len / 2 * Math.cos(pitch)), mz = pz + cz * (d + len / 2 * Math.cos(pitch)), my = cy + 0.1 + oy - Math.sin(pitch) * len / 2;
      for (const o of [-0.2, 0.2]) s.trim([mx + cz * o * 0.9, my, mz - sx * o * 0.9], [wd * 0.6, 0.04, len], i % 3 ? '#4f8a4a' : '#5c9a52', { yaw: yaw + o * 0.9, pitch });
      d += len * Math.cos(pitch); oy -= Math.sin(pitch) * len;
    }
  }
  const shrub = (x, z, r, yaw = 0) => {
    s.box([x, r * 0.3, z], [r * 1.7, r * 0.6, r * 1.5], '#4b7a45', { yaw });
    s.box([x, r * 0.3, z], [r * 1.5, r * 0.62, r * 1.7], '#477443', { yaw: yaw + 0.8 });
    s.box([x + r * 0.05, r * 0.72, z], [r * 1.2, r * 0.5, r * 1.1], '#548a4d', { yaw: yaw + 0.4 });
    s.box([x - r * 0.05, r * 1.02, z], [r * 0.7, r * 0.4, r * 0.7], '#5c9654', { yaw: yaw + 1.1 });
  };
  for (const [x, z, r, yaw] of [[-2.2, 12.9, 0.8, 0.2], [-0.9, 12.8, 0.55, 0.9], [2.6, 12.8, 0.7, 0.5], [3.9, 13.3, 0.5, 0.1], [4.6, 16.4, 0.8, 0.6], [8.9, 13.1, 0.75, 0.3], [-5.2, 18.0, 0.6, 0.4], [9.2, 17.9, 0.6, 0.2]]) shrub(x, z, r, yaw);
  s.spawn(`${id}:resident`, 'resident', [0.7, 0, zf + 3], 0);
  const storeys = [{ use: 'dwelling', height: H }];
  const facade = facadeSpec({ style: 'stucco', palette: { wall, trim: '#e9e5da', accent, glass: '#41575f', roof: roofColor }, storeys, faces,
    trims: { plinth: { height: 0.3 }, eave: { overhang: OV } }, roof: { kind: 'gable', pitch: 5 / 12, ridge: 'x', rise, overhang: OV }, night: { windowLit: { dwelling: 0.4 } } });
  d.name = name;
  return realDescriptor(d, { enterable: 'exterior', lot: [21, 37.5], building: [W, D], storeys, facade, plan: { entrance: [0.7, zf], garage: [5.8, 6.0], pool: [9, 4.5], living: Math.round(W * D) - 36, roofPitch: '5:12' } });
}
