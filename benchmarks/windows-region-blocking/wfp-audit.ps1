<#
.SYNOPSIS
    OPTIONAL. Records which programs Windows let through, and which it blocked, to the addresses of one region rule.
    THIS SCRIPT CHANGES THE WINDOWS AUDIT POLICY for a few minutes and always puts it back.

.DESCRIPTION
    A snapshot shows what a rule says. This shows what Windows did: the Windows Filtering Platform writes event 5156 when it
    allows a connection and 5157 when it blocks one, with the program and the address. Those events are off by default.

    What it does, in order:
      1. Reads the address list of the rule you name (-RuleName).
      2. Asks you to type YES.
      3. Saves the whole audit policy to a backup file (auditpol /backup) in your TEMP folder.
      4. Turns on the subcategory "Filtering Platform Connection" for success and failure. It is set by its GUID,
         {0CCE9226-69AE-11D9-BED3-505054503030}, so it works in any Windows language.
      5. Unless -NoProbe: this PowerShell window tries a TCP connection to the first address of the rule, so there is a
         second program (powershell.exe) trying the same address as the game.
      6. Waits -Seconds (120 by default). Start the game in that time: CS2 tries every region when it starts.
         Press Enter to stop early.
      7. Puts the audit policy back from the backup (auditpol /restore). This runs also on an error or Ctrl+C.
      8. Reads the 5156 and 5157 events of that time whose destination is in the rule, and writes
         results\wfp-<Label>.csv: TimeUtc, Event, Result, Program, Direction, DestAddress, DestPort, Protocol.
         Only the program's file name is kept (not its folder), and the local address is not written.

    Needs PowerShell run as administrator. It does not ask for elevation itself.

.PARAMETER RuleName
    The DisplayName of the region rule whose addresses to watch.

.PARAMETER Label
    Name for the results file, for example pickroute or server-picker-x.

.PARAMETER Seconds
    How long to record. Default 120.

.PARAMETER NoProbe
    Do not make the test connection from this PowerShell window.

.EXAMPLE
    .\wfp-audit.ps1 -RuleName 'Pickroute - CS2 regions turned off' -Label pickroute
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$RuleName,
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Label,
    [ValidateRange(10, 900)][int]$Seconds = 120,
    [switch]$NoProbe,
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults, so the default folder is worked out here.
if (-not $OutDir) { $OutDir = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'results' }

$SubcategoryGuid = '{0CCE9226-69AE-11D9-BED3-505054503030}'   # Filtering Platform Connection

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'This script changes the audit policy and reads the Security log, so it needs PowerShell opened with "Run as administrator".'
    Write-Host 'Nothing was changed.'
    exit 1
}

function ConvertTo-Number([string]$text) {
    $ip = [System.Net.IPAddress]::Parse($text.Trim())
    $b = $ip.GetAddressBytes()
    return ([uint32]$b[0] * 16777216) + ([uint32]$b[1] * 65536) + ([uint32]$b[2] * 256) + [uint32]$b[3]
}

function ConvertTo-Range([string]$entry) {
    # One IPv4 address, a range (a-b), or a subnet (a/24 or a/255.255.255.0). Anything else (IPv6, keywords) is skipped.
    $e = $entry.Trim()
    if ($e -notmatch '^[0-9./-]+$') { return $null }
    if ($e -match '^([0-9.]+)-([0-9.]+)$') { return @((ConvertTo-Number $Matches[1]), (ConvertTo-Number $Matches[2])) }
    if ($e -match '^([0-9.]+)/([0-9.]+)$') {
        $start = ConvertTo-Number $Matches[1]
        $maskText = $Matches[2]
        if ($maskText -match '^\d+$') { $bits = [int]$maskText }
        else { $m = ConvertTo-Number $maskText; $bits = 0; while ($bits -lt 32 -and ($m -band ([uint32]1 -shl (31 - $bits)))) { $bits++ } }
        $size = [math]::Pow(2, 32 - $bits)
        $start = [uint32]([math]::Floor($start / $size) * $size)
        return @($start, [uint32]($start + $size - 1))
    }
    $n = ConvertTo-Number $e
    return @($n, $n)
}

$pattern = [System.Management.Automation.WildcardPattern]::Escape($RuleName)
$rule = @(Get-NetFirewallRule -DisplayName $pattern -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $RuleName })
if ($rule.Count -ne 1) { Write-Host "Found $($rule.Count) rules with the DisplayName '$RuleName'; it must be exactly one. Nothing was changed."; exit 1 }
$entries = @(($rule[0] | Get-NetFirewallAddressFilter).RemoteAddress | ForEach-Object { "$_" })
$ranges = @($entries | ForEach-Object { $r = ConvertTo-Range $_; if ($null -ne $r) { , $r } })
if ($ranges.Count -eq 0) { Write-Host "The rule '$RuleName' has no IPv4 address list to watch. Nothing was changed."; exit 1 }
$firstAddress = ($entries[0] -split '[-/]')[0]

function Test-InRule([string]$address) {
    $ip = $null
    if (-not [System.Net.IPAddress]::TryParse($address, [ref]$ip)) { return $false }
    if ($ip.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) { return $false }
    $n = ConvertTo-Number $address
    foreach ($r in $ranges) { if ($n -ge $r[0] -and $n -le $r[1]) { return $true } }
    return $false
}

Write-Host "Rule: $RuleName ($($entries.Count) address entries)."
Write-Host "This turns on the Windows audit of allowed and blocked connections for $Seconds s, then puts the audit policy back"
Write-Host 'from a backup. Windows writes many events while it is on; they stay in the Security log as other events do.'
$answer = Read-Host 'Type YES to go ahead'
if ($null -eq $answer -or $answer.Trim().ToUpperInvariant() -ne 'YES') { Write-Host 'Nothing was changed.'; exit 0 }

$backupDir = Join-Path $env:TEMP 'pickroute-benchmark'
if (-not (Test-Path -LiteralPath $backupDir)) { New-Item -ItemType Directory -Path $backupDir | Out-Null }
$backup = Join-Path $backupDir ('auditpol-backup-' + (Get-Date).ToString('yyyyMMdd-HHmmss') + '.csv')
& auditpol.exe /backup "/file:$backup" | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $backup)) { Write-Host 'Could not save the audit policy, so nothing was changed.'; exit 1 }
Write-Host "Saved the audit policy to $backup"

$start = Get-Date
$restored = $false
try {
    & auditpol.exe /set "/subcategory:$SubcategoryGuid" /success:enable /failure:enable | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "auditpol /set failed with code $LASTEXITCODE" }
    Write-Host 'Audit of allowed and blocked connections is on.'

    if (-not $NoProbe) {
        $client = New-Object System.Net.Sockets.TcpClient
        try {
            $task = $client.ConnectAsync($firstAddress, 27015)
            $null = $task.Wait(3000)
            Write-Host "Test connection from powershell.exe to $firstAddress made (the result is in the events, not here)."
        } catch {
            Write-Host "Test connection from powershell.exe to $firstAddress made; Windows answered: $($_.Exception.InnerException.Message)"
        } finally { $client.Close() }
    }

    Write-Host ''
    Write-Host "Start CS2 now (or the game of this rule) and wait in the main menu. Recording for $Seconds s; press Enter to stop early."
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $nextNote = 30
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
        Start-Sleep -Milliseconds 500
        try { if ([Console]::KeyAvailable -and [Console]::ReadKey($true).Key -eq 'Enter') { break } } catch { }
        if ($clock.Elapsed.TotalSeconds -ge $nextNote) { Write-Host ("  {0} s left" -f [math]::Max(0, [int]($Seconds - $clock.Elapsed.TotalSeconds))); $nextNote += 30 }
    }
}
finally {
    & auditpol.exe /restore "/file:$backup" | Out-Null
    if ($LASTEXITCODE -eq 0) { $restored = $true; Write-Host 'Audit policy put back as it was.' }
    else {
        Write-Host 'COULD NOT put the audit policy back. Run this in an administrator window:'
        Write-Host "  auditpol /restore /file:`"$backup`""
    }
}
$end = Get-Date

$events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Security'; Id = 5156, 5157; StartTime = $start; EndTime = $end } -ErrorAction SilentlyContinue)
$rows = foreach ($e in $events) {
    $xml = [xml]$e.ToXml()
    $data = @{}
    foreach ($d in $xml.Event.EventData.Data) { $data[$d.GetAttribute('Name')] = $d.InnerText }
    if (-not $data.ContainsKey('DestAddress') -or -not (Test-InRule $data['DestAddress'])) { continue }
    $program = ''
    if ($data.ContainsKey('Application') -and $data['Application']) { $program = Split-Path -Leaf $data['Application'] }
    $direction = $data['Direction']
    if ($direction -eq '%%14592') { $direction = 'Inbound' } elseif ($direction -eq '%%14593') { $direction = 'Outbound' }
    $result = 'allowed'
    if ($e.Id -eq 5157) { $result = 'blocked' }
    [pscustomobject]@{
        TimeUtc     = $e.TimeCreated.ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss.fff')
        Event       = $e.Id
        Result      = $result
        Program     = $program
        Direction   = $direction
        DestAddress = $data['DestAddress']
        DestPort    = "$($data['DestPort'])"
        Protocol    = "$($data['Protocol'])"
    }
}
$rows = @($rows)

if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$outFile = Join-Path $OutDir ("wfp-$Label.csv")
$rows | Select-Object TimeUtc, Event, Result, Program, Direction, DestAddress, DestPort, Protocol |
    Export-Csv -LiteralPath $outFile -NoTypeInformation -Encoding UTF8

Write-Host ''
Write-Host ("{0} events to the rule's addresses, written to {1}" -f $rows.Count, $outFile)
$rows | Group-Object Program, Result | Sort-Object Name | ForEach-Object { Write-Host ("  {0}: {1}" -f $_.Name, $_.Count) }
if (-not $restored) { exit 2 }
