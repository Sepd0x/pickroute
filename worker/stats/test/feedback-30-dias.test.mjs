// The maintainer's page of problems and ideas (/feedback on the dashboard Worker): its "last 30 days" numbers come from the
// table (src/feedback.js countFeedback), not from the 100 newest reports the page lists. With more than 100 it said 100.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import { FEEDBACK_DDL, FEEDBACK_STORE, listFeedback, countFeedback, feedbackPage } from '../src/feedback.js';

const now = Date.parse('2026-12-06T12:00:00Z');
const day = (ago) => new Date(now - ago * 864e5).toISOString().slice(0, 10);

function filled() {
  const DB = fakeD1();
  for (const s of FEEDBACK_DDL) DB.raw.exec(s);
  const add = (kind, ago) => DB.raw.prepare("INSERT INTO feedback (day, ts, app, kind, win, text, zip_size) VALUES (?, ?, '1.2.0', ?, '', 'Some words about it here', 0)")
    .run(day(ago), now - ago * 864e5, kind);
  for (let i = 0; i < 130; i++) add('problem', i % 20);
  for (let i = 0; i < 25; i++) add('idea', i % 20);
  add('problem', 45);   // older than the 30 days: not counted
  return DB;
}

test('feedback: the 30 days\' numbers count every report, not only the 100 newest on the page', async () => {
  const DB = filled();
  const rows = await listFeedback(DB, { limit: 100 });
  assert.equal(rows.length, 100);
  const counts = await countFeedback(DB, now);
  assert.deepEqual(counts, { problem: 130, idea: 25 });
  const html = feedbackPage(rows, now, { bytes: 0, cap: FEEDBACK_STORE }, counts);
  assert.match(html, /Problema: <b>130<\/b>/);
  assert.match(html, /Ideia: <b>25<\/b>/);
  // without the counts the page can only count what it was given
  assert.ok(!/Problema: <b>130<\/b>/.test(feedbackPage(rows, now)));
});

test('feedback: the count is empty before the first report, and a kind it doesn\'t know is left out', async () => {
  assert.deepEqual(await countFeedback(fakeD1(), now), { problem: 0, idea: 0 });
  const DB = filled();
  DB.raw.prepare("INSERT INTO feedback (day, ts, app, kind, win, text, zip_size) VALUES (?, ?, '1.2.0', '__proto__', '', 'x', 0)").run(day(1), now);
  assert.deepEqual(await countFeedback(DB, now), { problem: 130, idea: 25 });
});

test('feedback: the dashboard gives the page and the JSON those numbers', () => {
  const dash = readFileSync(new URL('../src/dashboard.js', import.meta.url), 'utf8');
  assert.match(dash, /const last30 = await countFeedback\(env\.DB, now0\);/);
  assert.match(dash, /feedbackPage\(rows, now0, store, last30\)/);
  assert.match(dash, /json\(\{ reports: rows, store, last30 \}\)/);
});

test('feedback: the 30 days end at the same hour as the page\'s, not at the start of that day', async () => {
  const DB = fakeD1();
  for (const s of FEEDBACK_DDL) DB.raw.exec(s);
  const add = (ts) => DB.raw.prepare("INSERT INTO feedback (day, ts, app, kind, win, text, zip_size) VALUES (?, ?, '1.2.0', 'problem', '', 'Some words about it here', 0)")
    .run(new Date(ts).toISOString().slice(0, 10), ts);
  const cut = now - 30 * 864e5;            // 12:00 UTC, thirty days back
  add(cut - 3 * 3600_000);                 // 09:00 the same day: outside the 30 days
  add(cut);                                // exactly thirty days back: inside
  add(cut + 3600_000);
  add(now);
  assert.deepEqual(await countFeedback(DB, now), { problem: 3, idea: 0 });
  // the page's own count over the same rows says the same
  const rows = await listFeedback(DB, { limit: 100 });
  assert.match(feedbackPage(rows, now), /Problema: <b>3<\/b>/);
  const plan = DB.raw.prepare('EXPLAIN QUERY PLAN SELECT kind, COUNT(*) AS n FROM feedback WHERE day >= ? AND ts >= ? GROUP BY kind').all('2026-11-06', cut).map((r) => r.detail).join(' | ');
  assert.ok(/feedback_day/.test(plan), plan);
});
