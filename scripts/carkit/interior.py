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


def seat(name, x, y, M, parent, width=.50, front=True):
    s = K.empty(name, (x, y, 0), parent)
    zc = .40 if front else .38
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
    optional body_drop, parcel_shelf (y_front, y_rear, z) and trunk_tub (y0, y1, z0, z1, half width[, sill z,
    sill rear y]))."""
    M = mats()
    ds = hp.get('driver_side', -1)
    cab = K.empty('Interior', (0, 0, 0), root)
    box('Interior_Floor', (0, -.05, .245), (1.52, 1.95, .04), M['carpet'], bevel=.01, parent=cab)
    box('Interior_Tunnel', (0, -.25, .33), (.22, 1.25, .16), M['carpet'], bevel=.04, parent=cab)
    box('Console', (0, -.30, .47), (.20, .62, .14), M['trim'], bevel=.03, seg=3, parent=cab)
    box('Console_Armrest', (0, .02, .56), (.18, .24, .06), M['soft'], bevel=.025, seg=3, parent=cab)
    # dash: upper pad under the windshield, lower panel, driver binnacle and centre screen
    box('Dash', (0, -.84, .84), (1.50, .30, .16), M['soft'], bevel=.06, seg=3, parent=cab)
    box('Dash_Lower', (0, -.92, .58), (1.46, .16, .36), M['trim'], bevel=.04, seg=2, parent=cab)
    box('Dash_Binnacle', (ds * .40, -.70, .92), (.32, .05, .11), M['screen'], bevel=.012, parent=cab)
    box('Dash_Screen', (0, -.69, .92), (.26, .025, .15), M['screen'], bevel=.01, parent=cab, rot=(-.25, 0, 0))
    box('Dash_Vent_C', (0, -.69, .82), (.22, .03, .04), M['black'], bevel=.008, parent=cab)
    # steering wheel on the driver's side: rim, hub, column
    bpy.ops.mesh.primitive_torus_add(major_radius=.185, minor_radius=.016, major_segments=48, minor_segments=10,
                                     location=(ds * .40, -.55, .85), rotation=(-1.13, 0, 0))
    w = bpy.context.object
    w.name = w.data.name = 'Wheel_Steering'
    for p in w.data.polygons:
        p.use_smooth = True
    w.data.materials.append(M['soft'])
    kid(w, cab)
    box('Wheel_Steering_Hub', (ds * .40, -.57, .84), (.13, .05, .10), M['trim'], bevel=.025, seg=3, parent=w,
          rot=(-.44, 0, 0))
    cyl('Wheel_Steering_Column', (ds * .40, -.66, .80), .035, .22, 'y', M['trim'], parent=w)
    ped = K.empty('Pedals', (ds * .40, -.95, .30), cab)
    for k, dx in enumerate((-.10, 0., .10)):
        box('Pedal_%d' % k, (ds * .40 + dx, -.92, .31), (.06, .02, .10), M['metal'], bevel=.006, parent=ped,
              rot=(-.4, 0, 0))
    # seats: driver and passenger, rear pair; rear parcel shelf
    seat('Seat_FL', -.40, -.10, M, cab)
    seat('Seat_FR', .40, -.10, M, cab)
    seat('Seat_RL', -.33, .76, M, cab, width=.62, front=False)
    seat('Seat_RR', .33, .76, M, cab, width=.62, front=False)
    y0, y1, zs = hp.get('parcel_shelf', (1.01, 1.63, 1.03))    # from the rear seat back to the backlight base
    box('Parcel_Shelf', (0, (y0 + y1) / 2, zs), (1.32, y1 - y0, .02), M['carpet'], bevel=.005, parent=cab)
    # door apertures: dark B pillar inner face and sill tread plates so an open door shows a finished opening
    for sd in (-1, 1):
        box('Sill_Tread_%s' % ('L' if sd < 0 else 'R'), (sd * .76, .05, .27), (.12, 1.70, .05), M['trim'],
              bevel=.01, parent=cab)
        box('BPillar_Trim_%s' % ('L' if sd < 0 else 'R'), (sd * .74, .165, .74), (.06, .10, .78), M['trim'],
              bevel=.02, parent=cab)
    # engine bay (under the bonnet)
    # the bay box (front y, rear y, half width, top z) must stay under the bonnet and inside the front corners
    by0, by1, bhw, bzt = hp.get('engine_bay', (-2.13, -1.01, .62, .79))
    eng = K.empty('Engine', (0, -1.55, .55), root)
    open_box('EngineBay_Tub', (0, (by0 + by1) / 2, (bzt + .31) / 2), (2 * bhw, by1 - by0, bzt - .31), M['black'], eng)
    box('Engine_Block', (0, -1.55, .58), (.66, .52, .30), M['engine'], bevel=.04, seg=2, parent=eng)
    box('Engine_Cover', (0, -1.55, .755), (.60, .46, .06), M['black'], bevel=.03, seg=3, parent=eng)
    box('Engine_Radiator', (0, by0 + .07, .56), (2 * bhw - .14, .05, .34), M['black'], bevel=.01, parent=eng)
    box('Engine_Battery', (.48, -1.78, .66), (.24, .30, .18), M['black'], bevel=.015, parent=eng)
    box('Engine_Intake', (-.48, -1.80, .68), (.26, .30, .16), M['trim'], bevel=.03, parent=eng)
    for sd in (-1, 1):
        cyl('Engine_StrutTop_%s' % ('L' if sd < 0 else 'R'), (sd * .55, -1.36, .74), .07, .03, 'z', M['metal'],
              parent=eng)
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
    for o in (cab, eng, tub, cargo):
        o.location.z -= hp.get('body_drop', 0.)
    return dict(interior=cab, engine=eng, tub=tub, cargo=cargo)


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
