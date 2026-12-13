// Market health (milestone 3): how many shares in a group are above their averages, rising, or at new 52-week
// highs and lows; and momentum as a rank within the rows shown. Pure functions over /api/summary rows.

const has = (x) => x !== null && x !== undefined;

/** Counts over a group's rows; each percentage's base is the rows that have that measure. */
export function breadth(rows) {
  const b = { count: rows.length, above200: 0, above200Base: 0, above50: 0, above50Base: 0, advancers: 0, decliners: 0, newHighs: 0, newLows: 0 };
  for (const r of rows) {
    if (has(r.vsSma200)) { b.above200Base++; if (r.vsSma200 > 0) b.above200++; }
    if (has(r.vsSma50)) { b.above50Base++; if (r.vsSma50 > 0) b.above50++; }
    if (has(r.day)) { if (r.day > 0) b.advancers++; else if (r.day < 0) b.decliners++; }
    if (r.newHigh) b.newHighs++;
    if (r.newLow) b.newLows++;
  }
  return b;
}

const pct = (n, base) => (base === 0 ? '–' : `${Math.round((100 * n) / base)}%`);
const plural = (n, word) => `${n} ${word}${n === 1 ? '' : 's'}`;

/** One line of the strip, e.g. "FTSE 100: 62% above 200-day · 55% above 50-day · 61 up / 38 down · 4 new highs · 1 new low". */
export function breadthLine(name, b) {
  return `${name}: ${pct(b.above200, b.above200Base)} above 200-day · ${pct(b.above50, b.above50Base)} above 50-day · `
    + `${b.advancers} up / ${b.decliners} down · ${plural(b.newHighs, 'new high')} · ${plural(b.newLows, 'new low')}`;
}

/** Copies of the rows with <rank>: the share of rows shown whose momentum is at or below this one's, 1–100
 *  (100 = strongest; ties share a rank); null without momentum. */
export function withRank(rows) {
  const ms = rows.map((r) => r.momentum).filter(has);
  return rows.map((r) => ({
    ...r,
    rank: has(r.momentum) ? Math.ceil((100 * ms.filter((m) => m <= r.momentum).length) / ms.length) : null,
  }));
}
