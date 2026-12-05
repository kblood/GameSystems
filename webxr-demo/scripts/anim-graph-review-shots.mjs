// Image sequences of the anim-graph review page (anim-graph.html) for looking at the vehicle actions frame by frame:
// starts a vite dev server (port 5491), opens the page headless, scrubs each scenario and saves PNGs to
// test-results/anim-graph/<car>/<scenario>/<cam>_<t>.png. Fails on page errors.
//   node scripts/anim-graph-review-shots.mjs [--car aster_sedan,halden_suv] [--act enter,exit] [--cam side,rear] [--step 0.25] [--anchors]
//     [--limits on|off] [--markers] [--out anim-graph] [--port 5491] [--tier HIGH]
//   --limits off plays the raw (unclamped) bakes without the limit pass; --markers shows the joint-limit violation markers;
//   --out names the test-results folder (e.g. a before/after pair).
import { createRequire } from 'node:module';
import { existsSync, mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { resolve } from 'node:path';
import { createServer } from 'vite';

const root = fileURLToPath(new URL('..', import.meta.url));
// puppeteer-core comes from the Contracts game (CONTRACTS_DIR, as for npm run sync; default: its sibling checkout)
const contracts = process.env.CONTRACTS_DIR ? resolve(process.env.CONTRACTS_DIR, 'package.json') : fileURLToPath(new URL('../../../NightfallContractsWebXR-interaction/package.json', import.meta.url));
const require = createRequire(contracts);
const puppeteer = require('puppeteer-core');
const executablePath = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
const arg = (k, d) => { const i = process.argv.indexOf(`--${k}`); return i > 0 ? process.argv[i + 1] : d; };
const cars = arg('car', 'aster_sedan').split(','), acts = arg('act', 'enter').split(','), cams = arg('cam', 'side').split(',');
const stepS = +arg('step', '0.5'), anchors = process.argv.includes('--anchors'), only = arg('times', null)?.split(',').map(Number);
const port = +arg('port', '5491'), limits = arg('limits', 'on') !== 'off', markers = process.argv.includes('--markers'), out = arg('out', 'anim-graph');
const tier = arg('tier', null);
const server = await createServer({ root, logLevel: 'error', server: { host: '127.0.0.1', port, strictPort: true } });
await server.listen();
let browser; const errors = [];
try {
  browser = await puppeteer.launch({ executablePath, headless: true, args: ['--enable-webgl', '--ignore-gpu-blocklist', '--enable-unsafe-swiftshader'], defaultViewport: { width: 1100, height: 760 } });
  const page = await browser.newPage();
  page.on('pageerror', e => { errors.push(e.message); console.error('pageerror', e.message); });
  page.on('response', r => { const bad = r.status() >= 400 || (/\.(glb|json)$/.test(r.url().split('?')[0]) && /text\/html/.test(r.headers()['content-type'] || ''));
    if (bad) { errors.push(`${r.status()} ${r.url()}`); console.error('bad response', r.status(), r.url()); } }); page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
  await page.goto(`http://127.0.0.1:${port}/anim-graph.html?car=${cars[0]}&act=${acts[0]}${anchors ? '&anchors' : ''}${limits ? '' : '&limits=off'}${tier ? `&tier=${tier}` : ''}`, { waitUntil: 'load', timeout: 120000 });
  await page.waitForFunction(() => window.__review?.ready, { timeout: 120000 });
  await page.evaluate(m => window.__review.setViolations(m), markers);
  await page.addStyleTag({ content: 'aside,#timeline{display:none!important}' + (process.argv.includes('--ui') ? '' : '#message{display:none!important}') });
  for (const car of cars) {
    await page.evaluate(c => window.__review.setCar(c), car);
    for (const act of acts) {
      await page.evaluate(a => window.__review.play(a, { autoplay: false }), act);
      const { duration } = await page.evaluate(() => window.__review.state());
      const times = only || Array.from({ length: Math.floor(duration / stepS) + 1 }, (_, i) => +(i * stepS).toFixed(2));
      const dir = resolve(root, 'test-results', out, car, act); mkdirSync(dir, { recursive: true });
      const worst = { count: 0, deg: 0, at: '' };
      for (const cam of cams) {
        await page.evaluate(c => window.__review.setCamera(c), cam);
        for (const t of times) {
          await page.evaluate(t => window.__review.seek(t), t);
          await page.evaluate(() => window.__review.render());
          await page.screenshot({ path: resolve(dir, `${cam}_${t.toFixed(2).padStart(5, '0')}.png`) });
          for (const v of await page.evaluate(() => window.__review.violations())) {
            worst.count = Math.max(worst.count, v.count);
            if (v.worstDeg > worst.deg) { worst.deg = v.worstDeg; worst.at = `${v.worst} @ ${t.toFixed(2)} s`; }
          }
        }
      }
      const st = await page.evaluate(() => window.__review.state());
      console.log(`${car} ${act}: ${times.length * cams.length} frames, duration ${duration.toFixed(2)} s, limits ${limits ? 'on (clamped by the final pass)' : 'OFF (outside)'}: ` +
        `max ${worst.count} joints, worst ${worst.deg.toFixed(0)}° ${worst.at}; events: ${st.events.join(' | ')}`);
    }
  }
} finally {
  await browser?.close();
  await server.close();
}
if (errors.length) { console.error('page errors:\n' + [...new Set(errors)].join('\n')); process.exit(1); }
