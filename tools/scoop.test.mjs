// The Scoop manifest (tools/scoop/make.mjs): node --test tools/scoop.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { manifest } from './scoop/make.mjs';

const rel = { tag: 'v1.2.2', version: '1.2.2', asset: 'Pickroute.exe', published: '2026-12-10', sha256: 'ab'.repeat(32) };

test('scoop: the exe of that one release, its SHA-256, a command and a shortcut', () => {
  const t = manifest(rel), m = JSON.parse(t);
  assert.equal(m.version, '1.2.2');
  assert.equal(m.architecture['64bit'].url, 'https://github.com/Sepd0x/pickroute/releases/download/v1.2.2/Pickroute.exe');
  assert.equal(m.architecture['64bit'].hash, 'ab'.repeat(32));
  assert.equal(m.bin, 'Pickroute.exe');
  assert.deepEqual(m.shortcuts, [['Pickroute.exe', 'Pickroute']]);
  assert.equal(m.license.url, 'https://github.com/Sepd0x/pickroute/blob/v1.2.2/LICENSE');
  assert.ok(!/latest/i.test(t), 'never a releases/latest address');
  assert.ok(!('autoupdate' in m), 'no autoupdate: the next hash comes from release.json, not from the .sha256 next to the exe');
  assert.ok(t.endsWith('}\n') && !t.includes('\r'), 'one file, LF');
});

test('scoop: no test builds, no other exe, no missing hash, no tag that is not the version', () => {
  assert.throws(() => manifest({ ...rel, version: '1.2.2-beta.1', tag: 'v1.2.2-beta.1' }));
  assert.throws(() => manifest({ ...rel, asset: 'CS2IPChanger.exe' }));
  assert.throws(() => manifest({ ...rel, sha256: '' }));
  assert.throws(() => manifest({ ...rel, tag: 'v1.1.1' }));
});

test('scoop: never a version in tools/known-bad.json (1.2.0 and 1.2.1: a new install is broken)', () => {
  for (const v of ['1.2.0', '1.2.1']) assert.throws(() => manifest({ ...rel, tag: `v${v}`, version: v }), /known-bad\.json/, v);
});

test('scoop: the release in site/release.json makes a manifest', () => {
  const now = JSON.parse(readFileSync(new URL('../site/release.json', import.meta.url), 'utf8'));
  assert.equal(JSON.parse(manifest(now)).version, now.version);
});
