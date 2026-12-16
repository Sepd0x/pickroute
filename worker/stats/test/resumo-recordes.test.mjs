// The records and today's peak on the Resumo come only from what leaves the developer's PCs and the test machines out: the installs
// with stats and the live signal. The signals with no ID (update checks, first opens, open apps) had them in, and a record never
// comes down: on 16 Dec. the page said 12 in a day and 10 at once, where the installs with stats gave 8 and the live peak 4.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { seed } from './v4.test.mjs';
import { readBrief } from '../src/dashboard.js';
import { tally, readKept, recordCandidates, RECORDS_KEY } from '../src/totals.js';
import { buildHome, wins } from '../dashboard/v5/model.js';

const NOW = Date.parse('2026-12-16T15:10:00Z');
const ago = (n) => new Date(NOW - n * 864e5).toISOString().slice(0, 10);
const noNet = async () => new Response('{}', { status: 503 });
const W = 1800_000;

/** 3 installs with stats on 5 Dec., 1 on 10 Dec.; on 10 Dec. 12 update checks and on 13 Dec. 10 open apps in one half hour (test machines). */
function dec() {
  const DB = seed([[11, 1, 'usb', { accounts: 1 }, '1.2.2'], [11, 2, 'usb', { accounts: 1 }, '1.2.2'], [11, 3, 'usb', { accounts: 1 }, '1.2.2'], [6, 4, 'usb', { accounts: 1 }, '1.2.2']], { now: NOW });
  DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)').run(ago(6), 'stable', 12);
  DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)').run(Date.parse(ago(3) + 'T20:00:00Z'), 'stable', 10);
  DB.raw.prepare('INSERT INTO live_hourly (hour, dev, n, game, prot) VALUES (?, 0, 2, 1, 0)').run(Math.floor(Date.parse(ago(11) + 'T22:00:00Z') / 3600_000));
  return DB;
}

test('Resumo: the records come from the installs with stats and the live peak, never from the signals with no ID', async () => {
  const DB = dec();
  const b = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  assert.deepEqual(b.totals.record_people_day, { n: 3, day: ago(11) }, '12 update checks on one day are not a record of people');
  assert.equal(b.totals.record_at_once.n, null, '10 open apps in one half hour (test machines) are not a record; no live answer here');
  assert.deepEqual(recordCandidates({ days: [{ date: ago(1), users: 2 }], live: { n: 4, at: NOW }, until: ago(0) }).at_once.source, 'live');
  // The kept tally: an old records row (from the signals) is never read again; the first run with the new row reads 90 days
  DB.raw.prepare("INSERT INTO memo (k, at, stamp, v) VALUES ('keep|records', 0, NULL, ?)").run(JSON.stringify({ people_day: { n: 12, day: ago(6) }, at_once: { n: 10, at: ago(3) + 'T20:00:00Z', source: 'open' } }));
  assert.equal((await readKept(DB)).records, null);
  const k = await tally(DB, NOW);
  assert.deepEqual(k.records.people_day, { n: 3, day: ago(11) });
  assert.equal(k.records.at_once.n, 2, 'the live peak kept by hour');
  assert.equal(k.records.at_once.source, 'live');
  assert.ok(DB.raw.prepare('SELECT 1 FROM memo WHERE k = ?').get(RECORDS_KEY));
  const b2 = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  assert.equal(b2.totals.record_at_once.n, 2);
  const w = wins(b2.totals, b2.kpis.people);
  assert.equal(w.cards.find((c) => c.id === 'record_day').sub, `pessoas com estatísticas a ${Number(ago(11).slice(8))} dez.`);
  // 16 Dec.: the record at once counts every app open, with stats or not (test/ao-mesmo-tempo.test.mjs)
  assert.match(w.cards.find((c) => c.id === 'record_once').sub, /^com e sem estatísticas, a /);
  assert.equal(w.cards.find((c) => c.id === 'record_once').label, 'Recorde de apps abertas');
});

// 16 Dec.: the developer asked for every app open again (the open windows), with the part with stats said
test('Resumo: today\'s "at once" is every app open (the open windows), with the live peak (with stats) as its part', async () => {
  const DB = seed([[0, 1, 'usb', { accounts: 1 }, '1.2.3']], { now: NOW });
  DB.raw.prepare('INSERT INTO update_checks (day, ch, n) VALUES (?, ?, ?)').run(ago(0), 'stable', 3);
  DB.raw.prepare('INSERT INTO open_windows (at, ch, n) VALUES (?, ?, ?)').run(Date.parse(ago(0) + 'T10:00:00Z'), 'stable', 4);
  const b = await readBrief({ DB }, { now: NOW, fetchFn: noNet });
  b.kpis.live_now = { value: 1, peak_today: 1 };
  const t = buildHome({ B: b }).wins.today;
  const x = t.find((r) => /apps abertas/.test(r.pre || ''));
  assert.equal(x.pre, 'Pico de apps abertas hoje:');
  assert.equal(x.text, '4');
  assert.equal(x.label, ', 1 com estatísticas');
});

test('Resumo: the brief says what the records are, so an agent never reads apps used against a record of installs with stats', async () => {
  const b = await readBrief({ DB: dec() }, { now: NOW, fetchFn: noNet, definitions: true });
  const d = b.definitions.totals;
  assert.match(d, /record_people_day: the day with the most installs with stats/);
  assert.match(d, /not kpis\.people/);
  assert.match(d, /record_at_once: every app open at once, with stats or not/);
  assert.match(d, /Neither counts on a release day or the day after \(UTC\)/);
  assert.doesNotMatch(d, /most people \(kpis\.people\)|open-app window or live/);
  assert.match(b.definitions.new_installs, /dashboard page counts the first opens/);
  assert.match(b.definitions.people, /first opens include the test machines/);
});
