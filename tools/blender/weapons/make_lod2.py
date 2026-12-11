"""Far LOD2 for library weapons that have no authored one: one mesh, one material, one draw call.

    C:/Tools/Blender/blender.exe -b --factory-startup --python tools/blender/weapons/make_lod2.py -- --only kestrel,tern [--ratio 0.3]

Reads export/weapons/<id>_lod1.glb (the role-material LOD1 the weapon already ships), merges every mesh (moving parts
included: nothing animates at LOD2 distances), collapses it to `--ratio` of the LOD1 triangles (never below
`--min-tris`), and replaces the role materials with a palette atlas: every material becomes one 8x8 texel cell of a 64 px
base colour + ORM texture pair and the faces' UVs point at the centre of their cell. The colours, metalness and roughness
are the role materials' own factors, so the far weapon matches the near one without a single extra shader program, and the
whole weapon draws in one call instead of 13-21. attach_* sockets are kept (a far NPC still flashes at the muzzle).

Writes export/weapons/<id>_lod2.glb and prints LOD2_ASSET {...} per weapon. Weapons whose design authors a LOD2 (the
blades, the new melee props) are skipped unless named with --only. Re-run node extensions/weapons/tools/manifest.mjs after.
"""
import argparse, json, math, sys
from pathlib import Path

import bpy
import numpy as np

REPO = Path(__file__).resolve().parents[3]
EXPORT = REPO / 'export' / 'weapons'
argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument('--only', default='')
ap.add_argument('--ratio', type=float, default=0.3)
ap.add_argument('--min-tris', type=int, default=160)
ap.add_argument('--cell', type=int, default=8)
A = ap.parse_args(argv)

CATALOG = json.loads((REPO / 'extensions' / 'weapons' / 'catalog.json').read_text(encoding='utf-8'))
AUTHORED = {w['id'] for w in CATALOG['weapons'] if w['model'].get('lod2_authored')}


def lin_to_srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def material_factors(mat):
    base, metal, rough = (0.5, 0.5, 0.5), 0.0, 0.5
    if mat and mat.node_tree:
        bsdf = next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
        if bsdf:
            base = tuple(bsdf.inputs['Base Color'].default_value)[:3]
            metal = bsdf.inputs['Metallic'].default_value
            rough = bsdf.inputs['Roughness'].default_value
    return base, metal, rough


def image(name, pixels, srgb):
    h, w = pixels.shape[:2]
    img = bpy.data.images.new(name, w, h, alpha=False, float_buffer=False)
    img.colorspace_settings.name = 'sRGB' if srgb else 'Non-Color'
    rgba = np.concatenate([pixels, np.ones((h, w, 1), np.float32)], axis=2)
    img.pixels.foreach_set(rgba.astype(np.float32).ravel())
    img.pack()
    return img


def build(weapon_id):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    src = EXPORT / f'{weapon_id}_lod1.glb'
    bpy.ops.import_scene.gltf(filepath=str(src))
    scene = bpy.context.scene
    roots = [o for o in scene.objects if o.parent is None]
    assert len(roots) == 1, (weapon_id, [o.name for o in roots])
    root = roots[0]
    meshes = [o for o in scene.objects if o.type == 'MESH']
    sockets = [o for o in scene.objects if o.name.startswith('attach_')]
    # Bake every transform into the meshes, then reparent sockets straight under the root (their world pose is kept).
    for o in sockets:
        mw = o.matrix_world.copy(); o.parent = root; o.matrix_world = mw
    for o in meshes:
        mw = o.matrix_world.copy(); o.parent = None; o.matrix_world = mw
    bpy.ops.object.select_all(action='DESELECT')
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1:
        bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    ob.name = f'{weapon_id}_lod2'
    for o in list(scene.objects):
        if o.type == 'EMPTY' and o is not root and not o.name.startswith('attach_'):
            for child in list(o.children):
                mw = child.matrix_world.copy(); child.parent = root; child.matrix_world = mw
            bpy.data.objects.remove(o, do_unlink=True)
    me = ob.data
    before = sum(len(p.vertices) - 2 for p in me.polygons)
    ratio = max(A.ratio, min(1.0, A.min_tris / max(before, 1)))
    if ratio < 0.999:
        mod = ob.modifiers.new('LOD2', 'DECIMATE'); mod.decimate_type = 'COLLAPSE'; mod.ratio = ratio; mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)
    # Palette atlas
    mats = list(me.materials)
    n = max(1, len(mats)); cols = int(math.ceil(math.sqrt(n))); size = cols * A.cell
    base = np.zeros((size, size, 3), np.float32); orm = np.zeros((size, size, 3), np.float32)
    cells = []
    for i, mat in enumerate(mats):
        cx, cy = i % cols, i // cols
        b, metal, rough = material_factors(mat)
        y0, x0 = cy * A.cell, cx * A.cell
        base[y0:y0 + A.cell, x0:x0 + A.cell] = lin_to_srgb(np.array(b, np.float32))
        orm[y0:y0 + A.cell, x0:x0 + A.cell] = (1.0, rough, metal)
        cells.append(((cx + .5) / cols, (cy + .5) / cols))
    for uv in list(me.uv_layers):
        me.uv_layers.remove(uv)
    uvl = me.uv_layers.new(name='UVMap')
    loop_uv = np.zeros((len(me.loops), 2), np.float32)
    for poly in me.polygons:
        loop_uv[poly.loop_start:poly.loop_start + poly.loop_total] = cells[poly.material_index] if cells else (.5, .5)
    uvl.data.foreach_set('uv', loop_uv.ravel())
    bi = image(f'{weapon_id}_lod2_basecolor', base, True)
    oi = image(f'{weapon_id}_lod2_orm', orm, False)
    mat = bpy.data.materials.new(f'{weapon_id}_lod2')
    mat.use_nodes = True
    nt = mat.node_tree; bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    tb = nt.nodes.new('ShaderNodeTexImage'); tb.image = bi; tb.interpolation = 'Closest'
    to = nt.nodes.new('ShaderNodeTexImage'); to.image = oi; to.interpolation = 'Closest'
    sep = nt.nodes.new('ShaderNodeSeparateColor')
    nt.links.new(tb.outputs['Color'], bsdf.inputs['Base Color'])
    nt.links.new(to.outputs['Color'], sep.inputs['Color'])
    nt.links.new(sep.outputs['Green'], bsdf.inputs['Roughness']); nt.links.new(sep.outputs['Blue'], bsdf.inputs['Metallic'])
    mat.use_backface_culling = True
    me.materials.clear(); me.materials.append(mat)
    ob.parent = root
    out = EXPORT / f'{weapon_id}_lod2.glb'
    bpy.ops.export_scene.gltf(filepath=str(out), export_format='GLB', export_yup=True, export_apply=True, export_extras=True,
                              export_animations=False, export_cameras=False, export_lights=False, export_materials='EXPORT',
                              export_image_format='AUTO')
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    print('LOD2_ASSET ' + json.dumps({'id': weapon_id, 'lod1Triangles': before, 'triangles': tris, 'materials': len(mats),
                                      'sockets': len(sockets), 'bytes': out.stat().st_size}), flush=True)


only = {s for s in A.only.split(',') if s}
if only:
    ids = [w['id'] for w in CATALOG['weapons'] if w['id'] in only]
else:
    ids = [w['id'] for w in CATALOG['weapons'] if w['id'] not in AUTHORED]
failed = []
for wid in ids:
    try:
        build(wid)
    except Exception as exc:  # noqa: BLE001
        import traceback; traceback.print_exc(); failed.append(wid)
print('LOD2_DONE failed=' + ','.join(failed), flush=True)
sys.exit(1 if failed else 0)
