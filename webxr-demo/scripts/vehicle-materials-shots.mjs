// Fixed-camera shots of the vehicle materials lab (vehicle-materials.html) for the M1-E look gate, plus the A7 checks: the program
// count after the warm-up and after every damage, finish, grime and livery action (it must not grow), and the frame time.
//   node scripts/vehicle-materials-shots.mjs [--plan look|damage|finishes|liveries|all] [--car aster_sedan,halden_suv] [--tier HIGH,MINIMAL]
//     [--env sky|room] [--out vehicle-materials/<name>] [--port 5497] [--gpu] [--size 1280x800] [--baseline]
// --baseline draws the A/B side: the cars as the game drew them before M1-E (no vehicle-materials); only pristine and dents shoot.
// --gpu runs Chrome on the GPU (otherwise SwiftShader) and holds the OpenCity shared .build-lock when OPENCITY_LOCK_ROOT is set.
// Writes test-results/<out>/<car>/<tier>/<step>_<camera>.png and report.json; fails on page errors or a program compiled in play.
import { createRequire } from 'node:module';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { resolve } from 'node:path';
import { createServer } from 'vite';

const root = fileURLToPath(new URL('..', import.meta.url));
const contracts = process.env.CONTRACTS_DIR ? resolve(process.env.CONTRACTS_DIR, 'package.json') : fileURLToPath(new URL('../../../NightfallContractsWebXR-interaction/package.json', import.meta.url));
const require = createRequire(existsSync(contracts) ? contracts : resolve(root, '../../../OpenCity/package.json'));
const puppeteer = require('puppeteer-core');
const executablePath = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
const arg = (k, d) => { const i = process.argv.indexOf(`--${k}`); return i > 0 ? process.argv[i + 1] : d; };
const plan = arg('plan', 'all');
const gpu = process.argv.includes('--gpu');
const baseline = process.argv.includes('--baseline');
const tiers = arg('tier', 'HIGH,MEDIUM,LOW,MINIMAL').split(',');
const env = arg('env', 'sky');
const out = arg('out', `vehicle-materials/${plan}`);
const port = +arg('port', '5497');
const [width, height] = arg('size', '1280x800').split('x').map(Number);
const carList = arg('car', null)?.split(',');
const dir = resolve(root, 'test-results', out);
mkdirSync(dir, { recursive: true });

let unlock = () => {};
// Headless Chrome picks the GPU on this machine even without --gpu, so every run takes the shared lock when there is one.
if (process.env.OPENCITY_LOCK_ROOT) {
  const { acquireBuildLock } = await import(pathToFileURL(resolve(process.env.OPENCITY_LOCK_ROOT, 'scripts/build-lock.mjs')).href);
  console.log('waiting for the shared GPU lock...');
  unlock = await acquireBuildLock(process.env.OPENCITY_LOCK_ROOT, { timeoutMs: 40 * 60_000 });
  console.log('lock held');
}
const server = await createServer({ root, logLevel: 'error', server: { host: '127.0.0.1', port, strictPort: true } });
await server.listen();
let browser;
const errors = [], report = { plan, gpu, env, baseline, rows: [], programGrowth: [], frames: [] };
const started = Date.now();
try {
  browser = await puppeteer.launch({ executablePath, headless: true, defaultViewport: { width, height },
    args: gpu ? ['--enable-webgl', '--ignore-gpu-blocklist', '--enable-gpu', '--use-angle=d3d11', '--disable-frame-rate-limit', '--disable-gpu-vsync']
      : ['--enable-webgl', '--ignore-gpu-blocklist', '--enable-unsafe-swiftshader'] });
  const page = await browser.newPage();
  page.on('pageerror', e => { errors.push(e.message); console.error('pageerror', e.message); });
  page.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') { const text = m.text(); if (m.type() === 'error') errors.push(text); console.error(m.type(), text); } });
  page.on('response', r => { if (r.status() >= 400) { errors.push(`${r.status()} ${r.url()}`); } });
  const firstTier = tiers[0];
  await page.goto(`http://127.0.0.1:${port}/vehicle-materials.html?shots&tier=${firstTier}&env=${env}${carList ? `&car=${carList[0]}` : ''}${baseline ? '&baseline' : ''}`, { waitUntil: 'load', timeout: 180000 });
  await page.waitForFunction(() => window.__lab?.ready, { timeout: 300000 });
  await page.addStyleTag({ content: 'aside{display:none!important}' });
  const renderer = await page.evaluate(() => {
    const gl = document.querySelector('canvas').getContext('webgl2');
    const info = gl.getExtension('WEBGL_debug_renderer_info');
    return info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
  });
  report.renderer = renderer;
  console.log('renderer', renderer);
  const cars = carList ?? await page.evaluate(() => window.__lab.cars);
  const lab = (fn, ...args) => page.evaluate(fn, ...args);
  const state = () => lab(() => window.__lab.state());
  async function shot(car, tier, step, cameras) {
    const folder = resolve(dir, car, tier);
    mkdirSync(folder, { recursive: true });
    for (const name of cameras) {
      await lab(c => window.__lab.setCamera(c), name);
      await lab(() => window.__lab.frames(3));
      await page.screenshot({ path: resolve(folder, `${step}_${name}.png`) });
    }
  }
  // Runs an action and records whether it compiled a program (the A7 rule: none in play).
  async function act(car, tier, step, fn) {
    const earlier = await state(), before = earlier.programs;
    const ok = await fn();
    await lab(() => window.__lab.settle());
    const after = await state();
    const row = { car, tier, step, ok, programsBefore: before, programsAfter: after.programs, frameMs: +after.frameMs.toFixed(2),
      calls: after.calls, uv1: after.uv1, metresPerUV: after.metresPerUV, wear: after.stats.wear,
      breaks: (after.breaks ?? []).slice((earlier.breaks ?? []).length) };
    report.rows.push(row);
    if (after.programs > before) report.programGrowth.push({ car, tier, step, before, after: after.programs });
    console.log(`${car} ${tier} ${step}: ok=${ok} programs ${before}->${after.programs} cpu ${row.frameMs} ms`);
    return row;
  }
  for (const tier of tiers) {
    for (const car of cars) {
      await lab(t => window.__lab.setTier(t), tier);
      await lab(c => window.__lab.setCar(c), car);
      await lab(() => window.__lab.settle());
      await lab(() => window.__lab.setFinish('authored', '#1f4e8c'));
      await act(car, tier, 'pristine', () => true);
      if (plan === 'look' || plan === 'all') {
        await shot(car, tier, '00_pristine', ['front3q', 'rear3q', 'side', 'chase', 'top', 'close']);
        await lab(() => window.__lab.setCamera('chase'));
        const frame = await lab(() => window.__lab.measure(120));
        report.frames.push({ car, tier, step: 'pristine', ...frame });
        console.log(`${car} ${tier} pristine frame mean ${frame.meanMs.toFixed(2)} ms p95 ${frame.p95Ms.toFixed(2)} ms cpu ${frame.cpuMs.toFixed(2)} ms`);
      }
      if ((plan === 'finishes' || plan === 'all') && car === cars[0] && !baseline) {
        const colours = { solid: '#b3241f', metallic: '#1f4e8c', pearl: '#e9e6dc', satin: '#3b4a3a', matte: '#2a2c2e', chrome: '#d6d8da', wrap: '#e0a21c' };
        for (const finish of await lab(() => window.__lab.finishes)) {
          await act(car, tier, `finish_${finish}`, () => lab((f, c) => { window.__lab.setFinish(f, c); return true; }, finish, colours[finish] ?? '#808080'));
          // A wrap is a print: shown with one (a colour run and a twin stripe), the way a wrapped car looks.
          if (finish === 'wrap') await act(car, tier, 'livery_fade', () => lab(() => window.__lab.setLivery('fade')));
          await shot(car, tier, `01_finish_${finish}`, ['front3q', 'close']);
          if (finish === 'wrap') await lab(() => window.__lab.setLivery('none'));
        }
        await lab(() => window.__lab.setFinish('authored', '#1f4e8c'));
      }
      if (plan === 'damage' || plan === 'all') {
        for (const step of ['scrape', 'scuff', 'gash']) await act(car, tier, step, () => lab(s => window.__lab.act(s), step));
        await shot(car, tier, '02_scratches', ['front3q', 'close', 'rear3q']);
        await act(car, tier, 'crash', () => lab(() => window.__lab.act('crash')));
        await shot(car, tier, '03_crash', ['front3q', 'chase']);
        if (baseline) continue;
        // Glass, grime and liveries each start from a whole car: on the wreck the crash had already taken the panes and doors.
        const fresh = async () => {
          await lab(c => window.__lab.setCar(c), car);
          await lab(() => window.__lab.setFinish('authored', '#1f4e8c'));
          await lab(() => window.__lab.settle());
        };
        await fresh();
        await act(car, tier, 'crack', () => lab(() => window.__lab.act('crack')));
        await act(car, tier, 'lamp', () => lab(() => window.__lab.act('lamp')));
        await shot(car, tier, '04_glass', ['glass', 'front3q']);
        // The tempered pane: crazed, then mid-burst, then gone.
        const before = (await state()).programs;
        await lab(() => window.__lab.act('shatter'));
        await lab(() => window.__lab.frames(2));
        await shot(car, tier, '05_shatter_crazed', ['front3q']);
        // Mid-burst: once the pane has dropped (the crazed pane hangs 250-700 ms), a few frames into the fall.
        for (let i = 0; i < 600 && (await state()).glassPending > 0; i++) await lab(() => window.__lab.frames(1));
        await lab(() => window.__lab.frames(6));
        await shot(car, tier, '06_shatter_burst', ['front3q']);
        await lab(() => window.__lab.settle());
        await shot(car, tier, '07_shatter_after', ['front3q']);
        const after = (await state()).programs;
        report.rows.push({ car, tier, step: 'shatter', programsBefore: before, programsAfter: after });
        if (after > before) report.programGrowth.push({ car, tier, step: 'shatter', before, after });
        await lab(() => window.__lab.setCamera('chase'));
        const frame = await lab(() => window.__lab.measure(120));
        report.frames.push({ car, tier, step: 'damaged', ...frame });
        console.log(`${car} ${tier} damaged frame mean ${frame.meanMs.toFixed(2)} ms p95 ${frame.p95Ms.toFixed(2)} ms cpu ${frame.cpuMs.toFixed(2)} ms`);
        // Grime on a whole car: on the shattered one the crazed or empty pane carried into the grime shots (blind review 11).
        await fresh();
        await act(car, tier, 'grime', () => lab(() => { window.__lab.setGrime(0.65, 0.7); return true; }));
        await shot(car, tier, '08_grime', ['rear3q', 'side', 'chase']);
        await fresh();
        await lab(() => window.__lab.setGrime(0, 0));
        for (const livery of ['twotone', 'stripes', 'decal']) {
          await act(car, tier, `livery_${livery}`, () => lab(l => window.__lab.setLivery(l), livery));
          await shot(car, tier, `09_livery_${livery}`, ['front3q']);
        }
      }
      // The liveries alone, on the pristine car: a quick re-shoot after a livery or decal change.
      if (plan === 'liveries' && !baseline) {
        for (const livery of ['twotone', 'stripes', 'decal']) {
          await act(car, tier, `livery_${livery}`, () => lab(l => window.__lab.setLivery(l), livery));
          await shot(car, tier, `09_livery_${livery}`, ['front3q']);
        }
      }
    }
  }
} finally {
  await browser?.close();
  await server.close();
  unlock();
}
report.seconds = Math.round((Date.now() - started) / 1000);
report.errors = [...new Set(errors)];
writeFileSync(resolve(dir, 'report.json'), JSON.stringify(report, null, 2));
console.log(`wrote ${dir} (${report.seconds} s); program growth in play: ${report.programGrowth.length}`);
if (report.errors.length) { console.error('page errors:\n' + report.errors.join('\n')); process.exit(1); }
if (report.programGrowth.length) { console.error('programs compiled in play:', JSON.stringify(report.programGrowth)); process.exit(2); }
