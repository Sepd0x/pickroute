// The app version a request says it comes from, kept only when it can be one: anyone can send a report, and a made-up version
// (99.0.0-free.skins.at.example.lol) used to go into every list by version and become "the newest" there. A version is kept when
//  - its pre-release part, if any, is one the project uses (beta.N, rc.N, alpha.N), and
//  - it is not newer than the newest release the dashboard's cron has seen (release_tags, stable or test; latest.js).
// Anything else is kept as OTHER_VERSION. Without fresh tags (the cron stopped, a new database) only the first rule applies.
// OTHER_VERSION has the shape of a version, so every place that sorts or compares versions still works, and it sorts below all of them.

import { compareVersions, TAGS_MAX_AGE } from './latest.js';

export const OTHER_VERSION = '0.0.0-other';
const PRE = /^(alpha|beta|rc)\.\d{1,4}$/;
const SHAPE = /^\d{1,6}\.\d{1,6}\.\d{1,6}(-[0-9A-Za-z.-]{1,30})?$/;
const bare = (t) => String(t).replace(/^v/, '');

/** The version kept for <v>, given the newest release tag (or null when none is known). */
export function knownVersion(v, newest) {
  if (typeof v !== 'string' || !SHAPE.test(v)) return OTHER_VERSION;
  const dash = v.indexOf('-');
  if (dash >= 0 && !PRE.test(v.slice(dash + 1))) return OTHER_VERSION;
  if (newest && compareVersions(v, newest) > 0) return OTHER_VERSION;
  return v;
}

// The newest tag per database, read at most every few minutes in this isolate (one D1 read, not one a request)
const memo = new WeakMap();
export const NEWEST_MEMO_MS = 5 * 60_000;

/** The newest of release_tags' fresh tags (without the v), or null. */
export async function newestRelease(db, now = Date.now()) {
  const m = memo.get(db);
  if (m && now - m.at < NEWEST_MEMO_MS) return m.v;
  let rows = [];
  try { rows = (await db.prepare('SELECT tag, at FROM release_tags').all()).results ?? []; } catch (e) { if (!/no such table/i.test(String(e && e.message))) throw e; }
  let v = null;
  for (const r of rows) {
    if (!r || typeof r.tag !== 'string' || now - r.at > TAGS_MAX_AGE || !SHAPE.test(bare(r.tag))) continue;
    if (!v || compareVersions(bare(r.tag), v) > 0) v = bare(r.tag);
  }
  memo.set(db, { at: now, v });
  return v;
}

/** <v> as it is kept: itself, or OTHER_VERSION (see the top of this file). */
export async function appVersion(db, v, now = Date.now()) {
  return knownVersion(v, await newestRelease(db, now));
}
