"""What you see when a closure opens: cabin (seats, dash, steering wheel, console), engine bay and boot tub.

M0 level of detail: simple bevelled volumes in the right places and materials, sized from the platform hard points,
so open doors, bonnet and boot never show an empty shell. Node names follow the v3 contract (Interior -> Dash,
Seat_*, Wheel_Steering, Pedals; Engine -> Engine_*; Cargo). The RHD driver sits at -X.
"""
import math
import bmesh
import bpy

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


def seat(name, x, y, M, parent, width=.50, front=True, zc=None):
    s = K.empty(name, (x, y, 0), parent)
    zc = (.40 if front else .38) if zc is None else zc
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


# the cabin's stations when the design gives none (hp['cabin']): the P1 sedan's four-seat cabin
CABIN = {
    'seat': (.40, -.10, .40, .50),          # front seats: x, cushion centre y, cushion centre z, width
    'rear': (.33, .76, .62),                # rear seats: x, y, width (None: a two-seater)
    'dash': (-.84, .84, 1.50),              # dash top pad: centre y, centre z, width
    'wheel': (.40, -.55, .85),              # steering wheel rim centre: x (driver's side), y, z
    'pedals': -.95,                         # pedal box y
    'floor': (-1.025, .925, .245, .76),     # floor: front y, rear y, centre z, half width
    'tunnel': None,                         # (front y, rear y); None: from the floor's front to 55 cm short of its back
    'sill': (.76, -.80, .90, .27),          # door sill treads: x, front y, rear y, z
    'pillar': (.74, .165, .35, 1.13),       # B pillar inner trim: x, y, bottom z, top z (None: none)
    'bulkhead': None,                       # panel behind the seats: y, bottom z, top z, half width
}


def build_interior(root, hp):
    """Cabin, engine bay and boot tub under root. hp: platform hard points (wheel centres, driver side, and the
    optional body_drop, parcel_shelf (y_front, y_rear, z), trunk_tub (y0, y1, z0, z1, half width[, sill z,
    sill rear y]), engine_bay (front y, rear y, half width, top z[, floor z]), engine ({'layout': 'front' | 'mid',
    'y': block centre y}), front_tub (y0, y1, z0, z1, half width: a front luggage tub under the bonnet of a car
    whose engine sits behind the cabin) and cabin (keys of CABIN))."""
    M = mats()
    ds = hp.get('driver_side', -1)
    C = dict(CABIN, **hp.get('cabin', {}))
    sx, sy, szc, sw = C['seat']
    dy, dz, dw = C['dash']
    wx, wy, wz = C['wheel']
    fy0, fy1, fz, fhw = C['floor']
    ty = C['tunnel'] or (fy0 + .15, fy1 - .55)
    cab = K.empty('Interior', (0, 0, 0), root)
    box('Interior_Floor', (0, (fy0 + fy1) / 2, fz), (2 * fhw, fy1 - fy0, .04), M['carpet'], bevel=.01, parent=cab)
    box('Interior_Tunnel', (0, (ty[0] + ty[1]) / 2, fz + .085), (.22, ty[1] - ty[0], .16), M['carpet'], bevel=.04,
        parent=cab)
    box('Console', (0, sy - .20, szc + .07), (.20, .62, .14), M['trim'], bevel=.03, seg=3, parent=cab)
    box('Console_Armrest', (0, sy + .12, szc + .16), (.18, .24, .06), M['soft'], bevel=.025, seg=3, parent=cab)
    # dash: upper pad under the windshield, lower panel, driver binnacle and centre screen
    box('Dash', (0, dy, dz), (dw, .30, .16), M['soft'], bevel=.06, seg=3, parent=cab)
    box('Dash_Lower', (0, dy - .08, dz - .26), (dw - .04, .16, .36), M['trim'], bevel=.04, seg=2, parent=cab)
    box('Dash_Binnacle', (ds * wx, dy + .14, dz + .08), (.32, .05, .11), M['screen'], bevel=.012, parent=cab)
    box('Dash_Screen', (0, dy + .15, dz + .08), (.26, .025, .15), M['screen'], bevel=.01, parent=cab,
        rot=(-.25, 0, 0))
    box('Dash_Vent_C', (0, dy + .15, dz - .02), (.22, .03, .04), M['black'], bevel=.008, parent=cab)
    # steering wheel on the driver's side: rim, hub, column
    bpy.ops.mesh.primitive_torus_add(major_radius=.185, minor_radius=.016, major_segments=48, minor_segments=10,
                                     location=(ds * wx, wy, wz), rotation=(-1.13, 0, 0))
    w = bpy.context.object
    w.name = w.data.name = 'Wheel_Steering'
    for p in w.data.polygons:
        p.use_smooth = True
    w.data.materials.append(M['soft'])
    kid(w, cab)
    box('Wheel_Steering_Hub', (ds * wx, wy - .02, wz - .01), (.13, .05, .10), M['trim'], bevel=.025, seg=3,
        parent=w, rot=(-.44, 0, 0))
    cyl('Wheel_Steering_Column', (ds * wx, wy - .11, wz - .05), .035, .22, 'y', M['trim'], parent=w)
    py = C['pedals']
    ped = K.empty('Pedals', (ds * wx, py, fz + .055), cab)
    for k, dx in enumerate((-.10, 0., .10)):
        box('Pedal_%d' % k, (ds * wx + dx, py + .03, fz + .065), (.06, .02, .10), M['metal'], bevel=.006,
            parent=ped, rot=(-.4, 0, 0))
    # seats: driver and passenger, the rear pair and the parcel shelf behind them
    seat('Seat_FL', -sx, sy, M, cab, width=sw, zc=szc)
    seat('Seat_FR', sx, sy, M, cab, width=sw, zc=szc)
    if C['rear']:
        rx, ry, rw = C['rear']
        seat('Seat_RL', -rx, ry, M, cab, width=rw, front=False)
        seat('Seat_RR', rx, ry, M, cab, width=rw, front=False)
        y0, y1, zs = hp.get('parcel_shelf', (1.01, 1.63, 1.03))    # from the rear seat back to the backlight base
        box('Parcel_Shelf', (0, (y0 + y1) / 2, zs), (1.32, y1 - y0, .02), M['carpet'], bevel=.005, parent=cab)
    if C['bulkhead']:
        by, bz0, bz1, bhw = C['bulkhead']
        box('Interior_Bulkhead', (0, by, (bz0 + bz1) / 2), (2 * bhw, .03, bz1 - bz0), M['trim'], bevel=.01,
            parent=cab)
    # door apertures: dark B pillar inner face and sill tread plates so an open door shows a finished opening
    for sd in (-1, 1):
        lab = 'L' if sd < 0 else 'R'
        tx, t0, t1, tz = C['sill']
        box('Sill_Tread_' + lab, (sd * tx, (t0 + t1) / 2, tz), (.12, t1 - t0, .05), M['trim'], bevel=.01, parent=cab)
        if C['pillar']:
            px, pyy, pz0, pz1 = C['pillar']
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
    # everything above is placed at design ride height; a body lowered against the wheels takes its insides along
    for o in (cab, eng, tub, cargo, front):
        if o is not None:
            o.location.z -= hp.get('body_drop', 0.)
    return dict(interior=cab, engine=eng, tub=tub, cargo=cargo, front_tub=front)


def engine_bay(root, hp, M):
    """The engine and its bay. 'front': under the bonnet, radiator at the bay's front. 'mid': behind the cabin
    under the engine cover, a V engine (two cam covers either side of the intake plenum) with the gearbox behind it
    and the suspension turrets over the rear axle."""
    # the bay box (front y, rear y, half width, top z[, floor z]) must stay under its lid and inside the body
    bay = hp.get('engine_bay', (-2.13, -1.01, .62, .79))
    by0, by1, bhw, bzt = bay[:4]
    bz0 = bay[4] if len(bay) > 4 else .31
    spec = hp.get('engine', {})
    ey = spec.get('y', -1.55)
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
        for sd in (-1, 1):
            cyl('Engine_StrutTop_%s' % ('L' if sd < 0 else 'R'), (sd * .55, ey + .19, .74), .07, .03, 'z', M['metal'],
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
