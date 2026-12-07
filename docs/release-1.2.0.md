## Pickroute 1.2.0

A Network test that says whether you can play, Automations, Crosshairs, Discord, Steam cleanup, weekly drops on Accounts, backups, share links, a notifications bell, a new installer and the app in Polish and German. It also brings everything from the 1.1.2 fixes, which didn't come out on their own. Nothing to do when you update: your settings, servers, regions, accounts and presets carry over, and the app moves itself to its new folder at the first start.

<img src="https://raw.githubusercontent.com/Sepd0x/pickroute/v1.2.0/docs/assets/shots/network-test.png" alt="Pickroute 1.2.0 Network test: Playable with issues, what to do first, and the phone against home under load" width="49%"> <img src="https://raw.githubusercontent.com/Sepd0x/pickroute/v1.2.0/docs/assets/shots/crosshairs.png" alt="Pickroute 1.2.0 Crosshairs: CS2 crosshair codes kept by name, each with a preview and Apply" width="49%">

### New pages
- **Network test** (Network group): one button checks the phone, the route, DNS, Steam and the Valve relays in about 3 seconds and says first whether you can play (Good, Playable with issues or Broken), what changed since the last run and what to do, each step with a button to where you fix it. Test under load shows how much the ping grows while the line is busy, through the phone and at home. A CS2 max ping line checks that CS2's Max Acceptable Matchmaking Ping fits the regions you turned off. On Connection, Run diagnosis opens it.
- **Automations** (Automation group): what the app does by itself when something happens in CS2, in one place, each told in one sentence with when it last ran and why. Three ready-made ones, all off from the start: new IP and rejoin when a server bans you, a warning and closer regions when the phone's ping stays high, and Idle when you close CS2. Edit any of them, or make your own with New automation: what starts it, conditions (time of day, days, the Steam account) and up to 5 steps in order. Test shows what one would do now and changes nothing; What happened tells every real run in plain sentences. None of them turns protection off or changes your IP in the middle of a match, a step that cuts the connection asks you once, and limits keep them from running in loops.
- **Crosshairs** (CS2 group): keep your crosshairs by name and put one on any of your accounts in one go, with a backup first and Undo last sync. Old CSGO codes are turned into CS2 ones.
- **Discord** (new Integrations group): show on your Discord profile that you play CS2, written your way, with a preview. Off from the start. Your IP, carrier, region and Steam accounts never go to Discord, and the map and the server only when you turn them on.
- **Steam cleanup** (Steam group): measures Steam's cache, logs and crash dumps and sends what you tick to the Recycle Bin. Your games, saves, settings and screenshots are never touched.
- **Idle** and **Achievements** (Steam group): hidden until you turn them on in Settings > Modules. Idle counts hours in games while you do something else, and waits for your OK on a game bought less than 14 days ago (Steam's refund time). Achievements shows a game's achievements with dates, and changes only what you tick, with History and Undo. CS2's are never changed.

### Easier to find your way
- The sidebar groups its pages (Network, Steam, CS2) and Pinned on top keeps the ones you use most. On a wide window it is a list with names; on a smaller one it keeps the tiles.
- **Search** in the top bar (Ctrl+K) finds a page, a Quick action or a setting.
- **Notifications:** a bell in the top bar keeps what the app told you for 14 days, so a message that faded while you were away is still there.
- Settings shows one section at a time, and each page's own settings are in its Page settings panel, on the page.
- Connection shows the four modes as cards, each with one line on what it means, and Leak protection has its own card. Click the big IP to copy it.
- **Quick actions** in the top bar: Next account, Change IP & rejoin and Change IP, each with its key and the steps a click runs. The names are now the same everywhere.
- After an update, **What's new** lists the version's new things once, each with a button that opens it.
- Right-click the taskbar icon for Change IP, Next account and your last 5 accounts. Stream Deck and AutoHotkey can run change-ip, next-account, account "name" and protect on/off (README > Streamers).

### Accounts and Steam
- **Weekly drops:** a line on Accounts says how many accounts you marked this week and when CS2's weekly drop resets (about Wednesday 01:00 UTC; Valve doesn't publish the time). Mark an account with the gift, get a weekly reminder, filter the list and see the last 8 weeks. The app can't check Steam, so it says "marked", never "claimed".
- Accounts, Profiles and Idle stay quick with many accounts: with 1 000 accounts, Accounts opens in about a tenth of a second instead of about 5. From 8 accounts the page shows rows by itself.
- Accounts says how many accounts Steam no longer has on this PC, and Clean up… deletes what the app kept for them, only when you say yes.

### Share and back up
- **Share a regions preset or a crosshair** with a link. The link opens a page on the Pickroute site that shows what it holds, read in your browser, so the code never reaches a server. Importing shows what changes before anything is saved, and nothing is applied on its own.
- **Share result:** a picture of the Network test or of a new IP getting into a server that blocked the old one, to paste in Discord or Reddit. It never has your IP, carrier, network name, accounts or the server.
- **Backup and restore** (Settings > Maintenance): your settings, servers, player flags, presets, account notes and tags, configs and crosshairs in one ZIP, never Steam credentials or API keys. Restore checks the whole file first, keeps what you have as a recovery copy, and never turns protection down. Back up automatically keeps the last 5 weekly backups.

### CS2 and the phone
- **CS2 tells the app about your match** through CS2's own Game State Integration (Valve's official file, nothing reads CS2's memory), on this PC only. Discord's {map} works on Valve's servers too, games idling stop when a match starts, and the Log says when a match starts and ends. Settings > Steam and CS2 turns it off.
- When Game only keeps CS2 away from a server that isn't on your list, Connection says so, with Add to my servers.
- Phone setup helps where phones fail most: a greyed-out USB tethering switch, the missing RNDIS driver, an iPhone after Don't Trust. A phone that drops off ADB with the cable still in is restarted once by itself.
- When the phone's IP stops answering the app's check, servers and CS2 are blocked until it answers again. With an iPhone, or an Android without USB debugging, the phone's IP is checked every 5 seconds instead of every 15 while CS2 is open.
- Closing the app with protection kept, with CS2 closed, now blocks your servers and CS2's game traffic until you open the app again, because nothing watches the phone while the app is closed.
- Kicks and bans are seen on a Steam account that is new on this PC too, and the app says when CS2 opened without its console log. Only CS2's own disconnect lines count as a ban, so a chat message or a player's name can no longer make the app think you were banned.

### Install and updates
- **Installing is a few short steps:** language, the features you want, the setup options and the place, with a summary before Install. Installing over a copy you have only asks to confirm.
- The app is now called Pickroute on your PC too: `C:\Program Files\Pickroute`, with its admin-only files in `C:\ProgramData\Pickroute`. An installed copy moves there by itself with your settings, accounts and saved Steam sign-ins, and puts everything back if something can't move.
- The app runs on .NET 10, supported by Microsoft until November 2028. Nothing to install; the download is about 4.5 MB smaller and the window opens about a second sooner.
- Pickroute uses less of your PC while it waits next to CS2: about a third of the processor time with the window open, and about 9 MB of memory in the notification area instead of 170 MB.
- **When the app closes by itself,** the next start shows the report with Send and Don't send. Your Windows user, accounts, Steam names, IPs and IDs are taken out before you see it, and nothing is sent unless you press Send.
- **Project config:** if a part of the app breaks (say a Steam change makes Idle risky), the project can turn that part off and show a notice without waiting for an update. It can only turn off parts of a fixed list, never turns anything on, never touches protection, the firewall or the routes, and never runs code. README > Is it safe? explains it.

### Languages
- **Polski and Deutsch:** picked by themselves on a Polish or German Windows, or in Settings > General > Language.

### Privacy
- The data folder (`SRT_Dados`, with the log and your settings) can now only be read by admins, SYSTEM and your own Windows account.
- With Hide usernames on, Wi-Fi and hotspot names, your local IP, SteamIDs and server addresses are hidden too, and Discord stops showing the server, the map and the time.
- Our stats server keeps the hour a report came in, never the exact time. Feature ideas and votes are kept with the day only, and their buttons are no longer counted in the usage stats. [docs/TELEMETRY.md](https://github.com/Sepd0x/pickroute/blob/main/docs/TELEMETRY.md) lists every field.
- While the app is open it tells our server every 30 minutes, with only the channel (stable or test), so we can count how many apps are open at a time. Either update switch turns it off.
- With the usage stats on, the short signal of what is on goes out every 15 minutes instead of every 5.
- Settings > About answers "is it safe?" in one place, with Check this file and Undo system changes.

### Fixed
- A new Steam account gets your CS2 config again when it shows up while CS2 is open.
- The Log no longer says "CS2 closed with error 0x00000103" every 5 seconds while CS2 is still open.
- Switching Steam accounts no longer closes the Steam and CS2 of another Windows user on the same PC.
- Turn protection off removes the app's routes again after Windows set its clock in the same session.
- A phone that keeps dropping gives one notification that counts the drops instead of one for each. In the notification area the app sends at most 6 Windows notifications an hour.
- Files the app changes in Steam's folders keep their owner and permissions, so CS2 can still save its config.
- Settings > Delete my stats works again on a copy that has sent stats for a while.
- The full list, with many more fixes, is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- The Download buttons and links now point at this version, not at whatever GitHub marks Latest. To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.
