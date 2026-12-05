"""Lane helpers for the improvised weapons (bat, crowbar, pipe, pip): a planar/straight section sweep, a helical tape wrap
and a fluted body. Files starting with _ are not built."""
import math

from mathutils import Vector

import wlib as L


def interp(table, x):
    """Piecewise-linear lookup in a list of (x, value) sorted by x."""
    if x <= table[0][0]:
        return table[0][1]
    for (xa, ya), (xb, yb) in zip(table, table[1:]):
        if x <= xb:
            return ya + (yb - ya) * (x - xa) / (xb - xa) if xb > xa else yb
    return table[-1][1]


def sweep(name, path, shape, mat, binormal=(1, 0, 0), parent=None, bevel=.0006, caps=True):
    """Extrude a closed 2D `shape` ([(u, v), ...] in -1..1) along `path`, a list of (point, width, thickness, offset).

    u runs along the binormal (default game +X) scaled by width and shifted by `offset`; v runs along the in-plane normal
    B x T scaled by thickness. Both ends are capped. Game-space points."""
    b0 = Vector(binormal)
    n = len(shape)
    pts = [Vector(p[0]) for p in path]
    verts = []
    for i, (p, w, t, off) in enumerate(path):
        tangent = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        normal = b0.cross(tangent).normalized()
        bin_ = tangent.cross(normal).normalized()
        centre = Vector(p)
        for u, v in shape:
            verts.append(L.xyz(centre + bin_ * (off + u * w) + normal * (v * t)))
    faces = []
    for i in range(len(path) - 1):
        for k in range(n):
            j = (k + 1) % n
            faces.append((i * n + k, i * n + j, (i + 1) * n + j, (i + 1) * n + k))
    if caps:
        faces.append(tuple(range(n)))
        faces.append(tuple(reversed(range((len(path) - 1) * n, len(path) * n))))
    return L.finish(L._new_mesh(name, verts, faces), name, mat, parent, bevel)


def polygon(sides, phase=0.0):
    return [(math.cos(phase + k * math.tau / sides), math.sin(phase + k * math.tau / sides)) for k in range(sides)]


def helix_tape(name, z_start, z_end, r_fn, width, pitch, thick, mat, segments=14, lift=None, parent=None):
    """A flat tape ribbon wound around the Z axis from z_start to z_end (game z). `r_fn(z)` is the surface radius under the
    tape. Adjacent wraps overlap (width > pitch): each turn's trailing edge stands `thick` proud of the previous turn and its
    leading edge sinks to 35 % of that, so a stepped lap edge spirals along the handle. `lift=(length, height)` peels the
    last `length` of the tape off the surface by `height`. Every face strip has its own vertices, so the laps shade crisply."""
    length = abs(z_end - z_start)
    sign = 1 if z_end > z_start else -1
    count = max(2, int(length / pitch * segments))
    verts = []
    for k in range(count + 1):
        d = length * k / count
        z = z_start + sign * d
        ang = math.tau * d / pitch
        r0 = r_fn(z)
        if lift:
            ramp = max(0.0, (d - (length - lift[0])) / lift[0])
            r0 += lift[1] * ramp * ramp
        r_in = r0 - .0004
        z_trail, z_lead = z - sign * width / 2, z + sign * width / 2
        c, s = math.cos(ang), math.sin(ang)
        for r, zz in ((r0 + thick * .35, z_lead), (r0 + thick, z_trail),      # 0 outer lead, 1 outer trail
                      (r_in, z_trail), (r0 + thick, z_trail),                 # 2 wall base, 3 wall top (trailing wall)
                      (r0 + thick * .35, z_lead), (r_in, z_lead)):            # 4 wall top, 5 wall base (leading wall)
            verts.append(L.xyz((r * c, r * s, zz)))
    faces = []
    for k in range(count):
        a, b = k * 6, (k + 1) * 6
        faces += [(a + 0, a + 1, b + 1, b + 0), (a + 2, a + 3, b + 3, b + 2), (a + 4, a + 5, b + 5, b + 4)]
    for k in (0, count):
        a = k * 6
        faces.append((a + 2, a + 1, a + 0, a + 5))
    return L.finish(L._new_mesh(name, verts, faces), name, mat, parent, 0)


def fluted_body(name, rings, flutes, samples, depth, mat, parent=None, y_fade=(.006, .066)):
    """A surface of revolution about +Y with `flutes` V-grooves (a "melon rib" body). `rings` is [(y, radius), ...] from the
    bottom (a zero radius closes it); the grooves fade out below y_fade[0] and above y_fade[1]. Crests sit at angle 0 (+X)."""
    n = flutes * samples
    verts, faces, ring_ids = [], [], []
    for y, r in rings:
        if r <= 1e-6:
            verts.append(L.xyz((0, y, 0)))
            ring_ids.append([len(verts) - 1])
            continue
        env = 0.0
        if y_fade[0] < y < y_fade[1]:
            env = math.sin(math.pi * (y - y_fade[0]) / (y_fade[1] - y_fade[0])) ** .6
        start = len(verts)
        for m in range(n):
            phi = math.tau * m / n
            groove = (.5 * (1 - math.cos(flutes * phi))) ** 3
            rr = r * (1 - depth * env * groove)
            verts.append(L.xyz((rr * math.cos(phi), y, -rr * math.sin(phi))))
        ring_ids.append(list(range(start, start + n)))
    for ra, rb in zip(ring_ids, ring_ids[1:]):
        if len(ra) == 1 and len(rb) == 1:
            continue
        if len(ra) == 1:
            faces += [(ra[0], rb[(i + 1) % n], rb[i]) for i in range(n)]
        elif len(rb) == 1:
            faces += [(ra[i], ra[(i + 1) % n], rb[0]) for i in range(n)]
        else:
            faces += [(ra[i], ra[(i + 1) % n], rb[(i + 1) % n], rb[i]) for i in range(n)]
    return L.finish(L._new_mesh(name, verts, faces), name, mat, parent, 0)
