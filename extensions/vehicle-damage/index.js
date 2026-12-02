export const DAMAGE_ZONES = Object.freeze(['front', 'rear', 'left', 'right']);
export const ENGINE_FIRE_FUSE = 3.2;
export const DAMAGE_STAGES = Object.freeze({ clean: 0, light: 0.42, dark: 0.61, fire: 0.78 });
export const DAMAGE_LABELS = Object.freeze({
  clean: 'Normal', light: 'Light smoke', dark: 'Heavy smoke', fire: 'Fire', wreck: 'Wrecked',
});

export function engineStage(damage, destroyed, previous) {
  if (destroyed) return 'wreck';
  if (damage >= 0.72) return 'fire';
  if (damage >= 0.55 || (previous === 'dark' && damage >= 0.50)) return 'dark';
  if (damage >= 0.38 || (previous === 'light' && damage >= 0.34)) return 'light';
  return 'clean';
}

export const enginePowerScale = ({ health, engine }) => health ? 1 - 0.85 * engine : 0;

export function engineMisfire(damage, tick, id) {
  if (damage < 0.50) return 1;
  const phase = Number(id.slice(id.lastIndexOf('-') + 1)) || 0;
  const cut = Math.min(7, 2 + Math.floor((damage - 0.50) * 12));
  return (tick + phase) % 29 < cut ? 0.30 : 1;
}

export const hasChassisDamage = ({ health, engineDamage, zones }) =>
  health < 1 || engineDamage > 0 || Object.values(zones).some(amount => amount > 0);

export function newDamage() {
  return { health: 1, engine: 0, zones: Object.fromEntries(DAMAGE_ZONES.map(zone => [zone, 0])) };
}

export function impactAmount(deltaV, { crushThresholdMps = 4, crushCoefficient = 0.0024, crushStrength = 1 } = {}) {
  return Math.min(1, Math.max(0, deltaV - crushThresholdMps) ** 2 * crushCoefficient / crushStrength);
}

export function accumulateDamage(state, { amount, localPoint: [x, , z], size, destroy }) {
  const zone = Math.abs(z / size[2]) >= Math.abs(x / size[0])
    ? (z >= 0 ? 'front' : 'rear') : (x >= 0 ? 'right' : 'left');
  state.zones[zone] = Math.min(1, state.zones[zone] + amount * 1.35);
  state.health = destroy ? 0 : Math.max(0, state.health - amount);
  state.engine = destroy ? 1 : Math.min(1, state.engine + amount * (zone === 'front' ? 1.25 : 0.34));
  return zone;
}

export function reportDamage(emit, detail, previous) {
  emit('damage:zone', detail);
  const stage = engineStage(detail.engineDamage, detail.health === 0, previous);
  if (stage !== previous) emit('damage:stage', { id: detail.id, stage });
  if (stage === 'wreck' && previous !== stage) emit('damage:wrecked', detail);
  return stage;
}

export function startEngineFuse(thermal, id, { fuse, radius, strength, ...source }) {
  thermal.add(id, { ...source, blast: { fuseSeconds: ENGINE_FIRE_FUSE, radius, strength } });
  thermal.ignite(id);
  if (fuse !== undefined) thermal.arm(id, fuse);
}

export function captureEngineFuse(thermal, id) {
  const { blast } = thermal.state(id);
  return blast.spent ? 0 : blast.armed ? blast.clock : ENGINE_FIRE_FUSE;
}

export function captureDamage(damage, stage, fuse) {
  return { damage: { ...damage, zones: { ...damage.zones } }, stage, ...(fuse === undefined ? {} : { fuse }) };
}

export function restoreDamage({ damage, stage, fuse }) {
  const unit = n => Number.isFinite(n) && n >= 0 && n <= 1;
  if (!unit(damage?.health) || !unit(damage.engine) ||
      !DAMAGE_ZONES.every(zone => unit(damage.zones?.[zone])) ||
      engineStage(damage.engine, damage.health === 0, stage) !== stage ||
      (fuse !== undefined && (!Number.isFinite(fuse) || fuse < 0 || fuse > ENGINE_FIRE_FUSE))) {
    throw new TypeError('Invalid vehicle damage snapshot');
  }
  return captureDamage(damage, stage, fuse);
}
