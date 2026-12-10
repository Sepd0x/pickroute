// Before the site, winget or Scoop send people to a release (tools/release-gate.mjs): node --test tools/release-gate.test.mjs
// No network: GitHub's answer is made up here, and the tools run with a fetch that gives it (loaded with node --import).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, readFileSync, writeFileSync, existsSync, readdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { releaseProblems, checkRelease, knownBad, knownBadList } from './release-gate.mjs';

const ROOT = fileURLToPath(new URL('..', import.meta.url));
const now = JSON.parse(readFileSync(join(ROOT, 'site', 'release.json'), 'utf8'));
const SHA = 'ab'.repeat(32);
/** A release as GitHub's API gives it: published, stable, signed, with its digest. */
const good = (tag = 'v1.2.2', sha = SHA, size = 1000) => ({
  tag_name: tag, draft: false, prerelease: false, published_at: '2026-12-10T15:53:45Z',
  assets: [{ name: 'Pickroute.exe', size, digest: `sha256:${sha}` }, { name: 'Pickroute.exe.sha256', size: 80 }, { name: 'Pickroute.exe.sha256.sig', size: 97 }],
});
const without = (r, name) => ({ ...r, assets: r.assets.filter((a) => a.name !== name) });

// A fetch that answers with the release in $FAKE_GITHUB_RELEASE and never goes out, loaded before the tool with --import
const tmp = mkdtempSync(join(tmpdir(), 'release-gate-'));
const STUB = join(tmp, 'fake-github.mjs');
writeFileSync(STUB, `const fx = JSON.parse(process.env.FAKE_GITHUB_RELEASE);
globalThis.fetch = async (url) => {
  if (!String(url).startsWith('https://api.github.com/repos/Sepd0x/pickroute/releases/tags/')) throw new Error('no network in this test: ' + url);
  return new Response(JSON.stringify(fx.body ?? { message: 'Not Found' }), { status: fx.status ?? 200, headers: { 'content-type': 'application/json' } });
};
`);
const run = (args, fake) => spawnSync(process.execPath, ['--import', pathToFileURL(STUB).href, ...args], {
  cwd: ROOT, encoding: 'utf8', env: { ...process.env, FAKE_GITHUB_RELEASE: JSON.stringify(fake), GITHUB_TOKEN: '' }, timeout: 60_000,
});

test('release gate: 1.2.0 and 1.2.1 are known bad (a new install is broken), 1.2.2 is not', () => {
  const list = knownBadList();
  for (const v of ['1.2.0', '1.2.1']) {
    assert.ok(list[v] && /new install/.test(list[v]), v);
    assert.ok(knownBad(v) && knownBad(`v${v}`), `${v} and v${v}`);
  }
  assert.equal(knownBad('1.2.2'), null);
  assert.equal(knownBad('1.2.10'), null, 'a version, not a prefix');
  assert.equal(knownBad('toString'), null, 'only the file\'s own versions');
});

test('release gate: a published, stable, signed release with its digest passes; each thing missing is named', () => {
  assert.deepEqual(releaseProblems(good()), []);
  assert.deepEqual(releaseProblems(good(), { tag: 'v1.2.2', sha256: SHA, size: 1000 }), []);
  const one = (r, expect, re) => { const p = releaseProblems(r, expect); assert.equal(p.length, 1, p.join('; ')); assert.match(p[0], re); };
  one({ ...good(), draft: true }, {}, /draft/);
  one({ ...good(), prerelease: true }, {}, /pre-release/);
  one(without(good(), 'Pickroute.exe.sha256.sig'), {}, /\.sig.*never signed/);
  one(without(good(), 'Pickroute.exe.sha256'), {}, /no Pickroute\.exe\.sha256$/);
  one(without(good(), 'Pickroute.exe'), {}, /no Pickroute\.exe/);
  one({ ...good(), assets: good().assets.map((a) => (a.name === 'Pickroute.exe' ? { ...a, digest: undefined } : a)) }, {}, /no SHA-256 digest/);
  one({ ...good(), assets: good().assets.map((a) => (a.name === 'Pickroute.exe' ? { ...a, digest: 'md5:00' } : a)) }, {}, /no SHA-256 digest/);
  one(good('v1.2.1'), {}, /1\.2\.1 is in tools\/known-bad\.json/);
  one(good('v1.2.0'), {}, /1\.2\.0 is in tools\/known-bad\.json/);
  one(good(), { sha256: 'cd'.repeat(32) }, /digest .* release\.json says/);
  one(good(), { size: 999 }, /1000 bytes on GitHub, release\.json says 999/);
  one(good(), { tag: 'v1.2.3' }, /not v1\.2\.3/);
  // a field that isn't there counts as the worst case
  const { draft, ...noDraft } = good();
  assert.match(releaseProblems(noDraft).join(), /draft/);
  assert.deepEqual(releaseProblems(null), ['no release']);
});

test('release gate: checkRelease asks GitHub for that tag and throws with every problem', async () => {
  const asked = [];
  const fake = (status, body) => async (url, init) => { asked.push([url, init]); return new Response(JSON.stringify(body), { status }); };
  assert.equal((await checkRelease('v1.2.2', { sha256: SHA }, { fetch: fake(200, good()), token: 't' })).tag_name, 'v1.2.2');
  assert.equal(asked[0][0], 'https://api.github.com/repos/Sepd0x/pickroute/releases/tags/v1.2.2');
  assert.equal(asked[0][1].headers.authorization, 'Bearer t');
  await assert.rejects(checkRelease('v1.2.3', {}, { fetch: fake(404, { message: 'Not Found' }), token: '' }), /no published release.*draft/);
  await assert.rejects(checkRelease('v1.2.1', {}, { fetch: fake(200, { ...good('v1.2.1'), prerelease: true }), token: '' }),
    (e) => /pre-release/.test(e.message) && /known-bad/.test(e.message));
  await assert.rejects(checkRelease('v1.2.2', {}, { fetch: fake(500, {}), token: '' }), /answered 500/);
});

test('release gate: run alone, it checks site/release.json against GitHub', () => {
  const root = mkdtempSync(join(tmp, 'root-'));
  mkdirSync(join(root, 'site'));
  writeFileSync(join(root, 'site', 'release.json'), JSON.stringify(now));
  const ok = run(['tools/release-gate.mjs', '--root', root], { body: good(now.tag, now.sha256, now.size) });
  assert.equal(ok.status, 0, ok.stderr);
  for (const [what, body] of [['a pre-release', { ...good(now.tag, now.sha256, now.size), prerelease: true }],
    ['another exe', good(now.tag, 'cd'.repeat(32), now.size)], ['no .sig', without(good(now.tag, now.sha256, now.size), 'Pickroute.exe.sha256.sig')]]) {
    const r = run(['tools/release-gate.mjs', '--root', root], { body });
    assert.equal(r.status, 1, what);
    assert.match(r.stderr, /release-gate: site\/release\.json points to/, what);
  }
  assert.equal(run(['tools/release-gate.mjs', '--root', root], { status: 404 }).status, 1, 'a draft is not public: 404');
});

test('release gate: site-pages.mjs --release refuses a draft, a pre-release, no .sig, no digest and a known bad version, and leaves release.json', () => {
  const root = mkdtempSync(join(tmp, 'site-'));
  mkdirSync(join(root, 'site'));
  const before = JSON.stringify(now, null, 1) + '\n';
  writeFileSync(join(root, 'site', 'release.json'), before);
  const cases = [
    ['a draft (not public)', 'v1.2.3', { status: 404 }],
    ['a pre-release', 'v1.2.3', { body: { ...good('v1.2.3'), prerelease: true } }],
    ['no .sig', 'v1.2.3', { body: without(good('v1.2.3'), 'Pickroute.exe.sha256.sig') }],
    ['no digest', 'v1.2.3', { body: { ...good('v1.2.3'), assets: good('v1.2.3').assets.map((a) => ({ ...a, digest: undefined })) } }],
    ['1.2.1', 'v1.2.1', { body: good('v1.2.1') }],
  ];
  for (const [what, tag, fake] of cases) {
    const r = run(['tools/site-pages.mjs', '--root', root, '--release', tag, '--vt', '0/69'], fake);
    assert.notEqual(r.status, 0, what);
    assert.match(r.stderr, /can't go on the site or a package manager/, what);
    assert.equal(readFileSync(join(root, 'site', 'release.json'), 'utf8'), before, `${what}: release.json untouched`);
  }
  // a good one goes through: release.json takes GitHub's digest and size (the pages after it aren't in this folder, so it stops there)
  const r = run(['tools/site-pages.mjs', '--root', root, '--release', 'v1.2.3', '--vt', '0/69'], { body: good('v1.2.3', 'ef'.repeat(32), 4242) });
  const after = JSON.parse(readFileSync(join(root, 'site', 'release.json'), 'utf8'));
  assert.equal(after.tag, 'v1.2.3', r.stderr);
  assert.equal(after.sha256, 'ef'.repeat(32), 'the SHA-256 is GitHub\'s digest');
  assert.equal(after.size, 4242);
});

test('release gate: winget and Scoop write nothing for a release GitHub does not show as published, stable and signed with that hash', () => {
  for (const [tool, files] of [['tools/winget/make.mjs', (d) => join(d, 's', 'Sepd0x', 'Pickroute', now.version)], ['tools/scoop/make.mjs', (d) => d]]) {
    for (const [what, fake] of [['a pre-release', { body: { ...good(now.tag, now.sha256, now.size), prerelease: true } }],
      ['not published', { status: 404 }], ['no .sig', { body: without(good(now.tag, now.sha256, now.size), 'Pickroute.exe.sha256.sig') }],
      ['another exe on GitHub', { body: good(now.tag, 'cd'.repeat(32), now.size) }], ['another size', { body: good(now.tag, now.sha256, now.size + 1) }]]) {
      const out = mkdtempSync(join(tmp, 'pkg-'));
      const r = run([tool, '--out', out], fake);
      assert.equal(r.status, 1, `${tool}, ${what}`);
      assert.match(r.stderr, /nothing written/, `${tool}, ${what}`);
      assert.ok(!existsSync(files(out)) || readdirSync(files(out)).length === 0, `${tool}, ${what}: no file`);
    }
    const out = mkdtempSync(join(tmp, 'pkg-'));
    const r = run([tool, '--out', out], { body: good(now.tag, now.sha256, now.size) });
    assert.equal(r.status, 0, `${tool}: ${r.stderr}`);
    assert.ok(readdirSync(files(out)).length > 0, `${tool}: the manifest is written`);
  }
});

test('release gate: the Pages workflow runs only after the CI passed on a push to main, from that commit, and checks the release', () => {
  const wf = readFileSync(join(ROOT, '.github', 'workflows', 'pages.yml'), 'utf8').replace(/\r\n/g, '\n');
  const on = wf.slice(wf.indexOf('\non:'), wf.indexOf('\npermissions:'));
  assert.match(on, /workflow_run:\n\s+workflows: \[CI\]\n\s+types: \[completed\]\n\s+branches: \[main\]/);
  assert.ok(!/^\s+push:/m.test(on), 'no push trigger: the site never goes out before the CI');
  assert.match(readFileSync(join(ROOT, '.github', 'workflows', 'ci.yml'), 'utf8'), /^name: CI$/m, 'the CI workflow is the one named');
  const build = wf.slice(wf.indexOf('\n  build:'), wf.indexOf('\n  deploy:'));
  assert.match(build, /github\.event\.workflow_run\.conclusion == 'success'/);
  assert.match(build, /github\.event\.workflow_run\.event == 'push'/, 'not a pull request\'s run');
  assert.match(build, /github\.event\.workflow_run\.head_repository\.full_name == github\.repository/, 'not a fork');
  assert.match(build, /ref: \$\{\{ github\.event\.workflow_run\.head_sha \|\| github\.sha \}\}/, 'the commit the CI tested');
  assert.match(build, /actions\/workflows\/ci\.yml\/runs\?head_sha=\$SHA&status=success/, 'by hand, only on a commit the CI passed');
  const gate = build.indexOf('run: node tools/release-gate.mjs');
  assert.ok(gate > build.indexOf('actions/checkout@') && gate < build.indexOf('actions/upload-pages-artifact@'), 'the release is checked before the site is packed');
  assert.match(wf.slice(wf.indexOf('\n  deploy:')), /needs: build/);
});
