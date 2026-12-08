# Smoke test before a release

The tests (`CI=true dotnet run --project tests`, `node --test worker/stats/test/`) check the code. This list checks the things only a
real PC, a real phone and a real Steam can show, the ones that broke between versions before. Run it on the release candidate
(`dotnet publish src/ServerRouteTool.csproj -c Release -o <folder>`) on the PC that plays CS2, with the phone, before the tag.
About 20 minutes. Write down the result; anything that fails gets fixed with a test that failed first.

`tools/teste-real.ps1` does the code, the exe and the steps below that a script can do on its own (1 to 5, 8, 9, 14, 17; Join with `-Jogo`), with one UAC prompt, and leaves `publish/testes-auto/<date>/relatorio.md` with pictures. The rest stays by hand.

## A clean Windows (every release)

`tools/sandbox/pc-limpo.ps1` runs the release candidate in Windows Sandbox, a throwaway Windows with nothing installed (no .NET, no
Steam, no earlier copy): what someone who downloads the app sees. No UAC prompt on the PC. It needs the Windows feature "Windows
Sandbox" (Windows 10/11 Pro or above), turned on once with admin rights and a restart.

```
powershell -ExecutionPolicy Bypass -File tools\sandbox\pc-limpo.ps1
powershell -ExecutionPolicy Bypass -File tools\sandbox\pc-limpo.ps1 -Exe <the release's Pickroute.exe>
```

It makes the Release build (or takes `-Exe`), then runs twice: without the Internet, then with it (`-Rede com|sem` for one). Inside,
`tools/sandbox/dentro.ps1` copies the exe to Downloads marked as downloaded from the Internet, opens it as a double-click does
(SmartScreen and Windows' warnings pictured, then Run anyway), presses Install, answers the first start (Don't send, the doors, every
step of Show me around), opens every page and group with a picture, keeps the Log, then Settings > Remove Pickroute with Delete everything picked.
It then compares what Windows had before the app with what it has after: Firewall rules, routes, tasks, services, shortcuts, Program
Files, ProgramData, the user's folders and the registry. The Sandbox shuts itself down at the end (`-Fica` leaves it open). The Sandbox
window goes to a second screen when there is one and never takes the focus.

Output: `publish/pc-limpo/<date>/<sem-rede|com-rede>/relatorio.md` with the failures first (high: stops someone or leaves something
behind; medium: works but wrong or confusing; low), `capturas/`, `logs/` (the app's Log before Remove, the script's own log).
`dentro.ps1 -Ensaio <Debug Pickroute.exe>` walks the same steps on this PC without admin, Install and Remove, to check the script.
`node --test tools/sandbox-pc-limpo.test.mjs` checks the script against the app's names.

## The UI smoke test (every change to a page)

`tools/ui-smoke.ps1` opens every page the way a new user sees it and fails on a page broken by a XAML change. No UAC prompt, nothing
left running, about 70 s with the app open plus the build. Run it after any change to a `.xaml` file, a style or the sidebar, and before a release:

```
powershell -ExecutionPolicy Bypass -File tools\ui-smoke.ps1
```

(or `dotnet run --project tests -- --ui-smoke`). What it does:

- Builds the Debug app (`asInvoker`, so no admin) without `src/Privado` (`-p:NoPrivado=true`: what a user gets) into a new folder
  under `%TEMP%\pickroute-ui-smoke`, with a new `SRT_Dados` that holds only two settings: Hide usernames on (no login, no home
  IP on screen, also the real ones of this PC's Steam and network) and the sidebar as a list (`SideMode` Expanded: every group
  open, so every page is in reach at any window size). Otherwise it is the first start of a new user.
- Starts it with the update check, the stats and the ideas sent to `127.0.0.1:9` (`SRT_UPDATE_URL`, `SRT_TELEMETRY_URL`,
  `SRT_IDEAS_URL`), inside a Windows job that ends everything the app started when the test ends, also when the test fails. Each
  window of the app goes under the other windows of the PC as soon as it shows (without taking the focus): the test doesn't cover
  what you are doing. It takes no screenshots.
- Answers the first-start notices with their second button (Don't send, Later) and presses nothing else: no switch, no Change IP,
  no Log in. Pages that read Steam on open (Accounts, Profiles) read it, as they do for a user.
- Visits each page of the sidebar: the RadioButtons named `Nav<Page>` (`Nav_<id>` for a newer page) in the main window, as the app
  shows them, also inside a folded group (`NavGroup_<group>`, toggled and put back). A new page in the sidebar is visited with no
  change here; fewer than 3 pages fails. On each page it also visits the groups inside it (RadioButtons with
  no name of their own, like the Settings groups), opens and closes each drop-down and each fold.
- Closes the app as a user does, then ends the job.

It fails on:

| Kind | What | Seen by |
|---|---|---|
| `crash` | an error on the UI thread, a window that couldn't be made, the app closing by itself | `SRT_Dados\crash.txt`, the process |
| `name` | a button, switch, choice, drop-down, menu item or list item with no accessible name (or named after its class) | UI Automation |
| `a11y` | a group of the sidebar that UI Automation toggles without its pages changing (a screen reader can't open it either) | UI Automation |
| `ip` | a public IPv4 on screen (Hide usernames is on: this PC's home IP must never show); only where, never the address | UI Automation |
| `oldname` | the app's old name (`AppIds.LegacyDisplayName`, `AppIds.LegacyName`) or the project's folder name anywhere on screen | UI Automation |
| `cut` | a text that doesn't fit: ends in "...", wraps past its height, or is clipped by the panel around it; still cut 400 ms later (not a toast sliding in), with no tip showing the rest (`Look.TrimTip`) | inside the app |
| `binding` | a data binding that failed | inside the app |

UI Automation can't see a cut text (a cut TextBlock still reports its whole text), so the Debug build looks from inside:
`src/Views/UiSmoke.cs`, only in Debug builds and only with `SRT_UI_SMOKE` set, writes what it finds to `probe.tsv`.

**Known problems.** What the app already had when the test came is in `tools/ui-smoke-known.txt` (a key and how many), and only
new ones fail: a new nameless button, one more on the same page, a new cut text. A crash, the old name or a public IP never goes on the list.
When a change fixes one, the test says "gone": take its line off (or run with `-Update`). When a change adds one on purpose,
fix it; `-Update` writes what the run saw as the new list, to be read line by line in the diff before the commit. The list is for
English (`-Lang ru` and the others show cut text in other languages, to read, not to compare). A line that depends on this PC
says so in a comment (the ping column's "no answer" shows only when a region doesn't answer): "gone" for it is not a fix.

**The proof.** `tools\ui-smoke.ps1 -Proof` runs the same test with a page broken on purpose (`SRT_UI_SMOKE_BREAK=1`: next to the
page title, a button with no name, a cut text with the old name and an example public IP, and an error on the UI thread). It
passes only when the smoke test catches all five. Run it after changing the smoke test itself.

**One copy at a time.** The app runs one copy at a time on the PC (a named lock, `AppIds.InstanceLock`), the same for every folder it
runs from: a test build of another checkout holds it too, and this test would only bring that copy's window up. So the test waits up
to a minute for the lock to go and then stops with "COULDN'T RUN: another copy of Pickroute is open (process ...) and holds the
app's one-copy lock". Close that copy (also from the notification area) and run again; the test never closes what it didn't open.
A copy started with `--demo` doesn't take the lock and doesn't make it wait.

**Exit code** 0 passed, 1 failed, 2 couldn't run (the build failed, or the lock above stayed held for a minute). The run's folder has `result.txt`, `probe.tsv`, `build.log`
and the app's `SRT_Dados` to look at.

## The app

1. Start: protection off, Status says so, no question pops up on its own.
2. Turn on protection with the phone plugged in and tethering off: tethering turns on, Status goes green, Checks fold to one line.
3. Change IP: a new IP shows in "IP servers see"; the Log says how long it took.
4. Servers: Refresh shows players and ping. Join a server: CS2 opens and joins through the phone.
5. Accounts: Log in to a second account (one Steam already remembers): Steam restarts on it **without asking for the password**, CS2 opens if asked.
   Then Settings > Privacy > Hide usernames: the usernames on Accounts and the home IP on Log hide. Hide an account
   (right-click > Hide from list): Show hidden appears next to Refresh and brings it back, then goes away.
6. Next account (the hotkey) while CS2 is open: new IP, next account, rejoin.
7. A kick or ban from a server shows up in the app (or trust the last real one in the Log).
8. Turn off protection: Status says servers see your home IP. With Connection > Page settings > Protection > Use the app with protection off on, Servers and Join work on the home connection; with it off, Join asks to turn protection on.
9. Close the app with protection on: it asks what to keep; Log > What the app changed is empty after turning off.
10. Update: an older installed copy finds this version (after the release), checks its signature and restarts on it. Coming from a beta where the stats were accepted, the Usage stats notice shows once after the update, with "the stats are no longer required" at the end and Send stats and Don't send; it doesn't show at the next start.

## First run, phone, languages, bans, install (beta.13 and 1.0.0)

11. **First start** on a PC with no SRT_Dados next to the exe (copy the exe alone to a new folder in Program Files): the Usage stats notice shows before the app opens, with Send stats and Don't send, both grey and Enter on neither (Don't send opens the app and sends nothing; Settings > Send usage stats shows it off); After Send stats, the short tour (6 stops) opens once and points at the real buttons; Skip and Esc end it; Settings > General > Show the tour again brings it back.
12. **Phone setup, Android.** Phone tool (ADB) removed (delete the platform-tools folder inside SRT_Dados): open Phone setup: it shows the three ways (automatic control recommended). Pick Set up automatic control: nothing downloads until the phone is plugged in, then the row downloads ADB by itself with the MB and a bar, and the steps follow (USB debugging with the screens for your brand, Allow, USB tethering). On the phone's mobile data it waits for Install instead. With USB debugging revoked, Wi-Fi of the phone on the home network and no other network on the PC, Status says Mobile data not confirmed, never Protected.
13. **Phone setup, iPhone.** With an iPhone on the cable and no ADB: no download starts, the steps are Apple Devices, Trust, Personal Hotspot; Change IP walks through Airplane Mode with the iPhone's own words.
14. **Languages.** Settings > General > Language: pick Portuguese, Spanish, Russian, Turkish, German and Polish in turn. The toast says to close and open the app (with Close to the notification area on: to Quit from the icon's menu). After the restart the window, the toasts, Checks, the server states (Blocked, Unprotected, No kill switch, Route failed) and Configs > Compare are all in that language, with no English left over; the Log stays in English. Look for cut text on Settings, Servers, Profiles and Configs (SRT_LANG=ru and SRT_PSEUDO=1 show it on any PC).
15. **A banned IP.** After a ban seen in the console.log (the app keeps the IP the server saw), Join to that server and to its community stops with the IP, the date and what to do. Change IP lifts it; the Firewall rule named Pickroute - ... (banned IP) is gone from wf.msc after the IP changes, on Turn off protection, on close and on --restore.
16. **Install and SmartScreen.** The exe from the release page, on a PC where it never ran: SmartScreen says it is not recognised (More info > Run anyway is expected, the exe has no signature; README says so). From Downloads the app shows Install, copies itself to Program Files with its SRT_Dados and starts from there. Uninstall in Windows Settings > Installed apps lists Pickroute.
17. **--restore.** With protection on and a region off, close with Keep. In an admin terminal: Pickroute.exe --restore. wf.msc has no rule of the app left (new names, and ServerRouteTool v9 ones from before 1.0.0), routes and DNS are back, CS2 connects from home. tools/restore.cmd does the same with the exe deleted.
18. **Update from the beta.13 with protection on** (an upgrade needs the old copy): after the update wf.msc has only Pickroute - ... rules and the group Pickroute, none missing at any moment; Turn off protection and Allow all remove them all.
19. **Whole PC and a crash.** Whole PC always, protection on; end the app from a debug build with an exception (or unplug the phone after a crash): websites still load (the DNS and IPv6 rules go with the crash; the kill switch stays). Ended in Task Manager: open the app once to put it back.

## The site and the README (after the push)

20. The home page and one guide on a phone (390 px) and a PC: the loading screen goes away, the scroll story plays once, nothing overlaps.
21. Download goes to the release's exe; the README on GitHub shows the pictures of this version, on a PC and on a phone.
