"""Fixed camera views and analysis materials (clay, zebra, curvature) for the render sheet.

Every surface change gets the same views so renders compare one to one (VEHICLE_SYSTEM_DIRECTION §10). Car frame:
Blender +Z up, -Y forward, the car's right (driver, RHD) side is -X.
"""
import math
import bpy
from mathutils import Vector

from . import base as K

# name: (location, target, lens, ortho_scale or None)
VIEWS = {
    'front34': ((-4.70, -5.60, 1.45), (0, -.25, .62), 50, None),
    'rear34': ((4.60, 5.70, 1.70), (0, .30, .66), 50, None),
    'side': ((-12.0, 0.0, .72), (0, 0, .72), 0, 5.30),
    'sideL': ((12.0, 0.0, .72), (0, 0, .72), 0, 5.30),
    'front': ((0, -12.0, .70), (0, 0, .70), 0, 2.70),
    'rear': ((0, 12.0, .74), (0, 0, .74), 0, 2.70),
    'top': ((0, 0, 12.0), (0, 0, 0), 0, 5.30),
    'chase': ((1.10, 7.40, 2.25), (0, -.40, .80), 35, None),
    'low34': ((-3.40, -4.20, .55), (0, -.40, .66), 32, None),
    'hi34': ((-3.80, -4.60, 3.60), (0, -.10, .40), 45, None),
    'nose': ((-1.20, -4.20, .95), (-.35, -2.10, .70), 60, None),
    'tail': ((1.30, 4.30, 1.15), (.35, 2.15, .85), 60, None),
    'headlamp': ((-1.10, -3.10, .86), (-.60, -2.22, .675), 50, None),
    'taillamp': ((1.30, 3.15, 1.06), (.66, 2.24, .87), 50, None),
    'apillar': ((-1.60, -2.20, 1.35), (-.78, -.86, .99), 50, None),
    'cpillar': ((1.60, 2.90, 1.50), (.70, 1.62, 1.10), 50, None),
    'rocker': ((-2.60, -.40, .45), (-.85, -.20, .28), 40, None),
    'open34': ((-4.30, -4.70, 2.50), (0, -.30, .70), 40, None),
    'openrear': ((-3.20, 5.60, 2.60), (0, 1.0, .80), 40, None),
    'interior': ((-1.90, -.05, 1.25), (0, -.45, .75), 30, None),
    'bpillar': ((-3.20, .15, 1.30), (-.70, .15, 1.25), 45, None),
}


def set_view(name, res=None, scale=1.):
    """scale: the views are framed for a 4.5 m car; a longer car pulls the cameras back (location and target in plan,
    and the ortho scale) by this factor (the design's look.view_scale)."""
    loc, tgt, lens, ortho = VIEWS[name]
    loc = (loc[0] * scale, loc[1] * scale, loc[2])
    tgt = (tgt[0] * scale, tgt[1] * scale, tgt[2])
    ortho = ortho and ortho * scale
    cam = K.STUDIO['cam']
    cam.location = loc
    d = Vector(tgt) - Vector(loc)
    cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    if name == 'top':                       # nose to the right, like the side view
        cam.rotation_euler = (0, 0, -math.pi / 2)
    if ortho:
        cam.data.type = 'ORTHO'
        cam.data.ortho_scale = ortho
    else:
        cam.data.type = 'PERSP'
        cam.data.lens = lens
    cam.data.clip_start = .02
    cam.data.clip_end = 200
    if res:
        bpy.context.scene.render.resolution_x, bpy.context.scene.render.resolution_y = res


def clay_material():
    return K.material('Clay', (.36, .37, .385), rough=.30, metal=0., coat=1., coat_rough=.02)


def zebra_material(freq=18.0, name='Zebra'):
    """Emission-only stripes from the reflection vector's elevation: smooth stripes = G2 surface, kinks = G1, jumps
    = G0 (a crease). The world does not matter, so it renders fast and the same in every studio."""
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new('ShaderNodeOutputMaterial')
    em = nt.nodes.new('ShaderNodeEmission')
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    asin = nt.nodes.new('ShaderNodeMath')
    asin.operation = 'ARCSINE'
    mul = nt.nodes.new('ShaderNodeMath')
    mul.operation = 'MULTIPLY'
    mul.inputs[1].default_value = freq / math.pi
    fr = nt.nodes.new('ShaderNodeMath')
    fr.operation = 'FRACT'
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.interpolation = 'CONSTANT'
    ramp.color_ramp.elements[0].color = (.02, .02, .02, 1)
    ramp.color_ramp.elements[1].position = .5
    ramp.color_ramp.elements[1].color = (.95, .95, .95, 1)
    nt.links.new(tc.outputs['Reflection'], sep.inputs[0])
    nt.links.new(sep.outputs['Z'], asin.inputs[0])
    nt.links.new(asin.outputs[0], mul.inputs[0])
    nt.links.new(mul.outputs[0], fr.inputs[0])
    nt.links.new(fr.outputs[0], ramp.inputs['Fac'])
    nt.links.new(ramp.outputs['Color'], em.inputs['Color'])
    em.inputs['Strength'].default_value = 1.0
    nt.links.new(em.outputs[0], out.inputs['Surface'])
    return m


def override_materials(objs, mat):
    """Swap every slot of objs to mat; returns a restore list."""
    saved = []
    for o in objs:
        if o.type != 'MESH':
            continue
        saved.append((o, [s.material for s in o.material_slots]))
        for s in o.material_slots:
            s.material = mat
    return saved


def restore_materials(saved):
    for o, mats in saved:
        for s, m in zip(o.material_slots, mats):
            s.material = m


def zebra_world():
    """Flat dark world for zebra renders (the material is emission only, so this only sets the background)."""
    w = bpy.data.worlds.new('ZebraWorld')
    w.use_nodes = True
    w.node_tree.nodes['Background'].inputs['Color'].default_value = (.18, .19, .21, 1)
    return w
