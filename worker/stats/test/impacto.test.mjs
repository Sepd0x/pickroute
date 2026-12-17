// The Impact block: /api/impact (src/impact.js), its model (dashboard/v5/impact.js) and its drawing (dashboard/v5/impact-view.js).
// Counts only, never an install ID; every share with its "how many"; a period not measured is said, never a 0.
import { test, beforeEach, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import { impact, impactFrom, SERIES_DAYS } from '../src/impact.js';
import dashboard, { cachedImpact } from '../src/dashboard.js';
import { resetAccessCache } from '../src/access.js';
import { ASSETS } from '../src/assets.js';
import { buildImpact, share, rolling, markersOf, avgDelta, num1, verdict } from '../dashboard/v5/impact.js';
import { lineFloor, niceTop } from '../dashboard/v5/impact-view.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const NOW = Date.UTC(2026, 11, 4, 13, 0);
const day = (k) => new Date(NOW - k * 864e5).toISOString().slice(0, 10);   // k days before today

/** A report: install n, k days ago, with minutes (a minute makes the install-day real, as in the summary). */
function ping(DB, n, k, { app = '1.1.1', country = 'PT', minutes = 5, dev = 0, ts = NOW - k * 864e5 } = {}) {
  DB.raw.prepare('INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)')
    .run(day(k), ts, ID(n), app, 'w11', 'game', 'usb', minutes, dev, country);
}
const first = (DB, n, k) => DB.raw.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'first_start', 1, 0)").run(day(k), ID(n));

test('impact: per day, per 7 days and per 30 days, each against the period before, from complete days only', async () => {
  const DB = fakeD1();
  // installs 1..4 every day of the last 20 days; installs 5..6 only in the last 7 complete days; 7 only today
  for (let k = 0; k <= 20; k++) for (const n of [1, 2, 3, 4]) ping(DB, n, k);
  for (let k = 1; k <= 7; k++) { ping(DB, 5, k); ping(DB, 6, k); }
  ping(DB, 7, 0);
  first(DB, 5, 7); first(DB, 6, 3);
  const I = await impact(DB, { now: NOW });
  assert.equal(I.wau.n, 6);               // 1..6 in the 7 complete days
  assert.equal(I.wau.prev, 4);            // 1..4 the 7 before
  assert.equal(I.wau.new, 2, 'installs 5 and 6 started in the window');
  assert.equal(I.wau.returning, 4);
  assert.equal(I.dau.yesterday, 6);
  assert.equal(I.dau.avg7, 6);
  assert.equal(I.dau.prevAvg7, 4);
  assert.equal(I.dau.today, 5);            // 1..4 and 7
  assert.equal(I.mau.n, 6);
  // the data start 20 days ago: the 30 days before the month were not measured, so no comparison is made from them
  assert.equal(I.mau.prevComplete, false);
  assert.ok(I.mau.prevCovered < 30);
  assert.equal(I.series.days.length, SERIES_DAYS + 1);
  assert.equal(I.series.days.at(-1), day(0));
  // before the first report: null, not 0
  assert.equal(I.series.active[0], null);
  assert.equal(I.series.active.at(-1), 5);
  // a rolling window that reaches before the first report is null too
  assert.equal(I.series.wau[I.series.days.indexOf(day(14))], 4);
  assert.equal(I.series.wau[I.series.days.indexOf(day(18))], null);
  assert.deepEqual(I.bestDay, { day: day(1), n: 6 });
});

test('impact: the developer\'s PCs, dev builds and install-days with nothing real stay out; versions and countries count each install once', async () => {
  const DB = fakeD1();
  ping(DB, 1, 1, { app: '1.1.0', country: 'BR', ts: NOW - 864e5 - 1000 });
  ping(DB, 1, 1, { app: '1.1.1', country: 'BR' });       // the same install updated: counted once, by its newest report
  ping(DB, 2, 2, { app: '1.0.1', country: 'TR' });
  ping(DB, 3, 2, { dev: 1 });                           // a dev build
  ping(DB, 4, 2);                                       // one of the developer's PCs
  ping(DB, 5, 2, { minutes: 0 });                       // nothing real that day (no minute, account or click)
  ping(DB, 6, 3, { minutes: 0 });
  DB.raw.prepare("INSERT INTO clicks (day, id, name, n, dev) VALUES (?, ?, 'Regions_Click', 1, 0)").run(day(3), ID(6));   // ...but a click is
  const I = await impact(DB, { now: NOW, exclude: [ID(4)] });
  assert.equal(I.wau.n, 3);
  assert.deepEqual(I.versions.list, [{ name: '1.1.1', n: 2 }, { name: '1.0.1', n: 1 }]);
  assert.equal(I.versions.of, 3);
  assert.deepEqual(I.countries.list.map((x) => x.name), ['BR', 'PT', 'TR']);
  assert.equal(I.countries.of, 3);
  // never an install ID in the answer
  assert.doesNotMatch(JSON.stringify(I), /[0-9a-f]{32}/);
});

test('impact: the highest number at the same time ever comes from the live samples, with its hour', async () => {
  const DB = fakeD1();
  const h = Math.floor(NOW / 3600_000);
  DB.raw.prepare('INSERT INTO live_hourly (hour, dev, n, game, prot) VALUES (?, 0, 4, 3, 1), (?, 0, 2, 2, 0), (?, 1, 9, 9, 9)').run(h - 100, h - 5, h - 3);
  const I = await impact(DB, { now: NOW });
  assert.equal(I.peakEver.n, 4);
  assert.equal(I.peakEver.inGame, 3);
  assert.equal(I.peakEver.at, new Date((h - 100) * 3600_000).toISOString());
  assert.equal((await impact(fakeD1(), { now: NOW })).peakEver, null, 'no samples: no peak, not 0');
});

test('impact: an empty database is zeros where nothing happened and null where nothing was measured', () => {
  const I = impactFrom({ rows: [], firsts: [], today: day(0), kept: day(89) });
  assert.equal(I.wau.n, 0);
  assert.equal(I.dataFrom, null);
  assert.equal(I.stickiness, null);
  assert.equal(I.bestDay, null);
});

test('impact model: every share carries its "how many", and a small base says only the counts', () => {
  assert.equal(share(15, 64).text, '23% (15 de 64)');
  assert.equal(share(3, 7).text, '3 de 7');
  assert.equal(share(1, 0), null);
  assert.equal(avgDelta(6.1, 3).text, '+3,1');
  assert.equal(avgDelta(3, 6.1).text, '−3,1');
  assert.equal(num1(6.14), '6,1');
  assert.deepEqual(rolling([1, 2, 3, 4, 5, 6, 7, 8]).slice(5), [null, 4, 5]);
  assert.equal(rolling([1, null, 3, 4, 5, 6, 7, 8]).at(-1), null, 'a day not measured leaves the average out');
});

test('impact model: releases of the same day are one marker; downloads per day line up with the brief (03:07 UTC pictures)', () => {
  const days = [day(3), day(2), day(1), day(0)];
  const G = { releases: [{ tag: 'v1.1.1', date: day(2) }, { tag: 'v1.1.0', date: day(2) }, { tag: 'v1.0.0', date: day(40) }],
    stars: 21, history: { days: [{ day: day(2), exeDay: 5, stars: 10 }, { day: day(1), exeDay: 7, stars: 12 }, { day: day(0), exeDay: 9, stars: 20 }] } };
  assert.deepEqual(markersOf(G, days), [{ date: day(2), i: 1, label: '1.1.0 e 1.1.1', list: [{ v: '1.1.0', date: day(2) }, { v: '1.1.1', date: day(2) }] }]);
  const I = impactFrom({ rows: [{ day: day(1), id: 'a', ts: 1, app: '1.1.1', country: 'PT' }], firsts: [], today: day(0), kept: day(89) });
  const X = buildImpact({ I, G, B: { kpis: { stars: { total: 21, d7_added: 14 } } } });
  const at = (d) => X.github.downloads[X.github.days.indexOf(d)];
  assert.equal(at(day(2)), 7, "a day's downloads are the next day's picture");
  assert.equal(at(day(1)), 9);
  assert.equal(at(day(0)), null, 'today is not known until tomorrow');
  assert.equal(X.github.starsNow, 21);
  assert.equal(X.github.stars7, 14, 'the same stars as the board (the brief)');
});

test('impact model: one sentence says how the week changed and where the change comes from, only when it can', () => {
  const W = (n, prev, fresh, prevComplete = true) => ({ n, prev, new: fresh, returning: n - fresh, prevComplete });
  assert.equal(verdict(W(22, 11, 16)), 'Pessoas com estatísticas por semana: duplicou (11 para 22). 16 das 22 são novas: o número depende sobretudo de quem chega.');
  assert.match(verdict(W(30, 11, 5)), /^Pessoas com estatísticas por semana: mais do que duplicou \(11 para 30\)\. 25 das 30 já tinham a app/);
  assert.match(verdict(W(20, 21, 10)), /ficou estável \(21 para 20\)\. Metade são novas \(10\)/);
  assert.match(verdict(W(10, 20, 2)), /desceu \(20 para 10\)/);
  assert.equal(verdict(W(22, 11, 16, false)), null, 'the week before not all measured');
  assert.equal(verdict(W(4, 2, 1)), null, 'too few to conclude');
});

test('impact model: a period before that was not all measured has no arrow and says so', () => {
  const I = impactFrom({ rows: [{ day: day(3), id: 'a', ts: 1, app: '1.1.1', country: 'PT' }, { day: day(1), id: 'b', ts: 2, app: '1.1.1', country: 'BR' }], firsts: [], today: day(0), kept: day(89) });
  const X = buildImpact({ I });
  const mau = X.active.find((a) => a.id === 'mau');
  assert.equal(mau.delta, null);
  assert.match(mau.prevText, /sem comparação: os dados começam a/);
  const wau = X.active.find((a) => a.id === 'wau');
  assert.equal(wau.delta, null);
  // the chart starts at the first report, not a month of empty days
  assert.ok(X.people.days[0] <= day(3) && X.people.days.length >= 14);
  assert.equal(buildImpact({ I: null }), null);
  assert.equal(buildImpact({ I: { error: 'x' } }), null);
});

test('impact model: now, in game and protected say how many of how many; the peak of today never under now', () => {
  const I = impactFrom({ rows: [], firsts: [], today: day(0), kept: day(89), peak: { hour: Math.floor(NOW / 3600_000) - 300, n: 2, game: 1, prot: 0 } });
  const L = { now: 5, inGame: 4, protectedN: 1, peaks: { today: [1, 2, null], hour: 13, days: [{ date: day(1), max: 3 }, { date: day(0), max: 2 }] } };
  const X = buildImpact({ I, L });
  assert.equal(X.now.n, 5);
  assert.equal(X.now.game.text, '4 de 5');
  assert.equal(X.now.peakToday.n, 5);
  assert.equal(X.now.peakEver.n, 5, 'today beat the old peak');
  // data stopped: no "0 now"
  const S = buildImpact({ I, L, B: { kpis: {}, health: { checks: [{ id: 'freshness', status: 'bad', value: 300 }] } } });
  assert.equal(S.now.n, null);
  assert.equal(S.now.stale, true);
});

test('impact charts: columns always from zero; a line starts above zero only when zero would flatten the change', () => {
  assert.equal(lineFloor([2, 5, 8]), 0);
  assert.equal(lineFloor([3, 12, 29]), 0);
  assert.ok(lineFloor([180, 190, 210]) > 0);
  assert.ok(lineFloor([180, 190, 210]) <= 180);
  assert.equal(lineFloor([20, 21]), 0, 'a change of 1 is not blown up');
  assert.equal(niceTop(29), 30, 'not 50: half the chart empty hid the rise');
  assert.equal(niceTop(3), 4);
  assert.equal(niceTop(9), 10);
  const view = readFileSync(new URL('../dashboard/v5/impact-view.js', import.meta.url), 'utf8');
  assert.match(view, /const lo = o\.lineOnly \? lineFloor\(lineV\) : 0;/, 'only a line chart may start above zero');
  assert.match(view, /o eixo começa em/, 'and then it says where');
});

test('impact page: the block is on /dashboard first, reads /api/impact, and every text from the data goes through esc()', () => {
  const html = readFileSync(new URL('../dashboard/v5/index.html', import.meta.url), 'utf8');
  assert.ok(html.indexOf('id="impact"') > 0 && html.indexOf('id="impact"') < html.indexOf('id="board"'), 'Impact before the board');
  for (const id of ['board', 'counting', 'path', 'arrive', 'journey', 'pages', 'quality']) assert.match(html, new RegExp(`id="${id}"`), `nothing taken away: ${id}`);
  const home = readFileSync(new URL('../dashboard/v5/home.js', import.meta.url), 'utf8');
  assert.match(home, /get\('\/api\/impact'\)\.catch\(\(\) => null\)/, 'the page still opens when the block can\'t be read');
  const view = readFileSync(new URL('../dashboard/v5/impact-view.js', import.meta.url), 'utf8');
  for (const m of view.matchAll(/\$\{(X\.[a-zA-Z.]+(?:label|name|text|sub|prevText))\}/g)) assert.fail(`not escaped: ${m[1]}`);
  assert.doesNotMatch(view, /https?:\/\//, 'nothing from outside');
  // the same plain words as the rest of the page (worker.test.mjs, v5 jargon)
  const words = /instalação-dia|install-day|UTC|Lisboa|coorte|cohort|EXCLUDE_IDS|clássico|não medido|Unidade:|brief|DAU|WAU|MAU/;
  const model = readFileSync(new URL('../dashboard/v5/impact.js', import.meta.url), 'utf8');
  for (const s of [view, model]) {
    const visible = [...s.replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:'"])\/\/[^\n]*/g, '$1').matchAll(/'[^'\n]*'|`[^`]*`/g)].map((m) => m[0]).join('\n');
    assert.ok(!words.test(visible), `jargon in the Impact block: ${(visible.match(words) || [])[0]}`);
  }
  for (const f of ['v5/impact.js', 'v5/impact-view.js']) assert.ok(Object.hasOwn(ASSETS, f), `packed: ${f} (node tools/dashboard-assets.mjs)`);
  assert.equal(ASSETS['v5/impact.js'].body, readFileSync(new URL('../dashboard/v5/impact.js', import.meta.url), 'utf8').replaceAll('\r\n', '\n'), 'the packed copy is the file');
});

// ------------------------------------------------------------------ /api/impact behind Access, kept in the memo
const TEAM = 'https://impact-team.cloudflareaccess.com', AUD = 'b'.repeat(64), EMAIL = 'owner@example.com';
const b64 = (bytes) => Buffer.from(bytes).toString('base64url');
const pair = await crypto.subtle.generateKey({ name: 'RSASSA-PKCS1-v1_5', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' }, true, ['sign', 'verify']);
const jwk = { ...(await crypto.subtle.exportKey('jwk', pair.publicKey)), kid: 'k1', alg: 'RS256', use: 'sig' };
async function jwt() {
  const t = Math.floor(Date.now() / 1000);
  const head = b64(JSON.stringify({ alg: 'RS256', kid: 'k1', typ: 'JWT' })) + '.' + b64(JSON.stringify({ aud: [AUD], iss: TEAM, email: EMAIL, iat: t, nbf: t, exp: t + 3600, sub: 'x' }));
  return head + '.' + b64(new Uint8Array(await crypto.subtle.sign('RSASSA-PKCS1-v1_5', pair.privateKey, new TextEncoder().encode(head))));
}
const realFetch = globalThis.fetch;
beforeEach(() => {
  resetAccessCache();
  globalThis.fetch = async (url) => { if (String(url) === `${TEAM}/cdn-cgi/access/certs`) return Response.json({ keys: [jwk] }); throw new Error('no network in tests: ' + url); };
});
after(() => { globalThis.fetch = realFetch; });
const get = (path, token) => new Request('https://stats-dashboard.example.workers.dev' + path, { headers: token ? { 'cf-access-jwt-assertion': token } : {} });

test('/api/impact: only behind Access, no-store, counts only, the developer\'s PCs out, kept in the memo', async () => {
  const DB = fakeD1();
  const today = new Date().toISOString().slice(0, 10);
  const add = (n, d) => DB.raw.prepare('INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, ?, ?, ?, ?, ?, 0, ?)').run(d, Date.now() - 3600_000, ID(n), '1.1.1', 'w11', 'game', 'usb', 5, 'PT');
  const yd = new Date(Date.now() - 864e5).toISOString().slice(0, 10);
  add(1, yd); add(2, yd); add(3, today);
  const env = { TEAM_DOMAIN: TEAM, POLICY_AUD: AUD, DASHBOARD_EMAIL: EMAIL, DB, EXCLUDE_IDS: ID(2) };
  assert.equal((await dashboard.fetch(get('/api/impact'), env)).status, 403);
  const r = await dashboard.fetch(get('/api/impact', await jwt()), env);
  assert.equal(r.status, 200);
  assert.equal(r.headers.get('cache-control'), 'no-store');
  const body = await r.text();
  assert.doesNotMatch(body, /[0-9a-f]{32}/, 'never an install ID');
  const I = JSON.parse(body);
  assert.equal(I.dau.yesterday, 1, 'the developer\'s PC left out');
  assert.equal(I.dau.today, 1);
  assert.equal(DB.raw.prepare("SELECT COUNT(*) AS n FROM memo WHERE k LIKE 'impact|%'").get().n, 1);
  // the memo answers the second time, even with the reports gone
  DB.raw.exec('DELETE FROM pings');
  assert.equal((await cachedImpact(DB, { now: Date.now(), exclude: [ID(2)] })).dau.yesterday, 1);
});
