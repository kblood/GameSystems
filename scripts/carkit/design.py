"""Design file: key lines and graphics as Blender NURBS curves (OpenCity docs/VEHICLE_SYSTEM_DIRECTION_2026-12.md §5, §10).

A design .blend holds
  KL_<name>   open 3D key lines (side silhouette, plan, belt, shoulder, roof rail ...). Each must be monotone in y
              (Blender -Y is forward), so the builder reads it as x(y), z(y).
  G<P>_<name> closed 2D graphics (split lines, window outlines, lamps, grilles) drawn in one projection:
              GS_ side view  (y, z)   GF_ front view (x, z)   GR_ rear view (x, z)   GT_ top view (x, y)
              Graphics are drawn for the +x side; the builder mirrors them (side views apply to both flanks).
  Design      an empty whose custom properties hold platform hard points and section parameters (JSON strings).
A person edits the curves in the viewport; an agent edits them through bpy or a seed module. Pivots, seats and
anchors are outputs of the build, never inputs here.
"""
import json
import numpy as np

from . import bspline as B

try:
    import bpy
except ImportError:
    bpy = None

PROJ = {'GS': ('y', 'z'), 'GF': ('x', 'z'), 'GR': ('x', 'z'), 'GT': ('x', 'y'), 'GW': ('s', 'z')}
AXIS = {'x': 0, 'y': 1, 'z': 2}


class Line:
    """An open key line sampled densely and read as functions of y."""

    def __init__(self, name, ctrl, samples=6000):
        self.name = name
        self.ctrl = np.asarray(ctrl, float)
        p = B.eval_open(self.ctrl, np.linspace(0, 1, samples))
        if p[-1, 1] < p[0, 1]:
            p = p[::-1]
        self.dense = p                              # every sample, also where y stalls (plan corners)
        y = np.maximum.accumulate(p[:, 1])          # guard tiny non-monotone wiggles
        keep = np.concatenate([[True], np.diff(y) > 1e-9])
        self.pts = p[keep]
        self.y = y[keep]
        # arc length along the line (for station spacing)
        d = np.linalg.norm(np.diff(self.pts, axis=0), axis=1)
        self.s = np.concatenate([[0.], np.cumsum(d)])

    @property
    def y0(self):
        return self.y[0]

    @property
    def y1(self):
        return self.y[-1]

    def x(self, y):
        return np.interp(y, self.y, self.pts[:, 0])

    def z(self, y):
        return np.interp(y, self.y, self.pts[:, 2])

    def arc(self, y):
        return np.interp(y, self.y, self.s)


class Graphic:
    """A closed 2D outline in one projection with a vectorised signed distance (negative inside).
    ctrl: 2D control points in the projection's axes (see PROJ)."""

    def __init__(self, name, ctrl, cyclic=True, samples=360):
        self.name = name
        self.kind = name[:2]
        self.axes = PROJ[self.kind]
        self.ctrl = np.asarray(ctrl, float)[:, :2]
        if cyclic:
            self.poly = B.eval_cyclic(self.ctrl, np.linspace(0, 1, samples, endpoint=False))
        else:
            self.poly = self.ctrl.copy()

    def coords(self, V):
        a, b = self.axes
        ca = np.abs(V['x']) if a == 'x' else V[a]
        return ca, V[b]

    def bbox(self):
        return self.poly.min(0), self.poly.max(0)

    def sdf(self, V):
        a, b = self.coords(V)
        return poly_sdf(np.stack([a, b], 1), self.poly)


class PlanPath:
    """The plan outline of the body (half): front centre -> Width line -> rear centre, as a polyline with arc length.
    Its arc length s is the horizontal axis of the wrap view (GW_ graphics): one unrolled elevation of the front,
    side and rear, so lamps and split lines that turn a corner are one outline."""

    def __init__(self, width_line, n_side=1600, n_end=80):
        side = width_line.dense[:, :2]
        idx = np.linspace(0, len(side) - 1, n_side).round().astype(int)
        side = side[idx]
        front = np.stack([np.linspace(0, side[0, 0], n_end, endpoint=False), np.full(n_end, side[0, 1])], 1)
        rear = np.stack([np.linspace(side[-1, 0], 0, n_end)[1:], np.full(n_end - 1, side[-1, 1])], 1)
        P = np.concatenate([front, side, rear])
        keep = np.concatenate([[True], np.linalg.norm(np.diff(P, axis=0), axis=1) > 1e-7])
        self.P = P[keep]
        self.s = np.concatenate([[0.], np.cumsum(np.linalg.norm(np.diff(self.P, axis=0), axis=1))])
        self.length = self.s[-1]
        # Wrap map for body points (s_wrap): horizontal projection between the two widest stations, radial from the
        # centre line at those stations over the nose and tail. Unlike the nearest outline point, it is continuous
        # inside the plan (hood top, floor), so a GW_ graphic never cuts along the medial axis.
        Px, Py = self.P[:, 0], self.P[:, 1]
        n0 = len(front)
        sx, sy, ss = Px[n0:n0 + len(side)], Py[n0:n0 + len(side)], self.s[n0:n0 + len(side)]
        mid = .5 * (sy[0] + sy[-1])
        fh, rh = sy < mid, sy >= mid
        self.yf = sy[fh][np.argmax(sx[fh])]
        self.yr = sy[rh][np.argmax(sx[rh])]
        m = (sy >= self.yf) & (sy <= self.yr)
        self._mid_y = np.maximum.accumulate(sy[m])
        self._mid_s = ss[m]
        f = Py <= self.yf
        f[n0 + len(side):] = False
        af = np.arctan2(Px[f], self.yf - Py[f])
        self._f_a, self._f_s = np.maximum.accumulate(af), self.s[f]
        r = Py >= self.yr
        r[:n0] = False
        ar = np.arctan2(Px[r], Py[r] - self.yr)[::-1]
        self._r_a, self._r_s = np.maximum.accumulate(ar), self.s[r][::-1]

    def s_wrap(self, x, y):
        """Continuous wrap coordinate for any body point (|x|, y): equals the arc length on the outline itself."""
        x = np.abs(np.asarray(x, float))
        y = np.asarray(y, float)
        out = np.interp(y, self._mid_y, self._mid_s)
        f = y < self.yf
        out[f] = np.interp(np.arctan2(x[f], self.yf - y[f]), self._f_a, self._f_s)
        r = y > self.yr
        out[r] = np.interp(np.arctan2(x[r], y[r] - self.yr), self._r_a, self._r_s)
        return out

    def s_of(self, x, y, block=3000):
        """Arc length of the nearest outline point for plan points (|x|, y) (exact for points on an offset of the
        outline, used to read GW_ curves back from the design file)."""
        Q = np.stack([np.abs(np.asarray(x, float)), np.asarray(y, float)], 1)
        A, Bp = self.P[:-1], self.P[1:]
        AB = Bp - A
        L2 = np.maximum((AB ** 2).sum(1), 1e-18)
        seg = np.sqrt(L2)
        out = np.empty(len(Q))
        for k in range(0, len(Q), block):
            q = Q[k:k + block]
            AQ = q[:, None, :] - A[None]
            t = np.clip((AQ * AB[None]).sum(2) / L2[None], 0, 1)
            D = AQ - t[..., None] * AB[None]
            d2 = (D ** 2).sum(2)
            j = d2.argmin(1)
            out[k:k + block] = self.s[j] + t[np.arange(len(q)), j] * seg[j]
        return out

    def at(self, s):
        """Plan point (x, y) and outward plan normal at arc length s. s < 0 and s > length continue across the centre
        line onto the other half (x < 0), so a graphic can overlap the centre and its edge never lies on it."""
        s = np.asarray(s, float)
        sign = np.where((s < 0) | (s > self.length), -1., 1.)
        s = np.where(s < 0, -s, np.where(s > self.length, 2 * self.length - s, s))
        x, n = self._at(s)
        return x * np.stack([sign, np.ones_like(sign)], -1), n * np.stack([sign, np.ones_like(sign)], -1)

    def s_signed(self, x, y):
        """Inverse of at() for points on (an offset of) the outline, either half."""
        x = np.asarray(x, float)
        s = self.s_of(x, y)
        neg = x < -1e-9
        return np.where(neg, np.where(s < .5 * self.length, -s, 2 * self.length - s), s)

    def _at(self, s):
        x = np.interp(s, self.s, self.P[:, 0])
        y = np.interp(s, self.s, self.P[:, 1])
        h = 1e-3
        dx = np.interp(s + h, self.s, self.P[:, 0]) - np.interp(s - h, self.s, self.P[:, 0])
        dy = np.interp(s + h, self.s, self.P[:, 1]) - np.interp(s - h, self.s, self.P[:, 1])
        n = np.stack([dy, -dx], -1)
        n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-12)
        return np.stack([x, y], -1), n


def poly_sdf(Q, P, block=6000):
    """Signed distance from points Q (k, 2) to the closed polygon P (m, 2); negative inside."""
    A = P
    Bp = np.roll(P, -1, axis=0)
    AB = Bp - A
    L2 = np.maximum((AB ** 2).sum(1), 1e-18)
    out = np.empty(len(Q))
    for s in range(0, len(Q), block):
        q = Q[s:s + block]
        AQ = q[:, None, :] - A[None, :, :]
        t = np.clip((AQ * AB[None]).sum(2) / L2[None], 0, 1)
        D = AQ - t[..., None] * AB[None]
        d = np.sqrt((D ** 2).sum(2)).min(1)
        ay, by = A[None, :, 1], Bp[None, :, 1]
        qy = q[:, 1:2]
        cond = (ay > qy) != (by > qy)
        xint = A[None, :, 0] + (qy - ay) / np.where(by - ay == 0, 1e-18, by - ay) * AB[None, :, 0]
        cross = cond & (q[:, 0:1] < xint)
        inside = (cross.sum(1) % 2) == 1
        out[s:s + block] = np.where(inside, -d, d)
    return out


def smooth_max(a, b, r):
    """Intersection of two signed distances with a rounded corner of radius r (Mote's rmax)."""
    ua, ub = np.maximum(a + r, 0), np.maximum(b + r, 0)
    return np.minimum(np.maximum(a, b), -r) + np.sqrt(ua * ua + ub * ub)


def rmax(r, *fs):
    out = fs[0]
    for f in fs[1:]:
        out = smooth_max(out, f, r)
    return out


def rmin(r, *fs):
    return -rmax(r, *[-f for f in fs])


class Design:
    """Key lines, graphics and parameters of one vehicle design."""

    def __init__(self, lines, graphics, props):
        self.lines = lines
        self.graphics = graphics
        self.props = props

    def __getitem__(self, k):
        return self.lines[k]

    def g(self, name):
        return self.graphics[name]

    # -------------------------------------------------------------- seed <-> .blend
    @classmethod
    def from_seed(cls, seed):
        lines = {k: Line(k, v) for k, v in seed['lines'].items()}
        graphics = {k: Graphic(k, v) for k, v in seed['graphics'].items()}
        return cls(lines, graphics, dict(seed.get('props', {})))

    @classmethod
    def from_blend_objects(cls):
        lines, graphics, props = {}, {}, {}
        for o in bpy.data.objects:
            if o.type == 'CURVE' and o.name.startswith('KL_'):
                ctrl, _ = B.read_curve(o)
                lines[o.name[3:]] = Line(o.name[3:], ctrl)
        plan = PlanPath(lines['Width']) if 'Width' in lines else None
        for o in bpy.data.objects:
            if o.type == 'CURVE' and o.name[:3] in ('GS_', 'GF_', 'GR_', 'GT_', 'GW_'):
                ctrl, cyc = B.read_curve(o)
                graphics[o.name] = Graphic(o.name, to2d(o.name, ctrl, plan), cyclic=cyc)
        d = bpy.data.objects.get('Design')
        if d is not None:
            for k in d.keys():
                v = d[k]
                props[k] = json.loads(v) if isinstance(v, str) and v[:1] in '[{' else v
        return cls(lines, graphics, props)

    @property
    def plan(self):
        if getattr(self, '_plan', None) is None:
            self._plan = PlanPath(self.lines['Width'])
        return self._plan


GW_OFFSET = .03     # wrap-view graphics are stored this far outside the plan outline so they show in the viewport


def to3d(name, pts2, plan=None):
    """Place a 2D graphic in its projection plane (GW_: wrapped around the plan outline) for the design file."""
    kind = name[:2]
    pts2 = np.asarray(pts2, float)
    if kind == 'GW':
        xy, n = plan.at(pts2[:, 0])
        xy = xy + n * GW_OFFSET
        return [(x, y, z) for (x, y), z in zip(xy, pts2[:, 1])]
    out = []
    for a, b in pts2:
        if kind == 'GS':
            out.append((1.25, a, b))
        elif kind == 'GF':
            out.append((a, -3.0, b))
        elif kind == 'GR':
            out.append((a, 3.0, b))
        else:
            out.append((a, b, 2.0))
    return out


def to2d(name, ctrl3, plan=None):
    kind = name[:2]
    c = np.asarray(ctrl3, float)
    if kind == 'GW':
        return np.stack([plan.s_signed(c[:, 0], c[:, 1]), c[:, 2]], 1)
    ia, ib = AXIS[PROJ[kind][0]], AXIS[PROJ[kind][1]]
    return np.stack([c[:, ia], c[:, ib]], 1)


def write_design_blend(seed, path):
    """Create a design .blend from a seed module: KL_/G*_ curves in their own collections plus the Design empty."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    ckl = bpy.data.collections.new('KeyLines')
    cg = bpy.data.collections.new('Graphics')
    sc.collection.children.link(ckl)
    sc.collection.children.link(cg)
    for k, v in seed['lines'].items():
        B.make_curve('KL_' + k, v, cyclic=False, collection=ckl)
    plan = PlanPath(Line('Width', seed['lines']['Width']))
    for k, v in seed['graphics'].items():
        B.make_curve(k, to3d(k, v, plan), cyclic=True, collection=cg)
    d = bpy.data.objects.new('Design', None)
    sc.collection.objects.link(d)
    for k, v in seed.get('props', {}).items():
        d[k] = json.dumps(v) if isinstance(v, (dict, list)) else v
    bpy.ops.wm.save_as_mainfile(filepath=path, compress=True)
    return path


def load_design_blend(path):
    """Append KL_/G*_ curves and the Design empty from a design .blend into the current file and read them."""
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n.startswith(('KL_', 'GS_', 'GF_', 'GR_', 'GT_', 'GW_')) or n == 'Design']
    col = bpy.data.collections.new('DesignCurves')
    bpy.context.scene.collection.children.link(col)
    for o in dst.objects:
        if o is not None:
            col.objects.link(o)
            o.hide_render = True
    D = Design.from_blend_objects()
    return D, col


# ---------------------------------------------------------------- authoring helpers for seeds


def outline(pts, r=.01):
    """Control points of a closed cubic B-spline that follows the polygon pts with rounded corners.
    pts: [(a, b)] or [(a, b, radius)]; radius 0 keeps a sharp corner (a triple control point)."""
    P = [np.array(p[:2], float) for p in pts]
    R = [p[2] if len(p) > 2 else r for p in pts]
    n = len(P)
    out = []
    for i in range(n):
        v, a, c = P[i], P[i - 1], P[(i + 1) % n]
        ri = R[i]
        if ri <= 0:
            out += [tuple(v)] * 3
            continue
        da, dc = a - v, c - v
        la, lc = np.linalg.norm(da), np.linalg.norm(dc)
        ra, rc = min(ri, .45 * la), min(ri, .45 * lc)
        out += [tuple(v + da / la * ra), tuple(v), tuple(v + dc / lc * rc)]
    return out


def polyline_offset(line, ys, dz=0., dx=0., attr='z'):
    """Points (y, line.z(y) + dz) along a key line, for drawing a side graphic parallel to it."""
    ys = np.asarray(ys, float)
    if attr == 'z':
        return [(float(y), float(line.z(y) + dz)) for y in ys]
    return [(float(line.x(y) + dx), float(y)) for y in ys]
