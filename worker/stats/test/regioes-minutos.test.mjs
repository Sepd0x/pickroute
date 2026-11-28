// 28 Nov. 2026 (plan G4 of publish/plano-28nov): the app (1.1.0) sends tr_<band> once per install, the minutes from its first start
// to its first region rule, in bands like tp_ (the time to Protected). The Worker takes only the five bands, reads them per install
// with the first days of each new install, adds them up on the Dados page and says them on the owner's page next to the day of the
// first regions. An install from before sends none: nothing changes for it.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import { counterOk, contract } from '../src/index.js';
import { summary } from '../src/api.js';
import { buildHome } from '../dashboard/v5/model.js';
import { briefOf } from './brief.test.mjs';

const NOW = Date.parse('2026-11-28T15:00:00Z');
const F0 = { version: 'all', country: 'all', mode: 'all', link: 'all' };
const ID = (n) => n.toString(16).padStart(32, '0');
const ago = (n) => new Date(NOW - n * 864e5).toISOString().slice(0, 10);
const sum = async (DB, period) => JSON.parse(JSON.stringify(await summary(DB, { period, f: F0, dev: false, now: NOW })));
const BANDS = ['lt2', '2_10', '10_30', '30_120', 'gt120'];

function seeder(DB) {
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, '1.1.0', 'none', 15, 0, 'PT', 'game')");
  const cnt = DB.raw.prepare('INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, ?, ?, 0)');
  return (d, id, c = {}) => {
    ping.run(ago(d), NOW - d * 864e5 - 3600_000, ID(id));
    for (const [k, n] of Object.entries({ id_install: 1, app_start: 1, age_0: 1, ...c })) cnt.run(ago(d), ID(id), k, n);
  };
}

/** New installs 9 to 12 days ago (a closed cohort): three with tr_, one that picked regions on an old version (no tr_), one with none. */
function world() {
  const DB = fakeD1(), r = seeder(DB);
  r(9, 1, { first_start: 1, regions_blocked: 6, tr_lt2: 1 });
  r(10, 2, { first_start: 1, regions_blocked: 2, tr_lt2: 1 });
  r(11, 3, { first_start: 1 });
  r(10, 3, { regions_blocked: 3, tr_gt120: 1 });   // the next day, after more than two hours
  r(12, 4, { first_start: 1, regions_blocked: 4 });  // no tr_: an install that doesn't send it
  r(12, 5, { first_start: 1 });
  return DB;
}

test('tr_: the contract has the five bands, the same as the app (tests/TelemetryTests.cs reads them there)', () => {
  assert.deepEqual(contract.bands.tr, BANDS);
  for (const b of BANDS) assert.ok(counterOk(`tr_${b}`), b);
  for (const bad of ['tr_5', 'tr_12', 'tr_lt1', 'tr_']) assert.ok(!counterOk(bad), bad);
});

test('tr_: the Dados page adds the bands up, installs not sessions', async () => {
  const S = await sum(world(), 30);
  assert.deepEqual(S.sessions.toRegions.map((x) => x.n), [2, 0, 0, 0, 1]);
  assert.deepEqual(S.sessions.toRegions.map((x) => x.band), ['<2 min', '2-10 min', '10-30 min', '30 min-2 h', '>2 h']);
  assert.deepEqual(S.activation.regions_minutes, [2, 0, 0, 0, 1], 'the new installs of the period, one band each');
  assert.deepEqual(S.activation.regions_when, [3, 1, 0], 'the day of the first regions is as before (install 4 too)');
});

test('tr_: the brief and the owner page say it next to the day, only from the installs that send it', async () => {
  const B = await briefOf(world(), { now: NOW });
  const R = B.funnel.activation.regions;
  assert.equal(R.n, 4);
  assert.deepEqual(R.minutes, [2, 0, 0, 0, 1]);
  const H = buildHome({ B });
  assert.match(H.journey.regionsMinutes, /das 3 instalações que já mandam o tempo \(1\.1\.0 ou mais nova\): 2 em menos de 2 minutos e 1 depois de 2 horas\./);
  assert.match(H.journey.regionsWhen, /em dias/);
  assert.match(readFileSync(new URL('../dashboard/v5/home.js', import.meta.url), 'utf8'), /j\.regionsMinutes \? `<p class="note">\$\{esc\(j\.regionsMinutes\)\}<\/p>`/);
});

test('tr_: with no install sending it the page draws as before', async () => {
  const DB = fakeD1(), r = seeder(DB);
  for (let i = 1; i <= 5; i++) r(8 + i, i, { first_start: 1, regions_blocked: 2 });
  const S = await sum(DB, 30);
  assert.deepEqual(S.sessions.toRegions.map((x) => x.n), [0, 0, 0, 0, 0]);
  const B = await briefOf(DB, { now: NOW });
  const H = buildHome({ B });
  assert.ok(H.journey && H.journey.regionsWhen, 'the page has the day of the regions');
  assert.equal(H.journey.regionsMinutes, undefined);
  delete B.funnel.activation.regions.minutes; delete B.funnel.activation.regions.running_minutes;
  assert.equal(buildHome({ B }).journey.regionsMinutes, undefined, 'a brief from before');
});
