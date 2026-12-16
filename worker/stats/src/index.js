// Usage stats for Pickroute (beta), with a random install ID (pseudonymous; the heat map and /v1/env have no ID). README > Telemetry says what the app sends.
// Also the website's visit counter (/v1/site), with no ID and no cookie, only counts per day. Rows with an install ID are
// deleted after 90 days (12 months before 1.1.0) by the dashboard Worker's daily cron (src/dashboard.js, src/retain.js), the added-up counts stay.
// 1.2.0: "Did it work with your phone?" (POST /v1/phone, no ID, no country, counts per day kept 400 days) and its public list (GET /v1/phones).
//
// What is kept: a random ID made on the PC (fixed per install until beta.7, new every day in beta.8, fixed per install again
// since beta.9 so returns can be counted; never made from the PC or the user, and Delete my stats in the app deletes it all here), the app and Windows versions, the mode, how the phone is connected,
// whether the sender's network is a hosting or cloud one (only yes or no, from Cloudflare's network number, to keep online virus scanners apart),
// minutes the app was open, the country (two letters, from Cloudflare), how many times each button or hotkey was used, a few counters (IP changes, kicks, bans marked,
// list sizes: servers, accounts, flagged players, "Open with CS2" programs and turned-off regions) and errors as type + code location. Never kept: the sender's IP (Cloudflare needs it to deliver the
// request and works out the country from it; this code keeps no IP and writes none to the database or a log; to limit abuse it reads the IP during the request and passes a 16-byte SHA-256 of it to Cloudflare's rate limiter, see ipAllowed), and nothing the app doesn't send (no IPs, servers, accounts, names). Logs are off (wrangler.jsonc).

// The names, bands and limits the app sends with: one file shared with the app's tests and the dashboard (contract.json)
import contract from '../contract.json' with { type: 'json' };
export { contract };
import { IDAY_DDL } from './roll.js';
import { ALL_ROWS, allKey } from './all.js';
export { ALL_ROWS };
import { latest, open, first, openFromApp } from './latest.js';
import { withConfig } from './config.js';
import { ideasRoute, IDEAS_PATHS } from './ideas.js';
import { loadDown, loadUp, loadRefused } from './load.js';
import { crashReport } from './crash.js';
import { feedbackRoute } from './feedback.js';
import { repliesRoute, answerRoute } from './replies.js';
import { source, target, countable, redirect, GETS_TABLE } from './get.js';

/** The form's report and, since 1.2.4, the developer's answers to it and the person's answer back. */
const FEEDBACK_PATHS = ['/v1/feedback', '/v1/feedback/replies', '/v1/feedback/answer'];
import { appVersion } from './versions.js';
import { liveKey, liveReady, oldLive, LIVE_DDL } from './livekey.js';
import { keptFrom, PHONE_DAYS } from './retain.js';
import { FORGET_QUEUE_TABLE } from './forget.js';
import { MEMO_TABLE } from './memo.js';

const MAX_BODY = contract.limits.bodyBytes;
// Rows written a day, index updates included (D1 counts them). Well under D1's free 100,000: the per-install limit below is keyed
// on an id the sender picks, so a flood with fresh ids stops here instead of using up the day's writes (or costing money).
export const DAILY_ROWS = 40000;
// The live signal (every 15 minutes from each open app from 1.2.0, every 5 from a 1.1 app) may use at most this much of the day, so it can never
// leave nothing for the reports. Delete my stats has its own small budget outside the day's, so a flood can't stop it.
export const LIVE_ROWS = 12000;
// The live signal of an install with no report before today has its own share (budget row <day>:live-new) and doesn't touch LIVE_ROWS:
// a flood of made-up IDs (each new, a signal every 5 minutes) stops there, and LIVE_ROWS stays for the installs that were already here.
// 6,000 is a new install's app open all day (288 signals) a few times over.
export const LIVE_NEW_ROWS = 6000;
// Delete my stats writes the ID down in forget_queue and deletes its live row: the rows under the ID go with the dashboard
// Worker's cron (src/forget.js), so FORGET_ROWS limits the requests of a day, not the rows deleted
export const FORGET_ROWS = 2000;
// Of FORGET_ROWS, what IDs with nothing before yesterday may use (budget row <day>:forget-new): a flood of made-up IDs created
// that day or the day before and deleted stops there, and the installs that were already here keep the rest for Delete my stats
export const FORGET_NEW_ROWS = 500;
// Reports from installs with nothing before today may use at most this much of the day. A flood of
// made-up reports always comes with fresh IDs, so the installs that were already here keep the rest (10,000 rows) whatever happens.
export const NEW_ROWS = 30000;
// The most one report may add to one counter, button or heat cell. The app adds 1 per event and sends
// every 30 minutes, so real values are far below; a bigger one is kept at the cap, so one report can't outweigh everyone else's.
export const MAX_COUNT = 5000, MAX_HEAT = 1000;
// The website's visit counter (POST /v1/site) has its own small budget, outside the day's, so a flood of made-up
// visits can't take anything from the app's reports
// A visit costs 4 of this (2 for its row and 2 for the budget row), so 3,000 stopped the counter at 750 visits
// a day, with the SEO work and one post enough to fill it. 20,000 is 5,000 visits a day. The writes a visit really makes are at most 3
// (the site row and its index, once per new combination, and the budget row), so at most 15,000 a day; with the reports' 40,000 (about
// 50,000 real, counts have 3 index writes) and Delete my stats' 2,000 it is under 70,000 of D1's free 100,000. test/audit-f.test.mjs has the sum.
export const SITE_ROWS = 20000;
// The website: the only origin that may send visits, and its pages (site/ and tools/site-pages.mjs; a test checks the list),
// in English and under /pt-br/, /es/, /ru/, /tr/, /de/ and /pl/ (tools/site-i18n.mjs): the same pages, one folder down
export const SITE_ORIGIN = 'https://sepd0x.github.io';
const SITE_EN = ['/', '/change-ip-with-phone/', '/copy-cs2-config/', '/cs2-ip-ban/', '/cs2-iphone-hotspot/', '/cs2-mobile-data/', '/cs2-ping-test/', '/cs2-packet-loss-test/', '/cs2-config-file-location/', '/cs2-region-picker/', '/cs2-server-picker-comparison/', '/hide-ip-cs2/', '/is-it-safe/',
  '/steam-account-switcher/', '/steam-profile-editor/', '/cs2-server-picker-not-working/', '/dota-2-deadlock-region-picker/', '/screenshots/', '/share/', '/phones-that-work/',
  '/cs2-network-test/', '/cs2-failed-to-reach-official-servers/', '/steam-idle-hours/', '/cs2-crosshair-code-not-working/', '/cs2-crosshair-codes/', '/guides/', '/cs2-automations-chatgpt/', '/deadlock-server-picker/'];
export const SITE_PAGES = ['', '/pt-br', '/es', '/ru', '/tr', '/de', '/pl'].flatMap((l) => SITE_EN.map((p) => l + p));
const SITE_TABLE = 'CREATE TABLE IF NOT EXISTS site (day TEXT NOT NULL, page TEXT NOT NULL, ref TEXT NOT NULL, country TEXT NOT NULL, event TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, page, ref, country, event))';
const HOSTNAME = /^(?=.{3,80}$)[a-z0-9-]+(\.[a-z0-9-]+)+$/;
const REF_TAG = /^ref:[a-z0-9-]{1,20}$/;   // ?ref=<name> on a link to the site
// A referrer host kept as it is: its last label is letters (so no IP) and not one of the private or reserved endings
const PUBLIC_HOST = /\.(?!(?:internal|local|lan|home|corp|localdomain|intranet|private|test|example|invalid|localhost|arpa)$)[a-z]{2,24}$/;
const BOT = /bot|crawl|spider|slurp|headless|lighthouse|preview/i;
// Same as schema.sql. wrangler deploy doesn't run the schema, so a database made before the budget existed gets the table here.
const BUDGET_TABLE = 'CREATE TABLE IF NOT EXISTS budget (day TEXT PRIMARY KEY, rows INTEGER NOT NULL)';
// The cap inside the database (schema.sql has the same text): the budget row can't go over its cap, and since every write is in
// one batch (a transaction) with its budget row, requests sent at the same moment can't all pass on the same reading.
const CAP = `CASE WHEN NEW.day LIKE '%:live' THEN ${LIVE_ROWS} WHEN NEW.day LIKE '%:forget' THEN ${FORGET_ROWS} WHEN NEW.day LIKE '%:all' THEN ${ALL_ROWS} ELSE ${DAILY_ROWS} END`;
// The website's share has triggers of its own (a database made before keeps the two above as they were, and these
// add the site's cap next to them, so nothing old has to be dropped)
export const BUDGET_TRIGGERS = [...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_cap_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.rows > ${CAP} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_site_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.day LIKE '%:site' AND NEW.rows > ${SITE_ROWS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_new_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.day LIKE '%:new' AND NEW.rows > ${NEW_ROWS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_forgetnew_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.day LIKE '%:forget-new' AND NEW.rows > ${FORGET_NEW_ROWS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`),
...['INSERT', 'UPDATE'].map((op) => `CREATE TRIGGER IF NOT EXISTS budget_livenew_${op.toLowerCase()} BEFORE ${op} ON budget `
  + `WHEN NEW.day LIKE '%:live-new' AND NEW.rows > ${LIVE_NEW_ROWS} BEGIN SELECT RAISE(ABORT, 'over budget'); END`)];

/**
 * The part of an IP one sender holds: an IPv4 address as it is, an IPv6 one cut to its /64. A home line or a server gets a whole
 * /64 (2^64 addresses) and can send each request from a new one, so keying on the full IPv6 address limited nothing.
 * An IPv4 written inside an IPv6 (::ffff:203.0.113.5) is that IPv4.
 */
export function ipKey(ip) {
  const s = String(ip).trim().toLowerCase().replace(/%.*$/, '');
  if (!s.includes(':')) return s;
  const v4 = /(\d{1,3}(?:\.\d{1,3}){3})$/.exec(s);
  if (v4) return v4[1];
  const [left, right] = s.split('::');
  const l = left ? left.split(':') : [];
  const r = right === undefined ? [] : right ? right.split(':') : [];
  const groups = right === undefined ? l : [...l, ...Array(Math.max(0, 8 - l.length - r.length)).fill('0'), ...r];
  return groups.slice(0, 4).map((g) => (g || '0').replace(/^0+(?=.)/, '')).join(':') + '::/64';
}

/**
 * The network around a sender, for the wider limit (RL_NET): an IPv4 address's /24, an IPv6 one's /48. A free IPv6 tunnel hands out a
 * whole /48 (65,536 /64s) and many home lines a /56, so the per-/64 key alone let one sender use thousands of keys.
 */
export function netKey(ip) {
  const k = ipKey(ip);
  if (k.endsWith('::/64')) return k.split(':').slice(0, 3).join(':') + '::/48';
  const p = k.split('.');
  return p.length === 4 ? `${p[0]}.${p[1]}.${p[2]}.0/24` : k;
}

/**
 * One sender for a count kept a whole day (the form's reports, feedback.js): an IPv4 address as it is, an IPv6 one by its /48. A home
 * line often has a /56 (256 of the /64s ipKey tells apart), so a day's count per /64 was 256 counts for one sender.
 * <cf>: Cloudflare's request.cf. Tor (country T1) is one sender, and so are the hosting and cloud networks (HOSTING, where VPNs and
 * proxies live): a few exits there with a few reports each filled the day's reports for everyone.
 */
export function senderKey(ip, cf = null) {
  if (cf && cf.country === 'T1') return 'tor';
  if (cf && HOSTING.has(cf.asn)) return 'hosting';
  const k = ipKey(ip);
  return k.endsWith('::/64') ? netKey(ip) : k;
}

/**
 * Requests per sender IP, through Cloudflare's Rate Limiting bindings (RL_APP for the app's routes,
 * RL_SITE for the website's, both in wrangler.jsonc). The key is a SHA-256 of the IP (an IPv6 one cut to its /64, see ipKey; or the
 * network around it with netKey, for RL_NET): the IP itself never leaves this request, is never written and never logged. Without the
 * binding (tests, an older deploy) or when it fails, the request goes on as before.
 */
export async function ipAllowed(request, limiter, keyOf = ipKey) {
  if (!limiter || typeof limiter.limit !== 'function') return true;
  const ip = request.headers.get('cf-connecting-ip');
  if (!ip) return true;
  try {
    const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode('cs2ipc-rl|' + keyOf(ip))));
    const key = Array.from(hash.slice(0, 16), (x) => x.toString(16).padStart(2, '0')).join('');
    const { success } = await limiter.limit({ key });
    return success !== false;
  } catch { return true; }
}
/**
 * Under both the sender's limit (RL_APP, or the one given) and its network's (RL_NET: /24 or /48, wider), for the routes that write.
 * The ideas, crash reports and Delete my stats use RL_SIDE instead of RL_APP (sideLimiter): mobile networks put many players behind one
 * IP, and someone there flooding ideas or crash reports used up the minute's requests of the reports and live signals of everyone else.
 */
async function appAllowed(request, env, limiter = env.RL_APP) {
  return await ipAllowed(request, limiter) && await ipAllowed(request, env.RL_NET, netKey);
}
const sideLimiter = (env) => env.RL_SIDE || env.RL_APP;
const slowDown = (headers = {}) => new Response('later', { status: 429, headers: { 'retry-after': '60', ...headers } });
// The database's budget table and triggers made once per database here (a no-op when schema.sql already made them)
const budgetReady = new WeakSet();
// One report per install every 10 minutes (the app's own gap), counted per UTC hour since reports keep only their hour: 6 an
// hour; one more, marked exit, for the report at close, sleep or sign-out
const PER_HOUR = Math.floor(60 / contract.limits.reportGapMinutes);
/** The start of the UTC hour of a time in ms: the finest time kept next to an install ID (reports, the day summaries). */
export const hourOf = (t) => Math.floor(t / 3600_000) * 3600_000;
// Rows with an install ID get a random rowid, not the next one: in the order they were written, the rows would line up with the
// requests Cloudflare sees (each with its IP) as well as an exact time would. Below 2^53, so a number in JS; a clash is about
// one in 10^10 at a million rows, and fails only that report.
export const ANY_ROWID = '(random() & 9007199254740991)';
/** Buttons never kept with the install ID (contract.json notCounted): the feature ideas' send, vote and delete. */
const NOT_COUNTED = new Set(contract.notCounted.clicks);
const ID = /^[0-9a-f]{32}$/;
const VERSION = /^\d+\.\d+\.\d+(-[0-9A-Za-z.-]{1,30})?$/;
const NAME = /^[A-Za-z0-9_]{1,48}$/;
const WORD = /^[a-z0-9_.-]{1,24}$/;
const LOCATION = /^[A-Za-z0-9_.<>`|+-]{1,120}$/;
const COUNTRY = /^[A-Z][A-Z0-9]$/;   // ISO 3166 (PT, BR, US…), or Cloudflare's XX (unknown) and T1 (Tor)
// Minutes in one report: what one day can hold. The app sends the minutes since its last report, and since it also reports at close
// that is under a day; more is someone inflating the numbers.
const MAX_MINUTES = contract.limits.maxMinutes;
// beta.9: the app's screens (Nav_Checked), the heat map grid (same as the dashboard's ui-map.js) and install age bands
const SCREEN = /^[a-z]{1,12}$/;
const CELL = /^(\d{1,2}),(\d{1,2})$/;
const { cols: COLS, rows: ROWS } = contract.grid;
// beta.13: a cell in the page's content (scroll included), s<col>,<row>, kept as it comes; the old window grid (beta.9 to beta.12)
// stays as it was, and the dashboard draws the two apart (never on the same map)
const PAGE_CELL = /^s(\d{1,2}),(\d{1,3})$/;
const { cols: PCOLS, rows: PROWS } = contract.page;
// 1.1.1: a click on a button counts on the button (b<handler>.<index>, @<dx>,<dy> beside a list row's first button), so a page
// taller than the dashboard's capture doesn't move the dot
const BTN_CELL = /^b([A-Za-z0-9_]{1,48})\.(\d{1,2})(?:@(-?\d{1,2}),(-?\d{1,2}))?$/;
const { maxIndex: AMAX, maxStep: ASTEP } = contract.anchor;
/** A button cell's parts, or null: { name, k, dx, dy } (dx and dy null on the button itself). */
export function btnCell(cell) {
  const b = typeof cell === 'string' ? BTN_CELL.exec(cell) : null;
  if (!b || +b[2] > AMAX || (b[3] != null && (Math.abs(+b[3]) > ASTEP || Math.abs(+b[4]) > ASTEP))) return null;
  return { name: b[1], k: +b[2], dx: b[3] == null ? null : +b[3], dy: b[4] == null ? null : +b[4] };
}
/** A heat cell of either grid, inside it, or a button cell (1.1.1). */
export function cellOk(cell) {
  if (typeof cell !== 'string') return false;
  const o = CELL.exec(cell);
  if (o) return +o[1] < COLS && +o[2] < ROWS;
  const p = PAGE_CELL.exec(cell);
  if (p) return +p[1] < PCOLS && +p[2] < PROWS;
  return !!btnCell(cell);
}
const AGES = { '0': '0', '1': '1', '2-3': '2_3', '4-6': '4_6', '7-13': '7_13', '14-29': '14_29', '30+': '30p' };
// Hosting and cloud networks (Google, Amazon, Microsoft, OVH, Hetzner, DigitalOcean, Linode, Vultr, Alibaba, Tencent, Oracle, M247,
// Datacamp, Contabo, Scaleway, netcup). Online virus scanners run the exe there. Only a yes/no is kept (count net_dc), never the network.
const HOSTING = new Set([15169, 396982, 16509, 14618, 8075, 8068, 16276, 24940, 14061, 63949, 20473, 45102, 132203, 31898, 9009, 212238, 60068, 51167, 12876, 197540]);
const HEAT_TABLE = 'CREATE TABLE IF NOT EXISTS heat (day TEXT NOT NULL, app TEXT NOT NULL, screen TEXT NOT NULL, kind TEXT NOT NULL, cell TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (day, app, screen, kind, cell, dev))';
const LIVE_TABLE = LIVE_DDL[0];
// The app sends every liveEveryMinutes (15 from 1.2.0); the 1.1 apps still send every 5, so the gap stays a little under 5
// (liveGapMinutes) and a late tick of theirs isn't refused
const LIVE_GAP = contract.limits.liveGapMinutes * 60 * 1000;
// beta.9 part 2: counters the app sends in bands (src/Core/Telemetry.cs). A name in one of these families must be one of its bands,
// so nothing else (an exact number, a made-up name) comes in through them. Names the Worker makes itself can't be sent as counters.
const BANDS = contract.bands;
const UPD_FROM = /^updfrom_\d+_\d+_\d+(_[0-9A-Za-z_]{1,20})?$/;
const DATA = contract.data;
const REGION = /^[a-z]{3,4}[0-9]?$/;
const SCROLL = /^scl_[a-z]{1,12}_(0|25|50|75|100)$/;
// v4: rep_exit is the Worker's own (a report marked exit), never the app's
const RESERVED = /^(scr|path|age|act|set|reg|data)_|^(net_dc|id_install|rep_exit)$/;
// On/off settings and the mode, by name only (the app's Telemetry.SettingNames is checked against the same list)
const SETTINGS = new Set(contract.settings);

/** A counter name the app may send: not one the Worker makes, and inside its family's bands when it has one. */
export function counterOk(name) {
  if (!NAME.test(name) || RESERVED.test(name)) return false;
  if (name.startsWith('scl_')) return SCROLL.test(name);
  if (name.startsWith('updfrom_')) return UPD_FROM.test(name);
  const cut = name.indexOf('_');
  const fam = cut > 0 ? name.slice(0, cut) : null;
  return fam && Object.hasOwn(BANDS, fam) ? BANDS[fam].includes(name.slice(cut + 1)) : true;
}

// The environment report (POST /v1/env): no ID and no country, once a day per install. Only these values are kept, as counts per day.
const ENV = {
  lang: (x) => typeof x === 'string' && /^[a-z]{2,3}$/.test(x),
  win: (x) => ['s', 'm', 'l'].includes(x),
  scale: (x) => ['100', '125', '150', '175p'].includes(x),
  build: (x) => Number.isInteger(x) && x >= 10000 && x <= 99999,
  brand: (x) => contract.brands.includes(x),
  android: (x) => typeof x === 'string' && /^\d{1,2}$/.test(x) && +x >= 4 && +x <= 40,
  net: (x) => ['5g', '4g', '3g', '2g'].includes(x),
};
const ENV_TABLE = 'CREATE TABLE IF NOT EXISTS env (day TEXT NOT NULL, k TEXT NOT NULL, v TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (day, k, v, dev))';

/**
 * The body, read up to max bytes and no further. Content-Length can be missing (chunked) or wrong, and request.text() would
 * first take the whole thing into memory. Null when it is too big.
 */
export async function readCapped(request, max) {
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

const plain = (o) => o !== null && typeof o === 'object' && !Array.isArray(o);
const word = (x) => (typeof x === 'string' && WORD.test(x) ? x : null);
const int = (x, max) => (Number.isInteger(x) && x >= 0 && x <= max ? x : null);

/** The JSON body, or a Response to send back when it isn't one. */
async function body(request) {
  // Only JSON: a web page can't send that to another site without asking first (CORS preflight, which this Worker never
  // allows), so a page someone visits can't make their browser send made-up reports. The app sends application/json.
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return new Response('json only', { status: 415 });
  const len = Number(request.headers.get('content-length') || 0);
  if (len > MAX_BODY) return new Response('too big', { status: 413 });
  let b;
  try {
    const text = await readCapped(request, MAX_BODY);
    if (text === null) return new Response('too big', { status: 413 });
    b = JSON.parse(text);
  } catch { return new Response('bad json', { status: 400 }); }
  // id and app as text only: a pattern reads a list as its text, and an object as nothing it can read (an error, not a no)
  if (!plain(b) || b.v !== 1 || typeof b.id !== 'string' || typeof b.app !== 'string' || !ID.test(b.id) || !VERSION.test(b.app)) return new Response('bad', { status: 400 });
  return b;
}

/** The budget rows a kind of request uses, with their caps: a report the day's, the live signal also its share, Delete my stats its own. */
function budgetKeys(day, kind) {
  if (kind === 'forget') return [[`${day}:forget`, FORGET_ROWS]];
  if (kind === 'forget-new') return [[`${day}:forget`, FORGET_ROWS], [`${day}:forget-new`, FORGET_NEW_ROWS]];
  if (kind === 'site') return [[`${day}:site`, SITE_ROWS]];
  // Reports, live signals and environment reports also add to the sum of the day budgets (all.js ALL_ROWS)
  const all = [allKey(day), ALL_ROWS];
  if (kind === 'live') return [[day, DAILY_ROWS], [`${day}:live`, LIVE_ROWS], all];
  // The live signal of an install with no report before today, and the environment report (no ID at all), spend the
  // share of new installs, so a flood of either can't take the rows NEW_ROWS keeps for the installs already here
  if (kind === 'live-new') return [[day, DAILY_ROWS], [`${day}:live-new`, LIVE_NEW_ROWS], [`${day}:new`, NEW_ROWS], all];
  if (kind === 'new') return [[day, DAILY_ROWS], [`${day}:new`, NEW_ROWS], all];
  return [[day, DAILY_ROWS], all];
}

const overBudget = (e) => /over budget/i.test(String(e && e.message));
// A report past its install's hourly limit inside the batch (see the reports' INSERT INTO pings)
const perHourRefused = (e) => /NOT NULL constraint failed: pings\.day/i.test(String(e && e.message));
// A live signal inside LIVE_GAP of the row's time, seen inside the batch (see the INSERT INTO live in live())
const liveGapRefused = (e) => /NOT NULL constraint failed: live\.ts/i.test(String(e && e.message));
// An answer that would be a new row of phones past the day's PHONE_NEW_ROWS (see the INSERT INTO phones in phoneReport)
const phoneRowsRefused = (e) => /NOT NULL constraint failed: phones\.day/i.test(String(e && e.message));
const refused = (e) => overBudget(e) || perHourRefused(e) || liveGapRefused(e) || phoneRowsRefused(e);

/** Writes the batch inside the day's row budget (see DAILY_ROWS). cost = rows the statements write, index updates included. */
async function withinBudget(env, day, stmts, cost, kind = 'report') {
  if (!budgetReady.has(env.DB)) {
    // The table first, on its own: the reports need it. The triggers only close the race between requests at the same moment,
    // so a database that refuses them still takes reports with the read check below (and they are asked again next time).
    await env.DB.prepare(BUDGET_TABLE).run();
    try {
      await env.DB.batch(BUDGET_TRIGGERS.map((s) => env.DB.prepare(s)));
      budgetReady.add(env.DB);
    } catch { /* tried again on the next request */ }
  }
  const keys = budgetKeys(day, kind);
  cost += 2 * keys.length;   // the budget rows
  const used = new Map(((await env.DB.prepare(`SELECT day, rows FROM budget WHERE day IN (${keys.map(() => '?').join(',')})`)
    .bind(...keys.map(([k]) => k)).all()).results ?? []).map((r) => [r.day, r.rows]));
  // Read first, so a refused report writes nothing: the budget only grows with reports that are kept. The triggers stop the
  // ones that read the same number at the same moment.
  if (keys.some(([k, cap]) => (used.get(k) || 0) + cost > cap)) return new Response('later', { status: 429 });
  for (const [k] of keys)
    stmts.unshift(env.DB.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(k, cost));
  try { await env.DB.batch(stmts); } catch (e) {
    if (refused(e)) return new Response('later', { status: 429 });
    // wrangler deploy doesn't run schema.sql: the beta.9 tables are made the first time they're needed
    if (!/no such table/i.test(String(e && e.message))) throw e;
    await env.DB.prepare(HEAT_TABLE).run();
    await env.DB.prepare(LIVE_TABLE).run();
    await env.DB.prepare(ENV_TABLE).run();
    await env.DB.prepare(SITE_TABLE).run();
    await env.DB.prepare(GETS_TABLE).run();
    await env.DB.prepare(PHONES_TABLE).run();
    await env.DB.prepare(FORGET_QUEUE_TABLE).run();
    for (const s of IDAY_DDL) await env.DB.prepare(s).run();
    try { await env.DB.batch(stmts); } catch (e2) { if (refused(e2)) return new Response('later', { status: 429 }); throw e2; }
  }
  return new Response(null, { status: 204 });
}

/**
 * POST /v1/live, every 15 minutes while the app is open (every 5 from a 1.1 app): what is on now. One row per install, written over, keyed by an HMAC of the
 * install ID (src/livekey.js), never the ID itself: the row keeps the time to the millisecond, which the dashboard's Agora needs.
 * real: 1 once the install has a report with a minute (any kept day), or once a report marked it (an account or a click, in the
 * report below), so antivirus sandboxes never count as open. Without LIVE_SALT nothing is kept.
 */
async function live(request, env) {
  const b = await body(request);
  if (b instanceof Response) return b;
  const k = await liveKey(env.LIVE_SALT, b.id);
  if (!k) return new Response(null, { status: 204 });
  const now = Date.now();
  const day = new Date(now).toISOString().slice(0, 10);
  b.app = await appVersion(env.DB, b.app, now);
  await liveReady(env.DB);
  const lastOf = () => env.DB.prepare('SELECT ts, real FROM live WHERE id = ?').bind(k).first();
  let last;
  // The table dropped since this isolate checked it (migrations/0009), or an old one made again by an older copy of the Worker
  try { last = await lastOf(); } catch (e) {
    if (!/no such table/i.test(String(e && e.message)) && !oldLive(e)) throw e;
    await liveReady(env.DB, true);
    last = await lastOf();
  }
  if (last && now - last.ts < LIVE_GAP) return new Response('later', { status: 429 });
  const real = last?.real === 1
    || !!await env.DB.prepare('SELECT 1 AS y FROM pings WHERE id = ? AND minutes >= 1 AND day >= ? LIMIT 1').bind(b.id, keptFrom(now)).first();
  const yes = (x) => (x === true ? 1 : x === false ? 0 : null);
  const screen = typeof b.screen === 'string' && SCREEN.test(b.screen) ? b.screen : null;
  // The gap again inside the batch (one transaction), so two signals of one install at the same moment can't both pass on the
  // reading above: past it ts is NULL, the NOT NULL of live.ts refuses the row and the whole batch, budget included, writes nothing.
  // The same for an ID whose Delete my stats was asked and is still being carried out (forget_queue, src/forget.js): the request
  // deleted the live row, and a signal that was already on its way would have made it again
  const stmts = [env.DB.prepare('INSERT INTO live (id, ts, app, mode, link, screen, cs2, prot, tray, dev, real) VALUES (?, '
    + 'CASE WHEN NOT EXISTS (SELECT 1 FROM live WHERE id = ? AND ts > ?) AND NOT EXISTS (SELECT 1 FROM forget_queue WHERE id = ?) THEN ? END, ?, ?, ?, ?, ?, ?, ?, ?, ?) '
    + 'ON CONFLICT (id) DO UPDATE SET ts = excluded.ts, app = excluded.app, mode = excluded.mode, link = excluded.link, screen = excluded.screen, '
    + 'cs2 = excluded.cs2, prot = excluded.prot, tray = excluded.tray, dev = excluded.dev, real = MAX(real, excluded.real)')
    .bind(k, k, now - LIVE_GAP, b.id, now, b.app, word(b.mode), word(b.link), screen, yes(b.cs2), yes(b.prot), yes(b.tray), b.dev === true ? 1 : 0, real ? 1 : 0)];
  // An install with a report before today spends LIVE_ROWS; any other (made today, or never reported) the new share (LIVE_NEW_ROWS)
  const before = await env.DB.prepare('SELECT 1 AS y FROM pings WHERE id = ? AND day < ? LIMIT 1').bind(b.id, day).first();
  return withinBudget(env, day, stmts, 3, before ? 'live' : 'live-new');
}

/**
 * POST /v1/env, once a day: the environment with no ID and no country (Cloudflare's country is not read here), added into the day's
 * counts. Nothing ties it to the daily report. Only the day's row budget limits it (there is no ID to limit by).
 */
async function envReport(request, env) {
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return new Response('json only', { status: 415 });
  let b;
  try {
    const text = await readCapped(request, 2048);
    if (text === null) return new Response('too big', { status: 413 });
    b = JSON.parse(text);
  } catch { return new Response('bad json', { status: 400 }); }
  if (!plain(b) || b.v !== 1 || typeof b.app !== 'string' || !VERSION.test(b.app)) return new Response('bad', { status: 400 });
  const day = new Date().toISOString().slice(0, 10);
  const dev = b.dev === true ? 1 : 0;
  const stmts = [];
  for (const [k, ok] of Object.entries(ENV)) {
    const v = b[k];
    if (v === null || v === undefined || !ok(v)) continue;
    stmts.push(env.DB.prepare('INSERT INTO env (day, k, v, n, dev) VALUES (?, ?, ?, 1, ?) ON CONFLICT (day, k, v, dev) DO UPDATE SET n = n + 1').bind(day, k, String(v), dev));
  }
  stmts.push(env.DB.prepare('INSERT INTO env (day, k, v, n, dev) VALUES (?, ?, ?, 1, ?) ON CONFLICT (day, k, v, dev) DO UPDATE SET n = n + 1').bind(day, 'reports', 'all', dev));
  return withinBudget(env, day, stmts, 2 * stmts.length, 'new');
}

// 1.2.0: "Did it work with your phone?" (POST /v1/phone), asked once per phone and connection type, only with usage stats on.
// No ID and no country: the answer is added into the day's counts by brand, model, Android or iOS version, connection, yes or no
// and, for a no, the Phone setup step it stopped on. Kept PHONE_DAYS (retain.js), the old days deleted by the dashboard's cron.
const PHONE = contract.phone;
const PHONE_BRAND = /^[a-z0-9][a-z0-9 ._-]{0,19}$/;
const PHONE_MODEL = /^[A-Za-z0-9][A-Za-z0-9 ._+()-]{0,39}$/;
export const PHONES_TABLE = 'CREATE TABLE IF NOT EXISTS phones (day TEXT NOT NULL, brand TEXT NOT NULL, model TEXT NOT NULL, os TEXT NOT NULL, osv TEXT NOT NULL, link TEXT NOT NULL, '
  + 'ok INTEGER NOT NULL, step TEXT NOT NULL, dev INTEGER NOT NULL DEFAULT 0, n INTEGER NOT NULL, PRIMARY KEY (day, brand, model, os, osv, link, ok, step, dev))';
// A model's name never reads as an address: a dot followed by letters (evil.gg, bit.ly/x), www or http. The answers have no ID,
// so anyone can send any name three times and have it on the public list (GET /v1/phones)
const PHONE_NOT_A_NAME = /\.[A-Za-z]{2,}|\bwww\b|\bhttps?\b/i;
const none = (x) => x === null || x === undefined;

/**
 * The row an answer is kept as, or null when anything in it is wrong. '' stands for what is not known (model, version, step).
 * Only these fields are read: anything else in the body (an ID, a name) is never looked at.
 */
export function phoneRow(b) {
  if (!plain(b)) return null;
  const brand = typeof b.brand === 'string' ? b.brand.toLowerCase() : null;
  if (!brand || !PHONE_BRAND.test(brand) || PHONE_NOT_A_NAME.test(brand)) return null;
  if (!PHONE.os.includes(b.os) || !PHONE.links.includes(b.link)) return null;
  const ios = b.os === 'ios';
  // An iPhone connects by its own USB driver or its hotspot, an Android phone by USB tethering or its hotspot
  if ((b.link === 'iphone_usb' && !ios) || (b.link === 'usb' && ios)) return null;
  // An iPhone's model is never sent (only "iPhone"), so the list can't name one
  if (!none(b.model) && (typeof b.model !== 'string' || (ios ? b.model !== 'iPhone' : !PHONE_MODEL.test(b.model) || PHONE_NOT_A_NAME.test(b.model)))) return null;
  const [lo, hi] = ios ? [12, 40] : [4, 40];
  if (!none(b.osv) && (typeof b.osv !== 'string' || !/^\d{1,2}$/.test(b.osv) || +b.osv < lo || +b.osv > hi)) return null;
  if (typeof b.ok !== 'boolean') return null;
  // A yes has no step; a no may say where Phone setup stopped (null when not known)
  if (b.ok ? !none(b.step) : !none(b.step) && !PHONE.steps.includes(b.step)) return null;
  return { brand, model: none(b.model) ? '' : b.model, os: b.os, osv: none(b.osv) ? '' : String(+b.osv), link: b.link, ok: b.ok ? 1 : 0, step: none(b.step) ? '' : b.step, dev: b.dev === true ? 1 : 0 };
}

/** POST /v1/phone: one answer, added into the day's counts. Like the environment report, only the day's row budget limits it. */
async function phoneReport(request, env) {
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return new Response('json only', { status: 415 });
  if (Number(request.headers.get('content-length') || 0) > PHONE.bodyBytes) return new Response('too big', { status: 413 });
  let b;
  try {
    const text = await readCapped(request, PHONE.bodyBytes);
    if (text === null) return new Response('too big', { status: 413 });
    b = JSON.parse(text);
  } catch { return new Response('bad json', { status: 400 }); }
  if (!plain(b) || b.v !== 1 || typeof b.app !== 'string' || !VERSION.test(b.app)) return new Response('bad', { status: 400 });
  const r = phoneRow(b);
  if (!r) return new Response('bad', { status: 400 });
  const day = new Date().toISOString().slice(0, 10);
  const key = [day, r.brand, r.model, r.os, r.osv, r.link, r.ok, r.step, r.dev];
  const same = 'SELECT 1 FROM phones WHERE day = ? AND brand = ? AND model = ? AND os = ? AND osv = ? AND link = ? AND ok = ? AND step = ? AND dev = ?';
  // A combination new for the day adds 1 to <day>:phonerows first; past PHONE_NEW_ROWS its row's day is NULL, the NOT NULL of
  // phones.day refuses it and the whole batch writes nothing (phoneRowsRefused). The same combination again only adds to its n.
  const stmts = [
    env.DB.prepare(`INSERT INTO budget (day, rows) SELECT ?, 1 WHERE NOT EXISTS (${same}) ON CONFLICT (day) DO UPDATE SET rows = rows + 1`).bind(`${day}:phonerows`, ...key),
    env.DB.prepare(`INSERT INTO phones (day, brand, model, os, osv, link, ok, step, dev, n) VALUES (CASE WHEN EXISTS (${same}) OR COALESCE((SELECT rows FROM budget WHERE day = ?), 0) <= ? THEN ? END, ?, ?, ?, ?, ?, ?, ?, ?, 1) `
      + 'ON CONFLICT (day, brand, model, os, osv, link, ok, step, dev) DO UPDATE SET n = n + 1').bind(...key, `${day}:phonerows`, PHONE_NEW_ROWS, ...key),
  ];
  // the phones row and its index, and the count of new rows when the combination is new
  return withinBudget(env, day, stmts, 4, 'new');
}

// New rows of phones a UTC day (budget row <day>:phonerows). The answers have no ID and every new brand, model, version or step is a
// new row, kept PHONE_DAYS: without this a flood of made-up models filled the table in a few days. Real answers make a few dozen a day.
export const PHONE_NEW_ROWS = 300;
// The public list is worked out by the dashboard Worker's cron (refreshPhones, every 10 minutes, at most once an hour) into one row of
// the memo table; GET /v1/phones reads that row. Before, each new isolate added up every row of the 400 days, and a table filled
// with made-up models let a few hundred GETs use up D1's free reads of the day.
const PHONES_MAX_AGE = 3600_000;
const PHONES_KEY = 'phones';        // the list as GET /v1/phones sends it (stamp: its UTC day, '' when the GET made it)
const PHONES_BASE = 'phones-base';  // the models of the kept days before today, added up once a day (stamp: the day)
// The most models kept in the base (the list shows 300): a flood of made-up models can't make the memo row too big for D1
const PHONES_BASE_MODELS = 5000;
// The most rows a GET reads when the cron hasn't written the list yet (just after a deploy), newest first
export const PHONES_FIRST_ROWS = 2000;
// The isolate keeps the row it read a few minutes, so a page asking often reads D1 once
const PHONES_ISOLATE_MS = 600_000;
const phonesMemo = new WeakMap();
const ymdOf = (t) => new Date(t).toISOString().slice(0, 10);
const PHONE_GROUPS = "SELECT brand, model, os, link, ok, SUM(n) AS n FROM phones WHERE dev = 0 AND model != '' AND day >= ? AND day < ? GROUP BY brand, model, os, link, ok";
const byCount = (a, b) => b.yes + b.no - (a.yes + a.no) || (a.brand < b.brand ? -1 : a.brand > b.brand ? 1 : 0) || (a.model < b.model ? -1 : a.model > b.model ? 1 : 0);

async function phoneRows(stmt) {
  try { return (await stmt.all()).results ?? []; } catch (e) { if (!/no such table/i.test(String(e && e.message))) throw e; return []; }
}

/** Rows of phones (brand, model, os, link, ok, n) added into <by>, one entry per model: { brand, model, os, yes, no, links }. */
function addPhones(by, rows) {
  for (const r of rows) {
    const k = `${r.brand}\u0000${r.model}\u0000${r.os}`;
    const m = by.get(k) || by.set(k, { brand: r.brand, model: r.model, os: r.os, yes: 0, no: 0, links: {} }).get(k);
    const l = m.links[r.link] || (m.links[r.link] = { yes: 0, no: 0 });
    m[r.ok ? 'yes' : 'no'] += r.n; l[r.ok ? 'yes' : 'no'] += r.n;
  }
  return by;
}

/** The public list from the models added up: the ones with at least minReports answers, the most answered first. */
function phonesAnswer(by, day) {
  const phones = [...by.values()].filter((m) => m.yes + m.no >= PHONE.minReports)
    .sort(byCount)
    .slice(0, 300)
    // the links in the contract's order
    .map((m) => ({ ...m, links: Object.fromEntries(PHONE.links.filter((l) => m.links[l]).map((l) => [l, m.links[l]])) }));
  return { v: 1, min: PHONE.minReports, updated: day, phones,
    total: { yes: phones.reduce((s, m) => s + m.yes, 0), no: phones.reduce((s, m) => s + m.no, 0) } };
}

/** The public list: every kept day added up, release builds only, the models with at least minReports answers. Reads every kept row. */
export async function phonesList(db, now) {
  const day = ymdOf(now);
  return phonesAnswer(addPhones(new Map(), await phoneRows(db.prepare(PHONE_GROUPS).bind(ymdOf(now - (PHONE_DAYS - 1) * 864e5), ymdOf(now + 864e5)))), day);
}

async function putMemo(db, k, now, stamp, v) {
  const put = () => db.prepare('INSERT INTO memo (k, at, stamp, v) VALUES (?, ?, ?, ?) ON CONFLICT (k) DO UPDATE SET at = excluded.at, stamp = excluded.stamp, v = excluded.v')
    .bind(k, now, stamp, v).run();
  try { await put(); } catch (e) { if (!/no such table/i.test(String(e && e.message))) throw e; await db.prepare(MEMO_TABLE).run(); await put(); }
}

/**
 * The dashboard Worker's cron, every 10 minutes: the public list worked out again when the kept one is an hour old or of another
 * UTC day, and written to the memo table for GET /v1/phones. The days before today are added up once a day (PHONES_BASE, at most
 * PHONE_NEW_ROWS rows a day kept PHONE_DAYS); each hour after that reads only today's rows. True when it wrote a new list.
 */
export async function refreshPhones(db, now = Date.now()) {
  const day = ymdOf(now);
  const have = await db.prepare('SELECT at, stamp FROM memo WHERE k = ?').bind(PHONES_KEY).first().catch(() => null);
  if (have && have.stamp === day && have.at <= now && now - have.at < PHONES_MAX_AGE) return false;
  const old = await db.prepare('SELECT stamp, v FROM memo WHERE k = ?').bind(PHONES_BASE).first().catch(() => null);
  let base = null;
  if (old && old.stamp === day) try { base = JSON.parse(old.v); } catch { /* added up again below */ }
  if (!Array.isArray(base)) {
    const by = addPhones(new Map(), await phoneRows(db.prepare(PHONE_GROUPS).bind(ymdOf(now - (PHONE_DAYS - 1) * 864e5), day)));
    base = [...by.values()].sort(byCount).slice(0, PHONES_BASE_MODELS);
    await putMemo(db, PHONES_BASE, now, day, JSON.stringify(base));
  }
  const by = new Map(base.map((m) => [`${m.brand}\u0000${m.model}\u0000${m.os}`, m]));
  addPhones(by, await phoneRows(db.prepare(PHONE_GROUPS).bind(day, ymdOf(now + 864e5))));
  await putMemo(db, PHONES_KEY, now, day, JSON.stringify(phonesAnswer(by, day)));
  return true;
}

/**
 * The list GET /v1/phones sends: the memo row the cron wrote (one row read). Before the first one (just after a deploy), worked
 * out from the newest PHONES_FIRST_ROWS rows and written with stamp '', so the next cron run puts the whole list in its place.
 */
async function phonesBody(db, now) {
  const row = await db.prepare('SELECT v FROM memo WHERE k = ?').bind(PHONES_KEY).first().catch((e) => { if (/no such table/i.test(String(e && e.message))) return null; throw e; });
  if (row && typeof row.v === 'string') return row.v;
  const rows = await phoneRows(db.prepare("SELECT brand, model, os, link, ok, SUM(n) AS n FROM (SELECT brand, model, os, link, ok, n, dev FROM phones WHERE day >= ? ORDER BY day DESC LIMIT ?) "
    + "WHERE dev = 0 AND model != '' GROUP BY brand, model, os, link, ok").bind(ymdOf(now - (PHONE_DAYS - 1) * 864e5), PHONES_FIRST_ROWS));
  const v = JSON.stringify(phonesAnswer(addPhones(new Map(), rows), ymdOf(now)));
  await putMemo(db, PHONES_KEY, now, '', v).catch(() => {});
  return v;
}

/** GET /v1/phones: the public list, the same for everyone, cached an hour by whoever asks. */
async function phonesRoute(request, env) {
  const head = { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'public, max-age=3600', 'access-control-allow-origin': '*' };
  if (request.method !== 'GET' && request.method !== 'HEAD') return new Response('GET only', { status: 405, headers: { allow: 'GET, HEAD', 'access-control-allow-origin': '*' } });
  if (!await ipAllowed(request, env.RL_LATEST)) return slowDown({ 'access-control-allow-origin': '*' });
  const now = Date.now();
  let hit = phonesMemo.get(env.DB);
  if (!hit || now - hit.at >= PHONES_ISOLATE_MS || now < hit.at) {
    hit = { at: now, body: await phonesBody(env.DB, now) };
    phonesMemo.set(env.DB, hit);
  }
  return new Response(request.method === 'HEAD' ? null : hit.body, { headers: head });
}

/**
 * POST /v1/forget (Settings > Delete my stats): everything kept under this install's ID goes. The heat map and the environment
 * report have no ID, so nothing there is tied to it. The ID is random and only on that PC, so only that PC can ask.
 * The request itself deletes only the live row; the ID is written down in forget_queue and the dashboard Worker's cron deletes its
 * rows within minutes, inside its own number of writes a day (src/forget.js says why). So a request costs the same few reads on
 * indexes and at most two writes whatever the ID holds, and one that is refused has read nothing more. An ID with nothing kept,
 * or already waiting, is answered at once with nothing written. Its own budget (FORGET_ROWS), outside the day's.
 */
async function forget(request, env) {
  const b = await body(request);
  if (b instanceof Response) return b;
  const day = new Date().toISOString().slice(0, 10);
  const soft = async (q) => { try { return await q(); } catch (e) { if (/no such table/i.test(String(e && e.message))) return null; throw e; } };
  // The oldest report (one row on pings_id_ts), which also says whether the ID was here before today
  const oldest = await env.DB.prepare('SELECT day FROM pings WHERE id = ? ORDER BY ts LIMIT 1').bind(b.id).first();
  // The live row is under the ID's key (src/livekey.js); with no secret there is none
  const lk = await liveKey(env.LIVE_SALT, b.id);
  const liveRow = lk ? await soft(() => env.DB.prepare('SELECT 1 AS y FROM live WHERE id = ?').bind(lk).first()) : null;
  // A summary row left with no reports behind it (one written by a roll-up while an older
  // delete ran) still counts as kept, so asking again removes it instead of answering at once
  const idayDay = oldest ? null : (await soft(() => env.DB.prepare('SELECT MIN(day) AS d FROM iday WHERE id = ?').bind(b.id).first()))?.d || null;
  if (!oldest && !liveRow && !idayDay) return new Response(null, { status: 204 });
  const kept = !!oldest || !!idayDay;
  const waiting = kept ? await soft(() => env.DB.prepare('SELECT 1 AS y FROM forget_queue WHERE id = ?').bind(b.id).first()) : null;
  if (!liveRow && (waiting || !kept)) return new Response(null, { status: 204 });
  const first = oldest ? oldest.day : idayDay || day;
  const stmts = [];
  if (kept && !waiting) stmts.push(env.DB.prepare('INSERT INTO forget_queue (id, first, at) VALUES (?, ?, ?) ON CONFLICT (id) DO NOTHING').bind(b.id, first, day));
  if (liveRow) stmts.push(env.DB.prepare('DELETE FROM live WHERE id = ?').bind(lk));
  // An ID with nothing before yesterday spends the share of new IDs (FORGET_NEW_ROWS), so made-up IDs created and deleted the same
  // day, or made the day before (one report each), can't use up the Delete my stats of the installs that were already here
  const yesterday = new Date(Date.parse(day) - 864e5).toISOString().slice(0, 10);
  return withinBudget(env, day, stmts, stmts.length, first < yesterday ? 'forget' : 'forget-new');
}

/**
 * The CORS headers for the website: only its origin, and answers vary with the Origin header. No credentials. x-pickroute-get: 1 says
 * this Worker has the download link that counts its place (/get, src/get.js), and the page may read it (expose-headers): the site's
 * Download goes through /get only when it reads that, so a Worker without /get (an older one, a rollback) leaves the link to GitHub.
 */
const siteHeaders = (extra = {}) => ({ 'access-control-allow-origin': SITE_ORIGIN, vary: 'Origin', 'cache-control': 'no-store',
  'access-control-expose-headers': 'x-pickroute-get', 'x-pickroute-get': '1', ...extra });

/**
 * POST /v1/site, from the website's pages: a visit or a click on Download, added into the day's counts by page,
 * referrer host and country. No cookie, no ID, no IP, nothing about the browser: { v: 1, p: page, r: referrer host or "", e: "view" | "download" }.
 * The page sends it with navigator.sendBeacon as text/plain (a simple request, no preflight), only from SITE_ORIGIN, and never
 * when the browser says Do Not Track or Global Privacy Control; the Worker also drops those, hosting networks and bots.
 */
async function siteHit(request, env) {
  if (request.headers.get('origin') !== SITE_ORIGIN) return new Response('origin', { status: 403 });
  const h = siteHeaders();
  if (!await appAllowed(request, env, env.RL_SITE)) return slowDown(h);
  const drop = () => new Response(null, { status: 204, headers: h });
  if (request.headers.get('dnt') === '1' || request.headers.get('sec-gpc') === '1') return drop();
  if (BOT.test(request.headers.get('user-agent') || '') || (request.cf && HOSTING.has(request.cf.asn))) return drop();
  if (!/^text\/plain\s*(;|$)/i.test(request.headers.get('content-type') || '')) return new Response('text only', { status: 415, headers: h });
  let b;
  try {
    const text = await readCapped(request, 512);
    if (text === null) return new Response('too big', { status: 413, headers: h });
    b = JSON.parse(text);
  } catch { return new Response('bad json', { status: 400, headers: h }); }
  const keys = plain(b) ? Object.keys(b) : [];
  if (!plain(b) || b.v !== 1 || !keys.every((k) => ['v', 'p', 'r', 'e'].includes(k)) || !SITE_PAGES.includes(b.p) || !['view', 'download'].includes(b.e)
    || (b.r !== undefined && typeof b.r !== 'string')) return new Response('bad', { status: 400, headers: h });
  // The referrer's host only, lower case, without www. The site itself is "" (a move between its own pages); anything odd is "other"
  let ref = String(b.r || '').toLowerCase().replace(/^www\./, '');
  if (ref === new URL(SITE_ORIGIN).hostname) ref = '';
  // A link that names where it was put (?ref=tiktok in a bio: TikTok's own browser sends no referrer) comes as "ref:tiktok"
  if (ref && !HOSTNAME.test(ref) && !REF_TAG.test(ref)) ref = 'other';
  // An IP or a name with no public ending (an intranet's jira.corp.internal, a router's address) is the visitor's own network,
  // not a site that sent them: never kept
  if (HOSTNAME.test(ref) && !PUBLIC_HOST.test(ref)) ref = 'other';
  const cc = request.cf && typeof request.cf.country === 'string' && COUNTRY.test(request.cf.country) ? request.cf.country : '?';
  const day = new Date().toISOString().slice(0, 10);
  const stmt = env.DB.prepare('INSERT INTO site (day, page, ref, country, event, n) VALUES (?, ?, ?, ?, ?, 1) ON CONFLICT (day, page, ref, country, event) DO UPDATE SET n = n + 1')
    .bind(day, b.p, ref, cc, b.e);
  const res = await withinBudget(env, day, [stmt], 2, 'site');
  return new Response(res.status === 204 ? null : res.body, { status: res.status, headers: h });
}

/**
 * Adds 1 to the day's count of a download link's place (src/get.js): one row per UTC day and place, under the website's budget
 * (SITE_ROWS) and its per-IP limit (RL_SITE). Never throws: the 302 doesn't wait on it or depend on it.
 */
async function getHit(request, env, src) {
  try {
    if (!env.DB || !countable(request, HOSTING) || !await ipAllowed(request, env.RL_SITE)) return;
    const day = new Date().toISOString().slice(0, 10);
    const stmt = env.DB.prepare('INSERT INTO gets (day, src, n) VALUES (?, ?, 1) ON CONFLICT (day, src) DO UPDATE SET n = n + 1').bind(day, src);
    await withinBudget(env, day, [stmt], 2, 'site');
  } catch { /* the download goes on */ }
}

export default {
  async fetch(request, env, ctx) {
    const url = new URL(request.url);
    // A download link that says where it was put (src/get.js): a 302 to the exe on GitHub at once, counted after the answer
    if (url.pathname === '/get') {
      if (request.method !== 'GET' && request.method !== 'HEAD') return new Response('GET only', { status: 405, headers: { allow: 'GET, HEAD' } });
      const hit = getHit(request, env, source(url));
      if (ctx && typeof ctx.waitUntil === 'function') ctx.waitUntil(hit); else await hit;
      return redirect(await target(url));
    }
    if (url.pathname === '/v1/site') {
      if (request.method === 'OPTIONS')
        return request.headers.get('origin') === SITE_ORIGIN
          ? new Response(null, { status: 204, headers: siteHeaders({ 'access-control-allow-methods': 'POST', 'access-control-allow-headers': 'content-type', 'access-control-max-age': '86400' }) })
          : new Response('origin', { status: 403 });
      if (request.method === 'POST') return siteHit(request, env);
    }
    // 1.1.0 (src/latest.js): the app's daily update check. Counted per UTC day and channel, nothing else; a sender over
    // its per-IP limit (RL_LATEST, wide: mobile networks put many people behind one IP) gets the same answer, uncounted
    if (url.pathname === '/v1/latest') {
      if (request.method !== 'GET') return new Response('GET only', { status: 405, headers: { allow: 'GET' } });
      // the project config rides on the same answer, in a header (src/config.js): nothing new is asked of the app
      // With the database out (its day's reads or writes used up, a fault), the answer is the same 503 as with no tags, so the app asks
      // GitHub, and the config still rides on it: the project's switch has to reach the apps on exactly such a day
      let res;
      try { res = await latest(url, env, { counted: await ipAllowed(request, env.RL_LATEST) }); }
      catch { res = new Response('later', { status: 503, headers: { 'retry-after': '3600', 'cache-control': 'no-store' } }); }
      return withConfig(res, env);
    }
    // 1.2.0 (src/latest.js): an open app, every 30 minutes. Counted per 30-minute UTC window and channel, nothing else. Only the
    // app's signal counts (its header, nothing a browser adds), under its own per-IP limit (RL_OPEN, shared with no other route);
    // anything else, and a sender over the limit, gets the same 204 and isn't counted, so the app never retries or shows anything
    if (url.pathname === '/v1/open') {
      if (request.method !== 'GET') return new Response('GET only', { status: 405, headers: { allow: 'GET' } });
      return open(url, env, { counted: openFromApp(request) && await ipAllowed(request, env.RL_OPEN) });
    }
    // 1.2.3 (src/latest.js): a new install's first start, sent once. Counted per UTC day and channel, nothing else, under the same rules
    // as /v1/open (the app's header, nothing a browser adds, RL_OPEN); anything else gets the same 204 and isn't counted
    if (url.pathname === '/v1/first') {
      if (request.method !== 'GET') return new Response('GET only', { status: 405, headers: { allow: 'GET' } });
      return first(url, env, { counted: openFromApp(request) && await ipAllowed(request, env.RL_OPEN) });
    }
    // Feature ideas (src/ideas.js): the list, a new idea, a vote, Delete my votes; the same per-IP limit as the app's other routes
    if (IDEAS_PATHS.includes(url.pathname)) return await appAllowed(request, env, sideLimiter(env)) ? ideasRoute(request, env, url) : slowDown();
    // The bufferbloat test's load (src/load.js): bytes down and up, nothing kept
    if (url.pathname === '/v1/load/down' || url.pathname === '/v1/load/up') {
      const down = url.pathname === '/v1/load/down';
      if (request.method !== (down ? 'GET' : 'POST')) return new Response(down ? 'GET only' : 'POST only', { status: 405, headers: { allow: down ? 'GET' : 'POST' } });
      // Only the app: never a browser on another site, before the per-IP limit so those requests don't use it up
      const refused = loadRefused(request, !down);
      if (refused) return refused;
      if (!await ipAllowed(request, env.RL_LOAD)) return slowDown();
      return down ? loadDown(url) : loadUp(request);
    }
    // 1.2.0: the phones people said it worked with (or not), as counts per model; no ID, no country
    if (url.pathname === '/v1/phones') return phonesRoute(request, env);
    if (request.method !== 'POST') return new Response('Pickroute stats. See the README.', { status: 404 });
    // 1.1.2 (src/crash.js): a crash report the person chose to send. Its own day budget, outside the reports'; the same per-IP limit
    if (url.pathname === '/v1/crash') return crashReport(request, env, { allowed: await appAllowed(request, env, sideLimiter(env)) });
    // 1.2.0 (src/feedback.js): a problem or an idea from the app's form, with the .zip of Save bug report when ticked; the same per-IP limit.
    // The sender's address goes in only to count its reports of the day, as a short hash (feedback.js ipMark); it is never kept
    // 1.2.4 (src/replies.js): the developer's answers to a report, asked with the report's own token, and the person's answer back,
    // under the same per-IP limit; nothing about the sender is kept
    if (FEEDBACK_PATHS.includes(url.pathname)) {
      const allowed = await appAllowed(request, env, sideLimiter(env));
      if (url.pathname === '/v1/feedback/replies') return repliesRoute(request, env, { allowed });
      if (url.pathname === '/v1/feedback/answer') return answerRoute(request, env, { allowed });
      const from = request.headers.get('cf-connecting-ip');
      return feedbackRoute(request, env, { allowed, ip: from ? senderKey(from, request.cf) : null });
    }
    if (url.pathname === '/v1/forget' && !await appAllowed(request, env, sideLimiter(env))) return slowDown();
    if (['/v1', '/v1/live', '/v1/env', '/v1/phone'].includes(url.pathname) && !await appAllowed(request, env)) return slowDown();
    if (request.method === 'POST' && url.pathname === '/v1/live') return live(request, env);
    if (request.method === 'POST' && url.pathname === '/v1/env') return envReport(request, env);
    if (request.method === 'POST' && url.pathname === '/v1/phone') return phoneReport(request, env);
    if (request.method === 'POST' && url.pathname === '/v1/forget') return forget(request, env);
    if (request.method !== 'POST' || url.pathname !== '/v1') return new Response('Pickroute stats. See the README.', { status: 404 });
    const b = await body(request);
    if (b instanceof Response) return b;
    const now = Date.now();
    const day = new Date(now).toISOString().slice(0, 10);
    // A version that can't be one (newer than the newest release, a made-up pre-release) is kept as 0.0.0-other (versions.js)
    b.app = await appVersion(env.DB, b.app, now);
    const dev = b.dev === true ? 1 : 0;
    const cc = request.cf && typeof request.cf.country === 'string' && COUNTRY.test(request.cf.country) ? request.cf.country : null;
    const hosting = !!(request.cf && HOSTING.has(request.cf.asn));

    // A report is kept with the start of its UTC hour, never the exact time: Cloudflare sees each request's IP and time, and an
    // exact time here would put that IP on the install ID. So the limit is per hour: as many reports as one every 10 minutes
    // (6), one more when it is marked exit (the app closing, the PC going to sleep or Windows signing out), so a short session
    // isn't lost. More is a loop or someone playing with the endpoint.
    const hour = hourOf(now);
    const recent = await env.DB.prepare('SELECT COUNT(*) AS n FROM pings WHERE id = ? AND ts = ?').bind(b.id, hour).first();
    if ((recent ? recent.n : 0) >= PER_HOUR + (b.exit === true ? 1 : 0)) return new Response('later', { status: 429 });

    // The same limit again inside the batch (one transaction), so reports sent at the same moment can't all pass on the reading
    // above: past it the day is NULL, the NOT NULL of pings.day refuses the row and the whole batch writes nothing (perHourRefused).
    // The same for an ID whose Delete my stats was asked and whose rows the cron is still deleting (forget_queue, src/forget.js):
    // a report under it landing between two of the cron's deletes left rows behind that nothing could find any more. The app
    // takes a new ID once Delete my stats is answered, so only a report already on its way meets this.
    const stmts = [
      env.DB.prepare(`INSERT INTO pings (rowid, day, ts, id, app, os, mode, link, minutes, country, dev) VALUES (${ANY_ROWID}, `
        + 'CASE WHEN (SELECT COUNT(*) FROM pings WHERE id = ? AND ts = ?) < ? AND NOT EXISTS (SELECT 1 FROM forget_queue WHERE id = ?) THEN ? END, ?, ?, ?, ?, ?, ?, ?, ?, ?)')
        .bind(b.id, hour, PER_HOUR + (b.exit === true ? 1 : 0), b.id, day, hour, b.id, b.app, word(b.os), word(b.mode), word(b.link), int(b.minutes, MAX_MINUTES), cc, dev),
    ];
    // Caps a little above what the app sends (it stops at 140 buttons and 90 counters with their bands, 30 errors). The good
    // names are picked before the cap, so junk first in the body can't push real counters out.
    // a name Object.prototype has (toString, __proto__...) is never kept: it broke the dashboard's sums
    let clicksKept = 0;
    let countRows = 0;   // counts has two indexes (and a third for id_install), so each of its rows writes 3
    for (const [table, obj, max, cap, ok] of [['clicks', b.clicks, 100000, contract.limits.clicks, (x) => NAME.test(x) && !(x in Object.prototype) && !NOT_COUNTED.has(x)], ['counts', b.counts, 1000000, contract.limits.counts, (x) => counterOk(x) && !(x in Object.prototype)]]) {
      if (!plain(obj)) continue;
      for (const [name, n] of Object.entries(obj).filter(([name, n]) => ok(name) && int(n, max) !== null).slice(0, cap)) {
        stmts.push(env.DB.prepare(`INSERT INTO ${table} (rowid, day, id, name, n, dev) VALUES (${ANY_ROWID}, ?, ?, ?, ?, ?)`).bind(day, b.id, name, Math.min(n, MAX_COUNT), dev));
        if (table === 'counts') countRows += name === 'id_install' ? 2 : 1;
        else clicksKept++;
      }
    }
    if (Array.isArray(b.errors))
      for (const e of b.errors.slice(0, contract.limits.errors))
        if (e && typeof e.type === 'string' && typeof e.at === 'string' && NAME.test(e.type) && LOCATION.test(e.at) && int(e.n, 100000) !== null)
          stmts.push(env.DB.prepare(`INSERT INTO errors (rowid, day, id, app, type, at, n, dev) VALUES (${ANY_ROWID}, ?, ?, ?, ?, ?, ?, ?)`).bind(day, b.id, b.app, e.type, e.at, Math.min(e.n, MAX_COUNT), dev));
    // beta.9 extras, kept as counters of this install-day: minutes per screen, moves between screens, the install's age band,
    // and whether it came from a hosting network (an online scanner, most likely)
    const extra = [];
    if (plain(b.screens))
      for (const [s, m] of Object.entries(b.screens).slice(0, 12)) if (SCREEN.test(s) && int(m, MAX_MINUTES) !== null && m > 0) extra.push([`scr_${s}`, m]);
    if (plain(b.paths))
      for (const [p, n] of Object.entries(b.paths).slice(0, 60)) {
        const [from, to, more] = p.split('>');
        if (more === undefined && SCREEN.test(from || '') && SCREEN.test(to || '') && from !== to && int(n, 10000) && `path_${from}_${to}`.length <= 48) extra.push([`path_${from}_${to}`, Math.min(n, MAX_COUNT)]);   // the same cap as every count
      }
    if (typeof b.age === 'string' && Object.hasOwn(AGES, b.age)) extra.push([`age_${AGES[b.age]}`, 1]);
    if (hosting) extra.push(['net_dc', 1]);
    // beta.9: the ID is kept per install (before, new every day). Marked, so the dashboard counts returns only for these IDs.
    if (b.idk === 'install') extra.push(['id_install', 1]);
    // v4: a report sent at close, sleep or sign-out, so the dashboard can say what share of the reports arrive that way
    if (b.exit === true) extra.push(['rep_exit', 1]);
    // Mobile data today in a band, and the regions turned off on the Regions page (Valve's public codes, like fra)
    if (DATA.includes(b.data)) extra.push([`data_${b.data}`, 1]);
    if (Array.isArray(b.regions))
      for (const r of [...new Set(b.regions)].slice(0, 60)) if (typeof r === 'string' && REGION.test(r)) extra.push([`reg_${r}`, 1]);
    // Days open in the last 7 (counted on the PC) and the settings changed from their factory value, by name
    if (Number.isInteger(b.active7) && b.active7 >= 1 && b.active7 <= 7) extra.push([`act_${b.active7}`, 1]);
    if (Array.isArray(b.settings))
      for (const s of [...new Set(b.settings)].slice(0, SETTINGS.size)) if (typeof s === 'string' && SETTINGS.has(s)) extra.push([`set_${s}`, 1]);
    for (const [name, n] of extra) {
      stmts.push(env.DB.prepare(`INSERT INTO counts (rowid, day, id, name, n, dev) VALUES (${ANY_ROWID}, ?, ?, ?, ?, ?)`).bind(day, b.id, name, n, dev));
      countRows += name === 'id_install' ? 2 : 1;
    }
    // pings has two indexes, clicks and errors one, counts two more (countRows): 3 rows for the ping, 2 for each other row, 1 more a
    // count (and one more for id_install). Measured against D1's rows_written in test/orcamentos.test.mjs: never under it
    let cost = 3 + 2 * (stmts.length - 1) + countRows;
    // 1.2.0: a report with a minute, an account or a click makes the install real for Agora (liveReal's rule): it marks the
    // install's live row, kept under the ID's key (src/livekey.js), so the dashboard never joins the live table to the reports
    const real = (int(b.minutes, MAX_MINUTES) ?? 0) >= 1 || (plain(b.counts) && (int(b.counts.accounts, 1000000) ?? 0) >= 1)
      || clicksKept > 0;
    const lk = real ? await liveKey(env.LIVE_SALT, b.id) : null;
    if (lk) {
      await liveReady(env.DB);
      stmts.push(env.DB.prepare('UPDATE live SET real = 1 WHERE id = ? AND real = 0').bind(lk));
      cost += 1;
    }
    // The heat map, added into the day's totals without the ID. Not from hosting networks: a scanner clicking around isn't a person.
    if (Array.isArray(b.heat) && !hosting)
      for (const h of b.heat.slice(0, contract.limits.heat)) {
        if (!Array.isArray(h) || h.length !== 4) continue;
        const [s, kind, cell, n] = h;
        if (typeof s !== 'string' || !SCREEN.test(s) || !['c', 'd', 'r'].includes(kind) || !cellOk(cell) || !int(n, 10000)) continue;
        stmts.push(env.DB.prepare('INSERT INTO heat (day, app, screen, kind, cell, n, dev) VALUES (?, ?, ?, ?, ?, ?, ?) '
          + 'ON CONFLICT (day, app, screen, kind, cell, dev) DO UPDATE SET n = n + excluded.n').bind(day, b.app, s, kind, cell, Math.min(n, MAX_HEAT), dev));
        cost += 2;
      }
    // An install with nothing before today counts against NEW_ROWS too (one read on pings_id_ts).
    // IDs seeded the day before a flood count as here already. Left so on purpose: asking for
    // two days would send a real install's second day to the new share too, and a flood planned a day ahead is rare
    const seen = await env.DB.prepare('SELECT 1 AS y FROM pings WHERE id = ? AND day < ? LIMIT 1').bind(b.id, day).first();
    return withinBudget(env, day, stmts, cost, seen ? 'report' : 'new');
  },
};
