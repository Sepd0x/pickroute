// 5 Dec. 2026 (1.2.0): what anyone could still do to the stats Worker without the app. Made-up versions in the lists and as the
// newest (W12), made-up crash summaries hiding a real crash (W3), one ID turning a vote on and off until nobody could vote (W6), the
// day's ideas closed after Hide today (W7), and a flood of ideas behind a shared mobile IP stopping that IP's reports (W10).
import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker from '../src/index.js';
import { crashReport, listCrashSeen, crashesPage, CRASH_SEEN_ROWS, CRASH_SEEN_OTHER, OVERFLOW } from '../src/crash.js';
import { knownVersion, OTHER_VERSION } from '../src/versions.js';
import { forgetIdeasMemo, moderate, HELD, IDEAS_PER_ID, IDEAS_PER_DAY, IDEAS_PER_DAY_ALL, IDEAS_VOTE_ROWS, VOTE_IDEAS_PER_ID_DAY } from '../src/ideas.js';

beforeEach(() => forgetIdeasMemo());

const ID = (i) => i.toString(16).padStart(32, '0');
const tags = (DB, stable = 'v1.1.2', test = 'v1.2.0-beta.1', at = Date.now()) => {
  DB.raw.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?) ON CONFLICT (ch) DO UPDATE SET tag = excluded.tag, at = excluded.at').run('stable', stable, at);
  DB.raw.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?) ON CONFLICT (ch) DO UPDATE SET tag = excluded.tag, at = excluded.at').run('test', test, at);
};
const req = (path, body, ip = '203.0.113.9') => new Request(`https://stats.example${path}`, {
  method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': ip }, body: JSON.stringify(body) });
const crash = (over = {}) => ({ v: 1, app: '1.1.2', kind: 'dotnet', summary: 'Fatal_X@A.b', text: 'Pickroute crash report\n', ...over });
const FAKE = '99.0.0-free.skins.at.example.lol';

// ------------------------------------------------------------ W12: versions
test('W12 report: a version newer than the newest release, or with a made-up pre-release, is kept as other', async () => {
  assert.equal(knownVersion('1.1.2', '1.2.0-beta.1'), '1.1.2');
  assert.equal(knownVersion('1.2.0-beta.1', '1.2.0-beta.1'), '1.2.0-beta.1');
  assert.equal(knownVersion('0.1.0-beta.9', '1.2.0-beta.1'), '0.1.0-beta.9');
  assert.equal(knownVersion('1.2.0', '1.2.0-beta.1'), OTHER_VERSION, 'newer than the newest');
  assert.equal(knownVersion(FAKE, null), OTHER_VERSION, 'a made-up pre-release, also with no tags known');
  assert.equal(knownVersion('1.0.0-free.skins.lol', '1.2.0'), OTHER_VERSION);
  assert.equal(knownVersion('1.3.0', null), '1.3.0', 'no tags known: only the pre-release rule');
  const DB = fakeD1();
  tags(DB);
  const env = { DB };
  for (const [i, app] of [[1, '1.1.2'], [2, FAKE], [3, '1.3.0'], [4, '1.2.0-beta.1']])
    assert.equal((await worker.fetch(req('/v1', { v: 1, id: ID(i), app, minutes: 5 }), env)).status, 204, app);
  assert.deepEqual(DB.raw.prepare('SELECT app FROM pings ORDER BY id').all().map((r) => r.app), ['1.1.2', OTHER_VERSION, OTHER_VERSION, '1.2.0-beta.1']);
  // the ideas keep it the same way
  assert.equal((await worker.fetch(req('/v1/ideas', { v: 1, id: ID(9), app: FAKE, t: 'An idea from a version that does not exist' }), env)).status, 201);
  assert.equal(DB.raw.prepare('SELECT app FROM ideas').get().app, OTHER_VERSION);
  // and other never sorts as the newest
  const { compareVersions } = await import('../src/api.js');
  assert.ok(compareVersions(OTHER_VERSION, '0.1.0-beta.2') < 0);
});

// ------------------------------------------------------------ W3: crash_seen
test('W3 crash: 500 made-up summaries from versions that don\'t exist don\'t stop a crash of a released version being counted', async () => {
  const DB = fakeD1();
  tags(DB);
  const now = Date.now();
  for (let i = 0; i < CRASH_SEEN_ROWS + 20; i++) await crashReport(req('/v1/crash', crash({ app: FAKE, summary: `Made_up_${i}@x` })), { DB }, { now });
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM crash_seen WHERE app = ? AND summary <> ?').get(OTHER_VERSION, OVERFLOW).n, CRASH_SEEN_OTHER, 'made-up versions get only their share');
  assert.equal(DB.raw.prepare('SELECT n FROM crash_seen WHERE app = ? AND summary = ?').get(OTHER_VERSION, OVERFLOW).n, CRASH_SEEN_ROWS + 20 - CRASH_SEEN_OTHER);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM crash_seen WHERE app = ?').get(FAKE).n, 0, 'the made-up version is never kept');
  // its text waits (the day's CRASH_CAP texts went to the flood, 429), its count doesn't
  await crashReport(req('/v1/crash', crash({ kind: 'native', summary: 'Fatal_Native_c0000005@wpfgfx_cor3.dll' })), { DB }, { now });
  assert.equal(DB.raw.prepare("SELECT n FROM crash_seen WHERE app = '1.1.2' AND kind = 'native' AND summary = 'Fatal_Native_c0000005@wpfgfx_cor3.dll'").get().n, 1);
});

test('W3 crash: with the day full of made-up places on a real version, a real crash still leaves its version and kind', async () => {
  const DB = fakeD1();
  tags(DB);
  const now = Date.now();
  for (let i = 0; i < CRASH_SEEN_ROWS; i++) await crashReport(req('/v1/crash', crash({ summary: `Made_up_${i}@x` })), { DB }, { now });
  await crashReport(req('/v1/crash', crash({ app: '1.1.1', kind: 'hang', summary: 'Hang@MainWindow' })), { DB }, { now });
  assert.deepEqual({ ...DB.raw.prepare('SELECT app, kind, n FROM crash_seen WHERE summary = ?').get(OVERFLOW) }, { app: '1.1.1', kind: 'hang', n: 1 });
  const html = crashesPage([], now, await listCrashSeen(DB, { now }));
  assert.match(html, /o dia estava cheio: sem sítio/);
});

test('W3 crash: a summary seen once on a released version is listed above made-up ones sent many times', async () => {
  const DB = fakeD1();
  tags(DB);
  const now = Date.now();
  await crashReport(req('/v1/crash', crash({ summary: 'Real_Once@Adb.Run' })), { DB }, { now: now - 864e5 });
  for (let k = 0; k < 2; k++) for (let i = 0; i < 50; i++) await crashReport(req('/v1/crash', crash({ app: FAKE, summary: `Push_${i}@x` })), { DB }, { now });
  const seen = await listCrashSeen(DB, { now, limit: 50 });
  assert.equal(seen[0].summary, 'Real_Once@Adb.Run');
  assert.equal(seen[0].app, '1.1.2');
  // the page lists released versions in the table and the made-up ones only as a count beside it
  const html = crashesPage([], now, seen);
  assert.match(html, /Real_Once@Adb\.Run/);
  assert.ok(!html.includes('Push_1@x') && !html.includes(FAKE));
  assert.match(html, /de versões que não existem/);
});

// ------------------------------------------------------------ W6: votes
const listed = async (E, i, t) => {
  const r = await worker.fetch(req('/v1/ideas', { v: 1, id: ID(i), app: '1.2.0', t }), E);
  E.DB.raw.prepare('UPDATE ideas SET hidden = 0 WHERE hidden = ?').run(HELD);
  forgetIdeasMemo();
  return (await r.json()).n;
};
const vote = (E, i, n, on) => worker.fetch(req('/v1/ideas/vote', { v: 1, id: ID(i), app: '1.2.0', n, on }), E);
const budget = (DB, key) => DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(key)?.rows ?? 0;

test('W6 ideas: one ID turning its vote on and off 1,000 times doesn\'t stop another ID\'s vote', async () => {
  const E = { DB: fakeD1() };
  const n = await listed(E, 1, 'Let the app pick the server with the lowest ping');
  const day = new Date().toISOString().slice(0, 10);
  const codes = [];
  for (let k = 0; k < 1000; k++) codes.push((await vote(E, 2, n, k % 2 === 0)).status);
  assert.deepEqual(codes.slice(0, 2), [200, 200], 'on, then off');
  assert.ok(codes.slice(2).every((c) => c === 429 || c === 200), 'then nothing more changes');
  assert.equal(codes.slice(2).filter((c) => c === 200).length, 499, 'only the "off" ones answer, and they change nothing');
  assert.ok(budget(E.DB, `${day}:ivotes`) < 30, `the votes' share stays almost whole (${budget(E.DB, `${day}:ivotes`)} of ${IDEAS_VOTE_ROWS})`);
  const other = await vote(E, 3, n, true);
  assert.equal(other.status, 200);
  assert.equal((await other.json()).k, 2, 'the sender\'s and the other ID\'s; the one taken back doesn\'t count');
  // the next day it can vote again
  E.DB.raw.prepare('UPDATE idea_votes SET ts = ts + 864e5 WHERE ts < 0').run();
  assert.equal((await (await vote(E, 2, n, true)).json()).k, 3);
});

test('W6 ideas: one ID changes at most VOTE_IDEAS_PER_ID_DAY ideas a day; a vote cast today can always be taken back', async () => {
  const E = { DB: fakeD1() };
  const ns = [];
  for (let i = 0; i < VOTE_IDEAS_PER_ID_DAY + 2; i++) ns.push(await listed(E, 100 + i, `A different idea number ${i} for the list`));
  const codes = [];
  for (const n of ns) codes.push((await vote(E, 7, n, true)).status);
  assert.equal(codes.filter((c) => c === 200).length, VOTE_IDEAS_PER_ID_DAY);
  assert.equal(codes.at(-1), 429);
  assert.equal((await vote(E, 7, ns[0], false)).status, 200, 'taking back a vote of today');
  assert.equal(E.DB.raw.prepare('SELECT k FROM ideas WHERE n = ?').get(ns[0]).k, 1);
});

// ------------------------------------------------------------ W7: Hide today
test('W7 ideas: after Hide today a real person can send an idea again', async () => {
  const E = { DB: fakeD1() };
  // 20 IDs, 3 ideas each: the day's 60
  for (let i = 0; i < IDEAS_PER_DAY; i++)
    assert.equal((await worker.fetch(req('/v1/ideas', { v: 1, id: ID(1000 + Math.floor(i / IDEAS_PER_ID)), app: '1.2.0', t: `Free skins at scam number ${i} for everyone` }), E)).status, 201);
  let id = 5000;
  const send = (t) => worker.fetch(req('/v1/ideas', { v: 1, id: ID(id++), app: '1.2.0', t }), E);
  assert.equal((await (await send('A real idea about the regions page')).json()).error, 'full');
  assert.equal(await moderate(E.DB, { op: 'hide-today' }), null);
  assert.equal((await send('A real idea about the regions page')).status, 201);
  // and a flood that comes back after every Hide today still stops at IDEAS_PER_DAY_ALL
  for (let round = 0; round < 5; round++) {
    await moderate(E.DB, { op: 'hide-today' });
    for (let i = 0; i < IDEAS_PER_DAY; i++) await send(`Spam round ${round} message ${i} again`);
  }
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) n FROM ideas').get().n, IDEAS_PER_DAY_ALL);
});

// ------------------------------------------------------------ W10: shared mobile IPs
const countingLimiter = (max) => { const seen = new Map(); return { seen, async limit({ key }) { const n = (seen.get(key) || 0) + 1; seen.set(key, n); return { success: n <= max }; } }; };

test('W10 per-IP limit: 20 ideas from one IP don\'t stop a report from the same IP', async () => {
  const DB = fakeD1();
  const env = { DB, RL_APP: countingLimiter(20), RL_SIDE: countingLimiter(20), RL_NET: countingLimiter(120) };
  const codes = [];
  for (let i = 0; i < 25; i++) codes.push((await worker.fetch(req('/v1/ideas', { v: 1, id: ID(50 + i), app: '1.2.0', t: `Spam idea number ${i} from one mobile IP` }), env)).status);
  assert.equal(codes.filter((c) => c === 429).length >= 5, true, 'the ideas stop at their limit');
  assert.equal((await worker.fetch(req('/v1', { v: 1, id: ID(1), app: '1.2.0', minutes: 5 }), env)).status, 204, 'the report from the same IP still goes');
  for (let i = 0; i < 25; i++) await worker.fetch(req('/v1/crash', crash({ summary: `Spam_${i}@x` })), env);
  assert.equal((await worker.fetch(req('/v1', { v: 1, id: ID(2), app: '1.2.0', minutes: 5 }), env)).status, 204, 'crash reports too');
  const wr = readFileSync(new URL('../wrangler.jsonc', import.meta.url), 'utf8');
  assert.match(wr, /"name": "RL_SIDE", "namespace_id": "1112", "simple": \{ "limit": 20, "period": 60 \}/);
  const src = readFileSync(new URL('../src/index.js', import.meta.url), 'utf8');
  assert.equal((src.match(/appAllowed\(request, env, sideLimiter\(env\)\)/g) || []).length, 4, 'ideas, crash reports, Report a problem and Delete my stats');
});

// ------------------------------------------------------------ Delete my votes past one batch; the hourly limit at the same moment
test('A6 ideas: Delete my votes with more than one batch of votes answers more, and the next request deletes the rest', async () => {
  const { voterOf, IDEAS_FORGET_MAX } = await import('../src/ideas.js');
  const E = { DB: fakeD1() };
  await worker.fetch(req('/v1/ideas', { v: 1, id: ID(77), app: '1.2.0', t: 'An idea that makes the tables' }), E);
  const voter = await voterOf(ID(78));
  const day0 = Date.parse(new Date().toISOString().slice(0, 10));
  const ins = E.DB.raw.prepare('INSERT INTO idea_votes (n, voter, ts) VALUES (?, ?, ?)');
  for (let n = 1000; n < 1000 + IDEAS_FORGET_MAX + 40; n++) ins.run(n, voter, day0 - 864e5);
  const forget = () => worker.fetch(req('/v1/ideas/forget', { v: 1, id: ID(78), app: '1.2.0' }), E);
  const first = await forget();
  assert.equal(first.status, 200);
  assert.deepEqual(await first.json(), { more: true });
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) c FROM idea_votes WHERE voter = ?').get(voter).c, 40);
  assert.equal((await forget()).status, 204);
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) c FROM idea_votes WHERE voter = ?').get(voter).c, 0);
  // the app asks again on more, and forgets its ID only at the end
  const app = readFileSync(new URL('../../../src/Core/Ideas.cs', import.meta.url), 'utf8');
  assert.match(app, /Has\(d\.RootElement, "more", out var more\)/);
});

function slowD1(ms = 3) {
  const d = fakeD1();
  const later = () => new Promise((r) => setTimeout(r, ms));
  const wrap = (s) => ({ ...s, bind: (...a) => wrap(s.bind(...a)), first: async () => { await later(); return s.first(); }, all: async () => { await later(); return s.all(); }, run: async () => { await later(); return s.run(); } });
  return { raw: d.raw, prepare: (sql) => wrap(d.prepare(sql)), batch: async (l) => { await later(); return d.batch(l); } };
}

test('A7 report: 20 reports of one install at the same moment keep at most the hour\'s limit', async () => {
  const DB = slowD1();
  const env = { DB };
  const res = await Promise.all(Array.from({ length: 20 }, () => worker.fetch(req('/v1', { v: 1, id: ID(4242), app: '1.2.0', minutes: 5, counts: { tray_open: 1 } }), env)));
  const kept = DB.raw.prepare('SELECT COUNT(*) c FROM pings WHERE id = ?').get(ID(4242)).c;
  assert.equal(kept, 6, `kept ${kept}`);
  assert.equal(res.filter((r) => r.status === 204).length, 6);
  assert.equal(res.filter((r) => r.status === 429).length, 14);
  // a refused one leaves nothing of its batch
  assert.equal(DB.raw.prepare('SELECT COUNT(*) c FROM counts WHERE id = ?').get(ID(4242)).c, 6);
});
