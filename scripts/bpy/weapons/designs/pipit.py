"""Pipit Compact: an original subcompact carry pistol (9 mm, 10 rounds), the small sibling of Kestrel and Morrow.

Family traits: flat steel slide flanks with chamfer bands, raked rear serrations, the raked nose plane shared by Kestrel
and Vesper, Morrow's front-top chamfer (here steeper, a wedge nose), inset rubber grip panels with moulded ribs, machined
small parts and the Ceramic_oxide front sight insert as the one visible accent.

Own identity: a short two-finger grip completed by a stepped pinky-rest base pad, a short dust cover with a two-slot rail,
no front serrations, a tall beavertail tang for a high grip.

Slots: reddot on the slide-roof optic plate (attach_optic rides on part_mechanism); supp-pistol on attach_muzzle; laser on
the short dust-cover rail (attach_side, rotated like Morrow's); extmag stretches part_magazine along its own +Y, which is
tilted to the magazine axis.
"""

import importlib.util
import math
import sys
from pathlib import Path

SPEC = {"id": "pipit", "name": "Pipit Compact", "kind": "firearm", "budget": 12000, "hands": 2, "pistol": True,
        "magazine": True, "lod1_ratio": .3}


def _helpers():
    name = "w2_b1_pistols_helpers"
    if name not in sys.modules:
        spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name("_b1-pistols.py"))
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        sys.modules[name] = module
    return sys.modules[name]


YB = .0440
SB, ST = .031, .0585
RAKE = .158
GRIP = math.radians(18)
TAN = math.tan(GRIP)
DEPTH = .047          # grip depth along Z


def nose(y, top=.0535, z_top=-.1200):
    return z_top + (top - y) * RAKE


def back(y):
    return .0200 + (.008 - y) * TAN


def front(y):
    return back(y) - DEPTH


def mag_z(y):
    return back(y) - DEPTH / 2


def build(L):
    H = _helpers()
    root = L.MODEL_ROOT

    # --- Slide with a wedge nose (steep front-top chamfer over the raked face).
    slide = L.empty("part_mechanism", (0, .047, .010), root, "moving_slide")
    body = H.slab(L, "Slide", [(nose(.0535), .0535), (-.1100, ST), (.029, ST), (.036, .0515), (.036, SB), (nose(SB), SB)], .0225,
                  .0016, "steel", raw=True)
    H.cut(L, body,
          H.cutter_box(L, (.005, .051, -.045), (.027, .030, .026)),                 # ejection port
          H.cutter_rod(L, (0, YB, -.130), (0, YB, -.062), .0069, 20))               # muzzle opening
    H.done(L, body, "Slide", "steel", slide, bevel=.0004)
    H.serrations(L, "Slide_rear_serration", .01135, .0080, 5, .0045, .034, .0555, (.0555 - .034) * RAKE, parent=slide)
    L.box("Extractor", (.0116, .0455, -.0275), (.0012, .0040, .010), "edge", slide, bevel=.0003)
    L.box("Striker_cover_plate", (0, .0415, .0364), (.0150, .0150, .0012), "edge", slide, bevel=.0003)
    L.box("Optic_plate", (0, ST + .0003, -.010), (.0165, .0012, .036), "edge", slide, bevel=.0003)
    for z in (-.022, .002):
        L.rod("Optic_plate_screw", (0, ST + .0004, z), (0, ST + .0012, z), .0016, "steel", slide, vertices=10, bevel=0)
    H.low_sights(L, -.1045, .0220, ST + .0050, ST, ST, parent=slide, accent_front=True, rear_width=.018, front_len=.008)
    L.empty("attach_optic", (0, ST + .0009, -.010), slide, "optic_mount")

    # --- Barrel.
    L.ring("Muzzle_crown", (0, YB, -.1205), .0067, .0045, .003, "edge", segments=24)
    L.ring("Barrel_visible", (0, YB, -.0785), .0064, .0045, .080, "steel")
    L.box("Chamber_hood", (0, YB + .003, -.045), (.0180, .0190, .030), "edge", bevel=.0006)

    # --- Polymer frame, short grip and tall tang.
    H.slab(L, "Frame", [
        (nose(SB) + .0015, SB), (.038, SB), (.0420, .0285), (.0435, .0250), (.0340, .0235), (.0255, .0200), (back(.0145), .0145),
        (back(-.030), -.030), (back(-.030) + .0010, -.033), (front(-.033) + .0010, -.033), (front(-.030), -.030),
        (front(-.010), -.010), (-.0230, .013), (nose(.013) + .0015, .013)], .024, .0016, "polymer", bevel=.0005)
    H.ring_slab(L, "Trigger_guard", [(-.0730, .0175), (-.0680, -.0165), (-.0210, -.0180), (-.0150, -.0060), (-.0170, .0175)], .0045,
                .0095, .0014, "polymer")
    L.rail(-.1075, -.0870, .0095, width=.018, face="bottom", name="Dustcover_rail", mat="polymer")

    def rib_z(y):
        return mag_z(y) + .001

    H.grip_panel(L, [(front(-.008) + .006, -.008), (back(-.004) - .0045, -.004), (back(-.029) - .0045, -.029),
                     (front(-.030) + .0065, -.030)], .0120, 4, -.0115, -.0255, rib_z, .018, TAN, fasteners=[(-.0055, .0045)])
    H.strap_ribs(L, "Front_strap_rib", (front(-.010), -.010), (front(-.030), -.030), 3, .018, pitch_from=.25, pitch_to=.80)
    for y, z in ((.022, -.038), (.022, .024)):
        H.screw(L, .0120, y, z, .0017, sides=(-1, 1))
    H.slab(L, "Slide_stop", [(-.050, .0255), (-.028, .0255), (-.0255, .0295), (-.031, .0305), (-.048, .0290)], .0020, .0005, "steel",
           x=-.0130)
    for side in (-1, 1):
        L.box("Takedown_lever", (side * .0125, .0235, -.0625), (.0016, .0036, .007), "edge", bevel=.0004)
    L.box("Magazine_release", (-.0126, .0030, -.0175), (.0028, .009, .007), "edge", bevel=.0005)

    # --- Trigger.
    trigger = L.empty("part_trigger", (0, .011, -.036), root, "moving_trigger")
    H.slab(L, "Trigger_shoe", [(-.0320, .0140), (-.0390, .0140), (-.0408, .0040), (-.0412, -.0055), (-.0388, -.0105),
                               (-.0360, -.0100), (-.0368, -.0030), (-.0348, .0060)], .0068, .0008, "edge", parent=trigger)

    # --- Magazine with the pinky-rest base pad; its node is tilted to the grip so the extmag stretch runs along it.
    top = .024
    magazine = L.empty("part_magazine", (0, top, mag_z(top)), root, "detachable_magazine", rotation=(-GRIP, 0, 0))
    shell = H.slab(L, "Magazine_body", [(mag_z(top) - .0135, top), (mag_z(top) + .0135, top), (mag_z(-.034) + .0135, -.034),
                                        (mag_z(-.034) - .0135, -.034)], .0175, .0008, "steel", raw=True)
    H.cut(L, shell,
          H.cutter_slab(L, [(mag_z(top + .002) - .011, top + .002), (mag_z(top + .002) + .011, top + .002),
                            (mag_z(-.030) + .011, -.030), (mag_z(-.030) - .011, -.030)], .014),
          H.cutter_slab(L, [(mag_z(.010) + .002, .010), (mag_z(.010) + .007, .010), (mag_z(-.024) + .007, -.024),
                            (mag_z(-.024) + .002, -.024)], .022))
    H.done(L, shell, "Magazine_body", "steel", magazine)
    mz = mag_z(-.040)
    H.slab(L, "Magazine_base", [(mz - .0175, -.0330), (mz + .0185, -.0330), (mz + .0195, -.0380), (mz + .0150, -.0475),
                                (mz - .0130, -.0475), (mz - .0185, -.0415), (mz - .0215, -.0390), (mz - .0215, -.0355)],
           .0230, .0012, "polymer", parent=magazine)
    L.magazine_ammunition(magazine, (0, .0215, mag_z(.0215)), (0, -.028, mag_z(-.028)), 10, .0045, .019)

    L.sockets({
        "grip_primary": (0, -.024, mag_z(-.024)), "grip_support": (-.025, -.024, mag_z(-.024) - .0025),
        "muzzle": (0, YB, -.122), "magazine_well": (0, -.033, mag_z(-.033)), "magazine_insert": (0, top, mag_z(top)),
        "mechanism": (0, .047, .016), "holster": (0, -.004, .004),
        "side": ((0, .0095 - .0075, -.09725), (0, 0, -math.pi / 2)),
    })
