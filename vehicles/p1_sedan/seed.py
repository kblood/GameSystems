"""P1 sedan: the M0 surfacing example car (an original compact four-door sedan, not modelled on any real car).

This module is only the agent-written SEED. `scripts/carkit_build.py --vehicle p1_sedan --reseed` turns it into
vehicles/p1_sedan/design.blend, and every build reads the .blend, so edits made in Blender's viewport win until the
next --reseed. Coordinates are Blender metres: +Z up, -Y forward, the +x (left) half is drawn and mirrored.

Design intent (original): a compact sedan with a long-hood-for-its-size stance, a strong shoulder line running from
the headlamp to the taillamp over both wheels, a gently rising beltline, a six-light glasshouse with a gloss-black
B pillar, a fastback C pillar that flows into a short ducktail deck, slim lamps that wrap the corners with one
angled kink, a thin upper grille slot over a wider lower trapezoid intake, and separate L-shaped taillamps that run
onto the boot lid.
"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'scripts'))
from carkit.design import Line, PlanPath, outline  # noqa: E402

# ---------------------------------------------------------------- platform P1 (compact) hard points
WB = 2.72
YF, YR = -WB / 2, WB / 2
TRACK = 1.57
TYRE = dict(rim_in=18, rim_width_in=8.0, tyre_w=.225, aspect=.45)
R_TYRE = 18 * .0254 / 2 + .225 * .45          # .3299
ZW = R_TYRE                                    # wheel centre height at design ride height
ARCH = dict(r=.360, zc=.336)
DROP = .025                                    # body lowered against the wheels after drawing (stance)


def circle(cy, cz, r, n=20, squash=1.0):
    """Control points of a closed uniform cubic B-spline that lies on a circle of radius r (side view)."""
    k = 3 / (2 + math.cos(2 * math.pi / n))     # control polygon radius so the curve sits on r
    return [(cy + r * k * math.cos(a), cz + r * k * squash * math.sin(a))
            for a in (2 * math.pi * i / n for i in range(n))]


SEED = {
    'lines': {
        # side silhouette top (x = 0): nose, hood, windshield, roof, backlight, deck, tail. Top and Bottom meet at
        # the nose and tail seams, where the sections collapse to a flat line across the face: keep those two
        # points in a band no shut line or graphic edge runs along (nose: between the intake and the grille slot;
        # tail: in the bumper between the diffuser and the bumper split), or the cuts there tear
        'Top': [(0, -2.300, .625), (0, -2.299, .652), (0, -2.293, .686), (0, -2.281, .718), (0, -2.262, .746),
                (0, -2.235, .768), (0, -2.195, .787), (0, -2.140, .808), (0, -1.900, .852), (0, -1.500, .905),
                (0, -1.150, .945), (0, -0.960, .970), (0, -0.880, .990), (0, -0.780, 1.045), (0, -0.520, 1.185),
                (0, -0.260, 1.325), (0, -0.090, 1.400), (0, 0.100, 1.432), (0, 0.400, 1.446), (0, 0.720, 1.430),
                (0, 0.950, 1.392), (0, 1.150, 1.318), (0, 1.400, 1.200), (0, 1.620, 1.112), (0, 1.800, 1.068),
                (0, 1.900, 1.056), (0, 2.020, 1.054), (0, 2.140, 1.058), (0, 2.220, 1.066), (0, 2.255, 1.062),
                (0, 2.275, 1.044), (0, 2.292, 1.000), (0, 2.309, .930), (0, 2.323, .850), (0, 2.333, .760),
                (0, 2.339, .660), (0, 2.340, .570), (0, 2.340, .495)],
        # side silhouette bottom (x = 0): a crisp chin and rear valance, flat floor
        'Bottom': [(0, -2.300, .625), (0, -2.300, .585), (0, -2.297, .520), (0, -2.291, .440), (0, -2.282, .360),
                   (0, -2.268, .296), (0, -2.248, .250), (0, -2.220, .220), (0, -2.150, .192), (0, -1.900, .178), (0, -1.500, .158), (0, -0.800, .142),
                   (0, 0.000, .138), (0, 0.800, .142), (0, 1.500, .165), (0, 1.850, .200), (0, 2.050, .235),
                   (0, 2.200, .268), (0, 2.275, .300), (0, 2.312, .350), (0, 2.332, .410), (0, 2.340, .455),
                   (0, 2.340, .495)],
        # plan: maximum half width and the height where it occurs; haunches over both axles, narrower doors
        'Width': [(.550, -2.300, .52), (.680, -2.296, .52), (.780, -2.278, .53), (.845, -2.240, .54),
                  (.880, -2.180, .55), (.897, -2.090, .55), (.905, -1.950, .55), (.907, -1.600, .55),
                  (.906, -1.360, .55), (.899, -1.100, .55), (.888, -0.800, .55), (.884, -0.400, .555),
                  (.884, 0.200, .56), (.890, 0.600, .565), (.902, 0.950, .575), (.910, 1.300, .585),
                  (.910, 1.600, .59), (.905, 1.850, .595), (.893, 2.030, .60), (.872, 2.150, .61),
                  (.835, 2.235, .625), (.775, 2.295, .64), (.700, 2.328, .66), (.620, 2.340, .68)],
        # rocker / sill crown: tucked 4-5 cm inside the body so the lower body reads in shadow
        'Sill': [(.560, -2.300, .515), (.660, -2.297, .44), (.750, -2.278, .36), (.805, -2.230, .30),
                 (.835, -2.100, .27), (.848, -1.750, .245), (.850, -1.200, .218), (.850, -0.600, .205),
                 (.850, 0.500, .205), (.851, 1.000, .212), (.853, 1.500, .236), (.848, 1.900, .27),
                 (.832, 2.150, .31), (.790, 2.280, .37), (.700, 2.330, .47), (.600, 2.340, .60)],
        # shoulder crease: headlamp to taillamp, over both wheels; follows the haunches in plan
        # Shoulder and Belt run the full length and roll down the nose and tail faces just under the centre line,
        # like the hood and deck edges do: a line that stops short, or rides level with the centre line where it
        # drops, makes the section rule bend sharply there (a lip, and bullseyes in the zebra)
        'Shoulder': [(.62, -2.300, .600), (.70, -2.293, .660), (.785, -2.272, .710), (.845, -2.230, .748),
                     (.872, -2.150, .775), (.880, -2.050, .795),
                     (.886, -1.800, .820), (.884, -1.360, .845), (.872, -1.000, .858), (.860, -0.500, .870),
                     (.858, 0.200, .888), (.866, 0.700, .903), (.880, 1.100, .917), (.887, 1.400, .928),
                     (.884, 1.800, .943), (.866, 2.060, .950), (.840, 2.185, .948), (.800, 2.250, .935),
                     (.750, 2.288, .905), (.700, 2.315, .840), (.660, 2.334, .700), (.640, 2.340, .620)],
        # beltline (the body-side edge of the glasshouse; hood and deck edge in front of / behind the cabin)
        # in front of and behind the cabin it is the hood and deck edge: 3-4.5 cm under the centre line, so both
        # crown (level with the centre line they read flat and boxy); it kicks up into the A-pillar foot
        'Belt': [(.640, -2.300, .600), (.672, -2.291, .660), (.700, -2.276, .700), (.725, -2.250, .735),
                 (.748, -2.200, .762), (.765, -2.000, .800), (.785, -1.600, .847),
                 (.800, -1.200, .894), (.815, -0.920, .945), (.825, -0.800, .975), (.826, -0.400, .985),
                 (.826, 0.200, .995), (.825, 0.800, 1.010), (.822, 1.200, 1.030), (.812, 1.500, 1.050),
                 (.796, 1.700, 1.050), (.778, 1.950, 1.012), (.755, 2.150, 1.012), (.735, 2.235, 1.018),
                 (.713, 2.272, 1.000), (.692, 2.296, .945), (.670, 2.316, .850), (.650, 2.333, .720),
                 (.640, 2.340, .620)],
        # roof rail: A pillar, cant rail, C pillar (the greenhouse exists where this line is above the belt; it
        # must end on or under the belt at both ends, or the greenhouse would stop with a step)
        'RoofRail': [(.843, -0.800, .978), (.833, -0.720, 1.010), (.795, -0.520, 1.120), (.748, -0.320, 1.240),
                     (.705, -0.140, 1.322), (.678, 0.050, 1.383), (.668, 0.400, 1.400), (.664, 0.750, 1.385),
                     (.662, 0.980, 1.335), (.672, 1.180, 1.255), (.700, 1.400, 1.150), (.730, 1.600, 1.085),
                     (.752, 1.740, 1.045), (.766, 1.840, 1.012), (.774, 1.920, .995)],
    },
    'graphics': {},   # filled by make_graphics() below
    'props': {
        'vehicle_id': 'p1_sedan',
        'platform': 'p1_compact',
        'class': 'car',
        'platform_hardpoints': {
            'wheelbase': WB, 'track_f': TRACK, 'track_r': TRACK,
            # contract: L is -X (the RHD driver's side, door_fl), R is +X
            'wheel_centres': {'FL': [-TRACK / 2, YF, ZW], 'FR': [TRACK / 2, YF, ZW],
                              'RL': [-TRACK / 2, YR, ZW], 'RR': [TRACK / 2, YR, ZW]},
            'tyre': TYRE, 'arch': ARCH, 'driver_side': -1,
            'body_drop': DROP, 'parcel_shelf': [1.01, 1.77, 1.02],
        },
        'section': {'roof_fillet': .045, 'a_fillet': .028, 'floor_in': .040, 'rocker_r': .012,
                    'sill_face': .070, 'gh_grow': .16, 'smooth_u': .04},
        'kits': {'mirror': [-0.690, .972 - DROP], 'plate_front': .418 - DROP, 'plate_rear': .735 - DROP},
        'deform': {
            'bow_front': [.055, .80, -2.25, -1.75],
            'bow_rear': [.045, .80, 2.28, 1.85],
            'flares': [[YF, .330, .400, .016, .07], [YR, .330, .400, .020, .08]],
            'flare_top': .86 - DROP,
            'swages': [],   # a body-side swage (y0, z0, y1, z1, depth, width, ramp) read as a dent at .010; left out
        },
    },
}


# ---------------------------------------------------------------- graphics (shut lines, glass, lamps, grille)
def make_graphics(lines):
    L = {k: Line(k, v) for k, v in lines.items()}
    plan = PlanPath(L['Width'])
    RR, BL = L['RoofRail'], L['Belt']

    def s_side(y):
        """Wrap-view coordinate of the body side at station y."""
        return float(plan.s_of([L['Width'].x(y)], [y])[0])

    def rr(y, d):
        return (y, float(RR.z(y) - d))

    def bl(y, d):
        return (y, float(BL.z(y) + d))

    g = {}
    g['GS_ArchF'] = circle(YF, ARCH['zc'], ARCH['r'], squash=.97)
    g['GS_ArchR'] = circle(YR, ARCH['zc'], ARCH['r'], squash=.97)

    # doors: framed doors whose frames follow the roof rail; B pillar between them
    a_pillar = [rr(y, .014) for y in (-0.72, -0.58, -0.44, -0.30, -0.16, -0.02)]
    g['GS_DoorF'] = outline([(-0.915, .240, .02), (-0.892, .962, .02), (-0.795, .995, .015)]
                            + [(y, z, .03) for y, z in a_pillar]
                            + [(0.120, float(RR.z(.12) - .014), .02), (0.148, 1.20, .02), (0.163, .80, .02),
                               (0.168, .240, .02)])
    g['GS_DoorR'] = outline([(0.182, .240, .02), (0.177, .80, .02), (0.162, 1.20, .02),
                             (0.150, float(RR.z(.15) - .014), .02)]
                            + [(y, float(RR.z(y) - .014), .04) for y in (0.35, 0.55, 0.75)]
                            + [(0.940, float(RR.z(.94) - .014), .02), (0.953, 1.20, .02), (0.956, .70, .02),
                               (0.954, .240, .02)])
    # side glass (DLO): inside the door frames; quarter glass in the C pillar
    g['GS_DLO_F'] = outline([bl(-0.700, .010) + (.012,), bl(0.105, .010) + (.012,), rr(0.105, .045) + (.015,)]
                            + [rr(y, .045) + (.05,) for y in (-0.10, -0.25, -0.40)]
                            + [rr(-0.560, .047) + (.02,), rr(-0.665, .050) + (.012,)])
    g['GS_DLO_R'] = outline([bl(0.225, .010) + (.012,), bl(0.905, .010) + (.012,), rr(0.905, .045) + (.015,)]
                            + [rr(y, .045) + (.05,) for y in (0.70, 0.45)]
                            + [rr(0.225, .045) + (.015,)])
    g['GS_DLO_Q'] = outline([bl(0.985, .011) + (.012,), bl(1.40, .011) + (.03,), rr(1.545, .052) + (.02,),
                             rr(1.30, .046) + (.04,), rr(0.985, .045) + (.015,)])
    # flush door handles just under the shoulder crease
    g['GS_HandleF'] = outline([(-0.330, .834, .012), (-0.170, .834, .012), (-0.170, .861, .012), (-0.330, .861, .012)])
    g['GS_HandleR'] = outline([(0.600, .856, .012), (0.760, .856, .012), (0.760, .883, .012), (0.600, .883, .012)])
    # fuel flap: left rear quarter (+x only, see the recipe)
    g['GS_FuelFlap'] = outline([(1.585, .715, .03), (1.745, .715, .03), (1.745, .868, .03), (1.585, .868, .03)])

    # headlamps: slim, wrap the corner, one angled kink in the lower edge
    sF = {y: s_side(y) for y in (-2.20, -2.16, -2.10, -2.06, -2.03, -1.98, -1.95, -1.80, -1.66, -1.62, -1.60, -1.50)}
    g['GW_HeadL'] = outline([(.330, .712, .012), (.330, .752, .012), (.600, .764, .03), (sF[-2.20], .778, .04),
                             (sF[-2.10], .792, .03), (sF[-2.03], .797, .006), (sF[-2.06], .784, .02),
                             (sF[-2.16], .748, .01), (.660, .700, .04)])
    # hood: plan outline, and its front edge drawn in the wrap view so it meets the lamps and the grille slot
    g['GT_Hood'] = outline([(-.25, -2.45, 0), (.90, -2.45, .02), (.895, -2.17, .04), (.800, -2.06, .06),
                            (.762, -1.90, .10), (.786, -1.50, .10), (.800, -1.10, .05), (.806, -0.945, .015),
                            (-.25, -0.940, 0)])
    g['GW_HoodF'] = outline([(-.10, .746, 0), (.300, .746, .01), (.345, .730, .01), (sF[-2.06], .772, .02),
                             (sF[-1.95], .800, .04), (sF[-1.60], .830, .02), (3.0, .830, 0), (3.0, 3.0, 0),
                             (-.10, 3.0, 0)])
    g['GT_Cowl'] = outline([(-.25, -0.952, 0), (.830, -0.952, .01), (.830, -0.860, .01), (-.25, -0.860, 0)])
    # windshield and backlight: plan outlines inside the A and C pillars
    ws = [(float(RR.x(y) - .052), y, .06) for y in (-0.70, -0.55, -0.40, -0.25)]
    g['GT_Windshield'] = outline([(-.25, -0.882, 0), (.55, -0.872, .06), (.770, -0.800, .03)] + ws
                                 + [(float(RR.x(-.13) - .056), -0.128, .03), (.40, -0.108, .1), (-.25, -0.104, 0)])
    bk = [(float(RR.x(y) - .068), y, .08) for y in (1.15, 1.35, 1.55, 1.70)]
    g['GT_Backlight'] = outline([(-.25, 0.995, 0), (.50, 0.990, .1), (float(RR.x(.99) - .066), 1.005, .03)] + bk
                                + [(float(RR.x(1.785) - .075), 1.788, .03), (.45, 1.796, .1), (-.25, 1.798, 0)])
    # boot lid: plan outline on the deck and rear-view outline down the tail (intersected in the recipe)
    g['GT_Trunk'] = outline([(-.25, 1.848, 0), (.58, 1.856, .06), (.668, 1.905, .03), (.675, 2.60, 0), (-.25, 2.60, 0)])
    g['GR_Trunk'] = outline([(-.25, .655, 0), (.58, .655, .04), (.662, .725, .03), (.672, 1.60, 0), (-.25, 1.60, 0)])
    # taillamps: L shape, wrap the corner; the inner part rides on the boot lid
    sR = {y: s_side(y) for y in (1.62, 1.66, 1.68, 1.80, 1.84, 2.00, 2.16, 2.18, 2.20)}
    L_ = plan.length
    g['GW_TailL'] = outline([(sR[2.16], .962, .015), (L_ + .10, .967, 0), (L_ + .10, .940, 0), (L_ - .58, .935, .03),
                             (L_ - .76, .912, .015), (L_ - .80, .780, .02), (sR[2.18], .780, .02)])

    # bumpers: wrap-view regions; their top edges meet the hood, lamps and boot already cut
    g['GW_BumperF'] = outline([(-.10, -1.0, 0), (sF[-1.62], -1.0, 0), (sF[-1.66], .50, .02), (sF[-1.80], .615, .08),
                               (sF[-1.98], .712, .06), (sF[-2.10], .770, .01), (-.10, .770, 0)])
    g['GW_BumperR'] = outline([(sR[1.62], -1.0, 0), (plan.length + .10, -1.0, 0), (plan.length + .10, .600, 0),
                               (sR[2.20], .600, .06), (sR[2.00], .592, .1), (sR[1.84], .555, .08),
                               (sR[1.66], .470, .02)])
    # black lower garnishes: side sill (ends inside both wheel openings), front lip, rear diffuser
    g['GS_SillTrim'] = outline([(-1.10, -1.0, 0), (1.10, -1.0, 0), (1.10, .296, 0), (-1.10, .282, 0)])
    g['GF_Lip'] = outline([(-.25, -1.0, 0), (.69, -1.0, 0), (.69, .246, .03), (.42, .236, .12), (-.25, .236, 0)])
    g['GR_Diffuser'] = outline([(-.25, -1.0, 0), (.66, -1.0, 0), (.66, .350, .04), (.48, .398, .12),
                                (-.25, .398, 0)])
    # corner air inlets beside the intake (wrap view)
    g['GW_VentF'] = outline([(.640, .345, .02), (.715, .345, .02), (.740, .515, .02), (.655, .515, .02)])
    # front: upper grille slot and lower trapezoid intake (front view)
    g['GF_Grille'] = outline([(-.25, .700, 0), (.262, .700, .016), (.262, .735, .016), (-.25, .735, 0)])
    g['GF_Intake'] = outline([(-.25, .285, 0), (.520, .285, .05), (.430, .548, .035), (-.25, .548, 0)])
    return g


# stance: the graphics are drawn against the key lines at design height, then the whole body (lines and every
# side / front / rear / wrap graphic) drops by DROP against the wheels; plan graphics and the arch circles stay put
SEED['graphics'] = {k: (v if k.startswith(('GT_', 'GS_Arch')) else [(a, b - DROP) for a, b in v])
                    for k, v in make_graphics(SEED['lines']).items()}
SEED['lines'] = {k: [(x, y, z - DROP) for x, y, z in v] for k, v in SEED['lines'].items()}
