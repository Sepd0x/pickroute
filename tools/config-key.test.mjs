// tools/config-key.mjs: signs the project config the way the app reads it (src/Core/RemoteConfig.cs), with the app's limits, and
// stricter where a typo would turn nothing off. The key here is made in the test; the project's never comes near the repo.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import { readFileSync } from 'node:fs';
import { REPO_FILE, problems, signBlock, readBlock, message, example, SWITCHES, KINDS, MAX_BYTES, MAX_HEADER, MAX_OFF, MAX_NOTICES, MAX_REASON, MAX_TEXT, MAX_LIFE_DAYS, DOMAIN } from './config-key.mjs';

const cs = readFileSync(new URL('../src/Core/RemoteConfig.cs', import.meta.url), 'utf8');
const now = new Date('2026-12-04T12:00:00Z');
const dated = (cfg, days = 30) => ({ ...cfg, issued: '2026-12-04T12:00:00Z', expires: new Date(now.getTime() + days * 864e5).toISOString().replace(/\.\d+Z$/, 'Z') });
const pair = () => crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' });
const spki = (k) => k.export({ type: 'spki', format: 'der' }).toString('base64');

test('config-key: the example is a good config', () => {
  assert.deepEqual(problems(dated(example(5)), now), []);
});

test('config-key: the same limits, names and signed message as the app', () => {
  const num = (name) => Number(cs.match(new RegExp(`\\b${name} = ([0-9 *]+)[,;]`))[1].split('*').reduce((a, b) => a * Number(b), 1));
  assert.equal(MAX_BYTES, num('MaxBytes'));
  assert.equal(MAX_HEADER, num('MaxHeader'));
  assert.equal(MAX_OFF, num('MaxOff'));
  assert.equal(MAX_NOTICES, num('MaxNotices'));
  assert.equal(MAX_REASON, num('MaxReason'));
  assert.equal(MAX_TEXT, num('MaxText'));
  assert.match(cs, new RegExp(`MaxLife = TimeSpan\\.FromDays\\(${MAX_LIFE_DAYS}\\)`));
  assert.match(cs, /const string Domain = "Pickroute config\\n";/);
  assert.equal(DOMAIN, 'Pickroute config\n');
  // the file in the repo that the copies with the count off read from GitHub
  assert.match(cs, /public const string RepoFile = "config\/pickroute-config\.sig";/);
  assert.ok(REPO_FILE.replace(/\\/g, '/').endsWith('/config/pickroute-config.sig'));
  assert.deepEqual([...cs.matchAll(/\["([a-z-]+)"\] = ProjectSwitch\./g)].map((m) => m[1]).sort(), [...SWITCHES].sort());
  assert.deepEqual(KINDS, ['security', 'news']);
  assert.deepEqual(message('{}'), Buffer.from('Pickroute config\n{}'));
});

test('config-key: refuses what the app would refuse, and a part or kind it would quietly leave alone', () => {
  const bad = (cfg) => problems(cfg, now);
  assert.ok(bad(dated({ serial: 0 })).length);
  assert.ok(bad({ serial: 1, issued: '2026-12-04', expires: '2026-12-30T00:00:00Z' }).some((p) => p.includes('issued')));
  assert.ok(bad(dated({ serial: 1 }, 61)).some((p) => p.includes('more than 60 days')));
  assert.ok(bad({ serial: 1, issued: '2026-10-01T00:00:00Z', expires: '2026-11-01T00:00:00Z' }).some((p) => p.includes('expired')));
  assert.ok(bad(dated({ serial: 1, off: [{ what: 'protection', reason: 'x' }] })).some((p) => p.includes('off[0].what')));
  assert.ok(bad(dated({ serial: 1, off: [{ what: 'idle', reason: { 'pt-BR': 'x' } }] })).some((p) => p.includes('English')));
  assert.ok(bad(dated({ serial: 1, off: [{ what: 'idle', reason: 'x'.repeat(MAX_REASON + 1) }] })).some((p) => p.includes('longer')));
  assert.ok(bad(dated({ serial: 1, off: [{ what: 'idle', reason: 'two\nlines' }] })).some((p) => p.includes('one line')));
  assert.ok(bad(dated({ serial: 1, off: [{ what: 'idle', reason: 'x', to: 'latest' }] })).some((p) => p.includes('version')));
  assert.ok(bad(dated({ serial: 1, notices: [{ id: 'a', kind: 'popup', text: 'x' }] })).some((p) => p.includes('kind')));
  assert.ok(bad(dated({ serial: 1, notices: [{ id: 'a', kind: 'news', text: 'x', link: 'https://example.com' }] })).some((p) => p.includes('link')));
  assert.ok(bad(dated({ serial: 1, notices: [{ id: 'a', kind: 'news', text: 'x' }, { id: 'a', kind: 'news', text: 'y' }] })).some((p) => p.includes('twice')));
  assert.ok(bad(dated({ serial: 1, notices: [{ id: 'Has Space', kind: 'news', text: 'x' }] })).some((p) => p.includes('id')));
});

test('config-key: a signed block reads back with its key only, and not once changed', () => {
  const k = pair(), other = pair();
  const json = JSON.stringify(dated(example(2)));
  const block = signBlock(json, k.privateKey);
  assert.equal(readBlock(block, spki(k.publicKey)), json);
  assert.equal(readBlock(block, spki(other.publicKey)), null);
  const [body, sig] = block.split('.');
  const changed = Buffer.from(Buffer.from(body, 'base64').toString().replace('"serial":2', '"serial":3')).toString('base64') + '.' + sig;
  assert.equal(readBlock(changed, spki(k.publicKey)), null);
  assert.throws(() => signBlock(JSON.stringify({ pad: 'x'.repeat(MAX_BYTES) }), k.privateKey), /more than/);
});

test('config-key: the block the tool made reads in the app (the same fixture as tests/ConfigRemotaTests.cs)', () => {
  const f = JSON.parse(readFileSync(new URL('../tests/fixtures/config-block.json', import.meta.url), 'utf8'));
  const json = readBlock(f.block, f.publicKey);
  assert.ok(json);
  assert.equal(JSON.parse(json).serial, 7);
  assert.notEqual(f.publicKey, cs.match(/PublicKey = "([^"]*)"/)?.[1], 'the fixture is never the project key');
});

test('config-key: the private key stays out of the repo, the Worker and the console', () => {
  const src = readFileSync(new URL('./config-key.mjs', import.meta.url), 'utf8');
  assert.match(src, /if \(insideRepo\(out\)\) fail\('the key would be inside the repo/);
  assert.equal((src.match(/privateKey\.export\(/g) || []).length, 1, 'exported once, to the file, encrypted');
  assert.match(src, /cipher: 'aes-256-cbc', passphrase: pass/);
  assert.ok(!/console\.log\([^)]*(privateKey|pass\b|key\))/.test(src), 'never printed');
  assert.match(readFileSync(new URL('../.gitignore', import.meta.url), 'utf8'), /\*\.pem/);
  const cfgCs = readFileSync(new URL('../src/Core/ConfigKey.cs', import.meta.url), 'utf8');
  assert.match(cfgCs, /public const string PublicKey = "[A-Za-z0-9+/=]*";/);
  assert.ok(!/PRIVATE/.test(cfgCs));
});
