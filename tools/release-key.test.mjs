// release-key.mjs sign and stable need the proof from the test VMs for the exe they sign: node --test tools/release-key.test.mjs
// No network and no key: the proofs are made up in a temporary folder.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { proofProblems, previousStable, latestProblem, PROOF_DIR, SIGN_RUNS, STABLE_RUNS } from './release-key.mjs';

const ROOT = fileURLToPath(new URL('..', import.meta.url));
const SHA = '0123456789abcdef'.repeat(4);
const SINCE = '2026-12-10T15:37:01Z';   // when the exe was put on the draft
// the stable version on GitHub before this one, and its exe: fase4 and fase5 start from it
const FROM = { versao: '1.2.2', sha256: 'fedcba9876543210'.repeat(4) };
const run = (k, over = {}) => ({ veredicto: 'OK', quando: '2026-12-10T16:05:00Z', saida: `out-${k}`, checkpoint: 'limpo', release: true, ensaio: false,
  ...(k === 'fase3' ? {} : { de: { ...FROM, instalada: 'passos' } }), ...over });
const check = (d, sha, since, runs, from = FROM) => proofProblems(d, sha, since, runs, from);
const dirWith = (proof, name = `${SHA}.json`) => {
  const d = mkdtempSync(join(tmpdir(), 'provas-'));
  writeFileSync(join(d, name), typeof proof === 'string' ? proof : JSON.stringify(proof));
  return d;
};
const all = { fase3: run('fase3'), fase4: run('fase4'), fase5: run('fase5') };

test('release key: sign needs fase3 and fase4, stable all three, in publish/provas', () => {
  assert.deepEqual(SIGN_RUNS, ['fase3', 'fase4']);
  assert.deepEqual(STABLE_RUNS, ['fase3', 'fase4', 'fase5']);
  assert.equal(PROOF_DIR, join(ROOT, 'publish', 'provas'));
  assert.match(readFileSync(join(ROOT, '.gitignore'), 'utf8'), /^\/?publish\/?$/m, 'the proofs stay out of git');
});

test('release key: a complete proof for this exe passes', () => {
  assert.deepEqual(check(dirWith(all), SHA, SINCE, STABLE_RUNS), []);
  assert.deepEqual(check(dirWith({ fase3: all.fase3, fase4: all.fase4 }), SHA, SINCE, SIGN_RUNS), [], 'sign does not wait for fase5');
  assert.deepEqual(check(dirWith(all), SHA.toUpperCase(), SINCE, STABLE_RUNS), [], 'the file name is in lower case');
  assert.deepEqual(check(dirWith('﻿' + JSON.stringify(all)), SHA, SINCE, STABLE_RUNS), [], 'a BOM is fine');
});

test('release key: no proof, another exe\'s proof or a broken file refuses', () => {
  assert.match(check(dirWith(all, `${'f'.repeat(64)}.json`), SHA, SINCE, SIGN_RUNS).join(), /no proof from the test VMs/);
  assert.match(check(dirWith('{ not json'), SHA, SINCE, SIGN_RUNS).join(), /isn't valid JSON/);
  assert.match(check(dirWith(all), '', SINCE, SIGN_RUNS).join(), /no SHA-256/);
  assert.match(check(dirWith(all), SHA, undefined, SIGN_RUNS).join(), /no time/);
});

test('release key: each run has to be OK, of the Release exe, not a rehearsal, and after the exe was on the release', () => {
  const lack = (over, runs = STABLE_RUNS, k = 'fase4') => check(dirWith({ ...all, [k]: over === null ? undefined : run(k, over) }), SHA, SINCE, runs);
  const one = (p, re) => { assert.equal(p.length, 1, p.join('; ')); assert.match(p[0], re); };
  one(lack(null), /^fase4 .*: no result/);
  one(lack(null, STABLE_RUNS, 'fase5'), /^fase5 .*: no result/);
  one(lack({ veredicto: 'FALHA' }), /"FALHA", not OK \(see out-fase4\)/);
  one(lack({ veredicto: 'BLOQUEADO' }), /"BLOQUEADO", not OK/);
  one(lack({ veredicto: 'ok' }), /not OK/);
  one(lack({ release: false }), /not a run of the Release exe/);
  one(lack({ release: 'true' }), /not a run of the Release exe/);
  one(lack({ ensaio: true }), /a rehearsal/);
  one(lack({ ensaio: undefined }), /a rehearsal/);
  one(lack({ quando: '2026-12-10T15:00:00Z' }), /before this exe was on the release/);
  one(lack({ quando: SINCE }), /before this exe was on the release/);
  one(lack({ quando: 'yesterday' }), /no valid time/);
  one(lack({ quando: undefined }), /no valid time/);
  // sign only looks at fase3 and fase4: a fase5 missing or failed doesn't stop it, but stops stable
  assert.deepEqual(check(dirWith({ ...all, fase5: run('fase5', { veredicto: 'FALHA' }) }), SHA, SINCE, SIGN_RUNS), []);
  assert.equal(check(dirWith({ ...all, fase5: run('fase5', { veredicto: 'FALHA' }) }), SHA, SINCE, STABLE_RUNS).length, 1);
  // every problem is named, not only the first
  assert.equal(check(dirWith({ fase3: run('fase3', { veredicto: 'FALHA', ensaio: true }) }), SHA, SINCE, STABLE_RUNS).length, 4);
});

test('release key: fase4 and fase5 have to start from the stable version before this one, fase3 from nothing', () => {
  const lack = (de, k = 'fase4', from = FROM) => check(dirWith({ ...all, [k]: run(k, { de }) }), SHA, SINCE, STABLE_RUNS, from);
  const one = (p, re) => { assert.equal(p.length, 1, p.join('; ')); assert.match(p[0], re); };
  // the VM ran the update from 1.2.1, while people update from 1.2.2
  one(lack({ versao: '1.2.1', sha256: FROM.sha256 }), /^fase4 .*: started from 1\.2\.1, not from 1\.2\.2/);
  one(lack({ versao: '1.2.1', sha256: FROM.sha256 }, 'fase5'), /^fase5 .*: started from 1\.2\.1, not from 1\.2\.2/);
  one(lack({ versao: 'v1.2.2', sha256: FROM.sha256 }), /started from v1\.2\.2, not from 1\.2\.2/);
  one(lack({ versao: '1.2.3', sha256: FROM.sha256 }), /started from 1\.2\.3/);
  // the right version, but another exe than the one on its release
  one(lack({ versao: '1.2.2', sha256: SHA }), /not the Pickroute\.exe of 1\.2\.2/);
  one(lack({ versao: '1.2.2', sha256: FROM.sha256.toUpperCase() }), /not the Pickroute\.exe of 1\.2\.2/);
  one(lack({ versao: '1.2.2' }), /not the Pickroute\.exe of 1\.2\.2/);
  // the right exe, but not installed through its install steps before the update (null: the steps didn't finish)
  one(lack({ ...FROM }), /^fase4 .*: 1\.2\.2 wasn't installed through the install steps/);
  one(lack({ ...FROM, instalada: null }, 'fase5'), /^fase5 .*: 1\.2\.2 wasn't installed through the install steps .*null/);
  one(lack({ ...FROM, instalada: 'atalho' }), /"atalho", not "passos"/);
  // no "de", or null (the run stopped before it read the exe it starts from)
  one(lack(undefined), /^fase4 .*: doesn't say which version it started from/);
  one(lack(null), /doesn't say which version it started from/);
  one(lack(null, 'fase5'), /^fase5 .*: doesn't say which version it started from/);
  one(lack('1.2.2'), /doesn't say which version it started from/);
  // without the previous stable version from GitHub nothing can be checked: refused, not let through
  one(proofProblems(dirWith(all), SHA, SINCE, SIGN_RUNS), /^fase4 .*: no previous stable version to check it against/);
  assert.equal(check(dirWith(all), SHA, SINCE, STABLE_RUNS, { versao: '1.2.2' }).length, 2, 'no SHA-256 of the previous exe');
  // fase3 is a new install: no "de" needed, and none is looked at
  assert.deepEqual(check(dirWith({ ...all, fase3: run('fase3', { de: null }) }), SHA, SINCE, STABLE_RUNS), []);
  assert.deepEqual(proofProblems(dirWith({ fase3: run('fase3') }), SHA, SINCE, ['fase3']), []);
  // sign looks at fase4 too
  one(check(dirWith({ ...all, fase4: run('fase4', { de: { versao: '1.2.1', sha256: FROM.sha256 } }) }), SHA, SINCE, SIGN_RUNS), /^fase4 .*: started from 1\.2\.1/);
});

test('release key: the previous stable version is the newest one on GitHub below this tag, not a draft or a pre-release', () => {
  const r = (tagName, isDraft = false, isPrerelease = false) => ({ tagName, isDraft, isPrerelease });
  const list = [r('v1.3.0-beta.1', false, true), r('v1.2.3', false, true), r('v1.2.4', true), r('v1.2.2'), r('v1.2.1'), r('v1.10.0', true), r('v1.1.0'), r('v1.0.0-beta.14')];
  assert.equal(previousStable(list, 'v1.2.3'), '1.2.2', 'the draft and the pre-release of 1.2.3 are not it');
  assert.equal(previousStable([...list, r('v1.2.3')], 'v1.2.3'), '1.2.2', 'stable run again on 1.2.3, already Latest');
  assert.equal(previousStable([r('v1.2.10'), r('v1.2.9'), r('v1.2.11', false, true)], 'v1.2.11'), '1.2.10', 'numbers, not letters');
  assert.equal(previousStable([r('v1.2.2'), r('v1.3.0')], 'v1.2.3'), '1.2.2', 'a newer stable version is not where 1.2.3 starts from');
  assert.equal(previousStable([r('v1.2.2', true), r('v1.2.2-rc', false)], 'v1.2.3'), null);
  assert.equal(previousStable([], 'v1.2.3'), null);
  assert.equal(previousStable(list, 'v1.3.0-beta.2'), '1.2.2', 'a beta starts from the stable version too');
});

test('release key: sign checks the proof before the attestation, the passphrase and the upload', () => {
  const src = readFileSync(join(ROOT, 'tools', 'release-key.mjs'), 'utf8');
  const sign = src.slice(src.indexOf('async function sign()'), src.indexOf('async function stable()'));
  const proof = sign.indexOf('needProof(files, since, SIGN_RUNS');
  assert.ok(proof > 0 && proof < sign.indexOf("'attestation', 'verify'") && proof < sign.indexOf("ask('Passphrase")
    && proof < sign.indexOf("'release', 'upload'"), 'the proof first');
  const stable = src.slice(src.indexOf('async function stable()'));
  const sp = stable.indexOf('needProof(files, since, STABLE_RUNS');
  assert.ok(sp > 0 && sp < stable.indexOf("'--prerelease=false', '--latest'"), 'stable checks fase5 before it makes it Latest');
});

test('release key: run alone it says how; stable refuses a known bad version before asking GitHub anything', () => {
  const node = (...a) => spawnSync(process.execPath, ['tools/release-key.mjs', ...a], { cwd: ROOT, encoding: 'utf8', env: { ...process.env, PATH: '' }, timeout: 30_000 });
  const help = node();
  assert.equal(help.status, 0);
  assert.match(help.stdout, /release-key\.mjs stable <tag>/);
  const bad = node('stable', 'v1.2.1');
  assert.equal(bad.status, 1);
  assert.match(bad.stderr, /1\.2\.1 is in tools\/known-bad\.json/);
  assert.match(node('stable', 'v1.2.3-beta.1').stderr, /usage/, 'only a stable version');
});

test('release key: sign refuses a known bad version too, before asking git or GitHub anything', () => {
  const r = spawnSync(process.execPath, ['tools/release-key.mjs', 'sign', 'v1.2.0'], { cwd: ROOT, encoding: 'utf8', env: { ...process.env, PATH: '' }, timeout: 30_000 });
  assert.equal(r.status, 1);
  assert.match(r.stderr, /1\.2\.0 is in tools\/known-bad\.json/);
});

test('release key: GitHub\'s Latest has to be the version it should be after the edit', () => {
  const list = (latest) => [{ tagName: 'v1.2.3', isLatest: latest === 'v1.2.3' }, { tagName: 'v1.2.4', isLatest: latest === 'v1.2.4' }];
  assert.equal(latestProblem(list('v1.2.3'), 'v1.2.3'), null, 'the pre-release left the previous stable Latest');
  assert.equal(latestProblem(list('v1.2.3'), '1.2.3'), null, 'with or without the v');
  assert.match(latestProblem(list('v1.2.4'), 'v1.2.3'), /Latest is v1\.2\.4, not v1\.2\.3/, 'a pre-release made Latest');
  assert.match(latestProblem(list(null), 'v1.2.3'), /Latest is none/);
  assert.match(latestProblem([{ tagName: 'v1.2.3', isLatest: true }, { tagName: 'v1.2.4', isLatest: true }], 'v1.2.3'), /v1\.2\.3, v1\.2\.4/, 'two Latest is not one');
  const src = readFileSync(join(ROOT, 'tools', 'release-key.mjs'), 'utf8');
  const sign = src.slice(src.indexOf('async function sign()'), src.indexOf('async function stable()'));
  assert.ok(sign.indexOf('checkLatest(') > sign.indexOf("'--draft=false', '--prerelease'"), 'sign checks the Latest after it publishes the pre-release');
  const stable = src.slice(src.indexOf('async function stable()'));
  assert.ok(stable.indexOf('checkLatest(tag') > stable.indexOf("'--prerelease=false', '--latest'"), 'stable checks its own tag is Latest');
});
