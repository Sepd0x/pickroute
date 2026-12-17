// The clean-Windows run (tools/sandbox: pc-limpo.ps1 starts Windows Sandbox with pc-limpo.wsb, dentro.ps1 runs inside) against the
// app's code: node --test tools/sandbox-pc-limpo.test.mjs
// No Sandbox, no app, no admin. Fails when the .wsb names a folder of one PC or a name the launcher doesn't fill in, when the script
// inside looks for an element the app no longer has (an AutomationId is a WPF x:Name) or a text no language file has, or when the
// folders the script expects aren't the ones the .wsb maps. On Windows it also checks that PowerShell parses both scripts.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync, mkdtempSync, writeFileSync, mkdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { createHash } from 'node:crypto';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const WSB = read('tools/sandbox/pc-limpo.wsb');
const LAUNCH = read('tools/sandbox/pc-limpo.ps1');
const INSIDE = read('tools/sandbox/dentro.ps1');
const XAML = read('src/MainWindow.xaml') + read('src/Views/NoticeWindow.xaml');
const NAMES = new Set([...XAML.matchAll(/x:Name="([A-Za-z0-9_]+)"/g)].map((m) => m[1]));
const REGISTRY = read('src/Core/PageRegistry.cs');
const PAGES = new Set([...REGISTRY.matchAll(/"(Nav[A-Za-z0-9]+)"\),/g)].map((m) => m[1]));
const config = WSB.replace(/<!--[\s\S]*?-->/g, '');

test('the .wsb has no path of a PC: only the names the launcher fills in, and the folders inside the Sandbox', () => {
  const slots = new Set([...config.matchAll(/\{\{([A-Z]+)\}\}/g)].map((m) => m[1]));
  assert.deepEqual([...slots].sort(), ['ENTRADA', 'GUIAO', 'MODO', 'REDE', 'SAIDA']);
  for (const s of slots) assert.ok(LAUNCH.includes(`Replace('{{${s}}}'`), `pc-limpo.ps1 fills in {{${s}}}`);
  for (const m of config.matchAll(/[A-Za-z]:\\[^<\s"]*/g)) assert.match(m[0], /^C:\\Pickroute-(entrada|guiao|saida)(\\|$)/, `${m[0]} is a folder inside the Sandbox`);
});

test('the exe and the scripts are read-only inside; only the output folder can be written', () => {
  const folders = [...config.matchAll(/<MappedFolder>([\s\S]*?)<\/MappedFolder>/g)].map((m) => ({
    host: m[1].match(/<HostFolder>(.*?)<\/HostFolder>/)[1], inside: m[1].match(/<SandboxFolder>(.*?)<\/SandboxFolder>/)[1], ro: m[1].match(/<ReadOnly>(.*?)<\/ReadOnly>/)[1],
  }));
  assert.deepEqual(folders, [
    { host: '{{ENTRADA}}', inside: 'C:\\Pickroute-entrada', ro: 'true' },
    { host: '{{GUIAO}}', inside: 'C:\\Pickroute-guiao', ro: 'true' },
    { host: '{{SAIDA}}', inside: 'C:\\Pickroute-saida', ro: 'false' },
  ]);
  assert.match(config, /<ClipboardRedirection>Disable<\/ClipboardRedirection>/, 'nothing of the PC\'s clipboard goes in');
  assert.match(config, /<Networking>\{\{REDE\}\}<\/Networking>/);
  assert.ok(LAUNCH.includes("'Enable' } else { 'Disable' }"), 'the run without the Internet turns the Sandbox\'s network off');
});

test('the Sandbox runs dentro.ps1 from the scripts\' folder, with the folders it expects', () => {
  const cmd = config.match(/<Command>(.*?)<\/Command>/)[1];
  assert.match(cmd, /-File C:\\Pickroute-guiao\\dentro\.ps1 -Modo \{\{MODO\}\}$/);
  assert.ok(existsSync(join(ROOT, 'tools/sandbox/dentro.ps1')));
  assert.ok(INSIDE.includes("[string]$Saida = 'C:\\Pickroute-saida', [string]$Entrada = 'C:\\Pickroute-entrada'"));
  // The launcher waits for these two files in the output folder
  for (const f of ['comecou.txt', 'fim.txt']) { assert.ok(INSIDE.includes(`'${f}'`), `dentro.ps1 writes ${f}`); assert.ok(LAUNCH.includes(`'${f}'`), `pc-limpo.ps1 waits for ${f}`); }
});

test('every AutomationId the script inside looks for is an x:Name of the app or a page of the sidebar', () => {
  const ids = new Set([...INSIDE.matchAll(/ById \$\w+ '([A-Za-z0-9_]+)'/g)].map((m) => m[1]));
  assert.ok(ids.size >= 15, `${ids.size} ids`);
  for (const id of ids) assert.ok(NAMES.has(id) || PAGES.has(id), `${id} is in src/MainWindow.xaml, NoticeWindow.xaml or src/Core/PageRegistry.cs`);
  for (const id of ['NavNet', 'NavSettings']) assert.ok(PAGES.has(id), `the registry has ${id}`);
});

test('the texts found by name are the app\'s, and the launcher gives the script their translations', () => {
  const texts = [...INSIDE.matchAll(/Names '([^']+)'/g)].map((m) => m[1]);
  assert.ok(texts.length >= 2);
  const want = LAUNCH.match(/\$want = ([^\n]+)/)[1];
  const code = XAML + read('src/Core/Uninstall.cs');
  const langs = readdirSync(join(ROOT, 'src/Lang')).filter((f) => f.endsWith('.json') && f !== 'countries.json');
  for (const t of new Set(texts)) {
    assert.ok(code.includes(`"${t}"`), `the app says "${t}"`);
    assert.ok(want.includes(`'${t}'`), `pc-limpo.ps1 writes "${t}" in textos.json`);
    for (const l of langs) assert.ok(read(`src/Lang/${l}`).includes(`\n "${t}": "`), `src/Lang/${l} translates "${t}"`);
  }
});

test('PowerShell parses both scripts', { skip: process.platform !== 'win32' }, () => {
  for (const f of ['pc-limpo.ps1', 'dentro.ps1']) {
    const ps = `$e = $null; [void][System.Management.Automation.Language.Parser]::ParseFile('${join(ROOT, 'tools', 'sandbox', f).replace(/'/g, "''")}', [ref]$null, [ref]$e); $e.Count`;
    const r = spawnSync('powershell', ['-NoProfile', '-Command', ps], { encoding: 'utf8' });
    assert.equal(r.status, 0, r.stderr);
    assert.equal(r.stdout.trim(), '0', `PowerShell found errors in tools/sandbox/${f}`);
  }
});

// The launcher's verdict with a stand-in for Windows Sandbox (-SandboxExe): a .cmd that writes what dentro.ps1 would, or nothing. No
// Sandbox, no build (-Exe is a small file), no admin.
const sandboxOpen = () => process.platform === 'win32'
  && spawnSync('powershell', ['-NoProfile', '-Command', '[bool](Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue)'], { encoding: 'utf8' }).stdout.trim() !== 'False'
  && 'a Windows Sandbox is open on this PC (the launcher would refuse to start another)';
function launch(what, { minutos, oldVerdict } = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'pc-limpo-teste-'));
  const exe = join(dir, 'Pickroute.exe');
  writeFileSync(exe, 'not a real exe ' + dir);
  const sha = createHash('sha256').update(readFileSync(exe)).digest('hex');
  const out = join(dir, 'out');
  if (oldVerdict) { mkdirSync(join(out, 'sem-rede'), { recursive: true }); writeFileSync(join(out, 'sem-rede', 'fim.txt'), oldVerdict); }
  // The stand-in reads the run's output folder from the .wsb, as the real Sandbox maps it
  writeFileSync(join(dir, 'sandbox.ps1'), [
    'param($wsb)',
    "$h = @(([xml](Get-Content -Raw $wsb)).Configuration.MappedFolders.MappedFolder | ForEach-Object HostFolder)",
    '$saida = $h[2]',
    "if ($env:PC_LIMPO_TESTE -eq 'nada') { exit }",
    "Set-Content (Join-Path $saida 'comecou.txt') 'x'",
    "Set-Content (Join-Path $saida 'fim.txt') @('TUDO OK (sem-rede): 40 OK', \"exe $env:PC_LIMPO_TESTE\")",
  ].join('\r\n'));
  writeFileSync(join(dir, 'sandbox.cmd'), '@powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0sandbox.ps1" %1\r\n');
  const r = spawnSync('powershell', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', join(ROOT, 'tools', 'sandbox', 'pc-limpo.ps1'), '-Exe', exe, '-Rede', 'sem',
    '-Out', out, '-Minutos', String(minutos ?? 1), '-SandboxExe', join(dir, 'sandbox.cmd')],
  { encoding: 'utf8', env: { ...process.env, PC_LIMPO_TESTE: what === 'certo' ? sha : what }, timeout: 120000 });
  return { status: r.status, text: r.stdout + r.stderr, out };
}

test('an old fim.txt in the output folder is never read as this run\'s verdict', { skip: process.platform !== 'win32' ? 'not Windows' : sandboxOpen() }, () => {
  const r = launch('nada', { minutos: 0, oldVerdict: 'TUDO OK (sem-rede): 40 OK\r\n' });
  assert.notEqual(r.status, 0, `a run that never happened passed on an old fim.txt:\n${r.text}`);
  assert.doesNotMatch(r.text, /TUDO OK/);
  assert.ok(readdirSync(join(r.out, 'sem-rede')).some((f) => /^fim-antigo-\d{8}-\d{6}\.txt$/.test(f)), 'the old fim.txt is kept, renamed');
});

test('a fim.txt for another exe fails; the one for the exe given passes', { skip: process.platform !== 'win32' ? 'not Windows' : sandboxOpen() }, () => {
  const other = launch('0'.repeat(64));
  assert.equal(other.status, 1, `a verdict for another exe was taken:\n${other.text}`);
  assert.match(other.text, /nao e do exe dado/);
  const right = launch('certo');
  assert.equal(right.status, 0, right.text);
  assert.match(right.text, /TUDO OK \(sem-rede\)/);
  // the stand-in writes what dentro.ps1 writes: the verdict, then the exe it tested
  assert.ok(INSIDE.includes(`Set-Content -Path (Join-Path $Saida 'fim.txt') -Value @($verdict, "exe $testedSha")`), 'dentro.ps1 names the exe in fim.txt');
});

// dentro.ps1's lists from Windows (Firewall rules, routes, tasks) with a stand-in for the cmdlet: one that can't be read is a FALHA
// and no list, never an empty list that reads as "nothing of the app is left"
test('a Firewall or task list Windows can\'t give is a FALHA, not "nothing left"', { skip: process.platform !== 'win32' && 'not Windows' }, () => {
  const must = (body) => {
    const ps = [
      `$ast = [System.Management.Automation.Language.Parser]::ParseFile('${join(ROOT, 'tools', 'sandbox', 'dentro.ps1').replace(/'/g, "''")}', [ref]$null, [ref]$null)`,
      "foreach ($f in $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) { if ($f.Name -eq 'Must') { . ([scriptblock]::Create($f.Extent.Text)) } }",
      "$ErrorActionPreference = 'Stop'; $notes = @()",
      "function Note([string]$fase, [string]$passo, [string]$estado) { $script:notes += \"$estado $passo\" }",
      `function Get-NetFirewallRule { [CmdletBinding()] param() ${body} }`,
      "$r = Must 'as regras da Firewall' { Get-NetFirewallRule | Where-Object { $_ -match '^Pickroute' } }",
      "if ($null -eq $r) { 'null' } else { 'list ' + $r.Count }; $notes",
    ].join('\n');
    return spawnSync('powershell', ['-NoProfile', '-Command', ps], { encoding: 'utf8' }).stdout.trim().split(/\r?\n/);
  };
  assert.deepEqual(must("'Windows Remote Management'"), ['list 0'], 'none of the app: an empty list, no note');
  assert.deepEqual(must("'Pickroute - one'; 'other'"), ['list 1']);
  assert.deepEqual(must("Write-Error -Message 'The RPC server is unavailable' -Category ResourceUnavailable"), ['null', 'FALHA Ler as regras da Firewall']);
  for (const [what, call] of [['regra da Firewall', "Must 'as regras da Firewall' { Get-NetFirewallRule |"], ['rota', "Must 'as rotas' { Get-NetRoute |"], ['tarefa', "Must 'as tarefas' { Get-ScheduledTask |"]])
    assert.ok(INSIDE.includes(`$s['${what}'] = ${call}`), `Snapshot reads ${what} with Must`);
  assert.doesNotMatch(INSIDE, /Get-(NetFirewallRule|ScheduledTask|NetRoute) -ErrorAction SilentlyContinue/);
});

test('the Remove passes only on the app\'s own "removed" title, in every language the app has', () => {
  assert.match(INSIDE, /\$removed = \(Names 'Pickroute was removed'\) -contains "\$head"\.Trim\(\)/);
  assert.doesNotMatch(INSIDE, /Not everything\|Nem tudo/, 'no list of a few languages');
  const langs = readdirSync(join(ROOT, 'src/Lang')).filter((f) => f.endsWith('.json') && f !== 'countries.json');
  for (const l of langs) {
    const t = JSON.parse(read(`src/Lang/${l}`));
    assert.ok(t['Pickroute was removed'] && t['Pickroute was removed'] !== t['Not everything was removed'], `${l}: the two titles differ`);
  }
});
