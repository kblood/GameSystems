// What a level is made of: triangles and draw calls as the engine sees them (per node instance), referenced materials,
// world bounds, the node records the locked-node check compares, and Khronos glTF-Validator results.
// Inventory and validation follow IWSDK assetctl `gltf.mjs` (inspectAsset / validateAsset), trimmed to what LODs need.
import { createHash } from 'node:crypto';
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { MeshoptDecoder, MeshoptEncoder } from 'meshoptimizer';

let ioPromise = null;
/** One NodeIO with every extension and the meshopt decoder + encoder registered (EXT_meshopt_compression in and out). */
export function getIO() {
  ioPromise ??= Promise.all([MeshoptDecoder.ready, MeshoptEncoder.ready]).then(() => new NodeIO().registerExtensions(ALL_EXTENSIONS)
    .registerDependencies({ 'meshopt.decoder': MeshoptDecoder, 'meshopt.encoder': MeshoptEncoder }));
  return ioPromise;
}

/** Reads GLB bytes; a Draco-compressed input is named in the error (the kit has no Draco codec: decompress first). */
export async function readGlb(io, bytes, label = 'input') {
  try {
    return await io.readBinary(new Uint8Array(bytes));
  } catch (error) {
    const head = Buffer.from(bytes.buffer ?? bytes, bytes.byteOffset ?? 0, Math.min(bytes.byteLength, 65536)).toString('latin1');
    if (head.includes('KHR_draco_mesh_compression')) {
      throw new Error(`${label} uses KHR_draco_mesh_compression, which the LOD kit does not decode; decompress it first (e.g. gltf-transform copy without draco, or re-export) (${error.message})`);
    }
    throw error;
  }
}

/** How many times a node is drawn: EXT_mesh_gpu_instancing count, else 1. */
export function instanceCount(node) {
  const instancing = node.getExtension?.('EXT_mesh_gpu_instancing');
  if (!instancing) return 1;
  const attribute = instancing.listAttributes?.()[0];
  return Math.max(1, attribute?.getCount() ?? 1);
}

export const triangleCount = prim => {
  const mode = prim.getMode();
  const accessor = prim.getIndices() ?? prim.getAttribute('POSITION');
  if (!accessor) return 0;
  if (mode === 4) return Math.floor(accessor.getCount() / 3);
  if (mode === 5 || mode === 6) return Math.max(0, accessor.getCount() - 2);
  return 0;
};

/** Float32 view of an accessor (decodes normalized / integer storage). */
export function floats(accessor) {
  if (!accessor) return null;
  const array = accessor.getArray();
  if (array instanceof Float32Array && !accessor.getNormalized()) return array;
  const size = accessor.getElementSize(), out = new Float32Array(accessor.getCount() * size), el = [];
  for (let i = 0; i < accessor.getCount(); i++) out.set(accessor.getElement(i, el), i * size);
  return out;
}

export const transformPoint = (m, x, y, z) => [m[0] * x + m[4] * y + m[8] * z + m[12], m[1] * x + m[5] * y + m[9] * z + m[13], m[2] * x + m[6] * y + m[10] * z + m[14]];

const emissive = material => Boolean(material && (material.getEmissiveTexture() || material.getEmissiveFactor().some(v => v > 0.001)));
export const isEmissive = emissive;

/** Mesh-bearing nodes that are actually drawn (reachable from a scene). */
export function drawnNodes(doc) {
  const out = [];
  const seen = new Set();
  for (const scene of doc.getRoot().listScenes()) scene.traverse(node => { if (!seen.has(node)) { seen.add(node); if (node.getMesh()) out.push(node); } });
  return out;
}

/** World-space AABB of a node's mesh (accessor min/max corners through the world matrix); empty / hidden primitives skipped. */
function nodeBounds(node, into, hidden) {
  const world = node.getWorldMatrix();
  for (const prim of node.getMesh().listPrimitives()) {
    const position = prim.getAttribute('POSITION');
    if (!position || !position.getCount() || !triangleCount(prim)) continue;
    if (hidden && hidden(prim.getMaterial()?.getName() ?? '')) continue;
    const lo = position.getMinNormalized([]), hi = position.getMaxNormalized([]);
    for (const x of [lo[0], hi[0]]) for (const y of [lo[1], hi[1]]) for (const z of [lo[2], hi[2]]) {
      const p = transformPoint(world, x, y, z);
      for (let c = 0; c < 3; c++) { into.min[c] = Math.min(into.min[c], p[c]); into.max[c] = Math.max(into.max[c], p[c]); }
    }
  }
}

const round = (v, d = 6) => Math.round(v * 10 ** d) / 10 ** d;

/**
 * A compact, comparable picture of one level. `hidden(name)` marks helper geometry the game never draws (matched on node,
 * mesh and material names): it is counted, but left out of the bounds.
 */
export function summarize(doc, { hidden = null } = {}) {
  const root = doc.getRoot();
  const nodes = drawnNodes(doc);
  let triangles = 0, primitives = 0;
  const usedMaterials = new Set();
  const bounds = { min: [Infinity, Infinity, Infinity], max: [-Infinity, -Infinity, -Infinity] };
  const meshes = new Map(); // mesh name -> { triangles, primitives, nodes }
  for (const node of nodes) {
    const mesh = node.getMesh();
    const copies = instanceCount(node);
    let t = 0;
    for (const prim of mesh.listPrimitives()) {
      t += triangleCount(prim) * copies; // instanced: every copy's triangles, but still one draw call per primitive
      primitives++;
      const m = prim.getMaterial();
      if (m) usedMaterials.add(m.getName() || '(unnamed)');
    }
    triangles += t;
    if (!(hidden && (hidden(node.getName()) || hidden(mesh.getName())))) nodeBounds(node, bounds, hidden);
    const key = node.getName() || mesh.getName() || '(unnamed)';
    meshes.set(key, { mesh: mesh.getName() || null, triangles: t, primitives: mesh.listPrimitives().length });
  }
  const parentOf = new Map();
  for (const node of root.listNodes()) for (const child of node.listChildren()) parentOf.set(child, node);
  const nodeRecords = root.listNodes().map(node => ({
    name: node.getName() || '',
    parent: parentOf.get(node)?.getName() ?? null,
    translation: node.getTranslation().map(v => round(v)), rotation: node.getRotation().map(v => round(v)), scale: node.getScale().map(v => round(v)),
    mesh: node.getMesh()?.getName() ?? null,
  }));
  const materialRecords = root.listMaterials().map(m => ({ name: m.getName() || '', alphaMode: m.getAlphaMode(), emissive: emissive(m), used: usedMaterials.has(m.getName() || '(unnamed)') }));
  return {
    triangles, primitives, drawnMeshNodes: nodes.length,
    materials: [...usedMaterials].sort(), materialRecords,
    bounds: Number.isFinite(bounds.min[0]) ? bounds : { min: [0, 0, 0], max: [0, 0, 0] },
    nodes: nodeRecords, meshes,
    skins: root.listSkins().length, animations: root.listAnimations().map(a => a.getName()),
    textures: root.listTextures().length,
  };
}

/** Bounds drift in % of the reference's longest extent. */
export function boundsDriftPct(reference, other) {
  const size = Math.max(...reference.max.map((v, i) => v - reference.min[i]), 1e-9);
  let worst = 0;
  for (let i = 0; i < 3; i++) worst = Math.max(worst, Math.abs(reference.min[i] - other.min[i]), Math.abs(reference.max[i] - other.max[i]));
  return (worst / size) * 100;
}

/** Hash of a mesh's geometry (positions + indices), to prove a kept mesh is untouched. */
export const meshDigests = doc => drawnNodes(doc).map(node => ({ node: node.getName(), mesh: node.getMesh().getName(), digest: meshDigest(node.getMesh()) }));

export function meshDigest(mesh) {
  const hash = createHash('sha1');
  for (const prim of mesh.listPrimitives()) {
    const p = prim.getAttribute('POSITION');
    if (p) hash.update(Buffer.from(floats(p).buffer.slice(0)));
    const idx = prim.getIndices();
    if (idx) hash.update(Buffer.from(Uint32Array.from(idx.getArray()).buffer));
  }
  return hash.digest('hex').slice(0, 16);
}

/** Khronos glTF-Validator on GLB bytes: { valid, errors, warnings, messages (first few) }. */
export async function validateBytes(bytes) {
  const validator = (await import('gltf-validator')).default;
  const result = await validator.validateBytes(new Uint8Array(bytes), { maxIssues: 200, externalResourceFunction: () => Promise.reject(new Error('external resources are not supported')) });
  const errors = result.issues.messages.filter(m => m.severity === 0);
  const warnings = result.issues.messages.filter(m => m.severity === 1);
  return { valid: errors.length === 0 && !result.issues.truncated, errors: errors.length, warnings: warnings.length,
    messages: errors.slice(0, 5).map(m => `${m.code} ${m.pointer ?? ''} ${m.message}`.trim()) };
}
