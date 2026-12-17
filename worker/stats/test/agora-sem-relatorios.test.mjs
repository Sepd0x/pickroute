// 17 Dec., 12:33 UTC: the last report with stats from a user was at 23:00 the day before, the developer's PC reported at 00:00 to
// 02:00 and at 12:00 (EXCLUDE_IDS: left out of the numbers), and apps opened all morning with no ID (4 at 09:00, 2 at 12:00).
// The page said "não chegam dados novos da app há 13 h" in red (the open windows since the last real report passed 20, the
// developer's own among them) and Impacto hid the open apps: "Pico de hoje: 0 apps abertas" and "sem dados novos da app".
// Only a report from the current stable release and a release build (the developer's PC included) shows the public exe's path
// works: then the alarm is a warning (yellow), never silence. A dev build or another version proves nothing (a bug only in the
// stable, as in 1.2.0 and 1.2.1, would hide behind them). The open apps are their own signal and stay while they arrive.
import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { readBrief } from '../src/dashboard.js';
import { impact } from '../src/impact.js';
import { RELEASE_TAGS_DDL, forgetTagsMemo } from '../src/latest.js';
import { buildHome, openLine, statsPart, atOnceToday } from '../dashboard/v5/model.js';
import { buildImpact } from '../dashboard/v5/impact.js';

const NOW = Date.parse('2026-12-17T12:33:00Z');
const ID = (n) => n.toString(16).padStart(32, '0');
const OWN = ID(99);
const day = (t) => new Date(t).toISOString().slice(0, 10);
const ago = (n) => day(NOW - n * 864e5);
const noNet = async () => new Response('{}', { status: 503 });
const at = (iso) => Date.parse(iso);
const fresh = (b) => b.health.checks.find((c) => c.id === 'freshness');
const OWN_TODAY = ['2026-12-17T00:30:00Z', '2026-12-17T01:40:00Z', '2026-12-17T12:05:00Z'];

beforeEach(() => forgetTagsMemo());

/**
 * Users with stats on 1.2.3 until 16 Dec. 23:00; the developer's PC (OWN) at <own> on <ownApp>, a release build or a dev build
 * (<ownDev>); the stable tag <tag> (null: none kept); the open windows of 16 Dec. 23:00 to 17 Dec. 12:00 as they were.
 */
function db({ own = OWN_TODAY, ownApp = '1.2.3', ownDev = 0, tag = 'v1.2.3' } = {}) {
  const DB = fakeD1();
  const ping = DB.raw.prepare("INSERT INTO pings (day, ts, id, app, link, minutes, dev, country, mode) VALUES (?, ?, ?, ?, 'usb', 10, ?, 'PT', 'game')");
  const cnt = DB.raw.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'accounts', 1, ?)");
  for (let d = 14; d >= 1; d--) for (let k = 1; k <= 3; k++) { ping.run(ago(d), Date.parse(ago(d) + 'T12:00:00Z') + k, ID(k), '1.2.3', 0); cnt.run(ago(d), ID(k), 0); }
  ping.run('2026-12-16', at('2026-12-16T23:00:00Z'), ID(1), '1.2.3', 0); cnt.run('2026-12-16', ID(1), 0);
  for (const t of own) { ping.run(day(at(t)), at(t), OWN, ownApp, ownDev); cnt.run(day(at(t)), OWN, ownDev); }
  const uc = DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)');
  for (let d = 14; d >= 0; d--) uc.run(ago(d), 'stable', 12);
  DB.raw.exec(RELEASE_TAGS_DDL);
  if (tag) { DB.raw.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?)').run('stable', tag, NOW - 600_000); DB.raw.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?)').run('test', null, NOW - 600_000); }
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

test('17 Dec.: a report from the stable release (the developer\'s PC included) in the last 3 h: a warning, not the red alarm', async () => {
  const { B, H } = await view(db());
  const c = fresh(B);
  assert.ok(c.value > 13 * 60, 'the last real report is 13 h old');
  assert.ok(c.no_id.open_since_report >= 20, `the open windows since it pass 20 (${c.no_id.open_since_report})`);
  assert.equal(c.status, 'warn', 'yellow, never silence');
  assert.equal(c.stale_kind, 'stable_path_seen');
  assert.deepEqual(c.stable_seen, { version: '1.2.3', at: '2026-12-17T12:05:00Z' });
  assert.equal(H.status.tone, 'warn');
  const a = B.anomalies.find((x) => x.id === 'stale_data');
  assert.equal(a.severity, 'warn');
  assert.match(a.action_pt, /versão estável atual/);
});

test('17 Dec.: only dev builds, another version or no stable tag prove nothing: 32 windows of the stable and the red alarm', async () => {
  for (const [why, o] of [['a dev build of the stable version', { ownDev: 1 }], ['a release build of another version', { ownApp: '0.0.0-other' }],
    ['no stable tag kept', { tag: null }], ['the stable report older than 3 h', { own: ['2026-12-17T00:30:00Z'] }]]) {
    forgetTagsMemo();
    const { B, H } = await view(db(o));
    const c = fresh(B);
    assert.equal(c.status, 'bad', why);
    assert.notEqual(c.stale_kind, 'stable_path_seen', why);
    assert.notEqual(c.stale_kind, 'quiet_without_stats', why);
    assert.equal(H.status.tone, 'bad', why);
    assert.match(H.status.text, /^Não chegam dados novos da app há 14 horas/, why);
  }
});

test('17 Dec.: Impacto and the top keep the open apps while they arrive, also when the reports with stats are late', async () => {
  for (const o of [{}, { ownDev: 1 }]) {
    forgetTagsMemo();
    const { H, X } = await view(db(o));
    assert.equal(X.now.open, 2, 'the 2 apps of the 12:00 window, not hidden');
    assert.deepEqual([X.now.peakToday.n, X.now.peakToday.hour, X.now.peakToday.stats], [4, 9, 0], 'the 4 at 09:00, not 0');
    assert.equal(H.live.stale, false);
    assert.equal(H.live.open, 2);
    const t = H.wins.today.find((r) => /apps abertas/.test(r.pre || ''));
    assert.equal(t.text, '4');
  }
  // With nothing arriving with no ID either (no open app in the last hour), the old rule: nothing to show, no "0 now"
  forgetTagsMemo();
  const DB = db({ ownDev: 1 });
  DB.raw.exec('DELETE FROM open_windows WHERE at >= ' + at('2026-12-17T11:00:00Z'));
  const { H, X } = await view(DB);
  assert.equal(X.now.open, null);
  assert.equal(H.live.stale, true);
});

test('Texts: none with stats is "nenhuma com estatísticas", one app is singular, on the line of now and the peak alike', () => {
  assert.equal(openLine(1, null), 'app aberta agora · nenhuma com estatísticas', 'the reports with stats late');
  assert.equal(openLine(1, 0), 'app aberta agora · nenhuma com estatísticas');
  assert.equal(openLine(1, 1), 'app aberta agora · 1 com estatísticas');
  assert.equal(openLine(2, 1), 'apps abertas agora · 1 com estatísticas');
  assert.equal(openLine(128, 87), 'apps abertas agora · 87 com estatísticas');
  assert.equal(openLine(1234, 1000), 'apps abertas agora · 1000 com estatísticas'.replace('1000', new Intl.NumberFormat('pt-PT').format(1000)));
  assert.deepEqual([statsPart(0), statsPart(null), statsPart(1)], ['nenhuma com estatísticas', 'nenhuma com estatísticas', '1 com estatísticas']);
  assert.equal(atOnceToday(4, 0).label, ', nenhuma com estatísticas');
  assert.equal(atOnceToday(104, 87).label, ', 87 com estatísticas');
});

test('Brief: the definition says a new stable day can stay red until a report from it arrives (the reports still come from the one before)', async () => {
  const B = await readBrief({ DB: db(), EXCLUDE_IDS: OWN }, { now: NOW, fetchFn: noNet, definitions: true });
  assert.match(B.definitions.stale_kind, /On the day a version becomes the stable, the reports still come almost all from the one before/);
  assert.match(B.definitions.stale_kind, /can stay red until the first report from the new stable arrives/);
});
