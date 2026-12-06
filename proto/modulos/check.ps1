# Builds the example module twice (framework-dependent and self-contained single-file) and the host, then runs every check.
# As the person: .\check.ps1          As admin (one UAC): .\check.ps1 -Admin
param([switch]$Admin)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$out = Join-Path $here 'out'
if (-not $Admin -or ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) {
    dotnet publish "$here\Example" -c Release -o "$out\fd" --self-contained false -v q -nologo | Out-Host
    dotnet publish "$here\Example" -c Release -o "$out\sc" --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -v q -nologo | Out-Host
    dotnet build "$here\Host" -c Release -v q -nologo | Out-Host
}
$exe = Join-Path $here 'Host\bin\Release\net10.0-windows\win-x64\ProtoHost.exe'
# Installed modules go under out\installed: a shell that runs inside a packaged (MSIX) app sees its own copy of %LOCALAPPDATA%,
# and a module started with Explorer as parent wouldn't find files installed there
$env:PROTO_STORE = Join-Path $out 'installed'
if ($Admin) {
    $file = Join-Path $out 'check-admin.md'
    Start-Process -FilePath $exe -ArgumentList '--check', '--out', "`"$file`"" -Verb RunAs -Wait
} else {
    $file = Join-Path $out 'check.md'
    & $exe --check --out $file
}
Write-Host "Results: $file"
