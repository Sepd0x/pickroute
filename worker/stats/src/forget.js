// Delete my stats in two steps. POST /v1/forget (index.js) only writes the ID down in forget_queue, with a few reads on indexes and
// one write, whatever the ID holds. The rows themselves are deleted by the dashboard Worker's cron (every 10 minutes), inside a
// number of writes a day it can never pass. Before, the request counted and deleted every row itself: an install with weeks of
// reports deleted tens of thousands of rows in one go (a delete is a write for D1, each row with its indexes), outside every day
// budget, and a refused request had already read all of them. A few such requests used up D1's free reads or writes of the day
// and every route stopped until midnight UTC.
//
// forget_queue: the ID, the oldest day it has a report on (first: installs that were here longer go first, so made-up IDs of today
// wait behind real ones) and the UTC day it was asked (at). No time finer than a day. The row goes when nothing is left under the ID.
// A short history is gone at the next run (minutes); months of daily use take several days of DRAIN_WRITES.

export const FORGET_QUEUE_TABLE = 'CREATE TABLE IF NOT EXISTS forget_queue (id TEXT PRIMARY KEY, first TEXT NOT NULL, at TEXT NOT NULL) WITHOUT ROWID';
// What the cron may delete for the queue in a UTC day (rows with their indexes, as D1 counts them), and the cleanups' writes a day
// altogether: the 90-day cleanup (dashboard.js prune) takes what the queue left of CLEANUP_WRITES, so the two together are the
// same 15,000 the sum of the day budgets already had for the cleanup alone (test/orcamentos.test.mjs). With a plan that allows
// more writes a day, these two numbers are the ones to raise.
export const DRAIN_WRITES = 13000;
export const CLEANUP_WRITES = 15000;
// IDs taken in one run (each is five deletes, and the free plan stops a run at 50 queries), and rows deleted by one statement
export const DRAIN_IDS = 4;
export const DRAIN_SLICE = 4000;
// A deleted row's writes: itself and each index entry (clicks and errors have one index, pings two, counts two and a third for
// one of its names, iday its key and one)
export const DRAIN_COST = { clicks: 2, counts: 4, errors: 2, iday: 3, pings: 3 };

const ymd = (t) => new Date(t).toISOString().slice(0, 10);
const noTable = (e) => /no such table/i.test(String(e && e.message));
export const drainKey = (day) => `${day}:drain`;
export const pruneKey = (day) => `${day}:prune`;

/** The writes the queue and the 90-day cleanup have used today: { drain, prune }. */
export async function cleanupUsed(db, day) {
  let rows = [];
  try { rows = (await db.prepare('SELECT day, rows FROM budget WHERE day IN (?, ?)').bind(drainKey(day), pruneKey(day)).all()).results ?? []; } catch (e) { if (!noTable(e)) throw e; }
  const of = (k) => Number(rows.find((r) => r.day === k)?.rows ?? 0);
  return { drain: of(drainKey(day)), prune: of(pruneKey(day)) };
}

/** <n> more writes on one of the two rows above. */
export async function addCleanup(db, key, n) {
  if (n > 0) await db.prepare('INSERT INTO budget (day, rows) VALUES (?, ?) ON CONFLICT (day) DO UPDATE SET rows = rows + excluded.rows').bind(key, n).run();
}

// One ID's rows, table by table. Clicks, counts and errors are found by the days the ID has reports on and the (day, id) indexes;
// the reports (pings) go after them, so a run cut short never leaves rows whose days can't be found any more; the written days
// (iday, roll.js) go last: a roll-up under way only writes an install's day while it still has a report on it.
const DAYS = 'SELECT DISTINCT day FROM pings WHERE id = ?';
const STEPS = [
  ...['clicks', 'counts', 'errors'].map((t) => [t, `SELECT rowid FROM ${t} WHERE day IN (${DAYS}) AND id = ?`, 2]),
  ['pings', 'SELECT rowid FROM pings WHERE id = ?', 1],
  ['iday', 'SELECT rowid FROM iday WHERE id = ?', 1],
];

/**
 * One run of the queue: the rows of the IDs waiting longest are deleted, one ID after the other, at most what is left of the day's
 * writes (DRAIN_WRITES for the queue, CLEANUP_WRITES with the 90-day cleanup). An ID with nothing left leaves the queue; one cut
 * short stays first for the next run. Returns { ids, writes, done }; an empty queue costs one read.
 */
export async function drainForget(db, now = Date.now(), { maxWrites = DRAIN_WRITES } = {}) {
  const out = { ids: 0, writes: 0, done: 0 };
  let ids;
  try { ids = ((await db.prepare(`SELECT id FROM forget_queue ORDER BY first, id LIMIT ${DRAIN_IDS}`).all()).results ?? []).map((r) => r.id); }
  catch (e) { if (noTable(e)) return out; throw e; }
  out.ids = ids.length;
  if (!ids.length) return out;
  const day = ymd(now);
  const used = await cleanupUsed(db, day);
  let left = Math.min(maxWrites - used.drain, CLEANUP_WRITES - used.drain - used.prune);
  const spend = (n) => { out.writes += n; left -= n; };
  try {
    for (const id of ids) {
      let whole = true;
      for (const [t, pick, args] of STEPS) {
        for (;;) {
          const take = Math.min(DRAIN_SLICE, Math.floor(left / DRAIN_COST[t]));
          if (take < 1) { whole = false; break; }
          let n = 0;
          try { n = Number((await db.prepare(`DELETE FROM ${t} WHERE rowid IN (${pick} LIMIT ${take})`).bind(...Array(args).fill(id)).run())?.meta?.changes ?? 0); }
          catch (e) { if (!noTable(e)) throw e; }
          spend(n * DRAIN_COST[t]);
          if (n < take) break;
        }
        // the next table only when this one is done
        if (!whole) break;
      }
      // the IDs behind wait for the next run: the one in front is never passed over
      if (!whole || left < 1) break;
      // A report that came in under the ID meanwhile keeps it waiting, and the next run takes that too
      const gone = Number((await db.prepare('DELETE FROM forget_queue WHERE id = ? AND NOT EXISTS (SELECT 1 FROM pings WHERE id = ?)').bind(id, id).run())?.meta?.changes ?? 0);
      out.done += gone;
      spend(gone);
    }
  } finally {
    // What was deleted is counted even when a later statement failed
    await addCleanup(db, drainKey(day), out.writes);
  }
  return out;
}
