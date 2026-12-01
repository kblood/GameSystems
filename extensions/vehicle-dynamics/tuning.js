import { vector } from '../host/system.js';
export { ASTER_DYNAMICS, dynamicsTuning } from '../vehicle/dynamics-tuning.js';

export const VEHICLE_DYNAMICS_TIERS = Object.freeze(['minimal', 'low', 'medium', 'high']);
export const VEHICLE_DYNAMICS_STEP = 1 / 120;
export const WHEEL_NAMES = Object.freeze(['FL', 'FR', 'RL', 'RR']);
export const DEFAULT_DISTANCE_LOD = Object.freeze([25, 60, 130]);

export const TIER_INTERVAL = Object.freeze({ high: 1, medium: 2, low: 4 });

export function validateTier(value) {
  const tier = typeof value === 'string' ? value.toLowerCase() : value;
  if (!VEHICLE_DYNAMICS_TIERS.includes(tier)) throw new RangeError(`Unknown vehicle dynamics tier: ${value}`);
  return tier;
}

export function distanceBands(value) {
  const bands = vector(value, 'LOD distances');
  if (!(bands[0] > 0 && bands[0] < bands[1] && bands[1] < bands[2])) throw new RangeError('LOD distances must be positive and increasing');
  return bands;
}
