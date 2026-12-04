// The network counters: Steam status (ss_), bufferbloat grades through the phone and at home (bbph_, bbhm_) and the one-button
// diagnosis (diag_ and diagk_). Closed families: only their bands come in, and nothing that could carry a number or a text.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import worker, { counterOk, contract } from '../src/index.js';
import { LOAD_MAX } from '../src/load.js';
import { fakeD1 } from './d1.mjs';

test('Steam status, bufferbloat and diagnosis counters are closed families', () => {
  for (const ok of ['ss_ok', 'ss_net', 'ss_cs2down', 'bbph_ap', 'bbph_f', 'bbhm_lim', 'bbhm_none', 'diag_0', 'diag_4p', 'diagk_dns', 'diagk_relays', 'diagk_steamstatus'])
    assert.ok(counterOk(ok), ok);
  for (const bad of ['ss_42ms', 'bbph_a_plus', 'bbph_148', 'bbhm_madrid', 'diag_5', 'diagk_198_51_100_7', 'diagk_made_up'])
    assert.ok(!counterOk(bad), bad);
});

test('the bufferbloat grades are the same through the phone and at home', () => {
  assert.deepEqual(contract.bands.bbph, contract.bands.bbhm);
  assert.deepEqual(contract.bands.bbph, ['ap', 'a', 'b', 'c', 'd', 'f', 'none', 'lim']);
});

test('every Checks row can be a diagnosis line', () => {
  for (const k of contract.checks) assert.ok(contract.bands.diagk.includes(k), k);
});

// The bufferbloat test's load: GET /v1/load/down?bytes=N and POST /v1/load/up, nothing written anywhere
const limiter = (ok) => ({ limit: async () => ({ success: ok }) });
const load = (path, init = {}) => new Request(`https://stats.example/v1/load/${path}`, { headers: { 'cf-connecting-ip': '203.0.113.9' }, ...init });

test('load down: exactly the bytes asked, not compressible, never cached nor transformed', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(load('down?bytes=200000'), { DB, RL_LOAD: limiter(true) });
  assert.equal(r.status, 200);
  assert.equal(r.headers.get('content-type'), 'application/octet-stream');
  assert.equal(r.headers.get('cache-control'), 'no-store, no-transform');
  const b = new Uint8Array(await r.arrayBuffer());
  assert.equal(b.length, 200000);
  assert.ok(new Set(b.subarray(0, 4096)).size > 200, 'random bytes, not zeros');
  assert.equal((await worker.fetch(load('down?bytes=0'), { DB, RL_LOAD: limiter(true) })).status, 200);
  assert.equal((await worker.fetch(load(`down?bytes=${LOAD_MAX}`), { DB, RL_LOAD: limiter(true) })).status, 200);
});

test('load down: refuses more than LOAD_MAX, made-up sizes and other methods', async () => {
  const DB = fakeD1();
  for (const q of [`bytes=${LOAD_MAX + 1}`, 'bytes=-1', 'bytes=1e6', 'bytes=abc', '', 'bytes=123456789'])
    assert.equal((await worker.fetch(load('down?' + q), { DB, RL_LOAD: limiter(true) })).status, 400, q);
  assert.equal((await worker.fetch(load('down?bytes=10', { method: 'POST', body: 'x' }), { DB, RL_LOAD: limiter(true) })).status, 405);
});

test('load up: reads the body, answers how many bytes came, refuses past LOAD_MAX', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(load('up', { method: 'POST', body: new Uint8Array(300000) }), { DB, RL_LOAD: limiter(true) });
  assert.equal(r.status, 200);
  assert.equal(await r.text(), '300000');
  assert.equal((await worker.fetch(load('up', { method: 'POST', body: new Uint8Array(LOAD_MAX + 1) }), { DB, RL_LOAD: limiter(true) })).status, 413);
  assert.equal((await worker.fetch(load('up'), { DB, RL_LOAD: limiter(true) })).status, 405);
});

test('load: over the per-IP limit it asks to wait, and nothing is written to the database', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(load('down?bytes=1000'), { DB, RL_LOAD: limiter(false) });
  assert.equal(r.status, 429);
  assert.equal(r.headers.get('retry-after'), '60');
  await worker.fetch(load('up', { method: 'POST', body: new Uint8Array(1000) }), { DB, RL_LOAD: limiter(true) });
  const tables = DB.raw.prepare("SELECT name FROM sqlite_master WHERE type = 'table'").all().map((t) => t.name);
  for (const t of tables) assert.equal(DB.raw.prepare(`SELECT COUNT(*) AS n FROM ${t}`).get().n, 0, t);
});

test('load: its own rate limit in wrangler.jsonc, wide enough for two tests a minute', () => {
  const cfg = readFileSync(new URL('../wrangler.jsonc', import.meta.url), 'utf8');
  assert.match(cfg, /"name": "RL_LOAD", "namespace_id": "1109", "simple": \{ "limit": 16, "period": 60 \}/);
});
