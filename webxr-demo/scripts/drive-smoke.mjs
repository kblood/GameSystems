import assert from 'node:assert/strict';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createServer, preview } from 'vite';
import { closeSmokeResources } from './smoke-cleanup.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const require = createRequire(import.meta.url);
const contracts = fileURLToPath(new URL('../../../NightfallContractsWebXR-interaction/', import.meta.url));
const puppeteer = require(require.resolve('puppeteer-core', { paths: [root, contracts] }));
const executablePath = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
if (!executablePath) throw new Error('Set CHROME_PATH to a Chromium executable');
const output = resolve(root, 'test-results/drive');
mkdirSync(output, { recursive: true });

const network = { host: '127.0.0.1', port: 5319, strictPort: true };
const dev = process.argv.includes('--dev');
const server = dev ? await createServer({ root, server: network }) : await preview({ root, preview: network });
let browser, page;
const errors = [], checks = [];
try {
  if (dev) await server.listen();
  browser = await puppeteer.launch({
    executablePath, headless: true,
    args: ['--enable-webgl', '--ignore-gpu-blocklist', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'],
    defaultViewport: { width: 1100, height: 720 },
  });
  page = await browser.newPage();
  page.on('pageerror', error => errors.push(error.message));
  page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
  page.on('response', response => { if (response.status() >= 400) errors.push(`${response.status()} ${response.url()}`); });
  await page.goto('http://127.0.0.1:5319/drive.html', { waitUntil: 'networkidle0' });
  await page.waitForFunction(() => window.__driveLab?.ready &&
    window.__driveLab.dynamics.state('aster').wheels.filter(w => w.grounded).length === 4, { timeout: 30000 });
  checks.push('real Aster GLB has four grounded wheels at spawn');
  await page.select('#tier', 'minimal');
  await page.click('[data-wheel="FL"]');
  await page.waitForFunction(() => /^FL punctured/.test(document.querySelector('#tire-status').textContent));
  await page.waitForFunction(() => /^FL flat/.test(document.querySelector('#tire-status').textContent), { timeout: 30000 });
  const wheelShape = () => page.evaluate(() => {
    const mesh = window.__driveLab.mesh;
    return {
      left: mesh.getObjectByName('Wheel_FL__Rubber_Tire').scale.x,
      right: mesh.getObjectByName('Wheel_FR__Rubber_Tire').scale.x,
      hub: mesh.getObjectByName('Steer_FL').position.y,
    };
  });
  const flat = await wheelShape();
  assert.ok(flat.left < flat.right && flat.hub < 0.32);
  await page.click('#repair-tires');
  await page.waitForFunction(() => /^FL intact/.test(document.querySelector('#tire-status').textContent));
  const fixed = await wheelShape();
  assert.equal(fixed.left, fixed.right);
  assert.ok(fixed.hub > flat.hub);
  await page.select('#tier', 'high');
  await page.click('#reset');
  checks.push('wheel control punctures and deflates the front-left tire, including visual sag, and repair restores it');
  const start = await page.evaluate(() => window.__driveLab.camera.position.z);
  await page.keyboard.down('w');
  await page.waitForFunction(() => window.__driveLab.dynamics.state('aster').speed > 5, { timeout: 30000 });
  assert.ok(await page.evaluate(z => window.__driveLab.camera.position.z > z + 1, start));
  assert.ok(Number(await page.$eval('#speed', element => element.value)) > 12);
  checks.push('native acceleration moves the chassis, dashboard and chase camera');
  await page.keyboard.down('a');
  await page.keyboard.down('Space');
  await page.waitForFunction(() => window.__driveLab.vehicle.state('aster').controls.handbrake &&
    window.__driveLab.dynamics.state('aster').steerRad > 0.1, { timeout: 30000 });
  await page.keyboard.up('Space');
  await page.keyboard.up('a');
  await page.keyboard.up('w');
  checks.push('native steering and space handbrake reach the vehicle core');
  for (const tier of ['medium', 'low', 'minimal', 'high']) {
    await page.select('#tier', tier);
    await page.waitForFunction(value => window.__driveLab.dynamics.state('aster').tier === value, {}, tier);
    assert.equal(await page.evaluate(() => window.__driveLab.dynamics.body('aster') === null), tier === 'minimal');
    assert.ok(await page.evaluate(() => window.__driveLab.dynamics.state('aster').speed > 2));
  }
  checks.push('dashboard changes all tiers while driving and restores the rigid body with momentum');
  await page.click('#reset');
  await page.keyboard.down('w');
  await page.waitForFunction(() => window.__driveLab.reports.some(hit => hit.speed > 5), { timeout: 60000 });
  await page.keyboard.up('w');
  assert.ok(await page.evaluate(() => window.__driveLab.dynamics.state('aster').health < 1));
  assert.match(await page.$eval('#message', element => element.textContent), /Impact|destroyed|fire/i);
  await page.screenshot({ path: resolve(output, 'wall-impact.png') });
  checks.push('track barrier causes real collision damage and reports impact in the dashboard');
  assert.deepEqual(errors, []);
  checks.push('no browser, asset or HTTP errors');
  writeFileSync(resolve(output, 'report.json'), JSON.stringify({ passed: true, checks, errors }, null, 2));
  console.log(JSON.stringify({ passed: true, checks, output }, null, 2));
} catch (error) {
  const state = await page?.evaluate(() => {
    const lab = window.__driveLab;
    return lab ? { vehicle: lab.dynamics.state('aster'), impacts: lab.reports } : null;
  }).catch(() => null);
  if (page) await page.screenshot({ path: resolve(output, 'failure.png') }).catch(() => {});
  writeFileSync(resolve(output, 'report.json'), JSON.stringify({ passed: false, checks, errors, state, failure: error.stack }, null, 2));
  throw error;
} finally {
  await closeSmokeResources({ browser, server, dev, onForced: () => console.warn('Closed stalled owned test browser') });
}
