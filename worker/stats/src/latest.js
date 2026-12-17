// 1.1.0: the app's daily update check, GET /v1/latest?ch=stable|test on the stats Worker (index.js). The Worker answers
// with the newest tags only ({"stable":"v1.1.0","test":"v1.2.0-beta.1"}); the app checks them and makes the GitHub links itself, and the
// download, its SHA-256 and its signature are the same as before. It also counts the requests: one row per UTC day and channel, a
// number and nothing else (no IP, no country, no version, nothing per request). Above the per-IP limit (RL_LATEST) it still answers
// but doesn't count. Docs: README > Telemetry > Update check and docs/TELEMETRY.md.
//
// The tags never come from GitHub during a request: the dashboard Worker's cron (every 10 minutes, dashboard.js scheduled) reads the
// releases with its token and writes them to release_tags; this file reads that row, kept in the isolate for a few minutes.

// The same order as api.js compareVersions (SemVer: a release beats its pre-releases), here so the stats Worker doesn't load api.js
export function compareVersions(a, b) {
  const parse = (v) => { const [main, pre] = String(v).split('+')[0].split(/-(.*)/); return { main: main.split('.').map(Number), pre: pre ? pre.split('.') : null }; };
  const x = parse(a), y = parse(b);
  for (let i = 0; i < 3; i++) if ((x.main[i] || 0) !== (y.main[i] || 0)) return (x.main[i] || 0) - (y.main[i] || 0);
  if (!x.pre || !y.pre) return (x.pre ? -1 : 0) - (y.pre ? -1 : 0);
  for (let i = 0; i < Math.max(x.pre.length, y.pre.length); i++) {
    const p = x.pre[i], q = y.pre[i];
    if (p === undefined || q === undefined) return p === undefined ? -1 : 1;
    const np = /^\d+$/.test(p), nq = /^\d+$/.test(q);
    if (np && nq && Number(p) !== Number(q)) return Number(p) - Number(q);
    if (np !== nq) return np ? -1 : 1;
    if (!np && p !== q) return p < q ? -1 : 1;
  }
  return 0;
}

export const CHANNELS = ['stable', 'test'];
// The most one day and channel can count: the database's writes stay bounded whatever is sent (one write a request below it, none
// above). 3,000 a channel a day (each install asks once a day), so 6,000 writes at most, inside the sum of every day cap that keeps
// D1 under its free 100,000 (index.js ALL_ROWS). The dashboard says when a day reached it: then raise it with that sum done again.
export const LATEST_CAP = 3000;
// Tags older than this are not given out (the cron stopped): the app then asks GitHub itself, uncounted
export const TAGS_MAX_AGE = 2 * 864e5;
export const UPDATE_CHECKS_DDL = 'CREATE TABLE IF NOT EXISTS update_checks (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID';
export const RELEASE_TAGS_DDL = 'CREATE TABLE IF NOT EXISTS release_tags (ch TEXT PRIMARY KEY, tag TEXT, at INTEGER NOT NULL) WITHOUT ROWID';

const TAG = /^v?\d{1,6}\.\d{1,6}\.\d{1,6}(-[0-9A-Za-z.-]{1,30})?$/;
// The exe the app downloads from a tag (Updater.FromTag: the links of releases/latest), with its .sha256 and its signature. From 1.1.0 a
// release carries only Pickroute.exe (plan V); 1.0.1 had both names
const EXE = 'Pickroute.exe';
const bare = (t) => String(t).replace(/^v/, '');

/**
 * The newest stable and test tags of GitHub's /releases answer, as the app picks them (Updater.PickLatest): no drafts, a tag that is a
 * version, pre-releases are the test channel; only a release the app can install (the exe with its .sha256 and .sha256.sig).
 */
export function pickTags(releases) {
  const best = { stable: null, test: null };
  for (const r of Array.isArray(releases) ? releases : []) {
    if (!r || r.draft || typeof r.tag_name !== 'string' || !TAG.test(r.tag_name)) continue;
    const names = new Set((Array.isArray(r.assets) ? r.assets : []).map((a) => a && a.name));
    if (![EXE, `${EXE}.sha256`, `${EXE}.sha256.sig`].every((n) => names.has(n))) continue;
    const ch = r.prerelease ? 'test' : 'stable';
    if (!best[ch] || compareVersions(bare(r.tag_name), bare(best[ch])) > 0) best[ch] = r.tag_name;
  }
  return best;
}

/** The cron's step: GitHub's releases (with the token when there is one) into release_tags. False when GitHub didn't answer or has no stable tag. */
export async function refreshTags(db, env, fetchFn, now, repo, onList = null) {
  const token = String(env.GITHUB_TOKEN || '').trim();
  const headers = { accept: 'application/vnd.github+json', 'user-agent': 'cs2ipc-stats-dashboard', 'x-github-api-version': '2022-11-28' };
  const get = async (auth) => { const r = await fetchFn(`https://api.github.com/repos/${repo}/releases?per_page=50`, { headers: auth ? { authorization: `Bearer ${token}`, ...headers } : headers }); return r.ok ? r.json() : null; };
  let list = token ? await get(true).catch(() => null) : null;
  if (!Array.isArray(list)) list = await get(false).catch(() => null);
  if (!Array.isArray(list)) return false;
  // 16 Dec. (totals.js keepReleaseDays): the same list gives the release days the record at once leaves out; on its own
  if (onList) await Promise.resolve().then(() => onList(list)).catch(() => {});
  const t = pickTags(list);
  if (!t.stable) return false;
  await db.prepare(RELEASE_TAGS_DDL).run();
  await db.batch(CHANNELS.map((ch) => db.prepare('INSERT INTO release_tags (ch, tag, at) VALUES (?, ?, ?) ON CONFLICT (ch) DO UPDATE SET tag = excluded.tag, at = excluded.at').bind(ch, t[ch], now)));
  return true;
}

// The tags as read last, in this isolate (one D1 read every few minutes, not one a request)
let memo = { at: 0, v: null };
export const TAGS_MEMO_MS = 5 * 60_000;
export function forgetTagsMemo() { memo = { at: 0, v: null }; }

/** { stable, test } from release_tags, or null when there is none or it is older than TAGS_MAX_AGE. */
export async function readTags(db, now) {
  // No tags yet is kept too, so an empty table isn't read on every request
  if (memo.at && now - memo.at < TAGS_MEMO_MS) return fresh(memo.v, now);
  let rows = [];
  try { rows = (await db.prepare('SELECT ch, tag, at FROM release_tags').all()).results ?? []; } catch (e) { if (!/no such table/i.test(String(e && e.message))) throw e; }
  const s = rows.find((r) => r.ch === 'stable');
  const v = s && s.tag ? { stable: s.tag, test: rows.find((r) => r.ch === 'test')?.tag ?? null, at: s.at } : null;
  memo = { at: now, v };
  return fresh(v, now);
}
const fresh = (v, now) => (v && now - v.at <= TAGS_MAX_AGE && TAG.test(v.stable) && (v.test == null || TAG.test(v.test)) ? { stable: v.stable, test: v.test } : null);

/** One more request for (UTC day, channel), in one statement (atomic), and nothing past LATEST_CAP. */
export async function countCheck(db, day, ch) {
  const sql = `INSERT INTO update_checks (day, ch, n) VALUES (?, ?, 1) ON CONFLICT (day, ch) DO UPDATE SET n = n + 1 WHERE n < ${LATEST_CAP}`;
  try { await db.prepare(sql).bind(day, ch).run(); } catch (e) {
    if (!/no such table/i.test(String(e && e.message))) throw e;
    await db.prepare(UPDATE_CHECKS_DDL).run();
    await db.prepare(sql).bind(day, ch).run();
  }
}

/**
 * GET /v1/latest?ch=stable|test. Only that one query parameter; anything else is refused. 503 without tags (the app asks GitHub,
 * uncounted). <counted> false when the sender's IP is over its limit: the answer is the same, the count isn't added to.
 */
export async function latest(url, env, { now = Date.now(), counted = true } = {}) {
  const ch = url.searchParams.get('ch');
  if ([...url.searchParams.keys()].length !== 1 || !CHANNELS.includes(ch)) return new Response('bad', { status: 400 });
  const tags = await readTags(env.DB, now);
  if (!tags) return new Response('later', { status: 503, headers: { 'retry-after': '3600', 'cache-control': 'no-store' } });
  if (counted) await countCheck(env.DB, new Date(now).toISOString().slice(0, 10), ch).catch(() => {});
  return new Response(JSON.stringify(tags), { headers: { 'content-type': 'application/json', 'cache-control': 'no-store' } });
}

/** For the dashboard: the requests per UTC day and channel from <from> on (no ID, nothing per request). Null when the table isn't there yet. */
export async function readChecks(db, from, until = null) {
  try {
    return (await db.prepare(`SELECT day, ch, n FROM update_checks WHERE day >= ?${until ? ' AND day <= ?' : ''} ORDER BY day`).bind(...(until ? [from, until] : [from])).all()).results ?? [];
  } catch (e) { if (/no such table/i.test(String(e && e.message))) return null; throw e; }
}

// ------------------------------------------------------------ 1.2.0: how many apps are open now
// GET /v1/open?ch=stable|test, from an open app every 30 minutes (one when it opens), with the update check and its count both on
// (Updater.OpenUrl in the app). The Worker adds 1 to the 30-minute UTC window and channel it arrives in: a number, nothing else (no IP,
// no country, no version, no ID). As every open app sends one a window on average, a whole window's number is about the apps that were
// open in it. Answered with 204 and nothing in it; above the per-IP limit (RL_LATEST, the same as /v1/latest) it answers the same, uncounted.
export const OPEN_WINDOW_MS = 30 * 60_000;
// The most one window and channel can count: 50 × 48 windows × 2 channels = 4,800 writes a day at most (one a request below it, none
// above), inside the sum of every day cap (index.js ALL_ROWS). The dashboard says when a window reached it: then it is time to raise it,
// with that sum done again.
export const OPEN_CAP = 50;
// The header the app sends with each signal (Updater.OpenHeader). A web page can't add it to a request to another site without a
// preflight this Worker never allows, and a browser sends Origin or Sec-Fetch-* anyway: so no page can make its visitors count.
export const OPEN_HEADER = 'x-pickroute-open';
/** The signal came from the app: its header, and nothing a browser adds. Anything else is answered the same and not counted. */
export const openFromApp = (request) => {
  const h = request.headers;
  return h.get(OPEN_HEADER) === '1' && !h.has('origin') && ![...h.keys()].some((k) => k.startsWith('sec-fetch-'));
};
// Windows older than this are deleted by the dashboard Worker's daily cron (dashboard.js prune)
export const OPEN_KEEP_DAYS = 90;
export const OPEN_WINDOWS_DDL = 'CREATE TABLE IF NOT EXISTS open_windows (at INTEGER NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (at, ch)) WITHOUT ROWID';

/** The start (ms, UTC) of the 30-minute window <now> is in. */
export const windowOf = (now) => Math.floor(now / OPEN_WINDOW_MS) * OPEN_WINDOW_MS;

/** One more open app in (window, channel), in one statement (atomic), and nothing past OPEN_CAP. */
export async function countOpen(db, at, ch) {
  const sql = `INSERT INTO open_windows (at, ch, n) VALUES (?, ?, 1) ON CONFLICT (at, ch) DO UPDATE SET n = n + 1 WHERE n < ${OPEN_CAP}`;
  try { await db.prepare(sql).bind(at, ch).run(); } catch (e) {
    if (!/no such table/i.test(String(e && e.message))) throw e;
    await db.prepare(OPEN_WINDOWS_DDL).run();
    await db.prepare(sql).bind(at, ch).run();
  }
}

/** GET /v1/open?ch=stable|test. Only that one query parameter; anything else is refused. 204 whether it was counted or not. */
export async function open(url, env, { now = Date.now(), counted = true } = {}) {
  const ch = url.searchParams.get('ch');
  if ([...url.searchParams.keys()].length !== 1 || !CHANNELS.includes(ch)) return new Response('bad', { status: 400 });
  if (counted) await countOpen(env.DB, windowOf(now), ch).catch(() => {});
  return new Response(null, { status: 204, headers: { 'cache-control': 'no-store' } });
}

/** For the dashboard: the windows from <from> (ms) on, before <until> (ms) when given. Null when the table isn't there yet. */
export async function readOpen(db, from, until = null) {
  try {
    return (await db.prepare(`SELECT at, ch, n FROM open_windows WHERE at >= ?${until != null ? ' AND at < ?' : ''} ORDER BY at`).bind(...(until != null ? [from, until] : [from])).all()).results ?? [];
  } catch (e) { if (/no such table/i.test(String(e && e.message))) return null; throw e; }
}

/** The daily cleanup: windows older than OPEN_KEEP_DAYS. The number deleted (0 without the table). */
export async function pruneOpen(db, now) {
  try { return Number((await db.prepare('DELETE FROM open_windows WHERE at < ?').bind(now - OPEN_KEEP_DAYS * 864e5).run())?.meta?.changes ?? 0); }
  catch (e) { if (/no such table/i.test(String(e && e.message))) return 0; throw e; }
}

// ------------------------------------------------------------ 1.2.3: how many new installs get the app running
// GET /v1/first?ch=stable|test, once from a new install's first start, whatever its answer to the usage stats, under the same switches
// as /v1/open (Updater.FirstUrl in the app) and with the same header. The Worker adds 1 to the UTC day and channel it arrives in: a
// number, nothing else (no IP, no country, no version, no ID). Answered with 204 and nothing in it; above the per-IP limit (RL_OPEN, shared
// with /v1/open) it answers the same, uncounted.
// The most one day and channel can count: 100 × 2 channels = 200 writes a day at most (one a request below it, none above), outside the
// sum of the day budgets (all.js ALL_ROWS) and added to it in test/orcamentos.test.mjs. Then raise it with that sum done again.
export const FIRST_CAP = 100;
// Days older than this are deleted by the dashboard Worker's daily cron (dashboard.js prune); only counts are in them
export const FIRST_KEEP_DAYS = 400;
export const FIRST_DAYS_DDL = 'CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID';

/** One more first start in (day, channel), in one statement (atomic), and nothing past FIRST_CAP. */
export async function countFirst(db, day, ch) {
  const sql = `INSERT INTO first_days (day, ch, n) VALUES (?, ?, 1) ON CONFLICT (day, ch) DO UPDATE SET n = n + 1 WHERE n < ${FIRST_CAP}`;
  try { await db.prepare(sql).bind(day, ch).run(); } catch (e) {
    if (!/no such table/i.test(String(e && e.message))) throw e;
    await db.prepare(FIRST_DAYS_DDL).run();
    await db.prepare(sql).bind(day, ch).run();
  }
}

/**
 * GET /v1/first?ch=stable|test. Only that one query parameter; anything else is refused. 204 when counted, and also when it isn't on
 * purpose (over FIRST_CAP, over the per-IP limit, not from the app). 503 when the database couldn't count it: the app sends it again at
 * its next start, as it is sent only once.
 */
export async function first(url, env, { now = Date.now(), counted = true } = {}) {
  const ch = url.searchParams.get('ch');
  if ([...url.searchParams.keys()].length !== 1 || !CHANNELS.includes(ch)) return new Response('bad', { status: 400 });
  if (counted) {
    try { await countFirst(env.DB, new Date(now).toISOString().slice(0, 10), ch); }
    catch { return new Response('later', { status: 503, headers: { 'retry-after': '3600', 'cache-control': 'no-store' } }); }
  }
  return new Response(null, { status: 204, headers: { 'cache-control': 'no-store' } });
}

/** For the dashboard: the first starts per UTC day and channel from <fromDay> on (through <untilDay> when given). Null when the table isn't there yet. */
export async function readFirst(db, fromDay, untilDay = null) {
  try {
    return (await db.prepare(`SELECT day, ch, n FROM first_days WHERE day >= ?${untilDay ? ' AND day <= ?' : ''} ORDER BY day`).bind(...(untilDay ? [fromDay, untilDay] : [fromDay])).all()).results ?? [];
  } catch (e) { if (/no such table/i.test(String(e && e.message))) return null; throw e; }
}

/** The daily cleanup: days older than FIRST_KEEP_DAYS. The number deleted (0 without the table). */
export async function pruneFirst(db, now) {
  try { return Number((await db.prepare('DELETE FROM first_days WHERE day < ?').bind(new Date(now - FIRST_KEEP_DAYS * 864e5).toISOString().slice(0, 10)).run())?.meta?.changes ?? 0); }
  catch (e) { if (/no such table/i.test(String(e && e.message))) return 0; throw e; }
}
