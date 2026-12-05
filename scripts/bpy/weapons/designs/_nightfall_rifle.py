"""Parts shared by the Nightfall long guns (tern, rook), ported unchanged in shape from NightfallContractsGodot
tools/build_weapon_assets.py (MIT, same owner): rifle_grip, rifle_magazine, handguard and tern_selector_labels, plus the
mounting rails the shared library adds (top rail seat, handguard bottom and right-hand rails).

Files starting with an underscore are helpers: build.py does not build them. Each design calls these with the wlib module.
"""

import math

import bpy
from mathutils import Vector

# Handguard geometry (see handguard()): the floor box bottom, the vent-rib outer face and the rib centre height.
HANDGUARD_FLOOR_BOTTOM = .017
HANDGUARD_RIB_OUTER = .0245
HANDGUARD_RIB_Y = .050
RAIL_TOP = .0075      # slot-bar top above a wlib.rail() spine centre (spine half 3.5 mm + bar offset 5.5 mm + half bar 2 mm - 3.5)
UNDER_SPINE_Y = HANDGUARD_FLOOR_BOTTOM - .0035
UNDER_SURFACE_Y = UNDER_SPINE_Y - RAIL_TOP
SIDE_SPINE_X = HANDGUARD_RIB_OUTER + .0035
SIDE_SURFACE_X = SIDE_SPINE_X + RAIL_TOP


def rifle_grip(L):
    L.profile("Pistol_grip", [(-.020, .003), (.020, .003), (.049, -.105), (.018, -.115), (-.016, -.092)], .032, "polymer", bevel=.002)
    L.grip_panels(top=-.014, bottom=-.104, width=.032)
    L.trigger_guard(front=-.085, rear=-.015)
    L.trigger((0, -.002, -.041))


def rifle_magazine(L, z, capacity_long, detail=True):
    group = L.empty("part_magazine", (0, -.026, z), L.MODEL_ROOT, "detachable_magazine")
    bottom = -.161 if capacity_long else -.119
    shell = L.profile("Magazine_body", [(z - .027, -.015), (z + .025, -.015), (z + .033, bottom + .020), (z + .020, bottom),
                                        (z - .027, bottom + .006)], .031, "steel", parent=group, bevel=.002)
    L.subtract_mesh(shell, L.profile("Magazine_cavity", [(z - .022, -.010), (z + .020, -.010), (z + .026, bottom + .022),
                                                         (z + .016, bottom + .009), (z - .022, bottom + .012)], .025, "steel",
                                     parent=group, bevel=0))
    L.subtract_mesh(shell, L.box("Magazine_window", (0, (bottom - .013) / 2, z - .003), (.045, -bottom - .033, .016), "steel", group,
                                 bevel=0))
    L.box("Magazine_base", (0, bottom + .003, z + .001), (.037, .009, .060), "polymer", group)
    if detail:
        for side in (-1, 1):
            for dz in (-.013, .006):
                L.box("Magazine_pressed_rib", (side * .0163, (bottom - .027) / 2, z + dz), (.0015, -bottom - .041, .003), "polymer",
                      group, bevel=.0005)
    count = 30 if capacity_long else 12
    # Sight clearance below the top lip, so a side inspection also shows the follower or the last round.
    pitch = (-.037 - (bottom + .020)) / (count - 1)
    L.magazine_ammunition(group, (0, -.037, z - .003), (0, bottom + .020, z - .003), count, min(.0035, pitch * .38), .035)
    return group


def handguard(L, front, rear, accent=False, detail=True):
    width = .047
    L.box("Handguard_floor", (0, .025, (front + rear) / 2), (width, .016, rear - front), "polymer")
    L.box("Handguard_top", (0, .076, (front + rear) / 2), (width, .012, rear - front), "steel")
    count = max(4, int((rear - front) / .031))
    for side in (-1, 1):
        for i in range(count + 1):
            z = front + i * (rear - front) / count
            L.box("Handguard_vent_rib", (side * .021, .050, z), (.007, .047, .009), "steel")
        # The lower grasp strip is solid; the upper openings stay real gaps.
        L.box("Handguard_grasp_strip", (side * .026, .026, (front + rear) / 2), (.006, .021, rear - front - .010),
              "accent" if accent else "rubber")
        if detail:
            for i in range(count):
                L.box("Handguard_moulded_texture", (side * .0293, .025, front + (i + .5) * (rear - front) / count), (.001, .015, .003),
                      "rubber", bevel=.0002)


def bar_z(front, rear, near):
    """The centre z of the wlib.rail() slot bar closest to `near`."""
    count = max(2, int((rear - front) / .010))
    pitch = (rear - front) / count
    return min((front + (i + .5) * pitch for i in range(count)), key=lambda z: abs(z - near))


def top_rail(L, front, rear, spine_y, bed_front=None, bed_rear=None, bed_y=None, bed_height=None):
    """The receiver's top rail, seated on the receiver roof (spine bottom = roof). Where it runs on over a lower handguard roof,
    a hidden bed under the spine carries it. Returns the rail surface height (the attach_optic y)."""
    L.rail(front, rear, spine_y, name="Top_rail")
    if bed_front is not None:
        L.box("Top_rail_bed", (0, bed_y, (bed_front + bed_rear) / 2), (.021, bed_height, bed_rear - bed_front), "steel", bevel=.0004)
    return spine_y + RAIL_TOP


def handguard_rails(L, front, rear, near):
    """Bottom (attach_under) and right-hand (attach_side) rails, inset 5 mm from the handguard ends. Returns the z of the
    slot bar closest to `near`: an accessory sits on a bar top, not in the gap between two bars."""
    front, rear = front + .005, rear - .005
    L.rail(front, rear, UNDER_SPINE_Y, face="bottom", name="Under_rail")
    L.rail(front, rear, HANDGUARD_RIB_Y + .002, x=SIDE_SPINE_X, face="right", name="Side_rail")
    return bar_z(front, rear, near)


def sight_riser(L, rail_top, rear, height):
    """The wlib rear sight bridge floats 2-3 mm above a rail; this foot carries it down to the rail surface."""
    bridge_bottom = height - .0125
    foot = L.box("Rear_sight_foot", (0, (rail_top + bridge_bottom) / 2, rear), (.020, bridge_bottom - rail_top + .002, .012), "steel",
                 bpy.data.objects["part_sight_folding"], bevel=.0004)
    return foot


def selector_labels(L):
    """Original 5x7 lettering, fixed to the receiver beside the moving lever.

    Read from the negative-X side: text right is +Z and text up is +Y. The radial index ticks match the semi +18 / auto -18
    degree rotation of part_selector about local +X. They stay outside the lever's swept tip.
    """
    glyphs = {
        "S": ("11111", "10000", "10000", "11111", "00001", "00001", "11111"),
        "E": ("11111", "10000", "10000", "11110", "10000", "10000", "11111"),
        "M": ("10001", "11011", "10101", "10101", "10001", "10001", "10001"),
        "I": ("11111", "00100", "00100", "00100", "00100", "00100", "11111"),
        "A": ("01110", "10001", "10001", "11111", "10001", "10001", "10001"),
        "U": ("10001", "10001", "10001", "10001", "10001", "10001", "01110"),
        "T": ("11111", "00100", "00100", "00100", "00100", "00100", "00100"),
        "O": ("01110", "10001", "10001", "10001", "10001", "10001", "01110"),
    }
    pixel = .0007  # 4.9 mm high; no font, no texture.
    for text, angle in (("SEMI", 18.0), ("AUTO", -18.0)):
        theta = math.radians(angle)
        tick = Vector((-.0231, .006 - math.sin(theta) * .025, .014 + math.cos(theta) * .025))
        vertices, faces = [], []

        def quad(points):
            first = len(vertices)
            vertices.extend(L.xyz(point) for point in points)
            faces.append(tuple(range(first, first + 4)))

        for letter, char in enumerate(text):
            for row, bits in enumerate(glyphs[char]):
                for column, filled in enumerate(bits):
                    if filled != "1":
                        continue
                    z = .0408 + (letter * 6 + column) * pixel
                    y = tick.y + (2.5 - row) * pixel
                    # +Z cross +Y faces outward toward negative X.
                    quad([(-.0231, y, z), (-.0231, y, z + pixel), (-.0231, y + pixel, z + pixel), (-.0231, y + pixel, z)])
        radial = Vector((0, -math.sin(theta), math.cos(theta))) * .00175
        across = Vector((0, math.cos(theta), math.sin(theta))) * .00035
        quad([tick - radial - across, tick + radial - across, tick + radial + across, tick - radial + across])
        name = "selector_label_" + text.lower()
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(vertices, [], faces)
        mesh.update()
        label = bpy.data.objects.new(name, mesh)
        bpy.context.collection.objects.link(label)
        label.parent = L.MODEL_ROOT
        label.data.materials.append(L.PALETTE["paint"])
        label["text"] = text
        label["mode_rotation_degrees"] = angle
        label["tick_center_root_space_m"] = list(tick)
        label["glyph_height_m"] = 7 * pixel
        # The dark backing shares the receiver's material.
        L.box(name + "_backing", (-.02265, tick.y, .04885), (.0005, .0064, .018), "rubber", bevel=.0001)
