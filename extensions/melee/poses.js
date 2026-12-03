import { addPose, ANIM_TIERS, bakeKeyed, blendPose, canonicalTarget, createPose, createSkeleton, fromCanonical,
  identityPose, JOINT_INDEX, limitsFor, MASKS, qeuler, sampleClip, toCanonical } from '../anim-graph/index.js';
import { MELEE_TIERS, MOVES } from './controller.js';

const stance = {
  pelvis: [0, .89, 0],
  lh: [.25, 1.41, .32], rh: [-.27, 1.38, .25],
  lhPole: [.28, -.93, -.13], rhPole: [-.28, -.93, -.13],
  lf: [.17, .082, .19], rf: [-.19, .082, -.17],
  spine: [.09, -.12, 0], hip: [0, 0], head: [0, 0], rfPitch: 0, gripL: 1, gripR: 1,
};
const shots = {
  jab: [
    [.09, { lh: [.27, 1.37, .25], spine: [.06, -.25, -.04] }],
    [.172, { lh: [.19, 1.35, .59], spine: [.14, .29, -.07], rh: [-.23, 1.39, .31] }],
    [.24, { lh: [.16, 1.31, .48], spine: [.14, .25, -.01] }],
  ],
  cross: [
    [.13, { rh: [-.36, 1.24, .12], spine: [.03, .37, .08] }],
    [.234, { rh: [-.08, 1.31, .61], spine: [.18, -.56, .09], lh: [.22, 1.44, .25] }],
    [.31, { rh: [.07, 1.25, .48], spine: [.21, -.61, .1] }],
  ],
  hook: [
    [.18, { lh: [.55, 1.36, .12], spine: [.04, -.48, -.10] }],
    [.302, { lh: [.14, 1.41, .50], spine: [.12, .48, -.08] }],
    [.39, { lh: [-.21, 1.32, .36], spine: [.15, .76, .12] }],
  ],
  kick: [
    [.21, { rf: [-.25, .46, .22], rh: [-.4, 1.33, .02], spine: [-.22, .19, -.19] }],
    [.381, { rf: [-.19, .79, .71], rfPitch: -.9, pelvis: [0, .81, 0], spine: [-.39, -.22, -.18] }],
    [.49, { rf: [-.22, .40, .31], rfPitch: -.43, spine: [-.09, -.29, -.09] }],
  ],
  whip: [
    [.16, { rh: [-.45, 1.5, .04], spine: [.03, .45, .05], gripR: .75 }],
    [.287, { rh: [.05, 1.38, .47], spine: [.11, -.46, -.09], gripR: .75 }],
    [.37, { rh: [.24, 1.16, .36], spine: [.19, -.61, .02], gripR: .75 }],
  ],
  takedown: [
    [.21, { pelvis: [0, .57, 0], lf: [.25, .082, .36], rh: [-.41, 1.16, .1], spine: [.43, .22, -.07] }],
    [.4, { pelvis: [0, .48, 0], lf: [.25, .082, .36], rh: [-.11, .33, .48], lh: [.24, .55, .28],
      spine: [.69, -.24, .07], head: [.24, 0] }],
    [.53, { pelvis: [0, .54, 0], lf: [.24, .082, .33], rh: [-.13, .57, .41], spine: [.46, -.21, 0] }],
  ],
  dodge: [
    [.12, { pelvis: [0, .68, 0], lf: [.31, .10, .22], rf: [-.23, .082, -.21],
      spine: [.15, -.17, -.28], lh: [.25, 1.18, .29], rh: [-.24, 1.14, .26] }],
    [.23, { pelvis: [0, .75, 0], lf: [.29, .082, .24], spine: [.27, -.12, -.37] }],
  ],
};

const down = { pelvis: [0, .26, 0], spine: [.64, .25, .3], hip: [-.48, .42],
  lf: [.36, .08, .43], rf: [-.2, .08, .22], lh: [.49, .19, .36], rh: [-.26, .24, .29] };
const brace = { lh: [.30, 1.31, .36], rh: [-.31, 1.26, .28], spine: [.22, .13, -.15] };
const guard = { lh: [.19, 1.47, .32], rh: [-.17, 1.43, .31], spine: [.14, -.11, .04] };
const points = ['pelvis', 'lh', 'rh', 'lf', 'rf'];
const full = new Set(['kick', 'takedown', 'dodge', 'down', 'recover']);

/** Samples a masked layer over the host locomotion pose. Bakes each observed move once per rig. */
export function createMeleePose(rig) {
  const skeleton = createSkeleton(rig);
  const limits = limitsFor(skeleton);
  const heightScale = skeleton.hipHeight / .93;
  const clips = new Map();
  const base = createPose(), overlay = createPose(), additive = createPose(), output = canonicalTarget();
  let lastKind, lastSample = -Infinity, clock = 0, weight = 0;

  function clip(kind) {
    if (clips.has(kind)) return clips.get(kind);
    const move = MOVES[kind];
    const duration = move?.duration ?? 1;
    const motion = shots[kind] ?? {
      guard: [[0, guard], [1, guard]], stagger: [[0, brace], [1, brace]],
      down: [[0, stance], [1, down]],
      recover: [[0, down], [.52, { pelvis: [0, .51, 0], spine: [.66, .05, 0],
        lh: [.26, .59, .36], rh: [-.26, .49, .39] }], [1, stance]],
    }[kind];
    const frames = move ? [[0, stance], ...motion, [duration, stance]] : motion;
    const keys = frames.map(([t, data]) => {
      const key = { ...stance, ...data, t };
      for (const point of points) key[point] = key[point].map(value => value * heightScale);
      return key;
    });
    const baked = bakeKeyed(skeleton, { name: kind, keys, events: move?.events, mirror: kind === 'dodge', fps: 45 });
    clips.set(kind, baked);
    return baked;
  }

  return (pose, { action, blocking, staggered, reaction, collapse, offsets }, dt, tier) => {
    const kind = reaction === 'downed' ? 'down' : reaction === 'recovering' ? 'recover' :
      action?.kind ?? (blocking ? 'guard' : staggered ? 'stagger' : null);
    clock += dt;
    const flinch = tier === 'HIGH' && offsets && Object.keys(offsets).length;
    if (!kind && weight <= 0 && !flinch) return null;
    weight = kind ? Math.min(1, weight + dt * 15) : Math.max(0, weight - dt * 12);
    if (!weight && !flinch) return null;
    if (kind && (kind !== lastKind || clock - lastSample >= 1 / MELEE_TIERS[tier].poseHz - .001)) {
      const t = kind === 'down' ? collapse : kind === 'recover' ? 1 - collapse : action?.t ?? 0;
      const baked = clip(kind);
      sampleClip(action?.side < 0 && baked.mirrored ? baked.mirrored : baked, t, overlay);
      lastKind = kind;
      lastSample = clock;
    }
    fromCanonical(base, pose);
    if (weight) blendPose(base, base, overlay, weight, full.has(lastKind) ? null : MASKS.upperBody);
    if (flinch) {
      identityPose(additive);
      for (const [joint, angles] of Object.entries(offsets)) qeuler(additive.q, JOINT_INDEX[joint] * 4, ...angles);
      addPose(base, base, additive, .8, MASKS.upperBody);
    }
    limits.view(ANIM_TIERS[tier].limits).apply(base);
    return toCanonical(base, output);
  };
}
