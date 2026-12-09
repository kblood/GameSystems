"""carkit export: the runtime GLBs (LOD0-2) and the vehicle sidecars of one carkit vehicle.

Each LOD is a fresh build of the design at its own surface density (car.build quality 'lod0' / 'lod1' / 'lod2'), so
the body is re-evaluated, never decimated; LOD2 also drops the cabin, the engine bay and the lamp internals, and only
then does a per-object decimate bring a tier down to its budget. The scene then goes through the runtime contract:

- nodes: Door_FL/FR/RL/RR, Hood, Trunk, FuelFlap (pivots with the v2 keys), Bumper_Front / Bumper_Rear (at their
  mount centre, for damage-rigs.js), Glass_Windshield / Glass_Rear / Glass_Quarter_* / Glass_Door_*, Wheel_* under
  Steer_*, Cargo, and the Lamp_* channel nodes of visuals.js (emitters under them, and the chrome of a reflector
  bowl a seed lights with the low beam: the runtime lights a channel's non-emissive materials in their own colour);
  at LOD0 also Seat_<id> under Body and the hidden CargoVolume under Cargo (runtime_markers);
- every other mesh of a rigid group joins into one '<group>_Mesh'; lamp objects stay one mesh per island and side;
- lamp covers (Lamp_Lens_Clear / _Red, Lamp_Projector_Lens) leave transmission for an alpha-blended cover (opacity
  .1-.3, roughness .05, metal 0; no KHR_materials_transmission); emitters carry their emission colour at strength 1
  and visuals.js starts the cloned channel ones at intensity 0;
- an authored uv1 (TEXCOORD_1) on every mesh that takes paint or trim wear: one atlas per LOD file, charts split at
  the panel gaps (each panel is its own mesh island) and where the surface turns (angle-limited projection), every
  chart at one metric texel density, packed with gutters (the vehicle-materials uv1.js contract: overlap < 2 % at
  512^2, density CV <= .35, >= 30 % coverage). TEXCOORD_0 stays a placeholder.

  blender -b --python scripts/carkit_build.py -- --vehicle p1_sedan --stage full --views '' --export [--lods 0,1,2]
"""
import json
import math
import os
import re
import struct

import bpy
from mathutils import Vector

from . import base as K
from . import car

# LOD0 is built a step coarser than the review renders ('lod0'): the runtime's crumple deformer sizes its dents by
# the vertex spacing, and 82k paint triangles made them a third smaller than on the other cars
LOD_QUALITY = {0: 'game0', 1: 'lod1', 2: 'lod2'}
# triangle budgets (M0 notes, "Triangle budget"): LOD1 and LOD2 are the car class's (vehicle-spec classes.json);
# LOD0 is 100k, not the class's 160k: it is the near traffic car as well as the player's, and with lamps and
# wheels left whole it came to 240k, and several of them within 18 m halved the frame rate on HIGH and MEDIUM
LOD_BUDGET = {0: 100000, 1: 45000, 2: 8000}
# groups (GROUPS below) a tier keeps whole, custom normals and all: at LOD0 the painted panels and the glass carry the
# silhouette, the panel gaps and the highlights, and the budget comes out of the lamps, wheels, trim and cabin
KEEP_WHOLE = {0: ('paint', 'glass'), 1: (), 2: ()}
# lamp meshes (thin light-guide sweeps, LED blades, the unit tubs) go down by a fixed ratio first: left whole they
# alone are 27k triangles, three times the LOD2 budget, and the uniform pass would then crush the body to fit
LAMP_RATIO = {0: .5, 1: .5, 2: .08}
# ... and at most this share of the tier's budget: the lens grid (lens_grid) took the lamps to 50k triangles, and at
# a fixed ratio they kept 25k of LOD1's 60k, crushing the painted body from 21.8k to 6.5k triangles
LAMP_SHARE = {0: .105, 1: .18, 2: .25}
# the other groups' caps per tier (triangles; GROUPS below). The painted panels and the glass take what is left of
# the budget (LOD0 keeps them whole). One weighted pass over the whole car took every wheel part down to the
# 300-triangle floor (a 6k wheelset, polygonal tyres) while the door inners kept 2.5 times the base ratio
GROUP_BUDGET = {0: {'wheels': 17000, 'cabin': 5500, 'trim': 10500},
                1: {'wheels': 6000, 'cabin': 3000, 'trim': 6000},
                2: {'wheels': 1600, 'cabin': 0, 'trim': 1200}}
# bar arrays (the grille's lattice, the intake's crate) are never decimated: a collapse shattered the lattice into
# shards. They count in their group's cap and come down by the bar step they are built at
BARS = ('Grille_Mesh', 'Intake_Mesh')
# parts a tier never decimates (they count in their group's cap as the bars do): the bar arrays always; the arch
# liners at LOD0, where the body round them is whole (each station of a liner is fitted to its clearance from the body
# and the tyre's sweep, and a collapse to the cabin's 150-triangle floor moved them off it)
WHOLE_PARTS = {0: BARS + ('ArchLiner',), 1: BARS, 2: BARS}
# kept as their own meshes when a rigid group is joined
PROTECT = ('Lamp_', 'Glass_', 'Tire_', 'Bumper_')
# only worth drawing up close: dropped from LOD2 (its glass is opaque dark, hiding the cabin)
LOD2_DROP = ('Interior', 'Seat_', 'Wheel_Steering', 'Pedal', 'Dash', 'Console', 'Parcel_Shelf', 'Sill_Tread',
             'BPillar_Trim', 'Engine', 'Trunk_Tub', 'Frunk_Tub', 'ArchLiner', 'Wiper_', 'Grille_', 'Intake_Backing',
             'Underbody', 'Hood_Inner', 'Trunk_Inner', 'Door_FL_Inner', 'Door_FR_Inner', 'Door_RL_Inner',
             'Door_RR_Inner',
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
        # render-only shader mixes (thin_cover's lens, backface_interior's dark shell inside) -> the Principled again:
        # glTF follows a Mix Shader into whichever BSDF it finds first, which for a body shell is the matte
        # inside shader, so Paint left as a rough black dielectric with no clearcoat
        out = next((n for n in m.node_tree.nodes if n.type == 'OUTPUT_MATERIAL' and n.is_active_output),
                   None) or next((n for n in m.node_tree.nodes if n.type == 'OUTPUT_MATERIAL'), None)
        if out is not None and not any(l.from_node == p for l in out.inputs['Surface'].links):
            m.node_tree.links.new(p.outputs[0], out.inputs['Surface'])
            print('carkit export: %s -> its Principled (render-only shader mix dropped)' % m.name)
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
           ('Glass_', 1.5), ('Mirror_', 2.), ('Wheel_', .45), ('Tire_', .45), ('Steer_', .45), ('Interior', .6),
           ('Underbody', .5))


def weight(name):
    return next((w for k, w in WEIGHTS if name.startswith(k)), 1.)


# the report's triangle groups (the per-part LOD budget in the M0 notes); first match wins, the rest is 'trim'
GROUPS = (('cabin', ('Interior', 'Seat', 'Wheel_Steering', 'Steering', 'Pedal', 'Dash', 'Console', 'Parcel_Shelf',
                     'Sill_Tread', 'BPillar_Trim', 'Engine', 'Trunk_Tub', 'Frunk_Tub', 'Hood_Inner', 'Trunk_Inner',
                     'Underbody', 'ArchLiner')),
          ('paint', ('Body', 'Door_', 'Hood', 'Trunk', 'Bumper_', 'FuelFlap')), ('glass', ('Glass_',)),
          ('lamps', ('Lamp_',)), ('wheels', ('Wheel_', 'Tire_', 'Steer_')))


def group(name):
    if '_Inner' in name:                            # (door, hood and boot inner panels: seen only when open)
        return 'cabin'
    return next((g for g, keys in GROUPS if name.startswith(keys)), 'trim')


def group_tris(objs):
    out = {}
    for o in objs:
        if o.type == 'MESH':
            g = group(o.name)
            out[g] = out.get(g, 0) + evaluated_tris([o])
    return out


def decimate(o, ratio):
    d = o.modifiers.new('lod', 'DECIMATE')
    d.decimate_type = 'COLLAPSE'
    d.ratio = ratio
    d.use_collapse_triangulate = True
    K.apply_mods(o)


def fit(objs, budget, floor):
    """Decimate objs, each by the base ratio times its weight (WEIGHTS) and none below `floor` triangles, until
    together they come within `budget`."""
    for _ in range(10):
        tris = {o.name: evaluated_tris([o]) for o in objs}
        total = sum(tris.values())
        big = [o for o in objs if tris[o.name] > floor]
        if total <= budget or not big:
            return
        small = total - sum(tris[o.name] for o in big)
        w = {o.name: weight(o.name) for o in big}

        def kept(r):
            return small + sum(tris[o.name] * min(1., r * w[o.name]) for o in big)
        lo, hi = 0., 1. / min(w.values())
        for _ in range(40):             # the base ratio r whose weighted ratios meet the budget
            lo, hi = (lo, (lo + hi) / 2) if kept((lo + hi) / 2) > budget * .97 else ((lo + hi) / 2, hi)
        for o in big:
            ratio = max(min(1., lo * w[o.name]), floor / tris[o.name], .03)
            if ratio < .98:
                decimate(o, ratio)


def prepare(out, lod, spec=None):
    """Bring a freshly built car into the runtime contract. Returns the root. spec: the seed's props['runtime'] (seats,
    cargo), for the LOD0 seat and cargo markers."""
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
    if os.environ.get('CARKIT_TRIS'):                                   # (probe: the heaviest parts before the pass)
        for t, nm in sorted(((evaluated_tris([o]), o.name) for o in meshes), reverse=True)[:60]:
            print('PART %-44s %-6s %7d' % (nm, group(nm), t))
    if target:
        # (the whole groups keep their custom normals and edges as built: sharp edges set after the custom normals
        # would change the spaces they are stored in)
        cut = [o for o in meshes if group(o.name) not in KEEP_WHOLE[lod] and not o.name.startswith(WHOLE_PARTS[lod])]
        for o in cut:
            if o.data.users > 1:
                o.data = o.data.copy()
            if o.data.has_custom_normals:
                with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o],
                                               selected_editable_objects=[o]):
                    bpy.ops.mesh.customdata_custom_splitnormals_clear()
        lamps = [o for o in cut if o.name.startswith('Lamp_')]
        lt = {o.name: evaluated_tris([o]) for o in lamps}
        lr = min(LAMP_RATIO[lod], LAMP_SHARE[lod] * target / max(sum(lt.values()), 1))
        for o in lamps:
            t = lt[o.name]
            if t > 40:
                decimate(o, max(lr, 40 / t))
        floor = 60 if lod == 2 else 300
        caps = GROUP_BUDGET[lod]
        for g, b in caps.items():
            # (the cabin is twenty-odd small parts: past LOD0, seen only through the tinted glass, they may go down
            # to 60 triangles each, at LOD0 to 150; at a 300 floor they kept 8.7k of LOD1's 45k)
            fit([o for o in cut if group(o.name) == g],
                b - evaluated_tris([o for o in meshes if o.name.startswith(WHOLE_PARTS[lod]) and group(o.name) == g]),
                (60 if lod else 150) if g == 'cabin' else floor)
        rest = [o for o in cut if group(o.name) not in caps and not o.name.startswith('Lamp_')]
        others = evaluated_tris([o for o in meshes if o not in rest])
        fit(rest, target - others, floor)
        # (when the caps' floors leave the tier over its budget and nothing is left to take it, as at LOD0 where the
        # paint and glass are whole, every capped part gives a little more, by weight)
        if evaluated_tris(meshes) > target:
            capped = [o for o in cut if group(o.name) in caps]
            fit(capped, target - evaluated_tris([o for o in meshes if o not in capped]), floor // 2)
        for o in cut:
            o.data.set_sharp_from_angle(angle=math.radians(38))
        print('TRIS LOD%d' % lod, json.dumps(group_tris(meshes)))
        if os.environ.get('CARKIT_TRIS'):
            for t, nm in sorted(((evaluated_tris([o]), o.name) for o in meshes), reverse=True)[:60]:
                print('AFTER %-44s %-6s %7d' % (nm, group(nm), t))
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
    root['uv1'] = uv1_report(author_uv1(root))
    print('UV1 LOD%d' % lod, dict(root['uv1']))
    if lod == 0 and spec is not None:
        runtime_markers(root, out['body'], spec)
    if lod == 0:
        check_lamp_channels(root)
    return root


# the lamp channel nodes the runtime requires at LOD0 (vehicle visuals.js VEHICLE_LAMPS): it refuses a LOD0 model that
# lacks any of them and drives the car at LOD1
LAMP_CHANNELS = ('Lamp_Head_L', 'Lamp_Head_R', 'Lamp_Tail_L', 'Lamp_Tail_R', 'Lamp_Brake_L', 'Lamp_Brake_R',
                 'Lamp_Reverse_L', 'Lamp_Reverse_R', 'Lamp_Indicator_FL', 'Lamp_Indicator_FR', 'Lamp_Indicator_RL',
                 'Lamp_Indicator_RR')


def check_lamp_channels(root):
    """Fail the export when a LOD0 lamp channel node is missing (a seed with no 'ind' / 'rev' tail blades, or no clear
    GW_RevL section for them, builds none and the runtime would refuse the model)."""
    names = {o.name for o in hierarchy(root)}
    missing = [n for n in LAMP_CHANNELS if n not in names]
    if missing:
        raise RuntimeError('carkit export: LOD0 lacks the lamp channel nodes %s' % ', '.join(missing))


def runtime_markers(root, body, spec):
    """The LOD0 nodes the runtime looks up by name (visuals.js vehicleVisualNodes): a Seat_<id> empty per seat under
    Body, at the seat point of seats.json, and the hidden CargoVolume box under Cargo (material __cargo_volume, the
    sidecar's cargo sizeM, its floor on the Cargo node). Added after the decimation, the joins and the UV1 pass, so
    they stay their own nodes and take no budget."""
    for sid, p in spec['seats'].items():
        K.empty('Seat_' + sid, tuple(p), body)
    cargo = next((o for o in hierarchy(root) if o.name == 'Cargo'), None)
    if cargo is None:
        raise RuntimeError('carkit export: no Cargo node for the CargoVolume')
    sx, sy, sz = spec['cargo']['sizeM']                    # glTF (width, height, length)
    hx, hy, hz = sx / 2, sz / 2, sy / 2                    # -> Blender half extents (x, y, z)
    vs = [(a * hx, b * hy, c * hz) for a in (-1, 1) for b in (-1, 1) for c in (-1, 1)]
    me = bpy.data.meshes.new('CargoVolume')
    me.from_pydata(vs, [], [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)])
    me.materials.append(K.material('__cargo_volume', (1, 0, 1), rough=1.))
    vol = bpy.data.objects.new('CargoVolume', me)
    K.link(vol, cargo)
    vol.location = (0, 0, hz)
    vol.hide_render = True
    vol.display_type = 'WIRE'


# what the runtime's wear pass treats as wear surfaces (vehicle-materials wear.js WEAR_MATERIAL / NOT_WEAR_MATERIAL) and
# which meshes it leaves out by name (vehicle-damage crumple.js classifyMesh: wheels, interior, glass, lamps; cargo)
WEAR_MAT = re.compile(r'paint|plastic|skin|bumper|body|panel|wrap|livery|trim', re.I)
NOT_WEAR_MAT = re.compile(r'cavity|chassis|engine|lettering|plate|reservoir|chrome|glass|lamp|light|interior|tyre|tire|'
                          r'rubber|carpet', re.I)
NOT_WEAR_NODE = re.compile(r'wheel|tire|tyre|hub|(?<!lamp_)brake|caliper|^steer_|interior|seat|dash|steering|pedal|'
                           r'gauge|glass|window|windshield|windscreen|lamp|light|led|indicator|cargo', re.I)


def wear_material(m):
    return m is not None and bool(WEAR_MAT.search(m.name)) and not NOT_WEAR_MAT.search(m.name)


def author_uv1(root, angle=66., margin=.002):
    """Lay out UV1 (the second UV map, TEXCOORD_1) for every face with a wear material on the meshes the runtime
    wears: angle-limited projection charts (a panel never shares a chart with another panel: they are separate
    islands), scaled to one texel density, packed into the unit square with `margin` of gutter (.002: a texel at 512;
    at .003 the packer left LOD1 at 29.8 % coverage, under the runtime's 30 % floor, and at .002 every LOD has 35 %+
    with no more overlap). Faces with other materials collapse to (0, 0). Returns the meshes laid out."""
    def worn(o):
        at = o
        while at is not None and at is not root:
            if NOT_WEAR_NODE.search(at.name):
                return False
            at = at.parent
        return any(wear_material(m) for m in o.data.materials)
    objs = [o for o in hierarchy(root) if o.type == 'MESH' and worn(o)]
    if not objs:
        return []
    for o in objs:
        if o.data.users > 1:
            o.data = o.data.copy()
        me = o.data
        if not me.uv_layers:
            me.uv_layers.new(name='UVMap')
        uv1 = me.uv_layers[1] if len(me.uv_layers) > 1 else me.uv_layers.new(name='UV1')
        me.uv_layers.active = uv1
        uv1.data.foreach_set('uv', [0.] * (2 * len(me.loops)))
    import bmesh
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.hide_set(False)
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_mode(type='FACE')
    bpy.context.scene.tool_settings.use_uv_select_sync = True
    for o in objs:
        wear = [wear_material(m) for m in o.data.materials]
        bm = bmesh.from_edit_mesh(o.data)
        for f in bm.faces:
            f.select_set(False)
        for f in bm.faces:
            if f.material_index < len(wear) and wear[f.material_index]:
                f.select_set(True)
        bm.select_flush_mode()
        bmesh.update_edit_mesh(o.data)
    bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=0., area_weight=0.,
                             correct_aspect=True, scale_to_bounds=False)
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(rotate=True, margin_method='FRACTION', margin=margin)
    bpy.ops.object.mode_set(mode='OBJECT')
    for o in objs:
        o.data.uv_layers.active = o.data.uv_layers[0]
        o.select_set(False)
    return objs


def uv1_report(objs, res=512):
    """The uv1.js analyseUV1 measures over the wear faces of objs (world space): overlap, density CV, coverage,
    metres per UV, triangles outside [0, 1]."""
    import numpy as np
    owner = np.full(res * res, -1, np.int64)
    claimed = doubled = outside = 0
    dens, wts = [], []
    area3 = areaUV = 0.
    serial = 0
    for o in objs:
        dg = bpy.context.evaluated_depsgraph_get()
        me = o.evaluated_get(dg).to_mesh()
        me.calc_loop_triangles()
        uv = me.uv_layers[1].data
        mw = o.matrix_world
        wear = [wear_material(m) for m in me.materials]
        for tri in me.loop_triangles:
            if tri.material_index >= len(wear) or not wear[tri.material_index]:
                continue
            P = [mw @ me.vertices[v].co for v in tri.vertices]
            U = [uv[li].uv for li in tri.loops]
            if any(c < -1e-4 or c > 1 + 1e-4 for u in U for c in u):
                outside += 1
            a3 = (P[1] - P[0]).cross(P[2] - P[0]).length / 2
            au = abs((U[1].x - U[0].x) * (U[2].y - U[0].y) - (U[2].x - U[0].x) * (U[1].y - U[0].y)) / 2
            area3 += a3
            areaUV += au
            if a3 > 1e-10 and au > 1e-14:
                dens.append(math.sqrt(a3 / au))
                wts.append(a3)
            X = [u.x * res for u in U]
            Y = [u.y * res for u in U]
            det = (X[1] - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (Y[1] - Y[0])
            if abs(det) >= 1e-12:
                x0, x1 = max(0, math.floor(min(X) - .5)), min(res - 1, math.ceil(max(X) + .5))
                y0, y1 = max(0, math.floor(min(Y) - .5)), min(res - 1, math.ceil(max(Y) + .5))
                for y in range(y0, y1 + 1):
                    for x in range(x0, x1 + 1):
                        px, py = x + .5, y + .5
                        l1 = ((px - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (py - Y[0])) / det
                        l2 = ((X[1] - X[0]) * (py - Y[0]) - (px - X[0]) * (Y[1] - Y[0])) / det
                        if l1 < 0 or l2 < 0 or l1 + l2 >= 1:
                            continue
                        at = y * res + x
                        if owner[at] == -1:
                            owner[at] = serial
                            claimed += 1
                        elif owner[at] != serial:
                            doubled += 1
            serial += 1
        o.evaluated_get(dg).to_mesh_clear()
    d, w = np.array(dens), np.array(wts)
    mean = float((d * w).sum() / w.sum()) if len(w) else 0.
    cv = float(math.sqrt((w * (d - mean) ** 2).sum() / w.sum()) / mean) if mean else float('inf')
    return {'overlap': round(doubled / claimed, 4) if claimed else 0., 'densityCV': round(cv, 3),
            'coverage': round(claimed / res / res, 3), 'metresPerUV': round(math.sqrt(area3 / areaUV), 3)
            if areaUV else 0., 'outside': outside, 'triangles': serial}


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
    mats = g.get('materials', [])
    parent = {c: i for i, nd in enumerate(g['nodes']) for c in nd.get('children', [])}

    def worn(i):                    # not under a node the runtime's wear pass skips (wheels, interior, glass, lamps)
        while i is not None:
            if NOT_WEAR_NODE.search(g['nodes'][i].get('name', '')):
                return False
            i = parent.get(i)
        return True
    missing = 0                     # wear primitives the runtime would find without TEXCOORD_1
    for i, nd in enumerate(g['nodes']):
        if 'mesh' not in nd or not worn(i):
            continue
        for pr in g['meshes'][nd['mesh']]['primitives']:
            n = mats[pr['material']]['name'] if 'material' in pr else ''
            missing += bool(WEAR_MAT.search(n) and not NOT_WEAR_MAT.search(n) and 'TEXCOORD_1' not in pr['attributes'])
    return {'triangles': tris, 'materials': len(mats), 'textures': len(g.get('images', [])), 'uv1Missing': missing,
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
    # the collider box: the design's (height, centre height), default a saloon's (.92 tall, centred .70 up)
    ch, cz = spec.get('chassis', (.92, .70))
    dyn.update({'wheelbaseM': hp['wheelbase'], 'trackM': round((hp['track_f'] + hp['track_r']) / 2, 3),
                'radiusM': round(float(hp['wheel_centres']['FL'][2]), 4),
                'chassisSizeM': [round(size[0] - .16, 3), ch, round(size[2] - .12, 3)],
                'chassisOffsetM': [0, cz, round(-(hi.y + lo.y) / 2, 3)]})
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
        root = prepare(out, lod, spec)
        if lod == 0:
            sidecar = sidecars(D, root, spec)
        fn = asset + ('_lod%d' % lod if lod else '') + '.glb'
        path = os.path.join(edir, fn)
        export_glb(root, path)
        stats[str(lod)] = gltf_stats(path)
        stats[str(lod)]['uv1'] = dict(root['uv1'])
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
                         'colour at strength 1 under the Lamp_* channel nodes (DRL is always on, not a channel). '
                         'Authored uv1 (TEXCOORD_1) on every paint and trim mesh, one metric atlas per LOD. LOD2 glass '
                         'is opaque dark (no cabin).',
        'license': '%s - original geometry and materials generated by scripts/carkit from vehicles/%s'
                   % (spec.get('license', 'MIT'), asset),
    })
    with open(vpath, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(vehicle, f, indent=2)
    with open(os.path.join(edir, asset + '.seats.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(seats, f, indent=2)
    catalog(root_dir, asset, spec)
    return stats


def catalog(root_dir, asset, spec):
    """Read-modify-write of only this asset's catalog entry (sibling generators edit theirs). The licence is the
    runtime spec's optional 'license' (an SPDX id; MIT when absent)."""
    cat_path = os.path.join(root_dir, 'catalog.json')
    raw = open(cat_path, encoding='utf-8', newline='').read()
    cat = json.loads(raw)
    entry = {'id': asset, 'family': 'vehicle', 'kind': 'car', 'file': 'export/vehicles/%s.glb' % asset,
             'lod1': 'export/vehicles/%s_lod1.glb' % asset, 'lod2': 'export/vehicles/%s_lod2.glb' % asset,
             'vehicle': 'export/vehicles/%s.vehicle.json' % asset, 'seats': 'export/vehicles/%s.seats.json' % asset,
             'source': 'vehicles/%s/design.blend' % asset, 'script': 'scripts/carkit_build.py',
             'desc': spec['desc'], 'license': spec.get('license', 'MIT')}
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
