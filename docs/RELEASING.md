# Releasing

The app only installs an update whose `Pickroute.exe.sha256` is signed with the project's key. The private half of that key never goes on GitHub, so someone who gets into the repo, its releases or the Actions token still can't ship an exe that installed copies accept.

## Once: the key

```
node tools/release-key.mjs new
```

It asks for a passphrase, saves the private key encrypted in your user folder (`--out <file>` to pick another place, never inside the repo) and writes the public half to `src/Core/UpdateKey.cs`. Commit that file. Keep a copy of the `.pem` offline: without it the installed apps can't update by themselves any more. The tests fail while `UpdateKey.cs` has no key, so no release goes out without one.

## Once: tags can't move

In the repository's settings on GitHub, under Rules, Rulesets, make a new tag ruleset: target the tags `v*`, enforcement Active, and turn on **Restrict deletions** and **Block force pushes** (and **Restrict updates**). A release tag then always points to the commit it was pushed with. Leave the bypass list empty (no Repository admin): a stolen token can then make no release tag on its own. To push a release tag, turn the ruleset's enforcement to Disabled, push the tag, and turn it back to Active right away.

## Two channels

- **Stable**: the release GitHub marks **Latest**. The app's update offers it by default. The Download links of the site, the README and `llms.txt` give the release in `site/release.json`, with its tag in the address (`releases/download/v<version>/Pickroute.exe`), never `releases/latest/download`: a release someone else marks Latest, or an exe swapped on it, doesn't change what the buttons give, and the file a button gives is the one whose full SHA-256 the site and the README show. They move to a new version only with `site-pages.mjs --release` (step 6).
- **Test**: a release marked **pre-release**. The app only offers it to people who turned on Settings > Updates > Get test versions (from beta.12 on). Off, as it comes and in an older settings file, the app only sees the stable releases.

The rule: a version of fixes and small updates goes straight out as stable, once the test suite and the audit pass. Only a version that brings something new to try goes out first as a pre-release (test), and becomes stable after the test rounds on a real PC with a phone.

A release taken back is a **draft**: no channel and no Download link sees a draft.

Older copies: beta.11 already leaves the pre-releases out, so it only gets stable versions (it has no Get test versions). Copies of beta.10 or older only leave out drafts, so they are offered a pre-release as if it were stable. The dashboard says how many of them still open the app.

## Each release

0. Colors ([DESIGN.md](DESIGN.md)): `node tools/design-tokens.mjs --check`. The tests: `dotnet run --project tests`, `node --test "tools/*.test.mjs"` and
   `node --test "worker/stats/test/*.test.mjs"` (the folder alone fails on Node 24). Then, with one UAC prompt,
   `powershell -ExecutionPolicy Bypass -File tools\teste-real.ps1` (the code, the exe, the `--admin` tests and the real app;
   its report is `publish\testes-auto\<date>\relatorio.md`), the exe on a clean Windows with `tools\sandbox\pc-limpo.ps1`
   ([SMOKE.md](SMOKE.md)), and the [smoke test](SMOKE.md) on the release candidate, on the real PC with the phone: nothing goes
   out that broke what worked before. If the Workers changed, deploy them before the tag ([Deploying the Workers](#deploying-the-workers)):
   a new version sends what only the new Worker takes.

   **Nothing is published before a clean install.** Every path a user runs (the install, which runs from the read-only Install
   copy; the first start with no data; the app with and without admin rights; the update) has a test in the suite that runs it the
   way the user does, not only its parts. The suite proves the install only from the read-only Install copy: the Release build's start (it asks for admin rights) and the copy of the exe into Program Files are only proved by the clean install of the draft's exe on a new VM. And the exe people will download, the one on the draft release (step 2), is tried on new
   Windows virtual machines before step 3: on one that never had the app, go the way a new user goes (download it, run it, finish
   the install steps, check that the installed app opens with the choices from the steps and sends what it counts); on another
   with the previous stable version installed, update from it. The tag and the draft may exist before that, since no channel and
   no Download link sees a draft. Until both results have been read and are fine, the release is not signed or published, not as
   a pre-release and not as stable.

   **A required step that can't run blocks the release.** When a tool this list asks for doesn't run (it fails to start, it
   needs something this PC doesn't have, it is "to be fixed"), the release waits until it runs again, or until an equivalent
   is written here, in this step, with what it does instead. Never "fix it later" with the release going out. Equivalents in force:
   - `tools\sandbox\pc-limpo.ps1` needs Windows Sandbox. While Sandbox doesn't start on this PC, the new install on a clean
     virtual machine (VM step 3, below) does its part: the exe from the draft, downloaded with its Internet mark, installed
     through every step, and the installed app opened.

   The test virtual machines write what they found to the VM proof file for that exe (kept outside git), one
   key per run, each `{"veredicto":"OK|FALHA|BLOQUEADO","quando":"<ISO 8601, UTC>","saida":"<folder>","checkpoint":"<name>","release":true,"ensaio":false}`:
   VM step 3 the new install on a clean machine, VM step 4 the update by the new exe over the previous stable version installed,
   VM step 5 the update from inside the app (only possible once the signed pre-release is on GitHub). `release-key.mjs sign`
   (step 3) needs VM step 3 and VM step 4, and `release-key.mjs stable` (step 6) all three: each OK, of the Release exe, not a
   rehearsal, and run after the exe was put on the draft. VM step 4 and VM step 5 also carry
   `"de":{"versao":"1.2.2","sha256":"<SHA-256 of the exe they updated from, lower case>","instalada":"passos"}`: it has to
   be the stable version before this one on GitHub (the newest release below this tag that is neither a draft nor a
   pre-release) and the hash in its `Pickroute.exe.sha256`, since that is where people update from, installed through its
   own install steps before the update (`"instalada":"passos"`), since that is how people installed it. Both tools read it
   from GitHub, so a run from an older version is refused; a run without `de`, with `"de":null`, or with any other
   `instalada` is refused too. VM step 3 has no `de`. A Windows block
   (SmartScreen, Smart App Control, a Code Integrity refusal) is BLOQUEADO, never worked around, and stops the release like
   a FALHA.
1. Bump `<Version>` in `src/ServerRouteTool.csproj`, then `node tools/shots.mjs` (the app's sidebar shows the version, and `tests/DesignSyncTests.cs` fails in CI and in the Release workflow until the captures are of the new one; the 3D renders and `node tools/shots.mjs --renders` too if Connection changed). Turn `[Unreleased]` in the CHANGELOG into `[<version>] - <date>` (a new empty `[Unreleased]` above it), write the release notes in `docs/release-<version>.md` (the Release workflow publishes them; `tests/VersaoTests.cs` fails without them), commit all of it, push the tag `v<version>`.
2. The Release workflow runs the tests, builds the exe, attests it and puts it on a **draft** release as `Pickroute.exe`, with its `.sha256`. From 1.1.0 that is the only exe on a release (1.0.1 was the last release that also had the older `CS2IPChanger.exe`). The build makes `Pickroute.exe` itself, and the installed copy has the same name in `C:\Program Files\Pickroute`; an older installed copy moves there by itself at its first start after the update (`src/Core/Relocate.cs`). 1.0.0 and newer update from it; the betas up to beta.14 say the release has no `CS2IPChanger.exe`, open the release page, and are updated by downloading `Pickroute.exe` there.
3. Only after the clean install and the update above have been read and are fine, on your PC:

   ```
   node tools/release-key.mjs sign v<version>
   ```

   Run it in the clone where you made the tag. It refuses a tag this clone doesn't have, or one whose commit isn't on `main` or a `release/` branch here, and the attestation has to say the exe was built from that same commit (`--source-digest` and `--signer-digest`): a tag moved on GitHub to another commit doesn't get signed. It prints the commit and the SHA-256 before the passphrase.
   It downloads `Pickroute.exe` and its `.sha256` and checks they match. Then it reads the VM proof file for that exe and refuses to sign, saying what is missing, unless VM step 3 and VM step 4 are there and OK (step 0). Then it checks that its attestation comes from this repo's Release workflow, asks for the passphrase, signs it, uploads `Pickroute.exe.sha256.sig` and publishes the draft as a **pre-release** (`gh release edit v<version> --draft=false --prerelease`): a test version. `--no-publish` leaves it as a draft. On GitHub, check that the release says Pre-release and that the one marked Latest is still the previous stable version. Then the update from inside the app on a virtual machine (VM step 5), on that pre-release.
4. Publishing starts the VirusTotal workflow (needs the `VT_API_KEY` repository secret): it sends the exe and writes "N of M engines flag it" with the link in the run's summary. Again by hand: `gh workflow run virustotal.yml -f tag=v<version>`. The N/M goes to `site-pages.mjs --release` in step 6, which writes it in `README.md` (Safety), `site/is-it-safe`, the home page, `llms.txt` and the last line of `docs/release-<version>.md` (`tools/release-notes.mjs`). After step 6, `gh release edit v<version> --notes-file docs/release-<version>.md` so the release on GitHub says it too.
   Every release, on the day it is published, send `Pickroute.exe` to Microsoft at [microsoft.com/wdsi/filesubmission](https://www.microsoft.com/en-us/wdsi/filesubmission): sign in with your Microsoft account, pick **Software developer**, the product **Smart App Control**, "Incorrectly detected", and give the release's address and its SHA-256 (about 10 minutes). The exe isn't signed, so Smart App Control can block it on PCs that have it on until it has some reputation. Whether a submission speeds that up isn't known, but it costs nothing. If an engine flags it, or SmartScreen or Defender warns about it, send it the same way as a false positive for that product. Each new exe starts again with no reputation, so send each release.
5. The test rounds: the copies with Get test versions on (the maintainer's first) update to it. Each round is a real PC with a phone, the [smoke test](SMOKE.md) and what changed in this version. A problem found here is fixed in a new version (`-beta.N+1`), which goes out as a pre-release again from step 1; the one with the problem goes back to a draft (step 1 of [If a release breaks something](#if-a-release-breaks-something)).
6. Stable, only when the test suite passes, the audit is done, VM step 5 is OK and, for a version that brings something new, the test rounds are OK. A version of fixes goes stable as soon as VM step 5 is OK:

   ```
   node tools/release-key.mjs stable v<version>
   ```

   It refuses a draft, a release without its `.sig` or whose `.sig` isn't the project's signature of its `.sha256`, a version in `tools/known-bad.json`, and an exe without VM step 3, VM step 4 and VM step 5 OK in the VM proof file (step 0); otherwise it runs `gh release edit v<version> --prerelease=false --latest`. Don't make a release stable by hand.

   Now it is Latest: every copy is offered it. Then `node tools/site-pages.mjs --release v<version> --vt <flagged>/<engines>` (it refuses a release that is a draft, a pre-release, has no `.sig` or no GitHub digest of `Pickroute.exe`, or is in `tools/known-bad.json`: `tools/release-gate.mjs`) updates `site/release.json`, every Download link (with the new tag), the full SHA-256 in Check your download, and every version line on the site, in `llms.txt` and in the README. Until that is committed and on `main`, the Download links still give the previous version. The release notes say to check the download against the hash on the site (`is-it-safe`), never against the `.sha256` next to the exe: whoever makes a fake exe makes its `.sha256` too.

   What `--release` doesn't change, by hand: Pickroute's column on the comparison page (`tools/site-pages.mjs`, `AT.us` and the comment above it) points at one commit, so set it to the commit of the new tag (`git rev-list -n 1 v<version>`) and check each `at('us', file, from, to)` against that commit, since lines move between versions; and lines that tell history ("since 1.1.0"), which stay as they are. Run `node --test "tools/*.test.mjs"` before the commit. The push to `main` publishes the site once the CI workflow has passed on that commit (the Pages workflow waits for it, checks the release in `site/release.json` again with `tools/release-gate.mjs`, and sends the changed pages to IndexNow). A red CI means no new site.
7. Package managers, after step 6 is on `main` (both read `site/release.json`, so the hash is the one the site shows, and both ask GitHub first and write nothing for a release `site-pages.mjs --release` would refuse, or whose digest and size aren't the ones in `release.json`):
   - winget: `node tools/winget/make.mjs --out publish\winget`, then `winget validate --manifest publish\winget\manifests\s\Sepd0x\Pickroute\<version>` must say "Manifest validation succeeded." ([tools/winget/README.md](../tools/winget/README.md)); one pull request to `microsoft/winget-pkgs` for that version. Never close an open Pickroute pull request there to make room for a newer version: a closed one gives up its place, and the new one starts again at the end of the review queue (that is why 1.2.1 and 1.2.2 never got in). Push the new version's manifest to the open pull request's branch (and retitle it), or open the new one next to it and leave the old one in the queue.
   - Scoop: `node tools/scoop/make.mjs` writes `publish\scoop\pickroute.json` ([tools/scoop/README.md](../tools/scoop/README.md)); one commit in the project's bucket.
8. The pictures, when the captures changed: the copies outside this repo (the profile README's `assets/`, the old `cs2-ip-changer/img/` copies in the Pages root repository, and the showcases such as GameBanana and AlternativeTo) get the same new captures, then ask Bing Webmaster Tools and Search Console to index the changed pages again.

   The dashboard checks the release marked Latest every 10 minutes: its `Pickroute.exe.sha256.sig` has to be signed with the project's key, and its `.sha256` and GitHub's own digest of `Pickroute.exe` have to agree. If not, a red band says so at the top of the dashboard (see [If the dashboard says the Latest release isn't signed](#if-the-dashboard-says-the-latest-release-isnt-signed)).

## If a release breaks something

First, how bad is it:

| Level | Examples | What to do |
|---|---|---|
| **Critical** | the home IP reaches the servers with protection on, the app won't start, the PC loses internet after closing it, Steam files or accounts damaged | at once: steps 1 to 3 below, an issue pinned with what to do, then a fix release |
| **Serious** | a main command fails for many (Change IP, Join, the account switch), a crash many people hit | a fix release within a day or two; step 1 only if the fix takes longer |
| **Minor** | a wrong text, a layout problem, a rare case with a way around it | into the next release, with its test |

The Log, the dashboard (crashes, errors by place in the code, where people stop) and the issues say how many it hits.

Installed copies only update to the newest stable release (and the newest test one, with Get test versions on): when the user says yes, or, with Install updates automatically, the stable one by itself 24 hours after it was last touched on GitHub (editing its notes or replacing a file starts the 24 hours again). So:

1. Take the broken release back without deleting it: `gh release edit v<version> --draft=true`, and put the version in `tools/known-bad.json` with why, so the site, winget, Scoop and `release-key.mjs stable` never point to it again. A draft is left out by every copy's update check, in both channels and in every version of the app, and by the Download links. Marking it pre-release is not a way back any more: that is the test channel, so the copies with Get test versions on would still get it. If it was stable, the previous stable release becomes Latest again.
2. Users who already updated: the fix goes out as the next version (`-beta.N+1`). The updater never offers an older version, so a step back is not possible from inside the app; tell them in the release notes and the issue to download the previous exe by hand if they need it now.
3. The site and the README show `site/release.json`: run `node tools/site-pages.mjs --release v<previous> --vt <its result>` so the download lines match the release that is Latest again.

### Going back to the previous version

The whole way back, for a version that turns out critical once it is out (here 1.2.0, going back to 1.1.1). Steps 1 and 2 are minutes; do them first.

Going back from 1.2.3 to 1.2.2 by hand: turn protection off in 1.2.3 first. 1.2.2 and its --restore don't know the Dota 2 and Deadlock rules and leave them, and those games then have no connection at home.

1. **The release:** `gh release edit v1.2.0 --draft=true`. 1.1.1 is Latest again. The Worker's update check reads the releases every 10 minutes, so within about 15 minutes no copy is offered 1.2.0 any more, in either channel; the copies that ask GitHub themselves see it at once.
2. **The site, the README and `llms.txt`:** `node tools/site-pages.mjs --release v1.1.1 --vt 0/66` (1.1.1's own VirusTotal result), commit, push to `main`. Every Download link gives 1.1.1 again. The winget pull request for 1.2.0: close it if it is still open; once merged, open one that removes that version. Scoop: revert the bucket's commit.
3. **The copies already on 1.2.0** aren't offered 1.1.1 by the app (it never offers an older version). The project config reaches them ([Turning a part off](#turning-a-part-off-without-a-release-project-config-from-120)): turn off the broken part when it is on the fixed list, and show a security notice that says what to do. A notice is text only, no link, so it names the website:

   ```json
   {
     "serial": 2,
     "off": [{ "what": "idle", "reason": { "en": "Idle is off in 1.2.0 while a problem is fixed." }, "from": "1.2.0", "to": "1.2.0" }],
     "notices": [{ "id": "go-back-1-1-1", "kind": "security", "from": "1.2.0", "to": "1.2.0", "update": false,
       "text": { "en": "Pickroute 1.2.0 has a serious problem. Until 1.2.1 is out: Settings > Backup and restore > Back up settings…, then uninstall Pickroute in Windows Settings > Installed apps with Keep my settings and accounts, then download 1.1.1 from the Pickroute website." } }]
   }
   ```

   `serial` is one more than the last config signed. Then `node tools/config-key.mjs sign <file>`, with the config in a local folder outside git, the block to the Worker (`PROJECT_CONFIG`) and `config/pickroute-config.sig` to `main`. The copies take it at their next daily check. The config can't turn off protection, routes or the firewall: for a problem there, the notice is the only way to reach them, and the fix release is the real answer. The notice and the pinned issue (step 5) say what going back does:
   - **Uninstall 1.2.0 first**, with Keep my settings and accounts. While it is installed it starts at sign-in, and as soon as it runs it takes 1.1.1's Start with Windows task, its Installed apps entry and its shortcuts for itself (the move to the new folder, `src/Core/Relocate.cs`).
   - **1.1.1 doesn't see 1.2.0's settings by itself:** it installs in `C:\Program Files\CS2 IP Changer`, and 1.2.0's are in `C:\Program Files\Pickroute\SRT_Dados`. Its Install copies the `SRT_Dados` next to the downloaded exe, so a copy of Pickroute's `SRT_Dados` next to it brings them.
   - **What 1.1.1 keeps:** it opens 1.2.0's settings without calling them damaged and keeps what it knows (language, blocked regions, presets, servers, accounts, ports, the data warning). When it saves, it drops what only 1.2.0 has: automations, Discord, the Idle and Achievements switches, automatic backups, how long the bell keeps notifications, Project news and Read live match data turned off. Back on 1.2.x these read as their defaults, so Read live match data is on again; restoring the backup made before going back brings them all back.
   - **Coming back to 1.2.x:** while `C:\Program Files\Pickroute\SRT_Dados` is still there, the new copy keeps it and leaves 1.1.1's in the older folder (which then stays). To keep what changed on 1.1.1, move Pickroute's `SRT_Dados` away before updating.

   Tried on 5 Dec. 2026 with Debug builds on one data folder (1.2.0, then 1.1.1, then 1.2.0 again): each opened and closed cleanly, nothing was called damaged, and the settings changed as above. The real Install and the move between the two folders need admin and weren't tried.
4. **The Workers**, only when a Worker is what broke: `npx wrangler@4.101.0 rollback <version id>` from `worker/stats`, and the same with `-c wrangler.dashboard.jsonc`, with the ids kept before the deploy ([Deploying the Workers](#deploying-the-workers)). A database migration is only undone with the bookmark kept before it: `npx wrangler@4.101.0 d1 time-travel restore cs2ipc-stats --bookmark <bookmark>` (everything written since is lost). The Workers from before 1.2.0 keep the live signal under the install ID again: go forward again as soon as the fix is out.
5. **An issue**, pinned, with what happened and what to do, and the same in the release notes of the fix.

## If the dashboard says the Latest release isn't signed

The dashboard Worker's cron (`worker/stats/src/release-watch.js`) reads the release GitHub marks Latest every 10 minutes. It downloads the release's `.sha256` and `.sig` again only when the release or one of its three files changes, and checks them with the public key only: the `.sha256` has to name GitHub's own digest of `Pickroute.exe`, and the `.sig` has to be the project's signature of that `.sha256` for that version. When one doesn't hold, a red band at the top of the dashboard says which.

Installed copies refuse such a release by themselves, and the Download links of the site and the README keep giving the release in `site/release.json`. What can still reach people is GitHub's release page. So:

1. Don't publish anything and don't run `site-pages.mjs --release` until you know what happened.
2. Make the right release Latest again: `gh release edit v<last good> --latest`. A release that isn't yours: take it back with `gh release edit <tag> --draft=true` (or delete it, with its tag, once you've kept a copy of what it had).
3. Look at who did it: the account's security log on GitHub (`github.com/settings/security-log`) and the repository's settings (collaborators, deploy keys, the tokens and apps that have access). Change what let them in before anything else.
4. A new version, if one is needed, goes out by the steps above, signed on your PC.

A release only becomes Latest after `release-key.mjs sign` and `release-key.mjs stable` (steps 3 and 6), so a band never comes from the normal steps. It goes away by itself at the first run after the Latest release passes again.

## Turning a part off without a release (project config, from 1.2.0)

When a part on the fixed list breaks (Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, CS2 match info), it can be turned off on the copies that check for updates through our server, until the fix release is out. It only turns off and shows notices; it can't turn anything on. The rules are in [Privacy and security](PRIVACY-AND-SECURITY.md#project-config) and `src/Core/RemoteConfig.cs`.

1. Once: `node tools/config-key.mjs new` (its own key, not the release key; keep the `.pem` outside the repo and a copy offline), then commit `src/Core/ConfigKey.cs`. Only the releases that carry that public key take a config.
2. `node tools/config-key.mjs example 1 > <file>`, in a local folder outside git, change it (each new one needs a higher `serial` than the last), then `node tools/config-key.mjs sign <file>`, with the config in a local folder outside git. It checks the config with the app's rules and signs it on this PC (30 days, or `--days`, 60 at most).
3. From `worker/stats`: `Get-Content ..\..\publish\config.block.txt | npx wrangler@4.101.0 secret put PROJECT_CONFIG`. The Worker never signs anything; it hands the block over in a header of `/v1/latest`. An empty value takes it away, and a block stops counting by itself when it expires.
4. `sign` also wrote the same block to `config/pickroute-config.sig`: commit it and push it to main, for the copies with Count my daily update check off, which read it from GitHub once a day. To take a config away there, delete the file in a commit.
5. The copies take it at their next daily check and say it in their Log ("Project config 12: Idle turned off").

## Data updates without a release

Lists, numbers within their limits and parts turned off, signed with the data key and served from `site/data/v1/` (GitHub Pages):
`node tools/data-key.mjs new` once, then `check`, `sign --note "…"` and `show` for each revision, and push `site/data/` to `main`.
A revision lasts 90 days by default, so sign a new one before it expires. The steps and the rules: [DATA-UPDATES.md](DATA-UPDATES.md).

## Once: the live signal's secret (from 1.2.0)

The live signal (`/v1/live`) is kept under a key made from the install ID with a secret, never the ID (`worker/stats/src/livekey.js`). Both Workers need the same one. Without it the stats Worker keeps no live signal (it answers 204) and the dashboard says "Live off: LIVE_SALT missing".

1. In PowerShell, from `worker/stats`: a random value made on this PC and handed to both Workers without ever showing on the screen or going to a file or the repo:
   ```powershell
   $b = New-Object byte[] 32; [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); $s = [Convert]::ToBase64String($b)
   $s | npx wrangler@4.101.0 secret put LIVE_SALT
   $s | npx wrangler@4.101.0 secret put LIVE_SALT -c wrangler.dashboard.jsonc
   Remove-Variable s, b
   ```
   Nobody needs to know the value: if it is lost, make a new one the same way (the live rows just start again).
2. After deploying both Workers, run `migrations/0009-hours-not-times.sql` (after a copy of the database): it rounds the times already kept and drops the old live table, which had the install IDs in it.
3. Changing the secret later only starts the live rows again (they fill within 15 minutes); nothing else depends on it.

## Deploying the Workers

Two Workers share the database `cs2ipc-stats`: `stats` (`wrangler.jsonc`: what the app and the site send, the update check) and `stats-dashboard` (`wrangler.dashboard.jsonc`: the dashboard and its crons). From `worker/stats`, on the commit the release merges into `main` (deploy before the tag):

0. What goes live has to keep what is live. `npx wrangler@4.101.0 deployments list` (and with `-c wrangler.dashboard.jsonc`) shows the message of the version running now: the commit it was deployed from. `git merge-base --is-ancestor <that commit> HEAD` has to succeed for both Workers; if it fails, merge that commit first. Then deploy with `--message <git rev-parse --short HEAD>` so the next deploy can check the same.
1. `node --test "test/*.test.mjs"` all OK.
2. Keep the way back: `npx wrangler@4.101.0 deployments list` and `npx wrangler@4.101.0 deployments list -c wrangler.dashboard.jsonc` (the version id at the top of each is the one running now), and `npx wrangler@4.101.0 d1 time-travel info cs2ipc-stats` (a bookmark of the database as it is now). Write the two ids and the bookmark down outside the repo.
3. The secrets a version needs, before its deploy (1.2.0: `LIVE_SALT` on both, [above](#once-the-live-signals-secret-from-120)). `npx wrangler@4.101.0 secret list` and the same with `-c wrangler.dashboard.jsonc` show their names, never their values.
4. `npx wrangler@4.101.0 deploy`, then `npx wrangler@4.101.0 deploy -c wrangler.dashboard.jsonc`.
5. The migrations of that version, in order, each once: `npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/<file>.sql`. Each file says at the top what it does and whether it can be undone. For 1.2.0: `0009-release-watch.sql`, `0009-hours-not-times.sql` (can't be undone: the bookmark is the way back) and `0010-phones.sql`. For 1.2.3: `0013-first-opens.sql`, before the deploy (the old Worker doesn't read the table; safe to run twice).
6. Check: the dashboard opens with no red band, and its live count fills again within 15 minutes.

## The recording build

`dotnet publish src/ServerRouteTool.csproj -c Release -p:Recording=true -o <folder>` gives `Pickroute-Recording.exe`: personal data never reaches the screen, and it never updates itself. It isn't part of the releases.
