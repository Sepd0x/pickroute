## Pickroute 1.1.1

Fixes after 1.1.0: CS2's max ping explained from both sides, a faster app with many Steam accounts, usernames that stay hidden, and an update check that works again when GitHub's API is busy. Nothing to do when you update: your settings, regions, accounts and presets carry over.

### Regions
- **Max Acceptable Matchmaking Ping as a range.** CS2 rates a region you turned off through the relays you left on (a blocked London through an allowed Madrid) and can still play there if it is under that ping. The tip under the list now gives a range: at least your slowest region left on, and under the closest region you turned off as CS2 sees it. When the app can read CS2's own setting, it says whether it is right and warns you when it isn't. The app only reads CS2's files; you change the setting in CS2 or in the console.
- A preset or a shortcut (Only this region, Closest 3, your continent only, Ping under) whose cities all left Valve's list no longer turns on the cities Valve added since. Your regions stay as they are and the app asks you to pick again.
- After Ping under with every region under the limit, cities Valve adds later stay off, as with the other shortcuts (also Dota 2 and Deadlock).
- The notification area menu confirms only what was applied, and a Closest 3 still measuring no longer undoes a pick you made on the page meanwhile.

### Many accounts
- Accounts, Configs, Profiles and Settings no longer stall the window with many Steam accounts. With 40 accounts, Accounts went from 240 ms a visit to 4 ms on our test PC, Configs from 0.8 s to 60 ms. Files are read again only when they change, and the rest is read in the background.
- While Refresh goes through your accounts, logging in to another one in Steam moves "In use" to it right away.

### Privacy
- Hide usernames also hides the accounts you hid from the list, and an account with no Steam name no longer shows its username as its title.
- With Hide usernames on, an old home IP stays hidden in the Log after your home IP changes, and Save bug report leaves out every home IP seen since the app opened.
- Delete log files names a file it couldn't delete instead of saying they were all deleted. Delete my stats says when the new stats ID couldn't be saved, and nothing is sent until it is.
- Turning the usage stats off when settings.json couldn't be read at the start now says the choice holds only while the app is open.
- Usage stats (only when on): a click on a button is sent as that button instead of its height on the page, so the click map stays right with more accounts. Nothing else is sent; [docs/TELEMETRY.md](https://github.com/Sepd0x/pickroute/blob/main/docs/TELEMETRY.md) has the form.

### Updates
- **Settings > Maintenance > Check now** looks for a new version right away and says what it found.
- The update check works again when GitHub's API doesn't answer (since the project moved to github.com/Sepd0x/pickroute, the backup way never found the new version).
- Turning off Get test versions while a check runs no longer brings the test version back. A newer release still without its files no longer hides the newest one the app can install.

### Fixed
- Settings > Steam > Show says why the key stays hidden (Hide usernames, or OBS or Streamlabs open), and a key you just typed is no longer replaced by the old one.
- Open data folder and Get key say why when Windows couldn't open the folder or the browser.
- Settings > Mobile data > Warn me after shows the value the warning uses (0.04 GB showed as 0).
- Servers: a default port outside 1 to 65535 is shown and saved as the port the app uses.
- Connection: Cancel on the "Phone hotspot" question puts the adapter in use back in the list.
- Spanish, Brazilian Portuguese and Russian: the Steam Web API key was called a keyboard key.
- With CS2 open and no phone, the app looks for one every 10 s instead of every 2 s. With a phone, the 2 s check reads only its Wi-Fi.

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download: `gh attestation verify Pickroute.exe -R Sepd0x/pickroute`, or compare `Get-FileHash .\Pickroute.exe` with `Pickroute.exe.sha256`.

The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

VirusTotal: flagged by [0 of 66 engines](https://www.virustotal.com/gui/file/c46001d2a2476bb704094a7af757d58393440d15affcbf2e9953165d6742bd0c/detection).
