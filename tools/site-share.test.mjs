// The share page (site/share/, every language) and its reader (site/assets/js/share-code.js): node --test tools/site-share.test.mjs
// Fails when the page reads a code otherwise than the app (src/Core/ShareCode.cs: the codes the app makes, a newer version, a
// cut code, an unknown field, a code too big, a bad region id or name), when a crosshair is decoded or drawn wrong, when a value
// from the link could reach the page as HTML, or when any script on the page could send anything (the code is after "#" so it
// never leaves the browser; nothing may build a request from it). In a real browser (Playwright, found as the other site tests
// find it; skipped without it): the codes are shown, a name made of HTML stays text, and no request leaves the page's own site.
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, extname, join, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { TOOL_PAGES } from './site-i18n.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const require = createRequire(import.meta.url);
const S = require('../site/assets/js/share-code.js');
const read = (f) => readFileSync(join(SITE, f), 'utf8').replace(/\r\n/g, '\n');
const LANGS = ['', 'pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/'];
const b64 = (s) => Buffer.from(s, 'utf8').toString('base64url');
const preset = (o, v = 1) => `r${v}.${b64(JSON.stringify(o))}`;
const xh = (o, v = 1) => `x${v}.${b64(JSON.stringify(o))}`;

// made by the app (tests/PartilharTests.cs makes the same)
const R = 'r1.eyJnIjo3MzAsIm4iOiJNYWRyaWQgb25seSIsImsiOlsibWFkIiwiY29udGluZW50OkV1cm9wZSJdfQ';
const X = 'x1.eyJuIjoiazFuZydzIEFXUCIsImMiOiJDU3ZiUHViT3EzN3pUR3F0c1BUUDVRVHJwNUNCNHhGWGlLUkxmekpzbTQ5WlJlIn0';
const XH = 'CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe';
const damaged = { kind: 'error', why: 'damaged' };

test('Share: the codes the app makes read as the app shows them', () => {
  const r = S.read(R);
  assert.equal(r.kind, 'preset');
  assert.equal(r.gameName, 'CS2');
  assert.equal(r.name, 'Madrid only');
  assert.equal(r.mode, 'keep');
  assert.deepEqual(r.ids, ['mad', 'continent:Europe']);
  // "mad" is Valve's short code, not one of the app's ids: it is named as not in the list
  assert.deepEqual(r.ids.map((id) => S.region(id, 730)), [{ id: 'mad', unknown: true }, { continent: 'Europe' }]);
  const n = S.counts(r);
  assert.ok(n.total > 20 && n.allowed > 3 && n.allowed < n.total && n.allowed + n.blocked === n.total, JSON.stringify(n));
  assert.deepEqual(n.unknown, ['mad']);
  const x = S.read(X);
  assert.equal(x.kind, 'crosshair');
  assert.equal(x.name, "k1ng's AWP");
  assert.equal(x.cs2, XH);
  // a block preset with the app's region ids (a city and its country), one Valve no longer lists turned back into words
  const b = S.read(preset({ g: 730, n: 'EU', b: ['los-angeles-us', 'sao-paulo-br'] }));
  assert.equal(b.kind, 'preset');
  assert.equal(b.mode, 'block');
  assert.deepEqual(b.ids.map((id) => S.region(id, 730)), [{ city: 'Los Angeles', id: 'los-angeles-us', unknown: true }, { city: 'Sao Paulo', id: 'sao-paulo-br', unknown: true }]);
  // nothing it names is in the list, so it blocks nothing: every region stays allowed
  const nb = S.counts(b);
  assert.deepEqual(nb, { allowed: nb.total, total: nb.total, blocked: 0, unknown: ['los-angeles-us', 'sao-paulo-br'] });
  assert.deepEqual(S.region('frankfurt-germany', 730), { city: 'Frankfurt', id: 'frankfurt-germany' });
  assert.equal(S.region('hong-kong-hong-kong', 730).city, 'Hong Kong');
  assert.equal(S.region('stockholm-sweden', 730).city, 'Stockholm');
  const fra = S.counts(S.read(preset({ g: 730, n: 'No Frankfurt', b: ['frankfurt-germany'] })));
  assert.equal(fra.blocked, 1);
  assert.equal(fra.allowed, fra.total - 1);
  // the other two games, and a block list that is empty: every region stays on
  for (const [g, name] of [[570, 'Dota 2'], [1422450, 'Deadlock']]) {
    const o = S.read(preset({ g, n: 'All on', b: [] }));
    assert.equal(o.gameName, name);
    assert.deepEqual(o.ids, []);
  }
  // in the whole link, in a message around it, and after a "#"
  for (const t of [S.link(R), `Pickroute regions preset “Madrid only” (CS2): ${S.link(R)}`, `#${R}`]) assert.equal(S.read(t).name, 'Madrid only', t);
  assert.equal(S.link(R), `https://sepd0x.github.io/pickroute/share/#${R}`);
});

test('Share: a newer version asks to update; a cut, odd or missing code is damaged or just no code', () => {
  assert.deepEqual(S.read(preset({ g: 730, n: 'EU', b: [] }, 2)), { kind: 'error', why: 'newer' });
  assert.deepEqual(S.read(xh({ n: 'a', c: XH }, 17)), { kind: 'error', why: 'newer' });
  assert.deepEqual(S.read(preset({ g: 730, n: 'EU', b: [] }, 0)), damaged);
  for (const cut of [R.slice(0, 30), R.slice(0, -1), X.slice(0, 40), 'r1.eyJnIjo3', 'x1.']) assert.deepEqual(S.read(cut), damaged, cut);
  for (const none of ['', '   ', 'faq', 'how', 'r1', 'pickroute']) assert.deepEqual(S.read(none), { kind: 'none' }, none);
  // a code glued to a word is not a code (the app's lookbehind)
  assert.deepEqual(S.read('ab' + R), { kind: 'none' });
  assert.equal(S.read('ab ' + R).name, 'Madrid only');
  // not base64url, not UTF-8, not a JSON object
  assert.deepEqual(S.read('r1.' + Buffer.from([0xff, 0xfe, 0x80, 0x81, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89, 0x8a]).toString('base64url')), damaged);
  assert.deepEqual(S.read('r1.' + b64('[1,2,3,4,5,6,7,8,9,10,11]')), damaged);
  assert.deepEqual(S.read('r1.' + b64('{"g":730,"n":"EU","b":[],}')), damaged);
  // a key twice is refused, never the last one taken
  assert.deepEqual(S.read('r1.' + b64('{"g":730,"n":"EU","n":"Other","b":[]}')), damaged);
  // a BOM before the JSON is fine, as in the app
  assert.equal(S.read('r1.' + b64('\ufeff{"g":730,"n":"EU","b":[]}')).name, 'EU');
});

test('Share: only the fields the app writes, each checked', () => {
  const ok = { g: 730, n: 'EU', k: ['frankfurt-germany'] };
  assert.equal(S.read(preset(ok)).kind, 'preset');
  // extra keys, both lists, neither list
  assert.deepEqual(S.read(preset({ ...ok, z: 1 })), damaged);
  assert.deepEqual(S.read(preset({ ...ok, b: [] })), damaged);
  assert.deepEqual(S.read(preset({ g: 730, n: 'EU' })), damaged);
  assert.deepEqual(S.read(xh({ n: 'a', c: XH, id: 'x' })), damaged);
  // the game: a whole number Pickroute knows
  assert.deepEqual(S.read(preset({ ...ok, g: 440 })), { kind: 'error', why: 'game' });
  assert.deepEqual(S.read(preset({ ...ok, g: '730' })), damaged);
  assert.deepEqual(S.read('r1.' + b64('{"g":730.0,"n":"EU","k":["mad"]}')), damaged);
  assert.deepEqual(S.read('r1.' + b64('{"g":7.3e2,"n":"EU","k":["mad"]}')), damaged);
  // keep lists can't be empty; continents only in a keep list
  assert.deepEqual(S.read(preset({ ...ok, k: [] })), damaged);
  assert.equal(S.read(preset({ ...ok, k: ['continent:Middle East'] })).kind, 'preset');
  assert.deepEqual(S.read(preset({ g: 730, n: 'EU', b: ['continent:Europe'] })), damaged);
  assert.deepEqual(S.read(preset({ ...ok, k: ['continent:Mars'] })), damaged);
  // bad region ids: upper case, a dash at an end, too short or long, a space, a number, twice
  for (const id of ['Frankfurt-germany', '-mad', 'mad-', 'm', 'a'.repeat(65), 'sao paulo', 'mad_x', '𝐚b', 7, null])
    assert.deepEqual(S.read(preset({ ...ok, k: [id] })), damaged, String(id));
  assert.deepEqual(S.read(preset({ ...ok, k: ['mad', 'mad'] })), damaged);
  // lowercase letters of any script are an id (the app's slug keeps them)
  assert.equal(S.read(preset({ ...ok, k: ['são-paulo-br', 'москва-россия', 'a'.repeat(64)] })).kind, 'preset');
  // names: one line, no spaces round it, not empty, 48 for a preset and 60 for a crosshair (as .NET trims and counts)
  for (const n of ['', ' ', ' EU', 'EU ', '\u00a0EU', 'EU\u3000', 'E\nU', 'E\u0007U', 'E\u0085U', 'x'.repeat(49), 5, null])
    assert.deepEqual(S.read(preset({ ...ok, n })), damaged, JSON.stringify(n));
  assert.equal(S.read(preset({ ...ok, n: 'x'.repeat(48) })).name.length, 48);
  assert.equal(S.read(preset({ ...ok, n: '\ufeffEU' })).kind, 'preset');   // .NET's Trim keeps U+FEFF
  assert.equal(S.read(xh({ n: 'x'.repeat(60), c: XH })).kind, 'crosshair');
  assert.deepEqual(S.read(xh({ n: 'x'.repeat(61), c: XH })), damaged);
  // the crosshair code: exactly one, whole, that decodes
  for (const c of [` ${XH}`, `${XH} `, XH.slice(0, -1), XH.slice(0, -1) + (XH.endsWith('e') ? 'f' : 'e'), 'CSGO-abcde', 'x'.repeat(65), 5])
    assert.deepEqual(S.read(xh({ n: 'a', c })), damaged, String(c));
});

test('Share: the size limits come before anything is decoded', () => {
  const ids = Array.from({ length: 121 }, (_, i) => `r${i}x`);
  assert.deepEqual(S.read(preset({ g: 730, n: 'EU', b: ids })), damaged, '121 ids');
  assert.equal(S.read(preset({ g: 730, n: 'EU', b: ids.slice(0, 120) })).ids.length, 120);
  // the decoded JSON at most 3072 bytes, the base64url part at most 4096 characters (3072 bytes), the text at most 16 KB
  const sized = (bytes) => {
    const ids = Array.from({ length: 120 }, (_, i) => `id${i}`.padEnd(Math.floor((bytes - 24) / 120) - 3, 'x'));
    const o = { g: 730, n: 'EU', b: ids };
    for (let i = 0, more = bytes - Buffer.byteLength(JSON.stringify(o)); i < more; i++) ids[i] += 'y';
    assert.equal(Buffer.byteLength(JSON.stringify(o)), bytes);
    return o;
  };
  assert.equal(preset(sized(3072)).length, 3 + 4096);
  assert.equal(S.read(preset(sized(3072))).ids.length, 120, 'exactly 3072 bytes');
  assert.deepEqual(S.read(preset(sized(3073))), damaged, 'one byte more');
  assert.deepEqual(S.read('r1.' + 'A'.repeat(4097)), damaged, 'code over 4096');
  assert.deepEqual(S.read('x'.repeat(16 * 1024 + 1 - R.length) + ' ' + R), damaged, 'text over 16 KB');
});

test('Share: crosshair codes decode as csgo-sharecode, convert to the code CS2 imports, and draw inside their box', () => {
  const c = S.decodeXh(XH);
  assert.ok(c && c.format === 'cs2');
  assert.equal(S.encodeXh(c), XH, 'a CS2 code comes back the same');
  for (const [k, v] of Object.entries({ style: 2, dot: true, t: false, r: 255, g: 0, b: 0, a: 255, gap: 0, length: 5, thickness: 1, screenHeight: 768 })) assert.equal(c[k], v, k);
  // an older CSGO- code (legacy, from csgo-sharecode's tests) is shown as a CS2 code
  const old = 'CSGO-O4Jsi-V36wY-rTMGK-9w7qF-jQ8WB';
  const o = S.read(xh({ n: 'Old', c: old }));
  assert.equal(o.kind, 'crosshair');
  assert.match(o.cs2, /^CS[A-HJ-Za-fh-km-z2-9]{44}$/);
  assert.notEqual(o.cs2, old);
  assert.ok(S.decodeXh(o.cs2), 'the converted code decodes');
  // a match share code is not a crosshair
  assert.equal(S.decodeXh('CSGO-L9WSZ-ODm6A-JkW4c-tw3Zt-BFNEN'), null);
  // the preview: every rectangle inside the box, the outline first
  for (const box of [22, 64, 176]) for (const s of S.shapes(c, box, 6)) assert.ok(s.x >= 0 && s.y >= 0 && s.x + s.w <= box && s.y + s.h <= box, `${box}: ${JSON.stringify(s)}`);
  const outlined = S.shapes({ ...c, outlineMode: 1 }, 176, 6);
  assert.ok(outlined[0].outline && !outlined[outlined.length - 1].outline);
  // dot only: one square, no bars
  assert.equal(S.shapes({ ...c, style: 6, dot: false }, 176, 6).length, 1);
});

test('Share: the city names are Valve\'s, by the app\'s region id, written by tools/site-share-regions.mjs', async () => {
  const { describe, slug } = await import('./site-share-regions.mjs');
  assert.deepEqual(describe('Datapacket Frankfurt (Germany)', 50), { city: 'Frankfurt', country: 'Germany' });
  assert.deepEqual(describe('Sterling (Virginia)', -77.43), { city: 'Sterling', country: 'United States' });
  assert.deepEqual(describe('Stockholm - Kista (Sweden)', 17.9), { city: 'Stockholm', country: 'Sweden' });
  assert.deepEqual(describe('Hong Kong', 113.9), { city: 'Hong Kong', country: 'Hong Kong' });
  assert.deepEqual(describe('London (England)', -0.13), { city: 'London', country: 'United Kingdom' });
  assert.equal(slug('Sao Paulo-Brazil'), 'sao-paulo-brazil');
  assert.equal(slug('Tokyo-Japan'), 'tokyo-japan');
  const src = read('assets/js/share-code.js');
  const lists = JSON.parse(src.match(/var REGIONS = (\{[\s\S]*?\});/)[1]);
  for (const g of ['730', '570', '1422450']) assert.ok(lists[g]?.length > 20, `${g}: ${lists[g]?.length} regions`);
  for (const id of ['frankfurt-germany', 'sterling-united-states', 'london-united-kingdom', 'tokyo-japan', 'sao-paulo-brazil']) assert.ok(S.region(id, 730).city && !S.region(id, 730).unknown, id);
  const { continent, regionsOf } = await import('./site-share-regions.mjs');
  assert.equal(continent('Germany', 8, 50), 'Europe');
  assert.equal(continent('Atlantis', -40, 30), 'North America');
  // a pop with no relay is not a region (the app leaves it out), and two pops of one city are one region
  assert.deepEqual(regionsOf({ pops: {
    fra: { desc: 'Frankfurt (Germany)', geo: [8.68, 50.12], relays: [{ ipv4: '192.0.2.1' }] },
    dfra: { desc: 'Datapacket Frankfurt (Germany)', geo: [50.11, 8.68], relays: [{ ipv4: '192.0.2.2' }] },
    fsn: { desc: 'Hetzner Falkenstein (Germany)', geo: [12.37, 50.48], relays: [] } } }), [['frankfurt-germany', 'Frankfurt', 0]]);
});

test('Share: Save image draws a card of the crosshair in the browser, its name as canvas text, under a safe file name', () => {
  const calls = [];
  const ctx = new Proxy({}, { get: (o, k) => (k in o ? o[k] : (k === 'measureText' ? (s) => ({ width: s.length * 30 }) : (...a) => calls.push([k, ...a]))), set: (o, k, v) => { o[k] = v; return true; } });
  const canvas = { getContext: () => ctx };
  const x = S.read(X), look = { bg: 'black', side: 'black', line: 'gray', ink: 'white', ink3: 'gray', accent: 'blue', disp: 'sans-serif', mono: 'monospace', label: 'Crosshair · CS2' };
  assert.equal(S.drawCard(canvas, x.xh, '<img src=x onerror=alert(1)>', x.cs2, look), true);
  assert.equal(canvas.width, 1200);
  const texts = calls.filter((c) => c[0] === 'fillText').map((c) => c[1]).join(' ');
  for (const w of ['<img', 'Pickroute', 'Crosshair · CS2', x.cs2.slice(0, 24)]) assert.ok(texts.includes(w), w);
  assert.ok(calls.filter((c) => c[0] === 'fillRect').length > 5, 'the crosshair is drawn');
  assert.equal(S.fileName("k1ng's AWP"), 'pickroute-crosshair-k1ng-s-awp.png');
  assert.equal(S.fileName('../../<script>'), 'pickroute-crosshair-script.png');
  assert.equal(S.fileName('日本'), 'pickroute-crosshair.png');
  assert.equal(S.fileName('Ñandú'), 'pickroute-crosshair-nandu.png');
});

// ------------------------------------------------------------ the page
const pagesOf = () => LANGS.map((l) => [`${l}share/index.html`, read(`${l}share/index.html`)]);
const scripts = (h) => [...h.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/g)].map((m) => ({ attrs: m[1], body: m[2] }));

test('Share: the page is in every language, translated, with its own words for the script, and no 3D world', () => {
  assert.deepEqual(TOOL_PAGES, ['share']);
  for (const [f, h] of pagesOf()) {
    assert.match(h, /<script src="(\.\.\/)+assets\/js\/share-code\.js"><\/script>/, f);
    // no 3D world: the loading line every page has is ended at once by the page's script
    assert.ok(!h.includes('world.min.js') && !h.includes('class="gw"') && !/__ldGet\(/.test(h.replace(/w\.__ldGet=function/, '')), `${f}: the 3D world is on the share page`);
    assert.ok(h.includes('if(window.__ldEnd)__ldEnd();'), `${f}: the loading line is not ended`);
    for (const id of ['got', 'bad', 'how-h', 'got-copy', 'xh-copy', 'xh-save', 'xh-big', 'cnt-on', 'cnt-off', 'open-preset', 'open-xh']) assert.ok(h.includes(`id="${id}"`), `${f}: #${id}`);
    // the link card: Discord and the rest never see the "#", so it is the site's card, with its own title
    assert.match(h, /<meta property="og:image" content="https:\/\/sepd0x\.github\.io\/pickroute\/img\/social-preview\.png\?v=[^"]+">/, f);
    assert.ok(h.includes('<meta name="twitter:card" content="summary_large_image">'), f);
    if (!f.startsWith('share/')) assert.ok(!h.includes('content="Shared from Pickroute'), `${f}: the card's title is in English`);
    if (f.startsWith('share/')) continue;
    // nothing of the page's own English left: the heading, the script's words
    assert.ok(!h.includes('>Share a CS2 region preset or crosshair<'), `${f}: the heading is in English`);
    for (const w of ['This link is damaged. Ask for it again.', 'Keeps only these regions on:', 'Copy link<']) assert.ok(!h.includes(w), `${f}: "${w}" in English`);
  }
  // indexed, in the sitemap in every language, but not a guide (not in the guides' lists)
  const map = read('sitemap.xml');
  for (const l of LANGS) assert.ok(map.includes(`<loc>https://sepd0x.github.io/pickroute/${l}share/</loc>`), `${l}share/ in sitemap.xml`);
  assert.ok(!read('index.html').match(/<!--guides-->[\s\S]*?<!--\/guides-->/)[0].includes('href="share/"'));
});

test('Share: a value from the link only ever reaches the page as text', () => {
  const xss = S.read(preset({ g: 730, n: '<img src=x onerror=alert(1)>', k: ['continent:Asia'] }));
  assert.equal(xss.name, '<img src=x onerror=alert(1)>', 'the name is kept as it came, to be shown as text');
  const html = /\.innerHTML|\.outerHTML|insertAdjacentHTML|document\.write|\beval\(|new Function|setAttribute\(\s*['"]on|\.on[a-z]+\s*=/;
  assert.doesNotMatch(read('assets/js/share-code.js'), html, 'share-code.js writes HTML');
  for (const [f, h] of pagesOf()) for (const s of scripts(h)) if (s.body.includes('ShareCode')) {
    assert.doesNotMatch(s.body, html, `${f}: the page's script writes HTML`);
    assert.match(s.body, /el\('h1',null,r\.name\)/, `${f}: the name goes in as text`);
  }
});

test('Share: nothing on the page sends the code, and nothing builds a request from the address', () => {
  // a saved picture is a link to a blob made in the page (a.href=URL.createObjectURL(...)), the only address it may set
  const NET = /\bfetch\s*\(|XMLHttpRequest|sendBeacon|WebSocket|EventSource|new\s+Image\b|importScripts|\bimport\s*\(|window\.open|location\.(assign|replace|href\s*=)|location\s*=|history\.(pushState|replaceState)|\.src\s*=|\.href\s*=(?!URL\.createObjectURL\()|\.action\s*=|\.submit\s*\(|stats\.|workers\.dev/;
  assert.doesNotMatch(read('assets/js/share-code.js'), NET, 'share-code.js');
  for (const [f, h] of pagesOf()) {
    // the two scripts every page of the site has, copied from the home in the same language: the loading line (its __ldGet
    // reads the 3D script, never called here) and the shared part (copy, the picture viewer and the visit counter, which
    // sends the page's path, its referrer's host and "view", never the address after "#"). Checked as copies, then left out.
    const lang = f.replace(/share\/index\.html$/, ''), home = read(`${lang}index.html`);
    const loading = (/<script>\n\/\* the loading screen:[\s\S]*?<\/script>/.exec(home) || [''])[0];
    const shared = home.match(/\/\* shared \*\/([\s\S]*?)\/\* \/shared \*\//)[1];
    assert.ok(loading && h.includes(loading), `${f}: the loading line is not the home's`);
    assert.ok(h.includes(`<script>\n(function(){\n  var d=document;${shared}/* /shared */\n})();\n</script>`), `${f}: the shared part is not the home's`);
    assert.match(shared, /var pg=location\.pathname\.replace/, 'the counter counts the path');
    assert.match(shared, /JSON\.stringify\(\{v:1,p:pg,r:rf,e:ev\}\)/, 'the counter sends the path, the referrer host and the event only');
    // and the parts tools/site-i18n.mjs puts on every page (the language picker and the line that offers the browser's
    // language): fixed addresses of the other languages, never the "#"
    const own = h.replace(loading, '').replace(shared, '').replace(/<!--i18n(:[a-z]+)?-->[\s\S]*?<!--\/i18n\1-->/g, (m) => {
      assert.doesNotMatch(m, /location\.hash|\bfetch\s*\(|sendBeacon|XMLHttpRequest|WebSocket/, `${f}: the language parts`);
      return '';
    });
    for (const s of scripts(own)) {
      if (/type="application\/ld\+json"/.test(s.attrs)) continue;
      // a script from somewhere else, or one the site doesn't own
      const src = /src="([^"]+)"/.exec(s.attrs)?.[1];
      if (src) { assert.match(src, /^(\.\.\/)+assets\/js\/(share-code|footer-fold|site-navigation)\.js$/, `${f}: ${src}`); continue; }
      assert.doesNotMatch(s.body, NET, `${f}: an inline script can send something`);
      // the address is read in one place, and only given to the reader
      for (const m of s.body.matchAll(/location\.hash/g)) assert.equal(s.body.slice(m.index - 7, m.index + 23), 'S.read(location.hash.slice(1))', `${f}: location.hash used elsewhere`);
    }
    for (const js of ['footer-fold.js', 'site-navigation.js']) assert.doesNotMatch(read(`assets/js/${js}`), NET, js);
    // no form, no iframe, no picture from somewhere else
    assert.ok(!/<(form|iframe|object|embed)\b/.test(h), `${f}: a form or a frame`);
  }
});

// ------------------------------------------------------------ in a browser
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
const TYPES = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png', '.webp': 'image/webp', '.woff2': 'font/woff2', '.ico': 'image/x-icon' };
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

test('Share in a browser: the codes are shown, a name of HTML stays text, and nothing leaves the site', async (t) => {
  if (!browser) return t.skip(why);
  const XSS = preset({ g: 570, n: '<img src=x onerror="window.__x=1">', k: ['continent:Asia'] });
  for (const [lang, code, check] of [
    ['', R, async (p) => {
      assert.equal(await p.textContent('#got-name'), 'Madrid only');
      assert.equal(await p.locator('#got-list li').count(), 2);
      assert.match(await p.textContent('#cnt-on'), /^Allows \d+ of \d+ regions$/);
      assert.match(await p.textContent('#got-list'), /Not in Valve's list for this game/);
    }],
    ['pt-br/', X, async (p) => {
      assert.equal(await p.textContent('#got-name'), "k1ng's AWP");
      assert.equal(await p.textContent('#xh-code'), XH);
      assert.equal(await p.textContent('#got-kind'), 'Mira');
      // the canvas has the crosshair's red on it
      assert.ok(await p.evaluate(() => { const c = document.getElementById('xh-big'), d = c.getContext('2d').getImageData(0, 0, c.width, c.height).data; for (let i = 0; i < d.length; i += 4) if (d[i] > 200 && d[i + 1] < 40 && d[i + 3] > 200) return true; return false; }));
    }],
    ['ru/', XSS, async (p) => {
      assert.equal(await p.textContent('#got-name'), '<img src=x onerror="window.__x=1">');
      assert.equal(await p.locator('#got img').count(), 0);
      assert.equal(await p.evaluate(() => window.__x), undefined);
    }],
    ['es/', R.slice(0, 30), async (p) => { assert.equal(await p.isVisible('#bad'), true); assert.equal(await p.isVisible('#got'), false); assert.ok((await p.textContent('#bad')).length > 10); }],
    ['', '', async (p) => { assert.equal(await p.isVisible('#got'), false); assert.equal(await p.textContent('h1'), 'Share a CS2 region preset or crosshair'); }],
  ]) {
    const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, locale: 'en-US' });
    const page = await ctx.newPage(), out = [], errs = [];
    page.on('request', (r) => { if (!r.url().startsWith(origin + '/pickroute/') || (code && r.url().includes(code.slice(3, 24)))) out.push(r.url()); });
    page.on('pageerror', (e) => errs.push(String(e)));
    await page.goto(`${origin}/pickroute/${lang}share/${code ? `#${code}` : ''}`, { waitUntil: 'networkidle' });
    await check(page);
    assert.deepEqual(out, [], `${lang}: requests that leave the site or carry the code`);
    assert.deepEqual(errs, [], `${lang}: errors`);
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), `${lang}: wider than the phone`);
    await ctx.close();
  }
});
