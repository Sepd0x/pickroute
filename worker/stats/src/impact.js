// The dashboard's "Impact" block (/api/impact): how many people use the app, said the usual ways (active per day, per 7 days and
// per 30 days, each against the period before), new against returning, the highest number at the same time today and ever, the
// versions in use and the countries of the people who use it. Only counts leave here: never an install ID, never a list of them.
// UTC days, like the brief (day_basis utc). Read from the kept days only (keptFrom), the developer's PCs left out (who).

import { who, compareVersions, COUNTED_FROM } from './api.js';
import { keptFrom } from './retain.js';
import { readChecks } from './latest.js';
import { readFirst, readApps, perDay, ownMap, peopleOf, goodAppDay } from './totals.js';

const ymd = (t) => new Date(t).toISOString().slice(0, 10);
const addD = (d, n) => ymd(Date.parse(d + 'T00:00:00Z') + n * 864e5);
const noTable = (e) => /no such table/i.test(String(e && e.message));
// The daily series the page draws: the last SERIES_DAYS complete days and today
export const SERIES_DAYS = 60;
// The oldest kept day the chart reads (a broken row with a year far back would make a chart of thousands of days)
export const HISTORY_YEARS = 10;

/**
 * Everything the block needs, worked out from one read of pings (one row per install and day), one of the first starts and one of
 * the live samples. now = the time it is for; clock = the real time (which days are still kept).
 */
export async function impact(db, { now, dev = false, exclude = [], clock = now }) {
  const W = who(dev, exclude);
  const today = ymd(now), kept = keptFrom(clock);
  const all = async (sql, args) => { try { return (await db.prepare(sql).bind(...args).all()).results ?? []; } catch (e) { if (noTable(e)) return []; throw e; } };
  // 17 Dec.: the apps used per day, with stats or not (series.all), from the counts with no ID of the series' days (totals.js peopleOf,
  // as the brief's series.people). The developer's PCs and dev builds come off them: read in the same pass over pings as the rest
  // (one read of the days, not two), kept apart by dev and ID here
  const ids = new Set((exclude || []).filter((x) => /^[0-9a-f]{32}$/.test(x)));
  const from = addD(today, -SERIES_DAYS);
  const [pingDays, firsts, acc, clk, peak, UC, FD, KA] = await Promise.all([
    // One row per install-day: the newest report of the day gives its version and country (SQLite: the bare columns come from MAX's row)
    // w = 1 for the reports the view counts (who()), 0 for the rest: each side grouped by install and day as before (one row per
    // install-day, minutes added across its reports); apps = the day's versions, for the highest as readOwn has it (MAX(app)) for the developer's PCs; not a second MAX(), which
    // would leave the bare columns' row to SQLite
    all(`SELECT day, id, (CASE WHEN ${W.sql} THEN 1 ELSE 0 END) AS w, MAX(ts) AS ts, app, GROUP_CONCAT(DISTINCT app) AS apps, country, MIN(COALESCE(SUM(minutes), 0), 1440) AS m FROM pings WHERE day >= ? AND day <= ? GROUP BY day, id, w`, [...W.args, kept, today]),
    all(`SELECT day, id FROM counts WHERE ${W.sql} AND name = 'first_start' AND n > 0 AND day >= ? AND day <= ? GROUP BY day, id`, [...W.args, kept, today]),
    // What makes an install-day real, as the summary has it (api.js): an account, a click or a minute
    all(`SELECT DISTINCT day, id FROM counts WHERE ${W.sql} AND name = 'accounts' AND n >= 1 AND day >= ? AND day <= ?`, [...W.args, kept, today]),
    all(`SELECT DISTINCT day, id FROM clicks WHERE ${W.sql} AND day >= ? AND day <= ?`, [...W.args, kept, today]),
    all('SELECT hour, n, game, prot FROM live_hourly WHERE dev = ? ORDER BY n DESC, hour DESC LIMIT 1', [dev ? 1 : 0]),
    dev ? null : readChecks(db, from, today),
    dev ? null : readFirst(db, from, today),
    // 17 Dec.: the apps per day the daily tally kept (totals.js APPS_KEY), for the days before the series: one memo row
    dev ? null : readApps(db),
  ]);
  const days = pingDays.filter((r) => Number(r.w) === 1);
  // readOwn's rows from the same read: one per install and day (an excluded ID with dev 0 and dev 1 reports the same day is one)
  const ownBy = new Map();
  if (!dev) for (const r of pingDays) if (r.day >= from && Number(r.w) === 0) ownBy.set(`${r.day}|${r.id}`, { day: r.day, ex: ids.has(r.id) ? 1 : 0, app: String(r.apps || r.app).split(',').reduce((a, x) => (x > a ? x : a), ''), n: 1 });
  const k = (r) => `${r.day}|${r.id}`;
  const other = new Set([...acc.map(k), ...clk.map(k)]);
  const rows = days.filter((r) => r.m >= 1 || other.has(k(r)));
  const noId = dev || !Array.isArray(UC) ? null : { checks: perDay(UC), firsts: Array.isArray(FD) && FD.length ? perDay(FD) : null, own: ownMap([...ownBy.values()]) };
  return impactFrom({ rows, firsts, peak: peak[0] || null, today, kept, noId, keptApps: KA });
}

/**
 * 17 Dec.: every app per day from the first day measured to today: the kept days (the tally's row) with the series' days written over
 * them (worked out now, from the reports still kept). { days, values, fresh, basis, checksFrom, firstFrom } with the start of each
 * count read from the days themselves; null without series.all (no update-check table, or the developer's own view).
 */
export function historyOf(all, days, kept, today) {
  if (!all) return null;
  const m = new Map();
  for (const [d, v] of Object.entries(kept && typeof kept === 'object' ? kept : {})) {
    // a broken kept row (memo data is read as hostile) is left out; and nothing older than HISTORY_YEARS
    if (goodAppDay(d, v) && d < today && d >= addD(today, -366 * HISTORY_YEARS)) m.set(d, [Number(v[0]), v[1], v[2] == null ? null : Number(v[2])]);
  }
  days.forEach((d, i) => { if (all.basis[i] != null) m.set(d, [all.values[i], all.basis[i], all.fresh[i]]); });
  if (!m.size) return null;
  const out = { days: [], values: [], fresh: [], basis: [] };
  for (let d = [...m.keys()].sort()[0]; d <= today; d = addD(d, 1)) {
    const v = m.get(d);
    out.days.push(d); out.values.push(v ? v[0] : null); out.basis.push(v ? v[1] : null); out.fresh.push(v ? v[2] : null);
  }
  out.checksFrom = out.days.find((_, i) => out.basis[i] && out.basis[i] !== 'stats') ?? null;
  out.firstFrom = out.days.find((_, i) => out.basis[i] === 'split') ?? null;
  return out;
}

/**
 * 17 Dec.: the apps used on each day of the series, with stats or not: values (null: not measured), fresh (the first opens, from
 * the first day they were counted; null before) and basis: 'stats' before the update checks were counted (only the installs with
 * stats), 'total' while there were checks but no first-open count (no split between new and returning), 'split' from then on.
 * The same per day as the brief's series.people (peopleOf), so the Resumo and the Impact never say two numbers for one day.
 */
export function appsByDay({ days, byDay, dataFrom, noId }) {
  if (!noId || !noId.checks) return null;
  const { checks, firsts, own } = noId;
  const checksFrom = [...checks.keys()].sort()[0] ?? null;
  const firstFrom = firsts ? [...firsts].filter(([, n]) => n > 0).map(([d]) => d).sort()[0] ?? null : null;
  const out = { values: [], fresh: [], basis: [], checksFrom, firstFrom };
  for (const d of days) {
    const ids = byDay.get(d) || new Map();
    const measured = !dataFrom || d >= dataFrom;
    if (checksFrom && d >= checksFrom) {
      let counted = 0;
      for (const app of ids.values()) if (compareVersions(String(app), COUNTED_FROM) >= 0) counted++;
      const split = !!firstFrom && d >= firstFrom, first = firsts ? firsts.get(d) || 0 : 0;
      const v = peopleOf({ users: ids.size, usersCounted: counted, checks: checks.get(d) || 0, first, own: own.get(d) || 0 });
      out.values.push(v); out.fresh.push(split ? Math.min(first, v) : null); out.basis.push(split ? 'split' : 'total');
    } else {
      out.values.push(measured ? ids.size : null); out.fresh.push(null); out.basis.push(measured ? 'stats' : null);
    }
  }
  return out;
}

/** The same from rows already read (the tests give them straight). Pure. noId: the counts with no ID ({ checks, firsts, own } Maps). */
export function impactFrom({ rows, firsts, peak = null, today, kept, noId = null, keptApps = null }) {
  const byDay = new Map();   // day -> Set of ids
  for (const r of rows) { if (!byDay.has(r.day)) byDay.set(r.day, new Set()); byDay.get(r.day).add(r.id); }
  const firstDay = new Map();   // id -> the day of its first start (the earliest one kept)
  for (const f of firsts) if (!firstDay.has(f.id) || f.day < firstDay.get(f.id)) firstDay.set(f.id, f.day);
  const dataFrom = [...byDay.keys()].sort()[0] || null;
  // Distinct installs from day a to day b (both in)
  const distinct = (a, b) => { const s = new Set(); for (const [d, ids] of byDay) if (d >= a && d <= b) for (const id of ids) s.add(id); return s; };
  const yesterday = addD(today, -1);
  // A window and the one before it, both complete days; covered = how many of the days before had data kept (a period before
  // the first report is not "0 people", it is not measured)
  const period = (len) => {
    const b = yesterday, a = addD(b, -(len - 1)), pb = addD(a, -1), pa = addD(pb, -(len - 1));
    const cur = distinct(a, b), prev = distinct(pa, pb);
    const from = dataFrom && dataFrom > kept ? dataFrom : kept;
    const covered = Math.max(0, Math.min(len, daysBetween(from > pa ? from : pa, pb) + 1));
    let fresh = 0;
    for (const id of cur) { const f = firstDay.get(id); if (f && f >= a && f <= b) fresh++; }
    return { from: a, to: b, n: cur.size, prev: prev.size, prevFrom: pa, prevTo: pb, prevCovered: covered, prevComplete: covered === len, new: fresh, returning: cur.size - fresh };
  };
  // Active per day, as the average of the 7 complete days (one day is too few to compare), and yesterday on its own
  const avg = (a, b) => { let s = 0, k = 0; for (let d = a; d <= b; d = addD(d, 1)) { s += byDay.get(d)?.size || 0; k++; } return k ? s / k : 0; };
  const w7 = period(7), w30 = period(30);
  const dau = { yesterday: byDay.get(yesterday)?.size || 0, avg7: round1(avg(w7.from, w7.to)), prevAvg7: round1(avg(w7.prevFrom, w7.prevTo)), prevComplete: w7.prevComplete, today: byDay.get(today)?.size || 0 };

  // The series: per day, active, new (first start that day), returning, and the distinct installs of the 7 and 30 days to it
  const series = { days: [], active: [], new: [], returning: [], wau: [], mau: [] };
  const start = addD(today, -SERIES_DAYS);
  for (let d = start; d <= today; d = addD(d, 1)) {
    const ids = byDay.get(d) || new Set();
    let fresh = 0;
    for (const id of ids) if (firstDay.get(id) === d) fresh++;
    const measured = !dataFrom || d >= dataFrom;
    series.days.push(d);
    series.active.push(measured ? ids.size : null);
    series.new.push(measured ? fresh : null);
    series.returning.push(measured ? ids.size - fresh : null);
    // A rolling window that reaches before the first report is only partly measured: null, so it never reads as growth
    series.wau.push(dataFrom && addD(d, -6) >= dataFrom ? distinct(addD(d, -6), d).size : null);
    series.mau.push(dataFrom && addD(d, -29) >= dataFrom ? distinct(addD(d, -29), d).size : null);
  }
  // The apps used per day, with stats or not (null without the update-check table, or for the developer's own view)
  const appOf = new Map();   // day -> Map id -> the version of its newest report that day
  for (const r of rows) { if (!appOf.has(r.day)) appOf.set(r.day, new Map()); const m = appOf.get(r.day), o = m.get(r.id); if (o == null || (r.ts ?? 0) >= (o.ts ?? 0)) m.set(r.id, { app: r.app, ts: r.ts }); }
  series.all = appsByDay({ days: series.days, byDay: new Map([...appOf].map(([d, m]) => [d, new Map([...m].map(([id, x]) => [id, x.app]))])), dataFrom, noId });
  series.history = historyOf(series.all, series.days, keptApps, today);
  // The highest active day kept (complete days only)
  let best = null;
  for (const [d, ids] of byDay) if (d < today && (!best || ids.size > best.n || (ids.size === best.n && d > best.day))) best = { day: d, n: ids.size };

  // Versions in use and countries: each install once, by its newest report of the last 7 complete days (versions) and 30 complete
  // days (countries), the same days as Por semana and Por mês next to them (with today in, the two said different numbers)
  const newest = (a) => { const m = new Map(); for (const r of rows) if (r.day >= a && r.day <= yesterday && (!m.has(r.id) || r.ts > m.get(r.id).ts)) m.set(r.id, r); return [...m.values()]; };
  const tally = (list, key) => { const m = new Map(); for (const r of list) { const k = key(r) || '?'; m.set(k, (m.get(k) || 0) + 1); } return [...m].map(([name, n]) => ({ name, n })).sort((x, y) => y.n - x.n || String(x.name).localeCompare(String(y.name))); };
  const v7 = newest(addD(today, -7)), c30 = newest(addD(today, -30));
  return {
    today, yesterday, dataFrom,
    dau, wau: w7, mau: w30,
    stickiness: w30.n ? { value: round3(dau.avg7 / w30.n), avg7: dau.avg7, mau: w30.n } : null,
    bestDay: best,
    peakEver: peak && peak.n > 0 ? { n: peak.n, inGame: peak.game, protectedN: peak.prot, at: new Date(peak.hour * 3600_000).toISOString() } : null,
    versions: { from: addD(today, -7), to: yesterday, of: v7.length, list: tally(v7, (r) => r.app) },
    countries: { from: addD(today, -30), to: yesterday, of: c30.length, list: tally(c30, (r) => r.country) },
    series,
  };
}

const daysBetween = (a, b) => Math.round((Date.parse(b + 'T00:00:00Z') - Date.parse(a + 'T00:00:00Z')) / 864e5);
const round1 = (x) => Math.round(x * 10) / 10;
const round3 = (x) => Math.round(x * 1000) / 1000;
