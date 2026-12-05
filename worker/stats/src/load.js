// The app's bufferbloat test (src/Core/Network/Bufferbloat.cs) needs its connection busy for a few seconds while it pings a Valve
// relay. These two routes are that load, and nothing else: GET /v1/load/down?bytes=N sends N bytes, POST /v1/load/up reads the
// body and throws it away. Nothing is stored, counted or logged; the per-IP limit (RL_LOAD in wrangler.jsonc) uses the same hash as
// the other routes (ipAllowed). One test is 4 downloads and 4 uploads of at most LOAD_MAX each.

/** The most one request moves, either way (the app splits its 12 MB down and 4 MB up over 4 connections). */
export const LOAD_MAX = 4_000_000;
/**
 * The header the app sends with every load request (SpeedLoad.Header in the app). A web page can't add a header of its own to a
 * request to another site without asking first (CORS preflight, which this Worker never allows), so with it, and with the browser's
 * Origin and Sec-Fetch-* headers refused, no other site can make its visitors download or upload the load.
 */
export const LOAD_HEADER = 'x-pickroute-load';

/**
 * Null when the request is the app's, or the answer when it isn't: one from a browser (it sends Origin or Sec-Fetch-*; .NET's
 * HttpClient sends neither), one without LOAD_HEADER, or an upload that isn't application/octet-stream (a page's simple text/plain
 * POST).
 */
export function loadRefused(request, up) {
  const h = request.headers;
  if (h.has('origin') || [...h.keys()].some((k) => k.startsWith('sec-fetch-'))) return new Response('app only', { status: 403 });
  if (h.get(LOAD_HEADER) !== '1') return new Response('app only', { status: 403 });
  if (up && !/^application\/octet-stream\s*(;|$)/i.test(h.get('content-type') || '')) return new Response('octet-stream only', { status: 415 });
  return null;
}

const HEADERS = {
  'content-type': 'application/octet-stream',
  // never cached, and never compressed on the way (a compressed body would move fewer bytes than the test thinks)
  'cache-control': 'no-store, no-transform',
};

let block = null;
/** A 64 KB block of random bytes, made on the first request (Workers allow random values only inside a request). */
function randomBlock() {
  if (!block) { block = new Uint8Array(65536); crypto.getRandomValues(block); }
  return block;
}

/** GET /v1/load/down?bytes=N: N bytes (0 to LOAD_MAX), the random block over and over. */
export function loadDown(url) {
  const raw = url.searchParams.get('bytes');
  const n = raw !== null && /^\d{1,8}$/.test(raw) ? Number(raw) : NaN;
  if (!Number.isInteger(n) || n > LOAD_MAX) return new Response('bytes: 0 to ' + LOAD_MAX, { status: 400 });
  const body = new Uint8Array(n);
  const b = randomBlock();
  for (let i = 0; i < n; i += b.length) body.set(n - i >= b.length ? b : b.subarray(0, n - i), i);
  return new Response(body, { headers: HEADERS });
}

/** POST /v1/load/up: reads up to LOAD_MAX bytes and answers how many came (413 past that, without reading the rest). */
export async function loadUp(request) {
  const declared = Number(request.headers.get('content-length'));
  if (declared > LOAD_MAX) return new Response('too big', { status: 413 });
  let got = 0;
  if (request.body) {
    const reader = request.body.getReader();
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      got += value.byteLength;
      if (got > LOAD_MAX) { await reader.cancel(); return new Response('too big', { status: 413 }); }
    }
  }
  return new Response(String(got), { headers: { 'content-type': 'text/plain', 'cache-control': 'no-store' } });
}
