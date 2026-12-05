"""Lane B2 helpers (harrier, brant, auk). Files starting with _ are not built by build.py.

Everything here is authored in game space like wlib (metres, +Y up, -Z forward, +X right) and finishes through wlib, so
the construction style (bevelled edges, weighted normals, material role names) stays the library's.

- fillet(): rounded corners on a (z, y) outline, so silhouettes read machined or moulded instead of cut from card.
- raw_*(): unfinished meshes (no bevel yet) for boolean work; carve() subtracts cutters and then bevels the result, so
  cut edges get the same edge radius as the outside.
- rib_rows(), screws(): small repeated details.
"""
import math

import bpy
from mathutils import Vector

L = None


def use(lib):
    global L
    L = lib


def fillet(points, radius, segments=3):
    """Round the corners of a closed (z, y) polygon. `radius` is one value or a list per corner (0 keeps it sharp)."""
    n = len(points)
    radii = list(radius) if isinstance(radius, (list, tuple)) else [radius] * n
    out = []
    for i, p in enumerate(points):
        r = radii[i]
        b = Vector(p)
        a = Vector(points[i - 1])
        c = Vector(points[(i + 1) % n])
        if r <= 0 or (a - b).length < 1e-6 or (c - b).length < 1e-6:
            out.append(tuple(p))
            continue
        u = (a - b).normalized()
        v = (c - b).normalized()
        angle = math.acos(max(-1.0, min(1.0, u.dot(v))))
        if angle < 1e-3 or abs(angle - math.pi) < 1e-3:
            out.append(tuple(p))
            continue
        t = min(r / math.tan(angle / 2), (a - b).length * .49, (c - b).length * .49)
        rr = t * math.tan(angle / 2)
        centre = b + (u + v).normalized() * (rr / math.sin(angle / 2))
        p1 = b + u * t
        p2 = b + v * t
        a1 = math.atan2(p1.y - centre.y, p1.x - centre.x)
        a2 = math.atan2(p2.y - centre.y, p2.x - centre.x)
        d = a2 - a1
        while d > math.pi:
            d -= math.tau
        while d < -math.pi:
            d += math.tau
        for k in range(segments + 1):
            ak = a1 + d * k / segments
            out.append((centre.x + rr * math.cos(ak), centre.y + rr * math.sin(ak)))
    return out


def shape(name, zy, width, mat="steel", x=0, parent=None, bevel=.001, r=0, segments=3):
    """wlib.profile with filleted corners."""
    return L.profile(name, fillet(zy, r, segments) if r else zy, width, mat, x=x, parent=parent, bevel=bevel)


def _mesh(name, verts, faces):
    return L._new_mesh(name, [L.xyz(v) for v in verts], faces)


def raw_profile(name, zy, width, x=0, r=0, segments=3):
    zy = fillet(zy, r, segments) if r else zy
    verts = [(x + side * width / 2, y, z) for side in (-1, 1) for z, y in zy]
    n = len(zy)
    faces = [tuple(reversed(range(n))), tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, (i + 1) % n + n, i + n) for i in range(n)]
    return _mesh(name, verts, faces)


def raw_plan(name, zx, height, y=0, r=0, segments=3):
    """Top-view (z, x) outline extruded along Y, unfinished."""
    zx = fillet(zx, r, segments) if r else zx
    verts = [(x, y + side * height / 2, z) for side in (-1, 1) for z, x in zx]
    n = len(zx)
    faces = [tuple(range(n)), tuple(reversed(range(n, 2 * n)))]
    faces += [(i, i + n, (i + 1) % n + n, (i + 1) % n) for i in range(n)]
    return _mesh(name, verts, faces)


def raw_box(name, c, s):
    hx, hy, hz = s[0] / 2, s[1] / 2, s[2] / 2
    verts = [(c[0] + sx * hx, c[1] + sy * hy, c[2] + sz * hz) for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    faces = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    return _mesh(name, verts, faces)


def raw_rod(name, a, b, radius, vertices=16):
    delta = L.xyz(b) - L.xyz(a)
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=delta.length, location=(L.xyz(a) + L.xyz(b)) / 2)
    ob = bpy.context.object
    ob.name = name
    ob.rotation_mode = "QUATERNION"
    ob.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(delta.normalized())
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return ob


def carve(name, ob, cutters, mat="steel", parent=None, bevel=.001):
    """Subtract every cutter (exact booleans), then bevel and finish like any wlib part."""
    for cutter in cutters:
        L.subtract_mesh(ob, cutter)
    # The boolean leaves an empty material slot behind; drop it so the part gets exactly one role.
    ob.data.materials.clear()
    for polygon in ob.data.polygons:
        polygon.material_index = 0
    return L.finish(ob, name, mat, parent, bevel)


def rib_rows(name, x, y0, y1, z0, z1, count, depth=.0012, rib=.0022, mat="rubber", parent=None, axis="z"):
    """Moulded ribs on a side face at x (sign gives the side). axis "z": ribs run along Z, stacked in Y between y0..y1;
    axis "y": ribs run along Y, spaced in Z between z0..z1."""
    side = 1 if x >= 0 else -1
    for i in range(count):
        if axis == "z":
            y = y0 + (i + .5) * (y1 - y0) / count
            L.box(name, (x + side * depth / 2, y, (z0 + z1) / 2), (depth, rib, abs(z1 - z0)), mat, parent, bevel=.0004)
        else:
            z = z0 + (i + .5) * (z1 - z0) / count
            L.box(name, (x + side * depth / 2, (y0 + y1) / 2, z), (depth, abs(y1 - y0), rib), mat, parent, bevel=.0004)


def screw(name, p, axis="x", radius=.0022, head=.0012, mat="edge", parent=None):
    """A flush fastener head on a face. axis is the face normal: "x", "-x", "y", "-y"."""
    sign = -1 if axis.startswith("-") else 1
    a = list(p)
    b = list(p)
    k = "xyz".index(axis[-1])
    b[k] += sign * head
    return L.rod(name, tuple(a), tuple(b), radius, mat, parent, vertices=10, bevel=0)


def shell(name, base, length=.064, radius=.0103, parent=None, axis=(0, 0, -1), head=.012):
    """A 12-gauge shell: oxide hull and machined brass-tone head. `base` is the rim centre, `axis` points to the crimp."""
    base = Vector(base)
    axis = Vector(axis).normalized()
    L.rod(name + "_head", tuple(base), tuple(base + axis * head), radius * 1.06, "edge", parent, vertices=14, bevel=.0003)
    L.rod(name + "_hull", tuple(base + axis * head), tuple(base + axis * length), radius, "accent", parent, vertices=14, bevel=.0008)


def raw_section(name, xy, z0, z1, r=0, segments=2):
    """Front-view (x, y) outline extruded along Z from z0 to z1 (z0 < z1), unfinished. Good for chamfered receivers."""
    xy = fillet(xy, r, segments) if r else xy
    n = len(xy)
    verts = [(x, y, z) for z in (z0, z1) for x, y in xy]
    faces = [tuple(range(n)), tuple(reversed(range(n, 2 * n)))]
    faces += [(i, (i + 1) % n, (i + 1) % n + n, i + n) for i in range(n)]
    return _mesh(name, verts, faces)


def section(name, xy, z0, z1, mat="steel", parent=None, bevel=.001, r=0, segments=2):
    return L.finish(raw_section(name, xy, z0, z1, r, segments), name, mat, parent, bevel)


def settle(parent):
    """Bake rotations into a group's meshes. wlib.consolidate() joins into the first child and keeps its transform, so a
    rotated rod there would leave the whole group mesh rotated (and its glTF bounds inflated)."""
    meshes = [o for o in parent.children if o.type == "MESH"]
    if not meshes:
        return
    bpy.ops.object.select_all(action="DESELECT")
    for ob in meshes:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    bpy.ops.object.select_all(action="DESELECT")


def rail_bars(front, rear):
    """Slot-bar centres of wlib.rail(front, rear, ...), front to rear."""
    count = max(2, int((rear - front) / .010))
    return [front + (i + .5) * (rear - front) / count for i in range(count)]


def bar_z(front, rear, near):
    """The slot bar of wlib.rail(front, rear) nearest to `near`: mount sockets sit on a bar so a clamp seats on it."""
    return min(rail_bars(front, rear), key=lambda z: abs(z - near))
