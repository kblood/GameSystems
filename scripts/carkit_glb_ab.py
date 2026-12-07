"""carkit: A/B Cycles renders of runtime GLBs (e.g. a LOD0 before and after a budget change): front and rear 3/4, a
front wheel and a headlamp close-up, in a plain studio. Usage:
  blender -b --factory-startup --python scripts/carkit_glb_ab.py -- <out dir> <a.glb> [<b.glb> ...]
Writes <out dir>/<glb name>_<view>.png."""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index('--') + 1:]
out, glbs = argv[0], argv[1:]
os.makedirs(out, exist_ok=True)
sc = bpy.context.scene
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o, do_unlink=True)
pr = bpy.context.preferences.addons['cycles'].preferences
for kind in ('OPTIX', 'CUDA', 'HIP'):
    try:
        pr.compute_device_type = kind
        pr.get_devices()
        if any(d.type == kind for d in pr.devices):
            break
    except TypeError:
        pass
for d in pr.devices:
    d.use = True
sc.render.engine = 'CYCLES'
sc.cycles.device = 'GPU'
sc.cycles.samples = 48
sc.cycles.use_denoising = True
sc.render.resolution_x, sc.render.resolution_y = 1200, 750
sc.view_settings.view_transform = 'AgX'
w = bpy.data.worlds.new('W')
w.use_nodes = True
w.node_tree.nodes['Background'].inputs[0].default_value = (.45, .47, .5, 1)
w.node_tree.nodes['Background'].inputs[1].default_value = .8
sc.world = w


def look(cam, target):
    d = Vector(target) - cam.location
    cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()


def bbox(objs):
    pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


for g in glbs:
    tag = os.path.splitext(os.path.basename(g))[0]
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.import_scene.gltf(filepath=g)
    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    lo, hi = bbox(meshes)
    bpy.ops.mesh.primitive_plane_add(size=40, location=(0, 0, lo.z))
    fl = bpy.context.object
    m = bpy.data.materials.new('Floor')
    m.use_nodes = True
    m.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (.35, .35, .36, 1)
    fl.data.materials.append(m)
    bpy.ops.object.light_add(type='AREA', location=(0, 0, 6))
    L = bpy.context.object
    L.data.size, L.data.energy = 6, 2500
    bpy.ops.object.light_add(type='SUN', location=(0, 0, 10), rotation=(0.7, 0.2, 0.6))
    bpy.context.object.data.energy = 2.5
    bpy.ops.object.camera_add()
    cam = bpy.context.object
    sc.camera = cam

    def centre(prefix, side):
        ob = [o for o in meshes if o.name.startswith(prefix)]
        ob = [o for o in ob if (bbox([o])[0].x + bbox([o])[1].x) * side > 0] or ob
        a, b = bbox(ob[:1])
        return (a + b) / 2
    c = (lo + hi) / 2
    wf = centre('Tire_F', 1)
    hl = centre('Lamp_Head_', 1)
    views = {'front34': ((c.x + 4.4, lo.y - 3.6, 1.7), (c.x, c.y - .6, .6), 45),
             'rear34': ((c.x - 4.4, hi.y + 3.6, 1.7), (c.x, c.y + .6, .6), 45),
             'wheel': ((wf.x + 1.9, wf.y - 1.2, wf.z + .35), wf, 50),
             'headlamp': ((hl.x + .9, hl.y - 1.1, hl.z + .25), hl, 50)}
    for v, (loc, tgt, lens) in views.items():
        cam.location = loc
        cam.data.lens = lens
        look(cam, tgt)
        sc.render.filepath = os.path.join(out, '%s_%s.png' % (tag, v))
        bpy.ops.render.render(write_still=True)
        print('WROTE', sc.render.filepath)
