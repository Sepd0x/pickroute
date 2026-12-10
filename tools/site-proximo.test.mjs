// "Windows may warn you: what comes next" opens by the Download that was clicked, in a real browser: node --test tools/site-proximo.test.mjs
// Every Download for Windows has the box under it, and a click on Download opens it (the script between the home's /* shared */ marks).
// It used to open the wrong one: the header's Download looked for a box inside the link itself, found none and opened the first box
// of the page, which on a guide is the one in the side rail, hidden on a narrower window; and the home's last Download opened the box
// at the top of the page. These tests click every Download that shows, on the home and on the guides, at two window widths, and
// check that the box that opens is one you can see: the one nearest the button, or for the header's Download the one nearest the screen.
// SITE_DIR=<folder> runs them on another copy. Needs Playwright with Chrome or its Chromium (PLAYWRIGHT=<folder>, the repo, the
// global npm); without it the tests are skipped, never passed.
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, extname, join, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = resolve(process.env.SITE_DIR || join(ROOT, 'site'));
// the home, a guide with the side rail and the box in the text, the newest guide, and the same in another language
const PAGES = ['', 'cs2-ip-ban/', 'deadlock-server-picker/', 'de/', 'pt-br/change-ip-with-phone/'];
const WIDTHS = [[1440, 900], [1000, 800]];

async function findChromium() {
  const where = [process.env.PLAYWRIGHT, ROOT];
  const g = spawnSync('npm root -g', { encoding: 'utf8', shell: true });
  if (g.status === 0 && g.stdout.trim()) where.push(g.stdout.trim(), join(g.stdout.trim(), '@playwright', 'cli'));
  for (const w of where.filter(Boolean)) {
    try {
      const m = await import(pathToFileURL(createRequire(join(resolve(w), 'x.js')).resolve('playwright')).href);
      return m.chromium || m.default.chromium;
    } catch { /* not there */ }
  }
  return null;
}
const TYPES = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png', '.webp': 'image/webp', '.woff2': 'font/woff2', '.ico': 'image/x-icon', '.json': 'application/json' };
let browser = null, server = null, origin = '', why = '';
before(async () => {
  const chromium = await findChromium();
  if (!chromium) { why = 'no Playwright (PLAYWRIGHT=<folder with it>)'; return; }
  for (const o of [{ channel: 'chrome' }, {}]) { try { browser = await chromium.launch(o); break; } catch (e) { why = `Chromium did not start: ${e.message.split('\n')[0]}`; } }
  if (!browser) return;
  server = createServer((q, s) => {
    const p = decodeURIComponent(new URL(q.url, 'http://x').pathname);
    if (!p.startsWith('/pickroute/')) { s.writeHead(404); return s.end(); }
    let f = resolve(SITE, '.' + p.slice('/pickroute'.length));
    if (f !== SITE && !f.startsWith(SITE + sep)) { s.writeHead(404); return s.end(); }
    if (existsSync(f) && statSync(f).isDirectory()) f = join(f, 'index.html');
    if (!existsSync(f)) { s.writeHead(404); return s.end(); }
    s.writeHead(200, { 'content-type': TYPES[extname(f)] || 'application/octet-stream' });
    s.end(readFileSync(f));
  });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  origin = `http://127.0.0.1:${server.address().port}`;
});
after(async () => { await browser?.close(); server?.close(); });

// In the page: every Download that shows, clicked one at a time (the download itself is stopped), and what opened.
const clickAll = () => {
  const shows = (x) => x.offsetParent !== null && x.getBoundingClientRect().width > 0;
  const boxes = () => [...document.querySelectorAll('details.next')];
  const top = (x) => x.getBoundingClientRect().top + scrollY;
  const links = [...document.querySelectorAll('a[href]')].filter((a) => /\/releases\/(latest\/)?download\//.test(a.href) && shows(a));
  const out = [];
  for (const a of links) {
    for (const b of boxes()) b.open = false;
    const header = !!a.closest('header');
    // the header's Download is clicked at the top of the page, the others with the button in the middle of the screen
    if (header) scrollTo(0, 0); else a.scrollIntoView({ block: 'center' });
    a.click();
    const open = boxes().filter((b) => b.open);
    const seen = boxes().filter(shows);
    // how far a box is from the screen (0: on it)
    const off = (x) => { const r = x.getBoundingClientRect(); return r.bottom < 0 ? -r.bottom : r.top > innerHeight ? r.top - innerHeight : 0; };
    const byButton = [...seen].sort((x, y) => Math.abs(top(x) - top(a)) - Math.abs(top(y) - top(a)))[0];
    out.push({
      link: (header ? 'header ' : '') + a.textContent.trim().replace(/\s+/g, ' '),
      header,
      open: open.length,
      shows: !!open[0] && shows(open[0]),
      nearestScreen: !!open[0] && seen.length > 0 && off(open[0]) === Math.min(...seen.map(off)),
      nearest: !!open[0] && open[0] === byButton,
      anyShows: seen.length > 0,
    });
  }
  return out;
};

test('What comes next: a click on any Download opens a box you can see, by the button (the header\'s: one on the screen)', async (t) => {
  if (!browser) return t.skip(why);
  for (const [width, height] of WIDTHS) {
    const ctx = await browser.newContext({ viewport: { width, height }, locale: 'en-US', reducedMotion: 'reduce' });
    // only the site itself: no stats, no GitHub, and no 3D (the page goes on without it, and the test stays light)
    await ctx.route('**/*', (r) => (r.request().url().startsWith(origin + '/pickroute/') && !/scenes\.min\.js/.test(r.request().url()) ? r.continue() : r.abort()));
    // a click on Download would leave the page: the window stops it after the page's own listener has run
    await ctx.addInitScript(() => addEventListener('click', (e) => { if (e.target.closest?.('a[href*="/releases/"]')) e.preventDefault(); }));
    for (const p of PAGES) {
      const page = await ctx.newPage(), errs = [];
      page.on('pageerror', (e) => errs.push(String(e)));
      await page.goto(`${origin}/pickroute/${p}`, { waitUntil: 'load' });
      const got = await page.evaluate(clickAll);
      const where = `${p || 'home'} at ${width}px`;
      assert.ok(got.length >= 2, `${where}: ${got.length} Download buttons show (the header's and at least one more)`);
      assert.ok(got.some((g) => g.header), `${where}: the header's Download does not show`);
      for (const g of got) {
        if (!g.anyShows) continue;
        assert.equal(g.open, 1, `${where}, ${g.link}: ${g.open} boxes open`);
        assert.ok(g.shows, `${where}, ${g.link}: the box that opened is hidden`);
        if (g.header) assert.ok(g.nearestScreen, `${where}, ${g.link}: the box that opened is not the one nearest the screen`);
        else assert.ok(g.nearest, `${where}, ${g.link}: the box that opened is not the one by the button`);
      }
      assert.deepEqual(errs, [], `${where}: errors`);
      await page.close();
    }
    await ctx.close();
  }
});
