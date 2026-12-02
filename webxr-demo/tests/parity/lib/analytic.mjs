// Closed-form / quasi-analytic references used to judge which backend is physically right. They take the same tuning numbers
// the vehicle-dynamics solver uses (export/vehicles/*.vehicle.json "dynamics"), never a backend's output.
import { G } from './rig.mjs';

const clamp = (x, lo, hi) => Math.min(hi, Math.max(lo, x));

export function torqueAt(curve, rpm) {
  for (let i = 1; i < curve.length; i++) {
    const [high, end] = curve[i];
    if (rpm <= high) { const [low, start] = curve[i - 1]; return start + (end - start) * clamp((rpm - low) / (high - low), 0, 1); }
  }
  return 0;
}

/** Highest steady speed (m/s) where wheel drive force from any gear still exceeds drag + rolling resistance (tire slip ignored). */
export function topSpeed(d) {
  const resist = v => d.drag * v * v + 4 * d.rollingN;
  let best = 0;
  for (const ratio of d.ratios) {
    for (let v = 0.5; v < 90; v += 0.01) {
      const rpm = v / d.radiusM * 60 / (2 * Math.PI) * ratio * d.finalDrive;
      if (rpm > d.torqueCurve.at(-1)[0]) break;
      const drive = torqueAt(d.torqueCurve, Math.max(rpm, d.idleRpm)) * ratio * d.finalDrive * d.efficiency / d.radiusM;
      if (drive >= resist(v)) best = Math.max(best, v);
    }
  }
  return best;
}

/** Straight-line braking from v0 at full pedal: decel = min(brake-force cap, grip·g) + aerodynamic drag, integrated at 1 ms. */
export function brakeStop(d, v0) {
  const cap = d.brakeN * (2 + 2 * 0.74) + 4 * d.rollingN;
  const mu = d.grip * d.massKg * G;
  let v = v0, x = 0, t = 0;
  while (v > 0.01 && t < 60) {
    const a = (Math.min(cap, mu) + d.drag * v * v) / d.massKg;
    v -= a * 0.001; x += v * 0.001; t += 0.001;
  }
  return { distance: x, time: t, peakG: Math.min(cap, mu) / d.massKg / G };
}

/** Linear single-track understeer gradient (deg per g) with the solver's low-speed slip softening (alpha uses |u| + 2.5). */
export function understeerGradientDeg(d, speed) {
  const L = d.wheelbaseM, cz = d.centerM[2];
  const a = L / 2 - cz, b = L / 2 + cz;          // COM to front / rear axle
  const soften = speed / (speed + 2.5);
  const cf = 2 * d.corneringStiffnessN * soften, cr = cf;
  const kRadPerMs2 = (d.massKg / L) * (b / cf - a / cr);
  return kRadPerMs2 * G * 180 / Math.PI;
}

/** Rigid-wall crash damage fraction the vehicle-damage tuning promises for an impact at v m/s (extensions/vehicle-damage impactAmount). */
export const wallDamage = (v, d = {}) =>
  Math.min(1, Math.max(0, v - (d.crushThresholdMps ?? 4)) ** 2 * (d.crushCoefficient ?? 0.0024) / (d.crushStrength ?? 1));
export const crashDamage = wallDamage;

/** Perfectly inelastic 1-D collision: both bodies leave at the mass-weighted velocity; delta-v is the share of the closing speed. */
export function inelastic(m1, v1, m2, v2) {
  const vf = (m1 * v1 + m2 * v2) / (m1 + m2);
  return { vf, dv1: Math.abs(vf - v1), dv2: Math.abs(vf - v2) };
}

/** Static rollover threshold of a rigid body on rails: lateral g = (track/2) / COM height. */
export const staticStability = (track, comHeight) => track / 2 / comHeight;

/** Moments of inertia about the origin (COM assumed at origin, mass split by volume) of axis-aligned boxes: [{size,offset}]. */
export function compositeInertia(boxes, mass) {
  const volume = boxes.reduce((s, b) => s + b.size[0] * b.size[1] * b.size[2], 0);
  let ixx = 0, iyy = 0, izz = 0, com = [0, 0, 0];
  for (const b of boxes) { const m = mass * b.size[0] * b.size[1] * b.size[2] / volume;
    for (let i = 0; i < 3; i++) com[i] += m * b.offset[i] / mass; }
  for (const b of boxes) {
    const m = mass * b.size[0] * b.size[1] * b.size[2] / volume, [w, h, l] = b.size, [x, y, z] = b.offset;
    ixx += m * (h * h + l * l) / 12 + m * (y * y + z * z);
    iyy += m * (w * w + l * l) / 12 + m * (x * x + z * z);
    izz += m * (w * w + h * h) / 12 + m * (x * x + y * y);
  }
  return { ixx, iyy, izz, com };
}
