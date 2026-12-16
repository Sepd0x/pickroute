// The Resumo (dashboard/v5) says one unit per number, by its right name: the new installs are the first opens (everyone, 1.2.3 on)
// with the ones that send stats inside them; the signals with no ID are apps used, never people; what only counts the installs that
// send stats says so. Before, "4 instalações novas" counted only who chose Send while the first opens of the same days were 11.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { seed } from './v4.test.mjs';
import { readBrief } from '../src/dashboard.js';
import { buildHome } from '../dashboard/v5/model.js';
import { buildImpact } from '../dashboard/v5/impact.js';
import { impactFrom } from '../src/impact.js';

const NOW = Date.parse('2026-12-16T15:10:00Z');
const ago = (n) => new Date(NOW - n * 864e5).toISOString().slice(0, 10);
const noNet = async () => new Response('{}', { status: 503 });
const brief = (DB) => readBrief({ DB }, { now: NOW, fetchFn: noNet });
const firsts = (DB, rows) => { DB.raw.exec('CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID');
  for (const [d, n] of rows) DB.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)').run(ago(d), 'stable', n); };
const checks = (DB, d, n) => DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)').run(ago(d), 'stable', n);

/** 16 Dec.: 4 new installs with stats in the 7 complete days (9 in the 7 before), first opens counted from 14 Dec.: 5, 6 and 1 today. */
async function dec16() {
  const rows = [];
  for (const d of [7, 5, 3, 2]) rows.push([d, d, 'usb', { first_start: 1, accounts: 1 }, '1.2.3']);
  rows.push([0, 300, 'usb', { accounts: 1 }, '1.2.3']);   // a report today: the data is fresh
  for (let k = 0; k < 9; k++) rows.push([8 + (k % 7), 100 + k, 'usb', { first_start: 1, accounts: 1 }, '1.2.2']);
  const DB = seed(rows, { now: NOW });
  for (let d = 0; d <= 20; d++) checks(DB, d, 6);
  firsts(DB, [[2, 5], [1, 6], [0, 1]]);
  return DB;
}

test('Resumo: the new installs are the first opens, with the ones that send stats inside; never only who chose Send', async () => {
  const B = await brief(await dec16());
  const H = buildHome({ B });
  const t = H.tiles.find((x) => x.id === 'new');
  // 9 to 15 Dec.: 4 with stats; on 14 Dec. 1 with stats and 5 first opens, on 15 Dec. 6 first opens: 3 + 5 + 6 = 14
  assert.equal(B.kpis.new_installs.d7, 4, 'the brief\'s with-stats count stays as it was for the agent');
  assert.equal(t.value, 14);
  assert.equal(t.prev, null, 'the week before had no first opens: no "↓ −5" against a different count');
  assert.equal(t.delta, null);
  assert.match(t.sub, /^4 com estatísticas; sem comparação: só desde 14 dez\./);
  assert.equal(t.today, 1, 'today\'s first opens');
  assert.equal(t.series.find((p) => p.date === ago(2)).v, 5, 'a day: the bigger of the first opens and the new with stats');
  assert.equal(t.stack.find((p) => p.date === ago(2)).v, 1, 'inside it, the ones with stats');
  assert.equal(t.series.find((p) => p.date === ago(5)).v, 1, 'before the first opens were counted: the ones with stats');
  assert.ok(t.legend && /primeiras aberturas/.test(t.legend[0].text));
  // Every other place that says new installs says the same number
  assert.equal(H.path.before.find((x) => x.label === 'Instalações novas').n, 14);
  assert.equal(H.arrive[1].rows.find((x) => x.label === 'Instalações novas').n, 14);
  assert.equal(H.open.days.find((x) => x.date === ago(1)).fresh, 6, 'the day-by-day table: first opens');
  assert.ok(H.open.newFrom);
  assert.ok(!H.changes.some((c) => /instalaç(ão|ões) nova/.test(c.text)), '"menos 5 do que na semana anterior" was two different counts');
});

test('Resumo: once both weeks have the first opens in every day, the new installs are compared again', async () => {
  const DB = seed([[3, 1, 'usb', { first_start: 1, accounts: 1 }, '1.2.3']], { now: NOW });
  for (let d = 0; d <= 20; d++) checks(DB, d, 6);
  firsts(DB, [...Array(16)].map((_, i) => [i, i <= 7 ? 3 : 2]));
  const t = buildHome({ B: await brief(DB) }).tiles.find((x) => x.id === 'new');
  assert.equal(t.value, 21);
  assert.equal(t.prev, 14);
  assert.equal(t.sub, '1 com estatísticas');
  assert.deepEqual(t.delta, { dir: 'up', text: '+7' });
});

test('Resumo: a brief with no first-open count keeps the new installs with stats as before', async () => {
  const DB = seed([[3, 1, 'usb', { first_start: 1, accounts: 1 }, '1.2.3'], [10, 2, 'usb', { first_start: 1, accounts: 1 }, '1.2.3']], { now: NOW });
  const B = await brief(DB);
  const t = buildHome({ B }).tiles.find((x) => x.id === 'new');
  assert.equal(t.value, B.kpis.new_installs.d7);
  assert.equal(t.prev, B.kpis.new_installs.prev7);
  assert.equal(t.stack, undefined);
  assert.match(t.what, /enviam estatísticas/);
});

test('Resumo: the signals with no ID are apps used, never people; what counts only the installs with stats says so', async () => {
  const B = await brief(await dec16());
  const H = buildHome({ B });
  const a = H.tiles.find((x) => x.id === 'active');
  assert.equal(a.label, 'Apps usadas por dia');
  assert.match(a.sub, /sinais sem ID/);
  assert.doesNotMatch(H.headline.text, /pessoa/);
  assert.match(H.headline.text, /apps? usadas? por dia/);
  assert.match(H.tiles.find((x) => x.id === 'matches').what, /só de quem envia estatísticas/);
  assert.equal(H.wins.today[0].label, 'apps usadas hoje, até agora');
  // The Impact block counts installs with stats only: every label of people says it
  const rows = [{ day: ago(1), id: 'a', ts: 1, app: '1.2.3', country: 'PT' }, { day: ago(2), id: 'b', ts: 1, app: '1.2.3', country: 'PT' }];
  const X = buildImpact({ I: impactFrom({ rows, firsts: [], today: ago(0), kept: ago(89) }), B });
  for (const x of X.active) assert.match(x.sub, /com estatísticas/, x.id);
});

// ------------------------------------------------ the arrows and the averages
test('Resumo: an average against another keeps its decimal; "↑ +0" from rounding is gone', async () => {
  const { delta } = await import('../dashboard/v5/model.js');
  assert.deepEqual(delta(7.1, 6.9), { dir: 'up', text: '+0,2' });
  assert.deepEqual(delta(2.9, 5), { dir: 'down', text: '−2,1' });
  assert.deepEqual(delta(7, 6), { dir: 'up', text: '+1' }, 'whole counts stay whole');
});

test('Resumo: "apps usadas por dia" is the average of the same bars the chart draws; the week before is compared on its own basis', async () => {
  const B = await brief(await dec16());
  const H = buildHome({ B });
  const t = H.tiles.find((x) => x.id === 'active');
  const bars = t.series.slice(-7).map((p) => p.v);
  assert.equal(t.value, Math.round((10 * bars.reduce((a, x) => a + x, 0)) / 7) / 10, 'the bars have the first opens: so does the average');
  assert.notEqual(t.value, B.kpis.people.d7_avg, 'the brief\'s average leaves them out while the week before has none');
  assert.equal(t.delta, null, 'no arrow between two different counts');
  assert.match(t.sub, /sem as 1\.ªs aberturas, [\d,]+ contra [\d,]+ na semana anterior \(tudo comparável a partir de 28 dez\.\)/);
  assert.match(H.headline.text, new RegExp(`^${String(t.value).replace('.', ',')} apps usadas por dia`), 'the headline says the tile\'s number, with its decimal');
});
