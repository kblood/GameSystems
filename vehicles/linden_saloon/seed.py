"""Linden: a long-wheelbase four-door luxury saloon (an original design, not modelled on any real car or brand).

This module is only the agent-written SEED. `scripts/carkit_build.py --vehicle linden_saloon --reseed` turns it into
vehicles/linden_saloon/design.blend, and every build reads the .blend, so edits made in Blender's viewport win until
the next --reseed. Coordinates are Blender metres: +Z up, -Y forward, the +x half is drawn and mirrored. Unlike the P1
seed, everything here is drawn in final coordinates (no stance drop, no nose or tail warps): the surface is the key
lines as written, plus the plan bows, arch flares and ledges of the deform stage.

Design intent (original): the car of the rich districts. A 3.20 m wheelbase with the front axle pushed forward under a
long, level bonnet (60 cm from the axle to the foot of the screen), a short front overhang and a long, formal tail. An
upright face: a tall, wide grille in a polished frame, filled with fine vertical bars, flanked by slim horizontal lamps
that tuck under the bonnet's leading edge. One crisp, near-level shoulder line from lamp to lamp, a high belt, a long
glasshouse in a polished surround, and a polished strip low along the doors. Large 20-inch wheels close in their arches.

Two design directions share the platform and the lower body (CARKIT_VARIANT, `--variant` on the runner):
  A  formal: a six-light glasshouse (a small quarter window in a thick C pillar), a notchback with an upright backlight
     and a long boot deck, wide wrap-round tail lamps joined by a polished bar across the boot lid;
  B  contemporary: a four-light glasshouse, a longer, softer C pillar sweeping into a shorter deck, a lower, wider grille
     with horizontal polished blades, and slim full-width tail lamps.
"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'scripts'))
from carkit.design import Line, PlanPath, outline  # noqa: E402

VARIANT = (os.environ.get('CARKIT_VARIANT') or 'A').upper()

# ---------------------------------------------------------------- platform hard points (large luxury saloon)
WB = 3.20
YF, YR = -WB / 2, WB / 2
TRACK = 1.66
# 255/45 R20 (rolling radius .369)
TYRE = dict(rim_in=20, rim_width_in=9.0, tyre_w=.255, aspect=.45)
R_TYRE = 20 * .0254 / 2 + .255 * .45
ZW = R_TYRE
DROP = 0.                                      # drawn at final ride height
# arches: 2.6 cm over the tyre tops
ARCH = dict(r=.392, zc=.372)


def circle(cy, cz, r, n=20, squash=1.0):
    """Control points of a closed uniform cubic B-spline that lies on a circle of radius r (side view)."""
    k = 3 / (2 + math.cos(2 * math.pi / n))
    return [(cy + r * k * math.cos(a), cz + r * k * squash * math.sin(a))
            for a in (2 * math.pi * i / n for i in range(n))]


# ---------------------------------------------------------------- key lines
# The nose seam (where Top and Bottom meet, the centre of the face) is at y -2.50, z .50, inside the grille opening;
# the plan bow (deform) brings the face centre forward to -2.60. The tail seam is at 2.72, z .48, in the bumper below
# the plate.
NOSE = [(0, -2.500, .500), (0, -2.500, .560), (0, -2.499, .620), (0, -2.497, .680), (0, -2.493, .740),
        (0, -2.486, .792), (0, -2.474, .836), (0, -2.455, .866), (0, -2.428, .886), (0, -2.388, .899),
        (0, -2.320, .909), (0, -2.200, .921)]
# the bonnet: long and near level, rising 8 cm to the screen over 1.2 m (no dome: an even, slowly easing slope)
HOOD = [(0, -1.950, .944), (0, -1.650, .968), (0, -1.350, .989), (0, -1.150, 1.003), (0, -1.050, 1.013)]
# the screen and the roof: the screen's foot 60 cm behind the front axle, the header at the B pillar's top, a long level
# roof (rear headroom)
CABIN = [(0, -1.000, 1.024), (0, -0.940, 1.050), (0, -0.700, 1.168), (0, -0.450, 1.292), (0, -0.250, 1.386),
         (0, -0.110, 1.437), (0, 0.030, 1.466), (0, 0.250, 1.485), (0, 0.600, 1.490), (0, 0.900, 1.483)]
TAIL_FACE = [(0, 2.592, 1.070), (0, 2.612, 1.020), (0, 2.635, .940), (0, 2.660, .850), (0, 2.682, .760),
             (0, 2.700, .670), (0, 2.712, .590), (0, 2.718, .530), (0, 2.720, .480), (0, 2.720, .430)]
if VARIANT == 'A':
    # formal notchback: the backlight leans 32 degrees and lands on a long, level boot deck
    REAR = [(0, 1.080, 1.467), (0, 1.190, 1.443), (0, 1.330, 1.382), (0, 1.500, 1.290), (0, 1.660, 1.200),
            (0, 1.780, 1.136), (0, 1.860, 1.106), (0, 1.960, 1.093), (0, 2.150, 1.095), (0, 2.350, 1.100),
            (0, 2.480, 1.104), (0, 2.540, 1.104), (0, 2.570, 1.096)]
else:
    # contemporary: the roof runs on and the backlight eases down into a shorter deck
    REAR = [(0, 1.100, 1.462), (0, 1.300, 1.410), (0, 1.520, 1.325), (0, 1.740, 1.225), (0, 1.920, 1.152),
            (0, 2.030, 1.117), (0, 2.120, 1.102), (0, 2.250, 1.099), (0, 2.400, 1.102), (0, 2.510, 1.105),
            (0, 2.550, 1.103), (0, 2.572, 1.095)]

LINES = {
    'Top': NOSE + HOOD + CABIN + REAR + TAIL_FACE,
    # a crisp chin under the face and a level floor; the tail face runs down to 43 cm and turns under tightly (a
    # 25 cm chamfer from the seam to the floor read as a soft, sagging tail: a soap bar)
    'Bottom': [(0, -2.500, .500), (0, -2.4985, .450), (0, -2.494, .400), (0, -2.486, .350), (0, -2.473, .305),
               (0, -2.455, .268), (0, -2.430, .240), (0, -2.390, .218), (0, -2.320, .200), (0, -2.100, .180),
               (0, -1.700, .165), (0, -0.900, .148), (0, 0.000, .145), (0, 0.900, .148), (0, 1.700, .165),
               (0, 2.050, .185), (0, 2.300, .208), (0, 2.480, .232), (0, 2.580, .255), (0, 2.640, .280),
               (0, 2.680, .310), (0, 2.705, .345), (0, 2.716, .385), (0, 2.720, .430)],
    # plan: the widest point and its height. A square-shouldered nose (30-35 cm plan corners: the face is upright and
    # broad), haunches over both axles, the doors 2 cm narrower, a long tail that tapers in gently to its corners.
    # The widest point climbs towards both ends, under the lamps (held at bumper height the ends read as soap bars)
    'Width': [(.580, -2.500, .600), (.680, -2.497, .606), (.770, -2.478, .616), (.845, -2.440, .626),
              (.900, -2.380, .631), (.940, -2.290, .629), (.962, -2.150, .619), (.970, -1.950, .603),
              (.970, -1.600, .586), (.966, -1.300, .576), (.957, -1.000, .569), (.950, -.500, .565),
              (.949, .300, .568), (.954, .900, .575), (.964, 1.300, .588), (.970, 1.600, .600),
              (.970, 1.900, .612), (.964, 2.150, .625), (.950, 2.330, .637), (.928, 2.460, .649),
              (.896, 2.560, .661), (.850, 2.635, .673), (.785, 2.685, .685), (.710, 2.710, .693),
              (.640, 2.720, .697)],
    # rocker / sill crown, 5 cm inside the widest point between the wheels; it pulls in further round both ends so
    # the bumpers turn under below the widest point
    'Sill': [(.540, -2.500, .520), (.580, -2.500, .450), (.640, -2.478, .380), (.730, -2.430, .320),
             (.830, -2.270, .285), (.880, -1.950, .255), (.905, -1.450, .215), (.900, -.800, .196),
             (.898, .000, .194), (.900, .800, .196), (.908, 1.450, .215), (.905, 1.900, .250),
             (.885, 2.200, .275), (.830, 2.430, .300), (.760, 2.600, .340), (.690, 2.690, .400),
             (.630, 2.716, .470), (.600, 2.720, .560)],
    # the shoulder: one long, near-level crease from the headlamp to the tail lamp (rising 3 cm over 4.5 m), 2.5 cm
    # inside the widest point; it rolls down both end faces just under the centre line
    'Shoulder': [(.640, -2.500, .620), (.690, -2.497, .700), (.750, -2.484, .770), (.815, -2.452, .815),
                 (.875, -2.395, .845), (.915, -2.300, .862), (.938, -2.150, .872), (.945, -1.900, .880),
                 (.943, -1.600, .886), (.937, -1.200, .890), (.930, -.700, .893), (.926, .000, .897),
                 (.927, .600, .900), (.933, 1.100, .904), (.941, 1.500, .908), (.944, 1.850, .911),
                 (.940, 2.150, .913), (.925, 2.380, .912), (.895, 2.520, .902), (.850, 2.610, .870),
                 (.780, 2.670, .800), (.715, 2.702, .715), (.670, 2.716, .640), (.650, 2.720, .590)],
    # the belt: the bonnet's side edge ahead of the screen (4 cm under the centre line, so the bonnet crowns), a high,
    # near-level waist under the glass (it rises 5 cm from the A pillar to the C pillar), and the deck edge behind
    'Belt': [(.650, -2.500, .620), (.655, -2.499, .700), (.668, -2.494, .770), (.700, -2.478, .825),
             (.750, -2.445, .858), (.800, -2.380, .878), (.830, -2.250, .890), (.845, -2.000, .905),
             (.852, -1.700, .926), (.860, -1.400, .948), (.870, -1.150, .968), (.880, -1.020, .988),
             (.886, -.950, 1.000), (.888, -.600, 1.004), (.888, .000, 1.008), (.887, .600, 1.015),
             (.885, 1.100, 1.025), (.880, 1.500, 1.038), (.872, 1.800, 1.050), (.860, 2.050, 1.058),
             (.840, 2.300, 1.064), (.805, 2.470, 1.068), (.775, 2.540, 1.065), (.750, 2.575, 1.045),
             (.725, 2.605, .990), (.700, 2.640, .900), (.680, 2.675, .800), (.662, 2.703, .700),
             (.655, 2.716, .640), (.650, 2.720, .590)],
}
# roof rail: A pillar, cant rail, C pillar (the greenhouse exists where it is above the belt; it starts and ends on or
# under the belt). Side glass leans in 16 cm over its 44 cm (less tumblehome than a compact: an upright glasshouse)
RAIL_F = [(.886, -0.965, .996), (.883, -0.890, 1.035), (.860, -0.680, 1.140), (.818, -0.460, 1.255),
          (.772, -0.250, 1.350), (.742, -0.060, 1.410), (.728, 0.250, 1.440), (.725, 0.650, 1.443)]
if VARIANT == 'A':
    RAIL_R = [(.726, 0.950, 1.432), (.732, 1.120, 1.405), (.748, 1.300, 1.335), (.775, 1.500, 1.235),
              (.805, 1.660, 1.150), (.830, 1.780, 1.095), (.845, 1.860, 1.066), (.852, 1.910, 1.050)]
else:
    RAIL_R = [(.726, 0.950, 1.430), (.730, 1.150, 1.390), (.742, 1.380, 1.310), (.765, 1.620, 1.210),
              (.795, 1.840, 1.125), (.825, 2.000, 1.078), (.840, 2.080, 1.060), (.846, 2.120, 1.052)]
LINES['RoofRail'] = RAIL_F + RAIL_R

SEED = {
    'lines': LINES,
    'graphics': {},   # filled by make_graphics() below
    'props': {
        'vehicle_id': 'linden_saloon',
        'platform': 'p2_luxury',
        'class': 'car',
        'variant': VARIANT,
        'platform_hardpoints': {
            'wheelbase': WB, 'track_f': TRACK, 'track_r': TRACK,
            # contract: L is -X (the RHD driver's side, door_fl), R is +X
            'wheel_centres': {'FL': [-TRACK / 2, YF, ZW], 'FR': [TRACK / 2, YF, ZW],
                              'RL': [-TRACK / 2, YR, ZW], 'RR': [TRACK / 2, YR, ZW]},
            'tyre': TYRE, 'arch': ARCH, 'driver_side': -1,
            'body_drop': DROP,
            'parcel_shelf': [1.12, 1.80, 1.07] if VARIANT == 'A' else [1.12, 1.95, 1.07],
            'trunk_tub': [1.90, 2.50, .58, 1.04, .70, .640, 2.62],
            'engine_bay': [-2.30, -1.10, .62, .86],
        },
        # door_crown: the door section bows out between the widest point and the shoulder; tuck: the lower door's mid
        # point inside the widest point. crease_fade and sill_fade: the shoulder crease and the rocker edge are
        # features of the sides only (ahead of the headlamp's rear tip and behind the tail lamp's front end they relax
        # into one smooth turn, so they do not run round the corners and fold them)
        'section': {'roof_fillet': .050, 'a_fillet': .030, 'floor_in': .040, 'rocker_r': .012,
                    'sill_face': .075, 'gh_grow': .26, 'smooth_u': .04, 'door_crown': .016, 'tuck': .012,
                    'gh_front': [-1.25, -0.965],
                    # A: the six-light's thick C pillar ends on the deck within 12 cm (grown over 30 cm it left a
                    # small bump at its foot: a closed ring in the zebra)
                    'gh_rear': [.12, .35] if VARIANT == 'A' else [.30, .5],
                    'crease_fade': [-2.46, -2.24, 2.36, 2.58],
                    # the rocker edge relaxes over 58-60 cm, mostly hidden in the arch openings (over 25 cm ahead of
                    # the front arch it left a wave in the bumper corners), onto a corner 5 cm inside the widest point
                    'sill_fade': [-2.38, -1.80, 1.80, 2.40],
                    'end_shrink': .25,
                    'end_seam_p': [2., 2.5],
                    'top_edge': ([[-2.9, .004], [-1.05, .004], [-0.80, .020], [1.70, .020], [1.98, .004],
                                  [2.9, .004]] if VARIANT == 'A' else
                                 [[-2.9, .004], [-1.05, .004], [-0.80, .020], [1.90, .020], [2.18, .004],
                                  [2.9, .004]]),
                    'sill_out': .025,
                    'sill_corner': [.05, .06],
                    'shoulder_ctrl': [[.0100, -.045], [.0010, -.005], [0., 0.], [-.0030, .008]]},
        'kits': {'mirror': [-0.880, .975],
                 'mirror_opts': {'stalk': .035, 'w': .200, 'h': .135, 'sweep': .050, 'lift': .024, 'arm': 'flat'},
                 'plate_front': .385, 'plate_front_mount': .0,
                 'plate_rear': .660,
                 # parked wipers: [pivot x, pivot y, blade x0, x1, blade y]
                 'wipers': [[-.48, -0.985, -.46, .22, -0.935], [.18, -0.988, .23, .70, -0.925]]},
        'runtime': {
            'name': 'Linden',
            'desc': 'Original long-wheelbase luxury saloon (carkit): long bonnet, upright framed grille, polished '
                    'trim, panels cut with real gaps and flanges, closures on hinge pivots, real lamp units.',
            'seats': {'driver': [-.42, -.18, .47], 'front-passenger': [.42, -.18, .47],
                      'rear-left': [-.40, .86, .48], 'rear-right': [.40, .86, .48]},
            'door_y': [-.52, .62],
            'cargo': {'sizeM': [1.30, .55, .45], 'maxItemM': [1.20, .50, .42]},
            'fuel': {'capacityL': 80, 'kind': 'petrol'},
            'battery': {'capacityWh': 1100, 'voltage': 12.6},
            # heavy, smooth and quiet: soft springs, strong damping, a broad low-rev torque plateau, tall gearing
            'dynamics': {
                'massKg': 2250, 'centerM': [0, .52, .02], 'restM': .26, 'compressionM': .15, 'droopM': .17,
                'springNPerM': 42000, 'damperNsPerM': 6200, 'antiRollNPerM': 14000, 'grip': 1.02,
                'longitudinalStiffnessN': 72000, 'corneringStiffnessN': 46000, 'wheelInertia': 1.5,
                'brakeN': 8200, 'handbrakeN': 6200, 'rollingN': 30, 'handbrakeGrip': .5, 'maxSteerRad': .52,
                'drag': .28, 'downforce': .02, 'finalDrive': 2.82, 'reverseRatio': 3.3, 'efficiency': .9,
                'reverseLimitMps': 10, 'ratios': [4.70, 3.10, 2.10, 1.67, 1.29, 1.00, .84, .67],
                'torqueCurve': [[700, 380], [1300, 640], [2000, 700], [4300, 700], [5600, 610], [6400, 0]],
                'idleRpm': 650, 'launchRpm': 1500, 'shiftUpRpm': 5200, 'shiftDownRpm': 2000,
            },
        },
        'deform': {
            # the face bows 10 cm forward at the centre (a plain parabola across the face, p = 1.5)
            'bow_front': [.10, 1.0, -2.40, -2.02, 1.5],
            'bow_rear': [.080, 1.05, 2.62, 2.24, 1.],
            # arch flares: subtle (1.5 / 1.8 cm), fading in above wheel-centre height
            'flares': [[YF, .372, .436, .015, .07], [YR, .372, .436, .018, .08]],
            'flare_top': .885,
            'flare_from': [.372, .530],
            'swages': [],
            'ledges': [
                # a lower body line, near level: from 39 cm at the front door to 43 cm at the rear arch, a 1.2 cm
                # step under a 12 cm swell
                {'axis': 'x', 'line': [(-1.22, .390), (1.22, .432)], 'depth': .012, 'step': .003, 'ramp': .12,
                 'up': True, 'span': [-1.24, -1.08, 1.08, 1.24], 'mask': [.78, .86]},
                # boot lid lip: a 6 mm ducktail edge on the roll from the deck down the face
                {'axis': 'y', 'line': [(0., 1.083), (.30, 1.080), (.45, 1.075), (.60, 1.066), (.70, 1.055),
                                       (.80, 1.035)],
                 'depth': .006, 'step': .003, 'ramp': .05, 'up': True, 'dir': 1., 'span': [-1.0, -.9, .58, .70],
                 'mask': [2.40, 2.48]},
                # bonnet creases: two straight lines 70 cm apart, the centre panel 4 mm proud, blended back over
                # 12 cm (a power bulge down the long bonnet)
                {'axis': 'z', 'line': [(-2.30, .340), (-1.70, .345), (-1.10, .350)], 'depth': .004,
                 'step': .003, 'ramp': .12, 'up': False, 'span': [-2.30, -2.15, -1.16, -1.06], 'mask': [.82, .86]},
            ],
            'tucks': [],
            'pockets': [
                {'centre': [0., .660], 'half': [.285, .075], 'r': .020, 'depth': .015, 'edge': .005,
                 'face': 1, 'mask': [2.50, 2.58]},
            ],
        },
        # review renders: a dark slate metallic (render only; M1-E owns the runtime finishes), and
        # the fixed cameras pulled back for a 5.3 m car
        'look': {'view_scale': 1.13, 'paint': [.045, .055, .068], 'paint_rough': .30, 'paint_metal': .55},
    },
}

# shoulder crease ledge on the Shoulder key line itself: the lower side stands 6 mm proud right at the line and blends
# back over 8 cm (a crisp break onto the tumblehome)
_SH = Line('Shoulder', LINES['Shoulder'])
SEED['props']['deform']['ledges'].append(
    {'axis': 'x', 'line': [(float(y), float(np.ravel(_SH.z(np.array([y])))[0])) for y in np.arange(-2.35, 2.451, .05)],
     'depth': .006, 'step': .004, 'ramp': .08, 'up': False, 'span': [-2.24, -2.08, 2.20, 2.38], 'mask': [.80, .88]})


# ---------------------------------------------------------------- wrap-view helpers
def _bow_front(x, y):
    amt, xb, y_full, y_none, p = SEED['props']['deform']['bow_front']
    t = min(1., max(0., (y - y_none) / (y_full - y_none)))
    return amt * max(0., 1 - (x / xb) ** 2) ** p * t * t * (3 - 2 * t)


def front_wrap(plan):
    """Front graphics are placed by where they land on the finished plan (after the bow). On the plan outline (the
    Width line): sX(x), the wrap coordinate where it reaches |x| = x across the front; sB(b), where it stands b metres
    behind the nose tip. gt(x, b): a point on top of the body at |x| = x, b behind the tip, as a drawn plan point."""
    P, s = plan.P, plan.s
    f = P[:, 1] <= 0.
    x, y, sf = P[f, 0], P[f, 1], s[f]
    tip = P[0, 1] - _bow_front(0., P[0, 1])
    b = np.maximum.accumulate(np.array([v - _bow_front(u, v) for u, v in zip(x, y)]) - tip)
    xm = np.maximum.accumulate(x)

    def base(u, bb):
        yb = tip + bb
        for _ in range(40):
            yb = tip + bb + _bow_front(u, yb)
        return yb
    return (lambda u: float(np.interp(u, xm, sf)), lambda bb: float(np.interp(bb, b, sf)),
            lambda u, bb: (u, base(u, bb)))


def rear_wrap(plan):
    """RS(d): the wrap coordinate d back from the tail centre round the outline; sR(y): the body side at station y."""
    L_ = plan.length
    return (lambda d: L_ - d), (lambda y: float(plan.s_of([float(Line('W', LINES['Width']).x(y))], [y])[0]))


# ---------------------------------------------------------------- graphics (shut lines, glass, lamps, grille, trim)
def make_graphics(lines):
    L = {k: Line(k, v) for k, v in lines.items()}
    plan = PlanPath(L['Width'])
    RR, BL = L['RoofRail'], L['Belt']
    sX, sB, gt = front_wrap(plan)
    RS, sR = rear_wrap(plan)
    L_ = plan.length

    def rr(y, d):
        return (y, float(RR.z(y) - d))

    def bl(y, d):
        return (y, float(BL.z(y) + d))

    g = {}
    g['GS_ArchF'] = circle(YF, ARCH['zc'], ARCH['r'], squash=.97)
    g['GS_ArchR'] = circle(YR, ARCH['zc'], ARCH['r'], squash=.97)

    # ---- doors: framed doors whose frames follow the roof rail; the B pillar between them at y 0. The front door's
    # leading edge runs just behind the arch (4.5 cm) and leans forward 3 cm up to its top corner, which sits 1.8 cm
    # under the belt at the A pillar's foot (above the belt the frame would leave a sliver: a black notch)
    a_pillar = [rr(y, .014) for y in (-0.90, -0.76, -0.62, -0.48, -0.34, -0.20, -0.08)]
    g['GS_DoorF'] = outline([(-1.150, .215, .02), (-1.175, .960, .02), (-0.985, float(BL.z(-.985) - .018), .015)]
                            + [(y, z, .03) for y, z in a_pillar]
                            + [(-0.020, float(RR.z(-.02) - .014), .02), (0.000, 1.25, .02), (0.012, .85, .02),
                               (0.016, .215, .02)])
    if VARIANT == 'A':
        # the rear door ends at the C pillar's foot; its frame's rear edge rises straight to the rail
        rear_top = [(y, float(RR.z(y) - .014), .04) for y in (0.25, 0.55, 0.85)] + [(1.075, float(RR.z(1.075) - .014),
                                                                                    .02)]
        rear_edge = [(1.090, 1.20, .02), (1.105, .90, .02), (1.150, .60, .03), (1.152, .215, .02)]
    else:
        rear_top = [(y, float(RR.z(y) - .014), .04) for y in (0.25, 0.55, 0.85, 1.05)] + [(1.200, float(RR.z(1.20)
                                                                                                      - .014), .02)]
        rear_edge = [(1.205, 1.15, .02), (1.170, .90, .02), (1.150, .60, .03), (1.152, .215, .02)]
    g['GS_DoorR'] = outline([(0.030, .215, .02), (0.026, .85, .02), (0.014, 1.25, .02),
                             (0.006, float(RR.z(.006) - .014), .02)] + rear_top + rear_edge)
    # ---- side glass (DLO). The front glass stops at a near-vertical edge 16 cm behind the A pillar's foot: the black
    # sail ahead of it carries the mirror. 3 cm under the rail, so the frames over it are thin.
    g['GS_DLO_F'] = outline([bl(-0.820, .010) + (.010,), bl(-0.030, .010) + (.012,), rr(-0.052, .030) + (.015,)]
                            + [rr(y, .030) + (.05,) for y in (-0.20, -0.36, -0.52)]
                            + [rr(-0.650, .031) + (.015,), (-0.805, float(RR.z(-0.805) - .032), .010)])
    if VARIANT == 'A':
        g['GS_DLO_R'] = outline([bl(0.060, .010) + (.012,), bl(1.050, .010) + (.012,), rr(1.050, .032) + (.03,)]
                                + [rr(y, .030) + (.05,) for y in (0.80, 0.50, 0.25)]
                                + [rr(0.046, .030) + (.015,)])
        # the quarter window: a small formal pane in the C pillar, its rear edge upright, round-cornered; the
        # pillar behind it stays solid (30 cm of paint to the backlight)
        g['GS_DLO_Q'] = outline([bl(1.140, .011) + (.012,), bl(1.445, .011) + (.045,), rr(1.405, .030) + (.04,),
                                 rr(1.150, .032) + (.015,)])
    else:
        # the side glass runs on back into the C pillar to a point: the rear door glass, a thin divider (the door's
        # frame), and a dart of fixed glass on the body
        g['GS_DLO_R'] = outline([bl(0.060, .010) + (.012,), bl(1.150, .010) + (.012,), rr(1.168, .032) + (.012,)]
                                + [rr(y, .030) + (.05,) for y in (0.95, 0.70, 0.45, 0.25)]
                                + [rr(0.046, .030) + (.015,)])
        g['GS_DLO_Q'] = outline([bl(1.232, .011) + (.012,), (1.450, float(BL.z(1.45) + .030), .08),
                                 rr(1.640, .024) + (.004,), rr(1.420, .030) + (.06,), rr(1.236, .032) + (.012,)])
    # flush door handles under the shoulder crease (polished: the design's 'handle_finish')
    g['GS_HandleF'] = outline([(-0.470, .842, .012), (-0.300, .842, .012), (-0.300, .869, .012), (-0.470, .869, .012)])
    g['GS_HandleR'] = outline([(0.640, .848, .012), (0.810, .848, .012), (0.810, .875, .012), (0.640, .875, .012)])
    g['GS_FuelFlap'] = outline([(1.900, .735, .03), (2.065, .735, .03), (2.065, .895, .03), (1.900, .895, .03)])
    # the polished strip low along the doors (a chrome inlay, carkit.car trims): 1.6 cm tall, 6 cm above the rocker
    # crown, from behind the front arch to ahead of the rear arch (cut by the door shut lines)
    g['GS_TrimRocker'] = outline([(-1.175, .262, .006), (1.172, .262, .006), (1.172, .278, .006), (-1.175, .278, .006)])

    # ---- front: hood, lamps, grille, bumper
    # headlamps: slim, horizontal, under the bonnet's leading edge, from beside the grille out round the corner (12 cm
    # tall at the corner, 10 cm at the inner end), the lower edge level with the grille's upper third
    hz0, hz1 = .735, .838
    g['GW_HeadL'] = outline([(sX(.430), hz1 - .002, .010), (sX(.62), hz1, .03), (sX(.80), hz1 + .002, .04),
                             (sB(.17), hz1 + .002, .02), (sB(.215), hz1 - .006, .02), (sB(.245), hz0 + .030, .012),
                             (sB(.235), hz0, .02), (sB(.17), hz0 - .004, .03), (sX(.80), hz0 - .002, .03),
                             (sX(.60), hz0, .03), (sX(.442), hz0 + .006, .010)])
    # bonnet: its plan outline along the wing top (5 mm inside the wing crown, the Belt line) and its front edge in the
    # wrap view: the leading edge runs level across the face 2.5 cm over the lamps and the grille's frame, and turns up
    # round the corner onto the wing top behind the lamps
    hood_z = .872
    g['GT_Hood'] = outline([(-.25, -2.90, 0), gt(.770, -.40) + (.01,), gt(.776, .10) + (.01,), gt(.790, .25) + (.01,),
                            gt(.812, .30) + (.02,), (.826, -2.20, .06), (.838, -2.00, .10), (.847, -1.70, .10),
                            (.858, -1.30, .05), (.873, -1.040, .015), (.78, -1.046, .04), (.55, -1.070, .10),
                            (-.25, -1.078, 0)])
    g['GW_HoodF'] = outline([(-.10, hood_z, 0), (sX(.80), hood_z, .03), (sB(.17), hood_z + .004, .02),
                             (sB(.255), hood_z + .006, .006), (sB(.27), .700, .004),
                             (3.0, .700, 0), (3.0, 3.0, 0), (-.10, 3.0, 0)])
    g['GT_Cowl'] = outline([(-.25, -1.095, 0), (.55, -1.087, .10), (.800, -1.052, .03),
                            (.800, -0.975, .02), (.55, -1.025, .10), (-.25, -1.035, 0)])
    # screen and backlight: plan outlines inside the A and C pillars
    ws = [(float(RR.x(y) - .052), y, .06) for y in (-0.82, -0.64, -0.46, -0.28)]
    g['GT_Windshield'] = outline([(-.25, -1.055, 0), (.55, -1.045, .06), (.806, -0.972, .03)] + ws
                                 + [(float(RR.x(-.15) - .056), -0.148, .03), (.40, -0.118, .1), (-.25, -0.114, 0)])
    if VARIANT == 'A':
        bk = [(float(RR.x(y) - .095), y, .10) for y in (1.30, 1.46, 1.62)]
        g['GT_Backlight'] = outline([(-.25, 1.165, 0), (.50, 1.160, .1), (float(RR.x(1.16) - .092), 1.175, .12)] + bk
                                    + [(float(RR.x(1.75) - .110), 1.775, .10), (.45, 1.800, .1), (-.25, 1.805, 0)])
        g['GT_Trunk'] = outline([(-.25, 1.865, 0), (.62, 1.872, .06), (.705, 1.925, .03), (.710, 2.90, 0),
                                 (-.25, 2.90, 0)])
    else:
        bk = [(float(RR.x(y) - .075), y, .08) for y in (1.25, 1.45, 1.65, 1.82)]
        g['GT_Backlight'] = outline([(-.25, 1.110, 0), (.50, 1.105, .1), (float(RR.x(1.10) - .072), 1.120, .12)] + bk
                                    + [(float(RR.x(1.95) - .085), 1.960, .10), (.45, 1.985, .1), (-.25, 1.990, 0)])
        g['GT_Trunk'] = outline([(-.25, 2.045, 0), (.60, 2.052, .06), (.690, 2.100, .03), (.695, 2.90, 0),
                                 (-.25, 2.90, 0)])
    # boot lid's rear-view outline: down the tail face between the lamps to a straight lower edge on the bumper top
    g['GR_Trunk'] = outline([(-.25, .600, 0), (.500, .600, .06), (.505, .975, .02), (.690, .990, .02),
                             (.700, 1.60, 0), (-.25, 1.60, 0)])

    # grille: upright and framed. A: a bell (60 cm wide at the top, 78 at the foot, 39 cm tall): the sides flare out
    # down the face to broad 7 cm lower corners, the top edge a slight arch (a plain upright rectangle of vanes is
    # one maker's temple front); B: lower and wider (84 x 27 cm), its top under the lamps
    if VARIANT == 'A':
        g['GF_Grille'] = outline([(-.25, .852, 0), (.150, .850, .10), (.300, .838, .045), (.338, .700, .10),
                                  (.392, .462, .070), (-.25, .458, 0)])
    else:
        g['GF_Grille'] = outline([(-.25, .770, 0), (.400, .770, .045), (.425, .500, .035), (-.25, .500, 0)])
    # the lower intake: a wide slot low in the bumper (110 x 7 cm)
    g['GF_Intake'] = outline([(-.25, .235, 0), (.520, .235, .030), (.548, .305, .030), (-.25, .305, 0)])
    # corner air inlets: level slots in a polished surround from beside the plate out round the bumper corner (narrow
    # upright slots read as fangs)
    g['GW_VentF'] = outline([(sX(.470), .438, .022), (sX(.80), .432, .03), (sB(.10), .438, .02), (sB(.12), .462, .012),
                             (sB(.10), .486, .02), (sX(.80), .490, .03), (sX(.470), .486, .022)])
    # front bumper cover: everything under the bonnet's leading edge ahead of a split line from behind the lamp's rear
    # tip down to the arch
    g['GW_BumperF'] = outline([(-.10, -1.0, 0), (sB(.70), -1.0, 0), (sB(.70), .640, .02), (sB(.52), .730, .14),
                               (sB(.32), .800, .01), (sB(.28), .866, .01), (-.10, .866, 0)])
    g['GF_Lip'] = outline([(-.25, -1.0, 0), (.74, -1.0, 0), (.74, .215, .03), (.45, .206, .12), (-.25, .206, 0)])

    # ---- rear: tail lamps, reverse, bumper, diffuser, lid bar
    if VARIANT == 'A':
        # wide horizontal lamps from the lid's edge round the corner, 14 cm tall on the face, ending in a point on
        # the quarter
        tz0, tz1 = .815, .975
        g['GW_TailL'] = outline([(sR(2.36), tz1 - .008, .02), (RS(.80), tz1, .05), (RS(.53), tz1 - .004, .012),
                                 (RS(.53), tz0 + .004, .012), (RS(.80), tz0, .04), (sR(2.42), tz0 + .034, .03)])
        # the clear band (reverse and indicator) along the lamp's foot
        g['GW_RevL'] = outline([(sR(2.40), tz0 - .05, 0), (RS(.52), tz0 - .05, 0), (RS(.52), tz0 + .040, 0),
                                (sR(2.40), tz0 + .040, 0)])
        # the polished bar across the boot lid, joining the lamps at their mid height
        g['GR_TrimLid'] = outline([(-.25, .888, 0), (.488, .888, .004), (.490, .906, .004), (-.25, .906, 0)])
    else:
        # slim lamps that run on across the lid as one full-width bar
        tz0, tz1 = .885, .960
        g['GW_TailL'] = outline([(sR(2.36), tz1 - .004, .02), (RS(.70), tz1, .03), (L_ + .10, tz1 - .002, 0),
                                 (L_ + .10, tz1 - .026, 0), (RS(.60), tz1 - .028, .012), (RS(.78), tz0, .03),
                                 (sR(2.42), tz0 + .020, .02)])
        g['GW_RevL'] = outline([(sR(2.41), tz0 - .05, 0), (RS(.62), tz0 - .05, 0), (RS(.62), tz0 + .022, 0),
                                (sR(2.41), tz0 + .022, 0)])
    g['GW_BumperR'] = outline([(sR(1.95), -1.0, 0), (L_ + .10, -1.0, 0), (L_ + .10, .598, 0), (sR(2.55), .598, .06),
                               (sR(2.35), .590, .1), (sR(2.15), .560, .08), (sR(2.00), .480, .02)])
    g['GR_Diffuser'] = outline([(-.25, -1.0, 0), (.60, -1.0, 0), (.60, .300, .03), (.42, .285, .14), (-.25, .280, 0)])
    # slim red reflectors low on the bumper corners
    g['GW_ReflR'] = outline([(sR(2.46), .428, .008), (RS(.66), .428, .008), (RS(.66), .446, .008),
                             (sR(2.46), .446, .008)])
    # polished blade across the rear bumper over the diffuser
    g['GR_TrimBumper'] = outline([(-.25, .345, 0), (.560, .345, .004), (.562, .359, .004), (-.25, .359, 0)])
    return g


# ---------------------------------------------------------------- lamp internals (wrap view, final height)
def make_lamps(lines):
    """Lamp unit layout in the wrap view (s, z); read by carkit.lamps. head proj: [s, z, lens r, bezel r, yaw];
    bowl: [s, z, half w, half h, yaw, depth]; chrome: [s0, s1, z0, z1, depth]; tail blades: [s0, s1, z, h, depth]."""
    W = Line('Width', lines['Width'])
    plan = PlanPath(W)
    L_ = plan.length
    RS, SRy = rear_wrap(plan)
    sX, sB, _ = front_wrap(plan)
    hz = .786
    head = {
        'depth': .10, 'crown': [.006, .045],
        # two projectors in stepped chrome tunnels and a reflector bowl in the wrap, behind a black inner bezel; a
        # polished tier divider under the DRL blade
        'proj': [[sX(.505), hz - .004, .021, .027, 1.], [sX(.610), hz - .004, .021, .027, 3.]],
        'proj_pitch': .3, 'mask': .030,
        'tunnel': {'steps': [[.009, .004], [.009, .004]], 'lip': .003},
        'bowl': [[sX(.720), hz - .004, .028, .021, 7., .034]],
        'chrome': [[sX(.455), sB(.20), .806, .810, .016]],
        # DRL: a level blade along the lamp's top band, from the inner end round the corner, ending before the tip
        'drl': {'pts': [[sX(.46), .821], [sX(.60), .822], [sX(.75), .823], [sX(.86), .823], [sB(.14), .823],
                        [sB(.18), .821], [sB(.205), .816]],
                'r': .0055, 'depth': .013},
        'ind': {'pts': [[sB(.155), .752], [sB(.19), .752], [sB(.22), .754]], 'h': .008, 'depth': .022, 'th': .002,
                'slot': .003},
    }
    if VARIANT == 'A':
        tail = {
            'depth': .075, 'crown': [.008, .05], 'lid_crown': None,
            # a contour guide along the top, round the corner; three stepped brake blades in chrome troughs over a
            # smoked backdrop; the clear band along the foot holds the amber indicator (outboard) and reverse
            'guide': {'pts': [[RS(.545), .960], [RS(.70), .962], [RS(.86), .962], [RS(.93), .959],
                              [SRy(2.50), .953], [SRy(2.43), .940]], 'r': .004, 'depth': .010},
            'trough': .004,
            'brake': [[RS(.95), RS(.56), .932, .009, .013], [RS(.95), RS(.56), .912, .009, .018],
                      [RS(.95), RS(.56), .892, .009, .023]],
            'ind': [[SRy(2.42) + .006, RS(.90), .836, .010, .014]],
            'rev': [[RS(.88), RS(.57), .836, .010, .014]],
            'dark': [[RS(.96), RS(.55), .870, .955, .036]],
            'chrome': [[SRy(2.42) + .004, RS(.56), .818, .858, .026, .006]],
        }
    else:
        tail = {
            'depth': .060, 'lid_depth': .030, 'crown': [.006, .04], 'lid_crown': None,
            'guide': {'pts': [[RS(.62), .945], [RS(.80), .946], [RS(.90), .944], [SRy(2.50), .936],
                              [SRy(2.44), .928]], 'r': .0035, 'depth': .009},
            'lid_guide': {'pts': [[RS(.598), .9455], [L_, .9455]], 'r': .0035, 'depth': .009, 'channel': .018},
            'trough': .004,
            'brake': [[RS(.92), RS(.64), .918, .008, .014]],
            'ind': [[SRy(2.43) + .006, RS(.86), .893, .009, .014]],
            'rev': [[RS(.84), RS(.66), .893, .009, .014]],
            'dark': [[RS(.93), RS(.63), .905, .955, .030]],
            'chrome': [[SRy(2.43) + .004, RS(.64), .880, .908, .022, .005]],
        }
    return {'head': head, 'tail': tail, 'lens_edge': .006}


SEED['props']['lamps'] = make_lamps(SEED['lines'])
SEED['props']['grille'] = {'slats': []}
SEED['props']['lens_grid'] = [.008, .006]
if VARIANT == 'A':
    # vertical polished vanes (7 mm faces at 2.4 cm pitch, 3 cm deep) 1.8 cm behind a polished frame that turns in 3.5 cm
    SEED['props']['grille_mesh'] = {'pattern': 'bars', 'graphic': 'GF_Grille', 'pitch_z': None, 'pitch_s': .024,
                                    'fin': [.007, .030, .018], 'fin_mat': 'chrome', 'margin': .010, 's_max': .60}
else:
    # horizontal polished blades (1.1 cm faces at 4.4 cm pitch) ahead of fine dark vertical fins
    SEED['props']['grille_mesh'] = {'pattern': 'bars', 'graphic': 'GF_Grille', 'pitch_z': .044, 'pitch_s': .030,
                                    'bar': [.011, .012, .028], 'bar_mat': 'chrome',
                                    'fin': [.003, .020, .045], 'fin_mat': 'satin', 'margin': .012, 's_max': .60}
SEED['props']['grille_surround'] = {'width': .020, 'depth': .035, 'backing': .085, 'finish': 'chrome'}
SEED['props']['intake_mesh'] = {'pitch_z': .030, 'pitch_s': .040, 'bar': [.007, .010, .040],
                                'fin': [.004, .020, .048], 'margin': .010, 's_max': .45}
SEED['props']['intake_surround'] = {'width': .010, 'backing': .080}
SEED['props']['vent_surround'] = {'width': .010, 'finish': 'chrome'}
# polished trim (carkit.car): a band round every side window, the inlay graphics (G?_Trim*), the door handles
SEED['props']['trim'] = {'dlo_band': .013, 'handles': 'chrome'}
# mesh rows through the thin trim strips (a strip thinner than the mesh rows is otherwise never cut): the rocker
# strip, the rear bumper blade, the lid bar (A) or the lid light bar (B)
SEED['props']['mesh_rows'] = [{'z': .270, 'x': [.80, 1.0], 'y': [-1.25, 1.25]},
                              {'z': .352, 'x': [0., .62], 'y': [2.3, 3.0]},
                              # the rear reflectors (1.8 cm tall): without a row through them they came out in dashes
                              {'z': .437, 'x': [.55, 1.0], 'y': [2.3, 3.0]},
                              {'z': .897, 'x': [0., .60], 'y': [2.3, 3.0]} if VARIANT == 'A' else
                              {'z': .9455, 'x': [0., .64], 'y': [2.2, 3.0]}]

SEED['graphics'] = make_graphics(SEED['lines'])
