// tools/data-key.mjs: signs data updates the way the app reads them (src/Core/DataUpdates.cs), with the app's rules. The keys here are
// made in the test; the project's never comes near the repo.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import { readFileSync, existsSync, mkdtempSync, writeFileSync, rmSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileProblems, manifestBytes, sign, verify, keyId, message, sha256, DOMAIN, SCHEMA, FILES, PARAMS, NEVER, CONTINENTS,
  MAX_MANIFEST, MAX_FILE, MAX_OFF, MAX_LIST, MAX_REASON, MAX_LIFE_DAYS, MAX_REVISION, signedOld } from './data-key.mjs';
import { SWITCHES } from './config-key.mjs';

const read = (p) => readFileSync(new URL('../' + p, import.meta.url), 'utf8');
const cs = read('src/Core/DataUpdates.cs');
const pair = () => crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' });
const spki = (k) => k.export({ type: 'spki', format: 'der' }).toString('base64');
const opts = { revision: 2, min: '1.2.0', max: '1.2.99', publishedAt: '2026-12-07T12:00:00Z', expiresAt: '2027-01-06T12:00:00Z' };

test('data-key: the same limits, names, files and signed message as the app', () => {
  const num = (name) => Number(cs.match(new RegExp(`\\b${name} = ([0-9 *]+)[,;]`))[1].split('*').reduce((a, b) => a * Number(b), 1));
  assert.equal(MAX_MANIFEST, num('MaxManifest'));
  assert.equal(MAX_FILE, num('MaxFile'));
  assert.equal(MAX_OFF, num('MaxOff'));
  assert.equal(MAX_LIST, num('MaxList'));
  assert.equal(MAX_REASON, num('MaxReason'));
  assert.match(cs, new RegExp(`MaxLife = TimeSpan\\.FromDays\\(${MAX_LIFE_DAYS}\\)`));
  assert.match(cs, /const string Domain = "Pickroute data\\n";/);
  assert.match(cs, new RegExp(`public const int SchemaVersion = ${SCHEMA};`));
  assert.equal(DOMAIN, 'Pickroute data\n');
  assert.deepEqual(message(Buffer.from('{}')), Buffer.from('Pickroute data\n{}'));
  assert.deepEqual(FILES, [...cs.match(/KnownFiles = \[([^\]]+)\]/)[1].matchAll(/"([^"]+)"/g)].map((m) => m[1]));
  assert.deepEqual(NEVER, [...cs.match(/Never =\s*\[([^\]]+)\]/)[1].matchAll(/"([^"]+)"/g)].map((m) => m[1]));
  // each number: its name and its limits
  const rules = [...cs.matchAll(/new\(DataParam\.\w+, "([a-z0-9-]+)", [^,]+, (\d+), (\d+),/g)].map((m) => [m[1], [Number(m[2]), Number(m[3])]]);
  assert.deepEqual(Object.fromEntries(rules), PARAMS);
  assert.equal(rules.length, (cs.match(/public enum DataParam\s*\{([^}]+)\}/)[1].match(/\w+/g) ?? []).length);
  const regions = read('src/Core/Network/Regions.cs');
  assert.deepEqual(CONTINENTS, [...regions.match(/ContinentOrder = \{([^}]+)\}/)[1].matchAll(/"([^"]+)"/g)].map((m) => m[1]));
});

test('data-key: the files in data/ pass the app rules', () => {
  for (const f of FILES) if (existsSync(new URL('../data/' + f, import.meta.url))) assert.deepEqual(fileProblems(f, JSON.parse(read('data/' + f))), [], f);
});

test('data-key: signs and verifies, and the key id names the key', () => {
  const a = pair(), b = pair();
  const files = { 'params.json': Buffer.from('{"server-ask-seconds":40}\n') };
  const m = manifestBytes(files, opts);
  const parsed = JSON.parse(m.toString('utf8'));
  assert.deepEqual(Object.keys(parsed), ['schemaVersion', 'revision', 'minAppVersion', 'maxAppVersion', 'publishedAt', 'expiresAt', 'files']);
  assert.deepEqual(parsed.files, [{ name: 'params.json', sha256: sha256(files['params.json']), size: files['params.json'].length }]);
  const sig = sign(m, a.privateKey);
  assert.equal(sig.split('.')[0], keyId(spki(a.publicKey)));
  assert.match(sig.split('.')[0], /^[0-9a-f]{16}$/);
  assert.ok(verify(m, sig, [spki(a.publicKey)]));
  assert.ok(verify(m, sig, [spki(b.publicKey), spki(a.publicKey)]), 'the key in use or the next');
  assert.ok(!verify(m, sig, [spki(b.publicKey)]), 'a key it does not carry');
  assert.ok(!verify(Buffer.from(m.toString('utf8').replace('"revision": 2', '"revision": 3')), sig, [spki(a.publicKey)]), 'changed after signing');
});

test('data-key: refuses what the app refuses', () => {
  const bad = (name, v) => fileProblems(name, v);
  assert.deepEqual(bad('flags.json', { off: [{ what: 'automations', reason: 'Broke', from: '1.2.0' }] }), []);
  assert.ok(bad('flags.json', { off: [{ what: 'protection', reason: 'x' }] }).some((p) => p.includes('never controlled')));
  assert.ok(bad('flags.json', { off: [{ what: 'kill-switch', reason: 'x' }] }).some((p) => p.includes('never controlled')));
  assert.ok(bad('flags.json', { off: [{ what: 'idle' }] }).length, 'no reason');
  assert.ok(bad('flags.json', { off: [], url: 'https://example.com' }).some((p) => p.includes('never controlled')));
  assert.ok(bad('flags.json', { off: [{ what: 'nope', reason: 'x' }] }).length);
  assert.deepEqual(bad('params.json', { 'server-ask-seconds': 30 }), []);
  assert.ok(bad('params.json', { 'server-ask-seconds': 5 }).some((p) => p.includes('outside 10 to 300')));
  assert.ok(bad('params.json', { 'server-ask-seconds': 30.5 }).length);
  assert.ok(bad('params.json', { telemetry: 0 }).some((p) => p.includes('never controlled')));
  assert.ok(bad('params.json', { 'something-new': 1 }).some((p) => p.includes('unknown field')));
  assert.deepEqual(bad('lists.json', { continents: { Kenya: 'Africa' }, phoneVendors: { '1EBF': 'Example' }, providers: ['Example Cloud'] }), []);
  assert.ok(bad('lists.json', { continents: { Kenya: 'Atlantis' } }).length);
  assert.ok(bad('lists.json', { phoneVendors: { '1ebf': 'Example' } }).length, 'lowercase VID');
  assert.ok(bad('lists.json', { cityNames: { Nairobi: 'https://x.example/a' } }).length, 'a link is no name');
  assert.ok(bad('lists.json', { commands: [] }).some((p) => p.includes('never controlled')));
  assert.ok(bad('other.json', {}).length);
  // every part the config can turn off, data can too (one closed list)
  for (const s of SWITCHES) assert.deepEqual(bad('flags.json', { off: [{ what: s, reason: 'x' }] }), [], s);
  for (const n of NEVER) assert.ok(!SWITCHES.includes(n) && !(n in PARAMS), n);
});

test('data-key: the private key never goes in the repo', () => {
  const tool = read('tools/data-key.mjs');
  assert.match(tool, /insideRepo\(out\)\) fail/);
  assert.match(read('.gitignore'), /^\*\.pem$/m);
  assert.doesNotMatch(read('src/Core/DataKey.cs'), /PRIVATE KEY/);
  // the fixture's key is a throwaway public key only
  const fx = JSON.parse(read('tests/fixtures/data-revision.json'));
  assert.ok(!JSON.stringify(fx).includes('PRIVATE'));
  assert.ok(verify(Buffer.from(fx.manifest, 'base64'), fx.signature, [fx.publicKey]));
  assert.ok(!verify(Buffer.from(fx.manifest, 'base64'), fx.signature, [...read('src/Core/DataKey.cs').matchAll(/"([A-Za-z0-9+/=]{60,})"/g)].map((m) => m[1])));
});

test('data-key: the next revision comes only from a signed manifest, never past the app ceiling', () => {
  assert.match(cs, new RegExp(`MaxRevision = ${MAX_REVISION.toLocaleString('en-US').replace(/,/g, '_')};`));
  const k = pair(), keys = [spki(k.publicKey)];
  const dir = mkdtempSync(path.join(os.tmpdir(), 'data-key-'));
  try {
    assert.equal(signedOld(keys, dir), null, 'no manifest yet: revision 1 comes next');
    const m = manifestBytes({ 'flags.json': Buffer.from('{"off":[]}') }, { ...opts, revision: 7 });
    writeFileSync(path.join(dir, 'manifest.json'), m);
    writeFileSync(path.join(dir, 'manifest.sig'), sign(m, k.privateKey));
    assert.equal(signedOld(keys, dir).revision, 7);
    // someone edits the number in the repo: the tool refuses instead of signing past it
    writeFileSync(path.join(dir, 'manifest.json'), m.toString('utf8').replace('"revision": 7', '"revision": 9000000000'));
    assert.throws(() => signedOld(keys, dir), /not signed/);
    // a manifest signed by another key isn't taken either
    writeFileSync(path.join(dir, 'manifest.json'), m);
    assert.throws(() => signedOld([spki(pair().publicKey)], dir), /not signed/);
    const big = manifestBytes({ 'flags.json': Buffer.from('{"off":[]}') }, { ...opts, revision: MAX_REVISION + 1 });
    writeFileSync(path.join(dir, 'manifest.json'), big);
    writeFileSync(path.join(dir, 'manifest.sig'), sign(big, k.privateKey));
    assert.throws(() => signedOld(keys, dir), /from 1 to/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});
