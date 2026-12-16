// 1.2.4: the developer answers what people send from the app's form (feedback.js), and they see it in the app's Log. No e-mail needed.
// Each report the app sends carries a token of its own (t: 128 random bits, made for that report only, never the form's ID nor the
// usage stats one); the database keeps only a SHA-256 of it (threadKey), so the table alone can't ask for a reply. The app asks with
// the token (POST /v1/feedback/replies) and gets the developer's messages, the version that fixed it and whether the talk is closed;
// it can answer back (POST /v1/feedback/answer), only after a message from the developer and THREAD_ANSWERS times at most.
// A contact (an e-mail or a Discord name) goes only when the person ticks it in the form; it is deleted when the report goes
// (FEEDBACK_KEEP_DAYS) or when the developer closes the talk, whichever comes first.
//
// Tables (THREAD_DDL, migrations/0014-feedback-replies.sql): feedback_threads, one row per report sent with a token: the token's hash,
// the report's rowid, its day and kind, the contact, the version that fixed it, closed, how many messages each side wrote and the
// time of the last thing that happened. feedback_msgs: the messages, numbered per talk. A talk with nothing from the developer goes
// with its report (30 days); one with a message or a fix THREAD_KEEP_DAYS after the last thing that happened (pruneThreads).
// Everything here comes from outside or goes back out: every field is checked, sized and capped, inside the database where it counts.

import { allKey } from './all.js';
import { readCapped } from './index.js';

export const THREAD_KEEP_DAYS = 90;
export const CONTACT_KEEP_DAYS = 30;
// A talk keeps the hour its report was sent (like the report) and the minute of each message, never the exact time
const hourOf = (t) => Math.floor(t / 3_600_000) * 3_600_000;
const minuteOf = (t) => Math.floor(t / 60_000) * 60_000;     // a contact is kept as long as its report (FEEDBACK_KEEP_DAYS), never longer
/** The contact of a talk opened on <day>, or null once it is past CONTACT_KEEP_DAYS (shown or not, whether the prune ran or not). */
export const liveContact = (contact, day, now = Date.now()) => (contact && day >= ymd(now - CONTACT_KEEP_DAYS * 864e5) ? contact : null);
/** The statement that deletes the contacts past CONTACT_KEEP_DAYS: in the prune and in each new report's batch. */
export const dropContactsStmt = (db, now) => db.prepare('UPDATE feedback_threads SET contact = NULL WHERE contact IS NOT NULL AND day < ?').bind(ymd(now - CONTACT_KEEP_DAYS * 864e5));
export const THREAD_DEV_TEXT = 2000;     // characters in a message of the developer
export const THREAD_ANSWER = 1000;       // characters in an answer from the app (Feedback.MaxAnswer in the app)
export const THREAD_ANSWER_MIN = 2;      // letters and digits ("ok", "yes" counts)
export const THREAD_ANSWERS = 3;         // answers from the app in one talk
export const THREAD_MSGS = 20;           // messages in one talk, both sides
export const THREAD_ASK = 20;            // tokens in one POST /v1/feedback/replies (Feedback.MaxAsk in the app)
export const THREAD_ANSWERS_DAY = 200;   // answers from every app a UTC day (budget row <day>:fbans)
export const CONTACT_MAX = 100;          // characters of the contact
// What one answer adds to the sum of the day budgets: the day count, the sum's own row, the message and the talk's row
export const ANSWER_WRITES = 4;
const BODY_MAX = 8192;                   // bytes of a request to the two routes

export const THREAD_DDL = [
  'CREATE TABLE IF NOT EXISTS feedback_threads (h TEXT PRIMARY KEY, report INTEGER NOT NULL, day TEXT NOT NULL, kind TEXT NOT NULL, contact TEXT, fixed TEXT, closed INTEGER NOT NULL DEFAULT 0, dev INTEGER NOT NULL DEFAULT 0, you INTEGER NOT NULL DEFAULT 0, lastwho TEXT, last INTEGER NOT NULL) WITHOUT ROWID',
  'CREATE INDEX IF NOT EXISTS feedback_threads_report ON feedback_threads (report)',
  'CREATE INDEX IF NOT EXISTS feedback_threads_last ON feedback_threads (last)',
  // the dashboard's tabs: open or closed, who wrote last, by the last thing that happened
  'CREATE INDEX IF NOT EXISTS feedback_threads_state ON feedback_threads (closed, lastwho, last)',
  'CREATE TABLE IF NOT EXISTS feedback_msgs (h TEXT NOT NULL, n INTEGER NOT NULL, ts INTEGER NOT NULL, who TEXT NOT NULL, text TEXT NOT NULL, PRIMARY KEY (h, n)) WITHOUT ROWID',
  `CREATE TRIGGER IF NOT EXISTS feedback_msgs_cap BEFORE INSERT ON feedback_msgs WHEN NEW.n > ${THREAD_MSGS} BEGIN SELECT RAISE(ABORT, 'over thread'); END`,
  `CREATE TRIGGER IF NOT EXISTS feedback_threads_you BEFORE UPDATE ON feedback_threads WHEN NEW.you > ${THREAD_ANSWERS} BEGIN SELECT RAISE(ABORT, 'over answers'); END`,
  'CREATE TRIGGER IF NOT EXISTS feedback_threads_gone AFTER DELETE ON feedback_threads BEGIN DELETE FROM feedback_msgs WHERE h = OLD.h; END',
  ...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_fbans_${op.toLowerCase()} BEFORE ${op} ON budget WHEN NEW.day LIKE '%:fbans' AND NEW.rows > ${THREAD_ANSWERS_DAY} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
];

const TOKEN = /^[0-9a-f]{32}$/;
const KEY = /^[0-9a-f]{64}$/;
const FIXED = /^\d{1,3}\.\d{1,3}\.\d{1,3}$/;
// Control characters other than the line break and the tab, and the marks that turn text around or hide it (as the app takes out)
const HIDDEN = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f\u200b-\u200f\u202a-\u202e\u2060-\u2069\ufeff\u2028\u2029]/;
const NOT_LETTER = /[^\p{L}\p{N}]/gu;
// An e-mail, or a Discord name (the new ones: 2 to 32 of a-z, 0-9, _ and .; with an @ in front or not)
const EMAIL = /^[^\s@<>"'`()\[\]\\,;:]{1,64}@[A-Za-z0-9.-]{1,190}\.[A-Za-z]{2,24}$/;
const DISCORD = /^@?[a-z0-9_.]{2,32}$/;
const plain = (o) => o !== null && typeof o === 'object' && !Array.isArray(o);
const noTable = (e) => /no such table/i.test(String(e && e.message));
const ymd = (t) => new Date(t).toISOString().slice(0, 10);
const json = (data, status = 200, extra = {}) => new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json', 'cache-control': 'no-store', ...extra } });

/** The database's key for a report's token: SHA-256 (hex) of it. The token itself is never stored. */
export async function threadKey(token) {
  const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(`feedback-thread|${token}`)));
  return [...d].map((x) => x.toString(16).padStart(2, '0')).join('');
}

export const validToken = (t) => typeof t === 'string' && TOKEN.test(t);

/** The contact as kept (trimmed), or null when it isn't one: an e-mail or a Discord name, at most CONTACT_MAX characters. */
export function cleanContact(c) {
  if (typeof c !== 'string') return null;
  const s = c.trim();
  if (!s || s.length > CONTACT_MAX || HIDDEN.test(s)) return null;
  return EMAIL.test(s) || DISCORD.test(s) ? s : null;
}

/** A message's text, or null: no hidden characters, at most <max> characters, at least <min> letters and digits. */
export function cleanText(t, max, min = THREAD_ANSWER_MIN) {
  if (typeof t !== 'string') return null;
  const s = t.replace(/\r\n?/g, '\n').trim();
  if (!s || s.length > max || HIDDEN.test(s)) return null;
  return s.replace(NOT_LETTER, '').length < min ? null : s;
}

export const validFixed = (v) => typeof v === 'string' && FIXED.test(v);

const made = new WeakSet();
export async function threadsReady(db) {
  if (made.has(db)) return;
  for (const s of THREAD_DDL) await db.prepare(s).run();
  made.add(db);
}

/**
 * The statement that opens a talk for the report the same batch just wrote (the newest feedback row: inside the batch nothing else
 * writes there). feedback.js puts it right after its insert, so a report that is refused opens nothing.
 */
export function openThreadStmt(db, h, day, kind, contact, now) {
  return db.prepare('INSERT INTO feedback_threads (h, report, day, kind, contact, last) VALUES (?, (SELECT MAX(rowid) FROM feedback), ?, ?, ?, ?)')
    .bind(h, day, kind, contact, hourOf(now));
}

/** The body of a request, read up to BODY_MAX bytes, as an object, or null. */
async function readBody(request) {
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return null;
  if (Number(request.headers.get('content-length') || 0) > BODY_MAX) return null;
  try {
    // Read with a cap: Content-Length can be missing (chunked) or wrong, and arrayBuffer() would take it all into memory first
    const text = await readCapped(request, BODY_MAX);
    if (text == null) return null;
    const b = JSON.parse(text);
    return plain(b) && b.v === 1 ? b : null;
  } catch { return null; }
}

/** The talks of these keys, each with its messages in order: Map key → { fixed, closed, you, m: [{ who, ts, text }] }. */
export async function threadsOf(db, keys) {
  const out = new Map();
  if (!keys.length) return out;
  const marks = keys.map(() => '?').join(',');
  const rows = (await db.prepare(`SELECT h, fixed, closed, you FROM feedback_threads WHERE h IN (${marks})`).bind(...keys).all()).results ?? [];
  for (const r of rows) out.set(r.h, { fixed: r.fixed || null, closed: !!r.closed, you: Number(r.you) || 0, m: [] });
  if (!out.size) return out;
  const msgs = (await db.prepare(`SELECT h, n, ts, who, text FROM feedback_msgs WHERE h IN (${marks}) ORDER BY h, n`).bind(...keys).all()).results ?? [];
  for (const m of msgs) out.get(m.h)?.m.push({ who: m.who, ts: Number(m.ts), text: m.text });
  return out;
}

/**
 * POST /v1/feedback/replies { v: 1, t: [tokens] }: for each token with a talk, the developer's messages and the app's answers, the
 * version that fixed it and closed. A token with nothing (never sent with a report, or gone after THREAD_KEEP_DAYS) is left out.
 * 200 { r: { <token>: { fixed, closed, answers, m: [{ who: 'dev' | 'you', ts, text }] } } }; 400 for anything else; 429 'busy'.
 */
export async function repliesRoute(request, env, { allowed = true } = {}) {
  if (request.method !== 'POST') return new Response('POST only', { status: 405, headers: { allow: 'POST' } });
  if (!allowed) return json({ error: 'busy' }, 429, { 'retry-after': '60' });
  const b = await readBody(request);
  if (!b || !Object.keys(b).every((k) => k === 'v' || k === 't') || !Array.isArray(b.t) || b.t.length < 1 || b.t.length > THREAD_ASK
    || !b.t.every(validToken) || new Set(b.t).size !== b.t.length) return json({ error: 'bad' }, 400);
  const keys = await Promise.all(b.t.map(threadKey));
  let found;
  try { found = await threadsOf(env.DB, keys); } catch (e) { if (noTable(e)) found = new Map(); else throw e; }
  const r = {};
  b.t.forEach((t, i) => {
    const th = found.get(keys[i]);
    if (th) r[t] = { fixed: th.fixed, closed: th.closed, answers: th.you, m: th.m };
  });
  return json({ r });
}

/**
 * POST /v1/feedback/answer { v: 1, t, text }: the person answers the developer, from the app. Only when the talk is open, its last
 * message is the developer's (a talk, not a second inbox) and the app answered fewer than THREAD_ANSWERS times; all of that is
 * checked inside the one batch that writes it. 204 when kept; 409 'wait' (nothing to answer yet, or closed), 404 'none' (no talk),
 * 429 'limit' (THREAD_ANSWERS reached), 'full' (the day's cap), 'busy'; 400 'bad' or 'short'.
 */
export async function answerRoute(request, env, { allowed = true, now = Date.now() } = {}) {
  if (request.method !== 'POST') return new Response('POST only', { status: 405, headers: { allow: 'POST' } });
  if (!allowed) return json({ error: 'busy' }, 429, { 'retry-after': '60' });
  const b = await readBody(request);
  if (!b || !Object.keys(b).every((k) => ['v', 't', 'text'].includes(k)) || !validToken(b.t) || typeof b.text !== 'string') return json({ error: 'bad' }, 400);
  if (b.text.length > THREAD_ANSWER || HIDDEN.test(b.text)) return json({ error: 'bad' }, 400);
  const text = cleanText(b.text, THREAD_ANSWER);
  if (!text) return json({ error: 'short' }, 400);
  await threadsReady(env.DB);
  const h = await threadKey(b.t);
  const th = (await threadsOf(env.DB, [h])).get(h);
  if (!th) return json({ error: 'none' }, 404);
  if (th.you >= THREAD_ANSWERS) return json({ error: 'limit' }, 429);
  if (th.closed || !th.m.length || th.m[th.m.length - 1].who !== 'dev') return json({ error: 'wait' }, 409);
  const day = ymd(now);
  // The message's number is NULL (and its NOT NULL refuses the batch) unless the talk is still open and its last message is the
  // developer's when the batch runs: two answers sent at the same moment can't both pass
  const stmts = [
    env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1').bind(`${day}:fbans`),
    env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(allKey(day), ANSWER_WRITES),
    env.DB.prepare(`INSERT INTO feedback_msgs (h, n, ts, who, text) VALUES (?1, (SELECT MAX(n) + 1 FROM feedback_msgs WHERE h = ?1
      AND (SELECT who FROM feedback_msgs WHERE h = ?1 ORDER BY n DESC LIMIT 1) = 'dev'
      AND EXISTS (SELECT 1 FROM feedback_threads WHERE h = ?1 AND closed = 0)), ?2, 'you', ?3)`).bind(h, minuteOf(now), text),
    env.DB.prepare('UPDATE feedback_threads SET you = you + 1, lastwho = \'you\', last = ? WHERE h = ?').bind(minuteOf(now), h),
  ];
  try { await env.DB.batch(stmts); } catch (e) {
    const m = String(e && e.message);
    if (/over answers/i.test(m)) return json({ error: 'limit' }, 429);
    if (/over budget/i.test(m)) return json({ error: 'full' }, 429, { 'retry-after': '3600' });
    if (/over thread|NOT NULL constraint failed: feedback_msgs\.n/i.test(m)) return json({ error: 'wait' }, 409);
    throw e;
  }
  return new Response(null, { status: 204 });
}

// ---- The developer's side (the dashboard Worker, behind Cloudflare Access): the talks on /feedback, and its form's POST

/**
 * The talks, by the last thing that happened (newest first), at most <limit>, each with its messages and, while it is kept, its
 * report (matched on the rowid and the day: a rowid can come back after the table was emptied, never on the same day).
 * [{ day, kind, thread: { h, contact, fixed, closed, last, you, m }, report: { id, day, ts, app, kind, win, text, zip_size } | null }]
 */
export async function listThreads(db, { limit = 300 } = {}) {
  try {
    const rows = (await db.prepare(`SELECT t.h, t.day, t.kind, t.contact, t.fixed, t.closed, t.last, f.rowid AS fid, f.ts, f.app, f.win, f.text, f.zip_size
      FROM feedback_threads t LEFT JOIN feedback f ON f.rowid = t.report AND f.day = t.day ORDER BY t.last DESC LIMIT ?`).bind(limit).all()).results ?? [];
    // D1 takes at most 100 values a statement: the messages in slices
    const msgs = new Map();
    for (let i = 0; i < rows.length; i += 90) for (const [k, v] of await threadsOf(db, rows.slice(i, i + 90).map((r) => r.h))) msgs.set(k, v);
    return rows.map((r) => ({
      day: r.day, kind: r.kind,
      thread: { h: r.h, contact: liveContact(r.contact, r.day), fixed: r.fixed || null, closed: !!r.closed, last: Number(r.last), you: msgs.get(r.h)?.you ?? 0, m: msgs.get(r.h)?.m ?? [] },
      report: r.fid == null ? null : { id: Number(r.fid), day: r.day, ts: Number(r.ts), app: r.app, kind: r.kind, win: r.win, text: r.text, zip_size: Number(r.zip_size) },
    }));
  } catch (e) { if (noTable(e)) return []; throw e; }
}

/**
 * What the developer does on a talk: 'reply' (a message, while open), 'fixed' (the version that fixed it, or '' to take it back) and
 * 'close' (no more answers, and the contact deleted now). Null when done, or { status, error }.
 */
export async function devAction(db, { action, h, text, version }, now = Date.now()) {
  if (typeof h !== 'string' || !KEY.test(h)) return { status: 400, error: 'bad thread' };
  await threadsReady(db);
  const th = await db.prepare('SELECT closed FROM feedback_threads WHERE h = ?').bind(h).first();
  if (!th) return { status: 404, error: 'not found' };
  if (action === 'reply') {
    if (th.closed) return { status: 409, error: 'closed' };
    const t = cleanText(text, THREAD_DEV_TEXT, 1);
    if (!t) return { status: 400, error: 'bad text' };
    // the same message sent again (the form posted twice, the network failed after the server had it): kept once
    const lastMsg = await db.prepare('SELECT who, text FROM feedback_msgs WHERE h = ? ORDER BY n DESC LIMIT 1').bind(h).first();
    if (lastMsg && lastMsg.who === 'dev' && lastMsg.text === t) return null;
    try {
      await db.batch([
        db.prepare('INSERT INTO feedback_msgs (h, n, ts, who, text) VALUES (?1, (SELECT COALESCE(MAX(n), 0) + 1 FROM feedback_msgs WHERE h = ?1), ?2, \'dev\', ?3)').bind(h, minuteOf(now), t),
        db.prepare('UPDATE feedback_threads SET dev = dev + 1, lastwho = \'dev\', last = ? WHERE h = ?').bind(minuteOf(now), h),
      ]);
    } catch (e) { if (/over thread/i.test(String(e && e.message))) return { status: 409, error: 'full thread' }; throw e; }
    return null;
  }
  if (action === 'fixed') {
    const v = typeof version === 'string' ? version.trim() : '';
    if (v && !validFixed(v)) return { status: 400, error: 'bad version' };
    await db.prepare('UPDATE feedback_threads SET fixed = ? WHERE h = ?').bind(v || null, h).run();
    return null;
  }
  if (action === 'close') {
    await db.prepare('UPDATE feedback_threads SET closed = 1, contact = NULL WHERE h = ?').bind(h).run();
    return null;
  }
  return { status: 400, error: 'bad action' };
}

/**
 * Once a day (the dashboard's cron) and with each new report: contacts of reports older than <keepDays> go; a talk with nothing from
 * the developer goes with its report, one with a message or a fix THREAD_KEEP_DAYS after the last thing that happened (its messages
 * with it, by the trigger).
 */
export async function pruneThreads(db, now = Date.now(), keepDays = 30) {
  const cut = ymd(now - keepDays * 864e5);
  let n = 0;
  try {
    await dropContactsStmt(db, now).run();
    const r = await db.prepare('DELETE FROM feedback_threads WHERE last < ? OR (dev = 0 AND fixed IS NULL AND day < ?)').bind(now - THREAD_KEEP_DAYS * 864e5, cut).run();
    n = Number(r?.meta?.changes ?? 0);
  } catch (e) { if (!noTable(e)) throw e; }
  return n;
}

/**
 * POST /feedback/reply on the dashboard Worker (behind Cloudflare Access, checked before this): the forms of feedbackPage. Only from
 * the dashboard's own page: the browser's Origin must be this address and Sec-Fetch-Site same-origin when the browser sends it, so a
 * page elsewhere can't answer or close a talk while the developer is signed in. 303 back to /feedback when done.
 */
export async function feedbackAdmin(request, env, url, now = Date.now()) {
  const head = { 'content-type': 'text/plain; charset=utf-8', 'cache-control': 'no-store', 'x-content-type-options': 'nosniff' };
  if (request.method !== 'POST') return new Response('POST only', { status: 405, headers: { allow: 'POST', ...head } });
  if (request.headers.get('origin') !== url.origin || !['same-origin', null].includes(request.headers.get('sec-fetch-site'))) return new Response('Forbidden', { status: 403, headers: head });
  if (!/^application\/x-www-form-urlencoded\s*(;|$)/i.test(request.headers.get('content-type') || '')) return new Response('form only', { status: 415, headers: head });
  let f;
  try {
    const buf = await request.arrayBuffer();
    if (buf.byteLength > 16384) return new Response('too big', { status: 413, headers: head });
    f = new URLSearchParams(new TextDecoder('utf-8', { fatal: true }).decode(buf));
  } catch { return new Response('bad form', { status: 400, headers: head }); }
  const h = f.get('h');
  const fail = await devAction(env.DB, { action: f.get('action'), h, text: f.get('text'), version: f.get('version') }, now);
  if (fail) return new Response(`Não feito: ${fail.error}. Volta atrás com o browser.`, { status: fail.status, headers: head });
  return new Response(null, { status: 303, headers: { location: `/feedback#t${String(h).slice(0, 12)}`, 'cache-control': 'no-store' } });
}
