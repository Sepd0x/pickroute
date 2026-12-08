# Data updates

A published `Pickroute.exe` never changes. What can change without a new version is **data the app already knows how to read**:
signed files that turn a part off, set a few numbers within limits built into the app, and add entries to the lists that change with
Valve and Steam. Data updates can't install software, run scripts or change the Pickroute executable.

Code: [`src/Core/DataUpdates.cs`](../src/Core/DataUpdates.cs) (checking, keeping, the data in use),
[`src/Views/MainWindow.DataUpdates.cs`](../src/Views/MainWindow.DataUpdates.cs) (when it checks, Settings > Updates),
[`tools/data-key.mjs`](../tools/data-key.mjs) (the key and the signing). Every revision: [`site/data/HISTORY.md`](../site/data/HISTORY.md).

## What a revision can carry

| File | What it can do | Limits |
|---|---|---|
| `flags.json` | Turn off a part, by version, with a reason the app shows where the part is used. The same closed list as the [project config](PRIVACY-AND-SECURITY.md#project-config): Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, CS2 match info, Automations, automations about the server you are on, Steam cleanup | Only off, never on. 16 entries at most |
| `params.json` | Set a number of a closed table: how often the server you are on is asked (flagged players, other server automations), CS2's default max ping, the packet loss that counts as bad, how long a join waits for CS2 and its menu, how long Phone setup waits on a step, how long Change IP waits for the new IP | Each has a least and a most built into the app; a value outside them refuses the whole revision |
| `lists.json` | Add to the lists: a country and its continent, Valve's country and city names, a partner network in a relay's name, a phone maker by USB vendor ID | Plain names only (letters, digits, spaces, `. , ' ( ) & -`, up to 60), one of the app's seven continents, 4 hex digits for a USB ID; 200 each at most. Entries are added on top of the built-in ones (one with the same key can correct a name), never taken away. A maker that also makes keyboards, docks or SSDs (Samsung, Apple, Lenovo and a few more) still counts only with a phone's name |

**Never controlled from outside:** protection, the kill switch, routes and firewall rules, `--restore` and Remove, usage stats and
consent, where anything is sent, commands, scripts, files and paths, keys, and the update check itself. None of these is on any list,
and a field that names one refuses the whole revision.

## How the app checks a revision

Served as plain files from GitHub Pages: `https://sepd0x.github.io/pickroute/data/v1/` (`site/data/v1/` in this repository).

1. `manifest.json`: `schemaVersion`, `revision` (always going up), `minAppVersion` and `maxAppVersion`, `publishedAt` and
   `expiresAt` (120 days at most), and the name, SHA-256 and size of each file. A field the app doesn't know refuses it.
2. `manifest.sig`: the key's id (the first 16 hex of the SHA-256 of its public key), a dot, and the ECDSA P-256 / SHA-256 signature
   of `Pickroute data\n` followed by the manifest's bytes. The public keys are in the exe ([`DataKey.cs`](../src/Core/DataKey.cs)):
   a key of its own, not the release key and not the project config's. A revision signed with a key the app doesn't carry is refused.
3. The files the manifest lists, each read up to its size and checked against its SHA-256.

The app refuses a revision with a bad signature, a bad hash or size, an unknown key, an unknown field, a value outside its limits,
another schema, a version outside min..max, a date in the future, an expiry passed, or a number lower than the newest it took
(anti-rollback, kept even after Reset to built-in data). Each refusal goes in the Log, and nothing changes.

## On your PC

- Once a day at most, and when you press Check now, only with Check for updates and Data updates on (Settings > Updates).
  Only `GET`s of those files, with the app's constant User-Agent and no cookies: nothing about you goes with them.
- The revision in force is kept in `%ProgramData%\Pickroute\data-updates`, a folder only admins can change, written to a new file
  and then swapped in (a power cut leaves the old one or the new one). It is checked again at every start; if it no longer checks
  out, or has expired, the app uses the data it came with.
- A revision never applies during a match: it waits for the match to end. The same for one that expires.
- One Log line for each revision applied, for example
  `Data revision 4 (published 2026-12-10, signature verified, key 1a2b3c4d5e6f7a8b): Automations turned off; settings: server-ask-seconds 45. Applied.`
- Settings > Updates > Data updates shows the revision in use, when it was last checked, View history, Check now, Reset to built-in
  data, and the switch to turn them off.

## For the maintainer

The private key never goes in the repository, on GitHub, in Cloudflare or in the tests (the tests make their own keys and throw them away).

**Once: make the key.** In PowerShell or cmd (Git Bash would show the passphrase):

```powershell
node tools/data-key.mjs new
```

It asks for a passphrase (12 characters or more), writes the private key, encrypted, to `pickroute-data-key.pem` in your home folder
(or `--out <file>`, never inside the repository), and the public key to `src/Core/DataKey.cs`. Keep a copy of the `.pem` offline.
Commit `DataKey.cs`: copies take data updates from the release that carries it. To change keys later, `new --add` adds the next key
next to the current one (two at most); take the old one out a release after.

**Each revision:**

1. Edit `data/flags.json`, `data/params.json`, `data/lists.json` (what is not in a file stays as the app came).
2. `node tools/data-key.mjs check`: the app's rules, with no key.
3. `node tools/data-key.mjs sign --note "What changes, in one line"` (options: `--days 90`, `--min 1.2.1`, `--max 1.2.99`,
   `--key <file>`). It asks for the passphrase and writes `site/data/v1/` and a line in `site/data/HISTORY.md`.
4. `node tools/data-key.mjs show` to read it back, then commit `site/data/` and push it to `main`. GitHub Pages publishes it and the
   copies read it within a day.

A revision expires (90 days by default): sign a new one before then, even with nothing changed, or the copies go back to their
built-in data. To take something back, sign a newer revision without it: an older revision is never taken again.
