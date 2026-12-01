import { clamp } from '../host/system.js';
import { add, cross, dot, inverse, mul, norm, rotate, sub, unit, ZERO } from './math.js';
import { TIER_INTERVAL, WHEEL_NAMES } from './tuning.js';

function torqueAt(curve, rpm) {
  for (let i = 1; i < curve.length; i++) {
    const [high, end] = curve[i];
    if (rpm <= high) {
      const [low, start] = curve[i - 1];
      return start + (end - start) * clamp((rpm - low) / (high - low), 0, 1);
    }
  }
  return 0;
}

function gearbox(car, controls, throttle, signedSpeed, running) {
  const t = car.tuning;
  const wheelRpm = Math.abs(signedSpeed) / t.radiusM * 60 / (2 * Math.PI);
  if (controls.gear === 1) {
    const rpm = wheelRpm * t.finalDrive * t.ratios[car.gear];
    if (rpm > t.shiftUpRpm && car.gear < t.ratios.length - 1) car.gear++;
    else if (rpm < t.shiftDownRpm && car.gear > 0) car.gear--;
  } else car.gear = 0;
  const ratio = controls.gear === -1 ? t.reverseRatio : t.ratios[car.gear];
  const coupledRpm = controls.gear === 0 || signedSpeed * controls.gear < 0 ? 0 : wheelRpm * ratio * t.finalDrive;
  const rpm = Math.max(t.idleRpm + (t.launchRpm - t.idleRpm) * Math.abs(throttle), coupledRpm);
  car.rpm = running ? Math.min(t.torqueCurve.at(-1)[0], rpm) : 0;
  return throttle * torqueAt(t.torqueCurve, rpm) * ratio * t.finalDrive * t.efficiency / (2 * t.radiusM);
}

function wheelGeometry(car, centerPose, up, physics) {
  const t = car.tuning;
  const sag = t.massKg * 9.81 / (4 * t.springNPerM);
  const mountHeight = t.radiusM + t.restM - sag;
  const castLength = t.radiusM + t.restM + t.droopM;
  const world = local => add(centerPose.position, rotate(centerPose.quaternion, sub(local, t.centerM)));
  const ray = origin => physics.raycast(origin, add(origin, mul(up, -castLength)), car.wheelRay);
  const axleHits = car.tier === 'low' ? [ray(world([0, mountHeight, t.wheelbaseM / 2])),
    ray(world([0, mountHeight, -t.wheelbaseM / 2]))] : null;

  return WHEEL_NAMES.map((name, i) => {
    const front = i < 2;
    const origin = world([(i % 2 ? 1 : -1) * t.trackM / 2, mountHeight, (front ? 1 : -1) * t.wheelbaseM / 2]);
    const hit = axleHits ? axleHits[front ? 0 : 1] : ray(origin);
    const alignment = hit ? dot(up, hit.normal) : 0;
    // At low quality the two wheels on each axle share the sampled ground plane.
    const distance = alignment > 0.25 ? (axleHits ? dot(sub(origin, hit.point), hit.normal) / alignment : hit.distanceM) : Infinity;
    const grounded = distance >= 0 && distance <= castLength;
    const lengthM = grounded ? clamp(distance - t.radiusM, t.restM - t.compressionM, t.restM + t.droopM) : t.restM + t.droopM;
    const hub = add(origin, mul(up, -lengthM));
    return { name, front, grounded, compressionM: t.restM - lengthM,
      localHub: rotate(inverse(centerPose.quaternion), sub(hub, centerPose.position)),
      ...(grounded ? { point: add(origin, mul(up, -distance)), normal: hit.normal, ground: hit.handle } : {}) };
  });
}

function sampleTires(car, centerPose, velocity, physics, steer, dt) {
  const t = car.tuning, q = centerPose.quaternion;
  const up = rotate(q, [0, 1, 0]);
  const wheels = wheelGeometry(car, centerPose, up, physics);
  const speedLimit = 1 + 0.035 * Math.abs(car.signedSpeed);
  const angle = steer * t.maxSteerRad / speedLimit;
  const frontDirection = rotate(q, [Math.sin(angle), 0, Math.cos(angle)]);
  const rearDirection = rotate(q, [0, 0, 1]);
  const maxLoad = t.massKg * 9.81;
  const worldPointVelocity = point => add(velocity.linear, cross(velocity.angular, sub(point, centerPose.position)));

  for (let i = 0; i < wheels.length; i++) {
    const w = wheels[i];
    if (!w.grounded) continue;
    const otherLinear = w.ground ? physics.velocity(w.ground).linear : ZERO;
    const relative = sub(worldPointVelocity(w.point), otherLinear);
    const mate = wheels[i ^ 1];
    const roll = mate.grounded ? (w.compressionM - mate.compressionM) * t.antiRollNPerM : 0;
    w.load = clamp(w.compressionM * t.springNPerM - dot(relative, up) * t.damperNsPerM + roll, 0, maxLoad);
    const direction = w.front ? frontDirection : rearDirection;
    w.forward = unit(sub(direction, mul(w.normal, dot(direction, w.normal))));
    w.side = cross(w.normal, w.forward);
    w.localPoint = rotate(inverse(q), sub(w.point, centerPose.position));
    w.longSpeed = dot(relative, w.forward);
    const sideSpeed = dot(relative, w.side), maxSideForce = Math.abs(sideSpeed) * t.massKg / (4 * dt);
    w.slipAngle = Math.atan2(sideSpeed, Math.abs(w.longSpeed) + 2.5);
    const sideForce = car.tier === 'high' ? -w.slipAngle * t.corneringStiffnessN :
      -sideSpeed * t.massKg / (car.tier === 'medium' ? 0.39 : 0.26);
    w.lateral = clamp(sideForce, -maxSideForce, maxSideForce);
  }
  car.steerRad = angle;
  car.wheels = wheels;
}

function highLongitudinal(car, i, w, motor, brake, grip, dt) {
  const t = car.tuning, wheelMass = t.wheelInertia / t.radiusM ** 2;
  const rolling = t.rollingN * clamp(w.longSpeed * 4, -1, 1);
  const speed = car.treadSpeed[i];
  const slipDenominator = Math.max(3, Math.abs(w.longSpeed));
  const stiffness = t.longitudinalStiffnessN / slipDenominator;
  // Implicit wheel inertia and linear tire stiffness avoid an explicit stiff
  // spring at low speed. Braking may stop the tread but never reverses it.
  const free = speed + (motor - rolling) * dt / wheelMass;
  const unlocked = (free + stiffness * dt / wheelMass * w.longSpeed) / (1 + stiffness * dt / wheelMass);
  const braking = Math.sign(unlocked) * Math.min(brake, Math.abs(unlocked) * (wheelMass / dt + stiffness));
  const target = (free + (stiffness * w.longSpeed - braking) * dt / wheelMass) / (1 + stiffness * dt / wheelMass);
  const longitudinal = stiffness * (target - w.longSpeed);
  const lateral = w.lateral * grip.lateral;
  const friction = Math.min(1, grip.limit / Math.max(1e-12, Math.hypot(longitudinal, lateral)));
  const actual = longitudinal * friction;
  const next = free - (actual + braking) * dt / wheelMass;
  // Bound the virtual tread speed when a tire spins on a low-grip patch.
  const maxSlipSpeed = Math.max(6, Math.abs(w.longSpeed) * 0.6);
  car.treadSpeed[i] = clamp(next, w.longSpeed - maxSlipSpeed, w.longSpeed + maxSlipSpeed);
  w.slipRatio = (car.treadSpeed[i] - w.longSpeed) / slipDenominator;
  return [actual, lateral * friction];
}

export function stepChassis(car, centerPose, velocity, physics, core, throttle, dt, tick) {
  const t = car.tuning, interval = TIER_INTERVAL[car.tier], controls = core.controls;
  if (tick % interval === 0 || !car.wheels.length) sampleTires(car, centerPose, velocity, physics, controls.steer, dt * interval);
  const torque = gearbox(car, controls, throttle, car.signedSpeed, core.running);
  const { position, quaternion } = centerPose;
  let driveN = 0;
  for (let i = 0; i < car.wheels.length; i++) {
    const w = car.wheels[i];
    if (!w.grounded) {
      car.treadSpeed[i] = car.signedSpeed;
      continue;
    }
    const handbrake = controls.handbrake && !w.front;
    const brake = controls.brake * t.brakeN * (w.front ? 1 : 0.74) + (handbrake ? t.handbrakeN : 0);
    const drive = w.front ? torque : 0;
    driveN += drive;
    const limit = w.load * t.grip * (handbrake ? t.handbrakeGrip : 1);
    const lateralScale = handbrake ? 0.34 : 1;
    let longitudinal, lateral;
    if (car.tier === 'high') {
      [longitudinal, lateral] = highLongitudinal(car, i, w, drive, brake, { limit, lateral: lateralScale }, dt);
    } else {
      const stopForce = w.longSpeed * t.massKg / (4 * dt * interval);
      longitudinal = drive - Math.sign(stopForce) * Math.min(Math.abs(stopForce), brake + t.rollingN);
      lateral = w.lateral * lateralScale;
      const scale = Math.min(1, limit / Math.max(1e-12, Math.hypot(longitudinal, lateral)));
      longitudinal *= scale;
      lateral *= scale;
      w.slipRatio = 0;
      car.treadSpeed[i] = w.longSpeed;
    }
    const force = add(mul(w.normal, w.load), add(mul(w.forward, longitudinal), mul(w.side, lateral)));
    if (w.load > 0) {
      physics.applyForce(car.body, force, add(position, rotate(quaternion, w.localPoint)));
      if (w.ground) physics.applyForce(w.ground, mul(force, -1), w.point);
    }
  }
  const planarVelocity = [velocity.linear[0], 0, velocity.linear[2]], speed = norm(planarVelocity);
  const drag = mul(planarVelocity, -t.drag * speed);
  const aero = t.downforce ? add(drag, mul(rotate(quaternion, [0, -1, 0]), t.downforce * speed ** 2)) : drag;
  if (norm(aero) > 0) physics.applyForce(car.body, aero);
  car.driveN = driveN;
}
