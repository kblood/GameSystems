#!/usr/bin/env node
// Runs the physics parity scenarios against ONE backend and writes the raw metrics as JSON.
//
//   node scripts/parity-run.mjs --backend cannon|jolt [--only brake,wall] [--models aster_sedan,halden_suv] [--out file.json] [--quiet]
//
// --only matches substrings of "<file>.<scenario>" (performance, handling, terrain, damage, stress, adapter, or e.g. damage.crash).
// Exit codes: 0 ran, 3 the backend is unavailable (e.g. the Jolt adapter is not built), 1 scenario errors.
import { writeFileSync } from 'node:fs';
import { resolveBackend, BackendUnavailable, BACKENDS } from '../tests/parity/lib/backends.mjs';
import { runBackend } from '../tests/parity/lib/run.mjs';
import { MODELS } from '../tests/parity/lib/rig.mjs';

const args = process.argv.slice(2);
const flag = name => { const i = args.indexOf(`--${name}`); return i < 0 ? undefined : args[i + 1]; };
if (args.includes('--help') || !flag('backend')) {
  console.error(`usage: parity-run.mjs --backend ${BACKENDS.join('|')} [--only a,b] [--models m1,m2] [--out file] [--quiet]`);
  process.exit(args.includes('--help') ? 0 : 2);
}

let backend;
try { backend = await resolveBackend(flag('backend')); } catch (error) {
  if (error instanceof BackendUnavailable) { console.error(`backend unavailable: ${error.message}`); process.exit(3); }
  throw error;
}
const only = (flag('only') ?? '').split(',').filter(Boolean);
const models = flag('models') ? flag('models').split(',') : MODELS;
const quiet = args.includes('--quiet');
const result = await runBackend(backend, { only, models, log: quiet ? () => {} : message => console.error(message) });
const json = JSON.stringify({ ...result, notes: undefined, generatedAt: new Date().toISOString(), node: process.version }, null, 1);
if (flag('out')) writeFileSync(flag('out'), json); else process.stdout.write(json + '\n');
if (result.errors.length) {
  for (const error of result.errors) console.error(`ERROR ${error.scenario}\n${error.message}`);
  process.exitCode = 1;
}
