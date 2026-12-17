// Most installs choose not to send stats, so hours with no real report can be nobody with stats opening the app while the signals
// with no ID (open apps, update checks, first opens) still arrive. The brief's freshness tells that apart from a broken path
// (quiet_without_stats), the page then keeps today's numbers, and the top says the apps open with no ID next to those with stats.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { readBrief } from '../src/dashboard.js';
import { impact } from '../src/impact.js';
import { STALE_OPEN_WINDOWS } from '../src/brief.js';
import { buildHome, openLine } from '../dashboard/v5/model.js';
import { buildImpact } from '../dashboard/v5/impact.js';

const NOW = Date.parse('2026-12-14T10:05:00Z');
const W = 1800_000;
const D0 = Date.parse('2026-12-14T00:00:00Z');
const ID = (n) => n.toString(16).padStart(32, '0');
const day = (t) => new Date(t).toISOString().slice(0, 10);
const ago = (n) => day(NOW - n * 864e5);
const noNet = async () => new Response('{}', { status: 503 });
const brief = (DB) => readBrief({ DB }, { now: NOW, fetchFn: noNet });
const fresh = (b) => b.health.checks.find((c) => c.id === 'freshness');

/** A fortnight of installs with stats, the last real report at <last>; open windows [at, n]; update checks and first opens today. */
function db({ last = Date.parse('2026-12-14T00:50:00Z'), open = [], checksToday = 0, firstToday = 0, firstTable = true } = {}) {
  const DB = fakeD1();
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, '1.2.3', 'usb', 10, 0, 'PT', 'game')");
  const cnt = DB.raw.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'accounts', 1, 0)");
  for (let d = 14; d >= 1; d--) for (let k = 1; k <= 3; k++) { ping.run(ago(d), Date.parse(ago(d) + 'T12:00:00Z') + k, ID(k)); cnt.run(ago(d), ID(k)); }
  ping.run(day(last), last, ID(1)); cnt.run(day(last), ID(1));
  const uc = DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)');
  for (let d = 14; d >= 1; d--) uc.run(ago(d), 'stable', 12);
  if (checksToday) uc.run(ago(0), 'stable', checksToday);
  if (firstTable) {
    DB.raw.exec('CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID');
    DB.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)').run(ago(3), 'stable', 2);
    if (firstToday) DB.raw.prepare('INSERT INTO first_days (day, ch, n) VALUES (?, ?, ?)').run(ago(0), 'stable', firstToday);
  }
  for (const [at, n, ch = 'stable'] of open) DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)').run(at, ch, n);
  return DB;
}
// The 18 complete half hours after the last real report (01:00 to 09:30 UTC), 1 app in each and <last> in the last one
const after = (last = 1) => [...Array(18)].map((_, i) => [D0 + (2 + i) * W, i === 17 ? last : 1]);
// 14 Dec.: 3 apps open at 00:00 UTC and 1 in each half hour from 07:00 to 09:30, the last real report at 00:50
const DEC14 = [[D0, 3], ...[14, 15, 16, 17, 18, 19].map((w) => [D0 + w * W, 1])];

test('freshness: no real report for 9 h while open apps arrive with no ID is quiet_without_stats, not an alarm', async () => {
  const b = await brief(db({ open: DEC14, checksToday: 6, firstToday: 2 }));
  const c = fresh(b);
  assert.equal(c.value, 555, 'the last real report is still said');
  assert.equal(c.status, 'ok');
  assert.equal(c.stale_kind, 'quiet_without_stats');
  assert.deepEqual(c.no_id, { open_last_hour: 2, open_since_report: 6, update_checks_today: 6, first_opens_today: 2 });
  assert.match(c.rule, new RegExp(`fewer than ${STALE_OPEN_WINDOWS}`), 'the rule is written in the check');
  assert.equal(b.health.status === 'bad', false);
  assert.ok(!b.anomalies.some((a) => a.id === 'stale_data'), 'no "dados parados" alarm');
  // Any one signal with no ID is enough: the open apps of the last hour alone, or today's update checks alone
  assert.equal(fresh(await brief(db({ open: DEC14 }))).stale_kind, 'quiet_without_stats');
  assert.equal(fresh(await brief(db({ open: [[D0, 3]], checksToday: 4 }))).stale_kind, 'quiet_without_stats');
  assert.equal(fresh(await brief(db({ open: [[D0, 3]], firstToday: 1 }))).stale_kind, 'quiet_without_stats');
});

test('freshness: open apps adding up to 20 windows since the last real report with none sending stats is still an alarm', async () => {
  // 19 after the report: quiet; 20: the path is likely broken (the window at 00:00 began before the report and does not count,
  // nor does the half hour still running)
  assert.equal(fresh(await brief(db({ open: [[D0, 9], ...after(2), [D0 + 20 * W, 5]] }))).status, 'ok');
  const b = await brief(db({ open: after(3) }));
  const c = fresh(b);
  assert.equal(c.status, 'warn', '9 h with no real report: warn as before');
  assert.notEqual(c.stale_kind, 'quiet_without_stats');
  assert.equal(c.no_id.open_since_report, 20);
  const a = b.anomalies.find((x) => x.id === 'stale_data');
  assert.ok(a, 'the alarm is on');
  assert.match(a.text_pt, /Nenhum relatório real há 9 h, com 20 sinais de apps abertas desde então\./);
  // The n of each window adds up: 10 windows of 2 apps are 20
  assert.equal(fresh(await brief(db({ open: [...Array(10)].map((_, i) => [D0 + (10 + i) * W, 2]) }))).status, 'warn');
});

test('freshness: with no signal with no ID either, the old rule stands (bad after 12 h, warn after 3 h)', async () => {
  const old = Date.parse('2026-12-13T20:00:00Z');
  // Open apps 5 h ago, none in the last hour, no update check and no first open today: nothing is arriving now
  const c = fresh(await brief(db({ last: old, open: [[D0 + 10 * W, 2]] })));
  assert.equal(c.status, 'bad');
  assert.equal(c.no_id.open_last_hour, 0);
  assert.notEqual(c.stale_kind, 'quiet_without_stats');
  assert.equal(fresh(await brief(db({ open: [] }))).status, 'warn', '9 h and nothing with no ID: warn');
  // No open_windows table (an older stats Worker): nothing to weigh, so the old rule even with update checks today
  const DB = db({ checksToday: 5 });
  DB.raw.exec('DROP TABLE open_windows');
  assert.equal(fresh(await brief(DB)).status, 'warn');
  // A real report 20 minutes ago: ok and no stale_kind, as before
  const ok = fresh(await brief(db({ last: NOW - 20 * 60_000, open: DEC14 })));
  assert.equal(ok.status, 'ok');
  assert.equal(ok.stale_kind, null);
});

test('freshness: a stats Worker down all day is bad by night, though update checks came in the morning (they have no hour)', async () => {
  // Last real report at 00:50 UTC, 4 update checks today and opens only before 01:00, then nothing; at 23:40
  const late = Date.parse('2026-12-14T23:40:00Z');
  const b = await readBrief({ DB: db({ open: [[D0, 3], [D0 + W, 1]], checksToday: 4 }) }, { now: late, fetchFn: noNet });
  const c = fresh(b);
  assert.equal(c.value, 1370);
  assert.equal(c.status, 'bad');
  assert.notEqual(c.stale_kind, 'quiet_without_stats');
  assert.equal(c.no_id.update_checks_today, 4, 'the count is still said');
  assert.ok(b.anomalies.some((a) => a.id === 'stale_data' && a.severity === 'bad'));
  // After 12 h, an app open in the last complete hour still makes it quiet
  const open = await readBrief({ DB: db({ open: [[D0, 3], [D0 + 45 * W, 1]], checksToday: 4 }) }, { now: late, fetchFn: noNet });
  assert.equal(fresh(open).stale_kind, 'quiet_without_stats');
});

test('page: quiet_without_stats keeps today\'s numbers, the "agora" and the "Hoje" row; a real alarm still hides them', async () => {
  const H = buildHome({ B: await brief(db({ open: DEC14, checksToday: 6, firstToday: 2 })) });
  assert.equal(H.status, null, 'no "Não chegam dados novos" banner');
  assert.equal(H.live.stale, false);
  const T = Object.fromEntries(H.tiles.map((t) => [t.id, t]));
  assert.notEqual(T.active.today, null, 'people today stays');
  assert.ok(H.wins.today, 'the "Hoje" row stays');
  assert.match(H.wins.today[1].text, /^2$/, 'today\'s first opens');
  const S = buildHome({ B: await brief(db({ open: after(3) })) });
  assert.ok(S.status && /Não chegam dados novos/.test(S.status.text));
  assert.ok(S.tiles.every((t) => t.today == null));
  // 17 Dec.: the open apps are their own signal: while they arrive (3 in the last hour) the top and the "Hoje" row keep them
  assert.equal(S.live.stale, false);
  assert.ok(S.wins.today);
  // Nothing arriving with no ID either: they go too, no "0 now"
  const N = buildHome({ B: await brief(db({ last: Date.parse('2026-12-13T20:00:00Z'), open: [[D0 + 10 * W, 2]] })) });
  assert.equal(N.live.stale, true);
  assert.equal(N.wins.today, null);
});

test('top: "N apps abertas agora · M com estatísticas", N from the last complete half hour and never below M', async () => {
  const DB = db({ open: [...DEC14, [D0 + 19 * W, 2, 'test']] });
  const B = await brief(DB);
  const H = buildHome({ B, L: { now: 1, inGame: 1, protectedN: 0 } });
  assert.equal(H.live.openWin, 3, 'the half hour 09:30-10:00: 1 + 2');
  assert.equal(H.live.openAt, '2026-12-14T09:30:00Z');
  assert.equal(H.live.open, 3);
  assert.equal(openLine(H.live.open, H.live.now), 'apps abertas agora · 1 com estatísticas');
  // 17 Dec.: 0 with stats is said as none, as on the peak line
  assert.equal(openLine(1, 0), 'app aberta agora · nenhuma com estatísticas');
  assert.equal(buildHome({ B, L: { now: 5, inGame: 0, protectedN: 0 } }).live.open, 5, 'more live with stats than the last window: never fewer');
  // The Impact block (the top of the page when it is there) says the same
  const X = buildImpact({ I: await impact(DB, { now: NOW }), B, L: { now: 1, inGame: 1, protectedN: 0 } });
  assert.equal(X.now.open, 3);
  assert.equal(X.now.n, 1);
  // An older brief (no app_open block): no open count, the old line
  const old = JSON.parse(JSON.stringify(B)); delete old.counting.counted.app_open;
  assert.equal(buildHome({ B: old, L: { now: 1 } }).live.open, null);
  // 17 Dec.: with the reports with stats stale for real, the top still shows the open apps while they arrive
  const S = buildHome({ B: await brief(db({ open: after(3) })) });
  assert.equal(S.live.stale, false);
  assert.equal(S.live.open, 3);
});
