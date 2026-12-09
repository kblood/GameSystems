"""Closures on hinge pivots: doors, bonnet, boot lid and fuel flap open like a real car's (car-maker principle).

Pivots are outputs computed from the cut panels, never typed in:
  door      vertical axis just inside the panel's front edge
  bonnet    cross-car axis under its rear edge (at the cowl)
  boot lid  cross-car axis under its front edge (at the backlight)
  fuel flap vertical axis at its front edge
Each pivot is an empty named for the v2 node contract (Door_FL, Door_FR, Door_RL, Door_RR, Hood, Trunk, FuelFlap) and
carries the v2 keys as custom properties (vehicle_part, hinge_axis_blender, open_angle_rad) plus a two-key action
'Open_<node>' (frame 1 closed, frame 31 open), like the shipped generator. Side labels follow the contract: L is -X
(the RHD driver's side, door_fl), R is +X.
"""
import numpy as np
import bpy

from . import base as K

SIDES = (('L', -1), ('R', 1))
OPEN_FRAME = 31


def world_verts(o):
    bpy.context.view_layer.update()
    M = o.matrix_world
    return np.array([(M @ v.co)[:] for v in o.data.vertices])


def make_pivot(name, loc, axis, angle, key, parent, members):
    """Pivot empty at loc that rotates about the Blender axis 'X' or 'Z'; members keep their world placement."""
    p = K.empty(name, tuple(float(v) for v in loc), parent)
    p.empty_display_size = .12
    p['vehicle_part'] = key
    p['hinge_axis_blender'] = axis
    p['open_angle_rad'] = float(angle)
    p['closed_fraction'] = 0.0
    for m in members:
        if m is not None:
            K.set_parent_keep(m, p)
    comp = 2 if axis == 'Z' else 0
    p.rotation_mode = 'XYZ'
    p.rotation_euler[comp] = 0.
    p.keyframe_insert(data_path='rotation_euler', index=comp, frame=1)
    p.rotation_euler[comp] = angle
    p.keyframe_insert(data_path='rotation_euler', index=comp, frame=OPEN_FRAME)
    p.animation_data.action.name = 'Open_' + name
    p.rotation_euler[comp] = 0.
    return p


def rig_closures(objs, parent, door_angle=1.18, hood_angle=1.0, trunk_angle=1.15, flap_angle=1.4):
    """Build the pivots from the cut panels in objs (name -> object). Returns {node name: pivot}."""
    pivots = {}
    get = objs.get
    for lab, sd in SIDES:
        for fr in ('F', 'R'):
            tag = fr + lab
            skin = get('Door_%s_Skin' % tag)
            if skin is None:
                continue
            V = world_verts(skin)
            y0 = V[:, 1].min()
            band = V[V[:, 1] < y0 + .05]
            x = sd * (np.abs(band[:, 0]).mean() - .028)
            z = .5 * (V[:, 2].min() + V[:, 2].max())
            members = [get(n) for n in ('Door_%s_Skin' % tag, 'Door_%s_Inner' % tag, 'Door_%s_Handle' % tag,
                                        'Glass_Door_%s' % tag)]
            if fr == 'F':
                members += [o for n, o in objs.items() if n.startswith('Mirror_%s_' % lab)]
            # -X doors open with +angle about +Z (the rear edge swings outboard), +X doors with -angle
            pivots['Door_' + tag] = make_pivot('Door_' + tag, (x, y0 + .03, z), 'Z', -sd * door_angle,
                                               'door_' + tag.lower(), parent, members)
    hood = get('Hood_Skin')
    if hood is not None:
        V = world_verts(hood)
        y1 = V[:, 1].max()
        band = V[V[:, 1] > y1 - .04]
        pivots['Hood'] = make_pivot('Hood', (0., y1 - .02, band[:, 2].mean() - .015), 'X', -hood_angle, 'hood',
                                    parent, [hood, get('Hood_Inner')])
    trunk = get('Trunk_Skin')
    if trunk is not None:
        V = world_verts(trunk)
        y0 = V[:, 1].min()
        band = V[V[:, 1] < y0 + .04]
        # the rear plate rides on the lid only when it is mounted on it (a boot lid running down the tail face); one
        # on the bumper under a deck lid stays put
        z_lid = V[:, 2].min()
        on_lid = lambda o: o.type == 'MESH' and world_verts(o)[:, 2].mean() > z_lid  # noqa: E731
        members = [trunk, get('Trunk_Inner')] + [o for n, o in objs.items() if n.startswith('Lamp_TailLid_')
                                                 or (n.startswith('Plate_R') and on_lid(o))]
        pivots['Trunk'] = make_pivot('Trunk', (0., y0 + .02, band[:, 2].mean() - .015), 'X', trunk_angle, 'trunk',
                                     parent, members)
    flap = get('FuelFlap_Skin')
    if flap is not None:
        V = world_verts(flap)
        sd = 1 if V[:, 0].mean() > 0 else -1
        y0 = V[:, 1].min()
        band = V[V[:, 1] < y0 + .02]
        x = sd * (np.abs(band[:, 0]).mean() - .004)
        z = .5 * (V[:, 2].min() + V[:, 2].max())
        pivots['FuelFlap'] = make_pivot('FuelFlap', (x, y0 + .004, z), 'Z', -sd * flap_angle, 'fuel_flap', parent,
                                        [flap])
    return pivots


def set_open(is_open=True):
    """Pose every closure through its Open_ action (frame 1 closed, OPEN_FRAME open)."""
    bpy.context.scene.frame_set(OPEN_FRAME if is_open else 1)
