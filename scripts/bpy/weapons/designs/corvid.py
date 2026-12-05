"""Corvid AR: an original mid-length 5.6 mm assault rifle (0.88 m, 0.37 m barrel, 30-round curved magazine, short-stroke
piston). Lane B3 family look: a monolithic upper whose underside steps up into a narrower handguard, raked "feather"
vents that are real openings, a chamfered beak end cap, a skeleton stock on a square guide beam and hooded flip-up sights.

Mount sockets (README "W2 mounting sockets"): attach_optic on the top rail surface over the receiver, attach_under on the
bottom rail surface, attach_side on the outer surface of the right-hand rail, attach_stock_mount at the centre of the
receiver's rear face (part_stock is the default adjustable stock) and attach_muzzle at the bore exit.
"""

import importlib.util
from pathlib import Path

_spec = importlib.util.spec_from_file_location("b3_rifles_lib", Path(__file__).with_name("_b3-rifles.py"))
R = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(R)

SPEC = {"id": "corvid", "name": "Corvid AR", "kind": "firearm", "budget": 20000, "hands": 2, "magazine": True, "lod1_ratio": .3}

BORE = .055          # bore axis height
REC_TOP = .084       # receiver and handguard top (the rail spine sits on it)
RAIL_Y = .0875       # top rail spine centre; its top surface is RAIL_Y + .0075
RAIL_TOP = RAIL_Y + .0075
REAR = .085          # receiver rear face (attach_stock_mount)
STEP = -.195         # front of the receiver's deep section
HG_REAR = -.211      # handguard starts after the 45-degree step
HG_FRONT = -.455     # handguard beak tip
UP_BOT = .020        # upper / lower split
HG_BOT = .033        # handguard underside
MUZZLE = -.570
HG_W = .042
REC_W = .048
LOW_W = .044


def build(L):
    # Monolithic upper: deep receiver section, then a chamfered step into the narrower handguard.
    L.profile("Upper_receiver", [(HG_REAR, REC_TOP), (REAR - .007, REC_TOP), (REAR, REC_TOP - .007), (REAR, UP_BOT + .006),
                                 (REAR - .004, UP_BOT), (STEP, UP_BOT), (HG_REAR, HG_BOT)], REC_W, "steel", bevel=.002)
    L.box("Handguard_top", (0, REC_TOP - .0045, (HG_FRONT + .010 + HG_REAR) / 2), (HG_W, .009, HG_REAR - HG_FRONT - .010), "steel",
          bevel=.0015)
    L.box("Handguard_floor", (0, HG_BOT + .0035, (HG_FRONT + .010 + HG_REAR) / 2), (HG_W, .007, HG_REAR - HG_FRONT - .010), "steel",
          bevel=.0015)
    cap = L.profile("Handguard_beak", [(HG_FRONT, REC_TOP), (HG_FRONT + .016, REC_TOP), (HG_FRONT + .016, HG_BOT),
                                       (HG_FRONT + .010, HG_BOT), (HG_FRONT, HG_BOT + .016)], HG_W, "steel", bevel=.002)
    R.cut(L, cap, L.rod("Beak_bore_cut", (0, BORE, HG_FRONT - .01), (0, BORE, HG_FRONT + .03), .0115, "steel", bevel=0))

    # Lower receiver with an integrated, forward-raked magwell (a real opening) and a guard bar into the grip.
    lower = L.profile("Lower_receiver", [(-.184, UP_BOT + .001), (REAR - .004, UP_BOT + .001), (REAR - .004, .006), (.060, -.004),
                                         (-.076, -.004), (-.082, -.034), (-.166, -.046), (-.174, -.030), (-.184, -.008)],
                      LOW_W, "polymer", bevel=.002)
    R.cut(L, lower, L.profile("Magwell_cavity", [(-.161, -.060), (-.094, -.060), (-.088, .012), (-.154, .012)], .028,
                                     "polymer", bevel=0))
    L.profile("Trigger_guard_bar", [(-.086, -.029), (.018, -.039), (.018, -.049), (-.086, -.040)], .014, "polymer", bevel=.0025)
    R.rifle_grip(L, (-.004, -.001), rake=.034)

    # Barrel, short-stroke piston (visible through the vents) and a slotted flash hider.
    R.lathe_closed(L, "Barrel", (0, BORE, 0), [(-.160, .0088), (-.424, .0088), (-.430, .0080), (-.532, .0080)], "steel")
    L.box("Gas_block", (0, BORE + .007, -.418), (.020, .030, .022), "steel", bevel=.0015)
    L.rod("Piston_cylinder", (0, .0695, -.418), (0, .0695, -.300), .0050, "edge", vertices=12, bevel=0)
    L.rod("Operating_rod", (0, .0695, -.300), (0, .0695, HG_REAR + .01), .0030, "steel", vertices=10, bevel=0)
    R.flash_hider(L, BORE, -.528, MUZZLE, .0108, .0046)

    magazine, lip = R.curved_magazine(L, -.152, -.090, .010, -.040, -.150, .045, .025, 30, .0042, .050)

    with R.chamfer(L):
        # Feather-vent walls: the left side runs the whole handguard, the right side carries a rail at the front.
        R.feather_wall(L, -(HG_W / 2 - .0015), HG_FRONT + .014, HG_REAR + .002, HG_BOT + .007, REC_TOP - .009)
        R.feather_wall(L, HG_W / 2 - .0015, -.333, HG_REAR + .002, HG_BOT + .007, REC_TOP - .009)
        L.box("Handguard_right_plate", (HG_W / 2 - .0015, BORE + .001, -.390), (.003, REC_TOP - HG_BOT - .016, .116), "steel",
              bevel=.0006)

        # Rails: full-length top rail, bottom and right-hand handguard rails (wlib.rail, default 21 mm width).
        L.rail(HG_FRONT + .003, REAR - .006, RAIL_Y)
        L.rail(-.440, -.300, HG_BOT - .0035, face="bottom", name="Under_rail")
        L.rail(-.442, -.338, BORE + .001, x=HG_W / 2 + .0035, face="right", name="Side_rail")

        # Receiver relief: a brow line under the rail, a lower lip on the upper and the step's front shoulder.
        L.box("Receiver_brow", (0, REC_TOP - .010, (STEP + REAR) / 2 - .004), (REC_W + .0016, .0026, REAR - STEP - .020), "steel",
              bevel=.0006)
        L.box("Receiver_lower_lip", (0, UP_BOT + .0028, (STEP + REAR) / 2), (REC_W + .0012, .0034, REAR - STEP - .010), "steel",
              bevel=.0006)
        for side in (-1, 1):
            L.profile("Receiver_side_panel", [(-.186, .030), (-.112, .030), (-.104, .038), (-.104, .064), (-.112, .068),
                                              (-.178, .068), (-.186, .060)], .0012, "steel", x=side * (REC_W / 2 + .0004),
                      bevel=.0004)
        # Right side: framed ejection port with its dust cover, case deflector, magazine release.
        L.box("Ejection_port", (REC_W / 2 + .0002, .050, -.062), (.002, .024, .060), "polymer", bevel=.0004)
        L.box("Dust_cover", (REC_W / 2 + .0009, .042, -.062), (.0012, .008, .060), "steel", bevel=.0004)
        for y in (.0625, .0375):
            L.box("Port_frame", (REC_W / 2 + .0007, y, -.062), (.0014, .0018, .064), "edge", bevel=0)
        L.box("Case_deflector", (REC_W / 2 + .0025, .056, -.024), (.006, .022, .012), "steel", bevel=.0015)
        L.box("Magazine_release", (LOW_W / 2 + .0012, .002, -.072), (.0045, .011, .013), "edge", bevel=.0012)
        L.profile("Release_fence", [(-.082, -.006), (-.062, -.006), (-.062, -.002), (-.078, .010), (-.082, .010)], .003, "polymer",
                  x=LOW_W / 2 + .0012, bevel=.0008)
        # Left side: charging slot, bolt catch, selector marks.
        L.box("Charging_slot", (-REC_W / 2 - .0002, .068, -.080), (.002, .010, .170), "polymer", bevel=.0004)
        L.box("Bolt_catch", (-LOW_W / 2 - .0015, -.001, -.080), (.004, .014, .010), "edge", bevel=.0012)
        for z, y in ((.066, .011), (-.170, .009), (-.010, .002), (-.048, .002)):
            R.cross_pin(L, z, y, LOW_W / 2, radius=.0028 if z in (.066, -.170) else .0022)
        R.qd_cup(L, -REC_W / 2, .046, .072, side=-1)
        R.qd_cup(L, -HG_W / 2, .052, HG_FRONT + .010, side=-1)
        R.selector(L, (LOW_W / 2, .008, .010))
        L.trigger((0, -.001, -.040))

        # Left-side non-reciprocating charging handle (part_mechanism moves back along +Z).
        mechanism = L.empty("part_mechanism", (-.030, .068, -.150), L.MODEL_ROOT, "moving_charging_handle")
        L.rod("Charge_handle_stem", (-.022, .068, -.150), (-.031, .068, -.150), .0036, "edge", mechanism, vertices=12)
        L.profile("Charge_handle_knob", [(-.166, .062), (-.143, .061), (-.137, .068), (-.143, .075), (-.166, .074)], .008,
                  "accent", x=-.0335, parent=mechanism, bevel=.0015)

        rail_top = RAIL_TOP
        R.folding_sights(L, REAR - .022, HG_FRONT + .012, rail_top)
    stock = R.skeleton_stock(L, (0, .052, REAR), REAR + .118, .316, comb_y=.082, heel_y=.086, toe_y=-.070, width=.034)

    L.sockets({
        "grip_primary": (0, -.037, .030), "grip_support": (0, HG_BOT - .008, -.325),
        "muzzle": (0, BORE, MUZZLE), "stock": stock,
        "magazine_well": lip, "magazine_insert": (0, lip[1] + .024, lip[2] + .002),
        "mechanism": (-.034, .068, -.150), "holster": (0, .030, REAR - .005),
        "optic": (0, RAIL_TOP, -.045), "under": (0, HG_BOT - .011, -.370), "side": (HG_W / 2 + .011, BORE + .001, -.390),
        "stock_mount": (0, .052, REAR),
    })
