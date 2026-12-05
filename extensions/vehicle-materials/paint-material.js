// The car-paint patch: one onBeforeCompile layer for every vehicle body material (paint, plastic cladding, a wrapped panel), on top of
// three's MeshPhysicalMaterial / MeshStandardMaterial. Everything it adds is a uniform, so a finish, a tier, a car's wear field, its
// dirt and its livery change without compiling; the patch itself is one program key per base program (finishes.js: coat, pearl, bare).
//
// What it draws, all from UV1 (uv1.js) where a mesh has one:
//   flake    metallic flakes: a sparkle of tilted micro-facets in the base layer, faded to its mean once a pixel spans several flakes
//   peel     clear-coat orange peel: a faint long-wave ripple in the coat's reflection, close up only
//   wear     the scratch field (wear-paint.js) drawn as fine lines, gouges through to primer and bare metal, and a scuffed haze; the
//            lines are laid out in metres (UV1 x metresPerUV), so they keep their size on every car
//   grime    the model's AO/affinity map (R ambient occlusion, G dirt, B mud) times the car's dirt and mud levels, broken up by noise
//   livery   a per-car RGBA texture in UV1: a wrap, a two-tone split, decals
//   sky      without an environment map (OpenCity has none) metals and the clear coat reflect a small analytic sky instead of black;
//            documented as the stand-in for the reflection work of the A3e revisit, and compiled out as soon as a scene has an envMap
// A mesh without UV1 (a far LOD, a part outside the wear set) reads a constant UV, so every UV1 feature checks for a varying UV first.

export const PAINT_PROGRAM_KEY = 'oc-vm-paint-1';
export const PAINT_KINDS = Object.freeze({ paint: 0, plastic: 1 });

const VERTEX_DECLARE = `
  #ifndef USE_UV1
    attribute vec2 uv1;
  #endif
  varying vec2 vOcUv1;`;
const VERTEX_BODY = `
  vOcUv1 = uv1;`;

const FRAGMENT_DECLARE = `
  uniform sampler2D uOcField;
  uniform sampler2D uOcGrime;
  uniform sampler2D uOcLivery;
  uniform vec4 uOcModel;     // per model: x metres per UV1 unit, y grime map on
  uniform vec4 uOcWear;      // x field on, y detail, z kind (0 paint, 1 plastic)
  uniform vec4 uOcFinish;    // x flake, y flake scale, z orange peel, w livery on
  uniform vec4 uOcDirt;      // x dirt level, y mud level, z breakup on
  uniform vec4 uOcSkyZenith; // rgb zenith radiance, w sky fill on
  uniform vec3 uOcSkyHorizon;
  uniform vec3 uOcSkyGround;
  varying vec2 vOcUv1;
  float ocCoat, ocPrimer, ocMetal, ocDark, ocHaze, ocAO, ocDirtAmt, ocMudAmt, ocFlakeOn;
  vec2 ocTilt, ocP, ocDpx, ocDpy;
  vec3 ocFlakeTilt, ocFlakeN;
  float ocHasUv;
  uvec3 ocHash(uvec3 v) {
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    return v;
  }
  float ocUnit(uint h) { return float(h >> 8u) * (1.0 / 16777216.0); }
  // The trip count of a loop whose body is too big to copy: n, but through a uniform (metres per UV unit, never negative), so the
  // shader compiler cannot unroll it. D3D11's compiler (FXC, under ANGLE on Windows) inlines and optimises every call of every
  // function; with the wear lines, the dirt and the peel each written out per call, one paint program took 3-5 s to compile on a
  // cold start (stock physical paint: 0.1 s), and a city's worth of paint variants held the warm-up past a minute. Each repeated
  // call below is one loop body instead. Same maths, same image.
  int ocLoops(int n) { return n + int(min(uOcModel.x, 0.0)); }
  // The wear field where a mark is: a cubic B-spline from four bilinear taps (Sigg and Hadwiger 2005). Line presence and primer
  // are thresholds of the field, and bilinear isolines kink at every texel edge (small squares round each mark, blocks at 128²);
  // the spline keeps them round. Clean paint, the common case, pays only the first tap. The field has no mipmaps, so the taps
  // inside the branch take level 0 explicitly: no derivatives in divergent flow.
  vec4 ocFieldAt(vec2 uv) {
    vec4 m = textureLod(uOcField, uv, 0.0);
    if (m.r + m.g < 0.002) return m;
    vec2 size = vec2(textureSize(uOcField, 0)), st = uv * size - 0.5, i = floor(st), f = st - i;
    vec2 f2 = f * f, f3 = f2 * f;
    vec2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0, w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
    vec2 w2 = (1.0 + 3.0 * f + 3.0 * f2 - 3.0 * f3) / 6.0, w3 = f3 / 6.0;
    vec2 g0 = w0 + w1, g1 = w2 + w3;
    vec2 h0 = (i - 0.5 + w1 / g0) / size, h1 = (i + 1.5 + w3 / g1) / size;
    return g0.y * (g0.x * textureLod(uOcField, h0, 0.0) + g1.x * textureLod(uOcField, vec2(h1.x, h0.y), 0.0))
      + g1.y * (g0.x * textureLod(uOcField, vec2(h0.x, h1.y), 0.0) + g1.x * textureLod(uOcField, h1, 0.0));
  }
  float ocNoise(vec2 x, uint salt) {
    vec2 i = floor(x), f = x - i;
    f = f * f * (3.0 - 2.0 * f);
    uvec2 k = uvec2(ivec2(i) + 32768);
    float n00 = ocUnit(ocHash(uvec3(k, salt)).x), n10 = ocUnit(ocHash(uvec3(k + uvec2(1u, 0u), salt)).x);
    float n01 = ocUnit(ocHash(uvec3(k + uvec2(0u, 1u), salt)).x), n11 = ocUnit(ocHash(uvec3(k + uvec2(1u, 1u), salt)).x);
    return mix(mix(n00, n10, f.x), mix(n01, n11, f.x), f.y);
  }
  // Value noise with its gradient (for the orange peel).
  vec3 ocNoiseGrad(vec2 x, uint salt) {
    vec2 i = floor(x), f = x - i;
    vec2 u = f * f * (3.0 - 2.0 * f), du = 6.0 * f * (1.0 - f);
    uvec2 k = uvec2(ivec2(i) + 32768);
    float a = ocUnit(ocHash(uvec3(k, salt)).x), b = ocUnit(ocHash(uvec3(k + uvec2(1u, 0u), salt)).x);
    float c = ocUnit(ocHash(uvec3(k + uvec2(0u, 1u), salt)).x), d = ocUnit(ocHash(uvec3(k + uvec2(1u, 1u), salt)).x);
    return vec3(a + (b - a) * u.x + (c - a) * u.y + (a - b - c + d) * u.x * u.y,
      du * vec2(b - a + (a - b - c + d) * u.y, c - a + (a - b - c + d) * u.x));
  }
  // One family of parallel lines along dir (vehicle-damage scratch-gpu.js, unchanged): spacing between line cells, segLen the mean
  // length of a line's unbroken runs, presence the share of cells that hold a line, width the line width as a share of the spacing.
  float ocLines(vec2 p, vec2 dir, vec2 dpx, vec2 dpy, float spacing, float segLen, float presence, float width, uint salt,
      out float depth, out float across, out float halo, out float crisp) {
    vec2 perp = vec2(-dir.y, dir.x);
    float t = dot(p, perp), s = dot(p, dir);
    float fw = abs(dot(dpx, perp)) + abs(dot(dpy, perp)) + 1e-6;
    float cell = floor(t / spacing);
    uint c = uint(int(cell));
    uvec3 a = ocHash(uvec3(c, salt, 17u));
    uvec3 b = ocHash(uvec3(c, salt, 29u));
    depth = ocUnit(b.x);
    float len = segLen * (0.45 + ocUnit(b.y) * 1.1);
    float runs = (s + ocUnit(b.z) * len) / len;
    float run = floor(runs);
    uvec3 e = ocHash(uvec3(uint(int(run)), c, salt + 101u));
    float u = runs - run, start = ocUnit(e.x) * 0.3, stop = 1.0 - ocUnit(e.y) * 0.3;
    float on = smoothstep(start, start + 0.06, u) * smoothstep(stop, stop - 0.06, u) * step(ocUnit(e.z), 0.82);
    float w = spacing * width * (0.35 + 0.65 * ocUnit(a.z));
    float dist = t - cell * spacing - mix(w, spacing - w, ocUnit(a.y));
    across = clamp(dist / (w * 0.5), -1.0, 1.0);
    float live = step(ocUnit(a.x), presence) * on;
    float line = clamp((w * 0.5 + fw * 0.5 - abs(dist)) / fw, 0.0, 1.0) * min(1.0, w / fw) * live;
    float wide = clamp((w * 1.7 + fw * 0.5 - abs(dist)) / fw, 0.0, 1.0) * min(1.0, w * 3.4 / fw) * live;
    float far = smoothstep(0.35, 1.4, fw / spacing);
    float mean = presence * 0.5 * width * 0.68;
    crisp = smoothstep(1.5, 4.0, w / fw) * (1.0 - far);
    halo = mix(wide, mean * 3.4, far);
    return mix(line, mean, far);
  }
  // The two line families of one direction bin: fine clear-coat lines (some through to primer), then deep gouges (bare metal, a
  // primer rim and a dark edge). One loop body (see ocLoops).
  void ocBin(vec2 p, vec2 dpx, vec2 dpy, float bin, float weight, float scuff, float gouge, float coherence) {
    float angle = bin * 0.2617994;
    vec2 dir = vec2(cos(angle), sin(angle)), perp = vec2(-dir.y, dir.x);
    uint salt = uint(int(bin) + 64);
    int families = ocLoops(2);
    for (int family = 0; family < families; family++) {
      bool fine = family == 0;
      float depth, across, halo, crisp;
      float line = weight * ocLines(p, dir, dpx, dpy, fine ? 0.004 : 0.014,
        fine ? mix(0.035, 0.45, coherence) : mix(0.03, 0.3, coherence), fine ? smoothstep(0.02, 0.9, scuff) : gouge * 0.75,
        fine ? 0.42 : 0.36, fine ? salt : salt + 7u, depth, across, halo, crisp);
      if (fine) {
        float primer = step(1.0 - scuff * 0.35, depth);
        ocCoat = max(ocCoat, line * (1.0 - primer));
        ocPrimer = max(ocPrimer, line * primer * 0.85);
        ocTilt += perp * across * line * crisp * 0.35;
      } else {
        float core = mix(1.0 - smoothstep(0.3, 0.75, abs(across)), 0.4, 1.0 - crisp) * step(0.35, depth);
        ocMetal = max(ocMetal, line * core);
        ocPrimer = max(ocPrimer, line * (1.0 - core));
        ocDark = max(ocDark, weight * halo * min(1.0, gouge * 1.5));
        ocTilt += perp * across * line * crisp * 0.9;
      }
    }
  }
  // The pressure and streak noise of a scuff along one direction bin (x press, y streak). Like the lines it runs along the bin's
  // fixed direction, never the field's own angle: ocP is metres from the UV1 origin, so a 0.01 rad wobble of the angle (an 8-bit
  // field near a stroke's edge) would slide t by centimetres, many periods of this noise, and draw contour rings round the scuff.
  vec2 ocStreaks(float bin, float coherence) {
    float angle = bin * 0.2617994;
    vec2 dir = vec2(cos(angle), sin(angle)), perp = vec2(-dir.y, dir.x);
    float s = dot(ocP, dir), t = dot(ocP, perp);
    float fw = length(vec2(dot(ocDpx, perp), dot(ocDpy, perp))) + 1e-6;
    // Press, streak and (detail) a finer streak: three octaves of one noise, as one loop body (see ocLoops).
    vec3 octave = vec3(0.5);
    int octaves = ocLoops(uOcWear.y > 0.5 ? 3 : 2);
    for (int k = 0; k < octaves; k++) {
      vec3 freq = k == 0 ? vec3(4.0, 0.9, 16.0) : k == 1 ? vec3(14.0, 3.0, 70.0) : vec3(30.0, 6.0, 300.0);
      float value = ocNoise(vec2(s * mix(freq.x, freq.y, coherence), t * freq.z), k == 0 ? 9u : k == 1 ? 3u : 5u);
      if (k == 0) octave.x = value; else if (k == 1) octave.y = value; else octave.z = value;
    }
    float press = mix(smoothstep(0.2, 0.8, octave.x), 0.5, smoothstep(0.02, 0.06, fw));
    float streak = mix(octave.y, 0.5, smoothstep(0.004, 0.02, fw));
    if (uOcWear.y > 0.5) streak = streak * 0.6 + 0.4 * mix(octave.z, 0.5, smoothstep(0.001, 0.005, fw));
    return vec2(press, streak);
  }
  // The wear field at this pixel, as line coverages (ocCoat fine clear-coat lines, ocPrimer, ocMetal, ocDark edges, ocHaze).
  void ocWear(vec4 m) {
    float scuff = m.r, gouge = m.g;
    if (uOcWear.x < 0.5 || ocHasUv < 0.5 || scuff + gouge < 0.004) return;
    vec2 field = m.ba * 2.0 - 1.0;
    float coherence = clamp(length(field), 0.0, 1.0);
    float angle = coherence > 0.02 ? 0.5 * atan(field.y, field.x) : 0.0;
    float bins = angle / 0.2617994, low = floor(bins);
    float blend = smoothstep(0.3, 0.7, bins - low);
    if (uOcWear.y < 0.5) blend = step(0.5, blend);
    // The two bins as loop bodies (see ocLoops); a bin whose weight is ~0 is skipped, as before.
    int pair = ocLoops(2);
    vec2 noise = vec2(0.0);
    for (int k = 0; k < pair; k++) {
      float weight = k == 0 ? 1.0 - blend : blend;
      if (weight > 0.001) noise += ocStreaks(low + float(k), coherence) * weight;
    }
    scuff *= mix(0.4, 1.0, noise.x);
    for (int k = 0; k < pair; k++) {
      float weight = k == 0 ? 1.0 - blend : blend;
      if (weight > 0.001) ocBin(ocP, ocDpx, ocDpy, low + float(k), weight, scuff, gouge, coherence);
    }
    ocHaze = scuff * smoothstep(0.15, 0.85, noise.y + scuff * 0.25);
  }
  // A view-space tangent frame of UV1 in metres (the cotangent frame of three's perturbNormal2Arb).
  void ocFrame(vec3 n, out vec3 T, out vec3 B) {
    vec3 q0 = dFdx(-vViewPosition), q1 = dFdy(-vViewPosition);
    vec3 q1perp = cross(q1, n), q0perp = cross(n, q0);
    T = q1perp * ocDpx.x + q0perp * ocDpy.x;
    B = q1perp * ocDpx.y + q0perp * ocDpy.y;
    float det = max(dot(T, T), dot(B, B));
    float scale = det == 0.0 ? 0.0 : inversesqrt(det);
    T *= scale; B *= scale;
  }
  // The analytic sky a reflection sees when the scene has no environment map. From the zenith down: the sky, brightest towards
  // the horizon; a skyline of buildings and trees, darker than the sky, up to "edge" (d.y); then the dark band of far ground and
  // the near ground towards the nadir, all blurred by roughness. The sharp edge where the sky meets the skyline is the highlight
  // line a clear coat draws across a curved panel and what makes chrome read as chrome; a side panel mirrors the skyline, so it
  // keeps a deep colour instead of mirroring a bright horizon all over (a milky veil). World-space direction.
  // "city" 0 is an open skyline (low and fairly bright, ~9 degrees): what the flakes and chrome see. "city" 1 is a street of
  // buildings up to ~25 degrees, in shade: what the clear coat sees (see SKY below).
  vec3 ocSky(vec3 d, float roughness, float edge, float city) {
    float w = 0.015 + roughness * 0.9;
    vec3 sky = mix(uOcSkyHorizon, uOcSkyZenith.rgb, smoothstep(edge, edge + 0.44 + roughness, d.y));
    vec3 skyline = mix(mix(uOcSkyGround, uOcSkyHorizon, 0.35) * 0.75, mix(uOcSkyGround, uOcSkyHorizon, 0.15) * 0.5, city);
    vec3 above = mix(skyline, sky, smoothstep(edge - w, edge + w, d.y));
    float down = -d.y;
    vec3 band = uOcSkyGround * 0.45;
    vec3 below = mix(mix(skyline, band, smoothstep(0.0, 0.06 + roughness, down)), uOcSkyGround,
      smoothstep(0.12, 0.5 + roughness, down));
    return mix(below, above, smoothstep(-w, w, d.y));
  }`;

// After the base colour (map and vertex colours): livery, wear lines, dirt and mud.
const COLOR = `
  #include <color_fragment>
  ocCoat = 0.0; ocPrimer = 0.0; ocMetal = 0.0; ocDark = 0.0; ocHaze = 0.0; ocTilt = vec2(0.0);
  ocP = vOcUv1 * uOcModel.x;
  ocDpx = dFdx(ocP); ocDpy = dFdy(ocP);
  ocHasUv = step(1e-12, dot(ocDpx, ocDpx) + dot(ocDpy, ocDpy)) * step(1e-6, uOcModel.x);
  vec4 ocField = ocFieldAt(vOcUv1);
  vec4 ocLivery = texture2D(uOcLivery, vOcUv1);
  vec4 ocGrime = texture2D(uOcGrime, vOcUv1);
  {
    diffuseColor.rgb = mix(diffuseColor.rgb, ocLivery.rgb, ocLivery.a * uOcFinish.w * ocHasUv);
    ocWear(ocField);
    vec3 ocBase = diffuseColor.rgb;
    float ocLum = dot(ocBase, vec3(0.2126, 0.7152, 0.0722));
    if (uOcWear.z < 0.5) {
      // Paint: scuffed clear coat scatters (a matte, paler, greyer version of the colour); fine lines paler still; primer; bare metal.
      vec3 ocScuffed = mix(ocBase, vec3(ocLum) * 1.1 + 0.1, 0.75);
      ocBase = mix(ocBase, ocScuffed, clamp(ocHaze * 0.85, 0.0, 1.0));
      ocBase = mix(ocBase, vec3(ocLum) * 1.2 + 0.2, ocCoat * 0.85);
      ocBase *= 1.0 - ocDark * 0.45;
      ocBase = mix(ocBase, vec3(0.30, 0.295, 0.28), ocPrimer);
      ocBase = mix(ocBase, vec3(0.46, 0.46, 0.48), ocMetal);
    } else {
      // Plastic: scratches stress-whiten the polymer; deep gouges are pale and rough, never metal.
      ocBase = mix(ocBase, ocBase * 0.6 + vec3(0.28), clamp(ocHaze * 0.7 + ocCoat * 0.8, 0.0, 1.0));
      ocBase = mix(ocBase, ocBase * 0.4 + vec3(0.36), clamp(ocPrimer + ocMetal, 0.0, 1.0));
      ocBase *= 1.0 - ocDark * 0.3;
    }
    // Dirt (dry road film) and mud from the model's affinity map, or from the surface's facing where there is none.
    vec3 ocWorldN = normalize((vec4(normalize(vNormal), 0.0) * viewMatrix).xyz);
    float ocUseMap = uOcModel.y * ocHasUv;
    ocAO = mix(1.0, ocGrime.r, ocUseMap);
    // Without the bake only the facing is known: undersides and lower slopes take film and mud, open sides a light dulling.
    float ocDirtAff = mix(0.35 - 0.25 * ocWorldN.y, ocGrime.g, ocUseMap);
    float ocMudAff = mix(0.4 * smoothstep(0.1, -0.7, ocWorldN.y), ocGrime.b, ocUseMap);
    float ocBreak = 0.5, ocSplat = 0.5;
    if (uOcDirt.z > 0.5 && ocHasUv > 0.5 && uOcDirt.x + uOcDirt.y > 0.001) {
      // Rotated octaves and a domain warp: value noise on its own grid thresholds into square blocks.
      // As loop bodies (see ocLoops): the two warp noises, then the breakup's three octaves and the splats' two.
      vec2 ocQ = mat2(0.8, -0.6, 0.6, 0.8) * ocP, ocR = mat2(0.5, 0.866, -0.866, 0.5) * ocP;
      vec2 ocWarp = vec2(0.0);
      int ocWarps = ocLoops(2), ocOctaves = ocLoops(5);
      for (int k = 0; k < ocWarps; k++) {
        float ocV = ocNoise((k == 0 ? ocQ : ocR) * 2.3, k == 0 ? 61u : 67u) - 0.5;
        if (k == 0) ocWarp.x = ocV; else ocWarp.y = ocV;
      }
      ocBreak = 0.0; ocSplat = 0.0;
      for (int k = 0; k < ocOctaves; k++) {
        // (point, warp, salt, weight): Q*4 + w*1.6, R*13 + w*3, Q.yx*37 (the breakup); R*9 + w*2.5, Q*29 + w*6 (the splats).
        vec2 ocAt = k == 0 ? ocQ * 4.0 : k == 1 ? ocR * 13.0 : k == 2 ? ocQ.yx * 37.0 : k == 3 ? ocR * 9.0 : ocQ * 29.0;
        float ocW = k == 0 ? 1.6 : k == 1 ? 3.0 : k == 2 ? 0.0 : k == 3 ? 2.5 : 6.0;
        float ocV = ocNoise(ocAt + ocWarp * ocW, k == 0 ? 41u : k == 1 ? 43u : k == 2 ? 59u : k == 3 ? 47u : 53u)
          * (k == 0 ? 0.55 : k == 1 ? 0.3 : k == 2 ? 0.15 : k == 3 ? 0.55 : 0.45);
        if (k < 3) ocBreak += ocV; else ocSplat += ocV;
      }
    }
    // Road film grows with the affinity (crevices, low panels, the tail); the breakup scales it rather than adding to it, so clean
    // upper panels stay clean instead of collecting blotches.
    ocDirtAmt = smoothstep(0.15, 0.55, uOcDirt.x * ocDirtAff * (0.7 + 0.6 * ocBreak));
    ocMudAmt = smoothstep(0.35, 0.75, uOcDirt.y * ocMudAff * 1.6 + (ocSplat - 0.5) * 0.8);
    ocBase = mix(ocBase, vec3(0.19, 0.17, 0.14), ocDirtAmt * 0.75);
    ocBase = mix(ocBase, vec3(0.075, 0.048, 0.027), ocMudAmt);
    diffuseColor.rgb = ocBase;
  }`;
const ROUGHNESS = `
  #include <roughnessmap_fragment>
  roughnessFactor = mix(roughnessFactor, uOcWear.z < 0.5 ? 0.6 : 0.75, max(ocHaze * 0.7, ocCoat));
  roughnessFactor = mix(roughnessFactor, 0.85, ocPrimer);
  roughnessFactor = mix(roughnessFactor, uOcWear.z < 0.5 ? 0.18 : 0.8, ocMetal);
  roughnessFactor = mix(roughnessFactor, 0.78, ocDirtAmt);
  roughnessFactor = mix(roughnessFactor, 0.9, ocMudAmt);
  // Metallic flakes: one random facet per flake cell (UV1 metres), its tilt resolved only while a pixel spans few flakes.
  ocFlakeOn = 0.0; ocFlakeTilt = vec3(0.0);
  if (uOcFinish.x > 0.001 && ocHasUv > 0.5) {
    float ocSize = 0.0014 * max(0.25, uOcFinish.y);
    float ocFw = max(length(ocDpx), length(ocDpy));
    float ocVis = 1.0 - smoothstep(0.35 * ocSize, 1.4 * ocSize, ocFw);
    if (ocVis > 0.0) {
      uvec3 ocH = ocHash(uvec3(uvec2(ivec2(floor(ocP / ocSize)) + 32768), 71u));
      float ocPresent = step(ocUnit(ocH.z), 0.45);
      ocFlakeTilt = vec3(ocUnit(ocH.x) * 2.0 - 1.0, ocUnit(ocH.y) * 2.0 - 1.0, 0.0) * ocPresent * ocVis * uOcFinish.x;
      ocFlakeOn = ocPresent * ocVis * (1.0 - max(ocDirtAmt, ocMudAmt)) * (1.0 - max(ocCoat, ocPrimer));
    }
  }`;
const METALNESS = `
  #include <metalnessmap_fragment>
  metalnessFactor = mix(metalnessFactor, 0.0, max(max(ocPrimer, ocCoat * 0.5), max(ocDirtAmt, ocMudAmt)));
  metalnessFactor = mix(metalnessFactor, 1.0, ocMetal * (1.0 - uOcWear.z));`;
// Scratch grooves and flakes tilt the base layer's normal (UV1 frame); orange peel ripples the clear coat's.
const NORMAL = `
  #include <normal_fragment_maps>
  vec3 ocT = vec3(0.0), ocB = vec3(0.0);
  if (ocHasUv > 0.5 && (dot(ocTilt, ocTilt) > 1e-6 || ocFlakeOn > 0.0 || uOcFinish.z > 0.0)) ocFrame(normal, ocT, ocB);
  if (uOcWear.y > 0.5 && dot(ocTilt, ocTilt) > 1e-6) normal = normalize(normal + ocT * ocTilt.x + ocB * ocTilt.y);
  // A flake is its own tiny mirror: its facet only adds glints of the direct lights (RE_Direct below), the shading normal stays
  // smooth, so the paint does not turn to grain in diffuse light.
  ocFlakeN = ocFlakeOn > 0.0 ? normalize(normal + (ocT * ocFlakeTilt.x + ocB * ocFlakeTilt.y) * 0.26) : normal;`;
// Flake glints: each direct light (shadowed already) reflects in the flakes whose facet sits within ~3 degrees of its half vector.
const GLINT = `
  #include <lights_physical_pars_fragment>
  void RE_Direct_Oc( const in IncidentLight directLight, const in vec3 geometryPosition, const in vec3 geometryNormal,
      const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in PhysicalMaterial material,
      inout ReflectedLight reflectedLight ) {
    RE_Direct_Physical( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
    if ( ocFlakeOn > 0.0 ) {
      vec3 ocH = normalize( directLight.direction + geometryViewDir );
      float ocG = smoothstep( 0.9978, 0.9996, dot( ocFlakeN, ocH ) ) * ocFlakeOn * uOcFinish.x;
      reflectedLight.directSpecular += directLight.color * ( ocG * 5.0 * saturate( dot( geometryNormal, directLight.direction ) ) );
    }
  }
  #undef RE_Direct
  #define RE_Direct RE_Direct_Oc`;
const CLEARCOAT_NORMAL = `
  #include <clearcoat_normal_fragment_maps>
  #ifdef USE_CLEARCOAT
    if (uOcFinish.z > 0.0 && ocHasUv > 0.5) {
      // Long-wave peel (wave-scan "long wave", several mm) with a slope of a few tenths of a degree: a slight waviness in the
      // horizon's reflection, never a grain on the panel (0.012 rad at 4.5 mm read as hammered paint in the HIGH close-up).
      float ocWave = 0.0075;
      float ocFwP = max(length(ocDpx), length(ocDpy));
      float ocVisP = 1.0 - smoothstep(0.08 * ocWave, 0.6 * ocWave, ocFwP);
      if (ocVisP > 0.0) {
        // Two octaves as one loop body (see ocLoops).
        vec2 ocG = vec2(0.0);
        int ocOctaves = ocLoops(2);
        for (int k = 0; k < ocOctaves; k++)
          ocG += (k == 0 ? 1.0 : 0.3) * ocNoiseGrad(ocP / (k == 0 ? ocWave : ocWave * 0.5), k == 0 ? 83u : 89u).yz;
        clearcoatNormal = normalize(clearcoatNormal - (ocT * ocG.x + ocB * ocG.y) * 0.0045 * uOcFinish.z * ocVisP);
      }
    }
  #endif`;
// Worn and dirty clear coat stops reflecting; a scuffed or grimy surface loses the coat's gloss entirely.
const LIGHTS = `
  #include <lights_physical_fragment>
  #ifdef USE_CLEARCOAT
    material.clearcoat *= 1.0 - clamp(ocHaze * 0.6 + ocCoat + ocPrimer + ocMetal + ocDirtAmt * 0.8 + ocMudAmt, 0.0, 1.0);
  #endif`;
// The flakes and chrome mirror the open sky. The clear coat mirrors the street (the skyline up to ~25 degrees, in shade) and only
// 0.3 of the sky. A bright fill sky has no detail, so mirroring all of it at the clear coat's Fresnel lays a grey veil over the
// whole body (a deep blue read as dusty pale blue, a solid red as pink). This keeps the base deep and the sharp skyline line.
const SKY = `
  #include <lights_fragment_maps>
  #if !defined( USE_ENVMAP ) && defined( RE_IndirectSpecular )
    if (uOcSkyZenith.w > 0.0) {
      vec3 ocR = normalize((vec4(reflect(-geometryViewDir, geometryNormal), 0.0) * viewMatrix).xyz);
      radiance += ocSky(ocR, material.roughness, 0.16, 0.0) * uOcSkyZenith.w;
      #ifdef USE_CLEARCOAT
        vec3 ocRc = normalize((vec4(reflect(-geometryViewDir, geometryClearcoatNormal), 0.0) * viewMatrix).xyz);
        clearcoatRadiance += ocSky(ocRc, material.clearcoatRoughness, 0.42, 1.0) * (uOcSkyZenith.w * 0.3);
      #endif
    }
  #endif`;
const OCCLUSION = `
  #include <aomap_fragment>
  {
    float ocOcc = ocAO;
    reflectedLight.indirectDiffuse *= ocOcc;
    float ocDotNV = saturate(dot(geometryNormal, geometryViewDir));
    // Without the baked AO (MINIMAL, or before the bake lands) nothing tells a door shut-line's inner face from open paint, and
    // seen edge-on it mirrors the bright horizon as a white seam. Faces that steep are almost always inside a gap, so the sky fill
    // fades there; with the bake, its AO does this job.
    float ocGraze = mix(0.2 + 0.8 * smoothstep(0.03, 0.3, ocDotNV), 1.0, uOcModel.y * ocHasUv);
    float ocSpecOcc = computeSpecularOcclusion(ocDotNV, ocOcc, material.roughness) * ocGraze;
    reflectedLight.indirectSpecular *= ocSpecOcc;
    #ifdef USE_CLEARCOAT
      clearcoatSpecularIndirect *= computeSpecularOcclusion(ocDotNV, ocOcc, material.clearcoatRoughness) * ocGraze;
    #endif
  }`;

const HOOKS = [
  ['#include <color_fragment>', COLOR],
  ['#include <roughnessmap_fragment>', ROUGHNESS],
  ['#include <metalnessmap_fragment>', METALNESS],
  ['#include <normal_fragment_maps>', NORMAL],
  ['#include <clearcoat_normal_fragment_maps>', CLEARCOAT_NORMAL],
  ['#include <lights_physical_fragment>', LIGHTS],
  ['#include <lights_fragment_maps>', SKY],
  ['#include <aomap_fragment>', OCCLUSION],
  ['#include <lights_physical_pars_fragment>', GLINT],
];

// Patch a compiled shader's source. Throws if three's chunks moved (a three upgrade), rather than drawing a silently unpatched car.
export function patchPaintShader(shader, uniforms) {
  Object.assign(shader.uniforms, uniforms);
  let fragment = shader.fragmentShader;
  for (const [hook, replacement] of HOOKS) {
    if (!fragment.includes(hook)) throw new Error(`vehicle-materials: shader hook ${hook} is missing`);
    fragment = fragment.replace(hook, replacement);
  }
  shader.fragmentShader = fragment.replace('#include <common>', `#include <common>\n${FRAGMENT_DECLARE}`);
  shader.vertexShader = shader.vertexShader
    .replace('#include <common>', `#include <common>\n${VERTEX_DECLARE}`)
    .replace('#include <begin_vertex>', `#include <begin_vertex>\n${VERTEX_BODY}`);
}

// ---- uniforms and install -------------------------------------------------------------------------------------------------------
// System-wide uniforms every patched material shares (one object each, so setting the sky once updates every car) and the 1x1
// blank textures a material starts with.
export function createPaintShared(THREE) {
  const pixel = (bytes, colorSpace) => {
    const texture = new THREE.DataTexture(new Uint8Array(bytes), 1, 1, THREE.RGBAFormat, THREE.UnsignedByteType);
    texture.colorSpace = colorSpace;
    texture.needsUpdate = true;
    return texture;
  };
  const shared = {
    blankField: pixel([0, 0, 128, 128], THREE.NoColorSpace),
    blankGrime: pixel([255, 110, 40, 255], THREE.NoColorSpace),
    blankLivery: pixel([0, 0, 0, 0], THREE.SRGBColorSpace),
    uOcSkyZenith: { value: new THREE.Vector4(0, 0, 0, 0) },
    uOcSkyHorizon: { value: new THREE.Vector3() },
    uOcSkyGround: { value: new THREE.Vector3() },
    // Sky radiance (linear). `fill` 0 turns the fallback off; it is ignored where a scene has an environment map.
    setSky({ zenith = [0.35, 0.45, 0.62], horizon = [0.75, 0.78, 0.8], ground = [0.12, 0.11, 0.1], fill = 1 } = {}) {
      shared.uOcSkyZenith.value.set(zenith[0], zenith[1], zenith[2], fill);
      shared.uOcSkyHorizon.value.fromArray(horizon);
      shared.uOcSkyGround.value.fromArray(ground);
    },
    // The sky from a HemisphereLight: three's hemisphere irradiance is colour x intensity, so the radiance is that over pi.
    // A hemisphere's ground colour is bounce light, tinted to warm the shading. What a mirror sees down there is mostly grey road,
    // so the reflected ground keeps only `groundTint` of that hue (chrome read as tan paint with the full tint).
    setSkyFromHemisphere(light, { fill = 1, horizonLift = 1.25, groundTint = 0.3 } = {}) {
      const k = light.intensity / Math.PI;
      const sky = [light.color.r * k, light.color.g * k, light.color.b * k];
      const { r, g, b } = light.groundColor;
      const grey = 0.2126 * r + 0.7152 * g + 0.0722 * b;
      const ground = [r, g, b].map(value => (grey + (value - grey) * groundTint) * k);
      shared.setSky({ zenith: sky, ground, horizon: sky.map((value, i) => (value * 0.7 + ground[i] * 0.3) * horizonLift), fill });
    },
    dispose() { shared.blankField.dispose(); shared.blankGrime.dispose(); shared.blankLivery.dispose(); },
  };
  shared.setSky();
  return shared;
}

// A material's own uniforms. The model-level ones (the grime map and uOcModel) are shared by reference with the material a copy was
// made from, so a bake that lands later reaches every car of the model; the car-level ones are copied.
function paintUniforms(THREE, shared, kind, from) {
  return {
    uOcModel: from?.uOcModel ?? { value: new THREE.Vector4(0, 0, 0, 0) },
    uOcGrime: from?.uOcGrime ?? { value: shared.blankGrime },
    uOcField: { value: from?.uOcField.value ?? shared.blankField },
    uOcLivery: { value: from?.uOcLivery.value ?? shared.blankLivery },
    uOcWear: { value: from ? from.uOcWear.value.clone() : new THREE.Vector4(0, 1, kind, 0) },
    uOcFinish: { value: from ? from.uOcFinish.value.clone() : new THREE.Vector4(0, 1, 0, 0) },
    uOcDirt: { value: from ? from.uOcDirt.value.clone() : new THREE.Vector4(0, 0, 1, 0) },
    uOcSkyZenith: shared.uOcSkyZenith,
    uOcSkyHorizon: shared.uOcSkyHorizon,
    uOcSkyGround: shared.uOcSkyGround,
  };
}

const installed = new WeakMap(); // material -> { uniforms, kind, followers, car }
export const paintUniformsOf = material => installed.get(material)?.uniforms ?? null;
export const isPaintPatched = material => installed.has(material);

// Install the patch on a material (a source material at load, before any car is cloned from it). The material's earlier
// onBeforeCompile and program key are kept and chained; its clone() re-installs the patch with copied uniforms, so every per-car
// copy (the vehicle binding's paint clone, the damage layer's crack clone) keeps the shared program.
export function installPaint(material, { THREE, shared, kind = PAINT_KINDS.paint, from } = {}) {
  if (installed.has(material)) return installed.get(material).uniforms;
  const uniforms = paintUniforms(THREE, shared, kind, from);
  const entry = { uniforms, kind, followers: new Set(), car: false };
  installed.set(material, entry);
  const compile = material.onBeforeCompile, key = material.customProgramCacheKey;
  const ownKey = Object.hasOwn(material, 'customProgramCacheKey');
  material.onBeforeCompile = function (shader, renderer) {
    compile?.call(this, shader, renderer);
    patchPaintShader(shader, uniforms);
  };
  material.customProgramCacheKey = function () { return `${ownKey ? key.call(this) : ''}|${PAINT_PROGRAM_KEY}`; };
  const cloneBefore = Object.hasOwn(material, 'clone') ? material.clone : null;
  material.clone = function () {
    const copy = cloneBefore ? cloneBefore.call(this) : Object.getPrototypeOf(this).clone.call(this);
    // A copy made by an earlier patch's clone already carries that patch; a plain copy carries none (Material.copy drops hooks).
    if (!cloneBefore) { copy.onBeforeCompile = compile ?? copy.onBeforeCompile; if (ownKey) copy.customProgramCacheKey = key; }
    installPaint(copy, { THREE, shared, kind, from: uniforms });
    // Copies follow this material's model-level state (fleet grime, tier, model livery) until a car skin claims them.
    entry.followers.add(copy);
    copy.addEventListener('dispose', () => entry.followers.delete(copy));
    return copy;
  };
  material.needsUpdate = true;
  return uniforms;
}

// ---- finishes -------------------------------------------------------------------------------------------------------------------
// Apply a resolved finish (finishes.js resolveFinish) to a patched physical material. Crossing clearcoat 0 <-> >0 or iridescence
// 0 <-> >0 switches between the three prewarmed programs (MeshPhysicalMaterial bumps its version itself); nothing else compiles.
export function applyFinish(material, finish, { THREE, tier } = {}) {
  const uniforms = paintUniformsOf(material);
  if (finish.color && material.color) material.color.setRGB(finish.color[0], finish.color[1], finish.color[2], THREE.SRGBColorSpace);
  material.roughness = finish.roughness;
  material.metalness = finish.metalness;
  if (material.isMeshPhysicalMaterial) {
    material.clearcoat = finish.clearcoat;
    material.clearcoatRoughness = finish.clearcoatRoughness;
    material.iridescence = finish.program === 'pearl' ? Math.max(0.05, finish.pearl) : 0;
    material.iridescenceIOR = finish.iridescenceIOR;
    material.iridescenceThicknessRange = [...finish.iridescenceThickness];
  }
  if (uniforms) {
    // The finish's own flake and peel ride in userData (Material.copy keeps it), so a tier change can rescale them.
    material.userData.ocFinish = { flake: finish.flake, peel: finish.peel };
    retierFinish(material, tier);
    uniforms.uOcFinish.value.y = finish.flakeScale || 1;
    uniforms.uOcFinish.value.w = Math.max(uniforms.uOcFinish.value.w, finish.wrap);
  }
  return material;
}

// A car's own copy: model-level updates stop reaching it (its skin writes the car's grime, tier and livery itself).
export function markCarMaterial(material) {
  const entry = installed.get(material);
  if (entry) entry.car = true;
}

// Push a source material's model-level state (dirt and mud, the finish's flake, peel and wrap, the model livery) to every copy made
// from it that no car has claimed: the instanced batch and pivot materials the vehicle renderer clones for pristine cars, and the
// per-car tint copies. Uniform writes only.
export function syncFollowers(material) {
  const entry = installed.get(material);
  if (!entry) return;
  for (const copy of entry.followers) {
    const own = installed.get(copy);
    if (!own || own.car) continue;
    own.uniforms.uOcDirt.value.copy(entry.uniforms.uOcDirt.value);
    own.uniforms.uOcFinish.value.copy(entry.uniforms.uOcFinish.value);
    own.uniforms.uOcLivery.value = entry.uniforms.uOcLivery.value;
    if (material.userData.ocFinish) copy.userData.ocFinish = { ...material.userData.ocFinish };
    syncFollowers(copy);
  }
}

// Scale a finished material's flake and orange peel to a quality tier (uniforms only).
export function retierFinish(material, tier) {
  const uniforms = paintUniformsOf(material);
  const raw = material.userData?.ocFinish;
  if (!uniforms || !raw) return;
  uniforms.uOcFinish.value.x = raw.flake * (tier?.flake ?? 1);
  uniforms.uOcFinish.value.z = raw.peel * (tier?.peel ?? 1);
}
