// Per-character CPU cost of the anim-graph extension per quality tier (node, no rendering, no skinning upload).
//   locomotion  animator: idle/walk/run 1D blend space in a state machine + an upper-body override layer + additive
//               breathing, speed changing every frame (a walking NPC); HIGH/MEDIUM also look-at + ground feet
//   enter       action runner playing vehicle_enter on the Aster (warp + every contact/plant/look marker), looped
//   seated      action runner on vehicle_drive_idle with the steering moving (both hands on the wheel)
//   far         the locomotion animator flagged far (re-evaluates at the tier's farRateHz)
//   --no-limits runs every animator / runner without joint limits (limits.js), for the cost of the limit pass + limit IK
// Run: node scripts/anim-graph-bench.mjs [--json] [--no-limits]   (after npm run sync)
import { readFileSync } from 'node:fs';
import { prepareRig } from '../src/vendor/extensions/avatar/rigdata.js';
import { headsFromSidecar } from '../src/vendor/extensions/humanoid/index.js';
import { makeContext, CLIPS } from '../src/vendor/extensions/avatar/clips.js';
import * as AG from '../src/vendor/extensions/anim-graph/index.js';
import { createVehicleAnchors } from '../src/vendor/extensions/vehicle/anchors.js';

const rig = prepareRig(headsFromSidecar(JSON.parse(readFileSync(new URL('../public/avatar-assets/base_body.joints.json', import.meta.url), 'utf8'))));
const skel = AG.createSkeleton(rig);
const ctx = makeContext(rig);
const L = Object.fromEntries(['idle', 'walk', 'run'].map(n => [n, AG.fromAvatarClip(CLIPS[n], ctx, { skeleton: skel })]));
const ACT = AG.bakeVehicleActions(skel);
const seat = createVehicleAnchors(JSON.parse(readFileSync(new URL('../../export/vehicles/aster_sedan.anchors.json', import.meta.url), 'utf8'))).forSeat('driver');
const DT = 1 / 60, LIMITS = !process.argv.includes('--no-limits');

function locomotionAnimator(tier, far = false) {
  const loco = AG.blend1D({ samples: [{ clip: L.idle, at: 0 }, { clip: L.walk, at: L.walk.speed }, { clip: L.run, at: L.run.speed }], param: 'speed', matchSpeed: true });
  const sm = AG.createStateMachine({ states: { move: { node: loco } }, params: { speed: 0 } });
  const aimClip = AG.poseClip('aim', (() => { const p = AG.createPose(); AG.qeuler(p.q, AG.JOINT_INDEX.rightUpperArm * 4, -1.2, 0, 0); return p; })());
  const a = AG.createAnimator({ skeleton: skel, stateMachine: sm, tier, far, limits: LIMITS, layers: [{ name: 'aim', mask: AG.MASKS.rightArm, weight: 0.6, source: AG.clipNode(aimClip) }] });
  const T = AG.tierOf(tier), look = new Float32Array([0.5, 1.6, 3]);
  if (T.look) a.lookAt(look, 1);
  if (T.groundFeet) a.setGround(0.03, -0.02, 1);
  let i = 0;
  return () => { sm.set('speed', 1.5 + Math.sin(i++ * 0.01) * 1.4); a.update(DT); };
}
function actionLoop(tier, clip, steer) {
  const st = { doorFraction: 0, steer: 0 }, prov = seat.provider(st), run = AG.createActionRunner(skel, { tier, limits: LIMITS });
  const ap = seat.point('approach'), from = { position: [ap[0], 0, ap[2]], yaw: Math.PI / 2 };
  const start = () => run.start(clip, { anchors: prov, from: clip.loop ? null : from });
  start();
  let i = 0;
  return () => {
    if (steer) st.steer = Math.sin(i++ * 0.02) * 0.7; else st.doorFraction = run.curve('door');
    run.update(DT);
    if (run.done) start();
  };
}

function bench(fn, ms = 400) {
  for (let i = 0; i < 20000; i++) fn();          // warm up past the optimizing compiler
  let n = 0;
  const t0 = performance.now();
  while (performance.now() - t0 < ms) { for (let k = 0; k < 200; k++) fn(); n += 200; }
  return ((performance.now() - t0) * 1000) / n;  // µs per update
}

const rows = [];
for (const tier of AG.TIER_NAMES) {
  rows.push({
    tier,
    locomotion: bench(locomotionAnimator(tier)),
    enter: bench(actionLoop(tier, ACT.enter, false)),
    seated: bench(actionLoop(tier, ACT.driveIdle, true)),
    far: bench(locomotionAnimator(tier, true)),
  });
}
if (process.argv.includes('--json')) console.log(JSON.stringify(rows, null, 1));
else {
  console.log(`anim-graph per-character cost, µs per 60 Hz update (node ${process.version}; excludes bone upload/skinning; joint limits ${LIMITS ? 'on' : 'off'})`);
  console.log('tier      locomotion   enter-car   seated-idle   far-locomotion');
  for (const r of rows) console.log(`${r.tier.padEnd(9)} ${r.locomotion.toFixed(1).padStart(10)} ${r.enter.toFixed(1).padStart(11)} ${r.seated.toFixed(1).padStart(13)} ${r.far.toFixed(1).padStart(16)}`);
}
