// 1.2.0 (src/feedback.js): what people send from the app's form (POST /v1/feedback): a problem or an idea, and the .zip of Save bug
// report when ticked. Kept with no install ID, no IP and no country, only its hour; behind the per-IP limit of the app's side routes,
// FEEDBACK_PER_ID a day per install, FEEDBACK_CAP a day, FEEDBACK_ZIPS .zip files a day and FEEDBACK_STORE bytes kept, each stopped
// inside the database; 30 days at most. The maintainer's page (/feedback on the dashboard Worker) escapes every character.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker from '../src/index.js';
import {
  FEEDBACK_CAP, FEEDBACK_ZIPS, FEEDBACK_PER_ID, FEEDBACK_ZIP, FEEDBACK_TEXT, FEEDBACK_STORE, FEEDBACK_KEEP_DAYS, FEEDBACK_DDL,
  check, zipBytes, idHash, feedbackRoute, listFeedback, feedbackZip, feedbackStore, feedbackPage, pruneFeedback,
} from '../src/feedback.js';

const ID = (n) => n.toString(16).padStart(32, '0');
/** A .zip's bytes: the local file header's mark, then filler (the server only checks the mark and the size). */
const zip = (size = 1000) => { const b = Buffer.alloc(size, 7); b.set([0x50, 0x4b, 3, 4]); return b.toString('base64'); };
const body = (over = {}) => ({ v: 1, id: ID(1), app: '1.2.0', kind: 'problem', win: '10.0.26100', text: 'Change IP gets stuck after the cable drops.\nIt says Waiting for the phone.', ...over });
const post = (b, headers = {}) => new Request('https://stats.example.workers.dev/v1/feedback', {
  method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.9', ...headers }, body: typeof b === 'string' ? b : JSON.stringify(b) });
const limiter = (ok) => ({ limit: async () => ({ success: ok }) });
const env = (DB = fakeD1()) => ({ DB, RL_APP: limiter(true) });
const rows = (DB) => DB.raw.prepare('SELECT day, ts, app, kind, win, text, zip_size FROM feedback').all().map((r) => ({ ...r }));
const err = async (r) => (await r.json()).error;
const today = () => new Date().toISOString().slice(0, 10);

test('feedback: a problem without a .zip is kept with its version, kind, Windows, text and hour, and nothing else', async () => {
  const E = env();
  const r = await worker.fetch(post(body()), E);
  assert.equal(r.status, 204);
  const [row] = rows(E.DB);
  assert.deepEqual({ ...row, ts: undefined }, { day: today(), ts: undefined, app: '1.2.0', kind: 'problem', win: '10.0.26100', text: body().text, zip_size: 0 });
  assert.equal(row.ts % 3600_000, 0, 'its hour, never the exact time');
  const cols = E.DB.raw.prepare("SELECT name FROM pragma_table_info('feedback')").all().map((c) => c.name).sort();
  assert.deepEqual(cols, ['app', 'day', 'kind', 'text', 'ts', 'win', 'zip', 'zip_size']);
  // the ID only as a hash with the day, never as it is; no IP anywhere
  const all = JSON.stringify([rows(E.DB), E.DB.raw.prepare('SELECT * FROM feedback_ids').all()]);
  assert.ok(!all.includes(ID(1)) && !all.includes('203.0.113.9'));
  assert.equal(E.DB.raw.prepare('SELECT h FROM feedback_ids').get().h, await idHash(today(), ID(1)));
  assert.notEqual(await idHash('2026-12-07', ID(1)), await idHash(today(), ID(1)), 'another day, another mark');
});

test('feedback: an idea with a .zip keeps the .zip\'s bytes, the list leaves them out, and the bytes kept are counted', async () => {
  const E = env();
  const z = zip(5000);
  assert.equal((await worker.fetch(post(body({ kind: 'idea', zip: z })), E)).status, 204);
  const [row] = await listFeedback(E.DB);
  assert.equal(row.kind, 'idea');
  assert.equal(row.zip_size, 5000);
  assert.ok(!('zip' in row), 'the list never carries the .zip');
  assert.deepEqual(Buffer.from(await feedbackZip(E.DB, row.id)), Buffer.from(z, 'base64'));
  assert.equal(await feedbackZip(E.DB, '1 OR 1=1'), null);
  assert.equal((await feedbackStore(E.DB)).bytes, 5000);
  assert.equal(E.DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(`${today()}:fbzip`).rows, 1);
});

test('feedback: anything else is refused (other fields, kinds, IDs, versions, a short or odd text, not a .zip, too big, not JSON)', async () => {
  const E = env();
  for (const [what, b] of [
    ['another field', body({ ip: '203.0.113.1' })], ['no ID', body({ id: undefined })], ['a bad ID', body({ id: 'x'.repeat(32) })],
    ['another kind', body({ kind: 'crash' })], ['a bad version', body({ app: 'x' })], ['a bad Windows', body({ win: 'Windows 11' })],
    ['a control character', body({ text: 'a real problem here\u0007' })], ['too long', body({ text: 'x'.repeat(FEEDBACK_TEXT + 1) })],
    ['not a .zip', body({ zip: Buffer.from('MZ' + 'x'.repeat(40)).toString('base64') })], ['not base64', body({ zip: '***' })],
    ['v2', body({ v: 2 })], ['an array', [body()]]]) {
    assert.equal((await worker.fetch(post(b), E)).status, 400, what);
  }
  const short = await worker.fetch(post(body({ text: 'it broke' })), E);
  assert.equal(short.status, 400);
  assert.equal(await err(short), 'short');
  const big = await worker.fetch(post(body({ zip: zip(FEEDBACK_ZIP + 3) })), E);
  assert.equal(big.status, 413);
  assert.equal(await err(big), 'big');
  assert.equal((await worker.fetch(post('not json'), E)).status, 400);
  assert.equal((await worker.fetch(post(body(), { 'content-type': 'text/plain' }), E)).status, 415);
  assert.ok((await worker.fetch(new Request('https://stats.example.workers.dev/v1/feedback'), E)).status >= 400, 'a GET is never taken');
  assert.equal(rows(E.DB).length, 0);
  assert.equal(check(body({ win: undefined })), null, 'Windows\' version may be left out');
  assert.ok(zipBytes(Buffer.from([0x50, 0x4b, 5, 6, ...Array(18).fill(0)]).toString('base64')), 'an empty .zip is a .zip');
});

test('feedback: over the per-IP limit nothing is read or kept (429 busy)', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(post(body()), { DB, RL_APP: limiter(false) });
  assert.equal(r.status, 429);
  assert.equal(await err(r), 'busy');
  assert.equal(rows(DB).length, 0);
});

test('feedback: FEEDBACK_PER_ID a day from one install, then 429 limit until the next UTC day; another install still gets in', async () => {
  const DB = fakeD1();
  const now = Date.parse('2026-12-06T12:00:00Z');
  const send = (b, t = now) => feedbackRoute(post(b), { DB }, { now: t });
  for (let i = 0; i < FEEDBACK_PER_ID; i++) assert.equal((await send(body())).status, 204);
  const r = await send(body());
  assert.equal(r.status, 429);
  assert.equal(await err(r), 'limit');
  assert.ok(Number(r.headers.get('retry-after')) <= 12 * 3600, 'until midnight UTC');
  assert.equal((await send(body({ id: ID(2) }))).status, 204);
  assert.equal((await send(body(), now + 864e5)).status, 204, 'the next day');
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM feedback_ids WHERE day < ?').get('2026-12-07').n, 0, 'yesterday\'s marks are gone');
});

test('feedback: FEEDBACK_CAP a day from everyone and FEEDBACK_ZIPS of them with a .zip, stopped inside the database', async () => {
  const DB = fakeD1();
  const now = Date.parse('2026-12-06T12:00:00Z');
  const send = (b) => feedbackRoute(post(b), { DB }, { now });
  let n = 0;
  for (let i = 0; i < FEEDBACK_ZIPS; i++) assert.equal((await send(body({ id: ID(100 + n++), zip: zip() }))).status, 204);
  const z = await send(body({ id: ID(100 + n++), zip: zip() }));
  assert.equal(z.status, 429);
  assert.equal(await err(z), 'full');
  // without a .zip there is still room
  while (rows(DB).length < FEEDBACK_CAP) assert.equal((await send(body({ id: ID(100 + n++) }))).status, 204);
  const r = await send(body({ id: ID(100 + n++) }));
  assert.equal(r.status, 429);
  assert.equal(await err(r), 'full');
  assert.equal(rows(DB).length, FEEDBACK_CAP);
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM feedback WHERE zip_size > 0").get().n, FEEDBACK_ZIPS);
});

test('feedback: the .zip files kept never pass FEEDBACK_STORE; deleting the old ones gives the room back', async () => {
  const DB = fakeD1();
  const now = Date.parse('2026-12-06T12:00:00Z');
  for (const s of FEEDBACK_DDL) DB.raw.exec(s);
  // an old report 31 days ago that holds almost all the room
  DB.raw.prepare("INSERT INTO feedback (day, ts, app, kind, win, text, zip, zip_size) VALUES ('2026-11-05', 0, '1.2.0', 'problem', '', 'old one, long enough', NULL, ?)").run(FEEDBACK_STORE - 100);
  assert.equal((await feedbackStore(DB)).bytes, FEEDBACK_STORE - 100);
  const later = await feedbackRoute(post(body({ zip: zip(5000) })), { DB }, { now: Date.parse('2026-12-04T12:00:00Z') });
  assert.equal(later.status, 429, 'within 30 days the old one stays and there is no room');
  assert.equal(await err(later), 'full');
  // 30 days on, the old one goes in the same request and the new one fits
  assert.equal((await feedbackRoute(post(body({ zip: zip(5000) })), { DB }, { now })).status, 204);
  assert.equal((await feedbackStore(DB)).bytes, 5000);
  assert.equal(rows(DB).length, 1);
});

test('feedback: the daily cron deletes reports older than 30 days, also with none new', async () => {
  const DB = fakeD1();
  const now = Date.parse('2026-12-06T12:00:00Z');
  assert.equal(await pruneFeedback(DB, now), 0, 'nothing before the first made the table');
  // the newer first: each report also deletes the ones over 30 days before its own day
  assert.equal((await feedbackRoute(post(body()), { DB }, { now: now - 2 * 864e5 })).status, 204);
  assert.equal((await feedbackRoute(post(body({ zip: zip(800) })), { DB }, { now: now - 40 * 864e5 })).status, 204);
  assert.equal(await pruneFeedback(DB, now), 1);
  assert.equal(rows(DB).length, 1);
  assert.equal((await feedbackStore(DB)).bytes, 0, 'its bytes are given back');
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM feedback_ids').get().n, 0);
  assert.equal(FEEDBACK_KEEP_DAYS, 30);
});

test('feedback: the maintainer\'s page escapes every character, links each .zip as a download and has no script', async () => {
  const now = Date.parse('2026-12-06T12:00:00Z');
  const html = feedbackPage([
    { id: 7, day: '2026-12-06', ts: now, app: '1.2.0', kind: 'problem', win: '10.0.26100', text: '<script>alert(1)</script> "x"', zip_size: 412_000 },
    { id: 8, day: '2026-12-06', ts: now, app: '1.2.0', kind: 'idea', win: '', text: '<img src=x onerror=alert(1)>', zip_size: 0 }], now, { bytes: 412_000, cap: FEEDBACK_STORE });
  assert.ok(!/<script|<img/i.test(html));
  assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;/);
  assert.match(html, /href="\/feedback\/zip\?id=7" download/);
  assert.match(html, /sem \.zip/);
  assert.match(feedbackPage([], now), /Nada recebido/);
  const dash = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.match(dash, /'content-disposition': `attachment;/, 'the .zip is always a download');
  assert.match(dash, /await pruneFeedback\(env\.DB, now\)/, 'the daily cron deletes the old ones');
  // the same statements in schema.sql, the migration and the code
  const schema = readFileSync(new URL('../schema.sql', import.meta.url), 'utf8');
  const mig = readFileSync(new URL('../migrations/0011-feedback.sql', import.meta.url), 'utf8');
  for (const s of FEEDBACK_DDL.filter((x) => !x.startsWith('CREATE TABLE IF NOT EXISTS budget '))) {
    assert.ok(schema.includes(s + ';') && mig.includes(s + ';'), s.slice(0, 60));
  }
});
