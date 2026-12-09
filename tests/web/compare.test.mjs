import { test } from 'node:test';
import assert from 'node:assert/strict';
import { alignCloses, compareLine, relativeStrength } from '../../src/Ids.Web/wwwroot/compare.js';

const bar = (date, close, high = close, low = close) => ({ date, close, high, low });

test('only dates both instruments have are used; a missing close takes the midpoint', () => {
  const a = [bar('2026-01-01', 10), bar('2026-01-02', 11), bar('2026-01-05', null, 14, 10), bar('2026-01-06', 13)];
  const b = [bar('2026-01-02', 200), bar('2026-01-05', 210), bar('2026-01-06', 220), bar('2026-01-07', 230)];
  assert.deepEqual(alignCloses(a, b), [
    { date: '2026-01-02', a: 11, b: 200 },
    { date: '2026-01-05', a: 12, b: 210 },
    { date: '2026-01-06', a: 13, b: 220 },
  ]);
});

test('the compared instrument is drawn from the main one\'s price at the first bar in view', () => {
  const aligned = [{ date: 'd1', a: 50, b: 100 }, { date: 'd2', a: 55, b: 110 }, { date: 'd3', a: 60, b: 90 }];
  assert.deepEqual(compareLine(aligned, 0), [{ time: 'd1', value: 50 }, { time: 'd2', value: 55 }, { time: 'd3', value: 45 }]);
  assert.deepEqual(compareLine(aligned, 1), [{ time: 'd1', value: 50 }, { time: 'd2', value: 55 }, { time: 'd3', value: 45 }]);
  const from2 = compareLine([{ date: 'd1', a: 50, b: 100 }, { date: 'd2', a: 60, b: 200 }], 1);
  assert.deepEqual(from2.map((p) => p.value), [30, 60]);   // based at d2: b halves going back, so does the line
});

test('relative strength is 100 at the start and follows a ÷ b', () => {
  const rs = relativeStrength([{ date: 'd1', a: 50, b: 100 }, { date: 'd2', a: 60, b: 100 }, { date: 'd3', a: 60, b: 120 }]);
  assert.deepEqual(rs.map((p) => p.value), [100, 120, 100]);
  assert.deepEqual(rs.map((p) => p.time), ['d1', 'd2', 'd3']);
});

test('nothing in common gives nothing to draw', () => {
  assert.deepEqual(alignCloses([bar('2026-01-01', 1)], [bar('2026-02-01', 1)]), []);
  assert.deepEqual(compareLine([], 0), []);
  assert.deepEqual(relativeStrength([]), []);
});
