"""Pip Fragmentation Grenade: a fictional hand grenade, 110 mm tall with a 60 mm body. A melon-ribbed (fluted) body, an accent
safety band, a steel fuse head under a spring spoon (part_spoon, hinged on +X) and a pull-pin with its ring (part_pin, pin along
Z with the ring hanging toward -Z). Original pattern: smooth flutes, no pineapple lattice, no markings.

Held in the right hand with the spoon pressed under the fingers on the +X side; belt-left pouch via attach_holster.
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _improv as I  # noqa: E402

SPEC = {"id": "pip", "name": "Pip Fragmentation Grenade", "kind": "throwable", "budget": 3000, "hands": 1}

# (y, crest radius) of the body from the flat base to the neck
BODY = [(0.0, 0.0), (0.0, 0.0150), (0.0025, 0.0215), (0.008, 0.0252), (0.016, 0.0277), (0.028, 0.0294), (0.040, 0.0300),
        (0.052, 0.0291), (0.060, 0.0270), (0.066, 0.0240), (0.0705, 0.0200), (0.0745, 0.0158), (0.076, 0.0150)]
HINGE = (0.0157, 0.0835, 0)
PIN_Y = 0.0950


def _spoon_path():
    crest = lambda y: I.interp([(y_, r_) for y_, r_ in BODY[1:]], y)  # noqa: E731
    pts = [(-.0030, .1088), (.0085, .1088), (.0140, .1076), (.0157, .1048), (.0157, .0930), (.0157, .0830), (.0177, .0790),
           (.0180, .0765), (crest(.0715) + .0016, .0715), (crest(.0640) + .0016, .0640), (crest(.0540) + .0016, .0540),
           (crest(.0400) + .0016, .0400), (crest(.0280) + .0016, .0280), (crest(.0155) + .0016, .0155), (.0278, .0105)]
    return pts


def _build(L, lod):
    flutes, samples = (8, 5) if lod == 0 else (8, 2)
    I.fluted_body("Body_fluted", [(y, r) for y, r in BODY], flutes, samples, .15 if lod == 0 else .0, "paint")
    # Accent safety band, bridging the flutes at the equator
    L.lathe("Safety_band", (0, 0, 0), [(.0345, .0290), (.0345, .0306), (.0385, .0306), (.0385, .0290)], "accent",
            segments=30 if lod == 0 else 12, axis="y", bevel=.0003 if lod == 0 else 0)
    # Fuse housing: neck collar, body and a flat crown under the spoon lip
    L.lathe("Fuse_head", (0, 0, 0), [(.0745, 0), (.0745, .0165), (.0790, .0165), (.0790, .0145), (.1060, .0145), (.1075, .0128),
                                       (.1075, 0)], "steel", segments=24 if lod == 0 else 10, axis="y", bevel=.0004 if lod == 0 else 0)
    L.lathe("Fuse_collar", (0, 0, 0), [(.0745, .0170), (.0745, .0150), (.0775, .0150), (.0775, .0170)], "accent",
            segments=24 if lod == 0 else 10, axis="y")
    # Spoon (safety lever): a curved plate hugging the body, hooked over the fuse crown, hinged at the neck
    spoon = L.empty("part_spoon", HINGE, L.MODEL_ROOT, "moving_spoon")
    path = [((x, y, 0), .0078, .0012, 0) for x, y in _spoon_path()]
    I.sweep("Spoon_plate", path, [(-1, -1), (1, -1), (1, 1), (-1, 1)], "steel", binormal=(0, 0, 1), parent=spoon,
            bevel=.0003 if lod == 0 else 0)
    # Pin and pull ring: the pin runs front to back through the fuse head, the ring hangs in the YZ plane
    pin = L.empty("part_pin", (0, PIN_Y, 0), L.MODEL_ROOT, "moving_pin")
    L.rod("Pin_shaft", (0, PIN_Y, -.0165), (0, PIN_Y, .0185), .0013, "edge", pin, vertices=10 if lod == 0 else 6, bevel=0)
    ring_c = (0, PIN_Y - .0030, -.0165 - .0058)
    n = 16 if lod == 0 else 8
    ring_path = []
    for i in range(n + 1):
        a = math.tau * i / n
        ring_path.append(((0, ring_c[1] + .0058 * math.sin(a), ring_c[2] + .0058 * math.cos(a)), .0013, .0013, 0))
    ring = I.sweep("Pin_ring", ring_path[:-1] + [ring_path[0]], I.polygon(6 if lod == 0 else 4), "edge", parent=pin, bevel=0, caps=False)
    L.sockets({
        "grip_primary": (0.003, .040, 0),
        "holster": (0, .074, 0),
    })


def build(L):
    _build(L, 0)


def build_lod1(L):
    _build(L, 1)
