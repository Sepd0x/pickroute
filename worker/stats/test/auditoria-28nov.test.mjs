// No read of rows with an install ID goes past the kept days (keptFrom, RETAIN_DAYS), no tags yet is kept too, and the estimate
// is never below what is counted.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { rollMissing } from '../src/roll.js';
import { keptFrom } from '../src/retain.js';
import { live, summary } from '../src/api.js';
import { readTags, forgetTagsMemo } from '../src/latest.js';
import { countingBlock } from '../src/brief.js';
import { sendLive } from './live-key.mjs';

const NOW = Date.UTC(2026, 10, 28, 15);
const DAY = 864e5;
const ymd = (ms) => new Date(ms).toISOString().slice(0, 10);
const ID = 'a'.repeat(32);
const F0 = { version: 'all', country: 'all', mode: 'all', link: 'all' };
function ping(db, age, id = ID) {
  const ts = NOW - age * DAY;
  db.raw.prepare("INSERT INTO pings (day, ts, id, app, minutes, dev) VALUES (?, ?, ?, '1.1.0', 20, 0)").run(ymd(ts), ts, id);
}

test('kept days: the day roll-up never writes a day older than the kept ones', async () => {
  const db = fakeD1();
  ping(db, 100);
  ping(db, 2);
  const days = await rollMissing(db, NOW, 1);
  assert.ok(days.length === 1 && days[0] >= keptFrom(NOW), days.join(','));
  assert.equal(db.raw.prepare('SELECT COUNT(*) AS n FROM iday WHERE day < ?').get(keptFrom(NOW)).n, 0);
});

test('kept days: a report past the kept days doesn\'t make a live signal real now', async () => {
  const db = fakeD1();
  ping(db, 100);
  assert.equal((await sendLive(db, ID, NOW)).status, 204);
  assert.equal((await live(db, { dev: false, now: NOW, peaks: async () => [] })).now, 0);
  ping(db, 1);   // a report of yesterday does, at the next signal (the rule is applied when the live row is written)
  assert.equal((await sendLive(db, ID, NOW + 5 * 60_000)).status, 204);
  assert.equal((await live(db, { dev: false, now: NOW + 5 * 60_000, peaks: async () => [] })).now, 1);
});

test('kept days: an id_install mark past the kept days changes nothing in the summary', async () => {
  const db = fakeD1();
  ping(db, 0);
  const opt = { period: 7, f: F0, dev: false, now: NOW };
  const before = JSON.stringify(await summary(db, opt));
  db.raw.prepare("INSERT INTO counts (day, id, name, n, dev) VALUES (?, ?, 'id_install', 1, 0)").run(ymd(NOW - 100 * DAY), ID);
  assert.equal(JSON.stringify(await summary(db, opt)), before);
});

test('kept days: every read of the id_install marks and of the live filter starts on the oldest kept day', async () => {
  const seen = [];
  const db = fakeD1();
  ping(db, 0);
  const spy = { ...db, prepare: (sql) => { const st = db.prepare(sql); const wrap = (s) => ({ ...s, bind: (...a) => { seen.push([sql, a]); return wrap(s.bind(...a)); } }); return wrap(st); } };
  await summary(spy, { period: 30, f: F0, dev: false, now: NOW });
  // 1.2.0: the live filter runs when the stats Worker writes the live row (src/livekey.js), not when the dashboard reads it
  await sendLive(spy, ID, NOW);
  const keep = keptFrom(NOW);
  const marks = seen.filter(([sql]) => sql.includes("name = 'id_install'"));
  assert.ok(marks.length > 0 && marks.every(([sql]) => sql.includes(`day >= '${keep}'`)), 'id_install');
  const lives = seen.filter(([sql]) => sql.includes('FROM pings') && sql.includes('minutes >= 1'));
  assert.ok(lives.length > 0 && lives.every(([sql, a]) => sql.includes('day >= ?') && a.includes(keep)), 'live');
});

test('update check: no tags yet is kept for the few minutes too, so an empty table isn\'t read on every request', async () => {
  const db = fakeD1();
  let reads = 0;
  const counted = { prepare(sql) { if (sql.includes('FROM release_tags')) reads++; return db.prepare(sql); } };
  forgetTagsMemo();
  try {
    assert.equal(await readTags(counted, NOW), null);
    assert.equal(await readTags(counted, NOW + 1), null);
    assert.equal(reads, 1);
  } finally { forgetTagsMemo(); }
});

test('estimate: everyone is never estimated below those counted with stats', () => {
  const y = ymd(NOW - DAY);
  const d = { date: y, users: 2, usersCounted: 2 };
  const c = countingBlock({ UC: [{ day: y, ch: 'stable', n: 1 }], D: [d], T: d, Y: d, S: { windows: { c7: { active: 2 }, d30: { active: 3 } } }, L: { now: 2 }, G: null,
    today: ymd(NOW), yesterday: y, days: [y], historical: false });
  // more installs with stats than checks: the part stops at 1 (100 %), says why, and keeps the real numbers
  assert.equal(c.estimated.stats_share_14d.value, 1);
  assert.equal(c.estimated.stats_share_14d.over_reason, 'installs_without_checks');
  assert.deepEqual([c.estimated.stats_share_14d.num, c.estimated.stats_share_14d.den], [2, 1]);
  assert.ok(c.estimated.live_all >= 2 && c.estimated.d7_all >= 2 && c.estimated.d30_all >= 3, JSON.stringify(c.estimated));
});
