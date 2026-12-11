// GameSystems character-cc extension (MIT, own code; no CharacterCreator code): realism tiers for skin, hair, eyes and
// lashes. Source of truth: GameSystems/extensions/character-cc. three.js r170 onBeforeCompile patches over the glTF
// MeshStandardMaterials, one shader program per material kind and tier (customProgramCacheKey), so a game that prewarms
// one rig per tier compiles nothing during play; every per-character value is a uniform.
//
// One setting picks the tier (ccCharacters({ quality: 'HIGH' | 'MEDIUM' | 'LOW' | 'MINIMAL' }), see qualityFor() in
// index.js); within a tier the expensive terms fade out with view distance in the shader (no program switch).
//   HIGH     close-ups / VR: skin maps (AO, thinness, blood flow, oil), per-channel SSS with a smooth red normal,
//            back-light transmission, detail normal (pores + micro relief), freckles / age spots / blotches, dual-lobe
//            specular, peach-fuzz rim; hair Kajiya-Kay with two shifted lobes; eyelid occlusion on the eyeballs.
//   MEDIUM   default third person: as HIGH without the smooth red normal, the second specular lobe and the fuzz rim.
//   LOW      crowds: skin maps + wrap SSS + blood flow + oil roughness (no detail texture, no transmission); hair one
//            Kajiya-Kay lobe; receives shadows, casts none.
//   MINIMAL  the glTF materials untouched (what 'low' always was).
// Engine-neutral parameters (REALISM_PARAMS) and the texture layouts are mirrored in data/realism.json and documented
// with their Unity URP/HDRP mapping in docs/CHARACTER_REALISM.md.
import * as THREE from 'three';
import { markShared } from './share.js';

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
    primary: Object.freeze({ strength: 0.16, exponent: 160, shift: 0.08 }),
    secondary: Object.freeze({ strength: 0.32, exponent: 36, shift: -0.12 }),
    rootTone: 0.72, tipTone: 1.1, gradientLength: 0.2, mipAlpha: 0.3,
  }),
  eyes: Object.freeze({ scleraTone: 0.82, lidTop: 0.6, lidBottom: 0.3, corner: 0.35, scleraRoughness: 0.12 }),
  lashes: Object.freeze({ lowerAlpha: 0.55, lowerFromV: 0.56 }),
});

const SKIN_MAPS_URL = new URL('./data/skin_maps.png', import.meta.url);
let skinMapsPromise = null, detailTexture = null, fallbackMaps = null;

function mulberry32(seed) {
  return () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
/** Tileable value noise on an N-periodic lattice of `cells` cells. */
function valueNoise(N, cells, rnd) {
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

function skinDetailTexture() {
  if (detailTexture) return detailTexture;
  const { data, size } = makeSkinDetailData();
  detailTexture = new THREE.DataTexture(data, size, size, THREE.RGBAFormat);
  detailTexture.wrapS = detailTexture.wrapT = THREE.RepeatWrapping;
  detailTexture.minFilter = THREE.LinearMipmapLinearFilter; detailTexture.magFilter = THREE.LinearFilter;
  detailTexture.generateMipmaps = true; detailTexture.anisotropy = 4; detailTexture.needsUpdate = true;
  detailTexture.name = 'rzSkinDetail';
  return markShared(detailTexture);
}
function neutralMaps() {
  if (fallbackMaps) return fallbackMaps;
  fallbackMaps = new THREE.DataTexture(new Uint8Array([255, 0, 0, 0]), 1, 1, THREE.RGBAFormat);
  fallbackMaps.needsUpdate = true; fallbackMaps.name = 'rzSkinMapsNeutral';
  return markShared(fallbackMaps);
}
/**
 * The baked skin maps (data/skin_maps.png, CC0, tools/bake_skin_maps.mjs): R AO x cavity, G thinness, B blood flow,
 * A oiliness, in the body's glTF UVs. Loaded once; a neutral 1x1 texture when it cannot load (node, missing file).
 */
export function loadSkinMaps(url = SKIN_MAPS_URL) {
  if (skinMapsPromise) return skinMapsPromise;
  if (typeof document === 'undefined' && typeof createImageBitmap === 'undefined') return (skinMapsPromise = Promise.resolve(neutralMaps()));
  skinMapsPromise = new THREE.TextureLoader().loadAsync(String(url)).then(texture => {
    texture.flipY = false; texture.colorSpace = THREE.NoColorSpace; texture.channel = 0;
    texture.wrapS = texture.wrapT = THREE.ClampToEdgeWrapping; texture.anisotropy = 4; texture.name = 'rzSkinMaps';
    texture.needsUpdate = true;
    return markShared(texture);
  }).catch(error => {
    console.warn(`[character-cc] skin maps unavailable (${error?.message ?? error}); realism skin runs without AO / masks`);
    return neutralMaps();
  });
  return skinMapsPromise;
}

const luminance = c => 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
const smooth = (a, b, x) => { const t = Math.max(0, Math.min(1, (x - a) / (b - a))); return t * t * (3 - 2 * t); };
/** 32-bit hash of a string (stable per-character seeds from ids or colours). */
export function hashSeed(value) {
  let h = 2166136261;
  for (const ch of String(value)) { h ^= ch.charCodeAt(0); h = Math.imul(h, 16777619); }
  return h >>> 0;
}

/**
 * Per-character skin variation { redness, freckles, age, oil, seed } (0..1 each, seed any number), filled in from a seed
 * and the skin tint where missing: fair skin freckles and flushes more often, deep skin rarely shows either.
 */
export function skinVariation(skinHex = '#c99a80', overrides = {}, seed = hashSeed(skinHex)) {
  const rnd = mulberry32(Number(overrides.seed ?? seed) | 0);
  const color = new THREE.Color(skinHex), fair = smooth(0.08, 0.5, luminance(color));
  const freckleRoll = rnd();
  return {
    redness: overrides.redness ?? 0.35 + 0.5 * rnd(),
    freckles: overrides.freckles ?? (freckleRoll < 0.15 + 0.45 * fair * fair ? 0.25 + 0.75 * rnd() * fair : 0.05 * rnd()),
    age: overrides.age ?? 0.3,
    oil: overrides.oil ?? 0.45 + 0.4 * rnd(),
    seed: (Number(overrides.seed ?? seed) % 997) / 997,
  };
}

const COMMON = '#include <common>';
function insertAfter(source, anchor, code, label) {
  if (!source.includes(anchor)) throw new Error(`[character-cc realism] ${label}: anchor ${anchor} not found`);
  return source.replace(anchor, `${anchor}\n${code}`);
}
function replaceOnce(source, from, to, label) {
  if (!source.includes(from)) throw new Error(`[character-cc realism] ${label}: patch anchor not found`);
  return source.replace(from, to);
}
/** Inlines a chunk so it can be patched. */
const inline = (source, chunk) => source.replace(`#include <${chunk}>`, THREE.ShaderChunk[chunk]);
const DIRECT_FN = 'void RE_Direct_Physical(';
/** Replaces three's RE_Direct_Physical body with `body` (same signature: directLight, geometry*, material, reflectedLight). */
function replaceDirect(fragment, body, label) {
  let f = inline(fragment, 'lights_physical_pars_fragment');
  const start = f.indexOf(DIRECT_FN);
  if (start < 0) throw new Error(`[character-cc realism] ${label}: RE_Direct_Physical not found`);
  const open = f.indexOf('{', start);
  let depth = 0, end = open;
  for (; end < f.length; end++) {
    if (f[end] === '{') depth++;
    else if (f[end] === '}' && --depth === 0) break;
  }
  return `${f.slice(0, open)}{\n${body}\n}${f.slice(end + 1)}`;
}
/** Unshadowed light colour for transmission (lights_fragment_begin multiplies the shadow in before RE_Direct). */
function captureUnshadowed(fragment, label) {
  let f = inline(fragment, 'lights_fragment_begin');
  for (const call of ['getPointLightInfo( pointLight, geometryPosition, directLight );', 'getSpotLightInfo( spotLight, geometryPosition, directLight );',
    'getDirectionalLightInfo( directionalLight, directLight );']) {
    if (!f.includes(call)) throw new Error(`[character-cc realism] ${label}: ${call} not found`);
    f = f.split(call).join(`${call}\n\t\trzUnshadowed = directLight.color;`);
  }
  return f;
}
function ownUniforms(material, uniforms) {
  material.userData.pluginUniforms = Object.assign(material.userData.pluginUniforms ?? {}, uniforms);
  return material.userData.pluginUniforms;
}
/** Chains a patch after the material's current onBeforeCompile (e.g. the hair collision upgrade). */
function chain(material, patch, key) {
  const previous = material.onBeforeCompile, previousKey = material.customProgramCacheKey?.bind(material);
  const hadPrevious = previous && previous !== THREE.Material.prototype.onBeforeCompile;
  material.onBeforeCompile = (shader, renderer) => {
    if (hadPrevious) previous.call(material, shader, renderer);
    patch(shader);
  };
  material.customProgramCacheKey = () => `${hadPrevious && previousKey ? previousKey() : ''}|${key}`;
  material.needsUpdate = true;
  return material;
}

// ------------------------------------------------------------------------------------------------------------- skin
const SKIN_PARS = /* glsl */`
uniform sampler2D rzMaps; uniform sampler2D rzDetail; uniform sampler2D rzRegions;
uniform vec4 rzSkin;      // redness, freckles, age, oil
uniform vec4 rzSkin2;     // melanin, seed, detail strength, albedo max luminance
uniform vec3 rzWrap; uniform vec3 rzScatter; uniform vec4 rzSpec;   // spec: F0, oily roughness, AO on direct, AO on spec
uniform float rzDetailRepeat; uniform vec2 rzFade; uniform float ccAreola; uniform float ccInvGain; uniform float rzHasRegions;
vec4 rzM = vec4( 1.0, 0.0, 0.0, 0.0 );
vec3 rzSmoothN = vec3( 0.0, 0.0, 1.0 );
vec3 rzUnshadowed = vec3( 0.0 );
float rzNear = 0.0;
`;
const SKIN_ALBEDO = /* glsl */`
{
  #ifdef USE_AOMAP
  vec2 rzUv = vAoMapUv;
  #else
  vec2 rzUv = vec2( 0.5 );
  #endif
  rzM = texture2D( rzMaps, rzUv );
  rzNear = 1.0 - smoothstep( rzFade.x, rzFade.y, length( vViewPosition ) );
  #ifdef USE_MAP
  if ( rzHasRegions > 0.5 ) {   // male bodies: tone the female albedo's areolas down (regions mask G)
    float rzAreola = texture2D( rzRegions, vMapUv ).g;
    diffuseColor.rgb = mix( diffuseColor.rgb, diffuse * ccInvGain * 0.97, clamp( rzAreola * 1.4, 0.0, 1.0 ) * ccAreola );
  }
  #endif
  // keep very light tints inside the measured skin albedo range (soft knee on luminance)
  float rzL = dot( diffuseColor.rgb, vec3( 0.2126, 0.7152, 0.0722 ) );
  if ( rzL > rzSkin2.w ) diffuseColor.rgb *= ( rzSkin2.w + ( rzL - rzSkin2.w ) * 0.3 ) / rzL;
  float rzVis = 1.0 - 0.75 * rzSkin2.x;      // blood flow and freckles show on fair skin, barely on deep skin
  diffuseColor.rgb *= mix( vec3( 1.0 ), vec3( 1.05, 0.8, 0.8 ), rzM.b * rzSkin.x * rzVis );
  #if RZ_LEVEL >= 2
  {
    float rzBlotch = texture2D( rzDetail, rzUv * 5.0 + rzSkin2.y ).b - 0.5;
    diffuseColor.rgb *= 1.0 + rzBlotch * vec3( 0.12, 0.17, 0.2 ) * ( 0.5 + 0.5 * rzVis );
    float rzSpeck = texture2D( rzDetail, rzUv * rzDetailRepeat * 0.21 + rzSkin2.y * 7.0 ).a;
    float rzDensity = rzSkin.y * ( 0.25 + 0.75 * rzM.b );
    float rzFreckle = smoothstep( 1.0 - rzDensity * 0.6, 1.0 - rzDensity * 0.6 + 0.12, rzSpeck ) * rzNear;
    float rzSpot = texture2D( rzDetail, rzUv * rzDetailRepeat * 0.07 + rzSkin2.y * 3.0 + 0.37 ).a;
    rzFreckle = max( rzFreckle, smoothstep( 0.93 - rzSkin.z * 0.2, 1.0 - rzSkin.z * 0.2, rzSpot ) * rzSkin.z * 0.8 );
    diffuseColor.rgb *= mix( vec3( 1.0 ), vec3( 0.74, 0.58, 0.47 ), rzFreckle * ( 0.35 + 0.4 * rzVis ) );
  }
  #endif
}
`;
const SKIN_ROUGHNESS = /* glsl */`
roughnessFactor = mix( roughnessFactor, rzSpec.y, clamp( rzM.a * rzSkin.w * 1.3, 0.0, 1.0 ) );
roughnessFactor += rzSkin.z * 0.06;
`;
const SKIN_NORMAL = /* glsl */`
rzSmoothN = nonPerturbedNormal;
#if RZ_LEVEL >= 2 && defined( USE_NORMALMAP_TANGENTSPACE )
{
  vec2 rzD = texture2D( rzDetail, vNormalMapUv * rzDetailRepeat ).xy * 2.0 - 1.0;
  normal = normalize( normal + tbn * vec3( rzD * rzSkin2.z * rzNear * ( 1.0 + 0.6 * rzSkin.z ), 0.0 ) );
}
#endif
`;
const SKIN_DIRECT = /* glsl */`
  vec3 L = directLight.direction;
  float rzNLd = dot( geometryNormal, L );
  #if RZ_LEVEL >= 3
  float rzNLs = dot( rzSmoothN, L );
  vec3 rzNL = vec3( rzNLs, mix( rzNLs, rzNLd, 0.6 ), rzNLd );    // red scatters furthest: it sees the smooth normal
  #else
  vec3 rzNL = vec3( rzNLd );
  #endif
  vec3 rzW = rzWrap * ( 0.6 + 0.8 * rzM.g );
  vec3 rzDiff = clamp( ( rzNL + rzW ) / ( 1.0 + rzW ), 0.0, 1.0 ) * mix( 1.0, rzM.r, rzSpec.z );
  reflectedLight.directDiffuse += rzDiff * directLight.color * BRDF_Lambert( material.diffuseColor );
  #if RZ_LEVEL >= 2
  {   // light through thin parts (ears, nostrils, fingers): back light plus diffuse transmission
    vec3 rzLt = mix( directLight.color, rzUnshadowed, 0.6 );
    float rzBack = pow( clamp( dot( geometryViewDir, - normalize( L + geometryNormal * 0.3 ) ), 0.0, 1.0 ), 4.0 );
    reflectedLight.directDiffuse += ( rzBack + 0.35 * clamp( - rzNLd, 0.0, 1.0 ) ) * rzM.g * rzScatter * rzLt * material.diffuseColor;
  }
  #endif
  float dotNL = clamp( rzNLd, 0.0, 1.0 );
  vec3 irradiance = dotNL * directLight.color * mix( 1.0, rzM.r, rzSpec.w );
  #if RZ_LEVEL >= 3
  PhysicalMaterial rzLobe1 = material; rzLobe1.roughness = clamp( material.roughness * RZ_LOBE_NEAR, 0.05, 1.0 );
  PhysicalMaterial rzLobe2 = material; rzLobe2.roughness = clamp( material.roughness * RZ_LOBE_FAR, 0.05, 1.0 );
  reflectedLight.directSpecular += irradiance * mix( BRDF_GGX( L, geometryViewDir, geometryNormal, rzLobe1 ),
    BRDF_GGX( L, geometryViewDir, geometryNormal, rzLobe2 ), RZ_LOBE_MIX );
  float rzNV = clamp( dot( geometryNormal, geometryViewDir ), 0.0, 1.0 );
  reflectedLight.directDiffuse += pow( 1.0 - rzNV, 4.0 ) * clamp( rzNLd + 0.4, 0.0, 1.0 ) * directLight.color * material.diffuseColor * RZ_FUZZ * rzNear;
  #else
  reflectedLight.directSpecular += irradiance * BRDF_GGX( L, geometryViewDir, geometryNormal, material );
  #endif
`;

/**
 * Realism skin for one (per-character) skin material at `tier`: returns the patched material (the same object, now with
 * aoMap = the skin maps). `maps`: loadSkinMaps() result; `regions`: the CharacterCreator regions texture (areolas) or null;
 * `variation`: skinVariation(); `gain`: the albedo tint gain (userData.tint.gain).
 */
export function realismSkin(material, { tier = 'MEDIUM', maps = neutralMaps(), regions = null, variation = skinVariation() } = {}) {
  const level = tierLevel(tier);
  if (!level) return material;
  const P = REALISM_PARAMS.skin;
  const gain = Number(material.userData?.tint?.gain) || 1;
  material.roughness = P.roughness; material.metalness = 0; material.envMapIntensity = P.envIntensity;
  material.aoMap = maps; material.aoMapIntensity = 1;
  const uniforms = ownUniforms(material, {
    rzMaps: { value: maps }, rzDetail: { value: skinDetailTexture() }, rzRegions: { value: regions ?? neutralMaps() },
    rzHasRegions: { value: regions ? 1 : 0 }, ccAreola: { value: 0 }, ccInvGain: { value: 1 / gain },
    rzSkin: { value: new THREE.Vector4() }, rzSkin2: { value: new THREE.Vector4() },
    rzWrap: { value: new THREE.Vector3(...P.wrap) }, rzScatter: { value: new THREE.Vector3(...P.scatter) },
    rzSpec: { value: new THREE.Vector4(P.specularF0, P.roughnessOily, P.aoDirect, P.aoSpecular) },
    rzDetailRepeat: { value: P.detailRepeat }, rzFade: { value: new THREE.Vector2(P.detailFadeNear, P.detailFadeFar) },
  });
  material.userData.rzTier = tier;
  setSkinVariation(material, variation);
  return chain(material, shader => {
    Object.assign(shader.uniforms, uniforms);
    shader.defines = { ...shader.defines, RZ_LEVEL: level, RZ_LOBE_NEAR: P.dualLobe.near.toFixed(3), RZ_LOBE_FAR: P.dualLobe.far.toFixed(3),
      RZ_LOBE_MIX: P.dualLobe.mix.toFixed(3), RZ_FUZZ: P.fuzz.toFixed(3) };
    let f = shader.fragmentShader;
    f = insertAfter(f, COMMON, SKIN_PARS, 'skin');
    f = insertAfter(f, '#include <map_fragment>', SKIN_ALBEDO, 'skin');
    f = insertAfter(f, '#include <roughnessmap_fragment>', SKIN_ROUGHNESS, 'skin');
    f = insertAfter(f, '#include <normal_fragment_maps>', SKIN_NORMAL, 'skin');
    f = insertAfter(f, '#include <lights_physical_fragment>', 'material.specularColor = vec3( rzSpec.x ); material.specularF90 = 1.0;', 'skin');
    f = replaceDirect(f, SKIN_DIRECT, 'skin');
    if (level >= 2) f = captureUnshadowed(f, 'skin');
    shader.fragmentShader = f;
  }, `rzSkin${level}`);
}

/** Updates the per-character skin values of a realism skin material (tint changes call this through setSkinTint). */
export function setSkinVariation(material, variation = {}) {
  const u = material.userData?.pluginUniforms;
  if (!u?.rzSkin) return false;
  const P = REALISM_PARAMS.skin, v = { ...skinVariation(), ...variation };
  const tint = material.color.clone().multiplyScalar(u.ccInvGain.value);
  const melanin = 1 - smooth(0.03, 0.45, luminance(tint));
  u.rzSkin.value.set(v.redness, v.freckles, v.age, v.oil);
  u.rzSkin2.value.set(melanin, v.seed, P.detailStrength, P.albedoMaxLuminance);
  material.userData.rzVariation = v;
  return true;
}

// ------------------------------------------------------------------------------------------------------------- hair
const HAIR_VERTEX_PARS = /* glsl */`
uniform vec3 rzCrown;
varying vec3 vRzStrand; varying float vRzLen;
`;
const hairVertex = hasLen => /* glsl */`
{
  // strand direction: away from the crown along the surface, falling with gravity below it; skinned like the normal
  vec3 rzRel = position - rzCrown;
  vec3 rzT = rzRel - normal * dot( rzRel, normal );
  vec3 rzG = vec3( 0.0, -1.0, 0.0 ) - normal * dot( vec3( 0.0, -1.0, 0.0 ), normal );
  rzT = normalize( mix( normalize( rzT + vec3( 0.0, -1e-4, 0.0 ) ), normalize( rzG + vec3( 0.0, 0.0, 1e-4 ) ), smoothstep( -0.03, -0.14, rzRel.y ) ) );
  #ifdef USE_SKINNING
  rzT = ( skinMatrix * vec4( rzT, 0.0 ) ).xyz;
  #endif
  vRzStrand = normalize( ( modelViewMatrix * vec4( rzT, 0.0 ) ).xyz );
  vRzLen = ${hasLen ? '_cchair' : '0.1'};
}
`;
const HAIR_PARS = /* glsl */`
uniform vec4 rzHairA;   // primary strength, primary exponent, primary shift, wrap
uniform vec4 rzHairB;   // secondary strength, secondary exponent, secondary shift, mip alpha boost
uniform vec3 rzRootTip; // root tone, tip tone, gradient length (m)
varying vec3 vRzStrand; varying float vRzLen;
vec3 rzHairT = vec3( 0.0, 1.0, 0.0 ); float rzJitter = 0.0; vec3 rzHairAlbedo = vec3( 0.5 );
`;
const HAIR_ALBEDO = /* glsl */`
#if RZ_ROOT_TIP
diffuseColor.rgb *= mix( rzRootTip.x, rzRootTip.y, smoothstep( 0.0, rzRootTip.z, vRzLen ) );
#endif
#ifdef USE_MAP
{
  rzJitter = dot( sampledDiffuseColor.rgb, vec3( 0.3333 ) ) - 0.5;
  // keep alpha coverage in the smaller mips: averaged alpha would thin hair out with distance
  vec2 rzTs = vec2( textureSize( map, 0 ) );
  vec2 rzDx = dFdx( vMapUv * rzTs ), rzDy = dFdy( vMapUv * rzTs );
  diffuseColor.a *= 1.0 + max( 0.0, 0.5 * log2( max( dot( rzDx, rzDx ), dot( rzDy, rzDy ) ) ) ) * rzHairB.w;
}
#endif
rzHairAlbedo = diffuseColor.rgb;
`;
const HAIR_NORMAL = /* glsl */`
rzHairT = normalize( vRzStrand - normal * dot( vRzStrand, normal ) + vec3( 1e-5 ) );
`;
const HAIR_DIRECT = /* glsl */`
  vec3 L = directLight.direction, V = geometryViewDir, N = geometryNormal;
  float rzNL = dot( N, L );
  reflectedLight.directDiffuse += clamp( ( rzNL + rzHairA.w ) / ( 1.0 + rzHairA.w ), 0.0, 1.0 ) * directLight.color * BRDF_Lambert( material.diffuseColor );
  vec3 H = normalize( L + V );
  float rzVis = smoothstep( -0.15, 0.25, rzNL );
  vec3 rzT1 = normalize( rzHairT + N * ( rzHairA.z + rzJitter * 0.35 ) );
  float rzTH1 = dot( rzT1, H );
  vec3 rzSpecular = vec3( pow( sqrt( max( 0.0, 1.0 - rzTH1 * rzTH1 ) ), rzHairA.y ) * rzHairA.x );
  #if RZ_LEVEL >= 2
  vec3 rzT2 = normalize( rzHairT + N * ( rzHairB.z + rzJitter * 0.35 ) );
  float rzTH2 = dot( rzT2, H );
  rzSpecular += pow( sqrt( max( 0.0, 1.0 - rzTH2 * rzTH2 ) ), rzHairB.y ) * rzHairB.x * sqrt( rzHairAlbedo ) * ( 0.6 + rzJitter );
  #endif
  reflectedLight.directSpecular += rzSpecular * rzVis * directLight.color;
`;

/** Crown point (mesh space) of a hair geometry: top centre, a little behind the middle. */
export function hairCrown(geometry) {
  const position = geometry?.attributes?.position;
  if (!position) return new THREE.Vector3(0, 1.655, 0);
  let top = -Infinity, minZ = Infinity, maxZ = -Infinity;
  for (let i = 0; i < position.count; i++) {
    const y = position.getY(i), z = position.getZ(i);
    if (y > top) top = y;
    if (Math.abs(position.getX(i)) < 0.05 && y > 1.45) { minZ = Math.min(minZ, z); maxZ = Math.max(maxZ, z); }
  }
  const mid = Number.isFinite(minZ) ? (minZ + maxZ) / 2 - 0.15 * (maxZ - minZ) : 0;
  return new THREE.Vector3(0, top - 0.012, mid);
}

/**
 * Realism hair for one hair material (after the CharacterCreator hair upgrade, if any: its collision and root-to-tip
 * gradient stay; without it this adds its own gradient from the _cchair attribute). Kajiya-Kay highlights along strand
 * directions derived from the crown (no tangent data in the GLBs), wrap diffuse, mip-level alpha boost for
 * alpha-to-coverage.
 */
export function realismHair(material, geometry, { tier = 'MEDIUM', rootTip = true } = {}) {
  const level = tierLevel(tier);
  if (!level) return material;
  const P = REALISM_PARAMS.hair, hasLen = !!geometry?.attributes?._cchair;
  material.roughness = Math.max(material.roughness ?? 0, P.roughness); material.envMapIntensity = P.envIntensity;
  const uniforms = ownUniforms(material, {
    rzCrown: { value: hairCrown(geometry) },
    rzHairA: { value: new THREE.Vector4(P.primary.strength, P.primary.exponent, P.primary.shift, P.wrap) },
    rzHairB: { value: new THREE.Vector4(P.secondary.strength, P.secondary.exponent, P.secondary.shift, P.mipAlpha) },
    rzRootTip: { value: new THREE.Vector3(P.rootTone, P.tipTone, P.gradientLength) },
  });
  material.userData.rzTier = tier;
  return chain(material, shader => {
    Object.assign(shader.uniforms, uniforms);
    shader.defines = { ...shader.defines, RZ_LEVEL: level, RZ_ROOT_TIP: rootTip ? 1 : 0 };
    let v = shader.vertexShader;
    v = insertAfter(v, COMMON, `${HAIR_VERTEX_PARS}${hasLen && !v.includes('attribute float _cchair') ? 'attribute float _cchair;' : ''}`, 'hair');
    v = insertAfter(v, '#include <skinnormal_vertex>', hairVertex(hasLen), 'hair');
    shader.vertexShader = v;
    let f = shader.fragmentShader;
    f = insertAfter(f, COMMON, HAIR_PARS, 'hair');
    f = insertAfter(f, '#include <map_fragment>', HAIR_ALBEDO, 'hair');
    f = insertAfter(f, '#include <normal_fragment_maps>', HAIR_NORMAL, 'hair');
    f = replaceDirect(f, HAIR_DIRECT, 'hair');
    shader.fragmentShader = f;
  }, `rzHair${level}${hasLen ? 'L' : ''}${rootTip ? 'R' : ''}`);
}

// ------------------------------------------------------------------------------------------------------- eyes, lashes
const EYE_VERTEX = /* glsl */`
varying vec3 vRzEyeN;
`;
const EYE_PARS = /* glsl */`
uniform vec4 rzEye;   // sclera tone, top lid, bottom lid, corners
varying vec3 vRzEyeN;
`;
const EYE_ALBEDO = /* glsl */`
{
  vec3 rzN = normalize( vRzEyeN );
  float rzOcc = 1.0 - rzEye.y * smoothstep( 0.02, 0.42, rzN.y ) - rzEye.z * smoothstep( -0.22, -0.55, rzN.y )
    - rzEye.w * smoothstep( 0.3, 0.75, abs( rzN.x ) );
  #if RZ_SCLERA
  diffuseColor.rgb *= rzEye.x * mix( vec3( 1.0 ), vec3( 1.0, 0.86, 0.84 ), smoothstep( 0.25, 0.7, abs( rzN.x ) ) );
  #endif
  diffuseColor.rgb *= clamp( rzOcc, 0.25, 1.0 );
}
`;
/** Eyeball (material 'Eye', sclera) or iris: lid occlusion from the rest normal, a slightly darker, pinker sclera. */
export function realismEye(material, { tier = 'MEDIUM' } = {}) {
  const level = tierLevel(tier);
  if (!level) return material;
  const P = REALISM_PARAMS.eyes, sclera = material.name === 'Eye';
  if (sclera) material.roughness = P.scleraRoughness;
  const uniforms = ownUniforms(material, { rzEye: { value: new THREE.Vector4(P.scleraTone, P.lidTop, P.lidBottom, P.corner) } });
  return chain(material, shader => {
    Object.assign(shader.uniforms, uniforms);
    shader.defines = { ...shader.defines, RZ_SCLERA: sclera ? 1 : 0 };
    shader.vertexShader = insertAfter(insertAfter(shader.vertexShader, COMMON, EYE_VERTEX, 'eye'), '#include <beginnormal_vertex>', 'vRzEyeN = normal;', 'eye');
    let f = insertAfter(shader.fragmentShader, COMMON, EYE_PARS, 'eye');
    shader.fragmentShader = insertAfter(f, '#include <map_fragment>', EYE_ALBEDO, 'eye');
  }, `rzEye${sclera ? 'S' : 'I'}`);
}
/** Eyelashes: the lower lashes (lower part of the MakeHuman lash texture) thinner, so they stop reading as stitches. */
export function realismLashes(material, { tier = 'MEDIUM' } = {}) {
  if (!tierLevel(tier)) return material;
  const P = REALISM_PARAMS.lashes;
  const uniforms = ownUniforms(material, { rzLash: { value: new THREE.Vector2(P.lowerAlpha, P.lowerFromV) } });
  return chain(material, shader => {
    Object.assign(shader.uniforms, uniforms);
    let f = insertAfter(shader.fragmentShader, COMMON, 'uniform vec2 rzLash;', 'lashes');
    shader.fragmentShader = insertAfter(f, '#include <map_fragment>', `
#ifdef USE_MAP
diffuseColor.a *= mix( 1.0, rzLash.x, step( rzLash.y, vMapUv.y ) );
#endif`, 'lashes');
  }, 'rzLash');
}

// ----------------------------------------------------------------------------------------------------------- fabric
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
const weaveTextures = new Map();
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
function weaveTexture(weave) {
  if (weaveTextures.has(weave)) return weaveTextures.get(weave);
  const N = 64, h = weaveHeight(weave, N), data = new Uint8Array(N * N * 4), wrap = i => ((i % N) + N) % N;
  const q = v => Math.round(Math.max(0, Math.min(1, v)) * 255);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const o = y * N + x, gx = h[y * N + wrap(x + 1)] - h[y * N + wrap(x - 1)], gy = h[wrap(y + 1) * N + x] - h[wrap(y - 1) * N + x];
    data[o * 4] = q(0.5 - gx * 0.9); data[o * 4 + 1] = q(0.5 - gy * 0.9); data[o * 4 + 2] = q(h[o]); data[o * 4 + 3] = 255;
  }
  const texture = new THREE.DataTexture(data, N, N, THREE.RGBAFormat);
  texture.wrapS = texture.wrapT = THREE.RepeatWrapping; texture.generateMipmaps = true;
  texture.minFilter = THREE.LinearMipmapLinearFilter; texture.magFilter = THREE.LinearFilter; texture.anisotropy = 4;
  texture.needsUpdate = true; texture.name = `rzWeave_${weave}`;
  weaveTextures.set(weave, markShared(texture));
  return texture;
}
const FABRIC_PARS = /* glsl */`
uniform sampler2D rzWeave; uniform sampler2D rzDetail;
uniform vec4 rzFabric;     // weave repeat, normal strength, sheen, wrap
uniform vec2 rzFabric2;    // heather strength, detail fade distance
float rzFabNear = 0.0;
mat3 rzCotangent( vec3 N, vec3 p, vec2 uv ) {
  vec3 dp1 = dFdx( p ), dp2 = dFdy( p ); vec2 duv1 = dFdx( uv ), duv2 = dFdy( uv );
  vec3 dp2perp = cross( dp2, N ), dp1perp = cross( N, dp1 );
  vec3 T = dp2perp * duv1.x + dp1perp * duv2.x, B = dp2perp * duv1.y + dp1perp * duv2.y;
  float s = inversesqrt( max( max( dot( T, T ), dot( B, B ) ), 1e-20 ) );
  return mat3( T * s, B * s, N );
}
`;
const FABRIC_ALBEDO = /* glsl */`
rzFabNear = 1.0 - smoothstep( 0.5, rzFabric2.y, length( vViewPosition ) );
#if RZ_LEVEL >= 2 && defined( USE_MAP )
{   // heather: slow colour variation of the dye, plus thread-level light/dark
  float rzHeather = texture2D( rzDetail, vMapUv * 3.0 ).b - 0.5;
  float rzThread = texture2D( rzWeave, vMapUv * rzFabric.x ).b - 0.5;
  diffuseColor.rgb *= 1.0 + rzHeather * rzFabric2.x * 2.0 + rzThread * 0.12 * rzFabNear;
}
#endif
`;
const FABRIC_NORMAL = /* glsl */`
#if RZ_LEVEL >= 2 && defined( USE_MAP )
{
  vec2 rzW = texture2D( rzWeave, vMapUv * rzFabric.x ).xy * 2.0 - 1.0;
  mat3 rzTbn = rzCotangent( normal, - vViewPosition, vMapUv );
  normal = normalize( normal + rzTbn * vec3( rzW * rzFabric.y * rzFabNear, 0.0 ) );
}
#endif
`;
const FABRIC_DIRECT = /* glsl */`
  vec3 L = directLight.direction;
  float rzNL = dot( geometryNormal, L );
  float dotNL = clamp( rzNL, 0.0, 1.0 );
  vec3 irradiance = dotNL * directLight.color;
  reflectedLight.directDiffuse += clamp( ( rzNL + rzFabric.w ) / ( 1.0 + rzFabric.w ), 0.0, 1.0 ) * directLight.color * BRDF_Lambert( material.diffuseColor );
  reflectedLight.directSpecular += irradiance * BRDF_GGX( L, geometryViewDir, geometryNormal, material );
  // fibre sheen: light scattered by loose fibres at grazing view, tinted by the dye
  float rzNV = clamp( dot( geometryNormal, geometryViewDir ), 0.0, 1.0 );
  reflectedLight.directDiffuse += pow( 1.0 - rzNV, 3.0 ) * clamp( rzNL + 0.3, 0.0, 1.0 ) * directLight.color * rzFabric.z * ( 0.25 + material.diffuseColor );
`;
/** Realism fabric for a garment material ('Cloth_<id>'): weave normal + thread shading, heather, fibre sheen, wrap diffuse. */
export function realismFabric(material, { tier = 'MEDIUM', fabric } = {}) {
  const level = tierLevel(tier);
  if (!level || !material) return material;
  const id = String(material.name || '').replace(/^Cloth_/, '');
  const spec = FABRICS[fabric ?? GARMENT_FABRIC[id] ?? 'jersey'] ?? FABRICS.jersey;
  const uniforms = ownUniforms(material, {
    rzWeave: { value: weaveTexture(spec.weave) }, rzDetail: { value: skinDetailTexture() },
    rzFabric: { value: new THREE.Vector4(spec.repeat, spec.normal, spec.sheen, spec.wrap) },
    rzFabric2: { value: new THREE.Vector2(spec.heather, 2.5) },
  });
  material.userData.rzTier = tier; material.userData.rzFabric = spec;
  return chain(material, shader => {
    Object.assign(shader.uniforms, uniforms);
    shader.defines = { ...shader.defines, RZ_LEVEL: level };
    let f = shader.fragmentShader;
    f = insertAfter(f, COMMON, FABRIC_PARS, 'fabric');
    f = insertAfter(f, '#include <map_fragment>', FABRIC_ALBEDO, 'fabric');
    f = insertAfter(f, '#include <normal_fragment_maps>', FABRIC_NORMAL, 'fabric');
    f = replaceDirect(f, FABRIC_DIRECT, 'fabric');
    shader.fragmentShader = f;
  }, `rzFabric${level}`);
}

/**
 * Applies the tier's realism upgrade to a material by its CharacterCreator role. Returns the (possibly same) material.
 * role: 'skin' | 'hair' | 'brows' | 'lashes' | 'eyes' (iris) | null; name 'Eye' is the sclera, 'Cloth_<id>' a garment.
 */
export function upgradeRealism(material, { role, tier, geometry, maps, regions, variation }) {
  if (!tierLevel(tier) || !material) return material;
  if (role === 'skin') return realismSkin(material, { tier, maps, regions, variation });
  if (role === 'hair') return realismHair(material, geometry, { tier, rootTip: !material.userData?.pluginUniforms?.ccRootTone });
  if (role === 'lashes') return realismLashes(material, { tier });
  if (role === 'eyes' || material.name === 'Eye') return realismEye(material, { tier });
  if (/^Cloth_/.test(material.name || '')) return realismFabric(material, { tier });
  return material;
}
