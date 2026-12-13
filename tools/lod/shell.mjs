#!/usr/bin/env node
// GameSystems LOD shell CLI: a full model -> one closed, one-material mesh per level (traffic cars, parked cars, crowds of props),
// each held to the full model with back faces culled. Exit 2 when a level lost a panel. See README.md, "Shell".
//
//   node tools/lod/shell.mjs build <lod0.glb> --spec <shell.json> [--out-dir D] [--report r.json] [--keep-failed]
//   node tools/lod/shell.mjs check <lod0.glb> <level.glb> [...] --spec <shell.json>
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { basename, dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { compareCoverage, packReference, referenceViews } from './lib/coverage.mjs';
import { floats, getIO, readGlb } from './lib/inspect.mjs';
import { buildShell, collect, resolveShellSpec, shellGlb } from './lib/shell.mjs';

export const USAGE = `usage:
  shell build <lod0.glb> --spec <shell.json> [--out-dir D] [--report <file>] [--part-scale 25] [--keep-failed]
  shell check <lod0.glb> <level.glb> [<level.glb> ...] --spec <shell.json> [--part-scale 25]
build writes <stem>.<level>.glb (POSITION, NORMAL, part id in COLOR_0 red) and <stem>.coverage.bin (the reference views).
exit: 0 ok, 2 a level lost part of the surface (not written without --keep-failed), 1 usage or error`;

const line = (name, l) => `${name}: ${l.triangles} triangles, ${l.ok ? 'ok' : 'LOST'}: ${l.lostPct} % of the worst view, largest piece ${l.largestCm2} cm2`;

/** The triangles of a shell GLB (one mesh, part id in COLOR_0 red). */
export function shellTriangles(doc, partScale = 25) {
  const positions = [], part = [];
  for (const mesh of doc.getRoot().listMeshes()) for (const prim of mesh.listPrimitives()) {
    const p = floats(prim.getAttribute('POSITION')), colour = prim.getAttribute('COLOR_0'), at = [], index = prim.getIndices().getArray();
    for (let i = 0; i < index.length; i++) for (let k = 0; k < 3; k++) positions.push(p[index[i] * 3 + k]);
    for (let i = 0; i < index.length; i += 3) part.push(colour ? Math.round((colour.getElement(index[i], at)[0] * 255) / partScale) : 0);
  }
  return { positions: Float32Array.from(positions), part: Uint8Array.from(part) };
}

export async function main(argv) {
  const [command, ...rest] = argv, positional = [], flags = {};
  for (let i = 0; i < rest.length; i++) { const a = rest[i]; if (!a.startsWith('--')) positional.push(a); else if (a === '--keep-failed') flags['keep-failed'] = true; else { const [k, v] = a.slice(2).split('=', 2); flags[k] = v ?? rest[++i]; } }
  if (!['build', 'check'].includes(command) || !flags.spec || positional.length < (command === 'check' ? 2 : 1)) { console.error(USAGE); return 1; }
  const raw = JSON.parse(await readFile(flags.spec, 'utf8')), io = await getIO(), partScale = Number(flags['part-scale'] ?? 25);
  const doc = await readGlb(io, await readFile(positional[0]), positional[0]);
  let ok = true;
  if (command === 'check') {
    const spec = resolveShellSpec(raw), reference = referenceViews(collect(doc, spec), spec.coverage);
    for (const file of positional.slice(1)) {
      const tris = shellTriangles(await readGlb(io, await readFile(file), file), partScale), level = spec.levels.find(l => basename(file).includes(`.${l.name}.`));
      const limit = { ...spec.coverage, ...level?.coverage }, c = compareCoverage(tris, reference, limit), pass = c.lostPct <= limit.maxLostPct && c.largestCm2 <= limit.maxPieceCm2;
      console.log(line(basename(file), { triangles: tris.part.length, ok: pass, ...c })); ok &&= pass;
    }
    return ok ? 0 : 2;
  }
  const stem = basename(positional[0]).replace(/\.glb$/i, ''), out = resolve(flags['out-dir'] ?? dirname(positional[0]));
  const { levels, reference, report } = await buildShell(doc, raw);
  await mkdir(out, { recursive: true });
  for (const l of levels) {
    ok &&= l.ok;
    console.log(line(`${stem}.${l.name}`, { ...l, ...l.coverage }));
    if (l.ok || flags['keep-failed']) await writeFile(join(out, `${stem}.${l.name}.glb`), await shellGlb(l, { name: `${stem}_${l.name}`, partScale }));
  }
  await writeFile(join(out, `${stem}.coverage.bin`), packReference(reference));
  if (flags.report) await writeFile(flags.report, JSON.stringify(report, null, 1) + '\n');
  return ok ? 0 : 2;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main(process.argv.slice(2)).then(code => { process.exitCode = code; }, error => { console.error(error.message); process.exitCode = 1; });
