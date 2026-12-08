#!/usr/bin/env node
// The key that signs the project config (src/Core/RemoteConfig.cs). Its own key, not the release key: the config can only turn off
// parts of a closed list and show notices, and the app takes only a block signed with this key and with a higher number than the last.
//
//   node tools/config-key.mjs new [--out <file>] [--replace]   once: makes the key (asks for a passphrase), writes its public half to src/Core/ConfigKey.cs
//   node tools/config-key.mjs sign <config.json> [--key <file>] [--days <n>] [--out <file>]
//                                                              checks the config with the app's rules, fills in issued and expires
//                                                              (now and now + 30 days, or --days), signs it and writes the block
//   node tools/config-key.mjs show <block file>                 the JSON of a block, checked against the key in ConfigKey.cs
//   node tools/config-key.mjs example                           a config to start from
//
// Then the Worker hands the block over (it never signs and holds no key), from the folder worker/stats:
//   Get-Content <block file> | npx wrangler@4.101.0 secret put PROJECT_CONFIG
// An empty value takes it away; a block also stops counting by itself when it expires.
// sign also writes the same block to config/pickroute-config.sig: committed and pushed to main, it reaches the copies whose
// update check doesn't ask our server (Count my daily update check off), which read it from GitHub once a day.
//
// The private key never goes in the repo, on GitHub or in Cloudflare (the tool refuses a path inside the repo, and *.pem is in
// .gitignore). Keep a copy offline. Losing it only means no new config until a release carries a new public key.

import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const KEY_CS = path.join(ROOT, 'src', 'Core', 'ConfigKey.cs');
const DEFAULT_KEY = path.join(os.homedir(), 'pickroute-config-key.pem');
// The block in the repo (RemoteConfig.RepoFile), read from GitHub by the copies whose update check doesn't ask our server
export const REPO_FILE = path.join(ROOT, 'config', 'pickroute-config.sig');

// The app's limits (RemoteConfig.cs): keep the two the same
export const DOMAIN = 'Pickroute config\n';
export const MAX_BYTES = 8192, MAX_HEADER = 12 * 1024, MAX_OFF = 16, MAX_NOTICES = 8, MAX_REASON = 200, MAX_TEXT = 400;
export const MAX_LIFE_DAYS = 60;
export const SWITCHES = ['idle', 'achievements', 'discord', 'ideas', 'crash-reports', 'crosshairs', 'game-state', 'automations', 'server-automations', 'steam-cleanup'];
export const KINDS = ['security', 'news'];
const ID = /^[a-z0-9][a-z0-9-]{0,39}$/;
const LANG = /^[a-z]{2}(-[A-Z]{2})?$/;
const VERSION = /^v?\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$/;
const UTC = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?Z$/;

/** What the key signs: the domain line and the JSON as it is (RemoteConfig.SignedMessage). */
export const message = (json) => Buffer.concat([Buffer.from(DOMAIN, 'utf8'), Buffer.from(json, 'utf8')]);

/**
 * The problems of a config under the app's rules, stricter where a mistake would go unseen: a part or a kind the app doesn't know
 * is refused here (the app would leave it alone, so a typo would turn nothing off). Empty: it is good.
 */
export function problems(cfg, now = new Date()) {
  const p = [];
  if (!cfg || typeof cfg !== 'object' || Array.isArray(cfg)) return ['not a JSON object'];
  if (!Number.isSafeInteger(cfg.serial) || cfg.serial < 1) p.push('serial must be a whole number from 1, higher than the last block signed');
  for (const k of ['issued', 'expires']) if (typeof cfg[k] !== 'string' || !UTC.test(cfg[k])) p.push(`${k} must be a UTC date like 2026-12-04T12:00:00Z`);
  if (!p.length) {
    const issued = Date.parse(cfg.issued), expires = Date.parse(cfg.expires);
    if (expires <= issued) p.push('expires is not after issued');
    if (expires - issued > MAX_LIFE_DAYS * 864e5) p.push(`it lasts more than ${MAX_LIFE_DAYS} days`);
    if (expires <= now.getTime()) p.push('it has already expired');
    if (issued > now.getTime() + 2 * 864e5) p.push('issued is in the future');
  }
  const text = (t, max, where) => {
    const all = typeof t === 'string' ? { en: t } : t;
    if (!all || typeof all !== 'object' || Array.isArray(all)) return p.push(`${where} must be text or {"en": "...", "pt-BR": "..."}`);
    if (typeof all.en !== 'string' || !all.en.trim()) p.push(`${where} needs English ("en")`);
    for (const [l, s] of Object.entries(all)) {
      if (!LANG.test(l)) p.push(`${where}: "${l}" is not a language code like en or pt-BR`);
      if (typeof s !== 'string') p.push(`${where}.${l} is not text`);
      else if (s.length > max) p.push(`${where}.${l} is longer than ${max}`);
      else if (/[\u0000-\u001f]/.test(s)) p.push(`${where}.${l} has a line break or a control character (one line only)`);
    }
  };
  const range = (o, where) => { for (const k of ['from', 'to']) if (o[k] != null && (typeof o[k] !== 'string' || !VERSION.test(o[k]))) p.push(`${where}.${k} is not a version`); };
  const off = cfg.off ?? [];
  if (!Array.isArray(off)) p.push('off must be a list');
  else {
    if (off.length > MAX_OFF) p.push(`off has more than ${MAX_OFF}`);
    off.forEach((o, i) => {
      if (!o || typeof o !== 'object') return p.push(`off[${i}] is not an object`);
      if (!SWITCHES.includes(o.what)) p.push(`off[${i}].what must be one of ${SWITCHES.join(', ')}`);
      text(o.reason, MAX_REASON, `off[${i}].reason`);
      range(o, `off[${i}]`);
    });
  }
  const notices = cfg.notices ?? [];
  if (!Array.isArray(notices)) p.push('notices must be a list');
  else {
    if (notices.length > MAX_NOTICES) p.push(`notices has more than ${MAX_NOTICES}`);
    const ids = new Set();
    notices.forEach((n, i) => {
      if (!n || typeof n !== 'object') return p.push(`notices[${i}] is not an object`);
      if (typeof n.id !== 'string' || !ID.test(n.id)) p.push(`notices[${i}].id must be lowercase letters, digits and -, up to 40`);
      else if (ids.has(n.id)) p.push(`notices[${i}].id ${n.id} is used twice`);
      else ids.add(n.id);
      if (!KINDS.includes(n.kind)) p.push(`notices[${i}].kind must be security or news`);
      text(n.text, MAX_TEXT, `notices[${i}].text`);
      range(n, `notices[${i}]`);
      if (n.until != null && (typeof n.until !== 'string' || !UTC.test(n.until))) p.push(`notices[${i}].until must be a UTC date`);
      if (n.update != null && typeof n.update !== 'boolean') p.push(`notices[${i}].update must be true or false`);
      if (Object.keys(n).some((k) => /link|url|href/i.test(k))) p.push(`notices[${i}] has a link: notices carry text only`);
    });
  }
  return p;
}

/** The block: base64 of the JSON, a dot, base64 of the signature (DER, what the app reads). */
export function signBlock(json, privateKey) {
  if (Buffer.byteLength(json, 'utf8') > MAX_BYTES) throw new Error(`the config is more than ${MAX_BYTES} bytes`);
  const sig = crypto.sign('sha256', message(json), privateKey);
  const block = Buffer.from(json, 'utf8').toString('base64') + '.' + sig.toString('base64');
  if (block.length > MAX_HEADER) throw new Error('the block is too big');
  return block;
}

/** The JSON of a block when it is signed with the key whose public half is <publicKeyB64> (SubjectPublicKeyInfo); null otherwise. */
export function readBlock(block, publicKeyB64) {
  const parts = String(block).trim().split('.');
  if (parts.length !== 2 || !publicKeyB64) return null;
  const json = Buffer.from(parts[0], 'base64').toString('utf8');
  const ok = crypto.verify('sha256', message(json), { key: Buffer.from(publicKeyB64, 'base64'), format: 'der', type: 'spki' }, Buffer.from(parts[1], 'base64'));
  return ok ? json : null;
}

export const example = (serial = 1) => ({
  serial,
  off: [{ what: 'idle', reason: { en: 'Steam changed how it signs in, and Idle could get accounts signed out', 'pt-BR': 'O Steam mudou o início de sessão e o Idle podia terminar sessões' }, to: '1.2.0' }],
  notices: [{ id: 'bug-1-2-0', kind: 'security', text: { en: 'This version has a serious bug: update to 1.2.1.' }, to: '1.2.0', update: true }],
});

// ------------------------------------------------------------------ The command line

const fail = (msg) => { console.error('ERROR: ' + msg); process.exit(1); };

function publicKeyInRepo() {
  const m = fs.readFileSync(KEY_CS, 'utf8').match(/PublicKey\s*=\s*"([^"]*)"/);
  if (!m) fail(`no PublicKey in ${KEY_CS}`);
  return m[1];
}

// One reader for the whole run; what you type for a passphrase isn't shown. Needs a real console (not Git Bash's mintty).
let rl, muted = false;
const lines = [], waiting = [];
function ask(question, hidden) {
  if (hidden && !process.stdin.isTTY) fail('this window would show the passphrase as you type it (Git Bash). Run the same command in PowerShell or cmd.');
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

const insideRepo = (p) => p.toLowerCase().startsWith(ROOT.toLowerCase() + path.sep);

async function main(cmd, rest) {
  const opt = (name) => { const i = rest.indexOf(name); return i >= 0 ? rest[i + 1] : undefined; };
  const flag = (name) => rest.includes(name);
  // the first word that isn't an option or an option's value
  const arg = () => rest.find((a, i) => !a.startsWith('--') && !['--key', '--days', '--out'].includes(rest[i - 1]));

  if (cmd === 'new') {
    const out = path.resolve(opt('--out') ?? DEFAULT_KEY);
    if (insideRepo(out)) fail('the key would be inside the repo; pick a folder outside it');
    if (fs.existsSync(out)) fail(`${out} already exists`);
    if (publicKeyInRepo() && !flag('--replace')) fail('the repo already has a config key. A new one means the copies out there take no config until they update; add --replace if that is really what you want');
    const pass = await ask('Passphrase for the key (12+ characters): ', true);
    if (pass.length < 12) fail('passphrase too short');
    if (await ask('Again: ', true) !== pass) fail('the two passphrases are different');
    const { privateKey, publicKey } = crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' });
    fs.writeFileSync(out, privateKey.export({ type: 'pkcs8', format: 'pem', cipher: 'aes-256-cbc', passphrase: pass }), { flag: 'wx', mode: 0o600 });
    const spki = publicKey.export({ type: 'spki', format: 'der' }).toString('base64');
    fs.writeFileSync(KEY_CS, fs.readFileSync(KEY_CS, 'utf8').replace(/PublicKey\s*=\s*"[^"]*"/, `PublicKey = "${spki}"`));
    console.log(`Private key: ${out} (encrypted with your passphrase). Keep a copy offline.`);
    console.log(`Public key written to ${path.relative(ROOT, KEY_CS)}: commit it; the copies take config from the release that carries it.`);
  } else if (cmd === 'sign') {
    const file = arg();
    if (!file) fail('usage: node tools/config-key.mjs sign <config.json> [--key <file>] [--days <n>] [--out <file>]');
    const pub = publicKeyInRepo();
    if (!pub) fail('the repo has no config key yet: run "node tools/config-key.mjs new" first');
    let cfg;
    // PowerShell's "> file" writes UTF-16: read that too
    const raw = fs.readFileSync(file);
    const txt = raw[0] === 0xff && raw[1] === 0xfe ? raw.toString('utf16le') : raw.toString('utf8');
    try { cfg = JSON.parse(txt.replace(/^\uFEFF/, '')); } catch (e) { fail(`${file} is not JSON (${e.message})`); }
    const days = Number(opt('--days') ?? 30);
    if (!(days > 0 && days <= MAX_LIFE_DAYS)) fail(`--days must be from 1 to ${MAX_LIFE_DAYS}`);
    const now = new Date();
    cfg.issued ??= now.toISOString().replace(/\.\d+Z$/, 'Z');
    cfg.expires ??= new Date(now.getTime() + days * 864e5).toISOString().replace(/\.\d+Z$/, 'Z');
    const bad = problems(cfg, now);
    if (bad.length) fail('the config is not right:\n  ' + bad.join('\n  '));
    const json = JSON.stringify(cfg);
    const keyFile = path.resolve(opt('--key') ?? DEFAULT_KEY);
    if (!fs.existsSync(keyFile)) fail(`no key at ${keyFile} (use --key <file>)`);
    let key;
    try { key = crypto.createPrivateKey({ key: fs.readFileSync(keyFile), passphrase: await ask('Passphrase: ', true) }); }
    catch { fail('wrong passphrase or not a key file'); }
    const block = signBlock(json, key);
    if (readBlock(block, pub) !== json) fail('this key is not the one whose public half is in src/Core/ConfigKey.cs');
    const out = path.resolve(opt('--out') ?? file.replace(/\.json$/i, '') + '.block.txt');
    if (insideRepo(out) && !out.toLowerCase().includes(`${path.sep}publish${path.sep}`)) fail('write the block outside the repo (or under publish/, which git leaves out)');
    fs.writeFileSync(out, block + '\n');
    // The same block in the repo, for the copies whose update check doesn't ask our server (RemoteConfig.RepoFile): read from GitHub
    fs.mkdirSync(path.dirname(REPO_FILE), { recursive: true });
    fs.writeFileSync(REPO_FILE, block + '\n');
    console.log(`Signed config ${cfg.serial}, valid until ${cfg.expires}: ${out} (${block.length} characters), and ${path.relative(ROOT, REPO_FILE)}.`);
    console.log('1. Put it on the Worker, from the folder worker/stats:');
    console.log(`  Get-Content "${out}" | npx wrangler@4.101.0 secret put PROJECT_CONFIG`);
    console.log(`2. Commit ${path.relative(ROOT, REPO_FILE).replace(/\\/g, '/')} and push it to main: the copies with the count off read it from GitHub.`);
  } else if (cmd === 'show') {
    const file = arg();
    if (!file) fail('usage: node tools/config-key.mjs show <block file>');
    const json = readBlock(fs.readFileSync(file, 'utf8'), publicKeyInRepo());
    if (json == null) fail('not signed with the key in src/Core/ConfigKey.cs');
    console.log(JSON.stringify(JSON.parse(json), null, 2));
    const bad = problems(JSON.parse(json));
    console.log(bad.length ? 'Not taken by the app now: ' + bad.join('; ') : 'Good: the app takes it (with a number higher than the last it saw).');
  } else if (cmd === 'example') {
    console.log(JSON.stringify(example(Number(rest[0]) || 1), null, 2));
  } else {
    console.log('node tools/config-key.mjs new [--out <file>] [--replace]');
    console.log('node tools/config-key.mjs sign <config.json> [--key <file>] [--days <n>] [--out <file>]');
    console.log('node tools/config-key.mjs show <block file>');
    console.log('node tools/config-key.mjs example [serial]');
    process.exitCode = cmd ? 1 : 0;
  }
  rl?.close();
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) await main(process.argv[2], process.argv.slice(3));
