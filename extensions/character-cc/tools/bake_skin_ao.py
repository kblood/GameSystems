# GameSystems character-cc offline tooling (MIT). Blender (5.x, Cycles) half of bake_skin_maps.mjs: bakes ambient occlusion
# and thickness of the CharacterCreator body (base_body.glb, neutral shape keys, rest pose) into its UV layout and writes
# them as raw float32 rows (bottom row first, Blender's image order) for the node script to pack.
#   blender -b --python bake_skin_ao.py -- --glb base_body.glb --out <dir> [--size 1024] [--samples 64]
# Writes <dir>/ao.f32 (large-scale AO x cavity AO, 1 = open) and <dir>/thin.f32 (1 = thin: ears, nostrils, fingers).
# Occluders: the body and its eyes/teeth/tongue; eyelash and eyebrow cards are hidden (their alpha is not seen by AO).
import sys, argparse
import bpy
import numpy as np

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument('--glb', required=True)
ap.add_argument('--out', required=True)
ap.add_argument('--size', type=int, default=1024)
ap.add_argument('--samples', type=int, default=64)
ap.add_argument('--ao-distance', type=float, default=0.12)
ap.add_argument('--cavity-distance', type=float, default=0.012)
ap.add_argument('--thin-distance', type=float, default=0.05)
args = ap.parse_args(argv)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=args.glb)
scene = bpy.context.scene
scene.render.engine = 'CYCLES'
scene.cycles.samples = args.samples
scene.cycles.use_denoising = False
try:
    prefs = bpy.context.preferences.addons['cycles'].preferences
    for kind in ('OPTIX', 'CUDA', 'HIP'):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            if any(d.type == kind for d in prefs.devices):
                for d in prefs.devices: d.use = True
                scene.cycles.device = 'GPU'
                print(f'BAKE device {kind}')
                break
        except TypeError:
            continue
except Exception as error:  # CPU fallback
    print('BAKE cpu fallback', error)
if scene.world is None:
    scene.world = bpy.data.worlds.new('World')

meshes = [o for o in scene.objects if o.type == 'MESH']
body = next((o for o in meshes if o.data.name == 'base' or o.name == 'Body'), None)
if body is None:
    body = max(meshes, key=lambda o: len(o.data.vertices))
for o in meshes:
    if o.data.shape_keys:
        for key in o.data.shape_keys.key_blocks: key.value = 0.0
    if any(tag in o.name for tag in ('Eyelash', 'Eyebrow')):
        o.hide_render = True
for o in scene.objects:
    if o.type == 'ARMATURE': o.data.pose_position = 'REST'
print('BAKE body', body.name, len(body.data.vertices), 'occluders', [o.name for o in meshes if not o.hide_render])

image = bpy.data.images.new('rz_bake', args.size, args.size, alpha=False, float_buffer=True)

def setup(distance, inside, only_local):
    """Every body material becomes emission(AO) with the bake image as the active node."""
    for slot in body.material_slots:
        mat = slot.material
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()
        out = nt.nodes.new('ShaderNodeOutputMaterial')
        emit = nt.nodes.new('ShaderNodeEmission')
        ao = nt.nodes.new('ShaderNodeAmbientOcclusion')
        ao.samples = 32
        ao.inside = inside
        ao.only_local = only_local
        ao.inputs['Distance'].default_value = distance
        nt.links.new(ao.outputs['AO'], emit.inputs['Color'])
        nt.links.new(emit.outputs['Emission'], out.inputs['Surface'])
        tex = nt.nodes.new('ShaderNodeTexImage')
        tex.image = image
        nt.nodes.active = tex

def bake():
    bpy.ops.object.select_all(action='DESELECT')
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    scene.render.bake.margin = 16
    scene.render.bake.margin_type = 'EXTEND'
    bpy.ops.object.bake(type='EMIT')
    pixels = np.empty(args.size * args.size * 4, dtype=np.float32)
    image.pixels.foreach_get(pixels)
    return pixels[0::4].copy()

setup(args.ao_distance, False, False)
ao = bake()
setup(args.cavity_distance, False, False)
cavity = bake()
setup(args.thin_distance, True, True)
thin = 1.0 - bake()

(ao * (0.55 + 0.45 * cavity)).astype(np.float32).tofile(f'{args.out}/ao.f32')
thin.astype(np.float32).tofile(f'{args.out}/thin.f32')
print('BAKE done', float(ao.mean()), float(cavity.mean()), float(thin.mean()))
