// 1.1.0 (package U): the app's daily update check, GET /v1/latest?ch=stable|test on the stats Worker (index.js). The Worker answers
// with the newest tags only ({"stable":"v1.1.0","test":"v1.2.0-beta.1"}); the app checks them and makes the GitHub links itself, and the
// download, its SHA-256 and its signature are the same as before. It also counts the requests: one row per UTC day and channel, a
// number and nothing else (no IP, no country, no version, nothing per request). Above the per-IP limit (RL_LATEST) it still answers
// but doesn't count. Docs: README > Telemetry > Update check and docs/TELEMETRY.md.
//
// The tags never come from GitHub during a request: the dashboard Worker's cron (every 10 minutes, dashboard.js scheduled) reads the
// releases with its token and writes them to release_tags; this file reads that row, kept in the isolate for a few minutes.

// The same order as api.js compareVersions (SemVer: a release beats its pre-releases), here so the stats Worker doesn't load api.js
function compareVersions(a, b) {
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
// above). 10,000 a channel a day, so 20,000 writes at most next to the reports' 40,000, the live 12,000 and the site's 20,000
// (under D1's free 100,000). The owner's page says when a day reached it.
export const LATEST_CAP = 10000;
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
export async function refreshTags(db, env, fetchFn, now, repo) {
  const token = String(env.GITHUB_TOKEN || '').trim();
  const headers = { accept: 'application/vnd.github+json', 'user-agent': 'cs2ipc-stats-dashboard', 'x-github-api-version': '2022-11-28' };
  const get = async (auth) => { const r = await fetchFn(`https://api.github.com/repos/${repo}/releases?per_page=50`, { headers: auth ? { authorization: `Bearer ${token}`, ...headers } : headers }); return r.ok ? r.json() : null; };
  let list = token ? await get(true).catch(() => null) : null;
  if (!Array.isArray(list)) list = await get(false).catch(() => null);
  if (!Array.isArray(list)) return false;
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
  // audit 28 Nov. (D13): no tags yet is kept too, so an empty table isn't read on every request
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

/** The owner's page: the requests per UTC day and channel from <from> on (no ID, nothing per request). Null when the table isn't there yet. */
export async function readChecks(db, from, until = null) {
  try {
    return (await db.prepare(`SELECT day, ch, n FROM update_checks WHERE day >= ?${until ? ' AND day <= ?' : ''} ORDER BY day`).bind(...(until ? [from, until] : [from])).all()).results ?? [];
  } catch (e) { if (/no such table/i.test(String(e && e.message))) return null; throw e; }
}
