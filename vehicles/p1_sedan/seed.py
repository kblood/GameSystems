"""P1 sedan: the M0 surfacing example car (an original compact four-door sedan, not modelled on any real car).

This module is only the agent-written SEED. `scripts/carkit_build.py --vehicle p1_sedan --reseed` turns it into
vehicles/p1_sedan/design.blend, and every build reads the .blend, so edits made in Blender's viewport win until the
next --reseed. Coordinates are Blender metres: +Z up, -Y forward, the +x (left) half is drawn and mirrored.

Design intent (original): a compact sedan with a long-hood-for-its-size stance, a strong shoulder line running from
the headlamp to the taillamp over both wheels, a gently rising beltline, a six-light glasshouse with a gloss-black
B pillar, a fastback C pillar that flows into a short ducktail deck, slim lamps that wrap the corners with one
angled kink, a mesh grille between the lamps over a slim lower intake (the plate on the body between), and
L-shaped taillamps joined by a full-width bar across the boot lid.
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
TRACK = 1.60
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
        # tail: in the bumper between the diffuser and the bumper split), or the cuts there tear. The hood rises
        # at an even, slowly easing slope (a steeper stretch over its middle stood 4.4 cm over the edges: a dome).
        # The deck rises evenly from the backlight's foot to its lip, about as much as the belt beside it (dipping
        # 6 mm first, it sagged into a shallow dish ahead of the lip)
        'Top': [(0, -2.300, .625), (0, -2.299, .652), (0, -2.293, .686), (0, -2.281, .718), (0, -2.262, .746),
                (0, -2.235, .768), (0, -2.195, .787), (0, -2.140, .863), (0, -1.900, .887), (0, -1.500, .921),
                (0, -1.150, .947), (0, -0.960, .970), (0, -0.880, .990), (0, -0.780, 1.045), (0, -0.520, 1.185),
                (0, -0.260, 1.325), (0, -0.090, 1.400), (0, 0.100, 1.432), (0, 0.400, 1.446), (0, 0.720, 1.432),
                (0, 0.950, 1.396), (0, 1.150, 1.332), (0, 1.400, 1.228), (0, 1.620, 1.150), (0, 1.800, 1.104),
                (0, 1.930, 1.084), (0, 2.040, 1.083), (0, 2.130, 1.085), (0, 2.200, 1.088), (0, 2.240, 1.093),
                (0, 2.262, 1.088), (0, 2.278, 1.058), (0, 2.292, 1.000), (0, 2.309, .930), (0, 2.323, .850),
                (0, 2.333, .760), (0, 2.339, .660), (0, 2.340, .570), (0, 2.340, .495)],
        # side silhouette bottom (x = 0): a crisp chin and rear valance, flat floor. Under the nose seam the face
        # leans back about 9 degrees to the chin (3.5 cm by z .36: standing within 2 cm of vertical for 26 cm it read
        # as a blunt wall in the side view)
        'Bottom': [(0, -2.300, .625), (0, -2.300, .585), (0, -2.294, .520), (0, -2.282, .440), (0, -2.265, .360),
                   (0, -2.245, .296), (0, -2.222, .250), (0, -2.195, .220), (0, -2.140, .192), (0, -1.900, .178), (0, -1.500, .158), (0, -0.800, .142),
                   (0, 0.000, .138), (0, 0.800, .142), (0, 1.500, .165), (0, 1.850, .205), (0, 2.050, .255),
                   (0, 2.200, .300), (0, 2.275, .345), (0, 2.312, .395), (0, 2.332, .440), (0, 2.340, .472),
                   (0, 2.340, .495)],
        # plan: maximum half width and the height where it occurs; haunches over both axles, narrower doors, and the
        # ends taper in ahead of and behind the arches (3-4 cm by 30 cm out), so the widest point is at the wheels.
        # The widest point climbs towards both ends (hips at 70 cm over the tail, fenders at 65.5 cm over the nose,
        # just under the headlamps' lower edge): held at bumper height it made the ends read as soap bars, wider at
        # the bumpers than at the shoulders, and at 57 / 63 cm the front still read pear-shaped (a fish face)
        'Width': [(.550, -2.300, .59), (.665, -2.296, .59), (.755, -2.278, .615), (.812, -2.240, .640),
                  (.845, -2.180, .655), (.866, -2.090, .655), (.885, -1.950, .645), (.902, -1.750, .615),
                  (.906, -1.500, .575), (.906, -1.360, .56), (.899, -1.100, .555), (.888, -0.800, .55),
                  (.884, -0.400, .555), (.884, 0.200, .56), (.890, 0.600, .565), (.902, 0.950, .58),
                  (.910, 1.300, .60), (.910, 1.600, .615), (.903, 1.800, .63), (.888, 1.950, .645),
                  (.866, 2.060, .66), (.836, 2.150, .67), (.795, 2.220, .68), (.740, 2.280, .69),
                  (.680, 2.318, .70), (.620, 2.340, .71)],
        # rocker / sill crown: tucked 4-5 cm inside the body so the lower body reads in shadow; 2.5 cm lower between
        # the wheels than first drawn (the body stood 18 cm off the ground). Ahead of and behind the arches it pulls
        # in 4-5 cm more, so the bumpers turn under below the widest point (at full width down to the floor they
        # bulged out like the bottom of a soap bar). Behind the rear arch it pulls in 2-3 cm more again (the rear
        # bumper still read as wide as the hips in rear view, a bulbous bottom). Ahead of the front arch it pulls in
        # 5-6 cm more as well (the lower front corners swelled out under the lamps: cheeks, a fish face).
        # Between the arches it runs 5 cm inside the widest point all along, following the narrower doors in plan:
        # held straight at .850 under a waisted Width line, the lower doors stood vertical at mid-wheelbase and
        # tucked under only at the ends (a dish, a bullseye in the zebra across both doors)
        'Sill': [(.520, -2.300, .515), (.600, -2.297, .44), (.662, -2.278, .37), (.692, -2.230, .31),
                 (.722, -2.100, .28), (.797, -1.750, .25), (.850, -1.200, .200), (.836, -0.600, .182),
                 (.834, -0.050, .181), (.839, 0.500, .182), (.851, 1.000, .192), (.853, 1.500, .236), (.838, 1.900, .27),
                 (.765, 2.150, .31), (.705, 2.280, .37), (.630, 2.330, .47), (.570, 2.340, .60)],
        # shoulder crease: headlamp to taillamp, over both wheels; follows the haunches in plan, about 2 cm inside the
        # widest point, ends included (where it stood outside the tapered ends it undercut them: a fold down the cheek)
        # Shoulder and Belt run the full length and roll down the nose and tail faces just under the centre line,
        # like the hood and deck edges do: a line that stops short, or rides level with the centre line where it
        # drops, makes the section rule bend sharply there (a lip, and bullseyes in the zebra)
        'Shoulder': [(.62, -2.300, .600), (.69, -2.293, .660), (.755, -2.272, .710), (.810, -2.230, .748),
                     (.838, -2.150, .823), (.854, -2.050, .843),
                     (.878, -1.800, .858), (.884, -1.360, .866), (.872, -1.000, .871), (.860, -0.500, .877),
                     (.858, 0.200, .888), (.866, 0.700, .903), (.880, 1.100, .917), (.887, 1.400, .928),
                     (.881, 1.800, .943), (.843, 2.060, .950), (.802, 2.185, .948), (.752, 2.250, .935),
                     (.708, 2.288, .905), (.670, 2.315, .840), (.648, 2.334, .700), (.640, 2.340, .620)],
        # beltline (the body-side edge of the glasshouse; hood and deck edge in front of / behind the cabin)
        # in front of and behind the cabin it is the hood and deck edge: 3-4.5 cm under the centre line, so both
        # crown (level with the centre line they read flat and boxy); it kicks up into the A-pillar foot. Along the
        # doors it sits 2.3 cm lower at the B pillar than it did and rises 5.4 cm from there to the C pillar (the
        # body side under a thin glasshouse read as a slab, 2.2 : 1 against the class's 1.7-1.9). Over the tail it
        # kicks up with the deck's lip and holds its height until the deck's centre rolls over, then rolls down with
        # it, so the deck corner does not start down 3-4 cm ahead of the centre
        'Belt': [(.640, -2.300, .600), (.672, -2.291, .660), (.700, -2.276, .700), (.725, -2.250, .735),
                 (.748, -2.200, .762), (.765, -2.000, .848), (.785, -1.600, .878),
                 (.800, -1.200, .910), (.815, -0.920, .945), (.825, -0.800, .966), (.826, -0.400, .968),
                 (.826, 0.200, .972), (.825, 0.800, .996), (.822, 1.200, 1.026), (.812, 1.500, 1.048),
                 (.797, 1.700, 1.050), (.780, 1.950, 1.040), (.760, 2.120, 1.042), (.742, 2.200, 1.050),
                 (.722, 2.250, 1.050), (.705, 2.274, 1.034), (.690, 2.296, .985), (.670, 2.316, .870),
                 (.650, 2.333, .720), (.640, 2.340, .620)],
        # roof rail: A pillar, cant rail, C pillar (the greenhouse exists where this line is above the belt; it
        # must end on or under the belt at both ends, or the greenhouse would stop with a step)
        'RoofRail': [(.823, -0.800, .962), (.819, -0.720, 1.004), (.793, -0.520, 1.120), (.748, -0.320, 1.240),
                     (.705, -0.140, 1.322), (.678, 0.050, 1.383), (.668, 0.400, 1.400), (.664, 0.750, 1.385),
                     (.662, 0.980, 1.335), (.672, 1.180, 1.255), (.700, 1.400, 1.150), (.728, 1.600, 1.100),
                     (.750, 1.760, 1.072), (.766, 1.900, 1.046), (.776, 2.000, 1.030)],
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
            'body_drop': DROP, 'parcel_shelf': [1.01, 1.78, 1.01],
            # boot tub; its back wall stops at a load sill 1.5 cm under the lid opening's lower edge (.615)
            'trunk_tub': [1.76, 2.17, .55, .99, .63, .600, 2.27],
            # engine bay box (front y, rear y, half width, top z): under the bonnet, inside the rounded front corners
            'engine_bay': [-2.02, -1.01, .58, .755],
        },
        # door_crown: the door section bows out between the widest point and the shoulder (1.8 cm: at 1 cm the
        # doors still read as flat slabs); tuck: the rocker undercut under the widest point (2.6 cm, about 5
        # degrees: at 1.8 cm the lower doors read flat)
        # crease_fade (y in0, in1, out0, out1): the shoulder crease is a feature of the sides only; ahead of y = -1.80
        # (where the headlamp tip takes it over) and behind y = 2.00 it fades into an even arc from the door crown to
        # the belt, so it does not run round the corners and fold them (down the front cheeks it read as a crease).
        # sill_fade (same form): the rocker edge stops at the wheel arches; ahead of and behind them the lower body
        # turns under in one smooth curve (the edge climbing the bumper corners to the seams made rings and a
        # bullseye on both lower corners).
        # end_shrink: the end zone's copies of the section all had their widest point on the seam end, a pole at
        # the bumper corner; the lower ones now shrink in by up to a quarter, so the corner rounds over evenly
        # tuck: the lower door's mid point sits 1.2 cm inside the widest point, outside the chord from the sill face
        # to it, so the lower door crowns and turns under to the sill (at 2.6 cm it lay inside that chord: a flat,
        # faintly hollow slab, one solid band in the zebra)
        'section': {'roof_fillet': .045, 'a_fillet': .028, 'floor_in': .040, 'rocker_r': .012,
                    'sill_face': .070, 'gh_grow': .26, 'smooth_u': .04, 'door_crown': .018, 'tuck': .012,
                    'crease_fade': [-2.04, -1.80, 2.00, 2.24], 'sill_fade': [-2.05, -1.80, 1.80, 2.05],
                    'end_shrink': .25},
        # door mirror: [y, z] of its pad, on the black sail between the A-pillar foot and the front side glass, 2.7 cm
        # over the belt (on the door skin under the belt, on a stalk, it read as a 1990s capsule)
        'kits': {'mirror': [-0.660, .994 - DROP], 'plate_front': .500 - DROP, 'plate_rear': .690 - DROP,
                 # parked tandem wipers: [pivot x, pivot y, blade x0, x1, blade y]
                 'wipers': [[-.46, -0.905, -.44, .20, -0.842], [.17, -0.905, .21, .66, -0.832]]},
        # runtime sidecars (scripts/carkit/export.py): vehicle.json schema 2, seats.json, catalog entry. Seat points
        # are hip points on the cushions (Blender, before the stance drop); door_y: front / rear door centre station
        'runtime': {
            'name': 'P1 sedan',
            'desc': 'Original compact four-door sedan (carkit M0 example): one surface family for body and glasshouse, '
                    'panels cut with real gaps and flanges, closures on hinge pivots, real lamp units.',
            'seats': {'driver': [-.40, -.02, .44 - DROP], 'front-passenger': [.40, -.02, .44 - DROP],
                      'rear-left': [-.33, .84, .42 - DROP], 'rear-right': [.33, .84, .42 - DROP]},
            'door_y': [-.37, .57],
            'cargo': {'sizeM': [1.20, .40, .42], 'maxItemM': [1.10, .38, .40]},
            'fuel': {'capacityL': 55, 'kind': 'petrol'},
            'battery': {'capacityWh': 720, 'voltage': 12.6},
            'dynamics': {
                'massKg': 1480, 'centerM': [0, .50, .05], 'restM': .24, 'compressionM': .14, 'droopM': .15,
                'springNPerM': 36000, 'damperNsPerM': 4300, 'antiRollNPerM': 9500, 'grip': 1.05,
                'longitudinalStiffnessN': 58000, 'corneringStiffnessN': 37000, 'wheelInertia': 1.1,
                'brakeN': 6000, 'handbrakeN': 5600, 'rollingN': 24, 'handbrakeGrip': .5, 'maxSteerRad': .50,
                'drag': .30, 'downforce': .02, 'finalDrive': 3.6, 'reverseRatio': 3.3, 'efficiency': .88,
                'reverseLimitMps': 10, 'ratios': [3.60, 2.10, 1.40, 1.05, .84, .69],
                'torqueCurve': [[800, 170], [1600, 300], [2500, 330], [4500, 330], [5800, 290], [6800, 0]],
                'idleRpm': 800, 'launchRpm': 1800, 'shiftUpRpm': 6000, 'shiftDownRpm': 2600,
            },
        },
        'deform': {
            # p = 1: a plain parabola across the nose (the bell turned concave past x = .49 and creased the
            # cheeks under the lamps). 16 cm: at 12 the front still read as a straight bar between rounded corners
            'bow_front': [.16, .85, -2.16, -1.66, 1.],
            # p = 1 (fifth entry): a plain parabola across the tail; the default bell turned concave towards the
            # corners and dished the boot lid. 7.5 cm (at 5 cm the rear face read as a flat rectangle)
            'bow_rear': [.075, 1.0, 2.30, 1.85, 1.],
            # arch flares: 1.8 / 2 cm (at 1 / 1.2 cm the arches read as plain holes, the stance weak)
            'flares': [[YF, .330, .400, .018, .07], [YR, .330, .400, .020, .08]],
            'flare_top': .86 - DROP,
            # the flares fade in from just over wheel-centre height: at the arches' fore and aft feet they were the
            # widest point of the bumper corners (pear-shaped ends in front and rear view)
            'flare_from': [.34, .50],
            'swages': [],   # a body-side swage (y0, z0, y1, z1, depth, width, ramp) read as a dent at .010; left out
            # ledges (final coordinates): a crisp step with a soft ramp above it. Side: a lower feature line rising
            # 8 cm from the front door to the rear arch (at 4 cm it read level, a static slab side), a 1 cm step
            # under a 16 cm swell (at 5 mm the doors still read as one slab).
            # Boot lid lip: a 6 mm step drawn in the rear view on the roll from the deck down the face, the deck
            # side proud (it overhangs the face, a ducktail edge), fading out over the lid's outer 12 cm so it ends
            # before the quarters and the tail corners (a tail ledge run out to the corners twisted them; a 1 cm step
            # higher on the roll read as a dark strip, a black spoiler on the lid).
            # Front corners: a crease drawn in the wrap view (z, s) from the bumper's lower edge up past the corner
            # vent's outer edge (3-4 cm outboard of it) towards the headlamp's lower edge near its outer end, leaning
            # out 8 cm on the way up, and fading out 4 cm under the lamp (run on into the lamp it stepped the lens,
            # which is the body surface there: a jagged reflection on the lens corner). The front face is the proud
            # side: it stands 1.2 cm out at the line and blends back over 14 cm, so it turns flatter towards the edge
            # and then breaks onto the rounded corner (one round surface from the grille to the arch read as a
            # pillow, a soap-bar cheek in front view).
            'ledges': [
                {'axis': 'x', 'line': [(-0.98, .520), (1.0, .600)], 'depth': .010, 'step': .003, 'ramp': .16,
                 'up': True, 'span': [-1.0, -.86, .86, 1.0], 'mask': [.72, .80]},
                {'axis': 'w', 'line': [(.18, .712), (.30, .722), (.40, .733), (.50, .748), (.58, .768), (.64, .790),
                                       (.72, .822)],
                 'depth': .012, 'step': .003, 'ramp': .14, 'up': False, 'span': [.22, .28, .52, .60],
                 'dir': -1., 'mask': [1.85, 1.95]},
                {'axis': 'y', 'line': [(0., .983), (.30, .978), (.45, .971), (.61, .963), (.70, .954), (.80, .933)],
                 'depth': .006, 'step': .003, 'ramp': .05, 'up': True, 'dir': 1., 'span': [-1.0, -.9, .56, .68],
                 'mask': [2.05, 2.12]},
            ],
            # pull the lower corners in (y0, y1, z0, z1, x0, x1, amount): the front cheeks read as balloons when
            # the widest point runs round the end (a rear one sheared the rear-facing corner into ripples)
            'tucks': [],   # (a front-corner tuck left a bullseye; the end_shrink section rounds the cheeks now)
        },
    },
}


# nose in plan: the front was drawn with its tip at y = -2.30. Stations ahead of NOSE_Y0 are pulled back (scaled by
# NOSE_K, tip at -2.15) and the deform 'bow_front' pushes the centre forward again by 16 cm, so the nose is a curve in
# plan instead of a flat wall, with its tip at -2.31: a 95 cm front overhang (at NOSE_K .90 it was 1.04 m, 10 cm past
# the class, and the blunt nose read long). Graphics keep the stations they were drawn at: s_side() and the plan /
# side outlines remap them.
NOSE_Y0, NOSE_K = -1.70, .75
# the front corners were drawn too square in plan (18 cm of set-back at x = .85 where sedans have 30+): every line
# point and plan graphic ahead of the front wheel is pulled back by up to CORNER_PULL, growing towards the corner
# from x = .50 (26 cm over a 45 cm station window, 54 cm of set-back at x = .87; at 20 cm the plan read as a rounded
# rectangle). Start the ramp at x = .50: from .40 or .45 it shears the hood / fender crease where it ends and hooks
# the zebra under the lamp; a longer station window does not help, and 32 cm bunches the crease end
CORNER_PULL = .26


def _ss(e0, e1, v):
    t = min(1., max(0., (v - e0) / (e1 - e0)))
    return t * t * (3 - 2 * t)


def corner(x, y):
    return y + CORNER_PULL * _ss(.50, .92, abs(x)) ** 1.5 * _ss(-1.65, -2.10, y)


def nose(y):
    return y if y >= NOSE_Y0 else NOSE_Y0 + (y - NOSE_Y0) * NOSE_K


# the rear corners were square in plan too (17 cm of set-back at x = .85): behind the rear wheel the quarters taper
# in towards the tail by up to REAR_PULL, so the tail is a curve in plan (17 cm: at 12 the tail still read square).
# The pull starts flat at x = .62, where the plan lines end on the tail face: any slope left there is a kink between
# the lines and the flat back, a vertical crease down the boot lid and bumper.
REAR_PULL = .17


def _ss5(e0, e1, v):
    t = min(1., max(0., (v - e0) / (e1 - e0)))
    return t * t * t * (t * (6 * t - 15) + 10)


# The rear warps ramp in along y. A smoothstep that is done before the tail made their y compression bunch up mid-way
# and then let go, so the lines turning in for the tail (belt, shoulder) S-bent in plan: rings in the zebra all over
# the rear quarter. A ramp is now the first half of a smootherstep that would end as far past the tail as it starts
# ahead of it: 0 with zero slope and curvature at y0, 1 at TAIL_Y, and its compression only grows towards the tail.
TAIL_Y = 2.34


def _ramp(y, y0):
    return 2. * _ss5(y0, 2. * TAIL_Y - y0, y)


def rcorner(x, y):
    return y - REAR_PULL * _ss(.62, .92, abs(x)) * _ramp(y, 1.45)


# the tail face was a vertical slab: behind the cabin the deck moves by LIFT (above the bumper; now down 5 cm: the
# rear face stood 80 cm from the deck edge to the bumper's lower edge, the class is 60-65; the valance under the
# bumper (Bottom) is 3-4 cm higher too) and the tail face rakes forward with height, RAKE metres per metre above
# the tail seam (z = .495, about 13 degrees), rounded in over the first 12 cm (and ramped in along y, see _ramp), so
# the deck edge becomes a lip about 13 cm ahead of the bumper. Rear graphics drawn on the old face keep their place
# in the wrap view; their heights take the same lift (tlift).
LIFT, RAKE = -.05, .24


def tlift(z, y=3.):
    return z + LIFT * _ss5(1.30, 1.95, y) * _ss(.60, 1.00, z)


def _rake(d, a=.12):
    return 0. if d <= 0 else (d * d / (2 * a) if d < a else d - a / 2)


def tail(y, z):
    z2 = tlift(z, y)
    return y - RAKE * _rake(z2 - .495) * _ramp(y, 1.90), z2


# the bonnet's leading edge sat at 73 cm and the bonnet sloped 10 degrees (a 1990s wedge; the class is 78-82 cm and
# 6 degrees). The hood points behind the nose face are drawn higher (Top, Belt, Shoulder from y = -2.15 back), and
# the nose face's own points (drawn ahead of FACE_Y) lift by up to FLIFT: fully above the lamp line, fading out down
# the face to the bumper. Front graphics and lamp internals drawn on the old face take the same lift (fl).
FLIFT, FACE_Y = .055, -2.16


def fl(z):
    return z + FLIFT * _ss(.45, .80, z)


def _face_lift(k, pts):
    if k not in ('Top', 'Bottom', 'Shoulder', 'Belt'):
        return pts
    return [(x, y, fl(z) if y < FACE_Y else z) for x, y, z in pts]


SEED['lines'] = {k: _face_lift(k, v) for k, v in SEED['lines'].items()}


# the nose face stood vertical from the bumper to the bonnet (a flat wall round a cage grille): above FRONT_Z0 it rakes
# back with height, FRAKE metres per metre (about 27 degrees), rounded in over the first FRONT_A metres, and ramped in
# along the drawn station from FRONT_Y0 to the tip (the first half of a smootherstep, as at the tail); the grille and
# lamps lean back with the face. Front graphics are drawn in the wrap and front views and stay on the surface.
# The rake starts at the nose seam (z .652 before the stance drop), where the centre profile's Top and Bottom lines
# meet. Started lower (at .47), it pushed the face below the seam ahead of the seam itself: the Bottom line then ran
# forward before turning back, a line read as a function of y drops that part, and the lower nose came out as a flat
# lobe with a fold from the lamps' inner ends down to the grille's lower corners and a tear at those corners.
FRAKE, FRONT_Z0, FRONT_A, FRONT_Y0, TIP_Y = .50, .63, .08, -1.85, -2.30


def frake(y, z):
    return FRAKE * _rake(z - FRONT_Z0, FRONT_A) * 2. * _ss5(FRONT_Y0, 2. * TIP_Y - FRONT_Y0, y)


def warp(x, y, z):
    y2, z2 = tail(rcorner(x, nose(corner(x, y))), z)
    return x, y2 + frake(y, z2), z2


# the plan before the rear pull: rear graphics and lamp internals are drawn on it (rear_wrap() moves them)
_W0 = [(x, nose(corner(x, y)), z) for x, y, z in SEED['lines']['Width']]
SEED['lines'] = {k: [warp(x, y, z) for x, y, z in v] for k, v in SEED['lines'].items()}


def rear_wrap(plan):
    """Rear wrap coordinates drawn before the rear corner pull, mapped onto `plan` so they keep their place on the
    body: returns (RS, sR): RS(d) for the drawn distance d back from the tail centre, sR(y) for the body side at drawn
    station y."""
    W0 = Line('Width', _W0)
    old = PlanPath(W0)

    zs = np.array([p[2] for p in _W0])
    ys = np.array([p[1] for p in _W0])

    def SR(s):
        x = float(np.interp(s, old.s, old.P[:, 0]))
        y = float(np.interp(s, old.s, old.P[:, 1]))
        return float(plan.s_of([x], [tail(rcorner(x, y), float(np.interp(y, ys, zs)))[0]])[0])
    return (lambda d: SR(old.length - d)), (lambda y: SR(float(old.s_of([W0.x(y)], [y])[0])))


# ---------------------------------------------------------------- graphics (shut lines, glass, lamps, grille)
def make_graphics(lines):
    L = {k: Line(k, v) for k, v in lines.items()}
    plan = PlanPath(L['Width'])
    RR, BL = L['RoofRail'], L['Belt']

    def s_side(y):
        """Wrap-view coordinate of the body side at drawn station y."""
        y = nose(y)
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
    # (its top front corner sits 1.6-2 cm under the belt, so the door skin runs up to the belt there and the black
    # sail starts where the door edge rises across the belt into the A pillar: with the corner 1-2 cm over the belt
    # the frame above the belt left a sliver along it, a jagged black notch at the pillar foot)
    g['GS_DoorF'] = outline([(-0.915, .200, .02), (-0.896, .930, .02), (-0.795, .950, .015)]
                            + [(y, z, .03) for y, z in a_pillar]
                            + [(0.120, float(RR.z(.12) - .014), .02), (0.148, 1.20, .02), (0.163, .80, .02),
                               (0.168, .200, .02)])
    g['GS_DoorR'] = outline([(0.182, .200, .02), (0.177, .80, .02), (0.162, 1.20, .02),
                             (0.150, float(RR.z(.15) - .014), .02)]
                            + [(y, float(RR.z(y) - .014), .04) for y in (0.35, 0.55, 0.75)]
                            + [(0.940, float(RR.z(.94) - .014), .02), (0.953, 1.20, .02), (0.956, .70, .02),
                               (0.954, .200, .02)])
    # side glass (DLO): inside the door frames; quarter glass in the C pillar. The front glass stops at a near-
    # vertical edge 20 cm behind the A-pillar foot: the gloss-black frame ahead of it is the sail the mirror stands
    # on (run into the pillar foot as a point, it left a 2 cm sliver and the mirror on a stalk off the door skin).
    # The glass runs 3 cm under the roof rail, so the black frames over it are 1.6 cm (at 4.5 cm they read as thick
    # 2000s window surrounds and the glasshouse as boxy). The B pillar (both door frames, gloss black) is 8 cm wide
    # and leans forward 4 degrees with height; the rear door glass rounds its rear top corner over 6 cm and the
    # quarter glass's lower edge kicks up 2.5 cm into the C pillar, so the side glass reads as one arch
    g['GS_DLO_F'] = outline([bl(-0.600, .010) + (.010,), bl(0.125, .010) + (.012,), rr(0.098, .030) + (.015,)]
                            + [rr(y, .030) + (.05,) for y in (-0.10, -0.25, -0.40)]
                            + [rr(-0.520, .031) + (.015,), (-0.585, float(RR.z(-0.585) - .032), .010)])
    g['GS_DLO_R'] = outline([bl(0.205, .010) + (.012,), bl(0.925, .010) + (.012,), rr(0.880, .034) + (.06,)]
                            + [rr(y, .030) + (.05,) for y in (0.70, 0.45)]
                            + [rr(0.175, .030) + (.015,)])
    g['GS_DLO_Q'] = outline([bl(0.985, .011) + (.012,), bl(1.20, .016) + (.20,), bl(1.36, .028) + (.03,),
                             rr(1.50, .050) + (.015,), rr(1.30, .036) + (.04,), rr(0.980, .032) + (.015,)])
    # flush door handles just under the shoulder crease
    g['GS_HandleF'] = outline([(-0.330, .834, .012), (-0.170, .834, .012), (-0.170, .861, .012), (-0.330, .861, .012)])
    g['GS_HandleR'] = outline([(0.600, .856, .012), (0.760, .856, .012), (0.760, .883, .012), (0.600, .883, .012)])
    # fuel flap: left rear quarter (+x only, see the recipe)
    g['GS_FuelFlap'] = outline([(1.585, .715, .03), (1.745, .715, .03), (1.745, .868, .03), (1.585, .868, .03)])

    # headlamps: wrap the corner, one angled kink in the lower edge, the outer tip running back into the hood line;
    # 7-9 cm tall on the front face, bottom edge kept above the nose seam band (.625); round the corner the lower
    # edge drops 2 cm below the face's and holds there to the wheel side of the corner, then sweeps up to the tip:
    # the corner stands 13 cm tall (at 9 / 11 cm, the outer end tapering from the corner, the lamps read as slits
    # set high on the fenders, with blank cheeks under them)
    sF = {y: s_side(y) for y in (-2.22, -2.20, -2.16, -2.14, -2.10, -2.06, -2.05, -2.03, -2.02, -1.98, -1.95, -1.92, -1.80,
                                 -1.66, -1.62, -1.60, -1.50)}
    # (drawn on the old face, so every height on the nose takes the face lift, fl)
    g['GW_HeadL'] = outline([(.365, fl(.730), .010), (.550, fl(.737), .03), (sF[-2.20], fl(.753), .04),
                             (sF[-2.10], fl(.767), .03), (sF[-2.02], fl(.777), .006), (sF[-2.05], fl(.700), .02),
                             (sF[-2.14], fl(.640), .02), (sF[-2.22], fl(.632), .03), (.550, fl(.652), .03),
                             (.365, fl(.658), .010)])
    # hood: plan outline, and its front edge drawn in the wrap view so it meets the lamps and the grille
    # The side edge runs from the lamp's rear tip (final x .732, y -1.929) back along the wing top, widening 1.5 cm
    # per 10 cm to x .784 at y -1.45, and on through the tip ahead in the same straight line, outside the body there:
    # the lamp's top edge is the bonnet's front shut line, and the two meet at the tip in one corner. (Drawn
    # stations: the corner pull and NOSE_K move the points ahead of y -1.65 back; the finals are in the comments.)
    # Held at x .79-.80 out to the tip, the edge ran 5 cm outboard of it, down the side of the wing, and the shut
    # line jogged at the tip; an edge that swung out to the tip did the same.
    g['GT_Hood'] = outline([(-.25, -2.60, 0), (.66, -2.6815, .01),     # final (.66, -2.40)
                            (.675, -2.56, .01),                         # final (.675, -2.30), ahead of the body
                            (.732, -2.1197, .01),                       # final (.732, -1.929), the lamp tip
                            (.752, -1.9221, .03),                       # final (.752, -1.80)
                            (.770, -1.65, .06), (.784, -1.45, .10), (.800, -1.10, .05), (.806, -0.945, .015),
                            (-.25, -0.940, 0)])
    # (behind the face the hood's own points rose 4.4 cm at y = -1.92 and 3.1 cm at y = -1.60)
    g['GW_HoodF'] = outline([(-.10, fl(.752), 0), (.335, fl(.752), .012), (.385, fl(.713), .006),
                             (.550, fl(.731), .03), (sF[-2.20], fl(.747), .04), (sF[-2.10], fl(.761), .03),
                             (sF[-2.02], fl(.777), .010), (sF[-1.92], .800, .05), (sF[-1.60], .800, .02),
                             (3.0, .800, 0), (3.0, 3.0, 0), (-.10, 3.0, 0)])
    g['GT_Cowl'] = outline([(-.25, -0.952, 0), (.735, -0.952, .03), (.735, -0.860, .03), (-.25, -0.860, 0)])
    # windshield and backlight: plan outlines inside the A and C pillars
    ws = [(float(RR.x(y) - .052), y, .06) for y in (-0.70, -0.55, -0.40, -0.25)]
    g['GT_Windshield'] = outline([(-.25, -0.882, 0), (.55, -0.872, .06), (.770, -0.800, .03)] + ws
                                 + [(float(RR.x(-.13) - .056), -0.128, .03), (.40, -0.108, .1), (-.25, -0.104, 0)])
    bk = [(float(RR.x(y) - .068), y, .08) for y in (1.15, 1.35, 1.55, 1.72)]
    g['GT_Backlight'] = outline([(-.25, 0.995, 0), (.50, 0.990, .1), (float(RR.x(.99) - .066), 1.005, .03)] + bk
                                + [(float(RR.x(1.83) - .075), 1.832, .03), (.45, 1.842, .1), (-.25, 1.845, 0)])
    # boot lid: plan outline on the deck and rear-view outline down the tail (intersected in the recipe)
    g['GT_Trunk'] = outline([(-.25, 1.900, 0), (.58, 1.908, .06), (.668, 1.955, .03), (.675, 2.60, 0), (-.25, 2.60, 0)])
    # (its lower edge is one straight line at the bumper top: corners rising 7 cm over 4 / 3 cm rounds read as a tray)
    g['GR_Trunk'] = outline([(-.25, .615, 0), (.664, .615, .012), (.672, 1.60, 0), (-.25, 1.60, 0)])
    # taillamps: L shape, wrap the corner; the inner part rides on the boot lid
    RS, s_rear = rear_wrap(plan)
    sR = {y: s_rear(y) for y in (1.62, 1.66, 1.68, 1.80, 1.84, 2.00, 2.06, 2.09, 2.20)}
    L_ = plan.length
    # (the bar's top edge is level: rising to the centre line it met its mirror image in a kink.) The corner block
    # wraps 10 cm further onto the quarter than it did (to drawn station 2.06 / 2.09): ending at 2.16 it read as a
    # flat-faced box stuck on the corner in side view, and the contour guide ran outside it under the paint
    g['GW_TailL'] = outline([(sR[2.06], tlift(.965), .015), (L_ + .10, tlift(.965), 0), (L_ + .10, tlift(.940), 0),
                             (RS(.58), tlift(.935), .03), (RS(.76), tlift(.912), .015), (RS(.80), tlift(.780), .02),
                             (sR[2.09], tlift(.780), .02)])
    # the clear reverse-lamp section in the lower part of the corner block (one two-colour lens, no gap)
    g['GW_RevL'] = outline([(RS(.955), tlift(.792), .006), (RS(.816), tlift(.792), .006),
                            (RS(.816), tlift(.846), .006), (RS(.955), tlift(.846), .006)])

    # bumpers: wrap-view regions; their top edges meet the hood, lamps and boot already cut
    g['GW_BumperF'] = outline([(-.10, -1.0, 0), (sF[-1.62], -1.0, 0), (sF[-1.66], .50, .02), (sF[-1.80], .615, .08),
                               (sF[-1.98], .742, .06), (sF[-2.10], fl(.770), .01), (-.10, fl(.770), 0)])
    g['GW_BumperR'] = outline([(sR[1.62], -1.0, 0), (plan.length + .10, -1.0, 0), (plan.length + .10, .575, 0),
                               (sR[2.20], .575, .06), (sR[2.00], .568, .1), (sR[1.84], .540, .08),
                               (sR[1.66], .470, .02)])
    # black lower garnishes: side sill (ends inside both wheel openings), front lip, rear diffuser
    # The sill trim's top runs 4-5 cm over the rocker between the wheels, across the sill face (at 10 cm, up onto
    # the lower door, the black band read as a thick 2000s rocker); the doors reach down under it, so it makes their
    # lower edge
    g['GS_SillTrim'] = outline([(-1.10, -1.0, 0), (1.10, -1.0, 0), (1.10, .262, 0), (0.50, .230, .30),
                                (-0.60, .230, .30), (-1.10, .262, 0)])
    g['GF_Lip'] = outline([(-.25, -1.0, 0), (.69, -1.0, 0), (.69, .246, .03), (.42, .236, .12), (-.25, .236, 0)])
    # (the diffuser stood 40 cm deep in the rear view, an oversized black oval under the bumper: now its top is 5 cm lower)
    # (top 2 cm higher again with the valance raised under it)
    # (a crisp trapezoid: with 4 / 12 cm corner rounds it read as an oval blob under the bumper)
    # Its top edge sits where the bumper still faces mostly rearward (tilted down by 15-30 degrees): under it the
    # bumper turns under, and an edge drawn at 32-37 cm ran across faces tilted 45-55 degrees down at the corners,
    # where a millimetre of height moved it by centimetres (a lumpy, cloud-shaped top edge). It sweeps up 5 cm
    # towards the corners, as the bumper's lower edge rises there.
    g['GR_Diffuser'] = outline([(-.25, -1.0, 0), (.62, -1.0, 0), (.62, .455, .03), (.42, .415, .14),
                                (-.25, .405, 0)])
    # front: one dark band across the face (the upper grille runs out to the headlamps' inner ends, only the lamp's
    # shut line between them), the plate on the bumper under it, a slim lower intake. A grille boxed in body colour
    # between the lamps over a 25 cm intake read as a 2000s face. The grille is 11.4 cm tall, its top 5 cm under
    # the bonnet edge (fl(.752) = .804); its outer edge climbs to the lamp's lower inner corner (fl(.658) = .694 at
    # s .365) and ends inside the lamp, so the lamp cut clips it. The nose seam (z = fl(.625) = .652) crosses inside
    # it 1.6 cm above its lower edge, no edge running along it.
    # Now one opening: from under the bonnet edge it runs down past the plate to 40 cm, its sides leaning out from the
    # lamps' lower inner corners to 92 cm across the bottom (a 73 cm slot over a separate 100 cm intake, with 21 cm of
    # blank bumper and the plate between them, read as a fish face). The plate stands on its mesh.
    g['GF_Grille'] = outline([(-.25, .400, 0), (.400, .400, .05), (.460, .425, .03), (.430, .560, .03),
                              (.372, .700, .006), (.372, .750, 0), (-.25, .750, 0)])
    # corner vents: an upright slot in each bumper corner under the lamp's corner, its top leaning out (no intake
    # band between them: the grille is the one opening; without them the corners read as blank cheeks)
    g['GW_VentF'] = outline([(.612, .300, .02), (.684, .300, .02), (.712, .500, .02), (.648, .500, .02)])
    return g


# ---------------------------------------------------------------- lamp internals (wrap view, design height)
def make_lamps(lines):
    """Lamp unit layout in the wrap view (s, z), the coordinates of GW_HeadL / GW_TailL; read by carkit.lamps.
    head proj: [s, z, lens radius, bezel radius, yaw outward (deg)]; tail blades: [s0, s1, z, height, (depth)];
    chrome backdrops: [s0, s1, z0, z1, depth behind the lens, (cove: extra depth along the middle)]."""
    W = Line('Width', lines['Width'])
    plan = PlanPath(W)
    L_ = plan.length
    RS = rear_wrap(plan)[0]
    # wrap coordinate at drawn stations y before the nose compression; a corner s maps to its station, then back
    ys = [-2.28, -2.25, -2.22, -2.20, -2.16, -2.12, -2.10, -2.06, -2.03, -2.00, -1.95]
    s0 = [.7535, .8313, .8744, .8979, .9408, .9817, 1.0019, 1.0422, 1.0722, 1.1023, 1.1523]

    def S(s):
        if s <= .55:
            return s
        y = float(np.interp(s, [.55] + s0, [-2.30] + ys))
        return float(plan.s_of([W.x(nose(y))], [nose(y)])[0]) if y > -2.30 else s

    def pts(P):
        return [[S(a), b] for a, b in P]
    head = {
        # housing 8.5 cm deep behind the lens (at 6.5 the unit read as a shallow tray)
        'depth': .085,
        # one round projector (3.6 cm lens, the low beam) in the full-height part of the lamp, inboard of its
        # lower-edge kink at sF[-2.22], recessed in a stepped bezel: two black walls 1.1 cm deep and chrome steps
        # out to a chrome lip 7.2 cm across, set into a black inner bezel 1.4 cm behind the lens, the lens dome
        # about 4.5 cm back; the inner end of the unit is the smoked inner bezel. (Two rectangular LED modules on a
        # flat chrome plate read as square dice on a tray; two projector rings side by side read as aftermarket
        # angel eyes; a slim LED bar tried inboard of it seated behind the inner bezel, out of sight.) The beam axis
        # follows half the lens rake; the lips are sheared parallel to the lens (carkit.lamps.frame).
        'proj': [[.565, .702, .018, .024, 4.]],
        'proj_pitch': .5, 'mask': .014,
        'tunnel': {'steps': [[.011, .004], [.011, .004]], 'lip': .003},
        # DRL light guide: a level blade at the projector's centre height, from 3 cm outboard of its chrome lip to the
        # corner, where it turns down 3 cm: a hockey stick through the middle of the lamp, under the amber blade.
        # (pts() maps these drawn stations onto the wrap s, which crowds the front face's: drawn .70 is 1.3 cm off
        # the projector's centre, and a blade from there ran through the ring, a stick through the projector. Run
        # up the inner end and along the lower edge 1 cm in, it traced the lens outline, a cartoon stroke round the
        # lamp; a J 2-2.5 cm above the lower edge still followed it and read the same.)
        'drl': {'pts': pts([[.815, .699], [.850, .698], [.880, .696], [.925, .692], [.950, .684], [.965, .672]]),
                'r': .004, 'depth': .010},
        # amber indicator blade under the top edge of the corner wrap, recessed: a 1.4 cm slot in the inner bezel, the
        # blade 4 mm behind it at the floor of a chrome trough (in front of the bezel it read as a floating pencil)
        'ind': {'pts': pts([[.745, .7365], [.850, .742], [.950, .751]]), 'h': .008, 'depth': .018, 'th': .002,
                'slot': .003},
    }
    tail = {
        'depth': .055, 'lid_depth': .030, 'blade_depth': .014,
        # contour light guide: along the top bar from the boot gap, round the corner, down the side edge
        'guide': {'pts': [[RS(.682), .951], [RS(.810), .951], [RS(.960), .951], [RS(.985), .938],
                          [RS(.975), .880], [RS(.960), .802]], 'r': .004, 'depth': .010},
        'lid_guide': {'pts': [[RS(.658), .9525], [L_, .9525]], 'r': .004, 'depth': .010},
        # brake blades stepping back 5 mm each down the lamp, every one in a chrome trough (tl 'trough': flank
        # width), over a smoked (black) backdrop: layers of depth under the red lens, where blades all at one depth
        # on a chrome plate read as flat venetian-blind slats
        'trough': .004,
        'brake': [[RS(.955), RS(.774), .917, .009, .012], [RS(.955), RS(.776), .899, .009, .017],
                  [RS(.955), RS(.781), .881, .009, .022], [RS(.955), RS(.787), .863, .009, .027]],
        # amber indicator and reverse share the clear section (an amber lamp cannot shine through red)
        'ind': [[RS(.950), RS(.826), .829, .010, .014]],
        'rev': [[RS(.950), RS(.826), .809, .010, .014]],
        'dark': [[RS(.965), RS(.770), .852, .930, .036]],
        'chrome': [[RS(.960), RS(.812), .790, .848, .026]],
    }
    # lens_edge: the lens return at its shut line, 5 mm (2.5 mm showed no lens thickness)
    return {'head': head, 'tail': tail, 'lens_edge': .005}


def _drop_lamps(lay):
    """Lower every z of the lamp layout by DROP (the same stance drop as the graphics); the head lamp takes the face
    lift first, the tail lamp the tail lift."""
    h, t = dict(lay['head']), dict(lay['tail'])
    for k in ('guide', 'lid_guide'):
        t[k] = dict(t[k], pts=[[s, tlift(z)] for s, z in t[k]['pts']])
    for k in ('brake', 'ind', 'rev'):
        t[k] = [[a, b, tlift(z) - DROP, *r] for a, b, z, *r in t.get(k, [])]
    for k in ('chrome', 'dark'):
        t[k] = [[a, b, tlift(z0) - DROP, tlift(z1) - DROP, *r] for a, b, z0, z1, *r in t.get(k, [])]
    for k in ('mod', 'proj'):
        h[k] = [[s, fl(z) - DROP, *r] for s, z, *r in h.get(k, [])]
    for k in ('drl', 'ind'):
        h[k] = dict(h[k], pts=[[s, fl(z) - DROP] for s, z in h[k]['pts']])
    h['chrome'] = [[a, b, fl(z0) - DROP, fl(z1) - DROP, *r] for a, b, z0, z1, *r in h.get('chrome', [])]
    for k in ('guide', 'lid_guide'):
        t[k] = dict(t[k], pts=[[s, z - DROP] for s, z in t[k]['pts']])
    return dict(lay, head=h, tail=t)


SEED['props']['lamps'] = _drop_lamps(make_lamps(SEED['lines']))
SEED['props']['grille'] = {'slats': []}
# mesh insert (carkit.lamps.grille_mesh): the grille a fine crate of gloss bars ahead of satin fins, set back in the
# opening
# The bars sit 4.5 cm behind the face, inside the opening's painted surround (carkit.car: the bumper turns in 3.5 cm
# round the opening before going dark), the backing 8.5 cm back: with the bars 2 cm back behind a 6 mm hem the grille
# read as a flat black decal on the face
SEED['props']['grille_mesh'] = {'pitch_z': .026, 'pitch_s': .046, 'bar': [.008, .010, .045],
                                'fin': [.004, .020, .053], 'margin': .012, 's_max': .60}
SEED['props']['grille_surround'] = {'width': .012, 'depth': .035, 'backing': .085}
# (no lower intake mesh: the corner vents are plain slots, and a mesh's bars run from the centre line)
# mesh rows (carkit.car): a level mesh line through the light bar across the boot lid, whose 2.3 cm band fell
# between two rows of vertices there and was never cut
SEED['props']['mesh_rows'] = [{'z': tlift(.9525) - DROP, 'x': [0., .64], 'y': [2.0, 3.0]}]

# stance: the graphics are drawn against the key lines at design height, then the whole body (lines and every
# side / front / rear / wrap graphic) drops by DROP against the wheels; plan graphics and the arch circles stay put
def _place(k, v):
    if k.startswith('GS_Arch'):
        return v
    if k.startswith('GT_'):
        return [(a, rcorner(a, nose(corner(a, b)))) for a, b in v]
    if k.startswith('GS_'):
        # side graphics take the tail lift with the surface (the quarter glass's rear tip sits under the C pillar)
        return [(nose(a), tlift(b, a) - DROP) for a, b in v]
    return [(a, b - DROP) for a, b in v]


SEED['graphics'] = {k: _place(k, v) for k, v in make_graphics(SEED['lines']).items()}
SEED['lines'] = {k: [(x, y, z - DROP) for x, y, z in v] for k, v in SEED['lines'].items()}
