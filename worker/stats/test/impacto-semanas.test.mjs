// 17 Dec.: the Impact's chart of every app shows the whole history: the days kept by the daily tally (keep|apps-by-day) and the days
// of the series. Per day up to 90 days, then one bar a week, past a year one a month: each bar the average of apps per day of its
// complete days (never a sum), never mixing the days with stats only with the others, and its days of each base said (the coverage).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { impact, historyOf } from '../src/impact.js';
import { APPS_KEY } from '../src/totals.js';
import { buildImpact, appsPeriods, coverText, weekOf, DAYS_MAX, WEEKS_MAX } from '../dashboard/v5/impact.js';
import { peopleLegend } from '../dashboard/v5/impact-view.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const NOW = Date.UTC(2026, 11, 17, 20, 0);   // a Thursday
const day = (k) => new Date(NOW - k * 864e5).toISOString().slice(0, 10);
const TODAY = day(0);

/** The reports of the last 10 days (3 installs a day, checks and first opens), and <long> days before them kept by the tally. */
function seeded(long = 0, keptExtra = {}) {
  const DB = fakeD1();
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, '1.2.3', 'w11', 'game', 'usb', 5, 0, 'PT')");
  const uc = DB.raw.prepare("INSERT INTO update_checks (day, ch, n) VALUES (?, 'stable', ?)");
  DB.raw.exec('CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID');
  for (let k = 0; k <= 9; k++) {
    for (const id of [1, 2, 3]) ping.run(day(k), NOW - k * 864e5 - 3600_000, ID(id));
    uc.run(day(k), 20); DB.raw.prepare("INSERT INTO first_days (day, ch, n) VALUES (?, 'stable', 2)").run(day(k));
  }
  const kept = {};
  for (let k = 10; k < 10 + long; k++) kept[day(k)] = k < 40 ? [30, 'total', null] : [5, 'stats', null];
  DB.raw.prepare('INSERT INTO memo (k, at, stamp, v) VALUES (?, ?, NULL, ?)').run(APPS_KEY, NOW, JSON.stringify({ ...kept, ...keptExtra }));
  return DB;
}

test('history: the kept days before the series, the series\' own days over them, from the first day measured to today', async () => {
  const I = await impact(seeded(100, { [day(5)]: [999, 'total', null], 'nonsense': [1, 'stats'], [day(200)]: [7, 'made-up', null], [day(0)]: [5, 'split', 1] }), { now: NOW });
  const H = I.series.history;
  assert.equal(H.days[0], day(109), 'from the first kept day');
  assert.equal(H.days.at(-1), TODAY);
  assert.equal(H.days.length, 110, 'one entry a day, none missing');
  const at = (k) => H.days.indexOf(day(k));
  assert.deepEqual([H.values[at(50)], H.basis[at(50)]], [5, 'stats'], 'a kept day');
  assert.deepEqual([H.values[at(20)], H.basis[at(20)]], [30, 'total']);
  assert.equal(H.values[at(5)], 20 + 2, 'a day still in the reports is worked out again, the kept one is not read');
  assert.equal(H.basis[at(5)], 'split');
  assert.equal(H.checksFrom, day(39), 'where each count began comes from the days themselves');
  assert.equal(H.firstFrom, day(9));
  assert.ok(!H.days.includes(day(200)), 'an unknown base is not drawn');
  // the developer's own view has no apps without ID
  assert.equal((await impact(seeded(100), { now: NOW, dev: true })).series.history, null);
  assert.equal(historyOf(null, [], {}, TODAY), null);
});

test('history, the cost: one read of one memo row, the reports still read once', async () => {
  const DB = seeded(400);
  let pings = 0, memo = 0;
  const db = { ...DB, prepare: (sql) => { if (/FROM pings\b/.test(sql)) pings++; if (/FROM memo\b/.test(sql)) memo++; return DB.prepare(sql); } };
  await impact(db, { now: NOW });
  assert.equal(pings, 1);
  assert.equal(memo, 1, 'the kept apps per day: one row');
});

test('the page: per day up to 90 days, one bar a week above, one a month above a year', async () => {
  const chart = async (long) => buildImpact({ I: await impact(seeded(long), { now: NOW }) }).people;
  const d80 = await chart(70);
  assert.equal(d80.unit, undefined);
  assert.equal(d80.days.length, 80, 'every day of the history, more than the 60 of the series');
  assert.equal(d80.days[0], day(79));
  assert.equal((await chart(DAYS_MAX - 10)).unit, undefined, `${DAYS_MAX} days: still per day`);
  const w = await chart(DAYS_MAX - 9);
  assert.equal(w.unit, 'week', `${DAYS_MAX + 1} days: per week`);
  assert.ok(w.days.every((d) => d === weekOf(d)), 'each bar starts on a Monday');
  assert.equal(w.days.at(-1), weekOf(TODAY));
  assert.equal(w.today, w.days.length - 1, 'this week is the one still running');
  assert.equal((await chart(WEEKS_MAX - 10)).unit, 'week', 'a year: per week');
  const m = await chart(WEEKS_MAX - 9);
  assert.equal(m.unit, 'month');
  assert.ok(m.days.every((d) => d.endsWith('-01')));
  assert.equal(m.titles.at(-1), 'dezembro de 2026');
  assert.equal(m.labels.at(-1), 'dez. 2026');
  assert.match(w.titles.at(-1), /^Semana de 14 dez\. a 20 dez\. de 2026$/);
});

test('a bar a week: the average of apps per day of its complete days, never a sum, never with the days with stats only', () => {
  // two weeks: Mon 30 Nov. to Sun 6 Dec. (4 days with stats only, then 3 counted), and this week to today (Thursday 17 Dec.)
  const days = [], values = [], basis = [], fresh = [];
  const put = (d, v, b, f = null) => { days.push(d); values.push(v); basis.push(b); fresh.push(f); };
  for (const [d, v, b] of [['2026-11-30', 4, 'stats'], ['2026-12-01', 4, 'stats'], ['2026-12-02', 4, 'stats'], ['2026-12-03', 4, 'stats'], ['2026-12-04', 10, 'total'], ['2026-12-05', 20, 'total'], ['2026-12-06', 30, 'total']]) put(d, v, b);
  for (let i = 7; i <= 13; i++) put(`2026-12-${String(i).padStart(2, '0')}`, 12, 'split', 2);
  put('2026-12-14', 20, 'split', 6); put('2026-12-15', 30, 'split', 6); put('2026-12-16', 40, 'split', 3); put('2026-12-17', 99, 'split', 99);
  const P = appsPeriods({ days, values, basis, fresh, checksFrom: '2026-12-04', firstFrom: '2026-12-07' }, '2026-12-17', 'week');
  assert.deepEqual(P.days, ['2026-11-30', '2026-12-07', '2026-12-14']);
  assert.equal(P.values[0], 20, 'the 3 counted days only: (10 + 20 + 30) / 3, the 4 with stats only out');
  assert.equal(P.basis[0], 'total');
  assert.deepEqual(P.cover[0].count, { stats: 4, total: 3 }, 'the days of each base, from the data');
  assert.equal(P.cover[0].out, 4);
  assert.equal(P.values[1], 12, 'a week of 12 apps a day is 12, not 84');
  assert.deepEqual([P.returning[1], P.fresh[1]], [10, 2]);
  assert.equal(P.values[2], 30, 'this week: the complete days, today out');
  assert.equal(P.today, 2);
  assert.equal(P.cover[2].current, true);
  assert.deepEqual(P.marks, [{ i: 1 }], 'a tick where the new ones began (the checks began in the first bar)');
  assert.deepEqual(P.bands, [], 'no bar with stats only');
  assert.equal(coverText(P.cover[0], 'week'), 'Média de 3 dias de 7, todas, sem separar novas; 4 dias só com estatísticas fora da média');
  assert.equal(coverText(P.cover[1], 'week'), 'Média dos 7 dias, novas e que voltam');
  assert.equal(coverText(P.cover[2], 'week'), 'Média de 3 dias de 7, novas e que voltam; a semana ainda vai a meio');
  // a new base, unknown to the page: said as another count, no legend written by hand
  assert.equal(coverText({ len: 7, used: 7, count: { total: 3, v2: 4 }, out: 0, current: false }, 'week'), 'Média dos 7 dias (3 todas, sem separar novas, 4 outra contagem)');
  assert.equal(coverText({ len: 7, used: 0, count: {}, out: 0, current: true }, 'week'), 'Ainda sem dias completos');
});

test('a bar a month: the coverage of a half-measured month, the versions on their month, the legend says what a bar is', async () => {
  const I = await impact(seeded(WEEKS_MAX), { now: NOW });
  const G = { releases: [{ tag: 'v1.2.3', date: '2026-12-13' }, { tag: 'v1.2.4', date: '2026-12-17' }, { tag: 'v1.0.0', date: '2025-01-01', draft: true }] };
  const P = buildImpact({ I, G }).people;
  assert.equal(P.unit, 'month');
  assert.ok(P.cover[0].used < P.cover[0].len, 'the first month is only partly measured');
  assert.match(coverText(P.cover[0], 'month'), /^Média de \d+ dias de 3\d, só com estatísticas$/);
  assert.deepEqual(P.releases, [{ date: '2026-12-01', i: P.days.length - 1, label: '1.2.3 e 1.2.4', list: [{ v: '1.2.3', date: '2026-12-13' }, { v: '1.2.4', date: '2026-12-17' }] }]);
  assert.ok(P.bands.length && P.bands[0].from === 0, 'the months with stats only are shaded');
  const lg = peopleLegend(P);
  assert.ok(!lg.some(([c]) => c === 'k-avg'), 'no 7-day average line: each bar is an average');
  assert.equal(lg.find(([c]) => c === 'k-today')[1], 'mês atual, até agora');
  assert.equal(lg.at(-1)[1], 'cada app conta uma vez por dia, também aberta na bandeja', 'what a bar is goes above the chart (barNote)');
  assert.match(lg.map(([, t]) => t).join(' | '), /^só com estatísticas \(até \d+ \w+\.\) \| todas, sem separar novas e que voltam/);
});

test('history and bars, broken data: a kept day that is not a real day or has no real count is left out; a version with no day is too', async () => {
  const I = await impact(seeded(0, { '2026-02-30': [5, 'stats', null], [day(30)]: [-4, 'stats', null], [day(31)]: [1e12, 'stats', null], '1900-01-01': [1, 'stats', null] }), { now: NOW });
  assert.equal(I.series.history.days[0], I.series.days[I.series.all.basis.findIndex((b) => b != null)], 'none of the broken days starts the history');
  const days = [], values = [], basis = [], fresh = [];
  for (let k = 120; k >= 0; k--) { days.push(day(k)); values.push(3); basis.push('stats'); fresh.push(null); }
  const P = appsPeriods({ days, values, basis, fresh }, TODAY, 'week', { releases: [{ tag: 'v1.0.0', date: 'soon' }, { tag: 'v1.2.4', date: TODAY }] });
  assert.deepEqual(P.releases.map((r) => r.label), ['1.2.4'], 'a version with no real day is not drawn, the block still is');
});

test('a bar a week across the new year says both years', () => {
  const days = [], values = [], basis = [], fresh = [];
  for (let d = Date.UTC(2026, 11, 28); d <= Date.UTC(2027, 3, 10); d += 864e5) { days.push(new Date(d).toISOString().slice(0, 10)); values.push(2); basis.push('stats'); fresh.push(null); }
  const P = appsPeriods({ days, values, basis, fresh }, days.at(-1), 'week');
  assert.equal(P.titles[0], 'Semana de 28 dez. de 2026 a 3 jan. de 2027');
  assert.equal(P.titles[1], 'Semana de 4 jan. a 10 jan. de 2027');
});
