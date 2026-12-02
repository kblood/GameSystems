#!/usr/bin/env node
// Runs the parity scenarios on two backends (one child process each, in parallel) and compares them.
//
//   node scripts/parity-compare.mjs [--baseline cannon] [--candidate jolt] [--only damage,brake] [--models ...]
//        [--out-dir tests/parity/results] [--all] [--strict] [--known tests/parity/known-issues.json] [--no-known]
//
// Writes <out-dir>/parity-<baseline>-vs-<candidate>.json (every metric with its verdict) and .md (the table).
// --all        print every metric (default: everything that is not a plain pass)
// --strict     known issues also fail the run
// Exit codes: 0 no regressions, 1 regressions beyond tolerance, 2 the candidate is missing or errored (the comparison is void),
//             3 usage / baseline failure.
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, writeFileSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';
import { tmpdir } from 'node:os';
import { compare, failing, markdown } from '../tests/parity/lib/compare.mjs';

const here = dirname(fileURLToPath(import.meta.url)), demo = resolve(here, '..');
const args = process.argv.slice(2);
const flag = (name, fallback) => { const i = args.indexOf(`--${name}`); return i < 0 ? fallback : args[i + 1]; };
const baseline = flag('baseline', 'cannon'), candidate = flag('candidate', 'jolt');
const outDir = resolve(demo, flag('out-dir', 'tests/parity/results'));
const knownPath = resolve(demo, flag('known', 'tests/parity/known-issues.json'));
const knownIssues = !args.includes('--no-known') && existsSync(knownPath) ? JSON.parse(readFileSync(knownPath, 'utf8')) : [];
mkdirSync(outDir, { recursive: true });

function run(backend) {
  const file = resolve(tmpdir(), `parity-${process.pid}-${backend.replace(/\W/g, '_')}.json`);
  const childArgs = [resolve(here, 'parity-run.mjs'), '--backend', backend, '--out', file, '--quiet'];
  for (const name of ['only', 'models']) if (flag(name)) childArgs.push(`--${name}`, flag(name));
  return new Promise(done => {
    let stderr = '';
    const child = spawn(process.execPath, childArgs, { cwd: demo, stdio: ['ignore', 'inherit', 'pipe'] });
    child.stderr.on('data', chunk => { stderr += chunk; });
    child.on('close', code => {
      let result = null;
      if (existsSync(file)) { result = JSON.parse(readFileSync(file, 'utf8')); rmSync(file); }
      done({ backend, code, stderr, result });
    });
  });
}

const t0 = performance.now();
const [base, cand] = await Promise.all([run(baseline), run(candidate)]);
console.error(`ran ${baseline} and ${candidate} in ${((performance.now() - t0) / 1000).toFixed(1)}s`);

if (!base.result) { console.error(`baseline ${baseline} failed (exit ${base.code}):\n${base.stderr}`); process.exit(3); }
if (!cand.result) {
  console.error(`candidate ${candidate} produced no results (exit ${cand.code}) - the comparison is void:\n${cand.stderr}`);
  process.exit(2);
}

const result = compare(base.result, cand.result, { knownIssues });
const stem = resolve(outDir, `parity-${baseline.replace(/\W/g, '_')}-vs-${candidate.replace(/\W/g, '_')}`);
const rows = result.rows.map(r => ({ metric: r.key, [baseline]: r.base, [candidate]: r.cand, delta: r.delta, tolerance: r.tolerance,
  ref: r.ref ?? null, bounds: r.bounds ?? null, verdict: r.verdict, note: r.note ?? null, why: r.why, issue: r.issue?.reason ?? null }));
const errors = { [baseline]: base.result.errors, [candidate]: cand.result.errors };
writeFileSync(`${stem}.json`, JSON.stringify({ baseline, candidate, generatedAt: new Date().toISOString(), counts: result.counts, errors, rows }, null, 1));
const md = markdown(result, { all: args.includes('--all') });
writeFileSync(`${stem}.md`, md);
process.stdout.write(md);
console.error(`wrote ${stem}.json and ${stem}.md`);

const erroredCandidate = cand.result.errors.length > 0;
if (erroredCandidate) for (const e of cand.result.errors) console.error(`${candidate} ERROR ${e.scenario}\n${e.message}`);
if (base.result.errors.length) for (const e of base.result.errors) console.error(`${baseline} ERROR ${e.scenario}\n${e.message}`);
const bad = failing(result, { strict: args.includes('--strict') });
if (bad.length) console.error(`FAIL: ${bad.length} regression(s): ${bad.map(r => r.key).join(', ')}`);
process.exit(erroredCandidate ? 2 : bad.length ? 1 : 0);
