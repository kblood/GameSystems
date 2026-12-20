// Goldens for GameSystems.Smashables from the JS kit (extensions/smashables/index.js): each street kind struck by a car at a few
// speeds and headings, with what the kit hands the physics (the loose body's velocity and spin), the car (apply, crumple) and the
// game (prop:smash's jetSeconds). Run from this folder: node generate.mjs
import { writeFileSync } from 'node:fs';
import { createSmashables } from '../../../../extensions/smashables/index.js';

const cases = [];
const kinds = ['lamp', 'hydrant', 'bin', 'bench'];
const headings = [[0, 1], [1, 0], [0.6, 0.8], [-0.8, 0.6]];
const speeds = [6, 11.5, 19, 31];
let serial = 0;
for (const kind of kinds) for (const [dx, dz] of headings) for (const speed of speeds) {
  const id = `${kind}-${serial++}`;
  const bodies = [];
  const physics = {
    addBody(shape, mass, pose, opts) { const b = { shape, mass, pose, opts }; bodies.push(b); return b; },
    remove() {}, velocity() { return { linear: [0, 0, 0], angular: [0, 0, 0] }; }, pose(b) { return b.pose; },
  };
  let smash = null;
  const kit = createSmashables({ physics, tier: 'HIGH', emit: (name, detail) => { if (name === 'prop:smash') smash = detail; } });
  kit.add([{ id, kind, x: 0, y: 0, z: 0, yaw: 0 }]);
  const paid = { apply: null, crumple: null };
  const mover = {
    id: 'car', kind: 'vehicle', owner: 'player', position: [-dx * 2.6, 0, -dz * 2.6], velocity: [dx * speed, 0, dz * speed],
    yaw: Math.atan2(dx, dz), half: [0.9, 2.2], height: 1.5, massKg: 1200,
    apply(impulse) { paid.apply = impulse; }, crumple(c) { paid.crumple = c; },
  };
  kit.update(1 / 60, [mover]);
  if (!smash) throw new Error(`${id}: no smash at ${speed} m/s`);
  const loose = bodies.find(b => b.mass > 0);
  cases.push({
    id, kind, dx, dz, speed: smash.speed, mode: smash.mode, jetSeconds: smash.jetSeconds ?? null,
    velocity: loose.opts.velocity, spin: loose.opts.spin, mass: loose.mass,
    speedLoss: paid.apply ? -(paid.apply[0] * dx + paid.apply[2] * dz) / mover.massKg : 0,
    dent: paid.crumple ? paid.crumple.deltaV : null, damage: paid.crumple ? paid.crumple.damage : null,
  });
}
const hashes = ['', 'lamp-0', 'hydrant-12', 'bin-3:jet', 'Ünïcode'].map(text => {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  return { text, hash: h >>> 0 };
});
writeFileSync(new URL('./smash.golden.json', import.meta.url), JSON.stringify({ source: 'extensions/smashables/index.js', cases, hashes }, null, 1) + '\n');
console.log(`${cases.length} cases`);
