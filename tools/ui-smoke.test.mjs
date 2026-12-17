// tools/ui-smoke.ps1 without the app: node --test tools/ui-smoke.test.mjs. Its own functions, taken from the script by PowerShell's
// parser, run on a made-up run (what was found, whether the walk ended) and a known list in a temporary folder.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SCRIPT = join(ROOT, 'tools', 'ui-smoke.ps1');
const SRC = readFileSync(SCRIPT, 'utf8').replace(/\r\n/g, '\n');
const tmp = mkdtempSync(join(tmpdir(), 'ui-smoke-teste-'));
const KNOWN = '# the known list\nname|Settings|Button|Old\t1\n';

/** -Update at the end of a run that found these (key -> count) and did or didn't walk to the end: its exit code and the known list after. */
function update(found, ended) {
  const known = join(tmp, `known-${Math.random().toString(36).slice(2)}.txt`);
  writeFileSync(known, KNOWN);
  const q = (s) => `'${s.replace(/'/g, "''")}'`;
  const ps = [
    `$ast = [System.Management.Automation.Language.Parser]::ParseFile(${q(SCRIPT)}, [ref]$null, [ref]$null)`,
    "foreach ($f in $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) { if ($f.Name -in 'Add-Finding', 'Listable', 'Write-Known') { . ([scriptblock]::Create($f.Extent.Text)) } }",
    "function Say([string]$s) { Write-Host $s }",
    'function Quit([int]$code, [string]$why) { Write-Host $why; exit $code }',
    `$Known = ${q(known)}; $t0 = Get-Date; $ok = $${ended}; $Found = @{}`,
    ...Object.entries(found).map(([k, n]) => `Add-Finding ${q(k)} 'detail' ${n}`),
    "if (-not (Get-Command Write-Known -ErrorAction SilentlyContinue)) { exit 99 }",
    'Write-Known',
    'exit 98',
  ].join('\n');
  const r = spawnSync('powershell', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', ps], { encoding: 'utf8', timeout: 60_000 });
  return { status: r.status, text: r.stdout + r.stderr, known: readFileSync(known, 'utf8').replace(/\r\n/g, '\n') };
}

test('-Update never writes the known list after a crash, a skipped part or a walk that stopped', { skip: process.platform !== 'win32' && 'not Windows' }, () => {
  for (const [what, found, ended] of [
    ['a crash', { 'crash|ui thread': 1, 'name|Log|Button|X': 1 }, true],
    ['a page not looked at', { 'skip|NavLog|went away before its turn': 1 }, true],
    ['a walk that stopped', { 'name|Log|Button|X': 1 }, false]]) {
    const r = update(found, ended);
    assert.equal(r.status, 1, `${what}: ${r.text}`);
    assert.match(r.text, /Known list NOT written/, what);
    assert.equal(r.known, KNOWN, `${what}: the known list is as it was`);
  }
});

test('-Update after a clean walk writes what it saw, keeping the head, and no crash, old name, IP or skip ever goes on it', { skip: process.platform !== 'win32' && 'not Windows' }, () => {
  const r = update({ 'name|Log|Button|X': 2, 'cut|Settings|Text': 1, 'oldname|About': 1, 'ip|Net': 1 }, true);
  assert.equal(r.status, 0, r.text);
  assert.equal(r.known, '# the known list\ncut|Settings|Text\t1\nname|Log|Button|X\t2\n');
});

test('what the walk couldn\'t open or pick is a finding, not a silent catch', () => {
  const menus = SRC.slice(SRC.indexOf('function Visit-Menus'), SRC.indexOf('function Side-Pages'));
  assert.doesNotMatch(menus, /catch \{ \}/, 'a drop-down or fold that couldn\'t be opened');
  assert.equal((menus.match(/catch \{ Add-Finding "skip\|/g) ?? []).length, 2);
  assert.match(SRC, /went away before its turn"; Add-Finding "skip\|\$id\|went away before its turn"/);
  assert.match(SRC, /try \{ \$s\.GetCurrentPattern\(\$Sel\)\.Select\(\) \} catch \{ Add-Finding "skip\|\$sub\|couldn't be picked"[^}]*; continue \}/);
});
