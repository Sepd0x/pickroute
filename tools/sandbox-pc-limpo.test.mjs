// The clean-Windows run (tools/sandbox: pc-limpo.ps1 starts Windows Sandbox with pc-limpo.wsb, dentro.ps1 runs inside) against the
// app's code: node --test tools/sandbox-pc-limpo.test.mjs
// No Sandbox, no app, no admin. Fails when the .wsb names a folder of one PC or a name the launcher doesn't fill in, when the script
// inside looks for an element the app no longer has (an AutomationId is a WPF x:Name) or a text no language file has, or when the
// folders the script expects aren't the ones the .wsb maps. On Windows it also checks that PowerShell parses both scripts.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync } from 'node:fs';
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
