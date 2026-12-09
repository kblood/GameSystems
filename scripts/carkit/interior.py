"""What you see when a closure opens: cabin (seats, dash, steering wheel, console), engine bay and boot tub.

M0 level of detail: simple bevelled volumes in the right places and materials, sized from the platform hard points,
so open doors, bonnet and boot never show an empty shell. Node names follow the v3 contract (Interior -> Dash,
Seat_*, Wheel_Steering, Pedals; Engine -> Engine_*; Cargo). The RHD driver sits at -X.
"""
import math
import bmesh
import bpy

from mathutils import Vector
from mathutils.bvhtree import BVHTree

from . import base as K


def mats():
    return dict(
        trim=K.material('Interior_Trim', (.040, .041, .044), .55, 0.),
        soft=K.material('Interior_Soft', (.075, .072, .070), .75, 0.),
        fabric=K.material('Interior_Fabric', (.050, .050, .055), .92, 0.),
        carpet=K.material('Interior_Carpet', (.022, .022, .024), .95, 0.),
        screen=K.material('Interior_Screen', (.004, .004, .005), .05, 0., coat=1., coat_rough=.02),
        metal=K.material('Metal_Satin', (.45, .46, .48), .35, 1.),
        engine=K.material('Engine_Grey', (.10, .10, .105), .45, .6),
        black=K.material('Engine_Black', (.015, .015, .016), .6, 0.),
    )


def kid(o, parent):
    """Parent keeping the world transform (helpers place objects in world coordinates)."""
    if parent is not None:
        K.set_parent_keep(o, parent)
    return o


def box(name, center, size, mat, bevel=0., seg=2, parent=None, rot=None):
    return kid(K.box(name, center, size, mat, bevel=bevel, seg=seg, rot=rot), parent)


def cyl(name, center, r, depth, axis, mat, parent=None):
    return kid(K.cyl(name, center, r, depth, axis, mat), parent)


def open_box(name, center, size, mat, parent, bevel=.02):
    """A box without its top face (a tub you look into)."""
    o = box(name, center, size, mat, bevel=bevel, seg=2, parent=parent)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    top = max(f.calc_center_median().z for f in bm.faces)
    dead = [f for f in bm.faces if f.normal.z > .9 and f.calc_center_median().z > top - 1e-4]
    bmesh.ops.delete(bm, geom=dead, context='FACES')
    bm.to_mesh(o.data)
    bm.free()
    return o


def seat(name, x, y, M, parent, width=.50, front=True, dz=0., zc=None):
    s = K.empty(name, (x, y, 0), parent)
    zc = (.40 if front else .38) + dz if zc is None else zc
    box(name + '_Cushion', (x, y, zc), (width, .52, .12), M['fabric'], bevel=.04, seg=3, parent=s)
    box(name + '_Bolster', (x, y + .02, zc + .07), (width * .62, .40, .03), M['soft'], bevel=.012, parent=s)
    lean = -.26 if front else -.34
    yb = y + (.27 if front else .25)
    hb = .62 if front else .56
    box(name + '_Back', (x, yb, zc + .06 + hb / 2), (width, .12, hb), M['fabric'], bevel=.04, seg=3, parent=s,
          rot=(lean, 0, 0))
    zt = zc + .06 + hb
    box(name + '_Headrest', (x, yb + math.sin(-lean) * hb / 2 + .02, zt + .06), (.26, .10, .16), M['soft'],
          bevel=.035, seg=3, parent=s)
    return s


def build_interior(root, hp):
    """Cabin, engine bay and boot tub under root. hp: platform hard points (wheel centres, driver side, and the
    optional body_drop, parcel_shelf (y_front, y_rear, z), trunk_tub (y0, y1, z0, z1, half width[, sill z,
    sill rear y]), engine_bay (front y, rear y, half width, top z[, floor z]), engine ({'layout': 'front' | 'mid',
    'y': block centre y}), front_tub (y0, y1, z0, z1, half width: a front luggage tub under the bonnet of a car
    whose engine sits behind the cabin), liners (see arch_liners)) and the optional `cabin` dict (any of its keys;
    the defaults are the P1 compact's cabin): dash_y (the dash pad's centre station, its front edge tucked under
    the screen's foot), seat_f (x, y[, cushion centre z, width]: the front seats; the steering wheel, pedals and
    console follow them), seat_r (x, y, width: the rear seats; None for a two-seater, which also drops the parcel
    shelf), z (raises the seats, dash and steering wheel over the floor), width (floor and dash), floor (y0, y1[,
    top z, half width]), sill_x (the door sill tread plates) and bpillar_y (the B pillar's inner trim); and, for a
    cabin the defaults do not fit (a low two-seater): dash_z and dash_w (the pad's centre height and width), wheel
    (the steering wheel rim centre: x on the driver's side, y, z), pedals (the pedal box y), tunnel (y0, y1), sill
    (x, y0, y1, z), pillar (x, y, z0, z1; None: no B pillar trim) and bulkhead (y, z0, z1, half width: a panel behind
    the seats)."""
    M = mats()
    ds = hp.get('driver_side', -1)
    cb = dict(dash_y=-.84, seat_f=(.40, -.10), seat_r=(.33, .76, .62), z=0., width=1.52, floor=(-1.025, .925),
              sill_x=.76, bpillar_y=.165)
    cb.update(hp.get('cabin') or {})
    dy, dz, cw = cb['dash_y'], cb['z'], cb['width']
    sf = tuple(cb['seat_f'])
    sfx, sfy = sf[:2]
    szc = sf[2] if len(sf) > 2 else .40 + dz             # front cushion centre height
    sw = sf[3] if len(sf) > 3 else .50
    fl = tuple(cb['floor'])
    fy0, fy1 = fl[:2]
    fz = fl[2] if len(fl) > 2 else .245
    fw = 2 * fl[3] if len(fl) > 3 else cw
    pz = cb.get('dash_z', .84 + dz)                       # dash pad centre height
    pw = cb.get('dash_w', cw - .02)
    wx, wy, wz = cb.get('wheel') or (sfx, sfy - .45, .85 + dz)   # steering wheel, ahead of the driver's seat
    wx *= ds
    ty = cb.get('tunnel') or (sfy - .775, sfy + .475)
    cab = K.empty('Interior', (0, 0, 0), root)
    box('Interior_Floor', (0, (fy0 + fy1) / 2, fz), (fw, fy1 - fy0, .04), M['carpet'], bevel=.01, parent=cab)
    box('Interior_Tunnel', (0, (ty[0] + ty[1]) / 2, fz + .085), (.22, ty[1] - ty[0], .16), M['carpet'], bevel=.04,
        parent=cab)
    box('Console', (0, sfy - .20, szc + .07), (.20, .62, .14), M['trim'], bevel=.03, seg=3, parent=cab)
    box('Console_Armrest', (0, sfy + .12, szc + .16), (.18, .24, .06), M['soft'], bevel=.025, seg=3, parent=cab)
    # dash: upper pad under the windshield, lower panel, driver binnacle and centre screen
    box('Dash', (0, dy, pz), (pw, .30, .16), M['soft'], bevel=.06, seg=3, parent=cab)
    box('Dash_Lower', (0, dy - .08, pz - .26), (pw - .04, .16, .36), M['trim'], bevel=.04, seg=2, parent=cab)
    box('Dash_Binnacle', (wx, dy + .14, pz + .08), (.32, .05, .11), M['screen'], bevel=.012, parent=cab)
    box('Dash_Screen', (0, dy + .15, pz + .08), (.26, .025, .15), M['screen'], bevel=.01, parent=cab,
        rot=(-.25, 0, 0))
    box('Dash_Vent_C', (0, dy + .15, pz - .02), (.22, .03, .04), M['black'], bevel=.008, parent=cab)
    # steering wheel on the driver's side: rim, hub, column
    bpy.ops.mesh.primitive_torus_add(major_radius=.185, minor_radius=.016, major_segments=48, minor_segments=10,
                                     location=(wx, wy, wz), rotation=(-1.13, 0, 0))
    w = bpy.context.object
    w.name = w.data.name = 'Wheel_Steering'
    for p in w.data.polygons:
        p.use_smooth = True
    w.data.materials.append(M['soft'])
    kid(w, cab)
    box('Wheel_Steering_Hub', (wx, wy - .02, wz - .01), (.13, .05, .10), M['trim'], bevel=.025, seg=3, parent=w,
        rot=(-.44, 0, 0))
    cyl('Wheel_Steering_Column', (wx, wy - .11, wz - .05), .035, .22, 'y', M['trim'], parent=w)
    py = cb.get('pedals', sfy - .85)
    ped = K.empty('Pedals', (wx, py, fz + .055), cab)
    for k, dx in enumerate((-.10, 0., .10)):
        box('Pedal_%d' % k, (wx + dx, py + .03, fz + .065), (.06, .02, .10), M['metal'], bevel=.006, parent=ped,
            rot=(-.4, 0, 0))
    # seats: driver and passenger, the rear pair and the parcel shelf behind them
    seat('Seat_FL', -sfx, sfy, M, cab, width=sw, zc=szc)
    seat('Seat_FR', sfx, sfy, M, cab, width=sw, zc=szc)
    if cb['seat_r']:
        srx, sry, srw = cb['seat_r']
        seat('Seat_RL', -srx, sry, M, cab, width=srw, front=False, dz=dz)
        seat('Seat_RR', srx, sry, M, cab, width=srw, front=False, dz=dz)
        y0, y1, zs = hp.get('parcel_shelf', (1.01, 1.63, 1.03))    # from the rear seat back to the backlight base
        box('Parcel_Shelf', (0, (y0 + y1) / 2, zs), (1.32, y1 - y0, .02), M['carpet'], bevel=.005, parent=cab)
    if cb.get('bulkhead'):
        by, bz0, bz1, bhw = cb['bulkhead']
        box('Interior_Bulkhead', (0, by, (bz0 + bz1) / 2), (2 * bhw, .03, bz1 - bz0), M['trim'], bevel=.01,
            parent=cab)
    # door apertures: dark B pillar inner face and sill tread plates so an open door shows a finished opening
    tx, t0, t1, tz = cb.get('sill') or (cb['sill_x'], fy0 + .225, fy1 - .025, .27)
    pil = cb.get('pillar', (cb['sill_x'] - .02, cb['bpillar_y'], .35, 1.13))
    for sd in (-1, 1):
        lab = 'L' if sd < 0 else 'R'
        box('Sill_Tread_' + lab, (sd * tx, (t0 + t1) / 2, tz), (.12, t1 - t0, .05), M['trim'], bevel=.01, parent=cab)
        if pil:
            px, pyy, pz0, pz1 = pil
            box('BPillar_Trim_' + lab, (sd * px, pyy, (pz0 + pz1) / 2), (.06, .10, pz1 - pz0), M['trim'],
                bevel=.02, parent=cab)
    eng = engine_bay(root, hp, M)
    front = None
    if hp.get('front_tub'):
        # a front luggage tub under the bonnet (the engine sits behind the cabin)
        fy0_, fy1_, fz0, fz1, fhw_ = hp['front_tub']
        front = open_box('Frunk_Tub', (0, (fy0_ + fy1_) / 2, (fz0 + fz1) / 2), (2 * fhw_, fy1_ - fy0_, fz1 - fz0),
                         M['carpet'], root)
    # boot tub and the cargo anchor
    # (front y, rear y, floor z, top z, half width): inside the boot lid and the tail face
    # optional (sill z, sill rear y): a load sill. The back wall stops at the sill (just under the opening's lower
    # edge) and a scuff plate runs from it towards the tail face, so a boot lid that runs down the tail face opens
    # onto a carpeted floor, not onto a tall wall (a black slab filling the opening)
    tt = hp.get('trunk_tub', (1.76, 2.22, .55, 1.01, .63))
    ty0, ty1, tz0, tz1, thw = tt[:5]
    if len(tt) > 5:
        zs, ys = tt[5], tt[6]
        th = .015
        yc, zc = (ty0 + ty1) / 2, (tz0 + tz1) / 2
        parts = [box('Trunk_Tub', (0, yc, tz0 + th / 2), (2 * thw, ty1 - ty0, th), M['carpet'], bevel=.004, parent=root),
                 box('Trunk_Tub_Front', (0, ty0 + th / 2, zc), (2 * thw, th, tz1 - tz0), M['carpet'], bevel=.004,
                     parent=root),
                 box('Trunk_Tub_Back', (0, ty1 - th / 2, (tz0 + zs) / 2), (2 * thw, th, zs - tz0), M['carpet'],
                     bevel=.004, parent=root),
                 box('Trunk_Tub_Sill', (0, (ty1 + ys) / 2, zs - th / 2), (2 * thw - .06, ys - ty1, th), M['trim'],
                     bevel=.004, parent=root)]
        for sd in (-1, 1):
            parts.append(box('Trunk_Tub_Side', (sd * (thw - th / 2), yc, zc), (th, ty1 - ty0, tz1 - tz0), M['carpet'],
                             bevel=.004, parent=root))
        tub = K.join(parts, 'Trunk_Tub')
    else:
        tub = open_box('Trunk_Tub', (0, (ty0 + ty1) / 2, (tz0 + tz1) / 2), (2 * thw, ty1 - ty0, tz1 - tz0), M['carpet'],
                       root)
    cargo = K.empty('Cargo', (0, (ty0 + ty1) / 2, tz0 + .07), root)
    liners = arch_liners(root, hp, M)
    # everything above is placed at design ride height; a body lowered against the wheels takes its insides along
    for o in (cab, eng, tub, cargo, front, liners):
        if o is not None:
            o.location.z -= hp.get('body_drop', 0.)
    return dict(interior=cab, engine=eng, tub=tub, cargo=cargo, front_tub=front, liners=liners)


def arch_liners(root, hp, M):
    """Wheel-arch liners, opted into with hp['liners']. The arch is only a hole in the body skin: through it, and
    into the bay under an open lid, the wheel showed its inner face and the wing its inside (and a runtime that
    culls back faces looks through the wing). Each wheel gets a dark shell concentric with the arch opening, from
    just inside the tyre's outer face to a wall on its inboard side; on a steered wheel the wall follows the
    tyre's sweep at full lock (far inboard at the ends of the arch, where the tyre swings in, close over the top).
    Where the body comes closer than the arch (a lid flange, the sill or bumper under the shell's ends) each
    station of the arc sits just under it, level across its width, eased with its neighbours (never above any of
    them), so no point of the shell meets the body. Stations at the ends that would have to cross over the tyre
    are left off: the shell ends there, under the body that closed in. The wall still closes the whole arch (its
    top under the body where the shell is left off), so the wheel's inner face never shows in the bay.
    hp['liners']: True or {'steer': the front wheels' lock in radians (.50), 'drop': how far below the arch centre
    the shell's ends reach (.06), 'inset': the shell's outer edge inside the tyre's outer face (.025), 'gap': its
    radius over the arch's (.004)}."""
    spec = hp.get('liners')
    if not spec:
        return None
    spec = spec if isinstance(spec, dict) else {}
    ty = hp['tyre']
    rt = ty['rim_in'] * .0254 / 2 + ty['tyre_w'] * ty['aspect']
    hw = ty['tyre_w'] / 2
    ra = hp['arch']['r']
    R = ra + spec.get('gap', .004)
    zc = hp['arch']['zc']
    t = .006
    margin = .007
    floor = rt + .012
    a = math.asin(min(.9, spec.get('drop', .06) / R))
    n, m = 24, 1                                # stations round the arc; the shell is level across its width
    phis = [math.pi + a - (math.pi + 2 * a) * i / n for i in range(n + 1)]   # the front end, over the top, the rear
    mat = bpy.data.materials.get('Cavity_Black') or M['black']
    bvh = _shell_bvh(root)
    grp = K.empty('ArchLiners', (0, 0, 0), root)
    for label, (x, y, _) in sorted(hp['wheel_centres'].items()):
        sd = 1 if x > 0 else -1
        st = spec.get('steer', .50) if label[0] == 'F' else 0.
        C = Vector((x, y, zc))
        x_out = abs(x) + hw - spec.get('inset', .025)
        # the tyre's inboard face at lock: its half width, and its radius at this height turned through the lock
        x_in = [abs(x) - (hw * math.cos(st) + rt * abs(math.cos(ph)) * math.sin(st)) - (.012 if st else .02)
                for ph in phis]

        def at(xa, r, i):
            return Vector((sd * xa, y + r * math.cos(phis[i]), zc + r * math.sin(phis[i])))

        def edge(i, r):
            # the outer edge: inside the body side, from the arch's own edge out to the shell's back
            v = x_out
            for rr in (ra + .001, r, r + t):
                hit = bvh.ray_cast(at(x_in[i], rr, i), Vector((sd, 0, 0)), 1.)
                if hit[0] is not None:
                    v = min(v, abs(hit[0].x) - margin)
            return max(v, x_in[i] + .02)

        def clear(i, r):
            # nothing of the body between the wheel centre and any point of the station (both faces, the wall's)
            xe = edge(i, r)
            q = max(2, int((xe - x_in[i]) / .006))
            for k in range(-1, q + 1):
                xa = x_in[i] - t if k < 0 else x_in[i] + (xe - x_in[i]) * k / q
                for rr in (r, r + t):
                    d = at(xa, rr, i) - C
                    if bvh.ray_cast(C, d.normalized(), d.length + margin)[0] is not None:
                        return False
            return True

        lim = []
        for i in range(n + 1):
            r = R
            while r >= floor and not clear(i, r):
                r -= .002
            lim.append(r)
        # the run of stations over the top that keep the tyre's clearance
        top = min(range(n + 1), key=lambda i: abs(phis[i] - math.pi / 2))
        if lim[top] < floor:
            print('arch liner %s: no room over the tyre, left off' % label)
            continue
        i0, i1 = top, top
        while i0 > 0 and lim[i0 - 1] >= floor:
            i0 -= 1
        while i1 < n and lim[i1 + 1] >= floor:
            i1 += 1
        idx = list(range(i0, i1 + 1))
        Rs = {i: min(lim[j] for j in range(max(i0, i - 1), min(i1, i + 1) + 1)) for i in idx}
        for i in idx:
            while Rs[i] > floor and not clear(i, Rs[i]):
                Rs[i] -= .002
        xo = {i: edge(i, Rs[i]) for i in idx}

        def P(k, s, i):
            # column k of m (m: the outer edge), s 0 the shell's inner face, 1 its back
            r = Rs[i] + s * t
            xa = xo[i] if k == m else x_in[i] + (xo[i] - x_in[i]) * k / m
            return tuple(at(xa, r, i))

        # the inboard wall: a full D under the whole arc (the shell's back over the run, elsewhere its own top just
        # under the body), down to the level of the arc's ends, so the wheel's inner face never shows in the bay
        def wall_clear(i, r):
            for xa in (x_in[i] - t, x_in[i]):
                d = at(xa, r, i) - C
                if bvh.ray_cast(C, d.normalized(), d.length + margin)[0] is not None:
                    return False
            return True

        wl = []
        for i in range(n + 1):
            r = Rs[i] + t if i in Rs else R + t
            while i not in Rs and r > .10 and not wall_clear(i, r):
                r -= .002
            wl.append(r)
        Wr = [wl[i] if i in Rs else min(wl[max(0, i - 1):i + 2]) for i in range(n + 1)]
        zb = zc - spec.get('drop', .06)

        def W(i, wall=False, foot=False):
            p = at(x_in[i] - (t if wall else 0.), Wr[i], i)
            return (p.x, p.y, min(zb, p.z) if foot else p.z)

        V, F, smooth = [], [], []

        def face(pts, want, sm=False):
            # each surface keeps its own vertices (clean flat/smooth shading); wound to face `want`; a corner that
            # meets its neighbour (where the wall's foot meets the arc) is dropped, leaving a triangle
            pts = [p for q, p in enumerate(pts) if max(abs(p[c] - pts[q - 1][c]) for c in range(3)) > 1e-7]
            if len(pts) < 3:
                return
            e1 = [pts[1][q] - pts[0][q] for q in range(3)]
            e2 = [pts[-1][q] - pts[0][q] for q in range(3)]
            nrm = (e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0])
            if sum(nrm[q] * want[q] for q in range(3)) < 0:
                pts = pts[::-1]
            F.append([len(V) + q for q in range(len(pts))])
            V.extend(pts)
            smooth.append(sm)

        for i, j in zip(idx, idx[1:]):
            pm = (phis[i] + phis[j]) / 2
            rad = (0, math.cos(pm), math.sin(pm))
            for k in range(m):
                face([P(k, 0, i), P(k + 1, 0, i), P(k + 1, 0, j), P(k, 0, j)], [-c for c in rad], True)
                face([P(k, 1, i), P(k + 1, 1, i), P(k + 1, 1, j), P(k, 1, j)], rad, True)
            face([P(m, 0, i), P(m, 1, i), P(m, 1, j), P(m, 0, j)], (sd, 0, 0))
        for i, out in ((i0, 1), (i1, -1)):
            tan = (0, -math.sin(phis[i]) * out, math.cos(phis[i]) * out)
            for k in range(m):
                face([P(k, 0, i), P(k + 1, 0, i), P(k + 1, 1, i), P(k, 1, i)], tan)
        for i in range(n):
            j = i + 1
            pm = (phis[i] + phis[j]) / 2
            face([W(i, True), W(i), W(j), W(j, True)], (0, math.cos(pm), math.sin(pm)))
            face([W(i), W(j), W(j, foot=True), W(i, foot=True)], (sd, 0, 0))
            face([W(i, True), W(j, True), W(j, True, True), W(i, True, True)], (-sd, 0, 0))
            face([W(i, True, True), W(i, foot=True), W(j, foot=True), W(j, True, True)], (0, 0, -1))
        for i, out in ((0, 1), (n, -1)):
            face([W(i, True), W(i), W(i, foot=True), W(i, True, True)], (0, -out, 0))
        o = K.mesh_obj('ArchLiner_' + label, V, F, mat, smooth=False)
        for p, sm in zip(o.data.polygons, smooth):
            p.use_smooth = sm
        kid(o, grp)
    return grp


def _shell_bvh(root):
    """A BVH of every visible mesh under root (the body, its closures and what is built inside it so far)."""
    dg = bpy.context.evaluated_depsgraph_get()
    V, T = [], []
    todo = list(root.children)
    while todo:
        o = todo.pop()
        todo += list(o.children)
        if o.type != 'MESH' or o.hide_render or o.name.startswith('ArchLiner'):
            continue
        oe = o.evaluated_get(dg)
        me = oe.to_mesh()
        me.calc_loop_triangles()
        mw = o.matrix_world
        off = len(V)
        V += [mw @ v.co for v in me.vertices]
        T += [tuple(off + i for i in tr.vertices) for tr in me.loop_triangles]
        oe.to_mesh_clear()
    return BVHTree.FromPolygons(V, T)


def engine_bay(root, hp, M):
    """The engine and its bay. 'front': under the bonnet, radiator at the bay's front. 'mid': behind the cabin
    under the engine cover, a V engine (two cam covers either side of the intake plenum) with the gearbox behind it
    and the suspension turrets over the rear axle."""
    # the bay box (front y, rear y, half width, top z[, floor z]) must stay under its lid and inside the body
    bay = hp.get('engine_bay', (-2.13, -1.01, .62, .79))
    by0, by1, bhw, bzt = bay[:4]
    bz0 = bay[4] if len(bay) > 4 else .31
    spec = hp.get('engine', {})
    ey = spec.get('y', (by0 + by1) / 2 + .025)          # (a front engine sits mid-bay)
    eng = K.empty('Engine', (0, ey, .55), root)
    open_box('EngineBay_Tub', (0, (by0 + by1) / 2, (bzt + bz0) / 2), (2 * bhw, by1 - by0, bzt - bz0), M['black'], eng)
    if spec.get('layout', 'front') == 'mid':
        ln = spec.get('len', .60)
        box('Engine_Block', (0, ey, bz0 + .17), (.56, ln, .30), M['engine'], bevel=.04, seg=2, parent=eng)
        for sd in (-1, 1):
            lab = 'L' if sd < 0 else 'R'
            box('Engine_CamCover_' + lab, (sd * .17, ey, bz0 + .37), (.16, ln - .04, .07), M['black'], bevel=.025,
                seg=3, parent=eng, rot=(0, sd * .60, 0))
            cyl('Engine_StrutTop_' + lab, (sd * (bhw - .09), hp['wheel_centres']['RL'][1], bzt - .05), .07, .03,
                'z', M['metal'], parent=eng)
        box('Engine_Intake', (0, ey, bz0 + .45), (.20, ln - .10, .08), M['metal'], bevel=.03, seg=3, parent=eng)
        y0 = ey + ln / 2
        box('Engine_Gearbox', (0, (y0 + by1 - .02) / 2, bz0 + .15), (.40, by1 - .02 - y0, .24), M['engine'],
            bevel=.04, parent=eng)
    else:
        box('Engine_Block', (0, ey, .58), (.66, .52, .30), M['engine'], bevel=.04, seg=2, parent=eng)
        box('Engine_Cover', (0, ey, .755), (.60, .46, .06), M['black'], bevel=.03, seg=3, parent=eng)
        box('Engine_Radiator', (0, by0 + .07, .56), (2 * bhw - .14, .05, .34), M['black'], bevel=.01, parent=eng)
        box('Engine_Battery', (.48, ey - .23, .66), (.24, .30, .18), M['black'], bevel=.015, parent=eng)
        box('Engine_Intake', (-.48, ey - .25, .68), (.26, .30, .16), M['trim'], bevel=.03, parent=eng)
        # the strut tops over the front axle
        ys = hp['wheel_centres']['FL'][1] if 'wheel_centres' in hp else -1.36
        for sd in (-1, 1):
            cyl('Engine_StrutTop_%s' % ('L' if sd < 0 else 'R'), (sd * .55, ys, .74), .07, .03, 'z', M['metal'],
                parent=eng)
    return eng


def backface_interior(mat, inner=(.05, .05, .055)):
    """Shade the inside of a shell (roof lining, pillar insides) dark when seen through an opening (render only)."""
    nt = mat.node_tree
    out = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
    src = out.inputs['Surface'].links[0].from_socket
    geo = nt.nodes.new('ShaderNodeNewGeometry')
    dif = nt.nodes.new('ShaderNodeBsdfPrincipled')
    dif.inputs['Base Color'].default_value = (*inner, 1)
    dif.inputs['Roughness'].default_value = .85
    mix = nt.nodes.new('ShaderNodeMixShader')
    nt.links.new(geo.outputs['Backfacing'], mix.inputs['Fac'])
    nt.links.new(src, mix.inputs[1])
    nt.links.new(dif.outputs['BSDF'], mix.inputs[2])
    nt.links.new(mix.outputs['Shader'], out.inputs['Surface'])
    return mat
