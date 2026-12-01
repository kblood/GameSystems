"""Build the original Mote hatch: a 3-door front-wheel-drive city hatchback (schema 2).

Run from the repository root (headless, deterministic, no external assets):
  C:\\Tools\\Blender\\blender.exe -b --factory-startup --python scripts/car_mote_hatch.py -- [--no-render] [--no-bake]
      [--lods 0,1,2] [--renders closed,rear,side,open,interior,boot] [--samples 48] [--render-dir DIR]
Outputs: src/vehicles/mote_hatch.blend (LOD0, editable parts before merging),
export/vehicles/mote_hatch{,_lod1,_lod2}.glb, mote_hatch.vehicle.json, mote_hatch.seats.json and
Cycles QA renders tests/out/vehicle/mote_hatch_*.png (gitignored).

Conventions as scripts/car_aster.py: metres, Blender +Z up / -Y forward / left side = -X;
glTF +Y up / +Z forward. Root origin on the ground at the centre of wheelbase and track.

Modelling approach: the body is ONE analytic surface (lofted cross-sections with exact
feature-line creases), sampled into a quad grid. Panels, glazing, lamps, grilles and gaps are cut
out of that surface along iso-contours of 2D signed-distance fields (4 mm shut lines), so every
panel follows the same smooth surface and shading matches across gaps. Each cut piece then gets
a rolled 45-degree edge, a return flange and (for opening panels) an inner skin.
"""
import bpy
import bmesh
import math
import json
import os
import sys
import struct
import time
import numpy as np
from mathutils import Vector, Matrix

T0 = time.time()
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, 'src', 'vehicles')
EXPORT = os.path.join(ROOT, 'export', 'vehicles')
ARGV = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []


def opt(name, default=None):
    if name in ARGV:
        i = ARGV.index(name)
        return ARGV[i + 1] if i + 1 < len(ARGV) and not ARGV[i + 1].startswith('--') else True
    return default


RENDERS = opt('--render-dir', os.path.join(ROOT, 'tests', 'out', 'vehicle'))
LODS = [int(x) for x in str(opt('--lods', '0,1,2')).split(',')]
VIEWS = str(opt('--renders', 'closed,open,trunk,interior,rear,side,bay')).split(',')
SAMPLES = int(opt('--samples', 48))
DO_RENDER = not opt('--no-render', False)
DO_BAKE = not opt('--no-bake', False)
for directory in (SOURCE, EXPORT, RENDERS):
    os.makedirs(directory, exist_ok=True)
ASSET = 'mote_hatch'
RNG = np.random.default_rng(20261201)


def log(*a):
    print('[mote %6.1fs]' % (time.time() - T0), *a, flush=True)


# ----------------------------------------------------------------------------------------------
# Key dimensions (Blender coordinates). Wheelbase 2.55, track 1.51, 205/45 R17 tyres.
# ----------------------------------------------------------------------------------------------
WB = 2.55
YF, YR = -WB / 2, WB / 2            # front / rear axle (front is -Y)
R_TIRE = 0.315
R_RIM = 0.2159
TIRE_W = 0.205
TRACK = 1.51
XW = TRACK / 2
Y_FRONT, Y_REAR = -2.075, 1.975     # 4.05 m overall
Z_CENTRE = R_TIRE                   # wheel centre height (static laden)
R_ARCH = 0.378
BELT_GAP = 0.004                    # panel shut-line width (4 mm)

# Quality tiers: geometry is regenerated per LOD from the same analytic definitions.
QUALITY = {
    0: dict(ny=124, seg=[4, 5, 7, 8, 5, 3, 10, 7, 8], tire=(72, 1), wheel=48, rb=(16, 8), tube=10,
            interior=2, engine=2, tex=2048, ao=2048),
    1: dict(ny=52, seg=[2, 2, 3, 4, 2, 2, 4, 3, 4], tire=(28, 0), wheel=18, rb=(8, 6), tube=6,
            interior=1, engine=0, tex=1024, ao=1024),
    2: dict(ny=24, seg=[1, 1, 2, 2, 1, 1, 2, 1, 2], tire=(14, -1), wheel=10, rb=(8, 4), tube=4,
            interior=0, engine=0, tex=512, ao=512),
}
Q = QUALITY[0]
LOD = 0


# ----------------------------------------------------------------------------------------------
# Small math helpers
# ----------------------------------------------------------------------------------------------
def pchip(points):
    """Monotone cubic (Fritsch-Carlson) interpolant through sorted (x, y) points; vectorised."""
    xs = np.array([p[0] for p in points], float)
    ys = np.array([p[1] for p in points], float)
    h = np.diff(xs)
    d = np.diff(ys) / h
    m = np.zeros_like(ys)
    m[0], m[-1] = d[0], d[-1]
    for k in range(1, len(xs) - 1):
        if d[k - 1] * d[k] <= 0:
            m[k] = 0
        else:
            w1, w2 = 2 * h[k] + h[k - 1], h[k] + 2 * h[k - 1]
            m[k] = (w1 + w2) / (w1 / d[k - 1] + w2 / d[k])

    def f(x):
        x = np.asarray(x, float)
        xc = np.clip(x, xs[0], xs[-1])
        k = np.clip(np.searchsorted(xs, xc) - 1, 0, len(xs) - 2)
        t = (xc - xs[k]) / h[k]
        t2, t3 = t * t, t * t * t
        return ((2 * t3 - 3 * t2 + 1) * ys[k] + (t3 - 2 * t2 + t) * h[k] * m[k] +
                (-2 * t3 + 3 * t2) * ys[k + 1] + (t3 - t2) * h[k] * m[k + 1])
    return f


def smooth_max(a, b, r):
    """Intersection of two signed distances with a rounded corner of radius r."""
    ua, ub = np.maximum(a + r, 0), np.maximum(b + r, 0)
    return np.minimum(np.maximum(a, b), -r) + np.sqrt(ua * ua + ub * ub)


def rmax(r, *fs):
    out = fs[0]
    for f in fs[1:]:
        out = smooth_max(out, f, r)
    return out


def clamp01(x):
    return np.clip(x, 0, 1)


# ----------------------------------------------------------------------------------------------
# Scene reset
# ----------------------------------------------------------------------------------------------
def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for c in list(bpy.data.collections):
        bpy.data.collections.remove(c)


# ----------------------------------------------------------------------------------------------
# Procedural tileable textures (numpy). All periodic, so they tile without seams.
# ----------------------------------------------------------------------------------------------
def periodic_noise(n, sigma, seed, m=None):
    m = m or n
    r = np.random.default_rng(seed)
    w = r.standard_normal((m, n))
    fy = np.fft.fftfreq(m)[:, None]
    fx = np.fft.fftfreq(n)[None, :]
    g = np.exp(-2 * (math.pi ** 2) * (sigma ** 2) * (fx * fx + fy * fy))
    out = np.real(np.fft.ifft2(np.fft.fft2(w) * g))
    out -= out.mean()
    return out / (out.std() + 1e-9)


def height_to_normal(h, strength):
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5 * strength
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5 * strength
    n = np.dstack([-gx, -gy, np.ones_like(h)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    return n * 0.5 + 0.5


def make_image(name, rgb, non_color=False):
    hgt, wid = rgb.shape[:2]
    img = bpy.data.images.new(name, wid, hgt, alpha=False)
    # Colour space first: changing it afterwards reloads the generated buffer and wipes the pixels.
    if non_color:
        img.colorspace_settings.name = 'Non-Color'
    rgba = np.ones((hgt, wid, 4), np.float32)
    rgba[:, :, :3] = np.clip(rgb, 0, 1)
    img.pixels.foreach_set(rgba.ravel())
    img.update()
    img.file_format = 'PNG'
    img.pack()
    return img


FONT = {
    '0': '01110 10001 10011 10101 11001 10001 01110', '1': '00100 01100 00100 00100 00100 00100 01110',
    '2': '01110 10001 00001 00010 00100 01000 11111', '3': '11110 00001 00001 01110 00001 00001 11110',
    '4': '00010 00110 01010 10010 11111 00010 00010', '5': '11111 10000 11110 00001 00001 10001 01110',
    '6': '00110 01000 10000 11110 10001 10001 01110', '7': '11111 00001 00010 00100 01000 01000 01000',
    '8': '01110 10001 10001 01110 10001 10001 01110', '9': '01110 10001 10001 01111 00001 00010 01100',
    '/': '00001 00010 00010 00100 01000 01000 10000', 'M': '10001 11011 10101 10101 10001 10001 10001',
    'O': '01110 10001 10001 10001 10001 10001 01110', 'T': '11111 00100 00100 00100 00100 00100 00100',
    'E': '11111 10000 10000 11110 10000 10000 11111', 'C': '01110 10001 10000 10000 10000 10001 01110',
    'I': '01110 00100 00100 00100 00100 00100 01110', 'Y': '10001 10001 01010 00100 00100 00100 00100',
    'G': '01110 10001 10000 10111 10001 10001 01111', 'R': '11110 10001 10001 11110 10100 10010 10001',
    'P': '11110 10001 10001 11110 10000 10000 10000', 'H': '10001 10001 10001 11111 10001 10001 10001',
    'S': '01111 10000 10000 01110 00001 00001 11110', 'U': '10001 10001 10001 10001 10001 10001 01110',
    'B': '11110 10001 10001 11110 10001 10001 11110', 'L': '10000 10000 10000 10000 10000 10000 11111',
    'N': '10001 11001 10101 10011 10001 10001 10001', 'A': '01110 10001 10001 11111 10001 10001 10001',
    'K': '10001 10010 10100 11000 10100 10010 10001', 'X': '10001 10001 01010 00100 01010 10001 10001',
    '-': '00000 00000 00000 11111 00000 00000 00000', ' ': '00000 00000 00000 00000 00000 00000 00000',
}


def stamp_text(canvas, text, x0, y0, cell_w, cell_h, value=1.0, flip_y=False):
    """Rasterise dot-matrix glyphs into canvas (rows = y). Returns end x."""
    x = x0
    for ch in text:
        rows = FONT.get(ch, FONT[' ']).split()
        for r, row in enumerate(rows):
            for c, bit in enumerate(row):
                if bit == '1':
                    yy = y0 + ((6 - r) if not flip_y else r) * cell_h
                    canvas[int(yy):int(yy + cell_h), int(x + c * cell_w):int(x + (c + 1) * cell_w)] = value
        x += 6 * cell_w
    return x


def blur(a, sigma):
    m, n = a.shape
    fy = np.fft.fftfreq(m)[:, None]
    fx = np.fft.fftfreq(n)[None, :]
    g = np.exp(-2 * (math.pi ** 2) * (sigma ** 2) * (fx * fx + fy * fy))
    return np.real(np.fft.ifft2(np.fft.fft2(a) * g))


def tex_set(res):
    """All procedural textures for one LOD (res = base size)."""
    t = {}
    s = max(256, res // 2)
    # Paint micro-flake: random tilted facets, very low amplitude (512 tile, ~0.4 mm flakes).
    fl = min(512, res)
    nx = blur(RNG.standard_normal((fl, fl)), .6) * .9
    ny = blur(RNG.standard_normal((fl, fl)), .6) * .9
    n = np.dstack([nx, ny, np.ones((fl, fl)) * 6])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    t['flake'] = make_image('T_Paint_Flake_N', n * .5 + .5, True)
    # Injection-moulded plastic grain (stipple), shared by exterior and interior plastics.
    h = np.tanh(periodic_noise(s, 2.2, 3) * 1.4) + .35 * periodic_noise(s, .8, 4)
    t['grain'] = make_image('T_Plastic_Grain_N', height_to_normal(h, .45), True)
    # Seat cloth: twill weave + vertical rib + heather colour.
    yy, xx = np.mgrid[0:s, 0:s]
    weave = np.sin((xx + yy) * 2 * math.pi / 6) * .5 + np.sin((xx - yy) * 2 * math.pi / 12) * .25
    rib = np.abs(np.sin(xx * 2 * math.pi / (s / 16))) ** .5
    hh = weave * .6 + rib * 1.4 + .3 * periodic_noise(s, 1.0, 5)
    t['cloth_n'] = make_image('T_Cloth_N', height_to_normal(hh, .7), True)
    heather = periodic_noise(s, .7, 6) * .5 + periodic_noise(s, 6, 7) * .5
    base = np.array([.052, .055, .064])
    col = base[None, None, :] * (1 + .35 * heather[:, :, None]) + .015 * (rib[:, :, None] - .5)
    t['cloth_c'] = make_image('T_Cloth_C', col)
    # Needle-punch carpet.
    hc = periodic_noise(min(512, s), .7, 8) + .5 * periodic_noise(min(512, s), 3, 9)
    t['carpet'] = make_image('T_Carpet_N', height_to_normal(hc, .40), True)
    return t


def tire_texture(res, prof):
    """Tyre normal map, u = half circumference (texture repeats twice), v = profile arc 0..1.
    prof gives v ranges: tread (v0,v1), outer sidewall text band, inner sidewall."""
    W, H = res, res // 2
    hgt = np.zeros((H, W))
    v = (np.arange(H) + .5) / H
    u = (np.arange(W) + .5) / W
    U, V = np.meshgrid(u, v)
    t0, t1 = prof['tread']
    tread = (V > t0) & (V < t1)
    tv = (V - t0) / (t1 - t0)           # 0..1 across tread
    pitch = 1 / 34                        # 68 pitches per revolution
    # Directional lateral grooves with V shape, plus sipes inside the blocks.
    phase = (U + .35 * np.abs(tv - .5)) / pitch
    lat = np.abs((phase % 1) - .5) < .07
    sipe = np.abs(((phase + .5) % 1) - .5) < .018
    circ = np.zeros_like(V, bool)
    for c in (.27, .5, .73):
        circ |= np.abs(tv - c) < .028
    hgt[tread] = 1.0
    hgt[tread & lat & (np.abs(tv - .5) > .04)] = .15
    hgt[tread & sipe & ~lat] = .55
    hgt[tread & circ] = 0.0
    # Shoulder blocks fade into the sidewall.
    sh = ((V > t0 - .04) & (V <= t0)) | ((V >= t1) & (V < t1 + .04))
    hgt[sh & ((U / pitch) % 1 < .55)] = .6
    # Sidewalls: fine concentric ribs near the bead and raised dot-matrix lettering (original text).
    for (a, b) in (prof['side_out'], prof['side_in']):
        band = (V > a) & (V < b)
        hgt[band] = .25 + .08 * np.sin((V[band] - a) * 2 * math.pi * 60)
    a, b = prof['side_out']
    canvas = np.zeros((H, W))
    # Texel aspect: u spans half the circumference (~0.95 m / W), v the profile arc (~0.30 m / H).
    ch = max(2, int(round(H * .022 / .30 / 7)))       # 22 mm tall main lettering
    cw = max(2, int(round(ch * (.30 / H) / (.95 / W) * .8)))
    stamp_text(canvas, 'MOTE CITYGRIP', int(W * .08), int(H * (a + (b - a) * .30)), cw, ch)
    stamp_text(canvas, '205/45 R17 88V', int(W * .58), int(H * (a + (b - a) * .30)), cw, ch)
    small = max(1, ch // 2)
    stamp_text(canvas, 'TUBELESS RADIAL', int(W * .38), int(H * (a + (b - a) * .62)), max(1, cw // 2), small)
    a2, b2 = prof['side_in']
    stamp_text(canvas, 'MOTE', int(W * .3), int(H * (a2 + (b2 - a2) * .45)), max(1, cw // 2), small)
    canvas = blur(canvas, 1.3)
    hgt = np.maximum(hgt, .25 + canvas * .7 * ((V > min(a, a2)) & (V < max(b, b2))))
    hgt = blur(hgt, .8)
    return make_image('T_Tire_N', height_to_normal(hgt * 6, 1.0), True)


def gauge_texture(res):
    """Dash atlas: upper half instrument cluster (speedometer, tachometer, fuel, temperature),
    lower half infotainment screen (map + tiles). No brand marks."""
    W, H = res, res
    img = np.zeros((H, W, 3)) + .012
    yy, xx = np.mgrid[0:H, 0:W]

    def dial(cx, cy, rad, n_major, n_minor, labels, start=225, sweep=270, red_from=None):
        d = np.hypot(xx - cx, yy - cy)
        ang = (np.degrees(np.arctan2(yy - cy, xx - cx)) + 360) % 360
        img[(d < rad)] = (.02, .022, .026)
        ring = np.abs(d - rad) < rad * .018
        img[ring] = (.32, .34, .36)
        for k in range(n_major * n_minor + 1):
            a = math.radians(start - sweep * k / (n_major * n_minor))
            major = k % n_minor == 0
            r0 = rad * (.80 if major else .87)
            for tt in np.linspace(r0, rad * .95, 24):
                px, py = int(cx + tt * math.cos(a)), int(cy + tt * math.sin(a))
                wdt = 3 if major else 1
                col = (.85, .87, .9)
                if red_from is not None and k >= red_from * n_minor:
                    col = (.8, .1, .06)
                img[py - wdt:py + wdt + 1, px - wdt:px + wdt + 1] = col
            if major and labels:
                lab = labels[k // n_minor]
                cell = max(2, int(rad * .028))
                lx = cx + rad * .62 * math.cos(a) - len(lab) * 3 * cell
                ly = cy + rad * .62 * math.sin(a) - 3.5 * cell
                tmp = np.zeros((H, W))
                stamp_text(tmp, lab, lx, ly, cell, cell)
                img[tmp > 0] = (.86, .88, .9)
        # Needle parked at rest plus centre hub.
        a = math.radians(start - 4)
        for tt in np.linspace(0, rad * .78, 80):
            px, py = int(cx + tt * math.cos(a)), int(cy + tt * math.sin(a))
            img[py - 2:py + 3, px - 2:px + 3] = (.95, .32, .05)
        img[np.hypot(xx - cx, yy - cy) < rad * .08] = (.08, .08, .09)
    r = H * .21
    dial(W * .27, H * .75, r, 9, 2, [str(v) for v in range(0, 181, 20)])
    dial(W * .73, H * .75, r, 7, 4, [str(v) for v in range(0, 8)], red_from=6)
    # Small fuel + temperature arcs between the dials.
    for cy, lab in ((H * .85, 'E'), (H * .65, 'C')):
        d = np.hypot(xx - W * .5, yy - cy)
        img[(np.abs(d - H * .045) < 2.5) & (yy < cy) & (yy >= H // 2)] = (.7, .72, .75)
    # Screen: dark map with roads and a route, status bar, three app tiles.
    lo = yy < H // 2
    img[lo] = (.012, .02, .03)
    rr = np.random.default_rng(7)
    for k in range(14):
        x0, y0 = rr.uniform(.3, 1) * W, rr.uniform(0, .5) * H
        ang = rr.uniform(0, math.pi)
        t = np.linspace(-W, W, 4 * W)
        px = (x0 + t * math.cos(ang)).astype(int)
        py = (y0 + t * math.sin(ang)).astype(int)
        ok = (px >= int(W * .3)) & (px < W) & (py >= 0) & (py < H // 2 - int(H * .05))
        w = 2 if k % 3 else 4
        for dx in range(-w // 2, w // 2 + 1):
            img[np.clip(py[ok] + dx, 0, H - 1), px[ok]] = (.10, .13, .16) if k % 3 else (.16, .19, .22)
    t = np.linspace(0, 1, 600)
    rx = (W * (.45 + .4 * t)).astype(int)
    ry = (H * (.08 + .3 * t + .05 * np.sin(t * 7))).astype(int)
    for dx in range(-3, 4):
        img[np.clip(ry + dx, 0, H // 2 - 1), rx] = (.05, .45, .85)
    img[(yy >= H // 2 - int(H * .05)) & lo] = (.03, .035, .045)
    for k in range(3):
        y0 = int(H * (.04 + .14 * k))
        img[y0:y0 + int(H * .11), int(W * .03):int(W * .26)] = (.05, .06, .075)
        img[y0 + int(H * .035):y0 + int(H * .075), int(W * .06):int(W * .1)] = (.75, .78, .8)
    tmp = np.zeros((H, W))
    stamp_text(tmp, '12-45', W * .82, H * .462, max(2, W // 300), max(2, W // 300))
    img[tmp > 0] = (.8, .82, .85)
    return make_image('T_Gauges_C', img)  # rows are bottom-up, as Blender stores pixels


# ----------------------------------------------------------------------------------------------
# Materials (glTF-friendly Principled BSDF graphs). UV0 'UVMap' is in metres; a Mapping node
# scales it per material (exported as KHR_texture_transform). UV1 'AO' is the baked atlas.
# ----------------------------------------------------------------------------------------------
M = {}
TEX = {}


def material(name, color, rough=.5, metal=0., coat=0., coat_rough=.03, transmission=0., ior=1.5,
             emission=None, normal=None, nstrength=1., base_tex=None, tile=.25, spec=.5):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    p = nt.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value = (*color, 1)
    p.inputs['Roughness'].default_value = rough
    p.inputs['Metallic'].default_value = metal
    p.inputs['IOR'].default_value = ior
    p.inputs['Specular IOR Level'].default_value = spec
    if transmission:
        p.inputs['Transmission Weight'].default_value = transmission
    if coat:
        p.inputs['Coat Weight'].default_value = coat
        p.inputs['Coat Roughness'].default_value = coat_rough
    if emission is not None:
        # Lamps ship OFF (strength 0); the GLB post-pass keeps the colour + KHR emissive strength 0.
        p.inputs['Emission Color'].default_value = (*emission, 1)
        p.inputs['Emission Strength'].default_value = 0.0
        m['lamp_emission'] = list(emission)
    if normal is not None or base_tex is not None:
        uvn = nt.nodes.new('ShaderNodeUVMap')
        uvn.uv_map = 'UVMap'
        mp = nt.nodes.new('ShaderNodeMapping')
        mp.inputs['Scale'].default_value = (1 / tile, 1 / tile, 1)
        nt.links.new(uvn.outputs[0], mp.inputs[0])
        if base_tex is not None:
            tb = nt.nodes.new('ShaderNodeTexImage')
            tb.image = base_tex
            nt.links.new(mp.outputs[0], tb.inputs[0])
            nt.links.new(tb.outputs[0], p.inputs['Base Color'])
        if normal is not None:
            tn = nt.nodes.new('ShaderNodeTexImage')
            tn.image = normal
            nm = nt.nodes.new('ShaderNodeNormalMap')
            nm.inputs['Strength'].default_value = nstrength
            nt.links.new(mp.outputs[0], tn.inputs[0])
            nt.links.new(tn.outputs[0], nm.inputs['Color'])
            nt.links.new(nm.outputs[0], p.inputs['Normal'])
    m.diffuse_color = (*color, 1)
    M[name] = m
    return m


# Tyre section (radius, axial; + = outboard), 205/45 R17 on a 7J rim. Shared by geometry and texture.
TIRE_PROFILE = [(.211, -.082), (.222, -.091), (.240, -.0995), (.262, -.1025), (.283, -.0995), (.298, -.091),
                (.3075, -.079), (.3125, -.060), (.3145, -.030), (.315, 0.), (.3145, .030), (.3125, .060),
                (.3075, .079), (.298, .091), (.283, .0995), (.262, .1025), (.240, .0995), (.222, .091),
                (.211, .082)]


def profile_v(profile):
    arc = [0.]
    for k in range(1, len(profile)):
        arc.append(arc[-1] + math.dist(profile[k], profile[k - 1]))
    return [a / arc[-1] for a in arc]


def tire_prof():
    v = profile_v(TIRE_PROFILE)
    return {'tread': (v[5] + .01, v[13] - .01), 'side_in': (v[1] + .01, v[4]), 'side_out': (v[14], v[17] - .01)}


# LOD material collapse: LOD0 name -> LOD1 / LOD2 name (budgets 24 / 12 / 4 materials).
MATMAP = {
    1: {'Plastic_Textured': 'Black_Trim', 'Trim_GlossBlack': 'Black_Trim', 'Rubber': 'Black_Trim',
        'Cavity_Black': 'Black_Trim', 'Tire': 'Black_Trim', 'Interior_Plastic': 'Interior',
        'Fabric_Seat': 'Interior', 'Carpet': 'Interior', 'Headliner': 'Interior', 'Gauge_Face': 'Interior',
        'Engine_Metal': 'Metal_Bare', 'Reservoir_White': 'Metal_Bare', 'Plate': 'Metal_Bare',
        'Wheel_Alloy': 'Metal_Bare'},
    2: {'Plastic_Textured': 'Black_Trim', 'Trim_GlossBlack': 'Black_Trim', 'Rubber': 'Black_Trim',
        'Cavity_Black': 'Black_Trim', 'Tire': 'Black_Trim', 'Interior_Plastic': 'Black_Trim',
        'Fabric_Seat': 'Black_Trim', 'Carpet': 'Black_Trim', 'Headliner': 'Black_Trim',
        'Gauge_Face': 'Black_Trim', 'Engine_Metal': 'Black_Trim', 'Reservoir_White': 'Black_Trim',
        'Metal_Bare': 'Black_Trim', 'Wheel_Alloy': 'Lamp_Atlas', 'Plate': 'Lamp_Atlas', 'Glass': 'Glass_Dark',
        'Lamp_Head': 'Lamp_Atlas', 'Lamp_Tail': 'Lamp_Atlas', 'Lamp_Brake': 'Lamp_Atlas',
        'Lamp_Reverse': 'Lamp_Atlas', 'Lamp_Indicator': 'Lamp_Atlas'},
}
# LOD2 lamp atlas (4x1 colour patches): u centre per lamp function.
ATLAS_U = {'Lamp_Head': .125, 'Lamp_Reverse': .125, 'Plate': .125, 'Lamp_Tail': .375, 'Lamp_Brake': .375,
           'Lamp_Indicator': .625, 'Wheel_Alloy': .875}
LAMP_COLOURS = {'Lamp_Head': (1., .93, .82), 'Lamp_Tail': (1., .04, .03), 'Lamp_Brake': (1., .03, .02),
                'Lamp_Reverse': (1., 1., .97), 'Lamp_Indicator': (1., .45, .03)}


def mat_name(name):
    return MATMAP.get(LOD, {}).get(name, name)


def tag_atlas(o, mats):
    first = mats if isinstance(mats, str) else mats[0]
    if first in ATLAS_U:
        o['atlas_u'] = ATLAS_U[first]


def build_materials():
    M.clear()
    TEX.clear()
    TEX.update(tex_set(Q['tex']))
    # Single tintable body colour: metallic base + clearcoat + micro-flake normal under the coat.
    material('Paint', (.13, .006, .009), rough=.32, metal=.65, coat=1., coat_rough=.02,
             normal=TEX['flake'], tile=.12, nstrength=.35)
    if LOD == 2:
        material('Black_Trim', (.018, .019, .021), rough=.55)
        material('Glass_Dark', (.012, .016, .02), rough=.06, metal=.0, coat=1., coat_rough=.02)
        atlas = np.zeros((8, 64, 3))
        atlas[:, :16] = (.85, .86, .88)
        atlas[:, 16:32] = (.45, .01, .012)
        atlas[:, 32:48] = (.65, .26, .02)
        atlas[:, 48:] = (.3, .3, .3)
        material('Lamp_Atlas', (1, 1, 1), rough=.15, base_tex=make_image('T_LampAtlas_C', atlas), tile=1.,
                 emission=(1., 1., 1.))
        material('__cargo_volume', (1, 0, 1), rough=1.)
        return
    material('Glass', (.80, .88, .86), rough=.01, transmission=1., ior=1.52)
    material('Metal_Bare', (.72, .73, .74), rough=.18, metal=1.)
    material('Lamp_Head', (.80, .81, .83), rough=.06, metal=1., emission=LAMP_COLOURS['Lamp_Head'])
    material('Lamp_Tail', (.50, .012, .016), rough=.12, coat=1., emission=LAMP_COLOURS['Lamp_Tail'])
    material('Lamp_Brake', (.56, .018, .02), rough=.10, coat=1., emission=LAMP_COLOURS['Lamp_Brake'])
    material('Lamp_Reverse', (.70, .71, .72), rough=.05, coat=.8, emission=LAMP_COLOURS['Lamp_Reverse'])
    material('Lamp_Indicator', (.62, .25, .02), rough=.08, coat=.8, emission=LAMP_COLOURS['Lamp_Indicator'])
    material('__cargo_volume', (1, 0, 1), rough=1.)
    if LOD == 1:
        material('Black_Trim', (.02, .021, .023), rough=.5, normal=TEX['grain'], tile=.06, nstrength=.5)
        material('Interior', (.035, .036, .04), rough=.75)
        return
    material('Plastic_Textured', (.020, .021, .023), rough=.6, normal=TEX['grain'], tile=.06, nstrength=.8)
    material('Trim_GlossBlack', (.006, .007, .008), rough=.08, coat=.7, coat_rough=.03)
    material('Rubber', (.012, .012, .013), rough=.75)
    material('Wheel_Alloy', (.56, .58, .60), rough=.28, metal=.85, coat=.5, coat_rough=.06)
    material('Interior_Plastic', (.038, .039, .043), rough=.68, normal=TEX['grain'], tile=.05, nstrength=.7)
    material('Fabric_Seat', (1, 1, 1), rough=.92, normal=TEX['cloth_n'], base_tex=TEX['cloth_c'], tile=.18,
             nstrength=.8, spec=.2)
    material('Carpet', (.032, .033, .036), rough=.97, normal=TEX['carpet'], tile=.12, nstrength=1., spec=.15)
    material('Headliner', (.20, .195, .185), rough=.9, normal=TEX['cloth_n'], tile=.35, nstrength=.25, spec=.2)
    material('Gauge_Face', (1, 1, 1), rough=.25, base_tex=gauge_texture(min(1024, Q['tex'])), tile=1.)
    material('Engine_Metal', (.38, .39, .40), rough=.45, metal=.8)
    material('Reservoir_White', (.66, .64, .57), rough=.42)
    material('Cavity_Black', (.005, .005, .006), rough=.85)
    material('Plate', (.82, .83, .82), rough=.35)
    material('Tire', (.018, .018, .019), rough=.80, spec=.35, normal=tire_texture(min(2048, Q['tex']), tire_prof()),
             tile=1., nstrength=1.)


# ----------------------------------------------------------------------------------------------
# Mesh helpers. Geometry is generated in world coordinates; finalize() re-bases per pivot.
# ----------------------------------------------------------------------------------------------
def link(o):
    bpy.context.scene.collection.objects.link(o)
    return o


def empty(name, loc=(0, 0, 0), parent=None):
    o = link(bpy.data.objects.new(name, None))
    o.empty_display_size = .08
    o.location = loc
    if parent is not None:
        set_parent(o, parent)
    return o


def set_parent(o, parent):
    bpy.context.view_layer.update()
    mw = o.matrix_world.copy()
    o.parent = parent
    o.matrix_world = mw
    return o


def mesh_obj(name, verts, faces, mats, parent=None, mat_idx=None, smooth=True, uvs=None, sharp=None):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], [tuple(f) for f in faces])
    for mname in ([mats] if isinstance(mats, str) else mats):
        me.materials.append(M[mat_name(mname)])
    if mat_idx is not None:
        me.polygons.foreach_set('material_index', list(mat_idx))
    me.polygons.foreach_set('use_smooth', [smooth] * len(me.polygons))
    if uvs is not None:
        uv = me.uv_layers.new(name='UVMap')
        uv.data.foreach_set('uv', [c for f_uv in uvs for xy in f_uv for c in xy])
    me.update()
    o = link(bpy.data.objects.new(name, me))
    tag_atlas(o, mats)
    if sharp:
        bm = bmesh.new()
        bm.from_mesh(me)
        for e in bm.edges:
            if sharp(e):
                e.smooth = False
        bm.to_mesh(me)
        bm.free()
    if parent is not None:
        set_parent(o, parent)
    return o


def bm_obj(name, bm, mats, parent=None):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for mname in ([mats] if isinstance(mats, str) else mats):
        me.materials.append(M[mat_name(mname)])
    o = link(bpy.data.objects.new(name, me))
    tag_atlas(o, mats)
    if parent is not None:
        set_parent(o, parent)
    return o


def rot_matrix(rot):
    return Matrix.Rotation(rot[2], 3, 'Z') @ Matrix.Rotation(rot[1], 3, 'Y') @ Matrix.Rotation(rot[0], 3, 'X')


def rbox(name, center, half, mat, parent=None, e=.25, rot=(0, 0, 0), seg=None, taper=None, bend=None):
    """Superellipsoid 'rounded box' (e: 1 = ellipsoid, 0.1 = sharp box). taper(z01)->(sx,sy) and
    bend(x,y,z)->dz shape seats and housings. Smooth shaded, cheap."""
    big = max(half)
    if LOD and big < (.016 if LOD == 1 else .03):
        return None                     # sub-centimetre hardware is dropped from traffic LODs
    nu, nv = seg or Q['rb']
    if seg is None and big < .02:
        nu, nv = min(nu, 8), min(nv, 4)
    elif seg is None and big < .06:
        nu, nv = min(nu, 12), min(nv, 6)
    nu = max(8, (nu // 4) * 4)

    def sp(w, ex):
        return math.copysign(abs(w) ** ex, w)
    verts, rings = [], []
    R = rot_matrix(rot)
    c = Vector(center)

    def place(x, y, z):
        if taper:
            sx, sy = taper((z / half[2] + 1) / 2)
            x, y = x * sx, y * sy
        if bend:
            z += bend(x, y, z)
        return c + R @ Vector((x, y, z))
    for k in range(1, nv):
        v = -math.pi / 2 + math.pi * k / nv
        ring = []
        for i in range(nu):
            u = -math.pi + 2 * math.pi * i / nu
            ring.append(len(verts))
            verts.append(place(half[0] * sp(math.cos(v), e) * sp(math.cos(u), e),
                               half[1] * sp(math.cos(v), e) * sp(math.sin(u), e), half[2] * sp(math.sin(v), e)))
        rings.append(ring)
    bot = len(verts)
    verts.append(place(0, 0, -half[2]))
    top = len(verts)
    verts.append(place(0, 0, half[2]))
    faces = []
    for k in range(len(rings) - 1):
        a, b = rings[k], rings[k + 1]
        for i in range(nu):
            j = (i + 1) % nu
            faces.append((a[i], a[j], b[j], b[i]))
    for i in range(nu):
        j = (i + 1) % nu
        faces.append((bot, rings[0][j], rings[0][i]))
        faces.append((top, rings[-1][i], rings[-1][j]))
    return mesh_obj(name, verts, faces, mat, parent)


def revolve(name, profile, center, mat, parent=None, seg=None, axis='X', a0=0., a1=2 * math.pi,
            closed=True, uv_rep=1., mat_idx_fn=None, mats=None, sharp_rows=(), keepseg=False):
    """Lathe: profile = [(radius, axial offset)], revolved about an axis through center.
    UV: u = angle (uv_rep repeats per turn), v = normalised profile arc length."""
    seg = seg or Q['wheel']
    if LOD and not keepseg:
        seg = max(6, min(seg, Q['wheel']))
    n = seg if closed else seg + 1
    c = Vector(center)
    prof = [(float(r), float(a)) for r, a in profile]
    arc = [0.]
    for k in range(1, len(prof)):
        arc.append(arc[-1] + math.hypot(prof[k][0] - prof[k - 1][0], prof[k][1] - prof[k - 1][1]))
    tot = arc[-1] or 1
    verts = []
    for i in range(n):
        t = a0 + (a1 - a0) * i / seg
        ct, st = math.cos(t), math.sin(t)
        for r, a in prof:
            if axis == 'X':
                verts.append(c + Vector((a, r * ct, r * st)))
            elif axis == 'Y':
                verts.append(c + Vector((r * ct, a, r * st)))
            else:
                verts.append(c + Vector((r * ct, r * st, a)))
    P = len(prof)
    faces, uvs, idx = [], [], []
    for i in range(seg):
        i2 = (i + 1) % n
        for k in range(P - 1):
            faces.append((i * P + k, i2 * P + k, i2 * P + k + 1, i * P + k + 1))
            u0, u1 = uv_rep * i / seg, uv_rep * (i + 1) / seg
            v0, v1 = arc[k] / tot, arc[k + 1] / tot
            uvs.append(((u0, v0), (u1, v0), (u1, v1), (u0, v1)))
            idx.append(mat_idx_fn(k) if mat_idx_fn else 0)
    if axis == 'Y':
        faces = [f[::-1] for f in faces]
        uvs = [u[::-1] for u in uvs]
    rows = set(sharp_rows)
    sharp = None
    if rows:
        ring_ids = {i * P + k for i in range(n) for k in rows}
        sharp = lambda e: e.verts[0].index in ring_ids and e.verts[1].index in ring_ids
    return mesh_obj(name, verts, faces, mats or mat, parent, mat_idx=idx, uvs=uvs, sharp=sharp)


def frames(pts):
    """Parallel-transport frames along a polyline."""
    P = [Vector(p) for p in pts]
    T = [(P[min(i + 1, len(P) - 1)] - P[max(i - 1, 0)]).normalized() for i in range(len(P))]
    ref = Vector((0, 0, 1)) if abs(T[0].z) < .9 else Vector((1, 0, 0))
    N = [T[0].cross(ref).normalized()]
    for i in range(1, len(P)):
        n = N[-1] - T[i] * N[-1].dot(T[i])
        N.append(n.normalized() if n.length > 1e-8 else N[-1])
    B = [T[i].cross(N[i]) for i in range(len(P))]
    return P, T, N, B


def tube(name, pts, radius, mat, parent=None, seg=None, closed=False, caps=True):
    seg = min(seg or Q['tube'], Q['tube'])
    if closed:
        pts = list(pts) + [pts[0]]
    P, T, N, B = frames(pts)
    verts, faces = [], []
    for i, p in enumerate(P):
        r = radius(i / max(1, len(P) - 1)) if callable(radius) else radius
        for k in range(seg):
            a = 2 * math.pi * k / seg
            verts.append(p + (N[i] * math.cos(a) + B[i] * math.sin(a)) * r)
    for i in range(len(P) - 1):
        for k in range(seg):
            k2 = (k + 1) % seg
            faces.append((i * seg + k, i * seg + k2, (i + 1) * seg + k2, (i + 1) * seg + k))
    if caps and not closed:
        faces.append(tuple(range(seg))[::-1])
        last = (len(P) - 1) * seg
        faces.append(tuple(range(last, last + seg)))
    return mesh_obj(name, verts, faces, mat, parent)


def ribbon(name, pts, width, thick, up, mat, parent=None):
    """Flat strap (seat belts, gaskets) following a polyline with a preferred 'up' side."""
    P = [Vector(p) for p in pts]
    verts, faces = [], []
    upv = Vector(up)
    for i, p in enumerate(P):
        t = (P[min(i + 1, len(P) - 1)] - P[max(i - 1, 0)]).normalized()
        side = t.cross(upv).normalized()
        nrm = side.cross(t).normalized()
        for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            verts.append(p + side * sx * width / 2 + nrm * sz * thick / 2)
    for i in range(len(P) - 1):
        for k in range(4):
            k2 = (k + 1) % 4
            faces.append((i * 4 + k, i * 4 + k2, (i + 1) * 4 + k2, (i + 1) * 4 + k))
    faces.append((3, 2, 1, 0))
    L = (len(P) - 1) * 4
    faces.append((L, L + 1, L + 2, L + 3))
    return mesh_obj(name, verts, faces, mat, parent, sharp=lambda e: True)


def loft(name, sections, mat, parent=None, closed=False, cap=False, smooth=True, sharp_cols=()):
    """Skin a list of equal-length point sections (rows) into a quad surface."""
    rows, cols = len(sections), len(sections[0])
    verts = [Vector(p) for s in sections for p in s]
    faces = []
    cc = cols if closed else cols - 1
    for i in range(rows - 1):
        for k in range(cc):
            k2 = (k + 1) % cols
            faces.append((i * cols + k, i * cols + k2, (i + 1) * cols + k2, (i + 1) * cols + k))
    if cap:
        faces.append(tuple(range(cols))[::-1])
        faces.append(tuple(range((rows - 1) * cols, rows * cols)))
    sc = set(sharp_cols)
    sharp = (lambda e: (e.verts[0].index % cols in sc and e.verts[1].index % cols in sc)) if sc else None
    return mesh_obj(name, verts, faces, mat, parent, smooth=smooth, sharp=sharp)


def box(name, center, size, mat, parent=None, rot=(0, 0, 0), r=.18):
    return rbox(name, center, [s / 2 for s in size], mat, parent, e=r, rot=rot,
                seg=(8, 6) if LOD > 0 else (12, 8))


# ----------------------------------------------------------------------------------------------
# Body surface definition (side profile, plan and section). All smooth monotone splines.
# ----------------------------------------------------------------------------------------------
ZTOP = pchip([(-2.075, .46), (-2.066, .56), (-2.045, .65), (-2.015, .715), (-1.97, .765), (-1.90, .80),
              (-1.75, .838), (-1.35, .895), (-1.0, .945), (-0.90, .962), (-0.62, 1.105), (-0.34, 1.255),
              (-0.12, 1.365), (0.05, 1.425), (0.35, 1.452), (0.80, 1.452), (1.20, 1.432), (1.42, 1.402),
              (1.50, 1.375), (1.59, 1.275), (1.69, 1.145), (1.785, 1.03), (1.835, .95), (1.872, .76),
              (1.92, .63), (1.955, .555), (1.968, .50), (1.975, .42)])
ZBOT = pchip([(-2.075, .46), (-2.066, .37), (-2.045, .31), (-1.99, .265), (-1.85, .232), (-1.62, .212),
              (-1.30, .19), (-0.85, .168), (0.85, .168), (1.30, .19), (1.62, .225), (1.84, .265),
              (1.935, .31), (1.962, .355), (1.975, .42)])
WID = pchip([(-2.075, .50), (-2.064, .60), (-2.04, .69), (-1.995, .77), (-1.93, .825), (-1.80, .858),
             (-1.55, .871), (-1.1, .875), (1.0, .875), (1.45, .869), (1.72, .855), (1.86, .832),
             (1.93, .795), (1.96, .74), (1.975, .64)])
BELT = pchip([(-2.075, .70), (-1.96, .775), (-1.7, .835), (-1.3, .885), (-0.90, .935), (-0.4, .96), (0.2, .985),
              (0.7, 1.015), (1.05, 1.055), (1.35, 1.095), (1.58, 1.105), (1.76, 1.075), (1.88, 1.02),
              (1.975, .95)])
YDR = lambda z: .42 - .11 * (np.asarray(z) - .30)          # door rear shut line (B-pillar rake)
YQ = lambda z: 1.36 - .90 * (np.asarray(z) - 1.05)         # quarter-glass rear edge (raked C-pillar)
WH_HOOD = pchip([(-2.1, .70), (-1.6, .745), (-0.9, .768)])
W_HATCH = pchip([(.6, .655), (.9, .64), (1.1, .615), (1.3, .585), (1.5, .55)])
K_CREASE = (5, 6)                                           # shoulder crease + window base: sharp


def section(y):
    """Half cross-section key points K0 (bottom centre) .. K9 (top centre) and tangents."""
    zt, zb, w, belt = float(ZTOP(y)), float(ZBOT(y)), float(WID(y)), float(BELT(y))
    zbelt = min(belt, zt - min(.012, .25 * (zt - zb)))
    H = max(zbelt - zb, 0.)
    h = max(zt - zbelt, 0.)
    g = min(1., max(0., (h - .03) / .3))
    K = [(0, zb), (w * .86, zb + .004 * H), (w - .022, zb + min(.07, .25 * H)), (w, zb + .42 * H),
         (w - .006, zb + .80 * H), (w - .028, zbelt)]
    x6 = K[5][0] - .012 - .03 * g
    K.append((x6, zbelt + .004 * min(1, h / .02) + .008 * g))
    h7 = .84 * h
    x7 = x6 - (.03 + .28 * h7) * g - .02 * (1 - g)
    K.append((x7, zbelt + h7))
    K.append((x7 * (.72 + .12 * g), zt - .004 - .016 * g))
    K.append((0, zt))
    K = [Vector(p) for p in K]
    T = [None] * 10
    T[0] = Vector((1, 0))
    T[3] = Vector((0, 1))
    T[9] = Vector((-1, 0))
    for k in (1, 2, 4, 7, 8):
        d = K[k + 1] - K[k - 1]
        T[k] = d.normalized() if d.length > 1e-9 else Vector((0, 1))
    return K, T


def sample_section(y, seg):
    K, T = section(y)
    pts = []
    for k in range(9):
        a, b = K[k], K[k + 1]
        L = (b - a).length / 3
        ta = T[k] if T[k] is not None else (b - a).normalized() if L > 1e-9 else Vector((0, 1))
        tb = T[k + 1] if T[k + 1] is not None else (b - a).normalized() if L > 1e-9 else Vector((0, 1))
        if k in (4, 5, 6):       # crease segments use one-sided tangents
            if k == 4:
                tb = (b - a).normalized() if L > 1e-9 else tb
            if k == 5:
                ta = tb = (b - a).normalized() if L > 1e-9 else Vector((0, 1))
            if k == 6:
                ta = (b - a).normalized() if L > 1e-9 else ta
        p1, p2 = a + ta * L, b - tb * L
        n = seg[k]
        for j in range(n):
            t = j / n
            mt = 1 - t
            pts.append(a * mt ** 3 + p1 * 3 * mt * mt * t + p2 * 3 * mt * t * t + b * t ** 3)
    pts.append(K[9])
    return pts


def flare(y, z):
    """Subtle wheel-arch eyebrow flare (outward offset) around both axles."""
    out = 0.
    for ya, amp, wid in ((YF, .014, .065), (YR, .022, .09)):
        d = math.hypot(y - ya, z - Z_CENTRE)
        out += amp * math.exp(-((d - .42) / wid) ** 2)
    return out * min(1, max(0, (.93 - z) / .12))


def feature(y, z):
    """Lower flank feature line: a 7 mm ledge rising from the front arch to the rear arch, fading
    upwards into the door surface so it reads as a crisp highlight line, not a step."""
    zl = .50 + .075 * (y + .9) / 2.0
    fade = min(1., max(0., (y + 1.50) / .35)) * min(1., max(0., (1.68 - y) / .35))
    step = min(1., max(0., (z - zl) / .022 + .5))
    return .0075 * fade * step * math.exp(-max(0., z - zl) / .14)


# Part ids for the cut surface
BODY, UNDER, HOOD, FBUMP, RBUMP, HATCH, COWL, SEAL, GLASS_WS = 0, 1, 2, 3, 4, 5, 6, 7, 8
DOOR = {'L': 10, 'R': 20}          # +1 glass, +2 seal, +3 sail, +4 B-pillar trim, +5 strip
QGLASS = {'L': 30, 'R': 31}
GRILLE, INTAKE, PLATE_F, PLATE_R, FB_LOW, RB_LOW = 40, 41, 42, 43, 44, 45
HATCH_GLASS, HATCH_SEAL = 46, 47
HEAD = {'L': 50, 'R': 51}
TAIL = {'L': 60, 'R': 70}          # +0 tail, +1 brake, +2 reverse, +3 indicator
FLAP = 80
DEL = -1


class Shell:
    def __init__(self):
        seg = Q['seg']
        ny = Q['ny']
        t = np.linspace(0, 1, ny)
        a = .55
        ys = Y_FRONT + (Y_REAR - Y_FRONT) * (t - a * np.sin(2 * np.pi * t) / (2 * np.pi))
        self.ys = ys
        nh = sum(seg)
        self.nh = nh
        kidx = np.cumsum([0] + seg)          # half-ring index of each K point
        self.kidx = kidx
        bm = bmesh.new()
        self.SL = bm.verts.layers.float.new('s')
        self.FL = bm.verts.layers.float.new('f')
        self.PL = bm.faces.layers.int.new('part')
        self.DL = bm.faces.layers.float.new('fd')
        grid = []
        skey = np.zeros((10, ny))
        for i, y in enumerate(ys):
            half = sample_section(y, seg)
            arc = [0.]
            for k in range(1, len(half)):
                arc.append(arc[-1] + (half[k] - half[k - 1]).length)
            tot = arc[-1]
            s_top = [tot - v for v in arc]
            for k in range(10):
                skey[k, i] = s_top[kidx[k]]
            ring = []
            for j in range(2 * nh):
                jh = j if j <= nh else 2 * nh - j
                sx = -1 if j <= nh else 1
                p = half[jh]
                x = p.x + (flare(y, p.y) + feature(y, p.y) if kidx[2] <= jh <= kidx[5] else 0)
                v = bm.verts.new((sx * x, y, p.y))
                v[self.SL] = s_top[jh]
                ring.append(v)
            grid.append(ring)
        self.skey = skey
        crease = {kidx[k] for k in K_CREASE} | {2 * nh - kidx[k] for k in K_CREASE}
        for i in range(ny - 1):
            for j in range(2 * nh):
                j2 = (j + 1) % (2 * nh)
                f = bm.faces.new((grid[i][j], grid[i][j2], grid[i + 1][j2], grid[i + 1][j]))
                f.smooth = True
                f[self.PL] = BODY
        bm.edges.ensure_lookup_table()
        for i in range(ny - 1):
            for j in crease:
                e = bm.edges.get((grid[i][j], grid[i + 1][j]))
                if e:
                    e.smooth = False
        bmesh.ops.remove_doubles(bm, verts=grid[0] + grid[-1], dist=1e-5)
        bmesh.ops.dissolve_degenerate(bm, dist=1e-6, edges=bm.edges[:])
        bm.normal_update()
        top = max(bm.faces, key=lambda f: f.calc_center_median().z)
        if top.normal.z < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
        self.bm = bm

    def sk(self, k, y):
        return np.interp(y, self.ys, self.skey[k])

    # -- iso-contour cutting ------------------------------------------------------------------
    def _iso(self, level, allowed):
        bm, FL, SL, PL = self.bm, self.FL, self.SL, self.PL
        eps = 1e-7
        for v in bm.verts:
            if abs(v[FL] - level) < eps:
                v[FL] = level + 2 * eps
        hits = []
        for e in bm.edges:
            a, b = e.verts
            if (a[FL] - level) * (b[FL] - level) < 0 and any(f[PL] in allowed for f in e.link_faces):
                hits.append(e)
        newv = set()
        for e in hits:
            a, b = e.verts
            t = (level - a[FL]) / (b[FL] - a[FL])
            sa, sb = a[SL], b[SL]
            _, nv = bmesh.utils.edge_split(e, a, t)
            nv[FL] = level
            nv[SL] = sa + (sb - sa) * t
            newv.add(nv)
        faces = {f for v in newv for f in v.link_faces if f[PL] in allowed}
        for f in faces:
            vs = [l.vert for l in f.loops if l.vert in newv]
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

    def field(self, fn, levels, rules, allowed):
        """Evaluate fn(x,y,z,s) per vertex, cut along each level, then reassign faces of the
        allowed parts by their mean field value: rules = [(lo, hi, part)] (part DEL removes)."""
        bm = self.bm
        allowed = set(allowed)
        verts = list(bm.verts)
        co = np.array([v.co[:] for v in verts])
        s = np.array([v[self.SL] for v in verts])
        f = fn(co[:, 0], co[:, 1], co[:, 2], s)
        for v, val in zip(verts, f):
            v[self.FL] = float(val)
        for lev in levels:
            self._iso(lev, allowed)
        dead = []
        for face in bm.faces:
            if face[self.PL] not in allowed:
                continue
            c = sum(v[self.FL] for v in face.verts) / len(face.verts)
            for lo, hi, part in rules:
                if lo <= c < hi:
                    if part == DEL:
                        dead.append(face)
                    else:
                        face[self.PL] = part
                        face[self.DL] = c
                    break
        if dead:
            bmesh.ops.delete(bm, geom=dead, context='FACES')

    def faces(self, parts):
        parts = set(parts)
        return [f for f in self.bm.faces if f[self.PL] in parts]


INF = 1e9
G = .0015          # half shut-line gap (3 mm cut + 1.2 mm rolled edge each side reads as ~5 mm)


def cut_body(sh):
    A = np.abs
    sk = sh.sk
    gap_rules = lambda part: [(-INF, -G, part), (-G, G, DEL)]

    def arches(x, y, z, s):
        d = np.minimum(np.hypot(y - YF, z - Z_CENTRE), np.hypot(y - YR, z - Z_CENTRE)) - R_ARCH
        return np.maximum(d, .40 - A(x))
    sh.field(arches, [0], [(-INF, 0, DEL)], [BODY])
    sh.field(lambda x, y, z, s: (sk(1, y) - .004) - s, [0], [(-INF, 0, UNDER)], [BODY])
    sh.field(lambda x, y, z, s: rmax(.035, A(x) - WH_HOOD(y), .772 - z, y + .905), [-G, G],
             gap_rules(HOOD), [BODY])
    sh.field(lambda x, y, z, s: rmax(.02, y + 1.70, z - .625), [-G, G], gap_rules(FBUMP), [BODY])
    sh.field(lambda x, y, z, s: rmax(.02, 1.695 - y, z - .615), [-G, G], gap_rules(RBUMP), [BODY])
    sh.field(lambda x, y, z, s: rmax(.03, A(x) - W_HATCH(z), .645 - z, 1.462 - y), [-G, G],
             gap_rules(HATCH), [BODY])
    for side, sg in (('L', -1), ('R', 1)):
        D = DOOR[side]
        sh.field(lambda x, y, z, s: rmax(.04, -.835 - y, y - YDR(z), .262 - z, (sk(7, y) - .035) - s,
                                         .3 - sg * x), [-G, G], gap_rules(D), [BODY])
        sh.field(lambda x, y, z, s: rmax(.025, sk(7, y) - s, s - (sk(6, y) - .006), y - (YDR(z) - .068),
                                         -.745 - y), [-.007, 0], [(-INF, -.007, D + 1), (-.007, 0, D + 2)], [D])
        sh.field(lambda x, y, z, s: rmax(.008, y + .75, s - (sk(6, y) - .004)), [0], [(-INF, 0, D + 3)], [D])
        sh.field(lambda x, y, z, s: rmax(.005, (YDR(z) - .062) - y, s - (sk(6, y) - .004)), [0],
                 [(-INF, 0, D + 4)], [D])
        sh.field(lambda x, y, z, s: rmax(.03, (sk(7, y) + .012) - s, s - (sk(6, y) - .008),
                                         (YDR(z) + .065) - y, y - YQ(z), .3 - sg * x), [-.007, 0],
                 [(-INF, -.007, QGLASS[side]), (-.007, 0, SEAL)], [BODY])
    sh.field(lambda x, y, z, s: rmax(.05, s - (sk(7, y) - .11), -.84 - y, y + .05, .9 - z), [-.006, 0],
             [(-INF, -.006, GLASS_WS), (-.006, 0, SEAL)], [BODY])
    sh.field(lambda x, y, z, s: rmax(.01, -.903 - y, y + .842, A(x) - .80, .86 - z), [0], [(-INF, 0, COWL)],
             [BODY])
    sh.field(lambda x, y, z, s: rmax(.06, A(x) - (W_HATCH(z) - .07), 1.0 - z, 1.50 - y), [-.006, 0],
             [(-INF, -.006, HATCH_GLASS), (-.006, 0, HATCH_SEAL)], [HATCH])
    sh.field(lambda x, y, z, s: rmax(.012, A(x) - .255, A(z - .745) - .062), [0], [(-INF, 0, PLATE_R)], [HATCH])
    for side, sg in (('L', -1), ('R', 1)):
        # Slim headlamp: full width of the front corner, sweeping back along the fender under the hood line.
        sh.field(lambda x, y, z, s: rmax(.022, .345 - sg * x, z - .766,
                                         (.705 - .055 * np.clip((sg * x - .345) / .42, 0, 1)) - z,
                                         y - (-1.80 + .25 * (z - .66))), [0], [(-INF, 0, HEAD[side])], [BODY])
        # Horizontal tail lamp under the shoulder, wrapping from the hatch shut line onto the flank.
        T = TAIL[side]
        sh.field(lambda x, y, z, s: rmax(.03, (W_HATCH(z) + .010) - sg * x, z - 1.035, .865 - z,
                                         (1.72 - .25 * (z - .86)) - y), [0], [(-INF, 0, T)], [BODY])
        sh.field(lambda x, y, z, s: 1.012 - z, [0], [(-INF, 0, T + 3)], [T])
        sh.field(lambda x, y, z, s: sg * x - .735, [0], [(-INF, 0, T + 1)], [T])
        sh.field(lambda x, y, z, s: z - .905, [0], [(-INF, 0, T + 2)], [T + 1])
    sh.field(lambda x, y, z, s: rmax(.012, A(x) - .335, z - .752, .714 - z, y + 1.95), [0], [(-INF, 0, GRILLE)],
             [BODY])
    sh.field(lambda x, y, z, s: np.minimum(
        rmax(.045, A(x) - (.43 + .5 * (.50 - z)), z - .50, .305 - z, y + 1.95),
        rmax(.012, A(A(x) - .665) - .045, A(z - .43) - .055, y + 1.90)), [0], [(-INF, 0, INTAKE)], [FBUMP])
    sh.field(lambda x, y, z, s: z - .285, [-G, G], [(-INF, -G, FB_LOW), (-G, G, DEL)], [FBUMP])
    sh.field(lambda x, y, z, s: z - .40, [-G, G], [(-INF, -G, RB_LOW), (-G, G, DEL)], [RBUMP])
    sh.field(lambda x, y, z, s: rmax(.02, A(y - 1.115) - .075, A(z - .865) - .058, .3 - x), [-G, G],
             gap_rules(FLAP), [BODY])


# ----------------------------------------------------------------------------------------------
# Turning cut shell regions into real panels: rolled edges, return flanges, inner skins, glazing.
# ----------------------------------------------------------------------------------------------
ROOT_OBJ = None
BODY_OBJ = None
PIV = {}            # part id -> pivot empty
PARTS = {}          # part id -> vehicle.json entry (Blender coordinates until export)
KEEP = set()        # object names that must survive merging as their own glTF node


def piece_bm(sh, parts):
    bm = sh.bm.copy()
    PL = bm.faces.layers.int.get('part')
    parts = set(parts)
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f[PL] not in parts], context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bm.normal_update()
    return bm


def boundary(bm):
    return [e for e in bm.edges if len(e.link_faces) == 1]


REF = {}


def build_reference():
    """Uncut analytic surface used as the normal reference for every shell-derived mesh, so cut
    slivers next to shut lines, lamps and glazing never distort shading or glass refraction."""
    from mathutils.bvhtree import BVHTree
    ref = Shell()
    bm = ref.bm
    bm.normal_update()
    bm.faces.ensure_lookup_table()
    REF['bvh'] = BVHTree.FromBMesh(bm)
    REF['faces'] = [([v.co.copy() for v in f.verts], [v.normal.copy() for v in f.verts]) for f in bm.faces]
    bm.free()


def ref_normal(p):
    from mathutils.interpolate import poly_3d_calc
    loc, _, idx, _ = REF['bvh'].find_nearest(Vector(p))
    if idx is None:
        return Vector((0, 0, 1))
    cos, nrs = REF['faces'][idx]
    n = Vector()
    for nn, w in zip(nrs, poly_3d_calc(cos, loc)):
        n += nn * w
    return n.normalized()


def set_ref_normals(o, thresh=.35):
    """Custom split normals: faces along the body surface take the analytic normal (negated on inner
    skins), rims / flanges / walls stay flat."""
    me = o.data
    vn = [ref_normal(v.co) for v in me.vertices]
    ln = []
    for p in me.polygons:
        fnm = p.normal.copy()
        d = ref_normal(p.center).dot(fnm)
        for li in p.loop_indices:
            vi = me.loops[li].vertex_index
            ln.append(vn[vi] if d > thresh else (-vn[vi] if d < -thresh else fnm))
    me.polygons.foreach_set('use_smooth', [True] * len(me.polygons))
    me.normals_split_custom_set(ln)
    return o


def extrude_rim(bm, depth, mat_index=0, edges=None, shrink=0., mat_fn=None):
    """Extrude boundary edges along the inverted surface normal (return flange / lamp housing wall).
    depth may be a function of the boundary vertex position. Returns the new vertices."""
    bw = bm.edges.layers.float.get('bevel_weight_edge') or bm.edges.layers.float.new('bevel_weight_edge')
    bnd = edges if edges is not None else boundary(bm)
    if not bnd:
        return []
    nrm = {}
    for e in bnd:
        for v in e.verts:
            nrm[v] = ref_normal(v.co) if REF else v.normal.copy()
    ret = bmesh.ops.extrude_edge_only(bm, edges=bnd)
    newv = [g for g in ret['geom'] if isinstance(g, bmesh.types.BMVert)]
    ns = set(newv)
    centre = sum((v.co for v in nrm), Vector()) / max(1, len(nrm))
    for v in newv:
        orig = next((e.other_vert(v) for e in v.link_edges if e.other_vert(v) not in ns), None)
        if orig is None:
            continue
        d = depth(orig.co) if callable(depth) else depth
        p = orig.co - nrm[orig] * d
        if shrink:
            p = p + (centre - p) * shrink
        v.co = p
    for f in ret['geom']:
        if isinstance(f, bmesh.types.BMFace):
            f.material_index = mat_fn(f.calc_center_median()) if mat_fn else mat_index
            f.smooth = True
    for e in bnd:
        e[bw] = 1.
    return newv


def cap_open(bm, verts, mat_index=0):
    """Close the far end of an extruded rim (lamp housing back, recess floor)."""
    vs = set(verts)
    edges = [e for e in bm.edges if len(e.link_faces) == 1 and e.verts[0] in vs and e.verts[1] in vs]
    if not edges:
        return
    ret = bmesh.ops.holes_fill(bm, edges=edges, sides=0)
    for f in ret['faces']:
        f.material_index = mat_index
        f.smooth = False


def finish_panel(o, bevel=.0016, weighted=False, method='WEIGHT', angle=55):
    if LOD == 0 and bevel:
        b = o.modifiers.new('Rolled edge', 'BEVEL')
        b.width = bevel
        b.segments = 2
        b.limit_method = method
        b.angle_limit = math.radians(angle)
        b.harden_normals = False
    if weighted and LOD < 2:
        w = o.modifiers.new('Weighted normals', 'WEIGHTED_NORMAL')
        w.keep_sharp = True
        w.weight = 50
    return o


def shell_obj(sh, name, parts, mats, parent, flange=.018, solid=0., inner_offset=None, glass=False,
              thick_fn=None, push=0., cup=None, keep=False, bevel=.0016, flange_mat=None):
    """One panel (or lamp lens, seal, recess) made from the analytic body surface.
    mats: [surface, flange/rim, (inner skin)]. solid: panel thickness (outer skin + rim + inner skin);
    thick_fn(co) in 0..1 scales it (door frames above the belt are 30 % of the door section)."""
    mats = [mats] if isinstance(mats, str) else list(mats)
    bm = piece_bm(sh, parts)
    if not bm.faces:
        bm.free()
        return None
    if push:
        for v in bm.verts:
            v.co += ref_normal(v.co) * push
    for f in bm.faces:
        f.material_index = 0
    if cup is not None:
        # Recess: walls along the cut + a floor, but no outer surface (grille, intake, housings).
        old = list(bm.faces)
        newv = extrude_rim(bm, cup, mat_index=0)
        bmesh.ops.delete(bm, geom=old, context='FACES_ONLY')
        cap_open(bm, newv, 0)
        bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    elif solid:
        T = (lambda co: solid * (.3 + .7 * thick_fn(co))) if thick_fn else (lambda co: solid)
        outer = list(bm.faces)
        rimv = extrude_rim(bm, T, mat_index=1 if len(mats) > 1 else 0)
        dup = bmesh.ops.duplicate(bm, geom=outer)
        dfaces = [g for g in dup['geom'] if isinstance(g, bmesh.types.BMFace)]
        dverts = [g for g in dup['geom'] if isinstance(g, bmesh.types.BMVert)]
        for v in dverts:
            v.co = v.co - ref_normal(v.co) * T(v.co)
        bmesh.ops.reverse_faces(bm, faces=dfaces)
        for f in dfaces:
            f.material_index = 2 if len(mats) > 2 else 0
        bmesh.ops.remove_doubles(bm, verts=rimv + dverts, dist=1e-5)
    elif flange:
        extrude_rim(bm, flange, mat_index=1 if len(mats) > 1 else 0, mat_fn=flange_mat)
    o = bm_obj(name, bm, mats, parent)
    set_ref_normals(o)
    if cup is None and not glass:
        finish_panel(o, bevel)
    if keep:
        KEEP.add(name)
    return o


def side_profile(y):
    """(z, x) samples of the body half-section at station y, bottom to belt (for side-mounted parts)."""
    pts = sample_section(y, Q['seg'])
    kid = list(np.cumsum([0] + Q['seg']))
    return [(p.y, p.x) for p in pts[kid[1]:kid[6] + 1]]


def side_x(y, z):
    prof = side_profile(y)
    zs = [p[0] for p in prof]
    xs = [p[1] for p in prof]
    order = np.argsort(zs)
    return float(np.interp(z, np.array(zs)[order], np.array(xs)[order])) + flare(y, z)


def roof_z(y, x=0.):
    """Outer surface height near the centre line (good enough for roof furniture)."""
    zt = float(ZTOP(y))
    w = float(WID(y)) * .72
    return zt - .06 * (x / max(w, .1)) ** 2


BVH = None


def hit(origin, direction, maxd=10.):
    """Ray-cast the analytic body surface (all parts). Returns (location, outward normal) or (None, None)."""
    loc, nrm, _, _ = BVH.ray_cast(Vector(origin), Vector(direction).normalized(), maxd)
    return loc, nrm


def on_side(sg, y, z, out=0.):
    loc, n = hit((sg * 3, y, z), (-sg, 0, 0))
    if loc is None:
        return Vector((sg * .86, y, z)), Vector((sg, 0, 0))
    return loc + n * out, n


def on_front(x, z, out=0., rear=False):
    loc, n = hit((x, 4 if rear else -4, z), (0, -1 if rear else 1, 0))
    if loc is None:
        return Vector((x, Y_REAR if rear else Y_FRONT, z)), Vector((0, 1 if rear else -1, 0))
    return loc + n * out, n


def on_top(x, y, out=0.):
    loc, n = hit((x, y, 3), (0, 0, -1))
    if loc is None:
        return Vector((x, y, float(ZTOP(y)))), Vector((0, 0, 1))
    return loc + n * out, n


def region(sh, parts):
    bm = piece_bm(sh, parts)
    co = np.array([v.co[:] for v in bm.verts]) if bm.verts else np.zeros((1, 3))
    nr = np.array([v.normal[:] for v in bm.verts]) if bm.verts else np.array([[0, 0, 1.]])
    bm.free()
    n = nr.mean(0)
    return co, n / (np.linalg.norm(n) + 1e-9)


def pivot(key, node, kind, side, loc, axis, angle, seconds, lockable=True):
    e = empty(node, loc, BODY_OBJ)
    PIV[key] = e
    PARTS[key] = dict(node=node, kind=kind, side=side, loc=tuple(loc), axis=axis, angle=angle, seconds=seconds,
                      lockable=lockable)
    KEEP.add(node)
    return e


def bars(name, polylines, width, thick, up, mat, parent):
    """Many flat bars in one mesh (grille slats, mesh inserts, wiper blades)."""
    verts, faces = [], []
    upv = Vector(up)
    for pts in polylines:
        P = [Vector(p) for p in pts]
        base = len(verts)
        for i, p in enumerate(P):
            t = (P[min(i + 1, len(P) - 1)] - P[max(i - 1, 0)]).normalized()
            side = t.cross(upv).normalized()
            nrm = side.cross(t).normalized()
            for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                verts.append(p + side * sx * width / 2 + nrm * sz * thick / 2)
        for i in range(len(P) - 1):
            for k in range(4):
                k2 = (k + 1) % 4
                faces.append((base + i * 4 + k, base + i * 4 + k2, base + (i + 1) * 4 + k2, base + (i + 1) * 4 + k))
        faces.append((base + 3, base + 2, base + 1, base))
        L = base + (len(P) - 1) * 4
        faces.append((L, L + 1, L + 2, L + 3))
    return mesh_obj(name, verts, faces, mat, parent, smooth=False)


def join(objs, name):
    objs = [o for o in objs if o is not None]
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = name
    o.data.name = name
    return o


def build_body(sh):
    global ROOT_OBJ, BODY_OBJ, BVH
    from mathutils.bvhtree import BVHTree
    BVH = BVHTree.FromBMesh(sh.bm)
    ROOT_OBJ = empty('MoteHatch')
    ROOT_OBJ['asset_id'] = ASSET
    ROOT_OBJ['vehicle_schema'] = 2
    ROOT_OBJ['license'] = 'MIT - original procedural geometry and materials (scripts/car_mote_hatch.py)'
    BODY_OBJ = empty('Body', (0, 0, 0), ROOT_OBJ)
    KEEP.update({'MoteHatch', 'Body'})
    B = BODY_OBJ
    detail = LOD < 2

    # -- hinge pivots (origin exactly on the physical hinge axis) --------------------------------
    for side, sg, key in (('L', -1, 'door_fl'), ('R', 1, 'door_fr')):
        pivot(key, 'Door_F' + side, 'door', 'left' if sg < 0 else 'right', (sg * .80, -.855, .62), 'Z',
              -sg * 1.15, 1.0)
    hz = float(ZTOP(-.915)) - .022
    pivot('hood', 'Hood', 'hood', 'front', (0, -.915, hz), 'X', -1.12, 1.2, lockable=False)
    pivot('hatch', 'Hatch', 'hatch', 'rear', (0, 1.452, float(ZTOP(1.452)) - .028), 'X', 1.30, 1.3)
    fl = on_side(1, 1.035, .865)[0]
    pivot('fuel_flap', 'FuelFlap', 'fuel_flap', 'right', (fl.x - .006, 1.035, .865), 'Z', -1.45, .5)

    # -- painted structure -------------------------------------------------------------------------
    def at_arch(co):
        x, y, z = co
        return abs(x) > .55 and min(math.hypot(y - YF, z - Z_CENTRE), math.hypot(y - YR, z - Z_CENTRE)) < R_ARCH + .03

    def body_flange(co):
        x, y, z = co
        if at_arch(co):
            return .045                     # wheel-arch return lip (black liner edge)
        if abs(x) > .42 and -.90 < y < .50 and .20 < z < 1.42:
            return .10                      # door aperture: jamb faces, sill and B-pillar returns
        if y > 1.40 and z > .60 and abs(x) < .72:
            return .075                     # hatch gutter
        if y < -.88 and z > .70:
            return .05                      # hood shut flange on fender tops
        return .022
    shell_obj(sh, 'Body_Shell', [BODY], ['Paint', 'Plastic_Textured'], B, flange=body_flange,
              flange_mat=lambda c: 1 if at_arch(c) else 0)
    shell_obj(sh, 'Underbody', [UNDER], ['Plastic_Textured'], B, flange=.012, bevel=0)
    shell_obj(sh, 'Bumper_Front', [FBUMP], ['Paint'], B, flange=.03)
    shell_obj(sh, 'Bumper_Rear', [RBUMP], ['Paint'], B, flange=.03)
    shell_obj(sh, 'Bumper_Front_Lower', [FB_LOW], ['Plastic_Textured'], B, flange=.03)
    shell_obj(sh, 'Bumper_Rear_Lower', [RB_LOW], ['Plastic_Textured'], B, flange=.03)
    shell_obj(sh, 'Cowl_Grille', [COWL], ['Plastic_Textured'], B, flange=.03)
    shell_obj(sh, 'Glass_Frit', [SEAL], ['Trim_GlossBlack'], B, flange=.006, bevel=0)
    shell_obj(sh, 'Glass_Windshield', [GLASS_WS], ['Glass'], B, solid=.0055, glass=True, keep=True)
    for side, sg in (('L', -1), ('R', 1)):
        shell_obj(sh, 'Glass_Quarter_' + side, [QGLASS[side]], ['Glass'], B, solid=.0045, glass=True, keep=True)

    # -- doors -----------------------------------------------------------------------------------
    for side, sg in (('L', -1), ('R', 1)):
        D = DOOR[side]
        P = PIV['door_f' + side.lower()]
        thick = lambda co: 1. if co[2] < float(BELT(co[1])) - .015 else 0.
        shell_obj(sh, 'Door_Skin_' + side, [D], ['Paint', 'Paint', 'Interior_Plastic'], P, solid=.085,
                  thick_fn=thick)
        shell_obj(sh, 'Glass_Door_' + side, [D + 1], ['Glass'], P, solid=.0045, glass=True, keep=True)
        shell_obj(sh, 'Door_GlassSeal_' + side, [D + 2], ['Trim_GlossBlack'], P, flange=.012, bevel=0)
        shell_obj(sh, 'Door_Sail_' + side, [D + 3], ['Plastic_Textured'], P, flange=.02)
        shell_obj(sh, 'Door_BPillar_' + side, [D + 4], ['Trim_GlossBlack'], P, flange=.02)
        # Flush pull handle in a shallow recess, painted.
        hy, hzz = .205, .865
        c, n = on_side(sg, hy, hzz)
        rbox('Door_HandleRecess_' + side, c - n * .006, (.012, .085, .024), 'Cavity_Black', P, e=.35)
        c2, _ = on_side(sg, hy - .01, hzz + .002, .006)
        rbox('Door_Handle_' + side, c2, (.010, .072, .0135), 'Paint', P, e=.3)
        c3, _ = on_side(sg, hy + .075, hzz + .001, .002)
        rbox('Door_Lock_' + side, c3, (.006, .011, .011), 'Metal_Bare', P, e=.5)
        # Mirror: painted cap on a black sail base, mirror glass facing rearwards.
        base, _ = on_side(sg, -.735, float(BELT(-.735)) + .03)
        mc = base + Vector((sg * .095, .02, .045))
        rbox('Mirror_Arm_' + side, base + Vector((sg * .05, .01, .02)), (.055, .035, .022), 'Plastic_Textured', P,
             e=.4, rot=(0, -sg * .15, 0))
        rbox('Mirror_Cap_' + side, mc, (.085, .058, .060), 'Paint', P, e=.42, rot=(0, 0, sg * .08),
             taper=lambda t: (1, 1 - .25 * abs(t - .5) * 2))
        rbox('Mirror_Housing_' + side, mc + Vector((0, .043, 0)), (.080, .018, .056), 'Plastic_Textured', P, e=.35,
             rot=(0, 0, sg * .08))
        rbox('Mirror_Glass_' + side, mc + Vector((0, .062, 0)), (.072, .003, .047), 'Metal_Bare', P, e=.3,
             rot=(0, 0, sg * .08))
        rbox('Mirror_Repeater_' + side, mc + Vector((sg * .02, -.03, -.052)), (.045, .012, .004), 'Lamp_Indicator',
             P, e=.4)
        if detail:
            # Inner door: card insert, armrest with pull cup, opener, speaker, pocket, window switch.
            x0 = sg * .775
            rbox('DoorCard_Insert_' + side, (x0 - sg * .012, -.18, .74), (.012, .30, .085), 'Fabric_Seat', P, e=.3)
            rbox('DoorCard_Armrest_' + side, (x0 - sg * .04, -.10, .62), (.045, .30, .03), 'Interior_Plastic', P,
                 e=.3, bend=lambda x, y, z: -.02 * (y / .3) ** 2)
            rbox('DoorCard_PullCup_' + side, (x0 - sg * .05, .06, .655), (.03, .07, .015), 'Cavity_Black', P, e=.4)
            rbox('DoorCard_Opener_' + side, (x0 - sg * .02, -.48, .80), (.012, .045, .012), 'Metal_Bare', P, e=.4)
            rbox('DoorCard_OpenerBezel_' + side, (x0 - sg * .012, -.48, .80), (.008, .065, .022),
                 'Trim_GlossBlack', P, e=.4)
            rbox('DoorCard_Pocket_' + side, (x0 - sg * .05, -.15, .40), (.04, .32, .07), 'Interior_Plastic', P,
                 e=.25)
            revolve('DoorCard_Speaker_' + side, [(.0, .0), (.07, 0.), (.075, -.004), (.075, -.008)],
                    (x0 - sg * .008, -.55, .43), 'Plastic_Textured', P, seg=24, axis='X')
            rbox('DoorCard_Switch_' + side, (x0 - sg * .07, -.02, .645), (.02, .03, .006), 'Trim_GlossBlack', P,
                 e=.4)
            for hzv in (.45, .80):
                rbox('Door_Hinge_' + side, (sg * .80, -.86, hzv), (.025, .03, .035), 'Engine_Metal', P, e=.3)
            rbox('Door_Striker_' + side, on_side(sg, .43, .80)[0] - Vector((sg * .07, 0, 0)), (.012, .01, .02),
                 'Metal_Bare', B, e=.4)

    # -- hood ------------------------------------------------------------------------------------
    H = PIV['hood']
    shell_obj(sh, 'Hood_Panel', [HOOD], ['Paint', 'Paint', 'Paint'], H, solid=.035)
    if detail:
        for x in (-.32, .32):
            pts = [on_top(x * (1 - .15 * t), -1.93 + 1.0 * t, -.05)[0] for t in np.linspace(0, 1, 8)]
            tube('Hood_InnerBeam', pts, .016, 'Paint', H, seg=6)
        pts = [on_top(x, -1.86, -.05)[0] for x in np.linspace(-.6, .6, 9)]
        tube('Hood_InnerBeam', pts, .014, 'Paint', H, seg=6)
        pad = on_top(0, -1.38, -.052)[0]
        rbox('Hood_Insulation', pad, (.48, .33, .008), 'Cavity_Black', H, e=.2,
             bend=lambda x, y, z: -.06 * (x / .48) ** 2 + .03 * (y / .33))
        rbox('Hood_Latch', on_top(0, -1.78, -.062)[0], (.03, .012, .02), 'Metal_Bare', H, e=.3)
    for x in (-.28, .28):
        rbox('Washer_Jet', on_top(x, -1.02, .004)[0], (.012, .02, .006), 'Trim_GlossBlack', H, e=.4)

    # -- hatch -----------------------------------------------------------------------------------
    HT = PIV['hatch']
    shell_obj(sh, 'Hatch_Panel', [HATCH], ['Paint', 'Paint', 'Interior_Plastic'], HT, solid=.06)
    shell_obj(sh, 'Glass_Hatch', [HATCH_GLASS], ['Glass'], HT, solid=.0045, glass=True, keep=True)
    shell_obj(sh, 'Hatch_Frit', [HATCH_SEAL], ['Trim_GlossBlack'], HT, flange=.006, bevel=0)
    shell_obj(sh, 'Hatch_PlateRecess', [PLATE_R], ['Plastic_Textured'], HT, cup=.008)
    pc, pn = region(sh, [PLATE_R])
    rbox('Plate_Rear', Vector(pc.mean(0)) - Vector(pn) * .004, (.255, .003, .054), 'Plate', HT, e=.15,
         rot=(-math.atan2(pn[2], pn[1]), 0, 0))
    hco, _ = region(sh, [HATCH_GLASS])
    gbot = hco[np.argmin(hco[:, 2])]
    wp = Vector((0, gbot[1] + .012, gbot[2] - .02))
    rbox('Hatch_WiperPivot', wp, (.022, .02, .02), 'Trim_GlossBlack', HT, e=.4)
    arm = [wp, wp + Vector((-.16, -.035, .05)), wp + Vector((-.38, -.08, .10))]
    tube('Hatch_WiperArm', arm, .007, 'Trim_GlossBlack', HT, seg=6)
    blade = [wp + Vector((-.06 - .30 * t, -.035 - .06 * t, .035 + .09 * t)) for t in np.linspace(0, 1, 5)]
    tube('Hatch_WiperBlade', blade, .006, 'Rubber', HT, seg=6)
    # Roof spoiler with the high-mounted stop lamp under its trailing edge.
    secs = []
    zr0 = float(ZTOP(1.47))
    for x in np.linspace(-.62, .62, 13):
        f = 1 - (abs(x) / .62) ** 6
        zr = zr0 - .03 * (x / .62) ** 2
        secs.append([(x, 1.455, zr - .005), (x, 1.53, zr + .004 * f), (x, 1.60, zr - .006 - .006 * (1 - f)),
                     (x, 1.615, zr - .02), (x, 1.57, zr - .03), (x, 1.47, zr - .02)])
    loft('Hatch_Spoiler', secs, 'Paint', HT, closed=True, cap=True)
    rbox('Lamp_CHMSL', (0, 1.585, zr0 - .036), (.16, .02, .005), 'Lamp_Brake', HT, e=.3)
    rbox('Hatch_Latch', (0, 1.88, .662), (.03, .02, .025), 'Metal_Bare', HT, e=.3)
    rbox('Hatch_Handle', on_front(0, .815, .002, rear=True)[0], (.07, .01, .012), 'Trim_GlossBlack', HT, e=.3)
    for x in (-.45, .45):
        rbox('Hatch_Hinge', (x, 1.46, float(ZTOP(1.46)) - .045), (.03, .05, .015), 'Engine_Metal', HT, e=.3)
    rbox('Hatch_Striker', (0, 1.90, .632), (.02, .012, .012), 'Metal_Bare', B, e=.4)

    # -- fuel flap and filler recess ---------------------------------------------------------------
    F = PIV['fuel_flap']
    shell_obj(sh, 'FuelFlap_Panel', [FLAP], ['Paint', 'Paint', 'Paint'], F, solid=.004, bevel=.0008)
    shell_obj(sh, 'Fuel_Recess', [FLAP], ['Plastic_Textured'], B, cup=.045, push=-.0042)
    fc, fn = region(sh, [FLAP])
    revolve('Fuel_Cap', [(0, -.02), (.028, -.02), (.031, -.005), (.03, .0)], Vector(fc.mean(0)) - Vector(fn) * .035,
            'Plastic_Textured', B, seg=20, axis='X')

    # -- front end: grille, intake, headlamps, plate ------------------------------------------------
    if LOD == 2:
        # Far traffic: openings are flat black, the lamp lenses themselves are the emitters.
        shell_obj(sh, 'Grille_Upper', [GRILLE, INTAKE], ['Cavity_Black'], B, flange=.01, push=-.003)
        for side, sg in (('L', -1), ('R', 1)):
            shell_obj(sh, 'Lamp_Head_' + side, [HEAD[side]], ['Lamp_Head'], B, flange=.01, keep=True)
            hco, _ = region(sh, [HEAD[side]])
            ind = on_front(sg * .70, float(hco[:, 2].min()) + .012)[0]
            o = rbox('Lamp_Indicator_F' + side, ind, (.045, .012, .008), 'Lamp_Indicator', B, e=.4)
            KEEP.add(o.name)
        return body_rear_and_trim(sh, B)
    shell_obj(sh, 'Grille_Upper', [GRILLE], ['Cavity_Black'], B, cup=.045)
    gco, _ = region(sh, [GRILLE])
    zlo, zhi = gco[:, 2].min(), gco[:, 2].max()
    lines = []
    for z in np.linspace(zlo + .016, zhi - .016, 4):
        lines.append([on_front(x, z)[0] + Vector((0, .012, 0)) for x in np.linspace(-.375, .375, 9)])
    bars('Grille_Slats', lines, .011, .006, (0, 1, 0), 'Trim_GlossBlack', B)
    shell_obj(sh, 'Intake_Lower', [INTAKE], ['Cavity_Black'], B, cup=.07)
    if detail:
        ico, _ = region(sh, [INTAKE])
        zlo, zhi = ico[:, 2].min() + .01, ico[:, 2].max() - .01
        lines = []
        for k in range(-24, 25):
            for sgn in (-1, 1):
                pts = []
                for t in np.linspace(0, 1, 6):
                    z = zlo + (zhi - zlo) * t
                    x = k * .042 + sgn * (z - zlo) * .9
                    if abs(x) > .5:
                        continue
                    pts.append(on_front(x, z)[0] + Vector((0, .03, 0)))
                if len(pts) >= 2:
                    lines.append(pts)
        bars('Intake_Mesh', lines, .007, .012, (0, 1, 0), 'Plastic_Textured', B)
    # Front plate on a black bracket over the intake mesh (blank: no registration text).
    pf = on_front(0, .405)[0]
    rbox('Plate_Front_Bracket', pf + Vector((0, .006, 0)), (.255, .006, .058), 'Plastic_Textured', B, e=.2)
    rbox('Plate_Front', pf + Vector((0, -.002, 0)), (.245, .003, .05), 'Plate', B, e=.15)
    for side, sg in (('L', -1), ('R', 1)):
        shell_obj(sh, 'Lens_Head_' + side, [HEAD[side]], ['Glass'], B, solid=.003, glass=True)
        shell_obj(sh, 'Headlamp_Housing_' + side, [HEAD[side]], ['Engine_Metal'], B, cup=.10, push=-.004)
        hco, hn = region(sh, [HEAD[side]])
        xs = np.abs(hco[:, 0])
        zc = float(hco[:, 2].mean())
        # Projector (low beam) + reflector (high beam): chrome emitters behind a glass lens.
        lamp_parts = []
        for k, xa in enumerate((.50, .64)):
            p = on_front(sg * xa, zc - .005)[0] + Vector((0, .055, 0))
            lamp_parts.append(revolve('Lamp_Head_' + side + '_Reflector%d' % k,
                                      [(.0, .025), (.022, .022), (.036, .010), (.042, -.006)], p,
                                      'Lamp_Head', B, seg=24, axis='Y'))
            if k == 0 and detail:
                revolve('Projector_Lens', [(.0, -.012), (.02, -.010), (.026, -.002), (.026, .006)],
                        p - Vector((0, .01, 0)), 'Glass', B, seg=24, axis='Y')
                revolve('Projector_Barrel', [(.03, .0), (.03, .04), (.02, .05)], p, 'Metal_Bare', B, seg=20,
                        axis='Y')
        # LED daytime light guide along the upper edge + amber turn signal along the outer bottom.
        drl = []
        for xa in np.linspace(.43, .76, 10):
            sel = np.abs(xs - xa) < .03
            zt = hco[sel][:, 2].max() if np.any(sel) else zc
            drl.append(on_front(sg * xa, zt - .014)[0] + Vector((0, .016, 0)))
        lamp_parts.append(tube('Lamp_Head_' + side + '_DRL', drl, .0045, 'Lamp_Head', B, seg=6))
        head = join(lamp_parts, 'Lamp_Head_' + side)
        KEEP.add(head.name)
        ind = []
        for xa in np.linspace(.60, .77, 6):
            sel = np.abs(xs - xa) < .03
            zb = hco[sel][:, 2].min() if np.any(sel) else zc
            ind.append(on_front(sg * xa, zb + .013)[0] + Vector((0, .018, 0)))
        o = tube('Lamp_Indicator_F' + side, ind, .0055, 'Lamp_Indicator', B, seg=6)
        KEEP.add(o.name)

    body_rear_and_trim(sh, B)


def body_rear_and_trim(sh, B):
    """Rear lamps, wipers, aerial, wheel-arch liners and exhaust (shared by all LODs)."""
    # -- rear lamps: coloured lenses cut from the body corner -------------------------------------
    for side, sg in (('L', -1), ('R', 1)):
        T = TAIL[side]
        for off, nm in ((0, 'Lamp_Tail_'), (1, 'Lamp_Brake_'), (2, 'Lamp_Reverse_')):
            shell_obj(sh, nm + side, [T + off], [nm[:-1], 'Cavity_Black'], B, flange=.03, push=.002, keep=True)
        shell_obj(sh, 'Lamp_Indicator_R' + side, [T + 3], ['Lamp_Indicator', 'Cavity_Black'], B, flange=.03,
                  push=.002, keep=True)

    # -- wipers ------------------------------------------------------------------------------------
    for xp, L in ((-.36, .52), (.22, .46)) if LOD < 2 else ():
        base = on_top(xp, -.905, .01)[0]
        pts = [base]
        for t in np.linspace(.15, 1, 5):
            pts.append(on_top(xp + L * t, -.875 + .015 * t, .016)[0])
        tube('Wiper_Arm', pts, .0065, 'Trim_GlossBlack', B, seg=6)
        blade = [on_top(xp + .08 + (L - .02) * t, -.865 + .02 * t, .009)[0] for t in np.linspace(0, 1, 6)]
        bars('Wiper_Blade', [blade], .018, .006, (0, 0, 1), 'Rubber', B)
        rbox('Wiper_Cap', base, (.02, .025, .012), 'Trim_GlossBlack', B, e=.4)

    # -- roof aerial, wheel tubs, exhaust ----------------------------------------------------------
    rbox('Roof_Antenna', on_top(0, 1.25, .025)[0], (.022, .07, .03), 'Trim_GlossBlack', B, e=.45,
         taper=lambda t: (1 - .5 * t, 1 - .45 * t))
    for side, sg in (('L', -1), ('R', 1)):
        for ya in (YF, YR):
            r = R_ARCH + .01
            prof = [(r, .885), (r, .56 if ya == YR else .50), (r - .06, .545 if ya == YR else .485)]
            prof = [(rr, sg * a) for rr, a in prof]
            if sg < 0:
                prof = prof[::-1]
            revolve('WheelTub', prof, (0, ya, Z_CENTRE), 'Plastic_Textured', B, seg=max(8, Q['wheel'] // 2),
                    axis='X', a0=-.30, a1=math.pi + .30, closed=False)
    if LOD == 2:
        return
    revolve('Exhaust_Tip', [(.02, -.06), (.026, -.06), (.028, .0), (.025, .004), (.021, .0), (.02, -.05)],
            (-.45, 1.93, .27), 'Metal_Bare', B, seg=20, axis='Y')
    tube('Exhaust_Pipe', [(-.45, 1.88, .27), (-.42, 1.5, .25), (-.3, 1.2, .22)], .024, 'Engine_Metal', B, seg=8)


# ----------------------------------------------------------------------------------------------
# QA renders: Cycles, procedural sky + sun over a concrete apron. The studio lives in its own
# collection and is never exported.
# ----------------------------------------------------------------------------------------------
def setup_render(samples):
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    try:
        prefs = bpy.context.preferences.addons['cycles'].preferences
        for kind in ('OPTIX', 'CUDA'):
            try:
                prefs.compute_device_type = kind
                prefs.get_devices()
                if any(d.type == kind for d in prefs.devices):
                    for d in prefs.devices:
                        d.use = d.type == kind
                    sc.cycles.device = 'GPU'
                    break
            except Exception:
                continue
    except Exception:
        pass
    sc.cycles.samples = samples
    sc.cycles.use_denoising = True
    sc.cycles.max_bounces = 12
    sc.cycles.transmission_bounces = 12
    sc.cycles.glossy_bounces = 6
    sc.cycles.caustics_reflective = False
    sc.cycles.caustics_refractive = False
    sc.render.resolution_x = 1600
    sc.render.resolution_y = 1000
    sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = 'PNG'
    sc.view_settings.view_transform = 'AgX'
    try:
        sc.view_settings.look = 'AgX - Medium High Contrast'
    except Exception:
        pass
    sc.view_settings.exposure = -.8

    studio = bpy.data.collections.new('Studio_RenderOnly')
    sc.collection.children.link(studio)
    world = bpy.data.worlds.new('Sky')
    sc.world = world
    world.use_nodes = True
    nt = world.node_tree
    bg = nt.nodes['Background']
    sky = nt.nodes.new('ShaderNodeTexSky')
    for kind in ('MULTIPLE_SCATTERING', 'NISHITA', 'HOSEK_WILKIE'):
        try:
            sky.sky_type = kind
            break
        except Exception:
            continue
    try:
        sky.sun_elevation = math.radians(28)
        sky.sun_rotation = math.radians(215)
        sky.sun_size = math.radians(1.2)
        sky.altitude = 50
        sky.air_density = 1.
        sky.aerosol_density = 1.6
    except Exception:
        pass
    nt.links.new(sky.outputs[0], bg.inputs[0])
    bg.inputs[1].default_value = .16

    # Ground: broom-finished concrete with expansion joints, procedural (render only).
    me = bpy.data.meshes.new('Ground')
    me.from_pydata([(-60, -60, 0), (60, -60, 0), (60, 60, 0), (-60, 60, 0)], [], [(0, 1, 2, 3)])
    g = bpy.data.objects.new('Ground', me)
    studio.objects.link(g)
    gm = bpy.data.materials.new('Ground_Concrete')
    gm.use_nodes = True
    gnt = gm.node_tree
    p = gnt.nodes['Principled BSDF']
    tc = gnt.nodes.new('ShaderNodeTexCoord')
    nz = gnt.nodes.new('ShaderNodeTexNoise')
    nz.inputs['Scale'].default_value = 1.4
    nz.inputs['Detail'].default_value = 12
    ramp = gnt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.elements[0].color = (.07, .068, .065, 1)
    ramp.color_ramp.elements[1].color = (.13, .125, .12, 1)
    gnt.links.new(tc.outputs['Object'], nz.inputs['Vector'])
    gnt.links.new(nz.outputs['Fac'], ramp.inputs['Fac'])
    gnt.links.new(ramp.outputs['Color'], p.inputs['Base Color'])
    fine = gnt.nodes.new('ShaderNodeTexNoise')
    fine.inputs['Scale'].default_value = 900
    bump = gnt.nodes.new('ShaderNodeBump')
    bump.inputs['Strength'].default_value = .25
    gnt.links.new(tc.outputs['Object'], fine.inputs['Vector'])
    gnt.links.new(fine.outputs['Fac'], bump.inputs['Height'])
    gnt.links.new(bump.outputs['Normal'], p.inputs['Normal'])
    p.inputs['Roughness'].default_value = .82
    me.materials.append(gm)

    cd = bpy.data.cameras.new('QA_Camera')
    cam = bpy.data.objects.new('QA_Camera', cd)
    studio.objects.link(cam)
    sc.camera = cam
    cd.sensor_width = 36
    return studio


def fill_light(on, loc=(0, 0, 0), target=(0, 0, 0), power=250.):
    sc = bpy.context.scene
    o = bpy.data.objects.get('QA_Fill')
    if o is None:
        d = bpy.data.lights.new('QA_Fill', 'AREA')
        d.shape = 'DISK'
        d.size = 1.2
        o = bpy.data.objects.new('QA_Fill', d)
        bpy.data.collections['Studio_RenderOnly'].objects.link(o)
        o.visible_glossy = False
    o.data.energy = power if on else 0.
    o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()


def view(loc, target, lens=50, dof=None):
    cam = bpy.context.scene.camera
    cam.location = loc
    cam.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    cam.data.lens = lens
    cam.data.dof.use_dof = dof is not None
    if dof:
        cam.data.dof.focus_distance = (Vector(target) - Vector(loc)).length
        cam.data.dof.aperture_fstop = dof


def render(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    log('render', os.path.basename(path))


def set_open(fraction, keys=None):
    for key, e in PIV.items():
        if keys is not None and key not in keys:
            e.rotation_euler = (0, 0, 0)
            continue
        part = PARTS[key]
        r = [0, 0, 0]
        r[0 if part['axis'] == 'X' else 2] = part['angle'] * fraction
        e.rotation_euler = r
    bpy.context.view_layer.update()


# ----------------------------------------------------------------------------------------------
# Wheels: 205/45 R17 tyre (tread + sidewall lettering in the normal map), twin five-spoke cast
# alloy, ventilated discs (spin with the wheel) and calipers (on the steering carrier).
# ----------------------------------------------------------------------------------------------
def local_mesh(o, centre, parent, mirror=False, flip_u=False):
    """Re-base an object built around the origin: optional X mirror, then move to centre and parent."""
    me = o.data
    if mirror:
        me.transform(Matrix.Scale(-1, 4, (1, 0, 0)))
        me.flip_normals()
        if flip_u and me.uv_layers:
            uv = me.uv_layers[0]
            arr = np.zeros(len(uv.data) * 2)
            uv.data.foreach_get('uv', arr)
            arr[0::2] = 1 - arr[0::2]
            uv.data.foreach_set('uv', arr)
    me.update()
    o.location = centre
    set_parent(o, parent)
    return o


def spoke(name, theta, spread, n_sec):
    secs = []
    for k in range(n_sec + 1):
        t = k / n_sec
        r = .072 + .135 * t
        a = .052 + .024 * t ** 1.3
        w = .029 - .011 * t
        d = .030 - .008 * t
        th = theta + spread * (.25 + .75 * t)
        P = Vector((a, r * math.cos(th), r * math.sin(th)))
        T = Vector((0, -math.sin(th), math.cos(th)))
        X = Vector((1, 0, 0))
        secs.append([P + T * (-w / 2) - X * d, P + T * (-w / 2) - X * .004, P + T * (-w * .32),
                     P + T * (w * .32), P + T * (w / 2) - X * .004, P + T * (w / 2) - X * d])
    return loft(name, secs, 'Wheel_Alloy', closed=True, cap=True)


def build_wheels():
    tire_seg = Q['tire'][0]
    wseg = Q['wheel']
    prof = TIRE_PROFILE if LOD < 2 else TIRE_PROFILE[::3] + [TIRE_PROFILE[-1]]
    for label, sg, ya in (('FL', -1, YF), ('FR', 1, YF), ('RL', -1, YR), ('RR', 1, YR)):
        c = Vector((sg * XW, ya, Z_CENTRE))
        steer = empty('Steer_' + label, c, ROOT_OBJ)
        wheel = empty('Wheel_' + label, c, steer)
        KEEP.update({steer.name, wheel.name})
        mir = sg < 0
        tire = revolve('Tire_' + label, prof, (0, 0, 0), 'Tire', seg=tire_seg, axis='X', uv_rep=2., keepseg=True)
        local_mesh(tire, c, wheel, mir, flip_u=True)
        KEEP.add(tire.name)
        parts = []
        parts.append(revolve('Rim_Lip', [(.206, .072), (.214, .074), (.222, .080), (.2225, .087), (.215, .091),
                                          (.205, .089)], (0, 0, 0), 'Wheel_Alloy', seg=wseg, axis='X'))
        parts.append(None if LOD == 2 else revolve('Rim_Barrel', [(.205, .072), (.198, .060), (.196, .020), (.198, -.060), (.209, -.082),
                                            (.220, -.088), (.2215, -.094), (.212, -.096)], (0, 0, 0),
                             'Wheel_Alloy', seg=wseg, axis='X'))
        if LOD < 2:
            for k in range(5):
                th = 2 * math.pi * k / 5
                for sgn in (-1, 1):
                    parts.append(spoke('Spoke', th, sgn * .17, 6 if LOD == 0 else 3))
            parts.append(revolve('Rim_Hub', [(.0, .058), (.03, .0585), (.05, .057), (.078, .051), (.083, .040),
                                             (.083, .02)], (0, 0, 0), 'Wheel_Alloy', seg=max(12, wseg // 2),
                                 axis='X'))
            parts.append(revolve('Rim_CentreCap', [(.0, .0625), (.024, .062), (.028, .059), (.028, .055)],
                                 (0, 0, 0), 'Trim_GlossBlack', seg=max(12, wseg // 2), axis='X'))
            for k in range(5):
                th = 2 * math.pi * (k + .5) / 5
                parts.append(revolve('Lug_Bolt', [(.0, .0655), (.0085, .065), (.0095, .059), (.0095, .054)],
                                     (0, .05 * math.cos(th), .05 * math.sin(th)), 'Metal_Bare', seg=6, axis='X'))
            parts.append(tube('Valve_Stem', [(.07, .19, .03), (.085, .186, .03)], .0035, 'Rubber', seg=6))
            rd = .140 if ya == YF else .128
            parts.append(revolve('Brake_Disc', [(.078, -.004), (rd, -.004), (rd + .001, -.015), (rd, -.026),
                                                (.078, -.026)], (0, 0, 0), 'Metal_Bare', seg=wseg, axis='X'))
            parts.append(revolve('Brake_Hat', [(.0, .036), (.074, .036), (.078, .03), (.078, -.004)], (0, 0, 0),
                                 'Engine_Metal', seg=max(12, wseg // 2), axis='X'))
        else:
            parts.append(revolve('Rim_Face', [(.0, .06), (.21, .075)], (0, 0, 0), 'Wheel_Alloy', seg=wseg,
                                 axis='X'))
        rim = join(parts, 'Wheel_' + label + '_Rim')
        local_mesh(rim, c, wheel, mir)
        if LOD < 2:
            # Caliper sits behind the axle on the steering carrier (does not spin).
            rd = .140 if ya == YF else .128
            th = math.radians(35)
            cal = rbox('Brake_Caliper_' + label, (-.016, rd * math.cos(th) * .93, rd * math.sin(th) * .93),
                       (.026, .03, .055), 'Engine_Metal', e=.3, rot=(th, 0, 0))
            local_mesh(cal, c, steer, mir)
            shield = revolve('Brake_Shield_' + label, [(.06, -.045), (rd + .01, -.045), (rd + .016, -.035)],
                             (0, 0, 0), 'Engine_Metal', seg=max(12, wseg // 2), axis='X', a0=math.pi * .9,
                             a1=math.pi * 1.9, closed=False)
            local_mesh(shield, c, steer, mir)


# ----------------------------------------------------------------------------------------------
# Interior: carpeted floor, dashboard with cluster + screen, steering, pedals, console, four seats
# (two-tone fabric/leatherette), belts, headliner and trims (offset copies of the body surface).
# Blender coordinates: H-points front (+-.36, .08, .54), rear (+-.37, .86, .55).
# ----------------------------------------------------------------------------------------------
H_FRONT = (.36, .08, .54)
H_REAR = (.37, .86, .55)
FLOOR_Z = .30


def basis_euler(xv, yv, zv):
    m = Matrix((Vector(xv).normalized(), Vector(yv).normalized(), Vector(zv).normalized())).transposed()
    return m.to_euler('XYZ')


def quad(name, centre, xv, yv, w, h, mat, parent, uv_rect=(0, 0, 1, 1)):
    c, xv, yv = Vector(centre), Vector(xv).normalized(), Vector(yv).normalized()
    v = [c - xv * w / 2 - yv * h / 2, c + xv * w / 2 - yv * h / 2, c + xv * w / 2 + yv * h / 2,
         c - xv * w / 2 + yv * h / 2]
    u0, v0, u1, v1 = uv_rect
    return mesh_obj(name, v, [(0, 1, 2, 3)], mat, parent, smooth=False,
                    uvs=[((u0, v0), (u1, v0), (u1, v1), (u0, v1))])


def inner_copy(sh, name, select, offset, mat, parent, parts=(BODY,)):
    """Interior trim as an offset copy of the body surface (headliner, pillar and quarter trims)."""
    bm = piece_bm(sh, parts)
    SL = bm.verts.layers.float.get('s')
    dead = [f for f in bm.faces if not select(f.calc_center_median(), sum(v[SL] for v in f.verts) / len(f.verts))]
    bmesh.ops.delete(bm, geom=dead, context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    if not bm.faces:
        bm.free()
        return None
    bm.normal_update()
    for v in bm.verts:
        v.co -= ref_normal(v.co) * offset
    extrude_rim(bm, .012)
    bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    for f in bm.faces:
        f.material_index = 0
    return set_ref_normals(bm_obj(name, bm, [mat], parent))


def seat(name, x, yh, zh, parent, w=.25, fold_pivot=False):
    rbox(name + '_Cushion', (x, yh - .16, zh - .125), (w - .03, .25, .055), 'Fabric_Seat', parent, e=.28,
         rot=(-.10, 0, 0))
    for sx in (-1, 1):
        rbox(name + '_CushionBolster', (x + sx * (w - .035), yh - .15, zh - .11), (.045, .25, .07),
             'Interior_Plastic', parent, e=.35, rot=(-.10, 0, 0))
    a = -.31
    d = Vector((0, -math.sin(a), math.cos(a)))
    piv = Vector((x, yh + .08, zh + .02))
    rbox(name + '_Back', piv + d * .31, (w - .04, .065, .30), 'Fabric_Seat', parent, e=.25, rot=(a, 0, 0))
    for sx in (-1, 1):
        rbox(name + '_BackBolster', piv + d * .27 + Vector((sx * (w - .035), -.025, 0)), (.05, .08, .25),
             'Interior_Plastic', parent, e=.35, rot=(a, 0, 0))
    hr = piv + d * .72
    rbox(name + '_Headrest', hr, (.13, .055, .085), 'Interior_Plastic', parent, e=.32, rot=(a, 0, 0))
    for sx in (-.07, .07):
        tube(name + '_HeadrestPost', [piv + d * .58 + Vector((x * 0 + sx, 0, 0)), hr + Vector((sx, 0, 0))],
             .0055, 'Metal_Bare', parent, seg=6)
    rbox(name + '_Base', (x, yh - .14, zh - .245), (w - .06, .21, .055), 'Plastic_Textured', parent, e=.3)
    for sx in (-.15, .15):
        rbox(name + '_Rail', (x + sx, yh - .16, FLOOR_Z + .015), (.012, .30, .012), 'Metal_Bare', parent, e=.3)


def steering(C, parent):
    n = Vector((0, .92, .40)).normalized()
    ex = Vector((1, 0, 0))
    ey = Vector((0, -n.z, n.y))
    R = .182
    pts = [C + (ex * math.cos(t) + ey * math.sin(t)) * R for t in np.linspace(0, 2 * math.pi, 48, endpoint=False)]
    tube('Steering_Rim', pts, .017, 'Interior_Plastic', parent, seg=10, closed=True)
    rot = basis_euler(ex, n, ey)
    rbox('Steering_Hub', C + n * .02 - ey * .008, (.068, .03, .047), 'Interior_Plastic', parent, e=.3, rot=rot)
    rbox('Steering_HubTrim', C + n * .045 - ey * .008, (.045, .005, .026), 'Trim_GlossBlack', parent, e=.3,
         rot=rot)
    for t in (0, math.pi, -math.pi / 2):
        dv = ex * math.cos(t) + ey * math.sin(t)
        side = n.cross(dv)
        rbox('Steering_Spoke', C + dv * .12 + n * .006, (.065, .022, .012), 'Interior_Plastic', parent, e=.35,
             rot=basis_euler(dv, side, n))
    for sx in (-1, 1):
        rbox('Steering_Button', C + ex * sx * .095 + n * .025 + ey * .01, (.022, .006, .02), 'Trim_GlossBlack',
             parent, e=.4, rot=rot)
    col0 = C - n * .30
    tube('Steering_Column', [C - n * .03, col0], .03, 'Interior_Plastic', parent, seg=10)
    rbox('Steering_Shroud', C - n * .17 - ey * .02, (.065, .10, .055), 'Interior_Plastic', parent, e=.3, rot=rot)
    for sx in (-1, 1):
        tube('Steering_Stalk', [C - n * .13 + ex * sx * .05, C - n * .12 + ex * sx * .17 + ey * .02], .0065,
             'Trim_GlossBlack', parent, seg=6)


def dash_section(x):
    """Dashboard section (y, z) at lateral x: windshield foot, top pad, lip, face, knee, toe."""
    e = abs(x) / .74
    pull = .03 * (1 - e ** 2)
    return [(-.95, .93), (-.86, .962), (-.74, .985), (-.62, 1.0), (-.54 + pull, .99), (-.495 + pull, .955),
            (-.50 + pull, .90), (-.53 + pull, .80), (-.58, .70), (-.66, .58), (-.80, .50), (-.95, .48)]


def flip(o):
    o.data.flip_normals()
    return o


def build_interior(sh):
    B = BODY_OBJ
    tier = Q['interior']
    if tier == 0:
        return
    # Floor pan: front footwells, transmission tunnel, rear footwell and the rise under the rear seat.
    prof = [(-.98, .56), (-.86, .40), (-.74, .31), (-.30, .30), (.35, .30), (.50, .36), (.58, .44), (.70, .47),
            (1.12, .47)]
    secs = []
    for x in np.linspace(-.74, .74, 25 if tier > 1 else 11):
        tun = .12 * math.exp(-(x / .12) ** 4)
        row = []
        for y, z in prof:
            t = tun if -.9 < y < .45 else tun * .3
            row.append((x, y, z + t))
        secs.append(row)
    flip(loft('Floor_Carpet', secs, 'Carpet', B))
    for sg in (-1, 1):
        rbox('Sill_Trim', (sg * .735, -.22, .365), (.055, .60, .055), 'Interior_Plastic', B, e=.3)
        rbox('Sill_Scuff', (sg * .755, -.22, .425), (.04, .55, .004), 'Metal_Bare', B, e=.2)
    # Dashboard.
    secs = []
    for x in np.linspace(-.76, .76, 23 if tier > 1 else 9):
        secs.append([(x, y, z) for y, z in dash_section(x)])
    loft('Dashboard', secs, 'Interior_Plastic', B, cap=True)
    rbox('Dash_DecorStrip', (0, -.505, .905), (.70, .006, .016), 'Trim_GlossBlack', B, e=.3)
    rbox('Dash_DecorStripLower', (0, -.51, .875), (.66, .004, .004), 'Metal_Bare', B, e=.3)
    # Cluster: binnacle + printed gauge face; centre screen on a gloss-black frame.
    rbox('Cluster_Binnacle', (-.36, -.565, 1.04), (.17, .065, .035), 'Interior_Plastic', B, e=.3,
         rot=(.25, 0, 0))
    up = Vector((0, -.32, .95)).normalized()
    nrm = Vector((0, .95, .32)).normalized()
    quad('Cluster_Face', Vector((-.36, -.505, 1.0)), (-1, 0, 0), up, .28, .10, 'Gauge_Face', B, (0, .5, 1, 1))
    sc = Vector((.04, -.535, 1.065))
    up2 = Vector((0, -.22, .97)).normalized()
    n2 = Vector((0, .97, .22)).normalized()
    rbox('Screen_Frame', sc - n2 * .008, (.135, .01, .08), 'Trim_GlossBlack', B, e=.25, rot=basis_euler((1, 0, 0), n2, up2))
    quad('Screen_Display', sc + n2 * .0035, (-1, 0, 0), up2, .25, .14, 'Gauge_Face', B, (0, 0, 1, .5))
    # Vents: two centre rectangles under the screen, two round outboard vents.
    for x in (-.11, .17):
        rbox('Vent_Centre', (x, -.50, .945), (.07, .012, .03), 'Trim_GlossBlack', B, e=.3)
        if tier > 1:
            bars('Vent_Slats', [[(x - .06, -.493, .932 + k * .009), (x + .06, -.493, .932 + k * .009)]
                                for k in range(4)], .004, .006, (0, 1, 0), 'Interior_Plastic', B)
    for x in (-.66, .66):
        revolve('Vent_Round', [(.0, -.02), (.04, -.02), (.046, -.012), (.046, .0), (.04, .004)],
                (x, -.515, .935), 'Trim_GlossBlack', B, seg=24, axis='Y')
        revolve('Vent_RoundVane', [(.0, -.01), (.03, -.008)], (x, -.512, .935), 'Metal_Bare', B, seg=12, axis='Y')
    rbox('Climate_Panel', (0.03, -.50, .835), (.12, .015, .04), 'Trim_GlossBlack', B, e=.3)
    for x in (-.05, .03, .11):
        revolve('Climate_Knob', [(.0, -.02), (.02, -.02), (.021, -.005), (.021, .0)], (x, -.49, .835),
                'Metal_Bare' if x != .03 else 'Interior_Plastic', B, seg=20, axis='Y')
    rbox('Glovebox_Line', (.40, -.52, .80), (.20, .003, .002), 'Cavity_Black', B, e=.2)
    steering(Vector((-.36, -.40, .955)), B)
    for k, x in enumerate((-.46, -.36, -.26)):
        w = .035 if k < 2 else .045
        rbox('Pedal', (x, -.78, .40), (w, .012, .03), 'Interior_Plastic', B, e=.3, rot=(.55, 0, 0))
        tube('Pedal_Arm', [(x, -.78, .43), (x, -.84, .60)], .007, 'Metal_Bare', B, seg=6)
    rbox('Footrest', (-.58, -.80, .39), (.035, .015, .06), 'Interior_Plastic', B, e=.3, rot=(.6, 0, 0))
    # Centre console: shifter (manual) with gaiter, handbrake, cupholders.
    rbox('Console', (0, -.22, .49), (.11, .30, .085), 'Interior_Plastic', B, e=.25)
    rbox('Console_Top', (0, -.30, .58), (.10, .19, .012), 'Trim_GlossBlack', B, e=.3)
    revolve('Shift_Gaiter', [(.0, .14), (.012, .14), (.03, .10), (.055, .03), (.065, .0)], (0, -.32, .585),
            'Interior_Plastic', B, seg=16, axis='Z')
    tube('Shift_Lever', [(0, -.32, .70), (0, -.31, .76)], .008, 'Metal_Bare', B, seg=6)
    rbox('Shift_Knob', (0, -.305, .785), (.024, .024, .028), 'Trim_GlossBlack', B, e=.45)
    for y in (-.06, .04):
        revolve('Cupholder', [(.0, -.06), (.036, -.06), (.038, .0), (.042, .002)], (0, y, .58), 'Cavity_Black', B,
                seg=20, axis='Z')
    rbox('Handbrake', (-.0, .20, .60), (.022, .13, .025), 'Interior_Plastic', B, e=.35, rot=(-.25, 0, 0))
    rbox('Handbrake_Button', (0, .07, .63), (.008, .01, .008), 'Metal_Bare', B, e=.4)
    rbox('Console_Rear', (0, .22, .52), (.10, .14, .06), 'Interior_Plastic', B, e=.3)
    # Seats.
    for sg, sid in ((-1, 'Driver'), (1, 'Passenger')):
        seat('Seat' + sid, sg * H_FRONT[0], H_FRONT[1], H_FRONT[2], B)
        rbox('Belt_Buckle', (sg * .14, H_FRONT[1] - .02, .50), (.014, .02, .04), 'Trim_GlossBlack', B, e=.35)
        rbox('Belt_Tongue', (sg * .14, H_FRONT[1] - .015, .555), (.012, .012, .02), 'Metal_Bare', B, e=.3)
        ribbon('Belt_Front', [(sg * .765, .30, 1.20), (sg * .75, .31, .80), (sg * .74, .30, .40)], .046, .003,
               (sg, 0, 0), 'Rubber', B)
        rbox('Belt_DRing', (sg * .765, .30, 1.22), (.012, .03, .022), 'Trim_GlossBlack', B, e=.3)
    xr, yr, zr = H_REAR
    rbox('RearSeat_Cushion', (0, yr - .15, zr - .125), (.62, .24, .06), 'Fabric_Seat', B, e=.25, rot=(-.12, 0, 0),
         bend=lambda x, y, z: -.015 * math.exp(-((abs(x) - .37) / .12) ** 2))
    a = -.36
    d = Vector((0, -math.sin(a), math.cos(a)))
    piv = Vector((0, yr + .10, zr + .02))
    for x0, hw in ((-.25, .37), (.37, .25)):           # 60/40 split folding backrest
        rbox('RearSeat_Back', piv + d * .30 + Vector((x0, 0, 0)), (hw - .006, .055, .29), 'Fabric_Seat', B, e=.22,
             rot=(a, 0, 0))
        rbox('RearSeat_BackPanel', piv + d * .30 + Vector((x0, 0, 0)) + Vector((0, .055, -.02)),
             (hw - .01, .008, .28), 'Carpet', B, e=.15, rot=(a, 0, 0))
    for sg in (-1, 1):
        hr = piv + d * .68 + Vector((sg * xr, 0, 0))
        rbox('RearSeat_Headrest', hr, (.12, .045, .065), 'Interior_Plastic', B, e=.32, rot=(a, 0, 0))
        ribbon('Belt_Rear', [(sg * .66, yr + .30, 1.12), (sg * .55, yr + .27, .95), (sg * .49, yr + .02, .52)],
               .046, .003, (0, 1, .4), 'Rubber', B)
    # Headliner + pillar trims (above belt) and lower quarter trims, offset inside the body skin.
    sk = sh.sk
    inner_copy(sh, 'Headliner', lambda c, s: s < sk(6, c.y) and c.y > -.93, .028, 'Headliner', B)
    inner_copy(sh, 'Quarter_Trim', lambda c, s: s > sk(6, c.y) + .01 and c.z > .34 and .44 < c.y < 1.80 and
               abs(c.x) > .45, .045, 'Interior_Plastic', B)
    ry = -.205
    rz = float(ZTOP(ry)) - .085
    tube('Mirror_Stem', [(0, ry + .02, rz + .065), (0, ry, rz + .02)], .006, 'Interior_Plastic', B, seg=6)
    rbox('Mirror_Interior', (0, ry, rz), (.115, .018, .033), 'Interior_Plastic', B, e=.35, rot=(-.15, 0, 0))
    rbox('Mirror_InteriorGlass', (0, ry + .019, rz), (.105, .002, .027), 'Metal_Bare', B, e=.3, rot=(-.15, 0, 0))
    for sg in (-1, 1):
        rbox('Sun_Visor', (sg * .36, -.06, float(ZTOP(-.06)) - .088), (.165, .075, .011), 'Headliner', B, e=.3,
             rot=(-.30, 0, 0))
    rbox('Dome_Lamp', (0, .45, float(ZTOP(.45)) - .034), (.06, .04, .006), 'Reservoir_White', B, e=.35)


# ----------------------------------------------------------------------------------------------
# Engine bay (transverse 1.2 l three-cylinder + gearbox) and the lined cargo area.
# ----------------------------------------------------------------------------------------------
def build_engine():
    B = BODY_OBJ
    tier = Q['engine']
    # Bay structure: firewall, aprons with strut towers, front-end module, radiator pack.
    rbox('Firewall', (0, -.955, .60), (.70, .015, .26), 'Paint', B, e=.2)
    rbox('Firewall_Insulation', (0, -.975, .62), (.55, .012, .20), 'Cavity_Black', B, e=.2)
    rbox('Cowl_Plenum', (0, -.925, .86), (.70, .05, .02), 'Plastic_Textured', B, e=.25)
    for sg in (-1, 1):
        rbox('Apron', (sg * .665, -1.42, .63), (.025, .50, .145), 'Paint', B, e=.2)
        rbox('Apron_Rail', (sg * .66, -1.42, .765), (.045, .53, .018), 'Paint', B, e=.3)
        revolve('Strut_Tower', [(.0, .775), (.055, .775), (.07, .768), (.085, .74), (.10, .60), (.11, .50)],
                (sg * .555, YF + .02, 0), 'Paint', B, seg=24, axis='Z')
        revolve('Strut_TopMount', [(.0, .80), (.022, .80), (.026, .79), (.045, .78), (.05, .775)],
                (sg * .555, YF + .02, 0), 'Engine_Metal', B, seg=16, axis='Z')
        for k in range(3):
            t = 2 * math.pi * k / 3 + .4
            revolve('Strut_Nut', [(.0, .787), (.008, .787), (.008, .776)],
                    (sg * .555 + .065 * math.cos(t), YF + .02 + .065 * math.sin(t), 0), 'Metal_Bare', B, seg=6,
                    axis='Z')
    rbox('FrontEnd_Module', (0, -1.935, .705), (.66, .028, .055), 'Plastic_Textured', B, e=.25)
    rbox('Hood_LatchCatch', (0, -1.94, .765), (.035, .02, .015), 'Metal_Bare', B, e=.3)
    rbox('Radiator', (0, -1.90, .515), (.56, .02, .16), 'Cavity_Black', B, e=.15)
    rbox('Fan_Shroud', (0, -1.855, .51), (.30, .025, .15), 'Plastic_Textured', B, e=.2)
    revolve('Fan_Hub', [(.0, -.02), (.04, -.02), (.04, .0)], (0, -1.835, .51), 'Trim_GlossBlack', B, seg=16,
            axis='Y')
    # Powertrain.
    rbox('Engine_Block', (.06, -1.43, .50), (.29, .17, .19), 'Engine_Metal', B, e=.18)
    rbox('Engine_Head', (.06, -1.44, .705), (.27, .14, .05), 'Engine_Metal', B, e=.2)
    rbox('Engine_Cover', (.07, -1.43, .785), (.25, .17, .032), 'Plastic_Textured', B, e=.35,
         bend=lambda x, y, z: .02 * (1 - (x / .25) ** 2) * (z > 0))
    if tier > 1:
        for k in range(3):
            rbox('Engine_CoverRib', (.07 + (k - 1) * .13, -1.43, .815), (.035, .12, .006), 'Trim_GlossBlack', B,
                 e=.35)
    revolve('Oil_Filler', [(.0, .0), (.022, .0), (.025, -.006), (.022, -.02)], (-.10, -1.33, .835),
            'Trim_GlossBlack', B, seg=16, axis='Z')
    tube('Dipstick_Loop', [(.20 + .012 * math.cos(t), -1.30, .80 + .012 * math.sin(t))
                           for t in np.linspace(0, 2 * math.pi, 12, endpoint=False)], .003, 'Lamp_Indicator', B,
         seg=6, closed=True)
    rbox('Gearbox', (-.36, -1.40, .48), (.13, .17, .15), 'Engine_Metal', B, e=.25)
    rbox('Heat_Shield', (.07, -1.62, .60), (.22, .025, .07), 'Metal_Bare', B, e=.2)
    tube('Alternator', [(.33, -1.56, .46), (.33, -1.50, .46)], .045, 'Engine_Metal', B, seg=16)
    # Induction: airbox on the left, duct to throttle body.
    rbox('Airbox', (-.43, -1.66, .69), (.14, .16, .07), 'Plastic_Textured', B, e=.3)
    rbox('Airbox_Lid', (-.43, -1.66, .765), (.13, .15, .01), 'Plastic_Textured', B, e=.35)
    tube('Intake_Duct', [(-.36, -1.52, .72), (-.25, -1.42, .76), (-.12, -1.40, .76)], .035, 'Rubber', B, seg=12)
    tube('Intake_Snorkel', [(-.43, -1.82, .70), (-.40, -1.93, .73)], .028, 'Plastic_Textured', B, seg=10)
    # Fluids and electrics.
    rbox('Battery', (.44, -1.15, .64), (.12, .085, .09), 'Plastic_Textured', B, e=.2)
    rbox('Battery_Cover', (.40, -1.21, .735), (.04, .03, .012), 'Lamp_Tail', B, e=.3)
    rbox('Battery_Terminal', (.50, -1.21, .735), (.014, .014, .01), 'Metal_Bare', B, e=.4)
    tube('Battery_Cable', [(.40, -1.22, .74), (.33, -1.30, .76), (.25, -1.40, .74)], .009, 'Rubber', B, seg=8)
    rbox('Coolant_Tank', (.43, -1.68, .70), (.07, .06, .055), 'Reservoir_White', B, e=.35)
    revolve('Coolant_Cap', [(.0, .0), (.024, .0), (.026, -.015)], (.43, -1.68, .772), 'Trim_GlossBlack', B, seg=16,
            axis='Z')
    tube('Coolant_Hose', [(.38, -1.66, .70), (.25, -1.58, .70), (.15, -1.56, .66)], .014, 'Rubber', B, seg=8)
    rbox('Washer_Tank', (-.55, -1.84, .66), (.06, .07, .07), 'Reservoir_White', B, e=.35)
    revolve('Washer_Cap', [(.0, .0), (.02, .0), (.022, -.012)], (-.55, -1.84, .742), 'Trim_GlossBlack', B, seg=16,
            axis='Z')
    rbox('Brake_Booster', (-.40, -1.03, .72), (.10, .05, .10), 'Trim_GlossBlack', B, e=.45)
    rbox('Brake_MasterCyl', (-.40, -1.12, .72), (.03, .06, .03), 'Engine_Metal', B, e=.3)
    rbox('Brake_Fluid', (-.40, -1.13, .77), (.04, .035, .03), 'Reservoir_White', B, e=.35)
    revolve('Brake_FluidCap', [(.0, .0), (.018, .0), (.02, -.012)], (-.40, -1.13, .812), 'Trim_GlossBlack', B,
            seg=16, axis='Z')
    rbox('Fuse_Box', (-.52, -1.28, .72), (.08, .11, .05), 'Plastic_Textured', B, e=.3)
    if tier > 1:
        tube('Harness', [(-.52, -1.18, .74), (-.35, -1.15, .77), (-.1, -1.20, .78), (.15, -1.24, .79),
                         (.30, -1.30, .76)], .012, 'Rubber', B, seg=8)
        tube('Harness', [(-.52, -1.38, .70), (-.55, -1.60, .72), (-.50, -1.85, .72)], .009, 'Rubber', B, seg=8)


def build_cargo(sh):
    B = BODY_OBJ
    # Usable load space: floor at z .495 between the seat back (y 1.17) and the sill (y 1.86).
    (y0, y1), fz = CARGO_FLOOR_Y, CARGO_FLOOR_Z
    rbox('Cargo_Floor', (0, (y0 + y1) / 2, fz - .012), (.60, (y1 - y0) / 2, .012), 'Carpet', B, e=.15)
    rbox('Cargo_FloorWell', (0, (y0 + y1) / 2, fz - .07), (.56, (y1 - y0) / 2 - .02, .05), 'Plastic_Textured', B,
         e=.2)
    rbox('Cargo_Sill', (0, 1.875, .615), (.58, .04, .02), 'Plastic_Textured', B, e=.3)
    rbox('Cargo_SillScuff', (0, 1.885, .637), (.55, .025, .003), 'Metal_Bare', B, e=.2)
    rbox('Cargo_RearWall', (0, 1.86, .555), (.60, .012, .065), 'Carpet', B, e=.2)
    for sg in (-1, 1):
        # Carpeted wheel-arch covers and side trims with storage net recess and boot lamp.
        rbox('Cargo_ArchCover', (sg * .66, YR + .02, .62), (.13, .30, .16), 'Carpet', B, e=.4)
        rbox('Cargo_SideTrim', (sg * .675, 1.47, .80), (.035, .24, .15), 'Carpet', B, e=.25)
        rbox('Cargo_Lamp', (sg * .69, 1.55, .93), (.006, .04, .015), 'Lamp_Reverse', B, e=.4)
        for y in (y0 + .06, y1 - .06):
            tube('Cargo_Hook', [(sg * .56, y - .015, fz + .002), (sg * .56, y, fz + .025),
                                (sg * .56, y + .015, fz + .002)], .004, 'Metal_Bare', B, seg=6)
    cargo = empty('Cargo', (0, (y0 + y1) / 2, fz), B)
    KEEP.add(cargo.name)
    me = bpy.data.meshes.new('CargoVolume')
    size = CARGO_SIZE
    hx, hy, hz = size[0] / 2, size[2] / 2, size[1] / 2
    cx, cy, cz = 0, sum(CARGO_Y) / 2, fz + hz
    vs = [(sx * hx, sy * hy, sz * hz) for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    me.from_pydata(vs, [], [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)])
    me.materials.append(M['__cargo_volume'])
    vol = link(bpy.data.objects.new('CargoVolume', me))
    vol.location = (cx, cy, cz)
    set_parent(vol, cargo)
    vol.hide_render = True
    vol.display_type = 'WIRE'
    KEEP.add(vol.name)


# glTF [x, y(up), z(forward)] usable cargo box: width between arch covers, height to below the
# hatch inner trim, depth seat back -> sill.
CARGO_SIZE = (.98, .44, .60)
CARGO_FLOOR_Y = (1.17, 1.86)
CARGO_FLOOR_Z = .495
CARGO_Y = (1.17, 1.77)


# ----------------------------------------------------------------------------------------------
# Runtime finishing: UVs, part animations, merge per rigid node and material, GLB export + post-pass.
# ----------------------------------------------------------------------------------------------
def car_objects():
    out = []

    def walk(o):
        out.append(o)
        for c in o.children:
            walk(c)
    walk(ROOT_OBJ)
    return out


def auto_uv(o):
    """Box-projected UVs in metres for meshes that were not given explicit UVs."""
    me = o.data
    if me.uv_layers.get('UVMap') or not me.polygons:
        if me.uv_layers and not me.uv_layers.get('UVMap'):
            me.uv_layers[0].name = 'UVMap'
        return
    uv = me.uv_layers.new(name='UVMap')
    nl = len(me.loops)
    co = np.zeros(len(me.vertices) * 3)
    me.vertices.foreach_get('co', co)
    co = co.reshape(-1, 3)
    lv = np.zeros(nl, int)
    me.loops.foreach_get('vertex_index', lv)
    pn = np.zeros(len(me.polygons) * 3)
    me.polygons.foreach_get('normal', pn)
    pn = np.abs(pn.reshape(-1, 3))
    ls = np.zeros(len(me.polygons), int)
    lt = np.zeros(len(me.polygons), int)
    me.polygons.foreach_get('loop_start', ls)
    me.polygons.foreach_get('loop_total', lt)
    axis = np.repeat(np.argmax(pn, 1), lt)
    p = co[lv]
    u = np.where(axis == 0, p[:, 1], p[:, 0])
    v = np.where(axis == 2, p[:, 1], p[:, 2])
    uv.data.foreach_set('uv', np.column_stack([u, v]).ravel())


def animate_parts():
    for key, e in PIV.items():
        part = PARTS[key]
        comp = 0 if part['axis'] == 'X' else 2
        e.rotation_mode = 'XYZ'
        e.rotation_euler = (0, 0, 0)
        e.keyframe_insert(data_path='rotation_euler', index=comp, frame=1)
        r = [0, 0, 0]
        r[comp] = part['angle']
        e.rotation_euler = r
        e.keyframe_insert(data_path='rotation_euler', index=comp, frame=31)
        e.rotation_euler = (0, 0, 0)
        act = e.animation_data.action
        act.name = 'Open_' + part['node']
        try:
            for fc in act.fcurves:
                for kp in fc.keyframe_points:
                    kp.interpolation = 'BEZIER'
        except Exception:
            pass
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = 31
    bpy.context.scene.frame_set(1)


def dedupe_slots(o):
    me = o.data
    names = [m.name if m else None for m in me.materials]
    first = {}
    remap = []
    for i, n in enumerate(names):
        first.setdefault(n, i)
        remap.append(first[n])
    if len(first) == len(names):
        return
    idx = np.zeros(len(me.polygons), int)
    me.polygons.foreach_get('material_index', idx)
    idx = np.array(remap)[idx]
    used = sorted(set(idx.tolist()))
    new_index = {old: k for k, old in enumerate(used)}
    mats = [me.materials[i] for i in used]
    me.materials.clear()
    for m in mats:
        me.materials.append(m)
    me.polygons.foreach_set('material_index', [new_index[i] for i in idx.tolist()])
    me.update()


def merge_for_runtime():
    objs = [o for o in car_objects() if o.type in ('MESH', 'CURVE')]
    for o in objs:
        if o.type == 'MESH':
            auto_uv(o)
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.convert(target='MESH')         # applies modifiers (bevel, solidify, weighted normals)
    groups = {}
    for o in car_objects():
        if o.type == 'MESH':
            auto_uv(o)
            if o.name not in KEEP:
                groups.setdefault(o.parent.name, []).append(o)
    for pname, items in groups.items():
        j = join(items, pname + '_Mesh')
        dedupe_slots(j)
    for o in car_objects():
        if o.type == 'MESH':
            o.data.validate(clean_customdata=False)
            dedupe_slots(o)
            if LOD == 2 and o.data.materials:
                lamp = [m.name for m in o.data.materials]
                if 'Lamp_Atlas' in lamp:
                    u = o.get('atlas_u', .875)
                    uv = o.data.uv_layers['UVMap']
                    arr = np.tile([u, .5], len(uv.data))
                    uv.data.foreach_set('uv', arr)


# ----------------------------------------------------------------------------------------------
# Baked ambient occlusion (LOD0 2k, LOD1 1k): one shared atlas on UV1 'AO' for every opaque
# chassis/panel mesh, baked with all parts open so door cards, the hood underside and the boot stay
# readable when opened. Wheels, tyres and glass point UV1 at a white texel (they spin / transmit).
# Exported as glTF occlusionTexture (texCoord 1) through the 'glTF Material Output' group.
# ----------------------------------------------------------------------------------------------
AO_WHITE = .9965


def gltf_output_group():
    ng = bpy.data.node_groups.get('glTF Material Output')
    if ng is None:
        ng = bpy.data.node_groups.new('glTF Material Output', 'ShaderNodeTree')
        try:
            ng.interface.new_socket(name='Occlusion', in_out='INPUT', socket_type='NodeSocketFloat')
        except AttributeError:
            ng.inputs.new('NodeSocketFloat', 'Occlusion')
    return ng


def bake_ao():
    if not DO_BAKE or LOD > 1:
        return None
    t0 = time.time()
    res = Q['ao']
    sc = bpy.context.scene
    sc.frame_set(31)                       # all opening parts open
    bpy.context.view_layer.update()
    meshes = [o for o in car_objects() if o.type == 'MESH']
    skip = lambda o: (o.name.startswith(('Glass_', 'Tire_', 'Wheel_', 'Brake_', 'Lens_')) or
                      o.name == 'CargoVolume' or o.parent is None or
                      o.parent.name.startswith(('Wheel_', 'Steer_')))
    targets = [o for o in meshes if not skip(o)]
    others = [o for o in meshes if skip(o)]
    for o in meshes:
        if not o.data.uv_layers.get('AO'):
            o.data.uv_layers.new(name='AO')
        o.data.uv_layers['UVMap'].active_render = True
    for o in others:
        uv = o.data.uv_layers['AO']
        uv.data.foreach_set('uv', np.full(len(uv.data) * 2, AO_WHITE))
    # Joint unwrap + pack of every target into one atlas.
    bpy.ops.object.select_all(action='DESELECT')
    for o in targets:
        o.select_set(True)
        o.data.uv_layers.active = o.data.uv_layers['AO']
    bpy.context.view_layer.objects.active = targets[0]
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=.002, scale_to_bounds=False)
    try:
        bpy.ops.uv.pack_islands(udim_source='CLOSEST_UDIM', rotate=True, margin=.0015)
    except TypeError:
        bpy.ops.uv.pack_islands(rotate=True, margin=.0015)
    bpy.ops.object.mode_set(mode='OBJECT')
    for o in targets:
        uv = o.data.uv_layers['AO']
        a = np.zeros(len(uv.data) * 2)
        uv.data.foreach_get('uv', a)
        uv.data.foreach_set('uv', np.clip(a, 0, 1) * .985)          # keep the white corner free
        o.data.uv_layers.active = o.data.uv_layers['UVMap']
    img = bpy.data.images.new('T_AO', res, res, alpha=False)
    img.colorspace_settings.name = 'Non-Color'
    # Bake: every material of the targets gets the atlas as its active (unlinked) image node.
    mats = {m for o in targets for m in o.data.materials if m}
    nodes = {}
    for m in mats:
        n = m.node_tree.nodes.new('ShaderNodeTexImage')
        n.image = img
        m.node_tree.nodes.active = n
        nodes[m] = n
    hidden = [o for o in meshes if o.name.startswith(('Glass_', 'Lens_')) and not o.hide_render]
    for o in hidden:
        o.hide_render = True
    sc.render.engine = 'CYCLES'
    prev = sc.cycles.samples
    sc.cycles.samples = 96 if LOD == 0 else 48
    sc.world = sc.world or bpy.data.worlds.new('Bake')
    sc.world.light_settings.distance = .45
    bpy.ops.object.select_all(action='DESELECT')
    for o in targets:
        o.select_set(True)
    bpy.context.view_layer.objects.active = targets[0]
    bpy.ops.object.bake(type='AO', uv_layer='AO', margin=6, margin_type='EXTEND', use_clear=True)
    sc.cycles.samples = prev
    for o in hidden:
        o.hide_render = False
    # Lift the floor a little (fully enclosed cavities would read pitch black) and whiten the corner.
    px = np.zeros(res * res * 4, np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(res, res, 4)
    px[:, :, :3] = .18 + .82 * px[:, :, :3]
    k = int(res * .99)
    px[k:, :, :3] = 1.
    px[:, k:, :3] = 1.
    img.pixels.foreach_set(px.ravel())
    img.update()
    img.file_format = 'PNG'
    img.pack()
    # Wire for export: AO image (UV 'AO') -> red -> glTF Material Output.Occlusion, every opaque material.
    ng = gltf_output_group()
    for o in meshes:
        for m in o.data.materials:
            if not m or m in nodes and nodes[m].get('wired'):
                continue
            if m.name.startswith(('Glass', '__cargo')) or m.node_tree.nodes.get('glTF AO'):
                continue
            nt = m.node_tree
            n = nodes.get(m) or nt.nodes.new('ShaderNodeTexImage')
            n.image = img
            n.name = 'glTF AO'
            uvn = nt.nodes.new('ShaderNodeUVMap')
            uvn.uv_map = 'AO'
            nt.links.new(uvn.outputs[0], n.inputs[0])
            sep = nt.nodes.new('ShaderNodeSeparateColor')
            nt.links.new(n.outputs['Color'], sep.inputs[0])
            g = nt.nodes.new('ShaderNodeGroup')
            g.node_tree = ng
            nt.links.new(sep.outputs[0], g.inputs['Occlusion'])
            n['wired'] = True
    sc.frame_set(1)
    log('LOD%d AO baked %dpx on %d meshes in %.1fs' % (LOD, res, len(targets), time.time() - t0))
    return img


def export_glb(path):
    bpy.ops.object.select_all(action='DESELECT')
    for o in car_objects():
        o.select_set(True)
    bpy.context.view_layer.objects.active = ROOT_OBJ
    kw = dict(filepath=path, export_format='GLB', use_selection=True, export_apply=True, export_extras=True,
              export_animations=True, export_cameras=False, export_lights=False, export_yup=True,
              export_materials='EXPORT', export_frame_range=False)
    try:
        bpy.ops.export_scene.gltf(export_animation_mode='ACTIONS', **kw)
    except TypeError:
        bpy.ops.export_scene.gltf(**kw)


def read_glb(path):
    data = open(path, 'rb').read()
    jlen = struct.unpack_from('<I', data, 12)[0]
    gltf = json.loads(data[20:20 + jlen])
    rest = data[20 + jlen:]
    return gltf, rest


def write_glb(path, gltf, rest):
    js = json.dumps(gltf, separators=(',', ':')).encode()
    js += b' ' * ((4 - len(js) % 4) % 4)
    total = 12 + 8 + len(js) + len(rest)
    with open(path, 'wb') as f:
        f.write(struct.pack('<III', 0x46546C67, 2, total))
        f.write(struct.pack('<II', len(js), 0x4E4F534A))
        f.write(js)
        f.write(rest)


def post_glb(path):
    """Lamps keep their colour as emissive with KHR_materials_emissive_strength 0 (runtime raises it);
    report triangles, materials and texture sizes."""
    gltf, rest = read_glb(path)
    ext = 'KHR_materials_emissive_strength'
    for m in gltf.get('materials', []):
        name = m.get('name', '')
        if name in LAMP_COLOURS or name == 'Lamp_Atlas':
            m['emissiveFactor'] = list(LAMP_COLOURS.get(name, (1., 1., 1.)))
            m.setdefault('extensions', {})[ext] = {'emissiveStrength': 0.0}
            if name == 'Lamp_Atlas' and 'baseColorTexture' in m.get('pbrMetallicRoughness', {}):
                m['emissiveTexture'] = dict(m['pbrMetallicRoughness']['baseColorTexture'])
    used = set(gltf.get('extensionsUsed', []))
    used.add(ext)
    gltf['extensionsUsed'] = sorted(used)
    write_glb(path, gltf, rest)
    # Stats.
    acc = gltf['accessors']
    tris = 0
    mesh_tris = {}
    for i, mesh in enumerate(gltf.get('meshes', [])):
        t = 0
        for prim in mesh['primitives']:
            if 'indices' in prim:
                t += acc[prim['indices']]['count'] // 3
            else:
                t += acc[prim['attributes']['POSITION']]['count'] // 3
        mesh_tris[i] = t
    for node in gltf['nodes']:
        if 'mesh' in node:
            tris += mesh_tris[node['mesh']]
    bin_start = 8
    sizes = []
    for img in gltf.get('images', []):
        bv = gltf['bufferViews'][img['bufferView']]
        off = bin_start + bv.get('byteOffset', 0)
        head = rest[off:off + 32]
        if head[:8] == b'\x89PNG\r\n\x1a\n':
            w, h = struct.unpack('>II', head[16:24])
            sizes.append((img.get('name'), w, h))
        else:
            sizes.append((img.get('name'), None, None))
    return {'triangles': tris, 'materials': len(gltf.get('materials', [])),
            'materialNames': [m.get('name') for m in gltf.get('materials', [])],
            'textures': [{'name': n, 'size': [w, h]} for n, w, h in sizes],
            'animations': [a['name'] for a in gltf.get('animations', [])],
            'nodes': len(gltf['nodes']), 'bytes': os.path.getsize(path)}


def to_gltf(v):
    return [round(float(v[0]), 5), round(float(v[2]), 5), round(float(-v[1]), 5)]


SEATS = [('driver', 'door_fl', -1, H_FRONT, False), ('front-passenger', 'door_fr', 1, H_FRONT, False),
         ('rear-left', 'door_fl', -1, H_REAR, True), ('rear-right', 'door_fr', 1, H_REAR, True)]


def add_seat_markers():
    for sid, _, sg, h, _ in SEATS:
        e = empty('Seat_' + sid, (sg * h[0], h[1], h[2]), BODY_OBJ)
        KEEP.add(e.name)


DYNAMICS = {
    'massKg': 1135, 'wheelbaseM': WB, 'trackM': TRACK, 'radiusM': R_TIRE,
    'centerM': [0, .53, .12], 'chassisSizeM': [1.72, 1.24, 4.0], 'chassisOffsetM': [0, .84, .05],
    'restM': .24, 'compressionM': .15, 'droopM': .14,
    'springNPerM': 26500, 'damperNsPerM': 3500, 'antiRollNPerM': 6200,
    'grip': .98, 'longitudinalStiffnessN': 47000, 'corneringStiffnessN': 29500,
    'wheelInertia': .95, 'brakeN': 4400, 'handbrakeN': 5000, 'rollingN': 22,
    'handbrakeGrip': .55, 'maxSteerRad': .56,
    'drag': .40, 'downforce': 0,
    'finalDrive': 4.05, 'reverseRatio': 3.31, 'efficiency': .9, 'reverseLimitMps': 9,
    'ratios': [3.73, 2.05, 1.32, .97, .78],
    'torqueCurve': [[850, 98], [1500, 150], [2000, 172], [3500, 172], [5000, 158], [6000, 126], [6600, 0]],
    'idleRpm': 850, 'launchRpm': 1800, 'shiftUpRpm': 5900, 'shiftDownRpm': 2300,
}


def car_bounds():
    lo = np.array([1e9] * 3)
    hi = -lo
    for o in car_objects():
        if o.type != 'MESH' or o.name == 'CargoVolume':
            continue
        mw = o.matrix_world
        for c in o.bound_box:
            p = np.array(mw @ Vector(c))
            lo = np.minimum(lo, p)
            hi = np.maximum(hi, p)
    return lo, hi


def write_sidecars(lod_stats, bounds):
    lo, hi = bounds
    parts = {}
    for key in ('door_fl', 'door_fr', 'hood', 'hatch', 'fuel_flap'):
        p = PARTS[key]
        parts[key] = {'node': p['node'], 'kind': p['kind'], 'side': p['side'], 'pivot': to_gltf(p['loc']),
                      'axis': [0, 1, 0] if p['axis'] == 'Z' else [1, 0, 0], 'openAngleRad': p['angle'],
                      'openSeconds': p['seconds'], 'lockable': p['lockable']}
    y0, y1 = CARGO_Y
    cargo_node_y = (CARGO_FLOOR_Y[0] + CARGO_FLOOR_Y[1]) / 2
    cargo = {'node': 'Cargo', 'part': 'hatch', 'sizeM': list(CARGO_SIZE),
             'offsetM': [0, CARGO_SIZE[1] / 2, round(-((y0 + y1) / 2 - cargo_node_y), 4)],
             'capacityL': int(CARGO_SIZE[0] * CARGO_SIZE[1] * CARGO_SIZE[2] * 1000),
             'accessFraction': .6, 'maxItemM': [.95, .44, .58]}
    vehicle = {
        'schema': 2, 'asset': ASSET, 'name': 'Mote 3-door hatch',
        'class': 'B-segment city hatchback, front-engine front-wheel drive, 3 doors + hatch',
        'dimensionsM': [round(float(hi[0] - lo[0]), 3), round(float(hi[2] - lo[2]), 3),
                        round(float(hi[1] - lo[1]), 3)],
        'forward': [0, 0, 1], 'up': [0, 1, 0], 'wheelRadiusM': R_TIRE, 'wheelbaseM': WB,
        'parts': parts, 'cargo': cargo,
        'fuel': {'capacityL': 42, 'amountL': 24, 'kind': 'petrol'},
        'battery': {'capacityWh': 600, 'energyWh': 480, 'voltage': 12.6},
        'dynamics': DYNAMICS,
        'lods': lod_stats,
        'source': 'src/vehicles/%s.blend' % ASSET,
        'model': 'export/vehicles/%s.glb' % ASSET,
        'materialNotes': 'Paint is the single tintable base-colour material (metallic, clearcoat, flake normal). '
                         'Lamps ship emissive colour with KHR_materials_emissive_strength 0.',
        'license': 'MIT - original geometry and materials generated by scripts/car_mote_hatch.py',
    }
    with open(os.path.join(EXPORT, ASSET + '.vehicle.json'), 'w') as f:
        json.dump(vehicle, f, indent=2)
    seats = []
    for sid, door, sg, h, fold in SEATS:
        ez = .30 if not fold else .02
        s = {'id': sid, 'door': door, 'position': to_gltf((sg * h[0], h[1], h[2])), 'quaternion': [0, 0, 0, 1],
             'entry': [sg * 1.40, 0, ez], 'exit': [sg * 1.75, 0, ez]}
        if fold:
            s['requiresFrontSeatFolded'] = True
        seats.append(s)
    with open(os.path.join(EXPORT, ASSET + '.seats.json'), 'w') as f:
        f.write('{\n  "schema": "gamesystems.vehicle-seats.v1",\n  "seats": [\n')
        f.write(',\n'.join('    ' + json.dumps(s, separators=(', ', ': ')) for s in seats))
        f.write('\n  ]\n}\n')
    return vehicle


def update_catalog(vehicle):
    path = os.path.join(ROOT, 'catalog.json')
    try:
        raw = open(path, encoding='utf-8').read()
        cat = json.loads(raw)
    except Exception:
        return
    entry = {'id': ASSET, 'family': 'vehicle', 'kind': 'car', 'file': 'export/vehicles/%s.glb' % ASSET,
             'lod1': 'export/vehicles/%s_lod1.glb' % ASSET, 'lod2': 'export/vehicles/%s_lod2.glb' % ASSET,
             'vehicle': 'export/vehicles/%s.vehicle.json' % ASSET, 'seats': 'export/vehicles/%s.seats.json' % ASSET,
             'source': 'src/vehicles/%s.blend' % ASSET, 'script': 'scripts/car_mote_hatch.py',
             'desc': 'Original 3-door city hatchback (%.2f m): 2 doors, hood over a detailed engine bay, '
                     'top-hinged hatch over a lined boot with Cargo volume, fuel flap, baked AO, three LODs'
                     % vehicle['dimensionsM'][2],
             'license': 'MIT'}
    # Re-read right before writing: other generators may append their own entries.
    cat = json.loads(open(path, encoding='utf-8').read())
    assets = [a for a in cat['assets'] if a.get('id') != ASSET]
    assets.append(entry)
    cat['assets'] = assets
    indent = 1 if '\n "' in raw[:40] else 2
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(cat, f, indent=indent, ensure_ascii=False)
        if raw.endswith('\n'):
            f.write('\n')


# ----------------------------------------------------------------------------------------------
# Build driver
# ----------------------------------------------------------------------------------------------
def build(lod):
    global Q, LOD
    LOD = lod
    Q = QUALITY[lod]
    PIV.clear()
    PARTS.clear()
    KEEP.clear()
    reset_scene()
    build_materials()
    log('LOD%d materials' % lod)
    REF.clear()
    build_reference()
    sh = Shell()
    cut_body(sh)
    log('LOD%d shell cut: %d faces' % (lod, len(sh.bm.faces)))
    build_body(sh)
    build_wheels()
    build_interior(sh)
    if Q['engine']:
        build_engine()
    if lod < 2:
        build_cargo(sh)
    add_seat_markers()
    for o in car_objects():
        if o.type == 'MESH':
            auto_uv(o)           # tangent-space normal maps need UVs (black shading otherwise)
    sh.bm.free()
    log('LOD%d built: %d objects' % (lod, len(bpy.data.objects)))


RENDER_VIEWS = {
    'closed': dict(cam=((-4.7, -5.4, 1.45), (0, -.15, .62), 52), open=None),
    'open': dict(cam=((-5.2, -4.9, 2.6), (0, .1, .72), 44), open='all'),
    'trunk': dict(cam=((-1.3, 4.6, 1.95), (0, 1.45, .78), 36), open=['hatch'],
                  fill=((0, 2.25, 1.30), (0, 1.40, .45), 45)),
    'interior': dict(cam=((-1.75, .95, 1.30), (.05, -.45, .86), 24), open=['door_fl'],
                     fill=((-1.05, -.05, 1.20), (.25, -.30, .75), 30)),
    'rear': dict(cam=((4.4, 5.6, 1.6), (0, .2, .66), 52), open=None),
    'side': dict(cam=((-9.0, -.05, .9), (0, -.05, .72), 45), open=None),
    'bay': dict(cam=((-1.7, -3.4, 2.3), (0, -1.40, .70), 36), open=['hood']),
    'wheel': dict(cam=((-1.95, -2.55, .55), (-.78, -1.27, .33), 50), open=None),
}


def qa_renders():
    setup_render(SAMPLES)
    for name in VIEWS:
        if name not in RENDER_VIEWS:
            continue
        v = RENDER_VIEWS[name]
        if v['open'] == 'all':
            set_open(1.)
        elif v['open']:
            set_open(1., v['open'])
        else:
            set_open(0., [])
        loc, tgt, lens = v['cam']
        view(loc, tgt, lens)
        f = v.get('fill')
        fill_light(bool(f), *(f if f else ((0, 0, 0), (0, 0, -1), 0)))
        render(os.path.join(RENDERS, '%s_%s.png' % (ASSET, name)))
    set_open(0., [])


def main():
    lod_stats = []
    bounds = None
    for lod in sorted(LODS):
        build(lod)
        if lod == 0:
            bounds = car_bounds()
            if DO_RENDER:
                qa_renders()
        animate_parts()
        if lod == 0:
            bpy.ops.wm.save_as_mainfile(filepath=os.path.join(SOURCE, ASSET + '.blend'), compress=True)
            log('saved blend')
        merge_for_runtime()
        bake_ao()
        path = os.path.join(EXPORT, ASSET + ('_lod%d' % lod if lod else '') + '.glb')
        export_glb(path)
        st = post_glb(path)
        st['lod'] = lod
        st['file'] = 'export/vehicles/' + os.path.basename(path)
        lod_stats.append(st)
        log('LOD%d exported: %d tris, %d materials, %.1f MB' % (lod, st['triangles'], st['materials'],
                                                                 st['bytes'] / 1e6))
    if 0 in LODS and bounds is not None:
        summary = [{k: s[k] for k in ('lod', 'file', 'triangles', 'materials', 'textures')} for s in lod_stats]
        vehicle = write_sidecars(summary, bounds)
        update_catalog(vehicle)
        print('MOTE_BUILD_COMPLETE', json.dumps(lod_stats))


if __name__ == '__main__':
    main()
