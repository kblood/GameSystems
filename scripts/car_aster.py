"""Build the original Aster four-door sport sedan (A8 rebuild); no external assets.

Run: C:\\Tools\\Blender\\blender.exe --factory-startup -b --python scripts/car_aster.py -- [options]
  --stage look    stop after body + greenhouse + wheels and render the look-target views
  --no-render     skip Cycles QA renders
  --quick         low-sample renders
  --views a,b     render only these views
  --out DIR       render folder (default tests/out/vehicle)
Source: src/vehicles/aster_sedan.blend. Runtime: export/vehicles/aster_sedan{,_low}.glb (schema 1 contract:
node names, hinge pivots, seats and the part table are unchanged from the original Aster).
Metres; Blender +Z up / -Y forward; glTF +Y up / +Z forward. Reference dimensions: docs/vehicle_model_spec.md and
OpenCity docs/A8_CAR_MODELS_NOTES.md.
"""
import bpy
import bmesh
import math
import os
import sys
from mathutils import Vector, Matrix

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import importlib
import carkit as K
importlib.reload(K)
from carkit import (material, empty, mesh_obj, apply_mods, copy_obj, remove, join, set_mat, lerp, clamp,
                    smoothstep, smootherstep, spline1d, fillet, sample_profile, PlanCurve, sweep_half, orient_outward,
                    mirror_merge, cut_hole, cut_panel, cutter, prism, boolean, offset_poly, rounded_rect, smooth_poly,
                    round_poly, revolve, make_bvh, transfer_normals, separate_by_slot, solidify, studio, view, render,
                    setup_render, link, cyl, box, tube)

ARGS = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []


def arg(name, default=None):
    return ARGS[ARGS.index(name) + 1] if name in ARGS else default


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, 'src', 'vehicles')
EXPORT = os.path.join(ROOT, 'export', 'vehicles')
RENDERS = arg('--out', os.path.join(ROOT, 'tests', 'out', 'vehicle'))
ASSET = 'aster_sedan'
STAGE = arg('--stage', 'all')
QUICK = '--quick' in ARGS

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene

# ================================================================ reference dimensions (fixed by the schema-1 rig)
# Wheel centres and hinge pivots come from the original Aster and the vendor dynamics (ASTER_DYNAMICS):
# wheelbase 2.82, physics track 1.834, wheel radius 0.34, collider 1.98 x 1.03 x 4.56.
YF, YR = -1.43, 1.39            # front / rear axle (Blender y, -y forward)
WHEEL_X = .917                  # Wheel_/Steer_ pivots (physics track / 2)
ZW = .35                        # wheel centre height
R_TIRE = .340                   # 245/40 R19: 0.2413 + 0.098 = 0.339
RIM_R = .2413
TIRE_W = .245
TIRE_INSET = .058               # tyre/rim drawn inboard of the pivot inside the wheel node (stance under the arches)
ARCH_R = .386
ARCH_Z = .362

# ================================================================ materials (names are the OpenCity/GameSystems contract)
PAINT = material('Paint', (.035, .085, .13), .40, .48, coat=1, coat_rough=.04)
GLASS = material('Glass_Laminated_Smoke', (.30, .35, .37), .02, 0, transmission=1, ior=1.52)
TRIM = material('Trim_SatinBlack', (.018, .019, .021), .5, 0, specular=.35)
GLOSS = material('Trim_GlossBlack', (.006, .006, .007), .08, 0, coat=1, coat_rough=.02)
CHROME = material('Chrome_Bright', (.92, .93, .94), .05, 1)
RUBBER = material('Rubber_Tire', (.02, .02, .021), .8, 0, specular=.3)
ALLOY = material('Metal_WheelAlloy', (.55, .56, .58), .28, 1)
ROTOR = material('Metal_BrakeRotor', (.34, .34, .35), .38, 1)
CALIPER = material('BrakeCaliper_Graphite', (.06, .065, .07), .35, .2, coat=.7)
CAVITY = material('Cavity_Black', (.004, .004, .005), .9, 0, specular=.15)
LENS = material('Lamp_Lens_Clear', (.95, .97, 1.0), .01, 0, transmission=1, ior=1.49)
LENS_RED = material('Lamp_Lens_Red', (.55, .02, .025), .03, 0, transmission=1, ior=1.49)
LED_W = material('Lamp_LED_White', (.72, .88, 1), .18, .25, emission=(.72, .88, 1), emission_strength=3)
LED_R = material('Lamp_LED_Red', (.75, .009, .012), .19, .2, emission=(.75, .009, .012), emission_strength=2)
REFLECT = material('Chrome_LampReflector', (.85, .86, .88), .08, 1)

# ================================================================ body: plan + profiles
DENS = 1.0          # 1 = LOD0 density; 0.5 = low LOD


def cnt(n):
    return max(1, int(round(n * DENS)))


def body_width(y):
    return .952 - .010 * smoothstep(-1.45, -1.835, y) - .006 * smoothstep(1.70, 2.035, y)


def zc(y):          # top surface centreline height (hood -> cowl -> cabin -> deck)
    return spline1d([(-2.25, .780), (-2.05, .815), (-1.80, .862), (-1.50, .915), (-1.20, .965), (-.948, 1.035),
                     (-.70, 1.046), (0, 1.052), (.70, 1.058), (1.274, 1.048), (1.70, 1.058), (2.05, 1.066),
                     (2.45, 1.072)], y)


def crown(y):
    return spline1d([(-2.30, .056), (-1.60, .046), (-.948, .030), (-.60, .012), (1.00, .012), (1.274, .024),
                     (2.00, .030), (2.45, .032)], y)


def H(x, y):
    s = abs(x) / .86
    z = zc(y) - crown(y) * (.55 * s * s + .45 * s ** 4)
    hood = smoothstep(-2.20, -1.95, y) * smoothstep(-.90, -1.12, y)
    z += .0055 * hood * math.exp(-((abs(x) - .37) / .045) ** 2)          # twin power-dome lines
    return z


# Side design curves (y -> z): shoulder crease and the lower 'dynamic' line rising toward the rear
Z5 = [(-1.835, .700), (-1.50, .790), (-1.10, .845), (-.50, .868), (.30, .880), (1.00, .890), (1.60, .898), (2.035, .900)]
Z4C = [(-1.835, .405), (-1.10, .430), (0., .468), (1.00, .505), (1.60, .500), (2.035, .470)]
# Profile keyframes (d = inward offset from the plan outline, z = height). Rows, bottom -> top:
# underside, bottom fillet, rocker face top (c3), skirt step (c3b), lower panel (c4), lower crease (c4c),
# max width (c5), upper panel (c6), shoulder crease (c7), tumblehome (c8), top fillet -> top surface.
FRONT = dict(zb=.225, dbot=.125, rb=.032, d3=.062, z3=.29, d3b=.046, z3b=.33, d4=.020, z4=.38, d4c=.004, z4c=.42,
             z5=.46, d6=.010, z6=.54, d7=.028, z7=.605, dt=.155, rt=.050, bul=.006)
SIDE_F = dict(zb=.200, dbot=.085, rb=.030, d3=.040, z3=.25, d3b=.032, z3b=.285, d4=.016, z4=.33, d4c=.003, z4c=.405,
              z5=.52, d6=.004, z6=.62, d7=.012, z7=.70, dt=.062, rt=.032, bul=.004)
SIDE = dict(zb=.175, dbot=.062, rb=.030, d3=.034, z3=.235, d3b=.026, z3b=.268, d4=.018, z4=.31, d4c=.002, z4c=.468,
            z5=.62, d6=.002, z6=.76, d7=.006, z7=.88, dt=.054, rt=.028, bul=.004)
SIDE_R = dict(zb=.245, dbot=.085, rb=.030, d3=.040, z3=.30, d3b=.032, z3b=.33, d4=.016, z4=.37, d4c=.003, z4c=.47,
              z5=.60, d6=.003, z6=.76, d7=.008, z7=.90, dt=.056, rt=.026, bul=.004)
REAR = dict(zb=.280, dbot=.135, rb=.030, d3=.060, z3=.33, d3b=.046, z3b=.36, d4=.020, z4=.40, d4c=.005, z4c=.45,
            z5=.55, d6=.006, z6=.70, d7=.012, z7=.86, dt=.050, rt=.020, bul=.004)


def mix(a, b, t):
    return {k: lerp(a[k], b[k], t) for k in a}


def side_params(y):
    if y < -1.1:
        p = mix(SIDE_F, SIDE, smoothstep(-1.835, -1.1, y))
    elif y > 1.0:
        p = mix(SIDE, SIDE_R, smoothstep(1.0, 2.035, y))
    else:
        p = dict(SIDE)
    p['z7'] = spline1d(Z5, y)
    p['z4c'] = spline1d(Z4C, y)
    p['z5'] = lerp(p['z4c'], p['z7'], .38)
    p['z6'] = lerp(p['z4c'], p['z7'], .72)
    p['z4'] = lerp(p['z3b'], p['z4c'], .35)
    return p


def params(col):
    seg, t, y = col['seg'], col['t'], col['p'].y
    if seg == 'front':
        return dict(FRONT)
    if seg == 'fcorner':
        return mix(FRONT, side_params(-1.835), smoothstep(0, 1, t))
    if seg == 'side':
        return side_params(y)
    if seg == 'rcorner':
        return mix(side_params(2.035), REAR, smoothstep(0, 1, t))
    return dict(REAR)


def plan_xy(col, d):
    return col['p'] + col['n'] * d


BREAKS = [7, 10]


def body_profile(col):
    p = params(col)
    zb, dbot = p['zb'], p['dbot']
    c0 = Vector((dbot + .085, zb))
    kb = Vector((dbot, zb))
    c3 = Vector((p['d3'], p['z3']))
    f = fillet(c0, kb, c3, p['rb'])
    c3b = Vector((p['d3b'], p['z3b']))
    c4 = Vector((p['d4'], p['z4']))
    c4c = Vector((p['d4c'], p['z4c']))
    c5 = Vector((0., p['z5']))
    c6 = Vector((p['d6'], p['z6']))
    c7 = Vector((p['d7'], p['z7']))
    dt = p['dt']
    q = plan_xy(col, dt)
    kt = Vector((dt, H(q.x, q.y)))
    qi = plan_xy(col, dt + .16)
    inner = Vector((dt + .16, H(qi.x, qi.y)))
    mid = (c7 + kt) / 2
    seg = (kt - c7)
    nrm = Vector((-seg.y, seg.x)).normalized()
    if nrm.x > 0:
        nrm = -nrm                                       # bulge outward (smaller d)
    c8 = mid + nrm * p['bul']
    ft = fillet(c7, kt, inner, p['rt'])
    t2 = ft[2]
    q2 = plan_xy(col, t2.x)
    t2.y = H(q2.x, q2.y)
    ctrl = [c0, f[0], f[1], f[2], c3, c3b, c4, c4c, c5, c6, c7, c8, ft[0], ft[1], t2]
    qt = plan_xy(col, t2.x + .10)
    tail = Vector((t2.x + .10, H(qt.x, qt.y)))
    return ctrl, BREAKS, tail


def body_counts():
    return [cnt(c) for c in (2, 2, 2, 2, 1, 2, 4, 4, 4, 3, 3, 3, 2, 2)]


CLAD_ROWS = 5      # spans up to the skirt step are black cladding


def flare(x, y, z, col, row):
    n = col['n']
    side = abs(n.x)
    if side < .05:
        return Vector()
    amt = 0.
    for ya, A in ((YF, .022), (YR, .034)):
        e = math.hypot((y - ya) / .95, (z - .42) / .60)
        amt += A * (1 - smootherstep(.42, 1.0, e))
    p = params(col)
    amt *= 1 - smoothstep(p['z7'] - .01, p['z7'] + .10, z)
    return Vector((-n.x, -n.y, 0)) * (amt * side)


def body_plan():
    return PlanCurve(yF=-2.355, bowF=.10, xa=.50, rF=.42, yR=2.465, bowR=.07, xb=.56, rR=.36, width=body_width,
                     counts=(cnt(14), cnt(16), cnt(112), cnt(16), cnt(14)))


def build_body_shell(name='BodyShell'):
    plan = body_plan()
    nf, nfc = plan.counts[0], plan.counts[1]
    nr, nrc = plan.counts[4], plan.counts[3]
    N = len(plan.columns)
    iF = nf + nfc // 2
    iR = N - 1 - (nr + nrc // 2)
    o, info = sweep_half(name, plan, body_profile, body_counts(), top_height=H, patch=(iF, iR), displace=flare,
                         mats=[PAINT, TRIM])
    # lower cladding: the first rows (underside + rocker/chin/diffuser corner) are black textured plastic
    lower_rows = sum(body_counts()[:CLAD_ROWS])
    for poly, meta in zip(o.data.polygons, info['fmeta']):
        if meta[0] == 's' and meta[2] < lower_rows:
            poly.material_index = 1
    orient_outward(o)
    mirror_merge(o)
    return o, info


# ================================================================ greenhouse
def gh_base_width(y):
    return .872 - .006 * smoothstep(-.2, .4, y) - .026 * smoothstep(.4, 1.0, y)


def gh_top_width(y):
    return .730 + .006 * math.exp(-((y - .25) / .35) ** 2) - .014 * smoothstep(.25, .52, y)


def roof(x, y):
    s = abs(x) / .74
    return spline1d([(-.25, 1.490), (-.05, 1.505), (.25, 1.515), (.50, 1.512), (.70, 1.502), (.80, 1.490)], y) - .040 * s * s


GH_COUNTS_PLAN = (10, 8, 44, 8, 10)


def gh_plans():
    c = tuple(cnt(n) for n in GH_COUNTS_PLAN)
    base = PlanCurve(yF=-.93, bowF=.10, xa=.52, rF=.26, yR=1.274, bowR=.09, xb=.52, rR=.25, width=gh_base_width, counts=c)
    top = PlanCurve(yF=-.20, bowF=.07, xa=.46, rF=.18, yR=.74, bowR=.05, xb=.44, rR=.17, width=gh_top_width, counts=c)
    return base, top


def gh_counts():
    return [1, cnt(3), cnt(3), cnt(3), cnt(2), cnt(2)]


def build_greenhouse(name='Greenhouse'):
    base, top = gh_plans()
    cols = []
    for cb, ct in zip(base.columns, top.columns):
        cols.append((cb, ct))

    def prof(pair):
        cb, ct = pair
        B = Vector((cb['p'].x, cb['p'].y, H(cb['p'].x, cb['p'].y) - .010))
        Kp = Vector((ct['p'].x, ct['p'].y, roof(ct['p'].x, ct['p'].y)))
        ip = ct['p'] + ct['n'] * .14
        inner = Vector((ip.x, ip.y, roof(ip.x, ip.y)))
        seg = ct['seg']
        rr = .062 if seg == 'front' else .052 if seg == 'rear' else .045
        if seg in ('fcorner', 'rcorner'):
            rr = .05
        side_dir = (Kp - B)
        tang = ct['tan'].to_3d()
        n = side_dir.cross(tang).normalized()
        if n.dot(Vector((-ct['n'].x, -ct['n'].y, .3))) < 0:
            n = -n
        g0 = B
        g1 = B.lerp(Kp, .03)
        g2 = B.lerp(Kp, .36) + n * .007
        g3 = B.lerp(Kp, .70) + n * .006
        f = fillet(B.lerp(Kp, .85), Kp, inner, rr)
        f2 = f[2]
        f2.z = roof(f2.x, f2.y)
        ip2 = Vector((f2.x, f2.y)) + ct['n'] * .10
        tail = Vector((ip2.x, ip2.y, roof(ip2.x, ip2.y)))
        return [g0, g1, g2, g3, f[0], f[1], f2], [], tail

    class P:
        pass
    plan = P()
    plan.columns = [{'p': cb['p'], 'n': cb['n'], 'seg': cb['seg'], 't': cb['t'], 'pair': (cb, ct)} for cb, ct in cols]
    nf, nfc = base.counts[0], base.counts[1]
    N = len(plan.columns)
    iF = nf + nfc // 2
    iR = N - 1 - (base.counts[4] + base.counts[3] // 2)
    o, info = sweep_half(name, plan, lambda c: prof(c['pair']), gh_counts(), top_height=roof, patch=(iF, iR),
                         mats=[PAINT])
    orient_outward(o)
    mirror_merge(o)
    return o, info


# ================================================================ wheels
def tire_profile(width, segs_tread=14):
    hw = width / 2
    rb = RIM_R + .004
    R = R_TIRE
    pts = [(rb, -hw + .020), (rb + .010, -hw + .006), (rb + .028, -hw - .002), (rb + .050, -hw - .006),
           (R - .036, -hw - .006), (R - .018, -hw + .002), (R - .006, -hw + .016)]
    grooves = [-.48, -.16, .16, .48]
    zs = [-hw + .026 + (2 * hw - .052) * t / segs_tread for t in range(segs_tread + 1)]
    for g in grooves:
        zs += [g * hw - .0058, g * hw - .0046, g * hw + .0046, g * hw + .0058]
    zs = sorted(zs)
    zs = [z for i, z in enumerate(zs) if i == 0 or z - zs[i - 1] > .0009]
    tread = []
    for z in zs:
        f = z / hw
        r = R - .0025 * f * f
        if any(abs(z - g * hw) < .0047 for g in grooves):
            r -= .008
        tread.append((r, z))
    out = [(r, -z) for r, z in reversed(pts)]
    return pts + tread + out


def build_rim():
    """Original 7 split-spoke cast wheel, 19 x 8.5. Built in wheel space: axle = +Z, outer face toward +Z."""
    prof = [(.2470, -.1110), (.2505, -.1075), (.2413, -.0950), (.2413, -.0600), (.2180, -.0450), (.2160, .0280),
            (.2413, .0450), (.2413, .0930), (.2520, .1065), (.2535, .1105), (.2480, .1130), (.2380, .1085),
            (.2070, .0280), (.2080, -.0470), (.2350, -.1030)]
    barrel = revolve('Rim_Barrel', prof, 72, ALLOY, close=True, uv=False)
    fprof = [(.236, .1025), (.226, .0990), (.196, .0925), (.150, .0860), (.110, .0815), (.082, .0800),
             (.066, .0830), (.058, .0870), (.046, .0890), (.000, .0890),
             (.000, .0690), (.050, .0670), (.085, .0570), (.130, .0560), (.170, .0610), (.205, .0700),
             (.228, .0790), (.236, .0890)]
    face = revolve('Rim_Face', fprof, 84, ALLOY, close=True, uv=False)
    wins = []
    n = 7

    def window(centre, half_angle, r0, r1, k=10):
        lo, hi = [], []
        for i in range(k + 1):
            t = i / k
            r = lerp(r0, r1, t)
            h = half_angle(r, t)
            lo.append((r, centre - h))
            hi.append((r, centre + h))
        pts = lo + hi[::-1]
        return smooth_poly([(r * math.cos(a), r * math.sin(a)) for r, a in pts], 28)
    spoke = .019
    for k in range(n):
        a = 2 * math.pi * k / n
        # narrow slit splitting each spoke near the rim
        wins.append(prism('win', window(a, lambda r, t: lerp(.0, .030, smoothstep(.0, 1., t)) + .004, .150, .222), 'z', -.2, .3))
        big = lambda r, t: math.pi / n - (lerp(.0, .030, smoothstep(0, 1, t)) + .004) - spoke / r - .006 * (1 - t)
        wins.append(prism('win', window(a + math.pi / n, big, .092, .224), 'z', -.2, .3))
    w0 = join(wins)
    boolean(face, w0, 'DIFFERENCE', keep_cutter_faces=True)
    remove(w0)
    set_mat(face, ALLOY)
    bev = face.modifiers.new('edge', 'BEVEL')
    bev.width = .002
    bev.segments = 1
    bev.limit_method = 'ANGLE'
    bev.angle_limit = math.radians(40)
    wn = face.modifiers.new('wn', 'WEIGHTED_NORMAL')
    wn.keep_sharp = True
    apply_mods(face)
    cap = revolve('Rim_Cap', [(.000, .0935), (.026, .0930), (.032, .0905), (.034, .0870), (.034, .0840)], 40, GLOSS, uv=False)
    lugs = []
    for k in range(5):
        a = 2 * math.pi * k / 5 + math.pi / 10
        lugs.append(cyl('lug', (.050 * math.cos(a), .050 * math.sin(a), .088), .0095, .014, 'z', CHROME, verts=6))
    rim = join([barrel, face], 'Rim_proto')
    hub = join([cap] + lugs, 'Hub_proto')
    return rim, hub


def build_disc(radius, thick):
    ri = radius - .066
    plate = .0085
    hz = thick / 2
    rings = []
    for z0 in (-hz, hz - plate):
        rings.append(revolve('disc', [(ri, z0), (radius, z0), (radius, z0 + plate), (ri, z0 + plate)], 64, ROTOR,
                             close=True, uv=False))
    hat = revolve('hat', [(.068, .040), (ri + .004, .040), (ri + .004, hz), (ri - .004, hz), (ri - .004, .034),
                          (.072, .034), (.072, .018), (.064, .018)], 40, ROTOR, close=True, uv=False)
    return join(rings + [hat], 'Disc_proto')


def build_caliper(radius, thick):
    span = .60
    r0, r1 = radius - .050, radius + .020
    z0, z1 = -thick / 2 - .028, thick / 2 + .032
    rings = []
    for i in range(9):
        a = -span / 2 + span * i / 8
        b = 1 + .05 * math.sin(math.pi * i / 8)
        sec = [(r0, z0), (r1 * b, z0), (r1 * b + .004, (z0 + z1) / 2), (r1 * b, z1), (r0, z1)]
        rings.append([Vector((r * math.cos(a), r * math.sin(a), z)) for r, z in sec])
    o = K.loft_rings('Caliper_proto', rings, CALIPER, close_ends=True, cyclic=True)
    s = o.modifiers.new('sub', 'SUBSURF')
    s.levels = 1
    apply_mods(o)
    return o


WHEEL_PROTO = {}


def wheel_protos():
    rim, hub = build_rim()
    WHEEL_PROTO['rim'] = rim
    WHEEL_PROTO['hub'] = hub
    WHEEL_PROTO['tire'] = revolve('Tire_proto', tire_profile(TIRE_W), 84, RUBBER)
    WHEEL_PROTO['disc_f'] = build_disc(.180, .032)
    WHEEL_PROTO['disc_r'] = build_disc(.172, .026)
    WHEEL_PROTO['cal_f'] = build_caliper(.180, .032)
    WHEEL_PROTO['cal_r'] = build_caliper(.172, .026)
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


def build_wheels(root):
    wheel_protos()
    for label, x, y in (('FL', -WHEEL_X, YF), ('FR', WHEEL_X, YF), ('RL', -WHEEL_X, YR), ('RR', WHEEL_X, YR)):
        side = 1 if x > 0 else -1
        steer = empty('Steer_' + label, (x, y, ZW), root)
        wheel = empty('Wheel_' + label, (0, 0, 0), steer)
        rot = (0, side * math.pi / 2, 0)
        off = -side * TIRE_INSET
        instance(WHEEL_PROTO['tire'], 'Wheel_%s__Rubber_Tire' % label, wheel, (off, 0, 0), rot)
        instance(WHEEL_PROTO['rim'], 'Wheel_%s__Metal_WheelAlloy' % label, wheel, (off, 0, 0), rot)
        instance(WHEEL_PROTO['hub'], 'Wheel_%s__Hub' % label, wheel, (off, 0, 0), rot)
        front = label[0] == 'F'
        instance(WHEEL_PROTO['disc_f' if front else 'disc_r'], 'Wheel_%s__Metal_BrakeRotor' % label, wheel,
                 (off - side * .052, 0, 0), rot)
        instance(WHEEL_PROTO['cal_f' if front else 'cal_r'], 'Steer_%s__BrakeCaliper' % label, steer,
                 (off - side * .052, 0, 0), (0, side * math.pi / 2, math.pi * .62 if side > 0 else -math.pi * .62))
        WHEELS[label] = (steer, wheel)


# ================================================================ build
root = empty('Aster_Sedan')
root['asset_id'] = ASSET
root['vehicle_schema'] = 1
root['license'] = 'MIT - original procedural geometry generated by scripts/car_aster.py'

shell, shell_info = build_body_shell()
shell.parent = root
gh, gh_info = build_greenhouse()
gh.parent = root

# wheel arches
for y in (YF, YR):
    arch = [(y + ARCH_R * math.cos(a), ARCH_Z + ARCH_R * math.sin(a)) for a in [2 * math.pi * k / 96 for k in range(96)]]
    cut_hole(shell, arch, 'x', .55, 1.3, mirror=True)
# cabin footprint under the greenhouse
gbase, gtop = gh_plans()
half = [(c['p'].x, c['p'].y) for c in gbase.columns]
foot = half + [(-x, y) for x, y in reversed(half[1:-1])]
cut_hole(shell, offset_poly(foot, -.012), 'z', .95, 1.4)

# arch liners (dark textured plastic) so the wells read as deep openings
for label, y in (('F', YF), ('R', YR)):
    prof = []
    for k in range(49):
        a = math.pi * (-0.08 + 1.16 * k / 48)
        prof.append(Vector((0, y + (ARCH_R + .012) * math.cos(a), ARCH_Z + (ARCH_R + .012) * math.sin(a))))
    rings = [[p + Vector((x, 0, 0)) for p in prof] for x in (.60, .78, .93)]
    for sx in (1, -1):
        rr = [[Vector((p.x * sx, p.y, p.z)) for p in r] for r in rings]
        liner = K.loft_rings('ArchLiner_%s%s' % (label, 'R' if sx > 0 else 'L'), rr, TRIM, cyclic=False)
        liner.parent = root

build_wheels(root)

if STAGE == 'look':
    studio()
    setup_render(48 if QUICK else 160, (1600, 1000))
    VIEWS = {
        'front34': ((-5.4, -6.6, 1.75), (0, -.2, .62), 55),
        'rear34': ((5.0, 6.4, 2.05), (0, .25, .64), 55),
        'side': ((-10.5, -.05, .92), (0, -.05, .66), 60),
        'front': ((0, -9.5, 1.0), (0, 0, .66), 62),
        'top': ((0, 0, 12), (0, 0, 0), 55),
    }
    for v in (arg('--views') or 'front34,rear34,side').split(','):
        loc, tgt, lens = VIEWS[v]
        view(loc, tgt, lens)
        render(os.path.join(RENDERS, f'{ASSET}_look_{v}.png'))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(RENDERS, f'{ASSET}_look.blend'))
    sys.exit(0)
