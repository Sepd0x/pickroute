// Builds the guide pages of the site (site/<slug>/index.html) and site/sitemap.xml from the pages below, and puts the
// latest release (site/release.json: version, size, date, SHA-256, VirusTotal) into the home page, the guides, README.md
// and site/llms.txt, so the download line and the VirusTotal link are never typed by hand.
// The look comes from site/index.html (its <style>), so the pages always match the home page. Run: node tools/site-pages.mjs
// After a release: node tools/site-pages.mjs --release v0.1.0-beta.10 --vt 0/69 (the VirusTotal run's summary gives N/M).
// --root <folder> (or SITE_ROOT=<folder>) reads and writes site/ and README.md in that folder, a copy of the repo's (the
// tests use it); the dates that come from git, the theme and the translations are still the repo's own.
// The end of lines never counts: every file is read with LF, and written only when its text changed (a Windows checkout
// with Git's autocrlf has CRLF; a page that differs only by that is the same page and keeps its date).
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { join, dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFileSync } from 'node:child_process';
import { readTheme } from './design-tokens.mjs';
import { stamp, pagesOf, LANGS, same, write as writeLanguages } from './site-i18n.mjs';
import { shotFile, shotAlt } from './shot-names.mjs';
import { readPhones, phonesHtml } from './site-phones.mjs';
import { withVt } from './release-notes.mjs';
import { checkRelease, knownBad, EXE as GATE_EXE } from './release-gate.mjs';

const arg = (name) => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : null; };
const repo = join(dirname(fileURLToPath(import.meta.url)), '..');
const root = resolve(arg('--root') || process.env.SITE_ROOT || repo);
const site = join(root, 'site');
const BASE = 'https://sepd0x.github.io/pickroute/';
const REPO = 'https://github.com/Sepd0x/pickroute';
const today = new Date().toISOString().slice(0, 10);
const readText = (file) => readFileSync(file, 'utf8').replace(/\r\n/g, '\n');
const put = (file, s) => { if (!existsSync(file) || !same(readFileSync(file, 'utf8'), s)) writeFileSync(file, s); };

// ------------------------------------------------------------ the latest release, from one file
const RELEASE = join(site, 'release.json');
if (arg('--release')) {
  // Read from GitHub's public API, so the size, the date and the SHA-256 are the release's own. Only a release that is published,
  // stable, signed, has GitHub's own digest of Pickroute.exe and isn't in tools/known-bad.json (tools/release-gate.mjs); the SHA-256
  // is that digest, never the .sha256 next to the exe (whoever makes a fake exe makes its .sha256 too).
  const tag = arg('--release'), vt = arg('--vt'), was = JSON.parse(readFileSync(RELEASE, 'utf8'));
  const r = await checkRelease(tag);
  const exe = r.assets.find((a) => a.name === GATE_EXE);
  const sha = exe.digest.slice('sha256:'.length);
  const m = /^(\d+)\/(\d+)$/.exec(vt || '');
  if (!m && sha !== was.sha256) throw new Error('--vt <flagged>/<engines> is needed for a new exe (from the VirusTotal run of this release)');
  const next = { ...was, asset: exe.name, tag, version: tag.replace(/^v/, ''), published: r.published_at.slice(0, 10), size: exe.size, sha256: sha,
    virustotal: m ? { flagged: +m[1], engines: +m[2] } : was.virustotal };
  writeFileSync(RELEASE, JSON.stringify(next, null, 1) + '\n');
  console.log(`site/release.json: ${next.tag}, ${next.size} bytes, ${next.sha256.slice(0, 12)}…, VirusTotal ${next.virustotal.flagged}/${next.virustotal.engines}`);
}
const rel = JSON.parse(readFileSync(RELEASE, 'utf8'));
if (knownBad(rel.version)) throw new Error(`site/release.json: ${knownBad(rel.version)}. Point it to a good release: node tools/site-pages.mjs --release v<version> --vt <flagged>/<engines>`);
// The exe of that one release, with its tag in the address, never releases/latest/download: a release someone else marks
// Latest doesn't change what the buttons give, and the file a button gives is the one whose SHA-256 the site shows.
const EXE = `${REPO}/releases/download/${rel.tag}/${rel.asset}`;
// Its page on GitHub (notes, checksums, the .sig), with the tag too.
const NOTES = `${REPO}/releases/tag/${rel.tag}`;
// A download link written by hand or by an older run: the latest one, or one with any tag.
const EXE_LINK = /https:\/\/github\.com\/Sepd0x\/(?:cs2-ip-changer|pickroute)\/releases\/(?:latest\/download|download\/v[0-9A-Za-z.+-]+)\/[^")<\s]+/g;
// A link to the release page: releases/latest or a tag page.
const NOTES_LINK = /href="https:\/\/github\.com\/Sepd0x\/(?:cs2-ip-changer|pickroute)\/releases\/(?:latest|tag\/v[0-9A-Za-z.+-]+)"/g;
const VT = `https://www.virustotal.com/gui/file/${rel.sha256}/detection`;
const size = `${(rel.size / 1048576).toFixed(1)} MB`;   // counted like GitHub's release page and the browsers (1 MB = 1024 KB)
const day = (iso) => new Date(`${iso}T12:00:00Z`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
const short = rel.version.replace(/^\d+\.\d+\.\d+-/, '');   // beta.9
const vtText = `${rel.virustotal.flagged} of ${rel.virustotal.engines} engines`;
// The line under each Download button: what you get, and where the notes and checksums are.
const relLine = `v${rel.version} · ${size} · ${day(rel.published)} · <a href="${NOTES}">Release notes and checksums</a>`;
// How to check a download, the same on the site and in the README: against the full SHA-256 of release.json (never against a
// .sha256 that came with the file: whoever makes a fake exe makes its .sha256 too), and an attestation only from the Release workflow.
const HASH_CHECK = `(Get-FileHash .\\${rel.asset}).Hash -eq '${rel.sha256}'`;
const ATTEST = `gh attestation verify ${rel.asset} -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`;

// git only reads here: when a file was first added, and when it last changed.
const git = (...a) => { try { return execFileSync('git', a, { cwd: repo, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim(); } catch { return ''; } };
const firstAdded = (file) => git('log', '--diff-filter=A', '--format=%cs', '--', file).split('\n').filter(Boolean).pop() || today;
const lastChanged = (file) => (git('status', '--porcelain', '--', file) ? today : git('log', '-1', '--format=%cs', '--', file)) || today;

// One marked spot in a file: <!--rel:name-->...<!--/rel-->. A missing mark stops the build, so nothing is left old by mistake.
const fill = (textIn, name, value, file) => {
  const re = new RegExp(`<!--rel:${name}-->[\\s\\S]*?<!--/rel-->`, 'g');
  if (!re.test(textIn)) throw new Error(`${file}: the mark <!--rel:${name}--> is missing`);
  return textIn.replace(re, `<!--rel:${name}-->${value}<!--/rel-->`);
};
const vtLinks = (s) => s.replace(/https:\/\/www\.virustotal\.com\/gui\/file\/[0-9a-f]{64}\/detection/g, VT);

// The home page: the download lines, the VirusTotal link and the release facts in its JSON-LD.
{
  const file = join(site, 'index.html');
  let s = readText(file);
  s = fill(s, 'line', relLine, 'site/index.html');
  s = fill(s, 'vt', `${rel.virustotal.flagged} of ${rel.virustotal.engines}`, 'site/index.html');
  s = fill(s, 'ver', `v${rel.version}`, 'site/index.html');
  s = fill(s, 'sha', rel.sha256, 'site/index.html');
  if (!/data-peek="\d+\/\d+\|engines/.test(s)) throw new Error('site/index.html: the guides index has no VirusTotal peek');
  s = s.replace(/data-peek="\d+\/\d+\|engines/, `data-peek="${rel.virustotal.flagged}/${rel.virustotal.engines}|engines`);
  s = vtLinks(s)
    // The link card with the version in its address: Discord, X and others keep a card for days, a new address fetches it again
    .replaceAll(/img\/social-preview\.png(\?v=[^"]*)?"/g, `img/social-preview.png?v=${rel.version}"`)
    .replaceAll(EXE_LINK, EXE)
    .replaceAll(NOTES_LINK, `href="${NOTES}"`)
    .replace(/("softwareVersion": )"[^"]*"/, `$1"${rel.version}"`)
    .replace(/("datePublished": )"[^"]*"/, `$1"${rel.firstRelease}"`)
    .replace(/("dateModified": )"[^"]*"/, `$1"${rel.published}"`)
    .replace(/("fileSize": )"[^"]*"/, `$1"${size}"`)
    .replace(/("downloadUrl": )"[^"]*"/, `$1"${EXE}"`);
  put(file, s);
}
// README.md: the download line under the button, the size in Quick start and the VirusTotal result.
{
  const file = join(root, 'README.md');
  let s = readText(file);
  s = fill(s, 'line', `<a href="${EXE}">${rel.asset}</a> · v${rel.version} · ${size} · ${day(rel.published)} · <a href="${NOTES}">release notes and checksums</a>`, 'README.md');
  s = fill(s, 'size', size, 'README.md');
  // Check your download: the full hash, the PowerShell line that compares with it and the attestation from the Release workflow
  s = fill(s, 'sha', `\`${rel.sha256}\``, 'README.md');
  if (!/^\(Get-FileHash .*$/m.test(s)) throw new Error('README.md: the Get-FileHash line of Check your download is missing');
  s = s.replace(/^\(Get-FileHash .*$/m, () => HASH_CHECK).replaceAll(/^gh attestation verify .*$/gm, ATTEST);
  s = fill(s, 'vt', `${short}: flagged by [${vtText}](${VT})`, 'README.md');
  // the VirusTotal badge in the row under the title (the other badges read GitHub live, through shields.io)
  const deep = readTheme().AccentDeepColor.slice(1);
  s = fill(s, 'vtbadge', `<a href="${VT}"><img src="https://img.shields.io/badge/VirusTotal-${rel.virustotal.flagged}%2F${rel.virustotal.engines}-${deep}" alt="VirusTotal: flagged by ${vtText}"></a>`, 'README.md');
  // the Download buttons and the Quick start link (written by hand) follow the same exe
  s = s.replaceAll(EXE_LINK, EXE)
    // the "latest release" link in Quick start goes to the same release (the stable badge under the title still reads GitHub live)
    .replaceAll(/\]\(https:\/\/github\.com\/Sepd0x\/(?:cs2-ip-changer|pickroute)\/releases\/(?:latest|tag\/v[0-9A-Za-z.+-]+)\)/g, `](${NOTES})`);
  put(file, vtLinks(s));
}
// site/llms.txt: the status line and the direct download.
{
  const file = join(site, 'llms.txt');
  let s = readText(file);
  if (!/^Status: .*$/m.test(s) || !/^Download: .*$/m.test(s)) throw new Error('site/llms.txt: the Status: or Download: line is missing');
  s = s.replace(/^Status: .*$/m, `Status: stable. Latest release ${rel.version} (${rel.published}). Free, no account. Not affiliated with Valve.`)
    .replace(/^Download: .*$/m, `Download: ${EXE} (${rel.asset}, ${size}, SHA-256 ${rel.sha256}, VirusTotal: flagged by ${vtText}, ${VT})`)
    .replace(/(latest release: )https:\/\/github\.com\/Sepd0x\/(?:cs2-ip-changer|pickroute)\/releases\/(?:latest|tag\/v[0-9A-Za-z.+-]+)/, `$1${NOTES}`);
  put(file, s);
  // the same file at the root of the repository, where readers of llms.txt also look for it (raw.githubusercontent.com/<repo>/main/llms.txt)
  put(join(root, 'llms.txt'), s);
}
// docs/release-<version>.md, the notes of that release: its VirusTotal line (tools/release-notes.mjs). Older notes keep theirs.
{
  const file = join(root, 'docs', `release-${rel.version}.md`);
  if (existsSync(file)) put(file, withVt(readText(file), rel));
}
// site/404.html (written by hand): its Download goes to the same release.
{
  const file = join(site, '404.html');
  put(file, readText(file).replaceAll(EXE_LINK, EXE).replaceAll(NOTES_LINK, `href="${NOTES}"`));
}

// Guide layout: one article in a text column, with a sticky rail (download, contents, a crop of the app) on the right.
// The fonts are the site's own (site/fonts), so the copied style points one folder up.
const home = readText(join(site, 'index.html'));
const themeColor = home.match(/<meta name="theme-color" content="([^"]+)">/)[1];   // from src/Theme.xaml (tools/design-tokens.mjs)
// The home page's own blocks (hero map, viewer, sections) are left out; its media queries stay, they hold the table rules too.
// The home has more than one <style> (the language picker's comes first): the look is the one with the tokens.
const style = [...home.matchAll(/<style>[\s\S]*?<\/style>/g)].map((m) => m[0]).find((x) => x.includes('tokens: tools/design-tokens')).replace(/\/\* home: [\s\S]*?(?=@media \(max-width:1000px\))/, '').replace(/url\((fonts|assets)\//g, 'url(../$1/').replace('</style>', `/* guides */
/* a fallback with Funnel Display's width, so the H1 breaks in the same place before the font arrives (no shift) */
@font-face{font-family:"Funnel Display fb";src:local("Segoe UI Variable Display"),local("Segoe UI"),local("Arial");size-adjust:105.5%}
@font-face{font-family:"Funnel Sans fb";src:local("Segoe UI Variable Text"),local("Segoe UI"),local("Arial");size-adjust:101.4%}
:root{--sans:"Funnel Sans","Funnel Sans fb","Segoe UI Variable Text","Segoe UI",system-ui,-apple-system,Roboto,"Helvetica Neue",Arial,sans-serif;--disp:"Funnel Display","Funnel Display fb","Segoe UI Variable Display","Segoe UI",system-ui,-apple-system,Roboto,"Helvetica Neue",Arial,sans-serif}
.gmain{container-type:inline-size}
/* the stage: this page's piece of the 3D world behind the hero, under the glass header as on the home cover */
.gstage{position:relative;overflow:hidden;margin-top:calc(-1*var(--top-h));padding-top:var(--top-h)}
.gw{position:absolute;inset:0;z-index:0;pointer-events:none}
.gw canvas{display:block;width:100%;height:100%;opacity:0;transition:opacity 1.4s var(--ease-out)}
.gw.ready canvas{opacity:1}
/* the veil: text never sits on the picture without the page's own ground behind it; under the copy it is the ground itself
   (parts of the world outside the shot, a monitor or a leg of the route, showed through behind the headline) */
.gw::after{content:"";position:absolute;inset:0;background:linear-gradient(90deg,var(--bg) 0,var(--bg) calc(var(--gw-l,44%) - 12%),color-mix(in srgb,var(--bg) 90%,transparent) calc(var(--gw-l,44%) - 3%),transparent calc(var(--gw-l,44%) + 6%)),linear-gradient(transparent 84%,var(--bg))}
.ghero{position:relative;z-index:1;display:grid;grid-template-columns:repeat(12,minmax(0,1fr));align-items:center;min-height:min(calc(100svh - var(--top-h)),64rem);padding-block:clamp(2.25rem,1rem + 3.2vw,4.5rem) clamp(5.5rem,4rem + 3vw,7.5rem)}
.ghero-copy{grid-column:1/7;min-width:0;padding-right:clamp(0rem,2vw,2.5rem)}
.ghero-copy>*{position:relative;z-index:2}
.groom{display:none}
.skip{min-height:44px;display:inline-flex;align-items:center}
@media (pointer:coarse){.gstar a,.crumbs a,.checks a{display:inline-flex;align-items:center;min-height:44px;margin-block:-.7rem}}
@media (min-width:600px) and (max-width:900px){.top nav a.hide-s[href$="is-it-safe/"]{display:inline-flex;align-items:center;min-height:44px}}
.crumbs{font:400 .86rem/1.4 var(--sans);color:var(--ink3);margin:0 0 1.5rem;display:flex;flex-wrap:wrap;gap:.2rem .6rem}
.crumbs a{color:var(--ink2);text-decoration:none;display:inline-flex;align-items:center;min-height:24px}@media (hover:hover){.crumbs a:hover{color:var(--ink)}}
@media (pointer:coarse){.crumbs a{min-height:44px}}
.crumbs i{font-style:normal;color:var(--line2)}
.ghero h1{font:500 clamp(2.4rem,1rem + 3.1vw,4.9rem)/.98 var(--disp);letter-spacing:-.045em;margin:0 0 1.4rem;max-width:16ch}
@media (min-width:1100px){.ghero h1{max-width:18ch}.ghero h1.long{max-width:21ch;font-size:clamp(2.4rem,1rem + 2.7vw,4.4rem)}}
.ghero .lead{margin:0;font-size:clamp(1.04rem,.98rem + .25vw,1.16rem);max-width:56ch}
/* under the picture: what it shows in words, and its two buttons */
.gw-foot{position:absolute;right:var(--gutter);bottom:clamp(1.25rem,3svh,2.25rem);width:min(50%,46rem);display:flex;align-items:flex-end;justify-content:flex-end;gap:.75rem 1rem;flex-wrap:wrap}
.gw-cap{flex:1 1 18rem;margin:0;max-width:42ch;font:400 .86rem/1.5 var(--sans);color:var(--ink2);padding:.6rem .85rem;border-radius:8px;background:color-mix(in srgb,var(--bg) 90%,transparent);-webkit-backdrop-filter:blur(8px);backdrop-filter:blur(8px);box-shadow:inset 0 0 0 1px color-mix(in srgb,var(--t-text) 10%,transparent)}
.gw-ctl{display:flex;flex-wrap:wrap;gap:.6rem}
/* with motion the two buttons keep their place before the picture is up, so nothing moves when they appear */
html.fx .gw-ctl button[hidden]{display:inline-flex!important;visibility:hidden}
.gw-ctl .demo{background:color-mix(in srgb,var(--bg) 88%,transparent);-webkit-backdrop-filter:blur(8px);backdrop-filter:blur(8px)}
.gw-pause{width:44px;padding:0;gap:0;justify-content:center;font-size:0;color:var(--ink3)}.gw-pause:focus-visible{color:var(--ink)}@media (hover:hover){.gw-pause:hover{color:var(--ink)}}
.gw-pause::before{content:"";flex:none;width:8px;height:10px;border-inline:2.5px solid currentColor}
.gw-pause[aria-pressed=true]::before,.gw-pause.play::before{border:0;border-left:9px solid currentColor;border-block:5px solid transparent;width:0;height:0}
.gw-pause[aria-pressed=true],.gw-pause.play{background:color-mix(in srgb,var(--t-accent) 16%,transparent);box-shadow:inset 0 0 0 1px var(--t-accent)}
.no-gl .gw,.no-gl .groom,.no-gl .gw-ctl{display:none}
/* on a phone the band shows its own picture (tools/guide-posters.mjs) until the live scene fades in over it (it used to stay
   empty for 4 to 5 s on a real Android phone); on a PC the scene stands beside the text, where the ground is plain */
.gw-poster{display:none}
@media (max-width:999px){.gw-poster{display:block;position:absolute;inset:0;width:100%;height:100%;object-fit:cover}.gw canvas{position:relative}}
@media (max-width:760px){.gw .wd-lab>div{padding:.4rem .55rem;width:max-content;max-width:min(11.5rem,46vw);white-space:normal}.gw .wd-lab b{font-size:.82rem}.gw .wd-lab span,.gw .wd-lab small{font-size:.8125rem}}
/* the app's own screen, at the top of the text: the real screenshot, the crop this page is about */
.gshot{margin:0 0 clamp(2.5rem,1.6rem + 2vw,3.75rem);max-width:42rem}
.gwin{position:relative;margin:0;border-radius:12px;overflow:hidden;background:var(--t-surface);box-shadow:0 0 0 1px rgba(255,255,255,.08),0 40px 90px -40px rgba(0,0,0,.9)}
.gwin::before{content:"";display:block;height:2px;background:var(--t-top)}
.gwin-bar{display:flex;align-items:center;gap:.5rem;padding:.6rem .9rem;background:var(--t-side);border-bottom:1px solid var(--line);font:500 .8rem/1 var(--sans);color:var(--ink2);white-space:nowrap}
.gwin-bar img{width:16px;height:16px;border-radius:4px;flex:none}
.gwin-bar i{font-style:normal;color:var(--ink3)}
.gwin-bar b{font-weight:500;color:var(--ink)}
.gwin-view:focus-visible{outline-offset:-3px}
.gwin-view{display:block;overflow:hidden;aspect-ratio:var(--pa);background:var(--t-side)}
.gwin-view img{max-width:none;width:var(--pw);margin:var(--py) 0 0 var(--px)}
.gshot-cap{padding:.75rem .9rem .8rem;background:var(--t-side);border-top:1px solid var(--line);margin:0;font:400 .8rem/1.5 var(--mono);color:var(--ink3)}
/* contents on a phone (the rail is a PC thing): a short numbered list before the text */
.gtoc-m{display:none}
/* the page's readout: the same instrument as the home page, with one number from this page of the app */
.ro-sig{margin-top:clamp(1.25rem,.8rem + 1.2vw,2rem)}
/* the state beside the number in the ink colour: the scene's light can come through the veil (AA) */
.ghero .ro-state{color:var(--ink);padding:.15rem .45rem;margin:-.15rem -.45rem;border-radius:4px;background:color-mix(in srgb,var(--bg) 88%,transparent)}
.ro-sig .ro-head{padding-top:.9rem;border-top:1px solid var(--line)}
.ro-sig .ro-foot p{margin:0}
.ro-sig .led{background:var(--t-accent)}
.fx .ro-sig .digits{visibility:hidden}
@media (min-width:760px){.ro-sig .ro-num{--ro-size:min(calc((min(100vw,var(--max) + 2*var(--gutter)) - 2*var(--gutter))*6/12/var(--em) - .08em),16svh)}}
/* the number keeps its height while readout.js builds its digits (no shift) */
.ro-sig .ro-num{min-height:.87em}
/* the article on the left, the rail (download and contents) on the right */
.gl{display:grid;grid-template-columns:minmax(0,1fr) 19rem;column-gap:clamp(2.5rem,1rem + 4vw,7rem);align-items:start;padding-top:clamp(2.75rem,1.5rem + 3vw,5rem);padding-bottom:clamp(3.5rem,2rem + 4vw,7rem)}
.gline{border-top:1px solid var(--line)}
.gl>*{grid-column:1;min-width:0}
.rail{grid-column:2;grid-row:1/span 4;align-self:stretch}
.rail-in{position:sticky;top:5.5rem;display:flex;flex-direction:column;gap:2.25rem}
.gcard{position:relative;padding:1.2rem 0 1.1rem;border-top:2px solid var(--t-accent);border-bottom:1px solid var(--line)}
.rail .btn,.gget .btn{width:100%}
.rail .copyrow .btn,.gget .copyrow .btn,.gmore .end .copyrow .btn{width:auto}
.gcard .checks{margin-top:1.1rem;font-size:.86rem;gap:.35rem 1rem;padding:0}
.gcard .checks li{margin:0}
@media (pointer:fine){.get-phone{display:none}}
.toc h2{font:500 .86rem/1.4 var(--sans);color:var(--ink3);margin:0 0 .8rem}
.toc ul{list-style:none;margin:0;padding:0 0 0 1rem;border-left:1px solid var(--line)}
.toc li{position:relative;margin:.45rem 0;font-size:.92rem;line-height:1.4}
.toc a{color:var(--ink3);text-decoration:none;transition:color .2s}
@media (hover:hover){.toc a:hover{color:var(--ink)}}
.toc a::before{content:"";position:absolute;left:calc(-1rem - 1px);top:.1em;bottom:.1em;width:2px;border-radius:2px;background:var(--accent);transform:scaleY(0);transition:transform .3s var(--ease-out)}
.toc a.on{color:var(--ink)}
.toc a.on::before{transform:none}
/* the text: a 68ch column, numbered sections */
.gtext{color:var(--ink2);max-width:42rem;counter-reset:sec}
/* below the first screen the browser lays these out only when they come near (the first layout of the whole guide was
   one 600 ms task on a slow phone); the sizes are guesses until each part has been on screen once, then remembered.
   Guessed per width as they are laid out, without their padding (the guess is the content's height), in rem so they
   grow with the type on big screens: the footer is two columns to 900 px (taller from 760, where the brand gets a row) and four after. With the old guesses
   (1250 px for the footer from 760 to 999 px, 120 for the last line everywhere) the page got shorter as the end came on
   screen, and on a tablet held upright or a phone in Desktop site the name at the end jumped */
.gtext{content-visibility:auto;contain-intrinsic-size:auto 3400px}.gfaq{content-visibility:auto;contain-intrinsic-size:auto 19rem}.gmore{content-visibility:auto;contain-intrinsic-size:auto 45rem}footer .fgrid{content-visibility:auto;contain-intrinsic-size:auto 22.6rem}
@media (min-width:600px){.gmore{contain-intrinsic-size:auto 34.5rem}}@media (min-width:760px){.gmore{contain-intrinsic-size:auto 31rem}footer .fgrid{contain-intrinsic-size:auto 83.5rem}}@media (min-width:901px){.gmore{contain-intrinsic-size:auto 19.5rem}footer .fgrid{contain-intrinsic-size:auto 52.5rem}}@media (min-width:1000px){.gtext{contain-intrinsic-size:auto 2100px}.gmore{contain-intrinsic-size:auto 20rem}}.gshot{content-visibility:auto;contain-intrinsic-size:auto 400px}.gtoc-m{content-visibility:auto;contain-intrinsic-size:auto 260px}footer .legal{content-visibility:auto;contain-intrinsic-size:auto 6rem}
@media (min-width:600px){footer .legal{contain-intrinsic-size:auto 4.6rem}}@media (min-width:820px){footer .legal{contain-intrinsic-size:auto 3.3rem}}@media (min-width:1000px){footer .legal{contain-intrinsic-size:auto 1.3rem}}
/* a touch screen: the links are 44 px rows, so the guides list and the footer are taller */
@media (pointer:coarse){.gmore{contain-intrinsic-size:auto 50rem}}@media (pointer:coarse) and (min-width:600px){.gmore{contain-intrinsic-size:auto 37rem}}@media (pointer:coarse) and (min-width:760px){.gmore{contain-intrinsic-size:auto 32.5rem}footer .fgrid{contain-intrinsic-size:auto 88.1rem}}@media (pointer:coarse) and (min-width:901px){.gmore{contain-intrinsic-size:auto 19.5rem}footer .fgrid{contain-intrinsic-size:auto 56rem}}
.gtext h2::before{content:counter(sec,decimal-leading-zero);content:counter(sec,decimal-leading-zero) / "";display:inline-block;width:3.2rem;font:400 .8rem/1 var(--mono);letter-spacing:0;color:var(--ink3);vertical-align:.55em}
.gtext h2{background:linear-gradient(var(--t-accent),var(--t-accent)) 0 0/3rem 2px no-repeat;counter-increment:sec;color:var(--ink);font:500 clamp(1.7rem,1.1rem + 1.7vw,2.8rem)/1.06 var(--disp);letter-spacing:-.035em;margin:clamp(3.25rem,2.4rem + 2.6vw,5rem) 0 1.2rem;padding-top:clamp(1rem,.8rem + .6vw,1.4rem);border-top:0}
.gtext h2:first-child{margin-top:0;padding-top:clamp(1rem,.8rem + .6vw,1.4rem)}
.gtext h2::before{color:var(--accent)}
.gtext p,.gtext ul,.gtext ol{max-width:none;margin:0 0 1rem}
/* lists read as ledger rows: a hairline between items, no bullets */
.gtext ul{list-style:none;padding:0;border-top:1px solid var(--line)}
.gtext ul>li{margin:0;padding:.85rem 0;border-bottom:1px solid var(--line)}
.gtext ol:not(.tl){padding-left:1.3em}.gtext ol:not(.tl)>li{margin:0 0 .6rem}
.gtext li::marker{color:var(--ink3)}
.gtext b,.gtext strong{color:var(--ink);font-weight:500}
.gtext code{overflow-wrap:anywhere}
/* steps: numbered dots on a line that fills as each step reaches the screen */
.gtext ol.tl{list-style:none;padding:0;margin:1.6rem 0 1.4rem;counter-reset:hs}
.gtext ol.tl>li{counter-increment:hs;position:relative;padding:0 0 1.5rem 3.4rem;margin:0;background:linear-gradient(var(--line),var(--line)) no-repeat .6rem 1.9rem/1px calc(100% - 2.1rem)}
.gtext ol.tl>li:last-child{padding-bottom:0;background:none}
.gtext ol.tl>li::before{content:counter(hs,decimal-leading-zero);content:counter(hs,decimal-leading-zero) / "";position:absolute;left:0;top:.15rem;width:2.2rem;font:400 .8rem/1.4 var(--mono);color:var(--ink3);font-variant-numeric:tabular-nums;transition:color .6s .15s}
.gtext ol.tl>li::after{content:"";position:absolute;left:.6rem;top:1.9rem;bottom:.2rem;width:1px;background:var(--accent);transform-origin:50% 0;transition:transform 1.2s var(--ease-out) .35s}
.gtext ol.tl>li:last-child::after{display:none}
.gtext ol.tl>li.in::before{color:var(--accent)}
@media (prefers-reduced-motion:no-preference){.js .gtext ol.tl>li.rv:not(.in)::after{transform:scaleY(0)}}
.fx-opt .gtext ol.tl>li.rv:not(.in)::after{transform:scaleY(0)}
.gtext ol.howto>li>b:first-child{display:block;font:500 1.08rem/1.35 var(--disp);letter-spacing:-.01em;margin-bottom:.3rem}
/* tables in a frame on a PC */
.gtext .tbl{margin:1.5rem 0 1.25rem}
@media (min-width:761px){
  .gtext .tbl{padding:0;border-block:1px solid var(--line)}
  .gtext tbody tr:last-child>*{border-bottom:0}
  .gtext td.us{padding-left:0;background:none;font-weight:500}
}
/* the comparison: its big table takes the column's whole width, up to 58rem; the words keep their 42rem */
.gtext.wide{max-width:58rem}
.gtext.wide>:not(.vs){max-width:42rem}
.gtext .vs td.us{font-weight:400}
@media (min-width:761px){.gtext .vs table{font-size:.875rem;line-height:1.45;table-layout:fixed}.gtext .vs thead td:first-child,.gtext .vs tbody th{width:8.5rem}.gtext .vs th,.gtext .vs td{padding:.85rem 1rem .85rem 0}}
.gtext .vs code{font-size:.8125rem;overflow-wrap:normal;font-variant-ligatures:none}.gtext .vs .nb{white-space:nowrap}
@media (min-width:761px){.gtext .vs .us{padding-left:.9rem}.gtext .vs td.us{background:rgba(var(--t-accent-rgb),.06)}}
/* its drawing: the same three games, a rule, and what they reach. Boxes and 1 px lines in the page's tokens, flat accent on
   Pickroute's rule, red cross for blocked and the green square for reached (the app's StatusMark), no picture: it is
   translated and read with the text */
.flow{margin:1.75rem 0 1.5rem;display:grid;gap:1rem}
.fl-panel{padding:1.1rem 1.25rem 1.3rem;border:1px solid var(--line);border-radius:12px;background:var(--t-surface)}
.fl-h{margin:0 0 1.1rem!important;display:flex;flex-wrap:wrap;gap:.1rem .75rem;align-items:baseline}
.fl-h b{font:500 1.05rem/1.3 var(--disp);letter-spacing:-.01em}
.fl-h span{font-size:.875rem;color:var(--ink3)}
.fl-grid{display:grid;grid-template-columns:max-content minmax(1.25rem,1fr) minmax(0,10rem) minmax(1.25rem,1fr) max-content minmax(1.25rem,.7fr) minmax(0,7.5rem);grid-template-rows:repeat(3,minmax(2.6rem,auto));row-gap:.5rem;align-items:center;font-size:.9rem;line-height:1.3}
.fl-app{grid-column:1;padding:.5rem .75rem;border:1px solid var(--line2);border-radius:6px;background:var(--bg);color:var(--ink);white-space:nowrap}
/* the line from the game to what it gets, under the rule's box; past it, to the relay, only where it gets through */
.fl-w{grid-column:2/5;height:1px;background:var(--line2)}
.fl-w2{grid-column:6;position:relative;height:1px;background:var(--line2)}
.fl-w2::after{content:"";position:absolute;right:0;top:-3px;width:6px;height:6px;border-top:1px solid var(--line2);border-right:1px solid var(--line2);transform:rotate(45deg)}
.fl-fw,.fl-dst{position:relative;z-index:1;padding:.55rem .75rem;border:1px solid var(--line2);border-radius:6px;background:var(--t-surface2);color:var(--ink);text-align:center;font-size:.8125rem;line-height:1.35}
.fl-fw{grid-column:3}
.fl-fw.us{border-color:var(--t-accent)}
.all .fl-fw,.fl-dst{grid-row:1/4;align-self:stretch;display:flex;flex-direction:column;align-items:center;justify-content:center}
.one .fl-fw{grid-row:1}
/* where the lines were going: Valve's relay in the region turned off */
.fl-dst{grid-column:7;gap:.2rem}
.fl-dst b{font-weight:500}
.fl-dst span{color:var(--ink3);font-size:.75rem}
.fl-grid .r1{grid-row:1}.fl-grid .r2{grid-row:2}.fl-grid .r3{grid-row:3}
.fl-out{grid-column:5;display:flex;align-items:center;gap:.5rem;padding:0 .6rem;color:var(--ink2);white-space:nowrap}
.fl-out i{position:relative;flex:none;width:.625rem;height:.625rem}
.fl-out.ok i{background:var(--t-good);border-radius:2px}
.fl-out.no{color:var(--ink)}
.fl-out.no i::before,.fl-out.no i::after{content:"";position:absolute;left:50%;top:-.1rem;bottom:-.1rem;width:2px;margin-left:-1px;background:var(--t-bad);transform:rotate(45deg)}
.fl-out.no i::after{transform:rotate(-45deg)}
.flow figcaption{font-size:.875rem;line-height:1.5;color:var(--ink3)}
@media (max-width:480px){
  .fl-panel{padding:1rem .75rem 1.1rem;border-radius:16px}
  .fl-grid{grid-template-columns:max-content minmax(.5rem,1fr) minmax(0,5.5rem) minmax(.5rem,1fr) max-content minmax(.6rem,.8fr) max-content;font-size:.8125rem}
  .fl-app{padding:.45rem .4rem}
  .fl-fw{padding:.5rem .25rem;font-size:.6875rem}
  .fl-fw code{white-space:nowrap;overflow-wrap:normal}
  .fl-out{padding:0 .3rem;gap:.3rem}
  /* the relay as a narrow strip, its words read upwards, so the lines keep their length at 360 px */
  .fl-dst{writing-mode:vertical-rl;transform:rotate(180deg);padding:.6rem .3rem;font-size:.75rem;line-height:1.25}
  .fl-dst span{font-size:.6875rem}
}
/* FAQ and related guides */
.gl .gfaq{max-width:42rem;margin-top:clamp(3.25rem,2.4rem + 2.6vw,5rem);padding:clamp(2rem,1.6rem + 1.4vw,3rem) 0 0;border-top:1px solid var(--line)}
.gfaq h2,.gmore h2{font:500 clamp(1.6rem,1.15rem + 1.4vw,2.4rem)/1.08 var(--disp);letter-spacing:-.03em;margin:0 0 1.4rem}
.gfaq details[open] summary{color:var(--ink)}
.gmore{grid-column:1/-1;margin-top:clamp(4rem,2.6rem + 4vw,7rem);padding-top:clamp(2rem,1.6rem + 1.4vw,3rem);border-top:1px solid var(--line)}
.gmore ul{list-style:none;margin:0;padding:0;display:grid;grid-template-columns:minmax(0,1fr);border-top:1px solid var(--line)}
.gmore li{margin:0;min-width:0}
.gmore ul a{position:relative;display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr) 1.25rem;gap:1.5rem;align-items:baseline;padding:1.25rem 0;border-bottom:1px solid var(--line);color:var(--ink);text-decoration:none}
.gmore ul a::before{content:"";position:absolute;left:0;right:0;bottom:-1px;height:1px;background:var(--t-accent);transform:scaleX(0);transform-origin:left;transition:transform .55s var(--ease-out)}
.gmore ul a b{font:500 clamp(1.12rem,1rem + .4vw,1.35rem)/1.25 var(--disp);letter-spacing:-.015em}
.gmore ul a span{color:var(--ink3);font-size:.92rem;line-height:1.45}
.gmore ul a svg{width:1.1rem;height:1.1rem;align-self:center;justify-self:end;color:var(--ink3);transition:transform .45s var(--ease-out),color .3s}
@media (hover:hover){
  .gmore ul a:hover::before{transform:scaleX(1)}
  .gmore ul a:hover svg{transform:translateX(6px);color:var(--accent)}
}
.gmore ul a:focus-visible::before{transform:scaleX(1)}
/* a phone: the guide's name over its line, the arrow on the name's row (three columns left the line four lines tall) */
@media (max-width:520px){.gmore ul a{grid-template-columns:minmax(0,1fr) 1.25rem;gap:.35rem 1rem}.gmore ul a span{grid-column:1;grid-row:2}.gmore ul a svg{grid-column:2;grid-row:1}}
.gmore .end{display:none}
.gmore .end .btn{width:100%}
.gmore .end .link,.gstar a{font:inherit;text-decoration:underline;text-decoration-color:var(--line2);text-decoration-thickness:1px;text-underline-offset:.22em}
.gmore .end .link{font-weight:500;font-size:.92rem}
.gstar{color:var(--ink3);font-size:.95rem;margin:2rem 0 0}
.gstar a{color:var(--ink2)}
/* on a phone the download comes after the first answer, inside the text */
.gget{display:none}
.gget p{max-width:none}
.gget .rel,.gget .safe{margin:.8rem 0 0}
.gget .req{margin:.45rem 0 0}
/* contents: the line beside them fills in the three colours as you read */
.toc ul::after{content:"";position:absolute;left:-1px;top:0;width:1px;height:100%;background:var(--t-accent);transform-origin:50% 0;transform:scaleY(var(--rp,0))}
.toc ul{position:relative}
@media (max-width:999px){
  /* phone and tablet: title and answer first, then the picture in its own band (never under the text), then the number */
  .gstage{margin-top:0;padding-top:0}
  .ghero{display:block;min-height:0;padding-block:1.75rem 2rem}
  .ghero h1{max-width:22ch}
  .groom{display:block;height:min(clamp(17rem,84vw,31rem),62svh);margin:1.25rem calc(-1*var(--gutter)) 0}
  .gw{inset:auto 0;top:var(--gw-top,0px);height:var(--gw-h,0px)}
  .gw::after{background:linear-gradient(var(--bg),transparent 12%,transparent 88%,var(--bg))}
  .gw-foot{position:static;width:auto;margin-top:.9rem;justify-content:flex-start}
  .gw-cap{flex-basis:100%;max-width:none;background:none;-webkit-backdrop-filter:none;backdrop-filter:none;box-shadow:none;padding:0}
}
@media (max-width:900px){
  .gwin{border-radius:10px}
  .gwin-bar{padding:.5rem .75rem;font-size:.76rem}
  .gl{grid-template-columns:minmax(0,1fr);padding-top:1.9rem;padding-bottom:3rem}
  .rail{display:none}
  .gget{display:block;margin:2.25rem 0 0}
  .gmore ul{grid-template-columns:repeat(2,minmax(0,1fr))}
  .gmore .end{display:block;margin-top:2rem}
  .gtoc-m{display:block;margin:0 0 2.5rem;padding-top:1rem;border-top:2px solid var(--t-accent)}
  .gtoc-m p{margin:0 0 .3rem;font:500 .86rem/1.4 var(--sans);color:var(--ink3)}
  .gtoc-m ol{list-style:none;margin:0;padding:0;counter-reset:t;border-bottom:1px solid var(--line)}
  .gtoc-m li{counter-increment:t;margin:0}
  .gtoc-m a{display:flex;gap:1rem;align-items:baseline;min-height:44px;padding:.65rem 0;color:var(--ink2);text-decoration:none;border-top:1px solid var(--line);font-size:.98rem;line-height:1.4}
  .gtoc-m li:first-child a{border-top:0}
  .gtoc-m a::before{content:counter(t,decimal-leading-zero);flex:none;width:1.6rem;font:400 .78rem/1 var(--mono);color:var(--ink3)}
}
@media (max-width:760px){
  .crumbs{margin-bottom:1.1rem}
  .ghero h1{font-size:clamp(2rem,1.2rem + 4.2vw,2.5rem);line-height:1.04;margin-bottom:1rem}
  .gtext h2,.gfaq h2,.gmore h2{font-size:clamp(1.5rem,1.1rem + 2vw,1.8rem)}
  .gtext h2{margin-top:2.75rem;padding-top:1.9rem}
  .gtext h2::before{display:block;margin-bottom:.75rem}
  .gtext ol.tl>li{padding-left:2.9rem}
  .gmore ul{grid-template-columns:minmax(0,1fr);gap:.75rem}
  .gmore ul a{padding:1.15rem 3.2rem 1.15rem 1.2rem}
  .gmore ul a svg{position:absolute;right:1.1rem;top:50%;margin:-.6rem 0 0;padding:0}
  .gl .gfaq{margin-top:2.75rem;padding-top:1.9rem}
  .gmore{margin-top:3rem;padding-top:1.9rem}
  .gcard{padding:1rem 0}
  /* the crop of the app as on the home's tour: 16 px corners, no three-colour line (only the page's top keeps it), its
     caption in the text face */
  .gwin{border-radius:16px}
  .gwin::before{content:none}
  .gshot-cap{padding:.75rem 1rem .85rem;font:400 .875rem/1.5 var(--sans)}
  /* a section's number and its short accent line on one row over the heading (the line, a gap, the number alone and
     the heading read as three things), the header as tall as the home's, one rule between the questions and the guides */
  :root{--top-h:3.5rem}
  .gtext h2{background:none;padding-top:0;margin-top:3rem}
  .gtext h2::before{display:block;width:auto;margin-bottom:.6rem;padding-left:1.9rem;background:linear-gradient(var(--t-accent),var(--t-accent)) 0 55%/1.25rem 2px no-repeat;font-size:.8125rem;line-height:1.2;color:var(--ink3);vertical-align:0}
  .gtext h2::after{content:none}
  .gtext h2:first-child{padding-top:0}
  .gmore{border-top:0;padding-top:0}
}
</style>`);

const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
const text = (html) => html.replace(/<[^>]+>/g, '').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&amp;/g, '&').replace(/\s+/g, ' ').trim();
const slug = (s) => s.toLowerCase().replace(/'/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
const icon = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 4v11"/><path d="m7 10 5 5 5-5"/><path d="M5 20h14"/></svg>';
const star = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round" aria-hidden="true"><path d="m12 3.6 2.6 5.3 5.8.8-4.2 4.1 1 5.8-5.2-2.7-5.2 2.7 1-5.8-4.2-4.1 5.8-.8z"/></svg>';
// On a PC: the exe itself, with what you get under it. On a phone (a Windows app is no use there): copy this page's link for the PC.
const download = (url) => `<div class="get-desk"><a class="btn" href="${EXE}">${icon}Download for Windows</a><p class="rel">${relLine}</p><details class="next"><summary>Windows may warn you: what comes next, click by click</summary><ol><li><b>Your browser.</b> Edge may say "Pickroute.exe isn't commonly downloaded": open the … menu next to it, choose Keep, then Show more and Keep anyway.</li><li><b>Windows SmartScreen.</b> "Windows protected your PC": click More info, then Run anyway. The .exe isn't code-signed yet (<a href="../is-it-safe/">why it's safe</a>).</li><li><b>Admin.</b> Windows asks whether to let an app from an unknown publisher make changes: click Yes.</li><li><b>Install.</b> Four short steps: language, modules, options (usage stats: send or don't, your choice) and where. Then Install, and Open Pickroute.</li></ol><p>Smart App Control on? Where it is on (Windows 11, Windows Security &gt; App &amp; browser control), Windows blocks apps that aren't code-signed and offers no Run anyway, so Pickroute can't start there.</p></details><p class="rel-ss">It runs as admin because the firewall rules and routes it uses need it. Undo system changes in the app, or uninstalling it, takes them all out.</p></div>
          <div class="get-phone"><p class="get-note">It's a Windows app. Open this page on your PC:</p><div class="copyrow"><code class="url">${url.replace(/^https:\/\//, '').replace(/\/$/, '').split('/').map((p) => `<span class="nw">${p}</span>`).join('/<wbr>')}</code><button class="btn" type="button" data-share data-copy="${url}">Send to PC</button></div><a class="link" href="${EXE}">Download the .exe anyway</a></div>`;
// The app's languages are said here, in each page's own language, because AI answers could not tell (one answering in
// Turkish: "I could not confirm the app itself is in Turkish").
const req = 'Windows 10/11 · Android or iPhone, by USB cable or hotspot · uses mobile data · admin · app in English, Português, Español, Русский, Türkçe, Deutsch, Polski';
// The copy button and the screenshot viewer: the same code as the home page (between its /* shared */ marks).
const shared = home.match(/\/\* shared \*\/([\s\S]*?)\/\* \/shared \*\//)[1];
// The footer is the home page's, with its links pointing one folder up.
const footerOf = (h) => h.match(/<footer>[\s\S]*?<\/footer>/)[0].replace(/(href|src)="(?!https?:|#|\.\.\/)([^"]*)"/g, (m, a, u) => `${a}="../${u.replace(/^\.\//, '')}"`);
let footer = footerOf(home);   // taken again once the guides are in their groups (below)
// The trust line, the same as under the home page's buttons. Facts as in the README (the license isn't open source, so "Public source").
const checks = `<ul class="checks" aria-label="At a glance"><li>Free</li><li>Public source, not open source</li><li>No account</li><li>Doesn't modify cs2.exe</li><li><a href="${VT}">VirusTotal report</a></li></ul>`;
const safe = (here) => `Windows may warn first: the .exe isn't code-signed yet. Updates are checked with a signature. ${here ? '<a href="#check-your-download">Check your download</a>' : '<a href="../is-it-safe/">How to check it</a>'}`;

// On a phone the tables turn into one block per row, so each body cell gets its column's name (from the table head) as data-label.
const labelTables = (html) => html.replace(/<table>([\s\S]*?)<\/table>/g, (table, inner) => {
  const head = (inner.match(/<thead>([\s\S]*?)<\/thead>/) || [, ''])[1];
  const names = [...head.matchAll(/<(?:th|td)[^>]*>([\s\S]*?)<\/(?:th|td)>/g)].map((m) => text(m[1]));
  const body = (inner.match(/<tbody>([\s\S]*?)<\/tbody>/) || [, ''])[1];
  const labelled = body.replace(/<tr>([\s\S]*?)<\/tr>/g, (row, cells) => {
    let i = 0;
    return '<tr>' + cells.replace(/<(th|td)([^>]*)>/g, (m, tag, attrs) => {
      const name = names[i++];
      return tag === 'td' && name ? `<td${attrs} data-label="${esc(name)}">` : m;
    }) + '</tr>';
  });
  return table.replace(body, labelled);
});

// A crop of a 1240x800 screenshot: [name, x, y, width, height, alt]. The box keeps the crop's shape; the image is scaled and moved inside it.
// The app's sidebar went from 168 to 104 px, so the crops moved 64 px left (and the dial and the Connection column, wider now, grew).
// It is the biggest picture on a phone (the LCP), so it loads at once and first.
const crop = ([name, x, y, w, h, alt]) => `<a class="crop zoom" href="../img/${name}.png" style="aspect-ratio:${w}/${h}" aria-label="${esc(alt)} (full screenshot)"><picture><source type="image/webp" srcset="../img/${name}.webp"><img src="../img/${name}.png" alt="${esc(alt)}" width="1240" height="800" loading="eager" fetchpriority="high" style="width:${(1240 / w * 100).toFixed(2)}%;margin:${(-y / w * 100).toFixed(2)}% 0 0 ${(-x / w * 100).toFixed(2)}%"></picture></a>`;

// The screenshots page (image search had none of ours, so AI answers showed other apps under our name): each
// screenshot whole, under its published name, with the home page's alt and a caption that starts with the app's name.
const SHOT_ALT = {
  connection: "The Connection page: Protected, the IP servers see is the phone carrier's, next to your masked home IP, the Change IP buttons and the live checks",
  servers: 'The Servers page: your server list with name, map, players and ping, and the players on one server',
  accounts: 'The Accounts page: saved Steam accounts with ban status, cooldowns and the In rotation checkbox',
  regions: 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping, and the ones turned off blocked for cs2.exe',
  configs: 'The Configs page: copy, sync mode, Backups, snapshots and compare',
  profiles: 'The Profiles page in three steps: the look every picked account gets, the accounts, then review and apply',
  crosshairs: 'The Crosshairs page: saved crosshairs by name, each drawn with its length, gap, thickness and colour, and its CS2 code',
  'network-test': 'The Network test page: Playable with issues, what to do first with a button for each, phone against home under load, and Steam',
  idle: 'The Idle page: games running now with their time and Stop, a new game waiting for your OK, and the library to pick from',
};
// Its captions, the two main pages first; the same words go into its ImageGallery (structured data).
const GALLERY = [
  ['connection', "Pickroute, the Connection page: protected, the IP servers see is the phone carrier's and your home IP is masked. Example IPs."],
  ['regions', 'Pickroute, the Regions page: the CS2 server picker, each region with its ping, and the ones turned off blocked for cs2.exe.'],
  ['servers', 'Pickroute, Servers: your community servers with map, players and ping.'],
  ['accounts', 'Pickroute, Accounts: the Steam account switcher, with ban marks per server.'],
  ['configs', 'Pickroute, Configs: copy CS2 settings between accounts, with backups.'],
  ['profiles', 'Pickroute, Profiles: name and avatar on many Steam accounts at once.'],
  ['crosshairs', 'Pickroute, Crosshairs: CS2 crosshair codes kept by name, one on every account.'],
  ['network-test', 'Pickroute, Network test: can you play now, and what to fix first.'],
  ['idle', 'Pickroute, Idle: Steam counts hours in the games you pick, no password asked.'],
];
const capFor = (s) => GALLERY.find(([n]) => n === s)[1];
const shotFig = (s, cap = esc(capFor(s))) => `<figure class="shotfig"><a class="zoom" href="../img/${shotFile(s)}.png"><picture><source type="image/webp" srcset="../img/${shotFile(s)}.webp"><img src="../img/${shotFile(s)}.png" alt="${esc(shotAlt(s, SHOT_ALT[s]))}" width="1240" height="800" loading="lazy" decoding="async"></picture></a><figcaption>${cap}</figcaption></figure>`;

// An AI assistant looked for the region block in src/Core/Firewall.cs and never found src/Core/Network/, so: what the app
// promises and the file and function that do it, the same rows as README.md > Where it is in the code and site/llms.txt
// (tools/readme-code-links.test.mjs checks the three say the same and that each file and function exists).
const inCode = (path, ...names) => `<a href="${REPO}/${path.includes('.') ? 'blob' : 'tree'}/main/${path}"><code>${path}</code></a>${names.length ? ` (${names.map((n) => `<code>${n}</code>`).join(', ')})` : ''}`;
const CODE_ROWS = [
  ['The region block: one rule per game, for that game\'s exe only', [['src/Core/Network/Regions.cs', 'Rule'], ['src/Core/Network/Firewall.cs', 'Apply']]],
  ['The rule is read back every 30 seconds and put back if something changed it', [['src/Views/MainWindow.Regions.cs', 'KeepRegionRule'], ['src/Core/Network/Firewall.cs', 'Verify', 'RemoteOk']]],
  ['Undo everything, the app\'s rules only', [['src/Core/Network/Guard.cs', 'RestoreAll'], ['tools/restore.cmd']]],
  ['Updates: signature, SHA-256, never an older version', [['src/Core/Updater.cs', 'SignedByProject', 'Sha256Of', 'IsNewer']]],
  ['Usage stats: the question before any usage stats are sent, and what is sent', [['src/App.xaml.cs', 'StatsGate'], ['src/Core/Telemetry.cs'], ['worker/stats']]],
  ['Steam sign-in (Profiles only): where the token is kept', [['src/Core/Steam/ProfileSwitcher.cs', 'SessionStore']]],
  ['Start with Windows', [['src/Core/Autostart.cs']]],
];
const codeTable = `<div class="tbl"><table><thead><tr><th scope="col">What the app promises</th><th scope="col">Where it is</th></tr></thead><tbody>
${CODE_ROWS.map(([what, where]) => `<tr><td>${what}</td><td>${where.map((w) => inCode(...w)).join(', ')}</td></tr>`).join('\n')}
</tbody></table></div>`;

// The other server pickers, read in their code at the commit of the version you download, through
// GitHub's API, without running any of them (the versions, dates, sizes and stars read again with gh api). Every cell that says something about another picker links to its lines (a
// permanent link: the commit, not main). Pickroute's column is the 1.2.5 release (df82b239), read again on 20 Dec 2026.
// Read them again before changing a cell; nothing here was measured yet (benchmarks/windows-region-blocking).
const AT = {
  us: 'https://github.com/Sepd0x/pickroute/blob/df82b239f1ad45f658f71f627fc366887883d7db/',
  spx: 'https://github.com/FN-FAL113/server-picker-x/blob/29709bfb4defd8b399762ef40ded939bf41884b6/',
  srt: 'https://github.com/eyyMinda/SteamRouteTool/blob/5f918d71dab99e39f507c349541fee830d5991b3/',
  crp: 'https://github.com/oqyh/cs2-Region-Picker/blob/b4d5230bca376a514b43a8abea5beefe613dff61/',
};
const at = (who, path, from, to) => `${AT[who]}${path}${from ? `#L${from}${to ? `-L${to}` : ''}` : ''}`;
const lnk = (href, words) => `<a href="${href}">${words}</a>`;
const mb = (bytes) => `${(bytes / 1048576).toFixed(1)} MB`;
const SPX_FW = 'ServerPickerX/Services/SystemFirewalls/WindowsFirewallService.cs', SRT_FW = 'SteamRouteTool/Services/FirewallService.cs';
// [topic, Pickroute, Server Picker X, Steam Route Tool, CS2 Region Picker]
const VS_ROWS = [
  ['Who the rule blocks',
    `${lnk(at('us', 'src/Core/Network/Regions.cs', 438, 447), 'The game\'s exe only')}: one rule per game for <code>cs2.exe</code>, <code>dota2.exe</code> or <code>deadlock.exe</code>. No exe found, no rule`,
    `${lnk(at('spx', SPX_FW, 44, 54), 'Every program')}: the rule names no program`,
    `${lnk(at('srt', SRT_FW, 213, 231), 'Every program')}: the rule names no program`,
    `${lnk(at('crp', 'Firewall.cs', 60, 74), 'Every program')}, outbound and inbound: no <code>-Program</code>`],
  ['Other programs',
    'Not touched: Dota 2, Deadlock, Steam and the browser are not in the rule',
    'Any program that reaches those relays, Dota 2 and Deadlock included',
    'Any program that reaches those relays, Dota 2 and Deadlock included',
    'Any program that reaches those relays, Dota 2 and Deadlock included'],
  ['Rules it writes',
    'One per game, with every region you turned off',
    `${lnk(at('spx', SPX_FW, 44, 54), 'One per region')}`,
    `${lnk(at('srt', SRT_FW, 128, 145), 'Three per region')}: UDP and TCP on the relays' ports, and ICMP`,
    `${lnk(at('crp', 'Firewall.cs', 60, 74), 'Four per region')}: UDP and TCP, out and in`],
  ['Stays when the app is closed',
    `${lnk(at('us', 'src/Core/Network/Firewall.cs', 667, 671), 'Yes')}: closing the app and turning off protection keep it`,
    'Yes: we found no code that removes the rules on close',
    `Yes by default; ${lnk(at('srt', 'SteamRouteTool/App.xaml.cs', 68), 'Unblock on exit')} is an option, off by default`,
    'Yes: we found no code that removes the rules on close'],
  ['Checks the rule while open',
    `${lnk(at('us', 'src/Views/MainWindow.Regions.cs', 777, 817), 'Every 30 seconds')}, and puts it back. The check ${lnk(at('us', 'src/Core/Network/Firewall.cs', 484, 496), 'also fails')} when the rule blocks a region you left on`,
    'We found no check that runs while it is open',
    `No check while open; ${lnk(at('srt', 'SteamRouteTool/ViewModels/RoutesViewModel.cs', 357, 391), 'when it opens')} it reads the firewall and follows what is there`,
    `${lnk(at('crp', 'Firewall.cs', 84, 91), 'Looks for the rules by name')}, not their addresses. When it runs: not checked`],
  ['How you undo it',
    `Allow all or <code>Pickroute.exe <span class="nb">--restore</span></code>: ${lnk(at('us', 'src/Core/Network/Guard.cs', 1297, 1346), 'only the app\'s own rules')}`,
    `${lnk(at('spx', SPX_FW, 64, 82), 'Unblock removes only its rules')}. A separate ${lnk(at('spx', SPX_FW, 84, 122), 'Reset Firewall')} button (Settings, after a question) runs <code>netsh advfirewall reset</code>, which puts Windows Firewall back to its defaults and removes every rule on the PC`,
    `${lnk(at('srt', SRT_FW, 72, 77), 'Unblock all')} removes only the rules whose names start with <code>SteamRouteTool-</code>`,
    `${lnk(at('crp', 'Firewall.cs', 47), 'Turning it off')} removes every <code>CS2RegionPicker_*</code> rule`],
  ['Valve\'s relay list',
    `Read at start, on Refresh, and ${lnk(at('us', 'src/Views/MainWindow.Regions.cs', 824, 825), 'every hour')} while regions are off; the rule is rebuilt`,
    `${lnk(at('spx', 'ServerPickerX/Services/Servers/ServerDefinition.cs', 15), 'Read at start')} and when you switch games; ${lnk(at('spx', 'ServerPickerX/Views/MainWindow.axaml.cs', 264, 276), 'a new revision')} unblocks all and puts your preset back`,
    `${lnk(at('srt', 'SteamRouteTool/Services/SdrConfigClient.cs', 18), 'Read from Valve')}; ${lnk(at('srt', 'SteamRouteTool/ViewModels/RoutesViewModel.cs', 370, 376), 'new regions')} stay allowed, or blocked with Block new routes`,
    `${lnk(at('crp', 'MainWindow.xaml.cs', 102), 'Read from Valve')}, CS2 only. How often: not checked`],
  ['Updates',
    `${lnk(at('us', 'src/Core/Updater.cs'), 'Downloads and swaps itself')}: a SHA-256 with an ECDSA signature, never an older version`,
    `${lnk(at('spx', 'ServerPickerX/Services/Versions/VersionService.cs', 50, 81), 'Tells you')} and opens the releases page`,
    `${lnk(at('srt', 'SteamRouteTool/Services/Updater.cs', 76, 100), 'Downloads and swaps itself')}: the SHA-256 from the same release, no signature`,
    `${lnk(at('crp', 'Updater.cs', 111, 166), 'Downloads and swaps itself')} with no hash or signature; only files under 200 KB are refused`],
  ['Exe signed (Authenticode)',
    'No. Each release has a build attestation from GitHub Actions (<code>gh attestation verify</code>)',
    `No, ${lnk(at('spx', 'README.md', 42, 43), 'its README says')}`,
    `No: in the v2.2.1 release run ${lnk('https://github.com/eyyMinda/SteamRouteTool/actions/runs/41755141423', 'the signing steps were skipped')}`,
    'Not checked'],
  ['Runs on',
    'Windows 10 and 11',
    `${lnk('https://github.com/FN-FAL113/server-picker-x/releases/tag/v1.2.0', 'Windows and Linux')}`,
    'Windows',
    'Windows'],
  ['Licence',
    `${lnk(at('us', 'LICENSE'), 'All rights reserved')}: the source is public to read`,
    `${lnk(at('spx', 'LICENSE'), 'GPL-3.0')}`,
    `${lnk(at('srt', 'LICENSE'), 'GPL-3.0')}`,
    `${lnk(at('crp', 'LICENSE'), 'GPL-3.0')}`],
  ['Download',
    `${mb(rel.size)}, .NET inside`,
    `${mb(20510256)} (.zip), Linux ${mb(19043503)}`,
    `${mb(61696470)} with .NET inside, or ${mb(877244)} if the .NET 10 Desktop Runtime is installed`,
    `${lnk(at('crp', 'CS2RegionPicker.csproj', 17), mb(1057431))}, needs .NET 8`],
  ['Latest release',
    `${day(rel.published)} (${rel.version})`,
    `${lnk('https://github.com/FN-FAL113/server-picker-x/releases/tag/v1.2.0', '25 Aug 2026')} (1.2.0)`,
    `${lnk('https://github.com/eyyMinda/SteamRouteTool/releases/tag/v2.2.1', '4 Nov 2026')} (2.2.1)`,
    `${lnk('https://github.com/oqyh/cs2-Region-Picker/releases/tag/1.0.2', '9 Aug 2026')} (1.0.2)`],
];
const vsTable = `<div class="tbl vs"><table><thead><tr><td></td><th scope="col" class="us">Pickroute 1.2.5</th><th scope="col">Server Picker X 1.2.0</th><th scope="col">Steam Route Tool 2.2.1</th><th scope="col">CS2 Region Picker 1.0.2</th></tr></thead><tbody>
${VS_ROWS.map(([topic, us, ...them]) => `<tr><th scope="row">${topic}</th><td class="us">${us}</td>${them.map((c) => `<td>${c}</td>`).join('')}</tr>`).join('\n')}
</tbody></table></div>`;
// The drawing: the same three games and the same relays, above a rule with
// no program, below a rule for cs2.exe. HTML and CSS, not a picture, so it is translated and read like the text around it.
// Each line shows where it ends: every line runs from the game through the rule to what
// it gets, and on the right is where it was going, Valve's relay in the region turned off. A blocked line stops at its cross,
// short of the relay; a line that gets through goes on and ends on the relay with a chevron.
const flowRow = (r, app, out) => `<span class="fl-app r${r}">${app}</span><span class="fl-w r${r}" aria-hidden="true"></span><span class="fl-out r${r} ${out === 'Blocked' ? 'no' : 'ok'}"><i aria-hidden="true"></i>${out}</span>${out === 'Blocked' ? '' : `<span class="fl-w2 r${r}" aria-hidden="true"></span>`}`;
const flowDst = '<span class="fl-dst"><b>Valve relay</b><span>region turned off</span></span>';
const flow = `<figure class="flow">
<div class="fl-panel"><p class="fl-h"><b>For every program</b><span>Server Picker X, Steam Route Tool, CS2 Region Picker</span></p><div class="fl-grid all"><span class="fl-fw">Rule with no program</span>${flowRow(1, 'CS2', 'Blocked')}${flowRow(2, 'Dota 2', 'Blocked')}${flowRow(3, 'Deadlock', 'Blocked')}${flowDst}</div></div>
<div class="fl-panel"><p class="fl-h"><b>For the game's exe only</b><span>Pickroute</span></p><div class="fl-grid one"><span class="fl-fw us">Rule for <code>cs2.exe</code> only</span>${flowRow(1, 'CS2', 'Blocked')}${flowRow(2, 'Dota 2', 'Reached')}${flowRow(3, 'Deadlock', 'Reached')}${flowDst}</div></div>
<figcaption>The same three games and the same relays, in a region you turned off. Above, a rule that names no program: Windows blocks those relay IPs for every program on the PC. Below, a rule that names <code>cs2.exe</code>: only CS2 loses them.</figcaption>
</figure>`;
// The Regions page after Test each region: the app's demo mode at 2x, like the site's captures (1.1.0:
// SRT_DEMO_REGIONS=test Pickroute.exe --demo --shot <png> regions --size 1240x800 --scale 2, then lossless WebP). A file of its own
// in site/img, so tools/shots.mjs and the six captures are not touched. The limits on the packet loss page are Quality.Rate's
// (src/Core/Network/LinkQuality.cs) and the counts RegionTest's (src/Core/Network/RegionQuality.cs); tools/site-perda.test.mjs
// reads both and fails when the page says other numbers.
const TEST_SHOT = 'pickroute-cs2-region-connection-test';
const testFig = `<figure class="shotfig"><a class="zoom" href="../img/${TEST_SHOT}.webp"><img src="../img/${TEST_SHOT}.webp" alt="Pickroute, the CS2 server picker. The Regions page after Test each region: each region in Europe with good, fair or weak, its jitter and its loss, example values" width="1240" height="800" loading="lazy" decoding="async"></a><figcaption>The Regions page after Test each region, in the app's demo mode (example values). London lost 1 echo of 20 and is fair; Madrid lost 4 and is weak.</figcaption></figure>`;

// The guide a chat AI reads to write an automation (docs/AUTOMATIONS-FOR-AI.md, the same text the app's Text for your AI copies,
// without the person's own servers, labels and presets): on the automations page whole, and as site/automations-for-ai.txt for
// an AI given the link. Both are written from that one file, so they never drift from it. Read from the repo, like the dates.
const AI_GUIDE = readText(join(repo, 'docs', 'AUTOMATIONS-FOR-AI.md')).trimEnd() + '\n';
const AI_GUIDE_TXT = 'automations-for-ai.txt';
put(join(site, AI_GUIDE_TXT), AI_GUIDE);

// Each page answers one search and has one job. Facts come from the README and CHANGELOG; keep them in step when the app changes.
// A question lives on one page only; the home FAQ links here.
export const pages = [
  {
    slug: 'cs2-region-picker',
    title: 'CS2 server picker and region picker: change your region',
    desc: 'Free CS2 server picker for Windows, also for Dota 2 and Deadlock: block the matchmaking regions you don\'t want and see each one\'s ping. Easy to undo.',
    nav: 'CS2 region picker',
    blurb: 'How to change your region in CS2.',
    eyebrow: 'CS2 server picker',
    h1: 'CS2 server picker: how to change your region in CS2, free',
    lead: 'CS2 has no region setting: matchmaking picks the region for you, by ping. The Regions page of Pickroute lists Valve\'s matchmaking regions with the ping of each one, and blocks the ones you turn off. Premier, Competitive, Casual, Deathmatch and Wingman then find matches in the regions you left on. A region you left on can still pass you to a nearby blocked one through its relay: set Max Acceptable Matchmaking Ping to the number the Regions page gives, and that stops too.',
    crop: ['regions', 566, 160, 672, 594, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping, and the ones over the limit blocked for cs2.exe'],
    related: ['cs2-server-picker-comparison', 'copy-cs2-config', 'steam-account-switcher'],
    sections: [
      ['How CS2 picks your region', `<p>When you queue, the game measures your ping to Valve's relays (Steam Datagram Relay) in each region and looks for a match where the ping is good. Max Acceptable Matchmaking Ping, in Settings &gt; Game, only sets the highest ping you accept; it doesn't choose a region.</p><p>So the only way to choose is to make the regions you don't want unreachable. If <code>cs2.exe</code> can't reach a region's relays, CS2 treats that region as unavailable and looks elsewhere. That's what a CS2 region picker or server picker does (people also call it a region changer, region selector, region blocker or region lock: it is the same tool), and it's what the Regions page does, with one Windows Firewall rule.</p>`],
      ['What the Regions page does', `<ul><li><b>The real list from Valve.</b> The regions come from Valve's own relay list (<code>GetSDRConfig</code>, app 730), grouped by city and continent. A city with more than one relay site, like Stockholm, is one row, and turning it off blocks all of them. The last list is saved, so the page works offline.</li><li><b>Ping for each region</b>, measured the way the game will feel it: through the phone while protection is on, through your home connection when it's off or in No phone mode. <a href="../cs2-ping-test/">How to test your ping and read the numbers</a>.</li><li><b>Shortcuts:</b> Only this region, Closest 3, your continent only (Europe only, North America only and so on), Ping under X ms, and Allow all.</li><li><b>One firewall rule, for <code>cs2.exe</code> only.</b> Turned-off regions are blocked on Valve's relay IPs only. Steam, your friends list and community servers are not touched.</li><li><b>Kept up to date.</b> While regions are off, Valve's list is read again every hour, and when it changes the rule is rebuilt, so new relays in a region you turned off are blocked too. After a shortcut, a region Valve adds later stays off as well.</li><li><b>Checked every 30 seconds.</b> If something else removes or changes the rule, the app puts it back, with or without protection.</li></ul>`],
      ['Check it in the code', `<p>Pickroute writes one outbound Windows Firewall rule per game, for that game's exe only, so Steam and everything else are not touched. The rule stays when Pickroute is closed, is read back every 30 seconds while it is open, and comes out with Allow all or <code>Pickroute.exe --restore</code>, without resetting Windows Firewall or touching other rules.</p><p>The source is public, so you don't have to take this page's word for it. Each promise, and the file and function that keep it, on <code>main</code>:</p>${codeTable}<p>The tests for the region rule are in <a href="${REPO}/blob/main/tests/RegionTests.cs"><code>tests/RegionTests.cs</code></a>, and the CI runs them on every change.</p>`],
      // Search Console: "cs2 server picker", "server picker x", "cs2 mm server picker". The table
      // moved to its own page, read in each picker's code; here a summary keeps the anchor llms.txt and old links point to.
      ['CS2 server pickers compared', `<p>Every CS2 server picker works the same way underneath: Windows Firewall rules that stop the game from reaching Valve's relays (Steam Datagram Relay) in the regions you don't want. None of them changes the game. Where they differ most is the program the rule is for: Server Picker X, Steam Route Tool and CS2 Region Picker block the relays for every program on the PC, Dota 2 and Deadlock included, and Pickroute for the game's exe only. Checked on 28 Nov 2026 in each one's code: <a href="../cs2-server-picker-comparison/">CS2 server pickers compared</a>, with the lines of code, a drawing of the two ways to block, and where the others are the better pick (Linux, open source, a smaller download).</p>`],
      ['Do it by hand, without the app', `<p>You can build the same block yourself with Windows Firewall:</p><ol><li>Open Valve's relay list for CS2: <code>https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730</code>. Each site (a "pop", like <code>fra</code> for Frankfurt) lists the IPs of its relays.</li><li>Open Windows Defender Firewall with Advanced Security and add an Outbound rule: Program, the path to <code>cs2.exe</code> (in <code>steamapps\\common\\Counter-Strike Global Offensive\\game\\bin\\win64</code>), Block the connection.</li><li>In the rule's Scope, add the relay IPs of every region you don't want as remote IP addresses.</li></ol><p>It works, but it's dozens of IPs, some cities have more than one pop (Stockholm has two; Frankfurt, Vienna and London also have a partner's relays), and Valve changes the list from time to time, so a rule made by hand goes out of date. You also don't see the ping of each region. The app reads the list, groups the pops by city, shows the ping and rebuilds the rule when Valve changes it.</p>`],
      ['Things to know', `<ul><li>Changes apply at once, and CS2 measures the regions again on its next start. Don't change them during a match.</li><li>Blocking too much means long queues or no match at all, and Premier can take longer. Leave a few regions on; the app won't let you turn them all off.</li><li>CS2's Max Acceptable Matchmaking Ping still counts, from both sides. Under the ping of your slowest region left on, CS2 never uses that region. Over the ping CS2 gets to a region you turned off (it rates them through the regions you left on), CS2 can still put you there. The page gives you the range to set.</li><li>Windows Firewall has to be on. If it's off, the page says the rule is in place but not enforced until the Firewall is back on.</li><li>It works with or without the phone. Regions don't depend on protection: they stay off until you click Allow all.</li><li>Still landing in a region you turned off? <a href="../cs2-server-picker-not-working/">What to check when a server picker doesn't work</a>. The same page works for <a href="../dota-2-deadlock-region-picker/">Dota 2 and Deadlock</a>.</li></ul>`],
    ],
    // A how-to, as steps on the page and as HowTo in the JSON-LD. It goes after the first section.
    // id: the anchor stays the one the page always had, so old links to it still land. A step's third item is its text on
    // the page with links; the JSON-LD keeps the plain text.
    howto: { h: 'How to use the CS2 server picker, step by step', id: 'change-your-region-step-by-step', steps: [
      ['Get the app', 'Download Pickroute.exe and run it. It asks for admin, because firewall rules are a system setting. For Regions you don\'t need the phone or protection.',
        'Download Pickroute.exe and run it. It asks for admin, because firewall rules are a system setting (<a href="../is-it-safe/">what it changes on your PC</a>). For Regions you don\'t need the phone or protection.'],
      ['Open Regions and measure the ping', 'The list comes from Valve\'s own relay list, by continent and city. Press Refresh: the app pings each region the way the game will reach it.'],
      ['Turn off the regions you don\'t want', 'Untick them one by one, or use a shortcut: Only this region, Closest 3, your continent only (like Europe only) or Ping under X ms. Keep at least one region on.'],
      ['Check the block', 'Under the list the page says how many regions CS2 can play in, and "Block is on. Only CS2 is affected."'],
      ['Start CS2 and queue', 'CS2 measures the regions when it starts, so start it after the change. In Settings > Game, set Max Acceptable Matchmaking Ping in the range the page gives: not under your slowest region left on, and under the regions you turned off.'],
      ['Undo it', 'Click Allow all on Regions. Pickroute.exe --restore also removes the rule.'],
    ] },
    faq: [
      ['How do I change my region in CS2?', 'CS2 has no region setting. Matchmaking puts you where your ping to Valve\'s relays is good, and Max Acceptable Matchmaking Ping only caps the ping. To choose, block the regions you don\'t want: open Regions in Pickroute, turn off what you don\'t want, and matchmaking finds you a match where you left regions on. A region you left on can still pass you to a nearby blocked one through its relay: set Max Acceptable Matchmaking Ping to the number the Regions page gives, and that stops too.'],
      ['How do I force CS2 to only put me in EU servers?', 'Open the Regions page and click your continent\'s shortcut (Europe only in Europe), or Only this region on one region. Every other region is blocked for cs2.exe, so matchmaking finds you a match where you left regions on. Max Acceptable Matchmaking Ping in CS2\'s settings doesn\'t pick a region, but set it to the number the Regions page gives, or a region you left on can still pass you to a nearby blocked one.'],
      ['Is there a region lock in CS2?', 'Not one you can set in the game. To lock yourself to one region, click Only this region on it: every other region stays blocked for cs2.exe until you click Allow all.'],
      ['Does it work for Premier?', 'Yes. Premier, Competitive, Casual, Deathmatch and Wingman all pick a server by ping to Valve\'s relays, so they all follow the regions you left on (with Max Acceptable Matchmaking Ping set as the Regions page says). With few regions on, Premier can take longer to find a match.'],
      ['Can I choose which players I meet?', 'No. It picks the regions your matches are played in, not the players. Players from anywhere can queue into a region they can reach.'],
      ['Do I need the phone for Regions?', 'No. Regions works with or without the phone and doesn\'t depend on protection. The ping is measured through the phone while protection is on, and through your home connection when it\'s off.'],
      // the words people search with (Search Console: "is cs2 server picker safe", "is cs2 server picker bannable")
      ['What is a CS2 server picker?', 'A Windows tool that chooses which regions CS2 matchmaking can put you in. CS2 has no region setting, so a server picker blocks Valve\'s relays in the regions you don\'t want with Windows Firewall, and matchmaking only finds matches in the regions left on. In Pickroute it is the Regions page.'],
      ['Is a CS2 server picker safe? Can it get you VAC banned?', 'A server picker doesn\'t touch the game, its files or its memory. The Regions page adds one outbound Windows Firewall rule that stops cs2.exe from reaching Valve\'s relays in the regions you turned off, so to the game it looks like a bad connection to those relays. Players have used firewall server pickers since CS:GO. We can\'t speak for Valve and can\'t promise anything about how they treat it.'],
      ['Does a server picker lower my ping?', 'It doesn\'t make any server faster. It keeps matchmaking away from regions that are far from you, so you stop landing on high-ping servers. The Regions page shows the ping of each region, so you know what you are choosing.'],
      ['Does it change community servers or my friends list?', 'No. The rule only covers cs2.exe and only Valve\'s relay IPs. Community servers, Steam and friends work as before.'],
      ['How do I undo it?', 'Click Allow all on the Regions page. Running the app with --restore, or tools/restore.cmd, also removes every rule the app made. Turn off protection and No phone mode leave the region rule on.'],
    ],
  },
  {
    // A guide comparing with the others, with drawings: the
    // server pickers read in their code (VS_ROWS above). No scores and no measured numbers until the benchmark has been run.
    slug: 'cs2-server-picker-comparison',
    title: 'Best CS2 server picker? Server Picker X vs Steam Route Tool',
    desc: 'Best CS2 server picker or a Steam Route Tool alternative? Four pickers read in their code: what each rule blocks, how to undo it, updates, size, licence.',
    nav: 'Server pickers compared',
    blurb: 'How each one blocks, read in its code.',
    eyebrow: 'CS2 server picker comparison',
    h1: 'CS2 server pickers compared, from their code',
    lead: "Pickroute, Server Picker X, Steam Route Tool and CS2 Region Picker all pick your CS2 regions with Windows Firewall rules. What differs is what those rules block: three of them block Valve's relays for every program on the PC, Pickroute for the game's exe only. This page links each claim to the lines of code, and says where the others are the better pick.",
    crop: ['regions', 566, 160, 672, 594, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping, and the ones over the limit blocked for cs2.exe'],
    related: ['cs2-region-picker', 'cs2-server-picker-not-working', 'dota-2-deadlock-region-picker'],
    article: true,
    wide: true,
    mentions: [['Server Picker X', 'https://github.com/FN-FAL113/server-picker-x'], ['Steam Route Tool', 'https://github.com/eyyMinda/SteamRouteTool'], ['CS2 Region Picker', 'https://github.com/oqyh/cs2-Region-Picker']],
    sections: [
      ['Who wrote this, and what was checked', `<p>This page is written by Sepd0x, who makes Pickroute, so it is one side's page. To make it something you can check, every cell that says something about another picker links to the lines of its code, at the commit of the version you download today. Where we did not check something, the cell says so. There are no scores and no measured numbers here: the measurements on a PC with CS2 are not done yet.</p><p>Read on 28 Nov 2026 through GitHub, without running any of them, and Pickroute again on 20 Dec 2026 at 1.2.5:</p><div class="tbl"><table><thead><tr><td></td><th scope="col">Version read</th><th scope="col">Released</th><th scope="col">Commit</th><th scope="col">Stars on 5 Dec 2026</th></tr></thead><tbody>
<tr><th scope="row"><a href="${REPO}">Pickroute</a>, by Sepd0x</th><td>1.2.5</td><td>20 Dec 2026</td><td><a href="https://github.com/Sepd0x/pickroute/tree/df82b239f1ad45f658f71f627fc366887883d7db"><code>df82b23</code></a></td><td>22</td></tr>
<tr><th scope="row"><a href="https://github.com/FN-FAL113/server-picker-x">Server Picker X</a>, by FN-FAL113</th><td>1.2.0</td><td>25 Aug 2026</td><td><a href="https://github.com/FN-FAL113/server-picker-x/tree/29709bfb4defd8b399762ef40ded939bf41884b6"><code>29709bf</code></a></td><td>207</td></tr>
<tr><th scope="row"><a href="https://github.com/eyyMinda/SteamRouteTool">Steam Route Tool</a>, by eyyMinda</th><td>2.2.1</td><td>4 Nov 2026</td><td><a href="https://github.com/eyyMinda/SteamRouteTool/tree/5f918d71dab99e39f507c349541fee830d5991b3"><code>5f918d7</code></a></td><td>9</td></tr>
<tr><th scope="row"><a href="https://github.com/oqyh/cs2-Region-Picker">CS2 Region Picker</a>, by oqyh</th><td>1.0.2</td><td>9 Aug 2026</td><td><a href="https://github.com/oqyh/cs2-Region-Picker/tree/b4d5230bca376a514b43a8abea5beefe613dff61"><code>b4d5230</code></a></td><td>5</td></tr>
</tbody></table></div><p>Two more are often named, and their code was not read for this page: <a href="https://github.com/FN-FAL113/cs2-server-picker">CS2 Server Picker</a> by FN-FAL113 (2.5.1, 14 Mar 2026; its author marks it as legacy and points to Server Picker X) and <a href="https://github.com/Jyben/cs2-mm-server-picker">CS2 MM Server Picker</a> by Jyben (1.2.3, 3 Oct 2024).</p>`],
      ['How each one blocks', `<p>A server picker makes the regions you don't want unreachable: a Windows Firewall rule blocks the IPs of Valve's relays there (Steam Datagram Relay). What differs is the program the rule is for. Dota 2 and Deadlock use the same relays as CS2: on 28 Nov 2026 all 175 relay IPs in Dota 2's list and all 151 in Deadlock's were also in CS2's list (Valve's <code>GetSDRConfig</code>).</p>${flow}<p>Server Picker X, Steam Route Tool and CS2 Region Picker write rules that name no program, so Windows applies them to every program on the PC (CS2 Region Picker blocks the same IPs inbound too). Pickroute writes one rule per game that names the game's exe, so a CS2 rule changes nothing for Dota 2, Deadlock, Steam or your browser. None of the four changes the game itself.</p>`],
      ['Side by side', `<p>Each link goes to the lines of that picker's code at the version above. "Not checked" means we did not find it in the code, not that it is missing.</p>${vsTable}<p>Pickroute's own weak spots are in the table too: no Linux build, no Authenticode signature yet, and a bigger download because .NET is inside.</p>`],
      ['Where the others are the better pick', `<ul><li><b>Linux.</b> Server Picker X has a Linux build. Pickroute, Steam Route Tool and CS2 Region Picker are for Windows only.</li><li><b>Open source.</b> Server Picker X, Steam Route Tool and CS2 Region Picker are GPL-3.0: you can change the code and share your build. Pickroute's source is public to read, but its licence is All rights reserved.</li><li><b>A smaller download.</b> Steam Route Tool's small exe is ${mb(877244)} (it needs the .NET 10 Desktop Runtime) and CS2 Region Picker is ${mb(1057431)} (it needs .NET 8). Pickroute.exe is ${mb(rel.size)} because .NET is inside, so it needs nothing else.</li><li><b>More years and more stars.</b> Server Picker X has 207 stars on GitHub and Pickroute 22. The same author's older CS2 Server Picker, from June 2023, has 628, and CS2 MM Server Picker has been around since June 2019, from the CS:GO days, with 241.</li><li><b>Only CS2 on your PC?</b> If no other program you use talks to Valve's relays, a rule for every program blocks the same thing for CS2 as a rule for <code>cs2.exe</code>.</li></ul>`],
      ['Run the test yourself', `<p>You can see what any picker wrote without a script: open <code>wf.msc</code> &gt; Outbound Rules, open the picker's rule and look at Programs and Services. "All programs that meet the specified conditions" means every program; "This program" with a path means one exe.</p><p>The scripts for the full test are in the repository, in <a href="${REPO}/tree/main/benchmarks/windows-region-blocking"><code>benchmarks/windows-region-blocking</code></a>: <code>snapshot.ps1</code> saves every outbound block rule with its program and addresses to a CSV and changes nothing, and <code>compare.ps1</code> says, for each new rule, whether it blocks every program or only <code>cs2.exe</code>. The steps are in <code>methodology.md</code>: a snapshot before, after Pickroute, after each other picker, and back. Our measurements on a PC with CS2 are not published yet. When they are, they go on this page with the CSV, and the cells that only quote the code today will say what was measured.</p>`],
    ],
    faq: [
      ['What is the best CS2 server picker?', 'It depends on what you need, and this page is written by Pickroute\'s author. On Linux, Server Picker X. If you want GPL source you can change, Server Picker X, Steam Route Tool or CS2 Region Picker. If you want the block to touch cs2.exe only, so Dota 2, Deadlock and the rest of the PC keep every relay, Pickroute: of the four, it is the only one whose rule names the game\'s exe.'],
      ['Server Picker X vs Pickroute: what is the difference?', 'Both block Valve\'s relays with Windows Firewall. Server Picker X writes one rule per region that names no program, so every program loses those relays, and it runs on Windows and Linux under GPL-3.0. Pickroute writes one rule per game for that game\'s exe, checks it every 30 seconds while it is open and updates itself with a signed checksum; it is for Windows only, with public source under All rights reserved.'],
      ['Is there a Steam Route Tool alternative?', 'Yes. Server Picker X and CS2 Region Picker work the same way, with rules for every program, and the Regions page of Pickroute does it with one rule for the game\'s exe only, for CS2, Dota 2 and Deadlock. Steam Route Tool\'s small exe is the smallest download of the four.'],
      ['Does a server picker block other games too?', 'One whose rule names no program does: Dota 2 and Deadlock use the same relays as CS2, so blocking a CS2 region that way blocks it for them too. Pickroute\'s rule names cs2.exe, so the other games are not touched.'],
      ['How can I see which programs a picker\'s rule blocks?', 'Open wf.msc > Outbound Rules, open the picker\'s rule and look at Programs and Services. "All programs that meet the specified conditions" means every program; "This program" with a path means one exe.'],
    ],
  },
  {
    slug: 'copy-cs2-config',
    // the title and the H1 say "another account", the words of the searches that reach this page (Search Console)
    title: 'How to copy CS2 settings to another account (all of them)',
    desc: 'How to copy your CS2 config to another account: binds, crosshair, sensitivity and video between Steam accounts in one click, with backups and undo.',
    nav: 'Copy CS2 settings',
    blurb: 'Crosshair, binds and video on every account.',
    eyebrow: 'CS2 config manager',
    h1: 'Copy your CS2 settings and crosshair to another account',
    lead: 'Want to copy all CS2 settings from one account to another? Binds, crosshair, sensitivity and video, on a new account in one click. The Configs page of Pickroute copies your CS2 config between the accounts on your PC, one part at a time or all of it, keeps a backup of everything it changes, and can export CS2 settings as a .zip for another PC.',
    crop: ['configs', 116, 160, 660, 330, 'The Configs page: each account with its crosshair, when its config last changed and whether it gets the sync from the main account'],
    related: ['steam-account-switcher', 'steam-profile-editor', 'cs2-region-picker'],
    sections: [
      ['Where CS2 keeps each account\'s config', `<p>CS2 saves settings per Steam account in <code>Steam\\userdata\\&lt;id&gt;\\730\\local\\cfg</code>:</p><ul><li>binds in <code>cs2_user_keys_0_slot0.vcfg</code></li><li>crosshair and game settings in <code>cs2_user_convars_0_slot0.vcfg</code></li><li>video in <code>cs2_video.txt</code></li><li>HUD, radar and audio in <code>cs2_machine_convars.vcfg</code></li></ul><p>Copying these by hand works, but it's easy to copy the wrong folder, and Steam Cloud can bring the old files back. The app writes the same files CS2 writes when you change a setting, and never the game itself (<a href="../is-it-safe/">what it changes</a>). The folder, file by file, is in <a href="../cs2-config-file-location/">where CS2 saves your config</a>.</p>`],
      ['What the Configs page does', `<ul><li><b>Pick what to copy:</b> binds, crosshair, the other game settings (sensitivity, viewmodel), video, and HUD, radar and audio, each on its own. You can copy only the crosshair and keep each account's sensitivity.</li><li><b>Sync modes:</b> from a main account, from the account you used before, or latest change wins. It runs when a new account shows up, before the app logs in or opens CS2, or when you click Sync now.</li><li><b>Never with CS2 open.</b> CS2 saves its config when it closes and would undo the copy, so the copy waits until it closes.</li><li><b>Steam Cloud too.</b> The app writes the cloud copy the same way CS2 does, so Steam uploads the new one on the next launch.</li><li><b>Backups.</b> Every change keeps a backup (the 20 newest per account), and Undo last sync takes the last sync back. An account you changed in game since stays as it is, with its backup kept.</li><li><b>Snapshots and compare.</b> Save a config under a name, export it as a .zip for another PC, and compare two accounts setting by setting with a crosshair preview.</li><li><b>Video stays this PC's.</b> Each account keeps this PC's refresh rate and monitor, so a 144 Hz screen doesn't end up at 60 Hz.</li></ul>`],
    ],
    faq: [
      ['Can\'t I just use the crosshair share code?', 'The share code only moves the crosshair. Your binds, sensitivity, viewmodel, video, HUD, radar and audio stay behind, and you have to paste it on every account. The Configs page copies all of it, or only the parts you tick, to every account at once.'],
      ['My settings keep going back. Why?', 'Steam Cloud. If an account was played on another PC since, Steam may bring that version back or ask which one to keep. If it keeps happening, turn off Steam Cloud for CS2 (CS2 > Properties > General).'],
      ['Can I move my config to another PC?', 'Yes. Save a snapshot and export it as a .zip. The .zip only has the config files and the name, never the account.'],
      // the words people search with (Search Console: "cfg cs2", "save config cs2", "how to export cs2 settings")
      ['Where is the CS2 config file?', 'In your Steam folder, one folder per account: Steam\\userdata\\(account ID)\\730\\local\\cfg. Binds are in cs2_user_keys_0_slot0.vcfg, the crosshair and game settings in cs2_user_convars_0_slot0.vcfg, video in cs2_video.txt, and HUD, radar and audio in cs2_machine_convars.vcfg.'],
      ['How do I save or export my CS2 settings?', 'Copy that cfg folder somewhere safe, or let the app do it: on the Configs page, save a snapshot under a name and export it as a .zip. You can bring it back on this PC or on another one.'],
    ],
  },
  {
    slug: 'steam-account-switcher',
    title: 'Steam account switcher for CS2, with ban marks per server',
    desc: 'Switch Steam accounts for CS2 without typing passwords. See VAC, game and trade bans and cooldowns, and which account is banned on which server.',
    nav: 'Steam account switcher',
    blurb: 'No passwords, ban marks per server.',
    eyebrow: 'Alt accounts for CS2',
    h1: 'Steam account switcher for CS2, with ban marks per server',
    lead: 'Pickroute switches between the Steam accounts saved on your PC without asking for passwords, and knows which account is banned where. One hotkey tries to get you another IP, logs into the next clean account and joins the server again.',
    crop: ['accounts', 116, 40, 530, 600, 'The Accounts page: saved Steam accounts as cards, with ban status, cooldowns, In rotation and Log in'],
    related: ['cs2-ip-ban', 'copy-cs2-config', 'steam-profile-editor'],
    sections: [
      ['What it does', `<ul><li><b>No passwords.</b> It uses the logins Steam already saved (the accounts where you ticked Remember me). Switching never asks for or stores a password.</li><li><b>Bans and cooldowns at a glance:</b> VAC, game and trade bans, and a countdown for the cooldown you set on each account, with filters for No bans, Banned, Cooldown and Not in rotation.</li><li><b>Server ban marks.</b> When CS2's console shows a ban, the account in use is marked for that server and for the rest of the same community. Next account skips accounts on cooldown or marked on that server, and joining there with a marked account asks first.</li><li><b>In rotation.</b> Untick In rotation on an account's card and Next account never picks it. The Not in rotation tab lists those accounts.</li><li><b>Next account.</b> The button names the account it will use, like New IP + atlas, and tries to get you another IP, logs into that account and joins the last server again. <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F9</kbd> (you can change it) does it from inside the game. In Settings &gt; Next account you pick which of those steps it does.</li><li><b>Checks the result.</b> CS2 only opens once Steam is really on the new account; if Steam logs in to another one, the app tells you.</li><li><b>Backups of Steam's account list.</b> Before each switch the app keeps a copy of <code>loginusers.vdf</code>, and a failed switch puts Steam's previous account back.</li></ul>`],
      ['Made for community servers', `<p>A ban on a community server is usually on your Steam account, your IP, or both. The switcher pairs with the rest of the app: after a ban, a new IP from your phone's mobile data and the next account that server hasn't banned, in one step. Your crosshair, binds and video settings can follow you to every account (<a href="../copy-cs2-config/">copy your CS2 config between accounts</a>; <a href="../cs2-config-file-location/">where CS2 saves your config</a>), and so can a name and avatar (<a href="../steam-profile-editor/">Steam profile editor</a>). <a href="../cs2-ip-ban/">How to tell which ban you have</a>.</p>`],
    ],
    faq: [
      ['How do I switch Steam accounts without typing my password?', 'Log in to each account once with Remember me ticked. After that the app switches between them in one click, or with Ctrl+Shift+F9 from inside the game, without asking for a password.'],
      ['Does it store my Steam password?', 'No. It uses the logins Steam already saved on your PC, and switching never asks for your password or your Steam Guard codes. The only place you type a password is Sign in on the Profiles page: it\'s used once and never saved, and only Steam\'s sign-in token is kept, encrypted with Windows.'],
      ['Will switching get my account banned?', 'Switching only changes which saved account Steam logs in to, the same as picking it in Steam yourself.'],
    ],
  },
  {
    slug: 'steam-profile-editor',
    title: 'Change name and avatar on all your Steam accounts at once',
    desc: 'Bulk edit Steam profiles: name, avatar, real name, bio, country, privacy and custom URL on many accounts from one template, with preview and restore.',
    nav: 'Steam profile editor',
    blurb: 'Name, avatar and privacy on many accounts.',
    eyebrow: 'Steam profile editor',
    h1: 'Change the name and avatar on all your Steam accounts at once',
    lead: 'The Profiles page of Pickroute changes the name, picture, real name, bio, country, privacy and custom URL of the Steam accounts you pick, from templates you save. You see each account now and after before anything is sent.',
    crop: ['profiles', 116, 40, 560, 430, 'The Profiles page: step 1, the look every picked account gets, with its name, picture, country, bio and privacy'],
    related: ['steam-account-switcher', 'copy-cs2-config', 'is-it-safe'],
    sections: [
      ['What you can do', `<ul><li><b>Templates.</b> Save a look (name, picture, real name, bio, country, privacy, custom URL) and apply it to any accounts.</li><li><b>Make the others look like</b> one account in one click, or copy the look of any public Steam profile from its link.</li><li><b>Numbers and names:</b> <code>nightfall {n}</code> gives nightfall 1, nightfall 2 and so on; <code>{name}</code> keeps each account's current name, so <code>{name} | NV</code> adds a tag.</li><li><b>Preview first.</b> Each account is shown now and after. Apply changes them one after another with a pause, and each result is shown in plain words.</li><li><b>Undo.</b> A copy of each profile, picture included, is kept before the first change. Restore original puts it back.</li><li><b>New accounts</b> can get a template on their own the first time they show up.</li></ul>`],
      ['Your login stays yours', `<p>Changing a profile needs a Steam web session, like your browser has. You sign in the way Steam's own login page works (password and Steam Guard, or a QR code from the Steam app). The password goes straight into Steam's encryption for that sign-in and is never saved. The app keeps only Steam's sign-in token, encrypted with Windows so only your Windows user can open it, and you can end it any time with Sign out on the Profiles page, or in Steam &gt; Settings &gt; Security &gt; Authorized devices.</p><p>The app refuses a name, bio or URL that would show a login saved on your PC, and pictures are saved again as a new JPG, so photo data like GPS never reaches Steam.</p>`],
    ],
    faq: [
      ['Can I change the name on all my Steam accounts at once?', 'Steam itself has no way to edit several accounts in one go. The Profiles page does it: pick the accounts, pick a template or one account\'s look, check the preview and click Apply. The accounts are changed one after another, and Restore original puts each one back.'],
      ['Can it clear "previously known as"?', 'Yes, with Clear name history, which is off unless you tick it. That one is permanent: Steam has no way back.'],
      ['Where are my templates kept?', 'On your PC only, in SRT_Dados/profiles. Nothing leaves your PC except what you apply to Steam.'],
    ],
  },
  {
    slug: 'change-ip-with-phone',
    title: 'Change your CS2 IP with an Android phone (USB tethering)',
    desc: "Set up your Android phone's mobile data for CS2 only: USB tethering, game-only routing, a kill switch and a new IP in one click over ADB. Free for Windows.",
    nav: 'Change IP with your phone',
    blurb: 'Setup, game-only routing and a new IP in one click.',
    eyebrow: 'Setup guide',
    h1: 'Set up an Android phone for CS2: USB tethering, and a new IP in one click',
    lead: 'The whole setup, start to finish: the phone shares its mobile data over USB, only CS2, Steam and your servers use it, and Change IP tries to get you another carrier IP from the PC.',
    crop: ['connection', 104, 40, 672, 440, 'The Connection page: protection on, the IP servers see, and the route from this PC through the phone to the servers'],
    related: ['cs2-iphone-hotspot', 'cs2-ip-ban', 'is-it-safe'],
    sections: [
      ['What you need', `<ul><li>Windows 10 or 11 (64-bit) and admin rights: routes and firewall rules are system settings.</li><li>Windows Firewall turned on. Third-party firewalls that turn it off (some antivirus suites) leave the app without a kill switch, and it says so.</li><li>An Android phone or iPhone with mobile data, and a USB cable or the phone's Wi-Fi hotspot (<a href="../cs2-mobile-data/">what ping and how much data to expect</a>).</li><li>USB debugging on the phone, only if you want to change IP from the PC.</li></ul>`],
      ['USB tethering alone, or with Pickroute', `<p>USB tethering on its own already puts a PC on the phone's mobile data. What it doesn't do:</p><div class="tbl"><table><thead><tr><th scope="col"></th><th scope="col">USB tethering alone</th><th scope="col">With Pickroute</th></tr></thead><tbody>
<tr><td>What uses the phone</td><td>Windows picks the connection, for everything at once. It has no setting to send one app through the phone.</td><td>CS2, Steam and your servers. Your browser and Discord stay on your home connection. Or the whole PC, if you choose.</td></tr>
<tr><td>If the phone drops</td><td>The game can go on over your home connection, and the server sees your home IP.</td><td>The kill switch blocks the game until the phone is back, so your home IP doesn't show.</td></tr>
<tr><td>A new IP after a ban</td><td>Turn mobile data off and on, on the phone, and rejoin by hand.</td><td>Change IP from the PC (Android, with USB debugging), and Change IP &amp; rejoin from inside the game.</td></tr>
<tr><td>Checking it worked</td><td>Up to you.</td><td>Connection checks that the IP servers see is not your home IP, and Run leak test checks again.</td></tr>
</tbody></table></div><p>Your ping is the phone's either way: the app doesn't make mobile data faster. It decides what goes through the phone and what happens when it drops.</p>`],
      ['Set it up', `<ol><li><b>Download <code>Pickroute.exe</code></b> from the <a href="${NOTES}">latest release</a> into a folder only admins can change, like <code>C:\\Program Files\\Pickroute</code>. It runs as admin, so it doesn't run from Downloads: started there, it offers to install itself in that folder in four short steps. Windows may warn first: the exe isn't code-signed yet, so SmartScreen may ask first. More info &gt; Run anyway, or <a href="../is-it-safe/#check-your-download">check the download</a> first. Updates are checked with a signature.</li><li><b>Plug the phone in by USB,</b> turn on USB tethering (Personal Hotspot on an iPhone) and turn off the phone's Wi-Fi, so it shares mobile data and not your home Wi-Fi. If the phone joins a Wi-Fi network, the app blocks your servers and CS2 as soon as it sees it.</li><li><b>Run the app.</b> Protection starts off, so nothing is blocked yet. Paste the servers you play on into Servers: <code>IP:port</code>, <code>connect IP:port</code> or <code>steam://connect</code> links (an IP without a port gets the Default port, 27015 unless you change it).</li><li><b>Something missing?</b> Phone setup under Phone lists the steps (the cable and its driver, USB debugging, tethering, the phone's Wi-Fi, where other apps go). Each one checks itself and turns green, and where the app can do it there is a button.</li><li><b>Turn on protection</b> on Connection. With CS2 and Steam running, every check should be green, including Phone IP is not your home IP. Run leak test to be sure.</li></ol><p>On the hotspot instead of a cable? Connect the PC to it and pick it under Connection &gt; How the PC connects to the phone.</p>`],
      ['Change IP from the PC', `<p>On an iPhone, switch Airplane Mode on and off on the phone instead: only Android lets a PC do it (<a href="../cs2-iphone-hotspot/">CS2 with an iPhone</a>). On Android, turn on USB debugging on the phone and allow the PC when the phone asks. If ADB isn't installed, the app can download Google's platform-tools for you (about 7 MB).</p><p>Change IP then turns mobile data (or airplane mode) off and on to get you a new IP, tries again if the carrier gives the same one back (3 tries by default, up to 10), and keeps the old IPs in a list so you can see it changed. It also tells you if the new IP is in a new /16 range, because some admins ban whole ranges; Settings &gt; Keep changing until the IP is in a new range uses those tries to look for one. On the hotspot, Change IP works if the phone is also plugged in by USB with USB debugging on.</p>`],
      ['Game only, whole PC or no phone', `<ul><li><b>Game only:</b> CS2, Steam and your servers use the phone. Your browser and Discord stay on your home connection and don't eat mobile data. Steam's downloads can use the phone, so pause the big ones while you play. CS2's game traffic only leaves through the phone, so a community server that isn't on your list may not connect until you add it, and matchmaking needs Steam through the phone (on by default).</li><li><b>Whole PC:</b> while the phone is connected, everything goes through it, DNS included, and IPv6 is blocked. If the phone drops, CS2 and your servers are blocked and the rest of the PC goes back to your home connection.</li><li><b>No phone:</b> play on your home connection. The kill switch is off, servers see your home IP, and the app says so. Only a server that banned the IP you have now and the regions you turned off stay blocked. Accounts, Configs, Profiles and Regions keep working.</li></ul><p>Once a phone has been connected, the kill switch (Block if the phone drops, in Checks) keeps your servers and CS2's game traffic on it: a pulled cable cuts CS2 off instead of falling back to your home IP. Before that, CS2 isn't locked, so trying the app without a phone never leaves CS2 unable to connect at home.</p>`],
    ],
    faq: [
      ['Why use Pickroute instead of plain USB tethering?', 'Tethering alone leaves it to Windows which connection every app uses, and if the phone drops the game can go on over your home connection. Pickroute sends only CS2, Steam and your servers through the phone, blocks the game when the phone drops, and tries to get you another IP from the PC on Android. It doesn\'t make the phone\'s connection faster.'],
      ['Can Windows send only CS2 through my phone\'s hotspot?', 'Not by itself: when you tether a phone, Windows has no setting to pick one app for it. Pickroute adds the routes for CS2, Steam and your servers, so only they use the phone and the rest of the PC stays on your home internet. You can still send the whole PC through the phone if you want.'],
      ['My carrier uses CGNAT. Is that a problem?', 'No. You share a public IP with other customers and servers see that shared one. Change IP still works, and when the carrier gives you the same IP back, the app keeps trying.'],
      ['Will my ping be worse?', 'Usually, yes. Mobile data adds latency and jitter, so expect a higher ping than at home. A good 4G or 5G signal helps a lot: put the phone near a window and keep it charging. The ping in Servers is measured through the phone, so you see it before you join, and Connection quality tells you when the connection itself is weak. While it is weak, Whole PC drops to Game only so CS2 doesn\'t share the phone with the rest of the PC; turn off Fall back to Game only on a weak connection in Settings > Mobile data to stop that.'],
      ['Does it work with a 4G or 5G USB dongle?', 'It works as the connection: if the app doesn\'t pick it on its own, choose it under Connection > How the PC connects to the phone. Change IP needs an Android phone with ADB, though.'],
    ],
  },
  {
    // a page for the searches about playing on a hotspot ("can you play cs2 on a hotspot", "how much data does
    // cs2 use"). Facts from docs/FAQ.md (the basics; Phone and connection) and docs/FEATURES.md (Connection quality, Mobile
    // data warning). The data per hour has no official number: the range is what players measured, and the page says so.
    slug: 'cs2-mobile-data',
    title: 'CS2 on a phone hotspot or mobile data: ping and data use',
    desc: "Can you play CS2 on your phone's hotspot or USB tethering? What ping to expect, how much mobile data a match uses, and how to keep the game steady.",
    nav: 'CS2 on mobile data',
    blurb: 'Ping, lag and how much data a match uses.',
    eyebrow: 'Mobile data',
    h1: 'Play CS2 on mobile data: ping, lag and how much data it uses',
    lead: "Yes, you can play CS2 on your phone's mobile data, by USB tethering or its hotspot. The server then sees your carrier's IP, not your home IP. The price is a higher ping and a connection that changes with the signal. Here is what to expect and how to keep it steady.",
    crop: ['connection', 104, 40, 672, 440, 'The Connection page: protection on, the IP servers see, and the route from this PC through the phone to the servers'],
    related: ['change-ip-with-phone', 'cs2-iphone-hotspot', 'hide-ip-cs2'],
    sections: [
      ['What ping to expect', `<p>Usually a higher one than at home. Mobile data adds latency and jitter, and a busy cell can drop packets, so the game can feel less smooth even when the ping looks fine. Your carrier, the signal and the time of day count for more than the phone itself.</p><ul><li><b>A good 5G or 4G signal</b> helps a lot. Put the phone near a window and keep it charging.</li><li><b>A weak signal, 3G or a crowded cell</b> means spikes, and no setting on the PC fixes that.</li></ul><p>The app measures it for you. The ping column in Servers goes through the phone, so you see what you'll get before you join (<a href="../cs2-ping-test/">test your ping to each region</a>). Connection quality in Checks pings through the phone every 30 seconds and says Good, Fair or Weak. Weak means a ping of 150 ms or more, jitter of 40 ms or more, or 2 of 8 pings lost, twice in a row.</p>`],
      ['How much mobile data CS2 uses', `<p>Valve gives no official number. Players who measured it report roughly 150 to 450 MB for an hour of play, more than CS:GO used. Voice chat adds a little.</p><p>The game is rarely what empties a data plan. Everything else on the PC is: Windows updates, downloads, video, a Discord stream. That is what Game only mode is for: only CS2, Steam and your servers use the phone, and the browser, Discord and Windows updates stay on your home connection. Steam's downloads can use the phone, so pause the big ones. The Phone box on the Connection page counts what went through the phone since the app opened and in this month of your plan (it starts on the day your plan renews), and the app warns you at 80% and at 100% of the GB you set.</p>`],
      ['USB tethering or Wi-Fi hotspot', `<p>Both work, with an Android phone or an iPhone (<a href="../cs2-iphone-hotspot/">CS2 with an iPhone</a>). USB tethering is usually the steadier one: there is no Wi-Fi between the PC and the phone, the phone charges while you play, and on Android the same cable lets the app change your IP. The hotspot is fine when you have no data cable. If Windows jumps back to your home Wi-Fi, the app blocks the game instead of letting it out from home. A 4G or 5G USB dongle or router works as the connection too.</p>`],
      ['Keep it steady', `<ul><li>Use Game only, so nothing else shares the phone with the game.</li><li>Keep the phone by a window, plugged in, with nothing heavy running on it.</li><li>Check that the phone's network mode includes 5G. Forcing 5G only helps where the 5G signal is good.</li><li>If the connection stays weak, Change IP can put you on another cell. With "Keep changing until the connection is good", the app does that for you.</li><li>The kill switch covers the bad moments: if the phone drops, Windows Firewall blocks CS2 instead of letting it fall back to your home IP.</li></ul><p>Ready to try it? <a href="../change-ip-with-phone/">Set up the phone</a>.</p>`],
    ],
    faq: [
      ['Can you play CS2 on a mobile hotspot?', 'Yes. Connect the PC to the phone by USB tethering or its Wi-Fi hotspot and CS2 plays over mobile data. Expect a higher ping than on a home line. A good 5G or 4G signal makes the game steadier.'],
      ['How much data does CS2 use per hour?', 'Valve gives no official number. Players who measured it report roughly 150 to 450 MB for an hour of play. Other programs on the PC usually use far more than the game, which is why Game only mode keeps them on your home connection.'],
      ['Is USB tethering better than a hotspot for gaming?', 'Usually, yes. A cable takes Wi-Fi out of the path between the PC and the phone, so there is one less thing that can add lag, and the phone charges while you play.'],
      ['Does the server see that I play on mobile data?', 'It sees your carrier\'s IP, like for any player on a phone connection. It doesn\'t see your home IP.'],
    ],
  },
  {
    // a page for "cs2 ping test", "cs2 server locations", "cs2 ping spikes" (Google suggestions).
    // The app's side comes from docs/FEATURES.md (Regions, Connection quality). The ranges of a good ping are players' rules of
    // thumb, not Valve's, and the page says so. Nothing here claims how the app measures a region beyond what the docs say.
    slug: 'cs2-ping-test',
    title: 'CS2 ping test: your ping to every Valve region, free',
    desc: 'Test your CS2 ping to each Valve matchmaking region before you queue, learn what a good ping is and what to do about spikes. Free for Windows.',
    nav: 'CS2 ping test',
    blurb: 'Your ping to every region, and what to do about spikes.',
    eyebrow: 'CS2 ping test',
    h1: 'CS2 ping test: see your ping to every Valve region',
    lead: "CS2 puts you in the matchmaking region where your ping to Valve's relays is good, and the game never shows you that list. The Regions page of Pickroute does: every region by continent with its ping, measured the way the game will reach it, before you queue.",
    crop: ['regions', 104, 40, 640, 470, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping'],
    related: ['cs2-region-picker', 'cs2-packet-loss-test', 'cs2-mobile-data'],
    sections: [
      ['Test your ping before you queue', `<ol><li>Run <code>Pickroute.exe</code> (it asks for admin) and open Regions. You don't need the phone or protection for this (<a href="../is-it-safe/">what the app changes on your PC</a>).</li><li>Press Refresh. The list comes from Valve's own relay list, grouped by continent and city, and the app pings each region.</li><li>Read the ping next to each region. With protection on, it is measured through the phone; with protection off, or in No phone mode, through your home connection.</li><li>If a region you don't want is the closest, turn it off, or use a shortcut such as Closest 3 or Ping under X ms (<a href="../cs2-region-picker/">how the CS2 region picker works</a>).</li></ol><p>A ping test is a snapshot: press Refresh again at the time of day you play, because the number moves.</p>`],
      ['Read the numbers', `<p>These are players' rules of thumb, not numbers from Valve:</p><div class="tbl"><table><thead><tr><th scope="col">Ping</th><th scope="col">How it plays</th></tr></thead><tbody>
<tr><td>Under about 30 ms</td><td>Close to instant. Usually a region in your own country.</td></tr>
<tr><td>30 to 60 ms</td><td>Fine for any mode, competitive included.</td></tr>
<tr><td>60 to 100 ms</td><td>Playable. You start to notice it in peeks and spray fights.</td></tr>
<tr><td>Over 100 ms</td><td>Hard to play well: shots and peeks land late.</td></tr>
</tbody></table></div><p>Ping is only one of three numbers. Jitter is how much the ping moves from one packet to the next, and packet loss is the packets that never arrive. A steady 60 ms plays better than a ping that swings between 20 and 120. On the phone, Connection quality in Checks pings every 30 seconds and shows ping, jitter and loss. It calls the connection Weak at a ping of 150 ms or more, jitter of 40 ms or more, or 2 of 8 pings lost, twice in a row.</p>`],
      // Regions > Test each region. The limits are Quality.Rate's, the counts RegionTest's (tools/site-perda.test.mjs)
      ['Jitter and packet loss per region', `<p>Ping alone doesn't tell you if a region is bad today. In Pickroute, open Regions and press Test each region: it sends 20 ICMP echoes to every region you allow, 8 regions at a time, from the connection CS2 uses, and each region shows its average, its jitter (how much the ping moves between two answers) and its loss. Good, fair and weak use the same limits as the app's phone connection check: any loss, 80 ms or more, or jitter of 20 ms or more is fair; 20% loss, 150 ms or jitter of 40 ms is weak. Some of Valve's relays don't answer pings: they show "no answer", which doesn't mean the region is bad.</p><p>What CS2 itself shows during a match, what jitter does to the game and what to do with a weak region: <a href="../cs2-packet-loss-test/">CS2 packet loss test</a>.</p>`],
      ['In the game, and by hand', `<p>In a match, the Ping column of the scoreboard (the Tab key) shows your ping to that server. Matchmaking has a ceiling of its own: Max Acceptable Matchmaking Ping in Settings &gt; Game only sets the highest ping you accept, and it doesn't choose a region.</p><p>You can also ping Valve's relays yourself. Open <code>https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730</code>: each site (a "pop", like <code>fra</code> for Frankfurt) lists the IPs of its relays, and <code>ping</code> in Windows Terminal shows the time to one of them. It is a rough guide: <code>ping</code> measures ICMP through your PC's usual connection, and the game sends UDP through Valve's relay network. The app measures ICMP too, but through the connection the game uses (the phone when it is on), so its numbers are closer to what the game gets. Doing it for every region is dozens of IPs, and Valve changes the list from time to time.</p>`],
      ['Ping spikes with good internet', `<p>When the average is fine but the game stutters, the cause is usually one of these:</p><ul><li><b>Wi-Fi.</b> Radio interference and a weak signal come and go. A cable removes the biggest cause.</li><li><b>Something else using the line.</b> Downloads, game updates, a stream or video on another device in the house.</li><li><b>A region that is far away.</b> If matchmaking keeps putting you on a distant region, turn it off on the Regions page and queue again.</li><li><b>Your provider's route.</b> Some routes to a region are worse than others at some hours. A ping test at the same hour as the match shows it.</li></ul><p>To compare, test through another connection. The app measures through your phone's mobile data when protection is on, so you see both numbers (<a href="../cs2-mobile-data/">CS2 on mobile data: what ping to expect</a>).</p>`],
    ],
    faq: [
      ['How do I test my ping to CS2 servers?', "Open Regions in Pickroute and press Refresh: it lists Valve's matchmaking regions by continent, with the ping of each one. In a match, the scoreboard shows your ping to that server. It is free, for Windows 10 and 11, and needs no phone."],
      ['What is a good ping in CS2?', "As a rule of thumb, under 30 ms is excellent, 30 to 60 ms is fine for competitive, 60 to 100 ms is playable and over 100 ms is hard. Steady matters as much as low: a ping that swings by 100 ms plays worse than a steady 60. These are players' rules of thumb, not Valve's numbers."],
      ['Why is my CS2 ping high when my internet is fast?', "Speed and ping are different things. A fast line can still have a long route to the region, a weak Wi-Fi signal or something else using it. Test each region on the Regions page and turn off the far ones, and use a cable if you play on Wi-Fi."],
      ['Where can I see the CS2 server locations?', "Valve publishes its relay list (Steam Datagram Relay) for the game, with one site per city. The Regions page reads that list and shows each region by continent and city, with its ping, so you see where you can play and how far each one is."],
      ['Does the ping test change my ping?', "No. It only measures. To get a lower ping you keep matchmaking away from the far regions: turn them off on the Regions page and CS2 only looks for a match in the ones you left on."],
    ],
  },
  {
    // Regions > Test each region: "cs2 packet loss", "cs2 jitter", "cs2 packet loss test". CS2's
    // telemetry: Settings > Game > Telemetry, read in two players' guides and named after Valve's Steam Support page (it loads
    // with JavaScript, so its words were not read here): the page names no option it could not check. The app's side is
    // RegionQuality.cs and Quality.Rate; the numbers on this page are checked against them (tools/site-perda.test.mjs).
    slug: 'cs2-packet-loss-test',
    title: 'CS2 packet loss test: loss and jitter to every region',
    desc: "See packet loss and jitter in CS2's telemetry, then test every Valve region before you queue and turn off the weak ones. Free for Windows.",
    nav: 'CS2 packet loss test',
    blurb: 'Loss and jitter to every region, and what to do.',
    eyebrow: 'CS2 packet loss test',
    h1: 'CS2 packet loss test: loss and jitter to every region',
    lead: "Lag with a good ping usually comes from packet loss or jitter. CS2 can show both while you play, for the server you are on. To see them for every region before you queue, the Regions page of Pickroute has Test each region: 20 echoes to each region you allow, and good, fair or weak for each one.",
    crop: ['regions', 104, 40, 640, 470, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping'],
    related: ['cs2-ping-test', 'cs2-region-picker', 'cs2-mobile-data'],
    article: true,
    sections: [
      ['See packet loss in CS2', `<p>CS2 can show its own network numbers while you play. Open Settings &gt; Game and scroll down to Telemetry: each option there is Never, If conditions are poor, or Always. The network ones show the ticks the game missed because packets were lost or came too late, from you to the server and back, and a graph of the jitter. The same options are console commands that start with <code>cl_hud_telemetry_</code>. Valve explains them on its Steam Support page <a href="https://help.steampowered.com/en/faqs/view/5E6F-5B36-5485-F6B9">Source2 Telemetry HUD</a>.</p><p>Read them as what the game missed, not as a share of lost packets. They are about the server you are playing on now: when they keep coming back, something on the way to that server is losing packets. To see the other regions before you queue, test them (below).</p>`],
      ['What jitter is, and why it counts', `<p>Jitter is how much the ping moves from one packet to the next. The game expects its packets at a steady pace, so a packet that comes too late is no use for that moment, the same as a lost one. That is why a ping that swings between 20 and 120 ms plays worse than a steady 60, even when the average looks fine: rubber-banding, and shots that land late.</p><p>CS2 has a setting for it in Settings &gt; Game: Buffering to smooth over packet loss / jitter. It gives each packet a little more time to arrive, for a little more delay. It helps with small spikes, and it can't fix a connection that keeps losing packets.</p><p>Pickroute measures jitter the way games show it: the average change between two answers in a row. On the phone's connection, Connection quality in Checks does it every 30 seconds.</p>`],
      ['Test every region with Pickroute', `<ol><li>Run <code>Pickroute.exe</code> and open Regions. You don't need the phone for this: the test goes out on the connection CS2 uses, through the phone while protection is on, and through your home connection when it is off or in No phone mode.</li><li>Press Test each region, next to Refresh. For each region you allow, the app looks for a relay that answers (it tries the first 3), so one relay that is down doesn't count as loss. Then it sends that relay 20 ICMP echoes, 200 ms apart, 8 regions at a time.</li><li>Each row then shows good, fair or weak, the jitter and the loss (<code>±9 · 0%</code>), and the average becomes the region's ping in the list and on the dial. The line at the top says when you tested.</li><li>While it runs, the same button says Stop the test, and the rest of the window keeps working.</li></ol>${testFig}<div class="tbl"><table><thead><tr><th scope="col">Word</th><th scope="col">When</th></tr></thead><tbody>
<tr><td>good</td><td>No echo lost, under 80 ms and jitter under 20 ms.</td></tr>
<tr><td>fair</td><td>Any echo lost, 80 ms or more, or jitter of 20 ms or more.</td></tr>
<tr><td>weak</td><td>20% lost or more (4 of 20 echoes), 150 ms or more, or jitter of 40 ms or more.</td></tr>
<tr><td>no answer</td><td>None came back. Some of Valve's relays don't answer pings, so this doesn't mean the region is bad.</td></tr>
</tbody></table></div><p>These are the limits of the app's check of the phone's connection (Connection quality), used here as they are. A far region is weak by its ping alone, with no loss at all. It is an ICMP test, not CS2's own ping: Valve's relays talk to each other with their own UDP protocol, which isn't public. So read it as a comparison between regions, from your connection, at this time of day. The results stay in the window: they are not saved and not sent.</p>`],
      ['What to do with a weak region', `<ul><li><b>Turn it off.</b> Untick it on the Regions page, or use a shortcut: Closest 3, your continent only, or Ping under X ms. CS2 then only looks for a match in the regions left on (<a href="../cs2-region-picker/">how the region picker works</a>). Leave a few on: fewer regions means longer queues.</li><li><b>From the notification area.</b> Right-click Pickroute's icon to change CS2's regions without opening the window: Closest 3, your continent only, your saved presets, or Allow all.</li><li><b>Restart CS2</b> if it is open, as the Regions page says.</li><li><b>Every region weak?</b> Then it is your connection, not the regions. On Wi-Fi, try a cable, and check that nothing else is downloading. On mobile data, see <a href="../cs2-mobile-data/">what ping to expect and how to keep it steady</a>.</li><li><b>Test again at the hour you play.</b> Loss and jitter change with the time of day, like the ping (<a href="../cs2-ping-test/">CS2 ping test</a>).</li></ul>`],
    ],
    faq: [
      ['How do I check packet loss in CS2?', "In CS2, open Settings > Game and scroll down to Telemetry. Set the network options to Always and the game shows, while you play, the ticks it missed because packets were lost or late. That is for the server you are on. To compare every region before you queue, use Test each region on the Regions page of Pickroute."],
      ['What is jitter in CS2?', "How much your ping moves from one packet to the next. A late packet is no use to the game, so high jitter feels like packet loss: rubber-banding and shots that land late. A steady ping plays better than a low one that swings."],
      ['How do I test packet loss to each CS2 region?', "Open Regions in Pickroute and press Test each region. It sends 20 ICMP echoes to every region you allow and shows good, fair or weak for each one, with the jitter and the loss. It is free, for Windows 10 and 11, and needs no phone."],
      ['Why does a region say "no answer"?', "None of its echoes came back. Some of Valve's relays don't answer pings at all, so it doesn't mean the region is bad. The test is ICMP, not the game's own traffic."],
      ['How do I fix packet loss in CS2?', "First find where it is. If only some regions are weak, turn them off on the Regions page and CS2 matches in the others. If every region is weak, it is your connection: use a cable instead of Wi-Fi, stop downloads, and on mobile data put the phone near a window. CS2's Buffering to smooth over packet loss / jitter setting helps with small spikes."],
    ],
  },
  {
    // a page for "cs2 config file location", "cs2 config folder", "cfg cs2" (Search Console and Google suggestions).
    // The paths and file names are the ones already on the copy-cs2-config page and docs/FEATURES.md (CS2 config manager); the
    // autoexec.cfg folder is the one CS2 shares with CS:GO. Whether CS2 runs it by itself is said with care: the launch option is the safe way.
    slug: 'cs2-config-file-location',
    title: 'CS2 config file location: where your settings are saved',
    desc: 'Where CS2 saves your config on Windows: the cfg folder per Steam account, what each file holds, autoexec.cfg, and how to back it up or move it.',
    nav: 'CS2 config file location',
    blurb: 'Where the cfg folder is, and what each file holds.',
    eyebrow: 'CS2 config manager',
    h1: 'Where is the CS2 config file? The cfg folder, file by file',
    lead: 'CS2 keeps your binds, crosshair, video and other settings in a cfg folder inside your Steam folder, one folder for each Steam account. Here is how to open it, what each file holds, where autoexec.cfg goes and how to back it all up.',
    crop: ['configs', 116, 160, 660, 330, 'The Configs page: each account with its crosshair, when its config last changed and whether it gets the sync from the main account'],
    related: ['copy-cs2-config', 'steam-account-switcher', 'cs2-region-picker'],
    sections: [
      ['Open the cfg folder', `<p>CS2 saves your settings per Steam account, in:</p><p><code>Steam\\userdata\\&lt;account ID&gt;\\730\\local\\cfg</code></p><ol><li>Open your Steam folder. On most PCs it is <code>C:\\Program Files (x86)\\Steam</code>; if you installed it somewhere else, right-click the Steam shortcut and pick Open file location.</li><li>Open <code>userdata</code>. It has one folder for each account that has signed in on this PC, named with the account ID (a number).</li><li>Open the folder of your account, then <code>730</code> (CS2's app number), then <code>local</code>, then <code>cfg</code>.</li></ol><p>If you can't tell which number is yours, the folder that changed last is the account you played most recently. The Steam account switcher shows each account saved on your PC (<a href="../steam-account-switcher/">Steam account switcher</a>).</p>`],
      ['What each file holds', `<div class="tbl"><table><thead><tr><th scope="col">File</th><th scope="col">What it holds</th></tr></thead><tbody>
<tr><td><code>cs2_user_keys_0_slot0.vcfg</code></td><td>Your binds</td></tr>
<tr><td><code>cs2_user_convars_0_slot0.vcfg</code></td><td>The crosshair and the other game settings, like sensitivity and viewmodel</td></tr>
<tr><td><code>cs2_video.txt</code></td><td>Video settings</td></tr>
<tr><td><code>cs2_machine_convars.vcfg</code></td><td>HUD, radar and audio</td></tr>
</tbody></table></div><p>They are plain text, but CS2 writes them again when it closes, so a change made while the game is open is lost. Edit them only with CS2 closed, and keep a copy first.</p>`],
      ['autoexec.cfg is a different folder', `<p><code>autoexec.cfg</code> isn't one of those files: you write it yourself, as plain text with one console command per line, and it lives in the game's own folder, <code>Steam\\steamapps\\common\\Counter-Strike Global Offensive\\game\\csgo\\cfg</code>. If CS2 doesn't run it on start, add <code>+exec autoexec</code> to the launch options (Steam &gt; CS2 &gt; Properties &gt; General). Unlike the files above, it is the same for every account on this PC.</p>`],
      ['Back it up, export it, move it', `<ul><li><b>By hand.</b> Close CS2, then copy the <code>cfg</code> folder somewhere safe. To restore, close CS2 and copy the files back.</li><li><b>Steam Cloud can undo it.</b> CS2 settings are also kept in Steam Cloud. If an account was played on another PC since, Steam may bring that version back or ask which one to keep.</li><li><b>With the app.</b> The Configs page of Pickroute does all of this for you: it saves a snapshot under a name, exports it as a .zip for another PC (only the config files and the name, never the account), compares two accounts setting by setting, and keeps a backup of everything it changes (<a href="../copy-cs2-config/">copy your config to another account</a>).</li></ul>`],
    ],
    faq: [
      ['Where do I find my CS2 cfg folder on Windows?', 'In your Steam folder: Steam\\userdata\\(account ID)\\730\\local\\cfg. On most PCs Steam is in C:\\Program Files (x86)\\Steam. The account ID is the number of the folder under userdata.'],
      ['Where does autoexec.cfg go in CS2?', 'In Steam\\steamapps\\common\\Counter-Strike Global Offensive\\game\\csgo\\cfg. You create the file yourself. If CS2 does not run it, add +exec autoexec to the launch options in the game\'s properties on Steam.'],
      ['How do I find my Steam account ID?', 'Open Steam\\userdata. Each folder there is one account that has signed in on this PC, named with its account ID. The one that changed last is the account you played most recently.'],
      ['Why do my CS2 settings keep coming back or resetting?', 'Two common reasons: you edited a file while CS2 was open, so it wrote its own copy over yours when it closed, or Steam Cloud brought back a newer version from another PC. Close CS2 before you edit, and check Steam Cloud for CS2 in the game\'s properties.'],
      ['Is the CS2 config the same on every account?', 'No. Each account has its own cfg folder, so a new account starts with defaults. The Configs page of Pickroute copies your binds, crosshair, video and the rest to the other accounts, one part at a time or all of it.'],
    ],
  },
  {
    // Facts only from README.md (Quick start, the FAQ "Does it work with an iPhone?" and the VPN table). The iPhone steps of
    // Phone setup come with beta.11, so this page doesn't mention them until that release is out.
    slug: 'cs2-iphone-hotspot',
    title: "Play CS2 on your iPhone's Personal Hotspot, not your home IP",
    desc: "Pickroute works with an iPhone: Personal Hotspot by USB or Wi-Fi, only CS2 and Steam on it, a kill switch, and a new IP with Airplane Mode.",
    nav: 'CS2 with an iPhone',
    blurb: 'Personal Hotspot, and a new IP by Airplane Mode.',
    h1: "Play CS2 on your iPhone's mobile data, not your home IP",
    lead: "Yes, it works with an iPhone. The iPhone's USB tethering (Personal Hotspot) shows up in Windows like an Android phone, and so does its Wi-Fi hotspot, so community servers see your carrier's IP and not your home IP. One thing is different: for a new IP you switch Airplane Mode on and off on the iPhone yourself.",
    crop: ['connection', 104, 40, 672, 240, 'The Connection page: the IP servers see, and your home IP hidden under This PC'],
    related: ['change-ip-with-phone', 'cs2-ip-ban', 'is-it-safe'],
    sections: [
      ['What works with an iPhone', `<ul><li><b>The protection, the same as on Android.</b> CS2, Steam and your servers go through the iPhone's mobile data (or the whole PC if you pick it), and Windows Firewall blocks CS2 and your servers on your home connection, so those servers see the carrier's IP. Expect a higher ping than at home: <a href="../cs2-mobile-data/">what to expect on mobile data</a>, and <a href="../cs2-ping-test/">how to test your ping to each region</a>.</li><li><b>The kill switch.</b> If the iPhone drops, CS2 loses the connection instead of using your home IP.</li><li><b>Live checks and the leak test</b> on the Connection page show the IP servers see.</li><li><b>Everything that doesn't need a phone:</b> Servers, Accounts, Configs, Profiles and Regions work the same.</li></ul>`],
      ['Set it up', `<ol><li><b>Download <code>Pickroute.exe</code></b> from the <a href="${NOTES}">latest release</a> and put it in a folder only admins can change, like <code>C:\\Program Files\\Pickroute</code>. Started from Downloads or the Desktop, it offers to install itself there in four short steps. Windows may warn first: the exe isn't code-signed yet, so SmartScreen may ask first (<a href="../is-it-safe/#check-your-download">check the download</a>).</li><li><b>Plug the iPhone in by USB</b> and turn on Personal Hotspot, then turn off the iPhone's Wi-Fi, so it shares mobile data.</li><li><b>Open the app</b> (it asks for admin). Paste the servers you play on into Servers, then press Turn on protection on Connection.</li><li><b>Check.</b> Open Connection with CS2 and Steam running. Every check should be green, and the IP servers see must not be your home IP.</li></ol>`],
      ['A new IP on an iPhone', `<p>Change IP from the PC needs ADB, which only Android has. On an iPhone, switch Airplane Mode on, then off again: when the iPhone is back on mobile data, the carrier usually hands out a new IP. The Connection page shows the IP servers see, so you can check it changed before you join again.</p><p>Carriers share each IP between many phones, so the same IP can come back; switch Airplane Mode on and off again. On Android, one click does all of this, and Change IP &amp; rejoin (<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F10</kbd>) joins the server again (<a href="../change-ip-with-phone/">the Android setup</a>).</p>`],
      ['iPhone or Android', `<div class="tbl"><table><thead><tr><td></td><th scope="col">iPhone</th><th scope="col">Android</th></tr></thead><tbody>
<tr><th scope="row">Server sees</th><td class="us">Your carrier's mobile IP</td><td class="us">Your carrier's mobile IP</td></tr>
<tr><th scope="row">How it connects</th><td>Personal Hotspot, by USB cable or Wi-Fi</td><td>USB tethering or the hotspot</td></tr>
<tr><th scope="row">Kill switch</th><td>Yes, in Windows Firewall</td><td>Yes, in Windows Firewall</td></tr>
<tr><th scope="row">New IP</th><td>Airplane Mode on and off, on the iPhone</td><td>One click from the PC (mobile data off and on over ADB)</td></tr>
</tbody></table></div>`],
    ],
    faq: [
      ['Does Pickroute work with an iPhone?', "Yes, the protection does: an iPhone's USB tethering (Personal Hotspot) shows up in Windows like an Android one, and so does its Wi-Fi hotspot. Change IP from the PC needs ADB, which only Android has, so on an iPhone you switch Airplane Mode on and off yourself."],
      ['Why can\'t the app change the IP on my iPhone?', 'Change IP turns mobile data off and on from the PC over ADB, and only Android has ADB. On an iPhone, Airplane Mode on and off does the same by hand.'],
      ['Is it a VPN?', "No. Servers see an ordinary mobile connection from your carrier, the same as someone playing on a phone hotspot, so it usually gets in on servers that block VPNs. It's not a promise: carriers share each IP between many phones, so an IP someone else misused can be flagged."],
    ],
  },
  {
    slug: 'cs2-ip-ban',
    title: 'Does CS2 IP ban? Community server bans and getting back in',
    desc: 'Does CS2 IP ban? Valve doesn\'t, community servers can. Tell an IP ban from a SteamID or range ban, and get back in with your phone\'s mobile data.',
    nav: 'CS2 IP ban',
    blurb: 'Which ban you have and how to get back in.',
    eyebrow: 'CS2 IP ban bypass',
    h1: 'Does CS2 IP ban? VAC no, community servers yes',
    lead: 'Valve doesn\'t IP ban: VAC bans, game bans and cooldowns are on your Steam account, not your IP. Community servers can: their admins and plugins ban your account, your IP or a whole range. Find out which one you have first; when it\'s the IP, a new one gets you back in, for example by changing your IP with your phone.',
    leadHtml: 'Valve doesn\'t IP ban: VAC bans, game bans and cooldowns are on your Steam account, not your IP. Community servers can: their admins and plugins ban your account, your IP or a whole range. Find out which one you have first; when it\'s the IP, a new one gets you back in, for example by <a href="../change-ip-with-phone/">changing your IP with your phone</a>.',
    crop: ['accounts', 673, 160, 547, 240, 'The Accounts page: one account banned on one server and on cooldown, another with a VAC ban'],
    related: ['change-ip-with-phone', 'steam-account-switcher', 'hide-ip-cs2'],
    sections: [
      ['Which ban do you have?', `<div class="tbl fit"><table><thead><tr><th scope="col">What you see</th><th scope="col">The ban</th><th scope="col">What gets you back in</th></tr></thead><tbody>
<tr><td>Another Steam account on the same connection is refused too</td><td>IP ban</td><td class="us">A new IP</td></tr>
<tr><td>The new IP is refused too</td><td>Range ban, often a whole /16</td><td class="us">An IP in a new range</td></tr>
<tr><td>The same account is refused from another connection</td><td>Ban on that SteamID</td><td class="us">Another account; a new IP won't lift it</td></tr>
<tr><td>VAC or game ban on the profile, or a competitive cooldown</td><td>Valve ban on the account</td><td>Nothing on this page: a new IP doesn't change it</td></tr>
</tbody></table></div><p>If CS2's console shows <code>NETWORK_DISCONNECT_STEAM_BANNED</code>, that's the server's own ban list refusing your SteamID, not Steam or VAC. Many servers ban the IP and the account together.</p>`],
      ['Get back in, step by step', `<ol><li><b>Without any app:</b> restarting the router sometimes gives you a new IP, if your provider hands out dynamic IPs, but it's still your home line. Playing on your phone's hotspot works too, since the server then sees the carrier's IP. Before you download anything, <a href="../is-it-safe/">check that it is safe</a>.</li><li><b>With Pickroute:</b> plug in the phone once (<a href="../change-ip-with-phone/">setup</a>), and from then on Change IP &amp; rejoin does it in one click: mobile data off and on over ADB, a new carrier IP, and back on the server. <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F10</kbd> does it from inside the game.</li><li><b>The account too:</b> after a ban the app logs into the next account that server hasn't banned, because the ban is often on the IP and the account.</li><li><b>Range ban:</b> the app tells you whether the new IP is in a new /16 and can use its tries to look for one.</li><li><b>Valve ban:</b> when Steam or VAC refuses the account instead, the app says so and doesn't offer a new IP, because it wouldn't help.</li></ol>`],
      ['What the app remembers', `<ul><li>The account in use is marked as banned on that server and on the rest of the same community (the same tag in the server name, or a community name you set). Next account skips it there, and joining with it asks first.</li><li>With protection on, the server sees the phone's IP, so that's the one it bans, not your home IP (<a href="../hide-ip-cs2/">every way to hide your IP from CS2 servers, compared</a>). Protection starts off unless you set it to start on (Settings > Protection), so turn it on before you join. No app can stop an admin from banning you; this keeps the ban off your house.</li></ul>`],
    ],
    faq: [
      ['Does CS2 IP ban?', 'Valve\'s bans (VAC bans, game bans and cooldowns) are on your Steam account, not your IP. Community servers are different: their admin plugins can ban a SteamID, an IP address or a whole IP range.'],
      // the words people search with (Search Console: "can you get ip banned on cs2", "are vac bans ip bans")
      ['Can you get IP banned in CS2?', 'Not by Valve: VAC bans, game bans and cooldowns are on the Steam account. On community servers, yes: the admins and their plugins can ban your IP or a whole range, and that ban only counts on their servers.'],
      ['Is a VAC ban an IP ban?', 'No. A VAC ban is on the Steam account that was caught, not on your IP. Other accounts on the same connection can still play, and a new IP doesn\'t lift the ban.'],
      ['Will a new IP lift a VAC ban?', 'No. VAC and game bans are on the Steam account, not the IP, and nothing in Pickroute hides cheats from VAC or any other anti-cheat.'],
      ['How do I know if I am IP banned on a CS2 server?', 'Try another Steam account from the same connection. If the server refuses it too, the ban is on your IP. If the same account is refused from another connection as well, like your phone\'s hotspot, the ban is on the account.'],
      ['How long does a CS2 IP ban last?', 'As long as the server\'s admin set it: minutes, days or forever. Each community has its own rules and only its admins can lift the ban. A ban on one community doesn\'t count on another.'],
      ['Some admins ban a whole IP range. Does that matter?', 'After each change the app tells you whether the new IP is in a new /16 or in the same one as before. If you want it to look for a new range, turn on Settings > Keep changing until the IP is in a new range. It uses Change IP\'s tries (3 by default, up to 10).'],
    ],
  },
  {
    slug: 'hide-ip-cs2',
    title: 'Hide your home IP from CS2 community servers without a VPN',
    desc: 'Who sees your IP on CS2 community servers, what they can do with it, and every way to hide it compared: VPN, gaming networks, proxies and mobile data.',
    nav: 'Hide your IP without a VPN',
    blurb: 'Who sees your IP, and every method compared.',
    eyebrow: 'Home IP protection',
    h1: 'Hide your home IP from CS2 community servers, without a VPN',
    lead: 'On a community server you join directly, the server admins and their plugins see your IP. You can\'t hide that an IP is there; you can choose which one it is.',
    crop: ['connection', 104, 40, 672, 240, 'The Connection page: the IP servers see, and your home IP hidden under This PC'],
    related: ['change-ip-with-phone', 'cs2-ip-ban', 'is-it-safe'],
    sections: [
      ['Who sees your IP', `<ul><li><b>Community server admins and their plugins.</b> CS2 game traffic is UDP, sent straight between your PC and the server, and the server needs an address to send packets back. Whoever runs it can see and log that address, and their admin tools act on it.</li><li><b>Not official matchmaking.</b> Valve's matchmaking goes through Steam Datagram Relay, so other players there don't get your IP.</li></ul>`],
      ['What they can do with it', `<ul><li><b>Ban it.</b> An IP ban covers every account you play from that connection, and some admins ban a whole range (<a href="../cs2-ip-ban/">how bans work</a>).</li><li><b>Place it.</b> An IP shows your provider and a rough location.</li><li><b>Aim at it.</b> An IP is what a DDoS hits. With your home IP, that's your home connection.</li></ul>`],
      ['The options, compared', `<div class="tbl"><table><thead><tr><td></td><th scope="col">Server sees</th><th scope="col">Works where VPNs are blocked</th><th scope="col">Cost</th></tr></thead><tbody>
<tr><th scope="row">Phone's mobile data with Pickroute</th><td class="us">Your carrier's IP, like any player on a hotspot</td><td class="us">Yes: it's an ordinary mobile connection</td><td class="us">Free app, your data plan</td></tr>
<tr><th scope="row">VPN</th><td>A datacenter IP</td><td>Often blocked</td><td>Usually a subscription</td></tr>
<tr><th scope="row">Gaming network (GPN)</th><td>The provider's exit IP</td><td>Depends on the provider</td><td>Usually a subscription</td></tr>
<tr><th scope="row">SOCKS or HTTP proxy</th><td>Your home IP (game traffic is UDP)</td><td>Not useful</td><td>Varies</td></tr>
<tr><th scope="row">Restarting the router</th><td>A new home IP, still yours</td><td>Yes, but it's still your home line</td><td>Free, if your IP is dynamic</td></tr>
</tbody></table></div>`],
      ['Why mobile data', `<p>The server sees an ordinary mobile connection from your carrier, not a datacenter, so it usually gets past anti-VPN plugins. Playing on the phone's hotspot by hand gets you that much (<a href="../cs2-mobile-data/">ping, lag and data use on mobile data</a>). It works with an Android phone or an iPhone (on an iPhone the new IP comes from Airplane Mode: <a href="../cs2-iphone-hotspot/">CS2 with an iPhone</a>). The app adds what is hard by hand: only the game uses the phone, a kill switch keeps it there if the cable comes out, live checks and a leak test show the IP servers see, and Change IP tries to get you another. <a href="../change-ip-with-phone/">Set it up</a>.</p>`],
    ],
    faq: [
      ['Does official matchmaking show my IP?', 'Valve\'s matchmaking goes through Steam Datagram Relay, so other players don\'t get your IP there. Community servers you join directly are the ones that see it.'],
      ['Can a community server admin see my IP?', 'Yes. The server needs your IP to send you game packets, so the admins and their plugins can see it, log it and ban it. With your phone\'s mobile data, what they get is your carrier\'s IP.'],
      // the words people search with ("cs2 vpn alternative", "vpn blocked cs2 server")
      ['Why is my VPN blocked on CS2 community servers?', 'Many community servers run anti-VPN plugins. They check each player\'s IP against lists of VPN and datacenter addresses and kick or ban the ones on them. A phone\'s mobile data isn\'t on those lists: it is an ordinary connection from your carrier.'],
      ['What is a VPN alternative for CS2?', 'Your phone\'s mobile data. The server sees your carrier\'s IP and not your home IP, with no VPN server in between and no subscription. You can play on the phone\'s hotspot by hand, or let Pickroute send only CS2 and Steam through the phone, with a kill switch and a new IP in one click.'],
      ['What does cl_hideserverip do?', 'It is a console setting for streamers: with cl_hideserverip 1, CS2 hides the IP of the server you are on from your own screen (console and status), so viewers can\'t see it. It doesn\'t hide your IP: the server still sees your home IP. To hide that, the server has to see another connection, like your phone\'s mobile data.',
        'It is a console setting for streamers: with <code>cl_hideserverip 1</code>, CS2 hides the IP of the server you are on from your own screen (console and status), so viewers can\'t see it. It doesn\'t hide your IP: the server still sees your home IP. To hide that, the server has to see another connection, like <a href="../change-ip-with-phone/">your phone\'s mobile data</a>.'],
    ],
  },
  {
    slug: 'is-it-safe',
    title: 'Is Pickroute safe? What it changes and how to check it',
    desc: 'What Pickroute changes on your PC, why it needs admin, how to verify the download (SHA-256, build attestation), signed updates, and how to undo it.',
    nav: 'Is it safe?',
    blurb: 'What it changes and how to check the download.',
    eyebrow: 'Built to be checked',
    h1: 'Is Pickroute safe?',
    lead: 'A tool that asks for admin and changes your network should explain itself. Here is what Pickroute changes on your PC, what it never touches, and how you can check every release yourself.',
    crop: ['connection', 775, 110, 455, 360, 'The Connection page: the checks, the phone and how the PC connects to it, and the previous IPs'],
    related: ['change-ip-with-phone', 'hide-ip-cs2', 'steam-account-switcher'],
    sections: [
      ['What it changes, and what it never touches', `<ul><li><b>Changes:</b> Windows routes and Windows Firewall rules (all named with the app's prefix), which saved Steam account logs in, and CS2's launch options on your Steam accounts: it adds <code>-condebug -conclearlog</code>, only while Steam is closed, so the app can read kicks and bans in CS2's console log (Settings > Steam turns it off). Only if you use those pages, it also changes CS2's config files (<a href="../cs2-config-file-location/">where CS2 saves your config</a>) and your Steam profiles. Phone setup downloads Google's ADB by itself, and checks that Google signed it.</li><li><b>Never touches:</b> the game's exe or its memory: it never modifies, reads or injects anything there. It can close CS2, for example to switch account. In CS2's cfg folder it only adds the Game State Integration file Valve made for apps like this, and takes it out when you remove the app. It hides nothing from VAC or any anti-cheat.</li><li><b>Why admin:</b> routes and firewall rules are system settings, and Windows only lets admins change them. Steam, CS2, your browser and the programs it opens for you still run as you, not as admin, unless you tick As admin on a program you added.</li></ul>`],
      // the same table as README > Is it safe? > Why it needs admin (tools/docs-facts.test.mjs keeps them in step)
      ['What needs administrator', `<div class="tbl"><table><thead><tr><th scope="col">What needs administrator</th><th scope="col">Why</th></tr></thead><tbody>
<tr><td>Windows Firewall rules: the region block and the kill switch</td><td>Only admins can add or change them</td></tr>
<tr><td>Windows routes and the phone connection's metric (what goes through the phone)</td><td>Only admins can change them</td></tr>
<tr><td>The Start with Windows task</td><td>It starts the app with its admin rights, without a UAC prompt each time</td></tr>
<tr><td>The ADB folder in <code>C:\\ProgramData\\Pickroute</code></td><td>Made so only admins can change it, because the app runs ADB as admin</td></tr>
</tbody></table></div><p>Measuring ping, reading Valve's relay list, the usage stats, Configs, Accounts and Profiles don't need admin, but the app is one process, so they run with the same rights. It doesn't split them out today.</p><p><b>Check that the exe was built from this code</b>, before you run it, with the GitHub CLI: <code>${ATTEST}</code></p>`],
      ['Check your download', `<ul><li><b>The SHA-256 of the exe the Download buttons give:</b> <code>${rel.sha256}</code>. In PowerShell, in the folder with the exe: <code>${HASH_CHECK}</code>. It prints True only for that exact file.</li><li>A <code>.sha256</code> file that comes with the exe proves nothing: whoever makes a fake exe makes its <code>.sha256</code> too. Compare with the hash above, and download only from the release on GitHub, this site or GameBanana.</li><li>Every release is built by GitHub Actions from the public source and comes with a <b>build attestation</b>. With the GitHub CLI: <code>${ATTEST}</code>.</li><li><b>Updates checked with a signature.</b> The app only installs an update whose SHA-256 matches the release and is signed with the project's offline key, with the version inside so an old release can't come back under a new tag. The key isn't on GitHub, so access to the repo alone can't push an exe to installed copies.</li><li><b>VirusTotal</b> for each release: ${short} is flagged by <a href="${VT}">${vtText}</a> (the same SHA-256 as above).</li><li>The exe isn't code-signed, so Windows SmartScreen may warn the first time. More info &gt; Run anyway.</li></ul>`],
      ['Your data', `<ul><li>No account, and no passwords kept. The account switcher uses the logins Steam already saved.</li><li>Usage stats, only if you accept them: you're asked once, when you install or at the first start, with Send stats and Don't send, before any usage stats are sent (closing the question counts as Don't send), and Settings > Send usage stats turns them off any time (no usage stats are sent then, and the app works the same). It sends them when the app has been open for 20 seconds, every 30 minutes while it stays open and when it closes, with a short signal every 15 minutes of what is on (protection, CS2 open, the screen): a random ID made for this install, with no name (Settings > Delete my stats deletes everything kept under it), versions, your country, the mode, how the phone is connected, minutes open, button counts, where on each screen people click (a coarse grid, added up with everyone, with no ID), a few counters, list sizes and errors, and in rough bands how long ago the app was set up, each CS2 match's ping, jitter and lag (never the server), session length and crashes. Once a day a separate report with no ID and no country says the Windows language, window and screen scale, the Windows build, the phone's brand (never the model), Android version and 4G or 5G, and is only added into counts. Never IPs, servers, accounts or names. The server code is public (<a href="${REPO}/tree/main/worker/stats">worker/stats</a>).</li><li>More of what the stats hold, by name or in bands, never a free text or a path: how far down each screen you scroll (in quarters), which on and off settings you changed from how they come, the regions you turned off (Valve's public codes, like <code>fra</code>), which rows of the Checks panel are red, whether you saw, accepted or declined an update notice, on how many of the last 7 days the app was open, and, as yes or no, whether the report came from a hosting network.</li><li>Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates, and now and then while it's open. Turn it off in Settings > Updates > Count my daily update check. No IP and no ID are kept. The download still comes from GitHub and is checked with its signature. The legal basis is legitimate interest (GDPR art. 6(1)(f)): an anonymous signal with no ID, with its own switch.</li><li>Every field and counter the app can send, one line each and checked against the code by a test: <a href="${REPO}/blob/main/docs/TELEMETRY.md">What the usage stats send</a>. In the app, Settings > Privacy > See what is sent shows the next report exactly as it would go out.</li><li>Who keeps them: the author of this project (Sepd0x on GitHub), only to find and fix bugs and make the app better, never sold or shared. The legal basis is your consent (GDPR art. 6(1)(a)): the app asks before it sends any usage stats, you can change your answer any time in Settings > Send usage stats, and Delete my stats removes what was kept. They are stored on Cloudflare, which processes them for the project. Rows with an ID are deleted after 90 days; counts with no ID stay. Delete my stats deletes yours: the request is taken at once and the rows go in the minutes after it (months of daily use can take a few days); for anything else, open an <a href="${REPO}/issues">issue on GitHub</a>, or complain to your data protection authority.</li><li>This website counts visits and clicks on Download with no cookies and no ID: the page, the name of the site you came from (never the page there), or the short name in the link when there is none (like <code>?ref=tiktok</code>), and the country, only as counts per day. With Do Not Track or Global Privacy Control on, it sends nothing. GitHub Pages, which hosts it, keeps its own logs.</li><li>To show the carrier and city, the app asks ipwho.is about your home IP and the phone's IP, so ipwho.is receives both, each one only through its own connection. Your public IP is measured with ipify, icanhazip, Amazon and Cloudflare. The full list, and what the app does with admin rights: <a href="${REPO}/blob/main/docs/PRIVACY-AND-SECURITY.md">Privacy and security</a>.</li><li>Save bug report saves a .zip on your Desktop and sends nothing. It leaves out your current and last home IP, API key, logins, names, SteamIDs, e-mails, Wi-Fi names and your Windows user; look through it before you post it.</li><li>When Pickroute closed by itself, the next start shows the whole crash report it wrote, with Send and Don't send. It goes only if you press Send, with the usage stats on or off: what happened (the error and where, the DLL that failed, or the page that stopped responding), the app and Windows versions, the page that was open, how long the app had been open, and whether CS2 was open and protection was on. Your Windows user, accounts, Steam names, IPs, IDs and e-mails are taken out before you see it. The server keeps it 90 days, with no install ID, no IP and no country. A copy stays in crash.txt for Save bug report.</li></ul>`],
      // the project config (src/Core/RemoteConfig.cs, README > Is it safe?): what it can do, said where people look
      ['What the project can turn off', `<p>From 1.2.0 the answer to the daily update check can carry a small config, signed on the maintainer's own PC with a key of its own. It can only <b>turn off</b> a few parts (Idle, Achievements, Discord, Feature ideas, crash reports, applying crosshairs, CS2 match info, Automations, Steam cleanup), for example when a Steam change makes one of them risky, and show a notice.</p><ul><li>It never turns anything on, never touches protection, the kill switch, routes, firewall rules or <code>--restore</code>, never runs code and never stops the app from opening.</li><li>Where a part is off, the app says so and why, and every change is in the Log. A security notice shows as a band in the window; other notices come once a week at most, never while CS2 is open.</li><li>With the update check's count off, the app reads the same signed block once a day from a file in the repository on GitHub; with the update check off, it asks for nothing. <a href="${REPO}/blob/main/docs/PRIVACY-AND-SECURITY.md#project-config">How it is checked</a>.</li></ul>`],
      // data updates (src/Core/DataUpdates.cs, docs/DATA-UPDATES.md): data the app already reads, never software
      ['Data updates', `<p>The exe you run never changes. What can change without a new version is <b>signed data the app already knows how to read</b>: a part turned off, a few numbers within limits built into the app, and new entries in the lists that change with Valve and Steam, like a new relay country or a phone maker. Data updates can't install software, run scripts or change the Pickroute executable.</p><ul><li>Each revision is signed with a key of its own. The app checks the signature, every file's SHA-256 and size, the versions it is for and its expiry date, and never goes back to an older revision.</li><li>Protection, the kill switch, usage stats and consent, where anything is sent, commands, files and keys are on none of its lists.</li><li>It never applies during a match. Settings &gt; Updates &gt; Data updates shows the revision in use and turns them off, and Reset to built-in data goes back to what the app came with. <a href="${REPO}/blob/main/site/data/HISTORY.md">Every revision</a>.</li></ul>`],
      ['Undo everything', `<p>Turn off protection (on the Connection page, or in the icon&#39;s menu next to the clock) removes the routes and the kill switch, and Allow all on the Regions page lifts the region block. To undo both at once, run <code>Pickroute.exe --restore</code> (or <code>tools/restore.cmd</code> from the repo): every route and firewall rule the app made is removed. CS2's launch options stay until you take them out in Steam or remove Pickroute with Steam closed. To uninstall, use Uninstall in Windows Settings &gt; Installed apps, or Remove Pickroute in Settings &gt; Maintenance: it removes the rules, routes, the Start with Windows task, <code>C:\\ProgramData\\Pickroute</code> and the app, and you pick whether <code>SRT_Dados</code> (settings and accounts) stays.</p>`],
    ],
    faq: [
      ['Can this get me VAC banned?', 'It never modifies cs2.exe and never reads or changes its memory. It can close CS2, for example to switch account. In CS2\'s folder it only adds the Game State Integration file Valve made for apps like this, and takes it out when you remove the app. It changes Windows routing and firewall rules and which Steam account logs in. If you use them, the Configs page copies CS2\'s config files between your accounts and the Profiles page changes your Steam profiles. It also won\'t hide a cheat from VAC or any other anti-cheat, so don\'t use it for that.'],
      ['Is it open source?', 'No. The source is public on GitHub so anyone can read it, but the license is All rights reserved: you can download and run the official releases, not copy, modify or redistribute the code or the exe.'],
      ['Why does my antivirus complain?', 'The exe is not code-signed and it changes firewall rules and runs ADB, which some antivirus engines flag on heuristics alone. Check the attestation and SHA-256 above; if a detection looks wrong, open an issue.'],
    ],
  },
  {
    // a page for "cs2 server picker not working" (the people who already tried a picker). What the app does comes
    // from its own texts (src/Views, the Regions page's warnings and tooltips) and docs/FEATURES.md; nothing here says Valve
    // routes a match a certain way beyond what the app itself tells its users.
    slug: 'cs2-server-picker-not-working',
    title: 'CS2 server picker not working? What to check, in order',
    desc: 'CS2 server picker not working and you still land in blocked regions, or never find a match? Check Windows Firewall, restart CS2, set the max ping.',
    nav: 'Server picker not working',
    blurb: 'What to check when blocked regions still show up.',
    eyebrow: 'CS2 server picker not working',
    h1: 'CS2 server picker not working? What to check, in order',
    lead: "Every CS2 server picker blocks Valve's relays in the regions you don't want with Windows Firewall rules. When you still land in a region you blocked, or the queue never finds a match, something is in the way of those rules. Go through this page in order: the first three checks fix most cases.",
    crop: ['regions', 566, 160, 672, 594, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping, and the ones over the limit blocked for cs2.exe'],
    related: ['cs2-region-picker', 'cs2-server-picker-comparison', 'cs2-ping-test'],
    sections: [
      ['Check these three first', `<ol><li><b>Windows Firewall is on.</b> Block rules only count while Windows Firewall is on for the network you are on (Windows calls it a profile: Domain, Private or Public). Open Windows Security &gt; Firewall &amp; network protection: the profile marked active has to say the firewall is on. Some antivirus suites turn it off and use a firewall of their own; then Windows' rules do nothing. The Regions page of Pickroute reads the firewall's state and says "Windows Firewall is off" when the block is in place but not enforced.</li><li><b>CS2 started after the change.</b> CS2 measures the regions when it starts, so a CS2 that was already open keeps the ones it measured. Close it completely and start it again, between matches.</li><li><b>Max Acceptable Matchmaking Ping.</b> In CS2, Settings &gt; Game. It counts from both sides. Under the ping of the slowest region you left on, CS2 never uses that region, and with few regions left that can mean no match at all. Over the ping CS2 gets to a region you turned off, CS2 can still put you there through a relay you left on (CS2's default is 150). The Regions page gives you the range and warns you when CS2's own setting is outside it: "In CS2, set Max Acceptable Matchmaking Ping between ... and ..."</li></ol>`],
      ['Still in a region you blocked?', `<ul><li><b>The rule is for the wrong exe.</b> A firewall rule covers one program path. If CS2 is in another Steam library or moved to another drive, a rule made for the old path blocks nothing. Pickroute looks for the game's exe in your Steam libraries and makes the rule for the one it finds.</li><li><b>The relay list is old.</b> Valve adds and changes relays. A rule typed in by hand, or a picker that doesn't read the list again, misses the new ones, and the game reaches the region through them. While regions are off, Pickroute reads Valve's list again every hour and rebuilds the rule when it changes.</li><li><b>Something removed the rule.</b> Another tool, a firewall reset or a Windows update can take rules out. Pickroute checks its rule every 30 seconds and puts it back.</li><li><b>A match through a relay you allow.</b> Valve can still send a match to a blocked region through a relay you left on, because then the game never talks to the blocked relays at all. No firewall rule can stop that one. What helps is CS2's Max Acceptable Matchmaking Ping: CS2 rates a blocked region through the relays you left on and leaves it out when that ping is over the limit. The Regions page gives the limit to set.</li></ul>`],
      ['No match, or very long queues', `<ul><li><b>Too few regions left on.</b> Fewer regions means fewer players to match with, and Premier can take longer. Turn a few more on, or use Closest 3 or Ping under X ms instead of Only this region. Pickroute won't let you turn them all off.</li><li><b>Rules from another picker.</b> Two server pickers at once each keep their own rules, and turning regions on in one doesn't remove what the other blocks. Use one. To see what is there, open <code>wf.msc</code> &gt; Outbound Rules and sort by name: Pickroute's rules start with "Pickroute -", and Allow all on the Regions page, or <code>Pickroute.exe --restore</code>, removes them. How the other pickers name their rules and remove them: <a href="../cs2-server-picker-comparison/">CS2 server pickers compared</a>.</li><li><b>Max Acceptable Matchmaking Ping too low.</b> See the first section: it caps every region, the ones you left on too.</li></ul>`],
      ['Check the block yourself', `<ol><li>On the Regions page, under the list: how many regions CS2 can play in, and "Block is on. Only CS2 is affected."</li><li>In <code>wf.msc</code> &gt; Outbound Rules: the rule "Pickroute - CS2 regions turned off" is enabled, its action is Block, its program is the <code>cs2.exe</code> you play with, and its scope lists remote IPs.</li><li>Start CS2 and queue. On the scoreboard (the Tab key) the Ping column shows your ping to the server you got, which should match a region you left on.</li></ol><p>The same checks work for Dota 2 and Deadlock, each with its own rule (<a href="../dota-2-deadlock-region-picker/">Dota 2 and Deadlock region picker</a>).</p>`],
    ],
    faq: [
      ['Why does my CS2 server picker not block anything?', "Most of the time Windows Firewall is off, or another firewall has taken over (some antivirus suites do), so block rules do nothing. Also start CS2 again after a change: it measures the regions when it starts. The Regions page of Pickroute checks Windows Firewall and tells you when the rule isn't enforced."],
      ['Why do I still get matches in a region I blocked?', "Either the game can still reach that region's relays (the firewall is off, the rule is for another cs2.exe, or the relay list is old), or Valve sent the match there through a relay you allowed. A server picker fixes the first kind. For the second, set CS2's Max Acceptable Matchmaking Ping under the ping of your closest blocked region: the Regions page gives the range."],
      ['Do I have to restart CS2 after changing regions?', 'Yes. CS2 measures the regions when it starts, so close it and start it again, between matches, after every change.'],
      ['Why can\'t I find a match after blocking regions?', "Too few regions are left on, or CS2's Max Acceptable Matchmaking Ping is lower than the ping of the regions you left on. Turn more regions on, or raise the max ping in Settings > Game to the number the Regions page shows."],
      ['How do I remove every server picker rule?', "In Pickroute, click Allow all on the Regions page, or run Pickroute.exe --restore. Rules from other pickers have their own names: open wf.msc > Outbound Rules and look for rules that block cs2.exe."],
    ],
  },
  {
    // Dota 2 and Deadlock on the Regions page (the Game box, since the merge 51e6550). The counts are
    // Valve's relay lists for app 570 and app 1422450 as saved in tests/; the rest from src/Core/Network/RegionGames.cs
    // and the page's own texts ("Apply when {0} starts", the rule's name, the tooltips).
    slug: 'dota-2-deadlock-region-picker',
    title: 'Dota 2 and Deadlock region picker (server picker), free',
    desc: 'Free region picker for Dota 2 and Deadlock on Windows: block the matchmaking regions you don\'t want, see the ping of each one and keep presets.',
    nav: 'Dota 2 and Deadlock regions',
    blurb: 'The same region picker for Dota 2 and Deadlock.',
    eyebrow: 'Dota 2 and Deadlock server picker',
    h1: 'Dota 2 and Deadlock region picker: choose where you play',
    lead: "Dota 2 and Deadlock find matches over Valve's relays (Steam Datagram Relay), like CS2. The Regions page of Pickroute has a Game box: pick Dota 2 or Deadlock and you get that game's own regions, with the ping of each one, and the ones you turn off are blocked for that game only.",
    crop: ['regions', 566, 160, 672, 594, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping, and the ones over the limit blocked for the game'],
    related: ['cs2-region-picker', 'cs2-server-picker-not-working', 'deadlock-server-picker'],
    sections: [
      ['How it works for each game', `<ul><li><b>Each game's own list.</b> The regions come from Valve's relay list for that game (<code>GetSDRConfig</code>, app 570 for Dota 2 and app 1422450 for Deadlock), grouped by city and continent. On 19 Nov 2026 the list had 30 regions for Dota 2 and 29 for Deadlock.</li><li><b>One rule per game, for its exe only.</b> Dota 2's turned-off regions are blocked for <code>dota2.exe</code> and Deadlock's for <code>deadlock.exe</code>, on Valve's relay IPs only, with the rules "Pickroute - Dota 2 regions turned off" and "Pickroute - Deadlock regions turned off". Steam, your friends list and your other games are not touched. A server picker whose rule names no program blocks Dota 2 and Deadlock too when you turn off a CS2 region, because the three games use the same relays (<a href="../cs2-server-picker-comparison/">CS2 server pickers compared</a>).</li><li><b>Separate from CS2.</b> Each game keeps its own regions, ping limit and presets. Turning regions off for Dota 2 changes nothing in CS2 or Deadlock.</li><li><b>Found where it is installed.</b> The app looks for the game in your Steam libraries.</li></ul>`],
      ['Things to know', `<ul><li>Change regions between matches. If the game keeps using the previous regions, restart it.</li><li>Leaving too few regions on can make the queue longer.</li><li>Only the game's access to Valve's relays changes. Valve can still send a match to a blocked region through a relay you allow.</li><li>Windows Firewall has to be on. If it's off, the block is in place but not enforced (<a href="../cs2-server-picker-not-working/">what to check when a server picker doesn't work</a>).</li><li>It works with or without the phone, like the CS2 regions.</li></ul>`],
    ],
    howto: { h: 'How to pick your Dota 2 or Deadlock regions, step by step', id: 'pick-your-regions-step-by-step', steps: [
      ['Get the app', 'Download Pickroute.exe and run it. It asks for admin, because firewall rules are a system setting. You don\'t need the phone for Regions.',
        'Download Pickroute.exe and run it. It asks for admin, because firewall rules are a system setting (<a href="../is-it-safe/">what it changes on your PC</a>). You don\'t need the phone for Regions.'],
      ['Pick the game', 'Open Regions and choose Dota 2 or Deadlock in the Game box. The page shows that game\'s regions.'],
      ['Measure the ping', 'Press Refresh: the app reads Valve\'s relay list for the game again and measures the ping to every region.'],
      ['Turn off the regions you don\'t want', 'Untick them one by one, or use a shortcut: Only this region, Closest 3, your continent only or Ping under X ms. Keep at least one region on.'],
      ['Save it as a preset', 'A preset keeps the selection under a name, and Apply when the game starts puts it back each time you launch the game.'],
      ['Undo it', 'Click Allow all with the game picked. Pickroute.exe --restore removes every rule the app made.'],
    ] },
    faq: [
      ['Is there a region picker for Dota 2?', 'Yes. The Regions page of Pickroute has Dota 2 in its Game box: it lists Dota 2\'s matchmaking regions with their ping and blocks the ones you turn off for dota2.exe only. It is free, for Windows 10 and 11.'],
      ['Is there a server picker for Deadlock?', 'Yes. Pick Deadlock in the Game box of the Regions page: Deadlock\'s regions are listed with their ping, and the ones you turn off are blocked for deadlock.exe only.'],
      ['Does blocking Dota 2 regions change CS2?', 'No. Each game has its own rule and its own regions. CS2, Dota 2 and Deadlock can each have different regions off at the same time.'],
      ['Can it get me banned in Dota 2 or Deadlock?', 'It doesn\'t touch the game, its files or its memory: it adds one outbound Windows Firewall rule for the game\'s exe. We can\'t speak for Valve and can\'t promise anything about how they treat it.'],
      ['Do I need the phone for this?', 'No. Regions works with or without the phone, for all three games.'],
    ],
  },
  {
    // Deadlock alone ("deadlock server picker", "deadlock region"): the same Regions page as the guide above, with Deadlock's
    // facts only (src/Core/Network/RegionGames.cs: app 1422450, deadlock.exe, its rule's name; the relay list saved in
    // tests/fixtures/sdr-1422450-valve-2026-11-19.json, 29 regions by city). Nothing on how Deadlock's own matchmaking picks a
    // region: not checked.
    slug: 'deadlock-server-picker',
    title: 'Deadlock server picker: choose your region, free',
    desc: "Free server picker for Deadlock on Windows: see your ping to each of Valve's regions and block the ones you don't want, for deadlock.exe only.",
    nav: 'Deadlock server picker',
    blurb: 'Deadlock regions by ping, blocked for deadlock.exe only.',
    eyebrow: 'Deadlock server picker',
    h1: 'Deadlock server picker: choose the regions you play in',
    lead: "Deadlock finds matches over Valve's relays (Steam Datagram Relay), like CS2 and Dota 2. Pick Deadlock in the Game box of Pickroute's Regions page: you see Deadlock's regions with your ping to each one, and the ones you turn off are blocked for deadlock.exe only. Steam and your other games are not touched.",
    crop: ['regions', 566, 160, 672, 594, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping, and the ones over the limit blocked for the game'],
    related: ['dota-2-deadlock-region-picker', 'cs2-server-picker-not-working', 'cs2-ping-test'],
    sections: [
      ['What it does for Deadlock', `<ul><li><b>Deadlock's own list.</b> The regions come from Valve's relay list for Deadlock (<code>GetSDRConfig</code>, app 1422450), grouped by city and continent. On 19 Nov 2026 the list had 29 regions, in Europe, North and South America, the Middle East, India, Asia and Oceania.</li><li><b>A rule for deadlock.exe only.</b> The regions you turn off are blocked for <code>deadlock.exe</code>, on Valve's relay IPs only, with the rule "Pickroute - Deadlock regions turned off". Steam, your friends list, CS2 and Dota 2 are not touched.</li><li><b>Its own regions and presets.</b> Deadlock keeps its own regions, ping limit and presets, apart from CS2 and Dota 2.</li><li><b>Found where it is installed.</b> The app looks for the game in your Steam libraries.</li></ul>`],
      ['Things to know', `<ul><li>Change regions between matches. If the game keeps using the previous regions, restart it.</li><li>Leaving too few regions on can make the queue longer.</li><li>Only the game's access to Valve's relays changes. Valve can still send a match to a blocked region through a relay you allow.</li><li>Windows Firewall has to be on. If it's off, the block is in place but not enforced (<a href="../cs2-server-picker-not-working/">what to check when a server picker doesn't work</a>).</li><li>A CS2 server picker whose rule names no program blocks Deadlock's relays too, because CS2, Dota 2 and Deadlock use the same relays (<a href="../cs2-server-picker-comparison/">CS2 server pickers compared</a>).</li><li>It works with or without the phone, like the CS2 regions.</li></ul>`],
    ],
    howto: { h: 'How to pick your Deadlock regions, step by step', id: 'pick-your-regions-step-by-step', steps: [
      ['Get the app', 'Download Pickroute.exe and run it. It asks for admin, because firewall rules are a system setting. You don\'t need the phone for Regions.',
        'Download Pickroute.exe and run it. It asks for admin, because firewall rules are a system setting (<a href="../is-it-safe/">what it changes on your PC</a>). You don\'t need the phone for Regions.'],
      ['Pick Deadlock', 'Open Regions and choose Deadlock in the Game box. The page shows Deadlock\'s regions.'],
      ['Measure the ping', 'Press Refresh: the app reads Valve\'s relay list for the game again and measures the ping to every region.'],
      ['Turn off the regions you don\'t want', 'Untick them one by one, or use a shortcut: Only this region, Closest 3, your continent only or Ping under X ms. Keep at least one region on.'],
      ['Save it as a preset', 'A preset keeps the selection under a name, and Apply when the game starts puts it back each time you launch the game.'],
      ['Undo it', 'Click Allow all with the game picked. Pickroute.exe --restore removes every rule the app made.'],
    ] },
    faq: [
      ['What is a Deadlock server picker?', 'A tool that blocks the matchmaking regions you don\'t want, so Deadlock finds matches in the ones you keep. Pickroute does it with one Windows Firewall rule for deadlock.exe only. It is free, for Windows 10 and 11.'],
      ['How do I choose my region in Deadlock?', 'Pick Deadlock in the Game box of the Regions page of Pickroute, turn off the regions you don\'t want and restart Deadlock. Keep at least one region on.'],
      ['Does it change Steam, CS2 or Dota 2?', 'No. The rule names deadlock.exe only. CS2 and Dota 2 have their own regions and their own rules.'],
      ['Can it get me banned in Deadlock?', 'It doesn\'t touch the game, its files or its memory: it adds one outbound Windows Firewall rule for the game\'s exe. We can\'t speak for Valve and can\'t promise anything about how they treat it.'],
      ['Do I need the phone for this?', 'No. Regions works with or without the phone, for all three games.'],
    ],
  },
  {
    // one page with every screenshot of the app, whole, each with a caption that starts with the name, so image
    // search has a page whose title and captions say Pickroute and what people look for. The two main pages first.
    slug: 'screenshots',
    title: 'Pickroute screenshots: CS2 server picker and mobile data',
    desc: "Real screenshots of Pickroute for Windows: CS2 over your phone's mobile data with your home IP hidden, the CS2 server picker and the other pages.",
    nav: 'Screenshots',
    blurb: 'Every page of the app, as it really looks.',
    eyebrow: 'Pickroute screenshots',
    h1: 'Pickroute screenshots: every page of the app',
    lead: "Real screenshots of Pickroute on Windows. Two pages do the main work: Connection plays CS2 community servers over your phone's mobile data with your home IP hidden, and Regions is the server picker for CS2, Dota 2 and Deadlock. Select a screenshot to see it full size.",
    crop: ['connection', 168, 40, 640, 440, 'The Connection page: protection on, the IP servers see, and the route from this PC through the phone to the servers'],
    related: ['cs2-region-picker', 'change-ip-with-phone', 'is-it-safe'],
    gallery: GALLERY,
    sections: [
      ['Connection: community servers over mobile data', `<p>This is where you turn protection on. CS2, Steam and your community servers go through your phone's mobile data, so a server sees the carrier's IP, not your home IP. Banned by IP on a server? Change IP tries to get you another in one click (on an iPhone, Airplane Mode on and off). If the phone drops, the kill switch blocks the game instead of using your home IP.</p>${shotFig('connection')}`],
      ['Regions: the server picker for CS2, Dota 2 and Deadlock', `<p>Every matchmaking region with its ping, on a dial and in a list. Turn off the ones you don't want and the game only finds matches in the rest. It is one Windows Firewall rule for the game's exe, so the block stays when the app is closed. You don't need the phone for this page.</p>${shotFig('regions')}`],
      ['The other pages', `<p>The rest of the app, for the things that come up around a match. Example names on every screenshot.</p><div class="shotgrid">${shotFig('servers')}${shotFig('accounts')}${shotFig('configs')}${shotFig('profiles')}</div>`],
      ['New in 1.2.0', `<p>Three pages for the things around a match: CS2 crosshair codes on every account, a network test that says whether you can play now, and Steam hours in the games you pick.</p><div class="shotgrid">${shotFig('crosshairs')}${shotFig('network-test')}${shotFig('idle')}</div>`],
    ],
    faq: [
      ['Are these real screenshots of Pickroute?', 'Yes. They are taken from the app itself on Windows, with example IPs and account names, and they are taken again when the app changes.'],
      ['What are the two main pages of Pickroute?', "Connection, which plays CS2 community servers over your phone's mobile data with your home IP hidden, and Regions, the server picker for CS2, Dota 2 and Deadlock. You can use either one on its own."],
      ['Is Pickroute free?', 'Yes. It is free for Windows 10 and 11, with no account, and the app is in English, Portuguese, Spanish, Russian, Turkish, German and Polish.'],
    ],
  },
  {
    // The answers to "Did it work with your phone?": only the totals the stats server publishes (site/phones.json, refreshed
    // by node tools/site-phones.mjs --fetch), only models with 3 or more answers. The help for a phone that didn't work
    // says only what docs/FAQ.md, docs/SETUP.md and the other guides say.
    slug: 'phones-that-work',
    title: 'Phones that work with Pickroute',
    desc: 'Does your phone work with Pickroute for CS2 over mobile data? Android and iPhone, by USB or hotspot: how to check it and add your answer to the list.',
    nav: 'Phones that work',
    blurb: 'Check your phone, and add your answer to the list.',
    h1: 'Phones that work with Pickroute',
    lead: "After Phone setup, the app asks once: did it work with your phone? It asks only with usage stats on, and sends Yes or No with the phone's maker and model, Android or iOS, and how the PC was connected. No IP, carrier, IMEI, serial number or phone name is sent. A model is listed once it has 3 or more answers.",
    crop: ['connection', 104, 40, 672, 240, 'The Connection page: the IP servers see, and your home IP hidden under This PC'],
    related: ['change-ip-with-phone', 'cs2-iphone-hotspot', 'cs2-mobile-data'],
    sections: [
      ['The list', phonesHtml(readPhones(site))],
      ['Add your phone', '<ol><li><b>Open Phone setup</b> in the app and connect your phone, by USB cable or its Wi-Fi hotspot.</li><li><b>Keep usage stats on.</b> Without them the app doesn\'t ask (Settings &gt; Send usage stats).</li><li><b>Answer the question.</b> When Phone setup is done, the app asks once: did it work with your phone? Yes or No.</li><li><b>Wait for 3 answers.</b> A model shows up here once it has 3 or more, yours and other players\'.</li></ol>'],
      ["If it didn't work", `<ul><li><b>Windows sees nothing.</b> Most often the cable only charges: use a data cable, ideally the one that came with the phone. Unlock the phone and try another USB port, one on the back of the PC. Phone setup checks every 2 seconds and turns the step green as soon as Windows sees the phone.</li><li><b>USB tethering is off, or the phone's Wi-Fi is on.</b> Turn on USB tethering (Personal Hotspot on an iPhone) and turn off the phone's Wi-Fi, so it shares mobile data and not your home Wi-Fi. If the phone joins a Wi-Fi network, the app blocks your servers and CS2 as soon as it sees it.</li><li><b>The driver.</b> Phone setup has a step for the driver and turns it green when Windows has it. An iPhone needs Apple's driver, which comes with Apple's Devices app. Then the iPhone asks whether to trust this computer: tap Trust.</li><li><b>No data cable?</b> In Phone setup, Use the hotspot opens the Wi-Fi list. When the PC joins a new network, the app asks whether it is the phone's hotspot.</li></ul><p>Step by step: <a href="../change-ip-with-phone/#set-it-up">set up an Android phone</a>, <a href="../cs2-iphone-hotspot/#set-it-up">set up an iPhone</a>, and <a href="../cs2-mobile-data/">what to expect on mobile data</a>. More answers in the <a href="${REPO}/blob/main/docs/FAQ.md#phone-and-connection">FAQ on GitHub</a>.</p>`],
    ],
    faq: [
      ["Why isn't my phone on the list?", 'A model is listed once it has 3 or more answers. Answer the question after Phone setup, with usage stats on, and your answer counts for your model.'],
      ['What does the app send with my answer?', "Yes or No, the phone's maker and model, Android or iOS, and how the PC was connected to it. No IP, carrier, IMEI, serial number or phone name. It asks only with usage stats on."],
      ['Does my phone have to be on the list?', 'No. The list only shows what players have answered so far. Pickroute works with Android phones and iPhones, by USB cable or Wi-Fi hotspot.'],
    ],
  },
  {
    // "cs2 crosshair code not working", "old crosshair code cs2". The dates and formats are the ones src/Core/Steam/CrosshairCodes.cs
    // reads (XhFormat: CSGO- codes of the CS:GO era, of 23 Sep and of 24 Sep 2026; the CS + 44 characters code since 30 Sep 2026),
    // and what the conversion keeps (ToCs2). How CS2's own menu imports a code is not described here: it was not checked.
    slug: 'cs2-crosshair-code-not-working',
    title: 'CS2 crosshair code not working? The 2026 code, fixed',
    desc: 'CS2 changed its crosshair codes in September 2026, so old CSGO- codes and sizes no longer match. How to turn an old code into a new CS code, free.',
    nav: 'Crosshair code not working',
    blurb: 'Old CSGO- codes and the new CS code.',
    eyebrow: 'CS2 crosshair codes',
    h1: 'CS2 crosshair code not working? What changed in 2026, and the fix',
    lead: "In September 2026 CS2 changed how it measures the crosshair and how it writes the share code. A code from a guide, a friend or a pro's settings page can now come out a different size, or not be the code CS2 makes today. The quick fix: paste the old code into Add crosshair on the Crosshairs page of Pickroute, and it gives you today's code. Below: what changed, and how to tell which code you have.",
    crop: ['crosshairs', 104, 40, 680, 460, 'The Crosshairs page: saved crosshairs by name, each drawn with its length, gap, thickness and colour, and its CS2 code'],
    related: ['cs2-crosshair-codes', 'copy-cs2-config', 'cs2-config-file-location'],
    sections: [
      ['What changed in September 2026', `<p>Until late September 2026 a crosshair code looked like <code>CSGO-xxxxx-xxxxx-xxxxx-xxxxx-xxxxx</code>, the same form as in CS:GO, and the sizes were in the old units of <code>cl_crosshairsize</code>, <code>cl_crosshairgap</code> and <code>cl_crosshairthickness</code>. Then CS2 changed it three times in a week:</p><ul><li><b>23 September:</b> length, gap and thickness became whole pixels on a screen of a set height (<code>cl_crosshair_length</code>, <code>cl_crosshair_gap</code>, <code>cl_crosshair_thickness</code> and <code>cl_crosshair_screen_height</code>), and new styles came in, like Dynamic Quad, Static Square and Static Quad. The code still started with CSGO-.</li><li><b>24 September:</b> another CSGO- layout, with an outline that can go all round or only on the top and the left.</li><li><b>30 September:</b> a new code, <code>CS</code> and 44 letters and digits. It also holds the scope dot's size and colour. This is the code CS2 makes today.</li></ul><p>Most crosshair guides and lists were written before that, so the codes they show are CSGO- codes in the old units. The old commands can still be in your config file, but the pixel ones now set the size.</p>`],
      ['Which code do you have?', `<div class="tbl"><table><thead><tr><th scope="col">The code</th><th scope="col">From</th><th scope="col">What to do</th></tr></thead><tbody>
<tr><td><code>CS</code> and 44 characters</td><td>CS2 since 30 Sep 2026</td><td>Nothing: it is today's code.</td></tr>
<tr><td><code>CSGO-</code> made by CS2 on 23 or 24 Sep 2026</td><td>Those two days</td><td>Already in pixels: it turns into today's code exactly (the outline becomes black).</td></tr>
<tr><td><code>CSGO-</code> from before 23 Sep 2026</td><td>CS:GO, and CS2 before the change</td><td>Old units, no pixels: it has to be drawn again at a screen height. Length, gap and thickness come out close; the outline's width and some styles only roughly.</td></tr>
<tr><td><code>CSGO-</code> that isn't a crosshair</td><td>A match share code</td><td>It looks the same but holds a match, not a crosshair.</td></tr>
</tbody></table></div><p>By eye, the three kinds of CSGO- code look the same: the kind is written inside the code. Pickroute reads it and tells you.</p>`],
      ['By hand, without the app', `<p>Valve gives no rule to turn the old units into pixels, so there is no exact way by hand. Open CS2's crosshair settings, set it until it looks like the old one at your resolution, and CS2 then makes today's code for it. To keep the same crosshair on your other accounts, copy that code, or the crosshair part of your config (<a href="../cs2-config-file-location/">where CS2 saves it</a>).</p>`],
      ['Keep it, and put it on every account', `<p>Each Steam account has its own crosshair, so a new code has to go on every account you play on. The Crosshairs page keeps your crosshairs by name and puts one on any of your accounts in one go, with a backup first (<a href="../cs2-crosshair-codes/">keep your CS2 crosshair codes</a>). To copy the whole config, binds and sensitivity too: <a href="../copy-cs2-config/">copy your CS2 settings to another account</a>.</p>`],
    ],
    howto: {
      h: 'Turn an old code into a CS2 code',
      steps: [
        ['Open Crosshairs', 'In Pickroute, open Crosshairs in the CS2 group of the sidebar. It is free, for Windows 10 and 11.'],
        ['Paste the code', 'Press Add crosshair and paste the code, or the whole chat message it came in. The app finds the code, draws the crosshair at once and turns an old CSGO- code into a CS2 one. A code that was cut short, or a match code, is named as such.'],
        ['Use it', 'Copy the new code, copy it as console commands to paste in CS2\'s console, or click the crosshair and use Apply to accounts to put it on your accounts, with a backup first.'],
      ],
    },
    faq: [
      ['Why does my CS2 crosshair code not work anymore?', 'CS2 changed its crosshair code in September 2026. Today\'s code starts with CS and has 44 more characters. A CSGO- code from before 23 September is in the old units, so it can come out a different size; turn it into today\'s code first.'],
      ['How do I convert an old CSGO crosshair code to CS2?', 'Paste it into Add crosshair on the Crosshairs page of Pickroute. It turns it into a CS code, draws it, and copies it or puts it on your accounts. It is free, for Windows 10 and 11.'],
      ['Why is my crosshair a different size after the update?', 'Since 23 September 2026 the crosshair is measured in pixels on a screen of a set height (cl_crosshair_screen_height). The old commands, like cl_crosshairsize, no longer set its size.'],
      ['Is this crosshair code a match code?', 'A match share code and an old crosshair code both look like CSGO- and five groups of five characters. Paste it into Add crosshair: the app says when it is not a crosshair.'],
      ['Does converting a code change my game files?', 'No. Converting only reads the code. Files change only when you use Apply to accounts, and a backup is made first.'],
    ],
  },
  {
    // The Crosshairs page (CHANGELOG [Unreleased] > Added > Crosshairs, src/Views/MainWindow.Crosshairs.cs). Nothing about how
    // Steam Cloud treats a crosshair that Apply writes: not checked.
    slug: 'cs2-crosshair-codes',
    title: 'Convert CS2 crosshair codes and put one on every account',
    desc: "Paste an old CSGO- crosshair code and get today's CS2 code, then put it on all your Steam accounts at once, with a backup first. Free.",
    nav: 'CS2 crosshair codes',
    blurb: 'Convert old codes, put one on every account.',
    eyebrow: 'CS2 crosshairs',
    h1: 'Convert your CS2 crosshair codes and put one on every account',
    lead: "CS2 keeps one crosshair per Steam account, and a share code moves it to one account at a time. The Crosshairs page of Pickroute turns old CSGO- codes into today's CS2 code, keeps the crosshairs you use by name, draws each one, and puts one on all your accounts in one go, with a backup first.",
    crop: ['crosshairs', 104, 40, 680, 460, 'The Crosshairs page: saved crosshairs by name, each drawn with its length, gap, thickness and colour, and its CS2 code'],
    related: ['cs2-crosshair-code-not-working', 'copy-cs2-config', 'steam-account-switcher'],
    sections: [
      ['What the Crosshairs page does', `<ul><li><b>Add crosshair</b> takes a code, or a whole chat message with one in it, and draws the crosshair at once. Old CSGO- codes are turned into today's CS2 code (<a href="../cs2-crosshair-code-not-working/">what changed in September 2026</a>), and a code that was cut short says so.</li><li><b>From an account…</b> saves the crosshair an account uses now, so the one you play with is never lost.</li><li><b>By name.</b> Main, Practice, AWP, a friend's: each one shows its length, gap, thickness and colour, and you can search them.</li><li><b>Copy</b> the code, or the console commands to paste in CS2's console.</li><li><b>Export the list</b> and import it on another PC.</li><li><b>On Configs,</b> an account's … menu saves its crosshair to the list or copies its code.</li></ul>`],
      ['Put one crosshair on all your accounts', `<ol><li>Click a crosshair. Apply to accounts opens.</li><li>It shows which accounts can change, which already have it and which need to open CS2 once first (an account that never opened CS2 has no crosshair settings yet).</li><li>Tick the accounts that get it and press Apply.</li><li>A backup is made before anything changes, and Undo last sync takes it back. If CS2 is open, the accounts change when it closes: CS2 saves its config when it closes and would undo the change.</li></ol>`],
      ['Only the crosshair, or the whole config', `<p>Apply to accounts changes the crosshair and nothing else: binds, sensitivity and video stay as each account has them. To copy the rest too, use the Configs page (<a href="../copy-cs2-config/">copy your CS2 settings to another account</a>). CS2 keeps the crosshair in <code>cs2_user_convars_0_slot0.vcfg</code>, in each account's own cfg folder (<a href="../cs2-config-file-location/">where CS2 saves your config</a>).</p>`],
    ],
    faq: [
      ['Is there a tool that converts old CS2 crosshair codes and puts them on all my accounts?', "Yes. The Crosshairs page of Pickroute turns an old CSGO- code into today's CS2 code, and Apply to accounts puts it on every Steam account you tick, with a backup first. It is free, for Windows 10 and 11."],
      ['How do I use the same crosshair on all my CS2 accounts?', 'On the Crosshairs page of Pickroute, click the crosshair and use Apply to accounts: tick the accounts and press Apply. Each one gets it, with a backup first.'],
      ['Can I import a pro player\'s crosshair code?', 'Yes. Paste the code into Add crosshair. An old CSGO- code is turned into today\'s CS2 code, and the crosshair is drawn so you see it before you use it.'],
      ['Where does CS2 save my crosshair?', 'In cs2_user_convars_0_slot0.vcfg, in each Steam account\'s cfg folder: Steam\\userdata\\(account ID)\\730\\local\\cfg.'],
      ['Why does an account say it needs to open CS2 first?', 'That account has no crosshair settings yet, because CS2 makes them the first time it opens on it. Open CS2 once on that account, then apply.'],
      ['Can I move my crosshair list to another PC?', 'Yes. Export the list writes a file, and Import a list on the other PC adds its crosshairs. The list is kept on your PC.'],
    ],
  },
  {
    // The Network test page (CHANGELOG [Unreleased] > Added > Network test, src/Core/Network/NetworkTest.cs and Diagnosis.cs).
    slug: 'cs2-network-test',
    title: 'CS2 network test: can you play right now?',
    desc: "One button checks the phone, the route, DNS, Steam and Valve's relays in about 3 seconds and says Good, Playable with issues or Broken, and what to fix.",
    nav: 'CS2 network test',
    blurb: 'Can you play now, and what to fix first.',
    eyebrow: 'CS2 network test',
    h1: 'CS2 network test: can you play right now, and what to fix first',
    lead: 'Lag, a match that won\'t connect, Steam acting up: is it your connection, the phone, the regions or Valve? The Network test page of Pickroute checks it all in about 3 seconds and answers first: Good, Playable with issues or Broken, on which connection, and what changed since the last run.',
    crop: ['network-test', 104, 40, 680, 440, 'The Network test page: Playable with issues, what to do first with a button for each, the evidence and the earlier runs'],
    related: ['cs2-failed-to-reach-official-servers', 'cs2-packet-loss-test', 'cs2-ping-test'],
    sections: [
      ['One answer first', `<p>Open Network test in the Network group and press Run test (on Connection, Network test next to the Checks does the same; after that the button says Run again). In about 3 seconds the page says one of three things, with the connection it tested (the phone by USB cable or hotspot, or your home connection):</p><div class="tbl"><table><thead><tr><th scope="col">Answer</th><th scope="col">When</th></tr></thead><tbody>
<tr><td>Good</td><td>Nothing to fix or to watch.</td></tr>
<tr><td>Playable with issues</td><td>Something to fix or to watch, like a far region or slow DNS.</td></tr>
<tr><td>Broken</td><td>Nothing answers, Steam or CS2 matchmaking is down at Valve, or Steam's names don't resolve.</td></tr>
</tbody></table></div><p>Next to it: how many checks ran, and what changed since the run before ("changed since 16:05: DNS slower").</p>`],
      ['What it checks', `<ul><li><b>The phone</b>, when one is set up: ready, on mobile data, and the route the game takes through it.</li><li><b>Protection:</b> Windows Firewall on, the kill switch, and the IP servers see.</li><li><b>Names (DNS):</b> whether Steam's names resolve, and how fast.</li><li><b>Valve's relays:</b> how far the closest region you allow is, and whether a closer one is turned off.</li><li><b>Steam:</b> whether Valve answers, CS2 matchmaking at Valve (with a Steam Web API key) and Steam's drops on this PC in the last 30 minutes.</li><li><b>A VPN app</b> that could take the game's traffic.</li></ul><p>No phone? It tests your home connection, the one CS2 uses then.</p>`],
      ['What to do, in order', `<p>Under the answer, What to do is numbered: what to fix first, then what to watch. Each line has a button to where you fix it: Open Regions for a far region, Phone setup for the phone. A line the test found has a ? that explains it again. The Evidence line lists what is fine, so you can stop looking there.</p>`],
      ['Phone against home, under load', `<p>Lag that comes only when someone downloads is often the ping growing under load. Test under load measures how much the ping grows while the line downloads and uploads, through the phone and at home, and says which holds the ping better. It runs only when you press it, and uses up to 16 MB through the phone and up to 48 MB at home.</p>`],
      ['Your runs stay on your PC', `<p>Earlier runs keeps the last 20, with the answer and what was found, but no IPs and no network or phone names. Remove Pickroute in Settings and <code>--restore</code> delete them. Hide usernames also hides your local IP and the hotspot's name in Show all.</p>`],
    ],
    faq: [
      ['Is my CS2 lag my connection or the server?', 'Run the Network test: it checks your side (phone, DNS, firewall, the regions you allow) and Valve\'s (Steam and CS2 matchmaking). If only Valve is slow, it says a new IP won\'t help.'],
      ['How do I test my connection for CS2?', 'Open Network test in Pickroute and press Run test. In about 3 seconds it says Good, Playable with issues or Broken, with what to fix first. It is free, for Windows 10 and 11.'],
      ['Does the Network test need a phone?', 'No. Without a phone it tests your home connection, the one CS2 uses then.'],
      ['How much data does the test use?', 'A normal run sends only small checks. Test under load uses up to 16 MB through the phone and up to 48 MB at home, and only runs when you press it.'],
    ],
  },
  {
    // "failed to reach any official servers". What the app's Network test reads (Diagnosis.cs: firewall, kill switch, DNS, relays,
    // Steam status) and the fixes it gives (NetworkTest.FixOf). Nothing here says what CS2 does inside beyond reaching Valve's servers.
    slug: 'cs2-failed-to-reach-official-servers',
    title: 'CS2 "failed to reach any official servers": the fix',
    desc: "CS2 says it failed to reach any official servers? Check Valve's status, a server picker's block, the firewall, DNS and your connection, in that order.",
    nav: 'Failed to reach official servers',
    blurb: 'What to check, in order, when CS2 can\'t connect.',
    eyebrow: 'CS2 connection error',
    h1: 'CS2 "failed to reach any official servers": what to check, in order',
    lead: 'This message means CS2 couldn\'t reach Valve\'s servers from your PC. Sometimes Valve is down. More often something on your side is in the way: a server picker\'s block, a firewall rule, DNS or the connection itself. Check them in this order, the quickest first, or run the Network test of Pickroute, which checks them all in about 3 seconds.',
    crop: ['network-test', 104, 40, 680, 440, 'The Network test page: Playable with issues, what to do first with a button for each, the evidence and the earlier runs'],
    related: ['cs2-network-test', 'cs2-server-picker-not-working', 'cs2-packet-loss-test'],
    sections: [
      ['1. Is it Valve?', `<p>When Steam or CS2 matchmaking is down, every player sees it at once, and nothing on your PC fixes it. Wait a few minutes and try again. In Pickroute, the Network test's Steam rows say whether Valve answers and, with a Steam Web API key, whether CS2 matchmaking is up; when it's on Valve's side, the page says a new IP won't help.</p>`],
      ['2. A server picker blocking too much', `<p>A server picker blocks Valve's relays in the regions you turn off. Turn off every region near you, or all of them, and CS2 has nothing left to reach. In Pickroute, open Regions and press Allow all, or leave a few close regions on, then restart CS2. The block stays when the app is closed, so check it even if Pickroute isn't open. Other server pickers' rules stay after you close them too, and two pickers at once each keep their own (<a href="../cs2-server-picker-not-working/">how to find and remove them</a>).</p>`],
      ['3. Windows Firewall and the kill switch', `<ul><li><b>A rule for cs2.exe</b> you don't know about: open <code>wf.msc</code> &gt; Outbound Rules and look for rules that block <code>cs2.exe</code>.</li><li><b>Pickroute's kill switch</b> blocks CS2's game traffic on purpose when protection is on and the phone dropped: plug the phone back in, or turn protection off to play at home. The Connection page says which.</li><li><b>Some antivirus suites</b> put a firewall of their own in front of Windows'. Check its log for <code>cs2.exe</code>.</li></ul>`],
      ['4. DNS', `<p>If Steam's names don't resolve, CS2 can't find Valve's servers. Restart the router, or the phone's mobile data on a hotspot. If it keeps failing, set another DNS (like 1.1.1.1) in Windows' network settings.</p>`],
      ['5. The connection itself', `<ul><li>On Wi-Fi, try a cable, and stop downloads for a moment.</li><li>Turn off a VPN app: it can take the game's traffic somewhere Valve's servers don't answer.</li><li>Restart Steam, then the PC.</li><li>Test packet loss to each region: when every region is weak, the problem is your connection, not the regions (<a href="../cs2-packet-loss-test/">CS2 packet loss test</a>).</li></ul>`],
      ['Let the Network test check it all', `<p>The Network test page of Pickroute checks all of this in about 3 seconds: Valve's side, the regions you allow, Windows Firewall and the kill switch, DNS, a VPN app and the phone. It answers Broken, Playable with issues or Good, and puts what to fix first at the top, with a button to where you fix it (<a href="../cs2-network-test/">how the Network test works</a>).</p>`],
    ],
    faq: [
      ['What does "failed to reach any official servers" mean in CS2?', 'CS2 couldn\'t reach Valve\'s servers from your PC. Either Valve is down, or something on your side blocks the way: a server picker, a firewall rule, DNS or the connection.'],
      ['Can a server picker cause "failed to reach any official servers"?', 'Yes, when it blocks every region CS2 could use. In Pickroute, open Regions and press Allow all, or leave a few close regions on, then restart CS2.'],
      ['Will a new IP or a VPN fix it?', 'Not when Valve is down: then every player is affected and only waiting helps. The Network test says when the problem is on Valve\'s side.'],
      ['I fixed it but CS2 still says it. Why?', 'Restart CS2 after each change: it measures the regions when it starts. If it keeps happening, run the Network test again and fix the first line.'],
    ],
  },
  {
    // The Idle page (CHANGELOG [Unreleased] > Added > Idle; src/Core/Steam/Local/SteamGames.cs: 32 at once, CS2 only while CS2 is
    // closed, 14 days for the refund question; SteamHelper.cs and HelperLauncher.cs: one helper per game, without admin, ended with
    // the app). No word on trading cards or on how Valve treats idling: not the app's to say.
    slug: 'steam-idle-hours',
    title: 'Idle Steam games for hours, no password to any website',
    desc: 'Idle up to 32 Steam games at once on your own PC, and Steam counts the hours while you do something else. No password, no website. Free for Windows.',
    nav: 'Idle Steam hours',
    blurb: 'Steam counts hours, no password asked.',
    eyebrow: 'Steam idler',
    h1: 'Idle Steam games on your own PC, without giving your password to a website',
    lead: 'Idle websites and bots ask for your Steam login so their servers can sign in as you. The Idle page of Pickroute does it on your own PC, through the Steam you already have open: tick games, press Start, and Steam counts hours in them while you do something else. No password is asked.',
    crop: ['idle', 104, 40, 730, 440, 'The Idle page: games running now with their time and Stop, a new game waiting for your OK, and the library to pick from'],
    related: ['steam-account-switcher', 'steam-profile-editor', 'is-it-safe'],
    sections: [
      ['Turn it on', `<p>Idle is hidden when the app is new. Open Settings &gt; Modules and turn on Idle and Achievements: Idle then shows in the Steam group of the sidebar. The page says it once: you use these at your own risk.</p>`],
      ['Idle your games', `<ol><li>Tick games in your library. You can search it, filter it (Installed, Never played) and order it.</li><li>Press Start (the button says how many). Up to 32 games run at once, Steam's own limit.</li><li>Running now shows each game with its time, and Stop. Stop all stops them all.</li></ol><p>Nothing starts by itself, and a game that didn't start, or stopped, says why.</p>`],
      ['How it works', `<p>For each game, the app starts a small helper (its own exe again, without admin rights) that connects to the Steam on your PC as that game. Steam then shows you in that game and counts its hours. No password, no login and no website: it is the Steam you are already signed in to.</p><ul><li>The helpers stop when the app closes, even after a crash, when Steam closes and when Steam switches account.</li><li>The helper never runs as admin. If Windows' UAC is off it can't start, and the page says why and how to turn UAC back on.</li></ul>`],
      ['Refunds and CS2', `<ul><li><b>A game bought less than 14 days ago</b> waits in Needs your OK, because idling can use up the 2 hours of Steam's refund window: Idle anyway or Don't idle.</li><li><b>CS2</b> can idle while CS2 isn't open. When you open CS2, its idle stops and the game counts the hours itself; Running now shows it as counted by CS2 itself.</li></ul>`],
    ],
    faq: [
      ['How do I idle Steam games without giving my password?', 'Use an idler that runs on your own PC through the Steam you have open. On the Idle page of Pickroute, tick the games and press Start: Steam counts hours in them, and no password is asked.'],
      ['How many Steam games can I idle at once?', 'Up to 32, Steam\'s own limit for games running at once.'],
      ['Does idling count hours in CS2?', 'Yes, while CS2 isn\'t open. When you open CS2, the idle stops and the game counts its own hours.'],
      ['Can idling cost me a refund?', 'It can: Steam refunds a game within 14 days and under 2 hours played, and idle hours count. That\'s why a game bought less than 14 days ago waits for your OK.'],
      ['Does it keep idling when the app is closed?', 'No. Every game stops when the app closes, even after a crash.'],
    ],
  },
  {
    // Automations as text (CHANGELOG [Unreleased] > Added > Automations; src/Core/Automation/AutoText.cs reads what the AI wrote,
    // src/Views/MainWindow.AutomationEdit.cs has Text for your AI, Paste automation and Copy as text). What automations react to,
    // what they do and the limits are the guide's own (docs/AUTOMATIONS-FOR-AI.md); keep them in step with it.
    slug: 'cs2-automations-chatgpt',
    title: 'CS2 automations by AI chat: say it, paste it in Pickroute',
    desc: 'Tell any AI chat what CS2 should do, paste its answer into Pickroute, and the app checks every field before it adds the automation.',
    nav: 'Automations with your AI chat',
    blurb: 'Say what you want, paste the answer in the app.',
    eyebrow: 'Automations as text',
    h1: 'CS2 automations with any AI chat: say what you want, paste it into Pickroute',
    lead: "Pickroute's Automations page does things by itself when something happens in CS2: staff joins your server, you get kicked for AFK, the server is full. You don't have to build each one by hand. Give any AI chat the guide on this page, say what you want in your own words, and paste its answer into the app. Pickroute checks it and shows you what it will do before it adds anything.",
    crop: ['servers', 116, 200, 680, 380, 'The Servers page: your community servers with map and players, and the players you flagged as Staff or Friend, where the servers and labels of an automation come from'],
    related: ['cs2-ip-ban', 'steam-idle-hours', 'is-it-safe'],
    sections: [
      ['How it works', `<ol><li>In Pickroute, open Automations and press Text for your AI. It copies the guide below, with the names of your servers, the labels of the players you flagged and your region presets.</li><li>Paste it into your AI chat and say what you want in your own words. For example: "If staff joins my server, go to the next one."</li><li>Copy the AI's whole answer, go back to Automations and press Paste automation. Pickroute shows what the automation will do and adds it only after your yes. It comes in off: turn it on with its switch.</li></ol><p>To change one later, its … menu has Copy as text. Give that to your AI with what to change, and paste the answer back.</p>`],
      ['What an automation can react to', `<ul><li>A player you flagged, such as staff or an admin, joins the server you are on.</li><li>You get kicked: for a ban or a VPN block, for being AFK, or because the server is full.</li><li>The server you are on has few players for a while.</li><li>A map loads on your community server.</li><li>A player you follow, like a friend, shows up on another server of your list.</li><li>The phone's ping stays high.</li><li>CS2 opens, closes or crashes.</li><li>A match starts or ends.</li></ul><p>Conditions narrow it down: the time of day, the days of the week, the Steam account, the map, how many players or free slots the server has, and whether a flagged player is on it. To flag or follow a player, right-click them on the Servers page.</p>`],
      ['What it can do', `<ul><li>Go to the next server of a chain you pick from your Servers list: the first one with enough players and a free slot, or the fullest one.</li><li>Wait for a free slot on a full server, and join as soon as one opens.</li><li>Close CS2 to leave the server, wait until the flagged players are gone, then join again.</li><li>Join the same server again.</li><li>Get a new IP from the phone, and join again with it (with your next account if this one is banned).</li><li>Log Steam in to your next saved account.</li><li>Use one of your region presets, after the match by default.</li><li>Start or stop Idle on your Steam games.</li><li>Warn you, or wait a few minutes.</li></ul><p>Up to 5 steps in each automation, run in order.</p>`],
      ['Why it is safe to paste', `<ul><li>Pickroute checks every field against what it knows: only the triggers, conditions and steps in the guide, with every number inside the editor's limits.</li><li>There is no place for a command, a file path or a web address, and servers come only from your own Servers list.</li><li>It shows what the automation will do and adds it only after your yes. It comes in off, and turning on one that moves you to another server or changes the IP asks you again.</li><li>If anything is wrong, nothing is added. The problems are listed in plain words, with Copy for my AI to paste them back into the chat.</li><li>The app's limits hold for every automation: never on Valve's matchmaking servers, never a new IP or another account in the middle of a match, never protection off, and at most 4 server moves and 3 IP changes in 10 minutes.</li></ul>`],
      ['Things to ask for', `<ul><li>"If an admin joins my server, switch to another server."</li><li>"If I get kicked for being AFK, join again."</li><li>"When the server is full, wait for a slot, otherwise go to another one."</li><li>"I only play Mirage and Inferno: leave other maps."</li><li>"When a friend I follow joins one of my servers, take me there."</li><li>"When I close CS2, idle my games for hours."</li></ul><p>If you ask for something Pickroute can't do, like typing in the chat, aiming or opening a website, the guide tells the AI to say so and offer the closest automation that works.</p>`],
      ['The guide for your AI', `<p>Give your AI this link: <a href="../${AI_GUIDE_TXT}"><code>${BASE}${AI_GUIDE_TXT}</code></a>, or copy the text below. Text for your AI in the app gives the same guide with your servers, labels and presets after it, so the AI doesn't have to guess them. The guide is in English, which every chat AI reads, and you can still talk to the AI in your own language.</p><pre tabindex="0"><code>${esc(AI_GUIDE)}</code></pre>`],
    ],
    faq: [
      ['Does it work with any AI chat?', 'Yes, and with any other AI chat that can read a page of text and answer with a block of JSON, on a free plan too. Pickroute only reads the answer you paste; it never talks to the AI itself.'],
      ['Can a pasted automation do something bad?', 'It can only use the triggers, conditions and steps the editor has, inside the editor\'s limits. There is no place for a command, a file path or a web address, servers come only from your own list, and nothing is added without your yes. It comes in off, and one that moves you or changes your IP asks again when you turn it on.'],
      ['What if the AI makes a mistake?', 'Then nothing is added. Pickroute lists the problems in plain words, and Copy for my AI copies them so you can paste them back into the chat and get a fixed answer.'],
      ['Does it work on Valve matchmaking servers?', 'Not for the server. The server triggers (a flagged player joins, few players, a map loads, a followed player shows up) only work on community servers in your Servers list, and no automation moves you on Valve\'s matchmaking servers. Triggers about CS2 and the phone, like CS2 closing or a high ping, don\'t depend on the server.'],
    ],
  },
  {
    // every guide by group, one line each, so the menu and the footer have one page to point at as the guides grow. Its sections
    // are filled from GROUPS below; nothing in them is typed twice.
    slug: 'guides',
    title: 'All Pickroute guides: CS2, Steam and mobile data',
    desc: 'Every Pickroute guide in one place: the CS2 server picker and network test, CS2 on mobile data, Steam accounts and idling, configs and crosshair codes.',
    nav: 'All guides',
    blurb: 'Every guide, by topic.',
    eyebrow: 'Pickroute guides',
    h1: 'Every Pickroute guide, by topic',
    lead: 'Step-by-step guides for what Pickroute does, grouped by topic. Each one answers one question, with real screenshots of the app.',
    crop: ['regions', 104, 40, 640, 470, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping'],
    related: ['cs2-region-picker', 'change-ip-with-phone', 'is-it-safe'],
    list: true,
    sections: [],
    faq: [
      ['Which guide should I read first?', 'For the CS2 server picker, start with CS2 region picker. To play on your phone\'s mobile data, start with Change IP with your phone. Each guide links to the ones next to it.'],
      ['Are the guides in other languages?', 'Yes. Every guide is also in Brazilian Portuguese, Spanish, Russian, Turkish, German and Polish: pick the language at the top of the page.'],
    ],
  },
];

// Pages written and ready, kept off the site until what they describe can be downloaded: node tools/site-pages.mjs --drafts
// renders them too (for a look in a copy, with --root). To publish one, move it into pages and give it a group.
export const drafts = [
  {
    // The Discord page (CHANGELOG [Unreleased] > Added > Discord). Off the site while DiscordPresence.ApplicationId is empty: the
    // released app can't show "Pickroute" on Discord without it.
    slug: 'cs2-discord',
    title: 'Show CS2 on your Discord profile, written your way',
    desc: 'Show on Discord that you play CS2: your own two lines with the mode, the time and the map, your images and links. Your IP and accounts never go.',
    nav: 'CS2 on Discord',
    blurb: 'Your Discord status for CS2, your way.',
    eyebrow: 'Discord Rich Presence for CS2',
    h1: 'Show CS2 on your Discord profile, written your way',
    lead: 'Discord can show the game you play. The Discord page of Pickroute lets you write what it says for CS2: two lines with the mode, how long you have played and, if you want, the map and the server, with your own images and links. Your IP, carrier, region and Steam accounts never go to Discord.',
    crop: ['connection', 104, 40, 672, 440, 'The Connection page: protection on, the IP servers see, and the route from this PC through the phone to the servers'],
    related: ['copy-cs2-config', 'cs2-crosshair-codes', 'is-it-safe'],
    sections: [
      ['Write your two lines', `<p>Write the two lines yourself and click a marker to add it:</p><ul><li><code>{game}</code>, <code>{mode}</code> (in the menu, Matchmaking or Community server), <code>{time}</code> (how long CS2 has been open) and <code>{protected}</code>.</li><li><code>{map}</code> and <code>{server}</code> stay empty until you turn on Share the map or Share the server's name, and the app asks first. The server is the name from your Servers list, never its IP.</li></ul><p>Pick the large and the small image (the small one can be a shield that follows the protection), Playing or Competing in, whether Discord counts the time, and up to two buttons with your own https links, like your stream or your team. The preview shows it as Discord will.</p>`],
      ['What never goes to Discord', `<p>Your IP, your carrier, your region and your Steam accounts: there is no field for them. An IP or a Steam ID typed in a line or a link is taken out. Nothing talks to Discord until you turn on Show CS2 on Discord, and a backup from someone else brings it back off, so their lines and links never show on your profile without you looking first.</p>`],
      ['Your own name on top', `<p>Discord shows the name of the application above the lines. Advanced takes your own Application ID, from Discord's Developer Portal, for another name instead of Pickroute. Reset to default puts it all back as the app comes.</p>`],
    ],
    faq: [
      ['Can I show what I play in CS2 on Discord?', 'Yes. Turn on Show CS2 on Discord on the Discord page of Pickroute and write the two lines: the mode, the time, and the map and server if you want.'],
      ['Does it show my IP or my server\'s address?', 'No. There is no field for an IP, a carrier, a region or an account, and the server is the name from your list, never its address.'],
      ['Does it need my Discord login?', 'No. It talks to the Discord app on your PC, with no token and no sign-in.'],
    ],
  },
  {
    // winget (tools/winget/): this page goes up only once the package is accepted in microsoft/winget-pkgs. The identifier is the
    // one in tools/winget/; check it before publishing.
    slug: 'install-with-winget',
    title: 'Install Pickroute with winget, in one command',
    desc: 'Install Pickroute from Windows Package Manager with one command: winget install Sepd0x.Pickroute. No admin to install, the same exe as on GitHub.',
    nav: 'Install with winget',
    blurb: 'One command in Windows Terminal.',
    eyebrow: 'Windows Package Manager',
    h1: 'Install Pickroute with winget',
    lead: 'winget, the Windows Package Manager, comes with Windows 10 and 11. One command downloads the same Pickroute.exe as the GitHub release, checks its SHA-256 and puts it on your PC, without asking for admin.',
    crop: ['regions', 104, 40, 640, 470, 'The Regions page: every matchmaking region on a dial and in a list by continent, each with its ping'],
    related: ['is-it-safe', 'change-ip-with-phone', 'cs2-region-picker'],
    sections: [
      ['Install', `<ol><li>Open Windows Terminal (or PowerShell).</li><li>Run <code>winget install --id Sepd0x.Pickroute -e</code>.</li><li>Start Pickroute. It asks for admin when it runs, because routes and firewall rules are system settings. Started from winget's folder, which your user can change, it offers to install itself in <code>C:\\Program Files\\Pickroute</code> in four short steps, as it does from Downloads.</li></ol>`],
      ['Update and remove', `<p>Pickroute updates itself, with a signature check. <code>winget upgrade --id Sepd0x.Pickroute</code> also works. To remove it, use Remove Pickroute in the app's Settings first (it takes out its rules and routes), then <code>winget uninstall --id Sepd0x.Pickroute</code>.</p>`],
      ['The same file as GitHub', `<p>winget downloads the exe from the project's GitHub release and refuses it if its SHA-256 isn't the one in the package. You can check it yourself too (<a href="../is-it-safe/#check-your-download">check your download</a>).</p>`],
    ],
    faq: [
      ['What is the winget command for Pickroute?', 'winget install --id Sepd0x.Pickroute -e'],
      ['Does winget install Pickroute as admin?', 'No. Installing doesn\'t ask for admin; the app asks when you start it, because it changes routes and firewall rules.'],
    ],
  },
];
if (process.argv.includes('--drafts')) pages.push(...drafts);

const bySlug = Object.fromEntries(pages.map((p) => [p.slug, p]));

// The guides in four groups, in this
// order everywhere: the home's list and the footer (below), README.md > Guides, site/llms.txt > Guides and each guide's
// related guides (sorted by it). No address changes. tools/site-seo.test.mjs checks that all five follow it.
export const GROUPS = [
  ['Server picker and network test', ['cs2-region-picker', 'cs2-server-picker-comparison', 'cs2-server-picker-not-working', 'cs2-ping-test', 'cs2-packet-loss-test', 'cs2-network-test', 'cs2-failed-to-reach-official-servers', 'dota-2-deadlock-region-picker', 'deadlock-server-picker']],
  ['Community servers over mobile data', ['change-ip-with-phone', 'cs2-iphone-hotspot', 'cs2-mobile-data', 'hide-ip-cs2', 'cs2-ip-ban', 'phones-that-work']],
  ['Steam accounts', ['steam-account-switcher', 'steam-profile-editor', 'steam-idle-hours']],
  ['CS2 configs and crosshairs', ['copy-cs2-config', 'cs2-config-file-location', 'cs2-crosshair-code-not-working', 'cs2-crosshair-codes']],
  ['The app', ['guides', 'cs2-automations-chatgpt', 'is-it-safe', 'screenshots']],
];
const ORDER = GROUPS.flatMap(([, slugs]) => slugs);
const isDraft = (s) => drafts.some((d) => d.slug === s);
// A group's anchor on the guides page: "Steam accounts" is #steam-accounts.
const groupOf = (s) => GROUPS.find(([, slugs]) => slugs.includes(s))?.[0];
// The guides page: one section per group, one line per guide (its name and its line from the home's list).
for (const p of pages.filter((x) => x.list))
  p.sections = GROUPS.map(([name, slugs]) => [name, `<ul class="glist">${slugs.filter((s) => s !== p.slug).map((s) => `<li><a href="../${s}/"><b>${esc(bySlug[s].nav)}</b></a> ${esc(bySlug[s].blurb)}</li>`).join('')}</ul>`]);
{
  const loose = pages.map((p) => p.slug).filter((s) => !ORDER.includes(s) && !isDraft(s)), gone = ORDER.filter((s) => !bySlug[s]);
  if (loose.length || gone.length) throw new Error(`GROUPS: ${loose.length ? `no group for ${loose.join(', ')}` : ''}${gone.length ? ` no page for ${gone.join(', ')}` : ''}`);
}
for (const p of pages) p.related.sort((a, b) => ORDER.indexOf(a) - ORDER.indexOf(b));
// The home's list and the footer are written by hand (their words are the home's own); the build puts their rows in the
// groups' order, numbers the home's rows 01, 02, ... and gives each group its heading. A new guide needs its row by hand
// first: in the home's list (title, line and data-peek) and in the footer.
{
  const file = join(site, 'index.html');
  let s = readText(file);
  const listRe = /<!--guides-->[\s\S]*?<!--\/guides-->|<ul class="guides">[\s\S]*?<\/ul>/;
  const list = s.match(listRe)?.[0];
  if (!list) throw new Error('site/index.html: the guides list is missing');
  const rows = Object.fromEntries([...list.matchAll(/<li data-peek="[^"]*">[\s\S]*?<\/li>/g)].map((m) => [m[0].match(/<a href="([^"/]+)\/">/)[1], m[0]]));
  const footRe = /<nav aria-labelledby="f2">[\s\S]*?<\/nav>/;
  const foot = s.match(footRe)?.[0];
  if (!foot) throw new Error('site/index.html: the footer\'s Guides list is missing');
  const links = Object.fromEntries([...foot.matchAll(/<li><a href="([^"/]+)\/">([^<]+)<\/a><\/li>/g)].map((m) => [m[1], m[0]]));
  const no = ORDER.filter((g) => !rows[g] || !links[g]);
  if (no.length) throw new Error(`site/index.html: no row for ${no.join(', ')} in the home's list or the footer (add it by hand: its title, its line and its data-peek)`);
  let n = 0;
  const groups = GROUPS.map(([name, slugs], i) => `\n        <div class="gset"><h3 id="gset-${i + 1}">${name}</h3><ul class="guides" aria-labelledby="gset-${i + 1}">${slugs.map((g) => `\n          ${rows[g].replace(/<span class="n">\d+<\/span>/, `<span class="n">${String(++n).padStart(2, '0')}</span>`)}`).join('')}\n        </ul></div>`).join('');
  s = s.replace(listRe, `<!--guides--><div class="gsets">${groups}\n      </div><!--/guides-->`)
    .replace(footRe, `<nav aria-labelledby="f2"><h3 id="f2">Guides</h3><ul class="fgroups">${GROUPS.map(([name, slugs]) => `<li><h4>${name}</h4><ul>${slugs.map((g) => links[g]).join('')}</ul></li>`).join('')}</ul></nav>`);
  put(file, s);
  footer = footerOf(s);
}

// The page's sections, with the how-to (if any) after the first one.
const sectionsOf = (p) => p.howto
  ? [p.sections[0], [p.howto.h, `<ol class="howto">${p.howto.steps.map(([n, t, html], i) => `<li id="step-${i + 1}"><b>${esc(n)}.</b> ${html || esc(t)}</li>`).join('')}</ol>`, p.howto.id], ...p.sections.slice(1)]
  : p.sections;

// Each guide's readout: one number from its page of the app (example values, as on the screenshots) or the release itself.
const SIG = {
  'change-ip-with-phone': ['198.51.100.23', 'IP servers see', 'Example IP, not yours', 'From the Connection page of the app. Example IPs only.'],
  'cs2-mobile-data': ['198.51.100.23', 'IP servers see', 'Example IP, not yours', 'From the Connection page of the app. Example IPs only.'],
  'cs2-iphone-hotspot': ['192.0.2.140', 'IP servers see after Airplane Mode', 'Example IP, not yours', 'Airplane Mode on and off on the iPhone. Example IPs only.'],
  'cs2-ip-ban': ['192.0.2.140', 'New IP after a ban', 'Example IP, new range (was 198.51)', 'From the log of Change IP & rejoin. Example IPs only.'],
  'hide-ip-cs2': ['203.0.•••.•••', 'Your home IP, as the app shows it', 'Masked', "Servers see the carrier's IP; your home IP stays masked in the app too."],
  'is-it-safe': [`${rel.virustotal.flagged}/${rel.virustotal.engines}`, 'VirusTotal engines that flag it', rel.tag, 'The latest release, scanned when it comes out.'],
  'steam-account-switcher': ['8/8', 'Accounts', 'Example', 'From the Accounts page of the app, with example names.'],
  'copy-cs2-config': ['7', 'Settings that differ between two accounts', 'Example', 'From Compare on the Configs page of the app.'],
  'cs2-region-picker': ['8/30', 'Regions CS2 can play in', 'Example', 'From the Regions page of the app.'],
  'cs2-server-picker-comparison': ['1', 'Program the CS2 rule blocks', 'cs2.exe', 'The three other pickers we read write rules that name no program: every program.'],
  'cs2-ping-test': ['38 ms', 'Ping to the closest region', 'Example', 'From the Regions page of the app. Example values only.'],
  'cs2-packet-loss-test': ['0%', 'Packet loss to the closest region', 'Example', 'From Test each region on the Regions page. Example values only.'],
  'cs2-config-file-location': ['4', 'Config files CS2 keeps per account', 'The ones the app copies', 'From the Configs page of the app.'],
  'steam-profile-editor': ['6/8', 'Accounts picked for one template', 'Example', 'From the Profiles page of the app, with example names.'],
  'cs2-server-picker-not-working': ['8/30', 'Regions CS2 can play in', 'Example', 'From the Regions page of the app, with the block on.'],
  'dota-2-deadlock-region-picker': ['3', 'Games on the Regions page', 'CS2, Dota 2, Deadlock', 'Each game with its own regions and its own rule.'],
  'deadlock-server-picker': ['1', 'Program the Deadlock rule blocks', 'deadlock.exe', 'Steam, CS2 and Dota 2 are not touched.'],
  'screenshots': [String(GALLERY.length), 'Pages of the app on this page', 'Real screenshots', 'Taken from the app, with example IPs and names.'],
  'cs2-crosshair-code-not-working': ['CS+44', 'Characters in a CS2 crosshair code', 'Since 30 Sep 2026', 'The code CS2 makes today. Pickroute turns old CSGO- codes into it.'],
  'cs2-crosshair-codes': ['6', 'Crosshairs saved by name', 'Example', 'From the Crosshairs page of the app, with example names.'],
  'cs2-network-test': ['3 s', 'One run of the Network test', 'About', 'Phone, route, DNS, Steam and Valve\'s relays, from the Network test page.'],
  'cs2-failed-to-reach-official-servers': ['5', 'Things to check, in order', 'Quickest first', 'The Network test page of the app checks them all in one run.'],
  'steam-idle-hours': ['32', 'Games Steam counts at once', 'Steam\'s own limit', 'From the Idle page of the app.'],
  'cs2-automations-chatgpt': ['10', 'Automations in one paste, at most', 'Each one checked', 'They come in off, and only after your yes.'],
  'guides': [String(pages.filter((x) => !x.list).length), 'Guides on this site', 'In 7 languages', 'Each one answers one question, with real screenshots of the app.'],
  'cs2-discord': ['0', 'IPs and accounts sent to Discord', 'None', 'There is no field for them on the Discord page of the app.'],
  'install-with-winget': ['1', 'Command to install', 'No admin to install', 'The same Pickroute.exe as the GitHub release.'],
  // a number that doesn't change with the list, so its words keep their translations
  'phones-that-work': ['3', 'Answers a model needs to be listed', 'Yes or No', 'Asked once after Phone setup, only with usage stats on.'],
};

// Each guide's piece of the 3D world (site/assets/guides/src/world.js): the scene, what it shows in words (on screen
// under the picture, and the canvas's text for screen readers), and its replay button. Example values only, as in the README.
const WORLD = {
  'change-ip-with-phone': ['phone', "Only CS2, Steam and your servers take the phone; the browser and Discord stay home. Example IP.", 'Play it again'],
  'cs2-mobile-data': ['phone', "Only CS2, Steam and your servers take the phone; the browser and Discord stay home. Example IP.", 'Play it again'],   // the phone scene of the setup guide
  'cs2-iphone-hotspot': ['iphone', "Airplane Mode on and off on the iPhone, and the server usually sees another carrier IP. Example IPs.", 'Play it again'],
  'cs2-ip-ban': ['ban', "Demo: banned, mobile data off and on (Airplane Mode on an iPhone), back on a new IP with the next account.", 'Play it again'],
  'hide-ip-cs2': ['hide', "Windows Firewall blocks CS2 and your servers at home, so the server only sees the carrier's IP. Example IPs.", 'Play it again'],
  'is-it-safe': ['safe', "Public source, a GitHub Actions build with an attestation, a SHA-256 and a VirusTotal scan for each release.", 'Play it again'],
  'steam-account-switcher': ['accounts', "Example: the account banned on that server is skipped and the next one logs in, with no password typed.", 'Play it again'],
  'copy-cs2-config': ['configs', "Example: binds, crosshair, settings, video and HUD go to another account, with a backup of each change.", 'Play it again'],
  'cs2-region-picker': ['regions', "Example: the regions you turn off go dark, blocked for cs2.exe only; CS2 matches in the ones left on.", 'Play it again'],
  'cs2-server-picker-comparison': ['regions', "Example: the regions you turn off go dark, blocked for cs2.exe only; CS2 matches in the ones left on.", 'Play it again'],
  'cs2-ping-test': ['regions', "Example: each region with its ping; the far ones go dark when you turn them off.", 'Play it again'],
  'cs2-packet-loss-test': ['regions', "Example: each region with its ping; the far ones go dark when you turn them off.", 'Play it again'],
  'cs2-config-file-location': ['configs', "Example: binds, crosshair, settings, video and HUD go to another account, with a backup of each change.", 'Play it again'],
  'steam-profile-editor': ['profiles', "Example: one template goes onto the accounts you pick, one after another, after a preview.", 'Play it again'],
  'cs2-server-picker-not-working': ['regions', "Example: the regions you turn off go dark, blocked for cs2.exe only; CS2 matches in the ones left on.", 'Play it again'],
  'dota-2-deadlock-region-picker': ['regions', "Example: the regions you turn off go dark, blocked for the game's exe only; it matches in the ones left on.", 'Play it again'],
  'deadlock-server-picker': ['regions', "Example: the regions you turn off go dark, blocked for the game's exe only; it matches in the ones left on.", 'Play it again'],
  'screenshots': ['phone', "Only CS2, Steam and your servers take the phone; the browser and Discord stay home. Example IP.", 'Play it again'],
  'phones-that-work': ['phone', "Only CS2, Steam and your servers take the phone; the browser and Discord stay home. Example IP.", 'Play it again'],
  // the new pages take the nearest scene there is; a scene of their own is still to come
  'cs2-crosshair-code-not-working': ['configs', "Example: binds, crosshair, settings, video and HUD go to another account, with a backup of each change.", 'Play it again'],
  'cs2-crosshair-codes': ['configs', "Example: binds, crosshair, settings, video and HUD go to another account, with a backup of each change.", 'Play it again'],
  'cs2-network-test': ['regions', "Example: each region with its ping; the far ones go dark when you turn them off.", 'Play it again'],
  'cs2-failed-to-reach-official-servers': ['regions', "Example: each region with its ping; the far ones go dark when you turn them off.", 'Play it again'],
  // the ban scene: what one automation does (If I'm banned: new IP and rejoin), as an example
  'cs2-automations-chatgpt': ['ban', 'One automation at work, as an example: banned on a server, a new IP from the phone, and back in with the next account.', 'Play it again'],
  'steam-idle-hours': ['accounts', "Example: the account banned on that server is skipped and the next one logs in, with no password typed.", 'Play it again'],
  'guides': ['regions', "Example: the regions you turn off go dark, blocked for cs2.exe only; CS2 matches in the ones left on.", 'Play it again'],
  'cs2-discord': ['phone', "Only CS2, Steam and your servers take the phone; the browser and Discord stay home. Example IP.", 'Play it again'],
  'install-with-winget': ['safe', "Public source, a GitHub Actions build with an attestation, a SHA-256 and a VirusTotal scan for each release.", 'Play it again'],
};

// The caption under the app's own screen in the text: which page of the app it is, and that it is the real one.
const pageName = (n) => (n[0].toUpperCase() + n.slice(1)).replace('-', ' ');
const capOf = (p) => `The ${pageName(p.crop[0])} page of the app, a real screenshot${/accounts|profiles|configs|crosshairs|idle/.test(p.crop[0]) ? ' with example names' : p.crop[0] === 'connection' ? ' with example IPs' : ''}. Select it to see it full size.`;

const CARD = `${BASE}img/social-preview.png?v=${rel.version}`, CARD_ALT = "Pickroute: pick where CS2 plays, on the app's dial of regions by ping";
function render(p, modified) {
  const url = `${BASE}${p.slug}/`;
  // the screenshot under the name that says what it shows (tools/shot-names.mjs), and its alt with the app's name first.
  // It is the guide's link card too (og:image): AI answers showed the site's card cropped to its middle, where the app is
  // not, and took other apps' pictures for ours; the app's own screen reads the same however it is cropped.
  const image = `${BASE}img/${shotFile(p.crop[0])}.png`, imageAlt = shotAlt(p.crop[0], p.crop[5]);
  const ld = {
    '@context': 'https://schema.org',
    '@graph': [
      { '@type': 'WebPage', '@id': `${url}#page`, url, name: p.title, description: p.desc, inLanguage: 'en',
        isPartOf: { '@id': `${BASE}#website` }, about: { '@id': `${BASE}#app` }, author: { '@id': `${BASE}#author` },
        datePublished: firstAdded(`site/${p.slug}/index.html`), dateModified: modified,
        breadcrumb: { '@id': `${url}#crumbs` }, primaryImageOfPage: { '@type': 'ImageObject', url: image, width: 1240, height: 800, caption: imageAlt } },
      // a page written as an article (the comparison, the packet loss test): who wrote it, when, and the programs it names
      ...(p.article ? [{ '@type': 'TechArticle', '@id': `${url}#article`, headline: p.h1, description: p.desc, inLanguage: 'en',
        author: { '@id': `${BASE}#author` }, datePublished: firstAdded(`site/${p.slug}/index.html`), dateModified: modified,
        mainEntityOfPage: { '@id': `${url}#page` }, about: { '@id': `${BASE}#app` },
        ...(p.mentions ? { mentions: p.mentions.map(([name, u]) => ({ '@type': 'SoftwareApplication', name, url: u, operatingSystem: name === 'Server Picker X' ? 'Windows, Linux' : 'Windows', applicationCategory: 'UtilitiesApplication' })) } : {}) }] : []),
      // The author once more here, so the page's own JSON-LD says who wrote it (a search engine doesn't follow an @id to another page).
      { '@type': 'Person', '@id': `${BASE}#author`, name: 'Sepd0x', url: 'https://github.com/Sepd0x' },
      { '@type': 'BreadcrumbList', '@id': `${url}#crumbs`, itemListElement: [
        { '@type': 'ListItem', position: 1, name: 'Pickroute', item: BASE },
        ...(p.list ? [] : [{ '@type': 'ListItem', position: 2, name: 'Guides', item: `${BASE}guides/` }]),
        { '@type': 'ListItem', position: p.list ? 2 : 3, name: p.nav, item: url }] },
      // the guides page: every guide, in the groups' order
      ...(p.list ? [{ '@type': 'ItemList', '@id': `${url}#list`, name: p.h1, numberOfItems: ORDER.length - 1,
        itemListElement: ORDER.filter((s) => s !== p.slug).map((s, i) => ({ '@type': 'ListItem', position: i + 1, name: bySlug[s].nav, url: `${BASE}${s}/` })) }] : []),
      ...(p.howto ? [{ '@type': 'HowTo', '@id': `${url}#howto`, name: p.howto.h, description: p.desc, inLanguage: 'en', image,
        tool: [{ '@type': 'HowToTool', name: 'Pickroute (free, Windows 10 and 11)' }],
        step: p.howto.steps.map(([n, t], i) => ({ '@type': 'HowToStep', position: i + 1, name: n, text: t, url: `${url}#step-${i + 1}` })) }] : []),
      // the screenshots page: every screenshot with its name and caption, so search engines and AIs read them as the app's
      ...(p.gallery ? [{ '@type': 'ImageGallery', '@id': `${url}#gallery`, name: p.title, description: p.desc, inLanguage: 'en', about: { '@id': `${BASE}#app` },
        image: p.gallery.map(([s, cap]) => ({ '@type': 'ImageObject', url: `${BASE}img/${shotFile(s)}.png`, contentUrl: `${BASE}img/${shotFile(s)}.png`, width: 1240, height: 800, name: shotAlt(s, SHOT_ALT[s]), caption: cap })) }] : []),
      ...(p.faq?.length ? [{ '@type': 'FAQPage', '@id': `${url}#faq`, mainEntity: p.faq.map(([q, a]) => ({ '@type': 'Question', name: q, acceptedAnswer: { '@type': 'Answer', text: a } })) }] : []),
    ],
  };
  const sig = SIG[p.slug], world = WORLD[p.slug];
  if (!world) throw new Error(`${p.slug}: no scene in WORLD`);
  if (!sig) throw new Error(`${p.slug}: no readout in SIG`);
  const sections = sectionsOf(p);
  const toc = [...sections.map(([h, , id]) => [id || slug(h), h]),...(p.faq?.length ? [['faq', 'FAQ']] : [])];
  const related = p.related.map((s) => bySlug[s]);
  // The hero shot: the app's screen in a window. On a phone it shows the crop; on a PC it starts at the crop and runs on to
  // the screenshot's right edge, sized so the crop fills ~92% of the column and the rest runs off the screen, never
  // scaled past 1.5x (then it moves right, so it still runs off).
  const [cn, cx, cy, cw, ch, calt] = p.crop;
  const vx = cx, vw = 1239 - vx, pc = (n) => `${(n * 100).toFixed(2)}%`;
  const shotVars = [`--pa:${cw}/${ch}`, `--pw:${pc(1240 / cw)}`, `--px:${pc(-cx / cw)}`, `--py:${pc(-cy / cw)}`,
    `--da:${vw}/${ch}`, `--dw:${pc(1240 / vw)}`, `--dx:${pc(-vx / vw)}`, `--dy:${pc(-cy / vw)}`,
    `--dk:${(vw / (cx + cw - vx) / 0.92).toFixed(3)}`, `--wmax:${Math.round(vw * 1.5)}px`].join(';');
  const page = pageName(cn);
  const shot = `<figure class="gwin" style="${shotVars}"><div class="gwin-bar" aria-hidden="true"><img src="../img/icon.png" alt="" width="16" height="16">Pickroute <i>/</i> <b>${esc(page)}</b></div><a class="gwin-view zoom" href="../img/${shotFile(cn)}.png"><picture><source type="image/webp" srcset="../img/${shotFile(cn)}.webp"><img src="../img/${shotFile(cn)}.png" alt="${esc(imageAlt)}" width="1240" height="800" loading="eager" fetchpriority="high"></picture><span class="vh">, open full size</span></a><figcaption class="gshot-cap">${esc(capOf(p))}</figcaption></figure>`;
  // Steps (every ordered list in the text) become a timeline: each step comes in, and the line to the next one fills.
  const steps = (html) => html.replace(/<ol( class="howto")?>([\s\S]*?)<\/ol>/g, (m, howto, inner) => `<ol class="tl${howto ? ' howto' : ''}">${inner.replace(/<li( |>)/g, '<li class="rv"$1')}</ol>`);
  const getBlock = `${download(url)}
          ${checks}
          <p class="safe">${safe(p.slug === 'is-it-safe')}</p>
          <p class="req">${req}</p>`;
  const arrow = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 12h16"/><path d="m14 6 6 6-6 6"/></svg>';
  return `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${esc(p.title)}</title>
<meta name="description" content="${esc(p.desc)}">
<meta name="robots" content="${isDraft(p.slug) ? 'noindex, follow' : 'index, follow, max-image-preview:large'}">
<link rel="canonical" href="${url}">
<link rel="icon" href="../img/favicon.ico" sizes="32x32"><link rel="icon" href="../img/favicon.svg" type="image/svg+xml"><link rel="apple-touch-icon" href="../img/apple-touch-icon.png">
<meta name="theme-color" content="${themeColor}">
<meta property="og:type" content="article">
<meta property="og:site_name" content="Pickroute">
<meta property="og:locale" content="en_US">
<meta property="og:title" content="${esc(p.title)}">
<meta property="og:description" content="${esc(p.desc)}">
<meta property="og:url" content="${url}">
<meta property="og:image" content="${image}">
<meta property="og:image:width" content="1240">
<meta property="og:image:height" content="800">
<meta property="og:image:alt" content="${esc(imageAlt)}">
<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:image" content="${image}">
<meta name="twitter:image:alt" content="${esc(imageAlt)}">
<link rel="preload" href="../fonts/funnel-sans.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="../fonts/funnel-display.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="../fonts/fragment-mono.woff2" as="font" type="font/woff2" crossorigin>
<script>(function(h){h.classList.add('js');var o=0;try{o=localStorage.getItem('cs2-fx')==='on'}catch(x){}if(!matchMedia('(prefers-reduced-motion: reduce)').matches)h.classList.add('fx');else if(o)h.classList.add('fx','fx-opt')})(document.documentElement)</script>
<script>
/* the loading screen: only with JS and WebGL. It stays until the 3D world has drawn its first frame (worldready: the scene built,
   every shader program made, the screens and the fonts in), on a phone too. On a timer (1.1 s on a phone, 6 s on a PC) it
   used to go before the scenes were there. The line (its own transform: a custom
   property on <html> made every step restyle the whole page) follows the real steps: the page, the fonts, the 3D script's bytes
   as they come in (__ldGet), then the world's own steps (worldprogress). It gives up only when nothing has moved for 12 s (a
   stalled network), after 45 s, when the world fails (no-gl), and it never shows without WebGL; then the poster stays until the
   world comes. While it shows, the wheel, touch and the scroll keys wait, so nothing moves under it. Reduced motion: it does not
   hold the page (input passes, at most 1.2 s), it goes at once with no pause on the full line (there is no fade to wait for;
   that pause was a timer stuck behind the page's first layout on a slow PC, past 2 s) and the still world takes the poster's
   place without a fade.
   The screen is only for the home on a PC. On a touch screen, and on every guide and the 404, there is no screen
   (ldp): the page shows at once over the poster, input is free, the same line fills at the very top, and the live scene
   fades in over the poster when it is ready (on a phone the screen held the page 4 to 9 s).
   Search engine and AI crawlers (__bot) get no world and no loading screen, only the page and its poster: the same
   words. Google's live test failed on every page with the world (it worked on the plain root page and on llms.txt) */
(function(h){var w=window,d=document;w.__bot=/Googlebot|Google-InspectionTool|Storebot-Google|bingbot|BingPreview|YandexBot|YandexRenderResourcesBot|Applebot|DuckDuckBot|Baiduspider|AhrefsBot|GPTBot|OAI-SearchBot|ChatGPT-User|ClaudeBot|Claude-SearchBot|PerplexityBot|Bravebot/i.test(navigator.userAgent||'');
/* the 3D script, read as its bytes come in so the line can follow them (size: its length in bytes, checked by tools/site.test.mjs),
   then run from those bytes. A browser without streams, a failed read or a blocked blob: a plain <script> */
w.__ldGet=function(src,size,ok,ko){if(w.__bot)return ko&&ko();var go=function(u,b){var s=d.createElement('script');s.src=u;s.onload=function(){if(b)URL.revokeObjectURL(u);w.__ldStep&&__ldStep(.5);ok&&ok()};s.onerror=function(){if(b){URL.revokeObjectURL(u);go(src)}else ko&&ko()};(d.body||d.head).appendChild(s)};
if(!(w.fetch&&w.ReadableStream&&w.Blob&&w.URL&&URL.createObjectURL))return go(src);
fetch(src).then(function(r){if(!r.ok||!r.body)throw r.status;var rd=r.body.getReader(),bits=[],n=0,pump=function(){return rd.read().then(function(x){if(x.done)return;bits.push(x.value);n+=x.value.length;w.__ldStep&&__ldStep(.15+.32*Math.min(1,n/size));return pump()})};
return pump().then(function(){go(URL.createObjectURL(new Blob(bits,{type:'text/javascript'})),1)})}).catch(function(){go(src)})};
if(w.__bot)return;try{var c=d.createElement('canvas');if(!(c.getContext('webgl2')||c.getContext('webgl')))return}catch(x){return}
var q=location.pathname.replace(/index[.]html$/,'').split('/').filter(Boolean),lt=matchMedia('(pointer:coarse)').matches||!(q.length===1||q.length===2&&/^(pt-br|es|ru|tr|de|pl)$/.test(q[1]));h.classList.add(lt?'ldp':'ld','ldu');var rm=matchMedia('(prefers-reduced-motion: reduce)').matches&&(function(){try{return localStorage.getItem('cs2-fx')!=='on'}catch(x){return true}})(),t0=performance.now(),seen=t0,p=0,done=false,K={32:1,33:1,34:1,35:1,36:1,37:1,38:1,39:1,40:1},O={capture:true,passive:false},EV=rm||lt?[]:['wheel','touchmove','keydown'],
hold=function(e){if(e.type!=='keydown'||K[e.keyCode]){e.preventDefault();e.stopImmediatePropagation()}},
set=function(v){if(v>p){p=v;seen=performance.now();var e=d.querySelector('.ld-bar b');if(e)e.style.transform='scaleX('+v+')'}},
dog=setInterval(function(){var n=performance.now();if(d.hidden){seen=n;return}if(n-seen>12e3||n-t0>45e3)end()},500),
end=function(e){if(done)return;done=true;clearInterval(dog);if(e&&e.type==='worldready'&&!lt)h.classList.add('ldw');set(1);EV.forEach(function(t){removeEventListener(t,hold,O)});
var go=function(){h.classList.add('ld-out');setTimeout(function(){h.classList.remove('ld','ldp','ld-out')},400)};if(rm)go();else setTimeout(go,Math.max(90,300-(performance.now()-t0)))};
EV.forEach(function(t){addEventListener(t,hold,O)});
w.__ldStep=set;w.__ldEnd=end;set(.08);
d.addEventListener('worldready',end,true);if(rm)setTimeout(end,1200);
d.addEventListener('DOMContentLoaded',function(){set(.12)});
d.addEventListener('worldprogress',function(e){set(.5+.48*(+e.detail||0))},true);
if(d.fonts)d.fonts.ready.then(function(){set(.15)});
new MutationObserver(function(){if(h.classList.contains('no-gl'))end()}).observe(h,{attributes:true,attributeFilter:['class']});
addEventListener('pageshow',function(e){if(e.persisted)end()})})(document.documentElement)
</script>
<script type="application/ld+json">
${JSON.stringify(ld, null, 1)}
</script>
${style}
<link rel="stylesheet" href="../assets/site-menu.css">
<link rel="stylesheet" href="../assets/guide-reading.css">
</head>
<body>
<a class="skip" href="#main">Skip to content</a>
<div class="ld-scr" aria-hidden="true"><div class="ld-in"><span class="ld-name"><img src="../img/icon.png" alt="" width="28" height="28">Pickroute</span><span class="ld-bar"><b></b><i></i></span></div></div>
<header class="top">
  <div class="wrap">
    <a class="brand" href="../"><img src="../img/icon.png" alt="" width="28" height="28"><span>Pickroute</span></a>
    <nav aria-label="Main">
      <details class="site-menu">
        <summary aria-label="Page navigation"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" aria-hidden="true"><path d="M4 7h16M4 12h16M4 17h16"/></svg></summary>
        <div class="menu-links" role="navigation" aria-label="Pickroute">
          <p>Pickroute</p>
          <a href="../">Overview</a><a href="../#how">How it works</a>
          <a href="../#features">The app</a><a href="../is-it-safe/">Is it safe?</a>
          <a href="../#vpn">Phone or VPN</a><a href="../#setup">Setup</a>
          <a href="../#guides">Guides</a><a href="../#faq">FAQ</a>
        </div>
      </details>
      <a class="hide-s" href="../#features">Features</a>
      <a class="hide-s" href="../#how">How it works</a>
      <a class="hide-s" href="../is-it-safe/">Is it safe?</a>
      <a class="hide-s" href="../#guides">Guides</a>
      <a class="btn btn-s btn-ghost" href="${REPO}" title="Star Pickroute on GitHub">${star}<span>Star<span class="hide-s"> on GitHub</span></span></a>
      <a class="btn btn-s get-desk" href="${EXE}">Download</a>
      <button class="btn btn-s get-top" type="button" data-share data-copy="${url}">Send to PC</button>
    </nav>
  </div>
  <span class="prog" aria-hidden="true"></span>
</header>
<main id="main" class="gmain">
  <div class="gstage" data-world="${world[0]}">
  <div class="gw" aria-hidden="true">${existsSync(join(site, 'img', `gp-${p.slug}.webp`)) ? `<img class="gw-poster" src="../img/gp-${p.slug}.webp" alt="" width="780" height="546" decoding="async">` : ''}<canvas class="gw-cv"></canvas></div>
  <div class="wrap ghero">
    <div class="ghero-copy">
      <p class="crumbs"><a href="../">Pickroute</a><i aria-hidden="true">/</i>${p.list ? '' : `<a href="../guides/#${slug(groupOf(p.slug) || '')}">Guides</a><i aria-hidden="true">/</i>`}<span>${esc(p.nav)}</span></p>
      <h1${p.h1.length > 56 ? ' class="long"' : ''}>${esc(p.h1)}</h1>
      <p class="lead">${p.leadHtml || esc(p.lead)}</p>
      <div class="guide-entry"><a class="guide-start" href="#${toc[0][0]}">Read the guide</a><details class="guide-contents"><summary>On this page</summary><nav aria-label="Guide contents"><ol>${toc.map(([id, h]) => `<li><a href="#${id}">${esc(h)}</a></li>`).join('')}</ol></nav></details></div>
      <div class="groom" aria-hidden="true"></div>
      <div class="gw-foot">
        <p class="gw-cap">${esc(world[1])}</p>
        <div class="gw-ctl"><button class="demo gw-pause" type="button" hidden aria-pressed="false" title="Pause motion">Pause motion</button><button class="demo gw-play" type="button" hidden><i><svg viewBox="0 0 10 10" aria-hidden="true"><path d="M2.5 1.5v7l6-3.5z" fill="currentColor"/></svg></i>${esc(world[2])}</button></div>
        <p class="vh" role="status" aria-live="polite"></p>
      </div>
      ${p.list ? '' : `<div class="ro ro-sig">
      <div class="ro-head"><span>${esc(sig[1])}</span><span class="ro-state"><i class="led"></i>${esc(sig[2])}</span></div>
      <p class="ro-num" style="--em:${[...sig[0]].reduce((a, c) => a + (c === '.' || c === ' ' ? .34 : c === '/' ? .44 : .6), 0).toFixed(2)}"><span class="vh">${esc(sig[1])}: ${esc(sig[0].replace("/", " of "))}${/example/i.test(sig[2]) ? ' (example)' : ''}</span><span class="digits" aria-hidden="true">${esc(sig[0])}</span></p>
      <div class="ro-rule" aria-hidden="true"></div>
      <div class="ro-foot"><p>${esc(sig[3])}</p></div>
      </div>`}
    </div>
  </div>
  </div>
  <div class="gline">
  <div class="wrap gl">
    <aside class="rail" aria-label="Download and contents">
      <div class="rail-in">
        <div class="gcard">
          ${getBlock}
        </div>
        <nav class="toc" aria-labelledby="toc-h">
          <h2 id="toc-h">On this page</h2>
          <ul>
            ${toc.map(([id, h]) => `<li><a href="#${id}">${esc(h)}</a></li>`).join('\n            ')}
          </ul>
        </nav>
      </div>
    </aside>
    <nav class="gtoc-m" aria-label="On this page"><p aria-hidden="true">On this page</p><ol>
      ${toc.map(([id, h]) => `<li><a href="#${id}">${esc(h)}</a></li>`).join('\n      ')}
    </ol></nav>
    ${p.list ? '' : `<div class="gshot">${shot}</div>`}
    <article class="gtext${p.wide ? ' wide' : ''}">
${sections.map(([h, html, id], i) => `      <h2 id="${id || slug(h)}">${esc(h)}</h2>
      ${steps(labelTables(html))}${i ? '' : `
      <aside class="gget gcard" aria-label="Download">
          ${getBlock}
      </aside>`}`).join('\n')}
    </article>
${p.faq?.length ? `    <section class="gfaq" aria-labelledby="faq">
      <h2 id="faq">FAQ</h2>
      ${p.faq.map(([q, a, html]) => `<details><summary>${esc(q)}</summary><p>${html || esc(a)}</p></details>`).join('\n      ')}
    </section>` : ''}
    <nav class="gmore" aria-labelledby="more-h">
      <h2 id="more-h">Related guides</h2>
      <ul>
        ${related.map((r, i) => `<li class="rv" style="--i:${i}"><a href="../${r.slug}/"><b>${esc(r.nav)}</b><span>${esc(r.blurb)}</span>${arrow}</a></li>`).join('\n        ')}
      </ul>
      <div class="end">${download(url)}<p class="req">Free · ${req}</p></div>
      <p class="gstar">Useful? A <a href="${REPO}">star on GitHub</a> helps other players find it.</p>
    </nav>
  </div>
  </div>
</main>
${footer}
<script src="../assets/js/footer-fold.js" defer></script>
<script>
(function(){var b='../assets/js/',l=(document.documentElement.classList.contains('fx')?(matchMedia('(pointer: fine)').matches?['gsap.min.js','ScrollTrigger.min.js','lenis.min.js']:[]):[]).concat(['readout.js']);l.forEach(function(f){var s=document.createElement('script');s.src=b+f;s.async=false;document.body.appendChild(s)});
/* the world's script on its own, its bytes counted by the loading screen */
__ldGet('../assets/guides/world.min.js',964648,function(){window.__gw&&window.__gw()},function(){document.documentElement.classList.add('no-gl')})})();
</script>
<script>
(function(){
  var d=document;${shared}/* /shared */
  /* guides: the contents mark the section you are reading (the last heading above the top third of the screen) */
  var tl=[].slice.call(d.querySelectorAll('.toc a')),hs=tl.map(function(a){return d.getElementById(a.getAttribute('href').slice(1))});
  if(tl.length&&'IntersectionObserver' in window&&hs.every(Boolean)){
    var on=-1,mark=function(){var y=innerHeight*.34,k=0;hs.forEach(function(h,i){if(h.getBoundingClientRect().top<y)k=i});if(k!==on){if(on>=0){tl[on].classList.remove('on');tl[on].removeAttribute('aria-current')}tl[k].classList.add('on');tl[k].setAttribute('aria-current','location');on=k}};
    var tio=new IntersectionObserver(mark,{rootMargin:'0px 0px -66% 0px'});
    hs.forEach(function(h){tio.observe(h)});
  }
  /* guides: the line beside the contents fills as you read the text */
  var tu=d.querySelector('.toc ul'),art=d.querySelector('.gtext');
  if(tu&&art){var rq=0,rp=function(){rq=0;var r=art.getBoundingClientRect(),k=(innerHeight*.34-r.top)/Math.max(1,r.height);tu.style.setProperty('--rp',Math.min(1,Math.max(0,k)).toFixed(3))};addEventListener('scroll',function(){if(!rq){rq=1;requestAnimationFrame(rp)}},{passive:true});rp()}
  /* guides: this page's piece of the 3D world, fitted to the free part of the hero (the right side on a PC, its own band on a phone) */
  var stg=d.querySelector('.gstage');
  window.__gw=function(){
    if(!stg||!window.GuideWorld||window.__gwOn)return;
    if(!window.__gwIdle){window.__gwIdle=1;(window.requestIdleCallback||function(f){setTimeout(f,150)})(function(){window.__gw()},{timeout:400});return}
    window.__gwOn=1;
    var gw=stg.querySelector('.gw'),cv=gw.querySelector('canvas'),room=stg.querySelector('.groom'),copy=stg.querySelector('.ghero-copy'),foot=stg.querySelector('.gw-foot'),top=d.querySelector('.top'),
      wide=function(){return innerWidth>=1000},
      place=function(){
        if(wide()){gw.style.removeProperty('--gw-top');gw.style.removeProperty('--gw-h');var sr=stg.getBoundingClientRect(),cr=copy.getBoundingClientRect();gw.style.setProperty('--gw-l',((cr.right-sr.left)/Math.max(1,sr.width)*100).toFixed(1)+'%');return}
        var s=stg.getBoundingClientRect(),r=room.getBoundingClientRect();gw.style.setProperty('--gw-top',(r.top-s.top)+'px');gw.style.setProperty('--gw-h',r.height+'px');
      },
      frame=function(W,H){
        if(!wide())return{box:[14,14,W-14,H-10]};
        var sr=cv.getBoundingClientRect(),cr=copy.getBoundingClientRect(),fr=foot.getBoundingClientRect(),th=top?top.offsetHeight:64;
        return{box:[cr.right-sr.left+24,th+18,W-Math.max(20,(W-cr.right+sr.left)*.04),fr.top-sr.top-14]};
      };
    place();addEventListener('resize',place);
    var fx=d.documentElement.classList.contains('fx'),opt=d.documentElement.classList.contains('fx-opt'),api=null,live=stg.querySelector('[role=status]'),pz=stg.querySelector('.gw-pause'),pl=stg.querySelector('.gw-play'),held=false;
    try{held=localStorage.getItem('cs2-motion')==='paused'}catch(x){}
    var vt=${JSON.stringify(rel.virustotal)};
    try{api=window.GuideWorld.mount(cv,{scene:stg.getAttribute('data-world'),still:!fx,img:'../img/',vt:vt,frame:frame})}catch(x){api=null}
    if(!api){d.documentElement.classList.add('no-gl');return}
    cv.addEventListener('worldready',function(){gw.classList.add('ready')},{once:true});
    // a device that cannot keep up even with the lighter 3D: the world stops; a phone gets the band's poster back, a PC the page without the band
    cv.addEventListener('worldtier',function(e){if(e.detail!=='off')return;gw.classList.remove('ready');if(wide())d.documentElement.classList.add('no-gl');[pz,pl].forEach(function(b){if(b)b.hidden=true})});
    if(held)api.pause();
    if(!api.still)pl.hidden=false;
    pl.addEventListener('click',function(){api.play();if(held){held=false;api.resume();if(pz){pz.setAttribute('aria-pressed','false')}try{localStorage.setItem('cs2-motion','')}catch(x){}}live.textContent='';setTimeout(function(){live.textContent=/*t*/'Playing it again.'},60)});
    if(fx&&pz){pz.hidden=false;pz.setAttribute('aria-pressed',held);pz.addEventListener('click',function(){held=!held;pz.setAttribute('aria-pressed',held);try{localStorage.setItem('cs2-motion',held?'paused':'');if(opt)localStorage.setItem('cs2-fx',held?'':'on')}catch(x){}if(held)api.pause();else api.resume()})}
    // the system asks for less motion: the page starts still and the same button is Play motion (remembered in this browser, then a reload loads the motion)
    else if(pz&&matchMedia('(prefers-reduced-motion: reduce)').matches&&(function(){try{localStorage.getItem('cs2-fx');return true}catch(x){return false}})()){pz.hidden=false;pz.removeAttribute('aria-pressed');pz.classList.add('play');pz.textContent=pz.title=/*t*/'Play motion';pz.addEventListener('click',function(){try{localStorage.setItem('cs2-fx','on');localStorage.setItem('cs2-motion','')}catch(x){return}location.reload()})}
  };
  if(window.GuideWorld)window.__gw();
})();
</script>
<script src="../assets/js/site-navigation.js" defer></script>
</body>
</html>
`;
}

// Each page keeps its date until its content changes: rendered with the old date, an unchanged page comes out the same.
// That date is the page's dateModified and its lastmod in the sitemap, so search engines see a real one.
for (const p of pages) {
  const file = join(site, p.slug, 'index.html');
  mkdirSync(dirname(file), { recursive: true });
  const old = existsSync(file) ? readText(file) : '';
  const was = (old.match(/"dateModified": "(\d{4}-\d\d-\d\d)"/) || [])[1];
  // a new page (no file yet, or no date in it) is rendered with today's date
  // with the hreflang links and the language picker of tools/site-i18n.mjs, so an unchanged page compares equal
  const en = (h) => stamp(h, LANGS[0], { file: `${p.slug}/index.html`, dir: `${p.slug}/`, group: p.slug, url: `${p.slug}/` }, pagesOf(site));
  let html = was ? en(render(p, was)) : null;
  p.modified = html === old ? was : today;
  if (html !== old) html = en(render(p, today));
  put(file, html);
}

// ------------------------------------------------------------ the share page
// site/share/: what a Pickroute share link holds. The app copies links like .../share/#r1.<code> (a regions preset) and
// .../share/#x1.<code> (a crosshair); the code is after "#", which browsers never send, and the page reads it with
// assets/js/share-code.js (the app's own checks, the crosshair drawn). Not a guide: no 3D world and no loading screen (it is
// opened from Discord on phones and must show at once), not in the guides' lists; without a code it is a short page on how
// to share and import, indexed in every language. No visit counter on it, and no script on it sends anything.
const SHARE = {
  slug: 'share',
  title: 'Share a CS2 region preset or crosshair · Pickroute',
  desc: 'Open a Pickroute share link: see the CS2 regions preset or crosshair it holds before you import it. Read in your browser, never sent anywhere.',
  nav: 'Share',
  // the link card: Discord, Reddit and the rest never see the part after "#", so it is the site's card with a title of its own
  card: 'Shared from Pickroute: a CS2 region preset or crosshair',
  cardDesc: 'Open the link to see the regions or the crosshair it holds, then import it in Pickroute, free for Windows.',
};
// the loading screen of every page (the home's own): here there is no world to wait for, so the page's script ends it at once
const LOADING = home.match(/<script>\n\/\* the loading screen:[\s\S]*?<\/script>/)[0];
const SHARE_CSS = `<style>
/* the share page: what a link holds first, then how to share and import, the download on the right (under it on a phone) */
.smain{position:relative;z-index:1;padding-block:clamp(1.5rem,1rem + 2vw,3rem) clamp(3rem,2rem + 4vw,6rem)}
.sh{display:grid;grid-template-columns:minmax(0,1fr) 19rem;column-gap:clamp(2.5rem,1rem + 4vw,7rem);align-items:start}
.sh>*{grid-column:1;min-width:0}
.sh>.sh-get{grid-column:2;grid-row:1/span 5;position:sticky;top:5.5rem}
.sh .crumbs{font:400 .86rem/1.4 var(--sans);color:var(--ink3);margin:0 0 1.5rem;display:flex;flex-wrap:wrap;gap:.2rem .6rem}
.sh .crumbs a{color:var(--ink2);text-decoration:none;display:inline-flex;align-items:center;min-height:24px}
@media (hover:hover){.sh .crumbs a:hover{color:var(--ink)}}
@media (pointer:coarse){.sh .crumbs a{min-height:44px;margin-block:-.7rem}}
.sh .crumbs i{font-style:normal;color:var(--line2)}
.sh h1{font:500 clamp(2.2rem,1rem + 3vw,4.2rem)/1 var(--disp);letter-spacing:-.045em;margin:0 0 1.2rem;max-width:18ch;overflow-wrap:anywhere}
.sh h2{font:500 clamp(1.35rem,1.1rem + .8vw,1.8rem)/1.15 var(--disp);letter-spacing:-.025em;margin:0 0 1rem}
.sh .lead{max-width:56ch}
/* what the link holds: a card with the accent's flat line on top, as the guides' download card */
.sh-got{position:relative;margin:0 0 clamp(2.75rem,2rem + 2.5vw,4.5rem);padding:clamp(1.25rem,.9rem + 1.4vw,2.25rem);border:1px solid var(--line);border-top:2px solid var(--t-accent);border-radius:0 0 16px 16px;background:var(--t-surface)}
.sh-kind{display:flex;flex-wrap:wrap;gap:.25rem .9rem;margin:0 0 .9rem;font:400 .8125rem/1.4 var(--mono);color:var(--ink3)}
.sh-kind span+span::before{content:"";display:inline-block;width:.4rem;height:.4rem;margin:0 .9rem .1rem 0;border-radius:50%;background:var(--accent);vertical-align:middle}
.sh-got h1{font-size:clamp(2rem,1rem + 3vw,3.6rem);max-width:none}
/* how many of the game's regions it allows: the number in the display face, the rest under it, and a bar of the two */
.sh-count{display:flex;flex-wrap:wrap;align-items:baseline;gap:.25rem 1rem;margin:0 0 .75rem}
.sh-count b{font:500 clamp(1.35rem,1.1rem + .9vw,1.9rem)/1.15 var(--disp);letter-spacing:-.02em}
.sh-count span{color:var(--ink3)}
.sh-bar{height:6px;margin:0 0 1.5rem;border-radius:3px;background:linear-gradient(90deg,var(--t-good) calc(var(--on,1)*100%),var(--line2) 0)}
.sh-rule{margin:0 0 1rem;color:var(--ink2)}
.sh-list .gone b{color:var(--ink2)}
.sh-label{margin:0 0 .5rem;font:400 .8125rem/1.4 var(--mono);color:var(--ink3)}
.sh-view .btn{margin-top:.9rem}
/* the regions: a mark and a word each, as the comparison's drawing (the green square of the app's StatusMark for on, the red cross for off) */
.sh-list{list-style:none;margin:0;padding:0;display:grid;grid-template-columns:repeat(auto-fill,minmax(min(100%,13rem),1fr));border-top:1px solid var(--line)}
.sh-list li{display:grid;grid-template-columns:.625rem minmax(0,1fr);column-gap:.75rem;align-items:baseline;padding:.75rem .75rem .75rem 0;border-bottom:1px solid var(--line)}
.sh-list i{position:relative;width:.625rem;height:.625rem;align-self:center}
.sh-list .on i{background:var(--t-good);border-radius:2px}
.sh-list .off i::before,.sh-list .off i::after{content:"";position:absolute;left:50%;top:-.1rem;bottom:-.1rem;width:2px;margin-left:-1px;background:var(--t-bad);transform:rotate(45deg)}
.sh-list .off i::after{transform:rotate(-45deg)}
.sh-list b{font-weight:500;color:var(--ink);overflow-wrap:anywhere}
.sh-list span{grid-column:2;font-size:.875rem;line-height:1.45;color:var(--ink3);overflow-wrap:anywhere}
.sh-list code{font:400 .8125rem/1.4 var(--mono);color:var(--ink3)}
/* the crosshair, drawn as CS2 draws it at 1080p on the app's dark plate, and what it is set to */
.sh-xh{display:grid;grid-template-columns:auto minmax(0,1fr);gap:1.25rem clamp(1.25rem,1rem + 2vw,2.5rem);align-items:start}
.sh-view{margin:0}
.sh-plate{display:grid;place-items:center;width:12rem;height:12rem;border-radius:12px;background:var(--t-side);box-shadow:inset 0 0 0 1px var(--line)}
.sh-plate canvas{display:block;width:11rem;height:11rem}
.sh-view figcaption{max-width:12rem;margin-top:.6rem;font-size:.8125rem;line-height:1.45;color:var(--ink3)}
.sh-facts{display:grid;grid-template-columns:max-content minmax(0,1fr);gap:0 1.25rem;margin:1.5rem 0 0;border-top:1px solid var(--line)}
.sh-facts dt,.sh-facts dd{margin:0;padding:.5rem 0;border-bottom:1px solid var(--line);font-size:.9375rem;line-height:1.4}
.sh-facts dt{color:var(--ink3)}
.sh-facts dd{font-family:var(--mono);font-size:.875rem;color:var(--ink);display:flex;align-items:center;gap:.5rem;flex-wrap:wrap}
.sh-sw{width:1rem;height:1rem;border-radius:3px;box-shadow:inset 0 0 0 1px var(--line2)}
.sh-code{display:flex;flex-wrap:wrap;align-items:center;gap:.6rem 1rem;margin:0}
.sh-code code{flex:1 1 16rem;min-width:0;padding:.8rem .95rem;font-size:.875rem!important;border:1px solid var(--line2);border-radius:8px;background:var(--bg);font:400 .8125rem/1.4 var(--mono);color:var(--ink);overflow-wrap:anywhere;-webkit-user-select:all;user-select:all}
.sh-note{margin:.6rem 0 0;font-size:.875rem;line-height:1.5;color:var(--ink3)}
/* how to open it in the app */
.sh-open{margin-top:clamp(1.75rem,1.4rem + 1.2vw,2.5rem);padding-top:clamp(1.25rem,1rem + 1vw,1.75rem);border-top:1px solid var(--line)}
.sh-acts{display:flex;flex-wrap:wrap;gap:.75rem;margin:0 0 1.25rem}
.sh ol{list-style:none;margin:0;padding:0;counter-reset:s}
.sh ol li{counter-increment:s;position:relative;padding:0 0 .9rem 2.4rem;color:var(--ink2);max-width:62ch}
.sh ol li::before{content:counter(s,decimal-leading-zero);content:counter(s,decimal-leading-zero) / "";position:absolute;left:0;top:.2rem;font:400 .8rem/1.4 var(--mono);color:var(--accent)}
.sh b{font-weight:500;color:var(--ink)}
.sh-bad{display:flex;align-items:center;gap:.75rem;margin:0 0 2.5rem;padding:1rem 1.1rem;border:1px solid color-mix(in srgb,var(--t-bad) 45%,transparent);border-radius:12px;background:color-mix(in srgb,var(--t-bad) 8%,transparent);color:var(--ink)}
.sh-bad::before{content:"";flex:none;width:.625rem;height:.625rem;border-radius:2px;background:var(--t-bad)}
.sh-bad[hidden]{display:none}
/* how to share and import, two lists side by side on a PC */
.sh-how2{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:2rem clamp(1.5rem,1rem + 2vw,3rem);margin-top:clamp(2rem,1.6rem + 1.4vw,3rem)}
.sh-how2>div{padding-top:1.1rem;border-top:1px solid var(--line)}
.sh ul{list-style:none;margin:0;padding:0}
.sh-how2 li{padding:0 0 .9rem;color:var(--ink2)}
.sh-priv{margin:clamp(2rem,1.6rem + 1.4vw,3rem) 0 0;padding-top:1.1rem;border-top:1px solid var(--line);max-width:62ch;font-size:.9375rem;color:var(--ink3)}
.sh-get .rel,.sh-get .safe{margin:.8rem 0 0}
.sh-get .get-desk .btn{width:100%}
.sh-no{margin:0 0 1rem;color:var(--ink2)}
@media (max-width:900px){
  .sh{grid-template-columns:minmax(0,1fr)}
  .sh>.sh-get{grid-column:1;grid-row:auto;position:static;margin-top:2.75rem}
}
@media (max-width:760px){
  .sh h1{font-size:clamp(2rem,1.2rem + 4.2vw,2.5rem);line-height:1.04}
  .sh-got{margin-inline:calc(-.5*var(--gutter));border-radius:0 0 16px 16px}
  .sh-xh{grid-template-columns:minmax(0,1fr)}
  .sh-view{justify-self:center}
  .sh-how2{grid-template-columns:minmax(0,1fr)}
  .sh-acts .btn{flex:1 1 100%}
}
</style>`;
// The page's own words in its script are marked /*t*/ (tools/site-i18n.mjs translates them); every value from the link is put
// on the page as text (textContent), never as HTML.
const SHARE_JS = `(function(d){
  var S=window.ShareCode,got=d.getElementById('got'),bad=d.getElementById('bad'),how=d.getElementById('how-h');
  /* no 3D world here: the loading line at the top ends at once */
  if(window.__ldEnd)__ldEnd();
  if(!S||!got||!bad||!how)return;
  var W={preset:/*t*/'Regions preset',crosshair:/*t*/'Crosshair',keep:/*t*/'Keeps only these regions on:',block:/*t*/'Turns these regions off:',all:/*t*/'Keeps every region on: it turns nothing off.',
    allows:/*t*/'Allows {n} of {m} regions',blocks:/*t*/'Blocks the remaining {k}',unknown:/*t*/"Not in Valve's list for this game",
    continent:/*t*/'Every region on this continent, new ones too',damaged:/*t*/'This link is damaged. Ask for it again.',newer:/*t*/'This code was made by a newer version of Pickroute: update the app.',
    game:/*t*/"This preset is for a game Pickroute doesn't pick regions for.",
    length:/*t*/'Length',gap:/*t*/'Gap',thickness:/*t*/'Thickness',outline:/*t*/'Outline',dot:/*t*/'Center dot',t:/*t*/'T style',color:/*t*/'Color',on:/*t*/'On',off:/*t*/'Off',half:/*t*/'Top and left only'},
    C={'Europe':/*t*/'Europe','North America':/*t*/'North America','South America':/*t*/'South America','Asia':/*t*/'Asia','Middle East':/*t*/'Middle East','Africa':/*t*/'Africa','Oceania':/*t*/'Oceania'},
    title=d.title,cur=null,$=function(id){return d.getElementById(id)};
  var el=function(t,c,x){var e=d.createElement(t);if(c)e.className=c;if(x!=null)e.textContent=x;return e};
  var level=function(t){if(how.tagName===t)return;var h=d.createElement(t);h.id=how.id;h.className=how.className;h.textContent=how.textContent;how.parentNode.replaceChild(h,how);how=h};
  /* the copy buttons copy their data-copy (the site's own copy code above); here it becomes the link or the CS2 code */
  var put=function(b,v){b.setAttribute('data-copy',v)};
  var show=function(){
    var r=S.read(location.hash.slice(1)),name=$('got-name');
    cur=null;
    bad.hidden=r.kind!=='error';bad.textContent=r.kind==='error'?W[r.why]:'';
    if(r.kind!=='preset'&&r.kind!=='crosshair'){got.hidden=true;level('H1');d.title=title;return}
    var link=S.link(r.code);
    put($('got-copy'),link);
    d.querySelectorAll('[data-share]').forEach(function(b){put(b,link)});
    var h=el('h1',null,r.name);h.id='got-name';name.parentNode.replaceChild(h,name);
    d.title=r.name+' · Pickroute';
    var pre=r.kind==='preset';
    $('got-kind').textContent=pre?W.preset:W.crosshair;$('got-game').textContent=pre?r.gameName:'CS2';
    $('got-preset').hidden=!pre;$('got-xh').hidden=pre;$('open-preset').hidden=!pre;$('open-xh').hidden=pre;
    if(pre){
      var n=S.counts(r);
      $('cnt-on').textContent=W.allows.replace('{n}',n.allowed).replace('{m}',n.total);
      $('cnt-off').textContent=W.blocks.replace('{k}',n.blocked);
      $('cnt-bar').style.setProperty('--on',n.total?(n.allowed/n.total).toFixed(3):'1');
      $('got-rule').textContent=r.mode==='keep'?W.keep:r.ids.length?W.block:W.all;
      var ul=$('got-list');ul.textContent='';ul.hidden=!r.ids.length;
      r.ids.forEach(function(id){var g=S.region(id,r.game),li=el('li',r.mode==='keep'?'on':'off');li.appendChild(el('i'));
        if(g.continent){li.appendChild(el('b',null,C[g.continent]||g.continent));li.appendChild(el('span',null,W.continent))}
        else{li.appendChild(el('b',null,g.city||g.id));var s=el('span');if(g.city)s.appendChild(el('code',null,g.id));
          if(g.unknown){li.className+=' gone';s.appendChild(d.createTextNode((g.city?' · ':'')+W.unknown))}
          li.appendChild(s)}
        ul.appendChild(li)});
    }else{
      var c=r.xh;cur=r;$('xh-code').textContent=r.cs2;put($('xh-copy'),r.cs2);
      S.draw($('xh-big'),c,176,6,window.devicePixelRatio||1);
      var dl=$('xh-facts'),row=function(k,v,sw){dl.appendChild(el('dt',null,k));var dd=el('dd',null,sw?null:v);if(sw){var i=el('i','sh-sw');i.style.background='rgb('+c.r+','+c.g+','+c.b+')';dd.appendChild(i);dd.appendChild(d.createTextNode(v))}dl.appendChild(dd)};
      dl.textContent='';
      row(W.length,c.length+' px');row(W.gap,c.gap+' px');row(W.thickness,c.thickness+' px');
      row(W.outline,c.outlineMode===2?W.half:c.outlineMode?W.on:W.off);row(W.dot,c.dot?W.on:W.off);row(W.t,c.t?W.on:W.off);
      row(W.color,c.r+' '+c.g+' '+c.b+' · '+Math.round(c.a/2.55)+'%',1);
    }
    level('H2');got.hidden=false;
  };
  /* Save image: the crosshair as a PNG card, drawn here and saved from memory (a blob), nothing fetched */
  $('xh-save').addEventListener('click',function(){
    if(!cur)return;
    var r=cur,cv=d.createElement('canvas'),cs=getComputedStyle(d.documentElement),v=function(k){return cs.getPropertyValue(k).trim()};
    var go=function(){
      if(!S.drawCard(cv,r.xh,r.name,r.cs2,{bg:v('--t-bg'),side:v('--t-side'),line:v('--t-line-strong'),ink:v('--t-text'),ink3:v('--t-faint'),accent:v('--t-accent'),
        disp:'"Funnel Display","Segoe UI",sans-serif',mono:'"Fragment Mono",Consolas,monospace',label:W.crosshair+' · CS2'}))return;
      if(!cv.toBlob)return;
      cv.toBlob(function(b){if(!b)return;var a=d.createElement('a');a.download=S.fileName(r.name);a.href=URL.createObjectURL(b);d.body.appendChild(a);a.click();a.remove();setTimeout(function(){URL.revokeObjectURL(a.href)},4000)},'image/png');
    };
    if(d.fonts&&d.fonts.load)Promise.all([d.fonts.load('500 64px "Funnel Display"'),d.fonts.load('400 22px "Fragment Mono"')]).then(go,go);else go();
  });
  show();addEventListener('hashchange',show);
})(document);`;

function renderShare(modified) {
  const url = `${BASE}${SHARE.slug}/`;
  const ld = { '@context': 'https://schema.org', '@graph': [
    { '@type': 'WebPage', '@id': `${url}#page`, url, name: SHARE.title, description: SHARE.desc, inLanguage: 'en',
      isPartOf: { '@id': `${BASE}#website` }, about: { '@id': `${BASE}#app` }, datePublished: firstAdded(`site/${SHARE.slug}/index.html`), dateModified: modified,
      breadcrumb: { '@id': `${url}#crumbs` } },
    { '@type': 'BreadcrumbList', '@id': `${url}#crumbs`, itemListElement: [
      { '@type': 'ListItem', position: 1, name: 'Pickroute', item: BASE },
      { '@type': 'ListItem', position: 2, name: SHARE.nav, item: url }] },
  ] };
  return `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${esc(SHARE.title)}</title>
<meta name="description" content="${esc(SHARE.desc)}">
<meta name="robots" content="index, follow, max-image-preview:large">
<meta name="referrer" content="strict-origin-when-cross-origin">
<link rel="canonical" href="${url}">
<link rel="icon" href="../img/favicon.ico" sizes="32x32"><link rel="icon" href="../img/favicon.svg" type="image/svg+xml"><link rel="apple-touch-icon" href="../img/apple-touch-icon.png">
<meta name="theme-color" content="${themeColor}">
<meta property="og:type" content="website">
<meta property="og:site_name" content="Pickroute">
<meta property="og:locale" content="en_US">
<meta property="og:title" content="${esc(SHARE.card)}">
<meta property="og:description" content="${esc(SHARE.cardDesc)}">
<meta property="og:url" content="${url}">
<meta property="og:image" content="${CARD}">
<meta property="og:image:width" content="1280">
<meta property="og:image:height" content="640">
<meta property="og:image:alt" content="${esc(CARD_ALT)}">
<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:title" content="${esc(SHARE.card)}">
<meta name="twitter:description" content="${esc(SHARE.cardDesc)}">
<meta name="twitter:image" content="${CARD}">
<meta name="twitter:image:alt" content="${esc(CARD_ALT)}">
<link rel="preload" href="../fonts/funnel-sans.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="../fonts/funnel-display.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="../fonts/fragment-mono.woff2" as="font" type="font/woff2" crossorigin>
<script>document.documentElement.classList.add('js')</script>
${LOADING}
<script type="application/ld+json">
${JSON.stringify(ld, null, 1)}
</script>
${style}
${SHARE_CSS}
<link rel="stylesheet" href="../assets/site-menu.css">
</head>
<body>
<a class="skip" href="#main">Skip to content</a>
<header class="top">
  <div class="wrap">
    <a class="brand" href="../"><img src="../img/icon.png" alt="" width="28" height="28"><span>Pickroute</span></a>
    <nav aria-label="Main">
      <details class="site-menu">
        <summary aria-label="Page navigation"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" aria-hidden="true"><path d="M4 7h16M4 12h16M4 17h16"/></svg></summary>
        <div class="menu-links" role="navigation" aria-label="Pickroute">
          <p>Pickroute</p>
          <a href="../">Overview</a><a href="../#how">How it works</a>
          <a href="../#features">The app</a><a href="../is-it-safe/">Is it safe?</a>
          <a href="../#vpn">Phone or VPN</a><a href="../#setup">Setup</a>
          <a href="../#guides">Guides</a><a href="../#faq">FAQ</a>
        </div>
      </details>
      <a class="hide-s" href="../#features">Features</a>
      <a class="hide-s" href="../#how">How it works</a>
      <a class="hide-s" href="../is-it-safe/">Is it safe?</a>
      <a class="hide-s" href="../#guides">Guides</a>
      <a class="btn btn-s btn-ghost" href="${REPO}" title="Star Pickroute on GitHub">${star}<span>Star<span class="hide-s"> on GitHub</span></span></a>
      <a class="btn btn-s get-desk" href="${EXE}">Download</a>
    </nav>
  </div>
</header>
<main id="main" class="smain">
  <div class="wrap sh">
    <p class="crumbs"><a href="../">Pickroute</a><i aria-hidden="true">/</i><span>${esc(SHARE.nav)}</span></p>
    <!-- what the link holds: filled in by the script at the end from the part of the address after "#" -->
    <div class="sh-got" id="got" hidden>
      <p class="sh-kind"><span id="got-kind"></span><span id="got-game"></span></p>
      <div id="got-name"></div>
      <div id="got-preset" hidden>
        <p class="sh-count"><b id="cnt-on"></b><span id="cnt-off"></span></p>
        <div class="sh-bar" id="cnt-bar" aria-hidden="true"></div>
        <p class="sh-rule" id="got-rule"></p>
        <ul class="sh-list" id="got-list"></ul>
      </div>
      <div id="got-xh" class="sh-xh" hidden>
        <figure class="sh-view"><div class="sh-plate"><canvas id="xh-big" width="176" height="176" role="img" aria-label="The crosshair, as CS2 draws it"></canvas></div><figcaption>As CS2 draws it on a 1080p screen, enlarged.</figcaption><button class="btn btn-s btn-ghost" type="button" id="xh-save">Save image</button></figure>
        <div>
          <p class="sh-label">CS2 code</p>
          <div class="sh-code"><code id="xh-code"></code><button class="btn" type="button" id="xh-copy" data-copy="">Copy code</button></div>
          <p class="sh-note">This is the code CS2 imports: in CS2, open Settings &gt; Game &gt; Crosshair, press Share or Import and paste it.</p>
          <dl class="sh-facts" id="xh-facts"></dl>
        </div>
      </div>
      <div class="sh-open">
        <h2>Open it in Pickroute</h2>
        <div class="sh-acts"><button class="btn" type="button" id="got-copy" data-copy="">Copy link</button></div>
        <ol id="open-preset">
          <li>In Pickroute, open <b>Regions</b>, then <b>Preset</b>, and press <b>Import preset…</b>. The link you copied is already in the box.</li>
          <li>Press <b>Next</b>: you see what it allows and blocks with today's regions, and what it changes from yours now. You can rename it; <b>Save preset</b> keeps it.</li>
          <li>Nothing changes until you pick it and press <b>Apply preset</b>.</li>
        </ol>
        <ol id="open-xh" hidden>
          <li>In Pickroute, open <b>Crosshairs</b> and press <b>Add crosshair</b>.</li>
          <li>Paste the link in the box: the crosshair is drawn at once. Press <b>Save</b>.</li>
          <li>To use it, open its <b>…</b> menu and pick <b>Apply to accounts…</b>.</li>
        </ol>
      </div>
    </div>
    <p class="sh-bad" id="bad" role="alert" hidden></p>
    <div class="sh-how">
      <h1 id="how-h">Share a CS2 region preset or crosshair</h1>
      <p class="lead">A Pickroute share link carries one regions preset or one crosshair, and nothing else: no account, no IP, nothing of your PC. Open one and this page shows what it holds before you import it.</p>
      <div class="sh-how2">
        <div>
          <h2>Share yours</h2>
          <ul>
            <li><b>A regions preset:</b> on <b>Regions</b>, open <b>Preset</b>, pick the preset and press <b>Copy share link</b>.</li>
            <li><b>A crosshair:</b> on <b>Crosshairs</b>, open the crosshair's <b>…</b> menu and pick <b>Copy share link</b>.</li>
            <li>Paste it in Discord or anywhere else: the message has the name and the link.</li>
          </ul>
        </div>
        <div>
          <h2>Import one</h2>
          <ul>
            <li><b>A regions preset:</b> copy the link or the whole message, then on <b>Regions</b> open <b>Preset</b> and press <b>Import preset…</b>. You see what it does before it is saved.</li>
            <li><b>A crosshair:</b> on <b>Crosshairs</b>, press <b>Add crosshair</b> and paste the link.</li>
            <li>Nothing is applied by itself: a preset waits for <b>Apply preset</b>, a crosshair for <b>Apply to accounts…</b>.</li>
          </ul>
        </div>
      </div>
      <p class="sh-priv">The code is the part of the link after the #. Your browser reads it on this page and never sends it to a server, this site's included. The site's visit counter only learns that this page was opened, never what it showed.</p>
    </div>
    <aside class="sh-get gcard" aria-label="Download">
      <p class="sh-no">No Pickroute yet? It's free, for Windows 10 and 11.</p>
      ${download(url)}
      ${checks}
      <p class="req">${req}</p>
    </aside>
  </div>
</main>
${footer}
<script src="../assets/js/footer-fold.js" defer></script>
<script src="../assets/js/site-navigation.js" defer></script>
<script src="../assets/js/share-code.js"></script>
<script>
(function(){
  var d=document;${shared}/* /shared */
})();
</script>
<script>
${SHARE_JS}
</script>
</body>
</html>
`;
}
// the share page keeps its date until its content changes, as the guides
{
  const file = join(site, SHARE.slug, 'index.html');
  mkdirSync(dirname(file), { recursive: true });
  const old = existsSync(file) ? readText(file) : '';
  const was = (old.match(/"dateModified": "(\d{4}-\d\d-\d\d)"/) || [])[1];
  const en = (h) => stamp(h, LANGS[0], { file: `${SHARE.slug}/index.html`, dir: `${SHARE.slug}/`, group: SHARE.slug, url: `${SHARE.slug}/` }, pagesOf(site));
  let html = was ? en(renderShare(was)) : null;
  SHARE.modified = html === old ? was : today;
  if (html !== old) html = en(renderShare(today));
  put(file, html);
}

// Sitemap: the home page with its screenshots, then every guide page with the screenshot it shows. The home page's date is
// its last change in git (today while it has changes that aren't committed yet). The images go by the names that say what
// they show (tools/shot-names.mjs): image search had none of ours.
const shots = ['connection', 'servers', 'accounts', 'regions', 'configs', 'profiles'];
const imageTag = (s) => `    <image:image><image:loc>${BASE}img/${shotFile(s)}.png</image:loc></image:image>`;
const sitemap = `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:image="http://www.google.com/schemas/sitemap-image/1.1">
  <url>
    <loc>${BASE}</loc>
    <lastmod>${lastChanged('site/index.html')}</lastmod>
${shots.map(imageTag).join('\n')}
  </url>
${pages.map((p) => `  <url>
    <loc>${BASE}${p.slug}/</loc>
    <lastmod>${p.modified}</lastmod>
${p.gallery ? p.gallery.map(([s]) => imageTag(s)).join('\n') : imageTag(p.crop[0])}
  </url>`).join('\n')}
  <url>
    <loc>${BASE}${SHARE.slug}/</loc>
    <lastmod>${SHARE.modified}</lastmod>
  </url>
</urlset>
`;
// the sitemap as it was, with the translated pages' dates, for tools/site-i18n.mjs to keep the ones that did not change
const sitemapBefore = existsSync(join(site, 'sitemap.xml')) ? readText(join(site, 'sitemap.xml')) : '';
put(join(site, 'sitemap.xml'), sitemap);
// the same pages in the other languages, and the sitemap again with them (tools/site-i18n.mjs)
const langs = writeLanguages({ site, before: sitemapBefore });
if (langs.report.missing.length) console.log(`site-i18n: ${new Set(langs.report.missing.map((m) => m.key)).size} texts have no translation yet (node tools/site-i18n.mjs --todo <folder>)`);
const long = pages.filter((p) => p.title.length > 60 || p.desc.length > 155).map((p) => p.slug);
console.log(`${pages.length} pages and sitemap.xml written (titles ${pages.map((p) => p.title.length).join(' ')}; descriptions ${pages.map((p) => p.desc.length).join(' ')})${long.length ? `; too long: ${long.join(', ')}` : ''}`);
