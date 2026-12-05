// Joint-limit report for the baked vehicle actions and locomotion clips (anim-graph limits.js against the default humanoid
// profile): per joint the observed flex / side / twist range in degrees and the frames over the limits.
//   node scripts/anim-graph-limits-report.mjs [--raw] [--clip vehicle_enter]
import { skel } from '../tests/anim-graph-fixture.js';
import * as AG from '../src/vendor/extensions/anim-graph/index.js';
import { makeContext, CLIPS } from '../src/vendor/extensions/avatar/clips.js';

const raw = process.argv.includes('--raw');
const only = process.argv.includes('--clip') ? process.argv[process.argv.indexOf('--clip') + 1] : null;
const L = AG.createJointLimits(skel), V = L.view('all');
const actions = AG.bakeVehicleActions(skel, raw ? { limits: false } : {});
const ctx = makeContext(skel.rig);
const clips = [...Object.values(actions), ...['idle', 'walk', 'run'].map(n => AG.fromAvatarClip(CLIPS[n], ctx, { skeleton: skel }))];
const pose = AG.createPose(), out = new Float32Array(3), D = 180 / Math.PI, rep = new Float32Array(AG.JOINT_COUNT);
const stats = {}, prev = AG.createPose(), pops = [];
for (const c of clips) {
  if (only && c.name !== only) continue;
  let pop = { d: 0, j: '', t: 0 };
  for (let t = 0; t <= c.duration + 1e-6; t += 1 / 30) {
    AG.sampleClip(c, t, pose);
    if (t > 0) for (let j = 0; j < AG.JOINT_COUNT; j++) {
      const o = j * 4, d = 2 * Math.acos(Math.min(1, Math.abs(pose.q[o] * prev.q[o] + pose.q[o + 1] * prev.q[o + 1] + pose.q[o + 2] * prev.q[o + 2] + pose.q[o + 3] * prev.q[o + 3])));
      if (d > pop.d) pop = { d, j: AG.JOINT_NAMES[j], t };
    }
    AG.copyPose(prev, pose);
    V.apply(pose, rep, true);
    for (const j of V.list) {
      const n = AG.JOINT_NAMES[j], s = stats[n] ||= { a: [1e9, -1e9], b: [1e9, -1e9], t: [1e9, -1e9], over: 0, worst: 0, where: '' };
      L.decompose(pose.q, j * 4, j, out);
      s.a[0] = Math.min(s.a[0], out[0]); s.a[1] = Math.max(s.a[1], out[0]);
      s.b[0] = Math.min(s.b[0], out[1]); s.b[1] = Math.max(s.b[1], out[1]);
      s.t[0] = Math.min(s.t[0], out[2]); s.t[1] = Math.max(s.t[1], out[2]);
      const e = rep[j];
      if (e > 0.5 / D) { s.over++; if (e > s.worst) { s.worst = e; s.where = `${c.name}@${t.toFixed(2)}`; } }
    }
  }
  pops.push(`${c.name.padEnd(26)} largest joint step per 1/30 s: ${(pop.d * D).toFixed(1).padStart(5)} deg ${pop.j} @${pop.t.toFixed(2)}`);
}
const f = r => `${(r[0] * D).toFixed(0).padStart(5)}..${(r[1] * D).toFixed(0).padEnd(5)}`;
const lim = (j, k) => `${(L.lim[j * 6 + k] * D).toFixed(0)}..${(L.lim[j * 6 + k + 1] * D).toFixed(0)}`;
console.log('joint            flex(obs)    limit     side(obs)    limit     twist(obs)   limit     over  worst');
for (const [n, s] of Object.entries(stats)) {
  const j = AG.JOINT_INDEX[n];
  console.log(`${n.padEnd(16)} ${f(s.a)} ${lim(j, 0).padEnd(9)} ${f(s.b)} ${lim(j, 2).padEnd(9)} ${f(s.t)} ${lim(j, 4).padEnd(9)} ${String(s.over).padStart(4)}  ${(s.worst * D).toFixed(1)} ${s.where}`);
}
console.log(pops.join(String.fromCharCode(10)));
