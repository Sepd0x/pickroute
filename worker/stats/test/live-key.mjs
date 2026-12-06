// The live signal in tests (1.2.0): rows are kept under an HMAC of the install ID with the Workers' secret LIVE_SALT
// (src/livekey.js), so tests send it through the stats Worker with a test secret, and find a row by its key.
import ingest from '../src/index.js';
import { liveKey } from '../src/livekey.js';

export const SALT = 'only-for-the-tests';
export const keyOf = (id) => liveKey(SALT, id);
export const envOf = (DB, more = {}) => ({ DB, LIVE_SALT: SALT, ...more });

/** POST /v1/live for an install ID, as the app sends it (every 15 minutes from 1.2.0). */
export const liveRequest = (id, over = {}) => new Request('https://stats.example.workers.dev/v1/live', {
  method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '203.0.113.9' },
  body: JSON.stringify({ v: 1, id, app: '1.2.0', mode: 'game', link: 'usb', screen: 'connection', cs2: false, prot: false, tray: false, dev: false, ...over }),
});

/** Runs f with Date.now() fixed at t (the Worker reads the clock once per request). */
export async function at(t, f) { const real = Date.now; Date.now = () => t; try { return await f(); } finally { Date.now = real; } }

/** The live signal of id at time t (the Worker's clock), with the test secret. */
export const sendLive = (DB, id, t = Date.now(), over = {}, more = {}) => at(t, () => ingest.fetch(liveRequest(id, over), envOf(DB, more)));
