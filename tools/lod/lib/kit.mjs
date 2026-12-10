// The LOD kit pipeline: LOD0 GLB (+ hints) -> LOD1..N GLBs, one compact JSON report, one contact sheet PNG.
// `mode: 'build'` generates the levels; `mode: 'check'` judges levels built elsewhere (e.g. carkit's per-LOD Blender
// builds) with the same checks, report and sheet.
import { mkdir, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { basename, dirname, extname, join, resolve } from 'node:path';
import { Logger } from '@gltf-transform/core';
import { buildLevel } from './build.mjs';
import { runChecks } from './checks.mjs';
import { PRESET_DIR, hintsBeside, loadHints, locked, matcher, resolveHints } from './hints.mjs';
import { drawnNodes, getIO, meshDigest, summarize, validateBytes, boundsDriftPct } from './inspect.mjs';
import { makeViews, partsBounds, render, sceneParts } from './raster.mjs';
import { modelSilhouette, partSilhouettes, popAtDistance } from './silhouette.mjs';
import { composeSheet } from './sheet.mjs';

export const KIT_VERSION = '0.2.0';

const QUIET = new Logger(Logger.Verbosity.WARN);
const stemOf = input => basename(input, extname(input)).replace(/_lod0$/i, '');
const round2 = v => Math.round(v * 100) / 100;

async function writeAtomic(path, bytes) {
  await mkdir(dirname(path), { recursive: true });
  const staging = `${path}.tmp-${process.pid}`;
  await writeFile(staging, bytes);
  await rm(path, { force: true });
  await rename(staging, path);
}

const digests = doc => new Map(drawnNodes(doc).map(node => [node.getName() || node.getMesh().getName(), meshDigest(node.getMesh())]));

/**
 * options:
 *   input        LOD0 .glb
 *   hints        path, object, or undefined (then <stem>.lod.json beside the input, else defaults)
 *   mode         'build' (default) | 'check'
 *   levelFiles   check mode: [lod1.glb, lod2.glb, ...]
 *   levels       build mode: number of levels to build (default: from hints / profile)
 *   outDir       where LOD files go (default: hints.output.dir, else beside the input)
 *   reportDir    where <stem>.lod-report.json and <stem>.lod-sheet.png go (default: outDir)
 *   sheet        false to skip the contact sheet
 *   dryRun       build and judge, but do not write LOD files
 */
export async function runKit(options) {
  const started = Date.now();
  const input = resolve(options.input);
  const mode = options.mode ?? 'build';
  const hintsPath = typeof options.hints === 'string' ? resolve(options.hints) : options.hints === undefined ? hintsBeside(input) : null;
  const { raw } = hintsPath ? loadHints(hintsPath) : loadHints(options.hints ?? {});
  if (options.levels && (!raw.levels || raw.levels.length < options.levels)) {
    raw.levels = Array.from({ length: options.levels }, (_, i) => raw.levels?.[i] ?? {});
  } else if (options.levels && raw.levels.length > options.levels) raw.levels = raw.levels.slice(0, options.levels);
  const settings = resolveHints(raw);
  const stem = stemOf(input);
  const outDir = resolve(options.outDir ?? (settings.output.dir ? resolve(hintsPath ? dirname(hintsPath) : dirname(input), settings.output.dir) : dirname(input)));
  const reportDir = resolve(options.reportDir ?? outDir);
  const io = await getIO();

  const sourceBytes = await readFile(input);
  const doc0 = await io.readBinary(new Uint8Array(sourceBytes));
  const parts0 = sceneParts(doc0);
  const levels = [{
    level: 0, file: input, bytes: sourceBytes.byteLength, summary: summarize(doc0), validation: await validateBytes(sourceBytes),
    digests: digests(doc0), parts: parts0, partsPreMerge: parts0, log: null,
  }];
  const files = mode === 'check' ? (options.levelFiles ?? []).map(f => resolve(f)) : null;
  const count = mode === 'check' ? files.length : settings.levels.length;
  if (!count) throw new Error(mode === 'check' ? 'check mode needs at least one LOD file' : 'no levels to build');
  if (mode === 'check' && settings.levels.length < count) {
    settings.levels = resolveHints({ ...raw, levels: Array.from({ length: count }, (_, i) => raw.levels?.[i] ?? {}) }).levels;
  }

  for (let n = 1; n <= count; n++) {
    let bytes, file, log = null, partsPreMerge = null;
    if (mode === 'check') {
      file = files[n - 1];
      bytes = await readFile(file);
    } else {
      const doc = await io.readBinary(new Uint8Array(sourceBytes));
      doc.setLogger(QUIET);
      log = await buildLevel(doc, settings, settings.levels[n - 1], { beforeMerge: d => { partsPreMerge = sceneParts(d); } });
      bytes = Buffer.from(await io.writeBinary(doc));
      file = join(outDir, settings.output.pattern.replace('{stem}', stem).replace('{n}', String(n)));
      if (!options.dryRun) await writeAtomic(file, bytes);
    }
    const doc = await io.readBinary(new Uint8Array(bytes));
    const parts = sceneParts(doc);
    levels.push({ level: n, file, bytes: bytes.byteLength, summary: summarize(doc), validation: await validateBytes(bytes), digests: digests(doc),
      parts, partsPreMerge: partsPreMerge ?? parts, log });
  }

  // checks
  const checks = runChecks(levels, settings);

  // silhouettes, views, switches
  const bounds = partsBounds(parts0);
  const views = makeViews(bounds, settings.views);
  const tile = settings.views.tile;
  const warnings = [];
  const warn = (level, kind, message, suggest = null) => warnings.push({ level, kind, message, ...(suggest ? { suggest } : {}) });
  const silhouettes = [null];
  for (let i = 1; i < levels.length; i++) {
    const L = levels[i];
    const model = modelSilhouette(parts0, L.parts, views, tile);
    silhouettes.push(model);
    L.silhouette = model;
    const worstView = Object.entries(model).sort((a, b) => b[1].changePct - a[1].changePct)[0];
    if (worstView && worstView[1].changePct > settings.checks.modelSilhouetteWarnPct) {
      warn(L.level, 'outline', `LOD${L.level} outline changed ${worstView[1].changePct}% in the ${worstView[0]} view`,
        { [`levels[${L.level - 1}]`]: { error: round2Small(settings.levels[L.level - 1].error / 2), ratio: Math.min(1, round2(settings.levels[L.level - 1].ratio * 1.5)) } });
    }
    const intentional = new Set([...(L.log?.dropped ?? [])]);
    const parts = partSilhouettes(parts0, L.partsPreMerge, views, { minAreaPct: settings.checks.minPartAreaPct, ignore: name => intentional.has(name) });
    L.partWorst = parts.slice(0, 5).map(p => ({ part: p.part, changePct: p.changePct, areaPct: p.areaPct }));
    for (const p of parts) {
      if (p.changePct <= settings.checks.silhouetteWarnPct) break;
      if (p.missing) warn(L.level, 'partMissing', `part ${p.part} (${p.areaPct}% of the model's outline) is gone at LOD${L.level}`, { rules: [{ match: p.part, keep: true }] });
      else warn(L.level, 'partOutline', `part ${p.part} changed ${p.changePct}% of its outline at LOD${L.level} -> keep it whole or raise its ratio`,
        { rules: [p.changePct >= 60 ? { match: p.part, keep: true, levels: [L.level] } : { match: p.part, ratioScale: 2, levels: [L.level] }] });
    }
  }

  // budgets and draw calls: point at the biggest contributors / merge candidates
  for (const check of checks.filter(c => !c.ok)) {
    const L = levels[check.level];
    if (check.id === 'triangleBudget' || check.id === 'trianglesDecrease') {
      const top = [...L.summary.meshes.entries()].sort((a, b) => b[1].triangles - a[1].triangles).slice(0, 5);
      const fit = L.log?.fit;
      const lv = settings.levels[check.level - 1];
      warn(check.level, 'budget', `LOD${check.level} ${check.detail} triangles${fit ? ` (error scale ${fit.errorScale}x after ${fit.iterations} passes)` : ''}; biggest: ${top.map(([n, m]) => `${n} ${m.triangles}`).join(', ')}`,
        { [`levels[${check.level - 1}]`]: { maxError: round2Small(Math.min(1, lv.maxError * 2)) },
          rules: [{ match: top[0]?.[0], ratioScale: 0.6, levels: [check.level] }], note: 'or raise maxTriangles, or drop parts nobody sees at that distance (dropFromLevel)' });
    }
    if (check.id === 'drawCallsNotHigher' || check.id === 'drawCallBudget') {
      warn(check.level, 'drawCalls', `LOD${check.level} draws ${check.detail}; candidates to merge (static parts per material): ${mergeCandidates(L.summary, settings).join(', ') || 'none found'}`,
        { merge: { groups: [{ name: 'Static', match: '*', fromLevel: check.level }] } });
    }
    if (check.id === 'boundsDrift' && L.log?.dropped?.length) {
      warn(check.level, 'drift', `LOD${check.level} bounds drift ${check.detail}; dropped parts: ${L.log.dropped.slice(0, 8).join(', ')}`, { note: 'a dropped part defined the outer bounds; drop it later or keep it' });
    }
    if (check.id === 'lockedNodes' || check.id === 'lockedMaterials') {
      warn(check.level, 'lock', `LOD${check.level} ${check.id}: ${check.detail}`, { note: 'a drop rule or merge group touched a locked part, or the level was built without it (toLevel in lock entries limits a lock)' });
    }
  }
  // the asset's own rules / locks that never match anything: usually a typo (preset entries are allowed to miss)
  const own = hintsPath ? JSON.parse(await readFile(hintsPath, 'utf8')) : (options.hints && typeof options.hints === 'object' ? options.hints : {});
  if (hintsPath && dirname(hintsPath) === PRESET_DIR) own.rules = own.lock = undefined;
  const names = [...new Set(levels[0].summary.nodes.map(r => r.name).concat([...levels[0].summary.meshes.values()].map(m => m.mesh).filter(Boolean)))];
  const materials = levels[0].summary.materialRecords.map(m => m.name);
  (own.rules ?? []).forEach((rule, i) => {
    const hit = (rule.match === undefined || names.some(matcher(rule.match))) && (rule.material === undefined || materials.some(matcher(rule.material)));
    if (!hit) warn(null, 'hints', `rules[${i}] ${JSON.stringify(rule.match ?? rule.material)} matches nothing in LOD0`);
  });
  (own.merge?.groups ?? []).forEach((group, i) => {
    if (!names.some(matcher(group.match))) warn(null, 'hints', `merge.groups[${i}] ${group.name} ${JSON.stringify(group.match)} matches no node or mesh in LOD0`);
  });
  for (const [kind, pool] of [['nodes', names], ['meshes', names], ['materials', materials]]) {
    for (const entry of own.lock?.[kind] ?? []) {
      const pattern = typeof entry === 'string' ? entry : entry.match;
      if (!pool.some(matcher(pattern))) warn(null, 'hints', `lock.${kind} ${JSON.stringify(pattern)} matches nothing in LOD0`);
    }
  }
  for (const L of levels.slice(1)) for (const conflict of L.log?.conflicts ?? []) warn(L.level, 'conflict', conflict);

  // the switch distances
  const switches = [];
  const front = views[0];
  for (let i = 1; i < levels.length; i++) {
    const d = settings.levels[i - 1]?.showFromM;
    if (!d) continue;
    const pop = popAtDistance(levels[i - 1].parts, levels[i].parts, front, d, settings.screen);
    switches.push({ from: i - 1, to: i, distanceM: d, ...pop });
    levels[i].switch = { distanceM: d, px: pop.px, popPct: pop.popPct };
    if (pop.popPct > settings.checks.popWarnPct) {
      warn(i, 'pop', `LOD${i - 1} -> LOD${i} at ${d} m (${pop.px} px tall): ${pop.popPct}% of the pixels change`, { [`levels[${i - 1}]`]: { showFromM: Math.round(d * 1.4) } });
    }
  }
  if (!switches.length) warn(null, 'screen', 'no switch distances: add levels[].showFromM or screen.distancesM to see each level at the size it is shown');

  // contact sheet
  let sheet = null;
  if (options.sheet !== false) {
    const rows = levels.map(L => ({ level: L.level, triangles: L.summary.triangles, primitives: L.summary.primitives,
      note: checks.some(c => c.level === L.level && !c.ok) ? 'FAILED checks' : null,
      tiles: views.map(view => render(L.parts, view, tile)) }));
    sheet = await composeSheet({ title: `${stem}: LOD0-${count} (${mode})`, levels: rows, views, switches, silhouettes, tile,
      out: join(reportDir, `${stem}.lod-sheet.png`) });
  }

  const failed = checks.filter(c => !c.ok);
  const report = {
    tool: `gamesystems-lod-kit@${KIT_VERSION}`, mode, asset: input, hints: hintsPath, ok: failed.length === 0,
    summary: levels.map(L => `LOD${L.level} ${L.summary.triangles} tris / ${L.summary.primitives} draws`).join(' | ') +
      ` | ${failed.length ? `${failed.length} check(s) FAILED` : 'all checks passed'} | ${warnings.length} warning(s)`,
    levels: levels.map(L => ({
      level: L.level, file: L.file, triangles: L.summary.triangles, primitives: L.summary.primitives, materials: L.summary.materials.length,
      bytes: L.bytes, ratio: L.level ? round4(L.summary.triangles / Math.max(1, levels[0].summary.triangles)) : 1,
      boundsDriftPct: L.level ? round2(boundsDriftPct(levels[0].summary.bounds, L.summary.bounds)) : 0,
      valid: L.validation.valid,
      ...(L.log ? { error: L.log.error, fit: L.log.fit, dropped: L.log.dropped, merged: L.log.merged, kept: L.log.kept.length > 12 ? [...L.log.kept.slice(0, 12), `+${L.log.kept.length - 12} more`] : L.log.kept } : {}),
      ...(L.silhouette ? { outlineChangePct: L.silhouette } : {}),
      ...(L.partWorst ? { worstParts: L.partWorst } : {}),
      ...(L.switch ? { switch: L.switch } : {}),
      ...(L.level && settings.levels[L.level - 1]?.maxTriangles ? { budget: settings.levels[L.level - 1].maxTriangles } : {}),
    })),
    checks: { passed: checks.length - failed.length, failed: failed.map(c => ({ id: c.id, level: c.level, detail: c.detail })) },
    warnings,
    sheet: sheet?.path ?? null,
    ms: Date.now() - started,
  };
  const reportPath = join(reportDir, `${stem}.lod-report.json`);
  await writeAtomic(reportPath, JSON.stringify(report, null, 1));
  report.reportPath = reportPath;
  return report;
}

function mergeCandidates(summary, settings) {
  const counts = new Map();
  for (const m of summary.materialRecords) {
    if (!m.used || m.emissive || m.alphaMode === 'BLEND' || locked(settings.lock.materials, m.name, 99) || settings.merge.never(m.name)) continue;
    counts.set(m.name, 0);
  }
  return [...counts.keys()].slice(0, 8);
}

const round4 = v => Math.round(v * 1e4) / 1e4;
const round2Small = v => Number(v.toPrecision(2));


