"""Contact sheet: re-import weapon GLBs side by side, print checks and render neutral previews.

    blender -b --python tools/blender/preview_weapons.py -- <out_dir> <a.glb> [b.glb ...] [--nolight] [--hilt]

Each GLB is placed along X (glTF frame: blade +Y, flats facing the camera). Renders:
  sheet_front.png   flats towards the camera (silhouette as seen in VR from the side)
  sheet_edge.png    edge-on (+X towards the camera) - shows curvature/thickness
  sheet_direct.png  only a sun + flat grey ambient, no reflections (approximates three.js without an envmap)
  sheet_hilt.png    close-up of the hilts (with --hilt)
"""
import bpy, bmesh, sys, os, math
from mathutils import Vector

argv = sys.argv[sys.argv.index('--') + 1:]
OUT = argv[0]; files = [a for a in argv[1:] if not a.startswith('--')]
HILT = '--hilt' in argv
os.makedirs(OUT, exist_ok=True)
def log(*a): print('[SHEET]', *a, flush=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
groups = []
for f in files:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=f)
    obs = [o for o in bpy.data.objects if o not in before and o.type == 'MESH']
    tris = 0; lo = Vector((1e9,) * 3); hi = Vector((-1e9,) * 3)
    for o in obs:
        me = o.data; me.calc_loop_triangles(); tris += len(me.loop_triangles)
        for v in me.vertices:
            w = o.matrix_world @ v.co; lo = Vector(map(min, lo, w)); hi = Vector(map(max, hi, w))
        bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
        nm = sum(1 for e in bm.edges if not e.is_manifold); bm.free()
        log(os.path.basename(f), 'mats', [m.name for m in me.materials], 'non-manifold', nm)
    # Blender frame: glTF +Y -> Blender +Z, glTF +Z -> Blender -Y
    log(os.path.basename(f), 'tris', tris, 'gltf min', (round(lo.x, 4), round(lo.z, 4), round(-hi.y, 4)),
        'max', (round(hi.x, 4), round(hi.z, 4), round(-lo.y, 4)), 'bytes', os.path.getsize(f))
    roots = [o for o in bpy.data.objects if o not in before and o.parent is None]
    groups.append((os.path.basename(f), roots, lo.copy(), hi.copy()))

SP = 0.26
x0 = -SP * (len(groups) - 1) / 2
for i, (n, roots, lo, hi) in enumerate(groups):
    for r in roots: r.location.x += x0 + SP * i

# label text
for i, (n, roots, lo, hi) in enumerate(groups):
    cu = bpy.data.curves.new('lbl%d' % i, 'FONT'); cu.body = n.replace('.glb', ''); cu.size = 0.028; cu.align_x = 'CENTER'
    t = bpy.data.objects.new('lbl%d' % i, cu); t.location = (x0 + SP * i, -0.05, -0.27); t.rotation_euler = (math.radians(90), 0, 0)
    sc.collection.objects.link(t)
    m = bpy.data.materials.new('lblm'); m.diffuse_color = (0.02, 0.02, 0.02, 1); cu.materials.append(m)

w = bpy.data.worlds.new('studio'); sc.world = w
try: w.use_nodes = True
except Exception: pass
bg = w.node_tree.nodes['Background']

floor = None
def studio():
    bg.inputs['Color'].default_value = (0.42, 0.43, 0.46, 1); bg.inputs['Strength'].default_value = 0.9
def area(name, loc, rot, size, energy):
    d = bpy.data.lights.new(name, 'AREA'); d.size = size[0]; d.shape = 'RECTANGLE'; d.size_y = size[1]; d.energy = energy
    o = bpy.data.objects.new(name, d); o.location = loc; o.rotation_euler = [math.radians(a) for a in rot]; sc.collection.objects.link(o); return o
L = [area('key', (-1.5, -2.2, 1.6), (50, 0, -32), (1.5, 2.5), 500), area('rim', (1.8, 1.5, 1.2), (-60, 0, 130), (0.6, 2.5), 300)]
sun_d = bpy.data.lights.new('sun', 'SUN'); sun_d.energy = 3.0; sun = bpy.data.objects.new('sun', sun_d)
sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(-30)); sc.collection.objects.link(sun)

sc.render.engine = 'CYCLES'; sc.cycles.samples = 48
try: sc.cycles.use_denoising = True
except Exception: pass
try:
    pr = bpy.context.preferences.addons['cycles'].preferences
    for t in ('OPTIX', 'CUDA'):
        try:
            pr.compute_device_type = t; pr.get_devices()
            if any(d.type == t for d in pr.devices):
                for d in pr.devices: d.use = True
                sc.cycles.device = 'GPU'; break
        except Exception: pass
except Exception as e: log('gpu', e)
sc.view_settings.view_transform = 'Standard'

cam_d = bpy.data.cameras.new('cam'); cam = bpy.data.objects.new('cam', cam_d); sc.collection.objects.link(cam); sc.camera = cam
cam_d.type = 'ORTHO'
W = SP * len(groups) + 0.1
def shot(name, loc, target, ortho, res):
    cam.location = loc; d = Vector(target) - Vector(loc); cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    cam_d.ortho_scale = ortho; sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.filepath = os.path.join(OUT, name + '.png'); bpy.ops.render.render(write_still=True); log('rendered', name)

zc = 0.42
ortho = max(W, 1.5)
rx = int(1800 * min(1.0, W / ortho) if W >= ortho else 1800 * W / ortho)
studio(); sun.hide_render = True
shot('sheet_front', (0, -4, zc), (0, 0, zc), ortho, (1800, int(1800 * 1.5 / ortho)) if W > 1.5 else (int(1200 * W / 1.5), 1200))
# edge view: rotate each weapon 90 deg about its blade axis so the +X edge faces the camera
for i, (n, roots, lo, hi) in enumerate(groups):
    for r in roots: r.rotation_mode = 'XYZ'; r.rotation_euler.z += math.radians(90)
shot('sheet_edge', (0, -4, zc), (0, 0, zc), ortho, (1800, int(1800 * 1.5 / ortho)) if W > 1.5 else (int(1200 * W / 1.5), 1200))
for i, (n, roots, lo, hi) in enumerate(groups):
    for r in roots: r.rotation_euler.z -= math.radians(90)
# direct-light-only look (three.js without environment map: dark grey ambient + one directional light)
for o in L: o.hide_render = True
sun.hide_render = False
bg.inputs['Color'].default_value = (1, 1, 1, 1); bg.inputs['Strength'].default_value = 0.0
amb = bpy.data.lights.new('amb', 'SUN'); amb.energy = 0.6; ao = bpy.data.objects.new('amb', amb); ao.rotation_euler = (math.radians(-90), 0, 0); sc.collection.objects.link(ao)
shot('sheet_direct', (0, -4, zc), (0, 0, zc), ortho, (1800, int(1800 * 1.5 / ortho)) if W > 1.5 else (int(1200 * W / 1.5), 1200))
if HILT:
    ao.hide_render = True; sun.hide_render = True
    for o in L: o.hide_render = False
    studio()
    # hilts from a 3/4 angle, ortho, vertical span 0.34 m around the grip
    shot('sheet_hilt', (1.2, -4, 0.35), (0, 0, 0.0), W, (1800, int(1800 * 0.34 / W)))
log('DONE')
