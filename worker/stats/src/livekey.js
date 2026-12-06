// 1.2.0: the live table (POST /v1/live, every 15 minutes while the app is open, every 5 from a 1.1 app) never holds the install ID. "Who has the app open
// now" needs each signal's time to the minute, and Cloudflare sees each request's IP and time: with the install ID next to that time,
// the IP would be put on the ID. So a live row is keyed by an HMAC-SHA-256 of the ID with a secret only the two Workers have
// (LIVE_SALT, set with `wrangler secret put LIVE_SALT` on both, never in the repo or the database). The same install gets the same
// key, so its row is still written over and Delete my stats still finds it, but a copy of the database can't tell which install
// ID a live row belongs to. Without the secret the stats Worker keeps no live signal at all (it answers 204 and writes nothing).
const enc = new TextEncoder();
let memo = { secret: null, key: null };

async function hmac(secret) {
  if (memo.secret !== secret) memo = { secret, key: await crypto.subtle.importKey('raw', enc.encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']) };
  return memo.key;
}

/** The live row's key for an install ID (32 hex characters, like an ID), or null with no secret. */
export async function liveKey(secret, id) {
  if (typeof secret !== 'string' || secret.length === 0 || typeof id !== 'string') return null;
  const sig = new Uint8Array(await crypto.subtle.sign('HMAC', await hmac(secret), enc.encode('live|' + id)));
  return [...sig.slice(0, 16)].map((b) => b.toString(16).padStart(2, '0')).join('');
}

/** The keys of several IDs (the developer's own PCs, EXCLUDE_IDS), none with no secret. */
export async function liveKeys(secret, ids = []) {
  if (typeof secret !== 'string' || secret.length === 0) return [];
  return Promise.all(ids.map((id) => liveKey(secret, id)));
}

/** The live table as 1.2.0 has it: the key in id, and real (1 once a report of the install showed a minute, an account or a click). */
export const LIVE_DDL = [
  'CREATE TABLE IF NOT EXISTS live (id TEXT PRIMARY KEY, ts INTEGER NOT NULL, app TEXT NOT NULL, mode TEXT, link TEXT, screen TEXT, cs2 INTEGER, prot INTEGER, tray INTEGER, dev INTEGER NOT NULL DEFAULT 0, real INTEGER NOT NULL DEFAULT 0)',
  'CREATE INDEX IF NOT EXISTS live_ts ON live (ts)',
];

/** A database whose live table is from before 1.2.0 (install IDs in it, no real column). */
export const oldLive = (e) => /no such column: real|has no column named real/i.test(String(e && e.message));

const ready = new WeakSet();
/**
 * Once per database in this isolate: the live table as above. One from before 1.2.0 is dropped and made again: it held install IDs
 * next to the exact time, and it only says who is open now, so it fills again within 15 minutes (migrations/0009 does the same).
 */
export async function liveReady(db, again = false) {
  if (ready.has(db) && !again) return;
  try { await db.prepare('SELECT real FROM live LIMIT 0').all(); } catch (e) {
    if (oldLive(e)) await db.prepare('DROP TABLE IF EXISTS live').run();
    else if (!/no such table/i.test(String(e && e.message))) throw e;
    for (const s of LIVE_DDL) await db.prepare(s).run();
  }
  ready.add(db);
}

/**
 * What /api/live, the brief and the dashboard page say when the dashboard Worker has no LIVE_SALT: the stats Worker without it keeps
 * no live signal (it answers 204 and writes nothing), so Agora would only look empty. Said instead of a 0 that means nothing.
 */
export const LIVE_OFF = 'Live off: LIVE_SALT missing';
/** LIVE_OFF when this Worker has no secret, else null. */
export const liveOff = (env) => (typeof env?.LIVE_SALT === 'string' && env.LIVE_SALT.length > 0 ? null : LIVE_OFF);
