# UI smoke test: opens the Debug build (no admin, no UAC prompt) in a new data folder, visits every page of the sidebar, the
# groups inside a page, the drop-downs and the folds, and fails on what a page broken by a XAML change shows:
#   crash     an error on the UI thread, a failed start or the app closing by itself (crash.txt in SRT_Dados)
#   name      a button, switch, choice, drop-down or menu item with no accessible name (what a screen reader reads)
#   oldname   the old name of the app on screen (CS2 IP Changer, CS2IPChanger, ServerRouteTool)
#   cut       a text that doesn't fit its room, with no tip showing the rest (seen inside the app, SRT_UI_SMOKE)
#   binding   a data binding that failed (seen inside the app)
#   skip      a page, group, drop-down or fold the walk couldn't look at (never on the known list, like a crash)
# Problems already there are listed in tools/ui-smoke-known.txt: only new ones fail. docs/SMOKE.md says how to read and update it.
#
#   powershell -ExecutionPolicy Bypass -File tools\ui-smoke.ps1            build (Debug, without src/Privado), run, compare
#   powershell -ExecutionPolicy Bypass -File tools\ui-smoke.ps1 -Proof     the same with a page broken on purpose: passes only when
#                                                                           the smoke test catches every planted problem
#   ... -NoBuild                use the last build in the output folder
#   ... -Update                 write what this run saw as the known list (after fixing, or to accept a change on purpose); refused
#                               (exit 1) after a crash, a skip or a walk that stopped before the end
#   ... -Lang ru                another language (SRT_LANG); the known list is for English
#
# Nothing leaves the PC on purpose: the update check, the stats and the ideas go to 127.0.0.1:9 (SRT_UPDATE_URL, SRT_TELEMETRY_URL,
# SRT_IDEAS_URL), the stats notice is answered Don't send, and only buttons that close a first-run notice ("Later") are pressed.
# The app and everything it starts run in a Windows job that is closed at the end: no process is left running.
# Output: the run's folder under %TEMP%\pickroute-ui-smoke (the build, SRT_Dados, probe.tsv, result.txt). Exit code 0 passed,
# 1 failed, 2 couldn't run.
param([switch]$Proof, [switch]$NoBuild, [switch]$Update, [string]$Lang = 'en', [string]$Out)
$ErrorActionPreference = 'Stop'
$t0 = Get-Date
$Repo = Split-Path -Parent $PSScriptRoot
$Known = Join-Path $PSScriptRoot 'ui-smoke-known.txt'
$Root = Join-Path $env:TEMP 'pickroute-ui-smoke'
if (-not $Out) { $Out = Join-Path $Root (Get-Date -Format 'yyyyMMdd-HHmmss') }
$App = Join-Path $Out 'app'
$Probe = Join-Path $Out 'probe.tsv'
New-Item -ItemType Directory -Force -Path $Out | Out-Null

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SmokeJob {
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
  [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, ref EXT i, int l);
  [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
  [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr j, uint code);
  [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr j, int c, out ACCT i, int l, IntPtr r);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] struct BASIC { public long a, b; public uint Flags; public UIntPtr c, d; public uint e; public UIntPtr f; public uint g, h; }
  [StructLayout(LayoutKind.Sequential)] struct IO { public ulong a, b, c, d, e, f; }
  [StructLayout(LayoutKind.Sequential)] struct EXT { public BASIC Basic; public IO Io; public UIntPtr a, b, c, d; }
  [StructLayout(LayoutKind.Sequential)] public struct ACCT { public long a, b, c, d; public uint e, Total, Active, f; }
  // Every process in the job ends when the job's last handle closes (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE)
  public static IntPtr Make() {
    var j = CreateJobObject(IntPtr.Zero, null);
    var i = new EXT(); i.Basic.Flags = 0x2000;
    if (!SetInformationJobObject(j, 9, ref i, Marshal.SizeOf(typeof(EXT)))) throw new Exception("SetInformationJobObject " + Marshal.GetLastWin32Error());
    return j;
  }
  public static bool Add(IntPtr j, IntPtr p) { return AssignProcessToJobObject(j, p); }
  public static uint Active(IntPtr j) { ACCT a; return QueryInformationJobObject(j, 1, out a, Marshal.SizeOf(typeof(ACCT)), IntPtr.Zero) ? a.Active : 0; }
  public static void End(IntPtr j) { TerminateJobObject(j, 1); CloseHandle(j); }
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  // Under every other window, without taking the focus (HWND_BOTTOM; SWP_NOSIZE, NOMOVE, NOACTIVATE): UI Automation reads it there
  public static void Back(IntPtr h) { SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }
}
'@
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$Inv = [System.Windows.Automation.InvokePattern]::Pattern
$Sel = [System.Windows.Automation.SelectionItemPattern]::Pattern
$Exp = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
$Val = [System.Windows.Automation.ValuePattern]::Pattern
$Win = [System.Windows.Automation.WindowPattern]::Pattern

function Say([string]$s) { Write-Host $s; Add-Content -Path (Join-Path $Out 'result.txt') -Value $s -Encoding UTF8 }
function Quit([int]$code, [string]$why) { Say $why; exit $code }

# ------------------------------------------------------------------ build and start
# The app runs one copy at a time, for every folder it runs from (a named lock, AppIds.InstanceLock): with another copy open, a
# test of another checkout too, this one would only bring that window up. A copy with --demo doesn't take the lock and doesn't count.
# Up to a minute for the lock to go, never closing anything
$Lock = 'Global\CS2IPChanger.Instance'
function Lock-Held {
  $m = $null
  try { if ([System.Threading.Mutex]::TryOpenExisting($Lock, [ref]$m)) { $m.Dispose(); return $true } } catch [System.UnauthorizedAccessException] { return $true }
  $false
}
for ($i = 0; $i -lt 60 -and (Lock-Held); $i++) {
  if ($i -eq 0) { Write-Host "waiting up to a minute for the open copy of Pickroute to close (the app runs one copy at a time)..." }
  Start-Sleep -Seconds 1
}
if (Lock-Held) {
  $open = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -match '^(Pickroute|Pickroute-Recording|CS2IPChanger)\.exe$' -and $_.CommandLine -notmatch '--demo' } | ForEach-Object { $_.ProcessId })
  Quit 2 "COULDN'T RUN: another copy of Pickroute is open$(if ($open) { " (process $($open -join ', '))" }) and holds the app's one-copy lock, which is the same for every folder, also for a test build of another checkout. Close it (also from the notification area) and run again; this test closes nothing it didn't open."
}
if (-not $NoBuild -or -not (Test-Path (Join-Path $App 'Pickroute.exe'))) {
  $bargs = @('build', (Join-Path $Repo 'src\ServerRouteTool.csproj'), '-c', 'Debug', '-o', $App, '-p:NoPrivado=true', '-nologo', '-v:q')
  $blog = & dotnet @bargs 2>&1
  $blog | Out-File -FilePath (Join-Path $Out 'build.log') -Encoding UTF8
  if ($LASTEXITCODE -ne 0) { Quit 2 "COULDN'T RUN: the Debug build failed (build.log in $Out)" }
}
if (Test-Path (Join-Path $App 'SRT_Dados')) { Quit 2 "COULDN'T RUN: $App already has a data folder; run without -Out or with a new one" }
# The new data folder starts with two settings: Hide usernames on (no login, no home IP on screen, real ones from this PC's Steam
# and network included) and the sidebar as a list (every group open, so every page is in reach at any window size)
New-Item -ItemType Directory -Force -Path (Join-Path $App 'SRT_Dados') | Out-Null
[System.IO.File]::WriteAllText((Join-Path $App 'SRT_Dados\settings.json'), '{ "StreamerMode": true, "SideMode": 1 }', (New-Object System.Text.UTF8Encoding $false))
Say "ui-smoke $(Get-Date -Format 'yyyy-MM-dd HH:mm') in $Out$(if ($Proof) { ' (proof: a page broken on purpose)' })"

$env:SRT_UPDATE_URL = 'http://127.0.0.1:9/'
$env:SRT_TELEMETRY_URL = 'http://127.0.0.1:9/'
$env:SRT_IDEAS_URL = 'http://127.0.0.1:9/'
$env:SRT_LANG = $Lang
$env:SRT_UI_SMOKE = $Probe
$env:SRT_UI_SMOKE_BREAK = $(if ($Proof) { '1' } else { '' })
$tRun = Get-Date
$job = [SmokeJob]::Make()
# Never through the shell (Start-Process): an exe that asks for admin would ask for UAC; this way it fails with 740 instead
$psi = New-Object System.Diagnostics.ProcessStartInfo((Join-Path $App 'Pickroute.exe'))
$psi.UseShellExecute = $false
$psi.WorkingDirectory = $App
$proc = [System.Diagnostics.Process]::Start($psi)
if (-not [SmokeJob]::Add($job, $proc.Handle)) { $proc.Kill(); Quit 2 "COULDN'T RUN: the app couldn't be put in a job" }

# ------------------------------------------------------------------ what one look at the screen finds
$Found = @{}        # key -> @{ Count; Detail }
$ProbeRead = 0
$Pressable = @('Button', 'CheckBox', 'RadioButton', 'ComboBox', 'MenuItem', 'Hyperlink', 'SplitButton', 'TabItem', 'ListItem')
# Parts of a scroll bar or slider: named by their control, not by themselves
$TemplateParts = @('DecreaseLarge', 'IncreaseLarge', 'LineUp', 'LineDown', 'LineLeft', 'LineRight', 'PageUp', 'PageDown', 'PageLeft', 'PageRight')
$OldName = '(?i)CS2 ?IP ?Changer|ServerRouteTool'
# A public IPv4: not private, loopback, link-local, carrier NAT, documentation (RFC 5737) or an example
function Public-Ip([string]$t) {
  foreach ($m in [regex]::Matches($t, '(?<![\w.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?![\w.])')) {
    $a = [int]$m.Groups[1].Value; $b = [int]$m.Groups[2].Value; $c3 = [int]$m.Groups[3].Value
    if ($a -gt 255 -or $b -gt 255 -or $c3 -gt 255 -or [int]$m.Groups[4].Value -gt 255) { continue }
    if ($m.Value -eq '1.2.3.4') { continue }   # the made-up address of an example (Servers: how to write an IP)
    if ($a -in 0, 10, 127 -or $a -ge 224 -or ($a -eq 172 -and $b -ge 16 -and $b -le 31) -or ($a -eq 192 -and $b -eq 168) -or ($a -eq 169 -and $b -eq 254) -or
      ($a -eq 100 -and $b -ge 64 -and $b -le 127) -or ($a -eq 192 -and $b -eq 0 -and $c3 -eq 2) -or ($a -eq 198 -and $b -eq 51 -and $c3 -eq 100) -or
      ($a -eq 203 -and $b -eq 0 -and $c3 -eq 113)) { continue }
    return $true
  }
  $false
}

$cache = New-Object System.Windows.Automation.CacheRequest
foreach ($p in $AE::NameProperty, $AE::AutomationIdProperty, $AE::ControlTypeProperty, $AE::IsOffscreenProperty, $AE::HelpTextProperty,
  [System.Windows.Automation.ValuePattern]::ValueProperty) { $cache.Add($p) }

function Add-Finding([string]$key, [string]$detail, [int]$count = 1) {
  # The same thing seen again on a later step counts once: the most seen at one time
  if (-not $Found.ContainsKey($key)) { $Found[$key] = @{ Count = $count; Detail = $detail } }
  elseif ($count -gt $Found[$key].Count) { $Found[$key].Count = $count }
}
function Short([string]$s, [int]$n = 60) { $s = ($s -replace '\s+', ' ').Trim(); if ($s.Length -gt $n) { $s.Substring(0, $n) } else { $s } }

# The app's windows, each sent under the others the first time it is seen: the test doesn't cover what the PC's user is doing
$SentBack = @{}
function Windows-Of-App {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
  $ws = @($AE::RootElement.FindAll($TS::Children, $c))
  foreach ($w in $ws) {
    $h = $w.Current.NativeWindowHandle
    if ($h -and -not $SentBack.ContainsKey($h)) { $SentBack[$h] = 1; [SmokeJob]::Back([IntPtr]$h) }
  }
  $ws
}
function Main-Window {
  foreach ($w in Windows-Of-App) {
    $n = $w.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'NavSettings')))
    if ($n) { return $w }
  }
  $null
}
function In-List($e) {
  $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
  $p = $walker.GetParent($e)
  for ($i = 0; $p -and $i -lt 8; $i++) {
    $t = $p.Current.ControlType
    if ($t -eq $CT::ListItem -or $t -eq $CT::DataItem -or $t -eq $CT::TreeItem) { return $true }
    if ($t -eq $CT::Window) { return $false }
    $p = $walker.GetParent($p)
  }
  $false
}

# Looks at one element tree: the old name anywhere, and pressable things with no name
# With -Counts it gives back the nameless ones instead of noting them (a question inside the main window, below)
function Check-Tree($root, [string]$where, [string]$window = 'main', [switch]$Counts) {
  $all = $null
  $scope = $cache.Activate()
  try { $all = $root.FindAll($TS::Subtree, [System.Windows.Automation.Condition]::TrueCondition) } finally { $scope.Dispose() }
  $nameless = @{}
  foreach ($e in $all) {
    $c = $e.Cached
    if ($c.IsOffscreen) { continue }
    $type = $c.ControlType.ProgrammaticName -replace '^ControlType\.', ''
    $value = $e.GetCachedPropertyValue([System.Windows.Automation.ValuePattern]::ValueProperty)
    if ($value -isnot [string]) { $value = '' }
    foreach ($text in $c.Name, $c.HelpText, $value) {
      if ($text -and $text -match $OldName) { Add-Finding "oldname|$where|$(Short $text)" "$type '$(Short $text 100)'" }
      # With Hide usernames on, no public IPv4 shows (this PC's home IP above all). Never written to the output: only where it was
      if ($text -and (Public-Ip $text)) { Add-Finding "ip|$where|$type|$($c.AutomationId)" "a public IP on screen with Hide usernames on" }
    }
    if ($Pressable -notcontains $type) { continue }
    if ($TemplateParts -contains $c.AutomationId -or $c.AutomationId -like 'PART_*') { continue }
    $name = "$($c.Name)".Trim()
    # A list item named after its class ("SRT.RegionItem"): the screen reader reads the class
    $typeName = $name -match '^(SRT|System)\.[\w.]+$'
    if ($name -and -not $typeName) { continue }
    # With an ID the element is the same one on every page (the sidebar, the top bar); without, it counts on its page.
    # One template drawn for every item of a list counts once, so the count doesn't depend on the accounts on this PC
    $key = if ($c.AutomationId) { "name|$window|$type|$($c.AutomationId)" } elseif ($type -eq 'ListItem' -or (In-List $e)) { "name|$where|$type|in a list" } else { "name|$where|$type|-" }
    if ($key -like '*|in a list') { $nameless[$key] = 1 } else { $nameless[$key] = 1 + [int]$nameless[$key] }
  }
  if ($Counts) { return $nameless }
  foreach ($k in $nameless.Keys) { Add-Finding $k "no accessible name" $nameless[$k] }
}

# What the app saw inside since the last look (cut text, failed bindings), and whether it is still alive
function Check-Inside([string]$where, [switch]$Ended) {
  if (Test-Path $Probe) {
    $lines = @(Get-Content -Path $Probe -Encoding UTF8)
    for ($i = $ProbeRead; $i -lt $lines.Count; $i++) {
      $f = $lines[$i] -split "`t"
      if ($f.Count -lt 3) { continue }
      switch ($f[0]) {
        'cut' { Add-Finding "cut|$($f[1])|$(Short $f[2])" "seen on $where`: '$(Short $f[2] 100)' in $($f[3])" }
        'binding' { Add-Finding "binding|$(Short ($f[2] -replace '^System\.Windows\.Data Error: \d+ : ', '') 90)" "seen on $where`: $(Short $f[2] 300)" }
        'probe' { Add-Finding "crash|probe|$(Short $f[2])" $f[2] }
      }
    }
    $script:ProbeRead = $lines.Count
  }
  $crash = Join-Path $App 'SRT_Dados\crash.txt'
  if (Test-Path $crash) {
    $text = Get-Content -Path $crash -Raw -Encoding UTF8
    foreach ($m in [regex]::Matches($text, '(?m)^\d{4}-\d\d-\d\d [\d:]+ \[(\w+)\][^\r\n]*\r?\n([^\r\n]+)')) {
      Add-Finding "crash|$($m.Groups[1].Value)|$(Short $m.Groups[2].Value 120)" "seen on $where (crash.txt)"
    }
  }
  if (-not $Ended -and $proc.HasExited) { Add-Finding "crash|exited" "the app closed by itself on $where, code $($proc.ExitCode)"; return $false }
  $true
}

$NoticeButtons = New-Object System.Windows.Automation.OrCondition(
  @('OtherBtn', 'DialogCancel', 'DoorLaterBtn' | ForEach-Object { New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $_) }))
# Notices of the first start and the app's own question boxes: looked at, then closed with their second button (Don't send, Later)
# Gives back whether it closed any
function Close-Notices([string]$where) {
  $any = $false
  for ($round = 0; $round -lt 5; $round++) {
    $pressed = $false
    foreach ($w in Windows-Of-App) {
      foreach ($b in @($w.FindAll($TS::Descendants, $NoticeButtons))) {
        if ($b.Current.IsOffscreen -or -not $b.Current.IsEnabled) { continue }
        # A notice window is looked at as itself; a question inside the main window (and the first-run panel) as the main window
        $inside = $b.Current.AutomationId -ne 'OtherBtn'
        if (-not $inside) { $title = "notice '$(Short $w.Current.Name 40)'"; Check-Tree $w $title $title }
        else { $title = "$where, in the window"; $before = Check-Tree $w 'first-run question' -Counts }
        $null = Check-Inside $title
        Say "  $title`: $($b.Current.Name)"
        $b.GetCurrentPattern($Inv).Invoke()
        Start-Sleep -Milliseconds 600
        if ($inside) {
          # What went away with the question is the question's: noted the same whichever page it came over
          $after = Check-Tree $w 'first-run question' -Counts
          foreach ($k in $before.Keys) {
            $n = $before[$k] - [int]$after[$k]
            if ($n -gt 0) { Add-Finding $k "no accessible name" $n }
          }
        }
        $pressed = $true
        break
      }
    }
    if (-not $pressed) { return $any }
    $any = $true
  }
  $any
}

# One look at the page on screen. $page keys what it finds (a group of Settings shows the same page); $label says where it was seen
function Visit-Step([string]$page, [string]$label, $main, [switch]$Group) {
  Start-Sleep -Milliseconds 450
  if (-not $Group) { $null = Close-Notices $label }   # a group inside a page opens no notice: one look less per group
  Check-Tree $main $page
  foreach ($w in Windows-Of-App) {
    if ($w.Current.NativeWindowHandle -ne $main.Current.NativeWindowHandle) { $t = "window '$(Short $w.Current.Name 40)'"; Check-Tree $w $t $t }
  }
  Check-Inside $label
}

# The texts on screen in the main window, in order: what a person reads on the page now
function Page-Texts($main) {
  (@($main.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Text))) |
      Where-Object { -not $_.Current.IsOffscreen } | ForEach-Object { $_.Current.Name })) -join "`n"
}

function Visible-Of($main, $type) {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)
  @($main.FindAll($TS::Descendants, $c) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.IsEnabled })
}

# The drop-downs and folds of the page on screen: opened, looked at, put back as they were
function Visit-Menus($main, [string]$page) {
  foreach ($cb in Visible-Of $main $CT::ComboBox) {
    $p = $null
    if (-not $cb.TryGetCurrentPattern($Exp, [ref]$p)) { continue }
    $label = if ($cb.Current.AutomationId) { $cb.Current.AutomationId } else { Short $cb.Current.Name 30 }
    try {
      $p.Expand(); Start-Sleep -Milliseconds 300
      foreach ($w in Windows-Of-App) { if ($w.Current.NativeWindowHandle -ne $main.Current.NativeWindowHandle) { Check-Tree $w "$page > list $label" "$page > list $label" } }
      Check-Tree $cb "$page > list $label"
      $p.Collapse()
    } catch { Add-Finding "skip|$page > list $label|couldn't be opened" (Short $_.Exception.Message 120) }
  }
  foreach ($g in Visible-Of $main $CT::Group) {
    $p = $null
    if (-not $g.TryGetCurrentPattern($Exp, [ref]$p)) { continue }
    if ($p.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) { continue }
    $label = if ($g.Current.AutomationId) { $g.Current.AutomationId } elseif ($g.Current.Name) { Short $g.Current.Name 30 } else { 'fold' }
    try { $p.Expand(); Start-Sleep -Milliseconds 300; Check-Tree $g "$page > $label"; $p.Collapse() } catch { Add-Finding "skip|$page > $label|couldn't be opened" (Short $_.Exception.Message 120) }
  }
  $null = Check-Inside $page
}

# The sidebar's pages and folded groups on screen now (the sidebar is drawn again when a group opens: IDs, not elements)
function Side-Pages($main, [switch]$All) {
  $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::RadioButton)
  @($main.FindAll($TS::Descendants, $c) | Where-Object { ($_.Current.AutomationId -like 'Nav*' -or ($All -and $_.Current.AutomationId -like 'Grp_*')) -and -not $_.Current.IsOffscreen } |
    ForEach-Object { $_.Current.AutomationId })
}
function Side-Groups($main) {
  @($main.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
    Where-Object { $_.Current.AutomationId -like 'NavGroup_*' -and -not $_.Current.IsOffscreen } | ForEach-Object { $_.Current.AutomationId })
}
function Toggle-Id($main, [string]$id) {
  $e = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)))
  $p = $null
  if (-not $e -or -not $e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { return $false }
  $p.Toggle(); Start-Sleep -Milliseconds 350
  $true
}

# ------------------------------------------------------------------ the walk
$ok = $true
try {
  $main = $null
  while (-not $main -and ((Get-Date) - $tRun).TotalSeconds -lt 60) {
    if ($proc.HasExited) { break }
    $null = Close-Notices 'first start'
    $main = Main-Window
    if (-not $main) { Start-Sleep -Milliseconds 300 }
  }
  if (-not $main) { $null = Check-Inside 'first start'; Add-Finding 'crash|no window' 'the main window didn''t open' ; throw 'no main window' }
  # The first start's questions come one after another (CS2 not found, then what to do first): 4 s with none new before the walk
  $quiet = Get-Date
  while (((Get-Date) - $quiet).TotalSeconds -lt 4 -and ((Get-Date) - $tRun).TotalSeconds -lt 60) {
    if (Close-Notices 'first start') { $quiet = Get-Date } else { Start-Sleep -Milliseconds 400 }
  }
  Say "  main window after $([int]((Get-Date) - $tRun).TotalSeconds) s"

  # The sidebar: every RadioButton named Nav<Page> (Nav_<id> for a newer page) in the main window, as the app shows it now, with
  # the ones inside its folded groups (ToggleButtons named NavGroup_<group>): each group is toggled, read and put back. A group
  # whose pages don't change when it is toggled can't be opened by a screen reader either
  $navs = New-Object System.Collections.Generic.List[string]
  $inGroup = @{}
  foreach ($id in Side-Pages $main) { if (-not $navs.Contains($id)) { $navs.Add($id) } }
  foreach ($gid in Side-Groups $main) {
    $before = (Side-Pages $main -All) -join ','
    if (-not (Toggle-Id $main $gid)) { continue }
    if ((Side-Pages $main -All) -join ',' -eq $before) { Add-Finding "a11y|$gid|toggled from UI Automation, its pages don't change" "a group of the sidebar" }
    foreach ($id in Side-Pages $main) { if (-not $navs.Contains($id)) { $navs.Add($id); $inGroup[$id] = $gid } }
    $null = Toggle-Id $main $gid
  }
  Say "  pages in the sidebar: $($navs -join ', ')"
  if ($navs.Count -lt 3) { Add-Finding 'crash|sidebar' "only $($navs.Count) pages found in the sidebar (RadioButtons named Nav...)"; throw 'no sidebar' }

  foreach ($id in $navs) {
    $opened = if ($inGroup.ContainsKey($id) -and (Toggle-Id $main $inGroup[$id])) { $inGroup[$id] } else { $null }
    $nav = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)))
    if (-not $nav -or $nav.Current.IsOffscreen) { Say "  $id went away before its turn"; Add-Finding "skip|$id|went away before its turn" 'a page of the sidebar not looked at'; if ($opened) { $null = Toggle-Id $main $opened }; continue }
    $page = if ($nav.Current.Name) { Short $nav.Current.Name 30 } else { $id }
    $nav.GetCurrentPattern($Sel).Select()
    if (-not (Visit-Step $page $page $main)) { throw 'the app closed' }
    # The groups inside the page: RadioButtons without an ID of their own (Settings' list of groups)
    $subs = @(Visible-Of $main $CT::RadioButton | Where-Object { -not $_.Current.AutomationId -and $_.Current.Name })
    foreach ($s in $subs) {
      $sub = "$page > $(Short $s.Current.Name 30)"
      # A group picked from UI Automation (Select, as Voice Access and screen readers do) shows its own settings: the page's texts
      # change, unless it was the one open already. Settings' sections once only changed on a mouse click, and this test saw General
      # eight times
      $was = try { $s.GetCurrentPattern($Sel).Current.IsSelected } catch { $true }
      $before = Page-Texts $main
      try { $s.GetCurrentPattern($Sel).Select() } catch { Add-Finding "skip|$sub|couldn't be picked" (Short $_.Exception.Message 120); continue }
      if (-not (Visit-Step $page $sub $main -Group)) { throw 'the app closed' }
      if (-not $was -and (Page-Texts $main) -eq $before) { Add-Finding "a11y|$sub|picked from UI Automation, the page doesn't change" "a group inside a page" }
    }
    Visit-Menus $main $page
    if ($opened) { $null = Toggle-Id $main $opened }
    Say "  $page`: looked at $([int]((Get-Date) - $tRun).TotalSeconds) s"
  }
} catch {
  Say "  stopped: $($_.Exception.Message)"
  $ok = $false
} finally {
  # Close as a user does (the app takes its own adb server down), then end the job: nothing it started keeps running
  try {
    $m = Main-Window
    if ($m -and -not $proc.HasExited) { $m.GetCurrentPattern($Win).Close() }
    for ($i = 0; $i -lt 20 -and -not $proc.HasExited; $i++) { Start-Sleep -Milliseconds 250 }
  } catch { }
  $closed = $proc.HasExited
  [SmokeJob]::End($job)
  Start-Sleep -Milliseconds 500
  $left = @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($Out, [StringComparison]::OrdinalIgnoreCase) })
  foreach ($l in $left) { Stop-Process -Id $l.ProcessId -Force -ErrorAction SilentlyContinue }
  if ($left) { Add-Finding 'crash|left running' "$($left.Count) process(es) from the test folder still ran after the end" }
  Say "  closed $(if ($closed) { 'by itself' } else { 'by the test (it didn''t close in 5 s)' }); nothing left running: $(if ($left) { 'no' } else { 'yes' })"
}
$null = Check-Inside 'the end' -Ended   # closing at the end is the test's own doing
if (-not $ok -and -not ($Found.Keys | Where-Object { $_ -like 'crash|*' })) { Add-Finding 'crash|walk' 'the walk stopped before the end' }

# ------------------------------------------------------------------ compare with the known list
$knownMap = @{}
if (Test-Path $Known) {
  foreach ($line in Get-Content -Path $Known -Encoding UTF8) {
    if (-not $line.Trim() -or $line.StartsWith('#')) { continue }
    $f = $line -split "`t"
    $knownMap[$f[0]] = if ($f.Count -gt 1) { [int]$f[1] } else { 1 }
  }
}
# A crash, the old name, a public IP or a part of the app the walk couldn't look at never goes on the known list
function Listable([string]$k) { $k -notlike 'crash|*' -and $k -notlike 'oldname|*' -and $k -notlike 'ip|*' -and $k -notlike 'skip|*' }
# -Update: what this run saw becomes the known list, only after a walk that went to the end, with no crash and nothing skipped
function Write-Known {
  $broke = @($Found.Keys | Where-Object { $_ -like 'crash|*' -or $_ -like 'skip|*' } | Sort-Object)
  if (-not $ok -or $broke) { Quit 1 "Known list NOT written: this run $(if ($broke) { 'crashed or skipped part of the app' } else { 'stopped before the end' }) ($($broke -join ', ')). Fix that and run -Update again." }
  $head = @(Get-Content -Path $Known -Encoding UTF8 -ErrorAction SilentlyContinue | Where-Object { $_.StartsWith('#') })
  $body = @($Found.Keys | Where-Object { Listable $_ } | Sort-Object | ForEach-Object { "$_`t$($Found[$_].Count)" })
  [System.IO.File]::WriteAllLines($Known, [string[]]($head + $body), (New-Object System.Text.UTF8Encoding $false))
  Quit 0 "Known list written in $([int]((Get-Date) - $t0).TotalSeconds) s: $($body.Count) lines ($Known). Read its diff before the commit."
}
$new = @(); $seenKnown = 0
foreach ($k in ($Found.Keys | Sort-Object)) {
  $n = $Found[$k].Count
  if ((Listable $k) -and $knownMap.ContainsKey($k) -and $n -le $knownMap[$k]) { $seenKnown++; continue }
  $was = if ($knownMap.ContainsKey($k)) { " (known: $($knownMap[$k]))" } else { '' }
  $new += "  NEW  $k  x$n$was  $($Found[$k].Detail)"
}
$gone = @($knownMap.Keys | Where-Object { -not $Found.ContainsKey($_) } | Sort-Object)

if ($Update) { Write-Known }

$secs = "$([int]((Get-Date) - $t0).TotalSeconds) s ($([int]((Get-Date) - $tRun).TotalSeconds) s with the app open)"
if ($Proof) {
  # The proof passes when each planted problem was caught as new
  $want = @{ 'a button with no name' = 'NEW  name|*|Button|SmokeBrokenButton *'; 'the cut text' = 'NEW  cut|*SmokeCutText*'; 'the old name' = 'NEW  oldname|*CS2 IP Changer*'; 'the error' = 'NEW  crash|*planted by -Proof*'; 'the public IP' = 'NEW  ip|*' }
  $missed = @($want.Keys | Where-Object { $p = $want[$_]; -not ($new | Where-Object { $_.Trim() -like $p }) })
  $new | ForEach-Object { Say $_ }
  if ($missed) { Quit 1 "PROOF FAILED in ${secs}: the smoke test didn't catch $($missed -join ', ')" }
  Quit 0 "PROOF OK in ${secs}: the broken page failed the smoke test ($($new.Count) new problems, the 5 planted ones among them)"
}
foreach ($g in $gone) { Say "  gone from the screen (take it off tools/ui-smoke-known.txt): $g" }
if ($new) {
  $new | ForEach-Object { Say $_ }
  Quit 1 "FAILED in ${secs}: $($new.Count) new problem(s); $seenKnown known. See docs/SMOKE.md."
}
Quit 0 "OK in ${secs}: no new problem ($seenKnown known, $($gone.Count) gone)"
