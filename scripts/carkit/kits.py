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


def mirror(label, side, M, parent, root_pt):
    """Door mirror: body-colour cap, black base and arm, mirror glass facing rearward. root_pt: (x, y, z) on the
    door skin at the DLO's front-bottom corner (+x side; mirrored by side)."""
    x0, y0, z0 = root_pt
    a, b, c = .088, .050, .056
    cx = x0 + .020 + a
    cy = y0 + .010
    cz = z0 + .060
    yflat = .022

    def clip(x, y, z):
        return x, min(y, yflat), z
    fx = side < 0
    cap = superellipsoid('Mirror_%s_Cap' % label, a, b, c, .42, .55, mat=M['paint'], parent=parent, clip=clip,
                         flip_x=fx)
    cap.location = (side * cx, cy, cz)
    glass = superellipsoid('Mirror_%s_Glass' % label, a * .9, .004, c * .86, .42, .5, nu=24, nv=10,
                           mat=K.material('Mirror_Glass', (.85, .87, .9), .02, 1.), parent=parent, flip_x=fx)
    glass.location = (side * cx, cy + yflat - .002, cz)
    base = superellipsoid('Mirror_%s_Base' % label, .030, .045, .020, .5, .5, nu=16, nv=8, mat=M['gloss'],
                          parent=parent, flip_x=fx)
    base.location = (side * (x0 + .018), y0 + .004, z0 + .022)
    arm = superellipsoid('Mirror_%s_Arm' % label, .030, .022, .012, .5, .5, nu=16, nv=8, mat=M['gloss'],
                         parent=parent, flip_x=fx)
    arm.location = (side * (x0 + .045), y0 + .012, z0 + .040)
    return [cap, glass, base, arm]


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
