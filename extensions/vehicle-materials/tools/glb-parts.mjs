// Node-only: read a .glb into UV1 "parts" (uv1.js) without three.js: every mesh primitive with its model-frame matrix, POSITION,
// NORMAL, TEXCOORD_1 and indices, plus its node and material names. Enough for the UV1 contract check and the tests.
import { readFileSync } from 'node:fs';

const COMPONENTS = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT4: 16 };
const ARRAYS = { 5120: Int8Array, 5121: Uint8Array, 5122: Int16Array, 5123: Uint16Array, 5125: Uint32Array, 5126: Float32Array };
const NORMALIZE = { 5120: 127, 5121: 255, 5122: 32767, 5123: 65535 };

function multiply(a, b) {
  const out = new Array(16).fill(0);
  for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) for (let k = 0; k < 4; k++) out[c * 4 + r] += a[k * 4 + r] * b[c * 4 + k];
  return out;
}
function compose(node) {
  if (node.matrix) return node.matrix.slice();
  const [tx, ty, tz] = node.translation ?? [0, 0, 0];
  const [x, y, z, w] = node.rotation ?? [0, 0, 0, 1];
  const [sx, sy, sz] = node.scale ?? [1, 1, 1];
  const xx = x * x, yy = y * y, zz = z * z, xy = x * y, xz = x * z, yz = y * z, wx = w * x, wy = w * y, wz = w * z;
  return [
    (1 - 2 * (yy + zz)) * sx, 2 * (xy + wz) * sx, 2 * (xz - wy) * sx, 0,
    2 * (xy - wz) * sy, (1 - 2 * (xx + zz)) * sy, 2 * (yz + wx) * sy, 0,
    2 * (xz + wy) * sz, 2 * (yz - wx) * sz, (1 - 2 * (xx + yy)) * sz, 0,
    tx, ty, tz, 1,
  ];
}

export function readGLB(file) {
  const buffer = readFileSync(file);
  const jsonLength = buffer.readUInt32LE(12);
  const json = JSON.parse(buffer.subarray(20, 20 + jsonLength).toString('utf8'));
  const binStart = 20 + jsonLength + 8;
  const accessor = index => {
    const info = json.accessors[index];
    const view = json.bufferViews[info.bufferView];
    const Type = ARRAYS[info.componentType];
    const width = COMPONENTS[info.type];
    const stride = view.byteStride ?? width * Type.BYTES_PER_ELEMENT;
    const offset = binStart + (view.byteOffset ?? 0) + (info.byteOffset ?? 0);
    const out = new Float32Array(info.count * width);
    const scale = info.normalized ? 1 / NORMALIZE[info.componentType] : 1;
    for (let i = 0; i < info.count; i++) {
      const at = offset + i * stride;
      for (let k = 0; k < width; k++) {
        const byte = at + k * Type.BYTES_PER_ELEMENT;
        const value = Type === Float32Array ? buffer.readFloatLE(byte) : Type === Uint32Array ? buffer.readUInt32LE(byte)
          : Type === Uint16Array ? buffer.readUInt16LE(byte) : Type === Int16Array ? buffer.readInt16LE(byte)
            : Type === Uint8Array ? buffer.readUInt8(byte) : buffer.readInt8(byte);
        out[i * width + k] = value * scale;
      }
    }
    return out;
  };
  const parts = [];
  const visit = (index, parentMatrix, path) => {
    const node = json.nodes[index];
    const matrix = multiply(parentMatrix, compose(node));
    const name = node.name ?? `node${index}`;
    if (node.mesh !== undefined) {
      for (const primitive of json.meshes[node.mesh].primitives) {
        if ((primitive.mode ?? 4) !== 4) continue;
        const material = json.materials?.[primitive.material]?.name ?? '';
        parts.push({
          name, path: [...path, name], material, matrix,
          positions: accessor(primitive.attributes.POSITION),
          normals: primitive.attributes.NORMAL !== undefined ? accessor(primitive.attributes.NORMAL) : null,
          uv1: primitive.attributes.TEXCOORD_1 !== undefined ? accessor(primitive.attributes.TEXCOORD_1) : null,
          index: primitive.indices !== undefined ? Uint32Array.from(accessor(primitive.indices)) : null,
        });
      }
    }
    for (const child of node.children ?? []) visit(child, matrix, [...path, name]);
  };
  const scene = json.scenes[json.scene ?? 0];
  const identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
  for (const root of scene.nodes) visit(root, identity, []);
  return { json, parts };
}
