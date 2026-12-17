// 17 Dec.: the Impact's "Pico de hoje" says the hour it began, as the record beside it does ("(hoje, 20h)").
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { peakText } from '../dashboard/v5/impact-view.js';

test('peaks: today\'s says its hour, the record its day and hour, and nothing in brackets without them', () => {
  assert.equal(peakText({ n: 4, hour: 20, date: null, noDay: true }, 'apps abertas'), '<b>4</b> apps abertas <span class="dim">(20h)</span>');
  assert.equal(peakText({ n: 1, hour: 0, date: null, noDay: true }, 'app aberta'), '<b>1</b> app aberta <span class="dim">(0h)</span>', 'midnight is an hour, not none');
  assert.equal(peakText({ n: 4, hour: null, date: null, noDay: true }, 'apps abertas'), '<b>4</b> apps abertas');
  assert.equal(peakText({ n: 137, hour: 20, date: '2026-12-16' }, 'apps abertas'), '<b>137</b> apps abertas <span class="dim">(16 dez., 20h)</span>');
  assert.equal(peakText({ n: 137, hour: 20, date: '2026-12-17', today: true }, 'apps abertas'), '<b>137</b> apps abertas <span class="dim">(hoje, 20h)</span>');
  assert.equal(peakText({ n: 5, date: '2026-12-15' }, 'apps abertas'), '<b>5</b> apps abertas <span class="dim">(15 dez.)</span>');
  assert.equal(peakText(null, 'apps abertas'), '<span class="na">sem dados</span>');
  // a peak with no date and not today's keeps no hour (as before)
  assert.equal(peakText({ n: 2, hour: 9, date: null }, 'apps abertas'), '<b>2</b> apps abertas');
});
