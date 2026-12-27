// The "Phones that work" guide (site/phones-that-work/): the phone models players say work, from the totals the stats
// server publishes at /v1/phones. The app asks "Did it work with your phone?" once, after Phone setup, and only with usage
// stats on. Only models with `min` (3) or more answers are listed. Nothing here makes up a phone or a number: the page shows
// what site/phones.json holds, and with no reports it says so.
//   node tools/site-phones.mjs            checks site/phones.json and builds the site (tools/site-pages.mjs, every language)
//   node tools/site-phones.mjs --fetch    downloads /v1/phones first, keeps only what passes the checks, writes
//                                          site/phones.json, then the same
// --root <folder> works on a copy of the repo, as in tools/site-pages.mjs.
// The page's words never change with the data (the numbers, the names and the date sit in <samp>, which tools/site-i18n.mjs
// leaves whole), so the translations in tools/i18n/ hold with any list, an empty one too.
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { join, dirname, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { spawnSync } from 'node:child_process';

export const PHONES_URL = 'https://stats.cs2ipchanger.workers.dev/v1/phones';
export const MIN = 3;
export const EMPTY = Object.freeze({ v: 1, min: MIN, updated: null, phones: [], total: { yes: 0, no: 0 } });
// how the PC was connected to the phone, in the order of the table's columns
export const LINKS = [['usb', 'USB tethering'], ['hotspot', 'Wi-Fi hotspot'], ['iphone_usb', 'iPhone USB']];
const OS = { android: 'Android', ios: 'iOS' };
// which connections each system can have (USB tethering is Android's cable, iPhone USB the iPhone's)
const LINKS_OF = { android: ['usb', 'hotspot'], ios: ['hotspot', 'iphone_usb'] };

// A maker or a model: letters and digits first, then only letters, digits, spaces and . _ + ( ) -; nothing that could be markup.
const NAME = /^[A-Za-z0-9](?:[A-Za-z0-9 ._+()-]{0,58}[A-Za-z0-9.+)])?$/;
// And never an address: a dot followed by letters (evil.gg), www or http. The answers come with no ID, so the list is checked here too.
const NOT_A_NAME = /\.[A-Za-z]{2,}|\bwww\b|\bhttps?\b/i;
const safeName = (s) => typeof s === 'string' && NAME.test(s) && !/ {2}/.test(s) && !NOT_A_NAME.test(s);
const count = (n) => Number.isSafeInteger(n) && n >= 0;
const isDay = (s) => typeof s === 'string' && /^20\d\d-(0[1-9]|1[0-2])-(0[1-9]|[12]\d|3[01])$/.test(s) && new Date(`${s}T00:00:00Z`).toISOString().startsWith(s);

/** The snapshot as the page may use it: anything that isn't the expected shape is dropped, never guessed. */
export function clean(raw) {
  if (!raw || typeof raw !== 'object' || Array.isArray(raw) || raw.v !== 1) throw new Error('phones: not a v1 snapshot ({ "v": 1, ... })');
  const min = Number.isSafeInteger(raw.min) && raw.min >= MIN && raw.min <= 1000 ? raw.min : MIN;
  const seen = new Set(), phones = [];
  for (const p of Array.isArray(raw.phones) ? raw.phones.slice(0, 2000) : []) {
    if (!p || typeof p !== 'object' || Array.isArray(p)) continue;
    const { brand, model, os, yes, no } = p;
    if (!safeName(brand) || !safeName(model) || !Object.hasOwn(OS, os) || !count(yes) || !count(no)) continue;
    if (os === 'ios' && model !== 'iPhone') continue;
    if (yes + no < min) continue;
    const key = `${os}|${brand.toLowerCase()}|${model.toLowerCase()}`;
    if (seen.has(key)) continue;
    seen.add(key);
    const links = {};
    const raws = p.links && typeof p.links === 'object' && !Array.isArray(p.links) ? p.links : {};
    for (const k of LINKS_OF[os]) {
      const l = Object.hasOwn(raws, k) ? raws[k] : null;
      if (l && typeof l === 'object' && count(l.yes) && count(l.no) && l.yes + l.no > 0 && l.yes <= yes && l.no <= no) links[k] = { yes: l.yes, no: l.no };
    }
    phones.push({ brand, model, os, yes, no, links });
  }
  // the most answers first, then by name
  phones.sort((a, b) => (b.yes + b.no) - (a.yes + a.no) || b.yes - a.yes || `${a.brand} ${a.model}`.localeCompare(`${b.brand} ${b.model}`, 'en'));
  const t = raw.total && typeof raw.total === 'object' ? raw.total : {};
  const sum = phones.reduce((s, p) => ({ yes: s.yes + p.yes, no: s.no + p.no }), { yes: 0, no: 0 });
  const total = count(t.yes) && count(t.no) && t.yes >= sum.yes && t.no >= sum.no ? { yes: t.yes, no: t.no } : sum;
  return { v: 1, min, updated: isDay(raw.updated) ? raw.updated : null, phones, total };
}

/** site/phones.json, checked; the empty snapshot when there is no file. */
export function readPhones(site) {
  const file = join(site, 'phones.json');
  return existsSync(file) ? clean(JSON.parse(readFileSync(file, 'utf8'))) : clean(EMPTY);
}

// the same escaping as the guides (tools/site-pages.mjs), so a word in the table head and in the key below is one text
const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
// "samsung" as Android reports it reads as Samsung; a name with capitals (OnePlus, iPhone) stays as it is
const maker = (b) => (b === b.toLowerCase() ? b[0].toUpperCase() + b.slice(1) : b);
const linkCell = (l) => (l ? `<samp>${l.yes}</samp> / <samp>${l.no}</samp>` : '<samp>–</samp>');

/** The list's section: how many models, the table (only with models), and what each column means. */
export function phonesHtml(d) {
  const n = d.phones.length;
  const head = ['Phone', 'System', 'Worked', "Didn't work", ...LINKS.map(([, h]) => h)];
  const table = n ? `<div class="tbl phones"><table><thead><tr>${head.map((h) => `<th scope="col">${esc(h)}</th>`).join('')}</tr></thead><tbody>
${d.phones.map((p) => `<tr><th scope="row"><samp>${esc(maker(p.brand))} ${esc(p.model)}</samp></th><td><samp>${OS[p.os]}</samp></td><td><samp>${p.yes}</samp></td><td><samp>${p.no}</samp></td>${LINKS.map(([k]) => `<td>${linkCell(p.links[k])}</td>`).join('')}</tr>`).join('\n')}
</tbody></table></div>` : '';
  return `<div class="ph-count${n ? '' : ' ph-none'}"><p>Phone models with ${d.min} or more answers: <samp>${n}</samp>. Last updated: <samp>${d.updated ? esc(d.updated) : '–'}</samp>.</p>${n ? '' : '<p>No model has enough answers yet. Yours can be the first.</p>'}<p>Not on the list? <a href="#add-your-phone">Add your phone</a>.</p></div>${table}
<dl class="ph-key">
<dt>Phone</dt><dd>The maker and the model, as the phone reports them. Every iPhone is counted as one model, iPhone.</dd>
<dt>System</dt><dd>Android or iOS.</dd>
<dt>Worked</dt><dd>How many answered Yes.</dd>
<dt>Didn't work</dt><dd>How many answered No.</dd>
<dt>USB tethering</dt><dd>Yes / No, with an Android phone on a USB cable.</dd>
<dt>Wi-Fi hotspot</dt><dd>Yes / No, with the PC on the phone's Wi-Fi hotspot.</dd>
<dt>iPhone USB</dt><dd>Yes / No, with an iPhone on a USB cable and Personal Hotspot on.</dd>
</dl>`;
}

/** /v1/phones, read and checked (no browser, one request). */
export async function fetchPhones(url = PHONES_URL) {
  const r = await fetch(url, { headers: { accept: 'application/json' } });
  if (!r.ok) throw new Error(`${url}: HTTP ${r.status}`);
  const body = await r.text();
  if (body.length > 2_000_000) throw new Error(`${url}: the answer is too big`);
  return clean(JSON.parse(body));
}

if (import.meta.url === pathToFileURL(process.argv[1] || '').href) {
  const arg = (name) => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : null; };
  const repo = join(dirname(fileURLToPath(import.meta.url)), '..');
  const root = resolve(arg('--root') || process.env.SITE_ROOT || repo);
  const file = join(root, 'site', 'phones.json');
  let d;
  if (process.argv.includes('--fetch')) {
    const before = new Set(readPhones(join(root, 'site')).phones.map((p) => `${p.os}|${p.brand}|${p.model}`));
    d = await fetchPhones();
    // The answers have no ID: anyone can send a name. The models that weren't in the file are listed, to be read before the site is published
    const fresh = d.phones.filter((p) => !before.has(`${p.os}|${p.brand}|${p.model}`));
    if (fresh.length) console.log(`New on the list, read them before publishing (${fresh.length}):\n` + fresh.map((p) => `  ${p.brand} ${p.model} (${p.os}): ${p.yes} yes, ${p.no} no`).join('\n'));
    writeFileSync(file, JSON.stringify(d, null, 1) + '\n');
  } else d = readPhones(join(root, 'site'));
  console.log(`site/phones.json: ${d.phones.length} models with ${d.min} or more answers, updated ${d.updated || 'never'}`);
  const r = spawnSync(process.execPath, [join(repo, 'tools', 'site-pages.mjs'), '--root', root], { stdio: 'inherit' });
  process.exit(r.status ?? 1);
}
