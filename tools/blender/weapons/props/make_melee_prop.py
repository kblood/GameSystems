"""Realistic melee props for the GameSystems weapons library (Blender 5.2, headless bpy): baked PBR atlas, three LODs.

    C:/Tools/Blender/blender.exe -b --factory-startup --python tools/blender/weapons/props/make_melee_prop.py -- --id shear
    ... -- --id bat --out build/props --tex 1024        (ids: shear, bat, crowbar, pipe)

Pipeline (one design = one function below that builds the high-detail model in parts, each with a procedural material):
  1. join the parts into the HIGH mesh (one object, several procedural materials), smooth shading with sharp edges by angle,
     Smart UV Project into one atlas;
  2. bake the procedural materials into that atlas with Cycles: base colour, roughness + metalness (as emission, so metal
     never bakes black), ambient occlusion and the bump detail as a tangent normal map. LOD0 = HIGH with ONE material
     (base colour, ORM, normal), so it draws in one call;
  3. LOD1 = HIGH collapsed to ~1k triangles with its own UVs; base colour, ORM and the normal map are baked from HIGH
     (selected to active), 512 atlas;
  4. LOD2 = ~250-350 triangles, 256 atlas, base colour + ORM only (no normal map, no tangents).
Outputs <out>/<id>_high.glb, <id>_low.glb, <id>_lod2.glb (+ PNG texture sources and <id>.blend in <out>/src). The design
frame is the library's W1 frame (metres, +Y up, tip or striking end toward -Z, edge toward -Y, +X right), so
scripts/bpy/weapons/designs/props.py only adds the sockets. Steel uses base colour ~0.55-0.65 and metallic <= 0.85 so it stays
grey in three.js scenes without an environment map (the BladeArena rule).

Every design here is original (no real product's outline or markings) and released CC0-1.0 (export/weapons/CREDITS.json).
"""
import argparse, math, os, sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument('--id', required=True)
ap.add_argument('--out', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', '..', 'build', 'props'))
ap.add_argument('--tex', type=int, default=1024)
ap.add_argument('--low-tex', type=int, default=512)
ap.add_argument('--lod2-tex', type=int, default=256)
ap.add_argument('--samples', type=int, default=24)
A = ap.parse_args(argv)
OUT = os.path.abspath(A.out)
SRC = os.path.join(OUT, 'src')
os.makedirs(SRC, exist_ok=True)


def log(*a): print('[PROP]', *a, flush=True)


def B(p):
    """W1 game space (x right, y up, z back) -> Blender (x, -z, y)."""
    return (p[0], -p[2], p[1])


def sstep(a, b, x):
    t = min(max((x - a) / (b - a), 0.0), 1.0); return t * t * (3 - 2 * t)


# ----------------------------------------------------------------------------------------------------- materials
MATS = {}


def _nodes(mat):
    try: mat.use_nodes = True
    except Exception: pass
    return mat.node_tree.nodes, mat.node_tree.links


def proc_material(name, build):
    """build(nodes, links, coord) -> dict(color=socket, rough=socket, metal=socket, bump=socket|None). coord = object
    coordinates in Blender space. Adds a Principled BSDF (normal bakes, previews) and an emission switch (channel bakes)."""
    mat = bpy.data.materials.new(name)
    nodes, links = _nodes(mat)
    for n in list(nodes): nodes.remove(n)
    out = nodes.new('ShaderNodeOutputMaterial')
    tc = nodes.new('ShaderNodeTexCoord')
    ch = build(nodes, links, tc.outputs['Object'])
    bsdf = nodes.new('ShaderNodeBsdfPrincipled')
    links.new(ch['color'], bsdf.inputs['Base Color']); links.new(ch['rough'], bsdf.inputs['Roughness'])
    links.new(ch['metal'], bsdf.inputs['Metallic'])
    if ch.get('bump') is not None:
        bump = nodes.new('ShaderNodeBump'); bump.inputs['Distance'].default_value = ch.get('bump_distance', 0.0006)
        bump.inputs['Strength'].default_value = ch.get('bump_strength', 1.0)
        links.new(ch['bump'], bump.inputs['Height']); links.new(bump.outputs['Normal'], bsdf.inputs['Normal'])
    emit = nodes.new('ShaderNodeEmission'); emit.inputs['Strength'].default_value = 1.0
    orm = nodes.new('ShaderNodeCombineColor'); orm.inputs['Red'].default_value = 1.0
    links.new(ch['rough'], orm.inputs['Green']); links.new(ch['metal'], orm.inputs['Blue'])
    target = nodes.new('ShaderNodeTexImage'); target.name = 'BAKE_TARGET'
    links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])
    MATS[name] = dict(mat=mat, out=out, bsdf=bsdf, emit=emit, color=ch['color'], orm=orm.outputs['Color'], target=target)
    return mat


def image_material(name, base_img, orm_img, normal_img=None):
    """The runtime material: base colour, ORM (R occlusion, G roughness, B metalness) and an optional tangent normal map."""
    mat = bpy.data.materials.new(name)
    nodes, links = _nodes(mat)
    bsdf = next(n for n in nodes if n.type == 'BSDF_PRINCIPLED'); out = next(n for n in nodes if n.type == 'OUTPUT_MATERIAL')
    tb = nodes.new('ShaderNodeTexImage'); tb.image = base_img
    to = nodes.new('ShaderNodeTexImage'); to.image = orm_img
    sep = nodes.new('ShaderNodeSeparateColor')
    links.new(tb.outputs['Color'], bsdf.inputs['Base Color']); links.new(to.outputs['Color'], sep.inputs['Color'])
    links.new(sep.outputs['Green'], bsdf.inputs['Roughness']); links.new(sep.outputs['Blue'], bsdf.inputs['Metallic'])
    if normal_img is not None:
        tn = nodes.new('ShaderNodeTexImage'); tn.image = normal_img
        nm = nodes.new('ShaderNodeNormalMap'); links.new(tn.outputs['Color'], nm.inputs['Color'])
        links.new(nm.outputs['Normal'], bsdf.inputs['Normal'])
    emit = nodes.new('ShaderNodeEmission')
    target = nodes.new('ShaderNodeTexImage'); target.name = 'BAKE_TARGET'
    MATS[name] = dict(mat=mat, out=out, bsdf=bsdf, emit=emit, color=tb.outputs['Color'], orm=to.outputs['Color'], target=target)
    mat.use_backface_culling = True
    return mat


def set_channel(mat, channel):
    """Route a material's output for the next bake: 'base' / 'orm' as emission, 'shade' = the BSDF (normal and AO bakes)."""
    m = MATS[mat.name]; links = mat.node_tree.links
    for l in list(m['out'].inputs['Surface'].links): links.remove(l)
    for l in list(m['emit'].inputs['Color'].links): links.remove(l)
    if channel == 'shade':
        links.new(m['bsdf'].outputs['BSDF'], m['out'].inputs['Surface'])
    else:
        links.new(m['color'] if channel == 'base' else m['orm'], m['emit'].inputs['Color'])
        links.new(m['emit'].outputs['Emission'], m['out'].inputs['Surface'])


def math_node(nodes, links, op, a, b=None, clamp=False):
    n = nodes.new('ShaderNodeMath'); n.operation = op; n.use_clamp = clamp
    for i, v in enumerate((a, b)):
        if v is None: continue
        if isinstance(v, (int, float)): n.inputs[i].default_value = v
        else: links.new(v, n.inputs[i])
    return n.outputs[0]


def mix_rgb(nodes, links, fac, a, b, blend='MIX'):
    n = nodes.new('ShaderNodeMix'); n.data_type = 'RGBA'; n.blend_type = blend
    if isinstance(fac, (int, float)): n.inputs['Factor'].default_value = fac
    else: links.new(fac, n.inputs['Factor'])
    for sock, v in ((n.inputs[6], a), (n.inputs[7], b)):
        if isinstance(v, tuple): sock.default_value = (*v, 1.0)
        else: links.new(v, sock)
    return n.outputs[2]


def mapped(nodes, links, coord, scale, offset=(0, 0, 0)):
    m = nodes.new('ShaderNodeMapping'); m.inputs['Scale'].default_value = scale; m.inputs['Location'].default_value = offset
    links.new(coord, m.inputs['Vector']); return m.outputs['Vector']


def noise(nodes, links, vec, scale, detail=4.0, rough=0.55, dim=None):
    n = nodes.new('ShaderNodeTexNoise'); n.inputs['Scale'].default_value = scale; n.inputs['Detail'].default_value = detail
    n.inputs['Roughness'].default_value = rough
    links.new(vec, n.inputs['Vector']); return n.outputs['Fac']


def ramp(nodes, links, fac, stops):
    r = nodes.new('ShaderNodeValToRGB'); el = r.color_ramp.elements
    el[0].position, el[0].color = stops[0][0], (*stops[0][1], 1); el[1].position, el[1].color = stops[-1][0], (*stops[-1][1], 1)
    for pos, col in stops[1:-1]:
        e = el.new(pos); e.color = (*col, 1)
    links.new(fac, r.inputs['Fac']); return r.outputs['Color']


def smooth(nodes, links, a, b, x):
    """smoothstep(a, b, x) with a Map Range node."""
    n = nodes.new('ShaderNodeMapRange'); n.interpolation_type = 'SMOOTHSTEP'; n.clamp = True
    n.inputs['From Min'].default_value = a; n.inputs['From Max'].default_value = b
    links.new(x, n.inputs['Value']); return n.outputs['Result']


def value(nodes, v):
    n = nodes.new('ShaderNodeValue'); n.outputs[0].default_value = v; return n.outputs[0]


# Steel along the blade axis (Blender -Y = game -Z): brushed satin lines run lengthwise, so stretch noise across them.
def steel(base=(0.56, 0.57, 0.58), rough=0.30, metal=0.82, brush=1.0, stone=0.0):
    def build(nodes, links, coord):
        lines = noise(nodes, links, mapped(nodes, links, coord, (900, 6, 900)), 1.0, 2.0, 0.4)
        blot = noise(nodes, links, coord, 70.0, 6.0, 0.6)
        var = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', lines, 0.6 * brush),
                        math_node(nodes, links, 'MULTIPLY', blot, 0.4 + stone))
        col = ramp(nodes, links, var, [(0.25, tuple(c * 0.86 for c in base)), (0.75, tuple(min(1, c * 1.08) for c in base))])
        r = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', var, 0.16 + 0.2 * stone), rough - 0.08)
        return dict(color=col, rough=r, metal=value(nodes, metal), bump=math_node(nodes, links, 'MULTIPLY', var, 0.3 + stone),
                    bump_distance=0.00012)
    return build


def g10(base=(0.030, 0.036, 0.026), alt=(0.052, 0.058, 0.040)):
    """Layered glass-fibre laminate scales: faint wavy layers plus a fine stipple you feel in the hand."""
    def build(nodes, links, coord):
        w = nodes.new('ShaderNodeTexWave'); w.wave_type = 'BANDS'; w.bands_direction = 'Z'
        w.inputs['Scale'].default_value = 90.0; w.inputs['Distortion'].default_value = 6.0; w.inputs['Detail'].default_value = 3
        links.new(coord, w.inputs['Vector'])
        layers = w.outputs['Fac']
        vor = nodes.new('ShaderNodeTexVoronoi'); vor.inputs['Scale'].default_value = 900.0; links.new(coord, vor.inputs['Vector'])
        stip = vor.outputs['Distance']
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', layers, 0.7), base, alt)
        r = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', stip, 0.25), 0.50)
        return dict(color=col, rough=r, metal=value(nodes, 0.0), bump=stip, bump_distance=0.00025)
    return build


def plain(base, rough, metal, bump_scale=0.0):
    def build(nodes, links, coord):
        n = noise(nodes, links, coord, 400.0, 3.0, 0.5)
        col = ramp(nodes, links, n, [(0.3, tuple(c * 0.9 for c in base)), (0.7, base)])
        return dict(color=col, rough=math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', n, 0.1), rough - 0.05),
                    metal=value(nodes, metal), bump=n if bump_scale else None, bump_distance=bump_scale or 0.0001)
    return build


def ash_wood(lacquer=0.38):
    """Turned ash: pale wood, dark growth-ring lines running lengthwise, flecks, lacquer, scuffs on the barrel."""
    def build(nodes, links, coord):
        # grain: bands across the bat (Blender X/Z) that run along its length (Blender Y), warped by low-frequency noise
        warp = noise(nodes, links, mapped(nodes, links, coord, (6, 0.6, 6)), 1.0, 3.0, 0.5)
        wv = nodes.new('ShaderNodeTexWave'); wv.wave_type = 'RINGS'; wv.rings_direction = 'Y'
        wv.inputs['Scale'].default_value = 140.0; wv.inputs['Distortion'].default_value = 9.0; wv.inputs['Detail'].default_value = 4
        wv.inputs['Detail Scale'].default_value = 1.5
        vec = mapped(nodes, links, coord, (1.0, 0.05, 1.0), (0.31, 0.0, -0.17))
        add = nodes.new('ShaderNodeVectorMath'); add.operation = 'ADD'; links.new(vec, add.inputs[0])
        cw = nodes.new('ShaderNodeCombineXYZ'); links.new(warp, cw.inputs['X']); links.new(warp, cw.inputs['Z'])
        sc = nodes.new('ShaderNodeVectorMath'); sc.operation = 'SCALE'; sc.inputs['Scale'].default_value = 0.02
        links.new(cw.outputs[0], sc.inputs[0]); links.new(sc.outputs[0], add.inputs[1])
        links.new(add.outputs[0], wv.inputs['Vector'])
        grain = ramp(nodes, links, wv.outputs['Fac'], [(0.0, (0.0, 0, 0)), (0.62, (0.0, 0, 0)), (0.86, (1.0, 1, 1)), (1.0, (0.6, .6, .6))])
        gsep = nodes.new('ShaderNodeSeparateColor'); links.new(grain, gsep.inputs['Color']); g = gsep.outputs['Red']
        fleck = noise(nodes, links, mapped(nodes, links, coord, (300, 25, 300)), 1.0, 2.0, 0.5)
        fl = math_node(nodes, links, 'GREATER_THAN', fleck, 0.68)
        light, dark = (0.52, 0.36, 0.20), (0.27, 0.16, 0.075)
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', g, 0.75), light, dark)
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', fl, 0.35), col, (0.35, 0.22, 0.11))
        # scuffs and ball marks only on the barrel (Blender -Y beyond 0.5 m from the knob)
        sep = nodes.new('ShaderNodeSeparateXYZ'); links.new(coord, sep.inputs['Vector'])
        barrel = smooth(nodes, links, 0.48, 0.62, sep.outputs['Y'])     # Blender +Y = distance from the knob
        vor = nodes.new('ShaderNodeTexVoronoi'); vor.inputs['Scale'].default_value = 34.0; links.new(coord, vor.inputs['Vector'])
        marks = math_node(nodes, links, 'LESS_THAN', vor.outputs['Distance'], 0.10)
        scuff = noise(nodes, links, mapped(nodes, links, coord, (60, 12, 60)), 1.0, 5.0, 0.7)
        sc_m = math_node(nodes, links, 'GREATER_THAN', scuff, 0.64)
        wear = math_node(nodes, links, 'MULTIPLY', barrel, math_node(nodes, links, 'MAXIMUM', math_node(nodes, links, 'MULTIPLY', marks, 0.6), sc_m))
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', wear, 0.45), col, (0.40, 0.33, 0.25))
        r = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', wear, 0.30), lacquer)
        r = math_node(nodes, links, 'ADD', r, math_node(nodes, links, 'MULTIPLY', g, 0.06))
        bump = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', g, -0.35), math_node(nodes, links, 'MULTIPLY', wear, -0.6))
        return dict(color=col, rough=r, metal=value(nodes, 0.0), bump=bump, bump_distance=0.00035)
    return build


def grip_tape(z0, z1, turns, base=(0.022, 0.022, 0.024)):
    """Cloth/rubber grip tape wound in a spiral: the overlap ridge and a woven micro texture are bump + colour."""
    def build(nodes, links, coord):
        sep = nodes.new('ShaderNodeSeparateXYZ'); links.new(coord, sep.inputs['Vector'])
        ang = math_node(nodes, links, 'ARCTAN2', sep.outputs['Z'], sep.outputs['X'])
        # phase = turns * (axial position) + angle / 2pi ; the tape edge is where frac(phase) ~ 0
        axial = math_node(nodes, links, 'MULTIPLY', sep.outputs['Y'], -turns / max(z1 - z0, 1e-6))
        ph = math_node(nodes, links, 'ADD', axial, math_node(nodes, links, 'DIVIDE', ang, 2 * math.pi))
        fr = math_node(nodes, links, 'FRACT', ph)
        ridge = smooth(nodes, links, 0.0, 0.12, fr)
        weave = noise(nodes, links, mapped(nodes, links, coord, (2500, 2500, 2500)), 1.0, 1.0, 0.5)
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', weave, 0.5), base, tuple(c * 1.9 for c in base))
        h = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', ridge, 0.8), math_node(nodes, links, 'MULTIPLY', weave, 0.25))
        return dict(color=col, rough=math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', weave, 0.1), 0.82),
                    metal=value(nodes, 0.0), bump=h, bump_distance=0.0006)
    return build


def enamel(color, chip=0.22):
    """Brush-on enamel over steel: chipped to bare metal on the high spots, slightly orange-peeled."""
    def build(nodes, links, coord):
        n = noise(nodes, links, coord, 55.0, 6.0, 0.62)
        chips = smooth(nodes, links, 1.0 - chip - 0.03, 1.0 - chip + 0.03, n)
        peel = noise(nodes, links, coord, 900.0, 2.0, 0.5)
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', peel, 0.12), color, tuple(c * 0.75 for c in color))
        col = mix_rgb(nodes, links, chips, col, (0.50, 0.50, 0.51))
        r = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', chips, 0.18), 0.34)
        return dict(color=col, rough=r, metal=math_node(nodes, links, 'MULTIPLY', chips, 0.78),
                    bump=math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', chips, -1.0), math_node(nodes, links, 'MULTIPLY', peel, 0.15)),
                    bump_distance=0.0003)
    return build


def forged(base=(0.48, 0.48, 0.49)):
    """Drop-forged tool steel: bright worn metal with patches of dark mill scale."""
    def build(nodes, links, coord):
        n = noise(nodes, links, coord, 38.0, 5.0, 0.6)
        scale = smooth(nodes, links, 0.45, 0.6, n)
        fine = noise(nodes, links, coord, 600.0, 3.0, 0.5)
        col = mix_rgb(nodes, links, scale, base, (0.075, 0.07, 0.065))
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', fine, 0.2), col, tuple(c * 0.8 for c in base))
        return dict(color=col, rough=math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', scale, 0.25), 0.36),
                    metal=math_node(nodes, links, 'SUBTRACT', 0.80, math_node(nodes, links, 'MULTIPLY', scale, 0.5)),
                    bump=math_node(nodes, links, 'ADD', scale, math_node(nodes, links, 'MULTIPLY', fine, 0.3)), bump_distance=0.0002)
    return build


def galvanised(base=(0.60, 0.61, 0.60)):
    """Hot-dip galvanised pipe: spangle crystals that vary in brightness and gloss, a few white-rust specks."""
    def build(nodes, links, coord):
        vor = nodes.new('ShaderNodeTexVoronoi'); vor.inputs['Scale'].default_value = 110.0; links.new(coord, vor.inputs['Vector'])
        sp = nodes.new('ShaderNodeSeparateColor'); links.new(vor.outputs['Color'], sp.inputs['Color']); cell = sp.outputs['Red']
        rust = noise(nodes, links, coord, 160.0, 4.0, 0.6)
        specks = smooth(nodes, links, 0.70, 0.74, rust)
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', cell, 0.5), tuple(c * 0.86 for c in base), base)
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', specks, 0.8), col, (0.78, 0.78, 0.74))
        r = math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', cell, 0.18), 0.26)
        r = math_node(nodes, links, 'ADD', r, math_node(nodes, links, 'MULTIPLY', specks, 0.4))
        return dict(color=col, rough=r, metal=math_node(nodes, links, 'SUBTRACT', 0.80, math_node(nodes, links, 'MULTIPLY', specks, 0.7)),
                    bump=math_node(nodes, links, 'ADD', math_node(nodes, links, 'MULTIPLY', cell, 0.2), specks), bump_distance=0.00015)
    return build


def cloth_tape(base=(0.026, 0.026, 0.028)):
    """Black cloth friction tape: woven texture, grime, shinier where hands polish it."""
    def build(nodes, links, coord):
        weave = noise(nodes, links, mapped(nodes, links, coord, (2200, 2200, 2200)), 1.0, 1.0, 0.5)
        grime = noise(nodes, links, coord, 45.0, 4.0, 0.6)
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', weave, 0.5), base, tuple(c * 1.8 for c in base))
        col = mix_rgb(nodes, links, math_node(nodes, links, 'MULTIPLY', grime, 0.3), col, (0.06, 0.055, 0.045))
        r = math_node(nodes, links, 'SUBTRACT', 0.88, math_node(nodes, links, 'MULTIPLY', grime, 0.25))
        return dict(color=col, rough=r, metal=value(nodes, 0.0), bump=weave, bump_distance=0.0003)
    return build


# ----------------------------------------------------------------------------------------------------- geometry
def mesh_object(name, verts, faces, mat, smooth_angle=35, mat_index=None, extra_mats=()):
    me = bpy.data.meshes.new(name); me.from_pydata([B(v) for v in verts], [], faces); me.update()
    ob = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(ob)
    me.materials.append(mat)
    for m in extra_mats: me.materials.append(m)
    if mat_index is not None:
        me.polygons.foreach_set('material_index', mat_index)
    me.validate(clean_customdata=False)
    try: me.shade_smooth()
    except Exception: me.polygons.foreach_set('use_smooth', [True] * len(me.polygons))
    try: me.set_sharp_from_angle(angle=math.radians(smooth_angle))
    except Exception as e: log('set_sharp_from_angle', e)
    return ob


def chaikin(points, iterations=2, closed=True):
    pts = list(points)
    for _ in range(iterations):
        out = []
        n = len(pts)
        rng = range(n) if closed else range(n - 1)
        if not closed: out.append(pts[0])
        for i in rng:
            a, b = pts[i], pts[(i + 1) % n]
            out.append(tuple(a[k] * .75 + b[k] * .25 for k in range(2)))
            out.append(tuple(a[k] * .25 + b[k] * .75 for k in range(2)))
        if not closed: out.append(pts[-1])
        pts = out
    return pts


def extrude_outline(name, outline_zy, x0, x1, mat, bevel=0.0, segments=3):
    """A flat part: a closed (z, y) outline extruded from x0 to x1, edges rounded by a bevel modifier."""
    n = len(outline_zy)
    verts = [(x0, y, z) for z, y in outline_zy] + [(x1, y, z) for z, y in outline_zy]
    faces = [tuple(range(n - 1, -1, -1)), tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
    ob = mesh_object(name, verts, faces, mat, smooth_angle=50)
    me = ob.data
    # consistent outward normals whatever the outline winding
    import bmesh
    bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(me); bm.free()
    if bevel > 0:
        mod = ob.modifiers.new('round', 'BEVEL'); mod.width = bevel; mod.segments = segments; mod.limit_method = 'ANGLE'
        mod.angle_limit = math.radians(30); mod.harden_normals = False
        apply_modifiers(ob)
    return ob


def lathe(name, profile, mat, segments=48, axis_z0=0.0):
    """Surface of revolution about the game Z axis: profile = [(z, r)], r = 0 at a closed end."""
    verts, faces, rings = [], [], []
    for z, r in profile:
        if r <= 1e-6:
            rings.append([len(verts)]); verts.append((0.0, 0.0, z)); continue
        ring = []
        for j in range(segments):
            a = 2 * math.pi * j / segments
            ring.append(len(verts)); verts.append((r * math.cos(a), r * math.sin(a), z))
        rings.append(ring)
    for a, b in zip(rings, rings[1:]):
        if len(a) == 1 and len(b) == 1: continue
        if len(a) == 1:
            faces += [(a[0], b[(j + 1) % segments], b[j]) for j in range(segments)]
        elif len(b) == 1:
            faces += [(a[j], a[(j + 1) % segments], b[0]) for j in range(segments)]
        else:
            faces += [(a[j], a[(j + 1) % segments], b[(j + 1) % segments], b[j]) for j in range(segments)]
    ob = mesh_object(name, verts, faces, mat, smooth_angle=60)
    import bmesh
    bm = bmesh.new(); bm.from_mesh(ob.data); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(ob.data); bm.free()
    return ob


def cylinder_x(name, center, radius, x0, x1, mat, segments=20):
    verts, faces = [], []
    cz, cy = center
    for x in (x0, x1):
        for j in range(segments):
            a = 2 * math.pi * j / segments
            verts.append((x, cy + radius * math.sin(a), cz + radius * math.cos(a)))
    n = segments
    faces.append(tuple(range(n - 1, -1, -1))); faces.append(tuple(range(n, 2 * n)))
    faces += [(j, (j + 1) % n, n + (j + 1) % n, n + j) for j in range(n)]
    ob = mesh_object(name, verts, faces, mat, smooth_angle=40)
    import bmesh
    bm = bmesh.new(); bm.from_mesh(ob.data); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(ob.data); bm.free()
    mod = ob.modifiers.new('round', 'BEVEL'); mod.width = radius * 0.25; mod.segments = 2; mod.limit_method = 'ANGLE'
    apply_modifiers(ob)
    return ob


def apply_modifiers(ob):
    for o in bpy.context.scene.objects: o.select_set(False)
    ob.select_set(True); bpy.context.view_layer.objects.active = ob
    for m in list(ob.modifiers): bpy.ops.object.modifier_apply(modifier=m.name)


# ----------------------------------------------------------------------------------------------------- designs
def design_shear():
    """Shear Field Knife v2: a drop-point full-tang field knife, 277 mm overall, 158 mm blade, 4 mm stock.
    Flat-ground satin blade with a polished secondary edge bevel and distal taper; a steel finger guard formed from the
    tang; contoured laminate scales with rounded edges, two stainless pins and a lanyard tube. Handle centre at z = 0."""
    m_flat = proc_material('shear_flat', steel(base=(0.50, 0.51, 0.52), rough=0.42, brush=0.5, stone=0.35))
    m_grind = proc_material('shear_grind', steel(base=(0.60, 0.61, 0.62), rough=0.28, brush=1.0))
    m_edge = proc_material('shear_edge', steel(base=(0.70, 0.71, 0.72), rough=0.16, brush=0.4))
    m_tang = proc_material('shear_tang', steel(base=(0.10, 0.10, 0.105), rough=0.55, metal=0.55, brush=0.2, stone=0.5))
    m_scale = proc_material('shear_scale', g10())
    m_pin = proc_material('shear_pin', steel(base=(0.66, 0.66, 0.66), rough=0.2, brush=0.1))
    m_tube = proc_material('shear_tube', plain((0.08, 0.08, 0.085), 0.35, 0.6))
    Z0, ZT = -0.059, -0.217                         # blade root (front of the guard) and tip
    LB = Z0 - ZT

    def spine(s): return 0.0200 - 0.0180 * max(0.0, (s - 0.52) / 0.48) ** 1.75
    def edge(s): return -0.0120 + 0.0140 * max(0.0, (s - 0.58) / 0.42) ** 2.1
    def thick(s): return max(0.0040 * (1 - 0.45 * s) * (1 - max(0.0, (s - 0.82) / 0.18) ** 1.5), 0.0003)

    n = 64
    ss = [(i / n) ** 0.85 for i in range(n)]       # denser stations toward the root's plunge line
    verts, faces, mats = [], [], []
    rings = []
    for s in ss:
        z = Z0 - LB * s; ys, ye = spine(s), edge(s); h = thick(s) / 2
        plunge = sstep(0.02, 0.09, s)              # the grind fades out into the full-thickness ricasso
        gap = ys - ye
        # grind line: 70% up the blade once past the plunge; never above the spine shoulder, never below the edge bevel
        yg = ye + max((0.02 + 0.68 * plunge) * gap, min(0.0025, 0.45 * gap))
        eb = min(0.0012, 0.35 * gap)
        shoulder = ys - min(0.0006, 0.2 * gap)
        ring_pts = [(0.0, ys), (h * 0.8, ys), (h, shoulder), (h, yg),
                    (0.00028 * (1 - 0.6 * s), ye + eb), (0.0, ye),
                    (-0.00028 * (1 - 0.6 * s), ye + eb), (-h, yg), (-h, shoulder), (-h * 0.8, ys)]
        ring = []
        for x, y in ring_pts:
            ring.append(len(verts)); verts.append((x, y, z))
        rings.append(ring)
    tip = len(verts); verts.append((0.0, 0.002, ZT))
    # material per band: 0..2 spine/flat, 3 grind (3->4 and 6->7), 4 edge (4->5, 5->6)
    band_mat = [0, 0, 0, 1, 2, 2, 1, 0, 0, 0]
    for a, b in zip(rings, rings[1:]):
        for j in range(10):
            k = (j + 1) % 10
            faces.append((a[j], a[k], b[k], b[j])); mats.append(band_mat[j])
    last = rings[-1]
    for j in range(10):
        faces.append((last[j], last[(j + 1) % 10], tip)); mats.append(band_mat[j])
    faces.append(tuple(rings[0][::-1])); mats.append(0)
    blade = mesh_object('Blade', verts, faces, m_flat, smooth_angle=28, mat_index=mats, extra_mats=(m_grind, m_edge))

    # Handle: one outline (z, y) for the full tang with an integral finger guard; Chaikin-rounded.
    handle = chaikin([(-0.060, 0.0205), (-0.052, 0.0190), (-0.030, 0.0172), (0.000, 0.0180), (0.030, 0.0198), (0.050, 0.0192),
                      (0.0590, 0.0145), (0.0612, 0.0040), (0.0600, -0.0070), (0.0540, -0.0150), (0.0400, -0.0185),
                      (0.0250, -0.0170), (0.0120, -0.0185), (-0.0020, -0.0168), (-0.0160, -0.0182), (-0.0330, -0.0170),
                      (-0.0450, -0.0175), (-0.0520, -0.0225), (-0.0560, -0.0290), (-0.0605, -0.0285), (-0.0618, -0.0200),
                      (-0.0610, -0.0120)], 2)
    extrude_outline('Tang', handle, -0.0020, 0.0020, m_tang, bevel=0.0006, segments=2)
    scale = chaikin([(-0.047, 0.0172), (-0.030, 0.0165), (0.000, 0.0173), (0.030, 0.0190), (0.049, 0.0184), (0.0575, 0.0140),
                     (0.0597, 0.0040), (0.0585, -0.0062), (0.0528, -0.0140), (0.0400, -0.0175), (0.0250, -0.0160),
                     (0.0120, -0.0176), (-0.0020, -0.0160), (-0.0160, -0.0174), (-0.0330, -0.0162), (-0.0440, -0.0165),
                     (-0.0485, -0.0110), (-0.0490, 0.0080)], 2)
    for side in (-1, 1):
        x0, x1 = (0.0019, 0.0089) if side > 0 else (-0.0089, -0.0019)
        extrude_outline('Scale', scale, x0, x1, m_scale, bevel=0.0026, segments=4)
        for z in (-0.031, 0.029):
            cylinder_x('Pin', (z, 0.001), 0.0026, x0 if side < 0 else 0.0080, 0.0091 if side > 0 else -0.0080, m_pin, 18)
    cylinder_x('Lanyard_tube', (0.051, 0.0035), 0.0034, -0.0092, 0.0092, m_tube, 20)
    return dict(ray=0.0016, extrusion=0.0006, low_tris=1100, lod2_tris=460)


def design_bat():
    """Ash Bat v2: a turned 840 mm ash bat (knob at z = 0, barrel toward -Z), lacquered, with spiral cloth grip tape over the
    handle and scuffs and ball marks on the barrel's sweet spot. The profile follows designs/bat.py (same sockets)."""
    WOOD = [(0.000, 0.0), (0.0008, 0.0100), (0.003, 0.0165), (0.007, 0.0198), (0.012, 0.0210), (0.019, 0.0211), (0.025, 0.0198),
            (0.031, 0.0168), (0.036, 0.0140), (0.042, 0.0127), (0.060, 0.0124), (0.150, 0.0132), (0.270, 0.0148),
            (0.300, 0.0175), (0.340, 0.0215), (0.390, 0.0255), (0.450, 0.0295), (0.510, 0.0322), (0.570, 0.0332),
            (0.680, 0.0335), (0.760, 0.0330), (0.800, 0.0312), (0.822, 0.0280), (0.833, 0.0230), (0.838, 0.0160),
            (0.8395, 0.0080), (0.840, 0.0)]
    T0, T1 = 0.048, 0.262

    def rad(d):
        for (a, ra), (b, rb) in zip(WOOD, WOOD[1:]):
            if a <= d <= b: return ra + (rb - ra) * (d - a) / max(b - a, 1e-9)
        return 0.0

    # resample the profile into ~140 rings with cosine smoothing between the control points
    ds = sorted(set([d for d, _ in WOOD] + [round(i / 100 * 0.84, 5) for i in range(101)]))
    m_wood = proc_material('bat_wood', ash_wood())
    m_tape = proc_material('bat_tape', grip_tape(T0, T1, turns=11))
    wood = [(-d, rad(d)) for d in ds if not (T0 + 0.004 < d < T1 - 0.004)]
    lathe('Wood', wood, m_wood, segments=40)
    tape = [(-T0, 0.0)] + [(-d, rad(d) + 0.0011) for d in np.linspace(T0, T1, 36)] + [(-T1, 0.0)]
    tape[1] = (-T0, rad(T0) + 0.0004); tape[-2] = (-T1, rad(T1) + 0.0004)
    lathe('Tape', tape, m_tape, segments=32)
    for d in (T0, T1):
        lathe('Tape_end', [(-d + 0.0035, 0.0), (-d + 0.0035, rad(d) + 0.0012), (-d + 0.0025, rad(d) + 0.0019),
                           (-d - 0.0025, rad(d) + 0.0019), (-d - 0.0035, rad(d) + 0.0012), (-d - 0.0035, 0.0)], m_tape, segments=32)
    return dict(ray=0.004, extrusion=0.0015, low_tris=850, lod2_tris=260)


GEOMETRY = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', '..', 'src', 'weapons', 'props')


def design_from_glb(wid, roles):
    """Re-surface an existing library design: import its geometry GLB (role materials, W1 frame, written by the retired
    W2 design under src/weapons/props/<id>_geometry.glb), drop the empties and give every role a procedural material."""
    path = os.path.abspath(os.path.join(GEOMETRY, f'{wid}_geometry.glb'))
    bpy.ops.import_scene.gltf(filepath=path)
    built = {role: proc_material(f'{wid}_{role}', make) for role, make in roles.items()}
    for ob in list(bpy.context.scene.objects):
        if ob.type != 'MESH':
            continue
        mw = ob.matrix_world.copy(); ob.parent = None; ob.data.transform(mw); ob.matrix_world = Matrix.Identity(4)
        for slot in ob.material_slots:
            key = slot.material.name.split('.')[0] if slot.material else ''
            if key not in built:
                raise SystemExit(f'{wid}: geometry material {key!r} has no role in {sorted(built)}')
            slot.material = built[key]
    for ob in list(bpy.context.scene.objects):
        if ob.type != 'MESH':
            bpy.data.objects.remove(ob, do_unlink=True)


def design_crowbar():
    """Pry Bar v2: the W2 hex-bar geometry, now chipped red enamel on the shaft and forged steel with mill scale on the ends."""
    design_from_glb('crowbar', {'Paint_ivory': enamel((0.30, 0.035, 0.025)), 'Steel_machined': forged(), 'Steel_bead_blast': forged()})
    return dict(ray=0.003, extrusion=0.001, low_tris=700, lod2_tris=200)


def design_pipe():
    """Steel Pipe v2: the W2 pipe and elbow geometry, now galvanised with spangle and white-rust specks and black cloth tape."""
    design_from_glb('pipe', {'Steel_bead_blast': galvanised(), 'Steel_machined': galvanised((0.52, 0.53, 0.52)), 'Paint_ivory': cloth_tape()})
    return dict(ray=0.003, extrusion=0.001, low_tris=1000, lod2_tris=280)


DESIGNS = {'shear': design_shear, 'bat': design_bat, 'crowbar': design_crowbar, 'pipe': design_pipe}


# ----------------------------------------------------------------------------------------------------- baking
def float_image(name, size):
    img = bpy.data.images.new(name, size, size, alpha=False, float_buffer=True)
    img.colorspace_settings.name = 'Non-Color'
    return img


def pixels(img):
    a = np.empty(img.size[0] * img.size[1] * 4, np.float32); img.pixels.foreach_get(a)
    return a.reshape(img.size[1], img.size[0], 4)[..., :3].copy()


def to_srgb(c):
    c = np.clip(c, 0, 1); return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def byte_image(name, arr, srgb, path):
    h, w = arr.shape[:2]
    img = bpy.data.images.new(name, w, h, alpha=False)
    img.colorspace_settings.name = 'sRGB' if srgb else 'Non-Color'
    img.pixels.foreach_set(np.concatenate([np.clip(arr, 0, 1), np.ones((h, w, 1), np.float32)], 2).astype(np.float32).ravel())
    img.filepath_raw = path; img.file_format = 'PNG'; img.save(); img.pack()
    return img


def select_only(*obs, active=None):
    for o in bpy.context.scene.objects: o.select_set(False)
    for o in obs: o.select_set(True)
    bpy.context.view_layer.objects.active = active or obs[-1]


def smart_uv(ob, margin=0.004):
    select_only(ob)
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=margin, area_weight=0.0, scale_to_bounds=False)
    bpy.ops.object.mode_set(mode='OBJECT')


def bake(kind, target_ob, img, source_ob=None, ray=0.003, extrusion=0.001, samples=8):
    """Bake into img through the BAKE_TARGET node of every material on target_ob."""
    for slot in target_ob.material_slots:
        m = MATS[slot.material.name]; m['target'].image = img; slot.material.node_tree.nodes.active = m['target']
    sc = bpy.context.scene; sc.cycles.samples = samples; sc.render.bake.margin = 8
    if source_ob is not None:
        select_only(source_ob, target_ob, active=target_ob)
        bpy.ops.object.bake(type=kind, use_selected_to_active=True, cage_extrusion=extrusion, max_ray_distance=ray, margin=8,
                            normal_space='TANGENT', use_clear=True)
    else:
        select_only(target_ob)
        bpy.ops.object.bake(type=kind, use_selected_to_active=False, margin=8, normal_space='TANGENT', use_clear=True)
    return pixels(img)


def bake_set(target, source, size, prefix, normal=True, bake_ao=True, ray=0.003, extrusion=0.001):
    """base (linear), orm, normal from `source` materials (or target's own when source is None) -> numpy arrays."""
    src_obj = source or target
    for slot in src_obj.material_slots: set_channel(slot.material, 'base')
    base = bake('EMIT', target, float_image(prefix + '_b', size), source, ray, extrusion, samples=4)
    for slot in src_obj.material_slots: set_channel(slot.material, 'orm')
    orm = bake('EMIT', target, float_image(prefix + '_o', size), source, ray, extrusion, samples=4)
    for slot in src_obj.material_slots: set_channel(slot.material, 'shade')
    nrm = bake('NORMAL', target, float_image(prefix + '_n', size), source, ray, extrusion, samples=4) if normal else None
    if bake_ao:   # only on the procedural self-bake; LOD1/LOD2 inherit occlusion through the ORM transfer (R channel)
        orm[..., 0:1] = bake('AO', target, float_image(prefix + '_ao', size), None, ray, extrusion, samples=A.samples)[..., :1]
    return base, orm, nrm


def down(a, size):
    while a.shape[0] > size: a = a.reshape(a.shape[0] // 2, 2, a.shape[1] // 2, 2, -1).mean(axis=(1, 3))
    return a


def decimated_copy(ob, name, tris):
    c = ob.copy(); c.data = ob.data.copy(); c.name = name; bpy.context.scene.collection.objects.link(c)
    c.hide_render = False
    have = sum(len(p.vertices) - 2 for p in c.data.polygons)
    mod = c.modifiers.new('dec', 'DECIMATE'); mod.decimate_type = 'COLLAPSE'; mod.ratio = min(1.0, tris / max(have, 1))
    mod.use_collapse_triangulate = True
    apply_modifiers(c)
    for uv in list(c.data.uv_layers): c.data.uv_layers.remove(uv)
    c.data.uv_layers.new(name='UVMap')
    return c


def tri_count(ob): return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def export(ob, path):
    select_only(ob)
    kw = dict(filepath=path, export_format='GLB', use_selection=True, export_apply=True, export_yup=True, export_image_format='JPEG',
              export_texcoords=True, export_normals=True, export_materials='EXPORT', export_extras=False)
    try: bpy.ops.export_scene.gltf(**kw, export_image_quality=90)
    except TypeError: bpy.ops.export_scene.gltf(**kw)
    log('exported', path, os.path.getsize(path), 'bytes', tri_count(ob), 'tris')


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene; sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'
    pid = A.id
    cfg = DESIGNS[pid]()
    parts = [o for o in sc.objects if o.type == 'MESH']
    select_only(*parts, active=parts[0]); bpy.ops.object.join()
    high = bpy.context.view_layer.objects.active; high.name = pid + '_high'
    for uv in list(high.data.uv_layers): high.data.uv_layers.remove(uv)
    high.data.uv_layers.new(name='UVMap')
    smart_uv(high, 0.003)
    log('high tris', tri_count(high), 'materials', len(high.material_slots))
    geo = high.copy(); geo.data = high.data.copy(); geo.name = pid + '_bake_source'; sc.collection.objects.link(geo)
    geo.hide_render = True                          # must not shadow the AO bake of `high`, which it overlaps exactly

    # LOD0 atlas from the procedural materials (the source keeps them; `high` gets the single image material)
    base, orm, nrm = bake_set(high, None, A.tex, pid + '_hi')
    ao = orm[..., 0:1]
    base = base * (0.72 + 0.28 * ao)                # a little cavity darkening: three.js only applies AO to ambient light
    bi = byte_image(pid + '_basecolor', to_srgb(base), True, os.path.join(SRC, pid + '_basecolor.png'))
    oi = byte_image(pid + '_orm', orm, False, os.path.join(SRC, pid + '_orm.png'))
    ni = byte_image(pid + '_normal', nrm, False, os.path.join(SRC, pid + '_normal.png'))
    mat0 = image_material(pid + '_mat', bi, oi, ni)
    high.data.materials.clear(); high.data.materials.append(mat0)

    # LOD1 and LOD2, baked from the LOD0 look (selected to active)
    low = decimated_copy(geo, pid + '_low', cfg['low_tris']); low.data.materials.clear()
    tmp1 = image_material(pid + '_low_tmp', bi, oi); low.data.materials.append(tmp1); smart_uv(low, 0.006)
    # Rays must cover the decimation error, or the texels whose ray misses stay black (seen on the first build of the pipe
    # tape and the knife's LOD2): LOD1 at least 8 mm / 3 mm cage, LOD2 at least 20 mm / 8 mm.
    lb, lo, ln = bake_set(low, high, A.low_tex, pid + '_lo', bake_ao=False, ray=max(cfg['ray'] * 3, 0.008),
                          extrusion=max(cfg['extrusion'] * 3, 0.003))
    lbi = byte_image(pid + '_low_basecolor', to_srgb(lb), True, os.path.join(SRC, pid + '_low_basecolor.png'))
    loi = byte_image(pid + '_low_orm', lo, False, os.path.join(SRC, pid + '_low_orm.png'))
    lni = byte_image(pid + '_low_normal', ln, False, os.path.join(SRC, pid + '_low_normal.png'))
    low.data.materials.clear(); low.data.materials.append(image_material(pid + '_low_mat', lbi, loi, lni))

    l2 = decimated_copy(geo, pid + '_lod2', cfg['lod2_tris']); l2.data.materials.clear()
    l2.data.materials.append(image_material(pid + '_lod2_tmp', bi, oi)); smart_uv(l2, 0.01)
    b2, o2, _ = bake_set(l2, high, A.lod2_tex, pid + '_l2', normal=False, bake_ao=False, ray=max(cfg['ray'] * 6, 0.02),
                         extrusion=max(cfg['extrusion'] * 6, 0.008))
    b2i = byte_image(pid + '_lod2_basecolor', to_srgb(b2), True, os.path.join(SRC, pid + '_lod2_basecolor.png'))
    o2i = byte_image(pid + '_lod2_orm', o2, False, os.path.join(SRC, pid + '_lod2_orm.png'))
    l2.data.materials.clear(); l2.data.materials.append(image_material(pid + '_lod2_mat', b2i, o2i))

    bpy.data.objects.remove(geo, do_unlink=True)
    for ob, suffix in ((high, 'high'), (low, 'low'), (l2, 'lod2')):
        export(ob, os.path.join(OUT, f'{pid}_{suffix}.glb'))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(SRC, pid + '.blend'), compress=True)
    log('DONE', pid)


main()
