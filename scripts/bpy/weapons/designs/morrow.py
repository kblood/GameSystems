"""Morrow Heavy: the Nightfall Contracts heavy pistol, ported unchanged in shape from
NightfallContractsGodot tools/build_weapon_assets.py (MIT, same owner). Additions for the shared library: W1's left-side
support socket (x = -0.025), an accessory rail under the dust cover with attach_side, attach_optic on the slide (it rides
with part_mechanism) and the threaded-muzzle mount at attach_muzzle.

This file is also the reference for new designs: the helpers in wlib.py, the socket names and the SPEC fields.
"""

import math

SPEC = {"id": "morrow", "name": "Morrow Heavy", "kind": "firearm", "budget": 12000, "hands": 2, "pistol": True,
        "magazine": True, "lod1_ratio": .3}


def build(L):
    L.profile("Frame", [(-.177, .018), (-.169, .039), (.048, .039), (.050, .004), (.038, -.016), (.057, -.111), (.039, -.125),
                        (-.006, -.115), (-.024, -.025), (-.064, -.010), (-.170, -.007)], .036, "polymer", bevel=.002)
    L.grip_panels(top=-.022, bottom=-.112, width=.036)
    mechanism = L.empty("part_mechanism", (0, .050, .015), L.MODEL_ROOT, "moving_slide")
    L.profile("Slide_left", [(-.211, .035), (-.211, .057), (-.194, .072), (.034, .072), (.048, .059), (.048, .035)], .004, "steel",
              x=-.017, parent=mechanism)
    L.profile("Slide_right_front", [(-.211, .035), (-.211, .057), (-.194, .072), (-.074, .072), (-.074, .035)], .004, "steel",
              x=.017, parent=mechanism)
    L.profile("Slide_right_rear", [(-.028, .035), (-.028, .072), (.034, .072), (.048, .059), (.048, .035)], .004, "steel",
              x=.017, parent=mechanism)
    L.box("Slide_roof_front", (0, .069, -.140), (.030, .006, .128), "steel", mechanism)
    L.box("Slide_roof_rear", (0, .069, .007), (.030, .006, .068), "steel", mechanism)
    L.box("Slide_port_rail", (.017, .038, -.051), (.004, .006, .049), "steel", mechanism)
    L.box("Slide_breech_end", (0, .049, .043), (.030, .025, .007), "steel", mechanism)
    L.ring("Muzzle_crown", (0, .050, -.214), .010, .006, .012)
    L.ring("Barrel_visible", (0, .050, -.135), .009, .006, .149, "steel")
    L.box("Chamber_hood", (0, .054, -.053), (.027, .026, .040), "edge")
    for side in (-1, 1):
        for i in range(7):
            L.box("Slide_rear_serration", (side * .0192, .051, .028 - i * .005), (.0018, .023, .002), "polymer", mechanism, bevel=.0003)
        for i in range(4):
            L.box("Slide_front_serration", (side * .0192, .050, -.181 + i * .006), (.0018, .020, .002), "polymer", mechanism, bevel=.0003)
    L.trigger_guard()
    L.trigger()
    magazine = L.empty("part_magazine", (0, -.041, .014), L.MODEL_ROOT, "detachable_magazine")
    shell = L.profile("Magazine_body", [(-.012, -.025), (.017, -.025), (.036, -.115), (.008, -.120)], .025, "steel", parent=magazine)
    L.subtract_mesh(shell, L.profile("Magazine_cavity", [(-.008, -.020), (.013, -.020), (.031, -.111), (.012, -.113)], .020,
                                     "steel", parent=magazine, bevel=0))
    L.subtract_mesh(shell, L.profile("Magazine_window", [(-.003, -.028), (.009, -.028), (.025, -.108), (.013, -.108)], .032,
                                     "steel", parent=magazine, bevel=0))
    L.box("Magazine_base", (0, -.119, .022), (.034, .012, .047), "polymer", magazine)
    L.magazine_ammunition(magazine, (0, -.032, .004), (0, -.102, .020), 8, .0038, .020)
    for side in (-1, 1):
        L.rod("Frame_pin", (side * .018, .005, .023), (side * .0195, .005, .023), .003, "edge", vertices=12)
    L.box("Slide_release", (-.021, .020, .006), (.006, .006, .029), "steel")
    L.box("Magazine_release", (-.021, -.013, -.008), (.004, .010, .011), "edge")
    # Accessory rail under the dust cover (new for the library): lights and lasers mount here.
    L.rail(-.160, -.098, -.0105, width=.019, face="bottom", name="Dustcover_rail", mat="polymer")
    L.sights(-.181, .025, .076, mechanism)
    L.sockets({
        "grip_primary": (0, -.055, .017), "grip_support": (-.025, -.054, .014),
        "muzzle": (0, .050, -.221), "magazine_well": (0, -.103, .021), "magazine_insert": (0, -.041, .014),
        "mechanism": (0, .055, .015), "holster": (0, -.028, .015),
        # Side parts are modelled extending along their local +X (a long gun's right-hand rail). Under a pistol's dust
        # cover the socket turns -90 degrees about Z, so the part hangs down (local +X -> -Y), beam still along -Z.
        "side": ((0, -.0185, -.129), (0, 0, -math.pi / 2)),
    })
    # The optic plate sits in the slide roof behind the ejection port and moves with the slide.
    L.empty("attach_optic", (0, .072, -.004), mechanism, "optic_mount")
