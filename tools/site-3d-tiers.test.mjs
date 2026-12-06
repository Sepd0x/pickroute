// How much 3D a device gets: full by default, lite, or none (the poster). node --test tools/site-3d-tiers.test.mjs
// The world (site/assets/src/world.js) starts at full unless the browser says the device clearly cannot (startTier: WebGL in
// software, under 1 GB, the oldest GPUs, a Chromium device with 2 GB or 2 cores), then watches its first 2 s of motion
// (probeVerdict): full that is slow drops to lite, lite that crawls drops to none and the page shows its poster again.
// The first tests run those two functions and read the wiring; the browser tests load the home, a guide and the 404 in
// Chrome and make a device slow on purpose (each animation frame held for a fixed time), so the drop does not depend on
// this machine. Needs Playwright with Chrome or its Chromium (PLAYWRIGHT=<folder>, the repo, the global npm); without it
// the browser tests are skipped, never passed. The capable-device test reads real frame times: other heavy work on the
// machine at the same time can slow it below 45 frames a second.
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync, readdirSync, statSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, extname, join, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { shotSource } from './shot-names.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SITE = join(ROOT, 'site');
const BASE = '/pickroute';
const read = (f) => readFileSync(join(ROOT, f), 'utf8').replace(/\r\n/g, '\n');
const src = read('site/assets/src/world.js');
const fn = (name) => { const i = src.indexOf(`function ${name}(`), j = src.indexOf('\n}\n', i) + 2; assert.ok(i > 0, name); return new Function(src.slice(i, j) + `\nreturn ${name};`)(); };
const TIERS = new Function(/const TIERS = \{[\s\S]*?\n\};/.exec(src)[0] + '\nreturn TIERS;')();
const startTier = fn('startTier'), probeVerdict = fn('probeVerdict');

test('3D level: what the browser says of the hardware moves only the clear cases off full', () => {
  const pc = 'ANGLE (AMD, AMD Radeon(TM) 880M Graphics (0x0000150E) Direct3D11 vs_5_0 ps_5_0, D3D11)';
  // devices that keep full: the start never lowers them, the first seconds of motion decide
  for (const [gpu, mem, cores] of [
    [pc, 8, 16], ['ANGLE (NVIDIA, NVIDIA GeForce RTX 3060 Direct3D11 vs_5_0 ps_5_0, D3D11)', 8, 12],
    ['ANGLE (Intel, Intel(R) UHD Graphics 620 Direct3D11 vs_5_0 ps_5_0, D3D11)', 8, 8], ['ANGLE (Intel, Intel(R) HD Graphics 520 Direct3D11 vs_5_0 ps_5_0, D3D11)', 8, 4],
    ['ANGLE (Intel, Intel(R) HD Graphics 5500 Direct3D11 vs_5_0 ps_5_0, D3D11)', 4, 4],
    ['Mali-G78 MP14', 8, 8], ['Adreno (TM) 660', 8, 8], ['Adreno (TM) 640', 4, 8], ['Mali-G57 MC2', 4, 8], ['Mali-T880', 3, 8],
    ['Apple GPU', undefined, 4], ['Apple GPU', undefined, 2], ['', undefined, undefined], [undefined, 4, 4],
  ]) assert.equal(startTier(gpu, mem, cores), 'full', `${gpu} ${mem} GB ${cores} cores`);
  for (const [gpu, mem, cores] of [
    ['Mali-400 MP', 1, 4], ['Mali-T720', 2, 4], ['Mali-T760 MP8', 3, 8], ['Adreno (TM) 308', 2, 4], ['Adreno (TM) 430', 3, 8], ['PowerVR SGX 544MP', 1, 4],
    ['ANGLE (Intel, Intel(R) HD Graphics 4600 Direct3D11 vs_5_0 ps_5_0, D3D11)', 8, 4], ['ANGLE (Intel, Intel(R) HD Graphics Direct3D11 vs_5_0 ps_5_0, D3D11)', 4, 2],
    ['Mesa Intel(R) HD Graphics 4000 (IVB GT2)', 8, 4], [pc, 2, 8], ['Mali-G52', 2, 8], [pc, 4, 2],
  ]) assert.equal(startTier(gpu, mem, cores), 'lite', `${gpu} ${mem} GB ${cores} cores`);
  for (const [gpu, mem, cores] of [
    ['ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device (Subzero) (0x0000C0DE)), SwiftShader driver)', 8, 8], ['llvmpipe (LLVM 15.0.7, 256 bits)', 8, 8],
    ['ANGLE (Microsoft, Microsoft Basic Render Driver Direct3D11 vs_5_0 ps_5_0, D3D11)', 8, 8], ['Mali-G78', 0.5, 8],
  ]) assert.equal(startTier(gpu, mem, cores), 'off', `${gpu} ${mem} GB ${cores} cores`);
});

test('3D level: the first seconds of motion say ok, slow or crawl', () => {
  const run = (ms, n = 120) => Array.from({ length: n }, (_, i) => (typeof ms === 'function' ? ms(i) : ms));
  assert.equal(probeVerdict(run(1000 / 60)), 'ok', '60 frames a second');
  assert.equal(probeVerdict(run(1000 / 120, 240)), 'ok', '120 Hz');
  assert.equal(probeVerdict(run((i) => (i % 3 ? 16.7 : 33.4))), 'ok', 'one frame in three a little late (50 a second, even)');
  assert.equal(probeVerdict(run(1000 / 50)), 'ok', 'a 50 Hz screen');
  assert.equal(probeVerdict(run(25)), 'slow', '40 frames a second');
  assert.equal(probeVerdict(run(1000 / 30)), 'slow', '30 frames a second (a phone saving power gets lite, which draws less)');
  assert.equal(probeVerdict(run((i) => (i % 4 ? 16.7 : 50))), 'slow', 'mostly 60, but one frame in four takes three screen frames: the lag that shows');
  assert.equal(probeVerdict(run(40)), 'slow', '25 frames a second is slow, not yet a crawl');
  assert.equal(probeVerdict(run(1000 / 15)), 'crawl', '15 frames a second');
  assert.equal(probeVerdict([]), 'ok', 'nothing measured says nothing');
});

test('3D level: full is the default and lite only draws fewer pixels (same scene, shots, colours and glow)', () => {
  assert.deepEqual(Object.keys(TIERS), ['full', 'lite']);
  assert.deepEqual(TIERS.full, { px: [2, 1.75], div: 2, samples: 4 }, 'full is the world as it was');
  for (const i of [0, 1]) assert.ok(TIERS.lite.px[i] < TIERS.full.px[i], 'lite draws fewer pixels per CSS pixel');
  assert.ok(TIERS.lite.div > TIERS.full.div, 'lite draws the mirror and the bloom\'s render smaller');
  assert.match(src, /const level = asked \|\| \(kept === 'lite' \|\| kept === 'off' \? kept : 'full'\);/, 'nothing set: full');
  assert.match(src, /failIfMajorPerformanceCaveat: !opts\.asked/, 'a browser drawing WebGL in software says so, unless the level was set by hand');
  assert.match(src, /let probe = still \|\| opts\.asked \? null :/, 'no measuring with reduced motion or with a level set by hand');
  assert.match(src, /if \(v === 'ok' \|\| \(v === 'slow' && tier === 'lite'\)\) probe = null;\n\s*else setTier\(tier === 'full' \? 'lite' : 'off'\);/, 'full that is slow goes to lite, lite that crawls to none');
  assert.match(src, /sessionStorage\.setItem\('cs2-3d-auto', t\)/, 'the level it dropped to is kept for the tab only');
  assert.doesNotMatch(src, /localStorage\.setItem\('cs2-3d'/, 'the detection never stores a level for later visits');
  for (const b of ['site/assets/js/scenes.min.js', 'site/assets/guides/world.min.js']) {
    const s = read(b);
    for (const k of ['worldtier', 'cs2-3d-auto', 'failIfMajorPerformanceCaveat', 'WEBGL_debug_renderer_info']) assert.ok(s.includes(k), `${b} is not built from this world.js (${k})`);
  }
});

test('3D level: the home, every guide and every 404 bring the poster back when the world stops', () => {
  assert.match(read('site/assets/js/home.js'), /cv\.addEventListener\('worldtier', function \(e\) \{ if \(e\.detail === 'off'\) \{ stage\.classList\.remove\('ready'\); root\.classList\.remove\('gl'\); \} \}\);/);
  const guide = "cv.addEventListener('worldtier',function(e){if(e.detail!=='off')return;gw.classList.remove('ready');if(wide())d.documentElement.classList.add('no-gl');[pz,pl].forEach(function(b){if(b)b.hidden=true})});";
  const nf = "cv.addEventListener('worldtier',function(e){if(e.detail!=='off')return;gw.classList.remove('ready');if(wide())d.documentElement.classList.add('no-gl');if(pz)pz.hidden=true});";
  assert.ok(read('tools/site-pages.mjs').includes(guide), 'the guide builder');
  let n = 0;
  for (const dir of ['', 'pt-br/', 'es/', 'ru/', 'tr/', 'de/', 'pl/']) {
    for (const g of readdirSync(join(SITE, dir))) {
      const f = join(SITE, dir, g, 'index.html');
      if (!existsSync(f) || !readFileSync(f, 'utf8').includes('GuideWorld.mount')) continue;
      assert.ok(readFileSync(f, 'utf8').includes(guide), `site/${dir}${g}/`); n++;
    }
    assert.ok(read(`site/${dir}404.html`).includes(nf), `site/${dir}404.html`);
  }
  assert.ok(n >= 80, `only ${n} guides`);
});

// ---------------------------------------------------------------- in Chrome
async function findChromium() {
  const where = [process.env.PLAYWRIGHT, ROOT];
  const g = spawnSync('npm root -g', { encoding: 'utf8', shell: true });
  if (g.status === 0 && g.stdout.trim()) where.push(g.stdout.trim(), join(g.stdout.trim(), '@playwright', 'cli'));
  for (const w of where.filter(Boolean)) {
    try { const m = await import(pathToFileURL(createRequire(join(resolve(w), 'x.js')).resolve('playwright')).href); return m.chromium || m.default.chromium; } catch { /* not there */ }
  }
  return null;
}
const TYPES = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png', '.webp': 'image/webp', '.woff2': 'font/woff2', '.json': 'application/json' };
let chromium = null, gpu = null, soft = null, server = null, origin = '', why = '';
const launch = async (args) => { for (const o of [{ channel: 'chrome' }, {}]) { try { return await chromium.launch({ ...o, args }); } catch (e) { why = `Chromium did not start: ${e.message.split('\n')[0]}`; } } return null; };
before(async () => {
  chromium = await findChromium();
  if (!chromium) { why = 'no Playwright (PLAYWRIGHT=<folder with it>)'; return; }
  gpu = await launch(['--enable-gpu', '--ignore-gpu-blocklist']);
  if (!gpu) return;
  server = createServer((q, s) => {
    const p = decodeURIComponent(q.url.split('?')[0]);
    if (!p.startsWith(BASE)) { s.writeHead(404); return s.end(); }
    let f = resolve(SITE, '.' + (p.slice(BASE.length) || '/'));
    if (f !== SITE && !f.startsWith(SITE + sep)) { s.writeHead(404); return s.end(); }
    if (existsSync(f) && statSync(f).isDirectory()) f = join(f, 'index.html');
    if (!existsSync(f) && /\/img\/[\w-]+\.(png|webp)$/.test(p)) for (const d of ['docs/screenshots', 'docs/assets']) { const c = join(ROOT, d, shotSource(p)); if (existsSync(c)) { f = c; break; } }
    if (!existsSync(f)) { s.writeHead(404); return s.end(); }
    s.writeHead(200, { 'content-type': TYPES[extname(f)] || 'application/octet-stream', 'cache-control': 'no-store' });
    s.end(readFileSync(f));
  });
  await new Promise((ok) => server.listen(0, '127.0.0.1', ok));
  origin = `http://127.0.0.1:${server.address().port}${BASE}/`;
});
after(async () => { await gpu?.close(); await soft?.close(); server?.close(); });

const PHONE = { viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, isMobile: true, hasTouch: true };
const PC = { viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2 };
// in the page from its first line: the levels the world went through, and (hold > 0) a device that needs `hold` ms for
// every animation frame, whatever the level: a slow device that does not depend on this machine
const WATCH = (hold) => {
  const T = (window.__tier = { seen: [], ready: 0 });
  document.addEventListener('worldready', () => { T.ready = T.ready || performance.now(); }, true);
  document.addEventListener('worldtier', (e) => T.seen.push(e.detail), true);
  if (hold > 0) {
    const raf = window.requestAnimationFrame.bind(window); let lastT = -1;
    window.requestAnimationFrame = (cb) => raf((t) => { if (t !== lastT && T.ready) { lastT = t; const e = performance.now() + hold; while (performance.now() < e); } cb(t); });
  }
};
async function open(t, browser, path, ctxOpts, { hold = 0, reduce = false } = {}) {
  const ctx = await browser.newContext({ ...ctxOpts, reducedMotion: reduce ? 'reduce' : 'no-preference' });
  t.after(() => ctx.close());
  const page = await ctx.newPage();
  await page.addInitScript(WATCH, hold);
  await page.goto(origin + path, { waitUntil: 'load' });
  return page;
}
const state = (page) => page.evaluate(() => {
  const h = document.documentElement, st = document.querySelector('.stage, .gw'), cv = document.querySelector('canvas#world, canvas.gw-cv');
  const poster = document.querySelector('.stage-still, .gw-poster');
  return { tier: h.dataset.world3d || '', seen: window.__tier.seen, ready: !!(st && st.classList.contains('ready')), noGl: h.classList.contains('no-gl'),
    cw: cv ? cv.width : 0, css: cv ? cv.clientWidth : 0, poster: poster ? getComputedStyle(poster).display !== 'none' && +getComputedStyle(poster).opacity > 0.5 : false, auto: sessionStorage.getItem('cs2-3d-auto') };
});
const until = (page, f, arg, ms) => page.waitForFunction(f, arg, { timeout: ms, polling: 100 });

test('3D level in Chrome: a device that keeps up stays at full (the home on a PC, 6 s of motion)', async (t) => {
  if (!gpu) return t.skip(why);
  const page = await open(t, gpu, '', PC);
  await until(page, () => window.__tier.ready > 0, null, 30000);
  await page.waitForTimeout(6000);
  const s = await state(page);
  assert.equal(s.tier, 'full', `dropped to ${s.tier} (${s.seen}): is other heavy work running on this machine?`);
  assert.deepEqual(s.seen, []);
  assert.ok(s.ready, 'the world shows');
  assert.equal(s.cw, Math.floor(s.css * 1.75), 'full draws 1.75 pixels per CSS pixel on a 2x PC screen');
});

test('3D level in Chrome: ?3d=lite draws fewer pixels, the same world', async (t) => {
  if (!gpu) return t.skip(why);
  const page = await open(t, gpu, '?3d=lite', PC);
  await until(page, () => window.__tier.ready > 0, null, 30000);
  const s = await state(page);
  assert.equal(s.tier, 'lite');
  assert.ok(s.ready, 'the world shows');
  assert.equal(s.cw, s.css, 'lite draws 1 pixel per CSS pixel on a PC');
});

test('3D level in Chrome: a slow device drops to lite and stays there (each frame 30 ms: slow, not a crawl)', async (t) => {
  if (!gpu) return t.skip(why);
  const page = await open(t, gpu, '', PHONE, { hold: 30 });
  await until(page, () => window.__tier.seen.length > 0, null, 40000);
  await page.waitForTimeout(5000);
  const s = await state(page);
  assert.deepEqual(s.seen, ['lite'], 'one drop, to lite');
  assert.equal(s.tier, 'lite');
  assert.ok(s.ready, 'the lighter world still shows');
  assert.equal(s.cw, Math.floor(s.css * 1.25), 'lite draws 1.25 pixels per CSS pixel on a phone');
  assert.equal(s.auto, 'lite', 'kept for the tab');
});

for (const [what, path, ctxOpts, phone] of [['the home on a phone', '', PHONE, true], ['a guide on a phone', 'cs2-ip-ban/', PHONE, true], ['a guide on a PC', 'cs2-region-picker/', PC, false], ['the 404 on a PC', '404.html', PC, false]]) {
  test(`3D level in Chrome: ${what}, a device that crawls drops to lite, then to none, and the page shows its poster (each frame 60 ms)`, async (t) => {
    if (!gpu) return t.skip(why);
    const page = await open(t, gpu, path, ctxOpts, { hold: 60 });
    await until(page, () => window.__tier.seen.includes('off'), null, 60000);
    await page.waitForTimeout(2200);   // the fade back to the poster, then the world lets go of the GPU
    const s = await state(page);
    assert.deepEqual(s.seen, ['lite', 'off']);
    assert.equal(s.tier, 'off');
    assert.equal(s.ready, false, 'the world is no longer marked ready: its canvas fades out');
    assert.equal(s.auto, 'off', 'kept for the tab');
    const left = await page.evaluate(() => !!document.querySelector('.wd-labels'));
    assert.equal(left, false, 'the world freed itself (its labels are gone)');
    if (path === '') assert.ok(s.poster, 'the home\'s poster shows');
    else if (phone) { assert.ok(s.poster, 'the band\'s poster shows'); assert.equal(s.noGl, false, 'the band keeps its place'); }
    else assert.ok(s.noGl, 'a PC guide goes on without the band, as without WebGL');
    // the next page in the same tab starts with no 3D, as without WebGL
    await page.goto(origin + 'cs2-ping-test/', { waitUntil: 'load' });
    await page.waitForTimeout(1500);
    const n = await state(page);
    assert.equal(n.tier, 'off'); assert.ok(n.noGl, 'no world on the next page');
  });
}

test('3D level in Chrome: with reduced motion nothing is measured, so a slow device keeps its world', async (t) => {
  if (!gpu) return t.skip(why);
  const page = await open(t, gpu, 'cs2-ip-ban/', PHONE, { hold: 60, reduce: true });
  await until(page, () => window.__tier.ready > 0, null, 30000);
  await page.evaluate(() => window.scrollBy(0, 200));
  await page.waitForTimeout(6000);
  const s = await state(page);
  assert.deepEqual(s.seen, []); assert.equal(s.tier, 'full');
});

test('3D level in Chrome: WebGL in software (no GPU) gets the poster from the start; ?3d=full still draws the world there', async (t) => {
  if (!gpu) return t.skip(why);
  soft = soft || await launch(['--use-angle=swiftshader', '--enable-unsafe-swiftshader']);
  if (!soft) return t.skip(why);
  const page = await open(t, soft, '', PHONE);
  await page.waitForTimeout(3000);
  const s = await state(page);
  assert.equal(s.tier, 'off'); assert.ok(s.noGl, 'the page as without WebGL'); assert.ok(s.poster, 'the poster shows');
  const forced = await open(t, soft, '?3d=full', PHONE);
  await until(forced, () => window.__tier.ready > 0, null, 60000);
  const f = await state(forced);
  assert.equal(f.tier, 'full'); assert.ok(f.ready, 'drawn in software when asked');
});
