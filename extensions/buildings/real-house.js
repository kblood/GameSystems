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
  // Screen enclosure: 100 mm aluminium posts every 2.9 m, a 0.5 m knee wall, a chair rail, a top beam, screen panels in every
  // bay and a screen roof of panels between beams that tie back to the house. (Screens are tinted panes; the pool reads through.)
  const [cx0, cx1, cz0, cz1, CH, nx, nz] = [-8.7, 8.7, -12.9, zb, 3.4, 6, 4];
  const sx = i => cx0 + (cx1 - cx0) * i / nx, sz = j => cz0 + (cz1 - cz0) * j / nz, ALU = '#e9e5da';
  for (let i = 0; i <= nx; i++) s.trim([sx(i), CH / 2, cz0], [0.1, CH, 0.1], ALU);
  for (let j = 1; j < nz; j++) for (const x of [cx0, cx1]) s.trim([x, CH / 2, sz(j)], [0.1, CH, 0.1], ALU);
  for (const x of [cx0, cx1]) s.trim([x, CH / 2, cz1 - 0.05], [0.1, CH, 0.1], ALU);
  s.trim([0, 0.25, cz0], [cx1 - cx0, 0.5, 0.08], '#d9d3c4'); for (const x of [cx0, cx1]) s.trim([x, 0.25, (cz0 + cz1) / 2], [0.08, 0.5, cz1 - cz0], '#d9d3c4');   // knee walls
  for (const y of [1.1, CH]) {   // chair rail and top beam round the three open sides
    s.trim([0, y, cz0], [cx1 - cx0 + 0.1, y === CH ? 0.14 : 0.07, 0.1], ALU);
    for (const x of [cx0, cx1]) s.trim([x, y, (cz0 + cz1) / 2], [0.1, y === CH ? 0.14 : 0.07, cz1 - cz0], ALU);
  }
  for (let i = 0; i < nx; i++) {
    s.pane(`${id}:cage-far-${i}`, [(sx(i) + sx(i + 1)) / 2, (0.5 + CH) / 2, cz0], [sx(i + 1) - sx(i) - 0.1, CH - 0.55, 0.03], { smashable: false });
    s.trim([(sx(i) + sx(i + 1)) / 2, CH + 0.1, (cz0 + cz1) / 2], [0.08, 0.1, cz1 - cz0], ALU);   // roof beam between screen panels
    s.pane(`${id}:cage-roof-${i}`, [(sx(i) + sx(i + 1)) / 2, CH + 0.04, (cz0 + cz1) / 2], [sx(i + 1) - sx(i) - 0.14, 0.03, cz1 - cz0 - 0.1], { smashable: false });
  }
  s.trim([cx1, CH + 0.1, (cz0 + cz1) / 2], [0.08, 0.1, cz1 - cz0], ALU);
  for (let j = 0; j < nz; j++) for (const x of [cx0, cx1]) s.pane(`${id}:cage-${x < 0 ? 'w' : 'e'}-${j}`, [x, (0.5 + CH) / 2, (sz(j) + sz(j + 1)) / 2], [0.03, CH - 0.55, sz(j + 1) - sz(j) - 0.1], { smashable: false });
  for (const x of [-2, 2]) s.trim([x, 0.22, -11.6], [0.7, 0.35, 1.9], '#efe9dc', { tag: 'lounger' });
  // A royal palm: a smooth tapering, leaning octagonal trunk (24 sections, each two turned boxes, growth rings), a green crown
  // shaft and twelve arching fronds of four segments, each a pair of leaflet panels, bending from rising to hanging.
  const [px, pz] = [6.5, 15.5], TH = 7.0, NT = 24, lean = t => 0.35 * t * t;
  for (let i = 0; i < NT; i++) {
    const t0 = i / NT, w = 0.42 - 0.2 * t0 + (i < 3 ? 0.1 * (3 - i) / 3 : 0), hgt = TH / NT + 0.02, y = 0.15 + (i + 0.5) * TH / NT, x = px + lean(t0 + 0.5 / NT);
    s.box([x, y, pz], [w, hgt, w], i % 5 === 4 ? '#7a6850' : '#9a8566');
    s.trim([x, y, pz], [w, hgt, w], i % 5 === 4 ? '#7a6850' : '#9a8566', { yaw: PI / 4 });
  }
  const cx = px + lean(1), cy = TH + 0.2;
  s.box([cx, cy - 0.35, pz], [0.3, 0.9, 0.3], '#6f9a4a'); s.trim([cx, cy - 0.35, pz], [0.3, 0.9, 0.3], '#6f9a4a', { yaw: PI / 4 });
  for (let i = 0; i < 12; i++) {
    const yaw = i * 2 * PI / 12 + 0.15, sx = Math.sin(yaw), cz = Math.cos(yaw), k = i % 2 ? 0.85 : 1;
    let [oy, d] = [0, 0];
    for (const [len, pitch, wd] of [[1.2 * k, -0.45, 0.5], [1.1 * k, -0.1, 0.5], [1.0 * k, 0.4, 0.42], [0.9 * k, 0.95, 0.3]]) {
      const mx = cx + sx * (d + len / 2 * Math.cos(pitch)), mz = pz + cz * (d + len / 2 * Math.cos(pitch)), my = cy + 0.1 + oy - Math.sin(pitch) * len / 2;
      for (const o of [-0.2, 0.2]) s.trim([mx + cz * o * 0.9, my, mz - sx * o * 0.9], [wd * 0.6, 0.04, len], i % 3 ? '#4f8a4a' : '#5c9a52', { yaw: yaw + o * 0.9, pitch });
      d += len * Math.cos(pitch); oy -= Math.sin(pitch) * len;
    }
  }
  // Shrubs: a dome of five turned octagonal layers, each a little off centre and a different green, irregular in width and height.
  const GREENS = ['#3f6d3a', '#4c8044', '#5a9051', '#69a15f'];
  const shrub = (x, z, r, wx = 1, wz = 1, hy = 1) => {
    s.box([x, 0.12, z], [1.7 * r * wx, 0.24, 1.7 * r * wz], GREENS[0], { yaw: random() * PI });   // dark base under the foliage
    for (let j = 0; j < 7; j++) {   // clumps: boxes of different size, turned and tipped, packed in a dome
      const a = random() * 2 * PI, dist = random() * 0.6 * r, up = 0.28 + random() * 0.55, sz = r * (0.75 + random() * 0.55);
      s.box([x + Math.cos(a) * dist * wx, 0.12 + up * r * hy, z + Math.sin(a) * dist * wz], [sz * wx, sz * 0.7 * hy, sz * wz], GREENS[1 + (j % 3)],
        { yaw: random() * PI, pitch: (random() - 0.5) * 0.7 });
    }
  };
  const hedge = (x, z0, z1, r) => { for (let z = z0; z <= z1; z += r * 2.4) shrub(x + (random() - 0.5) * 0.2, z + r, r * (0.9 + random() * 0.25), 1, 1.8, 0.9 + random() * 0.3); };
  for (const [x, z, r, wx, wz, hy] of [[-2.2, 12.9, 0.8, 1.2, 0.9, 1], [-0.9, 12.8, 0.5, 1, 1, 0.9], [2.6, 12.8, 0.7, 1.1, 0.9, 1.1], [3.9, 13.3, 0.5, 1, 1, 1], [4.6, 16.4, 0.8, 1, 1.2, 1.1], [-5.2, 18.0, 0.6, 1.2, 1, 0.9]]) shrub(x, z, r, wx, wz, hy);
  hedge(9.6, 12.6, 21, 0.62);
  hedge(-9.2, 12.6, 18, 0.55);
  s.spawn(`${id}:resident`, 'resident', [0.7, 0, zf + 3], 0);
  const storeys = [{ use: 'dwelling', height: H }];
  const facade = facadeSpec({ style: 'stucco', palette: { wall, trim: '#e9e5da', accent, glass: '#41575f', roof: roofColor }, storeys, faces,
    trims: { plinth: { height: 0.3 }, eave: { overhang: OV } }, roof: { kind: 'gable', pitch: 5 / 12, ridge: 'x', rise, overhang: OV }, night: { windowLit: { dwelling: 0.4 } } });
  d.name = name;
  return realDescriptor(d, { enterable: 'exterior', lot: [21, 37.5], building: [W, D], storeys, facade, plan: { entrance: [0.7, zf], garage: [5.8, 6.0], pool: [9, 4.5], living: Math.round(W * D) - 36, roofPitch: '5:12' } });
}
