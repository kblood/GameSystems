"""Skarv GT: an original two-door sports coupe for OpenCity (CC0; not modelled on any real car or brand).

This module is only the agent-written SEED. `scripts/carkit_build.py --vehicle skarv_gt --reseed [--variant A|B]`
turns it into vehicles/skarv_gt/design.blend, and every build reads the .blend. Coordinates are Blender metres: +Z up,
-Y forward, the +x (left) half is drawn and mirrored. Lines and graphics are drawn in base coordinates: the deform
stage (plan bows, arch flares, ledges) moves them with the surface.

Two design directions were drawn side by side for the look gate (CARKIT_VARIANT); the owner chose B, the default
(A stays for reference):
  A  front-mid-engine GT: a long, low bonnet, the cabin set back over the rear axle, a fastback roof that runs into a
     short tail with an integral ducktail lip, a crisp shoulder that kicks up into wide rear haunches, slim wrapped
     headlamps over a wide framed lower grille, and a full-width tail light bar under the lip.
  B  mid-engine: a short, low nose, the cabin pushed forward, a canopy that flows into a long glazed engine cover,
     deep side intakes ahead of the rear wheels, and a high tail with a full-width lip over a big diffuser.
"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'scripts'))
from carkit.design import Line, PlanPath, outline  # noqa: E402

VARIANT = os.environ.get('CARKIT_VARIANT', 'B').upper()


def circle(cy, cz, r, n=20, squash=1.0):
    """Control points of a closed uniform cubic B-spline that lies on a circle of radius r (side view)."""
    k = 3 / (2 + math.cos(2 * math.pi / n))
    return [(cy + r * k * math.cos(a), cz + r * k * squash * math.sin(a))
            for a in (2 * math.pi * i / n for i in range(n))]


def _ss(e0, e1, v):
    t = min(1., max(0., (v - e0) / (e1 - e0)))
    return t * t * (3 - 2 * t)


class Wrap:
    """Wrap-view helpers on the drawn plan (carkit.design.PlanPath): sX(x) the wrap coordinate where the outline first
    reaches |x| = x across the nose; sB(b) where it stands b metres behind the nose face; sR(y) the body side at
    station y; rs(d) d metres back from the tail centre along the outline; L its length."""

    def __init__(self, width_pts):
        self.W = Line('Width', width_pts)
        self.plan = PlanPath(self.W)
        P, s = self.plan.P, self.plan.s
        self.L = float(self.plan.length)
        f = P[:, 1] <= P[:, 1].min() + 1.2
        self._fx = np.maximum.accumulate(P[f, 0])
        self._fy = P[f, 1]
        self._fs = s[f]
        self.y_tip = float(P[0, 1])

    def sX(self, x):
        return float(np.interp(x, self._fx, self._fs))

    def sB(self, b):
        y = self.y_tip + b
        return float(np.interp(y, np.maximum.accumulate(self._fy), self._fs))

    def sR(self, y):
        return float(self.plan.s_of([float(self.W.x(y))], [y])[0])

    def rs(self, d):
        return self.L - d


# ======================================================================================== direction A: front-mid GT
def design_A():
    WB = 2.60
    YF, YR = -1.27, 1.33
    TRACK = 1.64
    # 255/35 R20 on all four corners
    TYRE = dict(rim_in=20, rim_width_in=9.0, tyre_w=.255, aspect=.35)
    R_TYRE = 20 * .0254 / 2 + .255 * .35           # .3433
    ZW = R_TYRE
    ARCH = dict(r=.372, zc=.352)
    Y0, Y1 = -2.00, 2.26                            # drawn nose face and tail face stations

    lines = {
        # side silhouette top (x = 0): a face raked back 26 cm from the nose seam (z .40, inside the grille opening)
        # to the bonnet's leading edge at 64 cm, a long bonnet rising 14 cm to the cowl, a 23-degree windscreen,
        # the roof's peak behind the driver's head (1.234 m), then one fastback arc down to a lip at 94 cm and a tail
        # face that leans forward 7 cm from the tail seam (z .50, in the bumper between the diffuser and the bumper
        # split) up to the lip. (A face standing within a few millimetres of vertical folded the corners where the
        # key lines all ended at one station)
        'Top': [(0, Y0, .400), (0, Y0 + .008, .440), (0, Y0 + .022, .480), (0, Y0 + .042, .518),
                (0, Y0 + .068, .552), (0, Y0 + .100, .580), (0, Y0 + .140, .602), (0, Y0 + .190, .620),
                (0, Y0 + .260, .636), (0, -1.60, .665), (0, -1.40, .705), (0, -1.20, .732), (0, -1.00, .755),
                (0, -.85, .771), (0, -.72, .786), (0, -.62, .802), (0, -.54, .836), (0, -.40, .900),
                (0, -.22, .985), (0, -.04, 1.064), (0, .14, 1.130), (0, .32, 1.184), (0, .50, 1.220),
                (0, .66, 1.234), (0, .80, 1.230), (0, .95, 1.208), (0, 1.10, 1.172), (0, 1.26, 1.122),
                (0, 1.42, 1.066), (0, 1.60, 1.010), (0, 1.76, .972), (0, 1.90, .950), (0, 2.02, .940),
                (0, 2.110, .938), (0, 2.165, .940), (0, 2.192, .938), (0, 2.206, .925), (0, 2.216, .895),
                (0, 2.226, .852), (0, 2.236, .800), (0, 2.245, .735), (0, 2.252, .665), (0, 2.257, .595),
                (0, 2.259, .540), (0, Y1, .500)],
        # side silhouette bottom (x = 0): the chin tucks back under the seam to a splitter 13 cm off the ground, a
        # flat floor 11 cm up, and a diffuser ramp rising from behind the rear axle to the tail seam
        'Bottom': [(0, Y0, .400), (0, Y0 + .001, .368), (0, Y0 + .005, .332), (0, Y0 + .012, .296),
                   (0, Y0 + .022, .262), (0, Y0 + .035, .228), (0, Y0 + .052, .198), (0, Y0 + .075, .172),
                   (0, Y0 + .120, .150), (0, -1.75, .136), (0, -1.50, .126), (0, -1.00, .116), (0, .00, .112),
                   (0, 1.00, .116), (0, 1.45, .128), (0, 1.75, .150), (0, 1.98, .185), (0, 2.12, .232),
                   (0, 2.20, .285), (0, 2.235, .340), (0, 2.251, .395), (0, 2.258, .450), (0, Y1, .500)],
        # plan: maximum half width and the height where it occurs. Front fenders 96 cm out over the front axle, a
        # waist at the doors (93 cm), wide rear haunches (98.6 cm) over the rear axle; the widest point climbs
        # towards the tail and stands highest over the haunches. Both ends start a little behind the seams, on the
        # raked faces
        'Width': [(.500, Y0 + .020, .470), (.585, Y0 + .026, .478), (.668, Y0 + .044, .492), (.745, Y0 + .080, .512),
                  (.815, Y0 + .140, .535), (.873, Y0 + .240, .556), (.918, Y0 + .380, .574), (.948, -1.46, .588),
                  (.960, -1.27, .595), (.955, -1.05, .590), (.938, -.75, .575), (.928, -.40, .565),
                  (.928, -.05, .565), (.938, .30, .578), (.958, .70, .610), (.978, 1.05, .650),
                  (.986, 1.33, .668), (.982, 1.58, .680), (.962, 1.80, .690), (.925, 1.98, .698),
                  (.868, 2.10, .702), (.795, 2.175, .700), (.715, 2.218, .692), (.640, 2.240, .680),
                  (.580, 2.250, .668)],
        # rocker crown: 4-5 cm inside the widest point along the doors, pulled in more ahead of and behind the
        # arches so the bumper corners turn under
        'Sill': [(.450, Y0 + .001, .385), (.505, Y0 + .004, .340), (.575, Y0 + .018, .290), (.665, Y0 + .058, .245),
                 (.760, Y0 + .150, .215), (.835, -1.62, .198), (.872, -1.20, .190), (.884, -.70, .180),
                 (.884, .00, .176), (.888, .70, .180), (.900, 1.20, .192), (.902, 1.55, .210),
                 (.870, 1.85, .245), (.790, 2.05, .292), (.700, 2.17, .350), (.630, 2.238, .430),
                 (.570, 2.256, .540)],
        # shoulder crease: up the face corner from the bumper, over the front wheel (2 cm over the arch, 74.5 cm up),
        # level along the door, then kicking up over the rear haunch (84 cm) and round and down the tail face; about
        # 2 cm inside the widest point. It stays 2 cm or more under the belt (above it, the hood's edge was a gutter
        # between the wing and the bonnet: a fold over the front wheel)
        'Shoulder': [(.560, Y0 + .020, .505), (.620, Y0 + .030, .545), (.690, Y0 + .048, .580),
                     (.760, Y0 + .080, .608), (.830, Y0 + .140, .636), (.888, Y0 + .245, .662), (.928, -1.55, .700),
                     (.945, -1.27, .742), (.938, -1.00, .742), (.918, -.65, .737), (.905, -.30, .738),
                     (.905, .05, .748), (.918, .40, .768), (.940, .75, .796), (.958, 1.05, .820),
                     (.965, 1.33, .834), (.958, 1.58, .842), (.932, 1.80, .850), (.890, 1.96, .858),
                     (.835, 2.07, .866), (.775, 2.145, .868), (.725, 2.190, .850), (.690, 2.215, .810),
                     (.665, 2.232, .745), (.645, 2.245, .670), (.632, 2.254, .600)],
        # beltline: the bonnet's edge ahead of the cabin (the wing tops stand 2 cm over the shoulder and 3 cm over
        # the bonnet's centre, which lies in a shallow valley between them), the side glass's lower edge along the
        # cabin rising 8 cm to the rear, and the deck's edge behind it; it rolls down both faces with the shoulder.
        # It narrows to the A-pillar foot (a 1.58 m windscreen base, not the body's full width)
        'Belt': [(.600, Y0 + .022, .505), (.612, Y0 + .034, .548), (.632, Y0 + .052, .583), (.668, Y0 + .082, .612),
                 (.715, Y0 + .140, .640), (.760, Y0 + .250, .668), (.790, -1.55, .718), (.815, -1.27, .764),
                 (.810, -1.00, .778), (.802, -.80, .787), (.798, -.66, .795), (.804, -.52, .812),
                 (.816, -.30, .830), (.826, .00, .846), (.830, .30, .858), (.826, .60, .872),
                 (.812, .90, .890), (.792, 1.15, .904), (.768, 1.42, .914), (.742, 1.68, .921),
                 (.718, 1.90, .926), (.698, 2.05, .929), (.682, 2.140, .931), (.670, 2.185, .925),
                 (.660, 2.210, .895), (.650, 2.230, .830), (.640, 2.244, .740), (.633, 2.252, .660),
                 (.630, 2.254, .600)],
        # roof rail: A pillar, cant rail (62.6 cm out at the roof: the greenhouse tapers in hard over the shoulders),
        # and the fastback's edge widening down to the deck; it starts and ends on the belt
        'RoofRail': [(.792, -.60, .792), (.776, -.50, .850), (.748, -.32, .930), (.712, -.14, 1.006),
                     (.676, .04, 1.074), (.650, .22, 1.128), (.634, .40, 1.166), (.626, .58, 1.186),
                     (.626, .72, 1.188), (.634, .88, 1.170), (.648, 1.04, 1.134), (.666, 1.20, 1.082),
                     (.690, 1.38, 1.020), (.712, 1.54, .968), (.728, 1.66, .938), (.738, 1.74, .921)],
    }
    hp = {
        'wheelbase': WB, 'track_f': TRACK, 'track_r': TRACK,
        'wheel_centres': {'FL': [-TRACK / 2, YF, ZW], 'FR': [TRACK / 2, YF, ZW],
                          'RL': [-TRACK / 2, YR, ZW], 'RR': [TRACK / 2, YR, ZW]},
        'tyre': TYRE, 'arch': ARCH, 'driver_side': -1, 'body_drop': 0.,
    }
    section = {'roof_fillet': .050, 'a_fillet': .030, 'floor_in': .040, 'rocker_r': .012, 'sill_face': .060,
               'gh_grow': .24, 'smooth_u': .04, 'door_crown': .020, 'tuck': .012, 'gh_front': [-.90, -.60],
               'gh_rear': [.30, .5], 'crease_fade': [-1.90, -1.66, 1.88, 2.12], 'sill_fade': [-1.80, -1.55, 1.62, 1.88],
               'end_shrink': .25, 'end_seam_p': [2., 2.5],
               'top_edge': [[-2.5, .004], [-.80, .004], [-.55, .020], [1.70, .020], [2.0, .004], [2.5, .004]],
               'sill_out': .022, 'sill_corner': [.035, .06],
               'shoulder_ctrl': [[.0100, -.045], [.0010, -.005], [0., 0.], [-.0040, .008]]}
    deform = {
        'bow_front': [.20, 1.02, Y0, -1.50, 1.],
        'bow_rear': [.11, 1.0, Y1, 1.80, 1.],
        'flares': [[YF, .352, .405, .020, .075], [YR, .352, .410, .030, .095]],
        'flare_top': .90, 'flare_from': [.36, .52],
        'swages': [],
        # ledges (final coordinates): a lower character line rising 10.5 cm from behind the front wheel to ahead of
        # the rear haunch, a 1.8 cm step under a 13 cm swell, so the lower door tucks in under it and the side reads
        # as a wedge running into the haunch
        'ledges': [{'axis': 'x', 'line': [(-0.90, .400), (0.95, .505)], 'depth': .018, 'step': .003, 'ramp': .13,
                    'up': True, 'span': [-.98, -.82, .86, .99], 'mask': [.74, .82]}],
        'tucks': [],
        'pockets': [{'centre': [0., .600], 'half': [.270, .072], 'r': .020, 'depth': .014, 'edge': .005,
                     'face': 1, 'mask': [2.08, 2.16]}],
    }
    runtime = {
        'name': 'Skarv GT',
        # new lane assets are public domain (the sidecar's and the catalog's licence)
        'license': 'CC0-1.0',
        'seats': {'driver': [-.37, .36, .30], 'front-passenger': [.37, .36, .30]},
        'door_y': [-.06],
    }
    kits = {'mirror': [-.500, .800],
            'mirror_opts': {'stalk': .030, 'w': .175, 'h': .112, 'sweep': .050, 'lift': .020, 'arm': 'flat'},
            'plate_front': .300, 'plate_front_mount': .035, 'plate_rear': .600,
            'wipers': [[-.40, -.745, -.38, .16, -.700], [.14, -.748, .18, .58, -.690]]}
    # drawn with a 2.60 m wheelbase and long overhangs; remapped to 2.65 m between the axles, the nose and the tail
    # pulled in 5 cm each as rigid blocks (0.86 m front and 0.95 m rear overhang over 4.46 m: the drawn 0.93 / 1.03 m
    # read as a long barge in the side view)
    remap = [(-2.00, -1.95), (-1.74, -1.69), (-1.27, -1.29), (-1.00, -1.00), (1.00, 1.00), (1.33, 1.36),
             (2.02, 1.97), (2.26, 2.21)]
    mesh_rows = [{'z': .845, 'x': [0., .62], 'y': [1.9, 3.0]}]
    # end masks (final coordinates; carkit.car.CUT_MASKS): the nose tip stands at -2.15 and the tail at 2.31
    cut_masks = {'head': -1.45, 'grille': -1.85, 'intake': -1.85, 'vent': -1.62, 'lip': -1.85, 'surround': -1.85,
                 'tail': 1.60, 'rev': 1.60, 'diffuser': 1.85, 'refl': 1.60, 'trunk': 1.45, 'bumper_f': -1.10,
                 'bumper_r': 1.10}
    return dict(lines=lines, hp=hp, section=section, deform=deform, runtime=runtime, kits=kits,
                YF=YF, YR=YR, ARCH=ARCH, Y0=Y0, Y1=Y1, remap=remap, mesh_rows=mesh_rows, cut_masks=cut_masks)


def graphics_A(d):
    L = {k: Line(k, v) for k, v in d['lines'].items()}
    w = Wrap(d['lines']['Width'])
    sX, sB, sR, rs, Lp = w.sX, w.sB, w.sR, w.rs, w.L
    RR, BL = L['RoofRail'], L['Belt']
    YF, YR, ARCH = d['YF'], d['YR'], d['ARCH']

    def rr(y, dz):
        return (y, float(RR.z(y) - dz))

    def bl(y, dz):
        return (y, float(BL.z(y) + dz))

    g = {}
    g['GS_ArchF'] = circle(YF, ARCH['zc'], ARCH['r'], squash=.97)
    g['GS_ArchR'] = circle(YR, ARCH['zc'], ARCH['r'], squash=.97)
    # one long frameless door: its front edge leans forward 4 cm up to the A-pillar foot, clear of the arch; its
    # rear edge a near-vertical line ahead of the quarter glass. Its top follows the roof rail 1.4 cm under it.
    a_pil = [rr(y, .014) for y in (-.50, -.36, -.22, -.08, .06)]
    g['GS_DoorF'] = outline([(-.760, .195, .02), (-.790, .760, .02), (-.700, .812, .015)]
                            + [(y, z, .03) for y, z in a_pil]
                            + [(.20, float(RR.z(.20) - .014), .04), (.420, float(RR.z(.42) - .014), .03),
                               (.585, float(RR.z(.585) - .014), .02), (.600, .820, .03), (.585, .195, .02)])
    # door glass: from the mirror sail to a raked rear edge; the quarter glass behind it narrows to a point under the
    # roof rail where the fastback meets the haunch (one teardrop glasshouse, a thin black divider between)
    g['GS_DLO_F'] = outline([bl(-.540, .010) + (.010,), bl(.555, .010) + (.012,), rr(.520, .030) + (.02,)]
                            + [rr(y, .030) + (.06,) for y in (.30, .05, -.20)]
                            + [rr(-.42, .031) + (.015,), (-.505, float(RR.z(-.505)) - .034, .010)])
    g['GS_DLO_Q'] = outline([bl(.640, .010) + (.012,), rr(1.300, .022) + (.004,), rr(1.10, .030) + (.10,),
                             rr(.80, .030) + (.06,), rr(.610, .030) + (.015,)])
    g['GS_HandleF'] = outline([(.300, .770, .010), (.440, .770, .010), (.440, .792, .010), (.300, .792, .010)])
    g['GS_FuelFlap'] = outline([(1.480, .735, .03), (1.620, .735, .03), (1.620, .845, .03), (1.480, .845, .03)])

    # headlamps: a slim blade low on the raked face corner, 3-4 cm tall at its inner end (44 cm out), round the
    # corner onto the wing, its rear tip sweeping up along the wing (on the face's 45-degree upper slope they read as
    # pale ovals on the bonnet)
    g['GW_HeadL'] = outline([(sX(.430), .628, .006), (sX(.58), .636, .03), (sX(.72), .645, .04), (sB(.16), .654, .03),
                             (sB(.24), .663, .02), (sB(.31), .672, .006), (sB(.29), .655, .02),
                             (sB(.20), .628, .03), (sX(.76), .612, .03), (sX(.60), .600, .03),
                             (sX(.470), .597, .008)])
    # bonnet: plan outline 5 mm inside the wing crown, and its front edge level across the face over the lamps
    g['GT_Hood'] = outline([(-.25, -2.60, 0), (.700, -2.30, .02), (.742, -1.92, .06), (.770, -1.60, .10),
                            (.788, -1.20, .06), (.796, -.900, .03), (.798, -.760, .012), (.70, -.768, .04),
                            (.50, -.790, .10), (-.25, -.800, 0)])
    # (the edge runs 8 mm inside the lamp's top edge, so the lamp cut makes the shut line there)
    g['GW_HoodF'] = outline([(-.10, .628, 0), (sX(.40), .628, .01), (sX(.45), .620, .006), (sX(.58), .628, .03),
                             (sX(.72), .637, .04), (sB(.16), .646, .03), (sB(.24), .655, .02), (sB(.28), .660, .006),
                             (sB(.30), .600, .004), (3.0, .600, 0), (3.0, 3.0, 0), (-.10, 3.0, 0)])
    g['GT_Cowl'] = outline([(-.25, -.810, 0), (.50, -.802, .10), (.770, -.770, .03), (.775, -.700, .02),
                            (.50, -.735, .10), (-.25, -.742, 0)])
    ws = [(float(RR.x(y) - .052), y, .06) for y in (-.56, -.40, -.24, -.08)]
    g['GT_Windshield'] = outline([(-.25, -.762, 0), (.50, -.755, .06), (.775, -.690, .03)] + ws
                                 + [(float(RR.x(.06) - .056), .060, .03), (.40, .080, .1), (-.25, .084, 0)])
    bk = [(float(RR.x(y) - .066), y, .08) for y in (.95, 1.15, 1.35, 1.52)]
    g['GT_Backlight'] = outline([(-.25, .770, 0), (.45, .772, .1), (float(RR.x(.78) - .064), .790, .12)] + bk
                                + [(float(RR.x(1.62) - .072), 1.640, .10), (.40, 1.668, .1), (-.25, 1.672, 0)])
    # boot lid: the deck from the backlight's foot to the ducktail lip and down the tail face to the light bar
    g['GT_Trunk'] = outline([(-.25, 1.720, 0), (.560, 1.728, .06), (.640, 1.780, .03), (.660, 2.60, 0),
                             (-.25, 2.60, 0)])
    g['GR_Trunk'] = outline([(-.25, .760, 0), (.640, .760, .06), (.652, 1.60, 0), (-.25, 1.60, 0)])
    # tail lamp: one full-width bar under the ducktail lip (it crosses the centre line, so there is no seam), turning
    # down the corner into a short return onto the haunch
    g['GW_TailL'] = outline([(sR(2.06), .848, .010), (rs(.50), .864, .03), (Lp + .10, .866, 0), (Lp + .10, .824, 0),
                             (rs(.46), .822, .02), (rs(.62), .812, .03), (rs(.74), .774, .03), (sR(2.14), .772, .01),
                             (sR(2.10), .800, .02)])
    # bumpers
    g['GW_BumperF'] = outline([(-.10, -1.0, 0), (sB(.72), -1.0, 0), (sB(.72), .560, .02), (sB(.52), .590, .12),
                               (sB(.33), .640, .01), (sB(.31), .700, .01), (-.10, .700, 0)])
    g['GW_BumperR'] = outline([(sR(1.62), -1.0, 0), (Lp + .10, -1.0, 0), (Lp + .10, .755, 0),
                               (rs(.55), .755, .06), (sR(2.02), .750, .1), (sR(1.84), .700, .08),
                               (sR(1.66), .600, .02)])
    g['GS_SillTrim'] = outline([(-.90, -1.0, 0), (.95, -1.0, 0), (.95, .228, 0), (.40, .214, .30),
                                (-.50, .214, .30), (-.90, .228, 0)])
    g['GF_Lip'] = outline([(-.25, -1.0, 0), (.74, -1.0, 0), (.74, .172, .03), (.44, .160, .12), (-.25, .158, 0)])
    # diffuser: low at the corners, stepping up in the middle where the tail pipes sit
    g['GR_Diffuser'] = outline([(-.25, -1.0, 0), (.70, -1.0, 0), (.70, .300, .03), (.540, .304, .04),
                                (.490, .405, .04), (-.25, .410, 0)])
    # thin red reflectors wrapping the lower bumper corners
    g['GW_ReflR'] = outline([(rs(.62), .470, .008), (sR(2.15), .476, .008), (sR(2.15), .500, .008),
                             (rs(.62), .496, .008)])
    # face: a wide framed lower grille (98 x 22 cm) with chamfered lower corners, the plate on a bracket in it;
    # big corner intakes stand apart under the lamps
    g['GF_Grille'] = outline([(-.25, .470, 0), (.430, .470, .035), (.500, .400, .04), (.420, .215, .035),
                              (-.25, .215, 0)])
    g['GW_VentF'] = outline([(sX(.630), .225, .02), (sB(.09), .232, .02), (sB(.19), .300, .025),
                             (sB(.20), .500, .02), (sB(.13), .540, .02), (sX(.660), .520, .02)])
    return g, w


def lamps_A(d, w):
    sX, sB, sR, rs, Lp = w.sX, w.sB, w.sR, w.rs, w.L
    head = {
        'depth': .085, 'crown': [.005, .040],
        # two compact projectors in chrome tunnels at the inner end, a reflector bowl round the corner
        'proj': [[sX(.545), .615, .014, .019, 2.], [sX(.640), .620, .014, .019, 5.]],
        'proj_pitch': .5, 'mask': .022,
        'tunnel': {'steps': [[.007, .004], [.007, .004]], 'lip': .003},
        'bowl': [[sX(.735), .626, .018, .014, 8., .026]],
        'chrome': [[sX(.47), sB(.26), .633, .637, .012]],
        'drl': {'pts': [[sX(.45), .622], [sX(.55), .628], [sX(.65), .634], [sX(.74), .640], [sB(.17), .647],
                        [sB(.23), .655], [sB(.28), .662]],
                'r': .004, 'depth': .012},
        'ind': {'pts': [[sB(.18), .632], [sB(.22), .639], [sB(.26), .647]], 'h': .006,
                'depth': .020, 'th': .002, 'slot': .003},
    }
    tail = {
        'depth': .060, 'lid_depth': .030, 'blade_depth': .014, 'crown': [.006, .04], 'lid_crown': None,
        'guide': {'pts': [[rs(.60), .846], [rs(.75), .842], [sR(2.17), .835], [sR(2.14), .822]],
                  'r': .004, 'depth': .010},
        'lid_guide': {'pts': [[rs(.58), .845], [Lp, .845]], 'r': .004, 'depth': .010, 'channel': .018},
        'trough': .004,
        'brake': [[rs(.66), rs(.86), .836, .007, .016]],
        'dark': [[rs(.62), rs(.90), .826, .858, .030]],
    }
    return {'head': head, 'tail': tail, 'lens_edge': .006}


# ======================================================================================== direction B: mid-engine
def design_B():
    YF, YR = -1.28, 1.34                            # 2.62 m wheelbase
    TRACK = 1.65
    # 265/35 R20 on all four corners
    # silver-painted alloys: a bare machined alloy reads near black in a runtime with nothing bright to mirror
    TYRE = dict(rim_in=20, rim_width_in=9.5, tyre_w=.265, aspect=.35, finish='painted')
    ZW = 20 * .0254 / 2 + .265 * .35                # .3468
    ARCH = dict(r=.376, zc=.352)
    Y0, Y1 = -2.02, 2.205                           # drawn nose face and tail face stations

    lines = {
        # side silhouette top (x = 0): a low, sharp nose (seam at 34 cm, the lid's leading edge at 56 cm), a short
        # front lid rising to the screen's foot just behind the front wheels, a 19-degree windscreen, the roof's
        # peak over the occupants' heads (1.19 m), then the canopy flows on as one glazed engine cover down to a
        # tall tail with a lip at 1.016 m
        'Top': [(0, Y0, .340), (0, Y0 + .008, .380), (0, Y0 + .022, .420), (0, Y0 + .044, .458),
                (0, Y0 + .072, .492), (0, Y0 + .108, .522), (0, Y0 + .150, .545), (0, Y0 + .200, .562),
                (0, Y0 + .270, .584), (0, -1.60, .628), (0, -1.45, .664), (0, -1.30, .692), (0, -1.16, .714),
                (0, -1.06, .736), (0, -.98, .770), (0, -.85, .830), (0, -.65, .908), (0, -.45, .978),
                (0, -.25, 1.045), (0, -.05, 1.105), (0, .10, 1.150), (0, .25, 1.178), (0, .40, 1.190),
                (0, .55, 1.186), (0, .70, 1.170), (0, .85, 1.146), (0, 1.00, 1.118), (0, 1.20, 1.084),
                (0, 1.40, 1.056), (0, 1.60, 1.034), (0, 1.78, 1.020), (0, 1.92, 1.013), (0, 2.02, 1.012),
                (0, 2.085, 1.016), (0, 2.120, 1.014), (0, 2.142, 1.000), (0, 2.158, .965), (0, 2.170, .915),
                (0, 2.180, .850), (0, 2.188, .775), (0, 2.194, .700), (0, 2.199, .625), (0, 2.203, .570),
                (0, Y1, .520)],
        # side silhouette bottom: a splitter 13 cm off the ground, a flat floor 10.5 cm up, a long diffuser ramp
        'Bottom': [(0, Y0, .340), (0, Y0 + .001, .310), (0, Y0 + .005, .280), (0, Y0 + .012, .250),
                   (0, Y0 + .022, .222), (0, Y0 + .036, .195), (0, Y0 + .055, .170), (0, Y0 + .080, .150),
                   (0, Y0 + .130, .132), (0, -1.75, .122), (0, -1.50, .114), (0, -1.00, .106), (0, .00, .104),
                   (0, 1.00, .108), (0, 1.40, .120), (0, 1.70, .145), (0, 1.92, .185), (0, 2.06, .240),
                   (0, 2.14, .300), (0, 2.175, .360), (0, 2.192, .420), (0, 2.200, .475), (0, Y1, .520)],
        # plan: front fenders 95.5 cm out, a waist at the doors (91 cm, where the side sweeps into the intake),
        # haunches a full metre out over the rear axle; the widest point climbs towards the tail
        'Width': [(.460, Y0 + .020, .420), (.560, Y0 + .030, .430), (.660, Y0 + .060, .445), (.750, Y0 + .110, .465),
                  (.830, Y0 + .190, .490), (.890, Y0 + .310, .515), (.930, Y0 + .480, .535), (.950, -1.40, .550),
                  (.955, -1.28, .556), (.945, -1.05, .545), (.922, -.70, .525), (.912, -.30, .515),
                  (.918, .05, .525), (.945, .40, .555), (.975, .75, .595), (.995, 1.05, .625),
                  (1.000, 1.34, .645), (.994, 1.60, .660), (.976, 1.82, .672), (.962, 1.96, .680),
                  (.938, 2.06, .684), (.896, 2.128, .683), (.828, 2.170, .676), (.735, 2.190, .664),
                  (.620, 2.200, .650)],
        'Sill': [(.420, Y0 + .001, .325), (.480, Y0 + .004, .285), (.560, Y0 + .020, .245), (.660, Y0 + .065, .210),
                 (.760, Y0 + .160, .190), (.840, -1.62, .178), (.875, -1.20, .170), (.886, -.70, .165),
                 (.886, .00, .162), (.894, .70, .168), (.912, 1.20, .182), (.916, 1.55, .200),
                 (.904, 1.85, .236), (.862, 2.02, .284), (.788, 2.12, .342), (.690, 2.180, .424),
                 (.598, 2.197, .528)],
        # shoulder: the front wing's crown peaks 2.5 cm over the arch (75.5 cm), sweeps down along the door to 69.5
        # cm and climbs over the intake into the rear haunch (87.8 cm), then round the tail
        'Shoulder': [(.520, Y0 + .020, .420), (.590, Y0 + .032, .455), (.670, Y0 + .056, .490),
                     (.750, Y0 + .098, .525), (.830, Y0 + .170, .565), (.890, Y0 + .290, .612), (.932, -1.55, .676),
                     (.948, -1.28, .745), (.938, -1.05, .736), (.915, -.80, .715), (.905, -.50, .700),
                     (.900, -.20, .695), (.905, .10, .705), (.925, .40, .735), (.955, .70, .785),
                     (.978, 1.00, .830), (.985, 1.34, .855), (.977, 1.62, .866), (.952, 1.84, .872),
                     (.918, 1.98, .876), (.866, 2.07, .878), (.800, 2.125, .876), (.735, 2.160, .862),
                     (.680, 2.182, .820), (.648, 2.194, .740), (.628, 2.200, .660), (.615, 2.203, .580)],
        # beltline: the front lid's edge (2 cm over the wing crown's shoulder, the lid's centre 5 cm lower: the
        # wings stand up as pods; the lid crowned along the car, as a dish between them it showed a bullseye),
        # narrowing to the screen's foot; the side glass's lower edge; the engine cover's edge
        'Belt': [(.560, Y0 + .022, .425), (.575, Y0 + .034, .462), (.600, Y0 + .054, .497), (.640, Y0 + .086, .528),
                 (.690, Y0 + .140, .558), (.740, Y0 + .240, .596), (.780, -1.62, .656), (.808, -1.45, .716),
                 (.820, -1.28, .764), (.812, -1.15, .778), (.790, -1.05, .788), (.770, -.98, .795),
                 (.775, -.85, .800), (.795, -.60, .806), (.815, -.30, .813), (.830, .00, .825),
                 (.835, .25, .842), (.828, .45, .862), (.810, .70, .893), (.790, .95, .923),
                 (.772, 1.20, .948), (.758, 1.45, .966), (.745, 1.70, .980), (.732, 1.90, .990),
                 (.718, 2.03, .997), (.700, 2.10, 1.002), (.685, 2.135, .994), (.670, 2.155, .960),
                 (.655, 2.172, .880), (.640, 2.186, .780), (.628, 2.196, .680), (.620, 2.203, .600)],
        # roof rail: a far-forward A pillar from the screen's foot, a narrow canopy (61 cm out at the roof), and
        # the fastback's edge widening down onto the engine cover's edge
        'RoofRail': [(.770, -.98, .796), (.756, -.88, .835), (.730, -.70, .905), (.700, -.50, .975),
                     (.668, -.30, 1.040), (.640, -.10, 1.095), (.620, .10, 1.135), (.610, .30, 1.150),
                     (.612, .45, 1.145), (.625, .60, 1.125), (.645, .78, 1.090), (.668, .98, 1.048),
                     (.692, 1.20, 1.010), (.716, 1.42, .990), (.736, 1.58, .982), (.746, 1.66, .979)],
    }
    hp = {
        'wheelbase': YR - YF, 'track_f': TRACK, 'track_r': TRACK,
        'wheel_centres': {'FL': [-TRACK / 2, YF, ZW], 'FR': [TRACK / 2, YF, ZW],
                          'RL': [-TRACK / 2, YR, ZW], 'RR': [TRACK / 2, YR, ZW]},
        'tyre': TYRE, 'arch': ARCH, 'driver_side': -1, 'body_drop': 0.,
        # the insides, in final stations (the remap leaves them alone): a two-seat cabin low between the axles
        # (cushions 26 cm up, a 4 cm floor on the 10 cm floor pan), the dash under the 19-degree screen 3 cm clear
        # of the glass, a bulkhead behind the headrests; the engine bay under the glazed cover (a V8 ahead of the
        # rear axle, the gearbox behind it); a small boot behind the bay under the rear deck lid, its back wall
        # stopping at a load sill under the lid's lower edge on the tail face; a front tub under the front lid
        'cabin': {'seat_f': (.36, -.03, .26, .50), 'seat_r': None, 'dash_y': -.70, 'dash_z': .72, 'dash_w': 1.36,
                  'wheel': (.36, -.42, .68), 'pedals': -.94, 'floor': (-.96, .52, .175, .74), 'tunnel': (-.85, .50),
                  'sill': (.78, -.84, .40, .19), 'pillar': (.75, .48, .22, .84), 'bulkhead': (.55, .18, 1.06, .60)},
        'engine_bay': (.58, 1.72, .60, .94, .38),
        'engine': {'layout': 'mid', 'y': .96, 'len': .60},
        'trunk_tub': (1.74, 2.08, .56, .95, .56, .835, 2.11),
        'front_tub': (-1.76, -1.16, .30, .52, .44),
        # wheel-arch liners: the front ones clear the tyre at the runtime's full lock (maxSteerRad .46)
        'liners': {'steer': .46},
    }
    section = {'roof_fillet': .050, 'a_fillet': .030, 'floor_in': .040, 'rocker_r': .012, 'sill_face': .060,
               'gh_grow': .24, 'smooth_u': .04, 'door_crown': .020, 'tuck': .012, 'gh_front': [-1.26, -.96],
               'gh_rear': [.30, .5], 'crease_fade': [-1.95, -1.72, 1.85, 2.10],
               'sill_fade': [-1.82, -1.56, 1.62, 1.88], 'end_shrink': .25, 'end_seam_p': [2., 2.5],
               'top_edge': [[-2.5, .004], [-1.10, .004], [-.85, .020], [1.55, .020], [1.95, .004], [2.5, .004]],
               'sill_out': .022, 'sill_corner': [.035, .06],
               'shoulder_ctrl': [[.0100, -.045], [.0010, -.005], [0., 0.], [-.0040, .008]]}
    deform = {
        'bow_front': [.16, 1.0, Y0, -1.50, 1.],
        'bow_rear': [.08, 1.0, Y1, 1.80, 1.],
        'flares': [[YF, .352, .408, .022, .075], [YR, .352, .412, .032, .095]],
        'flare_top': .92, 'flare_from': [.36, .52],
        'swages': [],
        # a lower character line from behind the front wheel, rising into the side intake's upper lip
        # (1.0 cm proud over a 17 cm ramp: at 1.6 cm over 13 cm the ramp drew a wavy band in the door's reflections)
        'ledges': [{'axis': 'x', 'line': [(-0.88, .420), (0.42, .545)], 'depth': .010, 'step': .003, 'ramp': .17,
                    'up': True, 'span': [-.96, -.80, .22, .40], 'mask': [.74, .82]}],
        'tucks': [],
        'pockets': [
            {'centre': [0., .620], 'half': [.270, .072], 'r': .020, 'depth': .026, 'edge': .004, 'face': 1,
             'mask': [2.02, 2.10]},
            # side intake: a cove sunk 6 cm into the body side ahead of the rear wheel, open towards the front
            # (it deepens from y .46 to .78) and closed by a lip at its back
            {'axis': 'x', 'centre': [.730, .550], 'half': [.270, .160], 'r': .070, 'depth': .075, 'edge': .008,
             'mask': [.80, .86], 'scoop': [.46, .80]},
        ],
    }
    # runtime sidecars (scripts/carkit/export.py): hip points on the cushions; door_y: the door's centre station;
    # chassis: the collider box's height and centre height (a low car: .16 to 1.00 m)
    runtime = {
        'name': 'Skarv GT',
        # new lane assets are public domain (the sidecar's and the catalog's licence)
        'license': 'CC0-1.0',
        'desc': 'Original mid-engine two-seat sports car (carkit): a cab-forward canopy flowing into a glazed engine '
                'cover over a V8, a small boot behind the engine, panels cut with real gaps, closures on hinge pivots, '
                'real lamp units.',
        'seats': {'driver': [-.36, .05, .30], 'front-passenger': [.36, .05, .30]},
        'door_y': [-.22],
        'cargo': {'sizeM': [1.06, .36, .30], 'maxItemM': [.98, .34, .28]},
        'fuel': {'capacityL': 64, 'kind': 'petrol'},
        'battery': {'capacityWh': 600, 'voltage': 12.6},
        'chassis': (.84, .58),
        # rear drive, 58 % of the mass on the rear axle (the centre 27 cm behind the origin, 21 cm behind the
        # wheelbase's middle), 540 Nm from 5500 rpm to an 8400 rpm cut, seven gears, stiffer and shorter springs,
        # more grip and some downforce than the P1 sedan
        'dynamics': {
            'massKg': 1390, 'centerM': [0, .42, -.27], 'restM': .20, 'compressionM': .11, 'droopM': .12,
            'springNPerM': 52000, 'damperNsPerM': 5200, 'antiRollNPerM': 14000, 'grip': 1.30,
            'longitudinalStiffnessN': 72000, 'corneringStiffnessN': 52000, 'wheelInertia': 1.3,
            'brakeN': 8800, 'handbrakeN': 6000, 'rollingN': 22, 'handbrakeGrip': .45, 'maxSteerRad': .46,
            'drag': .24, 'downforce': .08, 'rearDrive': 1, 'finalDrive': 3.70, 'reverseRatio': 3.0,
            'efficiency': .90, 'reverseLimitMps': 10, 'ratios': [3.30, 2.25, 1.65, 1.28, 1.03, .85, .70],
            'torqueCurve': [[950, 260], [2000, 420], [3500, 520], [5500, 540], [7000, 500], [8000, 430],
                            [8400, 0]],
            'idleRpm': 950, 'launchRpm': 3200, 'shiftUpRpm': 7800, 'shiftDownRpm': 3800,
        },
    }
    kits = {'mirror': [-.780, .782],
            'mirror_opts': {'stalk': .030, 'w': .170, 'h': .105, 'sweep': .050, 'lift': .020, 'arm': 'flat'},
            'plate_front': .260, 'plate_front_mount': .035, 'plate_rear': .620,
            'wipers': [[-.30, -1.000, -.36, .20, -.955]],
            # twin oval tail pipes (10 x 8.4 cm) in the raised middle of the diffuser, under the plate
            'exhaust': {'tips': [[.220, .398]], 'r': .056, 'squash': .80, 'e': .9, 'len': .16, 'proud': .012,
                        'wall': .005, 'seg': 36}}
    mesh_rows = [{'z': .935, 'x': [0., .62], 'y': [1.9, 3.0]}]
    cut_masks = {'head': -1.45, 'grille': -1.85, 'intake': -1.85, 'vent': -1.65, 'lip': -1.85, 'surround': -1.85,
                 'tail': 1.60, 'rev': 1.60, 'diffuser': 1.85, 'refl': 1.60, 'trunk': 1.45, 'bumper_f': -1.10,
                 'bumper_r': 1.10}
    # drafted with a 2.62 m wheelbase and a 0.95 m rear overhang; the remap pushes the rear wheels 6 cm back (the
    # rear arch, haunch and engine cover move as one block) and pulls the tail 6 cm in (the quarter between the
    # arch and the tail block takes it up): 2.68 m wheelbase, 0.83 m rear overhang
    remap = [(-2.10, -2.10), (0.30, 0.30), (0.92, 0.98), (1.74, 1.80), (2.06, 2.00), (2.30, 2.24)]
    return dict(lines=lines, hp=hp, section=section, deform=deform, runtime=runtime, kits=kits,
                YF=YF, YR=YR, ARCH=ARCH, Y0=Y0, Y1=Y1, mesh_rows=mesh_rows, cut_masks=cut_masks, remap=remap)


def graphics_B(d):
    L = {k: Line(k, v) for k, v in d['lines'].items()}
    w = Wrap(d['lines']['Width'])
    sX, sB, sR, rs, Lp = w.sX, w.sB, w.sR, w.rs, w.L
    RR, BL = L['RoofRail'], L['Belt']
    YF, YR, ARCH = d['YF'], d['YR'], d['ARCH']

    def rr(y, dz):
        return (y, float(RR.z(y) - dz))

    def bl(y, dz):
        return (y, float(BL.z(y) + dz))

    g = {}
    g['GS_ArchF'] = circle(YF, ARCH['zc'], ARCH['r'], squash=.97)
    g['GS_ArchR'] = circle(YR, ARCH['zc'], ARCH['r'], squash=.97)
    # door: its front edge leans forward 4.5 cm from the sill to the A-pillar foot just behind the front arch, its
    # top follows the roof rail 1.4 cm under it, its rear edge a near-vertical line ahead of the side intake
    a_pil = [rr(y, .014) for y in (-.84, -.66, -.48, -.30, -.12, .06)]
    g['GS_DoorF'] = outline([(-.865, .195, .02), (-.890, .560, .02), (-.905, .772, .015)]
                            + [(y, z, .03) for y, z in a_pil]
                            + [(.250, float(RR.z(.25) - .014), .04), (.385, float(RR.z(.385) - .014), .03),
                               (.425, .840, .03), (.418, .195, .02)])
    # side glass: one teardrop from the mirror sail to a point at the door's rear upper corner
    g['GS_DLO_F'] = outline([bl(-.800, .010) + (.010,), bl(.370, .012) + (.04,), rr(.350, .034) + (.02,)]
                            + [rr(y, .030) + (.06,) for y in (.15, -.10, -.35, -.58)]
                            + [rr(-.72, .032) + (.015,), (-.815, float(RR.z(-.815)) - .036, .010)])
    g['GS_HandleF'] = outline([(.180, .772, .008), (.310, .772, .008), (.310, .790, .008), (.180, .790, .008)])
    # side intake opening: the back two thirds of the cove, its edges 2 cm inside the cove's rim
    g['GS_VentS'] = outline([(.600, .418, .04), (.958, .418, .05), (.962, .672, .05), (.720, .688, .07),
                             (.560, .630, .05), (.535, .455, .04)])
    g['GS_FuelFlap'] = outline([(1.560, .800, .03), (1.680, .800, .03), (1.680, .860, .03), (1.560, .860, .03)])

    # headlamps: a slim blade on each wing's leading edge, from 40 cm out round onto the wing's side, ending square
    # (swept up to a point on the wing's top, the far lamp read as a dark tear in the 3/4 views)
    g['GW_HeadL'] = outline([(sX(.400), .560, .006), (sX(.55), .568, .03), (sX(.70), .580, .04), (sB(.16), .596, .03),
                             (sB(.26), .608, .02), (sB(.31), .610, .012), (sB(.31), .588, .012),
                             (sB(.22), .576, .03), (sX(.76), .552, .03), (sX(.58), .536, .03),
                             (sX(.440), .532, .008)])
    # front lid: plan outline inside the wing pods, its front edge 8 mm inside the lamps' top edge; over the front
    # wheels its sides keep to the valley inboard of the wheelhouses (a lid edge over the tyre left no room
    # between the tyre and the lid's returns and inner panel), so the pods are fixed wing over the wheels
    g['GT_Hood'] = outline([(-.25, -2.60, 0), (.660, -2.30, .02), (.700, -1.92, .06), (.636, -1.66, .10),
                            (.586, -1.50, .08), (.586, -1.30, .06), (.588, -1.14, .04), (.582, -1.060, .02),
                            (.45, -1.075, .10), (-.25, -1.085, 0)])
    g['GW_HoodF'] = outline([(-.10, .560, 0), (sX(.37), .560, .01), (sX(.42), .552, .006), (sX(.55), .560, .03),
                             (sX(.70), .572, .04), (sB(.16), .588, .03), (sB(.26), .600, .02), (sB(.31), .602, .006),
                             (sB(.33), .540, .004), (3.0, .540, 0), (3.0, 3.0, 0), (-.10, 3.0, 0)])
    g['GT_Cowl'] = outline([(-.25, -1.090, 0), (.50, -1.082, .10), (.725, -1.050, .03), (.730, -.985, .02),
                            (.50, -1.010, .10), (-.25, -1.016, 0)])
    ws = [(float(RR.x(y) - .052), y, .06) for y in (-.86, -.66, -.46, -.26)]
    g['GT_Windshield'] = outline([(-.25, -1.040, 0), (.50, -1.032, .06), (.735, -.980, .03)] + ws
                                 + [(float(RR.x(-.08) - .056), -.080, .03), (.40, -.060, .1), (-.25, -.056, 0)])
    # the engine cover glass: from the roof's crown down the fastback to 1.58
    bk = [(float(RR.x(y) - .068), y, .08) for y in (.80, 1.00, 1.20, 1.40)]
    g['GT_Backlight'] = outline([(-.25, .580, 0), (.45, .582, .1), (float(RR.x(.62) - .064), .620, .12)] + bk
                                + [(float(RR.x(1.52) - .072), 1.540, .10), (.40, 1.566, .1), (-.25, 1.570, 0)])
    g['GT_Trunk'] = outline([(-.25, 1.630, 0), (.560, 1.636, .06), (.640, 1.690, .03), (.660, 2.60, 0),
                             (-.25, 2.60, 0)])
    g['GR_Trunk'] = outline([(-.25, .850, 0), (.640, .850, .06), (.652, 1.60, 0), (-.25, 1.60, 0)])
    # tail lamps: a full-width bar under the lip, thickening into the corners
    g['GW_TailL'] = outline([(sR(2.02), .934, .010), (rs(.50), .954, .03), (Lp + .10, .956, 0), (Lp + .10, .918, 0),
                             (rs(.46), .916, .02), (rs(.62), .904, .03), (rs(.74), .862, .03), (sR(2.11), .858, .01),
                             (sR(2.06), .890, .02)])
    # the clear section: the lamp's foot under one level line at .888, from the side end round the corner to 0.72 m
    # off the centre line (one two-colour lens, no gap; the band runs past the lamp, which clips it to a 2-3 cm strip
    # that tapers out at both ends). It carries the amber indicator and the reverse lamp
    g['GW_RevL'] = outline([(sR(2.00), .800, 0), (rs(.72), .800, 0), (rs(.72), .888, 0), (sR(2.00), .888, 0)])
    g['GW_BumperF'] = outline([(-.10, -1.0, 0), (sB(.70), -1.0, 0), (sB(.70), .500, .02), (sB(.52), .530, .12),
                               (sB(.38), .560, .01), (sB(.36), .620, .01), (-.10, .620, 0)])
    g['GW_BumperR'] = outline([(sR(1.62), -1.0, 0), (Lp + .10, -1.0, 0), (Lp + .10, .845, 0),
                               (rs(.55), .845, .06), (sR(2.00), .840, .1), (sR(1.84), .780, .08),
                               (sR(1.66), .640, .02)])
    g['GS_SillTrim'] = outline([(-.86, -1.0, 0), (.92, -1.0, 0), (.92, .214, 0), (.40, .200, .30),
                                (-.50, .200, .30), (-.86, .214, 0)])
    g['GF_Lip'] = outline([(-.25, -1.0, 0), (.74, -1.0, 0), (.74, .160, .03), (.44, .148, .12), (-.25, .146, 0)])
    # a tall diffuser: the lower third of the tail is black
    g['GR_Diffuser'] = outline([(-.25, -1.0, 0), (.74, -1.0, 0), (.74, .400, .03), (.560, .404, .04),
                                (.500, .490, .04), (-.25, .496, 0)])
    g['GW_ReflR'] = outline([(rs(.62), .520, .008), (sR(2.13), .526, .008), (sR(2.13), .548, .008),
                             (rs(.62), .544, .008)])
    # a wide lower intake across the nose, the corner ducts outboard of it. Its top edge stands 2 cm clear of the
    # nose seam (z .340): at .345 the cut ran along the seam and tore a paint tooth into the opening at |x| .35
    g['GF_Intake'] = outline([(-.25, .362, 0), (.420, .362, .03), (.500, .290, .04), (.470, .195, .03),
                              (-.25, .190, 0)])
    g['GW_VentF'] = outline([(sX(.600), .200, .02), (sB(.10), .210, .02), (sB(.22), .280, .025),
                             (sB(.23), .440, .02), (sB(.15), .470, .02), (sX(.640), .440, .02)])
    return g, w


def lamps_B(d, w):
    sX, sB, sR, rs, Lp = w.sX, w.sB, w.sR, w.rs, w.L
    head = {
        # (8 cm deep, the far lamp read as a dark slit in the 3/4 views: the housing filled the view)
        'depth': .062, 'crown': [.005, .040],
        'proj': [[sX(.520), .550, .013, .018, 2.], [sX(.610), .556, .013, .018, 5.]],
        'proj_pitch': .5, 'mask': .022,
        # lit with the low beam: the projectors emit over their lenses, the bowl is a low-beam reflector
        'proj_emit': 'lens', 'bowl_lit': True,
        'tunnel': {'steps': [[.007, .004], [.007, .004]], 'lip': .003},
        'bowl': [[sX(.700), .565, .017, .013, 8., .026]],
        # a bright reflector band under the light guide where the blade wraps onto the wing (the part of the far
        # lamp a 3/4 view sees)
        # (9 mm, not 16: from the far side the wider band and the DRL met in a silver chevron)
        'chrome': [[sX(.44), sB(.28), .566, .570, .012], [sX(.74), sB(.29), .585, .594, .012]],
        'drl': {'pts': [[sX(.42), .555], [sX(.52), .561], [sX(.62), .568], [sX(.72), .578], [sB(.16), .590],
                        [sB(.24), .600], [sB(.295), .603]],
                'r': .005, 'depth': .012},
        'ind': {'pts': [[sB(.19), .582], [sB(.235), .588], [sB(.28), .593]], 'h': .006,
                'depth': .020, 'th': .002, 'slot': .003},
    }
    tail = {
        'depth': .060, 'lid_depth': .030, 'blade_depth': .014, 'crown': [.006, .04], 'lid_crown': None,
        # (11 mm guides, the lid's in a 24 mm channel: the 8 mm ones read as a faint line at night)
        'guide': {'pts': [[rs(.60), .934], [rs(.75), .930], [sR(2.14), .922], [sR(2.11), .905]],
                  'r': .0055, 'depth': .010},
        'lid_guide': {'pts': [[rs(.58), .936], [Lp, .936]], 'r': .0055, 'depth': .010, 'channel': .024},
        'trough': .004,
        'brake': [[rs(.66), rs(.86), .925, .007, .016]],
        # amber indicator and reverse side by side in the clear foot (an amber lamp cannot shine through red): the
        # amber outboard round the corner, the reverse inboard, over a dished chrome reflector
        'ind': [[rs(.91), rs(.82), .873, .008, .014]],
        'rev': [[rs(.80), rs(.745), .873, .008, .014]],
        'dark': [[rs(.62), rs(.90), .918, .950, .030]],
        'chrome': [[rs(.905), rs(.745), .864, .886, .024, .004]],
    }
    return {'head': head, 'tail': tail, 'lens_edge': .006}



# ======================================================================================== station remap
class Remap:
    """A piecewise-linear remap of stations y (anchors [(draft y, final y)], slope 1 past both ends), applied to a
    whole drafted design: the lines, the side (GS_) and plan (GT_) graphics, the wrap (GW_) graphics and lamp
    positions (arc length on the drafted plan -> the same plan point remapped -> arc length on the final plan), and
    every station in the hard points, section and deform tables. Ends drawn as rigid blocks (anchors one face-depth
    apart with equal spacing) move without distortion, so a design can be re-proportioned (overhangs, wheelbase)
    without redrawing its nose and tail."""

    def __init__(self, anchors, w_draft, w_final):
        a = np.asarray(anchors, float)
        self.a = a
        self.pd, self.pf = w_draft.plan, w_final.plan

    def y(self, y):
        a = self.a
        y = float(y)
        if y <= a[0, 0]:
            return float(y + a[0, 1] - a[0, 0])
        if y >= a[-1, 0]:
            return float(y + a[-1, 1] - a[-1, 0])
        return float(np.interp(y, a[:, 0], a[:, 1]))

    def s(self, s):
        Ld, Lf = float(self.pd.length), float(self.pf.length)
        s = float(s)
        if s <= 0:
            return s
        if s >= Ld:
            return s - Ld + Lf
        x = float(np.interp(s, self.pd.s, self.pd.P[:, 0]))
        y = float(np.interp(s, self.pd.s, self.pd.P[:, 1]))
        return float(self.pf.s_of([x], [self.y(y)])[0])

    def lines(self, lines):
        return {k: [(x, self.y(y), z) for x, y, z in v] for k, v in lines.items()}

    def graphics(self, g):
        out = {}
        for k, pts in g.items():
            if k.startswith('GS_'):
                out[k] = [(self.y(a), b) for a, b in pts]
            elif k.startswith('GT_'):
                out[k] = [(a, self.y(b)) for a, b in pts]
            elif k.startswith('GW_'):
                out[k] = [(self.s(a), b) for a, b in pts]
            else:
                out[k] = list(pts)
        return out

    def lamps(self, lm):
        S = self.s
        h, t = lm['head'], lm['tail']
        for e in h.get('proj', []) + h.get('bowl', []):
            e[0] = S(e[0])
        for e in h.get('chrome', []):
            e[0], e[1] = S(e[0]), S(e[1])
        for key in ('drl', 'ind'):
            if h.get(key):
                h[key]['pts'] = [[S(a), b] for a, b in h[key]['pts']]
        for key in ('guide', 'lid_guide'):
            if t.get(key):
                t[key]['pts'] = [[S(a), b] for a, b in t[key]['pts']]
        for key in ('brake', 'ind', 'rev', 'dark', 'chrome'):
            for e in t.get(key, []):
                e[0], e[1] = S(e[0]), S(e[1])
        return lm

    def design(self, d):
        Y = self.y
        hp = d['hp']
        for k, c in hp['wheel_centres'].items():
            c[1] = Y(c[1])
        hp['wheelbase'] = round(hp['wheel_centres']['RL'][1] - hp['wheel_centres']['FL'][1], 4)
        sec = d['section']
        for k in ('crease_fade', 'sill_fade', 'gh_front'):
            if sec.get(k):
                sec[k] = [Y(v) for v in sec[k]]
        if isinstance(sec.get('top_edge'), list):
            sec['top_edge'] = [[Y(a), b] for a, b in sec['top_edge']]
        df = d['deform']
        for k in ('bow_front', 'bow_rear'):
            if df.get(k):
                df[k][2], df[k][3] = Y(df[k][2]), Y(df[k][3])
        for f in df.get('flares', []):
            f[0] = Y(f[0])
        for K in df.get('pockets', []):
            if K.get('mask'):
                K['mask'] = [Y(v) for v in K['mask']]
        kt = d['kits']
        if kt.get('mirror'):
            kt['mirror'][0] = Y(kt['mirror'][0])
        for wp in kt.get('wipers', []):
            wp[1], wp[4] = Y(wp[1]), Y(wp[4])
        rt = d['runtime']
        for k, sp in rt.get('seats', {}).items():
            sp[1] = Y(sp[1])
        rt['door_y'] = [Y(v) for v in rt.get('door_y', [])]
        for row in d.get('mesh_rows', []):
            row['y'] = [Y(v) for v in row['y']]
        return d


# ======================================================================================== assemble
def make_seed(v):
    if v not in ('A', 'B'):
        raise SystemExit('skarv_gt seed: unknown variant %r' % v)
    design, graphics, lamp_spec = {'A': (design_A, graphics_A, lamps_A), 'B': (design_B, graphics_B, lamps_B)}[v]
    d = design()
    g, w = graphics(d)
    lamps = lamp_spec(d, w)
    anchors = d.get('remap')
    if anchors:
        lines = {k: list(p) for k, p in d['lines'].items()}
        w_final = Wrap([(x, y, z) for x, y, z in Remap(anchors, w, w).lines({'Width': lines['Width']})['Width']])
        R = Remap(anchors, w, w_final)
        d['lines'] = R.lines(lines)
        g = R.graphics(g)
        lamps = R.lamps(lamps)
        d = R.design(d)
    props = {
        'vehicle_id': 'skarv_gt',
        'platform': 'p2_sport',
        'class': 'car',
        'design_variant': v,
        'platform_hardpoints': d['hp'],
        'section': d['section'],
        'deform': d['deform'],
        'kits': d['kits'],
        'runtime': d['runtime'],
        'lamps': lamps,
        'grille': {'slats': []},
        'lens_grid': [.008, .006],
        'grille_mesh': {'pattern': 'diamond', 'graphic': 'GF_Grille', 'angle': 30., 'pitch': .016,
                        'bar': [.004, .010, .030], 'margin': .010, 's_max': .60},
        'grille_surround': {'width': .012, 'depth': .035, 'backing': .085},
        'intake_mesh': {'pitch_z': .024, 'pitch_s': .042, 'bar': [.007, .010, .040],
                        'fin': [.004, .020, .050], 'margin': .012, 's_max': .60},
        # (matte backing: the corner ducts have no mesh, and a satin plate there caught the sky like a grey card)
        'intake_surround': {'width': .012, 'backing': .085, 'backing_mat': 'cavity'},
        'vent_surround': {'width': .010},
        'side_vent': {'backing': .060},
        'mesh_rows': d.get('mesh_rows', []),
        'cut_masks': d.get('cut_masks', {}),
    }
    return {'lines': d['lines'], 'graphics': g, 'props': props}


SEED = make_seed(VARIANT)
