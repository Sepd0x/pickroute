// "Ao mesmo tempo" counts every app open, with stats or not, and says the part with stats. On 16 Dec. the page said "Pico de hoje
// 4 às 13:30" (the open apps, no ID) but "Recorde ao mesmo tempo 1", "1 com estatísticas no máximo ao mesmo tempo hoje" and, on
// Impacto, a peak today and ever of 1 and a chart of 1 a day: those read only the live signal of the installs with stats.
// The open windows before OPEN_RECORD_FROM (the 1.2.3 release, with the test machines in) never make the record.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { seed } from './v4.test.mjs';
import { readBrief } from '../src/dashboard.js';
import { live } from '../src/api.js';
import { impact } from '../src/impact.js';
import { tally, recordCandidates, OPEN_RECORD_FROM } from '../src/totals.js';
import { buildHome } from '../dashboard/v5/model.js';
import { buildImpact } from '../dashboard/v5/impact.js';

const NOW = Date.parse('2026-12-16T22:52:00Z');
const W = 1800_000;
const ago = (n) => new Date(NOW - n * 864e5).toISOString().slice(0, 10);
const noNet = async () => new Response('{}', { status: 503 });

/** Today: 4 apps open at 13:30, 2 most of the day; 1 with stats live now and in each hour. 13 Dec.: 10 at once (the release's test machines). */
function day16() {
  const DB = seed([[0, 1, 'usb', { accounts: 1 }, '1.2.3'], [1, 2, 'usb', { accounts: 1 }, '1.2.3']], { now: NOW });
  const ow = DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)');
  const d0 = Date.parse(ago(0) + 'T00:00:00Z');
  for (let w = 20; w <= 44; w++) ow.run(d0 + w * W, 'stable', w === 27 ? 4 : 2);
  ow.run(d0 - 864e5 + 30 * W, 'stable', 3);
  ow.run(Date.parse(ago(3) + 'T18:00:00Z'), 'stable', 10);
  DB.raw.prepare('INSERT INTO live (id, ts, app, mode, link, screen, cs2, prot, tray, dev, real) VALUES (?, ?, ?, ?, ?, ?, 1, 0, 0, 0, 1)').run('k1', NOW - 5 * 60_000, '1.2.3', 'game', 'usb', 'home');
  const lh = DB.raw.prepare('INSERT INTO live_hourly (hour, dev, n, game, prot) VALUES (?, 0, 1, 1, 0)');
  for (let h = 30; h >= 0; h--) lh.run(Math.floor(NOW / 3600_000) - h);
  return DB;
}

test('Resumo: the peak today and the record at once count every app open, with the part with stats said', async () => {
  const DB = day16();
  const B = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  const L = await live(DB, { dev: false, now: NOW });
  const H = buildHome({ B, L });
  const t = H.wins.today.find((r) => /ao mesmo tempo/.test(r.label));
  assert.equal(t.text, '4', 'the 4 apps open at 13:30, not the 1 with stats');
  assert.match(t.label, /1 com estatísticas/);
  const rec = H.wins.cards.find((c) => c.id === 'record_once');
  assert.equal(rec.text, '4');
  assert.match(rec.sub, /com e sem estatísticas/);
  // The top's "agora" says the same peak
  assert.equal(H.live.peakToday, 4);
  assert.equal(H.live.peakTodayStats, 1);
});

test('Resumo: the open windows before OPEN_RECORD_FROM (release day test machines) are never the record', async () => {
  assert.equal(OPEN_RECORD_FROM, '2026-12-16');
  const c = recordCandidates({ days: [], openPeaks: new Map([[ago(3), { n: 10, at: Date.parse(ago(3) + 'T18:00:00Z') }], [ago(0), { n: 4, at: Date.parse(ago(0) + 'T13:30:00Z') }]]), live: { n: 1, at: NOW }, until: ago(0) });
  assert.deepEqual(c.at_once, { n: 4, at: ago(0) + 'T13:30:00Z', source: 'open' });
  // The kept tally of the next night reads them too
  const DB = day16();
  const k = await tally(DB, NOW + 864e5);
  assert.equal(k.records.at_once.n, 4);
  assert.equal(k.records.at_once.source, 'open');
});

test('Impacto: the peaks today and ever and the chart by day count every app open, the part with stats beside', async () => {
  const DB = day16();
  const B = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  const L = await live(DB, { dev: false, now: NOW });
  const I = await impact(DB, { now: NOW });
  const X = buildImpact({ I, B, L });
  assert.equal(X.now.peakToday.n, 4);
  assert.equal(X.now.peakToday.stats, 1);
  assert.equal(X.now.peakToday.hour, 13, 'the hour of the 13:30 window');
  assert.equal(X.now.peakEver.n, 4);
  const today = X.now.peakDays.at(-1), yday = X.now.peakDays.at(-2);
  assert.deepEqual([today.date, today.v, today.stats], [ago(0), 4, 1]);
  assert.deepEqual([yday.v, yday.stats], [3, 1]);
  assert.equal(X.now.peakDays.length, 14);
});
