"""Heron Longbolt: an original bolt-action 8.6 mm precision rifle (1.18 m, 0.62 m heavy fluted barrel, 5-round detachable
box, fixed precision stock with a cheek riser, folded bipod). Lane B3 look: an octagonal receiver bedded in a polymer
chassis, an octagonal free-float handguard with raked "feather" slots (real openings onto the fluted barrel), and a
skeleton stock whose lower member curves like a heron's neck from the chassis to the toe (no thumbhole).

No iron sights: scope8 is the catalog default optic. attach_sight_rear/front sit on the optical line above the long top
rail (W1 requires them; a mounted scope overrides them). part_mechanism is the bolt, handle on the right; it moves back
along +Z (catalog mechanism axis [0, 0, 1]). Slots: optic (attach_optic), muzzle (attach_muzzle), mag (part_magazine).
"""

import importlib.util
from pathlib import Path

_spec = importlib.util.spec_from_file_location("b3_rifles_lib", Path(__file__).with_name("_b3-rifles.py"))
R = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(R)

SPEC = {"id": "heron", "name": "Heron Longbolt", "kind": "firearm", "budget": 20000, "hands": 2, "magazine": True,
        "lod1_ratio": .3}

BORE = .050
REC_AF = .042                    # receiver across flats: top flat at BORE + .021
REC_TOP = BORE + REC_AF / 2
REC_FRONT, REC_REAR = -.205, .072
HG_AF, HG_Y = .056, REC_TOP - .028   # handguard octagon, top flat level with the receiver
HG_REAR, HG_FRONT = -.212, -.592
RAIL_Y = REC_TOP + .0035
RAIL_TOP = RAIL_Y + .0075
MUZZLE = -.830
BUTT = .352
OPTIC_Z = -.120
SCOPE_LINE = RAIL_TOP + .040     # scope8 tube centre over the rail


def build(L):
    # Octagonal receiver bedded in the chassis, with a front recoil ring and a real ejection-port pocket on the right.
    receiver = R.prism(L, "Receiver", (0, BORE), R.octagon(REC_AF), REC_FRONT, REC_REAR, "steel", bevel=.0015)
    R.cut(L, receiver, L.box("Ejection_port_cut", (.016, BORE + .006, -.046), (.022, .022, .074), "steel", bevel=0))
    R.prism(L, "Receiver_front_ring", (0, BORE), R.octagon(REC_AF + .004), REC_FRONT - .004, REC_FRONT + .010, "edge", bevel=.001)

    # Chassis: magwell (real opening), trigger guard, grip; the receiver sits in it.
    chassis = L.profile("Chassis", [(-.226, .038), (.082, .038), (.082, -.002), (-.068, -.002), (-.072, -.014), (-.188, -.014),
                                    (-.196, -.002), (-.226, .016)], .048, "polymer", bevel=.0025)
    R.cut(L, chassis, L.box("Magwell_cavity", (0, .002, -.130), (.033, .044, .103), "polymer", bevel=0))
    L.profile("Trigger_guard", [(-.070, -.006), (-.058, -.034), (.014, -.036), (.014, -.045), (-.062, -.045), (-.076, -.010)], .016,
              "polymer", bevel=.0025)
    R.rifle_grip(L, (-.004, .000), rake=.020, height=.112, width=.032)
    magazine, lip = R.straight_magazine(L, -.180, -.080, .030, -.014, -.054, .030, 5, .0074, .086)

    # Free-float octagonal handguard (hollow), raked slots, front plate.
    hg = R.prism(L, "Handguard", (0, HG_Y), R.octagon(HG_AF), HG_FRONT + .010, HG_REAR, "steel", bevel=.0015)
    slots = [R.prism(L, "Handguard_bore", (0, HG_Y), R.octagon(HG_AF - .007), HG_FRONT, HG_REAR + .02, "steel", bevel=0)]
    for i in range(9):
        z = -.556 + i * .036
        slots.append(L.profile("Handguard_slot", [(z, HG_Y - .011), (z + .011, HG_Y - .011), (z + .024, HG_Y + .011),
                                                  (z + .013, HG_Y + .011)], .07, "steel", bevel=0))
    R.cut(L, hg, *slots)
    cap = R.prism(L, "Handguard_end_plate", (0, HG_Y), R.octagon(HG_AF + .002), HG_FRONT, HG_FRONT + .010, "steel", bevel=.0015)
    R.cut(L, cap, L.rod("End_plate_bore", (0, BORE, HG_FRONT - .01), (0, BORE, HG_FRONT + .02), .0150, "steel", bevel=0))
    R.lathe_closed(L, "Barrel_nut", (0, BORE, 0), [(-.205, .0170), (-.222, .0170)], "edge", segments=16)

    # Heavy barrel, fluted where it is exposed, and a thread protector at the bore exit.
    R.fluted_barrel(L, BORE, [(-.200, .0132), (-.600, .0126), (-.808, .0118)], -.606, -.792, flutes=6, depth=.0024)
    L.ring("Thread_protector", (0, BORE, MUZZLE + .0105), .0106, .0046, .019, "steel", segments=16)
    L.ring("Muzzle_crown", (0, BORE, MUZZLE + .0012), .0108, .0046, .0024, "edge", segments=16)

    with R.chamfer(L):
        # Long top rail on a base that bridges the octagon's top flat.
        L.box("Rail_base", (0, REC_TOP - .002, -.132), (.019, .006, .400), "steel", bevel=.0006)
        L.rail(-.332, .068, RAIL_Y)

        # Bolt: body visible in the port, shroud, handle on the right with a big knob. Moves back along +Z.
        bolt = L.empty("part_mechanism", (0, BORE, .052), L.MODEL_ROOT, "moving_bolt")
        # Bolt face just behind the chamber (z -0.178): the 0.62 m barrel runs from there to the crown.
        L.rod("Bolt_body", (0, BORE, -.178), (0, BORE, .074), .0089, "edge", bolt, vertices=18, bevel=.0004)
        for z in (-.050, -.040):
            L.rod("Bolt_flute_band", (0, BORE, z - .002), (0, BORE, z + .002), .0093, "steel", bolt, vertices=18, bevel=0)
        R.lathe_closed(L, "Bolt_shroud", (0, BORE, 0), [(.072, .0150), (.090, .0140), (.100, .0105), (.104, .0060)], "steel", bolt)
        L.rod("Cocking_indicator", (0, BORE, .103), (0, BORE, .109), .0028, "accent", bolt, vertices=10, bevel=0)
        L.rod("Bolt_handle_root", (.008, BORE, .054), (.021, BORE, .054), .0068, "steel", bolt, vertices=14)
        L.rod("Bolt_handle_arm", (.020, BORE - .001, .055), (.041, BORE - .021, .066), .0042, "steel", bolt, vertices=12)
        L.lathe("Bolt_knob", (.047, BORE - .025, .069), [(-.009, .0035), (-.006, .0085), (0, .0102), (.006, .0085), (.009, .0035),
                                                        (.010, 0)], "accent", bolt, segments=16, axis="x")
        L.box("Tang_safety", (.016, .040, .086), (.005, .006, .016), "edge", bevel=.0012)
        L.box("Bolt_release", (-.0225, BORE + .004, .058), (.004, .010, .012), "edge", bevel=.001)
        L.box("Magazine_release", (0, -.012, -.073), (.012, .006, .010), "edge", bevel=.001)
        for z in (.070, -.200):
            R.cross_pin(L, z, .020, .023, radius=.0028)
        L.trigger((0, -.001, -.028))
        for side in (-1, 1):
            L.profile("Chassis_side_panel", [(-.060, .002), (.060, .002), (.072, .012), (.072, .030), (-.052, .030),
                                             (-.060, .022)], .0012, "polymer", x=side * .0244, bevel=.0004)
            L.profile("Chassis_side_panel", [(-.222, .016), (-.198, .002), (-.192, .002), (-.192, .030), (-.222, .030)], .0012,
                      "polymer", x=side * .0244, bevel=.0004)
        R.qd_cup(L, -HG_AF / 2, HG_Y, HG_FRONT + .030, side=-1)

        # Fixed precision stock: spine, cheek riser on posts, butt post with spacers, curved lower member, monopod.
        L.profile("Stock_spine", [(.078, .036), (.078, .062), (.100, .064), (BUTT - .020, .064), (BUTT - .020, .042), (.120, .040)],
                  .034, "polymer", bevel=.003)
        L.profile("Cheek_riser", [(.150, .079), (.160, .092), (.282, .095), (.292, .085), (.292, .079)], .036, "accent", bevel=.003)
        for z in (.176, .262):
            L.rod("Riser_post", (0, .062, z), (0, .080, z), .0042, "edge", vertices=12, bevel=0)
        R.lathe_closed(L, "Riser_lock_knob", (-.017, .071, .219), [(0, .0062), (-.006, .0062)], "edge", segments=14, axis="x")
        L.profile("Butt_post", [(BUTT - .036, .066), (BUTT - .014, .066), (BUTT - .014, -.086), (BUTT - .024, -.091),
                                (BUTT - .040, -.074)], .040, "polymer", bevel=.003)
        for i, z in enumerate((BUTT - .0125, BUTT - .0095)):
            L.box("Length_spacer", (0, -.010, z), (.040, .150, .0026), "steel" if i == 0 else "polymer", bevel=.001)
        L.box("Butt_pad", (0, -.011, BUTT - .004), (.044, .160, .008), "rubber", bevel=.003)
        R.qd_cup(L, -.020, .020, BUTT - .026, side=-1)
        L.rod("Monopod_shaft", (0, -.074, BUTT - .052), (0, -.104, BUTT - .052), .0042, "steel", vertices=12)
        R.lathe_closed(L, "Monopod_knob", (0, 0, BUTT - .052), [(-.100, .0085), (-.108, .0085)], "rubber", segments=16, axis="y")
    R.curve_band(L, "Stock_neck", (.074, .012), (.170, .010), (.180, -.070), (BUTT - .030, -.068), .017, .030)
    R.lathe_closed(L, "Monopod_knob_cap", (0, 0, BUTT - .052), [(-.108, .0060), (-.111, .0060)], "edge", segments=16, axis="y")

    with R.chamfer(L):
        # Folded bipod under the handguard front: clamp, pivot and two legs lying forward beneath the barrel.
        L.box("Bipod_clamp", (0, HG_Y - .031, -.566), (.030, .012, .034), "steel", bevel=.0015)
        L.rod("Bipod_pivot", (-.016, HG_Y - .037, -.574), (.016, HG_Y - .037, -.574), .0040, "edge", vertices=12)
        for side in (-1, 1):
            L.rod("Bipod_leg", (side * .011, HG_Y - .038, -.578), (side * .011, HG_Y - .032, -.735), .0058, "steel", vertices=12)
            L.rod("Bipod_leg_extension", (side * .011, HG_Y - .032, -.730), (side * .011, HG_Y - .030, -.784), .0042, "edge",
                  vertices=10)
            L.box("Bipod_foot", (side * .011, HG_Y - .030, -.790), (.011, .013, .014), "rubber", bevel=.002)
            L.box("Bipod_leg_lock", (side * .0165, HG_Y - .035, -.700), (.004, .008, .012), "edge", bevel=.001)

    L.sockets({
        "grip_primary": (0, -.036, .024), "grip_support": (0, HG_Y - .026, -.360),
        "muzzle": (0, BORE, MUZZLE), "stock": (0, -.011, BUTT),
        "sight_rear": (0, SCOPE_LINE, OPTIC_Z + .170), "sight_front": (0, SCOPE_LINE, OPTIC_Z - .170),
        "magazine_well": lip, "magazine_insert": (0, lip[1] + .024, lip[2]),
        "mechanism": (.047, BORE - .025, .069), "holster": (0, .030, .084),
        "optic": (0, RAIL_TOP, OPTIC_Z),
    })
