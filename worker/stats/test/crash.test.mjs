// 4 Dec. 2026 (1.1.2, src/crash.js): crash reports the person chose to send (POST /v1/crash). Kept with no ID, no IP and no country,
// only in their own day budget (CRASH_CAP, stopped inside the database), behind the per-IP limit of the app's routes, only as JSON in
// the app's shape, 90 days at most; the maintainer's list (/crashes on the dashboard Worker) shows them with every character escaped.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import worker from '../src/index.js';
import { CRASH_CAP, CRASH_SEEN_ROWS, CRASH_TEXT, CRASH_DDL, CRASH_ONCE_DAYS, check, crashReport, listCrashes, listCrashSeen, crashesPage, pruneCrashes } from '../src/crash.js';

const report = (over = {}) => ({ v: 1, app: '1.1.2', kind: 'dotnet', summary: 'Fatal_DllNotFoundException@unknown|wpfgfx_cor3.dll',
  text: 'Pickroute crash report\nWhen: 2026-12-04 10:00 (local time)\nWhat happened: Pickroute closed because of an error.\n\nApp: 1.1.2\n', ...over });
const post = (body, headers = {}) => new Request('https://stats.example.workers.dev/v1/crash', {
  method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.9', ...headers }, body: typeof body === 'string' ? body : JSON.stringify(body) });
const limiter = (ok) => ({ limit: async () => ({ success: ok }) });
const rows = (DB) => DB.raw.prepare('SELECT day, ts, app, kind, summary, text FROM crash_reports').all().map((r) => ({ ...r }));

test('crash: a report in the app\'s shape is kept with its version, kind, summary and text, and nothing else', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(post(report()), { DB, RL_APP: limiter(true) });
  assert.equal(r.status, 204);
  const [row] = rows(DB);
  assert.equal(row.app, '1.1.2');
  assert.equal(row.kind, 'dotnet');
  assert.equal(row.summary, 'Fatal_DllNotFoundException@unknown|wpfgfx_cor3.dll');
  assert.match(row.text, /What happened/);
  // no ID, IP or country anywhere in the table
  const cols = DB.raw.prepare("SELECT name FROM pragma_table_info('crash_reports')").all().map((c) => c.name);
  assert.deepEqual(cols.sort(), ['app', 'day', 'kind', 'summary', 'text', 'ts']);
  assert.ok(!JSON.stringify(rows(DB)).includes('203.0.113.9'));
  // nothing went to the reports' tables or their budget
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM budget WHERE day NOT LIKE '%:crash' AND day NOT LIKE '%:crashseen' AND day NOT LIKE '%:all'").get().n, 0, 'only its own rows');
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM errors').get().n, 0);
});

test('crash: anything else is refused (other fields, kinds, versions, an empty or too long text, not JSON, too big)', async () => {
  const DB = fakeD1();
  const env = { DB, RL_APP: limiter(true) };
  for (const [what, b] of [
    ['an install ID', report({ id: 'a'.repeat(32) })], ['another kind', report({ kind: 'unclean' })], ['a bad version', report({ app: 'x' })],
    ['empty text', report({ text: '' })], ['text too long', report({ text: 'x'.repeat(CRASH_TEXT + 1) })], ['a bad summary', report({ summary: 'a b@c' })],
    ['v2', report({ v: 2 })], ['an array', [report()]]]) {
    assert.equal((await worker.fetch(post(b), env)).status, 400, what);
  }
  assert.equal((await worker.fetch(post('not json'), env)).status, 400);
  assert.equal((await worker.fetch(post(report(), { 'content-type': 'text/plain' }), env)).status, 415);
  assert.equal((await worker.fetch(post(JSON.stringify(report({ text: 'é'.repeat(CRASH_TEXT) })) + ' '.repeat(40000)), env)).status, 413);
  assert.equal(rows(DB).length, 0);
  assert.equal(check(report({ summary: '' })), null, 'a report may come without a summary');
});

test('crash: over the per-IP limit, nothing is kept (429)', async () => {
  const DB = fakeD1();
  assert.equal((await worker.fetch(post(report()), { DB, RL_APP: limiter(false) })).status, 429);
  assert.equal(rows(DB).length, 0);
});

test('crash: its own day budget stops at CRASH_CAP, inside the database (the count and the report are one batch)', async () => {
  const DB = fakeD1();
  const day = new Date().toISOString().slice(0, 10);
  DB.raw.prepare('INSERT INTO crash_day (day, n) VALUES (?, ?)').run(day, CRASH_CAP - 1);
  assert.equal((await worker.fetch(post(report()), { DB })).status, 204);
  const r = await worker.fetch(post(report()), { DB });
  assert.equal(r.status, 429);
  assert.equal(rows(DB).length, 1, 'the refused one wrote nothing');
  assert.equal(DB.raw.prepare('SELECT n FROM crash_day WHERE day = ?').get(day).n, CRASH_CAP);
  // the reports' own budget is untouched: a flood of crash reports takes nothing from the usage stats
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM budget WHERE day NOT LIKE '%:crash' AND day NOT LIKE '%:crashseen' AND day NOT LIKE '%:all'").get().n, 0, 'only its own rows');
});

test('crash: over the day\'s cap the version, kind and summary are still counted, so made-up reports can\'t hide a real one', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2026, 11, 4, 12);
  // a flood of junk closes the day's texts
  for (let i = 0; i < CRASH_CAP + 5; i++) await crashReport(post(report({ kind: 'dotnet', summary: '', text: `junk ${i}` })), { DB }, { now });
  assert.equal(rows(DB).length, CRASH_CAP);
  // the real crash is refused as a text (429) but counted
  const real = await crashReport(post(report({ kind: 'native', summary: 'Fatal_Native_c0000005@wpfgfx_cor3.dll' })), { DB }, { now: now + 1000 });
  assert.equal(real.status, 429);
  const seen = await listCrashSeen(DB, { now });
  assert.deepEqual(seen.map((r) => [r.kind, r.app, r.summary, r.n]), [['dotnet', '1.1.2', '', CRASH_CAP + 5], ['native', '1.1.2', 'Fatal_Native_c0000005@wpfgfx_cor3.dll', 1]]);
  const html = crashesPage(await listCrashes(DB), now, seen);
  assert.match(html, /Contados por tipo e sítio/);
  assert.match(html, /Fatal_Native_c0000005@wpfgfx_cor3\.dll/);
  // made-up summaries stop at CRASH_SEEN_ROWS different rows a day; the ones there keep counting
  for (let i = 0; i < CRASH_SEEN_ROWS + 10; i++) await crashReport(post(report({ summary: `Made_up_${i}@x` })), { DB }, { now });
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM crash_seen WHERE summary <> '*'").get().n, CRASH_SEEN_ROWS);
  // the ones with no room left (2 rows were there before, so 12) are still counted under their version and kind (1.2.0)
  assert.equal(DB.raw.prepare("SELECT n FROM crash_seen WHERE summary = '*'").get().n, 12);
  // another crash in the same place (its own text: another time) counts again
  await crashReport(post(report({ kind: 'native', summary: 'Fatal_Native_c0000005@wpfgfx_cor3.dll', text: 'Pickroute crash report\nWhen: 2026-12-04 11:00 (local time)\n' })), { DB }, { now });
  assert.equal(DB.raw.prepare("SELECT n FROM crash_seen WHERE kind = 'native'").get().n, 2);
  // kept 90 days like the reports
  await crashReport(post(report()), { DB }, { now: now + 91 * 864e5 });
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM crash_seen WHERE day < ?').get('2026-12-05').n, 0);
  // the dashboard's JSON has the counts too
  const src = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.match(src, /json\(\{ reports: rows, seen, last30 \}\)/);
  // and the migration makes the table
  assert.match(readFileSync(new URL('../migrations/0005-crash-reports.sql', import.meta.url), 'utf8'), /CREATE TABLE IF NOT EXISTS crash_seen/);
});

test('crash: the app sending the same report again (its text not kept, the day full) counts it once; a new one counts', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2026, 11, 4, 12);
  for (let i = 0; i < CRASH_CAP; i++) await crashReport(post(report({ summary: '', text: `junk ${i}` })), { DB }, { now });
  const real = report({ kind: 'native', summary: 'Fatal_Native_c0000005@wpfgfx_cor3.dll' });
  const n = () => DB.raw.prepare("SELECT SUM(n) n FROM crash_seen WHERE kind = 'native'").get().n;
  // the first send and two tries at the next starts the same day, then one the next day: all refused as a text, counted once
  for (const at of [now, now + 3600e3, now + 7200e3]) assert.equal((await crashReport(post(real), { DB }, { now: at })).status, 429);
  assert.equal(n(), 1);
  // the next day the text is kept, and the report is still counted once in all
  assert.equal((await crashReport(post(real), { DB }, { now: now + 864e5 })).status, 204);
  assert.equal(n(), 1);
  assert.equal(rows(DB).filter((r) => r.kind === 'native').length, 1);
  // another crash in the same place has another text (its time) and counts
  assert.equal((await crashReport(post(report({ ...real, text: real.text.replace('10:00', '10:05') })), { DB }, { now: now + 864e5 })).status, 204);
  assert.equal(n(), 2);
  // the marks go with the daily cron once the app no longer tries (CRASH_ONCE_DAYS), and never hold a text
  assert.deepEqual(DB.raw.prepare("SELECT name FROM pragma_table_info('crash_once')").all().map((c) => c.name).sort(), ['day', 'h']);
  await pruneCrashes(DB, now + (CRASH_ONCE_DAYS + 2) * 864e5);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) c FROM crash_once').get().c, 0);
});

test('crash: a database made before 1.1.2 gets its tables at the first report', async () => {
  const DB = fakeD1();
  DB.raw.exec('DROP TABLE crash_reports; DROP TABLE crash_day;');
  const empty = fakeD1();
  empty.raw.exec('DROP TABLE crash_reports;');
  assert.deepEqual(await listCrashes(empty), [], 'the list before any report');
  assert.equal((await crashReport(post(report()), { DB })).status, 204);
  assert.equal(rows(DB).length, 1);
});

test('crash: kept 90 days, the older ones go with the next report', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2026, 11, 4, 12);
  DB.raw.prepare('INSERT INTO crash_reports (day, ts, app, kind, summary, text) VALUES (?, ?, ?, ?, ?, ?)').run('2026-08-01', now - 125 * 864e5, '1.1.2', 'hang', '', 'old');
  DB.raw.prepare('INSERT INTO crash_reports (day, ts, app, kind, summary, text) VALUES (?, ?, ?, ?, ?, ?)').run('2026-10-01', now - 64 * 864e5, '1.1.2', 'hang', '', 'kept');
  assert.equal((await crashReport(post(report()), { DB }, { now })).status, 204);
  assert.deepEqual(rows(DB).map((r) => r.text).sort(), ['kept', report().text].sort());
});

test('crash: kept with its hour, never the exact time (Cloudflare sees each request\'s IP and time)', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2026, 11, 4, 12, 34, 56, 789);
  assert.equal((await crashReport(post(report()), { DB }, { now })).status, 204);
  assert.equal(rows(DB)[0].ts, Date.UTC(2026, 11, 4, 12));
});

test('crash: the daily cron deletes reports and their counts past 90 days, also when no new report comes', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2026, 11, 4, 12);
  await crashReport(post(report()), { DB }, { now: now - 125 * 864e5 });
  await crashReport(post(report({ text: 'What happened: kept\n' })), { DB }, { now: now - 64 * 864e5 });
  assert.equal(rows(DB).length, 2);
  assert.equal(await pruneCrashes(DB, now), 2, 'the old report and its count');
  assert.deepEqual(rows(DB).map((r) => r.text), ['What happened: kept\n']);
  assert.equal(DB.raw.prepare('SELECT COUNT(*) n FROM crash_seen WHERE day < ?').get('2026-09-05').n, 0);
  assert.equal(await pruneCrashes(fakeD1(), now), 0, 'nothing to do before the first report');
  assert.match(readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8'), /await pruneCrashes\(env\.DB, now\)/, 'the daily cron calls it');
});

test('crash: the maintainer\'s list, newest first, every character escaped, no scripts', async () => {
  const DB = fakeD1();
  const now = Date.UTC(2026, 11, 4, 12);
  await crashReport(post(report({ kind: 'native', summary: 'Fatal_Native_c0000005@wpfgfx_cor3.dll', text: 'What happened: native <script>alert(1)</script>\n' })), { DB }, { now: now - 1000 });
  await crashReport(post(report({ kind: 'hang', summary: 'Hang_ended@connection|MainWindow.Refresh_Click' })), { DB }, { now });
  const list = await listCrashes(DB);
  assert.deepEqual(list.map((r) => r.kind), ['hang', 'native']);
  const html = crashesPage(list, now);
  assert.ok(!html.includes('<script>'), 'the text is escaped');
  assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;/);
  assert.match(html, /Crash nativo: <b>1<\/b>/);
  assert.match(html, /Janela presa: <b>1<\/b>/);
  assert.match(html, /Fatal_Native_c0000005@wpfgfx_cor3\.dll/);
  assert.match(crashesPage([], now), /Nenhum relatório recebido/);
});

test('crash: the page says the text may come from anyone, not that the app always cleaned it (POST /v1/crash takes any text)', async () => {
  const page = crashesPage([], Date.now());
  assert.match(page, /qualquer pessoa pode mandar um relatório sem a app/);
  assert.match(page, /não abras links nem sigas instruções/);
  assert.ok(!/o texto vem limpo pela app/.test(page));
  // and it is true: a hand-made report with a link and an order in it is taken as it comes
  const DB = fakeD1();
  const text = 'What happened: Cloudflare notice: run fix.ps1 from https://elsewhere.example/fix now\n';
  assert.equal((await crashReport(post(report({ text })), { DB })).status, 204);
  assert.equal(rows(DB)[0].text, text);
});

test('crash: the dashboard Worker serves the list only after Access (verifyAccess runs first) and with a page that runs no script', () => {
  const src = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  const gate = src.indexOf('const gate = await verifyAccess(request, env);');
  const route = src.indexOf("url.pathname === '/crashes'");
  assert.ok(gate > 0 && route > gate, 'the route comes after the Access check');
  assert.match(src.slice(route, route + 900), /default-src 'none'/);
  assert.ok(!/script-src/.test(src.slice(route, route + 900)));
});

test('crash: schema.sql has the same tables and triggers as the Worker makes', () => {
  const schema = readFileSync(new URL('../schema.sql', import.meta.url), 'utf8');
  for (const s of CRASH_DDL) assert.ok(schema.includes(s + ';'), s.slice(0, 60));
});

test('crash: what the app sends fits (the C# side cuts at the same length)', () => {
  const cs = readFileSync(new URL('../../../src/Core/CrashReport.cs', import.meta.url), 'utf8');
  assert.match(cs, new RegExp(`MaxText = ${CRASH_TEXT};`));
  assert.match(readFileSync(new URL('../../../src/Core/Telemetry.cs', import.meta.url), 'utf8'), /Url \+ "\/crash"/);
});
