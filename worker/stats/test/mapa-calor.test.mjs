// 1.1.1 (the heat map marked the wrong place once the page grew with accounts and in Settings): a page cell is the click's
// height in the page, and the dashboard's capture is the demo's page, so with more accounts, a longer list in Settings or a
// narrower window the dot went lower, onto something else. The app now sends a click on a button as that button
// (b<handler>.<index>, @<dx>,<dy> beside a list row's first button) and the dashboard draws it on the button's box in the capture.
// Each test fails on f9fbcda.
//   node --test worker/stats/test/mapa-calor.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { fakeD1 } from './d1.mjs';
import ingest, { contract } from '../src/index.js';
import { summary } from '../src/api.js';
import { ASSETS } from '../src/assets.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const F0 = { version: 'all', country: 'all', mode: 'all', link: 'all' };
const report = (over = {}) => ({ v: 1, id: ID(1), app: '1.1.1', os: '10.0.26300.0', mode: 'game', link: 'usb', minutes: 12, dev: false, clicks: {}, counts: {}, errors: [], ...over });
const post = (body) => { const r = new Request('https://stats.example.workers.dev/v1', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) }); Object.defineProperty(r, 'cf', { value: { country: 'PT' } }); return r; };
const sum = async (DB, over = {}) => JSON.parse(JSON.stringify(await summary(DB, { period: 7, f: F0, dev: false, now: Date.now(), ...over })));
const read = (p) => readFileSync(new URL(p, import.meta.url), 'utf8');
const UI = () => new Function(read('../dashboard/ui-map.js') + ';return UI;')();
const V4H = () => {
  assert.ok(existsSync(new URL('../dashboard/v4/heatbtn.js', import.meta.url)), 'dashboard/v4/heatbtn.js');
  return new Function('window', read('../dashboard/v4/heatbtn.js') + ';return window.V4H;')({});
};

test('1.1.1: the contract has the button cells (index up to 47, steps of 8 px up to 63), and ui-map.js the same step', () => {
  assert.deepEqual({ maxIndex: contract.anchor?.maxIndex, stepPx: contract.anchor?.stepPx, maxStep: contract.anchor?.maxStep }, { maxIndex: 47, stepPx: 8, maxStep: 63 });
  assert.equal(UI().STEPPX, contract.anchor.stepPx);
});

test('1.1.1: button cells are kept as they come and reach heatBtn by name; the page and the old grids stay as they were', async () => {
  const DB = fakeD1();
  const heat = [['accounts', 'c', 'bAccSwitch.25', 3], ['accounts', 'c', 'bAccSwitch.0', 1], ['accounts', 'd', 'bAccFav.3@-16,15', 2],
    ['settings', 'c', 'bSettingChanged.4', 5], ['accounts', 'c', 's6,30', 1], ['accounts', 'c', '6,12', 4]];
  assert.equal((await ingest.fetch(post(report({ heat })), { DB })).status, 204);
  const rows = DB.raw.prepare('SELECT kind, cell, n FROM heat').all().map((r) => `${r.kind} ${r.cell} ${r.n}`).sort();
  assert.deepEqual(rows, ['c 6,12 4', 'c bAccSwitch.0 1', 'c bAccSwitch.25 3', 'c bSettingChanged.4 5', 'c s6,30 1', 'd bAccFav.3@-16,15 2']);
  const s = await sum(DB);
  assert.deepEqual(s.heatBtn?.accounts?.c.sort(), [['AccSwitch', 0, null, null, 1], ['AccSwitch', 25, null, null, 3]]);
  assert.deepEqual(s.heatBtn.accounts.d, [['AccFav', 3, -16, 15, 2]]);
  assert.deepEqual(s.heatBtn.settings.c, [['SettingChanged', 4, null, null, 5]]);
  assert.deepEqual(s.heatPage.accounts.c, [[6, 30, 1]]);
  assert.deepEqual(s.heat.accounts.c, [[6, 12, 4]]);
});

test('1.1.1: the same button from two versions is one mark; the version filter applies to the button cells too', async () => {
  const DB = fakeD1();
  await ingest.fetch(post(report({ heat: [['regions', 'c', 'bRegionToggle.2', 2]] })), { DB });
  await ingest.fetch(post(report({ id: ID(2), app: '1.1.2', heat: [['regions', 'c', 'bRegionToggle.2', 3]] })), { DB });
  assert.deepEqual((await sum(DB)).heatBtn?.regions?.c, [['RegionToggle', 2, null, null, 5]]);
  assert.deepEqual((await sum(DB, { f: { ...F0, version: '1.1.2' } })).heatBtn.regions.c, [['RegionToggle', 2, null, null, 3]]);
});

test('1.1.1: a made-up button cell is dropped (index over 47, a step over 63, a name the code never has, half a step)', async () => {
  const DB = fakeD1();
  const bad = ['bAccSwitch.48', 'bAccSwitch.100', 'bAccFav.0@64,0', 'bAccFav.0@0,-64', 'bAcc-Switch.1', 'b.1', 'bAccFav.1@3', 'bAccFav.-1', 'BAccFav.1', 'bAccFav.1@1,2,3', `b${'x'.repeat(49)}.1`];
  assert.equal((await ingest.fetch(post(report({ heat: [...bad.map((c) => ['accounts', 'c', c, 1]), ['accounts', 'c', 'bAccFav.47@63,-63', 1]] })), { DB })).status, 204);
  assert.deepEqual(DB.raw.prepare('SELECT cell FROM heat').all().map((r) => r.cell), ['bAccFav.47@63,-63'], 'only the one at the limits');
});

test('1.1.1: dead and rage clicks on a button reach "Sinais de frustração" with the button\'s name', async () => {
  const DB = fakeD1();
  await ingest.fetch(post(report({ heat: [['accounts', 'd', 'bAccSwitch.25', 4], ['servers', 'r', 's3,40', 1]] })), { DB });
  const dead = (await sum(DB)).stuck.signals.find((x) => x.id === 'dead_clicks');
  assert.equal(dead.n, 4);
  assert.deepEqual(dead.top.map((x) => [x.screen, x.btn, x.k, x.n]), [['accounts', 'AccSwitch', 25, 4]]);
});

test('1.1.1: the dashboard puts a button cell on that button\'s box, the index-th of r and more; one the capture doesn\'t have on the first', () => {
  const { btnBox, btnName } = V4H(), ui = UI();
  const acc = ui.screens.find((s) => s.id === 'accounts');
  const sw = acc.buttons.find((b) => b.id === 'AccSwitch'), all = [sw.r, ...sw.more];
  const at = (k) => { const p = btnBox(ui, acc, 'AccSwitch', k, null, null); return [p.x, p.y, p.w, p.h, p.folded]; };
  assert.deepEqual(at(0), [...all[0], false]);
  assert.deepEqual(at(11), [...all[11], false], 'the 12th Log in, wherever the page of the user had it');
  assert.deepEqual(at(25), [...all[0], true], 'more accounts than the capture: on the first, folded');
  assert.equal(btnName(ui, acc, 'AccSwitch', 25, null, null), 'Log in (numa linha que a captura não tem)');
  assert.equal(btnName(ui, acc, 'AccSwitch', 25, null, null, true), 'Log in');
  // beside a row's first button: that point, in steps of STEPPX, with a cell of the page grid's size around it
  const fav = acc.buttons.find((b) => b.id === 'AccFav').more[2];
  const p = btnBox(ui, acc, 'AccFav', 3, -16, 15);
  assert.deepEqual([p.px, p.py], [fav[0] - 16 * ui.STEPPX, fav[1] + 15 * ui.STEPPX]);
  assert.equal(p.h, ui.ROWPX);
  // Settings: the 5th section of the list is the 5th box, not a height in the page (one section at a time, its switches
  // aren't all in the capture)
  const set = ui.screens.find((s) => s.id === 'settings'), ch = set.buttons.find((b) => b.id === 'SetNav');
  assert.deepEqual(btnBox(ui, set, 'SetNav', 4, null, null).y, ch.more[3][1]);
  // a button with no box in the capture: nothing drawn, listed under the map
  assert.equal(btnBox(ui, acc, 'ShowHidden', 0, null, null), null);
  assert.equal(btnName(ui, acc, 'ShowHidden', 0, null, null), 'ShowHidden (sem lugar na captura)');
});

test('1.1.1: the map reads heatBtn through heatbtn.js, on the same map as the page grid; the page loads it and the Worker serves it', () => {
  const app = read('../dashboard/v4/app.js'), html = read('../dashboard/v4/index.html');
  assert.match(app, /R\.heatBtn/);
  assert.match(app, /V4H\.btnBox/);
  assert.ok(html.indexOf('/d/v4/heatbtn.js') > 0 && html.indexOf('/d/v4/heatbtn.js') < html.indexOf('/d/v4/app.js'), 'heatbtn.js before app.js');
  assert.ok(ASSETS['v4/heatbtn.js'], 'assets.js has heatbtn.js');
  assert.equal(ASSETS['v4/heatbtn.js'].body, read('../dashboard/v4/heatbtn.js').replaceAll('\r\n', '\n'));
  assert.equal(ASSETS['v4/app.js'].body, app.replaceAll('\r\n', '\n'), 'assets.js made again');
});
