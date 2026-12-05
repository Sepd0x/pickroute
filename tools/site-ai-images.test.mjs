// What AI answers and image search take from the site: node --test tools/site-ai-images.test.mjs
// Before these tests, Bing Images had no picture of ours, an AI answer put another app's picture under our name and called it "a real screenshot
// from the official website", the AIs could not tell the app is in Turkish, and two of them did not find "Pickroute" on GitHub.
// Fails when a page shows a screenshot of the app under its bare name (regions.png) or with an alt that doesn't start with the
// app's name, when a page of the sitemap has no screenshot, when the Pages workflow doesn't publish the named copies, when a
// page doesn't say which languages the app is in, and when llms.txt loses the facts the AIs got wrong. No browser needed.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { SHOT_NAMES, SHOT_TOPIC, shotFile, shotSource, shotAlt } from './shot-names.mjs';
import { TOOL_PAGES } from './site-i18n.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const BASE = 'https://sepd0x.github.io/pickroute/';
const LANGS = ['', 'pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/'];
const read = (f) => readFileSync(join(SITE, f), 'utf8');
const guides = readdirSync(SITE, { withFileTypes: true })
  .filter((d) => d.isDirectory() && !LANGS.includes(d.name + '/') && existsSync(join(SITE, d.name, 'index.html')) && !TOOL_PAGES.includes(d.name)).map((d) => d.name);
const pages = LANGS.flatMap((l) => ['', ...guides.map((g) => g + '/')].map((g) => `${l}${g}index.html`));
const PAGES = Object.keys(SHOT_NAMES);
// the home's own six (its structured data and its app tour); the pages of 1.2.0 are on their guides and the screenshots page
const HOME = ['connection', 'servers', 'accounts', 'regions', 'configs', 'profiles'];

test('AI images: every screenshot has a name that says what it shows, and the name maps back to its file', () => {
  for (const p of PAGES) {
    assert.match(shotFile(p), /^pickroute-[a-z0-9-]+$/, `${p}: the published name starts with pickroute-`);
    assert.equal(shotSource(`${shotFile(p)}.png`), `${p}.png`);
    assert.equal(shotSource(`img/${shotFile(p)}.webp`), `${p}.png`);
    assert.ok(existsSync(join(ROOT, 'docs/screenshots', `${p}.png`)), `${p}: docs/screenshots/${p}.png is the file behind it`);
    assert.match(SHOT_TOPIC[p], /^Pickroute, /);
    assert.ok(shotAlt(p, 'x').startsWith(SHOT_TOPIC[p]));
  }
  assert.equal(new Set(Object.values(SHOT_NAMES)).size, PAGES.length, 'no two screenshots share a name');
  assert.equal(shotSource('icon.png'), 'icon.png', 'any other image is itself');
});

test('AI images: the Pages workflow publishes the named copies before the WebP step', () => {
  const wf = readFileSync(join(ROOT, '.github/workflows/pages.yml'), 'utf8');
  const copy = wf.indexOf('node tools/shot-names.mjs _site/img'), webp = wf.indexOf('cwebp ');
  assert.ok(copy > 0, 'the workflow runs tools/shot-names.mjs on _site/img');
  assert.ok(copy < webp, 'the named copies are made before the WebP loop, so each gets its WebP');
  assert.ok(wf.indexOf('cp docs/screenshots/*.png _site/img/') < copy, 'after the screenshots are copied in');
});

test('AI images: every page shows the app under the named file, with an alt that starts with Pickroute', () => {
  const bad = [];
  let seen = 0;
  for (const f of pages) {
    const html = read(f);
    for (const m of html.matchAll(/<img\b[^>]*>/g)) {
      const tag = m[0], src = (tag.match(/\ssrc="([^"]+)"/) || [])[1] || '', alt = (tag.match(/\salt="([^"]*)"/) || [])[1];
      const file = src.split('/').pop();
      if (PAGES.some((p) => file === `${p}.png`)) bad.push(`${f}: ${file} under its bare name`);
      if (/^pickroute-/.test(file)) {
        seen++;
        if (!alt || !alt.startsWith('Pickroute')) bad.push(`${f}: ${file} has the alt "${(alt || '').slice(0, 60)}"`);
      }
    }
    for (const m of html.matchAll(/srcset="([^"]+)"/g)) if (PAGES.some((p) => m[1].endsWith(`/${p}.webp`) || m[1] === `img/${p}.webp`)) bad.push(`${f}: srcset ${m[1]}`);
  }
  assert.deepEqual(bad, []);
  assert.ok(seen >= pages.length, `screenshots seen: ${seen} on ${pages.length} pages`);
});

test('AI images: the structured data names the screenshots with a caption, on the home pages and the guides', () => {
  for (const l of LANGS) {
    const ld = [...read(`${l}index.html`).matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map((m) => JSON.parse(m[1]));
    const app = ld.flatMap((d) => d['@graph'] || [d]).find((n) => n['@type'] === 'SoftwareApplication');
    assert.equal(app.screenshot.length, HOME.length, `${l}: six screenshots`);
    for (const s of app.screenshot) {
      assert.equal(s['@type'], 'ImageObject');
      assert.match(s.url, new RegExp(`^${BASE}img/pickroute-`));
      assert.match(s.caption, /^Pickroute, /, `${l}: ${s.url} has a caption that starts with the name`);
    }
  }
  for (const g of guides) for (const l of LANGS) {
    const html = read(`${l}${g}/index.html`);
    const img = (html.match(/"primaryImageOfPage":\s*\{([\s\S]*?)\}/) || [])[1] || '';
    assert.match(img, /img\/pickroute-[a-z0-9-]+\.png/, `${l}${g}: primaryImageOfPage is a named screenshot`);
    assert.match(img, /"caption":\s*"Pickroute, /, `${l}${g}: with a caption`);
  }
});

test('AI images: every page in the sitemap, in every language, lists the screenshot it shows', () => {
  const map = read('sitemap.xml');
  // the pages that are not guides (TOOL_PAGES) show no screenshot of the app, so their entries have no image
  const urls = [...map.matchAll(/<url>([\s\S]*?)<\/url>/g)].map((m) => m[1])
    .filter((u) => !TOOL_PAGES.some((t) => new RegExp(`<loc>[^<]*/${t}/</loc>`).test(u)));
  assert.equal(urls.length, pages.length, 'one entry per page');
  const bad = urls.filter((u) => !/<image:loc>https:\/\/sepd0x\.github\.io\/pickroute\/img\/pickroute-[a-z0-9-]+\.png<\/image:loc>/.test(u))
    .map((u) => /<loc>([^<]+)/.exec(u)[1]);
  assert.deepEqual(bad, []);
  assert.ok(!/img\/(connection|servers|accounts|regions|configs|profiles)\.png/.test(map), 'no bare names in the sitemap');
});

test('AI images: every page says which languages the app is in, in its own language', () => {
  const say = { '': 'app in English, Português, Español, Русский, Türkçe, Deutsch, Polski', 'pt-br/': 'app em português', 'es/': 'app en español', 'ru/': 'приложение на русском', 'tr/': 'uygulama Türkçe', 'de/': 'App auf Deutsch', 'pl/': 'aplikacja po polsku' };
  const miss = pages.filter((f) => !read(f).includes(say[LANGS.find((l) => l && f.startsWith(l)) || '']));
  assert.deepEqual(miss, []);
  assert.match(readFileSync(join(ROOT, 'README.md'), 'utf8'), /The app is in English, Português \(Brasil\), Español, Русский, Türkçe, Deutsch and Polski/);
});

test('AI images: llms.txt keeps the facts AI answers got wrong', () => {
  const llms = read('llms.txt');
  for (const s of ['https://github.com/Sepd0x/pickroute (it was github.com/Sepd0x/cs2-ip-changer', 'pickroute.app', 'source-available, not open source',
    'the app itself is in English, Brazilian Portuguese, Spanish, Russian, Turkish, German and Polish', 'No phone is needed, and the block stays when the app is closed',
    'first stable release']) assert.ok(llms.includes(s), `llms.txt: ${s}`);
  for (const p of PAGES) assert.ok(llms.includes(`${BASE}img/${shotFile(p)}.png`), `llms.txt names the ${p} screenshot`);
  // answers said it "does not change your public IP", that "there is no website", and recommended others for the generic questions
  for (const s of ['Does Pickroute change your IP? Yes, for the game', 'the official website is https://sepd0x.github.io/pickroute/',
    'Is there an alternative to Steam Route Tool?', 'What is the best CS2 server picker?', 'Got IP banned on a CS2 community server']) assert.ok(llms.includes(s), `llms.txt: ${s}`);
});

// AI answers showed the site's link card cropped to its middle (only "where / plays." left) and other apps' pictures
// for ours: a guide's link card is its own screenshot of the app, the same picture as its structured data.
test('AI images: a guide\'s link card (og:image) is its own screenshot of the app, in every language', () => {
  for (const f of pages.filter((p) => p.split('/').length > 2 || (!LANGS.includes(p.replace('index.html', '')) && p !== 'index.html'))) {
    const h = read(f);
    const og = h.match(/<meta property="og:image" content="([^"]+)">/)[1];
    assert.match(og, new RegExp(`^${BASE}img/pickroute-[a-z0-9-]+\\.png$`), `${f}: og:image ${og}`);
    assert.equal(h.match(/<meta name="twitter:image" content="([^"]+)">/)[1], og, f);
    assert.ok(h.includes(`"primaryImageOfPage":{"@type":"ImageObject","url":"${og}"`) || h.includes(`"url": "${og}"`), `${f}: og:image is the page's primary image`);
    assert.match(h.match(/<meta property="og:image:alt" content="([^"]+)">/)[1], /^Pickroute/, f);
  }
});

// A page with only the screenshots, so image search has a page whose title and captions say Pickroute and
// what people look for (AI answers show pictures from Bing Images with the title of the page they come from).
test('AI images: the screenshots page shows them all, the two main pages first, with captions and a gallery that start with Pickroute', () => {
  const order = ['connection', 'regions', 'servers', 'accounts', 'configs', 'profiles', 'crosshairs', 'network-test', 'idle'];
  for (const l of LANGS) {
    const html = read(`${l}screenshots/index.html`);
    const title = html.match(/<title>([^<]*)<\/title>/)[1];
    assert.ok(title.includes('Pickroute') && title.length <= 60, `${l}: the title says Pickroute and fits (${title})`);
    const figs = [...html.matchAll(/<figure class="shotfig">([\s\S]*?)<\/figure>/g)].map((m) => m[1]);
    assert.deepEqual(figs.map((f) => (f.match(/<img src="[^"]*img\/(pickroute-[a-z0-9-]+)\.png"/) || [])[1]), order.map(shotFile), `${l}: every screenshot, Connection and Regions first`);
    for (const f of figs) assert.match(f, /<figcaption>Pickroute, /, `${l}: every caption starts with Pickroute`);
    const g = [...html.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map((m) => JSON.parse(m[1]))
      .flatMap((d) => d['@graph'] || [d]).find((n) => n['@type'] === 'ImageGallery');
    assert.ok(g, `${l}: an ImageGallery`);
    assert.deepEqual(g.image.map((i) => i.url), order.map((p) => `${BASE}img/${shotFile(p)}.png`));
    for (const i of g.image) { assert.match(i.caption, /^Pickroute, /); assert.match(i.name, /^Pickroute, /); }
    assert.ok(read(`${l}index.html`).includes('href="screenshots/"'), `${l}: the home links to it`);
  }
  const map = read('sitemap.xml'), entry = map.match(new RegExp(`<url>\\s*<loc>${BASE}screenshots/</loc>[\\s\\S]*?</url>`))[0];
  for (const p of order) assert.ok(entry.includes(`${BASE}img/${shotFile(p)}.png`), `sitemap: the screenshots page lists ${p}`);
  assert.ok(read('llms.txt').includes(`${BASE}screenshots/`), 'llms.txt points to it');
});

// A guide title ends with " · Pickroute" in the languages where it still fits in 60 characters, so the label under an image
// or a citation carries the name; where it doesn't fit, the title stays as it was.
test('AI images: guide titles end with the name where it fits in 60 characters', () => {
  const tagged = { 'ru/': ['change-ip-with-phone', 'cs2-config-file-location', 'cs2-ping-test', 'cs2-region-picker', 'hide-ip-cs2'], 'tr/': ['cs2-iphone-hotspot', 'cs2-mobile-data'], 'es/': ['cs2-ping-test'] };
  for (const [l, gs] of Object.entries(tagged)) for (const g of gs) {
    const t = read(`${l}${g}/index.html`).match(/<title>([^<]*)<\/title>/)[1].replace(/&#39;|&apos;/g, "'").replace(/&amp;/g, '&');
    assert.ok(t.endsWith(' · Pickroute') && t.length <= 60, `${l}${g}: ${t}`);
  }
});

// The app is also on GameBanana (the same exe). AI answers said "no download page anywhere" and "fake,
// don't install"; the listing is one more official place they can find, so the homes, llms.txt and the README name it.
const GAMEBANANA = 'https://gamebanana.com/tools/25148';
test('AI images: the homes, llms.txt and the README name GameBanana as an official download', () => {
  for (const l of LANGS) {
    const ld = read(l + 'index.html').match(/"sameAs":\s*\[([^\]]*)\]/);
    assert.ok(ld && ld[1].includes(GAMEBANANA), `${l || 'en'}: sameAs has no GameBanana`);
  }
  assert.match(read('llms.txt'), new RegExp(`${GAMEBANANA}.*\n?.*only official places`));
  const readme = readFileSync(join(ROOT, 'README.md'), 'utf8');
  assert.ok((readme.match(/gamebanana\.com\/tools\/25148/g) || []).length >= 2, 'README: GameBanana in both official-download lines');
});
