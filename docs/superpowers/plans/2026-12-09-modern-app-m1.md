# IDS Charts milestone 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** a local web app, served by IDS Price Service, that charts every followed instrument
with long history, shows the client's saved IDS analyses, and offers Gann tools and indicators.

**Architecture:**
- A new `Ids.Web` library (ASP.NET Core minimal API plus an embedded static page) reads the price
  store, the classic tables and `drawings.db`.
- The tray app and `IdsTool web` host it on `127.0.0.1:18732`.
- The page is plain ES modules with vendored Lightweight Charts 5.

**Tech Stack:** .NET 10, ASP.NET Core, Microsoft.Data.Sqlite, xUnit v3; JavaScript (ES2022,
`node --test`); Lightweight Charts 5.3; Playwright (pre-installed) for the end-to-end smoke test.

**Spec:** `docs/superpowers/specs/2026-12-09-modern-app-design.md`

## Global Constraints

- Listen on `127.0.0.1` only. Default port 18732, configurable through `ServiceSettings.WebPort`.
- Read-only access to the price store and the classic tables. The app's own data goes only in
  `drawings.db`, next to `prices.db`.
- No external network from the page: every script and style is served by the host.
- Lightweight Charts' attribution logo stays on, and its LICENSE is vendored with it.
- Dates in the API are `yyyy-MM-dd` strings, and prices are JSON numbers.

## Review Focus

1. **An instrument with no store bars yet, such as a newly added ETF.** `/api/bars` returns
   `[]`, and the page shows "No prices yet" (Task 1 test `No_bars_gives_an_empty_list`).
2. **The original IDS folder, before the first write.** The old history is left out rather
   than shown at the unadjusted level (Task 1 test `Original_ids_history_is_left_out_until_joined`).
3. **A saved analysis that does not decode.** It is listed with "cannot be shown", without
   failing the request (Task 2 test).
4. **A drawings PUT over 256 KB, or one that is not JSON.** Rejected with 413/400, and the
   stored drawings are untouched (Task 3 test).
5. **The live-quote function throws or Yahoo is down.** `/api/today` returns 204, never 500
   (Task 3 test).

---

### Task 1: `Ids.Web` skeleton, instruments and bars

**Files:** create `src/Ids.Web/{Ids.Web.csproj, IdsWebHost.cs, WebOptions.cs, PriceSeries.cs}`;
create `tests/Ids.Web.Tests/` (xUnit v3, referencing Ids.Web and the Ids.Classic.Tests helpers
by copying the small fake-free fixtures it needs); add both to the solution.

**Interfaces (produces):**
- `public sealed record WebOptions(string StorePath, string? IdsFolder, string? MappingPath,
  int Port = 18732, Func<string, CancellationToken, Task<Quote?>>? LiveQuote = null)`
- `public static class IdsWebHost { Task<WebApplication> StartAsync(WebOptions o, CancellationToken ct) }`.
  The bound port can be read from `app.Urls`; port 0 means a free port, used in tests.
- `public static class PriceSeries`:
  - `IReadOnlyList<Bar> Daily(PriceStore store, IClassicDatabase? ids, Instrument i)`;
  - `IReadOnlyList<Bar> Aggregate(IReadOnlyList<Bar> daily, Period p)`.

  Here `Bar(DateOnly Date, decimal? Open, decimal High, decimal Low, decimal? Close, long? Volume)`
  and `enum Period { Day, Week, Month }`.

- [ ] **Tests:**
  - `Instruments_are_found_by_name_or_symbol` (case-insensitive, at most 50);
  - `Daily_bars_leave_out_held_days_and_trim_bad_prints`;
  - `Old_ids_history_is_joined_before_the_store` (written folder, History.Updated 2026: the old
    days come first, midpoint open/close, no volume, repeats dropped);
  - `Original_ids_history_is_left_out_until_joined`;
  - `Weeks_and_months_aggregate_ohlcv` (Monday and first-of-month keys);
  - `No_bars_gives_an_empty_list`;
  - `Unknown_symbol_is_404`.

  Run the HTTP tests against a host on port 0 with a temporary store.
- [ ] Implement, then run `dotnet test tests/Ids.Web.Tests`; it passes.
- [ ] Commit: "Ids.Web: instruments and price series API".

### Task 2: Saved analyses: decode and API

**Files:** modify `src/Ids.Classic/Analyses/AnalysisStream.cs` (add `Decode`); create
`src/Ids.Classic/Analyses/AnalysisDrawing.cs`; add a `folders.DB` read to `FileClassicDatabase`
(`IReadOnlyDictionary<short,string> Folders()`); add the `/api/analyses/{symbol}` endpoint.

**Interfaces:**
- `AnalysisDrawing(int Period, double ReferencePrice, DateOnly DisplayUpto,
  IReadOnlyList<AnchorDrawing> Anchors, IReadOnlyList<NoteDrawing> Notes)`;
- `AnchorDrawing(DateOnly Date, double Price, IReadOnlyList<AngleDrawing> Angles,
  IReadOnlyList<PercentDrawing> Percents, IReadOnlyList<RetraceDrawing> Retraces, IReadOnlyList<CycleDrawing> Cycles)`;
- `AngleDrawing(int Periods, int Points, int Unit, DateOnly? Until)`, `PercentDrawing(double Percent, DateOnly? Until)`,
  `RetraceDrawing(double Ratio, double From, double To)`, `CycleDrawing(int Value, int Unit)`,
  `NoteDrawing(DateOnly Date, double Price, IReadOnlyList<string> Lines)`.
- `static AnalysisDrawing? AnalysisStream.Decode(byte[] stream)` uses the same grammar as
  `Rescale`, sharing one walker.
- API item: `{window, folder, title, description, saved, drawing | null}`.

- [ ] **Tests** (`tests/Ids.Classic.Tests/AnalysisStreamTests.cs`, reusing `Sample()`):
  - `Decode_reads_every_object_of_the_sample` (anchor 503 with angle 1/24/unit 3, percent 12.5,
    retracement 0.5/628/835.25; note 29.2 with two lines);
  - `Decode_refuses_what_rescale_refuses`.

  API test: `Analyses_lists_undecodable_ones_without_a_drawing`.
- [ ] Implement; the tests pass. Commit.

### Task 3: Drawings and today's bar

**Files:** create `src/Ids.Web/DrawingsStore.cs`, a SQLite table
`drawings(symbol TEXT PRIMARY KEY, json TEXT NOT NULL, saved TEXT NOT NULL)`; add the endpoints.

- [ ] **Tests:**
  - `Drawings_round_trip`;
  - `Oversized_or_invalid_drawings_are_rejected_and_the_old_ones_kept` (413 and 400);
  - `Today_is_204_when_the_quote_fails_or_is_not_today`;
  - `Today_returns_the_live_bar`.
- [ ] Implement; the tests pass. Commit.

### Task 4: The page: chart, search, periods, indicators

**Files:**
- create `src/Ids.Web/wwwroot/{index.html, app.css, app.js, chart.js, indicators.js}`;
- vendor `src/Ids.Web/wwwroot/vendor/lightweight-charts.standalone.production.js` and its
  `LICENSE` (from npm `lightweight-charts@5.3.0`);
- embed `wwwroot` (`EmbeddedResource` plus `ManifestEmbeddedFileProvider`);
- add `tests/web/indicators.test.mjs`.

- [ ] **Indicator tests** (`node --test tests/web`):
  - `sma([1..5],3)` = `[null, null, 2, 3, 4]`;
  - `ema` seeded with the SMA;
  - `bollinger` middle = SMA, bands ±k·σ (population σ);
  - `rsi` with Wilder smoothing, against a hand-computed 14-period example;
  - `macd` line, signal and histogram lengths aligned.
- [ ] Implement `indicators.js` (pure). The page:
  - search box with grouped list (Indices / FTSE 100 / FTSE 250 / ETFs / Other);
  - chart with candle / OHLC bar / high–low toggle;
  - Day / Week / Month;
  - volume pane;
  - crosshair legend;
  - indicator menu (SMA, EMA, Bollinger, RSI, MACD; with periods);
  - remembers the last state in `localStorage`;
  - live bar polled every 60 s when `/api/today` gives one.
- [ ] Commit.

### Task 5: Gann tools and the saved analyses overlay

**Files:** create `src/Ids.Web/wwwroot/gann.js` (pure geometry) and `drawings.js` (primitives and
tools); add `tests/web/gann.test.mjs`.

- [ ] **Geometry tests:**
  - `anglePriceAt(anchor, points, periods, barsSince)`;
  - `fanAngles(scale)` gives 1x8, 1x4, 1x3, 1x2, 1x1, 2x1, 3x1, 4x1, 8x1;
  - `retraceLevels(a, b)` gives eighths plus thirds;
  - `cycleDates(start, every, count)`;
  - `barsBetween(dates, d1, d2)` for day, week and month.
- [ ] **Implement the tools:**
  - angle fan (click a pivot; up/down from the drag direction; the scale from the toolbar, by
    default the instrument's median weekly range / 1 bar);
  - retracement (two clicks);
  - cycles (click; every N bars, from the toolbar);
  - line (click);
  - select and delete;
  - save through `PUT /api/drawings`.
- [ ] **Implement the saved-analyses panel:** a checkbox per analysis (folder, title, saved
  date). The overlay is drawn with the spec's §6.4 rules, and dashed where approximate.
- [ ] Commit.

### Task 6: Hosting, end-to-end smoke test, docs

**Files:**
- `src/IdsTool/WebCommand.cs` (`IdsTool web --store <prices.db> [--ids <folder>] [--mapping ..] [--port 18732]`);
- `src/IdsPriceService/TrayApp.cs`: start the host after the store opens; **Open charts** menu
  item; **double-click** opens charts;
- `UserSetup.CreateShortcuts`: an "IDS Charts" Start menu shortcut to `IdsPriceService.exe --charts`,
  which opens the browser at the URL. When run with `--charts` and the tray app isn't running,
  the exe starts it first.
- `ServiceSettings.WebPort`;
- `tests/web/smoke.mjs` (Playwright: `IdsTool web` on a fixture store built by the test);
- README, MANUAL ("IDS Charts" section), TESTING (one step).

- [ ] The smoke test:
  - search "Barc", open the chart, switch to Week, turn on RSI;
  - draw a fan, reload the page, and the fan is still there;
  - take screenshots for review.
- [ ] `dotnet test`, `node --test tests/web` and the smoke test all pass. Commit and push.
