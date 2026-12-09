"""carkit no-clipping check: every vertex of the cabin, engine bay and boot tub must lie inside the closed body
(panels, glass, closures shut). The segment from a reference point inside each compartment (the cabin's middle, the
bay's, the boot's) to every vertex must not cross the shell: a crossing means the vertex pokes out through it (a plain
"does a ray escape" test also fires on rays that slip out through a 4 mm shut-line gap). Also reports vertices within
3 mm of the shell (a z-fight risk). Exit code 1 when anything clips.

  blender --factory-startup -b --python scripts/carkit_clipcheck.py -- --vehicle linden_saloon [--quality game0]
          [--variant NAME] [--cabin-ref x,y,z]

Also checked: a front luggage tub (hp front_tub, from its middle) and the wheel-arch liners (hp liners, each from its
wheel centre). --cabin-ref moves the cabin's reference point (default 0, .25, .75: the P1 compact's cabin) for a
cabin elsewhere (a low two-seater's). --variant picks a design direction of a seed that holds several.

The design is rebuilt from vehicles/<id>/seed.py into a temporary .blend (the vehicle's design.blend is not touched).
"""
import argparse
import os
import sys
import tempfile
import time

HERE = os.path.dirname(os.path.abspath(__file__))
GS = os.path.dirname(HERE)
sys.path.insert(0, HERE)
ap = argparse.ArgumentParser()
ap.add_argument('--vehicle', default='p1_sedan')
ap.add_argument('--quality', default='game0')
ap.add_argument('--variant', default='', help='design direction for seeds that hold several (CARKIT_VARIANT)')
ap.add_argument('--cabin-ref', default='0,.25,.75', help='the cabin reference point x,y,z')
a = ap.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
VEH = a.vehicle

import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402
from mathutils.bvhtree import BVHTree  # noqa: E402
import importlib.util  # noqa: E402
from carkit import car  # noqa: E402
from carkit.design import write_design_blend, load_design_blend  # noqa: E402

t0 = time.time()
if a.variant:
    os.environ['CARKIT_VARIANT'] = a.variant
spec = importlib.util.spec_from_file_location('vehicle_seed', os.path.join(GS, 'vehicles', VEH, 'seed.py'))
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)
dpath = os.path.join(tempfile.mkdtemp(prefix='carkit_clip_'), '%s_design.blend' % VEH)
write_design_blend(mod.SEED, dpath)
bpy.ops.wm.read_factory_settings(use_empty=True)
D, _ = load_design_blend(dpath)
out = car.build(D, 'full', a.quality)
print('BUILT %.1fs' % (time.time() - t0))
bpy.context.view_layer.update()
dg = bpy.context.evaluated_depsgraph_get()
inside = out['interior']
KEYS = ('interior', 'engine', 'tub', 'front_tub', 'liners')
roots = [inside[k] for k in KEYS if inside.get(k) is not None]


def under(o, r):
    while o is not None:
        if o == r:
            return True
        o = o.parent
    return False


TRI_OWNER = []                                                  # (first triangle, object name): names the part hit


def tri_soup(objs):
    V, T = [], []
    off = 0
    for o in objs:
        TRI_OWNER.append((len(T), o.name))
        oe = o.evaluated_get(dg)
        me = oe.to_mesh()
        me.calc_loop_triangles()
        mw = o.matrix_world
        vs = [mw @ v.co for v in me.vertices]
        V += [tuple(v) for v in vs]
        T += [tuple(off + i for i in t.vertices) for t in me.loop_triangles]
        off += len(vs)
        oe.to_mesh_clear()
    return V, T


inner = [o for o in bpy.data.objects if o.type == 'MESH' and not o.hide_render and any(under(o, r) for r in roots)]
skip = ('Wheel_', 'Tire_', 'Steer_', 'Rim_', 'Hub_', 'Disc_', 'Caliper', '_proto')
shell = [o for o in bpy.data.objects if o.type == 'MESH' and not o.hide_render and o not in inner
         and not any(s in o.name for s in skip)]
SV, ST = tri_soup(shell)
bvh = BVHTree.FromPolygons(SV, ST)
print('SHELL objects %d tris %d; INNER objects %d' % (len(shell), len(ST), len(inner)))
bad = {}
near = {}
hp = D.props['platform_hardpoints']
by0, by1 = hp.get('engine_bay', (-2.13, -1.01))[:2]          # (carkit.interior's defaults)
tt = hp.get('trunk_tub', (1.76, 2.22, .55, 1.01))
REF = {'interior': Vector([float(v) for v in a.cabin_ref.split(',')]), 'engine': Vector((0, (by0 + by1) / 2, .60)),
       'tub': Vector((0, (tt[0] + tt[1]) / 2, (tt[2] + tt[3]) / 2))}
ft = hp.get('front_tub')
if ft:
    REF['front_tub'] = Vector((0, (ft[0] + ft[1]) / 2, (ft[2] + ft[3]) / 2))
for o in inner:
    if o.name.startswith('ArchLiner_'):
        # a liner from its own wheel centre (the arch's centre height, lowered with the body)
        x, y, _ = hp['wheel_centres'][o.name.split('_')[-1]]
        ref = Vector((x, y, hp['arch']['zc'] - hp.get('body_drop', 0.)))
    else:
        ref = next(REF[k] for k in KEYS if inside.get(k) is not None and under(o, inside[k]))
    oe = o.evaluated_get(dg)
    me = oe.to_mesh()
    mw = o.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    oe.to_mesh_clear()
    nb = 0
    nn = 0
    worst = None
    for p in pts:
        d = p - ref
        L = d.length
        if L > 1e-4:
            hit = bvh.ray_cast(ref, d.normalized(), L - 1e-4)
            if hit[0] is not None:
                nb += 1
                depth = L - (hit[0] - ref).length
                if worst is None or depth > worst[0]:
                    owner = [nm for t0_, nm in TRI_OWNER if t0_ <= hit[2]][-1]
                    worst = (depth, p.copy(), hit[0].copy(), owner)
        f = bvh.find_nearest(p, .003)
        if f[0] is not None:
            nn += 1
    if nb:
        bad[o.name] = (nb, len(pts), worst)
    if nn:
        near[o.name] = (nn, len(pts))
for k, (nb, n, w) in sorted(bad.items()):
    print('CLIP %-28s %4d/%-5d up to %.1f mm through the shell at (%.3f, %.3f, %.3f) [%s]'
          % (k, nb, n, w[0] * 1000, w[1].x, w[1].y, w[1].z, w[3]))
for k, (nn, n) in sorted(near.items()):
    print('NEAR %-28s %4d/%-5d within 3 mm of the shell' % (k, nn, n))
print('CLIPCHECK %s: %d objects clip, %d touch' % ('FAIL' if bad else 'PASS', len(bad), len(near)))
sys.exit(1 if bad else 0)
