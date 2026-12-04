#Requires -RunAsAdministrator
<#
  Installs the prototype service under each candidate account in turn, asks it what it may change (Firewall rules, routes, the
  adapter's IPv4 settings; every change undone at once) and removes it again. Then installs it as the account that worked with
  the least rights and leaves it running, so the pipe can be tried from a normal (not admin) window with user-test.ps1. Run
  this script again with -Remove to take everything away.

  Build first, as a normal user:
    dotnet publish proto/servico -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o proto/servico/bin/publish

  Nothing here touches the real app: other service name, other pipe, other rule names ("PickrouteProto - ..."), and the probe
  only uses documentation addresses (192.0.2.x) on the loopback adapter.
#>
param(
    [string]$Built = (Join-Path $PSScriptRoot 'bin\publish'),
    [switch]$Remove
)
$ErrorActionPreference = 'Stop'
$name = 'PickrouteProto'
$dir = Join-Path $env:ProgramFiles 'PickrouteProto'
$data = Join-Path $env:ProgramData 'PickrouteProto'
$exe = Join-Path $dir 'PickrouteServiceProto.exe'
$out = Join-Path $env:TEMP 'PickrouteProto-result.txt'
$netOps = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-556').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
$serviceAccount = "NT SERVICE\$name"

function Say($text) { $text | Tee-Object -FilePath $out -Append | Out-Host }

function Remove-Service {
    if (Get-Service $name -ErrorAction SilentlyContinue) {
        sc.exe stop $name | Out-Null
        (Get-Service $name).WaitForStatus('Stopped', '00:00:15')
        sc.exe delete $name | Out-Null
        Start-Sleep -Milliseconds 500
    }
    net localgroup $netOps $serviceAccount /delete 2>$null | Out-Null
}

if ($Remove) {
    Remove-Service
    # The prototype's own rules, if a test left any (names start with "PickrouteProto - ")
    $fw = New-Object -ComObject HNetCfg.FwPolicy2
    @($fw.Rules | Where-Object { $_.Name -like 'PickrouteProto - *' } | ForEach-Object Name) | ForEach-Object { $fw.Rules.Remove($_) }
    if (Test-Path $dir) { Rename-Item $dir "$dir.removed-$(Get-Date -Format yyyyMMddHHmmss)" }
    'removed (the program folder was renamed, not deleted; the journal in ProgramData stays for reading)'
    return
}

if (-not (Test-Path (Join-Path $Built 'PickrouteServiceProto.exe'))) { throw "build first: $Built has no PickrouteServiceProto.exe" }
"PickrouteProto probe, $(Get-Date -Format s)" | Set-Content $out

# Program Files: only admins may change it, so the service never runs a file a normal program could swap
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item (Join-Path $Built '*') $dir -Force
# ProgramData folder: SYSTEM and Administrators full, the service's own SID modify (set once the service exists), users nothing
New-Item -ItemType Directory -Force $data | Out-Null
icacls $data /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null

$cases = @(
    @{ Label = 'virtual account, unrestricted SID'; Obj = $serviceAccount; Sid = 'unrestricted'; NetOps = $false },
    @{ Label = 'virtual account, restricted SID'; Obj = $serviceAccount; Sid = 'restricted'; NetOps = $false },
    @{ Label = "virtual account in $netOps"; Obj = $serviceAccount; Sid = 'unrestricted'; NetOps = $true },
    @{ Label = 'LocalService'; Obj = 'NT AUTHORITY\LocalService'; Sid = 'unrestricted'; NetOps = $false },
    @{ Label = 'LocalSystem'; Obj = 'LocalSystem'; Sid = 'unrestricted'; NetOps = $false }
)

foreach ($c in $cases) {
    Remove-Service
    Say "`n=== $($c.Label) ==="
    if ($c.Obj -eq 'LocalSystem') { sc.exe create $name binPath= "`"$exe`" --service" start= demand | Out-Null }
    else { sc.exe create $name binPath= "`"$exe`" --service" start= demand obj= $c.Obj | Out-Null }   # virtual and built-in accounts have no password
    sc.exe sidtype $name $c.Sid | Out-Null
    icacls $data /grant "${serviceAccount}:(OI)(CI)M" | Out-Null
    if ($c.NetOps) { net localgroup $netOps $serviceAccount /add | Out-Null }
    try {
        sc.exe start $name | Out-Null
        (Get-Service $name).WaitForStatus('Running', '00:00:15')
        Say (& $exe --client hello)
        Say (& $exe --client probe)
    }
    catch { Say "did not start or answer: $($_.Exception.Message)" }
}

# Leave it running as the account with the least rights that could do all three; LocalSystem otherwise
$text = Get-Content $out -Raw
$blocks = $text -split "`n=== " | Select-Object -Skip 1
$pick = $cases[-1]
foreach ($c in $cases) {
    $b = $blocks | Where-Object { $_.StartsWith($c.Label) } | Select-Object -First 1
    if ($b -and [regex]::Matches($b, '"(firewallWrite|routeWrite|interfaceWrite)":"ok').Count -eq 3) { $pick = $c; break }
}
Remove-Service
Say "`n=== left running as: $($pick.Label) ==="
if ($pick.Obj -eq 'LocalSystem') { sc.exe create $name binPath= "`"$exe`" --service" start= demand | Out-Null }
else { sc.exe create $name binPath= "`"$exe`" --service" start= demand obj= $pick.Obj | Out-Null }
sc.exe sidtype $name $pick.Sid | Out-Null
icacls $data /grant "${serviceAccount}:(OI)(CI)M" | Out-Null
if ($pick.NetOps) { net localgroup $netOps $serviceAccount /add | Out-Null }
sc.exe start $name | Out-Null
(Get-Service $name).WaitForStatus('Running', '00:00:15')
Say "now run user-test.ps1 from a normal PowerShell window (not as admin); afterwards: install-test.ps1 -Remove"
Say "results: $out"
