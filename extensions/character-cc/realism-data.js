// GameSystems character-cc: the realism tiers' procedural data (MIT, GameSystems). No three.js, no DOM: the runtime
// (realism.js) turns these into textures, the node tools (tools/export_unity_maps.mjs) into PNGs for other engines.
// Deterministic: the same arguments give the same bytes everywhere.

export function mulberry32(seed) {
  return () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
/** Tileable value noise on an N-periodic lattice of `cells` cells. */
export function valueNoise(N, cells, rnd) {
  const lattice = Float32Array.from({ length: cells * cells }, rnd), out = new Float32Array(N * N);
  const fade = t => t * t * (3 - 2 * t);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const fx = (x / N) * cells, fy = (y / N) * cells, ix = Math.floor(fx), iy = Math.floor(fy);
    const tx = fade(fx - ix), ty = fade(fy - iy), at = (i, j) => lattice[((j + cells) % cells) * cells + ((i + cells) % cells)];
    const a = at(ix, iy) + (at(ix + 1, iy) - at(ix, iy)) * tx, b = at(ix, iy + 1) + (at(ix + 1, iy + 1) - at(ix, iy + 1)) * tx;
    out[y * N + x] = a + (b - a) * ty;
  }
  return out;
}

/**
 * The shared skin detail texture (256², tileable, deterministic): RG detail normal (pores + a crossed micro-relief),
 * B low-frequency mottling noise (blotches), A speckles (freckles / age spots, thresholded per character). Data, linear.
 */
export function makeSkinDetailData(N = 256, seed = 7) {
  const rnd = mulberry32(seed), wrap = i => ((i % N) + N) % N, height = new Float32Array(N * N);
  // micro relief: two families of fine lines (integer wave vectors keep it tileable), broken up by noise
  const breakup = valueNoise(N, 16, rnd);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const u = x / N, v = y / N, n = breakup[y * N + x];
    const l1 = 1 - Math.abs(Math.sin(Math.PI * (u * 9 + v * 14) + n * 2.5));
    const l2 = 1 - Math.abs(Math.sin(Math.PI * (u * -13 + v * 8) + n * 3.1));
    height[y * N + x] = -0.22 * (l1 ** 6 + l2 ** 6);
  }
  // pores: small round dips of random size and depth
  for (let p = 0; p < N * N * 0.03; p++) {
    const cx = rnd() * N, cy = rnd() * N, s = 0.6 + rnd() * 0.8, d = 0.45 + rnd() * 0.55, R = Math.ceil(s * 3);
    for (let dy = -R; dy <= R; dy++) for (let dx = -R; dx <= R; dx++) {
      const px = Math.floor(cx) + dx, py = Math.floor(cy) + dy, ex = px - cx, ey = py - cy;
      height[wrap(py) * N + wrap(px)] -= d * Math.exp(-(ex * ex + ey * ey) / (2 * s * s));
    }
  }
  for (let i = 0; i < N * N; i++) height[i] += (rnd() - 0.5) * 0.18;
  const blotch = valueNoise(N, 8, rnd), blotch2 = valueNoise(N, 3, rnd);
  // speckles: soft dots, each with its own threshold level so density can be dialled per character
  const speckle = new Float32Array(N * N);
  for (let p = 0; p < N * N * 0.012; p++) {
    const cx = rnd() * N, cy = rnd() * N, s = 0.8 + rnd() * 1.6, level = rnd(), R = Math.ceil(s * 2.5);
    for (let dy = -R; dy <= R; dy++) for (let dx = -R; dx <= R; dx++) {
      const px = Math.floor(cx) + dx, py = Math.floor(cy) + dy, ex = px - cx, ey = py - cy;
      const w = Math.exp(-(ex * ex + ey * ey) / (2 * s * s));
      const o = wrap(py) * N + wrap(px);
      speckle[o] = Math.max(speckle[o], level * w);
    }
  }
  const data = new Uint8Array(N * N * 4), q = v => Math.round(Math.max(0, Math.min(1, v)) * 255);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const o = y * N + x;
    const gx = height[y * N + wrap(x + 1)] - height[y * N + wrap(x - 1)];
    const gy = height[wrap(y + 1) * N + x] - height[wrap(y - 1) * N + x];
    data[o * 4] = q(0.5 - gx * 0.5); data[o * 4 + 1] = q(0.5 - gy * 0.5);
    data[o * 4 + 2] = q(0.5 + (blotch[o] - 0.5) * 0.7 + (blotch2[o] - 0.5) * 0.5); data[o * 4 + 3] = q(speckle[o]);
  }
  return { data, size: N };
}

/** 32-bit hash of a string (stable per-character seeds from ids or colours). */
export function hashSeed(value) {
  let h = 2166136261;
  for (const ch of String(value)) { h ^= ch.charCodeAt(0); h = Math.imul(h, 16777619); }
  return h >>> 0;
}

/** Height field of one weave tile (N², tileable): twill (2/2 diagonal), plain, knit (stacked V loops), fleece, leather. */
export function weaveHeight(weave, N = 64, seed = 5) {
  const rnd = mulberry32(seed), h = new Float32Array(N * N), threads = 8;
  const noise = valueNoise(N, 16, rnd), coarse = valueNoise(N, 4, rnd);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const fx = (x / N) * threads, fy = (y / N) * threads, cx = Math.floor(fx), cy = Math.floor(fy), lx = fx - cx, ly = fy - cy;
    const n = noise[y * N + x];
    let v;
    if (weave === 'twill' || weave === 'plain') {
      const warpTop = weave === 'twill' ? ((cx + cy) % 4 + 4) % 4 < 2 : (cx + cy) % 2 === 0;
      const warp = Math.sin(Math.PI * lx), weft = Math.sin(Math.PI * ly);
      v = warpTop ? 0.55 + 0.45 * warp * (0.7 + 0.3 * weft) : 0.55 + 0.45 * weft * (0.7 + 0.3 * warp);
      v = v * (warpTop ? warp : weft) + 0.08 * n;
    } else if (weave === 'knit') {
      const col = (x / N) * threads * 2, lc = col - Math.floor(col), yy = fy + Math.abs(lc - 0.5) * 0.9;
      v = Math.sin(Math.PI * lc) * (0.6 + 0.4 * Math.sin(Math.PI * (yy - Math.floor(yy)))) + 0.1 * n;
    } else if (weave === 'fleece') {
      v = 0.6 * n + 0.4 * coarse[y * N + x];
    } else {
      v = 1 - Math.abs(noise[y * N + x] - 0.5) * 2;   // leather: ridged grain
      v = 0.7 * v * v + 0.3 * coarse[y * N + x];
    }
    h[y * N + x] = v;
  }
  return h;
}
