// The Resumo (dashboard/v5) says one unit per number, by its right name: the new installs are the first opens (everyone, 1.2.3 on)
// with the ones that send stats inside them; the signals with no ID are apps used, never people; what only counts the installs that
// send stats says so. Before, "4 instalações novas" counted only who chose Send while the first opens of the same days were 11.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { seed } from './v4.test.mjs';
import { readBrief } from '../src/dashboard.js';
import { buildHome, NEW_LEGEND } from '../dashboard/v5/model.js';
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

// ------------------------------------------------ percentages with their base, sentences by their numbers
test('Resumo: the part that sends stats is counted on the new installs (1 of 11), not estimated from the old ones\' days of use', async () => {
  const H = buildHome({ B: await brief(await dec16()) });
  const { note, ...ns } = H.counting.newShare;
  assert.deepEqual(ns, { from: ago(2), to: ago(1), first: 11, withStats: 1, text: '9% (1 de 11)' });
  assert.match(note, /máquinas de teste/, 'the first opens have the test machines in: said where the share is read');
  assert.match(NEW_LEGEND[0].text, /máquinas de teste/, 'and in the legend of the new installs');
});

test('Resumo: the day-after return of the last 14 days is said next to the 30 days\'', async () => {
  // Three new installs 20 days ago that came back the day after, two 5 days ago that did not
  const rows = [];
  for (const k of [1, 2, 3]) rows.push([20, k, 'usb', { first_start: 1, accounts: 1 }, '1.2.2'], [19, k, 'usb', { accounts: 1 }, '1.2.2']);
  for (const k of [4, 5]) rows.push([5, k, 'usb', { first_start: 1, accounts: 1 }, '1.2.3']);
  const B = await brief(seed(rows, { now: NOW }));
  assert.deepEqual([B.kpis.retention_d1.num, B.kpis.retention_d1.den], [3, 5]);
  assert.deepEqual([B.kpis.retention_d1_14d.num, B.kpis.retention_d1_14d.den], [0, 2]);
  const H = buildHome({ B });
  assert.equal(H.path.back[0].note, 'últimos 30 dias; dos últimos 14, 0 de 2');
  assert.equal(H.path.back[1] && H.path.back[1].note, 'dias 7 a 13; últimos 30 dias');
  const X = buildImpact({ I: impactFrom({ rows: [{ day: ago(1), id: 'a', ts: 1, app: '1.2.3', country: 'PT' }], firsts: [], today: ago(0), kept: ago(89) }), B });
  assert.match(X.retention[0].note, /das novas dos últimos 14 dias, 0 de 2$/);
});

test('Resumo: "não escolheram regiões nem ligaram o telemóvel" is the stuck bucket (2 of 8), and the doors are said by their numbers', async () => {
  const B = await brief(await dec16());
  const A = B.funnel.activation;
  A.steps = [{ id: 'first_start', n: 8 }, { id: 'phone_seen', n: 1 }, { id: 'protected', n: 0 }, { id: 'first_match', n: 0 }];
  Object.assign(A.regions, { n: 5, match: 0 }); Object.assign(A.played, { n: 0 }); Object.assign(A.activated, { n: 5 });
  B.stuck.buckets = [{ id: 'never_phone', n: 2 }, { id: 'phone_not_protected', n: 1 }, { id: 'protected_no_match', n: 5 }, { id: 'reached_match', n: 0 }];
  B.funnel.doors = { measured: true, shown: 27, regions: 10, phone: 2, tour: 5, later: 10 };
  const H = buildHome({ B });
  assert.ok(H.path.lines.includes('2 de 8 abriram a app e não escolheram regiões nem ligaram o telemóvel.'), H.path.lines.join(' | '));
  assert.match(H.journey.note, /^A maior parte escolheu regiões \(5\) e não jogou com a app aberta/);
  assert.doesNotMatch(H.journey.note, /proteção \(/, 'no one turned the protection on: it is not said');
  assert.match(H.journey.doors, /^Na pergunta do primeiro arranque, nos últimos 30 dias:/);
});

// ------------------------------------------------ the same days in each block, the whole list, the alarm on the new installs
test('Resumo: 15 downloads yesterday with 5 first opens and nobody choosing Send is no "zero new installs" alarm', async () => {
  const mk = (withFirsts) => {
    const DB = seed([[0, 1, 'usb', { accounts: 1 }, '1.2.3']], { now: NOW });
    const gh = DB.raw.prepare('INSERT INTO gh_daily (day, kind, name, n) VALUES (?, ?, ?, ?)');
    gh.run(ago(1), 'asset', 'v1.2.3/Pickroute.exe', 100); gh.run(ago(0), 'asset', 'v1.2.3/Pickroute.exe', 115);
    if (withFirsts) firsts(DB, [[1, 5]]);
    return DB;
  };
  const ids = async (DB) => (await brief(DB)).anomalies.map((a) => a.id);
  assert.ok((await ids(mk(false))).includes('zero_new_after_downloads'), 'no first opens and no new with stats: the alarm rings');
  assert.ok(!(await ids(mk(true))).includes('zero_new_after_downloads'), '5 first opens are new installs');
});

test('Resumo: the downloads per version add up to every version: the newest 12, then one line with the rest', async () => {
  const { byVersion } = await import('../dashboard/v5/model.js');
  const list = [...Array(14)].map((_, i) => ({ version: `0.1.0-beta.${i + 1}`, date: `2026-11-${String(i + 1).padStart(2, '0')}`, exe: 10 }));
  const l = byVersion(list);
  assert.equal(l.length, 13);
  assert.equal(l[0].name, 'beta.14', 'the newest first, by date');
  assert.deepEqual(l.at(-1), { name: 'Outras versões (2)', date: null, n: 20, rest: true });
  assert.equal(l.reduce((a, x) => a + x.n, 0), 140);
});

test('Resumo: versions and countries are of the complete days, the same as "Por semana" and "Por mês" next to them', () => {
  const rows = [{ day: ago(0), id: 'a', ts: 9, app: '1.2.4', country: 'FI' }, { day: ago(1), id: 'a', ts: 5, app: '1.2.3', country: 'PT' }, { day: ago(1), id: 'b', ts: 5, app: '1.2.2', country: 'BR' }];
  const I = impactFrom({ rows, firsts: [], today: ago(0), kept: ago(89) });
  assert.deepEqual([I.versions.from, I.versions.to], [I.wau.from, I.wau.to]);
  assert.deepEqual([I.countries.from, I.countries.to], [I.mau.from, I.mau.to]);
  assert.deepEqual(I.versions.list.map((x) => x.name).sort(), ['1.2.2', '1.2.3'], 'today\'s report is not in the week');
  assert.equal(I.versions.of, I.wau.n);
});

test('Resumo: the stars of a day are the next day\'s picture, as the Impact chart has them', async () => {
  const B = await brief(await dec16());
  const G = { stars: 30, history: { days: [{ day: ago(2), stars: 20 }, { day: ago(1), stars: 25 }, { day: ago(0), stars: 27 }] } };
  const s = buildHome({ B, G }).tiles.find((x) => x.id === 'stars').series;
  assert.equal(s.find((p) => p.date === ago(1)).v, 27, 'the picture of today (03:07) is the total at the end of yesterday');
  assert.equal(s.find((p) => p.date === ago(2)).v, 25);
});

test('Resumo: where the visits come from is of the 7 complete days, as the pages and countries next to it', async () => {
  const DB = await dec16();
  const site = DB.raw.prepare("INSERT INTO site (day, page, ref, country, event, n) VALUES (?, '/', ?, 'PT', 'view', ?)");
  site.run(ago(0), 'today.example', 9); site.run(ago(1), 'yesterday.example', 2); site.run(ago(8), 'old.example', 4);
  const refs = (await brief(DB)).acquisition.top_site_refs_d7.map((r) => r.host);
  assert.deepEqual(refs, ['yesterday.example']);
});

// ------------------------------------------------ the five numbers of the week
test('Resumo: the five numbers of the week, each with its unit, its days and its base, never a made-up 0', async () => {
  const B = await brief(await dec16());
  const A = B.funnel.activation;
  A.steps = [{ id: 'first_start', n: 8 }, { id: 'phone_seen', n: 1 }, { id: 'protected', n: 0 }, { id: 'first_match', n: 0 }];
  Object.assign(A.regions, { n: 5, match: 0 }); Object.assign(A.played, { n: 0 }); Object.assign(A.activated, { n: 5 });
  B.kpis.crash_free_sessions_7d = { value: 1, num: 26, den: 26, low_n: true };
  const F = buildHome({ B }).five;
  assert.deepEqual(F.map((x) => x.id), ['new', 'active', 'activated', 'played', 'crash']);
  const by = Object.fromEntries(F.map((x) => [x.id, x]));
  assert.equal(by.new.text, '14');
  assert.match(by.new.sub, /^1\.ª abertura, 9 dez\. a 15 dez\.; 4 com estatísticas$/);
  assert.equal(by.active.text, String(B.kpis.active_installs.d7));
  assert.match(by.active.sub, /sem estimativa/);
  assert.equal(by.activated.text, '5 de 8', 'under 10 in the base: the count, not a percentage');
  assert.match(by.activated.sub, /de 8 com estatísticas que instalaram/, 'its base is the new installs with stats, not the 14 first opens beside it');
  assert.match(by.played.sub, /com estatísticas/);
  assert.match(by.activated.sub, /que instalaram de \d+ dez\. a \d+ dez\./);
  assert.equal(by.played.text, '0 de 8');
  assert.equal(by.crash.text, '26 de 26');
  assert.equal(by.active.label, 'Instalações com estatísticas', 'not "ativas": they are the installs that sent stats in those days');
  // No source, no number: the place stays, said as no data
  delete B.kpis.crash_free_sessions_7d;
  const G = buildHome({ B }).five;
  assert.equal(G.length, 5, 'always five places');
  assert.deepEqual([G[4].text, G[4].none], ['Sem dados', true]);
  const E = buildHome({ B: await brief(seed([], { now: NOW })) }).five;
  assert.deepEqual(E.map((x) => x.text), ['0', '0', 'Sem dados', 'Sem dados', 'Sem dados'], 'a counted 0 is a 0; what has no source is said so');
});

// ------------------------------------------------ from the review
test('Resumo: first opens only today leave the week as it was (with stats, compared); today says them', async () => {
  const DB = seed([[0, 300, 'usb', { accounts: 1 }, '1.2.3'], [3, 1, 'usb', { first_start: 1, accounts: 1 }, '1.2.3'], [10, 2, 'usb', { first_start: 1, accounts: 1 }, '1.2.3']], { now: NOW });
  firsts(DB, [[0, 3]]);
  const B = await brief(DB);
  const t = buildHome({ B }).tiles.find((x) => x.id === 'new');
  assert.equal(t.value, B.kpis.new_installs.d7);
  assert.equal(t.prev, B.kpis.new_installs.prev7, 'both weeks are the same thing: compared');
  assert.match(t.what, /enviam estatísticas/);
  assert.equal(t.today, 3);
});

test('Resumo: an older brief with who played but no "used a door" never says played as "no door"', async () => {
  const B = await brief(await dec16());
  const A = B.funnel.activation;
  A.steps = [{ id: 'first_start', n: 8 }, { id: 'phone_seen', n: 1 }, { id: 'protected', n: 0 }, { id: 'first_match', n: 0 }];
  Object.assign(A.regions, { n: 5, match: 0 }); Object.assign(A.played, { n: 0 }); delete A.activated;
  delete B.stuck;
  const H = buildHome({ B });
  assert.ok(!H.path.lines.some((l) => /nenhuma das portas/.test(l)), H.path.lines.join(' | '));
});

test('Resumo: one new install today is said in the singular', async () => {
  const t = buildHome({ B: await brief(await dec16()) }).wins.today;
  assert.ok(t.some((x) => x.text === '1' && x.label === 'instalação nova hoje (1.ª abertura)'), JSON.stringify(t));
});
