// GameSystems anim-graph extension: skeleton joint limits. Resolves the humanoid extension's anatomical profile
// (humanoid/joint_limits.js) against one body's rest geometry and clamps flat poses with it, allocation-free.
//
// A joint's local rotation q (pose.q: parent-relative, character frame at rest) is checked in two parts:
//   swing  the bone's direction d = q * T (T = rest bone direction) measured from the reference direction R as the
//          angle pair (a, b) = (toward F, toward S) of the log map around R. A cone clamps (a, b) to a per-quadrant ellipse
//          (radii flex max / extension, side + / side -); a hinge clamps them independently, so knees and elbows bend
//          one way only and barely sideways. The correction is the minimal arc from d to the clamped direction.
//   twist  swing-twist about R of q * B^-1 (B = the minimal arc T -> R, identity when R = T): measured in the cone
//          centre's frame, so the decomposition's singularity sits at -R (through the torso for a shoulder) instead of
//          at -T (an A-pose arm's would be up and across the head, where a roof grab goes). Clamped to [tMin, tMax] by a
//          rotation about T applied on the joint's own side (q * twist(T)), which is the same twist about R moved to rest.
//          Wrists (twistToParent) first hand their excess twist to the forearm's free twist range (the hand's world
//          rotation is kept), as a forearm pronates when the hand turns.
// Limits apply per quality tier mode (all / limbs / hinges / off, humanoid LIMIT_MODES): createJointLimits(skel).view(mode)
// returns a cached view with apply(pose) (the post-IK clamp pass), clamp / excess on any quaternion (the IK solvers use
// them to pick bend directions and to keep solved chains inside the limits) and decompose() for tests and debug views.
import { JOINT_COUNT, JOINT_NAMES, PARENT_INDEX } from './skeleton.js';
import { JOINT_LIMIT_PROFILE, LIMIT_MODES, limitFor, mergeLimitProfile } from '../humanoid/joint_limits.js';
import { len3, qfromTo } from './math.js';
import { handFrames } from './ik.js';

const DEG = Math.PI / 180;
export const LIMIT_KIND = Object.freeze({ none: 0, cone: 1, hinge: 2 });
const GROUP_NAMES = ['spine', 'neck', 'clavicle', 'shoulder', 'elbow', 'wrist', 'hip', 'knee', 'ankle'];
const EPS = 1e-6, TAU = Math.PI * 2;

/** Twist angle (-pi, pi] of q about the unit axis (ax, ay, az) (swing-twist decomposition, q = swing * twist). */
export function twistAngle(q, qo, ax, ay, az) {
  let a = 2 * Math.atan2(q[qo] * ax + q[qo + 1] * ay + q[qo + 2] * az, q[qo + 3]);
  if (a > Math.PI) a -= 2 * Math.PI; else if (a <= -Math.PI) a += 2 * Math.PI;
  return a;
}

/**
 * Swing-twist split of q about the unit axis: swing (o, oo) and twist (t, to) with q = swing * twist. Returns the twist angle.
 */
export function swingTwist(q, qo, axis, ao, o, oo, t, to) {
  const ax = axis[ao], ay = axis[ao + 1], az = axis[ao + 2];
  const p = q[qo] * ax + q[qo + 1] * ay + q[qo + 2] * az;
  let tx = ax * p, ty = ay * p, tz = az * p, tw = q[qo + 3];
  const l = Math.sqrt(tx * tx + ty * ty + tz * tz + tw * tw);
  if (l < 1e-9) { tx = 0; ty = 0; tz = 0; tw = 1; } else { tx /= l; ty /= l; tz /= l; tw /= l; }
  t[to] = tx; t[to + 1] = ty; t[to + 2] = tz; t[to + 3] = tw;
  // swing = q * conj(twist)
  const x = q[qo], y = q[qo + 1], z = q[qo + 2], w = q[qo + 3], bx = -tx, by = -ty, bz = -tz, bw = tw;
  o[oo] = w * bx + x * bw + y * bz - z * by;
  o[oo + 1] = w * by - x * bz + y * bw + z * bx;
  o[oo + 2] = w * bz + x * by - y * bx + z * bw;
  o[oo + 3] = w * bw - x * bx - y * by - z * bz;
  return twistAngle(q, qo, ax, ay, az);
}

const vnorm = v => { const l = len3(v[0], v[1], v[2]) || 1; return [v[0] / l, v[1] / l, v[2] / l]; };
const vdot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const vcross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const orthoTo = (v, n) => { const k = vdot(v, n); return [v[0] - k * n[0], v[1] - k * n[1], v[2] - k * n[2]]; };
function perpendicular(v, n) {
  let p = orthoTo(v, n);
  if (len3(p[0], p[1], p[2]) < 1e-4) p = orthoTo(Math.abs(n[1]) < 0.9 ? [0, 1, 0] : [0, 0, 1], n);
  return vnorm(p);
}

/**
 * Resolve the joint-limit profile for one skeleton (createSkeleton(prepareRig(heads))). opts: profile (default humanoid
 * JOINT_LIMIT_PROFILE), overrides ({ joint: partial entry | null }, merged over the profile: per-rig tweaks), scale
 * (multiplies every range, e.g. 1.15 for a loose cartoon rig).
 */
export function createJointLimits(skel, { profile = JOINT_LIMIT_PROFILE, overrides = null, scale = 1 } = {}) {
  const prof = overrides ? mergeLimitProfile(profile, overrides) : profile;
  const rig = skel.rig, J = JOINT_COUNT;
  const kind = new Uint8Array(J), group = new Int8Array(J).fill(-1), toParent = new Uint8Array(J);
  const T = new Float32Array(J * 3), R = new Float32Array(J * 3), F = new Float32Array(J * 3), Sd = new Float32Array(J * 3);
  const lim = new Float32Array(J * 6), B = new Float32Array(J * 4);
  let frames = null;
  const handDir = (side, what) => {
    frames ||= handFrames(skel);
    const f = frames[side];
    if (what === 'palm') return [-f.D[0], -f.D[1], -f.D[2]];
    // radial (thumb side): handFrames builds D = radial x F (left) / F x radial (right), so radial = F x D / D x F
    return vnorm(side === 'left' ? vcross(f.F, f.D) : vcross(f.D, f.F));
  };
  for (let j = 0; j < J; j++) {
    const name = JOINT_NAMES[j], e = limitFor(name, prof);
    if (!e || !e.type) continue;
    const side = name.startsWith('left') ? 'left' : name.startsWith('right') ? 'right' : null;
    const t = vnorm(rig.dir?.[name] || [0, 1, 0]);
    let r, f, s;
    if (e.type === 'hinge') {
      const h = vnorm(e.hinge === 'rig' || !e.hinge ? (rig.axes?.[name] || [1, 0, 0]) : e.hinge);
      r = t; f = perpendicular(vcross(h, t), r); s = vnorm(vcross(r, f));
    } else {
      r = e.ref === 'rest' || !e.ref ? t : vnorm(e.ref);
      const fd = typeof e.flexDir === 'string' ? handDir(side, e.flexDir) : e.flexDir || [0, 0, 1];
      f = perpendicular(fd, r);
      const sd = typeof e.sideDir === 'string' ? handDir(side, e.sideDir) : e.sideDir || vcross(r, f);
      s = perpendicular(orthoTo(sd, f), r);
    }
    kind[j] = e.type === 'hinge' ? LIMIT_KIND.hinge : LIMIT_KIND.cone;
    group[j] = GROUP_NAMES.indexOf(e.group);
    toParent[j] = e.twistToParent ? 1 : 0;
    T.set(t, j * 3); R.set(r, j * 3); F.set(f, j * 3); Sd.set(s, j * 3);
    qfromTo(B, j * 4, T, j * 3, R, j * 3);
    const rest = e.type === 'hinge' ? (rig.restBend?.[name] ?? 0) : 0;
    const k = j * 6, sc = scale * DEG;
    lim[k] = e.flex[0] * sc - rest; lim[k + 1] = e.flex[1] * sc - rest;
    lim[k + 2] = e.side[0] * sc; lim[k + 3] = e.side[1] * sc;
    lim[k + 4] = e.twist[0] * sc; lim[k + 5] = e.twist[1] * sc;
  }

  const sw = new Float32Array(4);           // scratch (single-threaded)
  /**
   * Check / clamp one joint rotation (arr[off..off+3], joint j). apply = false only measures. parentArr/parentOff: the
   * parent's rotation for twist hand-off (wrists). Returns the excess angle (rad: swing + twist beyond the limits).
   */
  function limitQ(arr, off, j, apply, parentArr = null, parentOff = 0, twistRef = NaN) {
    const kd = kind[j];
    if (!kd) return 0;
    const j3 = j * 3, j6 = j * 6;
    const tx = T[j3], ty = T[j3 + 1], tz = T[j3 + 2];
    // d = q * T
    let x = arr[off], y = arr[off + 1], z = arr[off + 2], w = arr[off + 3];
    let cx = y * tz - z * ty, cy = z * tx - x * tz, cz = x * ty - y * tx;
    const dx = tx + 2 * (w * cx + y * cz - z * cy), dy = ty + 2 * (w * cy + z * cx - x * cz), dz = tz + 2 * (w * cz + x * cy - y * cx);
    const fx = F[j3], fy = F[j3 + 1], fz = F[j3 + 2], sx = Sd[j3], sy = Sd[j3 + 1], sz = Sd[j3 + 2], rx = R[j3], ry = R[j3 + 1], rz = R[j3 + 2];
    const u = dx * fx + dy * fy + dz * fz, v = dx * sx + dy * sy + dz * sz, c = dx * rx + dy * ry + dz * rz;
    const rr = Math.sqrt(u * u + v * v), th = Math.atan2(rr, c);
    const a = rr > 1e-9 ? th * u / rr : 0, b = rr > 1e-9 ? th * v / rr : 0;
    let a2 = a, b2 = b;
    if (kd === LIMIT_KIND.cone) {
      const la = a >= 0 ? lim[j6 + 1] : -lim[j6], lb = b >= 0 ? lim[j6 + 3] : -lim[j6 + 2];
      const ea = a / (la > 1e-4 ? la : 1e-4), eb = b / (lb > 1e-4 ? lb : 1e-4), e = ea * ea + eb * eb;
      if (e > 1) { const k = 1 / Math.sqrt(e); a2 = a * k; b2 = b * k; }
    } else {
      a2 = a < lim[j6] ? lim[j6] : a > lim[j6 + 1] ? lim[j6 + 1] : a;
      b2 = b < lim[j6 + 2] ? lim[j6 + 2] : b > lim[j6 + 3] ? lim[j6 + 3] : b;
    }
    let excess = Math.sqrt((a2 - a) * (a2 - a) + (b2 - b) * (b2 - b));
    if (excess > EPS && apply) {
      const th2 = Math.sqrt(a2 * a2 + b2 * b2), cs = Math.cos(th2), sn = th2 > 1e-9 ? Math.sin(th2) / th2 : 1;
      const ex = rx * cs + (fx * a2 + sx * b2) * sn, ey = ry * cs + (fy * a2 + sy * b2) * sn, ez = rz * cs + (fz * a2 + sz * b2) * sn;
      // qc = minimal arc d -> e (both unit); q = qc * q
      const dd = dx * ex + dy * ey + dz * ez;
      let qx = dy * ez - dz * ey, qy = dz * ex - dx * ez, qz = dx * ey - dy * ex, qw = 1 + dd;
      if (qw < 1e-6) { // opposite: rotate pi about F (perpendicular to R, near-perpendicular to d)
        qx = fx; qy = fy; qz = fz; qw = 0;
      }
      const ql = Math.sqrt(qx * qx + qy * qy + qz * qz + qw * qw); qx /= ql; qy /= ql; qz /= ql; qw /= ql;
      const nx = qw * x + qx * w + qy * z - qz * y, ny = qw * y - qx * z + qy * w + qz * x;
      const nz = qw * z + qx * y - qy * x + qz * w, nw = qw * w - qx * x - qy * y - qz * z;
      arr[off] = nx; arr[off + 1] = ny; arr[off + 2] = nz; arr[off + 3] = nw;
      x = nx; y = ny; z = nz; w = nw;
    }
    // twist about R of q * B^-1 (applied about T)
    let tw = twistOf(arr, off, j);
    const lo = lim[j6 + 4], hi = lim[j6 + 5];
    // a twist far outside the range is ambiguous (+170 and -190 are the same rotation): with a reference (last frame's
    // unwrapped twist) take the turn nearest it, so a hand turning past the wrap stays clamped on the same side
    if (twistRef === twistRef) { tw += TAU * Math.round((twistRef - tw) / TAU); }
    const tw0 = tw;
    if ((tw < lo || tw > hi) && toParent[j] && parentArr) {
      // hand the excess to the parent (forearm) within its own twist range; the hand's world rotation is kept
      const p = PARENT_INDEX[j], p3 = p * 3, p6 = p * 6;
      if (kind[p]) {
        const e = tw < lo ? tw - lo : tw - hi;
        const ptx = T[p3], pty = T[p3 + 1], ptz = T[p3 + 2];
        const ptw = twistOf(parentArr, parentOff, p);
        let give = e > 0 ? Math.min(e, Math.max(0, lim[p6 + 5] - ptw)) : Math.max(e, Math.min(0, lim[p6 + 4] - ptw));
        if (give !== 0) {
          if (apply) {
            const hs = Math.sin(give / 2), hc = Math.cos(give / 2);
            // parent = parent * tw(T_p, give)
            mulRight(parentArr, parentOff, ptx * hs, pty * hs, ptz * hs, hc);
            // child = tw(T_p, -give) * child
            mulLeft(arr, off, -ptx * hs, -pty * hs, -ptz * hs, hc);
            const want = tw - give;
            tw = twistOf(arr, off, j);
            tw += TAU * Math.round((want - tw) / TAU);
          } else tw -= give;
        }
      }
    }
    const tw2 = tw < lo ? lo : tw > hi ? hi : tw;
    limits.lastTwist = tw0 - (tw - tw2);      // the twist actually realised (hand-off included): the next frame's reference
    if (tw2 !== tw) {
      excess += Math.abs(tw2 - tw);
      if (apply) { const h = (tw2 - tw) / 2, hs = Math.sin(h); mulRight(arr, off, tx * hs, ty * hs, tz * hs, Math.cos(h)); }
    }
    return excess;
  }

  /** (flex, side, twist) of a rotation for joint j into out[0..2] (rad; flex/side relative to the joint's reference). */
  function decompose(arr, off, j, out) {
    const j3 = j * 3, tx = T[j3], ty = T[j3 + 1], tz = T[j3 + 2];
    const x = arr[off], y = arr[off + 1], z = arr[off + 2], w = arr[off + 3];
    const cx = y * tz - z * ty, cy = z * tx - x * tz, cz = x * ty - y * tx;
    const dx = tx + 2 * (w * cx + y * cz - z * cy), dy = ty + 2 * (w * cy + z * cx - x * cz), dz = tz + 2 * (w * cz + x * cy - y * cx);
    const u = dx * F[j3] + dy * F[j3 + 1] + dz * F[j3 + 2], v = dx * Sd[j3] + dy * Sd[j3 + 1] + dz * Sd[j3 + 2], c = dx * R[j3] + dy * R[j3 + 1] + dz * R[j3 + 2];
    const rr = Math.sqrt(u * u + v * v), th = Math.atan2(rr, c);
    out[0] = rr > 1e-9 ? th * u / rr : 0; out[1] = rr > 1e-9 ? th * v / rr : 0;
    out[2] = twistOf(arr, off, j);
    return out;
  }
  /** Twist of a rotation for joint j: about R, of q * conj(B). */
  function twistOf(arr, off, j) {
    const b = j * 4, j3 = j * 3;
    const x = arr[off], y = arr[off + 1], z = arr[off + 2], w = arr[off + 3];
    const bx = -B[b], by = -B[b + 1], bz = -B[b + 2], bw = B[b + 3];
    sw[0] = w * bx + x * bw + y * bz - z * by;
    sw[1] = w * by - x * bz + y * bw + z * bx;
    sw[2] = w * bz + x * by - y * bx + z * bw;
    sw[3] = w * bw - x * bx - y * by - z * bz;
    return twistAngle(sw, 0, R[j3], R[j3 + 1], R[j3 + 2]);
  }

  const views = {};
  function view(mode = 'all') {
    if (mode === true) mode = 'all';
    if (!mode) mode = 'off';
    if (views[mode]) return views[mode];
    const groups = LIMIT_MODES[mode];
    if (!groups) throw new Error(`anim-graph limits: unknown mode ${mode}`);
    const mask = new Uint8Array(J), idx = [];
    for (let j = 0; j < J; j++) if (kind[j] && groups.includes(GROUP_NAMES[group[j]])) { mask[j] = 1; idx.push(j); }
    const list = Int16Array.from(idx);
    const v = {
      mode, mask, list, limits,
      get empty() { return list.length === 0; },
      has: j => mask[j] === 1,
      /** Excess angle (rad) of a rotation for joint j, without changing it. */
      excess: (arr, off, j, parentArr = null, parentOff = 0, twistRef = NaN) => (mask[j] ? limitQ(arr, off, j, false, parentArr, parentOff, twistRef) : 0),
      /**
       * Clamp a rotation for joint j in place (parentArr/off: the parent's rotation for a wrist's twist hand-off; twistRef:
       * last frame's realised twist, for continuity past the wrap - limits.lastTwist holds this call's realised twist).
       */
      clamp: (arr, off, j, parentArr = null, parentOff = 0, twistRef = NaN) => (mask[j] ? limitQ(arr, off, j, true, parentArr, parentOff, twistRef) : 0),
      /**
       * Clamp every limited joint of a pose (parents first). report: optional Float32Array(JOINT_COUNT) receiving each
       * joint's excess before clamping (rad). measureOnly: report without changing the pose. Returns the summed excess.
       */
      apply(pose, report = null, measureOnly = false) {
        const q = pose.q;
        let sum = 0;
        if (report) report.fill(0);
        for (let i = 0; i < list.length; i++) {
          const j = list[i], p = PARENT_INDEX[j];
          const e = limitQ(q, j * 4, j, !measureOnly, p >= 0 && mask[p] ? q : null, p * 4);
          if (report) report[j] = e;
          sum += e;
        }
        return sum;
      },
    };
    views[mode] = v;
    return v;
  }
  const limits = { kind, group, T, R, F, S: Sd, B, lim, toParent, view, decompose, limitQ, twistOf, groupNames: GROUP_NAMES, lastTwist: 0 };
  return limits;
}

/** The skeleton's default limits (created once and cached on the skeleton). */
export function limitsFor(skel) {
  if (!skel._limits) Object.defineProperty(skel, '_limits', { value: createJointLimits(skel), enumerable: false });
  return skel._limits;
}

function mulRight(a, o, bx, by, bz, bw) {        // a = a * b
  const ax = a[o], ay = a[o + 1], az = a[o + 2], aw = a[o + 3];
  a[o] = aw * bx + ax * bw + ay * bz - az * by;
  a[o + 1] = aw * by - ax * bz + ay * bw + az * bx;
  a[o + 2] = aw * bz + ax * by - ay * bx + az * bw;
  a[o + 3] = aw * bw - ax * bx - ay * by - az * bz;
}
function mulLeft(a, o, bx, by, bz, bw) {         // a = b * a
  const ax = a[o], ay = a[o + 1], az = a[o + 2], aw = a[o + 3];
  a[o] = bw * ax + bx * aw + by * az - bz * ay;
  a[o + 1] = bw * ay - bx * az + by * aw + bz * ax;
  a[o + 2] = bw * az + bx * ay - by * ax + bz * aw;
  a[o + 3] = bw * aw - bx * ax - by * ay - bz * az;
}
export { DEG as LIMIT_DEG };
