"""P1 sedan: the M0 surfacing example car (an original compact four-door sedan, not modelled on any real car).

This module is only the agent-written SEED. `scripts/carkit_build.py --vehicle p1_sedan --reseed` turns it into
vehicles/p1_sedan/design.blend, and every build reads the .blend, so edits made in Blender's viewport win until the
next --reseed. Coordinates are Blender metres: +Z up, -Y forward, the +x (left) half is drawn and mirrored.

Design intent (original): a compact sedan with a long-hood-for-its-size stance, a tapered nose with 35-45 cm plan
corners, a crisp shoulder line running from the headlamp to the taillamp over both wheels, a lower character line
rising towards the rear arch, a gently rising beltline, a six-light glasshouse with a gloss-black B pillar, a
fastback C pillar that flows into a short ducktail deck, deep lamps that wrap the corners with one angled kink, a
raked face with a framed, wide hexagonal lower grille that carries the plate, a small intake under it and slim corner
vents, and L-shaped taillamps joined by a full-width bar across the boot lid.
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
# 225/40 R19: one inch more rim and 1 cm less sidewall for the same rolling radius (on 225/45 R18 with the body 1.5 cm
# higher the wheels read small for the body, with deep sidewalls and a wide gap over the tyres)
TYRE = dict(rim_in=19, rim_width_in=8.0, tyre_w=.225, aspect=.40)
R_TYRE = 19 * .0254 / 2 + .225 * .40          # .3313
ZW = R_TYRE                                    # wheel centre height at design ride height
DROP = .040                                    # body lowered against the wheels after drawing (stance)
# the arches drop with the body (their circles are in final coordinates): 1.8 cm over the tyre tops
ARCH = dict(r=.360, zc=.361 - DROP)


def circle(cy, cz, r, n=20, squash=1.0):
    """Control points of a closed uniform cubic B-spline that lies on a circle of radius r (side view)."""
    k = 3 / (2 + math.cos(2 * math.pi / n))     # control polygon radius so the curve sits on r
    return [(cy + r * k * math.cos(a), cz + r * k * squash * math.sin(a))
            for a in (2 * math.pi * i / n for i in range(n))]


SEED = {
    'lines': {
        # side silhouette top (x = 0): nose, hood, windshield, roof, backlight, deck, tail. Top and Bottom meet at
        # the nose and tail seams, where the sections collapse to a flat line across the face: keep those two
        # points in a band no shut line or graphic edge runs along (nose: inside the grille opening; tail: in the
        # bumper between the diffuser and the bumper split), or the cuts there tear. The hood rises
        # at an even, slowly easing slope (a steeper stretch over its middle stood 4.4 cm over the edges: a dome).
        # The deck rises evenly from the backlight's foot to its lip, about as much as the belt beside it (dipping
        # 6 mm first, it sagged into a shallow dish ahead of the lip)
        'Top': [(0, -2.300, .500), (0, -2.300, .560), (0, -2.301, .625), (0, -2.303, .690), (0, -2.308, .740),
                (0, -2.315, .770), (0, -2.300, .781), (0, -2.262, .786), (0, -2.165, .801), (0, -1.900, .887),
                (0, -1.500, .921), (0, -1.150, .947), (0, -.960, .970), (0, -.880, .990),
                (0, -.780, 1.045), (0, -.520, 1.185), (0, -.260, 1.325), (0, -.090, 1.400),
                (0, .100, 1.432), (0, .400, 1.446), (0, .720, 1.432), (0, .950, 1.396),
                (0, 1.150, 1.332), (0, 1.400, 1.228), (0, 1.620, 1.150), (0, 1.800, 1.104),
                (0, 1.930, 1.084), (0, 2.040, 1.083), (0, 2.130, 1.085), (0, 2.200, 1.088),
                (0, 2.240, 1.093), (0, 2.262, 1.088), (0, 2.278, 1.058), (0, 2.292, 1.000),
                (0, 2.309, .930), (0, 2.323, .850), (0, 2.333, .760), (0, 2.339, .660),
                (0, 2.340, .570), (0, 2.340, .495)],
        # side silhouette bottom (x = 0): a crisp chin and rear valance, flat floor. Under the nose seam the face
        # leans back about 8 degrees to the chin, its lip 1.5 cm further forward than the lean alone gives (tucked
        # further under, the lower bumper made the car read top-heavy in front view; standing within 2 cm of vertical
        # for 26 cm it read as a blunt wall in the side view). Under the tail seam the face leans 10 degrees down to
        # z .34 and turns under in 3 cm onto a 16-degree ramp (a rounded valance from z .44 down read as a bulbous
        # bumper on a big black tray)
        'Bottom': [(0, -2.300, .500), (0, -2.2965, .460), (0, -2.289, .420), (0, -2.279, .380), (0, -2.265, .340),
                   (0, -2.247, .300), (0, -2.227, .270), (0, -2.198, .245), (0, -2.146, .222),
                   (0, -1.900, .180), (0, -1.500, .173), (0, -.800, .157), (0, .000, .153),
                   (0, .800, .157), (0, 1.500, .180), (0, 1.850, .207), (0, 2.050, .245),
                   (0, 2.190, .285), (0, 2.240, .312), (0, 2.268, .342), (0, 2.292, .375), (0, 2.312, .410),
                   (0, 2.328, .445),
                   (0, 2.338, .472), (0, 2.340, .495)],
        # plan: maximum half width and the height where it occurs; haunches over both axles, narrower doors, and the
        # ends taper in ahead of and behind the arches (3-4 cm by 30 cm out), so the widest point is at the wheels.
        # The widest point climbs towards both ends (hips at 70 cm over the tail, fenders at 65.5 cm over the nose,
        # just under the headlamps' lower edge): held at bumper height it made the ends read as soap bars, wider at
        # the bumpers than at the shoulders, and at 57 / 63 cm the front still read pear-shaped (a fish face)
        'Width': [(.550, -2.300, .590), (.634, -2.297, .590), (.707, -2.262, .615), (.768, -2.209, .640),
                  (.820, -2.139, .655), (.866, -2.036, .655), (.901, -1.883, .645),
                  (.910, -1.678, .615), (.906, -1.500, .575), (.906, -1.360, .560),
                  (.899, -1.100, .555), (.888, -.800, .550), (.884, -.400, .555),
                  (.884, .200, .560), (.890, .600, .565), (.902, .950, .580), (.910, 1.300, .600),
                  (.910, 1.600, .615), (.903, 1.800, .630), (.888, 1.950, .645),
                  (.866, 2.060, .660), (.836, 2.150, .670), (.795, 2.220, .680),
                  (.740, 2.280, .690), (.680, 2.318, .700), (.620, 2.340, .710)],
        # rocker / sill crown: tucked 4-5 cm inside the body so the lower body reads in shadow; 2.5 cm lower between
        # the wheels than first drawn (the body stood 18 cm off the ground). Ahead of and behind the arches it pulls
        # in 4-5 cm more, so the bumpers turn under below the widest point (at full width down to the floor they
        # bulged out like the bottom of a soap bar). Behind the rear arch it pulls in 2-3 cm more again (the rear
        # bumper still read as wide as the hips in rear view, a bulbous bottom). Ahead of the front arch it pulls in
        # 5-6 cm more as well (the lower front corners swelled out under the lamps: cheeks, a fish face).
        # Between the arches it runs 5 cm inside the widest point all along, following the narrower doors in plan:
        # held straight at .850 under a waisted Width line, the lower doors stood vertical at mid-wheelbase and
        # tucked under only at the ends (a dish, a bullseye in the zebra across both doors)
        'Sill': [(.520, -2.300, .515), (.557, -2.300, .440), (.614, -2.273, .370), (.698, -2.217, .310),
                 (.784, -2.045, .280), (.825, -1.668, .250), (.850, -1.200, .200),
                 (.836, -.600, .182), (.834, -.050, .181), (.839, .500, .182), (.851, 1.000, .192),
                 (.853, 1.500, .236), (.838, 1.900, .270), (.765, 2.150, .310),
                 (.705, 2.280, .370), (.630, 2.330, .470), (.570, 2.340, .600)],
        # shoulder crease: headlamp to taillamp, over both wheels; follows the haunches in plan, about 2 cm inside the
        # widest point, ends included (where it stood outside the tapered ends it undercut them: a fold down the cheek)
        # Shoulder and Belt run the full length and roll down the nose and tail faces just under the centre line,
        # like the hood and deck edges do: a line that stops short, or rides level with the centre line where it
        # drops, makes the section rule bend sharply there (a lip, and bullseyes in the zebra)
        'Shoulder': [(.620, -2.300, .600), (.661, -2.294, .660), (.708, -2.305, .706), (.763, -2.268, .736),
                     (.824, -2.130, .798), (.874, -1.911, .830), (.887, -1.647, .856),
                     (.884, -1.360, .866), (.872, -1.000, .871), (.860, -.500, .877),
                     (.858, .200, .888), (.866, .700, .903), (.880, 1.100, .917),
                     (.887, 1.400, .928), (.881, 1.800, .943), (.843, 2.060, .950),
                     (.802, 2.185, .948), (.752, 2.250, .935), (.708, 2.288, .905),
                     (.670, 2.315, .840), (.648, 2.334, .700), (.640, 2.340, .620)],
        # beltline (the body-side edge of the glasshouse; hood and deck edge in front of / behind the cabin)
        # in front of and behind the cabin it is the hood and deck edge: 3-4.5 cm under the centre line, so both
        # crown (level with the centre line they read flat and boxy); it kicks up into the A-pillar foot. Along the
        # doors it sits 2.3 cm lower at the B pillar than it did and rises 5.4 cm from there to the C pillar (the
        # body side under a thin glasshouse read as a slab, 2.2 : 1 against the class's 1.7-1.9). Over the tail it
        # kicks up with the deck's lip and holds its height until the deck's centre rolls over, then rolls down with
        # it, so the deck corner does not start down 3-4 cm ahead of the centre
        'Belt': [(.640, -2.300, .600), (.646, -2.310, .660), (.662, -2.326, .700), (.696, -2.302, .735),
                 (.743, -2.168, .762), (.784, -1.919, .848), (.785, -1.600, .878),
                 (.800, -1.200, .910), (.815, -.920, .945), (.825, -.800, .966),
                 (.826, -.400, .968), (.826, .200, .972), (.825, .800, .996), (.822, 1.200, 1.026),
                 (.812, 1.500, 1.048), (.797, 1.700, 1.050), (.780, 1.950, 1.040),
                 (.760, 2.120, 1.042), (.742, 2.200, 1.050), (.722, 2.250, 1.050),
                 (.705, 2.274, 1.034), (.690, 2.296, .985), (.670, 2.316, .870),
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
            'engine_bay': [-2.02, -1.13, .58, .755],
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
                    # the greenhouse is also grown in along y over the hood's last 28 cm, fully at the A-pillar root
                    # (grown over the rail's height alone, the windshield's lower corners still blended the hood
                    # crown half-way up the glass: a highlight loop in each corner)
                    'gh_front': [-1.20, -0.92],
                    # behind the roof's middle the greenhouse fades over sqrt(h) (h: rail over belt), near even in y
                    # down the C pillar (over h itself the roof fillet ended in 25 cm at the pillar's top: a saddle,
                    # a highlight loop round the backlight's upper corner)
                    'gh_rear': [.30, .5],
                    'crease_fade': [-2.04, -1.80, 2.00, 2.24], 'sill_fade': [-2.05, -1.80, 1.80, 2.05],
                    'end_shrink': .25,
                    # the tail's seam level through the middle of the face, turning up into the corners (straight
                    # from the centre to the corners it showed as a V crease in the rear bumper); it is the
                    # bumper's lower break: under it the lower bumper tucks in 4-5 cm to the floor (the Bottom line),
                    # so the tail no longer ends in a flat slab
                    'end_seam_p': [2., 2.5],
                    # hood: crowned right out to its shut lines, (1 - s)^2 from a 4 mm edge over the belt (with the 2 cm
                    # edge of the deck, the hood was 1.4 cm of crown on a flat top that rolled off at the edges: flat
                    # and wide). The deck: a 4 mm edge too (rolled 2 cm over the belt, its corners over the tail lamps
                    # were soft domes, a bullseye in the zebra and in the paint; at 8 mm a few tight rings remained)
                    'top_edge': [[-2.5, .004], [-1.00, .004], [-0.75, .020], [1.60, .020], [1.95, .004], [2.5, .004]],
                    # rocker: the sill face's top stands 2.5 cm outside the rocker crown, so the lower door stands within
                    # 5 degrees of vertical down to it and turns under in a 6 cm band (from 8 mm the lower door leaned
                    # in 10 degrees all the way down, one soft dark band)
                    'sill_out': .025,
                    # bumper ends: past the sill (sill_fade) the side runs down as a near-plane face, leaning 10-12
                    # degrees, to a defined lower corner 3.5 cm inside the widest point and 6 cm over the floor, and
                    # turns under there in a 6 cm band (one quadratic from the rocker to the widest point made a
                    # soap-bar cheek whose underside showed as black blobs in the front and rear views)
                    'sill_corner': [.035, .06],
                    # shoulder: one crisp break at the Shoulder line, 8-9 cm under the side glass, from 12 degrees
                    # of lean below it to 20 above it up to the belt, the turn over 2 cm (the default shelf rolled
                    # over the line read as no shoulder at all: a deep slab side)
                    'shoulder_ctrl': [[.0100, -.045], [.0010, -.005], [0., 0.], [-.0030, .008]]},
        # door mirror: [y, z] of its pad, on the black sail between the A-pillar foot and the front side glass, about
        # 2 cm under the belt, the head on a short flat body-colour arm (on a stalk over a dark pedestal base, 2.7 cm
        # over the belt, it read as a 1990s capsule; on an 8 cm arm as a stick, 2.20 m across the mirrors where the
        # class is 2.03-2.08)
        # the front plate stands on the face across the grille opening, on a 4 cm bracket block
        'kits': {'mirror': [-0.840, .944 - DROP],
                 'mirror_opts': {'stalk': .035, 'w': .185, 'h': .130, 'sweep': .048, 'lift': .024, 'arm': 'flat'},
                 'plate_front': .500 - DROP, 'plate_front_mount': .040,
                 'plate_rear': .690 - DROP,
                 # parked tandem wipers: [pivot x, pivot y, blade x0, x1, blade y]
                 # (12 cm forward with the cab)
                 'wipers': [[-.46, -1.012, -.44, .20, -0.962], [.17, -1.015, .21, .66, -0.952]]},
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
            # cheeks under the lamps). 16 cm: at 12 the front still read as a straight bar between rounded corners.
            # 22 cm with the drawn front pulled back further (NOSE_K): 17 cm read as a square plan with 15 cm corners
            'bow_front': [.22, .95, -2.16, -1.66, 1.5],
            # p = 1 (fifth entry): a plain parabola across the tail; the default bell turned concave towards the
            # corners and dished the boot lid. 9.5 cm (at 5 cm the rear face read as a flat rectangle, at 7.5 still a
            # flat face)
            'bow_rear': [.095, 1.0, 2.30, 1.85, 1.],
            # arch flares: 1.8 / 2 cm (at 1 / 1.2 cm the arches read as plain holes, the stance weak)
            'flares': [[YF, .355 - DROP, .400, .018, .07], [YR, .355 - DROP, .400, .020, .08]],
            'flare_top': .86 - DROP,
            # the flares fade in from just over wheel-centre height: at the arches' fore and aft feet they were the
            # widest point of the bumper corners (pear-shaped ends in front and rear view)
            'flare_from': [.365 - DROP, .525 - DROP],
            'swages': [],   # a body-side swage (y0, z0, y1, z1, depth, width, ramp) read as a dent at .010; left out
            # ledges (final coordinates): a crisp step with a soft ramp above it. Side: a lower character line rising
            # 7 cm, from 35.5 cm off the ground at the front door to 42.5 cm at the rear arch, a 1.5 cm step under a
            # 12 cm swell, so the lower door tucks in under it (at 5 mm the doors still read as one slab; at the
            # widest point, 36-43 cm up, it read as no body line at all; rising 17 cm it read as a diagonal dent
            # across the doors, and at 4 cm as level, a static slab side).
            # Boot lid lip: a 6 mm step drawn in the rear view on the roll from the deck down the face, the deck
            # side proud (it overhangs the face, a ducktail edge), fading out over the lid's outer 12 cm so it ends
            # before the quarters and the tail corners (a tail ledge run out to the corners twisted them; a 1 cm step
            # higher on the roll read as a dark strip, a black spoiler on the lid).
            # (The front-corner crease is left out: the framed grille and the corner vents give the face its edges.)
            'ledges': [
                {'axis': 'x', 'line': [(-0.98, .395 - DROP), (1.0, .465 - DROP)], 'depth': .015, 'step': .003,
                 'ramp': .12,
                 'up': True, 'span': [-1.0, -.86, .86, 1.0], 'mask': [.72, .80]},
                {'axis': 'y', 'line': [(x, z - DROP) for x, z in ((0., 1.008), (.30, 1.003), (.45, .996), (.61, .988),
                                                                  (.70, .979), (.80, .958))],
                 'depth': .006, 'step': .003, 'ramp': .05, 'up': True, 'dir': 1., 'span': [-1.0, -.9, .56, .68],
                 'mask': [2.05, 2.12]},
                # hood creases: two straight lines 68 cm apart, converging 1 cm to the nose from the cowl; the
                # centre panel stands 4 mm proud of them and blends back over 12 cm (the hood read as one flat plate;
                # diverging from 72 to 86 cm apart towards the lamps they read as wavy, uneven ridges)
                {'axis': 'z', 'line': [(-2.10, .335), (-1.60, .340), (-1.10, .345)], 'depth': .004,
                 'step': .003, 'ramp': .12, 'up': False, 'span': [-2.06, -1.92, -1.14, -1.06], 'mask': [.75, .79]},
            ],
            # pull the lower corners in (y0, y1, z0, z1, x0, x1, amount): the front cheeks read as balloons when
            # the widest point runs round the end (a rear one sheared the rear-facing corner into ripples)
            'tucks': [],   # (a front-corner tuck left a bullseye; the end_shrink section rounds the cheeks now)
            # plate pocket: a 1.5 cm recess 1.5 cm round the rear plate holder (a plate 1 cm proud on a flat field read
            # as stuck on); the front plate stands on a bracket in the grille
            'pockets': [
                {'centre': [0., .690 - DROP], 'half': [.285, .075], 'r': .020, 'depth': .015, 'edge': .005,
                 'face': 1, 'mask': [2.10, 2.18]},
            ],
        },
    },
}


# nose in plan: the front was drawn with its tip at y = -2.30. Stations ahead of NOSE_Y0 are pulled back (scaled by
# NOSE_K, tip at -2.10) and the deform 'bow_front' pushes the centre forward again by 22 cm, so the nose is a curve in
# plan instead of a flat wall, with its tip at -2.32: a 96 cm front overhang (at NOSE_K .90 it was 1.04 m, 10 cm past
# the class, and the blunt nose read long). The corners stand 10, 19, 31 and 39 cm behind the tip at |x| .55, .71, .82
# and .87 (with 17 cm of bow at NOSE_K .75, 8 / 15 / 27 / 36: a square plan in the top view). Front graphics are
# placed on the finished plan (front_wrap()), side graphics through nose().
NOSE_Y0, NOSE_K = -1.70, .67
# CORNER_PULL: every line point and plan graphic ahead of the front wheel can be pulled back by up to this much,
# growing towards the corner from x = .50. Now 0: the front corners are drawn into the key lines themselves, fitted
# to a plan with 35-45 cm corners and a tapered nose (a 26 cm pull on a square drawn plan still read as a rounded
# rectangle, and its station window sheared the creases where it ended)
CORNER_PULL = 0.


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


# cab forward: the windshield base and the A-pillar root move forward CAB_FWD and the header CAB_HDR, and the roof
# rises CAB_UP over the cabin, so the glasshouse is 3 cm taller (the hood ran 1.4 m from its leading edge to the
# windshield, the class is 1.05-1.2 m, under a short windshield: the cab sat back on a 2000s long-hood stance). A y
# field (drawn y): nothing ahead of y -1.60, the hood compressed behind that to the full move at the cowl (-.96), held
# to the A-pillar root, easing to CAB_HDR at the header (-.09) and to nothing by .40; z rises with the roof from the
# windshield base to the header, held to .72 and faded out down the backlight by 1.15. Applied to the Top, Belt and
# RoofRail lines and to the graphics drawn in that stretch (cy)
CAB_FWD, CAB_HDR, CAB_UP = .12, .03, .03


def cy(y):
    if y <= -.96:
        return y - CAB_FWD * _ss(-1.60, -.96, y)
    if y <= -.78:
        return y - CAB_FWD
    if y <= -.09:
        return y - CAB_FWD + (CAB_FWD - CAB_HDR) * _ss(-.78, -.09, y)
    return y - CAB_HDR * (1. - _ss(-.09, .40, y))


def cz(y, z):
    return z + CAB_UP * _ss(-.78, -.09, y) * (1. - _ss(.72, 1.15, y))


def _cab(k, pts):
    if k not in ('Top', 'Belt', 'RoofRail'):
        return pts
    return [(x, cy(y), cz(y, z)) for x, y, z in pts]


SEED['lines'] = {k: _cab(k, v) for k, v in SEED['lines'].items()}


def _face_lift(k, pts):
    if k not in ('Top', 'Bottom', 'Shoulder', 'Belt'):
        return pts
    return [(x, y, fl(z) if y < FACE_Y else z) for x, y, z in pts]


SEED['lines'] = {k: _face_lift(k, v) for k, v in SEED['lines'].items()}


# the nose face stood vertical from the bumper to the bonnet (a flat wall round a cage grille). FRAKE (r1, r2, z1, z2):
# above FRONT_Z0 it rakes back r1 metres per metre (.27, 15 degrees) over the grille, rounded in over the first FRONT_A
# metres, and from z1 to z2 the rate eases up to r2 (.80, 39 degrees), so the face rolls back into the bonnet over
# the lamps (one rate of .60, 31 degrees, from a seam at .652 left no room for a grille under the lamps). The rake is
# ramped in along the drawn station from FRONT_Y0 to the tip (the first half of a smootherstep, as at the tail); the
# grille and lamps lean back with the face. Front graphics are drawn in the wrap and front views and stay on the
# surface. The rake starts at the nose seam (z .503 before the stance drop), where the centre profile's Top and Bottom
# lines meet. Started below the seam, it pushed the face below the seam ahead of the seam itself: the Bottom line then
# ran forward before turning back, a line read as a function of y drops that part, and the lower nose came out as a
# flat lobe with a fold from the lamps' inner ends down to the grille's lower corners and a tear at those corners.
FRAKE, FRONT_Z0, FRONT_A, FRONT_Y0, TIP_Y = (.27, .80, .70, .80), .503, .03, -1.85, -2.30


def _ramp_int(z, z1, z2):
    """The integral of a smoothstep from z1 to z2 (a rate that eases from 0 to 1 over z1..z2)."""
    if z <= z1:
        return 0.
    u = (z - z1) / (z2 - z1)
    return (z2 - z1) * (u ** 3 - u ** 4 / 2) if u < 1 else (z2 - z1) / 2 + (z - z2)


def frake(y, z):
    r1, r2, z1, z2 = FRAKE
    off = r1 * _rake(z - FRONT_Z0, FRONT_A) + (r2 - r1) * _ramp_int(z, z1, z2)
    return off * 2. * _ss5(FRONT_Y0, 2. * TIP_Y - FRONT_Y0, y)


def warp(x, y, z):
    y2, z2 = tail(rcorner(x, nose(corner(x, y))), z)
    return x, y2 + frake(y, z2), z2


def _bow_front(x, y):
    """The deform's plan bow (carkit.surface, bow_front) at a base plan point: metres it moves forward."""
    amt, xb, y_full, y_none, p = SEED['props']['deform']['bow_front']
    t = min(1., max(0., (y - y_none) / (y_full - y_none)))
    return amt * max(0., 1 - (x / xb) ** 2) ** p * t * t * (3 - 2 * t)


def front_wrap(plan):
    """Front graphics are placed where they land on the finished plan (after the nose pull and the bow), so they keep
    their place when the plan is redrawn. On the plan outline (the Width line): sX(x), the wrap coordinate where it
    reaches |x| = x across the front; sB(b), where it stands b metres behind the nose tip. sT(x, b): the wrap
    coordinate of a point on top of the body (bonnet, wing top) at |x| = x, b behind the tip; gt(x, b): that point
    as a drawn plan point (a GT_ graphic vertex)."""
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

    def drawn(u, yb):
        y = yb
        for _ in range(60):
            y += yb - nose(corner(u, y))
        return y
    return (lambda u: float(np.interp(u, xm, sf)), lambda bb: float(np.interp(bb, b, sf)),
            lambda u, bb: float(plan.s_wrap([u], [base(u, bb)])[0]), lambda u, bb: (u, drawn(u, base(u, bb))))


# the plan before the rear pull: rear graphics and lamp internals are drawn on it (rear_wrap() moves them)
_W0 = [(x, nose(corner(x, y)), z) for x, y, z in SEED['lines']['Width']]
SEED['lines'] = {k: [warp(x, y, z) for x, y, z in v] for k, v in SEED['lines'].items()}

# shoulder crease: a ledge drawn on the Shoulder key line itself (so it moves with the line), from behind the headlamp
# to ahead of the tail lamp. The lower side stands 6 mm proud right at the line over a 4 mm step and blends back over
# 8 cm, so the side breaks crisply onto the tumblehome there: the section's soft 8-degree turn alone read as no
# shoulder at all, a soft flank without feature lines, and at 4 mm over 2.5 mm the line still read soft
_SH = Line('Shoulder', SEED['lines']['Shoulder'])
SEED['props']['deform']['ledges'].append(
    {'axis': 'x', 'line': [(float(y), float(np.ravel(_SH.z(np.array([y])))[0])) for y in np.arange(-1.95, 2.051, .05)],
     'depth': .006, 'step': .004, 'ramp': .08, 'up': False, 'span': [-1.82, -1.66, 1.72, 1.90], 'mask': [.72, .80]})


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
    sX, sB, sT, gt = front_wrap(plan)

    def rr(y, d):
        return (y, float(RR.z(y) - d))

    def bl(y, d):
        return (y, float(BL.z(y) + d))

    g = {}
    g['GS_ArchF'] = circle(YF, ARCH['zc'], ARCH['r'], squash=.97)
    g['GS_ArchR'] = circle(YR, ARCH['zc'], ARCH['r'], squash=.97)

    # doors: framed doors whose frames follow the roof rail; B pillar between them
    a_pillar = [rr(cy(y), .014) for y in (-0.72, -0.58, -0.44, -0.30, -0.16, -0.02)]
    # (its top front corner sits 1.6-2 cm under the belt, so the door skin runs up to the belt there and the black
    # sail starts where the door edge rises across the belt into the A pillar: with the corner 1-2 cm over the belt
    # the frame above the belt left a sliver along it, a jagged black notch at the pillar foot)
    # (with the cab forward its front edge leans forward 6 cm up to the A-pillar root, clear of the arch)
    g['GS_DoorF'] = outline([(-0.915, .200, .02), (-0.960, .930, .02), (cy(-0.795), .950, .015)]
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
    # and leans forward 4 degrees with height; the rear door glass rounds its rear top corner over 6 cm. The quarter
    # glass is a long dart: its lower edge one straight line from the rear door to a sharp tail 1.8 cm under the roof
    # rail, 20 cm further back than before, where the rail comes down to the belt (a rounded quarter glass under the
    # arched roof, the side glass one soft arch, echoed an early-2000s compact saloon)
    g['GS_DLO_F'] = outline([bl(cy(-0.600), .010) + (.010,), bl(0.125, .010) + (.012,), rr(0.098, .030) + (.015,)]
                            + [rr(cy(y), .030) + (.05,) for y in (-0.10, -0.25, -0.40)]
                            + [rr(cy(-0.520), .031) + (.015,), (cy(-0.585), float(RR.z(cy(-0.585)) - .032), .010)])
    g['GS_DLO_R'] = outline([bl(0.205, .010) + (.012,), bl(0.925, .010) + (.012,), rr(0.880, .034) + (.06,)]
                            + [rr(y, .030) + (.05,) for y in (0.70, 0.45)]
                            + [rr(0.175, .030) + (.015,)])
    q0, q1 = bl(0.985, .011), rr(1.70, .018)
    g['GS_DLO_Q'] = outline([q0 + (.012,), q1 + (.005,), rr(1.50, .026) + (.08,), rr(1.20, .032) + (.05,),
                             rr(0.980, .032) + (.015,)])
    # flush door handles just under the shoulder crease
    g['GS_HandleF'] = outline([(-0.330, .834, .012), (-0.170, .834, .012), (-0.170, .861, .012), (-0.330, .861, .012)])
    g['GS_HandleR'] = outline([(0.600, .856, .012), (0.760, .856, .012), (0.760, .883, .012), (0.600, .883, .012)])
    # fuel flap: left rear quarter (+x only, see the recipe)
    g['GS_FuelFlap'] = outline([(1.585, .715, .03), (1.745, .715, .03), (1.745, .868, .03), (1.585, .868, .03)])

    # Front graphics are drawn at design height by their place on the finished plan (front_wrap: sX by |x| across
    # the face, sB by set-back from the nose tip round the corner, sT / gt on the bonnet and wing tops).
    # headlamps: a long unit wrapping the corner, one angled kink in its lower edge. Its top edge is the bonnet's
    # front shut line across the face; round the corner it runs on down the shoulder roll under the wing top, so a
    # strip of wing comes forward between the lamp and the bonnet's side shut line to a point at the bonnet corner,
    # and the rear end slopes forward down to a point. On the corners: it starts 49 cm out and wraps 11 cm back onto
    # the wing, 8.5 cm tall at the inner end and 10 cm round the corner, the lower edge 2 cm over the grille's top
    # edge; two projectors, a reflector bowl and a DRL eyebrow fill it (lamps below).
    # (From 40 cm out, 9-13 cm tall and ending at the corner round one projector, it read as a 2005 aftermarket unit
    # set in the face; 10 cm slits under the bonnet's brow with nothing in them read as decals. Run up over the wing
    # top to the side shut line it read as a hook, and the wrap view cannot place an edge on the near-level wing
    # top: z there does not pick out one line.)
    g['GW_HeadL'] = outline([(sX(.488), .797, .008), (sX(.62), .800, .03), (sX(.76), .806, .04), (sB(.30), .811, .02),
                             (sB(.36), .806, .02), (sB(.42), .793, .03), (sB(.475), .772, .006), (sB(.46), .748, .02),
                             (sB(.42), .728, .03), (sB(.33), .710, .03), (sX(.72), .705, .02), (sX(.60), .708, .03),
                             (sX(.522), .712, .008)])
    # bonnet: plan outline, and its front edge in the wrap view. The side edge runs back along the wing top 5 mm
    # inside the wing crown (the Belt line), and on ahead outside the body; the front edge runs 1 cm inside the lamp's
    # top edge across the face (the lamp cut makes the shut line there) and at the corner drops out of the way, so
    # the side edge takes over where the face has turned up into the wing top
    g['GT_Hood'] = outline([(-.25, -2.60, 0), gt(.760, -.30) + (.01,), gt(.763, .10) + (.01,), gt(.765, .40) + (.01,),
                            (.770, cy(-1.65), .06), (.784, cy(-1.45), .10), (.800, cy(-1.10), .05),
                            (.806, cy(-0.858), .015), (.72, cy(-0.866), .04), (.55, cy(-0.898), .10),
                            (-.25, cy(-0.908), 0)])
    # front edge: level at .800 over the grille bar (a 2.5 cm bumper lip above it), then 1 cm inside the lamp's top
    # edge to the corner
    g['GW_HoodF'] = outline([(-.10, .800, 0), (sX(.47), .800, .010), (sX(.52), .787, .006), (sX(.62), .790, .03),
                             (sX(.76), .796, .04), (sB(.29), .801, .02), (sB(.32), .801, .004), (sB(.335), .700, .004),
                             (3.0, .700, 0), (3.0, 3.0, 0), (-.10, 3.0, 0)])
    g['GT_Cowl'] = outline([(-.25, cy(-0.925), 0), (.55, cy(-0.915), .10), (.765, cy(-0.880), .03),
                            (.765, cy(-0.800), .02), (.55, cy(-0.850), .10), (-.25, cy(-0.860), 0)])
    # windshield and backlight: plan outlines inside the A and C pillars
    ws = [(float(RR.x(cy(y)) - .052), cy(y), .06) for y in (-0.70, -0.55, -0.40, -0.25)]
    g['GT_Windshield'] = outline([(-.25, cy(-0.882), 0), (.55, cy(-0.872), .06), (.770, cy(-0.800), .03)] + ws
                                 + [(float(RR.x(cy(-.13)) - .056), cy(-0.128), .03), (.40, cy(-0.108), .1),
                                    (-.25, cy(-0.104), 0)])
    bk = [(float(RR.x(y) - .068), y, .08) for y in (1.15, 1.35, 1.55, 1.72)]
    g['GT_Backlight'] = outline([(-.25, 0.995, 0), (.50, 0.990, .1), (float(RR.x(.99) - .066), 1.005, .12)] + bk
                                + [(float(RR.x(1.83) - .075), 1.832, .10), (.45, 1.842, .1), (-.25, 1.845, 0)])
    # boot lid: plan outline on the deck and rear-view outline down the tail (intersected in the recipe)
    g['GT_Trunk'] = outline([(-.25, 1.900, 0), (.58, 1.908, .06), (.668, 1.955, .03), (.675, 2.60, 0), (-.25, 2.60, 0)])
    # (its lower edge is one straight line at the bumper top: corners rising 7 cm over 4 / 3 cm rounds read as a tray)
    g['GR_Trunk'] = outline([(-.25, .615, 0), (.664, .615, .08), (.672, 1.60, 0), (-.25, 1.60, 0)])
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
    # the clear section: the lamp's lower 5 cm, from its side end round the corner to its inner edge, split from the red
    # by one level line (one two-colour lens, no gap; the band runs past the lamp, which clips it). A clear box inset
    # in the red, with red on three sides round it, read as a separate block stacked into the lamp
    g['GW_RevL'] = outline([(s_rear(2.07), tlift(.765), 0), (RS(.70), tlift(.765), 0), (RS(.70), tlift(.832), 0),
                            (s_rear(2.07), tlift(.832), 0)])

    # bumpers: wrap-view regions; their top edges meet the hood, lamps and boot already cut
    # front bumper cover: everything under the bonnet edge ahead of a split line that runs from 1.5 cm behind the
    # lamp's rear tip back and down to the arch 12 cm ahead of its top (a vertical shut line from the arch up to the
    # lamp split the nose off as a snout)
    g['GW_BumperF'] = outline([(-.10, -1.0, 0), (sB(.86), -1.0, 0), (sB(.86), .690, .02), (sB(.66), .738, .14),
                               (sB(.49), .782, .01), (sB(.45), .820, .01), (-.10, .820, 0)])
    g['GW_BumperR'] = outline([(sR[1.62], -1.0, 0), (plan.length + .10, -1.0, 0), (plan.length + .10, .575, 0),
                               (sR[2.20], .575, .06), (sR[2.00], .568, .1), (sR[1.84], .540, .08),
                               (sR[1.66], .470, .02)])
    # black lower garnishes: side sill (ends inside both wheel openings), front lip, rear diffuser
    # The sill trim's top runs 4-5 cm over the rocker between the wheels, across the sill face (at 10 cm, up onto
    # the lower door, the black band read as a thick 2000s rocker); the doors reach down under it, so it makes their
    # lower edge
    g['GS_SillTrim'] = outline([(-1.10, -1.0, 0), (1.10, -1.0, 0), (1.10, .262, 0), (0.50, .230, .30),
                                (-0.60, .230, .30), (-1.10, .262, 0)])
    g['GF_Lip'] = outline([(-.25, -1.0, 0), (.70, -1.0, 0), (.70, .246, .03), (.42, .236, .12), (-.25, .236, 0)])
    # (the diffuser stood 40 cm deep in the rear view, an oversized black oval under the bumper: now its top is 5 cm
    # lower)
    # (top 2 cm higher again with the valance raised under it)
    # (a crisp trapezoid: with 4 / 12 cm corner rounds it read as an oval blob under the bumper)
    # Its top edge sits where the bumper still faces mostly rearward (tilted down by 15-30 degrees): under it the
    # bumper turns under, and an edge drawn at 32-37 cm ran across faces tilted 45-55 degrees down at the corners,
    # where a millimetre of height moved it by centimetres (a lumpy, cloud-shaped top edge). It sweeps up 5 cm
    # towards the corners, as the bumper's lower edge rises there.
    # (lowered 5 cm and pulled in 4 cm at the ends: under a 23 cm black band the rear read as a tall bumper on a
    # black tray; now the band shows 12-15 cm, its top on faces tilted 45-50 degrees down)
    g['GR_Diffuser'] = outline([(-.25, -1.0, 0), (.58, -1.0, 0), (.58, .350, .03), (.40, .312, .14),
                                (-.25, .305, 0)])
    # front face: a framed lower grille that carries the plate, a wide rounded hexagon (96 x 29 cm) with a straight
    # top edge 2 cm under the lamps and its sides chamfered in to a straight lower edge, filled with a fine mesh
    # (grille_mesh). (A slim gloss bar from lamp to lamp over a plate on blank paint read as no face at all; a 35 cm
    # trapezoid between the lamps as a 2010s spindle.) The nose seam (z .503) runs through the opening.
    g['GF_Grille'] = outline([(-.25, .690, 0), (.400, .690, .030), (.482, .575, .045), (.418, .400, .030),
                              (-.25, .400, 0)])
    # lower intake: a small slot under the grille, 72 x 8 cm with 3.5 cm corners, on the front face only (run on round
    # the corner, its bars showed in profile as a comb). Corner vents (GW_VentF) stand apart at the bumper corners:
    # narrow slots 8 cm wide and 23 cm tall, leaning out with the corners.
    g['GF_Intake'] = outline([(-.25, .268, 0), (.330, .268, .035), (.360, .350, .030), (-.25, .350, 0)])
    g['GW_VentF'] = outline([(sB(.135), .300, .015), (sB(.215), .300, .015), (sB(.255), .520, .02),
                             (sB(.200), .535, .02)])
    return g


# ---------------------------------------------------------------- lamp internals (wrap view, design height)
def make_lamps(lines):
    """Lamp unit layout in the wrap view (s, z), the coordinates of GW_HeadL / GW_TailL; read by carkit.lamps.
    head mod: [s, z, half width, half height, yaw outward (deg)]; tail blades: [s0, s1, z, height, (depth)];
    chrome backdrops: [s0, s1, z0, z1, depth behind the lens, (cove: extra depth along the middle)]."""
    W = Line('Width', lines['Width'])
    plan = PlanPath(W)
    L_ = plan.length
    RS, SRy = rear_wrap(plan)
    sX, sB, sT, _ = front_wrap(plan)
    head = {
        # housing 10 cm deep behind the lens; the lens crowned 6 mm proud of the paint over 4.5 cm (over 3 cm its edge
        # band tilted 17 degrees, a bevel round a flat lens)
        'depth': .10, 'crown': [.006, .045],
        # two round projectors (4 cm lenses) in stepped chrome tunnels through a black inner bezel 3 cm behind the
        # lens, and outboard of them a chrome reflector bowl (the high beam, 5 x 3.8 cm, 3.4 cm deep, yawed round the
        # corner): three depths of chrome under the lens. (Behind a bare bezel the lamp read as two eyes on a flat
        # black plate; three slim modules on a chrome plate read as dice on a tray.) The faces follow half the lens
        # rake. A chrome tier divider runs under the DRL from the inner end to the corner.
        'proj': [[sX(.578), .741, .020, .026, 2.], [sX(.668), .743, .020, .026, 5.]],
        'proj_pitch': .5, 'mask': .030,
        'tunnel': {'steps': [[.009, .004], [.009, .004]], 'lip': .003},
        'bowl': [[sX(.738), .740, .025, .019, 8., .034]],
        'chrome': [[sX(.535), sB(.405), .774, .778, .016]],
        # DRL eyebrow: a 1.2 cm light guide 1 cm under the lamp's top edge, from its inner end round the corner,
        # ending before the wrap's tip (run along the lower edge or round the inner end it traced the lens outline, a
        # cartoon stroke round the lamp)
        'drl': {'pts': [[sX(.52), .786], [sX(.60), .789], [sX(.70), .792], [sX(.78), .795], [sB(.30), .797],
                        [sB(.36), .792], [sB(.405), .782]],
                'r': .006, 'depth': .013},
        # amber indicator blade in the wrap onto the wing, under the DRL, recessed: a 1.4 cm slot in the inner bezel,
        # the blade 4 mm behind it at the floor of a chrome trough (in front of the bezel it read as a floating pencil)
        'ind': {'pts': [[sB(.31), .762], [sB(.36), .761], [sB(.41), .758], [sB(.44), .755]], 'h': .008,
                'depth': .022, 'th': .002,
                'slot': .003},
    }
    # the lid bar's lens stays flush with the lid (lid_crown None): crowned over its 2.3 cm, its lower half tilted to
    # the bright floor and the edge of that reflection tore along the bar with every tenth of a degree of normal
    tail = {
        'depth': .072, 'lid_depth': .030, 'blade_depth': .014, 'crown': [.008, .05], 'lid_crown': None,
        # contour light guide: along the top bar from the boot gap, round the corner, down the side edge
        'guide': {'pts': [[RS(.682), .951], [RS(.810), .951], [RS(.960), .951], [RS(.985), .938],
                          [RS(.975), .880], [RS(.960), .802]], 'r': .004, 'depth': .010},
        'lid_guide': {'pts': [[RS(.658), .9525], [L_, .9525]], 'r': .004, 'depth': .010, 'channel': .020},
        # brake blades stepping back 5 mm each down the lamp, every one in a chrome trough (tl 'trough': flank
        # width), over a smoked (black) backdrop: layers of depth under the red lens, where blades all at one depth
        # on a chrome plate read as flat venetian-blind slats
        'trough': .004,
        'brake': [[RS(.955), RS(.774), .917, .009, .012], [RS(.955), RS(.776), .899, .009, .017],
                  [RS(.955), RS(.781), .881, .009, .022], [RS(.955), RS(.787), .863, .009, .027]],
        # amber indicator and reverse share the clear band along the lamp's foot (an amber lamp cannot shine through
        # red), side by side at one height: the amber outboard from the side end round the corner, the reverse inboard,
        # over a dished chrome reflector (stacked one over the other on a flat chrome plate they read as a cassette)
        'ind': [[SRy(2.075) + .006, RS(.905), .806, .010, .014]],
        'rev': [[RS(.895), RS(.817), .806, .010, .014]],
        'dark': [[RS(.965), RS(.770), .852, .930, .036]],
        'chrome': [[SRy(2.075) + .004, RS(.808), .786, .828, .026, .006]],
    }
    # lens_edge: the lens return at its shut line, 6 mm (2.5 mm showed no lens thickness)
    return {'head': head, 'tail': tail, 'lens_edge': .006}


def _drop_lamps(lay):
    """Lower every z of the lamp layout by DROP (the same stance drop as the graphics); the tail lamp takes the tail
    lift first."""
    h, t = dict(lay['head']), dict(lay['tail'])
    for k in ('guide', 'lid_guide'):
        t[k] = dict(t[k], pts=[[s, tlift(z)] for s, z in t[k]['pts']])
    for k in ('brake', 'ind', 'rev'):
        t[k] = [[a, b, tlift(z) - DROP, *r] for a, b, z, *r in t.get(k, [])]
    for k in ('chrome', 'dark'):
        t[k] = [[a, b, tlift(z0) - DROP, tlift(z1) - DROP, *r] for a, b, z0, z1, *r in t.get(k, [])]
    for k in ('mod', 'proj', 'bowl'):
        h[k] = [[s, z - DROP, *r] for s, z, *r in h.get(k, [])]
    for k in ('drl', 'ind'):
        h[k] = dict(h[k], pts=[[s, z - DROP] for s, z in h[k]['pts']])
    h['chrome'] = [[a, b, z0 - DROP, z1 - DROP, *r] for a, b, z0, z1, *r in h.get('chrome', [])]
    for k in ('guide', 'lid_guide'):
        t[k] = dict(t[k], pts=[[s, z - DROP] for s, z in t[k]['pts']])
    return dict(lay, head=h, tail=t)


SEED['props']['lamps'] = _drop_lamps(make_lamps(SEED['lines']))
SEED['props']['grille'] = {'slats': []}
# lens grid (carkit.car.lens_grid): the lamp lenses get a vertex every 8 mm across and 6 mm up, each with its exact
# normal (on the body's 2 cm triangles their highlights came out as jagged strokes)
SEED['props']['lens_grid'] = [.008, .006]
# mesh insert (carkit.lamps.grille_mesh): a fine diamond mesh of gloss bars (1.9 cm pitch, 4.5 mm bars) clipped to
# the framed opening, 3 cm behind the face inside the opening's painted surround (carkit.car: the bumper turns in
# 3.5 cm round the opening before going dark), the backing 8.5 cm back. (At 3 cm pitch with 6 mm bars the big
# diamonds read as one maker's signature lattice; this pitch reads as a plain sport mesh. With the bars 2 cm back
# behind a 6 mm hem the grille read as a flat black decal on the face.)
SEED['props']['grille_mesh'] = {'pattern': 'diamond', 'graphic': 'GF_Grille', 'angle': 30., 'pitch': .019,
                                'bar': [.0045, .012, .030],
                                'margin': .010, 's_max': .60}
SEED['props']['grille_surround'] = {'width': .012, 'depth': .035, 'backing': .085}
# the lower intake: the crate of gloss bars ahead of satin fins, 4.5 cm back inside the same deep painted return. The
# crate stops at s .66, so the corner vents are open onto the black backing (run on into them, the bars showed in
# profile as a comb under the bumper corner)
SEED['props']['intake_mesh'] = {'pitch_z': .026, 'pitch_s': .046, 'bar': [.008, .010, .045],
                                'fin': [.004, .020, .053], 'margin': .012, 's_max': .45}
SEED['props']['intake_surround'] = {'width': .012, 'backing': .085}
SEED['props']['vent_surround'] = {'width': .010}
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
