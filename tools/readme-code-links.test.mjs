// The links from the docs to the code (28 Nov. 2026): node --test tools/readme-code-links.test.mjs
// An AI assistant looked for the region block in src/Core/Firewall.cs and src/Core/Regions.cs, never reached src/Core/Network/, and wrote
// that this part "is based on the author's docs". README.md > Where it is in the code, the region guide (Check it in the code, in
// every language) and site/llms.txt now say where each promise is kept. Fails when a linked file isn't in the repo, when a function
// named next to it isn't declared in that file, or when the three stop saying the same. No browser, no network.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const CODE = 'https://github.com/Sepd0x/pickroute/';
const URL = String.raw`https:\/\/github\.com\/Sepd0x\/pickroute\/(blob|tree)\/main\/`;

/** The section of a Markdown or text file from its heading to the next heading of the same level. */
function section(text, heading) {
  const i = text.indexOf(heading);
  assert.ok(i >= 0, `no "${heading}"`);
  const level = heading.match(/^#+/)[0];
  const next = text.slice(i + heading.length).search(new RegExp(`\\n${level} `));
  return next < 0 ? text.slice(i) : text.slice(i, i + heading.length + next);
}

// Every link to the repo, with the functions named after it: [ { kind, path, names } ]
const fromMarkdown = (s) => [...s.matchAll(new RegExp(String.raw`\[\x60([^\x60]+)\x60\]\(${URL}([^)\s]+)\)(?: \(((?:\x60\w+\x60(?:, )?)+)\))?`, 'g'))]
  .map((m) => (assert.equal(m[1], m[3], `the link text ${m[1]} is the path it goes to`), { kind: m[2], path: m[3], names: [...(m[4] || '').matchAll(/\x60(\w+)\x60/g)].map((x) => x[1]) }));
const fromHtml = (s) => [...s.matchAll(new RegExp(String.raw`<a href="${URL}([^"]+)"><code>([^<]+)<\/code><\/a>(?: \(((?:<code>\w+<\/code>(?:, )?)+)\))?`, 'g'))]
  .map((m) => (assert.equal(m[2], m[3], `the link text ${m[3]} is the path it goes to`), { kind: m[1], path: m[2], names: [...(m[4] || '').matchAll(/<code>(\w+)<\/code>/g)].map((x) => x[1]) }));
const fromText = (s) => [...s.matchAll(new RegExp(String.raw`${URL}([^\s,]+)(?: \(([\w, ]+)\))?`, 'g'))]
  .map((m) => ({ kind: m[1], path: m[2], names: (m[3] || '').split(', ').filter(Boolean) }));

// A function, a class or a record is declared in that file (not only called): its name before ( or after class/record/struct
const declares = (src, name) => new RegExp(String.raw`\b(class|record|struct|interface)\s+${name}\b`).test(src)
  || new RegExp(String.raw`^[ \t]*(?:(?:public|internal|private|protected|static|async|sealed|override|virtual|readonly|unsafe|extern)\s+)*[\w<>\[\],.?]+(?:\s*<[^>]*>)?\s+${name}\s*\(`, 'm').test(src);

// the table only (the line under it links the tests, which the guide says in its own words)
const README = fromMarkdown(section(read('README.md'), '## Where it is in the code').split('\n').filter((l) => l.startsWith('|')).join('\n'));
const LLMS = fromText(section(read('site/llms.txt'), '## Where it is in the code'));
const GUIDE = (lang) => {
  const html = read(`site/${lang}cs2-region-picker/index.html`);
  const i = html.indexOf('id="check-it-in-the-code"');
  assert.ok(i > 0, `site/${lang}cs2-region-picker: no Check it in the code`);
  return fromHtml(html.slice(i, html.indexOf('</table>', i)));
};
const key = (l) => l.map((x) => `${x.path} ${x.names.join(',')}`);

test('code links: the README section names the files the plan asked for, each file is in the repo and each function is declared there', () => {
  const must = ['src/Core/Network/Regions.cs Rule', 'src/Core/Network/Firewall.cs Apply', 'src/Views/MainWindow.Regions.cs KeepRegionRule',
    'src/Core/Network/Guard.cs RestoreAll', 'tools/restore.cmd ', 'src/App.xaml.cs StatsGate', 'src/Core/Telemetry.cs ', 'worker/stats ',
    'src/Core/Steam/ProfileSwitcher.cs SessionStore', 'src/Core/Autostart.cs '];
  for (const m of must) assert.ok(key(README).some((k) => k.startsWith(m.trim()) && (m.endsWith(' ') || k.split(' ')[1].split(',').includes(m.split(' ')[1]))), `README: ${m.trim()}`);
  assert.ok(key(README).some((k) => k.startsWith('src/Core/Network/Firewall.cs ') && k.includes('Verify')), 'README: Firewall.cs (Verify)');
  assert.ok(key(README).some((k) => k.startsWith('src/Core/Updater.cs')), 'README: src/Core/Updater.cs');
  for (const { kind, path, names } of [...README, ...LLMS, ...GUIDE('')]) {
    const full = join(ROOT, path);
    assert.ok(existsSync(full), `${path} is in the repo`);
    assert.equal(kind, statSync(full).isDirectory() ? 'tree' : 'blob', `${path}: a folder links with tree/, a file with blob/`);
    for (const n of names) assert.ok(declares(read(path), n), `${n} is declared in ${path}`);
  }
});

test('code links: the region guide in every language and llms.txt link the same files and functions as the README', () => {
  assert.ok(README.length >= 12, `the README section has its links (${README.length})`);
  for (const lang of ['', 'pt-br/', 'es/', 'ru/', 'tr/']) assert.deepEqual(key(GUIDE(lang)), key(README), `site/${lang}cs2-region-picker`);
  assert.deepEqual(key(LLMS), key(README), 'site/llms.txt');
  // the guide's page links to the README's code on main, never to a line number (lines move)
  for (const l of [...README, ...LLMS]) assert.doesNotMatch(l.path, /#L\d+/);
  assert.ok(read('README.md').indexOf('## Where it is in the code') > read('README.md').indexOf('## Is it safe?'), 'the section comes after Is it safe?');
  assert.ok(read('README.md').indexOf('## Where it is in the code') < read('README.md').indexOf('## Pickroute or a VPN?'), 'and before Pickroute or a VPN?');
  assert.ok(CODE.length > 0);
});

test('code links: the CI runs this test', () => {
  assert.match(read('.github/workflows/ci.yml'), /node --test tools\/readme-code-links\.test\.mjs/);
});
