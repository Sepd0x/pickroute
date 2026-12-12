// 1.2.0: the app sends, once per install, the first steps after the first start with the band of time since it (firstprot_,
// firstip_, firstacc_) and the returns on the 2nd day and on the 7th or later (back_d2, back_d7). The Worker takes only those bands,
// keeps them as any counter (no table of their own, no migration) and the Dados page's funnel adds them up with no join of an
// install's days.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import { counterOk, contract } from '../src/index.js';
import { summary } from '../src/api.js';
import { ASSETS } from '../src/assets.js';

const NOW = Date.parse('2026-12-05T15:00:00Z');
const F0 = { version: 'all', country: 'all', mode: 'all', link: 'all' };
const ID = (n) => n.toString(16).padStart(32, '0');
const ago = (n) => new Date(NOW - n * 864e5).toISOString().slice(0, 10);
const sum = async (DB, period) => JSON.parse(JSON.stringify(await summary(DB, { period, f: F0, dev: false, now: NOW })));
const FIRST = ['lt10', '10_60', '1_24h', '1_7d', 'gt7d'];

function seeder(DB) {
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, '1.2.0', 'none', 15, 0, 'PT', 'game')");
  const cnt = DB.raw.prepare('INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, ?, ?, 0)');
  return (d, id, c = {}) => {
    ping.run(ago(d), NOW - d * 864e5 - 3600_000, ID(id));
    for (const [k, n] of Object.entries({ id_install: 1, app_start: 1, age_0: 1, ...c })) cnt.run(ago(d), ID(id), k, n);
  };
}

test('first steps: the contract has the bands, the same as the app (tests/FunilEstrelaTests.cs reads them there)', () => {
  for (const fam of ['firstprot', 'firstip', 'firstacc']) {
    assert.deepEqual(contract.bands[fam], FIRST, fam);
    for (const b of FIRST) assert.ok(counterOk(`${fam}_${b}`), `${fam}_${b}`);
    for (const bad of [`${fam}_5`, `${fam}_lt5`, `${fam}_`, `${fam}_2026_12_05`]) assert.ok(!counterOk(bad), bad);
  }
  assert.deepEqual(contract.bands.back, ['d2', 'd7']);
  assert.ok(counterOk('back_d2') && counterOk('back_d7'));
  for (const bad of ['back_d3', 'back_d1', 'back_12', 'back_']) assert.ok(!counterOk(bad), bad);
});

test('first steps: a report with them is taken and kept as counters, with nothing new beside them', async () => {
  const { default: worker } = await import('../src/index.js');
  const DB = fakeD1();
  const env = { DB };
  const body = { v: 1, id: ID(77), app: '1.2.0', os: '10.0.26100.0', mode: 'game', link: 'usb', minutes: 3, dev: false,
    counts: { app_start: 1, firstprot_lt10: 1, firstip_10_60: 1, back_d2: 1 } };
  const r = await worker.fetch(new Request('https://stats.example/v1', { method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.7' }, body: JSON.stringify(body) }), env, { waitUntil() {} });
  assert.ok(r.status < 300, String(r.status));
  const rows = DB.raw.prepare('SELECT name, n FROM counts ORDER BY name').all();
  const names = rows.map((x) => x.name);
  for (const n of ['firstprot_lt10', 'firstip_10_60', 'back_d2']) assert.ok(names.includes(n), n);
  const tables = DB.raw.prepare("SELECT name FROM sqlite_master WHERE type = 'table'").all().map((x) => x.name);
  // (^|_)back: a table of returns, not feedback (the Report a problem form's tables); first_days: the count of first starts with no ID
  // (GET /v1/first, src/latest.js), which no report writes to
  assert.ok(!tables.some((t) => t !== 'first_days' && /first|funnel|(^|_)back/.test(t)), tables.join(','));
  assert.equal(DB.raw.prepare('SELECT COUNT(*) AS n FROM first_days').get().n, 0, 'a report never counts a first start');
});

test('first steps: the summary adds them up, and the returns', async () => {
  const DB = fakeD1(), r = seeder(DB);
  r(6, 1, { first_start: 1, tr_lt2: 1, firstprot_lt10: 1, firstip_10_60: 1 });
  r(5, 1, { back_d2: 1, firstacc_1_24h: 1 });
  r(5, 2, { first_start: 1, firstprot_1_24h: 1 });
  r(4, 2, { back_d2: 1 });
  r(3, 3, { first_start: 1 });
  r(1, 1, { back_d7: 1 });
  const S = await sum(DB, 7);
  const F = S.firsts;
  assert.equal(F.starts, 3);
  assert.deepEqual(F.steps.map((s) => [s.id, s.n]), [['regions', 1], ['protected', 2], ['ip', 1], ['account', 1]]);
  assert.deepEqual(F.steps[1].when.map((x) => x.n), [1, 0, 1, 0, 0]);
  assert.deepEqual(F.steps[1].when.map((x) => x.band), ['<10 min', '10-60 min', '1-24 h', '1-7 dias', '>7 dias']);
  assert.equal(F.back2, 2);
  assert.equal(F.back7, 1);
});

test('first steps: with none sent yet the block is all zeros, not missing', async () => {
  const DB = fakeD1(), r = seeder(DB);
  r(2, 1, { first_start: 1 });
  const F = (await sum(DB, 7)).firsts;
  assert.equal(F.starts, 1);
  assert.ok(F.steps.every((s) => s.n === 0) && F.back2 === 0 && F.back7 === 0);
});

test('first steps: the Dados page draws the block, and it is packed', () => {
  const src = readFileSync(new URL('../dashboard/v4/app.js', import.meta.url), 'utf8');
  assert.match(src, /\$\{firstsBox\(R\)\}/);
  assert.match(src, /function firstsBox\(R\)/);
  for (const t of ['1.ª região bloqueada', '1.ª vez Protected', '1.º Change IP com IP novo', '1.ª troca de conta', 'Voltou no 2.º dia', 'Voltou ao 7.º dia ou depois'])
    assert.ok(src.includes(t), t);
  assert.equal(ASSETS['v4/app.js'].body, src.replace(/\r\n/g, '\n'), 'assets.js made again (node tools/dashboard-assets.mjs)');
});
