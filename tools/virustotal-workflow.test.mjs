// The VirusTotal workflows (.github/workflows/virustotal.yml for a release, virustotal-test.yml for test builds) never turn an error
// into a result: node --test tools/virustotal-workflow.test.mjs
// (no network, nothing run on GitHub). A bad key or the rate limit used to read as "VirusTotal doesn't know this exe", and a reply
// with no engines was written as "null of 0 engines" with the job green.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const read = (f) => readFileSync(join(ROOT, '.github', 'workflows', f), 'utf8').replace(/\r\n/g, '\n');
const WF = read('virustotal.yml');
const FILES = { 'virustotal.yml': WF, 'virustotal-test.yml': read('virustotal-test.yml') };
const step = (name, wf = WF) => {
  const at = wf.indexOf(`- name: ${name}\n`);
  assert.ok(at >= 0, `the step "${name}"`);
  const next = wf.indexOf('\n      - name: ', at + 1);
  return next < 0 ? wf.slice(at) : wf.slice(at, next);
};

test('the job runs bash with pipefail, so a curl that fails inside a pipe stops it', () => {
  const job = WF.slice(WF.indexOf('\n  scan:\n'));
  assert.match(job, /\n {4}defaults:\n {6}run:\n {8}shell: bash\n/, 'shell: bash is "bash -eo pipefail" on GitHub (the default has no pipefail)');
  assert.match(FILES['virustotal-test.yml'], /\n {8}shell: bash\n/);
  assert.doesNotMatch(WF, /continue-on-error/);
});

for (const [file, wf] of Object.entries(FILES)) {
test(`${file}: only a 404 for the exe's SHA-256 means "unknown, upload it"; any other answer stops the job`, () => {
  const send = step('Send it to VirusTotal and wait for the result', wf);
  assert.doesNotMatch(send, /if ! vt "\$api\/files\/\$SHA"/, 'a failed lookup is not an unknown file');
  assert.match(send, /code=\$\(curl [^\n]*-w '%\{http_code\}'[^\n]*"\$api\/files\/\$SHA"\)/);
  assert.match(send, /\n\s+200\) ;;\n\s+404\) unknown=1 ;;\n\s+\*\) [^\n]*exit 1 ;;/);
  assert.ok(send.indexOf('404) unknown=1') < send.indexOf('upload_url'), 'the upload only after a 404');
});

test(`${file}: a result with no engines, or not a number, fails instead of being written`, () => {
  const send = step('Send it to VirusTotal and wait for the result', wf);
  const guard = send.indexOf('[ "$engines" -ge 1 ]');
  assert.ok(guard > send.indexOf('engines=$(jq'), 'checked after it is read');
  assert.ok(guard < send.indexOf('GITHUB_STEP_SUMMARY') && guard < send.indexOf('of $engines engines flag it. $link'), 'and before anything is written');
  assert.match(send, /\[\[ "\$flagged" =~ \^\[0-9\]\+\$ && "\$engines" =~ \^\[0-9\]\+\$ \]\] && \[ "\$engines" -ge 1 \] \|\| \{[^\n]*exit 1; \}/);
});
}
