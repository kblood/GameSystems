// A reference implementation of the rail dynamics interface (interface.js, class "rail"): the vehicle follows a spline with
// traction and braking curves. It is the F2 follower, and the contract the transit lane codes against until the full module
// exists. One degree of freedom per car: distance s along the track.
//
//   const rail = createRailDynamicsStub({ track, emit });
//   rail.add('car1', { tuning: { ...platform.dynamics.base }, track: { id: 'blue', s: 0, direction: 1 } });
//   rail.setControls('car1', { traction: 1, brake: 0, emergencyBrake: false, reverser: 1 });
//   rail.step(0.05);  rail.state('car1').speedMps
//
// Forces (N), per car, direction d = +1 or -1 along the track:
//   traction   = reverser x traction x tractionCurve(v) x tractionScale x adhesionLimit
//   brake      = max(serviceBrakeCurve(v) x brake x brakeScale x (1 - regen)..., emergencyBrakeCurve(v) when emergencyBrake)
//   resistance = davisA + davisB v + davisC v^2 + curveResistance x m g x |curvature| x ... + m g x gradient
// Wheel slip: traction is limited to adhesionDry (adhesionWet) x m g. Derailment: lateral acceleration v^2 x |curvature| above
// derailLateralAccelMps2 x derailThresholdScale derails the car (state.derailed, event rail:derailed); it then stops.
import { evaluateParams, evalCurve } from './evaluate.js';
import { assertDynamics } from './interface.js';

const G = 9.81;

export function createRailDynamicsStub({ track, emit = () => {}, environment = {} } = {}) {
  if (!track || typeof track.length !== 'function' || typeof track.sample !== 'function') throw new TypeError('createRailDynamics needs a track provider with length(trackId) and sample(trackId, s)');
  const cars = new Map();
  let quality = 1;

  const params = car => evaluateParams('rail', { base: car.tuning, damage: car.damage, environment, instances: { bogie: car.bogies, coupler: ['front', 'rear'], door: car.doors } });
  const scaleOf = (value, fallback = 1) => typeof value === 'object' ? Math.min(...Object.values(value)) : value ?? fallback; // the weakest bogie sets the car
  const sumOf = value => typeof value === 'object' ? Object.values(value).reduce((a, b) => a + b, 0) : value ?? 0;

  function wrap(car) {
    const length = track.length(car.track.id);
    if (track.closed?.(car.track.id)) car.track.s = ((car.track.s % length) + length) % length;
    else car.track.s = Math.min(length, Math.max(0, car.track.s));
  }

  const api = {
    add(id, { tuning, track: at, tier = 'F2', bogies = ['front', 'rear'], doors = [], seats = [], userData = {} } = {}) {
      if (cars.has(id)) throw new Error(`Rail vehicle ${id} already exists`);
      if (!tuning?.carMassKg) throw new RangeError('tuning needs the rail dynamics keys (carMassKg, tractionCurve, ...)');
      const car = { id, tuning: { ...tuning }, track: { id: at.id, s: at.s ?? 0, direction: at.direction ?? 1 }, speed: 0, accel: 0, tier, bogies, doors, seats, userData,
        controls: { traction: 0, brake: 0, emergencyBrake: false, reverser: 1 }, damage: {}, tractionN: 0, brakeN: 0, derailed: false, derailRisk: 0, lateral: 0, doorsOpen: {}, emergency: false, occupants: {}, coupled: { front: null, rear: null } };
      cars.set(id, car);
      wrap(car);
    },
    remove(id) { cars.delete(id); },
    setControls(id, controls) { Object.assign(car(id).controls, controls); },
    setTrack(provider) { track = provider; },
    setTier(id, tier) { car(id).tier = tier; },
    setQuality(value) { quality = value; },
    setBodyDamage(id, damage) { car(id).damage = { ...damage }; },
    setDoors(id, doorId, open) { const c = car(id); if (!c.doors.includes(doorId)) return false; c.doorsOpen[doorId] = !!open; emit('rail:doors', { id, door: doorId, open: !!open }); return true; },
    boardingState(id) { const c = car(id); return { stopped: Math.abs(c.speed) < 0.1, doorsOpen: Object.keys(c.doorsOpen).filter(d => c.doorsOpen[d]) }; },
    couple(a, b) { car(a).coupled.rear = b; car(b).coupled.front = a; },
    uncouple(id, end) { const c = car(id); const other = c.coupled[end]; c.coupled[end] = null; if (other && cars.has(other)) { const o = cars.get(other); for (const k of ['front', 'rear']) if (o.coupled[k] === id) o.coupled[k] = null; } },
    /** The swept footprint, for road-vehicle collision tests: centre, tangent, half sizes. */
    occupancy(id) {
      const c = car(id); const p = params(c);
      const sample = track.sample(c.track.id, c.track.s);
      return { id, position: sample.position, tangent: sample.tangent.map(v => v * c.track.direction), halfLengthM: (c.tuning.lengthM ?? 18) / 2, halfWidthM: (c.tuning.widthM ?? 2.8) / 2, massKg: p.carMassKg, speedMps: c.speed };
    },
    /** A road vehicle hit this car. Inelastic momentum exchange slows the car; the event carries the details. */
    reportRoadCollision(id, { otherId = null, otherMassKg = 1500, relativeSpeedMps = 0, point = null } = {}) {
      const c = car(id); const m = params(c).carMassKg;
      const before = c.speed;
      c.speed = Math.sign(before) * Math.max(0, Math.abs(before) - (otherMassKg * Math.abs(relativeSpeedMps)) / (m + otherMassKg));
      emit('rail:road-collision', { id, otherId, relativeSpeedMps, point, speedLossMps: Math.abs(before) - Math.abs(c.speed) });
    },
    state(id) { return view(car(id)); },
    step(dt) {
      for (const c of cars.values()) {
        if (c.derailed) { c.speed *= Math.max(0, 1 - 2 * dt); c.accel = 0; continue; }
        const p = params(c);
        const m = p.carMassKg * (c.tuning.rotatingMassFactor ?? 1.05);
        const v = Math.abs(c.speed);
        const sample = track.sample(c.track.id, c.track.s);
        const driveDir = Math.sign(c.controls.reverser) * c.track.direction; // along +s
        const adhesion = (c.tuning.adhesionDry ?? 0.3) * (p.adhesionScale ?? 1) * p.carMassKg * G;
        let traction = c.controls.traction * evalCurve(c.tuning.tractionCurve, v) * scaleOf(p.tractionScale);
        if (sample.speedLimitMps !== undefined && v > sample.speedLimitMps) traction = 0; // driver aid: no power above the limit
        traction = Math.min(traction, adhesion);
        const service = c.controls.brake * evalCurve(c.tuning.serviceBrakeCurve, v) * scaleOf(p.brakeScale);
        const emergency = c.controls.emergencyBrake ? evalCurve(c.tuning.emergencyBrakeCurve, v) * scaleOf(p.brakeScale) : 0;
        const brake = Math.min(Math.max(service, emergency), adhesion * 1.2);
        const curveDrag = (c.tuning.curveResistanceNPerKgPerM ?? 0) * p.carMassKg * Math.abs(sample.curvature) * 100;
        const rolling = c.tuning.davisA + c.tuning.davisB * v + scaleOf(p.davisC) * v * v + curveDrag + sumOf(p.extraRollingN);
        const driving = driveDir * traction - p.carMassKg * G * sample.gradient; // along +s: motor minus the slope
        const sgn = Math.sign(c.speed);
        let next;
        if (v < 0.02) {
          const hold = brake + c.tuning.davisA;
          const net = Math.abs(driving) <= hold ? 0 : driving - Math.sign(driving) * hold;
          next = c.speed + (net / m) * dt;
        } else {
          next = c.speed + ((driving - sgn * (brake + rolling)) / m) * dt;
          if (Math.sign(next) !== sgn) next = 0; // brakes and drag stop the car, they never reverse it
        }
        const a = (next - c.speed) / dt;
        c.speed = next;
        c.accel = a; c.tractionN = traction; c.brakeN = brake;
        if (Math.abs(c.speed) > (c.tuning.maxSpeedMps ?? Infinity)) c.speed = Math.sign(c.speed) * c.tuning.maxSpeedMps;
        c.track.s += c.speed * dt;
        wrap(c);
        c.lateral = c.speed * c.speed * Math.abs(sample.curvature);
        const threshold = c.tuning.derailLateralAccelMps2 * scaleOf(p.derailThresholdScale);
        c.derailRisk = Math.min(1, c.lateral / threshold);
        if (c.lateral > threshold) { c.derailed = true; emit('rail:derailed', { id: c.id, lateralAccelMps2: c.lateral, speedMps: Math.abs(c.speed) }); }
        if (c.controls.emergencyBrake && !c.emergency) { c.emergency = true; emit('rail:emergency-brake', { id: c.id, speedMps: v }); }
        if (!c.controls.emergencyBrake && Math.abs(c.speed) < 0.05) c.emergency = false;
      }
    },
    capture() { return { schema: 'gamesystems.rail-dynamics.v1', cars: [...cars.values()].map(c => ({ id: c.id, tuning: c.tuning, track: c.track, speed: c.speed, derailed: c.derailed, damage: c.damage, controls: c.controls })) }; },
    restore(data) { cars.clear(); for (const s of data.cars) { api.add(s.id, { tuning: s.tuning, track: s.track }); Object.assign(cars.get(s.id), { speed: s.speed, derailed: s.derailed, damage: s.damage, controls: s.controls }); } },
    enter(id, occupantId, seat) { const c = car(id); if (c.occupants[seat]) return { ok: false, reason: 'occupied' }; if (Math.abs(c.speed) > 0.1) return { ok: false, reason: 'moving' }; c.occupants[seat] = occupantId; return { ok: true }; },
    exit(id, occupantId) { const c = car(id); for (const [seat, o] of Object.entries(c.occupants)) if (o === occupantId) { if (Math.abs(c.speed) > 0.1) return { ok: false, reason: 'moving' }; delete c.occupants[seat]; return { ok: true, seat }; } return { ok: false, reason: 'occupant' }; },
    nearestEntry() { return null; },
    seatPose() { return null; },
    releaseOccupant(id, occupantId) { const c = car(id); for (const [seat, o] of Object.entries(c.occupants)) if (o === occupantId) delete c.occupants[seat]; },
    dispose() { cars.clear(); },
    get quality() { return quality; },
  };
  function car(id) { const c = cars.get(id); if (!c) throw new RangeError(`Unknown rail vehicle ${id}`); return c; }
  function view(c) {
    const p = params(c);
    return { id: c.id, tier: c.tier, trackId: c.track.id, s: c.track.s, direction: c.track.direction, speedMps: c.speed, accelMps2: c.accel, tractionN: c.tractionN, brakeN: c.brakeN,
      carStates: [{ id: c.id, doorsOpen: { ...c.doorsOpen }, coupled: { ...c.coupled } }], lateralAccelMps2: c.lateral, derailRisk: c.derailRisk, derailed: c.derailed, effective: p };
  }
  return assertDynamics('rail', api);
}
