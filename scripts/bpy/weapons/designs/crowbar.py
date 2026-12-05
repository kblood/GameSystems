"""Pry Bar: a 600 mm hex-section steel crowbar. Painted shaft, bare steel ends. The flat chisel end sits at +Z (the hand end, a
slight upturn); the gooseneck bends down (-Y) through 150 degrees into a split nail claw, which is the striking end toward -Z.

Held in one hand on the straight shaft near the chisel end (animClass sword).
"""
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import _improv as I  # noqa: E402

SPEC = {"id": "crowbar", "name": "Pry Bar", "kind": "melee", "budget": 4000, "hands": 1}

HEX = I.polygon(6)
R = .050     # gooseneck centre-line radius
U0 = .545    # where the bend starts, measured from the chisel end
APEX_Y = -R


def P(u, y=0.0):
    return (0.0, y, -u)


def arc(phi):
    """Centre line of the bend at heading angle phi (0 = along the shaft, turning toward -Y)."""
    return P(U0 + R * math.sin(phi), -R + R * math.cos(phi))


def _build(L, lod):
    # Painted shaft (slightly larger than the bare ends so the paint edge reads as a step)
    I.sweep("Shaft_paint", [(P(.092), .01310, .01310, 0), (P(.452), .01310, .01310, 0)], HEX, "paint", bevel=0 if lod else .0007)
    # Chisel end: hex section flattening into a thin blade with a slight upturn
    chisel = []
    for u, w, t in [(.100, .0127, .0127), (.080, .0132, .0100), (.056, .0148, .0062), (.032, .0160, .0036), (.012, .0162, .0024),
                    (.000, .0162, .0014)]:
        y = .008 * ((.100 - u) / .100) ** 2
        chisel.append((P(u, y), w, t, 0))
    I.sweep("Chisel_end", chisel, HEX, "edge", bevel=0 if lod else .0005)
    # Gooseneck: bare steel from the paint edge round the bend, hex flattening to a claw paddle
    neck = [(P(.452), .0127, .0127, 0), (P(.500), .0127, .0127, 0), (P(U0), .0127, .0127, 0)]
    phis = [math.radians(a) for a in (12, 24, 36, 48, 58)] if not lod else [math.radians(a) for a in (30, 58)]
    for phi in phis:
        k = min(1.0, max(0.0, (math.degrees(phi) - 12) / 46))
        neck.append((arc(phi), .0127 + .0023 * k, .0127 - .0069 * k, 0))
    I.sweep("Gooseneck", neck, HEX, "edge", bevel=0 if lod else .0005)
    # Split claw: two prongs fanning out from the paddle, wedged to a tip
    prong_phis = [math.radians(a) for a in (56, 70, 84, 98, 112, 126, 140, 152, 158)] if not lod else [math.radians(a) for a in (56, 100, 158)]
    for side in (-1, 1):
        prong = []
        for i, phi in enumerate(prong_phis):
            k = i / (len(prong_phis) - 1)
            prong.append((arc(phi), .0063 - .0017 * k, .0064 - .0042 * k, side * (.0054 + .0042 * k)))
        I.sweep("Claw_prong", prong, HEX, "edge", bevel=0 if lod else .0004)
    L.sockets({
        "grip_primary": (0, 0, -.17),
        "contact_base": (0, 0, -.40),
        "contact_tip": (0, APEX_Y, -(U0 + R)),
        "holster": (0, 0, -.27),
    })


def build(L):
    _build(L, 0)


def build_lod1(L):
    _build(L, 1)
