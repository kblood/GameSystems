"""Ash Bat: a turned wooden baseball-style bat, 840 mm. Knob at z = 0, striking barrel toward -Z. The handle is wrapped in a
spiral of grip tape (rubber role); a clean tape ring finishes each end. Original profile, no brand, no lettering.

Hands (W1 section 3): the bottom hand sits at the knob end, the top hand just above it. Sweet spot 560-760 mm from the knob.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _improv as I  # noqa: E402

SPEC = {"id": "bat", "name": "Ash Bat", "kind": "melee", "budget": 4000, "hands": 2}

# (distance from the knob, radius) of the turned wood
WOOD = [(0.000, 0.0), (0.001, 0.0120), (0.005, 0.0180), (0.011, 0.0205), (0.019, 0.0210), (0.027, 0.0190), (0.034, 0.0150),
        (0.040, 0.0128), (0.060, 0.0124), (0.150, 0.0132), (0.270, 0.0148), (0.300, 0.0175), (0.340, 0.0215), (0.390, 0.0255),
        (0.450, 0.0295), (0.510, 0.0322), (0.570, 0.0332), (0.680, 0.0335), (0.760, 0.0330), (0.810, 0.0300), (0.832, 0.0225),
        (0.838, 0.0150), (0.840, 0.0)]
TAPE = (0.050, 0.258)  # distance range of the tape


def _build(L, lod):
    seg = 22 if lod == 0 else 10
    L.lathe("Bat_wood", (0, 0, 0), [(-d, r) for d, r in WOOD], "wood", segments=seg)
    rad = lambda d: I.interp(WOOD, d)  # noqa: E731
    if lod == 0:
        I.helix_tape("Grip_tape_wrap", -TAPE[0] - .002, -TAPE[1] + .002, lambda z: rad(-z) + .0001, .019, .0135, .0018, "rubber",
                     segments=14)
    else:
        L.lathe("Grip_tape", (0, 0, 0), [(-TAPE[0], 0), (-TAPE[0], rad(TAPE[0]) + .0012), (-TAPE[1], rad(TAPE[1]) + .0012),
                                         (-TAPE[1], 0)], "rubber", segments=10)
    # Tape end rings (clean finish at both ends of the wrap)
    for d in TAPE:
        L.lathe("Tape_end_ring", (0, 0, 0), [(-d - .002, 0), (-d - .002, rad(d) + .0016), (-d + .002, rad(d) + .0016), (-d + .002, 0)],
                "rubber", segments=seg, bevel=.0004 if lod == 0 else 0)
    L.sockets({
        "grip_primary": (0, 0, -.095),
        "grip_support": (0, 0, -.205),
        "contact_base": (0, 0, -.56),
        "contact_tip": (0, 0, -.76),
        "holster": (0, 0, -.42),
    })


def build(L):
    _build(L, 0)


def build_lod1(L):
    _build(L, 1)
