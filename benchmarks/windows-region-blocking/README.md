# Windows region blocking: a test anyone can repeat

Scripts that read Windows Firewall before and after a CS2 server picker, to see **which programs its block applies to**
(only the game, or every program on the PC), whether it **puts its rule back** when something changes it, and whether its
**undo leaves other rules alone**. What each test proves and what it does not: [methodology.md](methodology.md).

| Script | What it does | Changes anything? | Needs admin? |
|---|---|---|---|
| `snapshot.ps1` | Writes all active outbound Block rules to `results\<label>.csv` (Name, DisplayName, Program, RemoteAddress, Enabled, Profile) and the PC facts to `results\<label>.env.txt` | No, read only | No |
| `compare.ps1` | Compares two snapshots: rules that came in, went out or changed, and for each new rule "every program" or "only cs2.exe" | No, read only | No |
| `recovery.ps1` | Deletes, turns off, re-points and edits one picker rule on purpose, 3 times each, and times how long the picker takes to put it back; then checks that the picker's undo leaves a control rule alone | **Yes**, asks before every case and puts everything back at the end | Yes |
| `wfp-audit.ps1` (**optional**) | Turns on the Windows audit of allowed and blocked connections for a few minutes and records which program Windows blocked to the region's addresses | **Yes**, changes the audit policy and always puts it back | Yes |

The scripts ask for nothing over the network, except the one test connection `wfp-audit.ps1` makes (it can be turned off
with `-NoProbe`). They do not start, close or download any picker.

## Before you start

1. Windows 10 or 11 with CS2, Windows Firewall on, no VPN and no other picker active (see [methodology.md](methodology.md)).
2. Copy this folder to the PC, for example to `C:\bench\windows-region-blocking`.
3. Open PowerShell **as administrator** in that folder (Start, type PowerShell, right-click, Run as administrator, then
   `cd C:\bench\windows-region-blocking`). The read-only scripts also run in a normal window.
4. Allow the scripts for this window only (nothing is changed for the rest of the PC):

   ```powershell
   Set-ExecutionPolicy -Scope Process Bypass
   ```

5. A backup of Windows Firewall, in case anything goes wrong. Keep it on the PC and **do not share it**:

   ```powershell
   netsh advfirewall export "$env:USERPROFILE\Desktop\firewall-before-benchmark.wfw"
   ```

   To go back to it: `netsh advfirewall import "$env:USERPROFILE\Desktop\firewall-before-benchmark.wfw"`.

## The run, one picker at a time

Switch off the same region in every picker: **Sydney (Australia)**. For each picker: snapshot, compare, test, undo, check.

```powershell
.\snapshot.ps1 -Label 01-before
```

Open the picker, switch off Sydney, close the picker (the rule should stay), then:

```powershell
.\snapshot.ps1 -Label 02-pickroute -Exe "C:\path\to\Pickroute.exe"
.\compare.ps1 results\01-before.csv results\02-pickroute.csv -Out results\diff-02-pickroute.csv
```

Open the picker again and leave it open, then test the recovery with the rule name the compare showed:

```powershell
.\recovery.ps1 -RuleName 'Pickroute - CS2 regions turned off' -Picker pickroute
```

The last case (restore) asks you to undo with the picker: for Pickroute, `Pickroute.exe --restore` in an administrator
window, or Allow all in Regions. For another picker, its Unblock all button. **Do not use a button that resets the whole
Windows Firewall** for this test: it removes every rule on the PC, not only the picker's. Then check that the undo is
complete:

```powershell
.\snapshot.ps1 -Label 03-after-pickroute-undo
.\compare.ps1 results\01-before.csv results\03-after-pickroute-undo.csv
```

"No differences" means the picker left the firewall as it found it. Repeat for the next picker with the next labels
(`04-<picker>`, `05-after-<picker>-undo`, and so on) and its rule name. A picker that writes one rule per protocol or per
region has several names; give `recovery.ps1` one of them, for example `SteamRouteTool-UDP-syd`.

`recovery.ps1` options: `-Cases delete,disable` runs only those cases, `-Rounds 1` runs each once, `-TimeoutSec 60` is the
wait. A picker that does not check its rule while it runs takes the full wait for every round, so `-Rounds 1` is enough to
show it.

### Optional: what Windows did (WFP audit)

With the picker's rule in place and the game closed:

```powershell
.\wfp-audit.ps1 -RuleName 'Pickroute - CS2 regions turned off' -Label pickroute
```

Type YES, start CS2 within the time it shows and wait in the main menu. It saves the audit policy first and puts it back at
the end, also on an error or Ctrl+C. If it ever says it could not put it back, it prints the `auditpol /restore` command to
run.

## Results

Everything goes to `results\` (empty in the repo): `<label>.csv` and `<label>.env.txt` from each snapshot, the
`diff-*.csv` you asked for, `recovery-<picker>.csv` and `wfp-<label>.csv`. Before sharing them, open them and check there is
no user name, PC name or local address in them. Never share the firewall backup.
