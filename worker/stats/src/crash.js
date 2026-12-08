// 1.1.2: crash reports the person chose to send. When the app closed by itself, its next start shows the whole report (src/Core/CrashReport.cs
// in the app: the error's type, message and stack, or Windows' record of a native crash or a stuck window, with the user folder,
// accounts, Steam names, IPs, IDs and e-mails taken out) and asks Send or Don't send. Send posts it here, POST /v1/crash:
// { v: 1, app, kind, summary, text }. No install ID, no IP (the per-IP limit is RL_SIDE, keyed on a hash of it, see
// index.js ipAllowed), no country. Kept 90 days, like the rows with an install ID.
//
// Its own budget, outside the reports' day (index.js DAILY_ROWS): at most CRASH_CAP reports a UTC day, counted in crash_day and stopped
// by a trigger inside the database (the count and the report are one batch, so reports sent at the same moment can't all pass on the
// same reading). A report writes about 4 rows (the count, the report and its index), so at most ~400 writes a day next to the
// others' (index.js, latest.js) and, at 16,000 characters each, at most ~1.6 MB a day.
// The maintainer reads them on the dashboard Worker at /crashes (and /api/crashes), behind Cloudflare Access (dashboard.js).

export const CRASH_CAP = 100;
export const CRASH_TEXT = 16000;       // characters; the app cuts its report there too (CrashReport.MaxText)
export const CRASH_BODY = 65536;       // bytes: 16,000 characters of any language plus the rest
export const CRASH_KEEP_DAYS = 90;
export const CRASH_KINDS = ['dotnet', 'native', 'hang'];
// Every report in the app's shape is also counted by (day, version, kind, summary) in crash_seen, even over CRASH_CAP: a flood of
// made-up reports can close the day's texts, but a real crash still leaves its version, kind and place. At most CRASH_SEEN_ROWS
// different rows a day (a flood with made-up summaries stops there; the rows already there keep counting).
export const CRASH_SEEN_ROWS = 500;
// The app version is kept only when it can be one (versions.js: not newer than the newest release, a pre-release the project uses);
// any other is kept as 0.0.0-other, and those get at most this many of the day's rows, so made-up versions can't take the room of
// released ones. A summary that finds no room (the day full, or the made-up versions' share) is still counted, under its version
// and kind with the place OVERFLOW: a real crash always leaves its version and kind, and the dashboard says the day was full.
export const CRASH_SEEN_OTHER = 50;
export const OVERFLOW = '*';
// Requests a UTC day for the whole route, counted in the budget row <day>:crash (a trigger stops it inside the database). Past it the
// route answers 429 and, once this isolate has seen that, without touching the database: every request used to read and write
// crash_seen (up to 502 rows read each with the day's summaries full), outside any budget. At most about 5 writes a request
// (the count, crash_seen, its count, and under CRASH_CAP the report and its index), so ~5,000 writes a day at most.
export const CRASH_REQUESTS = 1000;
// What each request adds to the sum of the day budgets (all.js ALL_ROWS): the most one writes (the count, the summary's row and its count,
// the report's mark in crash_once, the day's texts count, the report and its index)
export const CRASH_WRITES = 7;
// A report is counted in crash_seen once: the app sends the same one again at its next starts (up to 3 times in 7 days) while its text
// wasn't kept (the day's texts full: 429), and each try used to count again. crash_once keeps a hash of each report counted (its
// version, kind, summary and text, which has the crash's time) for CRASH_ONCE_DAYS, longer than the app tries.
export const CRASH_ONCE_DAYS = 8;

export const CRASH_DDL = [
  'CREATE TABLE IF NOT EXISTS crash_reports (day TEXT NOT NULL, ts INTEGER NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, summary TEXT NOT NULL, text TEXT NOT NULL)',
  'CREATE INDEX IF NOT EXISTS crash_reports_day ON crash_reports (day)',
  'CREATE TABLE IF NOT EXISTS crash_day (day TEXT PRIMARY KEY, n INTEGER NOT NULL) WITHOUT ROWID',
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS crash_cap_${op.toLowerCase()} BEFORE ${op} ON crash_day WHEN NEW.n > ${CRASH_CAP} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
  'CREATE TABLE IF NOT EXISTS crash_seen (day TEXT NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, summary TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, app, kind, summary)) WITHOUT ROWID',
  // The route's requests a day (<day>:crash) and the different summaries a day (<day>:crashseen, kept by the trigger below so a request
  // reads one row instead of counting the day's crash_seen), in the budget table the other routes use (index.js)
  'CREATE TABLE IF NOT EXISTS budget (day TEXT PRIMARY KEY, rows INTEGER NOT NULL)',
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_crash_${op.toLowerCase()} BEFORE ${op} ON budget WHEN NEW.day LIKE '%:crash' AND NEW.rows > ${CRASH_REQUESTS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
  "CREATE TRIGGER IF NOT EXISTS crash_seen_count AFTER INSERT ON crash_seen BEGIN INSERT INTO budget (day, rows) VALUES (NEW.day || ':crashseen', 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1; END",
  // The rows of made-up versions a day (<day>:crashother, for CRASH_SEEN_OTHER), kept the same way ('0.0.0-other' is versions.js OTHER_VERSION)
  "CREATE TRIGGER IF NOT EXISTS crash_seen_other AFTER INSERT ON crash_seen WHEN NEW.app = '0.0.0-other' BEGIN INSERT INTO budget (day, rows) VALUES (NEW.day || ':crashother', 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1; END",
  // The reports already counted (CRASH_ONCE_DAYS), by a hash of the report; the daily cron deletes the old ones (pruneCrashes)
  'CREATE TABLE IF NOT EXISTS crash_once (h TEXT PRIMARY KEY, day TEXT NOT NULL) WITHOUT ROWID',
];

import { allKey } from './all.js';
import { appVersion, OTHER_VERSION } from './versions.js';
import { topBar, REPORT_CSS } from './tabs.js';

const VERSION = /^\d+\.\d+\.\d+(-[0-9A-Za-z.-]{1,30})?$/;
// The app's summary: a type and a place as the usage stats keep them (Telemetry.Summary), or nothing
const SUMMARY = /^([A-Za-z0-9_]{1,48}@[A-Za-z0-9_.<>`|+-]{1,120})?$/;
const KEYS = ['v', 'app', 'kind', 'summary', 'text'];
const plain = (o) => o !== null && typeof o === 'object' && !Array.isArray(o);
const noTable = (e) => /no such table/i.test(String(e && e.message));
const ymd = (t) => new Date(t).toISOString().slice(0, 10);

/** The body read up to max bytes and no further (Content-Length can be missing or wrong). Null when it is too big. */
async function readCapped(request, max) {
  if (!request.body) return '';
  const reader = request.body.getReader();
  const parts = [];
  let size = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    size += value.byteLength;
    if (size > max) { try { await reader.cancel(); } catch { /* gone already */ } return null; }
    parts.push(value);
  }
  const all = new Uint8Array(size);
  let at = 0;
  for (const p of parts) { all.set(p, at); at += p.byteLength; }
  return new TextDecoder('utf-8', { fatal: true }).decode(all);
}

/** A report as the app sends it, or a reason it isn't one. */
export function check(b) {
  if (!plain(b) || b.v !== 1 || !Object.keys(b).every((k) => KEYS.includes(k))) return 'bad';
  if (typeof b.app !== 'string' || !VERSION.test(b.app)) return 'bad app';
  if (!CRASH_KINDS.includes(b.kind)) return 'bad kind';
  if (b.summary !== undefined && (typeof b.summary !== 'string' || !SUMMARY.test(b.summary))) return 'bad summary';
  if (typeof b.text !== 'string' || b.text.length === 0 || b.text.length > CRASH_TEXT) return 'bad text';
  return null;
}

/** The report's mark in crash_once: SHA-256 (hex, first 128 bits) of its version, kind, summary and text as sent. */
export async function reportHash(b) {
  const data = new TextEncoder().encode(JSON.stringify([b.app, b.kind, b.summary || '', b.text]));
  const d = new Uint8Array(await crypto.subtle.digest('SHA-256', data));
  return [...d.slice(0, 16)].map((x) => x.toString(16).padStart(2, '0')).join('');
}

// Made once per database in this isolate, before the first report: the count of the day's summaries is kept by a trigger, so a database
// made before it (crash_seen there, the trigger not) would never stop at CRASH_SEEN_ROWS
const made = new WeakSet();
async function ready(db) {
  for (const s of CRASH_DDL) await db.prepare(s).run();
  made.add(db);
}

// The day this isolate saw the route's requests (closed) or the day's texts (texts) at their cap, per database: past them nothing is
// read or written for the route (closed) or for the texts (texts) until the next UTC day
const closed = new WeakMap(), texts = new WeakMap();
const later = (s) => new Response('later', { status: 429, headers: { 'retry-after': String(s) } });

/**
 * POST /v1/crash. <allowed>: the sender's IP is under its per-minute limit (index.js appAllowed with RL_SIDE). 204 when kept, 429 over
 * the limit or the day's cap, 4xx for anything that isn't a report.
 */
export async function crashReport(request, env, { allowed = true, now = Date.now() } = {}) {
  if (!allowed) return new Response('later', { status: 429, headers: { 'retry-after': '60' } });
  // Only JSON: a web page can't send that to another site without asking first (CORS preflight, which this Worker never allows)
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return new Response('json only', { status: 415 });
  if (Number(request.headers.get('content-length') || 0) > CRASH_BODY) return new Response('too big', { status: 413 });
  let b;
  try {
    const text = await readCapped(request, CRASH_BODY);
    if (text === null) return new Response('too big', { status: 413 });
    b = JSON.parse(text);
  } catch { return new Response('bad json', { status: 400 }); }
  const why = check(b);
  if (why) return new Response(why, { status: 400 });
  const day = ymd(now);
  if (closed.get(env.DB) === day) return later(3600);
  if (!made.has(env.DB)) await ready(env.DB);
  const app = await appVersion(env.DB, b.app, now);
  const key = [day, app, b.kind, b.summary || ''];
  const h = await reportHash(b);
  const room =`COALESCE((SELECT rows FROM budget WHERE day = ?), 0) < ?${app === OTHER_VERSION ? ' AND COALESCE((SELECT rows FROM budget WHERE day = ?), 0) < ?' : ''}`;
  const roomArgs = [`${day}:crashseen`, CRASH_SEEN_ROWS, ...(app === OTHER_VERSION ? [`${day}:crashother`, CRASH_SEEN_OTHER] : [])];
  // Counted first and on its own, so it is kept even when the day's texts are closed (see CRASH_SEEN_ROWS); the route's request
  // count in the same batch, so past CRASH_REQUESTS nothing of it is written. A report counted already (crash_once: the app trying
  // again a report whose text wasn't kept) isn't counted again
  const fresh = 'NOT EXISTS (SELECT 1 FROM crash_once WHERE h = ?)';
  const seen = () => [
    env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1').bind(`${day}:crash`),
    env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(allKey(day), CRASH_WRITES),
    env.DB.prepare(`UPDATE crash_seen SET n = n + 1 WHERE day = ? AND app = ? AND kind = ? AND summary = ? AND ${fresh}`).bind(...key, h),
    // A summary not seen today gets its own row while there is room; with none, it is counted under its version and kind with the
    // place OVERFLOW (one statement, so the room is read once)
    env.DB.prepare(`INSERT INTO crash_seen (day, app, kind, summary, n) SELECT ?, ?, ?, CASE WHEN ${room} THEN ? ELSE ? END, 1 WHERE NOT EXISTS `
      + `(SELECT 1 FROM crash_seen WHERE day = ? AND app = ? AND kind = ? AND summary = ?) AND ${fresh} ON CONFLICT (day, app, kind, summary) DO UPDATE SET n = n + 1`)
      .bind(day, app, b.kind, ...roomArgs, b.summary || '', OVERFLOW, ...key, h),
    env.DB.prepare('INSERT INTO crash_once (h, day) VALUES (?, ?) ON CONFLICT (h) DO NOTHING').bind(h, day),
    env.DB.prepare('DELETE FROM crash_seen WHERE day < ?').bind(ymd(now - CRASH_KEEP_DAYS * 864e5)),
  ];
  const over = (e) => /over budget/i.test(String(e && e.message));
  const shut = () => { closed.set(env.DB, day); return later(3600); };
  try { await env.DB.batch(seen()); } catch (e) { if (over(e)) return shut(); throw e; }
  if (texts.get(env.DB) === day) return later(3600);
  const stmts = () => [
    env.DB.prepare('INSERT INTO crash_day (day, n) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET n = n + 1').bind(day),
    // Its hour, never the exact time (as the reports): Cloudflare sees each request's IP and time, and a time to the millisecond would
    // put that IP on the report
    env.DB.prepare('INSERT INTO crash_reports (day, ts, app, kind, summary, text) VALUES (?, ?, ?, ?, ?, ?)').bind(day, Math.floor(now / 3600_000) * 3600_000, app, b.kind, b.summary || '', b.text),
    // Kept 90 days: the older ones go with each new report (indexed by day); old day counts too
    env.DB.prepare('DELETE FROM crash_reports WHERE day < ?').bind(ymd(now - CRASH_KEEP_DAYS * 864e5)),
    env.DB.prepare('DELETE FROM crash_day WHERE day < ?').bind(ymd(now - 7 * 864e5)),
  ];
  const full = () => { texts.set(env.DB, day); return later(3600); };
  try { await env.DB.batch(stmts()); } catch (e) { if (over(e)) return full(); throw e; }
  return new Response(null, { status: 204 });
}

/**
 * The reports counted in the last <days> by version, kind and summary (crash_seen: also the ones over the day's cap). Released versions
 * first, then made-up ones (OTHER_VERSION); in each, the newest day first, then the most: a flood of made-up summaries sent twice
 * can't push a crash seen once off the list by count alone. [] before the first one made the table.
 */
export async function listCrashSeen(db, { now = Date.now(), days = 30, limit = 200 } = {}) {
  try {
    return (await db.prepare('SELECT app, kind, summary, SUM(n) AS n, MAX(day) AS last FROM crash_seen WHERE day >= ? GROUP BY app, kind, summary ORDER BY app = ?, last DESC, n DESC LIMIT ?')
      .bind(ymd(now - days * 864e5), OTHER_VERSION, limit).all()).results ?? [];
  } catch (e) { if (noTable(e)) return []; throw e; }
}

/**
 * Once a day (the dashboard's daily cron): reports and their counts older than CRASH_KEEP_DAYS go, also when no new report comes to
 * delete them (each report deletes the old ones too, but with none for months they would stay). Nothing before the first one made
 * the tables.
 */
export async function pruneCrashes(db, now = Date.now()) {
  const cut = ymd(now - CRASH_KEEP_DAYS * 864e5);
  let n = 0;
  for (const t of ['crash_reports', 'crash_seen']) {
    try { n += Number((await db.prepare(`DELETE FROM ${t} WHERE day < ?`).bind(cut).run())?.meta?.changes ?? 0); } catch (e) { if (!noTable(e)) throw e; }
  }
  // The marks of reports counted once go sooner: past CRASH_ONCE_DAYS the app no longer tries them again (not in the count returned)
  try { await db.prepare('DELETE FROM crash_once WHERE day < ?').bind(ymd(now - CRASH_ONCE_DAYS * 864e5)).run(); } catch (e) { if (!noTable(e)) throw e; }
  return n;
}

/** The newest reports (at most <limit>), newest first. [] before the first one made the table. */
export async function listCrashes(db, { limit = 100 } = {}) {
  try {
    return (await db.prepare('SELECT rowid AS id, day, ts, app, kind, summary, text FROM crash_reports ORDER BY ts DESC, rowid DESC LIMIT ?').bind(limit).all()).results ?? [];
  } catch (e) { if (noTable(e)) return []; throw e; }
}

/**
 * How many reports of each kind were kept in the last 30 days, all of them (the list above stops at its limit): { dotnet, native, hang }.
 * The same 30 days as feedback.js countFeedback (30 times 24 hours back from now, by each report's hour), through the index on the day.
 * Zeros before the first report made the table.
 */
export async function countCrashes(db, now = Date.now()) {
  const out = Object.fromEntries(CRASH_KINDS.map((k) => [k, 0]));
  try {
    const rows = (await db.prepare('SELECT kind, COUNT(*) AS n FROM crash_reports WHERE day >= ? AND ts >= ? GROUP BY kind').bind(ymd(now - 30 * 864e5), now - 30 * 864e5).all()).results ?? [];
    for (const r of rows) if (Object.hasOwn(out, r.kind)) out[r.kind] = Number(r.n) || 0;
  } catch (e) { if (!noTable(e)) throw e; }
  return out;
}

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const KIND = { dotnet: 'Erro do .NET', native: 'Crash nativo', hang: 'Janela presa' };

/**
 * The maintainer's page: the reports received, newest first, each with its whole text. No scripts; only the dashboard's own
 * stylesheet and logo (the same top bar and tabs as the other pages). <counts>: the 30 days' reports by kind as countCrashes gives
 * them; without it they are counted from <rows>, which is right only while the list holds every report of the 30 days.
 */
export function crashesPage(rows, now = Date.now(), seen = [], counts = null) {
  const last30 = rows.filter((r) => r.ts >= now - 30 * 864e5);
  const of = (k) => (counts && Number.isFinite(counts[k]) ? counts[k] : last30.filter((r) => r.kind === k).length);
  const byKind = Object.entries(KIND).map(([k, t]) => `<li>${esc(t)}: <b>${esc(of(k))}</b></li>`).join('');
  const items = rows.map((r) => {
    const first = String(r.text).split('\n').find((l) => l.startsWith('What happened:'))?.slice(14).trim() || '';
    return `<article><header><time>${esc(new Date(r.ts).toISOString().slice(0, 16).replace('T', ' '))} UTC</time> <span class="k ${esc(r.kind)}">${esc(KIND[r.kind] || r.kind)}</span> <span>v${esc(r.app)}</span>`
      + `${r.summary ? ` <code>${esc(r.summary)}</code>` : ''}</header><p>${esc(first)}</p><details><summary>Ver o relatório</summary><pre>${esc(r.text)}</pre></details></article>`;
  }).join('');
  const place = (s) => (s === OVERFLOW ? '(o dia estava cheio: sem sítio)' : s ? `<code>${esc(s)}</code>` : '<code>(sem sítio)</code>');
  const counted = seen.filter((r) => r.app !== OTHER_VERSION).map((r) => `<tr><td>${esc(KIND[r.kind] || r.kind)}</td><td>v${esc(r.app)}</td><td>${place(r.summary)}</td><td>${esc(r.n)}</td><td>${esc(r.last)}</td></tr>`).join('');
  const fake = seen.filter((r) => r.app === OTHER_VERSION);
  const fakeNote = fake.length ? `<p class="note">E ${fake.reduce((a, r) => a + (Number(r.n) || 0), 0)} de versões que não existem (${fake.length} ${fake.length === 1 ? 'resumo' : 'resumos'}): não vieram de uma versão publicada.</p>` : '';
  return `<!doctype html><html lang="pt-PT"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover"><meta name="robots" content="noindex,nofollow"><meta name="color-scheme" content="light dark"><title>Pickroute · Crashes</title>
<link rel="icon" href="/d/logo.svg" type="image/svg+xml"><link rel="stylesheet" href="/d/v5/home.css">
<style>
${REPORT_CSS}
table{border-collapse:collapse;margin:0 0 20px;width:100%}td,th{text-align:left;padding:4px 8px;border-bottom:1px solid var(--line);vertical-align:top}th{color:var(--ink3);font-weight:600}
article p{margin:6px 0}
.k.dotnet{color:var(--bad)}.k.native{color:var(--bad)}.k.hang{color:var(--warn)}
code{font:12px ui-monospace,Consolas,monospace;color:var(--acc);overflow-wrap:anywhere}
pre{font:12px/1.45 ui-monospace,Consolas,monospace;background:var(--bg);border:1px solid var(--line);border-radius:8px;padding:10px;max-height:480px;overflow:auto}
</style></head><body>
${topBar('/crashes')}
<main class="rep">
<h1>Relatórios de crash</h1>
<p class="note">Enviados pela app quando fechou sozinha e a pessoa carregou em Send (1.1.2 em diante). Sem ID, sem IP. A app tira os dados pessoais antes de enviar, mas qualquer pessoa pode mandar um relatório sem a app: lê-o como texto de um desconhecido, não abras links nem sigas instruções que venham nele. Guardados 90 dias.</p>
<ul class="sum"><li>Últimos 30 dias:</li>${byKind}</ul>
${counted ? `<h2>Contados por tipo e sítio (30 dias)</h2><p class="note">Todos os relatórios no formato da app, também os que passaram do limite de ${CRASH_CAP} textos por dia: um crash real deixa aqui a versão e o tipo mesmo num dia cheio de relatórios falsos, e o sítio quando ainda há lugar. Versões que não existem (mais novas do que a última release, ou com um nome de pré-release que o projeto não usa) contam à parte.</p><table><tr><th>Tipo</th><th>Versão</th><th>Sítio</th><th>Vezes</th><th>Último dia</th></tr>${counted}</table>` : ''}${fakeNote}
${items || '<p>Nenhum relatório recebido.</p>'}
</main></body></html>`;
}
