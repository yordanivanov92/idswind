# Free price feed for IDS Charting (classic app) — design

Date: 2026-12-04 · Status: approved by the user (2026-12-04) · Phase A of 2

## 1. Intent

The client owns **IDS Charting V2** (`IdsWinV2.exe`, IDS Group, © 2000), a Delphi
Gann-analysis charting program whose price data stopped on **3 Oct 2003** when the IDS
data service closed. They use it for a **personal daily overview** of UK markets.

We want them to open the program on Windows 11 and see **current prices** for the
instruments they care about today, with today's bar updating during the trading day,
**at no running cost**.

This is phase A. Phase B, a separately designed modern app with the same functionality
plus newer trading methods, comes later and must reuse this phase's price service and
data store.

## 2. What exists today

- **Running on Windows 11 is solved.** The kit in `win11-setup/` installs BDE 5.2 and
  works around three start-up problems. It is verified under Wine but not yet on a real
  Windows 11 PC.
- **There is no source code.** The program cannot be modified; we only change its data
  files, its registry settings, and what answers its network requests.
- **Data store:** Paradox 7 tables accessed through the Borland Database Engine (BDE).
  - Price tables are in `C:\IDSWin\Shared\`.
  - The user's work (folders, saved analyses, symbol map) is in `C:\IDSWin\Private.V20\`.

### 2.1 Price data format (reverse-engineered, verified against known prices)

- **Instrument key** ("IDS key", field `Market`): a 2-letter market code plus a number,
  e.g. `LO,0001` (Barclays) or `MS,0002` (FTSE 100 Index). `LO` = London stocks,
  `MS` = market indices.
- **`Shared\History.DB`**: one row per instrument. Fields include:
  - `Market`, `Slot`, `Title`, `Factor`, `Started`, `Updated`;
  - `Highest/Lowest price/date`, `Active`, and the `Lows/Highs/Closes/Opens/Volumes` flags
    (only `Lows` and `Highs` are `Yes`);
  - three **recent windows**, each a 240-byte blob = 30 slots, with from/upto dates:
    `Daily from/upto/Days`, `Weekly from/upto/Weeks`, `Monthly from/upto/Months`.
- **`Shared\<CC>_DATA.DB`** (e.g. `LO_DATA`, `MS_DATA`): one row per instrument, with
  three BLOBs `Days`, `Weeks`, `Months` (stored in the matching `.MB` file).
- **Blob encoding:**
  - A sequence of little-endian int32 pairs `(low, high)`; value = price × 10 000.
  - One pair per **weekday** (Mon–Fri, holidays included) for daily, per **week**
    (keyed by Monday) for weekly, per **calendar month** for monthly.
  - The sequence starts at `Started`.
  - Holidays and missing days repeat the previous day's pair (seen at Christmas 2002).
- **Main block vs recent window:**
  - The main daily block runs contiguously from `Started` to the day **before**
    `History.Daily from`.
  - The 30-slot window continues from there. Future slots are zero.
  - The same pattern holds for weekly.
  - Monthly main blocks end in trailing zero slots; this is not fully understood
    (see §8, spike S1).
- **Example:**
  - FTSE 100: main daily block 1983-01-03…2003-09-18; window starts 2003-09-19,
    `Updated` 2003-10-03.
  - Yahoo's 1–3 Oct 2003 FTSE highs and lows match the window exactly.
- **Other tables involved in registering an instrument:**
  - `Shared\Category.DB`: `Market` → Area / Type / Currency codes, named in
    `Shared\CATNAMES.DB`.
  - `Shared\ItemList.DB`: `Market`, `Title` (30 292 rows; probably the name-search list).
  - `Private.V20\symbols.DB`: `IDSKey` → `Bridge Symbol`, `Reuters Symbol`. The Reuters
    symbols are already Yahoo-style, e.g. `BARC.L`; `.FTSE` maps to `^FTSE`.
  - `Private.V20\Analysis.DB` / `folders.DB`: the "Analysed" tree of saved charts.
    `Analysis Stream` is an undecoded binary blob.
- A Python Paradox reader that decodes all of the above is in `tools/paradox/px.py`.
  It is the reference for the C# implementation.
- The program folder also holds `idscomv2.exe` (the old IDS update client;
  `download\pLog.txt` shows it receiving `UPDATE*.SQ1` files) and
  `ReutersPriceServer.exe`. Both are evidence for spikes S2 and S3.

### 2.2 Live-price hook ("Price Tails")

The program can fetch a live "tail" for today's bar. Its settings are in
`HKCU\Software\Investment Data Services\Charting Software\Version 2.0`:

- `Use DDE or Internet` (currently `DDE`)
- `DDEServerHostAddress` (`212.23.11.107`, a dead host)
- `DDEServerURL` (`/cgi-bin/cod3.pl`)
- `DDEPostData` (`exchange=yahoo_europe&symbol=<SYMBOL>`)
- `DDEService`/`DDETopic` (`BDDE`/`TKR`)
- field names `HI`/`LO`/`LS`/`OPN`/`DAC` and separators
- `Symbols Type` (`Bridge`; can be `Reuters`)

The `Price Tails` value must **exist** (DWORD 1) or charts draw blank. The setup kit
already sets it. Today the program shows a harmless "Failed to get data for
'Price Tails'" message.

## 3. Goals

1. **Prices up to date.** Keep these current in the classic program:
   - the FTSE 100 and FTSE 250 indices;
   - every current FTSE 100 and FTSE 250 constituent (about 350);
   - an editable list of ETFs.
2. **Existing instruments** that are current constituents (matched by ticker) are updated
   **in place**, and their 2003→today gap is filled, so history and saved analyses stay
   continuous.
3. **New instruments** (not in the old database) are added with **one year** of history
   and are findable by name in the program's "Aprox. Name of Chart" box.
4. **Daily update** after the London close, catching up automatically on missed days.
5. **During trading hours,** today's bar in the classic program updates with roughly
   15-minute-delayed prices via Price Tails.
6. **Zero running cost;** free data only (personal use).
7. **A clean store for phase B:** the service keeps its own data store, so the modern app
   can use the same data without touching Paradox.

## 4. Non-goals

- Any change to `IdsWinV2.exe` (no patching).
- Updating instruments outside the agreed universe (old commodities, delisted shares,
  US stocks stay frozen at 2003).
- Real-time (non-delayed) data, tick data, opens/closes/volumes in the classic program
  (it only displays highs and lows).
- The modern app (phase B).
- Multi-user or network installs.

## 5. Anti-goals (failure even if it "works")

- **Corrupting the client's database or saved analyses.** Every write must be
  recoverable (backups) and must keep Paradox indexes valid.
- **Silently wrong prices:** misaligned dates, wrong scaling, pence/pounds mix-ups.
- **Hammering Yahoo** until it blocks the client's IP.
- **Needing technical attention** for routine use.

## 6. Approaches considered

### 6.1 Overall

| | Approach | Trade-off | Decision |
|---|---|---|---|
| A | Add-on service feeding the existing program | Fast and keeps the familiar tool, but limited to highs/lows and the old look | — |
| B | Rewrite as a modern app with feeds built in | Modern and extensible, but large and slow to first value | — |
| **C** | **A now, built so B reuses its price service** | Value soon, no throw-away work | **Chosen by the user** |

### 6.2 Data source

| Source | Cost | London stocks/ETFs | FTSE index levels | Notes |
|---|---|---|---|---|
| EODHD | ~€25–30/mo | yes | unconfirmed | best paid option |
| Financial Modeling Prep | ~$49–69/mo | Premium only | listed | — |
| Twelve Data | $99+/mo + add-on | add-on | unconfirmed | — |
| **Yahoo Finance (unofficial)** | **free** | **yes** | **yes (`^FTSE`, `^FTMC`)** | **chosen** |
| Stooq | free | yes | yes | now behind a JavaScript bot check; unusable |

- **Chosen: Yahoo,** because the user requires free data for personal use and Yahoo
  covers everything.
- **Tested 2026-12-04** via the `v8/finance/chart` endpoint:
  - 1y daily, 15-minute intraday, and daily history from Oct 2003 all work.
  - Quotes are about 15 minutes delayed.
  - Stock history is **split- and rights-adjusted.** Barclays' 2003 prices come back
    about 8% lower than the old database; indices match exactly.
- **Risk:** the endpoint is unofficial, so Yahoo sits behind a provider interface that
  can be swapped.

## 7. Design

### 7.1 Components

All components live in one Windows tray application, **IDS Price Service**
(C#/.NET 10 LTS, single-file, x86):

1. **Provider (Yahoo)**
   - Fetches daily bars (`interval=1d`) for any date range and 15-minute bars
     (`interval=15m`, last 5 days).
   - Gets the latest quote from the chart metadata.
   - Rate-limited to about 1 request/second, with retries and back-off.
   - Behind an `IPriceProvider` interface.
2. **Universe manager**
   - Weekly fetch of the FTSE 100 and FTSE 250 constituent tables from English Wikipedia,
     plus the ETF list from the config file.
   - Converts tickers to Yahoo symbols: `BARC` → `BARC.L`; dots become dashes, so `BT.A`
     → `BT-A.L`.
   - New joiners are added automatically. Leavers stay in the universe and keep updating.
3. **Store (SQLite, `%LOCALAPPDATA%\IDS Price Service\prices.db`)**
   - Holds instruments (symbol, name, currency, IDS key, source flags), daily bars (OHLCV)
     and recent intraday bars.
   - It is the source of truth for both the classic adapter and phase B.
4. **Classic adapter**
   - Maps store data into the IDS Paradox tables: updates existing instruments, registers
     new ones, and keeps `History.DB` statistics and windows consistent (§7.4).
5. **Live-price bridge**
   - Answers the classic program's Price Tails requests from the store and the provider
     (§7.5).
6. **Scheduler and tray UI**
   - Status icon (OK / updating / error), "Update now", "Open log", "Edit ETF list",
     "Exit".
   - Starts with Windows (HKCU `Run` key).

### 7.2 Data flow and schedule

- **First run (backfill)**
  1. Back up `Shared\` and `Private.V20\` to a timestamped zip.
  2. Build the universe.
  3. Fetch history:
     - **existing matched instruments:** from the day after their last stored date
       (Oct 2003) to today;
     - **new instruments:** the last 12 months.
  4. Write everything to the store, then to the classic tables.
- **Daily**
  - Runs at about 17:30 UK time (Europe/London, DST-aware) on weekdays.
  - Also runs at start-up if a weekday close has been missed.
  - Fetches the missing days for every instrument, then updates the store and classic
    tables.
- **Intraday**
  - Nothing is polled in the background. Live prices are fetched **on demand** when the
    classic program asks (Price Tails) and cached for 5 minutes per symbol.
- **Weekly**
  - Refreshes the universe and adds new joiners with 12 months of history.

### 7.3 Instrument matching and units

- **Matching (builder's call):** a **curated mapping file** (`mapping.csv`: Yahoo symbol →
  IDS key, or "new"), checked into the repo and reviewed by the user before the first
  backfill.
  - **Seeding:**
    - start from exact matches of the `symbols.DB` `Reuters Symbol` (dated April 2001);
    - `.FTSE` → `^FTSE`, and `MS,0441` → `^FTMC`;
    - then add renamed companies that are legally the same business, for example
      BT `BT.L` → `BT-A.L`, National Grid `NGG.L` → `NG.L`, RBS `RBOS.L` → NatWest
      `NWG.L`, Reckitt `RB.L` → `RKT.L`;
    - then search the titles in `History.DB` for constituents missing from `symbols.DB`
      (e.g. Aviva, Imperial Brands).
  - **Exclusions:** predecessor companies with a different share basis are **not**
    linked; they become new instruments. Example: Shell Transport & Trading ≠ Shell plc.
  - **Overlap check:** a link is accepted only if the old and Yahoo prices over Sep–Oct
    2003 agree after a single ratio, within 2%; otherwise the instrument is treated as
    new. Where Yahoo has no 2003 data, it is also treated as new.
- **Units:** prices are stored as Yahoo quotes them:
  - GBp (pence) for most London stocks and ETFs, as the old database does (Barclays ≈
    467 in 2003);
  - index points for indices;
  - USD for USD-quoted ETFs such as CSPX.
  
  Currency is recorded per instrument and in `Category.DB`.
- **Adjusted prices (builder's call, based on evidence):**
  - IDS itself supplied **split-adjusted history**. Its Intel data shows a 1989 low of
    $0.7237, while the real 1989 price was about $24, i.e. adjusted for the later splits.
  - Yahoo uses the same convention, so the store and the classic tables hold adjusted
    highs and lows. The store also keeps Yahoo's split and dividend event list per
    instrument.
- **Joining at 2003:**
  - Where Yahoo's history differs from the old data over the overlap (Sep–Oct 2003)
    because of later splits or rights issues, **the old history is rescaled** by the
    median overlap ratio. Today's prices stay real and the join is smooth.
  - Consequence: Gann lines in saved analyses on affected *stocks* shift relative to
    their bars by that ratio. That is the same effect IDS's own adjustments had.
  - Indices are unaffected.
- **Corporate actions after go-live:**
  - When the daily run detects a new split or consolidation (Yahoo split event, or a
    corporate-action check from §7.7), the instrument's **whole history is re-fetched and
    rewritten** in the store and the classic tables.
  - The event is logged and shown in the tray.
- **Gaps:**
  - Holidays, null bars and days without a Yahoo bar repeat the previous pair, matching
    the program's own convention.
  - Weekly and monthly highs and lows are **computed from daily data**, not fetched.

### 7.4 Writing to the classic database

- **Write through BDE itself** (32-bit; P/Invoke into `IDAPI32.DLL`, or another reliable
  route found in spike S2). Indexes (`.PX`, `.XG*`/`.YG*`) and locks (`NET DIR`) then stay
  valid.
  - Direct file writing is acceptable only if the spike shows indexes can be rebuilt
    reliably, e.g. via BDE's index regeneration.
- **Updating an existing instrument:**
  - Rewrite its `Days/Weeks/Months` blobs in `<CC>_DATA.DB` to run contiguously from
    `Started` to the end of the main block.
  - Rebuild the three 30-slot windows in `History.DB` so the latest data sits in the
    window with room for future slots, mirroring the original layout.
  - Update `Updated`, `Highest/Lowest price/date` and `Active=Yes`.
- **Registering a new instrument:**
  - Allocate the next free key in `LO` (stocks and ETFs).
  - Add rows to `History.DB`, `LO_DATA.DB`, `Category.DB` (Area=UK, Currency per
    instrument), `ItemList.DB` and `symbols.DB` (Reuters Symbol = Yahoo symbol).
  - `Factor` and `Slot` semantics come from spike S1.
  - **Nice to have:** entries in new folders "FTSE 100 (2026)", "FTSE 250" and "ETFs",
    if spike S4 shows `Analysis Stream` can be generated safely; otherwise skip.
- **Concurrency:**
  - Prefer updating while the program is open, relying on BDE locking.
  - If the spike shows this is unsafe, the daily update waits until `IdsWinV2.exe` is not
    running and shows a tray notice.
- **Safety:**
  - A backup zip before every write session; keep the last 10.
  - Writes are applied per instrument and logged.
  - Re-running is idempotent.

### 7.5 Live-price bridge (Price Tails)

- **Preferred: "Internet" mode.**
  - The installer sets `Use DDE or Internet=Internet`, `DDEServerHostAddress=127.0.0.1`
    and `Symbols Type=Reuters`.
  - The service runs a tiny HTTP server on `127.0.0.1` (port 80 unless the address field
    accepts a port) that answers `POST /cgi-bin/cod3.pl` with
    `exchange=…&symbol=<Yahoo symbol>`.
  - **The response format the program expects is unknown.** It will be recovered from
    `IdsWinV2.exe` (strings, disassembly, and the configured field names
    `HI/LO/LS/OPN/DAC`) in spike S3.
- **Fallback: DDE mode.** A DDE server for service `BDDE`, topic `TKR`, answering items
  built from the configured separators and field names.
- **Data:** today's high, low, last and open come from Yahoo 15-minute bars and the quote
  metadata.
- **Outside market hours,** the bridge returns the last session's values.

### 7.6 Installation

Extend `win11-setup/`:

- copy `IDS Price Service.exe`;
- add the autostart entry;
- set the Price Tails registry values (§7.5);
- run the first backfill with visible progress.

Uninstall restores the registry values.

### 7.7 Error handling and visibility

- **Tray icon states:**
  - green: up to date;
  - amber: updating, or some instruments failed;
  - red: last daily update failed, or Yahoo unreachable for more than 1 day.
- **Log file:** a rolling log in `%LOCALAPPDATA%\IDS Price Service\logs`.
- **Failures:** a failed instrument does not stop the others; it is retried next run and
  listed in "Open log".
- **Sanity checks:**
  - A zero or negative price is rejected.
  - A daily move of more than 50% triggers a corporate-action check (Yahoo split events,
    plus a re-fetch of recent history):
    - if Yahoo's history changed, the instrument is re-synchronised per §7.3;
    - otherwise the day is held back and logged.
  - Held-back days are compared against the **re-fetched** history, not the last
    accepted price, so an instrument can never freeze.
- **Starting data check:** on first run the service verifies the classic tables are the
  original IDS data: every `History.DB` row has `Updated` ≤ 2003-10-03, and the price
  blobs decode cleanly. If not, it stops and asks for the original folders from
  `idswin.zip`. The ChatGPT-edited copy mentioned in the client's notes is never used;
  the user confirmed that extension was unsuccessful.

### 7.8 Testing

- **Unit tests** (run on Linux, `dotnet test`):
  - Blob encoding and decoding must **round-trip the existing `*_DATA.MB` blobs
    byte-for-byte**.
  - Date-slot mapping, holiday fill, and weekly/monthly aggregation.
  - Joining and rescaling, and ticker conversion.
- **Golden test:** FTSE 100 from Yahoo for 19 Sep–3 Oct 2003 equals the old window.
- **Integration tests** (Wine bench in the dev container: Wine 9 + BDE 5.2 + the
  program):
  - After a backfill, the program opens FTSE 100, Barclays and one new instrument.
  - Charts draw up to the latest day; screenshot comparison.
  - Price Tails shows today's bar.
- **Real-Windows test:** the user tests on their own Windows 11 PC before the client gets
  anything. That covers the setup kit, writes while the program is open, the live-price
  link, and the installer. Development does not wait for it.
- **Acceptance** on the client's Windows 11 PC, using the setup kit, after the user's test
  passes.
- **Rollout safety:**
  - Until the user's real-Windows test confirms BDE locking, the daily write runs only
    while `IdsWinV2.exe` is closed.
  - The tray app has a "Self-test" action (store, provider, classic tables, bridge) and
    an "Export logs" action that writes a zip the user can send.

## 8. Risks and spikes (do these first)

| # | Spike | Why it matters | Exit criterion |
|---|---|---|---|
| S1 | Classic format details: monthly trailing zeros, window sizing rules, `Factor`, `Slot`, `Active`, how the name search finds instruments | Wrong guesses give blank or wrong charts | Hand-edit one instrument (FTSE 100 extended to today) on the Wine bench; chart draws correctly to today |
| S2 | How to write Paradox safely (BDE API from .NET x86 vs direct write + index rebuild) | Index corruption is an anti-goal | Insert a new instrument and update an existing one; program and BDE show no index errors; BDE table verify passes |
| S3 | Price Tails Internet response format (or DDE) | Without it there are no intraday updates | Program shows today's bar from the local bridge |
| S4 | `Analysis Stream` format for folder entries | Nice to have only | Generate a folder entry that opens the instrument, or drop it |

**Order:** S1 → S2 → S3, then build. If S3 fails both routes, intraday is dropped from
the classic program (daily still works) and delivered in phase B.

## 9. Left to the builder

- Internal code structure, SQLite schema details and logging library.
- How the Wikipedia tables are parsed (with a fallback copy of the last good lists).
- Port choice and HTTP framework for the bridge.
- Exact retry and back-off values within "about 1 request/second".
- Installer mechanics (script vs MSI).

## 10. Phase B hook

Phase B (modern app, separate design) reads the same SQLite store. It may add:

- a small read-only local HTTP API on the service;
- more history depth;
- full OHLCV;
- intraday bars.

Nothing in phase A may depend on the classic program being present, except the classic
adapter and the bridge.
