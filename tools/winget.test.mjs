// The winget manifests (tools/winget/make.mjs): node --test tools/winget.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { manifests, ID, SCHEMA } from './winget/make.mjs';

const rel = { tag: 'v1.2.0', version: '1.2.0', asset: 'Pickroute.exe', published: '2026-12-10', sha256: 'ab'.repeat(32) };

test('winget: three files, one schema, the exe of that one release and its SHA-256', () => {
  const m = manifests(rel);
  assert.deepEqual(Object.keys(m).sort(), [`${ID}.installer.yaml`, `${ID}.locale.en-US.yaml`, `${ID}.yaml`]);
  for (const t of Object.values(m)) {
    assert.ok(t.includes(`ManifestVersion: ${SCHEMA}\n`) && t.includes('PackageVersion: 1.2.0\n') && t.includes(`PackageIdentifier: ${ID}\n`));
    assert.ok(!/latest/i.test(t), 'never a releases/latest address');
  }
  const inst = m[`${ID}.installer.yaml`];
  assert.ok(inst.includes('InstallerType: portable\n') && inst.includes('RequireExplicitUpgrade: true\n'));
  assert.ok(inst.includes('InstallerUrl: https://github.com/Sepd0x/pickroute/releases/download/v1.2.0/Pickroute.exe\n'));
  assert.ok(inst.includes(`InstallerSha256: ${'AB'.repeat(32)}\n`), 'the SHA-256 in capitals');
  assert.ok(!/^Scope:/m.test(inst), 'winget validate warns about Scope on a portable');
});

test('winget: no test builds, no other exe, no missing hash', () => {
  assert.throws(() => manifests({ ...rel, version: '1.2.0-beta.1' }));
  assert.throws(() => manifests({ ...rel, asset: 'CS2IPChanger.exe' }));
  assert.throws(() => manifests({ ...rel, sha256: '' }));
});
