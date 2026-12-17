// Numbers since the start, for the top of the dashboard page: installs since the start, countries, records and the next milestone.
// The rows with an install ID go after RETAIN_DAYS (retain.js), so a count "since the start" can't be read from them. Once a day
// (TALLY_CRON, its own run) the dashboard Worker adds up what it needs into memo rows under "keep|": new installs per UTC day
// (no ID), the country codes ever seen (no ID) and the records with their date. Only counts, codes and maxima, never an ID, so
// Delete my stats has nothing to find here. pruneMemo leaves keep| rows alone; each run writes them again over the old ones.
//
// Everyone, also who sends no stats (the signals with no ID, latest.js and the first-open count of 1.2.3):
//   people on day D = update checks of D (1.1.0 or newer, one a day per install at most)
//                   + installs with stats on a version before 1.1.0 that day (they never ask the Worker for updates)
//                   + first opens of D (a new install's first day has no check through the Worker)
//                   - the developer's PCs and dev builds that reported on D (EXCLUDE_IDS and dev = 1, one each: their checks and
//                     first opens are in the counts with no ID too)
// and never fewer than the installs with stats that day.

import { readOpen, readChecks, OPEN_WINDOW_MS } from './latest.js';
import { summary, compareVersions, COUNTED_FROM } from './api.js';
import { lastRolled } from './roll.js';
import { MEMO_TABLE } from './memo.js';

export const KEEP = 'keep|';
export const FIRSTS_KEY = 'keep|firsts-by-day';
export const COUNTRIES_KEY = 'keep|countries-ever';
// 16 Dec.: a new row. The records under 'keep|records' came from the signals with no ID, with the developer's PCs and the test
// machines in them, and records only go up: that row is never read again. 'keep|records-2' (16 Dec., the live count only, no rule
// for release days) is left behind the same way.
export const RECORDS_KEY = 'keep|records-3';
// 16 Dec.: "at once" counts every app open again (the open windows, no ID), from this UTC day on (the days before were read with the
// developer's PCs and test machines in, by a rule that no longer holds).
export const OPEN_RECORD_FROM = '2026-12-16';
// The UTC days a release was made, published or changed on GitHub (created_at, published_at, updated_at of each release, drafts and
// pre-releases in), kept by the dashboard's cron as it reads the releases (latest.js refreshTags). The install tests' clean VMs open
// the app on those days and the next, so the record at once leaves out each of them and the day after (recordSkip).
export const RELEASE_DAYS_KEY = 'keep|release-days';
// 17 Dec.: the apps used on each complete UTC day, with stats or not, and the base each was counted on (no ID): { 'YYYY-MM-DD':
// [apps, basis, new | null] }, basis 'stats' (before the update checks were counted: only the installs with stats), 'total' (checks,
// no first-open count yet) or 'split' (new = the first opens). The Impact's chart reads it for the days the pings no longer have.
export const APPS_KEY = 'keep|apps-by-day';
// Release days kept: the last 120 (more than the 90 days of open windows the first tally reads)
export const RELEASE_DAYS_KEPT = 120;
// The daily run of the tally, apart from the 03:07 cleanup so each has the free plan's queries a run to itself (wrangler.dashboard.jsonc)
export const TALLY_CRON = '37 3 * * *';
// The next milestone of the installs since the start
export const MILESTONES = [100, 250, 500, 1000, 2500, 5000, 10000, 25000, 50000, 100000, 250000, 500000, 1000000];
// The first opens of a day are shown as "100+" from here (the Worker counts up to FIRST_CAP a day and channel)
export const FIRST_SHOW_CAP = 100;
const FIRST_DAYS_DDL_NAME = 'first_days';

const ymd = (t) => new Date(t).toISOString().slice(0, 10);
const noTable = (e) => /no such table/i.test(String(e && e.message));
const CODE = /^[A-Z]{2}$/;

/** 1.2.3 (the stats Worker's /v1/first): the first opens per UTC day and channel from <from> on. Null when the table isn't there yet. */
export async function readFirst(db, from, until = null) {
  try {
    return (await db.prepare(`SELECT day, ch, n FROM ${FIRST_DAYS_DDL_NAME} WHERE day >= ?${until ? ' AND day <= ?' : ''} ORDER BY day`).bind(...(until ? [from, until] : [from])).all()).results ?? [];
  } catch (e) { if (noTable(e)) return null; throw e; }
}

/** Rows [{ day, ch, n }] as a Map day -> stable + test (null stays null: no table). */
export function perDay(rows) {
  if (!Array.isArray(rows)) return null;
  const m = new Map();
  for (const r of rows) if (r.ch === 'stable' || r.ch === 'test') m.set(r.day, (m.get(r.day) || 0) + (Number(r.n) || 0));
  return m;
}

/**
 * The open-app windows [{ at, ch, n }] as the highest window of each UTC day: stable and test of the same window added up first,
 * then the biggest window of the day. Map day -> { n, at } (at in ms). Windows at or after <before> (the one still running) are left out.
 */
export function dayPeaks(rows, before = Infinity) {
  const w = new Map();
  for (const r of Array.isArray(rows) ? rows : []) {
    if (r.ch !== 'stable' && r.ch !== 'test') continue;
    const at = Number(r.at);
    if (!(at < before)) continue;
    w.set(at, (w.get(at) || 0) + (Number(r.n) || 0));
  }
  const out = new Map();
  for (const [at, n] of w) { const d = ymd(at), x = out.get(d); if (!x || n > x.n) out.set(d, { n, at }); }
  return out;
}

/**
 * People on one day: update checks + first opens - the developer's own installs that reported that day (one each), + installs with
 * stats before 1.1.0, never fewer than those with stats (who are never the developer's: the summary leaves those out).
 */
export function peopleOf({ users = 0, usersCounted = 0, checks = 0, first = 0, own = 0 }) {
  return Math.max(users, Math.max(0, (checks || 0) + (first || 0) - (own || 0)) + Math.max(0, users - usersCounted));
}

// The most installs of the developer taken off one day. dev = 1 comes from the report itself, so anyone can send reports marked dev
// with made-up IDs: without a cap they could take the people of a day down to those with stats. The IDs of EXCLUDE_IDS (a secret)
// always come off; dev = 1 from other IDs only up to this many in all (the developer's PCs and test machines were 8 on the busiest day).
export const OWN_DAY_CAP = 8;

/**
 * The developer's PCs (EXCLUDE_IDS) and dev builds (dev = 1) that reported on each UTC day from <from> on, one row per install-day
 * added up: [{ day, ex, app, n }], ex = 1 for the IDs of EXCLUDE_IDS, app the newest version that day. Only counts go out, never an
 * ID. Null when there is no pings table.
 */
export async function readOwn(db, from, exclude = [], until = null) {
  const q = exclude.map(() => '?').join(',');
  const ex = exclude.length ? `MAX(CASE WHEN id IN (${q}) THEN 1 ELSE 0 END)` : '0';
  const sql = `SELECT day, ex, app, COUNT(*) AS n FROM (SELECT day, id, ${ex} AS ex, MAX(app) AS app FROM pings WHERE day >= ?${until ? ' AND day <= ?' : ''}`
    + ` AND (dev = 1${exclude.length ? ` OR id IN (${q})` : ''}) GROUP BY day, id) GROUP BY day, ex, app`;
  try {
    return (await db.prepare(sql).bind(...exclude, from, ...(until ? [until] : []), ...exclude).all()).results ?? [];
  } catch (e) { if (noTable(e)) return null; throw e; }
}
/** A version that can make an update check through the Worker (1.1.0 on; a test exe newer than every tag reports 0.0.0-other). */
const canCheck = (app) => String(app) === '0.0.0-other' || compareVersions(String(app), COUNTED_FROM) >= 0;
/**
 * readOwn's rows as a Map day -> installs to take off: the EXCLUDE_IDS ones, then dev = 1 up to OWN_DAY_CAP in all; only versions
 * that can make a check (an old version never asked the Worker, so taking it off would take off someone else). Empty without rows.
 */
export function ownMap(rows) {
  const by = new Map();
  for (const r of Array.isArray(rows) ? rows : []) {
    if (!canCheck(r.app)) continue;
    const x = by.get(r.day) || by.set(r.day, { ex: 0, dev: 0 }).get(r.day);
    x[Number(r.ex) ? 'ex' : 'dev'] += Number(r.n) || 0;
  }
  return new Map([...by].map(([d, x]) => [d, x.ex + Math.min(x.dev, Math.max(0, OWN_DAY_CAP - x.ex))]));
}

/** A kept day [fresh, first] as new installs: the first opens when they were counted that day, never fewer than those with stats. */
export const newOf = (x) => (Array.isArray(x) ? (x[1] == null ? x[0] || 0 : Math.max(x[0] || 0, x[1])) : 0);

/**
 * The kept days { 'YYYY-MM-DD': [fresh, first|null] } with the summary's days written over them up to <until> (a day already kept
 * is replaced, never added to: the same day read twice counts once). fresh = new installs with stats (the stats notice accepted
 * that day); first = first opens of every install (null before the first-open count existed).
 */
export function mergeFirsts(kept, days, firsts, until) {
  const out = { ...(kept && typeof kept === 'object' ? kept : {}) };
  for (const x of days || []) {
    if (!x || !x.date || x.date > until) continue;
    const f = firsts ? firsts.get(x.date) ?? 0 : null;
    const old = out[x.date];
    // A first-open count kept from before stays when this read has no table (it is never thrown away)
    out[x.date] = [x.fresh || 0, f != null ? f : Array.isArray(old) ? old[1] ?? null : null];
  }
  if (firsts) for (const [d, n] of firsts) if (d <= until && !out[d]) out[d] = [0, n];
  return Object.fromEntries(Object.entries(out).sort((a, b) => (a[0] < b[0] ? -1 : 1)));
}

/** The installs since the start from the kept days: the sum, the first day kept and the first day with first opens. */
export function installsEver(firsts) {
  const days = Object.keys(firsts || {}).sort();
  const any = days.some((d) => newOf(firsts[d]) > 0);
  if (!any) return { value: null, since: null, first_opens_from: null, reason: 'no_source_rows' };
  return { value: days.reduce((s, d) => s + newOf(firsts[d]), 0), since: days.find((d) => newOf(firsts[d]) > 0),
    first_opens_from: days.find((d) => (firsts[d][1] || 0) > 0) ?? null };
}

/** The next milestone and how many are left, with the day the one before was passed (null without a total). */
export function milestone(total, firsts) {
  if (total == null) return { next: null, left: null, prev: null, prev_on: null };
  const next = MILESTONES.find((m) => m > total) ?? null;
  const prev = [...MILESTONES].reverse().find((m) => m <= total) ?? null;
  let prev_on = null;
  if (prev != null) { let s = 0; for (const d of Object.keys(firsts || {}).sort()) { s += newOf(firsts[d]); if (s >= prev) { prev_on = d; break; } } }
  return { next, left: next == null ? null : next - total, prev, prev_on };
}

/** The country codes ever seen, merged with new ones: two capital letters, each once, sorted ("?" and anything else left out). */
export function mergeCountries(kept, codes) {
  return [...new Set([...(Array.isArray(kept) ? kept : []), ...(codes || [])].filter((c) => CODE.test(String(c))))].sort();
}

/**
 * Records only go up: for each one the bigger of the kept and the new; a tie keeps the kept one (the first day it was reached).
 * people_day = { n, day }; at_once = { n, at (ISO), source: 'open' | 'live' }. A record of 0 is no record.
 */
export function mergeRecords(kept, cand) {
  const out = {};
  for (const k of ['people_day', 'at_once']) {
    const a = kept && kept[k] && kept[k].n > 0 ? kept[k] : null, b = cand && cand[k] && cand[k].n > 0 ? cand[k] : null;
    out[k] = a && b ? (b.n > a.n ? b : a) : a || b || null;
  }
  return out;
}

export const APP_BASES = new Set(['stats', 'total', 'split']);
// The most apps a day a kept day may say (well above the Worker's caps): a bigger number is a broken row, not a day
export const APPS_DAY_MAX = 10_000_000;
/** A kept day of APPS_KEY that can be drawn: a real UTC day, [apps (0 to APPS_DAY_MAX), a known base, new or null]. */
export function goodAppDay(d, v) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(d) || Number.isNaN(Date.parse(d + 'T00:00:00Z')) || ymd(Date.parse(d + 'T00:00:00Z')) !== d) return false;
  if (!Array.isArray(v) || !APP_BASES.has(v[1])) return false;
  const n = Number(v[0]), f = v[2] == null ? 0 : Number(v[2]);
  return v[0] !== null && Number.isFinite(n) && n >= 0 && n <= APPS_DAY_MAX && Number.isFinite(f) && f >= 0;
}

/**
 * The kept apps per day with this read's days written over them up to <until> (a day read again is replaced, never added to).
 * days: the summary's [{ date, users, usersCounted }]; checks, firsts, own: Maps day -> n (perDay, ownMap). The count of every app
 * starts on the first day with update checks (kept or read), the split on the first with first opens: the same rule and numbers as
 * the Impact's series.all (impact.js appsByDay). Days before the first one measured are left out (not measured is not 0 apps).
 * Without the update-check table (checks null) the kept days stay as they were.
 */
export function mergeApps(kept, { days = [], checks = null, firsts = null, own = null, until, truncated = false }) {
  const out = Object.fromEntries(Object.entries(kept && typeof kept === 'object' && !Array.isArray(kept) ? kept : {}).filter(([d, v]) => goodAppDay(d, v)));
  if (!checks) return out;
  const keptDays = Object.keys(out).sort();
  const firstOf = (list) => list.sort()[0] ?? null;
  const pick = (a, b) => (a && b ? (a < b ? a : b) : a || b);
  const checksFrom = pick(firstOf(keptDays.filter((d) => out[d][1] !== 'stats')), firstOf([...checks.keys()]));
  const firstFrom = pick(firstOf(keptDays.filter((d) => out[d][1] === 'split')), firsts ? firstOf([...firsts].filter(([, n]) => n > 0).map(([d]) => d)) : null);
  // A read cut at the row limit (summary truncated) lost its oldest days: only its last 7 are written (the newest rows are kept)
  const read = (days || []).filter((x) => x && x.date && x.date <= until && (!truncated || x.date >= ymd(Date.parse(until + 'T00:00:00Z') - 6 * 864e5))).sort((a, b) => (a.date < b.date ? -1 : 1));
  const startRead = read.find((x) => (x.users || 0) > 0 || (checksFrom && x.date >= checksFrom))?.date ?? null;
  const from = pick(keptDays[0] ?? null, startRead);
  for (const x of read) {
    const d = x.date;
    if (!from || d < from) continue;
    if (checksFrom && d >= checksFrom) {
      const first = firsts ? firsts.get(d) || 0 : 0, split = !!firstFrom && d >= firstFrom;
      const v = peopleOf({ users: x.users || 0, usersCounted: x.usersCounted || 0, checks: checks.get(d) || 0, first, own: own ? own.get(d) || 0 : 0 });
      out[d] = [v, split ? 'split' : 'total', split ? Math.min(first, v) : null];
    } else out[d] = [x.users || 0, 'stats', null];
  }
  return Object.fromEntries(Object.entries(out).sort((a, b) => (a[0] < b[0] ? -1 : 1)));
}

/** The kept rows, parsed (null for a row that isn't there or can't be read). One read. */
export async function readKept(db) {
  let rows = [];
  try { rows = (await db.prepare('SELECT k, v FROM memo WHERE k >= ? AND k < ?').bind(KEEP, KEEP + '~').all()).results ?? []; } catch (e) { if (!noTable(e)) throw e; }
  const get = (k) => { const r = rows.find((x) => x.k === k); if (!r) return null; try { return JSON.parse(r.v); } catch { return null; } };
  return { firsts: get(FIRSTS_KEY), countries: get(COUNTRIES_KEY), records: get(RECORDS_KEY), releases: get(RELEASE_DAYS_KEY), apps: get(APPS_KEY) };
}

/** The kept apps per day alone ({} when there is none yet), for the Impact: one read of one memo row. */
export async function readApps(db) {
  try {
    const r = await db.prepare('SELECT v FROM memo WHERE k = ?').bind(APPS_KEY).first();
    const v = r ? JSON.parse(r.v) : null;
    return v && typeof v === 'object' && !Array.isArray(v) ? v : {};
  } catch (e) { if (noTable(e) || e instanceof SyntaxError) return {}; throw e; }
}

/** The UTC days of GitHub's releases list (each release's created_at, published_at and updated_at), sorted, each once. */
export function releaseDaysOf(list) {
  const out = new Set();
  for (const r of Array.isArray(list) ? list : []) for (const f of ['created_at', 'published_at', 'updated_at']) {
    const t = r && typeof r[f] === 'string' ? Date.parse(r[f]) : NaN;
    if (Number.isFinite(t)) out.add(ymd(t));
  }
  return [...out].sort();
}

/** The days the record at once leaves out: each release day and the day after (a VM test past UTC midnight). */
export function recordSkip(releaseDays) {
  const s = new Set();
  for (const d of Array.isArray(releaseDays) ? releaseDays : []) if (/^\d{4}-\d{2}-\d{2}$/.test(d)) { s.add(d); s.add(ymd(Date.parse(d + 'T00:00:00Z') + 864e5)); }
  return s;
}

/** The cron, with GitHub's releases list: the release days kept so far and these, the last RELEASE_DAYS_KEPT. Only goes up. */
export async function keepReleaseDays(db, list, now) {
  const K = await readKept(db);
  const from = ymd(now - RELEASE_DAYS_KEPT * 864e5);
  const days = [...new Set([...(Array.isArray(K.releases) ? K.releases : []), ...releaseDaysOf(list)])].filter((d) => /^\d{4}-\d{2}-\d{2}$/.test(d) && d >= from).sort();
  const put = () => db.prepare('INSERT INTO memo (k, at, stamp, v) VALUES (?, ?, NULL, ?) ON CONFLICT (k) DO UPDATE SET at = excluded.at, v = excluded.v').bind(RELEASE_DAYS_KEY, now, JSON.stringify(days)).run();
  try { await put(); } catch (e) { if (!noTable(e)) throw e; await db.prepare(MEMO_TABLE).run(); await put(); }
  return days;
}

/**
 * Candidates for the records. People in a day: only the installs with stats of each day (EXCLUDE_IDS and dev builds already off): the
 * update checks and first opens can't tell the developer's PCs or a test machine from a user, and a record never comes down.
 * At once (16 Dec.): every app open, with stats or not: the highest open window of each day from OPEN_RECORD_FROM on (openPeaks, a Map
 * day -> { n, at }), or the live peak with stats when higher (live: one { n, at } or a list, highest first). Never on a day of <skip>
 * (recordSkip: a release day and the next, when the install tests' clean VMs open the app), for both.
 */
export function recordCandidates({ days = [], openPeaks = null, live = null, until, skip = null }) {
  let people = null;
  for (const x of days) {
    if (x.date > until) continue;
    const n = x.users || 0;
    if (n > 0 && (!people || n > people.n)) people = { n, day: x.date };
  }
  const out = (d) => !!(skip && skip.has(d));
  const iso = (t) => new Date(t).toISOString().replace(/\.\d{3}Z$/, 'Z');
  let once = null;
  for (const [d, p] of openPeaks || []) if (d >= OPEN_RECORD_FROM && d <= until && !out(d) && p.n > 0 && (!once || p.n > once.n)) once = { n: p.n, at: iso(p.at), source: 'open' };
  const lv = (Array.isArray(live) ? live : live ? [live] : []).find((x) => x && x.n > 0 && !out(ymd(x.at)));
  if (lv && (!once || lv.n > once.n)) once = { n: lv.n, at: iso(lv.at), source: 'live' };
  return { people_day: people, at_once: once };
}

/**
 * The daily tally (TALLY_CRON): reads what it needs once and writes the three keep| rows. The first run reads the 90 days still kept
 * (RETAIN_DAYS), the next ones 30, which overlap: a day missed by a failed run is filled by the next. Only complete days (to
 * yesterday) are kept, so a day is written once it is over. Gives back what it wrote.
 */
export async function tally(db, now, { exclude = [] } = {}) {
  const today = ymd(now), yesterday = ymd(now - 864e5);
  const K = await readKept(db);
  // The first run, and the first with a new records or apps row, reads the 90 days still kept
  const period = K.firsts && K.records && K.apps ? 30 : 90;
  const from = ymd(now - (period - 1) * 864e5);
  const rolledTo = await lastRolled(db).catch(() => null);
  const [S, FD, LH, OW, UC, OD] = await Promise.all([
    summary(db, { period, f: { version: 'all', country: 'all', mode: 'all', link: 'all' }, dev: false, now, exclude, rolledTo, clock: now }),
    readFirst(db, from).catch(() => null),
    // The highest hours, so one on a release day can be passed over (recordSkip)
    db.prepare('SELECT hour, n FROM live_hourly WHERE dev = 0 AND n > 0 ORDER BY n DESC, hour LIMIT 100').all().then((r) => r.results ?? []).catch(() => []),
    // The open windows of the last 8 days (90 with a new records row), never before OPEN_RECORD_FROM
    readOpen(db, Math.max(Date.parse(OPEN_RECORD_FROM + 'T00:00:00Z'), now - (K.records ? 8 : 90) * 864e5)).catch(() => null),
    // 17 Dec.: the apps per day (APPS_KEY): the update checks (no ID) and the developer's installs that reported, of the same days
    readChecks(db, from, yesterday).catch(() => null),
    readOwn(db, from, exclude, yesterday).catch(() => null),
  ]);
  const firsts = Array.isArray(FD) && FD.length ? perDay(FD) : null;   // no row yet: not counted, never 0
  const days = (S.days || []).filter((x) => x.date < today);
  const kept = {
    firsts: mergeFirsts(K.firsts, days, firsts, yesterday),
    countries: mergeCountries(K.countries, (S.countries || []).map((c) => c.k)),
    records: mergeRecords(K.records, recordCandidates({ days, openPeaks: dayPeaks(OW, Math.floor(now / OPEN_WINDOW_MS) * OPEN_WINDOW_MS), live: LH.map((r) => ({ n: r.n, at: r.hour * 3600_000 })), until: yesterday, skip: recordSkip(K.releases) })),
    // OD null (no pings table): nothing comes off, as the Impact
    apps: mergeApps(K.apps, { days, checks: perDay(UC), firsts, own: ownMap(OD), until: yesterday, truncated: (S.truncated || []).length > 0 }),
  };
  const put = (k, v) => db.prepare('INSERT INTO memo (k, at, stamp, v) VALUES (?, ?, NULL, ?) ON CONFLICT (k) DO UPDATE SET at = excluded.at, v = excluded.v').bind(k, now, JSON.stringify(v));
  const all = () => db.batch([put(FIRSTS_KEY, kept.firsts), put(COUNTRIES_KEY, kept.countries), put(RECORDS_KEY, kept.records), put(APPS_KEY, kept.apps)]);
  try { await all(); } catch (e) { if (!noTable(e)) throw e; await db.prepare(MEMO_TABLE).run(); await all(); }
  return kept;
}
