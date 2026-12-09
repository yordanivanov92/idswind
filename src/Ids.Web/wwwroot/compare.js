// IDS's Comparative and Relative charts: another instrument against the one on screen. Pure functions.

const close = (b) => (b.close === null || b.close === undefined ? (b.high + b.low) / 2 : b.close);

/** The two instruments' closes on the dates both have (a day with no close takes its high–low midpoint). */
export function alignCloses(a, b) {
  const other = new Map(b.map((x) => [x.date, close(x)]));
  return a.filter((x) => other.has(x.date)).map((x) => ({ date: x.date, a: close(x), b: other.get(x.date) }));
}

/** The compared instrument drawn on the main one's scale: its change since point <from>, from the main price there. */
export function compareLine(aligned, from) {
  if (aligned.length === 0) return [];
  const base = aligned[Math.max(0, Math.min(from, aligned.length - 1))];
  return aligned.map((p) => ({ time: p.date, value: (base.a * p.b) / base.b }));
}

/** Relative strength: (a ÷ b), set to 100 at the first common date. */
export function relativeStrength(aligned) {
  if (aligned.length === 0) return [];
  const first = aligned[0].a / aligned[0].b;
  return aligned.map((p) => ({ time: p.date, value: (100 * (p.a / p.b)) / first }));
}
