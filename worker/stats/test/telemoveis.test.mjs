// 1.2.0: "Did it work with your phone?" The app asks it once per phone and connection type, only with usage stats on, and sends the
// answer to POST /v1/phone with no ID and no country. GET /v1/phones is the public list (only models with minReports answers or more),
// and the Dados page shows every answer of the period.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import ingest, { contract, phoneRow, PHONES_TABLE } from '../src/index.js';
import { summary, LABELS } from '../src/api.js';
import { prune } from '../src/dashboard.js';
import { PHONE_DAYS } from '../src/retain.js';
import { ASSETS } from '../src/assets.js';

const F0 = { version: 'all', country: 'all', mode: 'all', link: 'all' };
const ID = (n) => n.toString(16).padStart(32, '0');
const today = () => new Date().toISOString().slice(0, 10);
const good = (over = {}) => ({ v: 1, app: '1.2.0', brand: 'samsung', model: 'SM-S918B', os: 'android', osv: '14', link: 'usb', ok: true, dev: false, ...over });
const post = (body, { type = 'application/json', headers = {}, cf = { country: 'PT' } } = {}) => {
  const r = new Request('https://stats.example.workers.dev/v1/phone', { method: 'POST', headers: { 'content-type': type, ...headers }, body: typeof body === 'string' ? body : JSON.stringify(body) });
  Object.defineProperty(r, 'cf', { value: cf });
  return r;
};
const send = async (DB, body, opt, env = {}) => (await ingest.fetch(post(body, opt), { DB, ...env })).status;
const list = (env, method = 'GET', headers = {}) => ingest.fetch(new Request('https://stats.example.workers.dev/v1/phones', { method, headers }), env);
const rows = (DB) => DB.raw.prepare('SELECT * FROM phones ORDER BY brand, model, link, ok').all();
const limiter = (ok) => ({ limit: async () => ({ success: ok }) });

test('phones: the contract block is the one the Worker reads, and the dashboard has a label for every step', () => {
  const P = contract.phone;
  assert.deepEqual(P.os, ['android', 'ios']);
  assert.deepEqual(P.links, ['usb', 'hotspot', 'iphone_usb']);
  assert.equal(P.minReports, 3);
  assert.equal(P.bodyBytes, 1024);
  assert.deepEqual(P.steps, [...contract.setup.filter((s) => s !== 'done'), 'hotspot', 'done']);
  assert.deepEqual(Object.keys(LABELS.phoneSteps), P.steps);
  // every value of the contract is taken, and one next to it is not
  for (const os of P.os) for (const link of P.links) {
    const fits = !((link === 'iphone_usb' && os !== 'ios') || (link === 'usb' && os === 'ios'));
    const b = good({ os, link, model: os === 'ios' ? 'iPhone' : 'Pixel 8', osv: os === 'ios' ? '17' : '14' });
    assert.equal(!!phoneRow(b), fits, `${os} ${link}`);
  }
  for (const step of P.steps) assert.ok(phoneRow(good({ ok: false, step })), step);
  assert.equal(phoneRow(good({ ok: false, step: 'made_up' })), null);
  assert.equal(phoneRow(good({ os: 'windows' })), null);
  assert.equal(phoneRow(good({ link: 'wifi' })), null);
});

test('phones: a good answer is counted, the same one again adds 1, and the answer is 204', async () => {
  const DB = fakeD1();
  assert.equal(await send(DB, good()), 204);
  assert.equal(await send(DB, good()), 204);
  const r = rows(DB);
  assert.equal(r.length, 1);
  assert.deepEqual({ ...r[0] }, { day: today(), brand: 'samsung', model: 'SM-S918B', os: 'android', osv: '14', link: 'usb', ok: 1, step: '', dev: 0, n: 2 });
  // the brand is kept in lower case, and what isn't known is ''
  assert.equal(await send(DB, good({ brand: 'Xiaomi', model: null, osv: undefined, ok: false, step: null, link: 'hotspot' })), 204);
  assert.deepEqual({ ...rows(DB).find((x) => x.brand === 'xiaomi') }, { day: today(), brand: 'xiaomi', model: '', os: 'android', osv: '', link: 'hotspot', ok: 0, step: '', dev: 0, n: 1 });
  // an iPhone, its own link, with or without "iPhone" as the model
  assert.equal(await send(DB, good({ brand: 'apple', model: 'iPhone', os: 'ios', osv: '17', link: 'iphone_usb', ok: false, step: 'unauthorized' })), 204);
  assert.equal(await send(DB, good({ brand: 'apple', model: null, os: 'ios', osv: '18', link: 'hotspot' })), 204);
  assert.equal(DB.raw.prepare("SELECT COUNT(*) AS n FROM phones WHERE os = 'ios'").get().n, 2);
  // the day's budget pays for it, in the share of requests with no ID
  assert.ok(DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(`${today()}:new`).rows > 0);
});

test('phones: wrong content type, a body too big and bad fields are refused and write nothing', async () => {
  const DB = fakeD1();
  assert.equal(await send(DB, good(), { type: 'text/plain' }), 415);
  assert.equal(await send(DB, JSON.stringify({ ...good(), pad: 'x'.repeat(1100) })), 413);
  const big = new ReadableStream({ start(c) { for (let i = 0; i < 4; i++) c.enqueue(new Uint8Array(512).fill(32)); c.close(); } });
  assert.equal((await ingest.fetch(new Request('https://x/v1/phone', { method: 'POST', headers: { 'content-type': 'application/json' }, body: big, duplex: 'half' }), { DB })).status, 413);
  const bad = [
    'nope', '[]', 'null', JSON.stringify({ ...good(), v: 2 }), JSON.stringify({ ...good(), app: '1.2<x>' }),
    good({ brand: undefined }), good({ brand: '' }), good({ brand: '-samsung' }), good({ brand: 'a'.repeat(21) }), good({ brand: 'sam/sung' }), good({ brand: 7 }),
    good({ model: '' }), good({ model: 'SM<script>' }), good({ model: 'x'.repeat(41) }), good({ model: 12 }), good({ model: ' SM-S918B' }),
    good({ os: 'windows' }), good({ os: undefined }), good({ os: 'Android' }),
    good({ osv: '3' }), good({ osv: '41' }), good({ osv: '14.1' }), good({ osv: 14 }), good({ os: 'ios', link: 'hotspot', model: null, osv: '11' }),
    good({ link: 'wifi' }), good({ link: undefined }),
    good({ ok: 'yes' }), good({ ok: undefined }), good({ ok: 1 }),
    // a yes never has a step, a no only one of the contract's
    good({ ok: true, step: 'nousb' }), good({ ok: false, step: 'made_up' }), good({ ok: false, step: 3 }),
    // an iPhone is only "iPhone" and never on the Android USB link; iphone_usb is only for an iPhone
    good({ os: 'ios', model: 'iPhone 15 Pro', link: 'hotspot', osv: '17' }), good({ os: 'ios', model: 'iPhone', link: 'usb', osv: '17' }),
    good({ os: 'android', link: 'iphone_usb' }),
  ];
  for (const b of bad) assert.equal(await send(DB, b), 400, typeof b === 'string' ? b.slice(0, 40) : JSON.stringify(b));
  assert.equal(rows(DB).length, 0);
});

test('phones: an id field is never read or kept, nor the country, nor the IP', async () => {
  const DB = fakeD1();
  const id = ID(0xabcdef12345);
  assert.equal(await send(DB, { ...good(), id, country: 'FR', name: 'someone' }, { headers: { 'cf-connecting-ip': '203.0.113.9', 'cf-ipcountry': 'BR' }, cf: { country: 'BR' } }), 204);
  const cols = DB.raw.prepare('PRAGMA table_info(phones)').all().map((c) => c.name);
  assert.deepEqual(cols, ['day', 'brand', 'model', 'os', 'osv', 'link', 'ok', 'step', 'dev', 'n']);
  const dump = JSON.stringify(DB.raw.prepare('SELECT * FROM phones').all());
  for (const s of [id, 'FR', 'BR', 'someone', '203.0.113.9']) assert.ok(!dump.includes(s), s);
});

test('phones: over the per-IP limit the answer is the same as the other routes (429), and nothing is written', async () => {
  const DB = fakeD1();
  const h = { headers: { 'cf-connecting-ip': '203.0.113.9' } };
  const over = await ingest.fetch(post(good(), h), { DB, RL_APP: limiter(false) });
  const env = await ingest.fetch(new Request('https://stats.example.workers.dev/v1/env', post({ v: 1, app: '1.2.0', lang: 'pt' }, h)), { DB, RL_APP: limiter(false) });
  assert.equal(over.status, 429);
  assert.equal(over.status, env.status);
  assert.equal(over.headers.get('retry-after'), env.headers.get('retry-after'));
  assert.equal(await send(DB, good(), h, { RL_APP: limiter(true), RL_NET: limiter(false) }), 429, 'the network limit too');
  assert.equal(rows(DB).length, 0);
  assert.equal(await send(DB, good(), h, { RL_APP: limiter(true), RL_NET: limiter(true) }), 204);
});

test('phones: the daily budget stops it like the environment report', async () => {
  const DB = fakeD1();
  DB.raw.prepare('INSERT INTO budget (day, rows) VALUES (?, ?)').run(today(), 39999);
  assert.equal(await send(DB, good()), 429);
  assert.equal(rows(DB).length, 0);
});

test('phones: a database without the table gets it on the first answer (the same text as schema.sql and the migration)', async () => {
  const flat = (s) => s.replace(/\s+/g, ' ');
  assert.ok(flat(readFileSync(new URL('../schema.sql', import.meta.url), 'utf8')).includes(PHONES_TABLE + ';'));
  assert.ok(flat(readFileSync(new URL('../migrations/0010-phones.sql', import.meta.url), 'utf8')).includes(PHONES_TABLE + ';'));
  const DB = fakeD1();
  DB.raw.exec('DROP TABLE phones');
  assert.equal(await send(DB, good()), 204);
  assert.equal(rows(DB).length, 1);
});

/** Answers written straight into the table (n each), on day `ago` days back. */
function seed(DB, list) {
  const st = DB.raw.prepare('INSERT INTO phones (day, brand, model, os, osv, link, ok, step, dev, n) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)');
  for (const [ago, brand, model, os, osv, link, ok, step, dev, n] of list)
    st.run(new Date(Date.now() - ago * 864e5).toISOString().slice(0, 10), brand, model, os, osv, link, ok, step, dev, n);
}

test('phones: the public list has only the models with 3 answers or more, never the unknown model or a dev row, and its total', async () => {
  const DB = fakeD1();
  seed(DB, [
    [0, 'samsung', 'SM-S918B', 'android', '14', 'usb', 1, '', 0, 4],
    [3, 'samsung', 'SM-S918B', 'android', '14', 'usb', 0, 'nousbdebugging', 0, 1],
    [10, 'samsung', 'SM-S918B', 'android', '15', 'hotspot', 1, '', 0, 1],
    [1, 'google', 'Pixel 8', 'android', '15', 'usb', 1, '', 0, 2],
    [2, 'google', 'Pixel 8', 'android', '15', 'usb', 0, '', 0, 1],
    [0, 'apple', 'iPhone', 'ios', '17', 'iphone_usb', 1, '', 0, 2],
    [0, 'apple', 'iPhone', 'ios', '18', 'hotspot', 0, 'hotspot', 0, 1],
    // two answers only: kept, never listed
    [0, 'xiaomi', 'Redmi Note 12', 'android', '13', 'usb', 1, '', 0, 2],
    // the unknown model, many answers: never listed
    [0, 'motorola', '', 'android', '14', 'usb', 1, '', 0, 9],
    // the developer's own PCs: never listed, however many
    [0, 'oneplus', 'CPH2449', 'android', '14', 'usb', 1, '', 1, 50],
    [0, 'samsung', 'SM-S918B', 'android', '14', 'usb', 1, '', 1, 50],
    // older than the days kept
    [PHONE_DAYS + 5, 'sony', 'XQ-DQ54', 'android', '14', 'usb', 1, '', 0, 9],
  ]);
  const r = await list({ DB });
  assert.equal(r.status, 200);
  assert.match(r.headers.get('content-type'), /^application\/json/);
  assert.equal(r.headers.get('access-control-allow-origin'), '*');
  assert.equal(r.headers.get('cache-control'), 'public, max-age=3600');
  const L = await r.json();
  assert.deepEqual(Object.keys(L), ['v', 'min', 'updated', 'phones', 'total']);
  assert.equal(L.v, 1);
  assert.equal(L.min, contract.phone.minReports);
  assert.equal(L.updated, today());
  assert.deepEqual(L.phones, [
    { brand: 'samsung', model: 'SM-S918B', os: 'android', yes: 5, no: 1, links: { usb: { yes: 4, no: 1 }, hotspot: { yes: 1, no: 0 } } },
    { brand: 'apple', model: 'iPhone', os: 'ios', yes: 2, no: 1, links: { hotspot: { yes: 0, no: 1 }, iphone_usb: { yes: 2, no: 0 } } },
    { brand: 'google', model: 'Pixel 8', os: 'android', yes: 2, no: 1, links: { usb: { yes: 2, no: 1 } } },
  ]);
  assert.deepEqual(L.total, { yes: 9, no: 3 });
  const text = JSON.stringify(L);
  for (const s of ['xiaomi', 'motorola', 'oneplus', 'sony', 'nousbdebugging']) assert.ok(!text.includes(s), s);
  // HEAD: the same headers, no body; other methods are refused
  const h = await list({ DB }, 'HEAD');
  assert.equal(h.status, 200);
  assert.equal(await h.text(), '');
  assert.equal((await list({ DB }, 'POST')).status, 405);
  assert.equal((await list({ DB }, 'DELETE')).status, 405);
});

test('phones: the public list is kept an hour (a new answer shows later), and is empty before any answer', async () => {
  const DB = fakeD1();
  const empty = await (await list({ DB })).json();
  assert.deepEqual(empty.phones, []);
  assert.deepEqual(empty.total, { yes: 0, no: 0 });
  seed(DB, [[0, 'samsung', 'SM-A546B', 'android', '14', 'usb', 1, '', 0, 5]]);
  assert.deepEqual((await (await list({ DB })).json()).phones, [], 'the same answer for an hour');
  const fresh = fakeD1();
  fresh.raw.exec('DROP TABLE phones');
  assert.deepEqual((await (await list({ DB: fresh })).json()).phones, [], 'no table yet: an empty list, not an error');
});

test('phones: the public list over the per-IP limit is refused like the update check', async () => {
  const DB = fakeD1();
  const r = await list({ DB, RL_LATEST: limiter(false) }, 'GET', { 'cf-connecting-ip': '203.0.113.9' });
  assert.equal(r.status, 429);
  assert.equal(r.headers.get('access-control-allow-origin'), '*');
  assert.equal((await list({ DB, RL_LATEST: limiter(true) }, 'GET', { 'cf-connecting-ip': '203.0.113.9' })).status, 200);
});

test('phones: the daily cron deletes the answers older than PHONE_DAYS and keeps the rest', async () => {
  const DB = fakeD1();
  seed(DB, [[PHONE_DAYS + 2, 'sony', 'XQ-DQ54', 'android', '14', 'usb', 1, '', 0, 9], [PHONE_DAYS - 2, 'samsung', 'SM-S918B', 'android', '14', 'usb', 1, '', 0, 1], [0, 'google', 'Pixel 8', 'android', '15', 'usb', 1, '', 0, 1]]);
  await prune(DB, Date.now());
  assert.deepEqual(rows(DB).map((r) => r.brand), ['google', 'samsung']);
});

test('phones: the dashboard summary has the block for the period, unknown model and models under 3 included, dev apart', async () => {
  const DB = fakeD1();
  seed(DB, [
    [0, 'samsung', 'SM-S918B', 'android', '14', 'usb', 1, '', 0, 4],
    [1, 'samsung', 'SM-S918B', 'android', '14', 'usb', 0, 'nousbdebugging', 0, 1],
    [2, 'xiaomi', 'Redmi Note 12', 'android', '13', 'hotspot', 0, 'tetheroff', 0, 1],
    [2, 'motorola', '', 'android', '', 'usb', 0, '', 0, 2],
    [0, 'apple', 'iPhone', 'ios', '17', 'iphone_usb', 1, '', 0, 1],
    [0, 'apple', 'iPhone', 'ios', '17', 'hotspot', 0, 'hotspot', 0, 1],
    [0, 'oneplus', 'CPH2449', 'android', '14', 'usb', 1, '', 1, 50],
    // before the 7 days
    [20, 'google', 'Pixel 8', 'android', '15', 'usb', 1, '', 0, 7],
  ]);
  const P = JSON.parse(JSON.stringify(await summary(DB, { period: 7, f: F0, dev: false, now: Date.now() }))).phones;
  assert.equal(P.yes, 5);
  assert.equal(P.no, 5);
  assert.equal(P.min, 3);
  assert.deepEqual(P.links, [{ k: 'usb', yes: 4, no: 3 }, { k: 'hotspot', yes: 0, no: 2 }, { k: 'iphone_usb', yes: 1, no: 0 }]);
  assert.deepEqual(P.os, [
    { os: 'android', osv: '14', yes: 4, no: 1 },
    { os: 'android', osv: null, yes: 0, no: 2 },
    { os: 'ios', osv: '17', yes: 1, no: 1 },
    { os: 'android', osv: '13', yes: 0, no: 1 },
  ]);
  assert.deepEqual(P.models, [
    { brand: 'samsung', model: 'SM-S918B', os: 'android', yes: 4, no: 1 },
    { brand: 'apple', model: 'iPhone', os: 'ios', yes: 1, no: 1 },
    { brand: 'motorola', model: '(unknown)', os: 'android', yes: 0, no: 2 },
    { brand: 'xiaomi', model: 'Redmi Note 12', os: 'android', yes: 0, no: 1 },
  ]);
  const steps = Object.fromEntries(P.steps.filter((s) => s.n).map((s) => [s.key, s.n]));
  assert.deepEqual(steps, { nousbdebugging: 1, tetheroff: 1, hotspot: 1 });
  assert.deepEqual(P.steps.map((s) => s.key), contract.phone.steps);
  assert.equal(P.stepUnknown, 2);
  // with ?dev=1 only the developer's own
  const D = JSON.parse(JSON.stringify(await summary(DB, { period: 7, f: F0, dev: true, now: Date.now() }))).phones;
  assert.deepEqual([D.yes, D.no, D.models.map((m) => m.model)], [50, 0, ['CPH2449']]);
  // the 30 days take the older one in
  assert.equal((await summary(DB, { period: 30, f: F0, dev: false, now: Date.now() })).phones.yes, 12);
});

test('phones: the Dados page draws the block, and it is packed', () => {
  const src = readFileSync(new URL('../dashboard/v4/app.js', import.meta.url), 'utf8');
  assert.match(src, /\$\{phonesBox\(R, D\)\}/);
  assert.match(src, /function phonesBox\(R, D\)/);
  for (const t of ['Funcionou com o telemóvel?', 'Por ligação', 'Por sistema', 'Por modelo', 'Onde parou (os não)', '(unknown)', "[['e', 'phones']]"]) assert.ok(src.includes(t), t);
  assert.equal(ASSETS['v4/app.js'].body, src.replace(/\r\n/g, '\n'), 'assets.js made again (node tools/dashboard-assets.mjs)');
});
