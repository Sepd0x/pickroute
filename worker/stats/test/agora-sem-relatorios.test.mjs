// 17 Dec., 12:33 UTC: the last report with stats from a user was at 23:00 the day before, the developer's PC reported at 00:00 to
// 02:00 and at 12:00 (EXCLUDE_IDS: left out of the numbers), and apps opened all morning with no ID (4 at 09:00, 2 at 12:00).
// The page said "não chegam dados novos da app há 13 h" (the open windows since the last real report passed 20, the developer's
// own among them) and Impacto hid the open apps: "Pico de hoje: 0 apps abertas" and "sem dados novos da app".
// The developer's report shows the path works; the open apps are their own signal and stay on the page while they arrive.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { readBrief } from '../src/dashboard.js';
import { impact } from '../src/impact.js';
import { buildHome } from '../dashboard/v5/model.js';
import { buildImpact } from '../dashboard/v5/impact.js';

const NOW = Date.parse('2026-12-17T12:33:00Z');
const W = 1800_000;
const ID = (n) => n.toString(16).padStart(32, '0');
const OWN = ID(99);
const day = (t) => new Date(t).toISOString().slice(0, 10);
const ago = (n) => day(NOW - n * 864e5);
const noNet = async () => new Response('{}', { status: 503 });
const at = (iso) => Date.parse(iso);
const fresh = (b) => b.health.checks.find((c) => c.id === 'freshness');

/** Users with stats until 16 Dec. 23:00; the developer's PC (OWN) at <own> (times); the open windows of 16 Dec. 23:00 to 17 Dec. 12:00. */
function db({ own = ['2026-12-17T00:30:00Z', '2026-12-17T01:40:00Z', '2026-12-17T12:05:00Z'] } = {}) {
  const DB = fakeD1();
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, '1.2.3', 'usb', 10, 0, 'PT', 'game')");
  const cnt = DB.raw.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'accounts', 1, 0)");
  for (let d = 14; d >= 1; d--) for (let k = 1; k <= 3; k++) { ping.run(ago(d), Date.parse(ago(d) + 'T12:00:00Z') + k, ID(k)); cnt.run(ago(d), ID(k)); }
  ping.run('2026-12-16', at('2026-12-16T23:00:00Z'), ID(1)); cnt.run('2026-12-16', ID(1));
  for (const t of own) { ping.run(day(at(t)), at(t), OWN); cnt.run(day(at(t)), OWN); }
  const uc = DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)');
  for (let d = 14; d >= 0; d--) uc.run(ago(d), 'stable', 12);
  const ow = DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)');
  const rows = [['16 23:00', 1, 1], ['16 23:30', 1, 1], ['17 00:00', 0, 1], ['17 00:30', 0, 1], ['17 01:00', 0, 1], ['17 01:30', 0, 1], ['17 02:00', 1, 1], ['17 02:30', 1, 0],
    ['17 03:00', 1, 0], ['17 05:00', 1, 0], ['17 06:30', 2, 0], ['17 07:00', 1, 0], ['17 07:30', 1, 0], ['17 08:00', 1, 0], ['17 08:30', 2, 0], ['17 09:00', 4, 0],
    ['17 09:30', 1, 0], ['17 10:00', 2, 0], ['17 10:30', 1, 0], ['17 11:30', 2, 0], ['17 12:00', 2, 0]];
  for (const [t, s, x] of rows) {
    const a = at(`2026-12-${t.slice(0, 2)}T${t.slice(3)}:00Z`);
    if (s) ow.run(a, 'stable', s);
    if (x) ow.run(a, 'test', x);
  }
  return DB;
}
const view = async (DB) => {
  const B = await readBrief({ DB, EXCLUDE_IDS: OWN }, { now: NOW, fetchFn: noNet });
  return { B, H: buildHome({ B }), X: buildImpact({ I: await impact(DB, { now: NOW, exclude: [OWN] }), B }) };
};

test('17 Dec.: a report from the developer\'s PC in the last 3 h shows the path works: no "não chegam dados" banner', async () => {
  const { B, H } = await view(db());
  const c = fresh(B);
  assert.ok(c.value > 13 * 60, 'the last real report is 13 h old');
  assert.ok(c.no_id.open_since_report >= 20, `the open windows since it pass 20 (${c.no_id.open_since_report})`);
  assert.equal(c.status, 'ok');
  assert.equal(c.stale_kind, 'quiet_without_stats');
  assert.equal(H.status, null, 'no banner');
});

test('17 Dec.: with no report from any PC for 3 h, 20 open windows with none sending stats are still the alarm', async () => {
  const { B, H } = await view(db({ own: ['2026-12-17T00:30:00Z'] }));
  const c = fresh(B);
  assert.equal(c.status, 'bad');
  assert.notEqual(c.stale_kind, 'quiet_without_stats');
  assert.match(H.status.text, /^Não chegam dados novos da app há 14 horas/);
});

test('17 Dec.: Impacto and the top keep the open apps while they arrive, also when the reports with stats are late', async () => {
  for (const own of [undefined, ['2026-12-17T00:30:00Z']]) {
    const { H, X } = await view(db(own ? { own } : {}));
    assert.equal(X.now.open, 2, 'the 2 apps of the 12:00 window, not hidden');
    assert.deepEqual([X.now.peakToday.n, X.now.peakToday.hour, X.now.peakToday.stats], [4, 9, 0], 'the 4 at 09:00, not 0');
    assert.equal(H.live.stale, false);
    assert.equal(H.live.open, 2);
    const t = H.wins.today.find((r) => /apps abertas/.test(r.pre || ''));
    assert.equal(t.text, '4');
  }
  // With nothing arriving with no ID either (no open app in the last hour), the old rule: nothing to show, no "0 now"
  const DB = db({ own: ['2026-12-17T00:30:00Z'] });
  DB.raw.exec("DELETE FROM open_windows WHERE at >= " + at('2026-12-17T11:00:00Z'));
  const { H, X } = await view(DB);
  assert.equal(X.now.open, null);
  assert.equal(H.live.stale, true);
});
