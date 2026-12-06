// The app's sounds in src/Assets/Sounds are the ones tools/tones.mjs makes, byte for byte (nothing from anyone else, nothing changed by hand).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { SOUNDS, LOUD, render, wav } from './tones.mjs';

const DIR = join(dirname(fileURLToPath(import.meta.url)), '..', 'src', 'Assets', 'Sounds');

test('every sound in the app is made by tones.mjs, and nothing else is there', () => {
  assert.deepEqual(readdirSync(DIR).sort(), Object.keys(SOUNDS).map((n) => `${n}.wav`).sort());
  for (const [name, notes] of Object.entries(SOUNDS))
    assert.ok(readFileSync(join(DIR, `${name}.wav`)).equals(wav(render(notes, LOUD[name]))), `${name}.wav is not what tones.mjs makes`);
});

test('the sounds the app plays (Core/Tones.cs) are the ones tones.mjs makes', () => {
  const kinds = readFileSync(join(DIR, '..', '..', 'Core', 'Tones.cs'), 'utf8').match(/enum Kind \{([^}]+)\}/)[1].split(',').map((s) => s.trim().toLowerCase());
  assert.deepEqual(kinds.sort(), Object.keys(SOUNDS).sort());
});
