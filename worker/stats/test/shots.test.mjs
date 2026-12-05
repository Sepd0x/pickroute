// Beta.12: without Chrome, tools/shots.mjs left the old social card and the manifest
// said it was current. The manifest now records which Status piece the card was rendered from (tests/DesignSyncTests.cs checks it).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { socialFrom, cutShot, mapDrift } from '../../../tools/shots.mjs';
import { mkdtempSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';

test('shots: the social card shows the new Status only when it was just rendered', () => {
  const old = { social: { from: 'aaa' } };
  assert.equal(socialFrom(old, true, 'bbb'), 'bbb', 'rendered now: from the new Status');
  assert.equal(socialFrom(old, false, 'bbb'), 'aaa', 'no Chrome: the card still shows what it showed');
  assert.equal(socialFrom({}, false, 'bbb'), null, 'never recorded and not rendered: not known, never the new one');
});

// The dashboard's Settings and Accounts once came out cut at 1534 px (the screen's MaxWindowTrackSize, two monitors) and the
// run said nothing. The demo's --mapa writes <page>.left.txt (pixels that still scroll); shots.mjs stops unless it is 0.
test('shots: a dashboard capture that is not the whole page stops the run', () => {
  const dir = mkdtempSync(join(tmpdir(), 'shots-'));
  writeFileSync(join(dir, 'settings.left.txt'), '0');
  writeFileSync(join(dir, 'accounts.left.txt'), '171');
  writeFileSync(join(dir, 'log.left.txt'), 'x');
  assert.equal(cutShot(dir, 'settings'), null, 'nothing left to scroll: whole');
  assert.match(cutShot(dir, 'accounts'), /171 px/, 'still scrolls: cut');
  assert.ok(cutShot(dir, 'log'), 'not a number: not known to be whole');
  assert.match(cutShot(dir, 'regions'), /no regions\.left\.txt/, 'an old demo build that does not say: not known to be whole');
});

// The app sends networktest; the capture and its button map are network-test (the page's name in shots.mjs PAGES). The check that
// ui-map.js still matches the captures reads the map by the screen's capture, or Network test's buttons would never be checked.
test('shots: a moved button on Network test is reported, though its screen id and its capture have different names', () => {
  const dir = mkdtempSync(join(tmpdir(), 'shots-'));
  writeFileSync(join(dir, 'network-test.json'), JSON.stringify([{ click: 'NtCopy_Click', text: 'Copy result', r: [900, 59, 76, 28] }]));
  assert.deepEqual(mapDrift(dir), ['networktest NtCopy: [1050,59,76,28] -> [900,59,76,28]']);
});
