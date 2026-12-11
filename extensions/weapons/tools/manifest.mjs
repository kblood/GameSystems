// Write export/weapons/manifest.json (gamesystems.weapon-manifest.v1) from the catalog, validation.json, CREDITS.json and
// the exported GLBs (triangles, draw calls, materials, textures and bytes are measured on every LOD file).
//   node extensions/weapons/tools/manifest.mjs           write
//   node extensions/weapons/tools/manifest.mjs --check   exit 1 when the committed manifest is stale or invalid
import { readFileSync, writeFileSync, readdirSync, existsSync, statSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildManifest, validateManifest } from '../manifest.js';

const here = dirname(fileURLToPath(import.meta.url));
const repo = resolve(here, '../../..');
export const PATHS = {
  catalog: resolve(repo, 'extensions/weapons/catalog.json'),
  exportDir: resolve(repo, 'export/weapons'),
  validation: resolve(repo, 'export/weapons/validation.json'),
  credits: resolve(repo, 'export/weapons/CREDITS.json'),
  manifest: resolve(repo, 'export/weapons/manifest.json'),
};

/** Triangles, primitives (draw calls), materials, textures and bytes of a GLB, read from its JSON chunk. */
export function measureGlb(path) {
  const data = readFileSync(path);
  if (data.readUInt32LE(0) !== 0x46546c67) throw new Error(`${path}: not a GLB`);
  const length = data.readUInt32LE(12);
  const doc = JSON.parse(data.subarray(20, 20 + length).toString('utf8'));
  let triangles = 0, drawCalls = 0;
  const meshUse = new Map();
  for (const node of doc.nodes ?? []) if (node.mesh !== undefined) meshUse.set(node.mesh, (meshUse.get(node.mesh) ?? 0) + 1);
  for (const [index, uses] of meshUse) {
    for (const primitive of doc.meshes[index].primitives) {
      const count = primitive.indices !== undefined ? doc.accessors[primitive.indices].count : doc.accessors[primitive.attributes.POSITION].count;
      triangles += (count / 3) * uses;
      drawCalls += uses;
    }
  }
  return { triangles, drawCalls, materials: (doc.materials ?? []).length, textures: (doc.images ?? []).length, bytes: statSync(path).size };
}

export function measureAll(dir = PATHS.exportDir) {
  const glbs = {};
  for (const file of readdirSync(dir).filter(name => name.endsWith('.glb')).sort()) glbs[file] = measureGlb(resolve(dir, file));
  return glbs;
}

export function render() {
  const catalog = JSON.parse(readFileSync(PATHS.catalog, 'utf8'));
  const validation = JSON.parse(readFileSync(PATHS.validation, 'utf8'));
  const credits = existsSync(PATHS.credits) ? JSON.parse(readFileSync(PATHS.credits, 'utf8')) : null;
  const manifest = buildManifest({ catalog, glbs: measureAll(), validation, credits });
  return { manifest, text: `${JSON.stringify(manifest, null, 2)}\n` };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const { manifest, text } = render();
  const { ok, errors } = validateManifest(manifest);
  if (!ok) {
    console.error(`manifest invalid:\n  ${errors.join('\n  ')}`);
    process.exitCode = 1;
  } else if (process.argv.includes('--check')) {
    const current = existsSync(PATHS.manifest) ? readFileSync(PATHS.manifest, 'utf8').replace(/\r\n/g, '\n') : '';
    if (current !== text) {
      console.error('export/weapons/manifest.json is stale: run node extensions/weapons/tools/manifest.mjs');
      process.exitCode = 1;
    } else console.log(`manifest OK: ${manifest.weapons.length} weapons`);
  } else {
    writeFileSync(PATHS.manifest, text);
    const lod2 = manifest.weapons.filter(w => w.lods.some(l => l.level === 2)).length;
    console.log(`wrote export/weapons/manifest.json: ${manifest.weapons.length} weapons, ${lod2} with LOD2`);
  }
}
