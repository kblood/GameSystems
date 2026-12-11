"""Procedural one-handed blade generator (Blender 5.2, headless bpy) for the GameSystems weapons library.

    blender -b --factory-startup --python tools/blender/weapons/blades/make_blade.py -- --name <id> --out <dir> [options]

Provenance: ported upstream from the owner's BladeArena project (tools/blender/make_short_sword.py, 2026-11) and
generalised: the output folder defaults to <repo>/build/blades (git-ignored intermediates), and a third, cheap LOD2 is
written next to the two original LODs. The swords it makes are released CC0-1.0 (export/weapons/CREDITS.json). The blade
frame below is the generator's own; scripts/bpy/weapons/designs/blades.py turns the GLBs into the library's W1 frame.

Builds a high LOD (~10k tris) and a low LOD (~1.5k tris) of the sword, bakes a single
texture atlas (base colour / ORM / normal) procedurally with numpy, bakes the high->low
normal map with Cycles, and exports two self-contained GLBs + the .blend source.

Frame (matches src/view/actors.js makeSword() and the Rapier blade capsule in src/sim/player.js):
  origin = grip hold point (palm centre), metres, glTF +Y = blade direction (Blender +Z),
  edges along X, flats facing +-Z in glTF (+-Y in Blender), guard top at --blade-start (0.1),
  tip at blade-start + blade-length (default 1.1 = BLADE.length 1.0 from src/rig/humanoid.js).

Variants:  --guard straight|curved|gladius|dguard|cup   (gladius = wooden oval guard/pommel, ridged grip,
           diamond blade, no fuller; combine with e.g. --blade-length 0.55 --taper 0.97;
           dguard = saber knucklebow + drooping rear quillon; cup = rapier cup hilt + quillons + knucklebow,
           the cup rim is at --blade-start so nothing of the hilt rises above it).
Weapon extensions (all default to the original behaviour, so the old GLBs regenerate unchanged):
  --edge single (edge towards +X, squared spine at -X), --spine-drop / --point-belly (single-edge point shape),
  --curve <m> (blade bent in the XY plane, tip displaced towards -X/spine, edge on the convex side),
  --pommel wheel|pear|ball|cap|egg, --pommel-scale, --guard-scale, --guard-curve, --grip-scale,
  --grip-wrap cord|wire|wood, --hilt-metal steel|brass|iron, --ferrule-metal, --nagel, --fuller-pos,
  --metallic / --steel-bright (use ~0.8 / 1.1 so steel does not render black in three.js without an envmap).
See tools/blender/make_weapons.py for the full weapon set.
"""
import bpy, math, sys, os, argparse
import numpy as np

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument('--name', default='short_sword')
ap.add_argument('--out', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', '..', 'build', 'blades'))
ap.add_argument('--blade-length', type=float, default=1.0)    # guard top -> tip (BLADE.length)
ap.add_argument('--blade-start', type=float, default=0.1)     # guard top above origin (collider start)
ap.add_argument('--blade-width', type=float, default=0.052)   # full width at the guard
ap.add_argument('--blade-thickness', type=float, default=0.0075)
ap.add_argument('--taper', type=float, default=0.62)          # width ratio where the point starts
ap.add_argument('--point-length', type=float, default=0.14)   # fraction of blade that is point
ap.add_argument('--point-curve', type=float, default=1.6)     # 1 = straight triangle, >1 ogive
ap.add_argument('--profile', choices=['lenticular', 'diamond'], default=None)
ap.add_argument('--fuller', type=int, default=None)            # 1/0
ap.add_argument('--fuller-end', type=float, default=0.62)
ap.add_argument('--fuller-width', type=float, default=0.30)   # fraction of half width
ap.add_argument('--fuller-depth', type=float, default=0.0013)
ap.add_argument('--guard', choices=['straight', 'curved', 'gladius', 'dguard', 'cup'], default='straight')
ap.add_argument('--guard-width', type=float, default=0.20)
ap.add_argument('--grip-length', type=float, default=0.132)
ap.add_argument('--edge', choices=['double', 'single'], default='double')
ap.add_argument('--curve', type=float, default=0.0)            # tip displacement towards -X (m), parabolic bend
ap.add_argument('--spine-drop', type=float, default=0.35)      # single edge: spine drop at the point (fraction of point width)
ap.add_argument('--point-belly', type=float, default=0.6)      # single edge: <1 = rounder belly of the edge at the point
ap.add_argument('--fuller-pos', type=float, default=0.5)       # single edge: fuller centre (0 spine .. 1 edge)
ap.add_argument('--pommel', choices=['wheel', 'pear', 'ball', 'cap', 'egg'], default='wheel')
ap.add_argument('--pommel-scale', type=float, default=1.0)
ap.add_argument('--guard-scale', type=float, default=1.0)      # cross-section scale of the crossguard bar
ap.add_argument('--guard-curve', type=float, default=0.018)    # tip rise of a curved guard (dguard: rear quillon droop)
ap.add_argument('--cup-depth', type=float, default=0.032)
ap.add_argument('--cup-radius', type=float, default=0.050)
ap.add_argument('--grip-scale', type=float, default=1.0)
ap.add_argument('--grip-wrap', choices=['cord', 'wire', 'wood'], default='cord')
ap.add_argument('--hilt-metal', choices=['steel', 'brass', 'iron'], default='steel')
ap.add_argument('--ferrule-metal', choices=['steel', 'brass', 'iron'], default='brass')
ap.add_argument('--nagel', action='store_true')                # messer nail on the guard block (+Z flat side)
ap.add_argument('--metallic', type=float, default=1.0)
ap.add_argument('--steel-bright', type=float, default=1.0)
ap.add_argument('--tex', type=int, default=1024)
ap.add_argument('--low-tex', type=int, default=512)
ap.add_argument('--seed', type=int, default=7)
ap.add_argument('--no-bake', action='store_true')
ap.add_argument('--img-format', default='JPEG')
ap.add_argument('--lod2-ratio', type=float, default=0.32)       # collapse ratio applied to the low mesh for LOD2
ap.add_argument('--lod2-tex', type=int, default=256)            # LOD2 atlas size (base colour + ORM only, no normal map)
ap.add_argument('--no-lod2', action='store_true')
A = ap.parse_args(argv)
GLAD = A.guard == 'gladius'
if A.profile is None: A.profile = 'diamond' if GLAD else 'lenticular'
if A.fuller is None: A.fuller = 0 if GLAD else 1

def log(*a): print('[SWORD]', *a, flush=True)
def sstep(a, b, x):
    t = min(max((x - a) / (b - a), 0.0), 1.0); return t * t * (3 - 2 * t)

# ----------------------------------------------------------------------------- blade shape
ZS = A.blade_start
CUP = A.guard == 'cup'
SINGLE = A.edge == 'single'
GZ = ZS - A.cup_depth if CUP else ZS   # top of the crossguard bar (cup hilt: bar sits under the cup)
Z_ROOT = GZ - 0.012          # tang shoulder hidden inside the guard
Z_TIP = ZS + A.blade_length
W0, H0 = A.blade_width / 2, A.blade_thickness / 2
TP = 1 - A.point_length
UE = 0.84                    # start of the secondary edge bevel (fraction of half width)

def bw(t):
    if t <= TP: return W0 * (1 - (1 - A.taper) * (t / TP) ** 1.15)
    s = (t - TP) / (1 - TP); return W0 * A.taper * max(1 - s ** A.point_curve, 0.0)

def spine_edge(t):
    """single edge: x of the spine (-X) and the edge (+X) at blade fraction t."""
    if t <= TP: xs = -W0; return xs, xs + 2 * bw(t)
    s = (t - TP) / (1 - TP); Wp = 2 * W0 * A.taper
    xs = -W0 + A.spine_drop * Wp * s * s
    return xs, xs + Wp * max(1 - s ** A.point_curve, 0.0) ** A.point_belly

def hw(t):  # half width used for UVs / texture masks
    if not SINGLE: return bw(t)
    xs, xe = spine_edge(t); return (xe - xs) / 2

WSPAN = max(hw(t) for t in np.linspace(0, 1, 200)) * 1.04   # UV half span across the blade strip (= W0*1.04 when taper<=1)
KC = A.curve / max(A.blade_length, 1e-6) ** 2

def bend(x, z):
    """parabolic bend of the blade in the XZ (glTF XY) plane: centre line x = -KC*s^2, section kept normal to it."""
    s = z - ZS
    if KC == 0 or s <= 0: return x, z
    tx = -2 * KC * s; n = math.hypot(tx, 1.0)
    return -KC * s * s + x / n, z + x * (-tx) / n

def bh(t):
    h = H0 * (1 - 0.5 * t)
    if t > TP: s = (t - TP) / (1 - TP); h *= max(1 - s ** 1.6, 0.0) ** 0.45
    return max(h, 2e-5)

def fuller(t):
    if not A.fuller: return 0.0, 0.0, 0.0
    f0, f1 = 0.02, A.fuller_end
    fade = sstep(f0, f0 + 0.05, t) * (1 - sstep(f1 - 0.10, f1, t))
    return A.fuller_width * math.sqrt(fade), A.fuller_depth * fade * bh(t) / H0, fade

def thick(u, t):
    hm = bh(t)
    main = (lambda q: hm * (1 - 0.62 * q)) if A.profile == 'diamond' else (lambda q: hm * (1 - 0.5 * q ** 1.7))
    v = main(u) if u <= UE else main(UE) * (1 - u) / (1 - UE)
    fw, fd, _ = fuller(t)
    if fd > 1e-7 and u < fw: v -= fd * (1 - (u / fw) ** 2) ** 0.75
    return v

FP = A.fuller_pos if SINGLE else 0.5
def spine_m(u):  # single edge, spine side: squeeze the bevel samples into a narrow rounded spine
    return u / UE * 0.965 if u <= UE else 0.965 + 0.035 * (u - UE) / (1 - UE)

def section(u, side, t):
    """profile sample u (0 centre .. 1 edge/spine) on side +1 (+X) / -1 -> (x, half thickness, texture x)."""
    if not SINGLE: return side * u * bw(t), thick(u, t), side * u * bw(t)
    xs, xe = spine_edge(t); xf = xs + (xe - xs) * FP; hm = bh(t)
    if side > 0: x = xf + u * (xe - xf); p = FP + u * (1 - FP)
    else: x = xf - spine_m(u) * (xf - xs); p = FP - spine_m(u) * FP
    PE = FP + UE * (1 - FP)
    f = lambda q: 1 - 0.5 * q ** 1.5
    if side > 0 and u > UE: v = hm * f(PE) * (1 - p) / (1 - PE)
    elif side < 0 and u > UE: v = hm * f(0.0) * math.sqrt(max(1 - ((u - UE) / (1 - UE)) ** 2, 0.0))
    else: v = hm * f(p)
    fw, fd, _ = fuller(t)
    if fd > 1e-7 and u < fw: v -= fd * (1 - (u / fw) ** 2) ** 0.75
    return x, max(v, 2e-5) if u < 1 else 0.0, side * u * hw(t)

def u_list(t, hi):
    fw = fuller(t)[0]; fwg = min(max(fw, 0.12), 0.5)
    if hi:
        return [fwg * k for k in (0, .35, .6, .8, .93, 1.0)] + [fwg + (UE - fwg) * k for k in (.3, .6, .85)] + [UE, UE + (1 - UE) * .55, 1.0]
    return [0.0, fwg, UE, 1.0]

def blade_ts(hi):
    if hi:
        ts = list(np.linspace(0, 0.03, 3)) + list(np.linspace(0.03, A.fuller_end + 0.01, 22)[1:]) \
            + list(np.linspace(A.fuller_end + 0.01, TP, 9)[1:]) + list(TP + (1 - TP) * (1 - (1 - np.linspace(0, 1, 16)[1:-1]) ** 1.3))
    else:
        ts = [0, 0.03, 0.07, 0.3, A.fuller_end - 0.07, A.fuller_end - 0.02, A.fuller_end + 0.04, (A.fuller_end + TP) / 2, TP,
              TP + (1 - TP) * 0.45, TP + (1 - TP) * 0.78]
    return sorted(set(float(min(max(t, 0), 0.999)) for t in ts))

# ----------------------------------------------------------------------------- atlas layout (u0, v0, u1, v1)
R = {
    'blade_f': (0.000, 0.0, 0.120, 1.0), 'blade_b': (0.125, 0.0, 0.245, 1.0),
    'grip': (0.26, 0.0, 0.62, 0.60), 'guard': (0.64, 0.0, 1.0, 0.30),
    'pommel': (0.64, 0.31, 0.86, 0.60), 'peen': (0.87, 0.31, 1.0, 0.45), 'plate': (0.87, 0.46, 1.0, 0.60),
    'ferrule_t': (0.26, 0.62, 0.62, 0.71), 'ferrule_b': (0.26, 0.72, 0.62, 0.81),
    'rivet1': (0.26, 0.82, 0.43, 0.99), 'rivet2': (0.45, 0.82, 0.62, 0.99), 'spare': (0.64, 0.62, 1.0, 1.0),
    # sub-islands of 'spare' for the extra hilt parts (unique UVs so the low-LOD normal bake does not overlap)
    'bow': (0.64, 0.62, 1.0, 0.75), 'cup': (0.64, 0.76, 0.86, 1.0), 'xtra': (0.87, 0.76, 1.0, 1.0),
}
HM, FM = A.hilt_metal, A.ferrule_metal
GRIPMAT = {'cord': 'leather', 'wire': 'wire', 'wood': 'wood'}[A.grip_wrap]
MTYPE = {'blade_f': 'blade', 'blade_b': 'blade', 'grip': 'wood' if GLAD else GRIPMAT, 'guard': 'wood' if GLAD else HM,
         'pommel': 'wood' if GLAD else HM, 'peen': 'brass' if GLAD else HM, 'plate': 'brass',
         'ferrule_t': FM, 'ferrule_b': FM, 'rivet1': FM, 'rivet2': FM, 'spare': 'steel'}
BOW = A.guard in ('dguard', 'cup')
if BOW: MTYPE['bow'] = HM
if CUP: MTYPE['cup'] = HM
if A.nagel: MTYPE['xtra'] = HM
CORD_TURNS = max(8, round(A.grip_length / 0.0074))
WIRE_TURNS = max(12, round(A.grip_length / 0.0026))
def ruv(key, s, r):
    u0, v0, u1, v1 = R[key]; return (u0 + (u1 - u0) * s, v0 + (v1 - v0) * r)

# ----------------------------------------------------------------------------- mesh builder
class MB:
    def __init__(s): s.v = []; s.f = []; s.uv = []; s.sharp = []
    def add(s, p): s.v.append(tuple(p)); return len(s.v) - 1
    def face(s, idx, uvs): s.f.append(tuple(idx)); s.uv.append(tuple(uvs))

def build_blade(mb, hi):
    ts = blade_ts(hi); n = len(u_list(0, hi)); RN = 4 * n - 4; NT = 2 * n - 1
    rings, rx, rfade = [], [], []
    v_start = len(mb.v)
    for t in ts:
        us = u_list(t, hi); z = Z_ROOT + t * (Z_TIP - Z_ROOT)
        S = lambda u, sd, sg: (lambda r: (r[0], sg * r[1], r[2]))(section(u, sd, t))
        top = [S(u, 1, 1) for u in reversed(us)] + [S(u, -1, 1) for u in us[1:]]
        bot = [S(u, -1, -1) for u in reversed(us[1:-1])] + [S(0.0, -1, -1)] + [S(u, 1, -1) for u in us[1:-1]]
        pts = top + bot; assert len(pts) == RN
        rings.append([mb.add((x, y, z)) for x, y, _ in pts]); rx.append([xt for _, _, xt in pts]); rfade.append(fuller(t)[2])
    def tv(t): return t * 0.995 + 0.0025
    def uvf(side, x, t):
        s = 0.5 + x / (2 * WSPAN) if side == 'f' else 0.5 - x / (2 * WSPAN)
        return ruv('blade_' + side, s, tv(t))
    for k in range(len(ts) - 1):
        for j in range(RN):
            j1 = (j + 1) % RN; side = 'f' if j < NT - 1 else 'b'
            a, b, c, d = rings[k][j], rings[k][j1], rings[k + 1][j1], rings[k + 1][j]
            mb.face((a, b, c, d), (uvf(side, rx[k][j], ts[k]), uvf(side, rx[k][j1], ts[k]), uvf(side, rx[k + 1][j1], ts[k + 1]), uvf(side, rx[k + 1][j], ts[k + 1])))
    tip = mb.add((spine_edge(1.0)[0] if SINGLE else 0, 0, Z_TIP)); kl = len(ts) - 1
    for j in range(RN):
        j1 = (j + 1) % RN; side = 'f' if j < NT - 1 else 'b'
        mb.face((rings[kl][j], rings[kl][j1], tip), (uvf(side, rx[kl][j], ts[kl]), uvf(side, rx[kl][j1], ts[kl]), uvf(side, 0, 1.0)))
    root = mb.add(((spine_edge(0)[0] + (spine_edge(0)[1] - spine_edge(0)[0]) * FP) if SINGLE else 0, 0, Z_ROOT))
    for j in range(RN):
        j1 = (j + 1) % RN; side = 'f' if j < NT - 1 else 'b'
        mb.face((root, rings[0][j1], rings[0][j]), (uvf(side, 0, 0), uvf(side, rx[0][j1], 0), uvf(side, rx[0][j], 0)))
    # explicit creases: edges (u=1), bevel line (u=UE), fuller borders, diamond midrib
    def idxs(i):  # ring indices of profile sample i on both faces/both sides
        out = [n - 1 - i, n - 1 + i]
        if i < n - 1: out += [NT + (n - 2 - i), NT + (n - 2) + i] if i > 0 else [NT + n - 2]
        return sorted(set(out))
    crease = [n - 1, n - 4 + (0 if hi else 2)]  # u=1, u=UE
    if not hi: crease = [n - 1, n - 2]
    if A.profile == 'diamond' and not SINGLE: crease.append(0)
    full_i = 5 if hi else 1
    def side_idxs(i, sd):  # ring indices of sample i on one side (+1 edge/+X, -1 spine/-X), both faces
        if sd > 0: return [n - 1 - i] + ([NT + (n - 2) + i] if 0 < i < n - 1 else [])
        return [n - 1 + i] + ([NT + (n - 2 - i)] if 0 < i < n - 1 else [])
    ue_i = (n - 3) if hi else (n - 2)
    for k in range(len(ts) - 1):
        cs = list(crease) + ([full_i] if A.fuller and min(rfade[k], rfade[k + 1]) > 0.5 else [])
        if SINGLE:
            js = [j for i in cs if i != n - 1 for j in idxs(i)] + side_idxs(n - 1, 1) + side_idxs(ue_i, -1)
        else:
            js = [j for i in cs for j in idxs(i)]
        for j in sorted(set(js)): mb.sharp.append((rings[k][j], rings[k + 1][j]))
    for i in (n - 1,):
        for j in (side_idxs(i, 1) if SINGLE else idxs(i)): mb.sharp.append((rings[kl][j], tip))
    if KC:
        for i in range(v_start, len(mb.v)):
            x, y, z = mb.v[i]; bx, bz = bend(x, z); mb.v[i] = (bx, y, bz)

def loft(mb, key, rings, S, mod=None):
    """rings: list of (center(3), e1(3), e2(3), a, b, n, v). Rings progress along e1 x e2. a==0 -> pole."""
    ids = []
    for (c, e1, e2, a, b, n, v) in rings:
        c, e1, e2 = np.array(c, float), np.array(e1, float), np.array(e2, float)
        if a <= 0: ids.append(mb.add(c)); continue
        row = []
        for j in range(S):
            th = 2 * math.pi * j / S; cs, sn = math.cos(th), math.sin(th)
            m = mod(v, j / S) if mod else 1.0
            x = math.copysign(abs(cs) ** (2 / n), cs) * a * m; y = math.copysign(abs(sn) ** (2 / n), sn) * b * m
            row.append(mb.add(c + e1 * x + e2 * y))
        ids.append(row)
    for k in range(len(rings) - 1):
        A0, B0 = ids[k], ids[k + 1]; va, vb = rings[k][6], rings[k + 1][6]
        for j in range(S):
            j1 = (j + 1) % S; ua, ub = j / S, (j + 1) / S; um = (j + .5) / S
            if isinstance(A0, int) and isinstance(B0, int): continue
            if isinstance(A0, int):
                mb.face((A0, B0[j1], B0[j]), (ruv(key, um, va), ruv(key, ub, vb), ruv(key, ua, vb)))
            elif isinstance(B0, int):
                mb.face((A0[j], A0[j1], B0), (ruv(key, ua, va), ruv(key, ub, va), ruv(key, um, vb)))
            else:
                mb.face((A0[j], A0[j1], B0[j1], B0[j]), (ruv(key, ua, va), ruv(key, ub, va), ruv(key, ub, vb), ruv(key, ua, vb)))

def lathe(mb, key, prof, S, c, axis, e1, n=2.0, sx=1.0, sy=1.0, mod=None):
    """prof: list of (h along axis, r) in order of increasing h; e1 x e2 must equal axis."""
    axis, e1 = np.array(axis, float), np.array(e1, float); e2 = np.cross(axis, e1)
    L = [0.0]
    for i in range(1, len(prof)): L.append(L[-1] + math.hypot(prof[i][0] - prof[i - 1][0], prof[i][1] - prof[i - 1][1]))
    rings = [(np.array(c) + axis * h, e1, e2, r * sx, r * sy, n, L[i] / L[-1]) for i, (h, r) in enumerate(prof)]
    loft(mb, key, rings, S, mod)

# ----------------------------------------------------------------------------- hilt
Z_GT = GZ - 0.025 if not GLAD else ZS - 0.036       # grip top (under guard)
Z_GB = Z_GT - A.grip_length
GRIP_A, GRIP_B = 0.0142 * A.grip_scale, 0.0124 * A.grip_scale

def grip_shape(v): return 1 + 0.07 * math.sin(math.pi * v) ** 1.5 - 0.03 * v

def bezier(p, n):
    p = [np.array(q, float) for q in p]
    return [(1 - t) ** 3 * p[0] + 3 * (1 - t) ** 2 * t * p[1] + 3 * (1 - t) * t * t * p[2] + t ** 3 * p[3] for t in np.linspace(0, 1, n)]

def tube(mb, key, pts, a, b, S, n=2.6):
    """bar along a path in the XZ plane; a = in-plane half thickness, b = half width along Y. Capped with poles."""
    Yv = np.array((0, 1.0, 0)); rings = []; L = [0.0]
    for i in range(1, len(pts)): L.append(L[-1] + np.linalg.norm(pts[i] - pts[i - 1]))
    for i, p in enumerate(pts):
        T = pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]; T /= np.linalg.norm(T)
        e1 = np.cross(Yv, T)
        taper = 1.0 if 0 < i < len(pts) - 1 else 0.7
        rings.append((p, e1, Yv, a * taper, b * taper, n, 0.02 + 0.96 * L[i] / L[-1]))
    T0 = pts[1] - pts[0]; T0 /= np.linalg.norm(T0); T1 = pts[-1] - pts[-2]; T1 /= np.linalg.norm(T1)
    rings.insert(0, (pts[0] - T0 * a * 0.5, np.cross(Yv, T0), Yv, 0, 0, n, 0.0))
    rings.append((pts[-1] + T1 * a * 0.5, np.cross(Yv, T1), Yv, 0, 0, n, 1.0))
    loft(mb, key, rings, S)

POMMEL_INFO = {}

def build_hilt(mb, hi):
    X, Y, Z = (1, 0, 0), (0, 1, 0), (0, 0, 1)
    if not GLAD:
        G2 = A.guard_width / 2; GS = A.guard_scale
        G2p = min(G2, 0.034) if A.guard == 'dguard' else G2      # dguard: short front quillon, the bow springs from it
        def sec(fb, fe=None):
            if fe is None: fe = fb
            blk = 1 - sstep(0.14, 0.24, fb); tap = sstep(0.25, 0.85, fb)
            b = (0.0068 + 0.0057 * blk) * (1 - 0.12 * tap) * GS; a = (0.0058 + 0.0047 * blk) * (1 - 0.10 * tap) * GS
            barm = 0.0068 * (1 - 0.12 * tap) * GS
            k = math.exp(-((fe - 0.93) / 0.035) ** 2) * GS
            return a + 0.0030 * k, b + 0.0028 * k, (GZ - b) if blk > 0.01 and fb < 0.24 else (GZ - barm)
        def cz(f, b, base, sd=1):
            if A.guard == 'curved': return base + A.guard_curve * f ** 2.5
            if A.guard == 'dguard' and sd < 0: return base - A.guard_curve * f ** 2.2
            return base
        if hi:
            fs = np.concatenate([np.linspace(0, 0.12, 4), np.linspace(0.12, 0.27, 9)[1:], np.linspace(0.27, 0.86, 8)[1:], np.linspace(0.86, 0.985, 8)[1:]])
        else:
            fs = np.array([0, 0.13, 0.25, 0.6, 0.88, 0.95])
        # samples per side: (x, fb = |x|/G2 for the block/taper, fe = |x|/side length for the end knob)
        smp = sorted(set([(-f * G2, f, f) for f in fs] + [(f * G2p, f * G2p / G2, f) for f in fs]))
        e0 = 0.0068 * 0.88 * GS
        rings = [((-G2, 0, cz(1, 0, GZ - e0, -1)), Y, Z, 0, 0, 4, 0.0)]
        endf = [0.996] if hi else []
        for f in endf: a, b, base = sec(f); rings.append(((-G2 * f, 0, cz(f, b, base, -1)), Y, Z, a * 0.62, b * 0.62, 4, 0.004))
        for x, fb, fe in smp:
            a, b, base = sec(fb, fe); sd = 1 if x > 0 else -1
            # block centre: blend the centreline so the top stays flush at GZ
            rings.append(((x, 0, cz(fe, b, base, sd) if fb >= 0.24 else GZ - b), Y, Z, a, b, 4, 0.5 + x / (2 * G2) * 0.99))
        for f in endf: a, b, base = sec(f * G2p / G2, f); rings.append(((G2p * f, 0, cz(f, b, base)), Y, Z, a * 0.62, b * 0.62, 4, 0.996 if G2p == G2 else 0.5 + G2p * f / (2 * G2) * 0.99))
        rings.append(((G2p, 0, cz(1, 0, GZ - e0)), Y, Z, 0, 0, 4, 0.5 + G2p / (2 * G2)))
        loft(mb, 'guard', rings, 20 if hi else 8)
        if CUP:  # shallow steel cup (taza) opening towards the blade, rim flush with the blade start
            D, Rr = A.cup_depth, A.cup_radius
            outer = [(0, 0), (0, .012), (D * .12, .30), (D * .35, .62), (D * .62, .84), (D * .86, .96), (D, 1.0)]
            inner = [(D, .962), (D * .86, .925), (D * .62, .80), (D * .35, .585), (D * .14, .30), (D * .08, .14), (D * .08, 0)]
            if not hi: outer = [outer[0], outer[2], outer[3], outer[4], outer[6]]; inner = [inner[0], inner[2], inner[3], inner[4], inner[6]]
            prof = [(h, r * Rr) for h, r in outer + inner]
            lathe(mb, 'cup', prof, 40 if hi else 14, (0, 0, GZ), Z, X)
        if A.nagel:  # messer nail: short peg on the +Z (glTF) flat of the guard block
            ab = sec(0)[0]; zc = GZ - sec(0)[1]
            prof = [(0, 0), (0, .0032), (0.008, .0030), (0.011, .0024), (0.0125, .0012), (0.013, 0)] if hi else [(0, 0), (0, .003), (0.011, .0025), (0.013, 0)]
            lathe(mb, 'xtra', prof, 12 if hi else 6, (0, -ab + 0.0015, zc), (0, -1, 0), X)
        # ferrules
        for key, z0 in (('ferrule_t', Z_GT - 0.004), ('ferrule_b', Z_GB - 0.004)):
            sh = grip_shape(0 if key == 'ferrule_b' else 1); fa, fb = GRIP_A * sh + 0.0011, GRIP_B * sh + 0.0011
            prof = [(0, 0), (0, 0.94), (0.0012, 1.0), (0.0068, 1.0), (0.008, 0.94), (0.008, 0)]
            lathe(mb, key, prof, 24 if hi else 10, (0, 0, z0), Z, X, sx=fa, sy=fb)
        PS = A.pommel_scale; ztop = Z_GB - 0.004
        if A.pommel == 'wheel':
            # wheel pommel (disc in the blade plane, axis along the flats)
            zp = ztop - 0.0255 * PS
            if hi:
                pp = [(-0.0124, 0), (-0.0122, .0098), (-0.0105, .0122), (-0.0088, .0135), (-0.0075, .0255), (-0.0045, .0275),
                      (0.0045, .0275), (0.0075, .0255), (0.0088, .0135), (0.0105, .0122), (0.0122, .0098), (0.0124, 0)]
            else:
                pp = [(-0.0118, 0), (-0.0105, .0122), (-0.006, .027), (0.006, .027), (0.0105, .0122), (0.0118, 0)]
            lathe(mb, 'pommel', [(h * PS, r * PS) for h, r in pp], 36 if hi else 16, (0, 0, zp), Y, Z)
            z0 = zp - 0.0275 * PS - 0.0042
            POMMEL_INFO.update(r=0.0275 * PS, zc=zp, ztop=ztop)
        else:
            # lathed pommels around the grip axis: (h from bottom, r), metres before --pommel-scale
            N = 16 if hi else 6
            if A.pommel == 'pear':    # pear / scent-stopper (late medieval longsword)
                H = 0.054; pr = [(0, .0050), (0.004, .0105), (0.010, .0170), (0.018, .0212), (0.026, .0218), (0.034, .0190), (0.042, .0138), (0.048, .0104), (0.052, .0094), (H, .0090)]
                if not hi: pr = [pr[0], pr[2], pr[4], pr[6], pr[9]]
                sx = sy = 1.0
            elif A.pommel == 'egg':   # rapier egg pommel with a neck
                H = 0.046; pr = [(0, .0042), (0.003, .0110), (0.009, .0168), (0.017, .0188), (0.026, .0172), (0.034, .0120), (0.039, .0078), (0.043, .0082), (H, .0098)]
                if not hi: pr = [pr[0], pr[2], pr[4], pr[6], pr[8]]
                sx = sy = 1.0
            elif A.pommel == 'cap':   # saber cap pommel (oval, slightly flattened across the flats)
                H = 0.030; pr = [(H * i / N, 0.0165 * (math.sin(math.pi * (0.06 + 0.94 * i / N) * 0.9 + 0.05 * math.pi) ** 0.7)) for i in range(N + 1)]
                sx, sy = 1.0, 0.82
            else:                     # ball
                H = 0.036; pr = [(H * (0.5 - 0.5 * math.cos(math.pi * i / N)), 0.019 * max(math.sin(math.pi * i / N), 0.12)) for i in range(N + 1)]
                sx = sy = 1.0
            zb = ztop - H * PS
            prof = [(0, 0)] + [(h * PS, r * PS) for h, r in pr] + [(H * PS, 0)]
            lathe(mb, 'pommel', prof, 28 if hi else 10, (0, 0, zb), Z, X, sx=sx, sy=sy)
            z0 = zb - 0.0042
            rmax = max(r for _, r in pr) * PS
            POMMEL_INFO.update(r=rmax * sx, zc=zb + H * PS * 0.55, ztop=ztop)
        # peen block under the pommel
        prof = [(0, 0), (0.0004, .0040), (0.0018, .0054), (0.0042, .0060), (0.0080, .0060), (0.0080, 0)] if hi else [(0, 0), (0.0012, .005), (0.008, .006), (0.008, 0)]
        lathe(mb, 'peen', prof, 16 if hi else 6, (0, 0, z0), Z, X)
        if BOW:  # knucklebow in the blade plane on the edge (+X) side, from the guard to the pommel
            if CUP: p0 = (0.026, 0, GZ - 0.010); p1 = (0.080, 0, GZ - 0.020)
            else: p0 = (G2p * 0.92, 0, GZ - 0.0062 * GS); p1 = (G2p + 0.040, 0, GZ - 0.012)
            pr_, pz = POMMEL_INFO['r'], POMMEL_INFO['ztop']
            p3 = (pr_ * 0.55, 0, pz - 0.006); p2 = (0.075 if CUP else 0.062, 0, Z_GB + 0.030)
            pts = bezier([p0, p1, p2, p3], 26 if hi else 10)
            tube(mb, 'bow', pts, 0.0032, 0.0060, 12 if hi else 6)
        if hi:  # rivets through the guard block
            ab = sec(0)[0]; zc = GZ - sec(0)[1]
            rp = [(-0.0012, 0), (-0.0012, .0024), (0.0002, .0024), (0.0010, .0020), (0.0017, .0012), (0.0020, 0)]
            lathe(mb, 'rivet1', rp, 12, (0, ab, zc), Y, Z)
            lathe(mb, 'rivet2', rp, 12, (0, -ab, zc), (0, -1, 0), X)
        grip_key = 'grip'
    else:
        # Roman gladius: oval wooden guard block, brass plate, ridged grip, ovoid pommel, brass peen
        zg0, zg1 = Z_GT - 0.002, ZS - 0.003
        GA, GB = A.guard_width * 0.22, A.guard_width * 0.15
        prof = [(0, 0), (0, .80), (.003, .96), (.007, 1.0), (zg1 - zg0 - .007, 1.0), (zg1 - zg0 - .003, .96), (zg1 - zg0, .82), (zg1 - zg0, 0)]
        lathe(mb, 'guard', prof, 28 if hi else 10, (0, 0, zg0), Z, X, n=2.4, sx=GA, sy=GB)
        prof = [(0, 0), (0, .9), (0.0008, 1.0), (0.0026, 1.0), (0.0034, .9), (0.0034, 0)]
        lathe(mb, 'plate', prof, 28 if hi else 10, (0, 0, zg1 - 0.0004), Z, X, n=2.4, sx=GA * 0.86, sy=GB * 0.86)
        zp1 = Z_GB + 0.004; PH = 0.040; PA, PB = 0.031, 0.024
        N = 14 if hi else 6
        prof = [(PH * i / N, (math.sin(math.pi * (i / N) * 0.92 + 0.04 * math.pi) ** 0.75) if 0 < i < N else 0.0) for i in range(N + 1)]
        prof[-1] = (PH, 0); prof.insert(-1, (PH, 0.42))
        lathe(mb, 'pommel', prof, 28 if hi else 10, (0, 0, zp1 - PH), Z, X, sx=PA, sy=PB)
        z0 = zp1 - PH - 0.004
        prof = [(0, 0), (0.0005, .0045), (0.0025, .0065), (0.0055, .0068), (0.0055, 0)] if hi else [(0, 0), (0.002, .006), (0.0055, .0065), (0.0055, 0)]
        lathe(mb, 'peen', prof, 16 if hi else 6, (0, 0, z0), Z, X)
        grip_key = 'grip'
    # grip
    nr = (76 if (GLAD or A.grip_wrap == 'cord') else 24) if hi else 8; S = 20 if hi else 10
    rings = [((0, 0, Z_GB), X, Y, 0, 0, 2, 0.0)]
    for i in range(nr + 1):
        v = i / nr; sh = grip_shape(v) if not GLAD else 1.0
        rings.append(((0, 0, Z_GB + v * A.grip_length), X, Y, GRIP_A * sh, GRIP_B * sh, 2, v))
    rings.append(((0, 0, Z_GT), X, Y, 0, 0, 2, 1.0))
    if not GLAD and A.grip_wrap in ('wire', 'wood'):
        def mod(v, s): return 1.0   # wire turns are too fine for geometry: the normal map carries them
    elif not GLAD:
        def mod(v, s):
            if not hi: return 1.0
            ph = CORD_TURNS * v + s; fr = ph - math.floor(ph)
            return 1 + 0.045 * (math.sin(math.pi * fr) ** 0.6 - 0.62)
    else:
        def mod(v, s): return 1 + 0.10 * (0.5 + 0.5 * math.cos(2 * math.pi * 4 * v)) ** 2 - 0.04
    loft(mb, grip_key, rings, S, mod)

# ----------------------------------------------------------------------------- textures (numpy)
rng = np.random.default_rng(A.seed)
def vnoise(h, w, gy, gx):
    gy, gx = max(1, int(gy)), max(1, int(gx))
    g = rng.random((gy + 2, gx + 2)).astype(np.float32)
    g[:, gx:gx + 2] = g[:, 0:2]  # periodic in s so loft UV seams tile
    y = np.linspace(0, gy, h, endpoint=False); x = np.linspace(0, gx, w, endpoint=False)
    y0, x0 = y.astype(int), x.astype(int); fy, fx = y - y0, x - x0
    fy = (fy * fy * (3 - 2 * fy))[:, None]; fx = (fx * fx * (3 - 2 * fx))[None, :]
    a = g[y0][:, x0]; b = g[y0][:, x0 + 1]; c = g[y0 + 1][:, x0]; d = g[y0 + 1][:, x0 + 1]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy
def fbm(h, w, gy, gx, oct=4):
    acc = np.zeros((h, w), np.float32); amp, tot = 1.0, 0.0
    for i in range(oct): acc += amp * vnoise(h, w, gy * 2 ** i, gx * 2 ** i); tot += amp; amp *= 0.5
    return acc / tot
def lines(h, w, count, lmin, lmax, ang_c, ang_spread, val, arr, mask_fn=None):
    for _ in range(count):
        y0, x0 = rng.random() * h, rng.random() * w
        if mask_fn is not None and not mask_fn(y0, x0): continue
        ang = ang_c + (rng.random() - 0.5) * ang_spread; L = lmin + rng.random() * (lmax - lmin)
        tt = np.linspace(0, L, int(L * 2) + 2)
        ys = (y0 + np.sin(ang) * tt).astype(int); xs = (x0 + np.cos(ang) * tt).astype(int)
        ok = (ys >= 0) & (ys < h) & (xs >= 0) & (xs < w)
        arr[ys[ok], xs[ok]] = val * (0.5 + rng.random())

def fill_region(key, mt, T, base, orm, hgt, strength):
    u0, v0, u1, v1 = R[key]
    c0, c1, r0, r1 = int(round(u0 * T)), int(round(u1 * T)), int(round(v0 * T)), int(round(v1 * T))
    h, w = r1 - r0, c1 - c0
    s = ((np.arange(w) + 0.5) / w)[None, :].repeat(h, 0); r = ((np.arange(h) + 0.5) / h)[:, None].repeat(w, 1)
    B = np.zeros((h, w, 3), np.float32); RO = np.zeros((h, w), np.float32); ME = np.zeros((h, w), np.float32)
    HG = np.zeros((h, w), np.float32); AO = np.ones((h, w), np.float32); st = 1.0
    SB = A.steel_bright
    if mt == 'blade':
        t = np.clip((r - 0.0025) / 0.995, 0, 1); x = np.abs((s - 0.5) * 2 * WSPAN)
        sgn = np.sign(s - 0.5) * (1 if key == 'blade_f' else -1)   # +1 = +X (edge side of a single-edged blade)
        trow = t[:, 0]
        wv = np.array([hw(tt) for tt in trow], np.float32)[:, None]; fwv = np.array([fuller(tt)[0] for tt in trow], np.float32)[:, None]
        fade = np.array([fuller(tt)[2] for tt in trow], np.float32)[:, None]
        q = x / np.maximum(wv, 1e-5)
        brush = vnoise(h, w, 7, w * 0.45) * 0.6 + vnoise(h, w, 3, w * 0.15) * 0.4
        blot = fbm(h, w, 14, 3)
        g = (0.73 + 0.035 * (brush - 0.5) - 0.05 * np.clip(blot - 0.62, 0, 1)) * SB
        B[:] = g[..., None] * np.array([1.0, 1.005, 1.02], np.float32)
        RO[:] = 0.25 + 0.10 * (brush - 0.5) + 0.12 * np.clip(blot - 0.6, 0, 1)
        infull = (q < fwv) & (fade > 0.3)
        RO[infull] += 0.07; B[infull] *= 0.96
        AO[infull] = (0.88 + 0.12 * (q / np.maximum(fwv, 1e-4)))[infull]
        edge = (q > UE) & (sgn > 0) if SINGLE else q > UE
        RO[edge] = 0.12 + 0.05 * brush[edge]; B[edge] *= 1.04
        if SINGLE:  # spine: slightly duller, forge-blackened flat
            spine = (q > UE) & (sgn < 0); B[spine] *= 0.8; RO[spine] += 0.12
        HG[:] = brush * 0.25
        sc = np.zeros((h, w), np.float32)
        lines(h, w, 70, 3, 22, math.pi / 2, 1.0, 1.0, sc)
        lines(h, w, 30, 2, 8, 0.25, 0.9, 1.0, sc)
        RO += 0.05 * sc; HG -= 0.12 * sc
        nick = (vnoise(h, w, h / 6, 3) > 0.83) & (q > 0.93) & (q < 1.0)
        if SINGLE: nick &= sgn > 0
        B[nick] *= 0.75; RO[nick] += 0.2
        ME[:] = A.metallic; st = 0.5
    elif mt == 'leather':
        ph = CORD_TURNS * r + s; fr = ph - np.floor(ph); ridge = np.sin(np.pi * fr) ** 0.6
        grain = fbm(h, w, h / 6, w / 6, 3)
        HG[:] = ridge * 0.9 + grain * 0.12
        AO[:] = 0.45 + 0.55 * ridge ** 0.5
        tone = 0.85 + 0.3 * fbm(h, w, 6, 6) + 0.10 * (ridge - 0.5)
        sweat = np.exp(-((r - 0.45) / 0.28) ** 2) * 0.12
        B[:] = (np.array([0.165, 0.098, 0.058], np.float32)[None, None] * (tone - sweat)[..., None])
        RO[:] = 0.78 - 0.22 * ridge ** 2 - 0.08 * sweat / 0.12 + 0.06 * (grain - 0.5)
        ME[:] = 0.0; st = 4.0
    elif mt in ('steel', 'iron'):
        n1 = fbm(h, w, 8, 8); n2 = vnoise(h, w, 4, w / 3)
        tone = 0.62 * SB if mt == 'steel' else 0.40
        B[:] = ((tone + 0.07 * (n1 - 0.5) - 0.10 * np.clip(n1 - 0.6, 0, 1) * 3)[..., None] * np.array([1.0, 1.0, 1.02], np.float32))
        RO[:] = 0.36 + 0.16 * (n1 - 0.5) + 0.06 * (n2 - 0.5) + (0.14 if mt == 'iron' else 0.0)
        pits = vnoise(h, w, h / 3, w / 3) > 0.86
        B[pits] *= 0.7; RO[pits] += 0.25
        HG[:] = n2 * 0.15 - pits * 0.4
        sc = np.zeros((h, w), np.float32); lines(h, w, 120, 3, 18, 0, 3.1, 1.0, sc); RO += 0.08 * sc; HG -= 0.2 * sc
        ME[:] = A.metallic * (0.85 if mt == 'iron' else 1.0); st = 0.8
    elif mt == 'brass':
        n1 = fbm(h, w, 6, 6); tarn = np.clip((n1 - 0.45) * 2.2, 0, 1)
        B[:] = np.array([0.80, 0.62, 0.34], np.float32)[None, None] * (1 - 0.35 * tarn)[..., None] + np.array([0.0, 0.02, 0.0]) * tarn[..., None]
        RO[:] = 0.30 + 0.25 * tarn + 0.05 * (vnoise(h, w, h / 4, w / 4) - 0.5)
        HG[:] = n1 * 0.1; ME[:] = A.metallic; st = 0.6
    elif mt == 'wire':   # twisted steel wire wrap with thin dark gaps between the turns
        ph = WIRE_TURNS * r + s; fr = ph - np.floor(ph); ridge = np.sin(np.pi * fr) ** 0.5
        tw = 0.5 + 0.5 * np.sin(2 * np.pi * (s * 10 - r * WIRE_TURNS * 3))   # strand twist
        n1 = fbm(h, w, 6, 6)
        HG[:] = ridge * 0.8 + tw * 0.15
        AO[:] = 0.35 + 0.65 * ridge ** 0.6
        B[:] = ((0.66 * SB + 0.06 * (n1 - 0.5)) * (0.9 + 0.1 * tw))[..., None] * np.array([1.0, 1.0, 1.03], np.float32)
        RO[:] = 0.30 + 0.15 * (1 - ridge) + 0.06 * (n1 - 0.5)
        ME[:] = A.metallic; st = 3.0
    elif mt == 'wood':
        warp = fbm(h, w, 4, 6)
        grain = 0.5 + 0.5 * np.sin(2 * np.pi * (s * 14 + warp * 2.5))
        fine = vnoise(h, w, 8, w / 2)
        B[:] = np.array([0.30, 0.185, 0.105], np.float32)[None, None] * (0.78 + 0.25 * grain + 0.1 * fine)[..., None]
        RO[:] = 0.55 + 0.1 * (1 - grain) + 0.05 * fine; HG[:] = grain * 0.3 + fine * 0.2; ME[:] = 0.0; st = 1.2
    B = np.clip(B * AO[..., None], 0, 1)
    base[r0:r1, c0:c1] = B; orm[r0:r1, c0:c1, 0] = 1.0; orm[r0:r1, c0:c1, 1] = np.clip(RO, 0.05, 1); orm[r0:r1, c0:c1, 2] = ME
    # tangent-space normal per region; loft regions wrap around in s so the UV seam stays invisible
    if mt == 'blade': gx = np.gradient(HG, axis=1)
    else: gx = (np.roll(HG, -1, axis=1) - np.roll(HG, 1, axis=1)) * 0.5
    gy = np.gradient(HG, axis=0); k = st * (T / 1024)
    n = np.dstack([-gx * k, -gy * k, np.ones_like(HG)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    N3 = n * 0.5 + 0.5
    O3 = np.dstack([np.ones_like(RO), np.clip(RO, 0.05, 1), ME])
    # gutter: extend each island a few texels (wrapping in s for lofts) so filtering/mipmaps never pull in
    # the neighbouring region at UV borders and seams
    p = 2 if mt == 'blade' else 4
    for dst, src_ in ((base, B), (orm, O3), (hgt, N3)):
        padded = np.pad(src_, ((p, p), (p, p), (0, 0)), mode='edge')
        if mt != 'blade': padded[:, :p] = padded[:, -2 * p:-p]; padded[:, -p:] = padded[:, p:2 * p]
        rr0, cc0 = r0 - p, c0 - p
        ys0, xs0 = max(rr0, 0), max(cc0, 0); ys1, xs1 = min(r1 + p, T), min(c1 + p, T)
        dst[ys0:ys1, xs0:xs1] = padded[ys0 - rr0:ys1 - rr0, xs0 - cc0:xs1 - cc0]

def make_textures(T):
    base = np.full((T, T, 3), 0.5, np.float32); orm = np.zeros((T, T, 3), np.float32); orm[..., 0] = 1; orm[..., 1] = 0.5
    nrm = np.zeros((T, T, 3), np.float32); nrm[..., :2] = 0.5; nrm[..., 2] = 1.0
    for k, mt in MTYPE.items(): fill_region(k, mt, T, base, orm, nrm, None)
    return base, orm, nrm

def to_image(name, arr, srgb, path, pack=True):
    T = arr.shape[0]
    img = bpy.data.images.get(name) or bpy.data.images.new(name, T, T, alpha=False)
    if img.size[0] != T: img.scale(T, T)
    img.colorspace_settings.name = 'sRGB' if srgb else 'Non-Color'
    rgba = np.ones((T, T, 4), np.float32); rgba[..., :3] = arr
    img.pixels.foreach_set(rgba.ravel()); img.update()
    img.filepath_raw = path; img.file_format = 'PNG'; img.save()
    if pack: img.pack()
    return img

def down2(a):
    return a.reshape(a.shape[0] // 2, 2, a.shape[1] // 2, 2, -1).mean(axis=(1, 3))

# ----------------------------------------------------------------------------- scene assembly
def make_mesh(name, mb):
    me = bpy.data.meshes.new(name); me.from_pydata(mb.v, [], mb.f); me.update()
    uvl = me.uv_layers.new(name='UVMap')
    flat = [c for face in mb.uv for uv in face for c in uv]; uvl.data.foreach_set('uv', flat)
    me.validate(clean_customdata=False)
    try: me.shade_smooth()
    except Exception: me.polygons.foreach_set('use_smooth', [True] * len(me.polygons))
    try: me.set_sharp_from_angle(angle=math.radians(38))
    except Exception as e: log('set_sharp_from_angle failed', e)
    attr = me.attributes.get('sharp_edge') or me.attributes.new('sharp_edge', 'BOOLEAN', 'EDGE')
    ek = {tuple(sorted(e.vertices)): e.index for e in me.edges}; vals = [False] * len(me.edges); attr.data.foreach_get('value', vals)
    hit = 0
    for a, b in mb.sharp:
        i = ek.get((min(a, b), max(a, b)))
        if i is not None: vals[i] = True; hit += 1
    attr.data.foreach_set('value', vals); me.update()
    ob = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(ob)
    log(name, 'tris', sum(len(p.vertices) - 2 for p in me.polygons), 'verts', len(me.vertices), 'explicit sharp', hit)
    return ob

def make_mat(name, bimg, oimg, nimg):
    m = bpy.data.materials.new(name)
    try: m.use_nodes = True
    except Exception: pass
    nt = m.node_tree; bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    tb = nt.nodes.new('ShaderNodeTexImage'); tb.image = bimg; tb.location = (-700, 300)
    to = nt.nodes.new('ShaderNodeTexImage'); to.image = oimg; to.location = (-700, 0)
    sep = nt.nodes.new('ShaderNodeSeparateColor'); sep.location = (-400, 0)
    tn = nt.nodes.new('ShaderNodeTexImage'); tn.image = nimg; tn.location = (-700, -300)
    nm = nt.nodes.new('ShaderNodeNormalMap'); nm.location = (-400, -300)
    nt.links.new(tb.outputs['Color'], bsdf.inputs['Base Color'])
    nt.links.new(to.outputs['Color'], sep.inputs['Color'])
    nt.links.new(sep.outputs['Green'], bsdf.inputs['Roughness']); nt.links.new(sep.outputs['Blue'], bsdf.inputs['Metallic'])
    nt.links.new(tn.outputs['Color'], nm.inputs['Color']); nt.links.new(nm.outputs['Normal'], bsdf.inputs['Normal'])
    m.use_backface_culling = True
    return m, tn, nm, bsdf

def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    out = A.out; src = os.path.join(out, 'src'); os.makedirs(src, exist_ok=True)
    nm = A.name
    log('blade len', A.blade_length, 'start', ZS, 'tip z', Z_TIP, 'grip', Z_GB, '->', Z_GT, 'cord turns', CORD_TURNS)
    T = A.tex
    base, orm, nrm = make_textures(T)
    bi = to_image(nm + '_basecolor', base, True, os.path.join(src, nm + '_basecolor.png'))
    oi = to_image(nm + '_orm', orm, False, os.path.join(src, nm + '_orm.png'))
    ni = to_image(nm + '_normal', nrm, False, os.path.join(src, nm + '_normal.png'))
    lb, lo = base, orm
    while lb.shape[0] > A.low_tex: lb, lo = down2(lb), down2(lo)
    lbi = to_image(nm + '_low_basecolor', lb, True, os.path.join(src, nm + '_low_basecolor.png'))
    loi = to_image(nm + '_low_orm', lo, False, os.path.join(src, nm + '_low_orm.png'))
    lni = to_image(nm + '_low_normal', np.dstack([np.full(lb.shape[:2], .5), np.full(lb.shape[:2], .5), np.ones(lb.shape[:2])]).astype(np.float32), False,
                   os.path.join(src, nm + '_low_normal.png'), pack=False)

    mh = MB(); build_blade(mh, True); build_hilt(mh, True)
    ml = MB(); build_blade(ml, False); build_hilt(ml, False)
    hi = make_mesh(nm + '_high', mh); lo_ob = make_mesh(nm + '_low', ml)
    mat_h = make_mat(nm + '_mat', bi, oi, ni)
    mat_l, tn_l, nm_l, bsdf_l = make_mat(nm + '_low_mat', lbi, loi, lni)
    hi.data.materials.append(mat_h[0]); lo_ob.data.materials.append(mat_l)

    if not A.no_bake:
        sc = bpy.context.scene; sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'; sc.cycles.samples = 16
        # the low material's normal input must not read the image being baked
        for l in list(mat_l.node_tree.links):
            if l.to_node == nm_l: mat_l.node_tree.links.remove(l)
        mat_l.node_tree.nodes.active = tn_l
        for o in sc.objects: o.select_set(False)
        hi.select_set(True); lo_ob.select_set(True); bpy.context.view_layer.objects.active = lo_ob
        sc.render.bake.margin = 6
        bpy.ops.object.bake(type='NORMAL', use_selected_to_active=True, cage_extrusion=0.0025, max_ray_distance=0.008, normal_space='TANGENT', margin=6)
        lni.filepath_raw = os.path.join(src, nm + '_low_normal.png'); lni.file_format = 'PNG'; lni.save(); lni.pack()
        mat_l.node_tree.links.new(tn_l.outputs['Color'], nm_l.inputs['Color'])
        log('baked low normal')

    exports = [(hi, 'high'), (lo_ob, 'low')]
    if not A.no_lod2:
        # LOD2: the low mesh collapsed further, one material with a 256 atlas (base colour + ORM). No normal map: at the
        # distances LOD2 is drawn a normal map costs a texture fetch and a tangent attribute for detail nobody can see.
        l2 = lo_ob.copy(); l2.data = lo_ob.data.copy(); l2.name = nm + '_lod2'; bpy.context.scene.collection.objects.link(l2)
        mod = l2.modifiers.new('LOD2', 'DECIMATE'); mod.decimate_type = 'COLLAPSE'; mod.ratio = A.lod2_ratio
        mod.use_collapse_triangulate = True
        for x in bpy.context.scene.objects: x.select_set(False)
        l2.select_set(True); bpy.context.view_layer.objects.active = l2
        bpy.ops.object.modifier_apply(modifier=mod.name)
        b2, o2 = lb, lo
        while b2.shape[0] > A.lod2_tex: b2, o2 = down2(b2), down2(o2)
        b2i = to_image(nm + '_lod2_basecolor', b2, True, os.path.join(src, nm + '_lod2_basecolor.png'))
        o2i = to_image(nm + '_lod2_orm', o2, False, os.path.join(src, nm + '_lod2_orm.png'))
        m2, tn2, nm2, _ = make_mat(nm + '_lod2_mat', b2i, o2i, lni)
        for node in (tn2, nm2): m2.node_tree.nodes.remove(node)
        l2.data.materials.clear(); l2.data.materials.append(m2)
        log(nm + '_lod2', 'tris', sum(len(p.vertices) - 2 for p in l2.data.polygons))
        exports.append((l2, 'lod2'))
    for o, suffix in exports:
        for x in bpy.context.scene.objects: x.select_set(False)
        o.select_set(True); bpy.context.view_layer.objects.active = o
        path = os.path.join(out, f'{nm}_{suffix}.glb')
        kw = dict(filepath=path, export_format='GLB', use_selection=True, export_apply=True, export_yup=True,
                  export_image_format=A.img_format, export_texcoords=True, export_normals=True, export_materials='EXPORT')
        try: bpy.ops.export_scene.gltf(**kw, export_image_quality=88)
        except TypeError: bpy.ops.export_scene.gltf(**kw)
        log('exported', path, os.path.getsize(path), 'bytes')
    lo_ob.hide_set(True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(src, nm + '.blend'), compress=True)
    log('DONE')

main()
