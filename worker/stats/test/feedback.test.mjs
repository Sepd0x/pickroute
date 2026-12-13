// 1.2.0 (src/feedback.js): what people send from the app's form (POST /v1/feedback): a problem or an idea, and the .zip of Save bug
// report when ticked. Kept with no install ID, no IP and no country, only its hour; behind the per-IP limit of the app's side routes,
// FEEDBACK_PER_ID a day per install, FEEDBACK_CAP a day, FEEDBACK_ZIPS .zip files a day and FEEDBACK_STORE bytes kept, each stopped
// inside the database; 30 days at most. The maintainer's page (/feedback on the dashboard Worker) escapes every character.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import { makeZip, APP_FILES } from './zip.mjs';
import worker from '../src/index.js';
import {
  FEEDBACK_TEXTS, FEEDBACK_ZIPS, FEEDBACK_PER_ID, FEEDBACK_ZIP, FEEDBACK_BODY, FEEDBACK_TEXT, FEEDBACK_STORE, FEEDBACK_KEEP_DAYS, FEEDBACK_DDL,
  FEEDBACK_DAY_KB, FEEDBACK_IP_BITS, FEEDBACK_WRITES,
  check, zipBytes, idHash, ipMark, feedbackRoute, listFeedback, feedbackZip, feedbackStore, feedbackPage, pruneFeedback,
} from '../src/feedback.js';

const ID = (n) => n.toString(16).padStart(32, '0');
/** A .zip of <size> bytes with the app's first file (now.txt) filled to it (22: an empty .zip). Too big ones are only filler. */
const zip = (size = 1000) => {
  if (size > FEEDBACK_ZIP) { const b = Buffer.alloc(size, 7); b.set([0x50, 0x4b, 3, 4]); return b.toString('base64'); }
  return makeZip([['now.txt', '']], size).toString('base64');
};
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
  assert.deepEqual(E.DB.raw.prepare('SELECT h FROM feedback_ids ORDER BY length(h) DESC').all().map((x) => x.h),
    [await idHash(today(), ID(1)), await ipMark(today(), '203.0.113.9')], 'the install\'s mark and the sender address\'s, nothing else');
  const otherDay = new Date(Date.now() + 86_400_000).toISOString().slice(0, 10);
  assert.notEqual(await idHash(otherDay, ID(1)), await idHash(today(), ID(1)), 'another day, another mark');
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

test('feedback: FEEDBACK_ZIPS a day with a .zip and FEEDBACK_TEXTS without, each its own cap, stopped inside the database', async () => {
  const DB = fakeD1();
  const now = Date.parse('2026-12-06T12:00:00Z');
  const send = (b) => feedbackRoute(post(b), { DB }, { now });
  let n = 0;
  for (let i = 0; i < FEEDBACK_ZIPS; i++) assert.equal((await send(body({ id: ID(100 + n++), zip: zip() }))).status, 204);
  const z = await send(body({ id: ID(100 + n++), zip: zip() }));
  assert.equal(z.status, 429);
  assert.equal(await err(z), 'full');
  // without a .zip there is still room, all of its own
  while (rows(DB).length < FEEDBACK_ZIPS + FEEDBACK_TEXTS) assert.equal((await send(body({ id: ID(100 + n++) }))).status, 204);
  const r = await send(body({ id: ID(100 + n++) }));
  assert.equal(r.status, 429);
  assert.equal(await err(r), 'full');
  assert.equal(rows(DB).length, FEEDBACK_ZIPS + FEEDBACK_TEXTS);
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM feedback WHERE zip_size > 0").get().n, FEEDBACK_ZIPS);
  assert.equal(DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get('2026-12-06:fbtext').rows, FEEDBACK_TEXTS, 'the refused one counted nothing');
  assert.ok(FEEDBACK_TEXTS > FEEDBACK_ZIPS);
});

test('feedback: the largest .zip is decoded once, kept byte for byte, and the whole reading fits the CPU of a request', async (t) => {
  // the files of Save bug report, the first one's bytes filled to the largest size (1.2.1: the server reads the .zip's directory)
  const raw = makeZip(APP_FILES.map((n) => [n, 'a line of ' + n]), FEEDBACK_ZIP);
  const data = 30 + APP_FILES[0].length;
  for (let i = data; i < data + 900_000; i++) raw[i] = (i * 31 + (i >> 8)) & 255;
  const b = body({ text: 'ã'.repeat(FEEDBACK_TEXT), zip: raw.toString('base64') });
  const text = JSON.stringify(b);
  assert.ok(Buffer.byteLength(text) <= FEEDBACK_BODY, 'the largest report fits the body');
  const E = env();
  assert.equal((await worker.fetch(post(text), E)).status, 204);
  const [row] = await listFeedback(E.DB);
  assert.equal(row.zip_size, FEEDBACK_ZIP);
  assert.ok(Buffer.from(await feedbackZip(E.DB, row.id)).equals(raw), 'the same bytes');
  // check gives the bytes it decoded, and the route uses those: zipBytes is called in one place
  const got = {};
  assert.equal(check(b, got), null);
  assert.ok(Buffer.from(got.zip).equals(raw));
  const src = readFileSync(new URL('../src/feedback.js', import.meta.url), 'utf8');
  assert.equal(src.split('zipBytes(').length - 1, 2, 'its definition and the one call in check');
  assert.ok(!/B64\.test|\.test\(b64\)/.test(src), 'no regular expression over the base64');
  // What the Worker does with the body before the database: bytes to text, JSON, the checks and the .zip's bytes
  const bytes = new TextEncoder().encode(text);
  const once = () => { const o = {}; const why = check(JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(bytes)), o); return why || o.zip.length; };
  // The least any reading of the same bytes takes on this machine: text, JSON and Node's own base64 decoder, nothing of ours.
  // Timed in turns with the Worker's reading, so a busy machine slows both alike; the median of 31 leaves out a stray pause.
  const bare = () => Buffer.from(JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(bytes)).zip, 'base64').length;
  for (let i = 0; i < 10; i++) { once(); bare(); }
  const times = [], base = [];
  for (let i = 0; i < 31; i++) {
    let a = performance.now(); assert.equal(once(), FEEDBACK_ZIP); times.push(performance.now() - a);
    a = performance.now(); assert.equal(bare(), FEEDBACK_ZIP); base.push(performance.now() - a);
  }
  times.sort((x, y) => x - y); base.sort((x, y) => x - y);
  const ratio = times[15] / base[15];
  t.diagnostic(`a ${FEEDBACK_ZIP} byte .zip: median ${times[15].toFixed(2)} ms, slowest ${times[30].toFixed(2)} ms, ${ratio.toFixed(2)} times the bare reading (${base[15].toFixed(2)} ms) (${typeof Uint8Array.fromBase64 === 'function' ? 'fromBase64' : 'atob'})`);
  // On any machine: about 2 times the bare reading; a regular expression over the base64, twice, made it 3.5 times
  assert.ok(ratio < 3, `${ratio.toFixed(2)} times the bare reading (median ${times[15].toFixed(2)} ms against ${base[15].toFixed(2)} ms)`);
  // And a loose bound in milliseconds (other tests run beside this one), on the fastest run: 10 ms here, where it takes about
  // 2.5 ms; GitHub's Windows runner is several times slower (its fastest was 13 ms once), so 30 ms there
  const limit = process.env.GITHUB_ACTIONS === 'true' ? 30 : 10;
  assert.ok(times[0] < limit, `fastest ${times[0].toFixed(2)} ms (limit ${limit} ms)`);
  // a byte over is refused before anything is kept
  const over = Buffer.alloc(FEEDBACK_ZIP + 1, 7); over.set([0x50, 0x4b, 3, 4]);
  assert.equal(check(body({ zip: over.toString('base64') }), got), 'big');
  assert.equal(got.zip, null);
});

test('feedback: base64 with spaces, without its padding or with other characters is not a .zip, with either decoder', () => {
  const good = Buffer.from([0x50, 0x4b, 5, 6, ...Array(19).fill(1)]);   // 23 bytes: one '=' of padding
  const b64 = good.toString('base64');
  const fast = Uint8Array.fromBase64;
  for (const mode of fast ? ['fromBase64', 'atob'] : ['atob']) {
    if (mode === 'atob' && fast) delete Uint8Array.fromBase64;
    try {
      assert.deepEqual(Buffer.from(zipBytes(b64)), good, mode);
      assert.ok(zipBytes(Buffer.from([...good, 2]).toString('base64')), mode + ': no padding needed at 24 bytes');
      for (const [what, bad] of [['a space', b64.slice(0, 8) + ' ' + b64.slice(8) + 'AAA'], ['spaces for a group', b64.slice(0, 8) + '    ' + b64.slice(8)],
        ['a line break', b64.slice(0, 8) + '\n' + b64.slice(8, -1)], ['no padding', b64.slice(0, -1)], ['padding in the middle', b64.slice(0, 8) + 'AA==' + b64.slice(8)],
        ['another alphabet', b64.slice(0, 8) + '-_-_' + b64.slice(8)], ['a letter outside it', b64.slice(0, 8) + 'ãAA' + b64.slice(8)], ['only padding', '===='], ['empty', ''],
        ['not a string', 7], ['too short', 'UEs='], ['another file', Buffer.from('MZ' + 'x'.repeat(40)).toString('base64')]]) {
        assert.equal(zipBytes(bad), null, `${mode}: ${what}`);
      }
    } finally { if (fast) Uint8Array.fromBase64 = fast; }
  }
});

test('feedback: FEEDBACK_PER_ID a day from one sender address whatever ID it sends, kept only as a short hash with the day', async () => {
  const DB = fakeD1();
  const now = Date.parse('2026-12-06T12:00:00Z');
  const E = { DB, RL_APP: limiter(true) };
  const at = async (t, f) => { const real = Date.now; Date.now = () => t; try { return await f(); } finally { Date.now = real; } };
  const send = (n, ip, t = now) => at(t, () => worker.fetch(post(body({ id: ID(n) }), { 'cf-connecting-ip': ip }), E));
  let n = 500;
  for (let i = 0; i < FEEDBACK_PER_ID; i++) assert.equal((await send(n++, '198.51.100.20')).status, 204);
  const r = await send(n++, '198.51.100.20');
  assert.equal(r.status, 429, 'a new ID each time doesn\'t get past it');
  assert.equal(await err(r), 'limit');
  assert.equal(rows(DB).length, FEEDBACK_PER_ID, 'and nothing of the refused one is kept');
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM feedback_ids').get().n, FEEDBACK_PER_ID + 1, 'nor its ID\'s mark');
  assert.equal((await send(n++, '198.51.100.21')).status, 204, 'another address still gets in');
  // an IPv6 sender holds a whole /48 (a home line has many /64s): every address in it is one sender
  for (let i = 0; i < FEEDBACK_PER_ID; i++) assert.equal((await send(n++, `2001:db8:1:2::${i + 1}`)).status, 204);
  assert.equal(await err(await send(n++, '2001:db8:1:2:aaaa:bbbb:cccc:dddd')), 'limit');
  assert.equal(await err(await send(n++, '2001:db8:1:3::1')), 'limit', 'another /64 of the same line');
  assert.equal((await send(n++, '2001:db8:2:3::1')).status, 204);
  assert.equal((await send(n++, '198.51.100.20', now + 864e5)).status, 204, 'the next day');
  // what is kept of the address: 'ip' and FEEDBACK_IP_BITS bits of a hash, another one each day; never the address
  const mark = await ipMark('2026-12-06', '198.51.100.20');
  assert.match(mark, /^ip[0-9a-f]{4}$/);
  assert.equal(FEEDBACK_IP_BITS, 16);
  assert.notEqual(await ipMark('2026-12-07', '198.51.100.20'), mark);
  const kept = JSON.stringify([DB.raw.prepare('SELECT * FROM feedback').all(), DB.raw.prepare('SELECT * FROM feedback_ids').all(), DB.raw.prepare('SELECT * FROM budget').all()]);
  assert.ok(!/198\.51\.100|2001:db8/.test(kept));
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM feedback_ids WHERE day < '2026-12-07'").get().n, 0, 'yesterday\'s marks are gone');
  // without an address (never from Cloudflare) only the install's count is kept
  assert.equal((await feedbackRoute(post(body({ id: ID(n++) })), { DB: fakeD1() }, { now })).status, 204);
});

test('feedback: FEEDBACK_DAY_KB of .zip files a day from everyone, so a day at its cap every day never fills FEEDBACK_STORE', async () => {
  assert.ok(FEEDBACK_DAY_KB * 1024 * (FEEDBACK_KEEP_DAYS + 1) <= FEEDBACK_STORE, 'every day kept at its cap fits');
  assert.ok(FEEDBACK_DAY_KB * 1024 >= 3 * FEEDBACK_ZIP, 'a few of the largest still fit a day');
  assert.ok(FEEDBACK_DAY_KB <= 40000, 'under the cap every budget row has');
  const DB = fakeD1();
  const now = Date.parse('2026-12-06T12:00:00Z');
  let n = 900;
  const send = (size, t = now) => feedbackRoute(post(body({ id: ID(n++), ...(size ? { zip: zip(size) } : {}) })), { DB }, { now: t });
  const full = Math.floor(FEEDBACK_DAY_KB * 1024 / FEEDBACK_ZIP);
  for (let i = 0; i < full; i++) assert.equal((await send(FEEDBACK_ZIP)).status, 204);
  assert.ok(full < FEEDBACK_ZIPS, 'the bytes close before the count of .zip files does');
  const r = await send(FEEDBACK_ZIP);
  assert.equal(r.status, 429);
  assert.equal(await err(r), 'full');
  assert.ok(Number(r.headers.get('retry-after')) <= 12 * 3600, 'until midnight UTC');
  const used = () => DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get('2026-12-06:fbkb').rows;
  assert.equal(used(), full * Math.ceil(FEEDBACK_ZIP / 1024), 'the refused one counted nothing');
  assert.equal((await send(0)).status, 204, 'a report without a .zip still gets in');
  const left = (FEEDBACK_DAY_KB - used()) * 1024;
  assert.equal((await send(left)).status, 204, 'and a .zip that fits what is left');
  assert.equal(await err(await send(22)), 'full', 'then not one more byte');
  assert.equal((await send(FEEDBACK_ZIP, now + 864e5)).status, 204, 'the next day');
  assert.equal((await feedbackStore(DB)).bytes, full * FEEDBACK_ZIP + left + FEEDBACK_ZIP);
  assert.equal(FEEDBACK_WRITES, 10);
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
  // the only image is the dashboard's own logo in the top bar (src/tabs.js)
  assert.ok(!/<script|<img(?! class="mark" src="\/d\/logo\.svg")/i.test(html));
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
