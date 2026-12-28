## Pickroute 1.2.6

Pickroute can now update by itself, if you want it to, and many fixes for updates, protection, joins, automations and configs. Nothing to do when you update: your settings, servers, regions, accounts and presets carry over.

### New
- **Automatic updates, if you pick them.** Choose between Install updates automatically and Ask me first when you install the app, in Settings > Updates, or when the app asks once after this update. If you don't choose, nothing changes. It installs only stable versions, 24 hours after they come out, with the signature and SHA-256 checked, and only when no game is open and you aren't using the app. It never downloads through the phone Pickroute uses, or on a connection Windows marks as metered. While protection is on, it waits for your click on Update.

### Fixed
- **Updating with protection on.** Steam, and the rest of the PC in Whole PC, stay on the phone while the new version checks the phone's IP. Before, they went out through your home network for a moment. If the phone doesn't answer in 2 minutes, they go back to it. Your servers and CS2 were blocked during that check, and still are.
- **Updating when Windows blocks the new version.** Smart App Control can block a new exe it doesn't know yet. The app you have open now keeps working, says so in one short message, and tries again by itself later, only while nothing is going on. It does this for a version you clicked Update for and, with automatic updates, for the new stable one.
- **Closing the app during an update** asks first, instead of losing the download. A new version found while the app is hidden now comes as a Windows notification.
- **Joins do what you last said.** Cancel, another server, closing CS2 or the PC going to sleep stops a join or a wait for a slot. Before, the app could still take you to a server minutes later.
- **Automations say what really happened.** "Joined" now means CS2 is on the new server. A step no longer takes you out of a server or a Valve match you went to yourself in the meantime.
- **After a crash or a "No Steam logon" kick,** the message has a Restart Steam and rejoin button. The app no longer says that another server is fine right after a crash, because it wasn't always so.
- **Steam stays on the phone after Change IP,** instead of reconnecting through your home network.
- **Two phones plugged in:** Change IP no longer acts on the one that is only charging.
- **Configs: a copy cut short no longer makes that account the source for the others.** If the app or the PC closed in the middle of a copy, the account left with only part of a config could be copied to all the others. The app now remembers that account and doesn't copy from it by itself until it gets a whole copy or you use Copy. Not covered yet: an account the cut sync hadn't reached, if you then change something on it in CS2, and a backup made in the middle of it.
- **Security.** Files the app writes or removes as admin, like shortcuts and CS2's Game State Integration file, can no longer be sent to another folder.
- The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

### Known issue
- **Crosshairs page after an update that stopped halfway.** In rare cases, something stops an update right as it finishes, and the app stays open and tells you so. Until you quit Pickroute and open it again, the Crosshairs page can show an error, and so can other pages you hadn't opened yet. A normal update isn't affected.

### If you are on 1.2.5 or older
These versions don't have the fix for a blocked update yet. If Windows blocks 1.2.6 while you update, restart the app and try Update again later. The copy on the website is the same file, so Windows may block it too.

**Betas up to beta.14** say "This release has no CS2IPChanger.exe" and open this page. Download `Pickroute.exe` below and run it; [docs/SETUP.md](https://github.com/Sepd0x/pickroute/blob/main/docs/SETUP.md) says how to keep your settings.

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.

VirusTotal: flagged by [0 of 70 engines](https://www.virustotal.com/gui/file/c8fba629d19b04043eb0a4ed948a98bede614a9382f228cf58bc15f9ce415b0c/detection).
