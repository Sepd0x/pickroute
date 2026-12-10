# winget

The Windows Package Manager manifests for Pickroute: a `portable` package (winget downloads `Pickroute.exe`, checks its SHA-256
and keeps it in the user's own folder, with no admin to install). The app asks for admin when it runs.

## After a release

1. `node tools/site-pages.mjs --release vX.Y.Z --vt N/M` (site/release.json now has the release).
2. `node tools/winget/make.mjs --out <folder>` writes `manifests/s/Sepd0x/Pickroute/X.Y.Z/` with the three files. It asks
   GitHub first and writes nothing for a draft, a pre-release, a release without its `.sig` or GitHub's digest, a digest or
   size that isn't the one in `site/release.json`, or a version in `tools/known-bad.json` (`tools/release-gate.mjs`).
3. `winget validate --manifest <folder>/manifests/s/Sepd0x/Pickroute/X.Y.Z` must say "Manifest validation succeeded."
4. Optional, as admin once: `winget settings --enable LocalManifestFiles`, then from a normal (not admin) terminal
   `winget install --manifest <that folder>` to try it.
5. Copy the folder to a fork of microsoft/winget-pkgs at the same path and open one pull request for that one version.

## Good to know

- A user-scope portable can't be installed from an admin terminal: winget refuses it. Run winget from a normal terminal.
- The app updates itself, so `RequireExplicitUpgrade` keeps it out of `winget upgrade --all`.
- Started from winget's folder (one the user can change), the app offers to install itself in `C:\Program Files\Pickroute`,
  as it does from Downloads.
