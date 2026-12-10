// Hard checks across the levels. Each returns { id, level, ok, detail }; any failure makes the CLI exit 2.
import { boundsDriftPct } from './inspect.mjs';
import { locked } from './hints.mjs';

const close = (a, b, eps) => a.length === b.length && a.every((v, i) => Math.abs(v - b[i]) <= eps * Math.max(1, Math.abs(v)));

/**
 * levels: [{ level, summary, validation, digests: Map(name -> mesh digest) }] with LOD0 first.
 * settings: resolved hints.
 */
export function runChecks(levels, settings) {
  const out = [];
  const add = (id, level, ok, detail = null) => out.push({ id, level, ok: Boolean(ok), detail });
  const c = settings.checks;
  const lod0 = levels[0].summary;
  const byName = summary => {
    const map = new Map();
    for (const record of summary.nodes) { if (!map.has(record.name)) map.set(record.name, []); map.get(record.name).push(record); }
    return map;
  };
  const nodes0 = byName(lod0);
  for (let i = 1; i < levels.length; i++) {
    const { level, summary, validation } = levels[i];
    const previous = levels[i - 1].summary;
    if (c.requireValid) add('valid', level, validation.valid, validation.valid ? null : `${validation.errors} validator error(s): ${validation.messages.join(' | ')}`);
    if (c.strictDecrease) add('trianglesDecrease', level, summary.triangles < previous.triangles, `${previous.triangles} -> ${summary.triangles}`);
    const budget = settings.levels[level - 1]?.maxTriangles;
    if (budget) add('triangleBudget', level, summary.triangles <= budget, `${summary.triangles} / ${budget}`);
    const drawBudget = settings.levels[level - 1]?.maxPrimitives;
    if (drawBudget) add('drawCallBudget', level, summary.primitives <= drawBudget, `${summary.primitives} / ${drawBudget}`);
    if (c.drawCallsNotHigher) add('drawCallsNotHigher', level, summary.primitives <= previous.primitives, `${previous.primitives} -> ${summary.primitives}`);
    const drift = boundsDriftPct(lod0.bounds, summary.bounds);
    add('boundsDrift', level, drift <= c.boundsDriftPct, `${drift.toFixed(2)}% (limit ${c.boundsDriftPct}%)`);

    // locked nodes: same name, parent and transform as LOD0
    const nodesN = byName(summary);
    const problems = [];
    let lockedCount = 0;
    for (const [name, records] of nodes0) {
      if (!locked(settings.lock.nodes, name, level)) continue;
      const others = nodesN.get(name) ?? [];
      records.forEach((record, k) => {
        lockedCount++;
        const other = others[k];
        if (!other) return problems.push(`${name} missing`);
        if (other.parent !== record.parent) problems.push(`${name} parent ${record.parent} -> ${other.parent}`);
        const eps = c.transformTolerance;
        if (!close(record.translation, other.translation, eps) || !close(record.rotation, other.rotation, eps) || !close(record.scale, other.scale, eps)) {
          const moved = Math.max(...record.translation.map((v, k) => Math.abs(v - other.translation[k])));
          problems.push(`${name} transform changed (moved ${(moved * 1000).toFixed(1)} mm)`);
        }
      });
    }
    if (lockedCount || settings.lock.nodes.length) add('lockedNodes', level, !problems.length, problems.length ? problems.slice(0, 12).join('; ') : `${lockedCount} locked node(s) intact`);

    // locked meshes: geometry untouched
    const meshProblems = [];
    let meshCount = 0;
    for (const [name, digest] of levels[0].digests) {
      if (!locked(settings.lock.meshes, name, level)) continue;
      meshCount++;
      const other = levels[i].digests.get(name);
      if (!other) meshProblems.push(`${name} missing`);
      else if (other !== digest) meshProblems.push(`${name} geometry changed`);
    }
    if (meshCount || settings.lock.meshes.length) add('lockedMeshes', level, !meshProblems.length, meshProblems.length ? meshProblems.slice(0, 12).join('; ') : `${meshCount} locked mesh(es) untouched`);

    // material slots consumers find by name
    const missing = lod0.materials.filter(name => locked(settings.lock.materials, name, level) && !summary.materials.includes(name));
    const required = lod0.materials.filter(name => locked(settings.lock.materials, name, level)).length;
    if (required || settings.lock.materials.length) add('lockedMaterials', level, !missing.length, missing.length ? `missing: ${missing.join(', ')}` : `${required} named material slot(s) present`);

    if (c.animations) {
      const same = summary.skins === lod0.skins && JSON.stringify(summary.animations) === JSON.stringify(lod0.animations);
      add('skinsAndAnimations', level, same, same ? null : `skins ${lod0.skins} -> ${summary.skins}, animations ${lod0.animations.length} -> ${summary.animations.length}`);
    }
  }
  return out;
}
