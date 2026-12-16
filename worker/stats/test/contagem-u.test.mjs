// 1.1.0 (src/latest.js): the app's daily update check, GET /v1/latest?ch=stable|test. The Worker answers
// with the newest tags only, counts the request in one row per UTC day and channel (nothing else: no IP, no country, no version),
// doesn't count above the per-IP limit, refuses anything but ?ch=stable or ?ch=test, and never asks GitHub during a request (the
// dashboard Worker's cron writes the tags). The dashboard gets the counted and the estimated apart.
import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker from '../src/index.js';
import dashboard from '../src/dashboard.js';
import { pickTags, refreshTags, forgetTagsMemo, LATEST_CAP, TAGS_MAX_AGE } from '../src/latest.js';
import { countingBlock } from '../src/brief.js';

const realFetch = globalThis.fetch;
let ghCalls = 0;
beforeEach(() => { forgetTagsMemo(); ghCalls = 0; globalThis.fetch = async () => { ghCalls++; throw new Error('no network in tests'); }; });
process.on('exit', () => { globalThis.fetch = realFetch; });

const today = () => new Date().toISOString().slice(0, 10);
function db({ tags = true, at = Date.now() } = {}) {
  const DB = fakeD1();
  if (tags) {
    DB.raw.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?)').run('stable', 'v1.1.0', at);
    DB.raw.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?)').run('test', 'v1.2.0-beta.1', at);
  }
  return DB;
}
const limiter = (ok) => ({ limit: async () => ({ success: ok }) });
const req = (q, init = {}) => new Request(`https://stats.example/v1/latest${q}`, { headers: { 'cf-connecting-ip': '203.0.113.9', 'user-agent': 'CS2IPChanger/0.1' }, ...init });
const rows = (DB) => DB.raw.prepare('SELECT day, ch, n FROM update_checks ORDER BY ch').all().map((r) => ({ ...r }));

test('update check: GET /v1/latest?ch=stable answers with the two tags only, as JSON, not kept by anyone in between', async () => {
  const DB = db();
  const r = await worker.fetch(req('?ch=stable'), { DB, RL_LATEST: limiter(true) });
  assert.equal(r.status, 200);
  assert.equal(r.headers.get('content-type'), 'application/json');
  assert.equal(r.headers.get('cache-control'), 'no-store');
  assert.deepEqual(await r.json(), { stable: 'v1.1.0', test: 'v1.2.0-beta.1' });
});

test('update check: the Worker writes only (UTC day, channel, n), adding 1 in one statement, each channel apart', async () => {
  const DB = db();
  for (const q of ['?ch=stable', '?ch=stable', '?ch=test']) assert.equal((await worker.fetch(req(q), { DB, RL_LATEST: limiter(true) })).status, 200);
  assert.deepEqual(rows(DB), [{ day: today(), ch: 'stable', n: 2 }, { day: today(), ch: 'test', n: 1 }]);
  // the table has nothing else to hold: no IP, country, version, time or ID column
  assert.deepEqual(DB.raw.prepare('PRAGMA table_info(update_checks)').all().map((c) => c.name), ['day', 'ch', 'n']);
  const src = readFileSync(new URL('../src/latest.js', import.meta.url), 'utf8').replace(/\r\n/g, '\n');   // a checkout with CRLF too
  assert.match(src, /ON CONFLICT \(day, ch\) DO UPDATE SET n = n \+ 1 WHERE n < \$\{LATEST_CAP\}/);
  const fn = src.slice(src.indexOf('export async function latest('), src.indexOf('\n}\n', src.indexOf('export async function latest(')));
  assert.ok(fn.includes('(url, env,') && !/request|headers\.get|cf-connecting-ip|user-agent/i.test(fn.replace(/^\s*\/\/.*$/gm, '')), 'latest() is given the URL only, never the request');
});

test('update check: over the per-IP limit the answer is the same but nothing is added', async () => {
  const DB = db();
  const r = await worker.fetch(req('?ch=stable'), { DB, RL_LATEST: limiter(false) });
  assert.equal(r.status, 200);
  assert.deepEqual(await r.json(), { stable: 'v1.1.0', test: 'v1.2.0-beta.1' });
  assert.deepEqual(rows(DB), []);
  const cfg = readFileSync(new URL('../wrangler.jsonc', import.meta.url), 'utf8');
  assert.match(cfg, /"name": "RL_LATEST", "namespace_id": "1108"/);
  assert.match(cfg, /"observability": \{ "enabled": false, "logs": \{ "enabled": false, "invocation_logs": false \} \}/, 'the logs stay off');
});

test('update check: ch other than stable or test, a missing ch or anything more in the query is refused and not counted; only GET', async () => {
  const DB = db();
  for (const q of ['', '?ch=', '?ch=beta', '?ch=STABLE', '?ch=stable&v=1.0.1', '?ch=stable&ch=test', '?v=1.0.1', '?ch=stable&id=abc'])
    assert.equal((await worker.fetch(req(q), { DB, RL_LATEST: limiter(true) })).status, 400, q);
  assert.equal((await worker.fetch(req('?ch=stable', { method: 'POST', body: '{}' }), { DB, RL_LATEST: limiter(true) })).status, 405);
  assert.deepEqual(rows(DB), []);
});

test('update check: never a request to GitHub per request; with no tags, or tags older than 2 days, 503 and nothing counted (the app asks GitHub)', async () => {
  const DB = db();
  for (let i = 0; i < 25; i++) await worker.fetch(req('?ch=stable'), { DB, RL_LATEST: limiter(true) });
  assert.equal(ghCalls, 0);
  assert.equal(rows(DB)[0].n, 25);
  forgetTagsMemo();
  const none = db({ tags: false });
  const r = await worker.fetch(req('?ch=stable'), { DB: none, RL_LATEST: limiter(true) });
  assert.equal(r.status, 503);
  assert.deepEqual(rows(none), []);
  forgetTagsMemo();
  const old = db({ at: Date.now() - TAGS_MAX_AGE - 60_000 });
  assert.equal((await worker.fetch(req('?ch=test'), { DB: old, RL_LATEST: limiter(true) })).status, 503);
  assert.deepEqual(rows(old), []);
  assert.equal(ghCalls, 0);
});

test('update check: a day and channel stop at the cap, so the writes stay bounded whatever is sent', async () => {
  const DB = db();
  DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)').run(today(), 'stable', LATEST_CAP);
  assert.equal((await worker.fetch(req('?ch=stable'), { DB, RL_LATEST: limiter(true) })).status, 200);
  assert.equal(rows(DB)[0].n, LATEST_CAP);
});

test('update check: a database without the table yet gets it on the first request', async () => {
  const DB = db();
  DB.raw.exec('DROP TABLE update_checks');
  assert.equal((await worker.fetch(req('?ch=stable'), { DB, RL_LATEST: limiter(true) })).status, 200);
  assert.deepEqual(rows(DB), [{ day: today(), ch: 'stable', n: 1 }]);
});

const rel = (tag, { draft = false, pre = false, files = ['Pickroute.exe', 'Pickroute.exe.sha256', 'Pickroute.exe.sha256.sig'] } = {}) =>
  ({ tag_name: tag, draft, prerelease: pre, assets: files.map((name) => ({ name })) });

test('update check: the tags are picked as the app picks them: no drafts, pre-releases are the test channel, only an installable release', () => {
  const t = pickTags([rel('v1.0.1'), rel('v1.1.0'), rel('v1.2.0', { draft: true }), rel('v1.1.1', { files: ['Pickroute.exe', 'Pickroute.exe.sha256'] }),
    // Only Pickroute.exe from 1.1.0, so a release with the old name alone is not one the app can update to now
    rel('v1.1.2', { files: ['CS2IPChanger.exe', 'CS2IPChanger.exe.sha256', 'CS2IPChanger.exe.sha256.sig'] }),
    rel('v1.2.0-beta.9', { pre: true }), rel('v1.2.0-beta.10', { pre: true }), rel('latest'), rel('v9.9.9/../x')]);
  assert.deepEqual(t, { stable: 'v1.1.0', test: 'v1.2.0-beta.10' });
  assert.deepEqual(pickTags(null), { stable: null, test: null });
});

test('update check: the dashboard cron writes the tags every 10 minutes from GitHub (with the token when there is one)', async () => {
  const DB = fakeD1();
  const seen = [];
  globalThis.fetch = async (url, init) => {
    url = String(url); seen.push([url, init?.headers?.authorization || null]);
    if (url.includes('/releases?per_page=50')) return Response.json([rel('v1.1.0'), rel('v1.2.0-beta.1', { pre: true })]);
    return new Response('{}', { status: 403 });
  };
  await dashboard.scheduled({ cron: '*/10 * * * *', scheduledTime: Date.now() }, { DB, GITHUB_TOKEN: 'tok', GITHUB_REPO: 'a/b' });
  assert.deepEqual(DB.raw.prepare('SELECT ch, tag FROM release_tags ORDER BY ch').all().map((r) => ({ ...r })), [{ ch: 'stable', tag: 'v1.1.0' }, { ch: 'test', tag: 'v1.2.0-beta.1' }]);
  assert.deepEqual(seen.find(([u]) => u.includes('/releases?per_page=50')), ['https://api.github.com/repos/a/b/releases?per_page=50', 'Bearer tok']);
  // GitHub down: what was written stays, and nothing breaks
  globalThis.fetch = async () => new Response('{}', { status: 500 });
  assert.equal(await refreshTags(DB, {}, globalThis.fetch, Date.now(), 'a/b'), false);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM release_tags').get().n, 2);
});

test('update check: the dashboard\'s numbers: counted and estimated apart, the share from the 14 complete days before today, null without checks', () => {
  const day = (n) => new Date(Date.UTC(2026, 11, 20) - n * 864e5).toISOString().slice(0, 10);
  const D = []; for (let n = 29; n >= 0; n--) D.push({ date: day(n), users: 10, usersCounted: 6 });
  const UC = []; for (let n = 20; n >= 0; n--) UC.push({ day: day(n), ch: 'stable', n: 9 }, { day: day(n), ch: 'test', n: 1 });
  const S = { windows: { c7: { active: 50 }, d30: { active: 120 } } };
  const c = countingBlock({ UC, D, T: D.at(-1), Y: D.at(-2), S, L: { now: 5 }, G: { releases: [{ tag: 'v1.1.0', date: '2026-12-01', exe: 300, draft: false }, { tag: 'v1.2.0', draft: true, exe: 1 }] },
    today: day(0), yesterday: day(1), days: D.map((x) => x.date), historical: false });
  // 14 days × 6 installs on 1.1.0+ with stats ÷ 14 days × 10 checks
  assert.deepEqual({ ...c.estimated.stats_share_14d }, { value: 0.6, num: 84, den: 140, from: day(14), to: day(1), low_n: false });
  assert.equal(c.estimated.live_all, Math.round(5 / 0.6));
  assert.equal(c.estimated.d7_all, Math.round(50 / 0.6));
  assert.equal(c.estimated.d30_all, Math.round(120 / 0.6));
  assert.equal(c.counted.update_checks.yesterday, 10);
  assert.deepEqual(c.counted.github_downloads_by_version, [{ version: '1.1.0', date: '2026-12-01', exe: 300 }]);
  assert.deepEqual(c.counted.installs_with_stats, { today: 10, yesterday: 10, d7: 50, d30: 120 });
  // today's own checks never enter the share
  const c2 = countingBlock({ UC: [...UC, { day: day(0), ch: 'stable', n: 5000 }], D, T: D.at(-1), Y: D.at(-2), S, L: null, G: null, today: day(0), yesterday: day(1), days: D.map((x) => x.date), historical: false });
  assert.equal(c2.estimated.stats_share_14d.value, 0.6);
  assert.equal(c2.estimated.live_all, null);
  // no table, or no checks: no share, no estimate, and a reason
  const none = countingBlock({ UC: null, D, T: D.at(-1), Y: D.at(-2), S, L: { now: 5 }, G: null, today: day(0), yesterday: day(1), days: D.map((x) => x.date), historical: false });
  assert.equal(none.estimated.stats_share_14d.value, null);
  assert.equal(none.estimated.stats_share_14d.reason, 'table_missing');
  assert.equal(none.estimated.d7_all, null);
  assert.equal(none.counted.update_checks.reason, 'table_missing');
  // a day at the cap is said
  const capped = countingBlock({ UC: [{ day: day(3), ch: 'stable', n: LATEST_CAP }], D, T: D.at(-1), Y: D.at(-2), S, L: null, G: null, today: day(0), yesterday: day(1), days: D.map((x) => x.date), historical: false });
  assert.deepEqual(capped.counted.update_checks.at_cap, [day(3)]);
});

test('update check: the dashboard page shows the counted and the estimated apart, the formula, and the share by its name, never "consent"', () => {
  const home = readFileSync(new URL('../dashboard/v5/home.js', import.meta.url), 'utf8');
  const model = readFileSync(new URL('../dashboard/v5/model.js', import.meta.url), 'utf8');
  for (const s of ['>Contado<', '>Estimado<', 'Parte que manda estatísticas', 'A conta:', 'procuras ÷ instalações 1.1.0']) assert.ok(home.includes(s), s);
  assert.ok(!/consentimento|consent/i.test(home + model), 'never "consent rate"');
  const html = readFileSync(new URL('../dashboard/v5/index.html', import.meta.url), 'utf8');
  // nothing left the page: every section it had is still there, the new one joins them
  for (const id of ['hero', 'changes', 'welcome', 'board', 'path', 'arrive', 'journey', 'pages', 'quality', 'counting']) assert.ok(html.includes(`id="${id}"`), id);
});

test('update check: the part that sends stats never passes 100 % (14 installs with stats in 12 checks), and the page says where the difference comes from', async () => {
  const { counting } = await import('../dashboard/v5/model.js');
  const day = (n) => new Date(Date.UTC(2026, 11, 20) - n * 864e5).toISOString().slice(0, 10);
  // 14 install-days with stats and 12 checks in the 14 complete days before today
  const D = [{ date: day(3), users: 7, usersCounted: 7 }, { date: day(2), users: 7, usersCounted: 7 }, { date: day(0), users: 1, usersCounted: 1 }];
  const UC = [{ day: day(3), ch: 'stable', n: 6 }, { day: day(2), ch: 'stable', n: 6 }];
  const c = countingBlock({ UC, D, T: D.at(-1), Y: null, S: { windows: { c7: { active: 14 }, d30: { active: 14 } } }, L: { now: 3 }, G: null,
    today: day(0), yesterday: day(1), days: D.map((x) => x.date), historical: false });
  const s = c.estimated.stats_share_14d;
  assert.deepEqual([s.value, s.num, s.den, s.over_reason], [1, 14, 12, 'installs_without_checks']);
  // everyone is never fewer than those counted, and never more from a part above 1
  assert.deepEqual([c.estimated.live_all, c.estimated.d7_all, c.estimated.d30_all], [3, 14, 14]);
  const m = counting(c, day(0), { now: 3 });
  assert.equal(m.pct, '100%');
  assert.equal(m.share.over, true);
  // under 100 % nothing more is said
  const D2 = [{ date: day(2), users: 3, usersCounted: 3 }];   // 3 with stats, 6 checks that day
  const under = countingBlock({ UC, D: D2, T: D2[0], Y: null, S: {}, L: null, G: null, today: day(0), yesterday: day(1), days: [day(2)], historical: false });
  assert.equal(under.estimated.stats_share_14d.over_reason, undefined);
  assert.ok(under.estimated.stats_share_14d.value < 1);
  const home = readFileSync(new URL('../dashboard/v5/home.js', import.meta.url), 'utf8');
  assert.match(home, /s\.over \? .*Há mais instalações com estatísticas do que procuras, por isso fica em 100 %/);
});

test('update check: from 1.2.4 the brief and the page say what is counted now, and that the numbers rise by the method', async () => {
  const { DEFINITIONS } = await import('../src/brief.js');
  // 1.2.4 checks again when the app opens 12 h after the last check: "at most once in 24 hours" is no longer true
  for (const k of ['update_checks', 'people', 'stats_share_14d']) assert.doesNotMatch(DEFINITIONS[k], /at most once in 24 hours/, k);
  // the counts rise as 1.2.4 spreads: whoever reads the brief to decide is told it is the method, not growth
  for (const k of ['update_checks', 'people']) assert.match(DEFINITIONS[k], /Method change in 1\.2\.4.*rise by the method, not by growth/, k);
  assert.match(DEFINITIONS.update_checks, /at most once a UTC day/);
  const home = readFileSync(new URL('../dashboard/v5/home.js', import.meta.url), 'utf8');
  assert.doesNotMatch(home, /uma vez em 24 horas/);
  assert.match(home, /conta no máximo uma procura por dia \(/);
});
