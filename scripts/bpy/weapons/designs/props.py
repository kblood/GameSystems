"""Realistic melee props from tools/blender/weapons/props/make_melee_prop.py: Shear Field Knife v2, Ash Bat v2, and the
Pry Bar and Steel Pipe re-surfaced with baked PBR.

Run the generator first (it writes build/props/<id>_high.glb, <id>_low.glb and <id>_lod2.glb, or $GS_PROPS_SRC):

    C:/Tools/Blender/blender.exe -b --factory-startup --python tools/blender/weapons/props/make_melee_prop.py -- --id shear

Each GLB is one mesh with one baked material (base colour, ORM and, for LOD0/LOD1, a normal map). The generator already
works in the library's W1 frame, so this module only imports the meshes, keeps their UVs (obj["keep_uvs"]), names the
material `<id>_body` (not a finish role, so finishes leave it alone) and authors the W1 sockets. Socket positions are the
ones the retired designs used (_shear_nightfall.py, _bat_v1.py, _crowbar_w2.py, _pipe_w2.py), so OpenCity's held placement does not move.
Released CC0-1.0.
"""
import math
import os
from pathlib import Path

import bpy
from mathutils import Matrix

SRC = Path(os.environ.get("GS_PROPS_SRC") or Path(__file__).resolve().parents[4] / "build" / "props")

SOCKETS = {
    "shear": {
        "grip_primary": (0, .001, 0),
        # Reverse (icepick) grip: a half turn about X at the same handle point (+Y and -Z flip, +X stays across the knife).
        "grip_reverse": ((0, .001, 0), (math.pi, 0, 0)),
        "contact_base": (0, 0, -.068), "contact_edge": (0, -.0105, -.150), "contact_tip": (0, .002, -.217),
        "holster": (0, .002, -.058),
    },
    "bat": {
        "grip_primary": (0, 0, -.095), "grip_support": (0, 0, -.205),
        "contact_base": (0, 0, -.56), "contact_tip": (0, 0, -.76), "holster": (0, 0, -.42),
    },
    # crowbar and pipe keep the W2 geometry (src/weapons/props/<id>_geometry.glb), so their sockets are unchanged
    "crowbar": {
        "grip_primary": (0, 0, -.17), "contact_base": (0, 0, -.40), "contact_tip": (0, -.05, -.595), "holster": (0, 0, -.27),
    },
    "pipe": {
        "grip_primary": (0, 0, -.095), "grip_support": (0, 0, -.215),
        "contact_base": (0, 0, -.38), "contact_tip": (0, 0, -.54), "holster": (0, 0, -.29),
    },
}
NAMES = {"shear": "Shear Field Knife", "bat": "Ash Bat", "crowbar": "Pry Bar", "pipe": "Steel Pipe"}
HANDS = {"shear": 1, "bat": 2, "crowbar": 1, "pipe": 2}

SPECS = [{"id": key, "name": NAMES[key], "kind": "melee", "budget": 12000, "hands": HANDS[key], "magazine": False,
          "licence": "CC0-1.0"} for key in SOCKETS]


def _import(L, weapon_id, quality):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(SRC / f"{weapon_id}_{quality}.glb"))
    imported = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in imported if o.type == "MESH"]
    assert len(meshes) == 1, (weapon_id, quality, [o.name for o in imported])
    for extra in imported:
        if extra.type != "MESH":
            bpy.data.objects.remove(extra, do_unlink=True)
    ob = meshes[0]
    ob.parent = None
    ob.matrix_world = Matrix.Identity(4)
    ob.name = f"{weapon_id}_{quality}"
    ob["keep_uvs"] = True
    assert len(ob.data.materials) == 1
    ob.data.materials[0].name = weapon_id + "_body"
    ob.parent = L.MODEL_ROOT
    bpy.context.view_layer.update()
    ob.matrix_parent_inverse = L.MODEL_ROOT.matrix_world.inverted()


def _factory(weapon_id):
    def make(quality):
        def build(L):
            _import(L, weapon_id, quality)
            L.sockets(SOCKETS[weapon_id])
        return build
    b0, b1, b2 = make("high"), make("low"), make("lod2")
    b0.__name__, b1.__name__, b2.__name__ = f"build_{weapon_id}", f"build_lod1_{weapon_id}", f"build_lod2_{weapon_id}"
    return b0, b1, b2


for _id in SOCKETS:
    globals()["build_" + _id], globals()["build_lod1_" + _id], globals()["build_lod2_" + _id] = _factory(_id)
