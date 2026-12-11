// Vertex attribute quantization (KHR_mesh_quantization) for a level: smaller files and GPU buffers at the same triangles.
//
// Quantized: NORMAL and TANGENT to normalized 8- or 16-bit integers (unit vectors need no transform), TEXCOORD_n to
// normalized unsigned 16-bit when every coordinate of the accessor lies in [0, 1] (texcoords outside that range stay
// float: storing them as integers needs a KHR_texture_transform on every material that samples them).
// Not quantized: POSITION. Quantized positions need a dequantization transform on the node, and consumers that bake node
// transforms into the vertices (three.js BufferAttribute.applyMatrix4 on a normalized attribute, OpenCity's vehicle
// batches, carkit's damage rigs) would write the result back into the integer range and break.
// Locked meshes (lock.meshes) are left byte-identical. Run it last: merging (merge.mjs) copies attributes back to float.
import { KHRMeshQuantization } from '@gltf-transform/extensions';
import { drawnNodes, floats } from './inspect.mjs';
import { locked } from './hints.mjs';

const INT = { 8: Int8Array, 16: Int16Array };
const MAX = { 8: 127, 16: 32767 };

function quantizeUnit(accessor, bits, components) {
  const source = floats(accessor), size = accessor.getElementSize(), count = accessor.getCount();
  const out = new INT[bits](count * size), max = MAX[bits];
  for (let i = 0; i < count; i++) {
    const o = i * size;
    const length = Math.hypot(...Array.from({ length: components }, (_, k) => source[o + k])) || 1;
    for (let k = 0; k < size; k++) {
      const v = k < components ? source[o + k] / length : Math.sign(source[o + k]) || 1; // tangent w is the handedness, +-1
      out[o + k] = Math.max(-max, Math.min(max, Math.round(v * max)));
    }
  }
  return out;
}

function quantizeTexcoord(accessor) {
  const source = floats(accessor);
  for (let i = 0; i < source.length; i++) if (!(source[i] >= 0 && source[i] <= 1)) return null;
  const out = new Uint16Array(source.length);
  for (let i = 0; i < source.length; i++) out[i] = Math.round(source[i] * 65535);
  return out;
}

const isFloat = accessor => accessor.getArray() instanceof Float32Array && !accessor.getNormalized();

/**
 * Quantizes the level in place. options: { normal: 8 | 16 | false, tangent: 8 | 16 | false, texcoord: 16 | false }.
 * Returns { accessors, normal, tangent, texcoord, floatTexcoords, bytesBefore, bytesAfter }.
 */
export function quantizeLevel(doc, settings, level, options) {
  const done = new Set();
  const out = { accessors: 0, normal: options.normal || false, tangent: options.tangent || false, texcoord: options.texcoord || false,
    floatTexcoords: 0, bytesBefore: 0, bytesAfter: 0 };
  const nodes = drawnNodes(doc);
  const isLocked = node => locked(settings.lock.meshes, node.getName(), level) || locked(settings.lock.meshes, node.getMesh().getName(), level);
  // accessors a locked mesh uses stay as they are, even where an unlocked mesh shares them
  for (const node of nodes.filter(isLocked)) for (const prim of node.getMesh().listPrimitives()) for (const semantic of prim.listSemantics()) done.add(prim.getAttribute(semantic));
  for (const node of nodes) {
    if (isLocked(node)) continue;
    for (const prim of node.getMesh().listPrimitives()) {
      for (const semantic of prim.listSemantics()) {
        const accessor = prim.getAttribute(semantic);
        if (done.has(accessor)) continue;
        done.add(accessor);
        if (!isFloat(accessor)) continue;
        let array = null;
        if (semantic === 'NORMAL' && options.normal) array = quantizeUnit(accessor, options.normal, 3);
        else if (semantic === 'TANGENT' && options.tangent) array = quantizeUnit(accessor, options.tangent, 3);
        else if (/^TEXCOORD_\d+$/.test(semantic) && options.texcoord) {
          array = quantizeTexcoord(accessor);
          if (!array) { out.floatTexcoords++; continue; }
        }
        if (!array) continue;
        out.bytesBefore += accessor.getArray().byteLength;
        accessor.setArray(array).setNormalized(true);
        out.bytesAfter += array.byteLength;
        out.accessors++;
      }
    }
  }
  if (out.accessors) doc.createExtension(KHRMeshQuantization).setRequired(true);
  return out;
}
