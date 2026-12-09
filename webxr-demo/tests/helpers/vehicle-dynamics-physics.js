// Minimal flat-ground physics for extension tests. Numeric handles keep engine
// fields private. Contacts and exit obstacles can be injected by a test.
import { add, cross, mul, multiplyQuaternion, spinQuaternion, sub } from '../../../extensions/vehicle-dynamics/math.js';

export function fakeVehiclePhysics({ sleeping = false } = {}) {
  const bodies = new Map(), listeners = new Set(), pending = [];
  let next = 1;
  const physics = {
    rays: 0,
    blocked: false,
    ground: true,
    ticks: 0,
    forces: [],
    contact(contact) { pending.push(contact); },
    get bodyCount() { return bodies.size; },
    addBody(_shape, mass, pose, options) {
      const handle = next++;
      bodies.set(handle, { mass, position: [...pose.position], quaternion: [...pose.quaternion],
        linear: [...options.velocity], angular: [...options.spin], force: [0, 0, 0], torque: [0, 0, 0] });
      return handle;
    },
    pose(handle) {
      const { position, quaternion } = bodies.get(handle);
      return { position: [...position], quaternion: [...quaternion] };
    },
    velocity(handle) {
      const { linear, angular } = bodies.get(handle);
      return { linear: [...linear], angular: [...angular] };
    },
    setVelocity(handle, linear, angular) {
      const b = bodies.get(handle);
      b.linear = [...linear];
      b.angular = [...angular];
    },
    remove(handle) { bodies.delete(handle); },
    onContact(callback) {
      listeners.add(callback);
      return () => listeners.delete(callback);
    },
    applyForce(handle, force, point) {
      const b = bodies.get(handle);
      physics.forces.push({ handle, force, point });
      b.force = add(b.force, force);
      if (point) b.torque = add(b.torque, cross(sub(point, b.position), force));
    },
    applyImpulse(handle, impulse, point) {
      const b = bodies.get(handle);
      b.linear = add(b.linear, mul(impulse, 1 / b.mass));
      if (point) b.angular = add(b.angular, mul(cross(sub(point, b.position), impulse), 1 / b.mass));
    },
    raycast(from, to) {
      physics.rays++;
      const ray = sub(to, from);
      if (physics.blocked && ray[1] === 0) return { point: to, normal: [1, 0, 0], handle: null, fraction: 1, distanceM: Math.hypot(...ray) };
      if (!physics.ground || from[1] < 0 || to[1] > 0 || ray[1] === 0) return null;
      const fraction = -from[1] / ray[1];
      return { point: add(from, mul(ray, fraction)), normal: [0, 1, 0], handle: null, fraction, distanceM: Math.hypot(...ray) * fraction };
    },
    stepFixed(dt) {
      physics.ticks++;
      for (const b of bodies.values()) {
        if (b.asleep) { b.force.fill(0); b.torque.fill(0); continue; }
        b.linear = add(b.linear, add([0, -9.81 * dt, 0], mul(b.force, dt / b.mass)));
        b.angular = add(b.angular, mul(b.torque, dt / b.mass));
        b.position = add(b.position, mul(b.linear, dt));
        b.quaternion = multiplyQuaternion(spinQuaternion(b.angular, dt), b.quaternion);
        b.force.fill(0);
        b.torque.fill(0);
      }
      for (const contact of pending.splice(0)) for (const callback of listeners) callback(contact);
    },
  };
  if (sleeping) {
    // Opt-in sleep capability (like the Cannon and Jolt adapters): a sleeping body does not integrate; a force or wake() wakes it.
    physics.sleeps = 0;
    physics.wakes = 0;
    physics.isSleeping = handle => Boolean(bodies.get(handle)?.asleep);
    physics.sleep = handle => { const b = bodies.get(handle); if (b && !b.asleep) { b.asleep = true; b.linear = [0, 0, 0]; b.angular = [0, 0, 0]; physics.sleeps++; } };
    physics.wake = handle => { const b = bodies.get(handle); if (b?.asleep) { b.asleep = false; physics.wakes++; } };
    const applyForce = physics.applyForce;
    physics.applyForce = (handle, force, point) => { physics.wake(handle); applyForce(handle, force, point); };
  }
  return physics;
}
