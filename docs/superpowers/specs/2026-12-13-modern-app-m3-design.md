# IDS Charts milestone 3: modern techniques, design

Date: 2026-12-13. Status: approved by the user ("sounds right" to the builder's proposal). Builds on milestones
1 and 2 (`2026-12-09-modern-app-design.md`, `2026-12-09-modern-app-m2-design.md`).

## Intent

The client works with Gann analysis on UK shares, and uses IDS for a daily look at the market. Milestone 3
adds a few well-established modern techniques that fit that way of working:
- a measure of the market's breadth;
- momentum;
- volatility-based risk and position sizing;
- anchored VWAP from a chosen high or low.

## Goals

1. **Market health (Overview).** A strip above the table for FTSE 100 and FTSE 250, each showing:
   - the % of shares above their 200-day average, and above their 50-day average;
   - today's advancers and decliners;
   - how many made a new 52-week high or low today (today's high is the highest high of the last 52 weeks,
     or today's low the lowest low).
2. **Momentum (Overview).** A *Momentum* column: the 12-month change, leaving out the last month
   (close 21 bars ago ÷ close 252 bars ago − 1). A *Rank* column puts it as a percentile, 100 = strongest,
   among the shares in the group shown.
3. **Volatility on the chart (Indicators menu).**
   - **ATR(14)** in its own pane. Wilder's average of the true range; a day without a close uses its midpoint.
   - **Volatility stop:** the highest high of the last 22 bars − 3 × ATR(22), drawn as a stepped line under
     the price.
4. **Position size (toolbar).** A *Size* tool. Click a stop price on the chart, or use the volatility stop.
   With *Risk £* (saved) it shows:
   - shares to buy = risk ÷ (last close − stop);
   - their value;
   - the stop distance in ATRs.

   UK prices are in pence (currency GBp), so pence are converted to pounds. If the stop is not below the last
   close, it says so.
5. **Anchored VWAP (toolbar).** A *VWAP* tool. Click a bar, and the volume-weighted average price from that bar
   to today is drawn: Σ(typical price × volume) ÷ Σ volume, where typical price = (H+L+C)/3.
   - Days without volume are left out. If the whole span has none, it says so (IDS history before 2003, and
     some indices).
   - Saved with the other drawings, and deleted with *Delete*.

## Non-goals

AI price forecasts, automatic trading, intraday charts, portfolio tracking, alerts (milestone 4 at the
earliest).

## Approaches

- **Chosen:** compute on the page, from the bars and the overview rows already served. Momentum and the
  new-high/low flags are computed server-side in `Summary` (they need the 52-week window it already has).
  The page computes the rest. This adds no new endpoints except fields on `/api/summary`.
- **Considered:** a server-side indicators API. Not needed for this many bars, and it would duplicate the
  JS indicators.

## Testing

- **C#:** momentum, and the new high/low flags, on hand-made series.
- **JS (`node --test`):** ATR, the volatility stop, position size (pence and pounds, a stop above the close),
  anchored VWAP (no volume, partial volume), and breadth counts from overview rows.
- **Smoke test:** the strip shows, sort by *Rank*, the ATR pane, a VWAP drawn and reloaded, and a size
  shown after a stop click.

## Left to the builder

Colours, the exact strip layout, and how the VWAP line is drawn (overlay shape or series), as long as
*Delete* removes it.
