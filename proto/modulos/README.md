# Module engine prototype

Outside the app's build: nothing in `src/` or `tests/` references these projects. .NET 10.

What it proves: a module runs as its own process, never as admin, in an AppContainer inside a Job Object, talks to the app over
a named pipe, and shows a page the app draws with its own `Theme.xaml`. The app keeps everything a module must not reach: the
network service, Steam accounts and tokens, the app's settings.

| Folder | What |
|---|---|
| `Sdk/` | What a module and the app share: `module.json` (Manifest.cs), the permissions, the declarative UI blocks (Ui.cs), the messages and `ModuleClient` |
| `Host/Sandbox/` | The box: AppContainer profile, Job Object, the launch with an attribute list, the pipe with its ACL |
| `Host/Engine/` | Lifecycle (install, on, in the sidebar, uninstall), today's pages as builtin modules, the session with one module, the host API |
| `Host/Ui/` | The renderer (blocks to WPF with the app's styles) and a stand-in window |
| `Example/` | Weekly drop: a countdown to the weekly reset, with a reminder, a trigger and an action. Also the probe the checks use |

## Run

```powershell
.\check.ps1            # builds the example twice (framework-dependent, self-contained single-file) and runs every check
.\check.ps1 -Admin     # the same from an elevated app (one UAC): a plain start is elevated there, the boxed one must not be
```

Results go to `out\check.md` (`out\check-admin.md`). `Host\bin\Release\net10.0-windows\win-x64\ProtoHost.exe` with no
arguments opens the window; `--shot file.png` saves it and closes.

## What the checks found (not elevated, Windows 11)

- .NET 10 runs inside an AppContainer, framework-dependent and self-contained. CreateProcess needs `LOCALAPPDATA`, `TEMP` and
  `TMP` in the environment block of an AppContainer process (error 203 without them).
- A module with no permissions: no Documents, no `%LOCALAPPDATA%`, no other module's data, no `HKCU\Software\Valve`, no
  internet (WSAEACCES), no loopback (dropped), no clipboard, no service pipe, writes only its own container folder.
- It can still read everything Windows opens to all packages: the Steam folder (`loginusers.vdf`), and the app's data folder
  under Program Files. A deny entry for the package groups does not close a folder; removing the inherited package entries does
  (`Container.ClosePackages`).
- Job Object: memory cap, hard CPU cap (.NET inside sees only the cores the cap leaves), kill on close also when the app is
  killed, no child processes with the child process policy. A module that starts a console needs `DETACHED_PROCESS`: with
  `CREATE_NO_WINDOW` Windows still starts `conhost.exe`, which the policy refuses.
- Explorer as parent gives the module the person's token from an admin app. LPAC has no sockets at all. The low integrity
  fallback didn't start .NET; AppContainer is on every Windows that runs .NET 10, so it isn't needed.
- About 30 MB working set and 8 to 12 MB private per module; start to first page about 0.2 to 0.5 s.

When the shell runs inside a packaged (MSIX) app, that app sees its own copy of `%LOCALAPPDATA%` and a process started with
Explorer as parent doesn't: `check.ps1` installs modules under `out\installed` for that reason.
