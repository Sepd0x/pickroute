// The project config (src/config.js): the Worker hands over, in a header of the /v1/latest answer, the block signed on the
// maintainer's PC (tools/config-key.mjs). It never signs, holds no key, and the answer's JSON and the request stay as they were.
import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker from '../src/index.js';
import { forgetTagsMemo } from '../src/latest.js';
import { CONFIG_HEADER, CONFIG_MAX, configBlock } from '../src/config.js';

const realFetch = globalThis.fetch;
beforeEach(() => { forgetTagsMemo(); globalThis.fetch = async () => { throw new Error('no network in tests'); }; });
process.on('exit', () => { globalThis.fetch = realFetch; });

function db(tags = true) {
  const DB = fakeD1();
  if (tags) DB.raw.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?)').run('stable', 'v1.2.0', Date.now());
  return DB;
}
const limiter = { limit: async () => ({ success: true }) };
const req = (q) => new Request(`https://stats.example/v1/latest${q}`, { headers: { 'cf-connecting-ip': '203.0.113.9', 'user-agent': 'Pickroute' } });
const BLOCK = Buffer.from('{"serial":1}').toString('base64') + '.' + Buffer.from('signature').toString('base64');

test('config: the block set as PROJECT_CONFIG goes out in the header, and the JSON stays the same', async () => {
  const r = await worker.fetch(req('?ch=stable'), { DB: db(), RL_LATEST: limiter, PROJECT_CONFIG: BLOCK });
  assert.equal(r.status, 200);
  assert.equal(r.headers.get(CONFIG_HEADER), BLOCK);
  assert.equal(r.headers.get('content-type'), 'application/json');
  assert.equal(r.headers.get('cache-control'), 'no-store');
  assert.deepEqual(await r.json(), { stable: 'v1.2.0', test: null });
});

test('config: without PROJECT_CONFIG the answer is exactly as before (no header)', async () => {
  const r = await worker.fetch(req('?ch=stable'), { DB: db(), RL_LATEST: limiter });
  assert.equal(r.headers.get(CONFIG_HEADER), null);
  assert.deepEqual(await r.json(), { stable: 'v1.2.0', test: null });
});

test('config: also with the 503 (no tags yet), so the app still gets it', async () => {
  const r = await worker.fetch(req('?ch=test'), { DB: db(false), RL_LATEST: limiter, PROJECT_CONFIG: BLOCK });
  assert.equal(r.status, 503);
  assert.equal(r.headers.get(CONFIG_HEADER), BLOCK);
});

test('config: the request is refused as before (another parameter, another method), with or without the block', async () => {
  assert.equal((await worker.fetch(req('?ch=stable&v=1.2.0'), { DB: db(), RL_LATEST: limiter, PROJECT_CONFIG: BLOCK })).status, 400);
  const post = new Request('https://stats.example/v1/latest?ch=stable', { method: 'POST' });
  assert.equal((await worker.fetch(post, { DB: db(), RL_LATEST: limiter, PROJECT_CONFIG: BLOCK })).status, 405);
});

test('config: only a block goes out: anything else set by mistake (a key, two lines, too long) is not sent', () => {
  assert.equal(configBlock({ PROJECT_CONFIG: `  ${BLOCK}\n` }), BLOCK);
  for (const bad of ['', 'abc', '-----BEGIN PRIVATE KEY-----', `${BLOCK}\n${BLOCK}`, `${BLOCK}.x`, 'a b.c', 'A'.repeat(CONFIG_MAX) + '.AA==']) assert.equal(configBlock({ PROJECT_CONFIG: bad }), null, bad.slice(0, 40));
  assert.equal(configBlock({}), null);
  assert.equal(configBlock(undefined), null);
});

test('config: the Worker never signs and holds no key (src/config.js), and latest() still sees only the URL', () => {
  const src = readFileSync(new URL('../src/config.js', import.meta.url), 'utf8').replace(/^\s*\/\/.*$/gm, '');
  assert.ok(!/crypto|sign\(|subtle|PRIVATE|importKey/i.test(src), 'no signing in the Worker');
  const index = readFileSync(new URL('../src/index.js', import.meta.url), 'utf8');
  assert.match(index, /res = await latest\(url, env, \{ counted: await ipAllowed\(request, env\.RL_LATEST\) \}\);/);
  assert.match(index, /return withConfig\(res, env\);/);
  // the header's name is the app's (case aside)
  const cs = readFileSync(new URL('../../../src/Core/RemoteConfig.cs', import.meta.url), 'utf8');
  assert.match(cs, /public const string Header = "X-Pickroute-Config";/);
  assert.equal(CONFIG_HEADER, 'X-Pickroute-Config'.toLowerCase());
});
