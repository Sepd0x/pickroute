<h1 align="center">
  <img src="docs/assets/icon.png" alt="" width="72" height="72"><br>
  Pickroute
</h1>

<p align="center">
  <a href="https://github.com/Sepd0x/pickroute/releases/latest"><img src="https://img.shields.io/github/v/release/Sepd0x/pickroute?label=stable&color=2b74c2" alt="Latest release"></a>
  <a href="https://github.com/Sepd0x/pickroute/releases"><img src="https://img.shields.io/github/downloads/Sepd0x/pickroute/total?label=downloads&color=2b74c2" alt="Total downloads"></a>
  <a href="#quick-start"><img src="https://img.shields.io/badge/Windows-10%20%7C%2011-2b74c2" alt="Windows 10 and 11"></a>
  <!--rel:vtbadge--><a href="https://www.virustotal.com/gui/file/b3190f0d406988fcb479ff555f2ea58ea4e7ad60d3f965c6860b5080b0ac983a/detection"><img src="https://img.shields.io/badge/VirusTotal-0%2F69-2b74c2" alt="VirusTotal: flagged by 0 of 69 engines"></a><!--/rel-->
  <a href="https://github.com/Sepd0x/pickroute/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/Sepd0x/pickroute/ci.yml?branch=main&label=build" alt="Build and tests"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-personal%20use-2b74c2" alt="License: free for personal use, all rights reserved"></a>
</p>

<p align="center">
  <b>CS2 server picker, and your phone's mobile data IP on community servers. Free, for Windows.</b><br>
  Pick your matchmaking regions with one firewall rule for cs2.exe, or play through your phone so servers see your carrier's IP, not your home IP.
</p>

<p align="center">
  <a href="https://github.com/Sepd0x/pickroute/releases/download/v1.2.2/Pickroute.exe">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/assets/download-button-dark.svg">
      <img src="docs/assets/download-button-light.svg" alt="Download for Windows" width="284" height="56">
    </picture>
  </a>
  <br>
  <sub><!--rel:line--><a href="https://github.com/Sepd0x/pickroute/releases/download/v1.2.2/Pickroute.exe">Pickroute.exe</a> · v1.2.2 · 61.7 MB · 10 Dec 2026 · <a href="https://github.com/Sepd0x/pickroute/releases/tag/v1.2.2">release notes and checksums</a><!--/rel--></sub>
  <br>
  <sub>Official downloads only here, on the website and on <a href="https://gamebanana.com/tools/25148">GameBanana</a>. <a href="#check-your-download">Check your download</a>.</sub>
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> &nbsp;·&nbsp; <a href="#is-it-safe">Is it safe?</a> &nbsp;·&nbsp; <a href="#where-it-is-in-the-code">In the code</a> &nbsp;·&nbsp; <a href="#faq">FAQ</a> &nbsp;·&nbsp; <a href="https://sepd0x.github.io/pickroute/">Website</a>
</p>

<p align="center">
  <picture>
    <source media="(max-width: 600px) and (prefers-reduced-motion: reduce)" srcset="docs/assets/demo-mobile.png">
    <source media="(max-width: 600px)" srcset="docs/assets/demo-mobile.gif">
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/assets/demo.png">
    <img src="docs/assets/demo.gif" alt="Pickroute, a CS2 server picker (one firewall rule for cs2.exe only, and CS2's console confirms where each match went) that also keeps your home IP private and gets a new IP through your phone. This demo: banned on a community server, on the IP and the Steam account. One click on Change IP & rejoin: the phone gets a new IP, the app logs in to the next account the server hasn't banned, and CS2 is back on the server. Your home IP never reaches the server." width="900">
  </picture>
</p>

It isn't a VPN: servers see an ordinary mobile connection, so it usually gets in on servers that block VPNs and datacenter IPs. It works with an Android phone or an iPhone. In the same app: a [CS2 server picker](https://sepd0x.github.io/pickroute/cs2-region-picker/) (matchmaking region picker, works without the phone), a [Steam account switcher](https://sepd0x.github.io/pickroute/steam-account-switcher/), a [CS2 config manager](https://sepd0x.github.io/pickroute/copy-cs2-config/) and a Steam profile editor.

## How it works

<picture>
  <source media="(max-width: 600px)" srcset="docs/assets/how-it-works-mobile.svg">
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/how-it-works-dark.svg">
  <img src="docs/assets/how-it-works-light.svg" alt="Your PC sends CS2 and Steam over the USB cable to the phone, which uses mobile data to reach the server. The server sees the carrier's IP. Your home router still carries the browser, Discord and downloads, but it is blocked for CS2 and your servers." width="100%">
</picture>

Only CS2, Steam and your servers go through the phone. The phone shares its mobile data with the PC over USB tethering, or its hotspot. The app sends CS2, Steam and the servers on your list through it, and blocks them on your home connection. Your browser, Discord and downloads stay at home and don't eat your mobile data.

So those servers only see the carrier's IP. Your home IP stays out of their logs and ban lists, and admins and their plugins never see it. It stays off screen when you stream, too. If the phone drops, Windows Firewall blocks CS2 instead of letting it fall back to your home connection. Other players never see your IP either way.

## IP banned?

1. **Banned.** A server bans your IP, your Steam account, or both. The app sees it in CS2's console.
2. **Change IP & rejoin.** Click it, or press <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F10</kbd> in game. The phone's mobile data goes off and on until the carrier hands you a new IP.
3. **Back in.** After a ban, the app logs into the next account that server hasn't banned and joins the server again. After a kick, it rejoins with the same account.

On an iPhone you get the new IP yourself, with Airplane Mode: only Android lets a PC do it.

> [!IMPORTANT]
> This is for a community server's own ban. A new IP doesn't change a VAC or game ban ([does CS2 IP ban?](https://sepd0x.github.io/pickroute/cs2-ip-ban/)).

<a id="what-it-does"></a>
## Features

Click a picture for the details of that page.

<p align="center">
  <a href="docs/FEATURES.md#protection"><picture><source srcset="docs/assets/shots/crop-protection.webp" type="image/webp"><img src="docs/assets/shots/crop-protection.png" alt="Pickroute, CS2 over your phone's mobile data. Protection: Turn off protection, and what goes through the phone: Game only, Whole PC while CS2 is open, or Whole PC always" width="408"></picture></a>
  <a href="docs/FEATURES.md#change-ip"><picture><source srcset="docs/assets/shots/crop-change-ip.webp" type="image/webp"><img src="docs/assets/shots/crop-change-ip.png" alt="Pickroute, a new IP on CS2 community servers. Change IP: Protected, the IP servers see, the route from this PC through the phone to the servers with your home IP hidden, and the Change IP and Change IP & rejoin buttons" width="408"></picture></a>
</p>

**Protection.** Game only or the whole PC. If the phone drops, a Windows Firewall rule blocks CS2 (the kill switch). Live checks, a leak test, connection quality every 30 seconds, and a No phone mode for days you play without the phone.

**Change IP.** Turns mobile data or Airplane Mode off and on over USB (with ADB, Android only) until the carrier hands you a new IP. It tells you when the new IP is outside the old range, for admins who ban a whole range, and it tells a kick from a ban.

<p align="center">
  <a href="docs/FEATURES.md#servers"><picture><source media="(max-width: 600px)" srcset="docs/assets/shots/crop-servers-mobile.webp" type="image/webp"><source srcset="docs/assets/shots/crop-servers.webp" type="image/webp"><img src="docs/assets/shots/crop-servers.png" alt="Pickroute, your CS2 community servers. Servers: an open server with all its players, a Staff and a Friend flag, the map, players and ping" width="838"></picture></a>
</p>

**Servers.** Paste `IP:port` or `steam://connect/` links: name, map, players and ping, measured through the phone. On a full server it waits for a free slot and joins you. Flag players and follow them.

<p align="center">
  <a href="docs/FEATURES.md#regions"><picture><source srcset="docs/assets/shots/crop-regions.webp" type="image/webp"><img src="docs/assets/shots/crop-regions.png" alt="Pickroute, the CS2 server picker. Regions: the European matchmaking regions, each with its ping through the phone" width="408"></picture></a>
  <a href="docs/FEATURES.md#cs2-config-manager"><picture><source srcset="docs/assets/shots/crop-configs.webp" type="image/webp"><img src="docs/assets/shots/crop-configs.png" alt="Pickroute, copy CS2 settings between accounts. Configs: the accounts with their crosshairs, the settings of each and when it last changed" width="408"></picture></a>
</p>

**Regions (CS2 server picker).** Pick your matchmaking regions by their ping, on a dial of every region or in the list by continent, for CS2, Dota 2 or Deadlock, and save your picks as presets. One Windows Firewall rule blocks the others for `cs2.exe`, on the IPs of Valve's relays only. It works with or without the phone ([how to change your region in CS2](https://sepd0x.github.io/pickroute/cs2-region-picker/), and [the server pickers compared](https://sepd0x.github.io/pickroute/cs2-server-picker-comparison/)). **Test each region** sends 20 pings to each region you allow and shows good, fair or weak with the jitter and the packet loss. A region that doesn't answer pings says "no answer", never weak. It is an ICMP test, not CS2's own ping ([CS2 packet loss test](https://sepd0x.github.io/pickroute/cs2-packet-loss-test/)). Right-click the icon in the notification area to change CS2's regions without opening the window: Closest 3, your continent only, your saved presets, or Allow all.

**Configs.** Copy binds, crosshair, game settings and video between your accounts, with backups.

**New in 1.2.0:**
- **Network test.** One button checks the phone, the route, DNS, Steam and Valve's relays in about 3 seconds and says first whether you can play (Good, Playable with issues or Broken) and what to fix. Test under load shows how much the ping grows while the line is busy, through the phone and at home ([CS2 network test](https://sepd0x.github.io/pickroute/cs2-network-test/)).
- **Crosshairs.** Keep your crosshairs by name and put one on any of your accounts at once, with a backup first. Old CSGO- codes are turned into today's CS codes ([CS2 crosshair code not working](https://sepd0x.github.io/pickroute/cs2-crosshair-code-not-working/)).
- **Automations.** New IP and rejoin when a server bans you, a warning when the phone's ping stays high, Idle when you close CS2, or your own. On your community server too: when a flagged player like staff joins, the server empties, a map loads, a player you follow is on another server or you are kicked for AFK, go to the next server of a chain from your list, wait for a free slot or close CS2 and join again. All off until you turn them on, never on Valve's servers, and none changes your IP in the middle of a match.
- **Player flags** do much more: notes, copy SteamID64 or profile link, where a player was flagged and last seen, sort and filter, select several, Undo, export and import.
- **Regions** checks where each Valve match really went: the Log says the match server's city, and warns if a match landed in a region you turned off.
- **Discord** (your CS2 status, written your way, off until you turn it on), **Steam cleanup**, **weekly drops** on Accounts, **backup and restore** in one file, and **share links** for a regions preset or a crosshair.
- **Idle** and **Achievements**, hidden until you turn them on in Settings > Modules: Idle counts hours in Steam games on your PC, through the Steam already open, with no password ([idle Steam hours](https://sepd0x.github.io/pickroute/steam-idle-hours/)).

Every page in detail: [docs/FEATURES.md](docs/FEATURES.md#new-in-120).

The app is in English, Brazilian Portuguese, Spanish, Russian, Turkish, German and Polish, and follows the language of Windows the first time.

<p align="center">
  <a href="docs/FEATURES.md#accounts"><picture><source media="(max-width: 600px)" srcset="docs/assets/shots/crop-accounts-mobile.webp" type="image/webp"><source srcset="docs/assets/shots/crop-accounts.webp" type="image/webp"><img src="docs/assets/shots/crop-accounts.png" alt="Pickroute, the Steam account switcher. Accounts: Steam accounts with the one in use, a ban on one server, a cooldown and a VAC ban" width="838"></picture></a>
</p>

**Accounts.** Switch saved Steam accounts without passwords, with VAC, game and trade bans, cooldowns and ban marks per server. **Next account** (<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F9</kbd>) moves on to the next account that isn't banned or on cooldown, whether or not you were banned.

**Profiles.** Change the name, picture and privacy of many Steam accounts at once from templates, with a preview and Restore original ([Profiles](docs/FEATURES.md#profiles)).

**Also:** Stream friendly (Hide usernames turns on by itself with OBS or Streamlabs), Open with CS2, sounds, a tray icon, Start with Windows, a mobile data counter and CS2 friend codes. Every feature in detail, with a screenshot of each page, is in [docs/FEATURES.md](docs/FEATURES.md).

## Quick start

Two ways to use it, and you can do both. Either way you need Windows 10 or 11 (64-bit), admin rights and Windows Firewall on.

**Download** [`Pickroute.exe`](https://github.com/Sepd0x/pickroute/releases/download/v1.2.2/Pickroute.exe) (<!--rel:size-->61.7 MB<!--/rel-->, from the [latest release](https://github.com/Sepd0x/pickroute/releases/tag/v1.2.2)). Put it in a folder only admins can change, like `C:\Program Files\Pickroute`. Started from Downloads or the Desktop, it installs itself there in four short steps, in one window: the language; your features (Network essentials, CS2 player or Everything, or one by one); setup options (a desktop shortcut, Start with Windows, usage stats with none picked for you, and the daily update count); and the install location (Program Files: on another disk only its own Program Files folder, and only when only admins can change it), with a summary before Install. Nothing is copied until you click Install, then Open Pickroute starts it. Installing over a copy you already have skips the steps and only asks to confirm. Close CS2 before installing or updating: in full screen it can hide Windows' admin prompt and the app's windows, so the app asks first if CS2 is open. After each update, What's new lists the new things once, each with a button to where it is, never with CS2 open, and Settings > About shows it again.

### Pick your CS2 regions (no phone)

1. **Open the app.** It asks for admin. The first start (or the install's steps) asks about usage stats (Send stats or Don't send), then what you want to do first: pick **Pick my regions**.
2. **Turn off the regions you don't want** on Regions, one by one or with a shortcut: Only this region, Closest 3, your continent only or Ping under X ms. Keep at least one on.
3. **Close the app, start CS2 and queue.** The block stays with the app closed, for `cs2.exe` only, until you click **Allow all**.

No phone, no VPN and no Steam sign-in. Step by step, with Dota 2 and Deadlock too: [the CS2 server picker guide](https://sepd0x.github.io/pickroute/cs2-region-picker/).

### Play on community servers through your phone

You also need a phone with mobile data (Android, or an iPhone where you change the IP by hand), the `IP:port` of the server you play on (in CS2's console: `status`), and no VPN on the PC while you play.

1. **Connect the phone.** Plug it in by USB, turn on USB tethering (Personal Hotspot on an iPhone) and turn off the phone's Wi-Fi.
2. **Open the app.** It asks for admin. At the first start, pick **Play through my phone**: it opens **Phone setup**, where each step checks itself and turns green, and where the app can do a step it has a button. Paste the servers you play on into **Servers**. Then press **Turn on protection** on the Connection page. Protection starts off each time the app opens; Connection > Page settings > Protection can turn it on by itself.
3. **Check.** Open **Connection** with CS2 and Steam running. Every check should be green, and the IP servers see must not be your home IP.

### Streamers: Stream Deck, AutoHotkey and the Jump List

Right-click the app's icon on the taskbar: **Change IP**, **Next account** and the last accounts you logged in to are there, and work while the window is hidden. With Hide usernames on (or OBS open, with that option), the accounts are left out of that list. With the app closed, a click opens it.

A Stream Deck button (System > Open) or an AutoHotkey `Run` can send the same commands to the open app, without asking for admin on each press. Use this line and change the last word:

```
powershell -NoProfile -NonInteractive -WindowStyle Hidden -Command "& {$t=$null;$p=[IO.Pipes.NamedPipeClientStream]::new('.','Pickroute.Commands.'+(Get-Process -Id $PID).SessionId+'.'+[Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'InOut','None','Identification');try{$p.Connect(3000);$w=[IO.StreamWriter]::new($p);$w.WriteLine($args -join ' ');$w.Flush();$r=[IO.StreamReader]::new($p).ReadLine();if($r -like 'no *'){$t=$r.Substring(3)}}catch [TimeoutException]{$t='Pickroute isn''t open. Open it first.'}catch{$t=$_.Exception.Message}finally{$p.Dispose()};if($t){[void](New-Object -ComObject WScript.Shell).Popup($t,30,'Pickroute',48);exit 1}}" change-ip
```

| Last word | Does what this button does |
|---|---|
| `change-ip` | **Change IP** |
| `next-account` | **Next account**, with the steps picked in Settings |
| `account name` | **Log in** on that account (its login, Steam name or SteamID64) |
| `protect on` | **Turn on protection** |
| `protect off` | Opens the **Turn off protection** question in the window; only your click there turns it off |

Each command asks what its button asks (with CS2 open, Change IP and Log in ask first). Every command, run or refused, is in the Log. If the app isn't open, a small box says so. A tool that already runs as admin can use `Pickroute.exe --cmd change-ip` (and the others) instead; started from anything else, that asks for admin.

Only your own Windows account in the same Windows session can send commands: other users, other sessions and the network are refused, and so is anything outside the list above. At most one command every 2 seconds and 20 a minute run.

> [!NOTE]
> Windows may warn first: the exe isn't code-signed yet, so SmartScreen may stop it. Click **More info > Run anyway**, or [check your download](#check-your-download) first. Updates are different: the app checks them with a signature ([Is it safe?](#is-it-safe)).

> [!WARNING]
> If something breaks your connection, **Turn off protection** (on Connection, or in the icon's menu next to the clock) removes the routes and firewall rules. More in [If something goes wrong](#if-something-goes-wrong).

Every detail of the setup (where the exe can run, the phone, ADB, launch options, hotkeys, uninstalling) is in [docs/SETUP.md](docs/SETUP.md).

## Is it safe?

**It doesn't touch the game.** It never touches the game process or its memory. In CS2's folder it only adds the Game State Integration file Valve made for apps like this, and takes it out when you remove the app. It changes Windows routes and firewall rules, which Steam account logs in, and adds `-condebug -conclearlog` to CS2's launch options so it sees kicks and bans (removing the app takes out the ones it added, with Steam closed). If you use them, Configs copies CS2's own config files (the same files CS2 writes when you change a setting) and Profiles changes your Steam profiles. It won't hide a cheat from VAC or any other anti-cheat, so don't use it for that.

**Why it needs admin.** Routes and firewall rules are system settings, and Windows only lets admins change them. For the same reason the exe only runs from a folder only admins can change. Started anywhere else, it offers to install itself there.

| What needs administrator | Why |
|---|---|
| Windows Firewall rules: the region block and the kill switch | Only admins can add or change them |
| Windows routes and the phone connection's metric (what goes through the phone) | Only admins can change them |
| The Start with Windows task | It starts the app with its admin rights, without a UAC prompt each time |
| The ADB folder in `C:\ProgramData\Pickroute` | Made so only admins can change it, because the app runs ADB as admin |

Measuring ping, reading Valve's relay list, the usage stats, Configs, Accounts and Profiles don't need admin, but the app is one process, so they run with the same rights. It doesn't split them out today. Before you run it, you can check that the exe was built from this repository's code:

```powershell
gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml
```

**Updates are checked with a signature.** Once a day at most the app looks for a new version, and you can turn that off. Since 1.1.0 it asks our server for the newest version, which counts those requests per day and channel and keeps no IP and no ID ([Update check](#update-check)); the download still comes from GitHub. From 1.2.0, while the app is open, it also sends one signal every 30 minutes, counted the same way, to know how many apps are open. It installs one only if the exe matches the release's SHA-256 and that `.sha256` file is signed with the project's own key, which is kept off GitHub. Someone who got into this repo or its releases still couldn't push an exe of their own to your PC.

**The project can turn a part off, never on.** From 1.2.0 the answer to the daily update check can carry a small project config, signed on the maintainer's own PC with a key of its own (not the release key, and never on the server). It can only turn off parts of a fixed list (Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, reading live match data from CS2, and in versions after 1.2.0 also Automations, the automations about the server you are on and Steam cleanup), for example when a Steam change makes one of them risky, and show a notice. It never turns anything on, never touches protection, the kill switch, routes, firewall rules, `--restore` or Remove, never runs code and never stops the app from opening. Where a part is off the app says "Turned off by the project" and why, and every change is in the Log. With Count my daily update check off, the app reads the same signed block once a day from a file in this repository on GitHub instead; with the update check off, nothing comes. [Project config](#update-check).

**Data updates: data, never software.** The exe you run never changes. What can change without a new version is signed data the app already knows how to read: a part turned off (the same fixed list as the project config, plus Automations and Steam cleanup), a few numbers within limits built into the app (how often a server is asked, CS2's default max ping, timeouts), and new entries in the lists that change with Valve and Steam (countries and city names of the relays, phone makers). Data updates can't install software, run scripts or change the Pickroute executable. Each revision is signed with a key of its own, and the app checks the signature, every file's SHA-256 and size, the versions it is for and its expiry date, and never goes back to an older revision. It never applies one during a match. Settings > Updates > Data updates shows the revision in use and turns them off, and Reset to built-in data goes back to what the app came with. [How it works](docs/DATA-UPDATES.md) and [every revision](site/data/HISTORY.md).

**No account. Usage stats are your choice.** The first start asks, with Send stats and Don't send, before any usage stats are sent, and closing the question counts as Don't send. The question shows what the app sends when it opens, every 30 minutes and when it closes: a random ID made for this install, with no name, versions, your country as two letters, the mode and counters. Never IPs, accounts, names or server addresses. Don't send keeps the app working the same, and Settings > Send usage stats changes it any time. [What is sent](#telemetry). The daily update check is counted apart, with no ID: [Update check](#update-check).

**CS2 tells the app about your match, on this PC only.** From 1.2.0 the app puts `gamestate_integration_pickroute.cfg` in CS2's cfg folder: CS2's own Game State Integration, the file Valve made for this, so nothing reads CS2's memory. CS2 then sends the map, the mode, the round and the score to a small listener on 127.0.0.1 that only this PC can reach, with a random token made for your install; a request without it, from a web page or too big is refused. Nothing about you or other players is asked for, and nothing CS2 sends leaves your PC or is kept. Remove Pickroute and `--restore` take the file away. [CS2 match info](docs/PRIVACY-AND-SECURITY.md#cs2-match-info-game-state-integration).

**Easy to undo.** The **Turn off protection** button removes the routes and firewall rules and checks that they're gone. `Pickroute.exe --restore` removes everything, the region block too. More in [If something goes wrong](#if-something-goes-wrong).

**Everything it does with admin rights, and why an antivirus may flag it,** is in [Privacy and security](docs/PRIVACY-AND-SECURITY.md): each Windows function it calls, each service it talks to and what each one gets, and the known limits.

### Check your download

Official downloads are only on this page's [Releases](https://github.com/Sepd0x/pickroute/releases), on the [website](https://sepd0x.github.io/pickroute/) and on [GameBanana](https://gamebanana.com/tools/25148), where the file is the same exe. Releases built by GitHub Actions come with a [build attestation](https://github.com/Sepd0x/pickroute/attestations), which shows the exe was built from this repository's code.

The SHA-256 of the exe the Download buttons give: <!--rel:sha-->`b3190f0d406988fcb479ff555f2ea58ea4e7ad60d3f965c6860b5080b0ac983a`<!--/rel-->. The [website](https://sepd0x.github.io/pickroute/is-it-safe/#check-your-download) shows the same one. A `.sha256` file that comes with the exe proves nothing on its own: whoever makes a fake exe makes its `.sha256` too.

<details>
<summary><b>How to check them</b></summary>

To check the hash, run this in PowerShell in the folder with the exe. It prints `True` only for that exact file:

```powershell
(Get-FileHash .\Pickroute.exe).Hash -eq 'b3190f0d406988fcb479ff555f2ea58ea4e7ad60d3f965c6860b5080b0ac983a'
```

To check the attestation, install the [GitHub CLI](https://cli.github.com/), sign in once with `gh auth login` and run this. It also checks that the exe came from the project's Release workflow:

```powershell
gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml
```
</details>

Each release is also scanned on VirusTotal. <!--rel:vt-->1.2.2: flagged by [0 of 69 engines](https://www.virustotal.com/gui/file/b3190f0d406988fcb479ff555f2ea58ea4e7ad60d3f965c6860b5080b0ac983a/detection)<!--/rel-->.

<details>
<summary><b>Why some engines flag it</b></summary>

An exe that isn't code-signed, asks for admin and changes firewall rules gets flagged by some engines on heuristics alone. That happened to an older beta: beta.6 was flagged by 2 of 70 engines (Google and Varist, generic "risk" labels), while Microsoft, Kaspersky, ESET, Bitdefender and Avast found nothing. The line above is always the latest release. If you see a detection that looks wrong, open an issue.
</details>

## Where it is in the code

Other pickers block the relay IPs for every program on the PC ([read in their code, line by line](https://sepd0x.github.io/pickroute/cs2-server-picker-comparison/)). Pickroute writes one outbound Windows Firewall rule per game, for that game's exe only, so Steam and everything else are not touched. The rule stays when Pickroute is closed, is read back every 30 seconds while it is open, and comes out with **Allow all** or `Pickroute.exe --restore`, without resetting Windows Firewall or touching other rules.

What the app promises, and the file and function that do it, so you can check it yourself. The links go to the code on `main`.

| What the app promises | Where it is |
|---|---|
| The region block: one rule per game, for that game's exe only | [`src/Core/Network/Regions.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Network/Regions.cs) (`Rule`), [`src/Core/Network/Firewall.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Network/Firewall.cs) (`Apply`) |
| The rule is read back every 30 seconds and put back if something changed it | [`src/Views/MainWindow.Regions.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Views/MainWindow.Regions.cs) (`KeepRegionRule`), [`src/Core/Network/Firewall.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Network/Firewall.cs) (`Verify`, `RemoteOk`) |
| Undo everything, the app's rules only | [`src/Core/Network/Guard.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Network/Guard.cs) (`RestoreAll`), [`tools/restore.cmd`](https://github.com/Sepd0x/pickroute/blob/main/tools/restore.cmd) |
| Updates: signature, SHA-256, never an older version | [`src/Core/Updater.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Updater.cs) (`SignedByProject`, `Sha256Of`, `IsNewer`) |
| Usage stats: the question before any usage stats are sent, and what is sent | [`src/App.xaml.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/App.xaml.cs) (`StatsGate`), [`src/Core/Telemetry.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Telemetry.cs), [`worker/stats`](https://github.com/Sepd0x/pickroute/tree/main/worker/stats) |
| Steam sign-in (Profiles only): where the token is kept | [`src/Core/Steam/ProfileSwitcher.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Steam/ProfileSwitcher.cs) (`SessionStore`) |
| Start with Windows | [`src/Core/Autostart.cs`](https://github.com/Sepd0x/pickroute/blob/main/src/Core/Autostart.cs) |

The tests that check these are in [`tests/`](https://github.com/Sepd0x/pickroute/tree/main/tests) (for the region rule, [`tests/RegionTests.cs`](https://github.com/Sepd0x/pickroute/blob/main/tests/RegionTests.cs)), and the CI runs them on every change.

## Pickroute or a VPN?

| | Pickroute | VPN or proxy |
|---|---|---|
| Server sees | Your carrier's mobile IP | An IP from a datacenter |
| Servers that block VPNs | Usually gets in | Often kicked or banned |
| New IP | One click on Android | Connect to another server |
| Cost | Free, uses your data plan | Usually a subscription |
| What goes through | CS2, Steam and your servers, or the whole PC | Usually the whole PC |
| If it drops | CS2 is blocked, never on your home IP | Depends on the VPN app |

A server sees you like any player on a phone hotspot. Many community servers run anti-VPN plugins that check each player's IP against lists of VPN and datacenter addresses, and one CS2 plugin, [CS2-AntiVPN](https://github.com/daffyyyy/CS2-AntiVPN), bans by default. A mobile IP isn't on those lists, so it usually gets in where a VPN doesn't. It's not a promise: carriers share each IP between many phones, so an IP someone else misused can be flagged, and Change IP gets you another one.

On Android, a new IP is mobile data off and on over ADB; on an iPhone, you use Airplane Mode. If the phone drops, Windows Firewall blocks CS2 (a kill switch), so CS2 loses the connection instead of using your home IP.

## FAQ

**Is it a VPN? Does it work on servers that block VPNs?**<br>
No, and usually yes: there's no VPN server in between, and servers see an ordinary mobile IP from your carrier, not a datacenter. The details and the limits are in [Pickroute or a VPN?](#pickroute-or-a-vpn)

**Which CS2 server picker should I use? Is there a Steam Route Tool alternative?**<br>
They all block Valve's relays in the regions you turn off with Windows Firewall. On Linux, Server Picker X. If you play Dota 2 or Deadlock too, Pickroute's rule is for `cs2.exe` only, so the other games keep every region. Steam Route Tool, Server Picker X and CS2 Region Picker are open source and smaller downloads. [The four compared, with links to each one's code](https://sepd0x.github.io/pickroute/cs2-server-picker-comparison/)

**Can this get me VAC banned?**<br>
It never touches the game, and switching accounts never asks for your Steam password. It won't hide a cheat from VAC, and we can't speak for Valve or for a server's admins, who set their own rules. The rest is in [Is it safe?](#is-it-safe)

**Will my ping be worse?**<br>
Usually, yes. Mobile data adds latency and jitter, so expect a higher ping than at home. A good 5G or 4G signal helps a lot: put the phone near a window and keep it charging. The ping column in Servers is measured through the phone, so it shows what you'll get before you join. More in the [FAQ](docs/FAQ.md#phone-and-connection).

**Does the account switcher store my Steam password?**<br>
No. It uses the logins Steam already saved on your PC (the accounts where you ticked Remember me), and switching never asks for your password or your Steam Guard codes. The only place you type a password is Sign in on the Profiles page, used once and never saved ([what happens to your login](docs/FEATURES.md#what-happens-to-my-login)); a QR code from the Steam app works there too.

**How do I change my IP in CS2?**<br>
Connect an Android phone by USB with tethering on, then click **Change IP**, or press <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F10</kbd> in game to change it and rejoin. The phone's mobile data goes off and on until the carrier hands out a new IP.

**Does it work with an iPhone?**<br>
Yes, the protection does: an iPhone's USB tethering (Personal Hotspot) shows up in Windows like an Android one, and so does its Wi-Fi hotspot. Change IP from the PC needs ADB, which only Android has, so on an iPhone you switch Airplane Mode on and off yourself.

**Is it malware? Why does my antivirus flag it?**<br>
It runs as admin, changes network settings and isn't code-signed, which is what some heuristics look for. Every release is built by GitHub Actions from this source and attested. [Check your download](#check-your-download) before you run it.

More answers (bans and range bans, CGNAT, hotspots and dongles, root, mobile data, Whole PC and DNS, closing the app) are in [docs/FAQ.md](docs/FAQ.md), and the [guides on the website](https://sepd0x.github.io/pickroute/#guides) go deeper on each topic.

<a id="setup"></a>
## If something goes wrong

The firewall rules stay in place when you close the app, on purpose. Nothing watches the phone's connection while the app is closed, so with CS2 closed they block your servers and CS2's game traffic from every connection, the phone's too, until the app opens again (with CS2 still open the app tells you first, see the [FAQ](docs/FAQ.md)). To undo everything:

- **The app is open:** press **Turn off protection**, on Connection or in the icon's menu next to the clock. Regions you turned off stay off: **Allow all** on Regions lifts them.
- **The window won't open:** run `Pickroute.exe --restore`. It removes everything, the region block too.
- **You already deleted the app:** run [tools/restore.cmd](tools/restore.cmd) as administrator, then restart the PC. It removes the app's rules and its Start with Windows task.

Found a bug? Log > Report a problem sends it to the developer from the app, with the diagnostics .zip if you want (you see everything before it goes). Or [open an issue](https://github.com/Sepd0x/pickroute/issues/new/choose) with the version (bottom left of the window) and the diagnostics (Log page > Save bug report). Lag, the bug report and the rest: [docs/SETUP.md](docs/SETUP.md#if-something-goes-wrong).

## Privacy

There's no account. Besides the usage stats ([Telemetry](#telemetry)), the app only talks to the services below. Your Steam Web API key stays on your PC, encrypted for your Windows user, in `SRT_Dados/settings.json`. The Profiles sign-ins stay on your PC too, encrypted, in `SRT_Dados/profiles/sessions`. The full list, with what each service receives and what the app does with admin rights, is in [Privacy and security](docs/PRIVACY-AND-SECURITY.md).

<details>
<summary><b>The services it talks to, and what for</b></summary>

| What for | Service |
|---|---|
| Your public IP (home and phone) | api.ipify.org, ipv4.icanhazip.com, checkip.amazonaws.com, 1.0.0.1 (Cloudflare) |
| Carrier and city of an IP | ipwho.is (over HTTPS). It receives each IP the app looks up: your home IP and the phone's IP. Each one is asked only through its own connection (home through home, the phone through the phone), so it never sees both coming from one place |
| Profiles, avatars and bans of your accounts, and the public profile of a link you paste in Profiles | steamcommunity.com, Steam's avatar servers and, if you add a key, api.steampowered.com |
| Regions: Valve's relay list (at every start, and every hour while regions are off) | api.steampowered.com (`GetSDRConfig`, no key), plus pings to Valve's relays through the phone (your home connection in No phone mode) |
| Changing your profiles (only accounts you sign in to on the Profiles page) | steamcommunity.com, login.steampowered.com, api.steampowered.com and Steam's avatar servers |
| Downloading ADB (Phone setup does it by itself once you pick automatic control and once your Android phone is plugged in, never for an iPhone, and on the phone's mobile data it waits for Install; Install on the Phone page does it too) | dl.google.com |
| Checking for updates (can be turned off) | the project's Cloudflare Worker, which gives the newest version and counts the request per day and channel ([Update check](#update-check)), and from 1.2.0 one signal every 30 minutes while the app is open, counted per half hour, and from 1.2.3 one count, sent once, when a new install opens for the first time (`/v1/first`, no ID); api.github.com and github.com when the count is off, once a week, when you check by hand or when the Worker doesn't answer; the download always from github.com |
| Usage stats, only if you accept them at the first start, and off with one switch any time ([Telemetry](#telemetry)) | the project's Cloudflare Worker (source in [`worker/stats`](worker/stats)) |
| Feature ideas: the list when you open Log > Feature ideas, and an idea or a vote only when you press its button ([Feature ideas](#feature-ideas)) | the same Cloudflare Worker |
| A crash report, only when you press Send on the question after the app closed by itself ([Crash reports](docs/PRIVACY-AND-SECURITY.md#crash-reports)) | the same Cloudflare Worker |
| Log > Report a problem, only when you press Send report after checking it: what you wrote and, if ticked, the diagnostics .zip ([Report a problem](docs/PRIVACY-AND-SECURITY.md#report-a-problem)) | the same Cloudflare Worker |
| Did Pickroute work on this phone? Only with the usage stats on and only when you press Yes or No: the phone's brand and model, Android version and how it is connected, with no ID ([docs/TELEMETRY.md](docs/TELEMETRY.md#did-pickroute-work-on-this-phone)) | the same Cloudflare Worker |
| The Network test: Steam's state and CS2 matchmaking's when you run it; Test under load (up to 16 MB of zeros through the phone, then up to 48 MB through home) only when you press it | api.steampowered.com; the same Cloudflare Worker |
| The project config, once a day, only with Check for updates on and its count off ([Update check](#update-check)) | raw.githubusercontent.com |
| Settings > About > Check this file, only when you press it: the `.sha256` and `.sig` of your version | github.com |
| A game's achievement pictures, when you open it on Achievements | cdn.steamstatic.com |
| The name of your own Discord application, once, only with your own Application ID typed under Discord > Advanced | discord.com |
| A picture you pick with Upload image on the Discord page, only after you press Upload: only the picture, without its name, place or camera, and anyone with its link can see it | catbox.moe |
| With Show CS2 on Discord on, once per picture you picked on the Discord page: whether the site serves it, so Discord never gets a link that doesn't work | sepd0x.github.io |
| [Data updates](docs/DATA-UPDATES.md), once a day and when you press Check now, only with Check for updates and Data updates on: the signed files for this version, nothing about you | sepd0x.github.io |

The app measures the phone's IP by asking 1.0.0.1 (Cloudflare's `/cdn-cgi/trace`). A firewall rule keeps the app's own requests to it on the phone connection, and leaves other programs alone. Windows routes can't be set per program, though: while the phone is connected, anything on your PC that talks to 1.0.0.1 (for example, if you use it as your DNS server) goes through the phone too.
</details>

## Telemetry

Pickroute sends usage stats so bugs can be found and the parts people use get better, only if you say yes. The first start asks, with Send stats and Don't send, before any usage stats are sent (a new install asks in its Setup options step instead, with nothing picked for you). The question opens with "If you choose to send usage stats, Pickroute sends them...". Closing the question counts as Don't send, and Settings changes your answer any time.

- **You decide first.** At the first start, before the app opens, a notice lists what is sent, with Send stats and Don't send, two buttons of the same weight: neither is highlighted and Enter picks neither. Until you answer, nothing is sent and no ID is made. Don't send (or <kbd>Esc</kbd>) opens the app the same, and no usage stats are sent. The daily update check is apart: [Update check](#update-check).
- **A switch, any time.** Settings > Send usage stats. Off: no report, no 15-minute signal, no setup report, no errors, and nothing new is counted. The ID and what was already counted and waiting to go stay on your PC, so turning it on again carries on with the same ID. The choice is saved with the other settings. Anyone who accepted in a beta sees the notice once more after updating, with Send stats and Don't send, and keeps what they choose.
- **Never sent:** IPs (yours, the phone's or servers'), server names or addresses, Steam accounts, logins, names or IDs, your carrier or city, players' names, file paths or anything you typed.
- **A random ID**, made once for this install, never from your PC, Windows, Steam or you. It isn't made from your name, PC, Steam or anything else, though what goes with it (country, Windows build, the settings you changed, the regions you turned off) can be rare enough to tell your install apart from the others in the database.
- **Delete it any time.** Settings > Privacy > Delete my stats gives the app a new ID and asks the server to delete everything it keeps under the old one. The server deletes it in the minutes after (months of daily use can take a few days).
- **See it, field by field.** Settings > Privacy > See what is sent shows the next report exactly as it would go out, and when the last one went. [docs/TELEMETRY.md](docs/TELEMETRY.md) lists every field and counter the app can send, one line each; a test checks it against the code.
- **Crash reports only with Send.** When the app closed by itself (an error, a crash in a DLL, a window that stopped responding), the next start shows the whole report with Send and Don't send. Your user folder, accounts, Steam names, IPs and IDs are taken out first, and it carries no install ID. It goes only if you press Send, with the usage stats on or off; the stats themselves get only its type and place. [docs/TELEMETRY.md](docs/TELEMETRY.md#crash-report) has it field by field.

### Update check

The update check asks our server for the latest version once a day, at most. We count those requests per day and channel, keep no IP and no ID, and you can turn the count off (Settings > Count my daily update check) or the whole check off (Settings > Check for updates).

From 1.2.0, while the app is open it also tells our server every 30 minutes, so we can count how many apps are open. We count those signals per half hour and channel, keep no IP and no ID, delete them after 90 days, and the same switches turn it off.

- **What goes:** `GET /v1/latest?ch=stable` (or `ch=test` with Get test versions), with the app's constant User-Agent. No version, no ID, no body, no cookies. [docs/TELEMETRY.md](docs/TELEMETRY.md#update-check) has it field by field.
- **What comes back:** only the newest tags. The app checks them, never takes a version equal to or older than its own, and makes the GitHub links itself: the download, its SHA-256 and its signature are checked as before, and the release notes never come from our server.
- **What is kept:** one number per UTC day and channel. No IP, no country, no version, nothing per request. Why the server: GitHub allows 60 requests an hour per IP, and mobile data puts many people behind one IP; one server with the answer kept doesn't run into that. Counting how many apps check each day is the second use, said here.
- **Who is counted:** on for a new install (the first start's question says so, whatever you answer) and for an install from before 1.1.0 whose usage stats were on. An install from before 1.1.0 that had said Don't send keeps it off; nothing turns it on for you.
- **Not counted:** with the count off, a check by hand, once a week (so a server that stopped can't keep anyone on an old version), or when the server doesn't answer: the app then asks GitHub directly.
- **Open apps (1.2.0):** `GET /v1/open?ch=stable` (or `ch=test`), one when the app opens and then one every 30 minutes (a few minutes either way) while it is open, in the notification area too. The same User-Agent and a header `x-pickroute-open: 1` (so no web page can count its visitors), no version, no ID, no body, no cookies, and the answer is empty. The server keeps one number per 30-minute UTC window and channel, nothing per request, and deletes windows older than 90 days. Each open app sends one a half hour, so a window's number is about how many apps were open in it; that is all it is for. It stops with Count my daily update check or Check for updates off, and the demo never sends it. [docs/TELEMETRY.md](docs/TELEMETRY.md#open-apps) has it field by field.
- **First starts (1.2.3):** When a new install opens for the first time, it also tells the project's server once that a first start happened (`/v1/first`): a number per day and channel, with no ID, no IP, no version and nothing else. Off with Count my daily update check, like the open-app count.
- **Legal basis:** legitimate interest (GDPR art. 6(1)(f)). Our weighing in one line: an added-up count of a request the app already makes, with no identifier, with its own switch. The app reads nothing from your PC for it beyond the channel, which the check needs.
- **Project config (from 1.2.0):** the server's answer can carry, in a header, a block signed on the maintainer's PC with its own key ([`RemoteConfig.cs`](src/Core/RemoteConfig.cs), [`tools/config-key.mjs`](tools/config-key.mjs)). The request stays the same. The app takes it only when the signature checks out, its number is higher than the last one it took, it hasn't expired (60 days at most) and it is no bigger than 8 KB. It can turn off parts of a fixed list and show a notice, nothing else; an expired block turns nothing off. The last good one is kept on your PC, so it works without the network. Security notices show as a band in the window; other notices are one a week at most, never while CS2 is open, and Got it puts each away for good. With the count off, the app reads the same block once a day from `config/pickroute-config.sig` on GitHub (raw.githubusercontent.com), sending nothing but the request for that file, under the same rules. With the update check off, it asks for nothing.

<details>
<summary><b>The notice, the ID and the bands</b></summary>

Your answer is saved and the notice doesn't show again, except once when what is sent or your choice changes: after beta.9, because the ID changed (below), after beta.11, because the notice got shorter and now says who keeps the stats and for how long, and after 1.0.0, because the stats are no longer required: the notice asks again, and Settings > Send usage stats changes the answer any time. If you already turned them off, the notice doesn't come back. In 1.1.0 the notice's buttons became Send stats and Don't send (replacing Accept / Turn off) and the time until the first region rule joined the counters, in bands like the time until Protected: neither changes the kind of thing that is sent, so the notice doesn't show again for them.

The ID says nothing about who you are. Because it is kept, the usage report is pseudonymous rather than anonymous (that is the word the GDPR uses): one install's reports link up. Nothing in them names you, but someone holding both the database and Cloudflare's view of the requests (each with its IP and time) could try to match them, so the server keeps each report with its hour, never the exact time, and in no order that follows the requests. Only the click map (sent with the report, but kept by the server with no ID) and the separate setup report below, which has no ID, are anonymous, and on a day with very few installs even a count can be one person's. Since beta.9 it is kept (before, it was new every day), so the stats can tell a returning install from a new one and count how many use the app. The first report of each day also says how long ago the app was set up, only in rough bands (the same day, 1 day, 2 to 3, 4 to 6, 7 to 13, 14 to 29, 30 or more), never the date. List sizes go in rough bands, not exact numbers, for the same reason.
</details>

<details>
<summary><b>Who keeps the stats, and your rights</b></summary>

The stats are kept by the author of this project (Sepd0x on GitHub), who decides what is collected and why. They are used only to find and fix bugs and to make the app better: never sold, never shared, never used for ads. The legal basis is your consent (GDPR art. 6(1)(a)): the app asks before it sends any usage stats, you can change your answer any time in Settings > Send usage stats, and Delete my stats removes what was kept. They are stored on Cloudflare (Workers and D1), which processes them for the project and nothing else. Rows with an install ID are deleted after 90 days; counts added up for everyone, with no ID, stay. Settings > Privacy > Delete my stats deletes everything kept under your ID, with no account and no email: the request is taken at once and the server deletes the rows in the minutes after it (months of daily use can take a few days). For anything else (what is kept, a correction, a question), open an [issue on GitHub](https://github.com/Sepd0x/pickroute/issues) and don't paste your install ID there. You can also complain to your data protection authority (in Portugal, the CNPD).
</details>

<details>
<summary><b>The website</b></summary>

The website counts visits and clicks on Download, with no cookies and no ID: each page sends which page it is, the name of the site you came from (like `google.com`, never the page; or the short name in the link, like `?ref=tiktok`) and whether it was a visit or a Download click. The Worker adds the country Cloudflare works out and keeps only counts per day ([`/v1/site`](worker/stats/src/index.js)). The only things the site keeps in your browser are your own choices (`cs2-lang`, the language, `cs2-fx` and `cs2-motion`, whether motion plays, and `cs2-3d`, the 3D level, only if you set it by hand) and, until you close the tab, the 3D level that suits your device (`cs2-3d-auto`), never an ID and never sent anywhere. With Do Not Track or Global Privacy Control on, nothing is sent. GitHub Pages, which hosts the site, keeps its own logs under GitHub's privacy statement.
</details>

<details>
<summary><b>What it sends, and where it goes</b></summary>

When the app has been open for 20 seconds, every 30 minutes while it stays open (if something new was counted), before the PC goes to sleep, when Windows signs out or shuts down, and when you close it, it sends:

- a random ID for this install, kept in `SRT_Dados/telemetry.json` (since beta.9; in beta.8 it was new every day, and that one is replaced, not carried on). It isn't made from your PC, Windows, Steam or you. Settings > Privacy > Delete my stats has the server delete everything it keeps under it (in the minutes after) and makes a new one
- the app version and the Windows version
- your country, as two letters (for example `PT`). Cloudflare works it out from the connection the report comes from (with a VPN, it's the VPN's country); the Worker only gets the country, never the IP
- whether the report came from a hosting or cloud network, only as yes or no: the Worker works it out from the network number Cloudflare gives it and never keeps the network, so online virus scanners that run the app stay out of the numbers
- the mode (Game only, Whole PC while CS2 is open, Whole PC always, No phone) and how the phone is connected (USB, hotspot; the best seen since the last report)
- minutes the app was open
- how many times each button and hotkey was used, counted by the name of its code (for example `ChangeIp_Click`), never by what's on it
- a few counters: IP changes that worked, that got the same IP or no network, kicks, bans and VPN blocks the app saw, errors in the Log, where Phone setup stopped when you opened it and when you closed it (the step's name, like `phone_setup_tetheroff` and `phone_left_tetheroff`), whether Phone setup's own download of ADB (automatic control, with the phone plugged in) started and worked (`adb_auto`, `adb_ok`, `adb_fail`), whether "Use the hotspot" was pressed there and a hotspot confirmed (`phone_hotspot_ask`, `phone_hotspot_ok`), "Phone setup" pressed before any phone was set up (`phone_btn_setup`), the first start's question shown and what was picked (`tour_door_shown`, `tour_door_regions`, `tour_door_phone`, `tour_door_tour`, `tour_door_later`), the first-run tour shown, opened again, read to the end or skipped at a stop (`tour_shown`, `tour_again`, `tour_done`, `tour_setup`, `tour_skip_1` to `tour_skip_5`), the note on Regions shown (`pitch_shown`), and `first_start` on the day you accept this notice (so new users can be counted)
- how many servers, accounts, flagged players and "Open with CS2" programs are in your lists, and how many regions are turned off, in rough bands (0, 1, 2 to 5, 6 to 20, 21 to 100, more), never the exact number
- errors as their type and place in the app's code (for example `NullReferenceException` in `MainWindow.QueryServers`), never their message
- minutes with each screen open (Connection, Servers…) while the window is on screen, and how often people go from one screen to another
- where on each screen you click, as a cell of a coarse grid on the page (24 columns, rows about 40 pixels tall counted down the page with its scroll; not the exact point), whether that click hit nothing that does something, and quick repeated clicks in the same place. The server adds these up for everyone, with no ID, so they show where the app confuses people
- how long ago the app was set up, in the bands above, and on how many of the last 7 days it was open (a number from 1 to 7; the days themselves stay on your PC)
- for each CS2 match, from the network summary CS2 writes when you leave a server: whether it was a Valve or a community server, whether it was on your home connection (No phone, or protection off), and, for a match through the phone, whether it lagged and the ping, jitter, late messages and lost packets in rough bands (for example ping 50 to 80 ms). Never the server, the map or the time
- how many times CS2 joined a server (`join`, from CS2's console log), only the number, never which server
- how the app started (with Windows or by you), how long each session lasted, how long the start took and how long until Protected, all in rough bands, and, once per install (since 1.1.0, and only if the stats were on from the first start), how long from the first start until the first region rule, in rough bands too (under 2 minutes, 2 to 10, 10 to 30, 30 to 120, more), and since 1.2.0, on the same terms, how long until the first time Protected, the first Change IP with a new IP and the first account switch (under 10 minutes, 10 to 60, 1 to 24 hours, 1 to 7 days, more) and whether the app was opened again the next day and a week or more later (never a date), and whether the last session ended without closing (a crash or a forced close). A crash that closes the app goes as its type and place in the code, like the errors
- how far down each screen you scroll, in quarters, and the update notice: seen, accepted, declined, failed, done
- the settings you changed from how they come, by name only (for example `CloseToTray`). Only on/off settings and the mode, never a text, a path or a list
- for each Change IP that gave a new IP: airplane mode or mobile data off and on, how long it took and how many attempts (in bands), and the quality measured after it; how many times the phone's connection dropped in a session (0, 1, 2, 3 or more) and whether the app told you to check the USB cable; mobile data used through the phone that day (under 250 MB, up to 500 MB, 1 GB, 2 GB, more)
- Rejoin: tried, back on the server, or the server said full and the app tried again; the first screen you open after the start; minutes with CS2 open and with protection on (counted every 5 minutes); the regions you turned off on the Regions page, as Valve's public codes (like `fra`); after an update, the version you came from; how many "Open with CS2" programs open as administrator, in the bands above
- which rows of the Checks panel are red when the report is made (only the row's short name, like `chk_firewall`, never its text), and Run leak test: passed or failed

The list sizes, the regions turned off, the settings changed, how long ago the app was set up, the days it was open and the mobile data band go in the first report of each day, and again only when one of them changes.

Once a day it also sends a separate report about your setup, with **no ID and no country**, that the server only adds into counts for the day (it has no ID; on a day with very few installs a count can still be one person's): the Windows language (two letters), the window size and the screen scale in bands (small, medium, large; 100, 125, 150, 175%+), the Windows build number, the phone's brand from a short list (Samsung, Google, Xiaomi…, any other is "other"; never the model) and its Android version, and 4G or 5G.

While the app is open, every 15 minutes it also sends a short signal: this install's ID, the app version, the mode, how the phone is connected, the screen open (or that it's in the tray), whether CS2 is open and whether protection is on. The server keeps one line per install, written over each time and deleted a day or two after the last signal (at the next daily cleanup), and the stats page only counts them ("3 using it now"). From 1.2.0 that line doesn't hold the ID: it is filed under a key made from the ID with a secret only the server has, so a copy of the database can't tie it to the reports.

The server is a Cloudflare Worker whose code is in this repo ([`worker/stats`](worker/stats)). Cloudflare has to see your IP to deliver the request, like with any website, and gives the Worker only the country. The Worker reads the IP for one thing, a rate limit that slows down floods of requests: it turns the IP (for IPv6, its first half, the part one connection gets) into a SHA-256 hash for Cloudflare's rate limiter and never writes or logs it, and the Worker's request logs are off. Only for Log > Report a problem, to take 3 reports a day from one address, it keeps 16 bits of such a hash with the day until the next day: a mark tens of thousands of addresses share. The stats are stored per day in a database with no IP column ([`schema.sql`](worker/stats/schema.sql)). The recording build sends nothing.
</details>

### Feature ideas

Log > Feature ideas lists what people would like the app to do next. You can vote, or write an idea, with no account. It works with the usage stats off, and nothing goes out until you open it or press a button in it.

- **Opening it:** `GET /v1/ideas`, with no ID, no version and no body. What comes back: each idea's number, text, state (New, Planned, Done, Won't do) and votes.
- **Sending an idea or a vote:** `POST /v1/ideas` or `/v1/ideas/vote`, only when you press Send idea or Vote: the app version, your text (or the idea's number) and a random ID made only for ideas, the first time you send or vote (`SRT_Dados/ideas.json`). It is not the usage stats ID, and from 1.2.0 the usage stats don't count the Send idea, Vote and Delete my votes buttons, so nothing kept ties an idea or a vote to an install's stats. Before it goes, links, e-mails, IPs and long numbers in the text are replaced by `[link]`, `[e-mail]`, `[IP]` and `[number]`, by the app and again by the server.
- **What is kept:** the idea's text, its state, the app version it came from and the day (from 1.2.0, not the time). For each vote, the day too, and a hash of the ideas ID (so a PC votes once), never the ID itself. No IP, country, name or account. The hash stays as long as the vote or the idea does: until you press Delete my votes, or the idea is taken off the list. Each PC can send 3 ideas a day; ideas have their own daily limit on the server.
- **Delete my votes** in the same panel takes back every vote from your PC and removes it as the sender of its ideas (the text stays on the list), then the app forgets the ideas ID.
- **Moderation:** a new idea is listed once the developer has checked it (until then the panel says it will be on the list once it's checked), so spam and scam links never reach the list. The developer can hide an idea, merge two that are the same (their votes add up, one per PC), fix its text, and mark it Planned, Done or Won't do. Code: [`worker/stats/src/ideas.js`](worker/stats/src/ideas.js).

## Guides

Step by step, on the website:

**Server picker and network test**

- [CS2 region picker](https://sepd0x.github.io/pickroute/cs2-region-picker/): Choose where matchmaking puts you.
- [Server pickers compared](https://sepd0x.github.io/pickroute/cs2-server-picker-comparison/): How each one blocks, read in its code.
- [Server picker not working](https://sepd0x.github.io/pickroute/cs2-server-picker-not-working/): What to check when blocked regions still show up.
- [CS2 ping test](https://sepd0x.github.io/pickroute/cs2-ping-test/): Your ping to every region, and what to do about spikes.
- [CS2 packet loss test](https://sepd0x.github.io/pickroute/cs2-packet-loss-test/): Loss and jitter to every region, and what to do.
- [CS2 network test](https://sepd0x.github.io/pickroute/cs2-network-test/): Can you play now, and what to fix first.
- [Failed to reach official servers](https://sepd0x.github.io/pickroute/cs2-failed-to-reach-official-servers/): What to check, in order, when CS2 can't connect.
- [Dota 2 and Deadlock regions](https://sepd0x.github.io/pickroute/dota-2-deadlock-region-picker/): The same region picker for Dota 2 and Deadlock.
- [Deadlock server picker](https://sepd0x.github.io/pickroute/deadlock-server-picker/): Deadlock regions by ping, blocked for deadlock.exe only.

**Community servers over mobile data**

- [Change IP with your phone](https://sepd0x.github.io/pickroute/change-ip-with-phone/): Setup, game-only routing and a new IP in one click.
- [CS2 with an iPhone](https://sepd0x.github.io/pickroute/cs2-iphone-hotspot/): Personal Hotspot, and a new IP by Airplane Mode.
- [CS2 on mobile data](https://sepd0x.github.io/pickroute/cs2-mobile-data/): Ping, lag and how much data a match uses.
- [Hide your IP without a VPN](https://sepd0x.github.io/pickroute/hide-ip-cs2/): Who sees your IP, and every method compared.
- [CS2 IP ban](https://sepd0x.github.io/pickroute/cs2-ip-ban/): Which ban you have and how to get back in.
- [Phones that work](https://sepd0x.github.io/pickroute/phones-that-work/): Phone models players say work, by connection.

**Steam accounts**

- [Steam account switcher](https://sepd0x.github.io/pickroute/steam-account-switcher/): No passwords, ban marks per server.
- [Steam profile editor](https://sepd0x.github.io/pickroute/steam-profile-editor/): Name, avatar and privacy on many accounts.
- [Idle Steam hours](https://sepd0x.github.io/pickroute/steam-idle-hours/): Steam counts hours, no password asked.

**CS2 configs and crosshairs**

- [Copy CS2 settings](https://sepd0x.github.io/pickroute/copy-cs2-config/): Crosshair, binds and video on every account.
- [CS2 config file location](https://sepd0x.github.io/pickroute/cs2-config-file-location/): Where the cfg folder is, and what each file holds.
- [Crosshair code not working](https://sepd0x.github.io/pickroute/cs2-crosshair-code-not-working/): Old CSGO- codes and the new CS code.
- [CS2 crosshair codes](https://sepd0x.github.io/pickroute/cs2-crosshair-codes/): Convert old codes, put one on every account.

**The app**

- [All guides](https://sepd0x.github.io/pickroute/guides/): Every guide, by topic.
- [Automations with your AI chat](https://sepd0x.github.io/pickroute/cs2-automations-chatgpt/): Say what you want, paste the answer in the app.
- [Is it safe?](https://sepd0x.github.io/pickroute/is-it-safe/): What it changes and how to check the download.
- [Screenshots](https://sepd0x.github.io/pickroute/screenshots/): Every page of the app, as it really looks.

The app is in English, Português (Brasil), Español, Русский, Türkçe, Deutsch and Polski: Settings > General > Language. The website is also in [Português](https://sepd0x.github.io/pickroute/pt-br/), [Español](https://sepd0x.github.io/pickroute/es/), [Русский](https://sepd0x.github.io/pickroute/ru/), [Türkçe](https://sepd0x.github.io/pickroute/tr/), [Deutsch](https://sepd0x.github.io/pickroute/de/) and [Polski](https://sepd0x.github.io/pickroute/pl/).

## Support

- **A bug:** Log > Report a problem in the app, or [open a bug report](https://github.com/Sepd0x/pickroute/issues/new/choose) with the version and Log > Save bug report. Look through the .zip before you post it.
- **An idea:** [suggest a feature](https://github.com/Sepd0x/pickroute/issues/new?template=feature_request.yml), and say what you want to do in the game.
- **A way your home IP could leak:** [report it privately](https://github.com/Sepd0x/pickroute/security/advisories/new), not in a public issue ([SECURITY.md](.github/SECURITY.md)).
- **A question:** most answers are in the [FAQ](docs/FAQ.md) and the [guides on the website](https://sepd0x.github.io/pickroute/#guides).

Pull requests aren't accepted for now. If you found a fix, describe it in an issue ([CONTRIBUTING.md](CONTRIBUTING.md)).

## License

All rights reserved. The source is public so you can read it and check what the app does. The releases are free to download and use on your own PCs, for personal use. You can't copy, modify or redistribute the code or the exe without permission. That's so nobody can re-upload a changed exe under this name. Details in [LICENSE](LICENSE).

The app's sounds are made from numbers by [tools/tones.mjs](tools/tones.mjs), with no recordings from anyone else.

Not affiliated with Valve. Counter-Strike and Steam are trademarks of Valve Corporation.

<br>

<p align="center">
  <b>Keep your home IP out of their logs.</b>
</p>

<p align="center">
  <a href="https://github.com/Sepd0x/pickroute/releases/download/v1.2.2/Pickroute.exe">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/assets/download-button-dark.svg">
      <img src="docs/assets/download-button-light.svg" alt="Download for Windows" width="284" height="56">
    </picture>
  </a>
  <br>
  <sub>If the app helps you, a star on GitHub (top right) helps other players find it.</sub>
</p>

<img src="docs/assets/line-sweep.svg" alt="" width="100%" height="4">
