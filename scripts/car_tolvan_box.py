"""Build the original Tolvan T75 cab-over box truck in Blender; no external assets required.

Run: C:\\Tools\\Blender\\blender.exe --factory-startup -b --python scripts/car_tolvan_box.py -- [--no-render] [--quick]
     [--renders=closed,rear,side,cargo,interior,service,wheel]
Source: src/vehicles/tolvan_box.blend. Runtime: export/vehicles/tolvan_box{,_lod1,_lod2}.glb plus
tolvan_box.vehicle.json / .seats.json. QA stills: tests/out/vehicle/tolvan_box_*.png (gitignored).
Contract: docs/vehicle_model_spec.md (schema 2) and docs/vehicle_truck.md. Meters, Blender +Z up / -Y forward;
glTF +Y up / +Z forward. Driver/"L" side is Blender -X like car_aster.py.

A two-axle medium-duty (7.5 t GVW) cab-over with a 25 m3 dry-freight box and an overhead (roll-up style)
rear door. Rear duals are visual: physics sees one wheel per side (see docs/vehicle_truck.md).

Method: flat-panelled trucks suit explicit construction better than the cars' SDF shells. The cab is a
bevelled profile prism hollowed by a manifold boolean; doors and the front service flap are cut from it
with 5 mm shut lines, so each is a real separate part with a real aperture behind it. Painted skins are
refined to ~0.11 m edges (box sides are authored as grids) so the runtime dent layer has vertices to move.
Bumpers, mirrors, lamps and glass panes are authored as separate named nodes with origins at their mount
or bbox centre (the OpenCity vehicle-rig split is not needed for this model).
"""
import bpy
import bmesh
import math
import json
import os
import sys
import time
import numpy as np
from mathutils import Vector, Matrix, Euler

T0 = time.time()
ARGS = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
QUICK = '--quick' in ARGS
NO_RENDER = '--no-render' in ARGS
ONLY = next((a.split('=', 1)[1] for a in ARGS if a.startswith('--renders=')), '')
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, 'src', 'vehicles')
EXPORT = os.path.join(ROOT, 'export', 'vehicles')
RENDERS = os.path.join(ROOT, 'tests', 'out', 'vehicle')
SCRATCH = r'C:\Tools\BlenderWorkTemp\tolvan_box'
ASSET = 'tolvan_box'
for directory in (SOURCE, EXPORT, RENDERS, SCRATCH):
    os.makedirs(directory, exist_ok=True)
F32 = np.float32


def log(*a):
    print('[tolvan %6.1fs]' % (time.time() - T0), *a, flush=True)


bpy.ops.object.select_all(action='SELECT')
bpy.ops.object.delete(use_global=False)
for datablocks in (bpy.data.materials, bpy.data.meshes, bpy.data.curves, bpy.data.images):
    for item in list(datablocks):
        datablocks.remove(item)

# ----------------------------------------------------------------------------------------
# Dimensions (Blender coordinates). Origin on the ground at the wheelbase/track centre.
# ----------------------------------------------------------------------------------------
WHEELBASE = 4.20
WHEEL_R = 0.42           # 245/70 R19.5 light-truck tyre
TIRE_W = 0.245
BEAD_R = 0.2477          # 19.5 inch bead seat
AXLE_Z = WHEEL_R
AXLE_F, AXLE_R = -WHEELBASE / 2, WHEELBASE / 2
TRACK_F = 2.00           # steer axle wheel centres
DUAL_C = 0.94            # rear dual pair centre (one physics wheel per side)
DUAL_HALF = 0.14         # half spacing between the two tyres of a dual pair
TRACK = 1.94             # physics track: one wheel per side, between front and dual-centre tracks
GAP = 0.005              # panel shut line
CAB_W = 1.15             # cab half width
CAB_Y0, CAB_Y1 = -3.31, -1.62
CAB_Z0, CAB_Z1 = 1.15, 2.95
WALL = 0.035
BOX_W = 1.22             # box half width
BOX_Y0, BOX_Y1 = -1.50, 4.07
BOX_Z0, BOX_Z1 = 1.06, 3.40
FLOOR_Z = 1.25           # load floor (dock height)
DOOR_X = 1.08
DOOR_Z1 = 3.12
REFINE = 0.11            # max edge length on dentable skins
CARGO_LO = (-1.14, -1.40, FLOOR_Z)
CARGO_HI = (1.14, 3.94, 3.30)

# ----------------------------------------------------------------------------------------
# Materials (glTF-friendly Principled setups)
# ----------------------------------------------------------------------------------------
MATS = {}


def material(name, color, rough=0.5, metal=0.0, coat=0.0, coat_rough=0.04, transmission=0.0, ior=1.5,
             emission=None, spec=0.5, alpha=1.0):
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


PAINT_RGB = (0.50, 0.035, 0.028)   # "Signal Brick" solid red, tintable
material('Paint', PAINT_RGB, 0.28, 0.0, coat=1.0, coat_rough=0.03)
material('Box_Skin', (0.78, 0.79, 0.78), 0.34, 0.0, coat=0.4, coat_rough=0.08)
material('Metal_Alu', (0.62, 0.63, 0.64), 0.32, 1.0)
material('Metal_Chrome', (0.82, 0.83, 0.84), 0.05, 1.0)
material('Bumper_Steel', (0.075, 0.078, 0.082), 0.45, 0.55, coat=0.3, coat_rough=0.2)
material('Chassis_Black', (0.016, 0.016, 0.017), 0.55, 0.3)
material('Plastic_Textured', (0.020, 0.021, 0.022), 0.68)
material('Rubber_Tire', (0.012, 0.012, 0.013), 0.78)
material('Wheel_Steel', (0.60, 0.61, 0.60), 0.38, 0.35, coat=0.5, coat_rough=0.1)
material('Glass_Tinted', (0.32, 0.36, 0.36), 0.02, 0.0, transmission=1.0, ior=1.52)
material('Lens_Clear', (0.95, 0.96, 0.97), 0.01, 0.0, transmission=1.0, ior=1.49)
material('Lens_Red', (0.70, 0.02, 0.02), 0.03, 0.0, transmission=1.0, ior=1.49)
material('Lamp_LED_Head', (0.90, 0.93, 1.0), 0.2, 0.0, emission=(0.92, 0.95, 1.0))
material('Lamp_LED_Tail', (0.35, 0.01, 0.01), 0.3, 0.0, emission=(1.0, 0.02, 0.01))
material('Lamp_LED_Brake', (0.40, 0.01, 0.01), 0.3, 0.0, emission=(1.0, 0.01, 0.005))
material('Lamp_LED_Reverse', (0.80, 0.80, 0.80), 0.25, 0.0, emission=(1.0, 1.0, 1.0))
material('Lamp_LED_Indicator', (0.75, 0.33, 0.02), 0.3, 0.0, emission=(1.0, 0.42, 0.02))
material('Interior_Plastic', (0.060, 0.062, 0.066), 0.6)
material('Seat_Fabric', (0.045, 0.050, 0.060), 0.92)
material('Cargo_Floor', (0.23, 0.13, 0.065), 0.72)
material('Cargo_Liner', (0.55, 0.44, 0.30), 0.80)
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
    if old:
        remap = np.array([names.index(n) if n in names else 0 for n in old], np.int32)
        me.polygons.foreach_set('material_index', remap[np.clip(idx, 0, len(remap) - 1)])


# ----------------------------------------------------------------------------------------
# Mesh helpers
# ----------------------------------------------------------------------------------------
PART_LIST = []   # (object, parent node name, role) for everything that becomes runtime geometry


def link(o):
    bpy.context.scene.collection.objects.link(o)
    return o


def tri_count(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def apply_modifiers(o):
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = o.data
    o.modifiers.clear()
    o.data = me
    if old.users == 0:
        bpy.data.meshes.remove(old)
    return o


def boolean(target, operand, op='DIFFERENCE'):
    m = target.modifiers.new('bool', 'BOOLEAN')
    m.operation = op
    m.solver = 'MANIFOLD'
    m.material_mode = 'TRANSFER'
    m.object = operand
    apply_modifiers(target)
    return target


def drop(*objs):
    for o in objs:
        me = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if me is not None and me.users == 0:
            bpy.data.meshes.remove(me)


def duplicate(o, name):
    c = o.copy()
    c.data = o.data.copy()
    c.name = name
    return link(c)


def mesh_verts(o):
    v = np.empty(len(o.data.vertices) * 3, F32)
    o.data.vertices.foreach_get('co', v)
    return v.reshape(-1, 3)


def box_uv(o, scale=1.0):
    """Deterministic box projection in metres * scale."""
    me = o.data
    if not me.polygons:
        return
    if 'UVMap' not in me.uv_layers:
        me.uv_layers.new(name='UVMap')
    V = mesh_verts(o)
    lv = np.empty(len(me.loops), np.int32)
    me.loops.foreach_get('vertex_index', lv)
    lt = np.empty(len(me.polygons), np.int32)
    me.polygons.foreach_get('loop_total', lt)
    fn = np.empty(len(me.polygons) * 3, F32)
    me.polygons.foreach_get('normal', fn)
    n = np.abs(fn.reshape(-1, 3)[np.repeat(np.arange(len(me.polygons)), lt)])
    p = V[lv]
    ax = n.argmax(1)
    u = np.where(ax == 0, p[:, 1], p[:, 0])
    v = np.where(ax == 2, p[:, 1], p[:, 2])
    me.uv_layers['UVMap'].data.foreach_set('uv', (np.stack([u, v], 1) * scale).astype(F32).ravel())


def finish(o, mats, parent='Body', role='Exterior', sharp=34.0, smooth=True):
    """Assign materials, shading and UVs and register as runtime geometry (parent=None: helper only)."""
    if isinstance(mats, str):
        mats = [mats]
    set_mats(o, mats)
    if smooth:
        o.data.shade_smooth()
        o.data.set_sharp_from_angle(angle=math.radians(sharp))
    else:
        o.data.shade_flat()
    box_uv(o)
    if parent is not None:
        PART_LIST.append((o, parent, role))
    return o


def from_bm(name, bm):
    me = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    return link(bpy.data.objects.new(name, me))


def bevel_bm(bm, width, seg, min_angle=25.0):
    if width <= 0:
        return
    edges = [e for e in bm.edges if len(e.link_faces) == 2 and
             e.link_faces[0].normal.angle(e.link_faces[1].normal, 0) > math.radians(min_angle)]
    if edges:
        bmesh.ops.bevel(bm, geom=edges, offset=width, offset_type='OFFSET', segments=seg, profile=0.5,
                        affect='EDGES', clamp_overlap=True)


def rbox(name, c, s, mat, parent='Body', role='Exterior', bevel=0.0, seg=2, rot=(0, 0, 0)):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=s, verts=bm.verts)
    bm.normal_update()
    bevel_bm(bm, min(bevel, min(s) * 0.49), seg)
    M = Matrix.Translation(Vector(c)) @ Euler(rot, 'XYZ').to_matrix().to_4x4()
    bmesh.ops.transform(bm, matrix=M, verts=bm.verts)
    return finish(from_bm(name, bm), mat, parent, role)


def cyl(name, c, r, depth, mat, parent='Body', role='Exterior', axis='X', seg=24, r2=None, bevel=0.0, caps=True):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=caps, cap_tris=False, segments=seg, radius1=r,
                          radius2=r if r2 is None else r2, depth=depth)
    bm.normal_update()
    if bevel:
        bevel_bm(bm, bevel, 2, 40)
    R = {'X': Euler((0, math.pi / 2, 0)), 'Y': Euler((math.pi / 2, 0, 0)), 'Z': Euler((0, 0, 0))}[axis] \
        if isinstance(axis, str) else Vector(axis).to_track_quat('Z', 'Y')
    M = Matrix.Translation(Vector(c)) @ R.to_matrix().to_4x4()
    bmesh.ops.transform(bm, matrix=M, verts=bm.verts)
    return finish(from_bm(name, bm), mat, parent, role)


def rrect(w, h, r, n=4, cx=0.0, cy=0.0):
    """Rounded rectangle outline (CCW), centred."""
    r = min(r, w / 2 - 1e-4, h / 2 - 1e-4)
    pts = []
    for (sx, sy, a0) in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)):
        ccx, ccy = sx * (w / 2 - r), sy * (h / 2 - r)
        for k in range(n + 1):
            a = math.radians(a0 + 90 * k / n)
            pts.append((cx + ccx + r * math.cos(a), cy + ccy + r * math.sin(a)))
    return pts


def slab(name, origin, U, V, pts, t0, t1, mat=None, parent='Body', role='Exterior', bevel=0.0, seg=2, helper=False):
    """Extrude a 2D outline (in the U, V plane through origin) along W = U x V from t0 to t1."""
    O, U, V = Vector(origin), Vector(U).normalized(), Vector(V).normalized()
    W = U.cross(V)
    bm = bmesh.new()
    lo = [bm.verts.new(O + U * a + V * b + W * t0) for a, b in pts]
    hi = [bm.verts.new(O + U * a + V * b + W * t1) for a, b in pts]
    bm.faces.new(lo[::-1])
    bm.faces.new(hi)
    n = len(pts)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((lo[i], lo[j], hi[j], hi[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.normal_update()
    bevel_bm(bm, bevel, seg, 50)
    o = from_bm(name, bm)
    if helper:
        return o
    return finish(o, mat, parent, role)


def _prism(name, poly, x0, x1, bevel, seg):
    bm = bmesh.new()
    a = [bm.verts.new((x0, y, z)) for y, z in poly]
    b = [bm.verts.new((x1, y, z)) for y, z in poly]
    bm.faces.new(a)
    bm.faces.new(b[::-1])
    for i in range(len(poly)):
        j = (i + 1) % len(poly)
        bm.faces.new((a[i], a[j], b[j], b[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.normal_update()
    bevel_bm(bm, bevel, seg, 20)
    return from_bm(name, bm)


def offset_convex(poly, d):
    """Inset a convex (y, z) polygon by d."""
    P = [np.array(p, float) for p in poly]
    c = sum(P) / len(P)
    n = len(P)
    lines = []
    for i in range(n):
        a, b = P[i], P[(i + 1) % n]
        t = (b - a) / np.linalg.norm(b - a)
        nrm = np.array([-t[1], t[0]])
        if np.dot(c - a, nrm) < 0:
            nrm = -nrm
        lines.append((a + nrm * d, t))
    out = []
    for i in range(n):
        (p1, t1), (p2, t2) = lines[i - 1], lines[i]
        A = np.array([t1, -t2]).T
        s = np.linalg.solve(A, p2 - p1)
        out.append(tuple(p1 + t1 * s[0]))
    return out


def refine(o, maxlen=REFINE, passes=10):
    """Split long edges so the runtime dent layer has vertices to move (planar, shape-preserving)."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    for _ in range(passes):
        long = [e for e in bm.edges if e.calc_length() > maxlen]
        if not long:
            break
        bmesh.ops.subdivide_edges(bm, edges=long, cuts=1, use_grid_fill=False)
        bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return o


def grid(name, origin, U, V, lu, lv, mat, parent='Body', role='Exterior', step=0.10):
    """Single-sided flat skin panel as a regular grid (normal = U x V), origin at its centre."""
    O, U, V = Vector(origin), Vector(U).normalized(), Vector(V).normalized()
    nu, nv = max(1, round(lu / step)), max(1, round(lv / step))
    bm = bmesh.new()
    vs = [[bm.verts.new(O + U * (lu * (i / nu - 0.5)) + V * (lv * (j / nv - 0.5))) for j in range(nv + 1)]
          for i in range(nu + 1)]
    for i in range(nu):
        for j in range(nv):
            bm.faces.new((vs[i][j], vs[i + 1][j], vs[i + 1][j + 1], vs[i][j + 1]))
    return finish(from_bm(name, bm), mat, parent, role, smooth=False)


def tube(name, pts, radius, mat, parent='Body', role='Exterior', res=8):
    c = bpy.data.curves.new(name, 'CURVE')
    c.dimensions = '3D'
    c.bevel_depth = radius
    c.bevel_resolution = max(1, res // 4)
    c.use_fill_caps = True
    s = c.splines.new('POLY')
    s.points.add(len(pts) - 1)
    for p, co in zip(s.points, pts):
        p.co = (*co, 1)
    o = link(bpy.data.objects.new(name, c))
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
    bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.curves.remove(c)
    return finish(link(bpy.data.objects.new(name, me)), mat, parent, role, sharp=60)


def ribbon(name, pts, width, mat, parent='Body', role='Exterior', thick=0.004, up=(0, 0, 1)):
    pts = [Vector(p) for p in pts]
    bm = bmesh.new()
    rings = []
    for i, p in enumerate(pts):
        t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        side = t.cross(Vector(up))
        if side.length < 1e-4:
            side = t.cross(Vector((1, 0, 0)))
        side.normalize()
        nrm = side.cross(t).normalized()
        rings.append([bm.verts.new(p + side * s * width / 2 + nrm * k * thick / 2) for s, k in ((-1, -1), (1, -1), (1, 1), (-1, 1))])
    for a, b in zip(rings, rings[1:]):
        for i in range(4):
            j = (i + 1) % 4
            bm.faces.new((a[i], a[j], b[j], b[i]))
    bm.faces.new(rings[0][::-1])
    bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return finish(from_bm(name, bm), mat, parent, role, smooth=False)


def arc_shell(name, cy, cz, r0, r1, a0, a1, x0, x1, mat, parent='Body', role='Exterior', n=18):
    """Fender: an annular sector in (y, z) extruded along X."""
    outer = [(cy + r1 * math.cos(math.radians(a0 + (a1 - a0) * k / n)), cz + r1 * math.sin(math.radians(a0 + (a1 - a0) * k / n)))
             for k in range(n + 1)]
    inner = [(cy + r0 * math.cos(math.radians(a1 - (a1 - a0) * k / n)), cz + r0 * math.sin(math.radians(a1 - (a1 - a0) * k / n)))
             for k in range(n + 1)]
    o = _prism(name, outer + inner, x0, x1, 0.0, 1)
    return finish(o, mat, parent, role, sharp=40)


def text_mesh(name, s, loc, size, depth, mat, parent='Body', role='Exterior', rot=(math.pi / 2, 0, 0)):
    cu = bpy.data.curves.new(name, 'FONT')
    cu.body = s
    cu.size = size
    cu.extrude = depth / 2
    cu.align_x = 'CENTER'
    cu.align_y = 'CENTER'
    cu.resolution_u = 2
    o = link(bpy.data.objects.new(name, cu))
    o.location = loc
    o.rotation_euler = rot
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
    mw = o.matrix_world.copy()
    bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.curves.remove(cu)
    me.transform(mw)
    return finish(link(bpy.data.objects.new(name, me)), mat, parent, role, sharp=30)


def mirror_x(o, name):
    """Mirrored copy across X (flips winding back)."""
    c = duplicate(o, name)
    bm = bmesh.new()
    bm.from_mesh(c.data)
    bmesh.ops.scale(bm, vec=(-1, 1, 1), verts=bm.verts)
    bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    bm.to_mesh(c.data)
    bm.free()
    c.data.update()
    return c


def sides(fn):
    """Call fn(sign, label) for the left (-X) and right (+X) sides."""
    return [fn(-1, 'L'), fn(1, 'R')]


# ----------------------------------------------------------------------------------------
# Hierarchy and hinge pivots (Blender coordinates)
# ----------------------------------------------------------------------------------------
def empty(name, loc=(0, 0, 0), parent=None, size=0.1):
    o = bpy.data.objects.new(name, None)
    o.empty_display_size = size
    link(o)
    o.location = loc
    if parent:
        o.parent = parent
    return o


ROOTOBJ = empty('Tolvan_Box')
ROOTOBJ['asset_id'] = ASSET
ROOTOBJ['vehicle_schema'] = 2
ROOTOBJ['license'] = 'MIT - original procedural geometry and materials (scripts/car_tolvan_box.py)'
BODY = empty('Body', parent=ROOTOBJ)


def front_y(z):
    """Cab front face (lower panel) y at height z."""
    return CAB_Y0 + (z - CAB_Z0) / (1.86 - CAB_Z0) * (-0.035)


DOOR_Y = (-3.06, -1.98)
DOOR_Z = (1.22, 2.84)
HOOD_X, HOOD_Z = 0.72, (1.22, 1.80)
PIVOTS = {
    'Door_FL': (-CAB_W, DOOR_Y[0], 2.0), 'Door_FR': (CAB_W, DOOR_Y[0], 2.0),
    'Hood': (0.0, front_y(HOOD_Z[1]), HOOD_Z[1]),
    'RollDoor': (0.0, 4.005, DOOR_Z1),
    'FuelCap': (0.92, -0.38, 0.86),
    'Mirror_L': (-CAB_W, -3.04, 2.25), 'Mirror_R': (CAB_W, -3.04, 2.25),
    'Bumper_Front': (0.0, -3.39, 0.735), 'Bumper_Rear': (0.0, 4.04, 0.62),
}
PIVOT = {n: empty(n, loc, BODY, 0.15) for n, loc in PIVOTS.items()}
PIVOT['Body'] = BODY
# part id -> (node, kind, side, blender axis, open angle (glTF sign), seconds, lockable)
PART_DEFS = {
    'door_fl': ('Door_FL', 'door', 'left', 'Z', 1.15, 0.9, True),
    'door_fr': ('Door_FR', 'door', 'right', 'Z', -1.15, 0.9, True),
    'hood': ('Hood', 'hood', 'front', 'X', -1.05, 1.2, False),
    'tailgate': ('RollDoor', 'tailgate', 'rear', 'X', -1.50, 2.6, True),
    'fuel_flap': ('FuelCap', 'fuel_flap', 'right', 'Y', 1.30, 0.5, True),
}

# ----------------------------------------------------------------------------------------
# Cab shell: bevelled profile prism, hollowed, with doors, service flap and apertures.
# ----------------------------------------------------------------------------------------
CAB_PROFILE = [(CAB_Y1, CAB_Z0), (CAB_Y0, CAB_Z0), (-3.345, 1.86), (-3.17, 2.80), (-3.02, CAB_Z1), (CAB_Y1, CAB_Z1)]
WS_A, WS_B = Vector((0, -3.345, 1.86)), Vector((0, -3.17, 2.80))
WS_V = (WS_B - WS_A).normalized()
WS_N = Vector((0, -WS_V.z, WS_V.y))           # outward (forward-facing) windshield normal
WS_L = (WS_B - WS_A).length


def build_cab():
    outer = _prism('cab_outer', CAB_PROFILE, -CAB_W, CAB_W, 0.09, 4)
    inner = _prism('cab_inner', offset_convex(CAB_PROFILE, WALL), -CAB_W + WALL, CAB_W - WALL, 0.06, 3)
    shell = boolean(outer, inner)
    drop(inner)
    shell.name = 'Cab_Shell'
    cut = []
    # Windshield aperture along the raked glass plane.
    mid = WS_A + WS_V * (WS_L * 0.5)
    cut.append(slab('c_ws', mid + WS_N * 0.12, (1, 0, 0), WS_V, rrect(2.04, WS_L * 0.80, 0.08, 5), -0.30, 0.0,
                    helper=True))
    # Cab back window.
    cut.append(slab('c_bw', (0, CAB_Y1 - 0.15, 2.38), (1, 0, 0), (0, 0, 1), rrect(0.84, 0.40, 0.05), -0.3, 0.0,
                    helper=True))
    # Headlamp apertures in the lower front corners.
    for sx in (-1, 1):
        cut.append(slab('c_hl', (sx * 0.925, -3.55, 1.345), (1, 0, 0), (0, 0, 1), rrect(0.25, 0.25, 0.03), -0.32, 0.0,
                        helper=True))
    for c in cut:
        boolean(shell, c)
        drop(c)
    pieces = {}
    for sx, lab in ((-1, 'FL'), (1, 'FR')):
        x0, x1 = (-1.32, -0.95) if sx < 0 else (0.95, 1.32)
        yc, zc = sum(DOOR_Y) / 2, sum(DOOR_Z) / 2
        w, h = DOOR_Y[1] - DOOR_Y[0], DOOR_Z[1] - DOOR_Z[0]
        inner_box = _prism('k_door', rrect_yz(yc, zc, w - GAP, h - GAP, 0.05), x0, x1, 0.0, 1)
        outer_box = _prism('k_gap', rrect_yz(yc, zc, w + GAP, h + GAP, 0.055), x0, x1, 0.0, 1)
        door = duplicate(shell, 'Door_%s_Shell' % lab)
        boolean(door, inner_box, 'INTERSECT')
        boolean(shell, outer_box)
        drop(inner_box, outer_box)
        win = _prism('c_win', rrect_yz(-2.52, 2.37, 0.90, 0.74, 0.06), x0, x1, 0.0, 1)
        boolean(door, win)
        drop(win)
        pieces[lab] = door
    # Front service flap (the "hood" of a cab-over): fluids, radiator and fuse access.
    hz = sum(HOOD_Z) / 2
    inner_box = slab('k_hood', (0, -3.65, hz), (1, 0, 0), (0, 0, 1), rrect(2 * HOOD_X - GAP, HOOD_Z[1] - HOOD_Z[0] - GAP, 0.04),
                     -0.42, 0.0, helper=True)
    outer_box = slab('k_hgap', (0, -3.65, hz), (1, 0, 0), (0, 0, 1), rrect(2 * HOOD_X + GAP, HOOD_Z[1] - HOOD_Z[0] + GAP, 0.045),
                     -0.42, 0.0, helper=True)
    hood = duplicate(shell, 'Hood_Shell')
    boolean(hood, inner_box, 'INTERSECT')
    boolean(shell, outer_box)
    drop(inner_box, outer_box)
    for k in range(7):
        slot = slab('c_slot', (0, -3.6, 1.40 + k * 0.055), (1, 0, 0), (0, 0, 1), rrect(1.18, 0.026, 0.012), -0.4, 0.0,
                    helper=True)
        boolean(hood, slot)
        drop(slot)
    pieces['hood'] = hood
    for o in [shell, *pieces.values()]:
        refine(o)
    return shell, pieces


def rrect_yz(yc, zc, w, h, r):
    return [(yc + a, zc + b) for a, b in rrect(w, h, r, 4)]


SHELL, CAB_PIECES = build_cab()
finish(SHELL, 'Paint', 'Body', 'Exterior', sharp=30)
finish(CAB_PIECES['FL'], 'Paint', 'Door_FL', 'Shell', sharp=30)
finish(CAB_PIECES['FR'], 'Paint', 'Door_FR', 'Shell', sharp=30)
finish(CAB_PIECES['hood'], 'Paint', 'Hood', 'Shell', sharp=30)
log('cab shell', tri_count(SHELL), 'doors', tri_count(CAB_PIECES['FL']), 'hood', tri_count(CAB_PIECES['hood']))

# Roof fairing (wind deflector) blending the cab roof up to the box.
FAIRING = _prism('Fairing', [(-2.82, CAB_Z1 - 0.01), (-1.66, CAB_Z1 - 0.01), (-1.66, 3.33), (-1.98, 3.33)], -1.08, 1.08, 0.05, 3)
refine(FAIRING)
finish(FAIRING, 'Paint', 'Body', 'Exterior', sharp=30)

# --- Glass ---
GLASS = []
mid = WS_A + WS_V * (WS_L * 0.5)
GLASS.append((slab('Glass_Windshield', mid - WS_N * 0.019, (1, 0, 0), WS_V, rrect(2.08, WS_L * 0.80 + 0.04, 0.09, 5),
                   0.0, 0.007, 'Glass_Tinted', parent=None), 'Body'))
GLASS.append((slab('Glass_Rear', (0, CAB_Y1 - 0.019, 2.38), (1, 0, 0), (0, 0, 1), rrect(0.88, 0.44, 0.06), -0.004, 0.004,
                   'Glass_Tinted', parent=None), 'Body'))
for sx, lab in ((-1, 'FL'), (1, 'FR')):
    GLASS.append((slab('Glass_Door_' + lab, (sx * (CAB_W - 0.018), -2.52, 2.37), (0, 1, 0), (0, 0, 1),
                       rrect(0.93, 0.77, 0.07), -0.004, 0.004, 'Glass_Tinted', parent=None), 'Door_' + lab))

# --- Window seals, door handles, grab handles, steps ---
for sx, lab in ((-1, 'FL'), (1, 'FR')):
    ring = slab('seal', (sx * (CAB_W + 0.004), -2.52, 2.37), (0, 1, 0), (0, 0, 1), rrect(0.93, 0.77, 0.07), -0.008, 0.008,
                helper=True)
    hole = slab('seal_h', (sx * (CAB_W + 0.004), -2.52, 2.37), (0, 1, 0), (0, 0, 1), rrect(0.88, 0.72, 0.05), -0.03, 0.03,
                helper=True)
    boolean(ring, hole)
    drop(hole)
    finish(ring, 'Plastic_Textured', 'Door_' + lab, 'Shell')
    rbox('Handle_' + lab, (sx * 1.162, -2.13, 1.86), (0.028, 0.17, 0.045), 'Plastic_Textured', 'Door_' + lab, 'Shell', 0.01)
    rbox('Lock_' + lab, (sx * 1.163, -2.24, 1.86), (0.02, 0.03, 0.03), 'Metal_Chrome', 'Door_' + lab, 'Shell', 0.008)
    tube('Grab_' + lab, [(sx * 1.15, -1.80, 1.42), (sx * 1.20, -1.80, 1.46), (sx * 1.20, -1.80, 2.52), (sx * 1.15, -1.80, 2.56)],
         0.016, 'Metal_Chrome')
    rbox('StepHanger_' + lab, (sx * 0.955, -2.83, 0.85), (0.03, 0.50, 0.62), 'Chassis_Black', bevel=0.01)
    for z in (0.60, 0.90):
        rbox('Step_' + lab, (sx * 1.075, -2.83, z), (0.23, 0.46, 0.035), 'Plastic_Textured', bevel=0.008)
    # Door beltline trim and lower cab-side kick plate (black, not paint).
    rbox('Kick_' + lab, (sx * (CAB_W + 0.004), -1.80, 1.30), (0.012, 0.30, 0.20), 'Plastic_Textured', bevel=0.004)

# --- Headlamps (Lamp_Head_*), front indicators (Lamp_Indicator_F*) ---
LAMPS = {}


def lamp_add(node, o):
    LAMPS.setdefault(node, []).append(o)
    return o


for sx, lab in ((-1, 'L'), (1, 'R')):
    x = sx * 0.925
    yf = front_y(1.345)
    lamp_add('Lamp_Head_' + lab, rbox('hl_house', (x, yf + 0.10, 1.345), (0.26, 0.17, 0.26), 'Cavity_Black', None, bevel=0.02))
    lamp_add('Lamp_Head_' + lab, rbox('hl_refl', (x, yf + 0.06, 1.37), (0.23, 0.01, 0.18), 'Metal_Chrome', None, bevel=0.004))
    for dx in (-0.055, 0.055):
        lamp_add('Lamp_Head_' + lab, cyl('hl_proj', (x + dx, yf + 0.035, 1.38), 0.045, 0.05, 'Metal_Chrome', None, axis='Y', seg=20))
        lamp_add('Lamp_Head_' + lab, cyl('hl_led', (x + dx, yf + 0.008, 1.38), 0.032, 0.012, 'Lamp_LED_Head', None, axis='Y', seg=20))
    lamp_add('Lamp_Head_' + lab, slab('hl_drl', (x, yf + 0.012, 1.445), (1, 0, 0), (0, 0, 1), rrect(0.20, 0.016, 0.008), -0.006, 0.006,
                                      'Lamp_LED_Head', None))
    lamp_add('Lamp_Head_' + lab, slab('hl_lens', (x, yf - 0.002, 1.345), (1, 0, 0), (0, 0, 1), rrect(0.244, 0.244, 0.028), -0.004, 0.004,
                                      'Lens_Clear', None))
    lamp_add('Lamp_Indicator_F' + lab, slab('fi', (x, yf + 0.012, 1.262), (1, 0, 0), (0, 0, 1), rrect(0.21, 0.03, 0.01), -0.006, 0.006,
                                            'Lamp_LED_Indicator', None))
    # Side repeater on the cab corner (part of the indicator node).
    lamp_add('Lamp_Indicator_F' + lab, slab('fi_rep', (sx * (CAB_W + 0.002), -3.13, 1.62), (0, 1, 0), (0, 0, 1), rrect(0.07, 0.03, 0.012),
                                            -0.006, 0.006, 'Lamp_LED_Indicator', None))

# Roof clearance lamps (static amber markers), front lower grille, service-bay internals.
for k in range(5):
    rbox('Marker_Roof', (-0.40 + 0.20 * k, -2.94, CAB_Z1 + 0.012), (0.07, 0.035, 0.026), 'Lamp_LED_Indicator', bevel=0.008)
LOWGRILLE = rbox('LowGrille', (0, -3.29, 1.035), (2.10, 0.04, 0.23), 'Plastic_Textured', bevel=0.01)
for k in range(3):
    rbox('LowGrille_slat', (0, -3.315, 0.975 + 0.055 * k), (1.80, 0.02, 0.018), 'Cavity_Black')
text_mesh('Badge', 'TOLVAN', (0, front_y(1.29) - 0.004, 1.29), 0.075, 0.006, 'Metal_Chrome', 'Hood', 'Shell')
rbox('Hood_Mesh', (0, -3.29, 1.57), (1.24, 0.008, 0.40), 'Cavity_Black', 'Hood', 'Shell')
# Service bay behind the flap (fixed to the cab).
rbox('Bay_Back', (0, -3.13, 1.51), (1.44, 0.02, 0.58), 'Cavity_Black', role='Bay')
for sx in (-1, 1):
    rbox('Bay_Side', (sx * 0.73, -3.22, 1.51), (0.02, 0.18, 0.58), 'Cavity_Black', role='Bay')
rbox('Bay_Floor', (0, -3.22, 1.225), (1.44, 0.18, 0.02), 'Cavity_Black', role='Bay')
for k in range(9):
    rbox('Radiator_Fin', (-0.32 + k * 0.08, -3.15, 1.54), (0.012, 0.03, 0.48), 'Chassis_Black', role='Bay')
cyl('Coolant_Tank', (0.48, -3.20, 1.52), 0.075, 0.20, 'Cargo_Liner', role='Bay', axis='Z', seg=20, bevel=0.01)
cyl('Coolant_Cap', (0.48, -3.20, 1.63), 0.035, 0.025, 'Chassis_Black', role='Bay', axis='Z', seg=16)
rbox('Washer_Tank', (-0.50, -3.21, 1.48), (0.18, 0.12, 0.28), 'Interior_Plastic', role='Bay', bevel=0.02)
cyl('Washer_Cap', (-0.50, -3.21, 1.635), 0.03, 0.03, 'Lamp_LED_Reverse', role='Bay', axis='Z', seg=12)
tube('Dipstick', [(0.20, -3.20, 1.30), (0.20, -3.24, 1.62), (0.24, -3.25, 1.66), (0.16, -3.25, 1.66), (0.20, -3.24, 1.62)],
     0.008, 'Lamp_LED_Indicator', role='Bay')
rbox('FuseBox', (0.0, -3.20, 1.30), (0.30, 0.08, 0.12), 'Interior_Plastic', role='Bay', bevel=0.01)

# --- Mirrors (Mirror_L/R pivots on the cab corner, fold back when hit) ---
def build_mirror(sx, lab):
    node = 'Mirror_' + lab
    xo = sx * 1.43
    tube('MirrorArm_' + lab, [(sx * 1.13, -3.03, 2.58), (sx * 1.30, -3.07, 2.60), (xo, -3.08, 2.58)], 0.013, 'Chassis_Black', node, 'Mirror')
    tube('MirrorArm2_' + lab, [(sx * 1.13, -3.03, 1.93), (sx * 1.30, -3.07, 1.91), (xo, -3.08, 1.93)], 0.013, 'Chassis_Black', node, 'Mirror')
    tube('MirrorRod_' + lab, [(xo, -3.08, 1.90), (xo, -3.08, 2.61)], 0.012, 'Chassis_Black', node, 'Mirror')
    rbox('MirrorHead_' + lab, (xo + sx * 0.02, -3.10, 2.32), (0.21, 0.07, 0.40), 'Plastic_Textured', node, 'Mirror', 0.025, 3)
    rbox('MirrorGlass_' + lab, (xo + sx * 0.02, -3.063, 2.32), (0.18, 0.004, 0.36), 'Metal_Chrome', node, 'Mirror', 0.0015)
    rbox('SpotHead_' + lab, (xo + sx * 0.02, -3.10, 2.02), (0.18, 0.06, 0.14), 'Plastic_Textured', node, 'Mirror', 0.025, 3)
    rbox('SpotGlass_' + lab, (xo + sx * 0.02, -3.068, 2.02), (0.15, 0.004, 0.11), 'Metal_Chrome', node, 'Mirror', 0.0015)
    for z in (1.93, 2.58):
        rbox('MirrorFoot_' + lab, (sx * 1.155, -3.03, z), (0.025, 0.07, 0.06), 'Chassis_Black', node, 'Mirror', 0.01)


sides(build_mirror)

# --- Wipers ---
for x0, x1 in ((-0.10, -0.95), (0.88, 0.02)):
    p0 = WS_A + WS_V * 0.10 + WS_N * 0.012
    ribbon('Wiper', [p0 + Vector((x0, 0, 0)), p0 + Vector((x1, 0, 0)) + WS_V * 0.04], 0.022, 'Plastic_Textured',
           thick=0.012, up=tuple(WS_N))

# ----------------------------------------------------------------------------------------
# Front bumper (separate node, pivot at its mount centre), lower step and tow points
# ----------------------------------------------------------------------------------------
B = 'Bumper_Front'
rbox('BumperF_Beam', (0, -3.39, 0.735), (2.40, 0.18, 0.37), 'Bumper_Steel', B, 'Shell', 0.045, 3)
for sx in (-1, 1):
    rbox('BumperF_Step', (sx * 1.00, -3.39, 0.925), (0.36, 0.15, 0.012), 'Plastic_Textured', B, 'Shell', 0.004)
    cyl('Fog', (sx * 0.84, -3.482, 0.69), 0.052, 0.012, 'Lens_Clear', B, 'Shell', axis='Y', seg=20)
    cyl('FogRing', (sx * 0.84, -3.478, 0.69), 0.064, 0.012, 'Metal_Chrome', B, 'Shell', axis='Y', seg=20)
    rbox('TowEye', (sx * 0.52, -3.49, 0.585), (0.06, 0.04, 0.05), 'Chassis_Black', B, 'Shell', 0.012)
rbox('PlateF', (0, -3.484, 0.74), (0.52, 0.006, 0.115), 'Box_Skin', B, 'Shell', 0.006)
rbox('PlateF_Frame', (0, -3.481, 0.74), (0.55, 0.004, 0.14), 'Plastic_Textured', B, 'Shell', 0.004)
for z in (0.62, 0.86):
    rbox('BumperF_Groove', (0, -3.482, z), (1.30, 0.006, 0.012), 'Chassis_Black', B, 'Shell')

# ----------------------------------------------------------------------------------------
# Chassis: frame rails, crossmembers, engine block, axles, tank, battery, exhaust, fenders
# ----------------------------------------------------------------------------------------
for sx in (-1, 1):
    rbox('FrameRail', (sx * 0.43, 0.35, 0.75), (0.08, 7.25, 0.26), 'Chassis_Black', bevel=0.008)
for y in (-2.95, -1.25, 0.40, 1.60, 2.80, 3.92):
    rbox('Crossmember', (0, y, 0.74), (0.80, 0.08, 0.18), 'Chassis_Black', bevel=0.006)
rbox('Engine', (0, -2.55, 0.92), (0.86, 1.30, 0.50), 'Cavity_Black', bevel=0.06)
rbox('Gearbox', (0, -1.55, 0.78), (0.42, 0.70, 0.34), 'Cavity_Black', bevel=0.05)
cyl('Driveshaft', (0, 0.25, 0.60), 0.045, 3.6, 'Chassis_Black', axis='Y', seg=12)
rbox('FrontBeam', (0, AXLE_F, AXLE_Z + 0.02), (1.60, 0.10, 0.12), 'Chassis_Black', bevel=0.01)
for sx in (-1, 1):
    for y0 in (AXLE_F, AXLE_R):
        for k in range(4):
            rbox('Leaf', (sx * 0.43, y0, AXLE_Z + 0.09 + k * 0.022), (0.075, 1.30 - k * 0.22, 0.018), 'Chassis_Black', bevel=0.004)
    # wheel-house liners hide the engine bay from the side
    rbox('Liner', (sx * 0.78, -2.10, 0.98), (0.015, 1.10, 0.36), 'Plastic_Textured')
# Fuel tank (right) with straps; the filler cap is the fuel_flap part.
cyl('FuelTank', (0.80, -0.55, 0.66), 0.25, 1.05, 'Metal_Alu', axis='Y', seg=32, bevel=0.03)
for y in (-0.88, -0.22):
    cyl('TankStrap', (0.80, y, 0.66), 0.256, 0.05, 'Chassis_Black', axis='Y', seg=32)
cyl('FillerNeck', (0.92, -0.38, 0.84), 0.04, 0.05, 'Chassis_Black', axis=(0.6, 0, 0.8), seg=16)
cyl('FuelCap_Shell', (0.92, -0.38, 0.862), 0.05, 0.022, 'Chassis_Black', 'FuelCap', 'Shell', axis=(0.6, 0, 0.8), seg=20,
    bevel=0.006)
# Battery box, air tank (left); exhaust (right, behind the tank).
rbox('BatteryBox', (-0.82, -0.70, 0.70), (0.38, 0.70, 0.40), 'Chassis_Black', bevel=0.02)
rbox('BatteryLid', (-0.82, -0.70, 0.905), (0.40, 0.72, 0.02), 'Plastic_Textured', bevel=0.006)
cyl('AirTank', (-0.72, 0.55, 0.70), 0.13, 0.85, 'Chassis_Black', axis='Y', seg=24, bevel=0.03)
cyl('Muffler', (0.70, 0.75, 0.66), 0.17, 0.70, 'Bumper_Steel', axis='Y', seg=24, bevel=0.03)
tube('Tailpipe', [(0.70, 1.10, 0.62), (0.80, 1.35, 0.55), (0.95, 1.45, 0.48)], 0.045, 'Bumper_Steel')
# Fenders: front mudguards (on the cab side of the steer wheels) and rear arches over the duals.
for sx in (-1, 1):
    arc_shell('FenderF', AXLE_F, AXLE_Z, 0.50, 0.512, 12, 168, *sorted((sx * 0.86, sx * 1.15)), 'Plastic_Textured')
    arc_shell('FenderR', AXLE_R, AXLE_Z, 0.54, 0.552, 18, 162, *sorted((sx * 0.64, sx * 1.22)), 'Plastic_Textured')
    rbox('MudFlap', (sx * 0.93, AXLE_R + 0.58, 0.62), (0.56, 0.012, 0.62), 'Plastic_Textured', bevel=0.004)
    rbox('MudFlapF', (sx * 1.00, AXLE_F + 0.54, 0.70), (0.30, 0.012, 0.40), 'Plastic_Textured', bevel=0.004)

# ----------------------------------------------------------------------------------------
# Box body: grid skins, extruded alloy rails and posts, rear frame, load floor, liners
# ----------------------------------------------------------------------------------------
BOX_LEN = (BOX_Y1 - 0.12) - (BOX_Y0 + 0.05)          # between the front posts and the rear frame
BOX_MID = ((BOX_Y1 - 0.12) + (BOX_Y0 + 0.05)) / 2
for sx in (-1, 1):
    grid('BoxSide', (sx * 1.215, BOX_MID, 2.235), (0, -sx, 0), (0, 0, 1), BOX_LEN, 2.13, 'Box_Skin')
    rbox('PostFront', (sx * 1.17, BOX_Y0 + 0.05, 2.23), (0.10, 0.10, 2.34), 'Metal_Alu', bevel=0.035, seg=3)
    rbox('TopRail', (sx * 1.19, BOX_MID, 3.35), (0.07, BOX_LEN, 0.10), 'Metal_Alu', bevel=0.012)
    rbox('BottomRail', (sx * 1.195, BOX_MID, 1.115), (0.07, BOX_LEN, 0.11), 'Metal_Alu', bevel=0.012)
    rbox('RubRail', (sx * 1.226, BOX_MID, 1.62), (0.012, BOX_LEN, 0.05), 'Metal_Alu', bevel=0.004)
    rbox('PostRear', (sx * 1.15, BOX_Y1 - 0.06, 2.23), (0.14, 0.12, 2.34), 'Metal_Alu', bevel=0.012)
    for k in range(3):
        rbox('Marker_Side', (sx * 1.232, BOX_Y0 + 0.6 + k * 2.2, 1.115), (0.01, 0.07, 0.035), 'Lamp_LED_Indicator', bevel=0.004)
    # Conspicuity tape (alternating red / white) along the bottom rail and the rear posts.
    for k in range(10):
        rbox('Tape', (sx * 1.232, BOX_Y0 + 0.9 + k * 0.5, 1.09), (0.004, 0.25, 0.04), 'Lens_Red' if k % 2 else 'Box_Skin')
grid('BoxFront', (0, BOX_Y0 - 0.005, 2.23), (1, 0, 0), (0, 0, 1), 2.26, 2.34, 'Box_Skin')
grid('BoxRoof', (0, BOX_MID, BOX_Z1 - 0.005), (1, 0, 0), (0, 1, 0), 2.30, BOX_LEN, 'Box_Skin')
# The front rails stand 4 mm proud of the front skin: flush (BOX_Y0 + 0.03), their faces shared its plane and z-fought.
rbox('TopRailF', (0, BOX_Y0 + 0.026, 3.35), (2.30, 0.07, 0.10), 'Metal_Alu', bevel=0.012)
rbox('BottomRailF', (0, BOX_Y0 + 0.026, 1.115), (2.30, 0.07, 0.11), 'Metal_Alu', bevel=0.012)
# Rear frame: header, sill, dock bumpers; door guide tracks curve into the ceiling.
rbox('Header', (0, BOX_Y1 - 0.06, (DOOR_Z1 + BOX_Z1) / 2), (2.16, 0.12, BOX_Z1 - DOOR_Z1), 'Metal_Alu', bevel=0.012)
rbox('Sill', (0, BOX_Y1 - 0.055, (BOX_Z0 + FLOOR_Z) / 2), (2.16, 0.13, FLOOR_Z - BOX_Z0), 'Metal_Alu', bevel=0.012)
for sx in (-1, 1):
    rbox('DockBumper', (sx * 0.78, BOX_Y1 - 0.02, 0.97), (0.22, 0.12, 0.17), 'Rubber_Tire', bevel=0.02)
    for k in range(4):
        rbox('TapeRear', (sx * 1.15, BOX_Y1 + 0.002, 1.25 + k * 0.5), (0.10, 0.004, 0.25), 'Lens_Red' if k % 2 else 'Box_Skin')
    xs = sx * 1.085
    tube('DoorTrack', [(xs, 3.975, FLOOR_Z), (xs, 3.975, 3.04), (xs, 3.94, 3.16), (xs, 3.86, 3.24), (xs, 3.74, 3.27), (xs, 1.90, 3.27)],
         0.016, 'Metal_Alu', role='Cargo')
for k in range(3):
    rbox('Marker_ID', (-0.18 + 0.18 * k, BOX_Y1 + 0.002, 3.26), (0.07, 0.01, 0.035), 'Lens_Red', bevel=0.004)
# Load floor (hardwood planks), cross sills and subframe under it.
for k in range(12):
    w = 2.28 / 12
    rbox('Plank', (-1.14 + w * (k + 0.5), (CARGO_LO[1] + CARGO_HI[1]) / 2 + 0.02, FLOOR_Z - 0.055), (w - 0.004, 5.38, 0.11),
         'Cargo_Floor', role='Cargo', bevel=0.002, seg=1)
for k in range(13):
    rbox('CrossSill', (0, BOX_Y0 + 0.2 + k * 0.42, 1.10), (2.40, 0.06, 0.08), 'Chassis_Black')
for sx in (-1, 1):
    rbox('Subframe', (sx * 0.43, 1.25, 0.97), (0.10, 5.50, 0.18), 'Chassis_Black', bevel=0.006)
    # Interior: plywood liners and logistic tracks.
    rbox('LinerSide', (sx * 1.162, 1.27, 2.275), (0.012, 5.34, 2.05), 'Cargo_Liner', role='Cargo')
    for z in (1.90, 2.70):
        rbox('Logistic', (sx * 1.152, 1.27, z), (0.008, 5.30, 0.10), 'Metal_Alu', role='Cargo')
rbox('LinerFront', (0, -1.432, 2.275), (2.32, 0.012, 2.05), 'Cargo_Liner', role='Cargo')
rbox('Ceiling', (0, 1.27, 3.305), (2.32, 5.36, 0.01), 'Box_Skin', role='Cargo')
for y in (0.0, 2.6):
    cyl('DomeLamp', (0, y, 3.29), 0.08, 0.02, 'Lens_Clear', role='Cargo', axis='Z', seg=20)
# A wall-mounted ratchet strap and a pair of tie-down rings: shows scale and use.
for y in (0.4, 2.2):
    for sx in (-1, 1):
        cyl('TieRing', (sx * 1.13, y, FLOOR_Z + 0.03), 0.03, 0.012, 'Metal_Chrome', role='Cargo', axis='Z', seg=12)

# --- Roll-up door (RollDoor pivot at the top of the opening; opens up and in under the roof) ---
D = 'RollDoor'
SLAT_H = (DOOR_Z1 - FLOOR_Z) / 8
slats = []
for k in range(8):
    z = FLOOR_Z + SLAT_H * (k + 0.5)
    slats.append(rbox('Slat', (0, 3.99, z), (2 * DOOR_X - 0.01, 0.03, SLAT_H - 0.002), 'Box_Skin', D, 'Shell', 0.012, 2))
rbox('DoorBottomBar', (0, 4.002, FLOOR_Z + 0.04), (2 * DOOR_X - 0.01, 0.035, 0.08), 'Metal_Alu', D, 'Shell', 0.01)
rbox('DoorSeal', (0, 3.995, FLOOR_Z + 0.006), (2 * DOOR_X - 0.01, 0.04, 0.012), 'Rubber_Tire', D, 'Shell')
tube('DoorHandle', [(-0.26, 4.01, FLOOR_Z + 0.16), (-0.24, 4.04, FLOOR_Z + 0.16), (0.24, 4.04, FLOOR_Z + 0.16), (0.26, 4.01, FLOOR_Z + 0.16)],
     0.014, 'Metal_Chrome', D, 'Shell')
rbox('DoorLock', (0.48, 4.012, FLOOR_Z + 0.11), (0.10, 0.02, 0.08), 'Metal_Chrome', D, 'Shell', 0.006)
ribbon('PullStrap', [(0.0, 4.012, FLOOR_Z + 0.10), (0.02, 4.03, FLOOR_Z - 0.05), (0.03, 4.04, FLOOR_Z - 0.30)], 0.035,
       'Plastic_Textured', D, 'Shell', thick=0.003, up=(0, 1, 0))
rbox('DoorInner', (0, 3.973, (FLOOR_Z + DOOR_Z1) / 2), (2 * DOOR_X - 0.04, 0.004, DOOR_Z1 - FLOOR_Z - 0.04), 'Box_Skin', D, 'Trim')

# ----------------------------------------------------------------------------------------
# Rear lamp bar, combination lamps and underrun guard (Bumper_Rear)
# ----------------------------------------------------------------------------------------
rbox('LampBar', (0, 4.03, 0.875), (2.30, 0.05, 0.22), 'Chassis_Black', bevel=0.01)
rbox('PlateR', (0, 4.06, 0.86), (0.52, 0.006, 0.115), 'Box_Skin', bevel=0.006)
cyl('PlateLamp', (0, 4.06, 0.95), 0.025, 0.02, 'Lens_Clear', axis='Y', seg=12)
for sx, lab in ((-1, 'L'), (1, 'R')):
    def lamp(node, x0, x1, z0, z1, emit, lens):
        xc, zc = sx * (x0 + x1) / 2, (z0 + z1) / 2
        lamp_add(node, rbox('rl_' + node, (xc, 4.064, zc), (x1 - x0 - 0.008, 0.014, z1 - z0 - 0.008), emit, None, bevel=0.004))
        lamp_add(node, rbox('rl_lens', (xc, 4.074, zc), (x1 - x0 - 0.004, 0.006, z1 - z0 - 0.004), lens, None, bevel=0.002))
    rbox('RearLampHousing', (sx * 0.895, 4.058, 0.875), (0.50, 0.02, 0.19), 'Plastic_Textured', bevel=0.008)
    lamp('Lamp_Indicator_R' + lab, 0.98, 1.13, 0.79, 0.96, 'Lamp_LED_Indicator', 'Lens_Clear')
    lamp('Lamp_Tail_' + lab, 0.80, 0.975, 0.88, 0.96, 'Lamp_LED_Tail', 'Lens_Red')
    lamp('Lamp_Brake_' + lab, 0.80, 0.975, 0.79, 0.875, 'Lamp_LED_Brake', 'Lens_Red')
    lamp('Lamp_Reverse_' + lab, 0.655, 0.795, 0.79, 0.96, 'Lamp_LED_Reverse', 'Lens_Clear')
    # Upper rear clearance lamps light with the tail lamps.
    lamp_add('Lamp_Tail_' + lab, rbox('rl_clear', (sx * 1.0, BOX_Y1 + 0.004, 3.26), (0.08, 0.012, 0.04), 'Lamp_LED_Tail', None, bevel=0.004))
    rbox('Reflector', (sx * 1.10, 4.058, 0.72), (0.08, 0.008, 0.05), 'Lens_Red', bevel=0.004)
B = 'Bumper_Rear'
rbox('Underrun_Bar', (0, 4.04, 0.53), (2.20, 0.12, 0.14), 'Bumper_Steel', B, 'Shell', 0.025, 3)
for sx in (-1, 1):
    rbox('Underrun_Strut', (sx * 0.43, 3.99, 0.70), (0.09, 0.08, 0.28), 'Bumper_Steel', B, 'Shell', 0.012)
    rbox('Underrun_Step', (sx * 0.62, 4.06, 0.605), (0.30, 0.10, 0.012), 'Plastic_Textured', B, 'Shell', 0.004)

# ----------------------------------------------------------------------------------------
# Cab interior: floor, engine tunnel, dash and cluster, steering, seats, door cards, trim
# ----------------------------------------------------------------------------------------
CAB_FLOOR = 1.30
rbox('CabFloor', (0, -2.43, CAB_FLOOR - 0.06), (2.22, 1.62, 0.12), 'Interior_Plastic', role='Interior')
rbox('Tunnel', (0, -2.40, CAB_FLOOR + 0.13), (0.56, 1.10, 0.26), 'Interior_Plastic', role='Interior', bevel=0.06, seg=3)
rbox('Dash', (0, -3.06, 1.95), (2.20, 0.34, 0.32), 'Interior_Plastic', role='Interior', bevel=0.05, seg=3)
rbox('DashTop', (0, -3.02, 2.12), (2.16, 0.36, 0.04), 'Plastic_Textured', role='Interior', bevel=0.015)
rbox('Binnacle', (-0.60, -2.92, 2.16), (0.50, 0.16, 0.13), 'Plastic_Textured', role='Interior', bevel=0.04, seg=3)
for dx in (-0.12, 0.12):
    cyl('Gauge', (-0.60 + dx, -2.838, 2.14), 0.055, 0.006, 'Cavity_Black', role='Interior', axis='Y', seg=24)
    cyl('GaugeRing', (-0.60 + dx, -2.842, 2.14), 0.062, 0.006, 'Metal_Chrome', role='Interior', axis='Y', seg=24)
rbox('CentreStack', (0.0, -2.92, 1.88), (0.36, 0.10, 0.30), 'Plastic_Textured', role='Interior', bevel=0.02)
rbox('Radio', (0.0, -2.866, 1.95), (0.20, 0.004, 0.06), 'Cavity_Black', role='Interior')
for sx in (-1, 1):
    rbox('Vent', (sx * 0.30, -2.885, 2.03), (0.14, 0.01, 0.06), 'Cavity_Black', role='Interior', bevel=0.005)
    rbox('Visor', (sx * 0.55, -3.02, 2.80), (0.60, 0.20, 0.02), 'Seat_Fabric', role='Interior', bevel=0.008, rot=(math.radians(-15), 0, 0))
# Steering column and a flat-raked truck wheel.
SW_C = Vector((-0.60, -2.80, 2.06))
SW_T = math.radians(-40)
tube('Column', [(-0.60, -3.05, 1.84), (-0.60, -2.86, 2.02)], 0.035, 'Plastic_Textured', role='Interior')
_sw = bpy.data.meshes.new('SteeringWheel')
_bm = bmesh.new()
for i in range(48):
    a = 2 * math.pi * i / 48
    for j in range(8):
        b = 2 * math.pi * j / 8
        R = 0.225 + 0.017 * math.cos(b)
        _bm.verts.new((R * math.cos(a), R * math.sin(a), 0.017 * math.sin(b)))
_bm.verts.ensure_lookup_table()
for i in range(48):
    for j in range(8):
        a, b = i * 8 + j, i * 8 + (j + 1) % 8
        c, d = ((i + 1) % 48) * 8 + (j + 1) % 8, ((i + 1) % 48) * 8 + j
        _bm.faces.new((_bm.verts[a], _bm.verts[b], _bm.verts[c], _bm.verts[d]))
bmesh.ops.recalc_face_normals(_bm, faces=_bm.faces[:])
bmesh.ops.transform(_bm, matrix=Matrix.Translation(SW_C) @ Euler((SW_T, 0, 0)).to_matrix().to_4x4(), verts=_bm.verts)
finish(from_bm('SteeringWheel', _bm), 'Plastic_Textured', role='Interior', sharp=70)
_rot = Euler((SW_T, 0, 0)).to_matrix()
for a in (90, 210, 330):
    d = _rot @ Vector((math.cos(math.radians(a)), math.sin(math.radians(a)), 0))
    tube('Spoke', [tuple(SW_C), tuple(SW_C + d * 0.215)], 0.014, 'Plastic_Textured', role='Interior')
cyl('Hub', tuple(SW_C), 0.07, 0.05, 'Plastic_Textured', role='Interior', axis=tuple(_rot @ Vector((0, 0, 1))), seg=24, bevel=0.012)
for k, dx in enumerate((-0.14, -0.02, 0.10)):
    rbox('Pedal', (-0.60 + dx, -3.02, CAB_FLOOR + 0.16), (0.07 if k else 0.12, 0.02, 0.10), 'Chassis_Black', role='Interior', bevel=0.005,
         rot=(math.radians(25), 0, 0))
tube('Shifter', [(0.0, -2.60, CAB_FLOOR + 0.26), (0.0, -2.66, CAB_FLOOR + 0.44)], 0.012, 'Metal_Chrome', role='Interior')
cyl('ShiftKnob', (0.0, -2.665, CAB_FLOOR + 0.465), 0.03, 0.05, 'Plastic_Textured', role='Interior', axis='Z', seg=16, bevel=0.012)

SEATS = [('driver', 'door_fl', -0.60, -2.30, 1.80, -2.52), ('front-passenger', 'door_fr', 0.60, -2.30, 1.80, -2.52)]
for sid, door, sx_, sy, sz, ey in SEATS:
    rbox('SeatBase', (sx_, -2.36, CAB_FLOOR + 0.15), (0.40, 0.40, 0.30), 'Chassis_Black', role='Interior', bevel=0.02)
    rbox('SeatCushion', (sx_, -2.38, 1.70), (0.52, 0.52, 0.13), 'Seat_Fabric', role='Interior', bevel=0.05, seg=3)
    rbox('SeatBack', (sx_, -2.10, 2.06), (0.52, 0.13, 0.64), 'Seat_Fabric', role='Interior', bevel=0.05, seg=3,
         rot=(math.radians(-12), 0, 0))
    rbox('Headrest', (sx_, -2.03, 2.48), (0.30, 0.10, 0.17), 'Seat_Fabric', role='Interior', bevel=0.04, seg=3,
         rot=(math.radians(-12), 0, 0))
    bx = math.copysign(1.05, sx_)
    ribbon('Belt', [(bx, -1.75, 2.55), (sx_ + math.copysign(0.18, sx_), -2.05, 2.30), (sx_ - math.copysign(0.22, sx_), -2.25, 1.80)],
           0.045, 'Chassis_Black', role='Interior', thick=0.003, up=(1, 0, 0))
# Fold-down middle jump seat (no runtime seat: the cab is a two-seater for gameplay).
rbox('JumpSeat', (0, -1.78, 2.00), (0.40, 0.06, 0.46), 'Seat_Fabric', role='Interior', bevel=0.03)
rbox('RearWallTrim', (0, CAB_Y1 - WALL - 0.008, 2.05), (2.20, 0.012, 1.25), 'Interior_Plastic', role='Interior')
rbox('Headliner', (0, -2.40, CAB_Z1 - WALL - 0.01), (2.20, 1.50, 0.015), 'Seat_Fabric', role='Interior')
for sx, lab in ((-1, 'FL'), (1, 'FR')):
    rbox('DoorCard_' + lab, (sx * (CAB_W - WALL - 0.016), -2.52, 1.60), (0.022, 1.00, 0.66), 'Interior_Plastic', 'Door_' + lab,
         'Interior', 0.01)
    rbox('Armrest_' + lab, (sx * (CAB_W - WALL - 0.05), -2.45, 1.80), (0.06, 0.40, 0.05), 'Seat_Fabric', 'Door_' + lab, 'Interior', 0.015)
    rbox('DoorPocket_' + lab, (sx * (CAB_W - WALL - 0.045), -2.55, 1.42), (0.05, 0.70, 0.14), 'Plastic_Textured', 'Door_' + lab,
         'Interior', 0.01)
log('body and interior done', len(PART_LIST), 'pieces')


# ----------------------------------------------------------------------------------------
# Wheels: 19.5" ten-hole steel disc wheels, 245/70 R19.5 rib tyres, drums; rear duals
# ----------------------------------------------------------------------------------------
def lathe(name, prof, segs, closed=False):
    """Revolve (x, r) profile around the X axis. closed=True: profile is a closed loop (manifold solid)."""
    prof = [tuple(p) for p in prof]
    np_ = len(prof)
    bm = bmesh.new()
    rings = [[bm.verts.new((x, r * math.cos(2 * math.pi * s / segs), r * math.sin(2 * math.pi * s / segs))) for x, r in prof]
             for s in range(segs)]
    for s in range(segs):
        a, b = rings[s], rings[(s + 1) % segs]
        for i in range(np_ if closed else np_ - 1):
            j = (i + 1) % np_
            bm.faces.new((a[i], a[j], b[j], b[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    o = from_bm(name, bm)
    return o


def tire_profile():
    """Half-section from the inner bead over the ribbed tread to the outer bead, x outward positive."""
    half = TIRE_W / 2
    tread = []
    edges = [-0.104]
    for g in (-0.060, -0.020, 0.020, 0.060):
        edges += [g - 0.0055, g + 0.0055]
    edges += [0.104]
    for i, x in enumerate(edges):
        if 0 < i < len(edges) - 1:
            groove_side = i % 2  # 1: entering groove, 0: leaving groove
            if groove_side:
                tread += [(x, WHEEL_R), (x + 0.001, WHEEL_R - 0.013)]
            else:
                tread += [(x - 0.001, WHEEL_R - 0.013), (x, WHEEL_R)]
        else:
            tread.append((x, WHEEL_R - 0.002))
    shoulder_in = [(-half + 0.002, 0.392), (-half + 0.010, 0.408)]
    shoulder_out = [(half - 0.010, 0.408), (half - 0.002, 0.392)]
    wall_in = [(-0.100, BEAD_R + 0.002), (-0.108, 0.272), (-half, 0.320), (-half + 0.001, 0.365)]
    wall_out = [(half - 0.001, 0.365), (half, 0.320), (0.108, 0.272), (0.100, BEAD_R + 0.002)]
    return wall_in + shoulder_in + tread + shoulder_out + wall_out


def rim_profile():
    """Closed rim section (x, r) with the drop centre; flange to flange."""
    o = [(-0.095, 0.266), (-0.090, 0.250), (-0.082, 0.2465), (-0.040, 0.2440), (-0.030, 0.212), (0.040, 0.212),
         (0.050, 0.2440), (0.082, 0.2465), (0.090, 0.250), (0.095, 0.266)]
    t = 0.007
    inner = [(x, r - t) for x, r in reversed(o)]
    inner[0] = (0.088, 0.262)
    inner[-1] = (-0.088, 0.262)
    return o + inner


def disc_profile(xd):
    """Closed dished disc section at axial position xd (hub face), from the rim well to the centre bore."""
    return [(xd - 0.006, 0.209), (xd + 0.006, 0.209), (xd + 0.030, 0.175), (xd + 0.036, 0.120), (xd + 0.036, 0.082),
            (xd + 0.024, 0.082), (xd + 0.024, 0.118), (xd + 0.018, 0.172)]


SEG_T = 48 if QUICK else 72
TIRE_PROTO = lathe('tire_proto', tire_profile(), SEG_T)
RIM_PROTO = lathe('rim_proto', rim_profile(), SEG_T, closed=True)
DISC_PROTO = lathe('disc_proto', disc_profile(-0.06), 40, closed=True)
for k in range(10):
    a = 2 * math.pi * (k + 0.5) / 10
    hole = cyl('hand_hole', (0, 0.150 * math.cos(a), 0.150 * math.sin(a)), 0.028, 0.3, 'Wheel_Steel', None, seg=16)
    boolean(DISC_PROTO, hole)
    drop(hole)
for o, m in ((TIRE_PROTO, 'Rubber_Tire'), (RIM_PROTO, 'Wheel_Steel'), (DISC_PROTO, 'Wheel_Steel')):
    finish(o, m, None, sharp=40)


def wheel_set(prefix, c, sgn, flip):
    """One rim/tyre/disc/hub at world centre c. flip=True: disc toward -outboard (inner dual)."""
    parts = []
    dirx = sgn * (-1 if flip else 1)
    for proto, nm in ((TIRE_PROTO, 'tire'), (RIM_PROTO, 'rim'), (DISC_PROTO, 'disc')):
        o = duplicate(proto, prefix + nm)
        if dirx < 0:
            bm = bmesh.new()
            bm.from_mesh(o.data)
            bmesh.ops.scale(bm, vec=(-1, 1, 1), verts=bm.verts)
            bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
            bm.to_mesh(o.data)
            bm.free()
        o.data.transform(Matrix.Translation(c))
        parts.append(o)
    return parts


WHEEL_NODES, STEER_NODES = {}, {}
for _side, _sgn in (('L', -1), ('R', 1)):
    for _ax, _fr in ((AXLE_F, 'F'), (AXLE_R, 'R')):
        lab = _fr + _side
        cx = _sgn * (TRACK_F / 2 if _fr == 'F' else DUAL_C)
        c = Vector((cx, _ax, AXLE_Z))
        st = empty('Steer_' + lab, c, ROOTOBJ, 0.2)
        wh = empty('Wheel_' + lab, (0, 0, 0), st, 0.25)
        STEER_NODES[lab], WHEEL_NODES[lab] = st, wh
        if _fr == 'F':
            # Steer wheel: disc set inboard so the hub stands proud, as on a real truck front axle.
            sets = [wheel_set('w_', c, _sgn, True)]
            hub_x = cx + _sgn * 0.005
        else:
            sets = [wheel_set('wo_', c + Vector((_sgn * DUAL_HALF, 0, 0)), _sgn, True),
                    wheel_set('wi_', c - Vector((_sgn * DUAL_HALF, 0, 0)), _sgn, False)]
            hub_x = cx + _sgn * (DUAL_HALF - 0.02)
        tires = [s[0] for s in sets]
        for o in tires:
            set_mats(o, ['Rubber_Tire'])
        if len(tires) > 1:
            with bpy.context.temp_override(active_object=tires[0], selected_editable_objects=tires, selected_objects=tires):
                bpy.ops.object.join()
        tire = tires[0]
        tire.name = 'Tire_' + lab
        tire['keep'] = True
        PART_LIST.append((tire, 'Wheel_' + lab, 'Tire'))
        for s in sets:
            for o in s[1:]:
                PART_LIST.append((o, 'Wheel_' + lab, 'Assembly'))
        # Hub, ten nuts on a 285 mm circle, hub cap; brake drum behind (rotates with the wheel).
        # Outer disc face sits 0.024..0.066 m outboard of the outer wheel centre.
        face = (cx if _fr == 'F' else cx + _sgn * DUAL_HALF) + _sgn * 0.060
        cyl('Hub_' + lab, (face, c.y, c.z), 0.08, 0.07, 'Bumper_Steel', 'Wheel_' + lab, 'Assembly', seg=24, bevel=0.01)
        cyl('HubCap_' + lab, (face + _sgn * 0.045, c.y, c.z), 0.055, 0.035, 'Metal_Chrome', 'Wheel_' + lab, 'Assembly', seg=24,
            bevel=0.012)
        for k in range(10):
            a = 2 * math.pi * (k + 0.5) / 10
            cyl('Nut_' + lab, (face + _sgn * 0.012, c.y + 0.106 * math.cos(a), c.z + 0.106 * math.sin(a)), 0.014, 0.03,
                'Metal_Chrome', 'Wheel_' + lab, 'Assembly', seg=6)
        dx = cx - _sgn * (0.11 if _fr == 'F' else 0.0)
        cyl('Drum_' + lab, (dx, c.y, c.z), 0.20, 0.14 if _fr == 'F' else 0.26, 'Bumper_Steel', 'Wheel_' + lab, 'Assembly', seg=32,
            bevel=0.01)
        # Axle housing half / steering knuckle (fixed to the steer carrier, does not spin).
        if _fr == 'R':
            cyl('AxleTube_' + lab, (_sgn * 0.40, c.y, c.z), 0.07, 0.62, 'Chassis_Black', 'Steer_' + lab, 'Assembly', seg=16)
        else:
            rbox('Knuckle_' + lab, (cx - _sgn * 0.17, c.y, c.z), (0.10, 0.12, 0.22), 'Chassis_Black', 'Steer_' + lab, 'Assembly', 0.02)
rbox('Differential', (0, AXLE_R, AXLE_Z), (0.34, 0.36, 0.34), 'Chassis_Black', bevel=0.08, seg=3)
drop(TIRE_PROTO, RIM_PROTO, DISC_PROTO)
log('wheels done')

# ----------------------------------------------------------------------------------------
# Runtime nodes: seats (H-points), cargo marker/volume, lamp nodes, glass, hierarchy.
# ----------------------------------------------------------------------------------------
SEAT_NODES = [empty('Seat_' + sid, (x, y, z), BODY, 0.08) for sid, _, x, y, z, _ in SEATS]
CARGO_NODE = empty('Cargo', (0, (CARGO_LO[1] + CARGO_HI[1]) / 2, CARGO_LO[2]), BODY, 0.2)
_cv = bpy.data.meshes.new('CargoVolume')
_cv.from_pydata([(CARGO_LO[0] if i & 1 == 0 else CARGO_HI[0], CARGO_LO[1] if i & 2 == 0 else CARGO_HI[1],
                  CARGO_LO[2] if i & 4 == 0 else CARGO_HI[2]) for i in range(8)], [],
                [(0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5)])
_cv = link(bpy.data.objects.new('CargoVolume', _cv))
set_mats(_cv, ['__cargo_volume'])
_cv.hide_render = True
_cv['runtime'] = 'hidden usable cargo volume'
NODE = {o.name: o for o in [ROOTOBJ, *PIVOT.values(), *STEER_NODES.values(), *WHEEL_NODES.values()]}


def parent_keep(o, p):
    mw = o.matrix_world.copy()
    o.parent = p
    o.matrix_parent_inverse.identity()
    o.matrix_world = mw


def join(objs, name):
    objs = [o for o in objs if o]
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=objs[0], selected_editable_objects=objs, selected_objects=objs):
            bpy.ops.object.join()
    objs[0].name = name
    objs[0].data.name = name
    return objs[0]


def centre_origin(o):
    """Move a mesh object's origin to its bbox centre (debris and damage pivots use it)."""
    V = mesh_verts(o)
    c = (V.min(0) + V.max(0)) / 2
    o.data.transform(Matrix.Translation(-Vector(c)))
    o.matrix_world = o.matrix_world @ Matrix.Translation(Vector(c))
    return o


def assemble():
    bpy.context.view_layer.update()
    groups = {}
    for o, par, role in PART_LIST:
        if o.name not in bpy.data.objects:
            continue
        if o.get('keep'):
            parent_keep(o, NODE[par])
            continue
        groups.setdefault((par, role), []).append(o)
    merged = {}
    for (par, role), objs in groups.items():
        name = {('Body', 'Exterior'): 'Body_Exterior', ('Body', 'Interior'): 'Body_Interior', ('Body', 'Cargo'): 'Body_Cargo',
                ('Body', 'Bay'): 'Body_ServiceBay'}.get((par, role), '%s_%s' % (par, role))
        o = join(objs, name)
        parent_keep(o, NODE[par])
        merged[(par, role)] = o
    for o, par in GLASS:
        centre_origin(o)
        parent_keep(o, NODE[par])
    for node, objs in LAMPS.items():
        lamp = join(objs, node)
        centre_origin(lamp)
        parent_keep(lamp, BODY)
    parent_keep(_cv, BODY)
    return merged


def animate_parts():
    for pid, (node, kind, side, axis, ang, secs, lock) in PART_DEFS.items():
        o = PIVOT[node]
        comp = {'X': 0, 'Y': 1, 'Z': 2}[axis]
        o.rotation_mode = 'XYZ'
        o.rotation_euler[comp] = 0.0
        o.keyframe_insert(data_path='rotation_euler', index=comp, frame=1)
        # glTF axis for Blender Y is -Z, so the Blender angle for a 'Y' hinge flips sign.
        o.rotation_euler[comp] = -ang if axis == 'Y' else ang
        o.keyframe_insert(data_path='rotation_euler', index=comp, frame=31)
        o.animation_data.action.name = 'Open_' + node
        o.rotation_euler[comp] = 0.0
        o['vehicle_part'] = pid
    bpy.context.scene.frame_start, bpy.context.scene.frame_end = 1, 31
    bpy.context.scene.frame_set(1)


def gl(v):
    """Blender (x, y, z) -> glTF (x, z, -y), rounded."""
    return [round(float(v[0]), 4), round(float(v[2]), 4), round(float(-v[1]), 4)]


GL_AXIS = {'X': [1, 0, 0], 'Z': [0, 1, 0], 'Y': [0, 0, -1]}
# Medium-duty 7.5 t GVW: 6.0 t kerb, 1.5 t payload, cab-over diesel (~130 kW / 640 Nm), RWD, six-speed whose
# direct top gear runs out of revs near 95 km/h (speed-limited class).
# centerM: kerb centre of gravity 1.20 m high and 0.21 m ahead of mid-wheelbase (cab-over engine) gives a
# static stability factor T/2h ~ 0.81. Tyre grip 0.78 sits just under it: steady cornering slides, but an abrupt
# full-lock turn above ~65 km/h or a hard swerve at 90 km/h overshoots in roll and tips the truck over.
DYNAMICS = {
    'massKg': 6000, 'wheelbaseM': WHEELBASE, 'trackM': TRACK, 'radiusM': WHEEL_R,
    'centerM': [0, 1.20, 0.21], 'chassisSizeM': [2.44, 2.95, 7.58], 'chassisOffsetM': [0, 1.925, -0.31],
    'chassisClearance': 0.2, 'chassisBelly': 0.2, 'chassisBellyLength': 1.75,
    'restM': 0.30, 'compressionM': 0.20, 'droopM': 0.12,
    'springNPerM': 150000, 'damperNsPerM': 9000, 'antiRollNPerM': 45000,
    'grip': 0.78, 'longitudinalStiffnessN': 200000, 'corneringStiffnessN': 120000,
    'wheelInertia': 12.0, 'brakeN': 11500, 'handbrakeN': 14000, 'rollingN': 130,
    'handbrakeGrip': 0.56, 'maxSteerRad': 0.66, 'drag': 3.4, 'downforce': 0,
    'finalDrive': 4.1, 'reverseRatio': 5.5, 'efficiency': 0.86, 'reverseLimitMps': 5.0,
    'ratios': [6.2, 3.9, 2.5, 1.7, 1.25, 1.0],
    'torqueCurve': [[650, 330], [1200, 640], [1900, 640], [2400, 520], [2600, 0]],
    'idleRpm': 650, 'launchRpm': 1100, 'shiftUpRpm': 2250, 'shiftDownRpm': 1150,
    'rearDrive': 1, 'crushThresholdMps': 5, 'crushStrength': 3.5,
}


def write_sidecars(counts):
    bpy.context.view_layer.update()
    parts = {}
    for pid, (node, kind, side, axis, ang, secs, lock) in PART_DEFS.items():
        parts[pid] = {'node': node, 'kind': kind, 'side': side, 'pivot': gl(PIVOT[node].matrix_world.translation),
                      'axis': GL_AXIS[axis], 'openAngleRad': ang, 'openSeconds': secs, 'lockable': lock}
    size = [CARGO_HI[0] - CARGO_LO[0], CARGO_HI[2] - CARGO_LO[2], CARGO_HI[1] - CARGO_LO[1]]
    centre = [(a + b) / 2 for a, b in zip(CARGO_LO, CARGO_HI)]
    cargo = {'node': 'Cargo', 'part': 'tailgate', 'sizeM': [round(v, 3) for v in size], 'offsetM': gl(centre),
             'capacityL': int(round(size[0] * size[1] * size[2] * 1000)), 'accessFraction': 0.6,
             'maxItemM': [round(2 * DOOR_X, 3), round(DOOR_Z1 - FLOOR_Z, 3), round(size[2], 3)]}
    data = {'asset': ASSET, 'schema': 2, 'dimensionsM': DIMENSIONS, 'forward': [0, 0, 1], 'up': [0, 1, 0],
            'wheelRadiusM': WHEEL_R, 'wheelbaseM': WHEELBASE, 'parts': parts, 'cargo': cargo,
            'fuel': {'capacityL': 150, 'amountL': 90, 'kind': 'diesel'}, 'battery': {'capacityWh': 1680, 'voltage': 12.6},
            'dynamics': DYNAMICS,
            'vehicleClass': 'truck',
            'axles': [{'id': 'front', 'zM': -AXLE_F, 'wheels': ['FL', 'FR'], 'steer': True, 'driven': False, 'trackM': TRACK_F,
                       'tires': 1},
                      {'id': 'rear', 'zM': -AXLE_R, 'wheels': ['RL', 'RR'], 'steer': False, 'driven': True,
                       'trackM': 2 * DUAL_C, 'tires': 2, 'dualSpacingM': 2 * DUAL_HALF}],
            'payloadKg': 1500,
            'source': 'src/vehicles/%s.blend' % ASSET, 'model': 'export/vehicles/%s.glb' % ASSET,
            'lods': ['export/vehicles/%s.glb' % ASSET, 'export/vehicles/%s_lod1.glb' % ASSET, 'export/vehicles/%s_lod2.glb' % ASSET],
            'lodStats': counts,
            'materialNotes': 'Cab and fairing use the single tintable Paint; the box uses Box_Skin. Lamp functions use separate '
                             'emissive materials at strength 0. Glass uses KHR transmission. CargoVolume uses __cargo_volume and is hidden.',
            'license': 'MIT - original geometry and materials generated by scripts/car_tolvan_box.py'}
    with open(os.path.join(EXPORT, ASSET + '.vehicle.json'), 'w') as f:
        json.dump(data, f, indent=2)
    seats = []
    for (sid, door, x, y, z, ey), node in zip(SEATS, SEAT_NODES):
        sx = -1 if x < 0 else 1
        seats.append({'id': sid, 'door': door, 'position': gl(node.matrix_world.translation), 'quaternion': [0, 0, 0, 1],
                      'entry': gl((sx * 1.55, ey, 0)), 'exit': gl((sx * 1.90, ey, 0))})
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
    for o in runtime_objects():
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
# LOD helpers
# ----------------------------------------------------------------------------------------
LOD1_MAP = {'Cavity_Black': 'Plastic_Textured', 'Interior_Plastic': 'Plastic_Textured', 'Seat_Fabric': 'Plastic_Textured',
            'Cargo_Floor': 'Plastic_Textured', 'Cargo_Liner': 'Box_Skin', 'Metal_Chrome': 'Metal_Alu',
            'Lens_Clear': 'Glass_Tinted', 'Lens_Red': 'Lamp_LED_Tail', 'Lamp_LED_Brake': 'Lamp_LED_Tail',
            'Lamp_LED_Reverse': 'Lamp_LED_Head', 'Wheel_Steel': 'Metal_Alu'}
LOD2_KEEP = {'Paint': 'Paint', 'Lamp_LED_Head': 'Lamp_LED_Head', 'Lamp_LED_Reverse': 'Lamp_LED_Head',
             'Lamp_LED_Tail': 'Lamp_LED_Tail', 'Lamp_LED_Brake': 'Lamp_LED_Tail', 'Lamp_LED_Indicator': 'Lamp_LED_Tail'}
ATLAS_COLORS = {'Box_Skin': (0.60, 0.61, 0.60), 'Plastic_Textured': (0.022, 0.023, 0.024), 'Chassis_Black': (0.016, 0.016, 0.017),
                'Rubber_Tire': (0.018, 0.018, 0.019), 'Metal_Alu': (0.45, 0.46, 0.47), 'Glass_Tinted': (0.012, 0.015, 0.017),
                'Bumper_Steel': (0.07, 0.072, 0.075), 'Lens_Clear': (0.70, 0.72, 0.75), 'Lens_Red': (0.45, 0.02, 0.02)}


def remap_materials(o, mapping):
    me = o.data
    for i, m in enumerate(me.materials):
        if m and m.name in mapping:
            me.materials[i] = MATS[mapping[m.name]]
    set_mats(o, list(dict.fromkeys(m.name for m in me.materials if m)))


def lod_weight(o):
    n = o.name
    if n.startswith('Tire_'):
        return 0.9
    if n.endswith(('_Interior', '_Cargo', '_Trim', '_ServiceBay')):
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
    keep = np.array([n in LOD2_KEEP for n in names] or [False])
    old = uvl.data
    if len(uv):
        cur = np.empty(len(old) * 2, F32)
        old.foreach_get('uv', cur)
        cur = cur.reshape(-1, 2)
        sel = ~keep[np.repeat(mi, lt)]
        cur[sel] = uv[sel]
        old.foreach_set('uv', cur.ravel())
    for i, n in enumerate(names):
        me.materials[i] = MATS[LOD2_KEEP.get(n, 'LOD_Atlas')]
    set_mats(o, list(dict.fromkeys(m.name for m in me.materials)))


# ----------------------------------------------------------------------------------------
# QA renders (Cycles) of the assembled LOD0.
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
    scene.cycles.samples = 48 if QUICK else 160
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 10
    scene.cycles.transmission_bounces = 10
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
    bg.inputs['Strength'].default_value = 0.6
    fm = bpy.data.materials.new('Studio_Floor')
    fm.use_nodes = True
    p = fm.node_tree.nodes['Principled BSDF']
    p.inputs['Base Color'].default_value = (0.11, 0.11, 0.115, 1)
    p.inputs['Roughness'].default_value = 0.42
    me = bpy.data.meshes.new('Studio_Floor')
    me.from_pydata([(-60, -60, 0), (60, -60, 0), (60, 60, 0), (-60, 60, 0)], [], [(0, 1, 2, 3)])
    me.materials.append(fm)
    floor = bpy.data.objects.new('Studio_Floor', me)
    studio.objects.link(floor)

    def light(name, loc, energy, sx, sy, color=(1, 1, 1), target=(0, 0, 1.0)):
        d = bpy.data.lights.new(name, 'AREA')
        d.energy, d.shape, d.size, d.size_y, d.color = energy, 'RECTANGLE', sx, sy, color
        o = bpy.data.objects.new(name, d)
        studio.objects.link(o)
        o.location = loc
        o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
        return o
    light('Key_Overhead', (0, 0.4, 8.5), 2600, 4.0, 11.0, (1, 0.98, 0.95), (0, 0.4, 0))
    light('Strip_Left', (-7.0, -1.0, 3.2), 1500, 1.0, 9.0, (0.92, 0.96, 1.0))
    light('Strip_Right', (7.0, 1.0, 3.2), 1500, 1.0, 9.0, (1.0, 0.95, 0.9))
    light('Rim_Back', (0, 11.0, 4.0), 1300, 7.0, 2.0, (0.9, 0.95, 1.0))
    light('Fill_Front', (-1.5, -11, 2.6), 800, 6.0, 2.5)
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


def pose(open_nodes, frame=31):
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
    studio, cam = setup_studio()
    out = lambda n: os.path.join(RENDERS, '%s_%s.png' % (ASSET, n))
    want = lambda n: not ONLY or n in ONLY.split(',')
    if want('closed'):
        s = pose(set())
        shoot(cam, out('closed'), (-8.2, -10.6, 2.6), (0.2, -0.3, 1.55), 50)
        unpose(s)
    if want('rear'):
        s = pose(set())
        shoot(cam, out('rear'), (6.8, 12.0, 2.9), (0, 0.8, 1.6), 50)
        unpose(s)
    if want('side'):
        s = pose(set())
        shoot(cam, out('side'), (15.5, 0.3, 1.7), (0, 0.3, 1.55), 50)
        unpose(s)
    if want('front'):
        s = pose(set())
        shoot(cam, out('front'), (-1.6, -12.5, 1.9), (0, -1, 1.45), 50)
        unpose(s)
    if want('cargo'):
        s = pose({'RollDoor'})
        shoot(cam, out('cargo'), (1.2, 9.6, 2.4), (0, 2.5, 1.9), 36, 31)
        unpose(s)
    if want('interior'):
        s = pose({'Door_FL'})
        shoot(cam, out('interior'), (-2.3, -2.2, 2.25), (-0.1, -2.75, 1.95), 22, 31)
        unpose(s)
    if want('service'):
        s = pose({'Hood', 'FuelCap'})
        shoot(cam, out('service'), (-2.4, -6.2, 2.4), (0, -3.2, 1.45), 40, 31)
        unpose(s)
    if want('wheel'):
        shoot(cam, out('wheel'), (3.6, 3.6, 0.9), (1.0, 2.1, 0.45), 45, 1)
    for o in list(studio.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.collections.remove(studio)


# ----------------------------------------------------------------------------------------
# Assemble, save source, export LOD0/1/2 and sidecars, render QA stills.
# ----------------------------------------------------------------------------------------
MERGED = assemble()
animate_parts()
bpy.context.view_layer.update()
_bb = np.array([list(o.matrix_world @ Vector(c)) for o in runtime_objects() if o.type == 'MESH' and o.name != 'CargoVolume'
                for c in o.bound_box])
DIMENSIONS = [round(abs(v), 3) for v in gl(_bb.max(0) - _bb.min(0))]
log('dimensions (glTF w,h,l)', DIMENSIONS, 'extent y', round(_bb[:, 1].min(), 3), round(_bb[:, 1].max(), 3))
bpy.ops.file.pack_all()
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(SOURCE, ASSET + '.blend'), compress=True)
COUNTS = {'lod0': export_glb(os.path.join(EXPORT, ASSET + '.glb'))}
for o in runtime_objects():
    if o.type == 'MESH':
        log('  lod0 %-28s %7d' % (o.name, tri_count(o)))
if not NO_RENDER:
    qa_renders()

# LOD1: nearby traffic. <= 12 materials, no cargo volume, everything decimated.
bpy.data.objects.remove(bpy.data.objects['CargoVolume'], do_unlink=True)
for o in runtime_objects():
    if o.type == 'MESH':
        remap_materials(o, LOD1_MAP)
decimate_to(runtime_objects(), 52000)
COUNTS['lod1'] = export_glb(os.path.join(EXPORT, ASSET + '_lod1.glb'))

# LOD2: far traffic. Interior/bay/cargo removed, 4 materials (Paint, head, tail, palette atlas).
for o in list(runtime_objects()):
    if o.type == 'MESH' and o.name.endswith(('_Interior', '_Cargo', '_Trim', '_ServiceBay')):
        bpy.data.objects.remove(o, do_unlink=True)
_cells = make_atlas()
for o in runtime_objects():
    if o.type == 'MESH':
        apply_atlas(o, _cells)
for _t in (9000, 8200, 7400, 6600):
    decimate_to(runtime_objects(), _t, 40.0)
    if stats()[0] <= 9600:
        break
COUNTS['lod2'] = export_glb(os.path.join(EXPORT, ASSET + '_lod2.glb'))
write_sidecars(COUNTS)
log('TOLVAN_BUILD_COMPLETE', json.dumps({k: (v['triangles'], v['materials']) for k, v in COUNTS.items()}))
