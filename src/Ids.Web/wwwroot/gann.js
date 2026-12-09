// Gann geometry for IDS Charts: pure functions, no chart library. Dates are 'yyyy-mm-dd' strings (UTC days).

const DAY = 86400000;
const day = (s) => Math.round(Date.parse(s + 'T00:00:00Z') / DAY);
const weekday = (n) => { const w = (n + 4) % 7; return w >= 1 && w <= 5; };   // day 0 = Thu 1 Jan 1970

/** Weekdays counted between two dates (signed): Fri → Tue is 2. */
function weekdaysBetween(a, b) {
  const sign = b >= a ? 1 : -1;
  let n = 0;
  for (let d = Math.min(a, b) + 1; d <= Math.max(a, b); d++) if (weekday(d)) n++;
  return sign * n;
}

/** Time from d1 to d2 in a unit: weekdays for 'day', every day for 'calendar', calendar weeks or months (fractional). */
export function unitsBetween(d1, d2, unit) {
  const a = day(d1), b = day(d2);
  if (unit === 'day') return weekdaysBetween(a, b);
  if (unit === 'calendar') return b - a;
  if (unit === 'week') return (b - a) / 7;
  const [y1, m1, dd1] = d1.split('-').map(Number), [y2, m2, dd2] = d2.split('-').map(Number);
  return (y2 - y1) * 12 + (m2 - m1) + (dd2 - dd1) / 30.4375;
}

/** The price on a Gann angle: <points> of price per <periods> units of time, from the anchor. */
export function anglePriceAt(anchorPrice, points, periods, units) {
  return anchorPrice + (points / periods) * units;
}

/** The nine angles of a Gann fan, for a 1x1 of <scale> price per bar ("2x1" = twice as steep). */
export function fanAngles(scale) {
  return [[1, 8], [1, 4], [1, 3], [1, 2], [1, 1], [2, 1], [3, 1], [4, 1], [8, 1]]
    .map(([p, t]) => ({ label: `${p}x${t}`, perBar: (scale * p) / t }));
}

const FRACTIONS = [[0, '0'], [1 / 8, '1/8'], [1 / 4, '1/4'], [1 / 3, '1/3'], [3 / 8, '3/8'], [1 / 2, '1/2'],
  [5 / 8, '5/8'], [2 / 3, '2/3'], [3 / 4, '3/4'], [7 / 8, '7/8'], [1, '1']];

/** Retracement levels of the move from <a> to <b>: Gann's eighths and thirds, measured back from <a>. */
export function retraceLevels(a, b) {
  return FRACTIONS.map(([r, label]) => ({ ratio: r, label, price: a + r * (b - a) }));
}

/**
 * A date's position on the chart's bar axis (Lightweight Charts' "logical" index): the index of its bar, a
 * fraction between two bars for a date that has none, and counted on in chart units past either end.
 */
export function logicalForDate(dates, date, unit) {
  const n = dates.length;
  if (n === 0) return 0;
  if (date < dates[0]) return -unitsBetween(date, dates[0], unit);
  if (date > dates[n - 1]) {
    // a date inside the last week or month belongs to that bar
    if (unit !== 'day' && unitsBetween(dates[n - 1], date, unit) < 1) return n - 1;
    return n - 1 + Math.floor(unitsBetween(dates[n - 1], date, unit));
  }
  let lo = 0, hi = n - 1;
  while (lo < hi) { const mid = (lo + hi + 1) >> 1; if (dates[mid] <= date) lo = mid; else hi = mid - 1; }
  if (dates[lo] === date || unit !== 'day') return lo;
  const span = day(dates[lo + 1]) - day(dates[lo]);
  return lo + (day(date) - day(dates[lo])) / span;
}

/** A round number close to x: 1, 2, 2.5, 5 or 7.5 times a power of ten. */
export function niceNumber(x) {
  if (!(x > 0)) return 1;
  const p = 10 ** Math.floor(Math.log10(x));
  const f = x / p;
  const steps = [1, 2, 2.5, 5, 7.5, 10];
  return steps.reduce((best, s) => (Math.abs(s - f) < Math.abs(best - f) ? s : best), 1) * p;
}

/** A starting 1x1 for the fan: the median bar range of the last 50 bars, rounded. */
export function suggestScale(bars) {
  const ranges = bars.slice(-50).map((b) => b.high - b.low).filter((r) => r > 0).sort((a, b) => a - b);
  if (ranges.length === 0) return 1;
  return niceNumber(ranges[Math.floor(ranges.length / 2)]);
}

/** Bar positions of a time cycle: every <every> bars after <start>, <count> times. */
export function cycleIndices(start, every, count) {
  return Array.from({ length: count }, (_, k) => start + (k + 1) * every);
}

/** The unit of a saved IDS angle or cycle, from its unit byte (labels seen in IDS: Daily, Monthly, Calendar). */
export function idsUnit(b) {
  return { 1: 'day', 2: 'week', 3: 'month', 4: 'calendar' }[b] ?? null;
}

const iso = (n) => new Date(n * DAY).toISOString().slice(0, 10);

/** The date <bars> chart units after <date> (weekdays for 'day'; 30.44 days a month). */
export function addBars(date, bars, unit) {
  let d = day(date);
  if (unit === 'day') { for (let k = 0; k < bars; d++) if (weekday(d + 1)) k++; return iso(d); }
  if (unit === 'week') return iso(d + 7 * bars);
  if (unit === 'calendar') return iso(d + bars);
  return iso(d + Math.round(30.4375 * bars));
}
