// What to draw for a saved IDS analysis or a drawing made in IDS Charts: lines and labels in dates and prices.
// Pure: the chart code turns these into pixels. ctx.horizon is the date lines run to when they have no end.
import { addBars, anglePriceAt, fanAngles, idsUnit, retraceLevels, unitsBetween } from './gann.js';
import { vwap } from './indicators.js';

export const COLORS = { angle: '#2f6fdd', percent: '#d0453a', retrace: '#2a9d5b', cycle: '#8e44ad', note: '#6b7480', anchor: '#d0453a', mine: '#e07b00', vwap: '#0f8b8d' };
const UNIT_NAMES = { day: 'Daily', week: 'Weekly', month: 'Monthly', calendar: 'Calendar' };
const fmt = (x) => String(Math.round(x * 100) / 100);

/** The shapes of a decoded IDS analysis (spike S5). Unit 2 (weekly) and time cycles are the builder's reading:
 * they are dashed so the client knows they may sit a little off. */
export function analysisShapes(drawing, ctx) {
  const out = [];
  for (const a of drawing.anchors) {
    out.push({ kind: 'dot', d: a.date, p: a.price, color: COLORS.anchor });
    for (const g of a.angles) {
      const unit = idsUnit(g.unit);
      if (!unit || g.periods === 0) continue;
      const end = g.until ?? ctx.horizon;
      out.push({ kind: 'seg', d1: a.date, p1: a.price, d2: end, p2: anglePriceAt(a.price, g.points, g.periods, unitsBetween(a.date, end, unit)),
        label: `${g.points}x${g.periods} ${UNIT_NAMES[unit]}`, color: COLORS.angle, dashed: unit === 'week' });
    }
    for (const pc of a.percents)
      out.push({ kind: 'h', d1: a.date, d2: pc.until ?? null, p: a.price * (1 + pc.percent / 100), label: `${fmt(pc.percent)}%`, color: COLORS.percent });
    for (const r of a.retraces) {
      if (!(r.ratio >= 0 && r.ratio <= 1)) continue;   // other ratios are not understood yet: left out
      out.push({ kind: 'h', d1: a.date, d2: null, p: r.from + r.ratio * (r.to - r.from), label: `${fmt(r.ratio)} Rtrc`, color: COLORS.retrace });
    }
    for (const c of a.cycles) {
      const unit = idsUnit(c.unit) ?? 'day';
      out.push({ kind: 'v', d: addBars(a.date, c.value, unit), label: `${c.value} ${unit === 'day' ? 'Days' : UNIT_NAMES[unit]}`,
        color: COLORS.cycle, dashed: true });
    }
  }
  for (const n of drawing.notes) out.push({ kind: 'text', d: n.date, p: n.price, lines: n.lines, color: COLORS.note });
  return out;
}

/** The shapes of a drawing made in IDS Charts (saved through /api/drawings). */
export function drawingShapes(dr, ctx) {
  const c = COLORS.mine;
  switch (dr.type) {
    case 'fan':
      return [{ kind: 'dot', d: dr.date, p: dr.price, color: c },
        ...fanAngles(dr.scale).map((a) => ({ kind: 'seg', d1: dr.date, p1: dr.price, d2: ctx.horizon,
          p2: dr.price + dr.dir * a.perBar * unitsBetween(dr.date, ctx.horizon, dr.unit), label: a.label, color: c }))];
    case 'retrace': {
      const start = dr.d1 < dr.d2 ? dr.d1 : dr.d2;
      return [{ kind: 'seg', d1: dr.d1, p1: dr.p1, d2: dr.d2, p2: dr.p2, label: '', color: c, dashed: true },
        ...retraceLevels(dr.p1, dr.p2).map((l) => ({ kind: 'h', d1: start, d2: null, p: l.price, label: `${l.label}  ${fmt(l.price)}`, color: c }))];
    }
    case 'cycles':
      return Array.from({ length: dr.count }, (_, k) => ({ kind: 'v', d: addBars(dr.date, dr.every * (k + 1), dr.unit),
        label: String(dr.every * (k + 1)), color: c, dashed: false }));
    case 'hline':
      return [{ kind: 'h', d1: null, d2: null, p: dr.price, label: fmt(dr.price), color: c }];
    case 'vwap': {
      // anchored VWAP: a line from the anchor bar to today. It starts where volume starts (IDS history before 2003
      // has none), and says so; "partial" when, from there, half the days or fewer had volume.
      const bars = ctx.bars ?? [];
      const v = vwap(bars, dr.date);
      if (v.points.length === 0) return [];
      const start = v.points[0].time;
      const first = bars.find((b) => b.date >= dr.date)?.date;
      const from = vwap(bars, start);
      const segs = v.points.slice(1).map((p, k) => ({ kind: 'seg', d1: v.points[k].time, p1: v.points[k].value, d2: p.time, p2: p.value,
        label: '', color: COLORS.vwap }));
      const label = `VWAP from ${start}${start !== first ? ' (no volume before)' : from.withVolume <= from.total / 2 ? ' (partial volume)' : ''}`;
      if (segs.length > 0) segs[segs.length - 1].label = label;
      return segs;
    }
    default:
      return [];
  }
}
