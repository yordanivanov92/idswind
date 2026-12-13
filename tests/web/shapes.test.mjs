import { test } from 'node:test';
import assert from 'node:assert/strict';
import { analysisShapes, drawingShapes } from '../../src/Ids.Web/wwwroot/shapes.js';

const ctx = { horizon: '2002-06-28' };
const anchor = (extra) => ({ date: '2002-01-30', price: 208, angles: [], percents: [], retraces: [], cycles: [], ...extra });
const analysis = (anchors, notes = []) => ({ period: 1, referencePrice: 0, displayUpto: '2002-06-01', anchors, notes });

test('a saved angle runs from its anchor at points per periods, to its end date or the horizon', () => {
  const s = analysisShapes(analysis([anchor({ angles: [{ periods: 1, points: 2, unit: 1, until: '2002-05-29' }] })]), ctx);
  const seg = s.find((x) => x.kind === 'seg');
  assert.deepEqual([seg.d1, seg.p1, seg.d2], ['2002-01-30', 208, '2002-05-29']);
  assert.equal(seg.p2, 208 + 2 * 85);   // 85 weekdays from 30 Jan to 29 May 2002
  assert.equal(seg.label, '2x1 Daily');
  assert.equal(s.find((x) => x.kind === 'dot').p, 208);
});

test('calendar and monthly angles use their own time', () => {
  const s = analysisShapes(analysis([anchor({ angles: [
    { periods: 2, points: -1, unit: 4, until: '2002-02-09' },
    { periods: 10, points: 191, unit: 3, until: '2002-03-30' }] })]), ctx);
  const [cal, mon] = s.filter((x) => x.kind === 'seg');
  assert.equal(cal.p2, 208 - 10 / 2);
  assert.equal(cal.label, '-1x2 Calendar');
  assert.equal(mon.p2, 208 + 19.1 * 2);
  assert.equal(mon.label, '191x10 Monthly');
});

test('percentage lines and retracements are horizontal; odd retracements are left out', () => {
  const s = analysisShapes(analysis([anchor({ percents: [{ percent: -25, until: null }],
    retraces: [{ ratio: 0.5, from: 628, to: 835.25 }, { ratio: -2, from: 232.58, to: 315.5 }] })]), ctx);
  const h = s.filter((x) => x.kind === 'h');
  assert.deepEqual(h.map((x) => [x.p, x.label]), [[156, '-25%'], [731.625, '0.5 Rtrc']]);
});

test('time cycles are dashed vertical lines, marked approximate', () => {
  const s = analysisShapes(analysis([anchor({ cycles: [{ value: 45, unit: 1 }] })]), ctx);
  const v = s.find((x) => x.kind === 'v');
  assert.equal(v.d, '2002-04-03');   // 45 weekdays after 30 Jan 2002
  assert.equal(v.label, '45 Days');
  assert.equal(v.dashed, true);
});

test('notes become text at their date and price', () => {
  const s = analysisShapes(analysis([], [{ date: '2000-07-05', price: 29.2, lines: ['Stop Loss 29.2', 'G4'] }]), ctx);
  assert.deepEqual(s.find((x) => x.kind === 'text'), { kind: 'text', d: '2000-07-05', p: 29.2, lines: ['Stop Loss 29.2', 'G4'], color: s[0].color });
});

test('a fan drawn by the user gives nine angles, up from a low or down from a high', () => {
  const up = drawingShapes({ type: 'fan', date: '2002-01-30', price: 208, dir: 1, scale: 4, unit: 'day' }, ctx).filter((x) => x.kind === 'seg');
  assert.equal(up.length, 9);
  const one = up.find((x) => x.label === '1x1');
  assert.equal(one.p2, 208 + 4 * 107);   // 107 weekdays to 28 Jun 2002
  const down = drawingShapes({ type: 'fan', date: '2002-01-30', price: 208, dir: -1, scale: 4, unit: 'day' }, ctx).filter((x) => x.kind === 'seg');
  assert.equal(down.find((x) => x.label === '1x1').p2, 208 - 4 * 107);
});

test('a retracement drawing gives its eighths and thirds', () => {
  const s = drawingShapes({ type: 'retrace', d1: '2002-01-30', p1: 208, d2: '2002-04-25', p2: 288 }, ctx);
  const h = s.filter((x) => x.kind === 'h');
  assert.equal(h.length, 11);
  assert.equal(h.find((x) => x.label.startsWith('1/2')).p, 248);
});

test('cycles and lines', () => {
  const c = drawingShapes({ type: 'cycles', date: '2002-01-30', every: 10, count: 3, unit: 'day' }, ctx);
  assert.deepEqual(c.map((x) => x.d), ['2002-02-13', '2002-02-27', '2002-03-13']);
  const l = drawingShapes({ type: 'hline', price: 250 }, ctx);
  assert.deepEqual([l[0].kind, l[0].p, l[0].d1], ['h', 250, null]);
});

test('a vwap drawing becomes segments, and none without volume', () => {
  const bars = [{ date: 'd1', high: 9, low: 7, close: 8, volume: 100 }, { date: 'd2', high: 12, low: 9, close: 9, volume: 100 },
    { date: 'd3', high: 13, low: 10, close: 10, volume: 300 }];
  const s = drawingShapes({ type: 'vwap', date: 'd1' }, { ...ctx, bars });
  assert.deepEqual(s.map((x) => [x.kind, x.d1, x.d2]), [['seg', 'd1', 'd2'], ['seg', 'd2', 'd3']]);
  assert.equal(s[1].p2, (800 + 1000 + 3300) / 500);
  assert.equal(s[1].label, 'VWAP from d1');
  const partial = drawingShapes({ type: 'vwap', date: 'd1' }, { ...ctx, bars: [{ date: 'd1', high: 9, low: 7, close: 8, volume: null },
    { date: 'd2', high: 9, low: 7, close: 8, volume: null }, { date: 'd3', high: 9, low: 7, close: 8, volume: 5 }, { date: 'd4', high: 9, low: 7, close: 8, volume: 5 }] });
  assert.equal(partial.at(-1).label, 'VWAP from d3 (no volume before)');   // the line starts where volume starts
  const gaps = drawingShapes({ type: 'vwap', date: 'd1' }, { ...ctx, bars: [{ date: 'd1', high: 9, low: 7, close: 8, volume: 5 },
    { date: 'd2', high: 9, low: 7, close: 8, volume: null }, { date: 'd3', high: 9, low: 7, close: 8, volume: null }, { date: 'd4', high: 9, low: 7, close: 8, volume: 5 }] });
  assert.equal(gaps.at(-1).label, 'VWAP from d1 (partial volume)');
  assert.deepEqual(drawingShapes({ type: 'vwap', date: 'd1' }, { ...ctx, bars: [{ date: 'd1', high: 9, low: 7, close: 8, volume: 0 }] }), []);
});
