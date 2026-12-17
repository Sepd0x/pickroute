// 1.2.0 (src/latest.js): how many apps are open now. An open app sends GET /v1/open?ch=stable|test every 30 minutes (one when it
// opens); the Worker adds 1 to the 30-minute UTC window and channel (no IP, no country, no version, no ID), answers 204, stops at
// OPEN_CAP, doesn't count above the per-IP limit, and refuses anything but ?ch=stable or ?ch=test. The dashboard Worker's cron deletes
// windows older than 90 days; the brief and the dashboard page show the last complete window, today's peak, 7 days of windows and,
// day by day, the downloads next to the installs and the open apps.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker from '../src/index.js';
import { openWindows } from '../src/dashboard.js';
import { open, OPEN_CAP, OPEN_WINDOW_MS, OPEN_KEEP_DAYS, OPEN_WINDOWS_DDL, LATEST_CAP, windowOf, readOpen, pruneOpen } from '../src/latest.js';
import { openBlock, DEFINITIONS } from '../src/brief.js';
import { ASSETS } from '../src/assets.js';

const limiter = (ok) => ({ limit: async () => ({ success: ok }) });
const req = (q, init = {}) => new Request(`https://stats.example/v1/open${q}`, { headers: { 'cf-connecting-ip': '203.0.113.9', 'user-agent': 'Pickroute', 'x-pickroute-open': '1' }, ...init });
const rows = (DB) => DB.raw.prepare('SELECT at, ch, n FROM open_windows ORDER BY at, ch').all().map((r) => ({ ...r }));
const H = OPEN_WINDOW_MS;

test('open apps: GET /v1/open?ch=stable answers 204 with nothing in it, not kept by anyone in between, and adds 1 to its window', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(req('?ch=stable'), { DB, RL_OPEN: limiter(true) });
  assert.equal(r.status, 204);
  assert.equal(await r.text(), '');
  assert.equal(r.headers.get('cache-control'), 'no-store');
  const got = rows(DB);
  assert.equal(got.length, 1);
  assert.deepEqual({ ch: got[0].ch, n: got[0].n }, { ch: 'stable', n: 1 });
  assert.equal(got[0].at % H, 0, 'the start of a 30-minute UTC window');
  assert.ok(Date.now() - got[0].at < H);
});

test('open apps: the Worker writes only (window, channel, n), adding 1 in one statement, each window and channel apart', async () => {
  const DB = fakeD1(), T = Date.UTC(2026, 11, 4, 21, 10), env = { DB };
  for (const [q, t] of [['?ch=stable', T], ['?ch=stable', T + 60_000], ['?ch=test', T], ['?ch=stable', T + H]]) assert.equal((await open(new URL('https://x/v1/open' + q), env, { now: t })).status, 204);
  const w = windowOf(T);
  assert.equal(w, Date.UTC(2026, 11, 4, 21, 0));
  assert.deepEqual(rows(DB), [{ at: w, ch: 'stable', n: 2 }, { at: w, ch: 'test', n: 1 }, { at: w + H, ch: 'stable', n: 1 }]);
  // the table has nothing else to hold: no IP, country, version or ID column
  assert.deepEqual(DB.raw.prepare('PRAGMA table_info(open_windows)').all().map((c) => c.name), ['at', 'ch', 'n']);
  const src = readFileSync(new URL('../src/latest.js', import.meta.url), 'utf8').replace(/\r\n/g, '\n');
  assert.match(src, /ON CONFLICT \(at, ch\) DO UPDATE SET n = n \+ 1 WHERE n < \$\{OPEN_CAP\}/);
  const fn = src.slice(src.indexOf('export async function open('), src.indexOf('\n}\n', src.indexOf('export async function open(')));
  assert.ok(fn.includes('(url, env,') && !/request|headers\.get|cf-connecting-ip|user-agent|country/i.test(fn.replace(/^\s*\/\/.*$/gm, '')), 'open() is given the URL only, never the request');
});

test('open apps: over the per-IP limit the answer is the same 204 but nothing is added; its own limit, shared with no other route', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(req('?ch=stable'), { DB, RL_OPEN: limiter(false) });
  assert.equal(r.status, 204);
  assert.deepEqual(rows(DB), []);
  const idx = readFileSync(new URL('../src/index.js', import.meta.url), 'utf8');
  assert.match(idx, /url\.pathname === '\/v1\/open'[\s\S]{0,600}open\(url, env, \{ counted: openFromApp\(request\) && await ipAllowed\(request, env\.RL_OPEN\) \}\)/);
  // 1.2.3: the first-start count (/v1/first, once an install) shares it; no other route uses it
  assert.equal(idx.match(/env\.RL_OPEN/g).length, 2, 'only /v1/open and /v1/first use RL_OPEN');
  assert.match(idx, /url\.pathname === '\/v1\/first'[\s\S]{0,600}first\(url, env, \{ counted: openFromApp\(request\) && await ipAllowed\(request, env\.RL_OPEN\) \}\)/);
  const wr = readFileSync(new URL('../wrangler.jsonc', import.meta.url), 'utf8');
  assert.match(wr, /"name": "RL_OPEN", "namespace_id": "1110", "simple": \{ "limit": 6, "period": 60 \}/);
});

test('open apps: only the app\'s signal counts: Origin, Sec-Fetch-* or no x-pickroute-open header get the same 204 and add nothing', async () => {
  const DB = fakeD1();
  let asked = 0;
  const RL_OPEN = { limit: async () => { asked++; return { success: true }; } };
  for (const h of [{ 'x-pickroute-open': '' }, { 'x-pickroute-open': '0' }, { origin: 'https://example.com' }, { 'sec-fetch-site': 'cross-site' }, { 'sec-fetch-mode': 'no-cors' }]) {
    const headers = { 'cf-connecting-ip': '203.0.113.9', 'x-pickroute-open': '1', ...h };
    if (h['x-pickroute-open'] === '') delete headers['x-pickroute-open'];
    const r = await worker.fetch(new Request('https://stats.example/v1/open?ch=stable', { headers }), { DB, RL_OPEN });
    assert.equal(r.status, 204, JSON.stringify(h));
  }
  assert.deepEqual(rows(DB), []);
  assert.equal(asked, 0, 'a browser\'s request never uses up the per-IP limit of the apps behind the same IP');
});

test('open apps: 1,000 signals from one IP answer 204 every time and count at most the per-IP limit', async () => {
  const DB = fakeD1();
  const seen = new Map();
  const RL_OPEN = { limit: async ({ key }) => { const n = (seen.get(key) || 0) + 1; seen.set(key, n); return { success: n <= 6 }; } };
  for (let i = 0; i < 1000; i++) assert.equal((await worker.fetch(req('?ch=stable'), { DB, RL_OPEN })).status, 204);
  assert.equal(rows(DB).reduce((s, r) => s + r.n, 0), 6);
});

test('open apps: 100 signals at the same moment on a slow database don\'t pass OPEN_CAP (one statement, no read before)', async () => {
  const d = fakeD1();
  d.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)').run(windowOf(Date.now()), 'stable', OPEN_CAP - 3);
  const later = () => new Promise((r) => setTimeout(r, 3));
  const wrap = (s) => ({ ...s, bind: (...a) => wrap(s.bind(...a)), first: async () => { await later(); return s.first(); }, all: async () => { await later(); return s.all(); }, run: async () => { await later(); return s.run(); } });
  const DB = { raw: d.raw, prepare: (sql) => wrap(d.prepare(sql)), batch: async (l) => { await later(); return d.batch(l); } };
  await Promise.all(Array.from({ length: 100 }, () => worker.fetch(req('?ch=stable'), { DB, RL_OPEN: limiter(true) })));
  assert.equal(rows(d)[0].n, OPEN_CAP);
});

test('open apps: ch other than stable or test, a missing ch or anything more in the query is refused and not counted; only GET', async () => {
  const DB = fakeD1();
  for (const q of ['', '?ch=', '?ch=beta', '?ch=STABLE', '?ch=stable&v=1.2.0', '?ch=stable&ch=test', '?id=abc', '?ch=stable&id=abc', '?ch=stable&open=1'])
    assert.equal((await worker.fetch(req(q), { DB, RL_OPEN: limiter(true) })).status, 400, q);
  assert.equal((await worker.fetch(req('?ch=stable', { method: 'POST', body: '{}' }), { DB, RL_OPEN: limiter(true) })).status, 405);
  assert.deepEqual(rows(DB), []);
});

test('open apps: a window and channel stop at OPEN_CAP (no write above it), and the most a day can write stays small', async () => {
  const DB = fakeD1(), T = Date.UTC(2026, 11, 4, 12, 5);
  DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)').run(windowOf(T), 'stable', OPEN_CAP - 1);
  for (let i = 0; i < 5; i++) await open(new URL('https://x/v1/open?ch=stable'), { DB }, { now: T });
  assert.equal(DB.raw.prepare('SELECT n FROM open_windows WHERE ch = ?').get('stable').n, OPEN_CAP);
  // 48 windows a day, 2 channels: at most this many writes a day, far below the update check's 2 × LATEST_CAP
  assert.ok(OPEN_CAP * 48 * 2 <= 10_000, `${OPEN_CAP * 48 * 2} writes a day at the cap`);
  assert.ok(OPEN_CAP * 48 * 2 < 2 * LATEST_CAP);
});

test('open apps: a database without the table gets it on the first signal (the same text as schema.sql and the migration)', async () => {
  const DB = fakeD1();
  DB.raw.exec('DROP TABLE open_windows');
  assert.equal(await readOpen(DB, 0), null, 'the dashboard says the table is missing, not "0 apps"');
  assert.equal((await worker.fetch(req('?ch=test'), { DB, RL_OPEN: limiter(true) })).status, 204);
  assert.equal(rows(DB).length, 1);
  const flat = (s) => s.replace(/\r\n/g, '\n');
  assert.ok(flat(readFileSync(new URL('../schema.sql', import.meta.url), 'utf8')).includes(OPEN_WINDOWS_DDL + ';'), 'schema.sql');
  const mig = flat(readFileSync(new URL('../migrations/0007-open-windows.sql', import.meta.url), 'utf8'));
  assert.ok(mig.includes(OPEN_WINDOWS_DDL + ';'), 'migrations/0007');
  assert.match(mig, /no IP, no country, no version, no ID/);
});

test('open apps: the daily cleanup deletes windows older than 90 days and keeps the rest', async () => {
  const DB = fakeD1(), NOW = Date.UTC(2026, 11, 4, 3, 7);
  const add = DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)');
  add.run(windowOf(NOW - (OPEN_KEEP_DAYS + 1) * 864e5), 'stable', 3);
  add.run(windowOf(NOW - (OPEN_KEEP_DAYS - 1) * 864e5), 'stable', 2);
  add.run(windowOf(NOW - 3600_000), 'test', 1);
  assert.equal(OPEN_KEEP_DAYS, 90);
  assert.equal(await pruneOpen(DB, NOW), 1);
  // run by the daily cron, next to the other cleanups
  const cron = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  const daily = cron.slice(cron.indexOf('if (controller?.cron === DAILY_CRON) {'), cron.indexOf('await sampleLive('));
  assert.ok(daily.includes('await pruneOpen(env.DB, now).catch(() => 0);'), 'the daily cron deletes them');
  assert.deepEqual(rows(DB).map((r) => r.n), [2, 1]);
  DB.raw.exec('DROP TABLE open_windows');
  assert.equal(await pruneOpen(DB, NOW), 0, 'no table: nothing to do, no error');
});

test('open apps: the brief block: the last complete window, the one running, today\'s peak, 7 days of windows, the windows at the cap', async () => {
  const DB = fakeD1();
  const NOW = Date.UTC(2026, 11, 4, 21, 40), today = '2026-12-04';
  const add = DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)');
  add.run(Date.UTC(2026, 11, 4, 21, 0), 'stable', 3); add.run(Date.UTC(2026, 11, 4, 21, 0), 'test', 1);   // the last complete window: 4
  add.run(Date.UTC(2026, 11, 4, 21, 30), 'stable', 2);   // running
  add.run(Date.UTC(2026, 11, 4, 18, 30), 'stable', 6);   // today's peak
  add.run(Date.UTC(2026, 11, 3, 20, 0), 'stable', OPEN_CAP);   // yesterday, at the cap
  add.run(Date.UTC(2026, 10, 26, 12, 0), 'stable', 9);   // before the 7 days: read (16 Dec.: 14 days, for Impacto's peaks by day), not in the block
  add.run(Date.UTC(2026, 10, 19, 12, 0), 'stable', 9);   // before the 14 days: not read
  const OW = await openWindows(DB, NOW);
  assert.ok(OW.every((r) => r.at >= Date.UTC(2026, 10, 20)), 'from the UTC midnight 14 days before today');
  assert.ok(OW.some((r) => r.at === Date.UTC(2026, 10, 26, 12, 0)));
  const b = openBlock(OW, NOW, { today });
  assert.equal(b.window_minutes, 30);
  assert.deepEqual(b.last_window, { at: '2026-12-04T21:00:00Z', n: 4, stable: 3, test: 1 });
  assert.deepEqual(b.current_window, { at: '2026-12-04T21:30:00Z', n: 2 });
  assert.deepEqual(b.peak_today, { at: '2026-12-04T18:30:00Z', n: 6 });
  assert.equal(b.series.from, '2026-11-27T00:00:00Z');
  assert.equal(b.series.n.length, 7 * 48 + 43, 'every window from the 7 days before today to 21:00 today');
  assert.equal(b.series.n.at(-1), 4);
  assert.deepEqual(b.at_cap, ['2026-12-03T20:00:00Z']);
  assert.equal(b.reason, undefined);
  // no ID in it, ever: only numbers and times
  assert.doesNotMatch(JSON.stringify(b), /[0-9a-f]{32}|"ip"|country|version"/i);
  // a past day's brief has no "running" window
  const past = openBlock(OW, Date.parse('2026-12-03T23:59:59Z'), { historical: true, today: '2026-12-03' });
  assert.deepEqual(past.current_window, { at: null, n: null });
  assert.equal(past.peak_today.n, OPEN_CAP);
  // no table: the same keys, null, with the reason
  const none = openBlock(null, NOW, { today });
  assert.equal(none.reason, 'table_missing');
  assert.deepEqual([none.last_window.n, none.peak_today.n, none.series.n.length], [null, null, 0]);
  assert.ok(DEFINITIONS.app_open && /not people/.test(DEFINITIONS.app_open), 'the brief says what it is');
});

test('open apps: the dashboard page: the number, today\'s peak, the 7 days and the downloads next to the installs, said without an ID', async () => {
  const { openNow, buildHome } = await import('../dashboard/v5/model.js');
  const NOW = Date.UTC(2026, 11, 4, 21, 40), today = '2026-12-04';
  const OW = [{ at: Date.UTC(2026, 11, 4, 21, 0), ch: 'stable', n: 3 }, { at: Date.UTC(2026, 11, 3, 20, 0), ch: 'stable', n: 5 }, { at: Date.UTC(2026, 11, 3, 20, 30), ch: 'stable', n: 2 }];
  const O = openBlock(OW, NOW, { today });
  const days = []; for (let k = 29; k >= 0; k--) days.push(new Date(Date.UTC(2026, 11, 4) - k * 864e5).toISOString().slice(0, 10));
  const S = { days, exe_downloads: days.map((d, i) => (d === today ? null : i % 5)), new_installs: days.map(() => 1) };
  const U = { days, total: days.map((d) => (d === '2026-12-03' ? 2 : 0)) };
  const o = openNow(O, U, S, today);
  assert.equal(o.now, 3);
  assert.equal(o.at, '2026-12-04T21:00:00Z');
  assert.equal(o.days.length, 8, '7 complete days and today');
  assert.deepEqual(o.days.find((d) => d.date === '2026-12-03'), { date: '2026-12-03', today: false, downloads: S.exe_downloads[days.indexOf('2026-12-03')], fresh: 1, checks: 2, peak: 5 });
  assert.equal(o.days.at(-1).today, true);
  assert.equal(o.week.peak, 5);
  assert.equal(o.week.fresh, 7);
  // before 1.2.0 (no table): no number, the table of downloads still there
  const none = openNow(openBlock(null, NOW, { today }), U, S, today);
  assert.deepEqual([none.missing, none.now, none.days.length, none.days[0].peak], [true, null, 8, null]);
  // the page: its own card, in the packed copy too, nothing taken away
  const html = readFileSync(new URL('../dashboard/v5/index.html', import.meta.url), 'utf8');
  assert.match(html, /<section class="card impact" id="impact" hidden><\/section>\s*<section class="card open" id="open" hidden><\/section>/);
  for (const id of ['hero', 'changes', 'impact', 'welcome', 'board', 'counting', 'path', 'arrive', 'journey', 'pages', 'quality']) assert.ok(html.includes(`id="${id}"`), id);
  const home = readFileSync(new URL('../dashboard/v5/home.js', import.meta.url), 'utf8');
  for (const s of ['Apps abertas agora', '(≈)', 'sem ID nem IP: uma app = um sinal por meia hora', 'Pico de hoje', 'Dos downloads às apps abertas, dia a dia', 'Downloads<span>GitHub, o .exe</span>', 'a partir da 1.2.0'])
    assert.ok(home.includes(s), s);
  for (const f of ['v5/home.js', 'v5/model.js', 'v5/home.css', 'v5/index.html'])
    assert.equal(ASSETS[f].body, readFileSync(new URL(`../dashboard/${f}`, import.meta.url), 'utf8').replaceAll('\r\n', '\n'), `packed: ${f} (node tools/dashboard-assets.mjs)`);
  // buildHome passes it through from the brief
  assert.equal(typeof buildHome, 'function');
});
