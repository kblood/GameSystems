// Fetches the design-asset sources (.blend files, texture and HDRI sources, reference images) from the private asset remote into a
// local cache, so a clone of the public repo can rebuild art without the sources living in it. The runtime GLBs and one example
// car are in the public repos already; this is only needed to edit or regenerate art.
//
//   node tools/asset-sources/fetch.mjs                       clone or update the cache (default command: fetch)
//   node tools/asset-sources/fetch.mjs fetch --only vehicles/vireo_coupe [--only textures/asphalt01]
//   node tools/asset-sources/fetch.mjs status                where the remote is configured from, and whether it can be reached
//   node tools/asset-sources/fetch.mjs verify                check every ASSET.json (schema, licence rules, sha256) in the cache
//   node tools/asset-sources/fetch.mjs path vehicles/vireo_coupe   print the cache path of one source (for scripts)
//   --require                                                 exit 1 instead of 0 when the remote is missing or unreachable
//
// The remote URL is never stored in a repository. It comes from, in order:
//   1. the environment variable OPENCITY_ASSET_REMOTE
//   2. the file named by OPENCITY_ASSET_REMOTE_FILE, else ~/.opencity/asset-remote (one line)
// The cache is OPENCITY_ASSET_DIR, else <repo>/.asset-sources (ignored by git). Without a reachable remote the script says so and
// exits 0, so a build that does not need sources keeps working.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { verifyTree } from './manifest.mjs';

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), '../..');

export function remoteConfig(env = process.env) {
  if (env.OPENCITY_ASSET_REMOTE?.trim()) return { url: env.OPENCITY_ASSET_REMOTE.trim(), from: 'OPENCITY_ASSET_REMOTE' };
  const file = env.OPENCITY_ASSET_REMOTE_FILE || join(homedir(), '.opencity', 'asset-remote');
  if (existsSync(file)) {
    const url = readFileSync(file, 'utf8').split(/\r?\n/).map(l => l.trim()).find(l => l && !l.startsWith('#'));
    if (url) return { url, from: file };
  }
  return { url: null, from: null };
}
export const cacheDir = (env = process.env) => resolve(env.OPENCITY_ASSET_DIR || join(repoRoot, '.asset-sources'));

// Never prompt, never hang: key auth only and a short connect timeout (an ssh remote on a LAN box that is off must fail fast).
const gitEnv = { ...process.env, GIT_TERMINAL_PROMPT: '0', GIT_SSH_COMMAND: process.env.GIT_SSH_COMMAND || 'ssh -o BatchMode=yes -o ConnectTimeout=6 -o StrictHostKeyChecking=accept-new' };
function git(args, options = {}) {
  const run = spawnSync('git', args, { encoding: 'utf8', env: gitEnv, timeout: options.timeoutMs ?? 120000, cwd: options.cwd });
  return { ok: run.status === 0, out: (run.stdout ?? '').trim(), err: (run.stderr ?? '').trim() || (run.error ? String(run.error.message) : '') };
}
const reachable = url => git(['ls-remote', '--exit-code', url, 'HEAD'], { timeoutMs: 20000 });

function parse(argv) {
  const opts = { command: 'fetch', only: [], require: false, rest: [] };
  const args = [...argv];
  if (args[0] && !args[0].startsWith('--')) opts.command = args.shift();
  while (args.length) {
    const a = args.shift();
    if (a === '--only') opts.only.push(args.shift());
    else if (a === '--require') opts.require = true;
    else opts.rest.push(a);
  }
  return opts;
}

function stop(message, opts, code = 0) { console.log(message); process.exit(opts.require ? 1 : code); }

export function main(argv = process.argv.slice(2)) {
  const opts = parse(argv);
  const dir = cacheDir();
  const remote = remoteConfig();

  if (opts.command === 'path') {
    const target = opts.rest[0];
    if (!target) { console.error('usage: fetch.mjs path <vehicles/<id>>'); process.exit(2); }
    const full = join(dir, target);
    if (!existsSync(full)) stop(`not fetched: ${full} (run: node tools/asset-sources/fetch.mjs --only ${target})`, opts, 3);
    console.log(full); return;
  }
  if (opts.command === 'verify') {
    if (!existsSync(join(dir, '.git'))) stop(`no asset cache at ${dir}; nothing to verify (run fetch first)`, opts);
    const problems = verifyTree(dir);
    for (const p of problems) console.log(`FAIL ${p}`);
    console.log(problems.length ? `${problems.length} problem(s)` : 'ok: every directory has a valid ASSET.json and matching files');
    process.exit(problems.length ? 1 : 0);
  }

  if (!remote.url) {
    stop('Asset sources are not configured on this machine, so nothing was fetched. The exported GLBs and the example car are in the repo; you only need the\n' +
      'sources to edit art. To enable: set OPENCITY_ASSET_REMOTE=<git url> or put the url on one line in ~/.opencity/asset-remote (see docs/ASSET_SOURCES.md).', opts);
  }
  const probe = reachable(remote.url);
  if (opts.command === 'status') {
    console.log(`remote : ${redact(remote.url)} (from ${remote.from})\ncache  : ${dir} (${existsSync(join(dir, '.git')) ? 'present' : 'not fetched'})\nreach  : ${probe.ok ? 'yes' : `no (${firstLine(probe.err)})`}`);
    process.exit(0);
  }
  if (opts.command !== 'fetch') { console.error(`unknown command ${opts.command}`); process.exit(2); }
  if (!probe.ok) {
    const cached = existsSync(join(dir, '.git'));
    stop(`The asset remote is not reachable (${firstLine(probe.err)}); ${cached ? `using the existing cache at ${dir}` : 'no cache yet, so no sources are available'}. Nothing was changed.`, opts);
  }
  mkdirSync(dirname(dir), { recursive: true });
  const fresh = !existsSync(join(dir, '.git'));
  if (fresh) {
    const clone = git(['clone', '--no-checkout', '--depth', '1', remote.url, dir], { timeoutMs: 600000 });
    if (!clone.ok) stop(`Clone failed: ${firstLine(clone.err)}. Nothing was changed.`, opts);
  }
  // exFAT and other no-chmod disks reject file modes; the cache is a plain read/edit copy, so ignore them.
  git(['config', 'core.fileMode', 'false'], { cwd: dir });
  const sparse = opts.only.length
    ? git(['sparse-checkout', 'set', '--no-cone', ...opts.only.map(p => `/${p.replace(/^\/+|\/+$/g, '')}/`), '/.gitattributes'], { cwd: dir })
    : git(['sparse-checkout', 'disable'], { cwd: dir });
  if (!sparse.ok && opts.only.length) stop(`Could not limit the checkout to ${opts.only.join(', ')}: ${firstLine(sparse.err)}`, opts, 1);
  if (fresh) {
    const checkout = git(['checkout'], { cwd: dir, timeoutMs: 600000 });
    if (!checkout.ok) stop(`Checkout failed: ${firstLine(checkout.err)}`, opts, 1);
  } else {
    // Fast-forward only: local edits in the cache are never overwritten. A conflict is reported and left to the user.
    // No --depth here: the clone is shallow already, and a depth-1 fetch of a tip more than one commit ahead cuts its
    // history off above the cache's own commit, so the fast-forward fails as "unrelated histories". A plain fetch
    // brings the missing commits down to the cache's tip and the cache stays shallow below it.
    const pull = git(['fetch', 'origin', 'HEAD'], { cwd: dir, timeoutMs: 600000 });
    if (!pull.ok) stop(`Fetch failed: ${firstLine(pull.err)}; keeping the existing cache.`, opts);
    const merge = git(['merge', '--ff-only', 'FETCH_HEAD'], { cwd: dir });
    if (!merge.ok) stop(`Could not fast-forward the cache (${firstLine(merge.err)}). Commit or discard local edits in ${dir}, then run fetch again.`, opts, 1);
  }
  console.log(`asset sources ready in ${dir}${opts.only.length ? ` (${opts.only.join(', ')})` : ''}. Verify: node tools/asset-sources/fetch.mjs verify`);
}

const firstLine = text => (text || 'unknown error').split('\n')[0].slice(0, 200);
/** Print the remote without a user name, so a pasted status never leaks the account. */
const redact = url => url.replace(/^([a-z+]+:\/\/)?[^@/]*@/i, '$1***@');

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) main();
