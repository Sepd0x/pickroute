// tools/test-skips.mjs and the CI step that uses it for the Worker tests: node --test tools/test-skips.test.mjs (no network).
// The TAP here is node's own: small test files run with node --test --test-reporter=tap.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, readFileSync, readdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';
import { skipsOf, summaryOf, problems } from './test-skips.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const tmp = mkdtempSync(join(tmpdir(), 'test-skips-'));
/** node --test --test-reporter=tap on a test file with this body: its TAP output, in a file. */
function tapOf(name, body) {
  const f = join(tmp, `${name}.test.mjs`);
  writeFileSync(f, `import { test } from 'node:test';\n${body}\n`);
  // without NODE_TEST_CONTEXT: under node --test a child node --test reports to its parent, not as TAP
  const { NODE_TEST_CONTEXT, ...env } = process.env;
  const r = spawnSync(process.execPath, ['--test', '--test-reporter=tap', f], { encoding: 'utf8', timeout: 60_000, env });
  const out = join(tmp, `${name}.tap`);
  writeFileSync(out, r.stdout);
  return { tap: r.stdout, file: out, status: r.status };
}
const check = (file, ...allow) => spawnSync(process.execPath, [join(ROOT, 'tools', 'test-skips.mjs'), file, ...allow.flatMap((a) => ['--allow', a])], { encoding: 'utf8' });

test('a skip node --test exits 0 with is found, with its reason, also one inside a test', () => {
  const r = tapOf('skips', `test('runs', () => {});
test('no wrangler', (t) => t.skip('no wrangler with Miniflare on this PC (npm i -g wrangler@4.101.0)'));
test('no backup', { skip: 'no backup (publish/backup-d1-2026-11-12-antes-indices.sql or D1_BACKUP)' }, () => {});
test('bare', { skip: true }, () => {});`);
  assert.equal(r.status, 0, 'node --test passes with skipped tests: the reason for this tool');
  assert.deepEqual(skipsOf(r.tap).map((s) => [s.name, s.reason]), [
    ['no wrangler', 'no wrangler with Miniflare on this PC (npm i -g wrangler@4.101.0)'],
    ['no backup', 'no backup (publish/backup-d1-2026-11-12-antes-indices.sql or D1_BACKUP)'],
    ['bare', '']]);
  const sum = summaryOf(r.tap);
  assert.deepEqual([sum.tests, sum.pass, sum.fail, sum.cancelled, sum.skipped], [4, 1, 0, 0, 3], 'tests, passed, failed, cancelled, skipped');
  // only the backup's skip is on the list: the one without wrangler and the one with no reason are not
  const bad = problems(r.tap, [/^no backup \(/]);
  assert.equal(bad.length, 2, bad.join(' | '));
  assert.match(bad[0], /no wrangler/);
  assert.match(bad[1], /bare \(no reason given\)/);
  const cli = check(r.file, '^no backup \\(');
  assert.equal(cli.status, 1);
  assert.match(cli.stderr, /skipped, not on the list: no wrangler/);
});

test('all skips on the list pass; a failed test, or no test at all, does not', () => {
  const ok = tapOf('ok', `test('runs', () => {});
test('no backup', { skip: 'no backup (publish/x.sql or D1_BACKUP)' }, () => {});`);
  const cli = check(ok.file, '^no backup \\(');
  assert.equal(cli.status, 0, cli.stderr);
  assert.match(cli.stdout, /1 passed, 1 skipped/);
  const failed = tapOf('failed', `test('breaks', () => { throw new Error('x'); });`);
  assert.match(problems(failed.tap).join(), /1 test\(s\) failed/);
  const none = tapOf('none', '');
  assert.match(problems(none.tap).join(), /ran no test: .*none\.test\.mjs/, 'a file whose tests never registered');
  assert.match(problems('').join(), /no test ran/);
  const named = tapOf('named', `test('Share: the names are written by tools/site-share-regions.mjs', () => {});`);
  assert.deepEqual(problems(named.tap), [], 'a test whose name ends in .mjs is a test, not an empty file');
  assert.equal(check(none.file).status, 1);
});

test('the CI installs wrangler for the Worker tests and allows only the skip of the private backup', () => {
  const wf = readFileSync(join(ROOT, '.github', 'workflows', 'ci.yml'), 'utf8').replace(/\r\n/g, '\n');
  const install = wf.indexOf('npm install -g wrangler@4.101.0');
  const run = wf.indexOf('node --test --test-reporter=tap (Get-ChildItem worker/stats/test/*.test.mjs).FullName > worker-tests.tap');
  const gate = wf.indexOf("node tools/test-skips.mjs worker-tests.tap --allow '^no backup \\('");
  assert.ok(install > 0 && install < run && run < gate, 'wrangler, then the tests into a file, then the skips held to the list');
  const step = wf.slice(run, gate);
  assert.match(step, /\$code = \$LASTEXITCODE/);
  assert.match(step, /if \(\$code -ne 0\) \{ exit \$code \}/, 'a failed test still fails the step');
  // the version the tests ask for
  for (const f of ['forget-queue', 'orcamentos', 'seguranca-1-2-1']) assert.match(readFileSync(join(ROOT, 'worker', 'stats', 'test', `${f}.test.mjs`), 'utf8'), /wrangler@4\.101\.0/);
});

test('the CI runs every tools test, and only the browser tests may skip there (no Playwright on the runner)', () => {
  const wf = readFileSync(join(ROOT, '.github', 'workflows', 'ci.yml'), 'utf8').replace(/\r\n/g, '\n');
  const run = wf.indexOf('node --test --test-reporter=tap (Get-ChildItem tools/*.test.mjs).FullName > tools-tests.tap');
  const gate = wf.indexOf("node tools/test-skips.mjs tools-tests.tap --allow '^no Playwright' --allow '^no WebGL'\n");
  assert.ok(run > 0 && run < gate, 'all of tools/*.test.mjs, then the skips held to the list');
  assert.match(wf.slice(run, gate), /if \(\$code -ne 0\) \{ exit \$code \}/);
  // the skips the browser tests give without Playwright are the ones on the list
  for (const f of readdirSync(join(ROOT, 'tools')).filter((n) => n.endsWith('.test.mjs') && n !== 'test-skips.test.mjs')) {
    const src = readFileSync(join(ROOT, 'tools', f), 'utf8');
    for (const m of src.matchAll(/why = '([^']+)'/g)) assert.match(m[1], /^no Playwright/, `${f}: "${m[1]}"`);
  }
  assert.match(wf, /\n {4}timeout-minutes: 25\n/, 'room for the tools tests');
});
