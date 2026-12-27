# What the usage stats send, field by field

Pickroute sends usage stats only if you pick **Send stats** at the first start, or **Send usage stats** in the install's Setup options step (or turn on Settings > Privacy > Send usage stats later). The question opens with: "If you choose to send usage stats, Pickroute sends them when it opens and closes and every 30 minutes while it's open, so bugs get found and fixed."
**Don't send**, <kbd>Esc</kbd> or closing the question sends no usage stats, and the app works the same. The update check's
anonymous signal is apart from the stats: [Update check](#update-check), at the end. Settings > Privacy >
**See what is sent** shows the next report exactly as it would go out, and when the last one went. Why the stats exist, who
keeps them, for how long and how to delete them is in [README > Telemetry](../README.md#telemetry) and
[the privacy page](PRIVACY-AND-SECURITY.md).

This page lists every field the app sends and every counter it can put in a report. It is checked against the code: a test
(`tests/EstatisticasGTests.cs`) fails when the app sends a field or a counter that has no line here, or when a line here names
one the app no longer sends. The server's side is in [`worker/stats`](../worker/stats) and the list of bands both sides use is
[`worker/stats/contract.json`](../worker/stats/contract.json).

Never sent, in any of these requests (the update check included): IPs (yours, the phone's or a server's), server names or addresses, Steam accounts,
logins, names or IDs, your carrier or city, players' names, file paths, the text of an error, or anything you typed.

## The report

20 seconds after the app opens, every 30 minutes while it stays open (only when something new was counted), before
the PC sleeps, when Windows signs out or shuts down, and when you close the app. At most one every 10 minutes (one more at close).
Fields with nothing to say are left out.

| Field | What it is | Example |
|---|---|---|
| `v` | The format's version | `1` |
| `id` | A random ID made once for this install, never from your PC, Windows, Steam or you. Delete my stats deletes what the server keeps under it and makes a new one | `"0123456789abcdef0123456789abcdef"` |
| `idk` | Says the ID is kept for the install (since beta.9), in the first report of each day | `"install"` |
| `app` | The app's version | `"1.1.0"` |
| `os` | The Windows version | `"10.0.26100.0"` |
| `mode` | The mode: `game` (Game only), `cs2open` (Whole PC while CS2 is open), `always` (Whole PC always) or `nophone` | `"game"` |
| `link` | How the phone was connected, the best seen since the last report: `usb`, `hotspot`, `other` or `none` | `"usb"` |
| `minutes` | Minutes the app was open since the last report (24 hours at most) | `31` |
| `dev` | Marks test builds | `false` |
| `exit` | The report was sent at close, sleep or sign-out, inside the 10 minutes | `true` |
| `clicks` | How many times each button, menu item and hotkey was used, by the name of its code, never by what is written on it | `{"ChangeIp_Click": 4}` |
| `counts` | The counters below | `{"app_start": 1, "tp_10_30": 1}` |
| `errors` | Errors as their type and the place in the app's code (`type`, `at`, `n`), never their message. A crash's type starts with `Fatal_`. Since 1.2.0 a DLL that couldn't load adds its file name to the place, never its folder (`unknown\|wpfgfx_cor3.dll`), and the start after the app closed by itself adds the summary of [the crash report](#crash-report): `Fatal_Native_<code>` at the module that failed, `Fatal_StackOverflow` (or the type .NET ended it with) at `unknown`, `Hang_ended` or `Hang_closed` at the screen and the method that was stuck, or `Unclean_Power`, `Unclean_Shutdown`, `Unclean_Restart`, `Unclean_Bugcheck` or `Unclean_Ended` at `windows`. A window that stopped responding for 5 seconds or more and then answered again is `Hang_5s`, `Hang_15s` or `Hang_60s` at the screen and the method | `[{"type": "IOException", "at": "Store.Save", "n": 2}]` |
| `heat` | Clicks on each page as a cell of a coarse grid (24 columns, rows of about 40 pixels down the page), whether the click hit nothing (`d`) or was a quick repeat (`r`). Since 1.1.1 a click on a button is sent as that button instead: the name of its Click handler in the code (the same name the `clicks` list has) and which of the buttons with that name it is, counted down the page; a click beside a list row's buttons (an account card, a server row) is sent as the row's first button and how far from it, in steps of 8 pixels. No text from the page, no account or server, and the number is never above 47. The server adds these up for everyone, with no ID | `[["regions", "c", "s3,5", 2], ["accounts", "c", "bAccSwitch.3", 1], ["accounts", "d", "bAccFav.0@-20,9", 1]]` |
| `screens` | Minutes with each page open while the window was on screen | `{"connection": 20}` |
| `paths` | How often people went from one page to another | `{"connection>regions": 1}` |
| `age` | How long ago the stats were first on here, in bands: `0`, `1`, `2-3`, `4-6`, `7-13`, `14-29`, `30+` days. First report of each day | `"2-3"` |
| `active7` | On how many of the last 7 days the app was open (the days stay on your PC). First report of each day | `3` |
| `settings` | On/off settings and the mode changed from how they come, by name only. First report of each day, or when it changes | `["CloseToTray", "Mode"]` |
| `regions` | The regions turned off on the Regions page, as Valve's public codes. First report of each day, or when it changes | `["fra", "mad"]` |
| `data` | Mobile data through the phone that day, in bands: `lt250m`, `250_500m`, `500m_1g`, `1_2g`, `gt2g` | `"500m_1g"` |

The server adds your country, as two letters, from the connection the report comes from (with a VPN, the VPN's country), and
whether that connection is a hosting or cloud network (yes or no only). It never keeps the IP or the network.

## Counters

Inside `counts`. Each one is a name and how many times it happened since the last report. Names that end in a band never carry
an exact number: the server refuses a name in a family below that isn't one of its bands. `<band>` is one of the values listed.

| Counter | What it counts |
|---|---|
| `app_start` | The app started |
| `start_auto`, `start_hand` | It started with Windows or by hand |
| `first_start` | The first start on this PC, on the day the stats question was answered with Send stats |
| `unclean_exit` | The last session ended without closing (a crash or a forced close) |
| `crash` | A crash that closed the app |
| `log_error` | An error line in the Log |
| `st_<band>` | Time from the start until the window is ready: `lt1`, `1_2`, `2_4`, `4_8`, `gt8` seconds |
| `tp_<band>` | Time from the start until Status first says Protected: `lt10`, `10_30`, `30_60` seconds, `1_3m`, `gt3m` |
| `tr_<band>` | Since 1.1.0, once per install and only when the stats were on from the first start: minutes from the first start until the first region rule: `lt2`, `2_10`, `10_30`, `30_120`, `gt120` |
| `firstprot_<band>`, `firstip_<band>`, `firstacc_<band>` | Since 1.2.0, once per install each and only when the stats were on from the first start (never after they were turned off): the time from the first start until Status first said Protected (`firstprot`), the first Change IP that gave a new IP (`firstip`) and the first account switch that logged in (`firstacc`), in bands: `lt10`, `10_60` minutes, `1_24h`, `1_7d`, `gt7d`. Never the date or the hour |
| `back_d2`, `back_d7` | Since 1.2.0, once per install each and on the same terms: the app was open again on the day after the first start (`back_d2`), and on the 7th day after it or a later one (`back_d7`). The days are your PC's; never the date |
| `sess_<band>` | How long a session lasted: `lt5`, `5_15`, `15_30`, `30_60` minutes, `1_2h`, `gt2h` |
| `scl_<page>_<band>` | How far down a page was scrolled on a visit: `0`, `25`, `50`, `75`, `100` percent |
| `fs_<page>` | The first page opened after the start |
| `servers`, `accounts`, `flags`, `open_with`, `open_with_admin`, `regions_blocked` | How many servers, Steam accounts, flagged players, Open with CS2 programs (and of those, how many as administrator) and turned-off regions there are, in bands: `0`, `1`, `2` (2 to 5), `6` (6 to 20), `21` (21 to 100), `101` (more). First report of each day, or when they change |
| `chk_<row>` | A row of the Checks panel is red when the report is made, by its short name: `egress`, `routes`, `cs2`, `kill`, `firewall`, `diff`, `data`, `quality`, `steam`, `pc`, `regions` |
| `leak_ok`, `leak_bad` | Run leak test passed or failed |
| `ss_<answer>` | Steam status was checked, and its answer only: `ok`, `net` (your connection), `steam` (Steam down), `cs2down`, `cs2slow`, `drops` (Steam on this PC keeps dropping), `unknown`. Never your Steam Web API key or how long it took |
| `bbph_<grade>`, `bbhm_<grade>` | A bufferbloat test through the phone (`bbph`) or the home network (`bbhm`), its grade only: `ap` (A+), `a`, `b`, `c`, `d`, `f`, `none` (not measured), `lim` (the speed test server asked to wait). Never the ping, the speed or the relay |
| `diag_<band>` | The connection diagnosis was run, with how many lines were red: `0`, `1`, `2_3`, `4p` |
| `diagk_<line>` | One count per red line of that diagnosis, by its short name: the Checks rows above plus `phone`, `vpn`, `dns`, `relays`, `steamstatus`. Never the text of the line |
| `ip_changed`, `ip_same`, `ip_no_network`, `ip_home_back` | Change IP gave a new IP, the same IP or no network, or the home IP came back on the phone's connection |
| `chg_air`, `chg_data`, `chg_retry` | A Change IP that gave a new IP used airplane mode or mobile data off and on, and whether it tried again for the jitter |
| `chgt_<band>` | How long that Change IP took: `lt5`, `5_10`, `10_20`, `20_40`, `gt40` seconds |
| `chga_<band>` | How many attempts it took: `1`, `2`, `3`, `4p` |
| `chgq_<band>` | The quality measured after it: `good`, `fair`, `bad` |
| `drop_<band>` | How many times the phone's connection dropped in a session: `0`, `1`, `2`, `3p` |
| `cable_hint` | The app said to check the USB cable (3 drops in 10 minutes) |
| `kick_seen`, `ban_seen`, `vpn_seen` | A kick, a ban or a VPN block seen in CS2's console log (never the server or the reason) |
| `join` | CS2 joined a server (only how many times, never which) |
| `cs2_start` | CS2 started while the app was open |
| `min_cs2`, `min_prot` | Minutes with CS2 open and with protection on, counted every 5 minutes |
| `m_<band>` | A CS2 match ended: `valve` or `comm` (community), `valve_lag` or `comm_lag` when it lagged, `home` when it was on the home connection. Never the server, the map or the time |
| `ping_<band>` | That match's ping through the phone: `lt30`, `30_50`, `50_80`, `80_120`, `gt120` ms |
| `jit_<band>`, `jitd_<band>` | Its jitter up and down: `lt5`, `5_10`, `10_20`, `20_40`, `gt40` ms |
| `late_<band>` | Its late messages: `0`, `lt1`, `1_3`, `3_10`, `gt10` percent |
| `loss_<band>` | Its lost packets: `0`, `1_10`, `11_100`, `gt100` |
| `rej_<band>` | Rejoin: `try`, `back` (back on the server), `wait` (the server was full and the app waited for a slot) |
| `upd_seen`, `upd_accepted`, `upd_declined`, `upd_failed`, `upd_done` | The update notice: seen (once per version, when it was shown in the window or as a Windows notification), accepted, declined, failed, done |
| `upd_blocked` | An update failed because Windows didn't let the new version start (a Windows policy error); `upd_failed` counts it too |
| `update_closed` | The app was closed (or Windows shut down) while an update you accepted was still downloading |
| `updfrom_<version>` | After an update, the version it came from (once) |
| `phone_setup_<step>`, `phone_left_<step>` | Where Phone setup stood when it was opened and when it was closed, by the step's name (like `tetheroff`) |
| `phone_btn_setup` | Connection's first button, Phone setup, was pressed before any phone was set up |
| `phone_hotspot_ask`, `phone_hotspot_ok` | Use the hotspot was pressed in Phone setup, and a hotspot was confirmed |
| `adb_auto`, `adb_ok`, `adb_fail` | Phone setup's own download of the phone tool (ADB) started, worked or failed. Since 1.2.1 it starts only on the automatic control way, once an Android phone is plugged in |
| `tour_safe_shown`, `tour_safe_check` | The first start's How Pickroute works page was shown (once, on a new install), and its Check this file was pressed |
| `tour_setup_network`, `tour_setup_player`, `tour_setup_everything`, `tour_setup_own` | Which pages the install's What goes in step picked: Only the network, CS2 player, Everything, or ticks changed by hand. Once, with the first start |
| `tour_whatsnew_shown`, `tour_whatsnew_open` | What's new was shown after an update (once per version), and one of its buttons was clicked. Never which one |
| `tour_door_shown`, `tour_door_<door>` | The first start's question was shown, and what was picked: `regions`, `phone`, `tour`, `later` |
| `tour_shown`, `tour_again`, `tour_done`, `tour_setup`, `tour_skip_<stop>` | The first-run tour was shown, opened again, read to the end (and Phone setup opened from it) or skipped at a stop (1 to 5) |
| `pitch_shown` | The note on Regions about the phone was shown |

The server keeps a few totals of its own made from the fields above.

## The 15-minute signal

Every 15 minutes while the app is open, with the stats on. The server keeps only the last one, not under the ID, and deletes it within a day or two.

| Field | What it is | Example |
|---|---|---|
| `v` | The format's version | `1` |
| `id` | The same install ID as the report | `"0123456789abcdef0123456789abcdef"` |
| `app` | The app's version | `"1.1.0"` |
| `mode` | The mode, as in the report | `"game"` |
| `link` | How the phone is connected now | `"usb"` |
| `screen` | The page open now, or nothing when the window is in the notification area | `"regions"` |
| `cs2` | CS2 is open | `false` |
| `prot` | Status says Protected | `true` |
| `tray` | The window is hidden in the notification area | `false` |
| `dev` | Marks test builds | `false` |

## The setup report

Once a UTC day, separate from the report and with **no ID and no country**, so nothing in it points at an install (on a day with very few installs a count can still be one person's).
The server keeps only how many reports said each value that day.

| Field | What it is | Example |
|---|---|---|
| `v` | The format's version | `1` |
| `app` | The app's version | `"1.1.0"` |
| `lang` | Windows' language, two or three letters | `"pt"` |
| `win` | The window's width in bands: `s` (under 1100), `m` (under 1500), `l` | `"m"` |
| `scale` | The screen's scale in bands: `100`, `125`, `150`, `175p` | `"125"` |
| `build` | The Windows build number | `26100` |
| `brand` | The phone's brand from a short list (never the model), or `other` | `"samsung"` |
| `android` | The phone's Android version, the main number only | `"14"` |
| `net` | The phone's network: `5g`, `4g`, `3g`, `2g` | `"4g"` |
| `dev` | Marks test builds | `false` |

## Did Pickroute work on this phone?

Since 1.2.0. Phones and ways of connecting differ a lot and only a few were tested, so the app asks one line,
**Did Pickroute work on this phone?** with Yes and No, never in a window of its own: at the end of Phone setup (when every step is
green and the app has checked the phone's connection, or when the same step stays red for 90 seconds) and on Connection under
Phone (once the phone's connection is checked). Only with the usage stats on, once per phone and way of connecting (Yes and Not
now put it away; after a No it is asked once more only when the connection works, so a phone that got there later counts too;
the list of phones already asked is kept in `SRT_Dados` only and never sent). The line says what goes before anything does, and nothing goes until
you press Yes or No. With **no ID and no country**, like the setup report: the server keeps only how many answers said each
combination that day.

| Field | What it is | Example |
|---|---|---|
| `v` | The format's version | `1` |
| `app` | The app's version | `"1.2.0"` |
| `brand` | The phone's brand as the phone gives it over ADB (`ro.product.brand`), or the maker Windows names on USB without ADB, lowercase. An iPhone is `apple` | `"samsung"` |
| `model` | The phone's model as its maker names it over ADB (`ro.product.model`), never the name you gave the phone. `iPhone` for any iPhone (the app can't read which one), `null` without ADB | `"SM-S918B"` |
| `os` | `android` or `ios` | `"android"` |
| `osv` | Android's main version over ADB, `null` without ADB and on an iPhone | `"14"` |
| `link` | How the phone is connected: `usb` (Android USB tethering), `hotspot` (the phone's Wi-Fi hotspot) or `iphone_usb` (an iPhone's Personal Hotspot over USB) | `"usb"` |
| `ok` | Yes (`true`) or No (`false`) | `false` |
| `step` | With No only, the Phone setup step it was at, by its short name (as in `phone_setup_<step>` above, `hotspot` for the hotspot's own row), or `done` when every step was green. `null` with Yes | `"tetheroff"` |
| `dev` | Marks test builds | `false` |

Never sent with it: the phone's serial number, IMEI, name, carrier, Wi-Fi network, battery or any IP. The server publishes the
totals only for models with 3 answers or more, with no day, for the site's list of phones that work. Each
day's counts are deleted after 400 days.

## Delete my stats

Only when you click Settings > Delete my stats. The server deletes every row kept under the ID, and the app
makes a new one. The request is answered at once: the server writes the ID down and deletes its rows in small steps, starting within
minutes (a long history can take a few days). If the new ID can't be saved on the PC (`SRT_Dados` can't be written), the app says so and sends nothing until
it is saved, so a restart can't go back to the old ID. It doesn't reach the reply conversations of Report a problem, which have no ID:
see [Replies from the developer](#replies-from-the-developer) for when they go.

| Field | What it is | Example |
|---|---|---|
| `v` | The format's version | `1` |
| `id` | The install ID to delete | `"0123456789abcdef0123456789abcdef"` |
| `app` | The app's version | `"1.1.0"` |

## Update check

Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates, and now and then while it's open. Turn it off in Settings > Updates > Count my daily update check.
It goes to the project's server (`stats.cs2ipchanger.workers.dev`), since 1.1.0. It is not part of the usage stats, so it goes with Don't send too (on for a new install, and for an install from
before 1.1.0 whose stats were on; off for one that had said Don't send). No IP and no ID are kept.

Only the query below, with the app's constant User-Agent (`Pickroute/0.1`, the same for every version): no body, no cookies, no ID, no
version. The server answers with the newest tags only (`{"stable":"v1.1.0","test":"v1.2.0-beta.1"}`); the app checks them, never
takes a version equal to or older than its own, and makes the GitHub links itself, so the download, its SHA-256 and its signature
are checked exactly as before. The release notes never come from this server. From 1.2.0 the answer can also carry the project config in a header
(`X-Pickroute-Config`), signed on the maintainer's PC; nothing more is sent for it ([Project config](PRIVACY-AND-SECURITY.md#project-config)).

| Field | What it is | Example |
|---|---|---|
| `ch` | The channel asked for: `stable`, or `test` with Get test versions on | `stable` |

With the count off, a check by hand, once a week, or when the server doesn't answer, the app asks GitHub instead.
The automatic check runs 24 hours after the last daily one; from 1.2.4 also when the app opens and the last check (on a new UTC day,
the last daily one) is 12 hours old. That check at start goes to GitHub when the last daily one was on the same UTC day; it and a
check by hand don't move the next daily one, so the server counts at most one check a UTC day per install.

## Crash report

To the same server, since 1.2.0. Not part of the usage stats, and only when you say so: when the app closed by
itself, the next start shows the whole report, in English, with **Send** and **Don't send** (the same weight; closing the window or
<kbd>Esc</kbd> is Don't send). It goes only with Send, whether the usage stats are on or off, and either answer removes it from
`SRT_Dados` (`crash.txt` keeps a copy on your PC, for Log > Save bug report). With Send, the text you saw waits in
`crash-send.json` until the server has it: if it can't get there, the app tries again at the next start, up to 3 times within 7 days,
and then deletes it. Nothing is asked after a power cut, a Windows restart
or the app being ended from Task Manager: there is no error to send, and the Log says what Windows recorded.

What the report holds, depending on what happened:
- **An error in the app's code** that nothing caught: its type, message and the whole stack, with the errors inside it.
- **A crash .NET can't catch** (a DLL failing, the stack running out): Windows' own record of it for this app since that session
  started (Application Error, event 1000: the module's file name and version, the exception code and offset; .NET Runtime, event
  1026: its text). Never the record's folders.
- **A window that stopped responding** for more than 5 seconds and was then closed: the screen, the method that was running and the
  last button pressed, and Windows' Application Hang record (event 1002) when Windows closed it.
- **Always:** the app's and Windows' versions, the screen that was open, how long the app had been open, and whether CS2 was open
  and protection was on.

Before it is saved, shown or sent, the text is cleaned: your user folder becomes `%USERPROFILE%` and the app's folder `<app folder>`,
and every IP (v4 and v6), MAC address, SteamID, e-mail, API key, sign-in token, Windows user name, PC name, Steam login and name,
player name, carrier, city and Wi-Fi name the app knows becomes `•••`. So do a company's name in a OneDrive folder, a network
share's server, a Windows account ID (SID), a user name and password in a link, and a PC or server name on a home or company network.
You see the text exactly as it would go.

| Field | What it is | Example |
|---|---|---|
| `v` | The format's version | `1` |
| `app` | The app's version | `"1.2.0"` |
| `kind` | `dotnet` (an error in the app's code), `native` (a crash .NET can't catch) or `hang` (a window that stopped responding) | `"native"` |
| `summary` | The same type and place the usage stats get (`errors` above) | `"Fatal_Native_c0000005@wpfgfx_cor3.dll"` |
| `text` | The report as you saw it, at most 16,000 characters | `"Pickroute crash report\nWhen: ..."` |

No install ID, no IP kept, no country. The server deletes each one after 90 days.

## Report a problem

To the same server, from 1.2.0. Not part of the usage stats, and only when you say so: Log > Report a problem
opens a form in the app. You pick **Problem** or **Idea**, write what happened, and tick or untick **Attach diagnostic files**
(ticked for a problem). **Review report** builds the .zip and shows, on a second step, your message, the .zip's name, files and size, and
the versions; **Show technical details** lists every field below and every file in the .zip with its size, and **View diagnostic files**
saves those exact bytes in `SRT_Dados` and shows them in File Explorer. Only **Send report** on that step sends it,
whether the usage stats are on or off. Cancel, <kbd>Esc</kbd> or a click beside the form sends nothing. **Use GitHub instead**
opens a GitHub issue in your browser, as Report a problem did before.

Your text is cleaned the same way as the .zip before you see it: your home IP becomes `home-ip`, and logins, Steam and player names,
SteamIDs, e-mails, Wi-Fi names and your Windows user become `(hidden)`. The .zip is the one Save bug report makes, with less of
each log when needed so it stays under 1 MB, and the same things left out. Its files:

- `now.txt`: the versions, the app's options, where Steam, CS2 and ADB are (your Windows user hidden), the Checks, the network
  adapters with their local IPs and gateways (on Wi-Fi or not, never the network's name), the app's routes and the phone's public IP
- `settings.json`: the app's settings without the API key, the last home IP, the phone's hotspot name and what you wrote on the
  Discord page; it keeps the list of the phone's last IPs
- `app/registo.log` and `app/registo.log.old`: this log, which holds the phone's IPs and servers' too
- `app/crash.txt`: the app's errors, as kept for crash reports
- `app/servers.json` and `app/owned.json`: your servers list, with your labels, and the routes and rules the app added
- `steam/connection_log*.txt`: Steam's connection logs (the 8 written last), with Steam's external address hidden. When Steam's
  logs folder is a link or junction to another folder, none go and `steam/logs-left-out.txt` says why
- `cs2/console.log`: only CS2's network lines (connecting, leaving and why) and its ping table to Valve's regions (region codes
  and pings), never chat or other players' names; its first line
  says how many lines were left out

Global IPv6 addresses become `global-ipv6`. Other IPs a bug report needs (the phone's, servers', local ones) stay, and older log
lines can still hold a home IP you had before: look through it with **View diagnostic files** before you send.

| Field | What it is | Example |
|---|---|---|
| `v` | The format's version | `1` |
| `id` | A random ID made for this form the first time you send (`feedback.json`), never the usage stats or the ideas one. The server keeps only a hash of it with the day and deletes it the next day | `"5f0c…"` (32 hex) |
| `app` | The app's version | `"1.2.0"` |
| `kind` | `problem` or `idea` | `"problem"` |
| `win` | Windows' version | `"10.0.26100"` |
| `text` | What you wrote, cleaned, at most 4,000 characters | `"Change IP gets stuck after the cable drops."` |
| `zip` | The .zip in base64, only when ticked, at most 1 MB | |
| `t` | From 1.2.4: a random token made for this report only (never the form's ID nor the usage stats one), so the app can ask for the developer's reply. The app keeps it in `feedback.json` with the kind, the day and the first words of the report; the server keeps only a hash of it | `"9b1e…"` (32 hex) |
| `contact` | From 1.2.4, only when you tick **Let the developer contact me**: an e-mail or a Discord name, at most 100 characters. Deleted after 30 days or when the developer closes the conversation | `"ghost_player"` |

No IP kept in a report, no country, the hour and not the exact time. Only the developer reads them, on a page behind a sign-in;
they are never listed for anyone else. The server limits how many reports it takes a day and deletes each one after 30 days.
To limit them per sender too, it keeps a short mark made from the sender's IP and the day (16 bits, which thousands of addresses
share, so it doesn't lead back to one) and deletes it the next day. The mark isn't stored with the report.

### Replies from the developer

From 1.2.4 the developer can answer a report, and mark the version that fixed it. You see it in the app, on a card at the top of
the Log ("Reply from the developer", "Fixed in 1.2.5"), with a notification the first time. No e-mail is needed. At most once a UTC
day, and only while a report you sent in the last 90 days is open, the app sends the tokens of those reports (`t`, at most 20, and
nothing else: no ID, no version) when the app starts (with Check for updates off too), when you open the Log and with the update
check, and gets back the developer's messages, your answers, the fixed version and whether the conversation is closed. Any answer
of the server, an error too, is the day's ask; with no connection at all the app tries again at the next of those, at most every 10
minutes. Whatever comes back is shown as plain text: no links, no
formatting. You can answer up to 3 times, each time after a message of the developer (**Reply**, then **Send reply**): your words,
cleaned like the report (home IP and names taken out), at most 1,000 characters, with the token. **X** hides the card until the
developer writes again.

The server keeps a conversation 90 days after its last message (one with nothing from the developer goes with its report, after
30 days), and the contact until the report goes or the conversation closes. Reports sent before 1.2.4 had no token: they can't be
answered.

## Download links (not the app)

A Download link can say where it was put: `https://stats.cs2ipchanger.workers.dev/get?from=<place>&v=<version>`. The server
answers at once with a redirect to that version's `Pickroute.exe` on GitHub (without `v`, or with a version withdrawn in
[`tools/known-bad.json`](../tools/known-bad.json), the version the website gives), and
adds 1 to the day's count of the place. The place is one name from a fixed list in
[`worker/stats/src/get.js`](../worker/stats/src/get.js) (`site`, `readme`, `gamebanana`, `steam-guide`, `youtube`, `creator`,
`ai` and others); anything else is kept as `other`, and a link with none as `none`. Kept: the UTC day, the place and the count.
Not kept: the IP, the country, the browser, the time, the version, any ID. Not counted (the redirect is the same): Do Not Track
or Global Privacy Control on, link previews and bots, hosting networks, more than a few clicks a minute from one IP. A click is not
a download or an install. The website's buttons use it only when the page's visit counter is on and the server's answer to the
page says it has this link (`x-pickroute-get: 1`), and go straight to GitHub otherwise, so an older server, or one rolled back,
never breaks them. The README's buttons always go straight to GitHub.

## What the app contacts

Every service the app itself talks to, the same list as Settings > Privacy > What the app contacts (which also says, with your
settings now, whether each one is on). Links the app opens, like GitHub issues, Leetify or csstats.gg, go through your browser,
not the app. A test (`tests/ContatosVTests.cs`) reads every address in the app's code and fails when one has no line here or in
`src/Core/Contacts.cs`, or when a line names an address the code no longer has. The addresses an update's download and a
Steam picture's link lead to (`*.githubusercontent.com`, `*.steamstatic.com`, `steamcdn-a.akamaihd.net`) aren't written in the
code, so the test checks them against what the code accepts. `*.` is any name under it.

| Service | Addresses | What for, and when |
|---|---|---|
| Pickroute's server | `stats.cs2ipchanger.workers.dev` | An anonymous signal with no ID, to check for updates and now and then while the app is open (Settings > Updates > Count my daily update check) |
| Pickroute's server | `stats.cs2ipchanger.workers.dev` | Usage stats, only with Settings > Privacy > Send usage stats on |
| Pickroute's server | `stats.cs2ipchanger.workers.dev` | Feature ideas: the list when you open Log > Feature ideas, and an idea or a vote only when you press its button |
| Pickroute's server | `stats.cs2ipchanger.workers.dev` | Report a problem: what you write and, when ticked, the bug report's .zip, only when you press Send after checking it |
| Pickroute's server | `stats.cs2ipchanger.workers.dev` | Replies from the developer: at most once a day, only while a report you sent in the last 90 days is open, the app asks for them with each report's own random token; your answer only when you press Send reply |
| Pickroute's server | `stats.cs2ipchanger.workers.dev` | The test under load on the Network test page, only when you press Test under load: up to 16 MB down and up through the phone and 48 MB at home, nothing kept |
| GitHub | `api.github.com`, `github.com`, `*.githubusercontent.com` | The update check when the count is off, once a week, by hand, when our server doesn't answer or for a second check on the same UTC day when the app opens, and the download of an update you accept |
| GitHub | `raw.githubusercontent.com` | The project config, once a day, only with the update check on and its count off (with the count on, it comes with our server's answer) |
| Steam | `api.steampowered.com` | Valve's list of regions (no key) at the start and every hour while regions are off; bans and profiles with your Steam Web API key; Steam's state and CS2 matchmaking when you run the Network test |
| Steam | `steamcommunity.com`, `avatars.steamstatic.com`, `avatars.akamai.steamstatic.com`, `avatars.cloudflare.steamstatic.com`, `avatars.fastly.steamstatic.com`, `*.steamstatic.com`, `steamcdn-a.akamaihd.net` | Profiles, pictures and bans of your Steam accounts, and the Steam profile of a player you flag or follow on Servers |
| Steam | `cdn.steamstatic.com` | The pictures of a game's achievements, when you open that game on the Achievements page |
| Steam | `login.steampowered.com` | Signing in to an account on the Profiles page, only when you do |
| Public IP | `api.ipify.org`, `ipv4.icanhazip.com`, `checkip.amazonaws.com`, `1.0.0.1` | Your home IP and the phone's IP, only with the phone features on |
| ipwho.is | `ipwho.is` | The carrier and city of your home IP and of the phone's IP, each asked through its own connection, only with the phone features on |
| Google | `dl.google.com` | The ADB phone tool, when Phone setup or Install downloads it |
| Discord | `discord.com` | The public name of the Discord application whose ID you typed under Discord > Advanced, once, so the preview shows the name Discord will show; nothing about you goes with it |
| catbox.moe | `catbox.moe` | A picture you pick with Upload image on the Discord page, only after you press Upload: it goes to this free image host so Discord can show it, and anyone with its link can see it. Only the picture goes, without its name, place or camera |
| Pickroute's site | `sepd0x.github.io` | Whether it serves the Discord page's pictures you picked (Route, Servers, the shield, No image), once per picture, only with Show CS2 on Discord on, so Discord never gets a link that doesn't work; nothing about you goes with it |
| Pickroute's site | `sepd0x.github.io` | Data updates: the signed lists and settings for this version, once a day and when you press Check now, only with Check for updates and Data updates on; nothing about you goes with it |
| Valve's relays | (from Valve's list) | Their IPs from Valve's list: the ping and Test each region on the Regions page (ICMP) |
| Your servers | (from your Servers page) | The game servers on your Servers page: their name, map and players (A2S) and their ping |
