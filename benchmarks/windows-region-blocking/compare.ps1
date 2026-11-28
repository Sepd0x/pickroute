<#
.SYNOPSIS
    Compares two snapshots from snapshot.ps1 and says which rules came in, went out or changed. Read only.

.DESCRIPTION
    Rules are matched by DisplayName, the name you see in Windows Defender Firewall. (The Name column is an ID that Windows
    gives a rule made through the firewall API, and a picker that writes its rule again gets a new ID, so it can't be the key.)
    When a DisplayName is on one rule in both files, a difference is shown field by field as "changed". When several rules
    share a DisplayName, they are compared as a set: rows only in the new file "came in", rows only in the old file "went out".

    For every rule that came in, it also says the scope: "every program" when Program is Any, otherwise the program.

.PARAMETER Before
    The older CSV, for example results\01-before.csv.

.PARAMETER After
    The newer CSV, for example results\02-pickroute.csv.

.PARAMETER Out
    Optional. Also writes the differences to this CSV (Change, DisplayName, Field, Before, After).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\compare.ps1 results\01-before.csv results\02-pickroute.csv -Out results\diff-pickroute.csv
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Before,
    [Parameter(Mandatory = $true, Position = 1)][string]$After,
    [string]$Out
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$fields = 'Program', 'RemoteAddress', 'Enabled', 'Profile'

function Get-Signature($row) { return ($fields | ForEach-Object { "$($row.$_)" }) -join ' | ' }

function Get-Scope($row) {
    if ("$($row.Program)" -eq 'Any') { return 'every program' }
    return 'only ' + (Split-Path -Leaf "$($row.Program)")
}

function Count-Addresses($row) {
    $a = "$($row.RemoteAddress)"
    if ($a -eq 'Any' -or $a -eq '') { return 'any address' }
    return '{0} address entries' -f @($a -split ';').Count
}

$old = @(Import-Csv -LiteralPath $Before)
$new = @(Import-Csv -LiteralPath $After)
$oldBy = @{}; foreach ($r in $old) { $k = "$($r.DisplayName)"; if (-not $oldBy.ContainsKey($k)) { $oldBy[$k] = New-Object System.Collections.ArrayList }; [void]$oldBy[$k].Add($r) }
$newBy = @{}; foreach ($r in $new) { $k = "$($r.DisplayName)"; if (-not $newBy.ContainsKey($k)) { $newBy[$k] = New-Object System.Collections.ArrayList }; [void]$newBy[$k].Add($r) }

$changes = New-Object System.Collections.Generic.List[object]
function Add-Change($change, $name, $field, $b, $a) {
    $changes.Add([pscustomobject]@{ Change = $change; DisplayName = $name; Field = $field; Before = $b; After = $a })
}

$names = @(@($oldBy.Keys) + @($newBy.Keys) | Sort-Object -Unique)
foreach ($name in $names) {
    $o = @(); if ($oldBy.ContainsKey($name)) { $o = @($oldBy[$name]) }
    $n = @(); if ($newBy.ContainsKey($name)) { $n = @($newBy[$name]) }

    if ($o.Count -eq 1 -and $n.Count -eq 1) {
        foreach ($f in $fields) {
            if ("$($o[0].$f)" -ne "$($n[0].$f)") { Add-Change 'changed' $name $f "$($o[0].$f)" "$($n[0].$f)" }
        }
        continue
    }
    # Several rules (or none) with this name on one side: compare the rows as a set.
    $left = New-Object System.Collections.ArrayList; foreach ($r in $o) { [void]$left.Add((Get-Signature $r)) }
    foreach ($r in $n) {
        $sig = Get-Signature $r
        $i = $left.IndexOf($sig)
        if ($i -ge 0) { $left.RemoveAt($i); continue }
        Add-Change 'came in' $name 'scope' '' ('{0}, {1}, enabled={2}, profile={3}' -f (Get-Scope $r), (Count-Addresses $r), $r.Enabled, $r.Profile)
        Add-Change 'came in' $name 'Program' '' "$($r.Program)"
        Add-Change 'came in' $name 'RemoteAddress' '' "$($r.RemoteAddress)"
    }
    foreach ($r in $o) {
        $sig = Get-Signature $r
        $i = $left.IndexOf($sig)
        if ($i -lt 0) { continue }
        $left.RemoveAt($i)
        Add-Change 'went out' $name 'scope' ('{0}, {1}' -f (Get-Scope $r), (Count-Addresses $r)) ''
    }
}

$cameIn = @($changes | Where-Object { $_.Change -eq 'came in' -and $_.Field -eq 'scope' })
$wentOut = @($changes | Where-Object { $_.Change -eq 'went out' })
$changed = @($changes | Where-Object { $_.Change -eq 'changed' } | Select-Object -ExpandProperty DisplayName -Unique)

Write-Host ("Before: {0} rules ({1})" -f $old.Count, (Split-Path -Leaf $Before))
Write-Host ("After:  {0} rules ({1})" -f $new.Count, (Split-Path -Leaf $After))
Write-Host ("Came in: {0}   Went out: {1}   Changed: {2}" -f $cameIn.Count, $wentOut.Count, $changed.Count)
Write-Host ''
foreach ($c in $cameIn) { Write-Host ("+ {0}: {1}" -f $c.DisplayName, $c.After) }
foreach ($c in $wentOut) { Write-Host ("- {0}: {1}" -f $c.DisplayName, $c.Before) }
foreach ($c in @($changes | Where-Object { $_.Change -eq 'changed' })) {
    Write-Host ("~ {0}: {1} was '{2}', is '{3}'" -f $c.DisplayName, $c.Field, $c.Before, $c.After)
}
if ($changes.Count -eq 0) { Write-Host 'No differences.' }

$everyProgram = @($cameIn | Where-Object { $_.After -like 'every program*' }).Count
if ($cameIn.Count -gt 0) {
    Write-Host ''
    Write-Host ("Of the rules that came in: {0} block for every program, {1} for one program." -f $everyProgram, ($cameIn.Count - $everyProgram))
}

if ($Out) {
    $changes | Select-Object Change, DisplayName, Field, Before, After | Export-Csv -LiteralPath $Out -NoTypeInformation -Encoding UTF8
    Write-Host ("Wrote the differences to {0}" -f $Out)
}
