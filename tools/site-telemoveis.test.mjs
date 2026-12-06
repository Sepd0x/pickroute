// The "Phones that work" guide (tools/site-phones.mjs, site/phones.json): node --test tools/site-telemoveis.test.mjs
// No network and no browser. Fails when the page is missing in a language or its hreflang, canonical or sitemap entry is,
// when the page doesn't show what the snapshot holds (the empty state with no models), when a model under 3 answers is listed,
// when a name from the stats reaches the page unescaped, when the check of /v1/phones lets a bad entry through, and when a
// word of the list would need a translation that changes with the data.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { clean, phonesHtml, readPhones, EMPTY, MIN, LINKS } from './site-phones.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const BASE = 'https://sepd0x.github.io/pickroute/';
const SLUG = 'phones-that-work';
const LANGS = [['', 'en'], ['pt-br/', 'pt-BR'], ['es/', 'es'], ['ru/', 'ru'], ['tr/', 'tr']];
const read = (f) => readFileSync(join(SITE, f), 'utf8');
const phone = (o = {}) => ({ brand: 'samsung', model: 'SM-S918B', os: 'android', yes: 2, no: 1, links: { usb: { yes: 2, no: 1 } }, ...o });
const snap = (phones, o = {}) => ({ v: 1, min: 3, updated: '2026-12-05', phones, total: { yes: 0, no: 0 }, ...o });
const rows = (html) => [...html.matchAll(/<tbody>([\s\S]*?)<\/tbody>/g)].flatMap((m) => m[1].match(/<tr>[\s\S]*?<\/tr>/g) || []);

test('Phones: the page is there in every language, with its canonical, the five hreflang and x-default, and in the sitemap', () => {
  const map = read('sitemap.xml'), txt = read('sitemap.txt'), llms = read('llms.txt');
  for (const [l, lang] of LANGS) {
    const html = read(`${l}${SLUG}/index.html`);
    assert.match(html, new RegExp(`<html lang="${lang}"`), `${l}: <html lang>`);
    assert.ok(html.includes(`<link rel="canonical" href="${BASE}${l}${SLUG}/">`), `${l}: canonical`);
    for (const [k, h] of LANGS) assert.ok(html.includes(`<link rel="alternate" hreflang="${h}" href="${BASE}${k}${SLUG}/">`), `${l}: hreflang ${h}`);
    assert.ok(html.includes(`<link rel="alternate" hreflang="x-default" href="${BASE}${SLUG}/">`), `${l}: x-default`);
    assert.ok(map.includes(`<loc>${BASE}${l}${SLUG}/</loc>`), `${l}: sitemap.xml`);
    assert.ok(txt.split(/\r?\n/).includes(`${BASE}${l}${SLUG}/`), `${l}: sitemap.txt`);
    // the guides' look and the links for a phone that didn't work
    assert.ok(html.includes('class="gtext"') && html.includes('assets/guide-reading.css'), `${l}: the guides' look`);
    for (const g of ['change-ip-with-phone/#set-it-up', 'cs2-iphone-hotspot/#set-it-up', 'cs2-mobile-data/']) assert.ok(html.includes(`href="../${g}"`), `${l}: link to ${g}`);
    assert.ok(html.includes('docs/FAQ.md#phone-and-connection'), `${l}: link to the FAQ`);
  }
  assert.ok(llms.includes(`${BASE}${SLUG}/`), 'llms.txt');
  assert.equal(read('index.html').match(new RegExp(`href="${SLUG}/"`, 'g'))?.length, 2, "the home's list and its footer");
});

test('Phones: the page shows what site/phones.json holds (the empty state while no model has 3 answers)', () => {
  const d = readPhones(SITE), html = read(`${SLUG}/index.html`);
  const listed = rows(html.slice(html.indexOf('<article'), html.indexOf('</article>')));
  assert.equal(listed.length, d.phones.length, 'one row per model in the snapshot');
  assert.equal(html.includes('ph-none'), d.phones.length === 0, 'the empty state only with no models');
  assert.ok(html.includes(`Phone models with ${d.min} or more answers: <samp>${d.phones.length}</samp>`));
});

test('Phones: the empty snapshot gives the empty state: 0 models, no table, how to add yours', () => {
  const html = phonesHtml(clean(EMPTY));
  assert.match(html, /class="ph-count ph-none"/);
  assert.match(html, /Phone models with 3 or more answers: <samp>0<\/samp>\. Last updated: <samp>–<\/samp>\./);
  assert.ok(html.includes('<a href="#add-your-phone">Add your phone</a>'));
  assert.ok(!html.includes('<table'), 'no table');
  assert.deepEqual(clean(EMPTY), { v: 1, min: 3, updated: null, phones: [], total: { yes: 0, no: 0 } });
  // the file in the repo is a v1 snapshot that passes the check as it is
  const raw = JSON.parse(read('phones.json'));
  assert.deepEqual(clean(raw), raw);
});

test('Phones: a model with 2 answers is not listed, one with 3 is', () => {
  const d = clean(snap([phone({ model: 'SM-A546B', yes: 1, no: 1, links: { usb: { yes: 1, no: 1 } } }), phone()]));
  assert.deepEqual(d.phones.map((p) => p.model), ['SM-S918B']);
  const html = phonesHtml(d);
  assert.ok(!html.includes('ph-none'));
  assert.ok(!html.includes('SM-A546B'));
  assert.equal(rows(html).length, 1);
  assert.ok(rows(html)[0].includes('<samp>Samsung SM-S918B</samp>'));
  assert.ok(rows(html)[0].includes('<td><samp>2</samp> / <samp>1</samp></td>'), 'USB tethering: 2 yes, 1 no');
  assert.ok(html.includes('Phone models with 3 or more answers: <samp>1</samp>. Last updated: <samp>2026-12-05</samp>.'));
  // a higher minimum from the server is kept; a lower one is not
  assert.equal(clean(snap([phone()], { min: 4 })).phones.length, 0);
  assert.equal(clean(snap([phone({ yes: 1, no: 0, links: {} })], { min: 1 })).phones.length, 0);
  assert.equal(MIN, 3);
});

test('Phones: HTML in a name is escaped on the page', () => {
  const html = phonesHtml({ ...clean(EMPTY), phones: [{ brand: '<b>x</b>', model: '"><script>alert(1)</script>', os: 'android', yes: 3, no: 0, links: {} }] });
  assert.ok(!html.includes('<script>') && !html.includes('<b>x</b>'));
  assert.ok(html.includes('&lt;b&gt;x&lt;/b&gt; &quot;&gt;&lt;script&gt;alert(1)&lt;/script&gt;'));
});

test('Phones: a name that reads as an address never reaches the page (the answers have no ID, anyone can send a name)', () => {
  const bad = ['Free skins at evil.gg', 'evil.gg', 'visit www skins', 'http skins', 'a.co'].map((model) => phone({ model, yes: 9, no: 0 }));
  const d = clean(snap([...bad, phone({ brand: 'x.com', yes: 9 }), phone({ yes: 3, no: 0 }), phone({ model: 'moto g(60)', brand: 'motorola', yes: 3, no: 0 }), phone({ model: 'Mi 9T Pro', brand: 'xiaomi', yes: 3, no: 0 })]));
  assert.deepEqual(d.phones.map((p) => p.model).sort(), ['Mi 9T Pro', 'SM-S918B', 'moto g(60)']);
  assert.ok(!/evil|www|http/i.test(phonesHtml(d)));
});

test('Phones: the check of /v1/phones drops anything that is not the expected shape', () => {
  assert.throws(() => clean({ ...snap([]), v: 2 }), /v1/);
  assert.throws(() => clean(null), /v1/);
  assert.throws(() => clean([]), /v1/);
  const good = phone({ yes: 4, no: 1, links: { usb: { yes: 3, no: 1 }, hotspot: { yes: 1, no: 0 } } });
  const bad = [
    phone({ brand: '<img src=x onerror=alert(1)>' }), phone({ model: 'A"B' }), phone({ model: 'x'.repeat(61) }), phone({ brand: ' samsung' }),
    phone({ brand: 'sam  sung' }), phone({ model: 'Galaxy\nS23' }), phone({ brand: 'Самсунг' }), phone({ brand: 5 }),
    phone({ os: 'windows' }), phone({ os: '__proto__' }), phone({ os: 'ios', model: 'iPhone 15' }),
    phone({ yes: -1, no: 5 }), phone({ yes: 2.5, no: 1 }), phone({ yes: '3', no: 0 }), phone({ yes: Infinity, no: 0 }), phone({ yes: 2 ** 60, no: 0 }),
    null, 'phone', [1, 2], 42,
  ];
  const d = clean(snap([...bad, good, { ...good, brand: 'SAMSUNG' }], { min: 'x', updated: '2026-13-40', total: { yes: -1, no: 0 } }));
  assert.equal(d.phones.length, 1, 'only the good entry, once (the same maker and model in other letters is the same phone)');
  assert.deepEqual(d.phones[0], { brand: 'samsung', model: 'SM-S918B', os: 'android', yes: 4, no: 1, links: { usb: { yes: 3, no: 1 }, hotspot: { yes: 1, no: 0 } } });
  assert.equal(d.min, 3);
  assert.equal(d.updated, null, 'a date that is not a real day');
  assert.deepEqual(d.total, { yes: 4, no: 1 }, 'a bad total is the sum of what is listed');
  // links: only the system's own, only counts that fit in the model's, never an unknown key
  const l = clean(snap([
    phone({ yes: 3, no: 0, links: { usb: { yes: 3, no: 0 }, iphone_usb: { yes: 3, no: 0 }, wifi: { yes: 1, no: 0 }, hotspot: { yes: 9, no: 0 } } }),
    { brand: 'apple', model: 'iPhone', os: 'ios', yes: 3, no: 2, links: { iphone_usb: { yes: 2, no: 2 }, usb: { yes: 1, no: 0 }, hotspot: { yes: '1', no: 0 } } },
    phone({ model: 'SM-G991B', yes: 3, no: 0, links: [{ yes: 3, no: 0 }] }),
  ]));
  assert.deepEqual(l.phones.map((p) => [p.model, p.links]), [['iPhone', { iphone_usb: { yes: 2, no: 2 } }], ['SM-G991B', {}], ['SM-S918B', { usb: { yes: 3, no: 0 } }]]);
  // an iPhone row: iOS, and the connections it can't have read as none
  const row = rows(phonesHtml(l))[0];
  assert.ok(row.startsWith('<tr><th scope="row"><samp>Apple iPhone</samp></th><td><samp>iOS</samp></td><td><samp>3</samp></td><td><samp>2</samp></td><td><samp>–</samp></td><td><samp>–</samp></td><td><samp>2</samp> / <samp>2</samp></td></tr>'), row);
  // what goes out is only the checked fields
  assert.deepEqual(Object.keys(clean(snap([{ ...good, imei: '123', name: 'x' }])).phones[0]).sort(), ['brand', 'links', 'model', 'no', 'os', 'yes']);
});

test('Phones: no word of the list changes with the data, and each one has its translation', () => {
  const sample = phonesHtml(clean(snap([phone({ yes: 7, no: 2, links: { usb: { yes: 5, no: 1 }, hotspot: { yes: 2, no: 1 } } }),
    { brand: 'apple', model: 'iPhone', os: 'ios', yes: 3, no: 0, links: { iphone_usb: { yes: 3, no: 0 } } }])));
  // the cells: only <samp> (left whole by tools/site-i18n.mjs), digits and signs
  for (const r of rows(sample)) assert.doesNotMatch(r.replace(/<samp>[\s\S]*?<\/samp>/g, '').replace(/<[^>]+>/g, ''), /\p{L}/u, r);
  // the table head is the key's words, so it is translated with an empty list too
  const head = [...sample.match(/<thead>[\s\S]*?<\/thead>/)[0].matchAll(/<th scope="col">([^<]+)<\/th>/g)].map((m) => m[1]);
  const key = [...sample.matchAll(/<dt>([^<]+)<\/dt>/g)].map((m) => m[1]);
  assert.deepEqual(head, key);
  assert.equal(head.length, 4 + LINKS.length);
  for (const lang of ['pt-br', 'es', 'ru', 'tr', 'de', 'pl']) {
    const d = JSON.parse(readFileSync(join(ROOT, 'tools', 'i18n', `${lang}.json`), 'utf8'));
    for (const h of head) assert.ok(d[SLUG]?.[h] ?? d.shared?.[h], `${lang}: "${h}"`);
    assert.ok(d[SLUG]['Phone models with 3 or more answers: <samp1/>. Last updated: <samp2/>.'], `${lang}: the count`);
  }
});
