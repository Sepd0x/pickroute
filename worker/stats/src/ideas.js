// Feature ideas: in the app (Log > Ideas), people write an idea, see everyone else's and vote, with no account. The developer
// moderates them on the dashboard (/sugestoes): hides one, merges duplicates, sets the state (new, planned, done, wont).
//
// Endpoints on the stats Worker (index.js routes /v1/ideas* here, behind the per-IP limit of the app's side routes, RL_SIDE):
//   GET  /v1/ideas          the visible ideas, most votes first: [{ n, t, s, k }] (number, text, state, votes). No ID is sent.
//   POST /v1/ideas          { v: 1, id, app, t }      a new idea (the sender's vote comes with it); the same text again is a vote
//   POST /v1/ideas/vote     { v: 1, id, app, n, on }  a vote, or taking it back
//   POST /v1/ideas/forget   { v: 1, id, app }         every vote of this ID goes, and its ideas no longer say who wrote them
//
// What is kept: the idea's text after cleaning (links, e-mails, IPs and long numbers replaced, see cleanIdea), its state, the
// app version it came from, the day (never the time: with the time, votes and ideas could be matched to the
// stats reports sent just after them), and for each vote a 16-byte SHA-256 of the sender's ideas ID (one vote per install). That ID is
// random, made on the PC only when someone first sends or votes, and it is not the usage stats ID; the stats don't count the ideas'
// send, vote and delete buttons (contract.json notCounted), so nothing kept here points at a stats ID. Never kept: the IP (read only for the rate limit, as in index.js), the country, any name or account.
// Writes have their own daily budget (IDEAS_ROWS, budget row <day>:ideas), so ideas can never use the reports' rows.

import { readCapped } from './index.js';
import { ALL_ROWS, allKey } from './all.js';
import { appVersion, OTHER_VERSION } from './versions.js';

export const IDEA_MIN = 10;          // letters and digits at least, links and the like not counted
export const IDEA_MAX = 300;         // characters, after cleaning
export const IDEAS_ROWS = 5000;      // writes a day, index updates and the budget row included
// Votes may use at most this much of IDEAS_ROWS (budget row <day>:ivotes, next to <day>:ideas), so a flood of votes from made-up IDs
// can't stop new ideas: those always keep the rest
export const IDEAS_VOTE_ROWS = 3000;
// New votes a day for one idea, from everyone: the ID is made up by the sender, so a script with fresh IDs could put any idea on top
// in minutes. Real ideas get far fewer in a day; past this the vote waits for tomorrow (429), and the dashboard shows the week's votes
export const VOTES_PER_IDEA_DAY = 50;
export const IDEAS_PER_ID = 3;       // new ideas a day from one install
export const IDEAS_PER_DAY = 60;     // new ideas a day from everyone not hidden on the dashboard, so the list can't be flooded
// New ideas a day from everyone, the hidden ones too: Hide today gives the day's places back (an idea hidden there doesn't count in
// IDEAS_PER_DAY), and this stops a flood that comes back after each Hide today
export const IDEAS_PER_DAY_ALL = 180;
// Ideas one install can vote on or take its vote back from in a day. A vote taken back stays as a row with ts = -(the day) until the
// next day, so on, off and on again is two changes and no more: one ID turning a vote on and off used to spend the whole of
// IDEAS_VOTE_ROWS for everyone in 19 minutes
export const VOTE_IDEAS_PER_ID_DAY = 30;
export const IDEAS_LIST = 200;       // the most the app is sent
export const IDEAS_FORGET_MAX = 500; // votes one forget request deletes; with more left it answers { more: true } and the app asks again
export const IDEAS_FORGET_ROWS = 2000; // writes a day for Delete my votes (budget row <day>:iforget), apart from Delete my stats'
export const STATES = ['new', 'planned', 'done', 'wont'];
// True: a new idea waits, out of the list, until the dashboard shows it (moderation before, not after). IDs are made up by the sender,
// so anyone could fill the day's ideas with spam or scam links that every app would list at once. False lists them at once.
export const HOLD_NEW = true;
// ideas.hidden: 0 listed, 1 hidden on the dashboard, HELD waiting for the dashboard (a new idea with HOLD_NEW). Only 0 is listed.
export const HELD = 2;

export const IDEAS_DDL = [
  'CREATE TABLE IF NOT EXISTS ideas (n INTEGER PRIMARY KEY, ts INTEGER NOT NULL, t TEXT NOT NULL, norm TEXT NOT NULL, s TEXT NOT NULL DEFAULT \'new\', hidden INTEGER NOT NULL DEFAULT 0, merged INTEGER, k INTEGER NOT NULL DEFAULT 0, author TEXT, app TEXT)',
  'CREATE UNIQUE INDEX IF NOT EXISTS ideas_norm ON ideas (norm)',
  'CREATE INDEX IF NOT EXISTS ideas_ts ON ideas (ts)',
  'CREATE INDEX IF NOT EXISTS ideas_author ON ideas (author)',
  // The public list (visibleIdeas) in its order, only the listed ones: it reads at most IDEAS_LIST rows, never the whole table
  'CREATE INDEX IF NOT EXISTS ideas_list ON ideas (k DESC, n) WHERE hidden = 0 AND merged IS NULL',
  'CREATE TABLE IF NOT EXISTS idea_votes (n INTEGER NOT NULL, voter TEXT NOT NULL, ts INTEGER NOT NULL, PRIMARY KEY (n, voter)) WITHOUT ROWID',
  'CREATE INDEX IF NOT EXISTS idea_votes_voter ON idea_votes (voter)',
];
// The cap inside the database, as the site's (index.js BUDGET_TRIGGERS): requests at the same moment can't all pass on one reading
export const IDEAS_TRIGGERS = [...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_ideas_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.day LIKE '%:ideas' AND NEW.rows > ${IDEAS_ROWS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_ivotes_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.day LIKE '%:ivotes' AND NEW.rows > ${IDEAS_VOTE_ROWS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_iforget_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.day LIKE '%:iforget' AND NEW.rows > ${IDEAS_FORGET_ROWS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`)];

const ID = /^[0-9a-f]{32}$/;
const VERSION = /^\d+\.\d+\.\d+(-[0-9A-Za-z.-]{1,30})?$/;
const MAX_BODY = 4096;

// ------------------------------------------------------------------ the text
// Control characters, zero-width ones and the ones that turn text around (a name could hide in them): the same classes in .NET
const HIDDEN = /[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]/gu;
const EMAIL = /[\p{L}\p{N}._%+-]+@[\p{L}\p{N}-]+(?:\.[\p{L}\p{N}-]+)+/gu;
const URL_ = /\b(?:[a-z][a-z0-9+.-]{1,15}:\/\/|www\.)\S+/gi;
const IPV4 = /\b(?:\d{1,3}\.){3}\d{1,3}(?::\d{1,5})?\b/g;
const IPV6 = /(?<![\w:])(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}(?![\w:])/gi;
// A name with a dot and a known ending: example.com, discord.gg/x, steamcommunity.com/id/x
// (the endings skin scams use most come after the country ones)
const TLD = 'com|net|org|io|gg|me|co|tv|ru|br|pt|es|de|uk|fr|it|pl|tr|cn|ua|info|xyz|app|dev|link|ly|to|cc|biz|online|site|store|shop|club|top|live|pro|eu|us|ca|au|in|jp|kr|nl|se|no|fi|dk|cz|ar|mx|cl|ch|at|be|gl|gd|sh|ws|tk|ml|ga|cf|gq|ai|so|su|kz|by|lt|lv|ee|ro|hu|gr|bg|sk|si|hr|rs'
  + '|lol|vip|icu|win|bet|fun|cfd|sbs|buzz|rest|cyou|skin|skins|gift|gifts|trade|market|monster';
const DOMAIN = new RegExp(`\\b(?:[\\p{L}\\p{N}](?:[\\p{L}\\p{N}-]{0,61}[\\p{L}\\p{N}])?\\.)+(?:${TLD})\\b(?:/\\S*)?`, 'giu');
// The dot written another way: [.] (.) [dot] (dot), or the word dot between spaces (example dot com, 85 dot 24 dot 1 dot 7)
const DOT = String.raw`(?:\s*(?:\[\.\]|\(\.\)|\[dot\]|\(dot\))\s*|\s+dot\s+)`;
const DOMAIN_DOT = new RegExp(String.raw`\b[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?${DOT}(?:${TLD})\b(?:/\S*)?`, 'giu');
// An IPv4 with its dots written another way, or with spaces after them (85. 24. 1. 7)
const IPV4_DOT = new RegExp(String.raw`\b\d{1,3}(?:(?:${DOT}|\.\s+)\d{1,3}){3}\b`, 'gi');
// discord gg/invite, with a space or nothing for the dot
const DISCORD = /\bdiscord\s*\.?\s*gg\s*\/\s*\S+/gi;
// 9 digits or more, with spaces, dashes, commas, slashes or underscores between: a phone number, a Steam ID, a card
const NUMBER = /\+?\d[\d\s().,/_-]{7,}\d/g;

/** An IPv6-looking match that really is one: with "::", or 4 colons or more, or a hex letter (so 10:20:30 stays a time). */
const ipv6 = (m) => m.includes('::') || (m.match(/:/g) || []).length >= 4 || /[a-f]/i.test(m.replace(/:/g, ''));

/**
 * The idea as it is kept and shown: hidden characters out, links, e-mails, IPs and long numbers replaced by [link], [e-mail],
 * [IP] and [number], spaces collapsed, at most IDEA_MAX characters. { t, ok, why, removed }: ok false with why 'short' when what
 * is left has fewer than IDEA_MIN letters and digits, 'long' when the text sent was over twice the limit. The app does the same
 * (src/Core/Ideas.cs Clean) to say it before sending; tests/IdeasTests.cs and test/ideas.test.mjs share their cases.
 */
export function cleanIdea(raw) {
  if (typeof raw !== 'string') return { t: '', ok: false, why: 'short', removed: false };
  if (raw.length > IDEA_MAX * 2) return { t: '', ok: false, why: 'long', removed: false };
  // NFKC, not NFC: full-width digits and dots (７６５６１…, １９２．１６８…, example．com) become the plain ones the patterns know
  let t = raw.normalize('NFKC').replace(HIDDEN, ' ');
  const before = t;
  t = t.replace(EMAIL, ' [e-mail] ')
    .replace(URL_, ' [link] ')
    .replace(IPV4, ' [IP] ')
    .replace(IPV4_DOT, ' [IP] ')
    .replace(IPV6, (m) => (ipv6(m) ? ' [IP] ' : m))
    .replace(DOMAIN, ' [link] ')
    .replace(DOMAIN_DOT, ' [link] ')
    .replace(DISCORD, ' [link] ')
    .replace(NUMBER, (m) => ((m.match(/\d/g) || []).length >= 9 ? ' [number] ' : m));
  const removed = t !== before;
  t = t.replace(/\s+/g, ' ').replace(/ ([.,;:!?)])/g, '$1').trim();
  if (t.length > IDEA_MAX) t = t.slice(0, IDEA_MAX).trimEnd();
  const letters = t.replace(/\[(?:link|e-mail|IP|number)\]/g, '').replace(/[^\p{L}\p{N}]/gu, '').length;
  return letters < IDEA_MIN ? { t, ok: false, why: 'short', removed } : { t, ok: true, why: null, removed };
}

/** The same idea in other words of case, accents and punctuation: the key for duplicates. */
export function normIdea(t) {
  return String(t).normalize('NFKD').replace(/\p{M}/gu, '').toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim();
}

/** The voter kept for an install's ideas ID: 16 bytes of SHA-256, never the ID itself. */
export async function voterOf(id) {
  const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode('pickroute-ideas|' + id)));
  return Array.from(hash.slice(0, 16), (x) => x.toString(16).padStart(2, '0')).join('');
}

// ------------------------------------------------------------------ the tables, the budget, the list kept in the isolate
const ready = new WeakSet();
const noTable = (e) => /no such table/i.test(String(e && e.message));
const overBudget = (e) => /over budget/i.test(String(e && e.message));

/** The tables, indexes and budget triggers, once per database (a no-op where schema.sql or the migration made them). */
export async function ensureIdeas(db) {
  if (ready.has(db)) return;
  await db.prepare('CREATE TABLE IF NOT EXISTS budget (day TEXT PRIMARY KEY, rows INTEGER NOT NULL)').run();
  for (const s of IDEAS_DDL) await db.prepare(s).run();
  try { await db.batch(IDEAS_TRIGGERS.map((s) => db.prepare(s))); } catch { /* the read check below still holds */ }
  ready.add(db);
}

let listMemo = { at: 0, v: null, db: null };
export const LIST_MEMO_MS = 60_000;
export function forgetIdeasMemo() { listMemo = { at: 0, v: null, db: null }; }

const json = (data, status = 200) => new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' } });
const day = (now) => new Date(now).toISOString().slice(0, 10);

/**
 * Writes the statements inside the day's ideas budget, and a vote also inside the votes' share (IDEAS_VOTE_ROWS). cost = rows written,
 * index updates included. A Response when refused.
 */
async function spend(db, now, stmts, cost, { vote = false } = {}) {
  // (a vote keeps the list kept in the isolate: its count can be up to LIST_MEMO_MS late; the voter gets the new count in the answer)
  // and the sum of the day budgets (all.js ALL_ROWS)
  const keys = [[`${day(now)}:ideas`, IDEAS_ROWS], ...(vote ? [[`${day(now)}:ivotes`, IDEAS_VOTE_ROWS]] : []), [allKey(day(now)), ALL_ROWS]];
  cost += 2 * keys.length;   // the budget rows
  for (const [key, cap] of keys) {
    const used = (await db.prepare('SELECT rows FROM budget WHERE day = ?').bind(key).first())?.rows || 0;
    if (used + cost > cap) return json({ error: 'later' }, 429);
  }
  for (const [key] of keys)
    stmts.unshift(db.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(key, cost));
  try { await db.batch(stmts); } catch (e) { if (overBudget(e)) return json({ error: 'later' }, 429); throw e; }
  if (!vote) forgetIdeasMemo();
  return null;
}

/** The visible ideas, most votes first (then the oldest first), at most IDEAS_LIST. */
export async function visibleIdeas(db, now = Date.now()) {
  if (listMemo.db === db && listMemo.v && now - listMemo.at < LIST_MEMO_MS) return listMemo.v;
  let rows = [];
  try {
    rows = (await db.prepare(`SELECT n, t, s, k FROM ideas WHERE hidden = 0 AND merged IS NULL ORDER BY k DESC, n ASC LIMIT ${IDEAS_LIST}`).all()).results ?? [];
  } catch (e) { if (!noTable(e)) throw e; }
  const v = rows.map((r) => ({ n: r.n, t: r.t, s: r.s, k: r.k }));
  listMemo = { at: now, v, db };
  return v;
}

/** The idea a vote goes to: a merged one sends it on to the one it was merged into. Null when there is none. */
async function target(db, n) {
  let row = await db.prepare('SELECT n, s, hidden, merged FROM ideas WHERE n = ?').bind(n).first();
  for (let i = 0; row && row.merged != null && i < 5; i++) row = await db.prepare('SELECT n, s, hidden, merged FROM ideas WHERE n = ?').bind(row.merged).first();
  return row && row.merged == null ? row : null;
}

/** This voter's row for idea <n>: { on, today, back } (on: a vote; today: cast today; back: taken back today). */
async function voteOf(db, n, voter, now) {
  const r = await db.prepare('SELECT ts FROM idea_votes WHERE n = ? AND voter = ?').bind(n, voter).first();
  const start = Date.parse(day(now));
  return { on: !!r && r.ts >= 0, today: !!r && r.ts === start, back: !!r && r.ts === -start };
}

/** Whether idea <n> may take one more new vote today (VOTES_PER_IDEA_DAY). */
async function voteRoom(db, n, now) {
  const c = await db.prepare('SELECT COUNT(*) AS c FROM idea_votes WHERE n = ? AND ts >= ?').bind(n, Date.parse(day(now))).first();
  return (c?.c || 0) < VOTES_PER_IDEA_DAY;
}

// The ideas this voter changed today (a vote cast today, or taken back today), for VOTE_IDEAS_PER_ID_DAY
const TOUCHED = '(SELECT COUNT(*) FROM idea_votes WHERE voter = ? AND ts IN (?, ?))';

// A new vote, written only while the idea has room today and the voter hasn't changed VOTE_IDEAS_PER_ID_DAY ideas today: the checks are
// in the INSERT itself, inside the batch (one transaction), so votes sent at the same moment can't all pass on the same reading (voteRoom
// before it only saves the write when the idea is already full). A vote taken back before today comes back; one taken back today doesn't.
const addVote = (db, n, voter, now) => {
  const start = Date.parse(day(now));
  return db.prepare(`INSERT INTO idea_votes (n, voter, ts) SELECT ?, ?, ? WHERE (SELECT COUNT(*) FROM idea_votes WHERE n = ? AND ts >= ?) < ? AND ${TOUCHED} < ? `
    + 'ON CONFLICT (n, voter) DO UPDATE SET ts = excluded.ts WHERE idea_votes.ts < 0 AND idea_votes.ts <> ?')
    .bind(n, voter, start, n, start, VOTES_PER_IDEA_DAY, voter, start, -start, VOTE_IDEAS_PER_ID_DAY, -start);
};
// Taking a vote back: the row stays, marked with ts = -(today), so it can't be cast again before tomorrow. A vote cast today can always be
// taken back (it changes no other idea); an older one only while the voter has room in VOTE_IDEAS_PER_ID_DAY
const takeBack = (db, n, voter, now) => {
  const start = Date.parse(day(now));
  return db.prepare(`UPDATE idea_votes SET ts = ? WHERE n = ? AND voter = ? AND ts >= 0 AND (ts = ? OR ${TOUCHED} < ?)`)
    .bind(-start, n, voter, start, voter, start, -start, VOTE_IDEAS_PER_ID_DAY);
};
const touchedToday = async (db, voter, now) => {
  const start = Date.parse(day(now));
  return (await db.prepare(`SELECT ${TOUCHED} AS c`).bind(voter, start, -start).first())?.c || 0;
};

// Only votes count (ts >= 0): a vote taken back today is a row with a negative ts
const recount = (db, n) => db.prepare('UPDATE ideas SET k = (SELECT COUNT(*) FROM idea_votes WHERE n = ? AND ts >= 0) WHERE n = ?').bind(n, n);

/** The JSON body of an app request, or a Response: { v: 1, id, app } at least. */
async function appBody(request) {
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return json({ error: 'json only' }, 415);
  if (Number(request.headers.get('content-length') || 0) > MAX_BODY) return json({ error: 'too big' }, 413);
  let b;
  try {
    const text = await readCapped(request, MAX_BODY);
    if (text === null) return json({ error: 'too big' }, 413);
    b = JSON.parse(text);
  } catch { return json({ error: 'bad json' }, 400); }
  if (!b || typeof b !== 'object' || Array.isArray(b) || b.v !== 1 || typeof b.id !== 'string' || typeof b.app !== 'string' || !ID.test(b.id) || !VERSION.test(b.app)) return json({ error: 'bad' }, 400);
  return b;
}

// ------------------------------------------------------------------ the app's requests
async function submit(request, env, now) {
  const b = await appBody(request);
  if (b instanceof Response) return b;
  const c = cleanIdea(b.t);
  if (!c.ok) return json({ error: c.why }, 400);
  const db = env.DB;
  await ensureIdeas(db);
  const voter = await voterOf(b.id);
  const norm = normIdea(c.t);
  const same = await db.prepare('SELECT n FROM ideas WHERE norm = ?').bind(norm).first();
  if (same) {
    // The same idea again is a vote for it (or for the one it was merged into)
    const to = await target(db, same.n);
    // One waiting for the dashboard takes the vote too, and says so; one hidden there is closed
    if (!to || (to.hidden && to.hidden !== HELD)) return json({ error: 'closed' }, 409);
    const mine = await voteOf(db, to.n, voter, now);
    if (!mine.on && ['new', 'planned'].includes(to.s)) {
      // A vote taken back today can't be cast again before tomorrow (as /vote says): the answer says so instead of a dup the app would
      // read as a vote
      if (mine.back) return json({ error: 'later' }, 429);
      if (!await voteRoom(db, to.n, now) || await touchedToday(db, voter, now) >= VOTE_IDEAS_PER_ID_DAY) return json({ error: 'later' }, 429);
      const refused = await spend(db, now, [addVote(db, to.n, voter, now), recount(db, to.n)], 4, { vote: true });
      if (refused) return refused;
      // The INSERT checks the caps again; one reached in between wrote nothing, and that is no vote either
      if (!(await voteOf(db, to.n, voter, now)).on) return json({ error: 'later' }, 429);
    }
    const k = (await db.prepare('SELECT k FROM ideas WHERE n = ?').bind(to.n).first())?.k ?? 0;
    return json({ n: to.n, dup: true, k, s: to.s, ...(to.hidden === HELD ? { held: true } : {}) });
  }
  const start = Date.parse(day(now));
  const mine = await db.prepare('SELECT COUNT(*) AS c FROM ideas WHERE author = ? AND ts >= ?').bind(voter, start).first();
  if ((mine?.c || 0) >= IDEAS_PER_ID) return json({ error: 'limit' }, 429);
  // Ideas hidden on the dashboard (Hide today) give their places back; IDEAS_PER_DAY_ALL counts them all
  const all = await db.prepare('SELECT COUNT(*) AS c, SUM(hidden <> 1) AS shown FROM ideas WHERE ts >= ?').bind(start).first();
  if ((all?.shown || 0) >= IDEAS_PER_DAY || (all?.c || 0) >= IDEAS_PER_DAY_ALL) return json({ error: 'full' }, 429);
  const v = await appVersion(db, b.app, now);
  const app = v === OTHER_VERSION ? v : v.split('-')[0];
  // The two caps again inside the INSERT (one transaction with the budget), so ideas sent at the same moment can't all pass on the
  // same reading above; nothing written means a cap was reached in between
  const ins = db.prepare('INSERT INTO ideas (ts, t, norm, s, hidden, k, author, app) SELECT ?, ?, ?, \'new\', ?, 1, ?, ? '
    + 'WHERE (SELECT COUNT(*) FROM ideas WHERE author = ? AND ts >= ?) < ? AND (SELECT COUNT(*) FROM ideas WHERE ts >= ? AND hidden <> 1) < ? '
    + 'AND (SELECT COUNT(*) FROM ideas WHERE ts >= ?) < ?')
    .bind(start, c.t, norm, HOLD_NEW ? HELD : 0, voter, app, voter, start, IDEAS_PER_ID, start, IDEAS_PER_DAY, start, IDEAS_PER_DAY_ALL);
  const vote = db.prepare('INSERT OR IGNORE INTO idea_votes (n, voter, ts) SELECT n, ?, ? FROM ideas WHERE norm = ?').bind(voter, start, norm);
  let refused;
  try { refused = await spend(db, now, [ins, vote], 9); } catch (e) {
    if (/unique/i.test(String(e && e.message))) return json({ error: 'later' }, 429);   // the same text at the same moment
    throw e;
  }
  if (refused) return refused;
  const row = await db.prepare('SELECT n, k, s, hidden FROM ideas WHERE norm = ?').bind(norm).first();
  if (!row) return json({ error: 'limit' }, 429);
  return json({ n: row.n, dup: false, k: row.k, s: row.s, held: !!row.hidden, t: c.t, removed: c.removed }, 201);
}

async function vote(request, env, now) {
  const b = await appBody(request);
  if (b instanceof Response) return b;
  if (!Number.isInteger(b.n) || b.n < 1 || typeof b.on !== 'boolean') return json({ error: 'bad' }, 400);
  const db = env.DB;
  await ensureIdeas(db);
  const to = await target(db, b.n);
  if (!to || to.hidden) return json({ error: 'gone' }, 404);
  if (!['new', 'planned'].includes(to.s)) return json({ error: 'closed', s: to.s }, 409);
  const voter = await voterOf(b.id);
  const mine = await voteOf(db, to.n, voter, now);
  if (mine.on !== b.on) {
    // Taken back today: no more changes on this idea before tomorrow. Over the ideas one ID may change in a day, the same
    // (a vote cast today can always be taken back)
    if (b.on && mine.back) return json({ error: 'later' }, 429);
    if (!(!b.on && mine.today) && await touchedToday(db, voter, now) >= VOTE_IDEAS_PER_ID_DAY) return json({ error: 'later' }, 429);
    if (b.on && !await voteRoom(db, to.n, now)) return json({ error: 'later' }, 429);
    const change = b.on ? addVote(db, to.n, voter, now) : takeBack(db, to.n, voter, now);
    const refused = await spend(db, now, [change, recount(db, to.n)], 4, { vote: true });
    if (refused) return refused;
  }
  const k = (await db.prepare('SELECT k FROM ideas WHERE n = ?').bind(to.n).first())?.k ?? 0;
  return json({ n: to.n, k, on: b.on });
}

/** Delete my votes: this ID's votes go (the counts follow) and its ideas no longer say who wrote them. The text stays. */
async function forget(request, env, now) {
  const b = await appBody(request);
  if (b instanceof Response) return b;
  const db = env.DB;
  await ensureIdeas(db);
  const voter = await voterOf(b.id);
  // One batch a request; one more row read says whether some are left, and then the answer is 200 { more: true } and the app asks
  // again before it forgets its ID (with the ID gone, the votes left could never be deleted)
  const found = ((await db.prepare(`SELECT n FROM idea_votes WHERE voter = ? LIMIT ${IDEAS_FORGET_MAX + 1}`).bind(voter).all()).results ?? []).map((r) => r.n);
  const more = found.length > IDEAS_FORGET_MAX;
  const votes = found.slice(0, IDEAS_FORGET_MAX);
  const authored = await db.prepare('SELECT COUNT(*) AS c FROM ideas WHERE author = ?').bind(voter).first();
  if (!votes.length && !(authored?.c)) return new Response(null, { status: 204 });
  const stmts = votes.map((n) => db.prepare('DELETE FROM idea_votes WHERE n = ? AND voter = ?').bind(n, voter));
  stmts.push(...votes.map((n) => recount(db, n)));
  stmts.push(db.prepare('UPDATE ideas SET author = NULL WHERE author = ?').bind(voter));
  // Its own budget row, <day>:iforget (IDEAS_FORGET_ROWS): neither a flood of ideas nor one of Delete my votes can stop Delete my
  // stats (index.js FORGET_ROWS, <day>:forget), and the other way round
  const key = `${day(now)}:iforget`, cost = 3 * votes.length + 2 * (authored?.c || 0) + 2;
  const used = (await db.prepare('SELECT rows FROM budget WHERE day = ?').bind(key).first())?.rows || 0;
  if (used + cost > IDEAS_FORGET_ROWS) return json({ error: 'later' }, 429);
  stmts.unshift(db.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(key, cost));
  try { await db.batch(stmts); } catch (e) { if (overBudget(e)) return json({ error: 'later' }, 429); throw e; }
  forgetIdeasMemo();
  return more ? json({ more: true }) : new Response(null, { status: 204 });
}

export const IDEAS_PATHS = ['/v1/ideas', '/v1/ideas/vote', '/v1/ideas/forget'];

/** The app's ideas requests (index.js has checked the per-IP limit). */
export async function ideasRoute(request, env, url, now = Date.now()) {
  if (url.pathname === '/v1/ideas' && (request.method === 'GET' || request.method === 'HEAD')) {
    if ([...url.searchParams.keys()].length) return json({ error: 'bad' }, 400);
    const ideas = await visibleIdeas(env.DB, now);
    return request.method === 'HEAD' ? new Response(null, { headers: { 'cache-control': 'no-store' } }) : json({ v: 1, ideas, min: IDEA_MIN, max: IDEA_MAX });
  }
  if (request.method !== 'POST') return new Response('GET or POST', { status: 405, headers: { allow: 'GET, POST' } });
  if (url.pathname === '/v1/ideas') return submit(request, env, now);
  if (url.pathname === '/v1/ideas/vote') return vote(request, env, now);
  return forget(request, env, now);
}

// ------------------------------------------------------------------ the dashboard (dashboard.js /api/ideas, behind Access)
/** Every idea, the hidden and merged ones too, for the dashboard: with its votes of the last 7 days. No voter or author goes out. */
export async function allIdeas(db, now = Date.now()) {
  await ensureIdeas(db);
  const week = now - 7 * 864e5, start = Date.parse(day(now));
  const rows = (await db.prepare('SELECT i.n, i.ts, i.t, i.s, i.hidden, i.merged, i.k, i.app, (SELECT COUNT(*) FROM idea_votes v WHERE v.n = i.n AND v.ts >= ?) AS k7 '
    + 'FROM ideas i ORDER BY i.k DESC, i.n ASC LIMIT 2000').bind(week).all()).results ?? [];
  const used = (await db.prepare('SELECT rows FROM budget WHERE day = ?').bind(`${day(now)}:ideas`).first())?.rows || 0;
  return {
    ideas: rows.map((r) => ({ n: r.n, ts: r.ts, t: r.t, s: r.s, hidden: !!r.hidden, held: r.hidden === HELD, merged: r.merged, k: r.k, k7: r.k7, app: r.app })),
    today: { added: rows.filter((r) => r.ts >= start).length, held: rows.filter((r) => r.hidden === HELD).length, budget: used, cap: IDEAS_ROWS, perDay: IDEAS_PER_DAY },
    states: STATES, hold: HOLD_NEW,
  };
}

/**
 * One moderation step: { op: 'state', n, s } | { op: 'hide', n, on } | { op: 'merge', n, into } | { op: 'edit', n, t } | { op: 'hide-today' }.
 * Merging moves the votes to the other idea (one per voter) and hides this one; it can't be undone. Hide with on false lists an idea
 * (one waiting too). hide-today hides every idea sent today (UTC) at once, listed or waiting: the answer to a flood of spam.
 * Returns null or { error, status }.
 */
export async function moderate(db, b, now = Date.now()) {
  await ensureIdeas(db);
  if (b && typeof b === 'object' && b.op === 'hide-today') {
    await db.prepare('UPDATE ideas SET hidden = 1 WHERE ts >= ? AND hidden <> 1').bind(Date.parse(day(now))).run();
    forgetIdeasMemo();
    return null;
  }
  if (!b || typeof b !== 'object' || !Number.isInteger(b.n)) return { error: 'bad', status: 400 };
  const row = await db.prepare('SELECT n, merged FROM ideas WHERE n = ?').bind(b.n).first();
  if (!row) return { error: 'no such idea', status: 404 };
  const stmts = [];
  if (b.op === 'state') {
    if (!STATES.includes(b.s)) return { error: 'bad state', status: 400 };
    stmts.push(db.prepare('UPDATE ideas SET s = ? WHERE n = ?').bind(b.s, b.n));
  } else if (b.op === 'hide') {
    if (typeof b.on !== 'boolean') return { error: 'bad', status: 400 };
    if (!b.on && row.merged != null) return { error: 'merged ideas stay hidden', status: 409 };
    stmts.push(db.prepare('UPDATE ideas SET hidden = ? WHERE n = ?').bind(b.on ? 1 : 0, b.n));
  } else if (b.op === 'merge') {
    if (!Number.isInteger(b.into) || b.into === b.n) return { error: 'bad', status: 400 };
    if (row.merged != null) return { error: 'already merged', status: 409 };
    const into = await target(db, b.into);
    if (!into || into.n === b.n) return { error: 'no such idea to merge into', status: 404 };
    // Only votes move (a vote taken back today stays behind); a vote replaces the other idea's taken-back row
    stmts.push(db.prepare('INSERT INTO idea_votes (n, voter, ts) SELECT ?, voter, ts FROM idea_votes WHERE n = ? AND ts >= 0 '
      + 'ON CONFLICT (n, voter) DO UPDATE SET ts = excluded.ts WHERE idea_votes.ts < 0').bind(into.n, b.n));
    stmts.push(db.prepare('DELETE FROM idea_votes WHERE n = ?').bind(b.n));
    stmts.push(db.prepare('UPDATE ideas SET merged = ?, hidden = 1, k = 0 WHERE n = ?').bind(into.n, b.n));
    // Ideas merged into this one before follow it
    stmts.push(db.prepare('UPDATE ideas SET merged = ? WHERE merged = ?').bind(into.n, b.n));
    stmts.push(recount(db, into.n));
  } else if (b.op === 'edit') {
    const c = cleanIdea(b.t);
    if (!c.ok) return { error: c.why, status: 400 };
    const norm = normIdea(c.t);
    const other = await db.prepare('SELECT n FROM ideas WHERE norm = ? AND n <> ?').bind(norm, b.n).first();
    if (other) return { error: `the same as idea ${other.n}: merge them instead`, status: 409 };
    stmts.push(db.prepare('UPDATE ideas SET t = ?, norm = ? WHERE n = ?').bind(c.t, norm, b.n));
  } else return { error: 'bad op', status: 400 };
  await db.batch(stmts);
  forgetIdeasMemo();
  return null;
}
