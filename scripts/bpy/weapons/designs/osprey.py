"""Osprey Battle Rifle: an original full-power 7.6 mm rifle (1.02 m, 0.46 m barrel, 20-round straight magazine). Same lane
B3 family as the Corvid (stepped monolithic upper, beak end cap, skeleton stock on a square guide beam, hooded flip-up
sights), scaled up for the bigger cartridge: a wider and taller receiver, a longer handguard with two rows of opposed
"chevron" vents (real openings), a heavier barrel with an octagonal slotted flash hider and a deep straight magazine.

Mount sockets as Corvid: attach_optic (top rail surface, over the receiver; also takes scope8), attach_under,
attach_side, attach_stock_mount (part_stock is the default stock) and attach_muzzle.
"""

import importlib.util
from pathlib import Path

_spec = importlib.util.spec_from_file_location("b3_rifles_lib", Path(__file__).with_name("_b3-rifles.py"))
R = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(R)

SPEC = {"id": "osprey", "name": "Osprey Battle Rifle", "kind": "firearm", "budget": 20000, "hands": 2, "magazine": True,
        "lod1_ratio": .3}

BORE = .058
REC_TOP = .090
RAIL_Y = .0935
RAIL_TOP = RAIL_Y + .0075
REAR = .095
UP_BOT = .022
HG_BOT = .037
STEP = -.214
HG_REAR = STEP - (HG_BOT - UP_BOT)
HG_FRONT = -.560
MUZZLE = -.690
HG_W = .046
REC_W = .052
LOW_W = .047


def build(L):
    L.profile("Upper_receiver", [(HG_REAR, REC_TOP), (REAR - .008, REC_TOP), (REAR, REC_TOP - .008), (REAR, UP_BOT + .006),
                                 (REAR - .004, UP_BOT), (STEP, UP_BOT), (HG_REAR, HG_BOT)], REC_W, "steel", bevel=.0022)
    hg_mid = (HG_FRONT + .012 + HG_REAR) / 2
    L.box("Handguard_top", (0, REC_TOP - .005, hg_mid), (HG_W, .010, HG_REAR - HG_FRONT - .012), "steel", bevel=.0015)
    L.box("Handguard_floor", (0, HG_BOT + .0035, hg_mid), (HG_W, .007, HG_REAR - HG_FRONT - .012), "steel", bevel=.0015)
    cap = L.profile("Handguard_beak", [(HG_FRONT, REC_TOP), (HG_FRONT + .018, REC_TOP), (HG_FRONT + .018, HG_BOT),
                                       (HG_FRONT + .012, HG_BOT), (HG_FRONT, HG_BOT + .020)], HG_W, "steel", bevel=.002)
    R.cut(L, cap, L.rod("Beak_bore_cut", (0, BORE, HG_FRONT - .01), (0, BORE, HG_FRONT + .03), .0128, "steel", bevel=0))

    lower = L.profile("Lower_receiver", [(-.205, UP_BOT + .001), (REAR - .004, UP_BOT + .001), (REAR - .004, .008), (.064, -.004),
                                         (-.080, -.004), (-.086, -.036), (-.184, -.048), (-.193, -.032), (-.205, -.008)],
                      LOW_W, "polymer", bevel=.002)
    R.cut(L, lower, L.profile("Magwell_cavity", [(-.1775, -.062), (-.0925, -.062), (-.0925, .016), (-.1775, .016)], .032,
                                     "polymer", bevel=0))
    L.profile("Trigger_guard_bar", [(-.088, -.030), (.020, -.040), (.020, -.050), (-.088, -.041)], .015, "polymer", bevel=.0025)
    R.rifle_grip(L, (-.002, -.001), rake=.034, width=.031)

    R.lathe_closed(L, "Barrel", (0, BORE, 0), [(-.185, .0100), (-.514, .0100), (-.520, .0091), (-.648, .0091)], "steel")
    L.box("Gas_block", (0, BORE + .008, -.505), (.023, .034, .026), "steel", bevel=.0015)
    L.rod("Piston_cylinder", (0, BORE + .0155, -.505), (0, BORE + .0155, -.380), .0056, "edge", vertices=12, bevel=0)
    L.rod("Operating_rod", (0, BORE + .0155, -.380), (0, BORE + .0155, HG_REAR + .01), .0034, "steel", vertices=10, bevel=0)
    R.flash_hider(L, BORE, -.644, MUZZLE, .0126, .0054, segments=8)

    magazine, lip = R.straight_magazine(L, -.175, -.095, .014, -.042, -.160, .029, 20, .0052, .066)

    with R.chamfer(L):
        R.chevron_wall(L, -(HG_W / 2 - .0015), HG_FRONT + .016, HG_REAR + .002, HG_BOT + .007, REC_TOP - .010)
        R.chevron_wall(L, HG_W / 2 - .0015, -.420, HG_REAR + .002, HG_BOT + .007, REC_TOP - .010)
        L.box("Handguard_right_plate", (HG_W / 2 - .0015, BORE + .0015, -.485), (.003, REC_TOP - HG_BOT - .017, .132), "steel",
              bevel=.0006)

        L.rail(HG_FRONT + .003, REAR - .006, RAIL_Y)
        L.rail(-.545, -.380, HG_BOT - .0035, face="bottom", name="Under_rail")
        L.rail(-.546, -.424, BORE + .0015, x=HG_W / 2 + .0035, face="right", name="Side_rail")

        L.box("Receiver_brow", (0, REC_TOP - .011, (STEP + REAR) / 2 - .004), (REC_W + .0016, .0028, REAR - STEP - .022), "steel",
              bevel=.0006)
        L.box("Receiver_lower_lip", (0, UP_BOT + .003, (STEP + REAR) / 2), (REC_W + .0012, .0036, REAR - STEP - .010), "steel",
              bevel=.0006)
        for side in (-1, 1):
            L.profile("Receiver_side_panel", [(-.206, .033), (-.124, .033), (-.115, .042), (-.115, .062), (-.122, .066),
                                              (-.199, .066), (-.206, .060)], .0012, "steel", x=side * (REC_W / 2 + .0004),
                      bevel=.0004)
            # Recoil-buffer housing ribs at the rear of the receiver: the battle rifle's heavier action.
            for i in range(3):
                L.box("Receiver_rear_rib", (side * (REC_W / 2 + .0006), .050, .046 + i * .012), (.0014, .040, .0045), "steel",
                      bevel=.0004)
        L.box("Ejection_port", (REC_W / 2 + .0002, .053, -.068), (.002, .027, .074), "polymer", bevel=.0004)
        L.box("Dust_cover", (REC_W / 2 + .0009, .0435, -.068), (.0012, .008, .074), "steel", bevel=.0004)
        for y in (.0675, .0385):
            L.box("Port_frame", (REC_W / 2 + .0007, y, -.068), (.0014, .0018, .078), "edge", bevel=0)
        L.box("Case_deflector", (REC_W / 2 + .003, .059, -.022), (.007, .024, .014), "steel", bevel=.0015)
        L.box("Magazine_release", (LOW_W / 2 + .0012, .002, -.073), (.0045, .012, .014), "edge", bevel=.0012)
        L.profile("Release_fence", [(-.085, -.006), (-.063, -.006), (-.063, -.002), (-.080, .011), (-.085, .011)], .003, "polymer",
                  x=LOW_W / 2 + .0012, bevel=.0008)
        # Paddle magazine release in front of the trigger guard, between the magwell and the guard.
        L.profile("Paddle_release", [(-.092, -.038), (-.080, -.036), (-.078, -.044), (-.090, -.048)], .010, "edge", bevel=.001)
        L.box("Charging_slot", (-REC_W / 2 - .0002, .073, -.088), (.002, .009, .188), "polymer", bevel=.0004)
        L.box("Bolt_catch", (-LOW_W / 2 - .0015, -.001, -.082), (.004, .015, .011), "edge", bevel=.0012)
        for z, y, r in ((.076, .012, .003), (-.190, .010, .003), (-.010, .002, .0023), (-.048, .002, .0023)):
            R.cross_pin(L, z, y, LOW_W / 2, radius=r)
        R.qd_cup(L, -REC_W / 2, .050, .082, side=-1)
        R.qd_cup(L, -HG_W / 2, .057, HG_FRONT + .011, side=-1)
        R.selector(L, (LOW_W / 2, .009, .012), length=.024)
        L.trigger((0, -.001, -.040))

        mechanism = L.empty("part_mechanism", (-.033, .074, -.170), L.MODEL_ROOT, "moving_charging_handle")
        L.rod("Charge_handle_stem", (-.024, .074, -.170), (-.034, .074, -.170), .0040, "edge", mechanism, vertices=12)
        L.profile("Charge_handle_knob", [(-.188, .067), (-.162, .066), (-.155, .074), (-.162, .082), (-.188, .081)], .009,
                  "accent", x=-.0375, parent=mechanism, bevel=.0015)

        R.folding_sights(L, REAR - .024, HG_FRONT + .013, RAIL_TOP)
    stock = R.skeleton_stock(L, (0, .055, REAR), REAR + .128, .330, comb_y=.089, heel_y=.094, toe_y=-.078, width=.037,
                             beam=(.024, .020), collar=.048)

    L.sockets({
        "grip_primary": (0, -.037, .032), "grip_support": (0, HG_BOT - .008, -.360),
        "muzzle": (0, BORE, MUZZLE), "stock": stock,
        "magazine_well": lip, "magazine_insert": (0, lip[1] + .026, lip[2]),
        "mechanism": (-.038, .074, -.170), "holster": (0, .032, REAR - .005),
        "optic": (0, RAIL_TOP, -.050), "under": (0, HG_BOT - .011, -.4625), "side": (HG_W / 2 + .011, BORE + .0015, -.485),
        "stock_mount": (0, .055, REAR),
    })
