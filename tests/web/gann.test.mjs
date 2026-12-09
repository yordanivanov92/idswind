import { test } from 'node:test';
import assert from 'node:assert/strict';
import { addBars, idsUnit, unitsBetween, anglePriceAt, fanAngles, retraceLevels, logicalForDate, suggestScale, niceNumber, cycleIndices } from '../../src/Ids.Web/wwwroot/gann.js';

test('days count weekdays, weeks and months count calendar time', () => {
  assert.equal(unitsBetween('2026-12-04', '2026-12-08', 'day'), 2);     // Fri → Tue
  assert.equal(unitsBetween('2026-12-08', '2026-12-04', 'day'), -2);
  assert.equal(unitsBetween('2026-12-01', '2026-12-15', 'week'), 2);
  assert.equal(unitsBetween('2026-01-15', '2026-04-15', 'month'), 3);
  assert.ok(Math.abs(unitsBetween('2026-01-01', '2026-01-16', 'month') - 0.5) < 0.03);
});

test('an angle rises points per periods from its anchor', () => {
  assert.equal(anglePriceAt(503, 24, 1, 5.25), 503 + 24 * 5.25);
  assert.equal(anglePriceAt(400.5, 191, 10, 5.25), 400.5 + 19.1 * 5.25);
  assert.equal(anglePriceAt(100, -16, 1, 2), 68);
});

test('the fan holds the nine Gann angles around the 1x1', () => {
  const fan = fanAngles(4);
  assert.deepEqual(fan.map((a) => a.label), ['1x8', '1x4', '1x3', '1x2', '1x1', '2x1', '3x1', '4x1', '8x1']);
  assert.equal(fan.find((a) => a.label === '1x1').perBar, 4);
  assert.equal(fan.find((a) => a.label === '2x1').perBar, 8);
  assert.equal(fan.find((a) => a.label === '1x4').perBar, 1);
});

test('retracement levels are eighths and thirds of the move', () => {
  const levels = retraceLevels(100, 180);
  assert.deepEqual(levels.map((l) => l.label), ['0', '1/8', '1/4', '1/3', '3/8', '1/2', '5/8', '2/3', '3/4', '7/8', '1']);
  assert.equal(levels.find((l) => l.label === '1/2').price, 140);
  assert.ok(Math.abs(levels.find((l) => l.label === '1/3').price - (100 + 80 / 3)) < 1e-9);
  assert.equal(retraceLevels(180, 100).find((l) => l.label === '1/4').price, 160);   // measured from the first click
});

test('dates map to bar positions, also past the last bar', () => {
  const dates = ['2026-12-01', '2026-12-02', '2026-12-03', '2026-12-04', '2026-12-07'];
  assert.equal(logicalForDate(dates, '2026-12-03', 'day'), 2);
  assert.ok(Math.abs(logicalForDate(dates, '2026-12-05', 'day') - (3 + 1 / 3)) < 1e-9);   // a Saturday: a third of the way to Monday
  assert.equal(logicalForDate(dates, '2026-12-09', 'day'), 6);          // two weekdays after the last bar
  assert.equal(logicalForDate(dates, '2026-11-27', 'day'), -2);         // before the first bar
  const weeks = ['2026-11-02', '2026-11-09', '2026-11-16'];
  assert.equal(logicalForDate(weeks, '2026-11-11', 'week'), 1);         // inside a week: that week's bar
  assert.equal(logicalForDate(weeks, '2026-11-30', 'week'), 4);
});

test('the suggested 1x1 is a round number near the typical bar range', () => {
  const bars = Array.from({ length: 60 }, (_, i) => ({ high: 110 + (i % 3), low: 100 }));
  assert.equal(suggestScale(bars), 10);
  assert.equal(niceNumber(0.0734), 0.075);
  assert.equal(niceNumber(237), 250);
});

test('cycles land every n bars after the start', () => {
  assert.deepEqual(cycleIndices(10, 30, 3), [40, 70, 100]);
});

test('calendar days count every day', () => {
  assert.equal(unitsBetween('2026-12-04', '2026-12-08', 'calendar'), 4);
});

test('IDS angle unit bytes: 1 daily, 2 weekly, 3 monthly, 4 calendar days', () => {
  assert.deepEqual([1, 2, 3, 4, 9].map(idsUnit), ['day', 'week', 'month', 'calendar', null]);
});

test('a date some bars ahead, for lines that run past the last bar', () => {
  assert.equal(addBars('2026-12-04', 2, 'day'), '2026-12-08');
  assert.equal(addBars('2026-12-07', 2, 'week'), '2026-12-21');
  assert.equal(addBars('2026-01-31', 1, 'month'), '2026-03-02');   // 30 days on
});
