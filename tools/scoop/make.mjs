// The Scoop manifest for a release: one file, pickroute.json, for a Scoop bucket. The version, the exe's address and its SHA-256
// come from site/release.json, the same release the website's Download buttons give, so nothing is typed by hand.
//   node tools/scoop/make.mjs            writes publish/scoop/pickroute.json (publish/ isn't in git)
//   node tools/scoop/make.mjs --out <d>  writes <d>/pickroute.json instead
// Scoop downloads Pickroute.exe, checks its SHA-256 and keeps it in the user's own folder (no admin to install). The app asks for
// admin when it runs and updates itself, so the manifest has no autoupdate: a new manifest comes from this file at each release,
// never from the .sha256 next to the exe (whoever makes a fake exe makes its .sha256 too).
// Only for a release that is published, stable, signed, with GitHub's own digest equal to release.json's SHA-256 and size, and
// not in tools/known-bad.json (tools/release-gate.mjs asks GitHub before anything is written).
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { checkRelease, knownBad } from '../release-gate.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
export const FILE = 'pickroute.json';
const REPO = 'https://github.com/Sepd0x/pickroute', SITE = 'https://sepd0x.github.io/pickroute/';

/** The manifest of a release ({ tag, version, asset, sha256 } as site/release.json has it), as the text of pickroute.json. */
export function manifest(rel) {
  if (!/^\d+\.\d+\.\d+$/.test(rel.version)) throw new Error(`scoop: ${rel.version} is not a stable version (no test builds on Scoop)`);
  if (rel.tag !== `v${rel.version}`) throw new Error(`scoop: the tag ${rel.tag} isn't v${rel.version}`);
  if (!/^[0-9a-f]{64}$/.test(rel.sha256)) throw new Error('scoop: no SHA-256 in release.json');
  if (rel.asset !== 'Pickroute.exe') throw new Error(`scoop: the release's exe is ${rel.asset}, not Pickroute.exe`);
  if (knownBad(rel.version)) throw new Error(`scoop: ${knownBad(rel.version)}`);
  const m = {
    version: rel.version,
    description: 'Free CS2 server picker and mobile data router for Windows.',
    homepage: SITE,
    license: { identifier: 'Freeware', url: `${REPO}/blob/${rel.tag}/LICENSE` },
    notes: [
      'Pickroute asks for admin rights when it starts: routes and firewall rules are system settings.',
      'It updates itself, with a signature check. Started from the Scoop folder it offers to install itself in C:\\Program Files\\Pickroute, as it does from Downloads.',
      `Check the download against the SHA-256 on ${SITE}is-it-safe/`,
    ],
    architecture: { '64bit': { url: `${REPO}/releases/download/${rel.tag}/${rel.asset}`, hash: rel.sha256 } },
    bin: rel.asset,
    shortcuts: [[rel.asset, 'Pickroute']],
    checkver: { github: REPO },
  };
  return JSON.stringify(m, null, 4) + '\n';
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const rel = JSON.parse(readFileSync(join(ROOT, 'site', 'release.json'), 'utf8'));
  const i = process.argv.indexOf('--out');
  const dir = i > 0 ? resolve(process.argv[i + 1]) : join(ROOT, 'publish', 'scoop');
  const text = manifest(rel);
  try { await checkRelease(rel.tag, { sha256: rel.sha256, size: rel.size }); }
  catch (e) { console.error('scoop: nothing written. ' + e.message); process.exit(1); }
  mkdirSync(dir, { recursive: true });
  writeFileSync(join(dir, FILE), text);
  console.log(`scoop: pickroute ${rel.version} in ${join(dir, FILE)}`);
}
