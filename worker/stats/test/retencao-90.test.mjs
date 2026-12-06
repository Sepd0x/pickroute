// 1.1.0: rows with an install ID kept 90 days, not 12 months. The cron deletes at 90 days
// and keeps the counts with no ID; no read with an ID goes past what is kept; an install from before the cleanup never shows as
// new; the 7 and 30-day numbers are the same before and after the cleanup. And the dashboard page gets the month return, the day
// of the first regions and the sessions without a crash.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { summary, INSTALL_DAYS, PERIODS, AGE_FROM } from '../src/api.js';
import { prune, RETAIN_DAYS, BRIEF_BACK_DAYS, LIVE_KEEP_MS } from '../src/dashboard.js';
import { keptFrom } from '../src/retain.js';
import { rollMissing, lastRolled } from '../src/roll.js';
import { buildHome } from '../dashboard/v5/model.js';
import { briefOf, launch } from './brief.test.mjs';

const NOW = Date.parse('2026-11-28T15:00:00Z');
const F0 = { version: 'all', country: 'all', mode: 'all', link: 'all' };
const ID = (n) => n.toString(16).padStart(32, '0');
const ago = (n, now = NOW) => new Date(now - n * 864e5).toISOString().slice(0, 10);
const band = (a) => (a <= 0 ? 'age_0' : a === 1 ? 'age_1' : a <= 3 ? 'age_2_3' : a <= 6 ? 'age_4_6' : a <= 13 ? 'age_7_13' : a <= 29 ? 'age_14_29' : 'age_30p');
const sum = async (DB, period, opt = {}) => JSON.parse(JSON.stringify(await summary(DB, { period, f: F0, dev: false, now: NOW, ...opt })));

/** A report of install id on the day d days ago, made `age` days before: the app's counters with its age band, as the app sends them. */
function seeder(DB) {
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, '1.0.1', 'none', 15, 0, 'PT', 'game')");
  const cnt = DB.raw.prepare('INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, ?, ?, 0)');
  return (d, id, age, c = {}) => {
    ping.run(ago(d), NOW - d * 864e5 - 3600_000, ID(id));
    for (const [k, n] of Object.entries({ id_install: 1, app_start: 1, [band(age)]: 1, ...c })) cnt.run(ago(d), ID(id), k, n);
  };
}

/** Two months of new installs (each back the next day and a week on) and installs made 120 days ago, open then and again lately. */
function world() {
  const DB = fakeD1(), r = seeder(DB);
  let id = 1;
  for (let d = 60; d >= 0; d--, id++) {
    r(d, id, 0, { first_start: 1, ...(id % 2 ? { regions_blocked: 6 } : {}) });
    if (d >= 1) r(d - 1, id, 1);
    if (d >= 8) r(d - 8, id, 8);
  }
  // Made 120 days ago: its first days go with the cleanup, and it was open again 50 days ago (the first day left) and lately
  for (let k = 0; k < 4; k++, id++) { r(120, id, 0, { first_start: 1 }); r(119, id, 1); r(50, id, 70); r(1 + k, id, 119 - k); }
  return DB;
}

test('90 days: the cron deletes the rows with an ID from 90 days back (the 90th day stays) and keeps the counts with no ID', async () => {
  assert.equal(RETAIN_DAYS, 90);
  const DB = fakeD1();
  for (const [d, n] of [[RETAIN_DAYS + 1, 1], [RETAIN_DAYS, 2], [30, 3]]) {
    const day = ago(d), id = ID(n);
    DB.raw.prepare("INSERT INTO pings (day, ts, id, app) VALUES (?, ?, ?, '1.0.1')").run(day, NOW - d * 864e5, id);
    DB.raw.prepare("INSERT INTO counts (day, id, name, n) VALUES (?, ?, 'app_start', 1)").run(day, id);
    DB.raw.prepare("INSERT INTO clicks (day, id, name, n) VALUES (?, ?, 'ChangeIp_Click', 1)").run(day, id);
    DB.raw.prepare("INSERT INTO errors (day, id, app, type, at, n) VALUES (?, ?, '1.0.1', 'E', 'A.B', 1)").run(day, id);
    DB.raw.prepare("INSERT INTO live (id, ts, app) VALUES (?, ?, '1.0.1')").run(id, NOW - d * 864e5 - 60_000);
    DB.raw.prepare("INSERT INTO site (day, page, ref, country, event, n) VALUES (?, '/', '', 'PT', 'view', 1)").run(day);
    DB.raw.prepare("INSERT INTO env (day, k, v, n) VALUES (?, 'lang', 'pt', 1)").run(day);
    DB.raw.prepare("INSERT INTO heat (day, app, screen, kind, cell, n) VALUES (?, '1.0.1', 'regions', 'c', '1,1', 1)").run(day);
    DB.raw.prepare("INSERT INTO gh_daily (day, kind, name, n) VALUES (?, 'repo', 'stars', 1)").run(day);
  }
  await prune(DB, NOW);
  for (const t of ['pings', 'counts', 'clicks', 'errors']) assert.deepEqual(DB.raw.prepare(`SELECT id FROM ${t} ORDER BY id`).all().map((x) => x.id), [ID(2), ID(3)], t);
  assert.deepEqual(DB.raw.prepare('SELECT id FROM live ORDER BY id').all().map((x) => x.id), [], 'live by its time: a day after its last signal it is gone');
  for (const t of ['site', 'env', 'heat', 'gh_daily']) assert.equal(DB.raw.prepare(`SELECT COUNT(*) n FROM ${t}`).get().n, 3, `${t} has no ID and stays`);
});

test('90 days: the written days (iday) go with them', async () => {
  const DB = world();
  await rollMissing(DB, NOW, 200);
  // A day older than the kept ones (keptFrom) is never written to iday at all, the kept ones are
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM iday WHERE day < ?').get(keptFrom(NOW)).n, 0);
  assert.ok(DB.raw.prepare('SELECT COUNT(*) n FROM iday WHERE day >= ?').get(keptFrom(NOW)).n > 0);
  await prune(DB, NOW);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM iday WHERE day < ?').get(ago(RETAIN_DAYS)).n, 0);
});

test('90 days: no window is longer than what is kept', () => {
  assert.ok(INSTALL_DAYS < RETAIN_DAYS, `INSTALL_DAYS ${INSTALL_DAYS}`);
  assert.ok(Math.max(...PERIODS) <= RETAIN_DAYS, 'the longest period');
  assert.ok(BRIEF_BACK_DAYS + 60 <= RETAIN_DAYS, 'a brief of a past day reads the 60 days to it');
  assert.equal(keptFrom(NOW), ago(RETAIN_DAYS - 1));
  assert.deepEqual(Object.keys(AGE_FROM), ['age_0', 'age_1', 'age_2_3', 'age_4_6', 'age_7_13', 'age_14_29', 'age_30p']);
});

test('90 days: every read with an install ID starts on the oldest day kept or later, in every period, read from the tables or the written days', async () => {
  for (const rolled of [false, true]) {
    const DB = world();
    if (rolled) await rollMissing(DB, NOW, 200);
    const rolledTo = rolled ? await lastRolled(DB) : null;
    const seen = [];
    const spy = { ...DB, prepare: (sql) => { const s = DB.prepare(sql); const wrap = (st) => ({ ...st, bind: (...a) => { seen.push([sql, a]); return wrap(st.bind(...a)); } }); return wrap(s); } };
    for (const period of PERIODS) await summary(spy, { period, f: F0, dev: false, now: NOW, rolledTo });
    const keep = keptFrom(NOW);
    let checked = 0;
    for (const [sql, args] of seen) {
      if (!/\bFROM (pings|counts|clicks|errors|iday)\b/.test(sql)) continue;
      for (const a of args) if (typeof a === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(a)) { checked++; assert.ok(a >= keep, `${a} before ${keep} in: ${sql.slice(0, 120)}`); }
    }
    assert.ok(checked > 20, `the reads were looked at (${checked})`);
  }
});

test('90 days: a day older than what is kept, half deleted, changes nothing', async () => {
  const a = world(), b = world();
  // b has a day 95 days back that the cleanup left half way (pings go last): counters with no report, a report with no counters
  b.raw.prepare("INSERT INTO pings (day, ts, id, app, minutes, dev) VALUES (?, ?, ?, '1.0.1', 30, 0)").run(ago(95), NOW - 95 * 864e5, ID(500));
  b.raw.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'first_start', 1, 0)").run(ago(95), ID(501));
  b.raw.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'id_install', 1, 0)").run(ago(95), ID(500));
  for (const period of PERIODS) assert.deepEqual(await sum(b, period), await sum(a, period), `period ${period}`);
});

test('90 days: an install from before the cleanup is never new, whether its first day left is in the view or not', async () => {
  const DB = world();
  await prune(DB, NOW);
  for (const [period, rolled] of [[7, false], [30, false], [90, false], [7, true], [90, true]]) {
    if (rolled) await rollMissing(DB, NOW, 200);
    const S = await sum(DB, period, rolled ? { rolledTo: await lastRolled(DB) } : {});
    // 61 new installs (one a day, 60 days back to today); the old ones are only active, never fresh
    const fresh = Math.min(period, 61);
    assert.equal(S.installs.fresh, fresh, `period ${period}${rolled ? ' rolled' : ''}: new`);
    assert.equal(S.installs.beforeKept, 4, `period ${period}: the 4 old installs are older than what is kept`);
    assert.equal(S.installs.active, S.installs.fresh + S.installs.back, 'active = new + back');
    assert.ok(S.installs.back >= 4, 'the old ones are back, not new');
    assert.equal(Object.values(S.installs.perDay).reduce((s, x) => s + x.fresh, 0), fresh, 'per day too');
  }
});

test('90 days: a new install (age 0 on its first day) is still new, also on the oldest day kept', async () => {
  const DB = fakeD1(), r = seeder(DB);
  r(RETAIN_DAYS - 1, 1, 0, { first_start: 1 }); r(2, 1, RETAIN_DAYS - 3);
  r(3, 2, 0, { first_start: 1 }); r(1, 2, 2);
  const S = await sum(DB, 90);
  assert.equal(S.installs.fresh, 2);
  assert.equal(S.installs.beforeKept, 0);
});

test('90 days: the 7 and 30-day numbers are the same before and after the cleanup', async () => {
  const DB = world();
  const before = [await sum(DB, 7), await sum(DB, 30)];
  const out = await prune(DB, NOW);
  assert.ok(out.pings > 0, 'the cleanup deleted something');
  assert.deepEqual([await sum(DB, 7), await sum(DB, 30)], before);
});

test('90 days: the 90-day view has no period before (null, never 0); 30 days keeps it', async () => {
  const DB = world();
  const S90 = await sum(DB, 90), S30 = await sum(DB, 30);
  assert.equal(S90.prev, null);
  assert.equal(S90.installs.prev, null);
  assert.deepEqual(S90.kept, { days: 90, from: keptFrom(NOW), prevCovered: false });
  assert.equal(S30.kept.prevCovered, true);
  assert.ok(S30.prev && S30.prev.users > 0 && S30.installs.prev > 0);
  assert.ok(S90.site.prevViews >= 0, 'the site (no ID) still has its period before');
});

test('dashboard page: a month on, the day of the first regions and the sessions without a crash', async () => {
  const DB = world();
  // world(): every new install is back on day 8, none on day 30 to 36; 31 of the 61 pick regions on day 0
  const S = await sum(DB, 30);
  assert.deepEqual(S.activation.regions_when, [15, 0, 0], '30 days: the odd ids of the period, all on day 0');
  const r = seeder(DB);
  r(10, 20, 31);   // install 20 (made 41 days ago) back on day 31
  const B = await briefOf(DB, { now: NOW });
  assert.equal(B.kpis.retention_d30.cohort_window_days, 60);
  assert.equal(B.kpis.retention_d30.num, 1);
  assert.ok(B.kpis.retention_d30.den >= 20, `base: installs of 37 to 59 days ago (${B.kpis.retention_d30.den})`);
  assert.deepEqual(B.funnel.activation.regions.when.length, 3);
  const H = buildHome({ B });
  const back = H.path.back.map((x) => x.label);
  assert.deepEqual(back.slice(0, 2), ['Voltaram no dia seguinte', 'Voltaram na segunda semana'], 'what was there stays first, in its place');
  assert.equal(back[2], 'Voltaram passado um mês');
  assert.match(H.path.back[2].note, /30 a 36/);
  assert.ok(H.quality && H.quality.crashFree.sessions > 0);
  assert.match(H.quality.text, /sess/);
  assert.match(H.journey.regionsWhen, /no dia em que instal/);
  assert.match(H.journey.regionsWhen, /em dias/);
});

test('dashboard page: a brief from before (no month, no day of the regions) draws as it did', async () => {
  const B = await briefOf(launch());
  delete B.kpis.retention_d30;
  delete B.funnel.activation.regions.when; delete B.funnel.activation.regions.running_when;
  const H = buildHome({ B });
  assert.ok(!H.path.back || H.path.back.every((x) => x.label !== 'Voltaram passado um mês'));
  assert.equal(H.journey.regionsWhen, undefined);
});

test('live: the line of an install goes a day after its last signal, the one from the last hours stays for the Agora', async () => {
  assert.equal(LIVE_KEEP_MS, 864e5);
  const DB = fakeD1();
  for (const [n, ms] of [[1, 864e5 + 60_000], [2, 864e5 - 60_000], [3, 5 * 60_000]]) DB.raw.prepare("INSERT INTO live (id, ts, app) VALUES (?, ?, '1.2.0')").run(ID(n), NOW - ms);
  await prune(DB, NOW);
  assert.deepEqual(DB.raw.prepare('SELECT id FROM live ORDER BY id').all().map((x) => x.id), [ID(2), ID(3)]);
});
