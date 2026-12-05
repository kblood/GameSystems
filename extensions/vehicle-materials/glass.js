// Glass v2: three kinds of vehicle glazing, each breaking the way it does on a real car, all drawn by one patch per material whose
// cracks are uniforms (so the first crack on a pane compiles nothing):
//   laminated  windscreens: a PVB interlayer holds the glass, so a hit leaves a crushed white star, radial cracks and, harder, a
//              spider web of rings, and the pane stays in place
//   tempered   side, rear and roof glass: no partial cracks. A hard enough hit crazes the whole pane into small cubes (it can hang
//              in the frame a moment), then it drops out in a burst of instanced cubes (createGlassBursts)
//   acrylic    lamp covers: short crazing round the hit, then a broken lens with a jagged hole
// Cracks are placed in the pane's own frame (the mesh's local position and normal), so they ride on a door that opens.
// Tint (privacy glass) is the material's colour and opacity: `applyTint`, no shader.

export const GLASS_PROGRAM_KEY = 'oc-vm-glass-1';
export const GLASS_KINDS = Object.freeze({ laminated: 0, tempered: 1, acrylic: 2 });
const MAX_CRACKS = 4;
const WINDSCREEN = /windshield|windscreen/i;
// `(?<!back)light`: a rear window is often called the backlight (A8 carkit Glass_Backlight); it is tempered, not a lamp cover.
const LENS = /lens|lamp|(?<!back)light|indicator|beacon/i;

// The kind of a glazing mesh: windscreens are laminated, lamp covers acrylic, the rest tempered.
export function glassKind(mesh, material, root) {
  for (let at = mesh; at; at = at === root ? null : at.parent) if (WINDSCREEN.test(at.name ?? '')) return GLASS_KINDS.laminated;
  if (LENS.test(material?.name ?? '') || LENS.test(mesh.name ?? '')) return GLASS_KINDS.acrylic;
  if (WINDSCREEN.test(material?.name ?? '')) return GLASS_KINDS.laminated;
  return GLASS_KINDS.tempered;
}

const VERTEX_DECLARE = `
  varying vec3 vOcGlassP;
  varying vec3 vOcGlassN;`;
const VERTEX_BODY = `
  vOcGlassP = transformed;
  vOcGlassN = objectNormal;`;
const FRAGMENT_DECLARE = `
  uniform vec4 uOcCrack[${MAX_CRACKS}];     // xyz centre (mesh frame), w radius (m)
  uniform vec4 uOcCrackInfo[${MAX_CRACKS}]; // x seed, y web (0 star .. 1 dense spider web), z rings, w hole (share of the radius)
  uniform vec4 uOcGlass;                    // x kind, y crack count, z crazed (tempered, 0..1), w detail
  varying vec3 vOcGlassP;
  varying vec3 vOcGlassN;
  float ocGlassCrack;
  float ocGH(float a, float b) { return fract(sin(a * 127.1 + b * 311.7) * 43758.5453); }
  float ocGN(float x, float salt) { float i = floor(x), f = x - i; f = f * f * (3.0 - 2.0 * f); return mix(ocGH(i, salt), ocGH(i + 1.0, salt), f); }
  float ocGLine(float d, float w, float fw) { fw = max(fw, 1e-6); return clamp((w * 0.5 + fw * 0.5 - d) / fw, 0.0, 1.0) * min(1.0, w / fw); }
  // The pane's tangent frame from its normal (stable over a flat or gently curved pane).
  void ocGFrame(vec3 n, out vec3 t1, out vec3 t2) {
    t1 = normalize(abs(n.y) < 0.9 ? cross(n, vec3(0.0, 1.0, 0.0)) : cross(n, vec3(1.0, 0.0, 0.0)));
    t2 = cross(n, t1);
  }
  // One spoke family, nearest spokes i0 and i0 + 1, and the web's ring chords between them.
  float ocGStar(vec2 q, float R, vec4 info, float detail, out float hole) {
    float dist = length(q);
    hole = 0.0;
    if (dist > R * 1.05) return 0.0;
    float seed = info.x, web = info.y;
    float k = 7.0 + mod(seed, 7.0);
    float f = (atan(q.y, q.x) / 6.2831853 + 0.5) * k;
    float i0 = floor(f), t = f - i0;
    float fwDist = fwidth(dist);
    float w = mix(0.0016, 0.0026, web);
    float lines = 0.0;
    for (int s = 0; s < 2; s++) {
      float i = mod(i0 + float(s), k);
      float jit = (ocGH(i, seed) - 0.5) * 0.6;
      float wander = (ocGN(dist * 22.0, i + seed * 3.0) - 0.5) * 0.3 * smoothstep(0.0, 0.05, dist);
      float g = f - (i0 + float(s)) - jit * 0.5 - wander;
      float lateral = abs(g) / k * 6.2831853 * dist;
      float len = R * (0.5 + 0.5 * ocGH(i, seed + 3.0));
      float fwLat = fwidth(lateral);
      lines = max(lines, ocGLine(lateral, w, fwLat) * (1.0 - smoothstep(len * 0.8, len, dist)));
      // A faint scatter halo along the line, which is what reads from a few metres away.
      lines = max(lines, 0.3 * ocGLine(lateral, w * 4.0, fwLat) * (1.0 - smoothstep(len * 0.6, len, dist)));
    }
    int rings = int(info.z);
    for (int r = 0; r < 6; r++) {
      if (r >= rings) break;
      float fr = float(r);
      float ia = mod(i0, k), ib = mod(i0 + 1.0, k);
      float ra = R * (fr + 0.7) / (info.z + 0.6) * (0.8 + 0.4 * ocGH(ia, seed + fr * 7.0));
      float rb = R * (fr + 0.7) / (info.z + 0.6) * (0.8 + 0.4 * ocGH(ib, seed + fr * 7.0));
      float present = step(ocGH(ia, seed + fr * 13.0 + 5.0), web * (1.0 - fr / (info.z + 1.0) * 0.5));
      lines = max(lines, ocGLine(abs(dist - mix(ra, rb, t)), w * 0.8, fwDist) * present);
    }
    // The crushed centre: pulverised glass, white and opaque.
    float crush = 1.0 - smoothstep(R * 0.03 + 0.004, R * 0.07 + 0.012, dist);
    if (info.w > 0.0) {
      float jag = info.w * R * (0.8 + 0.4 * ocGN(f * 2.0, seed + 9.0));
      hole = step(dist, jag);
    }
    return max(lines, crush);
  }
  // Tempered glass crazed into ~12 mm cubes: cell edges of a jittered grid (Voronoi F2 - F1), their mean once they blur.
  float ocGDice(vec2 q) {
    vec2 p = q / 0.012, ip = floor(p), fp = p - ip;
    float f1 = 8.0, f2 = 8.0;
    for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
      vec2 o = vec2(float(x), float(y));
      vec2 c = o + vec2(ocGH(ip.x + o.x, ip.y + o.y), ocGH(ip.y + o.y + 17.0, ip.x + o.x)) * 0.8 + 0.1;
      float d = length(c - fp);
      if (d < f1) { f2 = f1; f1 = d; } else if (d < f2) f2 = d;
    }
    float edge = (f2 - f1) * 0.012;
    float fw = fwidth(edge);
    float far = smoothstep(0.0015, 0.006, fw);
    return mix(ocGLine(edge, 0.0012, fw), 0.35, far);
  }
  void ocGlass() {
    ocGlassCrack = 0.0;
    int count = int(uOcGlass.y);
    vec3 n = normalize(vOcGlassN);
    vec3 t1, t2;
    ocGFrame(n, t1, t2);
    float hole = 0.0;
    for (int i = 0; i < ${MAX_CRACKS}; i++) {
      if (i >= count) break;
      vec3 r = vOcGlassP - uOcCrack[i].xyz;
      r -= n * dot(r, n);
      float h;
      ocGlassCrack = max(ocGlassCrack, ocGStar(vec2(dot(r, t1), dot(r, t2)), uOcCrack[i].w, uOcCrackInfo[i], uOcGlass.w, h));
      hole = max(hole, h);
    }
    if (uOcGlass.z > 0.0) ocGlassCrack = max(ocGlassCrack, ocGDice(vec2(dot(vOcGlassP, t1), dot(vOcGlassP, t2))) * uOcGlass.z);
    if (hole > 0.5) discard;
  }`;
const COLOR = `
  #include <color_fragment>
  ocGlass();
  diffuseColor.rgb = mix(diffuseColor.rgb, vec3(0.84, 0.88, 0.9), ocGlassCrack * 0.85);
  diffuseColor.a = mix(diffuseColor.a, 0.96, ocGlassCrack);`;
const ROUGHNESS = `
  #include <roughnessmap_fragment>
  roughnessFactor = mix(roughnessFactor, 0.55, ocGlassCrack);`;
const LIGHTS = `
  #include <lights_physical_fragment>
  #ifdef USE_TRANSMISSION
    material.transmission *= 1.0 - ocGlassCrack;
  #endif`;
const HOOKS = [['#include <color_fragment>', COLOR], ['#include <roughnessmap_fragment>', ROUGHNESS]];

export function patchGlassShader(shader, uniforms) {
  Object.assign(shader.uniforms, uniforms);
  let fragment = shader.fragmentShader;
  for (const [hook, replacement] of HOOKS) {
    if (!fragment.includes(hook)) throw new Error(`vehicle-materials: glass hook ${hook} is missing`);
    fragment = fragment.replace(hook, replacement);
  }
  if (fragment.includes('#include <lights_physical_fragment>')) fragment = fragment.replace('#include <lights_physical_fragment>', LIGHTS);
  shader.fragmentShader = fragment.replace('#include <common>', `#include <common>\n${FRAGMENT_DECLARE}`);
  shader.vertexShader = shader.vertexShader
    .replace('#include <common>', `#include <common>\n${VERTEX_DECLARE}`)
    .replace('#include <begin_vertex>', `#include <begin_vertex>\n${VERTEX_BODY}`);
}

function glassUniforms(THREE, kind, from) {
  return {
    uOcCrack: { value: Array.from({ length: MAX_CRACKS }, (_, i) => from ? from.uOcCrack.value[i].clone() : new THREE.Vector4()) },
    uOcCrackInfo: { value: Array.from({ length: MAX_CRACKS }, (_, i) => from ? from.uOcCrackInfo.value[i].clone() : new THREE.Vector4()) },
    uOcGlass: { value: from ? from.uOcGlass.value.clone() : new THREE.Vector4(kind, 0, 0, 1) },
  };
}
const installed = new WeakMap();
export const glassUniformsOf = material => installed.get(material)?.uniforms ?? null;
export const isGlassPatched = material => installed.has(material);

// Same chaining as the paint patch (paint-material.js installPaint): earlier hooks and keys are kept, clone() re-installs it.
export function installGlass(material, { THREE, kind = GLASS_KINDS.tempered, from } = {}) {
  if (installed.has(material)) return installed.get(material).uniforms;
  const uniforms = glassUniforms(THREE, kind, from);
  installed.set(material, { uniforms, kind });
  const compile = material.onBeforeCompile, key = material.customProgramCacheKey;
  const ownKey = Object.hasOwn(material, 'customProgramCacheKey');
  material.onBeforeCompile = function (shader, renderer) {
    compile?.call(this, shader, renderer);
    patchGlassShader(shader, uniforms);
  };
  material.customProgramCacheKey = function () { return `${ownKey ? key.call(this) : ''}|${GLASS_PROGRAM_KEY}`; };
  const cloneBefore = Object.hasOwn(material, 'clone') ? material.clone : null;
  material.clone = function () {
    const copy = cloneBefore ? cloneBefore.call(this) : Object.getPrototypeOf(this).clone.call(this);
    if (!cloneBefore) { copy.onBeforeCompile = compile ?? copy.onBeforeCompile; if (ownKey) copy.customProgramCacheKey = key; }
    installGlass(copy, { THREE, kind, from: uniforms });
    return copy;
  };
  material.needsUpdate = true;
  return uniforms;
}

// Crack a (car's own) glass material at `point` (mesh frame). `severity` 0..1: a star at 0, a dense web at 1; a laminated pane takes
// up to four separate hits, the newest replacing the oldest. Tempered panes craze instead (they cannot crack partially). Returns the
// crack index, or -1.
export function crackGlass(material, { point, severity = 0.5, seed = 1, tier, kind } = {}) {
  const entry = installed.get(material);
  if (!entry || !point) return -1;
  const { uniforms } = entry;
  const glassKindValue = kind ?? entry.kind;
  const glass = uniforms.uOcGlass.value;
  glass.w = tier?.detail ?? 1;
  if (glassKindValue === GLASS_KINDS.tempered) {
    glass.z = Math.max(glass.z, Math.min(1, 0.4 + severity));
    return 0;
  }
  const at = Math.min(MAX_CRACKS - 1, glass.y | 0);
  const slot = glass.y >= MAX_CRACKS ? (seed >>> 0) % MAX_CRACKS : at;
  const radius = glassKindValue === GLASS_KINDS.acrylic ? 0.04 + severity * 0.08 : 0.12 + severity * 0.38;
  uniforms.uOcCrack.value[slot].set(point[0], point[1], point[2], radius);
  const rings = Math.min(tier?.crackRings ?? 5, Math.round(1 + severity * 5));
  const hole = glassKindValue === GLASS_KINDS.acrylic && severity > 0.6 ? 0.35 : 0;
  uniforms.uOcCrackInfo.value[slot].set((seed % 997) + 1, Math.min(1, 0.15 + severity), rings, hole);
  glass.y = Math.min(MAX_CRACKS, Math.max(glass.y, slot + 1));
  return slot;
}

export function clearGlass(material) {
  const uniforms = glassUniformsOf(material);
  if (!uniforms) return;
  uniforms.uOcGlass.value.y = 0;
  uniforms.uOcGlass.value.z = 0;
}

// Privacy tint: darker, more opaque (no shader).
export function applyTint(material, { tint = 0, color = '#1b2226' } = {}, THREE) {
  if (!material.color) return material;
  const base = material.userData.ocTintBase ??= { color: material.color.clone(), opacity: material.opacity };
  material.color.copy(base.color).lerp(new THREE.Color(color), Math.min(1, Math.max(0, tint)));
  material.opacity = Math.min(1, base.opacity + tint * 0.3);
  return material;
}

// ---- tempered bursts -------------------------------------------------------------------------------------------------------------
// One instanced mesh of glass cubes per system, reused: a shattered pane throws `count` cubes from points on its surface, outwards
// and down, bouncing once on the road and fading after `life` seconds. `update(dt)` runs only while a burst is alive.
export function createGlassBursts({ THREE, parent, capacity = 480, life = 2.6, groundY = () => 0 } = {}) {
  const geometry = new THREE.BoxGeometry(0.014, 0.011, 0.012);
  const material = new THREE.MeshStandardMaterial({ name: 'Glass_Burst', color: '#cfe3e6', roughness: 0.08, metalness: 0,
    transparent: true, opacity: 0.85, depthWrite: false });
  const mesh = new THREE.InstancedMesh(geometry, material, capacity);
  mesh.name = 'glass-bursts';
  mesh.count = 0;
  mesh.frustumCulled = false;
  mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
  parent?.add(mesh);
  const P = new Float32Array(capacity * 3), V = new Float32Array(capacity * 3), R = new Float32Array(capacity * 4), A = new Float32Array(capacity);
  const G = new Float32Array(capacity);
  let alive = 0, next = 0;
  const matrix = new THREE.Matrix4(), q = new THREE.Quaternion(), s = new THREE.Vector3(), p = new THREE.Vector3(), e = new THREE.Euler();
  const triangle = new THREE.Triangle(), point = new THREE.Vector3(), normal = new THREE.Vector3();

  function burst(pane, options = {}) {
    const { count = 90, push = 1.6, velocity = [0, 0, 0] } = options;
    const geometryOf = pane.geometry, position = geometryOf?.attributes?.position;
    if (!position || count <= 0) return 0;
    pane.updateWorldMatrix(true, false);
    const index = geometryOf.index;
    const triangles = (index ? index.count : position.count) / 3 | 0;
    const ground = options.ground ?? groundY(pane);
    let made = 0;
    for (let i = 0; i < count; i++) {
      const t = Math.floor(Math.random() * triangles);
      const a = index ? index.getX(t * 3) : t * 3, b = index ? index.getX(t * 3 + 1) : t * 3 + 1, c = index ? index.getX(t * 3 + 2) : t * 3 + 2;
      triangle.a.fromBufferAttribute(position, a).applyMatrix4(pane.matrixWorld);
      triangle.b.fromBufferAttribute(position, b).applyMatrix4(pane.matrixWorld);
      triangle.c.fromBufferAttribute(position, c).applyMatrix4(pane.matrixWorld);
      let u = Math.random(), v = Math.random();
      if (u + v > 1) { u = 1 - u; v = 1 - v; }
      point.copy(triangle.a).addScaledVector(s.subVectors(triangle.b, triangle.a), u).addScaledVector(p.subVectors(triangle.c, triangle.a), v);
      triangle.getNormal(normal);
      const k = next;
      next = (next + 1) % capacity;
      P.set([point.x, point.y, point.z], k * 3);
      const out = (Math.random() - 0.3) * push;
      V.set([velocity[0] + normal.x * out + (Math.random() - 0.5) * 0.6, velocity[1] + normal.y * out + Math.random() * 0.8,
        velocity[2] + normal.z * out + (Math.random() - 0.5) * 0.6], k * 3);
      R.set([Math.random() * 6, Math.random() * 6, Math.random() * 6, 4 + Math.random() * 10], k * 4);
      A[k] = life * (0.7 + Math.random() * 0.3);
      G[k] = ground;
      made++;
    }
    alive = Math.min(capacity, alive + made);
    mesh.count = Math.max(mesh.count, Math.min(capacity, next === 0 ? capacity : Math.max(next, mesh.count)));
    return made;
  }

  function update(dt) {
    if (!alive) return false;
    let live = 0;
    for (let k = 0; k < mesh.count; k++) {
      if (A[k] <= 0) { matrix.makeScale(0, 0, 0); mesh.setMatrixAt(k, matrix); continue; }
      A[k] -= dt;
      V[k * 3 + 1] -= 9.81 * dt;
      for (let i = 0; i < 3; i++) P[k * 3 + i] += V[k * 3 + i] * dt;
      if (P[k * 3 + 1] < G[k]) {
        P[k * 3 + 1] = G[k];
        V[k * 3 + 1] = Math.abs(V[k * 3 + 1]) * 0.25;
        V[k * 3] *= 0.5; V[k * 3 + 2] *= 0.5;
        R[k * 4 + 3] *= 0.6;
      }
      const spin = R[k * 4 + 3] * (A[k] > 0 ? 1 : 0);
      e.set(R[k * 4] + spin * A[k], R[k * 4 + 1] + spin * A[k] * 0.7, R[k * 4 + 2]);
      const scale = Math.min(1, Math.max(0, A[k] / 0.4));
      matrix.compose(p.set(P[k * 3], P[k * 3 + 1], P[k * 3 + 2]), q.setFromEuler(e), s.setScalar(scale));
      mesh.setMatrixAt(k, matrix);
      if (A[k] > 0) live++;
    }
    mesh.instanceMatrix.needsUpdate = true;
    alive = live;
    if (!alive) { mesh.count = 0; next = 0; }
    return alive > 0;
  }

  return {
    mesh,
    burst,
    update,
    // A one-cube copy for the warm-up pass: compiles the instanced burst program before the first shatter.
    stage() {
      const staged = new THREE.InstancedMesh(geometry, material, 1);
      staged.setMatrixAt(0, matrix.identity());
      staged.frustumCulled = false;
      return new THREE.Group().add(staged);
    },
    get alive() { return alive; },
    dispose() { mesh.removeFromParent(); geometry.dispose(); material.dispose(); mesh.dispose?.(); },
  };
}

// ---- per car ---------------------------------------------------------------------------------------------------------------------
// The glass half of a car's material skin. The damage layer (vehicle-damage/visuals.js paint) hands it each pane or lamp it would
// crack or darken; it answers true when it drew the change itself: the pane gets its own copy of the patched material (same
// program) and the crack goes in as uniforms. A tempered pane crazes, then a moment later drops out as a burst of cubes.
const BURST_DELAY_MS = [90, 380];
export function createGlassSkin({ THREE, root, tier, bursts, now = () => performance.now(), groundY } = {}) {
  const panes = new Map();   // mesh -> { copies, kind, scheduled }
  const pending = [];        // tempered panes waiting to burst: { mesh, at }
  const hidden = new Set();
  const local = new THREE.Vector3(), world = new THREE.Vector3(), inverse = new THREE.Matrix4(), box = new THREE.Box3();
  const last = new THREE.Vector3(), velocity = new THREE.Vector3();
  let seed = 1, lastAt = -1, disposed = false;

  function paint(mesh, { crack = false, kind: hitKind, point, depth = 0.04 } = {}) {
    if (disposed || !mesh?.isMesh || ![mesh.material].flat().some(isGlassPatched)) return false;
    const lamp = hitKind === 'lamp';
    if (!crack && !lamp) return false;
    let pane = panes.get(mesh);
    if (!pane) {
      const own = material => isGlassPatched(material) ? material.clone() : material;
      mesh.material = Array.isArray(mesh.material) ? mesh.material.map(own) : own(mesh.material);
      const copies = [mesh.material].flat().filter(isGlassPatched);
      const kind = lamp ? GLASS_KINDS.acrylic : glassKind(mesh, copies[0], root);
      for (const copy of copies) glassUniformsOf(copy).uOcGlass.value.x = kind;
      pane = { copies, kind, scheduled: false };
      panes.set(mesh, pane);
    }
    // The hit in the pane's own frame, pulled onto the pane (a dent in the door below a window cracks the window's lower edge).
    const geometry = mesh.geometry;
    if (!geometry.boundingBox) geometry.computeBoundingBox();
    if (point) {
      root.updateWorldMatrix(true, false);
      mesh.updateWorldMatrix(true, false);
      local.fromArray(point).applyMatrix4(root.matrixWorld).applyMatrix4(inverse.copy(mesh.matrixWorld).invert());
      geometry.boundingBox.clampPoint(local, local);
    } else geometry.boundingBox.getCenter(local);
    const severity = lamp ? 0.85 : Math.min(1, Math.max(0.25, depth / 0.12));
    seed = (seed * 1103515245 + 12345) >>> 0;
    for (const copy of pane.copies) crackGlass(copy, { point: local.toArray(), severity, seed: seed % 9973, tier, kind: pane.kind });
    if (pane.kind === GLASS_KINDS.tempered && !pane.scheduled && bursts && (tier?.shards ?? 0) > 0) {
      pane.scheduled = true;
      pending.push({ mesh, at: now() + BURST_DELAY_MS[0] + Math.random() * (BURST_DELAY_MS[1] - BURST_DELAY_MS[0]) });
    }
    return true;
  }

  function tick() {
    if (disposed) return;
    const time = now();
    // The car's speed, so the cubes leave with it rather than stopping dead in the air.
    root.getWorldPosition(world);
    if (lastAt >= 0 && time > lastAt) velocity.subVectors(world, last).multiplyScalar(1000 / Math.max(8, time - lastAt));
    last.copy(world);
    lastAt = time;
    for (let i = pending.length - 1; i >= 0; i--) {
      const { mesh, at } = pending[i];
      if (time < at) continue;
      pending.splice(i, 1);
      if (!mesh.visible || !mesh.parent) continue;
      const ground = groundY ? groundY(mesh) : box.setFromObject(root).min.y;
      bursts.burst(mesh, { count: tier.shards, velocity: velocity.toArray(), ground });
      mesh.visible = false;
      hidden.add(mesh);
    }
  }

  return {
    paint,
    tick,
    get panes() { return panes.size; },
    get pending() { return pending.length; },
    dispose() {
      if (disposed) return;
      disposed = true;
      for (const mesh of hidden) mesh.visible = true;
      for (const { copies } of panes.values()) for (const copy of copies) copy.dispose();
      hidden.clear();
      panes.clear();
      pending.length = 0;
    },
  };
}
