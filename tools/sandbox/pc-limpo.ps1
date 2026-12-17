# Pickroute on a clean Windows, as someone who downloads it sees it: Windows Sandbox (a throwaway copy of this PC's Windows, nothing
# installed, its user an admin) gets only Pickroute.exe, marked as downloaded from the Internet. Inside, dentro.ps1 opens it as a
# person would (SmartScreen, Install, first start, the doors, the tour, every page), takes pictures, keeps the Log, then Remove and a
# check that nothing was left. Run before each release.
#   powershell -ExecutionPolicy Bypass -File tools\sandbox\pc-limpo.ps1                  builds the Release exe, two runs: without and with the Internet
#   ... -Exe C:\path\Pickroute.exe       that exe (the release's, downloaded) instead of a build
#   ... -Rede com | sem | as-duas        one run only, with or without the Internet (as-duas is the default)
#   ... -Fica                            the Sandbox stays open at the end, to look around (close its window yourself)
#   ... -Out <folder>                    where the runs go (default publish\pc-limpo\<date> in the repo); the results of an
#                                        earlier run there are renamed *-antigo-<time> first, so they are never read as this one's
#   ... -SandboxExe <program>            for the script's own tests: a program started in place of WindowsSandbox.exe
# Nothing here asks for admin on this PC: starting Windows Sandbox doesn't. It needs the Windows feature "Windows Sandbox" on
# (Windows 10/11 Pro or above); turning it on is one admin step and a restart, done once.
# Output per run: <Out>\<sem-rede|com-rede>\relatorio.md (read this first), capturas\, logs\, resultados.jsonl. Exit 0 all OK,
# 1 something failed, 2 couldn't run.
param([string]$Exe, [ValidateSet('com', 'sem', 'as-duas')][string]$Rede = 'as-duas', [switch]$Fica, [string]$Out, [int]$Minutos = 25, [string]$SandboxExe)
$ErrorActionPreference = 'Stop'
$Here = $PSScriptRoot
$Repo = Split-Path -Parent (Split-Path -Parent $Here)
$HasRepo = Test-Path (Join-Path $Repo 'src\ServerRouteTool.csproj')
if (-not $Out) {
  $stamp = Get-Date -Format 'yyyy-MM-dd_HHmm'
  $Out = if ($HasRepo) { Join-Path $Repo "publish\pc-limpo\$stamp" } else { Join-Path $Here "pc-limpo-$stamp" }
}
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out = (Resolve-Path $Out).Path
function Say([string]$s) { Write-Host $s; Add-Content -Path (Join-Path $Out 'pc-limpo.txt') -Value $s -Encoding UTF8 }

$Sandbox = if ($SandboxExe) { $SandboxExe } else { Join-Path $env:windir 'System32\WindowsSandbox.exe' }
if (-not (Test-Path $Sandbox)) {
  Say "NAO CORREU: o Windows Sandbox nao esta ligado neste PC. Liga-o uma vez em 'Ativar ou desativar funcionalidades do Windows' > Sandbox do Windows (pede admin e um reinicio) e corre outra vez."
  exit 2
}
if (Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue) {
  Say 'NAO CORREU: ja ha um Windows Sandbox aberto (so pode haver um). Fecha-o e corre outra vez.'
  exit 2
}

# ---------- the exe: the one given, or a Release build of this checkout (what the Release workflow publishes) ----------
$Entrada = Join-Path $Out 'entrada'
New-Item -ItemType Directory -Force -Path $Entrada | Out-Null
if ($Exe) {
  if (-not (Test-Path $Exe)) { Say "NAO CORREU: nao encontrei $Exe"; exit 2 }
  Copy-Item $Exe (Join-Path $Entrada 'Pickroute.exe') -Force
} elseif ($HasRepo) {
  Say 'A fazer a build Release (dotnet publish, como o workflow da release)...'
  $build = Join-Path $Out 'build'
  $log = & dotnet publish (Join-Path $Repo 'src\ServerRouteTool.csproj') -c Release -p:NoPrivado=true -o $build -nologo 2>&1
  $log | Out-File (Join-Path $Out 'build.log') -Encoding UTF8
  if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $build 'Pickroute.exe'))) { Say "NAO CORREU: a build falhou (build.log em $Out)"; exit 2 }
  # The public build has no src/Privado: a warning there is one the Release workflow gets too
  $warn = @($log | Where-Object { "$_" -match ': warning ' } | ForEach-Object { ("$_" -replace '\s*\[[^\]]+\]$', '') } | Sort-Object -Unique)
  if ($warn) { Say "AVISO: a build publica (sem src/Privado) deu $($warn.Count) aviso(s): $($warn -join ' | ')" } else { Say 'Build publica com 0 avisos.' }
  Copy-Item (Join-Path $build 'Pickroute.exe') (Join-Path $Entrada 'Pickroute.exe') -Force
} else {
  $near = Join-Path $Here 'Pickroute.exe'
  if (-not (Test-Path $near)) { Say 'NAO CORREU: sem o repo, poe o Pickroute.exe ao lado deste ficheiro ou usa -Exe'; exit 2 }
  Copy-Item $near (Join-Path $Entrada 'Pickroute.exe') -Force
}
$exeIn = Join-Path $Entrada 'Pickroute.exe'
$ver = (Get-Item $exeIn).VersionInfo.ProductVersion
$sha = (Get-FileHash $exeIn -Algorithm SHA256).Hash.ToLower()
Say "Pickroute.exe $ver, $([math]::Round((Get-Item $exeIn).Length / 1MB, 1)) MB, SHA-256 $sha"

# ---------- the Sandbox window: on a second screen when there is one, never taking the focus ----------
Add-Type -AssemblyName System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SbWin {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  // Moved and sized without activating it (SWP_NOACTIVATE | SWP_NOZORDER)
  public static void Place(IntPtr h, int x, int y, int w, int hh) { SetWindowPos(h, IntPtr.Zero, x, y, w, hh, 0x10 | 0x4); }
}
'@
function Sandbox-Window {
  foreach ($p in @(Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue)) { if ($p.MainWindowHandle -ne [IntPtr]::Zero) { return $p } }
  $null
}
function Place-Window($p) {
  $other = [System.Windows.Forms.Screen]::AllScreens | Where-Object { -not $_.Primary } | Select-Object -First 1
  if (-not $other) { return }
  $b = $other.WorkingArea
  [SbWin]::Place($p.MainWindowHandle, $b.X + 10, $b.Y + 10, $b.Width - 20, $b.Height - 20)
}
# What the Sandbox's own window says (an error before Windows starts inside it shows there)
function Window-Text($p) {
  try {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    (@($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $c)) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' / '
  } catch { '' }
}
function Close-Sandbox {
  foreach ($p in @(Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue)) { try { $p.CloseMainWindow() | Out-Null } catch {} }
  for ($i = 0; $i -lt 20 -and (Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
  # The window asks whether to close (everything inside is deleted): the Sandbox ends with its window's process
  Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
}

$template = [IO.File]::ReadAllText((Join-Path $Here 'pc-limpo.wsb'), [Text.Encoding]::UTF8)
$runs = switch ($Rede) { 'com' { @('com-rede') } 'sem' { @('sem-rede') } default { @('sem-rede', 'com-rede') } }
$fail = $false
foreach ($modo in $runs) {
  $saida = Join-Path $Out $modo
  New-Item -ItemType Directory -Force -Path $saida | Out-Null
  $esc = { param($s) [Security.SecurityElement]::Escape($s) }
  $wsb = $template.Replace('{{ENTRADA}}', (& $esc $Entrada)).Replace('{{GUIAO}}', (& $esc $Here)).Replace('{{SAIDA}}', (& $esc $saida)).
    Replace('{{REDE}}', $(if ($modo -eq 'com-rede') { 'Enable' } else { 'Disable' })).Replace('{{MODO}}', $modo)
  if ($Fica) { $wsb = $wsb.Replace("-Modo $modo", "-Modo $modo -Fica") }
  # The few names dentro.ps1 finds by what they say, in every language of the app (the Sandbox has this PC's Windows language)
  $lang = Join-Path $Repo 'src\Lang'
  if (Test-Path $lang) {
    $want = 'Remove Pickroute', 'How it works', 'Pickroute was removed'
    $map = [ordered]@{}
    foreach ($k in $want) { $map[$k] = @() }
    foreach ($f in Get-ChildItem $lang -Filter '*.json' | Where-Object { $_.Name -ne 'countries.json' }) {
      # Read line by line: the files have keys that differ only in case, which ConvertFrom-Json refuses
      $text = [IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8)
      foreach ($k in $want) {
        $m = [regex]::Match($text, '(?m)^\s*"' + [regex]::Escape($k) + '"\s*:\s*"((?:[^"\\]|\\.)*)"')
        if ($m.Success) { $map[$k] += [regex]::Unescape($m.Groups[1].Value) }
      }
    }
    [IO.File]::WriteAllText((Join-Path $saida 'textos.json'), ($map | ConvertTo-Json), (New-Object System.Text.UTF8Encoding $false))
  }
  $file = Join-Path $Out "$modo.wsb"
  [IO.File]::WriteAllText($file, $wsb, (New-Object System.Text.UTF8Encoding $false))
  # An earlier run's results in this folder (the same -Out, or two runs in the same minute) are set aside, never read as this one's:
  # an old fim.txt with TUDO OK ended the wait at once and passed a run that never happened
  $antigo = Get-Date -Format 'yyyyMMdd-HHmmss'
  foreach ($old in 'fim.txt', 'comecou.txt', 'resultados.jsonl', 'relatorio.md') {
    $f = Join-Path $saida $old
    if (Test-Path $f) { Move-Item -LiteralPath $f -Destination (Join-Path $saida ('{0}-antigo-{1}{2}' -f [IO.Path]::GetFileNameWithoutExtension($old), $antigo, [IO.Path]::GetExtension($old))) -Force }
  }
  Say "`n=== ${modo}: a abrir o Windows Sandbox ($(Get-Date -Format HH:mm)) ==="
  $t0 = Get-Date
  Start-Process -FilePath $Sandbox -ArgumentList "`"$file`""
  $placed = $false; $started = $false; $done = Join-Path $saida 'fim.txt'; $begun = Join-Path $saida 'comecou.txt'
  while (((Get-Date) - $t0).TotalMinutes -lt $Minutos) {
    Start-Sleep -Seconds 3
    $p = Sandbox-Window
    if ($p -and -not $placed) { Place-Window $p; $placed = $true }
    if (Test-Path $begun) { if (-not $started) { Say "  o guiao arrancou dentro do Sandbox ao fim de $([int]((Get-Date) - $t0).TotalSeconds) s"; $started = $true } }
    if (Test-Path $done) { break }
    # Windows inside never started: the window says why (a broken Sandbox, no virtualisation, not enough memory). An error code
    # there ends the wait at once
    $why = ''
    if (-not $started -and $p -and ((Get-Date) - $t0).TotalSeconds -ge 20) { $why = Window-Text $p }
    if (-not $started -and ($why -match '0x[0-9A-Fa-f]{8}' -or ((Get-Date) - $t0).TotalMinutes -ge 4)) {
      if (-not $why) { $why = if ($p) { Window-Text $p } else { 'a janela do Sandbox fechou' } }
      Say "  NAO CORREU: o Windows dentro do Sandbox nao arrancou ($([int]((Get-Date) - $t0).TotalSeconds) s). A janela do Sandbox diz: $why"
      break
    }
    if (-not $p -and ((Get-Date) - $t0).TotalSeconds -gt 60) { Say '  a janela do Sandbox fechou antes do fim'; break }
  }
  if (-not (Test-Path $done) -and $started) { Say "  o guiao nao acabou em $Minutos minutos (ver o que ficou em $saida)" }
  if (-not $Fica) { Close-Sandbox }
  $rel = Join-Path $saida 'relatorio.md'
  if (Test-Path $done) {
    $sum = Get-Content $done -Encoding UTF8 -Raw
    Say "  $($sum.Trim())"
    # dentro.ps1 names the exe it tested on the second line: a verdict for another exe isn't this one's
    if ($sum -notmatch '^\s*TUDO OK') { $fail = $true }
    elseif ($sum -notmatch "(?m)^exe $sha\s*$") { Say "  FALHOU: o fim.txt nao e do exe dado (SHA-256 $sha)"; $fail = $true }
  } else { $fail = $true }
  if (Test-Path $rel) { Say "  relatorio: $rel" }
  if ($Fica) { Say '  -Fica: o Sandbox ficou aberto; fecha a janela para o apagar.'; break }
}
Say "`nFim: $Out"
if (-not (Get-ChildItem $Out -Recurse -Filter fim.txt -ErrorAction SilentlyContinue)) { exit 2 }
exit $(if ($fail) { 1 } else { 0 })
