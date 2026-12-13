import { test } from 'node:test';
import assert from 'node:assert/strict';
import { atr, volatilityStop, vwap } from '../../src/Ids.Web/wwwroot/indicators.js';
import { positionSize } from '../../src/Ids.Web/wwwroot/risk.js';

const b = (date, high, low, close, volume = null) => ({ date, high, low, close, volume });
const r = (xs) => xs.map((x) => (x === null ? null : Math.round(x * 1e6) / 1e6));

test('atr matches wilder on a known series', () => {
  const bars = [b('d1', 10, 8, 9), b('d2', 12, 11, 11.5), b('d3', 11, 10, 10)];
  // true ranges 2, 3 (gap up from 9), 1.5 (from 11.5 down to 10); first atr = (2 + 3) / 2, then (2.5 + 1.5) / 2
  assert.deepEqual(r(atr(bars, 2)), [null, 2.5, 2]);
});

test('atr uses the midpoint without a close', () => {
  const bars = [b('d1', 10, 8, null), b('d2', 14, 13, 13.5)];   // previous close taken as 9: range 14 − 9 = 5
  assert.deepEqual(r(atr(bars, 2)), [null, 3.5]);
});

test('volatility stop is the highest high minus three atr', () => {
  const bars = [b('d1', 10, 8, 9), b('d2', 12, 11, 11.5), b('d3', 11, 10, 10)];
  assert.deepEqual(r(volatilityStop(bars, 2, 3)), [null, 12 - 3 * 2.5, 12 - 3 * 2]);
});

test('vwap from a bar is volume weighted', () => {
  const bars = [b('d1', 9, 7, 8, 100), b('d2', 12, 9, 9, 100), b('d3', 13, 10, 10, 300), b('d4', 13, 11, 12, 0)];
  const v = vwap(bars, 'd2');
  // typical prices 10 and 11, volumes 100 and 300: (1000 + 3300) / 400 = 10.75; d4 has no volume and is left out
  assert.deepEqual(v.points, [{ time: 'd2', value: 10 }, { time: 'd3', value: 10.75 }]);
  assert.deepEqual([v.withVolume, v.total], [2, 3]);
});

test('vwap reports how much volume it had', () => {
  const none = vwap([b('d1', 9, 7, 8), b('d2', 9, 7, null, 0)], 'd1');
  assert.deepEqual([none.points, none.withVolume, none.total], [[], 0, 2]);
  const partial = vwap([b('d1', 9, 7, 8), b('d2', 9, 7, 8), b('d3', 9, 7, null, 50)], 'd1');
  assert.ok(partial.withVolume < partial.total / 2);
  assert.deepEqual(partial.points, [{ time: 'd3', value: 8 }]);   // midpoint as the close
});

test('size in pounds, pence and other currencies', () => {
  const pence = positionSize({ risk: 500, close: 250, stop: 230, currency: 'GBp', atr: 14.3, period: 'day' });
  assert.deepEqual([pence.shares, pence.value, pence.unit], [2500, 6250, '£']);
  assert.equal(pence.label, 'Buy 2,500 shares (£6,250). Risk £500. Stop 20p below = 1.4 ATRs (daily).');
  const pounds = positionSize({ risk: 500, close: 10000, stop: 9800, currency: 'GBP', atr: 100, period: 'day' });
  assert.deepEqual([pounds.shares, pounds.value], [2, 20000]);
  assert.match(pounds.label, /Stop £200 below = 2 ATRs/);
  const dollars = positionSize({ risk: 500, close: 50, stop: 45, currency: 'USD', atr: null, period: 'day' });
  assert.deepEqual([dollars.shares, dollars.value, dollars.unit], [100, 5000, '$']);
  assert.equal(dollars.label, 'Buy 100 shares ($5,000). Risk $500. Stop $5 below.');
});

test('a stop at or above the close is an error', () => {
  assert.ok(positionSize({ risk: 500, close: 250, stop: 250, currency: 'GBp', atr: 5, period: 'day' }).error);
  assert.ok(positionSize({ risk: 500, close: 250, stop: 260, currency: 'GBp', atr: 5, period: 'day' }).error);
  assert.ok(positionSize({ risk: 0, close: 250, stop: 240, currency: 'GBp', atr: 5, period: 'day' }).error);
});

test('stop distance in atrs names the period', () => {
  assert.match(positionSize({ risk: 500, close: 250, stop: 230, currency: 'GBp', atr: 40, period: 'week' }).label, /0\.5 ATRs \(weekly\)/);
  assert.match(positionSize({ risk: 500, close: 250, stop: 230, currency: 'GBp', atr: 40, period: 'month' }).label, /\(monthly\)/);
});
