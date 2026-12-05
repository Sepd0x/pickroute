// The live index check, without the network: node --test tools/site-index-check.test.mjs
// Also runs the page check on the built site (site/), so a page that would fail it live fails here first.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { BASE, OLD_BASE, parseSitemap, checkPage, checkOld, checkRobots } from './site-index-check.mjs';

const SITE = join(dirname(fileURLToPath(import.meta.url)), '..', 'site');
const page = (u, extra = '') => `<html><head><title>T</title><link rel="canonical" href="${u}">` +
  `<meta name="robots" content="index, follow">${extra}<link rel="alternate" hreflang="en" href="${u}"></head><body></body></html>`;

test('index check: a clean page has no problem, a noindex or a wrong canonical is caught', () => {
  const e = { loc: BASE, alternates: { en: BASE } };
  assert.deepEqual(checkPage(e, 200, page(BASE)), []);
  assert.match(checkPage(e, 200, page(BASE).replace('index, follow', 'noindex, follow')).join(), /robots says/);
  assert.match(checkPage(e, 200, page(BASE + 'x/')).join(), /canonical is/);
  assert.match(checkPage({ loc: BASE, alternates: { en: BASE, es: BASE + 'es/' } }, 200, page(BASE)).join(), /hreflang es/);
  assert.match(checkPage(e, 404, '').join(), /answers 404/);
});

test('index check: an old address must point to the same new page', () => {
  const target = BASE + 'cs2-ip-ban/', old = OLD_BASE + 'cs2-ip-ban/';
  const stub = (u) => `<link rel="canonical" href="${u}"><meta http-equiv="refresh" content="0; url=${u}">`;
  assert.deepEqual(checkOld(old, 200, stub(target), target), []);
  assert.equal(checkOld(old, 200, stub(BASE), target).length, 2);
  assert.deepEqual(checkOld(old, 404, '', target), []);
});

test('index check: robots.txt that blocks a crawler or forgets the sitemap is caught', () => {
  const ok = 'User-agent: *\nAllow: /\n\nSitemap: https://sepd0x.github.io/pickroute/sitemap.xml\n';
  assert.deepEqual(checkRobots(ok, BASE + 'sitemap.xml'), []);
  assert.equal(checkRobots('User-agent: *\nDisallow: /\n', BASE + 'sitemap.xml').length, 2);
  assert.match(checkRobots(ok + 'User-agent: bingbot\nDisallow: /\n', BASE + 'sitemap.xml').join(), /blocks bingbot/);
});

test('index check: every page in site/sitemap.xml passes the page check as it is built', () => {
  const entries = parseSitemap(readFileSync(join(SITE, 'sitemap.xml'), 'utf8'));
  assert.ok(entries.length >= 50, `pages in the sitemap: ${entries.length}`);
  const problems = [];
  for (const e of entries) {
    const f = join(SITE, e.loc.replace(BASE, ''), 'index.html');
    if (!existsSync(f)) { problems.push(`${e.loc}: no file`); continue; }
    problems.push(...checkPage(e, 200, readFileSync(f, 'utf8')));
  }
  assert.deepEqual(problems, []);
});

test('index check: site/robots.txt lists the sitemap and blocks nothing', () => {
  assert.deepEqual(checkRobots(readFileSync(join(SITE, 'robots.txt'), 'utf8'), BASE + 'sitemap.xml'), []);
});
