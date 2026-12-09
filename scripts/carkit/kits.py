"""Small parts kits placed on the body surface: door mirrors, wipers, tail-pipe tips and blank number plates (no real
plate format, no text).

Positions come from the design (the mirror sits on the front door at the DLO's front-bottom corner) and are
projected onto the uncut reference surface, so kits follow any body.
"""
import math
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

import bpy

from . import base as K


def ref_bvh(obj):
    bpy.context.view_layer.update()
    return BVHTree.FromObject(obj, bpy.context.evaluated_depsgraph_get())


def superellipsoid(name, a, b, c, e1=.45, e2=.45, nu=28, nv=18, mat=None, parent=None, clip=None, flip_x=False):
    """Rounded box: half sizes a, b, c along x, y, z. clip(x, y, z) -> (x, y, z) may flatten a side."""
    def f(w, e):
        return math.copysign(abs(w) ** e, w)
    verts = []
    for j in range(nv + 1):
        th = -math.pi / 2 + math.pi * j / nv
        for i in range(nu):
            ph = -math.pi + 2 * math.pi * i / nu
            x = a * f(math.cos(th), e1) * f(math.cos(ph), e2)
            y = b * f(math.cos(th), e1) * f(math.sin(ph), e2)
            z = c * f(math.sin(th), e1)
            if clip:
                x, y, z = clip(x, y, z)
            verts.append((-x if flip_x else x, y, z))
    faces = []
    for j in range(nv):
        for i in range(nu):
            a0 = j * nu + i
            b0 = j * nu + (i + 1) % nu
            faces.append((a0, b0, b0 + nu, a0 + nu))
    import bmesh
    o = K.mesh_obj(name, verts, faces, mat, parent)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-5)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-6, edges=bm.edges[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(o.data)
    bm.free()
    return o


def _se(c, s, n):
    """Superellipse direction of exponent n for the unit-circle point (c, s)."""
    return math.copysign(abs(c) ** (2. / n), c), math.copysign(abs(s) ** (2. / n), s)


def _hull2(P):
    """Convex hull (counter-clockwise) of 2D points."""
    P = sorted(set(P))
    if len(P) < 3:
        return P

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, hi = [], []
    for p in P:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], p) <= 0:
            lo.pop()
        lo.append(p)
    for p in reversed(P):
        while len(hi) >= 2 and cross(hi[-2], hi[-1], p) <= 0:
            hi.pop()
        hi.append(p)
    return lo[:-1] + hi[:-1]


def mirror(label, side, M, parent, root_pt, w=.225, h=.140, stalk=.022, normal=None, toe=5., sweep=.036, lift=.016,
           arm='pedestal'):
    """Door mirror: a wedge housing (body-colour shell, black rim round a flat glass) on a slim black blade that
    rises from a 6 cm pad on the door skin just under the belt. root_pt: (x, y, z) on the door skin, +x side;
    side = -1 builds the left one; normal: the skin normal there (the pad and the blade's foot lie flush with it).

    The housing is w long (outboard), h tall at its inboard end and a D in section: a flat back (the glass) and a full
    front that meets it in a sharp rim all round (the trailing edge). In rear view it is a wedge: its top falls 3 cm
    outboard (raked about 8 degrees), its lower edge rises 3 cm and the outer end is rounded over 4 cm; in plan the
    front sweeps back into the outer end. (A level top, a 5.5 cm outer round and a rounder section read as a 1990s
    capsule.) It is toed in by
    `toe` degrees (outer end rearward, the glass facing the driver). Local frame: lx outward from the skin, +y
    rearward, z up. sweep: how far the front sweeps back from the inboard to the outer end; lift: the housing's
    inboard lower edge over the root. arm: 'pedestal' (a broad satin neck from a satin pad, for a root on the black
    sail) or 'flat' (a flat body-colour arm `stalk` long from a body-colour base on the door skin)."""
    import bmesh
    x0, y0, z0 = root_pt
    lean = 0.
    if normal is not None:              # (the +x side's normal)
        n = Vector(normal)
        if n.x < 0:
            n = -n
        lean = math.atan2(n.z, n.x)       # the skin leaning inboard going up: its normal tips upward
    tl = math.tan(lean)
    xa, xb = stalk, stalk + w             # housing: inboard and outboard ends, outward from the skin
    # glass plane behind the root; the housing's inboard lower edge 1.6 cm over it (at 2.8 cm the neck stood 6 cm
    # tall and read as a gooseneck stalk)
    yg, zb0 = .030, lift
    ta = math.radians(toe)
    NR, NF, NB = 36, 30, 8

    def W(lx, ly, lz):
        return (side * (x0 + lx), y0 + ly, z0 + lz)

    def T(lx, ly, lz):                    # toe-in: yaw about the housing's inboard end on the glass plane
        dx, dy = lx - xa, ly - yg
        return (xa + dx * math.cos(ta) - dy * math.sin(ta), yg + dx * math.sin(ta) + dy * math.cos(ta), lz)

    def ends(lx):
        """Shrink factor of the section: a rounded outer end (r 4 cm), a tight inboard one (r 2 cm)."""
        f = 1.
        for d, r, e in ((xb - lx, .040, 2.6), (lx - xa, .020, 4.)):
            if d < r:
                f *= max(0., 1. - (1. - max(d, 0.) / r) ** e) ** (1. / e)
        return f

    def ring(t):
        lx = xa + t * w
        f = ends(lx)
        zt, zb = zb0 + h - .030 * t ** 1.15, zb0 + .032 * t ** 1.4   # top falls 3 cm, lower edge rises 3.2 cm outboard
        zc, cz = (zt + zb) / 2, f * (zt - zb) / 2
        D = f * (.088 - sweep * t)                               # depth ahead of the glass, sweeping back outboard
        pts = []
        for k in range(NF + 1):                                  # front: top rim -> bottom rim
            ph = math.pi * k / NF
            c, s = math.cos(ph), math.sin(ph)
            # full section (n 3), the cap a little fuller than the lower half, the lower front tucked back
            y = yg - D * (1. + .08 * c) * s ** (2. / 3.) + .016 * f * max(0., -c) * s
            pts.append((lx, y, zc + cz * c))
        for k in range(1, NB):                                   # flat back: bottom -> top
            pts.append((lx, yg, zc - cz + 2 * cz * k / NB))
        return pts
    rings = [ring(.5 - .5 * math.cos(math.pi * i / NR)) for i in range(NR + 1)]
    NP = NF + NB
    verts = [W(*T(*p)) for r in rings for p in r]
    faces = [[i * NP + j, i * NP + (j + 1) % NP, (i + 1) * NP + (j + 1) % NP, (i + 1) * NP + j]
             for i in range(NR) for j in range(NP)]
    # the back (glass seat) is every face whose verts all lie on the glass plane (before the toe-in)
    on_back = [abs(p[1] - yg) < 1e-9 for r in rings for p in r]
    back_faces = [all(on_back[v] for v in fc) for fc in faces]
    # two-tone: a body-colour cap over a satin-black lower housing, parted along the front a little under the middle
    # of the section (one body-colour shell all round read as a capsule); the parting is a sharp edge like the rim
    jp = int(round(.60 * NF))
    lower = [(not b) and (f % NP) >= jp and (f % NP) < NF for f, b in enumerate(back_faces)]
    cap = K.mesh_obj('Mirror_%s_Cap' % label, verts, faces, M['paint'], parent)
    cap.data.materials.append(M['gloss'])
    cap.data.materials.append(M['satin'])
    cap.data.polygons.foreach_set('material_index', [1 if b else (2 if lw else 0)
                                                     for b, lw in zip(back_faces, lower)])
    bm = bmesh.new()
    bm.from_mesh(cap.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-6)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-7, edges=bm.edges[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    # the rim is a sharp edge: split the shell from the flat back so the normals break there
    bmesh.ops.split_edges(bm, edges=[e for e in bm.edges if len(e.link_faces) == 2
                                     and e.link_faces[0].material_index != e.link_faces[1].material_index])
    bm.to_mesh(cap.data)
    bm.free()
    # glass: the back's outline, 5 mm in from the rim, 1 mm proud of it
    back = [(p[0], p[2]) for r in rings for p in r if abs(p[1] - yg) < 1e-9]
    hull = K.offset_poly(_hull2(back), -.005)
    cx = sum(p[0] for p in hull) / len(hull)
    cz_ = sum(p[1] for p in hull) / len(hull)
    gv = [W(*T(cx, yg + .001, cz_))] + [W(*T(u, yg + .001, v)) for u, v in hull]
    gf = [[0, 1 + k, 1 + (k + 1) % len(hull)] for k in range(len(hull))]
    glass = K.mesh_obj('Mirror_%s_Glass' % label, gv, gf,
                       K.material('Mirror_Glass', (.85, .87, .9), .02, 1.), parent, smooth=False)
    gn = Vector((side * math.sin(-ta), math.cos(ta), 0.))       # rearward, turned toward the car
    bm = bmesh.new()
    bm.from_mesh(glass.data)
    for fc in bm.faces:
        fc.normal_update()
        if fc.normal.dot(gn) < 0:
            fc.normal_flip()
    bm.to_mesh(glass.data)
    bm.free()
    glass.data.polygons.foreach_set('use_smooth', [False] * len(glass.data.polygons))
    # neck: a broad pedestal rising from the pad into the housing's inboard underside, 10 cm long at the foot and
    # 8.4 cm under the housing, 4.4 cm thick at the foot (at 6.6 cm long and 3.4 thick it read as a gooseneck stalk
    # holding a lollipop); its foot is sheared to the leaning skin
    flat = arm == 'flat'
    arm_rings = []
    for i in range(17):
        u = i / 16
        k = K.smoothstep(0., 1., u)
        lx = -.004 + u * (xa + .036)
        if flat:
            # a flat blade: 7 cm along the car at the base, 5.6 at the housing, 2.6 cm thick at the base and 2 cm
            # at the housing, rising gently into the housing's inboard underside
            cy, cz = K.lerp(.004, yg - .040, k), K.lerp(.010, zb0 + .016, K.smoothstep(.2, 1., u))
            ay, az = K.lerp(.035, .028, k), K.lerp(.013, .010, k)
        else:
            cy, cz = K.lerp(.002, yg - .044, k), K.lerp(.006, zb0 + .030, K.smoothstep(0., .8, u))
            ay, az = K.lerp(.050, .042, k), K.lerp(.022, .015, k)
        rg = []
        for j in range(24):
            ph = 2 * math.pi * j / 24
            c, s = _se(math.cos(ph), math.sin(ph), 2.4)
            lz = cz + az * s
            rg.append(W(lx - (1. - k) * lz * tl, cy + ay * c, lz))
        arm_rings.append(rg)
    # (satin: a gloss-black neck mirrors the sky and reads as chrome)
    arm = K.loft_rings('Mirror_%s_Arm' % label, arm_rings, M['paint'] if flat else M['satin'], close_ends=True,
                       parent=parent)
    # pad: 10.8 cm along the door under the pedestal's foot, flush on the skin (flat arm: a body-colour base 9 cm
    # along the door and 4.4 cm tall, the arm's root fairing)
    if flat:
        base = superellipsoid('Mirror_%s_Base' % label, .008, .045, .022, .55, .45, nu=28, nv=12, mat=M['paint'],
                              parent=parent, flip_x=side < 0)
    else:
        base = superellipsoid('Mirror_%s_Base' % label, .005, .054, .025, .55, .45, nu=28, nv=12, mat=M['satin'],
                              parent=parent, flip_x=side < 0)
    base.location = W(.002, .002, .002)
    base.rotation_euler = (0., -side * lean, 0.)
    return [cap, glass, base, arm]


def wipers(bvh, M, parent, spec):
    """Parked windscreen wipers lying along the base of the glass. spec: list of [pivot x, pivot y, blade x0, x1,
    blade y]: the pivot sits on the cowl, the arm runs up onto the glass to the blade's middle, the blade lies on
    the glass 9 mm proud. Positions are plan (x, y); heights come from the reference surface."""
    out = []

    def on(x, y):
        hit, n = surface_hit(bvh, (x, y, 5.), (0, 0, -1))
        if hit is None:
            return None, None
        n = Vector(n)
        return Vector(hit), (n if n.z > 0 else -n)
    rubber = K.material('Wiper_Rubber', (.015, .015, .016), .7, 0.)
    for i, (px, py, x0, x1, by) in enumerate(spec):
        tag = 'Wiper_%d' % (i + 1)
        P, N = on(px, py)
        if P is None:
            continue
        # matte black like a real wiper, the pivot cap sunk to sit just proud of the cowl
        piv = K.cyl(tag + '_Pivot', tuple(P + N * .002), .016, .012, 'z', M['satin'], verts=20, bevel=.004)
        blade = []
        for k in range(25):
            x = K.lerp(x0, x1, k / 24)
            q, n = on(x, by)
            if q is not None:
                blade.append(tuple(q + n * .010))
        bl = K.tube(tag + '_Blade', blade, .0065, rubber, None, res=1, bevel_res=2)
        # arm: from the pivot head along the glass base to the blade's middle, a few mm above the blade
        xm = (x0 + x1) / 2
        arm = [tuple(P + N * .010)]
        for k in range(1, 17):
            u = k / 16
            x = K.lerp(px, xm, u)
            y = K.lerp(py, by - .004, K.smoothstep(0., .45, u))
            q, n = on(x, y)
            if q is not None:
                arm.append(tuple(q + n * K.lerp(.010, .018, u)))
        am = K.tube(tag + '_Arm', arm, .0048, M['satin'], None, res=1, bevel_res=1)
        w = K.join([piv, am, bl], tag)
        K.set_parent_keep(w, parent)
        out.append(w)
    return out


def _tip_ring(cx, cz, rx, rz, e, y, n):
    """A superellipse ring (|x/rx|^(2/e) + |z/rz|^(2/e) = 1; e = 1 an ellipse, e < 1 a rounded rectangle) in the
    plane y, from +x anticlockwise seen from behind."""
    pts = []
    for i in range(n):
        t = 2 * math.pi * i / n
        c, s = math.cos(t), math.sin(t)
        pts.append((cx + rx * math.copysign(abs(c) ** e, c), y, cz + rz * math.copysign(abs(s) ** e, s)))
    return pts


def exhaust(bvh, M, parent, spec):
    """Tail-pipe tips through the rear face, pointing straight back. spec: {'tips': [[x, z], ...] (centres on the
    +x side, mirrored; x = 0 once), 'r': half width, 'squash': height / width, 'e': superellipse exponent (1 round
    or oval, .5 a rounded rectangle), 'len': depth into the body, 'proud': the lip's stand-off behind the face,
    'wall': the sleeve's rim, 'seg': ring segments}. The face comes from rays along -y onto the reference surface
    round the tip's outline; the lip sits `proud` behind its rearmost hit, so a raked face (a diffuser ramp) shows
    more sleeve below than above. Each tip is a bright sleeve (outer wall, rolled lip, a short inner return) and a
    dark pipe with an end cap, both open towards the viewer, so the tip reads hollow without a hole in the body
    (the body's own dark diffuser closes it 1-2 cm in)."""
    out = []
    r, sq, e = spec.get('r', .045), spec.get('squash', 1.), spec.get('e', 1.)
    ln, proud, wall, n = spec.get('len', .14), spec.get('proud', .010), spec.get('wall', .005), spec.get('seg', 32)
    rz = r * sq
    k = 0
    for x0, z0 in spec['tips']:
        for sd in ((1,) if abs(x0) < 1e-6 else (-1, 1)):
            cx = sd * x0
            ys = []
            for t in range(12):
                a = 2 * math.pi * t / 12
                hit, _ = surface_hit(bvh, (cx + r * math.cos(a), 8.0, z0 + rz * math.sin(a)), (0, -1, 0))
                if hit is not None:
                    ys.append(hit.y)
            if not ys:
                continue
            y1 = max(ys) + proud                     # the lip plane
            tag = 'Exhaust_Tip_%s%d' % ('L' if sd < 0 else 'R', k)
            # sleeve profile (radius scale, y): outer wall from deep inside to the lip, rolled over, a short inner
            # return; quads between consecutive rings face away from the metal's inside
            prof = [(1., y1 - ln), (1., y1 - .004), (1. - .25 * wall / r, y1 - .0005), (1. - .6 * wall / r, y1),
                    (1. - wall / r, y1 - .0015), (1. - wall / r, y1 - .025)]
            rings = [_tip_ring(cx, z0, r * f, rz * f, e, y, n) for f, y in prof]
            verts = [p for rg in rings for p in rg]
            faces = [[i * n + j, (i + 1) * n + j, (i + 1) * n + (j + 1) % n, i * n + (j + 1) % n]
                     for i in range(len(rings) - 1) for j in range(n)]
            sleeve = K.mesh_obj(tag + '_Sleeve', verts, faces, M['chrome'])
            # dark pipe: its wall faces the axis, the cap faces back out of the pipe
            ri = 1. - wall / r - .002 / r
            rings = [_tip_ring(cx, z0, r * ri, rz * ri, e, y, n) for y in (y1 - .02, y1 - ln * .85)]
            verts = [p for rg in rings for p in rg] + [(cx, y1 - ln * .85, z0)]
            faces = [[j, (j + 1) % n, n + (j + 1) % n, n + j] for j in range(n)]
            faces += [[n + j, n + (j + 1) % n, 2 * n] for j in range(n)]
            pipe = K.mesh_obj(tag + '_Pipe', verts, faces, M['satin'])
            for o, probe in ((sleeve, Vector((cx + 3 * r, y1 - ln * .5, z0))), (pipe, Vector((cx, y1 + .5, z0)))):
                _face_towards(o, probe)
            tip = K.join([sleeve, pipe], tag)
            K.set_parent_keep(tip, parent)
            out.append(tip)
        k += 1
    return out


def _face_towards(o, probe):
    """Flip the whole mesh when its first face points away from `probe` (the winding of the generated quads is
    consistent, so one test settles the sheet)."""
    me = o.data
    me.update()
    f = me.polygons[0]
    if (probe - f.center).dot(f.normal) < 0:
        for p in me.polygons:
            p.flip()
        me.update()


def plate(name, centre, normal, M, parent, w=.520, h=.110, t=.010, mount=0.):
    """Blank plate on a black holder, facing along `normal`. mount: the depth of a black bracket block behind the
    holder (a plate carried across a grille opening stands on it instead of floating in front of the mesh)."""
    hold = K.box(name + '_Holder', (0, 0, 0), (w + .02, t, h + .02), M['satin'], bevel=.004, parent=parent)
    face = K.box(name, (0, -t * .55, 0), (w, .002, h), K.material('Plate_Blank', (.82, .83, .80), .35, 0.),
                 bevel=.003, parent=parent)
    parts = [hold, face]
    if mount > 0:
        parts.append(K.box(name + '_Mount', (0, t * .5 + mount * .5, 0), (w * .62, mount, h * .55), M['satin'],
                           bevel=.003, parent=parent))
    n = Vector(normal).normalized()
    q = n.to_track_quat('-Y', 'Z')
    for o in parts:
        loc = Vector(centre) + q @ Vector(o.location)
        o.rotation_mode = 'QUATERNION'
        o.rotation_quaternion = q
        o.location = loc
    return parts


def surface_hit(bvh, origin, direction):
    loc, nrm, idx, d = bvh.ray_cast(Vector(origin), Vector(direction).normalized(), 20.)
    return loc, nrm
