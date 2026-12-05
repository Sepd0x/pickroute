import { test } from 'node:test';
import assert from 'node:assert/strict';
import { check, languages } from './loc-check.mjs';

test('loc-check finds each kind of problem in a planted table', () => {
  const t = {
    'Opens on the Accounts page': 'Abre en la página Accounts',
    Accounts: 'Cuentas',
    'Copy {0} to {1}': 'Copia {0} a',
    ' in game': 'en juego',
    'Loading…': 'Cargando',
    'Turn on protection first': 'Turn on protection first',
    'Wait for the phone': 'Espera the phone, then you sigues',
    'Counter-Strike 2': 'Counter-Strike 2',
  };
  const kinds = check('xx', t).map((f) => f.kind).sort();
  assert.deepEqual(kinds, ['ellipsis', 'english words', 'page in English', 'placeholders', 'same as English', 'spaces']);
});

test('every language keeps the placeholders, the spaces and the ellipsis of the English', () => {
  for (const code of languages()) {
    const bad = check(code).filter((f) => ['placeholders', 'spaces', 'ellipsis', 'not text'].includes(f.kind));
    assert.equal(bad.length, 0, `${code}: ${bad.slice(0, 3).map((f) => f.key).join(' | ')}`);
  }
});
