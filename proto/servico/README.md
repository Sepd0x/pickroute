# Network service prototype

A small Windows service that would do the only things that need admin rights (Firewall rules, routes, the adapter's metric)
while the app's window runs as a normal user. It is a prototype: not built with the app, not shipped, other names everywhere
("PickrouteProto"), and it only ever touches documentation addresses (192.0.2.x) when it tests itself.

## What it shows

- **One door, locked from the start.** One named pipe, created with `FILE_FLAG_FIRST_PIPE_INSTANCE` (if the name is already
  taken the service refuses to run) and `PIPE_REJECT_REMOTE_CLIENTS`. The next instance always exists before the current one is
  handed over, so the name is never free.
- **An access list that doesn't let users squat.** Interactive users get `0x12019B`: read and write data and attributes, not
  `FILE_CREATE_PIPE_INSTANCE` (the same bit as append data, part of `GENERIC_WRITE`). Network logons are denied, the label is
  medium with no write up (low integrity can't open it), and there is no entry for AppContainers.
- **Who is asking comes from the token.** The service impersonates the client only to open its token (identification level:
  the client opens the pipe with `SECURITY_IDENTIFICATION`, so the service can't act as the user), then reverts. It refuses
  below medium integrity, AppContainers and anyone not logged on at the PC's screen. Changing the network needs the operators'
  group when the PC has one.
- **The client checks it reached the service.** The pipe's server process must be the service's process as the service control
  manager reports it.
- **Intents, not commands.** `hello`, `status`, `probe`, `killswitch.set`, `killswitch.clear`, `route.server`, `route.clear`,
  `restore`. Every argument is checked as if any program of the user could send it: server addresses must be unicast IPv4, the
  allowed local IP must be one of this PC's, the route's adapter must be up and its gateway is the adapter's own (the caller
  can't give one). Messages over 64 KB close the connection; a protocol version other than 1 is refused.
- **A recovery journal.** Desired, applied and observed for each rule and route (`src/Core/Network/RecoveryJournal.cs`, shared
  with the app). `restore` undoes only what is still exactly as written, forgets what is gone, leaves what someone else changed.
- **Fails closed.** Stopping the service leaves the Firewall rules in place.
- **No hosting library, no WPF, no NuGet packages.** The service control manager is called directly.

## Try it

Without admin (nothing is installed):

```
dotnet run --project proto/servico -c Release -- --selftest
dotnet run --project proto/servico -c Release -- --probe
```

`--selftest` runs the pipe in the same process and checks the refusals, the low-integrity case (a child process with this
user's token lowered to low integrity) and that a valid kill switch reaches the Firewall (denied without admin).
`--probe` says what this account may change.

With admin, to see which service account is enough (virtual account, with a restricted SID, in Network Configuration
Operators, LocalService, LocalSystem):

```
dotnet publish proto/servico -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o proto/servico/bin/publish
powershell -File proto/servico/install-test.ps1        (as admin)
powershell -File proto/servico/user-test.ps1           (as a normal user, while the service runs)
powershell -File proto/servico/install-test.ps1 -Remove (as admin)
```

Results go to `%TEMP%\PickrouteProto-result.txt` and `%TEMP%\PickrouteProto-user-result.txt`.
