// The site's Download buttons and the README's: they go through the stats Worker's link that counts the place they were clicked
// (worker/stats/src/get.js, /get?from=site|readme&v=<tag>) only when that can't cost the download. The site's script is run here as it
// is in the pages, with a stand-in browser: the Worker answered the visit, didn't, answered with an error, a new-tab click, Do Not Track.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const rel = JSON.parse(readFileSync(join(SITE, 'release.json'), 'utf8'));
const EXE = `https://github.com/Sepd0x/pickroute/releases/download/${rel.tag}/${rel.asset}`;
const GET = `https://stats.cs2ipchanger.workers.dev/get?from=site&v=${rel.tag}`;
const counterOf = (html) => html.slice(html.indexOf('/* visit counter'), html.indexOf('/* a click on Download opens'));

/** Runs the page's counter in a stand-in browser; then click(href, opts) says what the click did. */
async function page(html, { answer = 204, dnt = false } = {}) {
  const beacons = [], fetches = [], listeners = [];
  const loc = { hostname: 'sepd0x.github.io', pathname: '/pickroute/', search: '', hash: '', href: 'https://sepd0x.github.io/pickroute/' };
  const ctx = {
    navigator: { sendBeacon: (u, b) => { beacons.push(JSON.parse(b).e); return true; }, doNotTrack: dnt ? '1' : null, globalPrivacyControl: false },
    location: loc, history: { state: null, replaceState() {} }, URLSearchParams, URL, encodeURIComponent,
    fetch: (u, o) => { fetches.push([u, JSON.parse(o.body).e]); return answer === 'down' ? Promise.reject(new TypeError('Failed to fetch')) : Promise.resolve({ status: answer }); },
    d: { referrer: '', addEventListener: (t, f) => { if (t === 'click') listeners.push(f); } },
  };
  ctx.window = ctx;
  vm.runInNewContext(`(function(){var d=this.d;${counterOf(html)}}).call(this)`, ctx);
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

test('site Download: with the stats Worker answering the visit, a plain click goes through /get?from=site with the tag of release.json', async () => {
  const html = readFileSync(join(SITE, 'index.html'), 'utf8');
  const p = await page(html);
  assert.deepEqual(p.fetches.map((f) => f[1]), ['view'], 'the visit is sent once, by fetch');
  const c = p.click(EXE);
  assert.ok(c.prevented);
  assert.equal(c.to, GET);
  assert.deepEqual(p.beacons, ['download'], 'the Download click is still counted by page, as before');
  // Over the per-IP limit the Worker is up: the link still works
  assert.equal((await page(html, { answer: 429 })).click(EXE).to, GET);
});

test('site Download: with the Worker down, failing or blocked, the click goes to GitHub as it always did', async () => {
  const html = readFileSync(join(SITE, 'index.html'), 'utf8');
  for (const answer of ['down', 500, 503]) {
    const c = (await page(html, { answer })).click(EXE);
    assert.equal(c.prevented, false, String(answer));
    assert.equal(c.to, EXE);
  }
  // Do Not Track: nothing sent, nothing counted, the link to GitHub
  const p = await page(html, { dnt: true });
  assert.deepEqual([p.fetches, p.beacons], [[], []]);
  assert.equal(p.click(EXE).to, EXE);
});

test('site Download: a click to open in a new tab, a middle click or another link is never taken over', async () => {
  const p = await page(readFileSync(join(SITE, 'index.html'), 'utf8'));
  for (const m of [{ ctrlKey: true }, { metaKey: true }, { shiftKey: true }, { altKey: true }, { button: 1 }, { defaultPrevented: true }]) assert.equal(p.click(EXE, m).prevented, false, JSON.stringify(m));
  for (const other of ['https://github.com/Sepd0x/pickroute', `https://github.com/Sepd0x/pickroute/releases/tag/${rel.tag}`, 'https://evil.example/releases/download/v1.2.3/Pickroute.exe?x']) assert.equal(p.click(other).prevented, false, other);
});

test('site Download: every page of the site, in every language, has the same counter, and its links stay the ones to GitHub', () => {
  const ref = counterOf(readFileSync(join(SITE, 'index.html'), 'utf8')).replace(/\/\*t\*\/'[^']*'/g, '');
  let n = 0;
  for (const f of pages()) {
    const html = readFileSync(f, 'utf8');
    if (!html.includes('/* visit counter')) continue;
    n++;
    assert.ok(counterOf(html).includes("location.href='https://stats.cs2ipchanger.workers.dev/get?from=site&v='"), f);
    // the address in the page is GitHub's: no script, a crawler or an AI reading the page gets the exe straight from GitHub
    assert.ok(!/href="https:\/\/stats\.cs2ipchanger\.workers\.dev\/get/.test(html), `${f}: a link to /get in the HTML`);
  }
  assert.ok(n >= 190, `only ${n} pages with the counter`);
  assert.ok(ref.length > 0);
});

test('README Download: the two buttons go through /get?from=readme with the tag of release.json; the line under them is the link to GitHub', () => {
  const md = readFileSync(join(ROOT, 'README.md'), 'utf8');
  const buttons = [...md.matchAll(/href="(https:\/\/stats\.cs2ipchanger\.workers\.dev\/get[^"]*)"/g)].map((m) => m[1]);
  assert.deepEqual(buttons, [`https://stats.cs2ipchanger.workers.dev/get?from=readme&amp;v=${rel.tag}`, `https://stats.cs2ipchanger.workers.dev/get?from=readme&amp;v=${rel.tag}`]);
  // With the Worker down, the exe is one link away, under the first button
  assert.ok(md.includes(`<!--rel:line--><a href="${EXE}">${rel.asset}</a>`));
});
