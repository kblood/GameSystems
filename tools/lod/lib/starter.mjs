// `lod-kit hints <lod0.glb>`: a starter hints file written from what the asset contains, so the hand-holding starts
// from the asset's real names instead of a blank file. It picks a preset (vehicle when carkit pivots are present),
// lists the locks that preset would apply and the names it found, and proposes merge groups for materials used by
// several static parts.

import { join } from 'node:path';
import { PRESET_DIR, loadHints, resolveHints, locked } from './hints.mjs';
import { drawnNodes, getIO, isEmissive, summarize } from './inspect.mjs';

export async function starterHints(input, { preset } = {}) {
  const io = await getIO();
  const doc = await io.read(input);
  const summary = summarize(doc);
  const names = summary.nodes.map(n => n.name);
  const chosen = preset ?? (names.some(n => /^Door_(FL|FR)$/.test(n)) && names.some(n => /^Wheel_(FL|FR|RL|RR)$/.test(n)) ? 'vehicle'
    : doc.getRoot().listSkins().length ? 'person' : 'prop');
  const settings = resolveHints(loadHints(join(PRESET_DIR, `${chosen}.lod.json`)).raw);
  const lockedNodes = names.filter(n => locked(settings.lock.nodes, n, 1));
  const lockedMaterials = summary.materials.filter(m => locked(settings.lock.materials, m, 1));
  const emissive = summary.materialRecords.filter(m => m.emissive && m.used).map(m => m.name);
  // static leaves per material: merge candidates
  const perMaterial = new Map();
  for (const node of drawnNodes(doc)) {
    if (node.listChildren().length || node.getSkin() || locked(settings.lock.nodes, node.getName(), 1)) continue;
    for (const prim of node.getMesh().listPrimitives()) {
      const m = prim.getMaterial();
      const name = m?.getName() ?? '';
      if (!m || isEmissive(m) || m.getAlphaMode() === 'BLEND' || locked(settings.lock.materials, name, 1) || settings.merge.never(name)) continue;
      perMaterial.set(name, (perMaterial.get(name) ?? new Set()).add(node.getName()));
    }
  }
  const groups = [...perMaterial.entries()].filter(([, nodes]) => nodes.size >= 3)
    .map(([material, nodes]) => ({ name: `Merged_${material.replace(/[^\w.-]/g, '_')}`, match: [...nodes].slice(0, 24), fromLevel: 1 }));
  const unmatchedDrop = settings.rules.filter(r => r.dropFromLevel && !names.some(n => r.matchName?.(n)));
  return {
    $schema: 'https://github.com/kblood/GameSystems/tools/lod/hints.schema.json',
    extends: chosen,
    notes: `starter from ${summary.triangles} triangles / ${summary.primitives} draws. Preset ${chosen} locks ${lockedNodes.length} node(s) here ` +
      `and ${lockedMaterials.length} material(s) (${lockedMaterials.join(', ') || 'none'}); emissive: ${emissive.join(', ') || 'none'}. ` +
      `${unmatchedDrop.length ? `${unmatchedDrop.length} preset drop rule(s) match nothing here. ` : ''}Delete what you do not need.`,
    levels: settings.levels.map(l => ({ ...(l.maxTriangles ? { maxTriangles: l.maxTriangles } : { ratio: l.ratio }), ...(l.showFromM ? { showFromM: l.showFromM } : {}) })),
    lock: { nodes: [], materials: [] },
    rules: [],
    ...(groups.length ? { merge: { groups } } : {}),
  };
}


