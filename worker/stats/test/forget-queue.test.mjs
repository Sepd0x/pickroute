// Delete my stats as a queue (src/forget.js): the request writes the ID down with a few reads on indexes, and the dashboard
// Worker's cron deletes the rows inside a number of writes a day. Before, the request counted and deleted every row of the ID
// itself, reading the whole day of every install, outside the day budgets.
import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';
import { fakeD1 } from './d1.mjs';
import worker, { FORGET_ROWS, FORGET_NEW_ROWS } from '../src/index.js';
import dashboard, { prune } from '../src/dashboard.js';
import { drainForget, cleanupUsed, DRAIN_WRITES, CLEANUP_WRITES, DRAIN_COST, DRAIN_IDS } from '../src/forget.js';
import { loadMiniflare } from '../tools/rows-read.mjs';

// the crons ask GitHub for the releases: never from a test
const realFetch = globalThis.fetch;
beforeEach(() => { globalThis.fetch = async () => { throw new Error('no network in tests'); }; });
process.on('exit', () => { globalThis.fetch = realFetch; });

const ID = (n) => n.toString(16).padStart(32, '0');
const ymd = (t) => new Date(t).toISOString().slice(0, 10);
const today = () => ymd(Date.now());
const dayAgo = (n) => ymd(Date.now() - n * 864e5);
const forget = (E, id, ip = '203.0.113.50') => worker.fetch(new Request('https://stats.example.workers.dev/v1/forget', { method: 'POST',
  headers: { 'content-type': 'application/json', 'cf-connecting-ip': ip }, body: JSON.stringify({ v: 1, id, app: '1.2.0' }) }), E);
const count = (DB, t, id) => DB.raw.prepare(`SELECT COUNT(*) n FROM ${t} WHERE id = ?`).get(id).n;
const budgetOf = (DB, k) => DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(k)?.rows ?? 0;

/** <reports> reports under id on day d, each with <rows> counters, <rows> clicks and 2 errors. */
function seed(DB, id, d, reports, rows) {
  for (let i = 0; i < reports; i++) {
    DB.raw.prepare("INSERT INTO pings (day, ts, id, app, minutes, dev) VALUES (?, ?, ?, '1.2.0', 30, 0)").run(d, Date.parse(d) + i * 1800_000, id);
    for (let k = 0; k < rows; k++) {
      DB.raw.prepare('INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, ?, 1, 0)').run(d, id, 'c' + k);
      DB.raw.prepare('INSERT INTO clicks (day, id, name, n, dev) VALUES (?, ?, ?, 1, 0)').run(d, id, 'B' + k);
    }
    for (let k = 0; k < 2; k++) DB.raw.prepare("INSERT INTO errors (day, id, app, type, at, n, dev) VALUES (?, ?, '1.2.0', ?, 'A.b', 1, 0)").run(d, id, 'T' + k);
  }
}
/** The same database, counting every statement that reaches it. */
function counted(DB) {
  const seen = [];
  return { seen, DB: { ...DB, prepare: (sql) => { seen.push(sql); return DB.prepare(sql); } } };
}

test('forget: a request costs the same few statements whatever the ID holds, and never counts or deletes its rows', async () => {
  const DB = fakeD1();
  // two days ago: an ID with nothing before yesterday spends the new IDs' share (one budget row more)
  seed(DB, ID(1), dayAgo(2), 1, 2);
  for (let d = 1; d <= 20; d++) seed(DB, ID(2), dayAgo(d), 4, 40);   // 20 days of reports: thousands of rows
  const small = counted(DB), fat = counted(DB);
  assert.equal((await forget({ DB: small.DB }, ID(1))).status, 204);
  assert.equal((await forget({ DB: fat.DB }, ID(2))).status, 204);
  const work = (l) => l.filter((s) => !/^CREATE /.test(s));
  assert.equal(work(fat.seen).length, work(small.seen).length, 'the same statements for a small ID and a fat one');
  assert.ok(work(fat.seen).length <= 8, `${work(fat.seen).length} statements`);
  for (const s of fat.seen) assert.ok(!/COUNT\(|DELETE FROM (pings|clicks|counts|errors|iday)\b/i.test(s), s);
  assert.equal(count(DB, 'counts', ID(2)), 20 * 4 * 40, 'the rows wait for the cron');
  assert.equal(count(DB, 'forget_queue', ID(2)), 1);
  assert.equal(budgetOf(DB, `${today()}:forget`), 2 * (1 + 2));
});

test('forget: a refused request has read nothing more and written nothing', async () => {
  const DB = fakeD1();
  for (let d = 1; d <= 20; d++) seed(DB, ID(2), dayAgo(d), 4, 40);
  await forget({ DB }, ID(99));   // makes the budget's table and triggers
  DB.raw.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = excluded.rows').run(`${today()}:forget`, FORGET_ROWS);
  const c = counted(DB);
  for (let i = 0; i < 5; i++) assert.equal((await forget({ DB: c.DB }, ID(2))).status, 429);
  const work = c.seen.filter((s) => !/^CREATE /.test(s));
  assert.ok(work.length <= 5 * 4, `${work.length} statements in 5 refused requests`);
  for (const s of c.seen) assert.ok(!/COUNT\(|\b(clicks|counts|errors)\b/i.test(s), s);
  assert.equal(count(DB, 'forget_queue', ID(2)), 0);
  assert.equal(budgetOf(DB, `${today()}:forget`), FORGET_ROWS);
});

test('forget: the reads of a request stay on indexes (no scan of a table)', () => {
  const DB = fakeD1();
  for (const [sql, args] of [['SELECT day FROM pings WHERE id = ? ORDER BY ts LIMIT 1', [ID(1)]], ['SELECT MIN(day) AS d FROM iday WHERE id = ?', [ID(1)]], ['SELECT 1 AS y FROM forget_queue WHERE id = ?', [ID(1)]]]) {
    const plan = DB.raw.prepare('EXPLAIN QUERY PLAN ' + sql).all(...args).map((r) => r.detail).join(' | ');
    assert.ok(!/\bSCAN\b/.test(plan), `${sql}: ${plan}`);
  }
});

test('forget: an ID with nothing kept, or already waiting, is answered with nothing written', async () => {
  const DB = fakeD1();
  assert.equal((await forget({ DB }, ID(7))).status, 204);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM forget_queue').get().n, 0);
  seed(DB, ID(8), dayAgo(2), 1, 3);
  assert.equal((await forget({ DB }, ID(8))).status, 204);
  const paid = budgetOf(DB, `${today()}:forget`);
  for (let i = 0; i < 3; i++) assert.equal((await forget({ DB }, ID(8))).status, 204);
  assert.equal(budgetOf(DB, `${today()}:forget`), paid);
  assert.deepEqual({ ...DB.raw.prepare('SELECT first, at FROM forget_queue WHERE id = ?').get(ID(8)) }, { first: dayAgo(2), at: today() });
});

test('forget: made-up IDs of today spend the share of new IDs and never close Delete my stats for an install that was here before', async () => {
  const DB = fakeD1();
  seed(DB, ID(500), dayAgo(3), 1, 3);
  let refused = 0;
  for (let i = 1; i <= 150; i++) {
    seed(DB, ID(i), today(), 1, 1);
    if ((await forget({ DB }, ID(i))).status === 429) refused++;
  }
  assert.ok(refused > 0 && budgetOf(DB, `${today()}:forget-new`) <= FORGET_NEW_ROWS);
  assert.equal((await forget({ DB }, ID(500))).status, 204);
  assert.equal(count(DB, 'forget_queue', ID(500)), 1);
});

test('queue: installs that were here longer go first, and one run deletes everything of a small ID and takes it off the queue', async () => {
  const DB = fakeD1();
  for (let i = 1; i <= 3; i++) { seed(DB, ID(i), today(), 2, 30); await forget({ DB }, ID(i)); }
  seed(DB, ID(50), dayAgo(9), 1, 4);
  DB.raw.prepare("INSERT INTO iday (day, id, j) VALUES (?, ?, '{}')").run(dayAgo(9), ID(50));
  seed(DB, ID(60), dayAgo(9), 1, 4);   // another install of the same day, never asked: nothing of it may go
  await forget({ DB }, ID(50));
  const out = await drainForget(DB, Date.now(), { maxWrites: 60 });
  for (const t of ['pings', 'counts', 'clicks', 'errors', 'iday', 'forget_queue']) assert.equal(count(DB, t, ID(50)), 0, t);
  assert.equal(count(DB, 'counts', ID(60)), 4);
  assert.equal(count(DB, 'pings', ID(60)), 1);
  assert.ok(out.writes <= 60 && out.writes === budgetOf(DB, `${today()}:drain`), JSON.stringify(out));
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM forget_queue').get().n, 3, 'the IDs of today still wait');
});

test('queue: a run cut short keeps the reports until the rows found through them are gone, and the next runs finish', async () => {
  const DB = fakeD1();
  seed(DB, ID(1), dayAgo(2), 3, 20);
  await forget({ DB }, ID(1));
  const first = await drainForget(DB, Date.now(), { maxWrites: 50 });
  assert.ok(first.writes > 0 && first.writes <= 50 && first.done === 0);
  assert.equal(count(DB, 'pings', ID(1)), 3, 'the reports that find the days are still there');
  assert.equal(count(DB, 'forget_queue', ID(1)), 1);
  for (let i = 0; i < 40 && count(DB, 'forget_queue', ID(1)); i++) await drainForget(DB, Date.now() + (i + 1) * 864e5, { maxWrites: 50 });
  for (const t of ['pings', 'counts', 'clicks', 'errors', 'forget_queue']) assert.equal(count(DB, t, ID(1)), 0, t);
});

test('queue: never more than DRAIN_WRITES a UTC day, and with the 90-day cleanup never more than CLEANUP_WRITES', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2027, 5, 10, 0, 20);
  const d = (n) => ymd(now - n * 864e5);
  // a queue far over a day's writes, and rows older than the 90 days for the cleanup
  for (let i = 1; i <= 6; i++) { for (let k = 1; k <= 4; k++) seed(DB, ID(i), d(k), 2, 100); DB.raw.prepare('INSERT INTO forget_queue (id, first, at) VALUES (?, ?, ?)').run(ID(i), d(4), d(0)); }
  for (let i = 100; i < 104; i++) seed(DB, ID(i), d(120), 2, 100);
  let writes = 0;
  for (let run = 0; run < 12; run++) writes += (await drainForget(DB, now + run * 600_000)).writes;
  assert.ok(writes > 0 && writes <= DRAIN_WRITES, `${writes}`);
  assert.equal(budgetOf(DB, `${d(0)}:drain`), writes);
  // the daily cron at 03:07: the cleanup takes what is left of the day's cleanup writes and says what it used
  await dashboard.scheduled({ cron: '7 3 * * *', scheduledTime: now + 3 * 3600_000 }, { DB });
  const used = await cleanupUsed(DB, d(0));
  assert.equal(used.drain, writes);
  assert.ok(used.prune > 0 && used.drain + used.prune <= CLEANUP_WRITES, JSON.stringify(used));
  // and nothing more for the queue that day once the two are at the cap
  DB.raw.prepare('UPDATE budget SET rows = ? WHERE day = ?').run(CLEANUP_WRITES - used.drain, `${d(0)}:prune`);
  assert.equal((await drainForget(DB, now + 5 * 3600_000)).writes, 0);
  // the next UTC day it goes on
  assert.ok((await drainForget(DB, now + 864e5)).writes > 0);
});

test('queue: the 10-minute cron runs it, an empty queue costs one read, and a failure there never stops the run', async () => {
  const DB = fakeD1();
  const c = counted(DB);
  assert.deepEqual(await drainForget(c.DB), { ids: 0, writes: 0, done: 0 });
  assert.equal(c.seen.length, 1);
  seed(DB, ID(1), dayAgo(1), 1, 3);
  await forget({ DB }, ID(1));
  await dashboard.scheduled({ cron: '*/10 * * * *', scheduledTime: Date.now() }, { DB });
  assert.equal(count(DB, 'pings', ID(1)), 0);
  assert.equal(count(DB, 'forget_queue', ID(1)), 0);
  const src = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.match(src, /await drainForget\(env\.DB, now\)\.catch\(\(\) => null\);/);
});

test('queue: at most DRAIN_IDS IDs a run, bound as parameters', async () => {
  const DB = fakeD1();
  for (let i = 1; i <= DRAIN_IDS + 10; i++) { seed(DB, ID(i), dayAgo(1), 1, 1); await forget({ DB }, ID(i)); }
  const out = await drainForget(DB);
  assert.equal(out.ids, DRAIN_IDS);
  assert.equal(out.done, DRAIN_IDS);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM forget_queue').get().n, 10);
});

test('queue: what a run counts as written is never under what D1 really writes (Miniflare rows_written)', async (t) => {
  const Miniflare = (await loadMiniflare())?.Miniflare;
  if (!Miniflare) return t.skip('no wrangler with Miniflare on this PC (npm i -g wrangler@4.101.0)');
  const mf = new Miniflare({ modules: true, script: 'export default { fetch() { return new Response("") } }', d1Databases: ['DB'] });
  try {
    const db = await mf.getD1Database('DB');
    for (const s of readFileSync(new URL('../schema.sql', import.meta.url), 'utf8').replace(/^--.*$/gm, '').split(/;\r?\n/).map((x) => x.trim()).filter(Boolean)) await db.prepare(s).run();
    const d = dayAgo(2);
    const stmts = [db.prepare("INSERT INTO pings (day, ts, id, app, minutes, dev) VALUES (?, ?, ?, '1.2.0', 30, 0)").bind(d, Date.parse(d), ID(1)),
      db.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'id_install', 1, 0)").bind(d, ID(1)),
      db.prepare("INSERT INTO iday (day, id, j) VALUES (?, ?, '{}')").bind(d, ID(1)),
      db.prepare('INSERT INTO forget_queue (id, first, at) VALUES (?, ?, ?)').bind(ID(1), d, today())];
    for (let k = 0; k < 40; k++) {
      stmts.push(db.prepare('INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, ?, 1, 0)').bind(d, ID(1), 'c' + k));
      stmts.push(db.prepare('INSERT INTO clicks (day, id, name, n, dev) VALUES (?, ?, ?, 1, 0)').bind(d, ID(1), 'B' + k));
      stmts.push(db.prepare("INSERT INTO errors (day, id, app, type, at, n, dev) VALUES (?, ?, '1.2.0', ?, 'A.b', 1, 0)").bind(d, ID(1), 'T' + k));
    }
    await db.batch(stmts);
    let written = 0, read = 0;
    const wrap = (st) => ({ bind: (...a) => wrap(st.bind(...a)), first: async () => { const r = await st.all(); read += r.meta?.rows_read || 0; return r.results[0] ?? null; },
      all: async () => { const r = await st.all(); read += r.meta?.rows_read || 0; return r; },
      run: async () => { const r = await st.run(); written += r.meta?.rows_written || 0; read += r.meta?.rows_read || 0; return r; } });
    const out = await drainForget({ prepare: (sql) => wrap(db.prepare(sql)) });
    assert.equal(out.done, 1);
    // the budget row's own write is the cron's (the 5,000 of live_hourly, memo and the like), not the rows deleted
    assert.ok(out.writes >= written - 2, `counted ${out.writes}, written ${written}`);
    assert.ok(out.writes === 40 * (DRAIN_COST.counts + DRAIN_COST.clicks + DRAIN_COST.errors) + DRAIN_COST.counts + DRAIN_COST.pings + DRAIN_COST.iday + 1);
    assert.ok(read < 2000, `${read} rows read to delete 123 rows`);
  } finally { await mf.dispose(); }
});

test('migration 0012: the (day, id) indexes replace the ones on the day alone, the queue\'s table is made, and it runs twice', () => {
  const sql = readFileSync(new URL('../migrations/0012-day-id-indexes.sql', import.meta.url), 'utf8');
  const db = new DatabaseSync(':memory:');
  // a database as it was before: the three tables with their old indexes and rows in them
  db.exec('CREATE TABLE clicks (day TEXT NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0); CREATE INDEX clicks_day ON clicks (day);'
    + 'CREATE TABLE counts (day TEXT NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0); CREATE INDEX counts_day ON counts (day); CREATE INDEX counts_day_name ON counts (day, name);'
    + 'CREATE TABLE errors (day TEXT NOT NULL, id TEXT NOT NULL, app TEXT NOT NULL, type TEXT NOT NULL, at TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0); CREATE INDEX errors_day ON errors (day);');
  db.prepare("INSERT INTO counts (day, id, name, n) VALUES ('2026-12-01', ?, 'ip_changed', 3)").run(ID(1));
  db.exec(sql);
  db.exec(sql);
  const names = db.prepare("SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_%' ORDER BY name").all().map((r) => r.name);
  assert.deepEqual(names, ['clicks_day_id', 'counts_day_id', 'counts_day_name', 'errors_day_id']);
  assert.equal(db.prepare('SELECT n FROM counts').get().n, 3, 'no row touched');
  assert.equal(db.prepare("SELECT COUNT(*) n FROM sqlite_master WHERE name = 'forget_queue'").get().n, 1);
  // schema.sql makes the same indexes and none of the old ones, so a database made from it alone is the same
  const schema = readFileSync(new URL('../schema.sql', import.meta.url), 'utf8');
  for (const t of ['clicks', 'counts', 'errors']) {
    assert.ok(schema.includes(`CREATE INDEX IF NOT EXISTS ${t}_day_id ON ${t} (day, id);`), t);
    assert.ok(!new RegExp(`CREATE INDEX IF NOT EXISTS ${t}_day ON`).test(schema), t);
  }
  // a read by day alone still finds its rows through the new index
  const plan = db.prepare("EXPLAIN QUERY PLAN SELECT COUNT(*) FROM clicks WHERE day >= '2026-12-01'").all().map((r) => r.detail).join(' | ');
  assert.ok(/clicks_day_id/.test(plan) && !/SCAN clicks\b(?! USING)/.test(plan), plan);
});

test('queue: the 90-day cleanup alone still has the whole of the cleanup writes when nothing waits', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2027, 5, 10, 3, 7);
  for (let i = 100; i < 103; i++) seed(DB, ID(i), ymd(now - 120 * 864e5), 1, 10);
  await dashboard.scheduled({ cron: '7 3 * * *', scheduledTime: now }, { DB });
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM pings').get().n, 0);
  const used = await cleanupUsed(DB, ymd(now));
  assert.equal(used.drain, 0);
  assert.equal(used.prune, 3 * (10 * 3 + 10 * 2 + 2 * 2 + 3));
  assert.ok(typeof prune === 'function');
});

// ------------------------------------------------------------------ a report under an ID that is being deleted
const report = (id, over = {}) => worker.fetch(new Request('https://stats.example.workers.dev/v1', { method: 'POST',
  headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.50' },
  body: JSON.stringify({ v: 1, id, app: '1.2.0', minutes: 5, clicks: { ChangeIp_Click: 2 }, counts: { ip_changed: 1 }, errors: [{ type: 'IOException', at: 'Store.Save', n: 1 }], ...over }) }), { DB: over.DB });

test('queue: a report under an ID that waits to be deleted is refused, so none lands between two of the cron\'s deletes', async () => {
  const DB = fakeD1();
  seed(DB, ID(1), dayAgo(1), 1, 3);
  assert.equal((await forget({ DB }, ID(1))).status, 204);
  // the cron deletes the clicks; right before it deletes the reports, a report of the same ID arrives (one that was on its way)
  let hit = null;
  const mid = { ...DB, prepare: (sql) => {
    const st = DB.prepare(sql);
    if (!/^DELETE FROM pings /.test(sql)) return st;
    return { bind: (...a) => { const b = st.bind(...a); return { run: async () => { hit = await report(ID(1), { DB }); return b.run(); } }; } };
  } };
  const out = await drainForget(mid);
  assert.equal(hit.status, 429, 'the report in the middle is refused');
  assert.equal(out.done, 1);
  for (const t of ['pings', 'clicks', 'counts', 'errors', 'forget_queue']) assert.equal(count(DB, t, ID(1)), 0, `${t}: nothing left behind`);
  // another install's report at the same moment is kept as always
  assert.equal((await report(ID(2), { DB })).status, 204);
  assert.equal(count(DB, 'clicks', ID(2)), 1);
});

test('queue: once its rows are gone and it left the queue, the same ID can report again (a new start)', async () => {
  const DB = fakeD1();
  seed(DB, ID(1), dayAgo(1), 1, 3);
  await forget({ DB }, ID(1));
  assert.equal((await report(ID(1), { DB })).status, 429, 'while it waits');
  assert.equal(count(DB, 'clicks', ID(1)), 3, 'and nothing of the refused report was written');
  await drainForget(DB);
  assert.equal(count(DB, 'forget_queue', ID(1)), 0);
  assert.equal((await report(ID(1), { DB })).status, 204);
  assert.equal(count(DB, 'pings', ID(1)), 1);
});

test('queue: a database without the queue\'s table still takes reports (the Worker makes it)', async () => {
  const DB = fakeD1();
  DB.raw.exec('DROP TABLE forget_queue');
  assert.equal((await report(ID(3), { DB })).status, 204);
  assert.equal(count(DB, 'pings', ID(3)), 1);
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM sqlite_master WHERE name = 'forget_queue'").get().n, 1);
});

// ------------------------------------------------------------------ a live signal under an ID that is being deleted
test('queue: a live signal under an ID that waits to be deleted is refused, so the live row Delete my stats took out is not made again', async () => {
  const { sendLive, keyOf, envOf } = await import('./live-key.mjs');
  const DB = fakeD1();
  const t0 = Date.now();
  seed(DB, ID(1), dayAgo(1), 1, 3);
  assert.equal((await sendLive(DB, ID(1), t0)).status, 204);
  const k = await keyOf(ID(1));
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM live WHERE id = ?').get(k).n, 1);
  assert.equal((await forget(envOf(DB), ID(1))).status, 204);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM live WHERE id = ?').get(k).n, 0, 'the request deletes the live row');
  const spent = budgetOf(DB, today());
  // a signal that was already on its way (well past the gap between signals, so only the queue can refuse it)
  assert.equal((await sendLive(DB, ID(1), t0 + 20 * 60_000)).status, 429);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM live WHERE id = ?').get(k).n, 0, 'and it is not made again');
  assert.equal(budgetOf(DB, today()), spent, 'the refused signal wrote nothing, the budget included');
  // another install's signal is kept as always
  assert.equal((await sendLive(DB, ID(2), t0 + 20 * 60_000)).status, 204);
  // once the rows are gone and the ID left the queue, it can signal again (a new start)
  await drainForget(DB);
  assert.equal(count(DB, 'forget_queue', ID(1)), 0);
  assert.equal((await sendLive(DB, ID(1), t0 + 40 * 60_000)).status, 204);
});

test('queue: a database without the queue\'s table still takes live signals (the Worker makes it)', async () => {
  const { sendLive, keyOf } = await import('./live-key.mjs');
  const DB = fakeD1();
  DB.raw.exec('DROP TABLE forget_queue');
  assert.equal((await sendLive(DB, ID(4))).status, 204);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM live WHERE id = ?').get(await keyOf(ID(4))).n, 1);
});
