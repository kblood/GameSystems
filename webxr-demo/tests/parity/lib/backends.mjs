// Backend factory for the parity harness. Every scenario receives a *factory*: `await backend.create()` returns a fresh
// physics adapter (one world) that implements extensions/host/physics.js. The vehicle stack is never touched.
//
//   cannon         extensions/adapters/physics-cannon.js through the selector (extensions/host/physics-backends.js
//                  createPhysics({ backend: 'cannon' })) with its defaults, which is what the demos ship
//   jolt           the same selector with backend 'jolt' (extensions/host/physics-jolt.js). PARITY_JOLT_OPTIONS (JSON) is
//                  forwarded as adapter options, e.g. {"tier":"high"}
//   jolt+force, jolt+com, jolt+force+com
//                  DIAGNOSTIC ONLY (never the Jolt verdict): jolt with adapter bugs patched from outside, to look past them.
//                    +force  applyForce(handle, force, point) -> applyForce(force) + applyTorque((point - origin) x force)
//                    +com    addBody() of dynamic bodies defaults options.centerOfMass to [0,0,0] (cannon's centre of mass is the body origin)
//   cannon-bouncy  self-test backend: cannon with restitution 0.45, so the comparator can be proven to fail on a regression
import './register.mjs';
import { pathToFileURL, fileURLToPath } from 'node:url';
import { existsSync } from 'node:fs';
import { resolve, dirname } from 'node:path';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../../../..');
const load = relative => import(pathToFileURL(resolve(root, relative)).href);
export const BACKENDS = Object.freeze(['cannon', 'jolt', 'jolt+force', 'jolt+com', 'jolt+force+com', 'cannon-bouncy']);

export class BackendUnavailable extends Error {}

export async function resolveBackend(name) {
  const joltOptions = process.env.PARITY_JOLT_OPTIONS ? JSON.parse(process.env.PARITY_JOLT_OPTIONS) : {};
  if (name === 'cannon-bouncy') {
    const { createCannonPhysics } = await load('extensions/adapters/physics-cannon.js');
    return { name, create: async ({ gravity = true } = {}) => {
      const physics = createCannonPhysics(undefined, { restitution: 0.45 });
      if (!gravity) physics.world.gravity.setZero();
      return physics;
    } };
  }
  if (name === 'cannon' || name.split('+')[0] === 'jolt') {
    if (!existsSync(resolve(root, 'extensions/host/physics-backends.js')))
      throw new BackendUnavailable('extensions/host/physics-backends.js does not exist yet');
    const { createPhysics } = await load('extensions/host/physics-backends.js');
    const real = name.split('+')[0], flags = name.split('+').slice(1), options = real === 'jolt' ? joltOptions : {};
    try { await createPhysics({ backend: real, ...options }); } catch (error) {
      throw new BackendUnavailable(`cannot create a ${name} world: ${error?.stack ?? error}`);
    }
    return { name, create: async ({ gravity = true } = {}) => {
      const physics = await createPhysics({ backend: real, ...options, ...(gravity ? {} : { gravity: [0, 0, 0] }) });
      patch(physics, flags);
      if (!gravity) physics.world?.gravity?.setZero?.();
      return physics;
    } };
  }
  throw new RangeError(`Unknown backend ${name}; expected ${BACKENDS.join(', ')}`);
}

/** Steps whatever stepping call the adapter offers; vehicle-dynamics uses stepFixed(dt) by default. */
export function stepper(physics) {
  if (typeof physics.stepFixed === 'function') return physics.stepFixed.bind(physics);
  if (typeof physics.step === 'function') return dt => physics.step(dt);
  throw new TypeError('Physics adapter has neither stepFixed nor step');
}

function patch(physics, flags) {
  if (flags.includes('force')) {
    const force = physics.applyForce.bind(physics);
    physics.applyForce = (handle, f, point) => {
      force(handle, f);
      if (!point) return;
      const [ox, oy, oz] = physics.pose(handle).position, r = [point[0] - ox, point[1] - oy, point[2] - oz];
      physics.applyTorque(handle, [r[1] * f[2] - r[2] * f[1], r[2] * f[0] - r[0] * f[2], r[0] * f[1] - r[1] * f[0]]);
    };
  }
  if (flags.includes('com')) {
    const add = physics.addBody.bind(physics);
    physics.addBody = (shape, mass, pose, opts = {}) => add(shape, mass, pose, mass > 0 ? { centerOfMass: [0, 0, 0], ...opts } : opts);
  }
}
