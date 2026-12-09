"""Renders the room cards for the facade interior shader (extensions/facades).

    blender --factory-startup -b --python tools/blender/facade_rooms.py -- [--rooms office-open,shop-grocery] [--samples 96]
            [--save-blend <dir>]

Each card is one room seen through its window: a one-point-perspective image whose frame is exactly the window opening and
whose camera stands one room depth outside it, so the back wall fills the middle half of the frame. The shader maps a ray
inside the room box to the picture with uv = 0.5 + (p.xy - 0.5) / (1 + p.z) (p in 0..1 room coordinates, z = depth).

Furniture: Poly Haven models (CC0-1.0), floors and walls: ambientCG materials (CC0-1.0). Everything is downloaded into
tools/facades/cache/ on first use, so the script runs on any farm machine. Renders land in renders/facade-rooms/<room>.png
with renders/facade-rooms/rooms.json (room sizes and the CC0 sources used); tools/facades/pack_rooms.py packs them.
"""
import json
import math
import os
import random
import sys
import urllib.request
import zipfile

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
CACHE = os.path.join(ROOT, 'tools', 'facades', 'cache')
OUT = os.path.join(ROOT, 'renders', 'facade-rooms')
AGENT = 'Mozilla/5.0 (asset-build)'
used_models, used_materials = {}, set()


def argument(name, default=None):
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    return argv[argv.index(name) + 1] if name in argv else default


def download(url, path):
    if os.path.exists(path):
        return path
    os.makedirs(os.path.dirname(path), exist_ok=True)
    data = urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': AGENT}), timeout=120).read()
    with open(path, 'wb') as f:
        f.write(data)
    return path


def api(path):
    return json.loads(urllib.request.urlopen(urllib.request.Request('https://api.polyhaven.com/' + path,
                                                                    headers={'User-Agent': AGENT}), timeout=60).read())


def model_path(asset):
    folder = os.path.join(CACHE, 'polyhaven', asset)
    gltf = os.path.join(folder, f'{asset}_1k.gltf')
    meta = os.path.join(folder, 'info.json')
    if not os.path.exists(gltf):
        files = api('files/' + asset)['gltf']['1k']['gltf']
        for rel, item in files['include'].items():
            download(item['url'], os.path.join(folder, rel))
        download(files['url'], gltf)
    if not os.path.exists(meta):
        with open(meta, 'w') as f:
            json.dump(api('info/' + asset), f)
    info = json.load(open(meta))
    used_models[asset] = {'source': f'https://polyhaven.com/a/{asset}', 'author': ', '.join(info.get('authors', {}).keys()),
                          'licence': 'CC0-1.0'}
    return gltf


def material_maps(asset):
    folder = os.path.join(CACHE, 'ambientcg', asset)
    if not os.path.exists(folder):
        archive = download(f'https://ambientcg.com/get?file={asset}_1K-JPG.zip', os.path.join(CACHE, f'{asset}_1K-JPG.zip'))
        zipfile.ZipFile(archive).extractall(folder)
    used_materials.add(asset)
    maps = {}
    for name in os.listdir(folder):
        for key in ('Color', 'NormalGL', 'Roughness'):
            if name.endswith(f'_{key}.jpg'):
                maps[key] = os.path.join(folder, name)
    return maps


materials = {}


def pbr(asset, scale=1.0, tint=None, rough=None):
    key = (asset, scale, tint, rough)
    if key in materials:
        return materials[key]
    maps = material_maps(asset)
    m = bpy.data.materials.new(f'{asset}-{len(materials)}')
    m.use_nodes = True
    nodes, links = m.node_tree.nodes, m.node_tree.links
    bsdf = nodes['Principled BSDF']
    coord = nodes.new('ShaderNodeTexCoord')
    mapping = nodes.new('ShaderNodeMapping')
    mapping.inputs['Scale'].default_value = (scale, scale, scale)
    links.new(coord.outputs['UV'], mapping.inputs['Vector'])

    def image(path, colour):
        node = nodes.new('ShaderNodeTexImage')
        node.image = bpy.data.images.load(path, check_existing=True)
        node.image.colorspace_settings.name = 'sRGB' if colour else 'Non-Color'
        links.new(mapping.outputs['Vector'], node.inputs['Vector'])
        return node

    colour = image(maps['Color'], True)
    if tint:
        mix = nodes.new('ShaderNodeMix')
        mix.data_type = 'RGBA'
        mix.blend_type = 'MULTIPLY'
        mix.inputs['Factor'].default_value = 1.0
        # The Mix node has a float, a vector and a colour socket of each name: pick the colour ones.
        sock_a = next(x for x in mix.inputs if x.name == 'A' and x.type == 'RGBA')
        sock_b = next(x for x in mix.inputs if x.name == 'B' and x.type == 'RGBA')
        result = next(x for x in mix.outputs if x.name == 'Result' and x.type == 'RGBA')
        links.new(colour.outputs['Color'], sock_a)
        sock_b.default_value = (*tint, 1)
        links.new(result, bsdf.inputs['Base Color'])
    else:
        links.new(colour.outputs['Color'], bsdf.inputs['Base Color'])
    if rough is None and 'Roughness' in maps:
        links.new(image(maps['Roughness'], False).outputs['Color'], bsdf.inputs['Roughness'])
    else:
        bsdf.inputs['Roughness'].default_value = rough if rough is not None else 0.6
    if 'NormalGL' in maps:
        normal = nodes.new('ShaderNodeNormalMap')
        links.new(image(maps['NormalGL'], False).outputs['Color'], normal.inputs['Color'])
        links.new(normal.outputs['Normal'], bsdf.inputs['Normal'])
    materials[key] = m
    return m


def flat(color, rough=0.6, emission=None, strength=0.0, metallic=0.0):
    m = bpy.data.materials.new('flat')
    m.use_nodes = True
    bsdf = m.node_tree.nodes['Principled BSDF']
    bsdf.inputs['Base Color'].default_value = (*color, 1)
    bsdf.inputs['Roughness'].default_value = rough
    bsdf.inputs['Metallic'].default_value = metallic
    if emission:
        bsdf.inputs['Emission Color'].default_value = (*emission, 1)
        bsdf.inputs['Emission Strength'].default_value = strength
    return m


def box(name, size, location, material, rotation=0.0):
    bpy.ops.mesh.primitive_cube_add(size=1, location=location)
    obj = bpy.context.object
    obj.name = name
    obj.scale = size
    obj.rotation_euler[2] = math.radians(rotation)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if any(n.type == 'TEX_IMAGE' for n in material.node_tree.nodes):  # only textured boxes need UVs (metre-scale cube map)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.uv.cube_project(cube_size=1.0)
        bpy.ops.object.mode_set(mode='OBJECT')
    obj.data.materials.append(material)
    return obj


def plane(name, size, location, rotation, material):
    bpy.ops.mesh.primitive_plane_add(size=1, location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.scale = (size[0], size[1], 1)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    for loop in obj.data.uv_layers.active.data:
        loop.uv = (loop.uv[0] * size[0], loop.uv[1] * size[1])
    obj.data.materials.append(material)
    return obj


def place(asset, x, y, rotation=0.0, z=0.0, scale=1.0, fit=None):
    """Imports a Poly Haven model, rests it on z (floor by default) centred on x, y, turned `rotation` degrees about up.
    Rotation 0 keeps the model's own front, which faces -Y in Blender: towards the window and the camera."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=model_path(asset))
    new = [o for o in bpy.data.objects if o not in before]
    root = bpy.data.objects.new(asset, None)
    bpy.context.scene.collection.objects.link(root)
    for o in new:
        if o.parent is None:
            o.parent = root
    bpy.context.view_layer.update()
    lo, hi = [math.inf] * 3, [-math.inf] * 3
    for o in new:
        if o.type != 'MESH':
            continue
        for corner in o.bound_box:
            world = o.matrix_world @ __import__('mathutils').Vector(corner)
            lo = [min(a, b) for a, b in zip(lo, world)]
            hi = [max(a, b) for a, b in zip(hi, world)]
    if fit:  # scale so the footprint's larger side is `fit` metres (for models without a real-world size)
        scale *= fit / max(hi[0] - lo[0], hi[1] - lo[1])
    for o in new:
        if o.parent is root:
            o.location.x -= (lo[0] + hi[0]) / 2
            o.location.y -= (lo[1] + hi[1]) / 2
            o.location.z -= lo[2]
    root.scale = (scale, scale, scale)
    root.rotation_euler[2] = math.radians(rotation)
    root.location = (x, y, z)
    bpy.context.view_layer.update()
    return root, [(hi[i] - lo[i]) * scale for i in range(3)]


ENERGY = 0.45  # global light scale: the cards are exposed by pack_rooms.py, this keeps highlights off the clip


def area(location, size, energy, color=(1.0, 0.86, 0.7), rotation=(0, 0, 0)):
    data = bpy.data.lights.new('area', 'AREA')
    data.shape = 'RECTANGLE'
    data.size, data.size_y = size
    data.energy = energy * ENERGY
    data.color = color
    obj = bpy.data.objects.new('area', data)
    obj.visible_camera = False  # light the room, never show up as a bright rectangle in the card
    obj.location = location
    obj.rotation_euler = rotation
    bpy.context.scene.collection.objects.link(obj)
    return obj


def shell(w, h, r, floor, wall, ceiling, skirting=(0.9, 0.9, 0.88)):
    plane('floor', (w, r), (0, r / 2, 0), (0, 0, 0), floor)
    plane('ceiling', (w, r), (0, r / 2, h), (math.pi, 0, 0), ceiling)
    plane('back', (w, h), (0, r, h / 2), (math.pi / 2, 0, 0), wall)
    plane('left', (r, h), (-w / 2, r / 2, h / 2), (math.pi / 2, 0, math.pi / 2), wall)
    plane('right', (r, h), (w / 2, r / 2, h / 2), (math.pi / 2, 0, -math.pi / 2), wall)
    trim = flat(skirting, 0.5)
    box('skirt-back', (w, 0.02, 0.1), (0, r - 0.01, 0.05), trim)
    box('skirt-left', (0.02, r, 0.1), (-w / 2 + 0.01, r / 2, 0.05), trim)
    box('skirt-right', (0.02, r, 0.1), (w / 2 - 0.01, r / 2, 0.05), trim)


def ceiling_panel(x, y, h, size=(0.6, 1.2), energy=60, color=(1.0, 0.93, 0.82)):
    box('panel', (size[0], size[1], 0.03), (x, y, h - 0.015), flat((1, 1, 1), 0.4, (1, 0.96, 0.9), 6.0))
    area((x, y, h - 0.04), size, energy, color, (0, 0, 0))


def products(x0, x1, y, z, depth, height, rng, palette):
    """A shelf's worth of packets: rows of small boxes in shop colours."""
    x = x0
    while x < x1 - 0.06:
        width = rng.uniform(0.06, 0.16)
        tall = height * rng.uniform(0.55, 0.95)
        color = rng.choice(palette)
        box('pack', (width * 0.92, depth, tall), (x + width / 2, y, z + tall / 2), flat(color, 0.45))
        x += width


def garments(x0, x1, y, z, rng):
    x = x0
    palette = [(0.08, 0.1, 0.2), (0.6, 0.1, 0.1), (0.85, 0.82, 0.75), (0.15, 0.3, 0.2), (0.5, 0.45, 0.4), (0.9, 0.6, 0.2),
               (0.2, 0.2, 0.22), (0.4, 0.55, 0.75)]
    while x < x1:
        length = rng.uniform(0.6, 1.1)
        box('garment', (0.03, 0.45, length), (x, y, z - length / 2), flat(rng.choice(palette), 0.85))
        x += rng.uniform(0.05, 0.09)


def picture(x, y, z, size, rotation=0.0, seed=0):
    rng = random.Random(seed)
    frame = box('frame', (size[0], 0.03, size[1]), (x, y, z), flat((0.08, 0.07, 0.06), 0.4), rotation)
    colour = (rng.uniform(0.2, 0.8), rng.uniform(0.2, 0.7), rng.uniform(0.2, 0.6))
    art = box('art', (size[0] * 0.86, 0.035, size[1] * 0.86), (x, y, z), flat(colour, 0.7), rotation)
    return frame, art


def curtains(w, h, colour):
    m = flat(colour, 0.9)
    for side in (-1, 1):
        for k in range(5):
            box('curtain', (0.12, 0.06, h - 0.25), (side * (w / 2 - 0.08 - k * 0.1), 0.12 + (k % 2) * 0.04, (h - 0.25) / 2 + 0.05), m)


# --- the rooms -------------------------------------------------------------------------------------------------------
WARM, NEUTRAL, COOL = (1.0, 0.82, 0.62), (1.0, 0.92, 0.82), (0.92, 0.96, 1.0)


def apartment_living(w, h, r, rng):
    shell(w, h, r, pbr('WoodFloor040', 0.8), flat((0.86, 0.83, 0.76), 0.9), flat((0.93, 0.92, 0.9), 0.9))
    place('sofa_02', -0.2, r - 0.55, 0)
    place('modern_coffee_table_01', -0.2, r - 1.7, 0)
    box('rug', (2.4, 1.7, 0.01), (-0.2, r - 1.6, 0.005), flat((0.42, 0.36, 0.32), 0.95))
    box('tv-stand', (0.45, 1.2, 0.5), (w / 2 - 0.3, r - 1.9, 0.25), flat((0.18, 0.15, 0.13), 0.5))
    place('television_02', w / 2 - 0.3, r - 1.9, -90, z=0.5)
    place('potted_plant_02', -w / 2 + 0.4, r - 0.4, 0)
    place('modern_arm_chair_01', -w / 2 + 0.6, 1.8, -60)
    picture(-0.2, r - 0.02, 1.75, (1.1, 0.7), seed=rng.random())
    place('modern_ceiling_lamp_01', 0, r / 2, 0, z=h - 0.55)
    area((0, r / 2, h - 0.1), (1.0, 1.0), 220, WARM)
    area((-w / 2 + 0.5, r - 0.5, 1.6), (0.3, 0.3), 40, WARM)


def apartment_bedroom(w, h, r, rng):
    shell(w, h, r, pbr('WoodFloor062', 0.8), flat((0.78, 0.8, 0.82), 0.9), flat((0.93, 0.92, 0.9), 0.9))
    bed = (0.38, 0.32, 0.28)
    box('bed-base', (1.6, 2.0, 0.35), (0.2, r - 1.0, 0.175), flat(bed, 0.6))
    box('mattress', (1.55, 1.95, 0.2), (0.2, r - 1.0, 0.45), flat((0.92, 0.92, 0.9), 0.9))
    box('duvet', (1.62, 1.4, 0.12), (0.2, r - 1.3, 0.56), flat((0.55, 0.62, 0.7), 0.9))
    for dx in (-0.4, 0.4):
        box('pillow', (0.6, 0.35, 0.14), (0.2 + dx, r - 0.25, 0.62), flat((0.95, 0.95, 0.93), 0.9))
    box('headboard', (1.7, 0.08, 1.1), (0.2, r - 0.04, 0.55), flat(bed, 0.6))
    for dx in (-1.25, 1.25):
        place('painted_wooden_nightstand', 0.2 + dx, r - 0.3, 0)
    place('modern_wooden_cabinet', -w / 2 + 0.35, 1.6, 90)
    picture(0.2, r - 0.02, 1.6, (0.9, 0.6), seed=rng.random())
    area((0.2 + 1.25, r - 0.3, 1.1), (0.25, 0.25), 45, WARM)
    area((0.2 - 1.25, r - 0.3, 1.1), (0.25, 0.25), 45, WARM)
    area((0, r / 2, h - 0.05), (0.8, 0.8), 120, WARM)
    curtains(w, h, (0.75, 0.68, 0.58))


def apartment_dining(w, h, r, rng):
    shell(w, h, r, pbr('WoodFloor040', 0.8), flat((0.88, 0.85, 0.8), 0.9), flat((0.93, 0.92, 0.9), 0.9))
    place('dining_table', 0, r * 0.55, 0)
    for dx, dy, rot in ((-0.5, -0.65, 0), (0.5, -0.65, 0), (-0.5, 0.65, 180), (0.5, 0.65, 180)):
        place('dining_chair_02', dx, r * 0.55 + dy, rot)
    # Kitchen run on the back wall.
    box('counter', (w - 0.3, 0.62, 0.9), (0, r - 0.31, 0.45), flat((0.92, 0.92, 0.9), 0.5))
    box('worktop', (w - 0.3, 0.64, 0.04), (0, r - 0.32, 0.92), flat((0.2, 0.2, 0.22), 0.3))
    box('uppers', (w - 0.3, 0.35, 0.7), (0, r - 0.18, 1.85), flat((0.92, 0.92, 0.9), 0.5))
    place('potted_plant_04', w / 2 - 0.4, 0.8, 0)
    place('caged_hanging_light', 0, r * 0.55, 0, z=h - 0.9)
    area((0, r * 0.55, h - 0.9), (0.4, 0.4), 160, WARM)
    area((0, r - 0.4, 1.4), (w - 0.6, 0.1), 60, NEUTRAL, (math.radians(180), 0, 0))


def office_open(w, h, r, rng):
    shell(w, h, r, pbr('Carpet001', 1.0, tint=(0.55, 0.57, 0.6)), flat((0.86, 0.86, 0.84), 0.9), flat((0.9, 0.9, 0.9), 0.9))
    for row, y in enumerate((1.6, 3.6)):
        for dx in (-1.0, 1.0):
            place('metal_office_desk', dx, y, 180 if row else 0)
            place('classic_laptop', dx, y + 0.1, 180, z=0.76)
            place('modern_arm_chair_01', dx, y - 0.75 if not row else y + 0.75, 0 if not row else 180, scale=0.85)
    place('drawer_cabinet', w / 2 - 0.35, r - 0.4, 0)
    place('potted_plant_01', -w / 2 + 0.4, r - 0.4, 0)
    for y in (1.5, 3.0, 4.5):
        for x in (-1.2, 1.2):
            ceiling_panel(x, y, h, energy=70, color=COOL)
    box('ceiling-grid', (w, r, 0.01), (0, r / 2, h - 0.005), flat((0.85, 0.85, 0.85), 0.9))


def office_meeting(w, h, r, rng):
    shell(w, h, r, pbr('Carpet001', 1.0, tint=(0.45, 0.47, 0.52)), flat((0.8, 0.82, 0.84), 0.9), flat((0.9, 0.9, 0.9), 0.9))
    box('table', (1.3, 3.2, 0.05), (0, r / 2 + 0.4, 0.74), flat((0.35, 0.25, 0.18), 0.35))
    box('table-leg', (0.6, 2.6, 0.7), (0, r / 2 + 0.4, 0.36), flat((0.2, 0.2, 0.2), 0.4))
    for k in range(4):
        for side in (-1, 1):
            place('modern_arm_chair_01', side * 0.95, r / 2 - 0.8 + k * 0.8, -90 * side, scale=0.85)
    place('projector_screen', 0, r - 0.15, 0)
    place('potted_plant_02', w / 2 - 0.45, 0.8, 0)
    for y in (2.0, 4.0):
        ceiling_panel(0, y, h, (1.2, 0.6), 90, COOL)


def hotel(w, h, r, rng):
    shell(w, h, r, pbr('Carpet016', 1.0, tint=(0.6, 0.5, 0.42)), flat((0.85, 0.79, 0.7), 0.9), flat((0.93, 0.92, 0.9), 0.9))
    box('bed-base', (1.9, 2.1, 0.4), (0, r - 1.05, 0.2), flat((0.25, 0.2, 0.17), 0.6))
    box('mattress', (1.85, 2.05, 0.22), (0, r - 1.05, 0.5), flat((0.96, 0.96, 0.95), 0.9))
    box('runner', (1.9, 0.5, 0.05), (0, r - 1.7, 0.63), flat((0.45, 0.12, 0.12), 0.8))
    for dx in (-0.45, 0.45):
        box('pillow', (0.7, 0.35, 0.16), (dx, r - 0.25, 0.68), flat((0.97, 0.97, 0.96), 0.9))
    box('headboard', (2.6, 0.08, 1.2), (0, r - 0.04, 0.6), flat((0.35, 0.28, 0.22), 0.7))
    for dx in (-1.35, 1.35):
        place('painted_wooden_nightstand', dx, r - 0.3, 0)
        area((dx, r - 0.3, 1.2), (0.25, 0.25), 55, WARM)
    place('ArmChair_01', -w / 2 + 0.6, 1.4, -70)
    picture(0, r - 0.02, 1.85, (1.4, 0.6), seed=rng.random())
    area((0, r / 2, h - 0.05), (0.6, 0.6), 60, WARM)
    curtains(w, h, (0.62, 0.55, 0.45))


def shop_grocery(w, h, r, rng):
    shell(w, h, r, pbr('Tiles107', 1.0, tint=(0.72, 0.72, 0.7)), flat((0.78, 0.8, 0.76), 0.8), flat((0.88, 0.88, 0.88), 0.9))
    palette = [(0.8, 0.1, 0.1), (0.95, 0.8, 0.2), (0.1, 0.35, 0.7), (0.15, 0.55, 0.25), (0.95, 0.95, 0.9), (0.9, 0.45, 0.1),
               (0.5, 0.2, 0.5), (0.3, 0.2, 0.15)]
    for x in (-1.6, 0.0, 1.6):
        box('gondola', (0.9, 5.0, 0.08), (x, r / 2 + 1.2, 0.1), flat((0.85, 0.85, 0.85), 0.4))
        box('gondola-back', (0.05, 5.0, 1.6), (x, r / 2 + 1.2, 0.85), flat((0.8, 0.8, 0.8), 0.4))
        for z in (0.15, 0.6, 1.05, 1.45):
            for side in (-1, 1):
                box('shelf', (0.4, 5.0, 0.02), (x + side * 0.22, r / 2 + 1.2, z), flat((0.85, 0.85, 0.85), 0.4))
        # Packs along both faces of the gondola.
        for z in (0.17, 0.62, 1.07, 1.47):
            y = r / 2 - 1.3
            while y < r / 2 + 3.7:
                d = rng.uniform(0.08, 0.18)
                tall = rng.uniform(0.18, 0.32)
                for side in (-1, 1):
                    box('pack', (0.32, d * 0.9, tall), (x + side * 0.22, y, z + 0.01 + tall / 2), flat(rng.choice(palette), 0.45))
                y += d
    box('checkout', (0.9, 1.6, 0.9), (w / 2 - 0.7, 1.4, 0.45), flat((0.25, 0.27, 0.3), 0.4))
    place('CashRegister_01', w / 2 - 0.7, 1.4, -90, z=0.9)
    place('bananas', w / 2 - 0.7, 2.0, 0, z=0.9)
    for y in (1.5, 3.5, 5.5, 7.5):
        for x in (-2.0, 0.0, 2.0):
            ceiling_panel(x, y, h, (0.3, 1.5), 60, COOL)


def shop_clothing(w, h, r, rng):
    shell(w, h, r, pbr('WoodFloor043', 0.8), flat((0.84, 0.81, 0.77), 0.8), flat((0.9, 0.9, 0.9), 0.9))
    for x in (-1.5, 1.5):
        box('rail', (0.03, 2.4, 0.03), (x, r / 2, 1.5), flat((0.7, 0.7, 0.72), 0.25, metallic=1.0))
        for y in (r / 2 - 1.2, r / 2 + 1.2):
            box('rail-post', (0.03, 0.03, 1.5), (x, y, 0.75), flat((0.7, 0.7, 0.72), 0.25, metallic=1.0))
        y = r / 2 - 1.15
        palette = [(0.08, 0.1, 0.2), (0.6, 0.1, 0.1), (0.85, 0.82, 0.75), (0.15, 0.3, 0.2), (0.5, 0.45, 0.4), (0.9, 0.6, 0.2)]
        while y < r / 2 + 1.15:
            length = rng.uniform(0.6, 1.0)
            box('garment', (0.45, 0.03, length), (x, y, 1.48 - length / 2), flat(rng.choice(palette), 0.85))
            y += rng.uniform(0.05, 0.09)
    place('wooden_display_shelves_01', 0, r - 0.35, 0)
    box('table', (1.2, 0.7, 0.75), (0, 2.0, 0.375), flat((0.55, 0.42, 0.3), 0.5))
    for k in range(5):
        box('folded', (0.3, 0.25, 0.06), (-0.4 + k * 0.2, 2.0, 0.78 + (k % 2) * 0.06), flat(rng.choice(
            [(0.1, 0.2, 0.4), (0.8, 0.8, 0.75), (0.6, 0.15, 0.15), (0.2, 0.2, 0.2)]), 0.9))
    place('potted_plant_01', -w / 2 + 0.4, r - 0.4, 0)
    for y in (2.0, 4.5, 7.0):
        for x in (-1.5, 1.5):
            area((x, y, h - 0.05), (0.3, 0.3), 140, NEUTRAL)
            box('spot', (0.15, 0.15, 0.12), (x, y, h - 0.06), flat((0.1, 0.1, 0.1), 0.4, (1, 0.95, 0.9), 8.0))


def shop_cafe(w, h, r, rng):
    shell(w, h, r, pbr('Tiles052', 1.0), flat((0.75, 0.62, 0.5), 0.85), flat((0.2, 0.2, 0.22), 0.8))
    box('counter', (3.2, 0.7, 1.05), (0.6, r - 1.4, 0.525), pbr('WoodFloor041', 1.0))
    box('counter-top', (3.3, 0.75, 0.05), (0.6, r - 1.4, 1.07), flat((0.15, 0.15, 0.15), 0.3))
    place('CoffeeCart_01', 1.4, r - 1.4, 180, z=1.1, fit=0.7)
    box('menu', (2.4, 0.04, 0.9), (0.6, r - 0.03, 2.4), flat((0.08, 0.08, 0.08), 0.6, (0.9, 0.9, 0.85), 0.6))
    box('back-shelf', (3.0, 0.3, 0.03), (0.6, r - 0.18, 1.6), pbr('WoodFloor041', 1.0))
    for k in range(10):
        box('cup', (0.1, 0.1, 0.12), (-0.6 + k * 0.26, r - 0.18, 1.68), flat((0.95, 0.95, 0.93), 0.3))
    for x in (-1.9, -0.6):
        place('coffee_table_round_01', x, 2.2, 0)
        place('bar_chair_round_01', x - 0.55, 2.2, 90, scale=0.8)
        place('bar_chair_round_01', x + 0.55, 2.2, -90, scale=0.8)
    place('potted_plant_04', -w / 2 + 0.4, r - 0.5, 0)
    for x in (-1.9, -0.6, 0.6, 1.8):
        place('hanging_industrial_lamp', x, 2.2 if x < 0 else r - 1.4, 0, z=h - 1.0)
        area((x, 2.2 if x < 0 else r - 1.4, h - 1.05), (0.25, 0.25), 90, WARM)


def racking(x, y0, y1, h, rng):
    """Pallet racking along a side wall: blue uprights, orange beams, boxes and crates on three levels."""
    upright, beam = flat((0.12, 0.22, 0.5), 0.5), flat((0.85, 0.4, 0.08), 0.5)
    bays = max(1, round((y1 - y0) / 2.7))
    step = (y1 - y0) / bays
    for i in range(bays + 1):
        for dx in (-0.45, 0.45):
            box('upright', (0.08, 0.08, h - 0.6), (x + dx, y0 + i * step, (h - 0.6) / 2), upright)
    for level in (0.15, 1.45, 2.75):
        if level > h - 0.9:
            continue
        for dx in (-0.45, 0.45):
            box('beam', (0.06, y1 - y0, 0.12), (x + dx, (y0 + y1) / 2, level), beam)
        for i in range(bays):
            yc = y0 + (i + 0.5) * step
            if rng.random() < 0.15:
                continue
            box('pallet', (1.0, 1.2, 0.14), (x, yc, level + 0.13), flat((0.55, 0.42, 0.28), 0.8))
            tall = rng.uniform(0.6, 1.0)
            tone = rng.choice([(0.62, 0.48, 0.32), (0.7, 0.56, 0.38), (0.55, 0.45, 0.35), (0.85, 0.85, 0.82)])
            box('load', (0.95, 1.1, tall), (x, yc, level + 0.2 + tall / 2), flat(tone, 0.85))


def storage(w, h, r, rng):
    shell(w, h, r, pbr('Concrete036', 0.5), flat((0.7, 0.7, 0.68), 0.9), flat((0.5, 0.5, 0.5), 0.9))
    racking(-w / 2 + 0.55, 1.2, r - 0.3, h, rng)
    racking(w / 2 - 0.55, 1.2, r - 0.3, h, rng)
    for k in range(6):
        place('cardboard_box_01', rng.uniform(-1, 1), rng.uniform(1.5, r - 1), rng.uniform(0, 90))
    place('wooden_crate_01', 0.6, r - 0.8, 10)
    place('plastic_crate_01', -0.5, 1.6, 0)
    place('hand_truck', 1.2, 1.2, -30)
    for y in (2.0, 5.0):
        place('caged_hanging_light', 0, y, 0, z=h - 0.6)
        area((0, y, h - 0.65), (0.3, 0.3), 160, (1.0, 0.9, 0.75))


def lobby(w, h, r, rng):
    shell(w, h, r, pbr('Terrazzo005', 1.0), flat((0.85, 0.83, 0.78), 0.8), flat((0.92, 0.92, 0.92), 0.9))
    box('reception', (2.6, 0.7, 1.1), (0.6, r - 1.5, 0.55), pbr('WoodFloor041', 1.0))
    box('reception-top', (2.7, 0.8, 0.05), (0.6, r - 1.5, 1.12), flat((0.12, 0.12, 0.13), 0.25))
    box('feature-wall', (3.6, 0.05, 2.8), (0.6, r - 0.03, 1.6), pbr('WoodFloor041', 0.7))
    place('mid_century_lounge_chair', -1.8, 2.0, 40)
    place('ArmChair_01', -1.8, 3.4, 120)
    place('modern_coffee_table_02', -1.1, 2.7, 0)
    place('potted_plant_02', -w / 2 + 0.5, r - 0.6, 0)
    place('potted_plant_01', w / 2 - 0.5, 1.0, 0)
    for x in (-1.5, 0.0, 1.5):
        place('modern_ceiling_lamp_01', x, r / 2, 0, z=h - 0.6)
        area((x, r / 2, h - 0.65), (0.4, 0.4), 140, WARM)


def garage(w, h, r, rng):
    shell(w, h, r, pbr('Concrete036', 0.4), pbr('Concrete034', 0.5), flat((0.55, 0.55, 0.55), 0.9))
    place('metal_tool_chest', -w / 2 + 0.5, r - 0.5, 0)
    place('tool_cart', -w / 2 + 1.6, r - 0.6, 0)
    place('steel_frame_shelves_02', w / 2 - 0.45, r - 1.5, -90)
    place('drill_press_01', 0.4, r - 0.5, 0)
    place('portable_generator', 1.4, 1.6, 30)
    place('industrial_storage_cart', -1.2, 2.2, 15)
    for k in range(4):
        place('cardboard_box_01', w / 2 - 0.5, r - 3.0 - k * 0.5, rng.uniform(-10, 10))
    for y in (2.0, 5.0):
        ceiling_panel(0, y, h, (0.25, 1.5), 140, COOL)


def dark(w, h, r, rng):
    shell(w, h, r, pbr('Concrete036', 0.5), flat((0.55, 0.53, 0.5), 0.9), flat((0.7, 0.7, 0.7), 0.9))
    box('cupboard', (1.6, 0.5, 2.0), (-0.6, r - 0.25, 1.0), flat((0.3, 0.27, 0.24), 0.6))
    box('boxes', (0.6, 0.5, 0.45), (1.2, r - 0.6, 0.225), flat((0.55, 0.45, 0.33), 0.85))
    area((0, r / 2, h - 0.05), (1.0, 1.0), 25, NEUTRAL)


# id: (builder, width, height, depth, kind). Width x height is the window bay the card fills; depth is the room behind it.
ROOMS = {
    'apartment-living': (apartment_living, 4.0, 2.8, 4.5, 'apartment'),
    'apartment-bedroom': (apartment_bedroom, 4.0, 2.8, 4.5, 'apartment'),
    'apartment-dining': (apartment_dining, 4.0, 2.8, 4.5, 'apartment'),
    'office-open': (office_open, 4.5, 3.2, 5.5, 'office'),
    'office-meeting': (office_meeting, 4.5, 3.2, 5.5, 'office'),
    'hotel': (hotel, 4.0, 2.8, 5.0, 'hotel'),
    'shop-grocery': (shop_grocery, 6.0, 4.0, 8.0, 'shop'),
    'shop-clothing': (shop_clothing, 6.0, 4.0, 8.0, 'shop'),
    'shop-cafe': (shop_cafe, 6.0, 4.0, 7.0, 'shop'),
    'storage': (storage, 6.0, 4.5, 8.0, 'storage'),
    'lobby': (lobby, 6.0, 4.5, 7.0, 'lobby'),
    'garage': (garage, 6.0, 4.0, 7.0, 'garage'),
    'dark': (dark, 4.0, 2.8, 4.5, 'dark'),
}


def setup_render(samples, width, height):
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    for kind in ('OPTIX', 'CUDA', 'HIP', 'METAL'):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            if any(d.type == kind for d in prefs.devices):
                for d in prefs.devices:
                    d.use = d.type == kind
                scene.cycles.device = 'GPU'
                break
        except TypeError:
            continue
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = width, height
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = 'AgX'  # soft highlight roll-off: lamps and lit walls keep their gradation
    scene.view_settings.look = 'None'
    scene.view_settings.exposure = -0.3
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    world = bpy.data.worlds.new('dark')
    world.use_nodes = True
    world.node_tree.nodes['Background'].inputs['Color'].default_value = (0.02, 0.022, 0.025, 1)
    scene.world = world


def render_room(room_id, samples, save_blend):
    builder, w, h, r, kind = ROOMS[room_id]
    bpy.ops.wm.read_factory_settings(use_empty=True)
    materials.clear()
    width = 768
    height = round(width * h / w)
    setup_render(samples, width, height)
    builder(w, h, r, random.Random(room_id))
    # Daylight from the window: a soft panel just inside the opening, so the front of the room is not black.
    area((0, 0.05, h / 2), (w, h), 35, (0.9, 0.95, 1.0), (math.radians(90), 0, 0))  # local -Z turned to +Y: into the room
    cam = bpy.data.cameras.new('window')
    cam.sensor_fit = 'HORIZONTAL'
    cam.angle = 2 * math.atan((w / 2) / r)
    cam.clip_start = r - 0.01
    cam.clip_end = 3 * r
    obj = bpy.data.objects.new('window', cam)
    obj.location = (0, -r, h / 2)
    obj.rotation_euler = (math.pi / 2, 0, 0)
    bpy.context.scene.collection.objects.link(obj)
    bpy.context.scene.camera = obj
    os.makedirs(OUT, exist_ok=True)
    bpy.context.scene.render.filepath = os.path.join(OUT, room_id + '.png')
    bpy.ops.render.render(write_still=True)
    if save_blend:
        os.makedirs(save_blend, exist_ok=True)
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(save_blend, f'facade-room-{room_id}.blend'))
    print('ROOM', room_id, width, height, flush=True)
    return {'id': room_id, 'kind': kind, 'width': w, 'height': h, 'depth': r, 'file': room_id + '.png'}


def main():
    names = argument('--rooms')
    rooms = names.split(',') if names else list(ROOMS)
    samples = int(argument('--samples', '96'))
    save_blend = argument('--save-blend')
    table = []
    for room_id in rooms:
        table.append(render_room(room_id, samples, save_blend))
    index = os.path.join(OUT, 'rooms.json')
    previous = json.load(open(index)) if os.path.exists(index) else {'rooms': [], 'models': {}, 'materials': []}
    done = {r['id']: r for r in previous['rooms']}
    done.update({r['id']: r for r in table})
    order = [r for r in ROOMS if r in done]
    data = {
        'rooms': [done[r] for r in order],
        'models': {**previous.get('models', {}), **used_models},
        'materials': sorted(set(previous.get('materials', [])) | used_materials),
        'generator': 'tools/blender/facade_rooms.py',
    }
    with open(index, 'w') as f:
        json.dump(data, f, indent=1)
    print('ROOMS DONE', len(table), flush=True)


main()
