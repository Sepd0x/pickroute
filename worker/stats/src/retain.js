// How long rows with an install ID are kept (pings, clicks, counts, errors, live, iday), on its own so the dashboard's cron
// (dashboard.js prune) and its reads (api.js summary) take the same number without importing each other.
// 28 Nov. 2026 (package I): 90 days, was 365. The daily cron deletes the days before RETAIN_DAYS ago; the added-up tables with no
// ID (heat, env, site, live_hourly, gh_daily, memo) stay.
export const RETAIN_DAYS = 90;

const ymd = (t) => new Date(t).toISOString().slice(0, 10);

/**
 * The oldest UTC day whose rows with an ID are still all there, by the real clock: the cron keeps the days from RETAIN_DAYS ago
 * on, and a day older than that may be half deleted (a run cut short by its row limit deletes pings last). No read with an ID
 * starts before it, so no number is made from a day that is going or gone.
 */
export function keptFrom(clock) { return ymd(clock - (RETAIN_DAYS - 1) * 864e5); }
