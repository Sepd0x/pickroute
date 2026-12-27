# Privacy and security

What Pickroute sends where, what it does with admin rights, and what it can't protect you from. This page describes the code in this repo; if they ever disagree, the code is right and this page is a bug ([open an issue](https://github.com/Sepd0x/pickroute/issues)).

No software is risk-free, and this app runs as admin. Read this, [check your download](../README.md#check-your-download), and decide for yourself.

## What leaves your PC, and to whom

There's no account, and no server of ours keeps your IPs (Cloudflare, which runs our server, sees the IP of each request, like any website). The app talks to these services, all over HTTPS with normal certificate checks (the app never turns them off):

| Service | When | What it receives |
|---|---|---|
| api.ipify.org, ipv4.icanhazip.com, checkip.amazonaws.com | Measuring your home IP | Your home IP (it's where the request comes from) |
| 1.0.0.1 (Cloudflare, `/cdn-cgi/trace`) | Measuring the phone's IP | The phone's IP. A firewall rule keeps the app's requests to 1.0.0.1 on the phone connection |
| ipwho.is | Showing the carrier and city of an IP | **The IP being looked up**: your home IP, and the phone's IP. Each one is asked only through its own connection (home through home, phone through phone), so ipwho.is never sees both coming from one place. A home IP the app only remembers (not measured just now) is never sent |
| api.steampowered.com | Regions (Valve's relay list, no key); bans and profiles if you add a Steam Web API key; Profiles sign-in; Steam's state and CS2 matchmaking's when you run the Network test (with your key, if you added one) | The key in the request, if you added one; your Steam login and the password encrypted with Steam's own key, only when you sign in on the Profiles page |
| steamcommunity.com, login.steampowered.com, Steam's picture servers (`*.steamstatic.com`) | Account profiles, avatars and bans; profile changes on the Profiles page; the profile of a player you flag or follow on Servers (every 2 minutes while you follow one); a game's achievement pictures when you open it on Achievements | Public profile and picture requests; for accounts you signed in to on Profiles, that account's Steam session |
| dl.google.com | The ADB phone tool: Phone setup downloads it by itself once you pick automatic control and your Android phone is plugged in (never for an iPhone, USB tethering by hand or the hotspot, and not while the PC is on the phone's mobile data, where it waits for Install); Install on the Phone page does it too | A normal download |
| stats.cs2ipchanger.workers.dev (the same Worker) | Update check, since 1.1.0: an anonymous signal with no ID to check for updates, and now and then while the app is open (off with Settings > Updates > Count my daily update check; the whole check with Check for updates) | The channel (stable or test), with no version, ID, body or cookies. It answers with the newest tags; no IP, country or version is kept ([The update check](#the-update-check)) |
| api.github.com, github.com | Update check when the count is off, once a week, when you check by hand, when our server doesn't answer or for a second check on the same UTC day when the app opens; the update's download always; Settings > About > Check this file, only when you press it (also with the update check off) | A normal request; release files come from GitHub's download servers. Check this file asks for the `.sha256` and `.sig` of your version, so the address says which version you have |
| raw.githubusercontent.com | From 1.2.0, the [project config](#project-config), once a day at most (an hour later again when GitHub doesn't answer), only with Check for updates on and Count my daily update check off | `GET` of the file `config/pickroute-config.sig` in this repository, with no version, ID, body or cookies |
| stats.cs2ipchanger.workers.dev (Cloudflare Worker, source in [`worker/stats`](../worker/stats)) | Usage stats with a random install ID and no name, only if you accept them at the first start (the question comes before any usage stats are sent; Don't send there or Settings > Send usage stats any time) | What's listed in [Telemetry](../README.md#telemetry). Never IPs, servers, accounts or names |
| stats.cs2ipchanger.workers.dev (the same Worker) | Feature ideas (Log > Feature ideas), with the usage stats on or off: the list when you open it; an idea or a vote only when you press its button | The list: nothing but the request. An idea or a vote: the app version, the text (links, e-mails, IPs and long numbers replaced first) or the idea's number, and a random ID made only for ideas, not the usage stats one; the server keeps a hash of it so a PC votes once ([Feature ideas](../README.md#feature-ideas)). No IP, country, name or account |
| stats.cs2ipchanger.workers.dev (the same Worker) | A crash report, since 1.2.0: only when the app closed by itself and you press Send on the question at the next start, whether the usage stats are on or off ([Crash reports](#crash-reports)) | The report exactly as you saw it, with the app's version, the kind of crash and its type and place. No install ID; no IP or country kept |
| stats.cs2ipchanger.workers.dev (the same Worker) | Report a problem, since 1.2.0: only when you press Send report on the form's second step, whether the usage stats are on or off ([Report a problem](#report-a-problem)) | What you wrote, Problem or Idea, the app's and Windows' versions, a random ID made only for the form, a random token made only for that report (from 1.2.4, for the developer's reply in the Log) and, if ticked, the diagnostics .zip and a contact you typed. No usage stats ID; no IP or country kept |
| stats.cs2ipchanger.workers.dev (the same Worker) | Did Pickroute work on this phone?, since 1.2.0: only with the usage stats on, once per phone and way of connecting, when you press Yes or No | The phone's brand and model, Android version and how it is connected, Yes or No and, with No, the setup step. No ID and no country ([TELEMETRY.md](TELEMETRY.md#did-pickroute-work-on-this-phone)) |
| stats.cs2ipchanger.workers.dev (the same Worker) | Test under load on the Network test page, only when you press it | Up to 16 MB down and up through the phone, then up to 48 MB through home: zeros, with no version, ID or body worth anything; nothing kept. The two runs come a few seconds apart from the phone's IP and your home IP, so Cloudflare, which sees each request's IP, can tell they are one PC |
| stats.cs2ipchanger.workers.dev, from the website (not the app) | Each page of the website you open, and a click on Download. Never with Do Not Track or Global Privacy Control on | The page, the name of the site you came from, visit or Download, and the country Cloudflare works out, added into counts per day. No cookies, no ID, no IP |
| stats.cs2ipchanger.workers.dev/get, a download link (not the app) | A click on a Download link that says where it was put: the website's buttons when the counter above is on and our server's answer says it has this link; links put elsewhere (GameBanana, a guide, a video) | The place the link names, from a fixed list (anything else is counted as "other"), added into one count per day, then a redirect straight to the exe on GitHub. No cookies, no ID, no IP, no country, no browser details. Not counted with Do Not Track or Global Privacy Control on, from link previews and bots, or from hosting networks. Cloudflare sees the request's IP to deliver it, like any website. With our server down or without that link, the website's buttons go straight to GitHub; the README's always do |
| Discord, the app on your PC (its local pipe, not the internet) | Only with Show CS2 on Discord on (off by default) | What the Discord page shows: that you play CS2, the mode and since when, and with their own switches the map and the server's name (never its address). Discord shows it to everyone who can see your profile, also people in Discord servers you share. With Hide usernames on (or while OBS or Streamlabs is open with that switch), the map, the server's name, the time and "Community server" never go, whatever the Discord page says (the moment OBS or Streamlabs opens, not at the next update) |
| discord.com | Only with your own Discord Application ID typed under Discord > Advanced: once, when the Discord page shows it | `GET` of that application's public name, so the preview shows the name Discord will show. Nothing about you |
| catbox.moe | Only when you pick a picture with Upload image on the Discord page and press Upload on the question that follows | The picture, without its name, place or camera. It goes to this free image host so Discord can show it, and anyone with its link can see it |
| sepd0x.github.io (Pickroute's site) | Only with Show CS2 on Discord on: once per picture of the Discord page you picked (Route, Servers, the shield, No image) | A request for that picture, to know the site serves it, so Discord never gets a link that doesn't work. Nothing about you |

Pings and A2S queries go to the game servers in your list and to Valve's relays, through the phone (through home in No phone mode). Links like Leetify or csstats.gg open in your browser; the app itself doesn't contact them.

DNS: names like `ipwho.is` are looked up by Windows' normal DNS, which is your home router or provider unless you're in Whole PC mode. Your provider can see that a lookup of `ipwho.is` happened, not the phone's IP (that goes inside HTTPS).

## Usage stats: who, why, for how long

- **Who keeps them:** the author of this project (Sepd0x on GitHub). Contact: [GitHub issues](https://github.com/Sepd0x/pickroute/issues) (don't paste your install ID there).
- **What for:** finding and fixing bugs and making the app better. Never sold, shared or used for ads.
- **Legal basis:** your consent (GDPR art. 6(1)(a)). The app asks before it sends any usage stats, you can change your answer any time in Settings > Send usage stats, and Delete my stats removes what was kept. Off: no usage stats are sent (or counted), and the app works the same (the update check is apart: [The update check](#the-update-check)).
- **Where:** Cloudflare processes and stores them for the project.
- **How long:** rows with an install ID are deleted after 90 days. Counts added up for everyone with no ID (the click map, the setup report, the website counter) stay. A copy of the database made before a change to the server, and Cloudflare's own restore points, keep what they hold until they are deleted in turn.
- **Your rights:** Settings > Delete my stats deletes everything kept under your ID in the database: the request is taken at once and the rows go in the minutes after it (a long history, months of daily use, can take a few days; copies made before keep it until they go, see How long). Votes on feature ideas have their own Delete my votes, and crash reports and Report a problem reports have no ID to find them by (they go after 90 and 30 days). Delete my stats doesn't reach a reply conversation either: the contact you left goes after 30 days or when the conversation closes, and the conversation 90 days after its last message. For anything else (what is kept, a correction), open an issue. You can also complain to your data protection authority.
- **The website** counts visits and Download clicks with no cookies and no ID, only as counts per day, and sends nothing with Do Not Track or Global Privacy Control on. GitHub Pages, which hosts it, keeps its own logs.
- **Download links** that say where they were put (`/get?from=readme`, `from=gamebanana`...) are counted per day and place only, so we can see which places bring people. A click is not a download or an install, and nothing ties it to a person or to the usage stats. Those counts stay, like the website's.

## Crash reports

- **When:** only after the app closed by itself (an error in its code, a crash in a DLL, a window that stopped responding). The next start asks, with **Send** and **Don't send** side by side and the whole report under them. Closing the question or <kbd>Esc</kbd> is Don't send. Nothing is asked after a power cut, a Windows restart or the app being ended in Task Manager.
- **What it holds:** what happened and where in the app's code, Windows' own record of the crash for this app, the app's and Windows' versions, the screen that was open, how long the app had been open, and whether CS2 was open and protection was on. Field by field in [TELEMETRY.md](TELEMETRY.md#crash-report).
- **What it never holds:** your Windows user and PC name, folders with your name, IPs, MAC addresses, SteamIDs, logins, Steam and player names, e-mails, keys and sign-in tokens, carrier, city and Wi-Fi name. They are taken out before you see it, and you see every line that would go.
- **Only with Send:** Don't send sends nothing. Send sends that report once, whether the usage stats are on or off. It has no install ID. Its type and place in the code also go in the usage stats' error counts (with your ID, when the stats are on), so on a day with few crashes the two could be matched.
- **If it can't get there:** the app keeps the text you saw in `SRT_Dados` and tries again at the next start, up to 3 times within 7 days, then deletes it.
- **Who keeps it, and for how long:** the author of this project, on Cloudflare, only to find and fix the crash. Legal basis: your consent (GDPR art. 6(1)(a)), given by pressing Send. The server deletes each one after 90 days. So that a report the app sends again is counted once, it also keeps a hash of each one for 8 days. Because it has no ID, a report can't be found again as yours to delete it sooner.
- **On your PC:** either answer removes the question. The app's errors, and each report, also stay in `crash.txt` in `SRT_Dados` (the last 64,000 characters), for Log > Save bug report, which never sends anything by itself.

## Report a problem

- **When:** only when you press **Send report** on the second step of Log > Report a problem, after the form showed you what goes (Show technical details: every field and every file in the .zip). Cancel, <kbd>Esc</kbd> or closing it sends nothing. It works whether the usage stats are on or off.
- **What it holds:** Problem or Idea, what you wrote, the app's and Windows' versions, a random ID made for the form and, if you leave Attach diagnostic files ticked, the .zip of Save bug report (at most 1 MB). Field by field in [TELEMETRY.md](TELEMETRY.md#report-a-problem).
- **What it never holds:** your current home IP, the API key, logins, Steam and player names, SteamIDs, e-mails, Wi-Fi names and your Windows user, in the text or the .zip; and in the .zip's settings, nothing you wrote on the Discord page (your lines, button links, picture links, your own Application ID, saved presets). CS2's console goes as its network lines and its ping table to Valve's regions only, never chat. The .zip still has other IPs a bug report needs (the phone's, servers'), and older log lines can still hold a home IP you had before: look at it with View diagnostic files before you send it.
- **Who keeps it, and for how long:** the author of this project, on Cloudflare (the same database as the usage stats; no other service), only to fix problems and weigh ideas. Legal basis: your consent (GDPR art. 6(1)(a)), given by pressing Send. Only the developer can read it. Kept 30 days, then deleted. No IP and no usage stats ID in a report. The server limits how many reports it takes a day. Without an ID, the server can't find a report again as yours to delete it sooner; from 1.2.4 your PC keeps a token for each report, but only to ask for replies (below), and the report still goes after 30 days. Cloudflare's own restore points keep what they hold until they are deleted in turn, as for the usage stats.
- **Replies, from 1.2.4:** each report goes with a random token made for it alone; the server keeps only a hash of it, and the app keeps the token in `feedback.json`. With it, at most once a day and only while a report you sent in the last 90 days is open, the app asks for the developer's reply and shows it on the Log page, as plain text. You can answer up to 3 times. A conversation is kept 90 days after its last message. A contact (an e-mail or a Discord name) goes only when you tick Let the developer contact me, and is deleted after 30 days or when the conversation closes. Reports sent before 1.2.4 had no token, so they can't be answered. Field by field in [TELEMETRY.md](TELEMETRY.md#replies-from-the-developer).

## The update check

- **What:** Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates, and now and then while it's open. Turn it off in Settings > Updates > Count my daily update check. It is not part of the usage stats, so Don't send doesn't stop it; the whole check turns off with Settings > Check for updates. Field by field in [TELEMETRY.md](TELEMETRY.md#update-check).
- **Why our server:** GitHub's API allows 60 requests an hour per IP, and mobile data puts many people behind one IP.
- **Legal basis:** legitimate interest (GDPR art. 6(1)(f)): an anonymous signal with no ID that the app sends to check for updates, and now and then while it's open, with its own switch. For the ePrivacy rules (art. 5(3)), the app reads nothing from your PC for it beyond the channel (stable or test), which the check needs.
- **Kept:** the server keeps only totals, with no IP and no ID.
- **The project config rides on the same answer** (from 1.2.0): nothing more is sent for it. See [Project config](#project-config).

## What stays on your PC

Everything is in `SRT_Dados` next to the exe, a folder only admins can change. From 1.2.0 only admins, SYSTEM and your own Windows account can read it too (before, installed in Program Files, every account on the PC and Store apps could read it): the app sets that at each start, as admin, when it runs from a folder only admins can change:
- settings, servers, accounts list, ban marks, flags, logs (they hold your home IP, Steam names and servers; Settings > Delete log files removes them, and names any file another program keeps open so you can try again);
- the Steam Web API key, encrypted with Windows DPAPI for your Windows user;
- Profiles sign-ins: a Steam sign-in token per account (never the password), encrypted with DPAPI, in a folder only Administrators and SYSTEM can open, so a program of yours without admin rights can't read it;
- config backups and snapshots;
- after a crash: `crash.txt` (the app's errors as they happened, and each report), the report waiting for your Send or Don't send (`crash-report.json`) and a report you sent that hasn't got there yet (`crash-send.json`); the last two are cleaned as in [Crash reports](#crash-reports);
- from 1.2.0, the last good [project config](#project-config) (`project-config.json`) and the project notices you put away (`project-notices.json`);
- from 1.2.0, the copy of the Report a problem .zip that View diagnostic files saves (`Pickroute-report-*.zip`, only the latest one is kept);
- from 1.2.0, `game-state.json`: the token and port for [CS2 match info](#cs2-match-info-game-state-integration) and the cfg folders the app wrote to (nothing CS2 sends);
- from 1.2.6, only after Windows blocked an update you clicked: `update-retry.json`, with that version, its SHA-256, when it was tried and how many times.

`C:\ProgramData\Pickroute` holds the copy of ADB the app runs, the Windows files the exe unpacks, and nothing personal.

Save bug report writes a `.zip` to your Desktop and sends nothing (to send the same .zip to the developer, use Report a problem). It leaves out your current and last home IP, the API key, logins, names, SteamIDs, e-mails, Wi-Fi names and your Windows user. Older log lines can still hold an older home IP: look through the zip before you post it.

## Why it needs admin, and what it does with it

Routes and firewall rules are system settings that only admins can change. Because it runs as admin, the app:
- only starts from a folder that programs without admin rights can't change (`C:\Program Files\Pickroute`); started from Downloads it offers to install itself there and doesn't run;
- loads Windows DLLs only from System32, and runs `netsh`, `powershell`, `schtasks` and `mmc` only from System32;
- copies ADB to an admin-only folder and runs it only if Google's signature checks out;
- writes files in folders other programs can change (Steam's `userdata`, your Desktop) by handle, checking where each file really is, so a folder turned into a link while the app writes can't send the write or a delete somewhere else (a Desktop that already is a link is followed, as Windows does: the bug report zip goes where it points);
- opens programs you add to Open with CS2, links and Explorer as you, never with its admin rights;
- listens for [CS2 match info](#cs2-match-info-game-state-integration) only on 127.0.0.1, with a token, and reads nothing from it but a few fields of JSON.

## CS2 match info (Game State Integration)

From 1.2.0 the app writes `gamestate_integration_pickroute.cfg` in CS2's cfg folder (`...\game\csgo\cfg`). It is CS2's own Game State Integration, the file Valve made so programs can follow a match without reading CS2's memory. CS2 reads it when it starts.

- **What CS2 sends:** the map, the mode, the match phase (warmup, live, half time, game over), the round number and phase, the score of each side and which side won the round. The file asks for nothing else: no player, no Steam ID, no names, no positions, no other players.
- **Where it goes:** to `http://127.0.0.1:<port>/` on this PC only. The port is 33733, or one Windows picks when that one is taken (the file then says the new one, and CS2 uses it from its next start). The port is held for the app alone, so no other program can listen beside it.
- **What the app takes:** only `POST /` from this PC, with the token, up to 64 KB (sent whole or in chunks, counted the same way), sent within 5 seconds, at most 4 at once and 20 a second. A request with an Origin, Referer or Sec-Fetch header (a web page), a Host that isn't this PC, a compressed body, both a length and chunks at once, or JSON it can't read is refused, and the Log says why once (never what was in it). The token is 32 random bytes made for your install, kept in `game-state.json` and in the cfg file, and checked in constant time before anything else is read.
- **What the app does with it:** the map for Discord's {map}, the score for {score} (only with Share the score on, and never while Hide usernames is on), stopping games that idle when a match starts, and a line in the Log when a match starts and ends. It stays in memory while the app runs; nothing CS2 sends is written to the disk or leaves your PC. CS2's console log is still where the server and the kicks come from.
- **Turning it off:** Settings > Steam and CS2 > CS2 > Read live match data from CS2 (`GameStateOn` in `settings.json`). Off, the app deletes the file from CS2's cfg folder and stops listening. Remove Pickroute (either choice) and `--restore` delete it too, from every cfg folder the app wrote to. The project config can also turn it off.
- **Limits:** a program of yours that can read CS2's folder can read the token and send the app a made-up match. That can only change what Discord shows or stop an idle game; it can't reach the network settings or run anything. The app writes the file by handle, and a cfg folder reached through a link or junction is left alone.

The whole app runs as admin today, the window included. Only a few things need it: writing Firewall rules, adding and deleting routes, the phone adapter's metric (Save mobile data), and installing, updating and removing the app. Reading the rules, the routes and the adapters doesn't. All of the network writes already go through one place in the code, so they can move to a small Windows service of their own, with the window running as you. Until that is released:
- the .NET environment variables of your user can still reach the first start (see Known limits);
- the bug report zip and the Desktop shortcut are written as admin in your folders (see Known limits);
- the language and icon setup at start loads parts of WPF before the app has moved its unpacked DLLs to an admin-only folder. No DLL from the unpacked folder is known to load that early, but it isn't proven either.

With the service, the window and everything it writes in your folders run without admin, and the service has no window, no WPF and none of your user's environment.

## Why an antivirus may flag it

Heuristics look at what a program can do, not why. Every sensitive thing the app does, and what for:

| What it uses | What for |
|---|---|
| Windows Firewall (COM `HNetCfg.FwPolicy2`) | The kill switch, the CS2 lock, the Regions block and the block on servers that banned the IP you have now: outbound rules named `Pickroute - ...` (`ServerRouteTool v9 - ...` before 1.0.0; the app renames them by itself) |
| `netsh interface ipv4 ... route` | Routes that send your servers (or the whole PC) through the phone |
| PowerShell `NetTCPIP\Set-NetIPInterface` (module loaded by full path) | Keeps the rest of the PC off the phone's mobile data, and undoes it |
| `GetExtendedTcpTable`, `SetTcpEntry` | Closes Steam's own connections so Steam reconnects through the phone after an IP change. Steam only, never CS2 |
| `IcmpSendEcho2Ex` | Pings to Valve's relays and servers |
| `OpenProcess` with `PROCESS_QUERY_LIMITED_INFORMATION` or `SYNCHRONIZE` only, `NtQueryInformationProcess` | Finds where `cs2.exe` is installed, reads its command line (to know if it writes its console log) and knows when Steam closes. The app never reads or writes CS2's memory and never injects anything |
| `Process.Kill` on `cs2.exe`, `steam.exe` | Closes CS2 or Steam when you switch account or restart Steam through the phone. It asks first, also when a new Steam account logs in and Steam has to restart once to take CS2's launch options. Two exceptions: Next account, and Change IP & rejoin after a ban, close CS2 straight away, and so do the automations you turned on |
| Registry `HKCU\Software\Valve\Steam` (`AutoLoginUser`, `RememberPassword`) | Switches the Steam account, the same keys Steam's login screen sets |
| `schtasks` (scheduled task "Pickroute") | Start with Windows, only if you turn it on and only for the installed copy. The task runs `Pickroute.exe --logon-start` as the SYSTEM account at your sign-in; that start only opens the app in your session with your admin rights (`WTSQueryUserToken`, `CreateProcessAsUser`) and ends |
| `powershell.exe` (System32), once, after Remove | Waits for the app to close, then deletes the files it still used, one by one (never a folder with what is in it) |
| `MoveFileEx` (delete at restart) | Remove: only a file Windows still holds after that is deleted at the next restart |
| Registry `HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\Pickroute` | The installed copy's entry in Windows Settings > Installed apps. Remove deletes it |
| `Shell_NotifyIcon` | The icon next to the clock |
| `RegisterHotKey` | Your hotkeys. Not a keyboard hook and not a keylogger. Like any hotkey, another program running as you can press it for you (as Stream Deck or AutoHotkey do), the same as it can use the command pipe: it can switch account or change IP, never turn protection off |
| Service Control Manager (read, status only) | Whether the Base Filtering Engine and Windows Defender Firewall services are running, before protection shows as on |
| WMI `root\SecurityCenter2` (read) | Only when Windows Firewall is off: which antivirus firewall took over, to tell you |
| `WinVerifyTrust` | Checks that `adb.exe` is signed by Google |
| `SetDefaultDllDirectories`, a DLL import resolver | Loads Windows DLLs from System32 only |
| Process start of itself | Restarts itself with safe settings, installs itself to Program Files, or starts a signed update (first created paused with `CreateProcess` and ended at once, to know whether Windows lets it start) |
| Clipboard | Writes when you click Copy, when a link couldn't open (the link, so you can paste it) and after Join anyway (the command that joins the server from CS2's console). Reads it when you paste, or when you open Add crosshair or Import preset, to fill in a code that is already there |

Not used anywhere: `WriteProcessMemory`, `ReadProcessMemory`, `CreateRemoteThread`, `VirtualAllocEx`, keyboard hooks, screen capture, services or drivers.

## Updates

The app installs an update only if the exe matches the release's SHA-256 and that `.sha256` file is signed with the project's own key, which never goes to GitHub. The signed message includes the version, so an older release can't come back under a newer tag. Every release exe is built by GitHub Actions from this source and has a [build attestation](https://github.com/Sepd0x/pickroute/attestations).

Before it replaces anything, the app asks Windows whether it lets the new exe start: it creates the process paused and ends it at once, so none of its code runs. If Windows (Smart App Control) says no, nothing changes, and the app keeps the checked exe and asks again later: a few minutes after the next start, then every 12 hours at most, for up to 7 days, and only for a version you clicked Update for. Each time it asks GitHub again for the latest release, its `.sha256` and its signature, and checks the file again; what it kept only says when to ask. Once Windows says yes, the app installs that version by itself, without a new click, and only with protection off, no game open, nothing in full screen, its window not in front and nothing going on; otherwise it tells you once and leaves it to the Update button. With Check for updates off it doesn't ask.

## Project config

From 1.2.0 the answer to the update check can carry a small config in a header (`X-Pickroute-Config`). It exists so a part that broke can be turned off in hours, instead of waiting for everyone to update. What makes it safe is how little it can do:

- **Only turns off, from a fixed list:** Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, CS2 match info, and in versions after 1.2.0 also Automations, the automations about the server you are on and Steam cleanup. It never turns anything on. It has no way to touch protection, the kill switch, routes, firewall rules, `--restore` or Remove, to run code or open a link, or to stop the app from opening. A stolen key could only turn those parts off and write a notice.
- **Signed on the maintainer's own PC**, with a key of its own (not the release key), by [`tools/config-key.mjs`](../tools/config-key.mjs). The server holds no key and only hands the bytes over, so someone who got into the server's account couldn't sign one.
- **Checked before it counts:** ECDSA P-256 signature, a number that only goes up (an older block can't come back), a date it expires (60 days at most; then everything is as it came), 8 KB at most. Fields the app doesn't know are left alone.
- **Said, not hidden:** where a part is off the app says "Turned off by the project" and why. Every change goes in the Log, for example "Project config 12: Idle turned off".
- **Kept on your PC** in `project-config.json` (the last good block, checked again at each start), so it works without the network. Notices you put away with Got it are in `project-notices.json`.
- **Notices:** a security notice shows as a band at the top of the window and can't be turned off. Other notices are one a week at most, never while CS2 is open, and each shows until you click Got it. No pop-ups, no Windows notifications.
- **Who gets it:** every copy with Check for updates on. With Count my daily update check on it comes with our server's answer; with the count off the app reads the same block once a day from `config/pickroute-config.sig` in this repository on GitHub (raw.githubusercontent.com), with nothing in the request but the file's address, under the same rules. With the update check off, nothing is asked.

## Data updates

Signed data the app already knows how to read, never software: parts turned off (the same list as above), numbers within limits
built into the app, and entries added to the lists that change with Valve and Steam. Read once a day from
`https://sepd0x.github.io/pickroute/data/v1/` with Check for updates and Data updates on (only `GET`s of those files, nothing about
you), checked with a key of its own, its files' SHA-256 and sizes, its versions and expiry, never older than the newest taken, and
never applied during a match. Kept in `%ProgramData%\Pickroute\data-updates`, where only admins can write. Data updates can't install
software, run scripts or change the Pickroute executable. The details, and every revision: [DATA-UPDATES.md](DATA-UPDATES.md).

## Known limits

- **Programs you already run with admin rights** can do anything on your PC, this app included. The protections above are against programs without admin rights.
- **Environment variables set for your Windows user** (the .NET profiler ones) can load a DLL into the first process before the app's own code runs. The app restarts itself without them, so the window and everything after is clean, but that first moment isn't. Nothing inside the app can close this, because it happens before the app's code runs.
- **Files the app writes in your own folders, as admin.** Save bug report writes its zip to the folder your Windows user settings call the Desktop, and Install puts a shortcut to the app on that Desktop (the Start menu one is in the folder for all users, which only admins change). The zip goes by handle and checks where the file really is; the shortcut is saved by Windows' shortcut API, by name, as a `.lnk.tmp` that is then renamed. A Desktop that your settings point somewhere else is followed, as Windows does, even to a folder only admins can change, and a program of yours could swap the folder for a link while the shortcut is written. What is written is always the same kind of file (the report zip, a shortcut to the app), never a program.
- **Started as admin from Downloads**, Windows and .NET load some DLLs from the exe's folder before the app can check anything; this is why it only runs from Program Files. Keep Downloads clean of DLLs you don't know.
- **The kill switch needs Windows Firewall on.** A third-party firewall that turns it off, its service stopped, or a work or school group policy that ignores local rules leaves the app without one. The app checks all three before it shows Protected, says which one failed and never shows green over it.
- **IPv6 isn't routed through the phone.** CS2's game traffic is IPv4; in Whole PC mode IPv6 is blocked while the phone is connected, so it can't leave from home then.
- **Steam's web sign-ins on the Profiles page** use your normal connection outside Whole PC mode.
- **The usage stats** reach Cloudflare from your IP, like any website; the Worker gets only the country and stores no IP (it uses the IP only to slow down floods, and never writes or logs it). For a report sent from the app (Report a problem) it keeps, until the next day, a short mark made from the IP and the day (16 bits, which thousands of addresses share), only to limit how many reports one sender can send in a day. The daily report about your setup (Windows language, window and scale bands, Windows build, phone brand and Android version, 4G/5G) has no ID and the Worker doesn't read its country: it is only added into counts per day, with nothing that points at the usage report (on a day with very few installs a count can still be one person's). From 1.2.0, **Did Pickroute work on this phone?** (one line with Yes and No at the end of Phone setup and on Connection, only with the usage stats on, once per phone and way of connecting) sends its answer the same way (the phone's brand and model as its maker names them, Android's main version, USB, hotspot or iPhone over USB, the answer and, with No, the Phone setup step), with no ID and no country, only into counts per day; never the phone's serial number, IMEI, name, carrier, Wi-Fi or any IP. The line shows what goes before it goes, and the site lists only models with 3 answers or more. The usage report goes 20 seconds after the start, every 30 minutes while the app is open (when something new was counted), before the PC sleeps, when Windows signs out or shuts down, and at close. Its ID is random and kept per install since beta.9: that makes it pseudonymous (one install's reports link up), not anonymous. Nothing in them names you, but your setup can be rare enough to tell your install apart, and Cloudflare sees each request's IP and time: so each report is kept with its hour, never the exact time, and its rows in no order that follows the requests. Settings > Delete my stats deletes everything kept under it, and rows with an ID are deleted after 90 days anyway. Numbers that could tell installs apart (ping, jitter, session length, install age, list sizes) go in rough bands.
- The exe isn't code-signed with an Authenticode certificate, so SmartScreen may warn you.
