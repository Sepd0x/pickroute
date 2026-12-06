// Beta.12: /api/live only reads "nobody" when the live table isn't there yet.
// Any other error goes up, so the page says it couldn't read instead of showing 0 people now.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { live } from '../src/api.js';
import ingest from '../src/index.js';
import { fakeD1 } from './d1.mjs';
import { liveRequest, envOf, sendLive, keyOf } from './live-key.mjs';

// The live table fails with this message; the hourly peaks read fine (empty), so only the live read decides.
const failing = (message) => ({
  prepare: (sql) => ({
    bind: () => sql.includes('live_hourly')
      ? { all: async () => ({ results: [] }) }
      : { all: async () => { throw new Error(message); }, first: async () => { throw new Error(message); } },
  }),
});

test('live: a database without the live tables yet is nobody now', async () => {
  const r = await live(failing('D1_ERROR: no such table: live'), { dev: false, now: Date.UTC(2026, 10, 6, 12) });
  assert.equal(r.now, 0);
  assert.equal(r.lastTs, null);
});

test('live: any other error is not swallowed as 0 now', async () => {
  await assert.rejects(live(failing('D1_ERROR: network connection lost'), { dev: false, now: Date.UTC(2026, 10, 6, 12) }), /network connection lost/);
});

// Two live signals of one install at the same moment both read the same old time before either writes. The gap is checked again
// inside the batch, so the second writes nothing and spends no budget.
test('live: two signals of one install at the same moment spend the budget once', async () => {
  const DB = fakeD1();
  // Neither signal goes past its read of the row's time until both have read it: the two deliveries overlap for sure
  let reads = 0;
  let both;
  const bothRead = new Promise((r) => { both = r; });
  const prepare = DB.prepare;
  DB.prepare = (sql) => {
    const s = prepare(sql);
    if (!sql.startsWith('SELECT ts, real FROM live')) return s;
    return { ...s, bind: (...a) => { const b = s.bind(...a); return { ...b, first: async () => { const row = await b.first(); if (++reads === 2) both(); await bothRead; return row; } }; } };
  };
  const id = '00000000000000000000000000000abc';
  const [a, b] = await Promise.all([ingest.fetch(liveRequest(id), envOf(DB)), ingest.fetch(liveRequest(id), envOf(DB))]);
  assert.equal(reads, 2);
  assert.deepEqual([a.status, b.status].sort(), [204, 429]);
  const day = new Date().toISOString().slice(0, 10);
  // one live signal of an install with no report before today: the live row (3) and its four budget rows (2 each)
  assert.equal(DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(day + ':live-new').rows, 3 + 2 * 4);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) AS n FROM live').get().n, 1);
});

// An older signal that lands after a newer one never writes the row back to the older state.
test('live: a signal older than the row never writes it back', async () => {
  const DB = fakeD1();
  const id = '00000000000000000000000000000abd';
  const t = Date.UTC(2026, 11, 6, 12);
  assert.equal((await sendLive(DB, id, t, { screen: 'servers' })).status, 204);
  assert.equal((await sendLive(DB, id, t - 60000, { screen: 'connection' })).status, 429);
  assert.equal(DB.raw.prepare('SELECT screen FROM live WHERE id = ?').get(await keyOf(id)).screen, 'servers');
  assert.equal((await sendLive(DB, id, t + 5 * 60000, { screen: 'connection' })).status, 204);
  assert.equal(DB.raw.prepare('SELECT screen FROM live WHERE id = ?').get(await keyOf(id)).screen, 'connection');
});
