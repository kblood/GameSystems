"""Morrow Heavy: the Nightfall Contracts heavy pistol (NightfallContractsGodot tools/build_weapon_assets.py, MIT, same
owner), re-authored at the B1 pistol family's finish (Kestrel, Pipit, Vesper) and brought to its catalog dimensions
(0.26 x 0.16 x 0.036 m, 0.15 m barrel).

A large-frame, hammer-fired, single-stack service pistol (8 rounds of pistol-11). Own identity, kept from the Nightfall
original and set apart from Kestrel:
- a long two-tier slide: a full-width lower body and a narrower upper deck with a steep chamfered nose, divided by a
  shoulder line that runs the full length; vertical (not raked) serrations; a dark anti-glare rib on the roof;
- a deep, square full-length dust cover with the accessory rail under it;
- an upright 12 degree grip (Kestrel's is 19) with a steel beavertail grip safety, an exposed spur hammer, a thumb
  safety, a round magazine release and a grooved steel mainspring housing;
- a squared trigger guard around a straight, flat-faced sliding trigger blade (part_trigger);
- checkered rubber grip panels with two bushings each, ribbed front strap.
The single Ceramic_oxide accent is the front sight insert (plus the hidden magazine follower, as on the rest of the pack).

Slots: reddot on the optic plate in the slide roof (attach_optic rides on part_mechanism); supp-pistol or comp on
attach_muzzle; light, laser or combo on the dust-cover rail (attach_side, rotated -90 degrees about Z so a side part
hangs down); extmag stretches part_magazine along its +Y.

This file is also the reference for new designs: the helpers in wlib.py, the socket names and the SPEC fields.
"""

import importlib.util
import math
import sys
from pathlib import Path

SPEC = {"id": "morrow", "name": "Morrow Heavy", "kind": "firearm", "budget": 12000, "hands": 2, "pistol": True,
        "magazine": True, "lod1_ratio": .3}


def _helpers():
    name = "w2_b1_pistols_helpers"
    if name not in sys.modules:
        spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name("_b1-pistols.py"))
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        sys.modules[name] = module
    return sys.modules[name]


YB = .050             # bore axis
SB, SH, ST = .033, .0635, .0710  # slide bottom, shoulder line, slide roof
ZF, ZR = -.2190, .0320           # slide front and rear faces
BREECH = -.0695       # breech face: the barrel runs from the crown (-.220) to here, 0.15 m
FS = .0108            # frame underside in the trigger opening
GB = -.069            # grip bottom (the magazine base plate hangs to -.073)
MT = .014             # magazine top when seated
TAN = math.tan(math.radians(12))


def zf(y):
    """Front strap line."""
    return -.0300 + (.006 - y) * TAN


def zb(y):
    """Backstrap line (the grip is 48 mm deep, front to back)."""
    return .0340 - (y + .069) * TAN


def mc(y):
    """Magazine centre line, halfway between the straps."""
    return (zf(y) + zb(y)) / 2


def nose(y):
    """The chamfered slide nose: from the front face at y = .0600 up to the roof 14 mm further back."""
    return ZF + (y - .0600) * (.0140 / (ST - .0600))


def checkering(L, name, side, x_surface, rows, cols, y0, y1, z_front, z_back, half_z=.0029, half_y=.0031, height=.0011,
               mat="rubber"):
    """A field of raised four-sided pyramids (checkering) on one grip flank. `z_front(y)`/`z_back(y)` bound each row."""
    verts, faces = [], []
    for r in range(rows):
        y = y0 + (y1 - y0) * r / max(1, rows - 1)
        a, b = z_front(y), z_back(y)
        for c in range(cols):
            z = a + (b - a) * c / max(1, cols - 1)
            base = len(verts)
            for dz, dy in ((0, half_y), (half_z, 0), (0, -half_y), (-half_z, 0)):
                verts.append(L.xyz((side * x_surface, y + dy, z + dz)))
            verts.append(L.xyz((side * (x_surface + height), y, z)))
            faces += [(base + i, base + (i + 1) % 4, base + 4) for i in range(4)]
    return L.finish(L._new_mesh(name, verts, faces), name, mat)


def build(L):
    H = _helpers()
    root = L.MODEL_ROOT

    # --- Slide (part_mechanism): a full-width lower body and a narrower upper deck with the chamfered nose.
    slide = L.empty("part_mechanism", (0, .050, .015), root, "moving_slide")
    port = ((.0055, .0575, (BREECH - .0360 + BREECH) / 2), (.029, .031, .0360))
    lower = H.slab(L, "Slide_lower", [(ZF, SB), (ZF, .0600), (nose(SH), SH), (ZR, SH), (ZR, SB)], .0320, .0016, "steel", raw=True)
    H.cut(L, lower, H.cutter_box(L, *port), H.cutter_rod(L, (0, YB, ZF - .006), (0, YB, ZF + .012), .0078, 24))
    H.done(L, lower, "Slide_lower", "steel", slide, bevel=.0004)
    upper = H.slab(L, "Slide_upper", [(nose(SH - .0005), SH - .0005), (nose(ST), ST), (ZR - .0030, ST), (ZR, ST - .0035),
                                      (ZR, SH - .0005)], .0280, .0022, "steel", raw=True)
    H.cut(L, upper, H.cutter_box(L, *port))
    H.done(L, upper, "Slide_upper", "steel", slide, bevel=.0004)
    # Vertical cocking serrations on the lower body, both flanks (dark recessed cuts, the pack's style).
    H.serrations(L, "Slide_rear_serration", .0160, .0015, 7, .0042, SB + .0035, SH - .0030, parent=slide)
    H.serrations(L, "Slide_front_serration", .0160, -.2005, 5, .0050, SB + .0035, SH - .0030, parent=slide)
    L.box("Extractor", (.0161, .0555, BREECH + .0065), (.0012, .0045, .011), "edge", slide, bevel=.0003)
    L.box("Firing_pin_plate", (0, .0480, ZR + .0004), (.0150, .0200, .0012), "edge", slide, bevel=.0003)
    L.rod("Firing_pin_end", (0, .0500, ZR + .0008), (0, .0500, ZR + .0014), .0022, "steel", slide, vertices=12, bevel=0)
    L.box("Slide_top_rib", (0, ST + .0004, -.1415), (.0080, .0010, .0660), "polymer", slide, bevel=.0002)
    # Optic plate in the roof behind the port (the reddot seats on its top face, attach_optic).
    L.box("Optic_plate", (0, ST + .0003, -.0040), (.0200, .0014, .0400), "edge", slide, bevel=.0003)
    for z in (-.018, .010):
        L.rod("Optic_plate_screw", (0, ST + .0005, z), (0, ST + .0013, z), .0018, "steel", slide, vertices=10, bevel=0)
    # Dovetailed sights (the bases are wider than the posts and sit in the roof).
    for z, length in ((-.181, .0110), (.025, .0120)):
        H.front_slab(L, "Sight_dovetail", [(-.0110, ST - .0030), (.0110, ST - .0030), (.0080, ST + .0012), (-.0080, ST + .0012)],
                     length, .0004, "edge", z=z, parent=slide)
    H.low_sights(L, -.181, .025, .084, ST + .0010, ST - .0030, parent=slide, accent_front=True, front_len=.0095, rear_len=.0100,
                 rear_width=.0200)
    L.empty("attach_optic", (0, .072, -.004), slide, "optic_mount")

    # --- Barrel (static, like the rest of the pack): crown, liner and the chamber hood that fills the port.
    L.ring("Muzzle_crown", (0, YB, -.2190), .0074, .0057, .0020, "edge", segments=24)
    hood_front = BREECH - .0340
    L.ring("Barrel_visible", (0, YB, (-.2180 + hood_front) / 2), .0074, .0057, hood_front + .2180, "steel", segments=20)
    L.box("Chamber_hood", (0, .0540, BREECH - .0170), (.0210, .0300, .0340), "edge", bevel=.0006)

    # --- Frame (polymer): deep square dust cover, squared guard opening, upright grip; the tang is covered by the
    # steel beavertail.
    H.slab(L, "Frame", [
        (-.1800, SB), (-.1800, -.0010), (-.1770, -.0070), (-.0790, -.0070), (-.0770, .0040), (-.0740, FS), (-.0345, FS),
        (zf(.006), .006), (zf(-.0660), -.0660), (zf(-.0660) + .0030, GB), (zb(GB) - .0030, GB), (zb(-.0660), -.0660),
        (zb(.006), .006), (.0195, .0130), (.0230, .0200), (.0280, .0235), (.0330, .0250), (.0330, SB)],
        .0300, .0018, "polymer", bevel=.0005)
    H.ring_slab(L, "Trigger_guard", [(-.0830, FS + .0048), (-.0800, -.0265), (-.0340, -.0285), (zf(-.0190) + .0017, -.0190),
                                     (-.0320, FS + .0048)], .0050, .0120, .0015, "polymer")
    # A raised flat on each dust-cover flank, echoing the slide's shoulder line.
    H.slab(L, "Dustcover_flat", [(-.1765, .0265), (-.0885, .0265), (-.0865, .0245), (-.0865, .0035), (-.0885, .0015), (-.1745, .0015),
                                 (-.1765, .0035)], .0312, .0005, "polymer")
    L.rail(-.160, -.098, -.0105, width=.019, face="bottom", name="Dustcover_rail", mat="polymer")
    H.slab(L, "Beavertail", [(.0200, .0305), (.0425, .0305), (.0442, .0292), (.0446, .0268), (.0434, .0243), (.0395, .0222),
                             (.0335, .0195), (.0275, .0158), (.0228, .0112), (.0198, .0070), (.0186, .0055)], .0310, .0010, "steel",
           bevel=.0003)
    # Exposed ring hammer: a round spur with a real hole through it.
    hammer = H.slab(L, "Hammer", [(.0325, .0300), (.0368, .0300), (.0378, .0380), (.0410, .0452), (.0432, .0490), (.0436, .0525),
                                  (.0420, .0555), (.0390, .0565), (.0362, .0552), (.0345, .0510), (.0328, .0420)], .0085, .0008,
                    "edge", raw=True)
    H.cut(L, hammer, H.cutter_rod(L, (-.008, .0518, .0397), (.008, .0518, .0397), .0021, 14))
    H.done(L, hammer, "Hammer", "edge", bevel=.0003)

    # Grip: checkered rubber panels with bushings, ribbed front strap, grooved steel mainspring housing.
    for side in (-1, 1):
        x = side * .0153
        H.slab(L, "Inset_grip_panel", [(zf(-.0040) + .0060, -.0040), (zb(-.0040) - .0070, -.0040), (zb(-.0065) - .0048, -.0065),
                                       (zb(-.0615) - .0048, -.0615), (zb(-.0640) - .0070, -.0640), (zf(-.0640) + .0065, -.0640),
                                       (zf(-.0615) + .0043, -.0615), (zf(-.0065) + .0043, -.0065)], .0030, .0008, "rubber", x=x)
        checkering(L, "Grip_checkering", side, .0168, 7, 6, -.0135, -.0555, lambda y: zf(y) + .0090, lambda y: zb(y) - .0095)
        for fy in (-.0085, -.0595):
            fz = mc(fy) + .0010
            L.rod("Grip_bushing", (side * .0163, fy, fz), (side * .0176, fy, fz), .0032, "edge", vertices=14, bevel=0)
            L.rod("Grip_screw", (side * .0170, fy, fz), (side * .0178, fy, fz), .0020, "steel", vertices=10, bevel=0)
    H.strap_ribs(L, "Front_strap_rib", (zf(-.0300), -.0300), (zf(-.0660), -.0660), 7, .0220, pitch_from=.08, pitch_to=.92)
    H.slab(L, "Mainspring_housing", [(zb(-.0320) - .0040, -.0320), (zb(-.0320) + .0008, -.0320), (zb(-.0675) + .0008, -.0675),
                                     (zb(-.0675) - .0040, -.0675)], .0230, .0006, "steel", bevel=.0002)
    for i in range(6):
        y = -.0365 + i * -.0050
        z = zb(y) + .0008
        L.profile("Mainspring_groove", [(z - .0005, y - .0009), (z + .0006, y - .0009), (z + .0006, y + .0009), (z - .0005, y + .0009)],
                  .0190, "polymer", bevel=0)

    # Controls and pins (left side controls, pin ends on both flanks).
    H.slab(L, "Slide_stop", [(-.0840, .0235), (-.0500, .0262), (-.0472, .0298), (-.0500, .0322), (-.0780, .0318), (-.0850, .0285)],
           .0022, .0005, "steel", x=-.0161)
    L.rod("Slide_stop_boss", (-.0160, .0262, -.0805), (-.0174, .0262, -.0805), .0034, "steel", vertices=14, bevel=0)
    H.slab(L, "Thumb_safety", [(.0030, .0240), (.0175, .0240), (.0192, .0268), (.0180, .0300), (.0010, .0300), (-.0045, .0292),
                               (-.0030, .0258)], .0022, .0005, "steel", x=-.0161)
    L.rod("Thumb_safety_boss", (-.0160, .0272, .0150), (-.0174, .0272, .0150), .0030, "steel", vertices=14, bevel=0)
    L.rod("Magazine_release", (-.0145, .0010, -.0230), (-.0171, .0010, -.0230), .0040, "edge", vertices=16, bevel=.0004)
    H.screw(L, .0150, .0262, -.0805, .0020, sides=(1,))
    H.screw(L, .0150, .0272, .0150, .0019, sides=(1,))
    for y, z in ((.0200, -.0400), (.0200, -.0120)):
        H.screw(L, .0150, y, z, .0017, sides=(-1, 1))
    for y, z in ((.0265, .0285), (.0175, .0230)):
        H.screw(L, .0155, y, z, .0018, sides=(-1, 1))
    H.screw(L, .0150, -.0662, zb(-.0662) - .0060, .0015, sides=(-1, 1))

    # --- Trigger: a straight, flat-faced sliding blade (it travels back along +Z).
    trigger = L.empty("part_trigger", (0, .0000, -.0515), root, "moving_trigger")
    H.slab(L, "Trigger_blade", [(-.0550, FS + .0010), (-.0488, FS + .0010), (-.0482, .0000), (-.0486, -.0110), (-.0510, -.0145),
                                (-.0548, -.0138), (-.0558, -.0020)], .0072, .0008, "edge", parent=trigger)
    for y in (.0030, -.0020, -.0070):
        L.box("Trigger_face_groove", (0, y, -.0558 + (.0030 - y) * .02), (.0060, .0008, .0006), "polymer", trigger, bevel=0)

    # --- Magazine (single stack): its node is the seated top (extmag stretches it along +Y, downward from the top).
    magazine = L.empty("part_magazine", (0, MT, mc(MT)), root, "detachable_magazine")
    shell = H.slab(L, "Magazine_body", [(mc(MT) - .0165, MT), (mc(MT) + .0165, MT), (mc(GB) + .0165, GB), (mc(GB) - .0165, GB)], .0210,
                   .0008, "steel", raw=True)
    H.cut(L, shell,
          H.cutter_slab(L, [(mc(MT + .002) - .0140, MT + .002), (mc(MT + .002) + .0140, MT + .002), (mc(GB + .004) + .0140, GB + .004),
                            (mc(GB + .004) - .0140, GB + .004)], .0170),
          H.cutter_slab(L, [(mc(.000) + .006, .000), (mc(.000) + .011, .000), (mc(-.058) + .011, -.058), (mc(-.058) + .006, -.058)],
                        .0250))
    H.done(L, shell, "Magazine_body", "steel", magazine)
    H.slab(L, "Magazine_base", [(zf(GB) - .0012, GB + .0004), (zb(GB) + .0012, GB + .0004), (zb(GB) + .0010, -.0715),
                                (zb(GB) - .0020, -.0730), (zf(GB) + .0010, -.0730), (zf(GB) - .0014, -.0715)], .0280, .0010, "polymer",
           parent=magazine)
    L.magazine_ammunition(magazine, (0, MT - .0060, mc(MT - .0060)), (0, -.058, mc(-.058)), 8, .0056, .029)

    L.sockets({
        "grip_primary": (0, -.019, round(mc(-.019), 4)), "grip_support": (-.025, -.020, round(mc(-.020) - .001, 4)),
        "muzzle": (0, .050, -.221), "magazine_well": (0, GB, round(mc(GB), 4)), "magazine_insert": (0, MT, round(mc(MT), 4)),
        "mechanism": (0, .055, .015), "holster": (0, -.006, round(mc(-.006), 4)),
        # Side parts are modelled extending along their local +X (a long gun's right-hand rail). Under a pistol's dust
        # cover the socket turns -90 degrees about Z, so the part hangs down (local +X -> -Y), beam still along -Z.
        "side": ((0, -.0185, -.129), (0, 0, -math.pi / 2)),
    })
