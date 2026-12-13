// Position size (milestone 3): how many shares to buy so that a fall to the stop loses the money at risk.

const UNITS = { GBP: '£', USD: '$', EUR: '€' };
const PERIODS = { day: 'daily', week: 'weekly', month: 'monthly' };
const n = (x, digits = 0) => Number(x).toLocaleString('en-GB', { maximumFractionDigits: digits });

/** risk in pounds (or the instrument's own currency); close and stop in the instrument's prices (pence for GBp).
 *  Returns { shares, value, unit, atrs, label } or { error }. */
export function positionSize({ risk, close, stop, currency, atr, period }) {
  if (!(risk > 0)) return { error: 'Enter the money you are prepared to lose (Risk).' };
  if (!(stop < close)) return { error: 'The stop must be below the last close.' };
  const pence = currency === 'GBp';
  const unit = pence ? '£' : UNITS[currency?.toUpperCase()] ?? `${currency} `;
  const toMoney = (x) => (pence ? x / 100 : x);
  const distance = close - stop;
  const shares = Math.floor(risk / toMoney(distance) + 1e-9);
  const value = shares * toMoney(close);
  const atrs = atr > 0 ? distance / atr : null;
  const gap = pence ? `${n(distance, 2)}p` : `${unit}${n(distance, 2)}`;
  const label = `Buy ${n(shares)} share${shares === 1 ? '' : 's'} (${unit}${n(value)}). Risk ${unit}${n(risk)}. `
    + `Stop ${gap} below${atrs === null ? '' : ` = ${n(atrs, 1)} ATRs (${PERIODS[period] ?? period})`}.`;
  return { shares, value, unit, atrs, label };
}
