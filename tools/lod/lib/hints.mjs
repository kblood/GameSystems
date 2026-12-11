// Per-asset LOD hints: the small hand-written file (`<asset>.lod.json` next to the LOD0 GLB) that steers the kit.
// Everything has a default, so an empty `{}` (or no file) works; the hints only say what is special about one asset.
// The JSON schema for editors is ../hints.schema.json; `validateHints` below is the authority (no ajv dependency).
import { existsSync, readFileSync } from 'node:fs';
import { basename, dirname, extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { LOD_PROFILES } from '../../../extensions/lod/simplify.js';

const here = dirname(fileURLToPath(import.meta.url));
export const PRESET_DIR = resolve(here, '../presets');

/** `Door_*`, `Wheel_??`, or `/regex/flags`. Globs are anchored and case-sensitive. */
export function matcher(patterns) {
  const list = (Array.isArray(patterns) ? patterns : [patterns]).filter(p => p !== undefined && p !== null && p !== '');
  const tests = list.map(pattern => {
    const text = String(pattern);
    const re = /^\/(.+)\/([a-z]*)$/.exec(text);
    if (re) return new RegExp(re[1], re[2].replace(/[gy]/g, '')); // g / y make .test() stateful
    return new RegExp(`^${text.replace(/[.+^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*').replace(/\?/g, '.')}$`);
  });
  return name => typeof name === 'string' && tests.some(t => t.test(name));
}

/** A lock entry is a pattern or { match, toLevel } (the node / mesh / material must exist up to that level). */
const lockEntries = list => (list ?? []).map(entry => typeof entry === 'string' ? { match: entry, toLevel: Infinity, test: matcher(entry) }
  : { match: entry.match, toLevel: entry.toLevel ?? Infinity, test: matcher(entry.match) });

export const DEFAULT_CHECKS = Object.freeze({
  boundsDriftPct: 3, // fail: world AABB of a level moved more than this % of the LOD0 extent
  silhouetteWarnPct: 30, // warn: a part's silhouette changed more than this % (symmetric difference / LOD0 area)
  modelSilhouetteWarnPct: 6, // warn: the whole model's silhouette changed more than this % in any view
  popWarnPct: 10, // warn: at the switch distance the two levels differ in more than this % of the covered pixels
  minPartAreaPct: 0.4, // parts whose LOD0 screen area is below this % of the model's are not judged (bolts, clips)
  requireValid: true, // fail on Khronos glTF-Validator errors
  strictDecrease: true, // fail unless triangles strictly decrease level to level
  drawCallsNotHigher: true, // fail if a level draws more primitives than the level before
  animations: true, // fail if animation names or the skin count change
  transformTolerance: 0.0001, // locked node TRS may differ by this much (metres / quaternion units, relative above 1)
  seeThroughWarnPct: 0.1, // warn: inside LOD0's outline, this % of its area shows the background at a level (a door gap with the cabin gone)
  shadingSeamWarnPct: 1, // warn: a level adds hard normal steps (wedges) on this % of the surface LOD0 shades smoothly (lib/shading.mjs)
});

const DEFAULT_SIMPLIFY = Object.freeze({ weldPositions: 'compact', corners: 'smooth', creaseAngleDeg: 0, lockUVSeams: false, keepEmissive: false });

const KNOWN = {
  root: ['$schema', 'extends', 'profile', 'levels', 'simplify', 'lock', 'rules', 'merge', 'backers', 'hidden', 'checks', 'screen', 'views', 'output', 'notes'],
  level: ['ratio', 'error', 'maxError', 'maxTriangles', 'maxPrimitives', 'textureSize', 'showFromM', 'sloppy', 'swapMaterials', 'lamps', 'quantize', 'repairNormalsDeg', 'creaseNormalsDeg', 'normals', 'fit', 'dropHidden'],
  lamps: ['maxTriangles', 'ratio', 'error', 'maxError', 'note'],
  quantize: ['normal', 'tangent', 'texcoord', 'note'],
  backer: ['name', 'fromLevel', 'auto', 'box', 'material', 'parent', 'margin', 'reach', 'minPx', 'region', 'throughGlass', 'note'],
  simplify: ['normalWeight', 'uvWeight', 'lockBorder', 'flags', 'keepBelow', 'weldPositions', 'corners', 'creaseAngleDeg', 'lockUVSeams', 'keepEmissive', 'errorSpace', 'symmetry'],
  lock: ['nodes', 'meshes', 'materials'],
  rule: ['match', 'material', 'keep', 'ratio', 'ratioScale', 'error', 'dropFromLevel', 'sloppy', 'prune', 'minTriangles', 'keepMaterials', 'levels', 'note', 'near'],
  merge: ['groups', 'never', 'blend'],
  group: ['name', 'match', 'materials', 'material', 'fromLevel', 'note'],
  swap: ['name', 'baseColorFactor', 'alphaMode', 'metallicFactor', 'roughnessFactor', 'emissiveFactor', 'dropTextures'],
  screen: ['fovDeg', 'viewportHeightPx', 'distancesM'],
  views: ['forward', 'up', 'side', 'tile'],
  output: ['pattern', 'dir'],
};
const FLAGS = new Set(['LockBorder', 'Sparse', 'ErrorAbsolute', 'Prune', 'Regularize', 'Permissive']);

/** Returns a list of problems (strings); empty when the hints are usable. */
export function validateHints(hints) {
  const problems = [];
  const at = (path, msg) => problems.push(`${path}: ${msg}`);
  const obj = (v, path, keys) => {
    if (v === undefined) return false;
    if (!v || typeof v !== 'object' || Array.isArray(v)) { at(path, 'must be an object'); return false; }
    for (const k of Object.keys(v)) if (!keys.includes(k)) at(`${path}.${k}`, `unknown key (known: ${keys.join(', ')})`);
    return true;
  };
  const num = (v, path, { min = -Infinity, max = Infinity, int = false } = {}) => {
    if (v === undefined) return;
    if (typeof v !== 'number' || !Number.isFinite(v) || v < min || v > max || (int && !Number.isInteger(v))) at(path, `must be a ${int ? 'whole ' : ''}number in [${min}, ${max}]`);
  };
  const bool = (v, path) => { if (v !== undefined && typeof v !== 'boolean') at(path, 'must be true or false'); };
  const patterns = (v, path) => {
    if (v === undefined) return;
    const list = Array.isArray(v) ? v : [v];
    for (const [i, p] of list.entries()) {
      if (typeof p !== 'string' || !p) { at(`${path}[${i}]`, 'must be a non-empty pattern'); continue; }
      try { matcher(p); } catch (error) { at(`${path}[${i}]`, error.message); }
    }
  };
  const vec3 = (v, path) => { if (v !== undefined && !(Array.isArray(v) && v.length === 3 && v.every(Number.isFinite))) at(path, 'must be [x, y, z]'); };
  if (!obj(hints, 'hints', KNOWN.root)) return hints === undefined ? [] : problems;
  if (hints.extends !== undefined && typeof hints.extends !== 'string') at('extends', 'must be a preset name or a path');
  if (hints.profile !== undefined && !LOD_PROFILES[hints.profile]) at('profile', `unknown (${Object.keys(LOD_PROFILES).join(', ')})`);
  if (hints.levels !== undefined) {
    if (!Array.isArray(hints.levels) || !hints.levels.length || hints.levels.length > 6) at('levels', 'must be a list of 1-6 levels (LOD1, LOD2, ...)');
    else hints.levels.forEach((level, i) => {
      const path = `levels[${i}] (LOD${i + 1})`;
      if (!obj(level, path, KNOWN.level)) return;
      num(level.ratio, `${path}.ratio`, { min: 0.0001, max: 1 });
      num(level.error, `${path}.error`, { min: 0, max: 1 });
      num(level.maxError, `${path}.maxError`, { min: 0, max: 1 });
      num(level.maxTriangles, `${path}.maxTriangles`, { min: 1, int: true });
      num(level.maxPrimitives, `${path}.maxPrimitives`, { min: 1, int: true });
      num(level.textureSize, `${path}.textureSize`, { min: 0, max: 16384, int: true });
      num(level.showFromM, `${path}.showFromM`, { min: 0 });
      bool(level.sloppy, `${path}.sloppy`);
      num(level.repairNormalsDeg, `${path}.repairNormalsDeg`, { min: 0, max: 90 }); num(level.creaseNormalsDeg, `${path}.creaseNormalsDeg`, { min: 0, max: 90 });
      num(level.dropHidden, `${path}.dropHidden`, { min: 0, max: 100 });
      if (level.fit !== undefined && !['error', 'ratio'].includes(level.fit)) problems.push(`${path}.fit must be "error" or "ratio"`);
      if (level.normals !== undefined && !['clamp', 'crease'].includes(level.normals)) problems.push(`${path}.normals must be "clamp" or "crease"`);
      if (level.swapMaterials !== undefined) {
        if (!level.swapMaterials || typeof level.swapMaterials !== 'object' || Array.isArray(level.swapMaterials)) at(`${path}.swapMaterials`, 'must be { "<material pattern>": "<material>" | { name, ... } }');
        else for (const [pattern, target] of Object.entries(level.swapMaterials)) {
          const where = `${path}.swapMaterials[${JSON.stringify(pattern)}]`;
          patterns(pattern, where);
          if (typeof target === 'string') { if (!target) at(where, 'needs a material name'); continue; }
          if (!obj(target, where, KNOWN.swap)) continue;
          if (typeof target.name !== 'string' || !target.name) at(`${where}.name`, 'is required');
          if (target.baseColorFactor !== undefined && !(Array.isArray(target.baseColorFactor) && target.baseColorFactor.length === 4 && target.baseColorFactor.every(v => Number.isFinite(v) && v >= 0 && v <= 1))) at(`${where}.baseColorFactor`, 'must be [r, g, b, a] in 0-1');
          if (target.emissiveFactor !== undefined && !(Array.isArray(target.emissiveFactor) && target.emissiveFactor.length === 3 && target.emissiveFactor.every(v => Number.isFinite(v) && v >= 0))) at(`${where}.emissiveFactor`, 'must be [r, g, b]');
          if (target.alphaMode !== undefined && !['OPAQUE', 'MASK', 'BLEND'].includes(target.alphaMode)) at(`${where}.alphaMode`, 'must be OPAQUE, MASK or BLEND');
          num(target.metallicFactor, `${where}.metallicFactor`, { min: 0, max: 1 }); num(target.roughnessFactor, `${where}.roughnessFactor`, { min: 0, max: 1 });
          bool(target.dropTextures, `${where}.dropTextures`);
        }
      }
      if (obj(level.lamps, `${path}.lamps`, KNOWN.lamps)) {
        if (level.lamps.maxTriangles === undefined) at(`${path}.lamps.maxTriangles`, 'is required (the triangle budget of the emissive lamp parts)');
        num(level.lamps.maxTriangles, `${path}.lamps.maxTriangles`, { min: 1, int: true });
        num(level.lamps.ratio, `${path}.lamps.ratio`, { min: 0.0001, max: 1 });
        num(level.lamps.error, `${path}.lamps.error`, { min: 0, max: 1 }); num(level.lamps.maxError, `${path}.lamps.maxError`, { min: 0, max: 1 });
      }
      if (level.quantize !== undefined && level.quantize !== false && obj(level.quantize, `${path}.quantize`, KNOWN.quantize)) {
        for (const k of ['normal', 'tangent']) if (level.quantize[k] !== undefined && ![false, 8, 16].includes(level.quantize[k])) at(`${path}.quantize.${k}`, 'must be 8, 16 or false');
        if (level.quantize.texcoord !== undefined && ![false, 16].includes(level.quantize.texcoord)) at(`${path}.quantize.texcoord`, 'must be 16 or false');
      }
    });
  }
  if (obj(hints.simplify, 'simplify', KNOWN.simplify)) {
    const s = hints.simplify;
    num(s.normalWeight, 'simplify.normalWeight', { min: 0, max: 100 }); num(s.uvWeight, 'simplify.uvWeight', { min: 0, max: 100 });
    num(s.keepBelow, 'simplify.keepBelow', { min: 0, int: true }); num(s.creaseAngleDeg, 'simplify.creaseAngleDeg', { min: 0, max: 180 });
    for (const k of ['lockBorder', 'lockUVSeams', 'keepEmissive']) bool(s[k], `simplify.${k}`);
    if (s.symmetry !== undefined && typeof s.symmetry !== 'boolean' && s.symmetry !== 'exact') problems.push('simplify.symmetry must be true, false or "exact"');
    if (s.weldPositions !== undefined && ![true, false, 'compact'].includes(s.weldPositions)) problems.push('simplify.weldPositions must be true, false or "compact"');
    if (s.corners !== undefined && !['smooth', 'face'].includes(s.corners)) at('simplify.corners', 'must be "smooth" or "face"');
    if (s.errorSpace !== undefined && !['model', 'part'].includes(s.errorSpace)) at('simplify.errorSpace', 'must be "model" or "part"');
    if (s.flags !== undefined && (!Array.isArray(s.flags) || s.flags.some(f => !FLAGS.has(f)))) at('simplify.flags', `must be a list of ${[...FLAGS].join(', ')}`);
  }
  if (obj(hints.lock, 'lock', KNOWN.lock)) {
    for (const k of KNOWN.lock) {
      const list = hints.lock[k];
      if (list === undefined) continue;
      if (!Array.isArray(list)) { at(`lock.${k}`, 'must be a list'); continue; }
      list.forEach((entry, i) => {
        if (typeof entry === 'string') return patterns(entry, `lock.${k}[${i}]`);
        if (!obj(entry, `lock.${k}[${i}]`, ['match', 'toLevel'])) return;
        patterns(entry.match, `lock.${k}[${i}].match`);
        num(entry.toLevel, `lock.${k}[${i}].toLevel`, { min: 0, int: true });
      });
    }
  }
  if (hints.rules !== undefined) {
    if (!Array.isArray(hints.rules)) at('rules', 'must be a list');
    else hints.rules.forEach((rule, i) => {
      const path = `rules[${i}]`;
      if (!obj(rule, path, KNOWN.rule)) return;
      if (rule.match === undefined && rule.material === undefined) at(path, 'needs match (node / mesh name) or material');
      patterns(rule.match, `${path}.match`); patterns(rule.material, `${path}.material`);
      bool(rule.keep, `${path}.keep`);
      num(rule.ratio, `${path}.ratio`, { min: 0.0001, max: 1 }); num(rule.ratioScale, `${path}.ratioScale`, { min: 0.01, max: 100 });
      num(rule.error, `${path}.error`, { min: 0, max: 1 }); num(rule.dropFromLevel, `${path}.dropFromLevel`, { min: 1, int: true });
      bool(rule.sloppy, `${path}.sloppy`); bool(rule.prune, `${path}.prune`); bool(rule.keepMaterials, `${path}.keepMaterials`);
      num(rule.minTriangles, `${path}.minTriangles`, { min: 0, int: true });
      if (rule.near !== undefined && obj(rule.near, `${path}.near`, ['material', 'within', 'maxSize'])) {
        if (rule.near.material === undefined) at(`${path}.near`, 'needs material (the parts the islands sit next to)');
        patterns(rule.near.material, `${path}.near.material`);
        num(rule.near.within, `${path}.near.within`, { min: 0, max: 1 }); num(rule.near.maxSize, `${path}.near.maxSize`, { min: 0.01, max: 100 });
        if (rule.dropFromLevel === undefined) at(`${path}.near`, 'only works with dropFromLevel (it drops the islands next to those parts)');
      }
      if (rule.levels !== undefined && !(Array.isArray(rule.levels) && rule.levels.every(l => Number.isInteger(l) && l >= 1))) at(`${path}.levels`, 'must be a list of levels >= 1');
    });
  }
  if (obj(hints.merge, 'merge', KNOWN.merge)) {
    patterns(hints.merge.never, 'merge.never'); bool(hints.merge.blend, 'merge.blend');
    if (hints.merge.groups !== undefined) {
      if (!Array.isArray(hints.merge.groups)) at('merge.groups', 'must be a list');
      else hints.merge.groups.forEach((group, i) => {
        const path = `merge.groups[${i}]`;
        if (!obj(group, path, KNOWN.group)) return;
        if (typeof group.name !== 'string' || !/^[\w.-]+$/.test(group.name)) at(`${path}.name`, 'must be a node-safe name');
        if (group.match === undefined && group.materials === undefined) at(`${path}.match`, 'is required (node / mesh names), unless materials is given');
        patterns(group.match, `${path}.match`); patterns(group.materials, `${path}.materials`);
        if (group.material !== undefined && (typeof group.material !== 'string' || !group.material)) at(`${path}.material`, 'must be a material name or "@largest"');
        num(group.fromLevel, `${path}.fromLevel`, { min: 1, int: true });
      });
    }
  }
  if (hints.backers !== undefined) {
    if (!Array.isArray(hints.backers)) at('backers', 'must be a list');
    else hints.backers.forEach((backer, i) => {
      const path = `backers[${i}]`;
      if (!obj(backer, path, KNOWN.backer)) return;
      if (typeof backer.name !== 'string' || !/^[\w.-]+$/.test(backer.name)) at(`${path}.name`, 'must be a node-safe name');
      num(backer.fromLevel, `${path}.fromLevel`, { min: 1, int: true });
      bool(backer.auto, `${path}.auto`); bool(backer.throughGlass, `${path}.throughGlass`);
      if (!backer.auto && backer.box === undefined) at(path, 'needs "auto": true or a "box"');
      const box = (v, where) => { if (v !== undefined && !(v && typeof v === 'object' && !Array.isArray(v) && Object.keys(v).every(k => k === 'min' || k === 'max'))) at(where, 'must be { min: [x, y, z], max: [x, y, z] }'); else if (v) { vec3(v.min, `${where}.min`); vec3(v.max, `${where}.max`); } };
      box(backer.box, `${path}.box`); box(backer.region, `${path}.region`);
      if (backer.material !== undefined && typeof backer.material !== 'string' && !(backer.material && typeof backer.material === 'object' && !Array.isArray(backer.material))) at(`${path}.material`, 'must be a material name, "@darkest" or { name, baseColorFactor, ... }');
      if (backer.material && typeof backer.material === 'object' && obj(backer.material, `${path}.material`, KNOWN.swap) && (typeof backer.material.name !== 'string' || !backer.material.name)) at(`${path}.material.name`, 'is required');
      if (backer.parent !== undefined && (typeof backer.parent !== 'string' || !backer.parent)) at(`${path}.parent`, 'must be a node name');
      num(backer.margin, `${path}.margin`, { min: 0, max: 10 }); num(backer.reach, `${path}.reach`, { min: 0, max: 10 }); num(backer.minPx, `${path}.minPx`, { min: 1, int: true });
    });
  }
  if (hints.hidden !== undefined) {
    if (!Array.isArray(hints.hidden)) at('hidden', 'must be a list of node / mesh / material patterns');
    else patterns(hints.hidden, 'hidden');
  }
  if (obj(hints.checks, 'checks', Object.keys(DEFAULT_CHECKS))) {
    for (const [k, v] of Object.entries(hints.checks)) typeof DEFAULT_CHECKS[k] === 'boolean' ? bool(v, `checks.${k}`) : num(v, `checks.${k}`, { min: 0, max: 100 });
  }
  if (obj(hints.screen, 'screen', KNOWN.screen)) {
    num(hints.screen.fovDeg, 'screen.fovDeg', { min: 1, max: 179 }); num(hints.screen.viewportHeightPx, 'screen.viewportHeightPx', { min: 16, int: true });
    if (hints.screen.distancesM !== undefined && !(Array.isArray(hints.screen.distancesM) && hints.screen.distancesM.every(d => Number.isFinite(d) && d > 0))) at('screen.distancesM', 'must be a list of distances in metres');
  }
  if (obj(hints.views, 'views', KNOWN.views)) {
    vec3(hints.views.forward, 'views.forward'); vec3(hints.views.up, 'views.up'); vec3(hints.views.side, 'views.side');
    num(hints.views.tile, 'views.tile', { min: 32, max: 1024, int: true });
  }
  if (obj(hints.output, 'output', KNOWN.output)) {
    if (hints.output.pattern !== undefined && !(typeof hints.output.pattern === 'string' && hints.output.pattern.includes('{n}'))) at('output.pattern', 'must contain {n} (e.g. "{stem}_lod{n}.glb")');
  }
  return problems;
}

function readJson(path) {
  try { return JSON.parse(readFileSync(path, 'utf8')); } catch (error) { throw new Error(`cannot read hints ${path}: ${error.message}`); }
}

/** Preset name (presets/<name>.lod.json) or a path relative to the file that extends it. */
function resolveExtends(name, from) {
  const preset = join(PRESET_DIR, `${name}.lod.json`);
  if (/^[\w-]+$/.test(name) && existsSync(preset)) return preset;
  return resolve(from ? dirname(from) : process.cwd(), name);
}

// Lists concatenate (preset first, the asset's entries after, so its rules win); objects merge; scalars replace.
function mergeHints(base, over) {
  const out = { ...base };
  for (const [k, v] of Object.entries(over)) {
    if (k === 'extends' || k === '$schema') continue;
    if (k === 'levels' && Array.isArray(v) && Array.isArray(base.levels)) {
      // per index over the longer list: a one-level override keeps the preset's later levels (cut with --levels)
      out.levels = Array.from({ length: Math.max(v.length, base.levels.length) }, (_, i) => ({ ...(base.levels[i] ?? {}), ...(v[i] ?? {}) }));
    } else if (k === 'lock' || k === 'merge') {
      out[k] = { ...(base[k] ?? {}) };
      for (const [kk, vv] of Object.entries(v)) out[k][kk] = Array.isArray(vv) && Array.isArray(out[k][kk]) ? [...out[k][kk], ...vv] : vv;
    } else if ((k === 'rules' || k === 'hidden') && Array.isArray(base[k])) out[k] = [...base[k], ...v];
    else if (k === 'backers' && Array.isArray(base[k])) out[k] = [...base[k].filter(b => !v.some(o => o.name === b.name)), ...v]; // same name replaces
    else if (v && typeof v === 'object' && !Array.isArray(v) && base[k] && typeof base[k] === 'object') out[k] = { ...base[k], ...v };
    else out[k] = v;
  }
  return out;
}

/** Reads a hints file (or object), follows `extends`, validates. Throws with every problem listed. */
export function loadHints(source, { from = null, depth = 0 } = {}) {
  if (depth > 4) throw new Error('hints: extends chain too deep');
  const path = typeof source === 'string' ? resolve(source) : from;
  const raw = typeof source === 'string' ? readJson(path) : (source ?? {});
  const problems = validateHints(raw);
  if (problems.length) throw new Error(`invalid hints${path ? ` ${path}` : ''}:\n  ${problems.join('\n  ')}`);
  const parent = raw.extends ? loadHints(resolveExtends(raw.extends, path), { depth: depth + 1 }).raw : {};
  return { raw: mergeHints(parent, raw), path };
}

/** The `<asset>.lod.json` next to a GLB, if there is one. */
export function hintsBeside(glb) {
  const candidate = join(dirname(resolve(glb)), `${basename(glb, extname(glb))}.lod.json`);
  return existsSync(candidate) ? candidate : null;
}

/** Resolves hints into the settings the builder and checks use (every default filled in). */
export function resolveHints(raw = {}) {
  const profile = LOD_PROFILES[raw.profile ?? 'prop'];
  const levelCount = raw.levels?.length ?? profile.levels.length - 1;
  const levels = Array.from({ length: levelCount }, (_, i) => {
    const level = raw.levels?.[i] ?? {};
    const fallbackRatio = profile.levels[i + 1] ?? profile.levels.at(-1) * 0.4 ** (i + 2 - profile.levels.length);
    const error = level.error ?? profile.error[i + 1] ?? profile.error.at(-1) * 2 ** (i + 2 - profile.error.length);
    return {
      level: i + 1, ratio: level.ratio ?? fallbackRatio, error, maxError: level.maxError ?? Math.max(error, Math.min(0.2, error * 4)),
      maxTriangles: level.maxTriangles ?? null, maxPrimitives: level.maxPrimitives ?? null,
      textureSize: level.textureSize ?? profile.textureSize?.[i + 1] ?? 0,
      showFromM: level.showFromM ?? raw.screen?.distancesM?.[i] ?? null,
      sloppy: level.sloppy ?? true, swapMaterials: level.swapMaterials ?? null,
      lamps: level.lamps ? { maxTriangles: level.lamps.maxTriangles, ratio: level.lamps.ratio ?? null, error: level.lamps.error ?? null, maxError: level.lamps.maxError ?? null } : null,
      // simplified vertices whose normal is this far off their new faces get those faces' normal (0: off)
      repairNormalsDeg: level.repairNormalsDeg ?? ((level.normals ?? 'clamp') === 'clamp' ? 45 : 25),
      // ... and the corners that disagree are regrouped by this crease angle, splitting a vertex at a fold (0: repair only)
      creaseNormalsDeg: level.creaseNormalsDeg ?? 40,
      normals: level.normals ?? 'clamp',
      // over budget: 'error' spends one error bound on every part (triangles go where the shape needs them); 'ratio' scales
      // every part's kept share alike (0.4 and older)
      fit: level.fit ?? 'error',
      // parts LOD0 shows less than this % of from outside are dropped (0: off); from LOD2 on by default
      dropHidden: level.dropHidden ?? (i >= 1 ? 0.25 : 0),
      quantize: level.quantize ? { normal: level.quantize.normal ?? 8, tangent: level.quantize.tangent ?? level.quantize.normal ?? 8, texcoord: level.quantize.texcoord ?? 16 } : null,
    };
  });
  const s = raw.simplify ?? {};
  const merge = raw.merge ?? {};
  return {
    profile: raw.profile ?? 'prop',
    levels,
    simplify: {
      normalWeight: s.normalWeight ?? profile.normal, uvWeight: s.uvWeight ?? profile.uv, lockBorder: s.lockBorder ?? profile.lockBorder,
      flags: s.flags ?? profile.flags, keepBelow: s.keepBelow ?? profile.keepBelow,
      weldPositions: s.weldPositions ?? DEFAULT_SIMPLIFY.weldPositions, corners: s.corners ?? DEFAULT_SIMPLIFY.corners, creaseAngleDeg: s.creaseAngleDeg ?? DEFAULT_SIMPLIFY.creaseAngleDeg,
      lockUVSeams: s.lockUVSeams ?? DEFAULT_SIMPLIFY.lockUVSeams, keepEmissive: s.keepEmissive ?? DEFAULT_SIMPLIFY.keepEmissive,
      errorSpace: s.errorSpace ?? 'model',
      // mirrored part pairs (left / right doors, wheels, lamps) get one simplification, mirrored
      symmetry: s.symmetry ?? true,
    },
    lock: { nodes: lockEntries(raw.lock?.nodes), meshes: lockEntries(raw.lock?.meshes), materials: lockEntries(raw.lock?.materials) },
    rules: (raw.rules ?? []).map((rule, index) => ({ ...rule, index, matchName: rule.match === undefined ? null : matcher(rule.match),
      matchMaterial: rule.material === undefined ? null : matcher(rule.material),
      ...(rule.near ? { near: { test: matcher(rule.near.material), within: rule.near.within ?? 0.01, maxSize: rule.near.maxSize ?? 1.5 } } : {}) })),
    merge: {
      groups: (merge.groups ?? []).map(g => ({ name: g.name, match: g.match === undefined ? null : matcher(g.match),
        materials: g.materials === undefined ? null : matcher(g.materials), material: g.material ?? null, fromLevel: g.fromLevel ?? 1 })),
      never: matcher(merge.never ?? []), blend: merge.blend ?? false,
    },
    backers: (raw.backers ?? []).map(b => ({ name: b.name, fromLevel: b.fromLevel ?? 1, auto: Boolean(b.auto), box: b.box ?? null,
      material: b.material ?? '@darkest', parent: b.parent ?? null, margin: b.margin ?? 0.02, reach: b.reach ?? 0.12, minPx: b.minPx ?? 8,
      region: b.region ?? null, throughGlass: Boolean(b.throughGlass) })),
    // helper geometry the game never draws (carkit's __cargo_volume marker): left out of bounds, sheets and silhouettes
    hidden: matcher(['__*', ...(raw.hidden ?? [])]),
    checks: { ...DEFAULT_CHECKS, ...(raw.checks ?? {}) },
    screen: { fovDeg: raw.screen?.fovDeg ?? 60, viewportHeightPx: raw.screen?.viewportHeightPx ?? 1080 },
    views: { forward: raw.views?.forward ?? [0, 0, 1], up: raw.views?.up ?? [0, 1, 0], side: raw.views?.side ?? [-1, 0, 0], tile: raw.views?.tile ?? 192 },
    output: { pattern: raw.output?.pattern ?? '{stem}_lod{n}.glb', dir: raw.output?.dir ?? null },
  };
}

/** True when a lock list holds `name` at `level`. */
export const locked = (entries, name, level = 0) => entries.some(e => level <= e.toLevel && (e.test ?? matcher(e.match))(name));

/** The rules that apply to (names, material) at `level`, folded in order (later rules win field by field). */
export function decide(settings, level, names, materialName) {
  const out = { keep: false, ratio: null, ratioScale: 1, error: null, dropFromLevel: null, sloppy: null, prune: null, minTriangles: 0, keepMaterials: false, islandDrops: [], rules: [] };
  for (const rule of settings.rules) {
    if (rule.levels && !rule.levels.includes(level)) continue;
    const nameHit = rule.matchName ? names.some(rule.matchName) : true;
    const materialHit = rule.matchMaterial ? rule.matchMaterial(materialName) : true;
    if (!nameHit || !materialHit) continue;
    out.rules.push(rule.index);
    // an island rule drops only the islands next to other parts (build.mjs), not the primitive
    if (rule.near) { if (rule.dropFromLevel !== undefined) out.islandDrops.push({ ...rule.near, dropFromLevel: rule.dropFromLevel, rule: rule.index }); continue; }
    if (rule.keep !== undefined) out.keep = rule.keep;
    if (rule.ratio !== undefined) { out.ratio = rule.ratio; out.ratioScale = 1; }
    if (rule.ratioScale !== undefined) out.ratioScale = rule.ratioScale;
    if (rule.error !== undefined) out.error = rule.error;
    if (rule.dropFromLevel !== undefined) out.dropFromLevel = rule.dropFromLevel;
    if (rule.sloppy !== undefined) out.sloppy = rule.sloppy;
    if (rule.prune !== undefined) out.prune = rule.prune;
    if (rule.minTriangles !== undefined) out.minTriangles = rule.minTriangles;
    if (rule.keepMaterials !== undefined) out.keepMaterials = rule.keepMaterials;
  }
  return out;
}
