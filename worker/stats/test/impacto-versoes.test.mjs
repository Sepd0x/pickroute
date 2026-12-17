// 17 Dec.: the Impact's charts, read at any length: versions close together are one marker ("3 versões") whose balloon gives each
// version with its day; what a bar is is said above the chart of every app (a day, or the average per day of a week or a month); the
// chart of distinct people says its days.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { groupReleases, releaseNote, barNote, weekTitle } from '../dashboard/v5/impact-view.js';
import { markersOf, appsPeriods } from '../dashboard/v5/impact.js';

const G = { releases: [{ tag: 'v1.1.0', date: '2026-11-28' }, { tag: 'v1.2.2', date: '2026-12-10' }, { tag: 'v1.2.3', date: '2026-12-13' }, { tag: 'v1.2.4', date: '2026-12-17' }] };
const days = Array.from({ length: 61 }, (_, i) => new Date(Date.UTC(2026, 9, 18) + i * 864e5).toISOString().slice(0, 10));

test('versions: the ones that would run into each other are one marker on the newest, named by how many', () => {
  const R = markersOf(G, days);
  assert.deepEqual(R.at(-1).list, [{ v: '1.2.4', date: '2026-12-17' }], 'each marker carries its versions with their day');
  // a PC: 9 px a day, 1.2.2 to 1.2.3 is 27 px and 1.2.3 to 1.2.4 is 36 px: one marker; 1.1.0 is 108 px before, its own
  const pc = groupReleases(R, (i) => i * 9, 44);
  assert.deepEqual(pc.map((c) => c.label), ['1.1.0', '3 versões']);
  assert.equal(pc[1].i, days.indexOf('2026-12-17'), 'on the newest');
  assert.deepEqual(pc[1].list.map((x) => x.v), ['1.2.2', '1.2.3', '1.2.4']);
  // a phone: 4 px a day, 1.1.0 is 48 px from 1.2.2, still its own
  assert.deepEqual(groupReleases(R, (i) => i * 4, 44).map((c) => c.label), ['1.1.0', '3 versões']);
  assert.deepEqual(groupReleases(R, (i) => i * 3, 44).map((c) => c.label), ['4 versões'], 'closer still: one');
  // far apart: each its own, named
  assert.deepEqual(groupReleases(R, (i) => i * 40, 44).map((c) => c.label), ['1.1.0', '1.2.2', '1.2.3', '1.2.4']);
  // two versions on one day are two versions
  assert.deepEqual(groupReleases([{ i: 3, date: '2026-11-01', label: '1.1.0 e 1.1.1' }], (i) => i * 40, 44)[0].label, '2 versões');
});

test('versions: on bars per month, the versions of one month are one marker with each day in the balloon', () => {
  const H = { days: [], values: [], basis: [], fresh: [] };
  for (let d = Date.UTC(2025, 9, 1); d <= Date.UTC(2026, 11, 17); d += 864e5) { H.days.push(new Date(d).toISOString().slice(0, 10)); H.values.push(3); H.basis.push('stats'); H.fresh.push(null); }
  const P = appsPeriods(H, '2026-12-17', 'month', G);
  const c = groupReleases(P.releases, (i) => i * 50, 44);   // 50 px a month: November's 1.1.0 is its own marker
  assert.equal(c.at(-1).label, '3 versões');
  assert.equal(releaseNote(c.at(-1).list), 'Saíram 3 versões: 1.2.2 (10 dez.), 1.2.3 (13 dez.) e 1.2.4 (17 dez.)');
  assert.equal(releaseNote([{ v: '1.2.4', date: '2026-12-17' }]), 'Saiu a 1.2.4 (17 dez.)');
});

test('what a bar is, said above the chart of every app at every length; the chart of distinct people says its days', () => {
  assert.equal(barNote({ all: true }), 'Cada barra é um dia; a linha é a média dos últimos 7 dias');
  assert.equal(barNote({ all: true, unit: 'week' }), 'Cada barra é a média por dia da semana');
  assert.equal(barNote({ all: true, unit: 'month' }), 'Cada barra é a média por dia do mês');
  assert.equal(barNote({ all: false }), 'Cada barra é um dia; a linha é a média dos últimos 7 dias');
  assert.equal(weekTitle(days), 'Pessoas diferentes com estatísticas nos 7 dias até cada dia (de 18 out. a hoje)');
});
