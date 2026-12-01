import { clamp } from '../host/system.js';
import { inverse, mul, rotate, sub } from './math.js';

export const DAMAGE_ZONES = Object.freeze(['front', 'rear', 'left', 'right']);

export function newDamage() {
  return { health: 1, engine: 0, zones: Object.fromEntries(DAMAGE_ZONES.map(zone => [zone, 0])) };
}

export function handleImpact(car, contact, physics, isPedestrian) {
  const { point, normal, speed, b: other, surface } = contact;
  const impulse = mul(normal, contact.impulse ?? 0);
  const events = [['vehicle:impact', { id: car.id, speed, point, normal, other, surface, impulse }]];
  if (other != null && isPedestrian(other)) events.push(['vehicle:pedestrian-hit', { id: car.id, other, point, speed, impulse }]);
  if (speed >= 14) {
    for (const [seat, occupantId] of car.occupants) {
      events.push(['vehicle:occupant-eject', { id: car.id, occupantId, seat, point, speed, impulse: mul(impulse, -1) }]);
    }
  }
  const damage = Math.min(1, Math.max(0, speed - 4) ** 2 * 0.0024);
  if (!damage || !car.damage.health) return events;
  const cp = contact.localPoint ?? rotate(inverse(car.motion.quaternion), sub(point, physics.pose(car.body).position));
  events.push(...applyBodyDamage(car, { amount: damage, point, localPoint: cp, speed, other }));
  return events;
}

export function applyBodyDamage(car, { amount, point, localPoint: cp, speed, other, cause, destroy }) {
  if ((!amount && !destroy) || !car.damage.health) return [];
  const [x, , z] = car.tuning.chassisSizeM;
  const zone = Math.abs(cp[2] / z) >= Math.abs(cp[0] / x) ?
    (cp[2] >= 0 ? 'front' : 'rear') : (cp[0] >= 0 ? 'right' : 'left');
  const previousEngine = car.damage.engine;
  car.damage.zones[zone] = clamp(car.damage.zones[zone] + amount * 1.35, 0, 1);
  car.damage.health = destroy ? 0 : clamp(car.damage.health - amount, 0, 1);
  car.damage.engine = destroy ? 1 : clamp(previousEngine + amount * (zone === 'front' ? 1.25 : 0.34), 0, 1);
  const detail = { id: car.id, zone, damage: amount, health: car.damage.health, engineDamage: car.damage.engine, point,
    ...(cause === undefined ? { speed, other } : { cause }) };
  const events = [['vehicle:damaged', detail]];
  if (!destroy && previousEngine < 0.38 && car.damage.engine >= 0.38) events.push(['vehicle:engine-smoke', detail]);
  if (!destroy && previousEngine < 0.72 && car.damage.engine >= 0.72) events.push(['vehicle:engine-fire', detail]);
  if (!car.damage.health) events.push(['vehicle:destroyed', detail]);
  return events;
}
