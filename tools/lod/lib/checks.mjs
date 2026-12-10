// Hard checks across the levels. Each returns { id, level, ok, detail }; any failure makes the CLI exit 2.
import { boundsDriftPct } from './inspect.mjs';
import { locked } from './hints.mjs';

const close = (a, b, eps) => a.length === b.length && a.every((v, i) => Math.abs(v - b[i]) <= eps * Math.max(1, Math.abs(v)));
// q and -q are the same rotation; returns the angle between two unit quaternions in degrees
const rotationDeg = (a, b) => (2 * Math.acos(Math.min(1, Math.abs(a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3]))) * 180) / Math.PI;

/**
 * levels: [{ level, summary, validation, digests: [{ node, mesh, digest }] }] with LOD0 first.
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
    const problems = [], moves = [];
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
        const moved = !close(record.translation, other.translation, eps);
        const turned = rotationDeg(record.rotation, other.rotation) > Math.max(1e-3, (2 * Math.asin(Math.min(1, eps)) * 180) / Math.PI);
        const scaled = !close(record.scale, other.scale, eps);
        if (moved || turned || scaled) {
          const what = [];
          if (moved) what.push(`moved ${(Math.max(...record.translation.map((v, k) => Math.abs(v - other.translation[k]))) * 1000).toFixed(1)} mm`);
          if (turned) what.push(`turned ${rotationDeg(record.rotation, other.rotation).toFixed(2)} deg`);
          if (scaled) what.push(`scale ${record.scale.join(',')} -> ${other.scale.join(',')}`);
          problems.push(`${name} transform changed (${what.join(', ')})`);
          moves.push({ name, mm: moved ? Math.max(...record.translation.map((v, k) => Math.abs(v - other.translation[k]))) * 1000 : 0 });
        }
      });
    }
    if (lockedCount || settings.lock.nodes.length) {
      add('lockedNodes', level, !problems.length, problems.length ? problems.slice(0, 12).join('; ') : `${lockedCount} locked node(s) intact`);
      if (moves.length) out.at(-1).moves = moves;
    }

    // locked meshes: geometry untouched (the lock may name the node or the mesh)
    const meshProblems = [];
    let meshCount = 0;
    for (const record of levels[0].digests) {
      if (!locked(settings.lock.meshes, record.node, level) && !locked(settings.lock.meshes, record.mesh, level)) continue;
      meshCount++;
      const label = record.node || record.mesh || '(unnamed)';
      const other = levels[i].digests.find(r => (record.node ? r.node === record.node : r.mesh === record.mesh));
      if (!other) meshProblems.push(`${label} missing`);
      else if (other.digest !== record.digest) meshProblems.push(`${label} geometry changed`);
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
