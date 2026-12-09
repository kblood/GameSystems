"""Wheel kit (from A8's a8/wip): tyre with a shaped sidewall and grooved tread, an original cast rim, ventilated brake
disc and a caliper. Parametric in rim diameter / width and tyre width / aspect, and in the rim's spoke style:
'split7' (seven split spokes, the default) or 'multi' (a ring of fine straight spokes; `spokes` sets how many).

Node contract (vehicle_model_spec v2/v3): Steer_<label> (steering carrier at the wheel centre) > Wheel_<label>
(spin pivot) > Tire_<label> (tyre mesh, origin on the axle, local Z along the axle). Calipers hang under Steer_.
"""
import math
from mathutils import Vector

from .base import (revolve, prism, join, boolean, remove, set_mat, apply_mods, cyl, smooth_poly, lerp, smoothstep,
                   loft_rings, empty, link)

import bpy


class WheelSpec:
    def __init__(self, rim_in=18, rim_width_in=8.0, tyre_w=.225, aspect=.40, disc_f=.170, disc_r=.150,
                 style='split7', spokes=None, finish='machined'):
        self.style, self.spokes = style, spokes
        self.finish = finish                        # 'machined' (bare alloy) or 'painted' (silver-painted alloy)
        self.rim_r = rim_in * .0254 / 2
        self.rim_w = rim_width_in * .0254
        self.tyre_w = tyre_w
        self.R = self.rim_r + tyre_w * aspect
        self.disc_f, self.disc_r = disc_f, disc_r


def tire_profile(S, segs_tread=14, grooves=True):
    hw = S.tyre_w / 2
    rb = S.rim_r + .004
    R = S.R
    side_h = R - rb
    pts = [(rb, -hw + .020), (rb + .010, -hw + .006), (rb + .028, -hw - .002), (rb + .40 * side_h, -hw - .006),
           (R - .036, -hw - .006), (R - .018, -hw + .002), (R - .006, -hw + .016)]
    grooves = [-.48, -.16, .16, .48] if grooves else []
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


def build_rim(S, alloy, gloss, chrome, seg=72, win=28, bevel=True):
    """Original cast wheel: S.style 'split7' (7 split spokes) or 'multi' (S.spokes fine straight spokes, 15 by
    default, widening a little towards the rim). Wheel space: axle = +Z, outer face toward +Z."""
    k = S.rim_r / .2413
    kz = S.rim_w / .2159
    prof = [(.2470, -.1110), (.2505, -.1075), (.2413, -.0950), (.2413, -.0600), (.2180, -.0450), (.2160, .0280),
            (.2413, .0450), (.2413, .0930), (.2520, .1065), (.2535, .1105), (.2480, .1130), (.2380, .1085),
            (.2070, .0280), (.2080, -.0470), (.2350, -.1030)]
    prof = [(r * k, z * kz) for r, z in prof]
    barrel = revolve('Rim_Barrel', prof, seg, alloy, close=True, uv=False)
    fprof = [(.236, .1025), (.226, .0990), (.196, .0925), (.150, .0860), (.110, .0815), (.082, .0800),
             (.066, .0830), (.058, .0870), (.046, .0890), (.000, .0890),
             (.000, .0690), (.050, .0670), (.085, .0570), (.130, .0560), (.170, .0610), (.205, .0700),
             (.228, .0790), (.236, .0890)]
    fprof = [(r * k, z * kz) for r, z in fprof]
    face = revolve('Rim_Face', fprof, int(seg * 1.15), alloy, close=True, uv=False)
    wins = []
    n = 7

    def window(centre, half_angle, r0, r1, kk=10):
        lo, hi = [], []
        for i in range(kk + 1):
            t = i / kk
            r = lerp(r0, r1, t)
            h = half_angle(r, t)
            lo.append((r, centre - h))
            hi.append((r, centre + h))
        pts = lo + hi[::-1]
        return smooth_poly([(r * math.cos(a), r * math.sin(a)) for r, a in pts], win)
    if getattr(S, 'style', 'split7') == 'multi':
        n = S.spokes or 15
        sw0, sw1 = .010 * k, .014 * k               # spoke width at the hub ring and at the rim
        for i in range(n):
            def half(r, t):
                return math.pi / n - lerp(sw0, sw1, t) / (2 * r)
            wins.append(prism('win', window(2 * math.pi * (i + .5) / n, half, .094 * k, .226 * k, kk=8),
                              'z', -.2, .3))
    else:
        spoke = .019 * k
        for i in range(n):
            a = 2 * math.pi * i / n
            wins.append(prism('win', window(a, lambda r, t: lerp(.0, .030, smoothstep(.0, 1., t)) + .004,
                                            .150 * k, .222 * k), 'z', -.2, .3))
            def big(r, t):
                return math.pi / n - (lerp(.0, .030, smoothstep(0, 1, t)) + .004) - spoke / r - .006 * (1 - t)
            wins.append(prism('win', window(a + math.pi / n, big, .092 * k, .224 * k), 'z', -.2, .3))
    w0 = join(wins)
    boolean(face, w0, 'DIFFERENCE', keep_cutter_faces=True)
    remove(w0)
    set_mat(face, alloy)
    if bevel:                                       # (a 2 mm bevel on the spoke edges: the renders only)
        bev = face.modifiers.new('edge', 'BEVEL')
        bev.width = .002
        bev.segments = 1
        bev.limit_method = 'ANGLE'
        bev.angle_limit = math.radians(40)
    wn = face.modifiers.new('wn', 'WEIGHTED_NORMAL')
    wn.keep_sharp = True
    apply_mods(face)
    cap = revolve('Rim_Cap', [(.000, .0935 * kz), (.026, .0930 * kz), (.032, .0905 * kz), (.034, .0870 * kz),
                              (.034, .0840 * kz)], 40, gloss, uv=False)
    lugs = []
    for i in range(5):
        a = 2 * math.pi * i / 5 + math.pi / 10
        lugs.append(cyl('lug', (.050 * math.cos(a), .050 * math.sin(a), .088 * kz), .0095, .014, 'z', chrome, verts=6))
    rim = join([barrel, face], 'Rim_proto')
    hub = join([cap] + lugs, 'Hub_proto')
    return rim, hub


def build_disc(radius, thick, rotor, seg=64):
    ri = radius - .066
    plate = .0085
    hz = thick / 2
    rings = []
    for z0 in (-hz, hz - plate):
        rings.append(revolve('disc', [(ri, z0), (radius, z0), (radius, z0 + plate), (ri, z0 + plate)], seg, rotor,
                             close=True, uv=False))
    hat = revolve('hat', [(.068, .040), (ri + .004, .040), (ri + .004, hz), (ri - .004, hz), (ri - .004, .034),
                          (.072, .034), (.072, .018), (.064, .018)], max(16, seg * 5 // 8), rotor, close=True,
                 uv=False)
    return join(rings + [hat], 'Disc_proto')


def build_caliper(radius, thick, mat):
    span = .60
    r0, r1 = radius - .050, radius + .020
    z0, z1 = -thick / 2 - .028, thick / 2 + .032
    rings = []
    for i in range(9):
        a = -span / 2 + span * i / 8
        b = 1 + .05 * math.sin(math.pi * i / 8)
        sec = [(r0, z0), (r1 * b, z0), (r1 * b + .004, (z0 + z1) / 2), (r1 * b, z1), (r0, z1)]
        rings.append([Vector((r * math.cos(a), r * math.sin(a), z)) for r, z in sec])
    o = loft_rings('Caliper_proto', rings, mat, close_ends=True, cyclic=True)
    s = o.modifiers.new('sub', 'SUBSURF')
    s.levels = 1
    apply_mods(o)
    return o


def instance(proto, name, parent, loc, rot):
    o = bpy.data.objects.new(name, proto.data)
    link(o, parent)
    o.location = loc
    o.rotation_euler = rot
    return o


def build_wheelset(root, S, centres, mats, inset=0.0, res=1.):
    """centres: {label: (x, y, z)} wheel centres. mats: dict rubber, alloy, gloss, chrome, rotor, caliper.
    res: the resolution (1: the review renders; the runtime LODs build lower, every revolve evenly, so the rim lip and
    the tyre stay round: a decimate down to their budget left them 16-sided). Below .75 the tread loses its grooves.
    Returns {label: (steer_empty, wheel_empty)}."""
    n = lambda k, lo: max(lo, int(round(k * res)))  # noqa: E731
    rim, hub = build_rim(S, mats['alloy'], mats['gloss'], mats['chrome'], seg=n(72, 24), win=n(28, 10),
                          bevel=res >= .75)
    tire = revolve('Tire_proto', tire_profile(S, segs_tread=n(14, 4), grooves=res >= .75), n(84, 32), mats['rubber'])
    protos = dict(rim=rim, hub=hub, tire=tire,
                  disc_f=build_disc(S.disc_f, .030, mats['rotor'], seg=n(64, 24)),
                  disc_r=build_disc(S.disc_r, .024, mats['rotor'], seg=n(64, 24)),
                  cal_f=build_caliper(S.disc_f, .030, mats['caliper']),
                  cal_r=build_caliper(S.disc_r, .024, mats['caliper']))
    for o in protos.values():
        o.hide_render = True
        o.hide_set(True)
    out = {}
    for label, (x, y, z) in centres.items():
        side = 1 if x > 0 else -1
        steer = empty('Steer_' + label, (x, y, z), root)
        wheel = empty('Wheel_' + label, (0, 0, 0), steer)
        rot = (0, side * math.pi / 2, 0)
        off = -side * inset
        instance(protos['tire'], 'Tire_' + label, wheel, (off, 0, 0), rot)
        instance(protos['rim'], 'Wheel_%s_Rim' % label, wheel, (off, 0, 0), rot)
        instance(protos['hub'], 'Wheel_%s_Hub' % label, wheel, (off, 0, 0), rot)
        front = label[0] == 'F'
        instance(protos['disc_f' if front else 'disc_r'], 'Wheel_%s_BrakeDisc' % label, wheel,
                 (off - side * .052, 0, 0), rot)
        cal = instance(protos['cal_f' if front else 'cal_r'], 'Steer_%s_BrakeCaliper' % label, steer,
                       (off - side * .052, 0, 0), rot)
        cal.rotation_euler = (0, side * math.pi / 2, 0)
        cal.rotation_mode = 'XYZ'
        # caliper sits behind the axle (trailing) at the top-rear
        cal.rotation_euler.rotate_axis('Z', math.radians(110 if front else 70))
        out[label] = (steer, wheel)
    return out, protos
