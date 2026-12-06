// The watch on the release GitHub marks Latest, from the dashboard Worker's cron (every 10 minutes, dashboard.js scheduled).
// Someone who could write to the repository could mark a release of their own as Latest, or swap the exe on one. Installed copies
// would refuse it (their update needs the signature), but a person who opens GitHub's release page could take it. So the cron
// checks the Latest release the way the app checks an update (src/Core/Updater.cs SignedByProject):
//   - it has Pickroute.exe, Pickroute.exe.sha256 and Pickroute.exe.sha256.sig;
//   - the hash in the .sha256 is GitHub's own digest of Pickroute.exe (GitHub works it out when the file is uploaded);
//   - the .sig is the project's signature (ECDSA P-256, SHA-256, DER in base64) of "CS2IPChanger <version>\n" + the .sha256,
//     checked with the public key only: the private key never leaves the maintainer's PC, and nothing here can sign.
// When it doesn't hold, the dashboard shows a red band at the top (/api/release-check, dashboard/v5). The answer is kept in one
// row of release_watch, and the files are only downloaded again when the release or one of its three files changes.

// The public half of the release key: the same text as src/Core/UpdateKey.cs (test/release-watch.test.mjs checks it)
export const RELEASE_KEY = 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEGVDBUmOYb99HSTc1SZ7HxbGL+shYoH+D+eWTwW0JZ/7PfNRsMX5/65Vb/W9NDigFoaZmjhnnTriQcf9ZnjYK1A==';
// AppIds.SignedName: the name inside the signed message (the old name, kept so every copy checks the same message)
export const SIGNED_NAME = 'CS2IPChanger';
export const EXE = 'Pickroute.exe';
export const RELEASE_WATCH_DDL = 'CREATE TABLE IF NOT EXISTS release_watch (id INTEGER PRIMARY KEY CHECK (id = 1), fp TEXT NOT NULL, ok INTEGER NOT NULL, tag TEXT, why TEXT, at INTEGER NOT NULL) WITHOUT ROWID';
// The .sha256 and .sig are a line each; anything bigger is not ours (the app stops at 4 KB too)
const SMALL = 4096;
const TAG = /^v\d{1,6}\.\d{1,6}\.\d{1,6}(-[0-9A-Za-z.-]{1,30})?$/;

const b64 = (s) => Uint8Array.from(atob(String(s).trim()), (c) => c.charCodeAt(0));

/** A DER ECDSA signature (SEQUENCE of two INTEGERs, what .NET writes with Rfc3279DerSequence) as the 64 raw bytes WebCrypto takes; null if it isn't one. */
export function derToRaw(der) {
  const d = der instanceof Uint8Array ? der : new Uint8Array(der);
  let i = 0;
  if (d[i++] !== 0x30) return null;
  let len = d[i++];
  if (len & 0x80) { const n = len & 0x7f; if (n !== 1) return null; len = d[i++]; }
  if (i + len !== d.length) return null;
  const out = new Uint8Array(64);
  for (let k = 0; k < 2; k++) {
    if (d[i++] !== 0x02) return null;
    let n = d[i++];
    if (n < 1 || n > 33 || i + n > d.length) return null;
    let v = d.subarray(i, i + n);
    i += n;
    while (v.length > 32 && v[0] === 0) v = v.subarray(1);
    if (v.length > 32) return null;
    out.set(v, k * 32 + 32 - v.length);
  }
  return i === d.length ? out : null;
}

/** What the key signs (Updater.SignedMessage): "CS2IPChanger <version>\n" followed by the .sha256 file as it is. */
export function signedMessage(tag, shaBytes) {
  const v = String(tag).trim().replace(/^v/i, '').split('+')[0];
  const head = new TextEncoder().encode(`${SIGNED_NAME} ${v}\n`);
  const out = new Uint8Array(head.length + shaBytes.length);
  out.set(head); out.set(shaBytes, head.length);
  return out;
}

/** True when sigText (base64 DER) is the project's signature of the .sha256 for that tag. */
export async function signedByProject(tag, shaBytes, sigText, key = RELEASE_KEY) {
  let raw;
  try { raw = derToRaw(b64(sigText)); } catch { return false; }
  if (!raw) return false;
  try {
    const k = await crypto.subtle.importKey('spki', b64(key), { name: 'ECDSA', namedCurve: 'P-256' }, false, ['verify']);
    return await crypto.subtle.verify({ name: 'ECDSA', hash: 'SHA-256' }, k, raw, signedMessage(tag, shaBytes));
  } catch { return false; }
}

/** The three files of a release from GitHub's answer, by name, or null for each that isn't there. */
const filesOf = (r) => Object.fromEntries([EXE, `${EXE}.sha256`, `${EXE}.sha256.sig`].map((n) => [n, (Array.isArray(r?.assets) ? r.assets : []).find((a) => a && a.name === n) || null]));
/** What a change of the release or of its files changes: its id, tag, and each file's id, size, date and digest. */
export function fingerprint(r) {
  const f = filesOf(r);
  return [r?.id, r?.tag_name, ...Object.values(f).map((a) => (a ? `${a.id}:${a.size}:${a.updated_at}:${a.digest || ''}` : '-'))].join('|');
}

/**
 * Checks one Latest release (GitHub's /releases/latest answer). { ok, why } once the files were read, why a code the dashboard
 * words: no-tag, missing:<names>, no-digest, outside (a file's address isn't the release's own), big, swapped (the .sha256 names
 * another exe than GitHub's digest), unsigned (the .sig isn't the project's), none (no release is marked Latest); null when a download failed
 * (the network, not the release: the next run tries again and the last answer stays).
 */
export async function checkRelease(r, repo, fetchFn, key = RELEASE_KEY) {
  const bad = (why) => ({ ok: false, why });
  if (!r || typeof r.tag_name !== 'string' || !TAG.test(r.tag_name)) return bad('no-tag');
  const f = filesOf(r);
  const missing = Object.keys(f).filter((n) => !f[n]);
  if (missing.length) return bad(`missing:${missing.join(',')}`);
  const digest = /^sha256:([0-9a-f]{64})$/i.exec(f[EXE].digest || '');
  if (!digest) return bad('no-digest');
  // Only the release's own files on github.com, never an address from somewhere else
  const base = `https://github.com/${repo}/releases/download/${r.tag_name}/`;
  const small = async (a) => {
    if (a.browser_download_url !== base + encodeURIComponent(a.name)) throw new Error('outside');
    const res = await fetchFn(a.browser_download_url, { headers: { 'user-agent': 'cs2ipc-stats-dashboard' } });
    if (!res.ok) return null;
    const b = new Uint8Array(await res.arrayBuffer());
    return b.length <= SMALL ? b : 'big';
  };
  let sha, sig;
  try { [sha, sig] = await Promise.all([small(f[`${EXE}.sha256`]), small(f[`${EXE}.sha256.sig`])]); } catch (e) {
    if (String(e?.message) === 'outside') return bad('outside');
    return null;
  }
  if (sha == null || sig == null) return null;
  if (sha === 'big' || sig === 'big') return bad('big');
  const inFile = (new TextDecoder().decode(sha).trim().split(/\s+/)[0] || '').toLowerCase();
  if (inFile !== digest[1].toLowerCase()) return bad('swapped');
  if (!(await signedByProject(r.tag_name, sha, new TextDecoder().decode(sig), key))) return bad('unsigned');
  return { ok: true, why: null };
}

/** The cron's step: reads GitHub's Latest release (with the token when there is one), checks it when it changed, keeps the answer. */
export async function watchRelease(db, env, fetchFn, now, repo, key = RELEASE_KEY) {
  const token = String(env.GITHUB_TOKEN || '').trim();
  const headers = { accept: 'application/vnd.github+json', 'user-agent': 'cs2ipc-stats-dashboard', 'x-github-api-version': '2022-11-28' };
  const get = (auth) => fetchFn(`https://api.github.com/repos/${repo}/releases/latest`, { headers: auth ? { authorization: `Bearer ${token}`, ...headers } : headers });
  let res = token ? await get(true).catch(() => null) : null;
  if (!res || (!res.ok && res.status !== 404)) res = await get(false).catch(() => null);
  if (!res) return null;
  let r = null, fp;
  if (res.status === 404) fp = 'none';
  else if (!res.ok) return null;
  else { r = await res.json().catch(() => null); if (!r) return null; fp = fingerprint(r); }
  await db.prepare(RELEASE_WATCH_DDL).run();
  const was = await db.prepare('SELECT fp, ok, tag, why, at FROM release_watch WHERE id = 1').first();
  if (was && was.fp === fp) return { ok: !!was.ok, tag: was.tag, why: was.why, at: was.at };
  const got = r ? await checkRelease(r, repo, fetchFn, key) : { ok: false, why: 'none' };
  if (!got) return null;
  const tag = r && typeof r.tag_name === 'string' ? r.tag_name.slice(0, 40) : null;
  await db.prepare('INSERT INTO release_watch (id, fp, ok, tag, why, at) VALUES (1, ?, ?, ?, ?, ?) ON CONFLICT (id) DO UPDATE SET fp = excluded.fp, ok = excluded.ok, tag = excluded.tag, why = excluded.why, at = excluded.at')
    .bind(fp, got.ok ? 1 : 0, tag, got.why, now).run();
  return { ok: got.ok, tag, why: got.why, at: now };
}

/** The last answer for the dashboard: { ok, tag, why, at }, or { ok: null } before the first check. */
export async function readReleaseWatch(db) {
  try {
    const w = await db.prepare('SELECT ok, tag, why, at FROM release_watch WHERE id = 1').first();
    return w ? { ok: !!w.ok, tag: w.tag, why: w.why, at: w.at } : { ok: null };
  } catch (e) {
    if (/no such table/i.test(String(e && e.message))) return { ok: null };
    throw e;
  }
}
