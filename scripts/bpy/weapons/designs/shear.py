"""Shear Field Knife: the Nightfall Contracts drop-point field knife, ported unchanged in shape from NightfallContractsGodot
tools/build_weapon_assets.py (MIT, same owner; shear()). Texture-free, so no detail was dropped.

Axes already follow W1's knife rules: tip toward -Z, edge toward -Y, spine +Y, flats +-X. Additions for the shared library:
the contact sockets sit on the real landmarks (edge socket on the cutting edge), attach_grip_reverse carries the icepick
frame (a half turn about X: +Y and -Z flip, +X stays across the knife) and attach_holster is the belt-left sheath point.
"""

import math

import bpy

SPEC = {"id": "shear", "name": "Shear Field Knife", "kind": "melee", "budget": 6000, "hands": 1, "magazine": False,
        "lod1_ratio": .4}


def faceted_blade(L, outline):
    """A flat 2.4 mm blade with ground facets that meet at a ridge: the edge is geometry, not a painted outline."""
    points = []
    for x in (-.0012, .0012):
        points += [L.xyz((x, y, z)) for z, y in outline]
    points.append(L.xyz((-.004, .007, -.120)))
    points.append(L.xyz((.004, .007, -.120)))
    n = len(outline)
    faces = []
    for i in range(n):
        j = (i + 1) % n
        faces += [(i, j, 2 * n), (i + n, 2 * n + 1, j + n), (i, i + n, j + n, j)]
    mesh = bpy.data.meshes.new("Faceted_blade")
    mesh.from_pydata(points, [], faces)
    mesh.update()
    ob = bpy.data.objects.new("Faceted_blade", mesh)
    bpy.context.collection.objects.link(ob)
    ob.parent = L.MODEL_ROOT
    ob.data.materials.append(L.PALETTE["edge"])
    # The blade stays flat shaded to keep the authored grind facets.
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    ob.select_set(False)
    return ob


def build(L):
    faceted_blade(L, [(-.060, -.017), (-.153, -.016), (-.217, .001), (-.181, .019), (-.070, .022), (-.060, .012)])
    L.profile("Blade_spine", [(-.066, .016), (-.176, .016), (-.181, .019), (-.070, .022)], .003, "steel", bevel=0)
    L.profile("Full_tang_handle", [(-.063, -.018), (.050, -.017), (.060, -.006), (.058, .016), (.034, .022), (-.048, .023),
                                   (-.063, .013)], .016, "steel", bevel=.0015)
    for side in (-1, 1):
        L.profile("Handle_scale", [(-.051, -.015), (.047, -.013), (.051, .013), (.032, .019), (-.045, .019)], .006, "polymer",
                  x=side * .010, bevel=.0015)
        for i in range(9):
            L.box("Handle_grip_rib", (side * .0133, .001, -.038 + i * .009), (.002, .023, .003), "rubber", bevel=.0004)
        for z in (-.038, .036):
            L.rod("Handle_fastener", (side * .013, 0, z), (side * .0145, 0, z), .003, "edge", vertices=12)
    L.box("Finger_stop", (0, -.006, -.056), (.029, .052, .009), "steel", bevel=.002)
    L.box("Pommel_inset", (0, .001, .055), (.020, .024, .008), "accent", bevel=.001)
    L.sockets({
        "grip_primary": (0, .001, 0),
        # The reverse (icepick) frame keeps +X across the knife and flips +Y and -Z, with the same handle point.
        "grip_reverse": ((0, .001, 0), (math.pi, 0, 0)),
        "contact_base": (0, 0, -.068), "contact_edge": (0, -.016, -.142), "contact_tip": (0, .001, -.217),
        "holster": (0, .002, -.058),
    })
