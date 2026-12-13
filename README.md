# IDS Price Service

Keeps **IDS Charting V2** (`IdsWinV2.exe`, IDS Group, 2000) working on Windows 10 and 11. IDS
Charting is a Gann-analysis charting program for UK markets, and its price feed ended in October
2003. This project feeds it **free daily prices** and **about 15-minute-delayed prices for today**,
without changing the program itself.

> **Status:** phase A works end to end on a Wine test setup, which programs see as Windows 10:
> the one-file setup, first update, daily updates, and charts and today's bar in the real
> program. It has not yet been tried on a real Windows 10 or 11 PC; see
> [Known issues](#known-issues). Phase B, **IDS Charts**, a modern charting page on the same
> price store, has its first milestone in place (see below).

**For the person using it:** [the user manual](windows-setup/MANUAL.md) covers installing,
everyday use, the data and troubleshooting.

## What it does

- **Installs everything from one file**, `IDS Setup.exe`: IDS Charting in `C:\IDSWin`, the 1990s
  database engine it needs (BDE 5.2, with the settings modern Windows needs), and the tray app.
  There is one administrator prompt, an entry in *Settings → Apps* for uninstalling, and Repair
  and "start again from the original IDS data" when it is run again.
- **Updates the charts every weekday evening.** It downloads the day's prices and writes them
  into IDS Charting's own Paradox tables (daily, weekly and monthly), with a backup first.
- **Shows today's bar during the day.** IDS Charting's *Price Tails* feature asks a local
  server for today's high, low and last price, and IDS Price Service answers.
- **Adds instruments IDS never had**, such as new FTSE members and ETFs, so they can be found
  by name in the program, and keeps the folders *FTSE 100 now*, *FTSE 250 now* and *ETFs* up
  to date in IDS Charting's *Analysed* tab.
- **Runs as a tray app** (a coloured dot by the clock), with *Update now*, *Self-test*,
  *Export logs* and an editable ETF list.
- **IDS Charts (phase B, milestones 1 to 3).** A modern charting page that IDS Price Service serves
  on `127.0.0.1:18732` (the next free port for a second Windows user on the PC), opened with *Open charts* or a double-click on the dot.
  - Lightweight Charts, with day, week and month views.
  - History back to IDS's first year for the instruments IDS had.
  - Indicators: averages, Bollinger bands, RSI and MACD.
  - The client's saved Gann analyses, drawn read-only from the decoded streams.
  - Gann tools: angle fans, eighths and thirds retracements, and time cycles, saved per
    instrument.
  - A market overview (IDS's *General Summaries*): changes over a day to a year, 52-week range,
    RSI, averages and volume, sortable and filtered by group (Indices, FTSE 100, FTSE 250, ETFs).
  - Compare with another instrument, and relative strength (IDS's *Comparative* and *Relative*).
  - Save picture (PNG) and print, on a white background.
  - Milestone 3: market health (breadth) and momentum rank in the overview; ATR, a volatility
    stop, position size and anchored VWAP on the chart
    ([design](docs/superpowers/specs/2026-12-13-modern-app-m3-design.md)).
  - Design: [`2026-12-09-modern-app-design.md`](docs/superpowers/specs/2026-12-09-modern-app-design.md),
    [milestone 2](docs/superpowers/specs/2026-12-09-modern-app-m2-design.md).

## The data

| | |
|---|---|
| **Source** | [Yahoo Finance](https://finance.yahoo.com) chart data: free, with no account or key. The FTSE 100 and FTSE 250 member lists come from Wikipedia. |
| **Coverage** | The FTSE 100 and FTSE 250 indices; their current members (about 350 shares); and a user-editable ETF list (6 to start with). |
| **Daily prices** | Fetched every weekday at **17:30 UK time**, with a catch-up after missed days. A day counts as final at 17:15. Failed instruments are retried every 30 minutes, up to 3 more times. |
| **Today's prices** | Today's high, low, last price and change, about **15 minutes delayed**, from the 08:00 open until the evening update. Cached for 5 minutes. |
| **History** | 111 instruments IDS already had (both indices included) run on from IDS's own data, with Oct 2003 to today filled in. New instruments start 12 months back. |
| **Shown in IDS** | Daily, weekly and monthly highs and lows; IDS draws high–low bars only. The store keeps open, high, low, close and volume, plus 15-minute bars for today. |
| **Adjustments** | Adjusted for splits, consolidations and rights issues; not for dividends. To join without a jump, IDS's old prices for a share are scaled by the factor Yahoo applied since 2003. The saved Gann analyses on those shares are adjusted with them (prices, and angles as exact fractions). |
| **Quality checks** | Bad highs and lows (far outside the day's open and close, and the usual range) are trimmed. Days that move more than 50% without a split are held until confirmed. The last 30 days are re-checked at every update, and a revised history is downloaded again. |
| **Membership** | The member lists are re-read weekly. Leavers keep being updated. Instruments Yahoo stops answering for (after 5 sessions) are retired and keep their prices. |
| **Not covered** | Real-time data; everything else in IDS's old database (other markets, and UK shares outside today's FTSE 100 and FTSE 250), which stays at 3 Oct 2003; and anything IDS cannot display (opens, closes, volumes). |

The data is for personal use, under Yahoo's terms. The service contacts only Yahoo and
Wikipedia, and listens only on `127.0.0.1`.

## How it works

```
  Wikipedia ───── FTSE member lists, weekly ─────┐
  Yahoo Finance ─ daily prices, today's quotes ──┤
                                                 ▼
                                IDS Price Service (tray app)
                                prices.db: every price downloaded
                                   │                       ▲
         weekdays 17:30, after a backup:            today's prices, on request
         writes the Paradox tables via BDE 5.2      (127.0.0.1:18731)
                                   ▼                       │
                          C:\IDSWin\Shared         ReutersPriceServer.exe
                                   │                ("Price Tails", IDS's own)
                                   │                       ▲
                                   └───►  IdsWinV2.exe  ───┘
                                       (IDS Charting, unchanged)
```

- The **store** (`%LOCALAPPDATA%\IDS Price Service\prices.db`) is the source of truth. The
  classic tables are written from it, so they can always be rebuilt from it, and phase B will
  read it directly.
- **Writing the classic tables** goes through the real Borland Database Engine (BDE 5.2), as
  IDS itself did. It happens only while IDS Charting is closed, after a backup and a check that
  the folder still holds the data the service expects.
- **Which IDS instrument each Yahoo symbol writes to** is in [`config/mapping.csv`](config/mapping.csv):
  - `link` continues an existing IDS instrument, with the factor used to join the old prices;
  - `new` creates an instrument.

  The file was drafted by `IdsTool build-mapping`, which compares Yahoo's and IDS's prices for
  September and October 2003.
- **Today's bar**: IDS Charting's *Price Tails* is pointed at the local server. It answers in
  the format of the old IDS web server, so the program needs no change.

## Installing

The full steps are in the [user manual](windows-setup/MANUAL.md). In short: double-click
`IDS Setup.exe`, click **Install**, and answer **Yes** to Windows' permission question. Then wait
10–20 minutes for the first update, until the dot by the clock turns green.

- **What setup does** (design: [`2026-12-05-single-file-setup-design.md`](docs/superpowers/specs/2026-12-05-single-file-setup-design.md)):
  - **As administrator, only if something is missing:**
    - unpacks IDS Charting to `C:\IDSWin`, only where nothing is;
    - installs BDE from its files and registry values;
    - sets NET DIR in BDE's config file;
    - moves IDS's 1997 engine files aside;
    - gives users write access to `C:\IDSWin`;
    - registers IDS's price helper.
  - **As the user:**
    - copies itself to `%LOCALAPPDATA%\Programs\IDS Price Service`;
    - writes IDS Charting's own default settings, then the Price Tails settings;
    - adds autostart, shortcuts and the uninstall entry;
    - starts the tray app.
- **`IDS Setup.exe` carries the client's IDS program and data.** It is built locally from
  `.local/` (see below) and must **never be committed or uploaded** anywhere. A build without
  `.local/` is the tray app alone, and can set up only a PC that already has IDS Charting and BDE.

## Known issues

- **Not yet tried on a real Windows 10 or 11 PC.** In particular, Wine has no administrator
  prompt. [`windows-setup/TESTING.md`](windows-setup/TESTING.md) is the checklist for that.
- **Smart App Control** (fresh Windows 11 installs only) blocks unsigned programs, IDS Charting
  included. The manual says how to turn it off. The setup file is not code-signed.

## Repository layout

| Path | What |
|---|---|
| `src/Ids.Core` | Store (SQLite), Yahoo provider, London calendar, universe, sync engine, bad-price checks |
| `src/Ids.Classic` | Paradox reader, classic price layout, mapping and join, backups and safety checks |
| `src/Ids.Classic.Bde` | Writes the Paradox tables through BDE 5.2 (32-bit) |
| `src/Ids.Bridge` | The Price Tails server, the live-quote cache, and the switch that ticks *Enable DCOM Price Server* |
| `src/Ids.Service` | Scheduler, status rules, settings, autostart, logs, self-test, and setup's logic (`Setup/`) |
| `src/IdsPriceService` | The one program: setup window, elevation, uninstall and the tray app (WinForms, x86) |
| `src/Ids.Web` | IDS Charts: the HTTP API (instruments, bars, market summary, saved analyses, drawings, today) and the page (`wwwroot`, ES modules, vendored Lightweight Charts 5.3, Apache-2.0) |
| `src/IdsTool` | Command-line tool for development: `sync`, `build-mapping`, `bridge`, `series`, `rebuild-check`, `analyses-check`, `bde-smoke`… |
| `config/mapping.csv` | Yahoo symbol → IDS instrument |
| `windows-setup/` | The user manual (also built into the program) and the Windows 10/11 test checklist |
| `tests/` | Unit tests (`Ids.*.Tests`), the page's tests (`tests/web`: `node --test`, and a Playwright smoke test) and the Wine bench scripts (`tests/wine`) |
| `tools/` | `build-setup.sh`, and a Python Paradox reader (`tools/paradox`) used as the format reference |
| `docs/` | Design spec, implementation plan, and the format spikes S1–S5 |

## Building and testing

You need the **.NET 10 SDK**. The PC itself needs no .NET, because the published app is
self-contained.

```bash
dotnet test                       # unit tests (Linux or Windows)
node --test tests/web/*.test.mjs  # the page's indicators, Gann geometry and shapes
IdsTool web --store <prices.db> --ids <IDS folder>   # IDS Charts without the tray app, then:
node tests/web/smoke.mjs http://127.0.0.1:18732 <screenshots folder> <search text>
tools/build-setup.sh              # builds out/IDS Setup.exe, for the client only: never upload it
```

`build-setup.sh` needs `.local/idswin/` (the extracted `idswin.zip`) and `.local/bde-snapshot/`
(BDE 5.2's files and registry, from `tests/wine/snapshot-bde.sh`). It publishes `IdsPriceService`
as one self-contained, compressed `win-x86` file. The file carries `mapping.csv`, the manual, and
those two as embedded resources, and is versioned `1.0.<yyddd>`. It is **x86** because BDE 5.2 is
a 32-bit library. The PC needs no .NET installed.

**End-to-end checks** run the real program under Wine: see [`tests/wine/README.md`](tests/wine/README.md).
- `bench.sh` builds a throw-away `C:\IDSWin` from the original data.
- `setup.sh` runs `IDS Setup.exe` on a clean PC: install, first update, charts, repair,
  start again, uninstall.
- `bde-smoke.sh` exercises the BDE writes.

These scripts need the client's files under `.local/`, which git ignores.

## Documentation

- [User manual](windows-setup/MANUAL.md): installing and using the program
- [Windows 10/11 test checklist](windows-setup/TESTING.md)
- [Design spec](docs/superpowers/specs/2026-12-04-price-feed-classic-app-design.md) and
  [implementation plan](docs/superpowers/plans/2026-12-04-price-feed-classic-app.md)
- [One-file setup design](docs/superpowers/specs/2026-12-05-single-file-setup-design.md) and
  [plan](docs/superpowers/plans/2026-12-05-single-file-setup.md)
- [IDS Charts design](docs/superpowers/specs/2026-12-09-modern-app-design.md) and
  [milestone 1 plan](docs/superpowers/plans/2026-12-09-modern-app-m1.md);
  [milestone 2 design](docs/superpowers/specs/2026-12-09-modern-app-m2-design.md) and
  [plan](docs/superpowers/plans/2026-12-09-modern-app-m2.md);
  [milestone 3 design](docs/superpowers/specs/2026-12-13-modern-app-m3-design.md) and
  [plan](docs/superpowers/plans/2026-12-13-modern-app-m3.md)
- [Folder entries design](docs/superpowers/specs/2026-12-13-folder-entries-design.md) and
  [plan](docs/superpowers/plans/2026-12-13-folder-entries.md)
- Spikes:
  - [S1 classic price format](docs/spikes/S1-classic-format.md)
  - [S2 BDE writes](docs/spikes/S2-bde-writes.md)
  - [S3 Price Tails](docs/spikes/S3-price-tails.md)
  - [S4 folder entries](docs/spikes/S4-folders.md)
  - [S5 saved analyses](docs/spikes/S5-saved-analyses.md)

## Notes

- **Privacy:** the client's program, price data and saved analyses are never committed. They
  live in `.local/`, which git ignores.
- **IDS Charting is not modified.** Only its data files, its registry settings, and the answers
  to its network requests change.
