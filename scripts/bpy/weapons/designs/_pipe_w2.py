"""Steel Pipe: a 560 mm length of 27 mm galvanised plumbing pipe. The handle end is open (a real bore) with a worn cloth-tape grip
whose top end has started to peel; the striking end carries a threaded 90-degree elbow, turned up (+Y) with an open threaded
nipple. Striking end toward -Z.

Two hands as for the bat: bottom hand near the open end, top hand just above it.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _improv as I  # noqa: E402

SPEC = {"id": "pipe", "name": "Steel Pipe", "kind": "melee", "budget": 4000, "hands": 2}

PIPE_R = .0135
BORE_R = .0105
ELBOW_R = .0155
COLLAR_R = .0170
RB = .028              # elbow centre-line radius
Z_ELBOW = -.5165       # where the elbow body starts
THREAD = (-.457, -.506)
TAPE = (-.030, -.274)


def _thread_outline(a, b, count, valley, peak):
    """Zig-zag radius profile (z, r) from z=a to z=b with `count` ridges."""
    pts = [(a, 0.0), (a, valley)]
    for i in range(count):
        z0 = a + (b - a) * i / count
        z1 = a + (b - a) * (i + 1) / count
        pts += [(z0 + (z1 - z0) * .5, peak), (z1, valley)]
    pts.append((b, 0.0))
    return pts


def _build(L, lod):
    seg = 20 if lod == 0 else 10
    # Open handle end: a real bore 40 mm deep, then the solid run to the threads
    L.ring("Pipe_open_end", (0, 0, -.02), PIPE_R, BORE_R, .040, "steel", segments=seg)
    L.lathe("Pipe_run", (0, 0, 0), [(-.040, 0), (-.040, PIPE_R), (THREAD[0], PIPE_R), (THREAD[0], 0)], "steel", segments=seg)
    L.lathe("Pipe_to_elbow", (0, 0, 0), [(THREAD[1], 0), (THREAD[1], PIPE_R), (Z_ELBOW + .004, PIPE_R), (Z_ELBOW + .004, 0)], "steel",
            segments=seg)
    ridges = 8 if lod == 0 else 3
    L.lathe("Pipe_thread", (0, 0, 0), _thread_outline(THREAD[0], THREAD[1], ridges, PIPE_R - .0003, PIPE_R + .0009), "edge",
            segments=seg)
    # Tape grip
    r_pipe = lambda z: PIPE_R  # noqa: E731
    if lod == 0:
        I.helix_tape("Grip_tape_wrap", TAPE[0], TAPE[1], r_pipe, .021, .0162, .0017, "paint", segments=14, lift=(.022, .0045))
    else:
        L.lathe("Grip_tape", (0, 0, 0), [(TAPE[0], 0), (TAPE[0], PIPE_R + .0012), (TAPE[1], PIPE_R + .0012), (TAPE[1], 0)], "paint",
                segments=seg)
    # Elbow: hex collar, 90-degree bend, hex collar and an open threaded nipple pointing +Y
    L.ring("Elbow_collar_in", (0, 0, Z_ELBOW + .005), COLLAR_R, .0125, .010, "edge", segments=6)
    circle = I.polygon(12 if lod == 0 else 8)
    steps = 8 if lod == 0 else 3
    path = [((0, 0, Z_ELBOW + .004), ELBOW_R, ELBOW_R, 0)]
    for i in range(steps + 1):
        th = math.pi / 2 * i / steps
        path.append(((0, RB - RB * math.cos(th), Z_ELBOW - RB * math.sin(th)), ELBOW_R, ELBOW_R, 0))
    I.sweep("Elbow_body", path, circle, "steel", bevel=0)
    z_out = Z_ELBOW - RB
    L.lathe("Elbow_collar_out", (0, 0, z_out), [(RB, .0125), (RB, COLLAR_R), (RB + .010, COLLAR_R), (RB + .010, .0125)], "edge",
            segments=6, axis="y", bevel=.0004)
    y_top = RB + .0165
    nip = [(RB - .002, BORE_R), (y_top, BORE_R), (y_top, PIPE_R - .0003)]
    ridges_out = 2 if lod == 0 else 1
    y0 = RB + .010
    for i in reversed(range(ridges_out)):
        ya = y0 + (y_top - y0) * i / ridges_out
        yb = y0 + (y_top - y0) * (i + 1) / ridges_out
        nip += [(ya + (yb - ya) * .5, PIPE_R + .0009), (ya, PIPE_R - .0003)]
    nip.append((RB - .002, PIPE_R - .0003))
    L.lathe("Elbow_nipple", (0, 0, z_out), nip, "edge", segments=seg, axis="y")
    L.sockets({
        "grip_primary": (0, 0, -.095),
        "grip_support": (0, 0, -.215),
        "contact_base": (0, 0, -.38),
        "contact_tip": (0, 0, -.54),
        "holster": (0, 0, -.29),
    })


def build(L):
    _build(L, 0)


def build_lod1(L):
    _build(L, 1)
