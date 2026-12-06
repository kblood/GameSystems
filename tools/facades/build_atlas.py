"""Builds the facade material atlas (extensions/facades) from CC0 sources.

    python tools/facades/build_atlas.py            download what is missing, then write export/facades/
    python tools/facades/build_atlas.py --offline  use the download cache only

Output, per size in SIZES (512, 256, 128):
  export/facades/materials-<size>-albedo.webp  layers stacked vertically, sRGB albedo with the AO baked in
  export/facades/materials-<size>-normal.webp  the same layers: R,G = tangent normal x,y (OpenGL, +y up), B = roughness
plus manifest.json (layer table the shader reads) and licences.json (source, author, licence, processing, sha256).

Every source is CC0-1.0 (ambientCG) or made here (the trim sheet). Downloads are cached in tools/facades/cache/
(gitignored); the zip URL and its sha256 are in licences.json, so a rebuild can be checked against the same inputs.
"""
import argparse
import hashlib
import io
import json
import os
import sys
import urllib.request
import zipfile

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
CACHE = os.path.join(HERE, 'cache')
OUT = os.path.join(ROOT, 'export', 'facades')
SIZES = (512, 256, 128)
AGENT = 'Mozilla/5.0 (asset-build)'

# Layer table. metres: real size of one texture tile [u, v]. tint: how much the instance colour replaces the texture's own
# colour (1 = fully, the texture keeps only its light/dark detail). ao: how much of the AO map is baked into the albedo.
# normal: normal strength the shader starts from. crop: [x0, y0, x1, y1] share of the source to keep (tile-exact crops only).
LAYERS = [
    {'id': 'stucco', 'source': 'Plaster003', 'metres': [2.4, 2.4], 'tint': 1.0, 'ao': 0.5, 'normal': 0.9},
    {'id': 'concrete', 'source': 'Concrete034', 'metres': [3.0, 3.0], 'tint': 1.0, 'ao': 0.5, 'normal': 0.55},
    {'id': 'brick', 'source': 'Bricks085', 'metres': [1.1, 1.1], 'tint': 0.35, 'ao': 0.8, 'normal': 1.0},
    {'id': 'block', 'source': 'Bricks066', 'metres': [1.8, 1.8], 'tint': 1.0, 'ao': 0.8, 'normal': 1.0},
    {'id': 'metal-rib', 'source': 'CorrugatedSteel007A', 'metres': [1.8, 1.8], 'tint': 1.0, 'ao': 0.6, 'normal': 1.0, 'metal': 0.35},
    {'id': 'siding', 'source': 'WoodSiding009', 'metres': [1.2, 1.2], 'tint': 1.0, 'ao': 0.7, 'normal': 1.0},
    {'id': 'membrane', 'source': 'Concrete036', 'metres': [4.0, 4.0], 'tint': 0.85, 'ao': 0.4, 'normal': 0.6},
    {'id': 'roof-tile', 'source': 'RoofingTiles006', 'metres': [2.0, 2.0], 'tint': 0.3, 'ao': 0.9, 'normal': 1.0},
    {'id': 'trim', 'source': None, 'metres': [1.0, 1.0], 'tint': 1.0, 'ao': 0.0, 'normal': 1.0},
]
# Rows of the trim sheet (layer 'trim'), [first, last) in eighths of the tile: the shader samples a row across a band.
TRIM_ROWS = {
    'cornice': [0, 1], 'sill': [1, 2], 'frame-metal': [2, 3], 'frame-painted': [3, 4],
    'rollup': [4, 6], 'awning': [6, 7], 'brushed': [7, 8],
}


def fetch(asset_id, offline):
    os.makedirs(CACHE, exist_ok=True)
    path = os.path.join(CACHE, f'{asset_id}_1K-JPG.zip')
    url = f'https://ambientcg.com/get?file={asset_id}_1K-JPG.zip'
    if not os.path.exists(path):
        if offline:
            sys.exit(f'missing {path} (offline)')
        print('download', url)
        data = urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': AGENT}), timeout=120).read()
        with open(path, 'wb') as f:
            f.write(data)
    data = open(path, 'rb').read()
    return url, hashlib.sha256(data).hexdigest(), zipfile.ZipFile(io.BytesIO(data))


def member(z, suffix):
    for name in z.namelist():
        if name.endswith(suffix):
            return Image.open(io.BytesIO(z.read(name)))
    return None


def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def resized(image, size, mode):
    image = image.convert(mode)
    return np.asarray(image.resize((size, size), Image.LANCZOS), dtype=np.float32) / 255.0


def material_layer(layer, offline):
    url, sha, z = fetch(layer['source'], offline)
    color = member(z, '_Color.jpg')
    normal = member(z, '_NormalGL.jpg')
    rough = member(z, '_Roughness.jpg')
    ao = member(z, '_AmbientOcclusion.jpg')
    assert color and normal and rough, f'{layer["source"]}: Color, NormalGL and Roughness maps are required'
    full = max(SIZES)
    albedo = resized(color, full, 'RGB')
    if ao is not None and layer['ao'] > 0:
        occlusion = resized(ao, full, 'L')[..., None]
        albedo = albedo * (1.0 - layer['ao'] + layer['ao'] * occlusion)
    n = resized(normal, full, 'RGB')
    r = resized(rough, full, 'L')
    packed = np.dstack([n[..., 0], n[..., 1], r])
    mean = srgb_to_linear(albedo).reshape(-1, 3).mean(axis=0)
    record = {
        'file': None, 'layer': layer['id'], 'source': f'https://ambientcg.com/view?id={layer["source"]}', 'download': url,
        'downloadSha256': sha, 'author': 'ambientCG (Lennart Demes)', 'licence': 'CC0-1.0',
        'licenceUrl': 'https://docs.ambientcg.com/license/',
        'processing': 'Color x AO (strength %.1f) to albedo; NormalGL x,y and Roughness packed into one RGB map; Lanczos resize'
                      % layer['ao'],
    }
    return albedo, packed, [float(v) for v in mean], record


def trim_sheet(size):
    """Original trim sheet (CC0, made here): eight 1/8-tall rows of profiles, height -> normal, plus grain and wear."""
    rng = np.random.default_rng(1704)
    row = size // 8
    height = np.zeros((size, size), np.float32)
    albedo = np.ones((size, size), np.float32) * 0.82
    rough = np.ones((size, size), np.float32) * 0.7
    v = (np.arange(row, dtype=np.float32) + 0.5) / row  # 0 = top of the row in image space

    def put(index, h, a, r):
        span = slice(index * row, (index + 1) * row)
        height[span] = np.asarray(h, np.float32)[:, None]
        albedo[span] = np.asarray(a, np.float32)[:, None] if np.ndim(a) else a
        rough[span] = r

    t = 1.0 - v  # 0 = bottom of the band on the wall, 1 = top
    # Cornice: plain fascia, a cove, a projecting drip and a coping on top.
    cornice = np.select([t < 0.45, t < 0.62, t < 0.78, t < 0.9], [0.25 + 0.0 * t, 0.25 + (t - 0.45) * 2.6, 0.78, 0.55], 0.7)
    put(0, cornice, np.where((t > 0.62) & (t < 0.66), 0.55, 0.86), 0.75)
    # Sill: sloped top, rounded nose, drip groove underneath.
    sill = np.select([t < 0.18, t < 0.28, t < 0.8], [0.6, 0.35, 0.7 + (t - 0.28) * 0.3], 0.86 - (t - 0.8) * 1.6)
    put(1, sill, np.where(t < 0.28, 0.6, 0.88), 0.65)
    # Frames: bevelled edges, flat face; metal brushed along the length.
    edge = np.minimum(t, 1 - t)
    put(2, np.clip(edge * 6, 0, 1), 0.78, 0.35)
    put(3, np.clip(edge * 9, 0, 1) ** 0.5, 0.92, 0.45)
    # Roll-up door: horizontal ribs (2 rows tall, 12 ribs).
    rows2 = (np.arange(2 * row, dtype=np.float32) + 0.5) / (2 * row)
    rib = 0.5 + 0.5 * np.cos(rows2 * 12 * 2 * np.pi)
    height[4 * row:6 * row] = (rib ** 0.6)[:, None]
    albedo[4 * row:6 * row] = (0.8 + 0.06 * rib)[:, None]
    rough[4 * row:6 * row] = 0.55
    # Awning canvas: flat, slightly sagging, a woven grain added below.
    put(6, 0.5 + 0.08 * np.sin(t * np.pi), 0.9, 0.85)
    # Brushed metal (kick plates, spandrel panels, coping).
    put(7, np.zeros(row), 0.75, 0.38)

    # Grain: fine noise everywhere, brushed streaks on the metal rows, weave on the awning.
    grain = rng.normal(0, 1, (size, size)).astype(np.float32)
    streak = np.repeat(rng.normal(0, 1, (size, 1)).astype(np.float32), size, axis=1)
    streak = np.roll(streak, 0, axis=1)
    weave = (np.sin(np.arange(size)[:, None] * np.pi * 0.9) * np.sin(np.arange(size)[None, :] * np.pi * 0.9)).astype(np.float32)
    albedo += grain * 0.015
    for index in (2, 7):
        span = slice(index * row, (index + 1) * row)
        albedo[span] += streak[span] * 0.025
        height[span] += streak[span] * 0.004
    span = slice(6 * row, 7 * row)
    albedo[span] += weave[span] * 0.03
    height[span] += weave[span] * 0.01
    # Wear: darker grime toward the bottom of each row (rain carries dirt down a profile).
    for index in range(8):
        span = slice(index * row, (index + 1) * row)
        albedo[span] *= (0.92 + 0.08 * (1 - v))[:, None]

    scale = size / 512.0 * 3.0
    gy, gx = np.gradient(height * 255.0 / max(scale, 1e-3) / 18.0)
    nx, ny, nz = -gx, gy, np.ones_like(gx)
    length = np.sqrt(nx * nx + ny * ny + nz * nz)
    normal = np.dstack([nx / length * 0.5 + 0.5, ny / length * 0.5 + 0.5, np.clip(rough, 0, 1)])
    a = np.clip(albedo, 0, 1)
    return np.dstack([a, a, a]), normal


def to_image(array):
    return Image.fromarray((np.clip(array, 0, 1) * 255 + 0.5).astype(np.uint8), 'RGB')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--offline', action='store_true')
    args = parser.parse_args()
    os.makedirs(OUT, exist_ok=True)
    full = max(SIZES)
    albedos, normals, records, table = [], [], [], []
    for index, layer in enumerate(LAYERS):
        if layer['source']:
            albedo, packed, mean, record = material_layer(layer, args.offline)
            records.append(record)
        else:
            albedo, packed = trim_sheet(full)
            mean = [float(v) for v in srgb_to_linear(albedo).reshape(-1, 3).mean(axis=0)]
        albedos.append(albedo)
        normals.append(packed)
        table.append({'index': index, 'id': layer['id'], 'metres': layer['metres'], 'tint': layer['tint'],
                      'normal': layer['normal'], 'metal': layer.get('metal', 0.0), 'mean': [round(v, 5) for v in mean],
                      'source': layer['source'] or 'original'})
    files = []
    for size in SIZES:
        for kind, stack in (('albedo', albedos), ('normal', normals)):
            if size == full:
                layers = stack
            elif kind == 'normal':
                layers = [np.asarray(to_image(l).resize((size, size), Image.LANCZOS), np.float32) / 255.0 for l in stack]
            else:
                layers = [np.asarray(to_image(l).resize((size, size), Image.LANCZOS), np.float32) / 255.0 for l in stack]
            # Each layer is stored bottom-up (its first row is v = 0), so the strip uploads as a texture array without a flip.
            strip = np.concatenate([np.flipud(l) for l in layers], axis=0)
            name = f'materials-{size}-{kind}.webp'
            path = os.path.join(OUT, name)
            # Lossy WebP: albedo q 90; normal + roughness q 94 with sharp YUV (lossless was 3 MB at 512).
            to_image(strip).save(path, 'WEBP', quality=(90 if kind == 'albedo' else 94), method=6, use_sharp_yuv=True)
            data = open(path, 'rb').read()
            files.append({'file': name, 'size': size, 'kind': kind, 'layers': len(stack), 'bytes': len(data),
                          'sha256': hashlib.sha256(data).hexdigest()})
            print(name, len(data) // 1024, 'KB')
    manifest = {'schema': 'gamesystems.facade-atlas.v1', 'sizes': list(SIZES), 'layers': table, 'trimRows': TRIM_ROWS,
                'files': files, 'generator': 'tools/facades/build_atlas.py'}
    # The room cards are packed by tools/facades/pack_rooms.py into the same manifest: keep its keys.
    old_path = os.path.join(OUT, 'manifest.json')
    if os.path.exists(old_path):
        old = json.load(open(old_path))
        for key in ('rooms', 'roomSizes', 'roomFiles'):
            if key in old:
                manifest[key] = old[key]
    json.dump(manifest, open(os.path.join(OUT, 'manifest.json'), 'w'), indent=1)
    rooms = os.path.join(OUT, 'rooms.json')
    room_records = json.load(open(rooms)).get('licences', []) if os.path.exists(rooms) else []
    licences = {
        'schema': 'gamesystems.asset-licences.v1',
        'note': 'Facade atlas: every layer is CC0-1.0. ambientCG materials are downloaded and repacked by '
                'tools/facades/build_atlas.py; the trim sheet is drawn by the same script (original, CC0-1.0).',
        'files': [{**f, 'licence': 'CC0-1.0', 'author': 'ambientCG (Lennart Demes); trim sheet: GameSystems contributors',
                   'sources': [r['source'] for r in records]} for f in files],
        'sources': records + [{'layer': 'trim', 'source': 'original (tools/facades/build_atlas.py trim_sheet)',
                               'author': 'GameSystems contributors (OpenCity lane R7-4)', 'licence': 'CC0-1.0'}],
        'rooms': room_records,
    }
    json.dump(licences, open(os.path.join(OUT, 'licences.json'), 'w'), indent=1)
    print('wrote', OUT)


if __name__ == '__main__':
    main()
