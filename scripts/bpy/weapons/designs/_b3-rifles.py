"""Lane B3 helpers shared by corvid, osprey and heron (files starting with _ are not built).

Design language of this fictional rifle family, kept deliberately away from famous silhouettes:
- a monolithic upper whose underside steps up from the receiver into a narrower handguard, with a 45-degree chamfer;
- "feather" vents: raked, parallelogram slots that are real openings in the handguard walls;
- a chamfered "beak" end cap at the front of the handguard;
- a skeleton stock on a square guide beam (not a round buffer tube) with an open window;
- hooded flip-up sights with a ring aperture.

Everything is authored in game space (metres, +Y up, -Z forward, +X right) through wlib (passed in as L).
"""

import math
from contextlib import contextmanager


@contextmanager
def chamfer(L, segments=1):
    """Build small parts with a `segments`-step edge bevel instead of wlib's two (same widths, about 40 % of the
    triangles). Used for rail slot bars, vent ribs and small controls so the budget goes to shape, not rounding.
    It swaps wlib.finish for the duration of the block only; wlib.py is not modified."""
    import bpy
    original = L.finish

    def finish(ob, name, mat, parent=None, bevel=0):
        ob.name = name
        ob.data.materials.append(L.PALETTE[mat])
        bpy.context.view_layer.objects.active = ob
        ob.select_set(True)
        if bevel:
            mod = ob.modifiers.new("Manufactured_edge_radius", "BEVEL")
            mod.width = bevel
            mod.segments = segments
            mod.affect = "EDGES"
            mod.harden_normals = False
            bpy.ops.object.modifier_apply(modifier=mod.name)
        for polygon in ob.data.polygons:
            polygon.use_smooth = True
        normal = ob.modifiers.new("Weighted_surface_normals", "WEIGHTED_NORMAL")
        normal.keep_sharp = True
        normal.weight = 40
        bpy.ops.object.modifier_apply(modifier=normal.name)
        target = parent or L.MODEL_ROOT
        if target:
            world = ob.matrix_world.copy()
            ob.parent = target
            ob.matrix_world = world
        ob.select_set(False)
        return ob

    L.finish = finish
    try:
        yield
    finally:
        L.finish = original


def lathe_closed(L, name, center, outline, mat="steel", parent=None, segments=20, axis="z"):
    """wlib.lathe with both ends closed (outline radii only; caps added)."""
    pts = [(outline[0][0], 0)] + list(outline) + [(outline[-1][0], 0)]
    return L.lathe(name, center, pts, mat, parent, segments=segments, axis=axis)


def feather_wall(L, x, z_front, z_rear, y_bot, y_top, mat="steel", parent=None, pitch=.019, rib=.0075, rake=.011,
                 thickness=.003, name="Handguard_feather_rib"):
    """A handguard side wall of raked ribs; the gaps between them are real openings. Solid posts close both ends."""
    count = max(1, int((z_rear - z_front - .006) / pitch))
    step = (z_rear - z_front - .006 - rib - abs(rake)) / max(1, count - 1)
    for i in range(count):
        z = z_front + .003 + max(0., -rake) + i * step
        L.profile(name, [(z, y_bot), (z + rib, y_bot), (z + rib + rake, y_top), (z + rake, y_top)], thickness, mat, x=x,
                  parent=parent, bevel=.0006)
    for z in (z_front + .002, z_rear - .002):
        L.box(name + "_post", (x, (y_bot + y_top) / 2, z), (thickness, y_top - y_bot, .004), mat, parent, bevel=.0004)


def folding_sights(L, rear_z, front_z, rail_top, sight_h=.023):
    """Hooded flip-up sights clamped on the top rail, both under part_sight_folding (hidden when an optic is mounted).

    Returns the sight-line height. attach_sight_rear/front sit on the line of sight at x = 0."""
    group = L.empty("part_sight_folding", (0, rail_top, rear_z), L.MODEL_ROOT, "folding_sights")
    line = rail_top + sight_h
    # Rear: clamp, a hinge block, a leaf with a ring aperture (a real hole) and two guard ears.
    L.box("Rear_sight_clamp", (0, rail_top + .004, rear_z), (.028, .008, .020), "steel", group, bevel=.0008)
    L.rod("Rear_sight_hinge", (-.012, rail_top + .009, rear_z + .006), (.012, rail_top + .009, rear_z + .006), .003, "edge", group,
          vertices=12)
    L.box("Rear_sight_leaf", (0, rail_top + .013, rear_z + .002), (.014, .012, .004), "steel", group, bevel=.0005)
    L.ring("Rear_sight_aperture", (0, line, rear_z + .002), .0062, .0021, .005, "steel", group, segments=16)
    for side in (-1, 1):
        L.profile("Rear_sight_ear", [(rear_z - .007, rail_top + .006), (rear_z + .009, rail_top + .006),
                                     (rear_z + .006, line + .006), (rear_z - .004, line + .006)], .004, "steel",
                  x=side * .0115, parent=group, bevel=.0006)
    # Front: clamp, hooded post.
    L.box("Front_sight_clamp", (0, rail_top + .004, front_z), (.028, .008, .018), "steel", group, bevel=.0008)
    for side in (-1, 1):
        L.profile("Front_sight_ear", [(front_z - .008, rail_top + .006), (front_z + .008, rail_top + .006),
                                      (front_z + .005, line + .008), (front_z - .005, line + .008)], .004, "steel",
                  x=side * .0115, parent=group, bevel=.0006)
    L.box("Front_sight_hood", (0, line + .0095, front_z), (.027, .003, .010), "steel", group, bevel=.0005)
    L.box("Front_sight_post_base", (0, rail_top + .011, front_z), (.008, .008, .006), "steel", group, bevel=.0005)
    L.box("Front_sight_post", (0, (rail_top + .014 + line) / 2, front_z), (.0026, line - rail_top - .014, .0034), "edge", group,
          bevel=.0003)
    L.empty("attach_sight_rear", (0, line, rear_z + .002), L.MODEL_ROOT, "sight_rear")
    L.empty("attach_sight_front", (0, line, front_z), L.MODEL_ROOT, "sight_front")
    return line


def curved_magazine(L, z_front, z_rear, y_top, y_lip, y_bottom, sweep, width, count, round_r, round_len, power=1.7,
                    body="steel", base="polymer", rib="steel", window=True, samples=9):
    """A curved double-stack box magazine. part_magazine's origin is the seated lip centre (attach_magazine_well).

    Front and rear edges sweep forward by `sweep` at the bottom. Returns (group, lip_center)."""
    height = y_top - y_bottom

    def dz(y):
        t = max(0., min(1., (y_top - y) / height))
        return -sweep * t ** power

    lip = (0, y_lip, (z_front + z_rear) / 2 + dz(y_lip))
    group = L.empty("part_magazine", lip, L.MODEL_ROOT, "detachable_magazine")
    ys = [y_top - height * i / (samples - 1) for i in range(samples)]
    front = [(z_front + dz(y), y) for y in ys]
    rear = [(z_rear + dz(y), y) for y in reversed(ys)]
    shell = L.profile("Magazine_body", front + rear, width, body, parent=group, bevel=.0015)
    wall = .0028
    inner_front = [(z_front + wall + dz(y), y) for y in ys[:-1]] + [(z_front + wall + dz(y_bottom + wall), y_bottom + wall)]
    inner_rear = [(z_rear - wall + dz(y_bottom + wall), y_bottom + wall)] + [(z_rear - wall + dz(y), y) for y in reversed(ys[:-1])]
    inner_front[0] = (inner_front[0][0], y_top + .01)
    inner_rear[-1] = (inner_rear[-1][0], y_top + .01)
    cut(L, shell, L.profile("Magazine_cavity", inner_front + inner_rear, width - 2 * wall, body, parent=group, bevel=0))
    depth = z_rear - z_front
    if window:
        wy = [y for y in ys if y_lip - .016 > y > y_bottom + .022]
        wy = [y_lip - .016] + wy + [y_bottom + .022]
        mid = z_front + depth * .52
        a = [(mid - .0032 + dz(y), y) for y in wy]
        b = [(mid + .0032 + dz(y), y) for y in reversed(wy)]
        cut(L, shell, L.profile("Magazine_window", a + b, width + .02, body, parent=group, bevel=0))
    # Raised side bands following the curve (moulded stiffeners).
    band_y = [y_lip - .004] + [y for y in ys if y < y_lip - .004] + [y_bottom + .003]
    band_y = sorted(set(band_y), reverse=True)
    for side in (-1, 1):
        for along, w in ((.13, .004), (.86, .004)):
            zc = z_front + depth * along
            pa = [(zc - w / 2 + dz(y), y) for y in band_y]
            pb = [(zc + w / 2 + dz(y), y) for y in reversed(band_y)]
            L.profile("Magazine_band", pa + pb, .0014, rib, x=side * (width / 2 + .0005), parent=group, bevel=0)
    # Base plate square to the bottom of the curve, with a pull lip at the front.
    zb_f, zb_r = z_front + dz(y_bottom), z_rear + dz(y_bottom)
    L.profile("Magazine_base", [(zb_f - .006, y_bottom + .004), (zb_r + .004, y_bottom + .004), (zb_r + .004, y_bottom - .006),
                                (zb_f + .002, y_bottom - .009), (zb_f - .008, y_bottom - .004)], width + .006, base,
              parent=group, bevel=.0015)
    zt, zb2 = (z_front + z_rear) / 2 - .002, (z_front + z_rear) / 2 + dz(y_bottom + .02) - .002
    L.magazine_ammunition(group, (0, y_top - .005, zt), (0, y_bottom + .018, zb2), count, round_r, round_len)
    return group, lip


def straight_magazine(L, z_front, z_rear, y_top, y_lip, y_bottom, width, count, round_r, round_len, body="steel",
                      base="polymer", rib="steel", window=True, rake=0.0):
    """A straight box magazine (optionally raked: the bottom shifted forward by `rake`). Origin at the lip centre."""
    return curved_magazine(L, z_front, z_rear, y_top, y_lip, y_bottom, rake, width, count, round_r, round_len, power=1.0,
                           body=body, base=base, rib=rib, window=window, samples=7)


def skeleton_stock(L, mount, beam_end, butt_z, comb_y, heel_y, toe_y, width=.032, beam=(.022, .018), pad="rubber",
                   collar=.044, accent=None):
    """Adjustable skeleton stock under part_stock: a square guide beam from the receiver's rear face, a sliding body with
    a top comb, a raked lower strut and a butt post, all leaving an open window. Returns the butt-plate centre."""
    mx, my, mz = mount
    group = L.empty("part_stock", mount, L.MODEL_ROOT, "adjustable_stock")
    L.box("Stock_guide_beam", (0, my, (mz + beam_end) / 2), (beam[0], beam[1], beam_end - mz), "steel", group, bevel=.0015)
    for i in range(4):
        L.box("Stock_guide_detent", (0, my - beam[1] / 2 - .0004, mz + .022 + i * .016), (.008, .0012, .0045), "edge", group,
              bevel=0)
    c0 = beam_end - collar
    L.box("Stock_collar", (0, my, beam_end - collar / 2), (width + .004, beam[1] + .016, collar), "polymer", group, bevel=.003)
    L.box("Stock_lock_lever", (0, my - beam[1] / 2 - .010, c0 + .016), (.010, .008, .030), "edge", group, bevel=.0015)
    post = butt_z - .014
    L.profile("Stock_comb", [(c0 + .002, my + .012), (c0 + .036, comb_y), (post, comb_y + .002), (post, comb_y - .024),
                             (c0 + .050, comb_y - .026), (c0 + .002, my - .002)], width - .002, accent or "polymer",
              parent=group, bevel=.003)
    L.profile("Stock_lower_strut", [(c0 + .006, my - .010), (c0 + .030, my - .014), (post + .002, toe_y + .030),
                                    (post + .002, toe_y + .006)], width - .006, "polymer", parent=group, bevel=.003)
    L.profile("Stock_butt_post", [(post - .010, heel_y - .004), (post + .008, heel_y - .004), (post + .008, toe_y),
                                  (post - .004, toe_y - .004), (post - .014, toe_y + .012)], width + .004, "polymer",
              parent=group, bevel=.003)
    L.box("Stock_butt_pad", (0, (heel_y + toe_y) / 2 - .002, butt_z - .008), (width + .010, heel_y - toe_y + .006, .016), pad,
          group, bevel=.004)
    for i in range(5):
        y = toe_y + .014 + i * (heel_y - toe_y - .028) / 4
        L.box("Stock_pad_groove", (0, y, butt_z + .0002), (width + .002, .003, .0012), pad, group, bevel=0)
    return (0, (heel_y + toe_y) / 2 - .002, butt_z)


def rifle_grip(L, top_front, rake=.034, height=.108, width=.030, panels=True):
    """Raked polymer pistol grip with a beaver-tail and a flared base. `top_front` is the (z, y) of its top front."""
    z, y = top_front
    pts = [(z, y), (z + .040, y), (z + .052, y - .014), (z + .049 + rake * .2, y - .034), (z + .050 + rake, y - height + .010),
           (z + .047 + rake, y - height - .002), (z + rake + .001, y - height - .004), (z + rake - .003, y - height + .010),
           (z + .010 + rake * .4, y - .046), (z + .004, y - .028)]
    L.profile("Pistol_grip", pts, width, "polymer", bevel=.0025)
    if not panels:
        return

    def front_at(yy):
        return z + .004 + (rake - .004) * (y - yy) / height

    top, bottom = y - .016, y - height + .014
    for side in (-1, 1):
        x = side * (width / 2 + .0012)
        L.profile("Grip_inset_panel", [(front_at(top) + .006, top), (z + .044, top), (z + .044 + rake * .9, bottom),
                                       (front_at(bottom) + .007, bottom)], .0026, "rubber", x=x, bevel=.0008)
        for i in range(6):
            yy = top - .008 - i * (top - bottom - .016) / 5
            zc = (front_at(yy) + .007 + z + .044 + rake * .9 * (top - yy) / (top - bottom)) / 2
            L.box("Grip_moulded_rib", (side * (width / 2 + .0028), yy, zc), (.0012, .0028, .022), "rubber", bevel=0)
        L.rod("Grip_fastener", (side * (width / 2 + .0024), bottom + .006, z + .030 + rake * .8),
              (side * (width / 2 + .0034), bottom + .006, z + .030 + rake * .8), .0025, "edge", vertices=10, bevel=0)


def qd_cup(L, x, y, z, side=-1, parent=None, radius=.0058):
    """A flush quick-detach sling cup on a side face at x (its open ring faces outward along `side`)."""
    L.lathe("Sling_cup", (x, y, z), [(0, radius), (side * .0025, radius), (side * .0025, radius * .55), (0, radius * .55)],
            "edge", parent, segments=14, axis="x")


def cross_pin(L, z, y, half_width, radius=.0028, parent=None, mat="edge"):
    """A through pin with a visible head on both sides."""
    L.rod("Cross_pin", (-half_width - .0008, y, z), (half_width + .0008, y, z), radius, mat, parent, vertices=12, bevel=0)


def flash_hider(L, bore, z_rear, z_front, radius, inner, segments=12):
    """Open-bore flash hider with four through slots in its front half (real openings)."""
    length = z_rear - z_front
    hider = L.ring("Flash_hider", (0, bore, (z_rear + z_front) / 2), radius, inner, length, "steel", segments=segments)
    slot = length * .55
    for size in ((radius * 3, .0024, slot), (.0024, radius * 3, slot)):
        cut(L, hider, L.box("Hider_slot", (0, bore, z_front + slot / 2 - .002), size, "steel", bevel=0))
    L.ring("Muzzle_crown", (0, bore, z_front + .0015), radius + .0003, inner, .003, "edge", segments=segments)
    return hider


def selector(L, at, length=.022, ambi=True, mat="accent"):
    """Fire selector: a pivot through the lower with a lever on the left (and a short ambidextrous stub on the right)."""
    x, y, z = at
    group = L.empty("part_selector", (0, y, z), L.MODEL_ROOT, "fire_selector")
    L.rod("Selector_pivot", (-x - .003, y, z), (-x + .001, y, z), .0052, "edge", group, vertices=14, bevel=.0004)
    L.box("Selector_lever", (-x - .0035, y, z + length / 2 - .002), (.003, .005, length), mat, group, bevel=.0008)
    if ambi:
        L.rod("Selector_pivot_right", (x - .001, y, z), (x + .003, y, z), .0048, "edge", group, vertices=14, bevel=.0004)
        L.box("Selector_stub", (x + .0035, y, z + .007), (.003, .005, .014), "steel", group, bevel=.0008)
    for dy in (.0075, -.0075):
        L.box("Selector_index", (-x - .0004, y + dy, z + length - .004), (.0008, .0022, .0026), "paint", bevel=0)
    return group


def chevron_wall(L, x, z_front, z_rear, y_bot, y_top, mat="steel", pitch=.021, rake=.008, strip=.003):
    """Two rows of opposed-rake vents with a strip between them: chevrons pointing forward (real openings)."""
    mid = (y_bot + y_top) / 2
    feather_wall(L, x, z_front, z_rear, y_bot, mid - strip / 2, mat, pitch=pitch, rake=-rake, name="Handguard_chevron_rib")
    feather_wall(L, x, z_front, z_rear, mid + strip / 2, y_top, mat, pitch=pitch, rake=rake, name="Handguard_chevron_rib")
    L.box("Handguard_chevron_strip", (x, mid, (z_front + z_rear) / 2), (.003, strip + .001, z_rear - z_front), mat, bevel=.0004)


def renormal(L, ob):
    """Recompute weighted normals (and flat-shade n-gon caps) after a boolean, which leaves stale custom normals."""
    import bpy
    bpy.ops.object.select_all(action="DESELECT")
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    try:
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    except RuntimeError:
        pass
    for polygon in ob.data.polygons:
        polygon.use_smooth = True
    normal = ob.modifiers.new("Weighted_surface_normals", "WEIGHTED_NORMAL")
    normal.keep_sharp = True
    normal.weight = 50
    normal.mode = "FACE_AREA"
    bpy.ops.object.modifier_apply(modifier=normal.name)
    ob.select_set(False)
    return ob


def cut(L, shell, *cutters):
    """wlib.subtract_mesh for each cutter, then fresh weighted normals."""
    for cutter in cutters:
        L.subtract_mesh(shell, cutter)
    return renormal(L, shell)


def octagon(across_flats, stretch_y=1.0):
    """Cross-section (x, y) of a regular octagon with flats on top, bottom and sides."""
    r = across_flats / 2 / math.cos(math.pi / 8)
    return [(r * math.cos(math.pi / 8 + i * math.pi / 4), r * math.sin(math.pi / 8 + i * math.pi / 4) * stretch_y) for i in range(8)]


def prism(L, name, center, outline_xy, z_front, z_rear, mat="steel", parent=None, bevel=.001):
    """A cross-section (x, y) outline extruded along Z from z_front to z_rear (the complement of wlib.profile)."""
    cx, cy = center
    verts = [L.xyz((cx + x, cy + y, z)) for z in (z_front, z_rear) for x, y in outline_xy]
    n = len(outline_xy)
    faces = [tuple(range(n)), tuple(reversed(range(n, 2 * n)))]
    faces += [(i, (i + 1) % n, (i + 1) % n + n, i + n) for i in range(n)]
    return L.finish(L._new_mesh(name, verts, faces), name, mat, parent, bevel)


def fluted_barrel(L, bore_y, stations, flute_from, flute_to, flutes=6, depth=.0022, segments=36, mat="steel"):
    """A closed barrel along -Z. `stations` are (z, radius) from breech to muzzle; between flute_from and flute_to
    (z values, flute_from > flute_to) it carries `flutes` straight grooves with run-out ramps at both ends."""
    zs = sorted({z for z, _ in stations} | {flute_from, flute_from - .008, flute_to + .008, flute_to}, reverse=True)

    def radius(z):
        for (za, ra), (zb, rb) in zip(stations, stations[1:]):
            if za >= z >= zb:
                t = (za - z) / (za - zb) if za != zb else 0
                return ra + (rb - ra) * t
        return stations[-1][1]

    verts, rings = [], []
    for z in zs:
        fluted = flute_from - .008 >= z - 1e-9 and z + 1e-9 >= flute_to + .008
        r0 = radius(z)
        start = len(verts)
        for i in range(segments):
            a = i * math.tau / segments
            groove = max(0., min(1., (math.cos(flutes * a) - .15) / .85)) if fluted else 0.
            r = r0 - depth * groove
            verts.append(L.xyz((r * math.cos(a), bore_y + r * math.sin(a), z)))
        rings.append(list(range(start, start + segments)))
    faces = [tuple(rings[0]), tuple(reversed(rings[-1]))]
    for ra, rb in zip(rings, rings[1:]):
        faces += [(ra[i], ra[(i + 1) % segments], rb[(i + 1) % segments], rb[i]) for i in range(segments)]
    return L.finish(L._new_mesh("Fluted_barrel", verts, faces), "Fluted_barrel", mat, None, 0)


def curve_band(L, name, p0, p1, p2, p3, thickness, width, mat="polymer", samples=10, bevel=.003, x=0, parent=None):
    """A side-profile band of constant vertical thickness along a cubic Bezier through (z, y) control points."""
    pts = []
    for i in range(samples + 1):
        t = i / samples
        u = 1 - t
        z = u ** 3 * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t ** 3 * p3[0]
        y = u ** 3 * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t ** 3 * p3[1]
        pts.append((z, y))
    top = [(z, y + thickness / 2) for z, y in pts]
    bottom = [(z, y - thickness / 2) for z, y in reversed(pts)]
    return L.profile(name, top + bottom, width, mat, x=x, parent=parent, bevel=bevel)
