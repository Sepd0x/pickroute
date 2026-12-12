// 1.2.3 (src/latest.js): how many new installs get the app running. A new install sends GET /v1/first?ch=stable|test once, at its first
// start, whatever its answer to the usage stats; the Worker adds 1 to the UTC day and channel (no IP, no country, no version, no ID),
// answers 204, stops at FIRST_CAP, counts only the app's signal under the per-IP limit of /v1/open (RL_OPEN), and refuses anything but
// ?ch=stable or ?ch=test. The dashboard Worker's daily cron deletes days older than 400.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker, { contract } from '../src/index.js';
import { first, FIRST_CAP, FIRST_KEEP_DAYS, FIRST_DAYS_DDL, OPEN_HEADER, CHANNELS, readFirst, pruneFirst } from '../src/latest.js';

const limiter = (ok) => ({ limit: async () => ({ success: ok }) });
const req = (q, headers = {}, init = {}) => new Request(`https://stats.example/v1/first${q}`,
  { headers: { 'cf-connecting-ip': '203.0.113.9', 'user-agent': 'Pickroute', 'x-pickroute-open': '1', ...headers }, ...init });
const rows = (DB) => DB.raw.prepare('SELECT day, ch, n FROM first_days ORDER BY day, ch').all().map((r) => ({ ...r }));
const today = () => new Date().toISOString().slice(0, 10);
const flat = (s) => s.replace(/\r\n/g, '\n');

test('first starts: the app\'s signal counts 1; without its header, with Origin or with Sec-Fetch-* it gets the same 204 and counts nothing', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(req('?ch=stable'), { DB, RL_OPEN: limiter(true) });
  assert.equal(r.status, 204);
  assert.equal(await r.text(), '');
  assert.equal(r.headers.get('cache-control'), 'no-store');
  assert.deepEqual(rows(DB), [{ day: today(), ch: 'stable', n: 1 }]);
  let asked = 0;
  const RL_OPEN = { limit: async () => { asked++; return { success: true }; } };
  for (const h of [{ 'x-pickroute-open': undefined }, { 'x-pickroute-open': '0' }, { origin: 'https://example.com' }, { 'sec-fetch-site': 'cross-site' }, { 'sec-fetch-mode': 'no-cors' }]) {
    const headers = { 'cf-connecting-ip': '203.0.113.9', 'x-pickroute-open': '1', ...h };
    if (h['x-pickroute-open'] === undefined) delete headers['x-pickroute-open'];
    const res = await worker.fetch(new Request('https://stats.example/v1/first?ch=test', { headers }), { DB, RL_OPEN });
    assert.equal(res.status, 204, JSON.stringify(h));
  }
  assert.deepEqual(rows(DB), [{ day: today(), ch: 'stable', n: 1 }], 'nothing more counted');
  assert.equal(asked, 0, 'a browser\'s request never uses up the per-IP limit of the apps behind the same IP');
});

test('first starts: a day and channel stop at FIRST_CAP; an extra parameter, an unknown ch or another method is refused and not counted', async () => {
  const DB = fakeD1(), T = Date.UTC(2026, 11, 12, 12, 5), day = '2026-12-12';
  DB.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)').run(day, 'stable', FIRST_CAP - 2);
  for (let i = 0; i < 6; i++) assert.equal((await first(new URL('https://x/v1/first?ch=stable'), { DB }, { now: T })).status, 204);
  assert.equal(DB.raw.prepare('SELECT n FROM first_days WHERE day = ? AND ch = ?').get(day, 'stable').n, FIRST_CAP);
  assert.equal((await first(new URL('https://x/v1/first?ch=test'), { DB }, { now: T + 86_400_000 })).status, 204);
  assert.deepEqual({ ...DB.raw.prepare("SELECT day, ch, n FROM first_days WHERE ch = 'test'").get() }, { day: '2026-12-13', ch: 'test', n: 1 }, 'each UTC day and channel apart');
  const before = JSON.stringify(rows(DB));
  for (const q of ['', '?ch=', '?ch=beta', '?ch=STABLE', '?ch=stable&v=1.2.3', '?ch=stable&ch=test', '?id=abc', '?ch=stable&id=abc', '?ch=stable&first=1'])
    assert.equal((await worker.fetch(req(q), { DB, RL_OPEN: limiter(true) })).status, 400, q);
  assert.equal((await worker.fetch(req('?ch=stable', {}, { method: 'POST', body: '{}' }), { DB, RL_OPEN: limiter(true) })).status, 405);
  assert.equal(JSON.stringify(rows(DB)), before);
  // one statement adds 1 and stops at the cap: 100 at the same moment never pass it
  const d = fakeD1();
  d.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)').run(today(), 'stable', FIRST_CAP - 3);
  await Promise.all(Array.from({ length: 100 }, () => worker.fetch(req('?ch=stable'), { DB: d, RL_OPEN: limiter(true) })));
  assert.equal(rows(d)[0].n, FIRST_CAP);
});

test('first starts: no table gets one; over the per-IP limit the same 204 counts nothing; nothing with an ID, an IP or a version is written', async () => {
  const DB = fakeD1();
  DB.raw.exec('DROP TABLE first_days');
  assert.equal(await readFirst(DB, '2026-01-01'), null, 'the dashboard says the table is missing, not "0 first starts"');
  assert.equal((await worker.fetch(req('?ch=test'), { DB, RL_OPEN: limiter(true) })).status, 204);
  assert.deepEqual(rows(DB), [{ day: today(), ch: 'test', n: 1 }]);
  assert.deepEqual((await readFirst(DB, '2026-01-01')).map((r) => ({ ...r })), [{ day: today(), ch: 'test', n: 1 }]);
  // over the limit: answered the same, uncounted
  const r = await worker.fetch(req('?ch=test', { 'cf-connecting-ip': '198.51.100.7', 'user-agent': 'Pickroute/1.2.3' }), { DB, RL_OPEN: limiter(false) });
  assert.equal(r.status, 204);
  assert.deepEqual(rows(DB), [{ day: today(), ch: 'test', n: 1 }]);
  // the table has nothing else to hold, and no IP, user agent or version went anywhere in the database
  assert.deepEqual(DB.raw.prepare('PRAGMA table_info(first_days)').all().map((c) => c.name), ['day', 'ch', 'n']);
  const dump = JSON.stringify(DB.raw.prepare("SELECT name FROM sqlite_master WHERE type = 'table'").all()
    .flatMap(({ name }) => DB.raw.prepare(`SELECT * FROM "${name}"`).all()));
  assert.doesNotMatch(dump, /203\.0\.113\.9|198\.51\.100\.7|Pickroute|1\.2\.3/);
  // the same table text in the Worker, schema.sql and the migration (which can run twice)
  assert.ok(flat(readFileSync(new URL('../schema.sql', import.meta.url), 'utf8')).includes(FIRST_DAYS_DDL + ';'), 'schema.sql');
  const mig = flat(readFileSync(new URL('../migrations/0013-first-opens.sql', import.meta.url), 'utf8'));
  assert.ok(mig.includes(FIRST_DAYS_DDL + ';'), 'migrations/0013');
  assert.match(mig, /no IP, no country, no version, no ID/);
  assert.deepEqual(mig.split('\n').filter((l) => l && !l.startsWith('--')), [FIRST_DAYS_DDL + ';'], 'only CREATE TABLE IF NOT EXISTS');
  const twice = fakeD1();
  twice.raw.exec(mig); twice.raw.exec(mig);
  // the same contract as the app: path, header, channels, cap
  assert.deepEqual(contract.first && { path: contract.first.path, header: contract.first.header, channels: contract.first.channels, cap: contract.first.cap },
    { path: '/v1/first', header: OPEN_HEADER, channels: CHANNELS, cap: FIRST_CAP });
});

test('first starts: a database that can\'t count it answers 503, so the app sends it again; over the cap or the per-IP limit it stays 204', async () => {
  const broken = { prepare: () => ({ bind: () => ({ run: async () => { throw new Error('D1_ERROR: too many writes'); } }), run: async () => { throw new Error('D1_ERROR'); } }) };
  const r = await worker.fetch(req('?ch=stable'), { DB: broken, RL_OPEN: limiter(true) });
  assert.equal(r.status, 503);
  assert.equal(r.headers.get('cache-control'), 'no-store');
  assert.equal((await first(new URL('https://x/v1/first?ch=test'), { DB: broken })).status, 503);
  // not counted on purpose: the same 204, the database never asked
  assert.equal((await worker.fetch(req('?ch=stable'), { DB: broken, RL_OPEN: limiter(false) })).status, 204, 'over the per-IP limit');
  assert.equal((await worker.fetch(req('?ch=stable', { origin: 'https://example.com' }), { DB: broken, RL_OPEN: limiter(true) })).status, 204, 'from a browser');
  const DB = fakeD1();
  DB.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)').run(today(), 'stable', FIRST_CAP);
  assert.equal((await worker.fetch(req('?ch=stable'), { DB, RL_OPEN: limiter(true) })).status, 204, 'over the cap');
  assert.equal(rows(DB)[0].n, FIRST_CAP);
});

test('first starts: the daily cleanup deletes only days older than 400 days; the sum of the day caps stays under 100,000 writes', async () => {
  const DB = fakeD1(), NOW = Date.UTC(2026, 11, 12, 3, 7);
  const ymd = (t) => new Date(t).toISOString().slice(0, 10);
  const add = DB.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)');
  add.run(ymd(NOW - (FIRST_KEEP_DAYS + 2) * 864e5), 'stable', 3);
  add.run(ymd(NOW - (FIRST_KEEP_DAYS + 1) * 864e5), 'test', 4);
  add.run(ymd(NOW - (FIRST_KEEP_DAYS - 1) * 864e5), 'stable', 2);
  add.run(ymd(NOW), 'test', 1);
  assert.equal(FIRST_KEEP_DAYS, 400);
  assert.equal(await pruneFirst(DB, NOW), 2);
  assert.deepEqual(rows(DB).map((r) => r.n), [2, 1]);
  const cron = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  const daily = cron.slice(cron.indexOf('if (controller?.cron === DAILY_CRON) {'), cron.indexOf('await sampleLive('));
  assert.ok(daily.includes('await pruneFirst(env.DB, now).catch(() => 0);'), 'the daily cron deletes them');
  DB.raw.exec('DROP TABLE first_days');
  assert.equal(await pruneFirst(DB, NOW), 0, 'no table: nothing to do, no error');
  // 2 channels at the cap: small, and counted in the sum of the day caps (test/orcamentos.test.mjs)
  assert.ok(FIRST_CAP * 2 <= 1000, `${FIRST_CAP * 2} writes a day at the cap`);
  const sum = readFileSync(new URL('./orcamentos.test.mjs', import.meta.url), 'utf8');
  assert.match(sum, /firsts = FIRST_CAP \* 2/);
  assert.match(sum, /const total = ALL_ROWS \+ site \+ checks \+ opens \+ firsts \+/);
});
