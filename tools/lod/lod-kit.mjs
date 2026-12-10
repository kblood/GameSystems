#!/usr/bin/env node
// GameSystems LOD kit CLI. One command: LOD0 GLB (+ <asset>.lod.json hints) -> LOD1..N GLBs, one JSON report, one
// contact sheet PNG; exit 2 when a hard check fails. See README.md.
//
//   node tools/lod/lod-kit.mjs build <lod0.glb> [--hints h.lod.json] [--levels N] [--out-dir D] [--report-dir D] [--no-sheet] [--dry-run] [--keep-failed] [--force] [--json]
//   node tools/lod/lod-kit.mjs check <lod0.glb> <lod1.glb> [<lod2.glb> ...] [--hints h.lod.json] [--report-dir D] [--no-sheet] [--json]
//   node tools/lod/lod-kit.mjs hints <lod0.glb> [--preset vehicle|prop|person] [--write]   starter hints (stdout, or <stem>.lod.json)
//   node tools/lod/lod-kit.mjs render <report.json> --opencity <OpenCity checkout> [--blender <exe>] [--move-to D] [--farm-arg=X ...]
//                                                                                    Blender sheet through gpu-run
import { existsSync } from 'node:fs';
import { writeFile } from 'node:fs/promises';
import { basename, dirname, extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { runKit } from './lib/kit.mjs';
import { starterHints } from './lib/starter.mjs';

export const USAGE = `usage:
  lod-kit build <lod0.glb> [--hints <file>] [--levels N] [--out-dir D] [--report-dir D] [--no-sheet] [--dry-run] [--keep-failed] [--force] [--json]
  lod-kit check <lod0.glb> <lod1.glb> [<lod2.glb> ...] [--hints <file>] [--report-dir D] [--no-sheet] [--json]
  lod-kit hints <lod0.glb> [--preset vehicle|prop|person] [--write]
  lod-kit render <report.json> --opencity <dir> [--blender <exe>] [--move-to D] [--farm-arg=<gpu-run option> ...]  (default farm args: --remote --lane=lod-kit)
LOD files are written only when every check passes (--keep-failed writes them anyway); a file the kit did not make is never
overwritten without --force.
exit: 0 ok, 2 a hard check failed, 1 usage or error`;

export function parseArgs(argv) {
  const [command, ...rest] = argv;
  const positional = [], flags = {}, farmArgs = [];
  for (let i = 0; i < rest.length; i++) {
    const a = rest[i];
    if (a.startsWith('--farm-arg=')) { farmArgs.push(a.slice('--farm-arg='.length)); continue; }
    if (!a.startsWith('--')) { positional.push(a); continue; }
    const [key, inline] = a.slice(2).split('=', 2);
    if (['no-sheet', 'dry-run', 'json', 'keep-failed', 'force', 'write'].includes(key)) flags[key] = true;
    else flags[key] = inline ?? rest[++i];
  }
  return { command, positional, flags, farmArgs };
}

function printCompact(report) {
  const lines = [report.summary];
  for (const l of report.levels.slice(1)) {
    lines.push(`  LOD${l.level}: ${l.triangles} tris (${(l.ratio * 100).toFixed(1)}%), ${l.primitives} draws, ${l.materials} materials, ${(l.bytes / 1024).toFixed(0)} KiB, drift ${l.boundsDriftPct}%` +
      (l.error ? `, err max ${l.error.maxM} m` : '') + (l.dropped?.length ? `, dropped ${l.dropped.length}` : '') + (l.merged?.length ? `, merged ${l.merged.length}` : '') +
      (l.collapsed?.length ? `, collapsed ${l.collapsed.length}` : '') + (l.sloppy?.length ? `, sloppy ${l.sloppy.length}` : '') + (l.written === false ? ', NOT written' : '') +
      (l.switch ? `, switch ${l.switch.distanceM} m ${l.switch.px} px pop ${l.switch.popPct}%` : ''));
  }
  for (const f of report.checks.failed) lines.push(`  FAIL ${f.id} LOD${f.level}: ${f.detail}`);
  for (const w of report.warnings.slice(0, 12)) lines.push(`  warn ${w.kind}${w.level ? ` LOD${w.level}` : ''}: ${w.message}${w.suggest ? `  suggest ${JSON.stringify(w.suggest)}` : ''}${w.orSuggest ? `  or ${JSON.stringify(w.orSuggest)}` : ''}`);
  if (report.warnings.length > 12) lines.push(`  ... ${report.warnings.length - 12} more warnings in the report`);
  lines.push(`report ${report.reportPath}`);
  if (report.sheet) lines.push(`sheet  ${report.sheet}`);
  console.log(lines.join('\n'));
}

export async function main(argv) {
  const { command, positional, flags, farmArgs } = parseArgs(argv);
  if (command === 'build' || command === 'check') {
    if (!positional[0] || (command === 'check' && positional.length < 2)) throw new UsageError();
    if (command === 'build' && positional.length > 1) throw new UsageError(`build takes one LOD0 file (got ${positional.length}); did you mean check?`);
    if (flags.levels !== undefined && !/^[1-6]$/.test(String(flags.levels))) throw new UsageError(`--levels must be 1-6 (got ${flags.levels})`);
    const report = await runKit({
      mode: command, input: positional[0], levelFiles: positional.slice(1), hints: flags.hints,
      levels: flags.levels ? Number(flags.levels) : undefined, outDir: flags['out-dir'], reportDir: flags['report-dir'],
      sheet: !flags['no-sheet'], dryRun: Boolean(flags['dry-run']), keepFailed: Boolean(flags['keep-failed']), force: Boolean(flags.force),
    });
    if (flags.json) console.log(JSON.stringify(report, null, 1)); else printCompact(report);
    return report.ok ? 0 : 2;
  }
  if (command === 'hints') {
    if (!positional[0]) throw new UsageError();
    const text = `${JSON.stringify(await starterHints(positional[0], { preset: flags.preset }), null, 2)}
`;
    if (!flags.write) { process.stdout.write(text); return 0; }
    const target = join(dirname(resolve(positional[0])), `${basename(positional[0], extname(positional[0]))}.lod.json`);
    if (existsSync(target) && !flags.force) throw new Error(`${target} exists; edit it, or pass --force to replace it`);
    await writeFile(target, text);
    console.log(`hints  ${target}`);
    return 0;
  }
  if (command === 'render') {
    if (!positional[0] || !flags.opencity) throw new UsageError();
    const { renderWithBlender } = await import('./lib/blender-sheet.mjs');
    const result = await renderWithBlender({ report: positional[0], opencity: flags.opencity, moveTo: flags['move-to'], blender: flags.blender ?? 'blender',
      farmArgs: farmArgs.length ? farmArgs : ['--remote', '--lane=lod-kit'] });
    console.log(`sheet  ${result.sheet}\nrenders ${result.renders}`);
    return result.code;
  }
  throw new UsageError();
}

class UsageError extends Error { constructor(why = null) { super(why ? `${why}
${USAGE}` : USAGE); this.usage = true; } }

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).then(code => { process.exitCode = code; }, error => {
    console.error(error.usage ? error.message : (error.stack ?? error.message));
    process.exitCode = 1;
  });
}
