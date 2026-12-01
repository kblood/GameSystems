import { cpus } from 'node:os';
import { createVehicleSystem } from '../../extensions/vehicle/index.js';
import { createVehicleDynamicsSystem, VEHICLE_DYNAMICS_TIERS } from '../../extensions/vehicle-dynamics/index.js';
import { createCannonPhysics } from '../src/vendor/extensions/adapters/physics-cannon.js';

const carCount = 12, fps = 60, measuredFrames = 360, warmupFrames = 120, runs = 5;

function run(tier) {
  const vehicle = createVehicleSystem(), physics = createCannonPhysics();
  physics.addBody({ type: 'box', size: [400, 0.2, 3000] }, 0, { position: [0, -0.1, 0] }, { group: 1, contacts: false });
  let rays = 0;
  const raycast = physics.raycast;
  physics.raycast = (...args) => { rays++; return raycast(...args); };
  const drive = createVehicleDynamicsSystem({ vehicle, physics });
  for (let i = 0; i < carCount; i++) {
    const id = `car-${i}`;
    vehicle.add(id, { position: [(i % 4) * 5, 0, Math.floor(i / 4) * 12] });
    drive.add(id, { tier, terrainMask: 1 });
    vehicle.start(id);
    vehicle.setControls(id, { throttle: 0.58, handbrake: false });
  }
  for (let i = 0; i < warmupFrames; i++) drive.step(1 / fps);
  rays = 0;
  const start = performance.now();
  for (let i = 0; i < measuredFrames; i++) drive.step(1 / fps);
  const msPerFrame = (performance.now() - start) / measuredFrames;
  drive.dispose();
  vehicle.dispose();
  return { msPerFrame, raysPerCarFrame: rays / measuredFrames / carCount };
}

const result = VEHICLE_DYNAMICS_TIERS.toReversed().map(tier => {
  const samples = Array.from({ length: runs }, () => run(tier)).sort((a, b) => a.msPerFrame - b.msPerFrame);
  const { msPerFrame, raysPerCarFrame } = samples[Math.floor(runs / 2)];
  return { tier, raysPerCarFrame, msPerFrame: +msPerFrame.toFixed(3),
    msPerCarFrame: +(msPerFrame / carCount).toFixed(4) };
});
console.log(JSON.stringify({ node: process.version, cpu: cpus()[0]?.model, carCount, fps, measuredFrames, warmupFrames, runs, result }, null, 2));
