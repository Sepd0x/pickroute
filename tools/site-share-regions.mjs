// The city names of the share page (site/share/): a regions preset's ids are the app's region ids, a city and its country
// ("frankfurt-germany", src/Core/Network/Regions.cs: Describe and Slug), and the page shows the city. The names come from
// Valve's relay lists for CS2, Dota 2 and Deadlock (GetSDRConfig), read here once and written into site/assets/js/share-code.js
// between its /* regions */ marks, so the browser never asks Valve. Each game's list is grouped as the app groups it (one row per
// city), so the page can say how many of a game's regions a preset allows.
//   node tools/site-share-regions.mjs               reads the three lists from Valve and writes the names
//   node tools/site-share-regions.mjs --from <dir>  reads <dir>/730.json, 570.json and 1422450.json instead
//   node tools/site-share-regions.mjs --check       changes nothing; fails when the names in the file aren't the lists' (with --from)
import { readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const FILE = join(ROOT, 'site', 'assets', 'js', 'share-code.js');
const APPS = [730, 570, 1422450];
const arg = (n) => { const i = process.argv.indexOf(n); return i > 0 ? process.argv[i + 1] : null; };

// ------------------------------------------------------------ Regions.Describe and Slug, as the app has them
const US_STATES = new Set(['alabama', 'alaska', 'arizona', 'arkansas', 'california', 'colorado', 'connecticut', 'delaware', 'florida', 'georgia', 'hawaii', 'idaho',
  'illinois', 'indiana', 'iowa', 'kansas', 'kentucky', 'louisiana', 'maine', 'maryland', 'massachusetts', 'michigan', 'minnesota',
  'mississippi', 'missouri', 'montana', 'nebraska', 'nevada', 'new hampshire', 'new jersey', 'new mexico', 'new york', 'north carolina',
  'north dakota', 'ohio', 'oklahoma', 'oregon', 'pennsylvania', 'rhode island', 'south carolina', 'south dakota', 'tennessee', 'texas',
  'utah', 'vermont', 'virginia', 'washington', 'west virginia', 'wisconsin', 'wyoming']);
const COUNTRY_NAMES = { england: 'United Kingdom', scotland: 'United Kingdom', wales: 'United Kingdom', uae: 'United Arab Emirates' };
const CITY_NAMES = { 'tokyo koto city': 'Tokyo' };
const PROVIDERS = ['Alibaba Cloud ', 'Tencent ', 'Datapacket ', 'Hetzner '];

/** "Datapacket Frankfurt (Germany)" is Frankfurt, Germany; "Atlanta (Georgia)" is Atlanta, United States. */
export function describe(desc, lon) {
  desc = desc.trim();
  for (const pre of PROVIDERS) if (desc.toLowerCase().startsWith(pre.toLowerCase())) desc = desc.slice(pre.length);
  let inside = null;
  const open = desc.indexOf(' (');
  if (open > 0 && desc.endsWith(')')) { inside = desc.slice(open + 2, -1).trim(); desc = desc.slice(0, open); }
  const dash = desc.indexOf(' - ');
  if (dash > 0) desc = desc.slice(0, dash);   // "Stockholm - Kista", "Chengdu - Mobile"
  const city = CITY_NAMES[desc.trim().toLowerCase()] ?? desc.trim();
  if (inside == null) return { city, country: city };   // Hong Kong, Singapore, Guam
  if (US_STATES.has(inside.toLowerCase()) && lon < -30) return { city, country: 'United States' };
  return { city, country: COUNTRY_NAMES[inside.toLowerCase()] ?? inside };
}
/** The app's region id: lowercase, every character that isn't a letter or a digit a "-", none at either end. */
export const slug = (s) => [...s.toLowerCase()].map((c) => (/[\p{L}\p{Nd}]/u.test(c) ? c : '-')).join('').replace(/^-+|-+$/g, '');

// Regions.ContinentOrder, ContinentOf and Continent
export const CONTINENTS = ['Europe', 'North America', 'South America', 'Asia', 'Middle East', 'Africa', 'Oceania'];
const CONTINENT_OF = {
  netherlands: 'Europe', germany: 'Europe', finland: 'Europe', 'united kingdom': 'Europe', spain: 'Europe', france: 'Europe', sweden: 'Europe',
  austria: 'Europe', poland: 'Europe', italy: 'Europe', portugal: 'Europe', turkey: 'Europe', russia: 'Europe', norway: 'Europe', denmark: 'Europe',
  romania: 'Europe', 'united states': 'North America', canada: 'North America', mexico: 'North America', argentina: 'South America',
  brazil: 'South America', peru: 'South America', chile: 'South America', colombia: 'South America', china: 'Asia', 'hong kong': 'Asia',
  'south korea': 'Asia', singapore: 'Asia', japan: 'Asia', india: 'Asia', 'united arab emirates': 'Middle East', 'saudi arabia': 'Middle East',
  bahrain: 'Middle East', israel: 'Middle East', 'south africa': 'Africa', australia: 'Oceania', guam: 'Oceania', 'new zealand': 'Oceania',
};
export function continent(country, lon, lat) {
  const c = CONTINENT_OF[(country || '').toLowerCase()];
  if (c) return c;
  if (lon < -30) return lat > 12 ? 'North America' : 'South America';
  if (lat < -10 && lon > 110) return 'Oceania';
  if (lon < 60 && lat > 36) return 'Europe';
  if (lon < 60 && lat < 12) return 'Africa';
  if (lon < 60) return 'Middle East';
  return 'Asia';
}

/** Each game's regions as the app groups them (Regions.Parse and Group): pops with an IPv4 relay, one row per city and country,
 *  as [id, city, continent index], sorted by id. */
export function regionsOf(list) {
  const pops = (list.response || list).pops || {}, out = new Map();
  for (const p of Object.values(pops)) {
    if (!p || !Array.isArray(p.relays) || !p.relays.some((r) => r && /^\d{1,3}(\.\d{1,3}){3}$/.test(r.ipv4 || ''))) continue;
    const [lon, lat] = Array.isArray(p.geo) && p.geo.length === 2 ? p.geo.map(Number) : [0, 0];
    const { city, country } = describe(typeof p.desc === 'string' ? p.desc : '', lon);
    const id = slug(`${city}-${country}`);
    if (!out.has(id)) out.set(id, [id, city, CONTINENTS.indexOf(continent(country, lon, lat))]);
  }
  return [...out.values()].sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0));
}

const block = (map) => `/* regions: tools/site-share-regions.mjs */\n  var REGIONS = ${JSON.stringify(map).replace(/[\u007f-\uffff]/g, (c) => `\\u${c.charCodeAt(0).toString(16).padStart(4, '0')}`)};\n  /* /regions */`;
const MARKS = /\/\* regions: tools\/site-share-regions\.mjs \*\/[\s\S]*?\/\* \/regions \*\//;

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const from = arg('--from');
  const lists = {};
  for (const app of APPS) {
    if (from) lists[app] = JSON.parse(readFileSync(join(from, `${app}.json`), 'utf8'));
    else {
      const r = await fetch(`https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=${app}`);
      if (!r.ok) throw new Error(`GetSDRConfig ${app}: HTTP ${r.status}`);
      lists[app] = await r.json();
    }
  }
  const map = Object.fromEntries(APPS.map((app) => [app, regionsOf(lists[app])])), src = readFileSync(FILE, 'utf8').replace(/\r\n/g, '\n');
  if (!MARKS.test(src)) throw new Error('site/assets/js/share-code.js: the /* regions */ marks are missing');
  const next = src.replace(MARKS, block(map));
  if (process.argv.includes('--check')) {
    if (next !== src) { console.error('site/assets/js/share-code.js: the region names are not the lists\' (node tools/site-share-regions.mjs)'); process.exit(1); }
  } else if (next !== src) writeFileSync(FILE, next);
  console.log(APPS.map((app) => `${app}: ${map[app].length} regions`).join(', '));
}
