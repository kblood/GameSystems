// The per-class dynamics interface: what `create<Class>Dynamics(options)` returns. Every class module returns the same
// multi-vehicle "system" shape the car module has today (createVehicleDynamicsSystem), plus a few class methods. The control
// fields, state fields and tuning keys of each class are data in data/classes.json and schemas/dynamics.schema.json.
import { CLASSES } from './data.js';
import { classInfo } from './components.js';

/** Methods every class system has. `setControls` is new for the car (the existing system reads a driver object). */
export const COMMON_METHODS = Object.freeze([
  'add',          // add(id, { tuning, tier, seats, motion, group, mask, userData }) -> void; tuning is the class dynamics keys
  'remove',       // remove(id)
  'state',        // state(id) -> the class state fields (classes.json state[])
  'setControls',  // setControls(id, controls) -> void; controls follow classes.json controls{}
  'step',         // step(dt) -> void; steps every vehicle (F0/F1 as bodies, F2/F3 as proxies)
  'setTier',      // setTier(id, 'F0'|'F1'|'F2'|'F3') -> void
  'setQuality',   // setQuality(value) -> void
  'setBodyDamage',// setBodyDamage(id, damage) -> void; damage is the build.condition.components map, parameters re-evaluate
  'capture',      // capture() -> plain JSON of every vehicle's motion and tuning
  'restore',      // restore(data) -> void
  'dispose',
]);

const CAR_EXTRAS = ['damageBody', 'damageTire', 'repairTires', 'setSurfaceGrip', 'seatPose', 'nearestEntry', 'enter', 'exit', 'releaseOccupant'];

/**
 * Class-specific methods and events. `needs` are the providers `create<Class>Dynamics` takes in its options.
 * Events are emitted through `options.emit(name, payload)`.
 */
export const CLASS_INTERFACE = Object.freeze({
  car: { methods: CAR_EXTRAS, events: ['vehicle:dynamics-restored'], needs: ['physics'] },
  motorcycle: { methods: [...CAR_EXTRAS, 'setLeanAssist'], events: ['twowheel:fell', 'twowheel:wheelie'], needs: ['physics'] },
  bicycle: { methods: [...CAR_EXTRAS, 'setLeanAssist'], events: ['twowheel:fell'], needs: ['physics'] },
  boat: { methods: ['damageBody', 'breach', 'enter', 'exit', 'nearestEntry', 'seatPose', 'releaseOccupant'], events: ['marine:breached', 'marine:sinking', 'marine:capsized'], needs: ['physics', 'water'] },
  helicopter: { methods: ['damageBody', 'setAtmosphere', 'enter', 'exit', 'nearestEntry', 'seatPose', 'releaseOccupant'], events: ['air:rotor-strike', 'air:vortex-ring', 'air:crashed'], needs: ['physics'] },
  plane: { methods: ['damageBody', 'setAtmosphere', 'enter', 'exit', 'nearestEntry', 'seatPose', 'releaseOccupant'], events: ['air:stalled', 'air:crashed', 'air:gear-collapsed'], needs: ['physics'] },
  bus: { methods: [...CAR_EXTRAS, 'setDoors', 'boardingState'], events: ['bus:doors', 'bus:kneel', 'bus:air-pressure-low'], needs: ['physics'] },
  rail: { methods: ['setTrack', 'couple', 'uncouple', 'setDoors', 'boardingState', 'occupancy', 'reportRoadCollision', 'enter', 'exit', 'nearestEntry', 'seatPose', 'releaseOccupant'],
    events: ['rail:derailed', 'rail:road-collision', 'rail:coupler-broken', 'rail:doors', 'rail:emergency-brake'], needs: ['track'] },
});

export const factoryName = cls => classInfo(cls).dynamics.factory;
export const interfaceFor = cls => ({ factory: factoryName(cls), module: classInfo(cls).dynamics.module, methods: [...COMMON_METHODS, ...CLASS_INTERFACE[cls].methods],
  events: CLASS_INTERFACE[cls].events, needs: CLASS_INTERFACE[cls].needs, controls: classInfo(cls).controls, state: classInfo(cls).state });

/** Lists the methods a candidate system is missing. `[]` means it conforms. */
export function missingMethods(cls, system) {
  return interfaceFor(cls).methods.filter(name => typeof system?.[name] !== 'function');
}
export function assertDynamics(cls, system) {
  const missing = missingMethods(cls, system);
  if (missing.length) throw new TypeError(`${factoryName(cls)} must provide ${missing.join(', ')}`);
  return system;
}

/** Check a controls object against the class control fields. Unknown keys, wrong types and out-of-range values are errors. */
export function validateControls(cls, controls) {
  const errors = [];
  const spec = classInfo(cls).controls;
  if (controls === null || typeof controls !== 'object' || Array.isArray(controls)) return { ok: false, errors: [{ path: '', message: 'controls must be an object' }] };
  for (const [key, value] of Object.entries(controls)) {
    const field = spec[key];
    if (!field) { errors.push({ path: `/${key}`, message: `not a control of class ${cls} (${Object.keys(spec).join(', ')})` }); continue; }
    if (field.type === 'boolean') { if (typeof value !== 'boolean') errors.push({ path: `/${key}`, message: 'must be a boolean' }); }
    else if (field.type === 'vec2') {
      if (!Array.isArray(value) || value.length !== 2 || value.some(v => typeof v !== 'number' || !Number.isFinite(v))) errors.push({ path: `/${key}`, message: 'must be [x, y]' });
      else if (field.range && value.some(v => v < field.range[0] || v > field.range[1])) errors.push({ path: `/${key}`, message: `components must be in [${field.range[0]}, ${field.range[1]}]` });
    } else {
      if (typeof value !== 'number' || !Number.isFinite(value) || (field.type === 'integer' && !Number.isInteger(value))) errors.push({ path: `/${key}`, message: field.type === 'integer' ? 'must be an integer' : 'must be a finite number' });
      else if (field.range && (value < field.range[0] || value > field.range[1])) errors.push({ path: `/${key}`, message: `must be in [${field.range[0]}, ${field.range[1]}]` });
    }
  }
  return { ok: errors.length === 0, errors };
}

/** Neutral controls of a class (every field at rest); setControls(id, neutralControls(cls)) releases everything. */
export function neutralControls(cls) {
  const out = {};
  for (const [key, field] of Object.entries(classInfo(cls).controls)) out[key] = field.type === 'boolean' ? false : field.type === 'vec2' ? [0, 0] : field.type === 'integer' ? 0 : 0;
  return out;
}

/**
 * The track provider a rail system is given (`createRailDynamics({ track })`). Positions are metres in world space.
 * @typedef {object} TrackProvider
 * @property {(trackId: string) => number} length  metres of the spline (loops report their loop length)
 * @property {(trackId: string) => boolean} [closed]  true when the spline is a loop; s wraps
 * @property {(trackId: string, s: number) => { position: number[], tangent: number[], up: number[], curvature: number, gradient: number, speedLimitMps?: number }} sample
 *   curvature is 1/radius (signed, positive turning left), gradient is rise over run (positive uphill in the +s direction)
 */
export const TRACK_PROVIDER_METHODS = Object.freeze(['length', 'sample']);

export const CLASS_IDS = Object.freeze(Object.keys(CLASSES.classes));
