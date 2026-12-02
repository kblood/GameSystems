import { cannon, rapier, jolt, dt } from './physics-spike-engines.mjs';

import cityBoxes from './physics-spike-city.json' with { type: 'json' };

const truck = [8, 2.5, 2.5];
const car = [4, 1.4, 1.8];
const truckMass = 30000;
const carMass = 1200;
const percentile = (samples, p) => samples.toSorted((a, b) => a - b)[Math.ceil(samples.length * p) - 1];
function hash(state) {
  const values = new Float64Array(state);
  let hash = 2166136261;
  for (const byte of new Uint8Array(values.buffer)) hash = Math.imul(hash ^ byte, 16777619);
  return (hash >>> 0).toString(16).padStart(8, '0');
}

function crashes(make, scene) {
  const world = make(0);
  try {
    const bodies = [];
    function box(size, m, x, vx = 0) {
      const body = world.box(size, m, [x, 0, 0], vx, false);
      bodies.push({ body, size, m, x, vx });
    }
    if (scene === 'incomingCar') {
      box(car, carMass, 0, 50 / 3.6);
      box(truck, truckMass, 6.5);
    } else if (scene === 'pileup') {
      for (let i = 0; i < 10; i++) box(car, carMass, i * 4.25, i ? 0 : 50 / 3.6);
    } else {
      box(truck, truckMass, 0, scene === 'truckLine' ? 30 / 3.6 : 0);
      box(car, carMass, 6.25);
      if (scene === 'truckLine') {
        box(car, carMass, 10.5);
        box(car, carMass, 14.75);
      } else {
        box([1, 10, 10], 0, 8.775);
      }
    }
    const kinetic = () => bodies.reduce((sum, { body, m }) =>
      sum + (m ? 0.5 * m * Math.hypot(...world.velocity(body)) ** 2 : 0), 0);
    const initialEnergy = kinetic();
    let maxEnergy = initialEnergy;
    let penetration = 0;
    let maxLateSpeed = 0;
    let inputWork = 0;
    const steps = scene === 'pushWall' ? 600 : 240;
    for (let i = 0; i < steps; i++) {
      if (scene === 'pushWall') {
        const impulse = 40000 * dt;
        inputWork += impulse * (world.velocity(bodies[0].body)[0] + impulse / (2 * truckMass));
        world.push(bodies[0].body, impulse);
      }
      world.step();
      maxEnergy = Math.max(maxEnergy, kinetic());
      for (let j = 1; j < bodies.length; j++) {
        const a = bodies[j - 1];
        const b = bodies[j];
        const gap = world.position(b.body)[0] - world.position(a.body)[0] - (a.size[0] + b.size[0]) / 2;
        penetration = Math.max(penetration, -gap);
      }
      if (i >= steps / 2) {
        maxLateSpeed = Math.max(maxLateSpeed, ...bodies.slice(0, 2).map(({ body }) =>
          scene === 'pushWall' ? Math.hypot(...world.velocity(body)) : Math.abs(world.velocity(body)[2])));
      }
    }
    const state = bodies.flatMap(({ body }) => [
      ...world.position(body), ...world.velocity(body), ...world.rotation(body),
    ]);
    if (!state.every(Number.isFinite)) throw new Error(scene + ' produced a non-finite body state');
    return {
      displacementM: bodies.map(({ body, x }) => world.position(body)[0] - x),
      finalVx: bodies.map(({ body }) => world.velocity(body)[0]),
      axialOverlapM: penetration,
      maxLateSpeed,
      initialEnergyJ: initialEnergy,
      maxLinearEnergyJ: maxEnergy,
      inputWorkJ: inputWork,
      hash: hash(state),
    };
  } finally {
    world.close();
  }
}

function tunneling(make, ccd) {
  const world = make(0);
  try {
    const body = world.box([0.3, 0.5, 0.5], carMass, [-0.23, 0, 0], 200 / 3.6, ccd);
    world.box([0.025, 5, 5], 0, [0, 0, 0], 0, false);
    for (let i = 0; i < 12; i++) world.step();
    const x = world.position(body)[0];
    return { finalX: x, crossed: x > 0.1625 };
  } finally {
    world.close();
  }
}

function hitch(make) {
  const world = make(0);
  try {
    const tractor = world.box([5, 2, 2.5], 12000, [0, 0, 0], 12, false);
    const trailer = world.box([7, 2, 2.5], 18000, [-6.4, 0, 0], 12, false);
    world.hitch(tractor, trailer, -2.7);
    function yaw(b) {
      const [x, y, z, w] = world.rotation(b);
      return Math.atan2(2 * (w * y + x * z), 1 - 2 * (y * y + z * z));
    }
    const anchor = (b, offset, yaw) => {
      const [x, y, z] = world.position(b);
      return [x + offset * Math.cos(yaw), y, z - offset * Math.sin(yaw)];
    };
    let maxAngle = 0;
    let maxError = 0;
    for (let i = 0; i < 360; i++) {
      if (i < 100) world.push(tractor, -90000 * dt, 95000 * dt);
      world.step();
      const a = yaw(tractor);
      const b = yaw(trailer);
      maxAngle = Math.max(maxAngle, Math.abs(Math.atan2(Math.sin(a - b), Math.cos(a - b))));
      const first = anchor(tractor, -2.7, a);
      const second = anchor(trailer, 3.7, b);
      maxError = Math.max(maxError, Math.hypot(...first.map((x, i) => x - second[i])));
    }
    return { peakAngleDeg: maxAngle * 180 / Math.PI, peakAnchorErrorM: maxError };
  } finally {
    world.close();
  }
}

function joltNativeVehicle(make) {
  const world = make(-9.81);
  try {
    const ground = world.box([200, 1, 200], 0, [0, -0.5, 0], 0, false);
    ground.SetFriction(0.9);
    const tractor = world.box([2.4, 1.4, 5], 12000, [0, 1.35, 0], 0, true);
    const trailer = world.box([2.4, 1.4, 7], 18000, [0, 1.35, -6.4], 0, true);
    const hitchPoint = [0, 1.35, -2.7];
    world.hitch(tractor, trailer, hitchPoint);
    const drive = world.wheels(tractor, [1.65, -0.9, -1.85], true);
    const tow = world.wheels(trailer, [-1.1, -2.2], false);
    let grounded = [0, 0];
    let peakSpeed = 0;
    for (let i = 0; i < 1440; i++) {
      drive.input(i < 1080 ? 1 : 0, i < 950 ? 0 : 0.6, i < 1080 ? 0 : 1);
      world.step();
      grounded = [Math.max(grounded[0], drive.grounded()), Math.max(grounded[1], tow.grounded())];
      peakSpeed = Math.max(peakSpeed, Math.hypot(...world.velocity(tractor)));
    }
    const distance = Math.hypot(world.position(tractor)[0], world.position(tractor)[2]);
    return { grounded, peakSpeed, distance };
  } finally {
    world.close();
  }
}
function scale(make, count, memory) {
  const before = memory();
  const world = make(-9.81);
  try {
    for (const { size, center } of cityBoxes) world.box(size, 0, center, 0, false);
    const cars = Array.from({ length: count }, (_, i) => {
      const row = Math.floor(i / 33);
      const slot = i % 33;
      const z = (row - 3) * 48 + (slot % 3 - 1) * 2.5;
      const x = -135 + Math.floor(slot / 3) * 7;
      return world.box(car, carMass, [x, 0.72, z], 6 + (i % 7) * 0.2, false);
    });
    const timeSteps = (count, drive) => {
      const samples = [];
      for (let i = 0; i < count; i++) {
        if (drive) for (const body of cars) world.push(body, 0.2);
        const start = performance.now();
        world.step();
        samples.push(performance.now() - start);
      }
      return { p50: percentile(samples, 0.5), p95: percentile(samples, 0.95),
        mean: samples.reduce((sum, ms) => sum + ms, 0) / samples.length };
    };
    timeSteps(120, true);
    const active = timeSteps(360, true);
    const activeCount = cars.filter(b => !world.asleep(b)).length;
    const loaded = memory();
    for (const b of cars) world.push(b, -carMass * world.velocity(b)[0]);
    timeSteps(600, false);
    const idle = timeSteps(360, false);
    return { active, activeCount, idle, idleCount: cars.filter(b => world.asleep(b)).length,
      memoryBefore: before, memoryLoaded: loaded };
  } finally {
    world.close();
  }
}

export async function run(memory = () => null) {
  const result = {};
  for (const [name, load] of [
    ['cannon', async () => cannon],
    ['rapier', async () => {
      const { default: R } = await import('@dimforge/rapier3d-compat');
      await R.init();
      return gravity => rapier(R, gravity);
    }],
    ['jolt', async () => {
      const { default: init } = await import('jolt-physics');
      const J = await init();
      return gravity => jolt(J, gravity);
    }],
  ]) {
    const start = performance.now();
    const make = await load();
    const initializeMs = performance.now() - start;
    const truckLine = crashes(make, 'truckLine');
    result[name] = {
      initializeMs, truckLine, incomingCar: crashes(make, 'incomingCar'),
      pushWall: crashes(make, 'pushWall'), hitch: hitch(make), pileup: crashes(make, 'pileup'),
      ccd: { off: tunneling(make, false), on: name === 'cannon' ? null : tunneling(make, true) },
      scale: Object.fromEntries([50, 100, 200].map(n => [n, scale(make, n, memory)])),
      nativeVehicle: name === 'jolt' ? joltNativeVehicle(make) : null,
      repeatedHash: crashes(make, 'truckLine').hash,
    };
  }
  return result;
}
