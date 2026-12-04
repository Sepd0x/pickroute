## Pickroute 1.1.2

Fixes after 1.1.1: a crash report you can read and choose to send, a home IP that stays hidden on stream, a round of fixes for updates, ADB and the Whole PC rules, and a stricter block while the app is closed. Nothing to do when you update: your settings, regions, accounts and presets carry over.

### When the app closes by itself
- **The next start says so and shows the report**, with Send and Don't send. It says what happened: an error in the app (and where), a crash in a DLL that Windows recorded (which file and the error code), or a window that stopped responding (which page and what it was doing). It also has the app and Windows versions, the page that was open, how long the app had been open, and whether CS2 was open and protection was on.
- Your Windows user, accounts, Steam names, IPs and IDs are taken out before you see it, and nothing is sent unless you press Send. Either answer removes it; a copy stays in crash.txt for Log > Save bug report.
- A report you sent that couldn't get there is kept and tried again at the next start, up to 3 times within 7 days. [docs/PRIVACY-AND-SECURITY.md](https://github.com/Sepd0x/pickroute/blob/main/docs/PRIVACY-AND-SECURITY.md#crash-reports) explains what it holds and how long it is kept.
- The app notices when its window stops responding for more than 5 seconds and writes down where, in the Log. It never closes anything.
- After a session that didn't close normally, the Log says what Windows recorded: a power cut, a restart or shutdown, a blue screen, or nothing (the app was ended from outside, like Task Manager).

### Streaming
- With Hide usernames on (or OBS or Streamlabs open), Connection hides the whole home IP and no longer shows its carrier and town. The eye button still shows the IP when you press it.

### Phone
- With protection on, CS2 open and a phone the app can't watch over USB debugging (an iPhone, or an Android without it), the phone's IP is checked every 5 seconds instead of every 15, so a phone that joins your home Wi-Fi by itself is caught sooner.
- With an Android emulator open, the app no longer takes it for your phone.
- ADB taking too long to answer no longer counts as "no phone", which let traffic through while the phone's Wi-Fi was on.
- ADB only runs when its two DLLs are next to it, from its own folder and without your PATH, so no file in a folder you can change is loaded with admin rights.

### When you close the app
- While the app is closed nothing watches the phone's connection, and an Android phone can join your home Wi-Fi by itself. So closing with protection kept, with CS2 closed, now blocks your servers and CS2's game traffic from every connection, the phone's too, until you open the app again. The same happens when the app closes by itself on an error.
- With CS2 still open, the app tells you before it closes that CS2 keeps its way through the phone with nothing watching it, so you can close the app after the match instead.

### Safer
- ADB no longer takes its settings or temporary folder from your Windows user's environment, and PowerShell started by the app only loads Windows' own modules.
- Install keeps your saved Steam sign-ins (Profiles) in a folder only admins can open.
- --restore no longer writes in an SRT_Dados folder that other programs can change.
- Update refuses a hash or signature file that is much bigger than it should be, and a release is only signed when its exe was built from the exact commit tagged for that version.
- The crash report also takes out a company's name in a OneDrive folder, a network share's server, a Windows account ID, a password in a link and PC names on a home or company network.
- tools/restore.cmd also gives the default route back to phones Windows lists as "UsbNcm Host Device".

### Fixed
- After an update, the app no longer says the last session didn't close normally.
- An app still closing after an update could lose some of its files to the new version's cleanup and close with an error. The cleanup now waits for the next start and removes a folder only when nothing uses it.
- A settings file with an empty list written by hand (or by another version) no longer leaves the app running with no window. If the window can't be made, the app says why and closes.
- Windows shutting down while the app was checking its rules could leave the Whole PC rules (DNS and IPv6) in place after the restart.
- Copy config to with the other account's CS2 files in use no longer leaves only the copied part. It now says it couldn't read them and changes nothing.
- --demo no longer does anything in the released app.
- Usage stats that couldn't be sent wait 30 minutes (or what the server asks) before trying again, instead of 5. An error about a missing DLL now includes the DLL's file name (never its folder); [docs/TELEMETRY.md](https://github.com/Sepd0x/pickroute/blob/main/docs/TELEMETRY.md) lists what is sent.

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download: `gh attestation verify Pickroute.exe -R Sepd0x/pickroute`, or compare `Get-FileHash .\Pickroute.exe` with `Pickroute.exe.sha256`.

The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).
