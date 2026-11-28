<#
.SYNOPSIS
    Writes every active outbound Block rule of Windows Firewall to a CSV. Read only: it changes nothing.

.DESCRIPTION
    Reads the active policy (Get-NetFirewallRule -PolicyStore ActiveStore -Direction Outbound -Action Block), then for each
    rule its application filter (Program) and address filter (RemoteAddress), and writes one row per rule:
    Name, DisplayName, Program, RemoteAddress, Enabled, Profile.

    Before writing, it takes out what is personal:
      - your user folder becomes %USERPROFILE%, other user folders become C:\Users\<user>
      - user SIDs (S-1-5-21-...) become S-1-5-21-<sid>
      - private, link-local and loopback addresses in RemoteAddress become <private>
    Local addresses are not read at all.

    Next to the CSV it writes <Label>.env.txt: the date (UTC), the Windows version and build, whether Windows Firewall is on
    for each profile, the number of rules, and, for each file given with -Exe, its file name, version and SHA-256 (no path).

    No administrator rights needed: reading the firewall policy works as a normal user.

.PARAMETER Label
    Name of this snapshot, for example 01-before or 02-pickroute. Used for the file names.

.PARAMETER OutDir
    Folder for the files. Default: the results folder next to this script.

.PARAMETER Exe
    Optional. Paths of the programs under test (Pickroute.exe, the other picker). Only the file name, version and SHA-256
    are written.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\snapshot.ps1 -Label 01-before
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Label,
    [string]$OutDir = '',
    [string[]]$Exe = @()
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults, so the default folder is worked out here.
if (-not $OutDir) { $OutDir = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'results' }

function Test-PrivateAddress([string]$entry) {
    # An entry can be one address, a range (a-b) or a subnet (a/b). The first address decides.
    $first = ($entry -split '[-/]')[0].Trim()
    $ip = $null
    if (-not [System.Net.IPAddress]::TryParse($first, [ref]$ip)) { return $false }
    $b = $ip.GetAddressBytes()
    if ($ip.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork) {
        if ($b[0] -eq 10) { return $true }
        if ($b[0] -eq 127) { return $true }
        if ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) { return $true }
        if ($b[0] -eq 192 -and $b[1] -eq 168) { return $true }
        if ($b[0] -eq 169 -and $b[1] -eq 254) { return $true }
        if ($b[0] -eq 100 -and $b[1] -ge 64 -and $b[1] -le 127) { return $true }
        return $false
    }
    if ($ip.IsIPv6LinkLocal -or $ip.IsIPv6SiteLocal -or [System.Net.IPAddress]::IsLoopback($ip)) { return $true }
    if (($b[0] -band 0xFE) -eq 0xFC) { return $true }   # fc00::/7, unique local
    return $false
}

function Clean-Text([string]$text) {
    if ([string]::IsNullOrEmpty($text)) { return $text }
    $out = $text
    if ($env:USERPROFILE) {
        $out = [regex]::Replace($out, [regex]::Escape($env:USERPROFILE), '%USERPROFILE%', 'IgnoreCase')
    }
    $out = [regex]::Replace($out, '(?i)([A-Z]:\\Users\\)(?!Public\\|Default\\)[^\\;,]+', '$1<user>')
    $out = [regex]::Replace($out, 'S-1-5-21-[0-9-]+', 'S-1-5-21-<sid>')
    return $out
}

function Join-Addresses($addresses) {
    $list = @($addresses | Where-Object { $_ -ne $null -and "$_" -ne '' } | ForEach-Object { "$_" })
    if ($list.Count -eq 0) { return 'Any' }
    $clean = foreach ($a in $list) { if (Test-PrivateAddress $a) { '<private>' } else { $a } }
    # Sorted, so two snapshots of the same rule always read the same.
    return (@($clean | Sort-Object -Unique) -join ';')
}

if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$csvPath = Join-Path $OutDir ($Label + '.csv')
$envPath = Join-Path $OutDir ($Label + '.env.txt')

$rules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Direction Outbound -Action Block -ErrorAction SilentlyContinue)

$rows = foreach ($rule in $rules) {
    $app = $rule | Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue
    $addr = $rule | Get-NetFirewallAddressFilter -ErrorAction SilentlyContinue
    $program = 'Any'
    if ($app -and $app.Program) { $program = "$($app.Program)" }
    $remote = 'Any'
    if ($addr) { $remote = Join-Addresses $addr.RemoteAddress }
    [pscustomobject]@{
        Name          = Clean-Text "$($rule.Name)"
        DisplayName   = Clean-Text "$($rule.DisplayName)"
        Program       = Clean-Text $program
        RemoteAddress = $remote
        Enabled       = "$($rule.Enabled)"
        Profile       = "$($rule.Profile)"
    }
}
$rows = @($rows | Sort-Object DisplayName, Program, RemoteAddress, Name)
$rows | Select-Object Name, DisplayName, Program, RemoteAddress, Enabled, Profile |
    Export-Csv -LiteralPath $csvPath -NoTypeInformation -Encoding UTF8

# Facts about the PC that make the result repeatable, without naming the PC or the user.
$os = Get-CimInstance Win32_OperatingSystem
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("label: $Label")
$lines.Add("taken (UTC): " + (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss'))
$lines.Add("windows: $($os.Caption) $($os.Version) build $($os.BuildNumber)")
$lines.Add("powershell: $($PSVersionTable.PSVersion)")
foreach ($p in @(Get-NetFirewallProfile -PolicyStore ActiveStore -ErrorAction SilentlyContinue)) {
    $lines.Add("firewall profile $($p.Name): enabled=$($p.Enabled)")
}
$lines.Add("outbound block rules: $($rows.Count)")
foreach ($path in $Exe) {
    if (-not (Test-Path -LiteralPath $path)) { $lines.Add("exe not found: " + (Split-Path -Leaf $path)); continue }
    $item = Get-Item -LiteralPath $path
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    $ver = $item.VersionInfo.ProductVersion
    if (-not $ver) { $ver = $item.VersionInfo.FileVersion }
    $lines.Add("exe: $($item.Name) version=$ver size=$($item.Length) sha256=$hash")
}
Set-Content -LiteralPath $envPath -Value $lines -Encoding UTF8

Write-Host ("Wrote {0} outbound block rules to {1}" -f $rows.Count, $csvPath)
Write-Host ("Wrote the PC facts to {0}" -f $envPath)
$any = @($rows | Where-Object { $_.Program -eq 'Any' }).Count
Write-Host ("Rules for every program (Program = Any): {0}. Rules for one program: {1}." -f $any, ($rows.Count - $any))
