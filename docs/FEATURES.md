# Pickroute: every feature in detail

The short version is in the [README](../README.md#features). This page has the details of each feature, grouped by the page of the app where you find it.

- [Protection](#protection)
- [Change IP](#change-ip)
- [Servers](#servers)
- [Accounts](#accounts)
- [Regions](#regions)
- [CS2 config manager](#cs2-config-manager)
- [Profiles](#profiles)
- [New in 1.2.0](#new-in-120)
- [Everything else](#everything-else)

## Protection

<picture>
  <source srcset="assets/shots/connection.webp" type="image/webp">
  <img src="assets/shots/connection.png" alt="The Connection page: protection status, the IP servers see next to your home IP, phone status and live checks" width="100%">
</picture>

**Game-only routing.** CS2, Steam and the servers on your list go through the phone. CS2's game traffic can only leave through the phone, so a community server that isn't on your list may not connect until you add it, and CS2's matchmaking needs Steam through the phone (on by default). Your browser and Discord stay on your home connection and don't eat your mobile data. Steam's downloads can use the phone, so pause the big ones while you play. You can send the whole PC through the phone instead: while the phone is connected, IPv4 and DNS go through it and IPv6 is blocked. If the phone drops, CS2 and your servers are blocked and the rest of the PC goes back to your home connection, so you don't lose the internet.

**No phone mode.** No phone with you? Pick "No phone: play on your home connection" under What goes through the phone. The kill switch is off and servers see your home IP, and the app says so in plain words. The only blocks left are servers that banned the IP you have now and the regions you turned off. Change IP is off. Accounts, Configs, Profiles and Regions keep working. Until a phone has been connected once on your PC, CS2 isn't locked, so trying the app without a phone never leaves CS2 unable to connect at home.

**Block if the phone drops.** The kill switch: a Windows Firewall rule blocks your listed servers on every adapter except the phone, and `cs2.exe`'s game traffic (UDP) can only use the phone connection. If the cable comes out, the game loses connection instead of falling back to your home IP. Dota 2 and Deadlock get the same lock while Steam goes through the phone (on by default) or the whole PC does. If the phone joins a Wi-Fi network, the app blocks your servers and CS2 once it sees it. With CS2 open that takes a few seconds: with USB debugging on it looks every 2 seconds, and without it, it compares the phone's IP with your home IP every 5 seconds. With CS2 closed it looks less often.

**Connection quality.** Every 30 seconds the app pings through the phone and shows ping, jitter and loss in Checks: Good, Fair or Weak. Weak means 150 ms or more, jitter of 40 ms or more, 2 of 8 pings lost, or a 3G/2G network, two measurements in a row. When it's weak the app warns you, and if Whole PC is on it drops to Game only so CS2 doesn't share the phone with your browser, Discord and downloads. It goes back to Whole PC once the connection is fine again and CS2 is closed, never mid-match. Turn off Fall back to Game only on a weak connection in Connection > Page settings > Mobile data to stop that.

**Live checks.** Windows Firewall, routes, the IP servers see next to your home IP, whether the phone is really on mobile data, and whether Steam uses the same connection as the game (otherwise servers kick you with "No Steam logon"), and where other apps go. There's a leak test too.

**Phone setup.** Under Phone: a list of steps (the phone tool, the USB cable and its driver, USB debugging, allowing this PC, tethering, the phone's Wi-Fi, where other apps go) that check themselves every 2 seconds, green when done and red when next. Where the app can do the step, it has a button.

**Turn on protection.** Protection starts off each time the app opens: CS2 and servers use your home connection, and the app still checks the phone. Turn on protection (on the Connection page or in the icon's menu) puts the block, the routes and the CS2 lock in place, and it stays on until you turn it off. Connection > Page settings > Protection > Turn on protection when the app starts does it by itself. An update made with protection on keeps it on, and so does a start with CS2 still open and the block of the last run in place.

## Change IP

**Change IP.** Turns mobile data (or airplane mode) off and on over ADB to get you a new IP. Old IPs stay in a list so you can see they really changed. With CGNAT the carrier sometimes gives the same IP back, so the app tries again (3 tries by default, up to 10). With "Keep changing until the connection is good", a new IP that's too jittery is changed again with airplane mode, so the phone looks for another cell (not on the hotspot).

**Change IP & rejoin.** When a server kicks or bans you, the app plays a sound and offers to get a new IP and join the last server again (only once protection is confirmed). After a ban it also logs into the next account that server hasn't banned, because the ban is on the IP and the account. <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F10</kbd> does it from inside the game (you can pick another key in Settings > Hotkeys and sounds). When Steam or VAC refuses the account instead, the app says so and doesn't offer a new IP, because it wouldn't help.

**Kick, ban or something else.** CS2 only gets a reason code from the server, so the app reads that code and what the server said in the half minute before (ban plugins like CS2-SimpleAdmin say the length, VPN blockers say "VPN/Proxy detected"). A ban, with its length if the server said it (the ban mark on that account ends with it), and a VPN or proxy block offer Next account. A kick (AFK, vote, admin) offers a plain rejoin with the same account and IP. A full server, a reserved slot, a timeout or a lost connection say what happened and offer nothing. A map change or leaving yourself say nothing. On Valve's matchmaking servers nothing is shown or counted.

**New range check.** Tells you if the new IP is in a new /16 or the same one as before, because some admins ban the whole range. Settings > Keep changing until the IP is in a new range uses Change IP's tries to look for one.

## Servers

<picture>
  <source srcset="assets/shots/servers.webp" type="image/webp">
  <img src="assets/shots/servers.png" alt="The Servers page: your server list with name, map, players and ping, and the players on one server" width="100%">
</picture>

**Server list.** Paste `IP:port`, `connect IP:port` or `steam://connect/...` links. You see name, map, players and ping (measured through the phone), and join with one click. On a full server the app can wait for a slot and join when one opens. Local network addresses (your router, `192.168.x.x`, `10.x.x.x`) are refused.

**Players.** Click the player count to see who is on a server. Some communities hide the list, and the app shows "hidden" there.

**Player flags.** Flag a player as Staff or with your own label and color, by name or by Steam profile link so the flag follows name changes. Servers only share names, so a flag without a profile matches anyone with that name.

**Follow a player.** You get a sound and a notice with Join when a player you follow shows up on another server in your list. With Ask to join when a followed player moves (off by default), the app asks you right away while CS2 is open; it never joins without your OK.

**Server bans.** When CS2's console shows a ban, the account in use gets marked for that server and for the rest of the same community (the same tag in the name, or a community name you set with right-click > Set community name). Generic names like "Retakes" or "Mirage 24/7" don't count, and neither does a shared IP on its own. Joining there with it asks first.

## Accounts

<picture>
  <source srcset="assets/shots/accounts.webp" type="image/webp">
  <img src="assets/shots/accounts.png" alt="The Accounts page: saved Steam accounts with ban status and cooldowns" width="100%">
</picture>

**Account switcher.** Switches between the Steam accounts saved on your PC without typing passwords. **Next account** (the New IP + &lt;account&gt; button in the top bar or on Accounts, or <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F9</kbd>, even mid-game) tries to get you another IP, logs into the next account and joins the last server again; in Settings > Quick actions and keys > Next account you pick which of those steps it does. CS2 only opens once Steam is really on the new account; if Steam logs in to another one, the app tells you. A failed switch puts Steam's previous account back.

**Bans and cooldowns.** Each account shows its VAC, game and trade bans, and a countdown for the cooldown you set on it. Next account skips accounts on cooldown or with a ban mark on that server.

**In rotation.** Each account card has an In rotation checkbox. Untick it and Next account leaves that account out; it shows as Not in rotation.

**Passwords.** It uses the logins Steam already saved on your PC (the accounts where you ticked Remember me). To switch, it tells Steam which saved account to log into and restarts Steam. Switching never asks for your password or your Steam Guard codes.

## Regions

<picture>
  <source srcset="assets/shots/regions.webp" type="image/webp">
  <img src="assets/shots/regions.png" alt="The Regions page: every matchmaking region on a dial (the length of a spoke is its ping, the ring is your limit) and in a list by continent, and the ones turned off blocked for cs2.exe" width="100%">
</picture>

Pick where CS2 matchmaking (Premier, Competitive, Casual, Deathmatch, Wingman) can put you. Every region is on a dial: the length of a spoke is its ping, the ring is your ping limit, and the lit arc is where CS2 can play; the same regions are in a list by continent next to it, and the mouse on one lights the other. Dota 2 and Deadlock have the same page, each game with its own regions, and a preset keeps a selection under a name (it can be applied when CS2 starts). Each region shows its ping through the phone (your home connection in No phone mode), and you turn regions on or off, or use Only this region, Closest 3, your continent only (Europe only, North America only…, from your lowest ping or your home country), Allow all or Ping under X ms.

Turned-off regions are blocked with one Windows Firewall rule for `cs2.exe` only, on Valve's relay IPs only: Steam, friends and community servers aren't touched. The relay list comes from Valve and is saved for when you're offline, and the rule is rebuilt when Valve changes the list. Changes apply at once; CS2 re-measures the regions on its next start.

Regions don't depend on the phone or on protection: they stay off until you click Allow all, and `--restore` removes the rule too. Blocking too much means long queues or no match.

## CS2 config manager

<picture>
  <source srcset="assets/shots/configs.webp" type="image/webp">
  <img src="assets/shots/configs.png" alt="The Configs page: sync mode, the accounts with their crosshair, copy, compare, snapshots and backups" width="100%">
</picture>

CS2 keeps each account's settings in `Steam\userdata\<id>\730\local\cfg`: binds in `cs2_user_keys_0_slot0.vcfg`, the crosshair and game settings in `cs2_user_convars_0_slot0.vcfg`, video in `cs2_video.txt`, and HUD, radar and audio in `cs2_machine_convars.vcfg`. The Configs page copies those files between your accounts.

- **Sync modes.** Off (the default), From a main account, From the previous account, or From the account changed last (when CS2 closes, the account you changed last copies its config to the others). Right-click an account > Use as main config is the quick way in.
- **When.** When a new account shows up on the PC, and right before the app logs in (Log in, Next account) or opens CS2 for a join. Sync now does it by hand. Turn Sync off on an account and the sync never touches it.
- **Video stays this PC's.** Copying Video copies the resolution and the graphics settings, but each account keeps this PC's refresh rate and monitor, so a 144 Hz screen doesn't end up at 60 Hz.
- **Crosshair only.** Crosshair and Game settings are separate: you can copy just the crosshair and keep each account's sensitivity, or the other way round.
- **Never with CS2 open.** CS2 saves its config when it closes and would undo the copy, so the copy waits and goes in when CS2 closes.
- **Steam Cloud.** Binds and game settings are also kept in Steam Cloud. The app writes the cloud copy too, the same way CS2 does when it saves, so Steam uploads the new one on the next launch. If an account was played on another PC since, Steam may bring that version back, or ask which one to keep. If your settings keep going back, turn off Steam Cloud for CS2 (CS2 > Properties > General).
- **Backups.** Before it changes an account, the app saves that account's files in `SRT_Dados\configs\backups` (the 20 newest per account, plus the oldest one for good, marked Original). Undo last sync puts back what the last sync changed. An account you changed in game since stays as it is, so you don't lose that change, and its backup is under Backups. Any backup can be restored on its own.
- **Snapshots.** Save an account's config under a name, copy it to any accounts later, or export it as a `.zip` to use on another PC. The `.zip` has only the config files and the name, never the account. Video settings from a PC with another graphics card may be redetected by CS2.
- **Compare.** Pick two accounts or snapshots to see the settings that differ, in words where the app knows them (sensitivity, crosshair, resolution, viewmodel, binds), and a preview of each crosshair.

Nothing from your configs goes into Save bug report.

## Profiles

<picture>
  <source srcset="assets/shots/profiles.webp" type="image/webp">
  <img src="assets/shots/profiles.png" alt="The Profiles page in three steps: the look every picked account gets, the accounts and their sign-in, then review and apply" width="100%">
</picture>

The Profiles page changes how your Steam accounts look to others. Make a template (name, picture, real name, bio, country, privacy, custom URL), pick the accounts, check the preview and click Apply. The accounts are changed one after another with a pause between them, and each result is shown next to the account in plain words.

- **Preview**: pick an account under "Make the others look like" and every other account gets its name, picture, real name, bio and country. Right-click an account on Accounts > Copy look to… does the same.
- **Names with numbers**: `nightfall {n}` gives nightfall 1, nightfall 2… in the order of the list. `{name}` is the account's name now, so `{name} | NV` adds a tag. There is no `{login}`, on purpose: a login on a public profile is half of what someone needs to take the account. The app also refuses a name, bio or URL that would show any login saved on your PC.
- **Copy from an account** (the copy button next to the template) reads that account's look into the template. **From a Steam profile link** in the same menu takes any profile (`steamcommunity.com/id/…`, `/profiles/…` or a SteamID64), like an account you have on another PC: its public name, picture, real name, bio and country. What that profile keeps private stays as it is on each account.
- **Undo**: before the first change on an account, the app keeps a copy of its profile (name, details, privacy and picture) in `SRT_Dados/profiles/snapshots`, the original and the 5 newest per account. Right-click > Restore original puts it back; Undo the last change goes back one step.
- **New accounts**: tick "Use this template on new accounts" and an account that shows up later in Steam is offered that look (the app asks you to sign in to it once).
- **Clear name history** (next to Apply) also empties "previously known as". That one is permanent: Steam has no way back, and Restore can't bring them back either. It's off unless you tick it, and it unticks itself after every Apply.

Pictures are cropped square and saved again as a new JPG before they're used, so nothing from the original file (photo data like EXIF or GPS) reaches Steam.

**What it keeps on your PC.** All of it is in `SRT_Dados/profiles`: your templates (`templates.json`) and their pictures (`avatars`), the copies for undo (`snapshots`, one folder per account), the encrypted sign-ins (`sessions`) and the list of accounts it has already seen, so it knows when a new one shows up (`known.json`). Nothing of it leaves your PC except what you apply to Steam.

### What happens to my login

Changing a profile needs a Steam web session for that account, the same one your browser has on steamcommunity.com. When you click Sign in, the app signs in the way Steam's own login page does: you type the password (or scan a QR code with the Steam app and type nothing) and approve Steam Guard. The password goes straight from the box into Steam's encryption key for that sign-in and is wiped from memory right after. It is never saved, never written to the Log and never sent anywhere but Steam.

What the app keeps is Steam's sign-in token for that account, encrypted with Windows (DPAPI: only your Windows user can open it) in `SRT_Dados/profiles/sessions`, one file per account in a folder only Administrators and SYSTEM can open, so a program of yours without admin rights can't read it. It's never in the Log, in Save bug report or in the usage stats. Steam lists the sign-in under Steam > Settings > Security > Authorized devices as "Pickroute", where you can end it at any time, and Sign out (per account) or Sign out of all deletes the files.

For this the app only talks to Steam (steamcommunity.com, login.steampowered.com, api.steampowered.com and Steam's picture servers), over HTTPS. Signing in is off in the recording build, and the Profiles page there hides names and pictures like the Accounts page.

## New in 1.2.0

### Network test

<picture>
  <source srcset="assets/shots/network-test.webp" type="image/webp">
  <img src="assets/shots/network-test.png" alt="Pickroute Network test: Playable with issues, what to do first, the evidence, earlier runs, and the phone against home under load" width="100%">
</picture>

In the Network group. One button checks the phone, the route, DNS, Steam and Valve's relays in about 3 seconds and says first whether you can play: Good, Playable with issues or Broken. Then what changed since the last run and what to do, each step with a button to where you fix it. Test under load shows how much the ping grows while the line is busy, through the phone and at home. A CS2 max ping line checks that CS2's Max Acceptable Matchmaking Ping fits the regions you turned off. On Connection, Run diagnosis opens it. It works without a phone, on your home connection. Share result makes a picture to paste in Discord or Reddit, without your IP, carrier, network name, accounts or the server.

### Crosshairs

<picture>
  <source srcset="assets/shots/crosshairs.webp" type="image/webp">
  <img src="assets/shots/crosshairs.png" alt="Pickroute Crosshairs: six crosshairs kept by name, each with a preview, its length, gap, thickness and color, its CS code and Apply" width="100%">
</picture>

In the CS2 group. Keep your crosshairs by name and put one on any of your accounts in one go, with a backup first and Undo last sync. Old CSGO- codes are turned into today's CS codes. Share a crosshair with a link.

### Automations

In the Automation group: what the app does by itself when something happens in CS2, each told in one sentence with when it last ran and why. Three ready-made ones, all off from the start: new IP and rejoin when a server bans you, a warning and closer regions when the phone's ping stays high, and Idle when you close CS2. Edit any of them, or make your own with New automation: what starts it, conditions (time of day, days, the Steam account) and up to 5 steps. Test shows what one would do now and changes nothing; What happened tells every real run. None of them turns protection off or changes your IP in the middle of a match, a step that cuts the connection asks you once, and limits keep them from running in loops. Ones that change your IP or log in to another account can ask you on screen each time (Ask me each time, in Edit).

**On your community server.** More things can start one: a player you flagged joins your server (pick the labels, like Staff), your server has few players, a map loads, a player you follow is on another server, or the kicks you pick (a ban or VPN block, any kick, AFK, or a full server). More steps: Next server of a chain (servers from your Servers list in your order, never one that banned this account, the one you just left or one with a flagged player), Close CS2, Wait for them to leave, Wait for a free slot and join, and Join that server. Conditions can read the server's last answer: players, free slots, the map and flagged players. Six ready-made ones to start from, all off, like Staff joins my server, Kicked for being AFK: join again and Server full: wait for a slot, or else the next server of my chain. The app knows who is on your server from the names the server shares (every 30 seconds, only while one of these is on), and from public Steam profiles for flags with a profile link. They never run on Valve's servers, never read CS2's memory or send it keys, add no firewall rules, leave a server only by closing CS2, and move you at most 4 times in 10 minutes. Each community has its own rules about this.

### Player flags and Regions

**Player flags** (Servers > Page settings) do much more. Right-click a flag, or a flagged player on a server, to copy their SteamID64 or profile link or open their Steam profile (for flags with a profile link). Write a note on any player: it shows under the flag and the search finds it. Each flag shows when it was added, the server it was flagged on and the last server of your list where it was seen, and when, on your PC only. Sort and filter the list, select several to relabel or remove them, Undo a removal, and export or import your flags: an import checks every flag, says how many are new, already there or damaged, and adds nothing until you say yes.

**Regions checks where your Valve matches went.** When CS2 joins an official match, the Log says the city of the match server (read from CS2's console log, which the app turns on in CS2's launch options). When that log isn't enough to tell, it says so instead of guessing. With regions turned off, you get a warning if a match landed in one of them through a relay you left on, with the Max Acceptable Matchmaking Ping to set, or if CS2 used a relay of a region you turned off.

### Discord, Steam cleanup, Idle and Achievements

**Discord** (Integrations group, off from the start): show on your Discord profile that you play CS2, written your way, with a preview. Your IP, carrier, region and Steam accounts never go to Discord, and the map and the server only when you turn them on.

**Steam cleanup** (Steam group): measures Steam's cache, logs and crash dumps and sends what you tick to the Recycle Bin. Your games, saves, settings and screenshots are never touched.

<picture>
  <source srcset="assets/shots/idle.webp" type="image/webp">
  <img src="assets/shots/idle.png" alt="Pickroute Idle: four Steam games counting hours through the Steam already open, a game bought 2 days ago waiting for an OK, and the library" width="100%">
</picture>

**Idle** and **Achievements** (Steam group) are hidden until you turn them on in Settings > Modules. Idle counts hours in games while you do something else, through the Steam already open, with no password, and waits for your OK on a game bought less than 14 days ago (Steam's refund time). Achievements shows a game's achievements with dates and changes only what you tick, with History and Undo. CS2's are never changed. Don't use it on multiplayer games.

### Accounts, sharing and backups

**Weekly drops** on Accounts: how many accounts you marked this week and when CS2's weekly drop resets (about Wednesday 01:00 UTC; Valve doesn't publish the time). The app can't check Steam, so you mark each drop yourself and it says "marked as claimed", never that the drop was claimed.

**Share a regions preset or a crosshair** with a link that opens a page on the Pickroute site, read in your browser, so the code never reaches a server. Importing shows what changes before anything is saved.

**Accounts:** right-click an account for Copy profile link, or copy the links of every account the list shows, one per line. Copy look from a profile link… makes a Profiles template from any Steam profile's name, picture, real name, bio and country; nothing changes on Steam until you click Apply.

**Backup and restore** (Settings > Maintenance): settings, servers, player flags, presets, account notes and tags, configs and crosshairs in one ZIP, never Steam credentials or API keys.

## Everything else

**Clear feedback.** Every command plays a short sound when it's taken and another when it's done or failed, and the top bar shows what it's doing. You hear it in game too. The sounds can be turned off.

**Open with CS2.** Programs you pick, like Discord, Spotify or a stats tracker, open when the app opens CS2. They start as you, never with the app's admin rights. A program that needs admin gets an As admin switch: Windows asks first (UAC).

**Stream friendly.** Hide usernames keeps usernames off screen, also in the Log, and your home IP stays masked in the app. The Steam Web API key is hidden unless you click Show. While OBS Studio or Streamlabs is open, Hide usernames turns on by itself (Settings > Privacy).

**In the background.** An icon next to the clock shows the protection state when you point at it; click it to open the app, right-click it for Turn protection on or off, Next account, Change IP, Regions and Quit. While the window is hidden, the app's notices come as Windows notifications. In Settings > General, all off until you turn them on:
- **Close to the notification area**: the X hides the window and the app keeps running next to the clock, with protection on or off as it was.
- **Start with Windows**: a scheduled task named "Pickroute" opens the app in the notification area when you sign in, with its admin rights and without a UAC prompt each time. The task runs as the SYSTEM account and only starts the app in your session, without the variables of your Windows account that can load code into a .NET program (CORECLR_PROFILER, DOTNET_* and the like), so a program without admin rights can't use it to run as admin. Like any start, protection is off until you turn it on, unless Connection > Page settings > Protection > Turn on protection when the app starts is ticked. Only the copy in `C:\Program Files\Pickroute` can do this.
- **Monthly data plan** (Connection > Page settings > Mobile data): the Phone box on Connection counts what went through the phone's adapter since the app opened and this month, and the app warns at 80% of the plan you put in and again at 100%, once each month of your plan (Plan renews on day sets the day it starts again), with a button that opens the box. While CS2 is open the warning waits until it closes. It counts everything on that adapter, not only CS2, and your carrier's count can differ a little.

**Remove Pickroute.** In Settings > Maintenance, or Uninstall in Windows Settings > Installed apps (the installed copy is listed there). Removes every rule and route the app made (the region block too), the Start with Windows task, `C:\ProgramData\Pickroute` and the app itself, and stops the phone tool. You pick: keep `SRT_Dados` (settings and accounts, so installing again brings them back) or delete it too. Files the app still uses go a few seconds after it closes; only a file Windows still holds waits for the next restart.

**CS2 friend code.** Each account's menu on Accounts can copy its CS2 friend code, for Friends > Add a friend in CS2.

**Updates.** About once a day it checks for a new version. It only installs it if the exe matches the SHA-256 from the release and that `.sha256` file is signed with the project's own key, which is kept off GitHub. Before downloading it tells you the size, and warns you when the download would go through the phone's mobile data. You can turn this off. It offers the stable versions: fixes and improvements come out as stable versions right away. Only new features that need trying first can come out earlier as a test version (a pre-release on GitHub), which you only get with Settings > Updates > Get test versions on. You choose how it installs, in the install or in Settings > Updates. With Ask me first it says a new version is there, and nothing installs until you click Update. With Install updates automatically it installs stable versions by itself, 24 hours after they come out, when protection is off, no game is open, nothing is in full screen and you aren't using the app (its window wasn't in front in the last 8 minutes); it doesn't download through the phone the app uses, or on a connection Windows marks as metered. With protection on it waits for your click on Update. If Windows (Smart App Control) blocks the version you clicked Update for, the app tries that same one again by itself later (every 12 hours at most, for up to 7 days), and installs it only when protection is off, no game is open, nothing is in full screen and nothing is going on. The install asks whether to check for updates, on unless you turn it off.

**Save bug report.** On the Log page. It saves a .zip on your Desktop for an issue, with your current and last home IP, API key, logins, Steam and player names, SteamIDs, Wi-Fi names, emails and your Windows user hidden. Details in [If something goes wrong](SETUP.md#if-something-goes-wrong).

**Report a problem.** On the Log page. A form in the app: pick Problem or Idea, write what happened, and leave Attach diagnostic files ticked to add the same .zip as Save bug report. Review report shows what will go (Show technical details lists every field and file), with View diagnostic files to look inside; only Send report sends it, to the developer alone, with usage stats on or off. No GitHub account needed (Use GitHub instead is there too). From 1.2.4 the developer can answer: the reply, and the version that fixed it, show on a card at the top of the Log, and you can answer back. Leaving an e-mail or a Discord name is optional. What is sent and kept: [TELEMETRY.md](TELEMETRY.md#report-a-problem).
