// Runs the scenario set against one backend and returns { backend, metrics, refs, bounds, errors, timings }.
import { MODELS } from './rig.mjs';

export async function loadScenarios() {
  const files = ['performance', 'handling', 'terrain', 'damage', 'stress', 'adapter', 'truck'];
  const all = [];
  for (const f of files) {
    try { all.push(...(await import(`../scenarios/${f}.mjs`)).scenarios.map(s => ({ ...s, file: f }))); }
    catch (error) { if (error?.code !== 'ERR_MODULE_NOT_FOUND' || !String(error.message).includes(`${f}.mjs`)) throw error; }
  }
  return all;
}

/** only: array of substrings; a scenario runs when its `file`, `id` or `${file}.${id}` contains one (empty = all). */
export async function runBackend(backend, { only = [], models = MODELS, log = () => {} } = {}) {
  const out = { backend: backend.name, metrics: {}, refs: {}, bounds: {}, errors: [], timingsMs: {}, notes: {} };
  for (const s of await loadScenarios()) {
    const key = `${s.file}.${s.id}`;
    if (only.length && !only.some(o => key.includes(o))) continue;
    const jobs = s.perModel ? models.filter(m => !s.models || s.models.includes(m)).map(m => [m, `${key}[${m}]`]) : [[undefined, key]];
    for (const [model, label] of jobs) {
      const t0 = performance.now();
      try {
        const r = await s.run({ backend }, model);
        Object.assign(out.metrics, r.metrics);
        Object.assign(out.refs, r.refs ?? {});
        Object.assign(out.bounds, r.bounds ?? {});
        if (r.notes) out.notes[label] = r.notes;
      } catch (error) {
        out.errors.push({ scenario: label, message: String(error?.stack ?? error).split('\n').slice(0, 6).join('\n') });
      }
      out.timingsMs[label] = Math.round(performance.now() - t0);
      log(`${backend.name} ${label} ${out.timingsMs[label]}ms`);
    }
  }
  return out;
}
