// 1.2.0: the app sends the live signal every 15 minutes (it was every 5). The Agora and the hourly peaks read the last 16
// minutes, so an app between two signals still counts as open; the stats Worker still takes a signal every 4 minutes, because
// the 1.1 apps keep sending every 5.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { live, LIVE_NOW_MS } from '../src/api.js';
import { sampleLive } from '../src/dashboard.js';
import { contract } from '../src/index.js';
import { sendLive } from './live-key.mjs';

const NOW = Date.UTC(2026, 11, 7, 15, 30);
const MIN = 60_000;
const ID = (n) => n.toString(16).padStart(32, '0');
const put = (DB, n, ago) => DB.raw.prepare("INSERT INTO live (id, ts, app, cs2, prot, dev, real) VALUES (?, ?, '1.2.0', 1, 0, 0, 1)").run(ID(n), NOW - ago * MIN);

test('live 15: the contract says every 15 minutes, and the Worker still takes a 1.1 app every 5', () => {
  assert.equal(contract.limits.liveEveryMinutes, 15);
  assert.ok(contract.limits.liveGapMinutes > 0 && contract.limits.liveGapMinutes < 5, String(contract.limits.liveGapMinutes));
  assert.equal(LIVE_NOW_MS, (contract.limits.liveEveryMinutes + 1) * MIN, 'a signal plus a minute for a late tick');
});

test('live 15: Agora counts a signal up to 16 minutes old, not older', async () => {
  const DB = fakeD1();
  put(DB, 1, 1); put(DB, 2, 10); put(DB, 3, 15); put(DB, 4, 17); put(DB, 5, 60);
  const L = await live(DB, { dev: false, now: NOW, peaks: async () => [] });
  assert.deepEqual([L.now, L.inGame, L.protectedN], [3, 3, 0]);
});

test('live 15: the 10-minute cron keeps the hour\'s peak over the same 16 minutes', async () => {
  const DB = fakeD1();
  put(DB, 1, 2); put(DB, 2, 14); put(DB, 3, 20);
  await sampleLive(DB, { now: NOW });
  const row = DB.raw.prepare('SELECT n FROM live_hourly WHERE dev = 0').get();
  assert.equal(row.n, 2);
});

test('live 15: a 1.1 app every 5 minutes is taken, a second signal within 4 minutes is not', async () => {
  const DB = fakeD1();
  const id = 'b'.repeat(32);
  assert.equal((await sendLive(DB, id, NOW, { app: '1.1.1' })).status, 204);
  assert.equal((await sendLive(DB, id, NOW + 5 * MIN, { app: '1.1.1' })).status, 204);
  assert.equal((await sendLive(DB, id, NOW + 7 * MIN, { app: '1.1.1' })).status, 429);
  assert.equal((await sendLive(DB, id, NOW + 20 * MIN)).status, 204, 'a 1.2 app 15 minutes on');
});
