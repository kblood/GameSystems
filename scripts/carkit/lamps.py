"""Lamp units: outer lens, housing tub, internals and the runtime contract nodes. Geometry only: lane M1-E owns the
shading, so the materials here are named slots with a plausible Blender look and nothing more.

Each lamp is
  * an outer lens cut from the body surface: single sided, normals out, a 2.5 mm return flange; clear or red
    (Lamp_Lens_Clear / Lamp_Lens_Red), the reverse lamp is a clear section inside the red tail lens;
  * a housing tub (Lamp_Housing_Black): walls turned in along the lens edge plus a back offset to the tub depth;
  * internals placed in the lens's wrap-view coordinates (s, z), the same coordinates the design's GW_ graphics use,
    from the design property 'lamps' (so a new car is new data, not new code):
      head: projector modules (chrome bezel, black barrel, Lamp_Projector_Lens dome, emitter disc), a DRL light
            guide in a black channel, an amber indicator bar;
      tail: a contour light guide, brake blades on a chrome backdrop, an amber indicator blade, reverse blades
            behind the clear section, and a light guide across the boot lid.

Runtime contract (OpenCity src/vendor/extensions/vehicle/visuals.js): the emitters hang from empties named
Lamp_Head_L/R, Lamp_Tail_L/R, Lamp_Brake_L/R, Lamp_Reverse_L/R and Lamp_Indicator_FL/FR/RL/RR (plus Lamp_DRL_L/R,
not a runtime channel yet: it keeps its exported emission). visuals.js switches EVERY material under such a node, so
lenses, tubs and bezels never sit under one: they hang from the 'Lamps' group, or ride the boot pivot when their name
starts with Lamp_TailLid_ (closures.rig_closures). The boot-lid light guide hangs from its own node Lamp_TailLid_L/R,
which rides the boot pivot (visuals.js switches it with the tail channel when present), so the light bar opens with
the lid instead of floating across the opening.
"""
import math

import bmesh
import numpy as np
from mathutils import Matrix, Vector, kdtree
from mathutils.bvhtree import BVHTree

from . import base as K

LAB = {'L': -1, 'R': 1}


def mats(M, lit=('drl', 'tail')):
    """The lamp slots (names are the M1-E contract). `lit` picks the emitters that glow in the Blender renders: the
    default is a car driving in daylight (DRL and tail lamps on)."""
    def led(key, name, color, emit, strength):
        return K.material(name, color, .3, 0., emission=emit, emission_strength=strength if key in lit else 0.)
    return dict(
        lens=M['lens'], lens_red=M['lens_red'], chrome=M['reflector'],
        housing=K.material('Lamp_Housing_Black', (.020, .020, .022), .55, 0.),
        proj_lens=K.material('Lamp_Projector_Lens', (.95, .96, .97), .0, 0., transmission=1., ior=1.52),
        head=led('head', 'Lamp_LED_White', (.10, .10, .11), (1., .97, .92), 12.),
        drl=led('drl', 'Lamp_LED_DRL', (.80, .82, .85), (.90, .95, 1.), 4.),
        amber=led('amber', 'Lamp_LED_Amber', (.55, .22, .02), (1., .42, .04), 8.),
        tail=led('tail', 'Lamp_LED_Red', (.35, .03, .03), (1., .04, .02), 6.),
        brake=led('brake', 'Lamp_LED_Brake', (.30, .03, .03), (1., .02, .015), 12.),
        reverse=led('reverse', 'Lamp_LED_Reverse', (.60, .60, .62), (1., 1., 1.), 8.),
    )


# ---------------------------------------------------------------- wrap view (s, z) -> lens surface
class WrapMap:
    """Points given in wrap-view coordinates (s, z) on the shell faces of `parts` -> surface point and normal.
    Built on the +x half; side -1 mirrors."""

    def __init__(self, sh, parts):
        parts = set(parts)
        verts = [v for v in sh.bm.verts if any(f[sh.PL] in parts for f in v.link_faces)]
        verts, V = sh.attrs(verts, normals=False)
        k = V['sd'] > 0
        self.surf = sh.surf
        self.u, self.t = V['u'][k], V['t'][k]
        s, z = V['s'][k], V['z'][k]
        self.kd = kdtree.KDTree(len(s))
        for i, (a, b) in enumerate(zip(s, z)):
            self.kd.insert((float(a), float(b), 0.), i)
        self.kd.balance()
        self.worst = 0.

    def _sz(self, u, t):
        bx, by, bz = self.surf.base(u, t)
        return self.surf.D.plan.s_wrap(bx, by), bz

    def uv(self, s, z, iters=30):
        s = np.atleast_1d(np.asarray(s, float))
        z = np.atleast_1d(np.asarray(z, float))
        u = np.empty(len(s))
        t = np.empty(len(s))
        for i, (a, b) in enumerate(zip(s, z)):
            hits = self.kd.find_n((float(a), float(b), 0.), 6)
            w = np.array([1. / (d + 1e-5) for _, _, d in hits])
            idx = np.array([j for _, j, _ in hits])
            u[i] = (w * self.u[idx]).sum() / w.sum()
            t[i] = (w * self.t[idx]).sum() / w.sum()
        h = 1e-5
        for _ in range(iters):
            s0, z0 = self._sz(u, t)
            if np.max(np.hypot(s - s0, z - z0)) < 1e-9:
                break
            hu = np.where(u + h > 1, -h, h)
            ht = np.where(t + h > 1, -h, h)
            su, zu = self._sz(u + hu, t)
            st, zt = self._sz(u, t + ht)
            a11, a21 = (su - s0) / hu, (zu - z0) / hu
            a12, a22 = (st - s0) / ht, (zt - z0) / ht
            r1, r2 = s - s0, z - z0
            det = a11 * a22 - a12 * a21
            det = np.where(np.abs(det) < 1e-12, 1e-12, det)
            du = (r1 * a22 - a12 * r2) / det
            dt = (a11 * r2 - a21 * r1) / det
            u = np.clip(u + np.clip(du, -.03, .03), 0., 1.)
            t = np.clip(t + np.clip(dt, -.03, .03), 0., 1.)
        s0, z0 = self._sz(u, t)
        r = np.hypot(s - s0, z - z0)
        i = int(np.argmax(r))
        if r[i] > self.worst:
            self.worst, self.worst_at = float(r[i]), (float(s[i]), float(z[i]), float(u[i]), float(t[i]))
        return u, t

    def at(self, s, z, side=1):
        # s = 0 and s = plan length are the front and rear centre lines, folds of s(u, t) (zero Jacobian): solve
        # 1 mm short of them and pull x onto the centre plane
        s = np.atleast_1d(np.asarray(s, float))
        Ls, eps = self.surf.D.plan.length, .001
        u, t = self.uv(np.clip(s, eps, Ls - eps), z)
        one = np.ones(len(u))
        P = np.array(self.surf.point(u, t, one))
        N = np.array(self.surf.normal(u, t, one))
        near = s > Ls - eps
        P[near, 0] *= np.clip((Ls - s[near]) / eps, 0., 1.)
        near = s < eps
        P[near, 0] *= np.clip(s[near] / eps, 0., 1.)
        if side < 0:
            P[:, 0] *= -1
            N[:, 0] *= -1
        return P, N


# ---------------------------------------------------------------- small geometry helpers
def chaikin(pts, n=2):
    P = np.asarray(pts, float)
    for _ in range(n):
        Q = [P[0]]
        for a, b in zip(P[:-1], P[1:]):
            Q += [.75 * a + .25 * b, .25 * a + .75 * b]
        Q.append(P[-1])
        P = np.array(Q)
    return P


def resample(P, step):
    P = np.asarray(P, float)
    d = np.r_[0, np.cumsum(np.linalg.norm(np.diff(P, axis=0), axis=1))]
    n = max(2, int(np.ceil(d[-1] / step)) + 1)
    q = np.linspace(0, d[-1], n)
    return np.stack([np.interp(q, d, P[:, j]) for j in range(P.shape[1])], 1)


def _flip_to(o, ref):
    """Make an open sheet face `ref` (its mean normal)."""
    me = o.data
    me.update()
    n = sum((p.normal * p.area for p in me.polygons), Vector())
    if n.dot(Vector(ref)) < 0:
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bm.to_mesh(me)
        bm.free()


def strip(wm, name, pts, prof, depth, mat, side, step=.004, smooth=0, closed=False):
    """Loft a profile [(dz, dd), ...] along a wrap-view path: each profile point sits dz off the path (across it, in
    the wrap view) on the lens, pushed in by depth + dd along the lens normal. Open profiles are sheets turned to face out of the lamp."""
    P2 = resample(chaikin(pts, smooth) if smooth else pts, step)
    s, z = P2[:, 0], P2[:, 1]
    n, m = len(s), len(prof)
    T = np.gradient(P2, axis=0)
    T /= np.maximum(np.linalg.norm(T, axis=1), 1e-12)[:, None]
    ns, nz = -T[:, 1], T[:, 0]                       # in-plane normal: +z for a path running towards +s
    rings = []
    for dz, dd in prof:
        P, N = wm.at(s + ns * dz, z + nz * dz, side)
        rings.append(P - N * (depth + dd))
    verts = np.concatenate(rings)
    faces = []
    for j in range(m if closed else m - 1):
        j2 = (j + 1) % m
        for i in range(n - 1):
            faces.append((j * n + i, j * n + i + 1, j2 * n + i + 1, j2 * n + i))
    if closed:
        faces.append([j * n for j in range(m)])
        faces.append([j * n + n - 1 for j in reversed(range(m))])
    o = K.mesh_obj(name, verts, faces, mat)
    if closed:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.to_mesh(o.data)
        bm.free()
    else:
        _, Nc = wm.at(s[n // 2:n // 2 + 1], z[n // 2:n // 2 + 1], side)
        _flip_to(o, Nc[0])
    return o


def guide(wm, name, pts, r, depth, mat, side, smooth=2):
    """A round light guide (light pipe) along a wrap-view path, `depth` behind the lens."""
    P2 = resample(chaikin(pts, smooth), .005)
    P, N = wm.at(P2[:, 0], P2[:, 1], side)
    C = P - N * depth
    return K.tube(name, [tuple(c) for c in C], r, mat, None, res=1, bevel_res=2)


def blade(wm, name, s0, s1, z, h, depth, mat, side, th=.004):
    """A flat LED blade (a thin box): front face h tall, th deep."""
    prof = [(h / 2, 0.), (-h / 2, 0.), (-h / 2, th), (h / 2, th)]
    return strip(wm, name, [(s0, z), (s1, z)], prof, depth, mat, side, closed=True)


def panel(wm, name, s0, s1, z0, z1, depth, mat, side):
    """A flat sheet following the lens shape `depth` behind it (a reflector backdrop)."""
    return strip(wm, name, [(s0, (z0 + z1) / 2), (s1, (z0 + z1) / 2)], [((z1 - z0) / 2, 0.), (-(z1 - z0) / 2, 0.)],
                 depth, mat, side)


def frame(C, a):
    a = Vector(a).normalized()
    e1 = Vector((0, 0, 1)).cross(a).normalized()
    e2 = a.cross(e1)
    m = Matrix((e1, e2, a)).transposed().to_4x4()
    m.translation = Vector(C)
    return m


def _revolve(name, prof, mat, m, ref, segs=36):
    """Revolve an (r, z) profile about local z, weld the axis, face each polygon along ref(centre), then place."""
    o = K.revolve(name, prof, segs, mat, uv=False)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-7)
    bm.normal_update()
    flip = [f for f in bm.faces if f.normal.dot(ref(f.calc_center_median())) < 0]
    if flip:
        bmesh.ops.reverse_faces(bm, faces=flip)
    bm.to_mesh(o.data)
    bm.free()
    o.data.transform(m)
    o.data.update()
    return o


def projector(tag, C, a, rl, rb, P, cup=.006):
    """A projector module in a shallow chrome reflector cup; the rim of its chrome bezel is on the plane through C
    normal to the beam axis a, the cup flares `cup` wider and a little forward. Returns (static parts, emitter)."""
    m = frame(C, a)
    rim = rl + .0025
    fwd = lambda c: Vector((0, 0, 1))  # noqa: E731
    inward = lambda c: (Vector((-c.x, -c.y, 0)).normalized() + Vector((0, 0, 1.2)))  # noqa: E731
    out = lambda c: Vector((c.x, c.y, 0))  # noqa: E731
    bezel = _revolve(tag + '_Bezel', [(rb, 0.), (rb - .0010, -.0030), (rb - .0030, -.0065), (rim + .0030, -.0100),
                                      (rim + .0008, -.0125), (rim, -.0140)], P['chrome'], m, inward)
    barrel = _revolve(tag + '_Barrel', [(rim, -.0140), (rim + .0030, -.0170), (rim + .0030, -.0480), (0., -.0480)],
                      P['housing'], m, out)
    lens = _revolve(tag + '_Lens', [(0., -.0080), (rl * .5, -.0092), (rl * .85, -.0118), (rl, -.0140)],
                    P['proj_lens'], m, fwd)
    emit = _revolve(tag + '_Emit', [(0., -.0230), (rl * .92, -.0230)], P['head'], m, fwd)
    parts = [bezel, barrel, lens]
    if cup > 0:
        parts.append(_revolve(tag + '_Cup', [(rb + cup, .0040), (rb + cup * .80, .0018), (rb + cup * .45, .0004),
                                             (rb + cup * .15, -.0002), (rb, 0.)], P['chrome'], m, inward))
    return parts, emit


def seat(bvh, C0, a, rad, clr):
    """Slide C0 along a so a ring of radius rad around the axis sits clr behind the lens everywhere."""
    m = frame(C0, a)
    a = Vector(a).normalized()
    e1, e2 = m.col[0].xyz, m.col[1].xyz
    best = None
    for k in range(25):
        if k == 24:
            Q = Vector(C0)
        else:
            th = 2 * math.pi * k / 24
            Q = Vector(C0) + (e1 * math.cos(th) + e2 * math.sin(th)) * rad
        hit = bvh.ray_cast(Q + a * .3, -a, .6)
        if hit[0] is None:
            continue
        off = (hit[0] - Q).dot(a)
        best = off if best is None else min(best, off)
    return Vector(C0) + a * ((best or 0.) - clr)


def lens_bvh(o):
    me = o.data
    return BVHTree.FromPolygons([o.matrix_world @ v.co for v in me.vertices], [tuple(p.vertices) for p in me.polygons])


def tub(sh, name, parts, side, depth, mat, parent):
    """Housing tub behind a lens: walls along the lens edge (from the end of the lens return) and a back."""
    hem = .0025
    w = sh.to_object(name + '_w', parts, mat, parent, side=side, exact_normals=False,
                     flange=((hem, 0.), (depth, 0.)), flange_mat=mat)
    b = sh.to_object(name + '_b', parts, mat, parent, side=side, inset=depth + hem)
    if w is not None:
        bm = bmesh.new()
        bm.from_mesh(w.data)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index == 0], context='FACES')
        for f in bm.faces:
            f.material_index = 0
        bm.to_mesh(w.data)
        bm.free()
        w.data.materials.pop(index=1)
    return K.join([b, w], name)


def node(name, objs, parent, emit_name):
    """A runtime contract empty at the emitters' centre, holding them joined as one mesh."""
    objs = [o for o in objs if o is not None]
    if not objs:
        return None
    o = K.join(objs, emit_name)
    c = K.centroid(o)
    nd = K.empty(name, tuple(c), parent)
    K.set_parent_keep(o, nd)
    return nd


# ---------------------------------------------------------------- grille insert
def grille_slats(D, sh, part, mat, body, objs):
    """Horizontal slats across a grille opening, from the design property 'grille': {'slats': [[s1, z, h, depth],
    ...]} in the wrap view (on the front face s is about x), each running from the centre line out to s1."""
    lay = (D.props.get('grille') or {}).get('slats') or []
    if not lay or not sh.faces((part,)):
        return None
    wm = WrapMap(sh, (part,))
    out = []
    for lab, sd in LAB.items():
        for i, (s1, z, h, dep) in enumerate(lay):
            out.append(blade(wm, 'Grille_Slat_%s%d' % (lab, i), 0., s1, z, h, dep, mat, sd, th=.010))
    o = K.join(out, 'Grille_Slats')
    o.parent = body
    objs[o.name] = o
    return o


def grille_mesh(D, sh, part, M, body, objs):
    """A deep mesh insert in an opening (the main intake): horizontal gloss bars in front of vertical satin fins,
    filling the part's faces on the front face. Layout from the design property 'intake_mesh': pitch_z, pitch_s, bar
    [h, th, depth], fin [w, th, depth], margin, s_max (faces beyond s_max, the corner vents, are left out)."""
    lay = D.props.get('intake_mesh')
    if not lay or not sh.faces((part,)):
        return None
    wm = WrapMap(sh, (part,))
    verts = [v for v in sh.bm.verts if any(f[sh.PL] == part for f in v.link_faces)]
    _, V = sh.attrs(verts, normals=False)
    k = (V['sd'] > 0) & (V['s'] < lay.get('s_max', .6))
    S, Z = V['s'][k], V['z'][k]
    if not len(S):
        return None
    mg = lay.get('margin', .012)
    bh, bth, bd = lay['bar']
    fw, fth, fd = lay['fin']
    out = []
    z0, z1 = Z.min() + mg, Z.max() - mg
    nb = max(1, int((z1 - z0) / lay['pitch_z']))
    for lab, sd in LAB.items():
        for i in range(nb + 1):
            z = z0 + (z1 - z0) * i / nb
            near = np.abs(Z - z) < .006
            if not near.any():
                continue
            s1 = S[near].max() - mg
            if s1 > .02:
                out.append(strip(wm, 'Intake_Bar_%s%d' % (lab, i), [(0., z), (s1, z)],
                                 [(bh / 2, 0.), (-bh / 2, 0.), (-bh / 2, bth), (bh / 2, bth)], bd, M['gloss'], sd,
                                 step=.02, closed=True))
        sf, j = lay['pitch_s'] / 2, 0
        while sf < S.max() - mg:
            near = np.abs(S - sf) < .006
            if near.any() and Z[near].max() - Z[near].min() > 2 * mg + .01:
                za, zb = Z[near].min() + mg, Z[near].max() - mg
                out.append(strip(wm, 'Intake_Fin_%s%d' % (lab, j), [(sf, za), (sf, zb)],
                                 [(fw / 2, 0.), (-fw / 2, 0.), (-fw / 2, fth), (fw / 2, fth)], fd, M['satin'], sd,
                                 step=.02, closed=True))
                j += 1
            sf += lay['pitch_s']
    if not out:
        return None
    o = K.join(out, 'Intake_Mesh')
    o.parent = body
    objs[o.name] = o
    return o


# ---------------------------------------------------------------- the recipe
def build_lamps(D, sh, M, body, objs, parts, lit=('drl', 'tail')):
    """parts: dict of the shell part ids (HEAD, TAIL, TAIL_IN, REV). Adds the lamp objects to objs (static parts and
    the boot-lid parts by name; the contract nodes hang from body) and returns {node name: empty}."""
    P = mats(M, lit)
    lay = D.props.get('lamps') or {}
    grp = K.empty('Lamps', (0, 0, 0), body)
    nodes = {}
    HEAD, TAIL, TAIL_IN, REV = parts['HEAD'], parts['TAIL'], parts['TAIL_IN'], parts['REV']
    hl, tl = lay.get('head', {}), lay.get('tail', {})
    wm_h = WrapMap(sh, (HEAD,)) if sh.faces((HEAD,)) else None
    wm_t = WrapMap(sh, (TAIL, TAIL_IN, REV)) if sh.faces((TAIL, TAIL_IN, REV)) else None
    flange = ((.0025, 0.),)

    def keep(o):
        if o is not None:
            objs[o.name] = o
        return o

    # the boot-lid lamp: one tub across both halves, the lens split at the centre line (one cover island per side
    # for the wear system); all ride the boot pivot
    if sh.faces((TAIL_IN,)):
        for lab, sd in LAB.items():
            keep(sh.to_object('Lamp_TailLid_%s_Lens' % lab, (TAIL_IN,), P['lens_red'], grp, side=sd, flange=flange))
        keep(tub(sh, 'Lamp_TailLid_Housing', (TAIL_IN,), None, tl.get('lid_depth', .03), P['housing'], grp))
    for lab, sd in LAB.items():
        # ---- headlamp
        if wm_h is not None:
            lens = keep(sh.to_object('Lamp_Head_%s_Lens' % lab, (HEAD,), P['lens'], grp, side=sd, flange=flange))
            unit = [tub(sh, 'Lamp_Head_%s_Housing' % lab, (HEAD,), sd, hl.get('depth', .065), P['housing'], grp)]
            emit = []
            bvh = lens_bvh(lens)
            cup = hl.get('cup', 0.)
            for i, (s, z, rl, rb, yaw) in enumerate(hl.get('proj', [])):
                C0, _ = wm_h.at([s], [z], sd)
                y = math.radians(yaw)
                a = Vector((math.sin(y) * sd, -math.cos(y), 0.))
                C = seat(bvh, Vector(C0[0]), a, rb + cup + .002, hl.get('seat_clr', .005 + (.004 if cup else 0.)))
                st, em = projector('Lamp_Head_%s_P%d' % (lab, i), C, a, rl, rb, P, cup)
                unit += st
                emit.append(em)
            drl = hl.get('drl')
            drl_o = None
            if drl:
                drl_o = guide(wm_h, 'Lamp_DRL_%s_Guide' % lab, drl['pts'], drl['r'], drl['depth'], P['drl'], sd)
                ch = drl['r'] * 1.6
                unit.append(strip(wm_h, 'Lamp_Head_%s_DRLChannel' % lab, chaikin(drl['pts'], 2),
                                  [(ch, -drl['r']), (ch, drl['r'] * 1.4), (-ch, drl['r'] * 1.4), (-ch, -drl['r'])],
                                  drl['depth'], P['housing'], sd, step=.003))
            ind = hl.get('ind')
            ind_o = None
            if ind:
                h, d = ind['h'], ind['depth']
                path = chaikin(ind['pts'], 2)
                ind_o = strip(wm_h, 'Lamp_Indicator_F%s_LED' % lab, path,
                              [(h / 2, 0.), (-h / 2, 0.), (-h / 2, .004), (h / 2, .004)], d, P['amber'], sd, closed=True)
                w = h / 2 + .004
                unit.append(strip(wm_h, 'Lamp_Head_%s_IndReflector' % lab, path,
                                  [(w, -.003), (w, .006), (-w, .006), (-w, -.003)], d, P['chrome'], sd))
            for i, (s0, s1, z0, z1, dep) in enumerate(hl.get('chrome', [])):
                unit.append(panel(wm_h, 'Lamp_Head_%s_Chrome%d' % (lab, i), s0, s1, z0, z1, dep, P['chrome'], sd))
            keep(K.join(unit, 'Lamp_Head_%s_Unit' % lab))
            for nm, ob, en in (('Lamp_Head_%s' % lab, emit, 'Lamp_Head_%s_Emit' % lab),
                               ('Lamp_DRL_%s' % lab, [drl_o], 'Lamp_DRL_%s_Guide' % lab),
                               ('Lamp_Indicator_F%s' % lab, [ind_o], 'Lamp_Indicator_F%s_LED' % lab)):
                nd = node(nm, ob, body, en)
                if nd is not None:
                    nodes[nm] = nd
        # ---- taillamp (quarter part; the boot-lid lens and tub are above)
        if wm_t is not None and sh.faces((TAIL, REV)):
            keep(sh.to_object('Lamp_Tail_%s_Lens' % lab, (TAIL, REV), {TAIL: P['lens_red'], REV: P['lens']}, grp,
                              side=sd, flange=flange))
            unit = [tub(sh, 'Lamp_Tail_%s_Housing' % lab, (TAIL, REV), sd, tl.get('depth', .055), P['housing'], grp)]
            g = tl.get('guide')
            tail = []
            if g:
                tail.append(guide(wm_t, 'Lamp_Tail_%s_GuideQ' % lab, g['pts'], g['r'], g['depth'], P['tail'], sd))
                ch = g['r'] * 1.6
                unit.append(strip(wm_t, 'Lamp_Tail_%s_Channel' % lab, chaikin(g['pts'], 2),
                                  [(ch, -g['r']), (ch, g['r'] * 1.4), (-ch, g['r'] * 1.4), (-ch, -g['r'])],
                                  g['depth'], P['housing'], sd, step=.003))
            lg = tl.get('lid_guide')
            lid = None
            if lg and sh.faces((TAIL_IN,)):
                lid = guide(wm_t, 'Lamp_TailLid_%s_Guide' % lab, lg['pts'], lg['r'], lg['depth'], P['tail'], sd,
                            smooth=0)
            elif lg:
                tail.append(guide(wm_t, 'Lamp_Tail_%s_GuideLid' % lab, lg['pts'], lg['r'], lg['depth'], P['tail'],
                                  sd, smooth=0))
            bd = tl.get('blade_depth', .014)
            brake = [blade(wm_t, 'Lamp_Brake_%s_B%d' % (lab, i), s0, s1, z, h, bd, P['brake'], sd)
                     for i, (s0, s1, z, h) in enumerate(tl.get('brake', []))]
            amber = [blade(wm_t, 'Lamp_Indicator_R%s_B%d' % (lab, i), s0, s1, z, h, bd, P['amber'], sd)
                     for i, (s0, s1, z, h) in enumerate(tl.get('ind', []))]
            rev = [blade(wm_t, 'Lamp_Reverse_%s_B%d' % (lab, i), s0, s1, z, h, bd, P['reverse'], sd)
                   for i, (s0, s1, z, h) in enumerate(tl.get('rev', []))]
            for i, (s0, s1, z0, z1, dep) in enumerate(tl.get('chrome', [])):
                unit.append(panel(wm_t, 'Lamp_Tail_%s_Chrome%d' % (lab, i), s0, s1, z0, z1, dep, P['chrome'], sd))
            keep(K.join(unit, 'Lamp_Tail_%s_Unit' % lab))
            for nm, ob, en in (('Lamp_Tail_%s' % lab, tail, 'Lamp_Tail_%s_Guide' % lab),
                               ('Lamp_Brake_%s' % lab, brake, 'Lamp_Brake_%s_LED' % lab),
                               ('Lamp_Reverse_%s' % lab, rev, 'Lamp_Reverse_%s_LED' % lab),
                               ('Lamp_Indicator_R%s' % lab, amber, 'Lamp_Indicator_R%s_LED' % lab)):
                nd = node(nm, ob, body, en)
                if nd is not None:
                    nodes[nm] = nd
            # the boot-lid guide: its own channel node, kept in objs so rig_closures hangs it on the boot pivot
            nd = node('Lamp_TailLid_%s' % lab, [lid], body, 'Lamp_TailLid_%s_Guide' % lab)
            if nd is not None:
                nodes[nd.name] = nd
                objs[nd.name] = nd
    for wm, tag in ((wm_h, 'head'), (wm_t, 'tail')):
        if wm is not None:
            print('LAMPS %s wrap-map worst residual %.2e m at (s, z, u, t) %s' % (tag, wm.worst,
                                                                          getattr(wm, 'worst_at', None)))
    return nodes
