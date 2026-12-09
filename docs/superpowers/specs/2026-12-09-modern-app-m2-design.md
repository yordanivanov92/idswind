# IDS Charts milestone 2: design

Date: 2026-12-09. Status: the user said "proceed with the next modernisation steps", so the
scope and the how are the builder's calls (listed in §5). Builds on
`2026-12-09-modern-app-design.md` (milestone 1).

## 1. Intent

The client uses IDS Charting for a daily overview of UK markets. Milestone 1 gave them modern
charts. Milestone 2 adds three things:
- the overview itself, standing in for IDS's *General Summaries*;
- IDS's Comparative and Relative charts;
- pictures and printing.

## 2. Goals

1. **Market overview.** A table of every followed instrument, built from the store's daily prices.
   - Columns:
     - last close and its date;
     - change over 1 day, 1 week (5 bars), 1 month (21), year to date, and 1 year (252);
     - 52-week high and low, and the distance from the high (%);
     - RSI(14);
     - position against the 50-day and 200-day averages (%);
     - volume against its 20-day average (×).
   - Sorted by clicking a column heading, filtered by group and by name. Clicking a row opens
     its chart.
2. **Groups.** Every instrument is in one of: *Indices*, *FTSE 100*, *FTSE 250*, *ETFs*, or *Other*
   (no longer in an index, or not known). Membership comes from the service's latest
   constituent list (store meta `universe.last`). Groups are used by the instrument list and the
   overview.
3. **Compare** (IDS Comparative / Relative).
   - **Compare with:** any instrument, drawn on the same chart as a line. Its percentage change
     from the first bar in view is scaled to the main instrument's price at that bar. It is
     recomputed as the view moves.
   - **Relative strength:** main ÷ compared instrument, close to close, in its own pane, scaled
     to 100 at the first common bar.
   - The two series are aligned on common dates; a date only one of them has is skipped.
4. **Save picture** (PNG of the chart, with title and date) and **Print** (the chart and its
   title, without the side bar and toolbars).
5. **Drawings limit in bytes:** 256 KB of UTF-8, not characters.

## 3. Non-goals

- IDS's Currency and Currency-convert chart types. The followed list has no currencies.
- IDS's Pattern. Its meaning is not known yet, so the client should say what they use it for.
- Alerts and watchlists. These may come in milestone 3.
- Several Windows users on one PC, each with their own IDS Charts: one port is shared.

## 4. API

| Endpoint | Returns |
|---|---|
| `GET /api/instruments` | adds `group`: "Indices", "FTSE 100", "FTSE 250", "ETFs" or "Other" |
| `GET /api/summary` | one row per instrument (§2.1); null where there is not enough history |

The summary is computed from the last 420 calendar days of each instrument's store bars (held
days left out, bad prints trimmed). It is cached until the store's last daily date or held-day
count changes.

## 5. Calls made by the builder

- The overview is a second view of the same page (*Charts* / *Overview* tabs). It is not a
  separate page.
- Year to date is measured from the last close of the previous calendar year.
- Comparison uses closes. Days from IDS's own history have only high and low, so their midpoint
  is used.
- The picture uses Lightweight Charts' `takeScreenshot()`, with the title drawn on top. Printing
  uses a print style sheet.

## 6. Testing

- C#:
  - summary maths on a hand-made series: changes, 52-week high/low, RSI against the JS
    reference values, averages, volume ratio;
  - groups from a `universe.last` meta;
  - the drawings byte limit.
- JS (`node --test`): `compareSeries` (alignment, scaling to the first visible bar) and
  `relativeStrength`.
- Smoke test:
  - open the overview, sort by 1-year change, click a row, and the chart opens;
  - compare with the FTSE 100 and check the relative pane;
  - save a picture (a PNG download).
