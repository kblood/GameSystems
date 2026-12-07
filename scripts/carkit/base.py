"""Shared toolkit for the procedural car generators (A8: hyper-realistic car models).

Imported by scripts/car_*.py (sys.path insert of this folder). Everything here is original procedural geometry;
no external assets. Units are metres; Blender frame: +Z up, -Y forward, drivers on -X.

Surface model
-------------
A body panel set is a *sweep*: a closed plan-view reference curve (half: front centre -> right side -> rear centre)
carries, at every sampled column, a 2D cross-section profile (d = inward offset from the curve, z = height). Profiles
are built from a few design points with explicit fillets (`fillet`) and sampled with a centripetal Catmull-Rom spline
with fixed sample counts per span, so every column has the same row count and feature lines (creases, fillet edges)
are mesh rows. The open top of the sweep is closed by a Coons patch whose height comes from a height field. This
gives exact control of radii and flat, tensioned surfaces (no subdivision 'pillowing'), and the same description
evaluates at lower density for the LODs.

Helpers ported from car_vireo_coupe.py (cutters, flanges, normal transfer, revolve) keep their tested behaviour.
"""
import bpy
import bmesh
import math
import os
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

MATS = {}


def reset_caches():
    """Forget every datablock this module caches (materials, the boolean cutter material, the reference BVH, the
    studio). Call it after read_factory_settings when one session builds more than once (export of several LODs)."""
    global CUT_MAT, REF_BVH
    MATS.clear()
    STUDIO.clear()
    CUT_MAT = None
    REF_BVH = None


def scene():
    return bpy.context.scene


# ---------------------------------------------------------------- materials


def principled(m):
    return m.node_tree.nodes.get('Principled BSDF')


def material(name, color, rough=.4, metal=0., transmission=0., coat=0., coat_rough=.05,
             emission=None, emission_strength=0., ior=1.5, alpha=1., specular=.5):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    p = principled(m)
    p.inputs['Base Color'].default_value = (*color, 1)
    p.inputs['Roughness'].default_value = rough
    p.inputs['Metallic'].default_value = metal
    p.inputs['Transmission Weight'].default_value = transmission
    p.inputs['IOR'].default_value = ior
    p.inputs['Coat Weight'].default_value = coat
    p.inputs['Coat Roughness'].default_value = coat_rough
    p.inputs['Specular IOR Level'].default_value = specular
    if emission is not None:
        p.inputs['Emission Color'].default_value = (*emission, 1)
        p.inputs['Emission Strength'].default_value = emission_strength
    if alpha < 1:
        p.inputs['Alpha'].default_value = alpha
    m.diffuse_color = (*color, 1)
    MATS[name] = m
    return m


def thin_cover(m, ior=1.49):
    """Render a material made by material() as a thin moulded cover: Fresnel reflection over a tinted see-through
    (Transparent, with the diffuse share 1 - transmission), no refraction. A lamp lens is one sheet of the body
    surface; rendered as solid glass (one surface, IOR 1.49) every ray through it stayed bent, and at the grazing
    top band of a lamp the internals behind came through torn into white strokes (the DRL guide seen twice). A real
    3 mm cover bends rays back out at its inner face, and the runtime draws it as an alpha cover (export relinks
    the Principled node, which stays in the tree with its values)."""
    nt = m.node_tree
    p = principled(m)
    out = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
    if 'ThinCover' in nt.nodes:                     # (built once per material; relinked if export unlinked it)
        nt.links.new(nt.nodes['ThinCover'].outputs[0], out.inputs['Surface'])
        return m
    col = p.inputs['Base Color'].default_value
    tr = p.inputs['Transmission Weight'].default_value
    fr = nt.nodes.new('ShaderNodeFresnel')
    fr.inputs['IOR'].default_value = ior
    see = nt.nodes.new('ShaderNodeBsdfTransparent')
    see.inputs['Color'].default_value = col
    body = see
    if tr < 1:
        dif = nt.nodes.new('ShaderNodeBsdfDiffuse')
        dif.inputs['Color'].default_value = col
        mix0 = nt.nodes.new('ShaderNodeMixShader')
        mix0.inputs['Fac'].default_value = 1. - tr
        nt.links.new(see.outputs[0], mix0.inputs[1])
        nt.links.new(dif.outputs[0], mix0.inputs[2])
        body = mix0
    gl = nt.nodes.new('ShaderNodeBsdfGlossy')
    gl.inputs['Color'].default_value = (1., 1., 1., 1.)
    gl.inputs['Roughness'].default_value = p.inputs['Roughness'].default_value
    mix = nt.nodes.new('ShaderNodeMixShader')
    mix.name = 'ThinCover'
    nt.links.new(fr.outputs[0], mix.inputs['Fac'])
    nt.links.new(body.outputs[0], mix.inputs[1])
    nt.links.new(gl.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs['Surface'])
    return m


# ---------------------------------------------------------------- object helpers


def link(o, parent=None):
    scene().collection.objects.link(o)
    if parent is not None:
        o.parent = parent
    return o


def empty(name, loc=(0, 0, 0), parent=None):
    o = bpy.data.objects.new(name, None)
    o.location = loc
    o.empty_display_size = .1
    return link(o, parent)


def mesh_obj(name, verts, faces, mat=None, parent=None, smooth=True):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], [list(f) for f in faces])
    me.validate()
    me.update()
    o = bpy.data.objects.new(name, me)
    link(o, parent)
    if mat is not None:
        me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = smooth
    return o


def set_parent_keep(o, parent):
    bpy.context.view_layer.update()
    mw = o.matrix_world.copy()
    o.parent = parent
    o.matrix_world = mw
    return o


def apply_mods(o):
    with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o]):
        for m in list(o.modifiers):
            bpy.ops.object.modifier_apply(modifier=m.name)
    return o


def apply_transform(o, location=True, rotation=True, scale=True):
    with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
        bpy.ops.object.transform_apply(location=location, rotation=rotation, scale=scale)
    return o


def copy_obj(o, name=None):
    c = o.copy()
    c.data = o.data.copy()
    if name:
        c.name = name
        c.data.name = name
    scene().collection.objects.link(c)
    return c


def remove(o):
    me = o.data if o.type == 'MESH' else None
    bpy.data.objects.remove(o, do_unlink=True)
    if me is not None and me.users == 0:
        bpy.data.meshes.remove(me)


def join(objs, name=None):
    objs = [o for o in objs if o is not None]
    if not objs:
        return None
    a = objs[0]
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=a, object=a, selected_editable_objects=objs, selected_objects=objs):
            bpy.ops.object.join()
    if name:
        a.name = name
        a.data.name = name
    return a


def set_mat(o, mat):
    o.data.materials.clear()
    o.data.materials.append(mat)
    for p in o.data.polygons:
        p.material_index = 0
    return o


def centroid(o):
    vs = o.data.vertices
    return sum((v.co for v in vs), Vector()) / max(1, len(vs))


def bounds(o):
    vs = [o.matrix_world @ v.co for v in o.data.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
    hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    return lo, hi


def lerp(a, b, t):
    return a + (b - a) * t


def clamp(x, a=0., b=1.):
    return max(a, min(b, x))


def smoothstep(e0, e1, x):
    t = clamp((x - e0) / (e1 - e0))
    return t * t * (3 - 2 * t)


def smootherstep(e0, e1, x):
    t = clamp((x - e0) / (e1 - e0))
    return t * t * t * (t * (t * 6 - 15) + 10)


def spline1d(pts, x):
    """Monotone-ish smooth interpolation through (x, y) knots (Catmull-Rom on uniform knots, clamped ends)."""
    if x <= pts[0][0]:
        return pts[0][1]
    if x >= pts[-1][0]:
        return pts[-1][1]
    for i in range(len(pts) - 1):
        x0, y0 = pts[i]
        x1, y1 = pts[i + 1]
        if x0 <= x <= x1:
            t = (x - x0) / (x1 - x0)
            xm, ym = pts[i - 1] if i > 0 else (x0 - (x1 - x0), y0)
            xp, yp = pts[i + 2] if i + 2 < len(pts) else (x1 + (x1 - x0), y1)
            m0 = (y1 - ym) / (x1 - xm) * (x1 - x0)
            m1 = (yp - y0) / (xp - x0) * (x1 - x0)
            if i == 0:
                m0 = (y1 - y0)
            if i + 2 >= len(pts):
                m1 = (y1 - y0)
            t2, t3 = t * t, t * t * t
            return ((2 * t3 - 3 * t2 + 1) * y0 + (t3 - 2 * t2 + t) * m0 + (-2 * t3 + 3 * t2) * y1 + (t3 - t2) * m1)
    return pts[-1][1]


def coons(L, R, B, T):
    """Coons patch. L/R are curves over v (len nv), B/T curves over u (len nu).
    L[v]=P(0,v) R[v]=P(1,v) B[u]=P(u,0) T[u]=P(u,1). Returns grid[u][v]."""
    nu, nv = len(B), len(L)
    g = []
    for i in range(nu):
        u = i / (nu - 1)
        col = []
        for j in range(nv):
            v = j / (nv - 1)
            p = (L[j] * (1 - u) + R[j] * u + B[i] * (1 - v) + T[i] * v
                 - (B[0] * (1 - u) * (1 - v) + B[-1] * u * (1 - v) + T[0] * (1 - u) * v + T[-1] * u * v))
            col.append(p)
        g.append(col)
    return g


# ---------------------------------------------------------------- curves


def catmull_rom(p0, p1, p2, p3, t, alpha=.5):
    """Centripetal Catmull-Rom between p1 and p2 (Barry-Goldman). Points are Vectors (2D or 3D)."""
    def nxt(ti, a, b):
        return ti + max(1e-7, (b - a).length) ** alpha
    t0 = 0.
    t1 = nxt(t0, p0, p1)
    t2 = nxt(t1, p1, p2)
    t3 = nxt(t2, p2, p3)
    tt = lerp(t1, t2, t)
    a1 = p0 * ((t1 - tt) / (t1 - t0)) + p1 * ((tt - t0) / (t1 - t0))
    a2 = p1 * ((t2 - tt) / (t2 - t1)) + p2 * ((tt - t1) / (t2 - t1))
    a3 = p2 * ((t3 - tt) / (t3 - t2)) + p3 * ((tt - t2) / (t3 - t2))
    b1 = a1 * ((t2 - tt) / (t2 - t0)) + a2 * ((tt - t0) / (t2 - t0))
    b2 = a2 * ((t3 - tt) / (t3 - t1)) + a3 * ((tt - t1) / (t3 - t1))
    return b1 * ((t2 - tt) / (t2 - t1)) + b2 * ((tt - t1) / (t2 - t1))


def sample_profile(ctrl, counts, breaks=(), head=None, tail=None):
    """Sample control points with centripetal Catmull-Rom. counts[i] = samples on span i (ctrl[i] -> ctrl[i+1]).
    `breaks` are control indices where the curve is only C0 (creases). head/tail are phantom points that set
    the end tangents (default: reflection). Returns len = sum(counts) + 1 points."""
    P = [Vector(p) for p in ctrl]
    n = len(P)
    out = []
    pieces, start = [], 0
    for b in sorted(breaks) + [n - 1]:
        if b > start:
            pieces.append((start, b))
            start = b
    for (a, b) in pieces:
        seg = P[a:b + 1]
        pre = Vector(head) if (a == 0 and head is not None) else (2 * seg[0] - seg[1])
        post = Vector(tail) if (b == n - 1 and tail is not None) else (2 * seg[-1] - seg[-2])
        ext = [pre] + seg + [post]
        for i in range(len(seg) - 1):
            c = counts[a + i]
            for k in range(c):
                out.append(catmull_rom(ext[i], ext[i + 1], ext[i + 2], ext[i + 3], k / c))
    out.append(P[-1].copy())
    return out


def fillet(prev, corner, nxt, r):
    """Three points (tangent in, arc midpoint, tangent out) rounding `corner` with tangent length r."""
    prev, corner, nxt = Vector(prev), Vector(corner), Vector(nxt)
    u1 = (corner - prev).normalized()
    u2 = (nxt - corner).normalized()
    cosang = clamp(-u1.dot(u2), -1, 1)
    inner = math.acos(cosang)                    # interior angle at the corner
    turn = math.pi - inner
    if turn < 1e-4:
        return [corner - u1 * r, corner.copy(), corner + u2 * r]
    rho = r * math.tan(inner / 2)                # fillet radius for tangent length r
    bis = (u2 - u1).normalized()
    dmid = rho / math.cos(turn / 2) - rho if turn < math.pi - 1e-3 else 0
    return [corner - u1 * r, corner + bis * dmid, corner + u2 * r]


def hermite(p0, t0, p1, t1, t):
    t2, t3 = t * t, t * t * t
    return (p0 * (2 * t3 - 3 * t2 + 1) + t0 * (t3 - 2 * t2 + t) + p1 * (-2 * t3 + 3 * t2) + t1 * (t3 - t2))


def resample(pts, n):
    """Arc-length resample a polyline to n+1 points (keeps both ends)."""
    acc = [0.]
    for i in range(1, len(pts)):
        acc.append(acc[-1] + (pts[i] - pts[i - 1]).length)
    total = acc[-1]
    out, j = [], 0
    for k in range(n + 1):
        s = total * k / n
        while j < len(acc) - 2 and acc[j + 1] < s:
            j += 1
        seg = acc[j + 1] - acc[j]
        t = 0 if seg < 1e-12 else (s - acc[j]) / seg
        out.append(pts[j].lerp(pts[j + 1], clamp(t)))
    return out


class PlanCurve:
    """Half plan outline: front face (bowed) -> front corner -> side -> rear corner -> rear face (bowed).
    Columns carry position (x, y), inward unit normal, segment name and segment parameter t (0..1)."""

    def __init__(self, yF, bowF, xa, rF, yR, bowR, xb, rR, width, counts, corner_k=1.55):
        self.yF, self.bowF, self.xa, self.rF = yF, bowF, xa, rF
        self.yR, self.bowR, self.xb, self.rR = yR, bowR, xb, rR
        self.width = width                     # callable y -> half width
        self.counts = counts                   # (front, fcorner, side, rcorner, rear)
        self.k = corner_k
        self.columns = self._build()

    def _segments(self):
        D = 400
        yF, bowF, xa, rF = self.yF, self.bowF, self.xa, self.rF
        yR, bowR, xb, rR = self.yR, self.bowR, self.xb, self.rR
        front = [Vector((xa * i / D, yF + bowF * (i / D) ** 2)) for i in range(D + 1)]
        y1 = yF + bowF + rF
        p0, p1 = front[-1], Vector((self.width(y1), y1))
        tf = Vector((1, 2 * bowF / xa)).normalized()
        L = self.k * rF
        fcorner = [hermite(p0, tf * L, p1, Vector((0, 1)) * L, i / D) for i in range(D + 1)]
        y2 = yR - bowR - rR
        side = [Vector((self.width(lerp(y1, y2, i / D)), lerp(y1, y2, i / D))) for i in range(D + 1)]
        rear = [Vector((xb * (1 - i / D), yR - bowR * (1 - i / D) ** 2)) for i in range(D + 1)]
        q0, q1 = side[-1], rear[0]
        tr = Vector((-1, 2 * bowR / xb)).normalized()
        L = self.k * rR
        rcorner = [hermite(q0, Vector((0, 1)) * L, q1, tr * L, i / D) for i in range(D + 1)]
        return [('front', front), ('fcorner', fcorner), ('side', side), ('rcorner', rcorner), ('rear', rear)]

    def _build(self):
        cols = []
        for (name, pts), n in zip(self._segments(), self.counts):
            rs = resample(pts, n)
            for i, p in enumerate(rs):
                if cols and i == 0:
                    continue                    # shared with previous segment end
                cols.append({'p': p, 'seg': name, 't': i / n})
        for i, c in enumerate(cols):
            a = cols[max(0, i - 1)]['p']
            b = cols[min(len(cols) - 1, i + 1)]['p']
            tng = (b - a).normalized()
            c['tan'] = tng
            c['n'] = Vector((-tng.y, tng.x))     # left of travel = inward
        cols[0]['n'] = Vector((0, 1))
        cols[-1]['n'] = Vector((0, -1))
        cols[0]['p'].x = 0
        cols[-1]['p'].x = 0
        return cols


def sweep_half(name, plan, profile_fn, counts, top_height=None, patch=None, displace=None, mats=None):
    """Sweep per-column profiles along `plan` (half body, x >= 0) and optionally close the top with a Coons patch.

    profile_fn(col) -> (ctrl [(d, z)...], breaks, tail phantom (d, z) or None)
    counts: samples per profile span (same for all columns).
    top_height(x, y) -> z for the top patch (residual-corrected to meet the boundary exactly).
    patch = (iF, iR): boundary column indices where the patch's front/rear edges meet its side edge.
    displace(x, y, z, col, row) -> Vector offset added to swept points.
    Returns (object, grid info dict)."""
    cols = plan.columns
    N = len(cols)
    rows = None
    grid = []
    for ci, c in enumerate(cols):
        ctrl, brk, tail = profile_fn(c)
        prof = sample_profile(ctrl, counts, brk, tail=tail)
        rows = len(prof)
        colpts = []
        for ri, q in enumerate(prof):
            if len(q) == 3:
                p = q.copy()                     # 3D profile (greenhouse): points are already placed
            else:
                d, z = q.x, q.y
                p = Vector((c['p'].x + c['n'].x * d, c['p'].y + c['n'].y * d, z))
            if displace is not None:
                p += displace(p.x, p.y, p.z, c, ri)
            if ci in (0, N - 1):
                p.x = 0.
            colpts.append(p)
        grid.append(colpts)
    verts, faces, fmeta = [], [], []
    vid = {}

    def V(key, co):
        if key not in vid:
            vid[key] = len(verts)
            verts.append(co)
        return vid[key]
    for ci in range(N):
        for ri in range(rows):
            V(('s', ci, ri), grid[ci][ri])
    for ci in range(N - 1):
        for ri in range(rows - 1):
            faces.append([vid[('s', ci, ri)], vid[('s', ci + 1, ri)], vid[('s', ci + 1, ri + 1)], vid[('s', ci, ri + 1)]])
            fmeta.append(('s', ci, ri))
    info = {'grid': grid, 'rows': rows, 'cols': N}
    if patch is not None:
        iF, iR = patch
        Vn = iF
        assert N - 1 - iR == Vn, ('patch front/rear widths differ', iF, N - 1 - iR)
        U = iR - iF
        top = lambda ci: grid[ci][rows - 1]
        S = [top(iF + u) for u in range(U + 1)]
        Fc = [top(v) for v in range(Vn + 1)]
        Rc = [top(N - 1 - v) for v in range(Vn + 1)]
        # centreline: y distributed like the side boundary
        y0, y1 = Fc[0].y, Rc[0].y
        sy0, sy1 = S[0].y, S[-1].y
        C = []
        for u in range(U + 1):
            f = (S[u].y - sy0) / (sy1 - sy0)
            y = lerp(y0, y1, f)
            C.append(Vector((0., y, top_height(0., y))))
        C[0], C[-1] = Fc[0].copy(), Rc[0].copy()
        g = coons(Fc, Rc, C, S)            # g[u][v]
        # residual-corrected heights: z = H(x,y) + coons(boundary - H)
        res = lambda p: Vector((0, 0, p.z - top_height(p.x, p.y)))
        gr = coons([res(p) for p in Fc], [res(p) for p in Rc], [res(p) for p in C], [res(p) for p in S])
        for u in range(U + 1):
            for v in range(Vn + 1):
                if u in (0, U) or v in (0, Vn):
                    continue
                p = g[u][v]
                p.z = top_height(p.x, p.y) + gr[u][v].z
        for u in range(U + 1):
            for v in range(Vn + 1):
                if v == Vn:
                    vid[('t', u, v)] = vid[('s', iF + u, rows - 1)]
                elif u == 0:
                    vid[('t', u, v)] = vid[('s', v, rows - 1)]
                elif u == U:
                    vid[('t', u, v)] = vid[('s', N - 1 - v, rows - 1)]
                else:
                    p = g[u][v] if v > 0 else C[u]
                    if v == 0:
                        p = p.copy()
                        p.x = 0.
                    V(('t', u, v), p)
        for u in range(U):
            for v in range(Vn):
                faces.append([vid[('t', u, v)], vid[('t', u, v + 1)], vid[('t', u + 1, v + 1)], vid[('t', u + 1, v)]])
                fmeta.append(('t', u, v))
        info['patch'] = (U, Vn)
    o = mesh_obj(name, verts, faces, None)
    for m in (mats or []):
        o.data.materials.append(m)
    info['fmeta'] = fmeta
    return o, info


def orient_outward(o, probe=Vector((0, 0, 10))):
    """Recalculate normals consistently and flip so faces point away from the object's interior."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.normal_update()
    # majority vote: face normals should point away from the bounding-box centre axis
    c = sum((v.co for v in bm.verts), Vector()) / max(1, len(bm.verts))
    score = 0.
    for f in bm.faces:
        d = f.calc_center_median() - c
        d.x *= 1.0
        score += f.normal.dot(d) * f.calc_area()
    if score < 0:
        for f in bm.faces:
            f.normal_flip()
    bm.to_mesh(o.data)
    bm.free()
    return o


def mirror_merge(o, threshold=2e-5):
    m = o.modifiers.new('Mirror', 'MIRROR')
    m.use_clip = False
    m.use_mirror_merge = True
    m.merge_threshold = threshold
    apply_mods(o)
    return o


def mirrored_copy(o, name):
    c = copy_obj(o, name)
    bm = bmesh.new()
    bm.from_mesh(c.data)
    for v in bm.verts:
        v.co.x = -v.co.x
    bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(c.data)
    bm.free()
    return c


def mirror_object_x(o):
    """Mirror object data in place across x = 0 (local), keeping normals outward."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    for v in bm.verts:
        v.co.x = -v.co.x
    bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    o.location.x = -o.location.x
    return o


# ---------------------------------------------------------------- 2D polygons + cutters


def poly_area(pts):
    n = len(pts)
    return sum(pts[i][0] * pts[(i + 1) % n][1] - pts[(i + 1) % n][0] * pts[i][1] for i in range(n)) / 2


def offset_poly(pts, d):
    """Offset a closed 2D polygon outward by d (miter join; for smooth polygons)."""
    n = len(pts)
    sgn = 1 if poly_area(pts) > 0 else -1
    out = []
    for i in range(n):
        p0, p1, p2 = Vector(pts[i - 1]), Vector(pts[i]), Vector(pts[(i + 1) % n])
        e1, e2 = (p1 - p0), (p2 - p1)
        if e1.length < 1e-9 or e2.length < 1e-9:
            continue
        e1.normalize()
        e2.normalize()
        n1 = Vector((e1.y, -e1.x)) * sgn
        n2 = Vector((e2.y, -e2.x)) * sgn
        m = n1 + n2
        m = n1 if m.length < 1e-6 else m.normalized()
        q = p1 + m * (d / max(.35, m.dot(n1)))
        if not out or (q - Vector(out[-1])).length > 1e-4:
            out.append(tuple(q))
    if len(out) > 2 and (Vector(out[0]) - Vector(out[-1])).length < 1e-4:
        out.pop()
    return out


def rounded_rect(u0, v0, u1, v1, r, seg=8):
    rs = r if isinstance(r, (list, tuple)) else (r, r, r, r)   # BL, BR, TR, TL
    rs = [max(.004, x) for x in rs]
    pts = []
    for cx, cy, rr, a0 in ((u0 + rs[0], v0 + rs[0], rs[0], math.pi), (u1 - rs[1], v0 + rs[1], rs[1], 1.5 * math.pi),
                           (u1 - rs[2], v1 - rs[2], rs[2], 0), (u0 + rs[3], v1 - rs[3], rs[3], .5 * math.pi)):
        for k in range(seg + 1):
            a = a0 + .5 * math.pi * k / seg
            pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    return pts


def smooth_poly(ctrl, n=64):
    """Closed centripetal Catmull-Rom through control points -> dense polygon."""
    m = len(ctrl)
    P = [Vector(c) for c in ctrl]
    out = []
    per = max(1, n // m)
    for i in range(m):
        p0, p1, p2, p3 = (P[(i + k) % m] for k in (-1, 0, 1, 2))
        for k in range(per):
            q = catmull_rom(p0, p1, p2, p3, k / per)
            out.append((q.x, q.y))
    return out


def round_poly(pts, radii, seg=6):
    """Closed polygon with per-corner fillet radius (tangent length). radii: number or list."""
    n = len(pts)
    rs = radii if isinstance(radii, (list, tuple)) else [radii] * n
    out = []
    for i in range(n):
        a, b, c = Vector(pts[i - 1]), Vector(pts[i]), Vector(pts[(i + 1) % n])
        r = min(rs[i], (b - a).length * .45, (c - b).length * .45)
        if r < 1e-4:
            out.append(tuple(b))
            continue
        p0 = b + (a - b).normalized() * r
        p2 = b + (c - b).normalized() * r
        for k in range(seg + 1):
            t = k / seg
            q = p0 * (1 - t) ** 2 + b * 2 * t * (1 - t) + p2 * t * t      # quadratic Bezier
            out.append((q.x, q.y))
    return out


def prism(name, pts, axis, lo, hi):
    def P(u, v, w):
        return (w, u, v) if axis == 'x' else (u, w, v) if axis == 'y' else (u, v, w)
    n = len(pts)
    verts = [P(u, v, lo) for u, v in pts] + [P(u, v, hi) for u, v in pts]
    faces = [list(range(n))[::-1], list(range(n, 2 * n))] + [[i, (i + 1) % n, (i + 1) % n + n, i + n] for i in range(n)]
    o = mesh_obj(name, verts, faces, None, smooth=False)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    return o


CUT_MAT = None


def boolean(o, cutter, op='DIFFERENCE', keep_cutter_faces=False):
    """Exact boolean of an (open) shell against a closed cutter. Cutter faces are tagged and removed."""
    global CUT_MAT
    if CUT_MAT is None:
        CUT_MAT = bpy.data.materials.new('__cutter')
    cutter.data.materials.clear()
    cutter.data.materials.append(CUT_MAT)
    m = o.modifiers.new('bool', 'BOOLEAN')
    m.object = cutter
    m.operation = op
    m.solver = 'EXACT'
    m.use_hole_tolerant = True
    m.material_mode = 'TRANSFER'
    apply_mods(o)
    idx = [i for i, mt in enumerate(o.data.materials) if mt == CUT_MAT]
    if idx and not keep_cutter_faces:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index in idx], context='FACES')
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
        bm.to_mesh(o.data)
        bm.free()
    if idx:
        for i in reversed(idx):
            o.data.materials.pop(index=i)
    return o


def cutter(name, pts, axis, lo, hi, mirror=False):
    o = prism(name, pts, axis, lo, hi)
    if mirror:
        m = prism(name + '_m', [(-u, v) for u, v in reversed(pts)], axis, lo, hi) if axis != 'x' else \
            prism(name + '_m', pts, axis, -hi, -lo)
        join([o, m])
    return o


def cutter_and(name, a, b):
    """Closed cutter = intersection of two prisms (each (pts, axis, lo, hi))."""
    ca = prism(name, *a)
    cb = prism(name + '_b', *b)
    m = ca.modifiers.new('and', 'BOOLEAN')
    m.object = cb
    m.operation = 'INTERSECT'
    m.solver = 'EXACT'
    apply_mods(ca)
    remove(cb)
    return ca


def cut_panel(src, name, pts, axis, lo, hi, gap=.004, mirror=False):
    """Split `src` along the outline: returns the inner piece, leaves `src` with a hole (gap wide)."""
    cin = cutter('cut_in', offset_poly(pts, -gap / 2), axis, lo, hi, mirror)
    cout = cutter('cut_out', offset_poly(pts, gap / 2), axis, lo, hi, mirror)
    piece = copy_obj(src, name)
    boolean(piece, cin, 'INTERSECT')
    boolean(src, cout, 'DIFFERENCE')
    remove(cin)
    remove(cout)
    return piece


def cut_hole(src, pts, axis, lo, hi, grow=0., mirror=False):
    c = cutter('cut_hole', offset_poly(pts, grow) if grow else pts, axis, lo, hi, mirror)
    boolean(src, c, 'DIFFERENCE')
    remove(c)


def split_by_cutter(src, name, cutter_obj, gap=0.):
    """Piece = src ∩ cutter, src -= cutter (cutter consumed). Gap handled by caller's cutter sizes."""
    piece = copy_obj(src, name)
    boolean(piece, cutter_obj, 'INTERSECT')
    boolean(src, cutter_obj, 'DIFFERENCE')
    remove(cutter_obj)
    return piece


def segment_slab(a, b, width):
    a, b = Vector(a), Vector(b)
    d = (b - a).normalized()
    n = Vector((-d.y, d.x)) * width / 2
    return [tuple(a - n), tuple(b - n), tuple(b + n), tuple(a + n)]


def polyline_slab(pts, width):
    """Closed thin polygon around an open 2D polyline (for shut-line cuts)."""
    P = [Vector(p) for p in pts]
    left, right = [], []
    for i, p in enumerate(P):
        a = P[max(0, i - 1)]
        b = P[min(len(P) - 1, i + 1)]
        d = (b - a).normalized()
        n = Vector((-d.y, d.x)) * width / 2
        left.append(tuple(p + n))
        right.append(tuple(p - n))
    return left + right[::-1]


# ---------------------------------------------------------------- panel finishing

REF_BVH = None


def make_bvh(o):
    bpy.context.view_layer.update()
    return BVHTree.FromObject(o, bpy.context.evaluated_depsgraph_get())


def flange(o, depth=.012, mat_index=None, bvh=None, roll=.0015):
    """Return-flange every open boundary inward (panel thickness / gap depth). A small roll first turns the
    edge (rolled hem) so the highlight wraps into the gap. Direction from the reference surface when given."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.normal_update()
    edges = [e for e in bm.edges if e.is_boundary]
    if not edges:
        bm.free()
        return o
    nrm = {}
    bvh = bvh or REF_BVH
    for e in edges:
        for v in e.verts:
            if v not in nrm:
                hit = bvh.find_nearest(v.co, .05) if bvh else (None, None, None, None)
                if hit[1] is not None:
                    nrm[v] = hit[1].normalized()
                else:
                    nn = Vector()
                    for f in v.link_faces:
                        nn += f.normal * f.calc_area()
                    nrm[v] = nn.normalized() if nn.length > 0 else Vector((0, 0, 1))
    # tangent pointing out of the panel (away from its interior) at each boundary vertex
    outdir = {}
    for e in edges:
        f = e.link_faces[0]
        mid = (e.verts[0].co + e.verts[1].co) / 2
        inward = f.calc_center_median() - mid
        for v in e.verts:
            outdir.setdefault(v, Vector())
            outdir[v] -= inward
    stages = [(roll, .6), (depth, 0.)] if roll > 0 else [(depth, 0.)]
    cur_edges = edges
    origin = {v: v for v in nrm}
    for dist, outward in stages:
        res = bmesh.ops.extrude_edge_only(bm, edges=cur_edges)
        new_edges = []
        for g in res['geom']:
            if isinstance(g, bmesh.types.BMVert):
                for e in g.link_edges:
                    ov = e.other_vert(g)
                    if ov in origin:
                        base = origin[ov]
                        od = outdir.get(base, Vector())
                        od = od - nrm[base] * od.dot(nrm[base])
                        od = od.normalized() if od.length > 1e-9 else Vector()
                        g.co = ov.co - nrm[base] * dist + od * (dist * outward)
                        origin[g] = base
                        break
            elif isinstance(g, bmesh.types.BMFace):
                g.smooth = True
                if mat_index is not None:
                    g.material_index = mat_index
            elif isinstance(g, bmesh.types.BMEdge):
                if all(v in origin and v not in nrm for v in g.verts):
                    new_edges.append(g)
        cur_edges = [e for e in bm.edges if e.is_boundary and all(v in origin and v not in nrm for v in e.verts)]
        for v in list(origin):
            if v not in nrm:
                nrm[v] = nrm[origin[v]]
        # subsequent stage extrudes from the new boundary
        origin = {v: origin[v] for v in origin}
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    return o


def transfer_normals(o, ref, max_dist=.02):
    """Copy the smooth normals of the uncut reference onto a cut panel (flanges keep their own)."""
    m = o.modifiers.new('SmoothNormals', 'DATA_TRANSFER')
    m.object = ref
    m.use_loop_data = True
    m.data_types_loops = {'CUSTOM_NORMAL'}
    m.loop_mapping = 'POLYINTERP_NEAREST'
    m.use_max_distance = True
    m.max_distance = max_dist
    apply_mods(o)
    return o


def separate_by_slot(o, slot):
    """Split faces using material slot `slot` from o into connected component objects."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    faces = [f for f in bm.faces if f.material_index == slot]
    seen, comps = set(), []
    for f in faces:
        if f in seen:
            continue
        stack, comp = [f], []
        seen.add(f)
        while stack:
            g = stack.pop()
            comp.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h not in seen and h.material_index == slot:
                        seen.add(h)
                        stack.append(h)
        comps.append(comp)
    out = []
    for comp in comps:
        nb = bmesh.new()
        vmap = {}
        for f in comp:
            for v in f.verts:
                if v not in vmap:
                    vmap[v] = nb.verts.new(v.co)
        for f in comp:
            nf = nb.faces.new([vmap[v] for v in f.verts])
            nf.smooth = True
        me = bpy.data.meshes.new('part')
        nb.to_mesh(me)
        nb.free()
        part = bpy.data.objects.new('part', me)
        link(part, o.parent)
        out.append(part)
    bmesh.ops.delete(bm, geom=faces, context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bm.to_mesh(o.data)
    bm.free()
    return out


def islands(o):
    """Split o into connected-component objects (o is removed). Returns list."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    seen, comps = set(), []
    for f in bm.faces:
        if f in seen:
            continue
        stack, comp = [f], []
        seen.add(f)
        while stack:
            g = stack.pop()
            comp.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h not in seen:
                        seen.add(h)
                        stack.append(h)
        comps.append(comp)
    out = []
    for comp in comps:
        nb = bmesh.new()
        vmap = {}
        for f in comp:
            for v in f.verts:
                if v not in vmap:
                    vmap[v] = nb.verts.new(v.co)
        for f in comp:
            nf = nb.faces.new([vmap[v] for v in f.verts])
            nf.smooth = f.smooth
            nf.material_index = f.material_index
        me = bpy.data.meshes.new(o.name + '_part')
        nb.to_mesh(me)
        nb.free()
        for m in o.data.materials:
            me.materials.append(m)
        part = bpy.data.objects.new(o.name + '_part', me)
        link(part, o.parent)
        part.matrix_world = o.matrix_world
        out.append(part)
    bm.free()
    remove(o)
    return out


def solidify(o, thickness, offset=-1):
    m = o.modifiers.new('thick', 'SOLIDIFY')
    m.thickness = thickness
    m.offset = offset
    m.use_even_offset = True
    apply_mods(o)
    return o


def offset_surface(o, d):
    """Move every vertex along its (smooth) normal by d."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.normal_update()
    for v in bm.verts:
        v.co += v.normal * d
    bm.to_mesh(o.data)
    bm.free()
    return o


# ---------------------------------------------------------------- revolve / primitives


def revolve(name, profile, segs, mat, uv=True, close=False, smooth=True, arc=None):
    """Revolve (r, z) profile around Z. UV: u = angle, v = normalised profile length."""
    a0, a1 = arc or (0, 2 * math.pi)
    full = arc is None
    n = len(profile)
    ring = segs if full else segs + 1
    verts = []
    for k in range(ring):
        a = a0 + (a1 - a0) * k / segs
        ca, sa = math.cos(a), math.sin(a)
        for r, z in profile:
            verts.append((r * ca, r * sa, z))
    faces = []
    for k in range(segs):
        k2 = (k + 1) % ring if full else k + 1
        for j in range(n - 1 + (1 if close else 0)):
            j2 = (j + 1) % n
            faces.append((k * n + j, k2 * n + j, k2 * n + j2, k * n + j2))
    o = mesh_obj(name, verts, faces, mat, smooth=smooth)
    if uv:
        lengths = [0.]
        for j in range(1, n):
            lengths.append(lengths[-1] + math.dist(profile[j], profile[j - 1]))
        total = max(1e-9, lengths[-1])
        uvl = o.data.uv_layers.new(name='UVMap')
        for poly, f in zip(o.data.polygons, faces):
            k = f[0] // n
            for li, vi in zip(poly.loop_indices, poly.vertices):
                kk, jj = divmod(vi, n)
                if full and kk == 0 and k == segs - 1:
                    kk = segs
                uvl.data[li].uv = (kk / segs, lengths[jj] / total)
    return o


def box(name, center, size, mat, bevel=0., seg=2, parent=None, rot=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=center)
    o = bpy.context.object
    o.name = o.data.name = name
    o.scale = size
    if rot:
        o.rotation_euler = rot
    apply_transform(o, location=False, rotation=False, scale=True)
    if bevel:
        b = o.modifiers.new('bev', 'BEVEL')
        b.width = bevel
        b.segments = seg
        b.limit_method = 'NONE'
        apply_mods(o)
    for p in o.data.polygons:
        p.use_smooth = True
    if mat:
        o.data.materials.append(mat)
    if parent is not None:
        o.parent = parent
    return o


def cyl(name, center, r, depth, axis, mat, verts=24, parent=None, bevel=0., r2=None):
    rot = {'x': (0, math.pi / 2, 0), 'y': (math.pi / 2, 0, 0), 'z': (0, 0, 0)}[axis]
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r, radius2=r if r2 is None else r2, depth=depth,
                                    location=center, rotation=rot)
    o = bpy.context.object
    o.name = o.data.name = name
    apply_transform(o, location=False, rotation=True, scale=True)
    if bevel:
        b = o.modifiers.new('bev', 'BEVEL')
        b.width = bevel
        b.segments = 2
        b.limit_method = 'ANGLE'
        apply_mods(o)
    for p in o.data.polygons:
        p.use_smooth = True
    if mat:
        o.data.materials.append(mat)
    if parent is not None:
        o.parent = parent
    return o


def tube(name, pts, radius, mat, parent=None, res=6, bevel_res=1, cyclic=False):
    cu = bpy.data.curves.new(name, 'CURVE')
    cu.dimensions = '3D'
    sp = cu.splines.new('POLY')
    sp.points.add(len(pts) - 1)
    for p, q in zip(sp.points, pts):
        p.co = (*q, 1)
    sp.use_cyclic_u = cyclic
    cu.bevel_depth = radius
    cu.bevel_resolution = bevel_res
    cu.resolution_u = res
    cu.use_fill_caps = True
    o = bpy.data.objects.new(name, cu)
    link(o)
    with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
        bpy.ops.object.convert(target='MESH')
    o = bpy.data.objects[name] if name in bpy.data.objects else o
    if mat:
        o.data.materials.clear()
        o.data.materials.append(mat)
    for p in o.data.polygons:
        p.use_smooth = True
    if parent is not None:
        o.parent = parent
    return o


def loft_rings(name, rings, mat, close_ends=False, cyclic=True, parent=None, smooth=True):
    """Quad mesh through a list of rings (each a list of 3D points, same length)."""
    n = len(rings[0])
    verts = [tuple(p) for r in rings for p in r]
    faces = []
    for i in range(len(rings) - 1):
        for j in range(n if cyclic else n - 1):
            j2 = (j + 1) % n
            faces.append([i * n + j, i * n + j2, (i + 1) * n + j2, (i + 1) * n + j])
    if close_ends:
        faces.append(list(range(n))[::-1])
        last = (len(rings) - 1) * n
        faces.append([last + j for j in range(n)])
    o = mesh_obj(name, verts, faces, mat, parent=parent, smooth=smooth)
    orient_outward(o)
    return o


# ---------------------------------------------------------------- studio + render


def setup_render(samples, res=(1600, 1000)):
    sc = scene()
    sc.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    try:
        prefs.compute_device_type = 'OPTIX'
        prefs.get_devices()
        for d in prefs.devices:
            d.use = d.type != 'CPU'
        sc.cycles.device = 'GPU'
    except Exception:
        pass
    sc.cycles.samples = samples
    sc.cycles.use_denoising = True
    sc.cycles.max_bounces = 10
    sc.cycles.transmission_bounces = 8
    sc.cycles.glossy_bounces = 6
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.image_settings.file_format = 'PNG'
    sc.view_settings.view_transform = 'AgX'
    sc.view_settings.look = 'AgX - Medium High Contrast'


STUDIO = {}


def studio(floor_mat=None):
    """Original studio: gradient world, soft floor, overhead strip lights and side keys (render only)."""
    sc = scene()
    col = bpy.data.collections.new('Studio_RenderOnly')
    sc.collection.children.link(col)
    STUDIO['col'] = col
    world = bpy.data.worlds.new('StudioWorld')
    sc.world = world
    world.use_nodes = True
    nt = world.node_tree
    bg = nt.nodes['Background']
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    nt.links.new(sep.outputs['Z'], ramp.inputs['Fac'])
    ramp.color_ramp.elements[0].position = .45
    ramp.color_ramp.elements[0].color = (.045, .047, .05, 1)
    ramp.color_ramp.elements[1].position = .78
    ramp.color_ramp.elements[1].color = (.34, .36, .38, 1)
    nt.links.new(ramp.outputs['Color'], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = 1.0
    fm = floor_mat or material('Studio_Floor', (.22, .225, .23), .5, 0)
    bpy.ops.mesh.primitive_plane_add(size=80, location=(0, 0, 0))
    floor = bpy.context.object
    floor.name = 'Studio_Floor'
    floor.data.materials.append(fm)
    for c in floor.users_collection:
        c.objects.unlink(floor)
    col.objects.link(floor)

    def light(name, loc, energy, sx, sy, color=(1, 1, 1), target=(0, 0, .6)):
        d = bpy.data.lights.new(name, 'AREA')
        d.energy = energy
        d.shape = 'RECTANGLE'
        d.size = sx
        d.size_y = sy
        d.color = color
        o = bpy.data.objects.new(name, d)
        col.objects.link(o)
        o.location = loc
        o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
        return o
    for i, x in enumerate((-1.2, 0, 1.2)):
        light('Top_Strip_%d' % i, (x, 0, 6.4), 560, .4, 8.0)
    light('Key_Strip_L', (-5.8, -2.0, 2.8), 760, .5, 7, (1, .97, .94))
    light('Key_Strip_R', (5.8, 1.0, 3.0), 640, .5, 7, (.94, .97, 1))
    light('Front_Fill', (1.5, -8.0, 2.2), 320, 4, 2)
    light('Rear_Rim', (-1.5, 8.0, 2.6), 420, 4, 2)
    cam_d = bpy.data.cameras.new('QA_Camera')
    cam = bpy.data.objects.new('QA_Camera', cam_d)
    col.objects.link(cam)
    sc.camera = cam
    STUDIO['cam'] = cam
    return col


def view(loc, target, lens=50, shift=(0, 0)):
    cam = STUDIO['cam']
    cam.location = loc
    cam.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    cam.data.lens = lens
    cam.data.shift_x, cam.data.shift_y = shift
    cam.data.clip_start = .02


def render(path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    scene().render.filepath = path
    bpy.ops.render.render(write_still=True)
    print('RENDERED', path)
