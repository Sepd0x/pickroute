// Budgets that must hold under a flood but never stop what a real install needs: Delete my stats with weeks of real reports,
// the crash route's reads and writes, the open-app signal, the live signal and the per-network limit. No network.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker, { FORGET_ROWS, ALL_ROWS, DAILY_ROWS, SITE_ROWS, SITE_ORIGIN, netKey, LIVE_NEW_ROWS } from '../src/index.js';
import { crashReport, CRASH_REQUESTS, CRASH_SEEN_ROWS, CRASH_CAP, CRASH_WRITES } from '../src/crash.js';
import { LATEST_CAP, OPEN_CAP, FIRST_CAP } from '../src/latest.js';
import { IDEAS_ROWS, IDEAS_FORGET_ROWS, IDEAS_PER_ID, VOTES_PER_IDEA_DAY, forgetIdeasMemo } from '../src/ideas.js';
import { loadMiniflare } from '../tools/rows-read.mjs';
import { SALT } from './live-key.mjs';
import { drainForget, DRAIN_WRITES, CLEANUP_WRITES } from '../src/forget.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const today = () => new Date().toISOString().slice(0, 10);
const dayAgo = (n) => new Date(Date.now() - n * 864e5).toISOString().slice(0, 10);
const appReport = JSON.parse(readFileSync(new URL('./app-report.json', import.meta.url), 'utf8'));
const req = (path, body, { ip = '203.0.113.50', headers = {}, method = 'POST' } = {}) => {
  const r = new Request('https://stats.example.workers.dev' + path, { method, headers: { 'content-type': 'application/json', 'cf-connecting-ip': ip, ...headers },
    body: method === 'GET' ? undefined : typeof body === 'string' ? body : JSON.stringify(body) });
  Object.defineProperty(r, 'cf', { value: { country: 'PT', asn: 3243 } });
  return r;
};
const budgetOf = (DB, k) => DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(k)?.rows ?? 0;
const count = (DB, t, id) => DB.raw.prepare(`SELECT COUNT(*) n FROM ${t} WHERE id = ?`).get(id).n;

/** n reports of the app's real shape (test/app-report.json) under id on day d, as /v1 writes them: new rows each report. */
function seed(DB, id, d, n) {
  const names = [...Object.keys(appReport.counts), ...Array.from({ length: 11 }, (_, k) => 'x' + k)];
  for (let i = 0; i < n; i++) {
    DB.raw.prepare("INSERT INTO pings (day, ts, id, app, minutes, dev) VALUES (?, ?, ?, '1.1.2', 30, 0)").run(d, Date.parse(d) + i * 1800_000, id);
    for (const name of names) DB.raw.prepare('INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, ?, 1, 0)').run(d, id, name);
    for (const name of Object.keys(appReport.clicks)) DB.raw.prepare('INSERT INTO clicks (day, id, name, n, dev) VALUES (?, ?, ?, 1, 0)').run(d, id, name);
    for (const e of appReport.errors) DB.raw.prepare("INSERT INTO errors (day, id, app, type, at, n, dev) VALUES (?, ?, '1.1.2', ?, ?, 1, 0)").run(d, id, e.type, e.at);
  }
}
const forget = (E, id) => worker.fetch(req('/v1/forget', { v: 1, id, app: '1.1.2' }), E);

test('forget: an install with 30 days of the app\'s real reports is deleted, all of it, a slice a day inside the cleanup\'s writes', async () => {
  const DB = fakeD1();
  const id = ID(7);
  for (let d = 1; d <= 30; d++) seed(DB, id, dayAgo(d), 4);   // 2 hours a day, a report every 30 minutes
  DB.raw.prepare("INSERT INTO iday (day, id, j) VALUES (?, ?, '{}')").run(dayAgo(2), id);
  const r = await forget({ DB }, id);
  assert.equal(r.status, 204);
  // the request costs one row in the queue and the budget row, whatever the install holds
  assert.equal(budgetOf(DB, `${today()}:forget`), 1 + 2);
  assert.equal(count(DB, 'forget_queue', id), 1);
  // the cron: as many runs a day as it takes, never more than DRAIN_WRITES a UTC day, until nothing is left
  let days = 0;
  for (; count(DB, 'forget_queue', id) && days < 30; days++) {
    const now = Date.now() + days * 864e5;
    for (let run = 0; run < 6; run++) await drainForget(DB, now);
    const used = budgetOf(DB, `${new Date(now).toISOString().slice(0, 10)}:drain`);
    assert.ok(used > 0 && used <= DRAIN_WRITES, `day ${days}: ${used}`);
  }
  assert.ok(days >= 2 && days <= 8, `${days} days`);
  for (const t of ['pings', 'counts', 'clicks', 'errors', 'iday', 'forget_queue']) assert.equal(count(DB, t, id), 0, t);
});

test('forget: a new install on its first day with a few hours of reports is deleted too', async () => {
  const DB = fakeD1();
  seed(DB, ID(8), today(), 8);
  assert.equal((await forget({ DB }, ID(8))).status, 204);
  await drainForget(DB);
  assert.equal(count(DB, 'pings', ID(8)), 0);
  assert.equal(count(DB, 'counts', ID(8)), 0);
});

test('forget: three IDs with fat reports from yesterday don\'t stop a real install\'s Delete my stats', async () => {
  const DB = fakeD1();
  const E = { DB };
  const fat = (id, counters, buttons, errors) => ({ v: 1, id, app: '1.1.2', minutes: 1, clicks: Object.fromEntries(Array.from({ length: buttons }, (_, k) => ['B' + k, 1])),
    counts: Object.fromEntries(Array.from({ length: counters }, (_, k) => ['c' + k, 1])), errors: Array.from({ length: errors }, (_, k) => ({ type: 'T' + k, at: 'A.b', n: 1 })) });
  for (const i of [1, 2, 3]) assert.equal((await worker.fetch(req('/v1', fat(ID(i), 100, 150, 30)), E)).status, 204);
  for (const t of ['pings', 'counts', 'clicks', 'errors']) DB.raw.prepare(`UPDATE ${t} SET day = ?`).run(dayAgo(1));
  DB.raw.prepare('DELETE FROM budget').run();
  seed(DB, ID(77), dayAgo(2), 2);
  for (const i of [1, 2, 3]) assert.equal((await forget(E, ID(i))).status, 204);
  // since 1.2.1 IDs from yesterday spend the new IDs' share too (its budget row and the one of all deletes)
  assert.equal(budgetOf(DB, `${today()}:forget`), 3 * (1 + 2 * 2));
  assert.equal(budgetOf(DB, `${today()}:forget-new`), 3 * (1 + 2 * 2));
  assert.equal((await forget(E, ID(77))).status, 204);
  // the real install was here longer, so its rows go first: a run with just the writes it needs deletes it whole, the fat IDs untouched behind it
  const need = 4 * count(DB, 'counts', ID(77)) + 2 * count(DB, 'clicks', ID(77)) + 2 * count(DB, 'errors', ID(77)) + 3 * count(DB, 'pings', ID(77)) + 3 + 1;   // and room to look for one written day
  const fatRows = count(DB, 'counts', ID(1));
  await drainForget(DB, Date.now(), { maxWrites: need });
  for (const t of ['pings', 'counts', 'clicks', 'errors', 'forget_queue']) assert.equal(count(DB, t, ID(77)), 0, t);
  assert.equal(count(DB, 'counts', ID(1)), fatRows);
  // closing it takes FORGET_ROWS / 3 IDs seeded two days before (the day before they spend FORGET_NEW_ROWS), each a report and a delete, not 3
  assert.ok(FORGET_ROWS / (1 + 2) >= 600);
});

// ------------------------------------------------------------ /v1/crash: reads and writes inside a budget
const crashBody = (over = {}) => ({ v: 1, app: '1.1.2', kind: 'dotnet', summary: 'Fatal_X@A.b', text: 'Pickroute crash report\n', ...over });
/** A fake D1 that counts the statements it is asked to run (prepare calls), to show a request that doesn't touch it. */
function counted() {
  const DB = fakeD1();
  let n = 0;
  return { DB: { ...DB, raw: DB.raw, prepare: (sql) => { n++; return DB.prepare(sql); }, batch: (l) => DB.batch(l) }, calls: () => n };
}

test('crash: 1,000 requests past the cap write at most CRASH_REQUESTS counts, and past it nothing touches the database', async () => {
  const { DB, calls } = counted();
  const now = Date.UTC(2026, 11, 5, 12);
  let ok = 0, refused = 0;
  for (let i = 0; i < CRASH_REQUESTS + 1000; i++) {
    // each a different report (the same one again is counted once, crash_once)
    const r = await crashReport(req('/v1/crash', crashBody({ text: `Pickroute crash report ${i}\n` })), { DB }, { now });
    if (r.status === 204) ok++; else if (r.status === 429) refused++;
  }
  const seen = DB.raw.prepare('SELECT n FROM crash_seen').get().n;
  assert.equal(seen, CRASH_REQUESTS, 'crash_seen counted only the requests under the cap');
  assert.equal(budgetOf(DB, '2026-12-05:crash'), CRASH_REQUESTS);
  assert.equal(ok, CRASH_CAP);
  assert.equal(refused, CRASH_REQUESTS + 1000 - CRASH_CAP);
  const before = calls();
  for (let i = 0; i < 100; i++) assert.equal((await crashReport(req('/v1/crash', crashBody({ summary: 'New_' + i + '@A.b' })), { DB }, { now })).status, 429);
  assert.equal(calls(), before, 'past the cap the isolate answers without the database');
  // the next UTC day opens again
  assert.equal((await crashReport(req('/v1/crash', crashBody()), { DB }, { now: now + 864e5 })).status, 204);
});

test('crash: the day\'s different summaries stop at CRASH_SEEN_ROWS from a stored count, not a COUNT(*) of the day', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2026, 11, 5, 12);
  for (let i = 0; i < CRASH_SEEN_ROWS + 20; i++) await crashReport(req('/v1/crash', crashBody({ summary: `S${i}@A.b` })), { DB }, { now });
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM crash_seen WHERE summary <> '*'").get().n, CRASH_SEEN_ROWS);
  // 1.2.0: the 20 with no room are counted in one more row, under their version and kind with the place '*'
  assert.deepEqual({ ...DB.raw.prepare("SELECT app, kind, n FROM crash_seen WHERE summary = '*'").get() }, { app: '1.1.2', kind: 'dotnet', n: 20 });
  assert.equal(budgetOf(DB, '2026-12-05:crashseen'), CRASH_SEEN_ROWS + 1);
  const src = readFileSync(new URL('../src/crash.js', import.meta.url), 'utf8');
  assert.ok(!/COUNT\(\*\) FROM crash_seen/.test(src), 'no request counts the day\'s crash_seen');
});

test('crash: a request with the day\'s summaries full reads under 10 rows on a real local D1 (Miniflare), and one past the cap reads and writes none', async (t) => {
  const Miniflare = (await loadMiniflare())?.Miniflare;
  if (!Miniflare) return t.skip('no wrangler with Miniflare on this PC (npm i -g wrangler@4.101.0)');
  const mf = new Miniflare({ modules: true, script: 'export default { fetch() { return new Response("") } }', d1Databases: ['DB'] });
  try {
    const db = await mf.getD1Database('DB');
    for (const s of readFileSync(new URL('../schema.sql', import.meta.url), 'utf8').replace(/^--.*$/gm, '').split(/;\r?\n/).map((x) => x.trim()).filter(Boolean)) await db.prepare(s).run();
    const m = { read: 0, written: 0 };
    const add = (meta) => { m.read += meta?.rows_read || 0; m.written += meta?.rows_written || 0; };
    const wrap = (st) => ({ __st: st, bind: (...a) => wrap(st.bind(...a)), first: async () => { const r = await st.all(); add(r.meta); return r.results[0] ?? null; },
      all: async () => { const r = await st.all(); add(r.meta); return r; }, run: async () => { const r = await st.run(); add(r.meta); return r; } });
    const DB = { prepare: (sql) => wrap(db.prepare(sql)), batch: async (l) => { const rs = await db.batch(l.map((s) => s.__st)); rs.forEach((r) => add(r.meta)); return rs; } };
    const now = Date.UTC(2026, 11, 6, 12);
    for (let i = 0; i < CRASH_SEEN_ROWS; i++) await crashReport(req('/v1/crash', crashBody({ summary: `S${i}@A.b` })), { DB }, { now });
    m.read = 0; m.written = 0;
    await crashReport(req('/v1/crash', crashBody({ summary: 'Fresh@A.b' })), { DB }, { now });
    assert.ok(m.read < 10, `read ${m.read} rows`);
    await db.prepare('UPDATE budget SET rows = ? WHERE day = ?').bind(CRASH_REQUESTS, '2026-12-06:crash').run();
    await crashReport(req('/v1/crash', crashBody()), { DB }, { now });   // refused by the trigger: this isolate learns the day is closed
    m.read = 0; m.written = 0;
    for (let i = 0; i < 50; i++) assert.equal((await crashReport(req('/v1/crash', crashBody()), { DB }, { now })).status, 429);
    assert.deepEqual([m.read, m.written], [0, 0]);
  } finally { await mf.dispose(); }
});

// ------------------------------------------------------------ the sum of the day budgets (all.js)
/** A local D1 from Miniflare with schema.sql, counting rows_read and rows_written: { DB, m, raw, dispose }, or null without wrangler. */
async function metered() {
  const Miniflare = (await loadMiniflare())?.Miniflare;
  if (!Miniflare) return null;
  const mf = new Miniflare({ modules: true, script: 'export default { fetch() { return new Response("") } }', d1Databases: ['DB'] });
  const db = await mf.getD1Database('DB');
  for (const s of readFileSync(new URL('../schema.sql', import.meta.url), 'utf8').replace(/^--.*$/gm, '').split(/;\r?\n/).map((x) => x.trim()).filter(Boolean)) await db.prepare(s).run();
  const m = { read: 0, written: 0, reset() { this.read = 0; this.written = 0; } };
  const add = (meta) => { m.read += meta?.rows_read || 0; m.written += meta?.rows_written || 0; };
  const wrap = (st) => ({ __st: st, bind: (...a) => wrap(st.bind(...a)), first: async () => { const r = await st.all(); add(r.meta); return r.results[0] ?? null; },
    all: async () => { const r = await st.all(); add(r.meta); return r; }, run: async () => { const r = await st.run(); add(r.meta); return r; } });
  return { m, raw: db, dispose: () => mf.dispose(),
    DB: { prepare: (sql) => wrap(db.prepare(sql)), batch: async (l) => { const rs = await db.batch(l.map((s) => s.__st)); rs.forEach((r) => add(r.meta)); return rs; } } };
}

test('budget: every day cap at its real writes, the crons and the routes outside the sum stay under 95,000 of D1\'s free 100,000', () => {
  const site = (SITE_ROWS / 4) * 3;            // a visit costs 4 and writes at most 3
  const checks = 2 * LATEST_CAP, opens = OPEN_CAP * 48 * 2, firsts = FIRST_CAP * 2;
  // the 90-day cleanup and Delete my stats' queue (src/forget.js) stop at 15,000 writes a day together; live_hourly, gh_daily, memo, iday
  assert.ok(CLEANUP_WRITES === 15_000 && DRAIN_WRITES <= CLEANUP_WRITES);
  const crons = CLEANUP_WRITES + 5_000;
  const total = ALL_ROWS + site + checks + opens + firsts + FORGET_ROWS + IDEAS_FORGET_ROWS + crons;
  assert.ok(total <= 95_000, `${total}`);
  // the routes inside the sum: each cap fits in it, so one route alone never closes the others
  assert.ok(DAILY_ROWS <= ALL_ROWS && IDEAS_ROWS <= ALL_ROWS && CRASH_REQUESTS * CRASH_WRITES <= ALL_ROWS);
  const dash = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.match(dash, /export async function prune\(db, now, \{ slice = 5000, maxWrites = 15000 \} = \{\}\)/, 'the cleanup\'s cap is the one added above');
});

test('budget: with the sum of the day full, reports, ideas and crash reports wait, while Delete my stats and the site still work', async () => {
  const DB = fakeD1();
  const E = { DB, LIVE_SALT: SALT };   // the live signal is kept only with the secret (src/livekey.js)
  seed(DB, ID(5), dayAgo(1), 1);
  DB.raw.prepare('INSERT INTO budget (day, rows) VALUES (?, ?)').run(`${today()}:all`, ALL_ROWS - 5);
  assert.equal((await worker.fetch(req('/v1', { v: 1, id: ID(6), app: '1.2.0', minutes: 5, counts: { ip_changed: 1 } }), E)).status, 429);
  assert.equal((await worker.fetch(req('/v1/live', { v: 1, id: ID(6), app: '1.2.0' }), E)).status, 429);
  assert.equal((await worker.fetch(req('/v1/ideas', { v: 1, id: ID(6), app: '1.2.0', t: 'Copy the IP with one click' }), E)).status, 429);
  assert.equal((await worker.fetch(req('/v1/crash', crashBody()), E)).status, 429);
  assert.equal((await forget(E, ID(5))).status, 204);
  const site = new Request('https://stats.example.workers.dev/v1/site', { method: 'POST', headers: { origin: SITE_ORIGIN, 'content-type': 'text/plain', 'cf-connecting-ip': '203.0.113.50' }, body: JSON.stringify({ v: 1, p: '/', e: 'view' }) });
  Object.defineProperty(site, 'cf', { value: { country: 'PT', asn: 3243 } });
  assert.equal((await worker.fetch(site, E)).status, 204);
  assert.ok(budgetOf(DB, `${today()}:all`) <= ALL_ROWS);
  assert.throws(() => DB.raw.prepare('UPDATE budget SET rows = ? WHERE day = ?').run(ALL_ROWS + 1, `${today()}:all`), /over budget/, 'held inside the database');
});

test('report: the cost a report adds to the budgets is never under what D1 really writes (Miniflare rows_written)', async (t) => {
  const M = await metered();
  if (!M) return t.skip('no wrangler with Miniflare on this PC (npm i -g wrangler@4.101.0)');
  try {
    const fat = { v: 1, id: ID(3), app: '1.2.0', minutes: 30, idk: 'install', clicks: Object.fromEntries(Array.from({ length: 100 }, (_, k) => ['B' + k, 1])),
      counts: Object.fromEntries(Array.from({ length: 80 }, (_, k) => ['c' + k, 1])), errors: Array.from({ length: 20 }, (_, k) => ({ type: 'T' + k, at: 'A.b', n: 1 })) };
    for (const [name, body] of [['the app\'s real report', { ...appReport, id: ID(2) }], ['a fat one', fat]]) {
      const before = (await M.raw.prepare('SELECT COALESCE(SUM(rows), 0) AS s FROM budget WHERE day = ?').bind(today()).first()).s;
      M.m.reset();
      assert.equal((await worker.fetch(req('/v1', body), { DB: M.DB })).status, 204, name);
      const declared = (await M.raw.prepare('SELECT rows FROM budget WHERE day = ?').bind(today()).first()).rows - before;
      assert.ok(declared >= M.m.written, `${name}: declared ${declared}, written ${M.m.written}`);
    }
  } finally { await M.dispose(); }
});

// ------------------------------------------------------------ the network limit (RL_NET)
const countingLimiter = (max) => { const seen = new Map(); return { seen, async limit({ key }) { const n = (seen.get(key) || 0) + 1; seen.set(key, n); return { success: n <= max }; } }; };

test('per-IP limit: 300 requests from 300 /64 of one /48 in a minute are stopped by the network limit', async () => {
  assert.equal(netKey('2001:db8:aa:1::5'), '2001:db8:aa::/48');
  assert.equal(netKey('2001:db8:aa:ff01:1:2:3:4'), '2001:db8:aa::/48');
  assert.equal(netKey('203.0.113.77'), '203.0.113.0/24');
  assert.equal(netKey('::ffff:198.51.100.9'), '198.51.100.0/24');
  const DB = fakeD1();
  const env = { DB, RL_APP: countingLimiter(20), RL_NET: countingLimiter(120) };
  let ok = 0;
  for (let i = 0; i < 300; i++) {
    const ip = `2001:db8:aa:${i.toString(16)}::1`;   // a new /64 each time
    const r = await worker.fetch(req('/v1/live', { v: 1, id: ID(1000 + i), app: '1.2.0' }, { ip }), env);
    if (r.status === 204) ok++;
  }
  assert.equal(ok, 120);
  assert.equal(env.RL_APP.seen.size, 300, 'each /64 still has its own key');
  // another network is not touched, and an IPv4 /24 is one network too
  assert.equal((await worker.fetch(req('/v1/live', { v: 1, id: ID(5000), app: '1.2.0' }, { ip: '2001:db8:bb::1' }), env)).status, 204);
  const v4 = { DB, RL_APP: countingLimiter(20), RL_NET: countingLimiter(120) };
  let ok4 = 0;
  for (let i = 0; i < 200; i++) if ((await worker.fetch(req('/v1/live', { v: 1, id: ID(6000 + i), app: '1.2.0' }, { ip: `198.51.100.${i % 250}` }), v4)).status === 204) ok4++;
  assert.equal(ok4, 120);
});

test('per-IP limit: every route that writes asks the network limit too; the update check and the open-app signal don\'t', async () => {
  const src = readFileSync(new URL('../src/index.js', import.meta.url), 'utf8');
  for (const route of ['/v1/site', 'IDEAS_PATHS', '/v1/crash', "'/v1', '/v1/live', '/v1/env', '/v1/phone'", "url.pathname === '/v1/forget' && !await appAllowed("]) assert.ok(src.includes(route), route);
  assert.equal((src.match(/await ipAllowed\(request, env\.RL_APP\)/g) || []).length, 0, 'RL_APP only through appAllowed');
  assert.match(src, /appAllowed\(request, env, env\.RL_SITE\)/);
  const wr = readFileSync(new URL('../wrangler.jsonc', import.meta.url), 'utf8');
  assert.match(wr, /"name": "RL_NET", "namespace_id": "1111", "simple": \{ "limit": 120, "period": 60 \}/);
  const ids = [...wr.matchAll(/"namespace_id": "(\d+)"/g)].map((m) => m[1]);
  assert.equal(new Set(ids).size, ids.length, 'each limiter its own namespace');
});

// ------------------------------------------------------------ the live signal
test('live: 1,400 live signals from new IDs don\'t stop the live signal of an install seen before today', async () => {
  const DB = fakeD1();
  const E = { DB, LIVE_SALT: SALT };   // the live signal is kept only with the secret (src/livekey.js)
  seed(DB, ID(42), dayAgo(1), 1);
  let refused = 0;
  for (let i = 0; i < 1400; i++) if ((await worker.fetch(req('/v1/live', { v: 1, id: ID(10_000 + i), app: '1.2.0' }), E)).status === 429) refused++;
  assert.ok(refused > 0, 'the flood stops at its share');
  assert.ok(budgetOf(DB, `${today()}:live-new`) <= LIVE_NEW_ROWS);
  assert.equal(budgetOf(DB, `${today()}:live`), 0, 'nothing taken from the installs already here');
  assert.equal((await worker.fetch(req('/v1/live', { v: 1, id: ID(42), app: '1.2.0' }), E)).status, 204);
  assert.ok(budgetOf(DB, `${today()}:live`) > 0);
  assert.throws(() => DB.raw.prepare('UPDATE budget SET rows = ? WHERE day = ?').run(LIVE_NEW_ROWS + 1, `${today()}:live-new`), /over budget/);
  // a new install today keeps sending: its app open all day fits in the share several times
  assert.ok(LIVE_NEW_ROWS >= 288 * (3 + 2 * 4));
});

// ------------------------------------------------------------ caps read before writing, at the same moment
/** A fake D1 that waits a few ms per call, as a real one does over the network (the plain fake answers at once and hides races). */
function slowD1(ms = 3) {
  const d = fakeD1();
  const later = () => new Promise((r) => setTimeout(r, ms));
  const wrap = (s) => ({ ...s, bind: (...a) => wrap(s.bind(...a)), first: async () => { await later(); return s.first(); }, all: async () => { await later(); return s.all(); }, run: async () => { await later(); return s.run(); } });
  return { raw: d.raw, prepare: (sql) => wrap(d.prepare(sql)), batch: async (l) => { await later(); return d.batch(l); } };
}

test('ideas: 100 votes from 100 IDs at the same moment stop at VOTES_PER_IDEA_DAY', async () => {
  const DB = slowD1();
  const E = { DB };
  forgetIdeasMemo();
  const first = await worker.fetch(req('/v1/ideas', { v: 1, id: ID(1), app: '1.2.0', t: 'Copy the IP with one click' }), E);
  const { n } = await first.json();
  DB.raw.prepare('UPDATE ideas SET hidden = 0').run();
  await Promise.all(Array.from({ length: 100 }, (_, i) => worker.fetch(req('/v1/ideas/vote', { v: 1, id: ID(100 + i), app: '1.2.0', n, on: true }, { ip: `198.51.100.${i}` }), E)));
  const today0 = Date.parse(today());
  assert.ok(DB.raw.prepare('SELECT COUNT(*) c FROM idea_votes WHERE n = ? AND ts >= ?').get(n, today0).c <= VOTES_PER_IDEA_DAY);
});

test('ideas: 10 ideas from one ID at the same moment stop at IDEAS_PER_ID', async () => {
  const DB = slowD1();
  forgetIdeasMemo();
  const texts = ['Sound when the IP changes', 'Dark mode for the log', 'Export servers to a file', 'Ping graph per region', 'Pin a favourite server',
    'Hotkey to open the app', 'Show the carrier name', 'Timer since the IP change', 'Copy the ping in one click', 'Mute the tray notices'];
  const r = await Promise.all(texts.map((t) => worker.fetch(req('/v1/ideas', { v: 1, id: ID(9), app: '1.2.0', t }), { DB })));
  assert.ok(DB.raw.prepare('SELECT COUNT(*) c FROM ideas').get().c <= IDEAS_PER_ID, r.map((x) => x.status).join(','));
  assert.ok(r.every((x) => [201, 429].includes(x.status)));
});
