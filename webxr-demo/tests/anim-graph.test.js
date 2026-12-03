// anim-graph extension (extensions/anim-graph): pose math, masks, clips + events, blend spaces, state machine,
// inertialization, IK, motion warping, action runner against the vehicle anchors of every shipped car, paired carjack,
// tiers and the allocation-free hot path. docs/anim_graph.md.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { skel, ASSETS, vehicleAnchors, anchorsDoc } from './anim-graph-fixture.js';
import * as AG from '../src/vendor/extensions/anim-graph/index.js';
import { makeContext, CLIPS } from '../src/vendor/extensions/avatar/clips.js';
import { loadVehicleAnchors } from '../src/vendor/extensions/vehicle/anchors.js';

const { JOINT_INDEX: JI, JOINT_COUNT } = AG;
const close = (a, b, eps, msg) => assert.ok(Math.abs(a - b) <= eps, `${msg}: ${a} vs ${b} (eps ${eps})`);
const ACTIONS = AG.bakeVehicleActions(skel);
const worldJoint = (runner, joint, out = [0, 0, 0]) => {
  const p = runner.fk.P.subarray(JI[joint] * 3, JI[joint] * 3 + 3);
  AG.qrot(out, 0, runner.quaternion, 0, p, 0);
  out[0] += runner.position[0]; out[1] += runner.position[1]; out[2] += runner.position[2];
  return out;
};
const dist = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);
const angle = (q, o) => 2 * Math.acos(Math.min(1, Math.abs(q[o + 3])));
const poseDelta = (a, b) => { let m = 0; for (let j = 0; j < JOINT_COUNT; j++) { const o = j * 4; const d = Math.abs(a.q[o] * b.q[o] + a.q[o + 1] * b.q[o + 1] + a.q[o + 2] * b.q[o + 2] + a.q[o + 3] * b.q[o + 3]); m = Math.max(m, 2 * Math.acos(Math.min(1, d))); } return m; };
const locomotion = () => {
  const ctx = makeContext(skel.rig);
  return Object.fromEntries(['idle', 'walk', 'run', 'strafe_left', 'strafe_right', 'walk_back'].map(n => [n, AG.fromAvatarClip(CLIPS[n], ctx, { skeleton: skel })]));
};

test('quaternion helpers: euler / yaw / fromTo / slerp agree', () => {
  const q = new Float32Array(4), v = new Float32Array([0, 0, 1]), o = new Float32Array(3);
  AG.qyaw(q, 0, Math.PI / 2); AG.qrot(o, 0, q, 0, v, 0);
  close(o[0], 1, 1e-6, 'yaw +90 turns +Z to +X');
  AG.qfromTo(q, 0, new Float32Array([1, 0, 0]), 0, new Float32Array([0, 1, 0]), 0);
  AG.qrot(o, 0, q, 0, new Float32Array([1, 0, 0]), 0);
  close(o[1], 1, 1e-6, 'fromTo maps x to y');
  const a = new Float32Array([0, 0, 0, 1]), b = new Float32Array(4); AG.qyaw(b, 0, 1);
  AG.qslerp(q, 0, a, 0, b, 0, 0.5);
  close(angle(q, 0), 0.5, 1e-5, 'slerp halfway');
});

test('pose blend, additive and mirror', () => {
  const a = AG.createPose(), b = AG.createPose(), out = AG.createPose();
  AG.qeuler(b.q, JI.leftUpperArm * 4, 0, 0, 1.0); b.root[1] = -0.2;
  AG.blendPose(out, a, b, 0.5, null);
  close(angle(out.q, JI.leftUpperArm * 4), 0.5, 1e-4, 'half blend');
  close(out.root[1], -0.1, 1e-6, 'root blends');
  AG.blendPose(out, a, b, 1, AG.MASKS.rightArm);
  close(angle(out.q, JI.leftUpperArm * 4), 0, 1e-6, 'right-arm mask leaves the left arm');
  AG.addPose(out, b, b, 1, null);
  close(angle(out.q, JI.leftUpperArm * 4), 2.0, 1e-4, 'additive doubles');
  AG.mirrorPose(out, b);
  close(angle(out.q, JI.rightUpperArm * 4), 1.0, 1e-4, 'mirror moves the rotation to the right arm');
  close(angle(out.q, JI.leftUpperArm * 4), 0, 1e-6, 'and clears the left');
  const back = AG.fromCanonical(AG.createPose(), AG.toCanonical(b, AG.canonicalTarget()));
  close(angle(back.q, JI.leftUpperArm * 4), 1.0, 1e-5, 'canonical round trip');
});

test('masks: upper body feathers the spine and leaves legs and root alone', () => {
  const m = AG.MASKS.upperBody;
  assert.equal(m[JI.leftLowerLeg], 0); assert.equal(m[JOINT_COUNT], 0);
  assert.equal(m[JI.leftHand], 1); assert.ok(m[JI.spine] > 0 && m[JI.spine] < m[JI.chest]);
  const u = AG.combineMasks(AG.MASKS.legs, AG.MASKS.head);
  assert.equal(u[JI.head], 1); assert.equal(u[JI.rightFoot], 1); assert.equal(u[JI.leftHand], 0);
  assert.throws(() => AG.createMask({ tail: 1 }));
});

test('baked avatar clips: sampling, foot_plant events in order, loop wrap', () => {
  const L = locomotion(), walk = L.walk, out = AG.createPose();
  assert.ok(walk.loop && walk.duration > 0 && walk.speed > 0);
  AG.sampleClip(walk, walk.duration * 0.37, out);
  assert.ok(AG.poseFinite(out));
  const names = [];
  AG.eventsBetween(walk, walk.duration * 0.9, walk.duration * 2.1, e => names.push(e.name));
  assert.ok(names.includes('foot_plant_l') && names.includes('foot_plant_r'), names.join());
  // the left/right plants alternate
  for (let i = 1; i < names.length; i++) assert.notEqual(names[i], names[i - 1]);
});

test('1D blend space keeps phase and matches speed; 2D blend space weights', () => {
  const L = locomotion();
  const n = AG.blend1D({ samples: [{ clip: L.idle, at: 0 }, { clip: L.walk, at: L.walk.speed }, { clip: L.run, at: L.run.speed }], param: 'speed', matchSpeed: true });
  const out = AG.createPose();
  n.reset(0.25); n.advance(1 / 60, { speed: (L.walk.speed + L.run.speed) / 2 }); n.evaluate(out);
  assert.ok(AG.poseFinite(out));
  assert.ok(n.phase > 0.25 && n.phase < 0.3, `phase ${n.phase}`);
  const n2 = AG.blend2D({ samples: [{ clip: L.idle, at: [0, 0] }, { clip: L.walk, at: [0, 1.4] }, { clip: L.walk_back, at: [0, -1.2] }, { clip: L.strafe_left, at: [-1.2, 0] }, { clip: L.strafe_right, at: [1.2, 0] }], params: ['vx', 'vz'] });
  n2.reset(0); n2.advance(1 / 60, { vx: 0, vz: 1.4 }); n2.evaluate(out);
  const ref = AG.createPose(); AG.sampleClip(L.walk, n2.phase * L.walk.duration, ref);
  assert.ok(poseDelta(out, ref) < 0.05, 'at a sample point the 2D space plays that sample');
});

test('state machine: conditions, triggers, exit time, sync group, events, inertialized switch is continuous', () => {
  const L = locomotion();
  const jump = AG.bakeClip({ name: 'oneshot', duration: 0.5, sample: (t, o) => { AG.identityPose(o); AG.qeuler(o.q, JI.spine * 4, t, 0, 0); return o; }, events: [{ name: 'apex', t: 0.25 }] });
  const sm = AG.createStateMachine({
    states: { idle: { node: AG.clipNode(L.idle) }, walk: { node: AG.clipNode(L.walk), sync: 'feet' }, run: { node: AG.clipNode(L.run), sync: 'feet' }, jump: { node: AG.clipNode(jump), next: 'idle' } },
    transitions: [
      { from: 'idle', to: 'walk', when: p => p.speed > 0.2, blend: 0.2 },
      { from: 'walk', to: 'run', when: p => p.speed > 2.5, blend: 0.25 },
      { from: '*', to: 'jump', trigger: 'jump', mode: 'crossfade', blend: 0.1 },
    ],
    initial: 'idle', params: { speed: 0 },
  });
  const out = AG.createPose(), prev = AG.createPose(), seen = [];
  sm.onEvent(e => seen.push(e.name));
  let maxJump = 0;
  let frame = 0;
  const step = () => { AG.copyPose(prev, out); sm.update(1 / 60, out); if (frame++ > 0) maxJump = Math.max(maxJump, poseDelta(prev, out)); };
  for (let i = 0; i < 10; i++) step();
  sm.set('speed', 1.2); step(); assert.equal(sm.current, 'walk');
  for (let i = 0; i < 20; i++) step();
  const phase = sm.node.phase; sm.set('speed', 3); step();
  assert.equal(sm.current, 'run');
  assert.ok(Math.abs(sm.node.phase - phase) < 0.05, 'sync group carries the foot phase');
  for (let i = 0; i < 20; i++) step();
  assert.ok(maxJump < 0.3, `inertialized switches stay continuous (max ${maxJump.toFixed(3)} rad/frame)`);
  sm.set('speed', 0); sm.trigger('jump'); step(); assert.equal(sm.current, 'jump');
  for (let i = 0; i < 40; i++) step();
  assert.ok(seen.includes('apex'), 'clip events delivered');
  assert.equal(sm.current, 'idle', 'one-shot returns to `next`');
});

test('inertialization: starts at the old pose and decays to the new one', () => {
  const a = AG.createPose(), b = AG.createPose(), out = AG.createPose();
  AG.qeuler(a.q, JI.leftUpperArm * 4, 0, 0, 1.2);
  const inert = AG.createInertializer();
  inert.start(a, null, b, 1 / 60, 0.3);
  AG.copyPose(out, b); inert.apply(out, 0);
  close(angle(out.q, JI.leftUpperArm * 4), 1.2, 1e-3, 'offset at t=0');
  let last = 1.2;
  for (let i = 0; i < 20; i++) { AG.copyPose(out, b); inert.apply(out, 1 / 60); const v = angle(out.q, JI.leftUpperArm * 4); assert.ok(v <= last + 1e-5); last = v; }
  AG.copyPose(out, b); inert.apply(out, 1 / 60);
  assert.ok(!inert.active && angle(out.q, JI.leftUpperArm * 4) < 1e-4, 'done after the blend time');
});

test('two-bone IK reaches a reachable target and stretches toward an unreachable one', () => {
  const pose = AG.createPose(), fkS = AG.createFK();
  AG.fk(skel, pose, fkS.W, fkS.P);
  const sh = fkS.P.subarray(JI.leftUpperArm * 3, JI.leftUpperArm * 3 + 3);
  const target = new Float32Array([sh[0] + 0.15, sh[1] - 0.1, sh[2] + 0.3]);
  AG.solveLimb(skel, pose, fkS, 'leftHand', target, 0, 1, null, 0);
  const h = fkS.P.subarray(JI.leftHand * 3, JI.leftHand * 3 + 3);
  assert.ok(dist(h, target) < 0.003, `hand ${dist(h, target)}`);
  const far = new Float32Array([sh[0] + 2, sh[1], sh[2]]);
  AG.solveLimb(skel, pose, fkS, 'leftHand', far, 0, 1, null, 0);
  assert.ok(AG.poseFinite(pose));
  close(dist(h, sh), skel.armLength, 0.02, 'arm fully extended toward the far target');
});

test('motion warp: eases from the start key into each marker, holds after', () => {
  const w = AG.createWarp(4), o = new Float32Array(4);
  w.add(0, 0.1, 0, 0, 0); w.add(1, 0.5, 0, 0, 0.2, 0.5);
  w.sample(0.25, o); close(o[0], 0.1, 1e-6, 'before the window');
  w.sample(1, o); close(o[0], 0.5, 1e-6, 'at the marker'); close(o[3], 0.2, 1e-6, 'yaw');
  w.sample(3, o); close(o[0], 0.5, 1e-6, 'held after');
});

test('vehicle anchors: data for every model, door-mounted points swing with the door, wheel grips turn', () => {
  for (const asset of ASSETS) {
    const va = vehicleAnchors(asset);
    assert.ok(va.seats.includes('driver'), asset);
    const d = va.forSeat('driver');
    assert.equal(d.side, -1); assert.equal(d.mirror, false);
    for (const n of ['handle', 'innerHandle', 'sill', 'floor', 'seat', 'roofEdge', 'approach', 'exitPoint', 'pedals']) assert.ok(d.point(n), `${asset} ${n}`);
    const closed = d.point('handle'), open = d.point('handle', { doorFraction: 1 });
    assert.ok(open[0] < closed[0] - 0.3, `${asset} handle swings outward`);
    close(dist(closed, d.data.hinge), dist(open, d.data.hinge), 1e-6, `${asset} handle stays on its hinge radius`);
    const l0 = d.wheelGrip('left', 0), l1 = d.wheelGrip('left', 0.5);
    close(dist(l0, d.point('wheel')), d.data.wheel.radius, 1e-6, `${asset} grip on the rim`);
    assert.ok(l1[1] < l0[1], `${asset} +steer (counter-clockwise) lowers the left grip`);
    if (va.seats.includes('front-passenger')) assert.equal(va.forSeat('front-passenger').mirror, true);
    const p = d.provider({ doorFraction: 0, steer: 0 }), out = [0, 0, 0];
    assert.ok(p('step', out) && p('grab', out), `${asset} step/grab fall back to sill/roof edge`);
  }
  assert.throws(() => loadVehicleAnchors({ schema: 'nope', seats: {} }));
});

test('derive_anchors --check: committed anchors match the GLB / seats / hinge data', () => {
  const script = fileURLToPath(new URL('../../extensions/vehicle/tools/derive_anchors.mjs', import.meta.url));
  execFileSync(process.execPath, [script, '--check'], { stdio: 'pipe' });
  assert.equal(anchorsDoc('aster_sedan').schema, 'gamesystems.vehicle-anchors.v1');
});

/** Play one action on one car's driver seat; returns probes. */
function playEnter(asset, { tier = 'HIGH', clip = ACTIONS.enter, start = null, dt = 1 / 60 } = {}) {
  const seat = vehicleAnchors(asset).forSeat('driver'), st = { doorFraction: 0, steer: 0 };
  const run = AG.createActionRunner(skel, { tier });
  const ap = seat.point('approach'), events = [], probe = {};
  run.start(clip, { anchors: seat.provider(st), from: start || { position: [ap[0] - 0.15, 0, ap[2] - 0.25], yaw: Math.PI / 2 + 0.25 }, onEvent: e => events.push([e.name, run.t]) });
  const at = { handle: 0.7, seat: 3.1, wheelL: 5.2, wheelR: 5.2 };
  const wp = [0, 0, 0];
  let maxRootStep = 0, lastPos = null;
  for (let i = 0; i <= Math.ceil(clip.duration / dt); i++) {
    st.doorFraction = run.curve('door');
    run.update(dt);
    if (lastPos) maxRootStep = Math.max(maxRootStep, dist(lastPos, run.position));
    lastPos = Array.from(run.position);
    for (const [name, t] of Object.entries(at)) if (Math.abs(run.t - t) <= dt / 2 + 1e-6 && !probe[name]) {
      const eff = { handle: 'rightHand', seat: 'hips', wheelL: 'leftHand', wheelR: 'rightHand' }[name];
      probe[name] = { joint: Array.from(worldJoint(run, eff, wp)), anchor: seat.point(name, st) };
    }
    assert.ok(AG.poseFinite(run.pose), `${asset} finite at ${run.t}`);
  }
  return { run, events, probe, maxRootStep, seat };
}

test('vehicle_enter on every car: events in order, hips land on the seat, hands reach handle and wheel', () => {
  const order = ['door_handle_grab', 'door_open', 'door_release', 'foot_in', 'seat_contact', 'door_close', 'door_latch', 'done'];
  for (const asset of ASSETS) {
    const { run, events, probe, maxRootStep } = playEnter(asset);
    assert.deepEqual(events.map(e => e[0]), order, asset);
    assert.ok(run.done, `${asset} done`);
    assert.ok(dist(probe.seat.joint, probe.seat.anchor) < 0.01, `${asset} hips on seat ${dist(probe.seat.joint, probe.seat.anchor)}`);
    // the wrist sits a palm short of the grip point
    for (const n of ['handle', 'wheelL', 'wheelR']) assert.ok(dist(probe[n].joint, probe[n].anchor) < 0.1, `${asset} ${n} ${dist(probe[n].joint, probe[n].anchor).toFixed(3)}`);
    assert.ok(maxRootStep < 0.06, `${asset} root never pops (max ${maxRootStep.toFixed(3)} m/frame)`);
  }
});

test('vehicle_enter from an off-angle start: the start warp absorbs the error without a pop', () => {
  const seat = vehicleAnchors('aster_sedan').forSeat('driver'), ap = seat.point('approach');
  const { probe, maxRootStep } = playEnter('aster_sedan', { start: { position: [ap[0] - 0.5, 0, ap[2] - 0.4], yaw: Math.PI / 2 - 0.5 } });
  assert.ok(dist(probe.seat.joint, probe.seat.anchor) < 0.01);
  assert.ok(maxRootStep < 0.06, `max ${maxRootStep}`);
});

test('mirrored clip serves the passenger door', () => {
  const seat = vehicleAnchors('aster_sedan').forSeat('front-passenger'), st = { doorFraction: 0, steer: 0 };
  const run = AG.createActionRunner(skel);
  const ap = seat.point('approach');
  run.start(ACTIONS.enter.mirrored, { anchors: seat.provider(st), from: { position: [ap[0] + 0.1, 0, ap[2]], yaw: -Math.PI / 2 } });
  const p = [0, 0, 0];
  while (!run.done) { st.doorFraction = run.curve('door'); run.update(1 / 30); if (Math.abs(run.t - 3.1) < 1 / 60) worldJoint(run, 'hips', p); }
  assert.ok(dist(p, seat.point('seat')) < 0.01, `hips ${p} vs ${seat.point('seat')}`);
});

test('drive idle loops on the wheel and follows the steering; exit ends standing clear of the door', () => {
  const seat = vehicleAnchors('aster_sedan').forSeat('driver'), st = { doorFraction: 0, steer: 0 };
  const run = AG.createActionRunner(skel);
  run.start(ACTIONS.driveIdle, { anchors: seat.provider(st) });
  const p = [0, 0, 0];
  for (let i = 0; i < 300; i++) { st.steer = Math.sin(i / 30) * 0.8; run.update(1 / 60); }
  assert.ok(run.active && !run.done, 'loop keeps running');
  assert.ok(dist(worldJoint(run, 'leftHand', p), seat.wheelGrip('left', st.steer)) < 0.1, 'left hand follows the steered grip');
  assert.ok(dist(worldJoint(run, 'hips', p), seat.point('seat')) < 0.01);
  const ex = AG.createActionRunner(skel), events = [];
  ex.start(ACTIONS.exit, { anchors: seat.provider(st), fromPose: run.pose, onEvent: e => events.push(e.name) });
  while (!ex.done) { st.doorFraction = ex.curve('door'); ex.update(1 / 60); }
  assert.deepEqual(events, ['door_unlatch', 'door_open', 'foot_out', 'stand', 'door_close', 'door_latch', 'done']);
  assert.ok(Math.abs(ex.position[1]) < 0.01, 'stands on the ground');
  assert.ok(ex.position[0] < seat.point('sill')[0] - 0.3, 'outside the car');
  assert.equal(ex.curve('door'), 0, 'door shut at the end');
});

test('carjack pair: attacker hands track the victim, victim is dragged out and lands on the ground', () => {
  for (const asset of ['aster_sedan', 'halden_suv']) {
    const seat = vehicleAnchors(asset).forSeat('driver'), st = { doorFraction: 0, steer: 0 };
    const A = AG.createActionRunner(skel), V = AG.createActionRunner(skel);
    const pair = AG.createPairedAction(A, V, { leaderClip: ACTIONS.jack, followerClip: ACTIONS.jacked, anchors: seat.provider(st) });
    const ap = seat.point('approach'), ev = [];
    pair.start({ leader: { from: { position: [ap[0], 0, ap[2]], yaw: Math.PI / 2 }, onEvent: e => ev.push(e.name) }, follower: { onEvent: e => ev.push('v:' + e.name) } });
    const hp = [0, 0, 0], cp = [0, 0, 0];
    let maxGap = 0, vMax = 0, last = null;
    for (let i = 0; i < 5.3 * 60; i++) {
      st.doorFraction = A.curve('door');
      pair.update(1 / 60);
      const t = A.t;
      if (t > 1.45 && t < 2.45) maxGap = Math.max(maxGap, dist(worldJoint(A, 'rightHand', hp), worldJoint(V, 'upperChest', cp)));
      const vh = worldJoint(V, 'hips', [0, 0, 0]);
      if (last) vMax = Math.max(vMax, dist(last, vh)); last = vh;
      assert.ok(AG.poseFinite(V.pose) && AG.poseFinite(A.pose));
    }
    assert.ok(maxGap < 0.3, `${asset} hand stays on the collar (max ${maxGap.toFixed(3)})`);
    assert.ok(vMax < 0.08, `${asset} victim never teleports (max ${vMax.toFixed(3)} m/frame)`);
    for (const e of ['grab', 'release', 'v:release', 'v:fall_land']) assert.ok(ev.includes(e), `${asset} ${e}`);
    const vh = worldJoint(V, 'hips', [0, 0, 0]);
    assert.ok(vh[0] < seat.point('sill')[0] - 0.4, `${asset} victim ends outside (${vh[0].toFixed(2)})`);
  }
});

test('tiers: LOW skips contact IK (baked pose + warp only), MINIMAL animators hold frames at the capped rate', () => {
  const hi = playEnter('aster_sedan', { tier: 'HIGH' }), lo = playEnter('aster_sedan', { tier: 'LOW' });
  assert.ok(dist(lo.probe.seat.joint, lo.probe.seat.anchor) < 0.01, 'LOW still lands on the seat (warp)');
  assert.ok(dist(hi.probe.handle.joint, hi.probe.handle.anchor) <= dist(lo.probe.handle.joint, lo.probe.handle.anchor) + 1e-3);
  const L = locomotion();
  const mk = tier => AG.createAnimator({ skeleton: skel, tier, stateMachine: AG.createStateMachine({ states: { idle: { node: AG.clipNode(L.idle) } } }) });
  const a = mk('MINIMAL'); a.setFar(true);
  for (let i = 0; i < 120; i++) a.update(1 / 60);
  assert.ok(a.stats.evals <= 18 && a.stats.held >= 100, `far MINIMAL evals ${a.stats.evals}`);
  const h = mk('HIGH'); for (let i = 0; i < 120; i++) h.update(1 / 60);
  assert.equal(h.stats.evals, 120);
});

test('animator: override layer, additive breathing/recoil, action hand-off back to the state machine', () => {
  const L = locomotion();
  const sm = AG.createStateMachine({ states: { idle: { node: AG.clipNode(L.idle) }, walk: { node: AG.clipNode(L.walk) } }, initial: 'idle' });
  const aim = AG.fnNode({ evaluate: out => { AG.identityPose(out); AG.qeuler(out.q, JI.rightUpperArm * 4, -1.4, 0, 0); return out; } });
  const anim = AG.createAnimator({ skeleton: skel, stateMachine: sm, layers: [{ name: 'aim', mask: AG.MASKS.rightArm, weight: 0, source: aim }] });
  for (let i = 0; i < 10; i++) anim.update(1 / 60);
  anim.setLayerWeight('aim', 1, 0.1);
  for (let i = 0; i < 20; i++) anim.update(1 / 60);
  close(angle(anim.pose.q, JI.rightUpperArm * 4), 1.4, 0.05, 'override layer owns the right arm');
  anim.additives.recoil(1);
  anim.update(1 / 60); anim.update(1 / 60);
  assert.ok(AG.poseFinite(anim.pose));
  const seat = vehicleAnchors('aster_sedan').forSeat('driver');
  anim.playAction(ACTIONS.driveIdle, { anchors: seat.provider({}), then: 'idle' });
  for (let i = 0; i < 30; i++) anim.update(1 / 60);
  assert.ok(anim.actionActive);
  const before = AG.createPose(); AG.copyPose(before, anim.pose);
  anim.stopAction({ state: 'idle', blend: 0.3 });
  anim.update(1 / 60);
  assert.ok(poseDelta(before, anim.pose) < 0.2, 'leaving an action blends instead of popping');
});
