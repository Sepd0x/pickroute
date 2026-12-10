## Pickroute 1.2.2

One fix: a new install works again.

### Fixed
- **A new install no longer stops at "the choices couldn't be saved".** In 1.2.0 and 1.2.1, installing Pickroute on a PC that never had it copied the app to its folder and then failed to save what you picked in the steps, so the install ended with an error. Updates were not affected. If this happened to you, download 1.2.2 and run it: the install finishes and Pickroute opens with your choices.

Nothing to do when you update from 1.2.1 or older: your settings, servers, regions, accounts and presets carry over.

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.

VirusTotal: flagged by [0 of 69 engines](https://www.virustotal.com/gui/file/b3190f0d406988fcb479ff555f2ea58ea4e7ad60d3f965c6860b5080b0ac983a/detection).
