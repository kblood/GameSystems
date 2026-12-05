// Car paint detail for close views: the clear coat's orange peel and the colour coat's metal flakes, drawn procedurally in each
// mesh's own frame (no UVs or textures needed, any model). Both fade out as the camera moves away, once a wave or a flake is smaller
// than a pixel: from there the material's own roughness already stands for them, so a car at chase distance draws exactly as before
// and nothing shimmers. Takes THREE; one shared program key, so every car's paint is one variant.
//
// Peel bends only the clear coat's normal (its reflections waver the way a real panel's do); flakes tilt only the base layer's
// normal and sharpen a share of them, so the metallic layer glints under the sun while the clear coat stays smooth.

export const PAINT_NAME = /^paint/i;
const PROGRAM_KEY = 'car-paint-detail';

const FLAKE_M = 0.0008;          // flake cluster size
const FLAKE_TILT = 0.55;         // spread of flake normals (rad-ish)
const PEEL_M = [0.0034, 0.0014]; // orange-peel wavelengths
const PEEL_HEIGHT_M = 6e-6;      // peel amplitude (slopes of about 0.01)
const f = value => value.toFixed(6);

const VERTEX_HEAD = 'varying vec3 vPaintP;\n';
const VERTEX_BODY = '\nvPaintP = transformed;\n';

const FRAGMENT_HEAD = `
varying vec3 vPaintP;
uniform float uPaintDetail;
vec3 ocPaintHash3(vec3 p) {
  p = fract(p * vec3(0.1031, 0.1030, 0.0973));
  p += dot(p, p.yxz + 33.33);
  return fract((p.xxy + p.yxx) * p.zyx);
}
float ocPaintNoise(vec3 p) {
  vec3 i = floor(p), u = fract(p);
  u = u * u * (3.0 - 2.0 * u);
  float a = ocPaintHash3(i).x, b = ocPaintHash3(i + vec3(1, 0, 0)).x, c = ocPaintHash3(i + vec3(0, 1, 0)).x, d = ocPaintHash3(i + vec3(1, 1, 0)).x;
  float e = ocPaintHash3(i + vec3(0, 0, 1)).x, g = ocPaintHash3(i + vec3(1, 0, 1)).x, h = ocPaintHash3(i + vec3(0, 1, 1)).x, k = ocPaintHash3(i + vec3(1, 1, 1)).x;
  return mix(mix(mix(a, b, u.x), mix(c, d, u.x), u.y), mix(mix(e, g, u.x), mix(h, k, u.x), u.y), u.z) - 0.5;
}
// A height field's normal (three.js bump mapping, Mikkelsen's surface gradient), for a height in metres.
vec3 ocPaintBump(vec3 surfPos, vec3 surfNorm, vec2 dHdxy, float faceDir) {
  vec3 sigmaX = dFdx(surfPos), sigmaY = dFdy(surfPos);
  vec3 r1 = cross(sigmaY, surfNorm), r2 = cross(surfNorm, sigmaX);
  float det = dot(sigmaX, r1) * faceDir;
  vec3 grad = sign(det) * (dHdxy.x * r1 + dHdxy.y * r2);
  return normalize(abs(det) * surfNorm - grad);
}
`;

// After the base normal: flakes, in metallic paint only, and not where a scratch (vehicle-damage scratch-gpu.js) has scuffed the
// clear coat or cut through to primer or metal. Derivatives stay outside any branch but the uniform one (uniform control flow), which
// skips the work entirely when the detail is off.
const FLAKES = `
float ocPaintFoot = length(fwidth(vPaintP)) + 1e-7;
if (uPaintDetail > 0.0) {
  float show = uPaintDetail * (1.0 - smoothstep(0.6, 1.5, ocPaintFoot / ${f(FLAKE_M)})) * smoothstep(0.15, 0.45, metalnessFactor);
  #ifdef OC_SCRATCH_LAYERS
  show *= 1.0 - clamp(ocHaze + ocCoat + ocPrimer + ocMetal, 0.0, 1.0);
  #endif
  vec3 flake = ocPaintHash3(floor(vPaintP / ${f(FLAKE_M)}));
  vec3 tilt = (flake - 0.5) * ${f(FLAKE_TILT)};
  normal = normalize(normal + show * (tilt - normal * dot(tilt, normal)));
  roughnessFactor = mix(roughnessFactor, roughnessFactor * 0.4, show * step(0.68, flake.z));
}
`;

const PEEL = `
#ifdef USE_CLEARCOAT
if (uPaintDetail > 0.0) {
  float peel = uPaintDetail * (1.0 - smoothstep(${f(PEEL_M[1] * 0.9)}, ${f(PEEL_M[0])}, ocPaintFoot));
  float height = (ocPaintNoise(vPaintP / ${f(PEEL_M[0])}) + 0.45 * ocPaintNoise(vPaintP / ${f(PEEL_M[1])})) * ${f(PEEL_HEIGHT_M)};
  vec2 slope = vec2(dFdx(height), dFdy(height)) * peel;
  clearcoatNormal = ocPaintBump(-vViewPosition, clearcoatNormal, slope, faceDirection);
}
#endif
`;

export function createCarPaint({ THREE, detail = 1 } = {}) {
  if (!THREE) throw new TypeError('createCarPaint needs THREE');
  const uniforms = { uPaintDetail: { value: detail } };
  const patched = new WeakSet();

  function apply(material) {
    if (!material?.isMeshStandardMaterial || patched.has(material)) return false;
    patched.add(material);
    const compile = material.onBeforeCompile, clone = material.clone;
    // three.js's default program key is the hook's source, and this hook's source is the same for every material: name the hook it
    // wraps instead (or that material's own key), so two materials with different earlier hooks never share a program.
    const own = Object.prototype.hasOwnProperty.call(material, 'customProgramCacheKey') ? material.customProgramCacheKey : null;
    const inner = own ?? (() => compile.toString());
    material.onBeforeCompile = function (shader, renderer) {
      compile.call(this, shader, renderer);
      shader.uniforms.uPaintDetail = uniforms.uPaintDetail;
      shader.vertexShader = shader.vertexShader
        .replace('#include <common>', `#include <common>\n${VERTEX_HEAD}`)
        .replace('#include <begin_vertex>', `#include <begin_vertex>${VERTEX_BODY}`);
      shader.fragmentShader = shader.fragmentShader
        .replace('#include <common>', `#include <common>\n${FRAGMENT_HEAD}`)
        .replace('#include <normal_fragment_maps>', `#include <normal_fragment_maps>\n${FLAKES}`)
        .replace('#include <clearcoat_normal_fragment_maps>', `#include <clearcoat_normal_fragment_maps>\n${PEEL}`);
    };
    material.customProgramCacheKey = function () { return `${inner.call(this)}|${PROGRAM_KEY}`; };
    // Material.copy drops shader hooks: a copy (the scratch and damage layers clone paint) is patched like its original.
    material.clone = function () {
      const copy = clone.call(this);
      apply(copy);
      return copy;
    };
    material.needsUpdate = true;
    return true;
  }

  return {
    uniforms,
    apply,
    wants: material => Boolean(material?.isMeshStandardMaterial && PAINT_NAME.test(material.name ?? '')),
    // 0 turns the detail off, and skips its cost, without a recompile (the lower tiers).
    set detail(value) { uniforms.uPaintDetail.value = value; },
    get detail() { return uniforms.uPaintDetail.value; },
  };
}
