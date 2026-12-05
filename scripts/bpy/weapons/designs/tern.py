"""Tern Compact Carbine: the Nightfall Contracts carbine, ported unchanged in shape from NightfallContractsGodot
tools/build_weapon_assets.py (MIT, same owner; tern() with rifle_grip, rifle_magazine, handguard and tern_selector_labels).
The source is texture-free, so no detail was dropped.

Additions for the shared library: W1's sockets (grip_support at the handguard centre, stock at the butt plate, the rear sight
as a flip-up part_sight_folding that an optic hides), W2's mount sockets on real rails (a top rail on the receiver for
attach_optic, a bottom rail under the handguard for attach_under, a right-hand rail on the handguard for attach_side, the bore
exit for attach_muzzle) and part_magazine at its seated origin, so an extended magazine stretches it along +Y. The top rail is
the library's 21 mm wlib.rail() with 10 mm slots (the source rail was 26 mm wide with 16 mm slots); the front sight, the rear
sight foot and a hidden bed under the rail seat on it, so nothing floats.
"""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _nightfall_rifle as N  # noqa: E402

SPEC = {"id": "tern", "name": "Tern Compact Carbine", "kind": "firearm", "budget": 20000, "hands": 2, "pistol": False,
        "magazine": True, "lod1_ratio": .3}

RAIL_Y = .0865            # spine centre: the spine bottom (.083) rests on the receiver roof
RAIL_TOP = RAIL_Y + N.RAIL_TOP
SIGHT_HEIGHT = RAIL_TOP + .0145   # the front sight pedestal bottom rests on the rail surface
HANDGUARD = (-.303, -.209)


def build(L, lod=0):
    N_detail = lod == 0
    L.profile("Upper_receiver", [(-.230, .016), (-.230, .071), (-.208, .083), (.077, .083), (.087, .071), (.082, .016)], .045, "steel",
              bevel=.002)
    L.profile("Lower_receiver", [(-.189, .019), (.079, .019), (.052, -.012), (-.024, -.021), (-.084, -.013), (-.151, -.044),
                                 (-.181, -.031)], .041, "polymer", bevel=.002)
    N.rifle_grip(L)
    N.rifle_magazine(L, -.125, True, detail=N_detail)
    # Original short twin-strut shoulder support with an open central window.
    L.rod("Stock_top_strut", (0, .060, .071), (0, .037, .211), .010, "steel")
    L.rod("Stock_bottom_strut", (0, .013, .073), (0, -.052, .211), .009, "steel")
    L.box("Stock_shoulder_pad", (0, -.006, .221), (.046, .115, .025), "rubber", bevel=.004)
    L.box("Stock_cheek_piece", (0, .063, .139), (.040, .023, .094), "polymer", bevel=.003)
    N.handguard(L, *HANDGUARD, accent=True, detail=N_detail)
    L.ring("Exposed_barrel", (0, .052, -.316), .009, .004, .067, "steel")
    L.ring("Muzzle_device", (0, .052, -.350), .014, .006, .028, "steel")
    L.ring("Muzzle_crown", (0, .052, -.365), .014, .006, .003, "edge")
    # Top rail from the front sight to behind the rear sight; over the handguard (roof .082) a hidden bed carries it.
    N.top_rail(L, -.282, .057, RAIL_Y, -.282, -.209, .0825, .003)
    L.sights(-.271, .041, SIGHT_HEIGHT, folding_rear=True)
    N.sight_riser(L, RAIL_TOP, .041, SIGHT_HEIGHT)
    mount_z = N.handguard_rails(L, *HANDGUARD, (HANDGUARD[0] + HANDGUARD[1]) / 2)
    mechanism = L.empty("part_mechanism", (-.032, .059, -.054), L.MODEL_ROOT, "moving_charging_handle")
    L.rod("Charge_handle_stem", (-.020, .059, -.054), (-.043, .059, -.054), .004, "edge", mechanism)
    L.box("Charge_handle_pad", (-.043, .059, -.054), (.009, .016, .026), "polymer", mechanism)
    L.box("Charging_track", (-.023, .059, -.026), (.002, .014, .090), "polymer")
    L.box("Ejection_port_inset", (.023, .053, -.036), (.002, .028, .063), "polymer")
    L.box("Ejection_cover_rim", (.025, .033, -.036), (.004, .005, .064), "steel")
    L.box("Magazine_release", (.023, .002, -.108), (.006, .011, .021), "edge")
    selector = L.empty("part_selector", (-.024, .006, .014), L.MODEL_ROOT, "fire_selector")
    L.rod("Selector_pivot", (-.025, .006, .014), (-.028, .006, .014), .006, "edge", selector)
    L.box("Selector_lever", (-.029, .006, .024), (.004, .005, .023), "steel", selector)
    if lod == 0:
        N.selector_labels(L)
    mid = (HANDGUARD[0] + HANDGUARD[1]) / 2
    L.sockets({
        "grip_primary": (0, -.052, .015), "grip_support": (0, .023, mid),
        "muzzle": (0, .052, -.3665), "magazine_well": (0, -.028, -.125), "magazine_insert": (0, -.005, -.125),
        "mechanism": (-.044, .059, -.054), "holster": (0, .026, .082),
        "stock": (0, -.006, .2335),
        "optic": (0, RAIL_TOP, N.bar_z(-.282, .057, -.070)),
        "under": (0, N.UNDER_SURFACE_Y, mount_z),
        "side": (N.SIDE_SURFACE_X, N.HANDGUARD_RIB_Y + .002, mount_z),
    })


def build_lod1(L):
    """Authored LOD1: the same carbine without the selector lettering and the small moulded ribs, then decimated.
    (The generic decimation would shred the one-pixel lettering meshes.)"""
    build(L, lod=1)
    L.consolidate()
    L.make_lod1(SPEC["lod1_ratio"])
