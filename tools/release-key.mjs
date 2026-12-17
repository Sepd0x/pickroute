#!/usr/bin/env node
// The key that signs releases. The app only installs an update whose .sha256 (with the version) is signed with it.
//
//   node tools/release-key.mjs new [--out <file>]     once: makes the key (asks for a passphrase), writes its public half to src/Core/UpdateKey.cs
//   node tools/release-key.mjs sign <tag> [--key <file>] [--no-publish]
//                                                      per release, after the workflow made the draft: checks Pickroute.exe against
//                                                      its .sha256 and its build attestation (built from the commit the tag
//                                                      has in this clone, on main or a release/ branch), signs the .sha256, uploads
//                                                      Pickroute.exe.sha256.sig, publishes it as a pre-release (the test channel)
//   node tools/release-key.mjs stable <tag>            after the update from inside the app was tried on it: makes the signed
//                                                      pre-release stable and Latest
//
// Neither runs without the proof from the test virtual machines that this exe, byte for byte, works for people: the file
// publish/provas/<SHA-256 of the exe, lower case>.json (outside git), which the VM scripts write. Each run is a key with
// {"veredicto":"OK|FALHA|BLOQUEADO","quando":"<ISO 8601>","saida":"<folder>","checkpoint":"<name>","release":true,"ensaio":false}:
//   fase3  a new install on a clean VM, from the download to the app open and sending its count      sign and stable
//   fase4  the update over an installed previous version, by the new exe                              sign and stable
//   fase5  the update from inside the app, which needs the signed pre-release on GitHub              stable
// Each has to be OK, of the Release exe, not a rehearsal, and run after the exe was put on the release. fase4 and fase5 also
// carry "de":{"versao":"1.2.2","sha256":"<SHA-256 of the exe they started from, lower case>","instalada":"passos"}, which has
// to be the stable version on GitHub before this one and its Pickroute.exe, installed through its install steps: that is where
// and how people update from.
//
// The private key never goes in the repo or on GitHub (the tool refuses a path inside the repo, and *.pem is in .gitignore).
// Keep a copy somewhere offline: losing it means the installed apps can't update by themselves any more.
// Needs Node 18+ and the GitHub CLI (gh) logged in.

import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { knownBad } from './release-gate.mjs';

const REPO = 'Sepd0x/pickroute';
// From 1.1.0 a release carries only Pickroute.exe, with its .sha256 and .sig (.github/workflows/release.yml: the
// old name confused people downloading). 1.0.0 and newer update from it (Updater.ReleaseExe); 1.0.1 was the last with CS2IPChanger.exe
// too, and the betas up to beta.14 open the release page to download it by hand.
const EXES = ['Pickroute.exe'];
const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const KEY_CS = path.join(ROOT, 'src', 'Core', 'UpdateKey.cs');
const DEFAULT_KEY = path.join(os.homedir(), 'cs2ipchanger-release-key.pem');
export const PROOF_DIR = path.join(ROOT, 'publish', 'provas');
export const VM_RUNS = {
  fase3: 'the new install on a clean VM',
  fase4: 'the update over the previous version by the new exe',
  fase5: 'the update from inside the app',
};
export const SIGN_RUNS = ['fase3', 'fase4'], STABLE_RUNS = ['fase3', 'fase4', 'fase5'];
/** The runs that update an installed version, and so say which one they started from. */
const UPDATE_RUNS = ['fase4', 'fase5'];

const versionOf = (tag, exact) => (exact ? /^v?(\d+)\.(\d+)\.(\d+)$/ : /^v?(\d+)\.(\d+)\.(\d+)/).exec(tag ?? '')?.slice(1).map(Number);

/**
 * The stable version before this tag ("1.2.2"), from GitHub's list of releases ({ tagName, isDraft, isPrerelease }): the newest
 * plain vX.Y.Z that is neither a draft nor a pre-release and is lower than the tag. null when there is none.
 */
export function previousStable(releases, tag) {
  const mine = versionOf(tag, false);
  if (!mine) return null;
  const lower = (a, b) => (a[0] - b[0] || a[1] - b[1] || a[2] - b[2]) < 0;
  let best = null;
  for (const r of releases ?? []) {
    if (r?.isDraft !== false || r?.isPrerelease !== false) continue;
    const v = versionOf(r.tagName, true);
    if (v && lower(v, mine) && (!best || lower(best, v))) best = v;
  }
  return best ? best.join('.') : null;
}

/**
 * What the proof from the test VMs lacks for the exe with this SHA-256 ([] when nothing): in <dir>/<sha>.json, each of the runs
 * OK, of the Release exe, not a rehearsal, and later than `since` (when the exe was put on the release). fase4 and fase5 also
 * started from `from` ({ versao, sha256 }: the stable version before this one and its exe's SHA-256). Anything else refuses.
 */
export function proofProblems(dir, sha, since, runs, from) {
  if (!/^[0-9a-f]{64}$/i.test(sha ?? '')) return ['no SHA-256 of the exe'];
  const file = path.join(dir, `${sha.toLowerCase()}.json`);
  if (!fs.existsSync(file)) return [`no proof from the test VMs: ${file} isn't there (run ${runs.join(', ')} on this exe first)`];
  let proof;
  try { proof = JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '')); } catch { return [`${file} isn't valid JSON`]; }
  const after = Date.parse(since ?? '');
  if (Number.isNaN(after)) return [`no time for when the exe was put on the release (${since})`];
  const out = [];
  for (const k of runs) {
    const p = proof?.[k];
    const what = `${k} (${VM_RUNS[k] ?? k})`;
    if (!p || typeof p !== 'object') { out.push(`${what}: no result`); continue; }
    if (p.veredicto !== 'OK') out.push(`${what}: ${JSON.stringify(p.veredicto ?? null)}, not OK (see ${p.saida ?? 'its output'})`);
    if (p.release !== true) out.push(`${what}: not a run of the Release exe`);
    if (p.ensaio !== false) out.push(`${what}: a rehearsal, not a real run`);
    const t = /^\d{4}-\d\d-\d\dT\d\d:\d\d/.test(p.quando ?? '') ? Date.parse(p.quando) : NaN;
    if (Number.isNaN(t)) out.push(`${what}: no valid time`);
    else if (t <= after) out.push(`${what}: run at ${p.quando}, before this exe was on the release (${since})`);
    if (!UPDATE_RUNS.includes(k)) continue;
    const de = p.de;
    if (!de || typeof de !== 'object' || typeof de.versao !== 'string') out.push(`${what}: doesn't say which version it started from ("de")`);
    else if (!from?.versao || !/^[0-9a-f]{64}$/.test(from.sha256 ?? '')) out.push(`${what}: no previous stable version to check it against`);
    else if (de.versao !== from.versao) out.push(`${what}: started from ${de.versao}, not from ${from.versao}, the stable version before this one`);
    else if (de.sha256 !== from.sha256) out.push(`${what}: started from an exe (${de.sha256 ?? 'no SHA-256'}) that is not the Pickroute.exe of ${from.versao} (${from.sha256})`);
    // installed the way people installed it (the install steps, with setup.txt, shortcuts and the start task), not by a shortcut
    else if (de.instalada !== 'passos') out.push(`${what}: ${from.versao} wasn't installed through the install steps before the update ("de.instalada" is ${JSON.stringify(de.instalada ?? null)}, not "passos")`);
  }
  return out;
}

/** What is wrong with GitHub's Latest (a list of { tagName, isLatest }): null when exactly `want` is Latest. */
export function latestProblem(releases, want) {
  const bare = (t) => String(t ?? '').replace(/^v/i, '');
  const latest = (releases ?? []).filter((r) => r?.isLatest === true).map((r) => r.tagName);
  return latest.length === 1 && bare(latest[0]) === bare(want) ? null : `GitHub's Latest is ${latest.join(', ') || 'none'}, not ${want}`;
}

const [cmd, ...rest] = process.argv.slice(2);
const opt = (name) => { const i = rest.indexOf(name); return i >= 0 ? rest[i + 1] : undefined; };
const flag = (name) => rest.includes(name);
const fail = (msg) => { console.error('ERROR: ' + msg); process.exit(1); };

/** The same bytes Updater.SignedMessage signs in the app. */
const message = (version, shaFile) => Buffer.concat([Buffer.from(`CS2IPChanger ${version.replace(/^v/i, '')}\n`, 'utf8'), shaFile]);

function publicKeyInRepo() {
  const m = fs.readFileSync(KEY_CS, 'utf8').match(/PublicKey\s*=\s*"([^"]*)"/);
  if (!m) fail(`no PublicKey in ${KEY_CS}`);
  return m[1];
}

// One reader for the whole run (a second one would miss lines the first already took); what you type for a passphrase isn't shown.
// That needs a real console: in Git Bash (mintty) node has no TTY and mintty itself echoes the passphrase into the window and its
// scrollback, so there it stops before asking.
const canHide = (isTTY) => !!isTTY;
let rl, muted = false;
const lines = [], waiting = [];
function ask(question, hidden) {
  if (hidden && !canHide(process.stdin.isTTY))
    fail('this window would show the passphrase as you type it (Git Bash). Run the same command in PowerShell or cmd, or as "winpty node ...".');
  if (!rl) {
    rl = readline.createInterface({ input: process.stdin, output: process.stdout, terminal: !!process.stdin.isTTY });
    rl._writeToOutput = (s) => { if (!muted) rl.output.write(s); };
    rl.on('line', (l) => (waiting.length ? waiting.shift()(l) : lines.push(l)));
  }
  process.stdout.write(question);
  muted = hidden;
  return new Promise((resolve) => {
    const done = (answer) => { muted = false; if (hidden) process.stdout.write('\n'); resolve(answer); };
    lines.length ? done(lines.shift()) : waiting.push(done);
  });
}

function git(args) {
  const r = spawnSync('git', args, { cwd: ROOT, encoding: 'utf8', stdio: 'pipe' });
  if (r.error) fail('git is not installed or not in PATH');
  return { status: r.status, out: (r.stdout || '').trim(), err: (r.stderr || '').trim() };
}

/**
 * The commit the tag points to in this clone, and only if it is on main or a release/* branch here. The signature is tied to that
 * commit: a tag moved on GitHub to another commit (with its own release.yml) gives a build the attestation check below refuses.
 */
function localCommit(tag) {
  const c = git(['rev-parse', '--verify', '--quiet', `refs/tags/${tag}^{commit}`]);
  if (c.status !== 0 || !/^[0-9a-f]{40}$/.test(c.out)) fail(`there is no tag ${tag} in this clone. Make it here (or git fetch --tags) and look at it before signing.`);
  const on = git(['for-each-ref', '--format=%(refname:short)', '--contains', c.out, 'refs/heads/main', 'refs/heads/release']);
  if (on.status !== 0 || !on.out) fail(`${tag} points to ${c.out}, which is not on main or a release/ branch in this clone`);
  return { commit: c.out, branches: on.out.split('\n').join(', ') };
}

function gh(args, { quiet = false } = {}) {
  const r = spawnSync('gh', [...args, '--repo', REPO], { encoding: 'utf8', stdio: quiet ? 'pipe' : ['ignore', 'pipe', 'inherit'] });
  if (r.error) fail('gh is not installed or not in PATH');
  return r;
}

async function newKey() {
  const out = path.resolve(opt('--out') ?? DEFAULT_KEY);
  if (out.toLowerCase().startsWith(ROOT.toLowerCase() + path.sep)) fail('the key would be inside the repo; pick a folder outside it');
  if (fs.existsSync(out)) fail(`${out} already exists`);
  if (publicKeyInRepo() && !flag('--replace')) fail('the repo already has a public key. A new one means the installed apps stop updating by themselves; add --replace if that is really what you want');
  const pass = await ask('Passphrase for the key (12+ characters): ', true);
  if (pass.length < 12) fail('passphrase too short');
  if (await ask('Again: ', true) !== pass) fail('the two passphrases are different');
  const { privateKey, publicKey } = crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' });
  fs.writeFileSync(out, privateKey.export({ type: 'pkcs8', format: 'pem', cipher: 'aes-256-cbc', passphrase: pass }), { flag: 'wx', mode: 0o600 });
  const spki = publicKey.export({ type: 'spki', format: 'der' }).toString('base64');
  fs.writeFileSync(KEY_CS, fs.readFileSync(KEY_CS, 'utf8').replace(/PublicKey\s*=\s*"[^"]*"/, `PublicKey = "${spki}"`));
  console.log(`Private key: ${out} (encrypted with your passphrase)`);
  console.log(`Public key written to ${path.relative(ROOT, KEY_CS)}: commit it before the next release.`);
  console.log('Now keep a copy of the .pem offline (a USB stick, your password manager). Without it the apps can\'t update by themselves.');
}

/**
 * The release of a tag as gh sees it (drafts too), with Pickroute.exe and its .sha256 (and the extra files asked for) downloaded,
 * checked against each other, and the time the exe was put on it (the latest of the release's and the exe's own times).
 */
function downloadRelease(tag, extra = []) {
  const view = gh(['release', 'view', tag, '--json', 'isDraft,isPrerelease,tagName,createdAt,assets']);
  if (view.status !== 0) fail(`no release ${tag} on GitHub yet (did the Release workflow finish?)`);
  const v = JSON.parse(view.stdout);
  const exeAsset = (v.assets || []).find((a) => a.name === EXES[0]);
  const since = [v.createdAt, exeAsset?.createdAt, exeAsset?.updatedAt].filter(Boolean).sort((a, b) => Date.parse(a) - Date.parse(b)).pop();

  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'cs2ipc-sign-'));
  console.log(`Downloading ${EXES.join(' and ')} and their .sha256 from ${tag}…`);
  if (gh(['release', 'download', tag, ...EXES.flatMap((e) => ['-p', e, '-p', `${e}.sha256`]), ...extra.flatMap((e) => ['-p', e]), '-D', dir], { quiet: true }).status !== 0) fail('download failed');
  const files = EXES.map((name) => {
    const exe = path.join(dir, name);
    if (!fs.existsSync(exe) || !fs.existsSync(`${exe}.sha256`)) fail(`the release has no ${name} or no ${name}.sha256`);
    const shaFile = fs.readFileSync(`${exe}.sha256`);
    const actual = crypto.createHash('sha256').update(fs.readFileSync(exe)).digest('hex');
    // Only the exact line the Release workflow writes is signed. A file with more lines (or another name) could carry a second
    // hash that this check never looked at and the app would use.
    if (shaFile.toString('utf8') !== `${actual}  ${name}\n`) fail(`the .sha256 is not exactly "${actual}  ${name}" (the exe's SHA-256) on one line:\n${shaFile.toString('utf8')}`);
    return { name, exe, shaFile, actual };
  });
  if (new Set(files.map((f) => f.actual)).size !== 1) fail(`${EXES.join(' and ')} are not the same file`);
  return { ...v, dir, files, since };
}

/**
 * The stable version before this tag on GitHub and the SHA-256 of its Pickroute.exe (its .sha256): where fase4 and fase5 have to
 * start from. Read from GitHub, not typed in, so a run from an older version can't pass. Undefined when there is none.
 */
function stableBefore(tag) {
  const list = gh(['release', 'list', '--limit', '200', '--json', 'tagName,isDraft,isPrerelease'], { quiet: true });
  if (list.status !== 0) fail('could not list the releases on GitHub');
  const versao = previousStable(JSON.parse(list.stdout), tag);
  if (!versao) return undefined;
  const sha = gh(['release', 'download', `v${versao}`, '-p', `${EXES[0]}.sha256`, '-O', '-'], { quiet: true });
  return { versao, sha256: new RegExp(`^([0-9a-f]{64})  ${EXES[0].replace('.', '\\.')}\\n?$`).exec(sha.stdout ?? '')?.[1] };
}

/** Stops unless GitHub's Latest is `want` after an edit: everyone's update check and the Download links follow it. */
function checkLatest(want, after) {
  const list = gh(['release', 'list', '--limit', '200', '--json', 'tagName,isLatest'], { quiet: true });
  if (list.status !== 0) fail(`${after}, but GitHub's Latest couldn't be read: check on the releases page that it is ${want}`);
  const problem = latestProblem(JSON.parse(list.stdout), want);
  if (problem) fail(`${after}, but ${problem}. Put it back: gh release edit ${want} --latest`);
  console.log(`GitHub's Latest is ${want}.`);
}

/** Stops unless the test VMs proved these runs on this very exe, after it was put on the release (docs/RELEASING.md). */
function needProof(files, since, runs, what, from) {
  const lack = proofProblems(PROOF_DIR, files[0].actual, since, runs, from);
  if (lack.length) fail(`not ${what}: the proof from the test VMs for SHA-256 ${files[0].actual} isn't complete:\n - ${lack.join('\n - ')}`);
  console.log(`Proof from the test VMs: ${runs.join(', ')} OK on this exe, after ${since}, the update from ${from.versao}.`);
}

async function sign() {
  const tag = rest.find((a) => !a.startsWith('--') && a !== opt('--key'));
  if (!tag || !/^v\d+\.\d+\.\d+/.test(tag)) fail('usage: node tools/release-key.mjs sign v1.2.3 [--key <file>] [--no-publish]');
  if (knownBad(tag)) fail(knownBad(tag));
  const pub = publicKeyInRepo();
  if (!pub) fail('the repo has no public key yet: run "node tools/release-key.mjs new" first');
  const { commit, branches } = localCommit(tag);

  const { isDraft, dir, files, since } = downloadRelease(tag);
  const before = stableBefore(tag);
  needProof(files, since, SIGN_RUNS, 'signing', before);

  console.log(`Checking that the exe was built by this repo's Release workflow, from this tag and from commit ${commit} (attestation)…`);
  for (const { name, exe } of files) {
    // --source-digest and --signer-digest: the build and the workflow that made it both come from the commit this clone has for the tag
    const att = gh(['attestation', 'verify', exe, '--signer-workflow', `${REPO}/.github/workflows/release.yml`, '--source-ref', `refs/tags/${tag}`,
      '--source-digest', commit, '--signer-digest', commit], { quiet: true });
    if (att.status !== 0) fail(`the attestation of ${name} does not check out (or the exe wasn't built from ${commit}):\n` + (att.stderr || att.stdout));
  }
  console.log(`About to sign ${tag}: commit ${commit} (on ${branches}), SHA-256 ${files[0].actual}.`);

  const keyFile = path.resolve(opt('--key') ?? DEFAULT_KEY);
  if (!fs.existsSync(keyFile)) fail(`no key at ${keyFile} (use --key <file>)`);
  let key;
  try { key = crypto.createPrivateKey({ key: fs.readFileSync(keyFile), passphrase: await ask('Passphrase: ', true) }); }
  catch { fail('wrong passphrase or not a key file'); }
  const sigs = files.map(({ name, shaFile }) => {
    const msg = message(tag, shaFile);
    const sig = crypto.sign('sha256', msg, key).toString('base64');
    const ok = crypto.verify('sha256', msg, { key: Buffer.from(pub, 'base64'), format: 'der', type: 'spki' }, Buffer.from(sig, 'base64'));
    if (!ok) fail('this key is not the one whose public half is in src/Core/UpdateKey.cs');
    const sigPath = path.join(dir, `${name}.sha256.sig`);
    fs.writeFileSync(sigPath, sig + '\n');
    return sigPath;
  });
  if (gh(['release', 'upload', tag, ...sigs, '--clobber']).status !== 0) fail('upload failed');
  console.log(`Signed: ${sigs.map((f) => path.basename(f)).join(' and ')} uploaded to ${tag} (SHA-256 ${files[0].actual}).`);
  if (isDraft && !flag('--no-publish')) {
    // Published as a pre-release, the test channel (docs/RELEASING.md): only copies with Get test versions on see it. It becomes
    // stable (Latest) once the update from inside the app was tried on it, with node tools/release-key.mjs stable <tag>.
    if (gh(['release', 'edit', tag, '--draft=false', '--prerelease']).status !== 0) fail('the release is signed but still a draft; publish it on GitHub as a pre-release');
    console.log(`Published as a pre-release (test version). After fase5 on it: node tools/release-key.mjs stable ${tag}`);
    // A pre-release is never Latest: the stable version before it stays the one everyone gets
    if (before?.versao) checkLatest(`v${before.versao}`, `${tag} is published as a pre-release`);
  } else if (isDraft) console.log('Left as a draft (--no-publish).');
}

async function stable() {
  const tag = rest.find((a) => !a.startsWith('--'));
  if (!tag || !/^v\d+\.\d+\.\d+$/.test(tag)) fail('usage: node tools/release-key.mjs stable v1.2.3');
  if (knownBad(tag)) fail(knownBad(tag));
  const pub = publicKeyInRepo();
  if (!pub) fail('the repo has no public key yet');
  const sigName = `${EXES[0]}.sha256.sig`;
  const { isDraft, isPrerelease, dir, files, since } = downloadRelease(tag, [sigName]);
  if (isDraft) fail(`${tag} is still a draft: sign it first (node tools/release-key.mjs sign ${tag})`);
  // The .sig on it has to be the project's signature of this .sha256 for this version, as the app checks it
  for (const { name, shaFile } of files) {
    const sigFile = path.join(dir, `${name}.sha256.sig`);
    if (!fs.existsSync(sigFile)) fail(`${tag} has no ${name}.sha256.sig: sign it first`);
    let ok = false;
    try { ok = crypto.verify('sha256', message(tag, shaFile), { key: Buffer.from(pub, 'base64'), format: 'der', type: 'spki' }, Buffer.from(fs.readFileSync(sigFile, 'utf8').trim(), 'base64')); }
    catch { ok = false; }
    if (!ok) fail(`the ${name}.sha256.sig on ${tag} isn't the project's signature of its .sha256`);
  }
  needProof(files, since, STABLE_RUNS, 'making it stable', stableBefore(tag));
  if (!isPrerelease) console.log(`${tag} is already stable; marking it Latest.`);
  if (gh(['release', 'edit', tag, '--prerelease=false', '--latest']).status !== 0) fail('gh release edit failed: the release is as it was');
  checkLatest(tag, `${tag} is marked stable`);
  console.log(`${tag} is stable and Latest. Next: node tools/site-pages.mjs --release ${tag} --vt <flagged>/<engines>`);
}

// Only when run, not when a test imports proofProblems
if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  if (cmd === 'new') await newKey();
  else if (cmd === 'sign') await sign();
  else if (cmd === 'stable') await stable();
  else {
    console.log('node tools/release-key.mjs new [--out <file>]');
    console.log('node tools/release-key.mjs sign <tag> [--key <file>] [--no-publish]');
    console.log('node tools/release-key.mjs stable <tag>');
    process.exit(cmd ? 1 : 0);
  }
  rl?.close();
}
