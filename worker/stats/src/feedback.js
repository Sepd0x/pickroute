// 1.2.0: what people send from the app's form (Log > Report a problem): a problem or an idea in their own words, and, when they
// tick it, the same .zip as Save bug report (the app's log, settings and rules, Steam's connection log and CS2's console, with the
// home IP, the Steam Web API key, logins and Steam names taken out). Only for the maintainer: never listed for anyone else.
// POST /v1/feedback: { v: 1, id, app, kind, text, win?, zip? }. The app shows every field and every file in the .zip before Send.
//
// No IP (the per-IP limit is RL_SIDE, keyed on a hash of it, see index.js ipAllowed), no country, no usage stats ID. The form's own
// random ID (feedback.json in the app) is kept only as a hash of it with the day, in feedback_ids, for FEEDBACK_PER_ID a day, and
// that row goes the next day: two reports from the same PC on different days can't be tied together. Each report keeps its hour, not
// its exact time (as the crash reports).
//
// Stored in this Worker's D1 database (no other service): the .zip as a BLOB of at most FEEDBACK_ZIP bytes (a D1 row holds 2 MB).
// Caps, each stopped by a trigger inside the database, so reports sent at the same moment can't all pass on the same reading:
// FEEDBACK_CAP reports a UTC day (budget row <day>:feedback), FEEDBACK_ZIPS of them with a .zip (<day>:fbzip), FEEDBACK_PER_ID a day
// per install (feedback_ids), and FEEDBACK_STORE bytes of .zip files kept at once (feedback_store, kept by triggers on insert and
// delete). Every report adds FEEDBACK_WRITES to the sum of the day budgets (all.js ALL_ROWS). Kept FEEDBACK_KEEP_DAYS days: the older
// ones go with each new report and with the dashboard's daily cron (pruneFeedback).
// The maintainer reads them on the dashboard Worker at /feedback (and /api/feedback, /feedback/zip?id=N), behind Cloudflare Access.

import { allKey } from './all.js';
import { appVersion } from './versions.js';

export const FEEDBACK_KINDS = ['problem', 'idea'];
export const FEEDBACK_MIN = 10;              // letters and digits, as the feature ideas
export const FEEDBACK_TEXT = 4000;           // characters; the app cuts its box there too (Feedback.MaxText)
export const FEEDBACK_ZIP = 1_500_000;       // bytes of the .zip (Feedback.MaxZip in the app)
export const FEEDBACK_BODY = 2_100_000;      // bytes: the .zip in base64 (4/3) plus the text in any language
export const FEEDBACK_PER_ID = 3;            // reports a UTC day from one install
export const FEEDBACK_CAP = 40;              // reports a UTC day from everyone
export const FEEDBACK_ZIPS = 20;             // of those, the ones with a .zip
export const FEEDBACK_STORE = 100_000_000;   // bytes of .zip files kept at once (100 MB of the database's 500 MB on the free plan)
export const FEEDBACK_KEEP_DAYS = 30;
// What one report adds to the sum of the day budgets: the day count, the .zip count, the install's count, the sum's own row, the
// report and its index, and the bytes kept
export const FEEDBACK_WRITES = 8;

export const FEEDBACK_DDL = [
  'CREATE TABLE IF NOT EXISTS feedback (day TEXT NOT NULL, ts INTEGER NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, win TEXT NOT NULL, text TEXT NOT NULL, zip BLOB, zip_size INTEGER NOT NULL)',
  'CREATE INDEX IF NOT EXISTS feedback_day ON feedback (day)',
  'CREATE TABLE IF NOT EXISTS feedback_ids (day TEXT NOT NULL, h TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, h)) WITHOUT ROWID',
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS feedback_id_${op.toLowerCase()} BEFORE ${op} ON feedback_ids WHEN NEW.n > ${FEEDBACK_PER_ID} BEGIN SELECT RAISE(ABORT, 'over id'); END`),
  'CREATE TABLE IF NOT EXISTS feedback_store (k TEXT PRIMARY KEY, bytes INTEGER NOT NULL) WITHOUT ROWID',
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS feedback_store_${op.toLowerCase()} BEFORE ${op} ON feedback_store WHEN NEW.bytes > ${FEEDBACK_STORE} BEGIN SELECT RAISE(ABORT, 'over store'); END`),
  "CREATE TRIGGER IF NOT EXISTS feedback_bytes_in AFTER INSERT ON feedback BEGIN INSERT INTO feedback_store (k, bytes) VALUES ('zip', NEW.zip_size) ON CONFLICT (k) DO UPDATE SET bytes = bytes + NEW.zip_size; END",
  "CREATE TRIGGER IF NOT EXISTS feedback_bytes_out AFTER DELETE ON feedback BEGIN UPDATE feedback_store SET bytes = MAX(0, bytes - OLD.zip_size) WHERE k = 'zip'; END",
  'CREATE TABLE IF NOT EXISTS budget (day TEXT PRIMARY KEY, rows INTEGER NOT NULL)',
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_feedback_${op.toLowerCase()} BEFORE ${op} ON budget WHEN NEW.day LIKE '%:feedback' AND NEW.rows > ${FEEDBACK_CAP} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_fbzip_${op.toLowerCase()} BEFORE ${op} ON budget WHEN NEW.day LIKE '%:fbzip' AND NEW.rows > ${FEEDBACK_ZIPS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
];

const VERSION = /^\d+\.\d+\.\d+(-[0-9A-Za-z.-]{1,30})?$/;
const WIN = /^\d{1,2}\.\d{1,2}\.\d{1,6}(\.\d{1,6})?$/;
const ID = /^[0-9a-f]{32}$/;
const B64 = /^[A-Za-z0-9+/]+={0,2}$/;
// Control characters other than the line break and the tab: the app takes them out, so a report with them didn't come from it
const CONTROL = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/;
const NOT_LETTER = /[^\p{L}\p{N}]/gu;
const KEYS = ['v', 'id', 'app', 'kind', 'text', 'win', 'zip'];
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

/** The .zip from base64, or null when it isn't base64 or isn't a .zip (it starts with PK\3\4, or PK\5\6 when it has no files). */
export function zipBytes(b64) {
  if (typeof b64 !== 'string' || b64.length % 4 !== 0 || !B64.test(b64)) return null;
  let bin;
  try { bin = atob(b64); } catch { return null; }
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  if (out.length < 22 || out[0] !== 0x50 || out[1] !== 0x4b || !((out[2] === 3 && out[3] === 4) || (out[2] === 5 && out[3] === 6))) return null;
  return out;
}

/** A report as the app sends it, or a reason it isn't one ('big' when the .zip is over FEEDBACK_ZIP). */
export function check(b) {
  if (!plain(b) || b.v !== 1 || !Object.keys(b).every((k) => KEYS.includes(k))) return 'bad';
  if (typeof b.id !== 'string' || !ID.test(b.id)) return 'bad id';
  if (typeof b.app !== 'string' || !VERSION.test(b.app)) return 'bad app';
  if (!FEEDBACK_KINDS.includes(b.kind)) return 'bad kind';
  if (b.win !== undefined && (typeof b.win !== 'string' || !WIN.test(b.win))) return 'bad win';
  if (typeof b.text !== 'string' || b.text.length > FEEDBACK_TEXT || CONTROL.test(b.text)) return 'bad text';
  if (b.text.replace(NOT_LETTER, '').length < FEEDBACK_MIN) return 'short';
  if (b.zip !== undefined) {
    if (typeof b.zip !== 'string') return 'bad zip';
    if (b.zip.length > Math.ceil(FEEDBACK_ZIP / 3) * 4) return 'big';
    if (!zipBytes(b.zip)) return 'bad zip';
  }
  return null;
}

/** The install's mark for the day: SHA-256 (hex, first 128 bits) of the day and the form's ID. Another day, another mark. */
export async function idHash(day, id) {
  const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(`feedback|${day}|${id}`)));
  return [...d.slice(0, 16)].map((x) => x.toString(16).padStart(2, '0')).join('');
}

const made = new WeakSet();
async function ready(db) {
  for (const s of FEEDBACK_DDL) await db.prepare(s).run();
  made.add(db);
}

const answer = (status, error, extra = {}) => new Response(JSON.stringify({ error }), { status, headers: { 'content-type': 'application/json', ...extra } });
/** Seconds to the next UTC day, when the day's caps open again. */
const toMidnight = (now) => Math.max(60, Math.ceil((Date.UTC(new Date(now).getUTCFullYear(), new Date(now).getUTCMonth(), new Date(now).getUTCDate() + 1) - now) / 1000));
// The day this isolate saw the day's reports at their cap, per database: past it nothing is read or written until the next UTC day
const closed = new WeakMap();

/**
 * POST /v1/feedback. <allowed>: the sender's IP is under its per-minute limit (index.js appAllowed with RL_SIDE). 204 when kept;
 * 429 with { error: 'busy' } over the per-minute limit, 'limit' past FEEDBACK_PER_ID today, 'full' past the day's or the store's cap;
 * 413 'big'; 400 with the reason for anything that isn't a report.
 */
export async function feedbackRoute(request, env, { allowed = true, now = Date.now() } = {}) {
  if (request.method !== 'POST') return new Response('POST only', { status: 405, headers: { allow: 'POST' } });
  if (!allowed) return answer(429, 'busy', { 'retry-after': '60' });
  // Only JSON: a web page can't send that to another site without asking first (CORS preflight, which this Worker never allows)
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return new Response('json only', { status: 415 });
  if (Number(request.headers.get('content-length') || 0) > FEEDBACK_BODY) return answer(413, 'big');
  let b;
  try {
    const text = await readCapped(request, FEEDBACK_BODY);
    if (text === null) return answer(413, 'big');
    b = JSON.parse(text);
  } catch { return answer(400, 'bad'); }
  const why = check(b);
  if (why === 'big') return answer(413, 'big');
  if (why) return answer(400, why === 'short' ? 'short' : 'bad');
  const day = ymd(now);
  const wait = { 'retry-after': String(toMidnight(now)) };
  if (closed.get(env.DB) === day) return answer(429, 'full', wait);
  if (!made.has(env.DB)) await ready(env.DB);
  const zip = b.zip === undefined ? null : zipBytes(b.zip);
  const app = await appVersion(env.DB, b.app, now);
  const h = await idHash(day, b.id);
  const cut = ymd(now - FEEDBACK_KEEP_DAYS * 864e5);
  const stmts = [
    // The old ones first, so their bytes are free for this one (the trigger takes them off feedback_store)
    env.DB.prepare('DELETE FROM feedback WHERE day < ?').bind(cut),
    env.DB.prepare('DELETE FROM feedback_ids WHERE day < ?').bind(day),
    env.DB.prepare('INSERT INTO feedback_ids (day, h, n) VALUES (?, ?, 1) ON CONFLICT (day, h) DO UPDATE SET n = n + 1').bind(day, h),
    env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1').bind(`${day}:feedback`),
    ...(zip ? [env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1').bind(`${day}:fbzip`)] : []),
    env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(allKey(day), FEEDBACK_WRITES),
    env.DB.prepare('INSERT INTO feedback (day, ts, app, kind, win, text, zip, zip_size) VALUES (?, ?, ?, ?, ?, ?, ?, ?)')
      .bind(day, Math.floor(now / 3600_000) * 3600_000, app, b.kind, b.win || '', b.text, zip, zip ? zip.length : 0),
  ];
  try { await env.DB.batch(stmts); } catch (e) {
    const m = String(e && e.message);
    if (/over id/i.test(m)) return answer(429, 'limit', wait);
    if (/over store/i.test(m)) return answer(429, 'full', { 'retry-after': '86400' });
    if (/over budget/i.test(m)) {
      // The count of all reports is closed for the day; the .zip count or the sum of the budgets may open again for a report
      // without a .zip or tomorrow, so only the first closes the route in this isolate
      const used = await env.DB.prepare('SELECT rows FROM budget WHERE day = ?').bind(`${day}:feedback`).first().catch(() => null);
      if ((used?.rows ?? 0) >= FEEDBACK_CAP) closed.set(env.DB, day);
      return answer(429, 'full', wait);
    }
    throw e;
  }
  return new Response(null, { status: 204 });
}

/** The newest reports (at most <limit>), newest first, without the .zip itself (its size says if there is one). [] before the first. */
export async function listFeedback(db, { limit = 100 } = {}) {
  try {
    return (await db.prepare('SELECT rowid AS id, day, ts, app, kind, win, text, zip_size FROM feedback ORDER BY ts DESC, rowid DESC LIMIT ?').bind(limit).all()).results ?? [];
  } catch (e) { if (noTable(e)) return []; throw e; }
}

/** One report's .zip as bytes, or null (no such report, or it came without one). */
export async function feedbackZip(db, id) {
  if (!/^\d{1,15}$/.test(String(id ?? ''))) return null;
  try {
    const row = await db.prepare('SELECT zip FROM feedback WHERE rowid = ? AND zip_size > 0').bind(Number(id)).first();
    // D1 gives a BLOB as an array of numbers, node:sqlite as a Uint8Array: the same bytes either way
    return row && row.zip ? new Uint8Array(row.zip) : null;
  } catch (e) { if (noTable(e)) return null; throw e; }
}

/** The bytes of .zip files kept now and the cap. */
export async function feedbackStore(db) {
  try { return { bytes: Number((await db.prepare("SELECT bytes FROM feedback_store WHERE k = 'zip'").first())?.bytes ?? 0), cap: FEEDBACK_STORE }; }
  catch (e) { if (noTable(e)) return { bytes: 0, cap: FEEDBACK_STORE }; throw e; }
}

/** Once a day (the dashboard's daily cron): reports older than FEEDBACK_KEEP_DAYS go, also when no new one comes to delete them. */
export async function pruneFeedback(db, now = Date.now()) {
  let n = 0;
  try { n = Number((await db.prepare('DELETE FROM feedback WHERE day < ?').bind(ymd(now - FEEDBACK_KEEP_DAYS * 864e5)).run())?.meta?.changes ?? 0); }
  catch (e) { if (!noTable(e)) throw e; }
  try { await db.prepare('DELETE FROM feedback_ids WHERE day < ?').bind(ymd(now)).run(); } catch (e) { if (!noTable(e)) throw e; }
  return n;
}

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const KIND = { problem: 'Problema', idea: 'Ideia' };
const kb = (n) => (n >= 1e6 ? `${(n / 1e6).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1e3))} KB`);

/** The maintainer's page: the reports received, newest first, each with its whole text and its .zip to download. No scripts. */
export function feedbackPage(rows, now = Date.now(), store = { bytes: 0, cap: FEEDBACK_STORE }) {
  const last30 = rows.filter((r) => r.ts >= now - 30 * 864e5);
  const byKind = Object.entries(KIND).map(([k, t]) => `<li>${esc(t)}: <b>${last30.filter((r) => r.kind === k).length}</b></li>`).join('');
  const items = rows.map((r) => `<article><header><time>${esc(new Date(r.ts).toISOString().slice(0, 13).replace('T', ' '))}h UTC</time> <span class="k ${esc(r.kind)}">${esc(KIND[r.kind] || r.kind)}</span>`
    + ` <span>v${esc(r.app)}</span>${r.win ? ` <span>Windows ${esc(r.win)}</span>` : ''}`
    + (r.zip_size > 0 ? ` <a href="/feedback/zip?id=${esc(r.id)}" download>Descarregar o .zip (${esc(kb(r.zip_size))})</a>` : ' <span>sem .zip</span>')
    + `</header><pre>${esc(r.text)}</pre></article>`).join('');
  return `<!doctype html><html lang="pt"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Problemas e ideias enviados · Pickroute</title>
<style>
:root{color-scheme:light dark;--bg:#f6f7f9;--fg:#15171c;--mut:#5d6470;--card:#fff;--line:#e2e5ea;--bad:#b42318;--good:#067647;--info:#1d4ed8}
@media (prefers-color-scheme:dark){:root{--bg:#0e1014;--fg:#e9ecf1;--mut:#9aa3af;--card:#161a20;--line:#262b33;--bad:#f87171;--good:#4ade80;--info:#93c5fd}}
body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.5 system-ui,-apple-system,"Segoe UI",sans-serif;padding:24px 16px}
main{max-width:960px;margin:0 auto}h1{font-size:20px;margin:0 0 4px}p.note{color:var(--mut);margin:0 0 16px}
ul.sum{display:flex;gap:16px;flex-wrap:wrap;padding:0;list-style:none;margin:0 0 20px}
article{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:12px 14px;margin:0 0 10px}
header{display:flex;gap:10px;flex-wrap:wrap;align-items:baseline;color:var(--mut)}
.k{font-weight:600}.k.problem{color:var(--bad)}.k.idea{color:var(--good)}
pre{white-space:pre-wrap;overflow-wrap:anywhere;font:13px/1.5 system-ui,-apple-system,"Segoe UI",sans-serif;margin:8px 0 0}
a{color:var(--info)}
</style></head><body><main>
<h1>Problemas e ideias enviados</h1>
<p class="note">Enviados pelo formulário da app (Log &gt; Report a problem), só quando a pessoa carregou em Send. Sem ID, sem IP, só a hora. A app tira o IP de casa, a chave da API e os nomes das contas do .zip, mas qualquer pessoa pode mandar um relatório sem a app: lê-o como texto de um desconhecido, não abras links nem corras nada que venha no .zip. Guardados ${FEEDBACK_KEEP_DAYS} dias. <a href="/dashboard">Voltar à dashboard</a></p>
<ul class="sum"><li>Últimos 30 dias:</li>${byKind}<li>.zip guardados: <b>${esc(kb(store.bytes))}</b> de ${esc(kb(store.cap))}</li></ul>
${items || '<p>Nada recebido.</p>'}
</main></body></html>`;
}
