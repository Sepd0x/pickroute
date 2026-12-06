// The server picker comparison and the guides in four groups: node --test tools/site-comparacao.test.mjs
// No browser needed. Fails when the guides stop being in the same groups and order everywhere (the home's list, the footer,
// README.md, site/llms.txt, each guide's related guides), when a group's heading is missing or left in English in another
// language, and when the comparison page loses what makes it checkable: who wrote it, a permanent link to the code for each
// claim about another picker, the cells that were not checked saying so, no score and no measured number, the drawing in HTML,
// the way to repeat the test, its questions and its structured data.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { TOOL_PAGES } from './site-i18n.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const BASE = 'https://sepd0x.github.io/pickroute/';
const LANGS = ['pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/'];
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const plain = (s) => s.replace(/<[^>]+>/g, '').replace(/&amp;/g, '&').replace(/&#39;|&apos;/g, "'").replace(/&quot;/g, '"').replace(/&lt;/g, '<').replace(/&gt;/g, '>');
const guides = readdirSync(SITE, { withFileTypes: true })
  .filter((d) => d.isDirectory() && !LANGS.includes(d.name + '/') && existsSync(join(SITE, d.name, 'index.html')) && !TOOL_PAGES.includes(d.name)).map((d) => d.name);
const GROUPS = ['Server picker and network test', 'Community servers over mobile data', 'Steam accounts', 'CS2 configs and crosshairs', 'The app'];
const slugs = (s, re) => [...s.matchAll(re)].map((m) => m[1]);
const SLUG = '([a-z0-9]+(?:-[a-z0-9]+)+|[a-z]+)';

// the order of the home's list is the order everywhere
const home = read('site/index.html');
const ORDER = slugs(home.match(/<!--guides-->[\s\S]*?<!--\/guides-->/)[0], new RegExp(`<a href="${SLUG}/">`, 'g'));

test('Groups: the home lists every guide once, in five groups with their headings, numbered 01 on', () => {
  assert.deepEqual([...ORDER].sort(), [...guides].sort(), 'every guide, once');
  const block = home.match(/<!--guides-->[\s\S]*?<!--\/guides-->/)[0];
  assert.deepEqual(slugs(block, /<h3 id="gset-\d">([^<]+)<\/h3>/g), GROUPS, 'the five group headings, in order');
  assert.equal((block.match(/<ul class="guides"/g) || []).length, GROUPS.length, 'one list per group');
  // the first group is the server picker, and the comparison is right after the region guide
  assert.deepEqual(ORDER.slice(0, 2), ['cs2-region-picker', 'cs2-server-picker-comparison']);
  assert.deepEqual(ORDER.slice(-2), ['is-it-safe', 'screenshots']);
  for (const l of LANGS) {
    const h = read(`site/${l}index.html`), b = h.match(/<!--guides-->[\s\S]*?<!--\/guides-->/)[0];
    const heads = slugs(b, /<h3 id="gset-\d">([^<]+)<\/h3>/g);
    assert.equal(heads.length, GROUPS.length, `${l}: five headings`);
    for (const g of heads) assert.ok(!GROUPS.includes(g), `${l}: "${g}" is still in English`);
  }
});

test('Groups: the footer, README.md, llms.txt and the related guides follow the same order', () => {
  const foot = home.match(/<nav aria-labelledby="f2">[\s\S]*?<\/nav>/)[0];
  assert.deepEqual(slugs(foot, new RegExp(`<a href="${SLUG}/">`, 'g')), ORDER, 'footer');
  assert.deepEqual(slugs(foot, /<h4>([^<]+)<\/h4>/g), GROUPS, 'footer headings');
  // a guide's footer is the home's
  assert.deepEqual(slugs(read('site/cs2-ip-ban/index.html').match(/<nav aria-labelledby="f2">[\s\S]*?<\/nav>/)[0], new RegExp(`<a href="\\.\\./${SLUG}/">`, 'g')), ORDER, 'a guide\'s footer');
  const readme = read('README.md'), rg = readme.slice(readme.indexOf('\n## Guides'), readme.indexOf('\n## ', readme.indexOf('\n## Guides') + 5)).split('\n').filter((l) => /^- \[|^\*\*/.test(l)).join('\n');
  assert.deepEqual(slugs(rg, new RegExp(`\\]\\(${BASE.replace(/\./g, '\\.')}${SLUG}/\\)`, 'g')), ORDER, 'README > Guides');
  assert.deepEqual(slugs(rg, /^\*\*([^*]+)\*\*$/gm), GROUPS, 'README > Guides headings');
  const llms = read('site/llms.txt'), lg = llms.slice(llms.indexOf('\n## Guides'), llms.indexOf('\n## ', llms.indexOf('\n## Guides') + 5));
  assert.deepEqual(slugs(lg, new RegExp(`\\]\\(${BASE.replace(/\./g, '\\.')}${SLUG}/\\)`, 'g')), ORDER, 'llms.txt > Guides');
  assert.deepEqual(slugs(lg, /^### (.+)$/gm), GROUPS, 'llms.txt > Guides headings');
  for (const g of guides) {
    const more = read(`site/${g}/index.html`).match(/<nav class="gmore"[\s\S]*?<\/ul>/)[0];
    const rel = slugs(more, new RegExp(`<a href="\\.\\./${SLUG}/">`, 'g'));
    assert.deepEqual(rel, [...rel].sort((a, b) => ORDER.indexOf(a) - ORDER.indexOf(b)), `${g}: related guides out of order`);
  }
  // the 404's few guides too
  const nf = slugs(read('site/404.html').match(/<nav class="more"[\s\S]*?<\/nav>/)[0], new RegExp(`/pickroute/${SLUG}/`, 'g'));
  assert.deepEqual(nf, [...nf].sort((a, b) => ORDER.indexOf(a) - ORDER.indexOf(b)), '404');
});

const page = read('site/cs2-server-picker-comparison/index.html');
const article = page.slice(page.indexOf('<article'), page.indexOf('</article>'));

test('Comparison: it says who wrote it, first, and has no score and no measured number', () => {
  const first = plain(article.slice(0, article.indexOf('</p>')));
  assert.match(first, /written by Sepd0x, who makes Pickroute/);
  assert.match(plain(article), /measurements on a PC with CS2 are not done yet/);
  assert.doesNotMatch(plain(article), /\b\d+(?:[.,]\d)?\s*\/\s*10\b|\bscore of\b|\brated\b/i, 'a score');
  assert.doesNotMatch(plain(article), /\b\d+(?:\.\d+)?\s*(?:ms|seconds? to)\b(?![^.]*(?:every|check))/i, 'a measured time');
});

test('Comparison: every claim about another picker links to its code at a fixed commit, and what was not checked says so', () => {
  const table = article.match(/<div class="tbl vs">[\s\S]*?<\/table>/)[0];
  const rows = [...table.matchAll(/<tr><th scope="row">([^<]+)<\/th>([\s\S]*?)<\/tr>/g)];
  assert.ok(rows.length >= 10, `${rows.length} rows`);
  for (const want of ['Who the rule blocks', 'Other programs', 'Stays when the app is closed', 'How you undo it', "Valve's relay list", 'Updates', 'Runs on', 'Licence', 'Download', 'Latest release'])
    assert.ok(rows.some((r) => plain(r[1]) === want), `the row "${want}"`);
  const others = ['FN-FAL113/server-picker-x', 'eyyMinda/SteamRouteTool', 'oqyh/cs2-Region-Picker'];
  for (const a of table.matchAll(/href="(https:\/\/github\.com\/[^"]+)"/g)) {
    const u = a[1];
    if (!others.some((o) => u.includes(o)) && !u.includes('Sepd0x/pickroute')) assert.fail(`a link to another project: ${u}`);
    if (/\/(blob|tree)\//.test(u)) assert.match(u, /\/(blob|tree)\/[0-9a-f]{40}\//, `not a permanent link: ${u}`);
  }
  // the rule's scope, per picker, with its lines
  assert.match(table, /server-picker-x\/blob\/29709bfb4defd8b399762ef40ded939bf41884b6\/ServerPickerX\/Services\/SystemFirewalls\/WindowsFirewallService\.cs#L44-L54">Every program/);
  assert.match(table, /SteamRouteTool\/blob\/5f918d71dab99e39f507c349541fee830d5991b3\/SteamRouteTool\/Services\/FirewallService\.cs#L213-L231">Every program/);
  assert.match(table, /cs2-Region-Picker\/blob\/b4d5230bca376a514b43a8abea5beefe613dff61\/Firewall\.cs#L60-L74">Every program/);
  // the cells left open: the signature of CS2 Region Picker's exe, and when its check runs
  assert.ok((plain(table).match(/Not checked|not checked/g) || []).length >= 3, 'what was not checked says so');
  // our own weak spots stay said
  assert.match(plain(article), /Pickroute's own weak spots are in the table too: no Linux build, no Authenticode signature yet/);
  // Pickroute's column, the "Version read" row and the commit say the same release (AI answers quoted an old version from here)
  const head = table.match(/<th scope="col" class="us">Pickroute (\d+\.\d+\.\d+)<\/th>/)[1];
  const row = article.match(/Sepd0x<\/th><td[^>]*>(\d+\.\d+\.\d+)<\/td><td[^>]*>[^<]+<\/td><td[^>]*><a href="https:\/\/github\.com\/Sepd0x\/pickroute\/tree\/([0-9a-f]{40})"/);
  assert.equal(row[1], head);
  for (const u of table.matchAll(/Sepd0x\/pickroute\/blob\/([0-9a-f]{40})\//g)) assert.equal(u[1], row[2], 'every link of our column at the release read');
  assert.doesNotMatch(article, /1\.0\.1/, 'no old version left on the page');
});

test('Comparison: the drawing is HTML (no picture), with both ways and the three games, and its words are translated', () => {
  const fig = article.match(/<figure class="flow">[\s\S]*?<\/figure>/)[0];
  assert.doesNotMatch(fig, /<img|<svg|<canvas|gradient/);
  assert.equal((fig.match(/class="fl-panel"/g) || []).length, 2);
  for (const g of ['CS2', 'Dota 2', 'Deadlock']) assert.equal((fig.match(new RegExp(`class="fl-app r\\d">${g}<`, 'g')) || []).length, 2, g);
  assert.equal((fig.match(/fl-out r\d no/g) || []).length, 4, 'blocked: three games above, CS2 below');
  assert.equal((fig.match(/fl-out r\d ok/g) || []).length, 2, 'reached: Dota 2 and Deadlock below');
  assert.match(fig, /<span class="fl-fw us">Rule for <code>cs2\.exe<\/code> only<\/span>/);
  for (const l of LANGS) {
    const f = read(`site/${l}cs2-server-picker-comparison/index.html`).match(/<figure class="flow">[\s\S]*?<\/figure>/)[0];
    assert.doesNotMatch(f, /For every program|Rule with no program|>Blocked<|>Reached</, `${l}: the drawing is in English`);
  }
});

test('Comparison: how to repeat it, its questions and its structured data; linked from the text of three guides', () => {
  assert.ok(article.includes('href="https://github.com/Sepd0x/pickroute/tree/main/benchmarks/windows-region-blocking"'), 'the benchmark');
  assert.ok(existsSync(join(ROOT, 'benchmarks/windows-region-blocking/snapshot.ps1')), 'the benchmark is in the repo');
  const ld = [...page.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].flatMap((m) => JSON.parse(m[1])['@graph']);
  for (const t of ['WebPage', 'TechArticle', 'BreadcrumbList', 'FAQPage']) assert.ok(ld.some((n) => n['@type'] === t), t);
  const faq = ld.find((n) => n['@type'] === 'FAQPage').mainEntity.map((q) => q.name);
  for (const q of ['What is the best CS2 server picker?', 'Server Picker X vs Pickroute: what is the difference?', 'Is there a Steam Route Tool alternative?']) assert.ok(faq.includes(q), q);
  const from = guides.filter((g) => g !== 'cs2-server-picker-comparison' && (() => { const h = read(`site/${g}/index.html`); return h.slice(h.indexOf('<article'), h.indexOf('</article>')).includes('href="../cs2-server-picker-comparison/"'); })());
  assert.ok(from.length >= 3, `linked from the text of ${from.join(', ')}`);
  // the README says what the others do now that it was read in their code, with the page that shows the lines
  assert.match(read('README.md'), /Other pickers block the relay IPs for every program on the PC \(\[[^\]]+\]\(https:\/\/sepd0x\.github\.io\/pickroute\/cs2-server-picker-comparison\/\)\)/);
  // the Worker counts its visits
  assert.match(read('worker/stats/src/index.js'), /'\/cs2-server-picker-comparison\/'/);
});
