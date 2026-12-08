// The problems and ideas sent from the app's form (/feedback) and the crash reports (/crashes) have their own tabs on every page of
// the dashboard, in the same order, and a card on the Resumo with the 30 days' counts and a link to each (/api/sent, dashboard/v5/sent.js).
// Text from outside never goes into a page raw.
import { test, beforeEach, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import { TABS, tabLinks, topBar } from '../src/tabs.js';
import { FEEDBACK_DDL, FEEDBACK_STORE, countFeedback, feedbackPage } from '../src/feedback.js';
import { CRASH_DDL, countCrashes, crashesPage, listCrashes } from '../src/crash.js';
import dashboard, { cachedSent } from '../src/dashboard.js';
import { resetAccessCache } from '../src/access.js';
import { ASSETS } from '../src/assets.js';
import { sentHtml, sentCounts, count } from '../dashboard/v5/sent.js';

const read = (p) => readFileSync(new URL(p, import.meta.url), 'utf8').replaceAll('\r\n', '\n');
const NOW = Date.parse('2026-12-08T12:00:00Z');
const day = (ago) => new Date(NOW - ago * 864e5).toISOString().slice(0, 10);
const navOf = (html) => {
  const all = [...html.matchAll(/<nav class="tabs" aria-label="[^"]*">([\s\S]*?)<\/nav>/g)];
  assert.equal(all.length, 1, 'one tab bar');
  return all[0][1];
};
const order = (nav) => [...nav.matchAll(/<a href="([^"]+)"/g)].map((m) => m[1]);
const current = (nav) => [...nav.matchAll(/<a href="([^"]+)"[^>]*aria-current="page"/g)].map((m) => m[1]);

// ------------------------------------------------------------------ Access, as in impacto.test.mjs
const TEAM = 'https://sent-team.cloudflareaccess.com', AUD = 'c'.repeat(64), EMAIL = 'owner@example.com';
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
const get = (path, token) => new Request('https://stats-dashboard.example.workers.dev' + path, { headers: token ? { 'cf-access-jwt-assertion': token } : {} });

function filled() {
  const DB = fakeD1();
  for (const s of [...FEEDBACK_DDL, ...CRASH_DDL]) DB.raw.exec(s);
  const fb = (kind, ago, text = 'Some words about it here') => DB.raw.prepare("INSERT INTO feedback (day, ts, app, kind, win, text, zip_size) VALUES (?, ?, '1.2.0', ?, '', ?, 0)")
    .run(day(ago), NOW - ago * 864e5, kind, text);
  const cr = (kind, ago, text = 'What happened: it closed\n') => DB.raw.prepare("INSERT INTO crash_reports (day, ts, app, kind, summary, text) VALUES (?, ?, '1.2.0', ?, '', ?)")
    .run(day(ago), NOW - ago * 864e5, kind, text);
  for (let i = 0; i < 4; i++) fb('problem', i);
  for (let i = 0; i < 2; i++) fb('idea', i);
  fb('problem', 45);                      // older than the 30 days: not counted
  for (let i = 0; i < 120; i++) cr(['dotnet', 'native', 'hang'][i % 3], i % 25);
  cr('dotnet', 60);
  return DB;
}

// ------------------------------------------------------------------ the tabs

test('tabs: Resumo, Sugestões, Problemas, Crashes and Dados, in that order, on every page, with its own tab marked', () => {
  assert.deepEqual(TABS.map((t) => t.href), ['/dashboard', '/sugestoes', '/feedback', '/crashes', '/data']);
  assert.deepEqual(TABS.map((t) => t.name), ['Resumo', 'Sugestões', 'Problemas', 'Crashes', 'Dados']);
  const pages = {
    '/dashboard': read('../dashboard/v5/index.html'),
    '/sugestoes': read('../dashboard/sug/index.html'),
    '/data': read('../dashboard/v4/index.html'),
    '/feedback': feedbackPage([], NOW),
    '/crashes': crashesPage([], NOW),
  };
  for (const [path, html] of Object.entries(pages)) {
    const nav = navOf(html);
    assert.equal(nav, tabLinks(path), `${path}: the same tabs, written the same way`);
    assert.deepEqual(order(nav), TABS.map((t) => t.href), `${path}: the same order`);
    assert.deepEqual(current(nav), [path], `${path}: only its own tab is marked`);
  }
  // the packed copies the Worker serves are the files
  for (const f of ['v5/index.html', 'sug/index.html', 'v4/index.html', 'v5/sent.js', 'v5/home.js', 'v5/home.css']) {
    assert.equal(ASSETS[f].body, read(`../dashboard/${f}`), `packed: ${f} (node tools/dashboard-assets.mjs)`);
  }
});

test('tabs: /feedback and /crashes carry the Resumo\'s top bar and stylesheet, and no colour of their own', () => {
  for (const [path, html] of [['/feedback', feedbackPage([], NOW)], ['/crashes', crashesPage([], NOW)]]) {
    assert.ok(html.includes(topBar(path)), `${path}: the top bar`);
    assert.match(html, /<link rel="stylesheet" href="\/d\/v5\/home\.css">/);
    assert.match(html, /<link rel="icon" href="\/d\/logo\.svg"/);
    assert.ok(!/<script/i.test(html), `${path}: no script`);
    assert.ok(!/#[0-9a-f]{3,8}\b/i.test(html.replace(/<main[\s\S]*$/, '')), `${path}: no colour written by hand, only home.css tokens`);
    assert.ok(!/<a href="\/dashboard">Voltar/.test(html), `${path}: the tabs take the place of the old link back`);
  }
  // on a narrow phone five tabs scroll sideways inside the bar instead of making the page wider
  const css = read('../dashboard/v5/home.css');
  assert.match(css, /\.tabs \{[^}]*min-width: 0; overflow-x: auto;/);
  assert.match(css, /\.tabs a \{[^}]*white-space: nowrap; flex: none;/);
});

test('tabs: the Worker serves /feedback and /crashes behind Access, with the tabs, its stylesheet allowed and still no script', async () => {
  const env = { TEAM_DOMAIN: TEAM, POLICY_AUD: AUD, DASHBOARD_EMAIL: EMAIL, DB: filled() };
  for (const path of ['/feedback', '/crashes']) {
    assert.equal((await dashboard.fetch(get(path), env)).status, 403, `${path}: Access first`);
    const r = await dashboard.fetch(get(path, await jwt()), env);
    assert.equal(r.status, 200);
    const csp = r.headers.get('content-security-policy');
    assert.match(csp, /default-src 'none'/);
    assert.match(csp, /style-src 'self' 'unsafe-inline'/);
    assert.match(csp, /img-src 'self'/);
    assert.ok(!/script-src/.test(csp), 'no script may run');
    assert.deepEqual(current(navOf(await r.text())), [path]);
  }
  // the stylesheet and the logo the pages link to are served
  for (const p of ['/d/v5/home.css', '/d/logo.svg']) assert.equal((await dashboard.fetch(get(p, await jwt()), env)).status, 200, p);
});

// ------------------------------------------------------------------ the counts

test('counts: crashes of the 30 days count every report (not only the 100 the page lists), as the problems and ideas do', async () => {
  const DB = filled();
  assert.deepEqual(await countCrashes(DB, NOW), { dotnet: 40, native: 40, hang: 40 });
  assert.deepEqual(await countFeedback(DB, NOW), { problem: 4, idea: 2 });
  assert.deepEqual(await countCrashes(fakeD1(), NOW), { dotnet: 0, native: 0, hang: 0 }, 'nothing before the first report made the table');
  const rows = await listCrashes(DB, { limit: 100 });
  assert.equal(rows.length, 100);
  assert.match(crashesPage(rows, NOW, [], await countCrashes(DB, NOW)), /Erro do \.NET: <b>40<\/b>/);
});

test('/api/sent: only behind Access, numbers only, kept in the memo', async () => {
  const DB = filled();
  const env = { TEAM_DOMAIN: TEAM, POLICY_AUD: AUD, DASHBOARD_EMAIL: EMAIL, DB };
  assert.equal((await dashboard.fetch(get('/api/sent'), env)).status, 403);
  const r = await dashboard.fetch(get('/api/sent', await jwt()), env);
  assert.equal(r.status, 200);
  assert.equal(r.headers.get('cache-control'), 'no-store');
  const body = await r.text();
  assert.ok(!body.includes('Some words') && !body.includes('What happened'), 'no text of any report');
  const S = JSON.parse(body);
  assert.equal(S.days, 30);
  assert.deepEqual(Object.keys(S.feedback).sort(), ['idea', 'problem']);
  assert.deepEqual(Object.keys(S.crashes).sort(), ['dotnet', 'hang', 'native']);
  assert.equal(DB.raw.prepare("SELECT COUNT(*) AS n FROM memo WHERE k LIKE 'sent|%'").get().n, 1);
  // the memo answers the second time, even with the reports gone
  const DB2 = filled();
  assert.deepEqual((await cachedSent(DB2, NOW)).feedback, { problem: 4, idea: 2 });
  DB2.raw.exec('DELETE FROM feedback');
  assert.deepEqual((await cachedSent(DB2, NOW + 1000)).feedback, { problem: 4, idea: 2 });
});

// ------------------------------------------------------------------ the card on the Resumo

test('card: the two counts (problems and ideas, crashes) with a link to each page', () => {
  const html = sentHtml({ days: 30, feedback: { problem: 4, idea: 2 }, crashes: { dotnet: 1, native: 2, hang: 3 } });
  assert.match(html, /<h2>Enviados pela app<\/h2>/);
  assert.match(html, /<span class="ps-n">4<\/span><span class="ps-l"><a href="\/feedback">Problemas<\/a><\/span>/);
  assert.match(html, /<span class="ps-n">2<\/span><span class="ps-l"><a href="\/feedback">Ideias<\/a><\/span>/);
  assert.match(html, /<span class="ps-n">6<\/span><span class="ps-l"><a href="\/crashes">Crashes<\/a><\/span>/);
  assert.match(html, /<a href="\/feedback">Problemas<\/a>; os relatórios de crash em <a href="\/crashes">Crashes<\/a>/);
  assert.ok(!/Não deu para ler/.test(html));
  // zero is a number, not a gap
  assert.match(sentHtml({ feedback: { problem: 0, idea: 0 }, crashes: { dotnet: 0, native: 0, hang: 0 } }), /<span class="ps-n">0<\/span>/);
});

test('card: shown even when the counts fail or nobody used the app in 7 days, with the links', () => {
  const html = sentHtml(null);
  assert.equal((html.match(/<span class="ps-n">—<\/span>/g) || []).length, 3);
  assert.match(html, /Não deu para ler as contagens agora/);
  assert.match(html, /href="\/feedback"/);
  assert.match(html, /href="\/crashes"/);
  // in the page itself before any script runs, and never hidden with the empty page's cards
  const index = read('../dashboard/v5/index.html');
  assert.match(index, /<section class="card sent" id="sent">[^\n]*href="\/feedback"[^\n]*href="\/crashes"[^\n]*<\/section>/);
  const hide = /body:not\(\.empty\) \.welcome,[^{]*\{/.exec(read('../dashboard/v5/home.css'))[0];
  assert.ok(!hide.includes('.sent'), 'not in the list the empty page hides');
  // asked on its own at every load, before and apart from the brief (like the release band)
  const home = read('../dashboard/v5/home.js');
  assert.match(home, /async function load\(\) \{\n  renderRelease\(\);\n  renderSent\(\);/);
  assert.match(home, /try \{ S = await get\('\/api\/sent'\); \} catch/);
});

test('card: what comes back from /api/sent goes in only as a number; text from outside never enters raw', () => {
  const evil = '<img src=x onerror=alert(1)>';
  const html = sentHtml({ feedback: { problem: evil, idea: '<script>alert(1)</script>' }, crashes: { dotnet: evil, native: 1, hang: 1 }, note: evil, [evil]: 1 });
  assert.ok(!/<img|<script|onerror/i.test(html));
  assert.deepEqual(sentCounts({ feedback: { problem: '7', idea: -1 }, crashes: { dotnet: 1, native: NaN, hang: 1 } }), { problems: null, ideas: null, crashes: null });
  assert.deepEqual(sentCounts({ feedback: { problem: 3.7, idea: 1e3 }, crashes: { dotnet: 1, native: 2, hang: 3 } }), { problems: 3, ideas: 1000, crashes: 6 });
  assert.equal(count(Infinity), null);
  assert.equal(count({ valueOf: () => 5 }), null);
});

test('pages: a hostile report is escaped on /feedback and /crashes with the new top bar', () => {
  const evil = '</pre></main><script>alert(1)</script><img src=x onerror=alert(2)><a href="javascript:alert(3)">x</a>';
  const fb = feedbackPage([{ id: 1, day: day(0), ts: NOW, app: '1.2.0', kind: 'problem', win: '', text: evil, zip_size: 0 },
    { id: 2, day: day(0), ts: NOW, app: '"><script>', kind: '<x-k>', win: '', text: 'x', zip_size: 0 }], NOW, { bytes: 0, cap: FEEDBACK_STORE });
  const cr = crashesPage([{ id: 1, day: day(0), ts: NOW, app: '1.2.0', kind: 'native', summary: evil, text: `What happened: ${evil}\n` }], NOW,
    [{ app: '1.2.0', kind: '<x-i>', summary: evil, n: 1, last: '<x-u>' }]);
  for (const html of [fb, cr]) {
    assert.ok(!/<script|<img src=x|<a href="javascript|<x-/i.test(html));
    assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;/);
    assert.equal((html.match(/<\/main>/g) || []).length, 1, 'the text can\'t close the page early');
  }
});

test('Sugestões: a line says the ideas sent from the app\'s form are in Problemas', () => {
  const html = read('../dashboard/sug/index.html');
  assert.match(html, /<p class="note" id="form-ideas">As ideias e os problemas enviados pelo formulário da app \(Log &gt; Report a problem\) não estão aqui: estão em <a href="\/feedback">Problemas<\/a>\.<\/p>/);
  // and the Resumo's note names the pages by their tabs
  assert.match(read('../dashboard/v5/home.js'), /em <a href="\/crashes">Crashes<\/a>; os problemas e as ideias enviados pelo formulário da app, com o \.zip, em <a href="\/feedback">Problemas<\/a>/);
});
