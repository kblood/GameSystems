"""Builds the shop-sign lettering atlas of the facades (extensions/facades): real shop names set in real fonts.

    python tools/facades/build_signs.py            download the fonts that are missing, then write export/facades/
    python tools/facades/build_signs.py --offline  use the font cache only

Names come from the business namer of extensions/buildings (names.js: original fictional names from word lists, with its
deny-list of real brands), run through node with a fixed seed, so the facades and the buildings kit share one naming
style. Each name is set in one of three SIL Open Font License fonts from the Google Fonts repository (a condensed sans,
a slab serif, a script for cafes and the like), white on black, fitted into one cell of ASPECT:1.

Output, per size in SIZES (cell width; height = width / ASPECT):
  export/facades/signs-<size>.webp  the cells stacked vertically, one layer each, each stored bottom-up (lossless; the
                                    shader reads the red channel as a lettering mask and colours it per sign)
plus the `signs`, `signAspect`, `signSizes` and `signFiles` keys of export/facades/manifest.json and the `fonts` and
`signFiles` records of export/facades/licences.json. Fonts are cached in tools/facades/cache/fonts/ (gitignored); their
URLs and sha256 are in licences.json. Only the rendered lettering ships, never the font files.
"""
import argparse
import hashlib
import json
import os
import subprocess
import sys
import urllib.request

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
CACHE = os.path.join(HERE, 'cache', 'fonts')
OUT = os.path.join(ROOT, 'export', 'facades')
SIZES = (512, 256)
ASPECT = 8
COUNT = 64
SEED = 7401
AGENT = 'Mozilla/5.0 (asset-build)'
REPO = 'https://raw.githubusercontent.com/google/fonts/main/ofl/'

FONTS = {
    'sans': {'file': 'barlowcondensed/BarlowCondensed-SemiBold.ttf', 'licence': 'barlowcondensed/OFL.txt', 'name': 'Barlow Condensed SemiBold',
             'author': 'The Barlow Project Authors (Jeremy Tribby)', 'upper': True, 'fill': 0.74},
    'slab': {'file': 'arvo/Arvo-Bold.ttf', 'licence': 'arvo/OFL.txt', 'name': 'Arvo Bold', 'author': 'Anton Koovit', 'upper': True,
             'fill': 0.66},
    'script': {'file': 'lobster/Lobster-Regular.ttf', 'licence': 'lobster/OFL.txt', 'name': 'Lobster', 'author': 'The Lobster Project Authors (Pablo Impallari)',
               'upper': False, 'fill': 0.8},
}
# Street-level shop types of the namer (extensions/buildings/names.js SUFFIX) and the face each one's sign is set in.
TYPES = {
    'cafe': 'script', 'bakery': 'script', 'diner': 'script', 'pizza': 'script', 'nail-salon': 'script', 'bar': 'script',
    'hardware': 'slab', 'pawn': 'slab', 'bank': 'slab', 'barber': 'slab', 'tattoo': 'slab', 'liquor': 'slab', 'pet-store': 'slab',
    'fast-food': 'sans', 'pharmacy': 'sans', 'electronics': 'sans', 'phone': 'sans', 'laundromat': 'sans', 'dry-cleaner': 'sans',
    'clothing': 'sans', 'convenience': 'sans', 'bike-shop': 'sans', 'supermarket': 'sans', 'gym': 'sans',
}


def fetch(rel, offline):
    os.makedirs(CACHE, exist_ok=True)
    path = os.path.join(CACHE, rel.replace('/', '_'))
    if not os.path.exists(path):
        if offline:
            sys.exit(f'missing {path} (offline)')
        request = urllib.request.Request(REPO + rel, headers={'User-Agent': AGENT})
        with urllib.request.urlopen(request) as response, open(path, 'wb') as out:
            out.write(response.read())
    data = open(path, 'rb').read()
    return path, hashlib.sha256(data).hexdigest()


def names():
    """COUNT names from the buildings namer, cycling through TYPES, with a fixed seed."""
    script = (
        "import { createNamer, seeded } from './extensions/buildings/names.js';"
        f"const types = {json.dumps(list(TYPES))}; const namer = createNamer(seeded({SEED}));"
        f"const out = []; for (let i = 0; i < {COUNT}; i++) {{ const type = types[i % types.length]; out.push({{ type, name: namer.name(type) }}); }}"
        "console.log(JSON.stringify(out));"
    )
    result = subprocess.run(['node', '--input-type=module', '-e', script], cwd=ROOT, capture_output=True, encoding='utf-8', check=True)
    return json.loads(result.stdout)


def render(text, font_path, spec, width):
    """One cell, white lettering on black, supersampled 4x: the text fills `fill` of the height, shrunk to fit the width."""
    ss = 4
    w, h = width * ss, width // ASPECT * ss
    image = Image.new('L', (w, h), 0)
    draw = ImageDraw.Draw(image)
    size = int(h * spec['fill'])
    font = ImageFont.truetype(font_path, size)
    # Fit by the cap height of the face (the box of 'H'), so every face sits at the same visual size.
    cap = draw.textbbox((0, 0), 'H', font=font)
    cap_h = cap[3] - cap[1]
    size = int(size * (h * spec['fill'] * 0.78) / max(cap_h, 1))
    font = ImageFont.truetype(font_path, size)
    box = draw.textbbox((0, 0), text, font=font)
    tw = box[2] - box[0]
    if tw > w * 0.94:
        size = int(size * w * 0.94 / tw)
        font = ImageFont.truetype(font_path, size)
        box = draw.textbbox((0, 0), text, font=font)
        tw = box[2] - box[0]
    cap = draw.textbbox((0, 0), 'H', font=font)
    x = (w - tw) / 2 - box[0]
    y = (h - (cap[3] - cap[1])) / 2 - cap[1]
    draw.text((x, y), text, fill=255, font=font)
    return image.resize((width, width // ASPECT), Image.LANCZOS)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--offline', action='store_true')
    args = parser.parse_args()
    fonts = {}
    for key, spec in FONTS.items():
        path, sha = fetch(spec['file'], args.offline)
        _, licence_sha = fetch(spec['licence'], args.offline)
        fonts[key] = {**spec, 'path': path, 'sha256': sha, 'licenceSha256': licence_sha}
    signs = [{**entry, 'font': TYPES[entry['type']]} for entry in names()]
    files = []
    for size in SIZES:
        cells = []
        for sign in signs:
            spec = fonts[sign['font']]
            text = sign['name'].upper() if spec['upper'] else sign['name']
            cells.append(np.asarray(render(text, spec['path'], spec, size))[::-1])  # bottom-up, like every atlas layer
        strip = Image.fromarray(np.concatenate(cells, axis=0)).convert('RGB')
        name = f'signs-{size}.webp'
        path = os.path.join(OUT, name)
        strip.save(path, lossless=True, quality=100, method=6)
        data = open(path, 'rb').read()
        files.append({'file': name, 'size': size, 'kind': 'signs', 'layers': len(signs), 'bytes': len(data),
                      'sha256': hashlib.sha256(data).hexdigest()})
        print(path, strip.size, len(data) // 1024, 'KB')
    manifest_path = os.path.join(OUT, 'manifest.json')
    manifest = json.load(open(manifest_path, encoding='utf-8'))
    manifest.update({'signs': [{'name': s['name'], 'type': s['type'], 'font': s['font']} for s in signs], 'signAspect': ASPECT,
                     'signSizes': list(SIZES), 'signFiles': files})
    json.dump(manifest, open(manifest_path, 'w', encoding='utf-8'), indent=1)
    licences_path = os.path.join(OUT, 'licences.json')
    licences = json.load(open(licences_path, encoding='utf-8'))
    licences['fonts'] = [{'id': key, 'font': f['name'], 'source': REPO + f['file'], 'sha256': f['sha256'],
                          'licenceText': REPO + f['licence'], 'licenceSha256': f['licenceSha256'], 'author': f['author'],
                          'licence': 'OFL-1.1', 'licenceUrl': 'https://openfontlicense.org',
                          'use': 'rendered into the sign lettering atlas at build time; the font files are not distributed'}
                         for key, f in fonts.items()]
    licences['signFiles'] = [{**f, 'licence': 'CC0-1.0', 'author': 'GameSystems contributors',
                              'note': 'lettering rendered from the OFL fonts above (rendered text is not Font Software); names are original '
                                      '(extensions/buildings/names.js, with its real-brand deny-list)'} for f in files]
    json.dump(licences, open(licences_path, 'w', encoding='utf-8'), indent=1)


if __name__ == '__main__':
    main()
