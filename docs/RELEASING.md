# Releasing

The app only installs an update whose `Pickroute.exe.sha256` is signed with the project's key. The private half of that key never goes on GitHub, so someone who gets into the repo, its releases or the Actions token still can't ship an exe that installed copies accept.

## Once: the key

```
node tools/release-key.mjs new
```

It asks for a passphrase, saves the private key encrypted in your user folder (`--out <file>` to pick another place, never inside the repo) and writes the public half to `src/Core/UpdateKey.cs`. Commit that file. Keep a copy of the `.pem` offline: without it the installed apps can't update by themselves any more. The tests fail while `UpdateKey.cs` has no key, so no release goes out without one.

## Once: tags can't move

In the repository's settings on GitHub, under Rules, Rulesets, make a new tag ruleset: target the tags `v*`, enforcement Active, and turn on **Restrict deletions** and **Block force pushes** (and **Restrict updates**). A release tag then always points to the commit it was pushed with.

## Two channels

- **Stable**: the release GitHub marks **Latest**. The app's update offers it by default. The Download links of the site, the README and `llms.txt` give the release in `site/release.json`, with its tag in the address (`releases/download/v<version>/Pickroute.exe`), never `releases/latest/download`: a release someone else marks Latest, or an exe swapped on it, doesn't change what the buttons give, and the file a button gives is the one whose full SHA-256 the site and the README show. They move to a new version only with `site-pages.mjs --release` (step 6).
- **Test**: a release marked **pre-release**. The app only offers it to people who turned on Settings > Updates > Get test versions (from beta.12 on). Off, as it comes and in an older settings file, the app only sees the stable releases.

The rule: a version of fixes and small updates goes straight out as stable, once the test suite and the audit pass. Only a version that brings something new to try goes out first as a pre-release (test), and becomes stable after the test rounds on a real PC with a phone.

A release taken back is a **draft**: no channel and no Download link sees a draft.

Older copies: beta.11 already leaves the pre-releases out, so it only gets stable versions (it has no Get test versions). Copies of beta.10 or older only leave out drafts, so they are offered a pre-release as if it were stable. The dashboard says how many of them still open the app.

## Each release

0. Colors ([DESIGN.md](DESIGN.md)): `node tools/design-tokens.mjs --check` and `node --test worker/stats/test/`. Then the
   [smoke test](SMOKE.md) on the release candidate, on the real PC with the phone: nothing goes out that broke what worked before.
1. Bump `<Version>` in `src/ServerRouteTool.csproj`, then `node tools/shots.mjs` (the app's sidebar shows the version, and `tests/DesignSyncTests.cs` fails in CI and in the Release workflow until the captures are of the new one; the 3D renders and `node tools/shots.mjs --renders` too if Connection changed). Turn `[Unreleased]` in the CHANGELOG into `[<version>] - <date>` (a new empty `[Unreleased]` above it), write the release notes in `docs/release-<version>.md` (the Release workflow publishes them; `tests/VersaoTests.cs` fails without them), commit all of it, push the tag `v<version>`.
2. The Release workflow runs the tests, builds the exe, attests it and puts it on a **draft** release as `Pickroute.exe`, with its `.sha256`. From 1.1.0 that is the only exe on a release (1.0.1 was the last release that also had the older `CS2IPChanger.exe`). The build makes `Pickroute.exe` itself, and the installed copy has the same name in `C:\Program Files\Pickroute`; an older installed copy moves there by itself at its first start after the update (`src/Core/Relocate.cs`). 1.0.0 and newer update from it; the betas up to beta.14 say the release has no `CS2IPChanger.exe`, open the release page, and are updated by downloading `Pickroute.exe` there.
3. On your PC:

   ```
   node tools/release-key.mjs sign v<version>
   ```

   Run it in the clone where you made the tag. It refuses a tag this clone doesn't have, or one whose commit isn't on `main` or a `release/` branch here, and the attestation has to say the exe was built from that same commit (`--source-digest` and `--signer-digest`): a tag moved on GitHub to another commit doesn't get signed. It prints the commit and the SHA-256 before the passphrase.
   It downloads `Pickroute.exe` and its `.sha256`, checks they match and that its attestation comes from this repo's Release workflow, asks for the passphrase, signs it, uploads `Pickroute.exe.sha256.sig` and publishes the draft as a **pre-release** (`gh release edit v<version> --draft=false --prerelease`): a test version. For a version of fixes, make it stable right after: `gh release edit v<version> --prerelease=false --latest` (step 6). `--no-publish` leaves it as a draft. On GitHub, check that the release says Pre-release and that the one marked Latest is still the previous stable version.
4. Publishing starts the VirusTotal workflow (needs the `VT_API_KEY` repository secret): it sends the exe and writes "N of M engines flag it" with the link in the run's summary. Put that line in `README.md` (Safety), `site/is-it-safe` (in `tools/site-pages.mjs`) and the release notes. Again by hand: `gh workflow run virustotal.yml -f tag=v<version>`.
5. The test rounds: the copies with Get test versions on (the maintainer's first) update to it. Each round is a real PC with a phone, the [smoke test](SMOKE.md) and what changed in this version. A problem found here is fixed in a new version (`-beta.N+1`), which goes out as a pre-release again from step 1; the one with the problem goes back to a draft (step 1 of [If a release breaks something](#if-a-release-breaks-something)).
6. Stable, only when the test suite passes, the audit is done and the test rounds are OK:

   ```
   gh release edit v<version> --prerelease=false --latest
   ```

   Now it is Latest: every copy is offered it. Then `node tools/site-pages.mjs --release v<version> --vt <flagged>/<engines>` updates `site/release.json`, every Download link (with the new tag), the full SHA-256 in Check your download, and every version line on the site, in `llms.txt` and in the README. Until that is committed and on `main`, the Download links still give the previous version. The release notes say to check the download against the hash on the site (`is-it-safe`), never against the `.sha256` next to the exe: whoever makes a fake exe makes its `.sha256` too.

   The dashboard checks the release marked Latest every 10 minutes: its `Pickroute.exe.sha256.sig` has to be signed with the project's key, and its `.sha256` and GitHub's own digest of `Pickroute.exe` have to agree. If not, a red band says so at the top of the dashboard (see [If the dashboard says the Latest release isn't signed](#if-the-dashboard-says-the-latest-release-isnt-signed)).

## If a release breaks something

First, how bad is it:

| Level | Examples | What to do |
|---|---|---|
| **Critical** | the home IP reaches the servers with protection on, the app won't start, the PC loses internet after closing it, Steam files or accounts damaged | at once: steps 1 to 3 below, an issue pinned with what to do, then a fix release |
| **Serious** | a main command fails for many (Change IP, Join, the account switch), a crash many people hit | a fix release within a day or two; step 1 only if the fix takes longer |
| **Minor** | a wrong text, a layout problem, a rare case with a way around it | into the next release, with its test |

The Log, the dashboard (crashes, errors by place in the code, where people stop) and the issues say how many it hits.

Installed copies only update to the newest stable release (and the newest test one, with Get test versions on), and only when the user says yes. So:

1. Take the broken release back without deleting it: `gh release edit v<version> --draft=true`. A draft is left out by every copy's update check, in both channels and in every version of the app, and by the Download links. Marking it pre-release is not a way back any more: that is the test channel, so the copies with Get test versions on would still get it. If it was stable, the previous stable release becomes Latest again.
2. Users who already updated: the fix goes out as the next version (`-beta.N+1`). The updater never offers an older version, so a step back is not possible from inside the app; tell them in the release notes and the issue to download the previous exe by hand if they need it now.
3. The site and the README show `site/release.json`: run `node tools/site-pages.mjs --release v<previous> --vt <its result>` so the download lines match the release that is Latest again.

## If the dashboard says the Latest release isn't signed

The dashboard Worker's cron (`worker/stats/src/release-watch.js`) reads the release GitHub marks Latest every 10 minutes. It downloads the release's `.sha256` and `.sig` again only when the release or one of its three files changes, and checks them with the public key only: the `.sha256` has to name GitHub's own digest of `Pickroute.exe`, and the `.sig` has to be the project's signature of that `.sha256` for that version. When one doesn't hold, a red band at the top of the dashboard says which.

Installed copies refuse such a release by themselves, and the Download links of the site and the README keep giving the release in `site/release.json`. What can still reach people is GitHub's release page. So:

1. Don't publish anything and don't run `site-pages.mjs --release` until you know what happened.
2. Make the right release Latest again: `gh release edit v<last good> --latest`. A release that isn't yours: take it back with `gh release edit <tag> --draft=true` (or delete it, with its tag, once you've kept a copy of what it had).
3. Look at who did it: the account's security log on GitHub (`github.com/settings/security-log`) and the repository's settings (collaborators, deploy keys, the tokens and apps that have access). Change what let them in before anything else.
4. A new version, if one is needed, goes out by the steps above, signed on your PC.

A release only becomes Latest after `release-key.mjs sign` (step 3, then step 6), so a band never comes from the normal steps. It goes away by itself at the first run after the Latest release passes again.

## Turning a part off without a release (project config, from 1.2.0)

When a part on the fixed list breaks (Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, CS2 match info), it can be turned off on the copies that check for updates through our server, until the fix release is out. It only turns off and shows notices; it can't turn anything on. The rules are in [Privacy and security](PRIVACY-AND-SECURITY.md#project-config) and `src/Core/RemoteConfig.cs`.

1. Once: `node tools/config-key.mjs new` (its own key, not the release key; keep the `.pem` outside the repo and a copy offline), then commit `src/Core/ConfigKey.cs`. Only the releases that carry that public key take a config.
2. `node tools/config-key.mjs example 1 > publish/config.json`, change it (each new one needs a higher `serial` than the last), then `node tools/config-key.mjs sign publish/config.json`. It checks the config with the app's rules and signs it on this PC (30 days, or `--days`, 60 at most).
3. From `worker/stats`: `Get-Content ..\..\publish\config.block.txt | npx wrangler secret put PROJECT_CONFIG`. The Worker never signs anything; it hands the block over in a header of `/v1/latest`. An empty value takes it away, and a block stops counting by itself when it expires.
4. `sign` also wrote the same block to `config/pickroute-config.sig`: commit it and push it to main, for the copies with Count my daily update check off, which read it from GitHub once a day. To take a config away there, delete the file in a commit.
5. The copies take it at their next daily check and say it in their Log ("Project config 12: Idle turned off").

## Once: the live signal's secret (from 1.2.0)

The live signal (`/v1/live`) is kept under a key made from the install ID with a secret, never the ID (`worker/stats/src/livekey.js`). Both Workers need the same one. Without it the stats Worker keeps no live signal (it answers 204) and the dashboard says "Live off: LIVE_SALT missing".

1. In PowerShell, from `worker/stats`: a random value made on this PC and handed to both Workers without ever showing on the screen or going to a file or the repo:
   ```powershell
   $b = New-Object byte[] 32; [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); $s = [Convert]::ToBase64String($b)
   $s | npx wrangler secret put LIVE_SALT
   $s | npx wrangler secret put LIVE_SALT -c wrangler.dashboard.jsonc
   Remove-Variable s, b
   ```
   Nobody needs to know the value: if it is lost, make a new one the same way (the live rows just start again).
2. After deploying both Workers, run `migrations/0009-hours-not-times.sql` (after a copy of the database): it rounds the times already kept and drops the old live table, which had the install IDs in it.
3. Changing the secret later only starts the live rows again (they fill within 5 minutes); nothing else depends on it.

## The recording build

`dotnet publish src/ServerRouteTool.csproj -c Release -p:Recording=true -o <folder>` gives `Pickroute-Recording.exe`: personal data never reaches the screen, and it never updates itself. It isn't part of the releases.
