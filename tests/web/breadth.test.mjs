import { test } from 'node:test';
import assert from 'node:assert/strict';
import { breadth, withRank, breadthLine } from '../../src/Ids.Web/wwwroot/breadth.js';

const row = (symbol, o) => ({ symbol, vsSma200: null, vsSma50: null, day: null, newHigh: false, newLow: false, momentum: null, ...o });

test('breadth counts each measure over the rows that have it', () => {
  const b = breadth([
    row('A', { vsSma200: 5, vsSma50: -1, day: 1.2, newHigh: true, momentum: 10 }),
    row('B', { vsSma200: -3, vsSma50: 2, day: -0.4, newLow: true }),
    row('C', { vsSma200: null, vsSma50: 4, day: 0 }),
    row('D', { vsSma200: 0.1, vsSma50: null, day: null }),
  ]);
  assert.deepEqual(b, { count: 4, above200: 2, above200Base: 3, above50: 2, above50Base: 3,
    advancers: 1, decliners: 1, newHighs: 1, newLows: 1 });
});

test('breadth of an empty group', () => {
  assert.deepEqual(breadth([]), { count: 0, above200: 0, above200Base: 0, above50: 0, above50Base: 0,
    advancers: 0, decliners: 0, newHighs: 0, newLows: 0 });
  assert.equal(breadthLine('FTSE 250', breadth([])), 'FTSE 250: – above 200-day · – above 50-day · 0 up / 0 down · 0 new highs · 0 new lows');
});

test('the strip line reads as percentages and counts', () => {
  const b = { count: 100, above200: 62, above200Base: 100, above50: 55, above50Base: 100, advancers: 61, decliners: 38, newHighs: 4, newLows: 1 };
  assert.equal(breadthLine('FTSE 100', b), 'FTSE 100: 62% above 200-day · 55% above 50-day · 61 up / 38 down · 4 new highs · 1 new low');
});

test('rank is within the rows shown, 100 = strongest', () => {
  const all = [row('A', { momentum: 40 }), row('B', { momentum: 10 }), row('C', { momentum: -5 }), row('D', { momentum: 20 })];
  assert.deepEqual(withRank(all).map((r) => [r.symbol, r.rank]), [['A', 100], ['B', 50], ['C', 25], ['D', 75]]);
  assert.deepEqual(withRank(all.filter((r) => r.symbol !== 'A')).map((r) => r.rank), [67, 34, 100]);
  assert.equal(all[0].rank, undefined);   // the input is left alone
});

test('ties share a rank, and no momentum means no rank', () => {
  const ranked = withRank([row('A', { momentum: 10 }), row('B', { momentum: 10 }), row('C', { momentum: null })]);
  assert.deepEqual(ranked.map((r) => r.rank), [100, 100, null]);
});
