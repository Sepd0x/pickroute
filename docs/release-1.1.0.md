## Pickroute 1.1.0

Change CS2's regions from the notification area icon, test the connection to every region, and turn off the parts of the app you don't use. Nothing to do when you update: your settings, regions, accounts and presets carry over, and every part stays on.

### Regions
- **Test the connection:** 20 pings to each region you allow, on the connection the game uses. Each region shows good, fair or weak with its jitter and loss. A region whose relays don't answer pings says "no answer", never weak. It runs only when you press it, and the same button stops it. Nothing is saved or sent.
- **Closest 3** picks from one kind of measurement: after a test, by the test's average (a region with no answer, or with 20% loss or more, never wins); otherwise the last Refresh. With fewer than 3 usable regions it changes nothing and says why. Ping under follows the same rules.
- The line with the last measurement says which connection it was made on. When the connection changes, the numbers stay marked old, and Closest 3 never picks from old numbers.
- **The notification area icon** now changes CS2's regions without opening the window: Closest 3, your continent only, your saved presets and Allow all. They do exactly what the buttons on the Regions page do.
- **Copy diagnostics** copies the page's state for a bug report, with no IPs, accounts, preset names or your Windows user name.
- The 30-second check now also puts the rule back when something adds a relay of a region you left on to it.

### Only what you use
- **Settings > Pages:** a switch for Connection and Servers, Accounts, Configs and Profiles. A part that is off leaves the sidebar and runs nothing in the background. With Connection and Servers off, the app doesn't look for a phone and doesn't ask anyone for your IP. Regions is always on.
- First start: "Choose what shows" lets you leave out what you won't use. A new install that picks "Pick my regions" leaves the phone features off; Settings > Pages, Phone setup or turning protection on brings them back at once.

### Big screens
- Maximised on a big screen the window's content grows a little: 12.5% at 1920x1080, 25% at 2560x1440 and larger (text, buttons, menus and tips together). The usual window and laptops stay as they were. Regions gives its list more room, and Configs and Profiles keep their columns together.

### Privacy
- **Settings > Privacy > See what is sent** shows the next usage stats report exactly as it would go out now. Opening it sends nothing.
- **Settings > Privacy > What the app contacts** lists every service the app talks to, what for and when. [docs/TELEMETRY.md](https://github.com/Sepd0x/pickroute/blob/main/docs/TELEMETRY.md) has the same list and every field the stats can send.
- The usage stats question has two buttons of the same weight, Send stats and Don't send, and Enter presses neither. Rows with an install ID are deleted after 90 days instead of 12 months.
- The daily update check now asks our server for the latest version number (only the channel is sent, never your version). The app still makes the GitHub links itself and checks the SHA-256 and the signature as before. You can turn the count off in Settings > App, and if you said Don't send before, it stays off.

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- **Betas up to beta.14:** they say "This release has no CS2IPChanger.exe" and open this page. Download `Pickroute.exe` below and run it; [docs/SETUP.md](https://github.com/Sepd0x/pickroute/blob/main/docs/SETUP.md) says how to keep your settings.
- To check the download: `gh attestation verify Pickroute.exe -R Sepd0x/pickroute`, or compare `Get-FileHash .\Pickroute.exe` with `Pickroute.exe.sha256`.

### Fixed
- The daily update check no longer stops for a day or more after the PC's clock was put back.
- Regions: when Valve takes the last region you left on out of its list, the app no longer writes a rule that blocks every region. The rule stays as it was, and the page and the menu say so.
- No phone and protection off only remove the app's own routes, and try again every minute when a route couldn't be removed.
- Regions: Ping under and Closest 3 never pick from numbers measured on another connection, and a second Closest 3 from the menu waits for the first one's measurement.
- `tools/restore.cmd` also removes the Start with Windows task, like `Pickroute.exe --restore` does.
- Accounts: a hidden account's In rotation box no longer takes it out of the rotation, and the bar no longer jumps when you hide an account.
- Connection no longer says regions are blocked while the Regions block isn't in place.
- The Log is in English in every language, Servers keeps its columns together when maximised, and texts cut with "..." show in full in their tip.

### Website
- Two new guides, in five languages: CS2 server pickers compared, and CS2 packet loss test.

The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

VirusTotal: flagged by [0 of 67 engines](https://www.virustotal.com/gui/file/29f5b721b1ff03f5b3514be7876e7385b0cf65509da6207fb660d310f54c6dff/detection).
