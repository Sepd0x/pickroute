#!/usr/bin/env node
// The images Discord shows under "Playing" (src/Core/DiscordLook.cs, DiscordText.Images): 512 x 512 PNGs made from the logo and the
// site's 3D renders, written to site/img/discord (Discord takes them from there by URL, so they work with anyone's application ID)
// and src/Assets/Discord (the app's preview draws the same files, without asking the internet).
//
//   node tools/discord-images.mjs
//
// Needs Playwright with its Chromium, found as tools/site-renders.mjs finds it (PLAYWRIGHT=<folder>, the repo or the global npm).

import { spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { copyFileSync, mkdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = fileURLToPath(new URL('../', import.meta.url));
const SITE = join(ROOT, 'site', 'img', 'discord');
const APP = join(ROOT, 'src', 'Assets', 'Discord');
const SIZE = 512;

// The app's colours (src/Theme.xaml): Bg, Surface, Good, Faint, the logo's own blues
const BG = '#0B0B0C', SURFACE = '#131314', GOOD = '#46C58A';

const data = (file, type) => `data:${type};base64,${readFileSync(join(ROOT, file)).toString('base64')}`;

// Only the "protected" shield: Discord never says "not protected" (it would tell everyone when the home IP is out)
const shield = () => `
<svg viewBox="0 0 100 100" width="${SIZE}" height="${SIZE}" xmlns="http://www.w3.org/2000/svg">
  <circle cx="50" cy="50" r="50" fill="${SURFACE}"/>
  <path d="M50 18 L74 27 V48 C74 63 64 74 50 80 C36 74 26 63 26 48 V27 Z" fill="${GOOD}" fill-opacity="0.16"
        stroke="${GOOD}" stroke-width="5" stroke-linejoin="round"/>
  <path d="M39 49 L47 57 L62 41" fill="none" stroke="${GOOD}" stroke-width="6" stroke-linecap="round" stroke-linejoin="round"/>
</svg>`;

/** A square crop of a render: the picture moved and scaled so (x, y, side) of the original fills the square. */
const crop = (file, type, w, x, y, side) => `
<div style="width:${SIZE}px;height:${SIZE}px;overflow:hidden;position:relative;background:${BG}">
  <img src="${data(file, type)}" style="position:absolute;width:${(w * SIZE) / side}px;left:${(-x * SIZE) / side}px;top:${(-y * SIZE) / side}px">
</div>`;

const images = {
  'logo.png': `<div style="width:${SIZE}px;height:${SIZE}px;background:${BG};display:grid;place-items:center">
                 <img src="${data('docs/assets/logo.svg', 'image/svg+xml')}" style="width:${SIZE * 0.62}px;height:${SIZE * 0.62}px"></div>`,
  // The tower and the route over it, from the site's poster, cut close so it still reads at Discord's 60-80 px (no screen with an
  // IP in it)
  'route.png': crop('site/img/poster-1920.webp', 'image/webp', 1920, 1300, 100, 440),
  'servers.png': crop('site/img/world-racks.webp', 'image/webp', 1250, 0, 0, 1250),
  'shield-on.png': shield(),
  // No image: fully transparent. With no large_image at all Discord draws the application's icon there (Pickroute's logo), so
  // "No image" sends this one instead and nothing shows
  'blank.png': `<div style="width:${SIZE}px;height:${SIZE}px"></div>`,
};

async function playwright() {
  const where = [process.env.PLAYWRIGHT, ROOT];
  const g = spawnSync('npm root -g', { encoding: 'utf8', shell: true });
  if (g.status === 0 && g.stdout.trim()) where.push(g.stdout.trim());
  for (const w of where.filter(Boolean)) {
    try {
      const m = await import(pathToFileURL(createRequire(join(resolve(w), 'x.js')).resolve('playwright')).href);
      return m.chromium || m.default.chromium;
    } catch { /* not there */ }
  }
  console.error('No Playwright. In any folder: npm i playwright@1.64.1 && npx playwright@1.64.1 install chromium, then PLAYWRIGHT=<that folder> node tools/discord-images.mjs');
  process.exit(1);
}

const chromium = await playwright();
const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: SIZE, height: SIZE }, deviceScaleFactor: 1 });
mkdirSync(SITE, { recursive: true });
mkdirSync(APP, { recursive: true });
for (const [name, html] of Object.entries(images)) {
  await page.setContent(`<!doctype html><html><body style="margin:0;background:transparent">${html}</body></html>`, { waitUntil: 'load' });
  await page.screenshot({ path: join(SITE, name), clip: { x: 0, y: 0, width: SIZE, height: SIZE }, omitBackground: true });
  copyFileSync(join(SITE, name), join(APP, name));
  console.log(name);
}
await browser.close();
