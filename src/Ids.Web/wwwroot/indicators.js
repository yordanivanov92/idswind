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
