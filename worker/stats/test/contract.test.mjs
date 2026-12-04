// The telemetry contract (contract.json): the Worker reads it, and the dashboard's labels and click map must cover it.
// The app's side is checked in tests/TelemetryTests.cs against the same file.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { counterOk, contract } from '../src/index.js';
import { LABELS, COHORT } from '../src/api.js';
import { ASSETS } from '../src/assets.js';

const here = (p) => fileURLToPath(new URL(p, import.meta.url));

test('every band in the contract is a counter the Worker takes, and nothing next to it', () => {
  for (const [fam, bands] of Object.entries(contract.bands)) {
    for (const b of bands) assert.ok(counterOk(`${fam}_${b}`), `${fam}_${b}`);
    assert.ok(!counterOk(`${fam}_made_up`), `${fam}_made_up`);
  }
});

test('the dashboard has a label for every band it draws, setup step, check and brand in the contract', () => {
  for (const [fam, rows] of Object.entries(LABELS.bands)) {
    const keys = rows.map(([k]) => k);
    assert.deepEqual(keys, fam === 'data' ? contract.data : contract.bands[fam], fam);
  }
  assert.deepEqual(Object.keys(LABELS.setup), contract.setup);
  assert.deepEqual(Object.keys(LABELS.checks), contract.checks);
  assert.deepEqual(Object.keys(LABELS.brand), contract.brands);
  assert.deepEqual(contract.bands.chk, contract.checks);
  assert.deepEqual(contract.bands.fs, contract.screens);
});

test('the click map has the contract screens and grid', () => {
  const UI = new Function(readFileSync(here('../dashboard/ui-map.js'), 'utf8') + ';return UI;')();
  assert.deepEqual(UI.screens.map((s) => s.id), contract.screens);
  assert.equal(UI.COLS, contract.grid.cols);
  assert.equal(UI.ROWS, contract.grid.rows);
});

// The app sends a page's id in lower case (MainWindow.TelemetryScreenOf), for every page of src/Core/PageRegistry.cs: Network
// test, Crosshairs, Idle and Achievements were sent from 1.2.0 on and the click map, the minutes per screen and fs_ had none of them.
test('every page of the app is a screen: in the contract, in the click map with its capture, and its first-screen counter comes in', () => {
  const registry = readFileSync(here('../../../src/Core/PageRegistry.cs'), 'utf8');
  const sent = [...registry.matchAll(/^\s*new\("([A-Za-z]+)", Loc\.Key\(/gm)].map((m) => m[1].toLowerCase());
  assert.ok(sent.length >= 12, `the app's pages read from PageRegistry.cs: ${sent}`);
  for (const p of ['networktest', 'crosshairs', 'idle', 'achievements']) assert.ok(sent.includes(p), p);
  assert.deepEqual([...sent].sort(), [...contract.screens].sort());
  const UI = new Function(readFileSync(here('../dashboard/ui-map.js'), 'utf8') + ';return UI;')();
  for (const s of UI.screens) {
    const png = readFileSync(here(`../dashboard/${s.img}`));
    const [w, h] = [png.readUInt32BE(16), png.readUInt32BE(20)];
    assert.equal(w, UI.W, `${s.img} is 1240 wide`);
    assert.ok(Object.hasOwn(ASSETS, s.img), `${s.img} packed (node tools/dashboard-assets.mjs)`);
    for (const b of s.buttons) for (const r of b.r ? [b.r, ...(b.more || [])] : []) assert.ok(r[0] >= 0 && r[1] >= 0 && r[0] + r[2] <= w && r[1] + r[3] <= h, `${s.id} ${b.id} [${r}] inside ${s.img} ${w}x${h}`);
    assert.ok(counterOk(`fs_${s.id}`) && counterOk(`scl_${s.id}_50`), `fs_${s.id}`);
  }
  assert.equal(UI.screens.find((s) => s.id === 'networktest').img, 'ui/network-test.png');
});

test('every install age band the Worker keeps has a cohort column, and 4 to 6 days counts in the 3 to 6 column', () => {
  assert.deepEqual(Object.keys(COHORT), ['age_0', 'age_1', 'age_2_3', 'age_4_6', 'age_7_13', 'age_14_29', 'age_30p']);
  assert.deepEqual(COHORT.age_4_6, [2, 4]);
  assert.equal(COHORT.age_2_3[0], COHORT.age_4_6[0]);
});
