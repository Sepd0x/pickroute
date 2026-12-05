<#
  Run from a normal PowerShell window (not as admin) while the prototype service runs (install-test.ps1 leaves it running).
  Shows that a normal user reaches the service only through its intents, can't take its pipe, and that the kill switch it asks
  for is written by the service and undone by restore. The kill switch blocks only a documentation address (192.0.2.10).
#>
$ErrorActionPreference = 'Stop'
$exe = Join-Path $env:ProgramFiles 'PickrouteProto\PickrouteServiceProto.exe'
$out = Join-Path $env:TEMP 'PickrouteProto-user-result.txt'
function Say($text) { $text | Tee-Object -FilePath $out -Append | Out-Host }

"PickrouteProto from a normal user, $(Get-Date -Format s)" | Set-Content $out
$me = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if ($me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'run this from a normal window, not as admin' }

Say '--- hello'
Say (& $exe --client hello)
Say '--- try to take the service pipe (must be refused)'
Say (& $exe --squat)
Say '--- no free commands'
Say (& $exe --client run '{"cmd":"netsh advfirewall reset"}')
Say '--- a route through the caller''s own gateway is not a thing; an adapter that does not exist is refused'
Say (& $exe --client route.server '{"ip":"192.0.2.10","ifIndex":999999}')
$local = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } | Select-Object -First 1).IPAddress
Say "--- kill switch for 192.0.2.10, allowed from $local (written by the service, not by this user)"
Say (& $exe --client killswitch.set ('{"servers":["192.0.2.10"],"allowLocalIp":"' + $local + '"}'))
Say '--- status (journal: desired, applied, observed)'
Say (& $exe --client status)
Say '--- restore'
Say (& $exe --client restore)
Say (& $exe --client status)
Say "results: $out"
