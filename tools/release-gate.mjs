// What a release has to be before the site, README, llms.txt, winget or Scoop send people to it: published (not a draft),
// stable (not a pre-release), signed (Pickroute.exe.sha256.sig is the project's signature of its .sha256 for that version, checked
// with the key in src/Core/UpdateKey.cs as the app checks it), with GitHub's own SHA-256 digest of Pickroute.exe, and not a
// version in tools/known-bad.json. tools/site-pages.mjs --release and tools/winget/make.mjs and tools/scoop/make.mjs check it
// before they write anything; the Pages workflow runs this file before it publishes the site.
//   node tools/release-gate.mjs [--root <folder>]   checks the release in <folder>/site/release.json (the repo's by default)
// It reads GitHub's public API, with $GITHUB_TOKEN when there is one (the Pages workflow gives it, for the rate limit).
import { verify } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const EXE = 'Pickroute.exe';
const API = 'https://api.github.com/repos/Sepd0x/pickroute/releases/tags/';
const DOWNLOAD = 'https://github.com/Sepd0x/pickroute/releases/download/';

// The public half of the release key, as the app has it (src/Core/UpdateKey.cs). The tests that run this file alone sign with a key
// of their own and leave its public half in globalThis[Symbol.for('release-gate.test-key')] before it loads
let key = null;
const repoKey = () => globalThis[Symbol.for('release-gate.test-key')] ?? (key ??= /PublicKey\s*=\s*"([^"]+)"/.exec(readFileSync(new URL('../src/Core/UpdateKey.cs', import.meta.url), 'utf8'))?.[1] ?? '');

/**
 * Why a release's .sha256 and .sig (their bytes) aren't the project's signed hash of GitHub's digest for this tag, or null. The
 * .sha256 is exactly "<digest>  Pickroute.exe" on one line, and the .sig verifies over "CS2IPChanger <version>\n" and it, as
 * Updater.SignedMessage in the app.
 */
export function signatureProblem(tag, shaFile, sig, digest, pub = repoKey()) {
  const sha = Buffer.from(shaFile);
  if (sha.toString('utf8') !== `${digest}  ${EXE}\n`) return `${EXE}.sha256 is not exactly "${digest}  ${EXE}" (GitHub's digest) on one line`;
  let ok = false;
  try {
    const msg = Buffer.concat([Buffer.from(`CS2IPChanger ${String(tag).replace(/^v/i, '')}\n`, 'utf8'), sha]);
    ok = !!pub && verify('sha256', msg, { key: Buffer.from(pub, 'base64'), format: 'der', type: 'spki' }, Buffer.from(String(sig).trim(), 'base64'));
  } catch { ok = false; }
  return ok ? null : `${EXE}.sha256.sig is not the project's signature of its .sha256 for ${tag} (src/Core/UpdateKey.cs): no copy of the app would install it`;
}

/** The versions in tools/known-bad.json: version -> why. */
export const knownBadList = () => JSON.parse(readFileSync(new URL('./known-bad.json', import.meta.url), 'utf8')).versions ?? {};

/** Why a version (or tag) must never be pointed to again, or null when it isn't in tools/known-bad.json. */
export function knownBad(version, list = knownBadList()) {
  const v = String(version ?? '').trim().replace(/^v/i, '');
  return Object.hasOwn(list, v) ? `${v} is in tools/known-bad.json: ${list[v]}` : null;
}

/**
 * What keeps a release (GitHub's API object for it) off the site and the package managers: [] when nothing does.
 * expect: { tag, sha256, size } the release.json that will point to it, when there is one (its hash and size must be GitHub's).
 */
export function releaseProblems(r, expect = {}, list = knownBadList()) {
  if (!r || typeof r !== 'object') return ['no release'];
  const out = [];
  if (expect.tag && r.tag_name !== expect.tag) out.push(`the release is ${r.tag_name}, not ${expect.tag}`);
  if (r.draft !== false) out.push('it is a draft: no channel and no Download link sees a draft');
  if (r.prerelease !== false) out.push('it is a pre-release (the test channel): make it stable first (docs/RELEASING.md)');
  const bad = knownBad(r.tag_name, list);
  if (bad) out.push(bad);
  const assets = Array.isArray(r.assets) ? r.assets : [];
  const has = (name) => assets.some((a) => a?.name === name);
  const exe = assets.find((a) => a?.name === EXE);
  if (!exe) out.push(`no ${EXE} on it`);
  else {
    const d = /^sha256:([0-9a-f]{64})$/.exec(exe.digest ?? '');
    if (!d) out.push(`GitHub gives no SHA-256 digest of ${EXE}`);
    else if (expect.sha256 && d[1] !== expect.sha256) out.push(`GitHub's digest of ${EXE} is ${d[1]}, release.json says ${expect.sha256}`);
    if (expect.size != null && exe.size !== expect.size) out.push(`${EXE} is ${exe.size} bytes on GitHub, release.json says ${expect.size}`);
  }
  if (!has(`${EXE}.sha256`)) out.push(`no ${EXE}.sha256`);
  if (!has(`${EXE}.sha256.sig`)) out.push(`no ${EXE}.sha256.sig: it was never signed (node tools/release-key.mjs sign)`);
  return out;
}

/** The release of a tag from GitHub's public API (a draft isn't there), checked: throws with every problem, gives it back if none. */
export async function checkRelease(tag, expect = {}, opts = {}) {
  const get = opts.fetch ?? globalThis.fetch;
  const bearer = 'token' in opts ? opts.token : process.env.GITHUB_TOKEN;
  const headers = { accept: 'application/vnd.github+json', ...(bearer ? { authorization: `Bearer ${bearer}` } : {}) };
  const res = await get(API + encodeURIComponent(tag), { headers });
  const r = res.ok ? await res.json() : null;
  const problems = r ? releaseProblems(r, { tag, ...expect }) : [res.status === 404
    ? 'GitHub has no published release with that tag (a draft isn\'t public)' : `GitHub answered ${res.status}`];
  if (!problems.length) {
    // the .sha256 and .sig on the release, checked as the app checks them before it installs an update
    const file = async (name) => {
      const f = await get(DOWNLOAD + encodeURIComponent(tag) + '/' + name);
      if (!f.ok) throw new Error(`${tag} can't go on the site or a package manager:\n - couldn't download ${name} (${f.status})`);
      return Buffer.from(await f.arrayBuffer());
    };
    const digest = r.assets.find((a) => a?.name === EXE).digest.slice('sha256:'.length);
    const bad = signatureProblem(tag, await file(`${EXE}.sha256`), (await file(`${EXE}.sha256.sig`)).toString('utf8'), digest, opts.publicKey ?? repoKey());
    if (bad) problems.push(bad);
  }
  if (problems.length) throw new Error(`${tag} can't go on the site or a package manager:\n - ${problems.join('\n - ')}`);
  return r;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const i = process.argv.indexOf('--root');
  const root = i > 0 ? resolve(process.argv[i + 1]) : join(dirname(fileURLToPath(import.meta.url)), '..');
  const rel = JSON.parse(readFileSync(join(root, 'site', 'release.json'), 'utf8'));
  try {
    await checkRelease(rel.tag, { sha256: rel.sha256, size: rel.size });
    console.log(`release-gate: ${rel.tag} is published, stable, signed, with GitHub's digest ${rel.sha256.slice(0, 12)}… and ${rel.size} bytes`);
  } catch (e) {
    console.error('release-gate: site/release.json points to ' + e.message);
    process.exitCode = 1;
  }
}
