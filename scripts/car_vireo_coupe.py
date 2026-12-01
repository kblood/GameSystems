"""Build the original Vireo 2+2 sports coupe in Blender; no external assets required.

Run: C:\\Tools\\Blender\\blender.exe --factory-startup -b --python scripts/car_vireo_coupe.py -- [options]
  --no-render     skip Cycles QA renders
  --quick         low-sample renders
  --views a,b     render only these views (closed,rear,side,open,interior,trunk,bay)
  --lods 0,1,2    export only these LOD tiers (vehicle.json keeps the other tiers' stats)
  --stage body    stop after the body/greenhouse/wheels for proportion checks
  --scratch DIR   work dir for temp images (default C:/Tools/BlenderWorkTemp/vireo_coupe)
Source: src/vehicles/vireo_coupe.blend. Runtime: export/vehicles/vireo_coupe{,_lod1,_lod2}.glb.
Meters; Blender +Z up / -Y forward; glTF +Y up / +Z forward. Spec: docs/vehicle_model_spec.md.
"""
import bpy
import bmesh
import math
import json
import os
import sys
import struct
from mathutils import Vector, Matrix

ARGS = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []


def arg(name, default=None):
    return ARGS[ARGS.index(name) + 1] if name in ARGS else default


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, 'src', 'vehicles')
EXPORT = os.path.join(ROOT, 'export', 'vehicles')
RENDERS = os.path.join(ROOT, 'tests', 'out', 'vehicle')
SCRATCH = arg('--scratch', 'C:/Tools/BlenderWorkTemp/vireo_coupe')
ASSET = 'vireo_coupe'
STAGE = arg('--stage', 'all')
QUICK = '--quick' in ARGS
for directory in (SOURCE, EXPORT, RENDERS, SCRATCH):
    os.makedirs(directory, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene

# ---------------------------------------------------------------- dimensions
WB = 2.70            # wheelbase
YF, YR = -WB / 2, WB / 2   # front / rear axle (Blender y, -y forward)
TRACK_F, TRACK_R = 1.600, 1.620
R_WHEEL = 0.330      # 255/35 R19 overall radius
RIM_R = 0.2413       # 19 in / 2
ZW = R_WHEEL         # wheel centre height (closed pose, static)
ARCH_R = 0.362
TIRE_W_F, TIRE_W_R = 0.245, 0.270

# ---------------------------------------------------------------- materials
MATS = {}


def principled(m):
    return m.node_tree.nodes.get('Principled BSDF')


def material(name, color, rough=.4, metal=0., transmission=0., coat=0., coat_rough=.05,
             emission=None, ior=1.5, alpha=1., specular=.5):
    m = bpy.data.materials.new(name)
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
        p.inputs['Emission Strength'].default_value = 0.0
    if alpha < 1:
        p.inputs['Alpha'].default_value = alpha
    m.diffuse_color = (*color, 1)
    MATS[name] = m
    return m


PAINT = material('Paint', (.40, .028, .024), .34, .55, coat=1, coat_rough=.025)
GLASS = material('Glass_Tinted', (.36, .40, .42), .02, 0, transmission=1, ior=1.52)
LENS = material('Lamp_Lens_Clear', (.95, .97, 1.0), .01, 0, transmission=1, ior=1.49)
LENS_RED = material('Lamp_Lens_Red', (.55, .02, .02), .03, 0, transmission=1, ior=1.49)
TRIM = material('Trim_SatinBlack', (.016, .017, .019), .48, 0, specular=.35)
GLOSSBLK = material('Trim_GlossBlack', (.008, .008, .009), .08, 0, coat=1, coat_rough=.02)
CHROME = material('Metal_Bright', (.92, .93, .94), .06, 1)
ALLOY = material('Metal_WheelAlloy', (.20, .21, .22), .30, 1, coat=.6, coat_rough=.08)
RUBBER = material('Rubber_Tire', (.018, .018, .019), .78, 0)
ROTOR = material('Metal_BrakeRotor', (.34, .34, .35), .38, 1)
CALIPER = material('Paint_Caliper', (.85, .45, .02), .3, .1, coat=.8)
LEATHER = material('Leather_Seat', (.15, .062, .030), .52, 0, specular=.35)
INTERIOR = material('Interior_SoftTouch', (.030, .029, .030), .78, 0, specular=.22)
CARPET = material('Carpet_Charcoal', (.038, .038, .041), .95, 0, specular=.2)
SCREEN = material('Display_Screen', (.0, .0, .0), .12, 0, emission=(1, 1, 1))
CAST = material('Metal_CastAluminium', (.42, .43, .44), .45, 1)
CAVITY = material('Cavity_Black', (.004, .004, .005), .9, 0, specular=.2)
L_HEAD = material('Lamp_LED_Head', (.9, .93, 1.0), .2, 0, emission=(.92, .95, 1.0))
L_TAIL = material('Lamp_LED_Tail', (.5, .01, .01), .25, 0, emission=(1.0, .02, .01))
L_BRAKE = material('Lamp_LED_Brake', (.45, .01, .01), .25, 0, emission=(1.0, .0, .0))
L_REV = material('Lamp_LED_Reverse', (.85, .86, .88), .2, 0, emission=(1.0, 1.0, 1.0))
L_IND = material('Lamp_LED_Indicator', (.8, .35, .02), .25, 0, emission=(1.0, .42, .0))
CARGO_MAT = material('__cargo_volume', (1, 0, 1), 1, 0, alpha=.2)
LAMP_MATS = (L_HEAD, L_TAIL, L_BRAKE, L_REV, L_IND)

# ---------------------------------------------------------------- object helpers


def link(o, parent=None):
    scene.collection.objects.link(o)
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
    me.from_pydata([tuple(v) for v in verts], [], faces)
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


CUT_MAT = None


def boolean(o, cutter, op='DIFFERENCE', keep_cutter_faces=False):
    """Exact boolean of an (open) shell against a closed cutter. Cutter faces that the
    winding-number solver considers 'inside' the open shell are tagged and removed."""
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
    if not keep_cutter_faces:
        idx = [i for i, mt in enumerate(o.data.materials) if mt == CUT_MAT]
        if idx:
            bm = bmesh.new()
            bm.from_mesh(o.data)
            bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index in idx], context='FACES')
            bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
            bm.to_mesh(o.data)
            bm.free()
            for i in reversed(idx):
                o.data.materials.pop(index=i)
    return o


def copy_obj(o, name=None):
    c = o.copy()
    c.data = o.data.copy()
    if name:
        c.name = name
        c.data.name = name
    scene.collection.objects.link(c)
    return c


def remove(o):
    me = o.data if o.type == 'MESH' else None
    bpy.data.objects.remove(o, do_unlink=True)
    if me is not None and me.users == 0:
        bpy.data.meshes.remove(me)


def lerp(a, b, t):
    return a + (b - a) * t


def smoothstep(e0, e1, x):
    t = max(0., min(1., (x - e0) / (e1 - e0)))
    return t * t * (3 - 2 * t)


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


class Cage:
    """Shared-vertex quad cage builder keyed by arbitrary hashable ids."""

    def __init__(self):
        self.ids, self.verts, self.faces, self.fmat, self.creases = {}, [], [], [], []

    def v(self, key, co=None):
        if key not in self.ids:
            self.ids[key] = len(self.verts)
            self.verts.append(Vector(co))
        return self.ids[key]

    def quad(self, keys, mat=0):
        self.faces.append([self.ids[k] for k in keys])
        self.fmat.append(mat)

    def grid(self, keyf, n0, n1, mat=lambda a, b: 0, flip=False):
        for a in range(n0 - 1):
            for b in range(n1 - 1):
                ks = [keyf(a, b), keyf(a + 1, b), keyf(a + 1, b + 1), keyf(a, b + 1)]
                if flip:
                    ks.reverse()
                self.quad(ks, mat(a, b))

    def build(self, name, mats, mirror=True, levels=3, outward=None):
        o = mesh_obj(name, self.verts, self.faces, None)
        for m in mats:
            o.data.materials.append(m)
        for p, mi in zip(o.data.polygons, self.fmat):
            p.material_index = mi
        if self.creases:
            attr = o.data.attributes.new('crease_edge', 'FLOAT', 'EDGE')
            lookup = {tuple(sorted(e.vertices)): e.index for e in o.data.edges}
            for (ka, kb), w in self.creases:
                e = lookup.get(tuple(sorted((self.ids[ka], self.ids[kb]))))
                if e is not None:
                    attr.data[e].value = w
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        if outward is not None:
            # orient so that the probe face normal points along `outward`
            f = max(bm.faces, key=lambda f: f.calc_center_median().dot(outward[0]))
            if f.normal.dot(outward[1]) < 0:
                for f in bm.faces:
                    f.normal_flip()
        bm.to_mesh(o.data)
        bm.free()
        if mirror:
            m = o.modifiers.new('Mirror', 'MIRROR')
            m.use_clip = True
            m.use_mirror_merge = True
            m.merge_threshold = 1e-4
        if levels:
            s = o.modifiers.new('Subdiv', 'SUBSURF')
            s.levels = levels
            s.render_levels = levels
            s.boundary_smooth = 'PRESERVE_CORNERS'
        return o


def bisect_half(o, keep_positive=True):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
    bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6, plane_co=(0, 0, 0), plane_no=(1, 0, 0),
                           clear_outer=not keep_positive, clear_inner=keep_positive)
    for v in bm.verts:
        if abs(v.co.x) < 2e-5:
            v.co.x = 0
    bm.to_mesh(o.data)
    bm.free()


def shade_smooth(o, angle=None):
    for p in o.data.polygons:
        p.use_smooth = True


# ================================================================ LOWER BODY
# Station table (front -> rear). Each station defines one cross-section ring of the
# lower body cage: side rows (bottom->shoulder) then top (shoulder->centre).
#   y      zb    W      zsh   tum   xf    zf    zh    zc
STATIONS = [
    (-2.335, .225, .600, .550, .040, .420, .572, .585, .590),   # nose ring (front face boundary)
    (-2.310, .172, .770, .600, .045, .540, .630, .630, .636),
    (-2.260, .150, .860, .645, .045, .615, .682, .672, .675),
    (-2.160, .145, .905, .685, .045, .660, .732, .704, .703),
    (-1.980, .150, .926, .722, .042, .685, .778, .728, .726),
    (-1.700, .160, .936, .752, .040, .695, .812, .750, .748),
    (-1.350, .168, .940, .768, .040, .700, .830, .770, .768),   # front axle
    (-0.980, .172, .926, .790, .040, .700, .842, .800, .802),
    (-0.780, .172, .906, .825, .044, .690, .862, .845, .848),   # cowl / A-pillar foot
    (-0.600, .172, .892, .868, .055, .650, .885, .885, .885),
    (-0.250, .172, .886, .890, .060, .600, .900, .900, .900),
    (0.100, .172, .887, .903, .062, .600, .912, .912, .912),
    (0.450, .172, .898, .920, .064, .600, .928, .928, .928),
    (0.800, .174, .928, .940, .068, .620, .952, .952, .952),
    (1.100, .178, .950, .953, .070, .650, .970, .970, .970),
    (1.350, .182, .958, .960, .071, .660, .980, .976, .976),   # rear axle (max haunch)
    (1.650, .190, .951, .963, .072, .650, .982, .978, .978),
    (1.880, .205, .930, .962, .073, .630, .979, .975, .975),
    (2.040, .235, .892, .958, .073, .600, .974, .972, .972),
    (2.130, .280, .833, .952, .070, .560, .967, .967, .967),   # ducktail lip
    (2.170, .330, .740, .936, .064, .500, .953, .955, .955),
    (2.190, .380, .600, .905, .055, .420, .923, .928, .928),   # tail ring (rear face boundary)
]


def side_rows(st):
    y, zb, W, zsh, tum, xf, zf, zh, zc = st
    h = zsh - zb
    return [Vector(p) for p in (
        (W - .095, y, zb),
        (W - .062, y, zb + .045),
        (W - .030, y, zb + .30 * h),
        (W, y, zb + .60 * h),
        (W - .012 - .35 * tum, y, zb + .84 * h),
        (W - tum, y, zsh),
    )]


def top_row(st):
    y, zb, W, zsh, tum, xf, zf, zh, zc = st
    return [Vector(p) for p in (
        (W - tum, y, zsh),
        (W - tum - .040, y, zsh + .022 + .25 * (zf - zsh)),
        (xf, y, zf),
        (xf * .48, y, zh),
        (0, y, zc),
    )]


def lower_body_cage(levels=3):
    c = Cage()
    NS = len(STATIONS)
    NJ, NK = 6, 5
    for i, st in enumerate(STATIONS):
        for j, p in enumerate(side_rows(st)):
            c.v(('s', i, j), p)
        for k, p in enumerate(top_row(st)):
            if k == 0:
                c.ids[('t', i, 0)] = c.ids[('s', i, NJ - 1)]
            else:
                c.v(('t', i, k), p)
    # end faces: Coons patch over (k: shoulder..centre, j: bottom..shoulder)

    def end_face(i, tag, dy, bulge):
        st = STATIONS[i]
        side = side_rows(st)
        top = top_row(st)
        y = st[0]
        zb, zc = st[1], st[8]
        Rc = side                                     # k = 0 column (shoulder edge)
        Lc = [Vector((0, y + dy * .030, lerp(zb, zc, (p.z - zb) / max(1e-6, side[-1].z - zb)))) for p in side]
        Lc[-1] = top[-1].copy()
        Lc[0] = Vector((0, y + dy * .012, zb))
        Bc = [Vector((lerp(side[0].x, 0, kk / (NK - 1)), y + dy * .012 * kk / (NK - 1), zb)) for kk in range(NK)]
        Tc = top
        g = coons(Rc, Lc, Bc, Tc)   # g[k][j]
        for kk in range(NK):
            for j in range(NJ):
                key = (tag, kk, j)
                if kk == 0:
                    c.ids[key] = c.ids[('s', i, j)]
                elif j == NJ - 1:
                    c.ids[key] = c.ids[('t', i, kk)]
                else:
                    p = g[kk][j].copy()
                    a = kk / (NK - 1)
                    v = j / (NJ - 1)
                    p.y += dy * bulge * math.sin(math.pi * min(1, v * 1.05)) * (.4 + .6 * a)
                    c.v(key, p)
    end_face(0, 'F', -1, .030)
    end_face(NS - 1, 'R', 1, .012)
    c.grid(lambda a, b: ('s', a, b), NS, NJ)
    c.grid(lambda a, b: ('t', a, b), NS, NK)
    c.grid(lambda a, b: ('F', a, b), NK, NJ)
    c.grid(lambda a, b: ('R', a, b), NK, NJ)
    # crisp shoulder / character line
    for i in range(NS - 1):
        c.creases.append(((('s', i, 4), ('s', i + 1, 4)), .75))
        if 3 <= i < NS - 4:
            c.creases.append(((('s', i, 2), ('s', i + 1, 2)), .45))
    for end in (0, NS - 1):
        for j in range(NJ - 1):
            c.creases.append(((('s', end, j), ('s', end, j + 1)), .65))
        for k in range(NK - 1):
            c.creases.append(((('t', end, k), ('t', end, k + 1)), .8))
    o = c.build('BodyShell', [PAINT], mirror=True, levels=levels,
                outward=(Vector((0, 0, 1)), Vector((0, 0, 1))))
    return o


# ================================================================ GREENHOUSE
GH_NB = 11   # columns along length
GH_NC = 6    # rows up the side
GH_NA = 5    # columns across (rail -> centre)
# per-column (b) parameters: base point (belt) and rail point, plus material per side cell
GH_BASE = [  # (y, x, z) along the belt line, A-foot -> C-foot (z re-projected onto the shell)
    (-0.800, .838, .88), (-0.690, .834, .88), (-0.450, .828, .89), (-0.130, .826, .90),
    (0.170, .828, .91), (0.300, .829, .92), (0.335, .828, .92), (0.560, .818, .93),
    (0.880, .785, .95), (1.200, .725, .97), (1.520, .645, .98)]
GH_RAIL = [  # (y, x, z) along the roof rail
    (-0.190, .660, 1.252), (-0.135, .663, 1.265), (-0.040, .666, 1.276), (0.060, .667, 1.282),
    (0.170, .664, 1.281), (0.225, .661, 1.279), (0.245, .660, 1.278), (0.335, .652, 1.271),
    (0.440, .642, 1.261), (0.530, .632, 1.250), (0.600, .622, 1.240)]
GH_ROWS = [0, .07, .36, .66, .885, 1.0]
WS_BASE = [0, -0.870, .85]
BL_BASE = [0, 1.585, 1.012]
ROOF_CROWN = .032


def greenhouse_cage():
    c = Cage()
    # side face s[b][cc]
    for b in range(GH_NB):
        base = Vector((GH_BASE[b][1], GH_BASE[b][0], GH_BASE[b][2]))
        rail = Vector((GH_RAIL[b][1], GH_RAIL[b][0], GH_RAIL[b][2]))
        for cc in range(GH_NC):
            t = GH_ROWS[cc]
            tt = t
            p = base.lerp(rail, tt)
            p.x += .030 * math.sin(math.pi * tt) * (1 - .4 * t)
            c.v(('s', b, cc), p)
    # roof (top) face r[b][a] a=0 rail ... a=NA-1 centre
    for b in range(GH_NB):
        rail = Vector((GH_RAIL[b][1], GH_RAIL[b][0], GH_RAIL[b][2]))
        for a in range(GH_NA):
            if a == 0:
                c.ids[('r', b, 0)] = c.ids[('s', b, GH_NC - 1)]
                continue
            u = a / (GH_NA - 1)
            x = rail.x * (1 - u)
            z = rail.z + ROOF_CROWN * (1 - (1 - u) ** 2) + .006 * (1 - (1 - u))
            c.v(('r', b, a), (x, rail.y, z))

    def end(tag, b, base_center, bulge):
        R = [c.verts[c.ids[('s', b, cc)]].copy() for cc in range(GH_NC)]       # a=0 edge (pillar)
        T = [c.verts[c.ids[('r', b, a)]].copy() for a in range(GH_NA)]          # top edge
        foot = R[0]
        Bc = []
        for a in range(GH_NA):
            u = a / (GH_NA - 1)
            p = foot.lerp(Vector(base_center), u)
            p.y = lerp(foot.y, base_center[1], 1 - (1 - u) ** 2)
            p.z = lerp(foot.z, base_center[2], 1 - (1 - u) ** 2)
            Bc.append(p)
        Lc = [Bc[-1].lerp(T[-1], cc / (GH_NC - 1)) for cc in range(GH_NC)]
        g = coons(R, Lc, Bc, T)   # g[a][cc]
        for a in range(GH_NA):
            for cc in range(GH_NC):
                key = (tag, a, cc)
                if a == 0:
                    c.ids[key] = c.ids[('s', b, cc)]
                elif cc == GH_NC - 1:
                    c.ids[key] = c.ids[('r', b, a)]
                else:
                    p = g[a][cc].copy()
                    v = cc / (GH_NC - 1)
                    w = math.sin(math.pi * v) * (1 - (1 - a / (GH_NA - 1)) ** 2 * .5)
                    n = (T[a] - Bc[a]).cross(Vector((1, 0, 0))).normalized()
                    if n.z < 0:
                        n = -n
                    p += n * bulge * w
                    c.v(key, p)
    end('W', 0, WS_BASE, .020)        # windshield
    end('B', GH_NB - 1, BL_BASE, .030)  # backlight
    # material slots: 0 paint, 1 fixed glass, 2 fixed black trim, 3 door glass, 4 door belt seal

    def side_mat(b, cc):
        top = cc >= GH_NC - 2
        if b == 0 or b >= 8 or top:
            return 0
        if 1 <= b <= 4:
            return 4 if cc == 0 else 3
        if b == 5:
            return 2
        return 2 if cc == 0 else 1
    c.grid(lambda a, b: ('s', a, b), GH_NB, GH_NC, side_mat)
    c.grid(lambda a, b: ('r', a, b), GH_NB, GH_NA)
    c.grid(lambda a, b: ('W', a, b), GH_NA, GH_NC, lambda a, b: 2 if a == 0 else 1)
    c.grid(lambda a, b: ('B', a, b), GH_NA, GH_NC, lambda a, b: 2 if a == 0 else 1)
    o = c.build('Greenhouse', [PAINT, GLASS, GLOSSBLK, GLASS, TRIM], mirror=True, levels=2,
                outward=(Vector((0, 0, 1)), Vector((0, 0, 1))))
    return o


# ================================================================ STUDIO + RENDER


def setup_render(samples):
    scene.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    try:
        prefs.compute_device_type = 'OPTIX'
        prefs.get_devices()
        for d in prefs.devices:
            d.use = d.type != 'CPU'
        scene.cycles.device = 'GPU'
    except Exception:
        pass
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 10
    scene.cycles.transmission_bounces = 8
    scene.cycles.glossy_bounces = 6
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 1000
    scene.render.image_settings.file_format = 'PNG'
    scene.view_settings.view_transform = 'AgX'
    scene.view_settings.look = 'AgX - Medium High Contrast'


STUDIO = bpy.data.collections.new('Studio_RenderOnly')
scene.collection.children.link(STUDIO)


def studio():
    world = bpy.data.worlds.new('StudioWorld')
    scene.world = world
    world.use_nodes = True
    nt = world.node_tree
    bg = nt.nodes['Background']
    grad = nt.nodes.new('ShaderNodeTexGradient')
    grad.gradient_type = 'SPHERICAL' if False else 'LINEAR'
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    nt.links.new(sep.outputs['Z'], ramp.inputs['Fac'])
    ramp.color_ramp.elements[0].position = .45
    ramp.color_ramp.elements[0].color = (.05, .052, .055, 1)
    ramp.color_ramp.elements[1].position = .75
    ramp.color_ramp.elements[1].color = (.30, .32, .34, 1)
    nt.links.new(ramp.outputs['Color'], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = 1.0
    # floor with soft falloff
    fm = material('Studio_Floor', (.20, .205, .21), .45, 0)
    bpy.ops.mesh.primitive_plane_add(size=60, location=(0, 0, 0))
    floor = bpy.context.object
    floor.data.materials.append(fm)
    for c in floor.users_collection:
        c.objects.unlink(floor)
    STUDIO.objects.link(floor)

    def light(name, loc, energy, sx, sy, color=(1, 1, 1), target=(0, 0, .6)):
        d = bpy.data.lights.new(name, 'AREA')
        d.energy = energy
        d.shape = 'RECTANGLE'
        d.size = sx
        d.size_y = sy
        d.color = color
        o = bpy.data.objects.new(name, d)
        STUDIO.objects.link(o)
        o.location = loc
        o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
        return o
    for i, x in enumerate((-1.1, 0, 1.1)):
        light('Top_Strip_%d' % i, (x, 0, 6.2), 520, .45, 7.5)
    light('Key_Strip_L', (-5.5, -2.5, 3.0), 700, .6, 6, (1, .97, .94))
    light('Key_Strip_R', (5.5, 1.5, 3.2), 600, .6, 6, (.94, .97, 1))
    light('Front_Fill', (1.5, -7.5, 2.0), 300, 4, 2)
    light('Rear_Rim', (-1.5, 7.5, 2.6), 400, 4, 2)


CAM = None


def camera():
    global CAM
    d = bpy.data.cameras.new('QA_Camera')
    CAM = bpy.data.objects.new('QA_Camera', d)
    STUDIO.objects.link(CAM)
    scene.camera = CAM


def view(loc, target, lens=50):
    CAM.location = loc
    CAM.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    CAM.data.lens = lens


def render(name):
    path = os.path.join(SCRATCH if name.startswith('dev_') else RENDERS, f'{ASSET}_{name}.png')
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print('RENDERED', path)


VIEWS = {
    'closed': ((-5.2, -6.4, 2.3), (0, -.15, .55), 50),
    'rear': ((4.8, 6.2, 2.4), (0, .2, .6), 50),
    'side': ((-9.5, 0, .85), (0, 0, .62), 55),
    'front': ((0, -9, 1.0), (0, 0, .65), 55),
    'top': ((0, 0, 11), (0, 0, 0), 50),
    'nose': ((-1.6, -4.4, 1.35), (0, -2.05, .55), 50),
    'tail': ((1.4, 4.4, 1.6), (0, 1.9, .7), 50),
    'open': ((-5.0, -5.6, 3.1), (0, -.2, .65), 45),
    'interior': ((-1.62, -.20, 1.16), (.10, -.42, .74), 22),
    'trunk': ((0.6, 4.1, 2.25), (0, 1.75, .62), 40),
    'bay': ((-1.3, -3.7, 2.2), (0, -1.55, .55), 40),
}

# ================================================================ CUTTING HELPERS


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
    rs = [max(.008, x) for x in rs]
    pts = []
    for cx, cy, rr, a0 in ((u0 + rs[0], v0 + rs[0], rs[0], math.pi), (u1 - rs[1], v0 + rs[1], rs[1], 1.5 * math.pi),
                           (u1 - rs[2], v1 - rs[2], rs[2], 0), (u0 + rs[3], v1 - rs[3], rs[3], .5 * math.pi)):
        for k in range(seg + 1):
            a = a0 + .5 * math.pi * k / seg
            pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    return pts


def smooth_poly(ctrl, n=64):
    """Closed Catmull-Rom through control points -> dense polygon."""
    m = len(ctrl)
    out = []
    for i in range(m):
        p0, p1, p2, p3 = (Vector(ctrl[(i + k) % m]) for k in (-1, 0, 1, 2))
        for k in range(n // m):
            t = k / (n // m)
            t2, t3 = t * t, t * t * t
            out.append(tuple(.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 +
                                   (-p0 + 3 * p1 - 3 * p2 + p3) * t3)))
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


def cutter(name, pts, axis, lo, hi, mirror=False):
    o = prism(name, pts, axis, lo, hi)
    if mirror:
        m = prism(name + '_m', [(-u, v) for u, v in reversed(pts)], axis, lo, hi) if axis != 'x' else             prism(name + '_m', pts, axis, -hi, -lo)
        with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o, m], selected_objects=[o, m]):
            bpy.ops.object.join()
    return o


def cut_panel(src, name, pts, axis, lo, hi, gap=.004, mirror=False):
    """Split `src` along the outline: returns the inner piece, leaves `src` with a hole."""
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


def segment_slab(a, b, width):
    """thin quad polygon around segment a-b (2D)"""
    a, b = Vector(a), Vector(b)
    d = (b - a).normalized()
    n = Vector((-d.y, d.x)) * width / 2
    return [tuple(a - n), tuple(b - n), tuple(b + n), tuple(a + n)]


def mirror_merge(o):
    m = o.modifiers.new('Mirror', 'MIRROR')
    m.use_clip = False
    m.use_mirror_merge = True
    m.merge_threshold = 2e-4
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


REF_BVH = None


def flange(o, depth=.014, mat_index=None, bvh=None):
    """Return-flange every open boundary inward (panel thickness / gap depth).
    Direction comes from the smooth reference surface when a BVH is given."""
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
    res = bmesh.ops.extrude_edge_only(bm, edges=edges)
    for g in res['geom']:
        if isinstance(g, bmesh.types.BMVert):
            for e in g.link_edges:
                ov = e.other_vert(g)
                if ov in nrm:
                    g.co = ov.co - nrm[ov] * depth
                    break
        elif isinstance(g, bmesh.types.BMFace):
            g.smooth = True
            if mat_index is not None:
                g.material_index = mat_index
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    return o


def transfer_normals(o, ref, max_dist=.02):
    """Copy the smooth limit-surface normals of the uncut reference onto a cut panel."""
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
    bm.to_mesh(o.data)
    bm.free()
    return out


def centroid(o):
    vs = o.data.vertices
    return sum((v.co for v in vs), Vector()) / max(1, len(vs))


def set_mat(o, mat):
    o.data.materials.clear()
    o.data.materials.append(mat)
    for p in o.data.polygons:
        p.material_index = 0


# ================================================================ BUILD
root = empty('Vireo_Coupe')
root['asset_id'] = ASSET
root['vehicle_schema'] = 2
root['license'] = 'MIT - original procedural geometry generated by scripts/car_vireo_coupe.py'
body = empty('Body', parent=root)

# visible shell at subdivision level 2; a level-3 twin (ShellReference) supplies the custom
# normals and the projection surface, so highlights stay smooth at a quarter of the triangles
shell = lower_body_cage(2)
shell.parent = body
apply_mods(shell)


def shell_z(x, y, default):
    bpy.context.view_layer.update()
    ok, loc, n, idx = shell.ray_cast(Vector((x, y, 2.0)), Vector((0, 0, -1)))
    return loc.z if ok else default


# seat the greenhouse base 6 mm below the shell surface so the junction is hidden
for idx, (y, x, z) in enumerate(GH_BASE):
    GH_BASE[idx] = (y, x, shell_z(x + .004, y, z) - .006)
WS_BASE[2] = shell_z(0, WS_BASE[1], WS_BASE[2]) - .004
BL_BASE[2] = shell_z(0, BL_BASE[1], BL_BASE[2]) - .004
gh = greenhouse_cage()
gh.parent = body
apply_mods(gh)

shell_ref = lower_body_cage(3)
shell_ref.name = shell_ref.data.name = 'ShellReference'
shell_ref.parent = body
apply_mods(shell_ref)
shell_ref.hide_render = True
from mathutils.bvhtree import BVHTree
REF_BVH = BVHTree.FromObject(shell_ref, bpy.context.evaluated_depsgraph_get())

# ---- openings (full shell, symmetric cutters; +x = right side)
for y in (YF, YR):
    arch = [(y + ARCH_R * math.cos(a), ZW + .010 + ARCH_R * math.sin(a)) for a in [2 * math.pi * k / 96 for k in range(96)]]
    cut_hole(shell, arch, 'x', .3, 1.4, mirror=True)
# cabin footprint (under the greenhouse)
fx, fy = GH_BASE[0][1], GH_BASE[0][0]
cx, cy = GH_BASE[-1][1], GH_BASE[-1][0]
half = [(lerp(fx, 0, u), lerp(fy, WS_BASE[1], 1 - (1 - u) ** 2)) for u in (.8, .6, .4, .2)]
half += [(x, y) for (y, x, z) in GH_BASE]
half += [(lerp(cx, 0, u), lerp(cy, BL_BASE[1], 1 - (1 - u) ** 2)) for u in (.2, .4, .6, .8)]
foot = [(0, WS_BASE[1])] + half + [(0, BL_BASE[1])] + [(-x, y) for x, y in reversed(half)]
cut_hole(shell, offset_poly(foot, -.014), 'z', .78, 1.6)

# front fascia openings
INTAKE_MAIN = rounded_rect(-.500, .245, .500, .420, (.055, .055, .035, .035))
INTAKE_SIDE = smooth_poly([(.600, .262), (.790, .262), (.815, .330), (.790, .440), (.640, .420), (.585, .350)], 48)
GRILLE_SLOT = rounded_rect(-.330, .492, .330, .545, .02)
HEAD_POLY = smooth_poly([(.400, .574), (.600, .568), (.780, .577), (.872, .598), (.888, .634),
                         (.800, .656), (.600, .661), (.425, .646)], 64)
TAIL_BAR = rounded_rect(-.905, .774, .905, .840, .026)
cut_hole(shell, INTAKE_MAIN, 'y', -2.7, -2.05)
cut_hole(shell, GRILLE_SLOT, 'y', -2.7, -2.05)
cut_hole(shell, INTAKE_SIDE, 'y', -2.7, -2.05, mirror=True)
# shut-line seams (bumper / fender)
cut_hole(shell, segment_slab((-2.13, .618), (-1.67, .45), .004), 'x', .55, 1.4, mirror=True)
cut_hole(shell, segment_slab((2.12, .777), (1.68, .47), .004), 'x', .55, 1.4, mirror=True)

# hinged / separate panels
DOOR = rounded_rect(-0.825, .262, .302, 1.30, (.05, .11, .02, .02))
door_r = cut_panel(shell, 'DoorSkin_FR', DOOR, 'x', .45, 1.4)
door_l = cut_panel(shell, 'DoorSkin_FL', DOOR, 'x', -1.4, -.45)
hood_p = cut_panel(shell, 'Hood_Panel', rounded_rect(-.640, -2.245, .640, -.925, (.075, .075, .03, .03)), 'z', .55, 1.4)
trunk_p = cut_panel(shell, 'Trunk_Lid', rounded_rect(-.662, 1.602, .662, 2.6, (.05, .05, .002, .002)), 'z', .840, 1.5)
head_lens_r = cut_panel(shell, 'HeadLens_R', HEAD_POLY, 'y', -2.7, -2.0, gap=.003)
head_lens_l = cut_panel(shell, 'HeadLens_L', [(-u, v) for u, v in reversed(HEAD_POLY)], 'y', -2.7, -2.0, gap=.003)
tail_lens = cut_panel(shell, 'TailLens', TAIL_BAR, 'y', 1.9, 2.7, gap=.003)
FUEL = rounded_rect(1.735, .722, 1.900, .848, .034)
fuel_p = cut_panel(shell, 'FuelFlap_Panel', FUEL, 'x', .55, 1.4)

for o, d in ((shell, .016), (hood_p, .018), (trunk_p, .018), (door_r, .02), (door_l, .02), (fuel_p, .008)):
    flange(o, d)
for o in (shell, hood_p, trunk_p, door_r, door_l, fuel_p, head_lens_r, head_lens_l, tail_lens):
    transfer_normals(o, shell_ref)
for o in (head_lens_r, head_lens_l):
    set_mat(o, LENS)
set_mat(tail_lens, LENS_RED)
for o in (head_lens_r, head_lens_l, tail_lens):     # thin-walled lens: no false refraction
    sm = o.modifiers.new('thick', 'SOLIDIFY')
    sm.thickness = .003
    sm.offset = -1
    apply_mods(o)

# greenhouse split: glass panes, door glass, seals, painted roof/pillars
GLASS_PARTS = {}
for slot, kind in ((1, 'fixed'), (3, 'door'), (2, 'trim'), (4, 'doorseal')):
    for part in separate_by_slot(gh, slot):
        c = centroid(part)
        side = 'L' if c.x < 0 else 'R'
        if kind == 'fixed':
            name = 'Glass_Windshield' if c.y < -0.4 and abs(c.x) < .3 else 'Glass_Rear' if c.y > .6 and abs(c.x) < .3 else 'Glass_Quarter_' + side
        elif kind == 'door':
            name = 'Glass_Door_F' + side
        elif kind == 'trim':
            name = 'Seal_' + ('Windshield' if c.y < -0.3 and abs(c.x) < .75 else 'Rear' if c.y > .9 and abs(c.x) < .7 else 'Quarter_' + side)
        else:
            name = 'Seal_DoorBelt_F' + side
        part.name = name
        part.data.name = name
        set_mat(part, GLASS if kind in ('fixed', 'door') else GLOSSBLK if kind == 'trim' else TRIM)
        GLASS_PARTS.setdefault(name, []).append(part)
gh.name = 'Roof_Pillars'
set_mat(gh, PAINT)
for name, parts in GLASS_PARTS.items():
    if name.startswith('Glass_'):
        for part in parts:
            sm = part.modifiers.new('thick', 'SOLIDIFY')
            sm.thickness = .0045
            sm.offset = -1
            apply_mods(part)

# ================================================================ WHEELS
# Built once in wheel space (axle = local +Z, outer face toward +Z, centre at origin) and
# instanced (shared mesh data) on every corner. Child objects rotate local Z onto world X.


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
        total = lengths[-1] if not close else lengths[-1] + math.dist(profile[0], profile[-1])
        uvl = o.data.uv_layers.new(name='UVMap')
        for poly, f in zip(o.data.polygons, faces):
            k = f[0] // n
            for li, vi in zip(poly.loop_indices, poly.vertices):
                kk, jj = divmod(vi, n)
                if full and kk == 0 and k == segs - 1:
                    kk = segs
                u = kk / segs
                v = lengths[jj] / total if not (close and jj == 0 and (f[2] % n == 0 and f[3] % n == 0 and vi in (f[2], f[3]))) else 1.0
                uvl.data[li].uv = (u, v)
    return o


def tire_profile(width):
    hw = width / 2
    rb = RIM_R + .004           # bead
    R = R_WHEEL
    side = []
    # inner bead -> inner sidewall -> inner shoulder (z negative = inboard)
    pts = [(rb, -hw + .018), (rb + .010, -hw + .004), (rb + .030, -hw - .004), (rb + .055, -hw - .006),
           (R - .032, -hw - .003), (R - .014, -hw + .006), (R - .004, -hw + .020)]
    tread = []
    grooves = [-.30, -.10, .10, .30]      # fraction of half-width
    zs = [-hw + .026 + (2 * hw - .052) * t / 12 for t in range(13)]
    for g in grooves:
        zs += [g * hw - .0052, g * hw - .0040, g * hw + .0040, g * hw + .0052]
    zs = sorted(zs)
    zs = [z for i, z in enumerate(zs) if i == 0 or z - zs[i - 1] > .0008]
    for z in zs:
        f = z / hw
        r = R - .002 * (f * f)
        if any(abs(z - g * hw) < .0041 for g in grooves):
            r -= .0075
        tread.append((r, z))
    out = [(r, -z) for r, z in reversed(pts)]
    return pts + tread + out


def build_tire(width):
    o = revolve('Tire_proto', tire_profile(width), 80, RUBBER)
    return o


def build_rim():
    # barrel (outer surface then inner surface, closed)
    prof = [(.2470, -.1185), (.2505, -.1150), (.2413, -.1000), (.2413, -.0650),
            (.2180, -.0480), (.2160, .0300), (.2413, .0480), (.2413, .1000),
            (.2520, .1140), (.2535, .1180), (.2480, .1205), (.2380, .1160),
            (.2070, .0300), (.2080, -.0500), (.2350, -.1100)]
    barrel = revolve('Rim_Barrel', prof, 64, ALLOY, close=True)
    # dished face disc: hub -> spokes -> lip join (front surface, then back)
    fprof = [(.236, .1095), (.228, .1060), (.200, .0985), (.160, .0905), (.120, .0845), (.090, .0815),
             (.072, .0835), (.062, .0880), (.050, .0905), (.000, .0905),
             (.000, .0700), (.055, .0680), (.090, .0560), (.130, .0560), (.170, .0640), (.205, .0740),
             (.228, .0850), (.236, .0950)]
    face = revolve('Rim_Face', fprof, 80, ALLOY, close=True, uv=False)
    # five twin spokes: a narrow slit inside each pair, a large window between pairs
    wins = []
    spoke = .0215                       # spoke width (m), constant along its length

    def window(centre, half_angle, r0, r1, n=10):
        lo, hi = [], []
        for i in range(n + 1):
            t = i / n
            r = lerp(r0, r1, t)
            hwa = half_angle(r, t)
            lo.append((r, centre - hwa))
            hi.append((r, centre + hwa))
        pts = lo + hi[::-1]
        return smooth_poly([(r * math.cos(a), r * math.sin(a)) for r, a in pts], 26)
    for k in range(5):
        a = 2 * math.pi * k / 5
        wins.append(prism('win', window(a, lambda r, t: lerp(.010, .072, t ** 1.15), .118, .221), 'z', -.2, .3))
        big = lambda r, t: math.pi / 5 - lerp(.010, .072, t ** 1.15) - spoke / r
        wins.append(prism('win', window(a + math.pi / 5, big, .098, .223), 'z', -.2, .3))
    w0 = wins[0]
    with bpy.context.temp_override(active_object=w0, object=w0, selected_editable_objects=wins, selected_objects=wins):
        bpy.ops.object.join()
    boolean(face, w0, 'DIFFERENCE', keep_cutter_faces=True)
    remove(w0)
    set_mat(face, ALLOY)
    bev = face.modifiers.new('edge', 'BEVEL')
    bev.width = .0025
    bev.segments = 1
    bev.limit_method = 'ANGLE'
    bev.angle_limit = math.radians(40)
    wn = face.modifiers.new('wn', 'WEIGHTED_NORMAL')
    wn.keep_sharp = True
    apply_mods(face)
    # centre cap with original emblem relief + 5 lug bolts
    cap = revolve('Rim_Cap', [(.000, .0985), (.024, .0980), (.030, .0960), (.032, .0920), (.032, .0880)], 48, CHROME, uv=False)
    parts = [barrel, face]
    lugs = []
    for k in range(5):
        a = 2 * math.pi * k / 5
        bpy.ops.mesh.primitive_cylinder_add(vertices=6, radius=.0105, depth=.016,
                                            location=(.048 * math.cos(a), .048 * math.sin(a), .095))
        lug = bpy.context.object
        lug.data.materials.append(CHROME)
        lugs.append(lug)
    return parts, [cap] + lugs


def build_disc(radius, thick):
    ri = radius - .068
    plate = .0085
    hz = thick / 2
    rings = []
    for z0 in (-hz, hz - plate):
        rings.append(revolve('disc', [(ri, z0), (radius, z0), (radius, z0 + plate), (ri, z0 + plate)], 72, ROTOR,
                             close=True, uv=False))
    hat = revolve('hat', [(.070, .042), (ri + .004, .042), (ri + .004, hz), (ri - .004, hz), (ri - .004, .036),
                          (.074, .036), (.074, .020), (.066, .020)], 48, ROTOR, close=True, uv=False)
    vanes = []
    for k in range(24):
        a = 2 * math.pi * k / 24
        bpy.ops.mesh.primitive_cube_add(size=1, location=((ri + radius) / 2 * math.cos(a), (ri + radius) / 2 * math.sin(a), 0),
                                        rotation=(0, 0, a + .35))
        v = bpy.context.object
        v.dimensions = (radius - ri - .006, .006, thick - 2 * plate + .001)
        v.data.materials.append(ROTOR)
        vanes.append(v)
    objs = rings + [hat] + vanes
    with bpy.context.temp_override(active_object=objs[0], object=objs[0], selected_editable_objects=objs, selected_objects=objs):
        bpy.ops.object.join()
    o = objs[0]
    apply_scale(o)
    # drilled pattern as dark cross-drill dots on the outer plate
    return o


def apply_scale(o):
    with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)


def build_caliper(radius, thick):
    """Fixed 4-piston caliper hugging the disc edge, centred at angle 0 (toward +X in wheel space)."""
    span = .62
    prof_r0, prof_r1 = radius - .052, radius + .020
    z0, z1 = -thick / 2 - .030, thick / 2 + .034
    c = Cage()
    nA, nR, nZ = 7, 3, 4
    # U-shaped section (outer body + bridge over the disc edge + inner body), cage then subdivided
    sec = [(prof_r0, z0), (prof_r1 - .006, z0), (prof_r1, z0 + .02), (prof_r1 + .004, 0), (prof_r1, z1 - .02),
           (prof_r1 - .006, z1), (prof_r0, z1), (prof_r0 + .010, thick / 2 + .006), (prof_r1 - .010, thick / 2 + .006),
           (prof_r1 - .010, -thick / 2 - .006), (prof_r0 + .010, -thick / 2 - .006)]
    ns = len(sec)
    for i in range(nA):
        a = -span / 2 + span * i / (nA - 1)
        bulge = 1 + .04 * math.sin(math.pi * i / (nA - 1))
        for j, (r, z) in enumerate(sec):
            rr = r * (1 if j in (7, 8, 9, 10) else bulge ** .2)
            c.v((i, j), (rr * math.cos(a), rr * math.sin(a), z))
    for i in range(nA - 1):
        for j in range(ns):
            c.quad([(i, j), (i + 1, j), (i + 1, (j + 1) % ns), (i, (j + 1) % ns)])
    # end caps
    for i in (0, nA - 1):
        keys = [(i, j) for j in range(ns)]
        c.faces.append([c.ids[k] for k in (keys if i == 0 else keys[::-1])])
        c.fmat.append(0)
    o = c.build('Caliper', [CALIPER], mirror=False, levels=1)
    apply_mods(o)
    return o


WHEEL_PROTO = {}


def wheel_protos():
    rim_parts, small = build_rim()
    for o in rim_parts:
        apply_mods(o)
    with bpy.context.temp_override(active_object=rim_parts[0], object=rim_parts[0], selected_editable_objects=rim_parts, selected_objects=rim_parts):
        bpy.ops.object.join()
    rim = rim_parts[0]
    rim.name = 'Rim_proto'
    with bpy.context.temp_override(active_object=small[0], object=small[0], selected_editable_objects=small, selected_objects=small):
        bpy.ops.object.join()
    hw = small[0]
    hw.name = 'Hub_proto'
    WHEEL_PROTO['rim'] = rim
    WHEEL_PROTO['hub'] = hw
    WHEEL_PROTO['tire_f'] = build_tire(TIRE_W_F)
    WHEEL_PROTO['tire_r'] = build_tire(TIRE_W_R)
    WHEEL_PROTO['disc_f'] = build_disc(.178, .032)
    WHEEL_PROTO['disc_r'] = build_disc(.170, .028)
    WHEEL_PROTO['cal_f'] = build_caliper(.178, .032)
    WHEEL_PROTO['cal_r'] = build_caliper(.170, .028)
    # dust shield / upright stub (non-spinning, dark)
    WHEEL_PROTO['shield'] = revolve('Shield_proto', [(.060, -.050), (.150, -.046), (.158, -.040), (.158, -.034)], 64, TRIM, uv=False)
    for o in WHEEL_PROTO.values():
        o.hide_render = True
        o.hide_set(True)


def instance(proto, name, parent, loc, rot):
    o = bpy.data.objects.new(name, proto.data)
    link(o, parent)
    o.location = loc
    o.rotation_euler = rot
    return o


WHEELS = {}


def build_wheels():
    wheel_protos()
    for label, x, y, front in (('FL', -TRACK_F / 2, YF, True), ('FR', TRACK_F / 2, YF, True),
                                ('RL', -TRACK_R / 2, YR, False), ('RR', TRACK_R / 2, YR, False)):
        side = 1 if x > 0 else -1
        steer = empty('Steer_' + label, (x, y, ZW), root)
        wheel = empty('Wheel_' + label, (0, 0, 0), steer)
        rot = (0, side * math.pi / 2, 0)      # local +Z (outer face) -> world +-X
        width = TIRE_W_F if front else TIRE_W_R
        off = side * (.0 if front else .006)
        tire = instance(WHEEL_PROTO['tire_f' if front else 'tire_r'], 'Tire_' + label, wheel, (off, 0, 0), rot)
        instance(WHEEL_PROTO['rim'], 'Rim_' + label, wheel, (off, 0, 0), rot)
        instance(WHEEL_PROTO['hub'], 'Hub_' + label, wheel, (off, 0, 0), rot)
        instance(WHEEL_PROTO['disc_f' if front else 'disc_r'], 'Disc_' + label, wheel, (off - side * .055, 0, 0), rot)
        # caliper sits behind the axle (toward +y), horizontal so one mesh serves both sides
        cal = instance(WHEEL_PROTO['cal_f' if front else 'cal_r'], 'Caliper_' + label, steer,
                       (off - side * .055, 0, 0), (0, side * math.pi / 2, side * 0 + (math.pi / 2 if side > 0 else -math.pi / 2)))
        instance(WHEEL_PROTO['shield'], 'Shield_' + label, steer, (off - side * .055, 0, 0), rot)
        WHEELS[label] = (steer, wheel, tire)


build_wheels()


def dev_stage_exit(tag):
    shell_ref.hide_render = True
    studio()
    camera()
    setup_render(24 if QUICK else 64)
    for v in (arg('--views') or 'closed,rear,side').split(','):
        if v in ('open', 'interior', 'trunk', 'bay'):
            scene.frame_set(31)
        loc, tgt, lens = VIEWS[v]
        view(loc, tgt, lens)
        render('dev_' + v)
        scene.frame_set(1)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(SCRATCH, 'dev_body.blend'))
    print('STAGE_DONE', tag)
    sys.exit(0)


if STAGE == 'body':
    dev_stage_exit('body')

# ================================================================ DETAIL HELPERS
from mathutils.geometry import delaunay_2d_cdt

AXES = {'x': 0, 'y': 1, 'z': 2}


def to3(axis, u, v, w):
    return Vector((w, u, v)) if axis == 'x' else Vector((u, w, v)) if axis == 'y' else Vector((u, v, w))


def surf(axis, u, v, sign, bvh=None, fallback=None):
    """Point on the reference surface hit by a ray along `axis` coming from the `sign` side."""
    bvh = bvh or REF_BVH
    o = to3(axis, u, v, 5.0 * sign)
    d = -to3(axis, 0, 0, sign)
    loc, n, i, dist = bvh.ray_cast(o, d, 10)
    if loc is None:
        return None if fallback is None else to3(axis, u, v, fallback)
    return loc


def surf_x(y, z, side=1):
    p = surf('x', y, z, side)
    return p.x if p else None


def surf_z(x, y, default=None):
    p = surf('z', x, y, 1)
    return p.z if p else default


def surf_y(x, z, sign):
    p = surf('y', x, z, sign)
    return p.y if p else None


def point_in_poly(pt, poly):
    x, y = pt
    inside = False
    n = len(poly)
    for i in range(n):
        x1, y1 = poly[i]
        x2, y2 = poly[(i + 1) % n]
        if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / (y2 - y1 + 1e-12) + x1:
            inside = not inside
    return inside


def fill_poly(poly, cell=None):
    pts = [Vector(p) for p in poly]
    n = len(pts)
    verts = list(pts)
    if cell:
        xs, ys = [p.x for p in pts], [p.y for p in pts]
        x = min(xs) + cell / 2
        while x < max(xs):
            y = min(ys) + cell / 2
            while y < max(ys):
                q = Vector((x, y))
                if point_in_poly((x, y), poly) and min((q - p).length for p in pts) > cell * .45:
                    verts.append(q)
                y += cell
            x += cell
    edges = [(i, (i + 1) % n) for i in range(n)]
    v, e, f, *_ = delaunay_2d_cdt(verts, edges, [list(range(n))], 1, 1e-7)
    return [tuple(p) for p in v], [list(ff) for ff in f]


def surface_patch(name, poly, axis, sign, depth, mat, cell=None, parent=None, bvh=None, flat=None):
    """Flat polygon `poly` (2D in the axis plane) projected onto the reference surface,
    then pushed `depth` inward along the ray (negative = proud of the surface)."""
    v2, faces = fill_poly(poly, cell)
    d = -to3(axis, 0, 0, sign)
    verts, last = [], None
    for u, v in v2:
        p = surf(axis, u, v, sign, bvh) if flat is None else to3(axis, u, v, flat)
        if p is None:
            p = to3(axis, u, v, last if last is not None else 0)
        last = p[AXES[axis]]
        verts.append(p + d * depth)
    o = mesh_obj(name, verts, faces, mat, parent or body)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    for f in bm.faces:
        if f.normal.dot(d) > 0:
            f.normal_flip()
    bm.to_mesh(o.data)
    bm.free()
    return o


def cup(name, poly, axis, sign, d0, d1, mat, shrink=.88, parent=None, grow=.006):
    """Dark housing behind an opening: outline ring at depth d0 -> shrunken ring at d1 -> back."""
    ring = offset_poly(poly, grow)
    cx = sum(p[0] for p in ring) / len(ring)
    cy = sum(p[1] for p in ring) / len(ring)
    back = [(cx + (u - cx) * shrink, cy + (v - cy) * shrink) for u, v in ring]
    dvec = -to3(axis, 0, 0, sign)
    verts, faces, last = [], [], 0
    for pts, dep in ((ring, d0), (back, d1)):
        for u, v in pts:
            p = surf(axis, u, v, sign)
            if p is None:
                p = to3(axis, u, v, last)
            last = p[AXES[axis]]
            verts.append(p + dvec * dep)
    n = len(ring)
    for i in range(n):
        faces.append([i, (i + 1) % n, n + (i + 1) % n, n + i])
    v2, f2 = fill_poly(back)
    base = len(verts)
    for (u, v) in v2:
        # interior cap verts: depth from nearest back ring vertex
        k = min(range(n), key=lambda j: (back[j][0] - u) ** 2 + (back[j][1] - v) ** 2)
        w = verts[n + k][AXES[axis]]
        verts.append(to3(axis, u, v, w))
    faces += [[base + i for i in f] for f in f2]
    o = mesh_obj(name, verts, faces, mat, parent or body, smooth=False)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    return o


def box(name, center, size, mat, bevel=0., seg=2, parent=None, rot=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=center)
    o = bpy.context.object
    o.name = name
    o.scale = size
    if rot:
        o.rotation_euler = rot
    with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if bevel:
        b = o.modifiers.new('bev', 'BEVEL')
        b.width = bevel
        b.segments = seg
        b.limit_method = 'NONE'
        wn = o.modifiers.new('wn', 'WEIGHTED_NORMAL')
        wn.keep_sharp = True
        apply_mods(o)
        for p in o.data.polygons:
            p.use_smooth = True
    o.data.materials.append(mat)
    if parent is not None:
        set_parent_keep(o, parent)
    return o


def cyl(name, center, r, depth, axis, mat, verts=24, parent=None, bevel=0., r2=None):
    if r2 is None:
        bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=depth, location=center)
    else:
        bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r, radius2=r2, depth=depth, location=center)
    o = bpy.context.object
    o.name = name
    if axis == 'x':
        o.rotation_euler = (0, math.pi / 2, 0)
    elif axis == 'y':
        o.rotation_euler = (math.pi / 2, 0, 0)
    elif isinstance(axis, tuple):
        o.rotation_euler = Vector((0, 0, 1)).rotation_difference(Vector(axis)).to_euler()
    with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    if bevel:
        b = o.modifiers.new('bev', 'BEVEL')
        b.width = bevel
        b.segments = 2
        b.limit_method = 'ANGLE'
        apply_mods(o)
    for p in o.data.polygons:
        p.use_smooth = len(p.vertices) == 4
    o.data.materials.append(mat)
    if parent is not None:
        set_parent_keep(o, parent)
    return o


def tube(name, pts, radius, mat, parent=None, res=6, bevel_res=1):
    cu = bpy.data.curves.new(name, 'CURVE')
    cu.dimensions = '3D'
    sp = cu.splines.new('POLY')
    sp.points.add(len(pts) - 1)
    for p, q in zip(sp.points, pts):
        p.co = (*q, 1)
    cu.bevel_depth = radius
    cu.bevel_resolution = bevel_res
    cu.use_fill_caps = True
    o = bpy.data.objects.new(name, cu)
    link(o)
    o.data.materials.append(mat)
    with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
        bpy.ops.object.convert(target='MESH')
    for p in o.data.polygons:
        p.use_smooth = True
    if parent is not None:
        set_parent_keep(o, parent)
    return o


def ribbon(name, pts, width, side, mat, thick=.002, parent=None):
    """Flat strap through pts; `side` = in-plane width direction (world)."""
    s = Vector(side).normalized() * width / 2
    verts, faces = [], []
    for p in pts:
        verts += [Vector(p) - s, Vector(p) + s]
    for i in range(len(pts) - 1):
        faces.append([2 * i, 2 * i + 2, 2 * i + 3, 2 * i + 1])
    o = mesh_obj(name, verts, faces, mat, parent or body)
    m = o.modifiers.new('t', 'SOLIDIFY')
    m.thickness = thick
    apply_mods(o)
    return o


def join(objs, name):
    objs = [o for o in objs if o is not None]
    a = objs[0]
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=a, object=a, selected_editable_objects=objs, selected_objects=objs):
            bpy.ops.object.join()
    a.name = name
    a.data.name = name
    return a


def mirror_x(o, name):
    c = mirrored_copy(o, name)
    return c


def place(o, matrix):
    o.data.transform(matrix)
    o.data.update()
    return o


PIVOT_KIDS = {'Door_FL': [], 'Door_FR': [], 'Hood': [], 'Trunk': [], 'FuelFlap': []}
PIVOT_KIDS['Door_FR'] += [door_r] + GLASS_PARTS.get('Glass_Door_FR', []) + GLASS_PARTS.get('Seal_DoorBelt_FR', [])
PIVOT_KIDS['Door_FL'] += [door_l] + GLASS_PARTS.get('Glass_Door_FL', []) + GLASS_PARTS.get('Seal_DoorBelt_FL', [])
PIVOT_KIDS['Hood'].append(hood_p)
PIVOT_KIDS['Trunk'].append(trunk_p)
PIVOT_KIDS['FuelFlap'].append(fuel_p)


def both(fn):
    """Call fn(side_sign, suffix) for right (+x) and left (-x)."""
    return [fn(1, 'R'), fn(-1, 'L')]


# ================================================================ EXTERIOR DETAIL
# cowl panel + parked wipers
cowl_poly = rounded_rect(-.72, -0.918, .72, -0.858, .02)
cowl = surface_patch('Cowl', cowl_poly, 'z', 1, -.0015, TRIM, cell=.04)
for sx_, x0 in ((1, -.62), (1, .04)):
    tube('Wiper_%s' % ('L' if x0 < 0 else 'R'),
         [(x0, -0.875, (surf_z(x0, -0.875, .87) or .87) + .012), (x0 + .56, -0.852, (surf_z(x0 + .56, -0.852, .87) or .87) + .012)],
         .006, GLOSSBLK, body, bevel_res=0)

# intake housings + diamond-mesh grilles
FRONT_HOLES = [('Main', INTAKE_MAIN), ('Slot', GRILLE_SLOT), ('SideR', INTAKE_SIDE),
               ('SideL', [(-u, v) for u, v in reversed(INTAKE_SIDE)])]
for nm, poly in FRONT_HOLES:
    cup('IntakeCup_' + nm, poly, 'y', -1, .010, .095, CAVITY)


def lattice_grille(name, poly, depth, cell=.032, bar=.0042):
    """Diamond lattice as thin flat quads (cheap): strips along the two diagonals."""
    us, vs = [p[0] for p in poly], [p[1] for p in poly]
    u0, u1, v0, v1 = min(us), max(us), min(vs), max(vs)
    grow = offset_poly(poly, .010)
    verts, faces = [], []
    span = (u1 - u0) + (v1 - v0)
    for sgn in (1, -1):
        k = -span
        while k < span:
            # line u = u0 + k + sgn * (v - v0) * 1.6
            seg, inside = [], []
            steps = 8
            for s in range(steps + 1):
                v = v0 - .01 + (v1 - v0 + .02) * s / steps
                u = (u0 + k + sgn * (v - v0) * 1.6) if sgn > 0 else (u1 - k + sgn * (v - v0) * 1.6)
                seg.append((u, v))
            run = []
            for (u, v) in seg:
                if point_in_poly((u, v), grow):
                    run.append((u, v))
            if len(run) >= 2:
                d = Vector((run[-1][0] - run[0][0], run[-1][1] - run[0][1])).normalized()
                n2 = Vector((-d.y, d.x)) * bar / 2
                base = len(verts)
                for (u, v) in run:
                    p = surf('y', u, v, -1)
                    y = (p.y if p else -2.2) + depth + (.003 if sgn < 0 else 0)
                    verts += [(u - n2.x, y, v - n2.y), (u + n2.x, y, v + n2.y)]
                for i in range(len(run) - 1):
                    faces.append([base + 2 * i, base + 2 * i + 2, base + 2 * i + 3, base + 2 * i + 1])
            k += cell
    return mesh_obj(name, verts, faces, GLOSSBLK, body)


GRILLES = [lattice_grille('Grille_' + nm, poly, .028) for nm, poly in FRONT_HOLES if nm != 'Slot']
# slot: horizontal satin blade + original chevron emblem (no text)
blade = surface_patch('Grille_Blade', rounded_rect(-.31, .512, .31, .525, .006), 'y', -1, .012, GLOSSBLK, cell=.03)


def chevron(name, center, scale, axis_out, mat, parent=None):
    pts = [(-1.0, .55), (-.62, .55), (0, -.10), (.62, .55), (1.0, .55), (0, -.62)]
    pts = [(u * scale, v * scale) for u, v in pts]
    o = prism(name, pts, 'y', -.0025, .0025)
    o.data.materials.append(mat)
    for p in o.data.polygons:
        p.use_smooth = False
    o.location = center
    if axis_out == 'up':
        o.rotation_euler = (-math.pi / 2, 0, 0)
    o.parent = parent or body
    return o


EMBLEM_F = chevron('Emblem_Front', (0, surf_y(0, .518, -1) - .002, .518), .030, 'y', CHROME)

# splitter, side skirts, diffuser, exhausts
front_edge = []
for k in range(-12, 13):
    x = .76 * k / 12
    y = surf_y(x, .215, -1)
    if y is None:
        y = -2.05
    front_edge.append((x, y - .028 + .05 * smoothstep(.6, 1, abs(k) / 12)))
splitter = prism('Splitter', front_edge[::-1] + [(-.70, -1.98), (.70, -1.98)], 'z', .132, .150)
splitter.data.materials.append(TRIM)
splitter.parent = body
bev = splitter.modifiers.new('b', 'BEVEL')
bev.width = .004
bev.segments = 2
apply_mods(splitter)

skirts = []
for s in (1, -1):
    sec = [(.62, .150), (.845, .150), (.872, .160), (.874, .176), (.850, .205), (.62, .21)]
    sec = [(u * s, v) for u, v in sec]
    if s < 0:
        sec = sec[::-1]
    o = prism('Skirt_' + ('R' if s > 0 else 'L'), sec, 'y', -0.975, 0.975)
    o.data.materials.append(TRIM)
    o.parent = body
    b = o.modifiers.new('b', 'BEVEL')
    b.width = .003
    b.segments = 2
    apply_mods(o)
    skirts.append(o)

diff_sec = [(1.74, .170), (2.204, .252), (2.204, .312), (2.14, .350), (1.74, .26)]
diffuser = prism('Diffuser', diff_sec, 'x', -.74, .74)
diffuser.data.materials.append(TRIM)
diffuser.parent = body
b = diffuser.modifiers.new('b', 'BEVEL')
b.width = .005
b.segments = 2
apply_mods(diffuser)
fins = []
for x in (0, -.30, .30, -.15, .15):
    f = prism('DiffFin', [(1.86, .1925), (2.205, .252), (2.205, .190), (1.98, .176)], 'x', x - .004, x + .004)
    f.data.materials.append(TRIM)
    fins.append(f)
exhaust = []
for x in (-.60, -.46, .46, .60):
    t = revolve('Tip', [(.034, -.06), (.036, .018), (.035, .024), (.031, .024), (.031, -.02)], 32, CHROME, uv=False, close=False)
    t.location = (x, 2.194, .283)
    t.rotation_euler = (-math.pi / 2, 0, 0)
    t.parent = body
    inner = cyl('TipInner', (x, 2.202, .283), .031, .004, 'y', CAVITY, 24)
    exhaust += [t, inner]
    for o in (t,):
        with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
            bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)

# reverse lamps in the diffuser face
REV = {}
for s, sfx in ((1, 'R'), (-1, 'L')):
    REV[sfx] = box('Lamp_Reverse_' + sfx, (s * .16, 2.2055, .290), (.12, .004, .016), L_REV, bevel=.0015, parent=body)

# wheel-arch liners + flat underbody
LINERS = []
for (y, front) in ((YF, True), (YR, False)):
    for s in (1, -1):
        xin = .63 if front else .64
        xout = (STATIONS[6][2] if front else STATIONS[15][2]) - .035
        r = ARCH_R - .006
        verts, faces = [], []
        N = 28
        for k in range(N + 1):
            a = math.radians(-12 + 204 * k / N)
            yy, zz = y + r * math.cos(a), ZW + .010 + r * math.sin(a)
            verts += [(s * xin, yy, zz), (s * xout, yy, zz)]
        for k in range(N):
            faces.append([2 * k, 2 * k + 2, 2 * k + 3, 2 * k + 1])
        # inner wall fan
        c0 = len(verts)
        verts.append((s * xin, y, ZW - .02))
        for k in range(N):
            faces.append([c0, 2 * k + 2, 2 * k])
        LINERS.append(mesh_obj('ArchLiner', verts, faces, CAVITY, body))
under = surface_patch('Underbody', rounded_rect(-.60, -2.10, .60, 1.82, .08), 'z', 1, 0, CAVITY, flat=.180)

# exterior mirrors (on the doors), flush handles
MIRRORS = {}
for s, sfx in ((1, 'R'), (-1, 'L')):
    ym, zm = -0.690, .975
    xs = surf_x(ym, .905, s) or .84 * s
    cage = Cage()
    # housing: ellipsoid-ish lattice in local frame then placed
    rings = [(-.050, .020), (-.040, .036), (-.015, .048), (.015, .050), (.035, .042), (.046, .028)]  # (y offset, scale)
    nseg = 10
    for i, (dy, sc) in enumerate(rings):
        for k in range(nseg):
            a = 2 * math.pi * k / nseg
            cage.v((i, k), (xs + s * (.105 + .095 * math.cos(a) * (sc / .050)), ym + dy, zm + .045 * math.sin(a) * (sc / .05) ** .6))
    for i in range(len(rings) - 1):
        for k in range(nseg):
            cage.quad([(i, k), (i, (k + 1) % nseg), (i + 1, (k + 1) % nseg), (i + 1, k)])
    cage.faces.append([cage.ids[(0, k)] for k in range(nseg)][::-1])
    cage.fmat.append(0)
    last = len(rings) - 1
    cage.faces.append([cage.ids[(last, k)] for k in range(nseg)])
    cage.fmat.append(1)
    h = cage.build('Mirror_' + sfx, [PAINT, GLOSSBLK], mirror=False, levels=2)
    apply_mods(h)
    h.parent = body
    glass = surface_patch('MirrorGlass_' + sfx, [(xs + s * (.105 + .085 * math.cos(a)), zm + .036 * math.sin(a)) for a in [2 * math.pi * k / 24 for k in range(24)]][:: (1 if s > 0 else -1)],
                          'y', 1, 0, CHROME, flat=ym + .047)
    stalk = box('MirrorStalk_' + sfx, (xs + s * .045, ym + .005, zm - .038), (.10, .045, .034), TRIM, bevel=.008, parent=body)
    MIRRORS[sfx] = [h, glass, stalk]
    hx = surf_x(.11, .875, s) or .86 * s
    handle = prism('Handle_' + sfx, rounded_rect(.03, .866, .19, .886, .009), 'x', -0.004, .004)
    handle.location = (hx - s * .001, 0, 0)
    handle.data.materials.append(CHROME)
    handle.parent = body
    for p in handle.data.polygons:
        p.use_smooth = False
    with bpy.context.temp_override(active_object=handle, object=handle, selected_editable_objects=[handle], selected_objects=[handle]):
        bpy.ops.object.transform_apply(location=True, rotation=False, scale=False)
    door_key = 'Door_F' + sfx
    PIVOT_KIDS[door_key] += [h, glass, stalk, handle]

# ================================================================ LAMPS
# Headlamps: gloss-black housing cup behind the clear lens, chrome-bezel projectors with
# lit emitters (Lamp_Head_*), DRL light-guide along the top, amber indicator strip.
LAMP_OBJS = {}


def band(top, thick):
    return list(top) + [(u, v - thick) for u, v in reversed(top)]


for s, sfx, ind in ((1, 'R', 'FR'), (-1, 'L', 'FL')):
    hp = HEAD_POLY if s > 0 else [(-u, v) for u, v in reversed(HEAD_POLY)]
    cup('HeadHousing_' + sfx, hp, 'y', -1, .004, .075, GLOSSBLK, shrink=.94)
    drl_top = [(s * u, v) for u, v in ((.445, .627), (.52, .6315), (.60, .6355), (.70, .6375), (.78, .6345), (.84, .628), (.866, .622))]
    drl = band(drl_top, .0065)
    if s < 0:
        drl = drl[::-1]
    emit = [surface_patch('drl', drl, 'y', -1, .010, L_HEAD)]
    bezels = []
    for px, pz in ((.505, .603), (.600, .604)):
        py = surf_y(s * px, pz, -1) + .024
        bez = revolve('Projector', [(.0235, -.030), (.0235, .000), (.0205, .004), (.0170, .002), (.0150, -.006)], 32, CHROME, uv=False)
        lensd = revolve('ProjLens', [(.0, .0035), (.008, .0030), (.0150, .0005)], 24, LENS, uv=False)
        em = revolve('ProjEmit', [(.0, -.006), (.0150, -.006)], 24, L_HEAD, uv=False)
        for o in (bez, lensd, em):
            o.location = (s * px, py, pz)
            o.rotation_euler = (math.pi / 2, 0, 0)   # local +z -> world -y (forward)
            with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
                bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        bezels += [bez, lensd]
        emit.append(em)
    for o in emit:
        set_mat(o, L_HEAD)
    LAMP_OBJS['Lamp_Head_' + sfx] = join(emit, 'Lamp_Head_' + sfx)
    join(bezels, 'Projectors_' + sfx).parent = body
    it = [(s * u, v) for u, v in ((.735, .6045), (.80, .6085), (.852, .6155), (.870, .6215))]
    ib = band(it, .0055)
    if s < 0:
        ib = ib[::-1]
    LAMP_OBJS['Lamp_Indicator_' + ind] = surface_patch('Lamp_Indicator_' + ind, ib, 'y', -1, .009, L_IND)

# Tail bar: full-width red lens, gloss housing, three LED rows per side.
cup('TailHousing', TAIL_BAR, 'y', 1, .004, .060, GLOSSBLK, shrink=.96)
for s, sfx, ind in ((1, 'R', 'RR'), (-1, 'L', 'RL')):
    def strip(u0, u1, v0, v1):
        pts = rounded_rect(min(s * u0, s * u1), v0, max(s * u0, s * u1), v1, .002, seg=2)
        return pts
    LAMP_OBJS['Lamp_Tail_' + sfx] = join([
        surface_patch('Lamp_Tail_' + sfx, strip(.012, .885, .824, .8295), 'y', 1, .012, L_TAIL, cell=.06),
        surface_patch('TailLow', strip(.30, .885, .781, .7855), 'y', 1, .012, L_TAIL, cell=.06)], 'Lamp_Tail_' + sfx)
    LAMP_OBJS['Lamp_Brake_' + sfx] = surface_patch('Lamp_Brake_' + sfx, strip(.20, .715, .797, .810), 'y', 1, .012, L_BRAKE, cell=.06)
    LAMP_OBJS['Lamp_Indicator_' + ind] = surface_patch('Lamp_Indicator_' + ind, strip(.735, .884, .797, .810), 'y', 1, .012, L_IND, cell=.06)
for nm, o in REV.items():
    LAMP_OBJS['Lamp_Reverse_' + nm] = o
for nm, o in LAMP_OBJS.items():
    o.name = nm
    o.data.name = nm
    o.parent = body
# rear: blank plate holder (no plate text), gloss-black lower valance, side reflectors
surface_patch('PlateHolder', rounded_rect(-.265, .505, .265, .625, .014), 'y', 1, 0, GLOSSBLK, cell=.03,
              flat=surf_y(0, .565, 1) + .005)
surface_patch('RearValance', rounded_rect(-.70, .392, .70, .452, .025), 'y', 1, -.0025, GLOSSBLK, cell=.025)
for s_ in (1, -1):
    surface_patch('Reflector', rounded_rect(min(s_ * .60, s_ * .70), .468, max(s_ * .60, s_ * .70), .482, .006),
                  'y', 1, -.002, LENS_RED, cell=.02)
EMBLEM_R = chevron('Emblem_Rear', (0, surf_y(0, .875, 1) + .0015, .875), .028, 'y', CHROME)
PIVOT_KIDS['Trunk'].append(EMBLEM_R)

if STAGE == 'details':
    dev_stage_exit('details')

# ================================================================ ENGINE BAY (under the hood)
BAY = []
bay_top = rounded_rect(-.675, -2.215, .675, -0.905, .09, seg=4)
bay_bot = rounded_rect(-.56, -2.10, .56, -0.98, .07, seg=4)


def tub(name, top_poly, bot_poly, z_bot, top_z, mats, parent=None):
    """Lined well: rim follows top_z(x, y); walls to a flat floor (slot 0 walls, slot 1 floor)."""
    n = len(top_poly)
    assert n == len(bot_poly)
    verts = [(u, v, top_z(u, v)) for u, v in top_poly] + [(u, v, z_bot) for u, v in bot_poly]
    faces = [[i, (i + 1) % n, n + (i + 1) % n, n + i] for i in range(n)]
    v2, f2 = fill_poly(bot_poly, .12)
    base = len(verts)
    verts += [(u, v, z_bot) for u, v in v2]
    faces += [[base + i for i in f] for f in f2]
    o = mesh_obj(name, verts, faces, None, parent or body, smooth=False)
    for m in mats:
        o.data.materials.append(m)
    for p in o.data.polygons:
        p.material_index = 1 if p.index >= n else 0
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(o.data)
    bm.free()
    return o


BAY.append(tub('EngineBay', bay_top, bay_bot, .36, lambda x, y: surf_z(x, y, .70) - .022, [TRIM, CAVITY]))
# engine: block, cam covers, central cover with original chevron, plenum, air box
BAY.append(box('EngineBlock', (0, -1.56, .47), (.50, .66, .22), CAST, bevel=.02))
for s in (1, -1):
    BAY.append(box('CamCover', (s * .155, -1.56, .615), (.15, .64, .07), GLOSSBLK, bevel=.018, seg=3))
    for k in range(4):
        BAY.append(cyl('CoilPack', (s * .155, -1.80 + k * .16, .655), .016, .03, 'z', TRIM, 12))
BAY.append(box('EngineCover', (0, -1.50, .665), (.17, .46, .05), GLOSSBLK, bevel=.02, seg=3))
EMB_BAY = chevron('Emblem_Engine', (0, -1.36, .692), .024, 'up', CHROME)
BAY.append(EMB_BAY)
BAY.append(cyl('Plenum', (0, -1.90, .60), .062, .30, 'x', CAST, 24, bevel=.004))
BAY.append(cyl('AirBox', (.43, -1.88, .55), .085, .24, 'y', TRIM, 24, bevel=.006))
BAY.append(cyl('Intake', (.25, -1.98, .60), .035, .30, (1, .3, 0), TRIM, 16))
# strut towers + brace
for s in (1, -1):
    BAY.append(cyl('StrutTower', (s * .565, YF, .53), .064, .30, 'z', PAINT, 24, bevel=.006))
    BAY.append(cyl('StrutTop', (s * .565, YF, .686), .030, .016, 'z', CAST, 6))
# reservoirs (translucent plastic) with orange caps, battery
for (x, y, r, h) in ((-.43, -1.92, .055, .13), (.45, -1.10, .040, .09), (-.47, -1.08, .035, .08)):
    BAY.append(cyl('Reservoir', (x, y, .44 + h / 2), r, h, 'z', LENS, 20))
    BAY.append(cyl('ResCap', (x, y, .44 + h + .010), r * .55, .02, 'z', CALIPER, 16))
BAY.append(box('Battery', (-.42, -1.60, .52), (.18, .26, .17), TRIM, bevel=.008))
for dy, mt in ((-.07, CHROME), (.07, CALIPER)):
    BAY.append(cyl('Terminal', (-.42, -1.60 + dy, .615), .012, .02, 'z', mt, 10))
BAY.append(box('RadiatorTop', (0, -2.13, .555), (1.00, .07, .03), TRIM, bevel=.006))
BAY.append(box('Radiator', (0, -2.13, .40), (.98, .035, .28), CAVITY))
BAY.append(box('BayFirewallTrim', (0, -0.95, .66), (1.10, .04, .10), TRIM, bevel=.008))
# hood liner (insulation pad) moves with the hood
hood_liner = surface_patch('HoodLiner', offset_poly(rounded_rect(-.640, -2.245, .640, -.925, (.075, .075, .03, .03)), -.045),
                           'z', 1, .024, CARPET, cell=.12)
PIVOT_KIDS['Hood'].append(hood_liner)

# ================================================================ TRUNK (lined luggage well)
CARGO_Y0, CARGO_Y1 = 1.40, 2.10
CARGO_Z0, CARGO_H, CARGO_W = .48, .40, 1.00
t_top = rounded_rect(-.69, 1.38, .69, 2.155, (.04, .04, .07, .07), seg=4)
t_bot = rounded_rect(-.58, 1.40, .58, 2.11, (.04, .04, .06, .06), seg=4)


def trunk_rim(x, y):
    if y < 1.615:
        return .952
    return (surf_z(x, y, .94) or .94) - .024


TRUNK = [tub('TrunkWell', t_top, t_bot, CARGO_Z0 - .012, trunk_rim, [CARPET, CARPET])]
TRUNK.append(box('ParcelShelf', (0, 1.47, .958), (1.30, .22, .014), CARPET, bevel=.004))
TRUNK.append(box('TrunkLatch', (0, 2.13, .905), (.09, .035, .04), CAST, bevel=.004))
TRUNK.append(box('TrunkSillPlate', (0, 2.10, .935), (1.10, .05, .01), CAST, bevel=.003))
TRUNK.append(box('BootLamp', (.42, 2.04, .925), (.07, .025, .016), LENS, bevel=.003))
TRUNK.append(box('FloorBoardEdge', (0, 1.755, CARGO_Z0 - .004), (1.10, .64, .012), CARPET, bevel=.004))
lid_liner = surface_patch('TrunkLidLiner', offset_poly(rounded_rect(-.662, 1.602, .662, 2.17, .05), -.04),
                          'z', 1, .026, CARPET, cell=.12)
striker = box('TrunkStriker', (0, 2.12, .93), (.05, .02, .03), CHROME, bevel=.003)
TRUNK_HINGE_Y, TRUNK_HINGE_Z = 1.600, (surf_z(0, 1.60, .98) or .98) - .040
goosenecks = []
for s in (1, -1):
    x = s * .60
    zl = (surf_z(x, 1.72, .95) or .95) - .03
    pts = [(x, 1.80, zl), (x, 1.66, zl + .002), (x, 1.58, TRUNK_HINGE_Z - .02), (x, 1.53, TRUNK_HINGE_Z - .07),
           (x, 1.50, TRUNK_HINGE_Z - .12)]
    goosenecks.append(tube('Gooseneck', pts, .009, CAST, bevel_res=1))
PIVOT_KIDS['Trunk'] += [lid_liner, striker] + goosenecks

cargo = empty('Cargo', (0, (CARGO_Y0 + CARGO_Y1) / 2, CARGO_Z0), body)
cv = box('CargoVolume', (0, (CARGO_Y0 + CARGO_Y1) / 2, CARGO_Z0 + CARGO_H / 2),
         (CARGO_W, CARGO_Y1 - CARGO_Y0, CARGO_H), CARGO_MAT)
cv.parent = cargo
cv.matrix_parent_inverse = cargo.matrix_world.inverted()
cv.hide_render = True
cv.display_type = 'WIRE'

# ================================================================ INTERIOR
INT = []
INT.append(box('FloorPan', (0, .22, .205), (1.36, 2.30, .03), CARPET))
INT.append(box('Toeboard', (0, -0.90, .32), (1.30, .05, .26), CARPET, rot=(math.radians(-35), 0, 0)))
INT.append(box('Firewall', (0, -0.955, .62), (1.36, .03, .40), CARPET))
for s in (1, -1):
    INT.append(box('Sill', (s * .735, -0.27, .29), (.16, 1.20, .17), TRIM, bevel=.012))
    INT.append(box('KickPanel', (s * .70, -0.86, .48), (.07, .14, .50), INTERIOR, bevel=.01))
    INT.append(box('RearFloorHump', (s * .55, 1.20, .36), (.22, .40, .30), CARPET, bevel=.03))
INT.append(box('RearBulkhead', (0, 1.385, .70), (1.30, .03, .50), CARPET))
# transmission tunnel + console with shifter
INT.append(box('Tunnel', (0, -0.25, .30), (.26, 1.30, .18), CARPET, bevel=.04, seg=3))
INT.append(box('Console', (0, -0.18, .45), (.22, .78, .14), INTERIOR, bevel=.025, seg=3))
INT.append(box('ConsoleTop', (0, -0.22, .522), (.17, .42, .008), GLOSSBLK, bevel=.003))
INT.append(box('Armrest', (0, .20, .55), (.20, .28, .07), LEATHER, bevel=.03, seg=3))
INT.append(cyl('Shifter', (0, -0.22, .565), .010, .08, 'z', CHROME, 12))
bpy.ops.mesh.primitive_uv_sphere_add(segments=16, ring_count=8, radius=.026, location=(0, -0.22, .615))
knob = bpy.context.object
knob.scale = (1, 1.15, .9)
knob.data.materials.append(LEATHER)
INT.append(knob)
INT.append(box('ShiftBoot', (0, -0.22, .535), (.07, .07, .025), LEATHER, bevel=.012))

# dashboard: swept section across the car, soft-touch with bevels
dash_sec = [(-0.822, .858), (-0.70, .897), (-0.575, .905), (-0.515, .885), (-0.488, .835), (-0.495, .725),
            (-0.545, .600), (-0.64, .505), (-0.80, .470), (-0.86, .60)]
dash = prism('Dashboard', dash_sec, 'x', -.715, .715)
dash.data.materials.append(INTERIOR)
dash.parent = body
b = dash.modifiers.new('b', 'BEVEL')
b.width = .018
b.segments = 3
wn = dash.modifiers.new('wn', 'WEIGHTED_NORMAL')
apply_mods(dash)
for p in dash.data.polygons:
    p.use_smooth = True
INT.append(dash)
DRV = -0.375   # driver centreline x (left-hand drive, driver at -x)
INT.append(box('Binnacle', (DRV, -0.545, .905), (.38, .13, .045), GLOSSBLK, bevel=.018, seg=3, rot=(math.radians(-8), 0, 0)))
INT.append(box('DashTrimStrip', (0, -0.50, .86), (1.40, .012, .016), CHROME, bevel=.003))
for x in (-.62, -.15, .15, .62):
    INT.append(box('Vent', (x, -0.494, .80), (.11, .02, .045), GLOSSBLK, bevel=.006))
    for k in range(3):
        INT.append(box('VentVane', (x, -0.486, .785 + k * .014), (.10, .006, .003), CHROME))


def screen_quad(name, center, w, h, tilt, uv_rect):
    c = Vector(center)
    rx = Vector((1, 0, 0)) * w / 2
    up = Vector((0, -math.sin(tilt), math.cos(tilt))) * h / 2
    verts = [c - rx - up, c + rx - up, c + rx + up, c - rx + up]
    o = mesh_obj(name, verts, [[0, 1, 2, 3]], SCREEN, body)
    uvl = o.data.uv_layers.new(name='UVMap')
    u0, v0, u1, v1 = uv_rect
    for li, uv in zip(o.data.polygons[0].loop_indices, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
        uvl.data[li].uv = uv
    # face toward the occupants (+y)
    if o.data.polygons[0].normal.y < 0:
        o.data.flip_normals()
    return o


INT.append(screen_quad('Display_Cluster', (DRV, -0.503, .852), .30, .068, math.radians(-14), (0, 0, .62, 1)))
INT.append(screen_quad('Display_Centre', (0, -0.478, .775), .24, .125, math.radians(-12), (.62, 0, 1, 1)))
INT.append(box('ScreenBezel', (0, -0.484, .775), (.255, .010, .14), GLOSSBLK, bevel=.004, rot=(math.radians(-12), 0, 0)))

# steering wheel + column
sw_c = Vector((DRV, -0.385, .735))
sw_rot = Matrix.Rotation(math.radians(-68), 4, 'X')
bpy.ops.mesh.primitive_torus_add(major_radius=.178, minor_radius=.0165, major_segments=48, minor_segments=10)
rim = bpy.context.object
rim.data.materials.append(LEATHER)
sw_parts = [rim]
for a in (0, math.pi, -math.pi / 2):
    sp = box('Spoke', (0, 0, 0), (.15, .028, .012), TRIM, bevel=.005)
    sp.data.transform(Matrix.Rotation(a, 4, 'Z') @ Matrix.Translation((.09, 0, 0)))
    sw_parts.append(sp)
hub = cyl('SWHub', (0, 0, -.012), .055, .04, 'z', TRIM, 24, bevel=.008)
sw_parts.append(hub)
emb = chevron('SWEmblem', (0, 0, .010), .018, 'up', CHROME)
emb.parent = None
emb.data.transform(Matrix.Translation((0, 0, .010)) @ Matrix.Rotation(math.pi / 2, 4, 'X'))
emb.location = (0, 0, 0)
emb.rotation_euler = (0, 0, 0)
sw_parts.append(emb)
for k in (-1, 1):
    pad = box('Paddle', (k * .135, 0, -.035), (.05, .07, .006), CAST, bevel=.002)
    sw_parts.append(pad)
for o in sw_parts:
    o.parent = None
    o.matrix_world = Matrix.Identity(4)
    o.data.transform(Matrix.Translation(sw_c) @ sw_rot)
steering = join(sw_parts, 'SteeringWheel')
steering.parent = body
for p in steering.data.polygons:
    p.use_smooth = True
INT.append(steering)
col_dir = (sw_rot @ Vector((0, 0, -1))).normalized()
INT.append(tube('SteeringColumn', [tuple(sw_c + col_dir * .03), tuple(sw_c + col_dir * .20)], .032, TRIM, bevel_res=2))
# pedals (auto: brake + throttle) and a dead pedal
for (x, w, h, z) in ((DRV + .05, .10, .07, .33), (DRV + .16, .05, .14, .31), (DRV - .14, .07, .15, .30)):
    INT.append(box('Pedal', (x, -0.80, z), (w, .012, h), CAST, bevel=.003, rot=(math.radians(-30), 0, 0)))


# seats
def sport_seat(name, hx, hy, hz, scale=1.0, rear=False):
    """Bucket seat built around its H-point; leather with orange stitching."""
    parts = []
    k = scale
    rec = math.radians(26 if rear else 22)
    M = Matrix.Translation((hx, hy, hz))
    cushion_rot = Matrix.Rotation(math.radians(-9), 4, 'X')
    back_rot = Matrix.Rotation(-rec, 4, 'X')   # lean back toward +y

    def part(nm, c, s, mat, bev, rot, seg=3):
        o = box(nm, (0, 0, 0), s, mat, bevel=bev, seg=seg)
        o.data.transform(M @ rot @ Matrix.Translation(c))
        parts.append(o)
        return o
    # cushion (forward = -y), centre insert slightly lower than bolsters
    part('Cushion', (0, -.18 * k, -.075), (.36 * k, .44 * k, .08), LEATHER, .03, cushion_rot)
    for s in (1, -1):
        part('CushBolster', (s * .205 * k, -.18 * k, -.055), (.08 * k, .46 * k, .11), LEATHER, .035, cushion_rot)
    part('SeatBase', (0, -.16 * k, -.16), (.44 * k, .46 * k, .08), TRIM, .02, cushion_rot)
    # backrest
    bh = (.50 if rear else .62) * k
    part('Back', (0, .07, bh / 2 + .02), (.36 * k, .08, bh), LEATHER, .03, back_rot)
    for s in (1, -1):
        part('BackBolster', (s * .205 * k, .055, bh * .40 + .02), (.085 * k, .13, bh * .72), LEATHER, .035, back_rot)
    part('BackShell', (0, .125, bh / 2 + .03), (.47 * k, .04, bh + .03), TRIM, .02, back_rot)
    if not rear:
        part('Headrest', (0, .085, bh + .13), (.27, .09, .20), LEATHER, .04, back_rot)
    # stitching: orange double lines along the centre insert
    for s in (1, -1):
        x = s * .14 * k
        for dx in (-.004, .004):
            pts = [(x + dx, -.38 * k, -.033), (x + dx, .02, -.033)]
            t = tube('Stitch', [tuple(M @ cushion_rot @ Vector(p)) for p in pts], .0013, CALIPER, bevel_res=0)
            parts.append(t)
            pts = [(x + dx, .028, .06), (x + dx, .028, bh - .02)]
            t = tube('Stitch', [tuple(M @ back_rot @ Vector(p)) for p in pts], .0013, CALIPER, bevel_res=0)
            parts.append(t)
    o = join(parts, name)
    o.parent = body
    for p in o.data.polygons:
        p.use_smooth = True
    return o


SEATS = {}
H_FRONT = (.375, 0.10, .385)
H_REAR = (.355, 0.98, .405)
for s, sid in ((-1, 'driver'), (1, 'front-passenger')):
    INT.append(sport_seat('Seat_Front_' + ('L' if s < 0 else 'R'), s * H_FRONT[0], H_FRONT[1], H_FRONT[2]))
    SEATS[sid] = (s * H_FRONT[0], H_FRONT[1], H_FRONT[2])
for s, sid in ((-1, 'rear-left'), (1, 'rear-right')):
    INT.append(sport_seat('Seat_Rear_' + ('L' if s < 0 else 'R'), s * H_REAR[0], H_REAR[1], H_REAR[2], .9, rear=True))
    SEATS[sid] = (s * H_REAR[0], H_REAR[1], H_REAR[2])
for sid, p in SEATS.items():
    empty('Seat_' + sid, p, body)

# belts (hanging at the quarter trim) + buckles
for s in (1, -1):
    INT.append(ribbon('Belt', [(s * .705, .40, 1.03), (s * .712, .39, .80), (s * .700, .37, .45), (s * .67, .34, .30)],
                      .046, (0, 1, 0), TRIM))
    INT.append(box('BeltAnchor', (s * .702, .40, 1.04), (.012, .06, .05), CAST, bevel=.004))
    INT.append(box('Buckle', (s * .145, .20, .46), (.03, .025, .07), CAST, bevel=.006))
    INT.append(ribbon('RearBelt', [(s * .64, 1.30, .96), (s * .60, 1.25, .70), (s * .58, 1.18, .45)], .044, (0, 1, 0), TRIM))

# rear quarter trims (behind the doors, follow the body side)
def skin_inner_x(y0, y1, z, s, inset):
    """Inner face of the body side between y0..y1 (narrowest section) so trims never poke through."""
    xs = [abs(surf_x(y0 + (y1 - y0) * k / 10, z, s) or .86) for k in range(11)]
    return s * (min(xs) - inset)


for s in (1, -1):
    sec = [(skin_inner_x(.30, .99, z, s, .028), z) for z in (.24, .45, .65, .82, .935)]
    inner = [(s * .64, .935), (s * .66, .70), (s * .63, .24)]
    poly = sec + inner
    if s < 0:
        poly = poly[::-1]
    upper = [(skin_inner_x(.95, 1.40, z, s, .028), z) for z in (.64, .82, .935)] + [(s * .64, .935), (s * .66, .64)]
    if s < 0:
        upper = upper[::-1]
    for pl, y0, y1 in ((poly, .338, .965), (upper, .965, 1.36)):
        o = prism('QuarterTrim', pl, 'y', y0, y1)
        o.data.materials.append(INTERIOR)
        o.parent = body
        bv = o.modifiers.new('b', 'BEVEL')
        bv.width = .010
        bv.segments = 2
        apply_mods(o)
        INT.append(o)
    # door-opening jamb (B-post face, painted)
    jam = []
    for z in (.27, .50, .70, .90):
        x = (surf_x(.33, z, s) or s * .86)
        jam.append((x - s * .004, z))
    jp = jam + [(s * .63, .90), (s * .63, .27)]
    if s < 0:
        jp = jp[::-1]
    o = prism('BJamb', jp, 'y', .318, .338)
    o.data.materials.append(PAINT)
    o.parent = body
    INT.append(o)

# door cards (move with the doors)
for s, sfx in ((1, 'R'), (-1, 'L')):
    sec = []
    for z in (.37, .55, .75, .90):
        x = (surf_x(-0.25, z, s) or s * .86)
        sec.append((x - s * .030, z))
    poly = sec + [(s * .765, .945), (s * .735, .90), (s * .725, .37)]
    if s < 0:
        poly = poly[::-1]
    card = prism('DoorCard_' + sfx, poly, 'y', -0.795, 0.280)
    card.data.materials.append(INTERIOR)
    bv = card.modifiers.new('b', 'BEVEL')
    bv.width = .010
    bv.segments = 2
    apply_mods(card)
    kids = [card]
    kids.append(box('DoorArmrest_' + sfx, (s * .715, -0.20, .62), (.06, .52, .05), LEATHER, bevel=.018))
    kids.append(box('DoorPull_' + sfx, (s * .705, -0.06, .70), (.03, .16, .025), CAST, bevel=.008))
    kids.append(box('DoorSwitches_' + sfx, (s * .712, -0.40, .655), (.05, .12, .015), GLOSSBLK, bevel=.004))
    kids.append(cyl('DoorSpeaker_' + sfx, (s * .722, -0.58, .47), .07, .01, 'x', CAVITY, 32))
    kids.append(box('DoorTrimInsert_' + sfx, (s * .728, -0.25, .78), (.012, .80, .05), LEATHER, bevel=.004))
    for o in kids:
        if o.parent is None:
            o.parent = body
    PIVOT_KIDS['Door_F' + sfx] += kids

# headliner: inner skin of the roof (solidify, soft-touch inside)
gh.data.materials.append(INTERIOR)
sm = gh.modifiers.new('liner', 'SOLIDIFY')
sm.thickness = .012
sm.offset = -1
sm.material_offset = 1
sm.material_offset_rim = 1
apply_mods(gh)
# rear-view mirror + sun visors
INT.append(box('RearViewMirror', (0, -0.345, 1.155), (.22, .03, .062), GLOSSBLK, bevel=.012, rot=(math.radians(10), 0, 0)))
INT.append(box('RearViewGlass', (0, -0.329, 1.155), (.20, .004, .050), CHROME, bevel=.004, rot=(math.radians(10), 0, 0)))
INT.append(cyl('MirrorStem', (0, -0.36, 1.19), .007, .06, 'z', TRIM, 8))
for s in (1, -1):
    INT.append(box('SunVisor', (s * .33, -0.22, 1.225), (.33, .15, .014), INTERIOR, bevel=.006, rot=(math.radians(14), 0, 0)))

# ================================================================ PIVOTS + OPENING CLIPS
PARTS = {}


def pivot(node, key, kind, side, loc, axis, angle, seconds):
    p = empty(node, loc, body)
    for o in PIVOT_KIDS[node]:
        set_parent_keep(o, p)
    p.rotation_mode = 'XYZ'
    comp = 2 if axis == 'Z' else 0
    p['vehicle_part'] = key
    p['open_angle_rad'] = angle
    p.rotation_euler[comp] = 0
    p.keyframe_insert(data_path='rotation_euler', index=comp, frame=1)
    p.rotation_euler[comp] = angle
    p.keyframe_insert(data_path='rotation_euler', index=comp, frame=31)
    p.animation_data.action.name = 'Open_' + node
    p.rotation_euler[comp] = 0
    w = Vector(loc)
    PARTS[key] = {'node': node, 'kind': kind, 'side': side, 'pivot': [round(w.x, 4), round(w.z, 4), round(-w.y, 4)],
                  'axis': [0, 1, 0] if axis == 'Z' else [1, 0, 0], 'openAngleRad': angle,
                  'openSeconds': seconds, 'lockable': kind != 'hood'}
    return p


hx_r = (surf_x(-0.80, .60, 1) or .87) - .025
pivot('Door_FL', 'door_fl', 'door', 'left', (-hx_r, -0.80, .60), 'Z', 1.18, .75)
pivot('Door_FR', 'door_fr', 'door', 'right', (hx_r, -0.80, .60), 'Z', -1.18, .75)
pivot('Hood', 'hood', 'hood', 'front', (0, -0.95, (surf_z(0, -0.95, .84) or .84) - .03), 'X', -1.10, .9)
pivot('Trunk', 'trunk', 'trunk', 'rear', (0, TRUNK_HINGE_Y, TRUNK_HINGE_Z), 'X', 1.18, .9)
fx_ = (surf_x(1.737, .785, 1) or .95) - .004
pivot('FuelFlap', 'fuel_flap', 'fuel_flap', 'right', (fx_, 1.737, .785), 'Z', -1.40, .4)
PARTS['fuel_flap']['lockable'] = False
scene.frame_start, scene.frame_end = 1, 31
scene.frame_set(1)

if STAGE == 'interior':
    dev_stage_exit('interior')

# ================================================================ FINISH: hierarchy + textures
bpy.context.view_layer.update()
remove(shell_ref)
PROTO_NAMES = {o.name for o in WHEEL_PROTO.values()}
for o in list(scene.collection.objects):
    if o.parent is None and o is not root and o.name not in PROTO_NAMES:
        set_parent_keep(o, body)


def hierarchy(o):
    out = [o]
    for c in o.children:
        out += hierarchy(c)
    return out


def np_image(name, arr, non_color=False):
    """arr: (h, w, 4) float array, row 0 = bottom -> packed Blender image."""
    import numpy as np
    h, w = arr.shape[:2]
    img = bpy.data.images.new(name, w, h, alpha=True)
    if non_color:
        img.colorspace_settings.name = 'Non-Color'
    img.pixels.foreach_set(np.ascontiguousarray(arr, dtype=np.float32).ravel())
    img.file_format = 'PNG'
    img.pack()
    return img


def height_to_normal(hmap, strength):
    import numpy as np
    gx = (np.roll(hmap, -1, 1) - np.roll(hmap, 1, 1)) * .5 * strength
    gy = (np.roll(hmap, -1, 0) - np.roll(hmap, 1, 0)) * .5 * strength
    n = np.dstack((-gx, -gy, np.ones_like(hmap)))
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    out = np.ones(hmap.shape + (4,), np.float32)
    out[..., :3] = n * .5 + .5
    return out


def flake_normal(size=512, cell=2, tilt=.22, seed=7):
    """Metallic flake: per-cell random micro-tilts (tileable)."""
    import numpy as np
    rng = np.random.default_rng(seed)
    c = size // cell
    t = rng.normal(0, tilt, (c, c, 2))
    t = np.repeat(np.repeat(t, cell, 0), cell, 1)
    n = np.dstack((t[..., 0], t[..., 1], np.ones((size, size))))
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    out = np.ones((size, size, 4), np.float32)
    out[..., :3] = n * .5 + .5
    return out


# 5x7 bitmap glyphs for the original sidewall legend (rows top -> bottom)
GLYPHS = {
    'A': '01110100011000111111100011000110001', 'B': '11110100011000111110100011000111110',
    'C': '01110100011000010000100001000101110', 'D': '11110100011000110001100011000111110',
    'E': '11111100001000011110100001000011111', 'I': '01110001000010000100001000010001110',
    'M': '10001110111010110101100011000110001', 'N': '10001110011010110011100011000110001',
    'O': '01110100011000110001100011000101110', 'P': '11110100011000111110100001000010000',
    'R': '11110100011000111110101001001010001', 'S': '01111100001000001110000010000111110',
    'T': '11111001000010000100001000010000100', 'V': '10001100011000110001100010101000100',
    'U': '10001100011000110001100011000101110', 'L': '10000100001000010000100001000011111',
    'Y': '10001100010101000100001000010000100', 'W': '10001100011000110101101011101110001',
    '0': '01110100011001110101110011000101110', '1': '00100011000010000100001000010001110',
    '2': '01110100010000100010001000100011111', '3': '11110000010000101110000010000111110',
    '5': '11111100001111000001000011000101110', '6': '00110010001000011110100011000101110',
    '9': '01110100011000101111000010001001100', '/': '00001000010001000100010001000010000',
    '-': '00000000000000011111000000000000000', ' ': '0' * 35,
}


def stamp_text(hmap, text, u0, v0, px, height=1.0):
    """Raised bitmap text along +u from pixel (u0, v0) (v0 = baseline row), glyph pixel size px."""
    w = hmap.shape[1]
    x = u0
    for ch in text:
        g = GLYPHS.get(ch, GLYPHS[' '])
        for r in range(7):
            for col in range(5):
                if g[r * 5 + col] == '1':
                    y0 = v0 + (6 - r) * px
                    x0 = (x + col * px) % w
                    hmap[y0:y0 + px, x0:x0 + px] = height
        x += 6 * px


def tire_normal(width_px=2048, height_px=512):
    """Tread blocks + sidewall legend in the revolve UV space (u around, v along profile)."""
    import numpy as np
    prof = tire_profile(TIRE_W_F)
    L = [0.]
    for j in range(1, len(prof)):
        L.append(L[-1] + math.dist(prof[j], prof[j - 1]))
    v_of = [x / L[-1] for x in L]
    tread0, tread1 = v_of[7], v_of[len(prof) - 8]      # 7 sidewall stations each side
    outer0 = v_of[len(prof) - 7]
    h = np.zeros((height_px, width_px), np.float32)
    vv = (np.arange(height_px) + .5) / height_px
    uu = (np.arange(width_px) + .5) / width_px
    U, V = np.meshgrid(uu, vv)
    tread = (V > tread0) & (V < tread1)
    f = (V - tread0) / (tread1 - tread0)
    pitches = 72
    phase = (U * pitches + .35 * np.abs(f - .5) * 2 + np.where(f > .5, .5, 0)) % 1.0
    lateral = (phase < .07) & ((f < .17) | (f > .83) | ((f > .38) & (f < .62)))
    sipes = ((U * pitches * 2 + f * .6) % 1.0 < .03) & (f > .2) & (f < .8)
    h[tread] = 1.0
    h[tread & lateral] = 0.
    h[tread & sipes] = .45
    side = V > outer0 + .006
    h[side] = .5 + .04 * np.sin(U[side] * 2 * math.pi * 360)
    inner = V < tread0 - .006
    h[inner] = .5 + .04 * np.sin(U[inner] * 2 * math.pi * 360)
    # legend on the outer sidewall (v increases toward the bead on the outer side)
    v_text = int((outer0 + (1 - outer0) * .30) * height_px)
    px = max(2, int((1 - outer0) * height_px * .05))
    for k, text in enumerate(('VIREO  AERA SPORT', '255/35 R19 96Y', 'VIREO  AERA SPORT', 'TUBELESS RADIAL')):
        stamp_text(h, text, int(width_px * (.03 + .25 * k)), v_text, px, 1.0)
    return height_to_normal(h, 6.0)


def screen_image(w=1024, hgt=256):
    """Original UI art: cluster (left 62% of u) and centre display."""
    import numpy as np
    img = np.zeros((hgt, w, 4), np.float32)
    img[..., 3] = 1
    img[..., :3] = (.012, .014, .02)
    yy, xx = np.mgrid[0:hgt, 0:w]
    split = int(w * .62)
    for cx in (split * .23, split * .77):
        r = np.hypot(xx - cx, yy - hgt * .5)
        ang = np.degrees(np.arctan2(yy - hgt * .5, xx - cx))
        left = xx < split
        img[(np.abs(r - hgt * .40) < 2.2) & left, :3] = (.55, .62, .70)
        img[(np.abs(r - hgt * .36) < 6) & (np.mod(ang + 360, 15) < 1.6) & left, :3] = (.8, .82, .85)
        img[(np.abs(r - hgt * .40) < 4) & (ang < -40) & (ang > -140) & left, :3] = (.95, .35, .05)
    centre = xx >= split
    mid = (split + w) / 2
    img[centre & (yy < hgt * .2), :3] = (.06, .08, .12)
    img[centre & (np.abs(yy - hgt * .55) < hgt * .2) & (np.abs(xx - mid) < (w - split) * .38), :3] = (.10, .20, .32)
    img[centre & (np.abs(yy - hgt * .55) < 2) & (np.abs(xx - mid) < (w - split) * .30), :3] = (.30, .70, .95)
    return img


def add_normal_map(mat, img, strength=1.0):
    nt = mat.node_tree
    p = principled(mat)
    t = nt.nodes.new('ShaderNodeTexImage')
    t.image = img
    nm = nt.nodes.new('ShaderNodeNormalMap')
    nm.inputs['Strength'].default_value = strength
    nt.links.new(t.outputs['Color'], nm.inputs['Color'])
    nt.links.new(nm.outputs['Normal'], p.inputs['Normal'])
    return t


def box_uv(o, scale):
    """Box projection in world space (for tileable micro-detail maps)."""
    me = o.data
    uvl = me.uv_layers.get('UVMap') or me.uv_layers.new(name='UVMap')
    mw = o.matrix_world
    for p in me.polygons:
        n = p.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        for li in p.loop_indices:
            co = mw @ me.vertices[me.loops[li].vertex_index].co
            a, b = [co[i] for i in range(3) if i != ax]
            uvl.data[li].uv = (a / scale, b / scale)


IMG_FLAKE = np_image('T_PaintFlake_N', flake_normal(), True)
IMG_TIRE = np_image('T_Tire_N', tire_normal(), True)
IMG_SCREEN = np_image('T_Display', screen_image())
add_normal_map(PAINT, IMG_FLAKE, .12)
add_normal_map(RUBBER, IMG_TIRE, 1.0)
sp_ = principled(SCREEN)
st_ = SCREEN.node_tree.nodes.new('ShaderNodeTexImage')
st_.image = IMG_SCREEN
SCREEN.node_tree.links.new(st_.outputs['Color'], sp_.inputs['Base Color'])
SCREEN.node_tree.links.new(st_.outputs['Color'], sp_.inputs['Emission Color'])
sp_.inputs['Emission Strength'].default_value = 1.0
for o in hierarchy(root):
    if o.type == 'MESH' and any(m and m.name == 'Paint' for m in o.data.materials) and not o.data.uv_layers:
        box_uv(o, .12)
for mt in LAMP_MATS:
    principled(mt).inputs['Emission Strength'].default_value = 0.0
scene.frame_set(1)

# ================================================================ QA RENDERS (LOD0 source scene)
HELD = {}


def hold_shut(on):
    """Detach (on) or restore the opening clips of the hood, trunk and fuel flap."""
    for nm in ('Hood', 'Trunk', 'FuelFlap'):
        o = bpy.data.objects[nm]
        if on and nm not in HELD:
            HELD[nm] = (o.animation_data.action, o.animation_data.action_slot)
            o.animation_data.action = None
            o.rotation_euler = (0, 0, 0)
        elif not on and nm in HELD:
            act, slot = HELD.pop(nm)
            o.animation_data.action = act
            if o.animation_data.action_slot is None:
                o.animation_data.action_slot = slot


if '--no-render' not in ARGS:
    studio()
    camera()
    setup_render(48 if QUICK else 160)
    for v in (arg('--views') or 'closed,open,trunk,interior').split(','):
        hold_shut(v == 'interior')     # cabin shot: doors only, hood and trunk shut
        scene.frame_set(31 if v in ('open', 'interior', 'trunk', 'bay') else 1)
        loc, tgt, lens = VIEWS[v]
        view(loc, tgt, lens)
        render(v)
    hold_shut(False)
    scene.frame_set(1)

for o in WHEEL_PROTO.values():
    o.hide_set(False)
    o.hide_render = True
blend_path = os.path.join(SOURCE, ASSET + '.blend')
bpy.ops.file.pack_all()
bpy.ops.wm.save_as_mainfile(filepath=blend_path, compress=True)
print('SAVED', blend_path)


# ================================================================ SIDECARS (from the LOD0 source scene)
def dims():
    lo, hi = Vector((1e9,) * 3), Vector((-1e9,) * 3)
    for o in hierarchy(root):
        if o.type == 'MESH' and o.name != 'CargoVolume':
            for c in o.bound_box:
                w = o.matrix_world @ Vector(c)
                lo = Vector(map(min, lo, w))
                hi = Vector(map(max, hi, w))
    return lo, hi


lo_, hi_ = dims()
DIMS = [round(hi_.x - lo_.x, 3), round(hi_.z - lo_.z, 3), round(hi_.y - lo_.y, 3)]   # width incl. mirrors
LEN_C = (hi_.y + lo_.y) / 2
CARGO_SIZE = [round(CARGO_W, 3), round(CARGO_H, 3), round(CARGO_Y1 - CARGO_Y0, 3)]
DYNAMICS = {
    'massKg': 1465, 'wheelbaseM': WB, 'trackM': round((TRACK_F + TRACK_R) / 2, 3), 'radiusM': R_WHEEL,
    'centerM': [0, .50, .06], 'chassisSizeM': [round(2 * max(st[2] for st in STATIONS) - .04, 3), .92, round(DIMS[2] - .12, 3)],
    'chassisOffsetM': [0, .70, round(-LEN_C, 3)],
    'restM': .24, 'compressionM': .14, 'droopM': .14,
    'springNPerM': 41000, 'damperNsPerM': 4700, 'antiRollNPerM': 11500,
    'grip': 1.12, 'longitudinalStiffnessN': 60000, 'corneringStiffnessN': 39000,
    'wheelInertia': 1.15, 'brakeN': 6400, 'handbrakeN': 6000, 'rollingN': 24,
    'handbrakeGrip': .5, 'maxSteerRad': .45, 'drag': .34, 'downforce': .04,
    'finalDrive': 3.46, 'reverseRatio': 3.2, 'efficiency': .88, 'reverseLimitMps': 11,
    'ratios': [3.82, 2.36, 1.69, 1.31, 1.0, .82],
    'torqueCurve': [[850, 180], [1800, 300], [3000, 355], [4800, 350], [6200, 305], [7200, 0]],
    'idleRpm': 850, 'launchRpm': 2000, 'shiftUpRpm': 6700, 'shiftDownRpm': 3000,
}


def gl(p):
    """Blender (x, y, z) -> glTF (x, z, -y)."""
    return [round(p[0], 4), round(p[2], 4), round(-p[1], 4)]


seat_rows = []
DOOR_Z = round(-(-0.825 + 0.302) / 2, 3)      # glTF z at the door opening centre
for sid in ('driver', 'front-passenger', 'rear-left', 'rear-right'):
    p = SEATS[sid]
    s = -1 if p[0] < 0 else 1
    rear = sid.startswith('rear')
    half_w = DIMS[0] / 2
    z = round(DOOR_Z - (.12 if rear else 0), 3)
    row = {'id': sid, 'door': 'door_fl' if s < 0 else 'door_fr', 'position': gl(p), 'quaternion': [0, 0, 0, 1],
           'entry': [round(s * (half_w + .40), 3), 0, z], 'exit': [round(s * (half_w + .75), 3), 0, z]}
    if rear:
        row['requiresFrontSeatFolded'] = True
    seat_rows.append(row)
SEATS_JSON = {'schema': 'gamesystems.vehicle-seats.v1', 'seats': seat_rows}

# ================================================================ RUNTIME LODS
PROTECT = ('Lamp_', 'Glass_', 'Tire_', 'CargoVolume')
LOD1_MAT = {'Trim_SatinBlack': 'Trim_Black', 'Trim_GlossBlack': 'Trim_Black', 'Cavity_Black': 'Trim_Black',
            'Leather_Seat': 'Interior', 'Interior_SoftTouch': 'Interior', 'Carpet_Charcoal': 'Interior',
            'Display_Screen': 'Interior', 'Metal_Bright': 'Metal', 'Metal_WheelAlloy': 'Metal',
            'Metal_CastAluminium': 'Metal', 'Metal_BrakeRotor': 'Metal', 'Paint_Caliper': 'Metal',
            'Lamp_LED_Head': 'Lamp_LED_White', 'Lamp_LED_Reverse': 'Lamp_LED_White',
            'Lamp_LED_Tail': 'Lamp_LED_Red', 'Lamp_LED_Brake': 'Lamp_LED_Red'}
# meshes only worth drawing up close: dropped from LOD2 (its glass is opaque dark, hiding the cabin)
LOD2_DROP = ('Seat_Front', 'Seat_Rear', 'SteeringWheel', 'SteeringColumn', 'Pedal', 'Dash', 'Display_', 'ScreenBezel',
             'Console', 'Tunnel', 'Shifter', 'Belt', 'RearBelt', 'BeltAnchor', 'Buckle', 'QuarterTrim', 'BJamb',
             'DoorCard', 'DoorArmrest', 'DoorPull', 'DoorSwitches', 'DoorSpeaker', 'DoorTrimInsert',
             'RearViewMirror', 'RearViewGlass', 'MirrorStem', 'SunVisor', 'EngineBay', 'EngineBlock', 'EngineCover',
             'CamCover', 'CoilPack', 'Emblem_Engine', 'Plenum', 'AirBox', 'Intake', 'StrutTower', 'StrutTop',
             'Reservoir', 'ResCap', 'Battery', 'Terminal', 'Radiator', 'BayFirewall', 'HoodLiner', 'TrunkWell',
             'ParcelShelf', 'TrunkLatch', 'TrunkSill', 'BootLamp', 'FloorBoard', 'TrunkLidLiner', 'TrunkStriker',
             'Gooseneck', 'Disc_', 'Hub_', 'Shield_', 'Projectors_', 'Grille_', 'Underbody',
             'ArchLiner', 'Stitch', 'Floor', 'Carpet', 'Vent', 'Glovebox', 'Headliner', 'Wiper', 'DiffFin',
             'TipInner', 'Emblem')


def gltf_stats(path):
    b = open(path, 'rb').read()
    n = struct.unpack('<I', b[12:16])[0]
    g = json.loads(b[20:20 + n])
    mesh_tris = []
    for m in g['meshes']:
        t = 0
        for pr in m['primitives']:
            acc = pr['indices'] if 'indices' in pr else pr['attributes']['POSITION']
            t += g['accessors'][acc]['count'] // 3
        mesh_tris.append(t)
    tris = sum(mesh_tris[nd['mesh']] for nd in g['nodes'] if 'mesh' in nd)
    return {'triangles': tris, 'materials': len(g.get('materials', [])), 'textures': len(g.get('images', [])),
            'animations': sorted(a['name'] for a in g.get('animations', [])), 'bytes': len(b)}


def evaluated_tris(objs):
    dg = bpy.context.evaluated_depsgraph_get()
    t = 0
    for o in objs:
        if o.type == 'MESH':
            ev = o.evaluated_get(dg)
            me = ev.to_mesh()
            me.calc_loop_triangles()
            t += len(me.loop_triangles)
            ev.to_mesh_clear()
    return t


def lod_material(name, color, rough, metal=0., vcol=False, img=None, emissive=False):
    m = bpy.data.materials.get(name) or material(name, color, rough, metal)
    nt = m.node_tree
    p = principled(m)
    if vcol:
        ca = nt.nodes.new('ShaderNodeVertexColor')
        ca.layer_name = 'Col'
        nt.links.new(ca.outputs['Color'], p.inputs['Base Color'])
    if img:
        t = nt.nodes.new('ShaderNodeTexImage')
        t.image = img
        t.interpolation = 'Closest'
        nt.links.new(t.outputs['Color'], p.inputs['Base Color'])
        if emissive:
            nt.links.new(t.outputs['Color'], p.inputs['Emission Color'])
            p.inputs['Emission Strength'].default_value = 0.0
    return m


def resize_images(px):
    for img in list(bpy.data.images):
        if img.users and img.size[0] > px:
            w, h = img.size
            img.scale(px, max(1, int(h * px / w)))
            img.pack()


LAMP_SWATCH = {'Lamp_LED_Head': (.95, .97, 1.0), 'Lamp_LED_Reverse': (.95, .97, 1.0), 'Lamp_LED_Tail': (.9, .02, .01),
               'Lamp_LED_Brake': (1.0, .0, .0), 'Lamp_LED_Indicator': (1.0, .45, .0)}


def prepare_lod(lod):
    """Runs on a freshly opened copy of the source .blend; returns the asset root."""
    import numpy as np
    sc = bpy.context.scene
    sc.frame_set(1)
    root_ = bpy.data.objects['Vireo_Coupe']
    keep = {x.name for x in hierarchy(root_)}
    for o in list(bpy.data.objects):
        if o.name not in keep and o.type in ('MESH', 'CURVE') and o.parent is None:
            if not any(c.name == 'Studio_RenderOnly' for c in o.users_collection):
                bpy.data.objects.remove(o, do_unlink=True)
    for o in hierarchy(root_):
        if o.type in ('CURVE', 'FONT'):
            with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o], selected_objects=[o]):
                bpy.ops.object.convert(target='MESH')
    for o in hierarchy(root_):
        if o.type == 'MESH':
            if o.data.users > 1:
                o.data = o.data.copy()
            if o.modifiers:
                apply_mods(o)
    if lod == 2:
        for o in list(hierarchy(root_)):
            if o.type == 'MESH' and o.name.startswith(LOD2_DROP):
                bpy.data.objects.remove(o, do_unlink=True)
        for o in list(hierarchy(root_)):
            if o.name == 'CargoVolume':
                bpy.data.objects.remove(o, do_unlink=True)
    objs = hierarchy(root_)
    if lod == 1:
        made = {
            'Trim_Black': lod_material('Trim_Black', (.012, .012, .014), .3),
            'Interior': lod_material('Interior', (.035, .033, .032), .7),
            'Metal': lod_material('Metal', (.26, .27, .28), .28, 1.),
            'Lamp_LED_White': lod_material('Lamp_LED_White', (.95, .97, 1.0), .2),
            'Lamp_LED_Red': lod_material('Lamp_LED_Red', (.8, .01, .01), .25),
        }
        for o in objs:
            if o.type == 'MESH':
                for i, m in enumerate(o.data.materials):
                    if m and m.name in LOD1_MAT:
                        o.data.materials[i] = made[LOD1_MAT[m.name]]
    if lod == 2:
        keys = list(LAMP_SWATCH)
        img = np.zeros((64, 512, 4), np.float32)
        img[..., 3] = 1
        for i, k in enumerate(keys):
            img[:, i * 512 // len(keys):(i + 1) * 512 // len(keys), :3] = LAMP_SWATCH[k]
        atlas = np_image('T_Lod2_Lamps', img)
        dark = lod_material('Lod2_Dark', (1, 1, 1), .45, vcol=True)
        glass = lod_material('Glass_Dark', (.015, .017, .02), .04)
        lamps = lod_material('Lod2_Lamps', (1, 1, 1), .3, img=atlas, emissive=True)
        for o in objs:
            if o.type != 'MESH':
                continue
            me = o.data
            names = [m.name if m else '' for m in me.materials]
            col = me.color_attributes.get('Col') or me.color_attributes.new('Col', 'BYTE_COLOR', 'CORNER')
            for p in me.polygons:
                m = me.materials[p.material_index] if me.materials else None
                c = (.5, .5, .5) if m is None else tuple(m.diffuse_color[:3])
                for li in p.loop_indices:
                    col.data[li].color = (*c, 1)
            if any(n in LAMP_SWATCH for n in names):
                uvl = me.uv_layers.get('UVMap') or me.uv_layers.new(name='UVMap')
                for p in me.polygons:
                    n = names[p.material_index]
                    if n in LAMP_SWATCH:
                        for li in p.loop_indices:
                            uvl.data[li].uv = ((keys.index(n) + .5) / len(keys), .5)
            for i, n in enumerate(names):
                if n != 'Paint':
                    me.materials[i] = lamps if n in LAMP_SWATCH else glass if n.startswith('Glass') else dark
    # one active 'UVMap' on every mesh, so joined groups export a single texCoord per material
    for o in hierarchy(root_):
        if o.type == 'MESH':
            uvs = o.data.uv_layers
            for layer in [l for l in uvs if l.name != 'UVMap']:
                uvs.remove(layer)
            layer = uvs.get('UVMap') or uvs.new(name='UVMap')
            layer.active = layer.active_render = True
    # decimate to the tier budget, per object (before joining, so separate shells never fuse);
    # parts under ~300 triangles keep their shape, custom normals are dropped and re-derived by angle
    target = {0: None, 1: 42000, 2: 7400}[lod]
    if target:
        meshes = [o for o in hierarchy(root_) if o.type == 'MESH']
        for o in meshes:
            if o.data.has_custom_normals:
                with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o],
                                               selected_editable_objects=[o]):
                    bpy.ops.mesh.customdata_custom_splitnormals_clear()
            for p in o.data.polygons:
                p.use_smooth = True
        floor = 300 if lod == 1 else 60
        for _ in range(10):
            tris = {o.name: evaluated_tris([o]) for o in meshes}
            total = sum(tris.values())
            if total <= target:
                break
            big = [o for o in meshes if tris[o.name] > floor]
            small = total - sum(tris[o.name] for o in big)
            ratio = max(.03, (target - small) / max(1, total - small)) * .96
            for o in big:
                d = o.modifiers.new('lod', 'DECIMATE')
                d.decimate_type = 'COLLAPSE'
                d.ratio = max(ratio, floor / tris[o.name])
                d.use_collapse_triangulate = True
                d.use_symmetry = abs(o.matrix_world.translation.x) < 1e-3 and o.name.startswith(('BodyShell', 'Roof'))
                d.symmetry_axis = 'X'
                apply_mods(o)
    # collapse: one mesh per rigid group (each empty); protected nodes stay separate
    for g in [o for o in hierarchy(root_) if o.type == 'EMPTY']:
        kids = [c for c in g.children if c.type == 'MESH' and not c.name.startswith(PROTECT)]
        for k in kids:
            for gc in list(k.children):
                set_parent_keep(gc, g)
        if len(kids) > 1:
            with bpy.context.temp_override(active_object=kids[0], object=kids[0], selected_editable_objects=kids,
                                           selected_objects=kids):
                bpy.ops.object.join()
        if kids:
            k = kids[0]
            k.name = k.data.name = g.name + '_Mesh'
            me = k.data
            first = {}
            for p in me.polygons:
                m = me.materials[p.material_index]
                p.material_index = first.setdefault(m.name if m else '', p.material_index)
            with bpy.context.temp_override(active_object=k, object=k, selected_editable_objects=[k], selected_objects=[k]):
                bpy.ops.object.material_slot_remove_unused()
    if lod:
        for o in hierarchy(root_):
            if o.type == 'MESH':
                o.data.set_sharp_from_angle(angle=math.radians(38))
    resize_images({0: 2048, 1: 1024, 2: 512}[lod])
    return root_


def export_glb(root_, path):
    bpy.ops.object.select_all(action='DESELECT')
    for o in hierarchy(root_):
        o.hide_set(False)
        o.select_set(True)
    bpy.context.view_layer.objects.active = root_
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_apply=True,
                              export_extras=True, export_animations=True, export_animation_mode='ACTIONS',
                              export_cameras=False, export_lights=False, export_yup=True,
                              export_materials='EXPORT', export_frame_range=False)


LODS = [int(x) for x in (arg('--lods') or '0,1,2').split(',')]
stats = {}
for lod in LODS:
    bpy.ops.wm.open_mainfile(filepath=blend_path)
    r_ = prepare_lod(lod)
    fn = ASSET + ('_lod%d' % lod if lod else '') + '.glb'
    path = os.path.join(EXPORT, fn)
    export_glb(r_, path)
    stats[str(lod)] = gltf_stats(path)
    print('LOD', lod, json.dumps(stats[str(lod)]))

vpath = os.path.join(EXPORT, ASSET + '.vehicle.json')
lod_stats = {k: {kk: v[kk] for kk in ('triangles', 'materials', 'textures')} for k, v in stats.items()}
if len(stats) < 3 and os.path.exists(vpath):     # partial LOD run: keep the other tiers' figures
    for k, v in json.load(open(vpath, encoding='utf-8')).get('lodStats', {}).items():
        lod_stats.setdefault(k, v)
vehicle = {
    'asset': ASSET, 'schema': 2, 'name': 'Vireo 2+2 coupe',
    'dimensionsM': DIMS, 'forward': [0, 0, 1], 'up': [0, 1, 0],
    'wheelRadiusM': R_WHEEL, 'wheelbaseM': WB,
    'parts': PARTS,
    'cargo': {'node': 'Cargo', 'part': 'trunk', 'sizeM': CARGO_SIZE, 'offsetM': [0, round(CARGO_H / 2, 3), 0],
              'capacityL': int(CARGO_SIZE[0] * CARGO_SIZE[1] * CARGO_SIZE[2] * 1000 * .92),
              'accessFraction': .6, 'maxItemM': [.95, round(CARGO_H - .02, 3), .62]},
    'fuel': {'capacityL': 56, 'kind': 'petrol'}, 'battery': {'capacityWh': 840, 'voltage': 12.6},
    'dynamics': DYNAMICS,
    'source': 'src/vehicles/%s.blend' % ASSET,
    'model': 'export/vehicles/%s.glb' % ASSET,
    'lods': ['export/vehicles/%s.glb' % ASSET, 'export/vehicles/%s_lod1.glb' % ASSET,
             'export/vehicles/%s_lod2.glb' % ASSET],
    'lodStats': dict(sorted(lod_stats.items())),
    'materialNotes': 'Single tintable Paint (clearcoat metallic, flake normal map). Lamp emitters ship with emissive '
                     'strength 0 and one material per lamp function; the runtime raises them. CargoVolume uses '
                     '__cargo_volume and is hidden by the runtime. LOD2 glass is opaque dark (no cabin).',
    'license': 'MIT - original geometry and materials generated by scripts/car_vireo_coupe.py',
}
with open(vpath, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(vehicle, f, indent=2)
with open(os.path.join(EXPORT, ASSET + '.seats.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump(SEATS_JSON, f, indent=2)

# catalog entry (read-modify-write of only this asset's entry; sibling generators edit theirs)
cat_path = os.path.join(ROOT, 'catalog.json')
raw = open(cat_path, encoding='utf-8', newline='').read()
cat = json.loads(raw)
entry = {'id': ASSET, 'family': 'vehicle', 'kind': 'car', 'file': 'export/vehicles/%s.glb' % ASSET,
         'lod1': 'export/vehicles/%s_lod1.glb' % ASSET, 'lod2': 'export/vehicles/%s_lod2.glb' % ASSET,
         'vehicle': 'export/vehicles/%s.vehicle.json' % ASSET, 'seats': 'export/vehicles/%s.seats.json' % ASSET,
         'source': 'src/vehicles/%s.blend' % ASSET, 'script': 'scripts/car_%s.py' % ASSET,
         'desc': 'Original 2+2 front-engine coupe: 2 doors, hood over a detailed engine bay, lined trunk with Cargo '
                 'volume, fuel flap, three LODs',
         'license': 'MIT'}
assets = cat['assets']
idx = next((i for i, a in enumerate(assets) if a.get('id') == ASSET), None)
if idx is None:
    assets.append(entry)
else:
    assets[idx] = entry
out = json.dumps(cat, indent=2)
if '\r\n' in raw:
    out = out.replace('\n', '\r\n')
with open(cat_path, 'w', encoding='utf-8', newline='') as f:
    f.write(out)
print('VIREO_BUILD_COMPLETE', json.dumps({'dimensionsM': DIMS, 'lods': stats}))
