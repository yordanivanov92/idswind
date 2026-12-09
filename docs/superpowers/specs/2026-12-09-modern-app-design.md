# IDS Charts (phase B): design, milestone 1

Date: 2026-12-09. Status: the user asked to "dive in", so the how is the builder's call. Every
choice below is marked as such and can be revisited. Follows the phase A design
(`2026-12-04-price-feed-classic-app-design.md`, §10 "Phase B hook").

## 1. Intent

Phase B is a modern replacement for IDS Charting, the 2000-era Gann charting program the client
uses for a daily overview of UK markets. It has the same core (price charts and Gann analysis)
plus newer methods. It reads the prices phase A collects; nothing about IDS Charting or the price
service changes. Milestone 1 is the first usable slice. Later milestones grow it towards full
replacement.

## 2. Goals (milestone 1)

1. **Every instrument the service follows can be charted in one click.** That covers the FTSE
   100 and FTSE 250 indices, their members and the ETF list, found by name or symbol, with
   daily, weekly and monthly views.
2. **Long history.** For instruments IDS already had, the chart reaches back to IDS's own
   history, joined onto the store's prices the way IDS's tables now hold them. New instruments
   start where the store does (12 months).
3. **Modern charts:**
   - candles, OHLC bars or IDS-style high–low bars;
   - a volume pane;
   - zoom and pan with the mouse;
   - a crosshair showing date, open, high, low and close;
   - today's live bar, about 15 minutes delayed, while the market is open.
4. **The client's Gann work comes along.** The saved IDS analyses for the instrument (spike S5
   format) can be shown on the chart, read-only:
   - anchor points;
   - Gann angles;
   - percentage lines;
   - retracements;
   - time cycles;
   - notes.
5. **Gann tools (new drawings):**
   - an angle fan from a clicked pivot, using IDS's Angle Points / Per Time Period scale;
   - a retracement between two clicks, in eighths and thirds;
   - time cycles from a clicked bar;
   - a horizontal price line.

   Drawings are saved per instrument.
6. **Newer methods (indicators):**
   - moving averages, simple and exponential, like IDS's Average;
   - Bollinger Bands, IDS's Average with Deviation;
   - RSI and MACD.
7. **Nothing to install.** IDS Price Service serves the app on the PC itself. *Open charts* in
   its menu, or a Start menu shortcut, opens it in the browser.

## 3. Non-goals (milestone 1)

- Replacing IDS Charting outright. Both run side by side, and IDS Charting stays untouched.
- Editing or deleting the client's saved IDS analyses. They are shown read-only.
- IDS's Currency, Comparative, Differential and Relative chart types; Pattern; General
  Summaries; printing. These are later milestones.
- Access from other devices. The app listens on `127.0.0.1` only.
- Real-time data, alerts and trading.

## 4. Anti-goals

- Any write to IDS Charting's tables, or any change to the price store's existing tables, from
  the new app.
- Prices that differ from IDS Charting's for the same day.
- Anything that needs an internet service beyond what the price service already uses: no
  external CDN, no account. The page is fully offline.

## 5. Approaches considered (builder's call)

- **A. A local web app served by IDS Price Service (chosen).**
  - ASP.NET Core inside the tray app, on `127.0.0.1:18732`, with a browser page.
  - Pros: no new install; it runs where the data is; any screen size; and it can be tested
    end to end here with Playwright.
  - Cost: the single-file setup grows by about 20 MB (the ASP.NET Core runtime).
- **B. A desktop app (WPF or Avalonia).**
  - Pros: native feel.
  - Cons: a second program to install and update; harder to test off Windows; and the price
    service's data would need sharing anyway.
- **C. A hosted web app.**
  - Rejected: it needs a server, an account and a data licence. Free Yahoo data is for personal
    use.

**Charting (builder's call):** TradingView's Lightweight Charts 5 (Apache-2.0). It is fast and
small, and has series primitives for custom drawings. The attribution logo stays on, as its
licence asks. It is vendored into the repository, so the page works offline.

## 6. Design

### 6.1 Parts

- **`src/Ids.Web`** (new, `net10.0` with the ASP.NET Core framework). It holds the HTTP API and
  the static page, served from embedded files, so the single-file setup carries them.
  - `IdsWebHost.Start(WebOptions)` returns a running host.
  - `WebOptions` names: the store path; the IDS folder; the mapping; and an optional live-quote
    function, which the tray app passes from its `LiveQuoteCache`.
  - The host opens its own read-only connection to the store (SQLite WAL allows a reader beside
    the service's writer). Drawings live in a separate file, `drawings.db`, next to the store.
- **The tray app** starts the host. It adds *Open charts* to the menu and an *IDS Charts* Start
  menu shortcut (via setup).
- **IdsTool `web`** runs the same host on Linux or Windows for development and tests.

### 6.2 API (JSON; dates `yyyy-MM-dd`)

| Endpoint | Returns |
|---|---|
| `GET /api/instruments?q=` | symbol, name, kind (Index/Stock/ETF), currency, IDS key, first and last date; matched by name or symbol, at most 50 |
| `GET /api/bars/{symbol}?period=day\|week\|month` | `[{date, open, high, low, close, volume}]` (see 6.3) |
| `GET /api/today/{symbol}` | today's live bar, or 204 when the market is not open today |
| `GET /api/analyses/{symbol}` | the instrument's saved IDS analyses, decoded (6.4) |
| `GET/PUT /api/drawings/{symbol}` | the app's own drawings for the instrument (opaque JSON, at most 256 KB) |

### 6.3 Prices

- The store's daily bars, with held days left out. Bad highs and lows are trimmed with
  `BadPrints`, as IDS's charts are.
- **History before the store's first day,** for instruments with an IDS key:
  - IDS's high–low pairs from the classic tables (`ClassicLayout.ReadSeries`), as they are now:
    already adjusted at the join once the service has written them;
  - only when the History row is no longer original (Updated after 3 Oct 2003). Otherwise there
    is no join ratio yet, and the old part is left out rather than shown at the wrong level;
  - repeated padding days are dropped;
  - shown with open = close = midpoint and no volume.
- **Weekly and monthly views** are built from the days: open of the first day, high and low
  over all days, close of the last day, volume summed. Weeks are keyed by Monday and months by
  their first day.

### 6.4 Saved analyses

`AnalysisStream.Decode(byte[]) → AnalysisDrawing?` reuses the S5 grammar. It returns:
- header: period, reference price, display-upto date;
- anchors: date, price, children;
- children:
  - angles: periods, points, time-unit byte, end date;
  - percentage lines: percent, end date;
  - retracements: ratio, two prices;
  - time cycles: value, unit byte;
- notes: date, price, lines.

The API adds each analysis's title, description (`Discription`) and folder name
(`Private.V20\folders.DB`). The page draws, using what the bench confirmed (IDS labels "2x1 Daily", "-1x2 Calendar", "191x10 Monthly";
percentage lines at the anchor × (1 + percent / 100); a 0.5 retracement halfway):
- **angles:** price = anchor price + points × (units since the anchor) / periods, with units by the unit
  byte: 1 = trading days, 2 = weeks (inferred, drawn dashed), 3 = months, 4 = calendar days;
- **percentage lines:** horizontal, at anchor × (1 + percent / 100);
- **retracements:** horizontal, at from + ratio × (to − from), for ratios 0 to 1. Others (−2, 2, 50 are
  seen) do not fit that rule on the bench. They are left out, and the analysis is marked "partly shown";
- **time cycles:** vertical, at the anchor + the value in the unit byte's units (1 = trading days). Their
  exact position is not confirmed on the bench, so they are drawn dashed;
- **notes:** text at their date and price.

### 6.5 The page

```
┌ IDS Charts ───────────────────────────────────────────────────────────────┐
│ [search: name or symbol      ]  Day Week Month   Candles|Bars|High-low     │
│ ┌ Instruments ─────┐ ┌ Barclays PLC  BARC.L  412.3  +1.2%  (15 min delay) ┐│
│ │ Indices           │ │                                                    ││
│ │ FTSE 100  ▸       │ │              chart, drawings, analyses            ││
│ │ FTSE 250  ▸       │ │                                                    ││
│ │ ETFs      ▸       │ ├────────────────────────────────────────────────────┤│
│ └───────────────────┘ │ volume / RSI / MACD panes                          ││
│ Tools: ✎ Angle fan  ⅛ Retrace  ⟂ Cycles  ─ Line  ⌫ Delete   Indicators ▾   │
│ Saved IDS analyses ▾ (tick to show)                                         │
└────────────────────────────────────────────────────────────────────────────┘
```

- The last instrument and settings are remembered in the browser.
- Light and dark themes follow the system.

### 6.6 Indicators

The indicators live in a small JavaScript module (`indicators.js`) of pure functions, unit-tested
with `node --test`: `sma`, `ema`, `bollinger` (period, deviations), `rsi(14)` and
`macd(12, 26, 9)`.

## 7. Testing

- **C#:** API tests against a temporary store, classic folder and drawings file (xUnit, an
  in-process host on a free port). Tests for joining old IDS history, weekly and monthly
  aggregation, held days, decoding analyses, and the drawings round trip and size limit.
- **JS:** `node --test` for the indicators and the Gann geometry (angle price at bar n,
  retracement levels).
- **End to end:** a Playwright script (`tests/web/smoke.mjs`) starts `IdsTool web` on a fixture
  store, searches, opens a chart, switches periods, draws a fan and checks it persists, and
  takes screenshots for review.

## 8. Left to the builder

The page's styling; file layout under `wwwroot`; the drawing JSON shape; how the Start menu
shortcut opens the browser (a `.url` file or the exe with `--charts`); and the order of tasks.
