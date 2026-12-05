"""Brant Pump: an original pump-action 12-gauge for the shared library (lane W2-B2).

0.99 m overall, 470 mm barrel, six-shell tube under the barrel. Design language: a flat-sided steel receiver with a
forward-raked machined facet, a skeleton thumbhole stock with an integral pistol grip, a polygonal pump with
longitudinal grip ribs and forward/rear hand stops, a ventilated sighting rib with a bead, and a fixed barrel/tube clamp
that carries a short right-hand rail for a light. Shells load one at a time through the open loading port under the
receiver (the rear shell and the carrier show through the side relief).

Sockets: W1 long-gun set; attach_grip_support rides with part_mechanism (the pump), attach_optic sits on the receiver-top
optic plate, attach_side on the clamp rail, attach_muzzle at the crown (the choke threads on there).
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _b2 as B  # noqa: E402

SPEC = {"id": "brant", "name": "Brant Pump", "kind": "firearm", "budget": 20000, "hands": 2, "magazine": False,
        "lod1_ratio": .3}

MUZZLE = -.600          # bore exit (z)
BREECH = -.130          # breech face: 470 mm of barrel
RCV_FRONT, RCV_REAR = -.172, .068
RCV_TOP = .022          # receiver top = rib top: one flat sighting plane
SIGHT_Y = .029          # line of sight (rear groove and bead top), parallel to the bore
TUBE_Y = -.0275         # magazine tube axis
TUBE_R = .0125
BARREL_R = .0112
BORE_R = .0093
PUMP_FRONT, PUMP_REAR = -.430, -.262
PUMP_STROKE = .075


def receiver(L):
    outline = [(RCV_FRONT, .012), (RCV_FRONT + .010, RCV_TOP), (.056, RCV_TOP), (RCV_REAR, .010), (RCV_REAR, -.034),
               (-.040, -.034), (-.047, -.024), (-.112, -.024), (-.124, -.046), (-.150, -.053), (RCV_FRONT, -.046)]
    body = B.raw_profile("Receiver", outline, .044, r=[.003, .004, .004, .003, .002, .002, .004, .004, .006, .006, .004])
    # Ejection port on the right: a real opening into the receiver, lined dark, with the bolt face showing at its rear.
    port = B.raw_box("Ejection_port_cut", (.020, .0075, -.084), (.012, .018, .066))
    B.carve("Receiver", body, [port], "steel", bevel=.0015)
    L.box("Ejection_port_liner", (.0145, .0075, -.084), (.002, .018, .066), "polymer", bevel=0)
    L.box("Bolt_face", (.0175, .0075, -.058), (.006, .015, .014), "edge", bevel=.0006)
    L.box("Extractor", (.0195, .013, -.067), (.002, .004, .010), "steel", bevel=.0003)
    # Forward-raked machined facet on both flanks behind the port: the Brant's signature band.
    for side in (-1, 1):
        B.shape("Receiver_facet", [(-.040, .015), (.040, .015), (.058, -.031), (-.022, -.031)], .0012, "edge",
                x=side * .0226, bevel=.0003, r=.002)
    # Loading port: the side walls are relieved over it, so the carrier and the next shell show from the side.
    L.box("Carrier_tray", (0, -.041, -.080), (.024, .003, .060), "edge", bevel=.0006)
    for side in (-1, 1):
        L.box("Port_lip", (side * .0205, -.0255, -.080), (.003, .003, .062), "edge", bevel=.0006)
    B.shell("Port_shell", (0, TUBE_Y, -.051), length=.064, axis=(0, 0, -1))
    # Trigger housing, guard and trigger.
    B.shape("Trigger_housing", [(-.046, -.033), (.050, -.033), (.050, -.051), (.032, -.055), (-.030, -.055), (-.046, -.046)],
            .036, "polymer", bevel=.0015, r=.003)
    # Moulded guard with a real finger opening; its rear runs into the grip's front strap.
    guard = B.raw_profile("Trigger_guard", [(-.018, -.052), (.054, -.052), (.057, -.074), (.047, -.090), (.000, -.091),
                                            (-.013, -.084), (-.018, -.066)], .011, r=[.002, .002, .010, .008, .010, .006, .004])
    opening = B.raw_profile("Guard_opening", [(-.010, -.056), (.048, -.056), (.046, -.072), (.038, -.084), (.002, -.084),
                                              (-.008, -.076)], .030, r=[.003, .003, .006, .006, .006, .004])
    B.carve("Trigger_guard", guard, [opening], "polymer", bevel=.0012)
    L.trigger((0, -.048, .028))
    # Crossbolt safety behind the trigger and the action release ahead of the guard (left side).
    L.rod("Safety_crossbolt", (-.020, -.044, .046), (.020, -.044, .046), .0035, "edge", vertices=12)
    L.box("Action_release", (-.019, -.050, -.020), (.004, .006, .016), "edge", bevel=.0006)
    for z in (-.150, .040):
        for side in (-1, 1):
            B.screw("Receiver_pin", (side * .022, -.022, z), "x" if side > 0 else "-x", .0024)


def optic_plate_and_sights(L):
    # Optic plate on the receiver top: 21 mm wide, 4 mm tall, recoil cross-slots; the top stays under the sight line.
    L.box("Optic_plate", (0, RCV_TOP + .002, -.070), (.021, .004, .100), "edge", bevel=.0008)
    for z in (-.105, -.035):
        L.box("Optic_plate_slot", (0, RCV_TOP + .0035, z), (.0215, .0012, .004), "polymer", bevel=0)
    for z in (-.112, -.028):
        for x in (-.0065, .0065):
            B.screw("Optic_plate_screw", (x, RCV_TOP + .004, z), "y", .0018, .0006)
    # Rear sight groove: two ears on a base block at the back of the receiver top.
    L.box("Rear_groove_base", (0, RCV_TOP + .0015, .046), (.018, .003, .012), "steel", bevel=.0006)
    for side in (-1, 1):
        L.box("Rear_groove_ear", (side * .0058, SIGHT_Y - .0025, .046), (.005, .009, .012), "steel", bevel=.0008)
    L.empty("attach_sight_rear", (0, SIGHT_Y, .046), L.MODEL_ROOT, "sight_rear")


def barrel_and_tube(L):
    length = RCV_FRONT - MUZZLE
    L.ring("Barrel", (0, 0, (RCV_FRONT + MUZZLE) / 2), BARREL_R, BORE_R, length, "steel", segments=24)
    L.ring("Muzzle_crown", (0, 0, MUZZLE + .002), BARREL_R + .0006, BORE_R, .004, "edge", segments=24)
    # Flush choke tube inside the crown (an extended choke threads on at attach_muzzle) and the barrel collar.
    L.ring("Flush_choke", (0, 0, MUZZLE + .006), BORE_R + .0001, BORE_R - .0012, .012, "edge", segments=20)
    L.ring("Barrel_collar", (0, 0, RCV_FRONT - .005), BARREL_R + .0024, BARREL_R - .001, .012, "edge", segments=24)
    # Ventilated sighting rib, flush with the receiver top, and the bead.
    rib_front, rib_rear = MUZZLE + .010, RCV_FRONT - .002
    L.box("Sight_rib", (0, RCV_TOP - .0015, (rib_front + rib_rear) / 2), (.008, .003, rib_rear - rib_front), "steel", bevel=.0006)
    posts = 11
    for i in range(posts):
        z = rib_front + .006 + i * (rib_rear - rib_front - .012) / (posts - 1)
        L.box("Rib_post", (0, (BARREL_R + RCV_TOP - .003) / 2, z), (.004, RCV_TOP - .003 - BARREL_R + .002, .005), "steel", bevel=.0004)
    L.rod("Bead_post", (0, RCV_TOP - .001, MUZZLE + .012), (0, SIGHT_Y - .004, MUZZLE + .012), .0012, "edge", vertices=8, bevel=0)
    L.lathe("Front_bead", (0, SIGHT_Y - .0028, MUZZLE + .012), [(-.0028, 0), (-.0024, .0014), (0, .0028), (.0024, .0014),
                                                                (.0028, 0)], "paint", segments=12)
    L.empty("attach_sight_front", (0, SIGHT_Y, MUZZLE + .012), L.MODEL_ROOT, "sight_front")
    # Magazine tube (six shells) and its cap.
    cap_rear = -.556
    L.rod("Magazine_tube", (0, TUBE_Y, RCV_FRONT + .004), (0, TUBE_Y, cap_rear), TUBE_R, "steel", vertices=22)
    L.ring("Tube_collar", (0, TUBE_Y, RCV_FRONT - .004), TUBE_R + .0022, TUBE_R - .001, .010, "edge", segments=22)
    L.lathe("Tube_cap", (0, TUBE_Y, 0), [(cap_rear + .001, TUBE_R + .0012), (cap_rear - .016, TUBE_R + .0012),
                                         (cap_rear - .021, TUBE_R - .001), (cap_rear - .023, .006), (cap_rear - .0235, 0)],
            "edge", segments=22)
    for i in range(8):
        a = i * math.tau / 8
        x, y = (TUBE_R + .0014) * math.cos(a), TUBE_Y + (TUBE_R + .0014) * math.sin(a)
        L.box("Cap_knurl", (x, y, cap_rear - .008), (.0016, .0016, .012), "edge", bevel=0)


def clamp(L):
    """Fixed barrel/tube clamp ahead of the pump with a short right-hand rail for the light."""
    front, rear = -.512, -.466
    B.shape("Barrel_clamp", [(front, .010), (rear, .010), (rear, -.043), (front, -.043)], .035, "steel", bevel=.0015,
            r=[.004, .004, .006, .006])
    B.shape("Barrel_clamp_waist", [(front + .006, -.012), (rear - .006, -.012), (rear - .006, -.019), (front + .006, -.019)],
            .039, "polymer", bevel=.0006, r=.001)
    B.screw("Clamp_bolt", (-.0175, -.0155, (front + rear) / 2), "-x", .0034, .002)
    rail_x = .0175 + .0035
    L.rail(front + .004, rear - .004, -.0155, x=rail_x, name="Clamp_rail", face="right")
    L.empty("attach_side", (rail_x + .0075, -.0155, (front + rear) / 2), L.MODEL_ROOT, "side_mount")
    # Sling loop under the clamp.
    L.ring("Sling_loop", (0, -.048, (front + rear) / 2), .006, .0035, .006, "edge", segments=14)


def pump(L):
    mech = L.empty("part_mechanism", (0, -.026, (PUMP_FRONT + PUMP_REAR) / 2), L.MODEL_ROOT, "moving_pump")
    f, r = PUMP_FRONT, PUMP_REAR
    outline = [(f, -.010), (f + .006, .002), (r - .008, .002), (r, -.008), (r, -.048), (r - .004, -.062), (r - .016, -.061),
               (r - .030, -.054), (f + .030, -.054), (f + .016, -.061), (f + .004, -.062), (f, -.050)]
    body = B.raw_profile("Pump", outline, .046, r=[.003, .003, .004, .003, .003, .004, .006, .010, .010, .006, .004, .003])
    barrel_channel = B.raw_rod("Pump_barrel_channel", (0, 0, f - .01), (0, 0, r + .01), BARREL_R + .0018, 24)
    tube_channel = B.raw_rod("Pump_tube_channel", (0, TUBE_Y, f - .01), (0, TUBE_Y, r + .01), TUBE_R + .0006, 24)
    B.carve("Pump", body, [barrel_channel, tube_channel], "polymer", mech, bevel=.0015)
    # Ribbed grip panels on both flanks (the "ribbed slide").
    for side in (-1, 1):
        x = side * .023
        L.box("Pump_grip_panel", (x + side * .0006, -.032, (f + r) / 2), (.0012, .030, r - f - .060), "rubber", mech, bevel=.0003)
        B.rib_rows("Pump_rib", x + side * .0012, -.046, -.018, f + .032, r - .032, 5, depth=.0014, rib=.0024, mat="rubber",
                   parent=mech)
    # Action bars back into the receiver (they ride with the pump).
    for side in (-1, 1):
        L.box("Action_bar", (side * .0148, TUBE_Y + .002, r + .040), (.003, .007, .094), "edge", mech, bevel=.0005)
    centre = (f + r) / 2
    L.empty("attach_grip_support", (0, -.036, centre), mech, "grip_support")
    return mech


def stock(L):
    outer = [(RCV_REAR - .002, .010), (.080, .004), (.200, .002), (.300, .006), (.352, .004), (.372, .000), (.372, -.140),
             (.350, -.141), (.300, -.124), (.200, -.117), (.128, -.156), (.084, -.162), (.054, -.062), (.048, -.050),
             (.048, -.034), (RCV_REAR - .002, -.034)]
    radii = [.002, .010, .060, .040, .010, .004, .004, .010, .030, .030, .012, .008, .010, .004, 0, 0]
    thumbhole = [(.102, -.032), (.168, -.028), (.188, -.042), (.186, -.088), (.168, -.104), (.136, -.110), (.112, -.096),
                 (.097, -.052)]
    body = B.raw_profile("Stock", outer, .040, r=radii)
    window = B.raw_profile("Stock_thumbhole", B.fillet(thumbhole, [.012, .012, .008, .010, .014, .012, .010, .012]), .060)
    # Moulded lightening recesses on both flanks, raked like the receiver facet.
    recess = [(.214, -.020), (.334, -.016), (.334, -.104), (.244, -.108)]
    cutters = [window] + [B.raw_profile("Stock_recess", recess, .010, x=side * .021, r=.010) for side in (-1, 1)]
    B.carve("Stock", body, cutters, "polymer", bevel=.002)
    for side in (-1, 1):
        B.shape("Grip_panel", [(.060, -.068), (.094, -.060), (.116, -.130), (.086, -.148)], .002, "rubber",
                x=side * .0205, bevel=.0005, r=.006)
    B.shape("Recoil_pad", [(.372, .000), (.388, -.002), (.395, -.016), (.395, -.128), (.388, -.142), (.372, -.142)], .043,
            "rubber", bevel=.002, r=.004)
    for i in range(6):
        y = -.022 - i * .019
        L.box("Pad_groove", (0, y, .3955), (.036, .003, .002), "polymer", bevel=0)
    L.ring("Stock_sling_loop", (0, -.132, .320), .006, .0035, .006, "edge", segments=14)
    # Four-shell cuff in the right-hand recess: heads down, a rubber band across the hulls.
    L.box("Cuff_back", (.0185, -.066, .292), (.005, .052, .086), "rubber", bevel=.001)
    for i in range(4):
        z = .2625 + i * .0195
        B.shell("Cuff_shell", (.0306, -.100, z), length=.064, radius=.0096, axis=(0, 1, 0), head=.011)
    L.box("Cuff_band", (.0396, -.064, .292), (.0025, .026, .088), "rubber", bevel=.001)
    for side in (-1, 1):
        L.box("Cuff_band_side", (.031, -.064, .292 + side * .043), (.019, .026, .003), "rubber", bevel=.0008)


def build(L):
    B.use(L)
    receiver(L)
    optic_plate_and_sights(L)
    barrel_and_tube(L)
    clamp(L)
    pump(L)
    stock(L)
    centre = (PUMP_FRONT + PUMP_REAR) / 2
    L.sockets({
        "grip_primary": (0, -.090, .082),
        "muzzle": (0, 0, MUZZLE),
        "mechanism": (0, -.030, centre),
        "stock": (0, -.071, .395),
        "holster": (0, .000, -.040),
        "optic": (0, RCV_TOP + .004, -.070),
    })
