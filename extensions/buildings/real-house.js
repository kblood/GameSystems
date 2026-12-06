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
  paved(s, [3.2, 0.012, 14.2], [1.4, 0.012, 6.4], '#cfc9bb');                     // front walk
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
  s.slab(1.4, 5.0, zf, zf + 1.8, H - 0.1, 0.18, '#d5d2cb'); for (const x of [1.6, 4.8]) s.box([x, (H - 0.1) / 2, zf + 1.65], [0.2, H - 0.1, 0.2], '#e9e5da');
  s.trim([-5.8, H - 0.45, zf + 0.07], [5.8, 0.1, 0.06], '#e9e5da');
  s.box([8.0, 0.55, 16.6], [0.1, 1.1, 0.1], '#59606a'); s.box([8.0, 1.17, 16.6], [0.46, 0.2, 0.2], '#3c464b');
  s.trim([3.2, H - 0.3, zf + 0.12], [0.3, 0.12, 0.12], '#ffe2b0'); s.pool([3.2, 0.03, zf + 2.0], 1.6, '#ffe2b0', L.porch, { level: 0.35 });
  // Lanai and pool behind: a 17.4 x 6 m deck, a 4.5 x 9 m pool, a screen cage (frame only) 3.4 m high.
  paved(s, [0, 0.03, -7.0], [17.4, 0.04, 12], '#d9d3c4');
  s.lit([0, 0.065, -8.0], [9, 0.02, 4.5], '#5fb6c9', L.pool, { level: 0.75, water: true });
  for (const [x, z, ww, dd] of [[0, -5.65, 9.4, 0.2], [0, -10.35, 9.4, 0.2], [-4.6, -8, 0.2, 4.7], [4.6, -8, 0.2, 4.7]]) s.trim([x, 0.08, z], [ww, 0.1, dd], '#efe9dc');
  const cage = [[-8.7, zb, 8.7, zb], [-8.7, -12.9, 8.7, -12.9], [-8.7, zb, -8.7, -12.9], [8.7, zb, 8.7, -12.9]];
  for (const [a, b, c, e] of cage) { const n = Math.max(1, Math.round(Math.hypot(c - a, e - b) / 3)); for (let i = 0; i <= n; i++) s.trim([a + (c - a) * i / n, 1.7, b + (e - b) * i / n], [0.08, 3.4, 0.08], '#e9e5da'); s.trim([(a + c) / 2, 3.4, (b + e) / 2], [Math.abs(c - a) + 0.1, 0.08, Math.abs(e - b) + 0.1], '#e9e5da'); }
  for (let x = -8.7; x <= 8.7 + 0.01; x += 2.9) s.trim([x, 3.4, -6.95], [0.06, 0.06, 11.9], '#e9e5da');   // the screen roof is open framing, so the pool reads from above
  for (const x of [-2, 2]) s.trim([x, 0.22, -11.6], [0.7, 0.35, 1.9], '#efe9dc', { tag: 'lounger' });
  // A royal palm in the front yard: a tapering, slightly leaning trunk of seven rings and a crown of drooping fronds; low shrub beds
  // instead of a hedge.
  const [px, pz] = [6.5, 15.5];
  for (let i = 0; i < 7; i++) { const t = i / 7; s.box([px + 0.12 * t * t * 3, 0.45 + i * 0.9, pz], [0.42 - 0.16 * t, 0.9, 0.42 - 0.16 * t], i % 2 ? '#9a8468' : '#8a7358'); }
  const [cx, cy] = [px + 0.12 * 3 * 0.8, 6.75];
  s.box([cx, cy - 0.2, pz], [0.5, 0.7, 0.5], '#6f8f4a');
  for (let i = 0; i < 12; i++) {
    const yaw = i * 2 * PI / 12 + 0.2, sx = Math.sin(yaw), cz = Math.cos(yaw), long = i % 2 === 0;
    s.trim([cx + sx * 0.95, cy + 0.15, pz + cz * 0.95], [long ? 0.8 : 0.65, 0.07, 1.9], '#4f8a4a', { yaw, pitch: -0.25 });
    s.trim([cx + sx * 2.3, cy - 0.3, pz + cz * 2.3], [long ? 0.7 : 0.55, 0.06, 1.8], '#477f43', { yaw, pitch: 0.7 });
    if (long) s.trim([cx + sx * 3.4, cy - 1.3, pz + cz * 3.4], [0.5, 0.05, 1.4], '#3f7a3d', { yaw, pitch: 1.1 });
  }
  for (const [x, z, w, h, dd, yaw] of [[3.9, 16.4, 1.6, 0.7, 1.0, 0.3], [5.2, 16.0, 1.1, 0.95, 1.0, -0.2], [-1.6, 12.9, 2.0, 0.6, 0.9, 0], [-0.1, 12.8, 1.2, 0.85, 0.9, 0.4], [9.2, 13.0, 1.4, 0.7, 1.0, 0.2]])
    s.box([x, h / 2, z], [w, h, dd], '#4b7a45', { yaw });
  for (const x of [-9, 9.4]) s.box([x, 0.2, 17.6], [1.6, 0.4, 1.1], '#6f9b58');
  s.spawn(`${id}:resident`, 'resident', [3.2, 0, zf + 3], 0);
  const storeys = [{ use: 'dwelling', height: H }];
  const facade = facadeSpec({ style: 'stucco', palette: { wall, trim: '#e9e5da', accent, glass: '#41575f', roof: roofColor }, storeys, faces,
    trims: { plinth: { height: 0.3 }, eave: { overhang: OV } }, roof: { kind: 'gable', pitch: 5 / 12, ridge: 'x', rise, overhang: OV }, night: { windowLit: { dwelling: 0.4 } } });
  d.name = name;
  return realDescriptor(d, { enterable: 'exterior', lot: [21, 37.5], building: [W, D], storeys, facade, plan: { entrance: [x0 + 9.6, zf], garage: [5.8, 6.0], pool: [9, 4.5], living: Math.round(W * D) - 36, roofPitch: '5:12' } });
}
