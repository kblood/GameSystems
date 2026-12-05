"""Vesper Six: an original six-shot double-action revolver with a 102 mm barrel and a full-length ejector shroud.

Family traits shared with Morrow, Kestrel and Pipit: flat steel flanks with a chamfer band, a raked nose (the shroud's
front face leans back like the pistols' slide noses), inset rubber grip panels with moulded ribs and fasteners, machined
small parts and a single Ceramic_oxide accent (the cylinder release).

Own identity: a straight top line from the hammer to the muzzle, a wedge-shaped underlug that tapers toward a flat rail
seat, an open slot through the lug that shows the ejector rod, and a faceted, flat-sided frame.

Moving parts: part_mechanism is the crane and swing-out cylinder; its origin is on the crane pivot, which runs along the
local Z axis (the cylinder swings out to the left about it). part_cylinder (child) turns about its own Z axis on each
double-action stroke; part_hammer pivots about X; part_trigger pivots about X at its top.
"""

import importlib.util
import math
import sys
from pathlib import Path

SPEC = {"id": "vesper", "name": "Vesper Six", "kind": "firearm", "budget": 12000, "hands": 2, "pistol": True,
        "magazine": False, "lod1_ratio": .3}


def _helpers():
    name = "w2_b1_pistols_helpers"
    if name not in sys.modules:
        spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name("_b1-pistols.py"))
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        sys.modules[name] = module
    return sys.modules[name]


YB = .046            # bore axis
RC = .019            # cylinder radius (38 mm)
PITCH = .0125        # chamber pitch radius
YC = YB - PITCH      # cylinder axis
CZR, CZF = 0.0, -.042  # cylinder rear and front faces
TOP = .060           # top strap and barrel rib
MUZZLE = -.1465      # crown front
LINE = .0665         # line of sight


def build(L):
    H = _helpers()
    root = L.MODEL_ROOT

    # --- Frame: one faceted steel side outline, then the cylinder window and the hammer slot are cut through it.
    frame = H.slab(L, "Frame", [
        (-.058, TOP), (.012, TOP), (.020, .0555), (.044, .046), (.054, .032), (.057, .022), (.059, .012), (.052, -.024),
        (.030, -.024), (.018, .002), (-.044, .002), (-.050, .007), (-.058, .010)], .028, .0018, "steel", raw=True)
    H.cut(L, frame,
          H.cutter_box(L, (0, (.0125 + .0545) / 2, (-.0455 + .0005) / 2), (.05, .042, .046)),   # cylinder window
          H.cutter_box(L, (0, .052, .032), (.009, .040, .038)))                                    # hammer slot
    H.done(L, frame, "Frame", "steel", bevel=.0005)
    # Recoil shield boss behind the cylinder (wider than the frame flats).
    L.lathe("Recoil_shield", (0, YC, .0045), [(-.004, 0), (-.004, .0163), (-.0028, .0176), (.0028, .0176), (.004, .0163), (.004, 0)],
            "steel", segments=28)

    # --- Barrel shroud with a raked nose, the wedge underlug and the ejector-rod slot.
    def nose(y):  # the raked front face: it leans back 0.158 m per metre of drop
        return -.1425 + (TOP - y) * .158

    # The rib sits .3 mm under the top strap, so the overlapping tops are never coplanar (and the joint reads as a seam).
    RIB = TOP - .0003
    rib = H.slab(L, "Barrel_rib", [(-.052, RIB), (nose(TOP), RIB), (nose(.040), .040), (-.052, .040)], .021, .0042, "steel", raw=True)
    H.cut(L, rib, H.cutter_rod(L, (0, YB, -.150), (0, YB, -.050), .0058, 20))
    H.done(L, rib, "Barrel_rib", "steel", bevel=.0005)
    lug = H.slab(L, "Underlug", [(-.052, .0425), (nose(.0425), .0425), (nose(.026), .026), (-.098, .026), (-.061, .017), (-.052, .017)],
                 .019, .0016, "steel", raw=True)
    H.cut(L, lug,
          H.cutter_rod(L, (0, YB, -.150), (0, YB, -.050), .0058, 20),
          H.cutter_box(L, (0, .03375, -.0785), (.03, .0095, .029)))     # the slot that shows the ejector rod
    H.done(L, lug, "Underlug", "steel", bevel=.0005)
    L.ring("Barrel_bore", (0, YB, -.094), .0064, .0045, .100, "edge")          # liner from the crown to the frame
    L.ring("Muzzle_crown", (0, YB, -.1445), .0071, .0045, .004, "edge", segments=24)
    L.ring("Forcing_cone", (0, YB, -.0465), .0062, .0045, .0074, "edge")      # barrel stub inside the window (gap .8 mm)
    L.rail(-.1345, -.1040, .0225, width=.019, face="bottom", name="Underlug_rail", mat="steel")

    # --- Optic plate milled into the top strap over the cylinder.
    L.box("Optic_plate", (0, TOP + .0003, -.022), (.016, .0012, .034), "edge", bevel=.0003)
    for z in (-.034, -.010):
        L.rod("Optic_plate_screw", (0, TOP + .0004, z), (0, TOP + .0012, z), .0017, "steel", vertices=10, bevel=0)

    # --- Crane (part_mechanism, origin on the pivot) and the cylinder (part_cylinder).
    crane = L.empty("part_mechanism", (-.004, .012, -.044), root, "swing_out_crane")
    H.front_slab(L, "Crane_yoke", [(.0050, YC + .0010), (.0030, YC + .0045), (-.0030, YC + .0045), (-.0075, YC - .0015),
                                   (-.0080, .0110), (-.0040, .0080), (.0005, .0110), (.0050, YC - .0060)],
                 .0030, .0006, "steel", z=-.0438, parent=crane)
    cylinder = L.empty("part_cylinder", (0, YC, (CZR + CZF) / 2), crane, "revolving_cylinder")
    body = H.lathe_raw(L, "Cylinder", (0, YC, 0), [(CZR, 0), (CZR, RC - .0014), (CZR - .0012, RC), (CZF + .0026, RC),
                                                   (CZF, RC - .0026), (CZF, 0)], segments=36, phase=math.radians(5))
    cutters = []
    for k in range(6):
        a = math.radians(90 + 60 * k)
        cx, cy = PITCH * math.cos(a), YC + PITCH * math.sin(a)
        cutters.append(H.cutter_rod(L, (cx, cy, CZR + .001), (cx, cy, CZF - .001), .0047, 16))
        b = math.radians(60 * k)
        fx, fy = (RC + .0006) * math.cos(b), YC + (RC + .0006) * math.sin(b)
        r = .0040
        flute = H.lathe_raw(L, "Cutter", (fx, fy, -.021), [(.010 + r, 0), (.010 + r * .7, r * .71), (.010, r), (-.010, r),
                                                           (-.010 - r * .7, r * .71), (-.010 - r, 0)], segments=12)
        cutters.append(flute)
    H.cut(L, body, *cutters)
    H.done(L, body, "Cylinder", "edge", cylinder)
    for k in range(6):
        a = math.radians(90 + 60 * k)
        cx, cy = PITCH * math.cos(a), YC + PITCH * math.sin(a)
        L.lathe("Cartridge", (cx, cy, 0), [(-.0012, 0), (-.0012, .0052), (0, .0052), (0, .0045), (-.026, .0045), (-.026, .0044),
                                           (-.031, .0040), (-.035, .0022), (-.0355, 0)], "steel", cylinder, segments=10)
    for k in range(6):  # cylinder stop notches, one per chamber, near the rear face
        H.tangent_block(L, "Cylinder_stop_notch", (0, YC, CZR - .0075), RC - .0004, math.radians(90 + 60 * k), .0032, .0012, .0050,
                        "polymer", cylinder)
    # Ejector rod, coaxial with the cylinder, visible through the underlug slot.
    L.rod("Ejector_rod", (0, YC, CZF + .002), (0, YC, -.088), .0026, "edge", cylinder, vertices=12)
    L.lathe("Ejector_rod_head", (0, YC, -.091), [(.003, 0), (.003, .0031), (.0015, .0035), (-.0025, .0035), (-.003, .0028),
                                                  (-.003, 0)], "edge", cylinder, segments=12)

    # --- Hammer (pivots about X) and the double-action trigger.
    hammer = L.empty("part_hammer", (0, .031, .031), root, "hammer")
    H.slab(L, "Hammer", [(.017, .046), (.019, .054), (.030, .0595), (.044, .0615), (.050, .0600), (.049, .0565), (.040, .0530),
                         (.037, .040), (.036, .026), (.026, .024), (.020, .034)], .0075, .0008, "edge", parent=hammer)
    for i in range(4):
        t = .15 + .23 * i
        z, y = .030 + (.044 - .030) * t, .0595 + (.0615 - .0595) * t
        L.box("Hammer_spur_serration", (0, y + .0001, z), (.0068, .0012, .0011), "polymer", hammer, bevel=0)
    trigger = L.empty("part_trigger", (0, .004, -.007), root, "moving_trigger")
    H.slab(L, "Trigger_blade", [(-.003, .006), (-.010, .006), (-.0135, .000), (-.0155, -.010), (-.0140, -.020), (-.0095, -.0195),
                                (-.0100, -.010), (-.0070, -.002), (-.003, .000)], .0078, .0009, "edge", parent=trigger)
    H.ring_slab(L, "Trigger_guard", [(-.0475, .0058), (-.0405, -.0290), (.022, -.0315), (.026, -.016), (.020, .0058)], .0046,
                .0105, .0015, "steel")

    # --- Grip: polymer stocks with inset rubber panels (Morrow's grip language) on a raked revolver grip.
    H.slab(L, "Grip_stock", [(.012, .004), (.036, .006), (.052, .018), (.0585, .017), (.0600, .006), (.0680, -.020), (.0830, -.060),
                             (.0905, -.0760), (.0915, -.0810), (.0420, -.0810), (.0390, -.0770), (.0330, -.0600),
                             (.0225, -.0300), (.0130, .0020)], .034, .0035, "polymer", bevel=.0004)

    def rib_z(y):
        return .0420 + (-.010 - y) * .37

    H.grip_panel(L, [(.0250, -.008), (.0570, -.004), (.0790, -.064), (.0430, -.069)], .0175, 7, -.016, -.062, rib_z, .020, .37,
                 fasteners=[(-.012, .0415), (-.062, .0605)])

    # --- Cylinder release (the one Ceramic_oxide accent) and frame screws.
    H.slab(L, "Cylinder_release", [(.010, .031), (.022, .031), (.024, .037), (.014, .040), (.010, .037)], .003, .0006, "accent",
           x=-.0152)
    H.slab(L, "Side_plate", [(.011, .049), (.019, .0525), (.040, .0445), (.049, .031), (.0505, .014), (.032, .0045), (.011, .0060)],
           .0012, .0004, "steel", x=.0142)
    H.screw(L, .0148, .040, .034)
    H.screw(L, .0148, .012, .018)

    # --- Sights and sockets.
    H.low_sights(L, -.134, .006, LINE, RIB - .0004, TOP, rear_width=.016)
    L.sockets({
        "grip_primary": (0, -.040, .0490), "grip_support": (-.025, -.039, .0470),
        "muzzle": (0, YB, MUZZLE), "mechanism": (-.019, YC, -.021), "holster": (0, -.010, .040),
        # Under the underlug the side socket turns -90 degrees about Z (as Morrow's dust cover), so a laser hangs down.
        "side": ((0, .0225 - .0075, -.11925), (0, 0, -math.pi / 2)),
        "optic": (0, TOP + .0009, -.022),
    })
