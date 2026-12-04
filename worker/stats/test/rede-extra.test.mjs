// The network counters: Steam status (ss_), bufferbloat grades through the phone and at home (bbph_, bbhm_) and the one-button
// diagnosis (diag_ and diagk_). Closed families: only their bands come in, and nothing that could carry a number or a text.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { counterOk, contract } from '../src/index.js';

test('Steam status, bufferbloat and diagnosis counters are closed families', () => {
  for (const ok of ['ss_ok', 'ss_net', 'ss_cs2down', 'bbph_ap', 'bbph_f', 'bbhm_lim', 'bbhm_none', 'diag_0', 'diag_4p', 'diagk_dns', 'diagk_relays', 'diagk_steamstatus'])
    assert.ok(counterOk(ok), ok);
  for (const bad of ['ss_42ms', 'bbph_a_plus', 'bbph_148', 'bbhm_madrid', 'diag_5', 'diagk_198_51_100_7', 'diagk_made_up'])
    assert.ok(!counterOk(bad), bad);
});

test('the bufferbloat grades are the same through the phone and at home', () => {
  assert.deepEqual(contract.bands.bbph, contract.bands.bbhm);
  assert.deepEqual(contract.bands.bbph, ['ap', 'a', 'b', 'c', 'd', 'f', 'none', 'lim']);
});

test('every Checks row can be a diagnosis line', () => {
  for (const k of contract.checks) assert.ok(contract.bands.diagk.includes(k), k);
});
