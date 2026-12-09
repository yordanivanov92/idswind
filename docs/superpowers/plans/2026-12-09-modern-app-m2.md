# IDS Charts milestone 2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** market overview, groups, compare and relative strength, picture and print, and the
drawings byte limit.
**Spec:** `docs/superpowers/specs/2026-12-09-modern-app-m2-design.md`

## Review Focus

1. **An instrument with fewer than 252 or 200 bars** (new instruments have 12 months). The
   1-year change, the 200-day average and the 52-week high/low are null or use what is there,
   and are never wrong.
2. **No `universe.last` meta** (the first run before Wikipedia answered). Everything goes in
   *Other*, except indices and ETFs, which go by kind.
3. **Comparing with an instrument with fewer bars or gaps.** Only common dates are used, and no
   line is drawn before the compared instrument starts.
4. **A summary request during an update.** It stays consistent: one store lock, and the cache is
   keyed on the last date.
5. **Printing in dark mode.** Black on white.

### Task 1: Groups and summary (C#)
- `src/Ids.Web/Groups.cs`:
  - `static IReadOnlyDictionary<string,string> Groups.FromStore(PriceStore)`
  - `static string Groups.Of(Instrument, IReadOnlyDictionary<string,string> sources)`
- `src/Ids.Web/Summary.cs`:
  - `record SummaryRow(string Symbol, string Name, string Group, DateOnly? Date, decimal? Close, double? Day, double? Week,
    double? Month, double? Ytd, double? Year, decimal? High52, decimal? Low52, double? FromHigh, double? Rsi,
    double? VsSma50, double? VsSma200, double? VolumeRatio)`
  - `static SummaryRow Summary.For(Instrument, string group, IReadOnlyList<Bar> bars)`
- Endpoints: `group` on instruments; `/api/summary` (cached on the max last date plus the held
  count).
- Tests (`tests/Ids.Web.Tests/SummaryTests.cs`):
  - `Changes_highs_and_averages_from_a_known_series`
  - `Short_history_gives_nulls_not_wrong_numbers`
  - `Rsi_matches_wilder`
  - `Groups_follow_the_constituent_list`
  - `Without_a_constituent_list_stocks_are_other`
  - `Summary_endpoint_lists_every_instrument`
  - `Drawings_limit_counts_bytes`

### Task 2: Compare and relative strength (JS)
- `wwwroot/compare.js`:
  - `alignCloses(a, b)` → `[{date, a, b}]` on common dates (midpoint when there is no close);
  - `compareLine(aligned, fromIndex)` → b's % change since fromIndex, on a's price;
  - `relativeStrength(aligned)` → `100·(a/b)/(a0/b0)`.
- Page: a *Compare with* search box (datalist) and a *Relative strength* checkbox. Recompute the
  compare line on visible-range change, and keep it in `localStorage`.
- Tests: `tests/web/compare.test.mjs`.

### Task 3: Overview tab, picture, print
- Page: *Charts* / *Overview* tabs, the overview table (sortable, group filter, name filter,
  coloured changes, row click opens the chart), *Save picture* (PNG download) and *Print*
  (`@media print`).
- Smoke test extended.

### Task 4: Docs and finish
- Manual (IDS Charts section: overview, compare, picture/print), README, TESTING step. Full
  tests, setup bench, review, push.
