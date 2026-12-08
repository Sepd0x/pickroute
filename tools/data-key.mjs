#!/usr/bin/env node
// Data updates (src/Core/DataUpdates.cs): the key that signs them and the tool that publishes a revision. Its own key: not the release
// key (UpdateKey.cs) nor the project config's (ConfigKey.cs). A revision is data the app already reads (parts turned off, numbers within
// their limits, entries added to lists): never software, scripts, links, commands, files or keys.
//
//   node tools/data-key.mjs new [--out <file>] [--add]   makes a key pair (asks for a passphrase): the private half, encrypted, goes
//                                                        to <file> (default: pickroute-data-key.pem in your home folder, never inside
//                                                        the repo); the public half goes to src/Core/DataKey.cs. --add keeps the key
//                                                        already there (two at most: the one in use and the next, to change keys over)
//   node tools/data-key.mjs check                        checks the files in data/ against the app's rules (no key needed)
//   node tools/data-key.mjs sign [--key <file>] [--days <n>] [--min <version>] [--max <version>] --note "<what changes>"
//                                                        signs the files in data/ as the next revision: writes site/data/v1/ (the
//                                                        files, manifest.json and manifest.sig) and adds a line to site/data/HISTORY.md
//   node tools/data-key.mjs show                         the revision in site/data/v1/, checked against the keys in DataKey.cs
//
// Then commit site/data/ and push it to main: GitHub Pages serves it at https://sepd0x.github.io/pickroute/data/v1/, and the copies
// read it once a day. The private key never goes in the repo, on GitHub or in Cloudflare (*.pem is in .gitignore, and the tool
// refuses a path inside the repo). Keep a copy offline. Losing it only means no new data until a release carries a new public key.

import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { SWITCHES } from './config-key.mjs';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const KEY_CS = path.join(ROOT, 'src', 'Core', 'DataKey.cs');
const CSPROJ = path.join(ROOT, 'src', 'ServerRouteTool.csproj');
const DEFAULT_KEY = path.join(os.homedir(), 'pickroute-data-key.pem');
export const SOURCE = path.join(ROOT, 'data');
export const OUT = path.join(ROOT, 'site', 'data', 'v1');
export const HISTORY = path.join(ROOT, 'site', 'data', 'HISTORY.md');

// The app's rules (DataUpdates.cs): keep the two the same (tools/data-key.test.mjs compares them)
export const DOMAIN = 'Pickroute data\n';
export const SCHEMA = 1;
export const MAX_MANIFEST = 16 * 1024, MAX_FILE = 64 * 1024, MAX_OFF = 16, MAX_LIST = 200, MAX_REASON = 200, MAX_LIFE_DAYS = 120, MAX_REVISION = 1_000_000;
export const FILES = ['flags.json', 'params.json', 'lists.json'];
export const CONTINENTS = ['Europe', 'North America', 'South America', 'Asia', 'Middle East', 'Africa', 'Oceania'];
export const PARAMS = {
  'flagged-player-ask-seconds': [3, 60], 'server-ask-seconds': [10, 300], 'cs2-max-ping-default': [25, 350], 'bad-loss-percent': [5, 60],
  'cs2-open-give-up-seconds': [60, 600], 'cs2-menu-wait-seconds': [30, 300], 'phone-stuck-seconds': [30, 600], 'ip-change-first-wait-seconds': [20, 180],
};
export const NEVER = ['protection', 'kill-switch', 'killswitch', 'firewall', 'routes', 'restore', 'remove', 'telemetry', 'usage-stats', 'stats', 'consent',
  'crash-upload', 'send-to', 'endpoint', 'url', 'urls', 'link', 'links', 'command', 'commands', 'script', 'scripts', 'file', 'files',
  'path', 'exe', 'dll', 'key', 'keys', 'public-key', 'updates', 'data-updates'];
const NAME = /^[\p{L}\p{N}][\p{L}\p{N} .,'()&-]{0,59}$/u;
const VID = /^[0-9A-F]{4}$/;
const LANG = /^[a-z]{2}(-[A-Z]{2})?$/;
const VERSION = /^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$/;

/** What the key signs: the domain line and the manifest's bytes. */
export const message = (bytes) => Buffer.concat([Buffer.from(DOMAIN, 'utf8'), Buffer.from(bytes)]);
export const sha256 = (bytes) => crypto.createHash('sha256').update(bytes).digest('hex');
/** The first 16 hex of the SHA-256 of a public key (base64 SubjectPublicKeyInfo): the key id in manifest.sig. */
export const keyId = (spkiB64) => sha256(Buffer.from(spkiB64, 'base64')).slice(0, 16);

/** The problems of one file under the app's rules. Empty: it is good. */
export function fileProblems(name, value) {
  const p = [];
  const field = (k) => (NEVER.includes(k.toLowerCase()) ? `${k} is never controlled from outside` : `unknown field ${k}`);
  if (!value || typeof value !== 'object' || Array.isArray(value)) return [`${name} is not a JSON object`];
  if (name === 'flags.json') {
    for (const k of Object.keys(value)) if (k !== 'off') p.push(`flags.json: ${field(k)}`);
    if (!Array.isArray(value.off)) return [...p, 'flags.json: off must be a list'];
    if (value.off.length > MAX_OFF) p.push(`flags.json: more than ${MAX_OFF}`);
    value.off.forEach((o, i) => {
      if (!o || typeof o !== 'object') return p.push(`flags.json: off[${i}] is not an object`);
      for (const k of Object.keys(o)) if (!['what', 'reason', 'from', 'to'].includes(k)) p.push(`flags.json: off[${i}]: ${field(k)}`);
      if (NEVER.includes(String(o.what).toLowerCase())) p.push(`flags.json: ${o.what} is never controlled from outside`);
      else if (!SWITCHES.includes(o.what)) p.push(`flags.json: off[${i}].what must be one of ${SWITCHES.join(', ')}`);
      const all = typeof o.reason === 'string' ? { en: o.reason } : o.reason;
      if (!all || typeof all !== 'object' || typeof all.en !== 'string' || !all.en.trim()) p.push(`flags.json: off[${i}].reason needs English ("en")`);
      else for (const [l, s] of Object.entries(all)) {
        if (!LANG.test(l)) p.push(`flags.json: off[${i}].reason: "${l}" is not a language code`);
        if (typeof s !== 'string' || s.length > MAX_REASON || /[\u0000-\u001f]/.test(s)) p.push(`flags.json: off[${i}].reason.${l} must be one line of up to ${MAX_REASON}`);
      }
      for (const k of ['from', 'to']) if (o[k] != null && (typeof o[k] !== 'string' || !VERSION.test(o[k]))) p.push(`flags.json: off[${i}].${k} is not a version`);
    });
  } else if (name === 'params.json') {
    for (const [k, v] of Object.entries(value)) {
      if (!PARAMS[k]) { p.push(`params.json: ${field(k)}`); continue; }
      const [min, max] = PARAMS[k];
      if (!Number.isInteger(v)) p.push(`params.json: ${k} isn't a whole number`);
      else if (v < min || v > max) p.push(`params.json: ${k} is ${v}, outside ${min} to ${max}`);
    }
  } else if (name === 'lists.json') {
    const maps = { continents: (v) => CONTINENTS.includes(v), countryNames: (v) => NAME.test(v), cityNames: (v) => NAME.test(v), phoneVendors: (v) => NAME.test(v) };
    for (const k of Object.keys(value)) if (!(k in maps) && k !== 'providers') p.push(`lists.json: ${field(k)}`);
    for (const [k, ok] of Object.entries(maps)) {
      if (value[k] == null) continue;
      if (typeof value[k] !== 'object' || Array.isArray(value[k])) { p.push(`lists.json: ${k} must be an object`); continue; }
      const entries = Object.entries(value[k]);
      if (entries.length > MAX_LIST) p.push(`lists.json: ${k} has more than ${MAX_LIST}`);
      for (const [key, v] of entries) {
        if (!(k === 'phoneVendors' ? VID.test(key) : NAME.test(key))) p.push(`lists.json: ${k} has a name it can't take (${key})`);
        if (typeof v !== 'string' || !ok(v)) p.push(`lists.json: ${k}.${key} isn't one it can take${k === 'continents' ? ` (one of ${CONTINENTS.join(', ')})` : ''}`);
      }
    }
    if (value.providers != null && (!Array.isArray(value.providers) || value.providers.length > MAX_LIST || value.providers.some((x) => typeof x !== 'string' || !NAME.test(x))))
      p.push(`lists.json: providers must be a list of plain names, up to ${MAX_LIST}`);
  } else p.push(`${name} isn't a file the app reads (${FILES.join(', ')})`);
  return p;
}

/** The manifest of a revision for these files ({name: bytes}), as the bytes that get signed. */
export function manifestBytes(files, { revision, min, max, publishedAt, expiresAt }) {
  const m = {
    schemaVersion: SCHEMA, revision, minAppVersion: min, maxAppVersion: max, publishedAt, expiresAt,
    files: Object.keys(files).sort().map((name) => ({ name, sha256: sha256(files[name]), size: files[name].length })),
  };
  return Buffer.from(JSON.stringify(m, null, 1) + '\n', 'utf8');
}

/** manifest.sig: the key id, a dot, base64 of the DER signature (what the app reads). */
export function sign(manifest, privateKey) {
  const spki = crypto.createPublicKey(privateKey).export({ type: 'spki', format: 'der' }).toString('base64');
  return keyId(spki) + '.' + crypto.sign('sha256', message(manifest), privateKey).toString('base64');
}

/** True when <sig> is a signature of <manifest> by one of <keys> (base64 SubjectPublicKeyInfo). */
export function verify(manifest, sig, keys) {
  const [id, b64, extra] = String(sig).trim().split('.');
  const key = keys.find((k) => keyId(k) === id);
  if (!key || extra !== undefined) return false;
  return crypto.verify('sha256', message(manifest), { key: Buffer.from(key, 'base64'), format: 'der', type: 'spki' }, Buffer.from(b64 ?? '', 'base64'));
}

// ------------------------------------------------------------------ The command line

const fail = (msg) => { console.error('ERROR: ' + msg); process.exit(1); };
const keysInRepo = () => [...fs.readFileSync(KEY_CS, 'utf8').match(/PublicKeys\s*=\s*\[([^\]]*)\]/)[1].matchAll(/"([^"]+)"/g)].map((m) => m[1]);
const appVersion = () => fs.readFileSync(CSPROJ, 'utf8').match(/<Version>([^<]+)<\/Version>/)[1];
const insideRepo = (p) => p.toLowerCase().startsWith(ROOT.toLowerCase() + path.sep);
const utc = (d) => d.toISOString().replace(/\.\d+Z$/, 'Z');

function readSource() {
  const files = {}, problems = [];
  for (const name of FILES) {
    const file = path.join(SOURCE, name);
    if (!fs.existsSync(file)) continue;
    const bytes = fs.readFileSync(file);
    if (bytes.length > MAX_FILE) problems.push(`${name} is more than ${MAX_FILE} bytes`);
    let value;
    try { value = JSON.parse(bytes.toString('utf8').replace(/^\uFEFF/, '')); } catch (e) { problems.push(`${name} is not JSON (${e.message})`); continue; }
    problems.push(...fileProblems(name, value));
    files[name] = Buffer.from(JSON.stringify(value, null, 1) + '\n', 'utf8');
  }
  for (const f of fs.existsSync(SOURCE) ? fs.readdirSync(SOURCE) : []) if (f.endsWith('.json') && !FILES.includes(f)) problems.push(`data/${f} isn't a file the app reads`);
  return { files, problems };
}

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

async function main(cmd, rest) {
  const opt = (name) => { const i = rest.indexOf(name); return i >= 0 ? rest[i + 1] : undefined; };
  if (cmd === 'new') {
    const out = path.resolve(opt('--out') ?? DEFAULT_KEY);
    if (insideRepo(out)) fail('the key would be inside the repo; pick a folder outside it');
    if (fs.existsSync(out)) fail(`${out} already exists`);
    const keys = keysInRepo();
    if (keys.length && !rest.includes('--add')) fail('the repo already has a data key. --add keeps it as well (to change keys over); the copies out there only know the keys of their release');
    if (keys.length >= 2) fail('DataKey.cs already has two keys: take the old one out first');
    const pass = await ask('Passphrase for the key (12+ characters): ', true);
    if (pass.length < 12) fail('passphrase too short');
    if (await ask('Again: ', true) !== pass) fail('the two passphrases are different');
    const { privateKey, publicKey } = crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' });
    fs.writeFileSync(out, privateKey.export({ type: 'pkcs8', format: 'pem', cipher: 'aes-256-cbc', passphrase: pass }), { flag: 'wx', mode: 0o600 });
    const spki = publicKey.export({ type: 'spki', format: 'der' }).toString('base64');
    const all = [...keys, spki].map((k) => `"${k}"`).join(', ');
    fs.writeFileSync(KEY_CS, fs.readFileSync(KEY_CS, 'utf8').replace(/PublicKeys\s*=\s*\[[^\]]*\]/, `PublicKeys = [${all}]`));
    console.log(`Private key: ${out} (encrypted with your passphrase). Keep a copy offline, never in the repo.`);
    console.log(`Public key (id ${keyId(spki)}) written to ${path.relative(ROOT, KEY_CS)}: commit it; the copies take data updates from the release that carries it.`);
  } else if (cmd === 'check') {
    const { files, problems } = readSource();
    if (problems.length) fail('data/ is not right:\n  ' + problems.join('\n  '));
    console.log(`Good: ${Object.keys(files).join(', ') || 'no files (the built-in data)'} pass the app's rules.`);
  } else if (cmd === 'sign') {
    const keys = keysInRepo();
    if (!keys.length) fail('the repo has no data key yet: run "node tools/data-key.mjs new" first');
    const note = opt('--note');
    if (!note || /[\r\n|]/.test(note)) fail('--note "<what changes, one line>" is needed: it goes in site/data/HISTORY.md');
    const { files, problems } = readSource();
    if (problems.length) fail('data/ is not right:\n  ' + problems.join('\n  '));
    const days = Number(opt('--days') ?? 90);
    if (!(days >= 1 && days <= MAX_LIFE_DAYS)) fail(`--days must be from 1 to ${MAX_LIFE_DAYS}`);
    const v = appVersion().replace(/-.*$/, '');
    const min = opt('--min') ?? v;
    const max = opt('--max') ?? v.replace(/\.\d+$/, '.99');
    if (!VERSION.test(min) || !VERSION.test(max)) fail('--min and --max must be versions like 1.2.0');
    const old = signedOld(keys);
    const revision = (old?.revision ?? 0) + 1; if (!Number.isSafeInteger(revision) || revision > MAX_REVISION) fail(`revision ${revision} is past ${MAX_REVISION}: the app refuses it`);
    const now = new Date();
    const manifest = manifestBytes(files, { revision, min, max, publishedAt: utc(now), expiresAt: utc(new Date(now.getTime() + days * 864e5)) });
    if (manifest.length > MAX_MANIFEST) fail('the manifest is too big');
    const keyFile = path.resolve(opt('--key') ?? DEFAULT_KEY);
    if (!fs.existsSync(keyFile)) fail(`no key at ${keyFile} (use --key <file>)`);
    let key;
    try { key = crypto.createPrivateKey({ key: fs.readFileSync(keyFile), passphrase: await ask('Passphrase: ', true) }); }
    catch { fail('wrong passphrase or not a key file'); }
    const sig = sign(manifest, key);
    if (!verify(manifest, sig, keys)) fail('this key is not one whose public half is in src/Core/DataKey.cs');
    fs.mkdirSync(OUT, { recursive: true });
    for (const [name, bytes] of Object.entries(files)) fs.writeFileSync(path.join(OUT, name), bytes);
    fs.writeFileSync(path.join(OUT, 'manifest.json'), manifest);
    fs.writeFileSync(path.join(OUT, 'manifest.sig'), sig + '\n');
    fs.appendFileSync(HISTORY, `| ${revision} | ${utc(now).slice(0, 10)} | ${min} to ${max} | ${utc(new Date(now.getTime() + days * 864e5)).slice(0, 10)} | ${note} | \`${sha256(manifest).slice(0, 16)}\` |\n`);
    console.log(`Signed data revision ${revision} for ${min} to ${max}, valid for ${days} days: site/data/v1/ and a line in site/data/HISTORY.md.`);
    console.log('Commit site/data/ and push it to main: GitHub Pages serves it and the copies read it within a day.');
  } else if (cmd === 'show') {
    const manifest = fs.readFileSync(path.join(OUT, 'manifest.json'));
    const ok = verify(manifest, fs.readFileSync(path.join(OUT, 'manifest.sig'), 'utf8'), keysInRepo());
    const m = JSON.parse(manifest.toString('utf8'));
    console.log(JSON.stringify(m, null, 2));
    const bad = m.files.filter((f) => { const b = fs.readFileSync(path.join(OUT, f.name)); return b.length !== f.size || sha256(b) !== f.sha256; });
    console.log(ok && !bad.length ? `Good: signed with a key in DataKey.cs, every file matches. Expires ${m.expiresAt}.` : `NOT GOOD: ${ok ? '' : 'the signature is not one of DataKey.cs; '}${bad.map((f) => f.name).join(', ')}`);
  } else {
    console.log('node tools/data-key.mjs new [--out <file>] [--add]');
    console.log('node tools/data-key.mjs check');
    console.log('node tools/data-key.mjs sign --note "<what changes>" [--key <file>] [--days <n>] [--min <version>] [--max <version>]');
    console.log('node tools/data-key.mjs show');
    process.exitCode = cmd ? 1 : 0;
  }
  rl?.close();
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) await main(process.argv[2], process.argv.slice(3));

/**
 * The revision now on the site as it was signed: null when there is none yet. A manifest.json whose signature doesn't check out
 * (edited by hand, or by someone else) throws: its number would decide the next one, and a huge one would lock every copy out.
 */
export function signedOld(keys, dir = OUT) {
  const m = path.join(dir, 'manifest.json'), s = path.join(dir, 'manifest.sig');
  if (!fs.existsSync(m)) return null;
  const bytes = fs.readFileSync(m);
  if (!fs.existsSync(s) || !verify(bytes, fs.readFileSync(s, 'utf8'), keys))
    throw new Error('site/data/v1/manifest.json is not signed by a key in src/Core/DataKey.cs: put back the signed one (git) before signing');
  const old = JSON.parse(bytes.toString('utf8'));
  if (!Number.isSafeInteger(old.revision) || old.revision < 1 || old.revision > MAX_REVISION) throw new Error(`the revision on the site (${old.revision}) is not a number from 1 to ${MAX_REVISION}`);
  return old;
}
