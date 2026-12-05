// Car scratches on the GPU: a pooled object-space mask per scratched car and one shared shader variant that samples it. No mesh UVs
// are used: the fragment's model-frame position is box-projected onto five face tiles (scratch-model.js). Nothing is allocated for
// a car until its first scratch; the mask pool is capped per quality tier and evicts the least recently drawn car's mask (that car's
// strokes stay in its list and repaint when it is drawn again).
import { classifyMesh } from './crumple.js';
import { paintAll, paintStroke } from './scratch-paint.js';
import { FACE_BLEND_POWER, boundsOf, pushStrokes, sanitizeStrokes, scratchLayout, scratchTier, tileUniforms } from './scratch-model.js';

const PROGRAM_KEY = 'oc-scratch-v1';
const UPLOAD_INTERVAL_MS = 90;     // a growing scrape re-uploads its mask at most this often
const EVICT_RETRY_MS = 2500;       // an evicted car that is still drawn waits this long before it takes a mask back

// ---- mask pool ------------------------------------------------------------------------------------------------------------------
// Masks are handed out to owners (a skin each) and taken back from the least recently touched owner once the cap is reached.
export function createMaskPool({ make, capacity = 8 } = {}) {
  const free = new Map(); // size -> masks
  const live = new Map(); // owner -> { mask, stamp }
  let stamp = 0, created = 0, evictions = 0;
  const pool = {
    acquire(owner, size, cap = capacity) {
      const held = live.get(owner);
      if (held && held.mask.size === size) { held.stamp = ++stamp; return held.mask; }
      if (held) pool.release(owner);
      while (live.size >= cap) {
        let oldest, age = Infinity;
        for (const [candidate, entry] of live) if (entry.stamp < age) { age = entry.stamp; oldest = candidate; }
        if (!oldest) break;
        evictions++;
        pool.release(oldest);
        oldest.evicted?.();
      }
      const list = free.get(size);
      let mask = list?.pop();
      if (!mask) { mask = make(size); created++; }
      live.set(owner, { mask, stamp: ++stamp });
      return mask;
    },
    touch(owner) {
      const held = live.get(owner);
      if (held) held.stamp = ++stamp;
    },
    release(owner) {
      const held = live.get(owner);
      if (!held) return;
      live.delete(owner);
      held.mask.data.fill(0);
      if (!free.has(held.mask.size)) free.set(held.mask.size, []);
      free.get(held.mask.size).push(held.mask);
    },
    has: owner => live.has(owner),
    get live() { return live.size; },
    get idle() { let count = 0; for (const list of free.values()) count += list.length; return count; },
    get created() { return created; },
    get evictions() { return evictions; },
    dispose(destroy) {
      for (const owner of [...live.keys()]) pool.release(owner);
      for (const list of free.values()) for (const mask of list) destroy?.(mask);
      free.clear();
    },
  };
  return pool;
}

// ---- shader ---------------------------------------------------------------------------------------------------------------------
const VERTEX_DECLARE = `
  uniform mat4 uScratchInv;
  varying vec3 vScratchP;
  varying vec3 vScratchN;`;
const VERTEX_BODY = `
  vScratchP = (uScratchInv * (modelMatrix * vec4(transformed, 1.0))).xyz;
  vScratchN = (uScratchInv * (modelMatrix * vec4(objectNormal, 0.0))).xyz;`;
const FRAGMENT_DECLARE = `
  uniform sampler2D uScratchMap;
  uniform vec4 uScratchTiles[5];
  uniform vec3 uScratchMin;
  uniform vec3 uScratchInvSize;
  uniform float uScratchMode;
  varying vec3 vScratchP;
  varying vec3 vScratchN;
  vec4 ocScratchSample() {
    vec3 q = clamp((vScratchP - uScratchMin) * uScratchInvSize, 0.0, 1.0);
    vec3 n = normalize(vScratchN);
    vec3 w = pow(abs(n), vec3(${FACE_BLEND_POWER.toFixed(1)}));
    w /= (w.x + w.y + w.z + 1e-5);
    vec4 tx = n.x >= 0.0 ? uScratchTiles[0] : uScratchTiles[1];
    vec4 tz = n.z >= 0.0 ? uScratchTiles[3] : uScratchTiles[4];
    vec4 ty = uScratchTiles[2];
    return w.x * texture2D(uScratchMap, tx.xy + tx.zw * vec2(q.z, q.y))
         + w.y * step(0.0, n.y) * texture2D(uScratchMap, ty.xy + ty.zw * vec2(q.x, q.z))
         + w.z * texture2D(uScratchMap, tz.xy + tz.zw * vec2(q.x, q.y));
  }`;
// Paint: bare metal (R) is bright silver, gouges (G) show dark primer, scuffs (B) dull and lighten the paint. Glass is only scuffed:
// a pale frosted haze. No environment map is assumed, so bare metal reads through albedo and a sharp highlight, not full metalness.
const COLOR = `
  #include <color_fragment>
  vec4 ocSc = ocScratchSample();
  float ocMetal = ocSc.r, ocGouge = ocSc.g, ocScuff = ocSc.b;
  float ocHaze = clamp(ocScuff + ocMetal * 0.5 + ocGouge * 0.35, 0.0, 1.0);
  if (uScratchMode < 0.5) {
    vec3 ocBase = diffuseColor.rgb;
    ocBase = mix(ocBase, mix(ocBase, vec3(0.64, 0.63, 0.61), 0.62), ocScuff * 0.62);
    ocBase = mix(ocBase, vec3(0.16, 0.15, 0.145), ocGouge * 0.92);
    ocBase = mix(ocBase, vec3(0.93, 0.95, 0.98), ocMetal);
    diffuseColor.rgb = ocBase;
  } else {
    diffuseColor.rgb = mix(diffuseColor.rgb, vec3(0.86, 0.9, 0.92), ocHaze * 0.7);
    diffuseColor.a = mix(diffuseColor.a, max(diffuseColor.a, 0.88), ocHaze * 0.85);
  }`;
const ROUGHNESS = `
  #include <roughnessmap_fragment>
  if (uScratchMode < 0.5) {
    roughnessFactor = mix(roughnessFactor, 0.28, ocMetal);
    roughnessFactor = mix(roughnessFactor, 0.92, max(ocGouge, ocScuff * 0.75));
  } else {
    roughnessFactor = mix(roughnessFactor, 0.9, ocHaze);
  }`;
const METALNESS = `
  #include <metalnessmap_fragment>
  metalnessFactor = mix(metalnessFactor, 0.5, ocMetal * (1.0 - uScratchMode));
  metalnessFactor = mix(metalnessFactor, 0.0, ocGouge);`;
const CLEARCOAT = `
  #include <lights_physical_fragment>
  #ifdef USE_CLEARCOAT
    material.clearcoat *= 1.0 - clamp(ocMetal + ocGouge + ocScuff * 0.6, 0.0, 1.0);
  #endif
  #ifdef USE_TRANSMISSION
    material.transmission *= 1.0 - ocHaze * 0.7 * uScratchMode;
  #endif`;

function patchShader(shader, uniforms, mode) {
  Object.assign(shader.uniforms, uniforms, { uScratchMode: { value: mode } });
  shader.vertexShader = shader.vertexShader
    .replace('#include <common>', `#include <common>\n${VERTEX_DECLARE}`)
    .replace('#include <begin_vertex>', `#include <begin_vertex>\n${VERTEX_BODY}`);
  shader.fragmentShader = shader.fragmentShader
    .replace('#include <common>', `#include <common>\n${FRAGMENT_DECLARE}`)
    .replace('#include <color_fragment>', COLOR)
    .replace('#include <roughnessmap_fragment>', ROUGHNESS)
    .replace('#include <metalnessmap_fragment>', METALNESS)
    .replace('#include <lights_physical_fragment>', CLEARCOAT);
}

// Which material belongs to which skin, so a clone of a patched material (the damage visual's paint()) keeps the patch.
const patched = new WeakMap();
// Material.clone() copies neither onBeforeCompile nor customProgramCacheKey, so a clone of a material that carries its own shader patch
// (the Aster's sky-facing roof glass) would silently lose it. Carry both over before layering the scratch patch on top.
function carryShader(copy, source) {
  copy.onBeforeCompile = source.onBeforeCompile;
  copy.customProgramCacheKey = source.customProgramCacheKey;
}
function install(material, source, skin, mode) {
  const compile = material.onBeforeCompile, key = material.customProgramCacheKey;
  patched.set(material, { skin, mode });
  material.onBeforeCompile = function (shader, renderer) {
    compile?.call(this, shader, renderer);
    patchShader(shader, skin.uniforms, mode);
  };
  material.customProgramCacheKey = function () { return `${key ? key.call(source) : ''}|${PROGRAM_KEY}`; };
  material.needsUpdate = true;
}

// Lit materials with the normal and colour chunks the patch hooks into; an unlit or custom material is left alone.
const supported = material => Boolean(material?.isMeshStandardMaterial || material?.isMeshPhongMaterial || material?.isMeshLambertMaterial);
const materialsOf = node => Array.isArray(node.material) ? node.material : node.material ? [node.material] : [];

// ---- system and skin --------------------------------------------------------------------------------------------------------------
// One system per game: the mask pool, the blank mask and the live statistics. `attach(root)` gives a car its (empty) skin.
export function createScratchSystem({ THREE, now = () => performance.now() } = {}) {
  if (!THREE) throw new TypeError('createScratchSystem needs THREE');
  const blank = new THREE.DataTexture(new Uint8Array(4), 1, 1, THREE.RGBAFormat);
  blank.needsUpdate = true;
  const make = size => {
    const data = new Uint8Array(size * size * 4);
    const texture = new THREE.DataTexture(data, size, size, THREE.RGBAFormat, THREE.UnsignedByteType);
    texture.magFilter = THREE.LinearFilter;
    texture.minFilter = THREE.LinearFilter;
    texture.wrapS = texture.wrapT = THREE.ClampToEdgeWrapping;
    texture.colorSpace = THREE.NoColorSpace;
    texture.flipY = false;
    texture.generateMipmaps = false;
    texture.needsUpdate = true;
    return { size, data, texture };
  };
  const pool = createMaskPool({ make });
  const skins = new Set();
  const stats = { uploads: 0, paints: 0, paintMs: 0 };

  function attach(root, { quality = 'MEDIUM', wheels = [] } = {}) {
    const tier = scratchTier(quality);
    const skin = {
      uniforms: {
        uScratchMap: { value: blank },
        uScratchInv: { value: new THREE.Matrix4() },
        uScratchMin: { value: new THREE.Vector3() },
        uScratchInvSize: { value: new THREE.Vector3(1, 1, 1) },
        uScratchTiles: { value: Array.from({ length: 5 }, () => new THREE.Vector4()) },
      },
    };
    const strokes = [];
    const swaps = new Map();   // mesh -> material(s) before the swap
    const clones = new Map();  // source material -> scratch clone
    const origin = new Map();  // scratch clone -> source material
    const hooks = new Map();   // mesh -> the onBeforeRender it had
    let layout, mask, active = false, dirty = false, uploaded = -Infinity, retryAt = 0, painted = 0, disposed = false;

    function scan() {
      const body = [], glass = [];
      root.updateWorldMatrix(true, true);
      root.traverse(node => {
        if (!node.isMesh || !materialsOf(node).every(supported)) return;
        const kind = classifyMesh(node, root, { wheels });
        if (kind === 'body') body.push(node);
        else if (kind === 'glass') glass.push(node);
      });
      return { body, glass };
    }

    function buildLayout(body) {
      const inverse = new THREE.Matrix4().copy(root.matrixWorld).invert();
      const matrix = new THREE.Matrix4(), corner = new THREE.Vector3(), points = [];
      for (const mesh of body) {
        const geometry = mesh.geometry;
        if (!geometry.boundingBox) geometry.computeBoundingBox();
        const box = geometry.boundingBox;
        if (box.isEmpty()) continue;
        matrix.multiplyMatrices(inverse, mesh.matrixWorld);
        for (let i = 0; i < 8; i++) {
          corner.set(i & 1 ? box.max.x : box.min.x, i & 2 ? box.max.y : box.min.y, i & 4 ? box.max.z : box.min.z).applyMatrix4(matrix);
          points.push([corner.x, corner.y, corner.z]);
        }
      }
      if (!points.length) return null;
      const { min, size } = boundsOf(points);
      const next = scratchLayout(min, size, tier.size);
      skin.uniforms.uScratchMin.value.fromArray(min);
      skin.uniforms.uScratchInvSize.value.set(1 / size[0], 1 / size[1], 1 / size[2]);
      tileUniforms(next).forEach((tile, i) => skin.uniforms.uScratchTiles.value[i].fromArray(tile));
      return next;
    }

    function swap(mesh, mode) {
      if (swaps.has(mesh)) return;
      const before = mesh.material;
      swaps.set(mesh, before);
      const replace = material => {
        if (!clones.has(material)) {
          const clone = material.clone();
          carryShader(clone, material);
          install(clone, material, skin, mode);
          clones.set(material, clone);
          origin.set(clone, material);
        }
        return clones.get(material);
      };
      mesh.material = Array.isArray(before) ? before.map(replace) : replace(before);
      hooks.set(mesh, mesh.onBeforeRender);
      const previous = mesh.onBeforeRender;
      mesh.onBeforeRender = function (...args) {
        skin.uniforms.uScratchInv.value.copy(root.matrixWorld).invert();
        previous.apply(this, args);
      };
    }

    function ensure() {
      if (active || disposed) return active;
      const { body, glass } = scan();
      layout = buildLayout(body);
      if (!layout) return false;
      for (const mesh of body) swap(mesh, 0);
      for (const mesh of glass) swap(mesh, 1);
      active = true;
      return true;
    }

    function take() {
      if (mask || !layout || disposed) return;
      mask = pool.acquire(skin, tier.size, tier.masks);
      mask.texture.minFilter = tier.mips ? THREE.LinearMipmapLinearFilter : THREE.LinearFilter;
      mask.texture.generateMipmaps = tier.mips;
      const start = now();
      paintAll(mask, layout, strokes);
      stats.paints++;
      stats.paintMs += now() - start;
      skin.uniforms.uScratchMap.value = mask.texture;
      dirty = true;
      uploaded = -Infinity;
      painted = strokes.length;
    }

    skin.evicted = () => {
      mask = null;
      skin.uniforms.uScratchMap.value = blank;
      retryAt = now() + EVICT_RETRY_MS;
    };

    Object.defineProperties(skin, {
      active: { get: () => active },
      strokes: { get: () => strokes },
      masked: { get: () => Boolean(mask) },
      layout: { get: () => layout },
      mask: { get: () => mask },
    });
    Object.assign(skin, {
      // Replace the car's strokes (a rebuilt visual, a load, a replay).
      set(list) {
        strokes.length = 0;
        pushStrokes(strokes, sanitizeStrokes(list, tier.strokes), tier.strokes);
        if (!strokes.length) return;
        if (ensure()) take();
      },
      // New strokes, or strokes that grew (a scrape stroke that was extended is painted again over itself).
      add(list) {
        for (const stroke of list) {
          // A scrape that grew arrives again as the same stroke (same kind and seed): it replaces its earlier copy.
          const at = strokes.findIndex(item => item === stroke || (item.k === stroke.k && item.seed === stroke.seed));
          if (at >= 0) strokes[at] = stroke;
          else pushStrokes(strokes, [stroke], tier.strokes);
        }
        if (!ensure()) return;
        take();
        if (!mask) return;
        for (const stroke of list) paintStroke(mask, layout, stroke);
        painted = strokes.length;
        dirty = true;
      },
      // Per frame for a drawn car: touch the pool, take a mask back after an eviction, upload what changed, follow the paint colour.
      tick() {
        if (!active) return;
        const time = now();
        if (!mask) {
          if (time >= retryAt && strokes.length) take();
          return;
        }
        pool.touch(skin);
        if (dirty && time - uploaded >= UPLOAD_INTERVAL_MS) {
          mask.texture.needsUpdate = true;
          uploaded = time;
          dirty = false;
          stats.uploads++;
        }
        for (const [source, clone] of clones) {
          if (source.color && clone.color && !clone.color.equals(source.color)) clone.color.copy(source.color);
        }
      },
      // Give a clone made by the damage visual's paint() the patch of the material it was cloned from.
      inherit(copy, source) {
        const info = patched.get(source);
        if (!info) return;
        // `source` already chains its own patch and the scratch one: copy that chain instead of stacking the scratch patch twice.
        carryShader(copy, source);
        patched.set(copy, info);
        copy.needsUpdate = true;
      },
      // The material a (possibly patched) one stands for: what to put back when the damage visual restores its originals.
      original(material) {
        return Array.isArray(material) ? material.map(item => origin.get(item) ?? item) : origin.get(material) ?? material;
      },
      // Swap in the patched materials without taking a mask: a staged copy of the car, drawn once so the shared variant compiles.
      warm() { return ensure(); },
      dispose() {
        if (disposed) return;
        disposed = true;
        for (const [mesh, before] of swaps) {
          const current = mesh.material;
          if ([current].flat().some(material => origin.has(material))) mesh.material = before;
          mesh.onBeforeRender = hooks.get(mesh);
        }
        swaps.clear();
        hooks.clear();
        for (const clone of clones.values()) clone.dispose();
        clones.clear();
        origin.clear();
        pool.release(skin);
        skins.delete(skin);
        skin.uniforms.uScratchMap.value = blank;
        active = false;
        mask = null;
      },
    });
    skins.add(skin);
    return skin;
  }

  return {
    attach,
    pool,
    get skins() { return skins.size; },
    get stats() { return { ...stats, live: pool.live, idle: pool.idle, created: pool.created, evictions: pool.evictions, skins: skins.size }; },
    dispose() {
      for (const skin of [...skins]) skin.dispose();
      pool.dispose(({ texture }) => texture.dispose());
      blank.dispose();
    },
  };
}
