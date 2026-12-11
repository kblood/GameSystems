"""Contact sheet of the exported weapon GLBs: one row per weapon, one column per LOD, side view (+X) plus a 3/4 view.

    C:/Tools/Blender/blender.exe -b --factory-startup --python tools/blender/weapons/contact_sheet.py -- \
        --ids shear,bat,dagger --lods 0,1,2 --out C:/somewhere/sheet.png [--dir export/weapons] [--size 360] [--samples 24]

Each cell is scaled so the weapon's longest side fills it (the label gives the real length and the triangle count).
Lighting is a neutral grey world plus a key and a rim area light, so metal reads as metal without an HDRI. Renders on the
CPU with Cycles; run it through OpenCity's scripts/gpu-run.mjs like every other render job and keep the PNG outside the
worktree.
"""
import argparse, math, os, sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument('--ids', required=True)
ap.add_argument('--lods', default='0,1,2')
ap.add_argument('--out', required=True)
ap.add_argument('--dir', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', 'export', 'weapons'))
ap.add_argument('--size', type=int, default=360)
ap.add_argument('--samples', type=int, default=24)
ap.add_argument('--views', default='side,three_quarter')
A = ap.parse_args(argv)
IDS = [s for s in A.ids.split(',') if s]
LODS = [int(s) for s in A.lods.split(',')]
VIEWS = A.views.split(',')
DIR = os.path.abspath(A.dir)


def lod_file(wid, lod):
    return os.path.join(DIR, f'{wid}.glb' if lod == 0 else f'{wid}_lod{lod}.glb')


def import_glb(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == 'MESH']
    tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in meshes)
    pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    mats = {s.material.name for o in meshes for s in o.material_slots if s.material}
    roots = [o for o in new if o.parent is None]
    return roots, new, lo, hi, tris, len(mats)


def setup():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'; sc.cycles.samples = A.samples
    try: sc.cycles.use_denoising = True
    except Exception: pass
    sc.render.resolution_x = A.size * 2; sc.render.resolution_y = A.size
    sc.render.film_transparent = False
    sc.view_settings.view_transform = 'AgX' if 'AgX' in [v.identifier for v in type(sc.view_settings).bl_rna.properties['view_transform'].enum_items] else 'Filmic'
    world = bpy.data.worlds.new('w'); sc.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get('Background'); bg.inputs['Color'].default_value = (0.18, 0.185, 0.19, 1); bg.inputs['Strength'].default_value = 1.0
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.type = 'ORTHO'
    for name, loc, energy, size in (('key', (1.2, -1.0, 1.6), 45, 1.2), ('rim', (-1.4, 1.2, 0.8), 30, 1.0), ('fill', (1.5, 1.6, -0.6), 10, 2.0)):
        light = bpy.data.objects.new(name, bpy.data.lights.new(name, 'AREA')); light.data.energy = energy; light.data.size = size
        light.location = loc; sc.collection.objects.link(light)
        d = Vector((0, 0, 0)) - Vector(loc); light.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    return sc, cam


def render_cell(sc, cam, path, view, out):
    roots, objs, lo, hi, tris, mats = import_glb(path)
    centre = (lo + hi) / 2; ext = hi - lo
    span = max(ext.x, ext.y, ext.z)
    for r in roots: r.location -= centre
    if view == 'side':           # look from +X (Blender +X) at the weapon lying along Blender Y (glTF -Z = Blender +Y)
        cam.location = (2.0, 0, 0); cam.rotation_euler = (math.pi / 2, 0, math.pi / 2)
    else:
        d = Vector((1.0, -0.55, 0.65)).normalized() * 2.0
        cam.location = d; cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
    # cells are 2:1, so a tall weapon (a pistol seen from the side) is fitted by its height as well
    cam.data.sensor_fit = 'HORIZONTAL'
    tall = max(ext.z, ext.x if view == 'side' else 0.0)
    cam.data.ortho_scale = max(span, 2.0 * tall) * 1.08
    sc.render.filepath = out
    bpy.ops.render.render(write_still=True)
    for o in objs: bpy.data.objects.remove(o, do_unlink=True)
    for block in (bpy.data.meshes, bpy.data.materials, bpy.data.images):
        for item in list(block):
            if item.users == 0: block.remove(item)
    return dict(tris=tris, mats=mats, length=round(max(ext.x, ext.y, ext.z), 3))


def main():
    sc, cam = setup()
    tmp = os.path.splitext(os.path.abspath(A.out))[0] + '_cells'
    os.makedirs(tmp, exist_ok=True)
    cells = []
    for wid in IDS:
        row = []
        for view in VIEWS:
            for lod in LODS:
                f = lod_file(wid, lod)
                if not os.path.exists(f):
                    row.append(None); continue
                out = os.path.join(tmp, f'{wid}_{view}_lod{lod}.png')
                info = render_cell(sc, cam, f, view, out)
                info.update(file=out, label=f'{wid} LOD{lod} {view}: {info["tris"]} tris, {info["mats"]} mat, {info["length"]} m')
                print('[SHEET]', info['label'], flush=True)
                row.append(info)
        cells.append(row)
    # compose with Blender's image API (no PIL in Blender's Python)
    import numpy as np
    w, h = A.size * 2, A.size
    cols = max(len(r) for r in cells)
    sheet = np.full((h * len(cells), w * cols, 4), 0.1, np.float32); sheet[..., 3] = 1
    for ri, row in enumerate(cells):
        for ci, info in enumerate(row):
            if not info: continue
            img = bpy.data.images.load(info['file'])
            px = np.empty(w * h * 4, np.float32); img.pixels.foreach_get(px)
            y0 = (len(cells) - 1 - ri) * h
            sheet[y0:y0 + h, ci * w:(ci + 1) * w] = px.reshape(h, w, 4)
            bpy.data.images.remove(img)
    out = bpy.data.images.new('sheet', w * cols, h * len(cells), alpha=False)
    out.pixels.foreach_set(sheet.ravel()); out.filepath_raw = os.path.abspath(A.out); out.file_format = 'PNG'; out.save()
    with open(os.path.splitext(os.path.abspath(A.out))[0] + '.txt', 'w', encoding='utf-8') as fh:
        for ri, row in enumerate(cells):
            fh.write(' | '.join(c['label'] if c else '-' for c in row) + '\n')
    print('[SHEET] wrote', A.out, flush=True)


main()
