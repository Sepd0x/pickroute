// The dashboard's side of the feature ideas (src/ideas.js): GET /api/ideas lists every idea, the hidden and merged ones too, and
// POST /api/ideas moderates one (state, hide or show, merge into another, edit the text). Behind the same Access check as the
// rest of the dashboard (dashboard.js checks it before calling this). A POST also has to come from the dashboard's own page:
// JSON only (a page elsewhere can't send that without a preflight, which is never allowed) and the browser's Origin must be
// this address, so a link or a form on another site can't moderate while the developer is signed in.
import { allIdeas, moderate } from './ideas.js';

const SAFE = { 'x-content-type-options': 'nosniff', 'referrer-policy': 'no-referrer', 'x-frame-options': 'DENY', 'cache-control': 'no-store' };
const json = (data, status = 200) => new Response(JSON.stringify(data), { status, headers: { 'content-type': 'application/json; charset=utf-8', ...SAFE } });

export async function ideasApi(request, env, url, now = Date.now()) {
  if (request.method === 'GET' || request.method === 'HEAD') {
    const data = await allIdeas(env.DB, now);
    return request.method === 'HEAD' ? new Response(null, { headers: SAFE }) : json(data);
  }
  if (request.method !== 'POST') return new Response('Method not allowed', { status: 405, headers: { allow: 'GET, POST', ...SAFE } });
  if (request.headers.get('origin') !== url.origin) return json({ error: 'origin' }, 403);
  if (!/^application\/json\s*(;|$)/i.test(request.headers.get('content-type') || '')) return json({ error: 'json only' }, 415);
  let b;
  try {
    const text = await request.text();
    if (text.length > 4096) return json({ error: 'too big' }, 413);
    b = JSON.parse(text);
  } catch { return json({ error: 'bad json' }, 400); }
  const fail = await moderate(env.DB, b, now);
  if (fail) return json({ error: fail.error }, fail.status);
  return json(await allIdeas(env.DB, now));
}
