"""Lamp units: outer lens, housing tub, internals and the runtime contract nodes. Geometry only: lane M1-E owns the
shading, so the materials here are named slots with a plausible Blender look and nothing more.

Each lamp is
  * an outer lens cut from the body surface: single sided, normals out, a 2.5 mm return flange; clear or red
    (Lamp_Lens_Clear / Lamp_Lens_Red), the reverse lamp is a clear section inside the red tail lens;
  * a housing tub (Lamp_Housing_Black): walls turned in along the lens edge plus a back offset to the tub depth;
  * internals placed in the lens's wrap-view coordinates (s, z), the same coordinates the design's GW_ graphics use,
    from the design property 'lamps' (so a new car is new data, not new code):
      head: round projector modules ('proj': chrome bezel, black barrel, Lamp_Projector_Lens dome, emitter disc),
            optionally recessed in stepped bezel tunnels ('tunnel') through a black inner bezel mask ('mask'), and / or
            rectangular LED modules ('mod': black bezel, chrome reflector cavity, flat lens, emitter), a DRL light
            guide in a black channel, an amber indicator bar;
      tail: a contour light guide, brake blades (each optionally at its own depth in a chrome trough) on chrome or
            dark ('dark', smoked) backdrops, an amber indicator blade, reverse blades behind the clear section, and
            a light guide across the boot lid.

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


class SheetMap:
    """(s, z) -> point on a smooth sheet fitted through an opening on the nose or tail face, where s is about x.
    A WrapMap cannot invert (s, z) on the seam row that crosses such an opening (the surface folds there, the
    Newton solve lands on either side of it, and a bar laid along the seam zigzags). The sheet is the opening's
    own skin refitted as y = c0 + c1 x^2 + c2 z + c3 z^2: the plan bow and the face rake, without the fold.
    Normals are the fixed outward direction (0, -1, 0) for the nose, (0, 1, 0) for the tail."""

    def __init__(self, sh, parts, s_max=None, out=(0., -1., 0.)):
        parts = set(parts)
        verts = [v for v in sh.bm.verts if any(f[sh.PL] in parts for f in v.link_faces)]
        _, V = sh.attrs(verts, normals=False)
        co = np.stack([V['X'], V['Y'], V['Z']], 1)
        k = V['sd'] > 0
        if s_max is not None:
            k &= V['s'] < s_max
        co = co[k]
        A = np.stack([np.ones(len(co)), co[:, 0] ** 2, co[:, 2], co[:, 2] ** 2], 1)
        self.c = np.linalg.lstsq(A, co[:, 1], rcond=None)[0]
        self.out = np.asarray(out, float)

    def at(self, s, z, side=1):
        s = np.atleast_1d(np.asarray(s, float))
        z = np.atleast_1d(np.asarray(z, float))
        c = self.c
        y = c[0] + c[1] * s * s + c[2] * z + c[3] * z * z
        P = np.stack([s * side, y, z], 1)
        return P, np.broadcast_to(self.out, P.shape).copy()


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


def strip(wm, name, pts, prof, depth, mat, side, step=.004, smooth=0, closed=False, ndir=None):
    """Loft a profile [(dz, dd), ...] along a wrap-view path: each profile point sits dz off the path (across it, in
    the wrap view) on the lens, pushed in by depth + dd along the lens normal (or along -ndir, a fixed outward
    direction, where the normals fold: across the nose seam). Open profiles are sheets turned to face out of the
    lamp."""
    P2 = resample(chaikin(pts, smooth) if smooth else pts, step)
    s, z = P2[:, 0], P2[:, 1]
    n, m = len(s), len(prof)
    T = np.gradient(P2, axis=0)
    T /= np.maximum(np.linalg.norm(T, axis=1), 1e-12)[:, None]
    ns, nz = -T[:, 1], T[:, 0]                       # in-plane normal: +z for a path running towards +s
    rings = []
    for dz, dd in prof:
        P, N = wm.at(s + ns * dz, z + nz * dz, side)
        if ndir is not None:
            N = np.broadcast_to(np.asarray(ndir, float), P.shape)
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


def panel(wm, name, s0, s1, z0, z1, depth, mat, side, cove=0.):
    """A sheet following the lens shape `depth` behind it (a reflector backdrop or a bezel mask the modules pass
    through), dished `cove` deeper along its middle, so it does not read as a flat plate."""
    h = (z1 - z0) / 2
    prof = [(h, 0.), (h * .5, cove * .75), (0., cove), (-h * .5, cove * .75), (-h, 0.)] if cove else [(h, 0.), (-h, 0.)]
    return strip(wm, name, [(s0, (z0 + z1) / 2), (s1, (z0 + z1) / 2)], prof, depth, mat, side, step=.003)


def frame(C, a, N=None):
    """Local frame at C, z along the axis a. With N (the lens normal there) the local x and y axes are sheared along a
    into the plane normal to N: a ring drawn in the local xy plane then lies parallel to the lens (a bezel face that
    follows the lens rake while the beam stays near level) and still looks round seen along the axis."""
    a = Vector(a).normalized()
    e1 = Vector((0, 0, 1)).cross(a).normalized()
    e2 = a.cross(e1)
    if N is not None:
        N = Vector(N).normalized()
        k = a.dot(N)
        if k > .2:
            e1 = e1 - a * (e1.dot(N) / k)
            e2 = e2 - a * (e2.dot(N) / k)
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


def projector(tag, C, a, rl, rb, P, cup=.006, N=None, emit_at_lens=False):
    """A projector module in a shallow chrome reflector cup; the rim of its chrome bezel is on the plane through C
    normal to the beam axis a (sheared parallel to the lens when N is given, see frame), the cup flares `cup` wider
    and a little forward. Returns (static parts, emitter). The emitter is a disc at the back of the barrel, or with
    emit_at_lens a shell 1.5 mm behind the lens filling its whole aperture: lit, the lens reads as one bright disc
    from wide angles (the barrel disc sits 9 mm further back and a recessing tunnel hides it off axis)."""
    m = frame(C, a, N)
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
    if emit_at_lens:
        emit = _revolve(tag + '_Emit', [(0., -.0095), (rl * .5, -.0107), (rl * .85, -.0133), (rl * .97, -.0152)],
                        P['head'], m, fwd)
    else:
        emit = _revolve(tag + '_Emit', [(0., -.0230), (rl * .92, -.0230)], P['head'], m, fwd)
    parts = [bezel, barrel, lens]
    if cup > 0:
        parts.append(_revolve(tag + '_Cup', [(rb + cup, .0040), (rb + cup * .80, .0018), (rb + cup * .45, .0004),
                                             (rb + cup * .15, -.0002), (rb, 0.)], P['chrome'], m, inward))
    return parts, emit


def tunnel(tag, C, a, r0, steps, lip, P, N=None):
    """A stepped bezel round a recessed projector: from the projector bezel (radius r0 on the plane through C) forward
    through black walls and chrome outward steps [(wall length, step width), ...] to a flat chrome lip `lip` wide.
    Returns (parts, distance from C forward to the lip plane, lip inner radius)."""
    m = frame(C, a, N)
    inward = lambda c: Vector((-c.x, -c.y, 0))  # noqa: E731
    fwd = lambda c: Vector((0, 0, 1))  # noqa: E731
    parts, r, z = [], r0, 0.
    for i, (dz, dr) in enumerate(steps):
        parts.append(_revolve('%s_Wall%d' % (tag, i), [(r, z), (r + .0005, z + dz)], P['housing'], m, inward))
        r, z = r + .0005, z + dz
        parts.append(_revolve('%s_Step%d' % (tag, i), [(r, z), (r + dr * .5, z + .0003), (r + dr, z + .0008)],
                              P['chrome'], m, fwd))
        r, z = r + dr, z + .0008
    parts.append(_revolve(tag + '_Lip', [(r, z), (r + lip * .5, z + .0003), (r + lip, z + .0004)], P['chrome'], m,
                          fwd))
    return parts, z, r


def hole(C, a, R):
    """A round hole for cut_mask: the points within R of the axis line through C along a, near C."""
    C, a = Vector(C), Vector(a).normalized()

    def f(p):
        d = p - C
        h = d.dot(a)
        return d - a * h, R, abs(h) < .05
    return f


def slot(pts, R):
    """A slot for cut_mask: the points within R of a polyline (round ends)."""
    P = [Vector(q) for q in pts]

    def f(p):
        best = None
        for q0, q1 in zip(P[:-1], P[1:]):
            e = q1 - q0
            t = max(0., min(1., (p - q0).dot(e) / max(e.length_squared, 1e-12)))
            v = p - (q0 + e * t)
            if best is None or v.length < best.length:
                best = v
        return best, R, True
    return f


def cut_mask(o, feats, sub=3, reach=.02):
    """Cut holes and slots (hole(), slot()) in a sheet such as an inner bezel mask, in world space. Faces near a
    feature are subdivided `sub` cuts, those with their centre inside go, and each rim vert is slid onto the nearest
    feature's edge (radius R off its axis or path): a clean edge for a bezel lip or trough lip to cover."""
    if not feats:
        return o
    bm = bmesh.new()
    bm.from_mesh(o.data)
    mw = o.matrix_world
    inv = mw.inverted()

    def probe(co):
        best = None
        for f in feats:
            v, R, ok = f(mw @ co)
            if ok and (best is None or v.length - R < best[0].length - best[1]):
                best = (v, R)
        return best

    near = []
    for e in bm.edges:
        pr = [probe(v.co) for v in e.verts]
        if all(q is not None and q[0].length < q[1] + reach for q in pr):
            near.append(e)
    if near and sub:
        bmesh.ops.subdivide_edges(bm, edges=near, cuts=sub, use_grid_fill=True)
    dead = []
    for f in bm.faces:
        q = probe(f.calc_center_median())
        if q is not None and q[0].length < q[1]:
            dead.append(f)
    if dead:
        bmesh.ops.delete(bm, geom=dead, context='FACES')
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context='VERTS')
    rot = inv.to_3x3()
    for v in bm.verts:
        if not v.is_boundary:
            continue
        q = probe(v.co)
        if q is None:
            continue
        L = q[0].length
        if 1e-6 < L < q[1] + reach * .3:
            v.co += rot @ (q[0] * (q[1] / L - 1.))
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return o


def trough(wm, name, s0, s1, z, h, depth, mat, side, w=.004, th=.004):
    """A chrome reflector trough round a blade (h tall, its face `depth` behind the lens): flanks opening `w` wider
    each side, from just ahead of the blade face to a floor behind its back."""
    prof = [(h / 2 + w, -.002), (h / 2 + .0008, th + .002), (-h / 2 - .0008, th + .002), (-h / 2 - w, -.002)]
    return strip(wm, name, [(s0, z), (s1, z)], prof, depth, mat, side)


def _rrect(hw, hh, r, n=4):
    """A rounded rectangle (half width, half height, corner radius) as a closed loop of 4 (n + 1) points."""
    r = min(r, .8 * hw, .8 * hh)
    pts = []
    for cx, cy, a0 in ((hw - r, hh - r, 0.), (r - hw, hh - r, 90.), (r - hw, r - hh, 180.), (hw - r, r - hh, 270.)):
        for k in range(n + 1):
            a = math.radians(a0 + 90. * k / n)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def _loft(name, rings, mat, m, ref, cap=False):
    """Loft rounded-rectangle rings [(hw, hh, r, z), ...] about local z (optionally capping the last one), face each
    polygon along ref(centre), then place by m."""
    loops = [[(x, y, z) for x, y in _rrect(hw, hh, r)] for hw, hh, r, z in rings]
    n = len(loops[0])
    faces = [(j * n + i, j * n + (i + 1) % n, (j + 1) * n + (i + 1) % n, (j + 1) * n + i)
             for j in range(len(loops) - 1) for i in range(n)]
    if cap:
        faces.append(tuple((len(loops) - 1) * n + i for i in range(n)))
    o = K.mesh_obj(name, [v for L in loops for v in L], faces, mat)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.normal_update()
    flip = [f for f in bm.faces if f.normal.dot(ref(f.calc_center_median())) < 0]
    if flip:
        bmesh.ops.reverse_faces(bm, faces=flip)
    bm.to_mesh(o.data)
    bm.free()
    o.data.transform(m)
    o.data.update()
    return o


def module(tag, C, a, hw, hh, P, depth=.045):
    """A rectangular LED headlamp module (hw x hh half size): a black bezel whose front is on the plane through C normal
    to the beam axis a, a chrome reflector cavity narrowing to the emitter, a flat Lamp_Projector_Lens over it and a
    black box behind. Returns (static parts, emitter)."""
    m = frame(C, a)
    r = .35 * min(hw, hh)
    fwd = lambda c: Vector((0, 0, 1))  # noqa: E731
    inward = lambda c: (Vector((-c.x / max(hw, 1e-6), -c.y / max(hh, 1e-6), 0)).normalized()  # noqa: E731
                        + Vector((0, 0, 1.2)))
    out = lambda c: Vector((c.x / max(hw, 1e-6), c.y / max(hh, 1e-6), 0))  # noqa: E731
    b = .005
    bezel = _loft(tag + '_Bezel', [(hw + b, hh + b, r + b, 0.), (hw + .001, hh + .001, r + .001, -.0015),
                                   (hw, hh, r, -.0040)], P['housing'], m, fwd)
    refl = _loft(tag + '_Reflector', [(hw, hh, r, -.0040), (hw * .86, hh * .80, r * .8, -.0140),
                                      (hw * .74, hh * .64, r * .6, -.0240)], P['chrome'], m, inward)
    box = _loft(tag + '_Box', [(hw + b, hh + b, r + b, 0.), (hw + b, hh + b, r + b, -depth)], P['housing'], m, out,
                cap=True)
    lens = _loft(tag + '_Lens', [(hw * .97, hh * .95, r, -.0075)], P['proj_lens'], m, fwd, cap=True)
    emit = _loft(tag + '_Emit', [(hw * .70, hh * .60, r * .5, -.0235)], P['head'], m, fwd, cap=True)
    return [bezel, refl, box, lens], emit


def bowl(tag, C, a, hw, hh, P, depth=.035, N=None):
    """A reflector bowl (a high beam): a chrome cavity from a rounded-rectangle rim hw x hh (on the plane through C
    normal to the axis a, sheared parallel to the lens with N, see frame) narrowing `depth` back to a small floor,
    with a chrome bulb shield standing in its middle. Static parts only (the high beam is off)."""
    m = frame(C, a, N)
    r = .45 * min(hw, hh)
    inward = lambda c: (Vector((-c.x / hw, -c.y / hh, 0)).normalized() + Vector((0, 0, 1.2)))  # noqa: E731
    cav = _loft(tag + '_Bowl', [(hw, hh, r, 0.), (hw * .94, hh * .90, r * .92, -depth * .25),
                                (hw * .78, hh * .70, r * .75, -depth * .55), (hw * .52, hh * .45, r * .50, -depth * .82),
                                (hw * .25, hh * .22, r * .24, -depth)], P['chrome'], m, inward, cap=True)
    zc = -depth * .5
    shield = _revolve(tag + '_Shield', [(0., -depth * .28), (.005, -depth * .30), (.008, -depth * .36),
                                        (.009, -depth * .46), (.004, -depth * .62), (0., -depth * .64)],
                      P['chrome'], m, lambda c: Vector((c.x, c.y, c.z - zc)), segs=24)
    return [cav, shield]


def rhole(C, a, hw, hh, r):
    """A rounded-rectangle hole for cut_mask (hw x hh, corner radius r) in the plane normal to a through C: matches
    the rim of a bowl() seen along its axis (the lens shear only moves points along a)."""
    m = frame(C, a)
    M3, inv = m.to_3x3(), m.inverted()

    def f(p):
        q = inv @ Vector(p)
        cx = max(-(hw - r), min(hw - r, q.x))
        cy = max(-(hh - r), min(hh - r, q.y))
        return M3 @ Vector((q.x - cx, q.y - cy, 0.)), r, abs(q.z) < .05
    return f


def seat(bvh, C0, a, rad, clr, N=None):
    """Slide C0 along a so a ring of radius rad around the axis (in the sheared plane of frame(C0, a, N)) sits clr
    behind the lens everywhere."""
    m = frame(C0, a, N)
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


def thin(o, edge=.02):
    """Collapse a hidden sheet copied from a lens (a tub back, an inner bezel mask) down to triangles about `edge`
    across. The lens takes a fine grid for its highlights (lens_grid); its black copies behind it took the grid too,
    three times over (back, mask, and the mask's hole subdivision on top), and the head lamp units alone came to
    86k triangles."""
    if o is None:
        return o
    me = o.data
    t = sum(len(p.vertices) - 2 for p in me.polygons)
    area = sum(p.area for p in me.polygons)
    ratio = max(200., area / (edge * edge * .433)) / max(t, 1)
    if ratio < .9:
        d = o.modifiers.new('thin', 'DECIMATE')
        d.ratio = ratio
        K.apply_mods(o)
    return o


def tub(sh, name, parts, side, depth, mat, parent):
    """Housing tub behind a lens: walls along the lens edge (from the end of the lens return) and a back."""
    hem = .0025
    w = sh.to_object(name + '_w', parts, mat, parent, side=side, exact_normals=False,
                     flange=((hem, 0.), (depth, 0.)), flange_mat=mat)
    b = thin(sh.to_object(name + '_b', parts, mat, parent, side=side, inset=depth + hem))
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


def crown_lens(o, sh, parts, G, crown, ramp=.04, fit_r=.012, smooth_r=.025):
    """Bulge a lens cut from the body surface out by `crown` (metres, along its normals), rising from nothing at its
    outline G (the lamp's wrap-view graphic) over `ramp` inside it, so the lens stands proud of the paint like a
    moulded cover instead of lying flush in it like a decal. Lens vertices are matched to the shell vertices they
    were cut from (the return flange, on the outline, does not move). Each moved vertex goes out along its exact
    normal, and its new normal is the exact one tilted by the crown's slope there (n - grad d): the face normals of
    the cut mesh, slivers and all, drew the lens highlights as jagged strokes and crumpled foil. grad d is the
    smoothstep's exact derivative times the gradient of the outline's distance field, fitted over the lens vertices
    within fit_r in the tangent plane. The distance is near-linear there, so the fit is accurate even over slivers;
    fitted over the displacement itself (curved across the ramp), the curvature came back as normal noise in the
    edge bands (wavy zebra along the top and bottom of the head lamp and at the lid bar's end)."""
    if not crown or o is None or G is None:
        return
    verts = [v for v in sh.bm.verts if any(f[sh.PL] in parts for f in v.link_faces)]
    if not verts:
        return
    _, V = sh.attrs(verts, normals=False)
    F = G.sdf(V)
    XYZ = list(zip(V['X'], V['Y'], V['Z']))
    kd = kdtree.KDTree(len(verts))
    for i, q in enumerate(XYZ):
        kd.insert(q, i)
    kd.balance()
    # where the lens is narrower than two ramps (the lid bar, a lamp's tip) the ramps from the two edges met in a
    # ridge along the middle, wandering with the outline's sampling: a torn highlight along the bar. There the ramp
    # is the local half-width (the deepest point within a ramp, averaged over half a ramp), so the crown tops out
    # flat in the middle, and the crown scales with it (the same edge slope as on the wide lens)
    hw = np.array([max(-F[j] for _, j, _ in kd.find_range(q, ramp)) for q in XYZ])
    r = np.clip(np.array([np.mean([hw[j] for _, j, _ in kd.find_range(q, .5 * ramp)]) for q in XYZ]),
                1e-4, ramp)
    u = np.clip(-F / r, 0., 1.)
    w = u * u * (3 - 2 * u) * r / ramp
    dw = np.where((u > 0) & (u < 1), -6 * u * (1 - u) / ramp, 0.)      # dw / d sdf (r / ramp * the smoothstep's)
    me = o.data
    nv = len(me.vertices)
    old = [Vector(n.vector) for n in me.corner_normals]
    mw = o.matrix_world
    P = np.array([v.co[:] for v in me.vertices])
    disp = np.zeros(nv)
    sdf = np.zeros(nv)
    slope = np.zeros(nv)
    matched = np.zeros(nv, bool)
    hit = [None] * nv
    for v in me.vertices:
        _, i, dist = kd.find(mw @ v.co)
        if i is not None and dist < 1e-5:
            matched[v.index] = True
            hit[v.index] = i
    # the lens face's own surface: the return flange's faces (any vertex not on the shell) are left out of the
    # vertex normals, and the outline (the vertices the flange hangs on) does not move. Half the outline came back
    # inside G, rose with the face and took the flange's sideways normal into its average: along a lens edge cut
    # diagonally across the shell grid that drew a row of saw teeth in the studio light's reflection
    face_ok = np.array([all(matched[j] for j in p.vertices) for p in me.polygons], bool)
    rim = np.zeros(nv, bool)
    N = np.zeros((nv, 3))
    for p in me.polygons:
        for li in p.loop_indices:
            vi = me.loops[li].vertex_index
            if face_ok[p.index]:
                N[vi] += old[li]
            else:
                rim[vi] = True
    for lp in me.loops:
        if not N[lp.vertex_index].any():
            N[lp.vertex_index] += old[lp.index]
    N /= np.maximum(np.linalg.norm(N, axis=1), 1e-12)[:, None]
    for vi in np.nonzero(matched & ~rim)[0]:
        i = hit[vi]
        disp[vi] = crown * w[i]
        sdf[vi] = F[i]
        slope[vi] = crown * dw[i]
    for vi in np.nonzero(matched & rim)[0]:
        sdf[vi] = F[hit[vi]]
    # the fit takes every matched vertex within 1.2 cm: the wrap coordinate s is piecewise linear round the tail
    # corners (a kink every plan sample), and over the two rings alone the distance's gradient jumped at each kink
    # (waves along the outer end of the lid bar)
    kl = kdtree.KDTree(int(matched.sum()))
    for j in np.nonzero(matched)[0]:
        kl.insert(P[j], int(j))
    kl.balance()
    newn = {}
    for i in np.nonzero(disp > 0)[0]:
        n = N[i]
        if slope[i] == 0.:
            newn[i] = n
            continue
        ring = {j for _, j, _ in kl.find_range(P[i], fit_r)}
        ring.discard(i)
        if len(ring) < 2:
            newn[i] = n
            continue
        t1 = np.cross(n, (1., 0., 0.) if abs(n[0]) < .9 else (0., 1., 0.))
        t1 /= np.linalg.norm(t1)
        t2 = np.cross(n, t1)
        R = list(ring)
        D = P[R] - P[i]
        A = np.stack([D @ t1, D @ t2], 1)
        g = np.linalg.lstsq(A, sdf[R] - sdf[i], rcond=None)[0] * slope[i]
        m = n - g[0] * t1 - g[1] * t2
        newn[i] = m / np.linalg.norm(m)
    # the tilt (new normal less the exact one) is a smooth field, but each vertex fits it from its own ring: where
    # the cut mesh is irregular (the red / clear part boundary across the lens adds slivers and clustered vertices)
    # the fits scatter by a degree or two, and the studio light's reflection broke up into a torn patch along the
    # lower half of a wide tail lens. A Gaussian average of the tilt over the lens vertices within smooth_r (sigma
    # smooth_r / 2; the outline counts as no tilt) takes the scatter out and leaves the ramp's shape
    if smooth_r and newn:
        ids = np.array(sorted(newn))
        src = np.array(sorted(set(newn) | set(np.nonzero(matched)[0].tolist())))
        tilt = np.array([newn[i] - N[i] if i in newn else np.zeros(3) for i in src])
        kt = kdtree.KDTree(len(src))
        for k, i in enumerate(src):
            kt.insert(P[i], k)
        kt.balance()
        s2 = 2 * (smooth_r / 2) ** 2
        for i in ids:
            ks = [k for _, k, _ in kt.find_range(P[i], smooth_r)]
            d2 = np.sum((P[src[ks]] - P[i]) ** 2, 1)
            wt = np.exp(-d2 / s2)
            t = (tilt[ks] * wt[:, None]).sum(0) / wt.sum()
            t -= N[i] * (t @ N[i])
            m = N[i] + t
            newn[int(i)] = m / np.linalg.norm(m)
    for i in np.nonzero(disp > 0)[0]:
        me.vertices[i].co = Vector(P[i] + N[i] * disp[i])
    me.update()
    me.normals_split_custom_set([tuple(newn[lp.vertex_index]) if lp.vertex_index in newn else tuple(old[lp.index])
                                 for lp in me.loops])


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


def grille_mesh(D, sh, part, M, body, objs, key='intake_mesh', tag='Intake'):
    """A deep mesh insert in an opening on the nose face: horizontal gloss bars in front of vertical satin fins,
    filling the part's faces. Layout from the design property `key`: pitch_z, pitch_s, bar [h, th, depth], fin
    [w, th, depth], margin, s_max (faces beyond s_max, round the corner, are left out); bar_mat / fin_mat name the
    finish ('gloss', 'satin', 'chrome'; default gloss bars, satin fins), and a missing bar or fin leaves that family
    out (vertical vanes only, or horizontal blades only). The bars sit on a smooth sheet through the opening
    (SheetMap), set straight back: the opening may span the nose seam."""
    lay = D.props.get(key)
    if not lay or not sh.faces((part,)):
        return None
    wm = SheetMap(sh, (part,), lay.get('s_max', .6))
    verts = [v for v in sh.bm.verts if any(f[sh.PL] == part for f in v.link_faces)]
    _, V = sh.attrs(verts, normals=False)
    k = (V['sd'] > 0) & (V['s'] < lay.get('s_max', .6))
    S, Z = V['s'][k], V['z'][k]
    if not len(S):
        return None
    mg = lay.get('margin', .012)
    fwd = (0., -1., 0.)
    if lay.get('pattern') == 'diamond':
        out = _diamond(wm, S, Z, lay, mg, M, tag, fwd, D.graphics.get(lay.get('graphic', '')))
        if not out:
            return None
        o = K.join(out, '%s_Mesh' % tag)
        o.parent = body
        objs[o.name] = o
        return o
    bar_m, fin_m = M[lay.get('bar_mat', 'gloss')], M[lay.get('fin_mat', 'satin')]
    out = []
    z0, z1, s_end = Z.min() + mg, Z.max() - mg, S.max() - mg
    G = D.graphics.get(lay.get('graphic', ''))
    if G is not None:
        (_, gz0), (gs1, gz1) = G.bbox()
        z0, z1, s_end = gz0 + mg, gz1 - mg, min(gs1, lay.get('s_max', .6)) - mg
    nb = max(1, int((z1 - z0) / lay['pitch_z'])) if lay.get('bar') else -1
    bh, bth, bd = lay.get('bar') or (0., 0., 0.)
    fw, fth, fd = lay.get('fin') or (0., 0., 0.)

    def run(a, b, fixed, along_s):
        """The longest stretch of the line (s or z from a to b at `fixed`) inside the graphic less the margin."""
        t = np.arange(a, b + .001, .002)
        q = {'x': t if along_s else np.full_like(t, fixed), 'z': np.full_like(t, fixed) if along_s else t}
        k = np.nonzero(G.sdf(q) < -mg + .001)[0]        # (1 mm slack: the end bars sit on the margin itself)
        if len(k) < 3:
            return None
        r = max(np.split(k, np.nonzero(np.diff(k) > 1)[0] + 1), key=len)
        return t[r[0]], t[r[-1]]
    ends = []
    for i in range(nb + 1):
        z = z0 + (z1 - z0) * i / nb
        if G is not None:
            # (the opening's own outline: its cut vertices, 2 cm apart, gave every bar and vane its own length)
            rr = run(0., gs1, z, True)
            ends.append(rr[1] if rr else 0.)
        else:
            near = np.abs(Z - z) < .006
            ends.append(S[near].max() - mg if near.any() else 0.)
    # a bar at the margin's own height (the end bars in a square graphic) passes the margin test only in scraps: the
    # Linden's top bar came out a 7 cm stub on the centre line, read as a badge. There a bar under half the longest
    # is left out (the cells path keeps every bar: a tapered intake's short end bars are real)
    longest = max(ends) if ends and G is not None else 0.
    for lab, sd in LAB.items():
        for i in range(nb + 1):
            z = z0 + (z1 - z0) * i / nb
            s1 = ends[i]
            if s1 > .02 and s1 >= .5 * longest:
                out.append(strip(wm, '%s_Bar_%s%d' % (tag, lab, i), [(0., z), (s1, z)],
                                 [(bh / 2, 0.), (-bh / 2, 0.), (-bh / 2, bth), (bh / 2, bth)], bd, bar_m, sd,
                                 step=.05, closed=True, ndir=fwd))
        sf, j = lay['pitch_s'] / 2, 0
        while lay.get('fin') and sf < s_end:
            if G is not None:
                rr = run(gz0, gz1, sf, False)
                za, zb = rr if rr else (0., 0.)
                ok = zb - za > .01
            else:
                near = np.abs(S - sf) < .006
                ok = near.any() and Z[near].max() - Z[near].min() > 2 * mg + .01
                if ok:
                    za, zb = Z[near].min() + mg, Z[near].max() - mg
            if ok:
                out.append(strip(wm, '%s_Fin_%s%d' % (tag, lab, j), [(sf, za), (sf, zb)],
                                 [(fw / 2, 0.), (-fw / 2, 0.), (-fw / 2, fth), (fw / 2, fth)], fd, fin_m, sd,
                                 step=.05, closed=True, ndir=fwd))
                j += 1
            sf += lay['pitch_s']
    if not out:
        return None
    o = K.join(out, '%s_Mesh' % tag)
    o.parent = body
    objs[o.name] = o
    return o


def _diamond(wm, S, Z, lay, mg, M, tag, fwd, G=None):
    """A diamond lattice: two families of gloss bars at +-angle to the horizontal, `pitch` apart (square to the bars),
    clipped to the opening less the margin; symmetric about the centre line, where both families cross on the same
    points. The opening is the front-view graphic G (lay['graphic'], on the sheet s is x) when given, else the cells
    holding its vertices (S, Z: one side, s >= 0). lay['bar']: [width in the face, thickness back, depth behind the
    face]."""
    bw, bth, bd = lay['bar']
    ang = math.radians(lay.get('angle', 30.))
    p = lay['pitch'] / math.cos(ang)               # the families' spacing along the centre line
    cell = .005
    s_hi, z_lo, z_hi = S.max(), Z.min(), Z.max()
    if G is not None:
        (_, z_lo), (s_hi, z_hi) = G.bbox()
    ns, nz = int(s_hi / cell) + 3, int((z_hi - z_lo) / cell) + 3
    occ = np.zeros((ns, nz), bool)
    occ[np.clip((S / cell).astype(int), 0, ns - 1), np.clip(((Z - z_lo) / cell).astype(int), 0, nz - 1)] = True
    # fill each column between its lowest and highest vertex (the opening is convex in z), then erode by the margin
    for i in range(ns):
        k = np.nonzero(occ[i])[0]
        if len(k):
            occ[i, k.min():k.max() + 1] = True
    for _ in range(max(1, int(mg / cell))):
        e = occ.copy()
        e[1:, :] &= occ[:-1, :]
        e[:-1, :] &= occ[1:, :]
        e[:, 1:] &= occ[:, :-1]
        e[:, :-1] &= occ[:, 1:]
        e[0, :] = occ[0, :]                          # the centre line is no edge
        occ = e

    def inside(s, z):
        if G is not None:
            return float(G.sdf({'x': np.array([s]), 'z': np.array([z])})[0]) < -mg
        i, j = int(s / cell), int((z - z_lo) / cell)
        return 0 <= i < ns and 0 <= j < nz and occ[i, j]
    out, prof = [], [(bw / 2, 0.), (-bw / 2, 0.), (-bw / 2, bth), (bw / 2, bth)]
    t = math.tan(ang)
    n = 0
    for lab, sd in LAB.items():
        for fam in (1., -1.):
            z0 = z_lo - s_hi * t - p
            while z0 < z_hi + s_hi * t + p:
                # the line z = z0 + fam * t * s, s from 0 out; keep its longest inside run
                ss = np.arange(0., s_hi + cell, cell * .5)
                zz = z0 + fam * t * ss
                ok = np.array([inside(a, b) for a, b in zip(ss, zz)])
                if ok.sum() > 3:
                    k = np.nonzero(ok)[0]
                    runs = np.split(k, np.nonzero(np.diff(k) > 1)[0] + 1)
                    r = max(runs, key=len)
                    if len(r) > 3:
                        a, b = r[0], r[-1]
                        out.append(strip(wm, '%s_Bar_%s%d' % (tag, lab, n), [(ss[a], zz[a]), (ss[b], zz[b])], prof,
                                         bd, M[lay.get('bar_mat', 'gloss')], sd, step=.08, closed=True, ndir=fwd))
                        n += 1
                z0 += p
    return out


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
    # the lens return: the edge thickness a lens shows at its shut line
    flange = ((lay.get('lens_edge', .0025), 0.),)

    def keep(o):
        if o is not None:
            objs[o.name] = o
        return o

    # the boot-lid lamp: one tub across both halves, the lens split at the centre line (one cover island per side
    # for the wear system); all ride the boot pivot
    if sh.faces((TAIL_IN,)):
        for lab, sd in LAB.items():
            ll = keep(sh.to_object('Lamp_TailLid_%s_Lens' % lab, (TAIL_IN,), P['lens_red'], grp, side=sd,
                                   flange=flange))
            crown_lens(ll, sh, (TAIL_IN,), D.graphics.get('GW_TailL'),
                       *(tl.get('lid_crown', tl.get('crown')) or (0.,)))
        keep(tub(sh, 'Lamp_TailLid_Housing', (TAIL_IN,), None, tl.get('lid_depth', .03), P['housing'], grp))
    for lab, sd in LAB.items():
        # ---- headlamp
        if wm_h is not None:
            lens = keep(sh.to_object('Lamp_Head_%s_Lens' % lab, (HEAD,), P['lens'], grp, side=sd, flange=flange))
            unit = [tub(sh, 'Lamp_Head_%s_Housing' % lab, (HEAD,), sd, hl.get('depth', .065), P['housing'], grp)]
            emit = []
            bvh = lens_bvh(lens)
            # (the internals are seated on the flush lens: the crown goes on after the bvh is taken)
            crown_lens(lens, sh, (HEAD,), D.graphics.get('GW_HeadL'), *(hl.get('crown') or (0.,)))
            cup = hl.get('cup', 0.)
            # inner bezel mask: a black sheet `mask` behind the lens over the whole unit, round holes where the
            # projectors' stepped tunnels (tn: walls and steps, lip) come through it; it hides the tub
            mask_d, tn = hl.get('mask'), hl.get('tunnel')
            feats = []
            for i, (s, z, rl, rb, yaw) in enumerate(hl.get('proj', [])):
                C0, N0 = wm_h.at([s], [z], sd)
                y = math.radians(yaw)
                p = hl.get('proj_pitch', 0.) * math.asin(max(-1., min(1., float(N0[0][2]))))
                a = Vector((math.sin(y) * sd * math.cos(p), -math.cos(y) * math.cos(p), math.sin(p)))
                tag = 'Lamp_Head_%s_P%d' % (lab, i)
                if tn:
                    N = Vector(N0[0])
                    zf = sum(dz + .0008 for dz, _ in tn['steps'])
                    rlip = rb + sum(.0005 + dr for _, dr in tn['steps'])
                    Cf = seat(bvh, Vector(C0[0]), a, rlip + tn['lip'], (mask_d or .012) - .001, N)
                    C = Cf - a * zf
                    st, em = projector(tag, C, a, rl, rb, P, 0., N, hl.get('proj_emit') == 'lens')
                    unit += st + tunnel(tag + '_Tunnel', C, a, rb, tn['steps'], tn['lip'], P, N)[0]
                    feats.append(hole(Cf, a, rlip + tn['lip'] * .5))
                else:
                    C = seat(bvh, Vector(C0[0]), a, rb + cup + .002, hl.get('seat_clr', .005 + (.004 if cup else 0.)))
                    st, em = projector(tag, C, a, rl, rb, P, cup, emit_at_lens=hl.get('proj_emit') == 'lens')
                    unit += st
                emit.append(em)
            # reflector bowls (a high beam): a chrome cavity whose rim sits just behind the inner bezel, the hole in
            # the bezel 2 mm inside the rim (a flat black plate inboard of the projector read as a decal). With
            # bowl_lit the bowl is a low-beam reflector instead: its chrome rides the head channel, so at night the
            # whole cavity glows with the projectors (the runtime lights a channel's materials in their own colour)
            for i, (s, z, hw, hh, yaw, *dd) in enumerate(hl.get('bowl', [])):
                C0, N0 = wm_h.at([s], [z], sd)
                y = math.radians(yaw)
                p = hl.get('proj_pitch', 0.) * math.asin(max(-1., min(1., float(N0[0][2]))))
                a = Vector((math.sin(y) * sd * math.cos(p), -math.cos(y) * math.cos(p), math.sin(p)))
                N = Vector(N0[0])
                C = seat(bvh, Vector(C0[0]), a, max(hw, hh), (mask_d or .012) + .0015, N)
                bw = bowl('Lamp_Head_%s_B%d' % (lab, i), C, a, hw, hh, P, dd[0] if dd else .035, N)
                if hl.get('bowl_lit'):
                    emit += bw
                else:
                    unit += bw
                if mask_d:
                    feats.append(rhole(C, a, hw - .002, hh - .002, .45 * min(hw, hh) - .002))
            for i, (s, z, hw, hh, yaw) in enumerate(hl.get('mod', [])):
                C0, N0 = wm_h.at([s], [z], sd)
                y = math.radians(yaw)
                # mod_pitch: the fraction of the lens rake the module face follows (on a raked lens a level module
                # stands with its lower half behind anything laid at a fixed depth under the lens)
                p = hl.get('mod_pitch', 0.) * math.asin(max(-1., min(1., float(N0[0][2]))))
                a = Vector((math.sin(y) * sd * math.cos(p), -math.cos(y) * math.cos(p), math.sin(p)))
                C = seat(bvh, Vector(C0[0]), a, math.hypot(hw, hh) + .006, hl.get('seat_clr', .006))
                st, em = module('Lamp_Head_%s_M%d' % (lab, i), C, a, hw, hh, P, hl.get('mod_depth', .045))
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
                h, d, th = ind['h'], ind['depth'], ind.get('th', .004)
                path = chaikin(ind['pts'], 2)
                ind_o = strip(wm_h, 'Lamp_Indicator_F%s_LED' % lab, path,
                              [(h / 2, 0.), (-h / 2, 0.), (-h / 2, th), (h / 2, th)], d, P['amber'], sd, closed=True)
                if mask_d and ind.get('slot'):
                    # recessed: a slot in the inner bezel, the blade at the floor of a chrome trough whose lips
                    # overlap the slot edge just ahead of the mask
                    R = h / 2 + ind['slot']
                    lip = mask_d - .0005 - d
                    unit.append(strip(wm_h, 'Lamp_Head_%s_IndReflector' % lab, path,
                                      [(R + .0012, lip), (h / 2 + .0008, th + .002), (-h / 2 - .0008, th + .002),
                                       (-R - .0012, lip)], d, P['chrome'], sd))
                    Q = resample(path, .01)
                    P3, N3 = wm_h.at(Q[:, 0], Q[:, 1], sd)
                    feats.append(slot(P3 - N3 * mask_d, R))
                else:
                    w = h / 2 + .004
                    unit.append(strip(wm_h, 'Lamp_Head_%s_IndReflector' % lab, path,
                                      [(w, -.003), (w, .006), (-w, .006), (-w, -.003)], d, P['chrome'], sd))
            for i, (s0, s1, z0, z1, dep, *cv) in enumerate(hl.get('chrome', [])):
                unit.append(panel(wm_h, 'Lamp_Head_%s_Chrome%d' % (lab, i), s0, s1, z0, z1, dep, P['chrome'], sd,
                                  cv[0] if cv else 0.))
            if mask_d:
                mo = sh.to_object('Lamp_Head_%s_Mask' % lab, (HEAD,), P['housing'], grp, side=sd, inset=mask_d,
                                  exact_normals=False)
                if mo is not None:
                    unit.append(cut_mask(thin(mo), feats))
            keep(K.join(unit, 'Lamp_Head_%s_Unit' % lab))
            for nm, ob, en in (('Lamp_Head_%s' % lab, emit, 'Lamp_Head_%s_Emit' % lab),
                               ('Lamp_DRL_%s' % lab, [drl_o], 'Lamp_DRL_%s_Guide' % lab),
                               ('Lamp_Indicator_F%s' % lab, [ind_o], 'Lamp_Indicator_F%s_LED' % lab)):
                nd = node(nm, ob, body, en)
                if nd is not None:
                    nodes[nm] = nd
        # ---- taillamp (quarter part; the boot-lid lens and tub are above)
        if wm_t is not None and sh.faces((TAIL, REV)):
            tlens = keep(sh.to_object('Lamp_Tail_%s_Lens' % lab, (TAIL, REV), {TAIL: P['lens_red'], REV: P['lens']},
                                      grp, side=sd, flange=flange))
            crown_lens(tlens, sh, (TAIL, REV), D.graphics.get('GW_TailL'), *(tl.get('crown') or (0.,)))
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
                if lg.get('channel'):
                    # the bar in a chrome channel `channel` wide, from just behind the lens to behind the guide
                    # (it rides the boot pivot with the guide: Lamp_TailLid_ name); rings every 3 mm (at 1 cm its
                    # facets drew the sky's reflection in the chrome as a torn, saw-toothed patch along the bar)
                    ch = lg['channel'] / 2
                    cho = strip(wm_t, 'Lamp_TailLid_%s_Channel' % lab, lg['pts'],
                                [(ch, -lg['depth'] + .002), (ch * .55, lg['r'] * 1.6), (-ch * .55, lg['r'] * 1.6),
                                 (-ch, -lg['depth'] + .002)], lg['depth'], P['chrome'], sd, step=.003)
                    keep(cho).parent = grp
            elif lg:
                tail.append(guide(wm_t, 'Lamp_Tail_%s_GuideLid' % lab, lg['pts'], lg['r'], lg['depth'], P['tail'],
                                  sd, smooth=0))
            bd, tw = tl.get('blade_depth', .014), tl.get('trough')

            def blades(key, fmt, mat):
                # [s0, s1, z, height, (depth)]: each blade in a chrome trough tw wider a side when tw is set
                out = []
                for i, (s0, s1, z, h, *dd) in enumerate(tl.get(key, [])):
                    d = dd[0] if dd else bd
                    out.append(blade(wm_t, fmt % (lab, i), s0, s1, z, h, d, mat, sd))
                    if tw:
                        unit.append(trough(wm_t, 'Lamp_Tail_%s_%sTrough%d' % (lab, key.capitalize(), i), s0, s1, z,
                                           h, d, P['chrome'], sd, tw))
                return out
            brake = blades('brake', 'Lamp_Brake_%s_B%d', P['brake'])
            amber = blades('ind', 'Lamp_Indicator_R%s_B%d', P['amber'])
            rev = blades('rev', 'Lamp_Reverse_%s_B%d', P['reverse'])
            for key, mat, nm in (('chrome', P['chrome'], 'Chrome'), ('dark', P['housing'], 'Smoke')):
                for i, (s0, s1, z0, z1, dep, *cv) in enumerate(tl.get(key, [])):
                    unit.append(panel(wm_t, 'Lamp_Tail_%s_%s%d' % (lab, nm, i), s0, s1, z0, z1, dep, mat, sd,
                                      cv[0] if cv else 0.))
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
