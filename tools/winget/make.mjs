// The Windows Package Manager (winget) manifests for a release, as microsoft/winget-pkgs wants them: three files (version,
// defaultLocale, installer), schema 1.28.0, under manifests/s/Sepd0x/Pickroute/<version>/. The version, the exe's address and its
// SHA-256 come from site/release.json, the same release the website's Download buttons give, so nothing is typed by hand.
//   node tools/winget/make.mjs            writes tools/winget/manifests/s/Sepd0x/Pickroute/<version>/
//   node tools/winget/make.mjs --out <d>  writes under <d> instead
// A portable package: winget downloads Pickroute.exe, checks its SHA-256 and keeps it in the user's own folder (no admin to
// install). The app asks for admin when it runs. It updates itself, so RequireExplicitUpgrade keeps it out of
// winget upgrade --all. Check the result with: winget validate --manifest <folder>
// Only for a release that is published, stable, signed, with GitHub's own digest equal to release.json's SHA-256 and size, and
// not in tools/known-bad.json (tools/release-gate.mjs asks GitHub before anything is written).
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { checkRelease, knownBad } from '../release-gate.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
export const ID = 'Sepd0x.Pickroute', SCHEMA = '1.28.0';
const REPO = 'https://github.com/Sepd0x/pickroute', SITE = 'https://sepd0x.github.io/pickroute/';

/** The three manifests of a release ({ tag, version, asset, sha256, published } as site/release.json has it): file name -> text. */
export function manifests(rel) {
  if (!/^\d+\.\d+\.\d+$/.test(rel.version)) throw new Error(`winget: ${rel.version} is not a stable version (no test builds on winget)`);
  if (!/^[0-9a-f]{64}$/.test(rel.sha256)) throw new Error('winget: no SHA-256 in release.json');
  if (rel.asset !== 'Pickroute.exe') throw new Error(`winget: the release's exe is ${rel.asset}, not Pickroute.exe`);
  if (knownBad(rel.version)) throw new Error(`winget: ${knownBad(rel.version)}`);
  const head = (type) => `# Created with tools/winget/make.mjs\n# yaml-language-server: $schema=https://aka.ms/winget-manifest.${type}.${SCHEMA}.schema.json\n\n`;
  const tail = (type) => `ManifestType: ${type}\nManifestVersion: ${SCHEMA}\n`;
  const common = `PackageIdentifier: ${ID}\nPackageVersion: ${rel.version}\n`;
  return {
    [`${ID}.yaml`]: `${head('version')}${common}DefaultLocale: en-US\n${tail('version')}`,
    [`${ID}.installer.yaml`]: `${head('installer')}${common}InstallerType: portable
Commands:
- pickroute
RequireExplicitUpgrade: true
ReleaseDate: ${rel.published}
Installers:
- Architecture: x64
  InstallerUrl: ${REPO}/releases/download/${rel.tag}/${rel.asset}
  InstallerSha256: ${rel.sha256.toUpperCase()}
${tail('installer')}`,
    [`${ID}.locale.en-US.yaml`]: `${head('defaultLocale')}${common}PackageLocale: en-US
Publisher: Sepd0x
PublisherUrl: https://github.com/Sepd0x
PublisherSupportUrl: ${REPO}/issues
Author: Sepd0x
PackageName: Pickroute
PackageUrl: ${SITE}
License: Freeware (all rights reserved, source available)
LicenseUrl: ${REPO}/blob/${rel.tag}/LICENSE
Copyright: Copyright (c) 2026 Sepd0x
ShortDescription: Free CS2 server picker and mobile data router for Windows.
Description: |-
  Pickroute picks where Counter-Strike 2, Dota 2 and Deadlock matchmaking can put you, with one Windows Firewall rule for the
  game's exe, and can send CS2 and Steam through your phone's mobile data so community servers see the carrier's IP and not
  your home IP. It also switches Steam accounts without passwords, copies CS2 configs and crosshairs between accounts, and
  tests your connection. Not a VPN and not a cheat: it never touches the game, its files or its memory.
  The app asks for admin rights when it starts, because routes and firewall rules are system settings.
Moniker: pickroute
Tags:
- cs2
- counter-strike-2
- server-picker
- region-picker
- steam
- crosshair
- mobile-data
- network-test
ReleaseNotesUrl: ${REPO}/releases/tag/${rel.tag}
${tail('defaultLocale')}`,
  };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const rel = JSON.parse(readFileSync(join(ROOT, 'site', 'release.json'), 'utf8'));
  const i = process.argv.indexOf('--out');
  const base = i > 0 ? resolve(process.argv[i + 1]) : join(ROOT, 'tools', 'winget', 'manifests');
  const dir = join(base, 's', 'Sepd0x', 'Pickroute', rel.version);
  const files = manifests(rel);
  try { await checkRelease(rel.tag, { sha256: rel.sha256, size: rel.size }); }
  catch (e) { console.error('winget: nothing written. ' + e.message); process.exit(1); }
  mkdirSync(dir, { recursive: true });
  for (const [name, text] of Object.entries(files)) writeFileSync(join(dir, name), text);
  console.log(`winget: ${ID} ${rel.version} in ${dir}`);
}
