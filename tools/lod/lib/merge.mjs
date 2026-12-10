// Material-merge groups: join static parts into one primitive per (pivot, material) to cut draw calls.
//
// A part is mergeable when it is a drawn leaf node with its own (unshared) mesh, no skin, no morph targets, no GPU
// instancing, not animated, and neither the node nor its mesh is locked. Its geometry is baked into the space of its
// pivot: the nearest ancestor that is locked, animated or a skin joint (a door, a wheel, a lamp channel), else the
// asset's top node (or the scene), so everything that moves with a door still moves with it.
//
// A primitive is never merged (it stays on its node) when its material is locked (`lock.materials`, e.g. the tintable
// Paint slot consumers find by name), matches `merge.never`, is emissive (lamps), or is alpha-blended (unless
// `merge.blend`). A group's `material` reassigns its parts to that material ("can share a material"); a locked,
// emissive or missing target is refused and reported.
import { joinPrimitives, transformPrimitive } from '@gltf-transform/functions';
import { drawnNodes, isEmissive } from './inspect.mjs';
import { locked } from './hints.mjs';
import { invert, multiply } from './math.mjs';

const IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

function layoutKey(prim) {
  return `${prim.getMode()}|${Boolean(prim.getIndices())}|${prim.listSemantics().sort().map(s => {
    const a = prim.getAttribute(s);
    return `${s}:${a.getElementSize()}:${a.getComponentType()}:${a.getNormalized()}`;
  }).join('+')}`;
}

/** A detached copy of `prim` (own accessors), safe to transform. */
function deepCopy(doc, prim) {
  const copy = doc.createPrimitive().setMode(prim.getMode()).setMaterial(prim.getMaterial());
  for (const semantic of prim.listSemantics()) copy.setAttribute(semantic, prim.getAttribute(semantic).clone());
  const indices = prim.getIndices();
  if (indices) copy.setIndices(indices.clone());
  return copy;
}

/** Returns a log entry per joined primitive: { into, pivot, material, from: [node names], primitives }. */
export function mergeGroups(doc, settings, level, conflicts = []) {
  const groups = settings.merge.groups.filter(g => g.fromLevel <= level);
  if (!groups.length) return [];
  const root = doc.getRoot();
  const animated = new Set(root.listAnimations().flatMap(a => a.listChannels().map(c => c.getTargetNode()).filter(Boolean)));
  const joints = new Set(root.listSkins().flatMap(s => s.listJoints()));
  const parentOf = new Map();
  for (const node of root.listNodes()) for (const child of node.listChildren()) parentOf.set(child, node);
  const sceneOf = new Map();
  for (const scene of root.listScenes()) scene.traverse(node => sceneOf.set(node, scene));
  const isLockedNode = node => locked(settings.lock.nodes, node.getName(), level);
  // the pivot: nearest locked / animated / joint ancestor, else the hierarchy's top node (the asset root), else the scene
  const pivotOf = node => {
    let top = null;
    for (let p = parentOf.get(node); p; p = parentOf.get(p)) { if (isLockedNode(p) || animated.has(p) || joints.has(p)) return p; top = p; }
    return top;
  };
  const meshUsers = new Map();
  for (const node of drawnNodes(doc)) meshUsers.set(node.getMesh(), (meshUsers.get(node.getMesh()) ?? 0) + 1);
  const materialByName = new Map(root.listMaterials().map(m => [m.getName(), m]));
  const protectedMaterial = material => {
    const name = material?.getName() ?? '';
    return locked(settings.lock.materials, name, level) || settings.merge.never(name) || isEmissive(material) ||
      (!settings.merge.blend && material?.getAlphaMode() === 'BLEND');
  };

  const log = [];
  const claimed = new Set();
  for (const group of groups) {
    let target = null;
    if (group.material) {
      target = materialByName.get(group.material) ?? null;
      if (!target) { conflicts.push(`merge group ${group.name}: material ${group.material} does not exist; parts keep their own`); }
      else if (protectedMaterial(target)) { conflicts.push(`merge group ${group.name}: material ${group.material} is locked / emissive / blended and cannot take other parts; parts keep their own`); target = null; }
    }
    const buckets = new Map();
    for (const node of drawnNodes(doc)) {
      if (claimed.has(node)) continue;
      const mesh = node.getMesh();
      const names = [node.getName(), mesh.getName()].filter(Boolean);
      if (!names.some(group.match)) continue;
      const why = node.listChildren().length ? 'has children'
        : node.getSkin() ? 'skinned'
          : animated.has(node) ? 'animated'
            : node.getExtension?.('EXT_mesh_gpu_instancing') ? 'GPU-instanced'
              : meshUsers.get(mesh) > 1 ? 'mesh shared by several nodes'
                : names.some(n => locked(settings.lock.nodes, n, level) || locked(settings.lock.meshes, n, level)) ? 'locked'
                  : mesh.listPrimitives().some(p => p.listTargets().length) ? 'has morph targets' : null;
      if (why) { conflicts.push(`merge group ${group.name}: ${names[0]} not merged (${why})`); continue; }
      claimed.add(node);
      const pivot = pivotOf(node);
      for (const prim of mesh.listPrimitives()) {
        const own = prim.getMaterial();
        if (protectedMaterial(own)) continue; // stays on its node, untouched
        if (prim.getMode() !== 4) continue;
        const material = target ?? own;
        const key = `${pivot ? root.listNodes().indexOf(pivot) : -1}|${root.listMaterials().indexOf(material)}|${layoutKey(prim)}`;
        if (!buckets.has(key)) buckets.set(key, { pivot, material, scene: sceneOf.get(node), items: [] });
        buckets.get(key).items.push({ node, prim });
      }
    }
    const usable = [...buckets.values()].filter(b => new Set(b.items.map(i => i.node)).size >= 2 || b.items.length >= 2);
    const multiMaterial = new Set(usable.map(b => b.material)).size > 1;
    const multiPivot = new Set(usable.map(b => b.pivot)).size > 1;
    for (const bucket of usable) {
      const pivotWorld = bucket.pivot ? bucket.pivot.getWorldMatrix() : IDENTITY;
      const inverse = invert(pivotWorld);
      const copies = bucket.items.map(({ node, prim }) => {
        const copy = deepCopy(doc, prim).setMaterial(bucket.material);
        transformPrimitive(copy, multiply(inverse, node.getWorldMatrix()));
        return copy;
      });
      const joined = joinPrimitives(copies);
      for (const copy of copies) copy.dispose();
      let name = group.name;
      if (multiMaterial) name += `_${bucket.material?.getName() || 'material'}`;
      if (multiPivot) name += `_${bucket.pivot?.getName() || 'root'}`;
      const node = doc.createNode(name).setMesh(doc.createMesh(name).addPrimitive(joined));
      if (bucket.pivot) bucket.pivot.addChild(node); else bucket.scene?.addChild(node);
      const from = [...new Set(bucket.items.map(i => i.node.getName() || '(unnamed)'))];
      // take the merged primitives off their nodes; remove nodes left with nothing to draw
      for (const { node: source, prim } of bucket.items) { source.getMesh()?.removePrimitive(prim); prim.dispose(); }
      for (const source of new Set(bucket.items.map(i => i.node))) {
        const mesh = source.getMesh();
        if (mesh && !mesh.listPrimitives().length) { source.setMesh(null); mesh.dispose(); }
        if (!source.getMesh() && !source.listChildren().length) source.dispose();
      }
      log.push({ into: name, pivot: bucket.pivot?.getName() ?? null, material: bucket.material?.getName() ?? null, from, primitives: bucket.items.length });
    }
  }
  return log;
}
