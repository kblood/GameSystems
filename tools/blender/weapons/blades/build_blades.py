"""Build the library's one-handed blades with make_blade.py and write build/blades/blades.json.

    python tools/blender/weapons/blades/build_blades.py                    # every blade + blades.json
    python tools/blender/weapons/blades/build_blades.py --only saber,short_sword
    python tools/blender/weapons/blades/build_blades.py --manifest-only    # re-measure the GLBs only

Then convert them into the library (W1 axes, sockets, reports):

    C:/Tools/Blender/blender.exe -b --factory-startup -P scripts/bpy/weapons/build.py -- --only dagger,gladius,...
    node extensions/weapons/tools/collect-reports.mjs && node extensions/weapons/tools/manifest.mjs

Provenance: ported upstream from the owner's BladeArena project (tools/blender/make_weapons.py and the parry profiles in
src/sim/weapons.js, 2026-11) and generalised. Every blade is one headless Blender run of make_blade.py with the parameters
below. The generator frame (the BladeArena convention, kept unchanged): metres, origin = grip hold point, blade +Y, edges
+-X (single edge -> +X), flats +-Z, blade base / guard top at y = 0.10, one material and one draw call per LOD:
<id>_high.glb (8-12k tris, 1024 atlas), <id>_low.glb (~1k tris, 512 atlas + baked normal), <id>_lod2.glb (~300 tris, 256
atlas). tris and bounds in blades.json are measured from the exported GLBs, never typed in. Released CC0-1.0.

What changed from BladeArena:
- `short_sword` is a real short sword now (0.68 m blade). BladeArena's short_sword was a byte-for-byte alias of the
  arming sword (1.0 m), kept there only for old code; the library had shipped that duplicate under the Short Sword name.
- the parry profiles (BladeArena PARRY_DEFAULTS) and the duel balance overrides (BladeArena BALANCE) travel with each
  blade, so any game can read them from the shared catalog instead of BladeArena's sim code.
"""
import argparse, json, os, struct, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..', '..', '..', '..'))
OUT = os.environ.get('GS_BLADES_SRC') or os.path.join(ROOT, 'build', 'blades')
GEN = os.path.join(HERE, 'make_blade.py')
BLENDER = os.environ.get('BLENDER', r'C:\Tools\Blender\blender.exe')
GUARD_TOP = 0.10
# moderate metallic + brighter steel: three.js scenes without an environment map otherwise render metal near-black
LOOK = ['--metallic', '0.8', '--steel-bright', '1.1']

# Parry profile (BladeArena src/sim/weapons.js PARRY_DEFAULTS; seconds, multipliers, stamina 0..1):
#   window, speed, recovery, strength, skill, cost, vsCut, riposteWindow, riposteDamage, thrustParry ('beat' | 'low')
def parry(window, speed, recovery, strength, skill, cost, vs_cut, riposte_window, riposte_damage, thrust):
    return dict(window=window, speed=speed, recovery=recovery, strength=strength, skill=skill, cost=cost, vsCut=vs_cut,
                riposteWindow=riposte_window, riposteDamage=riposte_damage, thrustParry=thrust)

# gameplay numbers are relative to the arming sword (1.0). mass kg; balanceY = point of balance on the +Y axis (m from origin).
# duel = BladeArena's BALANCE overrides (one-on-one fencing tuning from its tools/weapon_balance.mjs), optional for games.
BLADES = [
    dict(id='dagger', name='Dagger', mass=0.40, balanceY=0.085, damageScale=0.55, speedScale=1.45, thrustScale=1.20, cutScale=0.60,
         parry=parry(0.26, 1.35, 0.26, 0.75, 1.25, 0.22, 0.85, 0.70, 1.35, 'beat'),
         duel=dict(damageScale=0.98, cutScale=0.85, aiTempo=1.15, aiSpacing=-0.1),
         args=['--blade-length', '0.30', '--blade-width', '0.034', '--blade-thickness', '0.008', '--profile', 'diamond', '--fuller', '0',
               '--taper', '0.55', '--point-length', '0.30', '--point-curve', '1.15', '--guard', 'curved', '--guard-width', '0.105',
               '--guard-scale', '0.72', '--guard-curve', '0.010', '--grip-length', '0.10', '--grip-scale', '0.9', '--grip-wrap', 'wood',
               '--pommel', 'ball', '--pommel-scale', '0.85', '--ferrule-metal', 'steel', '--seed', '11']),
    dict(id='gladius', name='Gladius', mass=0.80, balanceY=0.165, damageScale=0.85, speedScale=1.20, thrustScale=1.25, cutScale=0.85,
         parry=parry(0.22, 1.15, 0.32, 0.95, 1.05, 0.26, 1.00, 0.60, 1.25, 'beat'),
         duel=dict(damageScale=0.95, aiTempo=1.1),
         args=['--guard', 'gladius', '--blade-length', '0.55', '--blade-width', '0.052', '--taper', '0.97', '--point-length', '0.20',
               '--point-curve', '1.25', '--grip-length', '0.095', '--seed', '7']),
    # New in the library: a real short sword (a cut-and-thrust side sword of ~68 cm), not the arming sword under another name.
    dict(id='short_sword', name='Short Sword', mass=0.90, balanceY=0.17, damageScale=0.92, speedScale=1.10, thrustScale=1.10, cutScale=0.95,
         parry=parry(0.21, 1.08, 0.33, 0.92, 1.05, 0.26, 1.00, 0.58, 1.22, 'beat'),
         duel=None,
         args=['--blade-length', '0.68', '--blade-width', '0.050', '--blade-thickness', '0.0078', '--profile', 'lenticular', '--fuller', '1',
               '--fuller-end', '0.55', '--fuller-width', '0.30', '--taper', '0.70', '--point-length', '0.18', '--point-curve', '1.35',
               '--guard', 'straight', '--guard-width', '0.165', '--guard-scale', '0.95', '--grip-length', '0.112', '--grip-wrap', 'cord',
               '--pommel', 'wheel', '--pommel-scale', '0.92', '--ferrule-metal', 'brass', '--seed', '17']),
    dict(id='arming_sword', name='Arming Sword', mass=1.10, balanceY=0.22, damageScale=1.0, speedScale=1.0, thrustScale=1.0, cutScale=1.0,
         parry=parry(0.20, 1.00, 0.36, 1.00, 1.00, 0.28, 1.00, 0.55, 1.20, 'low'),
         duel=None,
         args=[]),   # the generator defaults (BladeArena's original short_sword geometry)
    dict(id='longsword', name='Longsword', mass=1.40, balanceY=0.20, damageScale=1.12, speedScale=0.90, thrustScale=1.10, cutScale=1.05,
         parry=parry(0.18, 0.92, 0.42, 1.30, 0.95, 0.32, 1.00, 0.50, 1.20, 'low'),
         duel=None,
         args=['--blade-length', '0.90', '--blade-width', '0.050', '--blade-thickness', '0.0075', '--profile', 'diamond', '--fuller', '1',
               '--fuller-end', '0.38', '--fuller-width', '0.28', '--taper', '0.42', '--point-length', '0.16', '--point-curve', '1.25',
               '--guard', 'curved', '--guard-width', '0.25', '--guard-curve', '0.030', '--guard-scale', '1.05', '--grip-length', '0.165',
               '--pommel', 'pear', '--ferrule-metal', 'steel', '--seed', '21']),
    dict(id='saber', name='Saber', mass=1.00, balanceY=0.24, damageScale=0.95, speedScale=1.10, thrustScale=0.80, cutScale=1.15,
         parry=parry(0.21, 1.10, 0.34, 0.95, 1.05, 0.27, 1.00, 0.60, 1.20, 'low'),
         duel=None,
         args=['--blade-length', '0.80', '--blade-width', '0.034', '--blade-thickness', '0.0065', '--edge', 'single', '--curve', '0.065',
               '--taper', '0.80', '--point-length', '0.12', '--spine-drop', '0.5', '--point-curve', '1.4', '--point-belly', '0.7',
               '--fuller-end', '0.75', '--fuller-width', '0.25', '--fuller-pos', '0.42', '--guard', 'dguard', '--guard-width', '0.10',
               '--guard-scale', '0.75', '--guard-curve', '0.014', '--hilt-metal', 'brass', '--pommel', 'cap', '--grip-length', '0.12',
               '--seed', '31']),
    dict(id='rapier', name='Rapier', mass=1.00, balanceY=0.15, damageScale=0.80, speedScale=1.05, thrustScale=1.45, cutScale=0.55,
         parry=parry(0.25, 1.25, 0.30, 0.80, 1.20, 0.24, 0.70, 0.65, 1.25, 'beat'),
         duel=dict(damageScale=1.1, cutScale=0.8, thrustScale=1.65, aiTempo=1.1),
         args=['--blade-length', '1.0', '--blade-width', '0.024', '--blade-thickness', '0.008', '--profile', 'diamond', '--fuller', '0',
               '--taper', '0.42', '--point-length', '0.10', '--point-curve', '1.2', '--guard', 'cup', '--guard-width', '0.25',
               '--guard-scale', '0.72', '--cup-depth', '0.032', '--cup-radius', '0.050', '--grip-length', '0.095', '--grip-scale', '0.9',
               '--grip-wrap', 'wire', '--pommel', 'egg', '--ferrule-metal', 'steel', '--seed', '41']),
    dict(id='falchion', name='Falchion', mass=1.30, balanceY=0.29, damageScale=1.30, speedScale=0.82, thrustScale=0.75, cutScale=1.30,
         parry=parry(0.17, 0.88, 0.46, 1.40, 0.90, 0.34, 1.00, 0.50, 1.20, 'low'),
         duel=dict(damageScale=1.2),
         args=['--blade-length', '0.65', '--blade-width', '0.046', '--blade-thickness', '0.0065', '--edge', 'single', '--fuller', '0',
               '--taper', '1.38', '--point-length', '0.26', '--point-curve', '2.2', '--point-belly', '0.55', '--spine-drop', '0.0',
               '--guard', 'straight', '--guard-width', '0.18', '--guard-scale', '1.15', '--nagel', '--grip-length', '0.115',
               '--grip-wrap', 'wood', '--hilt-metal', 'iron', '--ferrule-metal', 'iron', '--pommel', 'wheel', '--pommel-scale', '0.9',
               '--seed', '51']),
]
LODS = ('high', 'low', 'lod2')


def argval(args, k, default):
    return type(default)(args[args.index(k) + 1]) if k in args else default


def glb_stats(path):
    """tris + bounds straight from the GLB (POSITION accessor min/max, index counts)."""
    with open(path, 'rb') as f: data = f.read()
    magic, ver, _ = struct.unpack_from('<III', data, 0); assert magic == 0x46546C67 and ver == 2, path
    ln, typ = struct.unpack_from('<II', data, 12); assert typ == 0x4E4F534A
    js = json.loads(data[20:20 + ln])
    tris = 0; lo = [1e9] * 3; hi = [-1e9] * 3; mats = set(); prims = 0
    for m in js['meshes']:
        for p in m['primitives']:
            prims += 1; mats.add(p.get('material'))
            acc = js['accessors'][p['attributes']['POSITION']]
            lo = [min(a, b) for a, b in zip(lo, acc['min'])]; hi = [max(a, b) for a, b in zip(hi, acc['max'])]
            tris += (js['accessors'][p['indices']]['count'] if 'indices' in p else acc['count']) // 3
    nodes_ok = all(not any(k in n for k in ('translation', 'rotation', 'scale', 'matrix')) for n in js.get('nodes', []))
    return dict(tris=tris, min=lo, max=hi, materials=len(mats), primitives=prims, nodes_identity=nodes_ok,
                extensions=js.get('extensionsUsed', []), bytes=os.path.getsize(path), images=len(js.get('images', [])))


def build(w):
    cmd = [BLENDER, '-b', '--factory-startup', '--python', GEN, '--', '--name', w['id'], '--out', OUT] + w['args'] + LOOK
    print('>>', w['id'], ' '.join(w['args']), flush=True)
    r = subprocess.run(cmd, capture_output=True, text=True)
    lines = [l for l in (r.stdout + r.stderr).splitlines() if '[SWORD]' in l or 'Error' in l or 'Traceback' in l]
    print('\n'.join('   ' + l for l in lines), flush=True)
    if r.returncode != 0 or not any('DONE' in l for l in lines): sys.exit('build failed: ' + w['id'] + '\n' + r.stderr[-3000:])


def manifest():
    out = []
    for w in BLADES:
        a = w['args']; st = {q: glb_stats(os.path.join(OUT, f"{w['id']}_{q}.glb")) for q in LODS}
        hi = st['high']; L = argval(a, '--blade-length', 1.0)
        out.append({
            'id': w['id'], 'name': w['name'],
            'glb': {q: f"{w['id']}_{q}.glb" for q in LODS},
            'bladeLength': round(hi['max'][1] - GUARD_TOP, 4),
            'bladeWidth': argval(a, '--blade-width', 0.052), 'bladeThickness': argval(a, '--blade-thickness', 0.0075),
            'guardTopY': GUARD_TOP, 'gripBottomY': round(hi['min'][1], 4),
            'curved': argval(a, '--curve', 0.0) > 0, 'curveSagitta': argval(a, '--curve', 0.0),
            'singleEdge': argval(a, '--edge', 'double') == 'single',
            'tipY': round(hi['max'][1], 4),
            'mass': w['mass'], 'balanceY': w['balanceY'],
            'damageScale': w['damageScale'], 'reachScale': round(L / 1.0, 3), 'speedScale': w['speedScale'],
            'thrustScale': w['thrustScale'], 'cutScale': w['cutScale'],
            'parry': w['parry'], **({'duel': w['duel']} if w['duel'] else {}),
            'tris': {q: st[q]['tris'] for q in LODS},
            'bytes': {q: st[q]['bytes'] for q in LODS},
            'bounds': {'min': [round(v, 4) for v in hi['min']], 'max': [round(v, 4) for v in hi['max']]},
        })
        for q in LODS:
            s = st[q]
            assert s['materials'] == 1 and s['primitives'] == 1, (w['id'], q, 'expected one material / one draw call')
            assert not s['extensions'], (w['id'], q, s['extensions'])
            assert s['nodes_identity'], (w['id'], q, 'node transform present')
    doc = {'version': 2, 'licence': 'CC0-1.0',
           'conventions': 'metres; origin = grip hold point; blade +Y; edges +-X (single edge: edge +X, curved blades bend in XY with the tip '
                          'towards -X); flats +-Z; guard top / blade base at y = guardTopY; bladeLength = tipY - guardTopY; '
                          'curveSagitta = bend of the blade centre line at the tip towards -X (m); balanceY = balance point on +Y; '
                          'damage/reach/speed/thrust/cutScale are relative to the arming sword (1.0); parry = BladeArena parry profile; '
                          'bounds/tris measured from the GLBs (bounds = high LOD)',
           'weapons': out}
    p = os.path.join(OUT, 'blades.json')
    with open(p, 'w', encoding='utf-8') as f: json.dump(doc, f, indent=2); f.write('\n')
    print('wrote', p)
    for e in out: print(f"  {e['id']:13s} blade {e['bladeLength']:.3f}  tris {e['tris']['high']:6d}/{e['tris']['low']:5d}/{e['tris']['lod2']:4d}  "
                        f"bytes {e['bytes']['high'] // 1024}K/{e['bytes']['low'] // 1024}K/{e['bytes']['lod2'] // 1024}K")


if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('--only', default=''); ap.add_argument('--manifest-only', action='store_true')
    A = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)
    if not A.manifest_only:
        sel = set(A.only.split(',')) if A.only else None
        for w in BLADES:
            if sel is None or w['id'] in sel: build(w)
    manifest()
