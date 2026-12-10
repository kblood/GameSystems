// Builds one LOD level from the LOD0 document, steered by resolved hints (lib/hints.mjs):
//   1. per primitive: keep (locked mesh, `keep` rule, emissive with keepEmissive, non-triangles) or simplify with
//      meshoptimizer's attribute-aware simplifier (extensions/lod/simplify.js) at the level ratio x rule scale, under the
//      level's error bound; crease edges and UV seams can be locked vertex by vertex;
//   2. if the level has a triangle budget, the ratios shrink (and the error bound grows, up to maxError) until it fits;
//   3. `dropFromLevel` rules take meshes off their nodes;
//   4. merge groups join static parts that share (or are given) a material into one primitive per pivot (lib/merge.mjs);
//   5. unused materials / accessors are pruned, textures resized to the level's textureSize.
// The node hierarchy, names and transforms are never changed except by merging (which only removes merged leaves).
// Every level starts from LOD0, so errors do not accumulate.
import { compactPrimitive, prune, textureCompress, weldPrimitive } from '@gltf-transform/functions';
import { MeshoptSimplifier } from 'meshoptimizer';
import sharp from 'sharp';
import { simplifyTriangles } from '../../../extensions/lod/simplify.js';
import { drawnNodes, floats, isEmissive, triangleCount } from './inspect.mjs';
import { locked } from './hints.mjs';
import { mergeGroups } from './merge.mjs';

/** Names a rule can match for a mesh: the mesh's own name and every node that draws it. */
function meshNames(mesh, nodesByMesh) {
  return [mesh.getName(), ...(nodesByMesh.get(mesh) ?? []).map(n => n.getName())].filter(Boolean);
}

/** The rules that apply to (names, material) at `level`, folded in order (later rules win field by field). */
export function decide(settings, level, names, materialName) {
  const out = { keep: false, ratio: null, ratioScale: 1, error: null, dropFromLevel: null, rules: [] };
  for (const rule of settings.rules) {
    if (rule.levels && !rule.levels.includes(level)) continue;
    const nameHit = rule.matchName ? names.some(rule.matchName) : true;
    const materialHit = rule.matchMaterial ? rule.matchMaterial(materialName) : true;
    if (!nameHit || !materialHit) continue;
    out.rules.push(rule.index);
    if (rule.keep !== undefined) out.keep = rule.keep;
    if (rule.ratio !== undefined) { out.ratio = rule.ratio; out.ratioScale = 1; }
    if (rule.ratioScale !== undefined) out.ratioScale = rule.ratioScale;
    if (rule.error !== undefined) out.error = rule.error;
    if (rule.dropFromLevel !== undefined) out.dropFromLevel = rule.dropFromLevel;
  }
  return out;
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

/**
 * Simplify, drop and merge `doc` (a fresh read of LOD0) in place for `levelSettings.level`.
 * `beforeMerge(doc)` is called once the geometry is final but before merging (part silhouettes are measured there).
 */
export async function buildLevel(doc, settings, levelSettings, { beforeMerge = null } = {}) {
  await MeshoptSimplifier.ready;
  const level = levelSettings.level;
  const root = doc.getRoot();
  const buffer = root.listBuffers()[0] ?? doc.createBuffer();
  const nodes = drawnNodes(doc);
  const nodesByMesh = new Map();
  for (const node of nodes) { const m = node.getMesh(); nodesByMesh.set(m, [...(nodesByMesh.get(m) ?? []), node]); }
  const log = { kept: [], dropped: [], merged: [], conflicts: [], rulesUsed: new Set() };

  // 1. classify primitives
  const work = [];
  for (const [mesh, users] of nodesByMesh) {
    const names = meshNames(mesh, nodesByMesh);
    const lockedMesh = names.some(n => locked(settings.lock.meshes, n, level));
    for (const prim of mesh.listPrimitives()) {
      const material = prim.getMaterial();
      const materialName = material?.getName() ?? '';
      const d = decide(settings, level, names, materialName);
      d.rules.forEach(i => log.rulesUsed.add(i));
      const triangles = triangleCount(prim);
      const keep = lockedMesh || d.keep || (settings.simplify.keepEmissive && isEmissive(material)) || prim.getMode() !== 4 || !triangles;
      if (lockedMesh && d.ratio !== null) log.conflicts.push(`${names[0]}: locked mesh also has a ratio rule; the lock wins (kept whole)`);
      if (keep) { log.kept.push(names[0] ?? '(unnamed)'); work.push({ prim, keep: true, triangles, instances: users.length }); continue; }
      weldPrimitive(prim);
      const position = prim.getAttribute('POSITION');
      const indices = prim.getIndices();
      const source = indices ? Uint32Array.from(indices.getArray()) : Uint32Array.from({ length: position.getCount() }, (_, i) => i);
      const positions = floats(position), uvs = floats(prim.getAttribute('TEXCOORD_0'));
      work.push({
        prim, keep: false, triangles: source.length / 3, instances: users.length, names, source, positions,
        normals: floats(prim.getAttribute('NORMAL')), uvs, lock: vertexLocks(positions, source, uvs, settings.simplify),
        ratio: d.ratio ?? levelSettings.ratio * d.ratioScale, error: d.error ?? levelSettings.error,
      });
    }
  }

  // 2. simplify, fitting the triangle budget
  const s = settings.simplify;
  const run = (scale, errorScale) => {
    let total = 0;
    for (const w of work) {
      if (w.keep) { total += w.triangles * w.instances; continue; }
      const ratio = Math.min(1, Math.max(0.002, w.ratio * scale));
      const error = Math.min(levelSettings.maxError, w.error * errorScale);
      const result = simplifyTriangles(MeshoptSimplifier, {
        positions: w.positions, normals: w.normals, uvs: w.uvs, indices: w.source, ratio, error,
        normalWeight: s.normalWeight, uvWeight: s.uvWeight, lockBorder: s.lockBorder, keepBelow: s.keepBelow, flags: s.flags,
        weldPositions: s.weldPositions, vertexLock: w.lock,
      });
      w.result = result.indices; w.resultError = result.error;
      w.out = result.indices.length / 3;
      total += w.out * w.instances;
    }
    return total;
  };
  let scale = 1, errorScale = 1, total = run(scale, errorScale), iterations = 1;
  const budget = levelSettings.maxTriangles;
  if (budget && total > budget) {
    let last = total;
    for (; iterations < 10 && total > budget; iterations++) {
      const fixed = work.filter(w => w.keep).reduce((a, w) => a + w.triangles * w.instances, 0);
      const flexible = total - fixed;
      if (budget - fixed <= 0 || flexible <= 0) break;
      scale *= Math.max(0.05, ((budget - fixed) / flexible) * 0.97);
      if (iterations > 1 && last - total < last * 0.03) errorScale = Math.min(errorScale * 2, levelSettings.maxError / Math.max(1e-9, levelSettings.error));
      last = total;
      total = run(scale, errorScale);
    }
  }
  // write the indices back
  let errWeighted = 0, errTris = 0, maxRel = 0, maxM = 0;
  for (const w of work) {
    if (w.keep || !w.result || w.result === w.source) continue;
    const array = w.positions.length / 3 > 65535 ? Uint32Array.from(w.result) : Uint16Array.from(w.result);
    w.prim.setIndices(doc.createAccessor().setType('SCALAR').setArray(array).setBuffer(buffer));
    compactPrimitive(w.prim);
    const rel = w.resultError ?? 0;
    const metres = rel * MeshoptSimplifier.getScale(w.positions, 3);
    maxRel = Math.max(maxRel, rel); maxM = Math.max(maxM, metres);
    errWeighted += rel * w.triangles; errTris += w.triangles;
  }
  log.error = { maxRel: round(maxRel), meanRel: round(errTris ? errWeighted / errTris : 0), maxM: round(maxM) };
  log.fit = { budget: budget ?? null, ratioScale: round(scale), errorScale: round(errorScale), iterations, triangles: total };

  // 3. drop
  for (const node of nodes) {
    const mesh = node.getMesh();
    if (!mesh) continue;
    const names = [node.getName(), mesh.getName()].filter(Boolean);
    const d = decide(settings, level, names, '');
    if (d.dropFromLevel === null || level < d.dropFromLevel) continue;
    if (names.some(n => locked(settings.lock.meshes, n, level))) { log.conflicts.push(`${names[0]}: drop rule on a locked mesh; kept`); continue; }
    node.setMesh(null);
    log.dropped.push(node.getName() || mesh.getName() || '(unnamed)');
    if (!node.listChildren().length && !locked(settings.lock.nodes, node.getName(), level)) node.dispose();
  }

  if (beforeMerge) await beforeMerge(doc);

  // 4. merge
  log.merged = mergeGroups(doc, settings, level, log.conflicts);

  // 5. prune, textures
  await doc.transform(prune({ keepLeaves: true, keepAttributes: true, keepIndices: true, keepSolidTextures: true, keepExtras: true }));
  if (levelSettings.textureSize > 0 && root.listTextures().length) {
    await doc.transform(textureCompress({ encoder: sharp, resize: [levelSettings.textureSize, levelSettings.textureSize] }));
  }
  log.rulesUsed = [...log.rulesUsed].sort((a, b) => a - b);
  log.kept = [...new Set(log.kept)];
  return log;
}

const round = v => Math.round(v * 1e6) / 1e6;
