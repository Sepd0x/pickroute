## Pickroute 1.2.1

> **A new install of 1.2.1 fails at its last step ("the choices couldn't be saved"). Download [1.2.2](https://github.com/Sepd0x/pickroute/releases/tag/v1.2.2) instead.** Updates from older versions were not affected.

Fixes and small things after 1.2.0. Protection only shows green once Windows really blocks, automations you can make by asking your AI chat, three new automation triggers, Phone setup with three ways to connect, errors that say what to do, and Data updates. Nothing to do when you update: your settings, servers, regions, accounts and presets carry over.

### What's new
- **Protected means protected.** Connection only shows Protected after checking that Windows Firewall really blocks: its two services running, the Firewall on for the network you use, no work or school policy that ignores the app's rules, and the rules and routes read back. Before, a stopped Firewall service could leave it green while nothing was blocked. Now it says which check failed and what to do.
- **Kicks, bans and blocked regions in CS2.** The kick or ban notice names the server when it is in your list, and has Change IP & rejoin when that would get you back in. On Regions, a line says when your last Valve match was in a region you blocked, and the notice gives the ping to set in CS2.
- **Ask your AI chat for an automation.** Text for your AI, at the top of the Automations page, copies a guide with your servers, flag labels and region presets (never your accounts or players' names). Paste it into the chat, say what you want ("if an admin joins my server, switch server"), copy the answer and press Paste automation. Pickroute checks every part, shows what the automation will do and adds it only after your yes, turned off.
- **Three new automation triggers:** I lose the connection to my server, My server lags (the server's own ping, or the answers it loses) and A full server I watch has a slot (up to 6 servers). Next server of a chain can keep to the maps you write (de_mirage, de_*), and New automation has more to start from, like CS2 crashes: join my last server again.
- **Phone setup starts with three ways to connect:** Change IP & rejoin with one key (automatic control, recommended, Android only), USB tethering and Wi-Fi hotspot. With an iPhone plugged in, USB tethering is the recommended one. Google's phone tool (ADB, about 7 MB) now downloads only for automatic control, once your phone is plugged in and recognised. If your phone was already set up, nothing changes for you.
- **Errors say what to do next:** no mobile signal after Change IP, a failed update (this version keeps working), Join that couldn't open Steam, launch options and more. An error without a button of its own has Report a problem, with the error already written in and your home IP, account names and Windows user name hidden.
- **Data updates** (Settings > Updates): the app can get signed data it already knows how to read without a new version, like a new Valve relay city or phone maker, or a way to turn off a part that broke. They can't install software, run scripts or change the Pickroute executable. Each one is checked first, none applies during a match, and you can turn them off or go back to the built-in data.

### Security
- A relay list that isn't Valve's, or lines another program writes into CS2's console.log, can no longer make the app block your router, your DNS or your home network.
- A map name typed in the chat no longer counts as a map loading, so it can't start an automation that moves you to another server.
- Restoring a settings backup someone shared keeps this PC's hotkeys and update checks.
- The Log no longer keeps other players' names, countries or IPs from a server plugin's disconnect lines.

### Fixed
- **Update and the old folder:** when Windows is still checking the new version, Update waits a few seconds and tries again instead of showing an error. If Windows still doesn't let it start, the app says so in plain words, and your version keeps working. A copy in the old install folder no longer tries to move at every start, and the old folder can go to the Recycle Bin after one question. Remove everything no longer deletes files the open app still needs.
- Automations: a player you flagged joining your server is seen much sooner. One answer from your server is enough, and a join written in CS2's console counts at once. Before, staff who joined and banned within about a minute could be missed.
- Join anyway on a server that shows full now reaches CS2.
- While you play, a question no longer pulls the window over CS2. What opens last is on top, and keys go to it.
- Next account no longer picks the same account again and again when Steam won't log in to it.
- Idle: Stop all stops only the games idling. Achievements: a slow Steam no longer cuts a set of changes after the first part.
- The full list, with many more fixes, is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.

VirusTotal: flagged by [0 of 68 engines](https://www.virustotal.com/gui/file/37135ccef95d9d0e1187f4f7195541efea4b2edaa16692c07b99f13915a76ca5/detection).
