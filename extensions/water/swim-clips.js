// Procedural swim clips in the avatar clip format (a fallback until authored clips exist): front crawl, treading water,
// an underwater glide-and-kick, climbing a ladder and hauling out over an edge. Pure, deterministic functions of time that
// return a canonical Pose:
//   Pose = { joints: { <canonicalJoint>: [x, y, z, w] }, root: [x, y, z] }   (parent-relative rest deltas,
//   character frame +X left, +Y up, +Z forward).
// Clip context: { rig, speedScale } as made by the avatar extension's makeContext (rig = humanoid restGeometry). Only the
// arm needs rig data (its rest direction, so the clip works for A-pose and T-pose rigs); everything else is rotations.
//
// Placement: the game positions the character origin so the waterline sits WATERLINE[clip] x hipHeight above it.
// `swim` lies prone with the hips just under the surface, `tread` is upright with the shoulders clear, `dive` is fully under.
//
// `climb` is a one-shot on a fixed timeline (CLIMB_PHASES): reach for the edge, press up past it, bring a knee onto it,
// stand. The game moves the body on the same timeline so the hands stay on the edge (see CLIMB_PHASES). `ladder` loops
// hand over hand while the game raises the body up a ladder.
import { mirrorPose, qAxisAngle, qMul } from '../humanoid/index.js';

const TAU = Math.PI * 2;
const DEG = Math.PI / 180;
const rx = a => qAxisAngle([1, 0, 0], a);
const ry = a => qAxisAngle([0, 1, 0], a);
const rz = a => qAxisAngle([0, 0, 1], a);
const phaseOf = (t, T) => (((t % T) + T) % T) / T;
const smooth = x => { x = Math.min(1, Math.max(0, x)); return x * x * (3 - 2 * x); };
const lerp = (a, b, s) => a + (b - a) * s;

/** Waterline height above the character origin, in hip heights, per clip. */
export const WATERLINE = Object.freeze({ swim: 1.12, tread: 1.42, dive: 3, climb: 1.3 });

/**
 * The haul-out's timeline (s), for the game to move the body in step with the clip. reach: the hands go up onto the edge
 * while the body stays in the water; press: the body rises until the shoulders are about 0.6 m over the edge (hips at it,
 * arms straight); knee: one knee comes up onto the edge and the body rises onto it; stand: the body steps forward and
 * straightens up.
 */
export const CLIMB_PHASES = Object.freeze({ reach: 0.25, press: 0.45, knee: 0.25, stand: 0.3 });
const CLIMB_DURATION = CLIMB_PHASES.reach + CLIMB_PHASES.press + CLIMB_PHASES.knee + CLIMB_PHASES.stand;

function arm(ctx, side, { swing = 0, out = 10 * DEG, bend = 15 * DEG, wrist = 0 }) {
  const rig = ctx.rig;
  const d = rig?.dir?.leftUpperArm ?? [0.67, -0.74, 0];
  const restOut = Math.atan2(d[0], -d[1]);
  const axis = rig?.axes?.leftLowerArm ?? [0, 1, 0];
  const restBend = rig?.restBend?.leftLowerArm ?? 0;
  const joints = {
    leftUpperArm: qMul(rx(swing), rz(out - restOut)),
    leftLowerArm: qAxisAngle(axis, bend - restBend),
    leftHand: rx(wrist),
  };
  return side === 'left' ? joints : mirrorPose({ joints }).joints;
}

const leg = (side, { thigh = 0, knee = 0, foot = 0, spread = 0 }) => ({
  [`${side}UpperLeg`]: qMul(rx(thigh), rz(side === 'left' ? spread : -spread)),
  [`${side}LowerLeg`]: rx(knee),
  [`${side}Foot`]: rx(foot),
});

function crawlArm(p) {
  // p: 0 hand enters overhead, 0..0.5 pull under the body to the hip, 0.5..1 recovery over the water (high elbow).
  const swing = -Math.PI + TAU * p;
  const recovery = p > 0.5 ? Math.sin((p - 0.5) * TAU) : 0;
  const pull = p < 0.5 ? Math.sin(p * TAU) : 0;
  return { swing, out: (12 + 28 * recovery) * DEG, bend: (10 + 55 * pull + 70 * recovery) * DEG, wrist: -10 * DEG * pull };
}

const swim = {
  name: 'swim', loop: true, duration: 1.4,
  timing: ctx => { const d = 1.4 / (ctx.speedScale ?? 1); return { duration: d, speed: 1.25 * (ctx.speedScale ?? 1), stride: 0, velocity: [0, 0, 1.25 * (ctx.speedScale ?? 1)] }; },
  contacts: () => ({ left: 0, right: 0 }),
  sample(t, ctx) {
    const p = phaseOf(t, swim.timing(ctx).duration);
    const roll = 32 * DEG * Math.sin(p * TAU);
    const kick = Math.sin(p * TAU * 3);
    const breathe = smooth((Math.sin(p * TAU - 0.6) - 0.55) / 0.45);   // a breath to the side once a cycle
    const hips = qMul(rx(82 * DEG), ry(roll));
    return {
      root: [0, 0, -0.42],
      joints: {
        hips,
        spine: ry(-0.25 * roll), chest: ry(-0.2 * roll), upperChest: rx(-4 * DEG),
        neck: qMul(rx(-38 * DEG), ry(-0.4 * roll)), head: qMul(rx(-14 * DEG), ry(55 * DEG * breathe)),
        ...arm(ctx, 'left', crawlArm(p)),
        ...arm(ctx, 'right', crawlArm((p + 0.5) % 1)),
        ...leg('left', { thigh: 16 * DEG * kick, knee: (14 + 14 * Math.max(0, kick)) * DEG, foot: 48 * DEG, spread: 3 * DEG }),
        ...leg('right', { thigh: -16 * DEG * kick, knee: (14 + 14 * Math.max(0, -kick)) * DEG, foot: 48 * DEG, spread: 3 * DEG }),
      },
    };
  },
};

const tread = {
  name: 'tread', loop: true, duration: 1.1,
  timing: ctx => ({ duration: 1.1 / (ctx.speedScale ?? 1), speed: 0, stride: 0, velocity: [0, 0, 0] }),
  contacts: () => ({ left: 0, right: 0 }),
  sample(t, ctx) {
    const p = phaseOf(t, tread.timing(ctx).duration);
    const s = Math.sin(p * TAU), c = Math.cos(p * TAU);
    // Arms scull forward and out just under the surface, elbows soft; legs egg-beater in opposite phase.
    return {
      root: [0, 0.02 * Math.sin(p * TAU * 2), 0],
      joints: {
        hips: rx(8 * DEG), spine: rx(4 * DEG), chest: rx(2 * DEG), upperChest: rx(0), neck: rx(-6 * DEG), head: rx(-6 * DEG),
        ...arm(ctx, 'left', { swing: -34 * DEG + 16 * DEG * s, out: 44 * DEG + 9 * DEG * c, bend: 52 * DEG, wrist: 14 * DEG * c }),
        ...arm(ctx, 'right', { swing: -34 * DEG - 16 * DEG * s, out: 44 * DEG - 9 * DEG * c, bend: 52 * DEG, wrist: -14 * DEG * c }),
        ...leg('left', { thigh: (-38 + 10 * s) * DEG, knee: (78 + 18 * c) * DEG, foot: 20 * DEG, spread: (18 + 8 * c) * DEG }),
        ...leg('right', { thigh: (-38 - 10 * s) * DEG, knee: (78 - 18 * c) * DEG, foot: 20 * DEG, spread: (18 - 8 * c) * DEG }),
      },
    };
  },
};

const dive = {
  name: 'dive', loop: true, duration: 1.8,
  timing: ctx => { const d = 1.8 / (ctx.speedScale ?? 1); return { duration: d, speed: 1.15 * (ctx.speedScale ?? 1), stride: 0, velocity: [0, 0, 1.15 * (ctx.speedScale ?? 1)] }; },
  contacts: () => ({ left: 0, right: 0 }),
  sample(t, ctx) {
    const p = phaseOf(t, dive.timing(ctx).duration);
    // Breaststroke-style pull (0..0.45), glide with arms forward (0.45..1); dolphin kick through the glide.
    const pull = p < 0.45 ? Math.sin((p / 0.45) * Math.PI) : 0;
    const sweep = p < 0.45 ? p / 0.45 : 0;
    const kick = Math.sin(p * TAU * 2);
    const armPose = { swing: -Math.PI + 0.15 + sweep * 2.2 * (1 - smooth((sweep - 0.7) / 0.3)), out: (8 + 70 * pull) * DEG, bend: (8 + 60 * pull) * DEG };
    return {
      root: [0, 0, -0.42],
      joints: {
        hips: rx((86 + 4 * kick) * DEG), spine: rx(-3 * DEG * kick), chest: rx(-2 * DEG * kick), upperChest: rx(0),
        neck: rx(-22 * DEG), head: rx(-10 * DEG),
        ...arm(ctx, 'left', armPose), ...arm(ctx, 'right', armPose),
        ...leg('left', { thigh: 14 * DEG * kick, knee: (18 + 16 * Math.max(0, kick)) * DEG, foot: 55 * DEG }),
        ...leg('right', { thigh: 14 * DEG * kick, knee: (18 + 16 * Math.max(0, kick)) * DEG, foot: 55 * DEG }),
      },
    };
  },
};

// Hauling out over a wall, a ladder's top or a pool edge, on CLIMB_PHASES: the hands go up onto the edge in front, the body
// presses up past them (elbows bend as the chest comes level with the edge, then lock out), a knee comes up onto the edge
// with the other leg trailing, and the body stands. A one-shot: it holds its last frame, and the game ends the climb.
const climb = {
  name: 'climb', loop: false, duration: CLIMB_DURATION,
  timing: () => ({ duration: CLIMB_DURATION, speed: 0, stride: 0, velocity: [0, 0, 0] }),
  contacts: () => ({ left: 0, right: 0 }),
  sample(t, ctx) {
    const { reach, press, knee } = CLIMB_PHASES;
    const t1 = reach, t2 = t1 + press, t3 = t2 + knee;
    const r = smooth(t / t1), s = smooth((t - t1) / press), k = smooth((t - t2) / knee), u = smooth((t - t3) / CLIMB_PHASES.stand);
    // arms: forward and up onto the edge, then the body rises past the planted hands until the arms point down
    const swing = t < t1 ? lerp(-50, -112, r) : t < t2 ? lerp(-112, -16, s) : t < t3 ? lerp(-16, 6, k) : lerp(6, -4, u);
    const bend = t < t1 ? lerp(34, 24, r) : t < t2 ? lerp(24, 6, s) + 70 * Math.sin(Math.PI * s) : t < t3 ? lerp(6, 4, k) : lerp(4, 14, u);
    const wrist = t < t1 ? lerp(0, -24, r) : t < t3 ? lerp(-24, -58, Math.min(1, s)) : lerp(-58, 0, u);
    const armPose = { swing: swing * DEG, out: lerp(16, 9, u) * DEG, bend: bend * DEG, wrist: wrist * DEG };
    // the torso leans over the edge as the body comes up, then straightens
    const lean = t < t1 ? lerp(6, 10, r) : t < t2 ? lerp(10, 32, s) : t < t3 ? lerp(32, 38, k) : lerp(38, 5, u);
    // legs: a gentle kick in the water, then the left knee up onto the edge with the right trailing, then standing
    const kick = t < t2 ? Math.sin(t * TAU * 1.6) * (1 - s) : 0;
    const lThigh = t < t2 ? -20 + 10 * kick : t < t3 ? lerp(-20, -100, k) : lerp(-100, -6, u);
    const lKnee = t < t2 ? 42 + 8 * kick : t < t3 ? lerp(42, 116, k) : lerp(116, 8, u);
    const rThigh = t < t2 ? 6 - 10 * kick : t < t3 ? lerp(6, 22, k) : lerp(22, 2, u);
    const rKnee = t < t2 ? 26 - 6 * kick : t < t3 ? lerp(26, 32, k) : lerp(32, 6, u);
    const forward = t < t1 ? lerp(0.04, 0.16, r) : t < t3 ? 0.16 + 0.08 * Math.min(1, s) : lerp(0.24, 0, u);
    return {
      root: [0, 0, forward],
      joints: {
        hips: rx(lean * DEG), spine: rx(lerp(6, 12, Math.min(1, s)) * (1 - u) * DEG), chest: rx(4 * DEG), upperChest: rx(2 * DEG),
        neck: rx(lerp(-16, -4, u) * DEG), head: rx(lerp(-10, -4, u) * DEG),
        ...arm(ctx, 'left', armPose), ...arm(ctx, 'right', armPose),
        ...leg('left', { thigh: lThigh * DEG, knee: lKnee * DEG, foot: 20 * DEG, spread: 5 * DEG }),
        ...leg('right', { thigh: rThigh * DEG, knee: rKnee * DEG, foot: lerp(36, 8, u) * DEG, spread: 4 * DEG }),
      },
    };
  },
};

// Climbing a ladder, facing it: hand over hand with the opposite foot (left hand and right knee up together), elbows in.
const ladder = {
  name: 'ladder', loop: true, duration: 1.1,
  timing: ctx => ({ duration: 1.1 / (ctx.speedScale ?? 1), speed: 0, stride: 0, velocity: [0, 0, 0] }),
  contacts: () => ({ left: 0, right: 0 }),
  sample(t, ctx) {
    const p = phaseOf(t, ladder.timing(ctx).duration);
    const s = Math.sin(p * TAU);
    return {
      root: [0, 0.03 * Math.cos(p * TAU * 2), 0.04],
      joints: {
        hips: rx(4 * DEG), spine: rx(3 * DEG), chest: rx(2 * DEG), upperChest: rx(0), neck: rx(-12 * DEG), head: rx(-8 * DEG),
        ...arm(ctx, 'left', { swing: (-138 - 22 * s) * DEG, out: 14 * DEG, bend: (58 - 30 * s) * DEG, wrist: -18 * DEG }),
        ...arm(ctx, 'right', { swing: (-138 + 22 * s) * DEG, out: 14 * DEG, bend: (58 + 30 * s) * DEG, wrist: -18 * DEG }),
        ...leg('left', { thigh: (-48 + 26 * s) * DEG, knee: (82 - 26 * s) * DEG, foot: 12 * DEG, spread: 4 * DEG }),
        ...leg('right', { thigh: (-48 - 26 * s) * DEG, knee: (82 + 26 * s) * DEG, foot: 12 * DEG, spread: 4 * DEG }),
      },
    };
  },
};

export const SWIM_CLIPS = Object.freeze({ swim, tread, dive, climb, ladder });
