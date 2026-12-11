"""BladeArena's eight one-handed blades, ported into the shared weapon library.

Source: the blade generator ported upstream from the owner's BladeArena project, tools/blender/weapons/blades/ (make_blade.py
driven by build_blades.py), which writes <id>_high.glb -> LOD0, <id>_low.glb -> LOD1 and <id>_lod2.glb -> LOD2 into
build/blades (or $GS_BLADES_SRC). Run build_blades.py first. The blades are released CC0-1.0. Each GLB is one mesh with one baked, textured material (base colour,
ORM and normal maps) and UVs. The mesh is imported untouched except for three things:

1. It is turned from BladeArena's axes into W1's blade axes (OpenCity docs/W1_WEAPON_ANIMATION_NOTES.md section 3.1):
       BladeArena: blade +Y, edge +X (single edge: +X), flats +-Z, origin at the grip hold point
       W1:         tip -Z, edge -Y, spine +Y, flats +-X
   In game (glTF) space that is  +Y -> -Z,  +X -> -Y,  +Z -> +X, a proper rotation (det +1): a curved blade still bends away
   from its edge, so the saber's tip now curls up toward the spine.
2. obj["keep_uvs"] = True, so wlib.strip_uvs keeps the UVs the textures need.
3. The baked material is renamed `<id>_blade`. It is deliberately not one of wlib's roles, so finishes never touch it.

Everything else is authored here: the W1 sockets, measured from the mesh (the edge socket sits on the real edge line).
BladeArena numbers used for the sockets (weapons.json): guardTopY = 0.10 m for every blade (blade base), tipY, bladeLength.
"""
import math
import os
from pathlib import Path

import bpy
from mathutils import Matrix

SRC = Path(os.environ.get("GS_BLADES_SRC") or Path(__file__).resolve().parents[4] / "build" / "blades")
GUARD_TOP = .10          # BladeArena guardTopY: blade base, identical for every blade

# id: (name, tipY, main-hand grip centre y, support-hand grip centre y or None)
# Grip centres are the middle of the straight handle run measured on the mesh (cm slices), not the BladeArena origin: the
# origin is only the nominal hold point and sits up to 2.5 cm off the handle's middle.
BLADES = {
    "dagger": ("Dagger", .400, .022, None),
    "gladius": ("Gladius", .650, .012, None),
    "short_sword": ("Short Sword", .780, .006, None),     # a real 0.68 m short sword since the upstream port
    "arming_sword": ("Arming Sword", 1.100, .008, None),
    # Hand-and-a-half: the grip is 16.5 cm, so the main hand takes the guard side and the support hand the pommel side.
    "longsword": ("Longsword", 1.000, .020, -.065),
    "saber": ("Saber", .8995, .0, None),
    "rapier": ("Rapier", 1.100, -.005, None),
    "falchion": ("Falchion", .750, .015, None),
}
HOLSTER_ON_BACK = {"longsword"}

SPECS = [{"id": key, "name": value[0], "kind": "melee", "budget": 16000, "hands": 1, "magazine": False, "licence": "CC0-1.0"}
         for key, value in BLADES.items()]

# BladeArena (x, y, z) -> game (x', y', z') = (z, -x, -y), as a Blender-space matrix: Blender = (gx, -gz, gy).
_G = Matrix(((0, 0, 1), (-1, 0, 0), (0, -1, 0)))          # game <- BladeArena
_C = Matrix(((1, 0, 0), (0, 0, -1), (0, 1, 0)))           # Blender <- game
_REORIENT = (_C @ _G @ _C.inverted()).to_4x4()
assert abs(_G.determinant() - 1) < 1e-9


def g(p):
    """BladeArena (x, y, z) -> game (x, y, z)."""
    return (p[2], -p[0], -p[1])


def _bladearena(vertex):
    """An imported vertex (Blender space) in BladeArena's glTF axes."""
    return vertex.co.x, vertex.co.z, -vertex.co.y


def _import(L, weapon_id, quality):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(SRC / f"{weapon_id}_{quality}.glb"))
    imported = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in imported if o.type == "MESH"]
    assert len(meshes) == 1, (weapon_id, quality, [o.name for o in imported])
    for extra in imported:
        if extra.type != "MESH":
            bpy.data.objects.remove(extra, do_unlink=True)
    blade = meshes[0]
    blade.parent = None
    blade.matrix_world = Matrix.Identity(4)
    me = blade.data
    verts = [_bladearena(v) for v in me.vertices]
    me.transform(_REORIENT)
    me.update()
    blade.name = weapon_id + "_" + quality
    blade["keep_uvs"] = True
    assert len(me.materials) == 1
    me.materials[0].name = weapon_id + "_blade"
    blade.parent = L.MODEL_ROOT
    bpy.context.view_layer.update()
    blade.matrix_parent_inverse = L.MODEL_ROOT.matrix_world.inverted()
    return verts


def _edge_x(verts, y, step=.01):
    """Outermost +X (edge side) of the blade at height y, interpolated between 1 cm bins (blade rings are sparse)."""
    bins = {}
    for v in verts:
        if abs(v[1] - y) <= .06:
            k = round(v[1] / step)
            bins[k] = max(bins.get(k, -9), v[0])
    keys = sorted(bins)
    below = [k for k in keys if k * step <= y]
    above = [k for k in keys if k * step >= y]
    lo, hi = below[-1], above[0]
    if lo == hi:
        return bins[lo]
    t = (y - lo * step) / ((hi - lo) * step)
    return bins[lo] + (bins[hi] - bins[lo]) * t


def _tip(verts):
    top = max(v[1] for v in verts)
    near = [v for v in verts if v[1] >= top - .003]
    return (sum(v[0] for v in near) / len(near), top, 0.0)


_CACHE = {}


def _sockets(L, weapon_id, verts, quality):
    """LOD1 and LOD2 reuse the LOD0 sockets, so every file carries identical contact points."""
    if quality != "high" and weapon_id in _CACHE:
        L.sockets(_CACHE[weapon_id])
        return
    _, tip_y, grip, support = BLADES[weapon_id]
    length = tip_y - GUARD_TOP
    percussion_y = GUARD_TOP + length * 2 / 3
    tip = _tip(verts)
    spec = {
        "grip_primary": g((0, grip, 0)),
        # Blade base: on the centre line just above the guard top (guardTopY).
        "contact_base": g((0, GUARD_TOP + .01, 0)),
        "contact_tip": g(tip),
        # Edge line (+X in BladeArena, so -Y here) at the centre of percussion, two thirds along the blade.
        "contact_edge": g((_edge_x(verts, percussion_y), percussion_y, 0)),
        # Scabbard throat: the blade centre line where it leaves the guard.
        "holster": g((0, GUARD_TOP, 0)),
    }
    if support is not None:
        spec["grip_support"] = g((0, support, 0))
    if weapon_id == "dagger":
        # Reverse (icepick) grip: Nightfall's Shear frame, a half turn about X at the same handle point.
        spec["grip_reverse"] = (g((0, grip, 0)), (math.pi, 0, 0))
    _CACHE[weapon_id] = spec
    L.sockets(spec)


def _factory(weapon_id):
    def build(L):
        verts = _import(L, weapon_id, "high")
        _sockets(L, weapon_id, verts, "high")

    def build_lod1(L):
        verts = _import(L, weapon_id, "low")
        _sockets(L, weapon_id, verts, "low")

    def build_lod2(L):
        verts = _import(L, weapon_id, "lod2")
        _sockets(L, weapon_id, verts, "lod2")

    build.__name__ = "build_" + weapon_id
    build_lod1.__name__ = "build_lod1_" + weapon_id
    build_lod2.__name__ = "build_lod2_" + weapon_id
    return build, build_lod1, build_lod2


for _id in BLADES:
    globals()["build_" + _id], globals()["build_lod1_" + _id], globals()["build_lod2_" + _id] = _factory(_id)
