// GET /get?from=<where the link was put>[&v=<tag>]: a download link that says where it was put (the README, GameBanana, a video, an
// answer of an AI...), so the downloads that come from each place can be told apart. It answers at once with a 302 to the exe on
// GitHub, and adds 1 to the day's count of that place: one row per UTC day and place, a number and nothing else (no IP, no
// country, no ID, nothing about the browser, nothing per request). Cloudflare sees the request's IP to deliver it, like any
// request; this code never writes it. Docs: docs/TELEMETRY.md > Download links.
//
// from: only the names in FROM; anything else is counted as "other" and a link without one as "none", so no text someone types
// is ever kept. v: the release, as the site and the README give it (the tag of site/release.json, moved by tools/site-pages.mjs);
// without it, the release the website gives (its release.json), never GitHub's Latest. The answer is the same 302 whatever happens
// to the count: the database down, over the day's budget, over the per-IP limit, a bot. Only the count is left out.

// The releases nothing may point to again (a broken new install...): the same file the release tools check (tools/release-gate.mjs).
// A link with one of them in v gets the website's release instead, so a link put somewhere long ago can't hand out a withdrawn exe.
import knownBadFile from '../../../tools/known-bad.json' with { type: 'json' };
const KNOWN_BAD = Object.keys((knownBadFile && knownBadFile.versions) || {});
export const knownBad = (tag) => KNOWN_BAD.includes(String(tag || '').replace(/^v/, ''));

export const FROM = ['site', 'readme', 'profile', 'release', 'llms', 'gamebanana', 'gamebanana-deadlock', 'alternativeto', 'steam-guide',
  'youtube', 'creator', 'discord', 'reddit', 'telegram', 'vk', 'x', 'tiktok', 'forum', 'ai'];
export const GETS_TABLE = 'CREATE TABLE IF NOT EXISTS gets (day TEXT NOT NULL, src TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, src)) WITHOUT ROWID';
export const REPO = 'https://github.com/Sepd0x/pickroute';
export const ASSET = 'Pickroute.exe';
// The website's release.json: the release whose SHA-256 the site shows, checked before it got there (tools/release-gate.mjs)
export const RELEASE_JSON = 'https://sepd0x.github.io/pickroute/release.json';
const TAG = /^v\d{1,6}\.\d{1,6}\.\d{1,6}(-[0-9A-Za-z.-]{1,30})?$/;
// Link previews (Discord, Telegram, WhatsApp, Slack, X...), crawlers and scripts: a preview fetches the link without anyone clicking
export const NOT_A_PERSON = /bot|crawl|spider|slurp|headless|lighthouse|preview|facebookexternalhit|whatsapp|slack|embedly|vkshare|curl|wget|python|go-http|okhttp|java\/|node-fetch|undici|axios/i;

/** The place a link names, from the fixed list; "none" without one, "other" for anything else. */
export function source(url) {
  const f = url.searchParams.get('from');
  if (f === null || f === '') return 'none';
  const s = f.toLowerCase();
  return FROM.includes(s) ? s : 'other';
}

/** The exe of one release on GitHub, or null for a tag that can't be one. */
export function exeOf(tag) {
  return typeof tag === 'string' && TAG.test(tag) ? `${REPO}/releases/download/${tag}/${ASSET}` : null;
}

// The website's release, as read last in this isolate (one read every few minutes, not one a click)
let memo = { at: 0, tag: null };
export const RELEASE_MEMO_MS = 5 * 60_000;
export function forgetReleaseMemo() { memo = { at: 0, tag: null }; }

/** The tag of the website's release.json, or null when it can't be read in time or isn't one. */
export async function siteTag(fetchFn, now = Date.now()) {
  if (memo.tag && now - memo.at < RELEASE_MEMO_MS) return memo.tag;
  try {
    const r = await fetchFn(RELEASE_JSON, { cf: { cacheTtl: 300 }, signal: AbortSignal.timeout(2000) });
    if (!r.ok) return memo.tag;
    const j = await r.json();
    if (!j || j.asset !== ASSET || !exeOf(j.tag) || knownBad(j.tag)) return memo.tag;
    memo = { at: now, tag: j.tag };
    return j.tag;
  } catch { return memo.tag; }
}

/** Where a link goes: the exe of its v, else of the website's release; with neither, the releases page on GitHub. */
export async function target(url, fetchFn = globalThis.fetch) {
  const v = url.searchParams.get('v');
  const own = knownBad(v) ? null : exeOf(v);
  if (own) return own;
  const tag = await siteTag(fetchFn);
  return exeOf(tag) || `${REPO}/releases`;
}

/** Whether a request may count: a GET from a browser, without Do Not Track or GPC, not from a hosting network. */
export function countable(request, hosting) {
  if (request.method !== 'GET') return false;
  if (request.headers.get('dnt') === '1' || request.headers.get('sec-gpc') === '1') return false;
  // A browser always says what it is: no user agent is a script
  const ua = request.headers.get('user-agent') || '';
  if (!ua || NOT_A_PERSON.test(ua)) return false;
  return !(request.cf && hosting.has(request.cf.asn));
}

export const redirect = (to) => new Response(null, { status: 302, headers: { location: to, 'cache-control': 'no-store', 'referrer-policy': 'no-referrer' } });
