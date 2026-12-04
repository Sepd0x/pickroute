#!/usr/bin/env node
// The key that signs releases. The app only installs an update whose .sha256 (with the version) is signed with it.
//
//   node tools/release-key.mjs new [--out <file>]     once: makes the key (asks for a passphrase), writes its public half to src/Core/UpdateKey.cs
//   node tools/release-key.mjs sign <tag> [--key <file>] [--no-publish]
//                                                      per release, after the workflow made the draft: checks Pickroute.exe against
//                                                      its .sha256 and its build attestation (built from the commit the tag
//                                                      has in this clone, on main or a release/ branch), signs the .sha256, uploads
//                                                      Pickroute.exe.sha256.sig, publishes it as a pre-release (the test channel)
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

const REPO = 'Sepd0x/pickroute';
// From 1.1.0 a release carries only Pickroute.exe, with its .sha256 and .sig (.github/workflows/release.yml; the owner, 28 Nov.: the
// old name confused people downloading). 1.0.0 and newer update from it (Updater.ReleaseExe); 1.0.1 was the last with CS2IPChanger.exe
// too, and the betas up to beta.14 open the release page to download it by hand.
const EXES = ['Pickroute.exe'];
const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const KEY_CS = path.join(ROOT, 'src', 'Core', 'UpdateKey.cs');
const DEFAULT_KEY = path.join(os.homedir(), 'cs2ipchanger-release-key.pem');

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
// scrollback (audit 26 nov., S3), so there it stops before asking.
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

async function sign() {
  const tag = rest.find((a) => !a.startsWith('--') && a !== opt('--key'));
  if (!tag || !/^v\d+\.\d+\.\d+/.test(tag)) fail('usage: node tools/release-key.mjs sign v1.2.3 [--key <file>] [--no-publish]');
  const pub = publicKeyInRepo();
  if (!pub) fail('the repo has no public key yet: run "node tools/release-key.mjs new" first');
  const { commit, branches } = localCommit(tag);

  const view = gh(['release', 'view', tag, '--json', 'isDraft,tagName']);
  if (view.status !== 0) fail(`no release ${tag} on GitHub yet (did the Release workflow finish?)`);
  const { isDraft } = JSON.parse(view.stdout);

  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'cs2ipc-sign-'));
  console.log(`Downloading ${EXES.join(' and ')} and their .sha256 from ${tag}…`);
  if (gh(['release', 'download', tag, ...EXES.flatMap((e) => ['-p', e, '-p', `${e}.sha256`]), '-D', dir], { quiet: true }).status !== 0) fail('download failed');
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
    // stable (Latest) after the test rounds, with gh release edit <tag> --prerelease=false --latest.
    if (gh(['release', 'edit', tag, '--draft=false', '--prerelease']).status !== 0) fail('the release is signed but still a draft; publish it on GitHub as a pre-release');
    console.log('Published as a pre-release (test version). After the test rounds: gh release edit ' + tag + ' --prerelease=false --latest');
  } else if (isDraft) console.log('Left as a draft (--no-publish).');
}

if (cmd === 'new') await newKey();
else if (cmd === 'sign') await sign();
else {
  console.log('node tools/release-key.mjs new [--out <file>]');
  console.log('node tools/release-key.mjs sign <tag> [--key <file>] [--no-publish]');
  process.exit(cmd ? 1 : 0);
}
rl?.close();
