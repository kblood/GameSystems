"""W2 lane B1 helpers for the pistol family (Kestrel, Pipit, Vesper). Not built (the leading underscore).

The family shares Morrow's construction: side outlines extruded across X, flat flanks with chamfered edges, dark recessed
serrations, inset rubber grip panels with moulded ribs and fasteners, machined small parts and one sparing Ceramic_oxide
accent per gun. `slab()` adds a chamfer band around a side outline so the flats catch a highlight on every edge (the
Nightfall look at a slightly higher finish), and it can stay unfinished so openings are cut before bevel and normals.

Every helper takes the wlib module as `L` and works in game space (metres, +Y up, -Z forward, +X right).
"""
import math

from mathutils import Vector


def offset(zy, d):
    """Inward offset of a closed (z, y) outline by d (mitre joins, clamped on sharp corners)."""
    n = len(zy)
    area = sum(zy[i][0] * zy[(i + 1) % n][1] - zy[(i + 1) % n][0] * zy[i][1] for i in range(n)) / 2
    s = 1 if area > 0 else -1
    out = []
    for i in range(n):
        p, v, q = Vector(zy[i - 1]), Vector(zy[i]), Vector(zy[(i + 1) % n])
        e1 = (v - p).normalized()
        e2 = (q - v).normalized()
        n1 = Vector((-e1.y, e1.x)) * s
        n2 = Vector((-e2.y, e2.x)) * s
        denom = 1 + n1.dot(n2)
        off = n1 * d if denom < 1e-3 else (n1 + n2) * (d / denom)
        if off.length > 2.5 * d:
            off = off.normalized() * 2.5 * d
        out.append((v.x + off.x, v.y + off.y))
    return out


def slab(L, name, zy, width, chamfer=.0012, mat="steel", x=0, parent=None, bevel=0, raw=False):
    """Side outline extruded across X with a chamfer band on both flanks (an octagonal edge in cross-section)."""
    if chamfer <= 0:
        return L.profile(name, zy, width, mat, x=x, parent=parent, bevel=bevel)
    inner = offset(zy, chamfer)
    layers = [(x - width / 2, inner), (x - width / 2 + chamfer, zy), (x + width / 2 - chamfer, zy), (x + width / 2, inner)]
    n = len(zy)
    verts = [L.xyz((lx, y, z)) for lx, pts in layers for z, y in pts]
    faces = [tuple(reversed(range(n))), tuple(range(3 * n, 4 * n))]
    for k in range(3):
        a, b = k * n, (k + 1) * n
        faces += [(a + i, a + (i + 1) % n, b + (i + 1) % n, b + i) for i in range(n)]
    ob = L._new_mesh(name, verts, faces)
    if raw:
        return ob
    return L.finish(ob, name, mat, parent, bevel)


def ring_slab(L, name, outer, bar, width, chamfer=.001, mat="steel", x=0, parent=None, bevel=0):
    """A closed loop (trigger guards, bows): `outer` side outline, `bar` the loop thickness, extruded across X, with a
    chamfer band on the outer edge of both flanks. Built from quads only, so the opening is a real hole."""
    n = len(outer)
    inner = offset(outer, bar)
    outer_c = offset(outer, chamfer)
    inner_c = [(p[0] + (q[0] - p[0]) * chamfer / bar, p[1] + (q[1] - p[1]) * chamfer / bar) for p, q in zip(inner, outer)]
    # loops: 0 outer/left-chamfer, 1 outer/full, 2 outer/full right, 3 outer/right-chamfer, then the inner loops
    xs = [x - width / 2, x - width / 2 + chamfer, x + width / 2 - chamfer, x + width / 2]
    loops = [(xs[0], outer_c), (xs[1], outer), (xs[2], outer), (xs[3], outer_c), (xs[3], inner_c), (xs[2], inner), (xs[1], inner),
             (xs[0], inner_c)]
    verts = [L.xyz((lx, y, z)) for lx, pts in loops for z, y in pts]
    faces = []
    for k in range(len(loops)):
        a, b = k * n, ((k + 1) % len(loops)) * n
        faces += [(a + i, a + (i + 1) % n, b + (i + 1) % n, b + i) for i in range(n)]
    ob = L._new_mesh(name, verts, faces)
    return L.finish(ob, name, mat, parent, bevel)


def plan_slab(L, name, zx, height, chamfer=.001, mat="steel", y=0, parent=None, bevel=0, raw=False):
    """Top-view (z, x) outline extruded along Y with a chamfer band top and bottom."""
    inner = offset(zx, chamfer)
    layers = [(y - height / 2, inner), (y - height / 2 + chamfer, zx), (y + height / 2 - chamfer, zx), (y + height / 2, inner)]
    n = len(zx)
    verts = [L.xyz((px, ly, z)) for ly, pts in layers for z, px in pts]
    faces = [tuple(range(n)), tuple(reversed(range(3 * n, 4 * n)))]
    for k in range(3):
        a, b = k * n, (k + 1) * n
        faces += [(a + i, b + i, b + (i + 1) % n, a + (i + 1) % n) for i in range(n)]
    ob = L._new_mesh(name, verts, faces)
    if raw:
        return ob
    return L.finish(ob, name, mat, parent, bevel)


def front_slab(L, name, xy, depth, chamfer=.001, mat="steel", z=0, parent=None, bevel=0, raw=False):
    """Front-view (x, y) outline extruded along Z (yokes, end plates), chamfered front and back."""
    inner = offset(xy, chamfer)
    layers = [(z - depth / 2, inner), (z - depth / 2 + chamfer, xy), (z + depth / 2 - chamfer, xy), (z + depth / 2, inner)]
    n = len(xy)
    verts = [L.xyz((px, py, lz)) for lz, pts in layers for px, py in pts]
    faces = [tuple(range(n)), tuple(reversed(range(3 * n, 4 * n)))]
    for k in range(3):
        a, b = k * n, (k + 1) * n
        faces += [(a + i, b + i, b + (i + 1) % n, a + (i + 1) % n) for i in range(n)]
    ob = L._new_mesh(name, verts, faces)
    if raw:
        return ob
    return L.finish(ob, name, mat, parent, bevel)


def lathe_raw(L, name, center, outline, segments=24, phase=0.0):
    """wlib.lathe about Z without finishing (so it can be cut first). `phase` rotates the vertex ring (radians)."""
    verts, faces, rings = [], [], []
    for along, radius in outline:
        if radius <= 1e-6:
            verts.append(L.xyz((center[0], center[1], center[2] + along)))
            rings.append([len(verts) - 1])
            continue
        start = len(verts)
        for i in range(segments):
            a = phase + i * math.tau / segments
            verts.append(L.xyz((center[0] + radius * math.cos(a), center[1] + radius * math.sin(a), center[2] + along)))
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
    return L._new_mesh(name, verts, faces)


def cut(L, shell, *cutters):
    for cutter in cutters:
        L.subtract_mesh(shell, cutter)
    return shell


def cutter_box(L, center, size):
    return L.box("Cutter", center, size, "steel", bevel=0)


def cutter_slab(L, zy, width, x=0):
    return L.profile("Cutter", zy, width, "steel", x=x, bevel=0)


def cutter_rod(L, a, b, radius, vertices=16):
    return L.rod("Cutter", a, b, radius, "steel", vertices=vertices, bevel=0)


def done(L, ob, name, mat, parent=None, bevel=0):
    """Finish a cut mesh. The exact boolean leaves an empty material slot behind, so reset the slots first."""
    ob.data.materials.clear()
    for polygon in ob.data.polygons:
        polygon.material_index = 0
    return L.finish(ob, name, mat, parent, bevel)


def serrations(L, name, x_abs, z_start, count, pitch, y_low, y_high, rake=0.0, mat="polymer", parent=None, depth=.0016,
               thickness=.0019):
    """Morrow's dark slide serrations on both flanks. `rake` leans each cut forward by that many metres over its height."""
    for side in (-1, 1):
        for i in range(count):
            z = z_start + i * pitch
            zy = [(z - thickness / 2, y_low), (z + thickness / 2, y_low), (z + thickness / 2 - rake, y_high),
                  (z - thickness / 2 - rake, y_high)]
            L.profile(name, zy, depth, mat, x=side * x_abs, parent=parent, bevel=.0003)


def grip_panel(L, zy, x_abs, rib_count, rib_y0, rib_y1, rib_z_at, rib_length, slope, mat="rubber", fasteners=(), parent=None,
               thickness=.003):
    """Inset grip panels on both sides with moulded ribs that follow the grip angle (`slope` = dz per metre of drop)."""
    for side in (-1, 1):
        slab(L, "Inset_grip_panel", zy, thickness, .0008, mat, x=side * x_abs, parent=parent)
        for i in range(rib_count):
            y = rib_y0 + i * (rib_y1 - rib_y0) / max(1, rib_count - 1)
            z = rib_z_at(y)
            zy_rib = [(z - rib_length / 2, y - .0013), (z + rib_length / 2, y - .0013), (z + rib_length / 2, y + .0013),
                      (z - rib_length / 2, y + .0013)]
            L.profile("Grip_moulded_rib", zy_rib, .0012, "rubber", x=side * (x_abs + thickness / 2 + .0005), parent=parent,
                      bevel=0)
        for (fy, fz) in fasteners:
            L.rod("Grip_fastener", (side * (x_abs + thickness / 2 - .0005), fy, fz), (side * (x_abs + thickness / 2 + .0008), fy, fz),
                  .0026, "edge", parent, vertices=12, bevel=0)


def screw(L, x_abs, y, z, radius=.0022, sides=(1,), parent=None, proud=.0008):
    for side in sides:
        L.rod("Frame_pin", (side * (x_abs - .0004), y, z), (side * (x_abs + proud), y, z), radius, "edge", parent, vertices=12, bevel=0)


def low_sights(L, front_z, rear_z, line_y, base_front, base_rear, parent=None, rear_parent=None, accent_front=False,
               front_len=.009, rear_len=.010, rear_width=.022):
    """Low-profile service sights: a blade on the front, a two-post notch at the rear. Both sight sockets on the line
    of sight (front blade top and rear notch floor at `line_y`)."""
    fh = line_y - base_front
    L.box("Front_sight_base", (0, base_front + fh * .30, front_z), (.0075, fh * .62, front_len + .002), "steel", parent, bevel=.0006)
    L.profile("Front_sight_blade", [(front_z - front_len / 2, base_front), (front_z + front_len / 2, base_front),
                                    (front_z + front_len / 2 - .0015, line_y), (front_z - front_len / 2 + .002, line_y)],
              .0034, "edge", parent=parent, bevel=.0004)
    if accent_front:
        L.box("Front_sight_insert", (0, line_y - .0022, front_z + .0005), (.0036, .0026, .0026), "accent", parent, bevel=0)
    rp = rear_parent or parent
    L.profile("Rear_sight_body", [(rear_z - rear_len / 2, base_rear), (rear_z + rear_len / 2, base_rear),
                                  (rear_z + rear_len / 2, line_y), (rear_z - rear_len / 2 + .002, line_y)],
              rear_width, "steel", parent=rp, bevel=.0005)
    # two ears with a real notch between them; the notch floor is the line of sight
    ear = (rear_width - .0036) / 2
    for side in (-1, 1):
        L.profile("Rear_sight_ear", [(rear_z - rear_len / 2 + .002, line_y - .001), (rear_z + rear_len / 2, line_y - .001),
                                     (rear_z + rear_len / 2, line_y + .003), (rear_z - rear_len / 2 + .004, line_y + .003)],
                  ear, "steel", x=side * (.0018 + ear / 2), parent=rp, bevel=.0004)
    L.empty("attach_sight_front", (0, line_y, front_z), L.MODEL_ROOT, "sight_front")
    L.empty("attach_sight_rear", (0, line_y, rear_z), L.MODEL_ROOT, "sight_rear")


def strap_ribs(L, name, a, b, count, width, mat="rubber", parent=None, proud=.0009, pitch_from=.15, pitch_to=.85):
    """Moulded texture ribs on a slanted front strap running from point a=(z, y) (top) to b=(z, y) (bottom)."""
    for i in range(count):
        t = pitch_from + (pitch_to - pitch_from) * i / max(1, count - 1)
        z = a[0] + (b[0] - a[0]) * t
        y = a[1] + (b[1] - a[1]) * t
        L.profile(name, [(z - proud, y - .0011), (z + .0006, y - .0011), (z + .0006, y + .0011), (z - proud, y + .0011)], width, mat,
                  parent=parent, bevel=0)


def tangent_block(L, name, center, radius, angle, size_t, size_r, depth, mat="polymer", parent=None):
    """A small block on a cylinder surface about Z (cylinder stop notches): `angle` in radians, sizes tangential/radial."""
    c, s = math.cos(angle), math.sin(angle)
    pts = []
    for dt, dr in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        r = radius + dr * size_r / 2
        t = dt * size_t / 2
        pts.append((center[0] + r * c - t * s, center[1] + r * s + t * c))
    return front_slab(L, name, pts, depth, .0002, mat, z=center[2], parent=parent)
