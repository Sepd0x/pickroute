## Pickroute 1.2.3

Fixes after 1.2.2. Dota 2 and Deadlock get the same phone-only lock as CS2, the kill switch holds when Windows shuts down with a game open, the phone link is harder to fool, and accounts, automations and backups no longer close or change things they shouldn't. Nothing to do when you update: your settings, servers, regions, accounts and presets carry over.

### What changed
- **Dota 2 and Deadlock are protected like CS2.** While their traffic goes through the phone (Steam through the phone, the default, or Whole PC), they go offline if the phone disconnects instead of using your home network. Closing with Keep or shutting Windows down treats them like CS2. CS2 only through the phone covers them too.
- **Shutting down with a game open.** Signing out, shutting down or restarting Windows with CS2 open no longer leaves the kill switch letting the phone's local IP through: it blocks every connection until the app opens again.
- **Mobile data you can trust.** A USB-C Ethernet adapter or a second phone is no longer taken for your phone, an iPhone only charging no longer stands in for the Android that connects you, and a home IP measured long ago no longer makes the app say Protected. When the app can't tell, it says "Mobile data not confirmed".
- **Nothing closes Dota 2 or Deadlock without asking.** Switching account, Next account, restarting Steam, Steam cleanup and the rejoin after a ban ask first, as with CS2, and an automation never closes them.
- **Backups and config sync.** Undo last restore puts back what you had and never turns protection down mid-match. Undo last sync takes back every copy of that sync and leaves what you changed in game.
- **Automations.** Wait for a slot no longer pulls you out of a match you joined by yourself, Join waits for CS2's menu, and Test says when the app can't read your server.
- **Install.** When Windows (Smart App Control) refuses the new copy at first, the installer waits and tries again. Installing again after Remove with "Keep my settings and accounts" goes back to the disk that kept them.
- A new install also sends the anonymous update check signal (no ID) once, at its first start. Off with Settings > Updates > Count my daily update check.
- The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

Going back to 1.2.2 by hand? Turn protection off in 1.2.3 first: 1.2.2 doesn't know the Dota 2 and Deadlock rules.

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.

VirusTotal: flagged by [0 of 69 engines](https://www.virustotal.com/gui/file/a9b31440e3c5b88cf72d544e80f33526cf630ba291bb8850759864d94ab4d38c/detection).
