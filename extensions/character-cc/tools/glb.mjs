// GameSystems character-cc offline tooling (MIT): a minimal GLB reader for the bake scripts (node only, no three.js).
// readGLB(buffer) -> { json, bin, accessor(index) -> { array (Float32Array, de-normalised), itemSize, count } } and
// meshPrimitive(glb, meshName) -> { attributes: { NAME: accessor }, index: Uint32Array, material }.
const COMPONENTS = { 5120: Int8Array, 5121: Uint8Array, 5122: Int16Array, 5123: Uint16Array, 5125: Uint32Array, 5126: Float32Array };
const SIZES = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT4: 16 };
const NORMALISE = { 5120: 127, 5121: 255, 5122: 32767, 5123: 65535 };

export function readGLB(buffer) {
  if (buffer.readUInt32LE(0) !== 0x46546c67) throw new Error('not a GLB');
  const jsonLength = buffer.readUInt32LE(12);
  const json = JSON.parse(buffer.subarray(20, 20 + jsonLength).toString('utf8'));
  const binHeader = 20 + jsonLength;
  const bin = buffer.subarray(binHeader + 8, binHeader + 8 + buffer.readUInt32LE(binHeader));
  function accessor(index) {
    const a = json.accessors[index], view = json.bufferViews[a.bufferView];
    const Type = COMPONENTS[a.componentType], itemSize = SIZES[a.type];
    const stride = view.byteStride || itemSize * Type.BYTES_PER_ELEMENT;
    const out = new Float32Array(a.count * itemSize);
    const base = bin.byteOffset + (view.byteOffset ?? 0) + (a.byteOffset ?? 0);
    const scale = a.normalized ? NORMALISE[a.componentType] : 1;
    for (let i = 0; i < a.count; i++) {
      const src = new Type(bin.buffer, base + i * stride, itemSize);
      for (let k = 0; k < itemSize; k++) out[i * itemSize + k] = scale > 1 ? Math.max(src[k] / scale, -1) : src[k];
    }
    return { array: out, itemSize, count: a.count };
  }
  return { json, bin, accessor };
}

export function meshPrimitive(glb, meshName, primitive = 0) {
  const mesh = glb.json.meshes.find(m => m.name === meshName);
  if (!mesh) throw new Error(`no mesh ${meshName}`);
  const p = mesh.primitives[primitive];
  const attributes = Object.fromEntries(Object.entries(p.attributes).map(([name, index]) => [name, glb.accessor(index)]));
  const index = p.indices !== undefined ? Uint32Array.from(glb.accessor(p.indices).array) : null;
  return { attributes, index, material: glb.json.materials?.[p.material]?.name };
}
