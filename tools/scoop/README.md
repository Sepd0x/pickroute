# Scoop

The Scoop manifest for Pickroute: Scoop downloads `Pickroute.exe`, checks its SHA-256 and keeps it in the user's own folder, with
no admin to install. The app asks for admin when it runs.

## After a release

1. `node tools/site-pages.mjs --release vX.Y.Z --vt N/M` (site/release.json now has the release).
2. `node tools/scoop/make.mjs --out <folder>` writes `<folder>/pickroute.json`. It asks GitHub first and writes nothing for a
   draft, a pre-release, a release without its `.sig` or GitHub's digest, a digest or size that isn't the one in
   `site/release.json`, or a version in `tools/known-bad.json` (`tools/release-gate.mjs`).
3. Try it from a normal (not admin) terminal: `scoop install <folder>\pickroute.json`, then `scoop uninstall pickroute`.
4. Put the file in the project's own bucket: a public repository made once for it (for example `scoop-pickroute`), with the
   file at `bucket/pickroute.json`, one commit per version. People then run `scoop bucket add pickroute <that repository>` and
   `scoop install pickroute/pickroute`.

## Good to know

- No `autoupdate`: the hash of a new version comes from `site/release.json`, never from the `.sha256` next to the exe.
- The main buckets (Extras) only take apps that are already well known; until then it lives in the project's own bucket.
- Started from Scoop's folder (one the user can change), the app offers to install itself in `C:\Program Files\Pickroute`,
  as it does from Downloads.
