"""Harrier SMG: an original compact 9 mm submachine gun for the shared library (lane W2-B2).

0.57 m overall with the stock one position out (0.47 m collapsed), 200 mm barrel, closed bolt, straight 30-round magazine ahead of
an integral trigger guard. Design language: a chamfered steel upper with one continuous top rail over a hollow, windowed
handguard, a polymer lower with a flared magwell and a raked grip, a non-reciprocating charging paddle on the left, and a
collapsible stock built from a flat telescoping bar over a guide rod with a hooked butt.

Replaceable geometry: part_stock (hidden by the stock-brace, which mounts at attach_stock_mount on the receiver's rear
face) and part_sight_folding (both flip-up sights, hidden when an optic is mounted). Mount sockets sit on slot-bar centres
of the rails they belong to: attach_optic (top rail), attach_under (bottom handguard rail), attach_side (right handguard
rail). part_magazine's origin is attach_magazine_well (the magwell mouth), so an extended magazine stretches it along +Y.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _b2 as B  # noqa: E402

SPEC = {"id": "harrier", "name": "Harrier SMG", "kind": "firearm", "budget": 20000, "hands": 2, "magazine": True,
        "lod1_ratio": .3}

MUZZLE = -.232
BREECH = -.032          # 200 mm barrel
UPPER_FRONT, UPPER_REAR = -.092, .112
GUARD_FRONT = -.206     # handguard front face
TOP = .022              # top of upper and handguard (rail seat)
RAIL_FRONT, RAIL_REAR = -.202, .108
RAIL_Y = TOP + .0035
RAIL_TOP = RAIL_Y + .0075
SIGHT_Y = .047
MAG_Z = -.019           # magazine centreline
WELL_Y = -.072          # magwell mouth
SIDE_RAIL = (-.200, -.150, -.002)
UNDER_RAIL = (-.192, -.110)


def upper(L):
    xy = [(-.016, -.017), (.016, -.017), (.016, .015), (.011, TOP), (-.011, TOP), (-.016, .015)]
    body = B.raw_section("Upper_receiver", xy, UPPER_FRONT, UPPER_REAR, r=[0, 0, .002, .002, .002, .002])
    port = B.raw_box("Ejection_port_cut", (.017, .003, -.006), (.010, .019, .042))
    slot = B.raw_box("Charging_slot_cut", (-.017, .006, -.050), (.008, .0065, .074))
    B.carve("Upper_receiver", body, [port, slot], "steel", bevel=.0012)
    L.box("Ejection_port_liner", (.0125, .003, -.006), (.001, .019, .042), "polymer", bevel=0)
    L.box("Bolt_face", (.0138, .003, .008), (.004, .014, .012), "edge", bevel=.0005)
    L.box("Charging_slot_liner", (-.0135, .006, -.050), (.001, .0065, .074), "polymer", bevel=0)
    # Raked machined facet on both flanks of the upper (the family line shared with the Brant), deflector lip, pins.
    for side in (-1, 1):
        B.shape("Upper_facet", [(.030, .012), (.088, .012), (.078, -.013), (.020, -.013)], .0010, "edge", x=side * .0163,
                bevel=.0003, r=.0015)
    L.box("Brass_deflector", (.0175, .010, .020), (.004, .010, .008), "steel", bevel=.001)
    for z in (.050, .098):
        for side in (-1, 1):
            B.screw("Upper_pin", (side * .016, -.010, z), "x" if side > 0 else "-x", .0022)
    # Receiver end plate: attach_stock_mount is the centre of its rear face.
    B.section("End_plate", [(-.017, -.022), (.017, -.022), (.017, .016), (.012, TOP), (-.012, TOP), (-.017, .016)],
              UPPER_REAR, UPPER_REAR + .006, "polymer", bevel=.001, r=[.002, .002, .002, .002, .002, .002])
    L.rail(RAIL_FRONT, RAIL_REAR, RAIL_Y, name="Top_rail")


def handguard(L):
    xy = [(-.020, -.020), (-.016, -.024), (.016, -.024), (.020, -.020), (.020, .015), (.013, TOP), (-.013, TOP), (-.020, .015)]
    body = B.raw_section("Handguard", xy, GUARD_FRONT, UPPER_FRONT + .002, r=[.002, 0, 0, .002, .002, .002, .002, .002])
    bore = B.raw_rod("Handguard_bore", (0, 0, GUARD_FRONT - .01), (0, 0, UPPER_FRONT + .02), .0135, 20)
    windows = []
    window = [(-.008, .008), (.008, .008), (.008, -.012), (-.008, -.012)]
    for zc in (-.130, -.107):
        windows.append(B.raw_profile("Window_right", [(zc + z, y) for z, y in window], .012, x=.018, r=.004))
    for zc in (-.188, -.165, -.142, -.119):
        windows.append(B.raw_profile("Window_left", [(zc + z, y) for z, y in window], .012, x=-.018, r=.004))
    # Raked nose: the handguard's front face leans back toward the bottom rail.
    nose = B.raw_profile("Handguard_nose", [(GUARD_FRONT - .01, .03), (GUARD_FRONT, .03), (GUARD_FRONT, .012),
                                            (GUARD_FRONT + .010, -.026), (GUARD_FRONT - .01, -.026)], .060)
    B.carve("Handguard", body, [bore, nose] + windows, "steel", bevel=.0012)
    front, rear, y = SIDE_RAIL
    L.rail(front, rear, y, x=.020 + .0035, name="Side_rail", face="right")
    L.rail(UNDER_RAIL[0], UNDER_RAIL[1], -.024 - .0035, name="Under_rail", face="bottom")
    # Barrel inside the windows and the thread protector at the crown.
    L.ring("Barrel", (0, 0, (BREECH + MUZZLE + .014) / 2), .0075, .0046, BREECH - MUZZLE - .014, "steel", segments=18)
    L.ring("Thread_protector", (0, 0, MUZZLE + .009), .0088, .0046, .018, "edge", segments=20)
    for i in range(10):
        a = i * math.tau / 10
        L.box("Protector_flute", (.0089 * math.cos(a), .0089 * math.sin(a), MUZZLE + .010), (.0012, .0012, .012), "edge",
              bevel=0)


def lower(L):
    outline = [(-.052, -.017), (UPPER_REAR, -.017), (UPPER_REAR, -.026), (.102, -.034), (.098, -.044), (.121, -.130),
               (.118, -.140), (.082, -.141), (.056, -.064), (.012, -.064), (.006, -.070), (-.046, -.070), (-.052, -.062)]
    radii = [.002, .002, .004, .006, .006, .010, .004, .006, .010, .004, .002, .002, .003]
    body = B.raw_profile("Lower", outline, .030, r=radii)
    opening = B.raw_profile("Guard_opening", [(.012, -.026), (.052, -.026), (.054, -.046), (.046, -.057), (.016, -.057),
                                              (.012, -.050)], .040, r=[.003, .004, .006, .006, .004, .003])
    B.carve("Lower", body, [opening], "polymer", bevel=.0015)
    # Flared magwell mouth (the magazine enters here).
    flare = B.raw_section("Magwell_flare", [(-.0150, -.060), (.0150, -.060), (.0190, -.076), (-.0190, -.076)], -.057, .010)
    rake = B.raw_profile("Flare_rake", [(-.070, -.050), (-.050, -.050), (-.058, -.080), (-.070, -.080)], .060)
    B.carve("Magwell_flare", flare, [rake], "polymer", bevel=.0012)
    # Grip texture panels, selector, magazine and bolt releases.
    for side in (-1, 1):
        B.shape("Grip_panel", [(.062, -.060), (.098, -.054), (.114, -.124), (.084, -.132)], .002, "rubber", x=side * .0155,
                bevel=.0004, r=.005)
        for i in range(6):
            # Ribs follow the grip's rake: front strap (.062, -.060)->(.084, -.132), rear (.098, -.054)->(.114, -.124).
            y = -.068 - i * .011
            front = .062 + (.084 - .062) * (-.060 - y) / .072 + .005
            rear = .098 + (.114 - .098) * (-.054 - y) / .070 - .005
            L.box("Grip_rib", (side * .0170, y, (front + rear) / 2), (.0010, .0022, rear - front), "rubber", bevel=0)
    L.rod("Selector_pivot", (-.0155, -.022, .070), (-.019, -.022, .070), .0045, "edge", vertices=12)
    L.box("Selector_lever", (-.0195, -.022, .079), (.003, .005, .020), "steel", bevel=.0008)
    L.rod("Selector_pivot_r", (.0155, -.022, .070), (.0185, -.022, .070), .0040, "edge", vertices=12)
    L.box("Magazine_release", (.0160, -.036, .008), (.004, .010, .008), "edge", bevel=.0006)
    L.box("Bolt_release", (0, -.060, .010), (.012, .004, .008), "edge", bevel=.0006)
    L.trigger((0, -.026, .034))


def magazine(L):
    mag = L.empty("part_magazine", (0, WELL_Y, MAG_Z), L.MODEL_ROOT, "detachable_magazine")
    z0, z1 = MAG_Z - .017, MAG_Z + .017
    body = B.raw_profile("Magazine_body", [(z0, -.010), (z1, -.010), (z1, -.172), (z0, -.172)], .024,
                         r=[0, 0, .004, .004])
    witness = [B.raw_rod("Witness_hole", (0, -.084 - i * .018, z1 - .004), (0, -.084 - i * .018, z1 + .004), .0022, 10)
               for i in range(5)]
    B.carve("Magazine_body", body, witness, "steel", mag, bevel=.0012)
    for side in (-1, 1):
        L.box("Magazine_rib", (side * .0125, -.122, MAG_Z - .002), (.0012, .086, .010), "steel", mag, bevel=.0004)
    B.shape("Magazine_base", [(z0 - .004, -.170), (z1 + .003, -.170), (z1 + .004, -.180), (z0 - .006, -.180)], .028,
            "polymer", parent=mag, bevel=.0012, r=.002)
    # The top round is seated against the feed lips, hidden inside the magwell.
    return mag


def charging_handle(L):
    mech = L.empty("part_mechanism", (-.017, .006, -.080), L.MODEL_ROOT, "moving_charging_handle")
    L.box("Charging_stem", (-.020, .006, -.080), (.008, .005, .008), "edge", mech, bevel=.0006)
    B.shape("Charging_paddle", [(-.092, .002), (-.070, .002), (-.068, .012), (-.092, .014)], .006, "polymer",
            x=-.027, parent=mech, bevel=.001, r=.002)
    return mech


def sights(L):
    """Flip-up front and rear sights on the top rail: one part_sight_folding node, hidden when an optic is mounted."""
    rear_z, front_z = .094, -.192
    fold = L.empty("part_sight_folding", (0, RAIL_TOP, rear_z), L.MODEL_ROOT, "folding_sights")
    # Rear: clamp base, aperture tower with protective ears.
    L.box("Rear_sight_base", (0, RAIL_TOP + .003, rear_z), (.022, .006, .016), "steel", fold, bevel=.001)
    aperture = B.raw_profile("Rear_aperture", [(rear_z - .004, RAIL_TOP + .005), (rear_z + .004, RAIL_TOP + .005),
                                               (rear_z + .004, SIGHT_Y + .005), (rear_z - .004, SIGHT_Y + .005)], .010)
    hole = B.raw_rod("Aperture_hole", (0, SIGHT_Y, rear_z - .01), (0, SIGHT_Y, rear_z + .01), .0016, 10)
    B.carve("Rear_aperture", aperture, [hole], "steel", fold, bevel=.0008)
    for side in (-1, 1):
        L.box("Rear_sight_ear", (side * .0085, SIGHT_Y - .002, rear_z), (.003, .016, .008), "steel", fold, bevel=.0006)
    # Front: clamp base, post and wings.
    L.box("Front_sight_base", (0, RAIL_TOP + .003, front_z), (.022, .006, .014), "steel", fold, bevel=.001)
    L.box("Front_sight_post", (0, (RAIL_TOP + SIGHT_Y) / 2 + .002, front_z), (.003, SIGHT_Y - RAIL_TOP - .002, .004), "edge",
          fold, bevel=.0005)
    for side in (-1, 1):
        L.box("Front_sight_wing", (side * .0085, SIGHT_Y - .003, front_z), (.003, .018, .010), "steel", fold, bevel=.0006)
    L.empty("attach_sight_rear", (0, SIGHT_Y, rear_z), L.MODEL_ROOT, "sight_rear")
    L.empty("attach_sight_front", (0, SIGHT_Y, front_z), L.MODEL_ROOT, "sight_front")


# The telescoping stock is modelled at its first extended position: 100 mm out from collapsed, which gives a length of
# pull of about 0.30 m (0.57 m overall). Collapsed (0.47 m) the gun cannot be shouldered by an adult.
STOCK_OUT = .100


def stock(L):
    """Telescoping stock, extended one position: flat bar over a guide rod, hooked butt with a cheek plate."""
    mount = (0, .000, UPPER_REAR + .006)
    e = STOCK_OUT
    part = L.empty("part_stock", mount, L.MODEL_ROOT, "fixed_stock")
    L.box("Stock_bar", (0, .008, .168 + e / 2), (.020, .010, .110 + e), "steel", part, bevel=.001)
    for i in range(4):
        L.box("Stock_bar_detent", (0, .0131, .132 + i * .016 + e), (.008, .0012, .005), "polymer", part, bevel=0)
    L.rod("Stock_guide_rod", (0, -.014, .114), (0, -.014, .214 + e), .0045, "edge", part, vertices=14)
    L.box("Stock_latch", (0, -.022, .122 + e), (.010, .008, .012), "polymer", part, bevel=.001)
    butt = [(.170, .028), (.226, .028), (.232, .022), (.232, -.080), (.226, -.088), (.212, -.088), (.204, -.076),
            (.206, -.030), (.200, -.010), (.188, .010), (.170, .014)]
    body = B.raw_profile("Butt", [(z + e, y) for z, y in butt], .040,
                         r=[.004, .004, .002, .002, .004, .004, .004, .010, .010, .006, .004])
    window = [(.214, .008), (.222, .008), (.222, -.068), (.214, -.060)]
    cut = B.raw_profile("Butt_window", B.fillet([(z + e, y) for z, y in window], .003), .060)
    B.carve("Butt", body, [cut], "polymer", part, bevel=.0018)
    pad = [(.232, .026), (.238, .024), (.240, .016), (.240, -.080), (.238, -.088), (.232, -.088)]
    B.shape("Butt_pad", [(z + e, y) for z, y in pad], .041, "rubber", parent=part, bevel=.0015, r=.003)
    cheek = [(.172, .028), (.224, .028), (.224, .034), (.176, .032)]
    B.shape("Cheek_plate", [(z + e, y) for z, y in cheek], .034, "rubber", parent=part, bevel=.001, r=.002)
    L.ring("Sling_loop", (0, -.092, .214 + e), .006, .0035, .006, "edge", part, segments=14)
    L.empty("attach_stock", (0, -.030, .240 + e), L.MODEL_ROOT, "stock")
    L.empty("attach_stock_mount", mount, L.MODEL_ROOT, "stock_mount")


def build(L):
    B.use(L)
    upper(L)
    handguard(L)
    lower(L)
    magazine(L)
    charging_handle(L)
    sights(L)
    stock(L)
    L.sockets({
        "grip_primary": (0, -.080, .085),
        "grip_support": (0, -.012, B.bar_z(*UNDER_RAIL, -.150)),
        "muzzle": (0, 0, MUZZLE),
        "magazine_well": (0, WELL_Y, MAG_Z),
        "magazine_insert": (0, WELL_Y + .024, MAG_Z),
        "mechanism": (-.030, .008, -.081),
        "holster": (0, .000, .040),
        "optic": (0, RAIL_TOP, B.bar_z(RAIL_FRONT, RAIL_REAR, .004)),
        "under": (0, -.024 - .0035 - .0075, B.bar_z(*UNDER_RAIL, -.155)),
        "side": (.020 + .0035 + .0075, SIDE_RAIL[2], B.bar_z(SIDE_RAIL[0], SIDE_RAIL[1], -.175)),
    })
