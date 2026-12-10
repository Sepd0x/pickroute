// release-key.mjs sign and stable need the proof from the test VMs for the exe they sign: node --test tools/release-key.test.mjs
// No network and no key: the proofs are made up in a temporary folder.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { proofProblems, PROOF_DIR, SIGN_RUNS, STABLE_RUNS } from './release-key.mjs';

const ROOT = fileURLToPath(new URL('..', import.meta.url));
const SHA = '0123456789abcdef'.repeat(4);
const SINCE = '2026-12-10T15:37:01Z';   // when the exe was put on the draft
const run = (k, over = {}) => ({ veredicto: 'OK', quando: '2026-12-10T16:05:00Z', saida: `out-${k}`, checkpoint: 'limpo', release: true, ensaio: false, ...over });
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
  assert.deepEqual(proofProblems(dirWith(all), SHA, SINCE, STABLE_RUNS), []);
  assert.deepEqual(proofProblems(dirWith({ fase3: all.fase3, fase4: all.fase4 }), SHA, SINCE, SIGN_RUNS), [], 'sign does not wait for fase5');
  assert.deepEqual(proofProblems(dirWith(all), SHA.toUpperCase(), SINCE, STABLE_RUNS), [], 'the file name is in lower case');
  assert.deepEqual(proofProblems(dirWith('﻿' + JSON.stringify(all)), SHA, SINCE, STABLE_RUNS), [], 'a BOM is fine');
});

test('release key: no proof, another exe\'s proof or a broken file refuses', () => {
  assert.match(proofProblems(dirWith(all, `${'f'.repeat(64)}.json`), SHA, SINCE, SIGN_RUNS).join(), /no proof from the test VMs/);
  assert.match(proofProblems(dirWith('{ not json'), SHA, SINCE, SIGN_RUNS).join(), /isn't valid JSON/);
  assert.match(proofProblems(dirWith(all), '', SINCE, SIGN_RUNS).join(), /no SHA-256/);
  assert.match(proofProblems(dirWith(all), SHA, undefined, SIGN_RUNS).join(), /no time/);
});

test('release key: each run has to be OK, of the Release exe, not a rehearsal, and after the exe was on the release', () => {
  const lack = (over, runs = STABLE_RUNS, k = 'fase4') => proofProblems(dirWith({ ...all, [k]: over === null ? undefined : run(k, over) }), SHA, SINCE, runs);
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
  assert.deepEqual(proofProblems(dirWith({ ...all, fase5: run('fase5', { veredicto: 'FALHA' }) }), SHA, SINCE, SIGN_RUNS), []);
  assert.equal(proofProblems(dirWith({ ...all, fase5: run('fase5', { veredicto: 'FALHA' }) }), SHA, SINCE, STABLE_RUNS).length, 1);
  // every problem is named, not only the first
  assert.equal(proofProblems(dirWith({ fase3: run('fase3', { veredicto: 'FALHA', ensaio: true }) }), SHA, SINCE, STABLE_RUNS).length, 4);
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
