// The dashboard's counting checked against real data: a live signal counts only from a real install, and a match on the home
// connection stays out of the lag rate. Each fix here has its test, which failed before.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import ingest, { counterOk } from '../src/index.js';
import { at, envOf, sendLive } from './live-key.mjs';
import { summary, live } from '../src/api.js';
import { sampleLive, readBrief } from '../src/dashboard.js';
import { seed } from './v4.test.mjs';

const ID = (n) => n.toString(16).padStart(32, '0');
const F0 = { version: 'all', country: 'all', mode: 'all', link: 'all' };
const NOW = Date.parse('2026-11-10T12:00:00Z');
const today = new Date(NOW).toISOString().slice(0, 10);

// As in the real data once: 4 antivirus sandboxes (no Steam accounts, no click, 0 minutes, one report) were in Agora and the hourly peaks
// 1.2.0: through the stats Worker, as the app sends them: a live signal, then the first report 20 s later (src/livekey.js marks
// the live row real when a report has a minute, an account or a click)
async function sandboxAndReal() {
  const DB = fakeD1();
  const report = (id, minutes, counts, clicks = {}) => at(NOW - 90_000, () => ingest.fetch(new Request('https://stats.example.workers.dev/v1', {
    method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.9' },
    body: JSON.stringify({ v: 1, id: ID(id), app: '0.1.0-beta.11', os: '10.0.26100', mode: 'game', link: 'none', minutes, dev: false, clicks, counts, errors: [] }),
  }), envOf(DB)));
  // 1: a sandbox. 2: a new person, 30 s in (0 minutes yet, 2 Steam accounts). 3: someone with a click only. 4: an older install with minutes.
  for (const id of [1, 2, 3]) assert.equal((await sendLive(DB, ID(id), NOW - 120_000, { app: '0.1.0-beta.11', link: 'none' })).status, 204);
  assert.equal((await report(1, 0, { accounts: 0, first_start: 1, chk_firewall: 1 })).status, 204);
  assert.equal((await report(2, 0, { accounts: 2, first_start: 1 })).status, 204);
  assert.equal((await report(3, 0, { accounts: 0 }, { NavRegions: 1 })).status, 204);
  assert.equal((await report(4, 35, {})).status, 204);
  assert.equal((await sendLive(DB, ID(4), NOW - 60_000, { app: '0.1.0-beta.11', link: 'none' })).status, 204);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) AS n FROM live').get().n, 4);
  return DB;
}

test('real installs: Agora leaves out an install that is not real (no account, no click, no minute), as the reports do', async () => {
  const l = await live(await sandboxAndReal(), { dev: false, now: NOW });
  assert.equal(l.now, 3, 'the new person with accounts, the one with a click and the one with minutes; not the sandbox');
});

test('real installs: the hourly peak (cron) leaves the sandbox out too', async () => {
  const DB = await sandboxAndReal();
  await sampleLive(DB, { now: NOW });
  assert.equal(DB.raw.prepare('SELECT n FROM live_hourly WHERE dev = 0').get().n, 3);
});

test('home matches: a match on the home connection (m_home) is taken, kept apart, and left out of the lag rate', async () => {
  assert.ok(counterOk('m_home'), 'the Worker takes m_home');
  assert.ok(!counterOk('m_house'), 'and still nothing else in the m_ family');
  const NOW4 = Date.parse('2026-11-04T15:30:00Z');
  // 4 matches: 2 on the home connection, 2 on the phone with 1 lagged
  const DB = seed([[1, 1, 'none', { accounts: 2, m_valve: 2, m_home: 2 }], [1, 2, 'usb', { accounts: 2, m_comm: 2, m_comm_lag: 1 }]], { now: NOW4 });
  const s = await summary(DB, { period: 7, f: F0, dev: false, now: NOW4 });
  assert.deepEqual([s.cs2.matches, s.cs2.home, s.cs2.laggy], [4, 2, 1]);
  const b = await readBrief({ DB }, { now: NOW4, fetchFn: async () => new Response('{}', { status: 503 }) });
  assert.deepEqual([b.quality.laggy_match_rate_d7.num, b.quality.laggy_match_rate_d7.den, b.quality.laggy_match_rate_d7.value], [1, 2, 0.5], '1 lagged of the 2 on the phone, not of all 4');
});
