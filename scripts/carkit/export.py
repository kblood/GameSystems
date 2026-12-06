"""carkit export: the runtime GLBs (LOD0-2) and the vehicle sidecars of one carkit vehicle.

Each LOD is a fresh build of the design at its own surface density (car.build quality 'lod0' / 'lod1' / 'lod2'), so
the body is re-evaluated, never decimated; LOD2 also drops the cabin, the engine bay and the lamp internals, and only
then does a per-object decimate bring a tier down to its budget. The scene then goes through the runtime contract:

- nodes: Door_FL/FR/RL/RR, Hood, Trunk, FuelFlap (pivots with the v2 keys), Bumper_Front / Bumper_Rear (at their
  mount centre, for damage-rigs.js), Glass_Windshield / Glass_Rear / Glass_Quarter_* / Glass_Door_*, Wheel_* under
  Steer_*, Cargo, and the Lamp_* channel nodes of visuals.js (only emitters under them);
- every other mesh of a rigid group joins into one '<group>_Mesh'; lamp objects stay one mesh per island and side;
- lamp covers (Lamp_Lens_Clear / _Red, Lamp_Projector_Lens) leave transmission for an alpha-blended cover (opacity
  .1-.3, roughness .05, metal 0; no KHR_materials_transmission); emitters carry their emission colour at strength 1
  and visuals.js starts the cloned channel ones at intensity 0;
- no uv1 is authored yet: the runtime's generateBoxUV1 builds the wear atlas at load (vehicle_materials.md).

  blender -b --python scripts/carkit_build.py -- --vehicle p1_sedan --stage full --views '' --export [--lods 0,1,2]
"""
import json
import math
import os
import struct

import bpy
from mathutils import Vector

from . import base as K
from . import car

LOD_QUALITY = {0: 'lod0', 1: 'lod1', 2: 'lod2'}
LOD_BUDGET = {0: None, 1: 60000, 2: 9000}
# lamp meshes (thin light-guide sweeps, LED blades, the unit tubs) go down by a fixed ratio first: left whole they
# alone are 27k triangles, three times the LOD2 budget, and the uniform pass would then crush the body to fit
LAMP_RATIO = {1: .5, 2: .08}
# kept as their own meshes when a rigid group is joined
PROTECT = ('Lamp_', 'Glass_', 'Tire_', 'Bumper_')
# only worth drawing up close: dropped from LOD2 (its glass is opaque dark, hiding the cabin)
LOD2_DROP = ('Interior', 'Seat_', 'Wheel_Steering', 'Pedal', 'Dash', 'Console', 'Parcel_Shelf', 'Sill_Tread',
             'BPillar_Trim', 'Engine', 'Trunk_Tub', 'Wiper_', 'Grille_', 'Intake_Backing', 'Underbody',
             'Hood_Inner', 'Trunk_Inner', 'Door_FL_Inner', 'Door_FR_Inner', 'Door_RL_Inner', 'Door_RR_Inner',
             'Steer_FL_BrakeCaliper', 'Steer_FR_BrakeCaliper', 'Steer_RL_BrakeCaliper', 'Steer_RR_BrakeCaliper',
             'Wheel_FL_BrakeDisc', 'Wheel_FR_BrakeDisc', 'Wheel_RL_BrakeDisc', 'Wheel_RR_BrakeDisc')
# lamp internals dropped from LOD2 (lens, emitters and the housing back stay)
LOD2_LAMP_DROP = ('_P0', '_P1', '_P2', '_P3', 'Channel', 'IndReflector', 'Chrome', 'Cup')
RENAME = {'Glass_Backlight': 'Glass_Rear'}
COVERS = {'Lamp_Lens_Clear': .16, 'Lamp_Lens_Red': .30, 'Lamp_Projector_Lens': .12}


def hierarchy(o):
    out = [o]
    for c in o.children:
        out += hierarchy(c)
    return out


def gl(p):
    """Blender (x, y, z) -> glTF (x, z, -y)."""
    return [round(float(p[0]), 4), round(float(p[2]), 4), round(float(-p[1]), 4)]


def runtime_materials():
    """Turn the render materials into what the runtime reads from a GLB."""
    for m in bpy.data.materials:
        if not m.use_nodes:
            continue
        p = K.principled(m)
        if p is None:
            continue
        if m.name in COVERS:
            p.inputs['Transmission Weight'].default_value = 0.
            p.inputs['Roughness'].default_value = .05
            p.inputs['Metallic'].default_value = 0.
            p.inputs['Alpha'].default_value = COVERS[m.name]
            m.surface_render_method = 'BLENDED'
        elif m.name.startswith('Glass_'):
            p.inputs['Transmission Weight'].default_value = 0.
            p.inputs['Alpha'].default_value = .62
            m.surface_render_method = 'BLENDED'
        elif m.name.startswith('Lamp_LED_'):
            p.inputs['Emission Strength'].default_value = 1.
        if p.inputs['Coat Weight'].default_value > 0 and not m.name.startswith('Paint'):
            p.inputs['Coat Weight'].default_value = 0.


def make_node(name, members, parent):
    """An empty at the members' bounding-box centre, holding them (world placement kept)."""
    lo, hi = Vector((1e9,) * 3), Vector((-1e9,) * 3)
    for o in members:
        for c in o.bound_box:
            w = o.matrix_world @ Vector(c)
            lo = Vector(map(min, lo, w))
            hi = Vector(map(max, hi, w))
    n = K.empty(name, tuple((lo + hi) / 2), parent)
    for o in members:
        K.set_parent_keep(o, n)
    return n


def evaluated_tris(objs):
    dg = bpy.context.evaluated_depsgraph_get()
    t = 0
    for o in objs:
        if o.type == 'MESH':
            ev = o.evaluated_get(dg)
            me = ev.to_mesh()
            me.calc_loop_triangles()
            t += len(me.loop_triangles)
            ev.to_mesh_clear()
    return t


# the share of the budget a part keeps relative to the rest: the body panels make the silhouette and the highlights
# at LOD distance; wheel spokes, tyre treads, the cabin and the underside read as dark blobs there
WEIGHTS = (('Body', 2.5), ('Door_', 2.5), ('Hood', 2.5), ('Trunk', 2.5), ('Bumper_', 2.5), ('FuelFlap', 1.5),
           ('Glass_', 1.5), ('Wheel_', .45), ('Tire_', .45), ('Steer_', .45), ('Interior', .6), ('Underbody', .5))


def weight(name):
    return next((w for k, w in WEIGHTS if name.startswith(k)), 1.)


def decimate(o, ratio):
    d = o.modifiers.new('lod', 'DECIMATE')
    d.decimate_type = 'COLLAPSE'
    d.ratio = ratio
    d.use_collapse_triangulate = True
    K.apply_mods(o)


def prepare(out, lod):
    """Bring a freshly built car into the runtime contract. Returns the root."""
    root, body = out['root'], out['body']
    bpy.context.scene.frame_set(1)
    root['vehicle_schema'] = 2
    for o in list(bpy.data.objects):
        if o.name in RENAME:
            o.name = RENAME[o.name]
            if o.type == 'MESH':
                o.data.name = o.name
    # bumpers: their own node at the mount centre (damage-rigs.js sags and drops them about it)
    for old, new in (('Bumper_F', 'Bumper_Front'), ('Bumper_R', 'Bumper_Rear')):
        o = bpy.data.objects.get(old)
        if o is not None:
            o.name = o.data.name = new + '_Mesh'
            make_node(new, [o], body)
    for o in hierarchy(root):
        if o.type in ('CURVE', 'FONT'):
            with bpy.context.temp_override(active_object=o, object=o, selected_editable_objects=[o],
                                           selected_objects=[o]):
                bpy.ops.object.convert(target='MESH')
    for o in hierarchy(root):
        if o.type == 'MESH' and o.modifiers:
            K.apply_mods(o)
    if lod == 2:
        drop = [o.name for o in hierarchy(root) if o.name.startswith(LOD2_DROP)
                or (o.name.startswith('Lamp_') and any(k in o.name for k in LOD2_LAMP_DROP))]
        for name in drop:
            o = bpy.data.objects.get(name)      # gone already when an ancestor was dropped
            if o is not None:
                for c in hierarchy(o)[::-1]:
                    bpy.data.objects.remove(c, do_unlink=True)
        glass = K.material('Glass_Dark', (.015, .017, .02), .04)
        for o in hierarchy(root):
            if o.type == 'MESH':
                for i, m in enumerate(o.data.materials):
                    if m and m.name.startswith('Glass_') and m.name != 'Glass_Dark':
                        o.data.materials[i] = glass
    runtime_materials()
    target = LOD_BUDGET[lod]
    meshes = [o for o in hierarchy(root) if o.type == 'MESH']
    if target:
        for o in meshes:
            if o.data.users > 1:
                o.data = o.data.copy()
            if o.data.has_custom_normals:
                with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o],
                                               selected_editable_objects=[o]):
                    bpy.ops.mesh.customdata_custom_splitnormals_clear()
        for o in meshes:
            t = evaluated_tris([o]) if o.name.startswith('Lamp_') else 0
            if t > 40:
                decimate(o, max(LAMP_RATIO[lod], 40 / t))
        floor = 300 if lod == 1 else 60
        for _ in range(10):
            tris = {o.name: evaluated_tris([o]) for o in meshes}
            total = sum(tris.values())
            if total <= target:
                break
            big = [o for o in meshes if tris[o.name] > floor and not o.name.startswith('Lamp_')]
            small = total - sum(tris[o.name] for o in big)
            w = {o.name: weight(o.name) for o in big}

            def kept(r):
                return small + sum(tris[o.name] * min(1., r * w[o.name]) for o in big)
            lo, hi = 0., 1. / min(w.values(), default=1.)
            for _ in range(40):         # the base ratio r whose weighted ratios meet the budget
                lo, hi = (lo, (lo + hi) / 2) if kept((lo + hi) / 2) > target * .97 else ((lo + hi) / 2, hi)
            for o in big:
                ratio = max(min(1., lo * w[o.name]), floor / tris[o.name], .03)
                if ratio < .98:
                    decimate(o, ratio)
        for o in meshes:
            o.data.set_sharp_from_angle(angle=math.radians(38))
    # one mesh per rigid group (each empty); protected parts and the lamp channel nodes stay separate
    for g in [o for o in hierarchy(root) if o.type == 'EMPTY' and not o.name.startswith('Lamp')]:
        kids = [c for c in g.children if c.type == 'MESH' and not c.name.startswith(PROTECT)
                and c.data.users == 1]
        for k in kids:
            for gc in list(k.children):
                K.set_parent_keep(gc, g)
        if len(kids) > 1:
            with bpy.context.temp_override(active_object=kids[0], object=kids[0], selected_editable_objects=kids,
                                           selected_objects=kids):
                bpy.ops.object.join()
        if kids:
            k = kids[0]
            k.name = k.data.name = g.name + '_Mesh'
            with bpy.context.temp_override(active_object=k, object=k, selected_editable_objects=[k],
                                           selected_objects=[k]):
                bpy.ops.object.material_slot_remove_unused()
    return root


def export_glb(root, path):
    bpy.ops.object.select_all(action='DESELECT')
    for o in hierarchy(root):
        o.hide_set(False)
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_apply=True,
                              export_extras=True, export_animations=True, export_animation_mode='ACTIONS',
                              export_cameras=False, export_lights=False, export_yup=True,
                              export_materials='EXPORT', export_frame_range=False)


def gltf_stats(path):
    b = open(path, 'rb').read()
    n = struct.unpack('<I', b[12:16])[0]
    g = json.loads(b[20:20 + n])
    mesh_tris = []
    for m in g['meshes']:
        t = 0
        for pr in m['primitives']:
            acc = pr['indices'] if 'indices' in pr else pr['attributes']['POSITION']
            t += g['accessors'][acc]['count'] // 3
        mesh_tris.append(t)
    tris = sum(mesh_tris[nd['mesh']] for nd in g['nodes'] if 'mesh' in nd)
    return {'triangles': tris, 'materials': len(g.get('materials', [])), 'textures': len(g.get('images', [])),
            'animations': sorted(a['name'] for a in g.get('animations', [])), 'bytes': len(b)}


def dims(root):
    lo, hi = Vector((1e9,) * 3), Vector((-1e9,) * 3)
    for o in hierarchy(root):
        if o.type == 'MESH' and not o.hide_render:
            for c in o.bound_box:
                w = o.matrix_world @ Vector(c)
                lo = Vector(map(min, lo, w))
                hi = Vector(map(max, hi, w))
    return lo, hi


def parts_json(root, seconds=None):
    seconds = seconds or {'door': .75, 'hood': .9, 'trunk': .9, 'fuel_flap': .4}
    out = {}
    for o in hierarchy(root):
        key = o.get('vehicle_part') if o.type == 'EMPTY' else None
        if not key:
            continue
        kind = 'door' if key.startswith('door_') else key
        w = o.matrix_world.translation
        side = {'hood': 'front', 'trunk': 'rear'}.get(kind) or ('left' if w.x < 0 else 'right')
        out[key] = {'node': o.name, 'kind': kind, 'side': side, 'pivot': gl(w),
                    'axis': [0, 1, 0] if o['hinge_axis_blender'] == 'Z' else [1, 0, 0],
                    'openAngleRad': round(float(o['open_angle_rad']), 4), 'openSeconds': seconds.get(kind, .75),
                    'lockable': kind in ('door', 'trunk')}
    return dict(sorted(out.items()))


def sidecars(D, root, spec):
    """vehicle.json (schema 2) and seats.json from the LOD0 scene. spec: the seed's props['runtime']."""
    P = D.props
    hp = P['platform_hardpoints']
    lo, hi = dims(root)
    size = [round(hi.x - lo.x, 3), round(hi.z - lo.z, 3), round(hi.y - lo.y, 3)]
    seats = []
    for sid, p in spec['seats'].items():
        s = -1 if p[0] < 0 else 1
        rear = sid.startswith('rear')
        z = round(-spec['door_y'][1 if rear else 0], 3)
        row = {'id': sid, 'door': 'door_%s%s' % ('r' if rear else 'f', 'l' if s < 0 else 'r'),
               'position': gl(p), 'quaternion': [0, 0, 0, 1],
               'entry': [round(s * (size[0] / 2 + .40), 3), 0, z], 'exit': [round(s * (size[0] / 2 + .75), 3), 0, z]}
        seats.append(row)
    cargo = spec['cargo']
    dyn = dict(spec['dynamics'])
    dyn.update({'wheelbaseM': hp['wheelbase'], 'trackM': round((hp['track_f'] + hp['track_r']) / 2, 3),
                'radiusM': round(float(hp['wheel_centres']['FL'][2]), 4),
                'chassisSizeM': [round(size[0] - .16, 3), .92, round(size[2] - .12, 3)],
                'chassisOffsetM': [0, .70, round(-(hi.y + lo.y) / 2, 3)]})
    vehicle = {
        'asset': P['vehicle_id'], 'schema': 2, 'name': spec['name'],
        'dimensionsM': size, 'forward': [0, 0, 1], 'up': [0, 1, 0],
        'wheelRadiusM': dyn['radiusM'], 'wheelbaseM': hp['wheelbase'],
        'parts': parts_json(root),
        'cargo': {'node': 'Cargo', 'part': 'trunk', 'sizeM': cargo['sizeM'], 'offsetM': [0, round(cargo['sizeM'][1] / 2, 3), 0],
                  'capacityL': int(cargo['sizeM'][0] * cargo['sizeM'][1] * cargo['sizeM'][2] * 1000 * .92),
                  'accessFraction': .6, 'maxItemM': cargo['maxItemM']},
        'fuel': spec['fuel'], 'battery': spec['battery'],
        'dynamics': dyn,
    }
    return vehicle, {'schema': 'gamesystems.vehicle-seats.v1', 'seats': seats}


def export_vehicle(D, root_dir, lods=(0, 1, 2), build_args=None):
    """Build and export every LOD of design D; write the sidecars and the catalog entry. Returns the stats."""
    from .design import load_design_blend  # noqa: F401  (D is already loaded by the caller)
    P = D.props
    asset = P['vehicle_id']
    spec = P['runtime']
    edir = os.path.join(root_dir, 'export', 'vehicles')
    os.makedirs(edir, exist_ok=True)
    stats, sidecar = {}, None
    for lod in lods:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        K.reset_caches()
        out = car.build(D, 'full', LOD_QUALITY[lod], **(build_args or {}))
        root = prepare(out, lod)
        if lod == 0:
            sidecar = sidecars(D, root, spec)
        fn = asset + ('_lod%d' % lod if lod else '') + '.glb'
        path = os.path.join(edir, fn)
        export_glb(root, path)
        stats[str(lod)] = gltf_stats(path)
        print('EXPORT LOD', lod, path, json.dumps(stats[str(lod)]))
    vpath = os.path.join(edir, asset + '.vehicle.json')
    lod_stats = {k: {kk: v[kk] for kk in ('triangles', 'materials', 'textures')} for k, v in stats.items()}
    if os.path.exists(vpath):
        old = json.load(open(vpath, encoding='utf-8'))
        for k, v in old.get('lodStats', {}).items():
            lod_stats.setdefault(k, v)
        if sidecar is None:
            sidecar = (old, json.load(open(os.path.join(edir, asset + '.seats.json'), encoding='utf-8')))
    vehicle, seats = sidecar
    vehicle.update({
        'source': 'vehicles/%s/design.blend' % asset,
        'model': 'export/vehicles/%s.glb' % asset,
        'lods': ['export/vehicles/%s.glb' % asset, 'export/vehicles/%s_lod1.glb' % asset,
                 'export/vehicles/%s_lod2.glb' % asset],
        'lodStats': dict(sorted(lod_stats.items())),
        'materialNotes': 'Single tintable Paint. Lamp covers are alpha-blended (no transmission); emitters carry their '
                         'colour at strength 1 under the Lamp_* channel nodes (DRL is always on, not a channel). No '
                         'authored uv1: the runtime generates the wear atlas. LOD2 glass is opaque dark (no cabin).',
        'license': 'MIT - original geometry and materials generated by scripts/carkit from vehicles/%s' % asset,
    })
    with open(vpath, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(vehicle, f, indent=2)
    with open(os.path.join(edir, asset + '.seats.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(seats, f, indent=2)
    catalog(root_dir, asset, spec)
    return stats


def catalog(root_dir, asset, spec):
    """Read-modify-write of only this asset's catalog entry (sibling generators edit theirs)."""
    cat_path = os.path.join(root_dir, 'catalog.json')
    raw = open(cat_path, encoding='utf-8', newline='').read()
    cat = json.loads(raw)
    entry = {'id': asset, 'family': 'vehicle', 'kind': 'car', 'file': 'export/vehicles/%s.glb' % asset,
             'lod1': 'export/vehicles/%s_lod1.glb' % asset, 'lod2': 'export/vehicles/%s_lod2.glb' % asset,
             'vehicle': 'export/vehicles/%s.vehicle.json' % asset, 'seats': 'export/vehicles/%s.seats.json' % asset,
             'source': 'vehicles/%s/design.blend' % asset, 'script': 'scripts/carkit_build.py',
             'desc': spec['desc'], 'license': 'MIT'}
    assets = cat['assets']
    idx = next((i for i, a in enumerate(assets) if a.get('id') == asset), None)
    if idx is None:
        assets.append(entry)
    else:
        assets[idx] = entry
    out = json.dumps(cat, indent=2) + ('\n' if raw.endswith('\n') else '')
    if '\r\n' in raw:
        out = out.replace('\n', '\r\n')
    with open(cat_path, 'w', encoding='utf-8', newline='') as f:
        f.write(out)
