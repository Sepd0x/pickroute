// What comes from outside is read as what it has to be, and answered as a refusal, never as an error:
// an id or a version that isn't text, a phone model that reads as an address, the update check with the database out,
// the form's count per sender on an IPv6 line, and a .zip download started from another site.
import { test, beforeEach, after } from 'node:test';
import assert from 'node:assert/strict';
import { fakeD1 } from './d1.mjs';
import { makeZip } from './zip.mjs';
import worker, { phoneRow, senderKey, ipKey } from '../src/index.js';
import dashboard from '../src/dashboard.js';
import { resetAccessCache } from '../src/access.js';
import { forgetTagsMemo } from '../src/latest.js';
import { CONFIG_HEADER } from '../src/config.js';
import { FEEDBACK_PER_ID } from '../src/feedback.js';

const ID = (n) => n.toString(16).padStart(32, '0');
const post = (path, body, headers = {}) => new Request('https://stats.example.workers.dev' + path, { method: 'POST',
  headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.7', ...headers }, body: JSON.stringify(body) });

test('types: an id or a version that is a list or an object is refused with 400 on every route, and nothing is written', async () => {
  const DB = fakeD1();
  const E = { DB };
  const bodies = {
    '/v1': { v: 1, id: ID(1), app: '1.2.0', minutes: 5 },
    '/v1/live': { v: 1, id: ID(1), app: '1.2.0' },
    '/v1/forget': { v: 1, id: ID(1), app: '1.2.0' },
    '/v1/ideas': { v: 1, id: ID(1), app: '1.2.0', t: 'Copy the IP with one click please' },
    '/v1/ideas/vote': { v: 1, id: ID(1), app: '1.2.0', n: 1, on: true },
    '/v1/ideas/forget': { v: 1, id: ID(1), app: '1.2.0' },
    '/v1/env': { v: 1, app: '1.2.0', lang: 'pt' },
    '/v1/phone': { v: 1, app: '1.2.0', brand: 'samsung', os: 'android', link: 'usb', ok: true },
  };
  for (const [path, good] of Object.entries(bodies))
    for (const key of ['id', 'app'].filter((k) => k in good))
      for (const bad of [[good[key]], { toString: 1 }, { 0: good[key] }, 7, null, true]) {
        const r = await worker.fetch(post(path, { ...good, [key]: bad }), E);
        assert.equal(r.status, 400, `${path} ${key}=${JSON.stringify(bad)}`);
      }
  for (const t of ['pings', 'counts', 'env', 'phones', 'forget_queue']) assert.equal(DB.raw.prepare(`SELECT COUNT(*) n FROM ${t}`).get().n, 0, t);
  assert.equal(DB.raw.prepare("SELECT COUNT(*) n FROM sqlite_master WHERE name = 'ideas'").get().n ? DB.raw.prepare('SELECT COUNT(*) n FROM ideas').get().n : 0, 0);
});

test('types: an error or a heat cell whose names are lists is left out, and the rest of the report is kept', async () => {
  const DB = fakeD1();
  const r = await worker.fetch(post('/v1', { v: 1, id: ID(2), app: '1.2.0', minutes: 5, counts: { ip_changed: 1 },
    errors: [{ type: ['IOException'], at: 'Store.Save', n: 1 }, { type: 'IOException', at: ['Store.Save'], n: 1 }, { type: 'IOException', at: 'Store.Save', n: 2 }],
    heat: [[['connection'], 'c', 's1,5', 1], ['connection', 'c', 's1,5', 3]] }), { DB });
  assert.equal(r.status, 204);
  assert.deepEqual(DB.raw.prepare('SELECT type, at, n FROM errors').all().map((x) => ({ ...x })), [{ type: 'IOException', at: 'Store.Save', n: 2 }]);
  assert.deepEqual(DB.raw.prepare('SELECT screen, n FROM heat').all().map((x) => ({ ...x })), [{ screen: 'connection', n: 3 }]);
});

test('phones: a model or a maker that reads as an address is refused; real model names pass', () => {
  const row = (over) => phoneRow({ brand: 'samsung', model: 'SM-G991B', os: 'android', osv: '14', link: 'usb', ok: true, ...over });
  for (const model of ['Free skins at evil.gg', 'evil.gg', 'bit.ly-x', 'visit www skins', 'http skins', 'HTTPS x', 'a.co', 'skins.example (official)'])
    assert.equal(row({ model }), null, model);
  for (const brand of ['evil.gg', 'www', 'x.com']) assert.equal(row({ brand }), null, brand);
  for (const model of ['SM-G991B', 'Pixel 8 Pro', 'Redmi Note 12 5G', 'moto g(60)', 'V2203', 'ONEPLUS A6013', 'Galaxy S21 FE 5G', 'CPH2219', 'Mi 9T Pro', 'LM-V600', '22101316UG', 'P30 Pro (2019)', 'A54 5G+'])
    assert.equal(row({ model })?.model, model, model);
  assert.equal(row({ brand: 't-mobile' })?.brand, 't-mobile');
});

test('phones: an address sent three times never reaches the public list', async () => {
  const DB = fakeD1();
  for (let i = 0; i < 4; i++) {
    assert.equal((await worker.fetch(post('/v1/phone', { v: 1, app: '1.2.0', brand: 'samsung', model: 'Free skins at evil.gg', os: 'android', link: 'usb', ok: true }), { DB })).status, 400);
    assert.equal((await worker.fetch(post('/v1/phone', { v: 1, app: '1.2.0', brand: 'samsung', model: 'SM-G991B', os: 'android', link: 'usb', ok: true }), { DB })).status, 204);
  }
  const list = await (await worker.fetch(new Request('https://stats.example.workers.dev/v1/phones'), { DB })).json();
  assert.deepEqual(list.phones.map((p) => p.model), ['SM-G991B']);
});

test('update check: with the database out the answer is 503 (the app asks GitHub) and the project config still rides on it', async () => {
  forgetTagsMemo();
  const broken = { prepare: () => { throw new Error('D1_ERROR: the day\'s limit was reached'); } };
  const BLOCK = 'eyJuIjoxfQ==.c2ln';
  const r = await worker.fetch(new Request('https://stats.example.workers.dev/v1/latest?ch=stable'), { DB: broken, PROJECT_CONFIG: BLOCK });
  assert.equal(r.status, 503);
  assert.equal(r.headers.get('retry-after'), '3600');
  assert.equal(r.headers.get(CONFIG_HEADER), BLOCK);
  assert.equal(await r.text(), 'later');
  forgetTagsMemo();
});

test('form: an IPv6 sender is counted by its /48, so the 256 networks of one home line are one sender; IPv4 as it is', async () => {
  assert.equal(senderKey('203.0.113.9'), '203.0.113.9');
  assert.equal(senderKey('2001:db8:aa:1::5'), senderKey('2001:db8:aa:ff::9'));
  assert.notEqual(ipKey('2001:db8:aa:1::5'), ipKey('2001:db8:aa:ff::9'));
  assert.notEqual(senderKey('2001:db8:aa:1::5'), senderKey('2001:db8:ab:1::5'));
  const DB = fakeD1();
  const send = (n) => worker.fetch(post('/v1/feedback', { v: 1, id: ID(100 + n), app: '1.2.0', kind: 'problem', text: 'Change IP gets stuck after the cable drops ' + n },
    { 'cf-connecting-ip': `2001:db8:aa:${n.toString(16)}::1` }), { DB });
  for (let n = 1; n <= FEEDBACK_PER_ID; n++) assert.equal((await send(n)).status, 204, `report ${n}`);
  const r = await send(FEEDBACK_PER_ID + 1);
  assert.equal(r.status, 429);
  assert.equal((await r.json()).error, 'limit');
  // another line still gets through
  assert.equal((await worker.fetch(post('/v1/feedback', { v: 1, id: ID(200), app: '1.2.0', kind: 'problem', text: 'Another person with another problem here' },
    { 'cf-connecting-ip': '2001:db8:ab:1::1' }), { DB })).status, 204);
});

// ------------------------------------------------------------------ the dashboard's .zip download
const TEAM = 'https://zip-team.cloudflareaccess.com', AUD = 'c'.repeat(64), EMAIL = 'owner@example.com';
const b64 = (bytes) => Buffer.from(bytes).toString('base64url');
const pair = await crypto.subtle.generateKey({ name: 'RSASSA-PKCS1-v1_5', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' }, true, ['sign', 'verify']);
const jwk = { ...(await crypto.subtle.exportKey('jwk', pair.publicKey)), kid: 'k1', alg: 'RS256', use: 'sig' };
async function jwt() {
  const t = Math.floor(Date.now() / 1000);
  const head = b64(JSON.stringify({ alg: 'RS256', kid: 'k1', typ: 'JWT' })) + '.' + b64(JSON.stringify({ aud: [AUD], iss: TEAM, email: EMAIL, iat: t, nbf: t, exp: t + 3600, sub: 'x' }));
  return head + '.' + b64(new Uint8Array(await crypto.subtle.sign('RSASSA-PKCS1-v1_5', pair.privateKey, new TextEncoder().encode(head))));
}
const realFetch = globalThis.fetch;
beforeEach(() => {
  resetAccessCache();
  globalThis.fetch = async (url) => { if (String(url) === `${TEAM}/cdn-cgi/access/certs`) return Response.json({ keys: [jwk] }); throw new Error('no network in tests: ' + url); };
});
after(() => { globalThis.fetch = realFetch; });

test('dashboard: a report\'s .zip downloads from the dashboard\'s own page or the address bar, never from a link on another site', async () => {
  const DB = fakeD1();
  const zip = makeZip([['now.txt', 'Pickroute 1.2.0']]);
  assert.equal((await worker.fetch(post('/v1/feedback', { v: 1, id: ID(1), app: '1.2.0', kind: 'problem', text: 'Change IP gets stuck after the cable drops', zip: zip.toString('base64') }), { DB })).status, 204);
  const id = DB.raw.prepare('SELECT rowid AS id FROM feedback').get().id;
  const E = { DB, TEAM_DOMAIN: TEAM, POLICY_AUD: AUD, DASHBOARD_EMAIL: EMAIL };
  const token = await jwt();
  const get = (site) => dashboard.fetch(new Request(`https://stats-dashboard.example.workers.dev/feedback/zip?id=${id}`,
    { headers: { 'cf-access-jwt-assertion': token, ...(site ? { 'sec-fetch-site': site } : {}) } }), E);
  for (const site of ['same-origin', 'none', null]) {
    const r = await get(site);
    assert.equal(r.status, 200, String(site));
    assert.match(r.headers.get('content-disposition'), /^attachment; filename="pickroute-feedback-\d+\.zip"$/);
    assert.equal((await r.arrayBuffer()).byteLength, zip.length);
  }
  for (const site of ['cross-site', 'same-site']) {
    const r = await get(site);
    assert.equal(r.status, 403, site);
    assert.equal(await r.text(), 'Forbidden');
  }
  // still nothing without Access, wherever it comes from
  assert.equal((await dashboard.fetch(new Request(`https://stats-dashboard.example.workers.dev/feedback/zip?id=${id}`, { headers: { 'sec-fetch-site': 'same-origin' } }), E)).status, 403);
});
