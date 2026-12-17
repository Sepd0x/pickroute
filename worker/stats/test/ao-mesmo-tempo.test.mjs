// "Apps abertas" at once counts every app open, with stats or not, and says the part with stats. On 16 Dec. the page said "Pico de
// hoje 4 às 13:30" (the open apps, no ID) but "Recorde ao mesmo tempo 1", "1 com estatísticas no máximo ao mesmo tempo hoje" and, on
// Impacto, a peak today and ever of 1 and a chart of 1 a day: those read only the live signal of the installs with stats.
// The record never comes down, so it leaves out each release day and the day after (UTC): the install tests' clean VMs open the
// app after the tag, after the pre-release and after the stable, sometimes past midnight. Resumo and Impacto say the same record.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { seed } from './v4.test.mjs';
import { readBrief } from '../src/dashboard.js';
import { live } from '../src/api.js';
import { impact } from '../src/impact.js';
import { refreshTags } from '../src/latest.js';
import { tally, recordCandidates, releaseDaysOf, recordSkip, keepReleaseDays, readKept, RELEASE_DAYS_KEY } from '../src/totals.js';
import { buildHome, RECORD_SKIP_NOTE, tipPlace } from '../dashboard/v5/model.js';
import { buildImpact } from '../dashboard/v5/impact.js';

const NOW = Date.parse('2026-12-16T22:52:00Z');
const W = 1800_000;
const dayOf = (now, n) => new Date(now - n * 864e5).toISOString().slice(0, 10);
const ago = (n) => dayOf(NOW, n);
const noNet = async () => new Response('{}', { status: 503 });
const at = (iso) => Date.parse(iso);

/** Today: 4 apps open at 13:30, 2 most of the day; 1 with stats live now and in each hour. The day before: 3 at once. */
function dayAt(now) {
  const DB = seed([[0, 1, 'usb', { accounts: 1 }, '1.2.3'], [1, 2, 'usb', { accounts: 1 }, '1.2.3']], { now });
  const ow = DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)');
  const d0 = Date.parse(dayOf(now, 0) + 'T00:00:00Z');
  for (let w = 20; w <= 44; w++) ow.run(d0 + w * W, 'stable', w === 27 ? 4 : 2);
  ow.run(d0 - 864e5 + 30 * W, 'stable', 3);
  DB.raw.prepare('INSERT INTO live (id, ts, app, mode, link, screen, cs2, prot, tray, dev, real) VALUES (?, ?, ?, ?, ?, ?, 1, 0, 0, 0, 1)').run('k1', now - 5 * 60_000, '1.2.3', 'game', 'usb', 'home');
  const lh = DB.raw.prepare('INSERT INTO live_hourly (hour, dev, n, game, prot) VALUES (?, 0, 1, 1, 0)');
  for (let h = 30; h >= 0; h--) lh.run(Math.floor(now / 3600_000) - h);
  return DB;
}
const view = async (DB, now) => {
  const B = await readBrief({ DB }, { now, fetchFn: noNet });
  const L = await live(DB, { dev: false, now });
  return { B, L, H: buildHome({ B, L }), X: buildImpact({ I: await impact(DB, { now }), B, L }) };
};

test('Resumo: the peak today and the record count every app open, with the part with stats said', async () => {
  const { H } = await view(dayAt(NOW), NOW);
  const t = H.wins.today.find((r) => /apps abertas/.test(r.pre || ''));
  assert.deepEqual([t.pre, t.text, t.label], ['Pico de apps abertas hoje:', '4', ', 1 com estatísticas'], 'the 4 at 13:30, not the 1 with stats');
  const rec = H.wins.cards.find((c) => c.id === 'record_once');
  assert.deepEqual([rec.label, rec.text, rec.sub, rec.note], ['Recorde de apps abertas', '4', 'com e sem estatísticas, a 16 dez.', RECORD_SKIP_NOTE]);
  assert.equal(RECORD_SKIP_NOTE, 'Exclui o dia de cada lançamento e o seguinte (atividade de teste).');
  // The top's "agora" says the same peak
  assert.deepEqual([H.live.peakToday, H.live.peakTodayStats], [4, 1]);
});

test('Record: a release day and the day after never count (a VM at 00:30 UTC the next day); a peak two days after does', () => {
  // The 1.2.4: the tag (draft) made on 17 Dec. at 20:00, the pre-release on 20 Dec., the stable changed on 23 Dec.
  const days = releaseDaysOf([{ created_at: '2026-12-17T20:00:00Z', published_at: '2026-12-20T10:00:00Z', updated_at: '2026-12-23T09:00:00Z' }, { created_at: 'x' }]);
  assert.deepEqual(days, ['2026-12-17', '2026-12-20', '2026-12-23']);
  const skip = recordSkip(days);
  assert.deepEqual([...skip].sort(), ['2026-12-17', '2026-12-18', '2026-12-20', '2026-12-21', '2026-12-23', '2026-12-24']);
  const peaks = new Map([['2026-12-17', { n: 9, at: at('2026-12-17T21:00:00Z') }], ['2026-12-18', { n: 8, at: at('2026-12-18T00:30:00Z') }], ['2026-12-19', { n: 3, at: at('2026-12-19T13:00:00Z') }]]);
  const c = recordCandidates({ days: [], openPeaks: peaks, live: null, until: '2026-12-19', skip });
  assert.deepEqual(c.at_once, { n: 3, at: '2026-12-19T13:00:00Z', source: 'open' });
  // Without the rule, the VMs were the record
  assert.equal(recordCandidates({ days: [], openPeaks: peaks, until: '2026-12-19' }).at_once.n, 9);
  // The live count with stats on a release day is passed over too: the next highest hour counts
  const lv = recordCandidates({ days: [], live: [{ n: 5, at: at('2026-12-18T00:00:00Z') }, { n: 2, at: at('2026-12-19T08:00:00Z') }], until: '2026-12-19', skip });
  assert.deepEqual(lv.at_once, { n: 2, at: '2026-12-19T08:00:00Z', source: 'live' });
});

test('Record: the cron keeps the release days from GitHub\'s list; the page, Impacto and the nightly tally leave them out', async () => {
  const N19 = Date.parse('2026-12-19T22:52:00Z');
  const DB = dayAt(N19);
  // 17 Dec. (tag) 10 at once and 18 Dec. 00:30 (a VM past midnight) 8: neither is the record; 19 Dec. 4 is
  const ow = DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)');
  ow.run(at('2026-12-17T21:00:00Z'), 'stable', 10); ow.run(at('2026-12-18T00:30:00Z'), 'test', 8);
  const list = [{ tag_name: 'v1.2.4', draft: false, prerelease: false, created_at: '2026-12-17T20:00:00Z', published_at: '2026-12-17T20:10:00Z', updated_at: '2026-12-17T20:10:00Z' },
    { tag_name: 'v1.2.3', draft: false, prerelease: false, created_at: '2026-12-13T16:00:00Z', published_at: '2026-12-13T16:53:00Z', updated_at: '2026-12-13T16:53:00Z' }];
  const gh = async () => new Response(JSON.stringify(list), { status: 200, headers: { 'content-type': 'application/json' } });
  await refreshTags(DB, {}, gh, N19, 'o/r', (l) => keepReleaseDays(DB, l, N19));
  assert.deepEqual((await readKept(DB)).releases, ['2026-12-13', '2026-12-17']);
  assert.ok(DB.raw.prepare('SELECT 1 FROM memo WHERE k = ?').get(RELEASE_DAYS_KEY));
  const { H, X } = await view(DB, N19);
  const rec = H.wins.cards.find((c) => c.id === 'record_once');
  assert.deepEqual([rec.text, rec.sub], ['4', 'com e sem estatísticas, a 19 dez.']);
  assert.equal(X.now.peakEver.n, 4, 'Impacto says the Resumo\'s record');
  assert.equal(X.now.peakEver.date, '2026-12-19');
  // The chart by day still shows the release days as they were
  assert.equal(X.now.peakDays.find((d) => d.date === '2026-12-17').v, 10);
  const k = await tally(DB, N19 + 864e5);
  assert.deepEqual([k.records.at_once.n, k.records.at_once.source], [4, 'open']);
  // Only goes up: a list without the old release keeps its day
  await keepReleaseDays(DB, [list[0]], N19);
  assert.deepEqual((await readKept(DB)).releases, ['2026-12-13', '2026-12-17']);
});

test('Impacto: the peak today and the chart by day count every app open, the part with stats beside; the record is the Resumo\'s', async () => {
  const { H, X } = await view(dayAt(NOW), NOW);
  assert.deepEqual([X.now.peakToday.n, X.now.peakToday.stats, X.now.peakToday.hour], [4, 1, 13]);
  const today = X.now.peakDays.at(-1), yday = X.now.peakDays.at(-2);
  assert.deepEqual([today.date, today.v, today.stats], [ago(0), 4, 1]);
  assert.deepEqual([yday.v, yday.stats], [3, 1]);
  assert.equal(X.now.peakDays.length, 14);
  assert.equal(X.now.peakEver.n, Number(H.wins.cards.find((c) => c.id === 'record_once').text));
});

test('Balão: at 380 px, on the rightmost bar, the whole tooltip stays inside the visible window, at its own size', () => {
  // The rightmost bar of the chart at x 368 of a 380 px window; the tooltip 141 x 99 px ("Com estatísticas: 140")
  const vw = 380, vh = 800, w = 141, h = 99;
  for (const x of [368, 379, 200, 4]) {
    const p = tipPlace({ x, y: 300, w, h, vw, vh });
    assert.ok(p.left >= 0 && p.left + w <= vw, `x ${x}: left ${p.left}, right ${p.left + w} inside ${vw}`);
    assert.ok(p.top >= 0 && p.top + h <= vh);
  }
  assert.equal(tipPlace({ x: 368, y: 300, w, h, vw, vh }).left, vw - w - 8, 'near the right edge it opens to the left');
  assert.equal(tipPlace({ x: 200, y: 300, w, h, vw, vh }).left, 200 - w / 2, 'with room it stays centred on the bar');
  // No room above the bar (the chart at the top of the window): it comes down inside the window, never cut at the top
  assert.equal(tipPlace({ x: 200, y: 40, w, h, vw, vh }).top, 8);
  // The page scrolled: the same place, in page coordinates
  assert.deepEqual(tipPlace({ x: 368, y: 300, w, h, vw, vh, sx: 0, sy: 1500 }), { left: vw - w - 8, top: 300 - h + 1500 });
  // A window narrower than the tooltip: its start (the day and the total) stays in view, the letters keep their size
  assert.equal(tipPlace({ x: 100, y: 300, w: 300, h, vw: 280, vh }).left, 8);
});
