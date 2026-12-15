#!/usr/bin/env node
// Radio goldens from the JS source of truth (OpenCity src/game/sound/radio-schedule.js) over OpenCity's shipped manifest
// (public/audio/radio/stations.json) and a synthetic one with breaks, ads and a station that fails validation.
//   node Goldens/generate.mjs <OpenCity checkout>   ->  Goldens/schedule.json
import { writeFileSync, readFileSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = resolve(process.argv[2] ?? '../../../../OpenCity');
const { createSchedule, normalizeManifest, hashText } = await import(pathToFileURL(resolve(root, 'src/game/sound/radio-schedule.js')).href);
const shipped = JSON.parse(readFileSync(resolve(root, 'public/audio/radio/stations.json'), 'utf8'));
const clip = (title, duration, src = [title + '.ogg']) => ({ title, src, duration });
const synthetic = { stations: [
  { id: 'breaks', name: '  Breaks FM  ', frequency: '99.9', color: 'not-a-colour', gain: 3,
    tracks: [clip('a', 30), clip('b', 41.5), clip('c', 12.25), clip('d', 60), clip('e', 7)],
    dj: [clip('dj1', 4), clip('dj2', 5.5)], ads: [clip('ad1', 9)], rotation: { tracksPerBreak: 2, adEvery: 2 } },
  { id: 'one', tracks: [clip('only', 100)] },
  { id: 'bad', tracks: [{ title: 'x', src: [], duration: 3 }, { title: 'y', src: ['y.ogg'], duration: 0.1 }] },
  { id: 'one', tracks: [clip('dup', 10)] },
  { id: 'rot', tracks: [clip('r1', 10), clip('r2', 11), clip('r3', 12)], dj: [clip('d', 2)], rotation: { tracksPerBreak: 0.4, adEvery: 99 } },
] };
const times = [0, 1, 59.5, 1234.567, 1765900800, 1765900800 + 3600 * 7 + 0.25, 1765987654.321];
const out = { hashes: Object.fromEntries(['', 'a', 'chrome-hours', 'Car Mote 1', 'ÆØÅ'].map(t => [t, hashText(t)])), manifests: [] };
for (const [name, raw] of [['shipped', shipped], ['synthetic', synthetic]]) {
  const { stations, problems } = normalizeManifest(raw, 'https://example.invalid/radio/stations.json');
  out.manifests.push({ name, raw, problems, stations: stations.map(station => {
    const schedule = createSchedule(station);
    const locate = times.map(unix => {
      const t = schedule.time(unix);
      let cur = schedule.locate(t);
      const chain = [];
      for (let k = 0; k < 6; k++) { chain.push({ cycle: cur.cycle, index: cur.index, title: cur.item.title, kind: cur.item.kind, startsAt: cur.startsAt, endsAt: cur.endsAt }); cur = schedule.next(cur); }
      const first = schedule.locate(t);
      return { unix, t, cycle: first.cycle, index: first.index, title: first.item.title, offset: first.offset, startsAt: first.startsAt, endsAt: first.endsAt, chain };
    });
    return { id: station.id, name: station.name, frequency: station.frequency, color: station.color, gain: station.gain, placeholder: station.placeholder,
      tracks: station.tracks.length, dj: station.dj.length, ads: station.ads.length, rotation: station.rotation, length: schedule.length, phase: schedule.phase, locate };
  }) });
}
const file = resolve(dirname(fileURLToPath(import.meta.url)), 'schedule.json');
writeFileSync(file, JSON.stringify(out, null, 1) + '\n');
console.log('radio goldens:', file);
