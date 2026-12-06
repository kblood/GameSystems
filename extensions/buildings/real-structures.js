// Real-size generators (R7-3), part 2: motel, parking structure, lock-up row, warehouse. Lot space, metres, +z = street.
// Every wall, opening, pane and door comes from the facade spec through envelope() (real-envelope.js).
import { createShell, emptyDescriptor } from './grammar.js';
import { DOORS, PARKING, STOREY } from './real-scale.js';
import { bay, evenBays, face, facadeSpec, row, windowBay } from './real-facade.js';
import { envelope, roofEdge } from './real-envelope.js';
import { C, PI, STOCK, STUCCO, TRIM, ceilingLight, driveways, leaf, paved, pick, realDescriptor, slot } from './real-parts.js';

const F = 0.001;
const stripes = (s, x0, x1, step, z, len, y = 0.016) => { for (let x = x0; x <= x1 + F; x += step) paved(s, [x, y, z], [0.12, 0.012, len], C.PAINT); };

/**
 * Motel on a 60 x 45 m lot (R7 §3.3): an L of two-storey room wings (4.0 x 8.2 m rooms, 3.1 m floors, galleries 1.5 m deep)
 * round a car court, a 14 x 9.5 m office at the street corner, a fenced pool and a blade pylon. Tier A: the office and room 1
 * are full interiors; the other rooms are exterior, their doors flat leaves.
 */
export function motelReal(id, { random, name, kerb = 0.16, edge = 25.5 }) {
  const d = emptyDescriptor(id, 'motel-real');
  const s = createShell(d);
  const wall = pick(random, STUCCO), accent = pick(random, TRIM), doorColor = pick(random, TRIM.filter(c => c !== accent));
  const H = STOREY.residential, OH = STOREY.mixed;
  const L = { sign: `${id}:sign`, office: `${id}:office`, walk: `${id}:walkway`, rooms: `${id}:rooms`, pool: `${id}:pool`, room: `${id}:room-1` };
  s.light(L.sign, 'sign', { business: L.office }); s.light(L.office, 'interior', { business: L.office }); s.light(L.walk, 'walkway');
  s.light(L.rooms, 'window'); s.light(L.pool, 'pool'); s.light(L.room, 'interior', { property: L.room });
  paved(s, [0, 0.006, 0], [60, 0.012, 45], C.ASPHALT);
  driveways(s, [-5, 21], edge, kerb, 9);
  // Room bays, 4.0 m: door and window alternate side to side, so doors stand in pairs as on a real motel.
  const roomBays = (i, floor, wingId) => {
    const door = bay('entrance', 0.95, { use: 'residential', color: doorColor, ...(wingId === 'a' && floor === 0 && i === 0 ? { door: `${id}:room-1-door` } : {}) });
    const win = windowBay(3.05, { win: 1.4, sill: 0.95, head: 2.25, card: 'hotel' });
    return i % 2 ? [win, door] : [door, win];
  };
  const wingRows = wingId => count => [0, 1].map(floor => row(floor ? 'upper' : 'ground', { y0: floor * H, y1: (floor + 1) * H, storeys: [floor, floor + 1] },
    Array.from({ length: count }, (_, i) => roomBays(i, floor, wingId)).flat()));
  const back = (len, x, z, yaw, win = 0.9) => face('back', { origin: [x, z], yaw, length: len, height: 2 * H }, [row('floors', { y0: 0, y1: H, storeys: [0, 2], repeat: 2 },
    evenBays(len, 4, (i, w) => windowBay(w, { win, sill: 1.5, head: 2.3, card: 'dark' })))]);
  const blank = (fid, len, x, z, yaw) => face(fid, { origin: [x, z], yaw, length: len, height: 2 * H }, [row('floors', { y0: 0, y1: H, storeys: [0, 2], repeat: 2 }, [bay('blank', len)])]);
  const faces = [
    face('a-court', { origin: [-20, -11], yaw: 0, length: 48, height: 2 * H }, wingRows('a')(12)),
    { ...back(56, 28, -19.2, PI), id: 'a-back' }, { ...blank('a-west', 8.2, -28, -19.2, -PI / 2) }, { ...blank('a-east', 8.2, 28, -11, PI / 2) },
    face('b-court', { origin: [-20, 9], yaw: PI / 2, length: 20, height: 2 * H }, wingRows('b')(5)),
    { ...back(20, -28, -11, -PI / 2), id: 'b-west' },
    face('office-street', { origin: [-28, 18.5], yaw: 0, length: 14, height: OH }, [row('ground', { y0: 0, y1: OH, storeys: [0, 1] }, [bay('blank', 1.0),
      bay('storefront', 5.0, { card: 'lobby', glazing: { inset: 0.04, sill: 0.45, head: 2.9 } }), bay('entrance', 2.4, { use: 'storefront', door: `${id}:office-door`, glazing: { head: 2.7 } }),
      bay('storefront', 4.6, { card: 'lobby', glazing: { inset: 0.04, sill: 0.45, head: 2.9 } }), bay('blank', 1.0)])]),
    face('office-east', { origin: [-14, 18.5], yaw: PI / 2, length: 9.5, height: OH }, [row('ground', { y0: 0, y1: OH, storeys: [0, 1] },
      [bay('blank', 2), windowBay(3.5, { win: 2.4, sill: 0.9, head: 2.4, card: 'lobby' }), bay('blank', 4)])]),
    face('office-west', { origin: [-28, 9], yaw: -PI / 2, length: 9.5, height: OH }, [row('ground', { y0: 0, y1: OH, storeys: [0, 1] }, [bay('blank', 9.5)])]),
    face('office-back', { origin: [-14, 9], yaw: PI, length: 14, height: OH }, [row('ground', { y0: 0, y1: OH, storeys: [0, 1] }, [bay('blank', 14)])]),
  ];
  // The first two faces of wing A's court side start at x -20: the corner block (x -28..-20) is service and has no court door.
  envelope(s, id, faces, { wall, light: L.rooms, random, lit: 0.45, litBand: 0.55,
    doorExtra: b => (b.door === `${id}:room-1-door` ? { hinge: -1, lock: 'owner', property: L.room, radius: 1.8, color: doorColor }
      : { lock: 'hours', business: L.office, radius: 2.2, color: '#8fb0ba', glass: true }) });
  s.wall(-28, -11, -20, -11, 0, 2 * H, 0.25, wall);
  // Floors and roofs (one L slab) with parapets only on the outside edges.
  for (const [a, b, c, e] of [[-28, -19.2, 28, -11], [-28, -11, -20, 9]]) { s.slab(a + 0.1, c - 0.1, b + 0.1, e - 0.1, H, 0.3, C.CONCRETE); s.slab(a - 0.1, c + 0.1, b - 0.1, e + 0.1, 2 * H + 0.3, 0.3, C.CONCRETE); }
  for (const [a, b, c, e] of [[-28, -19.2, 28, -19.2], [-28, -19.2, -28, 9], [28, -19.2, 28, -11], [-20, -11, 28, -11], [-20, -11, -20, 9], [-28, 9, -20, 9]]) s.rail(a, b, c, e, 2 * H + 0.3, 0.9, wall, 0.25);
  // Galleries along both court faces (1.5 m deep, guard 1.07 m), posts every 4 m, one stair at the east end.
  const gal = [[-20, 29.7, -11, -9.5], [-20, -18.5, -9.5, 9]];
  for (const [a, c, b, e] of gal) { s.slab(a, c, b, e, H, 0.25, '#d8d3c6'); s.trim([(a + c) / 2, 2 * H + 0.05, (b + e) / 2], [c - a + 0.2, 0.3, e - b + 0.2], accent); }
  for (const [a, b, c, e] of [[-20, -9.5, 29.7, -9.5], [-18.5, -9.5, -18.5, 9]]) s.rail(a, b, c, e, H, 1.07, '#9aa3a7', 0.08);
  for (let x = -16; x <= 28; x += 4) s.box([x, H / 2, -9.6], [0.22, H, 0.22], '#e7e1d3');
  for (let z = -6; z <= 8; z += 4) s.box([-18.6, H / 2, z], [0.22, H, 0.22], '#e7e1d3');
  s.stairs(29.0, 1.2, -1.6, 0, -9.5, H, C.CONCRETE, '#8f8b82');
  s.collider([29.7, H / 2 + 0.6, -5.6], [0.1, H + 1.2, 8]);
  for (let x = -16; x < 28; x += 4) { s.lit([x + 2, H - 0.14, -10.3], [0.3, 0.1, 0.1], '#ffe2b0', L.walk); s.pool([x + 2, 0.04, -10.3], 1.0, '#ffe2b0', L.walk, { level: 0.45 }); }
  // Partitions between rooms (the interiors behind them are R7-4's interior-mapped cards).
  for (let x = -16; x < 28; x += 4) s.wall(x, -19.2, x, -11, 0, 2 * H, 0.18, '#efe8da');
  for (let z = -7; z < 9; z += 4) s.wall(-28, z, -20, z, 0, 2 * H, 0.18, '#efe8da');
  // Room 1 (x -20..-16, z -19.2..-11): bed, desk, bathroom; the property a safehouse can rent.
  s.detail([-18, 0.012, -15.1], [3.7, 0.02, 7.8], '#6f5a62', { cover: true });
  s.detail([-18, H - 0.012, -15.1], [3.7, 0.02, 7.8], '#f3efe6', { cover: true });
  s.wall(-20, -17.0, -16, -17.0, 0, 2.6, 0.12, '#efe8da', [{ from: 2.6, to: 3.5, bottom: 0, top: 2.1 }]);
  s.detail([-18.6, 0.3, -14.5], [1.9, 0.6, 2.1], '#e9e4dc', { solid: true, tag: 'bed' });
  s.detail([-18.6, 0.62, -15.3], [1.7, 0.1, 0.5], '#f4f0e8'); s.detail([-18.6, 0.61, -14.0], [1.95, 0.06, 1.2], doorColor);
  s.detail([-16.4, 0.42, -14.0], [0.45, 0.85, 1.4], '#7b5a45', { solid: true }); s.detail([-16.45, 1.2, -14.0], [0.12, 0.5, 0.8], '#1c2226', { tag: 'tv' });
  s.detail([-19.4, 0.45, -18.4], [0.8, 0.9, 0.55], '#e8eef0', { solid: true });
  ceilingLight(s, -18, H - 0.1, -13.2, L.room, { width: 0.8, depth: 0.8, pool: 2.4, level: 0.4 });
  s.cell(L.room, [-18, H / 2, -15.1], [3.7, H, 7.8], [`${id}:room-1-door`]);
  // Office: counter, key board, sofa, ceiling.
  s.detail([-21.0, 0.012, 13.75], [13.5, 0.02, 9.0], '#b9a68c', { cover: true });
  s.detail([-21.0, OH - 0.012, 13.75], [13.5, 0.02, 9.0], '#f3efe6', { cover: true });
  s.detail([-21.5, 0.55, 13.0], [4.0, 1.1, 0.8], '#6b4b3a', { solid: true }); s.detail([-21.5, 1.13, 13.0], [4.1, 0.06, 0.9], '#2f3638');
  s.detail([-26.2, 0.45, 16.4], [1.8, 0.9, 0.8], '#4c6b78', { solid: true, tag: 'sofa' });
  s.detail([-21.5, 1.5, 9.4], [3.0, 1.5, 0.3], '#5a4b43', { tag: 'key-board' });
  for (const x of [-25, -21, -17]) ceilingLight(s, x, OH, 13.5, L.office, { width: 1.8, depth: 0.5, pool: 3.2, level: 0.32 });
  s.slab(-28.4, -13.6, 9, 20.2, OH + 0.3, 0.3, '#d5d2cb'); s.trim([-21, OH + 0.15, 20.25], [14.8, 0.55, 0.1], accent);
  s.sign(`${id}:office-sign`, 'OFFICE', [-20.8, OH + 0.8, 18.9], [2.6, 0.6, 0.08], { light: L.sign, background: accent });
  s.cell(L.office, [-21.0, OH / 2, 13.75], [13.5, OH, 9.0], [`${id}:office-door`]);
  // Pool court: 11 x 5.5 m pool on a 15 x 9 m deck, low fence with a gate gap on the car side, loungers and an umbrella.
  paved(s, [8, 0.03, 8], [15, 0.04, 9], '#d9d3c4');
  s.lit([8, 0.06, 8], [11, 0.02, 5.5], '#5fb6c9', L.pool, { level: 0.75, water: true });
  for (const [x, z, w, dd] of [[8, 5.15, 11.4, 0.2], [8, 10.85, 11.4, 0.2], [2.35, 8, 0.2, 5.7], [13.65, 8, 0.2, 5.7]]) s.trim([x, 0.08, z], [w, 0.1, dd], '#efe9dc');
  for (const [a, b, c, e] of [[0.5, 3.5, 15.5, 3.5], [0.5, 12.5, 15.5, 12.5], [0.5, 3.5, 0.5, 12.5], [15.5, 3.5, 15.5, 12.5]]) s.rail(a, b, c, e, 0, 1.2, '#cfd3d6', 0.06);
  for (const x of [3, 5]) s.trim([x, 0.22, 11.8], [0.7, 0.35, 1.9], '#efe9dc', { tag: 'lounger' });
  s.trim([12, 1.2, 11.5], [0.07, 2.4, 0.07], '#d5d2cb'); s.trim([12, 2.4, 11.5], [2.4, 0.06, 2.4], accent, { yaw: PI / 4 });
  stripes(s, -28, 28, 2.7, -6.75, 5.5);
  // Blade pylon (9 m): name over VACANCY, turned a little to the road.
  const [px, pz] = [-13, 20.6];
  s.box([px, 4.5, pz], [0.4, 9, 0.4], C.METAL); s.trim([px, 7.9, pz], [5.6, 3.6, 0.5], accent);
  s.sign(`${id}:pylon`, name, [px, 8.7, pz + 0.27], [5.2, 1.5, 0.04], { light: L.sign, background: '#22436a', color: '#ffe6b0', style: 'neon' });
  s.sign(`${id}:pylon-vacancy`, 'VACANCY', [px, 7.0, pz + 0.27], [4.0, 1.1, 0.04], { light: L.sign, background: '#22436a', color: '#ff7a8a', style: 'neon' });
  // Hooks (B10 binds): the office business and a rentable room.
  s.business(slot('office', id, 'motel-office', name, {
    interior: { center: [-21.0, OH / 2, 13.75], size: [13.5, OH, 9.0], yaw: 0 },
    entrances: [{ door: `${id}:office-door`, position: [-20.8, 0, 20.6], yaw: PI }],
    counters: [{ id: 'desk', position: [-21.5, 0, 14.3], yaw: PI, staff: [-21.5, 0, 12.0] }],
    queue: [[-21.5, 0, 15.2], [-21.5, 0, 16.1]], staff: [{ id: 'desk-clerk', role: 'clerk', position: [-21.5, 0, 12.0], yaw: 0 }],
    seats: [{ id: 'sofa', position: [-26.2, 0, 16.4], yaw: PI }],
    robbery: { anchor: [-21.5, 0, 14.4], register: [-22.5, 1.2, 13.0], safe: null, alarm: [-27.5, 2.4, 9.4] }, lights: [L.office, L.sign] }));
  d.properties.push({ id: L.room, kind: 'rent', label: `${name}, room 1`, rentPerDay: 120, safehouse: true, bed: [-18.6, 0, -14.5], door: `${id}:room-1-door`, garage: L.room, cell: L.room });
  d.garages.push({ id: L.room, kind: 'lot', label: `${name}, room 1 parking`, property: L.room, slots: [{ id: 'stall-1', kind: 'car', at: [-18, 0, -6.75], yaw: PI }], tiers: [{ slots: 1, price: 0 }], entry: [-18, 0, -2] });
  s.spawn(`${id}:desk-clerk`, 'staff', [-21.5, 0, 12.0], 0, { business: L.office });
  for (const x of [-10, 6, 18]) s.spawn(`${id}:resident-${x}`, 'resident', [x, 0, -10.4], 0);
  const storeys = [{ use: 'room', height: H }, { use: 'room', height: H }];
  const facade = facadeSpec({ style: 'stucco-band', palette: { wall, trim: accent, accent: doorColor, glass: '#41575f', roof: '#9a978f' }, storeys, faces,
    trims: { parapet: { height: 0.9 }, gallery: { y: H, depth: 1.5, guard: 1.07 }, plinth: { height: 0.3 } }, night: { windowLit: { room: 0.45 } },
    notes: 'Wing A faces: a-court a-back a-west a-east; wing B: b-court b-west; the office is one storey of 3.5 m.' });
  d.name = name;
  return realDescriptor(d, { enterable: 'full', lot: [60, 45], building: [56, 8.2], storeys, facade,
    plan: { entrance: [-20.8, 18.5], shape: 'L', rooms: 17 * 2 - 2, roomSize: [4.0, 8.2], office: [14, 9.5], wings: { a: [56, 8.2], b: [8, 20] }, pool: [11, 5.5] } });
}

/**
 * Parking structure on a 36.6 m module: two 18.3 m bays (5.5 stall + 7.3 aisle + 5.5 stall), seven 8.1 m column bays long,
 * four 3.2 m decks. West bay: flat decks; east bay: a sloped floor that rises one deck over its length (the ramp), the cars
 * return on the flat deck. Tier A: the ground deck is a cell with stairs to the decks above.
 */
export function parkingGarageReal(id, { random, name, kerb = 0.16, edge = 33 }) {
  const d = emptyDescriptor(id, 'parking-garage-real');
  const s = createShell(d);
  const accent = pick(random, ['#2e4a73', '#2f7f86', '#d9664f']), wall = '#c9c5bb';
  const H = STOREY.parking, N = 4, W = PARKING.structureModule, LEN = 56.7, hw = W / 2, hl = LEN / 2;
  const L = { sign: `${id}:sign`, deck: `${id}:deck`, stair: `${id}:stair` };
  s.light(L.sign, 'sign', { business: `${id}:parking` }); s.light(L.deck, 'canopy'); s.light(L.stair, 'walkway');
  paved(s, [0, 0.006, 0], [42, 0.012, 62], C.ASPHALT);
  driveways(s, [-9], edge - 2, kerb, 7.3);
  const open = (len, sill = 1.0) => evenBays(len, len === W ? W / 4 : 8.1, (i, w) => bay('open', w, { sill }));
  const groundStreet = [bay('open', W / 4, { sill: 0 }), bay('open', W / 4, { sill: 0 }), bay('blank', W / 2)];
  const upper = len => row('deck', { y0: H, y1: 2 * H, storeys: [1, N], repeat: N - 1 }, open(len));
  const faces = [
    face('street', { origin: [-hw, hl], yaw: 0, length: W, height: N * H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, groundStreet), upper(W)]),
    face('east', { origin: [hw, hl], yaw: PI / 2, length: LEN, height: N * H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('blank', LEN)]), upper(LEN)]),
    face('back', { origin: [hw, -hl], yaw: PI, length: W, height: N * H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('open', W / 4, { sill: 0 }), bay('open', W / 4, { sill: 0 }), bay('blank', W / 2)]), upper(W)]),
    face('west', { origin: [-hw, -hl], yaw: -PI / 2, length: LEN, height: N * H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] },
      [bay('entrance', 1.4, { use: 'personal', door: `${id}:ped-door`, color: accent }), bay('blank', LEN - 1.4)]), upper(LEN)]),
  ];
  // Open faces are walls with big openings: column bays and a 1.0 m spandrel guard below, a 0.5 m beam above.
  envelope(s, id, faces, { wall, thick: 0.3, doorExtra: () => ({ lock: 'never', radius: 2.2, color: '#8fb0ba', glass: true }) });
  // West bay: flat decks (slabs, stair holes); east bay: the sloped floor, one deck of rise over 56.7 m (5.6 %).
  const stair = { x0: -hw + 0.4, x1: -hw + 1.6, z0: -hl + 2.2, z1: -hl + 7.7 };
  for (let k = 1; k <= N; k++) {
    const y = k * H;
    s.slab(-hw + 0.1, 0, -hl + 0.1, hl - 0.1, y, 0.3, '#bdb9ae', k < N + 1 ? [stair] : []);
    s.trim([-hw + 4, y + 0.008, 0], [0.12, 0.012, LEN - 0.4], C.PAINT);
    for (let z = -hl + 1.5; z < hl - 1; z += 2.7) { paved(s, [-hw + 2.75, y + 0.01, z], [5.5, 0.012, 0.1], C.PAINT); paved(s, [-2.75, y + 0.01, z], [5.5, 0.012, 0.1], C.PAINT); }
  }
  for (let k = 0; k < N; k++) {
    s.ramp(hw / 2, hw, -hl + 0.1, k * H, hl - 0.1, (k + 1) * H, 0.3, '#bdb9ae');
    for (const x of [hw / 2 - 5.5 - 0.1, hw / 2 + 5.5 + 0.1]) s.trim([x, (k + 0.5) * H + 0.25, 0], [0.1, 0.012, LEN - 0.4], C.PAINT, { pitch: -Math.atan2(H, LEN - 0.2) });
  }
  s.slab(-hw + 0.1, 0, -hl + 0.1, hl - 0.1, 0.01, 0.2, '#a9a69d');
  for (let k = 0; k < N; k++) s.stairs(-hw + 1.0, 1.2, -hl + 2.2, k * H, -hl + 7.7, (k + 1) * H, C.CONCRETE, '#8f8b82');
  // Columns on the 9.15 x 8.1 m grid, the roof deck's guard, lights under every deck, the entry barrier signs.
  for (let i = 0; i <= 4; i++) for (let j = 0; j <= 7; j++) { if (i === 0 || i === 4 || j === 0 || j === 7) continue; s.box([-hw + i * W / 4, N * H / 2, -hl + j * 8.1], [0.5, N * H, 0.5], '#bdb9ae'); }
  s.rail(-hw, hl, hw, hl, N * H, 1.1, wall, 0.25); s.rail(hw, hl, hw, -hl, N * H, 1.1, wall, 0.25); s.rail(hw, -hl, -hw, -hl, N * H, 1.1, wall, 0.25); s.rail(-hw, -hl, -hw, hl, N * H, 1.1, wall, 0.25);
  for (let k = 0; k < N; k++) for (const x of [-hw + 4.5, -hw + 13.6]) for (let z = -hl + 4; z < hl; z += 8.1) ceilingLight(s, x, (k + 1) * H - 0.1, z, L.deck, { width: 1.4, depth: 0.2, pool: 3.2, level: 0.22, floor: k * H });
  s.trim([0, N * H + 0.9, hl + 0.3], [W, 1.0, 0.3], accent);
  s.sign(`${id}:name`, name, [0, N * H + 0.9, hl + 0.5], [14, 0.9, 0.06], { light: L.sign, background: accent });
  s.sign(`${id}:entry`, 'ENTRY', [-hw + 4.5, H - 0.4, hl + 0.2], [3, 0.5, 0.05], { light: L.sign, background: '#1f6b3c' });
  s.sign(`${id}:exit`, 'EXIT', [-hw + 13.6, H - 0.4, hl + 0.2], [3, 0.5, 0.05], { light: L.sign, background: '#8f2a22' });
  s.cell(`${id}:ground`, [-hw / 2, H / 2, 0], [hw - 0.4, H, LEN - 0.4], [`${id}:ped-door`]);
  s.business(slot('parking', id, 'parking', name, { interior: { center: [-hw / 2, H / 2, 0], size: [hw - 0.4, H, LEN - 0.4], yaw: 0 },
    entrances: [{ door: `${id}:ped-door`, position: [-hw - 2.0, 0, -hl + 0.7], yaw: -PI / 2 }], lights: [L.deck, L.sign] }));
  for (let k = 0; k < 6; k++) d.slots.push({ id: `${id}:stall-${k}`, kind: 'car', at: [-hw + 2.75, 0, -hl + 5 + k * 2.7 * 2], yaw: PI / 2 });
  s.spawn(`${id}:guest`, 'resident', [-hw + 8, 0, 6], 0);
  const storeys = Array.from({ length: N }, () => ({ use: 'parking', height: H }));
  const facade = facadeSpec({ style: 'concrete-open', palette: { wall, trim: accent, accent, glass: '#41575f', roof: '#a9a69d' }, storeys, faces,
    trims: { parapet: { height: 1.1 }, band: { y: N * H, height: 1.0, color: accent } }, night: { deckLit: 1 } });
  d.name = name;
  return realDescriptor(d, { enterable: 'full', lot: [42, 62], building: [W, LEN], storeys, facade,
    plan: { entrance: [-hw + W / 8, hl], module: W, bays: [18.3, 18.3], columnGrid: [W / 4, 8.1], decks: N, stall: PARKING.stall, aisle: PARKING.aisle, stalls: N * 42 } });
}

/**
 * A row of eight lock-up garages on a 28 x 12 m lot: 3.3 x 6.5 m units (self-storage and single-garage sizes), 2.9 m high
 * under a flat roof, a 2.9 x 2.4 m roll-up door each, a 5.5 m apron in front. Tier A: every unit is a rentable cell.
 */
export function lockupRowReal(id, { random, name, kerb = 0.16, edge = 11.5 }) {
  const d = emptyDescriptor(id, 'lockup-row-real');
  const s = createShell(d);
  const wall = pick(random, ['#cfc9bb', '#d9d2c0', '#c4cbc8']), accent = pick(random, TRIM);
  const N = 8, UW = 3.3, UD = 6.5, H = 2.9, x0 = -N * UW / 2, zb = -5.9, zf = zb + UD;
  const yard = `${id}:yard`;
  s.light(yard, 'walkway');
  paved(s, [0, 0.006, 0], [28, 0.012, 12], C.ASPHALT);
  paved(s, [0, 0.012, (zf + 6) / 2 + 0.2], [N * UW + 1, 0.01, 6 - zf], '#b7b3a8');
  driveways(s, [0], edge, kerb, 6);
  const unitOf = i => `${id}:unit-${i + 1}`;
  const doorBays = Array.from({ length: N }, (_, i) => bay('garage-door', UW, { use: 'lockup', door: `${unitOf(i)}-door`, doorKind: 'roller' }));
  const faces = [
    face('street', { origin: [x0, zf], yaw: 0, length: N * UW, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, doorBays)]),
    face('east', { origin: [-x0, zf], yaw: PI / 2, length: UD, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('blank', UD)])]),
    face('back', { origin: [-x0, zb], yaw: PI, length: N * UW, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('blank', N * UW)])]),
    face('west', { origin: [x0, zb], yaw: -PI / 2, length: UD, height: H }, [row('ground', { y0: 0, y1: H, storeys: [0, 1] }, [bay('blank', UD)])]),
  ];
  envelope(s, id, faces, { wall, thick: 0.2, doorExtra: b => ({ lock: 'owner', property: b.door.replace('-door', ''), radius: 4, vehicle: true, color: '#9aa3a7' }) });
  for (let i = 1; i < N; i++) s.wall(x0 + i * UW, zb, x0 + i * UW, zf, 0, H, 0.15, wall);
  s.slab(x0 - 0.2, -x0 + 0.2, zb - 0.2, zf + 0.5, H + 0.2, 0.2, '#8f8b82');
  s.trim([0, H + 0.1, zf + 0.5], [N * UW + 0.4, 0.4, 0.1], accent);
  for (let i = 0; i < N; i++) {
    const cx = x0 + (i + 0.5) * UW, unit = unitOf(i);
    s.light(unit, 'interior', { property: unit });
    s.detail([cx, 0.012, (zb + zf) / 2], [UW - 0.3, 0.02, UD - 0.3], '#8d8a82', { cover: true });
    ceilingLight(s, cx, H - 0.1, (zb + zf) / 2, unit, { width: 1.2, depth: 0.2, pool: 2.4, level: 0.35 });
    s.sign(`${unit}-number`, String(i + 1), [cx, H - 0.18, zf + 0.12], [0.5, 0.3, 0.02], { background: C.PLAQUE, color: '#1d2a36' });
    s.cell(unit, [cx, H / 2, (zb + zf) / 2], [UW - 0.3, H, UD - 0.3], [`${unit}-door`]);
    d.properties.push({ id: unit, kind: 'rent', label: `${name}, unit ${i + 1}`, rentPerDay: 40, safehouse: false, bed: null, door: `${unit}-door`, garage: unit, cell: unit });
    d.garages.push({ id: unit, kind: 'lock-up', label: `${name}, unit ${i + 1}`, property: unit, slots: [{ id: 'bay', kind: 'car', at: [cx, 0, (zb + zf) / 2], yaw: PI }], tiers: [{ slots: 1, price: 0 }], entry: [cx, 0, zf + 3] });
    s.spawn(`${id}:tenant-${i + 1}`, 'resident', [cx, 0, zf + 2.2], PI);
  }
  s.pool([0, 0.03, zf + 1.5], [N * UW * 0.5, 2.2], '#ffe2b0', yard, { level: 0.3 });
  const storeys = [{ use: 'storage', height: H }];
  const facade = facadeSpec({ style: 'block-cmu', palette: { wall, trim: accent, accent, glass: '#41575f', roof: '#8f8b82' }, storeys, faces, trims: { parapet: { height: 0.2 } } });
  d.name = name;
  return realDescriptor(d, { enterable: 'full', lot: [28, 12], building: [N * UW, UD], storeys, facade, plan: { entrance: [x0 + UW / 2, zf], units: N, unit: [UW, UD], door: DOORS.lockup.size } });
}

/**
 * Distribution warehouse on a 104 x 190 m lot: a 96 x 150 m tilt-up shed (14,400 m2), 10.5 m eave with 9.75 m clear, a 12 m
 * two-bay office corner, twenty drive-in dock doors on the street side, a 37 m truck court with trailers backed to the doors.
 * Tier C: exterior only; the doors are flat leaves.
 */
export function warehouseReal(id, { random, name, kerb = 0.16, edge = 98 }) {
  const d = emptyDescriptor(id, 'warehouse-real');
  const s = createShell(d);
  const wall = pick(random, ['#cfcabf', '#c8cfcf', '#d6cfbd']), accent = pick(random, TRIM);
  const H = 10.5, BW = 96, BD = 150, [x0, x1, zb, zf] = [-BW / 2, BW / 2, -92, -92 + BD];
  const light = `${id}:yard`;
  s.light(light, 'walkway'); s.light(`${id}:sign`, 'sign'); s.light(`${id}:windows`, 'window');
  paved(s, [0, 0.006, 0], [104, 0.012, 190], C.ASPHALT);
  paved(s, [0, 0.01, zf + 18], [BW + 8, 0.01, 36], '#aaa79e');
  driveways(s, [-34, 34], edge, kerb, 12);
  const OFF = 12, dock = evenBays(BW - OFF - 1.0, 4.5, (i, w) => bay('loading-door', w, { use: 'loading', color: '#9aa3a7' }));
  const glassOffice = { card: 'office', glazing: { inset: 0.04, sill: 0.45, head: 3.4 } };
  const streetGround = [bay('storefront', 4.8, glassOffice), bay('entrance', 2.4, { use: 'lobby', glazing: { head: 3.4 } }), bay('storefront', 4.8, glassOffice), ...dock, bay('blank', 1.0)];
  const faces = [
    face('street', { origin: [x0, zf], yaw: 0, length: BW, height: H }, [row('ground', { y0: 0, y1: 4.5, storeys: [0, 1] }, streetGround),
      row('upper', { y0: 4.5, y1: H, storeys: [0, 1] }, [bay('ribbon', OFF, { card: 'office', glazing: { inset: 0.04, sill: 0.4, head: 3.6 } }), bay('blank', BW - OFF)])]),
    face('east', { origin: [x1, zf], yaw: PI / 2, length: BD, height: H }, [row('ground', { y0: 0, y1: 4.5, storeys: [0, 1] }, [bay('blank', 30), bay('entrance', 1.2, { use: 'personal', color: '#5b6670' }), bay('blank', BD - 31.2)]),
      row('upper', { y0: 4.5, y1: H, storeys: [0, 1] }, [bay('blank', BD)])]),
    face('back', { origin: [x1, zb], yaw: PI, length: BW, height: H }, [row('ground', { y0: 0, y1: 4.5, storeys: [0, 1] }, [bay('blank', BW)]), row('upper', { y0: 4.5, y1: H, storeys: [0, 1] }, [bay('blank', BW)])]),
    face('west', { origin: [x0, zb], yaw: -PI / 2, length: BD, height: H }, [row('ground', { y0: 0, y1: 4.5, storeys: [0, 1] }, [bay('blank', 60), bay('entrance', 1.2, { use: 'personal', color: '#5b6670' }), bay('blank', BD - 61.2)]),
      row('upper', { y0: 4.5, y1: H, storeys: [0, 1] }, [bay('blank', BD)])]),
  ];
  envelope(s, id, faces, { wall, thick: 0.3, light: `${id}:windows`, lit: 0.3, litBand: 0.3 });
  s.slab(x0 - 0.1, x1 + 0.1, zb - 0.1, zf + 0.1, H + 0.3, 0.3, '#8f8b82');
  for (const [a, b, c, e] of [[x0, zb, x1, zb], [x0, zf, x1, zf], [x0, zb, x0, zf], [x1, zb, x1, zf]]) s.rail(a, b, c, e, H + 0.3, 1.2, wall, 0.3);
  // Tilt-up panel joints every 7.3 m (the panel size R7-4 repeats) and a painted band at the cap.
  for (let x = x0 + 7.3; x < x1 - 1; x += 7.3) s.trim([x, H / 2, zf + 0.16], [0.06, H, 0.06], '#9b968a');
  s.trim([0, H - 0.5, zf + 0.17], [BW, 1.0, 0.04], accent);
  s.sign(`${id}:name`, name, [x0 + 6, H - 0.5, zf + 0.22], [9, 0.8, 0.05], { light: `${id}:sign`, background: accent });
  // Rooftop units, a canopy over the office door, trailers backed to the doors, a guard shack at the gate.
  for (let k = 0; k < 8; k++) s.box([x0 + 14 + k * 10, H + 0.3 + 0.9, zf - 10 - (k % 2) * 6], [3.2, 1.8, 2.2], '#aeb5ba');
  s.slab(x0 + 5, x0 + 9, zf, zf + 2.4, 3.6, 0.2, '#8f8b82');
  const dw = dock[0].width;
  for (let k = 0; k < 6; k++) { const x = x0 + OFF + dw * (1.5 + k * 3); s.box([x, 2.0, zf + 9.2], [2.6, 2.9, 14.6], pick(random, ['#e9ebe8', '#dfe3e6', '#c9d3da'])); s.trim([x, 0.5, zf + 9.2], [2.5, 0.6, 14.4], '#2b2f33'); }
  s.box([-48, 1.4, zf + 36.5], [3, 2.8, 3], '#d2cfc4');
  for (let x = -44; x <= 44; x += 2.7) paved(s, [x, 0.016, zf + 30], [0.12, 0.012, 5.5], C.PAINT);
  s.pool([0, 0.03, zf + 6], [40, 3], '#e4ecff', light, { level: 0.3 });
  const storeys = [{ use: 'warehouse', height: H }];
  const facade = facadeSpec({ style: 'tilt-up', palette: { wall, trim: accent, accent, glass: '#41575f', roof: '#8f8b82' }, storeys, faces,
    trims: { parapet: { height: 1.2 }, band: { y: H - 1, height: 1.0, color: accent }, panelJoint: { spacing: 7.3 } }, roof: { kind: 'flat', parapet: 1.2 }, night: { dockLit: 1 },
    notes: 'Clear height 9.75 m under the roof structure; dock doors are drive-in leaves 3.66 x 4.27.' });
  d.name = name;
  return realDescriptor(d, { enterable: 'exterior', lot: [104, 190], building: [BW, BD], storeys, facade, plan: { entrance: [x0 + 4.8 + 1.2, zf], clear: 9.75, docks: dock.length, court: 36 } });
}
