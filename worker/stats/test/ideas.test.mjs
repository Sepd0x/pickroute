// Feature ideas (src/ideas.js on the stats Worker, src/ideas-admin.js on the dashboard): send, list, vote, take a vote back, Delete my
// votes; the text cleaning (shared cases with the app's tests), one vote per install, the per-install and per-day limits, the
// ideas' own daily budget, and the moderation (state, hide, merge, edit) only from the dashboard's own page behind Access.
import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker, { DAILY_ROWS, FORGET_ROWS, SITE_ROWS } from '../src/index.js';
import { ideasApi } from '../src/ideas-admin.js';
import {
  cleanIdea, normIdea, voterOf, forgetIdeasMemo, ideasRoute, IDEAS_VOTE_ROWS, IDEAS_FORGET_ROWS, VOTES_PER_IDEA_DAY, IDEAS_ROWS, IDEAS_PER_ID, IDEAS_PER_DAY, IDEA_MAX, IDEAS_DDL, IDEAS_TRIGGERS, HOLD_NEW, HELD,
} from '../src/ideas.js';
import { LATEST_CAP } from '../src/latest.js';

beforeEach(() => forgetIdeasMemo());

const cases = JSON.parse(readFileSync(new URL('./ideas-cases.json', import.meta.url), 'utf8')).cases;
const ID = (i) => i.toString(16).padStart(32, '0');
const env = (DB = fakeD1()) => ({ DB });
const post = (E, path, body, headers = {}) => worker.fetch(new Request(`https://stats.example${path}`, {
  method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.9', ...headers }, body: typeof body === 'string' ? body : JSON.stringify(body),
}), E);
const list = async (E) => (await (await worker.fetch(new Request('https://stats.example/v1/ideas'), E)).json()).ideas;
// HOLD_NEW: a new idea waits for the dashboard. send() is an idea the dashboard then showed (most tests are about listed ones);
// sendHeld() leaves it waiting.
const sendHeld = (E, i, t) => post(E, '/v1/ideas', { v: 1, id: ID(i), app: '1.2.0', t });
const send = async (E, i, t) => {
  const r = await sendHeld(E, i, t);
  E.DB.raw.prepare('UPDATE ideas SET hidden = 0 WHERE hidden = ?').run(HELD);
  forgetIdeasMemo();
  return r;
};
const vote = (E, i, n, on = true) => post(E, '/v1/ideas/vote', { v: 1, id: ID(i), app: '1.2.0', n, on });

test('ideas: the cleaning gives what the shared cases say (the app checks the same file)', () => {
  assert.ok(cases.length >= 15);
  for (const c of cases) {
    const r = cleanIdea(c.in);
    assert.equal(r.why, c.why, `why for ${JSON.stringify(c.in)}`);
    if (c.why !== 'long') assert.equal(r.t, c.out, `text for ${JSON.stringify(c.in)}`);
  }
  assert.equal(cleanIdea('x'.repeat(IDEA_MAX * 2 + 1)).why, 'long');
  assert.equal(cleanIdea('a '.repeat(IDEA_MAX)).t.length <= IDEA_MAX, true);
  assert.equal(cleanIdea(42).ok, false);
  assert.equal(normIdea('Dark mode, PLEASE!'), normIdea('dark   mode please'));
  assert.equal(normIdea('Região'), normIdea('regiao'));
});

test('ideas: a new idea is listed with its sender\'s vote, cleaned; the list carries no ID and is most votes first', async () => {
  const E = env();
  const r = await send(E, 1, 'Show the ping in the tray, see https://example.com');
  assert.equal(r.status, 201);
  const b = await r.json();
  assert.equal(b.k, 1);
  assert.equal(b.removed, true);
  await send(E, 2, 'Dark mode for the dashboard pages');
  await vote(E, 3, 2);
  const l = await list(E);
  assert.deepEqual(l.map((x) => [x.n, x.k, x.s]), [[2, 2, 'new'], [1, 1, 'new']]);
  assert.equal(l[1].t, 'Show the ping in the tray, see [link]');
  assert.deepEqual(Object.keys(l[0]).sort(), ['k', 'n', 's', 't']);
  // nothing of the sender in the tables: a hash of the ideas ID, never the ID
  const raw = JSON.stringify(E.DB.raw.prepare('SELECT * FROM ideas').all()) + JSON.stringify(E.DB.raw.prepare('SELECT * FROM idea_votes').all());
  assert.ok(!raw.includes(ID(1)) && raw.includes(await voterOf(ID(1))));
  assert.equal((await voterOf(ID(1))).length, 32);
});

test('ideas: one vote per install, taken back with on: false; a vote twice changes nothing and writes nothing', async () => {
  const E = env();
  await send(E, 1, 'Pick the region by ping automatically');
  assert.equal((await (await vote(E, 2, 1)).json()).k, 2);
  const used = () => E.DB.raw.prepare("SELECT rows FROM budget WHERE day LIKE '%:ideas'").get().rows;
  const before = used();
  assert.equal((await (await vote(E, 2, 1)).json()).k, 2);
  assert.equal(used(), before, 'the same vote again writes nothing');
  assert.equal((await (await vote(E, 1, 1)).json()).k, 2, 'the sender already voted');
  assert.equal((await (await vote(E, 2, 1, false)).json()).k, 1);
  assert.equal((await vote(E, 2, 99)).status, 404);
  assert.equal((await post(E, '/v1/ideas/vote', { v: 1, id: ID(2), app: '1.2.0', n: '1', on: true })).status, 400);
});

test('ideas: the same idea in other words of case and punctuation is a vote for it, not a second idea', async () => {
  const E = env();
  await send(E, 1, 'Add a dark mode, please');
  const r = await send(E, 2, 'add a DARK mode please!!');
  assert.equal(r.status, 200);
  const b = await r.json();
  assert.equal(b.dup, true);
  assert.equal(b.n, 1);
  assert.equal(b.k, 2);
  assert.equal((await list(E)).length, 1);
});

test('ideas: the same text again after taking the vote back today is no vote, and the answer says later (never a dup the app reads as voted)', async () => {
  const E = env();
  await send(E, 1, 'Show the ping of every region at once');
  assert.equal((await (await vote(E, 2, 1)).json()).k, 2);
  assert.equal((await (await vote(E, 2, 1, false)).json()).k, 1);
  const r = await send(E, 2, 'show the ping of every region, at once!');
  assert.equal(r.status, 429);
  assert.deepEqual(await r.json(), { error: 'later' });
  assert.equal(E.DB.raw.prepare('SELECT k FROM ideas WHERE n = 1').get().k, 1, 'no vote was cast');
  // the same as voting by number again today
  assert.equal((await vote(E, 2, 1)).status, 429);
  // tomorrow the same text is a vote again
  forgetIdeasMemo();
  const tomorrow = await ideasRoute(new Request('https://stats.example/v1/ideas', { method: 'POST', headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ v: 1, id: ID(2), app: '1.2.0', t: 'Show the ping of every region at once' }) }), E, new URL('https://stats.example/v1/ideas'), Date.now() + 864e5);
  assert.equal(tomorrow.status, 200);
  assert.deepEqual(await tomorrow.json(), { n: 1, dup: true, k: 2, s: 'new' });
  // a dup that is answered with success always has the vote behind it
  const voter = await voterOf(ID(2));
  assert.ok(E.DB.raw.prepare('SELECT ts FROM idea_votes WHERE n = 1 AND voter = ?').get(voter).ts >= 0);
});

test('ideas: refused when too short, too long, not JSON, a bad ID or version, or a query on the list', async () => {
  const E = env();
  assert.equal((await send(E, 1, 'ok')).status, 400);
  assert.equal((await (await send(E, 1, 'https://example.com/only-a-link')).json()).error, 'short');
  assert.equal((await send(E, 1, 'x'.repeat(IDEA_MAX * 2 + 1))).status, 400);
  assert.equal((await post(E, '/v1/ideas', 'not json')).status, 400);
  assert.equal((await post(E, '/v1/ideas', { v: 1, id: 'abc', app: '1.2.0', t: 'A long enough idea text' })).status, 400);
  assert.equal((await post(E, '/v1/ideas', { v: 1, id: ID(1), app: 'x', t: 'A long enough idea text' })).status, 400);
  assert.equal((await post(E, '/v1/ideas', JSON.stringify({ v: 1, id: ID(1), app: '1.2.0', t: 'A long enough idea text' }), { 'content-type': 'text/plain' })).status, 415);
  assert.equal((await post(E, '/v1/ideas', 'x'.repeat(5000))).status, 413);
  assert.equal((await worker.fetch(new Request('https://stats.example/v1/ideas?id=' + ID(1)), E)).status, 400);
  assert.equal((await worker.fetch(new Request('https://stats.example/v1/ideas', { method: 'PUT' }), E)).status, 405);
});

test('ideas: at most IDEAS_PER_ID new ideas a day from one install and IDEAS_PER_DAY from everyone', async () => {
  const E = env();
  for (let i = 0; i < IDEAS_PER_ID; i++) assert.equal((await send(E, 1, `Idea number ${'abcdefghij'[i]} for the app`)).status, 201);
  const r = await send(E, 1, 'One more idea from the same install');
  assert.equal(r.status, 429);
  assert.equal((await r.json()).error, 'limit');
  // a vote still goes through
  await send(E, 2, 'Another install has an idea too');
  assert.equal((await vote(E, 1, IDEAS_PER_ID + 1)).status, 200);
  const E2 = env();
  const now = Date.now();
  const ins = E2.DB.raw.prepare("INSERT INTO ideas (ts, t, norm, s, k) VALUES (?, ?, ?, 'new', 0)");
  for (let i = 0; i < IDEAS_PER_DAY; i++) ins.run(now - 1000, `seed ${i}`, `seed ${i}`);
  const full = await send(E2, 9, 'A new idea on a full day');
  assert.equal(full.status, 429);
  assert.equal((await full.json()).error, 'full');
});

test('ideas: their own budget row stops writes at IDEAS_ROWS, a refused write leaves nothing, and the reports keep theirs', async () => {
  const E = env();
  await send(E, 1, 'An idea before the budget is used up');
  E.DB.raw.prepare("UPDATE budget SET rows = ? WHERE day LIKE '%:ideas'").run(IDEAS_ROWS - 3);
  const r = await send(E, 2, 'An idea after the budget is used up');
  assert.equal(r.status, 429);
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) AS c FROM ideas').get().c, 1);
  assert.equal((await vote(E, 3, 1)).status, 429);
  assert.equal(E.DB.raw.prepare('SELECT k FROM ideas').get().k, 1);
  // the trigger holds even when the read said yes (two requests at the same moment)
  assert.throws(() => E.DB.raw.prepare("UPDATE budget SET rows = ? WHERE day LIKE '%:ideas'").run(IDEAS_ROWS + 1), /over budget/);
  // the day's report budget is a different row
  assert.equal(E.DB.raw.prepare("SELECT COUNT(*) AS c FROM budget WHERE day NOT LIKE '%:ideas' AND day NOT LIKE '%:all'").get().c, 0);
});

test('ideas: votes from many new IDs on one idea stop at the per-idea daily cap, and new ideas can still be sent after the vote share is used', async () => {
  const E = env();
  await send(E, 1, 'An idea someone wants on top of the list');
  await send(E, 2, 'Another idea with real votes coming in');
  // one sender, fresh made-up IDs: the idea takes VOTES_PER_IDEA_DAY new votes today (its sender's included), then 429
  let refused = 0;
  for (let i = 100; i < 100 + VOTES_PER_IDEA_DAY + 10; i++) if ((await vote(E, i, 1)).status === 429) refused++;
  assert.equal(refused, 11);
  assert.equal(E.DB.raw.prepare('SELECT k FROM ideas WHERE n = 1').get().k, VOTES_PER_IDEA_DAY);
  // the same through sending its text again
  const again = await send(E, 999, 'An idea someone wants on top of the list');
  assert.equal(again.status, 429);
  // other ideas still take votes, and taking a vote back is never capped
  assert.equal((await vote(E, 100, 2)).status, 200);
  assert.equal((await vote(E, 100, 1, false)).status, 200);
  // the votes' share used up: votes wait, a new idea still goes in (it has the rest of IDEAS_ROWS)
  E.DB.raw.prepare("UPDATE budget SET rows = ? WHERE day LIKE '%:ivotes'").run(IDEAS_VOTE_ROWS - 3);
  assert.equal((await vote(E, 500, 2)).status, 429);
  assert.equal((await send(E, 501, 'A new idea on a day the votes ran out')).status, 201);
  // and the trigger holds the votes' share inside the database too
  assert.throws(() => E.DB.raw.prepare("UPDATE budget SET rows = ? WHERE day LIKE '%:ivotes'").run(IDEAS_VOTE_ROWS + 1), /over budget/);
  // tomorrow the idea takes votes again
  forgetIdeasMemo();
  const tomorrow = await ideasRoute(new Request('https://stats.example/v1/ideas/vote', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ v: 1, id: ID(777), app: '1.2.0', n: 1, on: true }) }),
    E, new URL('https://stats.example/v1/ideas/vote'), Date.now() + 864e5);
  assert.equal(tomorrow.status, 200);
});

test('ideas: every daily budget at its cap stays inside D1\'s free 100,000 writes a day', () => {
  const total = (SITE_ROWS / 4) * 3 + DAILY_ROWS * 1.25 + FORGET_ROWS + 5000 + 2 * LATEST_CAP + IDEAS_ROWS + IDEAS_FORGET_ROWS;
  assert.ok(total < 100_000, `${total}`);
});

test('ideas: Delete my votes takes this install\'s votes back and its name off its ideas; the text stays', async () => {
  const E = env();
  await send(E, 1, 'Sound when the IP changes');
  await send(E, 2, 'Copy the IP with one click');
  await vote(E, 1, 2);
  const r = await post(E, '/v1/ideas/forget', { v: 1, id: ID(1), app: '1.2.0' });
  assert.equal(r.status, 204);
  const voter = await voterOf(ID(1));
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) AS c FROM idea_votes WHERE voter = ?').get(voter).c, 0);
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) AS c FROM ideas WHERE author = ?').get(voter).c, 0);
  assert.deepEqual((await list(E)).map((x) => [x.n, x.k]), [[2, 1], [1, 0]]);
  // an ID with nothing kept: answered at once, nothing written
  const rows = E.DB.raw.prepare('SELECT SUM(rows) AS s FROM budget').get().s;
  assert.equal((await post(E, '/v1/ideas/forget', { v: 1, id: ID(7), app: '1.2.0' })).status, 204);
  assert.equal(E.DB.raw.prepare('SELECT SUM(rows) AS s FROM budget').get().s, rows);
});

test('ideas: the per-IP limit covers them like the app\'s other routes', async () => {
  const E = { DB: fakeD1(), RL_APP: { limit: async () => ({ success: false }) } };
  assert.equal((await send(E, 1, 'An idea from a busy address')).status, 429);
  assert.equal((await worker.fetch(new Request('https://stats.example/v1/ideas', { headers: { 'cf-connecting-ip': '203.0.113.9' } }), E)).status, 429);
});

// ------------------------------------------------------------------ the dashboard
const ORIGIN = 'https://dash.example';
const admin = (E, body, headers = {}) => ideasApi(new Request(`${ORIGIN}/api/ideas`, {
  method: 'POST', headers: { 'content-type': 'application/json', origin: ORIGIN, ...headers }, body: JSON.stringify(body),
}), E, new URL(`${ORIGIN}/api/ideas`));

test('dashboard: every idea with its state, votes of the week and whether it is hidden, never who sent or voted', async () => {
  const E = env();
  await send(E, 1, 'Profiles for each game mode');
  await send(E, 2, 'Show the carrier name on Connection');
  const r = await ideasApi(new Request(`${ORIGIN}/api/ideas`), E, new URL(`${ORIGIN}/api/ideas`));
  const d = await r.json();
  assert.equal(r.headers.get('cache-control'), 'no-store');
  assert.equal(d.ideas.length, 2);
  assert.deepEqual(Object.keys(d.ideas[0]).sort(), ['app', 'held', 'hidden', 'k', 'k7', 'merged', 'n', 's', 't', 'ts']);
  assert.equal(d.ideas[0].k7, 1);
  assert.equal(d.ideas[0].app, '1.2.0');
  assert.equal(d.today.added, 2);
  assert.ok(!JSON.stringify(d).includes(await voterOf(ID(1))));
});

test(`ideas: a new idea is held until the dashboard shows it; the same text again is a vote for it; "hide today's" hides the day at once`, async () => {
  assert.equal(HOLD_NEW, true);
  const E = env();
  await send(E, 1, 'An idea from yesterday that was shown');
  E.DB.raw.prepare('UPDATE ideas SET ts = ts - ?').run(864e5);
  const r = await sendHeld(E, 2, 'Free skins at a site that is surely fine');
  assert.equal(r.status, 201);
  const b = await r.json();
  assert.equal(b.held, true);
  assert.deepEqual((await list(E)).map((x) => x.n), [1], 'not listed while it waits');
  assert.equal((await vote(E, 3, b.n)).status, 404, 'no votes by number while it waits');
  // the same text from someone else: a vote for the waiting idea, and the answer says it waits
  const again = await sendHeld(E, 4, 'free skins at a site, that is surely fine!');
  assert.equal(again.status, 200);
  assert.deepEqual(await again.json(), { n: b.n, dup: true, k: 2, s: 'new', held: true });
  // the dashboard sees it waiting and lists it with Show
  let d = await (await ideasApi(new Request(`${ORIGIN}/api/ideas`), E, new URL(`${ORIGIN}/api/ideas`))).json();
  assert.equal(d.hold, true);
  assert.equal(d.today.held, 1);
  assert.deepEqual(d.ideas.filter((x) => x.held).map((x) => [x.n, x.hidden]), [[b.n, true]]);
  await sendHeld(E, 5, 'A second idea that waits today');
  assert.equal((await admin(E, { op: 'hide', n: 3, on: false })).status, 200);
  assert.deepEqual((await list(E)).map((x) => x.n).sort(), [1, 3]);
  // hide today's: every idea sent today, listed or waiting, hidden in one step; yesterday's stay
  const res = await admin(E, { op: 'hide-today' });
  assert.equal(res.status, 200);
  d = await res.json();
  assert.deepEqual(d.ideas.map((x) => [x.n, x.hidden, x.held]).sort(), [[1, false, false], [2, true, false], [3, true, false]]);
  assert.deepEqual((await list(E)).map((x) => x.n), [1]);
  // a hidden idea's text again is closed, not a vote
  assert.equal((await sendHeld(E, 6, 'Free skins at a site that is surely fine')).status, 409);
  // only from the dashboard's own page, as every moderation step
  const elsewhere = await ideasApi(new Request(`${ORIGIN}/api/ideas`, { method: 'POST', headers: { 'content-type': 'application/json', origin: 'https://elsewhere.example' }, body: JSON.stringify({ op: 'hide-today' }) }), E, new URL(`${ORIGIN}/api/ideas`));
  assert.equal(elsewhere.status, 403);
});

test('dashboard: state, hide and show, edit; the app sees the change at once and can\'t vote on Done or Won\'t do', async () => {
  const E = env();
  await send(E, 1, 'Export the accounts to a file');
  await send(E, 2, 'Rude words that should not be listed');
  assert.equal((await admin(E, { op: 'state', n: 1, s: 'planned' })).status, 200);
  assert.equal((await admin(E, { op: 'hide', n: 2, on: true })).status, 200);
  assert.deepEqual((await list(E)).map((x) => [x.n, x.s]), [[1, 'planned']]);
  assert.equal((await vote(E, 3, 2)).status, 404, 'a hidden idea takes no votes');
  assert.equal((await admin(E, { op: 'state', n: 1, s: 'done' })).status, 200);
  assert.equal((await vote(E, 3, 1)).status, 409);
  assert.equal((await admin(E, { op: 'state', n: 1, s: 'maybe' })).status, 400);
  assert.equal((await admin(E, { op: 'edit', n: 1, t: 'Export the accounts to a CSV file, see example.com' })).status, 200);
  assert.equal((await list(E))[0].t, 'Export the accounts to a CSV file, see [link]');
  assert.equal((await admin(E, { op: 'edit', n: 1, t: 'no' })).status, 400);
  assert.equal((await admin(E, { op: 'hide', n: 2, on: false })).status, 200);
  assert.equal((await list(E)).length, 2);
  assert.equal((await send(E, 4, 'RUDE words that should not be listed')).status, 200, 'the same text again is a vote');
});

test('dashboard: merging moves the votes (one per voter) and hides the duplicate; a vote on it goes to the other one', async () => {
  const E = env();
  await send(E, 1, 'Dark theme for the app');
  await send(E, 2, 'Night mode with dark colors');
  await vote(E, 1, 2);    // install 1 voted for both
  await vote(E, 3, 2);
  assert.equal((await admin(E, { op: 'merge', n: 2, into: 1 })).status, 200);
  const l = await list(E);
  assert.deepEqual(l.map((x) => [x.n, x.k]), [[1, 3]], 'installs 1, 2 and 3, install 1 once');
  const v = await (await vote(E, 4, 2)).json();
  assert.equal(v.n, 1);
  assert.equal(v.k, 4);
  assert.equal((await admin(E, { op: 'hide', n: 2, on: false })).status, 409);
  assert.equal((await admin(E, { op: 'merge', n: 1, into: 1 })).status, 400);
  assert.equal((await admin(E, { op: 'merge', n: 1, into: 99 })).status, 404);
  assert.equal((await admin(E, { op: 'edit', n: 1, t: 'Night mode with DARK colors' })).status, 409, 'an edit can\'t make it the same as another idea');
});

test('dashboard: moderation only as JSON from the dashboard\'s own page; the dashboard Worker routes it behind Access', async () => {
  const E = env();
  await send(E, 1, 'Something to moderate here');
  assert.equal((await admin(E, { op: 'hide', n: 1, on: true }, { origin: 'https://evil.example' })).status, 403);
  assert.equal((await ideasApi(new Request(`${ORIGIN}/api/ideas`, { method: 'POST', headers: { origin: ORIGIN, 'content-type': 'text/plain' }, body: '{}' }), E, new URL(`${ORIGIN}/api/ideas`))).status, 415);
  assert.equal((await ideasApi(new Request(`${ORIGIN}/api/ideas`, { method: 'DELETE' }), E, new URL(`${ORIGIN}/api/ideas`))).status, 405);
  assert.equal((await list(E)).length, 1);
  const dash = (await import('../src/dashboard.js')).default;
  // no Access token: refused before anything is read or written
  const r = await dash.fetch(new Request(`${ORIGIN}/api/ideas`, { method: 'POST', headers: { 'content-type': 'application/json', origin: ORIGIN }, body: '{"op":"hide","n":1,"on":true}' }), E);
  assert.equal(r.status, 403);
  assert.equal((await list(E)).length, 1);
  const src = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.ok(src.indexOf("url.pathname === '/api/ideas'") > src.indexOf('verifyAccess(request, env)'), 'the route comes after the Access check');
  assert.ok(src.indexOf("url.pathname === '/api/ideas'") > src.indexOf("gate.service && url.pathname !== '/api/brief'"), 'a service token can\'t reach it');
});

test('ideas: schema.sql and the migration make the same tables, indexes and triggers as the Worker', () => {
  const schema = readFileSync(new URL('../schema.sql', import.meta.url), 'utf8');
  const mig = readFileSync(new URL('../migrations/0006-ideas.sql', import.meta.url), 'utf8');
  for (const s of [...IDEAS_DDL, ...IDEAS_TRIGGERS]) {
    assert.ok(schema.includes(s + ';'), `schema.sql: ${s.slice(0, 60)}`);
    assert.ok(mig.includes(s + ';'), `migration: ${s.slice(0, 60)}`);
  }
});

test('ideas: Delete my votes has its own budget row, not the stats forget share, and stops at IDEAS_FORGET_ROWS', async () => {
  const E = env();
  await send(E, 1, 'An idea for the forget budget test');
  await vote(E, 2, 1);
  const day = new Date().toISOString().slice(0, 10);
  // the stats' share used up: Delete my votes still works
  E.DB.raw.prepare('INSERT INTO budget (day, rows) VALUES (?, ?)').run(`${day}:forget`, FORGET_ROWS);
  assert.equal((await post(E, '/v1/ideas/forget', { v: 1, id: ID(2), app: '1.2.0' })).status, 204);
  assert.equal(E.DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(`${day}:forget`).rows, FORGET_ROWS, 'nothing spent from the stats share');
  assert.ok(E.DB.raw.prepare('SELECT rows FROM budget WHERE day = ?').get(`${day}:iforget`).rows > 0);
  // its own row full: 429 and nothing deleted
  await vote(E, 3, 1);
  E.DB.raw.prepare('UPDATE budget SET rows = ? WHERE day = ?').run(IDEAS_FORGET_ROWS - 1, `${day}:iforget`);
  assert.equal((await post(E, '/v1/ideas/forget', { v: 1, id: ID(3), app: '1.2.0' })).status, 429);
  assert.equal(E.DB.raw.prepare('SELECT k FROM ideas WHERE n = 1').get().k, 2);
  assert.throws(() => E.DB.raw.prepare('UPDATE budget SET rows = ? WHERE day = ?').run(IDEAS_FORGET_ROWS + 1, `${day}:iforget`), /over budget/);
});

test('ideas: the public list uses the ideas_list index (no SCAN of the table, no sort), and a vote keeps the list kept for a minute', async () => {
  const E = env();
  await send(E, 1, 'An idea to fill the table a little');
  for (let i = 2; i <= 40; i++) E.DB.raw.prepare("INSERT INTO ideas (ts, t, norm, s, hidden, k) VALUES (?, ?, ?, 'new', ?, ?)").run(Date.now(), `idea ${i}`, `idea ${i}`, i % 3 === 0 ? 1 : 0, i);
  const plan = E.DB.raw.prepare('EXPLAIN QUERY PLAN SELECT n, t, s, k FROM ideas WHERE hidden = 0 AND merged IS NULL ORDER BY k DESC, n ASC LIMIT 200').all().map((r) => r.detail).join(' | ');
  assert.match(plan, /USING INDEX ideas_list/, plan);
  assert.ok(!/SCAN ideas\b(?! USING)/.test(plan) && !/TEMP B-TREE/.test(plan), plan);
  // the same query as the Worker's
  assert.match(readFileSync(new URL('../src/ideas.js', import.meta.url), 'utf8'), /WHERE hidden = 0 AND merged IS NULL ORDER BY k DESC, n ASC LIMIT \$\{IDEAS_LIST\}/);
  // a vote doesn't throw the kept list away: one read, a vote, a read = the database read once
  forgetIdeasMemo();
  let reads = 0;
  const DB = E.DB, counting = { ...DB, prepare: (sql) => { if (/FROM ideas WHERE hidden = 0/.test(sql)) reads++; return DB.prepare(sql); }, batch: (s) => DB.batch(s) };
  const C = { DB: counting };
  await list(C);
  assert.equal((await vote(C, 50, 1)).status, 200);
  await list(C);
  assert.equal(reads, 1);
  // a new idea does
  await sendHeld(C, 51, 'Another idea that goes to the dashboard');
  await list(C);
  assert.equal(reads, 2);
});

test('V4: an idea and its votes are kept with the day, never the time (the time would match them to the stats reports sent just after)', async () => {
  const E = env();
  const start = Date.parse(new Date().toISOString().slice(0, 10));
  assert.equal((await send(E, 1, 'a list of the servers I played on last week')).status, 201);
  const n = E.DB.raw.prepare('SELECT n FROM ideas').get().n;
  assert.equal((await vote(E, 2, n)).status, 200);
  assert.deepEqual(E.DB.raw.prepare('SELECT DISTINCT ts FROM ideas').all().map((r) => r.ts), [start]);
  assert.deepEqual(E.DB.raw.prepare('SELECT DISTINCT ts FROM idea_votes').all().map((r) => r.ts), [start]);
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) AS c FROM idea_votes').get().c, 2);
});
