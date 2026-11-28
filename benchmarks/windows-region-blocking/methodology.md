# Methodology: how a CS2 server picker blocks a region on Windows

CS2 server pickers turn a region off by adding Windows Firewall rules that block the Valve relay addresses of that region.
This folder checks **what those rules cover** and **what happens when they are changed or undone**, with Windows' own tools,
so anyone can repeat it and get the same answer.

## What each test proves, and what it does not

| Test | Proves | Does not prove |
|---|---|---|
| `snapshot.ps1` before and after a picker, then `compare.ps1` | Which outbound Block rules the picker added, and for which programs: `Program = Any` means every program on the PC; a path means that program only. Also how many rules, which addresses, and whether they stay after the picker is closed. | That the game really avoids the region. A rule can be right and the game can still pick a server you did not expect (Valve chooses the match, and relays outside the rule are still allowed). |
| `compare.ps1` after the picker's own undo | Whether the undo removed only the picker's rules, or other rules too. | Anything about rules the snapshot does not read (inbound rules, allow rules, other stores). |
| `recovery.ps1`, the five change cases | Whether the picker notices that its rule was deleted, turned off, pointed at another program, or given fewer or more addresses, and how many seconds it takes to put it back (measured once a second, up to 60 s, 3 times each). | How the picker behaves when it is closed, or after more than 60 s. A picker that checks its rule once a minute or only at start will read as "not put back". |
| `recovery.ps1`, the restore case | Whether the picker's undo leaves a rule it did not write (the control rule) alone. | That the undo is complete in every other way (routes, scheduled tasks, settings). |
| `wfp-audit.ps1` (optional) | What Windows actually did: for each connection to the region's addresses, which program tried it and whether Windows allowed it (event 5156) or blocked it (event 5157). With a per-program rule, `cs2.exe` is blocked and `powershell.exe` is allowed to the same address; with a rule for every program, both are blocked. | Match quality, ping, or which server the game finally joined. |

None of this measures matchmaking quality, ping, packet loss or how good a picker's interface is. It measures **the scope
of the rule per application** and how the rule is kept and undone.

## The environment

- One Windows PC with CS2 installed from Steam. Windows Firewall on for all three profiles (each snapshot writes this down).
- No VPN, no proxy, no other firewall or "game booster", and no other server picker running or installed with rules left over.
  Take `01-before` first: if it already shows rules from a picker, undo them with that picker before starting.
- One picker at a time. Undo it completely (and take a snapshot that shows it is gone) before opening the next.
- The same region switched off in every picker. The protocol uses **Sydney (Australia)**, Valve code `syd` (4 relays at the
  time of writing), because every picker lists it on its own and it is far from most players, so blocking it changes
  nothing for the test PC.
- PowerShell 5.1 (the one in Windows). `snapshot.ps1` and `compare.ps1` run as a normal user; `recovery.ps1` and
  `wfp-audit.ps1` need PowerShell opened with "Run as administrator".

## What to write down

Each snapshot writes a `<label>.env.txt` with the date (UTC), the Windows version and build, the firewall profiles and the
number of rules. Pass the pickers' files with `-Exe` so their file name, version and SHA-256 go in too. Also note by hand:

- Each picker's version and where it was downloaded from (the release page address).
- The exact rule name you gave to `recovery.ps1` and `wfp-audit.ps1`.
- Anything you did that is not in the steps (a restart, a picker that asked a question).

The results must not contain your user name, your PC name or your local addresses. `snapshot.ps1` replaces your user folder
with `%USERPROFILE%` and private addresses with `<private>`; `wfp-audit.ps1` keeps only the program's file name and the
destination. Look through the files before you share them. Never share a Windows Firewall backup (`.wfw`): it is the whole
firewall of your PC.

## How the rules are told apart

Windows gives a rule made through the firewall API a random `Name` (an ID), and a picker that writes its rule again gets a
new one. So `compare.ps1` and `recovery.ps1` match rules by `DisplayName`, the name shown in Windows Defender Firewall. The
names each picker uses (from their code):

| Picker | DisplayName of its rules |
|---|---|
| Pickroute | `Pickroute - CS2 regions turned off` (one rule for CS2, one for Dota 2, one for Deadlock) |
| Server Picker X | `server_picker_x_` followed by the region name without spaces, one rule per region |
| Steam Route Tool | `SteamRouteTool-UDP-<code>`, `SteamRouteTool-TCP-<code>`, `SteamRouteTool-ICMP-<code>`, three rules per region |
| CS2 Region Picker | `CS2RegionPicker_<code>_udp_out`, `_tcp_out`, `_udp_in`, `_tcp_in`, four rules per region |

## Known results before the run

Pickroute 1.0.1 accepts a rule that blocks *more* addresses than it wrote (it only checks that its own addresses are all
there), so the `add-ip` case is expected to read "not put back" for Pickroute 1.0.1. This is written here so nobody reads it
as a surprise; a change that also checks for extra addresses on the region rules is planned.
