"""Rook Scout Rifle: the Nightfall Contracts marksman rifle, ported unchanged in shape from NightfallContractsGodot
tools/build_weapon_assets.py (MIT, same owner; rook() with rifle_grip, rifle_magazine and handguard). The source is
texture-free, so no detail was dropped.

Additions for the shared library: W1's sockets (grip_support at the handguard centre, stock at the butt plate, the rear sight
as a flip-up part_sight_folding that an optic hides), W2's mount sockets on real rails (a top rail on the receiver for
attach_optic, a bottom rail under the handguard for attach_under, a right-hand rail on the handguard for attach_side, the bore
exit for attach_muzzle) and part_magazine at its seated origin, so an extended magazine stretches it along +Y. The top rail is
the library's 21 mm wlib.rail() with 10 mm slots (the source rail was 26 mm wide with 16 mm slots) and now rests on the receiver
roof, with a hidden bed carrying it over the lower handguard roof; the front sight and the rear sight foot seat on it.
"""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _nightfall_rifle as N  # noqa: E402

SPEC = {"id": "rook", "name": "Rook Scout Rifle", "kind": "firearm", "budget": 20000, "hands": 2, "pistol": False,
        "magazine": True, "lod1_ratio": .3}

RAIL_Y = .0905            # spine centre: the spine bottom (.087) rests on the receiver roof
RAIL_TOP = RAIL_Y + N.RAIL_TOP
SIGHT_HEIGHT = RAIL_TOP + .0145   # the front sight pedestal bottom rests on the rail surface
HANDGUARD = (-.444, -.226)
ACCESSORY_Z = -.370       # the grip and the side light sit on the forward half of the handguard


def build(L, lod=0):
    detail = lod == 0
    L.profile("Upper_receiver", [(-.249, .019), (-.243, .087), (.083, .087), (.096, .059), (.081, .019)], .048, "steel", bevel=.002)
    L.profile("Lower_receiver", [(-.209, .020), (.084, .020), (.036, -.019), (-.023, -.021), (-.091, -.022), (-.164, -.037),
                                 (-.197, -.026)], .043, "polymer", bevel=.002)
    N.rifle_grip(L)
    N.rifle_magazine(L, -.135, False, detail=detail)
    # Long open stock: separate top and lower webs, ergonomic raised cheek pad.
    L.profile("Stock_top_web", [(.080, .064), (.285, .059), (.302, .033), (.077, .032)], .030, "polymer", bevel=.002)
    L.profile("Stock_lower_web", [(.085, .002), (.104, -.015), (.277, -.060), (.289, -.039)], .027, "polymer", bevel=.002)
    L.box("Stock_shoulder_pad", (0, -.006, .303), (.048, .142, .027), "rubber", bevel=.004)
    L.box("Stock_cheek_pad", (0, .071, .204), (.044, .025, .129), "accent", bevel=.003)
    N.handguard(L, *HANDGUARD, detail=detail)
    L.ring("Exposed_barrel", (0, .053, -.472), .009, .004, .113, "steel")
    L.ring("Muzzle_sleeve", (0, .053, -.534), .014, .006, .030, "steel")
    L.ring("Muzzle_crown", (0, .053, -.551), .014, .006, .005, "edge")
    # Top rail from the front sight to behind the rear sight; over the handguard (roof .082) a hidden bed carries it.
    N.top_rail(L, -.426, .061, RAIL_Y, -.426, -.243, .0845, .009)
    L.sights(-.415, .044, SIGHT_HEIGHT, folding_rear=True)
    N.sight_riser(L, RAIL_TOP, .044, SIGHT_HEIGHT)
    # 100 mm accessory rails keep the triangle budget
    mount_z = N.handguard_rails(L, ACCESSORY_Z - .055, ACCESSORY_Z + .055, ACCESSORY_Z)
    mechanism = L.empty("part_mechanism", (-.034, .060, -.065), L.MODEL_ROOT, "moving_charging_handle")
    L.rod("Charge_handle_stem", (-.023, .060, -.065), (-.046, .060, -.065), .004, "edge", mechanism)
    L.box("Charge_handle_pad", (-.047, .060, -.065), (.010, .017, .028), "polymer", mechanism)
    L.box("Charging_track", (-.025, .060, -.035), (.002, .014, .102), "polymer")
    L.box("Ejection_port_inset", (.025, .054, -.057), (.002, .028, .071), "polymer")
    L.box("Ejection_cover_rim", (.027, .034, -.057), (.004, .005, .072), "steel")
    L.box("Magazine_release", (.025, .002, -.115), (.006, .011, .022), "edge")
    selector = L.empty("part_selector", (-.026, .007, .019), L.MODEL_ROOT, "fire_selector")
    L.rod("Selector_pivot", (-.026, .007, .019), (-.029, .007, .019), .006, "edge", selector)
    L.box("Selector_lever", (-.030, .007, .029), (.004, .005, .023), "steel", selector)
    mid = (HANDGUARD[0] + HANDGUARD[1]) / 2
    L.sockets({
        "grip_primary": (0, -.052, .015), "grip_support": (0, .023, mid),
        "muzzle": (0, .053, -.5535), "magazine_well": (0, -.030, -.135), "magazine_insert": (0, -.006, -.135),
        "mechanism": (-.048, .060, -.065), "holster": (0, .027, .085),
        "stock": (0, -.006, .3165),
        "optic": (0, RAIL_TOP, N.bar_z(-.426, .061, -.115)),
        "under": (0, N.UNDER_SURFACE_Y, mount_z),
        "side": (N.SIDE_SURFACE_X, N.HANDGUARD_RIB_Y + .002, mount_z),
    })


def build_lod1(L):
    """Authored LOD1: the same rifle without the small moulded ribs, then decimated."""
    build(L, lod=1)
    L.consolidate()
    L.make_lod1(SPEC["lod1_ratio"])
