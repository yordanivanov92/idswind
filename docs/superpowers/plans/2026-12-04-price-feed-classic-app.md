# IDS Price Service (phase A) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a free, Yahoo-fed Windows tray service that keeps IDS Charting V2's
Paradox price tables current for the FTSE 100, the FTSE 250, their constituents and a list
of ETFs, and feeds today's prices to the program's "Price Tails" option.

**Architecture:**
- A platform-neutral core (`Ids.Core`): provider, SQLite store, universe, series maths and
  sync engine.
- A classic layer (`Ids.Classic`): Paradox reading and blob/layout logic, behind
  `IClassicDatabase`.
- A BDE-backed writer (`Ids.Classic.Bde`), plus a live-price bridge (`Ids.Bridge`).
- All of it hosted by a WinForms tray app (`IdsPriceService`) and a CLI (`IdsTool`) used
  for spikes and the Wine bench.
- Unit tests run on Linux. Anything touching BDE or the old program runs on the Wine
  bench.

**Tech Stack:**
- .NET 10 (SDK 10.0.115), C#, x86 (`win-x86`).
- Self-contained **folder** publish. This deliberately departs from spec §7.1
  ("single-file"): single-file builds fail under Wine with "Incorrect alignment", and one
  build for the bench and for release is simpler.
- `Ids.*` libraries and `IdsTool` target `net10.0`; `IdsTool` runs on Linux for read/probe
  commands and is published `win-x86` for the Wine bench. `IdsPriceService` targets
  `net10.0-windows`.
- Logging: components take a `Serilog.ILogger`.
- Libraries: WinForms (tray), Microsoft.Data.Sqlite, AngleSharp (Wikipedia HTML),
  Serilog + Serilog.Sinks.File, xunit.v3.
- Test bench: Wine 9 + BDE 5.2 + IdsWinV2.

**Spec:** `docs/superpowers/specs/2026-12-04-price-feed-classic-app-design.md`

## Global Constraints

**Data and network**
- Data source: Yahoo Finance `https://query1.finance.yahoo.com/v8/finance/chart/{symbol}`
  only. No paid services and no API keys.
- Request rate: about 1 request/second. Retries use back-off. One failing instrument never
  stops the others.
- Universe:
  - `^FTSE`, `^FTMC`;
  - current FTSE 100 and FTSE 250 constituents from English Wikipedia, refreshed weekly
    (leavers stay in the universe);
  - ETFs from an editable list, defaulting to `ISF.L, VMID.L, CSPX.L, VWRL.L, IGLT.L, SGLN.L`.
- History depth:
  - instruments linked to an existing IDS instrument: from the day after their last stored
    date (Oct 2003);
  - new instruments: the last 12 months.

**Prices and calendar**
- Prices are split-adjusted (Yahoo convention, matching IDS). Units are as quoted: GBp,
  index points, USD for USD ETFs.
- Joining the old history at 2003: old history × the median (Yahoo/old) ratio over the
  overlap. The link is accepted only if every overlap day is within 2% of the median;
  otherwise the instrument is treated as new.
- Corporate action (new split or consolidation detected): re-fetch and rewrite the whole
  history.
- Sanity checks:
  - zero or negative price → reject;
  - daily move > 50% → corporate-action check; if none is found, hold the day back.
  - Held days are compared against re-fetched history, never against the last accepted
    price.
- Calendar: dates are Europe/London. The daily run is at 17:30 London time on weekdays, plus
  catch-up at start-up. Today's bar is final only after 16:35 London time.

**Classic database**
- Classic encoding: int32 little-endian `(low, high)` pairs, value = round(price × 10000).
  - Slots: one per weekday (holidays included) from `Started`, one per week keyed by
    Monday, one per calendar month.
  - Gaps repeat the previous pair.
  - Recent windows: 30 slots each (240 bytes) in `History.DB`.
- Classic paths: `C:\IDSWin\Shared\`, `C:\IDSWin\Private.V20\`. `IdsWinV2.exe` is never
  modified.
- Backups: a zip of `Shared\` and `Private.V20\` before every write session; keep the last
  10.
- Until the real-Windows test confirms BDE locking, classic writes run only while no
  `IdsWinV2` process is running.
- Starting-data check before the first classic write: every `History.DB` row has `Updated`
  ≤ 2003-10-03; otherwise stop.

**Service host**
- Store: `%LOCALAPPDATA%\IDS Price Service\prices.db`.
- Logs: `%LOCALAPPDATA%\IDS Price Service\logs\` (rolling).
- ETF list: `%LOCALAPPDATA%\IDS Price Service\etfs.txt`.
- Tray:
  - icon states: green = up to date; amber = updating or partial failure; red = the last
    daily run failed, or Yahoo has been unreachable for more than 1 day;
  - menu: Update now, Self-test, Export logs, Edit ETF list, Open log, Exit;
  - autostart via the HKCU `Run` key.
- Price Tails registry, `HKCU\Software\Investment Data Services\Charting Software\Version 2.0`:
  - `Price Tails` = DWORD 1 (required, or charts are blank);
  - `Use DDE or Internet`, `DDEServerHostAddress` and `Symbols Type` are set per the S3
    outcome;
  - uninstall restores the previous values.
- Live quotes are cached for 5 minutes per symbol.

**Repository**
- The client's data is never committed. Tests needing it read `IDS_DATA_DIR` (default
  `.local/idswin`, gitignored) and skip if it is absent.

## Review Focus

1. **Run before the close.** The PC starts at 10:00 and the catch-up run happens. Only
   sessions up to yesterday may be written; today's partial bar must not be stored as final.
   Test in Task 9: `Daily_run_before_close_writes_only_up_to_previous_session`.
2. **Clock changes.** Yahoo daily timestamps around BST/GMT changes (07:00Z in summer, 08:00Z
   in winter) must map to the same London date. Test in Task 3:
   `Daily_timestamps_map_to_London_dates_across_DST`.
3. **PC off for weeks.** A catch-up spanning several weeks and a month end must roll the
   30-slot daily, weekly and monthly windows correctly without losing or duplicating slots.
   Test in Task 7: `Relayout_after_three_week_gap_across_month_end_is_contiguous`.
4. **Odd tickers.** Wikipedia EPICs with dots (`BT.A`, `BP.`, `RR.`) must map to Yahoo
   symbols (`BT-A.L`, `BP.L`, `RR.L`). Test in Task 4: `Epic_to_yahoo_handles_dots`.
5. **Pence/pounds glitches.** Yahoo LSE bars occasionally arrive in pounds instead of pence
   (×0.01) or the reverse, with no split event. They must be held back, not written. Test in
   Task 9: `Pence_pound_glitch_without_split_is_held_back`.

---

## File Structure

```
IdsPriceService.sln
Directory.Build.props                 # net10.0, LangVersion latest, Nullable, ImplicitUsings
.gitignore                            # bin/ obj/ .local/ out/
config/mapping.csv                    # reviewed Yahoo↔IDS links (Task 8)
src/Ids.Core/
  Model/Models.cs                     # Instrument, DailyBar, IntradayBar, SplitEvent, Quote, HighLow, DailyHistory
  Time/LondonCalendar.cs              # London dates, weekdays, session completeness
  Series/SeriesMath.cs                # weekday fill, weekly/monthly aggregation, overlap ratio, rescale
  Providers/IPriceProvider.cs
  Providers/YahooProvider.cs          # HTTP + JSON parsing + rate limit/retry
  Store/PriceStore.cs                 # SQLite
  Universe/Universe.cs                # WikipediaConstituents, EpicToYahoo, EtfList, UniverseBuilder
  Mapping/MappingFile.cs              # load config/mapping.csv
  Sync/SyncEngine.cs                  # backfill, daily, corporate actions, sanity, IClassicSink
src/Ids.Classic/
  Paradox/ParadoxTable.cs             # read-only Paradox 7 parser (port of tools/paradox/px.py)
  Prices/PriceBlob.cs                 # encode/decode pairs
  Prices/ClassicLayout.cs             # main block + 30-slot windows + stats
  Db/ClassicRows.cs                   # row records
  Db/IClassicDatabase.cs
  Db/FileClassicDatabase.cs           # read-only implementation (Linux tests, verification)
  ClassicAdapter.cs                   # IClassicSink implementation
  Safety/StartingDataCheck.cs
  Safety/BackupService.cs
src/Ids.Classic.Bde/
  BdeNative.cs                        # P/Invoke declarations (IDAPI32.DLL, stdcall)
  BdeClassicDatabase.cs               # IClassicDatabase over BDE
src/Ids.Bridge/
  PriceTailsServer.cs                 # TcpListener minimal HTTP (or DDE per S3)
  PriceTailsFormatter.cs              # response format from docs/spikes/S3-price-tails.md
  LiveQuoteCache.cs
src/IdsTool/Program.cs                # CLI: verify-start, build-mapping, bde-smoke, sync, layout-probe
src/IdsPriceService/                  # WinForms tray app
  Program.cs  TrayApp.cs  Scheduler.cs  ProcessGuard.cs  SelfTest.cs  LogExport.cs  Autostart.cs
tests/Ids.Core.Tests/  tests/Ids.Classic.Tests/  tests/Ids.Bridge.Tests/  tests/IdsPriceService.Tests/
tests/fixtures/yahoo/*.json           # small recorded Yahoo responses
tests/fixtures/wikipedia/*.html       # saved constituent pages
tests/wine/README.md  tests/wine/bench.sh  tests/wine/e2e.sh
docs/spikes/S1-classic-format.md  S2-bde-writes.md  S3-price-tails.md  S4-folders.md
win11-setup/ (modified in Task 13)
```

---

### Task 1: Solution scaffold, Paradox reader and price blob codec

**Files:**
- Create:
  - `IdsPriceService.sln`, `Directory.Build.props`, `.gitignore`
  - `src/Ids.Classic/Ids.Classic.csproj`, `src/Ids.Classic/Paradox/ParadoxTable.cs`
  - `src/Ids.Classic/Prices/PriceBlob.cs`, `src/Ids.Core/Model/Models.cs`
- Test: `tests/Ids.Classic.Tests/ParadoxTableTests.cs`, `tests/Ids.Classic.Tests/PriceBlobTests.cs`

**Interfaces:**
- Produces:
  - `ParadoxTable.Open(string dbPath) -> ParadoxTable`
  - `ParadoxTable.Fields -> IReadOnlyList<(string Name, char Type, int Size)>`
  - `ParadoxTable.Records() -> IEnumerable<IReadOnlyDictionary<string, object?>>`, where
    alpha → `string?`, D → `DateOnly?`, N/$ → `double?`, S/I/+ → `int?`, @ → `DateTime?`,
    B/M → `byte[]?` (read from the `.MB`).
  - `record HighLow(DateOnly Date, decimal Low, decimal High)` in `Ids.Core.Model`
  - `PriceBlob.Decode(byte[] blob) -> (int Low, int High)[]`
  - `PriceBlob.Encode(IReadOnlyList<(int Low, int High)> pairs) -> byte[]`
  - `PriceBlob.ToRaw(decimal price) -> int` (round half away from zero of price × 10000)
  - `PriceBlob.FromRaw(int raw) -> decimal`

- [ ] **Step 1: Scaffold the solution.**
  - Projects: `Ids.Core`, `Ids.Classic` (refs Core), `Ids.Classic.Tests` (xunit.v3).
  - `Directory.Build.props` sets `TargetFramework net10.0`, `Nullable enable`,
    `ImplicitUsings enable`.
  - Copy the client data for local tests: `mkdir -p .local && cp -r <extracted idswin> .local/idswin`.
- [ ] **Step 2: Write the failing tests.** They use `IDS_DATA_DIR` (default
  `.local/idswin`) and skip if it is absent.

```csharp
[Fact] public void Reads_history_row_for_Barclays() {
    var t = ParadoxTable.Open(Path.Combine(Data, "shared/History.DB"));
    var r = t.Records().Single(x => (string?)x["Market"] == "LO,0001");
    Assert.Equal("Barclays Bank PLC (TO)", r["Title"]);
    Assert.Equal(new DateOnly(1980,1,1), r["Started"]);
    Assert.Equal(new DateOnly(2003,10,3), r["Updated"]);
    Assert.Equal(100.0, r["Factor"]);
    Assert.Equal(240, ((byte[])r["Days"]!).Length);
}
[Fact] public void Symbols_table_has_reuters_symbol() { /* LO,0001 -> "BARC.L"; MS,0002 -> ".FTSE" */ }
[Fact] public void Decodes_FTSE_daily_blob() {
    var row = DataRow("shared/MS_DATA.DB", "MS,0002");
    var pairs = PriceBlob.Decode((byte[])row["Days"]!);
    Assert.Equal(5404, pairs.Length);
    Assert.Equal(8525000, pairs[0].Low);
    Assert.Equal((42840000, 43150000), pairs[5403]);   // 2003-09-18: 4284 / 4315
}
[Fact] public void Encode_decode_round_trips_every_blob_byte_for_byte() {
    // for every row of every shared/*_DATA.DB and each of Days/Weeks/Months:
    // trim to a multiple of 8 bytes, then Encode(Decode(b)) equals the trimmed b
}
[Fact] public void ToRaw_rounds_to_nearest() { Assert.Equal(40913000, PriceBlob.ToRaw(4091.3m)); Assert.Equal(4670000, PriceBlob.ToRaw(467.00004m)); }
```

- [ ] **Step 3: Run the tests.** `dotnet test tests/Ids.Classic.Tests`. Expected: compile
  failure / FAIL.
- [ ] **Step 4: Implement `ParadoxTable` and `PriceBlob`.**
  - `ParadoxTable` ports `tools/paradox/px.py`:
    - the header field-info offset is 0x78 when version ≥ 5 and file type is 0 or 2,
      otherwise 0x58;
    - the table-name length is 261 when version ≥ 0x0C, otherwise 79;
    - BLOB pointer: the last 10 bytes are offset/length/modnum; index 0xFF means a single
      blob block with data at +9; otherwise the 5-byte pointer table sits at block+12;
    - numbers: flip the sign bit if set, else invert all bytes.
- [ ] **Step 5: Run the tests.** Expected: PASS.
- [ ] **Step 6: Commit.** `git commit -m "feat: Paradox reader and price blob codec"`

---

### Task 2: London calendar and series maths

**Files:**
- Create: `src/Ids.Core/Time/LondonCalendar.cs`, `src/Ids.Core/Series/SeriesMath.cs`
- Test: `tests/Ids.Core.Tests/LondonCalendarTests.cs`, `tests/Ids.Core.Tests/SeriesMathTests.cs`

**Interfaces:**
- Consumes: `HighLow`
- Produces:
  - in Models.cs: `record DailyBar(DateOnly Date, decimal? Open, decimal High, decimal Low, decimal? Close, long? Volume)`
  - `LondonCalendar.ToLondonDate(DateTimeOffset t) -> DateOnly` (TZ "Europe/London")
  - `LondonCalendar.Weekdays(DateOnly from, DateOnly to) -> IEnumerable<DateOnly>`
  - `LondonCalendar.LastCompletedSession(DateTimeOffset now) -> DateOnly`: today if it is
    a weekday and the London time is ≥ 16:35, else the previous weekday.
  - `LondonCalendar.MondayOf(DateOnly d) -> DateOnly`
  - `LondonCalendar.MonthKey(DateOnly d) -> DateOnly`: the **first weekday** of d's month.
    This is the classic monthly key (FTSE `Monthly from` = 2002-12-02, `Monthly upto` =
    2005-05-02).
  - `SeriesMath.FillWeekdays(IReadOnlyList<DailyBar> bars, DateOnly from, DateOnly to) -> List<HighLow>`:
    one entry per weekday; a missing day repeats the previous one. A gap before the first
    bar uses the first bar.
  - `SeriesMath.Weekly(IReadOnlyList<HighLow> weekdays) -> List<HighLow>` (Date = Monday;
    low = min, high = max)
  - `SeriesMath.Monthly(IReadOnlyList<HighLow> weekdays) -> List<HighLow>` (Date =
    `MonthKey`)
  - `SeriesMath.OverlapRatio(IReadOnlyList<HighLow> oldSeries, IReadOnlyList<HighLow> newSeries) -> (decimal Ratio, bool Consistent, int Days)`:
    the median of new.mid / old.mid over common dates, where mid = (low + high) / 2.
    Consistent means every day is within 2% of the median and Days ≥ 5.
  - `SeriesMath.Scale(IReadOnlyList<HighLow> s, decimal ratio) -> List<HighLow>`

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public void Last_completed_session_rules() {
    Assert.Equal(new DateOnly(2026,12,3), LondonCalendar.LastCompletedSession(Lon(2026,12,4,10,0)));  // Fri morning -> Thu
    Assert.Equal(new DateOnly(2026,12,4), LondonCalendar.LastCompletedSession(Lon(2026,12,4,16,35)));
    Assert.Equal(new DateOnly(2026,12,4), LondonCalendar.LastCompletedSession(Lon(2026,12,7,9,0)));   // Mon morning -> Fri
}
[Fact] public void Fill_repeats_previous_day_over_holidays() {
    // bars on 2002-12-24 (3923,3958) and 2002-12-27 (3822,3944); 25th and 26th equal the 24th
}
[Fact] public void Weekly_and_monthly_take_min_low_max_high() { /* 5 days -> one week keyed Monday; spanning months splits */ }
[Fact] public void Overlap_ratio_for_adjusted_stock() {
    // old mids 460 for 10 days, new mids 423.2 -> Ratio 0.92, Consistent true
    // one day off by 5% -> Consistent false
}
```

- [ ] **Step 2: Run the tests.** Expected: FAIL.
- [ ] **Step 3: Implement both classes.** Use `TimeZoneInfo.FindSystemTimeZoneById("Europe/London")`;
  .NET 10 resolves IANA ids on Windows as well.
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit.** `git commit -m "feat: London calendar and series maths"`

---

### Task 3: Yahoo provider

**Files:**
- Create: `src/Ids.Core/Providers/IPriceProvider.cs`, `src/Ids.Core/Providers/YahooProvider.cs`
- Test: `tests/Ids.Core.Tests/YahooProviderTests.cs`, `tests/fixtures/yahoo/*.json`

**Interfaces:**
- Consumes: `LondonCalendar.ToLondonDate`, Models
- Produces (in Models.cs):
  - `record SplitEvent(DateOnly Date, decimal Numerator, decimal Denominator)`
  - `record DailyHistory(string Symbol, string Currency, IReadOnlyList<DailyBar> Bars, IReadOnlyList<SplitEvent> Splits)`
  - `record IntradayBar(DateTimeOffset Time, decimal Open, decimal High, decimal Low, decimal Close)`
  - `record Quote(string Symbol, decimal Last, decimal DayHigh, decimal DayLow, decimal? DayOpen, DateTimeOffset Time)`
- Produces (`IPriceProvider`):
  - `Task<DailyHistory> GetDailyAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct)`
  - `Task<IReadOnlyList<IntradayBar>> GetIntraday15mAsync(string symbol, CancellationToken ct)` (range 5d)
  - `Task<Quote> GetQuoteAsync(string symbol, CancellationToken ct)` (from chart `meta`,
    `range=1d&interval=15m`)
- Produces: `class YahooProvider(HttpClient http, TimeProvider clock, TimeSpan minInterval)`
  implementing `IPriceProvider`; `ProviderException(string symbol, string reason)`.

- [ ] **Step 1: Record the fixtures.** Use `curl` with a browser User-Agent:
  - `^FTSE` daily 2003-09-15..2003-10-10;
  - `BARC.L` daily 2025-12-01..2026-12-04 with `events=split`;
  - `BARC.L` 15m 5d;
  - a 404 body for `NOSUCH.L`.
  - Trim the fixtures to a few KB each.
- [ ] **Step 2: Write the failing tests.** Use a fake `HttpMessageHandler` that serves the
  fixtures and records request times.

```csharp
[Fact] public async Task Ftse_2003_matches_old_window() {
    var h = await P.GetDailyAsync("^FTSE", new(2003,10,1), new(2003,10,3), ct);
    Assert.Equal(new[]{(4091.3m,4169.2m),(4169.2m,4209.1m),(4206.8m,4285.4m)},
        h.Bars.Select(b => (Math.Round(b.Low,1), Math.Round(b.High,1))));
}
[Fact] public async Task Daily_timestamps_map_to_London_dates_across_DST() {
    // fixture with timestamps 2026-03-27T08:00Z and 2026-03-30T07:00Z -> dates 27th and 30th
}
[Fact] public async Task Null_bars_are_dropped_and_currency_read() { /* GBp for BARC.L */ }
[Fact] public async Task Unknown_symbol_throws_ProviderException() { }
[Fact] public async Task Requests_are_spaced_by_min_interval() { /* 3 calls with 1s interval -> >= 2s apart, using FakeTimeProvider */ }
[Fact] public async Task Retries_429_then_succeeds() { /* 429, 429, 200 -> result; delays 2s, 4s */ }
```

- [ ] **Step 3: Run the tests.** Expected: FAIL.
- [ ] **Step 4: Implement `YahooProvider`.**
  - URL: `…/v8/finance/chart/{Uri.EscapeDataString(symbol)}?period1=&period2=&interval=1d&events=split&includePrePost=false`.
  - Header: `User-Agent: Mozilla/5.0 (Windows NT 10.0; Win64; x64)`.
  - Retry: up to 4 attempts, exponential back-off from 2 s, on 429/5xx/timeouts.
- [ ] **Step 5: Run the tests.** Expected: PASS.
- [ ] **Step 6: Commit.** `git commit -m "feat: Yahoo price provider"`

---

### Task 4: Universe (Wikipedia constituents + ETF list)

**Files:**
- Create: `src/Ids.Core/Universe/Universe.cs`
- Test: `tests/Ids.Core.Tests/UniverseTests.cs`, `tests/fixtures/wikipedia/FTSE_100_Index.html`, `FTSE_250_Index.html`

**Interfaces:**
- Produces:
  - `record UniverseEntry(string Symbol, string Name, string Kind, string Source)`, with
    `Kind` ∈ {Index, Stock, ETF} and `Source` ∈ {Index, FTSE100, FTSE250, ETF}
  - `WikipediaConstituents.Parse(string html) -> IReadOnlyList<(string Name, string Epic)>`:
    finds the table with id `constituents`, or the first wikitable whose header contains
    "Ticker" or "EPIC".
  - `Epic.ToYahoo(string epic) -> string`
  - `EtfList.Load(string path) -> IReadOnlyList<UniverseEntry>`: one `SYMBOL[,Name]` per
    line; `#` starts a comment. The file is created with the 6 defaults if missing.
  - `UniverseBuilder.Build(IReadOnlyList<(string,string)> ftse100, IReadOnlyList<(string,string)> ftse250, IReadOnlyList<UniverseEntry> etfs, IReadOnlyList<UniverseEntry> previous) -> IReadOnlyList<UniverseEntry>`:
    the two indices, then the union, de-duplicated by symbol; previous members are kept.

- [ ] **Step 1: Save the fixture pages.**
  - Allow `en.wikipedia.org` in the environment first (update_environment) if it is not
    already allowed.
  - Fetch `https://en.wikipedia.org/wiki/FTSE_100_Index` and `/FTSE_250_Index` into
    fixtures.
- [ ] **Step 2: Write the failing tests.**

```csharp
[Theory]
[InlineData("BARC","BARC.L")] [InlineData("BT.A","BT-A.L")] [InlineData("BP.","BP.L")] [InlineData("RR.","RR.L")]
public void Epic_to_yahoo_handles_dots(string epic, string yahoo) => Assert.Equal(yahoo, Epic.ToYahoo(epic));
[Fact] public void Parses_ftse100_fixture() { var c = Parse("FTSE_100_Index.html"); Assert.InRange(c.Count, 98, 102); Assert.Contains(c, x => x.Epic.StartsWith("BARC")); }
[Fact] public void Parses_ftse250_fixture() { Assert.InRange(Parse("FTSE_250_Index.html").Count, 245, 255); }
[Fact] public void Builder_keeps_leavers_and_dedupes() { }
[Fact] public void Etf_list_created_with_defaults() { /* ISF.L, VMID.L, CSPX.L, VWRL.L, IGLT.L, SGLN.L */ }
```

- [ ] **Step 3: Run the tests.** Expected: FAIL.
- [ ] **Step 4: Implement with AngleSharp.**
- [ ] **Step 5: Run the tests.** Expected: PASS.
- [ ] **Step 6: Commit.** `git commit -m "feat: universe from Wikipedia and ETF list"`

---

### Task 5: SQLite price store

**Files:**
- Create: `src/Ids.Core/Store/PriceStore.cs`
- Test: `tests/Ids.Core.Tests/PriceStoreTests.cs`

**Interfaces:**
- Consumes: Models, `UniverseEntry`
- Produces `PriceStore(string dbPath) : IDisposable`, which creates its schema on open:
  - `void UpsertInstrument(Instrument i)`, with
    `record Instrument(string Symbol, string Name, string Kind, string Currency, string? IdsKey, DateOnly? HistoryFrom, bool Active)`
  - `IReadOnlyList<Instrument> GetInstruments()`
  - `void UpsertDailyBars(string symbol, IReadOnlyList<DailyBar> bars)` (by date)
  - `void ReplaceDailyBars(string symbol, IReadOnlyList<DailyBar> bars)`
  - `IReadOnlyList<DailyBar> GetDailyBars(string symbol, DateOnly? from = null, DateOnly? to = null)`
  - `DateOnly? GetLastDailyDate(string symbol)`
  - `void UpsertSplits(string symbol, IReadOnlyList<SplitEvent> s)`, `IReadOnlyList<SplitEvent> GetSplits(string symbol)`
  - `void ReplaceIntraday(string symbol, IReadOnlyList<IntradayBar> bars)`
  - `void AddHeldDay(string symbol, DateOnly date, string reason)`, `IReadOnlyList<(DateOnly, string)> GetHeldDays(string symbol)`, `void ClearHeldDays(string symbol)`
  - `string? GetMeta(string key)`, `void SetMeta(string key, string value)`

  Meta keys used later: `universe.last`, `universe.refreshed`, `classic.initialized`,
  `daily.lastSession`, `yahoo.lastSuccess`.

- [ ] **Step 1: Write the failing tests.** Round-trip each method on a temporary file. Also
  `Upsert_overwrites_same_date`, `Replace_removes_old_rows`, `Survives_reopen`.
- [ ] **Step 2: Run the tests.** Expected: FAIL.
- [ ] **Step 3: Implement with Microsoft.Data.Sqlite.**
  - Use WAL mode.
  - Store decimals as TEXT (invariant culture) to avoid floating-point drift.
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit.** `git commit -m "feat: SQLite price store"`

---

### Task 6: Spike S1, classic format details (Wine bench)

**Files:**
- Create:
  - `tests/wine/README.md` and `tests/wine/bench.sh` (rebuilds the bench: `/run/user/0`,
    wine + wine64, Xvfb `:7`, BDE from `.local/bde52.exe`, `C:\IDSWin` from
    `.local/idswin`, the `Price Tails` value, old BDE DLLs moved aside)
  - `src/IdsTool/Program.cs` with the `layout-probe` command
  - `docs/spikes/S1-classic-format.md`

**Interfaces:**
- Consumes: `ParadoxTable`, `PriceBlob`
- Produces (recorded in S1, and as constants in `ClassicLayout`, Task 7):
  - `WindowSlots = 30` and the re-layout rule: how many periods stay in the window after a
    rewrite (provisionally 10) and when the program itself rolls a full window into the
    main block;
  - the main-block padding rule (see the evidence below);
  - the monthly main-block rule (padding or not);
  - `Factor` meaning (evidence so far: FTSE Factor 1 stores whole points, Barclays Factor
    100 stores 0.01p) and the value for new instruments (provisionally 100);
  - `Slot` allocation (provisionally max + 1);
  - which table drives the name search (`ItemList.DB` or `History.DB`);
  - `Category.DB` codes for UK / GBP / USD and the template row.

Evidence already gathered (client data, 3 Oct 2003):
- Windows are partly filled. FTSE has 11/30 days, 6/30 weeks and 11/30 months; Barclays
  has 16/30 days.
- FTSE: the daily main block has 5404 pairs ending 2003-09-18, the day before `Daily from`,
  with no padding. The monthly main block has 239 data pairs to Nov 2002, then 30 zero pairs
  and a 4-byte zero tail, so it reaches `Monthly upto`.
- Across all `*_DATA` rows, trailing zero pairs vary from 0 to 31. Exactly 30 zeros plus a
  4-byte tail is the most common pattern (Months 958 of 1,850 rows, Weeks 485, Days 107).
  About a third of all blobs end in a 4-byte tail.
- So the reader must treat the main block's zero pairs as "no data", and S1 decides which
  of the two layouts the writer produces. The default is the FTSE daily layout (no padding,
  no tail), unless the chart test shows the program needs the padding.

- [ ] **Step 1: Build the bench.** Write `bench.sh` from the session's working steps and run
  it.
- [ ] **Step 2: Hand-extend FTSE 100 to today.**
  - `IdsTool layout-probe` writes a *copy* of the Paradox files directly, without BDE (an
    acceptable risk on a throw-away copy).
  - The FTSE blobs are rebuilt from Yahoo `^FTSE` 2003-10-06..today, using the provisional
    rule (main block up to the window, window holding the last 10 weekdays and 20 empty
    slots), with `Updated` = last date.
- [ ] **Step 3: Check the chart.** Open "FTSE 100 Index (TO)" on the bench with Display Upto
  = today and screenshot it.
  - Pass: bars continue to today with no flat 2003 cliff, and the price axis shows about
    10 900.
  - Repeat with the window starting immediately after the last data (an empty window); note
    which works.
- [ ] **Step 4: Probe the remaining questions.**
  - Monthly padding: write with and without trailing zero slots.
  - `Factor`: set it to 100 on FTSE and observe the axis and tracking values.
  - Name search: add a `History.DB` row only versus `ItemList.DB` only.
- [ ] **Step 5: Write up S1.** Write `docs/spikes/S1-classic-format.md` with each answer,
  the screenshot paths (in the scratchpad, not committed) and the final values. Commit:
  `git commit -m "spike: S1 classic format findings"`

---

### Task 7: Classic layout (pure logic)

**Files:**
- Create: `src/Ids.Classic/Prices/ClassicLayout.cs`, `src/Ids.Classic/Db/ClassicRows.cs`
- Test: `tests/Ids.Classic.Tests/ClassicLayoutTests.cs`

**Interfaces:**
- Consumes: `SeriesMath`, `PriceBlob`, the S1 values
- Produces (`ClassicRows.cs`):
  - `record ClassicHistoryRow(string Market, double Slot, string Title, string? KnightQuote, double Factor, string BidPrices, DateOnly Started, DateOnly Updated, double HighestPrice, double LowestPrice, DateOnly HighestDate, DateOnly LowestDate, string Active, string Lows, string Highs, string Closes, string Opens, string Volumes, DateOnly DailyFrom, DateOnly DailyUpto, byte[] Days, DateOnly WeeklyFrom, DateOnly WeeklyUpto, byte[] Weeks, DateOnly MonthlyFrom, DateOnly MonthlyUpto, byte[] Months)`
  - `record ClassicDataRow(string Market, byte[] Days, byte[] Weeks, byte[] Months)`
  - `record ClassicCategoryRow(string Market, short Category, short Area, short Type, short SubGroup, short LifeCompany, short Country, short Currency)`
  - `record ClassicSymbolRow(string IdsKey, string? BridgeSymbol, string ReutersSymbol, short? Multiplier)`
- Produces:
  - `ClassicLayout.Build(DateOnly started, IReadOnlyList<HighLow> weekdaySeries) -> ClassicLayoutResult`
  - `record ClassicLayoutResult(ClassicDataRow Data /*Market empty*/, DateOnly DailyFrom, DateOnly DailyUpto, byte[] DaysWindow, DateOnly WeeklyFrom, DateOnly WeeklyUpto, byte[] WeeksWindow, DateOnly MonthlyFrom, DateOnly MonthlyUpto, byte[] MonthsWindow, DateOnly Updated, HighLowStats Stats)`
  - `record HighLowStats(decimal Highest, DateOnly HighestDate, decimal Lowest, DateOnly LowestDate)`
  - `ClassicLayout.ReadSeries(ClassicDataRow data, ClassicHistoryRow history) -> List<HighLow>`
    (the inverse: main-block pairs dated from `Started` up to the day before the window,
    then the non-zero window slots, as dated weekday entries; zero pairs are skipped)

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public void Reads_FTSE_series_through_2003_10_03() {
    var s = ClassicLayout.ReadSeries(data, hist);   // from IDS_DATA_DIR
    Assert.Equal(new DateOnly(1983,1,3), s[0].Date);
    Assert.Equal(new DateOnly(2003,10,3), s[^1].Date);
    Assert.Equal((4207m, 4285m), (s[^1].Low, s[^1].High));
}
[Fact] public void Build_then_read_is_identity() { /* synthetic series 1983..2026 -> ReadSeries(Build(..)) equals input */ }
[Fact] public void Window_holds_relayout_count_of_periods_then_zero_padding() { }
[Fact] public void Stats_track_highest_and_lowest() { }
[Fact] public void Relayout_after_three_week_gap_across_month_end_is_contiguous() {
    // series to 2026-11-13, then extended to 2026-12-04: daily main+window covers every weekday exactly once;
    // weekly has 2026-11-16, 11-23, 11-30 once; monthly has Nov and Dec once
}
```

- [ ] **Step 2: Run the tests.** Expected: FAIL.
- [ ] **Step 3: Implement `ClassicLayout` using the S1 constants.**
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit.** `git commit -m "feat: classic price layout"`

---

### Task 8: Spike S2 (BDE writes) and `BdeClassicDatabase`

**Files:**
- Create:
  - `src/Ids.Classic/Db/IClassicDatabase.cs`, `src/Ids.Classic/Db/FileClassicDatabase.cs`
  - `src/Ids.Classic.Bde/BdeNative.cs`, `src/Ids.Classic.Bde/BdeClassicDatabase.cs`
  - `docs/spikes/S2-bde-writes.md`
- Modify: `src/IdsTool/Program.cs` (add `bde-smoke`)
- Test: `tests/Ids.Classic.Tests/FileClassicDatabaseTests.cs`, `tests/wine/bde-smoke.sh`

**Interfaces:**
- Produces:

```csharp
public interface IClassicDatabase : IDisposable {
    ClassicHistoryRow? GetHistory(string market);
    ClassicDataRow? GetData(string market);
    IReadOnlyList<ClassicHistoryRow> AllHistory();
    IReadOnlyList<ClassicSymbolRow> AllSymbols();
    ClassicCategoryRow? GetCategory(string market);
    IReadOnlySet<string> AllItemListKeys();
    void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data);          // existing instrument
    void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data,
        ClassicCategoryRow category, string itemListTitle, ClassicSymbolRow symbol);
}
```

  - `FileClassicDatabase(string idsRoot)`: read methods via `ParadoxTable`; write methods
    throw `NotSupportedException`.
  - `BdeClassicDatabase(string idsRoot)`: `DbiInit`, then a STANDARD database with
    `DbiSetDirectory`; tables are opened on the primary index and written through
    `DbiInitRecord` / `DbiPutField` / `DbiOpenBlob` + `DbiPutBlob` /
    `DbiInsertRecord` / `DbiModifyRecord` (`stdcall`, `IDAPI32.DLL`).
  - Shared tables are under `Shared\`; `symbols.DB` is under `Private.V20\`.
  - The data table name is `$"{market[..2]}_DATA"`.
  - Blobs longer than the in-record part are written via `DbiPutBlob`.

- [ ] **Step 1: Write the failing Linux tests.** `FileClassicDatabase` read tests: Barclays
  history, FTSE data, the symbols count is 5523, `AllItemListKeys` contains `LO,0001`.
- [ ] **Step 2: Run the tests, implement `FileClassicDatabase`, and re-run.** Expected: PASS.
- [ ] **Step 3: Write `bde-smoke.sh` (the failing integration check).** On a copy of
  `C:\IDSWin`, run under Wine:
  - `IdsTool bde-smoke update MS,0002`: rewrites FTSE with an extended layout from Task 7;
  - `IdsTool bde-smoke insert TEST.L`: a new `LO` instrument.

  Then on Linux, `FileClassicDatabase` must read the new values back, and
  `IdsTool bde-smoke verify` must reopen each touched table **by primary index** and find
  both keys. Finally the program opens the new instrument by name on the bench.
- [ ] **Step 4: Implement `BdeNative` and `BdeClassicDatabase` until `bde-smoke.sh` passes.**
  - If BDE writes cannot be made to work, record why in S2. The fallback is direct writing
    via `FileClassicDatabase` writes plus `DbiRegenIndex` on every touched index, with the
    same smoke test.
- [ ] **Step 5: Write up S2.** Write `docs/spikes/S2-bde-writes.md` (chosen route, BDE error
  codes met, and whether writing while `IdsWinV2` is open works under Wine). Commit:
  `git commit -m "feat: BDE-backed classic database (S2)"`

---

### Task 9: Mapping file and sync engine

**Files:**
- Create:
  - `src/Ids.Core/Mapping/MappingFile.cs`, `src/Ids.Core/Sync/SyncEngine.cs`
  - `src/Ids.Core/Universe/UniverseProvider.cs`
  - `config/mapping.csv` (generated, then reviewed)
- Modify: `src/IdsTool/Program.cs` (add `build-mapping`, `sync`)
- Test: `tests/Ids.Core.Tests/SyncEngineTests.cs`, `tests/Ids.Core.Tests/MappingFileTests.cs`

**Interfaces:**
- Consumes: `IPriceProvider`, `PriceStore`, `UniverseBuilder`, `SeriesMath`, `LondonCalendar`
- Produces:
  - `record MappingEntry(string Symbol, string? IdsKey, string Decision /*link|new*/, decimal? Ratio, string Note)`
  - `MappingFile.Load(string path) -> IReadOnlyDictionary<string, MappingEntry>`, `MappingFile.Save(...)`
  - `interface IClassicSink { void Apply(Instrument instrument, IReadOnlyList<DailyBar> fullHistory, decimal? joinRatio); }`
    (`Apply` is called with the full store history for the instrument)
  - `class UniverseProvider(HttpClient http, PriceStore store, string etfListPath, TimeProvider clock, ILogger log)`
    with `Task<IReadOnlyList<UniverseEntry>> GetAsync(CancellationToken ct)`:
    - re-reads Wikipedia when meta `universe.refreshed` is more than 7 days old; otherwise
      it reuses `universe.last` (JSON);
    - the ETF list is always re-read;
    - if Wikipedia fails or parses to fewer than 90 / 240 names, it keeps `universe.last`
      and logs a warning.

    `SyncEngine` receives `UniverseProvider.GetAsync` as its `universe` function.
  - `class SyncEngine(IPriceProvider provider, PriceStore store, Func<Task<IReadOnlyList<UniverseEntry>>> universe, IReadOnlyDictionary<string, MappingEntry> mapping, IClassicSink? classic, TimeProvider clock, ILogger log)`:
    - `Task<SyncReport> RunAsync(SyncMode mode, CancellationToken ct)`, with
      `enum SyncMode { Backfill, Daily }`
    - `record SyncReport(int Updated, int Added, int Failed, int Held, int Resynced, IReadOnlyList<string> Errors)`
- Rules:
  - The range to fetch is (`GetLastDailyDate` + 1 or the history start) .. `LastCompletedSession(now)`.
  - Linked instruments start the day after their IDS `Updated`; new ones start at today
    minus 12 months.
  - Corporate action: the provider returns a split dated after the stored last date, **or**
    a > 50% move whose re-fetch of the last 30 days differs from the store by more than 2%.
    In both cases → `ReplaceDailyBars` with the full history from the original start, then
    `classic.Apply`.
  - Hold: a > 50% move with no split, where the re-fetched history agrees → `AddHeldDay` and
    the bar is not stored. Held days are re-checked on the next run against a fresh fetch.
  - The `IdsTool build-mapping` command:
    - seeds from `symbols.DB` exact Reuters matches, the rename seeds (`BT.L→BT-A.L`,
      `NGG.L→NG.L`, `RBOS.L→NWG.L`, `RB.L→RKT.L`, `.FTSE→^FTSE`, `MS,0441→^FTMC`) and a
      `History.DB` title search for unmatched constituents;
    - for each candidate, fetches Yahoo 2003-09-01..2003-10-03 and runs `OverlapRatio`,
      writing `Decision=link` only when Consistent;
    - never links "Shell Transport" to `SHEL.L`.

- [ ] **Step 1: Write the failing tests.** Fakes: `FakeProvider` (scripted histories and
  splits), an in-memory `PriceStore` path, `FakeClassicSink` (records calls).

```csharp
[Fact] public async Task Backfill_new_instrument_fetches_12_months() { }
[Fact] public async Task Backfill_linked_instrument_starts_after_ids_updated_date() { /* from 2003-10-06 */ }
[Fact] public async Task Daily_run_before_close_writes_only_up_to_previous_session() { /* now = Fri 10:00 London -> last bar Thu */ }
[Fact] public async Task Daily_catches_up_missed_days() { }
[Fact] public async Task Split_after_last_date_triggers_full_resync() { /* Replace called, classic.Apply once, Resynced=1 */ }
[Fact] public async Task Pence_pound_glitch_without_split_is_held_back() { /* bar x0.01 -> Held=1, not stored; next run with corrected data stores it */ }
[Fact] public async Task Failure_on_one_instrument_does_not_stop_others() { }
[Fact] public async Task Zero_or_negative_price_rejected() { }
[Fact] public async Task Universe_refreshes_only_after_7_days() { }
[Fact] public async Task Universe_keeps_last_list_when_wikipedia_fails() { }
```

- [ ] **Step 2: Run the tests.** Expected: FAIL.
- [ ] **Step 3: Implement `MappingFile`, `UniverseProvider` and `SyncEngine`.**
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Build the mapping for review.** Run `IdsTool build-mapping --out config/mapping.csv`
  (needs network). Then review it by hand:
  - check every `link` row's name against its IDS title;
  - flag doubtful rows in `Note`.
- [ ] **Step 6: Commit.** `git commit -m "feat: mapping file and sync engine"`

---

### Task 10: Classic adapter, starting-data check and backups

**Files:**
- Create:
  - `src/Ids.Classic/ClassicAdapter.cs`
  - `src/Ids.Classic/Safety/StartingDataCheck.cs`, `src/Ids.Classic/Safety/BackupService.cs`
- Test:
  - `tests/Ids.Classic.Tests/ClassicAdapterTests.cs`, `tests/Ids.Classic.Tests/SafetyTests.cs`
  - `tests/wine/e2e.sh`

**Interfaces:**
- Consumes: `IClassicDatabase`, `ClassicLayout`, `IClassicSink`, `SeriesMath`, the S1 values
- Produces:
  - `ClassicAdapter(IClassicDatabase db, ILogger log) : IClassicSink`:
    - **linked instrument:** old series = `ReadSeries` up to IDS `Updated`; × `joinRatio`
      when present; then the store history; then `ClassicLayout.Build(started)`;
      then `UpdatePrices`.
    - **new instrument:**
      - Market = the next free `LO,nnnn` not in `AllHistory` or `AllItemListKeys`;
      - Slot = max + 1 (or the S1 rule);
      - Title = name;
      - Factor = the S1 value;
      - the `Category` row is copied from template `LO,0001` with Currency set from the S1
        codes;
      - Symbol row `ReutersSymbol` = Yahoo symbol;
      - then `InsertInstrument`.

      The new IDS key is written back to the store's `Instrument.IdsKey`, via a callback
      `Action<string symbol, string market>`.
  - `StartingDataCheck.Run(IClassicDatabase db) -> (bool Ok, IReadOnlyList<string> Problems)`
  - `BackupService.CreateZip(string idsRoot, string backupDir, int keep = 10) -> string zipPath`

- [ ] **Step 1: Write the failing tests.** Use an in-memory `FakeClassicDatabase`.
  - `Linked_update_joins_scaled_old_history_with_store`: Barclays-like old 467 with ratio
    0.92 → old last slot 429.64; the new data follows contiguously.
  - `New_instrument_gets_unique_key_and_all_rows`.
  - `Second_apply_is_idempotent`.
  - `Starting_check_fails_when_any_Updated_after_2003_10_03` (fixtures from
    `IDS_DATA_DIR` pass).
  - `Backup_keeps_last_10`.
- [ ] **Step 2: Run the tests.** Expected: FAIL.
- [ ] **Step 3: Implement all three classes.**
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Write and run `tests/wine/e2e.sh`.**
  1. Fresh `C:\IDSWin` from `.local/idswin`.
  2. `IdsTool sync --backfill --limit "^FTSE,BARC.L,<one new FTSE 250 name>,ISF.L"`.
  3. Open each in IdsWinV2 and screenshot.

  Pass: every chart draws up to the last session, with no cliff at Oct 2003 for FTSE and
  Barclays.
- [ ] **Step 6: Commit.** `git commit -m "feat: classic adapter, starting check, backups"`

---

### Task 11: Spike S3, Price Tails protocol

**Files:**
- Create: `docs/spikes/S3-price-tails.md`, `tests/fixtures/pricetails/*` (captured request
  and expected reply)

**Interfaces:**
- Produces (in S3, used by Task 12):
  - the route (Internet or DDE);
  - the exact request (method, path, headers, body for `BARC.L`);
  - the exact reply bytes the program accepts, including the field order of
    `HI/LO/LS/OPN/DAC` and the separators;
  - whether `DDEServerHostAddress` accepts `host:port`;
  - what the program does with the reply (which bar it changes).

- [ ] **Step 1: Capture the request.**
  - Set `Use DDE or Internet=Internet`, `DDEServerHostAddress=127.0.0.1` and
    `Symbols Type=Reuters` on the bench.
  - Run `nc -l 127.0.0.1 80` (or a logging stub) and open Barclays.
  - Save the raw request.
- [ ] **Step 2: Work out the reply format.**
  - Find the reply parser in `IdsWinV2.exe` (the strings near `DDEServerURL` and
    `Use DDE or Internet`, the `objdump -d` around their references) and
    `ReutersPriceServer.exe` / `idscomv2.exe` for the format.
  - Try candidate replies from the stub until today's bar on Barclays shows the stub's
    high and low.
- [ ] **Step 3: If Internet fails, try DDE.** Try a DDE server stub (`BDDE`/`TKR`) the same
  way.
- [ ] **Step 4: Decide.** If both fail, S3 records "intraday dropped for classic"; Task 12
  then builds only the cache used by phase B and leaves the registry at DDE.
- [ ] **Step 5: Commit.** `git commit -m "spike: S3 Price Tails protocol"`

---

### Task 12: Live-price bridge

**Files:**
- Create:
  - `src/Ids.Bridge/LiveQuoteCache.cs`, `src/Ids.Bridge/PriceTailsFormatter.cs`
  - `src/Ids.Bridge/PriceTailsServer.cs` (TcpListener HTTP/1.0, or a DDE server per S3)
- Test: `tests/Ids.Bridge.Tests/*.cs`

**Interfaces:**
- Consumes: `IPriceProvider.GetQuoteAsync`, `PriceStore.ReplaceIntraday`, the S3 fixtures
- Produces:
  - `LiveQuoteCache(IPriceProvider p, PriceStore store, TimeProvider clock, TimeSpan ttl /*5 min*/)`
    with `Task<Quote?> GetAsync(string symbol, CancellationToken ct)`. Outside market hours
    it returns the last session's values.
  - `PriceTailsFormatter.Format(Quote q) -> byte[]`
  - `PriceTailsServer(LiveQuoteCache cache, IPAddress bind, int port)` with
    `Task StartAsync(CancellationToken)` and `Task StopAsync()`

- [ ] **Step 1: Write the failing tests.**
  - `Formatter_matches_S3_fixture`: the bytes equal `tests/fixtures/pricetails/reply-BARC.bin`
    for the fixture quote.
  - `Cache_hits_within_5_minutes`.
  - `Server_answers_captured_request_with_formatter_output`: a real socket on an ephemeral
    port, replaying `request-BARC.txt`.
- [ ] **Step 2: Run the tests.** Expected: FAIL.
- [ ] **Step 3: Implement all three classes.**
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Bench check.** Run the bridge under Wine, open Barclays in IdsWinV2 and
  screenshot. Pass: today's bar shows the cached high and low.
- [ ] **Step 6: Commit.** `git commit -m "feat: Price Tails live bridge"`

---

### Task 13: Tray app, scheduler and installer

**Files:**
- Create: `src/IdsPriceService/{Program,TrayApp,Scheduler,ProcessGuard,SelfTest,LogExport,Autostart}.cs`
- Modify: `win11-setup/setup-idswin.bat`, `win11-setup/README.md`
- Create: `win11-setup/install-price-service.bat`, `win11-setup/uninstall-price-service.bat`
- Test: `tests/IdsPriceService.Tests/SchedulerTests.cs`

**Interfaces:**
- Consumes: `SyncEngine`, `ClassicAdapter` + `BdeClassicDatabase`, `PriceTailsServer`,
  `BackupService`, `StartingDataCheck`
- Produces:
  - `Scheduler.IsDailyDue(DateTimeOffset now, DateOnly? lastSession) -> bool`: due when
    `LastCompletedSession(now)` > `lastSession` and London time ≥ 17:30, or (catch-up) when
    a whole weekday session is missing.
  - `Scheduler.NextCheck(DateTimeOffset now) -> DateTimeOffset`
  - `ProcessGuard.IsClassicRunning() -> bool` (process name `IdsWinV2`, case-insensitive)
- Flow of a run:
  1. Backup.
  2. Starting check (only while `classic.initialized` is unset).
  3. Sync with the classic sink. If the classic program is running, sync the store only,
     then retry the classic step every 10 minutes and show a balloon "Close IDS Charting to
     finish today's update".
  4. Update the icon state.

- [ ] **Step 1: Write the failing scheduler tests.**
  - `Due_at_1730_London_weekday`, `Not_due_at_1729`, `Not_due_on_Saturday`.
  - `Catch_up_due_on_Monday_morning_when_Friday_missing`.
  - `Due_time_respects_BST`: 2026-06-01 17:30 London = 16:30Z.
- [ ] **Step 2: Run the tests.** Expected: FAIL.
- [ ] **Step 3: Implement `Scheduler` and `ProcessGuard`.**
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Build the tray app.**
  - `TrayApp` wires the components: NotifyIcon with the three icon states and the menu from
    Global Constraints. "Edit ETF list" opens `etfs.txt` in Notepad, and the next run
    picks it up.
  - Serilog rolling file logs.
  - `Autostart` writes HKCU `Run` → `"C:\Program Files (x86)\IDS Price Service\IdsPriceService.exe"`.
  - `SelfTest` checks the store opens, a Yahoo quote for `^FTSE`, BDE open of
    `History.DB`, and the bridge port listening, then shows the result in a message box.
  - `LogExport` zips `logs\` + `prices.db` metadata to the desktop.
- [ ] **Step 6: Write the install scripts.**
  - `install-price-service.bat` (admin):
    1. copy the publish folder;
    2. save the current Price Tails registry values to
       `HKCU\...\Version 2.0\IdsPriceServiceBackup`;
    3. set the S3 values;
    4. add autostart;
    5. start the app, which runs the first backfill with a progress balloon.
  - `uninstall-price-service.bat` restores the values and removes autostart.
  - Update `README.md` with steps 6–7.
- [ ] **Step 7: Bench run.**
  - Publish with `dotnet publish src/IdsPriceService -c Release -r win-x86 --self-contained -p:PublishSingleFile=false -o out/IdsPriceService`.
  - Install on the bench, then let it backfill the full universe. Expect about 360
    instruments × 1 request at 1/s ≈ 6 min, plus 2003 gap fills.
  - Pass: the tray icon is green, and FTSE, Barclays, a FTSE 250 newcomer and ISF draw in
    IdsWinV2. Store screenshots in the scratchpad.
- [ ] **Step 8: Commit.** `git commit -m "feat: tray service, scheduler and installer"`

---

### Task 14 (optional): Spike S4, folder entries

**Files:**
- Create: `docs/spikes/S4-folders.md`
- Modify: `IClassicDatabase` + implementations (add `InsertFolderEntry`), only if the spike
  succeeds.

- [ ] **Step 1: Decode `Analysis Stream`.** Use 10 real samples (e.g. `,\x01\x01,…CO,0035…`):
  find the IDS key and the date/period fields, and generate a minimal stream for a new
  instrument.
- [ ] **Step 2: Try it on the bench.** Add the folders "FTSE 100 (2026)", "FTSE 250" and
  "ETFs" and one entry each.
  - Pass: double-clicking opens the chart.
  - If it doesn't pass after a reasonable effort, document it and stop.
- [ ] **Step 3: Commit.** `git commit -m "spike: S4 folder entries"`

---

### Task 15: Real-Windows test checklist

**Files:**
- Create: `win11-setup/TESTING.md`

- [ ] **Step 1: Write the checklist** for the user's Windows 11 PC:
  - install: BDE, then setup, then the service;
  - Self-test is green;
  - backfill completes;
  - the 4 named charts draw;
  - Price Tails updates during market hours;
  - a daily run while IdsWinV2 is open (S2 concurrency);
  - Export logs works;
  - uninstall restores the registry.

  Each item has an expected result and a "send me" note.
- [ ] **Step 2: Commit.** `git commit -m "docs: Windows 11 test checklist"`
