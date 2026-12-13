// Indicators for IDS Charts: pure functions over a list of numbers (closes). Every result has one entry per input,
// null where there is not yet enough data. Nulls in the input (days with no close) are skipped, never taken as 0.

/** Simple moving average of the last n values (IDS's "Average"). */
export function sma(values, n) {
  const out = new Array(values.length).fill(null);
  const window = [];
  let sum = 0;
  values.forEach((v, i) => {
    if (v === null || v === undefined) return;
    window.push(v);
    sum += v;
    if (window.length > n) sum -= window.shift();
    if (window.length === n) out[i] = sum / n;
  });
  return out;
}

/** Exponential moving average, seeded with the simple average of the first n values, k = 2 / (n + 1). */
export function ema(values, n) {
  const out = new Array(values.length).fill(null);
  const k = 2 / (n + 1);
  let prev = null;
  let seed = [];
  values.forEach((v, i) => {
    if (v === null || v === undefined) return;
    if (prev === null) {
      seed.push(v);
      if (seed.length === n) {
        prev = seed.reduce((a, b) => a + b, 0) / n;
        out[i] = prev;
        seed = null;
      }
      return;
    }
    prev = (v - prev) * k + prev;
    out[i] = prev;
  });
  return out;
}

/** Bollinger Bands: the n-period average with bands k population standard deviations away (IDS's "Deviation"). */
export function bollinger(values, n, k) {
  const middle = sma(values, n);
  const upper = new Array(values.length).fill(null);
  const lower = new Array(values.length).fill(null);
  const window = [];
  values.forEach((v, i) => {
    if (v === null || v === undefined) return;
    window.push(v);
    if (window.length > n) window.shift();
    if (window.length < n) return;
    const m = middle[i];
    const sd = Math.sqrt(window.reduce((a, x) => a + (x - m) ** 2, 0) / n);
    upper[i] = m + k * sd;
    lower[i] = m - k * sd;
  });
  return { middle, upper, lower };
}

/** Relative Strength Index with Wilder's smoothing (first average over n changes, then (prev × (n − 1) + x) / n). */
export function rsi(values, n = 14) {
  const out = new Array(values.length).fill(null);
  let prev = null, count = 0, gain = 0, loss = 0;
  values.forEach((v, i) => {
    if (v === null || v === undefined) return;
    if (prev === null) { prev = v; return; }
    const change = v - prev;
    prev = v;
    const up = Math.max(change, 0), down = Math.max(-change, 0);
    count++;
    if (count <= n) {
      gain += up; loss += down;
      if (count < n) return;
      gain /= n; loss /= n;
    } else {
      gain = (gain * (n - 1) + up) / n;
      loss = (loss * (n - 1) + down) / n;
    }
    out[i] = loss === 0 ? 100 : 100 - 100 / (1 + gain / loss);
  });
  return out;
}

/** MACD: ema(fast) − ema(slow), its ema(signal), and the difference (histogram). */
export function macd(values, fast = 12, slow = 26, signal = 9) {
  const f = ema(values, fast), s = ema(values, slow);
  const line = values.map((_, i) => (f[i] === null || s[i] === null ? null : f[i] - s[i]));
  const sig = ema(line, signal);
  const histogram = line.map((x, i) => (x === null || sig[i] === null ? null : x - sig[i]));
  return { line, signal: sig, histogram };
}

// ---- on bars ({ high, low, close, volume }); a day without a close uses its high–low midpoint ----

const closeOf = (b) => (b.close === null || b.close === undefined ? (b.high + b.low) / 2 : b.close);

/** Average True Range with Wilder's smoothing: the first value averages the first n true ranges (the first bar's
 *  is its high − low), then (prev × (n − 1) + TR) / n. */
export function atr(bars, n = 14) {
  const out = new Array(bars.length).fill(null);
  let sum = 0, prev = null;
  bars.forEach((b, i) => {
    const pc = i > 0 ? closeOf(bars[i - 1]) : null;
    const tr = pc === null ? b.high - b.low : Math.max(b.high - b.low, Math.abs(b.high - pc), Math.abs(b.low - pc));
    if (i < n) {
      sum += tr;
      if (i === n - 1) out[i] = prev = sum / n;
    } else {
      out[i] = prev = (prev * (n - 1) + tr) / n;
    }
  });
  return out;
}

/** A volatility stop under the price: the highest high of the last n bars − k × ATR(n). */
export function volatilityStop(bars, n = 22, k = 3) {
  const a = atr(bars, n);
  return bars.map((_, i) => {
    if (a[i] === null) return null;
    let high = -Infinity;
    for (let j = Math.max(0, i - n + 1); j <= i; j++) high = Math.max(high, bars[j].high);
    return high - k * a[i];
  });
}

/** Anchored VWAP from the first bar on or after date <from>: Σ(typical × volume) ÷ Σ volume, typical = (H+L+C)/3.
 *  Days without volume are left out. <withVolume> of <total> days in the span had volume. */
export function vwap(bars, from) {
  const span = bars.filter((b) => b.date >= from);
  let pv = 0, v = 0, withVolume = 0;
  const points = [];
  for (const b of span) {
    if (!(b.volume > 0)) continue;
    withVolume++;
    pv += ((b.high + b.low + closeOf(b)) / 3) * b.volume;
    v += b.volume;
    points.push({ time: b.date, value: pv / v });
  }
  return { points, withVolume, total: span.length };
}
