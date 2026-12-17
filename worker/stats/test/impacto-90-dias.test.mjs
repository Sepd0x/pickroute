// 17 Dec.: the Impact's chart of every app per day lives past the 90 days the reports with an ID are kept. The daily tally keeps
// the apps of each complete day and the base they were counted on (memo keep|apps-by-day, no ID), the same numbers as the chart.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { impact } from '../src/impact.js';
import { prune } from '../src/dashboard.js';
import { pruneMemo } from '../src/memo.js';
import { tally, readKept, mergeApps, APPS_KEY } from '../src/totals.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const NOW = Date.UTC(2026, 11, 17, 20, 0);
const day = (k, now = NOW) => new Date(now - k * 864e5).toISOString().slice(0, 10);
const CHECKS_FROM = 19, FIRST_FROM = 3, DATA = 40;

/** 40 days: 3 installs with stats a day (one on 1.0.1), the developer's PC (dev = 1), checks from 19 days ago, first opens from 3. */
function seeded() {
  const DB = fakeD1();
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, ?, 'w11', 'game', 'usb', 5, ?, 'PT')");
  for (let k = 0; k <= DATA; k++) {
    const ts = NOW - k * 864e5 - 3600_000;
    ping.run(day(k), ts, ID(1), '1.2.3', 0); ping.run(day(k), ts, ID(2), '1.2.3', 0); ping.run(day(k), ts, ID(3), '1.0.1', 0);
    ping.run(day(k), ts, ID(500), '1.2.4', 1);
  }
  const uc = DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)');
  for (let k = 0; k <= CHECKS_FROM; k++) { uc.run(day(k), 'stable', 10 + (k % 4)); uc.run(day(k), 'test', 1); }
  DB.raw.exec('CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID');
  for (let k = 0; k <= FIRST_FROM; k++) DB.raw.prepare("INSERT INTO first_days (day, ch, n) VALUES (?, 'stable', ?)").run(day(k), 5 - k);
  return DB;
}

test('apps kept per day: each complete day the same number and base as the chart, today not yet, nothing before the first report', async () => {
  const DB = seeded();
  const I = await impact(DB, { now: NOW });
  const { apps } = await tally(DB, NOW);
  const A = I.series.all;
  for (let k = 1; k <= DATA; k++) {
    const i = I.series.days.indexOf(day(k));
    assert.deepEqual(apps[day(k)], [A.values[i], A.basis[i], A.fresh[i]], `${day(k)}: kept as the chart shows it`);
  }
  assert.equal(apps[day(0)], undefined, 'today is not over: not kept');
  assert.equal(apps[day(DATA + 1)], undefined, 'before the first report: not measured, not 0 apps');
  assert.deepEqual(apps[day(2)], [10 + 2 + 1 + 3 - 1 + 1, 'split', 3]);
  assert.deepEqual(apps[day(25)], [3, 'stats', null]);
  assert.ok(!/[0-9a-f]{32}/.test(JSON.stringify(apps)), 'no install ID kept');
});

test('apps kept per day: a day read again is replaced, never added to, and the days survive the 90-day cleanup', async () => {
  const DB = seeded();
  const k1 = (await tally(DB, NOW)).apps;
  await tally(DB, NOW);
  assert.deepEqual((await readKept(DB)).apps, k1, 'the same day read twice counts once');
  // 100 days on: the reports with an ID are gone, the update checks and first opens left as they are
  const later = NOW + 100 * 864e5;
  await prune(DB, later);
  await pruneMemo(DB, later);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM pings').get().n, 0);
  await tally(DB, later);
  const K = (await readKept(DB)).apps;
  for (const [d, v] of Object.entries(k1)) assert.deepEqual(K[d], v, `${d} still there`);
});

test('apps kept per day, the rule: the base comes from the first day of each count, kept or read; no checks table keeps what was', () => {
  const kept = { '2026-11-27': [3, 'stats', null], '2026-11-28': [14, 'total', null], '2026-12-14': [16, 'split', 5] };
  const days = [{ date: '2026-12-14', users: 3, usersCounted: 2 }, { date: '2026-12-15', users: 3, usersCounted: 2 }, { date: '2026-12-16', users: 3, usersCounted: 2 }];
  const out = mergeApps(kept, { days, checks: new Map([['2026-12-14', 12], ['2026-12-15', 11]]), firsts: new Map([['2026-12-15', 4]]), own: new Map([['2026-12-15', 1]]), until: '2026-12-15' });
  // 14 Dec. read again: split (the first opens began then, said by the kept day), its first opens 0 this time: replaced
  assert.deepEqual(out['2026-12-14'], [13, 'split', 0]);
  assert.deepEqual(out['2026-12-15'], [11 + 4 - 1 + 1, 'split', 4]);
  assert.equal(out['2026-12-16'], undefined, 'after <until>');
  assert.deepEqual(out['2026-11-27'], kept['2026-11-27'], 'a kept day not read stays');
  assert.deepEqual(Object.keys(out), Object.keys(out).slice().sort(), 'sorted by day');
  assert.deepEqual(mergeApps(kept, { days, checks: null, until: '2026-12-15' }), kept, 'no update-check table: nothing changes');
  // The first run with no reports with stats before the checks: the first measured day is the first with checks
  const fresh = mergeApps(null, { days: [{ date: '2026-11-26', users: 0 }, { date: '2026-11-27', users: 0 }, { date: '2026-11-28', users: 0 }], checks: new Map([['2026-11-28', 9]]), until: '2026-11-28' });
  assert.deepEqual(fresh, { '2026-11-28': [9, 'total', null] });
});

test('apps kept per day, the cost: the tally adds one read of the update checks and one of the developer\'s days, under 50 queries', async () => {
  const DB = seeded();
  let q = 0, own = 0, uc = 0;
  const db = { ...DB, prepare: (sql) => { q++; if (/FROM pings\b/.test(sql) && /dev = 1/.test(sql)) own++; if (/FROM update_checks\b/.test(sql)) uc++; return DB.prepare(sql); }, batch: async (l) => { q -= l.length - 1; return DB.batch(l); } };
  await tally(db, NOW);
  assert.ok(q <= 50, `${q} queries`);
  assert.equal(uc, 1, 'the update checks once');
  assert.equal(own, 1, 'the developer\'s installs once (readOwn, the days read only)');
  // the row is written in the same batch as the others: no extra write query
  assert.ok(DB.raw.prepare('SELECT 1 FROM memo WHERE k = ?').get(APPS_KEY));
  // the next runs read 30 days, not 90 (the row is there)
  const seen = [];
  const db3 = { ...DB, prepare: (sql) => { const st = DB.prepare(sql); return { ...st, bind: (...a) => { if (/FROM update_checks\b/.test(sql)) seen.push(a[0]); return st.bind(...a); } }; } };
  await tally(db3, NOW + 864e5);
  assert.deepEqual(seen, [day(29, NOW + 864e5)], 'the second run reads the last 30 days');
});

test('apps kept per day, hostile or broken memo: a kept day that is not [n, base] is dropped, the tally still writes every row', async () => {
  const kept = { '2026-11-01': null, '2026-11-02': 'x', '2026-11-03': [5, 'stats', null], '2026-11-04': [-3, 'total', null], 'nonsense': [1, 'stats', null], '2026-02-30': [1, 'stats', null] };
  const out = mergeApps(kept, { days: [], checks: new Map([['2026-11-05', 2]]), until: '2026-11-05' });
  assert.deepEqual(out, { '2026-11-03': [5, 'stats', null] }, 'only real days with a count of 0 or more and a known base');
  const DB = seeded();
  DB.raw.prepare('INSERT INTO memo (k, at, stamp, v) VALUES (?, ?, NULL, ?)').run(APPS_KEY, NOW, JSON.stringify({ [day(60)]: null }));
  const k = await tally(DB, NOW);
  assert.ok(k.apps[day(2)], 'the run is not stopped by a broken kept day');
  assert.ok(Object.keys((await readKept(DB)).firsts).length, 'and the other rows are written too');
});

test('apps kept per day: a read cut at the row limit (oldest days missing) writes only its last 7 days', () => {
  const days = Array.from({ length: 20 }, (_, i) => ({ date: `2026-11-${String(i + 1).padStart(2, '0')}`, users: 3, usersCounted: 3 }));
  const out = mergeApps({}, { days, checks: new Map([['2026-11-01', 9]]), until: '2026-11-20', truncated: true });
  assert.deepEqual(Object.keys(out), ['2026-11-14', '2026-11-15', '2026-11-16', '2026-11-17', '2026-11-18', '2026-11-19', '2026-11-20']);
  assert.equal(out['2026-11-14'][1], 'total', 'the base still from the first day of the checks');
});
