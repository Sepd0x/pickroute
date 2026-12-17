# The automatic test run on a real PC: the code,
# the exe, the admin tests and the real app driven by UI Automation. One UAC prompt. Everything goes to the output folder
# (relatorio.md, relatorio.html, capturas/, logs/, the exe).
#   powershell -ExecutionPolicy Bypass -File tools\teste-real.ps1             phases 0 to 3 and what is new in 1.1.0
#   powershell -ExecutionPolicy Bypass -File tools\teste-real.ps1 -SoCodigo   phases 0 and 1 only, no UAC
#   powershell -ExecutionPolicy Bypass -File teste-real.ps1 -Jogo             on the PC that plays CS2: run from a folder with the
#                                          final Pickroute.exe next to this file (no repo there); asks before each step done by hand and
#                                          ends with a zip of the results next to this file
# Output: publish/testes-auto/<date>/ in the repo, or resultados-<date>/ next to this file without the repo. Exit 0 when every step
# is OK (or VER, to look at), 1 when one failed or was skipped: a refused UAC, or an elevated part that ends without its last line,
# is a FALHA.
# It never types or reads sign-in secrets, changes no Steam profiles or CS2 configs (Configs is off in the copy with -Jogo), sends no
# stats (Don't send at the first start), uses its own data folder in C:\Program Files\Pickroute teste (an old one is renamed, never
# deleted), and ends with --restore and a check that no Firewall rule of the app is left.
param([switch]$Jogo, [switch]$SoCodigo, [switch]$Site, [string]$Out, [string]$Exe, [switch]$Elevado)
$ErrorActionPreference = 'Stop'
$Repo = Split-Path -Parent $PSScriptRoot
$HasRepo = Test-Path (Join-Path $Repo 'src\ServerRouteTool.csproj')
if (-not $Out) {
  $stamp = Get-Date -Format 'yyyy-MM-dd_HHmm'
  $Out = if ($HasRepo) { Join-Path $Repo ('publish\testes-auto\' + $stamp) } else { Join-Path $PSScriptRoot ('resultados-' + $stamp) }
}
New-Item -ItemType Directory -Force -Path $Out, (Join-Path $Out 'capturas'), (Join-Path $Out 'logs') | Out-Null
$Res = Join-Path $Out 'resultados.jsonl'
$Prefixes = 'Pickroute - *', 'CS2 IP Changer - *', 'ServerRouteTool v9*'
$RegionsRule = 'Pickroute - CS2 regions turned off'
# The sites the app asks for the public IP and its place (src/Core/Network/PublicIp.cs, Net.Lookup): none with the phone part off
$IpSites = 'api.ipify.org', 'ipv4.icanhazip.com', 'checkip.amazonaws.com', 'ipwho.is'

function Note([string]$fase, [string]$passo, [string]$estado, [string]$detalhe = '', [string]$captura = '') {
  $o = [ordered]@{ fase = $fase; passo = $passo; estado = $estado; detalhe = $detalhe; captura = $captura; hora = (Get-Date -Format 'HH:mm:ss') }
  Add-Content -Path $Res -Value (ConvertTo-Json $o -Compress) -Encoding UTF8
  Write-Host ('{0,-8} {1}  {2}' -f $estado, $passo, $detalhe)
}
function Ok([bool]$b) { if ($b) { 'OK' } else { 'FALHA' } }
# The results noted so far, after the first $skip lines of resultados.jsonl
function Rows([int]$skip = 0) {
  if (-not (Test-Path $Res)) { return @() }
  @(Get-Content $Res -Encoding UTF8 | Select-Object -Skip $skip | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}
function Lines { if (Test-Path $Res) { @(Get-Content $Res -Encoding UTF8).Count } else { 0 } }
# Exit 1 when a step failed or was skipped: a run with a step that never ran isn't a pass
function Exit-Code($rows) { if (@($rows | Where-Object { $_.estado -in 'FALHA', 'SALTADO' }).Count -gt 0) { 1 } else { 0 } }

# A process with its output in files and no wait on its children (the test suite leaves adb running, and adb holds a pipe)
function Run-Logged([string]$name, [string]$file, [string]$argline, [hashtable]$envs = @{}) {
  $psi = New-Object System.Diagnostics.ProcessStartInfo $file, $argline
  $psi.WorkingDirectory = $Repo; $psi.UseShellExecute = $false
  foreach ($k in $envs.Keys) { $psi.EnvironmentVariables[$k] = $envs[$k] }
  $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
  $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi
  $log = Join-Path $Out "$name.log"
  $sb = New-Object System.Text.StringBuilder
  $handler = { if ($EventArgs.Data -ne $null) { [void]$Event.MessageData.AppendLine($EventArgs.Data) } }
  $e1 = Register-ObjectEvent $p OutputDataReceived -Action $handler -MessageData $sb
  $e2 = Register-ObjectEvent $p ErrorDataReceived -Action $handler -MessageData $sb
  [void]$p.Start(); $p.BeginOutputReadLine(); $p.BeginErrorReadLine(); $p.WaitForExit()
  Start-Sleep -Milliseconds 300
  Unregister-Event -SourceIdentifier $e1.Name; Unregister-Event -SourceIdentifier $e2.Name
  [System.IO.File]::WriteAllText($log, $sb.ToString(), (New-Object System.Text.UTF8Encoding $false))
  return @{ Code = $p.ExitCode; Text = $sb.ToString(); Log = $log }
}

function Phase-Code {
  $b = Run-Logged 'build' 'dotnet' 'build src/ServerRouteTool.csproj -c Release'
  Note '0 Codigo' 'Build Release com 0 avisos' (Ok ($b.Code -eq 0 -and $b.Text -match '\b0 Warning\(s\)')) (Split-Path -Leaf $b.Log)
  $t = Run-Logged 'testes' 'dotnet' 'run --project tests' @{ CI = 'true' }
  $last = ($t.Text.Trim() -split "`n")[-1].Trim()
  Note '0 Codigo' 'Testes da app (dotnet run --project tests)' (Ok ($last -eq 'TUDO OK')) $last
  $w = Run-Logged 'worker' 'node' '--test "worker/stats/test/*.test.mjs"'
  $wf = [regex]::Match($w.Text, 'fail (\d+)').Groups[1].Value; $wp = [regex]::Match($w.Text, 'pass (\d+)').Groups[1].Value
  Note '0 Codigo' 'Testes do Worker' (Ok ($w.Code -eq 0 -and $wf -eq '0')) "$wp passam, $wf falham"
  if ($Site) {
    $s = Run-Logged 'site' 'node' '--test "tools/*.test.mjs"'
    $sf = [regex]::Match($s.Text, 'fail (\d+)').Groups[1].Value; $sp = [regex]::Match($s.Text, 'pass (\d+)').Groups[1].Value
    Note '0 Codigo' 'Testes do site' (Ok ($s.Code -eq 0 -and $sf -eq '0')) "$sp passam, $sf falham"
  }
  $p = Run-Logged 'publish' 'dotnet' "publish src/ServerRouteTool.csproj -c Release -o `"$Out\exe`""
  $exe = Join-Path $Out 'exe\Pickroute.exe'
  if ($p.Code -eq 0 -and (Test-Path $exe)) { Note-Exe $exe } else { Note '1 Exe' 'Exe para testar' 'FALHA' (Split-Path -Leaf $p.Log) }
  return $exe
}

function Note-Exe([string]$exe) {
  $sha = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
  $ver = (Get-Item $exe).VersionInfo.ProductVersion
  New-Item -ItemType Directory -Force -Path (Join-Path $Out 'exe') | Out-Null
  Set-Content -Path (Join-Path $Out 'exe\SHA256.txt') -Value "$sha  $(Split-Path -Leaf $exe)" -Encoding ASCII
  Note '1 Exe' 'Exe para testar' 'OK' ("{0}, versao {1}, {2:N1} MB, SHA-256 {3}" -f (Split-Path -Leaf $exe), $ver, ((Get-Item $exe).Length / 1MB), $sha)
}

# Without the repo (the PC that plays CS2): the exe next to this file, the final Pickroute.exe
function Find-Exe {
  if ($Exe) { return $Exe }
  foreach ($n in 'Pickroute.exe', 'CS2IPChanger.exe') { $f = Join-Path $PSScriptRoot $n; if (Test-Path $f) { return $f } }
  return $null
}

# ---------- UI Automation ----------
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W32 {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  // The hidden WPF windows (HwndWrapper[...]) of these processes: the icon's window is one of them (its title reads empty from
  // outside), and another copy of the app may run next to the test one
  public static IntPtr[] HiddenOf(int[] pids) {
    var r = new System.Collections.Generic.List<IntPtr>(); IntPtr h = IntPtr.Zero;
    while ((h = FindWindowEx(IntPtr.Zero, h, null, null)) != IntPtr.Zero) {
      int pid; GetWindowThreadProcessId(h, out pid); if (Array.IndexOf(pids, pid) < 0 || IsWindowVisible(h)) continue;
      var c = new System.Text.StringBuilder(256); GetClassName(h, c, 256); if (c.ToString().StartsWith("HwndWrapper[")) r.Add(h);
    }
    return r.ToArray();
  }
  // The notification area menu is Windows' own popup menu (#32768): UI Automation finds the window but none of its lines (the
  // reason the tray steps used to fail), so the lines are read from the menu itself (MN_GETHMENU)
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr m);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMenuString(IntPtr m, uint i, System.Text.StringBuilder s, int n, uint f);
  [DllImport("user32.dll")] static extern uint GetMenuState(IntPtr m, uint i, uint f);
  [DllImport("user32.dll")] static extern bool GetMenuItemRect(IntPtr h, IntPtr m, uint i, out RECT r);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  // One entry per position: the line's text as drawn ("&&" is one "&"), "" for a separator, "~" before a greyed line
  public static string[] MenuLines(IntPtr menuWnd) {
    var m = SendMessage(menuWnd, 0x01E1, IntPtr.Zero, IntPtr.Zero);
    var n = m == IntPtr.Zero ? 0 : GetMenuItemCount(m);
    var r = new string[Math.Max(n, 0)];
    for (uint i = 0; i < r.Length; i++) {
      var s = new System.Text.StringBuilder(256); GetMenuString(m, i, s, 256, 0x400);
      var st = GetMenuState(m, i, 0x400);
      r[i] = (st & 0x800) != 0 ? "" : ((st & 3) != 0 ? "~" : "") + s.ToString().Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");
    }
    return r;
  }
  // A real left click in the middle of a line (per-monitor DPI, so the point is the one Windows drew)
  public static bool ClickMenuLine(IntPtr menuWnd, int index) {
    var old = SetThreadDpiAwarenessContext(new IntPtr(-4));
    try {
      var m = SendMessage(menuWnd, 0x01E1, IntPtr.Zero, IntPtr.Zero); RECT rc;
      if (m == IntPtr.Zero || !GetMenuItemRect(IntPtr.Zero, m, (uint)index, out rc)) return false;
      SetCursorPos((rc.Left + rc.Right) / 2, (rc.Top + rc.Bottom) / 2); System.Threading.Thread.Sleep(150);
      mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
      return true;
    } finally { SetThreadDpiAwarenessContext(old); }
  }
}
'@
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
function Cond($prop, $val) { New-Object System.Windows.Automation.PropertyCondition($prop, $val) }
# a copy of the app that is closing can't be read any more: that is no element, not an error
function ById($root, [string]$id) { if ($root) { try { $root.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty $id)) } catch { $null } } }
function ByName($root, [string]$name) { if ($root) { try { $root.FindFirst($TS::Descendants, (Cond $AE::NameProperty $name)) } catch { $null } } }
function Text($el) { if ($el) { try { $el.Current.Name } catch { '' } } else { '' } }
function Shown($el) { if (-not $el) { return $false }; try { -not $el.Current.IsOffscreen } catch { $false } }
function Value($el) { $pat = $null; if ($el -and $el.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pat)) { return $pat.Current.Value }; return '' }
function Click($el) {
  if (-not $el) { return $false }
  $pat = $null
  try {
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke(); return $true }
    if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) { $pat.Select(); return $true }
    if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { $pat.Toggle(); return $true }
  } catch {}
  return $false
}
function Toggled($el) { $pat = $null; if ($el -and $el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { return $pat.Current.ToggleState -eq 'On' }; return $false }
# The window in front (an Alt press first, so Windows lets this process move the foreground)
function Front($win) {
  if (-not $win) { return $false }
  try { $h = [IntPtr]$win.Current.NativeWindowHandle } catch { return $false }
  if ([W32]::GetForegroundWindow() -eq $h) { return $true }
  # F24, a key nothing uses: a tap of Alt would put a window already in front into its system menu, and the next Space went there
  [W32]::keybd_event(0x87, 0, 0, [UIntPtr]::Zero); [W32]::keybd_event(0x87, 0, 2, [UIntPtr]::Zero)
  [void][W32]::ShowWindow($h, 9); [void][W32]::SetForegroundWindow($h); Start-Sleep -Milliseconds 400
  return ([W32]::GetForegroundWindow() -eq $h)
}
# A switch pressed as a person does (focus and Space): UI Automation's Toggle flips the box without its Click, and the app's
# switches (Settings > Pages, Close to the notification area, Hide usernames) act on Click
function Press($el) {
  if (-not $el) { return $false }
  [void](Front $script:Win)
  try { $el.SetFocus() } catch { return $false }
  Start-Sleep -Milliseconds 200
  [System.Windows.Forms.SendKeys]::SendWait(' ')
  Start-Sleep -Milliseconds 700
  return $true
}
function Wait-For([scriptblock]$test, [int]$seconds) {
  $t0 = Get-Date
  while (((Get-Date) - $t0).TotalSeconds -lt $seconds) { $r = & $test; if ($r) { return $r }; Start-Sleep -Milliseconds 400 }
  return $null
}
# the app starts itself again from an admin-only folder (Program.Main), so its window is in a second process: every copy started by
# this run counts, never one that was running before it
$script:T0 = Get-Date
function Ours { @(Get-Process Pickroute, CS2IPChanger -ErrorAction SilentlyContinue | Where-Object { try { $_.StartTime -ge $script:T0 } catch { $false } }) }
function Windows-Of([int]$ignored) { foreach ($p in (Ours)) { try { $AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $p.Id)) } catch {} } }
$script:Shot = 0
function Shot($win, [string]$name) {
  if (-not $win) { return '' }
  try {
    [void](Front $win)
    $r = $win.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap([int]$r.Width, [int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $g.Dispose()
    $script:Shot++; $file = 'capturas\{0:D2}-{1}.png' -f $script:Shot, $name
    $bmp.Save((Join-Path $Out $file), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose(); return $file
  } catch { return '' }
}
function Shot-Screen([string]$name) {
  try {
    $sb = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object System.Drawing.Bitmap $sb.Width, $sb.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($sb.X, $sb.Y, 0, 0, $bmp.Size); $g.Dispose()
    $script:Shot++; $file = 'capturas\{0:D2}-{1}.png' -f $script:Shot, $name
    $bmp.Save((Join-Path $Out $file), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose(); return $file
  } catch { return '' }
}

# A step only a person can do (-Jogo): said in the console, with a beep, and the answer written down
function Ask([string]$text, [switch]$YesNo) {
  $c = [W32]::GetConsoleWindow(); if ($c -ne [IntPtr]::Zero) { [W32]::keybd_event(0x87, 0, 0, [UIntPtr]::Zero); [W32]::keybd_event(0x87, 0, 2, [UIntPtr]::Zero); [void][W32]::SetForegroundWindow($c) }
  try { [console]::Beep(880, 250) } catch {}
  Write-Host ''; Write-Host ('>>> ' + $text) -ForegroundColor Yellow
  if ($YesNo) { $a = Read-Host 'Escreve s (sim) ou n (nao) e carrega Enter'; return ($a -match '^\s*s') }
  [void](Read-Host 'Carrega Enter quando estiver feito'); return $true
}

$AppDir = Join-Path $env:ProgramFiles 'Pickroute teste'
$DataDir = Join-Path $AppDir 'SRT_Dados'
$script:App = $null; $script:Win = $null; $script:NoticeDone = $false; $script:DoorAt = $null

function Start-App([hashtable]$envs = @{}, [string]$door = 'DoorLaterBtn') {
  $psi = New-Object System.Diagnostics.ProcessStartInfo (Join-Path $AppDir 'Pickroute.exe')
  $psi.UseShellExecute = $false; $psi.WorkingDirectory = $AppDir
  foreach ($k in $envs.Keys) { $psi.EnvironmentVariables[$k] = $envs[$k] }
  $script:App = [System.Diagnostics.Process]::Start($psi)
  $script:Win = Wait-For {
    foreach ($w in (Windows-Of $script:App.Id)) {
      $off = ByName $w "Don't send"; $acc = ByName $w 'Send stats'
      if ($off -and $acc) { Test-Notice $w; $off = ByName $w "Don't send"; if ($off) { [void](Click $off) }; continue }   # nothing is sent
      if (ById $w 'NavSettings') { return $w }
    }
    $null
  } 90
  $script:DoorAt = $null
  if ($script:Win) {
    Start-Sleep 2
    foreach ($id in $door, 'TourSkipBtn') { $b = ById $script:Win $id; if ($b -and (Shown $b)) { if ($id -eq $door) { $script:DoorAt = Get-Date }; [void](Click $b) } }
    # a question the app asks before anything else (CS2 not found, and the like): written down with its picture, then OK
    $ask = ByName $script:Win 'Before you start'
    if ($ask) {
      $cap = Shot $script:Win 'antes-de-comecar'
      $texts = $script:Win.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Text)) | ForEach-Object { $_.Current.Name } | Where-Object { $_.Length -gt 40 }
      Note '3 App' 'A app perguntou antes de comecar' 'VER' (($texts | Select-Object -First 2) -join ' / ') $cap
      [void](Click (ByName $script:Win 'OK'))
    }
  }
  return $script:Win
}

# 1.1.0: the usage stats notice has two buttons of the same weight and Enter presses neither (NoticeWindow even: true); See the full list
function Test-Notice($w) {
  if ($script:NoticeDone) { return }
  $script:NoticeDone = $true
  $front = Front $w
  $cap = Shot $w 'aviso-estatisticas'
  if ($front) { [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2 }
  $still = ByName $w "Don't send"
  if (-not $front) { Note '3 App' 'Aviso das estatisticas: Enter nao carrega em nenhum botao' 'VER' 'o aviso nao ficou em primeiro plano, o Enter nao foi enviado' $cap }
  else { Note '3 App' 'Aviso das estatisticas: Enter nao carrega em nenhum botao' (Ok ([bool]$still)) $(if ($still) { 'o aviso continua aberto depois do Enter' } else { 'o Enter fechou o aviso: as estatisticas podem ter ficado ligadas nesta copia (vistas em Settings mais abaixo)' }) $cap }
  if ($still) {
    [void](Click (ById $w 'MoreBtn')); Start-Sleep 1
    $box = ById $w 'MoreText'   # a TextBlock is in the tree; its ScrollViewer may not be
    Note '3 App' 'Aviso das estatisticas: See the full list' (Ok (Shown $box)) 'a lista do que e enviado abre por baixo' (Shot $w 'aviso-lista')
  } else { $script:NoticeEnterFailed = $true }
}

function Close-App([string]$answer) {
  if ((Ours).Count -eq 0) { return $true }
  $pat = $null
  try { if ($script:Win.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$pat)) { $pat.Close() } } catch {}
  if ($answer) {
    $b = Wait-For { foreach ($w in (Windows-Of $script:App.Id)) { $x = ByName $w $answer; if ($x) { return $x } }; $null } 20
    # the X hid the window in the notification area (Close to the notification area left on): Quit in the icon's menu
    if (-not $b -and (Ours).Count -gt 0) { [void](Tray-Pick 'Quit'); $b = Wait-For { foreach ($w in (Windows-Of $script:App.Id)) { $x = ByName $w $answer; if ($x) { return $x } }; $null } 20 }
    [void](Click $b)
  }
  $gone = Wait-For { (Ours).Count -eq 0 } 90
  return [bool]$gone
}

function State { Text (ById $script:Win 'SideState') }
# The app's Firewall rules by name. No rule with that name is an empty list; a Firewall that can't be read is an error (the run's
# FALHA), never "0 rules" that pass the check
function Firewall-Rules($names) {
  $err = $null
  $r = @(Get-NetFirewallRule -DisplayName $names -ErrorAction SilentlyContinue -ErrorVariable err)
  $real = @($err | Where-Object { $_.CategoryInfo.Category -ne 'ObjectNotFound' })
  if ($real.Count -gt 0) { throw "the Firewall couldn't be read: $($real[0].Exception.Message)" }
  return ,$r
}
function Rules { (Firewall-Rules $Prefixes).Count }
# Each page's group in the sidebar (src/Core/PageRegistry.cs). Under 1336 px wide the sidebar is tiles and their groups start
# closed (and in the list a group can be folded): a page there that isn't pinned is found after its group's title or tile opens
# it. The toggle means open on a tile and folded on a title, so it is clicked once and clicked back when the page still hides.
$NavGroups = @{ NavNet = 'Network'; NavServers = 'Network'; NavRegions = 'Network'; NavNetworkTest = 'Network'; NavAccounts = 'Steam'; NavProfiles = 'Steam'
  NavIdle = 'Steam'; NavAchievements = 'Steam'; NavCleanup = 'Steam'; NavConfigs = 'CS2'; NavCrosshairs = 'CS2'; NavAutomations = 'Automation'
  NavDiscord = 'Integrations' }
function Page([string]$nav) {
  $b = ById $script:Win $nav
  if (-not (Shown $b) -and $NavGroups[$nav]) {
    $id = 'NavGroup_' + $NavGroups[$nav]
    if (Click (ById $script:Win $id)) {
      Start-Sleep -Milliseconds 500; $b = ById $script:Win $nav
      if (-not (Shown $b)) { [void](Click (ById $script:Win $id)); Start-Sleep -Milliseconds 500; $b = ById $script:Win $nav }
    }
  }
  [void](Click $b); Start-Sleep -Milliseconds 900
}

# ---------- the app's Log (SRT_Dados\registo.log, "yyyy-MM-dd HH:mm:ss [Level] text") ----------
function Log-Since([datetime]$t) {
  $f = Join-Path $DataDir 'registo.log'
  if (-not (Test-Path $f)) { return ,@() }
  try { $fs = [IO.File]::Open($f, 'Open', 'Read', [IO.FileShare]'ReadWrite, Delete'); $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8); $all = $sr.ReadToEnd(); $sr.Close() } catch { return ,@() }
  $from = $t.AddSeconds(-1); $list = New-Object System.Collections.Generic.List[string]
  foreach ($l in ($all -split "`r?`n")) {
    if ($l.Length -lt 19) { continue }
    $d = [datetime]::MinValue
    if ([datetime]::TryParseExact($l.Substring(0, 19), 'yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture, 'None', [ref]$d) -and $d -ge $from) { $list.Add($l) }
  }
  return ,$list.ToArray()
}
function Wait-Log([string]$re, [datetime]$t, [int]$seconds) { Wait-For { Log-Since $t | Where-Object { $_ -match $re } | Select-Object -First 1 } $seconds }
function Cut([string]$s, [int]$n = 220) { if (-not $s) { return '' }; $s = $s -replace '^\S+ \S+ ', ''; if ($s.Length -gt $n) { $s.Substring(0, $n) + '...' } else { $s } }
$script:LogN = 0
function Save-Log([string]$tag) {
  $f = Join-Path $DataDir 'registo.log'
  if (Test-Path $f) { $script:LogN++; try { Copy-Item $f (Join-Path $Out ('logs\registo-{0:D2}-{1}.log' -f $script:LogN, $tag)) -Force } catch {} }
}

# A new data folder for the test copy: the old one renamed (kept, never deleted), and a copy of $from when given
function New-DataFolder([string]$from, [string]$tag) {
  if (Test-Path $DataDir) { Save-Log $tag; Rename-Item $DataDir ('SRT_Dados.' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $tag) }
  if ($from) { Copy-Item $from $DataDir -Recurse }
}

# settings.json of the test copy, changed with the app closed (only the names given; the rest as the app wrote it)
function Edit-Settings([hashtable]$set) {
  $f = Join-Path $DataDir 'settings.json'
  $j = [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8) | ConvertFrom-Json
  foreach ($k in $set.Keys) { if ($j.PSObject.Properties[$k]) { $j.$k = $set[$k] } else { $j | Add-Member -NotePropertyName $k -NotePropertyValue $set[$k] } }
  [IO.File]::WriteAllText($f, ($j | ConvertTo-Json -Depth 50), (New-Object System.Text.UTF8Encoding $false))
}
function Read-Settings { $f = Join-Path $DataDir 'settings.json'; if (Test-Path $f) { [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8) | ConvertFrom-Json } }

# --restore of the test copy: it ends on a window that waits for a click, so the script waits for the rules
# to go (up to 60 s) and then closes that copy itself; before, it waited 2 minutes and left the last one open as admin.
function Restore-Test([int]$before) {
  # Not through the shell (Start-Process): this script already runs as admin; if it doesn't, this fails with 740 instead of asking for UAC
  $psi = New-Object System.Diagnostics.ProcessStartInfo((Join-Path $AppDir 'Pickroute.exe'), '--restore')
  $psi.UseShellExecute = $false
  $psi.WindowStyle = 'Hidden'
  $r = [System.Diagnostics.Process]::Start($psi)
  $t = Get-Date
  while (((Get-Date) - $t).TotalSeconds -lt 60 -and -not $r.HasExited -and (Rules) -gt $before) { Start-Sleep -Milliseconds 500 }
  Start-Sleep 2
  if (-not $r.HasExited) { try { $r.Kill(); [void]$r.WaitForExit(5000) } catch {} }
  Rules
}

# Start with Windows of the real install: --restore of the test copy takes the tasks "Pickroute" and "CS2 IP Changer" (older
# copies) off whatever exe they start, so their XML is kept before phase 3 and put back after it (also when the test copy pointed
# one at itself)
$TaskNames = 'Pickroute', 'CS2 IP Changer'
function Save-Task {
  # schtasks writes "cannot find the file" to stderr for a task that isn't there (no older copy): with Stop that ended phase 3
  $ErrorActionPreference = 'Continue'
  $i = 0
  foreach ($n in $TaskNames) {
    $i++
    $x = & schtasks /Query /TN $n /XML 2>$null
    if ($LASTEXITCODE -eq 0 -and $x) { $f = Join-Path $Out "tarefa-arranque-$i.xml"; [IO.File]::WriteAllText($f, ($x -join "`r`n"), [Text.Encoding]::Unicode); [pscustomobject]@{ Name = $n; File = $f } }
  }
}
function Put-Task($saved) {
  $ErrorActionPreference = 'Continue'
  foreach ($t in @($saved)) {
    if (-not $t) { continue }
    & schtasks /Create /TN $t.Name /XML $t.File /F 2>$null | Out-Null
    Note '3 App' ('Fim: Start with Windows da instalacao real (' + $t.Name + ')') (Ok ($LASTEXITCODE -eq 0)) 'a tarefa foi reposta como estava antes do teste'
  }
}

function Phase-Admin {
  if (-not $HasRepo -or -not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Note '2 Admin' 'Testes --admin' 'SALTADO' 'sem o repo ou o dotnet neste PC'; return }
  $a = Run-Logged 'testes-admin' 'dotnet' "run --project tests -- --admin `"$Out\testes-admin.txt`""
  $last = if (Test-Path "$Out\testes-admin.txt") { (Get-Content "$Out\testes-admin.txt" -Encoding UTF8 | Select-Object -Last 1) } else { 'sem ficheiro' }
  Note '2 Admin' 'Testes --admin (regras e rotas de teste)' (Ok ($last -eq 'TUDO OK')) $last
}

# ---------- Regions (1.1.0, plans D and E) ----------
# The rule the app wrote, read back from Windows Firewall: how many address ranges it blocks (0: no rule)
function Region-Rule {
  $r = Firewall-Rules $RegionsRule
  if ($r.Count -eq 0) { return 0 }
  $n = 0; foreach ($x in $r) { $n += @(($x | Get-NetFirewallAddressFilter).RemoteAddress | Where-Object { $_ -and $_ -ne 'Any' }).Count }
  return $n
}
# The page's title line ("CS2 can play in 3 of 30 regions"): RegionsStatus until Valve's list is here, then the summary line, which
# carries it in its tooltip (UI Automation's HelpText)
function Regions-Status {
  $s = ById $script:Win 'RegionsSummary'
  if ($s) { try { $h = $s.Current.HelpText; if ($h) { return ($h -split "`n")[0] } } catch {} }
  Text (ById $script:Win 'RegionsStatus')
}
# CS2 isn't on this PC: the page picks regions but writes no rule ("not blocked yet"), so there is nothing to read back
function No-Cs2([string]$status) { $status -match 'not blocked yet' }
function Wait-RegionsReady { Page 'NavRegions'; Wait-For { $b = ById $script:Win 'RegionsTestBtn'; if ($b -and $b.Current.IsEnabled -and (Text $b) -eq 'Test each region') { $b } } 90 }

function Test-Connection([string]$via) {
  $b = Wait-RegionsReady
  if (-not $b) { Note '3 App' "Regions > Test each region $via" 'FALHA' 'o botao nao ficou ativo em 90 s (lista da Valve?)' (Shot $script:Win "teste-ligacao-$via"); return }
  $t = Get-Date; [void](Click $b)
  [void](Wait-For { (Text (ById $script:Win 'RegionsTestBtn')) -eq 'Stop the test' } 10)
  [void](Wait-For { (Text (ById $script:Win 'RegionsTestBtn')) -eq 'Test each region' } 240)
  $line = Wait-Log 'Regions: Test each region,' $t 15
  $src = Text (ById $script:Win 'RegionsSource')
  $m = [regex]::Match([string]$line, ', (\d+) of (\d+) regions')
  $good = $line -and $line -notmatch '\(stopped\)' -and $m.Success -and [int]$m.Groups[1].Value -gt 0
  Note '3 App' "Regions > Test each region $via" (Ok $good) ((Cut $line) + ' / pagina: ' + $src) (Shot $script:Win "teste-ligacao-$via")
}

function Test-Closest3([string]$via) {
  $b = ById $script:Win 'RegionsClosestBtn'
  if (-not $b -or -not $b.Current.IsEnabled) { Note '3 App' "Closest 3 depois do teste $via" 'FALHA' 'botao Closest 3 inativo'; return }
  $t = Get-Date; [void](Click $b)
  $st = Wait-For { $x = Regions-Status; if ($x -match '\b3 of \d+') { $x } } 20
  $st = if ($st) { $st } else { Regions-Status }
  $line = Wait-Log '^.{20}\[\w+\] Regions: ' $t 5
  $rule = Region-Rule
  if (No-Cs2 $st) { $estado = Ok ($st -match '\b3 of \d+'); $r = 'sem CS2 neste PC: a regra nao se escreve, nada para ler na Firewall' }
  else { $estado = Ok ($st -match '\b3 of \d+' -and $rule -gt 0); $r = "regra na Firewall com $rule intervalos" }
  Note '3 App' "Closest 3 depois do teste $via" $estado "$st / $r / $(Cut $line 120)" (Shot $script:Win "closest3-$via")
}

# Leaving the page half way stops the test (StopRegionTests)
function Test-LeaveMidway {
  $b = Wait-RegionsReady
  if (-not $b) { Note '3 App' 'Test each region: sair da pagina a meio' 'FALHA' 'o botao nao ficou ativo'; return }
  $t = Get-Date; [void](Click $b)
  $running = Wait-For { (Text (ById $script:Win 'RegionsTestBtn')) -eq 'Stop the test' } 10
  Start-Sleep 2; Page 'NavSettings'
  $line = Wait-Log 'Regions: Test each region, .*\(stopped\)' $t 20
  Page 'NavRegions'; $after = Text (ById $script:Win 'RegionsTestBtn')
  Note '3 App' 'Test each region: sair da pagina a meio para o teste' (Ok ([bool]$running -and [bool]$line -and $after -eq 'Test each region')) ((Cut $line) + " / botao ao voltar: $after")
}

# Regions > Copy diagnostics: on the clipboard with no IP and no Windows user name
function Test-Diagnostics {
  Page 'NavRegions'
  # the button is in the fold under the regions' warning line
  $fold = ById $script:Win 'RegionsWarningFold'; $pat = $null
  if ($fold -and $fold.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$pat)) { $pat.Expand(); Start-Sleep -Milliseconds 600 }
  try { [System.Windows.Forms.Clipboard]::Clear() } catch {}
  [void](Click (ById $script:Win 'RegionsDiagBtn')); Start-Sleep 2
  $txt = ''; try { $txt = [System.Windows.Forms.Clipboard]::GetText() } catch {}
  [IO.File]::WriteAllText((Join-Path $Out 'diagnostico-regioes.txt'), $txt, (New-Object System.Text.UTF8Encoding $false))
  $ip = [regex]::Matches($txt, '\b\d{1,3}(\.\d{1,3}){3}\b') | ForEach-Object { $_.Value }
  $who = @($env:USERNAME, $env:COMPUTERNAME) | Where-Object { $_ -and $txt -match [regex]::Escape($_) }
  $good = $txt -match 'Regions diagnostics' -and @($ip).Count -eq 0 -and @($who).Count -eq 0
  Note '3 App' 'Regions > Copy diagnostics sem IPs nem o nome do utilizador' (Ok $good) ("{0} linhas, IPs: {1}, nome do utilizador ou do PC: {2} (diagnostico-regioes.txt)" -f @($txt -split "`n").Count, @($ip).Count, @($who).Count)
}

# Settings > Privacy: See what is sent (the JSON, no IP, no user name) and What the app contacts
function Test-Privacy {
  Page 'NavSettings'
  $see = ById $script:Win 'StatsSeeBtn'
  [void](Click $see); Start-Sleep 1
  try { $see.SetFocus() } catch {}
  $json = Value (ById $script:Win 'StatsPreviewText')
  [IO.File]::WriteAllText((Join-Path $Out 'estatisticas-o-que-e-enviado.txt'), $json, (New-Object System.Text.UTF8Encoding $false))
  $ip = [regex]::Matches($json, '\b\d{1,3}(\.\d{1,3}){3}\b').Count
  $who = $env:USERNAME -and $json -match [regex]::Escape($env:USERNAME)
  Note '3 App' 'Settings > See what is sent' (Ok ((Shown (ById $script:Win 'StatsPreviewText')) -and $json.Length -gt 20 -and $ip -eq 0 -and -not $who)) ("{0} caracteres, IPs: {1}, nome do utilizador: {2} (estatisticas-o-que-e-enviado.txt)" -f $json.Length, $ip, [bool]$who) (Shot $script:Win 'o-que-e-enviado')
  $c = ById $script:Win 'ContactsText'
  Note '3 App' 'Settings > What the app contacts' $(if (Shown $c) { 'VER' } else { 'FALHA' }) 'a lista na captura segue as partes ligadas (ler a captura)' (Shot $script:Win 'o-que-a-app-contacta')
  $stats = ById $script:Win 'StatsBox'
  if (Toggled $stats) {
    [void](Press $stats)
    Note '3 App' 'Estatisticas desligadas nesta copia' (Ok (-not (Toggled (ById $script:Win 'StatsBox')))) 'estavam ligadas (o Enter no aviso?): desligadas antes de seguir'
  }
}

# ---------- the notification area menu (1.1.0): Windows' own popup menu on the hidden window "PickrouteTray" ----------
function Tray-Menu {
  $pids = @((Ours) | ForEach-Object { $_.Id })
  try { @($AE::RootElement.FindAll($TS::Children, (Cond $AE::ClassNameProperty '#32768'))) | Where-Object { $pids -contains $_.Current.ProcessId } | Select-Object -First 1 } catch { $null }
}
# The icon's callback (WM_APP + 0x51) with WM_RBUTTONUP opens the menu, as a right-click on the icon does. Posted to the app's hidden
# windows in turn until a menu opens (the others don't know the message); the one that answered is kept for this copy of the app.
$script:TrayH = @{}
function Tray-Open {
  $pids = [int[]]@((Ours) | ForEach-Object { $_.Id })
  $key = $pids -join ','
  $cands = if ($script:TrayH[$key]) { @($script:TrayH[$key]) } else { @([W32]::HiddenOf($pids)) }
  foreach ($h in $cands) {
    [void][W32]::PostMessage($h, 0x8051, [IntPtr]1, [IntPtr]0x205)
    $m = Wait-For { Tray-Menu } 2
    if ($m) { $script:TrayH[$key] = $h; return $m }
  }
  return $null
}
# Turn off protection asks first ("Turn off protection?", its button says the same): answered yes, as a person running the test would
function Confirm-TurnOff {
  $ok = Wait-For { $x = ById $script:Win 'DialogOk'; if (Shown $x) { $x } } 5
  if ($ok) { [void](Click $ok); Start-Sleep 1 }
}
function Tray-Lines($menu) { @([W32]::MenuLines([IntPtr]$menu.Current.NativeWindowHandle)) }
function Tray-Close {
  [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep -Milliseconds 400
  # the menu didn't have the keyboard (the app wasn't in front): Escape straight to the menu's window
  $left = Tray-Menu; if ($left) { [void][W32]::PostMessage([IntPtr]$left.Current.NativeWindowHandle, 0x0100, [IntPtr]0x1B, [IntPtr]::Zero); Start-Sleep -Milliseconds 400 }
}
# The lines with text, greyed ones too (their "~" taken off): what a person reads in the menu
function Tray-Read {
  $m = Tray-Open; if (-not $m) { return @() }
  $names = Tray-Lines $m | Where-Object { $_ } | ForEach-Object { $_.TrimStart('~') }
  Tray-Close
  return @($names)
}
# A line of the menu picked by its name (a scriptblock: the first line it says yes to), with a real click; greyed lines aren't picked
function Tray-Pick($name) {
  $m = Tray-Open; if (-not $m) { return $null }
  $lines = Tray-Lines $m
  $i = 0; $at = -1
  foreach ($l in $lines) { if ($l -and -not $l.StartsWith('~') -and $(if ($name -is [scriptblock]) { & $name $l } else { $l -eq $name })) { $at = $i; break }; $i++ }
  if ($at -lt 0) { Tray-Close; return $null }
  if (-not [W32]::ClickMenuLine([IntPtr]$m.Current.NativeWindowHandle, $at)) { Tray-Close; return $null }
  Start-Sleep -Milliseconds 500
  return $lines[$at]
}
function Tray-RegionLine { Tray-Read | Where-Object { $_ -match 'regions|Regions' -and $_ -ne 'Regions' } | Select-Object -First 1 }

function Test-Tray {
  $st = Wait-RegionsReady
  if (-not $st) { Note '3 App' 'Bandeja: regioes' 'FALHA' 'a pagina Regions nao ficou pronta'; return }
  # a saved preset to pick from the menu: the selection of now (Closest 3 just before: 3 regions)
  $panel = ById $script:Win 'RegionPresetsPanel'; $pat = $null
  if ($panel -and $panel.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$pat)) { $pat.Expand(); Start-Sleep 1 }
  [void](Click (ById $script:Win 'RegionPresetSave'))
  $in = Wait-For { $x = ById $script:Win 'DialogInput'; if (Shown $x) { $x } } 5
  $vp = $null; if ($in -and $in.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vp)) { $vp.SetValue('Teste guiao') }
  [void](Click (ById $script:Win 'DialogOk')); Start-Sleep 1
  if ($pat) { try { $pat.Collapse() } catch {} }
  [void](Click (ById $script:Win 'RegionsAllowAllBtn')); Start-Sleep 3
  $noCs2 = No-Cs2 (Regions-Status)
  # hidden in the notification area: Close to the notification area on, then the window's X
  Page 'NavSettings'
  $tray = ById $script:Win 'CloseToTrayBox'; $wasOn = Toggled $tray
  if (-not $wasOn) { [void](Press $tray) }
  $h = [IntPtr]$script:Win.Current.NativeWindowHandle
  $pat2 = $null; if ($script:Win.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$pat2)) { $pat2.Close() }
  $hidden = Wait-For { -not [W32]::IsWindowVisible($h) } 10
  Note '3 App' 'Bandeja: a janela vai para a area de notificacao' (Ok ([bool]$hidden)) $(if ($wasOn) { 'Close to the notification area ja estava ligado' } else { 'Close to the notification area ligado para o teste' })
  if (-not $hidden) { if (-not $wasOn) { [void](Press (ById $script:Win 'CloseToTrayBox')) }; return }
  $before = Tray-Read
  Note '3 App' 'Bandeja: o menu tem as linhas das regioes' (Ok (($before -contains 'Closest 3') -and ($before -contains 'Allow all') -and ($before -contains 'Teste guiao'))) ($before -join ' | ')
  $picks = @(
    @{ N = 'Closest 3'; Pick = 'Closest 3'; Want = '\b3 of \d+'; Rule = $true },
    @{ N = 'continente'; Pick = { param($x) $x -match ' only$' }; Want = '\d+ of \d+'; Rule = $true },
    @{ N = 'preset Teste guiao'; Pick = 'Teste guiao'; Want = '\b3 of \d+'; Rule = $true },
    @{ N = 'Allow all'; Pick = 'Allow all'; Want = '^All \d+ regions'; Rule = $false })
  foreach ($p in $picks) {
    $t = Get-Date
    $picked = Tray-Pick $p.Pick
    if (-not $picked) { Note '3 App' "Bandeja com a janela escondida: $($p.N)" $(if ($p.N -eq 'continente') { 'SALTADO' } else { 'FALHA' }) 'a linha nao esta no menu (o continente so aparece quando a app sabe onde jogas)'; continue }
    $line = Wait-Log 'picked in the notification area menu' $t 10
    Start-Sleep 8   # Closest 3 may measure the ping first
    $state = Tray-RegionLine; $rule = Region-Rule
    $still = -not [W32]::IsWindowVisible($h)
    if ($noCs2 -or $state -match 'not blocked yet') { $ruleOk = $true; $r = 'sem CS2: sem regra para ler' }
    elseif ($p.Rule) { $ruleOk = $rule -gt 0; $r = "regra lida de volta: $rule intervalos" }
    else { $ruleOk = $rule -eq 0; $r = "regra lida de volta: $(if ($rule -eq 0) { 'nenhuma' } else { "$rule intervalos (devia ter saido)" })" }
    Note '3 App' "Bandeja com a janela escondida: $($p.N)" (Ok ([bool]$line -and $state -match $p.Want -and $ruleOk -and $still)) "'$picked' > menu: $state / $r / janela escondida: $still"
  }
  # back: Open, Close to the notification area as it was
  $opened = Tray-Pick 'Open'
  $back = Wait-For { [W32]::IsWindowVisible($h) } 10
  # Open from the menu didn't work: the window is brought back another way, so the rest of the run (and Close to tray as it was) goes on
  if (-not $back) { [void][W32]::ShowWindow($h, 9); [void][W32]::SetForegroundWindow($h); [void](Wait-For { [W32]::IsWindowVisible($h) } 5) }
  $script:Win = Wait-For { foreach ($w in (Windows-Of 0)) { if (ById $w 'NavSettings') { return $w } }; $null } 15
  Note '3 App' 'Bandeja: Open mostra a janela' (Ok ([bool]$opened -and [bool]$back -and [bool]$script:Win)) $(if (-not $back) { 'reaberta pelo ShowWindow' } else { '' }) (Shot $script:Win 'depois-da-bandeja')
  if (-not $wasOn -and $script:Win) { Page 'NavSettings'; [void](Press (ById $script:Win 'CloseToTrayBox')) }
}

# ---------- Pick my regions in a new data folder (1.1.0) ----------
function Test-PickMyRegions {
  if ((Ours).Count -gt 0) { [void](Close-App 'Turn off and close') }
  New-DataFolder $null 'antes-pick'
  $killed = @(Get-Process adb -ErrorAction SilentlyContinue); $killed | ForEach-Object { try { $_.Kill() } catch {} }
  $ips = @{}
  foreach ($n in $IpSites) { try { Resolve-DnsName $n -ErrorAction Stop | Where-Object { $_.IPAddress } | ForEach-Object { $ips[$_.IPAddress] = $n } } catch {} }
  $script:NoticeDone = $false
  if (-not (Start-App @{} 'DoorRegionsBtn')) { Note '3 App' 'Pick my regions: arranque numa pasta nova' 'FALHA' 'a janela nao abriu'; return }
  if (-not $script:DoorAt) { Note '3 App' 'Pick my regions: a porta' 'FALHA' 'a porta Pick my regions nao apareceu' (Shot $script:Win 'sem-portas'); return }
  $t = $script:DoorAt
  try { Clear-DnsClientCache } catch {}
  $pids = @((Ours) | ForEach-Object { $_.Id })
  $adbAfter = @{}; $conns = @{}
  $t1 = Get-Date
  while (((Get-Date) - $t1).TotalSeconds -lt 75) {
    Get-Process adb -ErrorAction SilentlyContinue | Where-Object { try { $_.StartTime -ge $t } catch { $true } } | ForEach-Object { $adbAfter[$_.Id] = 1 }
    # a TCP table or DNS cache that can't be read stops the run as a FALHA, not "no connection"
    Get-NetTCPConnection -ErrorAction Stop | Where-Object { $pids -contains $_.OwningProcess -and $ips.ContainsKey($_.RemoteAddress) } | ForEach-Object { $conns["$($_.RemoteAddress) ($($ips[$_.RemoteAddress]))"] = 1 }
    Start-Sleep 2
  }
  $dns = @(Get-DnsClientCache -ErrorAction Stop | Where-Object { $e = $_.Entry; @($IpSites | Where-Object { $e -like "*$_" }).Count -gt 0 } | ForEach-Object { $_.Entry } | Select-Object -Unique)
  $lines = Log-Since $t
  $off = $lines | Where-Object { $_ -match 'Phone features \(Connection, Servers\) are off' } | Select-Object -First 1
  $named = @($lines | Where-Object { $l = $_; @($IpSites | Where-Object { $l -match [regex]::Escape($_) }).Count -gt 0 })
  $adbNow = @(Get-Process adb -ErrorAction SilentlyContinue).Count
  Note '3 App' 'Pick my regions: as coisas do telemovel ficam desligadas' (Ok ([bool]$off -and -not (Shown (ById $script:Win 'NavNet')))) ((Cut $off 160) + ' / Connection na barra: ' + (Shown (ById $script:Win 'NavNet'))) (Shot $script:Win 'pick-my-regions')
  Note '3 App' 'Pick my regions: nenhum adb.exe arranca' (Ok ($adbAfter.Count -eq 0)) ("adb arrancados depois da porta: {0}; a correr no fim: {1}; fechados antes de comecar: {2}" -f $adbAfter.Count, $adbNow, $killed.Count)
  Note '3 App' 'Pick my regions: nenhuma ligacao aos sites do IP' (Ok ($conns.Count -eq 0 -and $dns.Count -eq 0 -and $named.Count -eq 0)) ("75 s depois da porta: ligacoes TCP {0}{1}; nomes na cache DNS {2}{3}; no Log {4}" -f $conns.Count, $(if ($conns.Count) { ' (' + ($conns.Keys -join ', ') + ')' } else { '' }), $dns.Count, $(if ($dns.Count) { ' (' + ($dns -join ', ') + ')' } else { '' }), $named.Count)
  Test-Pages
}

# Settings > Pages: each part off and on again, at once, in the same process
function Test-Pages {
  Page 'NavSettings'
  $pid0 = @((Ours) | ForEach-Object { $_.Id }) -join ','
  $cap = ''
  foreach ($p in @(@('PartAccountsBox', 'NavAccounts', 'Accounts'), @('PartConfigsBox', 'NavConfigs', 'Configs'), @('PartProfilesBox', 'NavProfiles', 'Profiles'), @('PartPhoneBox', 'NavNet', 'Connection and Servers'))) {
    $box = ById $script:Win $p[0]
    if (-not $box) { Note '3 App' "Settings > Pages: $($p[2])" 'FALHA' "$($p[0]) nao encontrado"; continue }
    $a = Toggled $box; $navA = Shown (ById $script:Win $p[1])
    [void](Press $box); $b = Toggled (ById $script:Win $p[0]); $navB = Shown (ById $script:Win $p[1])
    if (-not $cap) { $cap = Shot $script:Win 'settings-pages' }
    [void](Press (ById $script:Win $p[0])); $c = Toggled (ById $script:Win $p[0]); $navC = Shown (ById $script:Win $p[1])
    Note '3 App' "Settings > Pages: $($p[2]) desliga e liga sem reiniciar" (Ok ($b -ne $a -and $c -eq $a -and $navA -eq $a -and $navB -eq $b -and $navC -eq $c)) "interruptor $a > $b > $c, na barra $navA > $navB > $navC" $cap
    $cap = ''
  }
  $pid1 = @((Ours) | ForEach-Object { $_.Id }) -join ','
  Note '3 App' 'Settings > Pages: a mesma janela do principio ao fim' (Ok ($pid0 -eq $pid1)) "processos $pid0 > $pid1"
}

# ---------- the update check (1.1.0): a local Worker (wrangler dev), then the Worker down: GitHub ----------
# SRT_UPDATE_URL only counts in a dev build (Debug or PRIVADO, Updater.WorkerInUse), so this needs the exe of this checkout.
$WorkerPort = 8799
function Worker-Start {
  $wdir = Join-Path $Repo 'worker\stats'; $st = Join-Path $Out 'worker-local'
  New-Item -ItemType Directory -Force -Path $st | Out-Null
  # wrangler dev refuses a main module with constants exported next to the handler (DAILY_ROWS...): a one-line entry that only
  # passes the handler on, kept in the results folder, so worker/ stays as it is
  $src = ((Join-Path $wdir 'src\index.js') -replace '\\', '/')
  [IO.File]::WriteAllText((Join-Path $st 'entry.mjs'), "import w from '$src';`nexport default w;`n", (New-Object System.Text.UTF8Encoding $false))
  $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
  $sql = "CREATE TABLE IF NOT EXISTS release_tags (ch TEXT PRIMARY KEY, tag TEXT, at INTEGER NOT NULL) WITHOUT ROWID;`nCREATE TABLE IF NOT EXISTS update_checks (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID;`nINSERT OR REPLACE INTO release_tags (ch, tag, at) VALUES ('stable', 'v9.9.9', $now), ('test', NULL, $now);`n"
  [IO.File]::WriteAllText((Join-Path $st 'seed.sql'), $sql, (New-Object System.Text.UTF8Encoding $false))
  $cfg = Join-Path $wdir 'wrangler.jsonc'
  $d = Run-Logged 'worker-local-d1' 'cmd.exe' "/c wrangler d1 execute cs2ipc-stats --local --config `"$cfg`" --persist-to `"$st`" --file `"$st\seed.sql`"" @{ WRANGLER_SEND_METRICS = 'false' }
  if ($d.Code -ne 0) { return $null }
  $env:WRANGLER_SEND_METRICS = 'false'
  $p = Start-Process cmd.exe -ArgumentList "/c wrangler dev `"$st\entry.mjs`" --config `"$cfg`" --local --ip 127.0.0.1 --port $WorkerPort --persist-to `"$st`" > `"$Out\worker-local.log`" 2>&1" -WindowStyle Hidden -PassThru
  $up = Wait-For { try { (Invoke-WebRequest "http://127.0.0.1:$WorkerPort/v1/latest?ch=stable" -UseBasicParsing -TimeoutSec 2).Content } catch { $null } } 90
  if (-not $up) { Worker-Stop $p; return $null }
  return $p
}
function Worker-Stop($p) { if ($p) { & taskkill /T /F /PID $p.Id 2>$null | Out-Null; Start-Sleep 2 } }
function Worker-Hits { $f = Join-Path $Out 'worker-local.log'; if (Test-Path $f) { @(Select-String -Path $f -Pattern 'GET /v1/latest' -ErrorAction SilentlyContinue).Count } else { 0 } }

function Test-Update {
  $name = 'Procura de atualizacoes: Worker local e Worker em baixo'
  if (-not $HasRepo) { Note '3 App' $name 'SALTADO' 'sem o repo neste PC (o Worker local precisa de worker/stats); o exe final usa o Worker real, ver o Log'; return }
  if ((Get-Item (Join-Path $AppDir 'Pickroute.exe')).VersionInfo.ProductVersion -notmatch '\+dev') { Note '3 App' $name 'SALTADO' 'o exe nao e de desenvolvimento: SRT_UPDATE_URL so conta no Debug e no PRIVADO'; return }
  if (-not (Get-Command wrangler -ErrorAction SilentlyContinue)) { Note '3 App' $name 'SALTADO' 'sem o wrangler neste PC (npm i -g wrangler@4.101.0)'; return }
  if ((Ours).Count -gt 0) { [void](Close-App 'Turn off and close') }
  $wp = Worker-Start
  if (-not $wp) { Note '3 App' 'Atualizacoes: Worker local (wrangler dev)' 'FALHA' 'o wrangler dev nao arrancou (worker-local-d1.log, worker-local.log)'; return }
  $hits0 = Worker-Hits
  $ago = (Get-Date).AddDays(-1).ToString('yyyy-MM-ddTHH:mm:ss')
  $reset = @{ CheckUpdates = $true; CountUpdateCheck = $true; LastGithubCheck = $ago; LastUpdateCheck = $null; LastDailyCheck = $null; UpdateLatest = $null; UpdateLatestTest = $false; TestVersions = $false }
  try { Edit-Settings $reset } catch { Note '3 App' 'Atualizacoes: preparar o settings.json' 'FALHA' $_.Exception.Message; Worker-Stop $wp; return }
  $t = Get-Date
  if (Start-App @{ SRT_UPDATE_URL = "http://127.0.0.1:$WorkerPort" }) {
    $line = Wait-Log 'Version 9\.9\.9 is available' $t 60
    $btn = Wait-For { $b = ById $script:Win 'UpdateBtn'; if (Shown $b) { $b } } 10
    $cap = Shot $script:Win 'atualizacao-pelo-worker'
    [void](Close-App 'Turn off and close')
    $s = Read-Settings; $hits = (Worker-Hits) - $hits0
    $kept = $s -and $s.LastGithubCheck -and ([datetime]$s.LastGithubCheck).ToString('yyyy-MM-ddTHH:mm:ss') -eq $ago
    Note '3 App' 'Atualizacoes: a procura automatica pergunta ao Worker local' (Ok ([bool]$line -and $hits -ge 1 -and $kept -and [bool]$btn)) "pedidos ao Worker: $hits; Log: $(Cut $line 80); GitHub nao foi perguntado (LastGithubCheck igual): $kept; botao Update: $([bool]$btn)" $cap
  } else { Note '3 App' 'Atualizacoes: Worker local' 'FALHA' 'a janela nao abriu' }
  Worker-Stop $wp
  try { Edit-Settings $reset } catch {}
  $t = Get-Date
  if (Start-App @{ SRT_UPDATE_URL = "http://127.0.0.1:$WorkerPort" }) {
    $line = Wait-Log "the project's server didn't answer \(.*\), so GitHub is asked" $t 60
    Start-Sleep 15
    $fail = Log-Since $t | Where-Object { $_ -match 'Update check failed' } | Select-Object -First 1
    [void](Close-App 'Turn off and close')
    $s = Read-Settings
    $asked = $s -and $s.LastGithubCheck -and ([datetime]$s.LastGithubCheck) -ge $t.AddSeconds(-5)
    Note '3 App' 'Atualizacoes: com o Worker em baixo vai ao GitHub' (Ok ([bool]$line -and $asked)) "Log: $(Cut $line 140); LastGithubCheck desta corrida: $asked$(if ($fail) { ' / ' + (Cut $fail 100) })"
  } else { Note '3 App' 'Atualizacoes: Worker em baixo' 'FALHA' 'a janela nao abriu' }
}

# The real install's SRT_Dados: in C:\Program Files\Pickroute, or in the older folder of a copy that hasn't moved yet
function Real-Data {
  foreach ($d in 'Pickroute', 'CS2 IP Changer') { $p = Join-Path $env:ProgramFiles "$d\SRT_Dados"; if (Test-Path $p) { return $p } }
  Join-Path $env:ProgramFiles 'Pickroute\SRT_Dados'
}

# ---------- the PC that plays CS2 (-Jogo): its real data, two accounts, the ban, Change IP, the switch and the rejoin ----------
function Phase-Jogo {
  $real = Real-Data
  if (-not (Test-Path (Join-Path $real 'settings.json'))) { Note '4 Jogo' 'Dados da instalacao real' 'FALHA' "nao ha $real\settings.json"; return }
  if ((Ours).Count -gt 0) { [void](Close-App 'Turn off and close') }
  New-DataFolder $real 'antes-jogo'
  # a copy: Configs off (nothing copied between the accounts), names hidden in the captures, the X closes, no protection by itself
  try { Edit-Settings @{ PartConfigs = $false; StreamerMode = $true; CloseToTray = $false; ProtectOnStart = $false } }
  catch { Note '4 Jogo' 'Copia dos dados dele' 'FALHA' ('o settings.json nao se deixou mudar, o passo parou: ' + $_.Exception.Message); return }
  Note '4 Jogo' 'Copia dos dados dele' 'OK' "de $real, com Configs desligado e os nomes escondidos (so nesta copia)"
  $t0 = Get-Date
  if (-not (Start-App)) { Note '4 Jogo' 'Arranque com os dados dele' 'FALHA' 'a janela nao abriu'; return }
  $caps = foreach ($nav in 'NavNet', 'NavServers', 'NavRegions', 'NavAccounts', 'NavProfiles', 'NavLog', 'NavSettings') { Page $nav; Shot $script:Win "dele-$($nav.Substring(3).ToLower())" }
  Note '4 Jogo' 'Todas as paginas com os dados dele (nomes escondidos)' 'VER' 'Configs fica fora da barra nesta copia' ($caps -join ';')
  # CS2 opened without -condebug, or with it but its console.log somewhere the app doesn't read
  $condebug = Log-Since $t0 | Where-Object { $_ -match 'CS2 was started without -condebug|the console\.log the app reads isn''t growing' } | Select-Object -First 1
  [void](Ask 'No Steam, entra com a conta BANIDA (a que tem ban no servidor em rotacao). Se ja estiver, carrega so Enter.')
  Page 'NavNet'
  if ((State) -notmatch '^Protected') { [void](Click (ById $script:Win 'TurnOnBtn')) }
  $on = Wait-For { $x = State; if ($x -match '^Protected') { $x } } 120
  Note '4 Jogo' 'Protecao ligada com o telemovel' (Ok ([bool]$on)) "topo: $(State)" (Shot $script:Win 'jogo-protegido')
  if (-not $on) { return }
  $ip0 = Wait-For { $x = Text (ById $script:Win 'EgressIp'); if ($x -match '^\d+\.\d+\.\d+\.\d+$') { $x } } 30
  $t1 = Get-Date
  [void](Ask 'Na app de teste (Pickroute teste), em Servers, carrega Join no servidor em rotacao onde essa conta esta banida. Espera ate o CS2 mostrar o ban (ou ser expulso) e depois volta aqui.')
  $ban = Wait-Log 'You were banned from|marked as banned on|banned the IP you have now' $t1 30
  Note '4 Jogo' 'A app ve o ban no servidor' (Ok ([bool]$ban)) $(if ($ban) { Cut $ban } elseif ($condebug) { 'o CS2 nao escreve o console.log: ' + (Cut $condebug 120) } else { 'nenhuma linha de ban no Log' }) ((Shot-Screen 'jogo-ban') + ';' + (Shot $script:Win 'jogo-ban-app'))
  # Change IP & rejoin: a new IP, and with the account banned on that server the next account (MainWindow.Kick.cs)
  Page 'NavNet'
  $t2 = Get-Date
  $rej = ById $script:Win 'RejoinBtn'
  if (-not (Shown $rej)) { Note '4 Jogo' 'Change IP & rejoin' 'FALHA' 'o botao nao esta a vista na Connection' (Shot $script:Win 'jogo-sem-rejoin'); return }
  [void](Click $rej)
  $switch = Wait-Log 'is banned on .*, so the rejoin also switches account|log in to ' $t2 60
  $ip1 = Wait-For { $x = Text (ById $script:Win 'EgressIp'); if ($x -match '^\d+\.\d+\.\d+\.\d+$' -and $x -ne $ip0) { $x } } 180
  Note '4 Jogo' 'Change IP: IP novo pelo telemovel' (Ok ([bool]$ip1)) ("{0} > {1} em {2:N0} s" -f $ip0, $ip1, ((Get-Date) - $t2).TotalSeconds)
  Note '4 Jogo' 'Troca para a outra conta' (Ok ([bool]$switch)) (Cut $switch)
  $cs2 = Wait-For { Get-Process cs2 -ErrorAction SilentlyContinue } 300
  $in = Ask 'O CS2 voltou a entrar no servidor com a OUTRA conta (sem ban)? Espera ate estares dentro do servidor ou ate ver que falhou.' -YesNo
  $lines = Log-Since $t2 | Where-Object { $_ -match 'rejoin|Rejoin|log in to|Joining|joined' } | Select-Object -First 4 | ForEach-Object { Cut $_ 120 }
  Note '4 Jogo' 'Rejoin no servidor com a outra conta' (Ok ($in -and [bool]$cs2)) ("ele: $(if ($in) { 'entrou' } else { 'nao entrou' }) / " + ($lines -join ' / ')) ((Shot-Screen 'jogo-rejoin') + ';' + (Shot $script:Win 'jogo-rejoin-app'))
  [void](Ask 'Sai do servidor e fecha o CS2 (o Steam pode ficar aberto).')
  Page 'NavNet'; [void](Click (ById $script:Win 'TurnOffBtn')); Confirm-TurnOff
  $off = Wait-For { $x = State; if ($x -and $x -notmatch '^Protected') { $x } } 60
  Note '4 Jogo' 'Desligar a protecao no fim' (Ok ([bool]$off)) "topo: $(State)"
  [void](Close-App 'Turn off and close')
  Save-Log 'jogo'
}

function Phase-App([string]$exe) {
  if (Get-Process Pickroute, CS2IPChanger -ErrorAction SilentlyContinue) { Note '3 App' 'Arranque' 'SALTADO' 'a app ja esta aberta (instancia unica): fecha-a (Quit no icone ao pe do relogio) e corre outra vez'; return }
  New-Item -ItemType Directory -Force -Path $AppDir | Out-Null
  New-DataFolder $null 'anterior'
  Copy-Item $exe (Join-Path $AppDir 'Pickroute.exe') -Force
  $mine = Join-Path (Real-Data) 'servers.json'
  if (Test-Path $mine) { New-Item -ItemType Directory -Force -Path $DataDir | Out-Null; Copy-Item $mine $DataDir }   # the real server list, a copy
  $rulesBefore = Rules
  $taskFile = Save-Task
  $script:T0 = Get-Date

  try {
    # SMOKE 1 (and the stats notice of 1.1.0, at this first start of a new data folder)
    if (-not (Start-App)) { Note '3 App' 'SMOKE 1: arranque' 'FALHA' 'a janela principal nao apareceu em 90 s'; return }
    $s = Wait-For { $x = State; if ($x -and $x -notmatch 'Checking') { $x } } 30
    Note '3 App' 'SMOKE 1: arranque com a protecao desligada' (Ok ($s -and $s -notmatch '^Protected')) "topo: $s" (Shot $script:Win 'arranque')
    Page 'NavNet'   # the phone's state is on the Connection page (a hidden page is not in the tree)
    $phone = Wait-For { $x = Text (ById $script:Win 'PhoneState'); if ($x -and $x -notmatch 'Searching') { $x } } 30
    $noPhone = (-not $phone) -or $phone -match 'No phone|not found|Plug'

    # SMOKE 5 (privacy, no account touched); pressed as a person does, so the switch's own Click runs
    Page 'NavSettings'
    $opt = ById $script:Win 'OptStreamer'
    if ($opt) {
      $before = Toggled $opt; [void](Press $opt); $mid = Toggled (ById $script:Win 'OptStreamer'); Page 'NavAccounts'; $cap = Shot $script:Win 'contas-nomes-escondidos'
      Page 'NavSettings'; [void](Press (ById $script:Win 'OptStreamer')); $after = Toggled (ById $script:Win 'OptStreamer')
      Note '3 App' 'SMOKE 5: Hide usernames liga e desliga' (Ok ($mid -ne $before -and $after -eq $before)) "antes $before, ligado $mid, depois $after" $cap
    } else { Note '3 App' 'SMOKE 5: Hide usernames' 'FALHA' 'OptStreamer nao encontrado' }

    # 1.1.0: privacy, Regions through the home connection, the notification area menu
    Test-Privacy
    Test-Diagnostics
    Test-Connection 'pela casa'
    Test-Closest3 'pela casa'
    Test-LeaveMidway
    Test-Tray

    if ($noPhone) {
      Note '3 App' 'SMOKE 2, 3, 8, 9 e 17 e o teste da ligacao pelo telemovel' 'SALTADO' "sem telemovel ligado ($phone)" (Shot $script:Win 'sem-telemovel')
    } else {
      # SMOKE 2
      Page 'NavNet'
      [void](Click (ById $script:Win 'TurnOnBtn'))
      $on = Wait-For { $x = State; if ($x -match '^Protected') { $x } } 90
      Note '3 App' 'SMOKE 2: ligar a protecao com o telemovel' (Ok ([bool]$on)) "topo: $(State) / telemovel: $phone" (Shot $script:Win 'protegido')
      if ($on) {
        # SMOKE 3
        $ip0 = Wait-For { $x = Text (ById $script:Win 'EgressIp'); if ($x -match '^\d+\.\d+\.\d+\.\d+$') { $x } } 30
        $t0 = Get-Date; [void](Click (ById $script:Win 'ChangeIpBtn'))
        $ip1 = Wait-For { $x = Text (ById $script:Win 'EgressIp'); if ($x -match '^\d+\.\d+\.\d+\.\d+$' -and $x -ne $ip0) { $x } } 150
        Note '3 App' 'SMOKE 3: Change IP da um IP novo' (Ok ([bool]$ip1)) ("{0} > {1} em {2:N0} s" -f $ip0, $ip1, ((Get-Date) - $t0).TotalSeconds) (Shot $script:Win 'ip-novo')
        # 1.1.0: Regions > Test each region through the phone, and Closest 3 after it
        Test-Connection 'pelo telemovel'
        Test-Closest3 'pelo telemovel'
        # SMOKE 4
        Page 'NavServers'
        if (Test-Path (Join-Path $DataDir 'servers.json')) {
          [void](Click (ById $script:Win 'QueryBtn')); Start-Sleep 20
          $list = ById $script:Win 'ServerList'
          $rows = if ($list) { $list.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition).Count } else { 0 }
          Note '3 App' 'SMOKE 4: Servers > Refresh all' (Ok ($rows -gt 0)) "$rows linhas" (Shot $script:Win 'servidores')
          if ($Jogo -and $rows -gt 0) {
            $join = ByName $list 'Join'
            if (Click $join) {
              $cs2 = Wait-For { Get-Process cs2 -ErrorAction SilentlyContinue } 150
              $full = ''
              if ($cs2) { Start-Sleep 40; $full = Shot-Screen 'cs2'
                [void]$cs2.CloseMainWindow(); if (-not (Wait-For { $cs2.Refresh(); $cs2.HasExited } 30)) { Stop-Process -Id $cs2.Id } }
              Note '3 App' 'SMOKE 4: Join abre o CS2 e entra pelo telemovel' (Ok ([bool]$cs2)) 'o CS2 fechado ao fim de 40 s' $full
            } else { Note '3 App' 'SMOKE 4: Join' 'FALHA' 'botao Join nao encontrado' }
          }
        } else { Note '3 App' 'SMOKE 4: Servers' 'SALTADO' 'sem servers.json na app instalada para copiar' }
        # SMOKE 8
        Page 'NavNet'; [void](Click (ById $script:Win 'TurnOffBtn')); Confirm-TurnOff
        $off = Wait-For { $x = State; if ($x -and $x -notmatch '^Protected') { $x } } 60
        Note '3 App' 'SMOKE 8: desligar a protecao' (Ok ([bool]$off)) "topo: $(State)" (Shot $script:Win 'desligado')
        # SMOKE 9
        [void](Click (ById $script:Win 'TurnOnBtn')); [void](Wait-For { (State) -match '^Protected' } 90)
        $closed = Close-App 'Turn off and close'
        Start-Sleep 3; $left = Rules
        Note '3 App' 'SMOKE 9: fechar com a protecao ligada e tirar tudo' (Ok ($closed -and $left -le $rulesBefore)) "fechou: $closed, regras da app na Firewall: $left (antes: $rulesBefore)"
        # SMOKE 17
        if (Start-App) {
          [void](Click (ById $script:Win 'TurnOnBtn')); $on2 = Wait-For { (State) -match '^Protected' } 90
          $kept = Close-App 'Keep and close'; $during = Rules
          $after = Restore-Test $rulesBefore
          Note '3 App' 'SMOKE 17: --restore depois de fechar com Keep' (Ok ($on2 -and $during -gt 0 -and $after -le $rulesBefore)) "regras com Keep: $during, depois do --restore: $after"
        }
      }
    }
    if ((Ours).Count -gt 0) { [void](Close-App 'Turn off and close') }

    # SMOKE 14: every page in each language, for cut text
    foreach ($lang in 'en', 'pt-BR', 'es', 'ru', 'tr', 'de', 'pl') {
      if (-not (Start-App @{ SRT_LANG = $lang })) { Note '3 App' "SMOKE 14: $lang" 'FALHA' 'a janela nao abriu'; continue }
      $caps = foreach ($nav in 'NavNet', 'NavServers', 'NavRegions', 'NavAccounts', 'NavConfigs', 'NavProfiles', 'NavLog', 'NavSettings') { Page $nav; Shot $script:Win "$lang-$($nav.Substring(3).ToLower())" }
      [void](Close-App 'Turn off and close')
      Note '3 App' "SMOKE 14: as 8 paginas em $lang" 'VER' 'capturas para procurar texto cortado ou ingles' ($caps -join ';')
    }

    # 1.1.0: the update check (local Worker, then down), Pick my regions and Settings > Pages in a new data folder
    Test-Update
    Test-PickMyRegions
    if ((Ours).Count -gt 0) { [void](Close-App 'Turn off and close') }
    Save-Log 'novo'

    if ($Jogo) { Phase-Jogo }
  } catch {
    Note '3 App' 'Erro' 'FALHA' ($_.Exception.Message + ' (linha ' + $_.InvocationInfo.ScriptLineNumber + ')')
  } finally {
    foreach ($p in (Ours)) { try { $p.Kill() } catch {} }
    Save-Log 'fim'
    $end = Restore-Test $rulesBefore
    foreach ($p in (Ours)) { try { $p.Kill() } catch {} }   # never a copy of the app left open
    Note '3 App' 'Fim: --restore e Firewall sem regras da app' (Ok ($end -le $rulesBefore)) "regras da app: $end (antes do teste: $rulesBefore)"
    Put-Task $taskFile
    # the regions rule of the real install also went with --restore; the installed app puts it back when it opens
    Note '3 App' 'Fim: regioes da instalacao real' 'VER' 'abre a app instalada uma vez antes de jogar: ela repoe o bloqueio de regioes que o --restore do teste tirou'
  }
}

# What no script can do; in the report under its own heading
$AMao = @(
  '10 e 18: atualizar a partir de uma versao instalada (o botao Update, download, SHA-256, assinatura e reinicio).',
  '11 e 16: primeiro arranque a partir dos Downloads (janela Install) e o SmartScreen.',
  '12 e 13: os passos do Phone setup no ecra do telemovel (depuracao USB, a pergunta de confianca).',
  '19: um crash a serio (crash.txt e o aviso no arranque seguinte).',
  '20 e 21: site e README depois do push.',
  'Bandeja: o icone ao pe do relogio com o rato (o guiao abre o menu com a mensagem do icone, nao com um clique de verdade).',
  'Teclas de atalho (Next account, Change IP & rejoin) dentro do jogo.',
  'What the app contacts: ler a lista na captura (o texto nao chega a UI Automation).',
  'Sem o -Jogo: o ban, a troca de conta e o rejoin (so no PC do CS2).')

function Report {
  $rows = @(Get-Content $Res -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
  $n = @{}; foreach ($r in $rows) { $n[$r.estado] = 1 + [int]$n[$r.estado] }
  $sum = ($n.Keys | Sort-Object | ForEach-Object { "$($n[$_]) $_" }) -join ', '
  $what = if ($HasRepo) { "Repo em $(git -C $Repo rev-parse --short HEAD)" } else { "Sem repo neste PC ($env:COMPUTERNAME)" }
  $md = New-Object System.Collections.Generic.List[string]
  $md.Add("# Teste automatico, $(Get-Date -Format 'yyyy-MM-dd HH:mm')$(if ($Jogo) { ', PC do CS2 (-Jogo)' })"); $md.Add('')
  $md.Add("$what. Resultado: $sum."); $md.Add('')
  $md.Add('| Fase | Passo | Estado | Detalhe |'); $md.Add('|---|---|---|---|')
  foreach ($r in $rows) { $md.Add("| $($r.fase) | $($r.passo) | **$($r.estado)** | $(($r.detalhe -replace '\|', '/')) |") }
  $md.Add(''); $md.Add('## Fica a mao (docs/SMOKE.md)')
  foreach ($a in $AMao) { $md.Add('- ' + $a) }
  [System.IO.File]::WriteAllLines((Join-Path $Out 'relatorio.md'), $md, (New-Object System.Text.UTF8Encoding $false))
  $esc = { param($s) [System.Net.WebUtility]::HtmlEncode([string]$s) }
  $html = "<!doctype html><meta charset=utf-8><title>Teste automatico</title><style>body{font:14px Segoe UI,sans-serif;background:#0e0c14;color:#eeecf3;margin:24px}td,th{padding:6px 10px;border-bottom:1px solid #302e35;text-align:left;vertical-align:top}.OK{color:#46c58a}.FALHA{color:#ef6461}.SALTADO,.VER{color:#f0a948}img{max-width:620px;display:block;margin:6px 0;border:1px solid #302e35}</style><h1>Teste automatico</h1><p>$(& $esc $sum)</p><table>"
  foreach ($r in $rows) {
    $imgs = ($r.captura -split ';' | Where-Object { $_ } | ForEach-Object { "<img src='$($_ -replace '\\', '/')' loading=lazy>" }) -join ''
    $html += "<tr><td>$(& $esc $r.fase)</td><td>$(& $esc $r.passo)</td><td class='$($r.estado)'>$($r.estado)</td><td>$(& $esc $r.detalhe)$imgs</td></tr>"
  }
  $html += '</table><h2>Fica a mao</h2><ul>' + (($AMao | ForEach-Object { '<li>' + (& $esc $_) + '</li>' }) -join '') + '</ul>'
  [System.IO.File]::WriteAllText((Join-Path $Out 'relatorio.html'), $html, (New-Object System.Text.UTF8Encoding $false))
  Write-Host "`nRelatorio: $(Join-Path $Out 'relatorio.md')  ($sum)"
}

# The results in one zip to bring back (-Jogo, or without the repo): everything but the exe, which is already there
function Pack {
  $zip = "$Out.zip"
  $items = @(Get-ChildItem -LiteralPath $Out | Where-Object { $_.Name -ne 'exe' -and $_.Name -ne 'worker-local' } | ForEach-Object { $_.FullName })
  if ($items.Count -eq 0) { return }
  Compress-Archive -Path $items -DestinationPath $zip -Force
  Write-Host "Zip para entregar: $zip" -ForegroundColor Green
}

if ($Elevado) {
  $first = Lines
  try { Phase-Admin; Phase-App $Exe } catch { Note 'admin' 'Erro' 'FALHA' $_.Exception.Message }
  # The line the launcher waits for: without it the elevated part died before its end
  $mine = Rows $first
  Note '2 Admin' 'Fim da parte elevada' 'OK' "$($mine.Count) passos"
  exit (Exit-Code $mine)
}
$exe = if ($HasRepo -and -not $Exe) { Phase-Code } else { $f = Find-Exe; if ($f) { Note-Exe $f } else { Note '1 Exe' 'Exe para testar' 'FALHA' "nao ha Pickroute.exe ao pe de $PSCommandPath" }; $f }
if (-not $SoCodigo -and $exe -and (Test-Path $exe)) {
  Write-Host 'A pedir o UAC para os testes --admin e a app real...'
  $a = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevado -Out `"$Out`" -Exe `"$exe`""
  if ($Jogo) { $a += ' -Jogo' }
  $before = Lines
  $p = $null; $code = $null
  try { $p = Start-Process powershell -Verb RunAs -ArgumentList $a -PassThru; $p.WaitForExit() }
  catch { Note '2 Admin' 'UAC' 'FALHA' 'o UAC foi recusado: os testes --admin e a app real nao correram' }
  if ($p) {
    try { $code = $p.ExitCode } catch {}
    $theirs = Rows $before
    $end = @($theirs | Where-Object { $_.passo -eq 'Fim da parte elevada' })
    if (-not $end) { Note '2 Admin' 'Fim da parte elevada' 'FALHA' "a parte elevada acabou sem chegar ao fim (codigo $code): os passos que faltam nao correram" }
    elseif ($null -ne $code -and $code -ne (Exit-Code $theirs)) { Note '2 Admin' 'Fim da parte elevada' 'FALHA' "a parte elevada saiu com o codigo $code" }
  }
}
Report
if ($Jogo -or -not $HasRepo) { Pack }
exit (Exit-Code (Rows))
