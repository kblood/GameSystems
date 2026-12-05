"""Auk Light Support: an original belt-fed 5.6 mm light machine gun for the shared library (lane W2-B2).

1.01 m overall, 465 mm barrel. The 100-round box clips under the receiver like a magazine (part_magazine, inserted along
+Y); its belt climbs the right flank and enters the feed port under the hinged feed cover, so the belt reads from the
shooter's right. Spent cases leave through the left-hand port. The feed cover carries the top rail for optics (reddot, holo,
scope4) and the flip-up rear sight; the front sight is a hooded tower on the gas block that folds with it
(part_sight_folding). A right-hand rail on the handguard takes a light or laser, and a bipod folds back under the handguard.
The stock is a solid moulded piece with a cheek riser, a raked side recess and a support-hand hook under the butt.

Sockets: W1 long-gun set plus attach_magazine_well/insert for the box, attach_optic on a cover-rail slot bar and attach_side
on a handguard-rail slot bar.
"""
import math
import sys
from pathlib import Path

from mathutils import Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _b2 as B  # noqa: E402

SPEC = {"id": "auk", "name": "Auk Light Support", "kind": "firearm", "budget": 24000, "hands": 2, "magazine": True,
        "lod1_ratio": .3}

MUZZLE = -.625          # exit of the flash hider (attach_muzzle)
BARREL_END = -.595      # 465 mm barrel from the breech face
BREECH = -.130
RCV_FRONT, RCV_REAR = -.215, .095
RCV_BOTTOM, RCV_TOP = -.032, .040
RCV_HALF = .029
COVER_FRONT, COVER_REAR, COVER_TOP = -.178, .040, .059
RAIL_FRONT, RAIL_REAR = -.165, .030
RAIL_Y = COVER_TOP + .0035
RAIL_TOP = RAIL_Y + .0075
SIGHT_Y = .082
GUARD_FRONT = -.432
GUARD_HALF = .027
SIDE_RAIL = (-.404, -.324, -.008)
BOX_Z0, BOX_Z1 = -.152, -.030
BOX_TOP, BOX_BOTTOM = -.044, -.180
BOX_HALF = .041
FEED_Z = -.098          # belt / feed port centre along the bore


def receiver(L):
    outline = [(RCV_FRONT, RCV_TOP - .006), (RCV_FRONT + .006, RCV_TOP), (RCV_REAR - .010, RCV_TOP), (RCV_REAR, RCV_TOP - .010),
               (RCV_REAR, RCV_BOTTOM + .006), (RCV_REAR - .008, RCV_BOTTOM), (RCV_FRONT, RCV_BOTTOM)]
    body = B.raw_profile("Receiver", outline, RCV_HALF * 2, r=[.002, .002, .004, .003, .003, .003, .002])
    feed_port = B.raw_box("Feed_port_cut", (RCV_HALF, .026, FEED_Z), (.016, .026, .066))
    eject_port = B.raw_box("Eject_port_cut", (-RCV_HALF, .004, -.060), (.012, .016, .060))
    B.carve("Receiver", body, [feed_port, eject_port], "steel", bevel=.0015)
    L.box("Feed_port_liner", (RCV_HALF - .008, .026, FEED_Z), (.002, .026, .066), "polymer", bevel=0)
    L.box("Feed_tray", (RCV_HALF - .006, .0135, FEED_Z), (.014, .003, .068), "edge", bevel=.0005)
    L.box("Eject_port_liner", (-RCV_HALF + .006, .004, -.060), (.002, .016, .060), "polymer", bevel=0)
    L.box("Bolt_side", (-RCV_HALF + .008, .004, -.040), (.004, .012, .018), "edge", bevel=.0005)
    # Rivet rows on both side plates and a raked machined facet (the family line).
    for side in (-1, 1):
        for z in (-.196, -.150, -.040, .010, .060):
            for y in (-.024, .032):
                if side > 0 and y > 0 and -.140 < z < -.050:
                    continue
                L.rod("Receiver_rivet", (side * RCV_HALF, y, z), (side * (RCV_HALF + .001), y, z), .0021, "edge", vertices=8, bevel=0)
        B.shape("Receiver_facet", [(-.018, .022), (.070, .022), (.056, -.020), (-.032, -.020)], .0012, "edge",
                x=side * (RCV_HALF + .0006), bevel=.0003, r=.002)
    # Barrel trunnion collar and barrel-change lever (left).
    L.ring("Trunnion_collar", (0, 0, RCV_FRONT - .006), .016, .009, .014, "edge", segments=22)
    L.box("Barrel_lever", (-RCV_HALF - .004, -.004, RCV_FRONT + .018), (.006, .010, .026), "edge", bevel=.001)
    # Box adapter (magwell) under the receiver.
    adapter = B.raw_section("Box_adapter", [(-.034, RCV_BOTTOM + .002), (.034, RCV_BOTTOM + .002), (.037, BOX_TOP),
                                            (-.037, BOX_TOP)], BOX_Z0 - .004, BOX_Z1 + .004)
    B.carve("Box_adapter", adapter, [], "polymer", bevel=.0012)
    L.box("Box_latch", (0, BOX_TOP - .004, BOX_Z1 + .006), (.016, .008, .008), "edge", bevel=.0008)


def feed_cover(L):
    xy = [(-.026, RCV_TOP), (.026, RCV_TOP), (.026, COVER_TOP - .006), (.019, COVER_TOP), (-.019, COVER_TOP),
          (-.026, COVER_TOP - .006)]
    cover = B.raw_section("Feed_cover", xy, COVER_FRONT, COVER_REAR, r=[0, 0, .002, .002, .002, .002])
    nose = B.raw_profile("Cover_nose", [(COVER_FRONT - .01, .070), (COVER_FRONT + .016, .070), (COVER_FRONT, RCV_TOP + .004),
                                        (COVER_FRONT - .01, RCV_TOP + .004)], .070)
    B.carve("Feed_cover", cover, [nose], "steel", bevel=.0015)
    L.rod("Cover_hinge", (-.027, RCV_TOP + .004, COVER_FRONT + .010), (.027, RCV_TOP + .004, COVER_FRONT + .010), .0042,
          "edge", vertices=14)
    L.box("Cover_latch", (0, RCV_TOP + .006, COVER_REAR + .006), (.030, .010, .010), "edge", bevel=.0015)
    for side in (-1, 1):
        L.box("Cover_rib", (side * .0262, .050, (COVER_FRONT + COVER_REAR) / 2 + .010), (.0012, .004, .150), "edge", bevel=.0003)
    L.rail(RAIL_FRONT, RAIL_REAR, RAIL_Y, name="Cover_rail")


def lower(L):
    B.shape("Trigger_housing", [(-.024, RCV_BOTTOM + .002), (RCV_REAR, RCV_BOTTOM + .002), (RCV_REAR - .004, -.046),
                                (.020, -.050), (-.016, -.050), (-.024, -.042)], .040, "polymer", bevel=.0015, r=.003)
    guard = B.raw_profile("Trigger_guard", [(-.006, -.048), (.068, -.048), (.071, -.074), (.060, -.094), (.006, -.095),
                                            (-.004, -.086), (-.008, -.062)], .012, r=[.002, .002, .010, .008, .010, .006, .004])
    opening = B.raw_profile("Guard_opening", [(.002, -.052), (.062, -.052), (.060, -.072), (.052, -.087), (.010, -.087),
                                              (.002, -.078)], .030, r=[.003, .003, .006, .008, .006, .004])
    B.carve("Trigger_guard", guard, [opening], "polymer", bevel=.0012)
    L.trigger((0, -.046, .032))
    grip = [(.062, -.046), (.104, -.040), (.110, -.046), (.130, -.142), (.124, -.152), (.092, -.154), (.066, -.060)]
    B.shape("Pistol_grip", grip, .034, "polymer", bevel=.0018, r=[.002, .004, .004, .010, .006, .010, .004])
    for side in (-1, 1):
        B.shape("Grip_panel", [(.072, -.064), (.106, -.058), (.122, -.136), (.094, -.144)], .002, "rubber", x=side * .0175,
                bevel=.0004, r=.005)
        for i in range(6):
            y = -.072 - i * .012
            front = .072 + (.094 - .072) * (-.064 - y) / .080 + .005
            rear = .106 + (.122 - .106) * (-.058 - y) / .078 - .005
            L.box("Grip_rib", (side * .0190, y, (front + rear) / 2), (.0010, .0022, rear - front), "rubber", bevel=0)
    L.rod("Safety_crossbolt", (-.021, -.040, .056), (.021, -.040, .056), .0035, "edge", vertices=12)


def handguard_and_barrel(L):
    xy = [(-GUARD_HALF, -.034), (-GUARD_HALF + .006, -.040), (GUARD_HALF - .006, -.040), (GUARD_HALF, -.034), (GUARD_HALF, .020),
          (GUARD_HALF - .008, .028), (-GUARD_HALF + .008, .028), (-GUARD_HALF, .020)]
    body = B.raw_section("Handguard", xy, GUARD_FRONT, RCV_FRONT + .002, r=[.002, 0, 0, .002, .003, .003, .003, .003])
    hollow = B.raw_section("Handguard_hollow", [(-.019, -.030), (.019, -.030), (.019, .019), (-.019, .019)], GUARD_FRONT - .01,
                           RCV_FRONT + .02, r=.004)
    cutters = [hollow]
    for i in range(5):
        z = GUARD_FRONT + .052 + i * .032
        # Heat vents through the top flats show the barrel; side slots on the left run full length.
        cutters.append(B.raw_plan("Top_vent", B.fillet([(z - .010, -.011), (z + .010, -.011), (z + .010, .011), (z - .010, .011)],
                                                       .003, 1), .020, y=.026))
        cutters.append(B.raw_profile("Left_vent", B.fillet([(z - .010, .012), (z + .010, .012), (z + .010, -.002),
                                                            (z - .010, -.002)], .003, 1), .014, x=-GUARD_HALF))
    for z in (-.290, -.256):
        cutters.append(B.raw_profile("Right_vent", B.fillet([(z - .010, .012), (z + .010, .012), (z + .010, -.002),
                                                             (z - .010, -.002)], .003, 1), .014, x=GUARD_HALF))
    # Raked nose and a stepped lower edge toward the gas block.
    cutters.append(B.raw_profile("Handguard_nose", [(GUARD_FRONT - .01, .040), (GUARD_FRONT, .040), (GUARD_FRONT, .006),
                                                    (GUARD_FRONT + .014, -.042), (GUARD_FRONT - .01, -.042)], .070))
    B.carve("Handguard", body, cutters, "polymer", bevel=.0014)
    front, rear, y = SIDE_RAIL
    L.rail(front, rear, y, x=GUARD_HALF + .0035, name="Side_rail", face="right")
    # Barrel, gas tube and block, flash hider.
    L.ring("Barrel", (0, 0, (RCV_FRONT + BARREL_END) / 2), .0105, .0029, RCV_FRONT - BARREL_END, "steel", segments=20)
    L.rod("Gas_tube", (0, -.020, RCV_FRONT), (0, -.020, -.462), .0058, "steel", vertices=14)
    B.shape("Gas_block", [(-.476, .012), (-.448, .012), (-.448, -.028), (-.476, -.028)], .028, "steel", bevel=.0015, r=.004)
    L.rod("Gas_plug", (0, -.020, -.476), (0, -.020, -.484), .0065, "edge", vertices=14)
    hider = B.raw_rod("Flash_hider", (0, 0, BARREL_END + .002), (0, 0, MUZZLE), .0118, 15)
    bore = B.raw_rod("Hider_bore", (0, 0, BARREL_END + .01), (0, 0, MUZZLE - .01), .0062, 10)
    slots = []
    for i in range(5):
        a = i * math.tau / 5 + math.pi / 2
        c = Vector((math.cos(a), math.sin(a))) * .011
        slots.append(B.raw_box("Hider_slot", (c.x, c.y, MUZZLE + .012), (.0042 if abs(c.x) < .006 else .006,
                                                                         .006 if abs(c.x) < .006 else .0042, .020)))
    B.carve("Flash_hider", hider, [bore] + slots, "edge", bevel=.0005)


def bipod(L):
    """Bipod on the gas block, legs folded back under the handguard into a spring clip."""
    L.box("Bipod_yoke", (0, -.034, -.462), (.034, .012, .020), "steel", bevel=.0015)
    for side in (-1, 1):
        x = side * .013
        L.rod("Bipod_pivot", (x, -.040, -.462), (x + side * .004, -.040, -.462), .0045, "edge", vertices=12)
        L.rod("Bipod_leg_upper", (x, -.048, -.458), (x, -.050, -.330), .0050, "steel", vertices=12)
        L.rod("Bipod_leg_lower", (x, -.050, -.336), (x, -.051, -.262), .0040, "edge", vertices=12)
        L.box("Bipod_leg_collar", (x, -.050, -.334), (.011, .011, .010), "steel", bevel=.001)
        L.box("Bipod_foot", (x, -.051, -.256), (.012, .010, .014), "rubber", bevel=.002)
    L.box("Bipod_clip", (0, -.045, -.300), (.040, .006, .010), "polymer", bevel=.001)


def sights(L):
    rear_z, front_z = .020, GUARD_FRONT + .016
    fold = L.empty("part_sight_folding", (0, RAIL_TOP, rear_z), L.MODEL_ROOT, "folding_sights")
    L.box("Rear_sight_base", (0, RAIL_TOP + .003, rear_z), (.022, .006, .016), "steel", fold, bevel=.001)
    aperture = B.raw_profile("Rear_aperture", [(rear_z - .004, RAIL_TOP + .005), (rear_z + .004, RAIL_TOP + .005),
                                               (rear_z + .004, SIGHT_Y + .006), (rear_z - .004, SIGHT_Y + .006)], .011)
    hole = B.raw_rod("Aperture_hole", (0, SIGHT_Y, rear_z - .01), (0, SIGHT_Y, rear_z + .01), .0018, 10)
    B.carve("Rear_aperture", aperture, [hole], "steel", fold, bevel=.0008)
    for side in (-1, 1):
        L.box("Rear_sight_ear", (side * .0090, SIGHT_Y - .003, rear_z), (.003, .018, .009), "steel", fold, bevel=.0006)
    # Hooded front tower on the gas block.
    L.box("Front_sight_base", (0, .0305, front_z), (.022, .005, .024), "steel", fold, bevel=.001)
    tower = B.raw_profile("Front_tower", [(front_z - .011, .030), (front_z + .011, .030), (front_z + .006, SIGHT_Y + .010),
                                          (front_z - .006, SIGHT_Y + .010)], .016, r=[0, 0, .004, .004])
    window = B.raw_rod("Front_tower_window", (0, SIGHT_Y + .001, front_z - .02), (0, SIGHT_Y + .001, front_z + .02), .0062, 16)
    B.carve("Front_tower", tower, [window], "steel", fold, bevel=.001)
    L.box("Front_post", (0, SIGHT_Y - .002, front_z), (.0026, .008, .003), "edge", fold, bevel=.0004)
    L.empty("attach_sight_rear", (0, SIGHT_Y, rear_z), L.MODEL_ROOT, "sight_rear")
    L.empty("attach_sight_front", (0, SIGHT_Y + .002, front_z), L.MODEL_ROOT, "sight_front")


def charging_handle(L):
    mech = L.empty("part_mechanism", (-RCV_HALF, .010, -.172), L.MODEL_ROOT, "moving_charging_handle")
    L.box("Charging_slot", (-RCV_HALF - .0004, .010, -.130), (.001, .007, .100), "polymer", bevel=0)
    L.box("Charging_stem", (-RCV_HALF - .006, .010, -.172), (.012, .006, .008), "edge", mech, bevel=.0006)
    B.shape("Charging_knob", [(-.186, .004), (-.160, .004), (-.162, .018), (-.184, .020)], .008, "polymer", x=-RCV_HALF - .014,
            parent=mech, bevel=.0012, r=.003)
    return mech


def stock(L):
    outer = [(RCV_REAR - .002, .030), (.150, .030), (.184, .041), (.330, .043), (.352, .037), (.372, .035), (.372, -.090),
             (.362, -.101), (.330, -.105), (.316, -.097), (.316, -.082), (.300, -.068), (.200, -.044), (.120, -.034),
             (RCV_REAR - .002, -.030)]
    radii = [.002, .010, .010, .010, .006, .004, .004, .006, .006, .004, .006, .030, .040, .010, .002]
    body = B.raw_profile("Stock", outer, .042, r=radii)
    recess = [(.205, .024), (.338, .028), (.338, -.060), (.240, -.040)]
    cutters = [B.raw_profile("Stock_recess", recess, .010, x=side * .0225, r=.010) for side in (-1, 1)]
    B.carve("Stock", body, cutters, "polymer", bevel=.002)
    B.shape("Recoil_pad", [(.372, .035), (.388, .033), (.393, .022), (.393, -.090), (.386, -.101), (.372, -.101)], .044,
            "rubber", bevel=.002, r=.004)
    B.shape("Cheek_riser", [(.190, .041), (.328, .043), (.328, .049), (.196, .047)], .036, "rubber", bevel=.0015, r=.003)
    L.rod("Buffer_cap", (0, .000, RCV_REAR - .002), (0, .000, RCV_REAR + .008), .016, "edge", vertices=20)
    L.ring("Stock_sling_loop", (0, -.0725, .300), .006, .0035, .006, "edge", segments=14)
    L.empty("attach_stock", (0, -.033, .393), L.MODEL_ROOT, "stock")


def round_(L, name, centre, parent):
    """One linked 5.6 mm round on the belt: case, jacketed bullet and a steel link loop, axis along -Z."""
    x, y = centre
    head, shoulder, tip = FEED_Z + .028, FEED_Z - .012, FEED_Z - .029
    L.rod(name + "_case", (x, y, head), (x, y, shoulder), .0048, "edge", parent, vertices=10, bevel=0)
    L.lathe(name + "_bullet", (x, y, 0), [(shoulder + .0005, .0040), (shoulder - .006, .0029), (tip + .004, .0018), (tip, 0)],
            "accent", parent, segments=10)
    L.ring(name + "_link", (x, y, head - .012), .0059, .0048, .006, "steel", parent, segments=10)


def ammo_box(L):
    box = L.empty("part_magazine", (0, BOX_TOP, (BOX_Z0 + BOX_Z1) / 2), L.MODEL_ROOT, "ammo_box")
    body = B.raw_profile("Box_body", [(BOX_Z0, BOX_TOP), (BOX_Z1, BOX_TOP), (BOX_Z1, BOX_BOTTOM), (BOX_Z0, BOX_BOTTOM)],
                         BOX_HALF * 2, r=[.004, .004, .010, .010])
    mouth = B.raw_box("Box_mouth", (.028, BOX_TOP, FEED_Z), (.020, .018, .062))
    B.carve("Box_body", body, [mouth], "polymer", box, bevel=.0018)
    L.box("Box_mouth_liner", (.028, BOX_TOP - .0085, FEED_Z), (.020, .001, .062), "rubber", box, bevel=0)
    for side in (-1, 1):
        # Moulded ribs and a lid seam.
        L.box("Box_lid_seam", (side * (BOX_HALF + .0006), BOX_TOP - .016, (BOX_Z0 + BOX_Z1) / 2), (.0012, .003, BOX_Z1 - BOX_Z0 - .006),
              "rubber", box, bevel=.0003)
        for i in range(3):
            y = BOX_TOP - .040 - i * .032
            L.box("Box_rib", (side * (BOX_HALF + .0008), y, (BOX_Z0 + BOX_Z1) / 2), (.0016, .005, BOX_Z1 - BOX_Z0 - .020), "polymer",
                  box, bevel=.0005)
    L.box("Box_base", (0, BOX_BOTTOM + .002, (BOX_Z0 + BOX_Z1) / 2), (BOX_HALF * 2 + .004, .006, BOX_Z1 - BOX_Z0 + .004), "rubber",
          box, bevel=.0015)
    L.box("Box_catch", (0, BOX_TOP - .008, BOX_Z1 + .002), (.018, .010, .006), "edge", box, bevel=.0008)
    # The belt: from inside the box mouth, out round the right flank and into the feed port under the cover.
    path = [(.024, .024), (.036, .021), (.046, .013), (.051, .003), (.052, -.008), (.050, -.019), (.045, -.029),
            (.039, -.038), (.032, -.047)]
    for i, p in enumerate(path):
        round_(L, f"Belt_round_{i}", p, box)
    for a, b in zip(path, path[1:]):
        L.rod("Belt_link_bridge", (a[0], a[1], FEED_Z + .016), (b[0], b[1], FEED_Z + .016), .0012, "steel", box, vertices=6,
              bevel=0)
    B.settle(box)
    return box


def build(L):
    B.use(L)
    receiver(L)
    feed_cover(L)
    lower(L)
    handguard_and_barrel(L)
    bipod(L)
    sights(L)
    charging_handle(L)
    stock(L)
    ammo_box(L)
    L.sockets({
        "grip_primary": (0, -.086, .097),
        "grip_support": (0, -.012, -.320),
        "muzzle": (0, 0, MUZZLE),
        "magazine_well": (0, BOX_TOP, (BOX_Z0 + BOX_Z1) / 2),
        "magazine_insert": (0, BOX_TOP + .024, (BOX_Z0 + BOX_Z1) / 2),
        "mechanism": (-RCV_HALF - .018, .012, -.172),
        "holster": (0, .010, -.060),
        "optic": (0, RAIL_TOP, B.bar_z(RAIL_FRONT, RAIL_REAR, -.065)),
        "side": (GUARD_HALF + .0035 + .0075, SIDE_RAIL[2], B.bar_z(SIDE_RAIL[0], SIDE_RAIL[1], -.364)),
    })
