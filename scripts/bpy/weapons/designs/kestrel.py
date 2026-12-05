"""Kestrel Service: the Nightfall Contracts service pistol, re-authored at full quality for the shared library.

A full-size, striker-fired, polymer-frame duty pistol (9 mm, 15 rounds). It keeps the OpenCity box model's identity (a
long dark slide over a deep polymer frame with a squared grip) and gets the Morrow family's construction: flat flanks
with chamfer bands, dark slide serrations, inset rubber grip panels with moulded ribs and fasteners, machined small parts.

Own identity: one raked plane runs down the slide nose and the dust cover (the family's raked nose); the slide steps in
by a millimetre ahead of the ejection port, so the front reads as a narrower beak; the serrations lean at the same rake.
The single Ceramic_oxide accent is the front sight insert (plus the hidden magazine follower, as on Morrow).

Slots: reddot on an optic plate in the slide roof (attach_optic rides on part_mechanism); supp-pistol or comp on
attach_muzzle; light, laser or combo on the dust-cover rail (attach_side, rotated like Morrow's); extmag stretches
part_magazine along its own +Y, which is tilted to the magazine axis; stock-brace clips into the heel lug at
attach_stock_mount and extends +Z.
"""

import importlib.util
import math
import sys
from pathlib import Path

SPEC = {"id": "kestrel", "name": "Kestrel Service", "kind": "firearm", "budget": 12000, "hands": 2, "pistol": True,
        "magazine": True, "lod1_ratio": .3}


def _helpers():
    name = "w2_b1_pistols_helpers"
    if name not in sys.modules:
        spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name("_b1-pistols.py"))
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        sys.modules[name] = module
    return sys.modules[name]


YB = .0465           # bore axis
SB, ST = .033, .0625  # slide bottom and top
RAKE = .158          # nose rake (metres back per metre of drop), shared with Vesper's shroud
GRIP = math.radians(19)
TAN = math.tan(GRIP)


def nose(y, top=.0580, z_top=-.1420):
    return z_top + (top - y) * RAKE


def back(y):
    """Backstrap line."""
    return .0255 + (.010 - y) * TAN


def mag_z(y):
    """Magazine centre line (parallel to the grip)."""
    return .0234 + (-.058 - y) * TAN


def build(L):
    H = _helpers()
    root = L.MODEL_ROOT

    # --- Slide (part_mechanism): a wide rear section with the ejection port, a narrower raked beak in front.
    slide = L.empty("part_mechanism", (0, .050, .015), root, "moving_slide")
    rear = H.slab(L, "Slide_rear", [(-.075, ST), (.036, ST), (.044, .0545), (.044, SB), (nose(SB, ST, -.075), SB)], .0255, .0018,
                  "steel", raw=True)
    H.cut(L, rear, H.cutter_box(L, (.0055, .054, -.050), (.029, .032, .032)))           # ejection port, right side and roof
    H.done(L, rear, "Slide_rear", "steel", slide, bevel=.0004)
    # The beak sits .3 mm under the rear section's roof and .3 mm above its floor: no coplanar overlap, a crisp step.
    NT, NB = ST - .0003, SB + .0003
    front = H.slab(L, "Slide_nose", [(nose(.0580), .0580), (-.1360, NT), (-.072, NT), (-.068, NB), (nose(NB), NB)], .0235, .0016,
                   "steel", raw=True)
    H.cut(L, front, H.cutter_rod(L, (0, YB, -.150), (0, YB, -.070), .0073, 20))
    H.done(L, front, "Slide_nose", "steel", slide, bevel=.0004)
    rake = (.059 - .036) * RAKE
    H.serrations(L, "Slide_rear_serration", .01285, .0125, 6, .0045, .036, .059, rake, parent=slide)
    H.serrations(L, "Slide_front_serration", .01185, -.1175, 4, .0045, .036, .057, rake, parent=slide)
    L.box("Extractor", (.0131, .0485, -.0275), (.0012, .0042, .011), "edge", slide, bevel=.0003)
    L.box("Striker_cover_plate", (0, .0435, .0444), (.0165, .0165, .0012), "edge", slide, bevel=.0003)
    # Optic plate in the roof behind the port (the reddot seats on its top face).
    L.box("Optic_plate", (0, ST + .0003, -.0075), (.0175, .0012, .038), "edge", slide, bevel=.0003)
    for z in (-.020, .005):
        L.rod("Optic_plate_screw", (0, ST + .0004, z), (0, ST + .0012, z), .0017, "steel", slide, vertices=10, bevel=0)
    H.low_sights(L, -.128, .030, ST + .0058, NT - .0004, ST, parent=slide, accent_front=True, rear_width=.020)
    L.empty("attach_optic", (0, ST + .0009, -.0075), slide, "optic_mount")

    # --- Barrel: crown, liner and the chamber hood that fills the port (static, like Morrow's).
    L.ring("Muzzle_crown", (0, YB, -.1415), .0072, .0045, .003, "edge", segments=24)
    L.ring("Barrel_visible", (0, YB, -.094), .0068, .0045, .094, "steel")
    L.box("Chamber_hood", (0, YB + .0035, -.050), (.0195, .0205, .036), "edge", bevel=.0006)

    # --- Polymer frame with the integral grip and beavertail.
    H.slab(L, "Frame", [
        (nose(SB, .0580, -.1420) + .0015, SB), (.046, SB), (.0505, .0300), (.0525, .0265), (.0420, .0245), (.0300, .0205),
        (back(.0165), .0165), (back(-.054), -.054), (back(-.054) + .0010, -.058), (-.0030, -.058), (-.0045, -.0545), (-.0179, -.012),
        (-.0215, .0150), (nose(.015, .0580, -.1420) + .0015, .015)], .027, .0018, "polymer", bevel=.0005)
    H.ring_slab(L, "Trigger_guard", [(-.0790, .0195), (-.0735, -.0180), (-.0230, -.0200), (-.0180, -.0080), (-.0200, .0195)], .0045,
                .0100, .0015, "polymer")
    L.rail(-.1290, -.0985, .0115, width=.019, face="bottom", name="Dustcover_rail", mat="polymer")

    def rib_z(y):
        return .0076 + (-.014 - y) * .41

    H.grip_panel(L, [(-.0120, -.010), (.0255, -.004), (.0420, -.050), (.0030, -.052)], .0138, 6, -.015, -.046, rib_z, .021, .41,
                 fasteners=[(-.009, .016), (-.047, .0255)])
    H.strap_ribs(L, "Front_strap_rib", (-.0179, -.012), (-.0045, -.0545), 6, .021)
    for y, z in ((.024, -.040), (.024, -.064), (.024, .030)):
        H.screw(L, .0135, y, z, .0019, sides=(-1, 1))
    H.slab(L, "Slide_stop", [(-.058, .0275), (-.030, .0275), (-.027, .0320), (-.034, .0330), (-.056, .0310)], .0022, .0005, "steel",
           x=-.0146)
    for side in (-1, 1):
        L.box("Takedown_lever", (side * .0141, .0255, -.072), (.0018, .004, .008), "edge", bevel=.0004)
    L.box("Magazine_release", (-.0140, .0045, -.0155), (.0030, .010, .0075), "edge", bevel=.0005)
    # Heel lug for the brace (its rear face is the stock mount).
    H.slab(L, "Brace_lug", [(.0420, -.0440), (.0482, -.0440), (.0482, -.0570), (.0472, -.0580), (.0440, -.0580)], .014, .0006, "steel")
    L.box("Brace_lug_slot", (0, -.0505, .0481), (.0060, .0070, .0004), "polymer", bevel=0)

    # --- Trigger.
    trigger = L.empty("part_trigger", (0, .013, -.037), root, "moving_trigger")
    H.slab(L, "Trigger_shoe", [(-.0330, .0160), (-.0400, .0160), (-.0418, .0060), (-.0424, -.0040), (-.0398, -.0100),
                               (-.0368, -.0096), (-.0378, -.0020), (-.0358, .0080)], .0072, .0008, "edge", parent=trigger)

    # --- Magazine: its node is tilted to the grip angle so +Y (the extmag stretch axis) runs along the body.
    top = .026
    magazine = L.empty("part_magazine", (0, top, mag_z(top)), root, "detachable_magazine", rotation=(-GRIP, 0, 0))
    shell = H.slab(L, "Magazine_body", [(mag_z(top) - .015, top), (mag_z(top) + .015, top), (mag_z(-.059) + .015, -.059),
                                        (mag_z(-.059) - .015, -.059)], .021, .0008, "steel", raw=True)
    H.cut(L, shell,
          H.cutter_slab(L, [(mag_z(top + .002) - .0125, top + .002), (mag_z(top + .002) + .0125, top + .002),
                            (mag_z(-.054) + .0125, -.054), (mag_z(-.054) - .0125, -.054)], .017),
          H.cutter_slab(L, [(mag_z(.012) + .002, .012), (mag_z(.012) + .008, .012), (mag_z(-.046) + .008, -.046),
                            (mag_z(-.046) + .002, -.046)], .025))
    H.done(L, shell, "Magazine_body", "steel", magazine)
    base = mag_z(-.062)
    H.slab(L, "Magazine_base", [(base - .0185, -.0580), (base + .0195, -.0580), (base + .0205, -.0640), (base + .0175, -.0675),
                                (base - .0180, -.0675), (base - .0200, -.0615)], .0265, .0012, "polymer", parent=magazine)
    L.magazine_ammunition(magazine, (0, .0235, mag_z(.0235)), (0, -.050, mag_z(-.050)), 15, .0045, .019)

    L.sockets({
        "grip_primary": (0, -.027, .0127), "grip_support": (-.025, -.027, .0100),
        "muzzle": (0, YB, -.143), "magazine_well": (0, -.058, .0234), "magazine_insert": (0, top, mag_z(top)),
        "mechanism": (0, .050, .020), "holster": (0, -.004, .008),
        # Morrow's rotated dust-cover side socket: the part hangs down (local +X -> -Y), beam still along -Z.
        "side": ((0, .0115 - .0075, -.11375), (0, 0, -math.pi / 2)),
        "stock_mount": (0, -.0505, .0482),
    })
