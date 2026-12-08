// The CS2 packet loss test guide, the ping test's section on it, and the end of the comparison's drawing:
// node --test tools/site-perda.test.mjs
// No browser needed. Fails when the new guide leaves its group or one of the places that list the guides, when a number the
// site gives for Regions > Test each region is not the one in the code (Quality.Rate in src/Core/Network/LinkQuality.cs,
// RegionTest in src/Core/Network/RegionQuality.cs), when a language shows other numbers than English, when the page loses its
// structured data, its picture of the Regions page after the test or its links, and when the comparison's drawing loses where
// the lines were going (Valve's relay) or its lines from the rule to the result.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const BASE = 'https://sepd0x.github.io/pickroute/';
const SLUG = 'cs2-packet-loss-test';
const LANGS = ['pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/'];
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const plain = (s) => s.replace(/<[^>]+>/g, '').replace(/&amp;/g, '&').replace(/&#39;|&apos;/g, "'").replace(/&quot;/g, '"').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/\s+/g, ' ');
const articleOf = (h) => h.slice(h.indexOf('<article'), h.indexOf('</article>'));

// the numbers, from the code
const lq = read('src/Core/Network/LinkQuality.cs'), rq = read('src/Core/Network/RegionQuality.cs');
// the loss limit has a name, Quality.BadLossPct, which Regions' Closest 3 uses too; a data update can move it within its limits
// (DataParam.BadLossPercent, src/Core/DataUpdates.cs), and the page says the value the app comes with
const lossConst = lq.match(/public const int BadLossPct = (\d+);/),
  badRest = lq.match(/q\.LossPct >= (?:BadLossPct|DataNow\.Value\(DataParam\.BadLossPercent\)) \|\| q\.AvgMs >= (\d+) \|\| q\.JitterMs >= (\d+)/);
const bad = lossConst && badRest ? [null, lossConst[1], badRest[1], badRest[2]] : null;
const fair = lq.match(/q\.Lost > 0 \|\| q\.AvgMs >= (\d+) \|\| q\.JitterMs >= (\d+)\) return QualityLevel\.Fair/);
const counts = rq.match(/Echoes = (\d+), AtOnce = (\d+), GapMs = (\d+)/), probes = rq.match(/Probes = (\d+)/);
assert.ok(bad && fair && counts && probes, 'the limits and the counts are where this test reads them');
const [badLoss, badMs, badJ] = bad.slice(1).map(Number), [fairMs, fairJ] = fair.slice(1).map(Number);
const [echoes, atOnce, gap] = counts.slice(1).map(Number), tries = Number(probes[1]);
// "no answer" is never weak: the code says so
assert.match(rq, /NoAnswer \? QualityLevel\.Unknown|Sent == 0 \|\| NoAnswer \? QualityLevel\.Unknown/);

const page = read(`site/${SLUG}/index.html`), article = articleOf(page), text = plain(article);
const ping = plain(articleOf(read('site/cs2-ping-test/index.html')));

test('Packet loss guide: in the Server picker and network test group, after the ping test, and in every place that lists the guides', () => {
  const home = read('site/index.html'), block = home.match(/<!--guides-->[\s\S]*?<!--\/guides-->/)[0];
  const first = block.match(/<div class="gset"><h3 id="gset-1">Server picker and network test<\/h3>[\s\S]*?<\/div>/)[0];
  const order = [...first.matchAll(/<a href="([a-z0-9-]+)\/">/g)].map((m) => m[1]);
  assert.equal(order[order.indexOf('cs2-ping-test') + 1], SLUG, `the Server picker group: ${order.join(', ')}`);
  assert.match(first, new RegExp(`<li data-peek="[^"]+"><span class="n">\\d\\d</span><a href="${SLUG}/"><span class="t">CS2 packet loss test</span></a><span>[^<]+</span></li>`));
  const foot = home.match(/<nav aria-labelledby="f2">[\s\S]*?<\/nav>/)[0];
  assert.match(foot, /<h4>Server picker and network test<\/h4><ul>(?:<li>[\s\S]*?<\/li>)*?<li><a href="cs2-ping-test\/">CS2 ping test<\/a><\/li><li><a href="cs2-packet-loss-test\/">CS2 packet loss test<\/a><\/li>/);
  const readme = read('README.md');
  assert.ok(readme.includes(`- [CS2 packet loss test](${BASE}${SLUG}/):`), 'README > Guides');
  assert.ok(read('site/llms.txt').includes(`- [CS2 packet loss test](${BASE}${SLUG}/):`), 'llms.txt > Guides');
  const map = read('site/sitemap.xml');
  for (const l of ['', ...LANGS]) assert.ok(map.includes(`<loc>${BASE}${l}${SLUG}/</loc>`), `sitemap: ${l || 'en'}`);
  for (const l of LANGS) assert.ok(existsSync(join(ROOT, 'site', l, SLUG, 'index.html')), `${l}: the page`);
  assert.match(read('worker/stats/src/index.js'), new RegExp(`'/${SLUG}/'`), 'the stats Worker counts its visits');
  assert.match(read('worker/stats/dashboard/v5/model.js'), new RegExp(`'/${SLUG}/': 'Guia: [^']+'`), 'its name on the dashboard');
  assert.ok(read('worker/stats/src/assets.js').includes(`/${SLUG}/`), 'the dashboard bundle was made again (node tools/dashboard-assets.mjs)');
  assert.ok(existsSync(join(ROOT, 'site/img', `gp-${SLUG}.webp`)), 'its 3D band as a picture (node tools/guide-posters.mjs)');
  assert.ok(page.includes(`src="../img/gp-${SLUG}.webp"`), 'the page shows that picture');
});

test('Packet loss guide: the limits and the counts are the code\'s, in the guide, the ping test, README and llms.txt', () => {
  const lost = Math.ceil(badLoss * echoes / 100);
  for (const want of [
    `No echo lost, under ${fairMs} ms and jitter under ${fairJ} ms.`,
    `Any echo lost, ${fairMs} ms or more, or jitter of ${fairJ} ms or more.`,
    `${badLoss}% lost or more (${lost} of ${echoes} echoes), ${badMs} ms or more, or jitter of ${badJ} ms or more.`,
    `(it tries the first ${tries})`,
    `${echoes} ICMP echoes, ${gap} ms apart, ${atOnce} regions at a time`,
  ]) assert.ok(text.includes(want), `the guide: "${want}"`);
  assert.ok(text.includes('None came back.') && text.includes('no answer'), 'no answer has its own row');
  const rule = `any loss, ${fairMs} ms or more, or jitter of ${fairJ} ms or more is fair; ${badLoss}% loss, ${badMs} ms or jitter of ${badJ} ms is weak`;
  assert.ok(ping.includes(rule), `the ping test: "${rule}"`);
  assert.ok(ping.includes(`sends ${echoes} ICMP echoes to every region you allow, ${atOnce} regions at a time`), 'the ping test: the counts');
  assert.ok(read('README.md').includes(`**Test each region** sends ${echoes} pings to each region you allow`), 'README');
  const llms = read('site/llms.txt');
  assert.ok(llms.includes(`${echoes} ICMP echoes to each allowed region, ${atOnce} regions at a time, ${gap} ms apart`), 'llms.txt: the counts');
  assert.ok(llms.includes(`fair: any loss, ${fairMs} ms or more, or jitter of ${fairJ} ms or more; weak: ${badLoss}% loss, ${badMs} ms or jitter of ${badJ} ms`), 'llms.txt: the limits');
  // no other number of ms on the page than the code's and the jitter example (20 to 120 against a steady 60)
  const allowed = new Set([fairMs, badMs, fairJ, badJ, gap, 20, 120]);
  for (const m of text.matchAll(/(\d+) ms\b/g)) assert.ok(allowed.has(Number(m[1])), `a number that is not the code's: ${m[0]}`);
});

test('Packet loss guide: every language shows the same numbers in the table and the steps', () => {
  const nums = (h) => {
    const a = articleOf(h);
    // each row's numbers, sorted (a language may put them in another order), with the game's name and the example in <code> out
    return [...a.matchAll(/<tr>[\s\S]*?<\/tr>|<li class="rv"[\s\S]*?<\/li>/g)].map((m) => (plain(m[0].replace(/<code>[\s\S]*?<\/code>/g, '')).replace(/CS2/g, '').match(/\d+/g) || []).sort().join(' '));
  };
  const en = nums(page);
  assert.ok(en.length >= 8, `${en.length} rows and steps`);
  for (const l of LANGS) assert.deepEqual(nums(read(`site/${l}${SLUG}/index.html`)), en, `${l}: other numbers than English`);
  for (const l of LANGS) {
    const p = plain(articleOf(read(`site/${l}cs2-ping-test/index.html`)));
    for (const n of [echoes, atOnce, fairMs, fairJ, badLoss, badMs, badJ]) assert.ok(p.includes(String(n)), `${l} ping test: ${n}`);
  }
});

test('Packet loss guide: CS2\'s telemetry said with care, the Regions page after the test, links and structured data', () => {
  assert.ok(text.includes('Settings > Game') && text.includes('Telemetry'), 'where CS2 has it');
  assert.ok(article.includes('<code>cl_hud_telemetry_</code>'), 'its console commands');
  assert.ok(article.includes('href="https://help.steampowered.com/en/faqs/view/5E6F-5B36-5485-F6B9"'), "Valve's own page");
  assert.match(text, /not as a share of lost packets/, 'what the numbers are');
  // the picture: the app's Regions page after Test each region, 1240x800 like the other captures
  const img = article.match(/<figure class="shotfig"><a class="zoom" href="\.\.\/img\/([a-z0-9-]+\.webp)"><img src="\.\.\/img\/\1" alt="([^"]+)" width="1240" height="800"/);
  assert.ok(img, 'the figure of the Regions page after the test');
  assert.match(img[2], /^Pickroute, the CS2 server picker\. The Regions page after Test each region/);
  const webp = readFileSync(join(ROOT, 'site/img', img[1]));
  assert.equal(webp.toString('ascii', 0, 4) + webp.toString('ascii', 8, 16), 'RIFFWEBPVP8L', 'a lossless WebP');
  const bits = webp.readUInt32LE(21);
  assert.deepEqual([(bits & 0x3fff) + 1, ((bits >> 14) & 0x3fff) + 1], [2480, 1600], 'at 2x, like the site captures (1.1.0)');
  for (const g of ['cs2-ping-test', 'cs2-region-picker', 'cs2-mobile-data']) assert.ok(article.includes(`href="../${g}/"`), `links to ${g}`);
  assert.ok(articleOf(read('site/cs2-ping-test/index.html')).includes(`href="../${SLUG}/"`), 'the ping test links to it in its text');
  assert.ok(ping.includes('Jitter and packet loss per region'), 'the ping test\'s new section');
  const ld = [...page.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].flatMap((m) => JSON.parse(m[1])['@graph']);
  for (const t of ['WebPage', 'TechArticle', 'BreadcrumbList', 'FAQPage']) assert.ok(ld.some((n) => n['@type'] === t), t);
  assert.equal(ld.find((n) => n['@type'] === 'TechArticle').mentions, undefined, 'no other programs named as the article\'s subject');
  const faq = ld.find((n) => n['@type'] === 'FAQPage').mainEntity.map((q) => q.name);
  for (const q of ['How do I check packet loss in CS2?', 'What is jitter in CS2?', 'How do I test packet loss to each CS2 region?']) assert.ok(faq.includes(q), q);
  // the comparison keeps the programs it is about
  const cmp = [...read('site/cs2-server-picker-comparison/index.html').matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].flatMap((m) => JSON.parse(m[1])['@graph']);
  assert.equal(cmp.find((n) => n['@type'] === 'TechArticle').mentions.length, 3);
});

test('Comparison drawing: the lines run from the rule to the result, and on the right is Valve\'s relay', () => {
  const h = read('site/cs2-server-picker-comparison/index.html');
  const fig = h.match(/<figure class="flow">[\s\S]*?<\/figure>/)[0];
  const [all, one] = fig.split('<div class="fl-panel">').slice(1);
  for (const p of [all, one]) assert.equal((p.match(/<span class="fl-dst"><b>Valve relay<\/b><span>region turned off<\/span><\/span>/g) || []).length, 1, 'one relay per panel');
  // above every line is blocked and stops at its cross; below the two that get through go on to the relay
  assert.equal((all.match(/class="fl-w2 /g) || []).length, 0);
  assert.deepEqual([...one.matchAll(/class="fl-w2 r(\d)"/g)].map((m) => m[1]), ['2', '3']);
  assert.equal((fig.match(/class="fl-w r\d"/g) || []).length, 6, 'a line for each game');
  const css = h.match(/\.fl-grid\{[\s\S]*?\.flow figcaption/)[0];
  assert.match(css, /\.fl-w\{grid-column:2\/5;/, 'a line goes under the rule to the result, in both panels');
  assert.match(css, /\.fl-w2\{grid-column:6;/);
  assert.match(css, /\.fl-dst\{grid-column:7;/);
  assert.doesNotMatch(css, /gradient|box-shadow|glow|blur/);
  for (const l of LANGS) {
    const f = read(`site/${l}cs2-server-picker-comparison/index.html`).match(/<figure class="flow">[\s\S]*?<\/figure>/)[0];
    assert.doesNotMatch(f, /<b>Valve relay<\/b>|>region turned off</, `${l}: the relay is in English`);
  }
  // the rule for it is written down
  assert.match(read('docs/DESIGN.md'), /a blocked line stops at its cross, short of the relay/);
});
