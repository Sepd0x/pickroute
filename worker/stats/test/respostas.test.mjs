// 1.2.4 (src/replies.js): the developer answers what people send from the app's form. Each report carries a token of its own; the
// database keeps only a hash of it. The app asks for the answers with the token (POST /v1/feedback/replies) and can answer back
// (POST /v1/feedback/answer) only after a message of the developer, THREAD_ANSWERS times at most. The contact the person may give
// goes at 30 days or when the talk is closed. The developer answers on /feedback, behind Access, with forms from that page only.
// Everything that comes in is a stranger's: sized, checked, escaped.
import { test, beforeEach, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker from '../src/index.js';
import dashboard from '../src/dashboard.js';
import { resetAccessCache } from '../src/access.js';
import { FEEDBACK_DDL, feedbackPage, listFeedback, withThreads, pruneFeedback, feedbackRoute, queryFeedback, feedbackView } from '../src/feedback.js';
import {
  THREAD_DDL, THREAD_ANSWERS, THREAD_ANSWER, THREAD_ASK, THREAD_MSGS, THREAD_KEEP_DAYS, THREAD_ANSWERS_DAY, CONTACT_MAX,
  threadKey, cleanContact, devAction, feedbackAdmin, pruneThreads, listThreads,
} from '../src/replies.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const TOK = (n) => (0xabc000 + n).toString(16).padStart(32, 'f');
const BASE = 'https://stats.example.workers.dev';
const body = (over = {}) => ({ v: 1, id: ID(1), app: '1.2.4', kind: 'problem', win: '10.0.26100', text: 'Change IP gets stuck after the cable drops.', ...over });
const post = (path, b, headers = {}) => new Request(BASE + path, {
  method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.9', ...headers }, body: typeof b === 'string' ? b : JSON.stringify(b) });
const send = (E, over) => worker.fetch(post('/v1/feedback', body(over)), E);
const ask = async (E, tokens) => { const r = await worker.fetch(post('/v1/feedback/replies', { v: 1, t: tokens }), E); return r.status === 200 ? (await r.json()).r : r.status; };
const answer = (E, t, text = 'Thanks, it works now.') => worker.fetch(post('/v1/feedback/answer', { v: 1, t, text }), E);
const err = async (r) => (await r.json()).error;
const env = () => ({ DB: fakeD1() });
const keyOf = async (t) => threadKey(t);
const thread = (DB, h) => DB.raw.prepare('SELECT * FROM feedback_threads WHERE h = ?').get(h);

test('replies: a report with a token opens a talk kept by the token\'s hash only; without a token none; a token used twice is refused', async () => {
  const E = env();
  assert.equal((await send(E, { t: TOK(1), contact: 'player@example.com' })).status, 204);
  assert.equal((await send(E, { id: ID(2) })).status, 204, 'a report from an app before 1.2.4 still gets in');
  const rows = E.DB.raw.prepare('SELECT * FROM feedback_threads').all();
  assert.equal(rows.length, 1);
  assert.equal(rows[0].h, await keyOf(TOK(1)));
  assert.equal(rows[0].contact, 'player@example.com');
  assert.equal(rows[0].report, E.DB.raw.prepare('SELECT MIN(rowid) AS r FROM feedback').get().r, 'the talk points at its own report');
  assert.ok(!JSON.stringify(E.DB.raw.prepare('SELECT * FROM feedback_threads').all()).includes(TOK(1)), 'never the token itself');
  const again = await send(E, { id: ID(3), t: TOK(1) });
  assert.equal(again.status, 400);
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) AS n FROM feedback').get().n, 2, 'the refused one left nothing');
  for (const bad of [{ t: 'XYZ' }, { t: TOK(5).toUpperCase() }, { t: 5 }, { contact: 'a@b.cd' }, { t: TOK(6), contact: '<script>@x.com' },
    { t: TOK(7), contact: 'x'.repeat(CONTACT_MAX + 1) }, { t: TOK(8), contact: 'name\u202e@evil.com' }, { t: TOK(9), contact: 42 }]) {
    assert.equal((await send(E, { id: ID(10), ...bad })).status, 400, JSON.stringify(bad));
  }
});

test('replies: contacts are an e-mail or a Discord name, nothing else', () => {
  for (const ok of ['player@example.com', ' player@example.com ', 'ghost_player', '@ghost.player', 'ab']) assert.ok(cleanContact(ok), ok);
  for (const no of ['', 'a', 'Ghost Player', 'javascript:alert(1)', 'x@y', '"a"@b.com', 'a@b.c', 'line\nbreak@x.com', 'ok@x.com\u0000', null, {}]) assert.equal(cleanContact(no), null, String(no));
});

test('replies: the app gets nothing until the developer writes, then the messages, the fix and closed, only for its own tokens', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  await send(E, { id: ID(2), t: TOK(2) });
  assert.deepEqual(await ask(E, [TOK(1), TOK(3)]), { [TOK(1)]: { fixed: null, closed: false, answers: 0, m: [] } }, 'an unknown token is left out');
  const h = await keyOf(TOK(1));
  assert.equal(await devAction(E.DB, { action: 'reply', h, text: 'Thanks! Could you tell me your phone model?' }, Date.parse('2026-12-14T15:07:31Z')), null);
  assert.equal(await devAction(E.DB, { action: 'fixed', h, version: '1.2.5' }), null);
  const r = await ask(E, [TOK(1), TOK(2)]);
  assert.deepEqual(r[TOK(1)], { fixed: '1.2.5', closed: false, answers: 0, m: [{ who: 'dev', ts: Date.parse('2026-12-14T15:07:00Z'), text: 'Thanks! Could you tell me your phone model?' }] });
  assert.deepEqual(r[TOK(2)].m, [], 'the other report\'s talk is its own');
  // what isn't a question for this route
  for (const bad of [{ v: 1, t: [] }, { v: 1, t: [TOK(1), TOK(1)] }, { v: 1, t: Array.from({ length: THREAD_ASK + 1 }, (_, i) => TOK(i)) }, { v: 1, t: ['nope'] },
    { v: 2, t: [TOK(1)] }, { v: 1, t: [TOK(1)], x: 1 }, { v: 1, t: TOK(1) }]) {
    assert.equal((await worker.fetch(post('/v1/feedback/replies', bad), E)).status, 400, JSON.stringify(bad).slice(0, 60));
  }
  assert.equal((await worker.fetch(post('/v1/feedback/replies', { v: 1, t: [TOK(1)] }, { 'content-type': 'text/plain' }), E)).status, 400, 'JSON only');
  assert.equal((await worker.fetch(post('/v1/feedback/replies', '{"v":1,"t":["' + 'a'.repeat(9000) + '"]}'), E)).status, 400, 'a big body is never read whole');
  assert.ok((await worker.fetch(new Request(BASE + '/v1/feedback/replies'), E)).status >= 400, 'a GET is never answered');
  // before any talk was ever made, an empty answer, not an error
  assert.deepEqual(await ask(env(), [TOK(1)]), {});
});

test('replies: the person answers only after the developer, one at a time, THREAD_ANSWERS times, never once closed', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  const h = await keyOf(TOK(1));
  let r = await answer(E, TOK(1));
  assert.equal(r.status, 409, 'nothing to answer yet');
  assert.equal(await err(r), 'wait');
  assert.equal(await err(await answer(E, TOK(9))), 'none');
  for (let i = 0; i < THREAD_ANSWERS; i++) {
    assert.equal(await devAction(E.DB, { action: 'reply', h, text: `Question ${i + 1} from the developer` }), null);
    assert.equal((await answer(E, TOK(1), `Answer number ${i + 1}`)).status, 204);
    assert.equal(await err(await answer(E, TOK(1), 'and one more right away')), i < THREAD_ANSWERS - 1 ? 'wait' : 'limit', 'one answer per message of the developer');
  }
  await devAction(E.DB, { action: 'reply', h, text: 'Anything else?' });
  r = await answer(E, TOK(1), 'yes one more thing');
  assert.equal(r.status, 429);
  assert.equal(await err(r), 'limit');
  const t = (await ask(E, [TOK(1)]))[TOK(1)];
  assert.equal(t.answers, THREAD_ANSWERS);
  assert.deepEqual(t.m.map((m) => m.who), ['dev', 'you', 'dev', 'you', 'dev', 'you', 'dev']);
  assert.equal(t.m[1].text, 'Answer number 1');
  // closed: no more answers, and the contact is gone now
  const E2 = env();
  await send(E2, { t: TOK(2), contact: 'ghost_player' });
  const h2 = await keyOf(TOK(2));
  await devAction(E2.DB, { action: 'reply', h: h2, text: 'Fixed, thanks.' });
  assert.equal(await devAction(E2.DB, { action: 'close', h: h2 }), null);
  assert.equal(thread(E2.DB, h2).contact, null);
  assert.equal(await err(await answer(E2, TOK(2))), 'wait');
  assert.equal((await devAction(E2.DB, { action: 'reply', h: h2, text: 'one more' })).error, 'closed');
  assert.equal((await ask(E2, [TOK(2)]))[TOK(2)].closed, true);
});

test('replies: an answer is plain text of a size, from the app only', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  await devAction(E.DB, { action: 'reply', h: await keyOf(TOK(1)), text: 'What phone is it?' });
  for (const bad of ['x'.repeat(THREAD_ANSWER + 1), 'hidden\u0007bell here', 'turned \u202earound text', 'zero\u200bwidth']) {
    assert.equal((await answer(E, TOK(1), bad)).status, 400, JSON.stringify(bad).slice(0, 30));
  }
  assert.equal(await err(await answer(E, TOK(1), ' ! ')), 'short');
  assert.equal((await worker.fetch(post('/v1/feedback/answer', { v: 1, t: TOK(1), text: 'ok sure', extra: 1 }), E)).status, 400);
  assert.equal((await worker.fetch(post('/v1/feedback/answer', { v: 1, t: TOK(1), text: 'ok sure' }, { 'content-type': 'application/x-www-form-urlencoded' }), E)).status, 400);
  assert.equal((await answer(E, TOK(1), 'Pixel 8 on <b>o2</b>\nwith "USB"')).status, 204);
  assert.equal((await ask(E, [TOK(1)]))[TOK(1)].m[1].text, 'Pixel 8 on <b>o2</b>\nwith "USB"', 'kept as written: the app and the page show it as text');
});

test('replies: every app\'s answers stop at THREAD_ANSWERS_DAY a day, inside the database', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  await devAction(E.DB, { action: 'reply', h: await keyOf(TOK(1)), text: 'Tell me more' });
  E.DB.raw.prepare('INSERT INTO budget (day, rows) VALUES (?, ?)').run(`${new Date().toISOString().slice(0, 10)}:fbans`, THREAD_ANSWERS_DAY);
  const r = await answer(E, TOK(1));
  assert.equal(r.status, 429);
  assert.equal(await err(r), 'full');
  assert.equal((await ask(E, [TOK(1)]))[TOK(1)].m.length, 1, 'nothing kept');
});

test('replies: the developer\'s message, version and talk are checked too; a talk holds THREAD_MSGS messages', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  const h = await keyOf(TOK(1));
  assert.equal((await devAction(E.DB, { action: 'reply', h: 'x', text: 'hi there' })).status, 400);
  assert.equal((await devAction(E.DB, { action: 'reply', h: 'f'.repeat(64), text: 'hi there' })).status, 404);
  assert.equal((await devAction(E.DB, { action: 'reply', h, text: '' })).status, 400);
  assert.equal((await devAction(E.DB, { action: 'fixed', h, version: '1.2.5; DROP TABLE x' })).status, 400);
  assert.equal((await devAction(E.DB, { action: 'drop', h })).status, 400);
  assert.equal(await devAction(E.DB, { action: 'fixed', h, version: '1.2.5' }), null);
  assert.equal(await devAction(E.DB, { action: 'fixed', h, version: '' }), null, 'taken back');
  assert.equal(thread(E.DB, h).fixed, null);
  for (let i = 0; i < THREAD_MSGS; i++) assert.equal(await devAction(E.DB, { action: 'reply', h, text: `note ${i}` }), null);
  assert.equal((await devAction(E.DB, { action: 'reply', h, text: 'one too many' })).error, 'full thread');
});

test('replies: contacts go at 30 days, a talk with nothing from the developer with its report, one with a message 90 days after it', async () => {
  const E = env();
  const now = Date.now();
  await send(E, { t: TOK(1), contact: 'player@example.com' });
  await send(E, { id: ID(2), t: TOK(2), contact: 'ghost_player' });
  const [h1, h2] = [await keyOf(TOK(1)), await keyOf(TOK(2))];
  await devAction(E.DB, { action: 'reply', h: h1, text: 'Thanks for this' }, now);
  // 31 days on: both contacts gone, the talk without a message gone with its messages, the other kept
  await pruneFeedback(E.DB, now + 31 * 864e5);
  assert.equal(thread(E.DB, h1).contact, null);
  assert.equal(thread(E.DB, h2), undefined);
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) AS n FROM feedback').get().n, 0, 'the reports went at 30 days, as before');
  assert.equal((await ask(E, [TOK(1)]))[TOK(1)].m.length, 1);
  await pruneThreads(E.DB, now + (THREAD_KEEP_DAYS + 1) * 864e5);
  assert.equal(thread(E.DB, h1), undefined);
  assert.equal(E.DB.raw.prepare('SELECT COUNT(*) AS n FROM feedback_msgs').get().n, 0, 'its messages with it');
  assert.deepEqual(await ask(E, [TOK(1)]), {});
});

test('replies: /feedback shows each talk escaped, with forms to this page only; an old report says it can\'t be answered', async () => {
  const E = env();
  await send(E, { t: TOK(1), contact: 'ghost_player' });
  await send(E, { id: ID(2) });
  const h = await keyOf(TOK(1));
  await devAction(E.DB, { action: 'reply', h, text: 'What phone? <img src=x onerror=alert(1)>' });
  await answer(E, TOK(1), 'Pixel <script>alert(1)</script>');
  await devAction(E.DB, { action: 'fixed', h, version: '1.2.5' });
  const rows = await withThreads(E.DB, await listFeedback(E.DB));
  const html = feedbackPage(rows, Date.now());
  assert.ok(!/<script|<img(?! class="mark" src="\/d\/logo\.svg")/i.test(html));
  assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;/);
  assert.match(html, /&lt;img src=x onerror=alert\(1\)&gt;/);
  assert.match(html, /Contacto que a pessoa deu \(não verificado\): <span class="cv">ghost_player<\/span>/);
  assert.match(html, /Resolvido em 1\.2\.5/);
  assert.equal((html.match(/<form method="post" action="\/feedback\/reply">/g) || []).length, 3, 'reply, fixed and close, for the one talk');
  assert.match(html, new RegExp(`name="h" value="${h}"`));
  assert.match(html, /Sem resposta possível: enviado por uma versão antes da 1\.2\.4/);
  assert.match(html, /Por responder: <b>1<\/b>/, 'the person answered last');
  assert.ok(!html.includes(TOK(1)), 'the token is never on the page');
  // a talk whose report is gone is still listed, after the reports
  E.DB.raw.exec('DELETE FROM feedback');
  const later = feedbackPage(await withThreads(E.DB, await listFeedback(E.DB)), Date.now());
  assert.match(later, /Relatório de \d{4}-\d{2}-\d{2} já apagado/);
  assert.match(later, /Pixel &lt;script&gt;/);
});

// ------------------------------------------------------------------ the developer's forms on the dashboard Worker (Access as in abas-feedback.test.mjs)
const TEAM = 'https://replies-team.cloudflareaccess.com', AUD = 'd'.repeat(64), EMAIL = 'owner@example.com';
const b64 = (bytes) => Buffer.from(bytes).toString('base64url');
const pair = await crypto.subtle.generateKey({ name: 'RSASSA-PKCS1-v1_5', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' }, true, ['sign', 'verify']);
const jwk = { ...(await crypto.subtle.exportKey('jwk', pair.publicKey)), kid: 'k1', alg: 'RS256', use: 'sig' };
async function jwt() {
  const t = Math.floor(Date.now() / 1000);
  const head = b64(JSON.stringify({ alg: 'RS256', kid: 'k1', typ: 'JWT' })) + '.' + b64(JSON.stringify({ aud: [AUD], iss: TEAM, email: EMAIL, iat: t, nbf: t, exp: t + 3600, sub: 'x' }));
  return head + '.' + b64(new Uint8Array(await crypto.subtle.sign('RSASSA-PKCS1-v1_5', pair.privateKey, new TextEncoder().encode(head))));
}
const realFetch = globalThis.fetch;
beforeEach(() => {
  resetAccessCache();
  globalThis.fetch = async (url) => { if (String(url) === `${TEAM}/cdn-cgi/access/certs`) return Response.json({ keys: [jwk] }); throw new Error('no network in tests: ' + url); };
});
after(() => { globalThis.fetch = realFetch; });
const DASH = 'https://stats-dashboard.example.workers.dev';
const form = (fields, headers = {}) => new Request(DASH + '/feedback/reply', { method: 'POST',
  headers: { 'content-type': 'application/x-www-form-urlencoded', origin: DASH, 'sec-fetch-site': 'same-origin', ...headers }, body: new URLSearchParams(fields).toString() });

test('replies: the dashboard takes the forms behind Access, from its own page only, and goes back to /feedback', async () => {
  const E = env();
  await send(E, { t: TOK(1), contact: 'ghost_player' });
  const h = await keyOf(TOK(1));
  const denv = { TEAM_DOMAIN: TEAM, POLICY_AUD: AUD, DASHBOARD_EMAIL: EMAIL, DB: E.DB };
  const token = await jwt();
  const signed = (fields, headers = {}) => form(fields, { 'cf-access-jwt-assertion': token, ...headers });
  assert.equal((await dashboard.fetch(form({ h, action: 'reply', text: 'hello there' }), denv)).status, 403, 'Access first');
  assert.equal((await dashboard.fetch(signed({ h, action: 'reply', text: 'hello there' }, { origin: 'https://evil.example' }), denv)).status, 403, 'another site\'s form');
  assert.equal((await dashboard.fetch(signed({ h, action: 'reply', text: 'hello there' }, { 'sec-fetch-site': 'cross-site' }), denv)).status, 403);
  assert.equal((await dashboard.fetch(signed({ h, action: 'reply', text: 'hello there' }, { origin: '' }), denv)).status, 403, 'no Origin, no answer');
  assert.equal((await dashboard.fetch(signed({ h, action: 'reply', text: 'hello there' }, { 'content-type': 'text/plain' }), denv)).status, 415);
  assert.equal((await ask(E, [TOK(1)]))[TOK(1)].m.length, 0, 'none of those wrote anything');
  const r = await dashboard.fetch(signed({ h, action: 'reply', text: 'Thanks, which phone is it?' }), denv);
  assert.equal(r.status, 303);
  assert.equal(r.headers.get('location'), `/feedback#t${h.slice(0, 12)}`);
  assert.equal((await ask(E, [TOK(1)]))[TOK(1)].m[0].text, 'Thanks, which phone is it?');
  assert.equal((await dashboard.fetch(signed({ h, action: 'fixed', version: 'abc' }), denv)).status, 400);
  assert.equal((await dashboard.fetch(signed({ h, action: 'close' }), denv)).status, 303);
  assert.equal(thread(E.DB, h).contact, null);
  // the page allows its own forms and nothing else; still no script
  const page = await dashboard.fetch(new Request(DASH + '/feedback', { headers: { 'cf-access-jwt-assertion': token } }), denv);
  const csp = page.headers.get('content-security-policy');
  assert.match(csp, /form-action 'self'/);
  assert.ok(!/script-src/.test(csp));
  // A browser sends Origin: null on a form POST from a no-referrer page, and the forms got 403 every time: this page says
  // same-origin, so its own forms carry the dashboard's origin and nothing leaves for another site. A null Origin stays refused
  assert.equal(page.headers.get('referrer-policy'), 'same-origin', 'the page lets its own forms carry its origin');
  assert.equal((await dashboard.fetch(signed({ h, action: 'reply', text: 'hello there' }, { origin: 'null' }), denv)).status, 403, 'Origin null, no answer');
  const other = await dashboard.fetch(new Request(DASH + '/api/feedback', { headers: { 'cf-access-jwt-assertion': token } }), denv);
  assert.equal(other.headers.get('referrer-policy'), 'no-referrer', 'the rest of the dashboard as it was');
  const api = await (await dashboard.fetch(new Request(DASH + '/api/feedback', { headers: { 'cf-access-jwt-assertion': token } }), denv)).json();
  assert.equal(api.reports[0].thread.closed, true, '/api/feedback carries the talks too');
  assert.equal(await feedbackAdmin(new Request(DASH + '/feedback/reply'), denv, new URL(DASH + '/feedback/reply')).then((x) => x.status), 405);
});

test('replies: the same statements in schema.sql, the migration and the code', () => {
  const schema = readFileSync(new URL('../schema.sql', import.meta.url), 'utf8');
  const mig = readFileSync(new URL('../migrations/0014-feedback-replies.sql', import.meta.url), 'utf8');
  for (const s of THREAD_DDL) assert.ok(schema.includes(s + ';') && mig.includes(s + ';'), s.slice(0, 60));
  const idx = readFileSync(new URL('../src/index.js', import.meta.url), 'utf8');
  assert.match(idx, /if \(FEEDBACK_PATHS\.includes\(url\.pathname\)\) \{\s*const allowed = await appAllowed\(request, env, sideLimiter\(env\)\);/, 'both behind the per-IP limit of Report a problem');
  assert.match(idx, /const FEEDBACK_PATHS = \['\/v1\/feedback', '\/v1\/feedback\/replies', '\/v1\/feedback\/answer'\];/);
  for (const s of FEEDBACK_DDL) assert.ok(!s.includes('feedback_threads'), 'the 1.2.0 statements are as they were');
});

test('replies: both routes answer busy past the per-IP limit of the form, before reading anything', async () => {
  const E = { DB: fakeD1(), RL_SIDE: { limit: async () => ({ success: false }) } };
  for (const [path, b] of [['/v1/feedback/replies', { v: 1, t: [TOK(1)] }], ['/v1/feedback/answer', { v: 1, t: TOK(1), text: 'ok fine' }]]) {
    const r = await worker.fetch(post(path, b), E);
    assert.equal(r.status, 429, path);
    assert.equal(await err(r), 'busy');
  }
});

test('replies: a rowid used again after the table was emptied never ties a new report to an old talk', async () => {
  const E = env();
  const old = Date.parse('2026-10-01T12:00:00Z');
  await feedbackRoute(post('/v1/feedback', body({ t: TOK(1) })), E, { now: old });
  const h1 = await keyOf(TOK(1));
  await devAction(E.DB, { action: 'reply', h: h1, text: 'Old answer to an old report' }, old);
  // 40 days on, the old report goes with the next one and its rowid comes back
  const now = old + 40 * 864e5;
  await feedbackRoute(post('/v1/feedback', body({ id: ID(2), t: TOK(2), text: 'A brand new report, nothing to do with the old one' })), E, { now });
  assert.equal(E.DB.raw.prepare('SELECT rowid AS r FROM feedback').get().r, thread(E.DB, h1).report, 'the same rowid again');
  const rows = await withThreads(E.DB, await listFeedback(E.DB));
  const fresh = rows.find((r) => !r.gone);
  assert.equal(fresh.thread.h, await keyOf(TOK(2)), 'the new report shows its own talk');
  assert.equal(rows.find((r) => r.gone).thread.h, h1, 'the old talk is listed as gone');
});

test('replies: talks of reports past the newest listed still show, with their report', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  await devAction(E.DB, { action: 'reply', h: await keyOf(TOK(1)), text: 'An answer' });
  for (let i = 2; i < 6; i++) await send(E, { id: ID(i), t: TOK(i) });
  const rows = await withThreads(E.DB, await listFeedback(E.DB, { limit: 2 }));
  const k1 = await keyOf(TOK(1));
  const first = rows.find((r) => r.thread?.h === k1);
  assert.ok(first && !first.gone && first.text === body().text, 'the first report and its talk, though not among the 2 newest');
});

test('replies: /feedback has tabs by state, a search (text, contact, #number), 20 a page by the last thing that happened', async () => {
  const E = env();
  const base = Date.now() - 5 * 3600_000;
  for (let i = 1; i <= 45; i++) await feedbackRoute(post('/v1/feedback', body({ id: ID(100 + i), t: TOK(i), text: `Report number ${i} about something`, ...(i === 7 ? { contact: 'ghost_player' } : {}) })), E, { now: base + i * 1000 });
  const h = async (i) => keyOf(TOK(i));
  await devAction(E.DB, { action: 'reply', h: await h(3), text: 'Waiting for the person' }, base + 3_600_000);
  await devAction(E.DB, { action: 'fixed', h: await h(4), version: '1.2.5' });
  await devAction(E.DB, { action: 'close', h: await h(4) });
  await devAction(E.DB, { action: 'close', h: await h(5) });
  const all = await withThreads(E.DB, await listFeedback(E.DB, { limit: 300 }));
  const view = (q) => queryFeedback(E.DB, feedbackView(new URL('https://d.example/feedback' + q)));
  const p1 = await view('');
  assert.equal(p1.length, 20);
  assert.deepEqual(p1.view.counts, { all: 45, wait: 42, active: 1, fixed: 1, closed: 2 });
  assert.equal(p1.view.pages, 3);
  // the newest thing first: the developer's message (Fixed and Close don't move a talk up: they don't renew its 90 days)
  assert.equal(p1[0].thread.h, await h(3), 'the newest thing first');
  assert.equal((await view('?p=3')).length, 5);
  assert.equal((await view('?p=99')).view.p, 3, 'past the end: the last page');
  assert.deepEqual((await view('?f=active')).map((r) => r.thread.h), [await h(3)]);
  assert.deepEqual((await view('?f=fixed')).map((r) => r.thread.h), [await h(4)], 'fixed and closed: in both tabs');
  assert.equal((await view('?f=closed')).length, 2);
  assert.equal((await view('?f=nope')).view.f, 'all');
  assert.deepEqual((await view('?q=ghost_PLAYER')).map((r) => r.thread.h), [await h(7)], 'by contact, any case');
  const k9 = await h(9);
  const id = all.find((r) => r.thread?.h === k9).id;
  assert.deepEqual((await view(`?q=%23${id}`)).map((r) => r.id), [id], 'by #number');
  assert.equal((await view('?q=Waiting for the person')).length, 1, 'by a message');
  const html = feedbackPage(await view('?f=wait&q=<script>&p=2'), Date.now());
  assert.ok(!html.includes('<script>'), 'the search is escaped back into the page');
  assert.match(html, /<form class="find" method="get" action="\/feedback"><input type="hidden" name="f" value="wait">/);
  assert.match(html, /Nada com este filtro ou esta pesquisa/);
  const page = feedbackPage(await view('?p=2'), Date.now());
  assert.match(page, /<a href="\/feedback\?p=3">Mais antigas →<\/a>/);
  assert.match(page, /<a href="\/feedback">← Mais recentes<\/a>/);
  assert.match(page, /Página 2 de 3 · 45 no total/);
  assert.match(page, /<a href="\/feedback\?f=wait">Por responder <b>42<\/b><\/a>/);
  // the closed and fixed one keeps its version field; the one with a contact says whom you answer
  const f = feedbackPage(await view('?f=fixed'), Date.now());
  assert.match(f, /Conversa fechada[\s\S]*name="action" value="fixed"/);
  assert.doesNotMatch(f, /value="reply"/);
  assert.match(feedbackPage(await view('?q=ghost_player'), Date.now()), /A responder a <span class="cv">ghost_player<\/span>/);
});

test('replies: no stored XSS: a tampered contact, version or message is shown as text on /feedback', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  const h = await keyOf(TOK(1));
  // as if the database were written by hand (the routes never let these through)
  E.DB.raw.prepare("UPDATE feedback_threads SET contact = ?, fixed = ? WHERE h = ?").run('<script>alert(1)</script>', '"><img src=x onerror=alert(2)>', h);
  E.DB.raw.prepare("INSERT INTO feedback_msgs (h, n, ts, who, text) VALUES (?, 1, 0, 'dev', ?)").run(h, '<svg onload=alert(3)>');
  const html = feedbackPage(await queryFeedback(E.DB, {}), Date.now());
  assert.ok(!/<script>alert|<img src=x|<svg onload/i.test(html), 'never as HTML');
  assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;/);
  assert.match(html, /value="&quot;&gt;&lt;img src=x onerror=alert\(2\)&gt;"/);
  assert.match(html, /&lt;svg onload=alert\(3\)&gt;/);
  // and the routes refuse them in the first place
  assert.equal((await send(E, { id: ID(2), t: TOK(2), contact: '<script>alert(1)</script>' })).status, 400);
  assert.equal((await devAction(E.DB, { action: 'fixed', h, version: '"><img>' })).status, 400);
});

test('replies: states never contradict: a closed talk is in Fechadas only, whoever wrote last, and stays so', async () => {
  const E = env();
  for (const i of [1, 2]) await send(E, { id: ID(i), t: TOK(i) });
  const [h1, h2] = [await keyOf(TOK(1)), await keyOf(TOK(2))];
  await devAction(E.DB, { action: 'reply', h: h1, text: 'Dev wrote last' });
  await devAction(E.DB, { action: 'reply', h: h2, text: 'Dev asked' });
  assert.equal((await answer(E, TOK(2), 'Person wrote last')).status, 204);
  for (const h of [h1, h2]) await devAction(E.DB, { action: 'close', h });
  const v = (await queryFeedback(E.DB, {})).view.counts;
  assert.deepEqual(v, { all: 2, wait: 0, active: 0, fixed: 0, closed: 2 });
  const html = feedbackPage(await queryFeedback(E.DB, {}), Date.now());
  assert.doesNotMatch(html, /Por responder<\/span>|Ativa · à espera/);
  // the app sees the same: closed, and no answer is taken
  const r = await ask(E, [TOK(1), TOK(2)]);
  assert.ok(r[TOK(1)].closed && r[TOK(2)].closed);
  assert.equal(await err(await answer(E, TOK(1), 'one more')), 'wait');
  // closing again or marking it fixed keeps it closed
  await devAction(E.DB, { action: 'fixed', h: h1, version: '1.2.5' });
  assert.deepEqual((await queryFeedback(E.DB, {})).view.counts, { all: 2, wait: 0, active: 0, fixed: 1, closed: 2 });
});

test('replies: no duplicate when the network fails half way: a message sent again is kept once', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  const h = await keyOf(TOK(1));
  // the dashboard's form posted twice
  assert.equal(await devAction(E.DB, { action: 'reply', h, text: 'Which phone is it?' }), null);
  assert.equal(await devAction(E.DB, { action: 'reply', h, text: 'Which phone is it?' }), null);
  assert.equal((await ask(E, [TOK(1)]))[TOK(1)].m.length, 1);
  // the app's answer got through but its answer was lost, and the app sends it again
  assert.equal((await answer(E, TOK(1), 'Pixel 8')).status, 204);
  assert.equal(await err(await answer(E, TOK(1), 'Pixel 8')), 'wait');
  const t = (await ask(E, [TOK(1)]))[TOK(1)];
  assert.deepEqual(t.m.map((m) => m.who), ['dev', 'you']);
  assert.equal(t.answers, 1);
});

test('replies: the .zip files stay behind Access and the page reads one page from the database', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  const denv = { TEAM_DOMAIN: TEAM, POLICY_AUD: AUD, DASHBOARD_EMAIL: EMAIL, DB: E.DB };
  assert.equal((await dashboard.fetch(new Request(DASH + '/feedback/zip?id=1'), denv)).status, 403, 'no Access, no .zip');
  const r = await dashboard.fetch(new Request(DASH + '/feedback/zip?id=1', { headers: { 'cf-access-jwt-assertion': await jwt(), 'sec-fetch-site': 'cross-site' } }), denv);
  assert.equal(r.status, 403, 'a link on another site never starts the download');
  const src = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.match(src, /rows = await queryFeedback\(env\.DB, feedbackView\(url\)\);/, 'the page: counted and paged in D1');
  const fb = readFileSync(new URL('../src/feedback.js', import.meta.url), 'utf8');
  assert.match(fb, /ORDER BY act DESC, id DESC LIMIT \? OFFSET \?/);
  assert.ok(THREAD_DDL.includes('CREATE INDEX IF NOT EXISTS feedback_threads_state ON feedback_threads (closed, lastwho, last)'));
});

test('replies: a body with no Content-Length is read only up to the limit, on both routes', async () => {
  for (const path of ['/v1/feedback/replies', '/v1/feedback/answer']) {
    let pulled = 0;
    const big = new ReadableStream({ pull(c) { if (pulled >= 1024) return c.close(); pulled++; c.enqueue(new Uint8Array(1024).fill(32)); } }, { highWaterMark: 0 });
    const r = new Request(BASE + path, { method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.9' }, body: big, duplex: 'half' });
    assert.equal((await worker.fetch(r, env())).status, 400, path);
    assert.ok(pulled < 64, `${path}: ${pulled} KB read of 1 MB`);
  }
});

test('replies: a contact past 30 days is never shown, and the next report deletes it, cron or not', async () => {
  const E = env();
  await send(E, { t: TOK(1), contact: 'player@example.com' });
  const h = await keyOf(TOK(1));
  const old = new Date(Date.now() - 31 * 864e5).toISOString().slice(0, 10);
  E.DB.raw.prepare('UPDATE feedback_threads SET day = ? WHERE h = ?').run(old, h);
  // no cron ran: the page and the API don't show it
  const page = await queryFeedback(E.DB, { f: 'all' });
  assert.equal(page.find((r) => r.thread?.h === h)?.thread.contact, null, 'the page');
  assert.equal((await listThreads(E.DB)).find((r) => r.thread.h === h)?.thread.contact, null, 'the API');
  // and someone else's report deletes it
  await send(E, { id: ID(2), t: TOK(2) });
  assert.equal(thread(E.DB, h).contact, null, 'gone with the next report');
  await send(E, { id: ID(3), t: TOK(3), contact: 'ghost_player' });
  assert.equal(thread(E.DB, await keyOf(TOK(3))).contact, 'ghost_player', 'a new one stays');
});

test('replies: a talk keeps the hour of its report and the minute of its messages, never the exact time', async () => {
  const E = env();
  await send(E, { t: TOK(1) });
  const h = await keyOf(TOK(1));
  assert.equal(thread(E.DB, h).last % 3_600_000, 0, 'opened: the hour, like the report');
  const at = Date.UTC(2026, 11, 16, 10, 17, 42, 123);
  await devAction(E.DB, { action: 'reply', h, text: 'Which phone is it?' }, at);
  assert.equal(thread(E.DB, h).last, Date.UTC(2026, 11, 16, 10, 17), 'a message: the minute');
  assert.equal((await answer(E, TOK(1), 'A Galaxy S21.')).status, 204);
  assert.equal(thread(E.DB, h).last % 60_000, 0, 'an answer: the minute');
});

test('replies: Fixed and Close don\'t keep a talk longer (the 90 days count from the last message)', async () => {
  const E = env();
  await send(E, { t: TOK(1), contact: 'ghost_player' });
  const h = await keyOf(TOK(1));
  const at = Date.UTC(2026, 11, 16, 10, 17);
  await devAction(E.DB, { action: 'reply', h, text: 'Fixed soon.' }, at);
  await devAction(E.DB, { action: 'fixed', h, version: '1.2.5' }, at + 80 * 864e5);
  await devAction(E.DB, { action: 'close', h }, at + 85 * 864e5);
  assert.equal(thread(E.DB, h).last, at);
  assert.equal(thread(E.DB, h).contact, null, 'Close still deletes the contact');
  await pruneThreads(E.DB, at + (THREAD_KEEP_DAYS + 1) * 864e5);
  assert.equal(thread(E.DB, h), undefined);
});
