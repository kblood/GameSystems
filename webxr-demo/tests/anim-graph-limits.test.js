// anim-graph joint limits: the humanoid profile, swing-twist math, hinge direction, clamping, wrist twist hand-off,
// limit-aware IK, tiers and the ragdoll's cones against the profile. Run after `npm run sync`.
import test from 'node:test';
import assert from 'node:assert/strict';
import { skel, rig } from './anim-graph-fixture.js';
import * as AG from '../src/vendor/extensions/anim-graph/index.js';
import { JOINT_LIMIT_PROFILE, LIMIT_MODES, limitFor, mergeLimitProfile } from '../src/vendor/extensions/humanoid/index.js';
import { RAGDOLL_JOINTS } from '../src/vendor/extensions/hitreact/ragdoll.js';

const DEG = Math.PI / 180, JI = AG.JOINT_INDEX;
const L = AG.limitsFor(skel), ALL = L.view('all');
const out3 = new Float32Array(3);
const decomp = (q, j) => [...L.decompose(q, 0, j, out3)].map(x => x / DEG);
const qAxis = (axis, deg) => { const q = new Float32Array(4); const l = Math.hypot(...axis); AG.qaxis(q, 0, axis[0] / l, axis[1] / l, axis[2] / l, deg * DEG); return q; };
let seed = 7;
const rnd = () => ((seed = (seed * 16807) % 2147483647) / 2147483647);
const randQ = (maxDeg = 180) => qAxis([rnd() - 0.5, rnd() - 0.5, rnd() - 0.5], (rnd() * 2 - 1) * maxDeg);
const angleBetween = (a, ao, b, bo) => { const d = Math.abs(a[ao] * b[bo] + a[ao + 1] * b[bo + 1] + a[ao + 2] * b[bo + 2] + a[ao + 3] * b[bo + 3]); return 2 * Math.acos(Math.min(1, d)) / DEG; };

test('profile: right side mirrors the left, overrides merge, tier modes nest', () => {
  const l = limitFor('leftUpperArm'), r = limitFor('rightUpperArm');
  assert.deepEqual(r.ref, [-l.ref[0], l.ref[1], l.ref[2]]);
  assert.deepEqual(r.twist, [-l.twist[1], -l.twist[0]]);
  assert.deepEqual(r.flex, l.flex);
  assert.equal(limitFor('leftIndexProximal'), null, 'fingers are not limited');
  const m = mergeLimitProfile(JOINT_LIMIT_PROFILE, { leftLowerLeg: { flex: [0, 120] }, neck: null });
  assert.deepEqual(m.leftLowerLeg.flex, [0, 120]);
  assert.equal(m.leftLowerLeg.type, 'hinge');
  assert.equal(m.neck, null);
  for (const g of LIMIT_MODES.limbs) assert.ok(LIMIT_MODES.all.includes(g));
  for (const g of LIMIT_MODES.hinges) assert.ok(LIMIT_MODES.limbs.includes(g));
  // per-rig overrides reach the runtime
  const tight = AG.createJointLimits(skel, { overrides: { leftLowerLeg: { flex: [0, 90] } } }).view('all');
  const q = qAxis(rig.axes.leftLowerLeg, 120);
  assert.ok(tight.clamp(q, 0, JI.leftLowerLeg) > 0.4);
  assert.ok(Math.abs(L.decompose(q, 0, JI.leftLowerLeg, out3)[0] + rig.restBend.leftLowerLeg - 90 * DEG) < 1e-3);
});

test('swing-twist: q = swing * twist, the twist is about the axis, the swing has none', () => {
  const sw = new Float32Array(4), tw = new Float32Array(4), back = new Float32Array(4), axis = new Float32Array([0.3, -0.9, 0.2]);
  const l = Math.hypot(...axis); axis[0] /= l; axis[1] /= l; axis[2] /= l;
  for (let i = 0; i < 200; i++) {
    const q = randQ();
    const t = AG.swingTwist(q, 0, axis, 0, sw, 0, tw, 0);
    AG.qmul(back, 0, sw, 0, tw, 0);
    assert.ok(angleBetween(back, 0, q, 0) < 0.1, 'recomposes (deg, float32)');
    assert.ok(Math.abs(AG.twistAngle(sw, 0, axis[0], axis[1], axis[2])) < 1e-3, 'swing has no twist');
    assert.ok(Math.abs(AG.twistAngle(tw, 0, axis[0], axis[1], axis[2]) - t) < 1e-3);
  }
  const pure = qAxis([...axis], 70);
  assert.ok(Math.abs(AG.twistAngle(pure, 0, axis[0], axis[1], axis[2]) - 70 * DEG) < 1e-4);
});

test('hinges bend one way: knee and elbow flexion kept, hyperextension and sideways bend clamped', () => {
  for (const [name, maxFlex] of [['leftLowerLeg', 150], ['rightLowerLeg', 150], ['leftLowerArm', 150], ['rightLowerArm', 150]]) {
    const j = JI[name], ax = rig.axes[name], rest = rig.restBend[name] / DEG;
    const ok = qAxis(ax, 70);                              // 70 deg more flexion than the rest bend: anatomical
    assert.equal(ALL.excess(ok, 0, j), 0, `${name} flexion is in range`);
    const hyper = qAxis(ax, -(rest + 40));                 // straight + 40 deg the wrong way
    assert.ok(ALL.clamp(hyper, 0, j) > 30 * DEG, `${name} hyperextension is out of range`);
    assert.ok(Math.abs(decomp(hyper, j)[0] + rest - -5) < 0.1, `${name} clamps to 5 deg hyperextension`);
    const over = qAxis(ax, maxFlex);                       // rest + 150: past full flexion
    ALL.clamp(over, 0, j);
    assert.ok(Math.abs(decomp(over, j)[0] + rest - maxFlex) < 0.1, `${name} clamps to full flexion`);
    // a sideways (off-hinge) bend comes back to the hinge plane
    const t = rig.dir[name], k = [t[1] * ax[2] - t[2] * ax[1], t[2] * ax[0] - t[0] * ax[2], t[0] * ax[1] - t[1] * ax[0]];
    const side = qAxis(k, 40);                             // about dir x hinge: the bone leaves the hinge plane
    ALL.clamp(side, 0, j);
    const sl = limitFor(name).side;
    assert.ok(decomp(side, j)[1] <= sl[1] + 0.01 && decomp(side, j)[1] >= sl[0] - 0.01, `${name} off-hinge bend clamps to the small side range`);
  }
});

test('clamp: idempotent, inside every range, and a no-op for poses already inside', () => {
  const lims = L.lim, rep = new Float32Array(AG.JOINT_COUNT);
  for (const j of ALL.list) {
    for (let i = 0; i < 60; i++) {
      const q = randQ(170);
      ALL.clamp(q, 0, j);
      assert.ok(ALL.excess(q, 0, j) < 2e-3, `${AG.JOINT_NAMES[j]} re-measures inside after clamping`);
      const [, , t] = L.decompose(q, 0, j, out3);
      assert.ok(t >= lims[j * 6 + 4] - 1e-3 && t <= lims[j * 6 + 5] + 1e-3, `${AG.JOINT_NAMES[j]} twist in range`);
      const before = Float32Array.from(q);
      assert.ok(ALL.clamp(q, 0, j) < 2e-3);
      assert.ok(angleBetween(before, 0, q, 0) < 0.2, 'second clamp changes nothing');
    }
  }
  // the rest pose and the locomotion clips sit inside the profile: the clamp pass leaves them alone
  const pose = AG.createPose();
  assert.equal(ALL.apply(pose, rep), 0);
});

test('wrist twist beyond its range rolls the forearm and keeps the hand where it was', () => {
  const pose = AG.createPose(), fk = AG.createFK(), hand = JI.leftHand, fore = JI.leftLowerArm;
  AG.qaxis(pose.q, fore * 4, ...rig.axes.leftLowerArm, 60 * DEG);
  const T = rig.dir.leftHand;
  AG.qaxis(pose.q, hand * 4, T[0], T[1], T[2], 70 * DEG);   // 70 deg of wrist twist: anatomically the forearm's job
  AG.fk(skel, pose, fk.W, fk.P);
  const before = Float32Array.from(fk.W.subarray(hand * 4, hand * 4 + 4));
  ALL.apply(pose); const e = ALL.excessSum;
  assert.ok(e < 1 * DEG, `twist handed off, under a degree left for the wrist clamp (${(e / DEG).toFixed(2)} deg)`);
  AG.fk(skel, pose, fk.W, fk.P);
  assert.ok(angleBetween(before, 0, fk.W, hand * 4) < 6, 'hand world rotation kept (within the forearm/hand axis offset)');
  assert.ok(Math.abs(decomp(pose.q.subarray(hand * 4), hand)[2]) <= 20.01);
  assert.ok(decomp(pose.q.subarray(fore * 4), fore)[2] > 40, 'forearm pronates');
});

test('limit-aware IK: reaches inside the limits, stays continuous, and the plain solve would not', () => {
  const pose = AG.createPose(), fk = AG.createFK(), rep = new Float32Array(AG.JOINT_COUNT);
  const lik = AG.createLimitIK(ALL), target = new Float32Array(3), pole = new Float32Array(3), prev = new Float32Array(AG.JOINT_COUNT * 4);
  const sh = (AG.fk(skel, pose, fk.W, fk.P), fk.P.slice(JI.leftUpperArm * 3, JI.leftUpperArm * 3 + 3));
  let plainOut = 0, reachErr = 0, n = 0, maxStep = 0;
  // sweep the hand target around the body (front, side, across the chest, overhead) with a pole that points the elbow
  // up and forward (a bad pole: the plain solve turns the shoulder past its limits)
  for (const limited of [false, true]) {
    lik.reset();
    for (let i = 0; i <= 240; i++) {
      const a = (i / 240) * Math.PI * 2;
      target[0] = sh[0] + 0.22 * Math.cos(a) - 0.05; target[1] = sh[1] - 0.15 + 0.25 * Math.sin(a); target[2] = sh[2] + 0.3;
      pole[0] = 0.2; pole[1] = 1; pole[2] = 0.6;
      AG.identityPose(pose); AG.fk(skel, pose, fk.W, fk.P);
      AG.solveLimb(skel, pose, fk, 'leftHand', target, 0, 1, pole, 0, null, 0, 1, limited ? lik : null);
      ALL.apply(pose, rep, true); const ex = ALL.excessSum;
      if (!limited) { if (ex > 2 * DEG) plainOut++; continue; }
      assert.ok(rep[JI.leftUpperArm] < 1e-3 && rep[JI.leftLowerArm] < 1e-3, `frame ${i}: shoulder/elbow inside`);
      AG.fk(skel, pose, fk.W, fk.P);
      const h = JI.leftHand * 3;
      reachErr += Math.hypot(fk.P[h] - target[0], fk.P[h + 1] - target[1], fk.P[h + 2] - target[2]); n++;
      if (i > 0) for (const j of [JI.leftUpperArm, JI.leftLowerArm]) maxStep = Math.max(maxStep, angleBetween(prev, j * 4, pose.q, j * 4));
      prev.set(pose.q);
    }
  }
  assert.ok(plainOut > 20, `the plain solve leaves the limits on part of the sweep (${plainOut} frames)`);
  assert.ok(reachErr / n < 0.02, `limited solve still reaches (mean error ${(reachErr / n * 100).toFixed(1)} cm)`);
  assert.ok(maxStep < 25, `continuous: largest joint step ${maxStep.toFixed(1)} deg per frame`);
});

test('tiers: HIGH/MEDIUM clamp everything, LOW the limbs, MINIMAL the hinges; setLimits(false) turns it off', () => {
  assert.deepEqual(AG.TIER_NAMES.map(t => AG.ANIM_TIERS[t].limits), ['all', 'all', 'limbs', 'hinges']);
  const clipPose = AG.createPose();
  AG.qaxis(clipPose.q, JI.spine * 4, 1, 0, 0, 80 * DEG);                       // a spine folded far forward
  AG.qaxis(clipPose.q, JI.leftUpperArm * 4, 0, 0, 1, 170 * DEG);               // an arm through the body
  AG.qaxis(clipPose.q, JI.leftLowerLeg * 4, 1, 0, 0, -60 * DEG);               // a knee bent forward
  const node = AG.clipNode(AG.poseClip('bad', clipPose));
  const sm = AG.createStateMachine({ states: { s: { node } } });
  const a = AG.createAnimator({ skeleton: skel, stateMachine: sm, additive: false });
  a.reportLimits = true;
  const ex = (tier) => { a.setTier(tier); a.update(1 / 30); a.update(1 / 30);
    return { spine: ALL.excess(a.pose.q, JI.spine * 4, JI.spine), arm: ALL.excess(a.pose.q, JI.leftUpperArm * 4, JI.leftUpperArm), knee: ALL.excess(a.pose.q, JI.leftLowerLeg * 4, JI.leftLowerLeg) }; };
  for (const t of ['HIGH', 'MEDIUM']) { const e = ex(t); assert.ok(e.spine < 1e-3 && e.arm < 1e-3 && e.knee < 1e-3, t); }
  assert.ok(a.limitReport[JI.leftLowerLeg] > 0.5, 'limitReport shows the excess before clamping');
  let e = ex('LOW'); assert.ok(e.spine > 0.3 && e.arm < 1e-3 && e.knee < 1e-3, 'LOW: limbs only');
  e = ex('MINIMAL'); assert.ok(e.spine > 0.3 && e.arm > 0.3 && e.knee < 1e-3, 'MINIMAL: knees and elbows only');
  a.setTier('HIGH'); a.setLimits(false);
  e = ex('HIGH'); assert.ok(e.spine > 0.3 && e.knee > 0.3, 'off');
  assert.equal(a.limitsOn, false);
  const none = AG.createAnimator({ skeleton: skel, stateMachine: sm, limits: false });
  none.update(1 / 30); assert.equal(none.limitsOn, false);
});

test('baked vehicle actions stay inside the limits without frame-to-frame pops', () => {
  const A = AG.bakeVehicleActions(skel), pose = AG.createPose(), prev = AG.createPose(), rep = new Float32Array(AG.JOINT_COUNT);
  for (const c of Object.values(A)) {
    let worst = 0, step = 0;
    for (let f = 0; f * (1 / c.fps) <= c.duration + 1e-6; f++) {
      AG.sampleClip(c, f / c.fps, pose);
      ALL.apply(pose, rep, true); worst = Math.max(worst, ALL.excessSum);
      if (f > 0) for (const j of ALL.list) step = Math.max(step, angleBetween(prev.q, j * 4, pose.q, j * 4));
      AG.copyPose(prev, pose);
    }
    assert.ok(worst < 0.5 * DEG, `${c.name}: inside (worst ${(worst / DEG).toFixed(2)} deg)`);
    assert.ok(step < 70, `${c.name}: largest joint step ${step.toFixed(1)} deg per frame`);
  }
});

test('ragdoll joints (hitreact) are anatomically reachable: cone centres and twist inside the profile', () => {
  // the physics cones are symmetric for solver stability, so on a hinge's sideways axis they open wider than anatomy; the
  // animator's clamp pass takes that back when a character blends from the ragdoll into animation
  const twistSum = { upperChest: ['spine', 'chest', 'upperChest'], head: ['neck', 'head'] };
  for (const j of RAGDOLL_JOINTS) {
    const parts = twistSum[j.child] || [j.child];
    const range = parts.reduce((s, n) => s + Math.min(-limitFor(n).twist[0], limitFor(n).twist[1]), 0);
    assert.ok(j.twist / DEG <= range + 1e-6, `${j.child}: ragdoll twist ${(j.twist / DEG).toFixed(0)} within ${range}`);
    const e = limitFor(parts[parts.length - 1]);
    if (e.type === 'hinge') {
      // knees bend backward, elbows forward: the cone centre's bend sits inside the flexion range
      const flex = j.mid / DEG;
      assert.ok(flex >= e.flex[0] && flex <= e.flex[1], `${j.child}: cone centre ${flex} in ${e.flex}`);
      assert.equal(j.bend, j.child.includes('Leg') ? 'backward' : 'forward');
    }
  }
});
