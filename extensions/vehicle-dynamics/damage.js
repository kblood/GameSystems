import { WHEEL_NAMES } from './tuning.js';
import { nearestWheel, setTires, tireState } from './tires.js';
import { accumulateDamage, impactAmount } from '../vehicle-damage/index.js';
export { DAMAGE_ZONES, newDamage } from '../vehicle-damage/index.js';
import { inverse, mul, rotate, sub } from './math.js';

export function handleImpact(car, contact, crash, onset, physics, isPedestrian) {
  const { point, normal, speed, b: other, surface } = contact;
  const impulse = mul(normal, contact.impulse ?? 0);
  const events = onset ? [['vehicle:impact', { id: car.id, speed, point, normal, other, surface, impulse }]] : [];
  if (onset && other != null && isPedestrian(other)) events.push(['vehicle:pedestrian-hit', { id: car.id, other, point, speed, impulse }]);
  if (onset && speed >= 14) {
    for (const [seat, occupantId] of car.occupants) {
      events.push(['vehicle:occupant-eject', { id: car.id, occupantId, seat, point, speed, impulse: mul(impulse, -1) }]);
    }
  }
  const total = impactAmount(crash.deltaV, car.tuning);
  const damage = total - crash.damage;
  crash.damage = total;
  if (!damage || !car.damage.health) return events;
  const cp = contact.localPoint ?? rotate(inverse(car.motion.quaternion), sub(point, physics.pose(car.body).position));
  events.push(...applyBodyDamage(car, { amount: damage, point, localPoint: cp, speed, other, deltaV: crash.deltaV,
    localNormal: contact.localNormal ?? rotate(inverse(car.motion.quaternion), normal) }));
  return events;
}

export function applyBodyDamage(car, { amount, point, localPoint: cp, speed, other, deltaV, localNormal, cause, destroy }) {
  if ((!amount && !destroy) || !car.damage.health) return [];
  const previousEngine = car.damage.engine;
  const zone = accumulateDamage(car.damage, { amount, localPoint: cp, size: car.tuning.chassisSizeM, destroy });
  const index = amount >= 0.62 ? nearestWheel(car, cp, car.tuning.radiusM * 1.65) : -1;
  const wheel = WHEEL_NAMES[index];
  if (wheel) {
    car.tires[index] = { state: 'detached', damage: 1,
      deflateSeconds: car.tuning.tireDamage.deflateSeconds, flatDriveSeconds: 0 };
    setTires(car, car.tires);
    car.resampleTires = true;
  }
  const detail = { wheel, id: car.id, zone, damage: amount, health: car.damage.health, engineDamage: car.damage.engine, point, localPoint: cp,
    ...(localNormal === undefined ? {} : { localNormal, deltaV }),
    ...(cause === undefined ? { speed, other } : { cause }) };
  const events = [['vehicle:damaged', detail]];
  if (wheel) events.push(['vehicle:tire-detached', { ...detail, ...tireState(car, index) }]);
  if (!destroy && previousEngine < 0.38 && car.damage.engine >= 0.38) events.push(['vehicle:engine-smoke', detail]);
  if (!destroy && previousEngine < 0.72 && car.damage.engine >= 0.72) events.push(['vehicle:engine-fire', detail]);
  if (!car.damage.health) events.push(['vehicle:destroyed', detail]);
  return events;
}
