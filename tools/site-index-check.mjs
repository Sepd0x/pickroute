// Checks the live site the way a search engine reads it: node tools/site-index-check.mjs [--base <url>]
// Plain HTTP requests only (no browser, no scripts run), so the site's visit counter never sees them.
// For every page in the live sitemap: answers 200, its canonical is itself, no noindex, the hreflang links in the page
// match the ones in the sitemap. For every old address (/cs2-ip-changer/...): it points to the same new page with both
// the canonical and the refresh. Then robots.txt at the root of the host and the IndexNow key file.
// Exit code 1 when something is wrong, with one line per problem.
import { fileURLToPath } from 'node:url';

export const BASE = 'https://sepd0x.github.io/pickroute/';
export const OLD_BASE = 'https://sepd0x.github.io/cs2-ip-changer/';
export const INDEXNOW_KEY = '963725f7892f193e231f4827652ff39d';

// <url> entries of a sitemap: the page and its hreflang alternates
export function parseSitemap(xml) {
  return [...xml.matchAll(/<url>([\s\S]*?)<\/url>/g)].map((m) => ({
    loc: (m[1].match(/<loc>([^<]+)<\/loc>/) || [])[1],
    alternates: Object.fromEntries([...m[1].matchAll(/<xhtml:link rel="alternate" hreflang="([^"]+)" href="([^"]+)"\/>/g)].map((a) => [a[1], a[2]])),
  })).filter((u) => u.loc);
}

const attr = (html, re) => (html.match(re) || [])[1];

// What a crawler would hold against one page of the sitemap
export function checkPage(entry, status, html) {
  const p = [];
  const u = entry.loc;
  if (status !== 200) return [`${u}: answers ${status}`];
  const canon = attr(html, /<link rel="canonical" href="([^"]+)"/);
  if (canon !== u) p.push(`${u}: canonical is ${canon || 'missing'}`);
  const robots = attr(html, /<meta name="robots" content="([^"]+)"/) || '';
  if (/noindex|none/i.test(robots)) p.push(`${u}: robots says "${robots}"`);
  if (!/<title>[^<]+<\/title>/.test(html)) p.push(`${u}: no title`);
  const head = html.split('</head>')[0];
  const inPage = Object.fromEntries([...head.matchAll(/<link rel="alternate" hreflang="([^"]+)" href="([^"]+)"/g)].map((a) => [a[1], a[2]]));
  for (const [lang, href] of Object.entries(entry.alternates)) {
    if (inPage[lang] !== href) p.push(`${u}: hreflang ${lang} is ${inPage[lang] || 'missing'} in the page, ${href} in the sitemap`);
  }
  return p;
}

// An old address must send people and crawlers to the same page at the new address
export function checkOld(oldUrl, status, html, target) {
  if (status === 404) return [];  // a page that never had an old address
  if (status !== 200) return [`${oldUrl}: answers ${status}`];
  const p = [];
  const canon = attr(html, /<link rel="canonical" href="([^"]+)"/);
  const refresh = attr(html, /<meta http-equiv="refresh" content="0; url=([^"]+)"/);
  if (canon !== target) p.push(`${oldUrl}: canonical is ${canon || 'missing'}, not ${target}`);
  if (refresh !== target) p.push(`${oldUrl}: refresh goes to ${refresh || 'nowhere'}, not ${target}`);
  return p;
}

// robots.txt of the host: nothing blocked for everyone, and the site's sitemap listed
export function checkRobots(txt, sitemapUrl) {
  const p = [];
  const groups = txt.split(/\n(?=user-agent:)/i);
  for (const g of groups) {
    if (/user-agent:\s*\*/i.test(g) && /^disallow:\s*\/\s*$/im.test(g)) p.push('robots.txt: everything is blocked for every crawler');
    if (/user-agent:\s*(bingbot|googlebot)/i.test(g) && /^disallow:\s*\/\s*$/im.test(g)) p.push(`robots.txt: blocks ${g.match(/user-agent:\s*(\S+)/i)[1]}`);
  }
  if (!txt.includes(`Sitemap: ${sitemapUrl}`) && !txt.includes('Sitemap: https://sepd0x.github.io/sitemap.xml')) p.push(`robots.txt: no line for ${sitemapUrl}`);
  return p;
}

async function get(url) {
  const r = await fetch(url, { redirect: 'manual', headers: { 'User-Agent': 'site-index-check' } });
  return { status: r.status, text: r.status === 200 ? await r.text() : '' };
}

async function main() {
  const i = process.argv.indexOf('--base');
  const base = i > 0 ? process.argv[i + 1] : BASE;
  const host = new URL(base).origin + '/';
  const problems = [];
  const map = await get(base + 'sitemap.xml');
  if (map.status !== 200) { console.log(`sitemap.xml answers ${map.status}`); process.exit(1); }
  const entries = parseSitemap(map.text);
  for (const e of entries) {
    const r = await get(e.loc);
    problems.push(...checkPage(e, r.status, r.text));
    if (base === BASE) {
      const old = e.loc.replace(BASE, OLD_BASE);
      const o = await get(old);
      problems.push(...checkOld(old, o.status, o.text, e.loc));
    }
  }
  const robots = await get(host + 'robots.txt');
  problems.push(...(robots.status === 200 ? checkRobots(robots.text, base + 'sitemap.xml') : [`robots.txt answers ${robots.status}`]));
  const key = await get(host + INDEXNOW_KEY + '.txt');
  if (key.status !== 200 || key.text.trim() !== INDEXNOW_KEY) problems.push(`IndexNow key file at the root answers ${key.status}`);
  console.log(`${entries.length} pages in the sitemap, ${problems.length} problems`);
  for (const p of problems) console.log('  ' + p);
  process.exit(problems.length ? 1 : 0);
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) main();
