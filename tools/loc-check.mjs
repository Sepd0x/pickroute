// A machine check of the app's translations (src/Lang/<code>.json), the things a reviewer misses:
//   placeholders    {0}, {1}, {server}... not the same set as the English
//   spaces          a leading or trailing space or line break that the English has and the translation lost, or the other way
//   ellipsis        "…" at the end of the English and not of the translation, or the other way
//   same as English a text of words left in English (the key itself), unless it is a name or a term kept on purpose (KEEP)
//   english words   two or more common English words inside a translated text (a half-translated sentence)
//   page in English a page or button name left in English inside a sentence while the language has its own name for it
//   node tools/loc-check.mjs            every language, a list per language, exit 1 when anything is found
//   node tools/loc-check.mjs es ru      only those
import { readFileSync, readdirSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = fileURLToPath(new URL('../', import.meta.url));
const LANG = join(ROOT, 'src/Lang');

/** Texts that stay as in English in every language: names of products, devices, settings of CS2, places and samples. */
export const KEEP = new Set([
  'Counter-Strike 2', 'Ctrl+Shift+F10', 'Ctrl+Shift+F9', 'FidelityFX Super Resolution', 'NVIDIA Reflex', 'Raw input', 'Viewmodel FOV', 'HUD, audio',
  'HUD/radar/audio', 'Hong Kong', 'Apple Mobile Device', 'Apple Mobile Device Ethernet', 'Apple Mobile Device USB Composite Device', "Ana's iPhone",
  'CSGO-xxxxx-xxxxx-…', 'Pickroute: problem',
]);

/** Names the app shows as a page or a button and that sentences quote: in a sentence they take the language's own name. */
export const NAMES = ['Connection', 'Servers', 'Regions', 'Accounts', 'Profiles', 'Configs', 'Crosshairs', 'Achievements', 'Network test', 'Steam cleanup',
  'Settings', 'Phone setup', 'Change IP', 'Next account', 'Turn on protection', 'Turn off protection', 'Allow all', 'Quick actions', 'Page settings'];

/** Common English words that never belong in a translated sentence (whole words, case-insensitive). */
const ENGLISH = ['the', 'and', 'your', 'you', 'with', 'this', 'that', 'from', 'when', 'what', 'which', 'there', 'their', "isn't", "doesn't", "don't",
  "can't", "couldn't", "won't", "it's", 'phone', 'account', 'accounts', 'turn', 'click', 'press', 'again', 'first', 'only', 'still', 'already', 'until',
  'here', 'now', 'every', 'none', 'some', 'shows', 'opens', 'keeps'];
const englishRe = new RegExp(`(?<![\\p{L}'])(${ENGLISH.join('|')})(?![\\p{L}'])`, 'giu');

const ph = (s) => (s.match(/\{[^{}\s]+\}/g) || []).sort().join(',');
const lead = (s) => /^\s/.test(s), trail = (s) => /\s$/.test(s);
const words = (s) => s.match(/\p{L}{3,}/gu) || [];
// a whole word, not the start of a compound ("Regions-Preset")
const has = (text, name) => new RegExp(`(?<![\\p{L}])${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?![\\p{L}-])`, 'u').test(text);
// keys the key extractor took from code by mistake (never shown): left alone
const noise = (k) => /\r|\n\s*\/\/\/|Regex/.test(k);

/** Every problem in one language's table: [{ kind, key, value }]. */
export function check(code, table = JSON.parse(readFileSync(join(LANG, `${code}.json`), 'utf8'))) {
  const out = [];
  const add = (kind, key, extra) => out.push({ kind, key, value: table[key], ...(extra ? { extra } : {}) });
  for (const [k, v] of Object.entries(table)) {
    if (typeof v !== 'string') { add('not text', k); continue; }
    if (noise(k)) continue;
    if (ph(k) !== ph(v)) add('placeholders', k);
    if (lead(k) !== lead(v) || trail(k) !== trail(v)) add('spaces', k);
    if (k.endsWith('…') !== v.endsWith('…')) add('ellipsis', k);
    if (v === k) {
      if (!KEEP.has(k) && words(k).length >= 2) add('same as English', k);
      continue;
    }
    const bare = v.replace(/\{[^{}]*\}/g, ' ').replace(/"[^"]*"|“[^”]*”|„[^“”]*[“”]|'[^']*'/g, ' ');
    const hits = new Set([...bare.matchAll(englishRe)].map((m) => m[1].toLowerCase()));
    if (hits.size >= 2) add('english words', k, [...hits].join(' '));
    for (const n of NAMES) {
      const own = table[n];
      // not when the English is the own name with an ending (German "eines Servers" next to the page Server)
      if (own && own !== n && k !== n && !n.startsWith(own) && has(k, n) && has(bare, n) && !has(own, n)) add('page in English', k, n);
    }
  }
  return out;
}

export const languages = () => readdirSync(LANG).filter((f) => f.endsWith('.json') && f !== 'countries.json').map((f) => f.slice(0, -5));

if (process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url))) {
  const codes = process.argv.slice(2).length ? process.argv.slice(2) : languages();
  let total = 0;
  for (const code of codes) {
    const found = check(code);
    total += found.length;
    console.log(`${code}: ${found.length}`);
    for (const f of found) console.log(`  ${f.kind}${f.extra ? ` (${f.extra})` : ''}: ${JSON.stringify(f.key)} => ${JSON.stringify(f.value)}`);
  }
  process.exit(total ? 1 : 0);
}
