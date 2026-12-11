// Builds one LOD level from the LOD0 document, steered by resolved hints (lib/hints.mjs):
//   0. the level's material swaps (levels[].swapMaterials, e.g. clear glass -> dark glass once the cabin is hidden);
//   1. `dropFromLevel` rules are planned per node and primitive (a rule may name a material); a drop that would empty a
//      locked node, or take an emissive / locked-material / locked-mesh primitive, is refused and reported;
//   2. per remaining primitive: keep (locked mesh, `keep` rule, emissive with keepEmissive, non-triangles) or simplify
//      with meshoptimizer's attribute-aware simplifier (extensions/lod/simplify.js) at the level ratio x rule scale, under
//      the level's error bound (a rule's ratioScale also divides its error bound); crease edges and UV seams can be locked;
//   3. a triangle budget is met by (a) searching the ratio scale, (b) a sloppy re-simplify of the primitives the
//      attribute-aware simplifier cannot reduce ("resistant": cavities, many small pieces), (c) only then raising the
//      error bound up to maxError; primitives already at the ratio floor are not pushed further;
//   4. primitives simplified to nothing are removed (never written empty), drops are applied;
//   5. backers (hints.backers) close see-through gaps the level opened, with dark boxes inside the shell (lib/backers.mjs);
//   6. merge groups join static parts that share (or are given) a material (lib/merge.mjs);
//   7. unused materials / accessors are pruned, textures resized to the level's textureSize;
//   8. levels[].quantize stores normals / tangents / texcoords as normalized integers (lib/quantize.mjs).
// The node hierarchy, names and transforms are never changed except by merging and drops (which only remove leaves).
// Every level starts from LOD0, so errors do not accumulate.
import { compactPrimitive, prune, textureCompress, weldPrimitive } from '@gltf-transform/functions';
import { MeshoptSimplifier } from 'meshoptimizer';
import sharp from 'sharp';
import { simplifyTriangles } from '../../../extensions/lod/simplify.js';
import { drawnNodes, floats, isEmissive, summarize, triangleCount } from './inspect.mjs';
import { maxAxisScale } from './math.mjs';
import { decide, locked, matcher } from './hints.mjs';
export { decide };
import { mergeGroups } from './merge.mjs';
import { addBackers } from './backers.mjs';
import { quantizeLevel } from './quantize.mjs';
import { countFlippedFaces, rebuildNormals, removeFlippedFaces, repairNormals, shadingStats } from './normals.mjs';
import { applyMirror, mirrorIndices, mirrorPairs } from './symmetry.mjs';
import { visibleParts } from './visibility.mjs';
import { partsBounds } from './raster.mjs';

/** Names a rule can match for a mesh: the mesh's own name and every node that draws it. */
function meshNames(mesh, nodesByMesh) {
  return [mesh.getName(), ...(nodesByMesh.get(mesh) ?? []).map(n => n.getName())].filter(Boolean);
}

/** Vertex locks: vertices on edges sharper than `creaseAngleDeg`, and vertices on UV seams. Null when nothing is locked. */
export function vertexLocks(positions, indices, uvs, { creaseAngleDeg = 0, lockUVSeams = false } = {}) {
  if (!(creaseAngleDeg > 0) && !(lockUVSeams && uvs)) return null;
  const count = positions.length / 3;
  const rep = new Uint32Array(count), first = new Map(), groups = new Map();
  for (let v = 0; v < count; v++) {
    const key = `${positions[v * 3]},${positions[v * 3 + 1]},${positions[v * 3 + 2]}`;
    let r = first.get(key);
    if (r === undefined) { r = v; first.set(key, v); groups.set(v, []); }
    rep[v] = r; groups.get(r).push(v);
  }
  const lockRep = new Uint8Array(count);
  if (lockUVSeams && uvs) {
    for (const [r, members] of groups) {
      if (members.length < 2) continue;
      const u = uvs[members[0] * 2], w = uvs[members[0] * 2 + 1];
      if (members.some(m => Math.abs(uvs[m * 2] - u) > 1e-6 || Math.abs(uvs[m * 2 + 1] - w) > 1e-6)) lockRep[r] = 1;
    }
  }
  if (creaseAngleDeg > 0) {
    const cosLimit = Math.cos((creaseAngleDeg * Math.PI) / 180);
    const faceNormal = new Float32Array(indices.length);
    for (let t = 0; t < indices.length; t += 3) {
      const a = indices[t] * 3, b = indices[t + 1] * 3, c = indices[t + 2] * 3;
      const e1 = [positions[b] - positions[a], positions[b + 1] - positions[a + 1], positions[b + 2] - positions[a + 2]];
      const e2 = [positions[c] - positions[a], positions[c + 1] - positions[a + 1], positions[c + 2] - positions[a + 2]];
      const n = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]];
      const l = Math.hypot(...n) || 1;
      faceNormal[t] = n[0] / l; faceNormal[t + 1] = n[1] / l; faceNormal[t + 2] = n[2] / l;
    }
    const edges = new Map();
    for (let t = 0; t < indices.length; t += 3) for (let k = 0; k < 3; k++) {
      const p = rep[indices[t + k]], q = rep[indices[t + ((k + 1) % 3)]];
      if (p === q) continue;
      const key = p < q ? `${p}_${q}` : `${q}_${p}`;
      const list = edges.get(key);
      if (list) list.push(t); else edges.set(key, [t]);
    }
    for (const [key, faces] of edges) {
      if (faces.length !== 2) continue;
      const [f, g] = faces;
      const cos = faceNormal[f] * faceNormal[g] + faceNormal[f + 1] * faceNormal[g + 1] + faceNormal[f + 2] * faceNormal[g + 2];
      if (cos < cosLimit) { const [p, q] = key.split('_').map(Number); lockRep[p] = 1; lockRep[q] = 1; }
    }
  }
  let any = false;
  const lock = new Uint8Array(count);
  for (let v = 0; v < count; v++) if (lockRep[rep[v]]) { lock[v] = 1; any = true; }
  return any ? lock : null;
}

/** levels[].swapMaterials: { pattern: existing material name | { name, baseColorFactor?, alphaMode?, ... } }. */
function swapMaterials(doc, settings, levelSettings, log) {
  const swaps = Object.entries(levelSettings.swapMaterials ?? {});
  if (!swaps.length) return;
  const level = levelSettings.level;
  const root = doc.getRoot();
  const byName = new Map(root.listMaterials().map(m => [m.getName(), m]));
  const counts = new Map();
  for (const [pattern, target] of swaps) {
    const test = matcher(pattern);
    const targetName = typeof target === 'string' ? target : target.name;
    for (const mesh of root.listMeshes()) for (const prim of mesh.listPrimitives()) {
      const source = prim.getMaterial();
      const name = source?.getName() ?? '';
      if (!source || !test(name) || name === targetName) continue;
      if (locked(settings.lock.materials, name, level)) {
        log.conflicts.push({ message: `swapMaterials ${pattern}: ${name} is locked at LOD${level}; not swapped`, suggest: { note: 'give the material lock a toLevel below this level' } });
        continue;
      }
      let material = byName.get(targetName);
      if (!material) {
        if (typeof target === 'string') { log.conflicts.push({ message: `swapMaterials ${pattern}: material ${target} does not exist; give an object { name, baseColorFactor, ... } to create it` }); continue; }
        material = source.clone().setName(targetName);
        if (target.baseColorFactor) material.setBaseColorFactor(target.baseColorFactor);
        if (target.alphaMode) material.setAlphaMode(target.alphaMode);
        if (target.metallicFactor !== undefined) material.setMetallicFactor(target.metallicFactor);
        if (target.roughnessFactor !== undefined) material.setRoughnessFactor(target.roughnessFactor);
        if (target.emissiveFactor) material.setEmissiveFactor(target.emissiveFactor);
        if (target.dropTextures) material.setBaseColorTexture(null).setNormalTexture(null).setMetallicRoughnessTexture(null).setOcclusionTexture(null).setEmissiveTexture(null);
        byName.set(targetName, material);
      }
      prim.setMaterial(material);
      const key = `${name} -> ${targetName}`;
      counts.set(key, (counts.get(key) ?? 0) + 1);
    }
  }
  log.swapped = [...counts].map(([swap, primitives]) => ({ swap, primitives }));
}

/**
 * Simplify, drop and merge `doc` (a fresh read of LOD0) in place for `levelSettings.level`.
 * `beforeMerge(doc)` is called once the geometry is final but before merging (part silhouettes are measured there).
 * `reference: { parts0, views }` (LOD0's scene parts and the review views) lets automatic backers find see-through gaps;
 * `reserve` triangles of the level budget are kept free for them.
 */
/** Triangles (as indices) of the connected islands (vertices joined by position) with a vertex inside any of the boxes. */
function islandsTouching(positions, indices, boxes) {
  const count = positions.length / 3, parent = new Int32Array(count).map((_, i) => i);
  const find = v => { while (parent[v] !== v) { parent[v] = parent[parent[v]]; v = parent[v]; } return v; };
  const union = (a, b) => { a = find(a); b = find(b); if (a !== b) parent[a] = b; };
  const byPosition = new Map();
  for (let v = 0; v < count; v++) {
    const key = `${positions[v * 3]},${positions[v * 3 + 1]},${positions[v * 3 + 2]}`;
    const first = byPosition.get(key);
    if (first === undefined) byPosition.set(key, v); else union(v, first);
  }
  for (let t = 0; t < indices.length; t += 3) { union(indices[t], indices[t + 1]); union(indices[t], indices[t + 2]); }
  const hit = new Set();
  for (let v = 0; v < count; v++) {
    const x = positions[v * 3], y = positions[v * 3 + 1], z = positions[v * 3 + 2];
    if (boxes.some(b => x >= b.min[0] && x <= b.max[0] && y >= b.min[1] && y <= b.max[1] && z >= b.min[2] && z <= b.max[2])) hit.add(find(v));
  }
  const out = [];
  for (let t = 0; t < indices.length; t += 3) if (hit.has(find(indices[t]))) out.push(indices[t], indices[t + 1], indices[t + 2]);
  return Uint32Array.from(out);
}
/** Connected islands (vertices joined by position): island per triangle, and per island its bounds and diagonal (`size`). */
function islandBoxes(positions, indices) {
  const count = positions.length / 3, parent = new Int32Array(count).map((_, i) => i);
  const find = v => { while (parent[v] !== v) { parent[v] = parent[parent[v]]; v = parent[v]; } return v; };
  const byPosition = new Map();
  for (let v = 0; v < count; v++) {
    const key = `${positions[v * 3]},${positions[v * 3 + 1]},${positions[v * 3 + 2]}`;
    const first = byPosition.get(key);
    if (first === undefined) byPosition.set(key, v); else parent[find(v)] = find(first);
  }
  for (let t = 0; t < indices.length; t += 3) { parent[find(indices[t + 1])] = find(indices[t]); parent[find(indices[t + 2])] = find(indices[t]); }
  const id = new Map(), boxes = [], island = new Int32Array(indices.length / 3);
  for (let t = 0; t < indices.length; t += 3) {
    const r = find(indices[t]);
    let i = id.get(r);
    if (i === undefined) { i = boxes.length; id.set(r, i); boxes.push({ min: [Infinity, Infinity, Infinity], max: [-Infinity, -Infinity, -Infinity] }); }
    island[t / 3] = i;
    const b = boxes[i];
    for (let k = 0; k < 3; k++) for (let c = 0; c < 3; c++) {
      const v = positions[indices[t + k] * 3 + c];
      if (v < b.min[c]) b.min[c] = v; if (v > b.max[c]) b.max[c] = v;
    }
  }
  for (const b of boxes) b.size = Math.hypot(b.max[0] - b.min[0], b.max[1] - b.min[1], b.max[2] - b.min[2]);
  return { boxes, island };
}

/** The triangles of `indices` that are not in `part` (a subset taken from it in order). */
function without(indices, part) {
  const out = [];
  let j = 0;
  for (let t = 0; t < indices.length; t += 3) {
    if (j < part.length && indices[t] === part[j] && indices[t + 1] === part[j + 1] && indices[t + 2] === part[j + 2]) { j += 3; continue; }
    out.push(indices[t], indices[t + 1], indices[t + 2]);
  }
  return Uint32Array.from(out);
}

export async function buildLevel(doc, settings, levelSettings, { beforeMerge = null, reference = null, reserve = 0 } = {}) {
  await MeshoptSimplifier.ready;
  const level = levelSettings.level;
  const root = doc.getRoot();
  const buffer = root.listBuffers()[0] ?? doc.createBuffer();
  const log = { kept: [], dropped: [], collapsed: [], swapped: [], merged: [], conflicts: [], resistant: [], sloppy: [], protected: [], mirrored: [], rulesUsed: new Set() };

  // 0. material swaps
  swapMaterials(doc, settings, levelSettings, log);

  const nodes = drawnNodes(doc);
  const nodesByMesh = new Map();
  for (const node of nodes) { const m = node.getMesh(); nodesByMesh.set(m, [...(nodesByMesh.get(m) ?? []), node]); }

  // 1. drop plan: node -> primitives it stops drawing (rules may name a material)
  // dropHidden (levels[].dropHidden, % of a part's own area LOD0 shows from outside): layers nobody sees (the underside of
  // a closed hood, a cavity shell behind a panel) are dropped, so they cannot poke through the simplified panel above them
  let visible = null;
  if (levelSettings.dropHidden > 0 && reference?.parts0) {
    reference.visible ??= visibleParts(reference.parts0, partsBounds(reference.parts0), { up: settings.views.up });
    visible = reference.visible;
  }
  log.hidden = [];
  const dropPlan = new Map();
  for (const node of nodes) {
    const mesh = node.getMesh();
    const names = [node.getName(), mesh.getName()].filter(Boolean);
    const lockedMesh = names.some(n => locked(settings.lock.meshes, n, level));
    const lockedNode = locked(settings.lock.nodes, node.getName(), level);
    const drop = new Set();
    for (const prim of mesh.listPrimitives()) {
      const material = prim.getMaterial();
      const materialName = material?.getName() ?? '';
      const d = decide(settings, level, names, materialName);
      const seen = visible?.get(`${node.getName() || mesh.getName() || '(unnamed)'}|${materialName}`);
      if (seen && seen.area > 0 && 100 * seen.visible / seen.area < levelSettings.dropHidden && (d.dropFromLevel === null || level < d.dropFromLevel)
        && !d.keep && !d.minTriangles && d.prune !== false && !lockedMesh && !isEmissive(material) && !locked(settings.lock.materials, materialName, level)
        && !(lockedNode && mesh.listPrimitives().length === 1)) {
        drop.add(prim);
        log.hidden.push(`${names[0]}/${materialName || '(no material)'} (${round(100 * seen.visible / seen.area)}% seen)`);
        continue;
      }
      if (d.dropFromLevel === null || level < d.dropFromLevel) continue;
      d.rules.forEach(i => log.rulesUsed.add(i));
      const why = lockedMesh ? 'the mesh is locked'
        : lockedNode ? 'the node is locked (lock.nodes); it would be left without its mesh'
          : locked(settings.lock.materials, materialName, level) ? `material ${materialName} is locked`
            : settings.simplify.keepEmissive && isEmissive(material) ? 'emissive (simplify.keepEmissive)' : null;
      if (why) {
        log.conflicts.push({ message: `${names[0]}/${materialName || '(no material)'}: drop refused (${why}); kept`,
          suggest: { note: lockedNode || lockedMesh ? 'drop it later with { match, toLevel } on the lock, or remove it from the drop rule' : 'narrow the drop rule with "material", or keep it' } });
        continue;
      }
      drop.add(prim);
    }
    if (drop.size) dropPlan.set(node, drop);
  }

  // 1b. island drops (rules[].near): the islands of a primitive that sit next to another part of the same mesh, e.g. wiper
  // arms in the body's satin-black trim beside the wiper blades. Only islands no larger than maxSize x the largest island
  // they touch are taken (the cowl strip the arms rest on stays), and the closure follows island to island (arm -> pivot cap).
  for (const node of nodes) {
    const mesh = node.getMesh();
    if ((nodesByMesh.get(mesh) ?? []).length !== 1) continue;
    const names = [node.getName(), mesh.getName()].filter(Boolean);
    for (const prim of mesh.listPrimitives()) {
      if (dropPlan.get(node)?.has(prim) || prim.getMode() !== 4 || !prim.getIndices()) continue;
      const materialName = prim.getMaterial()?.getName() ?? '';
      const rules = decide(settings, level, names, materialName).islandDrops.filter(r => level >= r.dropFromLevel);
      if (!rules.length) continue;
      if (names.some(n => locked(settings.lock.meshes, n, level)) || locked(settings.lock.materials, materialName, level) || isEmissive(prim.getMaterial())) continue;
      const anchorPrims = rules.map(r => mesh.listPrimitives().filter(q => q !== prim && r.test(q.getMaterial()?.getName() ?? '') && q.getIndices()));
      if (!anchorPrims.some(list => list.length)) continue;
      const positions = floats(prim.getAttribute('POSITION')), indices = prim.getIndices().getArray();
      const own = islandBoxes(positions, indices);
      const take = new Set();
      for (const [k, r] of rules.entries()) {
        const anchors = anchorPrims[k].flatMap(q => islandBoxes(floats(q.getAttribute('POSITION')), q.getIndices().getArray()).boxes);
        if (!anchors.length) continue;
        log.rulesUsed.add(r.rule);
        const grow = (b, d) => ({ min: b.min.map(v => v - d), max: b.max.map(v => v + d) });
        const meets = (a, b) => a.min.every((v, c) => v <= b.max[c]) && b.min.every((v, c) => v <= a.max[c]);
        let frontier = anchors.map(b => grow(b, r.within));
        const limit = r.maxSize * Math.max(...anchors.map(b => b.size));
        while (frontier.length) {
          const next = [];
          own.boxes.forEach((b, i) => {
            if (take.has(i) || b.size > limit || !frontier.some(f => meets(f, b))) return;
            take.add(i); next.push(grow(b, r.within));
          });
          frontier = next;
        }
      }
      if (!take.size) continue;
      const keep = [];
      let removed = 0;
      for (let t = 0; t < indices.length; t += 3) {
        if (take.has(own.island[t / 3])) { removed++; continue; }
        keep.push(indices[t], indices[t + 1], indices[t + 2]);
      }
      log.dropped.push(`${names[0]}/${materialName || '(no material)'} (${take.size} island${take.size > 1 ? 's' : ''}, ${removed} triangles)`);
      if (!keep.length) { const drop = dropPlan.get(node) ?? new Set(); drop.add(prim); dropPlan.set(node, drop); continue; }
      prim.setIndices(prim.getIndices().clone().setArray(new (indices.constructor)(keep)));
    }
  }

  // 2. classify primitives (a primitive dropped by every node that draws it is neither simplified nor counted)
  // Error space: 'model' (default) turns the level's error into the same distance in metres for every part (a fraction of
  // the whole asset's extent), which is what the eye sees at a switch distance; 'part' keeps meshoptimizer's per-part
  // relative error (a lamp may then stray only a fraction of its own size).
  const bounds = summarize(doc, { hidden: settings.hidden }).bounds;
  const modelScale = Math.max(1e-6, ...bounds.max.map((v, i) => v - bounds.min[i]));
  const work = [];
  const setProtected = (w, on) => {
    w.keepAlive = w.lamp || on;
    w.sloppyAllowed = w.keepAlive ? false : w.d.sloppy ?? levelSettings.sloppy;
    w.flags = w.keepAlive ? settings.simplify.flags.filter(f => f !== 'Prune')
      : w.d.prune === true && !settings.simplify.flags.includes('Prune') ? [...settings.simplify.flags, 'Prune'] : settings.simplify.flags;
  };
  for (const [mesh, users] of nodesByMesh) {
    const names = meshNames(mesh, nodesByMesh);
    const lockedMesh = names.some(n => locked(settings.lock.meshes, n, level));
    for (const prim of mesh.listPrimitives()) {
      const drawnBy = users.filter(u => !dropPlan.get(u)?.has(prim));
      if (!drawnBy.length) continue;
      const material = prim.getMaterial();
      const materialName = material?.getName() ?? '';
      const label = `${names[0] ?? '(unnamed)'}|${materialName || '(no material)'}`;
      const d = decide(settings, level, names, materialName);
      d.rules.forEach(i => log.rulesUsed.add(i));
      const triangles = triangleCount(prim);
      // A level with a lamp budget (levels[].lamps) reduces the emissive parts in a pool of their own instead of keeping them whole.
      const lamp = Boolean(levelSettings.lamps) && isEmissive(material);
      const keep = lockedMesh || d.keep || (!lamp && settings.simplify.keepEmissive && isEmissive(material)) || prim.getMode() !== 4 || !triangles;
      if (lockedMesh && d.ratio !== null) log.conflicts.push(`${names[0]}: locked mesh also has a ratio rule; the lock wins (kept whole)`);
      if (keep) { log.kept.push(names[0] ?? '(unnamed)'); work.push({ prim, keep: true, triangles, instances: drawnBy.length, label }); continue; }
      weldPrimitive(prim);
      const position = prim.getAttribute('POSITION');
      const indices = prim.getIndices();
      const source = indices ? Uint32Array.from(indices.getArray()) : Uint32Array.from({ length: position.getCount() }, (_, i) => i);
      const positions = floats(position), uvs = floats(prim.getAttribute('TEXCOORD_0'));
      const scaleBias = d.ratio !== null ? 1 : d.ratioScale; // "keep more" also means "stray less"
      const worldScale = Math.max(...drawnBy.map(u => maxAxisScale(u.getWorldMatrix())));
      const partScale = Math.max(1e-6, MeshoptSimplifier.getScale(positions, 3) * worldScale);
      const space = settings.simplify.errorSpace === 'part' ? 1 : modelScale / partScale;
      const L = lamp ? levelSettings.lamps : null;
      const baseRatio = L?.ratio ?? levelSettings.ratio, baseError = L?.error ?? levelSettings.error, baseMax = L?.maxError ?? levelSettings.maxError;
      work.push({
        prim, keep: false, lamp, d, triangles: source.length / 3, instances: drawnBy.length, users: drawnBy, names, label, source, positions,
        normals: floats(prim.getAttribute('NORMAL')), uvs, lock: vertexLocks(positions, source, uvs, settings.simplify),
        partScale, ratio: d.ratio ?? baseRatio * d.ratioScale,
        error: Math.min(1, (d.error ?? baseError / scaleBias) * space),
        maxError: Math.min(1, (d.error ?? baseMax / scaleBias) * space), cache: new Map(),
        // a triangle floor (rules[].minTriangles: wheel spokes, mirror housings): never fewer than that, as a share of the source
        minRatio: d.minTriangles > 0 ? Math.min(1, d.minTriangles / Math.max(1, source.length / 3)) : 0,
        // a lamp, a rule with prune: false (mirrors) or a floor keeps every island (no Prune) and is never simplified away
        protect: d.prune === false || d.minTriangles > 0,
      });
      const w = work.at(-1);
      setProtected(w, w.protect);
    }
  }
  // prune: false reaches the islands attached to a protected primitive: a mirror's glass is one primitive, its housing
  // sits in the door's trim primitive; pruning the trim would leave the glass floating
  for (const [mesh, users] of nodesByMesh) {
    const own = work.filter(w => !w.keep && w.prim.listParents().includes(mesh));
    const shields = own.filter(w => w.protect && !w.lamp).map(w => ({ ...boxOf(w.positions), minTriangles: w.d.minTriangles }));
    if (!shields.length) continue;
    for (const w of own) {
      if (w.keepAlive) continue;
      const p = w.positions, hits = new Set();
      let inside = 0;
      for (let i = 0; i < p.length; i += 3) {
        let any = false;
        for (const b of shields) {
          if (p[i] >= b.min[0] && p[i] <= b.max[0] && p[i + 1] >= b.min[1] && p[i + 1] <= b.max[1] && p[i + 2] >= b.min[2] && p[i + 2] <= b.max[2]) { hits.add(b); any = true; }
        }
        if (any) inside++;
      }
      if (inside < 3) continue;
      setProtected(w, true);
      const floor = Math.max(0, ...[...hits].map(b => b.minTriangles));
      if (floor) w.minRatio = Math.max(w.minRatio, Math.min(1, floor / Math.max(1, w.triangles)));
      // the islands that touch the protected part (a mirror housing in the door's trim primitive, beside a long sill strip)
      // get the floor of their own: a floor on the whole primitive is met by the strip while the housing collapses
      if (!w.protect && floor) {
        const touching = islandsTouching(w.positions, w.source, [...hits]);
        if (touching.length && touching.length < w.source.length) w.shield = { indices: touching, rest: without(w.source, touching), floor };
      }
      log.protected.push(w.label);
    }
  }
  // mirrored pairs: the follower takes the leader's result, mirrored (lib/symmetry.mjs)
  if (settings.simplify.symmetry) {
    const pairs = mirrorPairs(work, { axis: settings.views.side, center: bounds.min.map((v, i) => (v + bounds.max[i]) / 2), tolerance: Math.max(2e-4, modelScale * 2e-3),
      near: settings.simplify.symmetry !== 'exact' });
    for (const [follower, pair] of pairs) {
      const L = pair.leader;
      // an exact pair shares the leader's indices, so both must be simplified alike; a near follower takes the leader's whole
      // result, so only its kind must match (a floor of 48 over 5,144 or 5,140 triangles is the same floor)
      if (follower.keepAlive !== L.keepAlive || follower.flags.join() !== L.flags.join()) continue;
      if (!pair.near && (follower.ratio !== L.ratio || follower.minRatio !== L.minRatio)) continue;
      follower.follow = pair;
      log.mirrored.push(`${follower.label} = ${L.label}${pair.near ? ' (near)' : ''}`);
    }
  }

  // 3. simplify, fitting the triangle budget
  const s = settings.simplify;
  const FLOOR = 0.002;
  // "resistant": could not get near its target and kept over a third of its triangles (cavity shells, many small pieces)
  const resists = (w, out, target) => w.triangles > Math.max(s.keepBelow, 24) && out > Math.max(2 * target, s.keepBelow) && out >= 0.35 * w.triangles;
  const simplifyOne = (w, ratio, error, sloppy) => {
    const key = `${ratio.toPrecision(4)}|${error.toPrecision(4)}|${sloppy}`;
    let hit = w.cache.get(key);
    if (hit) return hit;
    const reduce = (indices, r) => simplifyTriangles(MeshoptSimplifier, {
      positions: w.positions, normals: w.normals, uvs: w.uvs, indices, ratio: r, error,
      normalWeight: s.normalWeight, uvWeight: s.uvWeight, lockBorder: s.lockBorder, keepBelow: s.keepBelow, flags: w.flags ?? s.flags,
      weldPositions: s.weldPositions, corners: s.corners, creaseDeg: levelSettings.creaseNormalsDeg || 40, vertexLock: w.lock,
    });
    let result;
    if (w.shield) { // the shielded islands at their own floor, the rest at the ratio
      const a = reduce(w.shield.rest, ratio), b = reduce(w.shield.indices, Math.max(ratio, Math.min(1, w.shield.floor / (w.shield.indices.length / 3))));
      const indices = new Uint32Array(a.indices.length + b.indices.length);
      indices.set(a.indices); indices.set(b.indices, a.indices.length);
      result = { indices, error: Math.max(a.error, b.error) };
    } else result = reduce(w.source, ratio);
    hit = { indices: result.indices, error: result.error, sloppy: false };
    if (w.keepAlive && hit.indices.length < 3) hit = { indices: w.source, error: 0, sloppy: false };
    const target = Math.max(1, Math.floor(w.triangles * ratio));
    // sloppy fallback for primitives the attribute-aware pass cannot reduce: positions only, vertices kept (index-only)
    if (sloppy && resists(w, hit.indices.length / 3, target)) {
      const [indices, err] = MeshoptSimplifier.simplifySloppy(w.source, w.positions, 3, w.lock, Math.min(w.source.length, Math.max(8, target) * 3), error);
      if (indices.length >= 3 && indices.length < hit.indices.length) hit = { indices, error: err, sloppy: true };
    }
    w.cache.set(key, hit);
    return hit;
  };
  let pool = work, fixed = 0;
  const run = (scale, errorScale, sloppy) => {
    let total = fixed;
    for (const w of pool) {
      if (w.keep) { total += w.triangles * w.instances; continue; }
      if (w.follow) { // a mirror partner: the leader (earlier in the pool) already ran at this scale
        const L = w.follow.leader;
        w.result = L.result; w.resultError = L.resultError; w.usedSloppy = L.usedSloppy; w.target = L.target; w.out = L.out;
        total += w.out * w.instances;
        continue;
      }
      const ratio = Math.min(1, Math.max(FLOOR, w.ratio * scale, w.minRatio));
      const error = Math.min(w.maxError, w.error * errorScale);
      let hit = simplifyOne(w, ratio, error, sloppy && w.sloppyAllowed !== false);
      // a floor is a floor: meshoptimizer may land a few triangles under its target, so ask for a little more
      const least = Math.round(w.minRatio * w.triangles);
      for (let r = ratio, k = 0; hit.indices.length / 3 < least && r < 1 && k < 4; k++) {
        r = Math.min(1, r * 1.1 + 1 / w.triangles);
        hit = simplifyOne(w, r, error, sloppy && w.sloppyAllowed !== false);
      }
      w.result = hit.indices; w.resultError = hit.error; w.usedSloppy = hit.sloppy; w.target = Math.max(1, Math.floor(w.triangles * ratio));
      w.out = hit.indices.length / 3;
      total += w.out * w.instances;
    }
    return total;
  };
  const fit = budget => {
    let scale = 1, errorScale = 1, sloppy = false, iterations = 1, phase = 'none';
    let total = run(scale, errorScale, sloppy);
    if (budget && total > budget) {
      // the floor is where every ratio bottoms out
      const minScale = Math.min(1, FLOOR / Math.max(FLOOR, ...pool.filter(w => !w.keep).map(w => w.ratio)));
      const maxScale = Math.max(1, ...pool.filter(w => !w.keep).map(w => w.maxError / Math.max(1e-9, w.error)));
      if (levelSettings.fit !== 'ratio') {
        // error-balanced: every ratio at the floor, one error bound for all parts (in model space the same distance in metres),
        // the smallest that fits; a flat panel then gives up its triangles before a wheel's spokes or a mirror's housing
        phase = 'error';
        scale = minScale;
        const fits = (e, sl) => { iterations++; return run(scale, e, sl) <= budget; };
        let lo = Math.log(1e-3), hi = Math.log(maxScale);
        if (!fits(maxScale, false)) {
          sloppy = levelSettings.sloppy !== false; phase = sloppy ? 'error+sloppy' : 'error';
          if (!sloppy || !fits(maxScale, true)) lo = hi;
        }
        if (fits(Math.exp(lo), sloppy)) hi = lo;
        for (let k = 0; k < 12 && hi - lo > 0.02; k++) { const mid = (lo + hi) / 2; if (fits(Math.exp(mid), sloppy)) hi = mid; else lo = mid; }
        errorScale = Math.exp(hi);
        total = run(scale, errorScale, sloppy);
        return { budget: budget ?? null, phase, ratioScale: round(scale), errorScale: round(errorScale), sloppy, iterations, triangles: total };
      }
      // (a) the ratio scale: largest scale that fits, log-space bisection
      let lo = Math.log(minScale), hi = 0;
      const atFloor = run(minScale, 1, false); iterations++;
      phase = 'ratio';
      if (atFloor <= budget) {
        for (let k = 0; k < 9; k++, iterations++) { const mid = (lo + hi) / 2; if (run(Math.exp(mid), 1, false) <= budget) lo = mid; else hi = mid; }
        scale = Math.exp(lo);
      } else {
        // (b) sloppy fallback on resistant primitives, at the ratio floor
        scale = minScale; sloppy = levelSettings.sloppy !== false; phase = sloppy ? 'sloppy' : 'ratio';
        if (sloppy && run(scale, 1, true) <= budget) {
          // back the ratio scale off again as far as the budget allows
          let lo2 = Math.log(minScale), hi2 = 0;
          for (let k = 0; k < 9; k++, iterations++) { const mid = (lo2 + hi2) / 2; if (run(Math.exp(mid), 1, true) <= budget) lo2 = mid; else hi2 = mid; }
          scale = Math.exp(lo2);
        } else {
          // (c) the error bound, up to maxError
          phase = 'error';
          if (run(scale, maxScale, sloppy) <= budget) {
            let lo3 = 0, hi3 = Math.log(maxScale);
            for (let k = 0; k < 8; k++, iterations++) { const mid = (lo3 + hi3) / 2; if (run(scale, Math.exp(mid), sloppy) <= budget) hi3 = mid; else lo3 = mid; }
            errorScale = Math.exp(hi3);
          } else errorScale = maxScale;
        }
      }
      total = run(scale, errorScale, sloppy);
    }
    return { budget: budget ?? null, phase, ratioScale: round(scale), errorScale: round(errorScale), sloppy, iterations, triangles: total };
  };
  // the lamp pool first (its own budget), then everything else under what is left of the level budget
  let lampFit = null;
  if (levelSettings.lamps) {
    pool = work.filter(w => w.lamp); fixed = 0;
    lampFit = fit(levelSettings.lamps.maxTriangles);
    fixed = lampFit.triangles;
  }
  pool = work.filter(w => !w.lamp);
  const budget = levelSettings.maxTriangles ? Math.max(1, levelSettings.maxTriangles - reserve) : levelSettings.maxTriangles;
  const mainFit = fit(budget);
  const total = mainFit.triangles;

  // primitives the simplifier could not bring near their target (what a budget miss is made of)
  log.resistant = work.filter(w => !w.keep && !w.usedSloppy && resists(w, w.out, w.target))
    .map(w => ({ part: w.label, triangles: w.triangles, reached: w.out, target: w.target, excess: (w.out - w.target) * w.instances }))
    .sort((a, b) => b.excess - a.excess).slice(0, 8);
  log.sloppy = work.filter(w => w.usedSloppy).map(w => w.label);
  log.contributors = work.map(w => ({ part: w.label, triangles: (w.keep ? w.triangles : w.out) * w.instances, kept: w.keep }))
    .sort((a, b) => b.triangles - a.triangles).slice(0, 6);

  // 4. write the indices back; a primitive simplified to nothing is removed, never written empty
  let errWeighted = 0, errTris = 0, maxRel = 0, maxM = 0;
  const normalsLog = { maxDeg: levelSettings.repairNormalsDeg ?? 0, creaseDeg: levelSettings.creaseNormalsDeg ?? 0, vertices: 0, repaired: 0, split: 0, flipsRemoved: 0 };
  const emptied = new Set(), nearFollowers = [];
  for (const w of work) {
    if (w.keep || !w.result || w.result === w.follow?.leader.source || w.result === w.source) continue;
    if (w.follow && !w.follow.near) w.result = mirrorIndices(w.result, w.follow);
    const rel = w.resultError ?? 0;
    if (w.out === 0) {
      for (const mesh of w.prim.listParents().filter(p => p.propertyType === 'Mesh')) { mesh.removePrimitive(w.prim); emptied.add(mesh); }
      w.prim.dispose();
      log.collapsed.push(w.label);
      continue;
    }
    if (w.follow?.near) { nearFollowers.push(w); continue; } // after its leader is final (below)
    const array = w.positions.length / 3 > 65535 ? Uint32Array.from(w.result) : Uint16Array.from(w.result);
    w.prim.setIndices(doc.createAccessor().setType('SCALAR').setArray(array).setBuffer(buffer));
    compactPrimitive(w.prim);
    // faces a collapse folded over (they point against the smooth surface their corners came from) are removed
    // (not where the source itself has them: normals authored against the winding)
    if (!w.normals || countFlippedFaces(w.positions, w.normals, w.source) <= Math.max(1, 0.01 * w.triangles)) normalsLog.flipsRemoved += removeFlippedFaces(w.prim);
    // kept vertices whose authored normal no longer matches the coarser faces round them (streaks across long triangles):
    // regrouped by crease angle, split at folds (rebuildNormals); creaseNormalsDeg 0 keeps the older group-average repair
    if (levelSettings.repairNormalsDeg > 0) {
      const fixed = levelSettings.creaseNormalsDeg > 0
        ? rebuildNormals(w.prim, { keepDeg: levelSettings.repairNormalsDeg, creaseDeg: levelSettings.creaseNormalsDeg, clamp: levelSettings.normals === 'clamp' }) ?? repairNormals(w.prim, { maxDeg: levelSettings.repairNormalsDeg })
        : repairNormals(w.prim, { maxDeg: levelSettings.repairNormalsDeg });
      if (fixed) { normalsLog.vertices += fixed.vertices; normalsLog.repaired += fixed.repaired; normalsLog.split += fixed.split ?? 0; }
    }
    // relative error x the primitive's world extent (largest world scale of the nodes drawing it) = metres
    const metres = rel * w.partScale;
    maxRel = Math.max(maxRel, rel); maxM = Math.max(maxM, metres);
    errWeighted += rel * w.triangles; errTris += w.triangles;
  }
  // near mirror pairs: the follower becomes the leader's final primitive, mirrored (exactly symmetric left and right)
  for (const w of nearFollowers) {
    if (w.follow.leader.prim.isDisposed?.() || !w.follow.leader.prim.getIndices()) continue;
    applyMirror(doc, w, w.follow.leader, w.follow);
    const rel = w.resultError ?? 0;
    maxRel = Math.max(maxRel, rel); maxM = Math.max(maxM, rel * w.partScale);
    errWeighted += rel * w.triangles; errTris += w.triangles;
  }
  log.normals = normalsLog;
  // shading of what was simplified: area whose vertex normal is over 60 degrees off its face (streaks, crumpled panels)
  // and faces turned against their own normals (dark flecks)
  let area = 0, offArea = 0, inverted = 0;
  for (const w of work) {
    if (w.keep || !w.out || w.prim.isDisposed?.()) continue;
    const normal = w.prim.getAttribute('NORMAL'), indices = w.prim.getIndices();
    if (!normal || !indices || normal.getComponentType() !== 5126) continue;
    const stats = shadingStats(floats(w.prim.getAttribute('POSITION')), normal.getArray(), indices.getArray());
    area += stats.area; offArea += stats.offArea; inverted += stats.inverted;
  }
  log.shading = { normalOff60Pct: round(area ? 100 * offArea / area : 0), inverted };
  log.error = { maxRel: round(maxRel), meanRel: round(errTris ? errWeighted / errTris : 0), maxM: round(maxM) };
  log.fit = { ...mainFit, triangles: total, ...(reserve ? { reserved: reserve } : {}), ...(lampFit ? { lamps: lampFit } : {}) };

  // 5. drops, then nodes left with nothing to draw
  const disposeIfEmpty = node => {
    if (!node.listChildren().length && !locked(settings.lock.nodes, node.getName(), level)) node.dispose();
  };
  for (const [node, prims] of dropPlan) {
    const mesh = node.getMesh();
    if (!mesh) continue;
    const remaining = mesh.listPrimitives().filter(p => !prims.has(p));
    if (!remaining.length) {
      node.setMesh(null);
      log.dropped.push(node.getName() || mesh.getName() || '(unnamed)');
      disposeIfEmpty(node);
      continue;
    }
    const gone = mesh.listPrimitives().filter(p => prims.has(p));
    if (!gone.length) continue;
    for (const prim of gone) log.dropped.push(`${node.getName() || mesh.getName() || '(unnamed)'}/${prim.getMaterial()?.getName() ?? '(no material)'}`);
    if ((nodesByMesh.get(mesh) ?? []).length > 1) {
      // shared mesh: this node gets its own mesh with the remaining primitives
      const own = doc.createMesh(mesh.getName());
      for (const prim of remaining) own.addPrimitive(prim);
      node.setMesh(own);
    } else for (const prim of gone) { mesh.removePrimitive(prim); if (!prim.listParents().some(p => p.propertyType === 'Mesh')) prim.dispose(); }
  }
  for (const mesh of emptied) {
    if (mesh.listPrimitives().length) continue;
    for (const node of nodesByMesh.get(mesh) ?? []) {
      if (node.getMesh() !== mesh) continue;
      node.setMesh(null);
      disposeIfEmpty(node);
    }
  }

  // 5b. backers, inside the shell, behind the gaps this level opened
  log.backers = settings.backers?.length ? addBackers(doc, settings, level, reference ?? {}) : [];

  if (beforeMerge) await beforeMerge(doc);

  // 6. merge
  log.merged = mergeGroups(doc, settings, level, log.conflicts);

  // 7. prune, textures
  await doc.transform(prune({ keepLeaves: true, keepAttributes: true, keepIndices: true, keepSolidTextures: true, keepExtras: true }));
  if (levelSettings.textureSize > 0 && root.listTextures().length) {
    await doc.transform(textureCompress({ encoder: sharp, resize: [levelSettings.textureSize, levelSettings.textureSize] }));
  }
  // 8. quantize (last: merging and pruning work on float attributes)
  log.quantized = levelSettings.quantize ? quantizeLevel(doc, settings, level, levelSettings.quantize) : null;
  log.rulesUsed = [...log.rulesUsed].sort((a, b) => a - b);
  log.kept = [...new Set(log.kept)];
  return log;
}

const round = v => Math.round(v * 1e6) / 1e6;

/** Local-space bounds of a position array, grown by 10 % of its size plus 5 mm (what counts as touching it). */
function boxOf(p) {
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  for (let i = 0; i < p.length; i += 3) for (let c = 0; c < 3; c++) { if (p[i + c] < min[c]) min[c] = p[i + c]; if (p[i + c] > max[c]) max[c] = p[i + c]; }
  const pad = c => (max[c] - min[c]) * 0.1 + 0.005;
  return { min: min.map((v, c) => v - pad(c)), max: max.map((v, c) => v + pad(c)) };
}
