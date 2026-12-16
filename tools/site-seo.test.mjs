// What search engines and AI answers read on the site: node --test tools/site-seo.test.mjs
// No browser needed. Fails when a guide is missing from the places a crawler finds it (the home's list, the footer, the
// sitemap in every language, llms.txt), when a title or a description is too long to show whole in a result, when the
// structured data of a page is not valid JSON or its FAQ differs from the page, when the questions people really search
// (Search Console) lose their page, and when the IndexNow step of the Pages workflow and the key file disagree.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { cpSync, existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { TOOL_PAGES } from './site-i18n.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const BASE = 'https://sepd0x.github.io/pickroute/';
const LANGS = ['', 'pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/'];
const read = (f) => readFileSync(join(SITE, f), 'utf8');
const guides = readdirSync(SITE, { withFileTypes: true })
  .filter((d) => d.isDirectory() && !LANGS.includes(d.name + '/') && existsSync(join(SITE, d.name, 'index.html')) && !TOOL_PAGES.includes(d.name)).map((d) => d.name);
const plain = (s) => s.replace(/&amp;/g, '&').replace(/&#39;|&apos;/g, "'").replace(/&quot;/g, '"').replace(/&lt;/g, '<').replace(/&gt;/g, '>');
const jsonLd = (html) => [...html.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map((m) => JSON.parse(m[1]));
const nodes = (html) => jsonLd(html).flatMap((d) => d['@graph'] || [d]);

test('SEO: every guide is in the home list, the footer, llms.txt and the sitemap in the four languages', () => {
  assert.ok(guides.length >= 10, `guides found: ${guides.length}`);
  const home = read('index.html'), llms = read('llms.txt'), map = read('sitemap.xml');
  // the home's list is four groups, one list each
  const list = [...home.matchAll(/<ul class="guides"[^>]*>[\s\S]*?<\/ul>/g)].map((m) => m[0]).join('\n'), footer = home.match(/<footer>[\s\S]*?<\/footer>/)[0];
  const miss = [];
  for (const g of guides) {
    if (!list.includes(`href="${g}/"`)) miss.push(`${g}: not in the home's guide list`);
    if (!footer.includes(`href="${g}/"`)) miss.push(`${g}: not in the footer`);
    if (!llms.includes(`${BASE}${g}/`)) miss.push(`${g}: not in llms.txt`);
    for (const l of LANGS) {
      if (!map.includes(`<loc>${BASE}${l}${g}/</loc>`)) miss.push(`${l}${g}: not in sitemap.xml`);
      if (!existsSync(join(SITE, l, g, 'index.html'))) miss.push(`${l}${g}: no page`);
    }
  }
  assert.deepEqual(miss, []);
  // the numbers of the list run 01, 02, ... with no gap and no repeat
  const nums = [...list.matchAll(/<span class="n">(\d+)<\/span>/g)].map((m) => +m[1]);
  assert.deepEqual(nums, nums.map((_, i) => i + 1), 'the home list is numbered in order');
  assert.equal(nums.length, guides.length, 'one row per guide');
});

test('SEO: titles fit in 60 characters and descriptions in 155, in every language, and no two pages share one', () => {
  const bad = [], seen = new Map();
  for (const l of LANGS) for (const p of ['', ...guides.map((g) => g + '/')]) {
    const f = `${l}${p}index.html`, html = read(f);
    const title = plain(html.match(/<title>([^<]*)<\/title>/)[1]), desc = plain(html.match(/<meta name="description" content="([^"]*)"/)[1]);
    if (title.length > 60) bad.push(`${f}: title ${title.length}`);
    if (desc.length > 155) bad.push(`${f}: description ${desc.length}`);
    if (desc.length < 70) bad.push(`${f}: description only ${desc.length}`);
    for (const [kind, v] of [['title', title], ['description', desc]]) {
      const k = `${l}|${kind}|${v}`;
      if (seen.has(k)) bad.push(`${f}: same ${kind} as ${seen.get(k)}`);
      seen.set(k, f);
    }
    if (!html.includes(`<link rel="canonical" href="${BASE}${l}${p}">`)) bad.push(`${f}: canonical`);
  }
  assert.deepEqual(bad, []);
});

test('SEO: the tool pages (share) also fit a result whole, in every language', () => {
  const bad = [];
  for (const l of LANGS) for (const p of TOOL_PAGES) {
    const f = `${l}${p}/index.html`, html = read(f);
    const title = plain(html.match(/<title>([^<]*)<\/title>/)[1]), desc = plain(html.match(/<meta name="description" content="([^"]*)"/)[1]);
    if (title.length > 60) bad.push(`${f}: title ${title.length}`);
    if (desc.length > 155) bad.push(`${f}: description ${desc.length}`);
    if (desc.length < 70) bad.push(`${f}: description only ${desc.length}`);
  }
  assert.deepEqual(bad, []);
});

test('SEO: the structured data of every page is valid, and each FAQ question in it is on the page', () => {
  const bad = [];
  for (const l of LANGS) for (const p of ['', ...guides.map((g) => g + '/')]) {
    const f = `${l}${p}index.html`, html = read(f);
    let all;
    try { all = nodes(html); } catch (e) { bad.push(`${f}: JSON-LD does not parse (${e.message.slice(0, 60)})`); continue; }
    const faq = all.find((n) => n['@type'] === 'FAQPage');
    if (!faq) { bad.push(`${f}: no FAQPage`); continue; }
    const text = plain(html.replace(/<script[\s\S]*?<\/script>/g, '').replace(/<[^>]+>/g, ''));
    for (const q of faq.mainEntity) {
      if (!q.acceptedAnswer?.text) bad.push(`${f}: no answer for "${q.name}"`);
      if (!text.includes(q.name)) bad.push(`${f}: the question "${q.name.slice(0, 50)}" is in the data but not on the page`);
    }
    if (p && !all.some((n) => n['@type'] === 'BreadcrumbList')) bad.push(`${f}: no breadcrumbs`);
  }
  assert.deepEqual(bad.slice(0, 12), [], `${bad.length} problems`);
});

// Search Console: the searches that showed the site. Each keeps a page that answers it in its words.
test('SEO: the questions people search have their answer on the right page', () => {
  const has = (page, ...words) => { const h = plain(read(`${page}/index.html`)); for (const w of words) assert.ok(h.includes(w), `${page}: "${w}"`); };
  has('cs2-region-picker', 'CS2 server picker', 'What is a CS2 server picker?', 'Is a CS2 server picker safe? Can it get you VAC banned?', 'How do I change my region in CS2?',
    'CS2 server pickers compared', 'href="../cs2-server-picker-comparison/"');
  // the comparison has its own page, with every picker people name ("server picker x vs", "steam route tool alternative")
  has('cs2-server-picker-comparison', 'What is the best CS2 server picker?', 'Server Picker X vs Pickroute: what is the difference?', 'Is there a Steam Route Tool alternative?',
    'github.com/FN-FAL113/server-picker-x', 'github.com/eyyMinda/SteamRouteTool', 'github.com/oqyh/cs2-Region-Picker', 'github.com/FN-FAL113/cs2-server-picker', 'github.com/Jyben/cs2-mm-server-picker');
  has('cs2-ip-ban', 'Does CS2 IP ban?', 'Can you get IP banned in CS2?', 'Is a VAC ban an IP ban?', 'How do I know if I am IP banned on a CS2 server?');
  has('copy-cs2-config', 'How to copy CS2 settings to another account', 'Where is the CS2 config file?', 'How do I save or export my CS2 settings?');
  has('hide-ip-cs2', 'Why is my VPN blocked on CS2 community servers?', 'What is a VPN alternative for CS2?');
  has('cs2-ping-test', 'How do I test my ping to CS2 servers?', 'What is a good ping in CS2?', 'Why is my CS2 ping high when my internet is fast?');
  has('cs2-config-file-location', 'Where do I find my CS2 cfg folder on Windows?', 'Where does autoexec.cfg go in CS2?', 'How do I find my Steam account ID?');
  has('cs2-mobile-data', 'Can you play CS2 on a mobile hotspot?', 'How much data does CS2 use per hour?', 'Is USB tethering better than a hotspot for gaming?');
  // the people a server picker failed, and the two other games of the Regions page
  has('cs2-server-picker-not-working', 'CS2 server picker not working?', 'Why does my CS2 server picker not block anything?', 'Why do I still get matches in a region I blocked?', 'Do I have to restart CS2 after changing regions?', 'Windows Firewall is on.', 'Max Acceptable Matchmaking Ping');
  has('dota-2-deadlock-region-picker', 'Dota 2 and Deadlock region picker', 'Is there a region picker for Dota 2?', 'Is there a server picker for Deadlock?', 'dota2.exe', 'deadlock.exe');
  assert.ok(read('cs2-region-picker/index.html').includes('href="../cs2-server-picker-not-working/"'), 'the region guide links to the page for a server picker that does not work');
  // a question lives on one page only: the region guide no longer asks why a picker blocks nothing
  assert.ok(!plain(read('cs2-region-picker/index.html')).includes("My server picker doesn't block anything. Why?"), 'the region guide still has the question the new page answers');
  // the comparison is dated, so nobody reads an old row as today's
  assert.match(plain(read('cs2-region-picker/index.html')), /Checked on \d+ \w+ 20\d\d/);
  // llms.txt: the short answers an AI can quote, and the comparison's address
  const llms = read('llms.txt');
  for (const w of ['## What people use it for', '## Short answers', 'Is a VAC ban an IP ban?', 'server picker', `${BASE}cs2-server-picker-comparison/`]) assert.ok(llms.includes(w), `llms.txt: "${w}"`);
  assert.ok(read('cs2-region-picker/index.html').includes('id="cs2-server-pickers-compared"'), "the comparison keeps the anchor llms.txt points to");
  // the repository's root has the same llms.txt (AI tools ask raw.githubusercontent.com for it), written by site-pages.mjs
  assert.equal(readFileSync(join(ROOT, 'llms.txt'), 'utf8').replace(/\r\n/g, '\n'), llms.replace(/\r\n/g, '\n'), 'llms.txt at the root is not the site\'s (node tools/site-pages.mjs)');
});

test('SEO: the Pages workflow tells IndexNow with the key that is on the site, and robots.txt names the sitemap', () => {
  const yml = readFileSync(join(ROOT, '.github/workflows/pages.yml'), 'utf8');
  const key = yml.match(/key=([0-9a-f]{32})/)?.[1];
  assert.ok(key, 'the IndexNow step has its key');
  assert.equal(read(`${key}.txt`).trim(), key, 'site/<key>.txt holds the same key');
  assert.match(yml, /api\.indexnow\.org\/indexnow/);
  assert.match(yml, /continue-on-error: true/, 'a failed ping never fails the deploy');
  // only the pages whose <lastmod> is recent, not all of them on every deploy (IndexNow asks for changed URLs)
  assert.match(yml, /since=\$\(date -u -d '1 day ago' \+%F\)/);
  assert.match(yml, /<lastmod>\[\^<\]\*\/\) \{ d = substr/);
  assert.ok(read('sitemap.xml').match(/<url>/g).length === read('sitemap.xml').match(/<lastmod>\d{4}-\d{2}-\d{2}<\/lastmod>/g).length, 'every page in the sitemap has a <lastmod> date, or IndexNow would skip it');
  assert.match(read('robots.txt'), new RegExp(`Sitemap: ${BASE}sitemap\\.xml`));
  // the plain-text sitemap (Search Console's "Couldn't fetch" on the XML) lists the same pages
  assert.match(read('robots.txt'), new RegExp(`Sitemap: ${BASE}sitemap\\.txt`));
  const xml = [...read('sitemap.xml').matchAll(/<loc>([^<]+)<\/loc>/g)].map((m) => m[1]).filter((u) => !u.includes('/img/'));
  assert.deepEqual(read('sitemap.txt').trim().split(/\r?\n/), xml, 'sitemap.txt has the addresses of sitemap.xml');
});

// On a Windows checkout (Git's core.autocrlf, files with CRLF) tools/site-pages.mjs once compared the page it made
// (LF) with the file (CRLF), found every guide "changed" and gave all of them today's date, in dateModified and in the
// sitemap's lastmod (56 files changed by a run that changed nothing). The same site is copied twice, once all LF and once
// all CRLF, the builder runs on each copy (--root), and the dates and the text of every file must come out the same.
test('SEO: the end of lines gives no page a new date (site-pages.mjs on a copy with LF and on one with CRLF)', () => {
  const TEXT = /\.(html|js|css|txt|xml|json|svg|md)$/;
  const walk = (dir, rel = '') => readdirSync(join(dir, rel), { withFileTypes: true }).flatMap((d) => d.isDirectory() ? walk(dir, `${rel}${d.name}/`) : [`${rel}${d.name}`]);
  const lf = (f) => readFileSync(f, 'utf8').replace(/\r\n/g, '\n');
  const datesOf = (site) => Object.fromEntries(walk(site).filter((f) => f.endsWith('index.html')).map((f) => [f, (lf(join(site, f)).match(/"dateModified": "(\d{4}-\d\d-\d\d)"/) || [])[1]]));
  const lastmods = (site) => [...lf(join(site, 'sitemap.xml')).matchAll(/<loc>([^<]+)<\/loc>\s*<lastmod>([^<]+)<\/lastmod>/g)].map((m) => `${m[1].slice(BASE.length) || 'home'} ${m[2]}`);
  const before = datesOf(SITE);
  const tmp = mkdtempSync(join(tmpdir(), 'cs2-site-eol-'));
  try {
    const made = {};
    for (const [name, eol] of [['lf', '\n'], ['crlf', '\r\n']]) {
      const dir = join(tmp, name), site = join(dir, 'site');
      // the pages, scripts and styles only: the builder reads no picture and no font, it only asks whether a guide's poster
      // (img/gp-<slug>.webp) is there, so those are copied too (without them every guide came out with a new date)
      cpSync(SITE, site, { recursive: true, filter: (src) => statSync(src).isDirectory() || TEXT.test(src) || /[\\/]img[\\/]gp-[^\\/]+\.webp$/.test(src) });
      cpSync(join(ROOT, 'README.md'), join(dir, 'README.md'));
      for (const f of [...walk(site).map((x) => join(site, x)), join(dir, 'README.md')]) writeFileSync(f, lf(f).replace(/\n/g, eol));
      const r = spawnSync(process.execPath, [join(ROOT, 'tools/site-pages.mjs'), '--root', dir], { encoding: 'utf8' });
      assert.equal(r.status, 0, `site-pages.mjs --root (${name}): ${r.stderr}`);
      made[name] = { site, dir, dates: datesOf(site), lastmods: lastmods(site) };
    }
    assert.ok(Object.keys(made.lf.dates).length >= 60 && made.lf.lastmods.length >= 60, 'the pages and the sitemap of the copy were read');
    assert.deepEqual(made.crlf.dates, made.lf.dates, 'dateModified differs between the copy with CRLF and the one with LF');
    assert.deepEqual(made.crlf.lastmods, made.lf.lastmods, 'the sitemap\'s lastmod differs between the copy with CRLF and the one with LF');
    // the site in the repo is what the builder writes, so a run changes no date at all (the home's lastmod comes from git)
    for (const name of ['lf', 'crlf']) assert.deepEqual(made[name].dates, before, `${name}: a run of site-pages.mjs gave these pages a new date`);
    const differ = [...walk(made.lf.site).map((f) => `site/${f}`), 'README.md'].filter((f) => lf(join(made.lf.dir, f)) !== lf(join(made.crlf.dir, f)));
    assert.deepEqual(differ, [], 'these files come out different from a CRLF copy than from an LF one');
  } finally { rmSync(tmp, { recursive: true, force: true }); }
});

// The first download. The buttons used to point at releases/latest/download/Pickroute.exe, which follows whatever release is
// marked Latest: anyone who could write to the repository could mark one of their own and every button gave their exe. Now each
// link has the tag of site/release.json, the same release whose full SHA-256 the site and the README show.
const pagesOf = (dir, rel = '') => readdirSync(join(dir, rel), { withFileTypes: true })
  .flatMap((d) => d.isDirectory() ? pagesOf(dir, `${rel}${d.name}/`) : [`${rel}${d.name}`]).filter((f) => /\.(html|txt)$/.test(f));
const rel = JSON.parse(read('release.json'));
const readme = () => readFileSync(join(ROOT, 'README.md'), 'utf8');

test('Download: every link to the exe on the site, in llms.txt and in the README has the tag of release.json, none follows Latest', () => {
  const files = [...pagesOf(SITE).map((f) => [`site/${f}`, read(f)]), ['README.md', readme()]];
  const exe = `https://github.com/Sepd0x/pickroute/releases/download/${rel.tag}/${rel.asset}`;
  let n = 0;
  const bad = [];
  for (const [f, s] of files) {
    for (const m of s.matchAll(/https:\/\/github\.com\/Sepd0x\/(?:pickroute|cs2-ip-changer)\/releases\/(?:latest\/download|download)\/[^"'<>)\s]+/g)) {
      if (m[0] === exe) n++; else bad.push(`${f}: ${m[0]}`);
    }
    // the release page (notes and checksums) is that release's too; only the README's stable badge reads GitHub live
    for (const m of s.matchAll(/https:\/\/github\.com\/Sepd0x\/(?:pickroute|cs2-ip-changer)\/releases\/latest(?![\w/])(?!"><img)/g)) bad.push(`${f}: ${m[0]}`);
  }
  assert.deepEqual(bad.slice(0, 8), [], `${bad.length} links don't give the exe of ${rel.tag}`);
  assert.ok(n >= 600, `only ${n} download links found`);
  assert.ok(read('llms.txt').includes(`Download: ${exe} `), 'llms.txt: the Download line');
});

test('Download: a new release.json moves every link and the hash with it (site-pages.mjs on a copy)', () => {
  const tmp = mkdtempSync(join(tmpdir(), 'cs2-site-tag-'));
  try {
    const site = join(tmp, 'site');
    cpSync(SITE, site, { recursive: true, filter: (src) => statSync(src).isDirectory() || /\.(html|js|css|txt|xml|json|svg)$/.test(src) || /[\\/]img[\\/]gp-[^\\/]+\.webp$/.test(src) });
    cpSync(join(ROOT, 'README.md'), join(tmp, 'README.md'));
    const next = { ...rel, tag: 'v9.8.7', version: '9.8.7', sha256: 'ab'.repeat(32) };
    writeFileSync(join(site, 'release.json'), JSON.stringify(next, null, 1) + '\n');
    const r = spawnSync(process.execPath, [join(ROOT, 'tools/site-pages.mjs'), '--root', tmp], { encoding: 'utf8' });
    assert.equal(r.status, 0, `site-pages.mjs --root: ${r.stderr}`);
    const home = readFileSync(join(site, 'index.html'), 'utf8'), md = readFileSync(join(tmp, 'README.md'), 'utf8');
    const safe = readFileSync(join(site, 'is-it-safe', 'index.html'), 'utf8');
    for (const [f, s] of [['index.html', home], ['README.md', md], ['is-it-safe', safe], ['404.html', readFileSync(join(site, '404.html'), 'utf8')]]) {
      assert.ok(!s.includes(`/releases/download/${rel.tag}/`) && !s.includes(`/releases/tag/${rel.tag}"`), `${f} still has ${rel.tag}`);
    }
    assert.ok(home.includes('/releases/download/v9.8.7/Pickroute.exe') && md.includes('/releases/download/v9.8.7/Pickroute.exe'), 'the links have the new tag');
    // the README's Download buttons go through the stats Worker's link that counts the place (/get?from=readme), with the same tag
    assert.equal((md.match(/workers\.dev\/get\?from=readme&amp;v=v9\.8\.7"/g) || []).length, 2, 'the README buttons through /get, with the new tag');
    assert.ok(safe.includes(`<code>${next.sha256}</code>`) && md.includes(`\`${next.sha256}\``) && md.includes(`-eq '${next.sha256}'`), 'the new hash');
  } finally { rmSync(tmp, { recursive: true, force: true }); }
});

test('Check your download: the full SHA-256 of release.json, never a .sha256 that came with the exe, and the attestation from the Release workflow', () => {
  const md = readme(), check = `(Get-FileHash .\\${rel.asset}).Hash -eq '${rel.sha256}'`;
  assert.ok(md.includes(`<!--rel:sha-->\`${rel.sha256}\`<!--/rel-->`) && md.includes(check), 'README: the full hash and the line that compares with it');
  for (const l of LANGS) {
    const s = plain(read(`${l}is-it-safe/index.html`));
    assert.ok(s.includes(`<code>${rel.sha256}</code>`) && s.includes(`<code>${check}</code>`), `${l}is-it-safe: the full hash and the PowerShell line`);
    assert.ok(!/<code>[0-9a-f]{12}…<\/code>/.test(s), `${l}is-it-safe: a hash cut to 12 characters`);
  }
  const files = [...pagesOf(SITE).map((f) => [`site/${f}`, plain(read(f))]), ['README.md', md]];
  const fromFile = files.filter(([, s]) => /Get-Content \.\\Pickroute\.exe\.sha256/.test(s)).map(([f]) => f);
  assert.deepEqual(fromFile, [], 'a check against the .sha256 that comes with the exe');
  const loose = files.flatMap(([f, s]) => [...s.matchAll(/gh attestation verify [^<`\n]*/g)].filter((m) => /-R /.test(m[0]) && !m[0].includes('--signer-workflow Sepd0x/pickroute/.github/workflows/release.yml')).map((m) => `${f}: ${m[0]}`));
  assert.deepEqual(loose, [], 'gh attestation verify without --signer-workflow');
});
