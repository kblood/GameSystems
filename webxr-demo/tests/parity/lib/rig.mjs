// Shared test rig: builds one physics world (via a backend factory), the unchanged vehicle core + vehicle-dynamics
// stack, flat asphalt and any number of cars from the real export/vehicles/*.vehicle.json definitions.
import { readFileSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createVehicleSystem, loadVehicleDefinition } from '../../../../extensions/vehicle/index.js';
import { createVehicleDynamicsSystem, ASTER_DYNAMICS, VEHICLE_DYNAMICS_STEP } from '../../../../extensions/vehicle-dynamics/index.js';
import { stepper } from './backends.mjs';

export const H = VEHICLE_DYNAMICS_STEP; // 1/120 s: the only step the dynamics stack takes
export const G = 9.81;
export const KMH = 1 / 3.6;
export const MODELS = Object.freeze(['aster_sedan', 'halden_suv', 'mote_hatch', 'vireo_coupe']);
export const SHORT = Object.freeze({ aster_sedan: 'aster', halden_suv: 'halden', mote_hatch: 'mote', vireo_coupe: 'vireo' });

const vehicles = resolve(dirname(fileURLToPath(import.meta.url)), '../../../../export/vehicles');
const modelCache = new Map();
export function loadModel(id) {
  if (!modelCache.has(id)) {
    const raw = JSON.parse(readFileSync(resolve(vehicles, `${id}.vehicle.json`), 'utf8'));
    const seats = JSON.parse(readFileSync(resolve(vehicles, `${id}.seats.json`), 'utf8'));
    modelCache.set(id, { raw, seats, definition: loadVehicleDefinition(structuredClone(raw), structuredClone(seats)) });
  }
  const { raw, seats } = modelCache.get(id);
  const definition = loadVehicleDefinition(structuredClone(raw), structuredClone(seats));
  // Aster's vehicle.json carries no dynamics block: the stack falls back to ASTER_DYNAMICS; mirror that.
  return { raw, definition, dynamics: { ...ASTER_DYNAMICS, ...(definition.dynamics ?? raw.dynamics ?? {}) } };
}

/** Deterministic PRNG (mulberry32) so every scenario is reproducible from its seed. */
export function rng(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6D2B79F5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export const rotate = ([x, y, z, w], v) => {
  const [vx, vy, vz] = v;
  const tx = 2 * (y * vz - z * vy), ty = 2 * (z * vx - x * vz), tz = 2 * (x * vy - y * vx);
  return [vx + w * tx + (y * tz - z * ty), vy + w * ty + (z * tx - x * tz), vz + w * tz + (x * ty - y * tx)];
};
export const qmul = (a, b) => [
  a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
  a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]];
export const axisAngle = (axis, angle) => { const s = Math.sin(angle / 2); return [axis[0] * s, axis[1] * s, axis[2] * s, Math.cos(angle / 2)]; };
export const yawQ = angle => axisAngle([0, 1, 0], angle);
export const hyp = (...a) => Math.hypot(...a);
export const finiteAll = values => values.every(Number.isFinite);

/** Heading (rad, about +Y, 0 = +Z), pitch (nose up +) and roll (right side down +) from a body quaternion. */
export function attitude(q) {
  const f = rotate(q, [0, 0, 1]), r = rotate(q, [1, 0, 0]), u = rotate(q, [0, 1, 0]);
  return { heading: Math.atan2(f[0], f[2]), pitch: Math.asin(Math.max(-1, Math.min(1, f[1]))),
    roll: Math.asin(Math.max(-1, Math.min(1, -r[1]))), up: u[1] };
}

export const wrap = a => Math.atan2(Math.sin(a), Math.cos(a));

export async function makeRig(backend, {
  cars = [{ id: 'car', model: 'aster_sedan' }], ground = {}, tier = 'high', setup = null, gravity = true,
  tuning = null,
} = {}) {
  const physics = await backend.create({ gravity });
  const step = stepper(physics);
  const events = [];
  const emit = (name, detail) => { events.push({ name, detail, tick: rig.tick }); };
  const g = { length: 8500, centerZ: 3750, width: 800, surface: 'asphalt', ...ground };
  if (ground !== false) {
    physics.addBody({ type: 'box', size: [g.width, 0.2, g.length] }, 0, { position: [0, -0.1, g.centerZ] },
      { contacts: false, group: 1, userData: { surface: g.surface } });
  }
  const vehicle = createVehicleSystem({ emit });
  const drive = createVehicleDynamicsSystem({ vehicle, physics, emit, stepPhysics: step });
  const rig = { physics, vehicle, drive, events, backend, tick: 0, cars: new Map(), step };
  for (const spec of cars) {
    const { id, model, position = [0, 0, 0], heading = 0, motion, tuning: carTuning = tuning, tierOverride = tier,
      group, terrainMask = 1, userData, prepare } = spec;
    const loaded = loadModel(model);
    vehicle.add(id, { definition: loaded.definition, position, heading });
    prepare?.(vehicle, id);
    drive.add(id, { terrainMask, tier: tierOverride, motion, tuning: carTuning ?? undefined,
      ...(group === undefined ? {} : { group }), ...(userData ? { userData } : {}) });
    const car = {
      id, model, dyn: loaded.dynamics, spec,
      state: () => drive.state(id),
      controls: c => vehicle.setControls(id, { handbrake: false, throttle: 0, brake: 0, steer: 0, gear: 1, ...c }),
      start: () => vehicle.start(id),
      /** Body centre of mass in world space (vehicle origin + centerM). */
      com: () => { const s = drive.state(id); const c = rotate(s.quaternion, loaded.dynamics.centerM ?? [0, 0.66, 0]);
        return [s.position[0] + c[0], s.position[1] + c[1], s.position[2] + c[2]]; },
    };
    rig.cars.set(id, car);
    vehicle.start(id);
  }
  rig.car = id => rig.cars.get(id ?? 'car');
  rig.advance = (n = 1) => { for (let i = 0; i < n; i++) { drive.step(H); rig.tick++; } };
  rig.seconds = () => rig.tick * H;
  /** Runs `seconds`, calling `each(rig, t)` before every tick; stops early when `each` returns true. */
  rig.run = (seconds, each) => {
    const ticks = Math.round(seconds / H);
    for (let i = 0; i < ticks; i++) {
      if (each?.(rig, rig.tick * H)) return true;
      rig.advance();
    }
    return false;
  };
  rig.dispose = () => { try { drive.dispose(); } catch {} try { vehicle.dispose(); } catch {} physics.dispose?.(); };
  if (setup) setup(rig);
  return rig;
}

/** Planar speed and distance helpers. */
export const planar = s => hyp(s.linear[0], s.linear[2]);
export const clamp = (x, lo, hi) => Math.min(hi, Math.max(lo, x));
/** Last value of `fn` averaged over samples recorded by `avg()`: tiny running-window helper. */
export function window(seconds) {
  const n = Math.max(1, Math.round(seconds / H)), buf = [];
  return { push(v) { buf.push(v); if (buf.length > n) buf.shift(); }, mean() { return buf.reduce((a, b) => a + b, 0) / (buf.length || 1); },
    max() { return Math.max(...buf); }, get full() { return buf.length >= n; } };
}
