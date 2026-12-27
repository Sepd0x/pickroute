// What the docs and the site say about the app, held to what the code does: node --test tools/docs-facts.test.mjs
// An AI assistant once marked "usage stats on by default" as a weak point because the README said it three times, while the app asks
// at the first start, with Send stats and Don't send, before anything is sent (src/App.xaml.cs, StatsGate). Fails when a text that people
// or AIs read says the stats are on by default again, in any language of the site. No browser needed.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { withoutUpdateCheck } from './update-check-parts.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const LANGS = ['', 'pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/'];
const guides = readdirSync(join(ROOT, 'site'), { withFileTypes: true })
  .filter((d) => d.isDirectory() && !LANGS.includes(d.name + '/') && existsSync(join(ROOT, 'site', d.name, 'index.html'))).map((d) => d.name);
const PAGES = LANGS.flatMap((l) => ['', ...guides.map((g) => g + '/')].map((g) => `site/${l}${g}index.html`));
const DOCS = ['README.md', 'docs/PRIVACY-AND-SECURITY.md', 'docs/FAQ.md', 'docs/SETUP.md', 'docs/FEATURES.md', 'site/llms.txt', 'tools/site-pages.mjs'];
// a sentence (or a list item, a table cell) that names the stats
const sentences = (s) => s.replace(/<[^>]+>/g, ' ').split(/(?<=[.!?;|])\s+|\n/);

// "on by default" next to the stats, in each language of the site (the words the translations used before)
const STATS = /stats|statistics|telemetry|estatísticas|estadísticas|статистик|istatistik/i;
const DEFAULT = /on by default|enabled by default|ligadas por padrão|vêm ligadas|activadas por defecto|vienen activadas|по умолчанию|varsayılan olarak açık/i;

test('docs facts: no text says the usage stats are on by default (the app asks before anything is sent)', () => {
  for (const f of [...DOCS, ...PAGES]) {
    const bad = sentences(read(f)).filter((x) => STATS.test(x) && DEFAULT.test(x));
    assert.deepEqual(bad.map((x) => x.trim().slice(0, 160)), [], `${f} says the stats are on by default`);
  }
  for (const lang of ['pt-br', 'es', 'ru', 'tr', 'de', 'pl']) {
    const units = Object.values(JSON.parse(read(`tools/i18n/${lang}.json`))).flatMap((g) => Object.entries(g));
    const bad = units.filter(([en, t]) => STATS.test(en) && DEFAULT.test(en) || STATS.test(t) && DEFAULT.test(t)).map(([en]) => en.slice(0, 100));
    assert.deepEqual(bad, [], `tools/i18n/${lang}.json still has a stats text that says on by default`);
  }
});

// Rows with an install ID are deleted after 90 days, not 12 months (worker/stats, RETAIN_DAYS; the push of the
// texts goes out with the deploy of that Worker). Every text that says how long, and the app's notice, says 90 days.
test('docs facts: the stats are kept 90 days, everywhere it is said', () => {
  const long = /12 months|12 meses|12 месяц|12 ay\b|12 Monate|12 miesięcy|one year|a year/i;
  for (const f of ['README.md', 'docs/PRIVACY-AND-SECURITY.md', 'site/llms.txt', 'src/Core/Telemetry.cs', ...PAGES.filter((p) => p.includes('is-it-safe'))]) {
    const t = read(f);
    assert.match(t, /90 days|90 dias|90 días|90 дней|90 gün|90 Tage|90 dni/, `${f} says how long the stats are kept`);
    assert.deepEqual(sentences(t).filter((x) => long.test(x) && /deleted|kept|apagad|borran|удаляются|silinir|gelöscht|usuwan/i.test(x)).map((x) => x.trim().slice(0, 120)), [], `${f} still says 12 months`);
  }
  for (const lang of ['pt-BR', 'es', 'ru', 'tr', 'de', 'pl'].filter((l) => existsSync(join(ROOT, 'src', 'Lang', `${l}.json`)))) {
    const notice = Object.entries(JSON.parse(read(`src/Lang/${lang}.json`))).find(([k]) => k.startsWith('Kept by the author'));
    assert.ok(notice && notice[0].includes('for 90 days') && /90/.test(notice[1]) && !/12/.test(notice[1]), `src/Lang/${lang}.json: the notice says 90 days`);
  }
});

// The Quick start used to put the phone first as a must, so someone who only wants the server picker read that they need a
// phone. Two paths of the same weight now, and the phone is only asked in the second.
test('docs facts: the Quick start has two paths of the same weight, and only the phone path asks for a phone', () => {
  const readme = read('README.md');
  const qs = readme.slice(readme.indexOf('## Quick start'), readme.indexOf('\n## ', readme.indexOf('## Quick start') + 5));
  const regions = qs.indexOf('### Pick your CS2 regions (no phone)'), phone = qs.indexOf('### Play on community servers through your phone');
  assert.ok(regions > 0 && phone > regions, 'the two paths, regions first');
  const steps = (s) => (s.match(/^\d\. \*\*/gm) || []).length;
  const a = qs.slice(regions, phone), b = qs.slice(phone);
  assert.equal(steps(a), 3, 'three steps to pick regions');
  assert.equal(steps(b), 3, 'three steps through the phone');
  assert.doesNotMatch(qs.slice(0, phone), /phone with mobile data/, 'no phone asked before the phone path');
  assert.match(a, /Pick my regions/);
  assert.match(b, /Play through my phone/);
  assert.match(read('docs/SETUP.md'), /\(\.\.\/README\.md#pick-your-cs2-regions-no-phone\).*\(\.\.\/README\.md#play-on-community-servers-through-your-phone\)/);
});

// The sentences AI answers need to cite the server picker, only our half (what the others do is said only once it is
// read in their code). Each is what the code does: Regions.Rule (one rule, the game's exe), KeepRegionRule (30 s), Allow all
// and --restore (Firewall.Remove and Guard.RestoreAll, the app's rules only).
test('docs facts: the server picker sentences are in the README, the region guide, the home page and llms.txt', () => {
  const perGame = "Pickroute writes one outbound Windows Firewall rule per game, for that game's exe only, so Steam and everything else are not touched.";
  const stays = /The rule stays when Pickroute is closed, is read back every 30 seconds while it is open, and comes out with (\*\*)?Allow all( \(block off\))?(\*\*)? or (`|<code>)?Pickroute\.exe --restore(`|<\/code>)?, without resetting Windows Firewall or touching other rules\./;
  for (const f of ['README.md', 'site/cs2-region-picker/index.html', 'site/llms.txt']) {
    const t = read(f).replace(/&#39;/g, "'");
    assert.ok(t.includes(perGame), `${f}: one rule per game, for its exe only`);
    assert.match(t, stays, `${f}: stays, read back every 30 s, comes out without resetting the Firewall`);
  }
  const only = 'Only want the CS2 server picker? It works without a phone, a VPN or a Steam sign-in';
  assert.ok(read('site/index.html').includes(only), 'the home page says it on the Regions card');
  assert.ok(read('site/llms.txt').includes(only), 'llms.txt says it');
  // the text search engines and AI tools read first opens with the server picker, its rule for cs2.exe only and CS2's own console
  assert.match(read('site/index.html'), /<meta name="description" content="Free CS2 server picker[^"]*cs2\.exe only[^"]*CS2's console confirms[^"]*">/);
  for (const lang of ['pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/']) assert.doesNotMatch(read(`site/${lang}index.html`), /Only want the CS2 server picker/, `site/${lang}: translated`);
  // what the other pickers do only where it links to their code (site/cs2-server-picker-comparison/): the
  // README's sentence carries the link; the home, the region guide and llms.txt say it in their own words, next to that page
  assert.match(read('README.md'), /Other pickers block the relay IPs for every program on the PC \(\[[^\]]+\]\(https:\/\/sepd0x\.github\.io\/pickroute\/cs2-server-picker-comparison\/\)\)/);
  for (const f of ['site/cs2-region-picker/index.html', 'site/index.html', 'site/llms.txt']) assert.doesNotMatch(read(f), /Other pickers block/, f);
});

// What needs admin and what only runs with it (src/app.manifest asks for admin for the whole app; no helper), in the
// README and the safety guide, the same rows, and the attestation check right under it.
test('docs facts: What needs administrator is the same table in the README and the safety guide, with gh attestation verify', () => {
  const plain = (s) => s.replace(/<[^>]+>|`/g, '').replace(/\\\\/g, '\\').replace(/&#39;/g, "'").trim();
  const readme = read('README.md');
  const md = readme.slice(readme.indexOf('| What needs administrator | Why |')).split('\n').filter((l, i, a) => a.slice(0, i + 1).every((x) => x.startsWith('|')))
    .slice(2).map((l) => l.split('|').slice(1, 3).map(plain));
  assert.equal(md.length, 4, 'four rows in the README');
  const guide = read('site/is-it-safe/index.html');
  const i = guide.indexOf('id="what-needs-administrator"');
  assert.ok(i > 0, 'the safety guide has the section');
  const html = [...guide.slice(i, guide.indexOf('</table>', i)).matchAll(/<tr><td[^>]*>(.*?)<\/td><td[^>]*>(.*?)<\/td><\/tr>/g)].map((m) => [plain(m[1]), plain(m[2])]);
  assert.deepEqual(html, md, 'the guide has the README rows');
  const cmd = 'gh attestation verify Pickroute.exe -R Sepd0x/pickroute';
  assert.ok(readme.indexOf(cmd) > readme.indexOf('| What needs administrator |') && readme.indexOf(cmd) < readme.indexOf('**Updates are checked with a signature.**'), 'README: the command right under the table');
  assert.ok(guide.indexOf(cmd, i) > i, 'the guide: the command in the section');
  assert.match(read('src/app.manifest'), /requireAdministrator/, 'the whole app asks for admin (what the paragraph says)');
});

// Lines that went old with a release. Pickroute's row of the comparison said "Latest release 12 Nov 2026" after 1.0.1;
// it now comes from site/release.json, like the download lines.
test('docs facts: our comparison row has the latest release date, and no old version or exe name is left', () => {
  const rel = JSON.parse(read('site/release.json'));
  const day = new Date(`${rel.published}T12:00:00Z`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
  // the comparison is its own page; its row Latest release reads the date from release.json
  const guide = read('site/cs2-server-picker-comparison/index.html');
  const row = guide.match(/<tr><th scope="row">Latest release<\/th>(.*?)<\/tr>/)?.[1] || '';
  assert.match(row, new RegExp(`<td class="us"[^>]*>${day} \\(${rel.version.replace(/\./g, '\\.')}\\)</td>`), `Pickroute's cell says ${day}`);
  assert.match(read('tools/site-pages.mjs'), /`\$\{day\(rel\.published\)\} \(\$\{rel\.version\}\)`/, 'the builder reads it from release.json');
  const llms = read('site/llms.txt');
  assert.doesNotMatch(llms, /Version: 1\.0\.0 \(27 November 2026\) is the first stable release/);
  assert.match(llms, /stable since 1\.0\.0 \(27 November 2026\)/);
  assert.doesNotMatch(llms, /The Windows file is still called CS2IPChanger\.exe/);
  const setup = read('docs/SETUP.md');
  // The installed copy is Pickroute.exe in C:\Program Files\Pickroute too: no older name or folder in the setup guide
  assert.doesNotMatch(setup, /CS2IPChanger|CS2 IP Changer/, 'SETUP says Pickroute.exe and its folders');
  assert.match(setup, /run `Pickroute\.exe --restore`/);
});

// The basis is consent, GDPR art. 6(1)(a). "Legitimate interest" never comes back, in any language.
test('docs facts: no text gives legitimate interest as the basis of the stats, in any language', () => {
  const OLD = /legitimate interest|6\(1\)\(f\)|interesse legítimo|interés legítimo|законный интерес|meşru menfaat|berechtigtes Interesse|uzasadniony interes/i;
  for (const f of [...DOCS, ...PAGES, 'tools/site-legal.mjs']) if (existsSync(join(ROOT, f))) assert.doesNotMatch(withoutUpdateCheck(read(f)), OLD, f);
  for (const lang of ['pt-br', 'es', 'ru', 'tr', 'de', 'pl']) assert.doesNotMatch(withoutUpdateCheck(read(`tools/i18n/${lang}.json`)), OLD, `tools/i18n/${lang}.json`);
  // the update check's own basis is there, where it is explained
  for (const f of ['README.md', 'docs/PRIVACY-AND-SECURITY.md', 'site/is-it-safe/index.html']) assert.match(read(f), /legitimate interest \(GDPR art\. 6\(1\)\(f\)\)/, f);
  for (const f of ['README.md', 'docs/PRIVACY-AND-SECURITY.md', 'site/is-it-safe/index.html']) assert.match(read(f), /your consent \(GDPR art\. 6\(1\)\(a\)\)/, f);
});

// With "ban" in the home's title, AI assistants refused or warned, and someone who only wants the
// server picker didn't see it. The five home titles say the server picker first and the IP over mobile data next; the H1 and the
// cs2-ip-ban guide stay.
test('docs facts: the home titles say server picker first and never ban or bypass, in five languages', () => {
  const BAN = /\bban\b|bypass|contornar|evade|обход|\baş\b|banını/i;
  for (const lang of LANGS) {
    const h = read(`site/${lang}index.html`);
    const title = h.match(/<title>([^<]*)<\/title>/)[1];
    assert.ok(title.startsWith('Pickroute: ') && title.length <= 60, `site/${lang}: ${title}`);
    assert.doesNotMatch(title, BAN, `site/${lang}: the title says ban`);
    for (const m of ['og:title', 'twitter:title']) assert.equal(h.match(new RegExp(`(?:property|name)="${m}" content="([^"]*)"`))[1], title, `site/${lang}: ${m} is the title`);
  }
  assert.equal(read('site/index.html').match(/<title>([^<]*)<\/title>/)[1], 'Pickroute: CS2 server picker and mobile data IP changer');
  // the README's tagline follows: the two doors, the server picker first, no ban or bypass
  const tagline = read('README.md').match(/<p align="center">\n\s*<b>([^<]*)<\/b><br>\n\s*([^\n]*)\n<\/p>/);
  assert.ok(tagline && tagline[1].startsWith('CS2 server picker') && /cs2\.exe/.test(tagline[2]) && /home IP/.test(tagline[2]), 'README: the tagline under the title');
  assert.doesNotMatch(tagline[1] + tagline[2], BAN, 'README: the tagline says ban');
  assert.ok(existsSync(join(ROOT, 'site/cs2-ip-ban/index.html')), 'the cs2-ip-ban guide stays');
});

test('docs facts: README, the privacy page, llms.txt and the safety guide say what the first start does', () => {
  const said = /first start asks, with Send stats and Don't send, before any usage stats are sent/;
  for (const f of ['README.md', 'site/llms.txt']) assert.match(read(f), said, f);
  // a new install asks in its Setup options step: README and llms.txt say so, and the site says it in one sentence
  for (const f of ['README.md', 'site/llms.txt']) assert.match(read(f), /a new install asks in its Setup options step instead/, f);
  const site = /you're asked once, when you install or at the first start, with Send stats and Don't send, before any usage stats are sent/;
  for (const f of ['site/is-it-safe/index.html', 'site/index.html']) assert.match(read(f), site, f);
  assert.match(read('README.md'), /Closing the question counts as Don't send/);
  assert.match(read('docs/PRIVACY-AND-SECURITY.md'), /only if you accept them at the first start \(the question comes before any usage stats are sent/);
  // the code behind it: the notice is answered before the app opens, and closing it (false) is Don't send
  const app = read('src/App.xaml.cs');
  // (an install over an older copy's settings is also asked again, not a first start: AskedAgain can carry more than had > 0)
  assert.match(app, /var on = ask\(\);\n(?:\s*\/\/[^\n]*\n)?\s*return new\(true, JustAccepted: true, AskedAgain: had > 0[^,]*, Off: !on\);/);
});

// 1.2.0 sends a crash report when the person presses Send. Where the README says so, the site's privacy text (in every language)
// and llms.txt say it too: what it carries, that the person sees all of it, and that nothing goes without Send.
test('docs facts: the crash report is told on the site (every language) and in llms.txt, as the README tells it', () => {
  assert.match(read('README.md'), /Crash reports only with Send/);
  const llms = read('site/llms.txt');
  assert.match(llms, /^- Crash report \(since 1\.2\.0\):.*shows the whole report, with Send and Don't send, and it is sent only if the person presses Send/m);
  assert.match(llms, /taken out before it is shown/);
  const says = {
    '': [/the whole crash report/, /only if you press Send/, /taken out before you see it/],
    'pt-br/': [/relatório de falha inteiro/, /só é enviado se você apertar Send/, /tirados antes de você ver/],
    'es/': [/informe de fallo completo/, /Solo se envía si pulsas Send/, /se quitan antes de que lo veas/],
    'ru/': [/весь записанный отчёт о сбое/, /только если нажать «Отправить»/, /убираются до того, как вы его увидите/],
    'tr/': [/çökme raporunun tamamını/, /yalnızca Gönder'e basarsan gider/, /sen görmeden önce çıkarılır/],
  };
  for (const [l, res] of Object.entries(says)) {
    const page = read(`site/${l}is-it-safe/index.html`).replace(/&#39;|&apos;/g, "'");
    for (const re of res) assert.match(page, re, `site/${l}is-it-safe`);
  }
});

// The Worker keeps a few bits of a hash of the sender's IP for each report of the day (worker/stats/src/feedback.js, ipMark). "Never
// writes the IP" alone isn't the whole truth while it does
test('docs facts: while the server keeps a mark made from the IP of who sends a report, the privacy texts say so', () => {
  const bits = read('worker/stats/src/feedback.js').match(/FEEDBACK_IP_BITS = (\d+)/)?.[1];
  if (!bits) return;
  for (const f of ['README.md', 'docs/PRIVACY-AND-SECURITY.md', 'docs/TELEMETRY.md'])
    assert.match(read(f).replace(/\s+/g, ' '), /mark made from the (?:sender's )?IP and the day \(thousands of addresses share the same one/, f);
});

// Hiding an idea only marks it (worker/stats/src/ideas.js, moderate): its votes stay in the database, so the README can't say they go
test('docs facts: the votes of a hidden idea are not said to be deleted', () => {
  const ideas = read('worker/stats/src/ideas.js');
  const hide = ideas.slice(ideas.indexOf("b.op === 'hide')"), ideas.indexOf("b.op === 'merge')"));
  assert.ok(hide.length > 50 && !/DELETE FROM idea_votes/.test(hide), 'hiding an idea deletes its votes now: say so in the README');
  assert.doesNotMatch(read('README.md'), /or the idea is taken off the list/);
  assert.match(read('README.md'), /An idea the developer hides keeps its votes/);
});
