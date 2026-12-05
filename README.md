# IDS Price Service

Keeps **IDS Charting V2** (`IdsWinV2.exe`, IDS Group, 2000) working on Windows 10 and 11. IDS
Charting is a Gann-analysis charting program for UK markets, and its price feed ended in October
2003. This project feeds it **free daily prices** and **about 15-minute-delayed prices for today**,
without changing the program itself.

> **Status:** phase A works end to end on a Wine test setup: install, first update, daily
> updates, and charts and today's bar in the real program. It has not yet been tried on a real
> Windows 11 PC; see [Known issues](#known-issues). Phase B, a modern charting app on the same
> price store, comes later.

**For the person using it:** [the user manual](win11-setup/MANUAL.md) covers installing,
everyday use, the data and troubleshooting.

## What it does

- **Runs the old program on Windows 10 and 11**, with scripts that install the 1990s database
  engine it needs and work around three start-up problems.
- **Updates the charts every weekday evening.** It downloads the day's prices and writes them
  into IDS Charting's own Paradox tables (daily, weekly and monthly), with a backup first.
- **Shows today's bar during the day.** IDS Charting's *Price Tails* feature asks a local
  server for today's high, low and last price, and IDS Price Service answers.
- **Adds instruments IDS never had**, such as new FTSE members and ETFs, so they can be found
  by name in the program.
- **Runs as a tray app** (a coloured dot by the clock), with *Update now*, *Self-test*,
  *Export logs* and an editable ETF list.

## The data

| | |
|---|---|
| **Source** | [Yahoo Finance](https://finance.yahoo.com) chart data: free, with no account or key. The FTSE 100 and FTSE 250 member lists come from Wikipedia. |
| **Coverage** | The FTSE 100 and FTSE 250 indices; their current members (about 350 shares); and a user-editable ETF list (6 to start with). |
| **Daily prices** | Fetched every weekday at **17:30 UK time**, with a catch-up after missed days. A day counts as final at 17:15. Failed instruments are retried every 30 minutes, up to 3 more times. |
| **Today's prices** | Today's high, low, last price and change, about **15 minutes delayed**, from the 08:00 open until the evening update. Cached for 5 minutes. |
| **History** | 111 instruments IDS already had (both indices included) run on from IDS's own data, with Oct 2003 to today filled in. New instruments start 12 months back. |
| **Shown in IDS** | Daily, weekly and monthly highs and lows; IDS draws high–low bars only. The store keeps open, high, low, close and volume, plus 15-minute bars for today. |
| **Adjustments** | Adjusted for splits, consolidations and rights issues; not for dividends. To join without a jump, IDS's old prices for a share are scaled by the factor Yahoo applied since 2003. |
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

The full steps are in the [user manual](win11-setup/MANUAL.md). In short:

1. Copy the IDS program folder to `C:\IDSWin`, install BDE 5.2 (`bde52.exe`), then run
   `setup-idswin.bat` as administrator.
2. In BDE Administrator, set the Paradox *NET DIR* to `C:\IDSWin\NetDir`.
3. With IDS Charting closed, run `install-price-service.bat` as administrator. Then wait for
   the first update (10–20 minutes) until the dot turns green.

The kit (`ids-win11-kit.zip`) is built from this repository (see below). The client's own
files, `idswin.zip` and `bde52.exe`, are not part of it and are never committed.

## Known issues

- **Not yet tried on a real Windows 11 PC.** [`win11-setup/TESTING.md`](win11-setup/TESTING.md)
  is the checklist for that.
- **Saved analyses on about 47 shares open with their drawings off the bars.** Those shares'
  old prices are scaled at the join, but the analyses keep the old prices. Two fixes are proven
  on the bench, and the choice between them is pending: see
  [spike S5](docs/spikes/S5-saved-analyses.md).
- **New instruments are not in the *Analysed* folders.** They are found by name, or saved into
  a folder by the user (*File → Save In*).

## Repository layout

| Path | What |
|---|---|
| `src/Ids.Core` | Store (SQLite), Yahoo provider, London calendar, universe, sync engine, bad-price checks |
| `src/Ids.Classic` | Paradox reader, classic price layout, mapping and join, backups and safety checks |
| `src/Ids.Classic.Bde` | Writes the Paradox tables through BDE 5.2 (32-bit) |
| `src/Ids.Bridge` | The Price Tails server, the live-quote cache, and the switch that ticks *Enable DCOM Price Server* |
| `src/Ids.Service` | Scheduler, status rules, settings, autostart, logs and self-test |
| `src/IdsPriceService` | The tray app (WinForms, x86) |
| `src/IdsTool` | Command-line tool for development: `sync`, `build-mapping`, `bridge`, `series`, `rebuild-check`, `bde-smoke`… |
| `config/mapping.csv` | Yahoo symbol → IDS instrument |
| `win11-setup/` | The user manual, the Windows 11 test checklist and the `.bat` scripts |
| `tests/` | Unit tests (`Ids.*.Tests`) and the Wine bench scripts (`tests/wine`) |
| `tools/` | `build-kit.sh`, and a Python Paradox reader (`tools/paradox`) used as the format reference |
| `docs/` | Design spec, implementation plan, and the format spikes S1–S5 |

## Building and testing

You need the **.NET 10 SDK**. The PC itself needs no .NET, because the published app is
self-contained.

```bash
dotnet test                       # unit tests (Linux or Windows)
tools/build-kit.sh                # builds out/ids-win11-kit.zip (scripts, manual, published tray app)
```

To publish the tray app on its own:

```bash
dotnet publish src/IdsPriceService -c Release -r win-x86 --self-contained \
  -p:PublishSingleFile=false -o out/IdsPriceService
```

It is published as **x86** because BDE 5.2 is a 32-bit library. `mapping.csv` is copied in from
`config/`.

**End-to-end checks** run the real program under Wine: see [`tests/wine/README.md`](tests/wine/README.md).
- `bench.sh` builds a throw-away `C:\IDSWin` from the original data.
- `service.sh` installs and runs the tray app as on a PC, then draws charts.
- `bde-smoke.sh` exercises the BDE writes.

These scripts need the client's files under `.local/`, which git ignores.

## Documentation

- [User manual](win11-setup/MANUAL.md): installing and using the program
- [Windows 11 test checklist](win11-setup/TESTING.md)
- [Design spec](docs/superpowers/specs/2026-12-04-price-feed-classic-app-design.md) and
  [implementation plan](docs/superpowers/plans/2026-12-04-price-feed-classic-app.md)
- Spikes:
  - [S1 classic price format](docs/spikes/S1-classic-format.md)
  - [S2 BDE writes](docs/spikes/S2-bde-writes.md)
  - [S3 Price Tails](docs/spikes/S3-price-tails.md)
  - [S5 saved analyses](docs/spikes/S5-saved-analyses.md)

## Notes

- **Privacy:** the client's program, price data and saved analyses are never committed. They
  live in `.local/`, which git ignores.
- **IDS Charting is not modified.** Only its data files, its registry settings, and the answers
  to its network requests change.
