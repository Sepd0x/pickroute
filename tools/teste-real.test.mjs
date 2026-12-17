// The real-PC test run (tools/teste-real.ps1) against the app's code: node --test tools/teste-real.test.mjs
// No app, no admin. Fails when the script looks for an element the app no longer has (an AutomationId is a WPF x:Name), clicks a
// button or menu line by a text the app no longer says, or waits for a Log line the app no longer writes: the run would then report
// a FALHA that is the script's, not the app's. On Windows it also checks that PowerShell parses the script.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const SCRIPT = read('tools/teste-real.ps1');
const XAML = read('src/MainWindow.xaml') + read('src/Views/NoticeWindow.xaml');
const NAMES = new Set([...XAML.matchAll(/x:Name="([A-Za-z0-9_]+)"/g)].map((m) => m[1]));
// The sidebar's pages are made in code from src/Core/PageRegistry.cs: the last field of each entry is the button's AutomationId
// (NavNet...), and its group is the one whose title or tile opens it (NavGroup_<group>)
const REGISTRY = read('src/Core/PageRegistry.cs'), NAV = read('src/Views/MainWindow.Nav.cs');
const PAGES = [...REGISTRY.matchAll(/new\("\w+", Loc\.Key\("[^"]*"\), "[^"]*", NavGroup\.(\w+), \d+, [^\n]*?, "(Nav[A-Za-z0-9]+)"\),/g)].map((m) => ({ id: m[2], group: m[1] }));
function sources(dir, out = []) {
  for (const e of readdirSync(join(ROOT, dir), { withFileTypes: true })) {
    const p = join(dir, e.name);
    if (e.isDirectory()) { if (!['bin', 'obj', 'Privado', 'Lang'].includes(e.name)) sources(p, out); }
    else if (/\.(cs|xaml)$/.test(e.name)) out.push(read(p));
  }
  return out;
}
const CODE = sources('src').join('\n');

test('the sidebar\'s pages get their AutomationId from the registry, and its groups NavGroup_<group>', () => {
  assert.ok(PAGES.length >= 10, `${PAGES.length} pages read from src/Core/PageRegistry.cs`);
  for (const id of ['NavNet', 'NavServers', 'NavRegions', 'NavAccounts', 'NavConfigs', 'NavProfiles', 'NavLog', 'NavSettings']) assert.ok(PAGES.some((p) => p.id === id), `the registry has ${id}`);
  assert.match(NAV, /AutomationProperties\.SetAutomationId\(b, holdsName \? p\.AutomationId \?\? "Nav_" \+ p\.Id : "Grp_" \+ p\.Id\);/, 'the page\'s button carries the registry\'s AutomationId');
  assert.equal([...NAV.matchAll(/AutomationProperties\.SetAutomationId\([ht], "NavGroup_" \+ (?:key|g)\);/g)].length, 2, 'the list\'s titles and the tiles are NavGroup_<group>');
});

test('the script opens a page\'s own group when the page is hidden in it', () => {
  const map = SCRIPT.match(/\$NavGroups = @\{([^}]*)\}/);
  assert.ok(map, 'the script keeps each page\'s group');
  const groups = Object.fromEntries([...map[1].matchAll(/(Nav\w+) = '(\w+)'/g)].map((m) => [m[1], m[2]]));
  for (const p of PAGES.filter((p) => p.group !== 'Bottom')) assert.equal(groups[p.id], p.group, `${p.id} is in the ${p.group} group`);
  assert.ok(SCRIPT.includes("$id = 'NavGroup_' + $NavGroups[$nav]"), 'Page opens NavGroup_<group>');
  // the window is known by a page that is always in view (the foot of the sidebar), not one a closed group hides
  assert.doesNotMatch(SCRIPT, /if \(ById \$w 'Nav(?!Settings')/);
});

test('every AutomationId the script looks for is an x:Name of the app or a page of the sidebar', () => {
  const ids = new Set();
  // ById $script:Win 'X' and ById $w 'X', and the ids kept in lists ('NavNet', @('PartPhoneBox', 'NavNet', ...), the doors)
  for (const m of SCRIPT.matchAll(/ById\s+\$[\w:]+\s+'([A-Za-z0-9_]+)'/g)) ids.add(m[1]);
  for (const m of SCRIPT.matchAll(/'((?:Nav|Part|Door|Tour)[A-Z][A-Za-z0-9]*)'/g)) ids.add(m[1]);
  for (const id of ['NavNet', 'NavRegions', 'NavSettings', 'PartPhoneBox', 'PartAccountsBox', 'PartConfigsBox', 'PartProfilesBox', 'DoorRegionsBtn',
    'DoorLaterBtn', 'RegionsTestBtn', 'RegionsClosestBtn', 'RegionsDiagBtn', 'RegionsWarningFold', 'StatsSeeBtn', 'StatsPreviewText', 'ContactsText',
    'CloseToTrayBox', 'RegionPresetSave', 'DialogInput', 'DialogOk', 'UpdateBtn', 'RejoinBtn', 'MoreBtn', 'MoreText']) assert.ok(ids.has(id), `the script no longer uses ${id}`);
  const missing = [...ids].filter((id) => !NAMES.has(id) && !PAGES.some((p) => p.id === id));
  assert.deepEqual(missing, [], `not an x:Name or a page of the sidebar in the app: ${missing.join(', ')}`);
});

test('the texts the script clicks or compares are the app\'s own', () => {
  // buttons and menu lines found by name, and the words of the Test each region button and the Regions title
  const texts = ["Don't send", 'Send stats', 'See the full list', 'Before you start', 'Turn off and close', 'Keep and close', 'Quit', 'Open',
    'Closest 3', 'Allow all', 'Test each region', 'Stop the test', 'Join', '{0} only', 'not blocked yet', 'CS2 can play in {0} of {1} regions',
    'All {0} regions allowed: CS2 picks as usual'];
  for (const t of texts) assert.ok(CODE.includes(t), `the app no longer says "${t}"`);
  for (const t of ["Don't send", 'Send stats', 'Turn off and close', 'Keep and close', 'Closest 3', 'Allow all', 'Test each region', 'Stop the test', 'Quit', 'Open']) {
    assert.ok(SCRIPT.includes(`'${t}'`) || SCRIPT.includes(`"${t}"`), `the script no longer uses "${t}"`);
  }
});

test('the Log lines the script waits for are written by the app', () => {
  const lines = ['Regions: Test each region, ', '(stopped)', 'picked in the notification area menu',
    'Phone features (Connection, Servers) are off', 'is available on GitHub.', "the project's server didn't answer (", "), so GitHub is asked.",
    'Update check failed: ', 'You were ', 'marked as banned on ', 'banned the IP you have now', ', so the rejoin also switches account.',
    'log in to ', 'CS2 was started without -condebug', "the console.log the app reads isn't growing", 'Regions diagnostics'];
  for (const l of lines) assert.ok(CODE.includes(l), `the app no longer writes "${l}"`);
  for (const re of ['Regions: Test each region,', 'picked in the notification area menu', 'Phone features \\(Connection, Servers\\) are off',
    "the project's server didn't answer", 'so the rejoin also switches account', 'CS2 was started without -condebug', "the console\\.log the app reads isn''t growing"]) assert.ok(SCRIPT.includes(re), `the script no longer waits for ${re}`);
});

test('the Firewall rule, the IP sites and the icon\'s message are the app\'s', () => {
  assert.match(CODE, /RulePrefix = Name;/);
  assert.match(CODE, /public const string Name = "Pickroute";/);
  assert.ok(CODE.includes('RulePrefix + " - CS2 regions turned off"'));
  assert.ok(SCRIPT.includes("'Pickroute - CS2 regions turned off'"));
  for (const site of ['api.ipify.org', 'ipv4.icanhazip.com', 'checkip.amazonaws.com', 'ipwho.is']) {
    assert.ok(CODE.includes(`https://${site}`), `the app no longer asks ${site}`);
    assert.ok(SCRIPT.includes(`'${site}'`), `the script no longer watches ${site}`);
  }
  assert.ok(CODE.includes('CallbackMsg = 0x8000 + 0x51') && CODE.includes('WmRButtonUp = 0x205'), 'the icon\'s callback changed');
  assert.ok(SCRIPT.includes('0x8051') && SCRIPT.includes('0x205'));
  assert.ok(CODE.includes('"SRT_UPDATE_URL"') && SCRIPT.includes('SRT_UPDATE_URL'));
  // the real install's data: in the new folder, or in the older one of a copy that hasn't moved yet
  assert.ok(CODE.includes('public const string InstallFolder = Name;') && CODE.includes('public const string LegacyDisplayName = "CS2 IP Changer";')
    && SCRIPT.includes("foreach ($d in 'Pickroute', 'CS2 IP Changer')") && SCRIPT.includes('"$d\\SRT_Dados"'));
  // the settings the script changes in its own copy still exist with these names
  for (const p of ['PartConfigs', 'StreamerMode', 'CloseToTray', 'ProtectOnStart', 'CheckUpdates', 'CountUpdateCheck', 'LastGithubCheck', 'LastUpdateCheck', 'LastDailyCheck', 'UpdateLatest', 'UpdateLatestTest', 'TestVersions']) {
    assert.match(CODE, new RegExp(`public (bool|bool\\?|string|DateTime\\?) ${p} \\{ get; set; \\}`), `Settings.${p} is gone`);
  }
});

test('the script never deletes, never types into Steam and never sends stats', () => {
  assert.doesNotMatch(SCRIPT, /\bRemove-Item\b|\brm\s|\bdel\s|\.Delete\(/i);
  assert.doesNotMatch(SCRIPT, /password|palavra-passe/i);
  assert.ok(SCRIPT.includes('"Don\'t send"'));
});

test('PowerShell parses the script', { skip: process.platform !== 'win32' }, () => {
  const ps = `$e = $null; [void][System.Management.Automation.Language.Parser]::ParseFile('${join(ROOT, 'tools', 'teste-real.ps1').replace(/'/g, "''")}', [ref]$null, [ref]$e); $e.Count`;
  const r = spawnSync('powershell', ['-NoProfile', '-Command', ps], { encoding: 'utf8' });
  assert.equal(r.status, 0, r.stderr);
  assert.equal(r.stdout.trim(), '0', 'PowerShell found errors in tools/teste-real.ps1');
});

// Save-Task keeps the Start with Windows tasks of the real install; one that isn't there (no older copy, so no "CS2 IP Changer")
// is skipped. Run as the script runs it (Stop), schtasks' "cannot find the file" on stderr ended the run before the real app.
test('saving the Start with Windows tasks skips one that isn\'t there, under Stop', { skip: process.platform !== 'win32' }, () => {
  const fn = (name) => {
    const at = SCRIPT.indexOf(`function ${name}`);
    assert.ok(at >= 0, `the script has ${name}`);
    const end = SCRIPT.indexOf('\n}\n', at);
    return SCRIPT.slice(at, end + 2);
  };
  const ps = [
    "$ErrorActionPreference = 'Stop'",
    "$Out = $env:TEMP",
    "$TaskNames = 'Pickroute test task that is not there 7f3a'",
    fn('Save-Task'),
    "$r = @(Save-Task); 'saved ' + $r.Count",
  ].join('\n');
  const r = spawnSync('powershell', ['-NoProfile', '-Command', ps], { encoding: 'utf8' });
  assert.equal(r.status, 0, r.stderr);
  assert.equal(r.stdout.trim(), 'saved 0', r.stdout + r.stderr);
});

// The whole script with -Exe (a small file, no build) and a stand-in for the cmdlet that asks for the UAC: the elevated part is never started, so no
// UAC. The stand-in refuses the UAC, or plays an elevated part that dies at once, or one that ends (its last line) with a code.
function run(elevated) {
  const dir = mkdtempSync(join(tmpdir(), 'teste-real-teste-'));
  const exe = join(dir, 'Pickroute.exe');
  writeFileSync(exe, 'not a real exe');
  const out = join(dir, 'out');
  const end = `'{"fase":"2 Admin","passo":"Fim da parte elevada","estado":"OK","detalhe":"","captura":"","hora":"00:00:00"}'`;
  const fake = {
    recusado: "throw 'The operation was canceled by the user.'",
    morreu: '',
    acabou: `Add-Content -Path (Join-Path $env:TESTE_REAL_OUT 'resultados.jsonl') -Value ${end} -Encoding UTF8`,
    'acabou-com-1': `Add-Content -Path (Join-Path $env:TESTE_REAL_OUT 'resultados.jsonl') -Value ${end} -Encoding UTF8; $c = 1`,
  }[elevated];
  const ps = [
    `\${function:Start-Process} = { $c = 0; ${fake}; $o = [pscustomobject]@{ ExitCode = $c }; $o | Add-Member ScriptMethod WaitForExit { }; $o }`,
    // never the real cmdlet (it would ask for the UAC)
    "if ((Get-Command Start-Process).CommandType -ne 'Function') { exit 99 }",
    `& '${join(ROOT, 'tools', 'teste-real.ps1').replace(/'/g, "''")}' -Exe '${exe.replace(/'/g, "''")}' -Out '${out.replace(/'/g, "''")}'`,
    'exit $LASTEXITCODE',
  ].join('\n');
  const r = spawnSync('powershell', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', ps], { encoding: 'utf8', env: { ...process.env, TESTE_REAL_OUT: out }, timeout: 120000 });
  const rows = readFileSync(join(out, 'resultados.jsonl'), 'utf8').split(/\r?\n/).filter(Boolean).map((l) => JSON.parse(l.replace(/^\uFEFF/, '')));
  return { status: r.status, rows, text: r.stdout + r.stderr };
}

test('a refused UAC, or an elevated part that dies before its end, fails the run', { skip: process.platform !== 'win32' }, () => {
  const refused = run('recusado');
  assert.notEqual(refused.status, 99, 'the stand-in for the UAC was used');
  assert.equal(refused.status, 1, `a refused UAC passed:\n${refused.text}`);
  assert.ok(refused.rows.some((r) => r.passo === 'UAC' && r.estado === 'FALHA'), JSON.stringify(refused.rows));
  const died = run('morreu');
  assert.equal(died.status, 1, `an elevated part that wrote nothing passed:\n${died.text}`);
  assert.ok(died.rows.some((r) => r.passo === 'Fim da parte elevada' && r.estado === 'FALHA'), JSON.stringify(died.rows));
});

test('an elevated part that reaches its end passes, unless it exits with another code', { skip: process.platform !== 'win32' }, () => {
  const ok = run('acabou');
  assert.equal(ok.status, 0, `${ok.text}\n${JSON.stringify(ok.rows)}`);
  assert.ok(ok.rows.every((r) => r.estado === 'OK'), JSON.stringify(ok.rows));
  const one = run('acabou-com-1');
  assert.equal(one.status, 1, one.text);
  assert.ok(one.rows.some((r) => r.estado === 'FALHA' && /codigo 1/.test(r.detalhe)), JSON.stringify(one.rows));
});

// The app's Firewall rules counted with a stand-in for Get-NetFirewallRule: no rule of that name is 0, a Firewall that can't be
// read stops the check (the run notes a FALHA) instead of reading as 0 rules
test('a Firewall that can\'t be read is an error, not "0 rules"', { skip: process.platform !== 'win32' && 'not Windows' }, () => {
  const rules = (body) => {
    const ps = [
      `$ast = [System.Management.Automation.Language.Parser]::ParseFile('${join(ROOT, 'tools', 'teste-real.ps1').replace(/'/g, "''")}', [ref]$null, [ref]$null)`,
      "foreach ($f in $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) { if ($f.Name -in 'Rules', 'Firewall-Rules') { . ([scriptblock]::Create($f.Extent.Text)) } }",
      "$ErrorActionPreference = 'Stop'; $Prefixes = 'Pickroute - *'",
      `function Get-NetFirewallRule { [CmdletBinding()] param($DisplayName) ${body} }`,
      "try { 'rules ' + (Rules) } catch { 'error ' + $_.Exception.Message }",
    ].join('\n');
    return spawnSync('powershell', ['-NoProfile', '-Command', ps], { encoding: 'utf8' }).stdout.trim();
  };
  assert.equal(rules("Write-Error -Message 'No MSFT_NetFirewallRule objects found' -Category ObjectNotFound"), 'rules 0');
  assert.equal(rules("'a'; 'b'"), 'rules 2');
  assert.match(rules("Write-Error -Message 'Access is denied' -Category PermissionDenied"), /^error the Firewall couldn't be read: Access is denied/);
  assert.match(SCRIPT, /\n {2}\$r = Firewall-Rules \$RegionsRule\n/, 'the regions rule is read the same way');
  assert.match(SCRIPT, /Get-NetTCPConnection -ErrorAction Stop/);
  assert.match(SCRIPT, /Get-DnsClientCache -ErrorAction Stop/);
});
