// The app's bufferbloat test (src/Core/Network/Bufferbloat.cs) needs its connection busy for a few seconds while it pings a Valve
// relay. These two routes are that load, and nothing else: GET /v1/load/down?bytes=N sends N bytes, POST /v1/load/up reads the
// body and throws it away. Nothing is stored, counted or logged; the per-IP limit (RL_LOAD in wrangler.jsonc) uses the same hash as
// the other routes (ipAllowed). One test is 4 downloads and 4 uploads of at most LOAD_MAX each.

/** The most one request moves, either way (the app splits its 12 MB down and 4 MB up over 4 connections). */
export const LOAD_MAX = 4_000_000;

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
