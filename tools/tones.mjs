// The app's sounds, made from numbers (no recordings, no one else's files): node tools/tones.mjs writes src/Assets/Sounds/*.wav.
// One family: a soft mallet (a sine with a little of its 2nd and 3rd harmonic, 4 ms attack, a quick fall), the notes all in A major,
// so every sound sits with the others. Up means it went well, down means it didn't, the same note twice asks, and the alert is the
// only one loud and long enough to cut through a match. 16-bit mono 44.1 kHz, as Core/Tones.cs plays them.
import { writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const RATE = 44100;
const A4 = 440;
const note = (semis) => A4 * 2 ** (semis / 12);   // semitones from A4
const N = { A4: 0, D5: 5, E5: 7, A5: 12, Cs6: 16, E6: 19, A6: 24 };

/** One mallet note: freq, start (s), length (s), gain, brightness (how much of the 2nd and 3rd harmonic). */
function mallet(buf, f, start, len, gain, bright = 1) {
  const s0 = Math.round(start * RATE), n = Math.round(len * RATE);
  const attack = 0.004 * RATE, tau = len / 4.5;   // falls to about 1 % by the end of its length
  for (let i = 0; i < n && s0 + i < buf.length; i++) {
    const t = i / RATE;
    const env = Math.min(1, i / attack) * Math.exp(-t / tau);
    const tone = Math.sin(2 * Math.PI * f * t)
      + 0.22 * bright * Math.sin(2 * Math.PI * 2 * f * t) * Math.exp(-t / (tau * 0.6))
      + 0.07 * bright * Math.sin(2 * Math.PI * 3 * f * t) * Math.exp(-t / (tau * 0.35));
    buf[s0 + i] += gain * env * tone;
  }
}

/** The sounds: notes as [semitones from A4, start s, length s, gain, brightness]. */
export const SOUNDS = {
  // a hotkey or a button started something: one short high tick
  start: [[N.E6, 0, 0.09, 0.32, 0.6]],
  // it went well: a fifth up
  done: [[N.A5, 0, 0.16, 0.38], [N.E6, 0.075, 0.24, 0.38]],
  // it didn't: a fifth down, softer and duller
  failed: [[N.E5, 0, 0.16, 0.4, 0.5], [N.A4, 0.09, 0.3, 0.42, 0.5]],
  // still busy with something else: one low, short knock
  busy: [[N.A4, 0, 0.08, 0.42, 0.3]],
  // the app waits for your answer: the same note twice
  ask: [[N.E6, 0, 0.12, 0.34], [N.E6, 0.13, 0.22, 0.34]],
  // something you can act on (the player you follow is on a server, a slot opened): three notes up
  notice: [[N.A5, 0, 0.12, 0.32], [N.Cs6, 0.065, 0.12, 0.32], [N.E6, 0.13, 0.26, 0.34]],
  // something is wrong now (protection dropped while CS2 is open, a kick): down twice, brighter, the one meant to be heard in game
  alert: [[N.E6, 0, 0.12, 0.42, 1.4], [N.A5, 0.1, 0.16, 0.44, 1.4], [N.E6, 0.28, 0.12, 0.42, 1.4], [N.A5, 0.38, 0.24, 0.46, 1.4]],
};

/** Loudness of each sound while it sounds (RMS, dB): the old ones were about -17; the tick a little under, the alert over. */
export const LOUD = { start: -19, busy: -18, done: -17, failed: -17, ask: -17, notice: -17, alert: -14 };

export function render(notes, loud = -17) {
  const end = Math.max(...notes.map(([, st, len]) => st + len)) + 0.01;
  const buf = new Float64Array(Math.ceil(end * RATE));
  for (const [semi, st, len, gain, bright] of notes) mallet(buf, note(semi), st, len, gain, bright ?? 1);
  // to its loudness, measured where it sounds (over 5 % of its peak), never over -3 dBFS
  const peak0 = Math.max(...buf.map(Math.abs)), on = buf.filter((x) => Math.abs(x) > peak0 * 0.05);
  const rms = Math.sqrt(on.reduce((a, x) => a + x * x, 0) / on.length);
  const k = Math.min(10 ** (loud / 20) / rms, 10 ** (-3 / 20) / peak0);
  for (let i = 0; i < buf.length; i++) buf[i] *= k;
  // the last 5 ms go to zero, so it never ends with a click
  const fade = Math.round(0.005 * RATE);
  for (let i = 0; i < fade; i++) buf[buf.length - 1 - i] *= i / fade;
  return buf;
}

export function wav(buf) {
  const data = Buffer.alloc(buf.length * 2);
  for (let i = 0; i < buf.length; i++) data.writeInt16LE(Math.round(Math.max(-1, Math.min(1, buf[i])) * 32767), i * 2);
  const h = Buffer.alloc(44);
  h.write('RIFF', 0); h.writeUInt32LE(36 + data.length, 4); h.write('WAVE', 8);
  h.write('fmt ', 12); h.writeUInt32LE(16, 16); h.writeUInt16LE(1, 20); h.writeUInt16LE(1, 22);
  h.writeUInt32LE(RATE, 24); h.writeUInt32LE(RATE * 2, 28); h.writeUInt16LE(2, 32); h.writeUInt16LE(16, 34);
  h.write('data', 36); h.writeUInt32LE(data.length, 40);
  return Buffer.concat([h, data]);
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const out = process.argv[2] ?? join(dirname(fileURLToPath(import.meta.url)), '..', 'src', 'Assets', 'Sounds');
  mkdirSync(out, { recursive: true });
  for (const [name, notes] of Object.entries(SOUNDS)) {
    const b = render(notes, LOUD[name]);
    const peak = Math.max(...b.map(Math.abs));
    writeFileSync(join(out, `${name}.wav`), wav(b));
    console.log(`${name}.wav  ${(b.length / RATE).toFixed(2)} s  peak ${(20 * Math.log10(peak)).toFixed(1)} dBFS`);
  }
}
