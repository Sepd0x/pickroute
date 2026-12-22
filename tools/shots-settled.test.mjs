// shots.mjs hashes the social card only once Chrome has finished writing it: chrome.exe can return before the screenshot is on disk,
// and the 1.2.5 suite then failed with "social-preview.png changed outside the script".
import test from 'node:test';
import assert from 'node:assert/strict';
import { settled, copyHeld } from './shots.mjs';

test('shots copy: a capture git is reading is copied once it is let go; another error, or one that stays, is thrown', () => {
  const fails = (codes) => { let n = 0; const f = () => { const code = codes[n++]; if (code) throw Object.assign(new Error(code), { code }); }; return { f, count: () => n }; };
  const held = fails(['UNKNOWN', 'EBUSY']);
  copyHeld('a', 'b', { copy: held.f, sleep: () => {} });
  assert.equal(held.count(), 3);
  const missing = fails(['ENOENT']);
  assert.throws(() => copyHeld('a', 'b', { copy: missing.f, sleep: () => {} }), { code: 'ENOENT' });
  assert.equal(missing.count(), 1);
  const stays = fails(Array(99).fill('UNKNOWN'));
  assert.throws(() => copyHeld('a', 'b', { copy: stays.f, sleep: () => {}, stepMs: 250, timeoutMs: 1000 }), { code: 'UNKNOWN' });
  assert.equal(stays.count(), 5);
});

/** A file that looks the way `seq` says on each look (null: not there yet); the last look repeats. */
function looks(seq) {
  let i = 0;
  return { look: () => seq[Math.min(i++, seq.length - 1)], count: () => i };
}
const sleep = () => {};

test('shots settled: a card still being written is waited for, and only a size that holds twice counts', () => {
  const f = looks([{ size: 10, mtimeMs: 5000 }, { size: 900, mtimeMs: 5100 }, { size: 4000, mtimeMs: 5200 }, { size: 4000, mtimeMs: 5200 }]);
  assert.equal(settled('x', 4000, { look: f.look, sleep, stepMs: 1, timeoutMs: 100 }), true);
  assert.equal(f.count(), 4);
});

test('shots settled: the old card (written before Chrome ran) is not taken as the new one', () => {
  const f = looks([{ size: 4000, mtimeMs: 1000 }]);
  assert.equal(settled('x', 4000, { look: f.look, sleep, stepMs: 1, timeoutMs: 50 }), false);
});

test('shots settled: no file, or an empty one, never counts', () => {
  assert.equal(settled('x', 0, { look: looks([null]).look, sleep, stepMs: 1, timeoutMs: 20 }), false);
  assert.equal(settled('x', 0, { look: looks([{ size: 0, mtimeMs: 9 }]).look, sleep, stepMs: 1, timeoutMs: 20 }), false);
});
