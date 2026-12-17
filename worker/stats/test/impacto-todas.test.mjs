// 17 Dec.: the Impact's chart per day counts every app used, with stats or not (the signals with no ID), not only the installs
// that send stats. Per day the same number as the Resumo (the brief's series.people); one base a day: new and returning from the first
// opens on, the whole column while there were update checks but no first-open count, only those with stats before the checks.
// The 7-day average never puts two bases in one window, and the sentence beside the chart is about every app too.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { impact } from '../src/impact.js';
import { readBrief } from '../src/dashboard.js';
import { buildImpact } from '../dashboard/v5/impact.js';
import { peopleLegend, axisRoom } from '../dashboard/v5/impact-view.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const NOW = Date.UTC(2026, 11, 17, 20, 0);
const day = (k) => new Date(NOW - k * 864e5).toISOString().slice(0, 10);   // k days before today
const CHECKS_FROM = 19, FIRST_FROM = 3;   // the update checks counted from 19 days ago (28 Nov.), the first opens from 3 days ago (14 Dec.)

/** 40 days: 3 installs with stats a day (one on 1.0.1, before the counted checks), the developer's PC (dev = 1) every day it checks. */
function seeded({ checks = true, firsts = true } = {}) {
  const DB = fakeD1();
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, ?, 'w11', 'game', 'usb', 5, ?, 'PT')");
  for (let k = 0; k <= 40; k++) {
    const ts = NOW - k * 864e5 - 3600_000;
    ping.run(day(k), ts, ID(1), '1.2.3', 0); ping.run(day(k), ts, ID(2), '1.2.3', 0); ping.run(day(k), ts, ID(3), '1.0.1', 0);
    ping.run(day(k), ts, ID(500), '1.2.4', 1);
  }
  if (checks) {
    const uc = DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)');
    for (let k = 0; k <= CHECKS_FROM; k++) { uc.run(day(k), 'stable', 10 + (k % 4)); uc.run(day(k), 'test', 1); }
  } else DB.raw.exec('DROP TABLE IF EXISTS update_checks');
  DB.raw.exec('CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID');
  if (firsts) for (let k = 0; k <= FIRST_FROM; k++) DB.raw.prepare("INSERT INTO first_days (day, ch, n) VALUES (?, 'stable', ?)").run(day(k), 5 - k);
  return DB;
}
const noNet = async () => new Response('{}', { status: 503 });

test('every app per day: the same number as the Resumo each day, the developer\'s PC off, one base a day', async () => {
  const DB = seeded();
  const I = await impact(DB, { now: NOW });
  const B = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  const A = I.series.all;
  B.series.days.forEach((d, i) => assert.equal(A.values[I.series.days.indexOf(d)], B.series.people[i], `${d}: the Impact and the Resumo say the same`));
  const at = (k) => I.series.days.indexOf(day(k));
  // with checks and first opens: 10..13 + 1 checks + the first opens - the developer's PC + the install on 1.0.1 (it never checks)
  assert.equal(A.basis[at(2)], 'split');
  assert.equal(A.values[at(2)], 10 + 2 + 1 + 3 - 1 + 1);
  assert.equal(A.fresh[at(2)], 3, 'the new ones are the first opens of the day');
  // checks but no first-open count yet: the whole column, no split
  assert.equal(A.basis[at(10)], 'total');
  assert.equal(A.values[at(10)], 10 + 2 + 1 - 1 + 1);
  assert.equal(A.fresh[at(10)], null);
  // before the checks: only the installs with stats, said as such
  assert.equal(A.basis[at(25)], 'stats');
  assert.equal(A.values[at(25)], 3);
  assert.equal(A.checksFrom, day(CHECKS_FROM));
  assert.equal(A.firstFrom, day(FIRST_FROM));
  // the series of installs with stats is as before (the developer's PC stays out of it)
  assert.equal(I.series.active[at(2)], 3);
});

test('every app per day: one read of the reports, as before; none without the update-check table or in the developer\'s view', async () => {
  const DB = seeded();
  let pings = 0;
  const db = { ...DB, prepare: (sql) => { if (/FROM pings\b/.test(sql)) pings++; return DB.prepare(sql); } };
  await impact(db, { now: NOW });
  assert.equal(pings, 1, 'the developer\'s PCs come from the same read of pings');
  assert.equal((await impact(seeded({ checks: false }), { now: NOW })).series.all, null, 'no table: the chart stays with stats');
  const dev = await impact(seeded(), { now: NOW, dev: true });
  assert.equal(dev.series.all, null);
  assert.equal(dev.series.active.at(-2), 1, 'the developer\'s view still has its own PC');
});

test('every app per day, the page: the 7-day average never mixes bases, the sentence is about every app, the legend names only what shows', async () => {
  const I = await impact(seeded(), { now: NOW });
  const X = buildImpact({ I });
  const P = X.people, ix = (k) => P.days.indexOf(day(k));
  assert.equal(P.all, true);
  // the first 6 days with checks have no average (their window reaches the days with stats only), the 7th has
  for (let k = CHECKS_FROM; k > CHECKS_FROM - 6; k--) assert.equal(P.avg[ix(k)], null, `${day(k)}: no average across two bases`);
  assert.ok(P.avg[ix(CHECKS_FROM - 6)] > 3);
  assert.equal(P.avg[ix(25)], 3, 'the days with stats only have their own average');
  assert.equal(P.avg[P.today], null, 'today is still running');
  // stacks: one base a day, the columns add up to the day
  for (let i = 0; i < P.days.length; i++) {
    const parts = [P.returning[i], P.fresh[i], P.total[i], P.stats[i]].filter((x) => x != null);
    if (P.values[i] == null) assert.equal(parts.length, 0); else assert.equal(parts.reduce((a, x) => a + x, 0), P.values[i]);
  }
  const week = P.values.slice(P.today - 7, P.today);
  assert.match(X.stick, /^Com e sem estatísticas: [\d,]+ apps usadas por dia, média dos últimos 7 dias; ontem \d+\.$/);
  assert.ok(X.stick.includes(String(week.at(-1))));
  assert.doesNotMatch(X.stick, /pessoas do mês/);
  const lg = peopleLegend(P).map(([, t]) => t).join(' | ');
  // oldest base first, each with its days; a shorter text for a phone where it is long
  assert.match(lg, /^só com estatísticas \(até 27 nov\.\) \| todas, sem separar novas e que voltam \(28 nov\. a 13 dez\.\) \| voltaram \| novas \| /);
  assert.equal(peopleLegend(P).find(([c]) => c === 'k-all')[2], 'todas, sem separar (28 nov. a 13 dez.)');
  assert.match(lg, /cada app conta uma vez por dia, também aberta na bandeja$/, 'the unit is said: apps, once a day');
  // the cut is seen: the days with stats only are one shaded run, and a tick marks where each count began
  assert.deepEqual(P.bands, [{ from: 0, to: ix(CHECKS_FROM + 1), cls: 'b-stats' }]);
  assert.deepEqual(P.marks, [{ i: ix(CHECKS_FROM) }, { i: ix(FIRST_FROM) }]);
  // only the bases in the days shown: with every day split, neither of the two older ones
  const only = peopleLegend({ ...P, has: { split: true, total: false, stats: false } }).map(([, t]) => t);
  assert.ok(!only.some((t) => /antes/.test(t)));
  // without the counts with no ID, the chart and the sentence stay as they were (people with stats)
  const old = buildImpact({ I: { ...I, series: { ...I.series, all: null } } });
  assert.equal(old.people.all, undefined);
  assert.match(old.stick || '', /pessoas do mês|^$/);
});

test('every app per day: the axis has room for its widest number, so "20 000" is whole on a phone', () => {
  assert.equal(axisRoom(['0', '2', '4'], true), 30, 'small numbers keep the old room');
  assert.equal(axisRoom(['0', '12,5', '25'], true), 30);
  assert.equal(axisRoom(['0', '1000', '2000'], false), 38);
  assert.ok(axisRoom(['0', '10 000', '20 000'], true) >= 6 * 5 + 7, 'five digits and a space');
  assert.ok(axisRoom(['0', '500 000', '1 000 000'], false) > axisRoom(['0', '10 000', '20 000'], false));
});

test('every app per day: a developer\'s PC on two versions in one day comes off as the Resumo takes it off (the highest version)', async () => {
  const DB = seeded();
  // an update test from an old version on the developer's PC: 1.2.4 first, then 1.0.9 (which can't check through the Worker)
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, ?, 'w11', 'game', 'usb', 5, 1, 'PT')");
  ping.run(day(2), NOW - 2 * 864e5 - 7200_000, ID(600), '1.2.4');
  ping.run(day(2), NOW - 2 * 864e5 - 60_000, ID(600), '1.0.9');
  const I = await impact(DB, { now: NOW });
  const B = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  const d = day(2);
  assert.equal(I.series.all.values[I.series.days.indexOf(d)], B.series.people[B.series.days.indexOf(d)]);
});

test('every app per day: the developer\'s view groups each install-day as before, an excluded ID with dev 0 and dev 1 reports one row', async () => {
  const DB = fakeD1();
  const X = 'ab'.repeat(16);
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, ?, 'w11', 'game', 'usb', ?, ?, ?)");
  // the newest report of the day has no minutes and dev 0; the older one has minutes and dev 1: one install-day with 5 minutes
  ping.run(day(1), NOW - 864e5 - 7200_000, X, '1.2.4', 5, 1, 'ES');
  ping.run(day(1), NOW - 864e5 - 60_000, X, '0.0.0-other', 0, 0, 'FR');
  const I = await impact(DB, { now: NOW, dev: true, exclude: [X] });
  assert.equal(I.dau.yesterday, 1);
  assert.deepEqual(I.versions.list, [{ name: '0.0.0-other', n: 1 }], 'the newest report of the install-day gives the version, as before');
  assert.deepEqual(I.countries.list, [{ name: 'FR', n: 1 }]);
  // and in the normal view that ID is not counted, and comes off the counts with no ID once
  const N = await impact(DB, { now: NOW, exclude: [X] });
  assert.equal(N.dau.yesterday, 0);
});

test('every app per day: where the days shown begin is not said as the start of a count', () => {
  const days = ['2026-12-01', '2026-12-02', '2026-12-03'];
  const P = { all: true, days, has: { stats: false, total: true, split: true }, checksFrom: '2026-12-01', firstFrom: '2026-12-02', marks: [{ i: 1 }] };
  const lg = peopleLegend(P).map(([, t]) => t);
  assert.ok(lg.includes('todas, sem separar novas e que voltam (até 1 dez.)'), lg.join(' | '));
  assert.ok(!lg.some((t) => /desde 1 dez|1 dez\. a/.test(t)));
});

test('every app per day: the sentence beside the chart says the Resumo\'s number, also while the 7 days cross the start of the first opens', async () => {
  const { buildHome } = await import('../dashboard/v5/model.js');
  const DB = seeded();
  const I = await impact(DB, { now: NOW });
  const B = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  // the 7 complete days run from 7 days ago, before the first opens were counted (3 days ago), to yesterday
  assert.ok(FIRST_FROM < 7);
  const tiles = buildHome({ B }).tiles || buildHome({ B }).cards;
  const active = tiles.find((t) => t.id === 'active');
  const X = buildImpact({ I, B });
  const said = Number(/: ([\d,]+) apps usadas/.exec(X.stick)[1].replace(',', '.'));
  assert.equal(said, Math.round(active.value * 10) / 10, 'the Impact\'s sentence and the Resumo\'s tile');
});

test('every app per day: an ID of EXCLUDE_IDS comes off the apps used once a day, written in any case, as in the Resumo', async () => {
  const { excludeIds } = await import('../src/dashboard.js');
  const X = 'cd'.repeat(16);
  for (const listed of [X, X.toUpperCase(), ` ${X},`]) {
    const DB = seeded();
    // the developer's PC without the dev mark (a release build): only EXCLUDE_IDS says it is his
    DB.raw.prepare("INSERT INTO pings (day, ts, id, app, os, mode, link, minutes, dev, country) VALUES (?, ?, ?, '1.2.4', 'w11', 'game', 'usb', 5, 0, 'PT')").run(day(2), NOW - 2 * 864e5 - 60_000, X);
    const I = await impact(DB, { now: NOW, exclude: excludeIds(listed) });
    const B = await readBrief({ DB, EXCLUDE_IDS: listed }, { now: NOW, fetchFn: noNet });
    const d = day(2), v = I.series.all.values[I.series.days.indexOf(d)];
    assert.equal(v, B.series.people[B.series.days.indexOf(d)], `"${listed}": the Impact and the Resumo agree`);
    if (excludeIds(listed).length) assert.equal(I.series.active[I.series.days.indexOf(d)], 3, 'not one of the installs with stats');
  }
});
