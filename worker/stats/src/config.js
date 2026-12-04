// The project config (src/Core/RemoteConfig.cs): a small block signed on the maintainer's own PC with tools/config-key.mjs. This
// Worker never signs anything and holds no key: it only hands the bytes over, as they were set with
//   wrangler secret put PROJECT_CONFIG        (the line config-key.mjs prints; an empty value takes it away)
// in a header of the answer to the app's daily update check (/v1/latest). Nothing new is asked of the app for it, and the answer's
// JSON stays the same (copies already out there refuse a field they don't know). Whoever got into the Cloudflare account could serve
// another block, but not sign one: the app takes only a block signed with the project's config key, with a higher number than the last.

/** The header's name; the app reads RemoteConfig.Header (the same name, case aside). */
export const CONFIG_HEADER = 'x-pickroute-config';
/** The longest block that goes out (RemoteConfig.MaxHeader in the app). */
export const CONFIG_MAX = 12 * 1024;
// base64 of the JSON, a dot, base64 of the signature: nothing else goes into the header
const SHAPE = /^[A-Za-z0-9+/]+={0,2}\.[A-Za-z0-9+/]+={0,2}$/;

/** The block as set (PROJECT_CONFIG), or null when there is none or it isn't a block (the shape only: the app checks the signature). */
export function configBlock(env) {
  const v = String(env?.PROJECT_CONFIG ?? '').trim();
  return v && v.length <= CONFIG_MAX && SHAPE.test(v) ? v : null;
}

/** The same answer with the block in its header, when there is one; otherwise the answer as it was. */
export function withConfig(res, env) {
  const block = configBlock(env);
  if (!block) return res;
  const headers = new Headers(res.headers);
  headers.set(CONFIG_HEADER, block);
  return new Response(res.body, { status: res.status, statusText: res.statusText, headers });
}
