// Verdict logic and report rendering for cannon vs Jolt (or any backend pair).
//
// verdicts
//   pass        within tolerance of the baseline, or both inside the validity bounds
//   better      outside tolerance, and the candidate is closer to the analytic reference / inside the bounds where the baseline
//               is not / moved in the metric's good direction. Never fails the run.
//   info        outside tolerance on a metric that has no verdict (chaotic or informational). Never fails the run.
//   known       a regression listed in known-issues.json (suspected cause documented). Fails only with --strict.
//   regression  outside tolerance in the bad direction, outside the bounds, or missing/non-finite. Fails the run.
import { specFor, allowed, describeTolerance } from './specs.mjs';

const finite = v => typeof v === 'number' && Number.isFinite(v);
// JSON has no Infinity: a null bound is open.
const inside = (bounds, v) => !bounds || (v >= (bounds[0] ?? -Infinity) && v <= (bounds[1] ?? Infinity));

export function judge(key, base, cand, ref, bounds) {
  const spec = specFor(key), tolerance = describeTolerance(spec);
  const out = { key, spec, tolerance, why: spec.why, base, cand, ref, bounds, delta: finite(base) && finite(cand) ? cand - base : NaN };
  const done = (verdict, note) => ({ ...out, verdict, note });
  if (!finite(cand) && finite(base)) return done('regression', 'candidate is missing or not finite');
  if (!finite(base) && !finite(cand)) return done('pass', 'both NaN');
  if (!finite(base)) return done('info', 'baseline is missing or not finite');

  if (bounds) {
    const okC = inside(bounds, base), okJ = inside(bounds, cand);
    if (!okJ) return done('regression', okC ? 'outside the validity bounds' : 'outside the validity bounds (the baseline is too)');
    if (!okC) return done('better', 'inside the validity bounds where the baseline is not');
  }
  const tol = allowed(spec, base, cand);
  if (Math.abs(cand - base) <= tol) return done('pass');
  if (spec.dir === 'info') return done('info', 'differs; no verdict for this metric');

  if (finite(ref) && (spec.dir === 'target' || spec.trust)) {
    const eb = Math.abs(base - ref), ec = Math.abs(cand - ref);
    if (ec <= eb) return done('better', `closer to the analytic reference ${ref} (error ${ec.toPrecision(3)} vs ${eb.toPrecision(3)})`);
    if (ec <= allowed(spec, ref, cand)) return done('pass', 'within tolerance of the analytic reference');
    return done('regression', `further from the analytic reference ${ref} (error ${ec.toPrecision(3)} vs ${eb.toPrecision(3)})`);
  }
  if (spec.dir === 'lower') return done(cand < base ? 'better' : 'regression', cand < base ? 'lower is better' : 'higher than the baseline');
  if (spec.dir === 'higher') return done(cand > base ? 'better' : 'regression', cand > base ? 'higher is better' : 'lower than the baseline');
  return done(bounds ? 'pass' : 'regression', bounds ? 'differs, but inside the validity bounds' : 'differs beyond tolerance');
}

/** Match a regression against known-issues.json: [{ match: "regex over the full key", reason, owner }]. */
export function known(key, issues = []) {
  return issues.find(issue => new RegExp(issue.match).test(key));
}

export function compare(baseRun, candRun, { knownIssues = [] } = {}) {
  const rows = [];
  const keys = new Set([...Object.keys(baseRun.metrics), ...Object.keys(candRun.metrics)]);
  for (const key of keys) {
    const row = judge(key, baseRun.metrics[key], candRun.metrics[key],
      candRun.refs?.[key] ?? baseRun.refs?.[key], candRun.bounds?.[key] ?? baseRun.bounds?.[key]);
    if (row.verdict === 'regression') {
      const issue = known(key, knownIssues);
      if (issue) { row.verdict = 'known'; row.issue = issue; }
    }
    rows.push(row);
  }
  const counts = { pass: 0, better: 0, info: 0, known: 0, regression: 0 };
  for (const row of rows) counts[row.verdict]++;
  return { rows, counts, baseline: baseRun.backend, candidate: candRun.backend };
}

export const failing = (result, { strict = false } = {}) =>
  result.rows.filter(row => row.verdict === 'regression' || (strict && row.verdict === 'known'));

const fmt = v => !finite(v) ? String(v) : v === 0 ? '0' : Math.abs(v) >= 1e4 || Math.abs(v) < 1e-3 ? v.toExponential(2) : +v.toPrecision(4) + '';
const ORDER = { regression: 0, known: 1, better: 2, info: 3, pass: 4 };

/** Markdown: summary counts, then the table of every row that is not a plain pass (or all rows with { all: true }). */
export function markdown(result, { all = false, title = 'Physics parity' } = {}) {
  const { counts, rows } = result;
  const lines = [`# ${title}: ${result.baseline} vs ${result.candidate}`, '',
    `${rows.length} metrics: **${counts.pass} pass**, ${counts.better} better, ${counts.info} info, ${counts.known} known, **${counts.regression} regression**`, '',
    `| metric | ${result.baseline} | ${result.candidate} | delta | tolerance | ref | verdict |`, '|---|---:|---:|---:|---|---:|---|'];
  const shown = (all ? rows : rows.filter(row => row.verdict !== 'pass')).slice().sort((a, b) => ORDER[a.verdict] - ORDER[b.verdict] || a.key.localeCompare(b.key));
  for (const row of shown) {
    lines.push(`| ${row.key} | ${fmt(row.base)} | ${fmt(row.cand)} | ${fmt(row.delta)} | ${row.tolerance} | ${finite(row.ref) ? fmt(row.ref) : ''} | ${row.verdict}${row.note ? ` (${row.note})` : ''} |`);
  }
  return lines.join('\n') + '\n';
}

/** Per tolerance rule: how many metrics, verdict counts and the rationale; for the doc and the report appendix. */
export function ruleSummary(result) {
  const byRule = new Map();
  for (const row of result.rows) {
    const id = row.spec.id.replace(/\d+/g, '#');
    const entry = byRule.get(id) ?? { id, tolerance: row.tolerance, why: row.why, n: 0, counts: {} };
    entry.n++; entry.counts[row.verdict] = (entry.counts[row.verdict] ?? 0) + 1;
    byRule.set(id, entry);
  }
  return [...byRule.values()];
}
