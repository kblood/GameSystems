// Fixed-camera shots and cost numbers of the character look-dev lab (character-lookdev.html) for the character realism work
// (docs/CHARACTER_REALISM_AUDIT.md). One page load per look x tier x scene; lights switch in the page.
//   node scripts/character-lookdev-shots.mjs [--looks baseline,cc,realism] [--tier HIGH,MEDIUM,LOW,MINIMAL] [--light day,evening]
//     [--scenes lineup,crowd] [--shots face:0,face:5,face34:3,...] [--out character-lookdev/<name>] [--port 5498] [--gpu]
//     [--size 1280x800] [--frames 90]
// --gpu runs Chrome on the GPU (ANGLE D3D11; otherwise SwiftShader). Always run it through OpenCity's gpu-run.mjs (one browser
// job at a time, shared lock): node <OpenCity>/scripts/gpu-run.mjs --local --lane=character-realism -- node <abs path to this>.
// When OPENCITY_LOCK_ROOT is set and the lock is not already held, the script takes the shared .build-lock itself.
// Writes test-results/<out>/<look>/<tier>/<scene>-<light>-<camera>[-p<n>].png and report-<looks>-<tiers>.json (stats + GPU
// ms per page).
import { createRequire } from 'node:module';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { resolve } from 'node:path';
import { createServer } from 'vite';

const root = fileURLToPath(new URL('..', import.meta.url));
const candidates = [process.env.CONTRACTS_DIR && resolve(process.env.CONTRACTS_DIR, 'package.json'),
  resolve(root, '../../NightfallContractsWebXR-interaction/package.json'), 'C:/Devstuff/GameDev/NightfallContractsWebXR-interaction/package.json',
  resolve(root, '../../OpenCity/package.json'), 'C:/Devstuff/GameDev/OpenCity/package.json'].filter(Boolean);
const require = createRequire(candidates.find(existsSync) ?? candidates[0]);
const puppeteer = require('puppeteer-core');
const executablePath = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
const arg = (k, d) => { const i = process.argv.indexOf(`--${k}`); return i > 0 ? process.argv[i + 1] : d; };
const looks = arg('looks', 'baseline,realism').split(',');
const tiers = arg('tier', 'HIGH,MEDIUM,LOW,MINIMAL').split(',');
const lights = arg('light', 'day,evening').split(',');
const scenes = arg('scenes', 'lineup,crowd').split(',');
const lineupShots = arg('shots', 'face:0,face:1,face:5,face34:3,face:7,bust:4,full:2,group,gta').split(',');
const crowdShots = arg('crowd-shots', 'street').split(',');
const out = arg('out', 'character-lookdev/run');
const port = +arg('port', '5498');
const frames = +arg('frames', '90');
const gpu = process.argv.includes('--gpu');
const [width, height] = arg('size', '1280x800').split('x').map(Number);
const dir = resolve(root, 'test-results', out);
mkdirSync(dir, { recursive: true });

let unlock = () => {};
if (process.env.OPENCITY_LOCK_ROOT && process.env.OPENCITY_LOCK_HELD !== '1') {
  const { acquireBuildLock } = await import(pathToFileURL(resolve(process.env.OPENCITY_LOCK_ROOT, 'scripts/build-lock.mjs')).href);
  console.log('waiting for the shared GPU lock...');
  unlock = await acquireBuildLock(process.env.OPENCITY_LOCK_ROOT, { timeoutMs: 40 * 60_000 });
  console.log('lock held');
}
const server = await createServer({ root, logLevel: 'error', server: { host: '127.0.0.1', port, strictPort: true } });
await server.listen();
let browser;
const errors = [], report = { gpu, size: [width, height], pages: [] };
const started = Date.now();
try {
  // a hung GPU page fails in 3 minutes instead of holding the shared lock for 15 (SwiftShader frames are slow: 15)
  browser = await puppeteer.launch({ executablePath, headless: true, defaultViewport: { width, height }, protocolTimeout: gpu ? 180000 : 900000,
    args: gpu ? ['--enable-webgl', '--ignore-gpu-blocklist', '--enable-gpu', '--use-angle=d3d11', '--disable-frame-rate-limit', '--disable-gpu-vsync']
      : ['--enable-webgl', '--ignore-gpu-blocklist', '--enable-unsafe-swiftshader', '--use-angle=swiftshader'] });
  const page = await browser.newPage();
  page.setDefaultTimeout(600000);
  page.on('pageerror', e => { errors.push(e.message); console.error('pageerror', e.message); });
  page.on('console', m => { if (m.type() === 'error') { const t = m.text(); if (!/Failed to load resource/.test(t)) { errors.push(t); console.error('console', t); } } });
  page.on('response', r => { if (r.status() >= 400) errors.push(`${r.status()} ${r.url()}`); });
  let renderer = null;
  for (const look of looks) for (const tier of tiers) for (const sceneName of scenes) {
    const url = `http://127.0.0.1:${port}/character-lookdev.html?shots&look=${look}&tier=${tier}&scene=${sceneName}&light=${lights[0]}`;
    const t0 = Date.now();
    await page.goto('about:blank');
    await page.goto(url, { waitUntil: 'load', timeout: 300000 });
    // a page error before ready (e.g. no WebGL context) fails the run now, not after the 10-minute ready timeout
    let onError;
    const failed = new Promise((_, reject) => page.once('pageerror', onError = e => reject(e)));
    try { await Promise.race([page.waitForFunction(() => window.__lab?.ready, { timeout: 600000, polling: 500 }), failed]); }
    finally { page.off('pageerror', onError); failed.catch(() => {}); }
    await page.addStyleTag({ content: 'aside{display:none!important}' });
    renderer ??= await page.evaluate(() => {
      const gl = window.__lab.renderer.getContext(); const info = gl.getExtension('WEBGL_debug_renderer_info');
      return info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
    });
    const sub = resolve(dir, look, tier); mkdirSync(sub, { recursive: true });
    const row = { look, tier, scene: sceneName, loadSeconds: +((Date.now() - t0) / 1000).toFixed(1), lights: {} };
    for (const light of lights) {
      await page.evaluate(l => { window.__lab.setLight(l); }, light);
      const shots = sceneName === 'crowd' ? crowdShots : lineupShots;
      const cams = {};
      for (const spec of shots) {
        const [cam, person] = spec.split(':');
        await page.evaluate((c, p) => { window.__lab.setCamera(c, Number(p ?? 0)); window.__lab.step(2); }, cam, person ?? 0);
        const name = `${sceneName}-${light}-${cam}${person !== undefined ? `-p${person}` : ''}.png`;
        await page.screenshot({ path: resolve(sub, name) });
        if (['gta', 'street', 'face', 'group'].includes(cam) && !cams[cam]) {
          // Cost at this camera: draw calls etc. and GPU ms over `frames` renders.
          const s = await page.evaluate(() => window.__lab.stats());
          const t = await page.evaluate(n => window.__lab.gpuTime(n), frames);
          cams[cam] = { ...s, ...t };
        }
      }
      row.lights[light] = cams;
    }
    report.pages.push(row);
    console.log(JSON.stringify({ look, tier, scene: sceneName, load: row.loadSeconds, cams: Object.fromEntries(Object.entries(row.lights[lights[0]]).map(([k, v]) => [k, { calls: v.drawCalls, tris: v.triangles, gpuMs: v.gpuMs, programs: v.programs, texMB: v.characterTextureMB }])) }));
  }
  report.renderer = renderer;
} finally {
  report.errors = errors; report.seconds = Math.round((Date.now() - started) / 1000);
  // one report per looks x tiers, so runs into the same --out folder keep each other's numbers
  writeFileSync(resolve(dir, `report-${looks.join('+')}-${tiers.join('+')}.json`), JSON.stringify(report, null, 1));
  await browser?.close().catch(() => {});
  await server.close().catch(() => {});
  unlock();
}
console.log(`${errors.length ? 'FAIL' : 'ok'}: ${report.pages.length} pages, ${errors.length} errors, ${report.seconds}s -> ${dir}`);
process.exitCode = errors.length ? 1 : 0;
