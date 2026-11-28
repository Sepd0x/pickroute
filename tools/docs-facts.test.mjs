// What the docs and the site say about the app, held to what the code does (28 Nov. 2026): node --test tools/docs-facts.test.mjs
// That day ChatGPT marked "usage stats on by default" as a weak point because the README said it three times, while the app asks
// at the first start, with Accept and Turn off, before anything is sent (src/App.xaml.cs, StatsGate). Fails when a text that people
// or AIs read says the stats are on by default again, in any language of the site. No browser needed.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const LANGS = ['', 'pt-br/', 'es/', 'ru/', 'tr/'];
const guides = readdirSync(join(ROOT, 'site'), { withFileTypes: true })
  .filter((d) => d.isDirectory() && !LANGS.includes(d.name + '/') && existsSync(join(ROOT, 'site', d.name, 'index.html'))).map((d) => d.name);
const PAGES = LANGS.flatMap((l) => ['', ...guides.map((g) => g + '/')].map((g) => `site/${l}${g}index.html`));
const DOCS = ['README.md', 'docs/PRIVACY-AND-SECURITY.md', 'docs/FAQ.md', 'docs/SETUP.md', 'docs/FEATURES.md', 'site/llms.txt', 'tools/site-pages.mjs'];
// a sentence (or a list item, a table cell) that names the stats
const sentences = (s) => s.replace(/<[^>]+>/g, ' ').split(/(?<=[.!?;|])\s+|\n/);

// "on by default" next to the stats, in each language of the site (the words the translations used before 28 Nov.)
const STATS = /stats|statistics|telemetry|estatísticas|estadísticas|статистик|istatistik/i;
const DEFAULT = /on by default|enabled by default|ligadas por padrão|vêm ligadas|activadas por defecto|vienen activadas|по умолчанию|varsayılan olarak açık/i;

test('docs facts: no text says the usage stats are on by default (the app asks before anything is sent)', () => {
  for (const f of [...DOCS, ...PAGES]) {
    const bad = sentences(read(f)).filter((x) => STATS.test(x) && DEFAULT.test(x));
    assert.deepEqual(bad.map((x) => x.trim().slice(0, 160)), [], `${f} says the stats are on by default`);
  }
  for (const lang of ['pt-br', 'es', 'ru', 'tr']) {
    const units = Object.values(JSON.parse(read(`tools/i18n/${lang}.json`))).flatMap((g) => Object.entries(g));
    const bad = units.filter(([en, t]) => STATS.test(en) && DEFAULT.test(en) || STATS.test(t) && DEFAULT.test(t)).map(([en]) => en.slice(0, 100));
    assert.deepEqual(bad, [], `tools/i18n/${lang}.json still has a stats text that says on by default`);
  }
});

test('docs facts: README, the privacy page, llms.txt and the safety guide say what the first start does', () => {
  const said = /first start asks, with Accept and Turn off, before anything is sent/;
  for (const f of ['README.md', 'site/llms.txt', 'site/is-it-safe/index.html', 'site/index.html']) assert.match(read(f), said, f);
  assert.match(read('README.md'), /Closing the question counts as Turn off/);
  assert.match(read('docs/PRIVACY-AND-SECURITY.md'), /only if you accept them at the first start \(the question comes before anything is sent/);
  // the code behind it: the notice is answered before the app opens, and closing it (false) is Turn off
  const app = read('src/App.xaml.cs');
  assert.match(app, /var on = ask\(\);\n\s*return new\(true, JustAccepted: true, AskedAgain: had > 0, Off: !on\);/);
});
