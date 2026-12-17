// The dashboard page counts everyone, also who sends no stats (src/totals.js, src/brief.js kpis.people and totals,
// dashboard/v5/model.js): people per day from the signals with no ID, the part that sends stats inside it, and the numbers since
// the start kept with no ID (memo keep| rows) that survive the 90-day cleanup. Never a made-up number: no source is "-".
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { seed } from './v4.test.mjs';
import { fakeD1 } from './d1.mjs';
import dashboard, { readBrief, DAILY_CRON, prune } from '../src/dashboard.js';
import { pruneMemo } from '../src/memo.js';
import { tally, readKept, dayPeaks, peopleOf, mergeFirsts, installsEver, milestone, mergeCountries, mergeRecords, ownMap, OWN_DAY_CAP, TALLY_CRON, FIRSTS_KEY } from '../src/totals.js';
import ingest from '../src/index.js';
import { buildHome, wins, firstOpens, PEOPLE_LEGEND } from '../dashboard/v5/model.js';

const NOW = Date.parse('2026-12-12T15:30:00Z');
const ago = (n, now = NOW) => new Date(now - n * 864e5).toISOString().slice(0, 10);
const Y = ago(1);
const W = 1800_000;
const noNet = async () => new Response('{}', { status: 503 });
const brief = (DB, now = NOW, date = null) => readBrief({ DB }, { now, date, fetchFn: noNet });
const checks = (DB, day, stable, test = 0) => { DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)').run(day, 'stable', stable); if (test) DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)').run(day, 'test', test); };
const firstTable = (DB, rows) => { DB.raw.exec('CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID'); for (const [d, ch, n] of rows) DB.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)').run(d, ch, n); };
const at = (i) => (x) => x[i];

/** Yesterday: 5 update checks, 2 installs with stats on 1.2.x and 1 on beta.13 (which never asks the Worker for updates). */
function day1() {
  const DB = seed([[1, 1, 'usb', { accounts: 1 }, '1.2.0'], [1, 2, 'usb', { accounts: 1 }, '1.2.1'], [1, 3, 'none', { accounts: 1 }, '0.1.0-beta.13']], { now: NOW });
  checks(DB, Y, 5);
  return DB;
}

test('everyone: 5 update checks, 2 with stats on 1.2.x and 1 on beta.13 make 6 people, 3 with stats and 3 without', async () => {
  const b = await brief(day1());
  const i = b.series.days.indexOf(Y);
  assert.equal(b.series.people[i], 6, 'the 1.2.x installs with stats are already inside the checks: not counted twice');
  assert.equal(b.series.people_with_stats[i], 3);
  assert.equal(b.series.people[i] - b.series.people_with_stats[i], 3, 'the part without stats');
  assert.equal(b.kpis.people.yesterday, 6);
  assert.equal(peopleOf({ users: 4, usersCounted: 4, checks: 1 }), 4, 'never fewer than the installs with stats');
});

test('everyone: the developer\'s PCs (EXCLUDE_IDS) and dev builds that reported a day come off that day\'s checks, one each', async () => {
  const DB = day1();
  const own = 'f'.repeat(32);
  const ping = DB.raw.prepare('INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, ?, \'usb\', 10, ?, \'PT\', \'game\')');
  ping.run(Y, NOW - 864e5, own, '1.2.1', 0);                       // one of the developer's PCs, by its ID
  ping.run(Y, NOW - 864e5, own, '1.2.1', 0);                       // twice the same day: still one
  ping.run(Y, NOW - 864e5, 'e'.repeat(32), '1.2.2', 1);            // a dev build
  const b = await readBrief({ DB, EXCLUDE_IDS: own }, { now: NOW, fetchFn: noNet });
  const i = b.series.days.indexOf(Y);
  assert.equal(b.series.people[i], 6 - 2, '5 checks - 2 of the developer\'s + 1 old version with stats');
  assert.equal(b.series.people_with_stats[i], 3, 'with stats, the developer\'s left out as before');
  assert.equal(peopleOf({ users: 3, usersCounted: 2, checks: 1, own: 5 }), 3, 'never fewer than the installs with stats');
  assert.ok(!/[0-9a-f]{32}/.test(JSON.stringify(b)), 'no ID goes out');
  assert.match(buildHome({ B: b }).tiles[0].legend[0].text, /menos os teus PCs e as máquinas de teste que enviaram nesse dia \(cada um tira 1\)/);
});

test('everyone: a week that only grew by the developer\'s test machines is not "a crescer"', async () => {
  const rows = [];
  for (let d = 1; d <= 14; d++) rows.push([d, 1, 'usb', { accounts: 1 }, '0.1.0-beta.13']);
  const DB = seed(rows, { now: NOW });
  const ping = DB.raw.prepare('INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, \'1.2.2\', \'usb\', 10, 1, \'PT\', \'game\')');
  for (let d = 1; d <= 14; d++) {
    checks(DB, ago(d), d <= 7 ? 8 : 5);                                   // 3 more checks a day this week...
    if (d <= 7) for (const k of [1, 2, 3]) ping.run(ago(d), NOW - d * 864e5, String(k).repeat(32));   // ...all from 3 test machines
  }
  const b = await brief(DB);
  assert.equal(b.kpis.people.d7_avg, b.kpis.people.prev7_avg, 'the same people a day once the test machines are off');
  const H = buildHome({ B: b });
  assert.doesNotMatch(H.headline.text, /a crescer/);
  assert.match(H.headline.text, /6 apps usadas por dia/);
  // Without them, the week did grow: the title says so
  const G = seed(rows, { now: NOW });
  for (let d = 1; d <= 14; d++) checks(G, ago(d), d <= 7 ? 8 : 5);
  assert.match(buildHome({ B: await brief(G) }).headline.text, /^Semana a crescer: 9 apps usadas por dia/);
});

test('everyone: made-up reports marked dev take a day down by OWN_DAY_CAP at most; the developer\'s own IDs always come off', async () => {
  const now = Date.now(), today = new Date(now).toISOString().slice(0, 10);
  const DB = fakeD1();
  checks(DB, today, 20);
  const post = (id) => { const r = new Request('https://stats.example/v1', { method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.7' },
    body: JSON.stringify({ v: 1, id, app: '1.2.2', os: '10.0.26100.0', mode: 'game', link: 'usb', minutes: 1, dev: true, clicks: {}, counts: { accounts: 1 }, errors: [] }) });
    Object.defineProperty(r, 'cf', { value: { country: 'PT' } }); return ingest.fetch(r, { DB }); };
  for (let k = 1; k <= 30; k++) await post(k.toString(16).padStart(32, 'a'));
  assert.ok(DB.raw.prepare('SELECT COUNT(DISTINCT id) n FROM pings WHERE dev = 1').get().n >= 20, 'the made-up reports were taken in');
  const b = await brief(DB, now);
  assert.equal(b.kpis.people.today, 20 - OWN_DAY_CAP, '30 made-up dev installs take off 8, not 20');
  // Per day: the EXCLUDE_IDS ones always, dev = 1 up to the cap in all, and never a version that can't check through the Worker
  const M = ownMap([{ day: 'd', ex: 1, app: '1.2.0', n: 2 }, { day: 'd', ex: 0, app: '1.2.2', n: 20 }, { day: 'd', ex: 0, app: '0.1.0-beta.13', n: 5 }, { day: 'd', ex: 0, app: '0.0.0-other', n: 1 },
    { day: 'e', ex: 1, app: '1.2.1', n: 10 }, { day: 'f', ex: 0, app: '1.0.1', n: 3 }]);
  assert.equal(M.get('d'), OWN_DAY_CAP);
  assert.equal(M.get('e'), 10, 'the secret list is never capped: nobody outside can add to it');
  assert.equal(M.get('f'), undefined, 'versions before 1.1.0 never asked the Worker: nothing to take off');
});

test('everyone: the week the first opens start counting is not "a crescer": both weeks are compared without them', async () => {
  const rows = [];
  for (let d = 1; d <= 14; d++) rows.push([d, 1, 'usb', { accounts: 1 }, '0.1.0-beta.13']);
  const DB = seed(rows, { now: NOW });
  for (let d = 1; d <= 14; d++) checks(DB, ago(d), 5);
  firstTable(DB, [1, 2, 3].map((d) => [ago(d), 'stable', 4]));       // the count starts 3 days ago
  const b = await brief(DB);
  assert.equal(b.kpis.people.avg_with_first_opens, false);
  assert.equal(b.kpis.people.d7_avg, b.kpis.people.prev7_avg, 'the same checks both weeks: the same people');
  assert.equal(b.series.people[b.series.days.indexOf(ago(1))], 5 + 4 + 1, 'the day itself still has its first opens');
  assert.doesNotMatch(buildHome({ B: b }).headline.text, /a crescer/);
  // Once both weeks have them, they count in both
  const F = seed(rows, { now: NOW });
  for (let d = 1; d <= 14; d++) checks(F, ago(d), 5);
  firstTable(F, [...Array(20)].map((_, i) => [ago(i + 1), 'stable', 4]));
  const c = await brief(F);
  assert.equal(c.kpis.people.avg_with_first_opens, true);
  assert.equal(c.kpis.people.d7_avg, 10);
});

test('everyone: no first-open count yet is "-" (null, never 0); 150 first opens are counted and shown as "100+"', async () => {
  const b = await brief(day1());
  assert.equal(b.kpis.people.first_opens_yesterday, null);
  assert.equal(b.series.first_opens, null);
  assert.equal(firstOpens(b.kpis.people.first_opens_today), '-');
  const E = day1();
  firstTable(E, []);
  assert.equal((await brief(E)).kpis.people.first_opens_yesterday, null, 'the table there but no row yet (the count not live): still "-"');
  const DB = day1();
  firstTable(DB, [[Y, 'stable', 120], [Y, 'test', 30]]);
  const c = await brief(DB);
  assert.equal(c.kpis.people.first_opens_yesterday, 150, 'stable and test added up');
  assert.equal(c.series.people[c.series.days.indexOf(Y)], 156, 'a new install\'s first day has no check through the Worker: the first opens are added');
  assert.equal(firstOpens(150), '100+');
  assert.equal(firstOpens(99), '99');
  assert.equal(firstOpens(0), '0', 'a counted 0 is a real 0');
});

test('everyone: the peak of a day is the biggest open-app window, stable and test of the same window added up', async () => {
  const d0 = Date.parse(Y + 'T00:00:00Z');
  const rows = [{ at: d0 + 20 * W, ch: 'stable', n: 3 }, { at: d0 + 20 * W, ch: 'test', n: 2 }, { at: d0 + 30 * W, ch: 'stable', n: 4 }, { at: d0 + 30 * W, ch: 'other', n: 9 }];
  assert.deepEqual(dayPeaks(rows).get(Y), { n: 5, at: d0 + 20 * W });
  const DB = day1();
  for (const r of rows) DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)').run(r.at, r.ch, r.n);
  const b = await brief(DB);
  assert.equal(b.kpis.people.peak_yesterday, 5);
  // 16 Dec.: the open apps (no ID, the developer's PCs and test machines in them) make no record any more; only the live peak
  assert.equal(b.totals.record_at_once.n, null);
});

test('everyone: the page shows people per day in two parts with a legend that says what each counts', async () => {
  const b = await brief(day1());
  const H = buildHome({ B: b });
  const t = H.tiles.find((x) => x.id === 'active');
  assert.equal(t.label, 'Apps usadas por dia');
  assert.equal(t.value, b.kpis.people.d7_avg);
  assert.equal(t.series.find((p) => p.date === Y).v, 6, 'the whole bar: everyone');
  assert.equal(t.stack.find((p) => p.date === Y).v, 3, 'its lower part: with stats');
  assert.deepEqual(t.legend, PEOPLE_LEGEND);
  assert.match(t.legend[0].text, /procuras de atualizações.*versões antigas com estatísticas.*primeiras aberturas/);
  assert.match(t.legend[1].text, /escolheram Enviar/);
  assert.match(H.headline.text, /apps? usadas? por dia/, 'an average a day is never said as the week\'s people');
  // An older brief (no kpis.people) keeps the tile it had
  const old = JSON.parse(JSON.stringify(b)); delete old.kpis.people; delete old.series.people;
  const O = buildHome({ B: old }).tiles.find((x) => x.id === 'active');
  assert.equal(O.label, 'Pessoas a usar');
  assert.equal(O.value, b.kpis.active_installs.d7);
});

test('since the start: the daily tally keeps new days without counting a day twice, and survives the 90-day cleanup', async () => {
  const DB = seed([[40, 1, 'usb', { first_start: 1, accounts: 1 }], [20, 2, 'usb', { first_start: 1, accounts: 1 }, '1.0.1', 'BR'], [3, 3, 'usb', { first_start: 1, accounts: 1 }, '1.2.0', 'ES']], { now: NOW });
  const k1 = await tally(DB, NOW);
  assert.deepEqual(Object.entries(k1.firsts).filter(([, v]) => v[0]).map(([d]) => d), [ago(40), ago(20), ago(3)], 'the first run reads the 90 days still kept');
  await tally(DB, NOW);
  await tally(DB, NOW + 864e5);
  assert.equal(installsEver((await readKept(DB)).firsts).value, 3, 'the same days read again count once');
  // 100 days on: the rows with an ID are gone, the memo's other answers too, the kept counts stay
  const later = NOW + 100 * 864e5;
  await prune(DB, later);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM pings').get().n, 0, 'the cleanup deleted the rows with an ID');
  await pruneMemo(DB, later);
  assert.ok(DB.raw.prepare('SELECT 1 FROM memo WHERE k = ?').get(FIRSTS_KEY), 'pruneMemo leaves keep| rows');
  await tally(DB, later);
  const K = await readKept(DB);
  assert.equal(installsEver(K.firsts).value, 3);
  assert.deepEqual(K.countries, ['BR', 'ES', 'PT']);
  assert.ok(!/[0-9a-f]{32}/.test(JSON.stringify(K)), 'no install ID in the kept rows');
  const b = await brief(DB, later);
  assert.equal(b.totals.installs_ever.value, 3, 'the brief reads them after the rows are gone');
  assert.equal(b.totals.installs_ever.since, ago(40));
});

test('since the start: the total is the sum of the new installs of each day, the first opens when bigger', () => {
  const f = mergeFirsts({ '2026-11-01': [2, null] }, [{ date: '2026-11-02', fresh: 1 }, { date: '2026-11-03', fresh: 3 }, { date: '2026-11-04', fresh: 9 }], new Map([['2026-11-03', 5]]), '2026-11-03');
  assert.deepEqual(f, { '2026-11-01': [2, null], '2026-11-02': [1, 0], '2026-11-03': [3, 5] }, 'nothing after <until>');
  assert.deepEqual(installsEver(f), { value: 2 + 1 + 5, since: '2026-11-01', first_opens_from: '2026-11-03' });
  // Read again with no first-open table, a kept first-open count is not thrown away
  assert.deepEqual(mergeFirsts(f, [{ date: '2026-11-03', fresh: 3 }], null, '2026-11-03')['2026-11-03'], [3, 5]);
});

test('since the start: records only go up, a tie keeps the first day', () => {
  const kept = { people_day: { n: 10, day: '2026-12-01' }, at_once: { n: 4, at: '2026-12-01T20:00:00Z', source: 'open' } };
  assert.deepEqual(mergeRecords(kept, { people_day: { n: 7, day: '2026-12-05' }, at_once: { n: 4, at: '2026-12-06T20:00:00Z', source: 'open' } }), kept);
  assert.deepEqual(mergeRecords(kept, { people_day: { n: 11, day: '2026-12-05' }, at_once: null }).people_day, { n: 11, day: '2026-12-05' });
  assert.deepEqual(mergeRecords(null, { people_day: { n: 0, day: '2026-12-05' }, at_once: null }), { people_day: null, at_once: null }, 'a record of 0 is no record');
});

test('since the start: the next milestone changes at the right number', () => {
  const f = { '2026-11-01': [60, null], '2026-11-02': [40, null], '2026-11-03': [1, null] };
  assert.deepEqual(milestone(99, f), { next: 100, left: 1, prev: null, prev_on: null });
  assert.deepEqual(milestone(100, f), { next: 250, left: 150, prev: 100, prev_on: '2026-11-02' });
  assert.deepEqual(milestone(101, f), { next: 250, left: 149, prev: 100, prev_on: '2026-11-02' });
  assert.deepEqual(milestone(null), { next: null, left: null, prev: null, prev_on: null }, 'no total, no milestone');
  const w = wins({ installs_ever: { value: 101, since: '2026-11-01' }, milestone: milestone(101, f) }, null);
  assert.equal(w.goal.text, 'Próximo marco: 250 instalações. Faltam 149.');
  assert.equal(w.goal.sub, 'Passaste as 100 a 2 de novembro.');
});

test('since the start: each country counts once, only real country codes', () => {
  assert.deepEqual(mergeCountries(['PT', 'BR'], ['PT', 'ES', '?', 'pt', 'XYZ', null]), ['BR', 'ES', 'PT']);
});

test('since the start: with no data every number is "-", never a 0 made up', async () => {
  const b = await brief(fakeD1());
  for (const k of ['installs_ever', 'downloads_ever', 'countries_ever']) assert.equal(b.totals[k].value, null, k);
  assert.equal(b.totals.record_people_day.n, null);
  assert.equal(b.totals.record_at_once.n, null);
  const w = wins(b.totals, b.kpis.people);
  assert.deepEqual(w.cards.map((c) => c.text), ['-', '-', '-', '-', '-']);
  assert.equal(w.goal, null);
  // The downloads since the start are the newest daily GitHub picture, every .exe of every release
  const DB = fakeD1();
  const gh = DB.raw.prepare('INSERT INTO gh_daily (day, kind, name, n) VALUES (?, ?, ?, ?)');
  gh.run(ago(1), 'asset', 'v1.0.1/CS2IPChanger.exe', 100); gh.run(ago(0), 'asset', 'v1.0.1/CS2IPChanger.exe', 120); gh.run(ago(0), 'asset', 'v1.2.0/Pickroute.exe', 200); gh.run(ago(0), 'asset', 'v1.2.0/Pickroute.exe.sig', 50);
  assert.deepEqual((await brief(DB)).totals.downloads_ever, { value: 320, as_of: ago(0) });
  // A past day's brief has no totals of its own (they are about now)
  assert.equal((await brief(day1(), NOW, ago(2))).totals.installs_ever.reason, 'not_historical');
});

test('since the start: the tally has its own cron, writes only the keep| rows, and stays under the free plan\'s 50 queries', async () => {
  const cfg = readFileSync(new URL('../wrangler.dashboard.jsonc', import.meta.url), 'utf8');
  assert.ok(cfg.includes(`"${TALLY_CRON}"`) && TALLY_CRON !== DAILY_CRON);
  const DB = day1();
  let q = 0;
  const counted = { ...DB, prepare: (sql) => { q++; return DB.prepare(sql); }, batch: async (l) => { q -= l.length - 1; return DB.batch(l); } };
  await dashboard.scheduled({ cron: TALLY_CRON, scheduledTime: NOW }, { DB: counted });
  assert.ok(q <= 50, `the tally cron: ${q} queries`);
  assert.deepEqual(DB.raw.prepare("SELECT k FROM memo WHERE k LIKE 'keep|%' ORDER BY k").all().map(at('k')), ['keep|apps-by-day', 'keep|countries-ever', 'keep|firsts-by-day', 'keep|records-3']);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM pings').get().n, 3, 'it deletes nothing');
});
