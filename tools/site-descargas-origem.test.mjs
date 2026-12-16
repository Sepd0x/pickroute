// The site's Download buttons go through the stats Worker's link that counts the place they were clicked (worker/stats/src/get.js,
// /get?from=site&v=<tag>) only when that can't cost the download: only when the Worker's answer to the visit says it has that link
// (x-pickroute-get: 1, readable by the page through access-control-expose-headers). A Worker without /get (the one before it, or a
// rollback) answers 404 there, so with it the buttons must stay the links to GitHub. The README's buttons always go to GitHub.
// The site's script is run here as it is in the pages, in a stand-in browser that, like a real one, lets a page on another origin read
// only the headers the answer exposes. The new Worker's answers are the real Worker's (worker/stats/src/index.js on a fake D1).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';
import ingest, { SITE_ORIGIN } from '../worker/stats/src/index.js';
import { fakeD1 } from '../worker/stats/test/d1.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const rel = JSON.parse(readFileSync(join(SITE, 'release.json'), 'utf8'));
const EXE = `https://github.com/Sepd0x/pickroute/releases/download/${rel.tag}/${rel.asset}`;
const GET = `https://stats.cs2ipchanger.workers.dev/get?from=site&v=${rel.tag}`;
const HOME = readFileSync(join(SITE, 'index.html'), 'utf8');
const counterOf = (raw) => { const html = raw.replace(/\r\n/g, '\n'); return html.slice(html.indexOf('/* visit counter'), html.indexOf('/* a click on Download opens')); };

/** The real Worker's answer to the page's visit (over the per-IP limit with full: true). */
async function newWorker({ full = false } = {}) {
  const r = new Request('https://stats.cs2ipchanger.workers.dev/v1/site', { method: 'POST', headers: { origin: SITE_ORIGIN, 'content-type': 'text/plain;charset=UTF-8', 'user-agent': 'Mozilla/5.0', 'cf-connecting-ip': '198.51.100.7' },
    body: JSON.stringify({ v: 1, p: '/', r: '', e: 'view' }) });
  Object.defineProperty(r, 'cf', { value: { country: 'PT', asn: 3243 } });
  return ingest.fetch(r, { DB: fakeD1(), ...(full ? { RL_SITE: { limit: async () => ({ success: false }) } } : {}) });
}
/** The Worker before /get (and a rollback to it): the same answer without the header that announces /get. */
async function oldWorker(opts) {
  const res = await newWorker(opts);
  const h = new Headers(res.headers);
  h.delete('x-pickroute-get'); h.delete('access-control-expose-headers');
  return new Response(null, { status: res.status, headers: h });
}
/** What a page on another origin may read of an answer: the CORS-safelisted headers and the ones it exposes. */
const crossOrigin = (res) => {
  const open = new Set(['cache-control', 'content-language', 'content-length', 'content-type', 'expires', 'last-modified', 'pragma',
    ...String(res.headers.get('access-control-expose-headers') || '').toLowerCase().split(',').map((x) => x.trim()).filter(Boolean)]);
  return { status: res.status, headers: { get: (n) => (open.has(n.toLowerCase()) ? res.headers.get(n) : null) } };
};

/** Runs the page's counter in a stand-in browser with the answer given; then click(href, opts) says where the click went. */
async function page(answer, { dnt = false } = {}) {
  const beacons = [], fetches = [], listeners = [];
  const loc = { hostname: 'sepd0x.github.io', pathname: '/pickroute/', search: '', hash: '', href: 'https://sepd0x.github.io/pickroute/' };
  const ctx = {
    navigator: { sendBeacon: (u, b) => { beacons.push(JSON.parse(b).e); return true; }, doNotTrack: dnt ? '1' : null, globalPrivacyControl: false },
    location: loc, history: { state: null, replaceState() {} }, URLSearchParams, URL, encodeURIComponent,
    fetch: (u, o) => { fetches.push([u, JSON.parse(o.body).e]); return answer === 'down' ? Promise.reject(new TypeError('Failed to fetch')) : Promise.resolve(crossOrigin(answer)); },
    d: { referrer: '', addEventListener: (t, f) => { if (t === 'click') listeners.push(f); } },
  };
  ctx.window = ctx;
  vm.runInNewContext(`(function(){var d=this.d;${counterOf(HOME)}}).call(this)`, ctx);
  await new Promise((r) => setTimeout(r, 0));
  const click = (href, mods = {}) => {
    let prevented = false;
    const a = { href };
    const e = { target: { closest: () => a }, button: 0, ctrlKey: false, metaKey: false, shiftKey: false, altKey: false, defaultPrevented: false, ...mods,
      preventDefault() { prevented = true; this.defaultPrevented = true; } };
    loc.href = 'https://sepd0x.github.io/pickroute/';
    for (const f of listeners) f(e);
    return { prevented, to: prevented ? loc.href : href };
  };
  return { click, beacons, fetches };
}

const pages = () => {
  const out = [];
  const walk = (dir) => { for (const d of readdirSync(dir, { withFileTypes: true })) if (d.isDirectory() && existsSync(join(dir, d.name, 'index.html'))) { out.push(join(dir, d.name, 'index.html')); walk(join(dir, d.name)); } };
  walk(SITE);
  return [join(SITE, 'index.html'), ...out];
};

test('site Download, new Worker: its answer to the visit says it has /get, and a plain click goes through /get?from=site with the tag of release.json', async () => {
  const res = await newWorker();
  assert.equal(res.status, 204);
  assert.equal(crossOrigin(res).headers.get('x-pickroute-get'), '1', 'the page can read the header');
  const p = await page(res);
  assert.deepEqual(p.fetches.map((f) => f[1]), ['view'], 'the visit is sent once, by fetch');
  const c = p.click(EXE);
  assert.ok(c.prevented);
  assert.equal(c.to, GET);
  assert.deepEqual(p.beacons, ['download'], 'the Download click is still counted by page, as before');
  // Over the per-IP limit the new Worker still says it: the link works
  const busy = await newWorker({ full: true });
  assert.equal(busy.status, 429);
  assert.equal((await page(busy)).click(EXE).to, GET);
  // and /get on that same Worker is the 302 to the exe the button had
  const g = await ingest.fetch(new Request(GET, { headers: { 'user-agent': 'Mozilla/5.0' } }), { DB: fakeD1() });
  assert.equal(g.status, 302);
  assert.equal(g.headers.get('location'), EXE);
});

test('site Download, old Worker or a rollback (no /get): the click goes to GitHub as it always did', async () => {
  for (const full of [false, true]) {
    const res = await oldWorker({ full });
    const p = await page(res);
    assert.deepEqual(p.fetches.map((f) => f[1]), ['view'], 'the visit still counts');
    const c = p.click(EXE);
    assert.equal(c.prevented, false, `status ${res.status}`);
    assert.equal(c.to, EXE);
    assert.deepEqual(p.beacons, ['download']);
  }
  // A header the page can't read (not exposed) is the same as none
  const hidden = await newWorker();
  const h = new Headers(hidden.headers); h.delete('access-control-expose-headers');
  assert.equal((await page(new Response(null, { status: 204, headers: h }))).click(EXE).to, EXE);
});

test('site Download: with the Worker down, failing or blocked, the click goes to GitHub as it always did', async () => {
  for (const answer of ['down', new Response(null, { status: 500 }), new Response(null, { status: 503, headers: { 'x-pickroute-get': '1', 'access-control-expose-headers': 'x-pickroute-get' } })]) {
    const c = (await page(answer)).click(EXE);
    assert.equal(c.prevented, false, String(answer.status || answer));
    assert.equal(c.to, EXE);
  }
  // Do Not Track: nothing sent, nothing counted, the link to GitHub
  const p = await page(await newWorker(), { dnt: true });
  assert.deepEqual([p.fetches, p.beacons], [[], []]);
  assert.equal(p.click(EXE).to, EXE);
});

test('site Download: a click to open in a new tab, a middle click or another link is never taken over', async () => {
  const p = await page(await newWorker());
  for (const m of [{ ctrlKey: true }, { metaKey: true }, { shiftKey: true }, { altKey: true }, { button: 1 }, { defaultPrevented: true }]) assert.equal(p.click(EXE, m).prevented, false, JSON.stringify(m));
  for (const other of ['https://github.com/Sepd0x/pickroute', `https://github.com/Sepd0x/pickroute/releases/tag/${rel.tag}`, 'https://evil.example/releases/download/v1.2.3/Pickroute.exe?x']) assert.equal(p.click(other).prevented, false, other);
});

test('site Download: every page of the site, in every language, has the same counter, and its links stay the ones to GitHub', () => {
  const ref = counterOf(HOME);
  let n = 0;
  for (const f of pages()) {
    const html = readFileSync(f, 'utf8');
    if (!html.includes('/* visit counter')) continue;
    n++;
    const js = counterOf(html);
    assert.ok(js.includes("location.href='https://stats.cs2ipchanger.workers.dev/get?from=site&v='") && js.includes("r.headers.get('x-pickroute-get')==='1'"), f);
    assert.equal(js.replace(/\/\*[\s\S]*?\*\//g, ''), ref.replace(/\/\*[\s\S]*?\*\//g, ''), `${f}: the same counter as the home page`);
    // the address in the page is GitHub's: no script, a crawler or an AI reading the page gets the exe straight from GitHub
    assert.ok(!/href="https:\/\/stats\.cs2ipchanger\.workers\.dev\/get/.test(html), `${f}: a link to /get in the HTML`);
  }
  assert.ok(n >= 190, `only ${n} pages with the counter`);
});

test('README Download: every button goes straight to the exe on GitHub, never through the Worker (it may be older than the README)', () => {
  const md = readFileSync(join(ROOT, 'README.md'), 'utf8');
  assert.ok(!/href="https:\/\/stats\.cs2ipchanger\.workers\.dev\/get/.test(md), 'no /get link in the README');
  const buttons = [...md.matchAll(/<a href="([^"]+)">\s*<picture>\s*<source[^>]*download-button/g)].map((m) => m[1]);
  assert.deepEqual(buttons, [EXE, EXE]);
});
