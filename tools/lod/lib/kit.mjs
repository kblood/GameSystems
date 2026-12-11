// The LOD kit pipeline: LOD0 GLB (+ hints) -> LOD1..N GLBs, one compact JSON report, one contact sheet PNG.
// `mode: 'build'` generates the levels; `mode: 'check'` judges levels built elsewhere (e.g. carkit's per-LOD Blender
// builds) with the same checks, report and sheet.
//
// Levels are built in memory and judged first; files are written only when every check passes (`keepFailed` writes
// them anyway), and an existing file the kit did not make (a hand-made LOD next to the source) is never overwritten
// without `force`.
import { mkdir, open, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { basename, dirname, extname, join, resolve } from 'node:path';
import { Logger } from '@gltf-transform/core';
import { buildLevel, decide } from './build.mjs';
import { runChecks } from './checks.mjs';
import { PRESET_DIR, hintsBeside, loadHints, locked, matcher, resolveHints } from './hints.mjs';
import { getIO, meshDigests, readGlb, summarize, validateBytes, boundsDriftPct } from './inspect.mjs';
import { makeViews, partsBounds, render, sceneParts } from './raster.mjs';
import { erode, modelSilhouette, partSilhouettes, popAtDistance, seeThrough } from './silhouette.mjs';
import { composeSheet } from './sheet.mjs';
import { normalParts, shadingDiff, shadingViews } from './shading.mjs';

export const KIT_VERSION = '0.5.1';
export const GENERATOR = `gamesystems-lod-kit@${KIT_VERSION}`;

const QUIET = new Logger(Logger.Verbosity.WARN);
const stemOf = input => basename(input, extname(input)).replace(/_lod0$/i, '');
const round2 = v => Math.round(v * 100) / 100;
const round4 = v => Math.round(v * 1e4) / 1e4;
const round2Small = v => Number(v.toPrecision(2));
/** A paste-able hints patch for one level: { levels: [{}, {}, { ...fields }] }. */
const levelPatch = (level, fields) => ({ levels: Array.from({ length: level }, (_, i) => (i === level - 1 ? fields : {})) });

async function writeAtomic(path, bytes) {
  await mkdir(dirname(path), { recursive: true });
  const staging = `${path}.tmp-${process.pid}`;
  await writeFile(staging, bytes);
  await rm(path, { force: true });
  await rename(staging, path);
}

/** asset.generator of an existing GLB (null when unreadable): tells the kit's own output from hand-made files. */
async function glbGenerator(path) {
  let handle;
  try {
    handle = await open(path, 'r');
    const header = Buffer.alloc(20);
    await handle.read(header, 0, 20, 0);
    if (header.readUInt32LE(0) !== 0x46546c67) return null;
    const length = header.readUInt32LE(12);
    const json = Buffer.alloc(Math.min(length, 4 << 20));
    await handle.read(json, 0, json.length, 20);
    return JSON.parse(json.toString('utf8')).asset?.generator ?? null;
  } catch { return null; } finally { await handle?.close(); }
}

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
 *   keepFailed   write the LOD files even when a check fails (default: only a passing build is written)
 *   force        overwrite existing files the kit did not make
 */
export async function runKit(options) {
  const started = Date.now();
  const input = resolve(options.input);
  const mode = options.mode ?? 'build';
  const hintsPath = typeof options.hints === 'string' ? resolve(options.hints) : options.hints === undefined ? hintsBeside(input) : null;
  const { raw } = hintsPath ? loadHints(hintsPath) : loadHints(options.hints ?? {});
  if (options.levels !== undefined && !(Number.isInteger(options.levels) && options.levels >= 1 && options.levels <= 6)) {
    throw new Error(`levels must be a whole number 1-6 (got ${options.levels})`);
  }
  if (options.levels && (!raw.levels || raw.levels.length < options.levels)) {
    raw.levels = Array.from({ length: options.levels }, (_, i) => raw.levels?.[i] ?? {});
  } else if (options.levels && raw.levels.length > options.levels) raw.levels = raw.levels.slice(0, options.levels);
  const settings = resolveHints(raw);
  const stem = stemOf(input);
  const outDir = resolve(options.outDir ?? (settings.output.dir ? resolve(hintsPath ? dirname(hintsPath) : dirname(input), settings.output.dir) : dirname(input)));
  const reportDir = resolve(options.reportDir ?? outDir);
  const io = await getIO();
  const hidden = settings.hidden;
  const look = { hidden };

  const sourceBytes = await readFile(input);
  const doc0 = await readGlb(io, sourceBytes, input);
  const parts0 = sceneParts(doc0, look);
  const levels = [{
    level: 0, file: input, written: true, bytes: sourceBytes.byteLength, summary: summarize(doc0, look), validation: await validateBytes(sourceBytes),
    digests: meshDigests(doc0), parts: parts0, partsPreMerge: parts0, log: null,
  }];
  const files = mode === 'check' ? (options.levelFiles ?? []).map(f => resolve(f)) : null;
  const count = mode === 'check' ? files.length : settings.levels.length;
  if (!count) throw new Error(mode === 'check' ? 'check mode needs at least one LOD file' : 'no levels to build');
  if (mode === 'check' && settings.levels.length < count) {
    settings.levels = resolveHints({ ...raw, levels: Array.from({ length: count }, (_, i) => raw.levels?.[i] ?? {}) }).levels;
  }

  // the review cameras, framed on LOD0 (automatic backers look for gaps through them while a level is built)
  const bounds = partsBounds(parts0);
  const views = makeViews(bounds, settings.views);

  for (let n = 1; n <= count; n++) {
    let bytes, file, log = null, partsPreMerge = null;
    if (mode === 'check') {
      file = files[n - 1];
      bytes = await readFile(file);
    } else {
      // backers add triangles after the budget fit: when they push the level over, build it again with them reserved
      let doc, reserve = 0;
      for (let attempt = 0; attempt < 3; attempt++) {
        doc = await readGlb(io, sourceBytes, input);
        doc.setLogger(QUIET);
        log = await buildLevel(doc, settings, settings.levels[n - 1], { beforeMerge: d => { partsPreMerge = sceneParts(d, look); }, reference: { parts0, views }, reserve });
        const extra = log.backers.reduce((sum, b) => sum + b.triangles, 0), budget = settings.levels[n - 1].maxTriangles;
        if (!extra || !budget || log.fit.triangles + extra <= budget) break;
        reserve = Math.max(reserve, extra);
      }
      doc.getRoot().getAsset().generator = GENERATOR;
      bytes = Buffer.from(await io.writeBinary(doc));
      file = join(outDir, settings.output.pattern.replace('{stem}', stem).replace('{n}', String(n)));
    }
    const doc = await readGlb(io, bytes, file);
    const parts = sceneParts(doc, look);
    levels.push({ level: n, file, written: mode === 'check', pending: mode === 'check' ? null : bytes, bytes: bytes.byteLength,
      summary: summarize(doc, look), validation: await validateBytes(bytes), digests: meshDigests(doc), parts, partsPreMerge: partsPreMerge ?? parts, normals: normalParts(doc, look), log });
  }

  // checks
  const checks = runChecks(levels, settings);
  if (mode === 'build' && !options.dryRun && !options.force) {
    for (const L of levels.slice(1)) {
      if (!existsSync(L.file)) continue;
      const generator = await glbGenerator(L.file);
      if (!generator?.startsWith('gamesystems-lod-kit@')) {
        checks.push({ id: 'outputWritable', level: L.level, ok: false,
          detail: `${L.file} exists and was not made by the kit (generator ${JSON.stringify(generator)}): not overwritten; use --out-dir, or --force to replace it` });
      }
    }
  }
  const failed = checks.filter(c => !c.ok);

  // write the levels: only a passing build, unless keepFailed
  if (mode === 'build' && !options.dryRun && (!failed.length || options.keepFailed)) {
    const refused = new Set(failed.filter(c => c.id === 'outputWritable').map(c => c.level));
    for (const L of levels.slice(1)) {
      if (refused.has(L.level)) continue;
      await writeAtomic(L.file, L.pending);
      L.written = true;
    }
  }

  // silhouettes, see-through, switches
  const tile = settings.views.tile;
  const warnings = [];
  const warn = (level, kind, message, suggest = null, extra = {}) => warnings.push({ level, kind, message, ...(suggest ? { suggest } : {}), ...extra });
  const silhouettes = [null];
  const sourceNames = new Set(levels[0].summary.nodes.map(r => r.name));
  // names the hints drop on purpose at a level (whole parts; a rule scoped to a material drops only primitives)
  const droppedByRules = level => new Set(levels[0].summary.nodes.filter(r => {
    const d = decide(settings, level, [r.name, r.mesh].filter(Boolean), '');
    return d.dropFromLevel !== null && level >= d.dropFromLevel;
  }).map(r => r.name));
  // escalate past what the hints already ask for: a part already at ratioScale 2 that still warns gets 4, then keep
  const meshOf = new Map(levels[0].summary.nodes.map(r => [r.name, r.mesh]));
  const partOutlineSuggest = (p, level) => {
    const current = decide(settings, level, [p.part, meshOf.get(p.part)].filter(Boolean), '');
    if (p.changePct >= 60 || current.ratioScale >= 4 || current.ratio !== null) return { rules: [{ match: p.part, keep: true, levels: [level] }] };
    return { rules: [{ match: p.part, ratioScale: Math.max(2, current.ratioScale * 2), levels: [level] }] };
  };
  for (let i = 1; i < levels.length; i++) {
    const L = levels[i];
    const model = modelSilhouette(parts0, L.parts, views, tile);
    silhouettes.push(model);
    L.silhouette = model;
    const lv = settings.levels[L.level - 1];
    const worstView = Object.entries(model).sort((a, b) => b[1].changePct - a[1].changePct)[0];
    if (worstView && worstView[1].changePct > settings.checks.modelSilhouetteWarnPct) {
      warn(L.level, 'outline', `LOD${L.level} outline changed ${worstView[1].changePct}% in the ${worstView[0]} view`,
        mode === 'check' ? { note: 'rebuild this level with less reduction on the outer shell' }
          : levelPatch(L.level, { error: round2Small(lv.error / 2), ratio: Math.min(1, round2(lv.ratio * 1.5)) }));
    }
    const intentional = new Set([...(L.log?.dropped ?? []), ...droppedByRules(L.level)]);
    const parts = partSilhouettes(parts0, L.partsPreMerge, views, { minAreaPct: settings.checks.minPartAreaPct, ignore: name => intentional.has(name) });
    L.partWorst = parts.slice(0, 5).map(p => ({ part: p.part, changePct: p.changePct, areaPct: p.areaPct }));
    for (const p of parts) {
      if (p.changePct <= settings.checks.silhouetteWarnPct) break;
      if (p.missing) {
        // judge what the player loses: the whole model's outline with and without the part (an interior inside the body
        // costs nothing; a mirror sticking out costs its area)
        const without = parts0.filter(q => q.name !== p.part);
        const visible = Math.max(...Object.values(modelSilhouette(parts0, without, views, 96)).map(v => v.changePct));
        if (visible < Math.max(0.5, settings.checks.minPartAreaPct)) continue;
        warn(L.level, 'partMissing', `part ${p.part} is gone at LOD${L.level}: the model's outline changes ${round2(visible)}% without it`,
          mode === 'check' ? { note: 'keep the part in this level, or add a dropFromLevel rule if it is meant to go', rules: [{ match: p.part, dropFromLevel: L.level }] }
            : { rules: [{ match: p.part, keep: true, levels: [L.level] }] });
      } else if (mode === 'check') {
        warn(L.level, 'partOutline', `part ${p.part} changed ${p.changePct}% of its outline at LOD${L.level}`, { note: 'rebuild that part with more triangles at this level' });
      } else {
        warn(L.level, 'partOutline', `part ${p.part} changed ${p.changePct}% of its outline at LOD${L.level} -> keep it whole or raise its ratio`,
          partOutlineSuggest(p, L.level));
      }
    }
  }

  // see-through: background showing inside LOD0's outline (a door gap whose cabin is gone, a pulled-back panel)
  const SEE_SIZE = 1024;
  const seeViews = views.filter(v => v.name !== 'top');
  const innerMasks = seeViews.map(view => erode(render(parts0, view, SEE_SIZE, { shade: false }).mask, SEE_SIZE, 2));
  for (const L of levels.slice(1)) {
    const per = {};
    seeViews.forEach((view, i) => { per[view.name] = seeThrough(parts0, L.parts, view, SEE_SIZE, { referenceMask: innerMasks[i], minPx: 3 }); });
    L.seeThrough = Object.fromEntries(Object.entries(per).map(([name, r]) => [name, { px: r.px, pct: r.pct, gaps: r.components.length }]));
    const [worstName, worst] = Object.entries(per).sort((a, b) => b[1].pct - a[1].pct)[0] ?? [];
    if (worst && worst.pct > settings.checks.seeThroughWarnPct) {
      const big = worst.components[0];
      warn(L.level, 'seeThrough', `LOD${L.level} shows the background through ${worst.px} px (${worst.pct}% of the body) in the ${worstName} view` +
        (big ? `; largest gap ${big.box[2] - big.box[0] + 1} x ${big.box[3] - big.box[1] + 1} px of ${SEE_SIZE}` : ''),
      mode === 'check' ? { note: 'close the gap in the source (a dark backer behind the door gaps, or keep the cabin lining at this level)' }
        : { backers: [{ name: 'Backer_Auto', auto: true, fromLevel: L.level }] });
    }
  }

  // shading against LOD0: rendered vertex normals compared per pixel (lib/shading.mjs); `seamPct` counts hard normal
  // steps the level adds on a surface LOD0 shades smoothly, the high-contrast wedges a door or a haunch can show
  const normals0 = normalParts(doc0, look), shadeViews = shadingViews(bounds);
  for (const L of levels.slice(1)) {
    const d = shadingDiff(normals0, L.normals, shadeViews);
    L.shadingDiff = { meanDeg: d.meanDeg, over20Pct: d.over20Pct, over35Pct: d.over35Pct, seamPct: d.seamPct,
      worstParts: d.worstParts.slice(0, 5).map(p => ({ part: p.part, over35Px: p.over35Px, seamPx: p.seamPx })) };
    if (d.seamPct > settings.checks.shadingSeamWarnPct) {
      const top = d.worstParts.filter(p => p.seamPx).slice(0, 3);
      warn(L.level, 'shading', `LOD${L.level} adds hard shading steps on ${d.seamPct}% of the surface LOD0 shades smoothly` +
        (top.length ? `; worst: ${top.map(p => `${p.part} ${p.seamPx} px`).join(', ')}` : ''),
      { note: mode === 'check' ? 'smooth the normals of the reduced mesh, or keep more of the worst parts'
        : 'keep the level on "normals": "clamp" (the default), or give the worst parts a higher ratioScale' });
    }
  }

  // budgets and draw calls: point at what the budget miss is made of, in LOD0 names
  for (const check of failed) {
    const L = levels[check.level];
    const lv = settings.levels[check.level - 1];
    if (check.id === 'triangleBudget' || check.id === 'trianglesDecrease') {
      const fit = L.log?.fit;
      const resistant = L.log?.resistant ?? [];
      const contributors = L.log?.contributors ?? [...L.summary.meshes.entries()].sort((a, b) => b[1].triangles - a[1].triangles).slice(0, 5).map(([part, m]) => ({ part, triangles: m.triangles }));
      const split = label => { const [node, material] = label.split('|'); return { node, material }; };
      const message = `LOD${check.level} ${check.detail} triangles` + (fit ? ` (fit: ${fit.phase}, ratio x${fit.ratioScale}, error x${fit.errorScale}${fit.sloppy ? ', sloppy on' : ''})` : '') +
        `; biggest: ${contributors.map(c => `${c.part} ${c.triangles}${c.kept ? ' (kept whole)' : ''}`).join(', ')}` +
        (resistant.length ? `; resistant (reached / target): ${resistant.map(r => `${r.part} ${r.reached}/${r.target}`).join(', ')}` : '');
      if (mode === 'check') { warn(check.level, 'budget', message, { note: 'reduce the biggest parts in the source tool, or raise maxTriangles' }); continue; }
      const top = resistant[0] ?? contributors.find(c => !c.kept && sourceNames.has(split(c.part).node));
      const suggest = top
        ? { rules: [{ match: split(top.part).node, material: split(top.part).material, dropFromLevel: check.level,
          note: 'drop it if nobody sees it at this distance; else keep and accept the budget below' }] }
        : null;
      const accept = levelPatch(check.level, { maxTriangles: Math.ceil((L.summary.triangles * 1.02) / 250) * 250 });
      warn(check.level, 'budget', message, suggest ?? accept, suggest ? { orSuggest: accept } : {});
    }
    if (check.id === 'drawCallsNotHigher' || check.id === 'drawCallBudget') {
      warn(check.level, 'drawCalls', `LOD${check.level} draws ${check.detail}; materials that could share a merge group: ${mergeCandidates(L.summary, settings).join(', ') || 'none found'}`,
        mode === 'check' ? { note: 'join static parts per material in the source tool' } : { merge: { groups: [{ name: 'Static', match: '*', fromLevel: check.level }] } });
    }
    if (check.id === 'boundsDrift') {
      const dropped = L.log?.dropped ?? [];
      warn(check.level, 'drift', `LOD${check.level} bounds drift ${check.detail}${dropped.length ? `; dropped parts: ${dropped.slice(0, 8).join(', ')}` : ''}`,
        dropped.length ? { note: 'a dropped part defined the outer bounds; drop it later or keep it' } : { note: 'the error bound moved the outer shell; lower error / maxError for the outer parts' });
    }
    if (check.id === 'lockedNodes' || check.id === 'lockedMaterials' || check.id === 'lockedMeshes') {
      const moves = check.moves ?? [];
      const worstMm = Math.max(0, ...moves.map(m => m.mm));
      const suggest = mode === 'check' && worstMm > 0
        ? { note: `fix the export so locked pivots keep their LOD0 transform, or accept it: raise checks.transformTolerance (worst move ${worstMm.toFixed(1)} mm)`,
          checks: { transformTolerance: round2Small(Math.ceil(worstMm * 1.1) / 1000) } }
        : mode === 'check' ? { note: 'the level was exported without it (lock entries take { match, toLevel } to limit a lock)' }
          : { note: 'a drop rule or merge group touched a locked part (lock entries take { match, toLevel } to limit a lock)' };
      warn(check.level, 'lock', `LOD${check.level} ${check.id}: ${check.detail}`, suggest);
    }
    if (check.id === 'outputWritable') warn(check.level, 'output', check.detail, { note: 'pass --out-dir <dir> to write beside, or --force to replace' });
  }
  // the asset's own rules / locks that never match anything: usually a typo (preset entries are allowed to miss)
  const own = hintsPath ? JSON.parse(await readFile(hintsPath, 'utf8')) : (options.hints && typeof options.hints === 'object' ? options.hints : {});
  if (hintsPath && dirname(hintsPath) === PRESET_DIR) own.rules = own.lock = undefined;
  const names = [...new Set(levels[0].summary.nodes.map(r => r.name).concat([...levels[0].summary.meshes.values()].map(m => m.mesh).filter(Boolean)))];
  const materials = levels[0].summary.materialRecords.map(m => m.name);
  (own.rules ?? []).forEach((rule, i) => {
    const hit = (rule.match === undefined || names.some(matcher(rule.match))) && (rule.material === undefined || materials.some(matcher(rule.material)));
    if (!hit) warn(null, 'hints', `rules[${i}] ${JSON.stringify(rule.match ?? rule.material)}${rule.match !== undefined && rule.material !== undefined ? ` / ${JSON.stringify(rule.material)}` : ''} matches nothing in LOD0`);
  });
  (own.merge?.groups ?? []).forEach((group, i) => {
    const hit = (group.match === undefined || names.some(matcher(group.match))) && (group.materials === undefined || materials.some(matcher(group.materials)));
    if (!hit) warn(null, 'hints', `merge.groups[${i}] ${group.name} ${JSON.stringify(group.match ?? group.materials)} matches no node, mesh or material in LOD0`);
  });
  for (const [kind, pool] of [['nodes', names], ['meshes', names], ['materials', materials]]) {
    for (const entry of own.lock?.[kind] ?? []) {
      const pattern = typeof entry === 'string' ? entry : entry.match;
      if (!pool.some(matcher(pattern))) warn(null, 'hints', `lock.${kind} ${JSON.stringify(pattern)} matches nothing in LOD0`);
    }
  }
  for (const L of levels.slice(1)) {
    for (const conflict of L.log?.conflicts ?? []) {
      if (typeof conflict === 'string') warn(L.level, 'conflict', conflict); else warn(L.level, 'conflict', conflict.message, conflict.suggest ?? null);
    }
  }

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
      warn(i, 'pop', `LOD${i - 1} -> LOD${i} at ${d} m (${pop.px} px tall): ${pop.popPct}% of the pixels change`, levelPatch(i, { showFromM: Math.round(d * 1.4) }));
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

  const unwritten = mode === 'build' && !options.dryRun && levels.slice(1).some(L => !L.written);
  const report = {
    tool: GENERATOR, mode, asset: input, hints: hintsPath, ok: failed.length === 0,
    summary: levels.map(L => `LOD${L.level} ${L.summary.triangles} tris / ${L.summary.primitives} draws`).join(' | ') +
      ` | ${failed.length ? `${failed.length} check(s) FAILED` : 'all checks passed'} | ${warnings.length} warning(s)` +
      (options.dryRun ? ' | dry run: nothing written' : unwritten ? ' | LOD files NOT written (failed checks; --keep-failed writes them)' : ''),
    settings: { profile: settings.profile, levels: settings.levels.map(l => Object.fromEntries(Object.entries({
      ratio: round4(l.ratio), error: l.error, maxError: l.maxError, maxTriangles: l.maxTriangles, maxPrimitives: l.maxPrimitives, showFromM: l.showFromM,
      swapMaterials: l.swapMaterials, lamps: l.lamps, quantize: l.quantize, fit: l.fit, dropHidden: l.dropHidden }).filter(([, v]) => v !== null && v !== undefined))) },
    levels: levels.map(L => ({
      level: L.level, file: L.file, written: L.written, triangles: L.summary.triangles, primitives: L.summary.primitives, materials: L.summary.materials.length,
      bytes: L.bytes, ratio: L.level ? round4(L.summary.triangles / Math.max(1, levels[0].summary.triangles)) : 1,
      boundsDriftPct: L.level ? round2(boundsDriftPct(levels[0].summary.bounds, L.summary.bounds)) : 0,
      valid: L.validation.valid,
      ...(L.log ? {
        error: L.log.error, fit: L.log.fit, dropped: L.log.dropped, merged: L.log.merged,
        ...(L.log.collapsed.length ? { collapsed: L.log.collapsed } : {}), ...(L.log.swapped.length ? { swapped: L.log.swapped } : {}),
        ...(L.log.sloppy.length ? { sloppy: L.log.sloppy } : {}), ...(L.log.resistant.length ? { resistant: L.log.resistant } : {}),
        kept: L.log.kept.length > 12 ? [...L.log.kept.slice(0, 12), `+${L.log.kept.length - 12} more`] : L.log.kept,
      } : {}),
      ...(L.silhouette ? { outlineChangePct: L.silhouette } : {}),
      ...(L.seeThrough ? { seeThrough: L.seeThrough } : {}),
      ...(L.log?.backers?.length ? { backers: L.log.backers } : {}),
      ...(L.log?.normals?.repaired ? { normals: L.log.normals } : {}),
      ...(L.log?.shading ? { shading: L.log.shading } : {}),
      ...(L.shadingDiff ? { shadingDiff: L.shadingDiff } : {}),
      ...(L.log?.hidden?.length ? { hidden: L.log.hidden } : {}),
      ...(L.log?.protected?.length ? { protected: L.log.protected } : {}),
      ...(L.log?.mirrored?.length ? { mirrored: L.log.mirrored } : {}),
      ...(L.log?.quantized ? { quantized: L.log.quantized } : {}),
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
  const out = [];
  for (const m of summary.materialRecords) {
    if (!m.used || m.emissive || m.alphaMode === 'BLEND' || locked(settings.lock.materials, m.name, 99) || settings.merge.never(m.name)) continue;
    out.push(m.name);
  }
  return out.slice(0, 8);
}
