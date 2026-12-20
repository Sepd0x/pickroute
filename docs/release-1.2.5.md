## Pickroute 1.2.5

One fix after Steam's December update. Nothing to do when you update: your settings, servers, regions, accounts and presets carry over.

### Fixed
- **Idle and Achievements show all your games again.** Steam's December update moved the file the app reads your library from (`appcache/appinfo.vdf` became 256 files in `appcache/appinfo/`). Since then the lists only had the games already played on this PC. The app now reads the new files, and the old one on a Steam that hasn't updated yet.
- The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.

VirusTotal: flagged by [0 of 69 engines](https://www.virustotal.com/gui/file/184bf3c4a7ce27b8bafe1f33ce9a494449b1e13932ffb19dc9058ebeca23937e/detection).
