"""Small parts kits placed on the body surface: door mirrors and blank number plates (no real plate format, no text).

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


def mirror(label, side, M, parent, root_pt, w=.22, h=.14, stalk=.035):
    """Door mirror: a lofted aero head (body-colour cap, black rim round a flat glass) on a short black foot that
    rises from a pad on the door skin. root_pt: (x, y, z) on the door skin under the DLO's front corner, +x side;
    side = -1 builds the left one. The head is w wide and h tall at its inboard end, a trapezoid in rear view (its
    lower edge rises outboard), and stands `stalk` off the skin. Local frame: lx outward from the skin, +y
    rearward, z up."""
    x0, y0, z0 = root_pt
    xa, xb = stalk, stalk + w           # head: inboard and outboard ends, outward from the skin
    zh, yg = h / 2 + .015, .030         # head centre above the root; glass plane behind the root
    NR, NP = 32, 36

    def W(lx, ly, lz):
        return (side * (x0 + lx), y0 + ly, z0 + lz)

    def head_ring(t):
        f = (1 - abs(2 * t - 1) ** 6.0) ** (1 / 6.0)          # ends rounded off only at the very tips
        D = .054 + .022 * math.sin(math.pi * min(1., t * 1.15))  # depth ahead of the glass, fullest outboard
        zt, zb = zh + h / 2 - .004 * t * t, zh - h / 2 + .030 * t ** 1.5  # lower edge rises outboard
        zc, cz = (zt + zb) / 2, (zt - zb) / 2
        yc, by = yg - .30 * D, .70 * D
        ring = []
        for j in range(NP):
            ph = 2 * math.pi * j / NP
            c, s = math.cos(ph), math.sin(ph)
            # front half round (n 2.3), the rear rim squarer (n 4) so the glass is big; lower front tucked back
            cy, sz = _se(c, s, 2.3 if c < 0 else 4.0)
            y = yc + f * by * cy
            if c < 0 and s < 0:
                y += .012 * f * (-c) * (-s)
            ring.append((xa + t * (xb - xa), min(y, yg), zc + f * cz * sz))
        return ring
    rings = [head_ring(.5 - .5 * math.cos(math.pi * i / NR)) for i in range(NR + 1)]
    verts = [W(*p) for r in rings for p in r]
    faces = [[i * NP + j, i * NP + (j + 1) % NP, (i + 1) * NP + (j + 1) % NP, (i + 1) * NP + j]
             for i in range(NR) for j in range(NP)]
    import bmesh
    cap = K.mesh_obj('Mirror_%s_Cap' % label, verts, faces, M['paint'], parent)
    cap.data.materials.append(M['gloss'])
    bm = bmesh.new()
    bm.from_mesh(cap.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-6)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-7, edges=bm.edges[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    yb = y0 + yg - 1e-6
    for fc in bm.faces:                  # the flat back is the black rim the glass sits in
        if all(v.co.y >= yb for v in fc.verts):
            fc.material_index = 1
    bm.to_mesh(cap.data)
    bm.free()
    # glass: the flat back's outline, 5 mm in from the rim, 1 mm proud of it
    back = [(p[0], p[2]) for r in rings for p in r if p[1] >= yg - 1e-9]
    hull = K.offset_poly(_hull2(back), -.005)
    cx = sum(p[0] for p in hull) / len(hull)
    cz_ = sum(p[1] for p in hull) / len(hull)
    gv = [W(cx, yg + .001, cz_)] + [W(u, yg + .001, v) for u, v in hull]
    gf = [[0, 1 + k, 1 + (k + 1) % len(hull)] for k in range(len(hull))]
    glass = K.mesh_obj('Mirror_%s_Glass' % label, gv, gf,
                       K.material('Mirror_Glass', (.85, .87, .9), .02, 1.), parent, smooth=False)
    K.orient_outward(glass)
    glass.data.polygons.foreach_set('use_smooth', [False] * len(glass.data.polygons))
    bm = bmesh.new()
    bm.from_mesh(glass.data)
    for fc in bm.faces:                  # face rearward (+y)
        if fc.normal.y < 0:
            fc.normal_flip()
    bm.to_mesh(glass.data)
    bm.free()
    # foot: a flat aero blade from the door pad up into the head's inboard underside
    arm_rings = []
    for i in range(15):
        u = i / 14
        k = K.smoothstep(0., 1., u)
        lx = -.006 + u * (xa + .051)
        cy, cz = K.lerp(.006, -.008, k), K.lerp(.014, zh - h / 2 + .022, k)
        ay, az = K.lerp(.048, .028, k), K.lerp(.024, .014, k)
        ring = []
        for j in range(24):
            ph = 2 * math.pi * j / 24
            c, s = _se(math.cos(ph), math.sin(ph), 2.4)
            ring.append(W(lx, cy + ay * c, cz + az * s))
        arm_rings.append(ring)
    # (satin: a gloss-black foot mirrors the sky and reads as a chrome stalk)
    arm = K.loft_rings('Mirror_%s_Arm' % label, arm_rings, M['satin'], close_ends=True, parent=parent)
    base = superellipsoid('Mirror_%s_Base' % label, .010, .056, .028, .55, .55, nu=24, nv=12, mat=M['satin'],
                          parent=parent, flip_x=side < 0)
    base.location = (side * (x0 + .001), y0 + .006, z0 + .014)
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


def plate(name, centre, normal, M, parent, w=.520, h=.110, t=.010):
    """Blank plate on a black holder, facing along `normal`."""
    hold = K.box(name + '_Holder', (0, 0, 0), (w + .02, t, h + .02), M['satin'], bevel=.004, parent=parent)
    face = K.box(name, (0, -t * .55, 0), (w, .002, h), K.material('Plate_Blank', (.82, .83, .80), .35, 0.),
                 bevel=.003, parent=parent)
    n = Vector(normal).normalized()
    q = n.to_track_quat('-Y', 'Z')
    for o in (hold, face):
        loc = Vector(centre) + q @ Vector(o.location)
        o.rotation_mode = 'QUATERNION'
        o.rotation_quaternion = q
        o.location = loc
    return [hold, face]


def surface_hit(bvh, origin, direction):
    loc, nrm, idx, d = bvh.ray_cast(Vector(origin), Vector(direction).normalized(), 20.)
    return loc, nrm
