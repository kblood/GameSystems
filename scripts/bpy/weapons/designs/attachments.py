"""Attachment library: one att_<id> root per catalog attachment, exported together as export/weapons/attachments.glb.

build.py re-parents every child of the library root to the scene root, so each att_<id> exports as its own glTF root;
the runtime (extensions/weapons/three-models.js) detaches each one, zeroes its position and adds it under the weapon's
mounting socket (SLOT_SOCKETS). The grid offsets below only lay the library out for previews.

Conventions (extensions/weapons/README.md "W2 mounting sockets"): every root's origin is its mounting point and every part
is modelled in the weapon's axes (+Y up, -Z forward, +X right), so it needs no offset or rotation:
  optic   origin on the rail's top surface, centre of the mounting length; the optic extends +Y. Clamps fit wlib.rail()
          (21 mm spine, 24 mm slot bars); on a pistol slide plate the jaws sink into the slide like a slide cut.
  muzzle  origin at the bore exit; the device's closed rear face sits on it and the device extends -Z.
  under   origin on the rail's bottom surface; grips extend -Y.
  side    origin on the outer face of a right-hand rail; the part extends along its local +X, beam along -Z. A pistol's
          dust-cover socket is turned -90 degrees about Z, so the same part hangs below the frame.
  stock   origin at the centre of the receiver's rear face; stocks extend +Z.
Mounted parts carry sockets with the weapon's own names (attach_muzzle, attach_sight_rear/front, attach_grip_support,
attach_stock, attach_emit) and the runtime prefers them. Scopes carry a reticle_<id> mesh in the ocular plane.
att_extmag is an empty root: the runtime stretches the weapon's part_magazine instead.

Original, generic designs (no real product shapes). Materials: wlib roles plus Glass_lens and Emitter_lens. No lights.
"""

import math

SPEC = {"id": "attachments", "name": "Attachment Library", "kind": "attachments", "file": "attachments.glb",
        "budget": 60000}

# Library layout for previews only (x, z); the runtime zeroes every root's position when it mounts the part.
LAYOUT = {
    "reddot": (-.30, 0), "holo": (-.20, 0), "scope4": (-.07, 0), "scope8": (.08, 0),
    "supp_pistol": (-.30, -.24), "supp_rifle": (-.20, -.24), "brake": (-.10, -.24), "comp": (-.03, -.24),
    "choke": (.04, -.24),
    "vgrip": (-.30, .28), "agrip": (-.20, .28), "light": (-.12, .28), "laser": (-.04, .28), "combo": (.04, .28),
    "stock_brace": (-.26, .38), "stock_precision": (-.12, .38), "extmag": (.10, .38),
}

# Rail geometry from wlib.rail(): spine 21 mm wide, slot bars 24 mm wide and 4 mm deep under the top surface, spine
# 7 mm deep below them. Clamp jaws sit just outside the bars and hook under them onto the spine flanks.
JAW_IN = .0123
JAW_T = .0032
JAW_DEPTH = .0090
LIP_IN = .0107


# --------------------------------------------------------------------------------------------------------- helpers
def front(L, name, xy, z_front, z_rear, mat, parent, bevel=.0008):
    """Outline of (x, y) points extruded along Z from z_rear to z_front (for window frames and faces seen head-on)."""
    verts = [L.xyz((x, y, z)) for z in (z_rear, z_front) for x, y in xy]
    n = len(xy)
    faces = [tuple(reversed(range(n))), tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, (i + 1) % n + n, i + n) for i in range(n)]
    return L.finish(L._new_mesh(name, verts, faces), name, mat, parent, bevel)


def rrect(x0, x1, y0, y1, r_top=0.0, r_bottom=0.0, seg=4):
    """Rounded rectangle outline (counter-clockwise from the bottom left)."""
    pts = []

    def arc(cx, cy, r, a0, a1):
        if r <= 0:
            pts.append((cx, cy))
            return
        for i in range(seg + 1):
            a = a0 + (a1 - a0) * i / seg
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    arc(x0 + r_bottom, y0 + r_bottom, r_bottom, math.pi, 1.5 * math.pi) if r_bottom else pts.append((x0, y0))
    arc(x1 - r_bottom, y0 + r_bottom, r_bottom, 1.5 * math.pi, 2 * math.pi) if r_bottom else pts.append((x1, y0))
    arc(x1 - r_top, y1 - r_top, r_top, 0, .5 * math.pi) if r_top else pts.append((x1, y1))
    arc(x0 + r_top, y1 - r_top, r_top, .5 * math.pi, math.pi) if r_top else pts.append((x0, y1))
    return pts


def chamfer(pts, c=.0006):
    """Cut every corner of a lathe outline by `c` so the weighted normals keep flat faces flat. Axis points (r = 0) and
    groove points (flagged with a third value) stay as they are."""
    out = [pts[0][:2]]
    for a, b, d in zip(pts, pts[1:], pts[2:]):
        if b[1] <= 1e-6 or len(b) > 2:
            out.append(b[:2])
            continue
        cross = (b[0] - a[0]) * (d[1] - b[1]) - (b[1] - a[1]) * (d[0] - b[0])
        if abs(cross) < 1e-9:
            out.append(b)
            continue

        def toward(p, q):
            dz, dr = q[0] - p[0], q[1] - p[1]
            length = math.hypot(dz, dr)
            if length < 1e-9:
                return p
            t = min(c, length * .45) / length
            return (p[0] + dz * t, p[1] + dr * t)
        out += [toward(b, a), toward(b, d)]
    out.append(pts[-1][:2])
    return out


def grooves(z0, z1, r, count, depth=.0006, width=.0012):
    """Outline points for `count` shallow rings between z0 and z1 on radius r, in the direction z0 -> z1."""
    sign = 1 if z1 > z0 else -1
    pts = []
    for i in range(1, count + 1):
        z = z0 + (z1 - z0) * i / (count + 1)
        pts += [(z - sign * width, r, 1), (z - sign * width * .5, r - depth, 1), (z + sign * width * .5, r - depth, 1),
                (z + sign * width, r, 1)]
    return pts


def join(L, objects, name):
    """Join meshes into one object called `name` (kept separate from consolidate via L.KEEP_SEPARATE)."""
    import bpy
    bpy.ops.object.select_all(action="DESELECT")
    for ob in objects:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    if len(objects) > 1:
        bpy.ops.object.join()
    ob = bpy.context.object
    ob.name = name
    ob.data.name = name
    bpy.ops.object.select_all(action="DESELECT")
    return ob


class Frame:
    """Maps a clamp's (across, out, along) axes to the part's axes: top rails (x, +y, z), bottom rails (x, -y, z) and
    right-hand side rails (y, +x, z)."""

    def __init__(self, kind):
        self.kind = kind

    def p(self, u, v, w):
        return {"top": (u, v, w), "under": (u, -v, w), "side": (v, u, w)}[self.kind]

    def s(self, su, sv, sw):
        return {"top": (su, sv, sw), "under": (su, sv, sw), "side": (sv, su, sw)}[self.kind]


def clamp(L, root, kind, length, zc=0.0, plate=0.0, width=.030, mat="steel", nut=True):
    """Rail clamp: optional plate on the mount face (0 -> `plate` outward), jaws outside the slot bars that hook under them
    onto the spine, and a cross-bolt nut on the +across side."""
    f = Frame(kind)
    if plate:
        L.box("Clamp_plate", f.p(0, plate / 2, zc), f.s(width, plate, length), mat, root)
    top = max(plate, .002)
    for side in (-1, 1):
        u = side * (JAW_IN + JAW_T / 2)
        L.box("Clamp_jaw", f.p(u, (top - JAW_DEPTH) / 2, zc), f.s(JAW_T, top + JAW_DEPTH, length), mat, root, bevel=.0006)
        lip_u = side * (LIP_IN + (JAW_IN + .0004 - LIP_IN) / 2)
        L.box("Clamp_lip", f.p(lip_u, -JAW_DEPTH + .0013, zc), f.s(JAW_IN + .0004 - LIP_IN, .0026, length * .9), mat, root,
              bevel=0)
    if nut:
        a = f.p(JAW_IN + JAW_T - .0002, -.0040, zc)
        b = f.p(JAW_IN + JAW_T + .0022, -.0040, zc)
        L.rod("Clamp_nut", a, b, .0042, "edge", root, vertices=6, bevel=0)
        L.rod("Clamp_bolt_end", f.p(-JAW_IN - JAW_T + .0002, -.0040, zc), f.p(-JAW_IN - JAW_T - .0014, -.0040, zc), .0030,
              "edge", root, vertices=10, bevel=0)


def root_for(L, key):
    return L.empty("att_" + key, (0, 0, 0), L.MODEL_ROOT, "attachment")


# ---------------------------------------------------------------------------------------------------------- optics
def reddot(L, r):
    """Low micro reflex sight: closed rear emitter housing, open hood with an inclined window. Fits a pistol slide plate."""
    L.box("Base", (0, .0025, -.002), (.0250, .005, .042), "steel", r)
    clamp(L, r, "top", .024, zc=-.002, plate=0, nut=False)
    L.profile("Emitter_housing", [(.019, .004), (.019, .0140), (.0160, .0172), (.0040, .0172), (.0020, .0150),
                                  (.0020, .004)], .0236, "steel", parent=r, bevel=.0009)
    for side in (-1, 1):
        L.profile("Hood_wall", [(.0040, .004), (.0040, .0150), (-.0080, .0300), (-.0170, .0300), (-.0225, .0255),
                                (-.0225, .004)], .0026, "steel", x=side * .0112, parent=r, bevel=.0007)
    L.box("Hood_bridge", (0, .0287, -.0128), (.0250, .0026, .0090), "steel", r, bevel=.0007)
    L.box("Hood_sill", (0, .0058, -.0190), (.0200, .0030, .0060), "steel", r, bevel=.0005)
    L.profile("Window", [(-.0150, .0072), (-.0162, .0072), (-.0128, .0284), (-.0116, .0284)], .0200, "glass", parent=r, bevel=0)
    L.box("Emitter", (0, .0108, .0016), (.0030, .0030, .0010), "emissive", r, bevel=0)
    L.rod("Windage_screw", (.0118, .0105, .0105), (.0136, .0105, .0105), .0026, "edge", r, vertices=12)
    L.rod("Elevation_screw", (0, .0170, .0105), (0, .0186, .0105), .0026, "edge", r, vertices=12)
    L.box("Brightness_up", (-.0123, .0105, .0135), (.0012, .0040, .0045), "rubber", r, bevel=.0004)
    L.box("Brightness_down", (-.0123, .0105, .0075), (.0012, .0040, .0045), "rubber", r, bevel=.0004)
    L.box("Battery_tray", (.0124, .0110, .0150), (.0010, .0060, .0060), "edge", r, bevel=.0003)
    sight(L, r, .0178, .019, -.0150)


def holo(L, r):
    """Holographic sight: rear electronics block with a sloped top, arched window frame, side battery tube."""
    L.box("Base", (0, .0030, -.0005), (.0300, .0060, .0740), "steel", r)
    clamp(L, r, "top", .040, zc=.006, plate=0, nut=False)
    L.profile("Rear_block", [(.0365, .006), (.0365, .0250), (.0315, .0310), (.0060, .0310), (.0010, .0270),
                             (.0010, .006)], .0290, "steel", parent=r, bevel=.0012)
    frame = front(L, "Window_frame", rrect(-.0185, .0185, .0050, .0495, r_top=.0075), -.0370, -.0110, "steel", r, bevel=.001)
    L.subtract_mesh(frame, front(L, "Window_cut", rrect(-.0150, .0150, .0110, .0455, r_top=.0045), -.0400, -.0080,
                                 "steel", r, bevel=0))
    front(L, "Window_glass", rrect(-.0151, .0151, .0109, .0456, r_top=.0046), -.0248, -.0240, "glass", r, bevel=0)
    L.box("Frame_top_rib", (0, .0507, -.0240), (.0100, .0025, .0200), "steel", r, bevel=.0006)
    L.box("Projector_lens", (0, .0185, .0006), (.0110, .0050, .0012), "emissive", r, bevel=0)
    L.box("Projector_hood", (0, .0222, -.0030), (.0140, .0016, .0070), "steel", r, bevel=.0004)
    for x in (-.0070, .0070):
        L.box("Rear_button", (x, .0185, .0371), (.0085, .0065, .0016), "rubber", r, bevel=.0005)
    L.lathe("Battery_tube", (-.0205, .0155, 0), chamfer([(.0350, 0), (.0350, .0058), (.0336, .0066), (-.0090, .0066),
                                                        (-.0090, 0)]), "steel", r, segments=16)
    L.lathe("Battery_cap", (-.0205, .0155, 0), chamfer([(.0375, 0), (.0375, .0060), (.0345, .0068), (.0300, .0068),
                                                       (.0290, 0)]), "edge", r, segments=16)
    L.box("Throw_lever", (.0168, -.0010, .0060), (.0028, .0060, .0300), "edge", r, bevel=.0006)
    L.rod("Lever_pivot", (.0150, -.0030, .0185), (.0188, -.0030, .0185), .0030, "edge", r, vertices=12)
    sight(L, r, .0283, .0365, -.0240)


def scope(L, r, key, H, tube, eye_r, bell_r, obj_r, rear, front_z, saddle, rings, base, turret, reticle, side_knob=False):
    """Fixed-power rifle scope on a one-piece two-ring mount. z values are local (+Z toward the shooter)."""
    eye_lens = eye_r - .0025
    outline = [(rear - .0020, 0), (rear - .0020, eye_lens), (rear, eye_lens), (rear, eye_r)]
    outline += grooves(rear - .008, rear - .028, eye_r, 2)
    outline += [(rear - .036, eye_r), (rear - .058, tube), (saddle[0] + .010, tube), (saddle[0], saddle[2]),
                (saddle[1], saddle[2]), (saddle[1] - .010, tube), (front_z + .068, tube), (front_z + .036, bell_r),
                (front_z + .004, bell_r), (front_z, bell_r - .0012), (front_z, obj_r), (front_z + .0030, obj_r),
                (front_z + .0030, 0)]
    L.lathe("Scope_body", (0, H, 0), chamfer(outline, .0007), "steel", r, segments=24)
    L.rod("Ocular_lens", (0, H, rear - .0020), (0, H, rear - .0016), eye_lens - .0002, "glass", r, vertices=24, bevel=0)
    L.rod("Objective_lens", (0, H, front_z + .0030), (0, H, front_z + .0026), obj_r - .0002, "glass", r, vertices=24, bevel=0)
    L.ring("Objective_band", (0, H, front_z + .009), bell_r + .0006, bell_r - .0010, .010, "edge", r, segments=24)
    # Turrets: elevation on top, windage on the right; capped (scope4) or exposed and ribbed (scope8).
    tz = (saddle[0] + saddle[1]) / 2
    tr, th = turret
    knob = [(saddle[2] - .002, 0), (saddle[2] - .002, tr * .80), (saddle[2] + .003, tr * .80), (saddle[2] + .003, tr)]
    knob += grooves(saddle[2] + .004, saddle[2] + th - .002, tr, 3 if th > .015 else 1, depth=.0008)
    knob = chamfer(knob + [(saddle[2] + th, tr), (saddle[2] + th, 0)], .0006)
    L.lathe("Elevation_turret", (0, H, tz), knob, "edge", r, segments=16, axis="y")
    L.lathe("Windage_turret", (0, H, tz), knob, "edge", r, segments=16, axis="x")
    L.box("Turret_index", (0, H + saddle[2] + .0010, tz - tr - .0004), (.0012, .0020, .0012), "paint", r, bevel=0)
    if side_knob:
        L.lathe("Focus_knob", (0, H, tz), chamfer([(-saddle[2] + .002, 0), (-saddle[2] + .002, .0080),
                                                    (-saddle[2] - .004, .0080), (-saddle[2] - .004, .0150),
                                                    (-saddle[2] - .011, .0150), (-saddle[2] - .011, 0)], .0007),
                "edge", r, segments=18, axis="x")
    # Mount: base plate on the rail, a jaw set under each ring, neck and split ring with cap screws.
    L.box("Mount_base", (0, .0025, (base[0] + base[1]) / 2), (.0220, .0050, base[1] - base[0]), "steel", r, bevel=.0008)
    ring_out = tube + .0042
    for z in rings:
        clamp(L, r, "top", .016, zc=z, plate=0, nut=True)
        L.box("Ring_neck", (0, (.004 + H - ring_out + .003) / 2, z), (.0150, H - ring_out + .003 - .004, .0130), "steel", r,
              bevel=.0010)
        L.ring("Scope_ring", (0, H, z), ring_out, tube - .0003, .0130, "steel", r, segments=24)
        for side in (-1, 1):
            L.box("Ring_cap_ear", (side * (ring_out + .0010), H + .0020, z), (.0040, .0050, .0130), "steel", r, bevel=.0008)
            L.rod("Ring_cap_screw", (side * (ring_out - .0010), H + .0060, z), (side * (ring_out - .0010), H + .0072, z), .0022,
                  "edge", r, vertices=8, bevel=0)
    sight(L, r, H, rear, front_z)
    # Reticle in the ocular plane, on the eye side of the ocular lens (polymer = black).
    zr = rear - .0015
    parts = []
    for i, (cx, cy, sx, sy) in enumerate(reticle(eye_lens - .0004)):
        parts.append(L.box(f"reticle_{key}_{i}", (cx, H + cy, zr), (sx, sy, .00012), "polymer", r, bevel=0))
    join(L, parts, f"reticle_{key}")


def duplex(R):
    thick, thin, gap = .0009, .00022, R * .36
    return [(0, (gap + R) / 2, thick, R - gap), (0, -(gap + R) / 2, thick, R - gap),
            ((gap + R) / 2, 0, R - gap, thick), (-(gap + R) / 2, 0, R - gap, thick),
            (0, 0, 2 * gap, thin), (0, 0, thin, 2 * gap)]


def mildot(R):
    thick, thin, gap, step = .0008, .00020, R * .62, R * .12
    marks = [(0, (gap + R) / 2, thick, R - gap), (0, -(gap + R) / 2, thick, R - gap),
             ((gap + R) / 2, 0, R - gap, thick), (-(gap + R) / 2, 0, R - gap, thick),
             (0, 0, 2 * gap, thin), (0, 0, thin, 2 * gap)]
    for i in range(1, 5):
        for s in (-1, 1):
            marks += [(s * i * step, 0, .0007, .0007), (0, s * i * step, .0007, .0007)]
    return marks


def scope4(L, r):
    scope(L, r, "scope4", H=.0320, tube=.0127, eye_r=.0185, bell_r=.0205, obj_r=.0176, rear=.1350, front_z=-.1350,
          saddle=(.040, -.016, .0158), rings=(.060, -.050), base=(-.061, .071), turret=(.0098, .0115), reticle=duplex)


def scope8(L, r):
    scope(L, r, "scope8", H=.0400, tube=.0150, eye_r=.0210, bell_r=.0262, obj_r=.0232, rear=.1600, front_z=-.1700,
          saddle=(.048, -.018, .0185), rings=(.068, -.062), base=(-.074, .082), turret=(.0118, .0185), reticle=mildot,
          side_knob=True)


def sight(L, r, height, rear, front_z):
    L.empty("attach_sight_rear", (0, height, rear), r, "sight_rear")
    L.empty("attach_sight_front", (0, height, front_z), r, "sight_front")


# ---------------------------------------------------------------------------------------------------- muzzle devices
# Each device's closed rear face sits on the bore exit (z = 0) with a thread collar about the barrel's diameter; its own
# attach_muzzle is the centre of its front bore, so the flash and the shot start there.
def muzzle_socket(L, r, z):
    L.empty("attach_muzzle", (0, 0, z), r, "muzzle")


def supp_pistol(L, r):
    """Pistol-calibre suppressor, 34 x 158 mm: thread collar, grip bands at the rear, ridged front cap."""
    length, R = .158, .0170
    outline = [(0, 0), (0, .0102), (-.0060, .0102), (-.0075, .0150), (-.0090, R)]
    outline += grooves(-.012, -.034, R, 3, depth=.0007, width=.0014)
    outline += [(-.1395, R), (-.1395, 0)]
    L.lathe("Suppressor_body", (0, 0, 0), chamfer(outline, .0006), "steel", r, segments=24)
    cap = [(-.1392, 0), (-.1392, R + .0004)] + grooves(-.1400, -.1500, R + .0004, 1, depth=.0006)
    cap += [(-.1545, R + .0004), (-length, R - .0026), (-length, .0050), (-length + .0100, .0050), (-length + .0100, 0)]
    L.lathe("Front_cap", (0, 0, 0), chamfer(cap, .0005), "edge", r, segments=24)
    muzzle_socket(L, r, -length)


def supp_rifle(L, r):
    """Rifle suppressor, 42 x 180 mm: mount collar with wrench flats, baffle-stack bands, vented front cap."""
    length, R = .180, .0210
    outline = [(0, 0), (0, .0105), (-.0080, .0105), (-.0090, .0150), (-.0260, .0150), (-.0300, R)]
    z = -.036
    while z > -.140:
        outline += [(z, R, 1), (z - .0015, R - .0012, 1), (z - .0035, R - .0012, 1), (z - .0050, R, 1)]
        z -= .021
    outline += [(-.1585, R), (-.1585, 0)]
    L.lathe("Suppressor_body", (0, 0, 0), chamfer(outline, .0006), "steel", r, segments=22)
    for side in (-1, 1):
        L.box("Collar_flat", (side * .0135, 0, -.0175), (.0040, .0150, .0150), "edge", r, bevel=0)
    L.lathe("Front_cap", (0, 0, 0), chamfer([(-.1582, 0), (-.1582, R + .0005), (-.1680, R + .0005), (-length, R - .0040),
                                             (-length, .0055), (-length + .0120, .0055), (-length + .0120, 0)], .0005),
            "edge", r, segments=22)
    muzzle_socket(L, r, -length)


def ported(L, r, name, outline, cutters, mat="edge", segments=24):
    body = L.lathe(name, (0, 0, 0), chamfer(outline, .0005), mat, r, segments=segments)
    for center, size in cutters:
        L.subtract_mesh(body, L.box("Port_cut", center, size, mat, r, bevel=0))
    return body


def brake(L, r):
    """Side-ported brake, 22 x 58 mm: three through-ports each side, flat top and bottom webs."""
    length, R, bore = .058, .0110, .0046
    outline = [(0, 0), (0, .0100), (-.0060, .0100), (-.0070, R), (-length + .0020, R), (-length, R - .0020),
               (-length, bore), (-.0040, bore), (-.0040, 0)]
    cuts = [((0, 0, z), (.030, .0072, .0070)) for z in (-.0170, -.0290, -.0410)]
    ported(L, r, "Brake_body", outline, cuts, "steel")
    muzzle_socket(L, r, -length)


def comp(L, r):
    """Top-port compensator, 22 x 50 mm: three vents through the top wall into the bore."""
    length, R, bore = .050, .0110, .0046
    outline = [(0, 0), (0, .0100), (-.0060, .0100), (-.0070, R), (-.0420, R), (-length, R - .0030), (-length, bore),
               (-.0040, bore), (-.0040, 0)]
    cuts = [((0, .0090, z), (.0060, .0110, .0045)) for z in (-.0180, -.0260, -.0340)]
    ported(L, r, "Comp_body", outline, cuts, "steel")
    muzzle_socket(L, r, -length)


def choke(L, r):
    """Extended shotgun choke tube, 24 x 44 mm: knurled band and a four-slot ported tip."""
    length, R, bore = .044, .0118, .0092
    outline = [(0, 0), (0, .0110), (-.0040, .0110), (-.0045, R + .0012)]
    outline += grooves(-.005, -.016, R + .0012, 3, depth=.0006, width=.0010)
    outline += [(-.0170, R + .0012), (-.0180, R), (-length, R), (-length, bore), (-.0060, bore), (-.0060, 0)]
    cuts = [((0, 0, -.034), (.030, .0040, .0100)), ((0, 0, -.034), (.0040, .030, .0100))]
    ported(L, r, "Choke_tube", outline, cuts, "edge")
    muzzle_socket(L, r, -length)


# ------------------------------------------------------------------------------------------------------- foregrips
def vgrip(L, r):
    """Vertical foregrip, 100 mm below the rail: clamp, tapered body, ribbed rubber sleeve, end cap."""
    clamp(L, r, "under", .040, plate=.0060, width=.030, mat="polymer")
    body = [(-.0050, 0), (-.0050, .0140), (-.0140, .0135), (-.0200, .0158), (-.0300, .0150), (-.0850, .0150),
            (-.0950, .0168), (-.1020, .0168), (-.1035, .0150), (-.1035, 0)]
    L.lathe("Grip_body", (0, 0, 0), chamfer(body, .0008), "polymer", r, segments=16, axis="y")
    sleeve = [(-.0300, 0), (-.0300, .0160)]
    sleeve += grooves(-.0310, -.0840, .0160, 3, depth=.0008, width=.0018)
    sleeve += [(-.0850, .0160), (-.0850, 0)]
    L.lathe("Grip_sleeve", (0, 0, 0), chamfer(sleeve, .0005), "rubber", r, segments=16, axis="y")
    L.empty("attach_grip_support", (0, -.0450, 0), r, "grip_support")


def agrip(L, r):
    """Angled foregrip: a low wedge whose sloped face rests in the support hand's thumb web."""
    clamp(L, r, "under", .060, plate=.0050, width=.028, mat="polymer")
    outline = [(.0330, -.0040), (-.0400, -.0040), (-.0450, -.0110), (-.0440, -.0300), (-.0360, -.0400), (.0250, -.0140),
               (.0330, -.0090)]
    L.profile("Grip_wedge", outline, .0230, "polymer", parent=r, bevel=.0020)
    a, b = (-.0360, -.0400), (.0250, -.0140)
    d = ((b[0] - a[0]), (b[1] - a[1]))
    n = math.hypot(*d)
    d = (d[0] / n, d[1] / n)
    out = (d[1], -d[0])
    for t in (.28, .48, .68):
        c = (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)
        pts = [(c[0] - d[0] * .0025 + out[0] * s, c[1] - d[1] * .0025 + out[1] * s) for s in (-.0010, .0012)]
        pts += [(c[0] + d[0] * .0025 + out[0] * s, c[1] + d[1] * .0025 + out[1] * s) for s in (.0012, -.0010)]
        L.profile("Thumb_rib", pts, .0200, "rubber", parent=r, bevel=.0004)
    L.empty("attach_grip_support", (0, -.0180, -.0050), r, "grip_support")


# ------------------------------------------------------------------------------------------------------- side parts
# Local frame: the clamp face is the x = 0 plane on the rail's outer face, the rail runs along Z and is 21 mm tall in Y.
def side_mount(L, r, length, zc, reach):
    clamp(L, r, "side", length, zc=zc, plate=.0050, width=.030, mat="steel")
    L.box("Clamp_bridge", (.0050 + reach / 2, 0, zc), (reach, .018, length * .8), "steel", r, bevel=.0008)


def light(L, r):
    """Weapon light, 31 mm head x 86 mm: tail switch, smooth body, flared finned head, glass lens."""
    cx = .0210
    side_mount(L, r, .028, .004, .006)
    body = [(.0340, 0), (.0340, .0090), (.0320, .0115)]
    body += [(.0230, .0118), (.0220, .0125), (-.0250, .0125), (-.0330, .0155)]
    body += grooves(-.0340, -.0450, .0155, 1, depth=.0008, width=.0014)
    body += [(-.0490, .0155), (-.0505, .0145), (-.0505, .0128), (-.0480, .0128), (-.0480, 0)]
    L.lathe("Light_body", (cx, 0, 0), chamfer(body, .0006), "steel", r, segments=20)
    L.lathe("Tail_switch", (cx, 0, 0), chamfer([(.0330, 0), (.0330, .0075), (.0370, .0075), (.0385, .0040), (.0385, 0)], .0008), "rubber",
            r, segments=16)
    L.rod("Lens", (cx, 0, -.0482), (cx, 0, -.0486), .0127, "glass", r, vertices=20, bevel=0)
    for s in (-1, 1):
        L.box("Paddle_switch", (.0080, s * .0120, .0210), (.0060, .0028, .0120), "polymer", r, bevel=.0006)
    L.empty("attach_emit", (cx, 0, -.0486), r, "emit")


def laser(L, r):
    """Compact laser module, 20 x 20 x 52 mm: aperture boss, adjustment screws, rear push button."""
    side_mount(L, r, .024, .004, .003)
    L.box("Laser_housing", (.0160, 0, -.0060), (.0200, .0200, .0480), "polymer", r, bevel=.0020)
    ax, ay = .0170, .0030
    L.lathe("Aperture_boss", (ax, ay, 0), chamfer([(-.0290, 0), (-.0290, .0055), (-.0340, .0055), (-.0340, .0030), (-.0325, .0030),
                                                   (-.0325, 0)], .0004), "edge", r, segments=16)
    L.rod("Aperture_lens", (ax, ay, -.0326), (ax, ay, -.0329), .0029, "glass", r, vertices=16, bevel=0)
    L.rod("Windage_screw", (.0258, -.0040, -.0120), (.0272, -.0040, -.0120), .0026, "edge", r, vertices=12)
    L.rod("Elevation_screw", (.0160, .0098, -.0180), (.0160, .0112, -.0180), .0026, "edge", r, vertices=12)
    L.box("Push_button", (.0170, 0, .0190), (.0100, .0100, .0024), "rubber", r, bevel=.0008)
    L.empty("attach_emit", (ax, ay, -.0329), r, "emit")


def combo(L, r):
    """Light and laser in one housing, 32 x 32 x 70 mm: light head outboard, laser aperture beside it near the rail."""
    side_mount(L, r, .030, .006, .003)
    L.box("Combo_housing", (.0215, .0010, -.0060), (.0330, .0300, .0560), "polymer", r, bevel=.0025)
    hx, hy = .0240, -.0030
    head = [(-.0300, 0), (-.0300, .0110), (-.0340, .0140)] + grooves(-.0350, -.0440, .0140, 1, depth=.0007) + \
        [(-.0465, .0140), (-.0480, .0130), (-.0480, .0112), (-.0460, .0112), (-.0460, 0)]
    L.lathe("Light_head", (hx, hy, 0), chamfer(head, .0005), "steel", r, segments=20)
    L.rod("Light_lens", (hx, hy, -.0462), (hx, hy, -.0466), .0111, "glass", r, vertices=20, bevel=0)
    lx, ly = .0105, .0115
    L.lathe("Laser_boss", (lx, ly, 0), chamfer([(-.0320, 0), (-.0320, .0040), (-.0390, .0040), (-.0390, .0024), (-.0378, .0024),
                                                (-.0378, 0)], .0004), "edge", r, segments=14)
    L.rod("Laser_lens", (lx, ly, -.0379), (lx, ly, -.0382), .0023, "glass", r, vertices=14, bevel=0)
    L.box("Mode_button", (.0230, .0165, .0100), (.0120, .0020, .0120), "rubber", r, bevel=.0006)
    L.box("Rear_switch", (.0215, .0010, .0230), (.0180, .0160, .0030), "rubber", r, bevel=.0008)
    L.empty("attach_emit", (hx, hy, -.0466), r, "emit")
    L.empty("attach_emit_laser", (lx, ly, -.0382), r, "emit_laser")


# ---------------------------------------------------------------------------------------------------------- stocks
# Origin at the centre of the receiver's rear face; the mount face is z = 0 and the stock extends +Z.
def stock_brace(L, r):
    """Folding wire brace for pistols and SMGs: hinge block, twin wire struts, padded butt plate. 228 mm long."""
    L.box("Hinge_block", (0, -.0020, .0110), (.0220, .0300, .0220), "steel", r, bevel=.0015)
    L.rod("Hinge_pin", (-.0125, -.0080, .0160), (.0125, -.0080, .0160), .0035, "edge", r, vertices=12)
    L.box("Release_button", (-.0118, .0060, .0080), (.0020, .0060, .0080), "rubber", r, bevel=.0005)
    for x in (-.0075, .0075):
        L.rod("Upper_strut", (x, .0060, .0200), (x, .0080, .2140), .0034, "steel", r, vertices=10)
        L.rod("Lower_strut", (x, -.0130, .0200), (x, -.0560, .2140), .0034, "steel", r, vertices=10)
    L.box("Strut_web", (0, -.0150, .1300), (.0170, .0440, .0060), "steel", r, bevel=.0010)
    L.profile("Butt_plate", [(.2100, .0140), (.2200, .0170), (.2200, -.0700), (.2100, -.0700)], .0320, "polymer",
              parent=r, bevel=.0020)
    L.profile("Butt_pad", [(.2195, .0150), (.2280, .0140), (.2290, .0100), (.2290, -.0640), (.2280, -.0680),
                           (.2195, -.0690)], .0300, "rubber", parent=r, bevel=.0015)
    L.empty("attach_stock", (0, -.0270, .2290), r, "stock")


def stock_precision(L, r):
    """Precision rifle stock: buffer tube with lock ring, open-frame body, raised cheek riser, 25 mm recoil pad. 330 mm."""
    L.lathe("Lock_ring", (0, 0, 0), chamfer([(0, 0), (0, .0185), (.0090, .0185), (.0090, 0)], .0008), "edge", r,
            segments=12)
    L.lathe("Buffer_tube", (0, 0, 0), chamfer([(.0080, 0), (.0080, .0150), (.1400, .0150), (.1400, 0)], .0008), "steel",
            r, segments=24)
    outline = [(.0600, .0200), (.3050, .0220), (.3050, -.1020), (.2700, -.1020), (.1450, -.0420), (.0800, -.0290),
               (.0600, -.0180)]
    body = L.profile("Stock_body", outline, .0420, "polymer", parent=r, bevel=.0025)
    L.subtract_mesh(body, L.profile("Lightening_cut", [(.1500, -.0180), (.2700, -.0180), (.2700, -.0800)], .0600,
                                    "polymer", parent=r, bevel=0))
    L.profile("Cheek_riser", [(.1100, .0190), (.1100, .0300), (.1220, .0400), (.2400, .0400), (.2520, .0300),
                              (.2520, .0190)], .0360, "polymer", parent=r, bevel=.0025)
    L.rod("Riser_knob", (-.0210, .0050, .1800), (-.0270, .0050, .1800), .0060, "edge", r, vertices=16)
    L.profile("Recoil_pad", [(.3040, .0240), (.3250, .0230), (.3300, .0170), (.3300, -.0960), (.3250, -.1030),
                             (.3040, -.1040)], .0440, "rubber", parent=r, bevel=.0030)
    L.rod("Sling_cup", (.0212, -.0700, .2850), (.0230, -.0700, .2850), .0055, "edge", r, vertices=16)
    L.empty("attach_stock", (0, -.0400, .3300), r, "stock")


# ------------------------------------------------------------------------------------------------------------ build
BUILDERS = {"reddot": reddot, "holo": holo, "scope4": scope4, "scope8": scope8,
            "supp_pistol": supp_pistol, "supp_rifle": supp_rifle, "brake": brake, "comp": comp, "choke": choke,
            "vgrip": vgrip, "agrip": agrip, "light": light, "laser": laser, "combo": combo,
            "stock_brace": stock_brace, "stock_precision": stock_precision}


def build(L):
    L.KEEP_SEPARATE = tuple(set(L.KEEP_SEPARATE) | {"reticle_scope4", "reticle_scope8"})
    for key, (x, z) in LAYOUT.items():
        builder = BUILDERS.get(key)
        if builder is None and key != "extmag":
            continue
        root = root_for(L, key)
        if builder:
            builder(L, root)
        else:
            root["note"] = "No mesh: the runtime stretches the weapon's part_magazine along its insertion axis."
        root.location = L.xyz((x, 0, z))
