# Runs inside Windows Sandbox (tools\sandbox\pc-limpo.ps1 starts it): Pickroute as someone who downloads it on a clean Windows sees it.
#  1. Pickroute.exe is copied to Downloads and marked as downloaded from the Internet (Mark of the Web), then opened through the shell
#     as a double-click does: SmartScreen and Windows' own warnings are pictured and answered as a person who wants the app would.
#  2. The Install window, then the installed app's first start: the notices (stats: Don't send), the two doors, Show me around (the
#     tour, every step), Connection > How it works.
#  3. Every page of the sidebar and the groups inside a page, with a picture of each; notices that come up are pictured and closed.
#  4. The app's Log, crash.txt and Windows' application errors are kept, then Settings > Remove Pickroute, with Delete everything picked.
#  5. What Windows had before the app and what it has after Remove, compared: Firewall rules, routes, tasks, services, shortcuts,
#     Program Files, ProgramData, the user's folders and the registry. Anything new that is the app's is a finding.
# The output folder gets relatorio.md, resultados.jsonl, capturas\, logs\ and fim.txt (its first line is the result).
# -Ensaio <Debug Pickroute.exe>: the same walk on this PC without admin and without the Sandbox (no SmartScreen, Install or Remove;
# nothing leaves the PC), to check this script itself. -Fica: the Sandbox isn't shut down at the end.
param([string]$Modo = 'sem-rede', [switch]$Fica, [string]$Ensaio, [string]$Saida = 'C:\Pickroute-saida', [string]$Entrada = 'C:\Pickroute-entrada')
$ErrorActionPreference = 'Stop'
if ($Ensaio) { $Saida = Join-Path $env:TEMP ('pickroute-ensaio-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
New-Item -ItemType Directory -Force -Path $Saida, (Join-Path $Saida 'capturas'), (Join-Path $Saida 'logs') | Out-Null
Set-Content -Path (Join-Path $Saida 'comecou.txt') -Value (Get-Date -Format o) -Encoding UTF8
$Res = Join-Path $Saida 'resultados.jsonl'
$T0 = Get-Date
try { Start-Transcript -Path (Join-Path $Saida 'logs\guiao.txt') -Force | Out-Null } catch {}

# gravidade: alta (stops someone from using the app or leaves something behind), media (works, but wrong or confusing), baixa
function Note([string]$fase, [string]$passo, [string]$estado, [string]$detalhe = '', [string]$captura = '', [string]$gravidade = '') {
  $o = [ordered]@{ fase = $fase; passo = $passo; estado = $estado; gravidade = $gravidade; detalhe = $detalhe; captura = $captura; hora = (Get-Date -Format 'HH:mm:ss') }
  Add-Content -Path $Res -Value (ConvertTo-Json $o -Compress) -Encoding UTF8
  Write-Host ('{0,-6} {1}  {2}' -f $estado, $passo, (Cut $detalhe 160))
}
function Ok([bool]$b) { if ($b) { 'OK' } else { 'FALHA' } }
function Cut([string]$s, [int]$n = 300) { if (-not $s) { return '' }; $s = ($s -replace '\s+', ' ').Trim(); if ($s.Length -gt $n) { $s.Substring(0, $n) + '...' } else { $s } }

$Admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $Ensaio -and -not $Admin -and -not ($args -contains '--elevado')) {
  # The Sandbox's user is an admin; a LogonCommand without the admin token starts this again with it (UI Automation can't drive an
  # admin window from a process without admin rights)
  try {
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Minimized', '-File', $PSCommandPath, '-Modo', $Modo)
    if ($Fica) { $a += '-Fica' }
    Start-Process powershell.exe -Verb RunAs -ArgumentList ($a + '--elevado')
    exit 0
  } catch { Note '0 Ambiente' 'Guiao com admin' 'FALHA' "o guiao nao conseguiu admin dentro do Sandbox: $($_.Exception.Message)" '' 'alta' }
}

# ---------- UI Automation and pictures ----------
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class PcW {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  // A real left click at a point of the screen (per-monitor DPI, the points UI Automation gives), the window in front first
  public static void ClickAt(IntPtr h, int x, int y) {
    var old = SetThreadDpiAwarenessContext(new IntPtr(-4));
    try {
      keybd_event(0x87, 0, 0, UIntPtr.Zero); keybd_event(0x87, 0, 2, UIntPtr.Zero);   // F24: lets this process bring a window up
      SetForegroundWindow(h); System.Threading.Thread.Sleep(250);
      SetCursorPos(x, y); System.Threading.Thread.Sleep(120);
      mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
    } finally { SetThreadDpiAwarenessContext(old); }
  }
  // Under the other windows and out of the way, without taking the focus (-Ensaio, on a PC someone is using)
  public static void Back(IntPtr h, int x, int y) { SetWindowPos(h, new IntPtr(1), x, y, 0, 0, 0x1 | 0x10); }
}
'@
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
function Cond($prop, $val) { New-Object System.Windows.Automation.PropertyCondition($prop, $val) }
function ById($root, [string]$id) { if ($root) { try { $root.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty $id)) } catch { $null } } }
function Text($el) { if ($el) { try { "$($el.Current.Name)" } catch { '' } } else { '' } }
function Shown($el) { if (-not $el) { return $false }; try { -not $el.Current.IsOffscreen -and $el.Current.IsEnabled } catch { $false } }
function Click($el) {
  if (-not $el) { return $false }
  $pat = $null
  try {
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke(); return $true }
    if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) { $pat.Select(); return $true }
    if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { $pat.Toggle(); return $true }
  } catch {}
  $false
}
# A click as the mouse does it (Settings' sections, as a person picks them). Only inside the Sandbox: on a PC in use (-Ensaio) it
# would move the mouse and take the focus, so there it is UI Automation's Select
function Click-Real($el, $win) {
  if ($Ensaio) { return $false }
  try {
    $r = $el.Current.BoundingRectangle
    if ($r.IsEmpty) { return $false }
    [PcW]::ClickAt([IntPtr]$win.Current.NativeWindowHandle, [int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
    Start-Sleep -Milliseconds 300
    $true
  } catch { $false }
}
function Wait-For([scriptblock]$test, [int]$seconds) {
  $t = Get-Date
  while (((Get-Date) - $t).TotalSeconds -lt $seconds) { $r = & $test; if ($r) { return $r }; Start-Sleep -Milliseconds 400 }
  $null
}
# Every text of a window, for the report (what a person reads there)
function Texts($root, [int]$min = 1) {
  if (-not $root) { return '' }
  try { (@($root.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Text))) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -and $_.Length -ge $min }) -join ' / ' } catch { '' }
}

$script:Shot = 0
function Save-Bmp($bmp, [string]$name) {
  $script:Shot++
  $file = 'capturas\{0:D3}-{1}.png' -f $script:Shot, ($name -replace '[^\w-]+', '-').Trim('-').ToLower()
  $bmp.Save((Join-Path $Saida $file), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  $file
}
# A window as it is drawn (PrintWindow with PW_RENDERFULLCONTENT): no need to bring it to the front, and nothing else in the picture
function Shot($el, [string]$name) {
  if (-not $el) { return '' }
  try {
    $h = [IntPtr]$el.Current.NativeWindowHandle
    if ($h -eq [IntPtr]::Zero) { return '' }
    $r = New-Object PcW+RECT; [void][PcW]::GetWindowRect($h, [ref]$r)
    $w = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
    if ($w -le 0 -or $hh -le 0) { return '' }
    $bmp = New-Object System.Drawing.Bitmap $w, $hh
    $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    $ok = [PcW]::PrintWindow($h, $dc, 2)
    $g.ReleaseHdc($dc); $g.Dispose()
    if (-not $ok) { $bmp.Dispose(); $script:ShotErr = "PrintWindow falhou ($name)"; return '' }
    Save-Bmp $bmp $name
  } catch { $script:ShotErr = "$name`: $($_.Exception.Message)"; '' }
}
# The whole screen: Windows' own windows (SmartScreen, a question of Windows). Only inside the Sandbox, never on a PC someone uses
function Shot-Screen([string]$name) {
  if ($Ensaio) { return '' }
  try {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size); $g.Dispose()
    Save-Bmp $bmp $name
  } catch { '' }
}

# Names a person reads, in every language of the app (textos.json, written by pc-limpo.ps1 from src\Lang); English without it
$Textos = @{}
$tf = Join-Path $Saida 'textos.json'
if (Test-Path $tf) { $j = [IO.File]::ReadAllText($tf, [Text.Encoding]::UTF8) | ConvertFrom-Json; foreach ($p in $j.PSObject.Properties) { $Textos[$p.Name] = @($p.Value) } }
function Names([string]$en) { if ($Textos.ContainsKey($en)) { @($en) + $Textos[$en] } else { @($en) } }
function ByNames($root, [string[]]$names, $type = $null) {
  foreach ($n in $names) {
    $c = Cond $AE::NameProperty $n
    if ($type) { $c = New-Object System.Windows.Automation.AndCondition($c, (Cond $AE::ControlTypeProperty $type)) }
    try { $e = $root.FindFirst($TS::Descendants, $c); if ($e) { return $e } } catch {}
  }
  $null
}

# ---------- where things are ----------
$Downloads = Join-Path $env:USERPROFILE 'Downloads'
$InstallDir = Join-Path $env:ProgramFiles 'Pickroute'
$PdDir = Join-Path $env:ProgramData 'Pickroute'
if ($Ensaio) {
  $AppDir = Join-Path $Saida 'app'
  New-Item -ItemType Directory -Force -Path (Join-Path $AppDir 'SRT_Dados') | Out-Null
  Get-ChildItem (Split-Path -Parent $Ensaio) | Where-Object { $_.Name -ne 'SRT_Dados' } | Copy-Item -Destination $AppDir -Recurse -Force
  [IO.File]::WriteAllText((Join-Path $AppDir 'SRT_Dados\settings.json'), '{ "StreamerMode": true }', (New-Object System.Text.UTF8Encoding $false))
} else { $AppDir = $InstallDir }
$DataDir = Join-Path $AppDir 'SRT_Dados'

# Only copies started by this run, from the folders it put the app in: on a PC in use (-Ensaio) other copies of the app may run too
$OurDirs = if ($Ensaio) { @($AppDir) } else { @($Downloads, $InstallDir, $PdDir) }
function Ours {
  @(Get-Process Pickroute -ErrorAction SilentlyContinue | Where-Object {
      $path = try { $_.Path } catch { '' }
      $start = try { $_.StartTime } catch { [datetime]::MinValue }
      $path -and $start -ge $T0 -and @($OurDirs | Where-Object { $path.StartsWith($_.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
    })
}
$script:Placed = @{}
function App-Windows {
  $list = @()
  foreach ($p in (Ours)) {
    try { $ws = @($AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $p.Id))) } catch { $ws = @() }
    foreach ($w in $ws) {
      if ($Ensaio) {
        # On a PC in use: each window goes under the others on the second screen (or where it is), the first time it is seen
        $h = $w.Current.NativeWindowHandle
        if ($h -and -not $script:Placed.ContainsKey($h)) {
          $script:Placed[$h] = 1
          $o = [System.Windows.Forms.Screen]::AllScreens | Where-Object { -not $_.Primary } | Select-Object -First 1
          if ($o) { [PcW]::Back([IntPtr]$h, $o.WorkingArea.X + 20, $o.WorkingArea.Y + 20) } else { [PcW]::Back([IntPtr]$h, 0, 0) }
        }
      }
      $list += $w
    }
  }
  $list
}
function Main-Window { foreach ($w in App-Windows) { if (ById $w 'NavSettings') { return $w } }; $null }

# ---------- the app's Log, crash.txt and Windows' application errors ----------
$script:LogSeen = 0
function Log-Lines {
  $f = Join-Path $DataDir 'registo.log'
  if (-not (Test-Path $f)) { return ,@() }
  try { $fs = [IO.File]::Open($f, 'Open', 'Read', [IO.FileShare]'ReadWrite, Delete'); $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8); $all = $sr.ReadToEnd(); $sr.Close() } catch { return ,@() }
  ,@($all -split "`r?`n" | Where-Object { $_ })
}
# Errors and warnings the Log got since the last look, noted against the step they came on
$script:Problems = New-Object System.Collections.Generic.List[string]
function Log-Check([string]$where) {
  $lines = Log-Lines
  for ($i = $script:LogSeen; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '\[(Error|Warn)\]') { $script:Problems.Add("$where`t$($lines[$i])") }
  }
  $script:LogSeen = $lines.Count
  $crash = Join-Path $DataDir 'crash.txt'
  if ((Test-Path $crash) -and -not $script:CrashNoted) {
    $script:CrashNoted = $true
    Note '5 Log' "Erro da app ($where)" 'FALHA' (Cut (Get-Content $crash -Raw -Encoding UTF8) 600) '' 'alta'
  }
}
function Save-Logs([string]$tag) {
  foreach ($n in 'registo.log', 'crash.txt', 'settings.json') {
    $f = Join-Path $DataDir $n
    if (Test-Path $f) { try { Copy-Item $f (Join-Path $Saida "logs\$tag-$n") -Force } catch {} }
  }
}

# ---------- what Windows has: before the app and after Remove ----------
function Names-In([string]$dir, [int]$depth = 0) {
  if (-not (Test-Path $dir)) { return @() }
  try { @(Get-ChildItem -LiteralPath $dir -Force -Recurse -Depth $depth -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }) } catch { @() }
}
function Keys-In([string]$key) { try { @(Get-ChildItem -LiteralPath $key -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }) } catch { @() } }
function Values-In([string]$key) { try { $p = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue; if ($p) { @($p.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' } | ForEach-Object { "$key\$($_.Name)=$($_.Value)" }) } else { @() } } catch { @() } }
# A list Windows has to give (Firewall rules, routes, tasks): when it can't, that is a FALHA, never an empty list read as "nothing
# there". The list (maybe empty), or $null when it failed
function Must([string]$what, [scriptblock]$get) {
  try { $ErrorActionPreference = 'Stop'; return ,@(& $get) }
  catch { Note '0 Ambiente' "Ler $what" 'FALHA' "o Windows nao deu a lista: $($_.Exception.Message)" '' 'alta'; return $null }
}
function Snapshot {
  $s = [ordered]@{}
  $s['regra da Firewall'] = Must 'as regras da Firewall' { Get-NetFirewallRule | ForEach-Object { $_.DisplayName } }
  $s['rota'] = Must 'as rotas' { Get-NetRoute | ForEach-Object { "$($_.DestinationPrefix) via $($_.NextHop) (if $($_.InterfaceIndex))" } }
  $s['tarefa'] = Must 'as tarefas' { Get-ScheduledTask | ForEach-Object { $_.TaskPath + $_.TaskName } }
  $s['servico'] = @(Get-Service -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
  $s['processo'] = @(Get-Process -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
  $files = @()
  foreach ($d in $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData, $env:LOCALAPPDATA, $env:APPDATA, $env:TEMP, $Downloads) { $files += Names-In $d 0 }
  foreach ($d in (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu'), (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu'),
    [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory'), (Join-Path $env:TEMP '.net')) { $files += Names-In $d 4 }
  $s['ficheiro ou pasta'] = $files
  $reg = @()
  foreach ($k in 'HKLM:\SOFTWARE', 'HKLM:\SOFTWARE\WOW6432Node', 'HKCU:\Software', 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall',
    'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall', 'HKCU:\Software\Classes') { $reg += Keys-In $k }
  foreach ($k in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run') { $reg += Values-In $k }
  $s['registo do Windows'] = $reg
  $s
}
# What the app's own is: its name, the old name, its exe, its unpacked files, adb (the phone tool it starts)
$OursRe = '(?i)pickroute|cs2 ?ip ?changer|serverroutetool|\\\.net\\|^adb$'

# ---------- 0. the Windows inside ----------
$os = Get-CimInstance Win32_OperatingSystem
$net = try { [bool](Resolve-DnsName github.com -ErrorAction Stop -QuickTimeout) } catch { $false }
$dotnet = @(Get-ChildItem (Join-Path $env:ProgramFiles 'dotnet\shared') -Directory -ErrorAction SilentlyContinue | ForEach-Object { $_.Name + ' ' + ((Get-ChildItem $_.FullName -Directory | ForEach-Object Name) -join ',') })
Note '0 Ambiente' 'Windows dentro do Sandbox' 'VER' ("{0} {1}, idioma {2}, admin: {3}, Internet: {4}, .NET instalado: {5}" -f $os.Caption, $os.Version, (Get-Culture).Name, $Admin, $net, $(if ($dotnet) { $dotnet -join '; ' } else { 'nenhum' }))
if ($Modo -eq 'com-rede' -and -not $net -and -not $Ensaio) { Note '0 Ambiente' 'Internet no modo com-rede' 'FALHA' 'o Sandbox nao chega a github.com: os passos com a Internet nao contam' '' 'media' }
$before = if ($Ensaio) { $null } else { Snapshot }

# ---------- 1. Downloads, Mark of the Web, the double-click ----------
$StartAt = Get-Date
if ($Ensaio) {
  # The app runs one copy at a time on the whole PC: with another copy open this one would only bring that window up
  $m = $null
  $held = try { [System.Threading.Mutex]::TryOpenExisting('Global\CS2IPChanger.Instance', [ref]$m) } catch [System.UnauthorizedAccessException] { $true }
  if ($held) { if ($m) { $m.Dispose() }; Write-Host 'NAO CORREU: outra copia do Pickroute esta aberta (o trinco de uma copia so). Fecha-a e corre outra vez.'; exit 2 }
  $env:SRT_UPDATE_URL = 'http://127.0.0.1:9/'; $env:SRT_TELEMETRY_URL = 'http://127.0.0.1:9/'; $env:SRT_IDEAS_URL = 'http://127.0.0.1:9/'; $env:SRT_CONFIG_URL = 'http://127.0.0.1:9/'
  $psi = New-Object System.Diagnostics.ProcessStartInfo (Join-Path $AppDir 'Pickroute.exe')
  $psi.UseShellExecute = $false; $psi.WorkingDirectory = $AppDir
  [void][System.Diagnostics.Process]::Start($psi)
} else {
  $src = Join-Path $Entrada 'Pickroute.exe'
  $exe = Join-Path $Downloads 'Pickroute.exe'
  New-Item -ItemType Directory -Force -Path $Downloads | Out-Null
  Copy-Item $src $exe -Force
  # What a browser writes on a download (ZoneId 3 = Internet): SmartScreen and Windows' warnings look at it
  Set-Content -LiteralPath $exe -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3`r`nHostUrl=https://github.com/" -Encoding Ascii
  $sig = Get-AuthenticodeSignature $exe
  Note '1 Descarga' 'Pickroute.exe nos Downloads, marcado como vindo da Internet' 'VER' ("versao {0}, {1:N1} MB, assinatura Authenticode: {2}{3}" -f (Get-Item $exe).VersionInfo.ProductVersion, ((Get-Item $exe).Length / 1MB), $sig.Status, $(if ($sig.SignerCertificate) { ' (' + $sig.SignerCertificate.Subject + ')' } else { '' }))
  # A double-click: the shell opens it (ShellExecute, as Explorer does), with SmartScreen and the Attachment Manager in the way
  Start-Process explorer.exe -ArgumentList "`"$exe`""
  # What comes up first: a warning of Windows, the Install window, or nothing
  $seen = @{}
  $t = Get-Date
  while (((Get-Date) - $t).TotalSeconds -lt 120) {
    $installW = $null
    foreach ($w in App-Windows) { if ((ById $w 'OkBtn') -and -not (ById $w 'NavSettings')) { $installW = $w } }
    if ($installW) { break }
    # Windows' windows: SmartScreen ("Windows protected your PC"), the Open File warning, a UAC prompt
    $top = @(); try { $top = @($AE::RootElement.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) } catch {}
    foreach ($w in $top) {
      $pn = ''; try { $pn = (Get-Process -Id $w.Current.ProcessId -ErrorAction Stop).Name } catch {}
      if ($pn -notin 'smartscreen', 'explorer', 'rundll32', 'consent', 'dllhost' -and $w.Current.Name -notmatch 'SmartScreen|Security Warning|Aviso de Seguran|protegeu|protected') { continue }
      if ($pn -eq 'explorer' -and $w.Current.Name -notmatch 'Security Warning|Aviso de Seguran') { continue }
      $key = "$pn|$($w.Current.Name)"
      $more = ByNames $w @('More info', 'Mais informações', 'Mais informacoes')
      $run = ByNames $w @('Run anyway', 'Executar mesmo assim', 'Executar assim mesmo', 'Run', 'Executar') $CT::Button
      if (-not $seen.ContainsKey($key)) {
        $seen[$key] = 1
        $cap = Shot-Screen "windows-$pn"
        Note '1 Descarga' "Windows mostrou '$($w.Current.Name)' ($pn)" 'VER' (Cut (Texts $w 2) 500) $cap $(if ($pn -eq 'smartscreen') { 'media' } else { '' })
      }
      if ($more -and -not $run) { [void](Click $more); Start-Sleep 1; $run = ByNames $w @('Run anyway', 'Executar mesmo assim', 'Executar assim mesmo') $CT::Button; [void](Shot-Screen 'smartscreen-mais-info') }
      if ($run) { [void](Click $run); Start-Sleep 2 }
    }
    Start-Sleep -Milliseconds 700
  }
  if (-not $installW) {
    $cap = Shot-Screen 'sem-janela-install'
    # A box of Windows from the app (MessageBox) has no OkBtn: its words say why it stopped; a UAC prompt is on its own desktop
    $boxes = @(foreach ($w in App-Windows) { Texts $w 2 }) -join ' | '
    $uac = [bool](Get-Process consent -ErrorAction SilentlyContinue)
    Note '2 Instalar' 'A janela Install abre a partir dos Downloads' 'FALHA' ("nada da app apareceu em 2 minutos depois do duplo clique. Copias da app: {0}. Janelas dela: {1}. Pedido de UAC aberto: {2}" -f ((Ours | ForEach-Object { $_.Path }) -join ', '), $boxes, $uac) $cap 'alta'
  } else {
    $cap = Shot $installW 'janela-install'
    Note '2 Instalar' 'A janela Install abre a partir dos Downloads' 'OK' ("'{0}' em {1} s: {2}" -f $installW.Current.Name, [int]((Get-Date) - $StartAt).TotalSeconds, (Cut (Texts $installW) 600)) $cap
    [void](Click (ById $installW 'OkBtn'))
    $tI = Get-Date; $script:InstallAt = $tI
    # The old copy's question can't come here (no SRT_Dados next to the download); any notice of the Install window is noted
    # Installed once a copy runs from Program Files (the first start's notices are answered below)
    $statusText = ''
    [void](Wait-For {
        try { $st = Text (ById $installW 'Status'); if ($st) { $script:statusText = $st } } catch {}
        @(Ours | Where-Object { $_.Path -like "$InstallDir\*" }).Count -gt 0
      } 120)
    $statusText = $script:statusText
    if (Test-Path (Join-Path $InstallDir 'Pickroute.exe')) {
      Note '2 Instalar' 'Install copia para Program Files' 'OK' ("{0} ({1} s){2}" -f (Join-Path $InstallDir 'Pickroute.exe'), [int]((Get-Date) - $tI).TotalSeconds, $(if ($statusText) { ": $statusText" } else { '' }))
    } else {
      Note '2 Instalar' 'Install copia para Program Files' 'FALHA' ("nada em {0}; a janela diz: {1}" -f $InstallDir, (Cut (Texts $installW) 500)) (Shot $installW 'install-falhou') 'alta'
    }
    foreach ($l in (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Pickroute.lnk'), (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Pickroute.lnk')) {
      Note '2 Instalar' "Atalho $(Split-Path -Leaf (Split-Path -Parent $l))\Pickroute.lnk" (Ok (Test-Path $l)) $l '' $(if (-not (Test-Path $l)) { 'media' })
    }
    $u = @(Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue | Where-Object { (Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue).DisplayName -match 'Pickroute' })
    Note '2 Instalar' 'Entrada em Definicoes > Aplicacoes instaladas' (Ok ($u.Count -eq 1)) (($u | ForEach-Object { $p = Get-ItemProperty $_.PSPath; "$($p.DisplayName) $($p.DisplayVersion), $($p.UninstallString)" }) -join '; ') '' $(if ($u.Count -ne 1) { 'media' })
  }
}

# A notice of the app (its own window: OkBtn, OtherBtn), a question inside the main window (DialogOk), the doors and the tour, each
# pictured and noted once, answered as a person who wants to look around: Don't send, Cancel, Show me around, Next
$script:Answered = @{}
$script:TourSteps = 0; $script:DoorsSeen = $false; $script:TourDone = $false
function Answer-Notices([string]$where) {
  $any = $false
  for ($round = 0; $round -lt 12; $round++) {
    $did = $false
    foreach ($w in App-Windows) {
      $isMain = [bool](ById $w 'NavSettings')
      if (-not $isMain) {
        $ok = ById $w 'OkBtn'; $other = ById $w 'OtherBtn'
        if (-not (Shown $ok) -and -not (Shown $other)) { continue }
        $head = Text (ById $w 'Heading')
        $cap = Shot $w "aviso-$head"
        $body = Text (ById $w 'Body')
        $press = if (Shown $other) { $other } else { $ok }
        Note "Aviso ($where)" "'$head'" 'VER' ("{0} > carreguei em '{1}'" -f (Cut $body 400), (Text $press)) $cap
        [void](Click $press); Start-Sleep -Milliseconds 800; $did = $true; break
      }
      $dlgOk = ById $w 'DialogOk'
      if (Shown $dlgOk) {
        $title = Text (ById $w 'DialogTitle')
        $cap = Shot $w "pergunta-$title"
        $cancel = ById $w 'DialogCancel'
        $press = if (Shown $cancel) { $cancel } else { $dlgOk }
        Note "Pergunta ($where)" "'$title'" 'VER' ("{0} > carreguei em '{1}'" -f (Cut (Text (ById $w 'DialogText')) 400), (Text $press)) $cap
        [void](Click $press); Start-Sleep -Milliseconds 800; $did = $true; break
      }
      $tour = ById $w 'DoorTourBtn'
      if ((Shown $tour) -and -not $script:DoorsSeen) {
        $script:DoorsSeen = $true
        Note '3 Primeiro arranque' 'As duas portas' 'VER' (Cut ("{0} | {1} | {2}" -f (Text (ById $w 'DoorRegionsBtn')), (Text (ById $w 'DoorPhoneBtn')), (Text $tour)) 400) (Shot $w 'portas')
        [void](Click $tour); Start-Sleep 1; $did = $true; break
      }
      # The tour's last button is Open Phone setup: on a clean PC it fetches the phone tool (ADB) first, from the Internet. Pictured
      # at once and after a while (the download, or what it says without the Internet), then closed
      $setupClose = ById $w 'SetupCloseBtn'
      if ((Shown $setupClose) -and -not $script:SetupSeen) {
        $script:SetupSeen = $true
        Note '3 Primeiro arranque' 'Phone setup (aberto pelo fim do tour)' 'VER' (Cut ((Text (ById $w 'SetupSummary')) + ' / ' + (Texts (ById $w 'SetupSteps') 2)) 500) (Shot $w 'phone-setup-inicio')
        Start-Sleep -Seconds $(if ($Modo -eq 'com-rede') { 45 } else { 15 })
        Note '3 Primeiro arranque' 'Phone setup depois de esperar' 'VER' (Cut ((Text (ById $w 'SetupSummary')) + ' / ' + (Texts (ById $w 'SetupSteps') 2)) 700) (Shot $w 'phone-setup-depois')
        [void](Click $setupClose); Start-Sleep 1; $did = $true; break
      }
      $next = ById $w 'TourNextBtn'
      if ((Shown $next) -and $script:TourSteps -lt 15) {
        $script:TourSteps++
        # The step's title is a Run (not seen by UI Automation): it is in the picture
        Note '3 Primeiro arranque' "Show me around, passo $($script:TourSteps)" 'VER' (Cut (Text (ById $w 'TourText')) 300) (Shot $w "tour-$($script:TourSteps)")
        # The last step's button says something else (Open Phone setup): -Ensaio answers Later there, so nothing is downloaded
        if ($script:TourSteps -eq 1) { $script:NextName = Text $next }
        $last = $script:TourSteps -gt 1 -and (Text $next) -ne $script:NextName
        if ($last) { Note '3 Primeiro arranque' 'Ultimo passo do tour' 'VER' ("botoes: '{0}' e '{1}'" -f (Text (ById $w 'TourSkipBtn')), (Text $next)) }
        [void](Click $(if ($last -and $Ensaio) { ById $w 'TourSkipBtn' } else { $next })); Start-Sleep 1; $did = $true
        if (-not (Shown (ById $w 'TourNextBtn'))) { $script:TourDone = $true }
        break
      }
    }
    if (-not $did) { break }
    $any = $true
  }
  Log-Check $where
  $any
}

# ---------- 2. the first start: notices, doors, tour ----------
# The stats notice may come before the main window: answered while waiting
# The time to the first window of the copy that runs (the installed one), from its start (the Install click in the Sandbox)
$RunDir = $AppDir
$script:FirstWin = $null
$main = Wait-For {
  if (-not $script:FirstWin -and @(Ours | Where-Object { $_.Path -like "$RunDir\*" -and $_.MainWindowHandle -ne [IntPtr]::Zero }).Count) { $script:FirstWin = Get-Date }
  $null = Answer-Notices 'antes da janela'; Main-Window
} 120
if (-not $main) {
  Log-Check 'primeiro arranque'
  $cap = Shot-Screen 'sem-janela-principal'
  Note '3 Primeiro arranque' 'A janela da app abre' 'FALHA' ("a janela principal nao abriu em 2 minutos; processos: {0}" -f ((Ours | ForEach-Object { "$($_.Id) $($_.Path)" }) -join ', ')) $cap 'alta'
} else {
  $from = if ($script:InstallAt) { $script:InstallAt } else { $StartAt }
  $secs = if ($script:FirstWin) { [int]($script:FirstWin - $from).TotalSeconds } else { -1 }
  Note '3 Primeiro arranque' 'A janela da app abre' 'OK' ("primeira janela {0} s depois de {1}; processo em {2}" -f $secs, $(if ($script:InstallAt) { 'carregar em Install' } else { 'arrancar' }), (((Ours | ForEach-Object { $_.Path }) | Select-Object -Unique) -join ', ')) (Shot $main 'primeira-janela')
  if ($secs -gt 20) { Note '3 Primeiro arranque' 'Tempo ate a primeira janela' 'FALHA' "$secs s" '' 'media' }
}

if ($main) {
  # The first start's notices come one after another: 6 s with none new before the walk
  $quiet = Get-Date; $tq = Get-Date
  while (((Get-Date) - $quiet).TotalSeconds -lt 6 -and ((Get-Date) - $tq).TotalSeconds -lt 120) {
    if (Answer-Notices 'primeiro arranque') { $quiet = Get-Date } else { Start-Sleep -Milliseconds 500 }
  }
  $main = Main-Window
  Note '3 Primeiro arranque' 'As portas apareceram' (Ok $script:DoorsSeen) '' '' $(if (-not $script:DoorsSeen) { 'media' })
  Note '3 Primeiro arranque' 'Show me around chega ao fim' (Ok ($script:TourDone -and $script:TourSteps -gt 1)) "$($script:TourSteps) passos" '' $(if (-not $script:TourDone) { 'media' })
}

# ---------- 3. every page ----------
function Side-Pages($m, [switch]$All) {
  @($m.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::RadioButton)) | Where-Object { ($_.Current.AutomationId -like 'Nav*' -or ($All -and $_.Current.AutomationId -like 'Grp_*')) -and -not $_.Current.IsOffscreen } |
    ForEach-Object { $_.Current.AutomationId })
}
function Side-Groups($m) {
  @($m.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.AutomationId -like 'NavGroup_*' -and -not $_.Current.IsOffscreen } | ForEach-Object { $_.Current.AutomationId })
}
function Toggle-Id($m, [string]$id) {
  $e = ById $m $id; $p = $null
  if (-not $e -or -not $e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { return $false }
  $p.Toggle(); Start-Sleep -Milliseconds 400; $true
}
$Pages = New-Object System.Collections.Generic.List[string]
if ($main) {
  $inGroup = @{}
  foreach ($id in Side-Pages $main) { if (-not $Pages.Contains($id)) { $Pages.Add($id) } }
  foreach ($gid in Side-Groups $main) {
    if (-not (Toggle-Id $main $gid)) { continue }
    foreach ($id in Side-Pages $main) { if (-not $Pages.Contains($id)) { $Pages.Add($id); $inGroup[$id] = $gid } }
    [void](Toggle-Id $main $gid)
  }
  Note '4 Paginas' 'Paginas na barra lateral' (Ok ($Pages.Count -ge 5)) ($Pages -join ', ')
  foreach ($id in $Pages) {
    $main = Main-Window; if (-not $main) { Note '4 Paginas' "Antes de $id" 'FALHA' 'a janela principal desapareceu' '' 'alta'; break }
    $opened = if ($inGroup.ContainsKey($id) -and (Toggle-Id $main $inGroup[$id])) { $inGroup[$id] } else { $null }
    $nav = ById $main $id
    if (-not (Shown $nav)) { if ($opened) { [void](Toggle-Id $main $opened) }; continue }
    $name = Text $nav; if (-not $name) { $name = $id }
    [void](Click $nav); Start-Sleep -Milliseconds 1500
    [void](Answer-Notices $name)
    Log-Check $name
    $script:ShotErr = ''
    $cap = Shot $main "pagina-$name"
    if (-not $cap) { Start-Sleep 1; $cap = Shot $main "pagina-$name" }
    $alive = (Ours).Count -gt 0
    Note '4 Paginas' $name (Ok $alive) $(if (-not $alive) { 'a app fechou' } elseif (-not $cap) { "sem captura: $($script:ShotErr)" } else { '' }) $cap $(if (-not $alive) { 'alta' })
    if (-not $alive) { break }
    # Connection: How it works open, in the picture
    if ($id -eq 'NavNet') {
      $how = ById $main 'HowFold'; $p = $null
      if (-not $how) { $how = ByNames $main (Names 'How it works') $CT::Group }
      if ($how -and $how.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$p)) {
        if ($p.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) { $p.Expand(); Start-Sleep -Milliseconds 600 }
        $sp = $null; if ($how.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$sp)) { try { $sp.ScrollIntoView(); Start-Sleep -Milliseconds 500 } catch {} }
        Note '4 Paginas' "$name > How it works" 'VER' (Cut (Texts $how 2) 600) (Shot $main 'como-funciona')
      } else {
        $ids = @($main.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.AutomationId -match 'How|Fold' -or $_.Current.Name -match 'How it' } | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName) $($_.Current.AutomationId) '$($_.Current.Name)'" })
        Note '4 Paginas' "$name > How it works" 'FALHA' ("nao encontrei o HowFold; parecidos: {0}" -f ($ids -join ', ')) (Shot $main 'como-funciona') 'baixa'
      }
    }
    # The groups inside a page (Settings): RadioButtons without an ID of their own
    $subs = @($main.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::RadioButton)) | Where-Object { -not $_.Current.AutomationId -and $_.Current.Name -and (Shown $_) })
    foreach ($s in $subs) {
      $sn = Text $s
      if (-not (Click-Real $s $main) -and -not (Click $s)) { continue }   # -Ensaio: UI Automation's Select
      Start-Sleep -Milliseconds 900
      [void](Answer-Notices "$name > $sn")
      Note '4 Paginas' "$name > $sn" (Ok ((Ours).Count -gt 0)) '' (Shot $main "pagina-$name-$sn")
    }
    if ($opened) { [void](Toggle-Id $main $opened) }
  }
  # Every Error and Warn line of the Log, with the page it came on
  $byLine = @{}
  foreach ($p in $script:Problems) { $f = $p -split "`t", 2; $k = ($f[1] -replace '^\S+ \S+ ', ''); if (-not $byLine.ContainsKey($k)) { $byLine[$k] = $f[0] } }
  foreach ($k in $byLine.Keys) {
    $sev = if ($k -match '\[Error\]') { 'media' } else { 'baixa' }
    Note '5 Log' "Linha do Log em '$($byLine[$k])'" $(if ($k -match '\[Error\]') { 'FALHA' } else { 'VER' }) (Cut $k 400) '' $sev
  }
  if ($byLine.Count -eq 0) { Note '5 Log' 'Erros e avisos no Log' 'OK' 'nenhum' }
  if ($Modo -eq 'com-rede' -or $Ensaio) {
    $all = Log-Lines
    $upd = @($all | Where-Object { $_ -match '(?i)update|latest' } | Select-Object -Last 4)
    Note '5 Log' 'Verificacao de atualizacoes' 'VER' $(if ($upd) { Cut ($upd -join ' | ') 500 } else { 'nenhuma linha sobre atualizacoes no Log' })
  }
}
Save-Logs 'antes-do-remove'

# ---------- 4. Remove (-Ensaio: the question is opened and answered Cancel, then the app is closed as a person does) ----------
if ($main) {
  $m = Main-Window
  $nav = ById $m 'NavSettings'; [void](Click $nav); Start-Sleep 1.5
  # Find a setting: the group's name, then its result (named "<setting>, <group>"), which opens its section
  $btn = $null
  $find = ById $m 'SetFind'; $vp = $null
  if ($find -and $find.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vp)) {
    foreach ($q in (Names 'Remove Pickroute')) {
      $vp.SetValue($q); Start-Sleep -Milliseconds 800
      $hit = @($m.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Button)) | Where-Object { (Shown $_) -and $_.Current.Name -like "*, $q" } | Select-Object -First 1)
      if ($hit) { [void](Click $hit[0]); Start-Sleep 1; $btn = ByNames $m @($q) $CT::Button; if ($btn) { break } }
    }
  }
  if (-not $btn) { Note '6 Remover' 'Settings > Remove Pickroute' 'FALHA' 'nao encontrei o botao' (Shot $m 'sem-remove') 'alta' }
  else {
    $sp = $null; if ($btn.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$sp)) { try { $sp.ScrollIntoView(); Start-Sleep -Milliseconds 500 } catch {} }
    # The question's two choices are RadioButtons in a panel UI Automation doesn't show: the ones that weren't on screen before it
    $radios = { param($root) @($root.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::RadioButton)) | Where-Object { Shown $_ }) }
    $was = @{}; foreach ($r in (& $radios $m)) { $was[($r.GetRuntimeId() -join '.')] = 1 }
    [void](Click $btn)
    $ok = Wait-For { $x = ById (Main-Window) 'DialogOk'; if (Shown $x) { $x } } 10
    if (-not $ok) { Note '6 Remover' 'Remove Pickroute pergunta primeiro' 'FALHA' 'a pergunta nao apareceu' (Shot (Main-Window) 'remove-sem-pergunta') 'alta' }
    else {
      $m = Main-Window
      $choices = @(& $radios $m | Where-Object { -not $was.ContainsKey(($_.GetRuntimeId() -join '.')) })
      Note '6 Remover' "Pergunta '$(Text (ById $m 'DialogTitle'))'" 'VER' (Cut ((Text (ById $m 'DialogText')) + ' | escolhas: ' + (($choices | ForEach-Object { $t = Text $_; if (-not $t) { $t = Texts $_ 2 }; $t }) -join ' || ')) 600) (Shot $m 'remove-pergunta')
      # Delete everything: the second choice
      if ($choices.Count -ge 2) { [void](Click $choices[1]); Start-Sleep -Milliseconds 500 } else { Note '6 Remover' 'Escolha Delete everything' 'FALHA' "$($choices.Count) escolhas na pergunta" '' 'media' }
      if ($Ensaio) {
        $sel = $null; $picked = $choices.Count -ge 2 -and $choices[1].TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$sel) -and $sel.Current.IsSelected
        Note '6 Remover' 'Ensaio: Delete everything escolhido, depois Cancel' (Ok $picked) "$($choices.Count) escolhas" (Shot $m 'remove-ensaio')
        [void](Click (ById $m 'DialogCancel')); Start-Sleep 1
        $pat = $null
        if ($m.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$pat)) { $pat.Close() }
        [void](Wait-For { (Ours).Count -eq 0 } 20)
        $ok = $null
      }
    }
    if ($ok) {
      $tR = Get-Date
      [void](Click $ok)
      # The result: a notice of the app with one button, then the app closes
      $res = Wait-For { foreach ($w in App-Windows) { if (-not (ById $w 'NavSettings') -and (Shown (ById $w 'OkBtn'))) { return $w } }; $null } 120
      if ($res) {
        $head = Text (ById $res 'Heading')
        # OK only for the app's own "removed" title, in any of its languages (textos.json): "Not everything was removed", or any
        # other title, is a FALHA (a list of a few languages passed a German or Polish failure as OK)
        $removed = (Names 'Pickroute was removed') -contains "$head".Trim()
        Note '6 Remover' "Resultado: '$head'" $(if ($removed) { 'OK' } else { 'FALHA' }) (Cut (Text (ById $res 'Body')) 600) (Shot $res 'remove-resultado') $(if (-not $removed) { 'alta' })
        [void](Click (ById $res 'OkBtn'))
      } else { Note '6 Remover' 'Resultado do Remove' 'FALHA' 'nenhuma janela de resultado em 2 minutos' (Shot-Screen 'remove-sem-resultado') 'alta' }
      $gone = Wait-For { (Ours).Count -eq 0 } 60
      Note '6 Remover' 'A app fecha depois do Remove' (Ok ([bool]$gone)) ("{0} s" -f [int]((Get-Date) - $tR).TotalSeconds) '' $(if (-not $gone) { 'media' })
      # The small step that deletes what the app still used once it closed
      Start-Sleep -Seconds 20
    }
  }
}
foreach ($p in (Ours)) { try { $p.Kill() } catch {} }

# Windows' own record of a crash of the app (.NET Runtime 1026, Application Error 1000)
try {
  $ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $T0 } -ErrorAction SilentlyContinue | Where-Object { $_.Level -le 2 -and $_.Message -match '(?i)pickroute' })
  foreach ($e in $ev) { Note '5 Log' "Erro no registo de eventos do Windows ($($e.ProviderName) $($e.Id))" 'FALHA' (Cut $e.Message 600) '' 'alta' }
  if (-not $Ensaio -and $ev.Count -eq 0) { Note '5 Log' 'Erros da app no registo de eventos do Windows' 'OK' 'nenhum' }
} catch {}

# ---------- 5. nothing left ----------
if (-not $Ensaio -and $before) {
  $after = Snapshot
  $leftAny = $false
  foreach ($k in $after.Keys) {
    $was = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($x in $before[$k]) { [void]$was.Add([string]$x) }
    $new = @($after[$k] | Where-Object { -not $was.Contains([string]$_) } | Sort-Object -Unique)
    $mine = @($new | Where-Object { $_ -match $OursRe -and $_ -notmatch [regex]::Escape($Downloads) })
    $other = @($new | Where-Object { $_ -notmatch $OursRe })
    if ($mine) { $leftAny = $true; Note '7 Depois do Remove' "Ficou $k da app" 'FALHA' (Cut ($mine -join ' | ') 800) '' $(if ($k -in 'regra da Firewall', 'rota', 'tarefa', 'servico', 'processo') { 'alta' } else { 'media' }) }
    if ($other -and $k -ne 'processo') { Note '7 Depois do Remove' "Novo $k (pode ser do Windows)" 'VER' (Cut ($other -join ' | ') 800) }
  }
  # The download itself stays (a person deletes it); said so it isn't read as a leftover
  Note '7 Depois do Remove' 'Nada da app ficou (Firewall, rotas, tarefa, servicos, atalhos, Program Files, ProgramData, registo)' (Ok (-not $leftAny)) "o Pickroute.exe descarregado continua em $Downloads, como em qualquer PC" '' $(if ($leftAny) { 'alta' })
  foreach ($d in $InstallDir, $PdDir) { Note '7 Depois do Remove' "$d apagada" (Ok (-not (Test-Path $d))) '' '' $(if (Test-Path $d) { 'alta' }) }
  $rules = Must 'as regras da Firewall' { Get-NetFirewallRule | Where-Object { $_.DisplayName -match '^(Pickroute|CS2 IP Changer|ServerRouteTool)' } }
  if ($null -ne $rules) { Note '7 Depois do Remove' 'Regras da Firewall da app' (Ok ($rules.Count -eq 0)) "$($rules.Count) regras" '' $(if ($rules.Count) { 'alta' }) }
  $task = Must 'as tarefas' { Get-ScheduledTask | Where-Object { $_.TaskName -match 'Pickroute|CS2 IP Changer' } }
  if ($null -ne $task) { Note '7 Depois do Remove' 'Tarefa Start with Windows' (Ok ($task.Count -eq 0)) "$($task.Count) tarefas" '' $(if ($task.Count) { 'alta' }) }
}

# ---------- the report ----------
$rows = @(Get-Content $Res -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
$n = @{}; foreach ($r in $rows) { $n[$r.estado] = 1 + [int]$n[$r.estado] }
$sum = ($n.Keys | Sort-Object | ForEach-Object { "$($n[$_]) $_" }) -join ', '
$falhas = @($rows | Where-Object { $_.estado -eq 'FALHA' })
$altas = @($falhas | Where-Object { $_.gravidade -eq 'alta' })
$md = New-Object System.Collections.Generic.List[string]
$md.Add("# Pickroute num Windows limpo ($Modo$(if ($Ensaio) { ', ensaio sem Sandbox' })), $(Get-Date -Format 'yyyy-MM-dd HH:mm')"); $md.Add('')
$md.Add("Resultado: $sum. Falhas altas: $($altas.Count). Tempo: $([int]((Get-Date) - $T0).TotalMinutes) min."); $md.Add('')
if ($falhas) {
  $md.Add('## Falhas'); $md.Add('')
  foreach ($r in ($falhas | Sort-Object { @{ alta = 0; media = 1; baixa = 2 }[[string]$_.gravidade] })) { $md.Add("- **$($r.gravidade)** $($r.passo): $($r.detalhe)$(if ($r.captura) { " ([captura]($($r.captura -replace '\\', '/')))" })") }
  $md.Add('')
}
$md.Add('## Todos os passos'); $md.Add('')
$md.Add('| Passo | Estado | Detalhe | Captura |'); $md.Add('|---|---|---|---|')
foreach ($r in $rows) { $md.Add("| $($r.passo -replace '\|', '/') | **$($r.estado)**$(if ($r.gravidade) { " ($($r.gravidade))" }) | $(($r.detalhe -replace '\|', '/')) | $(if ($r.captura) { "[img]($($r.captura -replace '\\', '/'))" }) |") }
[IO.File]::WriteAllLines((Join-Path $Saida 'relatorio.md'), $md, (New-Object System.Text.UTF8Encoding $false))
$verdict = if ($falhas.Count -eq 0) { "TUDO OK ($Modo): $sum" } else { "FALHOU ($Modo): $($falhas.Count) falhas, $($altas.Count) altas. $sum" }
try { Stop-Transcript | Out-Null } catch {}
# The second line names the exe this run tested: pc-limpo.ps1 only takes a fim.txt with the SHA-256 of the exe it gave
$tested = if ($Ensaio) { $Ensaio } else { Join-Path $Entrada 'Pickroute.exe' }
$testedSha = if (Test-Path $tested) { (Get-FileHash $tested -Algorithm SHA256).Hash.ToLower() } else { 'nenhum' }
Set-Content -Path (Join-Path $Saida 'fim.txt') -Value @($verdict, "exe $testedSha") -Encoding UTF8
Write-Host $verdict
if ($Ensaio) { Write-Host "Saida: $Saida" }
# The Sandbox ends with its Windows: everything in it is gone, the output folder stays on the PC
if (-not $Ensaio -and -not $Fica) { Start-Sleep 3; Stop-Computer -Force }
