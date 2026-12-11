// Material-merge groups: join static parts into one primitive per (pivot, material) to cut draw calls.
//
// A group takes primitives, not whole nodes: `match` picks nodes / meshes by name (default every node), `materials`
// narrows it to primitives whose material matches, so later groups can still take the other primitives of the same node.
// A part is mergeable when it is drawn by one node with its own (unshared) mesh, no skin, no morph targets, no GPU
// instancing, not animated, and neither the node nor its mesh is locked.
//
// When every primitive of a bucket sits on one node (a carkit Body_Mesh with its cavity, trim and chrome primitives),
// they are joined in place: the node and mesh keep their names and transform, only the primitive count drops. Across
// nodes, the geometry is baked into the space of the pivot: the nearest ancestor that is locked, animated or a skin
// joint (a door, a wheel, a lamp channel), else the asset's top node (or the scene), so everything that moves with a
// door still moves with it.
//
// A primitive is never merged (it stays on its node) when its material is locked (`lock.materials`, e.g. the tintable
// Paint slot consumers find by name), matches `merge.never`, is emissive (lamps), or is alpha-blended (unless
// `merge.blend`). A group's `material` reassigns its parts to that material ("can share a material"); a locked,
// emissive or missing target is refused and reported. `"material": "@largest"` picks, per level, the matched material
// that covers the most triangles (so one preset group works across assets whose material sets differ).
import { joinPrimitives, transformPrimitive } from '@gltf-transform/functions';
import { drawnNodes, floats, isEmissive } from './inspect.mjs';
import { decide, locked } from './hints.mjs';
import { invert, multiply } from './math.mjs';

const IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

// copies are converted to float attributes (below), so storage type does not split buckets
function layoutKey(prim) {
  return `${prim.getMode()}|${Boolean(prim.getIndices())}|${prim.listSemantics().sort().map(s => `${s}:${prim.getAttribute(s).getElementSize()}`).join('+')}`;
}

/**
 * A detached copy of `prim` (own accessors), safe to transform. Attributes are copied as plain float32: gltf-transform's
 * transformPrimitive writes quantized (normalized integer) normals back wrong, and a merged primitive mixes sources.
 */
function deepCopy(doc, prim) {
  const copy = doc.createPrimitive().setMode(prim.getMode()).setMaterial(prim.getMaterial());
  for (const semantic of prim.listSemantics()) {
    const source = prim.getAttribute(semantic);
    const plain = source.getArray() instanceof Float32Array && !source.getNormalized();
    copy.setAttribute(semantic, plain ? source.clone()
      : doc.createAccessor().setType(source.getType()).setArray(Float32Array.from(floats(source))).setBuffer(source.getBuffer()));
  }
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
  const claimed = new Set(); // primitives already taken by an earlier group
  for (const group of groups) {
    let target = null;
    const largest = group.material === '@largest';
    if (group.material && !largest) {
      target = materialByName.get(group.material) ?? null;
      if (!target) { conflicts.push(`merge group ${group.name}: material ${group.material} does not exist; parts keep their own`); }
      else if (protectedMaterial(target)) { conflicts.push(`merge group ${group.name}: material ${group.material} is locked / emissive / blended and cannot take other parts; parts keep their own`); target = null; }
    }
    const items = [];
    for (const node of drawnNodes(doc)) {
      const mesh = node.getMesh();
      const names = [node.getName(), mesh.getName()].filter(Boolean);
      if (group.match && !names.some(group.match)) continue;
      const prims = mesh.listPrimitives().filter(p => !claimed.has(p) && (!group.materials || group.materials(p.getMaterial()?.getName() ?? '')));
      if (!prims.length) continue;
      const why = node.getSkin() ? 'skinned'
        : animated.has(node) ? 'animated'
          : node.getExtension?.('EXT_mesh_gpu_instancing') ? 'GPU-instanced'
            : meshUsers.get(mesh) > 1 ? 'mesh shared by several nodes'
              : names.some(n => locked(settings.lock.nodes, n, level) || locked(settings.lock.meshes, n, level)) ? 'locked'
                : mesh.listPrimitives().some(p => p.listTargets().length) ? 'has morph targets' : null;
      if (why) { if (group.match && level === group.fromLevel) conflicts.push(`merge group ${group.name}: ${names[0]} not merged (${why})`); continue; }
      const pivot = pivotOf(node);
      for (const prim of prims) {
        if (protectedMaterial(prim.getMaterial())) continue; // stays on its node, untouched
        if (prim.getMode() !== 4) continue;
        // rules[].keepMaterials: the part keeps its own materials (a wheel's alloy, gloss black and chrome stay three looks);
        // it may still join other primitives of the same material
        const own = decide(settings, level, names, prim.getMaterial()?.getName() ?? '').keepMaterials;
        items.push({ node, prim, pivot, own });
      }
    }
    // '@largest': every part moves onto the matched material that covers the most triangles
    if (largest && items.length) {
      const weight = new Map();
      for (const { prim, own } of items) {
        if (own) continue;
        const count = (prim.getIndices() ?? prim.getAttribute('POSITION'))?.getCount() ?? 0;
        weight.set(prim.getMaterial(), (weight.get(prim.getMaterial()) ?? 0) + count);
      }
      target = [...weight].sort((a, b) => b[1] - a[1])[0]?.[0] ?? null;
    }
    const buckets = new Map();
    const candidates = items.length;
    for (const { node, prim, pivot, own } of items) {
      const material = own ? prim.getMaterial() : target ?? prim.getMaterial();
      const key = `${pivot ? root.listNodes().indexOf(pivot) : -1}|${root.listMaterials().indexOf(material)}|${layoutKey(prim)}`;
      if (!buckets.has(key)) buckets.set(key, { pivot, material, scene: sceneOf.get(node), items: [] });
      buckets.get(key).items.push({ node, prim });
    }
    const usable = [...buckets.values()].filter(b => b.items.length >= 2);
    if (candidates && !usable.length && level === group.fromLevel) { // reported once, where the group starts
      conflicts.push({ message: `merge group ${group.name}: ${candidates} primitive(s) matched but none share a pivot and material, so nothing merged`,
        suggest: target ? { note: 'widen match / materials so two parts under one pivot fall in the group' }
          : new Set(items.map(({ prim }) => prim.getMaterial()?.getBaseColorTexture() ?? null)).size > 1
            ? { note: 'the matched materials use different textures, so one material cannot stand in for them (that needs a texture atlas): nothing to gain here, the conflict is harmless' }
          : { merge: { groups: [{ name: group.name, material: '<one of the matched materials>', note: 'a target material lets parts with different materials join' }] } } });
    }
    const multiMaterial = new Set(usable.map(b => b.material)).size > 1;
    const multiPivot = new Set(usable.map(b => b.pivot)).size > 1;
    for (const bucket of usable) {
      for (const { prim } of bucket.items) claimed.add(prim);
      const sources = [...new Set(bucket.items.map(i => i.node))];
      if (sources.length === 1) {
        // one node: join in place, no transform, the node and its mesh keep their names
        const [node] = sources;
        const mesh = node.getMesh();
        const copies = bucket.items.map(({ prim }) => deepCopy(doc, prim).setMaterial(bucket.material));
        const joined = joinPrimitives(copies);
        for (const copy of copies) copy.dispose();
        for (const { prim } of bucket.items) { mesh.removePrimitive(prim); prim.dispose(); }
        mesh.addPrimitive(joined);
        claimed.add(joined);
        log.push({ into: node.getName() || mesh.getName() || '(unnamed)', inPlace: true, pivot: bucket.pivot?.getName() ?? null,
          material: bucket.material?.getName() ?? null, from: [node.getName() || '(unnamed)'], primitives: bucket.items.length });
        continue;
      }
      const pivotWorld = bucket.pivot ? bucket.pivot.getWorldMatrix() : IDENTITY;
      let inverse;
      try { inverse = invert(pivotWorld); } catch {
        conflicts.push(`merge group ${group.name}: pivot ${bucket.pivot?.getName() ?? 'root'} has a singular transform (scale 0?); its parts are not merged`);
        continue;
      }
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
      const from = sources.map(n => n.getName() || '(unnamed)');
      // take the merged primitives off their nodes; remove nodes left with nothing to draw
      for (const { node: source, prim } of bucket.items) { source.getMesh()?.removePrimitive(prim); prim.dispose(); }
      for (const source of sources) {
        const mesh = source.getMesh();
        if (mesh && !mesh.listPrimitives().length) { source.setMesh(null); mesh.dispose(); }
        if (!source.getMesh() && !source.listChildren().length) source.dispose();
      }
      log.push({ into: name, pivot: bucket.pivot?.getName() ?? null, material: bucket.material?.getName() ?? null, from, primitives: bucket.items.length });
    }
  }
  return log;
}
