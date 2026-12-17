## Pickroute 1.2.4

Play in… on Regions, pro players' crosshairs, answers to what you report, and many fixes after 1.2.3. Nothing to do when you update: your settings, servers, regions, accounts and presets carry over.

### New
- **Play in… (Regions, CS2).** Pick a country, an area or a city and one click sets CS2 up for it: only that place stays on and CS2's own max ping is set so a neighbour reached through a relay is over it. A card says what it did and, after a match, where it was. Back puts everything as it was, also when CS2 is open (it applies when CS2 closes). Valve still decides where a match is hosted: CS2's max ping is a preference, and when no server fits it CS2 uses the closest official one.
- **Pro players' crosshairs.** Crosshairs has a Pro players tab with the crosshair and viewmodel 23 pros used in a recent match. Apply… puts them on the accounts you pick, with a backup first and Undo. New accounts can get one too (Configs > Sync > New accounts, off until you turn it on).
- **Answers to what you report.** What you send with Log > Report a problem can get an answer from the developer, on a card on the Log page. No e-mail needed.
- **Check the server every.** Automations that ask the server you are on (a flagged player joins, your server lags, few players) can now ask every 1 to 60 seconds. If a server stops answering that fast, the app goes back to 5 seconds for it for 10 minutes and says so in the Log.

### Fixed
- **Relay-only regions.** Paris and Guam are marked "relay only": CS2 has no servers there, so with only Paris on matches went to London, Frankfurt or Amsterdam. The max ping tip lists which places CS2's current max ping lets in.
- **The max ping button** sets CS2's Max Acceptable Matchmaking Ping to a value that keeps nearby blocked regions over it, on every account with a backup and Undo. It is a preference for CS2, not a block: blocking a region still blocks its relays as before.
- **A question no longer closes another.** A new account's Restart Steam?, the Profiles' New account, Update, Turn on protection now? and Phone hotspot now wait for a question already on screen instead of closing it and answering no for you.
- **Server automations** say why they stop when CS2 opens without its console log, in each CS2 session, and now ask at the pace they say (before, often half as often).
- **Configs.** A hidden account no longer gets your main account's config when you log in to it; a CS2 file left empty by a crash is no longer copied to your other accounts; "true"/"false" in CS2's files counts the same as "1"/"0".
- **Phone.** Change IP on the hotspot no longer turns on airplane mode, and a phone that refuses mobile data on the hotspot gets its own notice.
- **Updates** are seen sooner: when the app opens and the last check is 12 hours old or more, it checks again, and a check that fails at start is tried again later. Nothing installs until you click Update.
- **Installing over an older copy** no longer counts as a first start.
- The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.

VirusTotal: flagged by [0 of 69 engines](https://www.virustotal.com/gui/file/df94cc5a40db2daebfd8a8d85b6be2304482acbd5e621ba3f2684864a324414a/detection).
