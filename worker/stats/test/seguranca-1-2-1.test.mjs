// 1.2.1: four holes an audit found in the stats Worker, each closed without changing what the app or the site see.
// - GET /v1/phones read every row of the 400 days in each new isolate, and POST /v1/phone made a new row for every made-up model:
//   the list is now worked out by the dashboard's cron into one memo row, and a day takes at most PHONE_NEW_ROWS new rows.
// - The .zip of Report a problem was only checked by its first bytes: now by its directory, only the files Save bug report puts in.
// - Delete my stats: IDs made the day before counted as installs that were already here.
// - Report a problem: Tor and hosting networks are one sender each, and the reports without a .zip have their own, bigger cap.
import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import { makeZip, APP_FILES } from './zip.mjs';
import worker, { phonesList, refreshPhones, senderKey, PHONE_NEW_ROWS, PHONES_FIRST_ROWS, FORGET_NEW_ROWS } from '../src/index.js';
import dashboard from '../src/dashboard.js';
import { check, zipShape, ZIP_MAX_FILES, FEEDBACK_PER_ID, FEEDBACK_TEXTS, FEEDBACK_ZIPS } from '../src/feedback.js';
import { PHONE_DAYS } from '../src/retain.js';
import { loadMiniflare } from '../tools/rows-read.mjs';

// the crons ask GitHub for the releases: never from a test
const realFetch = globalThis.fetch;
beforeEach(() => { globalThis.fetch = async () => { throw new Error('no network in tests'); }; });
process.on('exit', () => { globalThis.fetch = realFetch; });

const ID = (n) => n.toString(16).padStart(32, '0');
const ymd = (t) => new Date(t).toISOString().slice(0, 10);
const today = () => ymd(Date.now());
const dayAgo = (n) => ymd(Date.now() - n * 864e5);
const budgetOf = (DB, k) => DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(k)?.rows ?? 0;
const req = (path, body, { ip = '203.0.113.50', cf = null, method = 'POST' } = {}) => {
  const r = new Request('https://stats.example.workers.dev' + path, method === 'GET' ? {} : { method, headers: { 'content-type': 'application/json', 'cf-connecting-ip': ip }, body: JSON.stringify(body) });
  if (cf) Object.defineProperty(r, 'cf', { value: cf });
  return r;
};
/** The same database, keeping every statement it is asked with its values. */
function counted(DB) {
  const seen = [];
  const wrap = (st, sql) => ({ ...st, bind: (...a) => { seen.push([sql, a]); return wrap(st.bind(...a), sql); } });
  return { seen, DB: { ...DB, raw: DB.raw, prepare: (sql) => { seen.push([sql, []]); return wrap(DB.prepare(sql), sql); }, batch: (l) => DB.batch(l) } };
}

// ------------------------------------------------------------------ W1: GET /v1/phones and new rows of phones
const phone = (over = {}) => ({ v: 1, app: '1.2.1', brand: 'samsung', model: 'SM-S918B', os: 'android', osv: '14', link: 'usb', ok: true, ...over });

test('phones: past PHONE_NEW_ROWS new combinations a day the next new one is refused and writes nothing; the ones there still count', async () => {
  const DB = fakeD1();
  for (let i = 0; i < PHONE_NEW_ROWS; i++) assert.equal((await worker.fetch(req('/v1/phone', phone({ model: 'M' + i })), { DB })).status, 204, `model ${i}`);
  assert.equal(budgetOf(DB, `${today()}:phonerows`), PHONE_NEW_ROWS);
  const r = await worker.fetch(req('/v1/phone', phone({ model: 'Made up 301' })), { DB });
  assert.equal(r.status, 429);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM phones').get().n, PHONE_NEW_ROWS, 'no new row');
  assert.equal(budgetOf(DB, `${today()}:phonerows`), PHONE_NEW_ROWS, 'the refused one counted nothing');
  // a combination already there only adds to its count, without a new row
  assert.equal((await worker.fetch(req('/v1/phone', phone({ model: 'M7' })), { DB })).status, 204);
  assert.equal(DB.raw.prepare("SELECT n FROM phones WHERE model = 'M7'").get().n, 2);
  assert.equal(budgetOf(DB, `${today()}:phonerows`), PHONE_NEW_ROWS);
  // another version of the same model is a new row: refused too
  assert.equal((await worker.fetch(req('/v1/phone', phone({ model: 'M7', osv: '15' })), { DB })).status, 429);
  // a day before, the same table took them (the cap is per UTC day)
  assert.ok(PHONE_NEW_ROWS * PHONE_DAYS <= 120_000, 'the most rows the table can hold, added up once a day by the cron');
});

/** <n> rows of phones, one model each, spread over the kept days (dayOf(i) gives the day), all release builds. */
function seedMany(DB, n, dayOf) {
  DB.raw.exec('BEGIN');
  const st = DB.raw.prepare("INSERT INTO phones (day, brand, model, os, osv, link, ok, step, dev, n) VALUES (?, ?, ?, 'android', '', 'usb', 1, '', 0, 1)");
  for (let i = 0; i < n; i++) st.run(dayOf(i), 'b' + (i % 50), 'm ' + i);
  DB.raw.exec('COMMIT');
}

test('phones: the cron writes the list to one memo row and the GET reads only that row, whatever the table holds', async () => {
  const DB = fakeD1();
  const now = Date.now();
  seedMany(DB, 30_000, (i) => ymd(now - (i % 390) * 864e5));
  // real models with answers on older days and today, so the list is not empty
  const st = DB.raw.prepare("INSERT INTO phones (day, brand, model, os, osv, link, ok, step, dev, n) VALUES (?, ?, ?, 'android', '14', ?, ?, '', 0, ?)");
  st.run(ymd(now - 3 * 864e5), 'samsung', 'SM-S918B', 'usb', 1, 4); st.run(ymd(now), 'samsung', 'SM-S918B', 'hotspot', 0, 1);
  st.run(ymd(now - 200 * 864e5), 'google', 'Pixel 8', 'usb', 1, 2); st.run(ymd(now), 'google', 'Pixel 8', 'usb', 1, 1);
  assert.equal(await refreshPhones(DB, now), true);
  const c = counted(DB);
  const r = await worker.fetch(req('/v1/phones', null, { method: 'GET' }), { DB: c.DB });
  assert.equal(r.status, 200);
  assert.equal(r.headers.get('cache-control'), 'public, max-age=3600');
  const L = await r.json();
  // the same list as adding up every row again, the older days from the base and today's rows on top
  assert.deepEqual(L, JSON.parse(JSON.stringify(await phonesList(DB, now))));
  assert.deepEqual(L.phones.map((p) => p.model), ['SM-S918B', 'Pixel 8']);
  // the GET's only statement: the memo row, on its primary key
  const sqls = [...new Set(c.seen.map(([s]) => s))];
  assert.deepEqual(sqls, ['SELECT v FROM memo WHERE k = ?']);
  const plan = DB.raw.prepare('EXPLAIN QUERY PLAN SELECT v FROM memo WHERE k = ?').all('phones').map((x) => x.detail).join(' | ');
  assert.match(plan, /SEARCH memo USING INDEX sqlite_autoindex_memo_1 \(k=\?\)/);
  // a new isolate (another database object for the same database) reads the same one row
  const c2 = counted(DB);
  await worker.fetch(req('/v1/phones', null, { method: 'GET' }), { DB: c2.DB });
  assert.ok(c2.seen.every(([s]) => !/\bphones\b/.test(s.replace(/k = \?/, ''))), 'never the phones table');
});

test('phones: the cron adds up the older days once a day and only today\'s rows each hour after that', async () => {
  const DB = fakeD1();
  const now = Date.parse(today() + 'T09:05:00Z');
  seedMany(DB, 2000, (i) => ymd(now - (1 + (i % 100)) * 864e5));
  DB.raw.prepare("INSERT INTO phones (day, brand, model, os, osv, link, ok, step, dev, n) VALUES (?, 'xiaomi', 'Redmi Note 12', 'android', '13', 'usb', 1, '', 0, 3)").run(ymd(now));
  const runs = [];
  for (const t of [now, now + 20 * 60_000, now + 61 * 60_000]) {
    const c = counted(DB);
    runs.push([await refreshPhones(c.DB, t), c.seen.filter(([s, a]) => /FROM phones/.test(s) && a.length)]);
  }
  // the first run: the older days (the base) and today
  assert.equal(runs[0][0], true);
  assert.deepEqual(runs[0][1].map(([, a]) => a), [[ymd(now - (PHONE_DAYS - 1) * 864e5), ymd(now)], [ymd(now), ymd(now + 864e5)]]);
  // 20 minutes on: the list is fresh, nothing read
  assert.deepEqual(runs[1], [false, []]);
  // an hour on: only today's rows
  assert.equal(runs[2][0], true);
  assert.deepEqual(runs[2][1].map(([, a]) => a), [[ymd(now), ymd(now + 864e5)]]);
  // the next UTC day the base is added up again
  const c = counted(DB);
  assert.equal(await refreshPhones(c.DB, now + 864e5), true);
  assert.equal(c.seen.filter(([s, a]) => /FROM phones/.test(s) && a.length).length, 2);
  // the stamp says the day of the list
  assert.equal(DB.raw.prepare("SELECT stamp FROM memo WHERE k = 'phones'").get().stamp, ymd(now + 864e5));
});

test('phones: before the cron\'s first list, the GET reads at most PHONES_FIRST_ROWS rows and writes the list for the others', async () => {
  const DB = fakeD1();
  const now = Date.now();
  seedMany(DB, 30_000, (i) => ymd(now - (i % 390) * 864e5));
  const c = counted(DB);
  assert.equal((await worker.fetch(req('/v1/phones', null, { method: 'GET' }), { DB: c.DB })).status, 200);
  const reads = c.seen.filter(([s, a]) => /FROM phones/.test(s) && a.length);
  assert.equal(reads.length, 1);
  assert.match(reads[0][0], /ORDER BY day DESC LIMIT \?\)/);
  assert.equal(reads[0][1].at(-1), PHONES_FIRST_ROWS);
  assert.equal(DB.raw.prepare("SELECT stamp FROM memo WHERE k = 'phones'").get().stamp, '', 'marked as not the whole list');
  // the next GET reads that row only; the cron's next run puts the whole list in its place
  const c2 = counted(DB);
  await worker.fetch(req('/v1/phones', null, { method: 'GET' }), { DB: c2.DB });
  assert.deepEqual([...new Set(c2.seen.map(([s]) => s))], ['SELECT v FROM memo WHERE k = ?']);
  assert.equal(await refreshPhones(DB, now), true);
  assert.equal(DB.raw.prepare("SELECT stamp FROM memo WHERE k = 'phones'").get().stamp, ymd(now));
});

test('phones: the dashboard Worker\'s 10-minute cron writes the list', async () => {
  const DB = fakeD1();
  const now = Date.now();
  DB.raw.prepare("INSERT INTO phones (day, brand, model, os, osv, link, ok, step, dev, n) VALUES (?, 'google', 'Pixel 8', 'android', '15', 'usb', 1, '', 0, 3)").run(ymd(now));
  await dashboard.scheduled({ cron: '*/10 * * * *', scheduledTime: now }, { DB });
  const v = JSON.parse(DB.raw.prepare("SELECT v FROM memo WHERE k = 'phones'").get().v);
  assert.deepEqual(v.phones.map((p) => p.model), ['Pixel 8']);
  const src = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.match(src, /await refreshPhones\(env\.DB, now\)\.catch\(/, 'on its own: a failure never stops the rest of the run');
});

test('phones: rows D1 really reads (Miniflare): the GET at most 5 with 30,000 rows, an hourly run only today\'s', async (t) => {
  const Miniflare = (await loadMiniflare())?.Miniflare;
  if (!Miniflare) return t.skip('no wrangler with Miniflare on this PC (npm i -g wrangler@4.101.0)');
  const mf = new Miniflare({ modules: true, script: 'export default { fetch() { return new Response("") } }', d1Databases: ['DB'] });
  try {
    const db = await mf.getD1Database('DB');
    for (const s of readFileSync(new URL('../schema.sql', import.meta.url), 'utf8').replace(/^--.*$/gm, '').split(/;\r?\n/).map((x) => x.trim()).filter(Boolean)) await db.prepare(s).run();
    const now = Date.parse(today() + 'T09:05:00Z');
    await db.prepare("WITH RECURSIVE c(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM c WHERE i < 29999) INSERT INTO phones (day, brand, model, os, osv, link, ok, step, dev, n) "
      + "SELECT date(?, '-' || (i % 390) || ' days'), 'b' || (i % 50), 'm ' || i, 'android', '', 'usb', 1, '', 0, 1 FROM c").bind(ymd(now)).run();
    let read = 0;
    const wrap = (st) => ({ bind: (...a) => wrap(st.bind(...a)), first: async () => { const r = await st.all(); read += r.meta?.rows_read || 0; return r.results[0] ?? null; },
      all: async () => { const r = await st.all(); read += r.meta?.rows_read || 0; return r; },
      run: async () => { const r = await st.run(); read += r.meta?.rows_read || 0; return r; } });
    const DB = { prepare: (sql) => wrap(db.prepare(sql)), batch: (l) => db.batch(l) };
    // before the cron: the GET's first list stops at PHONES_FIRST_ROWS
    read = 0;
    assert.equal((await worker.fetch(req('/v1/phones', null, { method: 'GET' }), { DB })).status, 200);
    t.diagnostic(`GET before the cron's list: ${read} rows read`);
    assert.ok(read <= 2 * PHONES_FIRST_ROWS + 10, `${read}`);
    read = 0;
    assert.equal(await refreshPhones(DB, now), true);
    const daily = read;
    t.diagnostic(`the cron's first run of the day: ${daily} rows read`);
    // the GET: the memo row
    for (let i = 0; i < 3; i++) {
      read = 0;
      const r = await worker.fetch(req('/v1/phones', null, { method: 'GET' }), { DB: { ...DB } });
      assert.equal(r.status, 200);
      assert.ok(read <= 5, `GET: ${read} rows read`);
    }
    // an hour on, the same day: only today's rows (30,000 / 390 of them) and the two memo rows
    read = 0;
    assert.equal(await refreshPhones(DB, now + 61 * 60_000), true);
    t.diagnostic(`the cron an hour later: ${read} rows read`);
    assert.ok(read < 300 && read < daily / 50, `${read}`);
  } finally { await mf.dispose(); }
});

// ------------------------------------------------------------------ W2: the .zip of Report a problem
const fb = (over = {}) => ({ v: 1, id: ID(1), app: '1.2.1', kind: 'problem', text: 'Change IP gets stuck after the cable drops.', ...over });
const zipOf = (names, over) => makeZip(names.map((n) => [n, 'some text of ' + n]), null, over);

test('zip: a .zip with the files Save bug report puts in passes, each file alone too, and the route keeps it', async () => {
  assert.equal(check(fb({ zip: zipOf(APP_FILES).toString('base64') })), null);
  assert.equal(zipShape(makeZip([], 22)), true, 'an empty .zip');
  for (const n of APP_FILES) assert.equal(zipShape(zipOf([n])), true, n);
  // the route keeps it
  const DB = fakeD1();
  assert.equal((await worker.fetch(req('/v1/feedback', fb({ zip: zipOf(APP_FILES).toString('base64') })), { DB })).status, 204);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM feedback WHERE zip_size > 0').get().n, 1);
});

test('zip: a file that could run, climb out of its folder or isn\'t the app\'s is refused (400 bad), and nothing is kept', async () => {
  const DB = fakeD1();
  const evil = zipOf(['app/registo.log.lnk', 'now.hta', '../../Startup/a.bat']);
  const r = await worker.fetch(req('/v1/feedback', fb({ zip: evil.toString('base64') })), { DB });
  assert.equal(r.status, 400);
  assert.equal((await r.json()).error, 'bad');
  assert.equal(check(fb({ zip: evil.toString('base64') })), 'bad zip');
  for (const n of ['app/registo.log.lnk', 'now.hta', '../../Startup/a.bat', 'app/../now.txt', 'app\\registo.log', 'C:x.txt', '/now.txt', 'app/x:y.txt', 'app/sub/x.txt',
    'other/x.txt', 'cs2/other.log', 'app/', 'app/x.exe', 'app/x.txt.bat', 'steam/a..txt', 'app/.txt', 'settings.js', 'now.txt ', 'app/x\u0000.txt', 'APP/x.txt'])
    assert.equal(zipShape(zipOf([n])), false, JSON.stringify(n));
  // one bad file among good ones is enough
  assert.equal(zipShape(zipOf([...APP_FILES, 'app/run.hta'])), false);
  // more than ZIP_MAX_FILES files
  const many = Array.from({ length: ZIP_MAX_FILES + 1 }, (_, i) => `app/f${i}.txt`);
  assert.equal(zipShape(zipOf(many.slice(0, ZIP_MAX_FILES))), true);
  assert.equal(zipShape(zipOf(many)), false);
  // an end record whose numbers don't fit the file, a file's own header with another name, a comment, bytes after the end
  assert.equal(zipShape(zipOf(APP_FILES, { count: 3 })), false, 'fewer files than the directory has');
  assert.equal(zipShape(zipOf(APP_FILES, { count: APP_FILES.length + 1 })), false, 'more files than the directory has');
  assert.equal(zipShape(zipOf(APP_FILES, { start: 0x7fffffff })), false, 'the directory outside the file');
  assert.equal(zipShape(zipOf(['now.txt'], { localName: 'now.hta' })), false, 'the file\'s own header names another file');
  assert.equal(zipShape(Buffer.concat([zipOf(APP_FILES), Buffer.from('x')])), false);
  const commented = zipOf(APP_FILES); commented.writeUInt16LE(5, commented.length - 2);
  assert.equal(zipShape(Buffer.concat([commented, Buffer.from('hello')])), false);
  // the old check's only mark, then anything
  const old = Buffer.alloc(1000, 7); old.set([0x50, 0x4b, 3, 4]);
  assert.equal(check(fb({ zip: old.toString('base64') })), 'bad zip');
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM feedback').get().n, 0);
});

// ------------------------------------------------------------------ W3: Delete my stats
test('forget: 700 IDs with one report yesterday spend the new IDs\' share; an install of 7 days is still taken', async () => {
  const DB = fakeD1();
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, minutes, dev) VALUES (?, ?, ?, '1.2.0', 1, 0)");
  ping.run(dayAgo(7), Date.now() - 7 * 864e5, ID(0xa1));
  ping.run(dayAgo(2), Date.now() - 2 * 864e5, ID(0xa2));
  for (let i = 0; i < 700; i++) ping.run(dayAgo(1), Date.now() - 864e5, ID(0xb000 + i));
  const forget = (id) => worker.fetch(req('/v1/forget', { v: 1, id, app: '1.2.0' }), { DB });
  let kept = 0;
  for (let i = 0; i < 700; i++) if ((await forget(ID(0xb000 + i))).status === 204) kept++;
  assert.ok(kept < 700 && budgetOf(DB, `${today()}:forget-new`) <= FORGET_NEW_ROWS, `${kept} kept`);
  assert.equal(budgetOf(DB, `${today()}:forget`), budgetOf(DB, `${today()}:forget-new`), 'all of it from the new IDs\' share');
  for (const id of [ID(0xa1), ID(0xa2)]) {
    assert.equal((await forget(id)).status, 204);
    assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM forget_queue WHERE id = ?').get(id).n, 1);
  }
});

// ------------------------------------------------------------------ W4: Report a problem's senders and caps
test('form: 14 IPv4 addresses with 3 reports each don\'t close it; the 15th sender without a .zip gets in', async () => {
  const DB = fakeD1();
  let n = 0;
  for (let a = 1; a <= 14; a++) for (let j = 0; j < FEEDBACK_PER_ID; j++)
    assert.equal((await worker.fetch(req('/v1/feedback', fb({ id: ID(++n), text: 'spam spam spam spam ' + n }), { ip: `198.51.100.${a}` }), { DB })).status, 204);
  assert.equal((await worker.fetch(req('/v1/feedback', fb({ id: ID(++n) }), { ip: '203.0.113.77' }), { DB })).status, 204);
  assert.ok(14 * FEEDBACK_PER_ID < FEEDBACK_TEXTS);
});

test('form: Tor and the hosting networks are one sender each, whatever address they come from', async () => {
  assert.equal(senderKey('198.51.100.1', { country: 'T1' }), senderKey('203.0.113.9', { country: 'T1', asn: 1 }));
  assert.equal(senderKey('198.51.100.1', { asn: 16509, country: 'US' }), senderKey('2001:db8::1', { asn: 14061, country: 'DE' }));
  assert.equal(senderKey('198.51.100.1', { asn: 3243, country: 'PT' }), '198.51.100.1', 'a home or mobile network as before');
  assert.equal(senderKey('198.51.100.1'), '198.51.100.1');
  for (const cf of [{ country: 'T1', asn: 4224 }, { country: 'NL', asn: 60068 }]) {
    const DB = fakeD1();
    let n = 0;
    for (let i = 0; i < FEEDBACK_PER_ID; i++) assert.equal((await worker.fetch(req('/v1/feedback', fb({ id: ID(++n) }), { ip: `198.51.100.${i + 1}`, cf }), { DB })).status, 204);
    const r = await worker.fetch(req('/v1/feedback', fb({ id: ID(++n) }), { ip: '198.51.100.99', cf }), { DB });
    assert.equal(r.status, 429, JSON.stringify(cf));
    assert.equal((await r.json()).error, 'limit');
    assert.equal((await worker.fetch(req('/v1/feedback', fb({ id: ID(++n) }), { ip: '203.0.113.5', cf: { country: 'PT', asn: 3243 } }), { DB })).status, 204, 'a home line still gets in');
  }
});

test('form: past FEEDBACK_TEXTS the reports without a .zip wait for the next day; the ones with a .zip keep their own cap', async () => {
  const DB = fakeD1();
  let n = 0;
  const send = (zip) => worker.fetch(req('/v1/feedback', fb({ id: ID(++n), ...(zip ? { zip: zipOf(APP_FILES).toString('base64') } : {}) }), { ip: `10.0.${n >> 8}.${n & 255}` }), { DB });
  for (let i = 0; i < FEEDBACK_TEXTS; i++) assert.equal((await send(false)).status, 204);
  const r = await send(false);
  assert.equal(r.status, 429);
  assert.equal((await r.json()).error, 'full');
  assert.ok(Number(r.headers.get('retry-after')) > 0);
  assert.equal((await send(true)).status, 204, 'a .zip still gets in');
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM feedback').get().n, FEEDBACK_TEXTS + 1);
  assert.equal(budgetOf(DB, `${today()}:fbtext`), FEEDBACK_TEXTS);
  assert.ok(FEEDBACK_ZIPS < FEEDBACK_TEXTS);
});
