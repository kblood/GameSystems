"""Cubic B-spline evaluation (numpy) and Blender NURBS curve I/O for design files.

Key lines and graphics in a design .blend are NURBS curves of order 4 (cubic). Open curves use endpoint (clamped)
knots, closed graphics use cyclic (periodic) knots: both are C2, which is what keeps zebra stripes smooth. The
evaluation here matches Blender's uniform knot vectors, so what a person sees in the viewport is what gets built.
"""
import numpy as np

try:
    import bpy
except ImportError:          # unit tests outside Blender
    bpy = None


def clamped_knots(n, p=3):
    inner = n - p - 1
    return np.concatenate([np.zeros(p + 1), np.arange(1, inner + 1) / (inner + 1), np.ones(p + 1)])


def basis(t, knots, n, p=3):
    """Cox-de Boor basis matrix (len(t), n) for parameters t inside [knots[p], knots[n]]."""
    t = np.asarray(t, float)
    lo, hi = knots[p], knots[n]
    t = np.clip(t, lo, hi - 1e-12 * max(1., abs(hi)))
    nk = len(knots) - 1
    N = np.zeros((t.size, nk))
    for i in range(nk):
        N[:, i] = (knots[i] <= t) & (t < knots[i + 1])
    for k in range(1, p + 1):
        for i in range(nk - k):
            d1 = knots[i + k] - knots[i]
            d2 = knots[i + k + 1] - knots[i + 1]
            a = (t - knots[i]) / d1 * N[:, i] if d1 > 0 else 0.
            b = (knots[i + k + 1] - t) / d2 * N[:, i + 1] if d2 > 0 else 0.
            N[:, i] = a + b
    return N[:, :n]


def eval_open(ctrl, t, p=3):
    """Clamped cubic B-spline through control points ctrl (n, d) at t in [0, 1]."""
    ctrl = np.asarray(ctrl, float)
    n = len(ctrl)
    if n <= p:
        p = n - 1
    return basis(t, clamped_knots(n, p), n, p) @ ctrl


def eval_cyclic(ctrl, t, p=3):
    """Periodic uniform cubic B-spline (closed) at t in [0, 1)."""
    ctrl = np.asarray(ctrl, float)
    n = len(ctrl)
    ext = np.concatenate([ctrl, ctrl[:p]])
    knots = np.arange(n + 2 * p + 1, dtype=float)
    tt = p + (np.asarray(t, float) % 1.0) * n
    return basis(tt, knots, n + p, p) @ ext


def basis_open_batch(t, n, p=3):
    """Basis rows for many parameters at once (same control count): (len(t), n)."""
    return basis(t, clamped_knots(n, p), n, p)


# ---------------------------------------------------------------- Blender curve objects


def make_curve(name, pts, cyclic=False, collection=None, resolution=32):
    """A NURBS (order 4) curve object whose control points are pts [(x, y, z)]."""
    cu = bpy.data.curves.new(name, 'CURVE')
    cu.dimensions = '3D'
    sp = cu.splines.new('NURBS')
    sp.points.add(len(pts) - 1)
    for q, p in zip(sp.points, pts):
        q.co = (float(p[0]), float(p[1]), float(p[2]), 1.)
    sp.order_u = 4
    sp.use_cyclic_u = cyclic
    sp.use_endpoint_u = not cyclic
    sp.resolution_u = resolution
    o = bpy.data.objects.new(name, cu)
    (collection or bpy.context.scene.collection).objects.link(o)
    return o


def read_curve(o):
    """(control points (n, 3) in world space, cyclic) of the first spline of a curve object."""
    sp = o.data.splines[0]
    mw = o.matrix_world
    if sp.type == 'BEZIER':
        pts = [tuple(mw @ b.co) for b in sp.bezier_points]
    else:
        pts = [tuple(mw @ p.co.xyz) for p in sp.points]
    return np.array(pts, float), bool(sp.use_cyclic_u)
