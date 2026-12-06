"""Packs the rendered room cards (tools/blender/facade_rooms.py) into the facade atlas (extensions/facades).

    python tools/facades/pack_rooms.py [--renders renders/facade-rooms]

Reads renders/facade-rooms/<room>.png and rooms.json, and writes, per size in SIZES (512, 256, 128):
  export/facades/rooms-<size>.webp   the cards stacked vertically, one square layer each (stretched from the window's aspect:
                                     the shader samples a card in 0..1 room-front coordinates), each layer stored bottom-up
plus the `rooms`, `roomSizes` and `roomFiles` keys of export/facades/manifest.json, export/facades/rooms.json (the room
table and the CC0 sources the renders used) and the `rooms` records of export/facades/licences.json.

Every card is exposed to the same mean brightness (the shader lights it: dim by day, lamp-lit at night), the `dark` card
to half of it.
"""
import argparse
import hashlib
import json
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
OUT = os.path.join(ROOT, 'export', 'facades')
SIZES = (512, 256, 128)
# Card order = extensions/facades/materials.js ROOMS (the texture-array layer of each card).
ORDER = ['apartment-living', 'apartment-bedroom', 'apartment-dining', 'office-open', 'office-meeting', 'hotel',
         'shop-grocery', 'shop-clothing', 'shop-cafe', 'storage', 'lobby', 'garage', 'dark']
TARGET = 0.17  # mean linear luminance of a card


def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def linear_to_srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--renders', default=os.path.join(ROOT, 'renders', 'facade-rooms'))
    args = parser.parse_args()
    table = json.load(open(os.path.join(args.renders, 'rooms.json'), encoding='utf-8'))
    by_id = {room['id']: room for room in table['rooms']}
    missing = [room for room in ORDER if room not in by_id]
    if missing:
        raise SystemExit(f'missing room renders: {", ".join(missing)}')
    full = max(SIZES)
    cards, exposure = [], {}
    for room_id in ORDER:
        image = Image.open(os.path.join(args.renders, by_id[room_id]['file'])).convert('RGB')
        rgb = srgb_to_linear(np.asarray(image.resize((full, full), Image.LANCZOS), np.float32) / 255.0)
        luminance = float((rgb @ np.array([0.2126, 0.7152, 0.0722], np.float32)).mean())
        target = TARGET * (0.5 if room_id == 'dark' else 1.0)
        gain = float(np.clip(target / max(luminance, 1e-4), 0.4, 6.0))
        exposure[room_id] = round(gain, 3)
        # Soft shoulder so a bright lamp does not clip flat when the card is pushed up.
        lit = rgb * gain
        lit = lit / (1.0 + np.maximum(lit - 0.8, 0) * 0.8)
        cards.append(linear_to_srgb(lit))
    files = []
    for size in SIZES:
        layers = [c if size == full else np.asarray(Image.fromarray((c * 255 + 0.5).astype(np.uint8)).resize((size, size), Image.LANCZOS),
                                                    np.float32) / 255.0 for c in cards]
        strip = np.concatenate([np.flipud(layer) for layer in layers], axis=0)
        name = f'rooms-{size}.webp'
        path = os.path.join(OUT, name)
        Image.fromarray((np.clip(strip, 0, 1) * 255 + 0.5).astype(np.uint8), 'RGB').save(path, 'WEBP', quality=88, method=6)
        data = open(path, 'rb').read()
        files.append({'file': name, 'size': size, 'kind': 'rooms', 'layers': len(ORDER), 'bytes': len(data),
                      'sha256': hashlib.sha256(data).hexdigest()})
        print(name, len(data) // 1024, 'KB')

    rooms = [{'index': i, 'id': room_id, 'kind': by_id[room_id]['kind'], 'width': by_id[room_id]['width'],
              'height': by_id[room_id]['height'], 'depth': by_id[room_id]['depth'], 'exposure': exposure[room_id]}
             for i, room_id in enumerate(ORDER)]
    manifest_path = os.path.join(OUT, 'manifest.json')
    manifest = json.load(open(manifest_path, encoding='utf-8'))
    manifest.update({'rooms': rooms, 'roomSizes': list(SIZES), 'roomFiles': files})
    json.dump(manifest, open(manifest_path, 'w', encoding='utf-8'), indent=1)

    records = [{'kind': 'model', 'id': asset, **info, 'licenceUrl': 'https://polyhaven.com/license'}
               for asset, info in sorted(table.get('models', {}).items())]
    records += [{'kind': 'material', 'id': asset, 'source': f'https://ambientcg.com/view?id={asset}', 'author': 'ambientCG (Lennart Demes)',
                 'licence': 'CC0-1.0', 'licenceUrl': 'https://docs.ambientcg.com/license/'} for asset in table.get('materials', [])]
    records.append({'kind': 'scene', 'id': 'room shells, lights, boxes', 'source': 'tools/blender/facade_rooms.py (original)',
                    'author': 'GameSystems contributors (OpenCity lane R7-4)', 'licence': 'CC0-1.0'})
    json.dump({'rooms': rooms, 'licences': records, 'renderer': 'Blender Cycles (tools/blender/facade_rooms.py)'},
              open(os.path.join(OUT, 'rooms.json'), 'w', encoding='utf-8'), indent=1)
    licences_path = os.path.join(OUT, 'licences.json')
    licences = json.load(open(licences_path, encoding='utf-8'))
    licences['rooms'] = records
    licences['roomFiles'] = [{**f, 'licence': 'CC0-1.0'} for f in files]
    json.dump(licences, open(licences_path, 'w', encoding='utf-8'), indent=1)
    print('packed', len(ORDER), 'cards; exposure', exposure)


if __name__ == '__main__':
    main()
