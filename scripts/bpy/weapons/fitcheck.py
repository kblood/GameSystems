"""Fit-check attachments on a weapon: mount them exactly as extensions/weapons/three-models.js does, render before/after
previews and report seating and intersections.

    C:/Tools/Blender/blender.exe -b --factory-startup -t 4 -P scripts/bpy/weapons/fitcheck.py -- \
        --weapon morrow --attach reddot,supp-pistol,light --out docs/evidence/w2

Mounting follows the runtime: each att_<id> root of export/weapons/attachments.glb goes under the weapon socket named by
SLOT_SOCKETS (optic -> attach_optic, muzzle -> attach_muzzle, under -> attach_under, side -> attach_side,
stock -> attach_stock_mount) with a zero local transform, so the socket's rotation applies (Morrow's dust-cover side
socket turns parts -90 degrees about Z). HIDDEN_BY hides part_stock when a stock is mounted and part_sight_folding when
an optic is. extmag has no mesh: the runtime stretches part_magazine, so it is only checked for that node.

A list with two parts for one slot is split into several builds (first come, first mounted), one render each:
fit_<weapon>_before.png, then fit_<weapon>_<id>_<id>....png. Results also go to <out>/fit_<weapon>.json.

Checks per mounted part (the mount direction n is the way the part extends: optic +Y, muzzle -Z, under -Y, side +X,
stock +Z, in the socket's frame):
  socket gap   rays from just outside the socket back along -n onto the weapon: how far the weapon's seat surface is
               from the socket (+ = socket floats above the surface, - = socket buried in the weapon).
  seat gap     rays from behind the socket along +n onto the part: how far the part's mount face is from the socket.
  intersect    surface samples of the part in front of its own mount plane that lie inside the weapon (and weapon samples
               in front of the socket plane inside the part), deeper than 1.5 mm. Clamp jaws that wrap the rail lie
               behind the mount plane and are not counted.
A part is flagged when |socket gap| or |seat gap| is over 1 mm or when more than 4 samples intersect deeper than 1.5 mm.
`--sheet` renders the attachment library by group instead (no weapon). `--nudge 6 --no-render` is a self-test: every part
pushed 6 mm into the weapon must be flagged.
"""
import argparse
import json
import math
import re
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import wlib as L  # noqa: E402

parser = argparse.ArgumentParser()
parser.add_argument("--weapon", default="")
parser.add_argument("--attach", default="")
parser.add_argument("--out", default="docs/evidence/w2")
parser.add_argument("--views", default="three-quarter")
parser.add_argument("--samples", type=int, default=32)
parser.add_argument("--resolution", default="960x576")
parser.add_argument("--no-render", action="store_true")
parser.add_argument("--no-before", action="store_true")
parser.add_argument("--sheet", action="store_true", help="render the attachment library by group (no weapon)")
parser.add_argument("--nudge", type=float, default=0.0,
                    help="self-test: push every mounted part this many mm into the weapon (the checks must then fail)")
ARGS = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
RES = tuple(int(v) for v in ARGS.resolution.lower().split("x"))
OUT = L.REPO / ARGS.out
CATALOG = json.loads((L.REPO / "extensions" / "weapons" / "catalog.json").read_text(encoding="utf-8"))
ATTACHMENTS = {a["id"]: a for a in CATALOG["attachments"]}
WEAPONS = {w["id"]: w for w in CATALOG["weapons"]}

# extensions/weapons/three-models.js
SLOT_SOCKETS = {"optic": "optic", "muzzle": "muzzle", "under": "under", "side": "side", "stock": "stock_mount", "mag": None}
HIDDEN_BY = {"stock": ["part_stock"], "optic": ["part_sight_folding"]}
# Direction each slot's part extends, in the socket's (game) frame.
MOUNT_DIR = {"optic": (0, 1, 0), "muzzle": (0, 0, -1), "under": (0, -1, 0), "side": (1, 0, 0), "stock": (0, 0, 1)}
C = Matrix(((1, 0, 0), (0, 0, -1), (0, 1, 0)))  # game -> Blender axes (wlib.xyz)
SUFFIX = re.compile(r"\.\d{3}$")


def base(name):
    return SUFFIX.sub("", name)


def import_glb(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(path))
    return [o for o in bpy.data.objects if o not in before]


def descendants(ob):
    return [ob] + list(ob.children_recursive)


def remove_tree(ob):
    for child in reversed(descendants(ob)):
        bpy.data.objects.remove(child, do_unlink=True)


def meshes(objects):
    return [o for o in objects if o.type == "MESH" and not o.hide_render]


def bvh(objects):
    """World-space BVH of the meshes plus surface samples (corners, edge midpoints and interior points of every
    triangle, so a part pushed between sparse vertices still shows up)."""
    verts, polys, samples = [], [], []
    weights = [(1, 0, 0), (0, 1, 0), (0, 0, 1), (.5, .5, 0), (0, .5, .5), (.5, 0, .5), (1 / 3, 1 / 3, 1 / 3),
               (2 / 3, 1 / 6, 1 / 6), (1 / 6, 2 / 3, 1 / 6), (1 / 6, 1 / 6, 2 / 3)]
    for ob in objects:
        mesh = ob.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
        offset = len(verts)
        world = [ob.matrix_world @ v.co for v in mesh.vertices]
        verts += world
        polys += [[offset + i for i in p.vertices] for p in mesh.polygons]
        mesh.calc_loop_triangles()
        for tri in mesh.loop_triangles:
            a, b, c = (world[i] for i in tri.vertices)
            samples += [a * u + b * v + c * w for u, v, w in weights]
        ob.to_mesh_clear()
    return (BVHTree.FromPolygons(verts, polys) if polys else None), samples


def frame(socket, direction):
    """World mount direction n and two perpendicular world axes for a socket."""
    rot = socket.matrix_world.to_3x3().normalized()
    n = (rot @ (C @ Vector(direction))).normalized()
    helper = Vector((0, 0, 1)) if abs(n.z) < .9 else Vector((1, 0, 0))
    a = n.cross(helper).normalized()
    return n, a, n.cross(a).normalized()


def ray_gap(tree, origin, direction, offsets, start, reach=.03):
    """Smallest hit distance minus `start` over rays from origin + offsets along direction (None when nothing is hit)."""
    best = None
    for off in offsets:
        hit = tree.ray_cast(origin + off, direction, reach) if tree else (None,) * 4
        if hit[0] is not None and (best is None or hit[3] < best):
            best = hit[3]
    return None if best is None else best - start


def inside_count(tree, points, plane_point, n, limit=.0015):
    """Points on the part side of the mount plane that are inside the mesh in `tree`: (count, deepest)."""
    count, deepest = 0, 0.0
    if tree is None:
        return 0, 0.0
    for p in points:
        if (p - plane_point).dot(n) < .0005:
            continue
        hit = tree.find_nearest(p, .03)
        if hit[0] is None:
            continue
        location, normal, _, distance = hit
        if (p - location).dot(normal) < 0 and distance > limit:
            count += 1
            deepest = max(deepest, distance)
    return count, deepest


def render(name):
    if ARGS.no_render:
        return None
    paths = []
    for view in [v for v in ARGS.views.split(",") if v]:
        suffix = "" if view == "three-quarter" else "_" + view
        paths.append(L.render_preview(OUT / f"{name}{suffix}.png", view, ARGS.samples, RES))
    return [str(p.relative_to(L.REPO)).replace("\\", "/") for p in paths]


def split_builds(ids):
    builds, pending = [], list(ids)
    while pending:
        used, build, rest = set(), [], []
        for att in pending:
            slot = ATTACHMENTS[att]["slot"]
            (rest if slot in used else build).append(att)
            used.add(slot)
        builds.append(build)
        pending = rest
    return builds


def weapon_scene(weapon_id):
    L.prepare()
    objects = import_glb(L.EXPORT / WEAPONS[weapon_id]["model"]["lod0"]) if WEAPONS.get(weapon_id, {}).get("model") \
        else import_glb(L.EXPORT / f"{weapon_id}.glb")
    sockets = {base(o.name)[7:]: o for o in objects if base(o.name).startswith("attach_")}
    parts = {base(o.name): o for o in objects if base(o.name).startswith("part_") and not o.name.endswith("_geometry")}
    return objects, sockets, parts


def check_build(weapon_id, build):
    objects, sockets, parts = weapon_scene(weapon_id)
    library = import_glb(L.EXPORT / "attachments.glb")
    roots = {base(o.name)[4:].replace("_", "-"): o for o in library if o.parent is None and base(o.name).startswith("att_")}
    offered = WEAPONS[weapon_id].get("slots", {})
    results, hidden = [], []
    for att in build:
        slot = ATTACHMENTS[att]["slot"]
        entry = {"attachment": att, "slot": slot, "problems": []}
        results.append(entry)
        if att not in offered.get(slot, []):
            entry["notes"] = [f"{weapon_id} does not offer {att} in its catalog slots (checked anyway)"]
        if slot == "mag":
            entry["mount"] = "runtime stretches part_magazine"
            if "part_magazine" not in parts:
                entry["problems"].append("weapon has no part_magazine to stretch")
            continue
        socket = sockets.get(SLOT_SOCKETS[slot])
        root = roots.get(att)
        if socket is None:
            entry["problems"].append(f"weapon has no attach_{SLOT_SOCKETS[slot]}")
            continue
        if root is None:
            entry["problems"].append(f"attachments.glb has no att_{att.replace('-', '_')}")
            continue
        root.parent = None
        m = socket.matrix_world.copy()
        loc, rot, _ = m.decompose()
        root.matrix_world = Matrix.LocRotScale(loc, rot, Vector((1, 1, 1)))
        if ARGS.nudge:
            root.matrix_world.translation -= frame(socket, MOUNT_DIR[slot])[0] * ARGS.nudge / 1000
        entry["socket"] = SLOT_SOCKETS[slot]
        entry["socket_rotated"] = abs(rot.w) < .99999
        for name in HIDDEN_BY.get(slot, []):
            if name in parts:
                for ob in descendants(parts[name]):
                    ob.hide_render = True
                    ob.hide_set(True)
                hidden.append(name)
    for att, root in roots.items():
        if att not in build or ATTACHMENTS[att]["slot"] == "mag" or root.parent is not None:
            remove_tree(root)
    bpy.context.view_layer.update()
    weapon_meshes = meshes([o for o in objects if o.name in bpy.data.objects])
    weapon_tree, weapon_samples = bvh(weapon_meshes)
    for entry in results:
        if "socket" not in entry:
            continue
        att, slot = entry["attachment"], entry["slot"]
        root = roots[att]
        socket = sockets[SLOT_SOCKETS[slot]]
        part_meshes = meshes(descendants(root))
        part_tree, part_samples = bvh(part_meshes)
        origin = socket.matrix_world.translation.copy()
        n, a, b = frame(socket, MOUNT_DIR[slot])
        if slot == "muzzle":
            offsets = [(a * math.cos(t) + b * math.sin(t)) * r for r in (.004, .0065, .0085) for t in (0, 1.57, 3.14, 4.71)]
        else:
            offsets = [a * u + b * v for u in (-.003, 0, .003) for v in (-.006, -.003, 0, .003, .006)]
        socket_gap = ray_gap(weapon_tree, origin + n * .004, -n, offsets, .004)
        seat_gap = ray_gap(part_tree, origin - n * .012, n, offsets, .012)
        # The part's own clamp hardware lies behind its origin plane; the weapon's rail lies behind the socket plane.
        part_in, part_depth = inside_count(weapon_tree, part_samples, root.matrix_world.translation, n)
        lower = Vector([min(p[i] for p in part_samples) - .01 for i in range(3)])
        upper = Vector([max(p[i] for p in part_samples) + .01 for i in range(3)])
        near = [p for p in weapon_samples if all(lower[i] <= p[i] <= upper[i] for i in range(3))]
        weapon_in, weapon_depth = inside_count(part_tree, near, origin, n)
        mounted_sockets = sorted(base(o.name) for o in descendants(root) if base(o.name).startswith("attach_"))
        entry.update({
            "socket_gap_mm": None if socket_gap is None else round(socket_gap * 1000, 2),
            "seat_gap_mm": None if seat_gap is None else round(seat_gap * 1000, 2),
            "part_samples_inside_weapon": part_in, "part_inside_depth_mm": round(part_depth * 1000, 2),
            "weapon_samples_inside_part": weapon_in, "weapon_inside_depth_mm": round(weapon_depth * 1000, 2),
            "part_sockets": mounted_sockets,
        })
        if socket_gap is None:
            entry["problems"].append("no weapon surface behind the socket (within 26 mm)")
        elif abs(socket_gap) > .001:
            entry["problems"].append(f"weapon seat is {socket_gap * 1000:.1f} mm from attach_{SLOT_SOCKETS[slot]}")
        if seat_gap is None:
            entry["problems"].append("part has no mount face at the socket")
        elif abs(seat_gap) > .001:
            entry["problems"].append(f"part mount face is {seat_gap * 1000:.1f} mm off the socket")
        for label, count, depth in (("part", part_in, part_depth), ("weapon", weapon_in, weapon_depth)):
            if count > 4:
                entry["problems"].append(f"{count} {label} surface samples intersect up to {depth * 1000:.1f} mm")
        if slot == "optic":
            rear = next((o for o in descendants(root) if base(o.name) == "attach_sight_rear"), None)
            muzzle = sockets.get("muzzle")
            if rear and muzzle:
                entry["sight_over_bore_mm"] = round((rear.matrix_world.translation - muzzle.matrix_world.translation)
                                                    .dot((socket.matrix_world.to_3x3().normalized() @ (C @ Vector((0, 1, 0))))) * 1000, 1)
    return results, hidden


def run_weapon():
    ids = [a for a in ARGS.attach.split(",") if a]
    unknown = [a for a in ids if a not in ATTACHMENTS]
    if unknown:
        raise SystemExit(f"unknown attachments: {unknown}")
    report_path = OUT / f"fit_{ARGS.weapon}.json"
    report = json.loads(report_path.read_text(encoding="utf-8")) if report_path.exists() else {"weapon": ARGS.weapon, "builds": {}}
    if not ARGS.no_before:
        weapon_scene(ARGS.weapon)
        report["before"] = render(f"fit_{ARGS.weapon}_before")
    failed = False
    for build in split_builds(ids):
        name = f"fit_{ARGS.weapon}_" + "_".join(build)
        results, hidden = check_build(ARGS.weapon, build)
        images = render(name)
        report["builds"][name] = {"attachments": build, "hidden": hidden, "images": images, "parts": results}
        for entry in results:
            status = "PROBLEM " + "; ".join(entry["problems"]) if entry["problems"] else "ok"
            print(f"FITCHECK {ARGS.weapon} {entry['attachment']:16s} socket {entry.get('socket_gap_mm')} mm, seat "
                  f"{entry.get('seat_gap_mm')} mm, inside {entry.get('part_samples_inside_weapon')}/"
                  f"{entry.get('weapon_samples_inside_part')} (max {entry.get('part_inside_depth_mm')}/"
                  f"{entry.get('weapon_inside_depth_mm')} mm): {status}", flush=True)
            failed |= bool(entry["problems"])
    OUT.mkdir(parents=True, exist_ok=True)
    report_path.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print("FITCHECK_REPORT " + str(report_path), flush=True)
    return failed


GROUPS = {"optics": ["reddot", "holo", "scope4", "scope8"],
          "muzzle": ["supp-pistol", "supp-rifle", "brake", "comp", "choke"],
          "grips-side": ["vgrip", "agrip", "light", "laser", "combo"],
          "stocks": ["stock-brace", "stock-precision"]}


def run_sheet():
    for group, ids in GROUPS.items():
        L.prepare()
        library = import_glb(L.EXPORT / "attachments.glb")
        for ob in [o for o in library if o.parent is None]:
            if base(ob.name)[4:].replace("_", "-") not in ids:
                remove_tree(ob)
        bpy.context.view_layer.update()
        render(f"attachments_{group}")
    return False


sys.exit(1 if (run_sheet() if ARGS.sheet else run_weapon()) else 0)
