// Cross-check: the missions kit's runner.js (the source of the Unity runner goldens) against OpenCity's own copy,
// src/game/missions/runner.js with its engine src/game/missions/gamesystems.js, which the browser build plays.
// Replays every frame of runner.golden.json (the same mission, frame times, failure reasons and reported worlds) through
// OpenCity's runner and compares what it returns, how often it reads the world, the host calls (enter, finish, restore),
// the current mission and objective and the objective state. It also checks that missions.export.json still carries
// OpenCity's mission data (every field of src/game/missions/data.js, the grid offsets as anchors).
//
//   node check-opencity.mjs <OpenCity checkout> [<OpenCity git ref, default: the working tree>]
//
// Exit 0 when everything agrees exactly. Writes nothing into either repository (it stages a temp folder with OpenCity's
// files and this repository's extensions as their vendor folder).
import { execFileSync } from 'node:child_process';
import { cpSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { isDeepStrictEqual } from 'node:util';

const here = dirname(fileURLToPath(import.meta.url));
const gameSystems = resolve(here, '../../../..');
const [openCity, ref] = process.argv.slice(2);
if (!openCity) { console.error('usage: node check-opencity.mjs <OpenCity dir> [ref]'); process.exit(2); }

const stage = mkdtempSync(join(tmpdir(), 'u8core-opencity-'));
const problems = [];
let frames = 0;
try {
  const read = file => (ref
    ? execFileSync('git', ['-C', openCity, 'show', `${ref}:${file}`], { encoding: 'utf8' })
    : readFileSync(join(openCity, file), 'utf8'));
  mkdirSync(join(stage, 'src/game/missions'), { recursive: true });
  for (const file of ['runner.js', 'gamesystems.js', 'data.js']) writeFileSync(join(stage, 'src/game/missions', file), read(`src/game/missions/${file}`));
  for (const kit of ['host', 'checkpoint']) cpSync(join(gameSystems, 'extensions', kit), join(stage, 'src/vendor/extensions', kit), { recursive: true });
  writeFileSync(join(stage, 'package.json'), '{"type":"module"}');
  const { createMissionRunner } = await import(pathToFileURL(join(stage, 'src/game/missions/runner.js')).href);
  const { missions } = await import(pathToFileURL(join(stage, 'src/game/missions/data.js')).href);

  // 1. The export carries OpenCity's data.
  const exported = JSON.parse(readFileSync(join(here, 'missions.export.json'), 'utf8'));
  const anchors = new Map(exported.anchors.map(a => [a.name, a]));
  if (exported.missions.length !== missions.length) problems.push(`export has ${exported.missions.length} missions, OpenCity ${missions.length}`);
  for (const source of missions) {
    const m = exported.missions.find(item => item.id === source.id);
    if (!m) { problems.push(`${source.id}: not exported`); continue; }
    for (const key of ['name', 'contact', 'payout']) if (m[key] !== source[key]) problems.push(`${source.id}.${key}: export ${m[key]}, OpenCity ${source[key]}`);
    if (m.repeat !== Boolean(source.repeat)) problems.push(`${source.id}.repeat differs`);
    if (!isDeepStrictEqual(anchors.get(m.start)?.grid, source.start)) problems.push(`${source.id}.start differs`);
    if (source.model && (m.vehicle?.model !== source.model || m.vehicle?.locked !== Boolean(source.locked) ||
      !isDeepStrictEqual(anchors.get(m.vehicle?.anchor)?.grid, source.vehicle))) problems.push(`${source.id}.vehicle differs`);
    source.objectives.forEach((objective, i) => {
      const { index, anchor, ...rest } = m.objectives[i] ?? {};
      const { at, ...want } = objective;
      if (index !== i || !isDeepStrictEqual(rest, want)) problems.push(`${source.id}/${i}: fields differ`);
      if (!isDeepStrictEqual(at ?? null, anchor ? anchors.get(anchor)?.grid : null)) problems.push(`${source.id}/${i}: place differs`);
    });
  }

  // 2. OpenCity's runner on the golden frames.
  const golden = JSON.parse(readFileSync(join(here, 'runner.golden.json'), 'utf8'));
  for (const run of golden.runs) {
    const mission = exported.missions.find(m => m.id === run.mission);
    let world = null, worldCalls = 0, captures = 0;
    const calls = [];
    const runner = createMissionRunner({
      world: () => { worldCalls++; return world; },
      capture: () => ({ capture: ++captures }),
      restore: snapshot => calls.push(['restore', snapshot]),
      enter: (objective, index, retry = false) => calls.push(['enter', index, objective.type, retry]),
      finish: completed => calls.push(['finish', completed.id]),
    });
    run.frames.forEach((frame, f) => {
      let returned = null;
      if (frame.op === 'start') returned = runner.start(mission);
      else if (frame.op === 'retry') returned = runner.retry();
      else if (frame.op === 'cancel') runner.cancel();
      else { world = frame.world; runner.step(frame.dt, frame.reason ?? undefined); }
      const got = { returned, worldCalls, calls: JSON.parse(JSON.stringify(calls)), mission: runner.mission?.id ?? null,
        index: runner.objective ? runner.objective.index : null, state: runner.state() };
      for (const key of Object.keys(got)) {
        if (!isDeepStrictEqual(got[key], frame[key])) problems.push(`${run.mission} ${run.script} frame ${f} ${key}: OpenCity ${JSON.stringify(got[key])}, kit ${JSON.stringify(frame[key])}`);
      }
      calls.length = 0;
      worldCalls = 0;
      frames++;
    });
  }
} finally {
  rmSync(stage, { recursive: true, force: true });
}
for (const line of problems.slice(0, 30)) console.error(`check-opencity: ${line}`);
console.log(`check-opencity: ${frames} runner frames replayed through OpenCity${ref ? ` ${ref}` : ''}; ${problems.length} difference(s)`);
process.exitCode = problems.length ? 1 : 0;
