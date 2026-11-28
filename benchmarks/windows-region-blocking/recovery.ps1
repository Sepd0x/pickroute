<#
.SYNOPSIS
    Changes one region-blocking rule on purpose and times how long the picker takes to put it back.
    THIS SCRIPT CHANGES WINDOWS FIREWALL. It asks before every case and puts everything back at the end.

.DESCRIPTION
    Give it the DisplayName of one rule a picker wrote (the name you see in Windows Defender Firewall, or in the
    DisplayName column of a snapshot). It reads that rule as it is now (the baseline), then runs these cases:

      delete     removes the rule
      disable    turns the rule off
      program    points the rule at another program (C:\Windows\System32\PING.EXE)
      remove-ip  takes the first address entry out of the rule
      add-ip     adds one address the rule did not have (192.0.2.77, a documentation address never used on the internet)

    Each case runs -Rounds times (3 by default). After each change it reads the rule once a second, for up to -TimeoutSec
    seconds (60 by default), and writes down how long it took until the rule was the same as the baseline again, or that it
    did not come back. When the picker does not put it back, the script does, so the next round starts from the same place.

      restore    makes a control rule named "Benchmark control rule" (it blocks only 192.0.2.10, another documentation
                 address), then asks you to undo with the picker (Pickroute.exe --restore, or the picker's Unblock all).
                 It then checks that the control rule is still there and unchanged, and whether the picker's rule went.
                 Runs once.

    Before each case it says what it will do and waits for you to type YES. QUIT stops at once. Whatever happens (also on
    QUIT, an error or Ctrl+C), the end puts the picker's rule back as it was and deletes the control rule.

    The results go to results\recovery-<Picker>.csv: Picker, RuleName, Case, Round, Result, Seconds, TimeUtc, Note.

    Needs PowerShell run as administrator (Windows Firewall only takes changes from an administrator). It does not ask for
    elevation itself: open PowerShell with "Run as administrator" first.

.PARAMETER RuleName
    The DisplayName of the rule to test. Exactly one rule must have it.

.PARAMETER Picker
    A short name for the results file and rows, for example pickroute or server-picker-x.

.PARAMETER Cases
    Which cases to run. Default: all six, in the order above.

.PARAMETER Rounds
    How many times each change case runs. Default 3.

.PARAMETER TimeoutSec
    How long to wait for the rule to come back. Default 60.

.EXAMPLE
    .\recovery.ps1 -RuleName 'Pickroute - CS2 regions turned off' -Picker pickroute
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$RuleName,
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Picker,
    [ValidateSet('delete', 'disable', 'program', 'remove-ip', 'add-ip', 'restore')]
    [string[]]$Cases = @('delete', 'disable', 'program', 'remove-ip', 'add-ip', 'restore'),
    [ValidateRange(1, 10)][int]$Rounds = 3,
    [ValidateRange(5, 600)][int]$TimeoutSec = 60,
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults, so the default folder is worked out here.
if (-not $OutDir) { $OutDir = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'results' }

$ControlName = 'Benchmark control rule'
$ControlId = 'Benchmark-control-rule'
$ControlAddress = '192.0.2.10'
$ExtraAddress = '192.0.2.77'
$OtherProgram = Join-Path $env:SystemRoot 'System32\PING.EXE'
$Pending = $false    # a change of ours is on the rule and not yet put back
$UndoDone = $false   # the restore case ran: the picker's own undo may have removed its rule on purpose

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'This script changes Windows Firewall, so it needs PowerShell opened with "Run as administrator".'
    Write-Host 'Nothing was changed.'
    exit 1
}

$Pattern = [System.Management.Automation.WildcardPattern]::Escape($RuleName)

function Read-Rule {
    $found = @(Get-NetFirewallRule -DisplayName $Pattern -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $RuleName })
    if ($found.Count -eq 0) { return $null }
    if ($found.Count -gt 1) { return [pscustomobject]@{ Count = $found.Count; Key = "duplicate x$($found.Count)" } }
    $rule = $found[0]
    $app = $rule | Get-NetFirewallApplicationFilter
    $addr = $rule | Get-NetFirewallAddressFilter
    $port = $rule | Get-NetFirewallPortFilter
    $remote = @($addr.RemoteAddress | ForEach-Object { "$_" })
    $program = 'Any'
    if ($app.Program) { $program = "$($app.Program)" }
    $remotePort = (@($port.RemotePort | ForEach-Object { "$_" }) -join ',')
    $state = [pscustomobject]@{
        Count       = 1
        Enabled     = "$($rule.Enabled)"
        Direction   = "$($rule.Direction)"
        Action      = "$($rule.Action)"
        Profile     = "$($rule.Profile)"
        Program     = $program
        Protocol    = "$($port.Protocol)"
        RemotePort  = $remotePort
        Remote      = $remote
        Group       = "$($rule.Group)"
        Description = "$($rule.Description)"
        Key         = ''
    }
    $state.Key = 'enabled={0}; direction={1}; action={2}; profile={3}; program={4}; protocol={5}; ports={6}; remote={7}' -f `
        $state.Enabled, $state.Direction, $state.Action, $state.Profile, $state.Program, $state.Protocol, $state.RemotePort,
        ((@($remote | Sort-Object -Unique)) -join ',')
    return $state
}

function Restore-Baseline {
    $now = Read-Rule
    if ($null -ne $now -and $now.Key -eq $script:Base.Key) { return }
    if ($null -ne $now -and $now.Count -gt 1) {
        Get-NetFirewallRule -DisplayName $Pattern | Where-Object { $_.DisplayName -eq $RuleName } | Remove-NetFirewallRule
        $now = $null
    }
    if ($null -eq $now) {
        $p = @{
            DisplayName   = $RuleName
            Direction     = $script:Base.Direction
            Action        = $script:Base.Action
            Profile       = $script:Base.Profile
            Enabled       = $script:Base.Enabled
            Program       = $script:Base.Program
            Protocol      = $script:Base.Protocol
            RemoteAddress = $script:Base.Remote
        }
        if ($script:Base.Group) { $p.Group = $script:Base.Group }
        if ($script:Base.Description) { $p.Description = $script:Base.Description }
        if ($script:Base.RemotePort -and $script:Base.RemotePort -ne 'Any') { $p.RemotePort = @($script:Base.RemotePort -split ',') }
        New-NetFirewallRule @p | Out-Null
    } else {
        Set-NetFirewallRule -DisplayName $Pattern -Enabled $script:Base.Enabled -Program $script:Base.Program `
            -RemoteAddress $script:Base.Remote -Profile $script:Base.Profile
    }
}

function Wait-Baseline([int]$seconds) {
    # Returns the seconds until the rule matched the baseline again, or -1.
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $seconds) {
        Start-Sleep -Milliseconds 1000
        $now = Read-Rule
        if ($null -ne $now -and $now.Key -eq $script:Base.Key) { return [math]::Round($clock.Elapsed.TotalSeconds, 1) }
    }
    return -1
}

function Ask([string]$what) {
    Write-Host ''
    Write-Host $what
    $answer = Read-Host 'Type YES to go ahead, SKIP to skip this case, or QUIT to stop and put everything back'
    if ($null -eq $answer) { return 'skip' }
    switch ($answer.Trim().ToUpperInvariant()) {
        'YES' { return 'yes' }
        'QUIT' { return 'quit' }
        default { return 'skip' }
    }
}

$results = New-Object System.Collections.Generic.List[object]
function Add-Result($case, $round, $result, $seconds, $note) {
    $results.Add([pscustomobject]@{
        Picker = $Picker; RuleName = $RuleName; Case = $case; Round = $round; Result = $result
        Seconds = $seconds; TimeUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss'); Note = $note
    })
}

$Base = Read-Rule
if ($null -eq $Base) { Write-Host "No rule with the DisplayName '$RuleName'. Nothing was changed."; exit 1 }
if ($Base.Count -gt 1) { Write-Host "$($Base.Count) rules have the DisplayName '$RuleName'; pick a name only one rule has. Nothing was changed."; exit 1 }

foreach ($p in @(Get-NetFirewallProfile -PolicyStore ActiveStore)) {
    if ("$($p.Enabled)" -ne 'True') { Write-Host "Note: Windows Firewall is off for the $($p.Name) profile." }
}
Write-Host "Rule under test: $RuleName"
Write-Host "As it is now: $($Base.Key)"
Write-Host "Each change case runs $Rounds times and waits up to $TimeoutSec s. Keep the picker open (and the game closed)."

$descriptions = @{
    'delete'    = "Case delete: removes the rule '$RuleName', $Rounds times."
    'disable'   = "Case disable: turns the rule '$RuleName' off, $Rounds times."
    'program'   = "Case program: points the rule '$RuleName' at $OtherProgram, $Rounds times."
    'remove-ip' = "Case remove-ip: takes the first address entry out of the rule '$RuleName', $Rounds times."
    'add-ip'    = "Case add-ip: adds $ExtraAddress to the rule '$RuleName', $Rounds times."
    'restore'   = "Case restore: makes the rule '$ControlName' (blocks only $ControlAddress), then you undo with the picker, once."
}

$outFile = $null
try {
    foreach ($case in $Cases) {
        $answer = Ask $descriptions[$case]
        if ($answer -eq 'quit') { Add-Result $case 0 'stopped' '' 'QUIT typed'; break }
        if ($answer -ne 'yes') { Add-Result $case 0 'skipped' '' 'not confirmed'; continue }

        if ($case -eq 'restore') {
            Get-NetFirewallRule -Name $ControlId -ErrorAction SilentlyContinue | Remove-NetFirewallRule
            New-NetFirewallRule -Name $ControlId -DisplayName $ControlName -Group 'Benchmark' -Direction Outbound -Action Block `
                -RemoteAddress $ControlAddress -Profile Any -Enabled True `
                -Description "Made by benchmarks/windows-region-blocking/recovery.ps1 to check that an undo leaves other rules alone. Blocks only $ControlAddress (TEST-NET-1)." | Out-Null
            $controlBefore = (Get-NetFirewallRule -Name $ControlId | Get-NetFirewallAddressFilter).RemoteAddress -join ','
            Write-Host ''
            Write-Host "Made '$ControlName'. Now undo with the picker:"
            Write-Host '  Pickroute: in an administrator window run  Pickroute.exe --restore  (or press Allow all in Regions).'
            Write-Host '  Other pickers: their Unblock all button.'
            Write-Host '  Do not use a button that resets the whole Windows Firewall, unless you made a backup first (README).'
            $null = Read-Host 'Type DONE when the picker has finished'
            $script:UndoDone = $true
            $control = Get-NetFirewallRule -Name $ControlId -ErrorAction SilentlyContinue
            if ($null -eq $control) { $controlResult = 'control rule removed' }
            else {
                $controlNow = ($control | Get-NetFirewallAddressFilter).RemoteAddress -join ','
                if ("$($control.Enabled)" -eq 'True' -and $controlNow -eq $controlBefore) { $controlResult = 'control rule untouched' }
                else { $controlResult = 'control rule changed' }
            }
            $target = Read-Rule
            if ($null -eq $target) { $targetResult = 'picker rule removed' }
            elseif ($target.Key -eq $Base.Key) { $targetResult = 'picker rule still there' }
            else { $targetResult = 'picker rule changed' }
            Add-Result 'restore' 1 $controlResult '' $targetResult
            Write-Host "$controlResult; $targetResult."
            Get-NetFirewallRule -Name $ControlId -ErrorAction SilentlyContinue | Remove-NetFirewallRule
            Write-Host "Deleted '$ControlName'."
            continue
        }

        if ($case -eq 'disable' -and $Base.Enabled -ne 'True') { Add-Result $case 0 'skipped' '' 'rule was already off'; continue }
        $isAny = ($Base.Remote.Count -eq 0 -or ($Base.Remote.Count -eq 1 -and $Base.Remote[0] -eq 'Any'))
        if (($case -eq 'remove-ip' -or $case -eq 'add-ip') -and $isAny) { Add-Result $case 0 'skipped' '' 'rule has no address list'; continue }
        if ($case -eq 'remove-ip' -and $Base.Remote.Count -lt 2) { Add-Result $case 0 'skipped' '' 'rule has only one address entry'; continue }

        for ($round = 1; $round -le $Rounds; $round++) {
            Restore-Baseline
            Start-Sleep -Seconds 2
            $script:Pending = $true
            switch ($case) {
                'delete' { Get-NetFirewallRule -DisplayName $Pattern | Where-Object { $_.DisplayName -eq $RuleName } | Remove-NetFirewallRule }
                'disable' { Set-NetFirewallRule -DisplayName $Pattern -Enabled False }
                'program' { Set-NetFirewallRule -DisplayName $Pattern -Program $OtherProgram }
                'remove-ip' { Set-NetFirewallRule -DisplayName $Pattern -RemoteAddress @($Base.Remote | Select-Object -Skip 1) }
                'add-ip' { Set-NetFirewallRule -DisplayName $Pattern -RemoteAddress (@($Base.Remote) + $ExtraAddress) }
            }
            $seconds = Wait-Baseline $TimeoutSec
            if ($seconds -ge 0) {
                Add-Result $case $round 'put back by the picker' $seconds ''
                Write-Host ("  {0} round {1}: put back by the picker in {2} s" -f $case, $round, $seconds)
            } else {
                $now = Read-Rule
                $state = 'missing'
                if ($null -ne $now) { $state = $now.Key }
                Add-Result $case $round "not put back in $TimeoutSec s" '' "rule after the wait: $state"
                Write-Host ("  {0} round {1}: not put back in {2} s; the script puts it back" -f $case, $round, $TimeoutSec)
                Restore-Baseline
            }
            $script:Pending = $false
        }
    }
}
finally {
    # Always leave the firewall as it was: the picker's rule as at the start, and no control rule.
    try { Get-NetFirewallRule -Name $ControlId -ErrorAction SilentlyContinue | Remove-NetFirewallRule } catch { Write-Host "Could not delete '$ControlName': $($_.Exception.Message)" }
    $now = Read-Rule
    if ($null -eq $now -or $now.Key -ne $Base.Key) {
        if ($script:UndoDone -and $null -eq $now -and -not $script:Pending) {
            Write-Host ''
            Write-Host "The picker's rule is gone (the undo in the restore case removed it)."
            $answer = Read-Host 'Type BACK to put it back as it was at the start, or LEAVE to leave it off'
            if ($null -ne $answer -and $answer.Trim().ToUpperInvariant() -eq 'BACK') { Restore-Baseline; Write-Host 'Put back.' }
            else { Write-Host 'Left off. Turn the regions off again in the picker if you want the block back.' }
        } else {
            try { Restore-Baseline; Write-Host "Put '$RuleName' back as it was at the start." }
            catch { Write-Host "Could not put '$RuleName' back: $($_.Exception.Message). Turn the regions off again in the picker." }
        }
    }
    if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
    $outFile = Join-Path $OutDir ("recovery-$Picker.csv")
    $results | Select-Object Picker, RuleName, Case, Round, Result, Seconds, TimeUtc, Note |
        Export-Csv -LiteralPath $outFile -NoTypeInformation -Encoding UTF8
    Write-Host ''
    Write-Host "Wrote $($results.Count) rows to $outFile"
}
