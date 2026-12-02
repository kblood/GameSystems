import { existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import puppeteer from 'puppeteer-core';
import { createServer } from 'vite';

const executablePath = process.env.CHROME_PATH ||
  'C:/Program Files/Google/Chrome/Application/chrome.exe';
if (!existsSync(executablePath)) throw new Error('Set CHROME_PATH to Google Chrome');
const root = fileURLToPath(new URL('../', import.meta.url));
const server = await createServer({
  root, configFile: false, server: { host: '127.0.0.1', port: 0 },
});
let browser;
try {
  await server.listen();
  browser = await puppeteer.launch({
    executablePath, headless: true,
    args: ['--enable-gpu', '--ignore-gpu-blocklist', '--use-angle=d3d11', '--enable-precise-memory-info'],
  });
  const page = await browser.newPage();
  const url = server.resolvedUrls.local[0] + 'scripts/physics-spike.html';
  await page.goto(url);
  await page.waitForFunction(() => window.benchmark instanceof Promise);
  const result = await page.evaluate(() => window.benchmark);
  if (!result.renderer?.includes('RTX 3080 Ti')) {
    throw new Error('Expected RTX 3080 Ti, observed ' + result.renderer);
  }
  console.log(JSON.stringify(result, null, 2));
} finally {
  await browser?.close();
  await server.close();
}
