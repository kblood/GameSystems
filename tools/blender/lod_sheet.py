"""LOD kit: Blender tiles for the contact sheet (tools/lod/lod-kit.mjs render). Workbench (cheap, deterministic, studio
light, material colours) with a transparent film, so the alpha is the silhouette mask. The cameras come from the kit
(views.json, glTF space, the same orthographic cameras as the CPU sheet), so both sheets line up pixel for pixel.

Run it through OpenCity's GPU farm client (one job at a time), from a cwd outside the checkout with an absolute --python:
  node <OpenCity>/scripts/gpu-run.mjs --remote -- blender --factory-startup -b --python <GameSystems>/tools/blender/lod_sheet.py -- renders/lod-kit/<job>/views.json

views.json: { "levels": ["renders/lod-kit/<job>/L0.glb", ...], "tile": 192, "out": "renders/lod-kit/<job>/out",
              "views": [{ "name", "center": [x,y,z], "right", "up", "back", "halfSize" }],
              "switches": [{ "from": 0, "to": 1, "px": 70 }] }
Writes out/L<n>_<view>.png and out/S<to>_prev.png / out/S<to>_next.png (the switch, front 3/4, at true pixel size).
"""
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector

# Blender resolves a relative path against C:\ rather than its cwd: every path in the job is relative to the checkout
ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))


def here(path):
    return path if os.path.isabs(path) else os.path.join(ROOT, path)


argv = sys.argv[sys.argv.index('--') + 1:]
spec = json.load(open(here(argv[0]), encoding='utf-8'))
out = here(spec['out'])
os.makedirs(out, exist_ok=True)
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'
sc.display.shading.color_type = 'MATERIAL'
sc.display.shading.show_cavity = False
sc.display.render_aa = 'OFF'  # hard alpha edges: the alpha is the mask
sc.render.film_transparent = True
sc.render.image_settings.file_format = 'PNG'
sc.render.image_settings.color_mode = 'RGBA'
sc.view_settings.view_transform = 'Standard'


def gl(v):
    """glTF (x, y, z) -> Blender (x, -z, y)."""
    return Vector((v[0], -v[2], v[1]))


def clear():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for block in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.cameras):
        for item in list(block):
            if item.users == 0:
                block.remove(item)


def camera(view):
    data = bpy.data.cameras.new('cam')
    data.type = 'ORTHO'
    data.ortho_scale = view['halfSize'] * 2
    data.clip_start = 0.001
    data.clip_end = view['halfSize'] * 20
    cam = bpy.data.objects.new('cam', data)
    sc.collection.objects.link(cam)
    right, up, back = gl(view['right']), gl(view['up']), gl(view['back'])
    rot = Matrix((right, up, back)).transposed()  # columns: camera X, Y, Z (it looks down -Z)
    cam.matrix_world = Matrix.Translation(gl(view['center']) + back * view['halfSize'] * 8) @ rot.to_4x4()
    sc.camera = cam
    return cam


def shoot(view, size, path):
    cam = camera(view)
    sc.render.resolution_x = sc.render.resolution_y = size
    sc.render.resolution_percentage = 100
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(cam, do_unlink=True)


for n, glb in enumerate(spec['levels']):
    clear()
    bpy.ops.import_scene.gltf(filepath=here(glb))
    for view in spec['views']:
        shoot(view, spec['tile'], os.path.join(out, 'L%d_%s.png' % (n, view['name'])))
    for sw in spec.get('switches', []):
        if sw['from'] == n:
            shoot(spec['views'][0], sw['px'], os.path.join(out, 'S%d_prev.png' % sw['to']))
        if sw['to'] == n:
            shoot(spec['views'][0], sw['px'], os.path.join(out, 'S%d_next.png' % sw['to']))
print('lod_sheet: %d level(s) rendered to %s' % (len(spec['levels']), out))
