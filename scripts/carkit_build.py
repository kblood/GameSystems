"""carkit runner: build one vehicle from its design .blend and render the fixed view sheet.

  blender --factory-startup -b --python scripts/carkit_build.py -- --vehicle p1_sedan [--reseed] [--variant NAME]
          [--stage clay|cut|full] [--views front34,side,rear34] [--zebra] [--quick] [--out DIR]
          [--samples N] [--res 1600x1000] [--paint r,g,b] [--save path.blend] [--export [--lods 0,1,2]]

--reseed rewrites vehicles/<id>/design.blend from vehicles/<id>/seed.py first (overwrites viewport edits).
--variant picks one design direction of a seed that holds several (the seed reads CARKIT_VARIANT); use it with
--reseed while design directions are compared, and --tag to keep their renders apart.
The design property 'look' sets the review renders: {'view_scale': the fixed cameras pulled back for a longer car,
'paint': [r, g, b] render paint, 'paint_rough', 'paint_metal'} (render only; the runtime finishes come from the game).
"""
import argparse
import importlib.util
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)

import bpy  # noqa: E402

from carkit import base as K  # noqa: E402
from carkit import look  # noqa: E402
from carkit import car  # noqa: E402
from carkit import closures  # noqa: E402
from carkit.design import write_design_blend, load_design_blend  # noqa: E402


def args():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--vehicle', default='p1_sedan')
    ap.add_argument('--reseed', action='store_true')
    ap.add_argument('--variant', default='', help='design direction for seeds that hold several (CARKIT_VARIANT)')
    ap.add_argument('--stage', default='clay')
    ap.add_argument('--views', default='front34,side,rear34')
    ap.add_argument('--zebra', action='store_true')
    ap.add_argument('--zebra-views', default='')
    ap.add_argument('--clay', action='store_true', help='render the body in clay instead of paint')
    ap.add_argument('--paint', default='', help='studio paint colour "r,g,b" (linear) for the render sheet only')
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--out', default=os.path.join(ROOT, 'renders', 'carkit'))
    ap.add_argument('--samples', type=int, default=0)
    ap.add_argument('--res', default='')
    ap.add_argument('--save', default='')
    ap.add_argument('--tag', default='')
    ap.add_argument('--cpu', action='store_true', help='render on the CPU (no GPU lock needed; slow, for debugging)')
    ap.add_argument('--open-views', default='', help='views rendered again with every closure open (stage full)')
    ap.add_argument('--export', action='store_true', help='write the runtime GLBs (LOD0-2) and sidecars to export/')
    ap.add_argument('--lods', default='0,1,2')
    return ap.parse_args(argv)


def load_seed(vdir):
    spec = importlib.util.spec_from_file_location('vehicle_seed', os.path.join(vdir, 'seed.py'))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod.SEED


def main():
    a = args()
    t0 = time.time()
    if a.variant:
        os.environ['CARKIT_VARIANT'] = a.variant
    vdir = os.path.join(ROOT, 'vehicles', a.vehicle)
    dpath = os.path.join(vdir, 'design.blend')
    if a.reseed or not os.path.exists(dpath):
        write_design_blend(load_seed(vdir), dpath)
        print('RESEEDED', dpath)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    D, _ = load_design_blend(dpath)
    print('DESIGN lines=%d graphics=%d' % (len(D.lines), len(D.graphics)))
    if a.export:
        from carkit import export
        stats = export.export_vehicle(D, ROOT, [int(v) for v in a.lods.split(',') if v])
        print('EXPORTED', stats)
        if not a.views:
            print('DONE %.1fs' % (time.time() - t0))
            return
        bpy.ops.wm.read_factory_settings(use_empty=True)
        K.reset_caches()
        D, _ = load_design_blend(dpath)
    lk = D.props.get('look') or {}
    paint = look.clay_material() if a.clay else None
    pc = [float(v) for v in a.paint.split(',')] if a.paint else lk.get('paint')
    if pc and not a.clay:
        # the render sheet's paint colour (--paint, else the design's look.paint; a look review in the class's
        # colours); the exported Paint slot keeps its name and the runtime recolours it
        paint = K.material('Paint', tuple(pc), rough=lk.get('paint_rough', .40), metal=lk.get('paint_metal', .48),
                           coat=1., coat_rough=.04)
    scale = float(lk.get('view_scale', 1.))
    out = car.build(D, a.stage, 'quick' if a.quick else 'lod0', paint=paint)
    shell = out['shell']
    print('SHELL verts=%d faces=%d (%.1fs)' % (len(shell.data.vertices), len(shell.data.polygons), time.time() - t0))
    if a.save:
        bpy.ops.wm.save_as_mainfile(filepath=a.save)
    res = tuple(int(v) for v in a.res.split('x')) if a.res else ((1200, 750) if a.quick else (1920, 1200))
    samples = a.samples or (48 if a.quick else 256)
    K.setup_render(samples, res)
    if a.cpu:
        bpy.context.scene.cycles.device = 'CPU'
    K.studio()
    tag = ('_' + a.tag) if a.tag else ''
    os.makedirs(a.out, exist_ok=True)
    views = [v for v in a.views.split(',') if v]
    for v in views:
        look.set_view(v, scale=scale)
        K.render(os.path.join(a.out, '%s_%s%s.png' % (a.vehicle, v, tag)))
    open_views = [v for v in a.open_views.split(',') if v]
    if open_views and out.get('pivots'):
        closures.set_open(True)
        for v in open_views:
            look.set_view(v, scale=scale)
            K.render(os.path.join(a.out, '%s_%s_open%s.png' % (a.vehicle, v, tag)))
        closures.set_open(False)
    if a.zebra:
        sc = bpy.context.scene
        sc.world = look.zebra_world()
        sc.cycles.samples = 24
        sc.cycles.use_denoising = False
        for o in K.STUDIO['col'].objects:
            o.hide_render = o.type != 'CAMERA'
        zm = look.zebra_material()
        saved = look.override_materials(out['body_objs'], zm)
        for o in bpy.data.objects:
            if o.type == 'MESH' and o not in out['body_objs'] and o.name not in K.STUDIO['col'].objects:
                o.hide_render = True
        for v in [v for v in (a.zebra_views or a.views).split(',') if v]:
            look.set_view(v, scale=scale)
            K.render(os.path.join(a.out, '%s_zebra_%s%s.png' % (a.vehicle, v, tag)))
        look.restore_materials(saved)
    print('DONE %.1fs' % (time.time() - t0))


main()
