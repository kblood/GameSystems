// The one parameter set. Damage, upgrades, vehicle deltas and the environment are all modifiers on the same named parameters:
//
//   effective(param, instance) = clampToRange( bounds( ((set ?? base) x product(mul)) + sum(add) ) )
//
// where `set` comes from deltas and upgrades (last one wins), `mul`/`add` come from deltas, upgrades, damage curves, state
// curves and environment curves, and `bounds` are the damage curves with op "set", which push a parameter toward the worse
// side (max for worse:"up", min for worse:"down"). A damage curve is the identity at damage 0 (1 for mul, 0 for add and set),
// so a new vehicle evaluates to exactly its base.
import { CLASSES, MODIFIERS } from './data.js';
import { biasOf, componentsFor, damageOf, parseComponentKey } from './components.js';

/** Piecewise-linear lookup; clamps to the first and last point. points = [[x, y], ...] with strictly increasing x. */
export function evalCurve(points, x) {
  if (x <= points[0][0]) return points[0][1];
  const last = points[points.length - 1];
  if (x >= last[0]) return last[1];
  for (let i = 1; i < points.length; i++) {
    const [x1, y1] = points[i];
    if (x <= x1) { const [x0, y0] = points[i - 1]; return y0 + (y1 - y0) * (x - x0) / (x1 - x0); }
  }
  return last[1];
}

export const modifierTable = cls => {
  const table = MODIFIERS[cls];
  if (!table) throw new RangeError(`No modifier table for class "${cls}"`);
  return table;
};

/**
 * What an upgrade selection adds up to.
 * @param {string} cls
 * @param {Object} selection e.g. { engine: 2, gearing: 'close_ratio', suspension: { heightM: -0.02, stiffness: 1.1 } }
 *   levels: n applies levels 1..n; variants: the variant id; continuous: { control: value }
 * @returns {{ modifiers: {param:string, op:string, value:number}[], massKg: number, price: number, errors: string[] }}
 */
export function resolveUpgrades(cls, selection = {}) {
  const table = modifierTable(cls).upgrades;
  const out = { modifiers: [], massKg: 0, price: 0, errors: [] };
  const take = item => { out.modifiers.push(...item.modifiers); out.massKg += item.massKg; out.price += item.price; };
  for (const [category, choice] of Object.entries(selection)) {
    const def = table[category];
    if (!def) { out.errors.push(`${category}: not an upgrade category of ${cls}`); continue; }
    if (def.kind === 'levels') {
      if (!Number.isInteger(choice) || choice < 0 || choice > def.levels.length) { out.errors.push(`${category}: level must be an integer 0..${def.levels.length}`); continue; }
      def.levels.slice(0, choice).forEach(take);
    } else if (def.kind === 'variants') {
      const item = def.variants[choice];
      if (!item) { out.errors.push(`${category}: unknown variant "${choice}" (expected ${Object.keys(def.variants).join(', ')})`); continue; }
      take(item);
    } else {
      if (choice === null || typeof choice !== 'object' || Array.isArray(choice)) { out.errors.push(`${category}: needs an object of control values`); continue; }
      for (const [name, value] of Object.entries(choice)) {
        const control = def.controls[name];
        if (!control) { out.errors.push(`${category}.${name}: not a control of ${category}`); continue; }
        if (typeof value !== 'number' || value < control.range.min || value > control.range.max) { out.errors.push(`${category}.${name}: must be a number in [${control.range.min}, ${control.range.max}]`); continue; }
        for (const m of control.modifiers) {
          const perUnit = m.perUnit ?? 1;
          out.modifiers.push({ param: m.param, op: m.op, value: m.op === 'mul' ? value ** perUnit : value * perUnit });
        }
        const neutral = control.modifiers.every(m => m.op === 'mul') ? 1 : 0; // the stock setting costs nothing
        out.price += (control.pricePerUnit ?? 0) * Math.abs(value - neutral);
        out.massKg += (control.massKgPerUnit ?? 0) * value;
      }
    }
  }
  return out;
}

const baseValue = (spec, base) => spec.base.source === 'virtual' ? spec.base.default : base[spec.base.key];

/**
 * Evaluate every parameter of a class.
 * @param {string} cls
 * @param {object} [ctx]
 * @param {Object} [ctx.base] the dynamics keys of the vehicle (platform base merged with the vehicle file)
 * @param {Object} [ctx.deltas] { param: { op, value } } from the vehicle file
 * @param {Object} [ctx.upgrades] upgrade selection (see resolveUpgrades)
 * @param {Object} [ctx.damage] condition components: { "engine": 0.4, "tyre@FL": 0.3, "alignment@FL": { damage, bias } }
 * @param {Object} [ctx.states] runtime states used by state curves, e.g. { coolant_overheat: 0.6, hanging_part_drag: 0.2 }
 * @param {Object} [ctx.environment] { surface_grip: 0.5, air_density: 1.1, ... }
 * @param {Object} [ctx.instances] instance ids per scope, e.g. { wheel: ['FL','FR','RL','RR'], section: ['bow','mid','stern'] }
 * @returns {Object} param -> number for vehicle scope, param -> { instance: number } for other scopes. A parameter whose base is a
 *   dynamics key the base does not define is left out.
 */
export function evaluateParams(cls, ctx = {}) {
  const table = modifierTable(cls);
  const { base = {}, deltas = {}, upgrades = {}, damage = {}, states = {}, environment = {}, instances = {} } = ctx;
  const comps = new Map(componentsFor(cls).map(c => [c.id, c]));
  const upgrade = resolveUpgrades(cls, upgrades);
  if (upgrade.errors.length) throw new RangeError(`Bad upgrade selection: ${upgrade.errors.join('; ')}`);
  const accum = new Map(); // `${param}\0${instance}` -> { set, mul, add, bounds: [] }
  const slot = (param, instance) => {
    const key = `${param}\0${instance ?? ''}`;
    let a = accum.get(key);
    if (!a) accum.set(key, a = { set: undefined, mul: 1, add: 0, bounds: [] });
    return a;
  };
  const idsFor = spec => spec.scope === 'vehicle' ? [null] : (instances[spec.scope]?.length ? instances[spec.scope] : ['*']);
  const apply = (a, op, y) => { if (op === 'mul') a.mul *= y; else if (op === 'add') a.add += y; else a.set = y; };

  for (const [param, spec] of Object.entries(table.params)) {
    if (baseValue(spec, base) === undefined) continue;
    for (const inst of idsFor(spec)) slot(param, inst === null ? null : inst);
  }
  const each = (param, fn) => {
    const spec = table.params[param];
    if (!spec || baseValue(spec, base) === undefined) return;
    for (const inst of idsFor(spec)) fn(slot(param, inst), inst, spec);
  };

  for (const [param, d] of Object.entries(deltas)) each(param, a => apply(a, d.op, d.value));
  for (const m of upgrade.modifiers) each(m.param, a => apply(a, m.op, m.value));
  for (const m of table.environment) {
    const x = environment[m.input];
    if (x !== undefined) each(m.param, a => apply(a, m.op, evalCurve(m.curve, x)));
  }

  const entriesOf = id => Object.entries(damage).filter(([key]) => parseComponentKey(key).id === id);
  for (const m of table.damage) {
    each(m.param, (a, inst, spec) => {
      let entry;
      let d = 0;
      if (m.state) d = states[m.state] ?? 0;
      else {
        const def = comps.get(m.component);
        if (!def) return;
        const all = entriesOf(m.component);
        const direct = damage[inst !== null && inst !== '*' ? `${m.component}@${inst}` : m.component];
        if (spec.scope === 'vehicle' && def.scope !== 'vehicle') {
          const mode = m.input?.aggregate ?? 'max';
          const vals = all.map(([, v]) => damageOf(v));
          d = !vals.length ? 0 : mode === 'sum' ? vals.reduce((p, v) => p + v, 0) : mode === 'min' ? Math.min(...vals) : mode === 'mean' ? vals.reduce((p, v) => p + v, 0) / vals.length : Math.max(...vals);
          entry = all[0]?.[1];
        } else {
          entry = direct ?? damage[m.component];
          d = damageOf(entry);
        }
      }
      let y = evalCurve(m.curve, d);
      if (m.signedBy === 'bias') y *= biasOf(entry) ?? 1;
      if (m.op === 'set') a.bounds.push([m.worse, y]); else apply(a, m.op, y);
    });
  }

  const out = {};
  for (const [param, spec] of Object.entries(table.params)) {
    const b = baseValue(spec, base);
    if (b === undefined) continue;
    const resolve = inst => {
      const a = slot(param, inst === null ? null : inst);
      let v = (a.set ?? b) * a.mul + a.add;
      for (const [worse, y] of a.bounds) v = worse === 'up' ? Math.max(v, y) : Math.min(v, y);
      return Math.min(spec.max, Math.max(spec.min, v));
    };
    out[param] = spec.scope === 'vehicle' ? resolve(null) : Object.fromEntries(idsFor(spec).map(inst => [inst, resolve(inst)]));
  }
  return out;
}

/** Parameters whose effective value differs from the new-vehicle value, as { param: { from, to } }; helps tests and tooltips. */
export function diffParams(a, b) {
  const out = {};
  for (const key of Object.keys(b)) {
    const x = a[key], y = b[key];
    if (typeof y === 'number') { if (x !== y) out[key] = { from: x, to: y }; }
    else for (const inst of Object.keys(y)) if (x?.[inst] !== y[inst]) out[`${key}.${inst}`] = { from: x?.[inst], to: y[inst] };
  }
  return out;
}

export const upgradeCategories = cls => Object.keys(modifierTable(cls).upgrades);
export const paramNames = cls => Object.keys(modifierTable(cls).params);
export const classEntry = cls => CLASSES.classes[cls];
