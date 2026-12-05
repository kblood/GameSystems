// Car reflections: image-based specular light for car materials only. A small procedural surround (the sky, a skyline of facades at
// the horizon, the street below) is drawn into a cube and prefiltered (PMREM), and becomes the envMap of a car's paint, glass, metal
// and trim. Without it a car has no reflected light at all: clear coat shows only the sun's pinpoint, chrome and machined rims render
// near black, metallic paint goes flat and glass is a dark hole. The world keeps its own light: specularOnlyEnvironment() drops the
// environment's diffuse term (the hemisphere light already lights the car), so the surround adds only reflections.
//
// One fixed-size texture updated in place when the light changes, so a car material compiles once with it and never again. The
// surround is distant (no parallax): a world-fixed horizon that slides over the body as the car turns. Takes THREE as a parameter.

// Cabin and hidden surfaces keep the hemisphere only: the sky does not reflect inside the car.
export const REFLECTION_SKIP = /leather|carpet|fabric|seat|interior|cabin|dash|display|gauge|cavity|headliner|cargo|engine|reservoir|underbody|__/i;

const VERTEX = `
varying vec3 vDir;
void main() {
  vDir = position;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}`;

const FRAGMENT = `
varying vec3 vDir;
uniform vec3 uSky;          // the sky at the horizon as the player sees it (linear)
uniform vec3 uSkyLight;     // hemisphere irradiance from above (colour x intensity)
uniform vec3 uGroundLight;  // hemisphere irradiance from below
uniform vec3 uSun;          // sun irradiance (colour x intensity)
uniform vec3 uSunDir;       // towards the sun
uniform float uWindows;     // 0 by day, 1 when the city's windows are lit
uniform float uHaze;        // 0 clear, 1 thick fog
const float PI = 3.14159265;
float ocHash(float n) { return fract(sin(n * 78.233 + 12.9898) * 43758.5453); }
// A soft step for the edges in the surround, about a texel wide whatever the cube size.
float edge(float a, float b, float x) { float w = max(fwidth(x), 1e-4); return smoothstep(a - w, a + w, x) * (1.0 - smoothstep(b - w, b + w, x)); }

// One row of blocks around the horizon: cells of 2pi/cells radians of azimuth, each a facade up to its own height (elevation, rad).
// Returns the facade's radiance in rgb and its coverage in a.
vec4 skyline(float az, float el, vec3 d, float cells, float low, float high, float floors, float seed) {
  float u = (az + PI) / (2.0 * PI) * cells;
  float cell = floor(u), x = fract(u);
  float h = mix(low, high, ocHash(cell + seed) * ocHash(cell * 1.7 + seed + 3.1));
  // A gap between some blocks (a cross street) shows the sky behind them.
  float gap = step(0.82, ocHash(cell + seed + 9.0));
  float cover = edge(-1.0, h, el) * (1.0 - gap * edge(0.0, 0.3, x));
  // A facade faces the viewer: lit by the sun when the sun is behind the viewer, by the sky and the street otherwise.
  vec3 facing = -normalize(vec3(d.x, 0.0, d.z) + 1e-5);
  float sun = max(dot(facing, uSunDir), 0.0);
  float albedo = mix(0.32, 0.62, ocHash(cell + seed + 5.0));
  vec3 tint = mix(vec3(1.0, 0.95, 0.86), vec3(0.86, 0.9, 0.95), ocHash(cell + seed + 7.0));
  vec3 wall = albedo * tint * (uSun * sun + 0.5 * uSkyLight + 0.5 * uGroundLight) / PI;
  // Windows: a grid of panes that mirror the sky by day and glow (some of them) at night.
  float columns = floor(mix(3.0, 7.0, ocHash(cell + seed + 11.0)));
  float row = el / (high / floors);
  float pane = edge(0.22, 0.78, fract(x * columns)) * edge(0.3, 0.82, fract(row)) * step(0.6, row);
  float lit = step(0.55, ocHash(floor(x * columns) + floor(row) * 13.0 + cell * 7.0 + seed));
  vec3 glass = mix(uSky * 0.45, uGroundLight * 0.04, 0.4) + uWindows * lit * vec3(1.0, 0.62, 0.3) * 1.4;
  return vec4(mix(wall, glass, pane), cover);
}

void main() {
  vec3 d = normalize(vDir);
  float el = asin(clamp(d.y, -1.0, 1.0));
  float az = atan(d.z, d.x);
  // Sky: the horizon colour the player sees, deeper towards the zenith, a soft glow around the sun (the sun itself is the direct
  // light's highlight and must not be counted twice).
  vec3 color = mix(uSky * 1.04, uSky * vec3(0.62, 0.74, 0.95), smoothstep(0.0, 0.85, d.y));
  float toSun = max(dot(d, uSunDir), 0.0);
  color += uSun * (0.012 * pow(toSun, 6.0) + 0.04 * pow(toSun, 48.0));
  // The street: asphalt lit by the sun and the sky, fading into the haze towards the horizon.
  vec3 street = 0.085 * (uSun * max(uSunDir.y, 0.0) + uSkyLight) / PI;
  vec3 kerb = mix(street * 1.6, uSky * 0.5, 0.35);
  vec3 ground = mix(street, kerb, smoothstep(-0.35, -0.04, d.y));
  // Two rows of buildings: far (lower, hazier) behind near (taller, darker).
  vec4 far = skyline(az, el, d, 61.0, 0.03, 0.16, 9.0, 41.0);
  vec4 near = skyline(az + 0.3, el, d, 23.0, 0.08, 0.5, 14.0, 7.0);
  vec3 haze = uSky * 0.95;
  far.rgb = mix(far.rgb, haze, 0.55 + 0.4 * uHaze);
  near.rgb = mix(near.rgb, haze, 0.12 + 0.6 * uHaze);
  color = mix(color, far.rgb, far.a * step(0.0, el));
  color = mix(color, near.rgb, near.a * step(0.0, el));
  color = mix(color, ground, 1.0 - smoothstep(-0.012, 0.012, d.y));
  gl_FragColor = vec4(color, 1.0);
}`;

const IBL_IRRADIANCE = 'iblIrradiance += getIBLIrradiance( geometryNormal );';

// Environment maps light specular only, for every material (a game-wide policy, so call it once at start-up, before the first
// compile): the hemisphere light is the diffuse sky, and an env map that also lit diffusely would count the sky twice. A shader-chunk
// change rather than a per-material hook, so clones, instanced batches and other shader hooks all keep it. Returns whether the
// chunk had the line (a newer three.js may word it differently).
export function specularOnlyEnvironment(THREE) {
  const chunk = THREE.ShaderChunk.lights_fragment_maps;
  if (!chunk.includes(IBL_IRRADIANCE)) return chunk.includes('/* specular-only env */');
  THREE.ShaderChunk.lights_fragment_maps = chunk.replace(IBL_IRRADIANCE, '/* specular-only env */');
  return true;
}

export function createCarReflections({ THREE, renderer, size = 128 } = {}) {
  if (!THREE || !renderer) throw new TypeError('createCarReflections needs THREE and a renderer');
  const uniforms = {
    uSky: { value: new THREE.Vector3(0.47, 0.58, 0.61) },
    uSkyLight: { value: new THREE.Vector3(1.6, 1.84, 1.87) },
    uGroundLight: { value: new THREE.Vector3(0.59, 0.44, 0.3) },
    uSun: { value: new THREE.Vector3(2.5, 2.2, 1.7) },
    uSunDir: { value: new THREE.Vector3(-0.5, 0.78, -0.33).normalize() },
    uWindows: { value: 0 },
    uHaze: { value: 0 },
  };
  const scene = new THREE.Scene();
  const dome = new THREE.Mesh(new THREE.BoxGeometry(2, 2, 2), new THREE.ShaderMaterial({ uniforms, vertexShader: VERTEX, fragmentShader: FRAGMENT,
    side: THREE.BackSide, depthTest: false, depthWrite: false }));
  scene.add(dome);
  const cube = new THREE.WebGLCubeRenderTarget(size, { type: THREE.HalfFloatType, generateMipmaps: false, depthBuffer: false });
  const camera = new THREE.CubeCamera(0.1, 10, cube);
  const pmrem = new THREE.PMREMGenerator(renderer);
  let target = null;
  const stats = { updates: 0, ms: 0 };

  function draw() {
    const start = performance.now();
    camera.update(renderer, scene);
    target = pmrem.fromCubemap(cube.texture, target);
    stats.updates++;
    stats.ms += performance.now() - start;
  }
  draw();

  const vec = (vector, value) => Array.isArray(value) ? vector.fromArray(value) : value?.isColor ? vector.set(value.r, value.g, value.b) : vector.copy(value);
  // A car material reflects the surround. Clones (scratch and damage layers, instanced batches) copy the env map with the material.
  function apply(material, intensity = 1) {
    if (!material?.isMeshStandardMaterial) return false;
    material.envMap = target.texture;
    material.envMapIntensity = intensity;
    material.needsUpdate = true;
    return true;
  }

  return {
    get texture() { return target.texture; },
    get stats() { return { ...stats }; },
    uniforms,
    apply,
    // Whether a material should reflect the surround, by its name: everything outside the cabin.
    wants: material => Boolean(material?.isMeshStandardMaterial && !REFLECTION_SKIP.test(material.name ?? '')),
    // New light: `sky` the horizon sky colour (linear), `skyLight` and `groundLight` the hemisphere's irradiance from above and below,
    // `sun` the sun's irradiance and `sunDirection` towards it, `windows` how lit the city's windows are, `haze` the fog. Arrays,
    // Colors or Vector3s. Redraws the surround and its prefiltered levels (well under a millisecond of GPU at 128).
    update({ sky, skyLight, groundLight, sun, sunDirection, windows, haze } = {}) {
      if (sky) vec(uniforms.uSky.value, sky);
      if (skyLight) vec(uniforms.uSkyLight.value, skyLight);
      if (groundLight) vec(uniforms.uGroundLight.value, groundLight);
      if (sun) vec(uniforms.uSun.value, sun);
      if (sunDirection) vec(uniforms.uSunDir.value, sunDirection).normalize();
      if (Number.isFinite(windows)) uniforms.uWindows.value = windows;
      if (Number.isFinite(haze)) uniforms.uHaze.value = haze;
      draw();
    },
    dispose() {
      target?.dispose();
      cube.dispose();
      pmrem.dispose();
      dome.geometry.dispose();
      dome.material.dispose();
    },
  };
}
