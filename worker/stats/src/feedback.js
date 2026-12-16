// 1.2.0: what people send from the app's form (Log > Report a problem): a problem or an idea in their own words, and, when they
// tick it, the same .zip as Save bug report (the app's log, settings and rules, Steam's connection log and CS2's console, with the
// home IP, the Steam Web API key, logins and Steam names taken out). Only for the maintainer: never listed for anyone else.
// POST /v1/feedback: { v: 1, id, app, kind, text, win?, zip? }. The app shows every field and every file in the .zip before Send.
//
// No IP (the per-minute limit is RL_SIDE, keyed on a hash of it, see index.js ipAllowed), no country, no usage stats ID. The form's own
// random ID (feedback.json in the app) is kept only as a hash of it with the day, in feedback_ids, for FEEDBACK_PER_ID a day, and
// that row goes the next day: two reports from the same PC on different days can't be tied together. The ID is the sender's to
// choose, so the same count is kept per sender address too: FEEDBACK_IP_BITS bits of a hash of the address (an IPv6 one cut to its
// /48, index.js senderKey: a home line's 256 networks are one sender) with the day, a mark tens of thousands of addresses share, in the same table and gone the next day as well. It is in no
// report's row. Each report keeps its hour, not its exact time (as the crash reports).
//
// Stored in this Worker's D1 database (no other service): the .zip as a BLOB of at most FEEDBACK_ZIP bytes (a D1 row holds 2 MB).
// Caps, each stopped by a trigger inside the database, so reports sent at the same moment can't all pass on the same reading:
// FEEDBACK_TEXTS reports without a .zip a UTC day (budget row <day>:fbtext, checked inside the report's own row, see feedbackRoute),
// FEEDBACK_ZIPS with a .zip (<day>:fbzip), FEEDBACK_DAY_KB of
// .zip files a day (<day>:fbkb, in KB: a budget row never goes past 40,000), FEEDBACK_PER_ID a day per install and per sender address
// (feedback_ids), and FEEDBACK_STORE bytes of .zip files kept at once (feedback_store, kept by triggers on insert and delete). A day's
// .zip files times the days kept is under FEEDBACK_STORE, so filling every day to its cap never leaves a later .zip without room. Every report adds FEEDBACK_WRITES to the sum of the day budgets (all.js ALL_ROWS). Kept FEEDBACK_KEEP_DAYS days: the older
// ones go with each new report and with the dashboard's daily cron (pruneFeedback).
// The maintainer reads them on the dashboard Worker at /feedback (and /api/feedback, /feedback/zip?id=N), behind Cloudflare Access.

import { allKey } from './all.js';
import { appVersion } from './versions.js';
import { topBar, REPORT_CSS } from './tabs.js';
import { THREAD_DDL, THREAD_KEEP_DAYS, THREAD_DEV_TEXT, THREAD_ANSWERS, threadKey, validToken, cleanContact, openThreadStmt, pruneThreads, listThreads, threadsOf, liveContact, dropContactsStmt } from './replies.js';

export const FEEDBACK_KINDS = ['problem', 'idea'];
export const FEEDBACK_MIN = 10;              // letters and digits, as the feature ideas
export const FEEDBACK_TEXT = 4000;           // characters; the app cuts its box there too (Feedback.MaxText)
// Bytes of the .zip (Feedback.MaxZip in the app). Reading, parsing and decoding a request with the largest one takes about 2 ms of
// CPU on a desktop, inside the free plan's 10 ms with room for a slower machine (test/feedback.test.mjs measures it)
export const FEEDBACK_ZIP = 1_000_000;
export const FEEDBACK_BODY = 1_400_000;      // bytes: the .zip in base64 (4/3) plus the text in any language
export const FEEDBACK_PER_ID = 3;            // reports a UTC day from one install, and from one sender address
export const FEEDBACK_IP_BITS = 16;          // of the hash of the sender's address with the day: 65,536 marks for every address there is
// Reports without a .zip a UTC day from everyone. Their own cap since 1.2.1 (before, 40 for all reports): 14 IPv4 addresses with 3
// each closed the form for everyone; now it takes 40. Each is at most FEEDBACK_TEXT characters, kept FEEDBACK_KEEP_DAYS days.
export const FEEDBACK_TEXTS = 120;
export const FEEDBACK_ZIPS = 20;             // reports with a .zip a UTC day from everyone
export const FEEDBACK_DAY_KB = 3000;         // KB (1024 bytes) of .zip files a UTC day from everyone
export const FEEDBACK_STORE = 100_000_000;   // bytes of .zip files kept at once (100 MB of the database's 500 MB on the free plan)
export const FEEDBACK_KEEP_DAYS = 30;
// What one report adds to the sum of the day budgets: the day count, the .zip count and the .zip KB, the install's count and the
// sender address's, the sum's own row, the report and its index, and the bytes kept
export const FEEDBACK_WRITES = 10;
// 1.2.4: and with a token (replies.js), the talk's row and its two indexes
export const FEEDBACK_THREAD_WRITES = 3;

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
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_fbzip_${op.toLowerCase()} BEFORE ${op} ON budget WHEN NEW.day LIKE '%:fbzip' AND NEW.rows > ${FEEDBACK_ZIPS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_fbkb_${op.toLowerCase()} BEFORE ${op} ON budget WHEN NEW.day LIKE '%:fbkb' AND NEW.rows > ${FEEDBACK_DAY_KB} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
];

const VERSION = /^\d+\.\d+\.\d+(-[0-9A-Za-z.-]{1,30})?$/;
const WIN = /^\d{1,2}\.\d{1,2}\.\d{1,6}(\.\d{1,6})?$/;
const ID = /^[0-9a-f]{32}$/;
// Control characters other than the line break and the tab: the app takes them out, so a report with them didn't come from it
const CONTROL = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/;
const NOT_LETTER = /[^\p{L}\p{N}]/gu;
const KEYS = ['v', 'id', 'app', 'kind', 'text', 'win', 'zip', 't', 'contact'];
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

/**
 * The .zip from base64, or null when it isn't base64 or isn't a .zip (it starts with PK\3\4, or PK\5\6 when it has no files).
 * One pass by the runtime's own decoder (Uint8Array.fromBase64 where there is one, atob otherwise), which refuses any other
 * character; no regular expression over the text (on 2 MB it took several times the decoding). Spaces, which both decoders skip,
 * and missing padding leave fewer bytes than the length says, and are refused by that.
 */
export function zipBytes(b64) {
  if (typeof b64 !== 'string' || b64.length < 4 || b64.length % 4 !== 0) return null;
  const pad = b64.charCodeAt(b64.length - 1) !== 61 ? 0 : b64.charCodeAt(b64.length - 2) !== 61 ? 1 : 2;
  let out;
  try {
    if (typeof Uint8Array.fromBase64 === 'function') out = Uint8Array.fromBase64(b64, { lastChunkHandling: 'strict' });
    else {
      const bin = atob(b64);
      out = new Uint8Array(bin.length);
      for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
    }
  } catch { return null; }
  if (out.length !== b64.length / 4 * 3 - pad) return null;
  if (out.length < 22 || out[0] !== 0x50 || out[1] !== 0x4b || !((out[2] === 3 && out[3] === 4) || (out[2] === 5 && out[3] === 6))) return null;
  return out;
}

// The files of a .zip of Save bug report (src/Core/Report.cs Build): now.txt and settings.json at the top, the app's files under app/,
// Steam's connection logs under steam/, CS2's console as cs2/console.log; a file that couldn't be read comes as <name>.error.txt.
// One folder deep at most, only these endings. The maintainer downloads the .zip from the dashboard: a name that could run
// (.lnk, .hta, .bat), climb out of the folder it is unpacked in (../, \, C:, /) or hide among the real ones is never kept.
export const ZIP_MAX_FILES = 64;
const ZIP_NAME = /^(?:now\.txt|settings\.json|cs2\/console\.log(?:\.error\.txt)?|(?:app|steam)\/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99})$/;
const ZIP_END = /\.(?:txt|log|json|old|vdf)$/;

/**
 * Whether a .zip's bytes have only the files Save bug report puts in one (ZIP_NAME, ZIP_END, at most ZIP_MAX_FILES), read from its
 * central directory: the end record's numbers have to fit the file (no comment, one disk, the directory right before it) and each
 * file's own header has to carry the same name as the directory. An empty .zip (only the end record) is one.
 */
export function zipShape(z) {
  const n = z.length;
  if (n < 22) return false;
  const u16 = (o) => z[o] | (z[o + 1] << 8);
  const u32 = (o) => (z[o] | (z[o + 1] << 8) | (z[o + 2] << 16) | (z[o + 3] << 24)) >>> 0;
  const eocd = n - 22;
  // the end record is the last 22 bytes: the app writes no comment
  if (u32(eocd) !== 0x06054b50 || u16(eocd + 20) !== 0) return false;
  const count = u16(eocd + 10), size = u32(eocd + 12), start = u32(eocd + 16);
  if (u16(eocd + 4) !== 0 || u16(eocd + 6) !== 0 || u16(eocd + 8) !== count || count > ZIP_MAX_FILES || start + size !== eocd) return false;
  let at = start;
  for (let i = 0; i < count; i++) {
    if (at + 46 > eocd || u32(at) !== 0x02014b50) return false;
    const len = u16(at + 28), extra = u16(at + 30), note = u16(at + 32), local = u32(at + 42);
    if (at + 46 + len > eocd) return false;
    let name = '';
    for (let k = 0; k < len; k++) name += String.fromCharCode(z[at + 46 + k]);
    if (!ZIP_NAME.test(name) || !ZIP_END.test(name) || name.includes('..')) return false;
    // the file's own header, before the directory, with the same name (an unpacker may read that one)
    if (local + 30 + len > start || u32(local) !== 0x04034b50 || u16(local + 26) !== len) return false;
    for (let k = 0; k < len; k++) if (z[local + 30 + k] !== z[at + 46 + k]) return false;
    at += 46 + len + extra + note;
  }
  return at === eocd;
}

/**
 * A report as the app sends it, or a reason it isn't one ('big' when the .zip is over FEEDBACK_ZIP). <out>.zip gets the .zip's bytes,
 * decoded here once (null without one), so the route doesn't decode it again.
 */
export function check(b, out = {}) {
  out.zip = null;
  if (!plain(b) || b.v !== 1 || !Object.keys(b).every((k) => KEYS.includes(k))) return 'bad';
  if (typeof b.id !== 'string' || !ID.test(b.id)) return 'bad id';
  if (typeof b.app !== 'string' || !VERSION.test(b.app)) return 'bad app';
  if (!FEEDBACK_KINDS.includes(b.kind)) return 'bad kind';
  if (b.win !== undefined && (typeof b.win !== 'string' || !WIN.test(b.win))) return 'bad win';
  if (typeof b.text !== 'string' || b.text.length > FEEDBACK_TEXT || CONTROL.test(b.text)) return 'bad text';
  if (b.text.replace(NOT_LETTER, '').length < FEEDBACK_MIN) return 'short';
  // 1.2.4 (replies.js): the report's own token for the developer's answer, and a contact only with one
  if (b.t !== undefined && !validToken(b.t)) return 'bad t';
  if (b.contact !== undefined && (b.t === undefined || cleanContact(b.contact) === null)) return 'bad contact';
  if (b.zip !== undefined) {
    if (typeof b.zip !== 'string') return 'bad zip';
    if (b.zip.length > Math.ceil(FEEDBACK_ZIP / 3) * 4) return 'big';
    out.zip = zipBytes(b.zip);
    if (!out.zip) return 'bad zip';
    if (out.zip.length > FEEDBACK_ZIP) { out.zip = null; return 'big'; }
    if (!zipShape(out.zip)) { out.zip = null; return 'bad zip'; }
  }
  return null;
}

/** The install's mark for the day: SHA-256 (hex, first 128 bits) of the day and the form's ID. Another day, another mark. */
export async function idHash(day, id) {
  const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(`feedback|${day}|${id}`)));
  return [...d.slice(0, 16)].map((x) => x.toString(16).padStart(2, '0')).join('');
}

/**
 * The sender address's mark for the day: the first FEEDBACK_IP_BITS bits of a SHA-256 of the day and the address as index.js ipKey
 * gives it, as 'ip' and hex. Too short to lead back to one address; another day, another mark.
 */
export async function ipMark(day, ip) {
  const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(`feedback-ip|${day}|${ip}`)));
  const n = (((d[0] << 24) | (d[1] << 16) | (d[2] << 8) | d[3]) >>> 0) >>> (32 - FEEDBACK_IP_BITS);
  return 'ip' + n.toString(16).padStart(Math.ceil(FEEDBACK_IP_BITS / 4), '0');
}

const made = new WeakSet();
async function ready(db) {
  for (const s of [...FEEDBACK_DDL, ...THREAD_DDL]) await db.prepare(s).run();
  made.add(db);
}

const answer = (status, error, extra = {}) => new Response(JSON.stringify({ error }), { status, headers: { 'content-type': 'application/json', ...extra } });
/** Seconds to the next UTC day, when the day's caps open again. */
const toMidnight = (now) => Math.max(60, Math.ceil((Date.UTC(new Date(now).getUTCFullYear(), new Date(now).getUTCMonth(), new Date(now).getUTCDate() + 1) - now) / 1000));
// The day this isolate saw the day's reports without a .zip at their cap, per database: past it no report without a .zip is read
// or written until the next UTC day
const closed = new WeakMap();

/**
 * POST /v1/feedback. <allowed>: the sender's IP is under its per-minute limit (index.js appAllowed with RL_SIDE). <ip>: the sender's
 * address as index.js ipKey gives it, read only to count the day's reports from it (ipMark); without one that count is left out.
 * 204 when kept; 429 with { error: 'busy' } over the per-minute limit, 'limit' past FEEDBACK_PER_ID today from this install or this
 * address, 'full' past the day's or the store's cap;
 * 413 'big'; 400 with the reason for anything that isn't a report.
 */
export async function feedbackRoute(request, env, { allowed = true, now = Date.now(), ip = null } = {}) {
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
  const got = {};
  const why = check(b, got);
  if (why === 'big') return answer(413, 'big');
  if (why) return answer(400, why === 'short' ? 'short' : 'bad');
  const day = ymd(now);
  const wait = { 'retry-after': String(toMidnight(now)) };
  const zip = got.zip;
  if (!zip && closed.get(env.DB) === day) return answer(429, 'full', wait);
  if (!made.has(env.DB)) await ready(env.DB);
  const app = await appVersion(env.DB, b.app, now);
  const h = await idHash(day, b.id);
  const mark = ip ? await ipMark(day, ip) : null;
  const th = b.t ? await threadKey(b.t) : null;
  const count = 'INSERT INTO feedback_ids (day, h, n) VALUES (?, ?, 1) ON CONFLICT (day, h) DO UPDATE SET n = n + 1';
  const cut = ymd(now - FEEDBACK_KEEP_DAYS * 864e5);
  const stmts = [
    // The old ones first, so their bytes are free for this one (the trigger takes them off feedback_store)
    env.DB.prepare('DELETE FROM feedback WHERE day < ?').bind(cut),
    env.DB.prepare('DELETE FROM feedback_ids WHERE day < ?').bind(day),
    env.DB.prepare(count).bind(day, h),
    ...(mark ? [env.DB.prepare(count).bind(day, mark)] : []),
    ...(zip ? [env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1').bind(`${day}:fbzip`),
      env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(`${day}:fbkb`, Math.ceil(zip.length / 1024))]
      : [env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1').bind(`${day}:fbtext`)]),
    env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(allKey(day), FEEDBACK_WRITES + (th ? FEEDBACK_THREAD_WRITES : 0)),
    // Without a .zip, past FEEDBACK_TEXTS of the day the row's day is NULL and the NOT NULL of feedback.day refuses the whole batch
    // (a cap inside the database with no trigger, so a database made before needs nothing new)
    zip ? env.DB.prepare('INSERT INTO feedback (day, ts, app, kind, win, text, zip, zip_size) VALUES (?, ?, ?, ?, ?, ?, ?, ?)')
      .bind(day, Math.floor(now / 3600_000) * 3600_000, app, b.kind, b.win || '', b.text, zip, zip.length)
      : env.DB.prepare('INSERT INTO feedback (day, ts, app, kind, win, text, zip, zip_size) VALUES (CASE WHEN (SELECT rows FROM budget WHERE day = ?) <= ? THEN ? END, ?, ?, ?, ?, ?, NULL, 0)')
        .bind(`${day}:fbtext`, FEEDBACK_TEXTS, day, Math.floor(now / 3600_000) * 3600_000, app, b.kind, b.win || '', b.text),
    // 1.2.4: the contacts past their 30 days go with each report too, so the promise doesn't hang on the dashboard's cron
    dropContactsStmt(env.DB, now),
    // 1.2.4: the talk of this report (replies.js), when the app sent a token; a token used before refuses the whole batch
    ...(th ? [openThreadStmt(env.DB, th, day, b.kind, b.contact === undefined ? null : cleanContact(b.contact), now)] : []),
  ];
  try { await env.DB.batch(stmts); } catch (e) {
    const m = String(e && e.message);
    if (/over id/i.test(m)) return answer(429, 'limit', wait);
    if (/over store/i.test(m)) return answer(429, 'full', { 'retry-after': '86400' });
    // The reports without a .zip are closed for the day in this isolate; the .zip count, the .zip KB or the sum of the budgets may
    // open again for a report without a .zip, with a smaller one or tomorrow
    if (/NOT NULL constraint failed: feedback\.day/i.test(m)) { closed.set(env.DB, day); return answer(429, 'full', wait); }
    if (/over budget/i.test(m)) return answer(429, 'full', wait);
    // a token sent before: never the app's (128 random bits each), so not a report
    if (/UNIQUE constraint failed: feedback_threads/i.test(m)) return answer(400, 'bad');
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

/**
 * 1.2.4: the reports with their talk (replies.js) as <thread> (none for a report sent without a token), then the talks whose report
 * isn't among <rows> (older than the list: with its report; past FEEDBACK_KEEP_DAYS: as rows with <gone>, the day, the kind and the
 * talk). A talk is matched to its report on the rowid and the day. What feedbackPage and /api/feedback show.
 */
export async function withThreads(db, rows) {
  const talks = await listThreads(db);
  const key = (id, day) => `${Number(id)}|${day}`;
  const byReport = new Map(talks.filter((t) => t.report).map((t) => [key(t.report.id, t.report.day), t.thread]));
  const out = rows.map((r) => (byReport.has(key(r.id, r.day)) ? { ...r, thread: byReport.get(key(r.id, r.day)) } : r));
  const listed = new Set(rows.map((r) => key(r.id, r.day)));
  for (const t of talks) {
    if (t.report) { if (!listed.has(key(t.report.id, t.report.day))) out.push({ ...t.report, thread: t.thread }); }
    else out.push({ gone: true, day: t.day, kind: t.kind, ts: t.thread.last, thread: t.thread });
  }
  return out;
}

/**
 * How many reports of each kind came in the last 30 days, all of them (the list above stops at its limit): { problem, idea }.
 * The same 30 days as the page counts (30 times 24 hours back from now, by each report's hour), found through the index on the day.
 */
export async function countFeedback(db, now = Date.now()) {
  const out = Object.fromEntries(FEEDBACK_KINDS.map((k) => [k, 0]));
  try {
    const rows = (await db.prepare('SELECT kind, COUNT(*) AS n FROM feedback WHERE day >= ? AND ts >= ? GROUP BY kind').bind(ymd(now - 30 * 864e5), now - 30 * 864e5).all()).results ?? [];
    for (const r of rows) if (Object.hasOwn(out, r.kind)) out[r.kind] = Number(r.n) || 0;
  } catch (e) { if (!noTable(e)) throw e; }
  return out;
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
  // 1.2.4 (replies.js): the contacts of the reports gone, and the talks past their time
  await pruneThreads(db, now, FEEDBACK_KEEP_DAYS);
  return n;
}

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const KIND = { problem: 'Problema', idea: 'Ideia' };
const kb = (n) => (n >= 1e6 ? `${(n / 1e6).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1e3))} KB`);

/** 1.2.4: the page's filters (?f=), as the tabs over the list say them, and how many talks a page shows (?p=). */
export const FEEDBACK_FILTERS = { all: 'Todas', wait: 'Por responder', active: 'Ativas', fixed: 'Resolvidas', closed: 'Fechadas' };
export const FEEDBACK_PAGE = 20;
const QUERY_MAX = 100;

/** The talk waits for the developer: open, and nothing from the developer yet or the person answered last. */
const waits = (t) => !t.closed && (!t.m.length || t.m[t.m.length - 1].who !== 'dev');
/** The talk is active: open, and the developer wrote last (it waits for the person). */
const active = (t) => !t.closed && t.m.length > 0 && t.m[t.m.length - 1].who === 'dev';

/** Whether a row (a report, or a talk whose report is gone) is in filter <f>. Fixed and closed are separate: a talk can be both. */
export function inFilter(r, f) {
  if (f === 'all') return true;
  const t = r.thread;
  if (!t) return false;
  return f === 'wait' ? waits(t) : f === 'active' ? active(t) : f === 'fixed' ? !!t.fixed : f === 'closed' ? !!t.closed : false;
}

/** The page's view from its address: the filter (all when unknown), the search (at most QUERY_MAX characters) and the page (1 when not a number). */
export function feedbackView(url) {
  const f = url.searchParams.get('f');
  const p = Number(url.searchParams.get('p'));
  return { f: Object.hasOwn(FEEDBACK_FILTERS, f || '') ? f : 'all', q: (url.searchParams.get('q') || '').trim().slice(0, QUERY_MAX), p: Number.isInteger(p) && p >= 1 && p <= 9999 ? p : 1 };
}

// Every row of the page in one view of the database: each report with its talk (matched on the rowid and the day), then each talk
// whose report is gone. act: the last thing that happened (the talk's, or the report's hour).
const ROWS = `WITH v AS (
  SELECT f.rowid AS id, f.day, f.ts, f.app, f.kind, f.win, f.text, f.zip_size, t.h, t.contact, t.fixed, t.closed, t.lastwho, t.you, t.last, COALESCE(t.last, f.ts) AS act, 0 AS gone
    FROM feedback f LEFT JOIN feedback_threads t ON t.report = f.rowid AND t.day = f.day
  UNION ALL
  SELECT NULL, t.day, t.last, NULL, t.kind, NULL, NULL, 0, t.h, t.contact, t.fixed, t.closed, t.lastwho, t.you, t.last, t.last, 1
    FROM feedback_threads t WHERE NOT EXISTS (SELECT 1 FROM feedback f WHERE f.rowid = t.report AND f.day = t.day))`;
// The tabs, as conditions on that view (the same as inFilter): waiting for you, waiting for the person, fixed, closed
const WHERE = {
  all: '1',
  wait: "(h IS NOT NULL AND closed = 0 AND (lastwho IS NULL OR lastwho = 'you'))",
  active: "(h IS NOT NULL AND closed = 0 AND lastwho = 'dev')",
  fixed: '(fixed IS NOT NULL)',
  closed: '(closed = 1)',
};

/** The search as a condition and its values: #41 or 41 is the report's number too; the text is looked for in the report, the contact and the messages. */
function searchSql(q) {
  if (!q) return { sql: '1', args: [] };
  const like = '%' + q.toLowerCase().replace(/[\\%_]/g, (c) => '\\' + c) + '%';
  const n = /^#?(\d{1,15})$/.exec(q);
  const text = "(lower(text) LIKE ? ESCAPE '\\' OR lower(contact) LIKE ? ESCAPE '\\' OR EXISTS (SELECT 1 FROM feedback_msgs m WHERE m.h = v.h AND lower(m.text) LIKE ? ESCAPE '\\'))";
  return n ? { sql: `(id = ? OR ${text})`, args: [Number(n[1]), like, like, like] } : { sql: text, args: [like, like, like] };
}

/**
 * One page of the view, read and counted in the database (the list shown is never all of it): the rows that match the search and the
 * tab, by the last thing that happened (newest first), FEEDBACK_PAGE at a time, each with its talk and messages. The list carries
 * <view>: the tab, the search, the page, how many pages, and how many rows each tab has with this search.
 */
export async function queryFeedback(db, { f = 'all', q = '', p = 1 } = {}) {
  const out = [];
  out.view = { f, q, p: 1, pages: 1, total: 0, counts: Object.fromEntries(Object.keys(FEEDBACK_FILTERS).map((k) => [k, 0])) };
  if (!made.has(db)) await ready(db);
  const s = searchSql(q);
  const c = await db.prepare(`${ROWS} SELECT ${Object.entries(WHERE).map(([k, w]) => `COALESCE(SUM(CASE WHEN ${w} THEN 1 ELSE 0 END), 0) AS "${k}"`).join(', ')} FROM v WHERE ${s.sql}`).bind(...s.args).first();
  const counts = Object.fromEntries(Object.keys(FEEDBACK_FILTERS).map((k) => [k, Number(c?.[k] ?? 0)]));
  const total = counts[f];
  const pages = Math.max(1, Math.ceil(total / FEEDBACK_PAGE));
  const page = Math.min(p, pages);
  const rows = (await db.prepare(`${ROWS} SELECT * FROM v WHERE ${WHERE[f]} AND ${s.sql} ORDER BY act DESC, id DESC LIMIT ? OFFSET ?`)
    .bind(...s.args, FEEDBACK_PAGE, (page - 1) * FEEDBACK_PAGE).all()).results ?? [];
  const msgs = await threadsOf(db, rows.filter((r) => r.h).map((r) => r.h));
  for (const r of rows) {
    const thread = r.h ? { h: r.h, contact: liveContact(r.contact, r.day), fixed: r.fixed || null, closed: !!r.closed, last: Number(r.last), you: Number(r.you) || 0, m: msgs.get(r.h)?.m ?? [] } : null;
    out.push(r.gone ? { gone: true, day: r.day, kind: r.kind, ts: Number(r.ts), thread }
      : { id: Number(r.id), day: r.day, ts: Number(r.ts), app: r.app, kind: r.kind, win: r.win, text: r.text, zip_size: Number(r.zip_size), ...(thread ? { thread } : {}) });
  }
  out.view = { f, q, p: page, pages, total, counts };
  return out;
}

/** The address of a view, every value encoded. */
const viewUrl = ({ f, q, p }) => { const s = [f && f !== 'all' ? `f=${encodeURIComponent(f)}` : '', q ? `q=${encodeURIComponent(q)}` : '', p > 1 ? `p=${p}` : ''].filter(Boolean).join('&'); return s ? '/feedback?' + s : '/feedback'; };

/**
 * The maintainer's page: the reports received, each with its whole text and its .zip to download, and since 1.2.4 its talk
 * (replies.js: the messages, the contact, a reply, Resolvido em, Fechar), with tabs by state, a search and pages (queryFeedback gives
 * <rows> with its <view>; without one every row is shown as given). No scripts: plain forms, the search a GET and the rest a POST to
 * this page's own address. <counts>: the 30 days' reports by kind as countFeedback gives them; without it they are counted from <rows>,
 * which is right only while the list holds every report of the 30 days. A row's <thread> is its talk (withThreads); rows with <gone>
 * are talks whose report was deleted.
 */
export function feedbackPage(rows, now = Date.now(), store = { bytes: 0, cap: FEEDBACK_STORE }, counts = null) {
  const view = rows.view ?? { f: 'all', q: '', p: 1, pages: 1, total: rows.length,
    counts: Object.fromEntries(Object.keys(FEEDBACK_FILTERS).map((k) => [k, rows.filter((r) => inFilter(r, k)).length])) };
  const last30 = rows.filter((r) => !r.gone && r.ts >= now - 30 * 864e5);
  const of = (k) => (counts && Number.isFinite(counts[k]) ? counts[k] : last30.filter((r) => r.kind === k).length);
  const byKind = Object.entries(KIND).map(([k, t]) => `<li>${esc(t)}: <b>${esc(of(k))}</b></li>`).join('');
  const tabs = Object.entries(FEEDBACK_FILTERS).map(([k, t]) => `<a href="${esc(viewUrl({ f: k, q: view.q }))}"${k === view.f ? ' aria-current="page"' : ''}>${esc(t)} <b>${esc(view.counts[k])}</b></a>`).join('');
  const find = `<form class="find" method="get" action="/feedback">${view.f !== 'all' ? `<input type="hidden" name="f" value="${esc(view.f)}">` : ''}`
    + `<input type="search" name="q" value="${esc(view.q)}" maxlength="${QUERY_MAX}" placeholder="Procurar no texto, no contacto ou #número" aria-label="Procurar">`
    + ` <button>Procurar</button>${view.q ? ` <a href="${esc(viewUrl({ f: view.f }))}">Limpar</a>` : ''}</form>`;
  const pager = view.pages > 1 ? `<nav class="pag" aria-label="Páginas">${view.p > 1 ? `<a href="${esc(viewUrl({ ...view, p: view.p - 1 }))}">← Mais recentes</a>` : '<span></span>'}`
    + `<span>Página ${esc(view.p)} de ${esc(view.pages)} · ${esc(view.total)} no total</span>${view.p < view.pages ? `<a href="${esc(viewUrl({ ...view, p: view.p + 1 }))}">Mais antigas →</a>` : '<span></span>'}</nav>` : '';
  const items = rows.map((r) => (r.gone
    ? `<article><header><span>Relatório de ${esc(r.day)} já apagado (${FEEDBACK_KEEP_DAYS} dias)</span> <span class="k ${esc(r.kind)}">${esc(KIND[r.kind] || r.kind)}</span>${chips(r.thread)}</header>${talk(r.thread)}</article>`
    : `<article id="r${esc(r.id)}"><header><span class="num">#${esc(r.id)}</span> <time>${esc(new Date(r.ts).toISOString().slice(0, 13).replace('T', ' '))}h UTC</time> <span class="k ${esc(r.kind)}">${esc(KIND[r.kind] || r.kind)}</span>`
      + ` <span>v${esc(r.app)}</span>${r.win ? ` <span>Windows ${esc(r.win)}</span>` : ''}`
      + (r.zip_size > 0 ? ` <a href="/feedback/zip?id=${esc(r.id)}" download>Descarregar o .zip (${esc(kb(r.zip_size))})</a>` : ' <span>sem .zip</span>')
      + `${r.thread ? chips(r.thread) : ''}</header><pre>${esc(r.text)}</pre>`
      + (r.thread ? talk(r.thread) : '<p class="nr">Sem resposta possível: enviado por uma versão antes da 1.2.4, que não ligava o relatório a nada.</p>')
      + '</article>')).join('');
  const empty = view.q || view.f !== 'all' ? '<p>Nada com este filtro ou esta pesquisa.</p>' : '<p>Nada recebido.</p>';
  return `<!doctype html><html lang="pt-PT"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover"><meta name="robots" content="noindex,nofollow"><meta name="color-scheme" content="light dark"><title>Pickroute · Problemas</title>
<link rel="icon" href="/d/logo.svg" type="image/svg+xml"><link rel="stylesheet" href="/d/v5/home.css">
<style>
${REPORT_CSS}
.k.problem{color:var(--bad)}.k.idea{color:var(--good)}.num{font-weight:600;color:var(--ink2)}
pre{font:13px/1.5 var(--font);margin:8px 0 0;max-height:16em;overflow:auto}
.chip{font-size:12px;font-weight:600;padding:1px 8px;border-radius:99px;border:1px solid var(--line)}
.chip.ok{color:var(--good);background:var(--good-soft);border-color:transparent}.chip.wait{color:var(--warn);background:var(--warn-soft);border-color:transparent}.chip.act{color:var(--acc);background:var(--acc-soft);border-color:transparent}
.nr{color:var(--ink3);font-size:12.5px;margin:8px 0 0}
.talk{border-top:1px solid var(--line);margin:12px 0 0;padding:10px 0 0}
.fb-ct{font-size:12.5px;color:var(--ink2);margin:0 0 8px}.cv{font-weight:600;color:var(--ink);user-select:all}
ol.msgs{list-style:none;margin:0 0 10px;padding:0;display:grid;gap:8px}
ol.msgs li{padding:8px 10px;border-radius:8px;background:var(--card2);border:1px solid var(--line)}
ol.msgs li.dev{border-color:var(--acc);background:var(--acc-soft)}
ol.msgs .who{font-size:12px;font-weight:600;color:var(--ink2)}ol.msgs li.dev .who{color:var(--acc)}
ol.msgs time{font-size:12px;color:var(--ink3);margin-left:6px}
ol.msgs p{margin:4px 0 0;white-space:pre-wrap;overflow-wrap:anywhere;max-height:14em;overflow:auto}
form{margin:0}.acts{display:flex;gap:8px;flex-wrap:wrap;align-items:center;margin-top:8px}
textarea,input[type=text],input[type=search]{font:13px/1.45 var(--font);color:var(--ink);background:var(--card2);border:1px solid var(--line2);border-radius:8px;padding:7px 9px}
textarea{display:block;width:100%;box-sizing:border-box;min-height:64px;max-height:240px;resize:vertical}input[type=text]{width:84px}input[type=search]{width:300px;max-width:60vw}
button{font:600 12.5px var(--font);color:var(--ink);background:var(--card2);border:1px solid var(--line2);border-radius:99px;padding:6px 14px;cursor:pointer}
button.pri{color:var(--bg);background:var(--acc);border-color:var(--acc)}button.end{color:var(--ink3)}
.hint{font-size:12px;color:var(--ink3)}.to{margin:0 0 6px}
nav.filt{display:flex;gap:4px;flex-wrap:wrap;margin:0 0 10px}
nav.filt a{padding:5px 12px;border-radius:99px;border:1px solid var(--line);color:var(--ink2);text-decoration:none;font-size:13px}
nav.filt a[aria-current]{background:var(--ink);color:var(--bg);border-color:var(--ink)}nav.filt b{font-weight:600;margin-left:2px}
form.find{margin:0 0 16px}
nav.pag{display:flex;justify-content:space-between;align-items:center;margin:16px 0;font-size:13px;color:var(--ink3)}
</style></head><body>
${topBar('/feedback')}
<main class="rep">
<h1>Problemas e ideias enviados</h1>
<p class="note">Enviados pelo formulário da app (Log &gt; Report a problem), só quando a pessoa carregou em Send. Sem ID, sem IP, só a hora (para o limite por dia fica, até ao dia seguinte, um hash do ID do formulário e ${FEEDBACK_IP_BITS} bits de um hash do IP, que não dizem quem foi). A app tira o IP de casa, a chave da API e os nomes das contas do .zip, mas qualquer pessoa pode mandar um relatório sem a app: lê-o como texto de um desconhecido, não abras links nem corras nada que venha no .zip. Guardados ${FEEDBACK_KEEP_DAYS} dias.</p>
<p class="note">Desde a 1.2.4 podes responder: a pessoa lê na app (Log), em texto simples, quando a app pergunta (no máximo uma vez por dia), e pode responder até ${THREAD_ANSWERS} vezes. Escreve em inglês. O contacto, quando há, foi a pessoa que o escreveu: não está verificado e é apagado aos ${FEEDBACK_KEEP_DAYS} dias ou quando fechas a conversa. Uma conversa fica ${THREAD_KEEP_DAYS} dias depois da última mensagem. Resolvido e Fechado são independentes.</p>
<ul class="sum"><li>Últimos 30 dias:</li>${byKind}<li>Por responder: <b>${esc(view.counts.wait)}</b></li><li>.zip guardados: <b>${esc(kb(store.bytes))}</b> de ${esc(kb(store.cap))}</li></ul>
<nav class="filt" aria-label="Estado">${tabs}</nav>
${find}
${items || empty}
${pager}
</main></body></html>`;
}

/** The talk's marks in the report's header: fixed in a version, and its state (waiting for you, waiting for the person, closed). */
function chips(t) {
  return (t.fixed ? ` <span class="chip ok">Resolvido em ${esc(t.fixed)}</span>` : '')
    + (t.closed ? ' <span class="chip">Fechada</span>' : waits(t) ? ' <span class="chip wait">Por responder</span>' : ' <span class="chip act">Ativa · à espera da pessoa</span>');
}

/** One form of the talk: a POST to /feedback/reply with the talk's key and the action. */
const act = (h, action, inner, cls = '') => `<form method="post" action="/feedback/reply"${cls ? ` class="${cls}"` : ''}><input type="hidden" name="h" value="${esc(h)}"><input type="hidden" name="action" value="${esc(action)}">${inner}</form>`;

/** A report's talk: the contact, the messages (every character escaped), the reply while it is open, the fix and close always apart. */
function talk(t) {
  const when = (ts) => esc(new Date(ts).toISOString().slice(0, 16).replace('T', ' '));
  const msgs = t.m.map((m) => `<li class="${m.who === 'dev' ? 'dev' : 'you'}"><span class="who">${m.who === 'dev' ? 'Tu' : 'A pessoa'}</span><time>${when(m.ts)} UTC</time><p>${esc(m.text)}</p></li>`).join('');
  const tid = `t${esc(String(t.h).slice(0, 12))}`;
  const contact = t.contact ? `<p class="fb-ct">Contacto que a pessoa deu (não verificado): <span class="cv">${esc(t.contact)}</span></p>` : '';
  const fixed = act(t.h, 'fixed', `<input type="text" name="version" value="${esc(t.fixed || '')}" placeholder="1.2.5" pattern="\\d{1,3}\\.\\d{1,3}\\.\\d{1,3}" title="Uma versão x.y.z, por exemplo 1.2.5" aria-label="Versão"> <button>${t.fixed ? 'Mudar versão' : 'Marcar resolvido'}</button>`);
  if (t.closed) return `<div class="talk" id="${tid}">${contact}${msgs ? `<ol class="msgs">${msgs}</ol>` : ''}<p class="hint">Conversa fechada: a pessoa já não pode responder e o contacto foi apagado.</p><div class="acts">${fixed}</div></div>`;
  const to = t.contact ? `<p class="hint to">A responder a <span class="cv">${esc(t.contact)}</span>: a pessoa lê no Log da app.</p>` : '';
  return `<div class="talk" id="${tid}">${contact}${msgs ? `<ol class="msgs">${msgs}</ol>` : ''}`
    + act(t.h, 'reply', `${to}<textarea name="text" maxlength="${THREAD_DEV_TEXT}" required placeholder="Responder (a pessoa vê isto no Log da app)" aria-label="Resposta"></textarea><div class="acts"><button class="pri">Enviar resposta</button><span class="hint">Até ${THREAD_DEV_TEXT} caracteres, sem formatação.</span></div>`)
    + `<div class="acts">${fixed}${act(t.h, 'close', '<button class="end">Fechar conversa</button>')}</div></div>`;
}
