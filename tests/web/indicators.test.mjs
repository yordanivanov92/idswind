import { test } from 'node:test';
import assert from 'node:assert/strict';
import { sma, ema, bollinger, rsi, macd } from '../../src/Ids.Web/wwwroot/indicators.js';

const close = (xs) => xs.map(round);
const round = (x) => (x === null ? null : Math.round(x * 1e6) / 1e6);

test('sma averages the last n values', () => {
  assert.deepEqual(sma([1, 2, 3, 4, 5], 3), [null, null, 2, 3, 4]);
});

test('ema is seeded with the sma and then smooths with 2/(n+1)', () => {
  const e = ema([1, 2, 3, 4, 5], 3);
  assert.deepEqual(close(e), [null, null, 2, 3, 4]);   // a straight line stays on the line
  const f = ema([2, 4, 6, 8, 20], 3);
  assert.equal(round(f[4]), round(0.5 * 20 + 0.5 * 6));  // k = 0.5 for n = 3: 6 then (20-6)*.5+6 = 13
});

test('bollinger middle is the sma, bands are k population deviations', () => {
  const b = bollinger([1, 2, 3, 4, 5], 3, 2);
  assert.deepEqual(close(b.middle), [null, null, 2, 3, 4]);
  const sd = Math.sqrt(2 / 3);
  assert.equal(round(b.upper[2]), round(2 + 2 * sd));
  assert.equal(round(b.lower[4]), round(4 - 2 * sd));
});

test('rsi uses Wilder smoothing', () => {
  // classic worked example (Wilder 1978 style data)
  const data = [44.34, 44.09, 44.15, 43.61, 44.33, 44.83, 45.10, 45.42, 45.84, 46.08, 45.89, 46.03, 45.61, 46.28, 46.28, 46.00, 46.03, 46.41, 46.22, 45.64];
  const r = rsi(data, 14);
  assert.equal(r.slice(0, 14).every((x) => x === null), true);
  assert.equal(Math.round(r[14] * 100) / 100, 70.46);
  assert.equal(Math.round(r[15] * 100) / 100, 66.25);
});

test('rsi of a series that only rises is 100', () => {
  const r = rsi([1, 2, 3, 4, 5, 6], 3);
  assert.equal(r[5], 100);
});

test('macd line, signal and histogram are aligned', () => {
  const xs = Array.from({ length: 60 }, (_, i) => 100 + Math.sin(i / 5) * 10);
  const m = macd(xs, 12, 26, 9);
  assert.equal(m.line.length, 60);
  assert.equal(m.signal.length, 60);
  assert.equal(m.histogram.length, 60);
  assert.equal(m.line[24], null);
  assert.notEqual(m.line[25], null);
  assert.equal(m.signal[25 + 7], null);
  assert.notEqual(m.signal[25 + 8], null);
  assert.equal(round(m.histogram[40]), round(m.line[40] - m.signal[40]));
});

test('nulls in the input are skipped over, not treated as zero', () => {
  assert.deepEqual(sma([null, 2, 4, 6], 2), [null, null, 3, 5]);
});
