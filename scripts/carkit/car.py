"""Generic car recipe: design.blend -> surface -> cuts -> parts -> kits. Driven by the design's key lines, graphics
and properties only, so a new car is a new design file, not new Python.

Stages: 'clay' (surface, wheel openings, wheels), 'cut' (+ every split line as a real gap with a rolled hem and a
dark return flange, glass, lamps and grille openings), 'full' (+ closures on hinge pivots, lamp internals, interior).

Graphic names the recipe reads (any may be missing; that cut is skipped):
  GS_ArchF/R        wheel openings                      GW_HeadL, GW_TailL   lamps (wrap view)
  GT_Hood+GW_HoodF  bonnet (plan outline, front edge)   GT_Trunk+GR_Trunk    boot lid (plan and rear outline)
  GT_Windshield, GT_Backlight, GT_Cowl                  GS_DoorF/R, GS_DLO_F/R/Q   doors and side glass
  GW_BumperF/R      bumper covers                       GF_Grille, GF_Intake openings
  GS_FuelFlap       fuel flap (+x side only)
  GS_SillTrim, GF_Lip, GR_Diffuser, GW_VentF            black lower garnishes and corner air inlets
  GW_ReflR          rear reflectors                     GW_RevL   clear reverse section of the tail lens
  G?_Trim*          trim inlays (any view; carkit trims): the panel under them takes its trim part, no gap
Lamp internals come from the design property 'lamps' (see lamps.py). Trim from the design property 'trim':
{'dlo_band': width of a band round every side window, 'handles': finish of the door handles} (finish 'chrome'); the
grille, intake and vent surrounds take {'finish': 'chrome'} in their own properties.
"""
import numpy as np

from . import base as K
from .surface import Surface, ledge_eval, pocket_eval, pocket_side
from .design import smooth_max
from .wheels import WheelSpec, build_wheelset
from . import kits
from . import closures, interior, lamps
from .closures import SIDES

# part ids on the shell's part layer
BODY, HOOD, TRUNK, DOOR_F, DOOR_R, BUMPER_F, BUMPER_R, WING, FUEL = 0, 1, 2, 3, 4, 5, 6, 7, 8
SILL, UNDER, REFL = 9, 18, 19
HEAD, TAIL, TAIL_IN, GRILLE, INTAKE, COWL, LIP, DIFFUSER = 10, 11, 12, 13, 14, 15, 16, 17
WINDSHIELD, BACKLIGHT, DLO_F, DLO_R, DLO_Q = 20, 21, 22, 23, 24
FRAME_F, FRAME_R, HANDLE_F, HANDLE_R = 30, 31, 32, 33
REV = 37          # the clear reverse-lamp section inside the tail lens (no gap: one two-colour lens)
SURR = 38         # the front bumper's band round the grille opening (no gap: it is the bumper, with a deep return)
VENT_S = 25       # a side intake's opening (GS_VentS): a dark backing sunk behind it
TMP = 99          # scratch part: faces taken out of the body for a moment (mesh_rows)
# bright trim, one part per host panel (a material split, no gap: the strip stays in its panel's object)
TRIM_B, TRIM_F, TRIM_R, TRIM_BF, TRIM_BR, TRIM_T, TRIM_H, TRIM_W = 40, 41, 42, 43, 44, 45, 46, 47
TRIM_OF = {BODY: TRIM_B, DOOR_F: TRIM_F, FRAME_F: TRIM_F, DOOR_R: TRIM_R, FRAME_R: TRIM_R, BUMPER_F: TRIM_BF,
           SURR: TRIM_BF, BUMPER_R: TRIM_BR, TRUNK: TRIM_T, HOOD: TRIM_H, WING: TRIM_W}

G = .002          # half shut-line gap: 4 mm


# rim finishes: a bare machined alloy is a full metal, which reads near black where nothing bright is mirrored
# in it (a runtime with no environment map); a silver-painted alloy is a pale lacquer over metal flake
ALLOY = {'machined': ((.55, .56, .58), .28, 1.), 'painted': ((.58, .59, .61), .30, .45)}


def wheel_mats(finish='machined'):
    col, rough, metal = ALLOY[finish]
    return dict(
        rubber=K.material('Rubber_Tire', (.018, .018, .019), .78, 0., specular=.35),
        alloy=K.material('Metal_WheelAlloy', col, rough, metal),
        gloss=K.material('Trim_GlossBlack', (.008, .008, .009), .08, 0., coat=1., coat_rough=.02),
        chrome=chrome_mat(),
        rotor=K.material('Metal_BrakeRotor', (.30, .30, .31), .42, 1.),
        caliper=K.material('BrakeCaliper_Graphite', (.10, .105, .11), .45, .3),
    )


def chrome_mat():
    return K.material('Chrome_Bright', (.92, .93, .95), .06, 1.)


def body_mats(paint=None):
    return dict(
        chrome=chrome_mat(),
        paint=paint or K.material('Paint', (.035, .085, .13), rough=.40, metal=.48, coat=1., coat_rough=.04),
        cavity=K.material('Cavity_Black', (.012, .012, .013), .65, 0.),
        glass=K.material('Glass_Laminated_Smoke', (.06, .07, .075), .02, 0., transmission=.0, coat=1.,
                         coat_rough=.0, specular=.6),
        lens=K.thin_cover(K.material('Lamp_Lens_Clear', (.9, .92, .95), .02, 0., transmission=1., ior=1.49)),
        lens_red=K.thin_cover(K.material('Lamp_Lens_Red', (.55, .02, .02), .04, 0., transmission=.85, ior=1.49)),
        reflector=K.material('Chrome_LampReflector', (.85, .86, .88), .12, 1.),
        satin=K.material('Trim_SatinBlack', (.018, .018, .019), .45, 0.),
        gloss=K.material('Trim_GlossBlack', (.008, .008, .009), .08, 0., coat=1., coat_rough=.02),
        led=K.material('Lamp_LED_White', (1, 1, 1), .3, 0., emission=(1, .97, .92), emission_strength=3.),
        led_red=K.material('Lamp_LED_Red', (.6, .02, .02), .3, 0., emission=(1, .05, .03), emission_strength=2.),
    )


# ---------------------------------------------------------------- masks (negative = allowed)
def m_side(V, a0=.35):
    """Faces that look sideways (|nx| above a0)."""
    return (a0 - V['anx']) * .25


def m_out(V, x0):
    return x0 - np.abs(V['x'])


def m_above(V, line, dz):
    return (line.z(V['y']) + dz) - V['z']


def m_front(V, y0):
    return V['y'] - y0


def m_rear(V, y0):
    return y0 - V['y']


def isect(*fs, r=.004):
    out = fs[0]
    for f in fs[1:]:
        out = smooth_max(out, f, r)
    return out


def cut(sh, fn, allowed, inside, gap=G):
    """Split along fn = 0 with a real gap: inside (fn < -gap) becomes `inside` (int or {old: new} map)."""
    sh.field(fn, [-gap, gap], [(-1e5, -gap, inside), (-gap, gap, None), (gap, 1e5, 'keep')], allowed=allowed)


def lens_grid(sh, parts, step):
    """A lamp's lens is the body surface inside its cut, where the body mesh runs 2-2.5 cm triangles: their exact
    normals, interpolated across them, drew the highlights on the lens as jagged strokes. Iso-lines of the wrap
    coordinate s and of z through the parts (step [ds, dz], the design's lens_grid) give the lens a vertex every
    ds x dz, each with its exact normal. Faces keep their parts."""
    verts = [v for v in sh.bm.verts if any(f[sh.PL] in parts for f in v.link_faces)]
    if not verts:
        return
    _, V = sh.attrs(verts, normals=False)
    for key, d in zip(('s', 'z'), step):
        lo, hi = float(V[key].min()), float(V[key].max())
        levels = [float(v) for v in np.arange(np.ceil(lo / d) * d, hi, d)]
        sh.field(lambda W, k=key: W[k], levels, [(-1e5, 1e5, 'keep')], allowed=parts)


def trims(D, sh):
    """Bright trim as a material split (no gap) on whatever panel lies under it: the inlay graphics G?_Trim* (a
    strip along the doors, a bar across the boot lid) and a band `dlo_band` wide round every side window (the frames
    and the door skin under the glass), each face taking its host's trim part (TRIM_OF), so a strip across a shut line
    is cut by it and moves with its panel."""
    g = D.graphics
    T = D.props.get('trim') or {}
    rules = [(-1e5, 0., dict(TRIM_OF)), (0., 1e5, 'keep')]
    hosts = tuple(TRIM_OF)
    w = T.get('dlo_band')
    dlo = [g[n] for n in ('GS_DLO_F', 'GS_DLO_R', 'GS_DLO_Q') if n in g]
    if w and dlo:
        # only outside the glass (0 < d < w): where an outline runs over a panel it was not cut from, its inside
        # stays that panel
        def band(V):
            d = np.minimum.reduce([G.sdf(V) for G in dlo])
            return isect(np.maximum(d - w, -d), m_side(V, .3), m_out(V, .5))
        sh.field(band, [0.], rules, allowed=hosts)
    mask = {'GS': lambda V: (m_side(V, .3), m_out(V, .5)), 'GF': lambda V: (V['ny'] + .3, V['y']),
            'GR': lambda V: (.3 - V['ny'], -V['y']), 'GT': lambda V: (.3 - V['nz'],), 'GW': lambda V: ()}
    for name in sorted(n for n in g if n[2:].startswith('_Trim')):
        G = g[name]
        sh.field(lambda V, G=G: isect(G.sdf(V), *mask[G.kind](V)), [0.], rules, allowed=hosts)


# ---------------------------------------------------------------- the recipe
# Stations that keep each end graphic on its own end of the car (a wrap graphic's outline also exists on the far end
# and on the far side of the centre line): the lamps, openings and bumper splits are cut only ahead of / behind
# these y values. The defaults fit a car about 4.6 m long; a design overrides any of them with the property
# 'cut_masks' {name: y}, e.g. a shorter car whose corner vents start behind y = -1.9.
CUT_MASKS = {'head': -1.6, 'tail': 1.6, 'rev': 1.6, 'grille': -2.0, 'intake': -2.0, 'vent': -1.9, 'lip': -2.0,
             'diffuser': 2.0, 'refl': 1.7, 'trunk': 1.5, 'bumper_f': -1.2, 'bumper_r': 1.2, 'surround': -2.0}


def cut_body(D, sh):
    g = D.graphics.get
    Lb = D['Belt']
    Ls = D['Shoulder']
    cm = {**CUT_MASKS, **(D.props.get('cut_masks') or {})}

    arches = [g(n) for n in ('GS_ArchF', 'GS_ArchR') if g(n)]
    if arches:
        sh.field(lambda V: isect(np.minimum.reduce([a.sdf(V) for a in arches]), m_out(V, .60)),
                 [0.], [(-1e5, 0., None), (0., 1e5, 'keep')])
    # mesh rows: a graphic thinner than the rows of the mesh (the 2.3 cm light bar across the boot lid) can fall
    # between two rows of vertices, and a cut only finds a zero crossing where an edge's two ends straddle it: across
    # the lid the bar was never cut, so its guide stood in the paint. A level mesh line through the band first gives
    # every column a vertex inside it. Each row: {'z', 'x': [x0, x1] (|x|), 'y': [y0, y1]}, final coordinates; the
    # line is drawn only on body faces in that box (taken out as TMP and put back), so it ends inside the graphic.
    # (The box reaches 15 cm above and below the row: faces are taken by their mean, and at 4 cm the tall faces on
    # the tail face were left out, so the row came out in pieces.)
    for row in D.props.get('mesh_rows') or []:
        z0, (x0, x1), (y0, y1) = row['z'], row['x'], row['y']
        sh.field(lambda V: np.maximum.reduce([np.abs(V['z'] - z0) - .15, np.abs(V['x']) - x1, x0 - np.abs(V['x']),
                                              y0 - V['y'], V['y'] - y1]),
                 [], [(-1e5, 0., TMP)], allowed=(BODY,))
        sh.field(lambda V: V['z'] - z0, [0.], [(-1e5, 1e5, BODY)], allowed=(TMP,))
    f_head = lambda V: isect(g('GW_HeadL').sdf(V), m_front(V, cm['head']), m_out(V, .05))  # noqa: E731
    f_tail = lambda V: isect(g('GW_TailL').sdf(V), m_rear(V, cm['tail']))  # noqa: E731
    lg = D.props.get('lens_grid')
    if g('GW_HeadL'):
        cut(sh, f_head, (BODY,), HEAD)
        if lg:
            lens_grid(sh, (HEAD,), lg)
    if g('GW_TailL'):
        cut(sh, f_tail, (BODY,), TAIL)
        if g('GW_RevL'):
            sh.field(lambda V: isect(g('GW_RevL').sdf(V), m_rear(V, cm['rev'])), [0.],
                     [(-1e5, 0., REV), (0., 1e5, 'keep')], allowed=(TAIL,))
        if lg:
            lens_grid(sh, (TAIL, REV), lg)
    if g('GF_Grille'):
        cut(sh, lambda V: isect(g('GF_Grille').sdf(V), m_front(V, cm['grille'])), (BODY,), GRILLE)
    if g('GF_Intake'):
        cut(sh, lambda V: isect(g('GF_Intake').sdf(V), m_front(V, cm['intake'])), (BODY,), INTAKE)
    if g('GW_VentF'):
        cut(sh, lambda V: isect(g('GW_VentF').sdf(V), m_front(V, cm['vent']), m_out(V, .05)), (BODY,), INTAKE)
    if g('GF_Lip'):
        cut(sh, lambda V: isect(g('GF_Lip').sdf(V), m_front(V, cm['lip'])), (BODY,), LIP)
    if g('GR_Diffuser'):
        cut(sh, lambda V: isect(g('GR_Diffuser').sdf(V), m_rear(V, cm['diffuser'])), (BODY,), DIFFUSER)
    if g('GW_ReflR'):
        cut(sh, lambda V: isect(g('GW_ReflR').sdf(V), m_rear(V, cm['refl']), m_out(V, .05)), (BODY,), REFL, gap=.0015)
    if g('GS_SillTrim'):
        cut(sh, lambda V: isect(g('GS_SillTrim').sdf(V), m_out(V, .55)), (BODY,), SILL)
    if g('GS_VentS'):
        # a side intake's opening, drawn in the side view (usually inside a side pocket's cove): faces that look
        # sideways only, so the cove's upper and lower walls stay painted returns
        cut(sh, lambda V: isect(g('GS_VentS').sdf(V), m_side(V, .3), m_out(V, .5)), (BODY,), VENT_S)
    if g('GT_Hood'):
        def f_hood(V):
            f = isect(g('GT_Hood').sdf(V), m_above(V, Lb, -.10))
            if g('GW_HoodF'):
                # the plan edge along the wing and the front edge over the lamps meet at the lamp tip in one corner,
                # rounded over 1 cm (where the two edges ran close together along the wing, a wider blend or the
                # switch from one to the other showed as a jog)
                f = isect(f, g('GW_HoodF').sdf(V), r=.01)
            return f
        cut(sh, f_hood, (BODY,), HOOD)
    if g('GT_Windshield'):
        cut(sh, lambda V: isect(g('GT_Windshield').sdf(V), m_above(V, Lb, .01)), (BODY,), WINDSHIELD)
    if g('GT_Backlight'):
        cut(sh, lambda V: isect(g('GT_Backlight').sdf(V), m_above(V, Lb, .01)), (BODY,), BACKLIGHT)
    if g('GT_Cowl'):
        cut(sh, lambda V: isect(g('GT_Cowl').sdf(V), m_above(V, Lb, -.03)), (BODY,), COWL, gap=.0015)
    if g('GT_Trunk') and g('GR_Trunk'):
        cut(sh, lambda V: isect(g('GT_Trunk').sdf(V), g('GR_Trunk').sdf(V), m_rear(V, cm['trunk'])),
            (BODY, TAIL), {BODY: TRUNK, TAIL: TAIL_IN})
    if g('GW_BumperF'):
        cut(sh, lambda V: isect(g('GW_BumperF').sdf(V), m_front(V, cm['bumper_f'])), (BODY,), BUMPER_F)
    if g('GW_BumperR'):
        cut(sh, lambda V: isect(g('GW_BumperR').sdf(V), m_rear(V, cm['bumper_r'])), (BODY,), BUMPER_R)
    # doors: the side mask is looser than the default (|nx| above .2, not .35): a body-side feature ledge turns its
    # faces almost level for a few millimetres, and at .35 they dropped out of the door, leaving slits along it with
    # deep painted returns inside the door (a dark line in the paint, folded charts in uv1)
    if g('GS_DoorF'):
        cut(sh, lambda V: isect(g('GS_DoorF').sdf(V), m_side(V, .2), m_out(V, .5)), (BODY,), DOOR_F)
    if g('GS_DoorR'):
        cut(sh, lambda V: isect(g('GS_DoorR').sdf(V), m_side(V, .2), m_out(V, .5)), (BODY,), DOOR_R)
    # front wing: what is left of the body side ahead of the front door, outboard of the bonnet
    if g('GS_DoorF'):
        y_door = float(g('GS_DoorF').bbox()[0][0])
        Lsill = D['Sill']
        cut(sh, lambda V: isect(V['y'] - (y_door + .03), (.55 - np.abs(V['x'])), Ls.z(V['y']) + .25 - V['z'],
                                Lsill.z(V['y']) + .035 - V['z']),
            (BODY,), WING)
    if g('GS_DLO_F'):
        cut(sh, lambda V: isect(g('GS_DLO_F').sdf(V), m_side(V, .3), m_out(V, .5)), (DOOR_F,), DLO_F, gap=.0015)
    if g('GS_DLO_R'):
        cut(sh, lambda V: isect(g('GS_DLO_R').sdf(V), m_side(V, .3), m_out(V, .5)), (DOOR_R,), DLO_R, gap=.0015)
    if g('GS_DLO_Q'):
        cut(sh, lambda V: isect(g('GS_DLO_Q').sdf(V), m_side(V, .3), m_out(V, .5)), (BODY,), DLO_Q, gap=.0015)
    # window frames above the belt: gloss black (B pillar and DLO surround)
    sh.field(lambda V: (Lb.z(V['y']) + .004) - V['z'], [0.], [(-1e5, 0., {DOOR_F: FRAME_F, DOOR_R: FRAME_R}),
                                                            (0., 1e5, 'keep')], allowed=(DOOR_F, DOOR_R))
    if g('GS_HandleF'):
        cut(sh, lambda V: isect(g('GS_HandleF').sdf(V), m_side(V), m_out(V, .5)), (DOOR_F,), HANDLE_F, gap=.0015)
    if g('GS_HandleR'):
        cut(sh, lambda V: isect(g('GS_HandleR').sdf(V), m_side(V), m_out(V, .5)), (DOOR_R,), HANDLE_R, gap=.0015)
    if g('GS_FuelFlap'):
        cut(sh, lambda V: isect(g('GS_FuelFlap').sdf(V), m_side(V), .3 - V['x']), (BODY,), FUEL, gap=.0015)
    # underbody: whatever faces the ground is dark undercoat, so the floor never reads as painted (no gap)
    sh.field(lambda V: isect(V['nz'] + .55, V['z'] - .45), [0.],
             [(-1e5, 0., {BODY: UNDER, BUMPER_F: UNDER, BUMPER_R: UNDER}), (0., 1e5, 'keep')],
             allowed=(BODY, BUMPER_F, BUMPER_R))
    # grille surround: the bumper faces within `width` of the grille opening (no gap; they stay in the bumper), so
    # the opening can turn in as a deep painted return like a pressed bumper's (a 6 mm hem going dark at once read
    # as a flat decal on the face)
    # (the lower intake and the corner vents take the same band when the design gives them an intake_surround /
    # vent_surround)
    for name, key in (('GF_Grille', 'grille_surround'), ('GF_Intake', 'intake_surround'),
                      ('GW_VentF', 'vent_surround')):
        gs = D.props.get(key)
        if gs and g(name):
            sh.field(lambda V, G=g(name), w=gs.get('width', .012): isect(G.sdf(V) - w, m_front(V, cm['surround'])),
                     [0.], [(-1e5, 0., TRIM_BF if gs.get('finish') == 'chrome' else SURR), (0., 1e5, 'keep')],
                     allowed=(BUMPER_F,))
    trims(D, sh)


PAINTED = {'Body_Shell': (BODY, TRIM_B), 'Bumper_F': (BUMPER_F, SURR, TRIM_BF), 'Bumper_R': (BUMPER_R, TRIM_BR),
           'FuelFlap_Skin': (FUEL,)}
SIDED = {'Door_%s_Skin': {'F': DOOR_F, 'R': DOOR_R}, 'Wing_%s': {'F': WING}}
GLASS = {'Glass_Windshield': (WINDSHIELD,), 'Glass_Backlight': (BACKLIGHT,)}
SIDE_GLASS = {'Glass_Door_%sL': DLO_F, 'Glass_Door_%sR': DLO_R}


def make_parts(sh, M, body, flange=((.0015, .6), (.006, 0.), (.010, 0.)), grille=None, intake=None, trim=None,
               side_vent=None):
    """One object per part. Every cut edge turns in as a painted return (the rolled hem and 6 mm of pressed flange)
    that then goes dark, so shut lines read alike on every panel instead of as black strokes on some and hairlines on
    others. Closures get a deep painted return (their shut faces) and an inner panel offset to the return's depth, so
    an opened door, bonnet or boot lid reads as a pressed panel with thickness. grille: the design's grille_surround
    ({'depth': painted return round the grille opening, 'backing': depth of the backing behind the opening}); intake:
    the design's intake_surround ({'backing': ..., default 5 cm; 'backing_mat': the backing's finish, a key of M,
    default 'satin'). trim: the design's trim property (handles).
    Trim parts (TRIM_OF) take M['chrome'] in their host panel's object."""
    grille = grille or {}
    trim = trim or {}
    deep = ({p: (flange[0], (grille['depth'], 0.)) + tuple(flange[2:]) for p in (SURR, TRIM_BF)}
            if grille.get('depth') else None)
    objs = {}
    IM = interior.mats()
    bright = M['chrome']
    used = {p for p in set(TRIM_OF.values()) if sh.faces((p,))}

    def pm(parts):
        # (a trim part with no faces adds no material slot: a car without trim exports as before)
        return {p: (bright if p in TRIM_OF.values() else M['paint']) for p in parts
                if p not in TRIM_OF.values() or p in used}

    def mk(name, parts, mat, side=None, fl=flange, fmat=M['cavity'], inset=0., own=None, inset_dir=None):
        own = (2 if fl is flange else 1) if own is None else own
        fp = deep if fl is flange and deep and (SURR in parts or TRIM_BF in parts) else None
        o = sh.to_object(name, parts, mat, body, side=side, inset=inset, flange=fl, flange_mat=fmat if fl else None,
                         flange_own=own, inset_dir=inset_dir, flange_parts=fp)
        if o is not None:
            objs[name] = o
        return o
    for name, parts in PAINTED.items():
        mk(name, parts, pm(parts))
    for name, part, depth in (('Hood', HOOD, .03), ('Trunk', TRUNK, .03)):
        mk(name + '_Skin', (part, TRIM_OF[part]), pm((part, TRIM_OF[part])), fl=((.0015, .6), (depth, 0.)),
           fmat=M['paint'])
        mk(name + '_Inner', (part, TRIM_OF[part]), M['cavity'], fl=None, inset=depth + .0015)
    hmat = bright if trim.get('handles') == 'chrome' else M['paint']
    for lab, sd in SIDES:
        for fr, door, frame in (('F', DOOR_F, FRAME_F), ('R', DOOR_R, FRAME_R)):
            tr = TRIM_OF[door]
            dm = {door: M['paint'], frame: M['gloss']}
            if tr in used:
                dm[tr] = bright
            mk('Door_%s%s_Skin' % (fr, lab), (door, frame, tr), dm, sd, fl=((.0015, .6), (.06, 0.)), fmat=M['paint'])
            mk('Door_%s%s_Inner' % (fr, lab), (door, frame, tr), IM['trim'], sd, fl=None, inset=.0615)
        mk('Door_F%s_Handle' % lab, (HANDLE_F,), hmat, sd, fl=((.0012, .6), (.016, 0.)))
        mk('Door_R%s_Handle' % lab, (HANDLE_R,), hmat, sd, fl=((.0012, .6), (.016, 0.)))
        mk('Wing_F%s' % lab, (WING, TRIM_W), pm((WING, TRIM_W)), sd)
        mk('Glass_Door_F%s' % lab, (DLO_F,), M['glass'], sd, fl=None, inset=.003)
        mk('Glass_Door_R%s' % lab, (DLO_R,), M['glass'], sd, fl=None, inset=.003)
        mk('Glass_Quarter_%s' % lab, (DLO_Q,), M['glass'], sd, fl=None, inset=.003)
    for name, parts in GLASS.items():
        mk(name, parts, M['glass'], fl=None, inset=.002)
    # cowl: a black panel sunk 8 mm under the hood's trailing edge and the foot of the screen
    mk('Cowl', (COWL,), M['satin'], fl=((.002, .3), (.03, 0.)), fmat=M['cavity'], inset=.008)
    # grille and intake: open holes with a deep dark return and a recessed mesh backing. The backings are pushed
    # straight back (+y): an opening may span the nose seam, where the surface normals fold and an inset along them
    # crumples the backing
    mk('Grille_Backing', (GRILLE,), M['gloss'], fl=None, inset=grille.get('backing', .035), inset_dir=(0, 1, 0))
    # (a deep corner duct with no mesh in it shows its backing whole: a satin plate there catches the sky like a
    # grey card, so such a design asks for the matte cavity black)
    mk('Intake_Backing', (INTAKE,), M[(intake or {}).get('backing_mat', 'satin')], fl=None,
       inset=(intake or {}).get('backing', .05), inset_dir=(0, 1, 0))
    # side intake: its backing sunk along the surface normals (side_vent {'backing': depth}, default 6 cm)
    mk('VentS_Backing', (VENT_S,), M['satin'], fl=None, inset=(side_vent or {}).get('backing', .06))
    mk('Underbody', (UNDER,), M['cavity'], fl=None)
    for lab, sd in SIDES:
        mk('Reflector_R_%s' % lab, (REFL,), M['lens_red'], sd, fl=((.001, .6), (.006, 0.)))
    for name, part in (('Sill_Trim', SILL), ('Lip_F', LIP), ('Diffuser_R', DIFFUSER)):
        mk(name, (part,), M['satin'], fl=((.0015, .6), (.009, 0.)))
    return objs


def add_kits(D, bvh, M, body, objs):
    P = D.props
    k = P.get('kits', {})
    mr = k.get('mirror')
    if mr:
        y, z = mr
        hit, nrm = kits.surface_hit(bvh, (2.0, y, z), (-1, 0, 0))
        if hit is not None:
            for lab, sd in SIDES:
                for o in kits.mirror(lab, sd, M, body, (hit.x, y, z), normal=nrm, **(k.get('mirror_opts') or {})):
                    objs[o.name] = o
    if k.get('wipers'):
        for o in kits.wipers(bvh, M, body, k['wipers']):
            objs[o.name] = o
    if k.get('exhaust'):
        for o in kits.exhaust(bvh, M, body, k['exhaust']):
            objs[o.name] = o
    for key, name, direction in (('plate_front', 'Plate_F', (0, 1, 0)), ('plate_rear', 'Plate_R', (0, -1, 0))):
        pz = k.get(key)
        if pz is None:
            continue
        origin = (0, -6.0 * direction[1], pz)
        hit, nrm = kits.surface_hit(bvh, origin, direction)
        if hit is not None:
            n = nrm if nrm.dot(__import__('mathutils').Vector(direction)) < 0 else -nrm
            # (12 mm proud read as a stuck-on edge); <key>_mount: a bracket block behind it (a plate on a grille)
            for o in kits.plate(name, hit + n * .005, n, M, body, mount=k.get(key + '_mount', 0.)):
                objs[o.name] = o


def build(D, stage='clay', quality='lod0', paint=None):
    P = D.props
    hp = P['platform_hardpoints']
    q = dict(lod0=(260, 4), game0=(140, 3), quick=(170, 3), lod1=(80, 2), lod2=(40, 1))[quality]
    surf = Surface(D, params=P.get('section') or {}, nu=q[0], nt_per_span=q[1], deform=P.get('deform') or {})
    sh = surf.build('BodyShell')
    # feature-line ledges: mesh lines along each step, so the crisp edge is in the mesh, not between its vertices
    for L in (P.get('deform') or {}).get('ledges', []):
        w = L['step']
        sh.field(lambda V, L=L: ledge_eval(L, V['x'], V['y'], V['z'], D.plan)[1], [-w, 0., w],
                 [(-1e5, 1e5, 'keep')])
    # pockets (a plate recess, a side intake's cove): mesh lines round the rim, kept on their own face (the outline,
    # drawn in an end or side view, would otherwise cut through the other end or side too)
    for Kp in (P.get('deform') or {}).get('pockets', []):
        e = Kp['edge']
        sh.field(lambda V, Kp=Kp: pocket_eval(Kp, V['x'], V['y'], V['z'])[0]
                 + 10. * np.maximum(Kp['mask'][0] - pocket_side(Kp, V['x'], V['y']), 0.), [-e, 0., e],
                 [(-1e5, 1e5, 'keep')])
    M = body_mats(paint)
    root = K.empty(P.get('vehicle_id', 'Vehicle'))
    body = K.empty('Body', (0, 0, 0), root)
    if stage == 'clay':
        arches = [D.g(n) for n in ('GS_ArchF', 'GS_ArchR') if n in D.graphics]
        if arches:
            sh.field(lambda V: isect(np.minimum.reduce([a.sdf(V) for a in arches]), m_out(V, .60)),
                     [0.], [(-1e5, 0., None), (0., 1e5, 'keep')])
        shell = sh.to_object('Body_Shell', None, M['paint'], body)
        objs = {'Body_Shell': shell}
    else:
        ref = sh.to_object('Ref_Surface', None, M['paint'], None)
        ref.hide_render = True
        ref.hide_set(True)
        bvh = kits.ref_bvh(ref)
        cut_body(D, sh)
        objs = make_parts(sh, M, body, grille=P.get('grille_surround'), intake=P.get('intake_surround'),
                          trim=P.get('trim'), side_vent=P.get('side_vent'))
        shell = objs['Body_Shell']
        add_kits(D, bvh, M, body, objs)
        lamp_nodes = lamps.build_lamps(D, sh, M, body, objs,
                                       dict(HEAD=HEAD, TAIL=TAIL, TAIL_IN=TAIL_IN, REV=REV))
        lamps.grille_slats(D, sh, GRILLE, M['gloss'], body, objs)
        lamps.grille_mesh(D, sh, GRILLE, M, body, objs, 'grille_mesh', 'Grille')
        lamps.grille_mesh(D, sh, INTAKE, M, body, objs, 'intake_mesh', 'Intake')
        if stage == 'full':
            inside = interior.build_interior(root, hp)
            pivots = closures.rig_closures(objs, root)
            for m in (M['paint'], M['cavity']):
                interior.backface_interior(m)
    spec = WheelSpec(**hp['tyre'])
    centres = {k: tuple(v) for k, v in hp['wheel_centres'].items()}
    # (the runtime tiers build the wheels lower: LOD0's budget gives them 17k triangles for the four corners)
    res = dict(lod0=1., quick=1., game0=.45, lod1=.35, lod2=.3)[quality]
    wheels, protos = build_wheelset(root, spec, centres, wheel_mats(spec.finish), res=res)
    paint_mat = M['paint']
    painted = [o for o in objs.values() if o.type == 'MESH' and any(s.material == paint_mat for s in o.material_slots)]
    return dict(root=root, body=body, shell=shell, surface=surf, shell_mesh=sh, wheels=wheels, protos=protos,
                objs=objs, body_objs=painted, all_body=list(objs.values()), pivots=locals().get('pivots', {}),
                lamps=locals().get('lamp_nodes', {}),
                interior=locals().get('inside'))
