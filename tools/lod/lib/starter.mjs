// `lod-kit hints <lod0.glb>`: a starter hints file written from what the asset contains, so the hand-holding starts
// from the asset's real names instead of a blank file. It picks a preset (vehicle when carkit pivots are present),
// lists the locks that preset would apply and the names it found, and proposes merge groups that actually cut draw
// calls: materials that look alike (base colour, metal / dielectric, roughness) are clustered, and each cluster becomes
// a group with a target `material` (the cluster's biggest), so parts with different materials under one pivot can join.
// Tight clusters (near-identical look) merge from LOD1; loose ones (same colour family) from LOD2.

import { join } from 'node:path';
import { PRESET_DIR, loadHints, resolveHints, locked } from './hints.mjs';
import { drawnNodes, getIO, isEmissive, summarize, triangleCount } from './inspect.mjs';

const SCHEMA_URL = 'https://raw.githubusercontent.com/kblood/GameSystems/main/tools/lod/hints.schema.json';

/** Look of a material for clustering: linear base colour, metal class, roughness, texture identity. */
function lookOf(material) {
  const c = material.getBaseColorFactor();
  return { color: c.slice(0, 3), metal: material.getMetallicFactor() >= 0.5, roughness: material.getRoughnessFactor(),
    texture: material.getBaseColorTexture() ?? null };
}

function similar(a, b, { colour, roughness }) {
  if (a.metal !== b.metal || a.texture !== b.texture) return false;
  const d = Math.hypot(a.color[0] - b.color[0], a.color[1] - b.color[1], a.color[2] - b.color[2]);
  return d <= colour && Math.abs(a.roughness - b.roughness) <= roughness;
}

/** Greedy clusters, biggest material first: [{ target, members: [names] }] with two or more members. */
function cluster(stats, tolerance) {
  const seeds = [];
  for (const entry of [...stats.values()].sort((a, b) => b.triangles - a.triangles)) {
    const seed = seeds.find(s => similar(s.look, entry.look, tolerance));
    if (seed) seed.members.push(entry.name); else seeds.push({ target: entry.name, look: entry.look, members: [entry.name] });
  }
  return seeds.filter(s => s.members.length >= 2);
}

const safe = name => name.replace(/[^\w.-]/g, '_');

export async function starterHints(input, { preset } = {}) {
  const io = await getIO();
  const doc = await io.read(input);
  const summary = summarize(doc);
  const names = summary.nodes.map(n => n.name).filter(Boolean);
  const chosen = preset ?? (names.some(n => /^Door_(FL|FR)$/.test(n)) && names.some(n => /^Wheel_(FL|FR|RL|RR)$/.test(n)) ? 'vehicle'
    : doc.getRoot().listSkins().length ? 'person' : 'prop');
  const settings = resolveHints(loadHints(join(PRESET_DIR, `${chosen}.lod.json`)).raw);
  const lockedNodes = names.filter(n => locked(settings.lock.nodes, n, 1));
  const lockedMaterials = summary.materials.filter(m => locked(settings.lock.materials, m, 1));
  const emissive = summary.materialRecords.filter(m => m.emissive && m.used).map(m => m.name);

  // mergeable materials on static parts, with their triangle weight
  const stats = new Map();
  for (const node of drawnNodes(doc)) {
    if (node.getSkin() || locked(settings.lock.nodes, node.getName(), 1) || locked(settings.lock.meshes, node.getName(), 1)) continue;
    for (const prim of node.getMesh().listPrimitives()) {
      const m = prim.getMaterial();
      const name = m?.getName() ?? '';
      if (!m || !name || isEmissive(m) || m.getAlphaMode() === 'BLEND' || locked(settings.lock.materials, name, 1) || settings.merge.never(name) ||
        settings.hidden(name)) continue;
      const entry = stats.get(name) ?? { name, look: lookOf(m), triangles: 0 };
      entry.triangles += triangleCount(prim);
      stats.set(name, entry);
    }
  }
  // loose groups first: at LOD2 they claim before the tight LOD1 groups (groups take primitives in order)
  const loose = cluster(stats, { colour: 0.12, roughness: 1 });
  const tight = cluster(stats, { colour: 0.04, roughness: 0.2 });
  const groups = [
    ...loose.map(c => ({ name: `Merge2_${safe(c.target)}`, materials: c.members, material: c.target, fromLevel: 2 })),
    ...tight.map(c => ({ name: `Merge1_${safe(c.target)}`, materials: c.members, material: c.target, fromLevel: 1 })),
  ];
  const unmatchedDrop = settings.rules.filter(r => r.dropFromLevel && !names.some(n => r.matchName?.(n)));
  return {
    $schema: SCHEMA_URL,
    extends: chosen,
    notes: `starter from ${summary.triangles} triangles / ${summary.primitives} draws. Preset ${chosen} locks ${lockedNodes.length} node(s) here ` +
      `and ${lockedMaterials.length} material(s) (${lockedMaterials.join(', ') || 'none'}); emissive: ${emissive.join(', ') || 'none'}. ` +
      `${unmatchedDrop.length ? `${unmatchedDrop.length} preset drop rule(s) match nothing here. ` : ''}` +
      `Merge groups: ${tight.length} look-alike material cluster(s) from LOD1, ${loose.length} colour-family cluster(s) from LOD2, each onto its biggest material. Delete what you do not need.`,
    levels: settings.levels.map(l => ({ ...(l.maxTriangles ? { maxTriangles: l.maxTriangles } : { ratio: l.ratio }), ...(l.showFromM ? { showFromM: l.showFromM } : {}) })),
    lock: { nodes: [], materials: [] },
    rules: [],
    ...(groups.length ? { merge: { groups } } : {}),
  };
}
