// `lod-kit render <report.json>`: the contact sheet again, shaded by Blender (Workbench) instead of the CPU rasterizer,
// through OpenCity's GPU farm client (scripts/gpu-run.mjs). The job only needs the level GLBs, so they are copied into
// <GameSystems>/renders/lod-kit/<job>/ (the farm snapshots the checkout and brings renders/ back); after the job the
// whole job folder is moved out of the checkout (--move-to), because the farm snapshots untracked files; that move also
// runs on SIGINT / SIGTERM. Helper geometry the game never draws (hints `hidden`) is stripped from the job copies.
import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { cp, mkdir, readFile, readdir, rename, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, dirname, join, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';
import { getIO, readGlb } from './inspect.mjs';
import { hintsBeside, loadHints, resolveHints } from './hints.mjs';
import { makeViews, maskDiff, partsBounds, sceneParts } from './raster.mjs';
import { composeSheet } from './sheet.mjs';
import { popFromImages } from './silhouette.mjs';

export const GAMESYSTEMS_ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '../../..');

async function readTile(path) {
  const { data, info } = await sharp(path).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  const rgba = new Uint8ClampedArray(data.buffer, data.byteOffset, data.byteLength);
  const mask = new Uint8Array(info.width * info.height);
  for (let i = 0; i < mask.length; i++) mask[i] = rgba[i * 4 + 3] > 127 ? 1 : 0;
  return { rgba, mask, size: info.width };
}

/** The job spec the Blender script reads (paths relative to the GameSystems root). */
export function jobSpec({ levels, views, tile, switches, jobDir }) {
  const rel = p => relative(GAMESYSTEMS_ROOT, p).split('\\').join('/');
  return {
    levels: levels.map((_, n) => rel(join(jobDir, `L${n}.glb`))), tile, out: rel(join(jobDir, 'out')),
    views: views.map(v => ({ name: v.name, center: v.center, right: v.right, up: v.up, back: v.back, halfSize: v.halfSize })),
    switches: switches.map(s => ({ from: s.from, to: s.to, px: s.px })),
  };
}

/** Copies a level into the job, without the helper geometry the game never draws (hints `hidden`, `__*` materials). */
async function copyLevel(io, from, to, hidden) {
  const doc = await readGlb(io, await readFile(from), from);
  for (const node of doc.getRoot().listNodes()) {
    const mesh = node.getMesh();
    if (!mesh) continue;
    if (hidden(node.getName()) || hidden(mesh.getName())) { node.setMesh(null); continue; }
    for (const prim of mesh.listPrimitives()) if (hidden(prim.getMaterial()?.getName() ?? '')) mesh.removePrimitive(prim);
  }
  await writeFile(to, await io.writeBinary(doc));
}

export async function renderWithBlender({ report: reportPath, opencity, moveTo, farmArgs = ['--remote'], blender = 'blender' }) {
  const report = JSON.parse(await readFile(reportPath, 'utf8'));
  const missing = report.levels.filter(l => !l.file || !existsSync(l.file) || l.written === false);
  if (missing.length) {
    throw new Error(`level file(s) missing: ${missing.map(l => `LOD${l.level} ${l.file}`).join(', ')} (a dry run, or a failed build: rerun build with --keep-failed)`);
  }
  const raw = report.hints ? loadHints(report.hints).raw : (hintsBeside(report.asset) ? loadHints(hintsBeside(report.asset)).raw : {});
  const settings = resolveHints(raw);
  const io = await getIO();
  const parts0 = sceneParts(await readGlb(io, await readFile(report.asset), report.asset), { hidden: settings.hidden });
  const views = makeViews(partsBounds(parts0), settings.views);
  const stem = basename(reportPath).replace(/\.lod-report\.json$/, '');
  const job = `${stem}-${Date.now().toString(36)}`;
  const jobDir = join(GAMESYSTEMS_ROOT, 'renders', 'lod-kit', job);
  const destination = resolve(moveTo ?? join(tmpdir(), 'gs-lod-renders'), job);
  // never leave renders in the checkout: the farm would snapshot (and push) them with the next job
  let moved = false;
  const moveOut = async () => {
    if (moved) return;
    moved = true;
    if (!existsSync(jobDir)) return;
    await mkdir(dirname(destination), { recursive: true });
    try { await rename(jobDir, destination); } catch { await cp(jobDir, destination, { recursive: true }); await rm(jobDir, { recursive: true, force: true }); }
  };
  const onSignal = signal => { moveOut().finally(() => process.exit(signal === 'SIGINT' ? 130 : 143)); };
  process.once('SIGINT', onSignal);
  process.once('SIGTERM', onSignal);

  let sheet = null, code = 1;
  try {
    await mkdir(jobDir, { recursive: true });
    for (const level of report.levels) await copyLevel(io, level.file, join(jobDir, `L${level.level}.glb`), settings.hidden);
    const switches = report.levels.filter(l => l.switch).map(l => ({ from: l.level - 1, to: l.level, ...l.switch }));
    const tile = settings.views.tile;
    const spec = jobSpec({ levels: report.levels, views, tile, switches, jobDir });
    const specPath = join(jobDir, 'views.json');
    await writeFile(specPath, JSON.stringify(spec, null, 1));
    const specRel = relative(GAMESYSTEMS_ROOT, specPath).split(sep).join('/');

    // the farm's own rules: launched from outside the checkout with an absolute --python (the script's git toplevel picks
    // the repo; from inside, the allow-list refuses the path and the job would fall into the local lock queue)
    const gpuRun = join(resolve(opencity), 'scripts', 'gpu-run.mjs');
    const script = join(GAMESYSTEMS_ROOT, 'tools', 'blender', 'lod_sheet.py').split(sep).join('/');
    const args = [gpuRun, ...farmArgs, '--', blender, '--factory-startup', '-b', '--python', script, '--', specRel];
    console.error(`[lod-kit] node ${args.join(' ')}`);
    const child = spawn(process.execPath, args, { cwd: tmpdir(), stdio: ['ignore', 'inherit', 'inherit'],
      env: { ...process.env, OPENCITY_LOCK_ROOT: process.env.OPENCITY_LOCK_ROOT ?? resolve(opencity) } });
    console.error(`[lod-kit] gpu-run pid ${child.pid}`);
    code = await new Promise(done => child.on('exit', c => done(c ?? 1)));

    if (code === 0) {
      const outDir = join(jobDir, 'out');
      const files = new Set(await readdir(outDir));
      const levels = [];
      for (const level of report.levels) {
        const tiles = [];
        for (const view of views) tiles.push(await readTile(join(outDir, `L${level.level}_${view.name}.png`)));
        levels.push({ level: level.level, triangles: level.triangles, primitives: level.primitives, tiles });
      }
      const silhouettes = levels.map((l, i) => i === 0 ? null : Object.fromEntries(views.map((v, k) =>
        [v.name, { changePct: Math.round(maskDiff(levels[0].tiles[k].mask, l.tiles[k].mask).changePct * 100) / 100 }])));
      const shots = [];
      for (const s of switches) {
        if (!files.has(`S${s.to}_prev.png`) || !files.has(`S${s.to}_next.png`)) continue;
        const previous = await readTile(join(outDir, `S${s.to}_prev.png`)), next = await readTile(join(outDir, `S${s.to}_next.png`));
        shots.push({ ...s, previous, next, popPct: popFromImages(previous, next) });
      }
      sheet = (await composeSheet({ title: `${stem}: LOD0-${levels.length - 1} (Blender Workbench)`, levels, views, switches: shots, silhouettes, tile,
        out: join(dirname(reportPath), `${stem}.lod-sheet-blender.png`) })).path;
    }
  } finally {
    await moveOut();
    process.off('SIGINT', onSignal);
    process.off('SIGTERM', onSignal);
  }
  return { code, sheet, renders: destination };
}
