// The VirusTotal line of the release notes (tools/release-notes.mjs): node --test tools/release-notes.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { withVt, vtLine } from './release-notes.mjs';

const rel = { version: '1.2.0', sha256: 'ab'.repeat(32), virustotal: { flagged: 1, engines: 70 } };
const link = `https://www.virustotal.com/gui/file/${'ab'.repeat(32)}/detection`;

test('release notes: the VirusTotal line goes at the end once, with the result and the link of release.json', () => {
  const out = withVt('## Pickroute 1.2.0\r\n\r\n### The download\r\n- Only Pickroute.exe.\r\n\r\n', rel);
  assert.ok(out.endsWith(`- Only Pickroute.exe.\n\nVirusTotal: flagged by [1 of 70 engines](${link}).\n`), out);
  assert.equal(withVt(out, rel), out, 'run again, nothing changes');
  assert.ok(!out.includes('\r'));
});

test('release notes: a line already there is replaced, not added again', () => {
  const old = `Intro.\n\nVirusTotal: flagged by [0 of 66 engines](https://www.virustotal.com/gui/file/${'cd'.repeat(32)}/detection).\n`;
  const out = withVt(old, rel);
  assert.equal(out.match(/^VirusTotal: /gm).length, 1);
  assert.ok(out.includes(link) && !out.includes('cd'.repeat(32)));
});

test('release notes: no SHA-256, no line', () => {
  assert.throws(() => withVt('x', { ...rel, sha256: '' }));
});

test('release notes: the notes of the release on the site carry the line site-pages writes', () => {
  const now = JSON.parse(readFileSync(new URL('../site/release.json', import.meta.url), 'utf8'));
  const notes = readFileSync(new URL(`../docs/release-${now.version}.md`, import.meta.url), 'utf8');
  assert.ok(notes.includes(vtLine(now)), `docs/release-${now.version}.md: node tools/site-pages.mjs`);
});
