// Stages the JS source of truth of com.gamesystems.crowd into a temp folder, straight from git objects (no checkout is
// modified and no vendor fetch is needed):
//   OpenCity <ref>:  src/systems/population/{index,motion}.js, src/systems/scheduler/index.js, src/game/people/appearance.js,
//                    src/game/city/{districts,real-graph,scale}.js
//   GameSystems at the commit OpenCity's vendor.lock.json pins: extensions/ai/*.js (steering, math, world), extensions/world-layout/*.js
//                    (read from this repository's object store, which has every main commit)
// Returns { stage, openCityCommit, gameSystemsCommit, load(rel), dispose() }.
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
export const gameSystems = resolve(here, '../../../..');

const git = (dir, ...args) => execFileSync('git', ['-C', dir, ...args], { encoding: 'utf8', maxBuffer: 1 << 28 });
const list = (dir, ref, folder) => git(dir, 'ls-tree', '--name-only', `${ref}:${folder}`).split('\n').filter(name => name.endsWith('.js') || name.endsWith('.mjs'));

export function stageSources(openCity, ref = 'origin/master') {
  const openCityCommit = git(openCity, 'rev-parse', `${ref}^{commit}`).trim();
  const lock = JSON.parse(git(openCity, 'show', `${openCityCommit}:vendor.lock.json`));
  const gameSystemsCommit = lock.sources.GameSystems.commit;
  git(gameSystems, 'cat-file', '-e', `${gameSystemsCommit}^{commit}`);
  const stage = mkdtempSync(join(tmpdir(), 'u7bcrowd-'));
  const put = (target, text) => { mkdirSync(dirname(join(stage, target)), { recursive: true }); writeFileSync(join(stage, target), text); };
  for (const folder of ['src/systems/population', 'src/systems/scheduler']) {
    for (const name of list(openCity, openCityCommit, folder)) put(`${folder}/${name}`, git(openCity, 'show', `${openCityCommit}:${folder}/${name}`));
  }
  for (const file of ['src/game/people/appearance.js', 'src/game/city/districts.js', 'src/game/city/real-graph.js', 'src/game/city/scale.js']) {
    put(file, git(openCity, 'show', `${openCityCommit}:${file}`));
  }
  for (const folder of ['extensions/ai', 'extensions/world-layout']) {
    for (const name of list(gameSystems, gameSystemsCommit, folder)) put(`src/vendor/${folder}/${name}`, git(gameSystems, 'show', `${gameSystemsCommit}:${folder}/${name}`));
  }
  put('package.json', '{"type":"module"}');
  return {
    stage, openCityCommit, gameSystemsCommit,
    load: rel => import(pathToFileURL(join(stage, rel)).href),
    dispose: () => rmSync(stage, { recursive: true, force: true }),
  };
}
