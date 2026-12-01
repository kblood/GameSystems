"""Build the original Halden mid-size AWD SUV in Blender; no external assets required.

Run: C:\\Tools\\Blender\\blender.exe --factory-startup -b --python scripts/car_halden_suv.py -- [--no-render] [--quick]
     [--renders=closed,open,trunk,interior,bay,extra] [--stage=body|ext|int]   (stages = debug stills only)
Source: src/vehicles/halden_suv.blend. Runtime: export/vehicles/halden_suv{,_lod1,_lod2}.glb plus
halden_suv.vehicle.json / .seats.json. QA stills: tests/out/vehicle/halden_suv_{closed,open,trunk,interior}.png.
Budgets: LOD0 <= 156k tris / 23 materials (weighted budget pass keeps panel cut rims), LOD1 ~43k / 12,
LOD2 < 8k / 4 (512 palette atlas, opaque dark glass, no interior).
Contract: docs/vehicle_model_spec.md (schema 2). Meters, Blender +Z up / -Y forward;
glTF +Y up / +Z forward. Driver/"L" side is Blender -X like car_aster.py.

Method: the painted body is a smooth signed distance field (numpy) meshed with OpenVDB,
decimated, projected back onto the exact surface and given analytic custom normals.
Panels are cut from the shell with 2D gap prisms (4.5 mm shut lines), so every door,
hood, tailgate and flap is a real separate part with real apertures behind it.
"""
import bpy
import bmesh
import math
import json
import os
import sys
import time
import struct
import numpy as np
import openvdb as vdb
from mathutils import Vector, Matrix

T0 = time.time()
ARGS = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
QUICK = '--quick' in ARGS
NO_RENDER = '--no-render' in ARGS
STAGE = next((a.split('=', 1)[1] for a in ARGS if a.startswith('--stage=')), 'all')
ONLY = next((a.split('=', 1)[1] for a in ARGS if a.startswith('--renders=')), '')
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, 'src', 'vehicles')
EXPORT = os.path.join(ROOT, 'export', 'vehicles')
RENDERS = os.path.join(ROOT, 'tests', 'out', 'vehicle')
SCRATCH = r'C:\Tools\BlenderWorkTemp\halden_suv'
ASSET = 'halden_suv'
for directory in (SOURCE, EXPORT, RENDERS, SCRATCH):
    os.makedirs(directory, exist_ok=True)


def log(*a):
    print('[halden %6.1fs]' % (time.time() - T0), *a, flush=True)


bpy.ops.object.select_all(action='SELECT')
bpy.ops.object.delete(use_global=False)
for datablocks in (bpy.data.materials, bpy.data.meshes, bpy.data.curves, bpy.data.images):
    for item in list(datablocks):
        datablocks.remove(item)

# ----------------------------------------------------------------------------------------
# Dimensions (Blender coordinates). Origin on the ground at the wheelbase/track centre.
# ----------------------------------------------------------------------------------------
WHEELBASE = 2.85
TRACK = 1.64
WHEEL_R = 0.37          # 235/60 R18
TIRE_W = 0.235
RIM_R = 0.2286          # 18 inch bead seat radius
AXLE_Z = 0.37
AXLE_F, AXLE_R = -WHEELBASE / 2, WHEELBASE / 2
WX = TRACK / 2
GAP = 0.0045            # panel shut line
VOX = 0.008 if not QUICK else 0.011
DETAIL = 0.55          # global triangle scale for SDF components (LOD0 budget 160k)
LOD0_BUDGET = 156000
RENORMAL = {}          # object pointer -> callback restoring analytic normals after decimation

# ----------------------------------------------------------------------------------------
# numpy SDF toolkit
# ----------------------------------------------------------------------------------------
F32 = np.float32


def smin(a, b, k):
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0.0, 1.0)
    return b * (1 - h) + a * h - k * h * (1 - h)


def smax(a, b, k):
    return -smin(-a, -b, k)


def sstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def rounded(pts, arc_deg=2.0):
    """Polygon with per-corner fillet radius -> (primitives, dense CCW polyline).
    pts: [(a, b, r), ...]. Primitives are exact line segments and circular arcs."""
    P = [np.array(p[:2], float) for p in pts]
    n = len(P)
    area = sum(P[i - 1][0] * P[i][1] - P[i][0] * P[i - 1][1] for i in range(n))
    if area < 0:
        pts = list(reversed(pts))
        P = P[::-1]
    R = [p[2] for p in pts]
    corners = []
    for i in range(n):
        p0, p1, p2 = P[i - 1], P[i], P[(i + 1) % n]
        a = p0 - p1
        b = p2 - p1
        la, lb = np.linalg.norm(a), np.linalg.norm(b)
        a, b = a / la, b / lb
        ang = math.acos(max(-1.0, min(1.0, float(a @ b))))
        r = R[i]
        if r <= 0 or ang > math.pi - 1e-4:
            corners.append((p1, p1, None))
            continue
        t = r / math.tan(ang / 2)
        t = min(t, 0.49 * la, 0.49 * lb)
        r = t * math.tan(ang / 2)
        s, e = p1 + a * t, p1 + b * t
        bis = (a + b) / np.linalg.norm(a + b)
        c = p1 + bis * (r / math.sin(ang / 2))
        a0 = math.atan2(s[1] - c[1], s[0] - c[0])
        a1 = math.atan2(e[1] - c[1], e[0] - c[0])
        d = (a1 - a0 + math.pi) % (2 * math.pi) - math.pi
        corners.append((s, e, (c, r, a0, d)))
    prims, dense = [], []
    for i in range(n):
        s, e, arc = corners[i]
        if arc:
            c, r, a0, d = arc
            prims.append(('A', c, r, a0, d))
            m = max(2, int(abs(math.degrees(d)) / arc_deg) + 1)
            for k in range(m):
                th = a0 + d * k / m
                dense.append(c + r * np.array([math.cos(th), math.sin(th)]))
        else:
            dense.append(s)
        nxt = corners[(i + 1) % n][0]
        prims.append(('L', e.copy(), nxt.copy()))
    dense = np.array(dense)
    # Drop duplicates.
    keep = np.ones(len(dense), bool)
    keep[1:] = np.linalg.norm(np.diff(dense, axis=0), axis=1) > 1e-6
    return prims, dense[keep]


def prim_dist(prims, A, B):
    d = np.full(np.broadcast(A, B).shape, 1e9, F32)
    for p in prims:
        if p[0] == 'L':
            _, p0, p1 = p
            ex, ey = p1[0] - p0[0], p1[1] - p0[1]
            wx, wy = A - p0[0], B - p0[1]
            t = np.clip((wx * ex + wy * ey) / (ex * ex + ey * ey + 1e-12), 0, 1)
            np.minimum(d, np.hypot(wx - ex * t, wy - ey * t), out=d)
        else:
            _, c, r, a0, da = p
            dx, dy = A - c[0], B - c[1]
            ang = np.arctan2(dy, dx)
            rel = (ang - a0) % (2 * math.pi) if da > 0 else (a0 - ang) % (2 * math.pi)
            inside = rel <= abs(da)
            ends = [c + r * np.array([math.cos(a0), math.sin(a0)]), c + r * np.array([math.cos(a0 + da), math.sin(a0 + da)])]
            de = np.minimum(np.hypot(A - ends[0][0], B - ends[0][1]), np.hypot(A - ends[1][0], B - ends[1][1]))
            np.minimum(d, np.where(inside, np.abs(np.hypot(dx, dy) - r), de), out=d)
    return d


class Field2D:
    """Exact signed distance to a filleted polygon, rasterised and bilinearly sampled."""

    def __init__(self, pts, res=0.003, pad=0.25):
        self.prims, self.poly = rounded(pts)
        lo = self.poly.min(0) - pad
        hi = self.poly.max(0) + pad
        self.lo, self.res = lo, res
        na = int(math.ceil((hi[0] - lo[0]) / res)) + 1
        nb = int(math.ceil((hi[1] - lo[1]) / res)) + 1
        self.n = (na, nb)
        a = (lo[0] + np.arange(na) * res).astype(F32)
        b = (lo[1] + np.arange(nb) * res).astype(F32)
        A, B = np.meshgrid(a, b, indexing='ij')
        dist = prim_dist(self.prims, A, B)
        # Scanline parity for the sign.
        V = self.poly
        W = np.roll(V, -1, axis=0)
        cross = np.zeros((na + 1, nb), np.int32)
        for j in range(nb):
            y = b[j]
            m = ((V[:, 1] <= y) & (W[:, 1] > y)) | ((W[:, 1] <= y) & (V[:, 1] > y))
            if not m.any():
                continue
            v, w = V[m], W[m]
            xs = v[:, 0] + (y - v[:, 1]) * (w[:, 0] - v[:, 0]) / (w[:, 1] - v[:, 1])
            idx = np.clip(np.ceil((xs - lo[0]) / res).astype(int), 0, na)
            np.add.at(cross[:, j], idx, 1)
        inside = (np.cumsum(cross, axis=0)[:na] % 2) == 1
        self.g = np.where(inside, -dist, dist).astype(F32)
        self.hi = lo + (np.array(self.n) - 1) * res

    def __call__(self, a, b):
        na, nb = self.n
        fa = (a - self.lo[0]) / self.res
        fb = (b - self.lo[1]) / self.res
        ca = np.clip(fa, 0, na - 1.0001)
        cb = np.clip(fb, 0, nb - 1.0001)
        ia = ca.astype(np.int32)
        ib = cb.astype(np.int32)
        ta = (ca - ia).astype(F32)
        tb = (cb - ib).astype(F32)
        g = self.g
        v = (g[ia, ib] * (1 - ta) + g[ia + 1, ib] * ta) * (1 - tb) + (g[ia, ib + 1] * (1 - ta) + g[ia + 1, ib + 1] * ta) * tb
        out = np.hypot(np.maximum(fa - ca, 0) + np.maximum(ca - fa, 0), np.maximum(fb - cb, 0) + np.maximum(cb - fb, 0)) * self.res
        return v + out


def mirror_half(half):
    """[(x>=0, ...)] listed from x=0 front/bottom to x=0 rear/top -> closed symmetric outline."""
    full = list(half)
    for p in reversed(half):
        if abs(p[0]) > 1e-9:
            full.append((-p[0], p[1], p[2]))
    return full


# ----------------------------------------------------------------------------------------
# Body design: side elevation, plan, and cross-section (tumblehome) drawings.
# ----------------------------------------------------------------------------------------
SIDE = Field2D([  # (y, z, fillet)
    (-1.20, 0.255, 0.0), (-2.06, 0.268, 0.10), (-2.325, 0.40, 0.13), (-2.375, 0.60, 0.16),
    (-2.338, 0.855, 0.07), (-2.272, 0.998, 0.075), (-1.62, 1.075, 0.9), (-0.965, 1.128, 0.025),
    (-0.13, 1.650, 0.14), (0.80, 1.690, 1.2), (1.925, 1.662, 0.05), (2.006, 1.642, 0.016),
    (2.262, 1.125, 0.05), (2.382, 0.852, 0.10), (2.402, 0.62, 0.13), (2.34, 0.40, 0.11),
    (2.08, 0.285, 0.09), (1.20, 0.255, 0.0)])
PLAN = Field2D(mirror_half([  # (x, y, fillet), front centre -> rear centre
    (0.0, -2.400, 0.0), (0.58, -2.372, 0.6), (0.952, -2.18, 0.40), (0.962, -1.40, 2.5),
    (0.962, 1.40, 2.5), (0.948, 2.27, 0.30), (0.60, 2.412, 0.6), (0.0, 2.420, 0.0)]))
SECTION = Field2D(mirror_half([  # (x, z, fillet), bottom centre -> top centre
    (0.0, 0.08, 0.0), (0.900, 0.08, 0.0), (0.935, 0.27, 0.10), (0.958, 0.52, 0.7),
    (0.963, 0.80, 0.9), (0.953, 1.000, 0.022), (0.913, 1.096, 0.028), (0.880, 1.120, 0.03),
    (0.700, 1.86, 0.0), (0.0, 1.86, 0.0)]))
WHEELS = [(AXLE_F, 'F'), (AXLE_R, 'R')]
ARCH_R = 0.452          # wheel well opening radius
FLARE_R = 0.538         # cladding flare outer radius
CLAD_R = 0.548          # cut line between cladding and paint


def crown(ax, z):
    c = (0.020 + 0.020 * sstep(1.25, 1.5, z)) * (ax / 0.9) ** 2
    return c * sstep(0.88, 1.0, z)


def body_sdf(x, y, z):
    ax = np.abs(x)
    d = SIDE(y, z + crown(ax, z))
    d = smax(d, PLAN(ax, y), 0.035)
    d = smax(d, SECTION(ax, z), 0.05)
    for wy, _ in WHEELS:
        r = np.sqrt((y - wy) ** 2 + (z - AXLE_Z) ** 2)
        fl = smax(r - FLARE_R, ax - 0.982, 0.018)
        fl = smax(fl, 0.64 - ax, 0.01)
        fl = smax(fl, 0.272 - z, 0.02)
        d = smin(d, fl, 0.03)
        well = np.maximum(r - ARCH_R, 0.555 - ax)
        d = smax(d, -well, 0.012)
    return d


def shell_t(x, y, z):
    """Wall thickness: 22 mm skin, 10 cm through the doors and lower side structure."""
    ax = np.abs(x)
    band = sstep(0.43, 0.47, z) * (1 - sstep(1.02, 1.07, z)) * sstep(0.70, 0.80, ax)
    band = band * sstep(-1.02, -0.94, y) * (1 - sstep(1.95, 2.05, y))
    for wy, _ in WHEELS:
        r = np.sqrt((y - wy) ** 2 + (z - AXLE_Z) ** 2)
        band = band * sstep(0.56, 0.66, r)
    return 0.022 + 0.078 * band


def inner_sdf(x, y, z):
    return body_sdf(x, y, z) + shell_t(x, y, z)


def grad(fn, P, h=0.002):
    g = np.empty_like(P)
    for i in range(3):
        e = np.zeros(3, F32)
        e[i] = h
        g[:, i] = (fn(*(P + e).T) - fn(*(P - e).T)) / (2 * h)
    return g


# ----------------------------------------------------------------------------------------
# Mesh helpers
# ----------------------------------------------------------------------------------------
def mesh_from_arrays(name, verts, tris=None, quads=None, link=True):
    tris = np.zeros((0, 3), np.int64) if tris is None else np.asarray(tris, np.int64)
    quads = np.zeros((0, 4), np.int64) if quads is None else np.asarray(quads, np.int64)
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(verts))
    me.vertices.foreach_set('co', np.asarray(verts, F32).ravel())
    loops = np.concatenate([tris.ravel(), quads.ravel()]).astype(np.int32)
    starts = np.concatenate([np.arange(len(tris)) * 3, len(tris) * 3 + np.arange(len(quads)) * 4]).astype(np.int32)
    me.loops.add(len(loops))
    me.loops.foreach_set('vertex_index', loops)
    me.polygons.add(len(tris) + len(quads))
    me.polygons.foreach_set('loop_start', starts)
    me.update(calc_edges=True)
    me.validate(clean_customdata=False)
    o = bpy.data.objects.new(name, me)
    if link:
        bpy.context.scene.collection.objects.link(o)
    return o


def vdb_mesh(name, grid_arr, origin, vox, iso=0.0, adapt=0.0, flip=False):
    g = vdb.FloatGrid(1.0)
    g.copyFromArray(np.ascontiguousarray(grid_arr, F32))
    pts, tris, quads = g.convertToPolygons(iso, adapt)
    pts = pts.astype(F32) * vox + np.asarray(origin, F32)
    if flip:
        tris, quads = tris[:, ::-1], quads[:, ::-1]
    return mesh_from_arrays(name, pts, tris, quads)


def mesh_verts(o):
    v = np.empty(len(o.data.vertices) * 3, F32)
    o.data.vertices.foreach_get('co', v)
    return v.reshape(-1, 3)


def set_verts(o, v):
    o.data.vertices.foreach_set('co', np.asarray(v, F32).ravel())
    o.data.update()


def apply_modifiers(o):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = o.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
    old = o.data
    o.modifiers.clear()
    o.data = me
    if old.users == 0:
        bpy.data.meshes.remove(old)
    return o


def decimate_keep(o, target_tris, protect_faces, fallback=True):
    """Collapse-decimate while protecting the vertices of the given faces (vertex group weight 0)."""
    tri = tri_count(o)
    if tri <= target_tris:
        return o
    me = o.data
    keep = np.zeros(len(me.vertices), bool)
    lt = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('loop_total', lt)
    lv = np.empty(len(me.loops), np.int32)
    me.loops.foreach_get('vertex_index', lv)
    keep[lv[np.repeat(protect_faces, lt)]] = True
    g = o.vertex_groups.new(name='decimate_weight')
    g.add(np.where(~keep)[0].tolist(), 1.0, 'REPLACE')
    g.add(np.where(keep)[0].tolist(), 0.0, 'REPLACE')
    m = o.modifiers.new('decimate', 'DECIMATE')
    m.ratio = target_tris / tri
    m.use_collapse_triangulate = True
    m.vertex_group = g.name
    m.vertex_group_factor = 1.5
    apply_modifiers(o)
    o.vertex_groups.remove(o.vertex_groups[g.name])
    if fallback and tri_count(o) > 1.15 * target_tris:
        decimate(o, target_tris)
    bm = bmesh.new()   # collapses in thin walls can flip faces; the pieces are closed solids, so re-orient
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return o


def decimate(o, target_tris):
    tri = sum(len(p.vertices) - 2 for p in o.data.polygons)
    if tri <= target_tris:
        return o
    m = o.modifiers.new('decimate', 'DECIMATE')
    m.ratio = target_tris / tri
    m.use_collapse_triangulate = True
    return apply_modifiers(o)


def project(o, fn, iters=4):
    v = mesh_verts(o)
    for _ in range(iters):
        f = fn(*v.T)
        g = grad(fn, v)
        v = v - (f / np.maximum((g * g).sum(1), 1e-6))[:, None] * g
    set_verts(o, v)


def tri_count(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def boolean(target, operand, op='DIFFERENCE', solver='MANIFOLD'):
    m = target.modifiers.new('bool', 'BOOLEAN')
    m.operation = op
    m.solver = solver
    m.material_mode = 'TRANSFER'
    if isinstance(operand, bpy.types.Collection):
        m.operand_type = 'COLLECTION'
        m.collection = operand
    else:
        m.object = operand
    apply_modifiers(target)
    return target


def duplicate(o, name):
    c = o.copy()
    c.data = o.data.copy()
    c.name = name
    bpy.context.scene.collection.objects.link(c)
    return c


# ----------------------------------------------------------------------------------------
# Projection planes and gap prisms.
# ----------------------------------------------------------------------------------------
def plane_map(plane):
    if plane == 'side':
        return lambda u, v, w: (w, u, v)
    if plane == 'top':
        return lambda u, v, w: (u, v, w)
    if plane == 'front':
        return lambda u, v, w: (u, w, v)
    O, U, V, W = [np.array(a, float) for a in plane]
    return lambda u, v, w: tuple(O + u * U + v * V + w * W)


def offset_poly(P, d):
    """Grow a CCW polyline by d (negative shrinks)."""
    prev = P - np.roll(P, 1, axis=0)
    nxt = np.roll(P, -1, axis=0) - P
    n0 = np.stack([prev[:, 1], -prev[:, 0]], 1)
    n1 = np.stack([nxt[:, 1], -nxt[:, 0]], 1)
    n0 /= np.linalg.norm(n0, axis=1, keepdims=True) + 1e-12
    n1 /= np.linalg.norm(n1, axis=1, keepdims=True) + 1e-12
    nv = n0 + n1
    nv /= np.linalg.norm(nv, axis=1, keepdims=True) + 1e-12
    scale = 1 / np.maximum(0.35, (nv * n0).sum(1))
    return P + nv * (d * scale)[:, None]


def prism_mesh(name, poly, plane, w0, w1):
    f = plane_map(plane)
    n = len(poly)
    verts = [f(u, v, w0) for u, v in poly] + [f(u, v, w1) for u, v in poly]
    faces = [tuple(range(n))[::-1], tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return o


CUTTERS = bpy.data.collections.new('Cutters')
bpy.context.scene.collection.children.link(CUTTERS)


def region_solid(name, prisms, grow):
    """Intersection of extruded outlines, grown by `grow` metres in every outline plane."""
    objs = []
    for k, (pts, plane, w0, w1) in enumerate(prisms):
        _, poly = rounded(pts)
        if grow:
            poly = offset_poly(poly, grow)
        objs.append(prism_mesh('%s_p%d' % (name, k), poly, plane, w0, w1))
    base = objs[0]
    for other in objs[1:]:
        boolean(base, other, 'INTERSECT')
        bpy.data.objects.remove(other, do_unlink=True)
    base.name = name
    for c in list(base.users_collection):
        c.objects.unlink(base)
    CUTTERS.objects.link(base)
    base.hide_render = True
    return base


# ----------------------------------------------------------------------------------------
# Panel, glass, lamp and trim outlines (2D drawings projected onto the body).
# ----------------------------------------------------------------------------------------
def arc_pts(cy, cz, r, a0, a1, n=24):
    return [(cy + r * math.cos(math.radians(a0 + (a1 - a0) * k / n)),
             cz + r * math.sin(math.radians(a0 + (a1 - a0) * k / n)), 0.0) for k in range(n + 1)]


def mirror_x(pts):
    return [(-a, b, r) for a, b, r in pts]


DOOR_F = [(-0.885, 0.425, 0.02), (0.070, 0.425, 0.02), (0.050, 1.612, 0.03), (-0.119, 1.612, 0.05),
          (-0.905, 1.127, 0.03), (-0.932, 1.06, 0.02)]
GLASS_F = [(-0.850, 1.124, 0.012), (0.012, 1.124, 0.012), (-0.004, 1.572, 0.03), (-0.124, 1.572, 0.05)]
_rear_arc = arc_pts(AXLE_R, AXLE_Z, CLAD_R, 180 - 5.74, 112.08, 20)  # (0.878,0.425) -> (1.219,0.878)
DOOR_R = [(0.070, 0.425, 0.02)] + [(a, b, 0.0) for a, b, _ in _rear_arc] + \
         [(1.219, 1.600, 0.03), (0.050, 1.612, 0.03)]
GLASS_R = [(0.114, 1.124, 0.012), (1.172, 1.133, 0.012), (1.172, 1.566, 0.03), (0.094, 1.572, 0.03)]
QUARTER = [(1.300, 1.137, 0.02), (1.905, 1.172, 0.06), (1.745, 1.558, 0.05), (1.300, 1.565, 0.03)]
HOOD_TOP = [(-0.80, -0.985, 0.03), (0.80, -0.985, 0.03), (0.862, -2.0, 0.15), (0.72, -2.55, 0.0),
            (-0.72, -2.55, 0.0), (-0.862, -2.0, 0.15)]
HOOD_SIDE = [(-2.7, 0.975, 0), (-0.5, 0.975, 0), (-0.5, 1.5, 0), (-2.7, 1.5, 0)]
HEAD_R = [(0.372, 0.905, 0.02), (0.410, 0.966, 0.02), (0.890, 0.970, 0.04), (0.946, 0.930, 0.03),
          (0.905, 0.879, 0.02), (0.430, 0.881, 0.02)]
CENTER_BAR = [(-0.345, 0.892, 0.012), (0.345, 0.892, 0.012), (0.383, 0.961, 0.012), (-0.383, 0.961, 0.012)]
GRILLE = [(-0.52, 0.855, 0.05), (0.52, 0.855, 0.05), (0.60, 0.565, 0.07), (-0.60, 0.565, 0.07)]
INTAKE = [(-0.66, 0.372, 0.04), (0.66, 0.372, 0.04), (0.70, 0.470, 0.035), (-0.70, 0.470, 0.035)]
FOG_R = [(0.735, 0.505, 0.02), (0.880, 0.520, 0.03), (0.878, 0.600, 0.02), (0.718, 0.598, 0.02)]
SKID_F = [(-0.52, 0.18, 0.0), (0.52, 0.18, 0.0), (0.565, 0.348, 0.03), (-0.565, 0.348, 0.03)]
BUMPER_F = [(-2.8, 0.0, 0), (-1.80, 0.0, 0), (-1.80, 0.30, 0), (-1.935, 0.60, 0.02), (-2.05, 0.872, 0.02), (-2.8, 0.872, 0)]
CLAD_F = [(-2.8, 0.0, 0), (-1.80, 0.0, 0), (-1.80, 0.30, 0), (-1.965, 0.482, 0.02), (-2.8, 0.482, 0)]


def ARCH(wy):
    return arc_pts(wy, AXLE_Z, CLAD_R, -22, 202, 40) + arc_pts(wy, AXLE_Z, 0.36, 202, -22, 20)


ROCKER = [(AXLE_F + 0.25, 0.05, 0), (AXLE_R - 0.25, 0.05, 0), (AXLE_R - 0.25, 0.4205, 0), (AXLE_F + 0.25, 0.4205, 0)]
BUMPER_R = [(1.80, 0.0, 0), (2.8, 0.0, 0), (2.8, 0.795, 0), (2.05, 0.795, 0.02), (1.93, 0.60, 0.02), (1.80, 0.30, 0)]
CLAD_RR = [(1.80, 0.0, 0), (2.8, 0.0, 0), (2.8, 0.502, 0), (1.975, 0.502, 0.02), (1.80, 0.30, 0)]
SKID_R = [(-0.50, 0.18, 0.0), (0.50, 0.18, 0.0), (0.54, 0.400, 0.03), (-0.54, 0.400, 0.03)]
TAIL_R = [(0.716, 0.948, 0.02), (0.722, 1.103, 0.02), (0.925, 1.086, 0.03), (0.972, 0.99, 0.03),
          (0.935, 0.915, 0.02), (0.77, 0.906, 0.02)]
TAILGATE_REAR = mirror_half([(0.0, 0.802, 0), (0.578, 0.802, 0.03), (0.600, 0.930, 0.05), (0.700, 1.000, 0.02),
                             (0.700, 1.130, 0.02), (0.662, 1.400, 0.05), (0.620, 1.640, 0.03), (0.600, 1.90, 0.0),
                             (0.0, 1.90, 0)])
TAILGATE_SIDE = [(1.905, 1.95, 0), (2.8, 1.95, 0), (2.8, 0.70, 0), (2.10, 0.70, 0), (2.10, 1.30, 0), (1.905, 1.60, 0)]
GLASS_TG = [(-0.555, 1.597, 0.05), (0.555, 1.597, 0.05), (0.640, 1.168, 0.04), (-0.640, 1.168, 0.04)]
WS_V = np.array([0, 0.84, 0.518]) / np.linalg.norm([0, 0.84, 0.518])
WS_PLANE = ((0, -0.965, 1.128), (1, 0, 0), tuple(WS_V), tuple(np.cross((1, 0, 0), WS_V)))
WINDSHIELD = [(-0.800, 0.035, 0.04), (0.800, 0.035, 0.04), (0.648, 0.950, 0.07), (-0.648, 0.950, 0.07)]
SUNROOF = [(-0.50, -0.02, 0.09), (0.50, -0.02, 0.09), (0.48, 1.02, 0.09), (-0.48, 1.02, 0.09)]
FUEL = [(1.625, 0.935, 0.035), (1.795, 0.935, 0.035), (1.795, 1.048, 0.035), (1.625, 1.048, 0.035)]
R_SIDE, L_SIDE = (0.30, 1.3), (-1.3, -0.30)
FULL = (-1.3, 1.3)

# name: (prisms, role, extra). Pieces get shut-line gaps; glass/lens/holes are exact apertures.
REGIONS = {
    'door_fl': ([(DOOR_F, 'side', *L_SIDE)], 'piece', dict(minus=['glass_fl'])),
    'door_fr': ([(DOOR_F, 'side', *R_SIDE)], 'piece', dict(minus=['glass_fr'])),
    'door_rl': ([(DOOR_R, 'side', *L_SIDE)], 'piece', dict(minus=['glass_rl'])),
    'door_rr': ([(DOOR_R, 'side', *R_SIDE)], 'piece', dict(minus=['glass_rr'])),
    'hood': ([(HOOD_TOP, 'top', 0.85, 1.5), (HOOD_SIDE, 'side', *FULL)], 'piece', {}),
    'tailgate': ([(TAILGATE_REAR, 'front', 1.55, 2.8), (TAILGATE_SIDE, 'side', *FULL)], 'piece', dict(minus=['glass_tg'])),
    'fuel_flap': ([(FUEL, 'side', *R_SIDE)], 'piece', {}),
    'arch_fl': ([(ARCH(AXLE_F), 'side', -1.3, -0.55)], 'piece', {}),
    'arch_fr': ([(ARCH(AXLE_F), 'side', 0.55, 1.3)], 'piece', {}),
    'arch_rl': ([(ARCH(AXLE_R), 'side', -1.3, -0.55)], 'piece', {}),
    'arch_rr': ([(ARCH(AXLE_R), 'side', 0.55, 1.3)], 'piece', {}),
    'rocker_l': ([(ROCKER, 'side', -1.3, -0.50)], 'piece', dict(minus=['arch_fl', 'arch_rl'])),
    'rocker_r': ([(ROCKER, 'side', 0.50, 1.3)], 'piece', dict(minus=['arch_fr', 'arch_rr'])),
    'bumper_f': ([(BUMPER_F, 'side', *FULL)], 'piece',
                 dict(minus=['arch_fl', 'arch_fr', 'clad_f', 'skid_f', 'grille', 'intake', 'fog_l', 'fog_r'])),
    'clad_f': ([(CLAD_F, 'side', *FULL)], 'piece', dict(minus=['arch_fl', 'arch_fr', 'skid_f', 'intake'])),
    'skid_f': ([(SKID_F, 'front', -2.8, -1.95)], 'piece', {}),
    'bumper_r': ([(BUMPER_R, 'side', *FULL)], 'piece', dict(minus=['arch_rl', 'arch_rr', 'clad_r', 'skid_r'])),
    'clad_r': ([(CLAD_RR, 'side', *FULL)], 'piece', dict(minus=['arch_rl', 'arch_rr', 'skid_r'])),
    'skid_r': ([(SKID_R, 'front', 1.95, 2.8)], 'piece', {}),
    'center_bar': ([(CENTER_BAR, 'front', -2.8, -2.0)], 'piece', {}),
    'glass_fl': ([(GLASS_F, 'side', *L_SIDE)], 'glass', {}),
    'glass_fr': ([(GLASS_F, 'side', *R_SIDE)], 'glass', {}),
    'glass_rl': ([(GLASS_R, 'side', *L_SIDE)], 'glass', {}),
    'glass_rr': ([(GLASS_R, 'side', *R_SIDE)], 'glass', {}),
    'glass_ql': ([(QUARTER, 'side', *L_SIDE)], 'glass', {}),
    'glass_qr': ([(QUARTER, 'side', *R_SIDE)], 'glass', {}),
    'glass_tg': ([(GLASS_TG, 'front', 1.85, 2.8)], 'glass', {}),
    'glass_ws': ([(WINDSHIELD, WS_PLANE, -0.2, 0.2)], 'glass', {}),
    'glass_sr': ([(SUNROOF, 'top', 1.5, 1.95)], 'glass', {}),
    'head_l': ([(mirror_x(HEAD_R), 'front', -2.8, -1.85)], 'lens', {}),
    'head_r': ([(HEAD_R, 'front', -2.8, -1.85)], 'lens', {}),
    'tail_l': ([(mirror_x(TAIL_R), 'front', 2.16, 2.8)], 'lens', {}),
    'tail_r': ([(TAIL_R, 'front', 2.16, 2.8)], 'lens', {}),
    'grille': ([(GRILLE, 'front', -2.8, -2.0)], 'hole', {}),
    'intake': ([(INTAKE, 'front', -2.8, -2.0)], 'hole', {}),
    'fog_l': ([(mirror_x(FOG_R), 'front', -2.8, -2.0)], 'hole', {}),
    'fog_r': ([(FOG_R, 'front', -2.8, -2.0)], 'hole', {}),
}


def sample_grid(fn, lo, hi, vox, symmetric=False):
    """Evaluate fn on a regular grid; symmetric fields are evaluated for x>=0 and mirrored."""
    ys = np.arange(lo[1], hi[1] + vox, vox, dtype=F32)
    zs = np.arange(lo[2], hi[2] + vox, vox, dtype=F32)
    if symmetric:
        nh = int(math.ceil(hi[0] / vox))
        xs = (np.arange(nh + 1) * vox).astype(F32)
    else:
        xs = np.arange(lo[0], hi[0] + vox, vox, dtype=F32)
    out = np.empty((len(xs), len(ys), len(zs)), F32)
    for i0 in range(0, len(xs), 16):
        out[i0:i0 + 16] = fn(xs[i0:i0 + 16, None, None], ys[None, :, None], zs[None, None, :])
    if symmetric:
        return np.concatenate([out[:0:-1], out], axis=0), (-xs[-1], ys[0], zs[0])
    return out, (xs[0], ys[0], zs[0])


def orient(o, fn, outward=True):
    me = o.data
    n = np.empty(len(me.polygons) * 3, F32)
    c = np.empty(len(me.polygons) * 3, F32)
    me.polygons.foreach_get('normal', n)
    me.polygons.foreach_get('center', c)
    n, c = n.reshape(-1, 3), c.reshape(-1, 3)
    idx = np.linspace(0, len(n) - 1, min(4000, len(n))).astype(int)
    s = (grad(fn, c[idx]) * n[idx]).sum(1).mean()
    if (s < 0) == outward:
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
        bm.to_mesh(me)
        bm.free()
        me.update()


def sdf_object(name, fn, lo, hi, vox, target, symmetric=False, adapt=0.05):
    arr, origin = sample_grid(fn, lo, hi, vox, symmetric)
    o = vdb_mesh(name, arr, origin, vox, 0.0, adapt)
    del arr
    orient(o, fn, True)
    decimate(o, max(150, int(target * DETAIL)) if target > 300 else target)
    project(o, fn)
    return o


def join(objs, name=None):
    objs = [o for o in objs if o]
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=objs[0], selected_editable_objects=objs, selected_objects=objs):
            bpy.ops.object.join()
    if name:
        objs[0].name = name
    return objs[0]


def build_body():
    lo, hi = (-1.06, -2.47, 0.17), (1.06, 2.49, 1.80)
    arr, origin = sample_grid(body_sdf, lo, hi, VOX, symmetric=True)
    log('body grid', arr.shape)
    outer = vdb_mesh('Shell_Outer', arr, origin, VOX, 0.0, 0.02)
    skin_in = vdb_mesh('Skin_Inner', arr, origin, VOX, -0.005, 0.1)
    tgrid, _ = sample_grid(shell_t, lo, hi, VOX, symmetric=True)
    arr += tgrid
    del tgrid
    inner = vdb_mesh('Shell_Inner', arr, origin, VOX, 0.0, 0.1)
    del arr
    log('vdb meshes', tri_count(outer), tri_count(inner), tri_count(skin_in))
    skin_fn = lambda x, y, z: body_sdf(x, y, z) + 0.005
    orient(outer, body_sdf, True)
    orient(inner, inner_sdf, False)
    orient(skin_in, skin_fn, False)
    decimate(outer, 40000 if not QUICK else 30000)
    decimate(inner, 9000 if not QUICK else 8000)
    decimate(skin_in, 26000 if not QUICK else 20000)
    project(outer, body_sdf)
    project(inner, inner_sdf)
    project(skin_in, skin_fn)
    log('decimated', tri_count(outer), tri_count(inner), tri_count(skin_in))
    skin = duplicate(outer, 'Skin')
    join([skin, skin_in])
    shell = join([outer, inner], 'Shell')
    return shell, skin


def cut_regions(shell, skin):
    solids = {}
    for name, (prisms, role, extra) in REGIONS.items():
        if role == 'piece':
            solids[name] = (region_solid(name + '_shrink', prisms, -GAP / 2), region_solid(name + '_grow', prisms, GAP / 2))
        else:
            solids[name] = (region_solid(name + '_shrink', prisms, -0.0012), region_solid(name + '_exact', prisms, 0.0))
    pieces = {}
    tmp = bpy.data.collections.new('TmpMinus')
    bpy.context.scene.collection.children.link(tmp)
    for name, (prisms, role, extra) in REGIONS.items():
        if role == 'hole':
            continue
        p = duplicate(skin if role in ('glass', 'lens') else shell, name)
        boolean(p, solids[name][0], 'INTERSECT')
        minus = extra.get('minus', [])
        if minus:
            for m in minus:
                tmp.objects.link(solids[m][1])
            boolean(p, tmp)
            for m in minus:
                tmp.objects.unlink(solids[m][1])
        pieces[name] = p
    for name in REGIONS:
        tmp.objects.link(solids[name][1])
    boolean(shell, tmp)
    for name in REGIONS:
        tmp.objects.unlink(solids[name][1])
    bpy.data.collections.remove(tmp)
    shell.name = 'Body_Shell'
    bpy.data.objects.remove(skin, do_unlink=True)
    log('cut pieces', len(pieces), 'body tris', tri_count(shell))
    return shell, pieces, solids


# ----------------------------------------------------------------------------------------
# Materials (glTF-friendly Principled setups; textures are added by the bake stage).
# ----------------------------------------------------------------------------------------
MATS = {}


def material(name, color, rough=0.5, metal=0.0, coat=0.0, coat_rough=0.04, transmission=0.0, ior=1.5,
             emission=None, spec=0.5):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    p = m.node_tree.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value = (*color, 1)
    p.inputs['Roughness'].default_value = rough
    p.inputs['Metallic'].default_value = metal
    p.inputs['IOR'].default_value = ior
    p.inputs['Specular IOR Level'].default_value = spec
    p.inputs['Coat Weight'].default_value = coat
    p.inputs['Coat Roughness'].default_value = coat_rough
    p.inputs['Transmission Weight'].default_value = transmission
    if emission:
        p.inputs['Emission Color'].default_value = (*emission, 1)
        p.inputs['Emission Strength'].default_value = 0.0
    m.diffuse_color = (*color, 1)
    MATS[name] = m
    return m


PAINT_RGB = (0.060, 0.074, 0.066)   # "Fjell Moss" dark green-grey metallic (tintable)
material('Paint', PAINT_RGB, 0.30, 0.72, coat=1.0, coat_rough=0.025)
material('Trim_GlossBlack', (0.006, 0.007, 0.008), 0.12, 0.0, coat=1.0, coat_rough=0.02)
material('Plastic_Textured', (0.016, 0.017, 0.018), 0.60)
material('Metal_SatinAlloy', (0.52, 0.54, 0.56), 0.40, 1.0)
material('Metal_Chrome', (0.80, 0.81, 0.82), 0.06, 1.0)
material('Wheel_Alloy', (0.30, 0.31, 0.32), 0.40, 1.0, coat=0.35, coat_rough=0.12)
material('Rubber_Tire', (0.011, 0.011, 0.012), 0.66)
material('Metal_Brake', (0.11, 0.112, 0.115), 0.52, 0.85)
material('Glass_Tinted', (0.30, 0.34, 0.34), 0.02, 0.0, transmission=1.0, ior=1.52)
material('Lens_Clear', (0.95, 0.96, 0.97), 0.01, 0.0, transmission=1.0, ior=1.49)
material('Lens_Red', (0.70, 0.02, 0.02), 0.03, 0.0, transmission=1.0, ior=1.49)
material('Lamp_LED_Head', (0.90, 0.93, 1.0), 0.2, 0.0, emission=(0.92, 0.95, 1.0))
material('Lamp_LED_Tail', (0.35, 0.01, 0.01), 0.3, 0.0, emission=(1.0, 0.02, 0.01))
material('Lamp_LED_Brake', (0.40, 0.01, 0.01), 0.3, 0.0, emission=(1.0, 0.01, 0.005))
material('Lamp_LED_Reverse', (0.80, 0.80, 0.80), 0.25, 0.0, emission=(1.0, 1.0, 1.0))
material('Lamp_LED_Indicator', (0.75, 0.33, 0.02), 0.3, 0.0, emission=(1.0, 0.42, 0.02))
material('Leather', (0.085, 0.048, 0.030), 0.45)
material('Interior_Plastic', (0.030, 0.031, 0.033), 0.58)
material('Carpet', (0.018, 0.018, 0.019), 0.95)
material('Headliner', (0.36, 0.35, 0.33), 0.80)   # also milky reservoirs / lamp diffusers
material('Display', (0.004, 0.006, 0.008), 0.15, 0.0, emission=(1, 1, 1))
material('Cavity_Black', (0.006, 0.006, 0.007), 0.7)
material('__cargo_volume', (0.2, 0.8, 0.2), 1.0)


def set_mats(o, names):
    """Make o's material slots exactly `names` (in order), remapping existing indices by name."""
    me = o.data
    old = [m.name if m else '' for m in me.materials]
    idx = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('material_index', idx)
    me.materials.clear()
    for n in names:
        me.materials.append(MATS[n])
    remap = np.array([names.index(n) if n in names else 0 for n in old] or [0], np.int32)
    me.polygons.foreach_set('material_index', remap[np.clip(idx, 0, len(remap) - 1)])


def face_data(o):
    me = o.data
    n = len(me.polygons)
    c = np.empty(n * 3, F32)
    nn = np.empty(n * 3, F32)
    me.polygons.foreach_get('center', c)
    me.polygons.foreach_get('normal', nn)
    mi = np.empty(n, np.int32)
    me.polygons.foreach_get('material_index', mi)
    return c.reshape(-1, 3), nn.reshape(-1, 3), mi


def classify(o, skin=False):
    """0 = outer skin, 1 = inner skin, 2 = cut rim, per face."""
    C, N, _ = face_data(o)
    g = grad(body_sdf, C)
    g /= np.linalg.norm(g, axis=1, keepdims=True) + 1e-9
    d = (g * N).sum(1)
    cls = np.full(len(C), 2, np.int8)
    b = body_sdf(*C.T)
    inner_val = (b + 0.005) if skin else inner_sdf(*C.T)
    # Decimated chords sit a few mm off the surface and thin walls can flip a face, so classify by which
    # surface a face lies on (and |alignment|), not by its winding.
    near_outer = (np.abs(b) <= np.abs(inner_val)) | skin
    cls[(d > 0.55) & (np.abs(b) < 0.016) & near_outer] = 0
    cls[(d < -0.35) & (np.abs(inner_val) < 0.016) & (~near_outer | skin)] = 1
    return cls, C, N


def analytic_normals(o, cls, skin=False):
    me = o.data
    V = mesh_verts(o)
    gb = grad(body_sdf, V)
    gb /= np.linalg.norm(gb, axis=1, keepdims=True) + 1e-9
    gi = gb if skin else grad(inner_sdf, V)
    gi = gi / (np.linalg.norm(gi, axis=1, keepdims=True) + 1e-9)
    nl = len(me.loops)
    lv = np.empty(nl, np.int32)
    me.loops.foreach_get('vertex_index', lv)
    ls = np.empty(len(me.polygons), np.int32)
    lt = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('loop_start', ls)
    me.polygons.foreach_get('loop_total', lt)
    fidx = np.repeat(np.arange(len(me.polygons)), lt)
    _, FN, _ = face_data(o)
    out = FN[fidx].copy()
    c = cls[fidx]
    out[c == 0] = gb[lv[c == 0]]
    out[c == 1] = -gi[lv[c == 1]]
    me.normals_split_custom_set(out.tolist())


def assign(o, names, cls, C, N, rule):
    """rule(cls, C, N, current_names) -> array of material names per face (or None to keep)."""
    me = o.data
    _, _, mi = face_data(o)
    cur = np.array([me.materials[i].name if i < len(me.materials) and me.materials[i] else names[0] for i in mi], object)
    new = rule(cls, C, N, cur)
    allnames = list(dict.fromkeys(list(new)))
    set_mats(o, allnames)
    lookup = {n: i for i, n in enumerate(allnames)}
    me.polygons.foreach_set('material_index', np.array([lookup[n] for n in new], np.int32))


def wheel_r(C):
    best = np.full(len(C), 9.0, F32)
    for wy, _ in WHEELS:
        best = np.minimum(best, np.hypot(C[:, 1] - wy, C[:, 2] - AXLE_Z))
    return best


def body_rule(kind):
    def rule(cls, C, N, cur):
        out = cur.copy()
        x, y, z = C.T
        ax = np.abs(x)
        outer, inner = cls == 0, cls == 1
        rim = cls == 2
        if kind == 'body':
            out[outer] = 'Paint'
            cowl = outer & (y > -1.0) & (y < -0.86) & (z > 1.06) & (ax < 0.84)
            out[cowl] = 'Plastic_Textured'
            cpil = outer & (y > 1.205) & (y < 1.315) & (z > 1.118) & (z < 1.60)
            out[cpil] = 'Trim_GlossBlack'
            out[outer & (z < 0.31) & (N[:, 2] < -0.5)] = 'Cavity_Black'
            out[(outer | inner) & (wheel_r(C) < 0.462) & (ax > 0.5)] = 'Cavity_Black'
            out[inner] = np.where(y[inner] < -1.08, np.where(z[inner] > 0.62, 'Paint', 'Cavity_Black'),
                                  np.where(z[inner] > 1.47, 'Headliner', 'Interior_Plastic'))
            out[rim & (cur == 'Paint')] = 'Paint'
        elif kind == 'door':
            out[outer] = np.where(z[outer] > 1.118, 'Trim_GlossBlack', 'Paint')
            out[inner] = 'Interior_Plastic'
        elif kind == 'hood':
            out[outer] = 'Paint'
            out[inner] = 'Cavity_Black'
        elif kind == 'tailgate':
            out[outer] = 'Paint'
            out[inner] = 'Interior_Plastic'
        elif kind == 'paint':
            out[outer] = 'Paint'
            out[inner] = 'Cavity_Black'
        elif kind == 'clad':
            out[:] = 'Plastic_Textured'
            out[(wheel_r(C) < 0.462) | inner] = 'Cavity_Black'
        elif kind == 'skid':
            out[:] = 'Metal_SatinAlloy'
            out[inner] = 'Cavity_Black'
        elif kind == 'gloss':
            out[:] = 'Trim_GlossBlack'
        elif kind == 'glass':
            out[:] = 'Glass_Tinted'
        elif kind == 'lens_clear':
            out[:] = 'Lens_Clear'
        elif kind == 'lens_red':
            out[:] = 'Lens_Red'
        return out
    return rule


PIECE_KIND = {'door_fl': 'door', 'door_fr': 'door', 'door_rl': 'door', 'door_rr': 'door', 'hood': 'hood',
              'tailgate': 'tailgate', 'fuel_flap': 'paint', 'bumper_f': 'paint', 'bumper_r': 'paint',
              'arch_fl': 'clad', 'arch_fr': 'clad', 'arch_rl': 'clad', 'arch_rr': 'clad', 'rocker_l': 'clad',
              'rocker_r': 'clad', 'clad_f': 'clad', 'clad_r': 'clad', 'skid_f': 'skid', 'skid_r': 'skid',
              'center_bar': 'gloss', 'head_l': 'lens_clear', 'head_r': 'lens_clear', 'tail_l': 'lens_red',
              'tail_r': 'lens_red'}


PIECE_CAP = {'arch_fl': 3000, 'arch_fr': 3000, 'arch_rl': 3000, 'arch_rr': 3000, 'rocker_l': 1200, 'rocker_r': 1200,
             'clad_f': 3000, 'clad_r': 2600, 'bumper_f': 4600, 'door_fl': 4800, 'door_fr': 4800,
             'door_rl': 3800, 'door_rr': 3800, 'tailgate': 4400, 'body': 30000, 'center_bar': 900, 'skid_f': 600, 'skid_r': 600,
             'head_l': 2400, 'head_r': 2400, 'tail_l': 1800, 'tail_r': 1800}   # bumper_r: thin wall, never collapsed


def finish_shell_piece(o, kind, name=None):
    skin = kind in ('glass', 'lens_clear', 'lens_red')
    cap = PIECE_CAP.get(name or kind, 900 if kind == 'glass' else None)
    if cap and not QUICK:
        decimate_keep(o, cap, classify(o, skin)[0] == 2, fallback=not skin)
    o['shell_skin'] = skin
    cls, C, N = classify(o, skin)
    assign(o, ['Paint'], cls, C, N, body_rule(kind))
    analytic_normals(o, cls, skin)
    RENORMAL[o.as_pointer()] = lambda ob, s=skin: analytic_normals(ob, classify(ob, s)[0], s)


# ----------------------------------------------------------------------------------------
# Studio (render only, never exported)
# ----------------------------------------------------------------------------------------
def setup_studio():
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    try:
        prefs.compute_device_type = 'OPTIX'
        prefs.get_devices()
        for d in prefs.devices:
            d.use = d.type != 'CPU'
        scene.cycles.device = 'GPU'
    except Exception as e:
        log('GPU unavailable', e)
    scene.cycles.samples = 40 if QUICK else 160
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 10
    scene.cycles.transmission_bounces = 10
    scene.cycles.glossy_bounces = 6
    scene.render.resolution_x = 1280 if QUICK else 1800
    scene.render.resolution_y = 800 if QUICK else 1125
    scene.render.image_settings.file_format = 'PNG'
    scene.view_settings.view_transform = 'AgX'
    try:
        scene.view_settings.look = 'AgX - Medium High Contrast'
    except Exception:
        pass
    studio = bpy.data.collections.new('Studio_RenderOnly')
    scene.collection.children.link(studio)
    world = bpy.data.worlds.new('Studio_World')
    scene.world = world
    world.use_nodes = True
    nt = world.node_tree
    bg = nt.nodes['Background']
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    nt.links.new(sep.outputs['Z'], ramp.inputs[0])
    ramp.color_ramp.elements[0].position = 0.42
    ramp.color_ramp.elements[0].color = (0.035, 0.036, 0.038, 1)
    ramp.color_ramp.elements[1].position = 0.75
    ramp.color_ramp.elements[1].color = (0.55, 0.57, 0.60, 1)
    nt.links.new(ramp.outputs['Color'], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = 0.55
    fm = bpy.data.materials.new('Studio_Floor')
    fm.use_nodes = True
    p = fm.node_tree.nodes['Principled BSDF']
    p.inputs['Base Color'].default_value = (0.11, 0.11, 0.115, 1)
    p.inputs['Roughness'].default_value = 0.42
    bpy.ops.mesh.primitive_plane_add(size=80, location=(0, 0, 0))
    floor = bpy.context.object
    floor.name = 'Studio_Floor'
    floor.data.materials.append(fm)
    for c in list(floor.users_collection):
        c.objects.unlink(floor)
    studio.objects.link(floor)

    def light(name, loc, energy, sx, sy, color=(1, 1, 1), target=(0, 0, 0.6)):
        d = bpy.data.lights.new(name, 'AREA')
        d.energy, d.shape, d.size, d.size_y, d.color = energy, 'RECTANGLE', sx, sy, color
        o = bpy.data.objects.new(name, d)
        studio.objects.link(o)
        o.location = loc
        o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
        return o
    light('Key_Overhead', (0, 0, 6.5), 1300, 3.0, 8.0, (1, 0.98, 0.95), (0, 0, 0))
    light('Strip_Left', (-5.5, -1.0, 2.4), 800, 0.8, 7.0, (0.92, 0.96, 1.0))
    light('Strip_Right', (5.5, 1.0, 2.4), 800, 0.8, 7.0, (1.0, 0.95, 0.9))
    light('Rim_Back', (0, 7.5, 3.2), 700, 6.0, 1.5, (0.9, 0.95, 1.0))
    light('Fill_Front', (-1.5, -8, 2.0), 350, 5.0, 2.0)
    cam = bpy.data.objects.new('Camera', bpy.data.cameras.new('Camera'))
    studio.objects.link(cam)
    scene.camera = cam
    return studio, cam


def shoot(cam, name, loc, target, lens=50, frame=1):
    scene = bpy.context.scene
    scene.frame_set(frame)
    cam.location = loc
    cam.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    cam.data.lens = lens
    cam.data.clip_start = 0.02
    scene.render.filepath = name
    bpy.ops.render.render(write_still=True)
    log('render', name)


def stage_shots(tag, shots=None):
    """Debug renders into the scratch folder for intermediate build stages."""
    for c in (CUTTERS,):
        c.hide_render = True
        for o in c.objects:
            o.hide_render = True
    studio, cam = setup_studio()
    shots = shots or [('front', (-5.6, -6.4, 2.3), (0, -0.3, 0.75), 55), ('rear', (5.2, 6.6, 2.6), (0, 0.3, 0.8), 55),
                      ('side', (-11.0, 0, 1.0), (0, 0, 0.85), 50)]
    for nm, loc, tgt, lens in shots:
        shoot(cam, os.path.join(SCRATCH, '%s_%s.png' % (tag, nm)), loc, tgt, lens)


# ----------------------------------------------------------------------------------------
# Build
# ----------------------------------------------------------------------------------------
shell, skin = build_body()
body_mesh, pieces, solids = cut_regions(shell, skin)
finish_shell_piece(body_mesh, 'body', 'body')
for _name, _o in pieces.items():
    finish_shell_piece(_o, PIECE_KIND.get(_name, 'glass'), _name)
log('shell pieces finished')
if STAGE == 'body':
    CUTTERS.hide_render = True
    for o in CUTTERS.objects:
        o.hide_render = True
        o.hide_viewport = True
    studio, cam = setup_studio()
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(SCRATCH, 'stage_body.blend'))
    shoot(cam, os.path.join(SCRATCH, 'body_front.png'), (-5.6, -6.4, 2.3), (0, -0.3, 0.75), 55)
    shoot(cam, os.path.join(SCRATCH, 'body_rear.png'), (5.2, 6.6, 2.6), (0, 0.3, 0.8), 55)
    shoot(cam, os.path.join(SCRATCH, 'body_side.png'), (-11.0, 0, 1.0), (0, 0, 0.85), 50)
    sys.exit(0)


# ----------------------------------------------------------------------------------------
# SDF primitives for components (all numpy, broadcastable)
# ----------------------------------------------------------------------------------------
def sd_box(x, y, z, c, h, r=0.0):
    qx = np.abs(x - c[0]) - h[0] + r
    qy = np.abs(y - c[1]) - h[1] + r
    qz = np.abs(z - c[2]) - h[2] + r
    out = np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qy, 0) ** 2 + np.maximum(qz, 0) ** 2)
    return out + np.minimum(np.maximum(np.maximum(qx, qy), qz), 0) - r


def sd_capsule(x, y, z, a, b, r):
    a, b = np.asarray(a, F32), np.asarray(b, F32)
    ba = b - a
    px, py, pz = x - a[0], y - a[1], z - a[2]
    h = np.clip((px * ba[0] + py * ba[1] + pz * ba[2]) / float(ba @ ba), 0, 1)
    return np.sqrt((px - ba[0] * h) ** 2 + (py - ba[1] * h) ** 2 + (pz - ba[2] * h) ** 2) - r


def sd_cyl(u, v, w, r, h):
    """Cylinder with axis along w (centred at 0), radius r, half length h; u,v radial coords."""
    d0 = np.hypot(u, v) - r
    d1 = np.abs(w) - h
    return np.minimum(np.maximum(d0, d1), 0) + np.hypot(np.maximum(d0, 0), np.maximum(d1, 0))


def sd_torus(u, v, w, R, r):
    """Torus around axis w."""
    return np.hypot(np.hypot(u, v) - R, w) - r


def rot2(a, b, ang):
    c, s = math.cos(ang), math.sin(ang)
    return a * c - b * s, a * s + b * c


def sdf_normals(o, fn, sharp_deg=38.0):
    me = o.data
    V = mesh_verts(o)
    g = grad(fn, V, 0.0015)
    g /= np.linalg.norm(g, axis=1, keepdims=True) + 1e-9
    lv = np.empty(len(me.loops), np.int32)
    me.loops.foreach_get('vertex_index', lv)
    lt = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('loop_total', lt)
    fidx = np.repeat(np.arange(len(me.polygons)), lt)
    _, FN, _ = face_data(o)
    vn = g[lv]
    fn_ = FN[fidx]
    bad = (vn * fn_).sum(1) < math.cos(math.radians(sharp_deg))
    vn[bad] = fn_[bad]
    me.normals_split_custom_set(vn.tolist())


def box_uv(o, scale=1.0, layer='UVMap'):
    """Deterministic box projection in metres * scale (for tiling detail maps)."""
    me = o.data
    if layer not in me.uv_layers:
        me.uv_layers.new(name=layer)
    V = mesh_verts(o)
    lv = np.empty(len(me.loops), np.int32)
    me.loops.foreach_get('vertex_index', lv)
    lt = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('loop_total', lt)
    fidx = np.repeat(np.arange(len(me.polygons)), lt)
    _, FN, _ = face_data(o)
    n = np.abs(FN[fidx])
    p = V[lv]
    ax = n.argmax(1)
    u = np.where(ax == 0, p[:, 1], p[:, 0])
    v = np.where(ax == 2, p[:, 1], p[:, 2])
    uv = np.stack([u, v], 1) * scale
    me.uv_layers[layer].data.foreach_set('uv', uv.astype(F32).ravel())


PART_LIST = []   # (object, parent_name) for everything that becomes runtime geometry


def sdf_part(name, fn, lo, hi, vox, target, mat, parent='Body', sharp=38.0, adapt=0.03, uvscale=1.0, mirror=False):
    o = sdf_object(name, fn, lo, hi, vox, target, adapt=adapt)
    if mirror:
        m = duplicate(o, name + '_mirror')
        V = mesh_verts(m)
        V[:, 0] *= -1
        set_verts(m, V)
        bm = bmesh.new()
        bm.from_mesh(m.data)
        bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
        bm.to_mesh(m.data)
        bm.free()
        m.data.update()
        fnm = lambda x, y, z: fn(-x, y, z)
        sdf_normals(m, fnm, sharp)
        RENORMAL[m.as_pointer()] = lambda ob: sdf_normals(ob, fnm, sharp)
    sdf_normals(o, fn, sharp)
    RENORMAL[o.as_pointer()] = lambda ob: sdf_normals(ob, fn, sharp)
    objs = [o] + ([m] if mirror else [])
    for ob in objs:
        if isinstance(mat, str):
            set_mats(ob, [mat])
        box_uv(ob, uvscale)
        PART_LIST.append((ob, parent))
    return objs


def sdf_multi(name, fn, lo, hi, vox, target, rule, parent='Body', sharp=38.0, adapt=0.03, uvscale=1.0):
    """One SDF mesh whose faces get materials from rule(C, N) -> names."""
    o = sdf_object(name, fn, lo, hi, vox, target, adapt=adapt)
    sdf_normals(o, fn, sharp)
    RENORMAL[o.as_pointer()] = lambda ob: sdf_normals(ob, fn, sharp)
    C, N, _ = face_data(o)
    names = rule(C, N)
    allnames = list(dict.fromkeys(list(names)))
    set_mats(o, allnames)
    lk = {n: i for i, n in enumerate(allnames)}
    o.data.polygons.foreach_set('material_index', np.array([lk[n] for n in names], np.int32))
    box_uv(o, uvscale)
    PART_LIST.append((o, parent))
    return o


def prim(name, kind, mat, parent='Body', loc=(0, 0, 0), rot=(0, 0, 0), size=(1, 1, 1), bevel=0.0, seg=2, **kw):
    """Small bevelled primitives (boxes/cylinders) with weighted normals."""
    if kind == 'box':
        bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
        o = bpy.context.object
        o.scale = size
    elif kind == 'cyl':
        bpy.ops.mesh.primitive_cylinder_add(vertices=kw.get('verts', 24), radius=1, depth=1, location=loc, rotation=rot)
        o = bpy.context.object
        o.scale = size
    elif kind == 'sphere':
        bpy.ops.mesh.primitive_uv_sphere_add(segments=kw.get('verts', 20), ring_count=kw.get('rings', 10), radius=1, location=loc, rotation=rot)
        o = bpy.context.object
        o.scale = size
    elif kind == 'torus':
        bpy.ops.mesh.primitive_torus_add(major_segments=kw.get('verts', 32), minor_segments=kw.get('minor', 8),
                                         major_radius=size[0], minor_radius=size[1], location=loc, rotation=rot)
        o = bpy.context.object
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    o.name = name
    if bevel:
        b = o.modifiers.new('bevel', 'BEVEL')
        b.width = bevel
        b.segments = seg
        b.limit_method = 'ANGLE'
        w = o.modifiers.new('wn', 'WEIGHTED_NORMAL')
        w.keep_sharp = True
    for f in o.data.polygons:
        f.use_smooth = True
    if kind in ('cyl', 'sphere', 'torus') and not bevel:
        w = o.modifiers.new('wn', 'WEIGHTED_NORMAL')
        w.keep_sharp = True
    apply_modifiers(o)
    set_mats(o, [mat])
    box_uv(o)
    PART_LIST.append((o, parent))
    return o


def ribbon(name, pts, width, mat, parent='Body', thick=0.003, up=(0, 0, 1)):
    """Flat strap (seat belts, cargo cover) following a polyline."""
    pts = [Vector(p) for p in pts]
    verts, faces = [], []
    for i, p in enumerate(pts):
        t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        side = t.cross(Vector(up))
        if side.length < 1e-4:
            side = t.cross(Vector((1, 0, 0)))
        side.normalize()
        nrm = side.cross(t).normalized()
        for s in (-1, 1):
            for k in (-1, 1):
                verts.append(p + side * s * width / 2 + nrm * k * thick / 2)
    n = len(pts)
    for i in range(n - 1):
        a, b = 4 * i, 4 * (i + 1)
        faces += [(a + 1, b + 1, b + 3, a + 3), (a + 0, a + 2, b + 2, b + 0), (a + 0, b + 0, b + 1, a + 1), (a + 2, a + 3, b + 3, b + 2)]
    faces += [(0, 1, 3, 2), (4 * (n - 1), 4 * (n - 1) + 2, 4 * (n - 1) + 3, 4 * (n - 1) + 1)]
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], faces)
    me.update()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    set_mats(o, [mat])
    box_uv(o)
    PART_LIST.append((o, parent))
    return o


def tube(name, pts, radius, mat, parent='Body', res=8, cyclic=False):
    c = bpy.data.curves.new(name, 'CURVE')
    c.dimensions = '3D'
    c.bevel_depth = radius
    c.bevel_resolution = max(1, res // 4)
    c.resolution_u = 6
    s = c.splines.new('POLY')
    s.points.add(len(pts) - 1)
    for p, co in zip(s.points, pts):
        p.co = (*co, 1)
    s.use_cyclic_u = cyclic
    o = bpy.data.objects.new(name, c)
    bpy.context.scene.collection.objects.link(o)
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
    bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.curves.remove(c)
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    for f in me.polygons:
        f.use_smooth = True
    set_mats(o, [mat])
    box_uv(o)
    PART_LIST.append((o, parent))
    return o


def surface_x(fn, y, z, side=1, lo=0.2, hi=1.15):
    """x where fn crosses zero going outward along +-x at (y, z) (bisection, scalar)."""
    a, b = lo, hi
    for _ in range(40):
        m = 0.5 * (a + b)
        if fn(np.array([side * m], F32), np.array([y], F32), np.array([z], F32))[0] < 0:
            a = m
        else:
            b = m
    return side * 0.5 * (a + b)


def surface_z(fn, x, y, lo=0.2, hi=2.0):
    a, b = lo, hi
    for _ in range(40):
        m = 0.5 * (a + b)
        if fn(np.array([x], F32), np.array([y], F32), np.array([m], F32))[0] < 0:
            a = m
        else:
            b = m
    return 0.5 * (a + b)


def surface_y(fn, x, z, side=-1, lo=1.5, hi=2.6):
    a, b = lo, hi
    for _ in range(40):
        m = 0.5 * (a + b)
        if fn(np.array([x], F32), np.array([side * m], F32), np.array([z], F32))[0] < 0:
            a = m
        else:
            b = m
    return side * 0.5 * (a + b)


# ----------------------------------------------------------------------------------------
# Hierarchy and hinge pivots (Blender coordinates)
# ----------------------------------------------------------------------------------------
def empty(name, loc=(0, 0, 0), parent=None, size=0.1):
    o = bpy.data.objects.new(name, None)
    o.empty_display_size = size
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    if parent:
        o.parent = parent
    return o


ROOTOBJ = empty('Halden_SUV')
ROOTOBJ['asset_id'] = ASSET
ROOTOBJ['vehicle_schema'] = 2
ROOTOBJ['license'] = 'MIT - original procedural geometry and materials (scripts/car_halden_suv.py)'
BODY = empty('Body', parent=ROOTOBJ)
_sx_f = surface_x(body_sdf, -0.93, 0.80, -1)
_sx_r = surface_x(body_sdf, 0.052, 0.80, -1)
PIVOTS = {
    'Door_FL': (_sx_f, -0.930, 0.80), 'Door_FR': (-_sx_f, -0.930, 0.80),
    'Door_RL': (_sx_r, 0.052, 0.80), 'Door_RR': (-_sx_r, 0.052, 0.80),
    'Hood': (0.0, -0.992, surface_z(body_sdf, 0.0, -0.99) - 0.012),
    'Tailgate': (0.0, 1.908, surface_z(body_sdf, 0.0, 1.908) - 0.010),
    'FuelFlap': (surface_x(body_sdf, 1.627, 0.99, 1), 1.627, 0.99),
}
PIVOT = {n: empty(n, loc, BODY, 0.15) for n, loc in PIVOTS.items()}
PIVOT['Body'] = BODY
# part id -> (node, kind, side, blender axis, open angle (glTF sign), seconds, lockable)
PART_DEFS = {
    'door_fl': ('Door_FL', 'door', 'left', 'Z', 1.15, 0.9, True),
    'door_fr': ('Door_FR', 'door', 'right', 'Z', -1.15, 0.9, True),
    'door_rl': ('Door_RL', 'door', 'left', 'Z', 1.18, 0.9, True),
    'door_rr': ('Door_RR', 'door', 'right', 'Z', -1.18, 0.9, True),
    'hood': ('Hood', 'hood', 'front', 'X', -1.0, 1.4, False),
    'tailgate': ('Tailgate', 'tailgate', 'rear', 'X', 1.30, 4.5, True),
    'fuel_flap': ('FuelFlap', 'fuel_flap', 'right', 'Z', -1.40, 0.5, True),
}
PIECE_PARENT = {'door_fl': 'Door_FL', 'door_fr': 'Door_FR', 'door_rl': 'Door_RL', 'door_rr': 'Door_RR',
                'glass_fl': 'Door_FL', 'glass_fr': 'Door_FR', 'glass_rl': 'Door_RL', 'glass_rr': 'Door_RR',
                'hood': 'Hood', 'tailgate': 'Tailgate', 'glass_tg': 'Tailgate', 'fuel_flap': 'FuelFlap'}
GLASS_NAMES = {'glass_fl': 'Glass_Door_FL', 'glass_fr': 'Glass_Door_FR', 'glass_rl': 'Glass_Door_RL',
               'glass_rr': 'Glass_Door_RR', 'glass_ql': 'Glass_Quarter_L', 'glass_qr': 'Glass_Quarter_R',
               'glass_tg': 'Glass_Tailgate', 'glass_ws': 'Glass_Windshield', 'glass_sr': 'Glass_Sunroof'}
GLASS_OBJS = []
LENS_OBJS = {}
for _name, _o in pieces.items():
    box_uv(_o, 1.0)
    if _name in GLASS_NAMES:
        _o.name = GLASS_NAMES[_name]
        GLASS_OBJS.append((_o, PIECE_PARENT.get(_name, 'Body')))
    elif _name.startswith(('head_', 'tail_')):
        LENS_OBJS[_name] = _o
        PART_LIST.append((_o, 'Body'))
    else:
        PART_LIST.append((_o, PIECE_PARENT.get(_name, 'Body')))
box_uv(body_mesh, 1.0)
PART_LIST.append((body_mesh, 'Body'))
log('pivots', {k: tuple(round(c, 3) for c in v) for k, v in PIVOTS.items()})


# ----------------------------------------------------------------------------------------
# Wheels: 18" twin-spoke alloys, 235/60 R18 all-season tyres, vented discs, calipers
# ----------------------------------------------------------------------------------------
def lathe(name, prof, segs, mat, u_flip=False, link=True, weld=False):
    """Revolve (x, r) profile around the X axis. UV u = angle, v = profile arc length."""
    prof = np.asarray(prof, float)
    L = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(prof, axis=0), axis=1))])
    vcoord = L / L[-1]
    verts, uvs, faces = [], [], []
    np_ = len(prof)
    for s in range(segs + 1):
        a = 2 * math.pi * s / segs
        for (x, r) in prof:
            verts.append((x, r * math.cos(a), r * math.sin(a)))
    for s in range(segs):
        for i in range(np_ - 1):
            a = s * np_ + i
            b = (s + 1) * np_ + i
            faces.append((a, a + 1, b + 1, b))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.update()
    uv = me.uv_layers.new(name='UVMap')
    for f in me.polygons:
        f.use_smooth = True
        for li in f.loop_indices:
            vi = me.loops[li].vertex_index
            s, i = divmod(vi, np_)
            u = s / segs
            uv.data[li].uv = ((1 - u) if u_flip else u, vcoord[i])
    o = bpy.data.objects.new(name, me)
    if link:
        bpy.context.scene.collection.objects.link(o)
    bm = bmesh.new()
    bm.from_mesh(me)
    if weld:
        bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-6)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    else:
        bm.faces.ensure_lookup_table()
        f = max(bm.faces, key=lambda f: f.calc_center_median().length)
        c = f.calc_center_median()
        radial = Vector((0, c.y, c.z)).normalized()
        if f.normal.dot(radial) < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    set_mats(o, [mat])
    return o, vcoord


def smooth_profile(ctrl, n):
    """Catmull-Rom through control points, n samples."""
    P = np.asarray(ctrl, float)
    P = np.vstack([P[0] * 2 - P[1], P, P[-1] * 2 - P[-2]])
    out = []
    seg = len(P) - 3
    for k in range(n):
        t = k / (n - 1) * seg
        i = min(int(t), seg - 1)
        u = t - i
        p0, p1, p2, p3 = P[i:i + 4]
        out.append(0.5 * ((2 * p1) + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u ** 3))
    return np.array(out)


TIRE_HALF = [(0.000, 0.3700), (0.045, 0.3697), (0.080, 0.3683), (0.100, 0.3652), (0.1115, 0.3580),
             (0.1170, 0.3460), (0.1188, 0.3290), (0.1190, 0.3120), (0.1176, 0.2920), (0.1145, 0.2740),
             (0.1095, 0.2575), (0.1045, 0.2450), (0.0985, 0.2335), (0.0930, 0.2290)]
_half = smooth_profile(TIRE_HALF, 13)
# From the -x bead over the tread to the +x bead: v=1 is the +x (outboard on the right) sidewall.
TIRE_PROFILE = np.vstack([np.c_[-_half[::-1, 0], _half[::-1, 1]], np.c_[_half[1:, 0], _half[1:, 1]]])


def rim_sdf(x, y, z):
    r = np.hypot(y, z)
    th = np.arctan2(z, y)
    barrel = np.maximum(np.abs(r - 0.2165) - 0.0045, np.abs(x + 0.004) - 0.099)
    lip_o = np.hypot(r - 0.2365, x - 0.0975) - 0.0085
    lip_i = np.hypot(r - 0.2345, x + 0.1025) - 0.0080
    sector = 2 * math.pi / 6
    tm = np.mod(th + sector / 2, sector) - sector / 2
    t = np.clip((r - 0.07) / 0.15, 0, 1)
    sep = 0.010 + 0.034 * t
    hw = 0.0115 - 0.0035 * t
    a1 = np.abs(np.abs(tm * r) - sep) - hw
    xs = 0.066 + 0.026 * sstep(0.07, 0.215, r)
    axd = np.abs(x - (xs - 0.012)) - 0.0145
    spoke = smax(a1, axd, 0.004)
    spoke = np.maximum(spoke, np.maximum(0.065 - r, r - 0.223))
    hub = smax(r - 0.088, np.abs(x - 0.058) - 0.016, 0.006)
    d = smin(barrel, lip_o, 0.003)
    d = smin(d, lip_i, 0.003)
    d = smin(d, spoke, 0.007)
    d = smin(d, hub, 0.010)
    for k in range(5):
        a = 2 * math.pi * k / 5
        d = smax(d, -(np.hypot(y - 0.0575 * math.cos(a), z - 0.0575 * math.sin(a)) - 0.0105), 0.002)
    d = smax(d, -(r - 0.031), 0.002)
    return d


def caliper_sdf(x, y, z):
    r = np.hypot(y, z)
    th = np.arctan2(z, y)
    dth = np.abs(np.mod(th - math.radians(28) + math.pi, 2 * math.pi) - math.pi)
    d = smax(np.abs(r - 0.160) - 0.036, dth * r - 0.075, 0.012)
    d = smax(d, np.abs(x + 0.024) - 0.033, 0.010)
    slot = np.maximum(np.abs(x + 0.024) - 0.017, r - 0.190)
    return smax(d, -slot, 0.002)


log('wheels...')
_rim_o = sdf_object('Rim_src', rim_sdf, (-0.115, -0.25, -0.25), (0.115, 0.25, 0.25), 0.0016 if not QUICK else 0.003,
                    10000 if not QUICK else 2000, adapt=0.01)
sdf_normals(_rim_o, rim_sdf, 58)
set_mats(_rim_o, ['Wheel_Alloy'])
# Machined outer spoke faces: faces facing +x on the outer plane get the bright alloy look via material split.
_C, _N, _ = face_data(_rim_o)
_mach = (_N[:, 0] > 0.82) & (np.hypot(_C[:, 1], _C[:, 2]) > 0.085)
set_mats(_rim_o, ['Wheel_Alloy', 'Metal_SatinAlloy'])
_rim_o.data.polygons.foreach_set('material_index', _mach.astype(np.int32))
box_uv(_rim_o)
_cal_o = sdf_object('Caliper_src', caliper_sdf, (-0.07, -0.05, -0.05), (0.02, 0.22, 0.17), 0.003, 600, adapt=0.02)
sdf_normals(_cal_o, caliper_sdf, 40)
set_mats(_cal_o, ['Metal_Brake'])
box_uv(_cal_o)
_disc_o, _ = lathe('Disc_src', [(-0.010, 0.082), (-0.010, 0.177), (-0.038, 0.177), (-0.038, 0.082), (-0.010, 0.082)], 48, 'Metal_Brake', weld=True)
_hat_o, _ = lathe('Hat_src', [(-0.040, 0.030), (-0.040, 0.086), (0.030, 0.086), (0.040, 0.080), (0.040, 0.030), (-0.040, 0.030)], 32, 'Metal_Brake', weld=True)
for _o in (_disc_o, _hat_o):
    for p in _o.data.polygons:
        p.use_smooth = False
for _o in (_rim_o, _cal_o, _disc_o, _hat_o):
    for c in list(_o.users_collection):
        c.objects.unlink(_o)


def mirrored_mesh(src, name, fn=None):
    me = src.data.copy()
    me.name = name
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.scale(bm, vec=(-1, 1, 1), verts=bm.verts[:])
    bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    me.update()
    if fn is not None:
        tmp = bpy.data.objects.new(name + '_tmp', me)
        sdf_normals(tmp, lambda x, y, z: fn(-x, y, z), 58)
        bpy.data.objects.remove(tmp)
    return me


WHEEL_NODES = {}
STEER_NODES = {}
for _side, _sgn in (('L', -1), ('R', 1)):
    _rim_me = _rim_o.data if _sgn > 0 else mirrored_mesh(_rim_o, 'Rim_L_mesh', rim_sdf)
    _cal_me = _cal_o.data if _sgn > 0 else mirrored_mesh(_cal_o, 'Caliper_L_mesh', caliper_sdf)
    _disc_me = _disc_o.data if _sgn > 0 else mirrored_mesh(_disc_o, 'Disc_L_mesh')
    _hat_me = _hat_o.data if _sgn > 0 else mirrored_mesh(_hat_o, 'Hat_L_mesh')
    for _ax, _fr in ((AXLE_F, 'F'), (AXLE_R, 'R')):
        lab = _fr + _side
        c = Vector((_sgn * WX, _ax, AXLE_Z))
        st = empty('Steer_' + lab, c, ROOTOBJ, 0.2)
        wh = empty('Wheel_' + lab, (0, 0, 0), st, 0.25)
        STEER_NODES[lab], WHEEL_NODES[lab] = st, wh
        for nm, me in (('Rim_' + lab, _rim_me), ('Disc_' + lab, _disc_me), ('Hat_' + lab, _hat_me)):
            o = bpy.data.objects.new(nm, me)
            bpy.context.scene.collection.objects.link(o)
            o.location = c
            PART_LIST.append((o, 'Wheel_' + lab))
        o = bpy.data.objects.new('Caliper_' + lab, _cal_me)
        bpy.context.scene.collection.objects.link(o)
        o.location = c
        if _fr == 'R':
            o.rotation_euler = (math.radians(124), 0, 0)
        PART_LIST.append((o, 'Steer_' + lab))
        tire, TIRE_V = lathe('Tire_' + lab, TIRE_PROFILE * np.array([_sgn, 1.0]), 64 if not QUICK else 48,
                             'Rubber_Tire', u_flip=False)
        if _sgn < 0:
            bm = bmesh.new()
            bm.from_mesh(tire.data)
            bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
            bm.to_mesh(tire.data)
            bm.free()
        tire.location = c
        tire['keep'] = True
        PART_LIST.append((tire, 'Wheel_' + lab))
        for k in range(5):
            a = 2 * math.pi * k / 5
            prim('LugNut', 'cyl', 'Metal_Chrome', 'Wheel_' + lab,
                 loc=(c.x + _sgn * 0.072, c.y + 0.0575 * math.cos(a), c.z + 0.0575 * math.sin(a)),
                 rot=(0, math.pi / 2, 0), size=(0.0098, 0.0098, 0.022), verts=6)
        prim('CenterCap', 'cyl', 'Trim_GlossBlack', 'Wheel_' + lab, loc=(c.x + _sgn * 0.072, c.y, c.z),
             rot=(0, math.pi / 2, 0), size=(0.031, 0.031, 0.012), verts=24, bevel=0.003)
log('wheels done')


# ----------------------------------------------------------------------------------------
# Baked detail maps (numpy, deterministic): tyre tread + sidewall lettering normal map in the
# lathe UVs, tiling paint-flake and leather-grain normals, and the two display UI images.
# All text is generic tyre marking (no brand). Images are packed into the .blend and GLB.
# ----------------------------------------------------------------------------------------
RNG = np.random.default_rng(20261201)
GLYPHS = {
    'A': ['01110', '10001', '10001', '11111', '10001', '10001', '10001'],
    'B': ['11110', '10001', '10001', '11110', '10001', '10001', '11110'],
    'D': ['11110', '10001', '10001', '10001', '10001', '10001', '11110'],
    'E': ['11111', '10000', '10000', '11110', '10000', '10000', '11111'],
    'H': ['10001', '10001', '10001', '11111', '10001', '10001', '10001'],
    'I': ['01110', '00100', '00100', '00100', '00100', '00100', '01110'],
    'L': ['10000', '10000', '10000', '10000', '10000', '10000', '11111'],
    'M': ['10001', '11011', '10101', '10101', '10001', '10001', '10001'],
    'N': ['10001', '11001', '10101', '10011', '10001', '10001', '10001'],
    'O': ['01110', '10001', '10001', '10001', '10001', '10001', '01110'],
    'R': ['11110', '10001', '10001', '11110', '10100', '10010', '10001'],
    'S': ['01111', '10000', '10000', '01110', '00001', '00001', '11110'],
    'T': ['11111', '00100', '00100', '00100', '00100', '00100', '00100'],
    'U': ['10001', '10001', '10001', '10001', '10001', '10001', '01110'],
    '0': ['01110', '10011', '10101', '10101', '11001', '10001', '01110'],
    '1': ['00100', '01100', '00100', '00100', '00100', '00100', '01110'],
    '2': ['01110', '10001', '00001', '00010', '00100', '01000', '11111'],
    '3': ['11110', '00001', '00001', '01110', '00001', '00001', '11110'],
    '4': ['00010', '00110', '01010', '10010', '11111', '00010', '00010'],
    '5': ['11111', '10000', '11110', '00001', '00001', '10001', '01110'],
    '6': ['00110', '01000', '10000', '11110', '10001', '10001', '01110'],
    '8': ['01110', '10001', '10001', '01110', '10001', '10001', '01110'],
    '/': ['00001', '00010', '00010', '00100', '01000', '01000', '10000'],
    '+': ['00000', '00100', '00100', '11111', '00100', '00100', '00000'],
    '-': ['00000', '00000', '00000', '11111', '00000', '00000', '00000'],
    ' ': ['00000'] * 7,
}


def stamp_text(H, text, u0, v0, cell, value=1.0):
    """Raise text into height map H[v, u] (rows bottom-up) from column u0 / row v0. On the outboard sidewall v
    grows towards the bead, so the block is rotated 180 degrees: letter tops face the tread and it reads clockwise."""
    T = np.zeros((7 * cell, len(text) * 6 * cell), F32)
    for k, ch in enumerate(text):
        for r, row in enumerate(GLYPHS[ch]):
            for c, bit in enumerate(row):
                if bit == '1':
                    T[(6 - r) * cell:(7 - r) * cell, (k * 6 + c) * cell:(k * 6 + c + 1) * cell] = 1
    T = T[::-1, ::-1]
    cols = (u0 + np.arange(T.shape[1])) % H.shape[1]
    sub = H[v0:v0 + T.shape[0]][:, cols]
    H[v0:v0 + T.shape[0], cols] = np.where(T > 0, value, sub)


def blur(a, n=1):
    for _ in range(n):
        a = (a + np.roll(a, 1, 0) + np.roll(a, -1, 0) + np.roll(a, 1, 1) + np.roll(a, -1, 1)) / 5.0
    return a


def height_to_normal(H, k):
    du = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) * 0.5 * k
    dv = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) * 0.5 * k
    n = np.stack([-du, -dv, np.ones_like(H)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return n * 0.5 + 0.5


def image_from(name, rgb, non_color=True):
    h, w = rgb.shape[:2]
    img = bpy.data.images.new(name, w, h, alpha=False)
    if non_color:
        img.colorspace_settings.name = 'Non-Color'
    px = np.ones((h, w, 4), F32)
    px[..., :3] = rgb
    img.pixels.foreach_set(px.ravel())
    img.file_format = 'PNG'
    img.pack()
    return img


def tex_node(m, img, scale=None):
    nt = m.node_tree
    tex = nt.nodes.new('ShaderNodeTexImage')
    tex.image = img
    if scale:
        tc = nt.nodes.new('ShaderNodeTexCoord')
        mp = nt.nodes.new('ShaderNodeMapping')
        mp.inputs['Scale'].default_value = (scale, scale, 1)
        nt.links.new(tc.outputs['UV'], mp.inputs['Vector'])
        nt.links.new(mp.outputs['Vector'], tex.inputs['Vector'])
    return tex


def add_normal_map(name, img, strength, scale=None):
    m = MATS[name]
    nt = m.node_tree
    tex = tex_node(m, img, scale)
    nm = nt.nodes.new('ShaderNodeNormalMap')
    nm.inputs['Strength'].default_value = strength
    nt.links.new(tex.outputs['Color'], nm.inputs['Color'])
    nt.links.new(nm.outputs['Normal'], nt.nodes['Principled BSDF'].inputs['Normal'])


def tire_normal_map(w=2048, h=512):
    prof = TIRE_PROFILE
    L = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(prof, axis=0), axis=1))])
    vs = (np.arange(h) + 0.5) / h
    xv = np.interp(vs, L / L[-1], prof[:, 0])
    rv = np.interp(vs, L / L[-1], prof[:, 1])
    us = (np.arange(w) + 0.5) / w
    X = np.broadcast_to(xv[:, None], (h, w))
    U = np.broadcast_to(us[None, :], (h, w))
    H = np.full((h, w), 0.5, F32)
    tread = np.abs(X) < 0.104
    groove = np.zeros((h, w), bool)
    for gx in (-0.052, 0.0, 0.052):
        groove |= np.abs(X - gx) < 0.0045
    pitch = 68
    slant = (U * pitch + X * 2.2) % 1.0
    shoulder = np.abs(X) > 0.056
    groove |= shoulder & (slant < 0.11)
    mid = (np.abs(X) < 0.048) & (np.abs(X) > 0.004)
    groove |= mid & (((U * pitch + 0.5 - X * 2.2) % 1.0) < 0.07)
    sipe = (((U * pitch * 3 + X * 6.0) % 1.0) < 0.06) & tread
    H[tread] = 1.0
    H[tread & sipe] = 0.72
    H[tread & groove] = 0.0
    # Sidewall: rim-protector bead and fine radial ribbing near the bead; raised lettering outboard (v > 0.5).
    side = ~tread
    H[side & (np.abs(rv[:, None] - 0.245) < 0.004)] = 0.85
    H[side & (rv[:, None] < 0.262) & (((U * 720) % 1.0) < 0.5)] += 0.06
    rows = np.where((xv > 0) & (rv > 0.276) & (rv < 0.312))[0]
    if len(rows):
        cell = max(2, (rows[-1] - rows[0]) // 8)
        v0 = rows[0] + 1
        for text, u, c in (('ALL SEASON', 0.02, cell), ('235/60 R18 104H', 0.17, cell), ('M+S', 0.37, cell),
                           ('ALL SEASON', 0.52, cell), ('TUBELESS RADIAL', 0.68, max(2, cell * 2 // 3)),
                           ('235/60 R18 104H', 0.80, cell)):
            stamp_text(H, text, int(u * w), v0, c, 0.95)
    H = blur(H, 2)
    return image_from('Tire_Normal', height_to_normal(H, 3.0))


def flake_normal_map(n=512):
    cell = 2
    k = n // cell
    rnd = RNG.normal(0, 0.28, (k, k, 2)).astype(F32)
    rnd = np.repeat(np.repeat(rnd, cell, 0), cell, 1)
    nn = np.concatenate([rnd, np.ones((n, n, 1), F32)], -1)
    nn /= np.linalg.norm(nn, axis=-1, keepdims=True)
    return image_from('Paint_Flake_Normal', nn * 0.5 + 0.5)


def leather_normal_map(n=512):
    H = RNG.random((n, n)).astype(F32)
    H = blur(H, 6) * 0.7 + blur(RNG.random((n, n)).astype(F32), 2) * 0.3
    H = (H - H.min()) / (np.ptp(H) + 1e-6)
    H = np.sqrt(H)
    return image_from('Leather_Grain_Normal', height_to_normal(H, 14.0))


def display_image(w=1024, h=512):
    """Upper half: driver cluster (two dial arcs); lower half: centre screen (map + tiles)."""
    img = np.zeros((h, w, 3), F32)
    yy, xx = np.mgrid[0:h, 0:w].astype(F32)
    img[...] = (0.010, 0.016, 0.026)
    up = yy >= h // 2
    for cx in (0.25 * w, 0.75 * w):
        r = np.hypot(xx - cx, (yy - 0.73 * h) * 1.0)
        ang = np.arctan2(yy - 0.73 * h, xx - cx)
        ring = up & (np.abs(r - 0.17 * h) < 2.2) & (ang > -0.6)
        img[ring] = (0.25, 0.55, 0.85)
        ticks = up & (np.abs(r - 0.155 * h) < 7) & (np.abs(((ang + 4) * 8 / math.pi) % 1 - 0.5) > 0.44) & (ang > -0.6)
        img[ticks] = (0.75, 0.80, 0.86)
        arc = up & (np.abs(r - 0.17 * h) < 4) & (ang > 0.9)
        img[arc] = (0.35, 0.80, 0.95)
    bar = up & (np.abs(yy - 0.58 * h) < 3) & (np.abs(xx - 0.5 * w) < 0.12 * w)
    img[bar] = (0.55, 0.62, 0.70)
    lo = ~up
    mapzone = lo & (xx > 0.28 * w)
    img[mapzone] = (0.030, 0.036, 0.042)
    road = mapzone & ((np.abs(((xx * 0.8 + yy * 0.6) % 90) - 45) < 2.5) | (np.abs(((xx * 0.5 - yy * 0.9) % 140) - 70) < 3.5))
    img[road] = (0.18, 0.20, 0.23)
    route = mapzone & (np.abs(yy - (0.12 * h + 0.25 * (xx - 0.28 * w) * 0.5)) < 3) & (yy < 0.45 * h)
    img[route] = (0.20, 0.55, 0.95)
    for k in range(4):
        tile = lo & (xx > 0.03 * w) & (xx < 0.25 * w) & (np.abs(yy - (0.07 + 0.11 * k) * h) < 0.045 * h)
        img[tile] = (0.06, 0.08, 0.11)
    img[lo & (np.abs(yy - 0.47 * h) < 1.5)] = (0.12, 0.14, 0.17)
    return image_from('Display_UI', img, non_color=False)


def screen_uv(o, v0, v1):
    """Planar UVs over the screen's own extent (largest two local axes) into the atlas band [v0, v1]."""
    me = o.data
    if not me.uv_layers:
        me.uv_layers.new(name='UVMap')
    V = mesh_verts(o)
    lv = np.empty(len(me.loops), np.int32)
    me.loops.foreach_get('vertex_index', lv)
    c = V - V.mean(0)
    _, _, vt = np.linalg.svd(c, full_matrices=False)
    a, b = c @ vt[0], c @ vt[1]
    if np.dot(vt[1], (0, 0, 1)) < 0:
        b = -b
    if np.dot(vt[0], (1, 0, 0)) < 0:
        a = -a
    u = (a - a.min()) / (np.ptp(a) + 1e-9)
    v = v0 + (b - b.min()) / (np.ptp(b) + 1e-9) * (v1 - v0)
    me.uv_layers.active.data.foreach_set('uv', np.stack([u[lv], v[lv]], 1).astype(F32).ravel())


log('baking detail maps...')
add_normal_map('Rubber_Tire', tire_normal_map(), 1.0)
add_normal_map('Paint', flake_normal_map(), 0.10, scale=24.0)
add_normal_map('Leather', leather_normal_map(), 0.35, scale=7.0)
_disp = display_image()
_dm = MATS['Display']
_dt = tex_node(_dm, _disp)
_dp = _dm.node_tree.nodes['Principled BSDF']
_dm.node_tree.links.new(_dt.outputs['Color'], _dp.inputs['Base Color'])
_dm.node_tree.links.new(_dt.outputs['Color'], _dp.inputs['Emission Color'])
_dp.inputs['Emission Strength'].default_value = 1.0
log('detail maps done')


# ----------------------------------------------------------------------------------------
# Exterior details: layered lamps, grille, mirrors, handles, rails, wipers, door jambs
# ----------------------------------------------------------------------------------------
LAMPS = {}   # node name -> list of objects (joined later into one named emissive node)


def lamp_add(node, o):
    o['lamp'] = node
    LAMPS.setdefault(node, []).append(o)


def offset_outline(pts, inset):
    _, poly = rounded(pts)
    return offset_poly(poly, -inset)


def on_surface(points2d, plane, depth, fn=body_sdf):
    """Map (a, b) outline points onto the body: plane 'front' -> (x, z) at depth behind the surface."""
    out = []
    for a, b in points2d:
        lim = abs(surface_x(fn, 2.0 if plane == 'front_r' else -2.0, b, 1)) - 0.014
        a = math.copysign(min(abs(a), lim), a)
        if plane == 'front_f':
            y = surface_y(fn, a, b, -1, 1.6, 2.7) + depth
            out.append((a, y, b))
        elif plane == 'front_r':
            y = surface_y(fn, a, b, 1, 1.6, 2.7) - depth
            out.append((a, y, b))
    return out


log('lamps...')
HEAD2D = Field2D(HEAD_R, 0.0015, 0.08)
TAIL2D = Field2D(TAIL_R, 0.0015, 0.08)
PROJ = [(0.585, 0.927, 0.026), (0.730, 0.929, 0.024)]


def head_housing(x, y, z):
    b = body_sdf(x, y, z)
    g = HEAD2D(x, z)
    outer = smax(smax(g + 0.0012, -(b + 0.0035), 0.002), b + 0.115, 0.004)
    cav = smax(g + 0.0055, b + 0.068, 0.006)
    d = smax(outer, -cav, 0.003)
    for px, pz, pr in PROJ:   # reflector bowls behind the projectors
        d = smax(d, -(np.sqrt((x - px) ** 2 + (z - pz) ** 2 + (b + 0.095) ** 2) - pr * 1.55), 0.004)
    return d


def head_bezel(x, y, z):
    b = body_sdf(x, y, z)
    g = HEAD2D(x, z)
    d = smax(g + 0.0060, np.abs(b + 0.030) - 0.0022, 0.0015)
    for px, pz, pr in PROJ:
        d = smax(d, -(np.hypot(x - px, z - pz) - pr - 0.006), 0.002)
    d = smax(d, -smax(np.abs(z - 0.956) - 0.0055, np.abs(x - 0.66) - 0.235, 0.004), 0.002)  # DRL slot
    return d


def proj_barrel(x, y, z):
    b = body_sdf(x, y, z)
    d = np.full(np.broadcast(x, y, z).shape, 1.0, F32)
    for px, pz, pr in PROJ:
        r = np.hypot(x - px, z - pz)
        ring = smax(np.abs(r - pr - 0.003) - 0.0035, np.abs(b + 0.045) - 0.018, 0.0015)
        d = np.minimum(d, ring)
    return d


def proj_lens(x, y, z):
    b = body_sdf(x, y, z)
    d = np.full(np.broadcast(x, y, z).shape, 1.0, F32)
    for px, pz, pr in PROJ:
        d = np.minimum(d, smax(np.sqrt((x - px) ** 2 + (z - pz) ** 2 + ((b + 0.052) * 1.6) ** 2) - pr, b + 0.033, 0.002))
    return d


_hlo, _hhi = (0.34, -2.44, 0.85), (0.98, -2.05, 1.0)
for nm, fn, tgt, mat in (('HeadHousing', head_housing, 2400, 'Metal_Chrome'), ('HeadBezel', head_bezel, 1500, 'Trim_GlossBlack'),
                         ('ProjectorRing', proj_barrel, 1800, 'Metal_Chrome'), ('ProjectorLens', proj_lens, 1800, 'Lens_Clear')):
    sdf_part(nm, fn, _hlo, _hhi, 0.0018, tgt, mat, mirror=True)


def strip_tube(name, poly2d, depth, radius, mat, side, plane='front_f'):
    pts = on_surface([(side * a, b) for a, b in poly2d], plane, depth)
    return tube(name, pts, radius, mat, res=6)


# DRL light guide in the bezel slot + projector emitters -> Lamp_Head_*; amber lower strip -> indicator.
for side, lab in ((1, 'R'), (-1, 'L')):
    drl = [(0.43 + k * (0.88 - 0.43) / 30, 0.956) for k in range(31)]
    o = strip_tube('DRL_' + lab, drl, 0.030, 0.0042, 'Lamp_LED_Head', side)
    PART_LIST.pop()
    lamp_add('Lamp_Head_' + lab, o)
    for px, pz, pr in PROJ:
        y = surface_y(body_sdf, side * px, pz, -1, 1.6, 2.7) + 0.075
        o = prim('Emitter', 'cyl', 'Lamp_LED_Head', loc=(side * px, y, pz), rot=(math.pi / 2, 0, 0), size=(pr * 0.8, pr * 0.8, 0.004), verts=20)
        PART_LIST.pop()
        lamp_add('Lamp_Head_' + lab, o)
    ind = [(0.47 + k * (0.86 - 0.47) / 24, 0.892 - 0.004 * math.sin(k / 24 * math.pi)) for k in range(25)]
    o = strip_tube('Indicator_F' + lab, ind, 0.020, 0.0040, 'Lamp_LED_Indicator', side)
    PART_LIST.pop()
    lamp_add('Lamp_Indicator_F' + lab, o)
    # Centre light bar across the gloss-black panel (half per side).
    bar = [(side * (0.005 + k * 0.33 / 20), 0.926) for k in range(21)]
    o = tube('CenterDRL_' + lab, on_surface(bar, 'front_f', -0.0015), 0.0032, 'Lamp_LED_Head', res=6)
    PART_LIST.pop()
    lamp_add('Lamp_Head_' + lab, o)


def tail_housing(x, y, z):
    b = body_sdf(x, y, z)
    g = TAIL2D(x, z)
    outer = smax(smax(g + 0.0012, -(b + 0.0035), 0.002), b + 0.10, 0.004)
    cav = smax(g + 0.005, b + 0.055, 0.005)
    return smax(smax(outer, -cav, 0.003), 2.155 - y, 0.003)


def tail_blade(x, y, z):
    """Horizontal light-blade carrier: three ribs inside the lamp (smoked black)."""
    b = body_sdf(x, y, z)
    g = TAIL2D(x, z)
    d = smax(g + 0.010, np.abs(b + 0.028) - 0.004, 0.002)
    ribs = np.minimum(np.minimum(np.abs(z - 0.985), np.abs(z - 1.022)), np.abs(z - 1.059)) - 0.004
    return smax(smax(d, ribs, 0.002), 2.17 - y, 0.002)


_tlo, _thi = (0.68, 2.10, 0.88), (1.0, 2.46, 1.13)
sdf_part('TailHousing', tail_housing, _tlo, _thi, 0.0018, 1600, 'Cavity_Black', mirror=True)
sdf_part('TailBlade', tail_blade, _tlo, _thi, 0.0018, 900, 'Trim_GlossBlack', mirror=True)
for side, lab in ((1, 'R'), (-1, 'L')):
    ring = offset_outline(TAIL_R, 0.009)
    ring = [p for p in ring[::3] if p[0] < 0.925]
    pts = on_surface([(side * a, b) for a, b in ring], 'front_r', 0.014)
    o = tube('TailGuide_' + lab, pts, 0.0042, 'Lamp_LED_Tail', res=6)
    PART_LIST.pop()
    lamp_add('Lamp_Tail_' + lab, o)
    for zz in (0.985, 1.022, 1.059):
        seg = [(side * (0.80 + k * 0.13 / 16), zz + 0.006) for k in range(17)]
        o = tube('BrakeBlade_' + lab, on_surface(seg, 'front_r', 0.022), 0.0035, 'Lamp_LED_Brake', res=6)
        PART_LIST.pop()
        lamp_add('Lamp_Brake_' + lab, o)
    y = surface_y(body_sdf, side * 0.755, 1.02, 1, 1.6, 2.7) - 0.03
    o = prim('ReverseLamp', 'box', 'Lamp_LED_Reverse', loc=(side * 0.755, y, 1.025), size=(0.045, 0.008, 0.085), bevel=0.003)
    PART_LIST.pop()
    lamp_add('Lamp_Reverse_' + lab, o)
    seg = [(side * (0.82 + k * 0.10 / 12), 0.937) for k in range(13)]
    o = tube('TailIndicator_' + lab, on_surface(seg, 'front_r', 0.022), 0.0048, 'Lamp_LED_Indicator', res=6)
    PART_LIST.pop()
    lamp_add('Lamp_Indicator_R' + lab, o)

log('grille...')
GRILLE2D = Field2D(GRILLE, 0.002, 0.08)
INTAKE2D = Field2D(INTAKE, 0.002, 0.08)
FOG2D = Field2D(FOG_R, 0.0015, 0.06)


def grille_slats(x, y, z):
    b = body_sdf(x, y, z)
    g = GRILLE2D(x, z)
    zs = np.linspace(0.605, 0.815, 6)
    rows = np.min(np.stack([np.abs(z - zz) for zz in zs]), 0) - 0.0085
    d = smax(smax(g + 0.0025, rows, 0.002), np.abs(b + 0.026) - 0.014, 0.003)
    # Vertical stays every 0.17 m stiffen the slats.
    stay = np.abs(np.mod(x + 0.085, 0.17) - 0.085) - 0.004
    st = smax(smax(g + 0.0025, stay, 0.001), np.abs(b + 0.034) - 0.012, 0.002)
    return np.minimum(d, st)


def grille_back(x, y, z):
    b = body_sdf(x, y, z)
    d = smax(GRILLE2D(x, z) - 0.012, np.abs(b + 0.070) - 0.003, 0.002)
    d2 = smax(INTAKE2D(x, z) - 0.012, np.abs(b + 0.060) - 0.003, 0.002)
    f = FOG2D(np.abs(x), z)
    d3 = smax(f - 0.010, np.abs(b + 0.040) - 0.003, 0.002)
    # Pocket side walls so the openings read as deep sculpted cavities.
    w1 = smax(np.abs(GRILLE2D(x, z) + 0.002) - 0.002, smax(b + 0.072, -(b + 0.010), 0.002), 0.001)
    w2 = smax(np.abs(INTAKE2D(x, z) + 0.002) - 0.002, smax(b + 0.062, -(b + 0.010), 0.002), 0.001)
    w3 = smax(np.abs(f + 0.002) - 0.002, smax(b + 0.042, -(b + 0.010), 0.002), 0.001)
    return np.minimum(np.minimum(np.minimum(d, d2), np.minimum(d3, w1)), np.minimum(w2, w3))


def grille_surround(x, y, z):
    b = body_sdf(x, y, z)
    g = GRILLE2D(x, z)
    return smax(np.abs(g - 0.004) - 0.0055, smax(b - 0.004, -(b + 0.012), 0.002), 0.002)


def intake_mesh(x, y, z):
    """Lower intake: diagonal mesh pattern."""
    b = body_sdf(x, y, z)
    g = INTAKE2D(x, z)
    fins = np.minimum(np.abs(z - 0.400), np.abs(z - 0.440)) - 0.0055
    stays = np.abs(np.mod(x + 0.11, 0.22) - 0.11) - 0.005
    web = np.minimum(fins, stays)
    return smax(smax(g + 0.002, web, 0.001), np.abs(b + 0.030) - 0.009, 0.002)


_glo, _ghi = (-0.92, -2.45, 0.33), (0.92, -2.20, 0.88)
sdf_part('GrilleSlats', grille_slats, (-0.63, -2.45, 0.55), (0.63, -2.22, 0.87), 0.0022, 4200, 'Trim_GlossBlack')
sdf_part('GrilleBack', grille_back, _glo, _ghi, 0.003, 1800, 'Cavity_Black')
sdf_part('GrilleSurround', grille_surround, (-0.64, -2.45, 0.54), (0.64, -2.22, 0.88), 0.0022, 2400, 'Metal_SatinAlloy')
sdf_part('IntakeMesh', intake_mesh, (-0.72, -2.45, 0.36), (0.72, -2.20, 0.48), 0.0022, 2600, 'Plastic_Textured')
for side in (1, -1):
    y = surface_y(body_sdf, side * 0.80, 0.552, -1, 1.6, 2.7) + 0.030
    prim('FogLens', 'cyl', 'Lens_Clear', loc=(side * 0.80, y, 0.552), rot=(math.pi / 2, 0, 0), size=(0.030, 0.030, 0.01), verts=24, bevel=0.003)
    prim('FogRing', 'torus', 'Metal_Chrome', loc=(side * 0.80, y + 0.004, 0.552), rot=(math.pi / 2, 0, 0), size=(0.034, 0.005, 1), verts=24, minor=6)

log('mirrors, handles, rails...')


def mirror_sdf(x, y, z):
    housing = sd_box(x, y, z, (1.040, -0.775, 1.205), (0.118, 0.050, 0.072), 0.045)
    housing = smax(housing, (y - (-0.735)) - 0.35 * (x - 1.0), 0.01)
    arm = sd_capsule(x, y, z, (0.905, -0.80, 1.150), (0.985, -0.778, 1.185), 0.019)
    foot = sd_box(x, y, z, (0.905, -0.80, 1.145), (0.03, 0.06, 0.035), 0.015)
    d = smin(smin(housing, arm, 0.02), foot, 0.012)
    recess = sd_box(x, y, z, (1.045, -0.725, 1.207), (0.104, 0.03, 0.060), 0.035)
    return smax(d, -recess, 0.004)


def mirror_rule(C, N):
    x, y, z = C.T
    out = np.full(len(C), 'Plastic_Textured', object)
    out[(N[:, 1] < -0.1) & (x > 0.96) & (z > 1.15)] = 'Paint'
    out[(N[:, 2] > 0.4) & (x > 0.96)] = 'Paint'
    return out


_mo = sdf_multi('Mirror_R', mirror_sdf, (0.85, -0.87, 1.09), (1.18, -0.70, 1.30), 0.0025, 2400, mirror_rule, 'Door_FR')
_ml = duplicate(_mo, 'Mirror_L')
_ml.data = mirrored_mesh(_mo, 'Mirror_L_mesh', mirror_sdf)
PART_LIST.append((_ml, 'Door_FL'))
for side, door in ((1, 'Door_FR'), (-1, 'Door_FL')):
    prim('MirrorGlass', 'box', 'Metal_Chrome', door, loc=(side * 1.045, -0.742, 1.207), size=(0.200, 0.004, 0.112), bevel=0.02, seg=4)


def handle_sdf_for(yc, zc, side):
    xs = surface_x(body_sdf, yc, zc, side)

    def fn(x, y, z):
        u = (x - xs) * side
        h = sd_box(u, y, z, (0.012, yc, zc), (0.011, 0.082, 0.0155), 0.010)
        return h
    return fn, xs


for door, yc, side in (('Door_FL', -0.11, -1), ('Door_FR', -0.11, 1), ('Door_RL', 0.98, -1), ('Door_RR', 0.98, 1)):
    zc = 1.005
    fn, xs = handle_sdf_for(yc, zc, side)
    lo = (min(xs, xs + side * 0.04) - 0.01, yc - 0.1, zc - 0.03)
    hi = (max(xs, xs + side * 0.04) + 0.01, yc + 0.1, zc + 0.03)
    sdf_part('Handle_' + door, fn, lo, hi, 0.0015, 500, 'Paint', door)
    prim('HandleRecess', 'box', 'Cavity_Black', door, loc=(xs - side * 0.003, yc, zc), size=(0.012, 0.175, 0.040), bevel=0.008)

# Roof rails following the roof crown.
_ry = np.linspace(-0.25, 2.0, 46)
_rz = np.array([surface_z(body_sdf, 0.625, yy, 1.2, 1.9) for yy in _ry], F32)


def rail_sdf(x, y, z):
    ax = np.abs(x)
    zr = np.broadcast_to(np.interp(np.asarray(y), _ry, _rz).astype(F32), np.broadcast(x, y, z).shape)
    bar = sd_box(ax, y, z - zr, (0.625, 0.84, 0.050), (0.013, 0.93, 0.011), 0.009)
    f1 = sd_box(ax, y, z - zr, (0.625, -0.04, 0.025), (0.016, 0.055, 0.030), 0.012)
    f2 = sd_box(ax, y, z - zr, (0.625, 1.72, 0.025), (0.016, 0.055, 0.030), 0.012)
    f3 = sd_box(ax, y, z - zr, (0.625, 0.84, 0.028), (0.013, 0.030, 0.022), 0.010)
    d = smin(bar, np.minimum(np.minimum(f1, f2), f3), 0.014)
    return smax(d, -(z - zr + 0.004), 0.004)


def rail_rule(C, N):
    zr = np.interp(C[:, 1], _ry, _rz)
    return np.where(C[:, 2] - zr > 0.037, 'Metal_SatinAlloy', 'Plastic_Textured').astype(object)


sdf_multi('RoofRails', rail_sdf, (-0.66, -0.15, 1.52), (0.66, 1.82, 1.80), 0.0028, 3200, rail_rule)

# Wipers parked on the cowl.
for x0, x1 in ((-0.72, -0.06), (-0.02, 0.60)):
    pts = []
    for k in range(9):
        x = x0 + (x1 - x0) * k / 8
        v = 0.065 + 0.02 * k / 8
        p = np.array(WS_PLANE[0]) + x * np.array(WS_PLANE[1]) + v * np.array(WS_PLANE[2]) + 0.012 * np.array(WS_PLANE[3])
        pts.append(tuple(p))
    ribbon('WiperBlade', pts, 0.016, 'Cavity_Black', thick=0.010, up=tuple(WS_PLANE[3]))
    p0 = np.array(WS_PLANE[0]) + (x0 + 0.12) * np.array(WS_PLANE[1]) + 0.01 * np.array(WS_PLANE[2]) + 0.02 * np.array(WS_PLANE[3])
    p1 = np.array(pts[5]) + 0.012 * np.array(WS_PLANE[3])
    tube('WiperArm', [tuple(p0), tuple(p1)], 0.006, 'Cavity_Black')

# Door jambs: hinge pillar, B-pillar and C-pillar structure inboard of the closed doors.


def jamb_sdf(x, y, z):
    I = inner_sdf(x, y, z)
    band = smax(-(I + 0.004), I + 0.055, 0.004)
    ax = np.abs(x)
    a = smax(np.abs(y + 0.965) - 0.040, smax(z - 1.12, 0.43 - z, 0.01), 0.01)
    b = smax(np.abs(y - 0.060) - 0.046, smax(z - 1.60, 0.43 - z, 0.01), 0.01)
    c = smax(np.abs(y - 1.252) - 0.038, smax(z - 1.58, 0.86 - z, 0.01), 0.01)
    d = smax(band, np.minimum(np.minimum(a, b), c), 0.004)
    return smax(d, 0.55 - ax, 0.01)


def jamb_rule(C, N):
    x, y, z = C.T
    inward = (N[:, 0] * np.sign(x)) < -0.6
    return np.where(inward & (z > 0.55), 'Interior_Plastic', 'Paint').astype(object)


sdf_multi('DoorJambs', jamb_sdf, (-1.0, -1.03, 0.40), (1.0, 1.31, 1.64), 0.004, 3600, jamb_rule)
for side in (1, -1):
    prim('SillPlate', 'box', 'Metal_SatinAlloy', loc=(side * 0.875, 0.0, 0.414), size=(0.10, 1.70, 0.012), bevel=0.004)
log('exterior details done')
if STAGE == 'ext':
    stage_shots('ext', [('front', (-4.2, -5.0, 1.6), (0, -1.2, 0.8), 55), ('rear', (4.0, 5.2, 1.9), (0, 1.2, 0.85), 55),
                        ('headlamp', (-1.6, -3.6, 1.05), (-0.62, -2.3, 0.92), 85), ('wheel', (-2.8, -1.9, 0.55), (-0.85, -1.42, 0.40), 70)])
    sys.exit(0)


# ----------------------------------------------------------------------------------------
# Interior: floor, dash, console, seats, steering wheel, pedals, belts, door cards, trim
# ----------------------------------------------------------------------------------------
MARK_INT = len(PART_LIST)
log('interior...')
IVOX = 0.006 if not QUICK else 0.009


def cabin_clip(d, x, y, z, inset=0.006):
    """Keep interior parts inside the cabin skin."""
    return smax(d, inner_sdf(x, y, z) + inset, 0.006)


def floor_h(x, y):
    ax = np.abs(x)
    tunnel = 0.105 * (1 - sstep(0.10, 0.19, ax)) * (1 - sstep(0.25, 0.55, y))
    toe = 0.30 * sstep(-0.74, -1.04, y)
    kick = 0.07 * sstep(0.62, 0.74, y) * (1 - sstep(1.12, 1.18, y))   # rear seat riser
    return 0.405 + tunnel + toe + kick


def floor_sdf(x, y, z):
    h = floor_h(x, y)
    d = smax(z - h, h - 0.025 - z, 0.004)
    d = smax(d, smax(y - 1.19, -1.08 - y, 0.01), 0.01)
    d = smax(d, np.abs(x) - 0.86, 0.01)
    return cabin_clip(d, x, y, z, 0.002)


sdf_part('Carpet', floor_sdf, (-0.95, -1.10, 0.36), (0.95, 1.21, 0.75), 0.008 if not QUICK else 0.011, 3200, 'Carpet')


def dash_sdf(x, y, z):
    ax = np.abs(x)
    top = 1.085 + 0.025 * sstep(-0.62, -0.95, y) - 0.03 * sstep(0.5, 0.85, ax)
    main = smax(sd_box(x, y, z, (0, -0.80, 0.90), (0.86, 0.20, 0.30), 0.06), z - top, 0.05)
    lower = sd_box(x, y, z, (0, -0.86, 0.66), (0.84, 0.12, 0.14), 0.05)
    d = smin(main, lower, 0.06)
    # Knee bolsters/glovebox face recede, centre stack protrudes.
    stack = sd_box(x, y, z, (0, -0.64, 0.80), (0.16, 0.08, 0.24), 0.04)
    d = smin(d, stack, 0.04)
    binn = sd_box(x, y, z, (-0.40, -0.70, 1.085), (0.17, 0.08, 0.055), 0.045)
    d = smin(d, binn, 0.03)
    d = smax(d, -sd_box(x, y, z, (-0.40, -0.615, 1.06), (0.145, 0.06, 0.042), 0.03), 0.01)       # cluster recess
    for vx in (-0.82, -0.18, 0.18, 0.82):                                                       # vents
        d = smax(d, -sd_box(x, y, z, (vx, -0.60, 0.985), (0.055 if abs(vx) > 0.5 else 0.045, 0.06, 0.028), 0.012), 0.006)
    d = smax(d, -sd_box(x, y, z, (0.40, -0.60, 0.985), (0.20, 0.03, 0.004), 0.002), 0.002)       # trim groove
    return cabin_clip(d, x, y, z, 0.004)


def dash_rule(C, N):
    x, y, z = C.T
    out = np.full(len(C), 'Interior_Plastic', object)
    out[(z > 0.93) & (z < 1.02) & (N[:, 1] > 0.3) & (np.abs(x) > 0.24)] = 'Leather'
    vent = (z > 0.95) & (z < 1.02) & (y < -0.60) & (N[:, 1] > -0.2) & (np.abs(y + 0.62) < 0.05)
    out[vent & ((np.abs(np.abs(x) - 0.82) < 0.06) | (np.abs(np.abs(x) - 0.18) < 0.05))] = 'Cavity_Black'
    out[(np.abs(x + 0.40) < 0.15) & (y < -0.62) & (np.abs(z - 1.06) < 0.045) & (N[:, 1] > 0.5)] = 'Cavity_Black'
    out[(np.abs(x - 0.40) < 0.21) & (np.abs(z - 0.985) < 0.006)] = 'Metal_SatinAlloy'
    return out


sdf_multi('Dashboard', dash_sdf, (-0.95, -1.08, 0.48), (0.95, -0.50, 1.16), IVOX, 6500, dash_rule, sharp=60)
# Vent vanes.
for vx in (-0.82, -0.18, 0.18, 0.82):
    for k in range(3):
        prim('VentVane', 'box', 'Interior_Plastic', loc=(vx, -0.61, 0.97 + k * 0.016),
             size=(0.10 if abs(vx) > 0.5 else 0.08, 0.025, 0.003), bevel=0.0012, seg=1)


def console_sdf(x, y, z):
    body = sd_box(x, y, z, (0, -0.15, 0.52), (0.135, 0.52, 0.16), 0.04)
    arm = sd_box(x, y, z, (0, 0.18, 0.70), (0.125, 0.20, 0.04), 0.035)
    d = smin(body, arm, 0.03)
    d = smax(d, z - (0.62 + 0.12 * sstep(-0.25, 0.0, y)) - 0.04 * sstep(-0.55, -0.65, y), 0.02)
    d = smin(d, arm, 0.02)
    cup = np.minimum(sd_cyl(x - 0.045, y + 0.36, z - 0.60, 0.038, 0.06), sd_cyl(x + 0.045, y + 0.36, z - 0.60, 0.038, 0.06))
    d = smax(d, -cup, 0.004)
    d = smax(d, -sd_box(x, y, z, (0, -0.56, 0.75), (0.07, 0.07, 0.06), 0.02), 0.008)   # phone tray
    return cabin_clip(d, x, y, z, 0.004)


def console_rule(C, N):
    x, y, z = C.T
    out = np.full(len(C), 'Interior_Plastic', object)
    out[(z > 0.715) & (y > -0.03)] = 'Leather'
    out[(np.hypot(np.abs(x) - 0.045, y + 0.36) < 0.036) & (z < 0.66)] = 'Cavity_Black'
    return out


sdf_multi('Console', console_sdf, (-0.17, -0.70, 0.36), (0.17, 0.42, 0.78), IVOX, 2600, console_rule, sharp=60)
prim('Selector', 'cyl', 'Metal_SatinAlloy', loc=(0, -0.20, 0.665), size=(0.028, 0.028, 0.035), verts=20, bevel=0.004)
prim('SelectorBase', 'cyl', 'Trim_GlossBlack', loc=(0, -0.20, 0.643), size=(0.055, 0.055, 0.008), verts=24, bevel=0.002)
prim('ConsoleTrim', 'box', 'Trim_GlossBlack', loc=(0, -0.24, 0.648), size=(0.20, 0.26, 0.004), bevel=0.003)

# Screens: driver cluster and centre touchscreen (Display material carries the UI texture).
_sn = Vector((0, 0.94, 0.34)).normalized()
prim('ClusterScreen', 'box', 'Display', loc=(-0.40, -0.672, 1.062), rot=(math.atan2(_sn.y, _sn.z), 0, 0), size=(0.27, 0.074, 0.004))
prim('CenterScreen', 'box', 'Display', loc=(0.0, -0.705, 1.166), rot=(math.radians(70), 0, 0), size=(0.30, 0.17, 0.004))
screen_uv(PART_LIST[-2][0], 0.5, 1.0)
screen_uv(PART_LIST[-1][0], 0.0, 0.5)
prim('CenterScreenBezel', 'box', 'Trim_GlossBlack', loc=(0.0, -0.712, 1.163), rot=(math.radians(70), 0, 0), size=(0.316, 0.186, 0.016), bevel=0.005)


# --- Front seats ---
def seat_shape(lx, y, z, yc, zc, w, recline, back_len, headrest=True):
    """One seat in local x (lx = x - centre). yc/zc: cushion centre; hinge behind it."""
    ax = np.abs(lx)
    cush = sd_box(lx, y, z, (0, yc, zc - 0.035), (w, 0.255, 0.050), 0.04)
    bol = sd_capsule(ax, y, z, (w - 0.045, yc - 0.20, zc + 0.012), (w - 0.045, yc + 0.20, zc + 0.022), 0.043)
    cush = smin(cush, bol, 0.03)
    yh, zh = yc + 0.235, zc - 0.03
    sa, ca = math.sin(recline), math.cos(recline)
    dy, dz = y - yh, z - zh
    along = dy * sa + dz * ca
    across = dy * ca - dz * sa
    back = sd_box(lx, across, along, (0, 0.0, back_len / 2 + 0.03), (w, 0.065, back_len / 2), 0.045)
    bb = sd_capsule(ax, across, along, (w - 0.040, -0.035, 0.10), (w - 0.050, -0.030, back_len - 0.12), 0.046)
    back = smin(back, bb, 0.035)
    d = smin(cush, back, 0.03)
    if headrest:
        hr = sd_box(lx, across, along, (0, 0.005, back_len + 0.15), (min(w, 0.27) * 0.5, 0.045, 0.085), 0.04)
        d = np.minimum(d, hr)
    return d


def front_seat_sdf(x, y, z):
    lx = x - 0.40
    d = seat_shape(lx, y, z, -0.02, 0.64, 0.255, 0.36, 0.68)
    base = sd_box(lx, y, z, (0, -0.02, 0.50), (0.20, 0.22, 0.075), 0.02)
    rails = sd_box(np.abs(lx), y, z, (0.17, -0.02, 0.43), (0.018, 0.30, 0.018), 0.006)
    return np.minimum(d, np.minimum(base, rails))


def seat_rule(C, N):
    x, y, z = C.T
    out = np.full(len(C), 'Leather', object)
    out[z < 0.555] = 'Interior_Plastic'
    out[(z < 0.46)] = 'Metal_Brake'
    posts = (z > 1.25) & (z < 1.36) & (np.abs(np.abs(x - np.round(x / 0.4) * 0.4) - 0.07) < 0.012)
    out[posts] = 'Metal_Chrome'
    return out


_fs = sdf_multi('Seat_FR_mesh', front_seat_sdf, (0.10, -0.35, 0.40), (0.70, 0.62, 1.52), IVOX, 5200, seat_rule, sharp=75)
_fl = duplicate(_fs, 'Seat_FL_mesh')
_fl.data = mirrored_mesh(_fs, 'Seat_FL_data', front_seat_sdf)
PART_LIST.append((_fl, 'Body'))


def rear_bench_sdf(x, y, z):
    d = seat_shape(x, y, z, 0.80, 0.685, 0.66, 0.40, 0.62, headrest=False)
    for hx in (-0.40, 0.0, 0.40):
        lx = x - hx
        yh, zh = 0.80 + 0.235, 0.655
        sa, ca = math.sin(0.40), math.cos(0.40)
        along = (y - yh) * sa + (z - zh) * ca
        across = (y - yh) * ca - (z - zh) * sa
        hr = sd_box(lx, across, along, (0, 0.012, 0.73), (0.125, 0.04, 0.07), 0.035)
        d = np.minimum(d, hr)
    # 60/40 split seam.
    d = smax(d, -smax(np.abs(x - 0.14) - 0.007, -(z - 0.72), 0.004), 0.004)
    return cabin_clip(d, x, y, z, 0.004)


sdf_multi('RearBench', rear_bench_sdf, (-0.80, 0.50, 0.46), (0.80, 1.40, 1.50), IVOX, 8000, seat_rule, sharp=75)
def back_point(yh, zh, rec, along, across=0.0):
    sa, ca = math.sin(rec), math.cos(rec)
    return (yh + along * sa + across * ca, zh + along * ca - across * sa)


for px in (-0.47, -0.33, 0.33, 0.47):
    a, b = back_point(0.215, 0.61, 0.36, 0.67), back_point(0.215, 0.61, 0.36, 0.765)
    tube('HeadrestPost', [(px, *a), (px, *b)], 0.0065, 'Metal_Chrome', res=8)
for hx in (-0.40, 0.0, 0.40):
    for dx in (-0.065, 0.065):
        a, b = back_point(1.035, 0.655, 0.40, 0.60), back_point(1.035, 0.655, 0.40, 0.675)
        tube('HeadrestPost', [(hx + dx, *a), (hx + dx, *b)], 0.0065, 'Metal_Chrome', res=8)
for hx in (-0.40, 0.40):
    # Recline levers and buckle stalks.
    prim('BuckleStalk', 'box', 'Cavity_Black', loc=(hx * 0.45 + (0.06 if hx < 0 else -0.06), 1.01, 0.72), size=(0.03, 0.02, 0.07), bevel=0.006)
for sx in (-0.40, 0.40):
    prim('Buckle', 'box', 'Cavity_Black', loc=(sx - math.copysign(0.285, sx), 0.16, 0.66),
         rot=(0.35, 0, 0), size=(0.032, 0.022, 0.085), bevel=0.006)
    prim('SeatSideTrim', 'box', 'Interior_Plastic', loc=(sx + math.copysign(0.262, sx), -0.02, 0.54), size=(0.02, 0.44, 0.10), bevel=0.008)


# --- Steering wheel and column ---
SW_C = Vector((-0.40, -0.47, 0.99))
SW_N = Vector((0, 0.90, 0.43)).normalized()
SW_U = Vector((1, 0, 0))
SW_V = SW_N.cross(SW_U).normalized()


def steering_sdf(x, y, z):
    px, py, pz = x - SW_C.x, y - SW_C.y, z - SW_C.z
    u = px * SW_U.x + py * SW_U.y + pz * SW_U.z
    v = px * SW_V.x + py * SW_V.y + pz * SW_V.z
    w = px * SW_N.x + py * SW_N.y + pz * SW_N.z
    rim = np.hypot(np.hypot(u, v * 1.04) - 0.183, w * 0.85) - 0.0165
    hub = sd_box(u, v, w, (0, -0.01, -0.012), (0.070, 0.060, 0.030), 0.028)
    sp = np.minimum(sd_capsule(u, v, w, (0.05, -0.01, -0.01), (0.175, 0.00, 0.0), 0.0125),
                    sd_capsule(u, v, w, (-0.05, -0.01, -0.01), (-0.175, 0.00, 0.0), 0.0125))
    sp = np.minimum(sp, sd_capsule(u, v, w, (0, -0.06, -0.015), (0, -0.175, 0.0), 0.014))
    col = sd_capsule(u, v, w, (0, 0, -0.04), (0, 0, -0.30), 0.032)
    shroud = sd_box(u, v, w, (0, -0.012, -0.22), (0.065, 0.055, 0.12), 0.03)
    d = smin(rim, sp, 0.012)
    d = smin(d, hub, 0.015)
    return np.minimum(d, smin(col, shroud, 0.02))


def steering_rule(C, N):
    px = C - np.array(SW_C)
    u, v, w = px @ np.array(SW_U), px @ np.array(SW_V), px @ np.array(SW_N)
    r = np.hypot(u, v)
    out = np.full(len(C), 'Interior_Plastic', object)
    out[(r > 0.16) & (w > -0.04)] = 'Leather'
    out[(np.abs(r - 0.10) < 0.02) & (w > -0.03) & (np.abs(v) < 0.02)] = 'Metal_SatinAlloy'
    return out


sdf_multi('SteeringWheel', steering_sdf, (-0.62, -0.82, 0.74), (-0.18, -0.38, 1.22), 0.004 if not QUICK else 0.006, 4200, steering_rule, sharp=70)
for k, dx in enumerate((-0.10, 0.07)):
    prim('Pedal', 'box', 'Interior_Plastic', loc=(-0.40 + dx, -0.93, 0.57 + 0.03 * k), rot=(-0.85, 0, 0),
         size=(0.075 if k == 0 else 0.045, 0.012, 0.11 if k == 0 else 0.16), bevel=0.004)
prim('FootRest', 'box', 'Metal_SatinAlloy', loc=(-0.66, -0.88, 0.52), rot=(-0.9, 0, 0), size=(0.07, 0.01, 0.16), bevel=0.004)

# --- Seat belts (stowed: from the pillar D-ring down the pillar trim to the sill anchor) ---
for sx in (-1, 1):
    top = (sx * 0.80, 0.115, 1.36)
    pts = [top, (sx * 0.79, 0.135, 1.10), (sx * 0.775, 0.15, 0.80), (sx * 0.77, 0.16, 0.52)]
    ribbon('Belt_Front', pts, 0.046, 'Cavity_Black', thick=0.0025, up=(1, 0, 0))
    prim('DRing', 'box', 'Metal_Chrome', loc=(sx * 0.803, 0.11, 1.385), size=(0.010, 0.060, 0.035), bevel=0.004)
    rtop = (sx * 0.71, 1.13, 1.42)
    pts = [rtop, (sx * 0.70, 1.12, 1.25), (sx * 0.66, 1.105, 1.08)]
    ribbon('Belt_Rear', pts, 0.046, 'Cavity_Black', thick=0.0025, up=(0, 1, 0))

# --- Overhead: visors, mirror, grab handles, dome lamp ---
def roof_in(x, y):
    return surface_z(inner_sdf, x, y, 1.2, 2.0)


for sx in (-0.37, 0.37):
    vz = min(roof_in(sx + dx, yy) for dx in (-0.18, 0.18) for yy in (-0.16, 0.0)) - 0.016
    prim('Visor', 'box', 'Headliner', loc=(sx, -0.08, vz), rot=(-0.04, 0, 0), size=(0.36, 0.16, 0.022), bevel=0.009)
_wo, _wv, _ww = (np.array(WS_PLANE[i], float) for i in (0, 2, 3))
_mb = _wo + 0.70 * _wv                       # stalk foot on the glass
_mc = _mb - 0.075 * _ww + np.array([0, 0.01, 0])
prim('RearViewMirror', 'box', 'Interior_Plastic', loc=tuple(_mc), rot=(0.12, 0, 0), size=(0.24, 0.035, 0.065), bevel=0.012)
prim('RearViewGlass', 'box', 'Metal_Chrome', loc=tuple(_mc + np.array([0, 0.019, 0])), rot=(0.12, 0, 0), size=(0.222, 0.004, 0.050), bevel=0.008)
tube('MirrorStalk', [tuple(_mc + np.array([0, 0.0, 0.03])), tuple(_mb - 0.008 * _ww)], 0.008, 'Interior_Plastic')
prim('MirrorFoot', 'box', 'Interior_Plastic', loc=tuple(_mb - 0.012 * _ww), rot=(math.atan2(_wv[2], _wv[1]), 0, 0), size=(0.06, 0.07, 0.016), bevel=0.006)
_sz = min(roof_in(sx, sy) for sx in (-0.56, 0.0, 0.56) for sy in (-0.06, 0.5, 1.06)) - 0.012
prim('SunShade', 'box', 'Headliner', loc=(0, 0.50, _sz), size=(1.12, 1.14, 0.008), bevel=0.003)   # closed sliding shade
prim('OverheadConsole', 'box', 'Interior_Plastic', loc=(0, -0.05, roof_in(0, -0.05) - 0.02), size=(0.26, 0.17, 0.035), bevel=0.012)


# --- Door cards (parented to the door pivots) ---
DOORF2D = Field2D(DOOR_F, 0.004, 0.08)
DOORR2D = Field2D(DOOR_R, 0.004, 0.08)


def door_card_fn(field, side, y0, y1):
    def fn(x, y, z):
        I = inner_sdf(x, y, z)
        g = field(y, z) + 0.035
        d = smax(smax(-(I + 0.001), I + 0.028, 0.004), g, 0.01)
        d = smax(d, smax(z - 1.10, 0.47 - z, 0.01), 0.01)
        arm = smax(smax(-(I + 0.001), I + 0.085, 0.01), smax(np.abs(z - 0.80) - 0.03, np.abs(y - (y0 + y1) / 2) - (y1 - y0) * 0.30, 0.02), 0.01)
        pocket = smax(smax(-(I + 0.001), I + 0.060, 0.01), smax(np.abs(z - 0.56) - 0.07, np.abs(y - (y0 + y1) / 2) - (y1 - y0) * 0.36, 0.02), 0.01)
        d = np.minimum(d, smax(arm, g, 0.01))
        d = np.minimum(d, smax(pocket, g, 0.01))
        d = smax(d, -smax(-(I + 0.072), smax(np.abs(z - 0.588) - 0.05, np.abs(y - (y0 + y1) / 2) - (y1 - y0) * 0.33, 0.01), 0.004), 0.004)
        return smax(d, -(x * side - 0.30), 0.01)
    return fn


def card_rule(C, N):
    z = C[:, 2]
    out = np.full(len(C), 'Interior_Plastic', object)
    out[(z > 0.86) & (z < 0.98)] = 'Leather'
    out[(z > 0.765) & (z < 0.835)] = 'Leather'
    return out


for door, field, side, y0, y1 in (('Door_FL', DOORF2D, -1, -0.88, 0.06), ('Door_FR', DOORF2D, 1, -0.88, 0.06),
                                  ('Door_RL', DOORR2D, -1, 0.08, 0.95), ('Door_RR', DOORR2D, 1, 0.08, 0.95)):
    lo = (0.55 if side > 0 else -1.0, y0 - 0.06, 0.42)
    hi = (1.0 if side > 0 else -0.55, y1 + 0.25, 1.16)
    sdf_multi('DoorCard_' + door, door_card_fn(field, side, y0, y1), lo, hi, 0.007 if not QUICK else 0.01, 2400, card_rule, door, sharp=60)
    ym = (y0 + y1) / 2 + 0.12 * (1 if door.endswith(('FL', 'FR')) else -0.5)
    xs = surface_x(inner_sdf, ym, 0.90, side, 0.3, 1.1)
    prim('DoorPull', 'box', 'Metal_SatinAlloy', door, loc=(xs - side * 0.040, ym - 0.08, 0.905), size=(0.012, 0.10, 0.022), bevel=0.005)
    prim('Speaker', 'cyl', 'Cavity_Black', door, loc=(xs - side * 0.030, (y0 + y1) / 2 - 0.12, 0.60), rot=(0, math.pi / 2, 0),
         size=(0.065, 0.065, 0.012), verts=24, bevel=0.003)
log('interior done')



# ----------------------------------------------------------------------------------------
# Engine bay: firewall, radiator pack, transverse engine with sculpted cover, strut towers,
# battery, reservoirs, air box and hoses. Everything sits below the closed hood skin.
# ----------------------------------------------------------------------------------------
MARK_BAY = len(PART_LIST)
log('engine bay...')


def firewall_sdf(x, y, z):
    d = smax(np.abs(y + 1.108) - 0.006, z - 1.07, 0.004)
    return cabin_clip(d, x, y, z, 0.001)


sdf_part('Firewall', firewall_sdf, (-1.0, -1.125, 0.24), (1.0, -1.09, 1.10), 0.006, 1400, 'Paint', sharp=60)
# Insulation blanket on the firewall's engine side, plenum box under the cowl.
prim('FirewallPad', 'box', 'Cavity_Black', loc=(0, -1.120, 0.80), size=(1.10, 0.012, 0.36), bevel=0.006)
prim('Plenum', 'box', 'Plastic_Textured', loc=(0, -1.075, 1.035), size=(1.40, 0.07, 0.05), bevel=0.012)


def engine_cover_sdf(x, y, z):
    base = sd_box(x, y, z, (0.03, -1.62, 0.875), (0.30, 0.205, 0.040), 0.035)
    top = sd_box(x, y, z, (0.03, -1.63, 0.915), (0.215, 0.15, 0.022), 0.022)
    d = smin(base, top, 0.035)
    for k in range(4):   # four sculpted flutes across the top
        d = smax(d, -sd_box(x, y, z, (0.03 + (k - 1.5) * 0.095, -1.63, 0.942), (0.018, 0.12, 0.012), 0.008), 0.004)
    return d


sdf_part('EngineCover', engine_cover_sdf, (-0.31, -1.86, 0.80), (0.37, -1.38, 0.97), 0.003, 2600, 'Plastic_Textured', sharp=55)
prim('EngineBlock', 'box', 'Metal_Brake', loc=(0.03, -1.60, 0.62), size=(0.64, 0.40, 0.42), bevel=0.03)
prim('CamCarrier', 'box', 'Wheel_Alloy', loc=(0.03, -1.60, 0.82), size=(0.58, 0.28, 0.06), bevel=0.012)
prim('Transmission', 'box', 'Wheel_Alloy', loc=(-0.43, -1.56, 0.56), size=(0.26, 0.34, 0.30), bevel=0.05)
prim('ExhaustShield', 'box', 'Metal_SatinAlloy', loc=(0.03, -1.83, 0.62), size=(0.54, 0.02, 0.20), bevel=0.008)
prim('OilCap', 'cyl', 'Trim_GlossBlack', loc=(0.21, -1.52, 0.953), size=(0.026, 0.026, 0.018), verts=20, bevel=0.003)
prim('DipstickLoop', 'torus', 'Metal_SatinAlloy', loc=(-0.20, -1.82, 0.92), rot=(math.pi / 2, 0, 0), size=(0.014, 0.0035, 1),
     verts=16, minor=6)
# Radiator pack behind the grille, fan shroud and upper tie bar with the hood latch.
prim('Radiator', 'box', 'Cavity_Black', loc=(0, -2.15, 0.66), size=(1.10, 0.05, 0.40), bevel=0.006)
prim('FanShroud', 'box', 'Plastic_Textured', loc=(0, -2.10, 0.66), size=(0.98, 0.04, 0.36), bevel=0.01)
for fx in (-0.24, 0.24):
    prim('FanHub', 'cyl', 'Cavity_Black', loc=(fx, -2.075, 0.66), rot=(math.pi / 2, 0, 0), size=(0.16, 0.16, 0.02), verts=28, bevel=0.004)
prim('TieBar', 'box', 'Paint', loc=(0, -2.16, 0.905), size=(1.38, 0.09, 0.05), bevel=0.01)
prim('HoodLatch', 'box', 'Metal_Brake', loc=(0, -2.15, 0.935), size=(0.07, 0.05, 0.03), bevel=0.006)
# Strut towers on the wheel tubs.
for sx in (-1, 1):
    prim('StrutTower', 'cyl', 'Paint', loc=(sx * 0.64, AXLE_F, 0.89), size=(0.095, 0.095, 0.14), verts=32, bevel=0.012)
    prim('StrutTop', 'cyl', 'Metal_Brake', loc=(sx * 0.64, AXLE_F, 0.966), size=(0.046, 0.046, 0.016), verts=24, bevel=0.004)
    for k in range(3):
        a = 2 * math.pi * k / 3 + 0.4
        prim('StrutBolt', 'cyl', 'Metal_SatinAlloy', loc=(sx * 0.64 + 0.072 * math.cos(a), AXLE_F + 0.072 * math.sin(a), 0.963),
             size=(0.009, 0.009, 0.012), verts=6)
# Battery (passenger side front), coolant and washer reservoirs, brake master cylinder, fuse box, air box.
prim('Battery', 'box', 'Cavity_Black', loc=(0.47, -1.88, 0.74), size=(0.24, 0.18, 0.19), bevel=0.008)
prim('BatteryCover', 'box', 'Plastic_Textured', loc=(0.47, -1.88, 0.842), size=(0.245, 0.185, 0.018), bevel=0.006)
prim('TerminalPos', 'box', 'Lens_Red', loc=(0.40, -1.82, 0.858), size=(0.035, 0.03, 0.02), bevel=0.005)
prim('TerminalNeg', 'cyl', 'Metal_Brake', loc=(0.55, -1.82, 0.856), size=(0.012, 0.012, 0.02), verts=12)
prim('CoolantTank', 'box', 'Headliner', loc=(0.50, -1.30, 0.86), size=(0.14, 0.16, 0.13), bevel=0.025)
prim('CoolantCap', 'cyl', 'Cavity_Black', loc=(0.50, -1.33, 0.935), size=(0.026, 0.026, 0.02), verts=20, bevel=0.003)
prim('WasherTank', 'box', 'Headliner', loc=(-0.62, -1.98, 0.80), size=(0.12, 0.14, 0.16), bevel=0.025)
prim('WasherCap', 'cyl', 'Trim_GlossBlack', loc=(-0.62, -1.98, 0.89), size=(0.022, 0.022, 0.02), verts=20, bevel=0.003)
prim('BrakeBooster', 'cyl', 'Cavity_Black', loc=(-0.40, -1.155, 0.82), rot=(math.pi / 2, 0, 0), size=(0.12, 0.12, 0.08), verts=36, bevel=0.01)
prim('MasterCylinder', 'cyl', 'Wheel_Alloy', loc=(-0.40, -1.25, 0.82), rot=(math.pi / 2, 0, 0), size=(0.028, 0.028, 0.12), verts=16, bevel=0.003)
prim('BrakeFluidTank', 'box', 'Headliner', loc=(-0.40, -1.25, 0.88), size=(0.10, 0.06, 0.06), bevel=0.012)
prim('BrakeFluidCap', 'cyl', 'Cavity_Black', loc=(-0.40, -1.25, 0.918), size=(0.02, 0.02, 0.015), verts=16)
prim('FuseBox', 'box', 'Cavity_Black', loc=(0.42, -1.55, 0.84), size=(0.13, 0.20, 0.09), bevel=0.012)
prim('AirBox', 'box', 'Plastic_Textured', loc=(-0.48, -1.92, 0.80), size=(0.26, 0.32, 0.15), bevel=0.03)
prim('AirBoxLid', 'box', 'Plastic_Textured', loc=(-0.48, -1.92, 0.885), size=(0.27, 0.33, 0.02), bevel=0.008)
tube('IntakeDuct', [(-0.40, -1.78, 0.84), (-0.33, -1.68, 0.88), (-0.18, -1.62, 0.88), (-0.06, -1.58, 0.86)], 0.036, 'Cavity_Black', res=12)
tube('UpperHose', [(0.28, -2.11, 0.82), (0.29, -1.98, 0.86), (0.24, -1.86, 0.85), (0.20, -1.80, 0.80)], 0.019, 'Cavity_Black', res=10)
tube('LowerHose', [(-0.30, -2.11, 0.52), (-0.24, -1.95, 0.48), (-0.12, -1.84, 0.50)], 0.019, 'Cavity_Black', res=10)
tube('HeaterHoses', [(0.18, -1.42, 0.72), (0.22, -1.25, 0.76), (0.20, -1.13, 0.80)], 0.011, 'Cavity_Black', res=8)
tube('WiringLoom', [(0.40, -1.62, 0.86), (0.30, -1.45, 0.90), (0.0, -1.38, 0.90), (-0.30, -1.36, 0.88)], 0.010, 'Cavity_Black', res=8)
log('engine bay done')


# ----------------------------------------------------------------------------------------
# Cargo area: carpeted load floor, moulded side liners over the wheel tubs, sill scuff
# plate, striker/latch, tie-down rings, boot lamps, tailgate trim and roof hinges.
# ----------------------------------------------------------------------------------------
MARK_CARGO = len(PART_LIST)
log('cargo...')
CARGO_FLOOR_Z = 0.70
CARGO_LO, CARGO_HI = (-0.50, 1.30, CARGO_FLOOR_Z), (0.50, 2.15, 1.15)


def cargo_floor_sdf(x, y, z):
    d = smax(np.abs(z - (CARGO_FLOOR_Z - 0.016)) - 0.016, 1.09 - y, 0.004)
    return cabin_clip(d, x, y, z, 0.002)


sdf_part('CargoFloor', cargo_floor_sdf, (-1.0, 1.05, 0.62), (1.0, 2.46, 0.76), 0.006, 2600, 'Carpet', sharp=60, uvscale=4.0)


def gate_zone(x, y, z):
    """Negative inside the closed tailgate's swept region (exclude body-fixed trim there)."""
    return np.maximum(np.maximum(0.792 - z, 2.075 - y), np.abs(x) - 0.745)


def cargo_liner_sdf(x, y, z):
    inn = inner_sdf(x, y, z)
    d = smax(-(inn + 0.001), inn + 0.024, 0.004)
    d = smax(d, smax(1.235 - y, y - 2.40, 0.01), 0.01)
    d = smax(d, smax(CARGO_FLOOR_Z - 0.02 - z, z - 1.125, 0.01), 0.01)
    d = smax(d, 0.30 - np.abs(x), 0.01)
    return smax(d, -gate_zone(x, y, z), 0.004)


sdf_part('CargoLiner', cargo_liner_sdf, (-1.0, 1.20, 0.64), (1.0, 2.45, 1.16), 0.005, 4200, 'Interior_Plastic', sharp=60)
SILL_IN = surface_y(inner_sdf, 0.0, 0.76, 1, 1.6, 2.6)
SILL_OUT = surface_y(body_sdf, 0.0, 0.79, 1, 1.6, 2.6)
SILL_MID = (SILL_IN + SILL_OUT) / 2
log('rear sill', round(SILL_IN, 3), round(SILL_OUT, 3))
prim('SillScuff', 'box', 'Metal_SatinAlloy', loc=(0, SILL_MID - 0.004, 0.7965), size=(1.12, SILL_OUT - SILL_IN - 0.006, 0.008), bevel=0.003)
tube('Striker', [(-0.022, SILL_MID, 0.800), (-0.022, SILL_MID, 0.818), (0.022, SILL_MID, 0.818), (0.022, SILL_MID, 0.800)],
     0.0045, 'Metal_Chrome', res=8)
for tx, ty in ((-0.42, 1.38), (0.42, 1.38), (-0.42, 2.12), (0.42, 2.12)):
    prim('TieDownBase', 'box', 'Metal_Brake', loc=(tx, ty, CARGO_FLOOR_Z + 0.003), size=(0.05, 0.03, 0.008), bevel=0.003)
    prim('TieDownRing', 'torus', 'Metal_SatinAlloy', loc=(tx, ty, CARGO_FLOOR_Z + 0.008), size=(0.022, 0.0035, 1), verts=20, minor=6)
for sx in (-1, 1):
    xs = surface_x(inner_sdf, 1.98, 1.05, sx, 0.3, 1.1)
    prim('BootLamp', 'box', 'Headliner', loc=(xs - sx * 0.027, 1.98, 1.06), size=(0.012, 0.09, 0.03), bevel=0.004)
    prim('CargoHook', 'box', 'Cavity_Black', loc=(xs - sx * 0.030, 1.62, 1.07), size=(0.02, 0.03, 0.05), bevel=0.006)
_xs = surface_x(inner_sdf, 1.75, 0.95, -1, 0.3, 1.1)
prim('Socket12V', 'cyl', 'Cavity_Black', loc=(_xs + 0.028, 1.75, 0.95), rot=(0, math.pi / 2, 0), size=(0.016, 0.016, 0.01), verts=16)


def gate_trim_sdf(x, y, z):
    inn = inner_sdf(x, y, z)
    d = smax(-(inn + 0.001), inn + 0.030, 0.004)
    d = smax(d, gate_zone(x, y, z) + 0.012, 0.006)
    return smax(d, z - 1.17, 0.01)


sdf_part('TailgateTrim', gate_trim_sdf, (-0.80, 2.0, 0.78), (0.80, 2.46, 1.19), 0.005, 2600, 'Interior_Plastic', 'Tailgate', sharp=60)
_gy = surface_y(inner_sdf, 0.0, 0.86, 1, 1.6, 2.6) - 0.030
prim('GatePull', 'box', 'Cavity_Black', 'Tailgate', loc=(0, _gy, 0.86), size=(0.16, 0.012, 0.035), bevel=0.006)
prim('GateLatch', 'box', 'Metal_Brake', 'Tailgate', loc=(0, surface_y(inner_sdf, 0.0, 0.835, 1, 1.6, 2.6) - 0.022, 0.835), size=(0.07, 0.03, 0.04), bevel=0.006)
for sx in (-1, 1):
    hx, hy, pz = sx * 0.42, PIVOTS['Tailgate'][1], PIVOTS['Tailgate'][2]
    prim('HingeBody', 'box', 'Cavity_Black', loc=(hx, hy - 0.023, pz - 0.012), size=(0.05, 0.05, 0.03), bevel=0.006)
    tube('HingeArm', [(hx, hy - 0.013, pz - 0.006), (hx, hy + 0.027, pz - 0.030), (hx, hy + 0.077, pz - 0.034)], 0.010, 'Cavity_Black',
         'Tailgate', res=8)
    prim('HingePin', 'cyl', 'Metal_SatinAlloy', loc=(hx, hy, pz), rot=(0, math.pi / 2, 0), size=(0.008, 0.008, 0.06), verts=12)
log('cargo done')


def hide_left_doors(hide=True):
    for o, par in PART_LIST + GLASS_OBJS:
        if par in ('Door_FL', 'Door_RL'):
            o.hide_render = hide


def cabin_light():
    d = bpy.data.lights.new('Cabin_Fill', 'AREA')
    d.energy, d.size, d.size_y = 30, 1.0, 1.4
    o = bpy.data.objects.new('Cabin_Fill', d)
    bpy.context.scene.collection.objects.link(o)
    o.location = (0, 0.2, 1.52)
    return o


if STAGE == 'int':
    hide_left_doors()
    cabin_light()
    stage_shots('int', [('cabin', (-0.25, 1.05, 1.32), (-0.15, -0.6, 0.95), 22), ('rear', (0.0, -0.45, 1.40), (0.0, 0.9, 0.80), 22),
                        ('side', (-2.4, 0.15, 1.25), (0, 0.05, 0.85), 28)])
    sys.exit(0)


# ----------------------------------------------------------------------------------------
# Runtime nodes: seats (H-points), cargo marker/volume, lamp nodes, glass, hierarchy.
# ----------------------------------------------------------------------------------------
SEATS = [('driver', 'door_fl', -0.40, 0.09, 0.73, 0.25), ('front-passenger', 'door_fr', 0.40, 0.09, 0.73, 0.25),
         ('rear-left', 'door_rl', -0.40, 0.90, 0.78, 0.72), ('rear-right', 'door_rr', 0.40, 0.90, 0.78, 0.72)]
SEAT_NODES = [empty('Seat_' + sid, (x, y, z), BODY, 0.08) for sid, _, x, y, z, _ in SEATS]
CARGO_NODE = empty('Cargo', (0, (CARGO_LO[1] + CARGO_HI[1]) / 2, CARGO_FLOOR_Z), BODY, 0.2)
_cv = mesh_from_arrays('CargoVolume', [(CARGO_LO[0] if i & 1 == 0 else CARGO_HI[0], CARGO_LO[1] if i & 2 == 0 else CARGO_HI[1],
                                        CARGO_LO[2] if i & 4 == 0 else CARGO_HI[2]) for i in range(8)],
                       quads=[(0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5)])
set_mats(_cv, ['__cargo_volume'])
_cv.hide_render = True
_cv['runtime'] = 'hidden usable cargo volume'

NODE = {o.name: o for o in [ROOTOBJ, BODY, *PIVOT.values(), *STEER_NODES.values(), *WHEEL_NODES.values()]}


def parent_keep(o, p):
    mw = o.matrix_world.copy()
    o.parent = p
    o.matrix_parent_inverse.identity()
    o.matrix_world = mw


def role_of(i):
    return 'Interior' if MARK_INT <= i < MARK_BAY else 'EngineBay' if MARK_BAY <= i < MARK_CARGO else \
        'Cargo' if i >= MARK_CARGO else 'Exterior'


def assemble():
    """Parent everything to its pivot, then merge per (pivot, role) so each rigid part is one node."""
    bpy.context.view_layer.update()
    groups = {}
    for i, (o, par) in enumerate(PART_LIST):
        if o.name not in bpy.data.objects:
            continue
        parent_keep(o, NODE[par])
        if o.get('keep'):
            continue
        role = role_of(i) if par == 'Body' else ('Trim' if par in ('Tailgate',) and i >= MARK_CARGO else
                                                ('Interior' if MARK_INT <= i < MARK_BAY else 'Shell'))
        if par.startswith(('Wheel_', 'Steer_')):
            role = 'Assembly'
        groups.setdefault((par, role), []).append(o)
    for o, par in GLASS_OBJS:
        parent_keep(o, NODE[par])
    for node, objs in LAMPS.items():
        lamp = join(objs, node)
        parent_keep(lamp, BODY)
    parent_keep(_cv, BODY)
    merged = {}
    heavy = sorted(((tri_count(o), o.name) for objs in groups.values() for o in objs), reverse=True)[:40]
    log('heaviest parts', heavy)
    # LOD0 budget: weighted collapse of the heaviest parts, then restore the analytic (SDF) normals.
    parts = [o for objs in groups.values() for o in objs] + [o for o in bpy.data.objects if o.get('keep')]
    fixed = sum(tri_count(o) for o, _ in GLASS_OBJS) + sum(tri_count(bpy.data.objects[n]) for n in LAMPS)
    tris = {o: tri_count(o) for o in parts}
    budget = LOD0_BUDGET - fixed
    hero = ('Rim_', 'head_', 'tail_', 'HeadHousing', 'HeadBezel', 'Projector', 'Tire_', 'Mirror_', 'Handle_', 'bumper_r', 'Body_Shell', 'SteeringWheel', 'arch_', 'hood', 'door_f')
    soft = {i for i, (o, par) in enumerate(PART_LIST) if i >= MARK_INT}
    soft_objs = {PART_LIST[i][0] for i in soft if PART_LIST[i][0].name in bpy.data.objects}

    stuck = set()   # protected panels that cannot shrink further (rim vertices are kept)

    def weight(o):
        return 0.0 if (o.name.startswith(hero) or o in stuck) else 0.75 if o in soft_objs else 1.0
    lo = 1.0
    for _pass in range(4):
        tris = {o: tri_count(o) for o in parts}
        if sum(tris.values()) <= budget:
            break
        lo, hi = 0.0, 4.0
        for _ in range(50):
            k = (lo + hi) / 2
            tot = sum(t if (t < 250 or weight(o) == 0) else t * min(1.0, k * weight(o)) for o, t in tris.items())
            lo, hi = (k, hi) if tot < budget else (lo, k)
        for o, t in tris.items():
            r = min(1.0, lo * weight(o))
            if t >= 250 and 0 < r < 0.98:
                if 'shell_skin' in o:
                    decimate_keep(o, int(t * r), classify(o, bool(o['shell_skin']))[0] == 2)
                    if tri_count(o) > 0.9 * t:
                        stuck.add(o)
                else:
                    decimate(o, int(t * r))
                cb = RENORMAL.get(o.as_pointer())
                if cb:
                    cb(o)
        log('LOD0 budget pass %d ratio %.3f -> %d tris' % (_pass, lo, sum(tri_count(o) for o in parts) + fixed))
    for objs in groups.values():
        for o in objs:
            if o.data.users > 1:
                o.data = o.data.copy()
    for (par, role), objs in groups.items():
        o = join(objs, '%s_%s' % (par, role))
        o.data.name = o.name
        merged[(par, role)] = o
    return merged


def animate_parts():
    for pid, (node, kind, side, axis, ang, secs, lock) in PART_DEFS.items():
        o = PIVOT[node]
        comp = 2 if axis == 'Z' else 0
        o.rotation_mode = 'XYZ'
        o.rotation_euler[comp] = 0.0
        o.keyframe_insert(data_path='rotation_euler', index=comp, frame=1)
        o.rotation_euler[comp] = ang
        o.keyframe_insert(data_path='rotation_euler', index=comp, frame=31)
        o.animation_data.action.name = 'Open_' + node
        o.rotation_euler[comp] = 0.0
        o['vehicle_part'] = pid
    bpy.context.scene.frame_start, bpy.context.scene.frame_end = 1, 31
    bpy.context.scene.frame_set(1)


def gl(v):
    """Blender (x, y, z) -> glTF (x, z, -y), rounded."""
    return [round(float(v[0]), 4), round(float(v[2]), 4), round(float(-v[1]), 4)]


DYNAMICS = {
    'massKg': 1840, 'wheelbaseM': WHEELBASE, 'trackM': TRACK, 'radiusM': WHEEL_R,
    'centerM': [0, 0.70, 0.04], 'chassisSizeM': [1.94, 1.24, 4.70], 'chassisOffsetM': [0, 0.93, 0],
    'restM': 0.30, 'compressionM': 0.19, 'droopM': 0.18,
    'springNPerM': 42000, 'damperNsPerM': 5300, 'antiRollNPerM': 9800,
    'grip': 0.98, 'longitudinalStiffnessN': 60000, 'corneringStiffnessN': 36000,
    'wheelInertia': 1.75, 'brakeN': 6900, 'handbrakeN': 6400, 'rollingN': 34,
    'handbrakeGrip': 0.56, 'maxSteerRad': 0.46, 'drag': 0.52, 'downforce': 0,
    'finalDrive': 3.68, 'reverseRatio': 3.30, 'efficiency': 0.85, 'reverseLimitMps': 9.0,
    'ratios': [4.04, 2.37, 1.56, 1.16, 0.85, 0.67],
    'torqueCurve': [[750, 165], [1500, 330], [2100, 350], [4000, 350], [5200, 300], [6200, 0]],
    'idleRpm': 750, 'launchRpm': 1500, 'shiftUpRpm': 5600, 'shiftDownRpm': 2100,
}


def write_sidecars(counts):
    bpy.context.view_layer.update()
    parts = {}
    for pid, (node, kind, side, axis, ang, secs, lock) in PART_DEFS.items():
        parts[pid] = {'node': node, 'kind': kind, 'side': side, 'pivot': gl(PIVOT[node].matrix_world.translation),
                      'axis': [0, 1, 0] if axis == 'Z' else [1, 0, 0], 'openAngleRad': ang, 'openSeconds': secs, 'lockable': lock}
    size = [CARGO_HI[0] - CARGO_LO[0], CARGO_HI[2] - CARGO_LO[2], CARGO_HI[1] - CARGO_LO[1]]
    centre = [(a + b) / 2 for a, b in zip(CARGO_LO, CARGO_HI)]
    cargo = {'node': 'Cargo', 'part': 'tailgate', 'sizeM': [round(v, 3) for v in size], 'offsetM': gl(centre),
             'capacityL': int(round(size[0] * size[1] * size[2] * 1000)), 'accessFraction': 0.6,
             'maxItemM': [round(v, 3) for v in size]}
    data = {'asset': ASSET, 'schema': 2, 'dimensionsM': DIMENSIONS, 'forward': [0, 0, 1], 'up': [0, 1, 0],
            'wheelRadiusM': WHEEL_R, 'wheelbaseM': WHEELBASE, 'parts': parts, 'cargo': cargo,
            'fuel': {'capacityL': 64, 'amountL': 30, 'kind': 'petrol'}, 'battery': {'capacityWh': 840, 'voltage': 12.6},
            'dynamics': DYNAMICS,
            'source': 'src/vehicles/%s.blend' % ASSET, 'model': 'export/vehicles/%s.glb' % ASSET,
            'lods': ['export/vehicles/%s.glb' % ASSET, 'export/vehicles/%s_lod1.glb' % ASSET, 'export/vehicles/%s_lod2.glb' % ASSET],
            'lodStats': counts,
            'materialNotes': 'Single tintable Paint (metallic clearcoat + flake normal). Lamp functions use separate emissive '
                             'materials at strength 0. Glass uses KHR transmission. CargoVolume uses __cargo_volume and is hidden.',
            'license': 'MIT - original geometry and materials generated by scripts/car_halden_suv.py'}
    with open(os.path.join(EXPORT, ASSET + '.vehicle.json'), 'w') as f:
        json.dump(data, f, indent=2)
    seats = []
    for (sid, door, x, y, z, ey), node in zip(SEATS, SEAT_NODES):
        sx = -1 if x < 0 else 1
        seats.append({'id': sid, 'door': door, 'position': gl(node.matrix_world.translation), 'quaternion': [0, 0, 0, 1],
                      'entry': gl((sx * 1.40, ey, 0)), 'exit': gl((sx * 1.75, ey, 0))})
    with open(os.path.join(EXPORT, ASSET + '.seats.json'), 'w') as f:
        json.dump({'schema': 'gamesystems.vehicle-seats.v1', 'seats': seats}, f, indent=2)


def runtime_objects():
    out = []

    def walk(o):
        out.append(o)
        for c in o.children:
            walk(c)
    walk(ROOTOBJ)
    return out


def stats():
    tris, mats = 0, set()
    for o in runtime_objects():
        if o.type == 'MESH':
            tris += tri_count(o)
            mats.update(m.name for m in o.data.materials if m)
    return tris, sorted(mats)


def export_glb(path):
    bpy.ops.object.select_all(action='DESELECT')
    objs = runtime_objects()
    for o in objs:
        o.hide_set(False)
        o.select_set(True)
    bpy.context.view_layer.objects.active = ROOTOBJ
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_apply=True, export_extras=True,
                              export_animations=True, export_animation_mode='ACTIONS', export_cameras=False, export_lights=False,
                              export_yup=True, export_materials='EXPORT', export_frame_range=False, export_tangents=True,
                              export_image_format='AUTO')
    tris, mats = stats()
    log('exported', os.path.basename(path), tris, 'tris', len(mats), 'materials')
    return {'triangles': tris, 'materials': len(mats), 'materialNames': mats}


# ----------------------------------------------------------------------------------------
# LOD helpers: material remaps, weighted decimation, LOD2 palette atlas.
# ----------------------------------------------------------------------------------------
LOD1_MAP = {'Cavity_Black': 'Plastic_Textured', 'Carpet': 'Plastic_Textured', 'Interior_Plastic': 'Plastic_Textured',
            'Display': 'Trim_GlossBlack', 'Metal_SatinAlloy': 'Wheel_Alloy', 'Metal_Chrome': 'Wheel_Alloy',
            'Metal_Brake': 'Wheel_Alloy', 'Lens_Clear': 'Glass_Tinted', 'Lens_Red': 'Lamp_LED_Tail', 'Headliner': 'Leather'}
LOD2_KEEP = {'Paint': 'Paint', 'Lamp_LED_Head': 'Lamp_LED_Head', 'Lamp_LED_Reverse': 'Lamp_LED_Head',
             'Lamp_LED_Tail': 'Lamp_LED_Tail', 'Lamp_LED_Brake': 'Lamp_LED_Tail', 'Lamp_LED_Indicator': 'Lamp_LED_Tail'}
ATLAS_COLORS = {'Plastic_Textured': (0.022, 0.023, 0.024), 'Trim_GlossBlack': (0.008, 0.009, 0.010),
                'Rubber_Tire': (0.018, 0.018, 0.019), 'Wheel_Alloy': (0.32, 0.33, 0.34), 'Glass_Tinted': (0.012, 0.015, 0.017),
                'Leather': (0.085, 0.048, 0.030), 'Lens_Clear': (0.70, 0.72, 0.75), 'Lens_Red': (0.45, 0.02, 0.02)}


def remap_materials(o, mapping):
    me = o.data
    for i, m in enumerate(me.materials):
        if m and m.name in mapping:
            me.materials[i] = MATS[mapping[m.name]]
    set_mats(o, list(dict.fromkeys(m.name for m in me.materials if m)))


def clear_custom_normals(o):
    with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o], selected_editable_objects=[o]):
        try:
            bpy.ops.mesh.customdata_custom_splitnormals_clear()
        except RuntimeError:
            pass


def lod_weight(o):
    n = o.name
    if n.startswith('Tire_'):
        return 0.9
    if n.endswith(('_Interior', '_EngineBay', '_Cargo', '_Trim')):
        return 0.35
    if n.endswith('_Assembly'):
        return 0.6
    return 1.0


def decimate_to(objs, target, sharp_deg=34.0):
    objs = [o for o in objs if o.type == 'MESH']
    tris = {o: tri_count(o) for o in objs}
    lo, hi = 0.0, 1.0
    for _ in range(40):
        k = (lo + hi) / 2
        total = sum(t * min(1.0, k * lod_weight(o)) for o, t in tris.items())
        lo, hi = (k, hi) if total < target else (lo, k)
    for o, t in tris.items():
        r = min(1.0, lo * lod_weight(o))
        clear_custom_normals(o)
        if r < 0.98 and t > 40:
            m = o.modifiers.new('lod', 'DECIMATE')
            m.ratio = max(r, 0.02)
            m.use_collapse_triangulate = True
            apply_modifiers(o)
        o.data.shade_smooth()
        o.data.set_sharp_from_angle(angle=math.radians(sharp_deg))


def make_atlas():
    names = list(ATLAS_COLORS)
    px = np.zeros((512, 512, 4), F32)
    px[..., 3] = 1
    for i, n in enumerate(names):
        r, c = divmod(i, 8)
        px[r * 64:(r + 1) * 64, c * 64:(c + 1) * 64, :3] = ATLAS_COLORS[n]
    img = bpy.data.images.new('LOD2_Palette', 512, 512, alpha=False)
    img.pixels.foreach_set(px.ravel())
    img.file_format = 'PNG'
    img.pack()
    m = material('LOD_Atlas', (1, 1, 1), 0.45)
    nt = m.node_tree
    tex = nt.nodes.new('ShaderNodeTexImage')
    tex.image = img
    tex.interpolation = 'Closest'
    nt.links.new(tex.outputs['Color'], nt.nodes['Principled BSDF'].inputs['Base Color'])
    return {n: ((i % 8 + 0.5) / 8, (i // 8 + 0.5) / 8) for i, n in enumerate(names)}


def apply_atlas(o, cells):
    me = o.data
    if not me.uv_layers:
        me.uv_layers.new(name='UVMap')
    uvl = me.uv_layers.active
    mi = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('material_index', mi)
    lt = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('loop_total', lt)
    names = [m.name for m in me.materials]
    cell = np.array([cells.get(n, cells['Plastic_Textured']) for n in names] or [(0, 0)], F32)
    uv = cell[np.repeat(mi, lt)]
    uvl.data.foreach_set('uv', uv.ravel())
    for i, n in enumerate(names):
        me.materials[i] = MATS[LOD2_KEEP.get(n, 'LOD_Atlas')]
    set_mats(o, list(dict.fromkeys(m.name for m in me.materials)))


# ----------------------------------------------------------------------------------------
# QA renders (Cycles) of the assembled LOD0.
# ----------------------------------------------------------------------------------------
def pose(open_nodes, frame=31):
    """Open only the named pivots (others closed) for a still."""
    saved = {}
    for pid, (node, *_rest) in PART_DEFS.items():
        o = PIVOT[node]
        saved[node] = (o.animation_data.action, o.animation_data.action_slot)
        if node not in open_nodes:
            o.animation_data.action = None
            o.rotation_euler = (0, 0, 0)
    bpy.context.scene.frame_set(frame)
    return saved


def unpose(saved):
    for node, (act, slot) in saved.items():
        PIVOT[node].animation_data.action = act
        PIVOT[node].animation_data.action_slot = slot
    bpy.context.scene.frame_set(1)


def qa_renders():
    for o in bpy.data.objects:
        if o.name == 'CargoVolume':
            o.hide_render = True
    studio, cam = setup_studio()
    out = lambda n: os.path.join(RENDERS, '%s_%s.png' % (ASSET, n))
    scene = bpy.context.scene
    if not ONLY or 'closed' in ONLY:
        shoot(cam, out('closed'), (-5.3, -6.9, 1.75), (0.05, -0.15, 0.78), 52, 1)
    if not ONLY or 'open' in ONLY:
        shoot(cam, out('open'), (-5.9, -5.6, 3.3), (0.0, -0.2, 0.85), 45, 31)
    if not ONLY or 'trunk' in ONLY:
        s = pose({'Tailgate'})
        shoot(cam, out('trunk'), (1.15, 5.9, 2.05), (0.0, 1.75, 0.86), 36, 31)
        unpose(s)
    if not ONLY or 'interior' in ONLY:
        s = pose({'Door_FL'})
        fill = cabin_light()
        key = bpy.data.lights.new('Door_Key', 'AREA')
        key.energy, key.size = 45, 1.2
        ko = bpy.data.objects.new('Door_Key', key)
        bpy.context.scene.collection.objects.link(ko)
        ko.location = (-2.2, -0.2, 1.6)
        ko.rotation_euler = (Vector((0, -0.4, 0.9)) - ko.location).to_track_quat('-Z', 'Y').to_euler()
        shoot(cam, out('interior'), (-1.38, -0.02, 1.40), (0.20, -0.60, 0.86), 16, 31)
        bpy.data.objects.remove(ko, do_unlink=True)
        bpy.data.objects.remove(fill, do_unlink=True)
        unpose(s)
    if not ONLY or 'bay' in ONLY:
        s = pose({'Hood'})
        shoot(cam, os.path.join(SCRATCH, 'qa_bay.png'), (-1.9, -3.9, 2.25), (0.0, -1.6, 0.80), 34, 31)
        unpose(s)
    if 'extra' in ONLY:
        shoot(cam, os.path.join(SCRATCH, 'qa_rear.png'), (4.6, 6.4, 1.7), (0, 0.4, 0.8), 52, 1)
        shoot(cam, os.path.join(SCRATCH, 'qa_side.png'), (-10.5, 0, 0.95), (0, 0, 0.85), 50, 1)
        shoot(cam, os.path.join(SCRATCH, 'qa_front.png'), (-0.9, -8.5, 1.1), (0, 0, 0.8), 50, 1)
        shoot(cam, os.path.join(SCRATCH, 'qa_wheel.png'), (-2.55, -2.35, 0.62), (-0.86, -1.425, 0.38), 62, 1)
        shoot(cam, os.path.join(SCRATCH, 'qa_wheel_r.png'), (2.55, 0.55, 0.62), (0.86, 1.425, 0.38), 62, 1)
        shoot(cam, os.path.join(SCRATCH, 'qa_head.png'), (-1.7, -3.9, 1.15), (-0.62, -2.30, 0.90), 70, 1)
    for o in list(studio.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.collections.remove(studio)


# ----------------------------------------------------------------------------------------
# Assemble, save source, export LOD0/1/2 and sidecars, render QA stills.
# ----------------------------------------------------------------------------------------
for o in list(CUTTERS.objects):
    bpy.data.objects.remove(o, do_unlink=True)
bpy.data.collections.remove(CUTTERS)
MERGED = assemble()
animate_parts()
bpy.context.view_layer.update()
_bb = np.array([list(o.matrix_world @ Vector(c)) for o in runtime_objects() if o.type == 'MESH' and o.name != 'CargoVolume'
                for c in o.bound_box])
DIMENSIONS = gl(_bb.max(0) - _bb.min(0))
DIMENSIONS = [round(abs(v), 3) for v in DIMENSIONS]
log('dimensions (glTF w,h,l)', DIMENSIONS)
if STAGE != 'nosave':
    bpy.ops.file.pack_all()
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(SOURCE, ASSET + '.blend'), compress=True)
COUNTS = {'lod0': export_glb(os.path.join(EXPORT, ASSET + '.glb'))}
for o in runtime_objects():
    if o.type == 'MESH':
        log('  lod0 %-28s %7d' % (o.name, tri_count(o)))
if not NO_RENDER:
    qa_renders()

# LOD1: nearby traffic. 12 materials, no cargo volume, everything decimated.
bpy.data.objects.remove(bpy.data.objects['CargoVolume'], do_unlink=True)
for o in runtime_objects():
    if o.type == 'MESH':
        remap_materials(o, LOD1_MAP)
decimate_to(runtime_objects(), 43000)
for _img in ('Tire_Normal',):
    bpy.data.images[_img].scale(1024, 256)
    bpy.data.images[_img].pack()
COUNTS['lod1'] = export_glb(os.path.join(EXPORT, ASSET + '_lod1.glb'))

# LOD2: far traffic. Interior/bay/cargo removed, glass becomes flat dark, 4 materials, 512 palette.
for o in list(runtime_objects()):
    if o.type == 'MESH' and o.name.endswith(('_Interior', '_EngineBay', '_Cargo', '_Trim')):
        bpy.data.objects.remove(o, do_unlink=True)
_cells = make_atlas()
for o in runtime_objects():
    if o.type == 'MESH':
        apply_atlas(o, _cells)
for _t in (7400, 6800, 6200, 5600):
    decimate_to(runtime_objects(), _t, 40.0)
    if stats()[0] <= 7900:
        break
COUNTS['lod2'] = export_glb(os.path.join(EXPORT, ASSET + '_lod2.glb'))
write_sidecars(COUNTS)
log('HALDEN_BUILD_COMPLETE', json.dumps({k: (v['triangles'], v['materials']) for k, v in COUNTS.items()}))
