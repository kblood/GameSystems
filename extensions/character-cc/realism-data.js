// GameSystems character-cc: the realism tiers' data (MIT, GameSystems): tiers, engine-neutral parameters, fabrics and
// the procedural texture generators. No three.js, no DOM: the runtime (realism.js) turns these into textures and shader
// uniforms, the node tools (tools/export_engine_maps.mjs) into PNGs and data/realism.json for other engines.
// Deterministic: the same arguments give the same bytes everywhere.

export const CHARACTER_TIERS = Object.freeze(['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']);
const LEVEL = Object.freeze({ HIGH: 3, MEDIUM: 2, LOW: 1, MINIMAL: 0 });
/** 3 (HIGH) .. 0 (MINIMAL) for an upper-case tier name, else null. Lower-case 'low' / 'high' are the legacy presets. */
export const tierLevel = tier => (typeof tier === 'string' && tier === tier.toUpperCase() ? LEVEL[tier] ?? null : null);

/** Character features per tier (merged into qualityFor()'s feature set). */
// Distance LOD (character.setViewDistance(metres)): beyond faceDetailDistance the eyelashes, cornea, teeth and tongue are
// hidden (4 draw calls and ~8.9k of a body's ~37k triangles: the teeth alone are 7.1k); beyond shadowDistance the
// character stops casting shadows.
export const TIER_FEATURES = Object.freeze({
  HIGH: Object.freeze({ realism: 'HIGH', castShadows: true, receiveShadows: true, hairCollision: true, faceDetailDistance: 12, shadowDistance: 35 }),
  MEDIUM: Object.freeze({ realism: 'MEDIUM', castShadows: true, receiveShadows: true, hairCollision: false, faceDetailDistance: 8, shadowDistance: 18 }),
  LOW: Object.freeze({ realism: 'LOW', castShadows: false, receiveShadows: true, hairCollision: false, faceDetailDistance: 5, shadowDistance: 0 }),
  MINIMAL: Object.freeze({ realism: null, castShadows: false, receiveShadows: false, hairCollision: false, skinUpgrade: false, hairUpgrade: false,
    faceDetailDistance: 3, shadowDistance: 0 }),
});
/** Materials of the body GLB that the distance LOD hides beyond faceDetailDistance. */
export const FACE_DETAIL_MATERIALS = Object.freeze(['Eyelash', 'Cornea', 'Teeth', 'Tongue']);

/** Engine-neutral material parameters (linear values, metres). data/realism.json mirrors them for other engines. */
export const REALISM_PARAMS = Object.freeze({
  skin: Object.freeze({
    roughness: 0.52, roughnessOily: 0.3, specularF0: 0.028, envIntensity: 0.8,
    wrap: Object.freeze([0.42, 0.16, 0.08]), scatter: Object.freeze([0.95, 0.32, 0.16]),
    albedoMaxLuminance: 0.42, detailRepeat: 46, detailStrength: 0.42, detailFadeNear: 0.6, detailFadeFar: 3.0,
    aoDirect: 0.4, aoSpecular: 0.5, dualLobe: Object.freeze({ near: 0.8, far: 1.6, mix: 0.35 }), fuzz: 0.35,
  }),
  hair: Object.freeze({
    roughness: 0.7, envIntensity: 0.25, wrap: 0.45,
    // primary ~ Marschner R lobe: Fresnel 0.046 x a 5 degree longitudinal width, so dim; it was 0.16 and read as white
    // smears on black hair. strandContrast breaks the lobe up along the texture's strands (relative to its mean).
    primary: Object.freeze({ strength: 0.05, exponent: 160, shift: 0.08 }),
    secondary: Object.freeze({ strength: 0.2, exponent: 36, shift: -0.12 }),
    strandContrast: 1.0, jitterShift: 0.25,
    // coily styles (afro, curls, locs): strands point every way, so no crown-aligned band; a dim broad sheen instead
    curly: Object.freeze({ strength: 0.3, exponent: 0.3, shift: 0.3 }),
    rootTone: 0.72, tipTone: 1.1, gradientLength: 0.2, mipAlpha: 0.3,
  }),
  eyes: Object.freeze({ scleraTone: 0.82, lidTop: 0.6, lidBottom: 0.3, corner: 0.35, scleraRoughness: 0.12 }),
  lashes: Object.freeze({ lowerAlpha: 0.55, lowerFromV: 0.56 }),
});

/** Hair material names of coily styles: no crown-aligned highlight band (REALISM_PARAMS.hair.curly scales the lobes). */
export const CURLY_HAIR = /afro|curl|coil|kink|dread|locs?(?![a-z])/i;

/** Fabric per CharacterCreator garment id (material 'Cloth_<id>'): weave pattern, its tiling over the garment UVs, sheen. */
export const FABRICS = Object.freeze({
  denim: Object.freeze({ weave: 'twill', repeat: 110, normal: 0.55, sheen: 0.12, wrap: 0.18, heather: 0.07 }),
  twill: Object.freeze({ weave: 'twill', repeat: 150, normal: 0.4, sheen: 0.18, wrap: 0.2, heather: 0.04 }),
  jersey: Object.freeze({ weave: 'knit', repeat: 150, normal: 0.45, sheen: 0.28, wrap: 0.25, heather: 0.05 }),
  fleece: Object.freeze({ weave: 'fleece', repeat: 60, normal: 0.5, sheen: 0.45, wrap: 0.3, heather: 0.06 }),
  poplin: Object.freeze({ weave: 'plain', repeat: 170, normal: 0.3, sheen: 0.16, wrap: 0.22, heather: 0.03 }),
  wool: Object.freeze({ weave: 'twill', repeat: 90, normal: 0.45, sheen: 0.32, wrap: 0.25, heather: 0.08 }),
  leather: Object.freeze({ weave: 'leather', repeat: 30, normal: 0.35, sheen: 0, wrap: 0.05, heather: 0.05 }),
  satin: Object.freeze({ weave: 'plain', repeat: 220, normal: 0.15, sheen: 0.4, wrap: 0.2, heather: 0.02 }),
});
export const GARMENT_FABRIC = Object.freeze({
  jeans: 'denim', tshirt: 'jersey', dress: 'jersey', shorts: 'twill', skirt: 'wool', shirt: 'poplin', hoodie: 'fleece',
  jacket: 'twill', trenchcoat: 'twill', shoes: 'leather', boots: 'leather', bra: 'satin', panties: 'jersey', briefs: 'jersey',
  lingerie: 'satin',
});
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
