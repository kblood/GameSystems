// Validates ASSET.json manifests (schema gamesystems.asset-source.v1) and, when the files are present, their sha256 and size.
//   node tools/asset-sources/manifest.mjs <dir-or-ASSET.json> [more ...]  [--no-hash]
//   node tools/asset-sources/manifest.mjs --update <dir>   recompute sha256 and bytes of every file in <dir>/ASSET.json (adds unlisted files)
//   import { validateManifest, verifyDirectory } from './manifest.mjs'
// Exit code 1 on any problem. Dependency-free: the schema is checked with extensions/vehicle-spec/json-schema.js.
import { createHash } from 'node:crypto';
import { existsSync, readFileSync, readdirSync, statSync, writeFileSync } from 'node:fs';
import { basename, dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { createSchemaValidator } from '../../extensions/vehicle-spec/json-schema.js';

const here = dirname(fileURLToPath(import.meta.url));
export const MANIFEST_SCHEMA = JSON.parse(readFileSync(join(here, 'asset-source.schema.json'), 'utf8'));
const validator = createSchemaValidator([MANIFEST_SCHEMA]);

/** Schema plus the rules a schema cannot say: CC-BY needs an attribution line, ids match the directory, paths are unique and stay inside. */
export function validateManifest(manifest, { dirName } = {}) {
  const r = validator.validate(MANIFEST_SCHEMA.$id, manifest);
  const errors = [...r.errors];
  if (r.ok) {
    if (/^CC-BY/.test(manifest.licence.spdx) && !manifest.attribution?.trim()) errors.push({ path: '/attribution', message: `${manifest.licence.spdx} needs an attribution line` });
    if (manifest.origin.kind === 'upstream' && !manifest.origin.url) errors.push({ path: '/origin/url', message: 'upstream assets need the url they came from' });
    if (dirName && manifest.id !== dirName) errors.push({ path: '/id', message: `id "${manifest.id}" must equal the directory name "${dirName}"` });
    const seen = new Set();
    for (const [i, file] of manifest.files.entries()) {
      if (file.path.split('/').includes('..') || file.path.startsWith('/')) errors.push({ path: `/files/${i}/path`, message: 'must stay inside the directory' });
      if (seen.has(file.path)) errors.push({ path: `/files/${i}/path`, message: `duplicate ${file.path}` });
      seen.add(file.path);
    }
  }
  return { ok: errors.length === 0, errors };
}

/** Rewrite the files list of dir/ASSET.json from the disk: sha256 and bytes for every file, existing roles kept, new files role 'other'. */
export function updateManifest(dir) {
  const file = join(dir, 'ASSET.json');
  const manifest = JSON.parse(readFileSync(file, 'utf8'));
  const roles = new Map((manifest.files ?? []).map(f => [f.path, f.role]));
  manifest.files = listFiles(dir).filter(p => p !== 'ASSET.json').sort().map(path => ({ path, sha256: sha256(join(dir, path)), bytes: statSync(join(dir, path)).size, role: roles.get(path) ?? 'other' }));
  writeFileSync(file, `${JSON.stringify(manifest, null, 2)}
`);
  return manifest;
}

const sha256 = path => createHash('sha256').update(readFileSync(path)).digest('hex');

/** Validate one directory's ASSET.json and, unless hash is false, compare every listed file with the disk. A missing file is a problem. */
export function verifyDirectory(dir, { hash = true } = {}) {
  const problems = [];
  const file = join(dir, 'ASSET.json');
  if (!existsSync(file)) return { ok: false, problems: [`${dir}: no ASSET.json`] };
  let manifest;
  try { manifest = JSON.parse(readFileSync(file, 'utf8')); } catch (error) { return { ok: false, problems: [`${file}: not JSON (${error.message})`] }; }
  const result = validateManifest(manifest, { dirName: basename(resolve(dir)) });
  for (const e of result.errors) problems.push(`${file}${e.path}: ${e.message}`);
  if (result.ok) {
    const listed = new Set(manifest.files.map(f => f.path));
    for (const f of manifest.files) {
      const path = join(dir, f.path);
      if (!existsSync(path)) { problems.push(`${file}: ${f.path} is listed but missing`); continue; }
      if (statSync(path).size !== f.bytes) problems.push(`${path}: size ${statSync(path).size} != ${f.bytes}`);
      else if (hash && sha256(path) !== f.sha256) problems.push(`${path}: sha256 differs from the manifest`);
    }
    for (const extra of listFiles(dir)) if (extra !== 'ASSET.json' && !listed.has(extra)) problems.push(`${dir}: ${extra} is not listed in ASSET.json`);
  }
  return { ok: problems.length === 0, problems, manifest };
}

function listFiles(dir, prefix = '') {
  const out = [];
  for (const entry of readdirSync(join(dir, prefix), { withFileTypes: true })) {
    if (entry.name === '.git') continue;
    const rel = prefix ? `${prefix}/${entry.name}` : entry.name;
    if (entry.isDirectory()) out.push(...listFiles(dir, rel)); else if (entry.name !== 'README.md') out.push(rel);
  }
  return out;
}

/** Every directory under root that has files must have a passing ASSET.json (README.md files are ignored). Returns the problems. */
export function verifyTree(root, options = {}) {
  const problems = [];
  const walk = dir => {
    const entries = readdirSync(dir, { withFileTypes: true }).filter(e => e.name !== '.git');
    const hasAsset = entries.some(e => e.isFile() && e.name === 'ASSET.json');
    if (hasAsset) { problems.push(...verifyDirectory(dir, options).problems); return; }
    const files = entries.filter(e => e.isFile() && e.name !== 'README.md' && e.name !== '.gitattributes' && e.name !== '.gitignore');
    if (files.length && dir !== root) problems.push(`${dir}: has files but no ASSET.json`);
    for (const e of entries) if (e.isDirectory()) walk(join(dir, e.name));
  };
  walk(resolve(root));
  return problems;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const args = process.argv.slice(2).filter(a => !a.startsWith('--'));
  if (process.argv.includes('--update')) {
    for (const dir of args) { const m = updateManifest(dir); console.log(`updated ${dir}/ASSET.json (${m.files.length} files)`); }
    process.exit(args.length ? 0 : 2);
  }
  const hash = !process.argv.includes('--no-hash');
  if (!args.length) { console.error('usage: node tools/asset-sources/manifest.mjs <dir|ASSET.json> [...] [--no-hash]'); process.exit(2); }
  let bad = 0;
  for (const arg of args) {
    const dir = arg.endsWith('ASSET.json') ? dirname(arg) : arg;
    const { ok, problems } = verifyDirectory(dir, { hash });
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${dir}`);
    for (const p of problems) { console.log(`     ${p}`); bad++; }
  }
  process.exit(bad ? 1 : 0);
}
