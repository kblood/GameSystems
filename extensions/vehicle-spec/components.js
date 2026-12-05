// The component model: which simulated components a class has, how a damage value maps to a named stage, and how an
// instance is addressed. Damage is 0..1, only grows, and repair resets it to 0 (health = 1 - damage).
import { CLASSES, COMPONENT_SETS } from './data.js';

export const CLASS_IDS = Object.freeze(Object.keys(CLASSES.classes));
export const classInfo = cls => {
  const info = CLASSES.classes[cls];
  if (!info) throw new RangeError(`Unknown vehicle class "${cls}" (expected one of ${CLASS_IDS.join(', ')})`);
  return info;
};

const cache = new Map();

/**
 * The components of a class: its component sets merged in order, minus `excludeClasses`. With a platform, a component that
 * `requires` a system the platform lacks (e.g. fuelTank) is dropped too.
 * @returns {object[]} frozen component definitions
 */
export function componentsFor(cls, platform = null) {
  let list = cache.get(cls);
  if (!list) {
    const seen = new Map();
    for (const set of classInfo(cls).componentSets) {
      const def = COMPONENT_SETS[set];
      if (!def) throw new Error(`Class ${cls} names missing component set "${set}"`);
      for (const c of def.components) if (!(c.excludeClasses ?? []).includes(cls)) seen.set(c.id, Object.freeze(c));
    }
    cache.set(cls, list = Object.freeze([...seen.values()]));
  }
  return platform ? list.filter(c => !c.requires || platform.systems?.[c.requires] !== undefined) : list;
}

export const componentIds = (cls, platform = null) => componentsFor(cls, platform).map(c => c.id);
export const findComponent = (cls, id) => componentsFor(cls).find(c => c.id === id) ?? null;

/** "tyre@FL" -> { id: 'tyre', instance: 'FL' }; "engine" -> { id: 'engine', instance: null }. */
export function parseComponentKey(key) {
  const at = key.indexOf('@');
  return at < 0 ? { id: key, instance: null } : { id: key.slice(0, at), instance: key.slice(at + 1) };
}
export const componentKey = (id, instance = null) => instance == null ? id : `${id}@${instance}`;

/** The damage number of a condition entry, which is either a number or { damage, bias }. */
export const damageOf = entry => typeof entry === 'number' ? entry : entry?.damage ?? 0;
export const biasOf = entry => typeof entry === 'object' && entry !== null && typeof entry.bias === 'number' ? entry.bias : null;

/** The stage a damage value is in: the last stage whose `from` is <= damage. */
export function stageOf(component, damage) {
  let name = component.stages[0].name;
  for (const stage of component.stages) if (damage >= stage.from) name = stage.name;
  return name;
}

/** Stage name of every component entry of a build condition, keyed like the condition ("tyre@FL"). */
export function stagesOfCondition(cls, components = {}) {
  const out = {};
  for (const [key, entry] of Object.entries(components)) {
    const def = findComponent(cls, parseComponentKey(key).id);
    if (def) out[key] = stageOf(def, damageOf(entry));
  }
  return out;
}

export const healthOf = damage => 1 - damage;
