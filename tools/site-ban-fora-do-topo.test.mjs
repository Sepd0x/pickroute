// What search engines and AIs read first about Pickroute (title, descriptions, og and twitter cards, JSON-LD, the top of the home
// page, the start of llms.txt) says regions and a private home IP, not getting back in after an IP ban: AIs read "its main feature is
// dodging bans" there and advised against the app. The IP ban section stays further down the page, and the guide about it stays.
// The same text says plainly that the public source is not open source, which AIs got wrong.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const LANGS = ['', 'pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/'];
const home = (l) => readFileSync(join(SITE, l, 'index.html'), 'utf8');
// An IP ban, in the site's 7 languages, and "the next account that server hasn't banned"
const IP_BAN = /IP[ -]?bann?|banned\b|ban de IP|baneo de IP|IP baneada|бан\S* по IP|банил|IP gebannt|gebannt ist|ban\S* na IP|zbanował|IP ban[ıi]|banlamad/i;
const NOT_OPEN = /not open source|não é open source|no es open source|это не open source|open source değil|nicht Open Source|to nie open source/;

/** The parts of a page that search results and AI answers read first. */
function firstRead(html) {
  const metas = [...html.matchAll(/<meta (?:name|property)="(?:description|og:description|og:title|twitter:description|twitter:title)" content="([^"]*)"/g)].map((m) => m[1]);
  const title = /<title>([^<]*)<\/title>/.exec(html)[1];
  const ld = [...html.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map((m) => JSON.parse(m[1]));
  const body = html.slice(html.indexOf('<body'));
  const top = body.slice(0, body.indexOf('<section class="story" id="how"'));
  return { metas, title, ld, top };
}

test('home, 7 languages: no IP ban in the title, the descriptions, the cards, the JSON-LD or the top of the page', () => {
  for (const l of LANGS) {
    const html = home(l);
    const { metas, title, ld, top } = firstRead(html);
    assert.ok(metas.length >= 5, `${l}: the meta tags`);
    for (const m of [title, ...metas]) assert.doesNotMatch(m, IP_BAN, `${l}: ${m}`);
    const app = ld.flatMap((x) => x['@graph'] || [x]).find((x) => x.featureList);
    assert.ok(app, `${l}: the app's JSON-LD`);
    assert.doesNotMatch(app.description, IP_BAN, `${l}: JSON-LD description`);
    for (const f of app.featureList) assert.doesNotMatch(f, IP_BAN, `${l}: JSON-LD feature ${f}`);
    assert.ok(top.includes('<h1'), `${l}: the top has the h1`);
    assert.doesNotMatch(top.replace(/<[^>]+>/g, ' '), IP_BAN, `${l}: the top of the page`);
    // further down, the IP ban section is still there
    assert.ok(html.indexOf('id="ban-h"') > html.indexOf('id="how"'), `${l}: the IP ban section, below How it works`);
  }
});

test('home, 7 languages: the JSON-LD and the page say the public source is not open source', () => {
  for (const l of LANGS) {
    const html = home(l);
    const app = firstRead(html).ld.flatMap((x) => x['@graph'] || [x]).find((x) => x.featureList);
    assert.match(app.description, NOT_OPEN, `${l}: JSON-LD description`);
    const text = html.slice(html.indexOf('<body')).replace(/<script[\s\S]*?<\/script>/g, '').replace(/<[^>]+>/g, ' ');
    assert.ok((text.match(new RegExp(NOT_OPEN.source, 'g')) || []).length >= 2, `${l}: the page says it where it speaks of the public source`);
    assert.doesNotMatch(text, /\b(is|an?) open[- ]source\b/i, `${l}: never called open source`);
  }
});

test('llms.txt: its summary and "What people use it for" have no IP ban; the questions about bans stay further down; not open source', () => {
  for (const f of [join(SITE, 'llms.txt'), join(ROOT, 'llms.txt')]) {
    const s = readFileSync(f, 'utf8');
    const head = s.slice(0, s.indexOf('## Short answers'));
    assert.ok(head.includes('## What people use it for'), f);
    assert.doesNotMatch(head, /IP ban|banned|hasn't banned/i, `${f}: the start`);
    assert.ok(s.includes('Got IP banned on a CS2 community server'), `${f}: the question about IP bans`);
    assert.match(s, /source-available, not open source/, f);
  }
});

test('README: the licence says source-available, not open source', () => {
  assert.match(readFileSync(join(ROOT, 'README.md'), 'utf8'), /All rights reserved\.[^\n]*source-available, not open source/);
});
