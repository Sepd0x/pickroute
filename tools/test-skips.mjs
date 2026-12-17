// What node --test skipped, held to a short list: the CI runs the tests with --test-reporter=tap into a file, then
//   node tools/test-skips.mjs <file.tap> [--allow <regex>]...
// Exit 1 when a test was skipped for a reason no --allow matches (or for no reason), when a test failed, or when no test ran at all:
// a skip that isn't on the list used to leave node --test at exit 0 with the test never run.
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

/** The skipped tests in node's TAP output: [{ name, reason }] (reason '' when none was given). */
export function skipsOf(tap) {
  const out = [];
  for (const line of String(tap).split(/\r?\n/)) {
    const m = /^\s*ok \d+ - (.*?) # SKIP(?:\s+(.*))?$/.exec(line);
    if (m) out.push({ name: m[1].replace(/\\#/g, '#'), reason: (m[2] ?? '').trim() });
  }
  return out;
}

/** node's summary at the end of the TAP output: { tests, pass, fail, cancelled, skipped } (null for a number it didn't write). */
export function summaryOf(tap) {
  const n = (k) => { const m = new RegExp(`^# ${k} (\\d+)\\s*$`, 'm').exec(String(tap)); return m ? +m[1] : null; };
  return { tests: n('tests'), pass: n('pass'), fail: n('fail'), cancelled: n('cancelled'), skipped: n('skipped') };
}

/** Why this TAP output isn't a pass with only allowed skips: [] when it is. */
export function problems(tap, allow = []) {
  const out = [];
  const s = summaryOf(tap);
  if (!s.tests || !s.pass) out.push('no test ran (or the TAP output has no summary)');
  if (s.fail !== 0) out.push(`${s.fail ?? 'an unknown number of'} test(s) failed`);
  if (s.cancelled) out.push(`${s.cancelled} test(s) cancelled`);
  // a file with no test of its own is reported as one passing test named by its full path (a test's own name can end in .mjs)
  for (const m of String(tap).matchAll(/^ok \d+ - ((?:[A-Za-z]:\\\\|\/).*\.m?[jt]s)\s*$/gm)) out.push(`ran no test: ${m[1].replace(/\\\\/g, '\\')}`);
  const skips = skipsOf(tap);
  for (const k of skips) if (!k.reason || !allow.some((re) => re.test(k.reason))) out.push(`skipped, not on the list: ${k.name}${k.reason ? ` (${k.reason})` : ' (no reason given)'}`);
  if (s.skipped != null && s.skipped > skips.length) out.push(`${s.skipped} skipped in the summary, ${skips.length} found in the lines`);
  return out;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const allow = [];
  let file = null;
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--allow') allow.push(new RegExp(args[++i]));
    else file = args[i];
  }
  if (!file) { console.error('usage: node tools/test-skips.mjs <file.tap> [--allow <regex>]...'); process.exit(2); }
  const tap = readFileSync(file, 'utf8').replace(/^\uFEFF/, '');
  const bad = problems(tap, allow);
  const s = summaryOf(tap);
  if (bad.length) {
    console.error(`test-skips: ${file}\n - ${bad.join('\n - ')}`);
    process.exitCode = 1;
  } else console.log(`test-skips: ${file}: ${s.pass} passed, ${s.skipped ?? 0} skipped (all on the list)`);
}
