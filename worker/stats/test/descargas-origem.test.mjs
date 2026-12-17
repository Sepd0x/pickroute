// The download links that say where they were put (GET /get?from=..., src/get.js): a 302 to the exe on GitHub every time, and a count
// per day and place with nothing else, only from people (no previews, no Do Not Track, no hosting networks).
import { test, beforeEach, afterEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import ingest, { SITE_ROWS } from '../src/index.js';
import { FROM, source, exeOf, target, forgetReleaseMemo, RELEASE_JSON } from '../src/get.js';
import { summary } from '../src/api.js';
import { buildBrief } from '../src/brief.js';
import { githubHistory, tableNames, updateChecks, openWindows } from '../src/dashboard.js';
import { buildHome } from '../dashboard/v5/model.js';

// The brief as the dashboard builds it, with no live count and no GitHub picture. Not imported from brief.test.mjs: importing a test
// file inside a test makes its tests children of this one, and a slower machine (CI) cancels them before they end.
const briefAt = async (DB, now) => buildBrief({ S: await summary(DB, { period: 30, f: { version: 'all', country: 'all', mode: 'all', link: 'all' }, dev: false, now }),
  L: null, G: null, GH: await githubHistory(DB, now), UC: await updateChecks(DB, now), OW: await openWindows(DB, now), tables: await tableNames(DB), now, excluded: 2 });

const EXE = (tag) => `https://github.com/Sepd0x/pickroute/releases/download/${tag}/Pickroute.exe`;
const today = () => new Date().toISOString().slice(0, 10);
const UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36';
const get = (q, { headers = {}, cf = { country: 'PT', asn: 3243 }, method = 'GET' } = {}) => {
  const r = new Request(`https://stats.example.workers.dev/get${q}`, { method, headers: { 'user-agent': UA, 'cf-connecting-ip': '198.51.100.7', ...headers }, redirect: 'manual' });
  Object.defineProperty(r, 'cf', { value: cf });
  return r;
};
const rows = (DB) => DB.raw.prepare('SELECT day, src, n FROM gets ORDER BY src').all().map((r) => ({ ...r }));

// The website's release.json, as GitHub Pages would answer it
let site, asked;
const realFetch = globalThis.fetch;
beforeEach(() => {
  forgetReleaseMemo();
  site = { status: 200, body: { tag: 'v1.2.3', asset: 'Pickroute.exe' } };
  asked = [];
  globalThis.fetch = async (url) => {
    asked.push(String(url));
    if (site.status === 'down') throw new TypeError('fetch failed');
    return new Response(JSON.stringify(site.body), { status: site.status, headers: { 'content-type': 'application/json' } });
  };
});
afterEach(() => { globalThis.fetch = realFetch; });

test('download link: a 302 straight to the exe of the tag it names, counted once under its place, with nothing else kept', async () => {
  const DB = fakeD1();
  const r = await ingest.fetch(get('?from=gamebanana&v=v1.2.3'), { DB });
  assert.equal(r.status, 302);
  assert.equal(r.headers.get('location'), EXE('v1.2.3'));
  assert.equal(r.headers.get('cache-control'), 'no-store', 'every click reaches the Worker, none kept by the browser');
  assert.equal(await r.text(), '', 'the exe never passes through the Worker');
  await ingest.fetch(get('?from=GameBanana&v=v1.2.3'), { DB });
  await ingest.fetch(get('?from=readme&v=v1.2.3'), { DB });
  assert.deepEqual(rows(DB), [{ day: today(), src: 'gamebanana', n: 2 }, { day: today(), src: 'readme', n: 1 }]);
  // The table has the day, the place and the count only: no IP, no country, no version, no browser
  const cols = DB.raw.prepare('PRAGMA table_info(gets)').all().map((c) => c.name);
  assert.deepEqual(cols, ['day', 'src', 'n']);
  assert.deepEqual(asked, [], 'with v, nothing else is asked');
});

test('download link: only names from the fixed list are kept; anything typed is "other", no name is "none"', async () => {
  const DB = fakeD1();
  for (const q of ['?from=evil.example%2Fpath', '?from=<script>', '?from=' + 'a'.repeat(500), '?from=readme2']) {
    const r = await ingest.fetch(get(q + '&v=v1.2.3'), { DB });
    assert.equal(r.status, 302, q);
  }
  await ingest.fetch(get('?v=v1.2.3'), { DB });
  await ingest.fetch(get('?from=&v=v1.2.3'), { DB });
  assert.deepEqual(rows(DB).map((x) => [x.src, x.n]), [['none', 2], ['other', 4]]);
  for (const f of FROM) assert.match(f, /^[a-z][a-z0-9-]{0,24}$/, f);
  assert.ok(['site', 'readme', 'gamebanana', 'steam-guide', 'youtube', 'creator', 'ai', 'llms'].every((f) => FROM.includes(f)));
  assert.equal(source(new URL('https://x/get?from=Site')), 'site');
});

test('download link: a tag that cannot be one never makes the address; the website\'s release is used instead, never GitHub\'s Latest', async () => {
  assert.equal(exeOf('v1.2.4-beta.1'), EXE('v1.2.4-beta.1'));
  for (const bad of ['1.2.3', 'v1.2', 'v1.2.3/../../evil', 'v1.2.3?x=1', 'v1.2.3#', 'https://evil.example/x.exe', '', null]) assert.equal(exeOf(bad), null, String(bad));
  const DB = fakeD1();
  const r = await ingest.fetch(get('?from=youtube&v=..%2F..%2Fevil'), { DB });
  assert.equal(r.headers.get('location'), EXE('v1.2.3'));
  assert.deepEqual(asked, [RELEASE_JSON]);
  // Read once, then from memory: one read every few minutes, not one a click
  await ingest.fetch(get('?from=youtube'), { DB });
  assert.equal(asked.length, 1);
  for (const l of [r.headers.get('location')]) assert.ok(!/releases\/latest/.test(l), l);
});

test('download link: with the website down or its release.json wrong, the link still goes to GitHub', async () => {
  const DB = fakeD1();
  for (const s of ['down', 500]) {
    forgetReleaseMemo();
    site.status = s;
    const r = await ingest.fetch(get('?from=discord'), { DB });
    assert.equal(r.status, 302);
    assert.equal(r.headers.get('location'), 'https://github.com/Sepd0x/pickroute/releases', String(s));
  }
  forgetReleaseMemo();
  site = { status: 200, body: { tag: 'https://evil.example/', asset: 'Pickroute.exe' } };
  assert.equal(await target(new URL('https://x/get?from=x')), 'https://github.com/Sepd0x/pickroute/releases');
  forgetReleaseMemo();
  site = { status: 200, body: { tag: 'v1.2.3', asset: 'Other.exe' } };
  assert.equal(await target(new URL('https://x/get')), 'https://github.com/Sepd0x/pickroute/releases');
  // and the count still went in: only the target was unknown
  assert.deepEqual(rows(DB).map((x) => [x.src, x.n]), [['discord', 2]]);
});

test('download link: with the database down or the day over budget, the answer is the same 302, only the count is left out', async () => {
  const broken = { prepare() { throw new Error('D1 down'); }, batch() { throw new Error('D1 down'); } };
  for (const env of [{ DB: broken }, {}]) {
    const r = await ingest.fetch(get('?from=reddit&v=v1.2.3'), env);
    assert.equal(r.status, 302);
    assert.equal(r.headers.get('location'), EXE('v1.2.3'));
  }
  const DB = fakeD1();
  DB.raw.prepare('INSERT INTO budget (day, rows) VALUES (?, ?)').run(`${today()}:site`, SITE_ROWS - 1);
  const r = await ingest.fetch(get('?from=reddit&v=v1.2.3'), { DB });
  assert.equal(r.status, 302);
  assert.deepEqual(rows(DB), []);
  // A table dropped since: made again, the count goes in
  const old = fakeD1();
  old.raw.exec('DROP TABLE gets');
  await ingest.fetch(get('?from=reddit&v=v1.2.3'), { DB: old });
  assert.deepEqual(rows(old).map((x) => [x.src, x.n]), [['reddit', 1]]);
});

test('download link: the 302 does not wait on the count (it goes to waitUntil)', async () => {
  const DB = fakeD1();
  const later = [];
  const r = await ingest.fetch(get('?from=x&v=v1.2.3'), { DB }, { waitUntil: (p) => later.push(p) });
  assert.equal(r.status, 302);
  assert.equal(later.length, 1);
  await Promise.all(later);
  assert.deepEqual(rows(DB).map((x) => [x.src, x.n]), [['x', 1]]);
});

test('download link: link previews, bots, scripts, Do Not Track, GPC, hosting networks, HEAD and the per-IP limit are sent on but not counted', async () => {
  const DB = fakeD1();
  const not = [
    { headers: { 'user-agent': 'Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)' } },
    { headers: { 'user-agent': 'TelegramBot (like TwitterBot)' } },
    { headers: { 'user-agent': 'WhatsApp/2.24' } },
    { headers: { 'user-agent': 'facebookexternalhit/1.1' } },
    { headers: { 'user-agent': 'Slackbot-LinkExpanding 1.0' } },
    { headers: { 'user-agent': 'curl/8.4.0' } },
    { headers: { 'user-agent': 'python-requests/2.31' } },
    { headers: { 'user-agent': '' } },
    { headers: { dnt: '1' } },
    { headers: { 'sec-gpc': '1' } },
    { cf: { country: 'US', asn: 16509 } },
    { method: 'HEAD' },
  ];
  for (const o of not) {
    const r = await ingest.fetch(get('?from=reddit&v=v1.2.3', o), { DB });
    assert.equal(r.status, 302, JSON.stringify(o));
    assert.equal(r.headers.get('location'), EXE('v1.2.3'));
  }
  const full = { limit: async () => ({ success: false }) };
  assert.equal((await ingest.fetch(get('?from=reddit&v=v1.2.3'), { DB, RL_SITE: full })).status, 302);
  assert.deepEqual(rows(DB), [], 'none of them counted');
  assert.equal((await ingest.fetch(get('?from=reddit', { method: 'POST' }), { DB })).status, 405);
});

test('download link: the place is never joined to anything about the sender, in the table or anywhere else in the database', async () => {
  const DB = fakeD1();
  await ingest.fetch(get('?from=steam-guide&v=v1.2.3', { headers: { 'cf-connecting-ip': '203.0.113.99' }, cf: { country: 'KZ', asn: 9198 } }), { DB });
  const dump = JSON.stringify(DB.raw.prepare("SELECT name FROM sqlite_master WHERE type = 'table'").all()
    .map((t) => DB.raw.prepare(`SELECT * FROM "${t.name}"`).all()));
  for (const s of ['203.0.113.99', 'KZ', '9198', UA]) assert.ok(!dump.includes(s), s);
  assert.deepEqual(rows(DB).map((x) => [x.src, x.n]), [['steam-guide', 1]]);
});

test('download link: the dashboard shows the clicks per place over the 7 complete days, by name, and nothing before the table exists', async () => {
  const NOW = Date.parse('2026-11-20T15:30:00Z');
  const d = (n) => new Date(NOW - n * 864e5).toISOString().slice(0, 10);
  const DB = fakeD1();
  const ins = DB.raw.prepare('INSERT INTO gets (day, src, n) VALUES (?, ?, ?)');
  ins.run(d(1), 'gamebanana', 3); ins.run(d(2), 'gamebanana', 2); ins.run(d(3), 'readme', 4); ins.run(d(1), 'other', 1);
  ins.run(d(0), 'readme', 50);   // today: left out until it ends
  ins.run(d(9), 'youtube', 70);  // before the 7 days
  const B = JSON.parse(JSON.stringify(await briefAt(DB, NOW)));
  assert.deepEqual(B.acquisition.download_link_clicks_d7, [{ from: 'gamebanana', n: 5 }, { from: 'readme', n: 4 }, { from: 'other', n: 1 }]);
  assert.ok(B.definitions.download_link_clicks_d7.includes('not a download'));
  const H = buildHome({ B, G: null, L: null });
  assert.deepEqual(H.links, [{ name: 'GameBanana', n: 5 }, { name: 'README do GitHub', n: 4 }, { name: 'Nome desconhecido', n: 1 }]);
  // Before the migration: no group, never zeros said as data
  const old = fakeD1();
  old.raw.exec('DROP TABLE gets');
  const B0 = JSON.parse(JSON.stringify(await briefAt(old, NOW)));
  assert.equal(B0.acquisition.download_link_clicks_d7, null);
  assert.equal(buildHome({ B: B0, G: null, L: null }).links, null);
});

test('download link: a release in tools/known-bad.json is never given; the link gets the website\'s release, and good tags stay as they were', async () => {
  const bad = Object.keys(JSON.parse(readFileSync(new URL('../../../tools/known-bad.json', import.meta.url), 'utf8')).versions);
  assert.ok(bad.length >= 1);
  const DB = fakeD1();
  for (const v of bad) {
    const r = await ingest.fetch(get(`?from=gamebanana&v=v${v}`), { DB });
    assert.equal(r.status, 302);
    assert.equal(r.headers.get('location'), EXE('v1.2.3'), `v${v} goes to the website's release`);
  }
  // A good tag and a link without one (the website's release) are the same as before
  assert.equal((await ingest.fetch(get('?from=gamebanana&v=v1.2.3'), { DB })).headers.get('location'), EXE('v1.2.3'));
  assert.equal((await ingest.fetch(get('?from=gamebanana&v=v1.1.1'), { DB })).headers.get('location'), EXE('v1.1.1'));
  assert.equal((await ingest.fetch(get('?from=gamebanana'), { DB })).headers.get('location'), EXE('v1.2.3'));
  // The clicks still count, under their place
  assert.deepEqual(rows(DB).map((x) => [x.src, x.n]), [['gamebanana', bad.length + 3]]);
  // A website release.json that names a withdrawn release is not followed either
  forgetReleaseMemo();
  site = { status: 200, body: { tag: `v${bad[0]}`, asset: 'Pickroute.exe' } };
  assert.equal(await target(new URL(`https://x/get?v=v${bad[0]}`)), 'https://github.com/Sepd0x/pickroute/releases');
});
