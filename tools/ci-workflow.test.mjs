// The CI workflow (.github/workflows/ci.yml) as an alarm: it runs every day on its own, so a test that depends on the date fails on
// that day and not at the next push, and a red main opens (or adds to) one issue that people watching the repo are told about.
// node --test tools/ci-workflow.test.mjs (no network, nothing run on GitHub).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const WF = readFileSync(join(ROOT, '.github', 'workflows', 'ci.yml'), 'utf8').replace(/\r\n/g, '\n');
// A top-level job's text, up to the next job
function job(name) {
  const at = WF.indexOf(`\n  ${name}:\n`);
  assert.ok(at >= 0, `ci.yml has the job ${name}`);
  const next = WF.slice(at + 1).search(/\n {2}[a-z][\w-]*:\n/);
  return next < 0 ? WF.slice(at) : WF.slice(at, at + 1 + next);
}

test('the CI runs every day on its own, besides pushes to main and pull requests', () => {
  const on = WF.slice(WF.indexOf('\non:'), WF.indexOf('\npermissions:'));
  assert.match(on, /\n {2}push:\n {4}branches: \[main\]/);
  assert.match(on, /\n {2}pull_request:/);
  const cron = on.match(/\n {2}schedule:\n {4}- cron: '([^']+)'/);
  assert.ok(cron, 'a schedule with one cron line');
  const [min, hour, dom, mon, dow] = cron[1].split(' ');
  assert.ok(/^\d+$/.test(min) && /^\d+$/.test(hour) && dom === '*' && mon === '*' && dow === '*', `once a day: ${cron[1]}`);
});

test('a red main opens one fixed issue, or comments on it when it is open, with the run\'s link', () => {
  const red = job('red-main');
  assert.match(red, /\n {4}needs: test\n/);
  const cond = red.match(/\n {4}if: (.+)\n/)[1];
  assert.match(cond, /failure\(\)/, 'only when the tests failed');
  assert.match(cond, /github\.ref == 'refs\/heads\/main'/, 'only on main');
  assert.match(cond, /github\.event_name != 'pull_request'/, 'never for a pull request');
  // the least it needs: write issues, nothing else, and no secret but the run's own token
  assert.match(red, /\n {4}permissions:\n {6}issues: write\n {4}[a-z]/);
  assert.doesNotMatch(red, /secrets\./);
  assert.doesNotMatch(red, /continue-on-error/, 'the alarm itself never fails quietly');
  assert.match(red, /GH_TOKEN: \$\{\{ github\.token \}\}/);
  const title = red.match(/title='([^']+)'/)[1];
  assert.match(red, /gh issue list --state open --search "\\"\$title\\" in:title"/, 'looks for the open issue by its title');
  assert.match(red, /select\(\.title == \\"\$title\\"\)/, 'the exact title, not one that only contains it');
  assert.match(red, /gh issue comment "\$n"/, 'an open one gets a comment');
  assert.match(red, /gh issue create --title "\$title"/, 'else a new one');
  assert.match(red, /RUN: \$\{\{ github\.server_url \}\}\/\$\{\{ github\.repository \}\}\/actions\/runs\/\$\{\{ github\.run_id \}\}/);
  assert.match(red, /\$RUN/, 'the text links the failed run');
  assert.equal(title, 'CI on main is red');
});

test('a green main closes that issue, so the next red one is news again', () => {
  const green = job('green-main');
  assert.match(green, /\n {4}needs: test\n/);
  const cond = green.match(/\n {4}if: (.+)\n/)[1];
  assert.match(cond, /success\(\)/);
  assert.match(cond, /github\.ref == 'refs\/heads\/main'/);
  assert.match(cond, /github\.event_name != 'pull_request'/);
  assert.match(green, /\n {4}permissions:\n {6}issues: write\n {4}[a-z]/);
  assert.match(green, /title='CI on main is red'/);
  assert.match(green, /gh issue close "\$n"/);
  assert.match(green, /\n {4}continue-on-error: true\n/, 'a close that fails doesn\'t turn a green run red');
});

test('the workflow itself still only reads the repo; the test job has no write permission', () => {
  assert.match(WF, /\npermissions:\n {2}contents: read\n/);
  assert.doesNotMatch(job('test'), /\n {4}permissions:/);
});
