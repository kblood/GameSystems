import { createPhysics } from './vendor/extensions/host/physics-backends.js';

export function createDemoPhysics(options = {}) {
  const backend = new URLSearchParams(globalThis.location?.search).get('physics') ?? 'cannon';
  return createPhysics({ ...options, backend });
}
