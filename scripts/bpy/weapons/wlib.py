"""Shared Blender helpers for the GameSystems weapon library (export/weapons, extensions/weapons).

Ported from the Nightfall Contracts weapon builder (NightfallContractsGodot tools/build_weapon_assets.py, MIT, same owner)
so every weapon in the library shares one construction style: texture-free PBR, bevelled and weighted-normal hard
surfaces, open muzzles, real gaps around triggers, one mesh per rigid or moving group.

Coordinates: author everything in glTF/game space (metres, +Y up, -Z forward toward the muzzle or tip, +X to the
shooter's right). `xyz()` converts to Blender (x, -z, y) and the glTF exporter converts back.

Sockets follow OpenCity docs/W1_WEAPON_ANIMATION_NOTES.md section 3 (attach_* empties, direct children of the root) plus the
W2 mounting sockets attach_optic, attach_under, attach_side and attach_stock_mount (extensions/weapons/README.md).

A design module (scripts/bpy/weapons/designs/<id>.py) defines SPEC = {"id", "name", "kind", "budget"} and build(L), where
L is this module. build.py runs: prepare -> begin -> build -> consolidate -> save .blend -> export LOD0 -> previews ->
LOD1 -> export LOD1 -> report. Run it with:

    C:/Tools/Blender/blender.exe -b --factory-startup -P scripts/bpy/weapons/build.py -- --only kestrel
"""
import hashlib
import itertools
import json
import math
import struct
from pathlib import Path

import bpy
from mathutils import Matrix, Quaternion, Vector

REPO = Path(__file__).resolve().parents[3]
EXPORT = REPO / "export" / "weapons"
BLENDS = REPO / "src" / "weapons"
REPORTS = EXPORT / "reports"
PREVIEWS = EXPORT / "previews"

PALETTE = {}
MODEL_ROOT = None

# Material roles shared with extensions/weapons/catalog.json materialRoles. Finishes recolour these names at runtime, so
# keep the names exact and never add a texture to a firearm material.
MATERIALS = {
    "steel": ("Steel_bead_blast", (.19, .215, .24), .88, .36),
    "edge": ("Steel_machined", (.38, .405, .43), .95, .26),
    "polymer": ("Polymer_graphite", (.038, .048, .058), .0, .67),
    "rubber": ("Rubber_grip", (.016, .021, .025), .0, .88),
    "accent": ("Ceramic_oxide", (.23, .077, .037), .15, .52),
    "wood": ("Wood_walnut", (.205, .098, .046), .0, .58),
    "paint": ("Paint_ivory", (.84, .81, .73), .0, .82),
    "glass": ("Glass_lens", (.05, .09, .08), .2, .08),
    "emissive": ("Emitter_lens", (.95, .93, .85), .0, .3),
}


def xyz(p):
    return Vector((p[0], -p[2], p[1]))


def game(v):
    """Blender world vector -> game (glTF) space."""
    return Vector((v.x, v.z, -v.y))


def material(key):
    name, color, metallic, roughness = MATERIALS[key]
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if key == "emissive":
        bsdf.inputs["Emission Color"].default_value = (*color, 1)
        bsdf.inputs["Emission Strength"].default_value = 1.5
    mat.diffuse_color = (*color, 1)
    mat.use_backface_culling = True
    return mat


class _Palette(dict):
    """Materials are created on first use, so an asset only exports the roles it uses."""

    def __missing__(self, key):
        value = material(key)
        self[key] = value
        return value


def prepare():
    global PALETTE, MODEL_ROOT
    bpy.ops.wm.read_factory_settings(use_empty=True)
    PALETTE = _Palette()
    MODEL_ROOT = None
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1


def begin(name, meta=None):
    """Create the weapon root (identity transform). Every later helper parents to it."""
    global MODEL_ROOT
    MODEL_ROOT = empty(name)
    MODEL_ROOT["weapon_asset_schema"] = "gamesystems.weapon-asset.v1"
    MODEL_ROOT["units"] = "metres"
    MODEL_ROOT["forward_axis"] = "-Z"
    MODEL_ROOT["conventions"] = "OpenCity docs/W1_WEAPON_ANIMATION_NOTES.md section 3"
    for key, value in (meta or {}).items():
        MODEL_ROOT[key] = value
    return MODEL_ROOT


def empty(name, p=(0, 0, 0), parent=None, role=None, rotation=None):
    """An empty in game space. `rotation` is an optional (x, y, z) Euler in game axes (radians)."""
    ob = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(ob)
    ob.location = xyz(p)
    if rotation is not None:
        # Convert a game-space rotation to Blender space: R_b = C * R_g * C^-1 with C the axis swap.
        c = Matrix(((1, 0, 0), (0, 0, -1), (0, 1, 0)))
        r = Matrix.Rotation(rotation[2], 3, "Z") @ Matrix.Rotation(rotation[1], 3, "Y") @ Matrix.Rotation(rotation[0], 3, "X")
        ob.rotation_mode = "QUATERNION"
        ob.rotation_quaternion = (c @ r @ c.inverted()).to_quaternion()
    if parent:
        ob.parent = parent
        bpy.context.view_layer.update()
        ob.matrix_parent_inverse = parent.matrix_world.inverted()
    ob.empty_display_type = "ARROWS"
    ob.empty_display_size = .018
    if role:
        ob["role"] = role
    return ob


def finish(ob, name, mat, parent=None, bevel=0):
    ob.name = name
    ob.data.materials.append(PALETTE[mat])
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    if bevel:
        mod = ob.modifiers.new("Manufactured_edge_radius", "BEVEL")
        mod.width = bevel
        mod.segments = 2
        mod.affect = "EDGES"
        bpy.ops.object.modifier_apply(modifier=mod.name)
    for polygon in ob.data.polygons:
        polygon.use_smooth = True
    normal = ob.modifiers.new("Weighted_surface_normals", "WEIGHTED_NORMAL")
    normal.keep_sharp = True
    normal.weight = 40
    bpy.ops.object.modifier_apply(modifier=normal.name)
    parent = parent or MODEL_ROOT
    if parent:
        world = ob.matrix_world.copy()
        ob.parent = parent
        ob.matrix_world = world
    ob.select_set(False)
    return ob


def _new_mesh(name, verts, faces):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    ob = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(ob)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    return ob


def box(name, center, size, mat="polymer", parent=None, bevel=.001):
    """Axis-aligned box: center (x, y, z) and size (width x, height y, length z) in game space."""
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.mesh.primitive_cube_add(size=1, location=xyz(center))
    ob = bpy.context.object
    ob.scale = (size[0], size[2], size[1])
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return finish(ob, name, mat, parent, min(bevel, min(size) * .24))


def profile(name, zy, width, mat="steel", x=0, parent=None, bevel=.001):
    """Side silhouette extruded across X. `zy` is a closed outline of (z, y) points (z forward-negative, y up)."""
    verts = [xyz((x + side * width / 2, y, z)) for side in (-1, 1) for z, y in zy]
    n = len(zy)
    faces = [tuple(reversed(range(n))), tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, (i + 1) % n + n, i + n) for i in range(n)]
    return finish(_new_mesh(name, verts, faces), name, mat, parent, bevel)


def plan(name, zx, height, mat="steel", y=0, parent=None, bevel=.001):
    """Top-view outline of (z, x) points extruded along Y (for flat parts such as blades seen from above)."""
    verts = [xyz((x, y + side * height / 2, z)) for side in (-1, 1) for z, x in zx]
    n = len(zx)
    faces = [tuple(range(n)), tuple(reversed(range(n, 2 * n)))]
    faces += [(i, i + n, (i + 1) % n + n, (i + 1) % n) for i in range(n)]
    return finish(_new_mesh(name, verts, faces), name, mat, parent, bevel)


def rod(name, a, b, radius, mat="steel", parent=None, vertices=16, bevel=.0005):
    delta = xyz(b) - xyz(a)
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=delta.length, location=(xyz(a) + xyz(b)) / 2)
    ob = bpy.context.object
    ob.rotation_mode = "QUATERNION"
    ob.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(delta.normalized())
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return finish(ob, name, mat, parent, bevel)


def ring(name, center, radius, inner, depth, mat="edge", parent=None, segments=20):
    """Open tube along Z (a real bore: no black disc pretending to be a hole)."""
    n = segments
    verts = []
    for z in (-depth / 2, depth / 2):
        for r in (radius, inner):
            verts += [xyz((center[0] + r * math.cos(i * math.tau / n), center[1] + r * math.sin(i * math.tau / n), center[2] + z))
                      for i in range(n)]
    faces = []
    for i in range(n):
        j = (i + 1) % n
        faces += [(i, j, j + 2 * n, i + 2 * n), (i + n, i + 3 * n, j + 3 * n, j + n), (i, i + n, j + n, j),
                  (i + 2 * n, j + 2 * n, j + 3 * n, i + 3 * n)]
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    ob = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(ob)
    return finish(ob, name, mat, parent)


def lathe(name, center, outline, mat="steel", parent=None, segments=24, axis="z", bevel=0):
    """Surface of revolution about an axis through `center`. `outline` is [(along, radius), ...] from back to front along
    the axis (for axis z, `along` is the z offset). A zero radius closes the end. Good for barrels, suppressors, scopes,
    grenades, pommels."""
    verts, faces = [], []
    rings = []
    for along, radius in outline:
        if radius <= 1e-6:
            point = [0, 0, 0]
            point["xyz".index(axis)] = along
            verts.append(xyz((center[0] + point[0], center[1] + point[1], center[2] + point[2])))
            rings.append([len(verts) - 1])
            continue
        start = len(verts)
        for i in range(segments):
            a = i * math.tau / segments
            u, v = radius * math.cos(a), radius * math.sin(a)
            p = {"z": (u, v, along), "y": (u, along, v), "x": (along, u, v)}[axis]
            verts.append(xyz((center[0] + p[0], center[1] + p[1], center[2] + p[2])))
        rings.append(list(range(start, start + segments)))
    for ra, rb in zip(rings, rings[1:]):
        if len(ra) == 1 and len(rb) == 1:
            continue
        if len(ra) == 1:
            faces += [(ra[0], rb[(i + 1) % segments], rb[i]) for i in range(segments)]
        elif len(rb) == 1:
            faces += [(ra[i], ra[(i + 1) % segments], rb[0]) for i in range(segments)]
        else:
            faces += [(ra[i], ra[(i + 1) % segments], rb[(i + 1) % segments], rb[i]) for i in range(segments)]
    return finish(_new_mesh(name, verts, faces), name, mat, parent, bevel)


def rail(front, rear, y, width=.021, x=0, parent=None, name="Rail", mat="steel", face="top"):
    """A generic slotted accessory rail along Z, from `front` to `rear` (z values, front < rear). `face` is the side the
    slots face: "top" (y is the spine centre), "bottom" (under a handguard or a pistol dust cover), "right" or "left"
    (x is the spine centre, y the rail's height)."""
    count = max(2, int((rear - front) / .010))
    length = rear - front
    if face in ("top", "bottom"):
        sign = 1 if face == "top" else -1
        box(name + "_spine", (x, y, (front + rear) / 2), (width, .007, length), mat, parent)
        for i in range(count):
            z = front + (i + .5) * length / count
            box(name + "_slot_bar", (x, y + sign * .0055, z), (width + .003, .004, .0052), mat, parent, bevel=.0005)
    else:
        sign = 1 if face == "right" else -1
        box(name + "_spine", (x, y, (front + rear) / 2), (.007, width, length), mat, parent)
        for i in range(count):
            z = front + (i + .5) * length / count
            box(name + "_slot_bar", (x + sign * .0055, y, z), (.004, width + .003, .0052), mat, parent, bevel=.0005)


def trigger_guard(front=-.072, rear=-.012, top=-.005, bottom=-.045, width=.014, mat="polymer"):
    rod("Guard_front", (0, top, front), (0, bottom + .010, front + .004), width / 2, mat)
    rod("Guard_bottom", (0, bottom + .010, front + .004), (0, bottom, rear), width / 2, mat)
    rod("Guard_rear", (0, bottom, rear), (0, top, rear + .005), width / 2, mat)


def trigger(at=(0, -.003, -.030)):
    group = empty("part_trigger", at, MODEL_ROOT, "moving_trigger")
    z, y = at[2], at[1]
    profile("Trigger_shoe", [(z - .004, y), (z + .003, y), (z - .002, y - .013), (z + .006, y - .023), (z, y - .022),
                             (z - .007, y - .014)], .007, "edge", parent=group, bevel=.0006)
    return group


def grip_panels(z=.014, top=.0, bottom=-.102, width=.031, accent=False):
    """Nightfall's inset grip panels with moulded ribs and fasteners on both sides of a pistol grip."""
    for side in (-1, 1):
        x = side * (width / 2 + .0015)
        profile("Inset_grip_panel", [(z - .016, top), (z + .011, top), (z + .030, bottom + .006), (z - .010, bottom)],
                .003, "accent" if accent else "rubber", x=x, bevel=.001)
        for i in range(7):
            y = bottom + .016 + i * (top - bottom - .028) / 7
            box("Grip_moulded_rib", (side * (width / 2 + .0033), y, z + .007), (.0012, .003, .024), "rubber", bevel=.0003)
        for y in (top - .012, bottom + .016):
            rod("Grip_fastener", (side * (width / 2 + .003), y, z + .006), (side * (width / 2 + .004), y, z + .006), .0027, "edge",
                vertices=12)


def sights(front, rear, height, parent=None, folding_rear=False):
    """Iron sights on x = 0 and the attach_sight_front/rear sockets on the line of sight."""
    box("Front_sight_pedestal", (0, height - .008, front), (.018, .013, .014), "steel", parent)
    box("Front_sight_blade", (0, height + .003, front), (.003, .010, .008), "edge", parent, bevel=.0005)
    rear_parent = parent
    if folding_rear:
        rear_parent = empty("part_sight_folding", (0, height - .006, rear), parent or MODEL_ROOT, "folding_rear_sight")
    for side in (-1, 1):
        box("Rear_sight_notch", (side * .007, height + .001, rear), (.007, .013, .012), "steel", rear_parent)
    box("Rear_sight_bridge", (0, height - .008, rear), (.026, .009, .014), "steel", rear_parent)
    empty("attach_sight_front", (0, height + .008, front), MODEL_ROOT, "sight_front")
    empty("attach_sight_rear", (0, height + .008, rear), MODEL_ROOT, "sight_rear")


def sockets(spec):
    """attach_<name> empties on the root. Values are (x, y, z) or ((x, y, z), (rx, ry, rz)) with a game-space rotation."""
    made = {}
    for name, value in spec.items():
        if isinstance(value[0], (tuple, list)):
            made[name] = empty("attach_" + name, value[0], MODEL_ROOT, name, rotation=value[1])
        else:
            made[name] = empty("attach_" + name, value, MODEL_ROOT, name)
    return made


def subtract_mesh(shell, cutter):
    bpy.context.view_layer.objects.active = shell
    modifier = shell.modifiers.new("Inspection_opening", "BOOLEAN")
    modifier.operation = "DIFFERENCE"
    modifier.solver = "EXACT"
    modifier.object = cutter
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    bpy.data.objects.remove(cutter, do_unlink=True)


def magazine_ammunition(group, top, bottom, count, radius, length):
    """Nightfall's magazine presentation: one round template, the bottom landmark and the follower travel."""
    columns = empty("round_columns", (0, 0, 0), group)
    top = Vector(top)
    bottom = Vector(bottom)
    step = (bottom - top) / (count - 1)
    template = rod("RoundTemplate", top + Vector((0, 0, -length / 2)), top + Vector((0, 0, length / 2)), radius, "edge", columns,
                   vertices=8, bevel=0)
    bpy.context.view_layer.objects.active = template
    template.select_set(True)
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    template.select_set(False)
    empty("RoundBottom", bottom, columns)
    follower_top = top + Vector((0, radius * .25, 0))
    follower_bottom = follower_top + step * count
    follower = box("magazine-follower", follower_top, (.018, max(.001, radius * .45), length), "accent", group, bevel=.0003)
    empty("FollowerEmpty", follower_top, group)
    empty("FollowerFull", follower_bottom, group)
    return template, follower


KEEP_SEPARATE = ("RoundTemplate", "magazine-follower", "selector_label_semi", "selector_label_auto")


def consolidate():
    """One mesh object per rigid or moving group; materials become glTF primitives."""
    parents = [o for o in list(bpy.context.scene.objects) if o.type == "EMPTY"]
    for parent in parents:
        children = [o for o in parent.children if o.type == "MESH" and o.name not in KEEP_SEPARATE]
        if not children:
            continue
        bpy.ops.object.select_all(action="DESELECT")
        for child in children:
            child.select_set(True)
        bpy.context.view_layer.objects.active = children[0]
        if len(children) > 1:
            bpy.ops.object.join()
        ob = bpy.context.object
        ob.name = parent.name + "_geometry"
        mats, remap = [], {}
        for index, slot in enumerate(ob.material_slots):
            if slot.material not in mats:
                mats.append(slot.material)
            remap[index] = mats.index(slot.material)
        indices = [remap[p.material_index] for p in ob.data.polygons]
        ob.data.materials.clear()
        for mat in mats:
            ob.data.materials.append(mat)
        for p, index in zip(ob.data.polygons, indices):
            p.material_index = index
        bpy.ops.object.select_all(action="DESELECT")


def strip_uvs():
    for obj in bpy.context.scene.objects:
        if obj.type == "MESH" and not obj.get("keep_uvs"):
            for uv_layer in list(obj.data.uv_layers):
                obj.data.uv_layers.remove(uv_layer)


def export_glb(path):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=str(path), export_format="GLB", export_yup=True, export_apply=True, export_extras=True,
                              export_animations=False, export_cameras=False, export_lights=False, export_materials="EXPORT")
    return path


def save_blend(path):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True, check_existing=False)
    return path


def make_lod1(ratio=.32, min_triangles=120):
    """Collapse-decimate every mesh with more than `min_triangles` triangles. Sockets and part nodes are untouched."""
    for obj in list(bpy.context.scene.objects):
        if obj.type != "MESH" or obj.name in ("RoundTemplate",):
            continue
        tris = sum(len(p.vertices) - 2 for p in obj.data.polygons)
        if tris <= min_triangles:
            continue
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        mod = obj.modifiers.new("LOD1", "DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = ratio
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)


def read_glb(path):
    data = Path(path).read_bytes()
    magic, version, size = struct.unpack_from("<4sII", data)
    assert magic == b"glTF" and version == 2 and size == len(data)
    length, kind = struct.unpack_from("<II", data, 12)
    assert kind == 0x4E4F534A
    return json.loads(data[20:20 + length])


def inspect(path, budget=None, roots=None):
    """Measure an exported GLB: triangles, materials, bounds and every attach_/part_ node in root space.

    With `roots` (attachment libraries), sockets and bounds are reported per named root instead."""
    path = Path(path)
    doc = read_glb(path)
    nodes = doc.get("nodes", [])
    names = [n.get("name", "") for n in nodes]
    problems = []
    if len(names) != len(set(names)) and not roots:
        problems.append("node names are not unique")
    triangles = 0
    for mesh in doc.get("meshes", []):
        for primitive in mesh["primitives"]:
            triangles += doc["accessors"][primitive["indices"]]["count"] // 3
    if budget and triangles > budget:
        problems.append(f"{triangles} triangles > budget {budget}")
    if path.stat().st_size > 2 * 1024 * 1024:
        problems.append("GLB is larger than 2 MiB")
    frames, mesh_points = {}, {}

    def visit(index, parent, top):
        node = nodes[index]
        if "matrix" in node:
            matrix = Matrix([node["matrix"][i:i + 4] for i in range(0, 16, 4)]).transposed()
        else:
            q = node.get("rotation", [0, 0, 0, 1])
            matrix = Matrix.LocRotScale(Vector(node.get("translation", [0, 0, 0])), Quaternion((q[3], q[0], q[1], q[2])),
                                        Vector(node.get("scale", [1, 1, 1])))
        world = parent @ matrix
        name = node.get("name", "")
        frames.setdefault(top, {})[name] = world
        if "mesh" in node:
            for primitive in doc["meshes"][node["mesh"]]["primitives"]:
                accessor = doc["accessors"][primitive["attributes"]["POSITION"]]
                for corner in itertools.product(*zip(accessor["min"], accessor["max"])):
                    mesh_points.setdefault(top, []).append(world @ Vector(corner))
        for child in node.get("children", []):
            visit(child, world, top)

    scene_roots = doc["scenes"][doc.get("scene", 0)]["nodes"]
    for root in scene_roots:
        top = nodes[root].get("name", "") if roots else "_"
        visit(root, Matrix.Identity(4), top)

    def summary(key):
        points = mesh_points.get(key, [])
        if not points:
            return None
        lower = [min(p[i] for p in points) for i in range(3)]
        upper = [max(p[i] for p in points) for i in range(3)]
        markers, rotations, parts = {}, {}, []
        for name, world in frames.get(key, {}).items():
            if name.startswith("attach_"):
                markers[name] = [round(v, 6) for v in world.translation]
                q = world.to_quaternion()
                if abs(q.w) < .99999:
                    rotations[name] = [round(q.x, 6), round(q.y, 6), round(q.z, 6), round(q.w, 6)]
            elif name.startswith("part_") and not name.endswith("_geometry"):
                parts.append(name)
        return {
            "bounds": {"min": [round(v, 5) for v in lower], "max": [round(v, 5) for v in upper],
                       "length": round(upper[2] - lower[2], 4), "height": round(upper[1] - lower[1], 4),
                       "width": round(upper[0] - lower[0], 4)},
            "markers": sorted(markers), "positions": markers, "rotations": rotations, "parts": sorted(parts),
        }

    report = {
        "file": path.name, "bytes": path.stat().st_size, "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
        "triangles": triangles, "budget": budget, "nodes": len(nodes), "meshes": len(doc.get("meshes", [])),
        "materials": sorted(m.get("name", "") for m in doc.get("materials", [])), "images": len(doc.get("images", [])),
        "problems": problems,
    }
    if roots:
        report["roots"] = {key: summary(key) for key in frames if key in roots}
    else:
        report.update(summary("_") or {})
    return report


def check_w1(report, kind, hands=2, pistol=False, magazine=True):
    """W1 section 3.6 checklist on an inspected report. Returns a list of problems (empty when it passes)."""
    have = set(report.get("markers", []))
    need = ["attach_grip_primary", "attach_holster"]
    if hands == 2 or pistol:
        need.append("attach_grip_support")
    if kind == "firearm":
        need += ["attach_muzzle", "attach_sight_rear", "attach_sight_front", "attach_mechanism"]
        if not pistol:
            need.append("attach_stock")
        if magazine:
            need += ["attach_magazine_well", "attach_magazine_insert"]
    if kind == "melee":
        need += ["attach_contact_base", "attach_contact_tip"]
    problems = [f"missing {name}" for name in need if name not in have]
    if kind == "firearm" and magazine and "part_magazine" not in report.get("parts", []):
        problems.append("missing part_magazine")
    pos = report.get("positions", {})
    if kind == "firearm" and {"attach_muzzle", "attach_sight_front", "attach_sight_rear"} <= have:
        if not pos["attach_muzzle"][2] < pos["attach_sight_front"][2] < pos["attach_sight_rear"][2]:
            problems.append("muzzle, front sight and rear sight must run front to back along -Z")
        for name in ("attach_sight_front", "attach_sight_rear", "attach_muzzle"):
            if abs(pos[name][0]) > 1e-4:
                problems.append(f"{name} is off the x = 0 plane")
    return problems


def write_report(weapon_id, data):
    REPORTS.mkdir(parents=True, exist_ok=True)
    path = REPORTS / f"{weapon_id}.json"
    path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    return path


def render_preview(out_png, view="three-quarter", samples=32, resolution=(1280, 768), focus=None, ortho_scale=None,
                   background=(.30, .32, .35), light_scale=1.0):
    """Cycles CPU studio render of the current scene in a fixed camera (three-quarter, side, top, front, rear)."""
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    if scene.world is None:
        scene.world = bpy.data.worlds.new("Studio")
    world = scene.world
    try:
        world.use_nodes = True
    except AttributeError:
        pass
    bg = world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (*background, 1)
    bg.inputs[1].default_value = .55
    for obj in [o for o in scene.objects if o.type in ("CAMERA", "LIGHT")]:
        bpy.data.objects.remove(obj, do_unlink=True)
    bpy.context.view_layer.update()
    points = [o.matrix_world @ Vector(p) for o in scene.objects if o.type == "MESH" and not o.hide_render for p in o.bound_box]
    center = Vector([(min(p[i] for p in points) + max(p[i] for p in points)) * .5 for i in range(3)])
    if focus is not None:
        center = xyz(focus)
    # Blender space: game forward (-Z) is Blender +Y, so "front" looks down the muzzle and "side" at the right (+X) face.
    off = {"three-quarter": Vector((1.0, .62, .55)), "three-quarter-left": Vector((-1.0, .62, .55)),
           "side": Vector((1.4, 0, .02)), "left": Vector((-1.4, 0, .02)), "top": Vector((0, 0, 1.5)),
           "front": Vector((.05, 1.4, .1)), "rear": Vector((.05, -1.4, .1))}[view]
    camera_data = bpy.data.cameras.new("Preview_camera")
    camera = bpy.data.objects.new("Preview_camera", camera_data)
    scene.collection.objects.link(camera)
    camera.location = center + off
    camera.rotation_euler = (center - camera.location).to_track_quat("-Z", "Y").to_euler()
    camera_data.type = "ORTHO"
    bpy.context.view_layer.update()
    local = [camera.matrix_world.inverted() @ p for p in points]
    width = max(p.x for p in local) - min(p.x for p in local)
    height = max(p.y for p in local) - min(p.y for p in local)
    aspect = scene.render.resolution_x / scene.render.resolution_y
    camera_data.ortho_scale = ortho_scale or max(width, height * aspect) * 1.18
    camera_data.clip_end = 20
    scene.camera = camera
    # Large soft boxes at modest power: the Nightfall preview lights (130-180 W) washed dark polymer out to clay grey.
    # Metals need something bright to reflect, so the key and rim are big; the environment stays dim and neutral.
    for name, offset, power, size, color in [("Key", (1.2, -.5, 1.4), 22 * light_scale, 1.6, (1, .97, .93)),
                                             ("Rim", (-.9, 1.0, .8), 30 * light_scale, 1.2, (.85, .9, 1)),
                                             ("Fill", (1.0, .9, .1), 7 * light_scale, 1.4, (.9, .93, 1)),
                                             ("Top", (0, 0, 1.6), 10 * light_scale, 2.2, (1, 1, 1))]:
        light_data = bpy.data.lights.new(name, "AREA")
        light_data.energy = power
        light_data.shape = "DISK"
        light_data.size = size
        light_data.color = color
        light = bpy.data.objects.new(name, light_data)
        scene.collection.objects.link(light)
        light.location = center + Vector(offset)
        light.rotation_euler = (center - light.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.image_settings.file_format = "PNG"
    out_png = Path(out_png)
    out_png.parent.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = str(out_png)
    bpy.ops.render.render(write_still=True)
    for obj in [o for o in scene.objects if o.type in ("CAMERA", "LIGHT")]:
        bpy.data.objects.remove(obj, do_unlink=True)
    return out_png


def scale_reference(length=.2, at=(0, -.15, 0)):
    """A 10 mm checker ruler for look-target renders (not exported: call after export, before render)."""
    group = empty("Scale_ruler", at)
    for i in range(int(round(length / .01))):
        box("Ruler_tick", (at[0] + .03, at[1], at[2] - i * .01 - .005), (.012, .002, .01), "paint" if i % 2 else "polymer", group, bevel=0)
    return group
