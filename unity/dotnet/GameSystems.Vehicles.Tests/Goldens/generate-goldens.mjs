// Goldens for com.gamesystems.vehicles, generated from the JS source of truth (extensions/vehicle-dynamics, vehicle,
// vehicle-damage). Run from anywhere:  node unity/dotnet/GameSystems.Vehicles.Tests/Goldens/generate-goldens.mjs
// The crumple goldens need three.js: it is found in webxr-demo/node_modules, or set THREE_MODULE to a three.module.js path.
//
// Files written next to this script:
//   math.json      V8 Math.hypot bits and the quaternion helpers of vehicle-dynamics/math.js
//   tyres.json     torqueAt, gearbox, the HIGH tread model, the static-friction hold, tyre damage state machines
//   steps.json     single stepChassis calls on states recorded from the scripted runs (forces and car state after)
//   runs.json      scripted runs (launch, brake, slalom per slice car, plus extra coverage runs): controls, samples, end state
//   dents.json     crush energy/depth curves, impact damage, zones, corner normals, the dent planner and whole crumple hits
//                  (with the crash marks of the meshes that carry the attribute)
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '../../../..');
const ext = rel => pathToFileURL(path.join(repo, 'extensions', rel)).href;

// Module internals (not exported by the JS) are loaded from a copy of the source with absolute imports and an export list.
async function internals(rel, names) {
  const file = path.join(repo, 'extensions', rel);
  const base = pathToFileURL(file);
  let source = fs.readFileSync(file, 'utf8');
  source = source.replace(/from '(\.\.?\/[^']+)'/g, (_, spec) => `from '${new URL(spec, base).href}'`);
  source += `\nexport { ${names.join(', ')} };\n`;
  return import(`data:text/javascript;base64,${Buffer.from(source).toString('base64')}`);
}

const { createVehicleSystem } = await import(ext('vehicle/index.js'));
const { createVehicleDynamicsSystem, VEHICLE_DYNAMICS_STEP: H } = await import(ext('vehicle-dynamics/index.js'));
const { dynamicsTuning, ASTER_DYNAMICS } = await import(ext('vehicle/dynamics-tuning.js'));
const { stepChassis } = await import(ext('vehicle-dynamics/solver.js'));
const tires = await import(ext('vehicle-dynamics/tires.js'));
const vmath = await import(ext('vehicle-dynamics/math.js'));
const solverInternals = await internals('vehicle-dynamics/solver.js', ['torqueAt', 'gearbox', 'highLongitudinal', 'holdTire']);
const damage = await import(ext('vehicle-damage/index.js'));
const crumple = await import(ext('vehicle-damage/crumple.js'));
const crumpleInternals = await internals('vehicle-damage/crumple.js', ['falloff', 'footprint', 'wrinkle', 'buckle']);
const { fakeVehiclePhysics } = await import(pathToFileURL(path.join(repo, 'webxr-demo/tests/helpers/vehicle-dynamics-physics.js')).href);
const { add, cross, dot, horizontal, headingOf, inverse, mul, multiplyQuaternion, norm, rotate, spinQuaternion, sub, yaw } = vmath;

// Deterministic inputs: mulberry32, as in extensions/world-layout/geometry.js.
function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const rng = mulberry32(20261210);
const uniform = (lo, hi) => lo + (hi - lo) * rng();
const pick = list => list[Math.floor(rng() * list.length)];
const write = (name, data) => {
  fs.writeFileSync(path.join(here, name), JSON.stringify(data) + '\n');
  console.log(`${name}: ${(fs.statSync(path.join(here, name)).size / 1024).toFixed(0)} KiB`);
};

// --------------------------------------------------------------------------------------------------------------------------------
// Cars and terrain

const CARS = Object.fromEntries(['mote_hatch', 'vireo_coupe', 'halden_suv'].map(id =>
  [id, JSON.parse(fs.readFileSync(path.join(repo, 'export/vehicles', `${id}.vehicle.json`), 'utf8'))]));
const TUNING = { aster_sedan: dynamicsTuning() };
for (const [id, json] of Object.entries(CARS)) TUNING[id] = dynamicsTuning(json.dynamics);

// Terrain for the reference physics: planes, each used where its hit lies within [zMin, zMax) (null = unbounded).
const unit3 = v => mul(v, 1 / norm(v));
const TERRAIN = {
  flat: [{ point: [0, 0, 0], normal: [0, 1, 0], zMin: null, zMax: null }],
  // A 0.15 m kerb ramp over 0.5 m at z = 20, then a raised deck.
  ramp: [
    { point: [0, 0, 0], normal: [0, 1, 0], zMin: null, zMax: 20 },
    { point: [0, 0, 20], normal: unit3([0, 0.5, -0.15]), zMin: 20, zMax: 20.5 },
    { point: [0, 0.15, 20.5], normal: [0, 1, 0], zMin: 20.5, zMax: null },
  ],
};

// The reference rigid-body physics: webxr-demo/tests/helpers/vehicle-dynamics-physics.js (scalar inertia = mass, gravity,
// semi-implicit Euler), with the raycast generalised to the plane terrain above. On 'flat' it returns exactly what the helper does.
function referencePhysics(terrain) {
  const physics = fakeVehiclePhysics();
  const planes = TERRAIN[terrain];
  physics.raycast = (from, to) => {
    const ray = sub(to, from);
    let best = null;
    for (const plane of planes) {
      const denom = dot(ray, plane.normal);
      if (!(denom < 0)) continue;
      const fraction = dot(sub(plane.point, from), plane.normal) / denom;
      if (fraction < 0 || fraction > 1) continue;
      const point = add(from, mul(ray, fraction));
      if ((plane.zMin !== null && point[2] < plane.zMin) || (plane.zMax !== null && point[2] >= plane.zMax)) continue;
      if (best && fraction >= best.fraction) continue;
      best = { point, normal: [...plane.normal], handle: null, fraction, distanceM: Math.hypot(...ray) * fraction };
    }
    return best;
  };
  return physics;
}

// --------------------------------------------------------------------------------------------------------------------------------
// The body-path tick of createVehicleDynamicsSystem.advance for one car on its own (no contacts, engine running, no fuel or power
// limits): the same calls in the same order. checkHarness() below proves it bit-identical to the real system on flat ground.

const longitudinalSpeed = (linear, quaternion) => dot(linear, horizontal(headingOf(quaternion)));

function makeCar(carId, tier, physics, { position = [0, 0, 0], heading = 0 } = {}) {
  const t = TUNING[carId];
  const car = {
    id: carId, tier, tuning: t, body: null, wheels: [], treadSpeed: [0, 0, 0, 0], gear: 0, rpm: 0, steerRad: 0,
    signedSpeed: 0, driveN: 0, minimalRideM: 0, resampleTires: false, massKg: t.massKg,
    wheelRay: { mask: 1 }, impactRay: { group: 8, mask: -1 },
  };
  tires.setTires(car, tires.newTires());
  const q = yaw(heading);
  car.body = physics.addBody(null, t.massKg, { position: add(position, rotate(q, t.centerM)), quaternion: q },
    { velocity: [0, 0, 0], spin: [0, 0, 0] });
  car.wheelRay.ignore = undefined; // group 8 does not overlap terrain mask 1
  car.impactRay.ignore = car.body;
  return car;
}

function tickCar(car, physics, controls, tick, { surfaceGrip = 1, events = [], onBeforeSolve, onAfterSolve } = {}) {
  const core = { running: true, controls };
  const throttle = controls.throttle * controls.gear * 1;
  const pose = physics.pose(car.body), velocity = physics.velocity(car.body);
  car.signedSpeed = longitudinalSpeed(velocity.linear, pose.quaternion);
  onBeforeSolve?.(pose, velocity, throttle);
  stepChassis(car, pose, velocity, physics, core, throttle, H, tick, surfaceGrip);
  onAfterSolve?.();
  physics.stepFixed(H);
  const after = readBody(car, physics);
  car.signedSpeed = longitudinalSpeed(after.linear, after.quaternion);
  if (car.activeTires) tires.advanceTires(car, H, events);
  return after;
}

function readBody(car, physics) {
  const pose = physics.pose(car.body), velocity = physics.velocity(car.body);
  return { position: sub(pose.position, rotate(pose.quaternion, car.tuning.centerM)), quaternion: [...pose.quaternion],
    linear: [...velocity.linear], angular: [...velocity.angular] };
}

function checkHarness(carId, script) {
  const vehicle = createVehicleSystem();
  vehicle.add('car', { definition: CARS[carId] });
  const physicsA = fakeVehiclePhysics();
  const drive = createVehicleDynamicsSystem({ vehicle, physics: physicsA });
  drive.add('car', { terrainMask: 1 });
  vehicle.start('car');
  const physicsB = fakeVehiclePhysics();
  const car = makeCar(carId, 'high', physicsB);
  for (let tick = 0; tick < script.length; tick++) {
    vehicle.setControls('car', script[tick]);
    drive.step(H);
    const b = tickCar(car, physicsB, script[tick], tick);
    const a = drive.state('car');
    for (const key of ['position', 'quaternion', 'linear', 'angular']) {
      a[key].forEach((value, i) => {
        if (value !== b[key][i]) throw new Error(`harness differs from the system at tick ${tick}: ${key}[${i}] ${value} vs ${b[key][i]}`);
      });
    }
    if (a.rpm !== car.rpm || a.gear !== car.gear + 1) throw new Error(`harness gearbox differs at tick ${tick}`);
  }
}

// --------------------------------------------------------------------------------------------------------------------------------
// Scripts: one controls object per tick.

const seconds = s => Math.round(s / H);
const controlsOf = (throttle, brake, steer, gear, handbrake) => ({ throttle, brake, steer, gear, handbrake });
const SCRIPTS = {
  // Held on the brake, then full throttle through the gears.
  launch: () => Array.from({ length: seconds(8) }, (_, k) => k < seconds(0.25) ? controlsOf(0, 1, 0, 1, false) : controlsOf(1, 0, 0, 1, false)),
  // Full throttle, then full brake to a standstill (the static hold catches the car).
  brake: () => Array.from({ length: seconds(8) }, (_, k) => k < seconds(4.5) ? controlsOf(1, 0, 0, 1, false) : controlsOf(0, 1, 0, 1, false)),
  // Part throttle with a sine steer, a handbrake pulse at the end.
  slalom: () => Array.from({ length: seconds(10) }, (_, k) => {
    const t = k * H;
    const steer = t < 1.5 ? 0 : 0.7 * Math.sin(2 * Math.PI * (t - 1.5) / 2.5);
    return controlsOf(0.6, 0, steer, 1, t >= 8.5 && t < 9);
  }),
  reverse: () => Array.from({ length: seconds(5) }, (_, k) => k < seconds(4) ? controlsOf(1, 0, -0.3, -1, false) : controlsOf(0, 0.6, 0, -1, false)),
  curb: () => Array.from({ length: seconds(7) }, (_, k) => controlsOf(k < seconds(5) ? 0.45 : 0, k < seconds(5) ? 0 : 0.8, 0.05, 1, false)),
  // Throttle with a punctured front-left tyre: punctured -> flat (4 s) -> rim (12 s of flat driving).
  puncture: () => Array.from({ length: seconds(19) }, () => controlsOf(0.35, 0, 0, 1, false)),
};
const PUNCTURE_TICK = seconds(1);

const RUNS = [
  ...['mote_hatch', 'vireo_coupe', 'halden_suv'].flatMap(carId => ['launch', 'brake', 'slalom'].map(script =>
    ({ name: `${script}-${carId}`, car: carId, tier: 'high', terrain: 'flat', script, acceptance: true }))),
  { name: 'slalom-vireo_coupe-medium', car: 'vireo_coupe', tier: 'medium', terrain: 'flat', script: 'slalom' },
  { name: 'slalom-mote_hatch-low', car: 'mote_hatch', tier: 'low', terrain: 'flat', script: 'slalom' },
  { name: 'reverse-halden_suv', car: 'halden_suv', tier: 'high', terrain: 'flat', script: 'reverse' },
  { name: 'curb-aster_sedan', car: 'aster_sedan', tier: 'high', terrain: 'ramp', script: 'curb' },
  { name: 'curb-aster_sedan-low', car: 'aster_sedan', tier: 'low', terrain: 'ramp', script: 'curb' },
  { name: 'curb-mote_hatch-medium', car: 'mote_hatch', tier: 'medium', terrain: 'ramp', script: 'curb' },
  { name: 'puncture-aster_sedan', car: 'aster_sedan', tier: 'high', terrain: 'flat', script: 'puncture' },
];

for (const carId of Object.keys(CARS)) for (const script of ['launch', 'slalom']) checkHarness(carId, SCRIPTS[script]());
console.log('harness matches createVehicleDynamicsSystem bit for bit');

// --------------------------------------------------------------------------------------------------------------------------------
// Snapshots (plain JSON) of the car fields stepChassis reads and writes.

const json = value => JSON.parse(JSON.stringify(value));
function carSnapshot(car) {
  return json({ tier: car.tier, massKg: car.massKg, signedSpeed: car.signedSpeed, gear: car.gear, rpm: car.rpm, steerRad: car.steerRad,
    driveN: car.driveN, treadSpeed: car.treadSpeed, holds: car.holds ?? null, tires: car.tires, tireProfiles: car.tireProfiles,
    activeTires: car.activeTires, resampleTires: car.resampleTires, minimalRideM: car.minimalRideM,
    wheels: car.wheels.map(w => ({ ...w, tire: undefined, tireIndex: car.tireProfiles.indexOf(w.tire) })) });
}

function runScript(run, stepPicker) {
  const physics = referencePhysics(run.terrain);
  const car = makeCar(run.car, run.tier, physics);
  const script = SCRIPTS[run.script]();
  const samples = [], steps = [], events = [];
  let distanceM = 0, maxSpeed = 0, maxYawRate = 0, maxRoll = 0, stopTick = -1;
  let last = readBody(car, physics);
  for (let tick = 0; tick < script.length; tick++) {
    if (run.script === 'puncture' && tick === PUNCTURE_TICK) {
      tires.applyTireDamage(car, 0, { amount: car.tuning.tireDamage.punctureAmount, point: null, cause: 'impact' }, events);
    }
    const record = stepPicker(tick);
    let input, forces;
    const options = { events };
    if (record) {
      options.onBeforeSolve = (pose, velocity, throttle) => {
        input = { tick, controls: script[tick], throttle, pose: json(pose), velocity: json(velocity), car: carSnapshot(car) };
        forces = [];
        const apply = physics.applyForce;
        physics.applyForce = (handle, force, point) => { forces.push({ handle, force: [...force], point: point ? [...point] : null }); apply(handle, force, point); };
        options.restore = () => { physics.applyForce = apply; };
      };
      options.onAfterSolve = () => {
        options.restore();
        steps.push({ run: run.name, carId: run.car, terrain: run.terrain, body: car.body, ...input, forces, after: carSnapshot(car) });
      };
    }
    const motion = tickCar(car, physics, script[tick], tick, options);
    distanceM += Math.hypot(motion.position[0] - last.position[0], motion.position[2] - last.position[2]);
    maxSpeed = Math.max(maxSpeed, Math.abs(car.signedSpeed));
    maxYawRate = Math.max(maxYawRate, Math.abs(motion.angular[1]));
    maxRoll = Math.max(maxRoll, Math.abs(rotate(motion.quaternion, [1, 0, 0])[1]));
    if (stopTick < 0 && run.script === 'brake' && script[tick].brake && Math.abs(car.signedSpeed) < 0.05) stopTick = tick;
    last = motion;
    if ((tick + 1) % 60 === 0) samples.push({ tick, ...json(motion), signedSpeed: car.signedSpeed, gear: car.gear, rpm: car.rpm });
  }
  const end = { ...json(last), signedSpeed: car.signedSpeed, gear: car.gear, rpm: car.rpm, steerRad: car.steerRad, driveN: car.driveN,
    treadSpeed: [...car.treadSpeed], tires: json(car.tires) };
  return { run: { ...run, ticks: script.length, controls: compress(script), samples, end,
    summary: { distanceM, maxSpeed, maxYawRate, maxRoll, stopTick }, events: events.map(([name, d]) => [name, d.wheel]) }, steps };
}

// Controls as [tick, throttle, brake, steer, gear, handbrake(0/1)] whenever they change.
function compress(script) {
  const out = [];
  let previous = '';
  script.forEach((c, tick) => {
    const row = [c.throttle, c.brake, c.steer, c.gear, c.handbrake ? 1 : 0];
    const key = row.join(',');
    if (key !== previous) out.push([tick, ...row]);
    previous = key;
  });
  return out;
}

const runs = [], steps = [];
for (const run of RUNS) {
  // Per-step goldens: the first ticks, every 37th tick, and some ticks around the interesting moments.
  const picker = tick => tick < 3 || tick % 101 === 0 || (run.script === 'brake' && tick > seconds(4.5) && tick % 29 === 0) ||
    (run.script === 'curb' && tick % 23 === 0 && tick > seconds(2.5) && tick < seconds(5)) || (run.script === 'puncture' && tick % 151 === 0);
  const result = runScript(run, picker);
  runs.push(result.run);
  steps.push(...result.steps);
}

const tuningOut = Object.fromEntries(Object.entries(TUNING).map(([id, t]) => [id, json(t)]));
write('runs.json', { schema: 'gamesystems.vehicles.goldens.runs.v1', step: H, tuning: tuningOut, terrain: TERRAIN, runs });
write('steps.json', { schema: 'gamesystems.vehicles.goldens.steps.v1', step: H, steps });

// --------------------------------------------------------------------------------------------------------------------------------
// Math goldens

{
  const hypot = [];
  for (let k = 0; k < 400; k++) {
    const n = 2 + (k % 2);
    const scale = 10 ** Math.floor(uniform(-8, 8));
    const args = Array.from({ length: n }, () => uniform(-1, 1) * scale * (rng() < 0.1 ? 1e-9 : 1));
    hypot.push({ args, value: Math.hypot(...args) });
  }
  hypot.push({ args: [0, 0, 0], value: Math.hypot(0, 0, 0) }, { args: [3, 4], value: Math.hypot(3, 4) },
    { args: [1e300, 1e300], value: Math.hypot(1e300, 1e300) }, { args: [-0.1, 0.2, -0.3], value: Math.hypot(-0.1, 0.2, -0.3) });
  const quats = [];
  for (let k = 0; k < 200; k++) {
    const a = (() => { const q = [uniform(-1, 1), uniform(-1, 1), uniform(-1, 1), uniform(-1, 1)]; const s = 1 / Math.hypot(...q); return q.map(x => x * s); })();
    const b = (() => { const q = [uniform(-1, 1), uniform(-1, 1), uniform(-1, 1), uniform(-1, 1)]; const s = 1 / Math.hypot(...q); return q.map(x => x * s); })();
    const v = [uniform(-5, 5), uniform(-5, 5), uniform(-5, 5)];
    const w = k % 10 === 0 ? [0, 0, 0] : [uniform(-3, 3), uniform(-3, 3), uniform(-3, 3)];
    const angle = uniform(-7, 7);
    quats.push({ a, b, v, w, angle, rotate: rotate(a, v), multiply: multiplyQuaternion(a, b), spin: spinQuaternion(w, H),
      heading: headingOf(a), yaw: yaw(angle), horizontal: horizontal(angle), unit: vmath.unit(v), cross: cross(v, w) });
  }
  // Standing on its nose: the right-axis fallback of headingOf.
  for (const angle of [0.3, -2.1, 3.0]) {
    const q = multiplyQuaternion(yaw(angle), [Math.sin(-Math.PI / 4), 0, 0, Math.cos(-Math.PI / 4)]);
    quats.push({ a: q, b: q, v: [1, 2, 3], w: [0, 0, 0], angle, rotate: rotate(q, [1, 2, 3]), multiply: multiplyQuaternion(q, q),
      spin: spinQuaternion([0, 0, 0], H), heading: headingOf(q), yaw: yaw(angle), horizontal: horizontal(angle), unit: vmath.unit([1, 2, 3]),
      cross: cross([1, 2, 3], [0, 0, 0]) });
  }
  write('math.json', { schema: 'gamesystems.vehicles.goldens.math.v1', hypot, quats });
}

// --------------------------------------------------------------------------------------------------------------------------------
// Tyre goldens

{
  const { torqueAt, gearbox, highLongitudinal, holdTire } = solverInternals;
  const carIds = Object.keys(TUNING);
  const torque = [];
  for (let k = 0; k < 300; k++) {
    const carId = pick(carIds), rpm = uniform(-200, 7600);
    torque.push({ carId, rpm, value: torqueAt(TUNING[carId].torqueCurve, rpm) });
  }
  for (const carId of carIds) for (const sample of TUNING[carId].torqueCurve) torque.push({ carId, rpm: sample[0], value: torqueAt(TUNING[carId].torqueCurve, sample[0]) });

  const gearboxCases = [];
  for (let k = 0; k < 600; k++) {
    const carId = pick(carIds), t = TUNING[carId];
    const car = { tuning: t, gear: Math.floor(rng() * t.ratios.length), rpm: 0 };
    const states = ['intact', 'intact', 'intact', 'punctured', 'flat', 'rim', 'detached'];
    const tireList = tires.newTires().map(() => {
      const state = pick(states);
      return { state, damage: 0, deflateSeconds: state === 'punctured' ? uniform(0, t.tireDamage.deflateSeconds) : t.tireDamage.deflateSeconds, flatDriveSeconds: 0 };
    });
    tires.setTires(car, tireList);
    const controls = { gear: pick([1, 1, 1, 0, -1]) };
    const throttle = controls.gear === 0 ? 0 : uniform(0, 1) * controls.gear;
    const signedSpeed = uniform(-14, 60) * (rng() < 0.05 ? 0 : 1);
    const running = rng() > 0.05;
    const input = { carId, gear: car.gear, tires: json(car.tires), controls, throttle, signedSpeed, running };
    const value = gearbox(car, controls, throttle, signedSpeed, running);
    gearboxCases.push({ ...input, value, gearAfter: car.gear, rpm: car.rpm });
  }

  const tread = [];
  for (let k = 0; k < 800; k++) {
    const carId = pick(carIds), t = TUNING[carId];
    const scale = pick([1, 1, 1, 0.78, 0.61]);
    const longSpeed = rng() < 0.1 ? 0 : uniform(-30, 60) * pick([1, 0.1, 0.01]);
    const car = { tuning: t, treadSpeed: [0, 0, 0, 0] };
    const i = Math.floor(rng() * 4);
    car.treadSpeed[i] = longSpeed + uniform(-8, 8) * pick([1, 0.1, 0]);
    const w = { radiusM: t.radiusM * scale, longSpeed, lateral: uniform(-12000, 12000) * pick([1, 0.2, 0]),
      tire: { longitudinalStiffness: pick([1, 1, 0.38, 0.13]) } };
    const motor = rng() < 0.3 ? 0 : uniform(-2000, 8000);
    const brake = rng() < 0.5 ? 0 : uniform(0, 9000);
    const grip = { limit: uniform(0, 16000), lateral: pick([1, 0.34]) };
    const dt = pick([H, 2 * H, 4 * H]);
    const input = { carId, i, treadSpeed: car.treadSpeed[i], radiusM: w.radiusM, longSpeed, lateral: w.lateral,
      longitudinalStiffness: w.tire.longitudinalStiffness, motor, brake, limit: grip.limit, lateralScale: grip.lateral, dt };
    const [longitudinal, lateral] = highLongitudinal(car, i, w, motor, brake, grip, dt);
    tread.push({ ...input, longitudinal, lateralOut: lateral, treadAfter: car.treadSpeed[i], slipRatio: w.slipRatio });
  }

  const holds = [];
  for (let k = 0; k < 800; k++) {
    const carId = pick(carIds), t = TUNING[carId];
    const active = rng() < 0.5;
    const car = { tuning: t, massKg: t.massKg * pick([1, 1, 1.2]), holds: [0, 1, 2, 3].map(() => ({ active, x: 0, y: 0 })) };
    const i = Math.floor(rng() * 4);
    car.holds[i] = { active, x: active ? uniform(-0.05, 0.05) : 0, y: active ? uniform(-0.05, 0.05) : 0 };
    const speedScale = pick([0.05, 0.2, 0.5, 1]);
    const w = { longSpeed: uniform(-1, 1) * speedScale, sideSpeed: uniform(-1, 1) * speedScale, load: uniform(0, t.massKg * 9.81 / 2),
      tire: { grip: pick([1, 1, 0.26, 0.08]) } };
    const drive = rng() < 0.6 ? 0 : uniform(-3000, 3000);
    const brake = rng() < 0.2 ? 0 : uniform(0, 12000);
    const dt = H, update = pick([0, H, 2 * H, 4 * H]), surfaceGrip = pick([1, 1, 0.6, 0.35]);
    const input = { carId, i, massKg: car.massKg, hold: { ...car.holds[i] }, longSpeed: w.longSpeed, sideSpeed: w.sideSpeed, load: w.load,
      grip: w.tire.grip, drive, brake, dt, update, surfaceGrip };
    const value = holdTire(car, i, w, drive, brake, dt, update, surfaceGrip);
    holds.push({ ...input, value, holdAfter: { ...car.holds[i] } });
  }

  // Tyre damage state machines: impacts, bursts, deflation, flat driving, detaching; profiles and minimal-tier traction after each op.
  const machines = [];
  for (let k = 0; k < 16; k++) {
    const carId = pick(carIds), t = TUNING[carId];
    const car = { id: 'car', tuning: t, signedSpeed: 0, body: null, wheels: [], massKg: t.massKg, minimalRideM: 0 };
    tires.setTires(car, tires.newTires());
    const ops = [];
    for (let n = 0; n < 40; n++) {
      const events = [];
      const kind = pick(['damage', 'damage', 'burst', 'advance', 'advance', 'advance', 'advance', 'speed']);
      const op = { kind };
      if (kind === 'damage' || kind === 'burst') {
        op.index = Math.floor(rng() * 4);
        op.amount = pick([0.05, 0.1, 0.25, 0.3, 0.5, 0.9, 1]);
        tires.applyTireDamage(car, op.index, { amount: op.amount, burst: kind === 'burst', point: null }, events);
      } else if (kind === 'advance') {
        op.dt = pick([H, 0.25, 0.5, 1, 2]);
        tires.advanceTires(car, op.dt, events);
      } else {
        op.signedSpeed = pick([0, 1, 3, -5, 20]);
        car.signedSpeed = op.signedSpeed;
      }
      ops.push({ ...op, tires: json(car.tires), profiles: json(car.tireProfiles), activeTires: car.activeTires,
        resampleTires: Boolean(car.resampleTires), events: events.map(([name, d]) => [name, d.wheel]),
        traction: tires.minimalTraction(car), states: Object.values(tires.tireStates(car)).map(x => [x.pressure, x.radiusScale, x.radiusM, x.radiusDropM]) });
    }
    machines.push({ carId, ops });
  }

  const nearest = [];
  for (let k = 0; k < 300; k++) {
    const carId = pick(carIds), t = TUNING[carId];
    const car = { tuning: t, minimalRideM: rng() < 0.5 ? 0 : uniform(0, 0.1), wheels: [] };
    tires.setTires(car, tires.newTires().map(() => pick([
      { state: 'intact', damage: 0, deflateSeconds: 0, flatDriveSeconds: 0 },
      { state: 'flat', damage: 0.3, deflateSeconds: t.tireDamage.deflateSeconds, flatDriveSeconds: 0 },
      { state: 'detached', damage: 1, deflateSeconds: t.tireDamage.deflateSeconds, flatDriveSeconds: 0 }])));
    const withHubs = rng() < 0.5;
    if (withHubs) car.wheels = [0, 1, 2, 3].map(i => ({ localHub: [(i % 2 ? 1 : -1) * t.trackM / 2 + uniform(-0.05, 0.05),
      uniform(-0.4, -0.1), (i < 2 ? 1 : -1) * t.wheelbaseM / 2 + uniform(-0.05, 0.05)] }));
    const point = [uniform(-1.2, 1.2), uniform(0, 1), uniform(-2.5, 2.5)];
    const radius = uniform(0.2, 1.5);
    nearest.push({ carId, tires: json(car.tires), minimalRideM: car.minimalRideM, hubs: withHubs ? car.wheels.map(w => w.localHub) : null,
      point, radius, value: tires.nearestWheel(car, point, radius) });
  }
  write('tyres.json', { schema: 'gamesystems.vehicles.goldens.tyres.v1', step: H, torque, gearbox: gearboxCases, tread, holds, machines, nearest });
}

// --------------------------------------------------------------------------------------------------------------------------------
// Dent goldens

{
  const { CRUMPLE_CURVE, CRUMPLE_TIERS, crumpleCurve, crumpleEnergy, crumpleSoftness, crumpleDepth, damageDepth, crumpleRadius } = crumple;
  const { falloff, footprint, wrinkle, buckle } = crumpleInternals;
  const curves = [CRUMPLE_CURVE, crumpleCurve({ thresholdMps: 1.4, depthPerMps: 0.06, sideSoftness: 1.2, maxDepthM: 0.5 })];
  const randomNormal = () => (rng() < 0.15 ? undefined : unit3([uniform(-1, 1), uniform(-1, 1), uniform(-1, 1)]));
  const energy = [];
  for (let k = 0; k < 600; k++) {
    const curveIndex = k % 7 === 0 ? 1 : 0, curve = curves[curveIndex];
    const deltaV = rng() < 0.1 ? uniform(0, 1) : uniform(0, 25);
    const normal = randomNormal();
    const scaled = normal && rng() < 0.3 ? mul(normal, uniform(0.2, 4)) : normal;
    const damageAmount = uniform(-0.1, 1.2);
    energy.push({ curve: curveIndex, deltaV, normal: scaled ?? null, damage: damageAmount,
      energy: crumpleEnergy(deltaV, curve), softness: crumpleSoftness(scaled, curve), depth: crumpleDepth(deltaV, curve, scaled),
      damageDepth: damageDepth(damageAmount, curve), radius: crumpleRadius(crumpleDepth(deltaV, curve, scaled), curve) });
  }
  const shapes = [];
  for (let k = 0; k < 400; k++) {
    const n = unit3([uniform(-1, 1), uniform(-1, 1), uniform(-1, 1)]);
    const l = [uniform(-2, 2), uniform(-2, 2), uniform(-2, 2)];
    const t = uniform(-0.2, 1.3);
    const wide = pick([1, 1.5, 2.25]);
    shapes.push({ n, l, t, wide, falloff: falloff(t), footprint: footprint(l[0], l[1], l[2], n, wide), wrinkle: wrinkle(...l), buckle: buckle(...l) });
  }
  const impact = [];
  const tuningVariants = [{}, { crushThresholdMps: 3, crushKneeMps: 0, crushCoefficient: 0.003, crushStrength: 1.4 },
    { crushThresholdMps: 5, crushKneeMps: 2, crushCoefficient: 0.002, crushStrength: 0.8 }];
  for (let k = 0; k < 500; k++) {
    const variant = k % 3, deltaV = uniform(0, 30) * (rng() < 0.3 ? 0.2 : 1);
    const v = tuningVariants[variant];
    impact.push({ variant, deltaV, excess: damage.crushExcess(deltaV, v.crushThresholdMps ?? 4, v.crushKneeMps ?? 1), amount: damage.impactAmount(deltaV, v) });
  }
  const zones = [];
  for (let k = 0; k < 400; k++) {
    const localPoint = [uniform(-1.2, 1.2), uniform(0, 1.6), uniform(-2.6, 2.6)];
    const size = [uniform(1.6, 2.1), uniform(1, 1.8), uniform(3.6, 5)];
    const localNormal = rng() < 0.25 ? undefined : [uniform(-1, 1), uniform(-1, 1), uniform(-1, 1)];
    zones.push({ localPoint, size, localNormal: localNormal ?? null, zone: damage.damageZone(localPoint, size, localNormal) });
  }
  const accumulate = [];
  for (let k = 0; k < 30; k++) {
    const state = damage.newDamage();
    const ops = [];
    for (let n = 0; n < 12; n++) {
      const op = { amount: uniform(0, 0.4), localPoint: [uniform(-1, 1), uniform(0, 1.5), uniform(-2.4, 2.4)],
        localNormal: rng() < 0.3 ? null : [uniform(-1, 1), uniform(-0.3, 0.3), uniform(-1, 1)], size: [1.9, 1.4, 4.5], destroy: n === 11 && k % 5 === 0 };
      const zone = damage.accumulateDamage(state, { ...op, localNormal: op.localNormal ?? undefined });
      ops.push({ ...op, zone, after: json(state), stage: damage.engineStage(state.engine, state.health === 0, n ? ops[n - 1].stage : 'clean'),
        power: damage.enginePowerScale(state), misfire: damage.engineMisfire(state.engine, n * 7, `car-${k}`) });
    }
    accumulate.push(ops);
  }
  const tiers = json(CRUMPLE_TIERS);
  const dentHits = await crumpleHits();
  write('dents.json', { schema: 'gamesystems.vehicles.goldens.dents.v1', curve: json(CRUMPLE_CURVE), curves: json(curves), tiers,
    variants: tuningVariants, energy, shapes, impact, zones, accumulate, hits: dentHits });
}

// Whole crumple hits on a synthetic car (identity transforms, so node space is the model frame): a segmented body box, a lining
// panel, a glass pane, a lamp and a dense small badge. Records every vertex position after each hit (Float32, as three.js stores it).
async function crumpleHits() {
  const threePath = process.env.THREE_MODULE ?? [
    path.join(repo, 'webxr-demo/node_modules/three/build/three.module.js'),
    path.resolve(repo, '../../GameSystems/webxr-demo/node_modules/three/build/three.module.js'),
  ].find(p => fs.existsSync(p));
  if (!threePath) throw new Error('three.js not found: set THREE_MODULE to three.module.js');
  const THREE = await import(pathToFileURL(threePath).href);
  const meshSpecs = [
    { name: 'Body', kind: 'body', box: [1.9, 1.1, 4.4], segments: [24, 14, 52], at: [0, 0.75, 0] },
    { name: 'Door_L_lining', kind: 'lining', box: [0.04, 0.6, 1.1], segments: [1, 4, 6], at: [-0.9, 0.8, 0.2], material: 'interior' },
    { name: 'Windshield_glass', kind: 'glass', box: [1.4, 0.04, 0.8], segments: [6, 1, 4], at: [0, 1.36, 1.0] },
    { name: 'Lamp_Head_L', kind: 'lamp', box: [0.3, 0.14, 0.06], segments: [5, 3, 2], at: [-0.6, 0.85, 2.22] },
    { name: 'Badge_detail', kind: 'body', box: [0.2, 0.08, 0.02], segments: [14, 8, 4], at: [0, 0.6, 2.21] },
  ];
  const cases = [];
  const hitLists = [
    { quality: 'HIGH', hits: [
      { localPoint: [0, 0.7, 2.25], localNormal: [0, 0, 1], deltaV: 7.5, crash: 1, zone: 'front' },
      { localPoint: [0.1, 0.75, 2.2], localNormal: [0, 0, 1], deltaV: 9.1, crash: 1, zone: 'front' },
      { localPoint: [-1.0, 0.8, 0.4], localNormal: [-1, 0, 0], deltaV: 5.5, crash: 2, zone: 'left' },
      { localPoint: [0.85, 0.7, -2.05], localNormal: [0.6, 0, -0.8], deltaV: 6.2, crash: 3, zone: 'rear' },
      { localPoint: [0.3, 1.0, -1.0], damage: 0.4, zone: 'right' },
      { localPoint: [0, 0.75, 2.25], localNormal: [0, 0, 1], deltaV: 4.0, crash: 4, zone: 'front' },
    ] },
    { quality: 'MINIMAL', hits: [
      { localPoint: [0.7, 0.9, 2.2], localNormal: [0, 0, 1], deltaV: 11, crash: 1, zone: 'front' },
      { localPoint: [-0.95, 0.75, -0.3], localNormal: [-1, 0.1, 0], deltaV: 9.7, crash: 2, zone: 'left' },
      { localPoint: [0.2, 1.5, 0.3], localNormal: [0, 1, 0], deltaV: 3, crash: 3, zone: 'right' },
      { localPoint: [0, 0.2, 0], localNormal: [0, -1, 0], deltaV: 8, crash: 4 },
      { localPoint: [0, 0.75, 0.5], damage: 0.0001 },
    ] },
    { quality: 'LOW', curve: { thresholdMps: 0.5, cornerGain: 0.3 }, hits: [
      { localPoint: [0.9, 0.8, 1.9], localNormal: [1, 0, 0], deltaV: 8, crash: 1, zone: 'right' },
      { localPoint: [-0.8, 0.7, 2.1], localNormal: [0, 0, 1], deltaV: 6, crash: 2, zone: 'front' },
    ] },
  ];
  for (const list of hitLists) {
    const root = new THREE.Group();
    const meshes = [];
    for (const spec of meshSpecs) {
      const geometry = new THREE.BoxGeometry(...spec.box, ...spec.segments);
      geometry.translate(...spec.at);
      // The crash marks' attribute, as vehicle-materials adds it to a painted mesh: the body and the badge carry it.
      if (spec.kind === 'body') geometry.setAttribute('crumple', new THREE.BufferAttribute(new Uint8Array(geometry.attributes.position.count * 2), 2, true));
      const material = new THREE.MeshStandardMaterial({ name: spec.material ?? spec.kind });
      const mesh = new THREE.Mesh(geometry, material);
      mesh.name = spec.name;
      root.add(mesh);
      meshes.push(mesh);
    }
    const broken = [];
    const c = crumple.createCrumple({ THREE, root, quality: list.quality, curve: list.curve,
      onBreak: (node, kind, detail) => broken.push({ name: node.name, kind, point: detail.point ?? null, depth: detail.depth }) });
    const initial = meshes.map(mesh => ({ name: mesh.name, kind: c.meshes.find(m => m.name === mesh.name)?.kind ?? null,
      positions: Array.from(mesh.geometry.attributes.position.array), normals: Array.from(mesh.geometry.attributes.normal.array),
      index: Array.from(mesh.geometry.index.array) }));
    const results = [];
    let previous = meshes.map(mesh => Float32Array.from(mesh.geometry.attributes.position.array));
    for (const hit of list.hits) {
      const before = broken.length;
      const value = c.hit(hit);
      const now = meshes.map(mesh => Float32Array.from(mesh.geometry.attributes.position.array));
      // Changed vertices only: [vertex, x, y, z] per mesh.
      const moved = now.map((array, m) => {
        const out = [];
        for (let v = 0; v < array.length / 3; v++) {
          if (array[3 * v] !== previous[m][3 * v] || array[3 * v + 1] !== previous[m][3 * v + 1] || array[3 * v + 2] !== previous[m][3 * v + 2])
            out.push(v, array[3 * v], array[3 * v + 1], array[3 * v + 2]);
        }
        return out;
      });
      previous = now;
      // Crash marks (crumple.js markCrumple): the non-zero bytes of each marked mesh, [vertex, x, y] (null: no attribute).
      const marks = meshes.map(mesh => {
        const attribute = mesh.geometry.attributes.crumple;
        if (!attribute) return null;
        const out = [];
        for (let v = 0; v < attribute.count; v++) {
          if (attribute.array[2 * v] || attribute.array[2 * v + 1]) out.push(v, attribute.array[2 * v], attribute.array[2 * v + 1]);
        }
        return out;
      });
      results.push({ hit, value, broken: broken.slice(before), dents: json(c.dents), moved, marks,
        offsets: meshes.map(mesh => mesh.position.toArray()),
        crushAt: [[0, 0.7, 2.2], [-0.95, 0.8, 0.4], [0.5, 1.3, 1.0], [0.9, 0.6, -2.0]].map(p => ({ point: p, value: c.crushAt(p) })) });
    }
    cases.push({ quality: list.quality, curve: list.curve ?? null, size: c.size, meshes: initial, results });
  }
  return cases;
}
