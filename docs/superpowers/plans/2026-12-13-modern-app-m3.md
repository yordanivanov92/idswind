# IDS Charts Milestone 3 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Market health and momentum in the Overview, plus ATR, a volatility stop, position size and
anchored VWAP on the chart.

**Architecture:**
- `/api/summary` rows gain `Momentum`, `NewHigh` and `NewLow`, computed in `Summary.For`.
- Everything else is pure ES modules: `breadth.js` and `risk.js`, plus `vwap` in `indicators.js`, each
  tested with `node --test`.
- These are wired into `overview.js`, `chart.js`, `shapes.js` and `app.js`.

**Tech Stack:** ASP.NET Core minimal API (`Ids.Web`), ES modules, Lightweight Charts 5.3 (vendored), xUnit v3,
node:test, Playwright smoke (`tests/web/smoke.mjs`).

**Spec:** `docs/superpowers/specs/2026-12-13-modern-app-m3-design.md`

## Global Constraints

- **Momentum:** close 21 bars ago ÷ close 252 bars ago − 1, as a %. Null with fewer than 253 closes.
- **New high/low:** the last closed day's high is ≥ the highest high of the 52-week window (low: ≤ the lowest
  low), and the window has more than one bar.
- **ATR:** Wilder, n = 14 for the pane. The volatility stop uses ATR(22) and the highest high of 22 bars, × 3.
- **True range:** a day without a close uses (H+L)/2 as its close.
- **VWAP:** typical price (H+L+C)/3, with C = the midpoint when there is no close. Days without volume (null
  or 0) are left out.
- **Position size:** risk ÷ (last close − stop). Instruments in GBp: pence ÷ 100 = £. Shares are rounded down.
- **No new endpoints.** Text is set with `textContent` only. New settings go into the existing `localStorage`
  state, with defaults (the `loadState` pattern).

## Review Focus

1. **A share in IDS history only** (no volume before 2003): VWAP from 1999 says "no volume", and doesn't draw
   a line from a few days of volume. Rule: if under half the span's bars have volume, it says "partial
   volume" in the drawing label. Test: `vwap_reports_how_much_volume_it_had` (Task 3).
2. **An index in GBP, not GBp, or an ETF in USD.** Size uses the right unit; any other currency shows the
   value in the instrument's own currency. Test: `size_in_pounds_pence_and_other_currencies` (Task 3).
3. **A breadth strip with a group that has no rows yet** (first run): shows "–", not NaN%. Test:
   `breadth_of_an_empty_group` (Task 2).
4. **Rank sorted with a filter on:** the rank is within the group shown, so filtering FTSE 250 re-ranks. Test:
   `rank_is_within_the_rows_shown` (Task 2).
5. **The stop click on the weekly or monthly period:** ATR is per bar of that period. The label says
   "ATRs (weekly)". Test: `stop_distance_in_atrs_names_the_period` (Task 3).

---

### Task 1: Momentum and new highs/lows in the summary (C#)

**Files:**
- Modify: `src/Ids.Web/Summary.cs`
- Test: `tests/Ids.Web.Tests/SummaryTests.cs`

**Interfaces:**
- Produces: `SummaryRow` gains `double? Momentum`, `bool NewHigh` and `bool NewLow`, after `VolumeRatio`.
  JSON: `momentum`, `newHigh`, `newLow`.

- [ ] **Step 1: Write the failing tests:**
  - `Momentum_skips_the_last_month`: on `Rising(300)`, momentum = (close[^22] / close[^253] − 1) × 100;
  - `Momentum_needs_253_closes`: null on `Rising(252)`;
  - `New_high_when_today_tops_the_year`: true on `Rising`, NewLow false;
  - `New_low_when_today_is_the_lowest`: a falling series;
  - `No_new_high_with_one_bar`.
- [ ] **Step 2:** Run `dotnet test tests/Ids.Web.Tests --filter Summary`. Expected: FAIL (compile).
- [ ] **Step 3: Implement it in `Summary.For`.** Use the existing `closed` list and the `year` window.
- [ ] **Step 4:** Run `dotnet test tests/Ids.Web.Tests`. Expected: PASS.
- [ ] **Step 5: Commit:** "IDS Charts: momentum and new 52-week highs/lows in the summary".

### Task 2: Market health strip and momentum rank (Overview)

**Files:**
- Create: `src/Ids.Web/wwwroot/breadth.js`
- Modify: `src/Ids.Web/wwwroot/overview.js`, `app.js`, `index.html`, `app.css`
- Test: `tests/web/breadth.test.mjs`, `tests/web/overview.test.mjs`

**Interfaces:**
- Consumes: Task 1's `momentum`, `newHigh` and `newLow`.
- Produces:
  - `breadth(rows) → { count, above200, above50, advancers, decliners, newHighs, newLows }`. Counts, with
    nulls left out of each count's base: `above200Base` and `above50Base` are given too.
  - `withRank(rows) → rows` with `rank`: a 1–100 percentile of momentum, 100 = strongest, null without
    momentum.

- [ ] **Step 1: Write the failing tests:**
  - `breadth_counts_each_measure_over_rows_that_have_it`;
  - `breadth_of_an_empty_group`: all counts 0, bases 0;
  - `rank_is_within_the_rows_shown`: ranks change when the rows are filtered;
  - `ties_share_a_rank`.
- [ ] **Step 2:** Run `node --test tests/web/breadth.test.mjs`. Expected: FAIL.
- [ ] **Step 3: Implement `breadth.js`.**
  - Overview columns gain *Momentum* (pct, coloured) and *Rank* (number), after *1 year*.
  - The strip sits above the table: one line each for FTSE 100 and FTSE 250:
    `FTSE 100: 62% above 200-day · 55% above 50-day · 61 up / 38 down · 4 new highs · 1 new low`.
    A base of 0 shows `–`.
  - Rank is computed after the filter, so it is within the rows shown.
- [ ] **Step 4:** Run `node --test tests/web/*.test.mjs`. Expected: PASS.
- [ ] **Step 5: Commit:** "IDS Charts: market health strip, momentum and rank".

### Task 3: ATR, volatility stop, position size, anchored VWAP (chart)

**Files:**
- Create: `src/Ids.Web/wwwroot/risk.js`
- Modify: `indicators.js` (`atr`, `vwap`), `chart.js` (ATR pane, stop line), `shapes.js` (`vwap` drawing
  → `seg` shapes), `app.js` (tools *Size* and *VWAP*, the Risk £ box), `index.html`, `app.css`
- Test: `tests/web/indicators.test.mjs`, `tests/web/risk.test.mjs`, `tests/web/shapes.test.mjs`

**Interfaces:**
- Produces:
  - `atr(bars, n) → (number|null)[]`. `bars` are `{high, low, close}`.
  - `volatilityStop(bars, n = 22, k = 3) → (number|null)[]`.
  - `vwap(bars, from) → { points: [{time, value}], withVolume, total }`.
  - `positionSize({ risk, close, stop, currency, atr, period }) → { shares, value, unit, atrs, label } | { error }`.
  - `drawingShapes({type: 'vwap', date}, ctx)`. `ctx` gains `bars`.
  - Indicator state gains `atr: { on: false }` and `vstop: { on: false }`.
  - State gains `risk: 500` (£).

- [ ] **Step 1: Write the failing tests:**
  - `atr_matches_wilder_on_a_known_series`;
  - `atr_uses_the_midpoint_without_a_close`;
  - `volatility_stop_is_highest_high_minus_three_atr`;
  - `vwap_from_a_bar_is_volume_weighted`;
  - `vwap_reports_how_much_volume_it_had`: no volume gives `withVolume = 0` and an empty `points`; partial
    volume gives `withVolume < total / 2`;
  - `size_in_pounds_pence_and_other_currencies`: GBp 250p, stop 230p, risk £500 → 2500 shares, £6,250;
    GBP index → pounds; USD → value in $;
  - `a_stop_at_or_above_the_close_is_an_error`;
  - `stop_distance_in_atrs_names_the_period`;
  - `a_vwap_drawing_becomes_segments_and_none_without_volume`.
- [ ] **Step 2:** Run `node --test tests/web/*.test.mjs`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - **Indicators menu:** `ATR (14)` (own pane) and `Volatility stop`. The stop is drawn as a dotted
    `LineSeries` with `lineType: WithSteps`.
  - **Size tool:** click a price, and the hint line shows the result label, e.g.
    `Buy 2,500 shares (£6,250). Risk £500. Stop 20p below = 1.4 ATRs (daily).` *Size* with no click uses the
    volatility stop. Risk £ is a number box next to it, saved.
  - **VWAP tool:** a click saves `{type:'vwap', date}` in the drawings. The label at its last point reads
    `VWAP from 2026-03-02`, with ` (partial volume)` when that applies. A click on a span with no volume
    saves nothing and the hint says why.
- [ ] **Step 4:** Run `node --test tests/web/*.test.mjs`. Expected: PASS.
- [ ] **Step 5: Commit:** "IDS Charts: ATR, volatility stop, position size, anchored VWAP".

### Task 4: Smoke, docs, finish

**Files:**
- Modify: `tests/web/smoke.mjs`, `windows-setup/MANUAL.md` (IDS Charts section), `README.md`,
  `windows-setup/TESTING.md`

- [ ] **Step 1: Extend the smoke test:**
  - the strip shows both lines;
  - sort by *Rank*: the first row's rank is 100;
  - ATR on adds a pane;
  - a VWAP drawn on a bar with volume survives a reload;
  - a Size click shows "Buy".
- [ ] **Step 2: Write the manual.** One bullet per feature, saying what it is for in plain words (e.g. momentum:
  "shares that rose most over the last year tend to keep doing better for a while; the last month is left
  out because very recent winners often pull back").
- [ ] **Step 3: Run all checks:**
  - `dotnet test`;
  - `node --test tests/web/*.test.mjs`;
  - rebuild IdsTool; smoke on a copy of the bench store;
  - `tools/build-setup.sh && tests/wine/setup.sh`.

  Expected: all pass.
- [ ] **Step 4: Commit and push:** "IDS Charts milestone 3: docs".
- [ ] **Step 5: Review.** Whole-branch review by a fresh agent across both plans (base `521ec98`). Then a fix
  pass, then commit and push.
