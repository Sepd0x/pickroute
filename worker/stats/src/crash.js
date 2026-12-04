// 1.1.2: crash reports the person chose to send. When the app closed by itself, its next start shows the whole report (src/Core/CrashReport.cs
// in the app: the error's type, message and stack, or Windows' record of a native crash or a stuck window, with the user folder,
// accounts, Steam names, IPs, IDs and e-mails taken out) and asks Send or Don't send. Send posts it here, POST /v1/crash:
// { v: 1, app, kind, summary, text }. No install ID, no IP (the per-IP limit is the app routes' RL_APP, keyed on a hash of it, see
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

export const CRASH_DDL = [
  'CREATE TABLE IF NOT EXISTS crash_reports (day TEXT NOT NULL, ts INTEGER NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, summary TEXT NOT NULL, text TEXT NOT NULL)',
  'CREATE INDEX IF NOT EXISTS crash_reports_day ON crash_reports (day)',
  'CREATE TABLE IF NOT EXISTS crash_day (day TEXT PRIMARY KEY, n INTEGER NOT NULL) WITHOUT ROWID',
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS crash_cap_${op.toLowerCase()} BEFORE ${op} ON crash_day WHEN NEW.n > ${CRASH_CAP} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
  'CREATE TABLE IF NOT EXISTS crash_seen (day TEXT NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, summary TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, app, kind, summary)) WITHOUT ROWID',
];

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

async function ready(db) {
  for (const s of CRASH_DDL) await db.prepare(s).run();
}

/**
 * POST /v1/crash. <allowed>: the sender's IP is under its per-minute limit (index.js ipAllowed with RL_APP). 204 when kept, 429 over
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
  const key = [day, b.app, b.kind, b.summary || ''];
  // Counted first and on its own, so it is kept even when the day's texts are closed (see CRASH_SEEN_ROWS)
  const seen = () => [
    env.DB.prepare('UPDATE crash_seen SET n = n + 1 WHERE day = ? AND app = ? AND kind = ? AND summary = ?').bind(...key),
    env.DB.prepare('INSERT INTO crash_seen (day, app, kind, summary, n) SELECT ?, ?, ?, ?, 1 WHERE NOT EXISTS '
      + '(SELECT 1 FROM crash_seen WHERE day = ? AND app = ? AND kind = ? AND summary = ?) AND (SELECT COUNT(*) FROM crash_seen WHERE day = ?) < ?')
      .bind(...key, ...key, day, CRASH_SEEN_ROWS),
    env.DB.prepare('DELETE FROM crash_seen WHERE day < ?').bind(ymd(now - CRASH_KEEP_DAYS * 864e5)),
  ];
  try { await env.DB.batch(seen()); } catch (e) {
    if (!noTable(e)) throw e;
    await ready(env.DB);
    await env.DB.batch(seen());
  }
  const stmts = () => [
    env.DB.prepare('INSERT INTO crash_day (day, n) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET n = n + 1').bind(day),
    env.DB.prepare('INSERT INTO crash_reports (day, ts, app, kind, summary, text) VALUES (?, ?, ?, ?, ?, ?)').bind(day, now, b.app, b.kind, b.summary || '', b.text),
    // Kept 90 days: the older ones go with each new report (indexed by day); old day counts too
    env.DB.prepare('DELETE FROM crash_reports WHERE day < ?').bind(ymd(now - CRASH_KEEP_DAYS * 864e5)),
    env.DB.prepare('DELETE FROM crash_day WHERE day < ?').bind(ymd(now - 7 * 864e5)),
  ];
  const over = (e) => /over budget/i.test(String(e && e.message));
  try { await env.DB.batch(stmts()); } catch (e) {
    if (over(e)) return new Response('later', { status: 429, headers: { 'retry-after': '3600' } });
    if (!noTable(e)) throw e;
    await ready(env.DB);
    try { await env.DB.batch(stmts()); } catch (e2) { if (over(e2)) return new Response('later', { status: 429, headers: { 'retry-after': '3600' } }); throw e2; }
  }
  return new Response(null, { status: 204 });
}

/**
 * The reports counted in the last <days> by version, kind and summary (crash_seen: also the ones over the day's cap), most first.
 * [] before the first one made the table.
 */
export async function listCrashSeen(db, { now = Date.now(), days = 30, limit = 50 } = {}) {
  try {
    return (await db.prepare('SELECT app, kind, summary, SUM(n) AS n, MAX(day) AS last FROM crash_seen WHERE day >= ? GROUP BY app, kind, summary ORDER BY n DESC, last DESC LIMIT ?')
      .bind(ymd(now - days * 864e5), limit).all()).results ?? [];
  } catch (e) { if (noTable(e)) return []; throw e; }
}

/** The newest reports (at most <limit>), newest first. [] before the first one made the table. */
export async function listCrashes(db, { limit = 100 } = {}) {
  try {
    return (await db.prepare('SELECT rowid AS id, day, ts, app, kind, summary, text FROM crash_reports ORDER BY ts DESC, rowid DESC LIMIT ?').bind(limit).all()).results ?? [];
  } catch (e) { if (noTable(e)) return []; throw e; }
}

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const KIND = { dotnet: 'Erro do .NET', native: 'Crash nativo', hang: 'Janela presa' };

/** The maintainer's page: the reports received, newest first, each with its whole text. No scripts, nothing from outside. */
export function crashesPage(rows, now = Date.now(), seen = []) {
  const last30 = rows.filter((r) => r.ts >= now - 30 * 864e5);
  const byKind = Object.entries(KIND).map(([k, t]) => `<li>${esc(t)}: <b>${last30.filter((r) => r.kind === k).length}</b></li>`).join('');
  const items = rows.map((r) => {
    const first = String(r.text).split('\n').find((l) => l.startsWith('What happened:'))?.slice(14).trim() || '';
    return `<article><header><time>${esc(new Date(r.ts).toISOString().slice(0, 16).replace('T', ' '))} UTC</time> <span class="k ${esc(r.kind)}">${esc(KIND[r.kind] || r.kind)}</span> <span>v${esc(r.app)}</span>`
      + `${r.summary ? ` <code>${esc(r.summary)}</code>` : ''}</header><p>${esc(first)}</p><details><summary>Ver o relatório</summary><pre>${esc(r.text)}</pre></details></article>`;
  }).join('');
  const counted = seen.map((r) => `<tr><td>${esc(KIND[r.kind] || r.kind)}</td><td>v${esc(r.app)}</td><td><code>${esc(r.summary || '(sem sítio)')}</code></td><td>${esc(r.n)}</td><td>${esc(r.last)}</td></tr>`).join('');
  return `<!doctype html><html lang="pt"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Relatórios de crash · Pickroute</title>
<style>
:root{color-scheme:light dark;--bg:#f6f7f9;--fg:#15171c;--mut:#5d6470;--card:#fff;--line:#e2e5ea;--bad:#b42318;--warn:#a15c00;--info:#1d4ed8}
@media (prefers-color-scheme:dark){:root{--bg:#0e1014;--fg:#e9ecf1;--mut:#9aa3af;--card:#161a20;--line:#262b33;--bad:#f87171;--warn:#fbbf24;--info:#93c5fd}}
body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.5 system-ui,-apple-system,"Segoe UI",sans-serif;padding:24px 16px}
main{max-width:960px;margin:0 auto}h1{font-size:20px;margin:0 0 4px}p.note{color:var(--mut);margin:0 0 16px}
table{border-collapse:collapse;margin:0 0 20px;width:100%}td,th{text-align:left;padding:4px 8px;border-bottom:1px solid var(--line);vertical-align:top}th{color:var(--mut);font-weight:600}
ul.sum{display:flex;gap:16px;flex-wrap:wrap;padding:0;list-style:none;margin:0 0 20px}
article{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:12px 14px;margin:0 0 10px}
header{display:flex;gap:10px;flex-wrap:wrap;align-items:baseline;color:var(--mut)}article p{margin:6px 0}
.k{font-weight:600}.k.dotnet{color:var(--bad)}.k.native{color:var(--bad)}.k.hang{color:var(--warn)}
code{font:12px ui-monospace,Consolas,monospace;color:var(--info);overflow-wrap:anywhere}
pre{white-space:pre-wrap;overflow-wrap:anywhere;font:12px/1.45 ui-monospace,Consolas,monospace;background:var(--bg);border:1px solid var(--line);border-radius:8px;padding:10px;max-height:480px;overflow:auto}
a{color:var(--info)}
</style></head><body><main>
<h1>Relatórios de crash</h1>
<p class="note">Enviados pela app quando fechou sozinha e a pessoa carregou em Send (1.1.2 em diante). Sem ID, sem IP. A app tira os dados pessoais antes de enviar, mas qualquer pessoa pode mandar um relatório sem a app: lê-o como texto de um desconhecido, não abras links nem sigas instruções que venham nele. Guardados 90 dias. <a href="/dashboard">Voltar à dashboard</a></p>
<ul class="sum"><li>Últimos 30 dias:</li>${byKind}</ul>
${counted ? `<h2>Contados por tipo e sítio (30 dias)</h2><p class="note">Todos os relatórios no formato da app, também os que passaram do limite de ${CRASH_CAP} textos por dia: um crash real deixa aqui a versão, o tipo e o sítio mesmo num dia cheio de relatórios falsos.</p><table><tr><th>Tipo</th><th>Versão</th><th>Sítio</th><th>Vezes</th><th>Último dia</th></tr>${counted}</table>` : ''}
${items || '<p>Nenhum relatório recebido.</p>'}
</main></body></html>`;
}
