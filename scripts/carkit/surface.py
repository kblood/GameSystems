"""One analytic surface family for a car body: body sides, shoulder, greenhouse, hood and deck in one loft.

S(u, t): u runs nose -> tail along stations, t runs bottom centre -> top centre around the half-section. Every
station section is a clamped cubic B-spline (C2) through a control polygon built from the design's key lines at
that station, so the greenhouse grows out of the body sides (no cab-on-body seam) and pillars flow into the
fenders and deck. The +x half is mirrored. Positions and normals are exact evaluations at (u, t), also for the
vertices created by cutting, so shading never depends on mesh density (Mote's reference-normal idea, made exact).

Cutting follows car_mote_hatch.py: a scalar field per vertex is cut along iso-levels (edge splits), and faces are
assigned to parts by their mean field value; bands around a level are deleted to make real shut-line gaps.
"""
import math
import numpy as np
import bmesh
from mathutils import Vector

from . import bspline as B
from .design import Design


def sstep(e0, e1, x):
    t = np.clip((np.asarray(x, float) - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def sstep2(e0, e1, x):
    """C2 smootherstep: the greenhouse fades in without a curvature jump (no bullseye at the pillar feet)."""
    t = np.clip((np.asarray(x, float) - e0) / (e1 - e0), 0, 1)
    return t * t * t * (t * (6 * t - 15) + 10)


def smin(a, b, r):
    return .5 * (a + b - np.sqrt((a - b) ** 2 + r * r))


def smax(a, b, r):
    return .5 * (a + b + np.sqrt((a - b) ** 2 + r * r))


# ---------------------------------------------------------------- section rule (cars with a greenhouse)
DEFAULT_PARAMS = dict(
    floor_in=.085, rocker_r=.022, sill_face=.055, tuck=.010, shoulder_r=.004, shoulder_drop=.040,
    upper_bulge=.004, glass_bulge=.008, roof_fillet=.040, a_fillet=.032, gh_grow=.10, top_edge=.020,
    smooth_u=0., smooth_h=.25, door_crown=0., sill_out=.008, crown_p=2.,
)
N_CTRL = 22


def section_ctrl(D, y, P):
    """Control polygons (n, N_CTRL, 2) in (x, z) for stations y (pre-deformation base coordinates)."""
    y = np.asarray(y, float)
    C = _section_raw(D, y, P)
    L = D.lines
    zb, zt = L['Bottom'].z(y), L['Top'].z(y)
    H = np.maximum(zt - zb, 0.)
    w = L['Width'].x(y)
    # End faces (nose and tail fascia): Top and Bottom close onto a seam there, and the section rule's own features
    # (widest point height, shoulder, chamfers) each move at their own rate, so a station can slide along the one
    # before it and the face folds in thin strips. Below a height of END_H the sections become copies of the
    # reference station at END_H squeezed onto its mid line (from the seam height at the centre to the widest point
    # at the side): every station then lies inside the one before it, and the face reads as one convex surface
    # closing onto that line.
    for k_end, (end, sgn) in enumerate(((L['Top'].y0, 1.), (L['Top'].y1, -1.))):
        ys = end + sgn * np.linspace(0, .4, 4001)
        Hs = np.maximum(L['Top'].z(ys) - L['Bottom'].z(ys), 0.)
        if Hs.max() < END_H[1]:
            continue
        yr = ys[int(np.argmax(Hs >= END_H[1]))]
        zone = (y - yr) * sgn < 0                    # between the reference station and the seam
        if not zone.any():
            continue
        Cr = _section_raw(D, np.array([yr]), P)[0]
        Cr[:, 0] = _monotone_x(Cr[None, :, 0])[0]    # no shoulder notch: each squeezed copy must stay inside
        one = lambda f: f(np.array([yr]))[0]          # noqa: E731
        zs = L['Top'].z(np.array([end]))[0]
        ztr, zbr, wr = one(L['Top'].z), one(L['Bottom'].z), one(L['Width'].x)
        xw, zw = Cr[7]                               # the widest point of the reference section

        # end_seam_p [nose, tail]: the seam rises from the centre to the widest point as (x / xw) ** p. p = 1 is
        # straight, a shallow V across the face with its point at the centre (a crease in the bumper); p > 1 runs
        # level through the middle and turns up into the corners (levelled outright, the copies pinched in two
        # diagonal creases up from the seam's ends to the corners)
        sp = (P.get('end_seam_p') or (1., 1.))[k_end]

        def zmid(x):                                 # one height per x, so both sides of the closed section coincide
            return zs + (zw - zs) * np.clip(x / xw, 0, 1) ** sp
        a = (w[zone] / wr)[:, None]
        # end_shrink: the copies also narrow as they close (to 1 - end_shrink of the reference width at the seam);
        # unshrunk, every copy's widest point sits on the seam end and the face corners pinch into a pole there
        sh = P.get('end_shrink', 0.)
        if sh:
            c = np.clip(1 - H[zone] / max(ztr - zbr, 1e-9), 0, 1)[:, None]
            a = a * (1 - sh * c * c * (3 - 2 * c))
        bu = ((zt[zone] - zs) / max(ztr - zs, 1e-9))[:, None]
        bd = ((zs - zb[zone]) / max(zs - zbr, 1e-9))[:, None]
        xr, zr = Cr[None, :, 0], Cr[None, :, 1]
        dz = zr - zmid(xr)
        Xs = xr * a
        Zs = zmid(Xs) + dz * np.where(dz >= 0, bu, bd)
        e = (1 - sstep2(END_H[0], END_H[1], H[zone]))[:, None]
        C[zone, :, 0] += (Xs - C[zone, :, 0]) * e
        C[zone, :, 1] += (Zs - C[zone, :, 1]) * e
    # Near the nose and tail faces the section flattens to a seam (H -> 0). The side points (sill, tuck, shoulder,
    # belt) keep their own x offsets there, so the flat section would zig-zag in x and the thin end rows would fold.
    # Blend x towards a monotone run (out to the widest point, then back to the centre) as the section closes.
    X = C[:, :, 0]
    mono = _monotone_x(X)
    q = sstep2(0., .10, H)[:, None]
    C[:, :, 0] = mono + (X - mono) * q
    return C


def _monotone_x(X, k=7):
    """Control x made monotone: rising to the widest point (index k, (w, zw)), then falling back to the centre."""
    return np.concatenate([np.maximum.accumulate(X[:, :k + 1], axis=1),
                           np.minimum.accumulate(X[:, k:], axis=1)[:, 1:]], 1)


END_H = (.30, .40)
CLAMP_H = (.42, .58)


# ---------------------------------------------------------------- ledges (crisp feature lines)
def ledge_eval(L, x, y, z, plan=None):
    """A ledge is a crisp feature line: on its proud side the surface stands out by `depth` right at the line (a step
    `step` wide, so it reads as an edge, not a dent) and blends back over `ramp`; the other side is untouched.
      axis 'x': a body-side line, drawn in the side view as (y, z); the proud side moves outward (+x)
      axis 'y': an end-face line, drawn in the rear / front view as (|x|, z); the proud side moves along y by `dir`
      axis 'w': a corner line, drawn in the wrap view as (z, s) (s: plan arc length, carkit.design.PlanPath, so it
                can run down a corner the plan turns round); d is s past the line, and the proud side moves out
                along the plan normal at s. Needs `plan`.
      axis 'z': a line on a near-level panel (a hood crease), drawn in plan as (y, |x|); d is |x| past the line
                (outboard), and the proud side moves up. The mask runs over z, so it stays off the faces below.
    span (a0, a1, a2, a3): fade in and out along the line's own axis; mask (m0, m1): fade in across it (x outboard
    for side lines, y towards the face for end and corner lines).
    Returns (d, steered d, fade): d is the height above the line. The steered field dives steeply below the body
    outside the ledge, so the mesh lines cut along it (carkit.car) stay on the panels it marks."""
    ax = L['axis']
    la, lz = np.asarray(L['line'], float).T
    if ax == 'w':
        a = np.asarray(z, float)
        d = plan.s_wrap(x, y) - np.interp(a, la, lz)
    elif ax == 'z':
        a = np.asarray(y, float)
        d = np.abs(x) - np.interp(a, la, lz)
    else:
        a = y if ax == 'x' else np.abs(x)
        d = z - np.interp(a, la, lz)
    s0, s1, s2, s3 = L['span']
    m0, m1 = L['mask']
    m = np.abs(x) if ax == 'x' else np.asarray(z, float) if ax == 'z' else np.asarray(y, float) * L.get('dir', 1.)
    fade = sstep(s0, s1, a) * (1 - sstep(s2, s3, a)) * sstep(m0, m1, m)
    steer = 10. * (np.maximum(s0 - a, 0) + np.maximum(a - s3, 0) + np.maximum(m0 - m, 0))
    return d, d + steer, fade


def ledge_offset(L, x, y, z, plan=None):
    d, _, fade = ledge_eval(L, x, y, z, plan)
    if not L.get('up', True):
        d = -d
    w = L['step']
    return L['depth'] * sstep(-w, w, d) * (1 - sstep(w, L['ramp'], d)) * fade


def pocket_eval(K, x, y, z):
    """A pocket: a rounded rectangle (centre, half size [h0, hz], corner radius r) sunk `depth` into the body.
      axis 'y' (default): drawn in the front or rear view (centre [x, z]) on the end face `face` (-1 front, +1 rear),
                sunk along y and faded in over mask (m0, m1) on y * face (a plate pocket)
      axis 'x': drawn in the side view (centre [y, z]) on the body side, sunk inward along x and faded in over mask
                (m0, m1) on |x|; scoop (y0, y1): the depth grows from nothing at y0 to full at y1, a cove open at
                one end with its wall and lip at the other (a side intake)
    Returns (signed distance to its outline, negative inside; fade)."""
    side = K.get('axis', 'y') == 'x'
    cx, cz = K['centre']
    hx, hz = K['half']
    r = K['r']
    a = np.asarray(y if side else x, float)
    qx = np.abs(a - cx) - (hx - r)
    qz = np.abs(np.asarray(z, float) - cz) - (hz - r)
    d = np.hypot(np.maximum(qx, 0), np.maximum(qz, 0)) + np.minimum(np.maximum(qx, qz), 0) - r
    fade = sstep(K['mask'][0], K['mask'][1], pocket_side(K, x, y))
    sc = K.get('scoop')
    if side and sc:
        fade = fade * sstep(sc[0], sc[1], a)
    return d, fade


def pocket_side(K, x, y):
    """The coordinate a pocket's mask runs over: |x| for a side pocket, y * face for an end-face one."""
    if K.get('axis', 'y') == 'x':
        return np.abs(np.asarray(x, float))
    return np.asarray(y, float) * K['face']


def hsat(H, k):
    """Feature strength that grows from 0 on the end seams to 1 on the full section: C2, unlike min(1, H / k),
    whose kink shows as a ring in the zebra where the body height passes k."""
    return sstep2(0., 1.4 * k, H)


def yval(v, y):
    """A section parameter: a number, or a table [(y, value), ...] interpolated along the car."""
    if isinstance(v, (list, tuple)):
        a = np.asarray(v, float)
        return np.interp(y, a[:, 0], a[:, 1])
    return v


def _section_raw(D, y, P):
    y = np.asarray(y, float)
    L = D.lines
    zb, zt = L['Bottom'].z(y), L['Top'].z(y)
    H = np.maximum(zt - zb, 0.)
    w = L['Width'].x(y)
    eps = 1e-4

    # The envelope clamps below keep the key lines inside the section where it closes onto the nose and tail
    # seams. They scale with H, which includes the greenhouse, so applied everywhere they would move the belt, the
    # shoulder and the sill over most of the car and switch on and off at the pillars (bullseyes in the zebra): they
    # act only where the section is lower than CLAMP_H, and fade in smoothly there.
    endw = 1 - sstep2(CLAMP_H[0], CLAMP_H[1], H)

    def zin(z, a, b):
        """Softly keep a key height inside the local envelope (only near the nose and tail faces)."""
        lo = zb + a * H
        hi = zt - b * H
        r = .04 * H + 1e-5
        return z + (smin(smax(z, lo, r), hi, r) - z) * endw

    def xin(x, m):
        return x + (smin(x, w - m, .01 + 1e-5) - x) * endw

    xs, zs = xin(L['Sill'].x(y), .025), zin(L['Sill'].z(y), .10, .80)
    zw = zin(L['Width'].z(y), .25, .40)
    xsh, zsh = xin(L['Shoulder'].x(y), .004), zin(L['Shoulder'].z(y), .45, .08)
    xbl, zbl = xin(L['Belt'].x(y), .030), zin(L['Belt'].z(y), .70, .015)
    rr = L['RoofRail']
    inside = (y > rr.y0) & (y < rr.y1)
    xrr = np.where(inside, xin(rr.x(y), .05), xbl)
    zrr = np.where(inside, np.maximum(rr.z(y), zbl), zbl)
    h = np.maximum(zrr - zbl, 0.)
    g = sstep2(0., P['gh_grow'], h)
    ghr = P.get('gh_rear')
    if ghr:
        # gh_rear [grow, power]: behind the roof's middle the greenhouse fades over h ** power (h falls fast behind
        # the side glass as the roof drops to the deck, then slowly: faded over h itself, the roof fillet ended in
        # 25 cm at the C pillar's top, a saddle that showed as a highlight loop at the backlight's upper corner)
        gr = sstep2(0., ghr[0] ** ghr[1], h ** ghr[1])
        g = np.where(y > .5 * (rr.y0 + rr.y1), gr, g)
    ghf = P.get('gh_front')
    if ghf:
        # gh_front [y0, y1]: ahead of the roof's middle the greenhouse is also grown in along y, fully by y1 (at the
        # A-pillar root). Grown over h alone it was still growing half-way up the windshield, its pillar points
        # sliding 25 cm out from the hood crown's: a highlight loop in the glass's lower corners
        g = np.where(y <= .5 * (rr.y0 + rr.y1), np.maximum(g, sstep2(ghf[0], ghf[1], y)), g)

    def V(x, z):
        return np.stack([np.broadcast_to(x, y.shape), np.broadcast_to(z, y.shape)], 1)

    pts = []
    pts.append(V(0., zb))
    pts.append(V(.42 * xs, zb))
    pts.append(V(xs - P['floor_in'], zb + .80 * (zs - zb)))
    pts.append(V(xs - P['rocker_r'], zs))
    pts.append(V(xs + .002, zs + .012 * hsat(H, .3)))
    # sill_out: how far the sill face's top stands outside the rocker crown. Further out, the lower door stands nearer
    # vertical down to it and the rocker turns under in a tighter band below
    pts.append(V(xs + yval(P['sill_out'], y), zs + P['sill_face'] * hsat(H, .4)))
    pts.append(V(w - P['tuck'], zs + .62 * (zw - zs)))
    pts.append(V(w, zw))
    sf = P.get('sill_fade')
    if sf:
        # sill_fade (front none, front full, rear full, rear none): the rocker edge is a feature of the sides between
        # the wheels. Ahead of and behind them its five points relax onto one smooth turn from the floor up to the
        # widest point (a quadratic through the sill-face corner, evenly spaced), so the edge does not climb the
        # bumper corners to the seams as a diagonal crease (rings and a bullseye on the lower corners in the zebra).
        k = (sstep2(sf[0], sf[1], y) * (1 - sstep2(sf[2], sf[3], y)))[:, None]
        A, B = pts[1], pts[7]
        sc = P.get('sill_corner')
        if sc:
            # sill_corner [dx, dz]: the relaxed lower end turns under at a defined corner dx inside the widest point
            # and dz over the floor (scaled in with the section height), the side above it a near-plane face up to
            # the widest point and the floor below it level (one quadratic from floor to widest point read as a soft
            # soap-bar cheek, its underside a dark blob)
            hs = hsat(H, .5)[:, None]
            Kc = V(w - sc[0], zb + sc[1] * hsat(H, .5))
            relaxed = [Kc + (A - Kc) * .40, Kc + (A - Kc) * .10, Kc + (B - Kc) * .12, Kc + (B - Kc) * .42,
                       Kc + (B - Kc) * .72]
            for i in range(5):
                s_ = (i + 1) / 6.
                arc = (1 - s_) ** 2 * A + 2 * s_ * (1 - s_) * V(xs + .008, zb) + s_ * s_ * B
                tgt = arc + (relaxed[i] - arc) * hs
                pts[2 + i] = tgt + (pts[2 + i] - tgt) * k
        else:
            Q = V(xs + .008, zb)
            for i in range(5):
                s_ = (i + 1) / 6.
                arc = (1 - s_) ** 2 * A + 2 * s_ * (1 - s_) * Q + s_ * s_ * B
                pts[2 + i] = arc + (pts[2 + i] - arc) * k
    # door_crown: the body side between the widest point and the shoulder bows outward (a flat slab reads boxy)
    pts.append(V(w - .002 + P['door_crown'] * hsat(H, .5), zw + .45 * (zsh - zw)))
    # the shoulder: three points up the side to the Shoulder line and one above it (shoulder_ctrl: their [dx, dz] from
    # the line; dz grows in with the section). The default is a small shelf rolled over the line.
    sc = P.get('shoulder_ctrl') or [[.004, -P['shoulder_drop']], [.0012, -.008], [-P['shoulder_r'], .003],
                                    [-.016, .010]]
    crease = [V(xsh + dx, zsh + dz * hsat(H, .5)) for dx, dz in sc[:3]]
    sht = V(xsh + sc[3][0], zsh + sc[3][1] * hsat(H, .5))
    crease.append(sht)
    bl = V(xbl, zbl)
    mid = .5 * (sht + bl)
    d = bl - sht
    nrm = np.stack([d[:, 1], -d[:, 0]], 1) / np.maximum(np.linalg.norm(d, axis=1), 1e-9)[:, None]
    crease.append(mid + nrm * P['upper_bulge'] * hsat(H, .5)[:, None])
    cf = P.get('crease_fade')
    if cf:
        # crease_fade (front none, front full, rear full, rear none): the shoulder crease ends where the lamps take
        # it over. Past them its five points relax onto one smooth arc from the door-crown point through the
        # shoulder to the belt (a quadratic through the shoulder at its middle, evenly spaced), so the crease does
        # not run on round the corner and down the bumper to the seam.
        k = (sstep2(cf[0], cf[1], y) * (1 - sstep2(cf[2], cf[3], y)))[:, None]
        A, S = pts[-1], V(xsh, zsh)
        Bq = 2 * S - .5 * (A + bl)
        for i in range(5):
            s_ = (i + 1) / 6.
            arc = (1 - s_) ** 2 * A + 2 * s_ * (1 - s_) * Bq + s_ * s_ * bl
            crease[i] = arc + (crease[i] - arc) * k
    pts.extend(crease)
    pts.append(bl)
    rrp = V(xrr, zrr)
    # greenhouse side (tumblehome) and roof fillet, blended into a plain hood/deck crown where there is no cabin
    dg = rrp - bl
    ng = np.stack([dg[:, 1], -dg[:, 0]], 1) / np.maximum(np.linalg.norm(dg, axis=1), 1e-9)[:, None]
    # A-pillar fillet in front, roof fillet behind, blended over the middle of the roof (a step here is a crease)
    ln = rr.y1 - rr.y0
    fr = P['a_fillet'] + (P['roof_fillet'] - P['a_fillet']) * sstep2(rr.y0 + .25 * ln, rr.y0 + .65 * ln, y)
    gh = [bl + dg / 3 + ng * P['glass_bulge'] * g[:, None], bl + 2 * dg / 3 + ng * P['glass_bulge'] * g[:, None], rrp,
          V(xrr - fr, zrr + .9 * fr)]
    top = V(0., zt)

    # the hood and deck crown: from the edge (top_edge over the belt) to the centre line as (1 - s)^crown_p; both may
    # be tables over y (a hood crowned right out to its shut lines, a deck held flatter with a rolled edge)
    cp = yval(P['crown_p'], y)

    def crown(s, zedge):
        return V(xbl * (1 - s), zt - (zt - zedge) * (1 - s) ** cp)
    zedge = zbl + yval(P['top_edge'], y) * hsat(H, .5)
    flat = [crown(s, zedge) for s in (.07, .15, .24, .36)]
    for a, b in zip(gh, flat):
        pts.append(b + (a - b) * g[:, None])
    f4 = pts[-1]
    pts.append(V(.62 * f4[:, 0], zt - (zt - f4[:, 1]) * .35))
    pts.append(V(.25 * f4[:, 0], zt))
    pts.append(top)
    C = np.stack(pts, 1)
    assert C.shape[1] == N_CTRL, C.shape
    return C


def graded_u(nu, refine=4., width=.05):
    """Station parameters: nu stations' worth of even spacing along the body, refined `refine` times at both ends.
    Top and Bottom meet at the nose and tail, so the last sections shrink to a flat seam; fine end rows keep the
    faces next to that seam small."""
    s = np.linspace(0, 1, 4001)
    h = 1 - (1 - 1 / refine) * (np.exp(-(s / width) ** 2) + np.exp(-((1 - s) / width) ** 2))
    c = np.concatenate([[0.], np.cumsum((1 / h[1:] + 1 / h[:-1]) / 2 * np.diff(s))])
    n = int(round((nu - 1) * c[-1])) + 1
    return np.interp(np.linspace(0, c[-1], n), c, s)


def zip_seam(bm, verts, L, base, tol=5e-4):
    """Close an end row that collapsed onto a seam. Its two sides (bottom going out, top coming back) lie on the same
    line but carry different vertices: split each open edge at the other side's vertices, then weld, so the shell is
    closed there and no hem or crack can grow along it. The test runs in base (undeformed) coordinates, where the
    seam is straight; a bow deformation curves it in plan."""
    S = {v for v in verts if v.is_valid}
    B = {}
    for v in S:
        x, y, z = base(v)
        B[v] = Vector((x, y, z))
    for _ in range(4 * len(S) + 8):
        hit = None
        for e in [e for e in bm.edges if e.is_boundary and e.verts[0] in S and e.verts[1] in S]:
            a, b = e.verts
            ab = B[b] - B[a]
            l2 = ab.length_squared
            if l2 < 1e-14:
                continue
            for v in S:
                if v is a or v is b:
                    continue
                f = (B[v] - B[a]).dot(ab) / l2
                if 1e-3 < f < 1 - 1e-3 and (B[a] + ab * f - B[v]).length < tol:
                    hit = (e, a, f, v)
                    break
            if hit:
                break
        if not hit:
            break
        e, a, f, v = hit
        _, nv = bmesh.utils.edge_split(e, a, f)
        nv.co = v.co.copy()
        nv[L['u']] = a[L['u']]
        nv[L['t']] = v[L['t']]
        nv[L['sd']] = v[L['sd']]
        B[nv] = B[v].copy()
        S.add(nv)
    bmesh.ops.remove_doubles(bm, verts=[v for v in S if v.is_valid], dist=tol)


# ---------------------------------------------------------------- the surface
class Surface:
    def __init__(self, D: Design, params=None, nu=170, nt_per_span=3, deform=None):
        self.D = D
        self.P = dict(DEFAULT_PARAMS)
        self.P.update(params or {})
        self.deform_cfg = deform or {}
        top, bot = D['Top'], D['Bottom']
        self.y0 = max(top.y0, bot.y0)
        self.y1 = min(top.y1, bot.y1)
        W = D['Width']
        # sample the station measure at every line sample too: where a profile turns vertical (nose and tail faces)
        # its whole height passes within a fraction of a millimetre of y, and a plain y grid would put it in one row
        yy = np.unique(np.concatenate([np.linspace(self.y0, self.y1, 8000), top.y, bot.y, W.y]))
        yy = yy[(yy >= self.y0) & (yy <= self.y1)]
        sig = (top.arc(yy) - top.arc(self.y0)) + (bot.arc(yy) - bot.arc(self.y0))
        wpts = np.stack([W.x(yy), yy], 1)
        sig = sig + np.concatenate([[0.], np.cumsum(np.linalg.norm(np.diff(wpts, axis=0), axis=1))])
        self._yy = yy
        self._sig = sig / sig[-1]
        self.nu = nu
        spans = N_CTRL - 3
        self.nt = spans * nt_per_span
        self.us = graded_u(nu)
        self.ts = np.linspace(0, 1, self.nt + 1)
        self.knots = B.clamped_knots(N_CTRL)
        self._Csm = self._smoothed_sections(float(self.P.get('smooth_u', 0.)))

    def _smoothed_sections(self, sigma, n=6001):
        """The section control polygons on a dense even u grid, smoothed along u with a Gaussian of `sigma` metres
        (along the body on average: u follows the station arc, which runs faster over the end faces). Every switch and kink in the section rule (a key line ending, a clamp letting go,
        the greenhouse starting) then turns into a ramp a few sigma long instead of a ring in the zebra."""
        if sigma <= 0:
            return None
        ut = np.linspace(0, 1, n)
        Ct = section_ctrl(self.D, self.y_of_u(ut), self.P).reshape(n, -1)
        su = sigma / max(self.y1 - self.y0, 1e-9) * (n - 1)     # in table steps
        k = int(np.ceil(4 * su))
        ker = np.exp(-.5 * (np.arange(-k, k + 1) / su) ** 2)
        ker /= ker.sum()
        pad = np.concatenate([np.repeat(Ct[:1], k, 0), Ct, np.repeat(Ct[-1:], k, 0)])
        out = np.stack([np.convolve(pad[:, j], ker, mode='valid') for j in range(Ct.shape[1])], 1)
        return out.reshape(n, N_CTRL, 2)

    def _ctrl(self, u, y):
        C = section_ctrl(self.D, y, self.P)
        if self._Csm is None:
            return C
        # Catmull-Rom on the even table (C1, so the finite-difference normals stay smooth)
        T = self._Csm
        n = len(T) - 1
        f = np.clip(u, 0, 1) * n
        i = np.clip(np.floor(f).astype(int), 0, n - 1)
        s = (f - i)[:, None, None]
        p0, p1, p2, p3 = T[np.maximum(i - 1, 0)], T[i], T[i + 1], T[np.minimum(i + 2, n)]
        S = p1 + .5 * s * ((p2 - p0) + s * ((2 * p0 - 5 * p1 + 4 * p2 - p3) + s * (3 * (p1 - p2) + p3 - p0)))
        # exact again where the section closes onto the nose and tail seams (the end faces and the zip rely on it)
        L = self.D.lines
        H = np.maximum(L['Top'].z(y) - L['Bottom'].z(y), 0.)
        w = sstep2(0., self.P['smooth_h'], H)[:, None, None]
        return C + (S - C) * w

    # u <-> y
    def y_of_u(self, u):
        return np.interp(u, self._sig, self._yy)

    def base(self, u, t):
        """Base (pre-deformation) coordinates of the +x half at (u, t): arrays (n,) each."""
        u = np.asarray(u, float)
        t = np.asarray(t, float)
        y = self.y_of_u(u)
        C = self._ctrl(u, y)
        Nb = B.basis(t, self.knots, N_CTRL)
        xz = np.einsum('nk,nkd->nd', Nb, C)
        return xz[:, 0], y, xz[:, 1]

    def deform(self, x, y, z):
        cfg = self.deform_cfg
        X, Y, Z = x.copy(), y.copy(), z.copy()
        for key, sgn in (('bow_front', -1), ('bow_rear', 1)):
            b = cfg.get(key)
            if not b:
                continue
            # (amt, xb, y_full, y_none[, p]): the end face bows out by amt at the centre, falling off as
            # (1 - (x / xb)^2)^p. p = 2 (the default) is a bell: it turns concave past xb / sqrt(3), a valley between
            # the crowned middle and the rounded corner. p = 1 is a plain parabola, convex across the face; give it an
            # xb past the body side, or its slope ends in a crease at xb.
            amt, xb, y_full, y_none = b[:4]
            p = b[4] if len(b) > 4 else 2.
            fade = sstep(y_none, y_full, y)
            lat = np.clip(1 - (x / xb) ** 2, 0, 1)
            Y = Y + sgn * amt * lat ** p * fade
        for (y0, z0, y1, z1, depth, width, ramp) in cfg.get('swages', []):
            # a character line on the body side: below the line the surface steps in by `depth` through a crease
            # `width` wide, fading in and out over `ramp` at the ends
            a = np.clip((y - y0) / (y1 - y0), 0, 1)
            zl = z0 + (z1 - z0) * a
            below = sstep(-width, width, zl - z)
            fade = sstep(y0, y0 + ramp, y) * (1 - sstep(y1 - ramp, y1, y))
            X = X - depth * below * fade * sstep(.62, .80, x)
        for L in cfg.get('ledges', []):
            off = ledge_offset(L, x, y, z, self.D.plan)
            if L['axis'] == 'x':
                X = X + off
            elif L['axis'] == 'w':
                _, n = self.D.plan.at(self.D.plan.s_wrap(x, y))
                X, Y = X + off * n[:, 0], Y + off * n[:, 1]
            elif L['axis'] == 'z':
                Z = Z + off
            else:
                Y = Y + off * L.get('dir', 1.)
        for K in cfg.get('pockets', []):
            # a recess in an end face (a plate pocket, sunk `depth` along y) or in the body side (axis 'x', sunk
            # inward: a side intake's cove)
            k, fade = pocket_eval(K, x, y, z)
            dep = K['depth'] * (1 - sstep(-K['edge'], K['edge'], k)) * fade
            if K.get('axis', 'y') == 'x':
                X = X - dep
            else:
                Y = Y - K['face'] * dep
        for (y0, y1, z0, z1, x0, x1, amt) in cfg.get('tucks', []):
            # pull a lower corner in (an end corner that bulges reads like a balloon): full below z0 and between
            # y0 / y1 (y0 towards the end), fading out above z1, inboard of x0 and past y1
            X = X - amt * (1 - sstep(z0, z1, z)) * sstep(y1, y0, y) * sstep(x0, x1, x)
        for (yc, zc, r, amp, width) in cfg.get('flares', []):
            dd = np.hypot(y - yc, z - zc)
            band = np.exp(-((dd - r) / width) ** 2) * (dd > r * .6)
            side = sstep(.55, .80, x)
            up = 1 - sstep(cfg.get('flare_top', .86) - .10, cfg.get('flare_top', .86), z)
            # flare_from (z0, z1): the flare fades in over z0..z1, so it stands out over the top of the arch and not
            # at its fore and aft feet (at wheel-centre height a flare there is the widest point of the bumper
            # corners, and the ends read pear-shaped in front and rear view)
            lo = cfg.get('flare_from')
            if lo:
                up = up * sstep(lo[0], lo[1], z)
            X = X + amp * band * side * up
        return X, Y, Z

    def point(self, u, t, side=None):
        x, y, z = self.base(u, t)
        X, Y, Z = self.deform(x, y, z)
        if side is not None:
            X = X * side
        return np.stack([X, Y, Z], 1)

    def normal(self, u, t, side=None, eu=2e-4, et=2e-4):
        u = np.asarray(u, float)
        t = np.asarray(t, float)
        u0, u1 = np.clip(u - eu, 0, 1), np.clip(u + eu, 0, 1)
        t0, t1 = np.clip(t - et, 0, 1), np.clip(t + et, 0, 1)
        Su = self.point(u1, t) - self.point(u0, t)
        St = self.point(u, t1) - self.point(u, t0)
        n = np.cross(Su, St)
        # degenerate at the nose/tail tip rows: fall back to a wider u step
        bad = np.linalg.norm(n, axis=1) < 1e-12
        if bad.any():
            Su2 = self.point(np.clip(u[bad] + .004, 0, 1), t[bad]) - self.point(np.clip(u[bad] - .004, 0, 1), t[bad])
            n[bad] = np.cross(Su2, St[bad])
        n /= np.maximum(np.linalg.norm(n, axis=1), 1e-12)[:, None]
        # Su (nose -> tail, +y) x St (bottom -> side -> top) is outward everywhere on the +x half
        if side is not None:
            n[:, 0] *= side
        return n

    # -------------------------------------------------------------- mesh
    def build(self, name='BodyShell'):
        us, ts = self.us, self.ts
        nt = self.nt
        UU, TT = np.meshgrid(us, ts, indexing='ij')
        P = self.point(UU.ravel(), TT.ravel()).reshape(len(us), len(ts), 3)
        bm = bmesh.new()
        L = {
            'u': bm.verts.layers.float.new('u'),
            't': bm.verts.layers.float.new('t'),
            'sd': bm.verts.layers.int.new('sd'),
            'f': bm.verts.layers.float.new('f'),
        }
        PL = bm.faces.layers.int.new('part')
        DL = bm.faces.layers.float.new('fd')
        grid = []
        for i in range(len(us)):
            ring = []
            for j in range(2 * nt):
                if j <= nt:
                    jj, sd = j, 1
                else:
                    jj, sd = 2 * nt - j, -1
                p = P[i, jj]
                v = bm.verts.new((sd * p[0], p[1], p[2]))
                v[L['u']] = us[i]
                v[L['t']] = ts[jj]
                v[L['sd']] = sd if 0 < jj < nt else 1
                ring.append(v)
            grid.append(ring)
        for i in range(len(us) - 1):
            for j in range(2 * nt):
                j2 = (j + 1) % (2 * nt)
                f = bm.faces.new((grid[i][j], grid[i][j2], grid[i + 1][j2], grid[i + 1][j]))
                f.smooth = True
                f[PL] = 0
        bmesh.ops.remove_doubles(bm, verts=grid[0] + grid[-1], dist=1e-6)
        def base(v):
            x, y, z = self.base(np.array([v[L['u']]]), np.array([v[L['t']]]))
            return x[0] * v[L['sd']], y[0], z[0]
        zip_seam(bm, grid[0], L, base)
        zip_seam(bm, grid[-1], L, base)
        bmesh.ops.dissolve_degenerate(bm, dist=1e-7, edges=bm.edges[:])
        bm.normal_update()
        top = max(bm.faces, key=lambda f: f.calc_center_median().z)
        if top.normal.z < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
        return Shell(self, bm, L, PL, DL)


def guard_normals(N, G, max_angle_cos=.5):
    """Exact surface normals N checked against mesh normals G (both (n, 3), unit). On the nose and tail cap rows the
    parametric tangents can fold back and give a normal flipped against the faces (black spots in renders): flip
    those, then fall back to G where the two still differ by more than acos(max_angle_cos)."""
    N = N.copy()
    N[np.einsum('ij,ij->i', N, G) < 0] *= -1
    far = np.einsum('ij,ij->i', N, G) < max_angle_cos
    N[far] = G[far]
    return N


class VAttrs(dict):
    """Vertex attribute arrays; the wrap-view coordinate 's' is computed on first use."""

    def __init__(self, surf, *a, **k):
        super().__init__(*a, **k)
        self._surf = surf

    def __missing__(self, key):
        if key == 's':
            v = self._surf.D.plan.s_wrap(self["x"], self["y"])
            self['s'] = v
            return v
        raise KeyError(key)


class Shell:
    """The meshed surface plus its part layer; cut with iso-contour fields."""

    def __init__(self, surf, bm, L, PL, DL):
        self.surf, self.bm, self.L, self.PL, self.DL = surf, bm, L, PL, DL

    # vertex attribute arrays
    def attrs(self, verts=None, normals=True):
        verts = list(self.bm.verts) if verts is None else verts
        L = self.L
        u = np.array([v[L['u']] for v in verts])
        t = np.array([v[L['t']] for v in verts])
        sd = np.array([v[L['sd']] for v in verts], float)
        X = np.array([v.co[:] for v in verts])
        bx, by, bz = self.surf.base(u, t)
        V = VAttrs(self.surf, u=u, t=t, sd=sd, x=bx * sd, y=by, z=bz, X=X[:, 0], Y=X[:, 1], Z=X[:, 2])
        if normals:
            n = self.surf.normal(u, t, sd)
            V.update(nx=n[:, 0], ny=n[:, 1], nz=n[:, 2], anx=np.abs(n[:, 0]))
        return verts, V

    def reproject(self, verts):
        if not verts:
            return
        L = self.L
        u = np.array([v[L['u']] for v in verts])
        t = np.array([v[L['t']] for v in verts])
        sd = np.array([v[L['sd']] for v in verts], float)
        P = self.surf.point(u, t, sd)
        for v, p in zip(verts, P):
            v.co = Vector(p)

    def _iso(self, level, allowed):
        bm, L, PL = self.bm, self.L, self.PL
        FL = L['f']
        eps = 1e-7
        for v in bm.verts:
            if abs(v[FL] - level) < eps:
                v[FL] = level + 2 * eps
        hits = []
        for e in bm.edges:
            a, b = e.verts
            if (a[FL] - level) * (b[FL] - level) < 0 and any(f[PL] in allowed for f in e.link_faces):
                hits.append(e)
        newv = []
        for e in hits:
            a, b = e.verts
            lam = (level - a[FL]) / (b[FL] - a[FL])
            ua, ub, ta, tb = a[L['u']], b[L['u']], a[L['t']], b[L['t']]
            sa, sb = a[L['sd']], b[L['sd']]
            _, nv = bmesh.utils.edge_split(e, a, lam)
            nv[FL] = level
            nv[L['u']] = ua + (ub - ua) * lam
            if sa == sb:
                nv[L['t']] = ta + (tb - ta) * lam
                nv[L['sd']] = sa
            else:                                   # edge crosses the centre line (bottom or top seam)
                if ta + tb < 1:
                    tau = sa * ta + (sb * tb - sa * ta) * lam
                    nv[L['t']] = abs(tau)
                else:
                    tau = sa * (1 - ta) + (sb * (1 - tb) - sa * (1 - ta)) * lam
                    nv[L['t']] = 1 - abs(tau)
                nv[L['sd']] = 1 if tau >= 0 else -1
            newv.append(nv)
        nset = set(newv)
        faces = {f for v in newv for f in v.link_faces if f[PL] in allowed}
        for f in faces:
            vs = [l.vert for l in f.loops if l.vert in nset]
            if len(vs) == 2:
                try:
                    bmesh.utils.face_split(f, vs[0], vs[1])
                except Exception:
                    pass
            elif len(vs) == 4:
                try:
                    nf, _ = bmesh.utils.face_split(f, vs[0], vs[1])
                    tgt = nf if (vs[2] in nf.verts and vs[3] in nf.verts) else f
                    bmesh.utils.face_split(tgt, vs[2], vs[3])
                except Exception:
                    pass
        self.reproject(newv)

    def field(self, fn, levels, rules, allowed=(0,)):
        """fn(V) -> value per vertex; cut along each level, then reassign faces of the allowed parts by their mean
        value: rules = [(lo, hi, part)]; part None deletes the faces (a shut-line gap), 'keep' leaves them, a dict
        maps the face's current part to a new one (a lamp split by a lid), an int assigns it."""
        bm = self.bm
        allowed = set(allowed)
        verts = [v for v in bm.verts if any(f[self.PL] in allowed for f in v.link_faces)]
        if not verts:
            return
        verts, V = self.attrs(verts)
        val = fn(V)
        FL = self.L['f']
        big = 1e6
        for v in bm.verts:
            v[FL] = big
        for v, f in zip(verts, val):
            v[FL] = float(f)
        for lev in levels:
            self._iso(lev, allowed)
        dead = []
        for face in bm.faces:
            if face[self.PL] not in allowed:
                continue
            c = sum(v[FL] for v in face.verts) / len(face.verts)
            if c > big / 2:
                continue
            for lo, hi, part in rules:
                if lo <= c < hi:
                    if part is None:
                        dead.append(face)
                    elif part == 'keep':
                        pass
                    else:
                        if isinstance(part, dict):
                            part = part.get(face[self.PL], face[self.PL])
                        face[self.PL] = part
                        face[self.DL] = c
                    break
        if dead:
            bmesh.ops.delete(bm, geom=dead, context='FACES')
            loose = [v for v in bm.verts if not v.link_faces]
            if loose:
                bmesh.ops.delete(bm, geom=loose, context='VERTS')

    def faces(self, parts):
        parts = set(parts)
        return [f for f in self.bm.faces if f[self.PL] in parts]

    def to_object(self, name, parts=None, mat=None, parent=None, exact_normals=True, side=None, inset=0.,
                  flange=None, flange_mat=None, flange_own=1, inset_dir=None, flange_parts=None):
        """A mesh object of the faces in `parts` (all when None), with exact custom normals from the surface.
        side: +1 / -1 keeps only that half (left = +x). inset: move the skin along -normal (flush glass), or along the
        fixed direction inset_dir when given (a backing across the nose or tail seam, where the normals fold: it is
        set onto a smooth sheet that far behind the skin).
        flange: [(dist, outward), ...] extrusion stages turned in along -normal at every open edge (a rolled hem
        then the return flange that gives a shut line its depth); the first `flange_own` stages keep the panel's
        material (a painted return, as on a real pressed panel), later ones use flange_mat. flange_parts: {part:
        stages}, other stages (as many) at the edges of that part's faces (a deeper return round one opening)."""
        import bpy
        bm = self.bm.copy()
        PL = bm.faces.layers.int.get('part')
        dead = []
        keep = None if parts is None else set(parts)
        for f in bm.faces:
            if keep is not None and f[PL] not in keep:
                dead.append(f)
            elif side is not None and f.calc_center_median().x * side < 0:
                dead.append(f)
        if dead:
            bmesh.ops.delete(bm, geom=dead, context='FACES')
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context='VERTS')
        mats = [mat] if not isinstance(mat, dict) else []
        if isinstance(mat, dict):
            for pid, m in mat.items():
                if m not in mats:
                    mats.append(m)
            for f in bm.faces:
                f.material_index = mats.index(mat.get(f[PL], mats[0]))
        else:
            for f in bm.faces:
                f.material_index = 0
        fl_index = len(mats)
        Lu, Lt, Ls = (bm.verts.layers.float.get('u'), bm.verts.layers.float.get('t'), bm.verts.layers.int.get('sd'))
        verts = list(bm.verts)
        if not verts:
            bm.free()
            return None
        u = np.array([v[Lu] for v in verts])
        t = np.array([v[Lt] for v in verts])
        sd = np.array([v[Ls] for v in verts], float)
        N = self.surf.normal(u, t, sd)
        # Guard the exact normals with the mesh: on the nose and tail cap rows the parametric tangents can fold
        # back, giving a normal flipped against the face (black spots in renders). Flip those, and fall back to
        # the mesh vertex normal where the two still disagree by more than 60 degrees.
        bm.normal_update()
        N = guard_normals(N, np.array([v.normal[:] for v in verts]))
        nrm = {v: Vector(n) for v, n in zip(verts, N)}
        if inset and inset_dir is not None:
            # straight back onto a smooth sheet: the depth along inset_dir is refitted as c0 + c1 x^2 + c2 z + c3 z^2
            # (the plan bow and the face rake), so the fold where the nose seam crosses the opening does not show
            # as a ridge; the sheet stays behind every skin point, by at most `inset` more
            dn = Vector(inset_dir).normalized()
            co = np.array([v.co[:] for v in verts])
            dep = co @ np.array(dn[:])
            A = np.stack([np.ones(len(co)), co[:, 0] ** 2, co[:, 2], co[:, 2] ** 2], 1)
            fit = A @ np.linalg.lstsq(A, dep, rcond=None)[0]
            new = fit + inset + min(max(float((dep - fit).max()), 0.), inset)
            for v, a, b in zip(verts, dep, new):
                v.co += dn * float(b - a)
        elif inset:
            for v in verts:
                v.co -= nrm[v] * inset
        skin = set(bm.faces)
        if flange:
            # every open edge of the cut panel, except the nose and tail end rows (u = 0 / 1): there the section
            # collapses to a flat seam whose two sides are open but coincident, and must not grow a hem
            end = {v for v in bm.verts if v[Lu] <= 1e-6 or v[Lu] >= 1 - 1e-6}
            edges = [e for e in bm.edges if e.is_boundary and not (e.verts[0] in end and e.verts[1] in end)]
            outdir = {}
            for e in edges:
                f = e.link_faces[0]
                mid = (e.verts[0].co + e.verts[1].co) / 2
                inward = f.calc_center_median() - mid
                for v in e.verts:
                    outdir[v] = outdir.get(v, Vector()) - inward
            for v, od in outdir.items():
                n = nrm[v]
                od = od - n * od.dot(n)
                outdir[v] = od.normalized() if od.length > 1e-12 else Vector()
            front = {v: v for v in outdir}            # current boundary vertex -> original skin vertex
            stages = {}
            for v in (outdir if flange_parts else ()):
                alt = [flange_parts[f[PL]] for f in v.link_faces if f[PL] in flange_parts]
                if alt:
                    stages[v] = alt[0]
                    assert len(alt[0]) == len(flange)
            cur = edges
            for k in range(len(flange)):
                res = bmesh.ops.extrude_edge_only(bm, edges=cur)
                newv = [g for g in res['geom'] if isinstance(g, bmesh.types.BMVert)]
                newf = [g for g in res['geom'] if isinstance(g, bmesh.types.BMFace)]
                nxt = {}
                for g in newv:
                    for e in g.link_edges:
                        ov = e.other_vert(g)
                        if ov in front:
                            base = front[ov]
                            st = stages.get(base, flange)
                            dist, outward = st[k]
                            total = sum(d for d, _ in st[:k + 1])
                            g.co = base.co - nrm[base] * total + outdir[base] * (dist * outward)
                            nxt[g] = base
                            break
                for f in newf:
                    f.smooth = k < flange_own
                    if k >= flange_own and flange_mat is not None:
                        f.material_index = fl_index
                    else:                                  # the hem takes the panel's own material
                        nb = [lf for e in f.edges for lf in e.link_faces if lf in skin]
                        f.material_index = nb[0].material_index if nb else 0
                front = nxt
                cur = [e for e in bm.edges if e.is_boundary and all(v in front for v in e.verts)]
        me = bpy.data.meshes.new(name)
        bm.to_mesh(me)
        skin_idx = np.array([f in skin for f in bm.faces])
        bm.free()
        if exact_normals:
            n = len(me.vertices)
            uu = np.zeros(n)
            tt = np.zeros(n)
            ss = np.ones(n, dtype=np.int32)
            me.attributes['u'].data.foreach_get('value', uu)
            me.attributes['t'].data.foreach_get('value', tt)
            me.attributes['sd'].data.foreach_get('value', ss)
            vn = self.surf.normal(uu, tt, ss.astype(float))
            loop_v = np.empty(len(me.loops), dtype=np.int64)
            me.loops.foreach_get('vertex_index', loop_v)
            loop_f = np.repeat(np.arange(len(me.polygons)), [p.loop_total for p in me.polygons])
            # the same guard as above, against the skin faces only (a flange would tilt the vertex normal)
            pn = np.empty(len(me.polygons) * 3)
            me.polygons.foreach_get('normal', pn)
            sk = skin_idx[loop_f]
            G = np.zeros((n, 3))
            np.add.at(G, loop_v[sk], pn.reshape(-1, 3)[loop_f[sk]])
            gl = np.linalg.norm(G, axis=1)
            has = gl > 1e-9
            G[has] /= gl[has][:, None]
            vn[has] = guard_normals(vn[has], G[has])
            if inset and inset_dir is not None:
                # a backing set straight back shades as one flat sheet: across a seam the surface normals fold
                vn[:] = -np.asarray(inset_dir, float) / np.linalg.norm(inset_dir)
            ln = vn[loop_v]
            ln[~skin_idx[loop_f]] = 0.
            me.normals_split_custom_set([tuple(v) for v in ln])
        for a in ('f', 'fd', 'part'):
            if a in me.attributes:
                me.attributes.remove(me.attributes[a])
        o = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(o)
        if parent is not None:
            o.parent = parent
        for m in mats:
            if m is not None:
                me.materials.append(m)
        if flange_mat is not None and flange:
            me.materials.append(flange_mat)
        return o
