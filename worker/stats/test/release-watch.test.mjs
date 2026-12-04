// The watch on the release GitHub marks Latest (src/release-watch.js): the cron checks its .sha256 against GitHub's digest of
// Pickroute.exe and its .sig with the project's public key, and the dashboard shows a red band when it doesn't hold.
// A key made here for the test signs the releases; the project's own public key is only compared with src/Core/UpdateKey.cs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { generateKeyPairSync, sign, createHash } from 'node:crypto';
import { fakeD1 } from './d1.mjs';
import { RELEASE_KEY, SIGNED_NAME, signedMessage, derToRaw, checkRelease, watchRelease, readReleaseWatch, RELEASE_WATCH_DDL } from '../src/release-watch.js';
import { releaseAlert } from '../dashboard/v5/model.js';

const read = (p) => readFileSync(new URL(p, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const REPO = 'Sepd0x/pickroute';
const { publicKey, privateKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
const KEY = publicKey.export({ type: 'spki', format: 'der' }).toString('base64');
const other = generateKeyPairSync('ec', { namedCurve: 'P-256' }).privateKey;

const exe = Buffer.from('MZ the exe of the test');
const hex = createHash('sha256').update(exe).digest('hex');
const shaFile = Buffer.from(`${hex}  Pickroute.exe\n`);
// .NET's Rfc3279DerSequence is DER, what node's sign gives for an EC key
const sigOf = (tag, sha = shaFile, key = privateKey) => sign('sha256', Buffer.from(signedMessage(tag, sha)), key).toString('base64');

let assetId = 1;
function release(tag, { files = {}, digest = `sha256:${hex}`, drop = [], url = null } = {}) {
  const body = { 'Pickroute.exe': exe, 'Pickroute.exe.sha256': shaFile, 'Pickroute.exe.sha256.sig': Buffer.from(sigOf(tag)), ...files };
  const assets = Object.entries(body).filter(([n]) => !drop.includes(n)).map(([name, b]) => ({
    id: assetId++, name, size: b.length, updated_at: '2026-12-04T10:00:00Z', digest: name === 'Pickroute.exe' ? digest : `sha256:${createHash('sha256').update(b).digest('hex')}`,
    browser_download_url: url && name !== 'Pickroute.exe' ? url : `https://github.com/${REPO}/releases/download/${tag}/${name}`,
  }));
  return { r: { id: 77, tag_name: tag, assets }, body };
}
/** A fetch that answers GitHub's /releases/latest and the release's files, and counts what it was asked. */
function gh(rel, { status = 200, fail = false } = {}) {
  const asked = [];
  const f = async (u) => {
    asked.push(u);
    if (u === `https://api.github.com/repos/${REPO}/releases/latest`) return rel ? new Response(JSON.stringify(rel.r), { status }) : new Response('{}', { status: 404 });
    if (fail) return new Response('no', { status: 502 });
    const name = u.split('/').pop();
    return rel && rel.body[name] ? new Response(rel.body[name]) : new Response('no', { status: 404 });
  };
  f.asked = asked;
  return f;
}

test('release watch: the key is the app\'s own public key and the message is the one the app checks', () => {
  assert.ok(read('../../../src/Core/UpdateKey.cs').includes(`public const string PublicKey = "${RELEASE_KEY}";`), 'RELEASE_KEY is UpdateKey.cs');
  assert.ok(read('../../../src/Core/AppIds.cs').includes(`public const string LegacyName = "${SIGNED_NAME}";`) && read('../../../src/Core/AppIds.cs').includes('SignedName = LegacyName'));
  assert.equal(Buffer.from(signedMessage('v1.2.0', shaFile)).toString(), `CS2IPChanger 1.2.0\n${hex}  Pickroute.exe\n`);
  assert.equal(Buffer.from(signedMessage('v1.2.0+abc', Buffer.alloc(0))).toString(), 'CS2IPChanger 1.2.0\n', 'the build part is left out, as Updater.Clean does');
  // the Worker can only check: no private key, no signing
  const src = read('../src/release-watch.js');
  assert.ok(!/BEGIN [A-Z ]*PRIVATE|subtle\.sign\(|'sign'\]|pkcs8|jwk/i.test(src) && src.includes("['verify']"));
  assert.equal(derToRaw(new Uint8Array([0x30, 0x02, 0x05, 0x00])), null);
});

test('release watch: a release signed with the key passes', async () => {
  const rel = release('v1.2.0');
  assert.deepEqual(await checkRelease(rel.r, REPO, gh(rel), KEY), { ok: true, why: null });
});

test('release watch: a swapped exe, a signature of another version or of another key, a missing file are caught', async () => {
  // the exe swapped: GitHub's digest is the new file's, the .sha256 still names the old one
  const swapped = release('v1.2.0', { digest: `sha256:${'ab'.repeat(32)}` });
  assert.deepEqual(await checkRelease(swapped.r, REPO, gh(swapped), KEY), { ok: false, why: 'swapped' });
  // a new .sha256 for the new exe, with the old .sig: the signature doesn't hold
  const fake = Buffer.from('MZ someone else'), fakeSha = Buffer.from(`${createHash('sha256').update(fake).digest('hex')}  Pickroute.exe\n`);
  const resigned = release('v1.2.0', { files: { 'Pickroute.exe': fake, 'Pickroute.exe.sha256': fakeSha }, digest: `sha256:${createHash('sha256').update(fake).digest('hex')}` });
  resigned.body['Pickroute.exe.sha256.sig'] = Buffer.from(sigOf('v1.2.0'));
  assert.deepEqual(await checkRelease(resigned.r, REPO, gh(resigned), KEY), { ok: false, why: 'unsigned' });
  // an old release's files under a new tag: the version is inside the signed message
  const replay = release('v1.3.0', { files: { 'Pickroute.exe.sha256.sig': Buffer.from(sigOf('v1.2.0')) } });
  assert.deepEqual(await checkRelease(replay.r, REPO, gh(replay), KEY), { ok: false, why: 'unsigned' });
  // signed by another key
  const otherKey = release('v1.2.0', { files: { 'Pickroute.exe.sha256.sig': Buffer.from(sigOf('v1.2.0', shaFile, other)) } });
  assert.deepEqual(await checkRelease(otherKey.r, REPO, gh(otherKey), KEY), { ok: false, why: 'unsigned' });
  // with the project's real key, the test key's signature doesn't pass either
  const good = release('v1.2.0');
  assert.deepEqual(await checkRelease(good.r, REPO, gh(good)), { ok: false, why: 'unsigned' });
  const noSig = release('v1.2.0', { drop: ['Pickroute.exe.sha256.sig'] });
  assert.deepEqual(await checkRelease(noSig.r, REPO, gh(noSig), KEY), { ok: false, why: 'missing:Pickroute.exe.sha256.sig' });
  const noDigest = release('v1.2.0', { digest: null });
  assert.deepEqual(await checkRelease(noDigest.r, REPO, gh(noDigest), KEY), { ok: false, why: 'no-digest' });
  const badTag = release('latest');
  assert.deepEqual(await checkRelease(badTag.r, REPO, gh(badTag), KEY), { ok: false, why: 'no-tag' });
  const big = release('v1.2.0', { files: { 'Pickroute.exe.sha256.sig': Buffer.alloc(5000, 65) } });
  assert.deepEqual(await checkRelease(big.r, REPO, gh(big), KEY), { ok: false, why: 'big' });
});

test('release watch: a file address outside the release is never fetched', async () => {
  const rel = release('v1.2.0', { url: 'https://evil.example/Pickroute.exe.sha256' });
  const f = gh(rel);
  assert.deepEqual(await checkRelease(rel.r, REPO, f, KEY), { ok: false, why: 'outside' });
  assert.ok(!f.asked.some((u) => u.includes('evil.example')));
});

test('release watch: the cron keeps one row, downloads again only when the release changes, and a network failure changes nothing', async () => {
  const DB = fakeD1();
  const good = release('v1.2.0');
  let f = gh(good);
  assert.equal((await watchRelease(DB, {}, f, 1000, REPO, KEY)).ok, true);
  assert.equal(f.asked.length, 3, 'the API and the two small files');
  f = gh(good);
  assert.equal((await watchRelease(DB, {}, f, 2000, REPO, KEY)).ok, true);
  assert.equal(f.asked.length, 1, 'the same release: only the API');
  // the exe swapped on the same release: its file changes, so it is checked again
  const swapped = release('v1.2.0', { digest: `sha256:${'cd'.repeat(32)}` });
  assert.deepEqual(await watchRelease(DB, {}, gh(swapped), 3000, REPO, KEY), { ok: false, tag: 'v1.2.0', why: 'swapped', at: 3000 });
  assert.deepEqual(await readReleaseWatch(DB), { ok: false, tag: 'v1.2.0', why: 'swapped', at: 3000 });
  // GitHub's files didn't answer: no answer, the last one stays
  const next = release('v1.2.1');
  assert.equal(await watchRelease(DB, {}, gh(next, { fail: true }), 4000, REPO, KEY), null);
  assert.equal((await readReleaseWatch(DB)).why, 'swapped');
  // the API didn't answer at all
  assert.equal(await watchRelease(DB, {}, async () => { throw new Error('down'); }, 5000, REPO, KEY), null);
  // no release marked Latest
  assert.deepEqual(await watchRelease(DB, {}, gh(null), 6000, REPO, KEY), { ok: false, tag: null, why: 'none', at: 6000 });
  assert.equal(DB.raw.prepare('SELECT COUNT(*) AS n FROM release_watch').get().n, 1);
});

test('release watch: the token goes to the API only, the table is made when missing, and none is read as no check yet', async () => {
  const DB = fakeD1();
  DB.raw.exec('DROP TABLE release_watch');
  assert.deepEqual(await readReleaseWatch(DB), { ok: null });
  const rel = release('v1.2.0');
  const heads = [];
  const f = async (u, o) => { heads.push([u, o?.headers?.authorization || null]); return gh(rel)(u); };
  await watchRelease(DB, { GITHUB_TOKEN: 'test-token' }, f, 1, REPO, KEY);
  assert.deepEqual(heads.map(([u, a]) => [u.startsWith('https://api.github.com/'), !!a]), [[true, true], [false, false], [false, false]]);
  assert.equal((await readReleaseWatch(DB)).ok, true);
  assert.ok(read('../schema.sql').includes(RELEASE_WATCH_DDL + ';') && read('../migrations/0009-release-watch.sql').includes(RELEASE_WATCH_DDL + ';'));
});

test('release watch: the cron runs it every 10 minutes and the dashboard shows a red band at the top', () => {
  const dash = read('../src/dashboard.js');
  const cron = dash.slice(dash.indexOf('await sampleLive('), dash.indexOf('async fetch(request, env)'));
  assert.match(cron, /await watchRelease\(env\.DB, env, fetch, now, repoOf\(env\)\)\.catch\(\(\) => null\);/);
  // behind Access like every other route: the gate comes first
  assert.ok(dash.indexOf("url.pathname === '/api/release-check'") > dash.indexOf('const gate = await verifyAccess(request, env);'));
  const html = read('../dashboard/v5/index.html');
  assert.ok(html.indexOf('id="release"') > 0 && html.indexOf('id="release"') < html.indexOf('id="hero"'), 'the band comes before everything');
  assert.match(html, /<section class="banner bad release-alert" id="release" role="alert" hidden><\/section>/);
  assert.match(read('../dashboard/v5/home.js'), /async function load\(\) \{\n {2}renderRelease\(\);/);
  // what it says
  assert.equal(releaseAlert({ ok: true }), null);
  assert.equal(releaseAlert({ ok: null }), null);
  assert.match(releaseAlert({ ok: false, tag: 'v1.2.0', why: 'swapped' }).text, /^O Pickroute\.exe da v1\.2\.0 não é o que o \.sha256 diz/);
  assert.match(releaseAlert({ ok: false, tag: 'v1.2.0', why: 'unsigned' }).text, /não está assinada com a chave do projeto/);
  assert.match(releaseAlert({ ok: false, tag: 'v1.2.0', why: 'missing:Pickroute.exe.sha256.sig' }).text, /^A v1\.2\.0 não tem Pickroute\.exe\.sha256\.sig\./);
  for (const why of ['none', 'no-tag', 'no-digest', 'outside', 'big', 'something new']) assert.ok(releaseAlert({ ok: false, tag: 'v1.2.0', why }).text.length > 40, why);
  // packed for the Worker (tools/dashboard-assets.mjs)
  const packed = read('../src/assets.js');
  assert.ok(packed.includes('release-alert') && packed.includes('export function releaseAlert'), 'node tools/dashboard-assets.mjs');
});
