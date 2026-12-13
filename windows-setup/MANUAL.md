# IDS Charting with IDS Price Service: user manual

> **Status:** everything in this manual works on the test setup, a Windows compatibility layer
> on Linux that programs see as Windows 10. It has **not yet been tried on a real Windows 10 or
> 11 PC**. Please report any error message you see.

IDS Charting stopped receiving prices on **3 October 2003**, when the IDS data service closed.
One file, **`IDS Setup.exe`**, sets up two things:

1. **IDS Charting** on Windows 10 or 11, with your charts, folders and saved Gann analyses.
2. **IDS Price Service**, a small program that keeps the charts up to date with free prices
   from Yahoo Finance. It writes the day's prices every weekday evening and shows today's bar
   while the market is open.

IDS Charting itself is not changed in any way. IDS Price Service only adds prices to its data
and answers its requests for today's prices.

It also brings **IDS Charts**, a new, modern charting page that works alongside IDS Charting
(see [IDS Charts](#ids-charts-the-new-charts)).

**Contents**

1. [What you need](#1-what-you-need)
2. [Installing](#2-installing)
3. [If Windows blocks the setup file](#3-if-windows-blocks-the-setup-file)
4. [Everyday use](#4-everyday-use)
5. [About the prices](#5-about-the-prices)
6. [Backups and starting again](#6-backups-and-starting-again)
7. [Updating and removing](#7-updating-and-removing)
8. [Troubleshooting](#8-troubleshooting)
9. [Where things are](#9-where-things-are)
10. [Using IDS Charting without IDS Price Service](#10-using-ids-charting-without-ids-price-service)

## 1. What you need

- A Windows 10 or 11 PC with an internet connection.
- The password of an administrator account, or to be signed in as one: Windows asks for
  permission once during setup.
- **`IDS Setup.exe`** (about 90 MB). It carries everything: IDS Charting with your data, the
  database engine IDS Charting needs, and IDS Price Service. Keep a copy of it: it is also how
  you [start again from the original data](#6-backups-and-starting-again).

## 2. Installing

1. **Sign in as the person who uses IDS Charting.**
2. **Double-click `IDS Setup.exe`.** (Not *Run as administrator*: if Windows then runs it as
   another account, setup says so and asks you to double-click it instead.) A window shows what it sets up:
   - IDS Charting in `C:\IDSWin`. If IDS Charting is already there, it is kept as it is, with
     its data;
   - the database engine IDS Charting needs;
   - IDS Price Service.
3. **Click Install.** Windows asks *"Do you want to allow this app to make changes to your
   device?"*, with "Unknown publisher". Click **Yes**.
4. Each line gets a tick (√). At the end the window says **Done**, and a coloured **dot**
   appears by the clock. It may be hidden under the **^** arrow; drag it next to the clock to
   keep it in sight. Click **Close**.
5. **Wait for the first update.** It writes the price history into IDS Charting:
   - for instruments IDS already had, from October 2003 to today;
   - for new ones, the last 12 months.

   This takes **10 to 20 minutes**. Hover over the dot to see how it is going. **Keep IDS
   Charting closed until the dot turns green.**
6. Start **IDS Charting** from the desktop shortcut, or from the Start menu.

Setup also puts *IDS Price Service* in the Start menu (it starts the dot if you closed it), and
an entry in *Settings → Apps* for removing it.

If Windows' permission question is answered **No**, nothing on the computer is changed: click
Install again when you are ready. If `C:\IDSWin` already holds something other than IDS
Charting, setup stops and says so; move that folder somewhere else first.

## 3. If Windows blocks the setup file

The setup file is not signed by a publisher Windows knows, so Windows may stop it the first
time:

- **"Windows protected your PC"** (SmartScreen): click *More info*, then *Run anyway*. This
  happens once; the installed program does not ask again.
- **"Smart App Control blocked an app that may be unsafe"**, with no *Run anyway*: Smart App
  Control is on. It exists only on Windows 11 PCs that were set up fresh, and it blocks any
  program without a known signature, which includes IDS Charting itself. To use IDS Charting,
  turn it off: *Start → Windows Security → App & browser control → Smart App Control settings
  → Off*. On some Windows versions it cannot be turned back on without resetting Windows.

## 4. Everyday use

### The dot by the clock

| Dot | Meaning |
|---|---|
| **Green** | Prices are up to date. Hover over it to see the last day. |
| **Amber** | One of these, and hovering over the dot says which: an update is running; it is waiting for IDS Charting to be closed; or some instruments could not be updated. |
| **Red** | The last update failed, or the prices are more than a day behind. Hover over the dot for the reason. |

Right-click the dot for these:

| Menu item | What it does |
|---|---|
| **Open charts** | Opens IDS Charts in your web browser (double-clicking the dot does the same). |
| **Update now** | Runs an update straight away. |
| **Self-test** | Checks the price store, the connection to Yahoo, the IDS tables, the link for today's prices, and IDS Charting's settings. |
| **Export logs** | Puts a zip on the desktop. Send it when something goes wrong. |
| **Edit ETF list** | Opens the list of ETFs to follow (see below). |
| **Manual** | Opens this manual. |
| **Open log** | Shows today's log. |
| **Exit** | Stops IDS Price Service until you next sign in to Windows, or start *IDS Price Service* from the Start menu. |

### When prices are updated

- **Every weekday at 17:30**, UK time. The update writes that day's prices. The day's prices
  count as final from 17:15, after the closing auction, allowing for the feed's 15-minute delay.
- **When the PC is started after missing an update**: for example, when it was off on Friday
  evening and is started on Monday morning.
- **Again 30 minutes later** (up to three more times) if some instruments could not be updated,
  for example when Yahoo did not answer. Instruments that are already up to date are not
  downloaded again.
- **Whenever you choose Update now.**

**While IDS Charting is open**, an update only downloads; it does not change the charts. The
dot stays amber ("Close IDS Charting to finish the update"). When you close IDS Charting, the
charts are updated within a minute and the dot turns green.

A backup of the IDS data is made before every update that writes to it (see
[section 6](#6-backups-and-starting-again)).

### Today's prices during the day

On weekdays, from the market's open at 08:00 (UK time) until the evening update, each chart
shows **today's range as a bar** after the last full day. The **Today** panel at the bottom
shows the time, the change and the last price. These prices are about **15 minutes behind**
the market, and are refreshed at most every 5 minutes. At weekends, on bank holidays and before the market opens,
there is no bar for today.

This needs *View → DDE Setup → Enable DCOM Price Server* to be ticked, and IDS Charting
forgets that setting each time. So IDS Price Service ticks it for you about 10 seconds after IDS
Charting starts: the DDE Setup window flashes up and closes by itself. If it cannot, the dot
says so, and you can tick it yourself.

### Finding instruments

- **Instruments IDS already had** are where they always were: in your folders on the
  *Analysed* tab, and by name.
- **New instruments**, such as companies that joined the FTSE since 2003, and ETFs: type part
  of the name in the **Aprox. Name of Chart** box. They appear the next time IDS Charting is
  started after the update that added them.
- **Today's index lists** are in three folders on the *Analysed* tab, kept up to date after
  each update:
  - **FTSE 100 now** and **FTSE 250 now**: every share in that index today, new and old;
  - **ETFs**: every ETF on your ETF list.

  Double-click a name to open its daily chart. When a share joins an index it is added; when
  it leaves, it is taken out.
  - Your own work is never touched: your other folders stay as they are. If you save an analysis
    into one of these entries, move it, or delete it, it is yours and stays as you left it.
  - If you delete one of the three folders, it is not made again. If one of your folders already
    has one of these names, the new folder is called, e.g., *FTSE 100 now (Price Service)*.
  - After *Start again from the original IDS data* (in the setup), the three folders are made
    again by the next update.
- **Instruments that are not kept up to date** still open, but their prices stop on
  3 October 2003. This is everything else in IDS's old data: commodities, currencies, US
  stocks, and UK shares that are not in today's FTSE 100 or FTSE 250 (for example, companies
  taken over since 2003).

### Saved analyses

Saved analyses open as before.

**Shares whose old prices were adjusted.** For about 47 shares, the old prices were adjusted to
match the new ones (see [About the prices](#5-about-the-prices)). Their saved analyses (about 60)
are adjusted the same way during the first update, so the drawings stay on the bars:

- anchor points, retracements and notes move with the prices;
- each Gann angle keeps its exact slope against the bars. Its label then shows the adjusted
  points per 10 periods (or per 100 or 1000, where that is needed to keep the slope exact):
  for example, a 24x1 angle on a share whose prices were multiplied by 0.796 now reads
  **191x10**;
- time cycles, percentage lines and the text of notes are not changed. A note that quotes a
  price keeps the old figure.

Only analyses saved before October 2003 are adjusted, once, and a backup is made first. An
analysis you save in IDS Charting while the update runs is left as you saved it. If a share is
split again in future, its analyses are not moved, as IDS itself did not move them.

### IDS Charts: the new charts

IDS Charts is a modern charting page for the same prices. It opens in your web browser, but it
runs on your own PC: nothing goes over the internet, and it works only while IDS Price Service
(the dot) is running. Open it with **Open charts** in the dot's menu, by double-clicking the dot,
or with **IDS Charts** in the Start menu.

- **Instruments:** the list on the left is in groups: *Indices*, *FTSE 100*, *FTSE 250*, *ETFs*,
  and *Other*: shares no longer in either index, or not checked yet (the index lists are checked
  once a week, so a share that leaves an index moves to *Other* within a week). Type part of a name or symbol in the box at the
  top.
- **Overview** (the tab at the top left): one line per instrument, like IDS Charting's *General
  Summaries*. It shows:
  - the last close and its date (in grey if a newer close has not arrived yet);
  - the change over a day, a week, a month, the year to date and a year, green up and red down;
  - **Momentum**: the change over the last year, leaving out the last month. Shares that rose most
    over a year have tended to keep doing better for a while; the last month is left out because
    very recent winners often pull back first. **Rank** puts it from 1 to 100 (100 = strongest)
    among the lines shown, so choosing *FTSE 250* ranks the FTSE 250 shares against each other;
  - the 52-week high and low, and how far below the high it is;
  - RSI (in bold at 70 and over, or 30 and under);
  - where the close is against its 50-day and 200-day averages;
  - the last day's volume against its 20-day average (1.00× is normal).

  Click a heading to sort by it (again to turn it round), choose a group with the buttons, or type
  in the box at the top to find a name. Click a line to open its chart.

  **Market health**, the two lines above the table, shows how broad a move is in the FTSE 100
  and FTSE 250: the share of companies above their 200-day and 50-day averages, how many rose and
  fell on the day, and how many made a new 52-week high or low. A rising index with fewer and
  fewer shares above their averages is a narrow, weaker rise.
- **Charts:**
  - **Day**, **Week** or **Month**;
  - **Candles**, **Bars**, or **High–low** bars as IDS Charting draws them;
  - the mouse wheel zooms, dragging moves the chart, and the line at the top shows the bar under
    the mouse.

  Shares IDS already had go back as far as IDS Charting's own history. Days before October 2003
  have only a high and a low, as in IDS Charting.
- **Today's bar** appears during the day, about 15 minutes behind, as in IDS Charting.
- **Indicators** (menu at the top):
  - an average, like IDS Charting's *Average*;
  - an exponential average;
  - Bollinger bands, IDS Charting's *Average* with *Deviation*;
  - volume;
  - RSI and MACD, in their own panes underneath;
  - **ATR (14)**, in its own pane: the Average True Range, how far the price typically moves in
    one bar (a day, week or month). Use it to judge whether a stop is inside the normal swings;
  - **Volatility stop**: a red stepped line under the price, the highest high of the last 22 bars
    minus 3 × ATR. It rises with the price and never allows for less than the normal swings.
- **Compare with** (box at the top, like IDS Charting's *Comparative* chart): choose another
  instrument, e.g. the FTSE 100 Index. It is drawn as a gold line, starting from the same price
  as the chart at the first bar on screen, so you can see which did better from there. Move the
  chart and it starts again from the new first bar. Tick **Relative strength** (IDS Charting's
  *Relative* chart) for a pane underneath with the ratio of the two: rising means the chart's
  instrument is doing better. **×** stops comparing.
- **Save picture** and **Print** (top right of the chart): a picture (PNG, in your Downloads) or a
  print of the chart as it is on screen, with its name, period and last price. Both have a white
  background, even when Windows is in dark mode. In dark mode the chart is drawn again for a
  moment to make them, so a price scale or pane size you changed by dragging goes back to normal.
  Printing from the browser's own menu (Ctrl+P) prints the chart, or the overview, as it is on
  screen.
- **Your saved IDS analyses** are listed at the bottom left. Tick one to draw it on the chart, with
  its anchor points, angles, percentage lines, retracements and notes. They are drawn from the
  same saved analyses as in IDS Charting, and are not changed. Time cycles are drawn dashed: their
  exact position is still being checked against IDS Charting.
- **Gann tools** (the row above the chart):
  - **Angle fan:** click a high or a low. The nine Gann angles (1x8 to 8x1) are drawn from it,
    up from a low or down from a high. The **1x1 =** box sets the price per bar of the 1x1 angle,
    like IDS Charting's *Angle Points / Per Time Period*. It starts at the share's typical bar
    range.
  - **Retrace:** click the start of a move, then its end. The eighths and thirds are drawn.
  - **Cycles:** click a bar. Lines are drawn every *n* bars after it.
  - **Line:** a horizontal line at a price.
  - **VWAP:** click a bar, such as a high or a low you would anchor a Gann fan on. The
    volume-weighted average price from that bar to today is drawn: the average price paid by
    everyone who traded since. Price above it means buyers since then are in profit. It needs
    volume, so it says so for IDS's history before 2003; *partial volume* means half the days or
    fewer had volume.
  - **Size:** shows how many shares to buy so that a fall to your stop loses no more than your
    **Risk £**. It starts with the volatility stop; click a price on the chart to use your own
    stop. For example: *Buy 2,500 shares (£6,250). Risk £500. Stop 20p below = 1.4 ATRs (daily).*
    A stop under 1 ATR away is likely to be hit by normal swings.
  - **Delete:** click one of your drawings.
  - **Pointer** (or Esc) goes back to moving the chart.

  Your drawings are saved for each instrument, and are there the next time you open it.

IDS Charts is the first step towards a modern replacement for IDS Charting. Use whichever you
prefer: they show the same prices.

### Adding or removing ETFs

1. Right-click the dot and choose **Edit ETF list**. The list opens in Notepad.
2. Put one ETF per line: its **Yahoo symbol**, then optionally a comma and a name, e.g.
   `ISF.L, iShares Core FTSE 100`.
   - London-listed symbols end in `.L`. You can look a symbol up on Yahoo Finance.
   - Lines starting with `#` are ignored.
3. Save the file.

The next update adds new ETFs, with 12 months of history. An ETF you remove from the list is no
longer updated; its chart keeps the prices it already has.

## 5. About the prices

| | |
|---|---|
| **Source** | Yahoo Finance: free, no account needed. The lists of FTSE 100 and FTSE 250 members come from Wikipedia. |
| **What is covered** | The **FTSE 100** and **FTSE 250** indices; their current members, about 350 shares; and the ETF list, which starts with 6 ETFs (FTSE 100, FTSE 250, S&P 500, FTSE All-World, UK gilts, gold). |
| **Index members** | The lists are checked once a week, and companies that join are added. Companies that leave an index are still updated. A share for which Yahoo has had no prices for 5 trading days (taken over or delisted) is no longer updated, and its chart keeps the prices it has. |
| **How often** | **Daily**: every weekday at 17:30 UK time, for that day. **During the day**: today's bar, about 15 minutes delayed. |
| **History** | Shares and indices IDS already had (111 of them, including both indices) run on from IDS's own data, with October 2003 to today filled in. New ones start 12 months back. |
| **What IDS shows** | Daily, weekly and monthly **highs and lows**, because IDS Charting draws high–low bars only. Weekly and monthly bars are built from the daily ones. Opening and closing prices and volumes are downloaded and kept, but IDS does not show them. |
| **Units** | Most London shares in **pence**, indices in points, and ETFs in the currency they trade in on the London Stock Exchange. Some are in US dollars, such as the S&P 500 ETF. |
| **Adjustments** | Adjusted for **share splits**, consolidations and rights issues; *not* for dividends. To avoid a jump where IDS's old prices meet the new ones, the old prices of a share are multiplied by the same factor Yahoo has applied to that share since 2003. For most shares the factor is 1, so nothing changes. |
| **Checks** | A high or low far outside the day's open and close, and far beyond the usual daily range, is trimmed back: Yahoo sometimes sends a bad price. A day that moves more than 50% is **held back** until the next day confirms it, unless a share split explains it. The last 30 days are checked again at every update, and if Yahoo has revised a share's past prices, the whole history is downloaded again. |
| **Not covered** | Real-time prices, prices within the day (beyond today's range), and the markets IDS had that are not listed above. |

These free prices are for **personal use**, under Yahoo's terms.

IDS Price Service connects only to Yahoo Finance and Wikipedia, and sends nothing about you. It
answers IDS Charting's requests for today's prices on the PC itself only; nothing outside the
PC can reach it.

## 6. Backups and starting again

**Backups.** A backup (a zip of `Shared` and `Private.V20`) is made before every update that
writes to the IDS data. They are in `%LOCALAPPDATA%\IDS Price Service\backups`. The last 10 are
kept, and so is the very first one, from before IDS Price Service wrote anything.

Please don't restore a backup yourself: IDS Price Service keeps its own record of what it
wrote, and a restored backup no longer matches it. Start again instead, or ask for help.

**Starting again from the original IDS data**, if the IDS data is damaged, or the dot says
"not the original IDS data":

1. Close IDS Charting.
2. Double-click `IDS Setup.exe`. It says IDS Price Service is already installed.
3. Click **Start again from the original IDS data**, and confirm.
   - This puts back IDS Charting's data as it was in 2003, and **removes anything saved in IDS
     Charting since the install, such as new analyses.** A backup of what you had is made
     first.
   - IDS Price Service then writes all the prices again from what it has already downloaded.
     Keep IDS Charting closed until the dot turns green.

## 7. Updating and removing

**Updating.** To install a newer `IDS Setup.exe`, double-click it and click **Install**. It
replaces the program, keeps all prices, settings and IDS data, and normally needs no permission
question. Running the same version again offers **Repair**, which checks every setting again.
An older setup file never replaces a newer installed version.

**Removing IDS Price Service.** *Settings → Apps → Installed apps* (on Windows 10: *Settings →
Apps → Apps & features*) → **IDS Price Service** → *Uninstall*.

- IDS Charting's old *Price Tails* settings are put back, and IDS Price Service no longer starts
  with Windows.
- It asks whether to **delete the downloaded prices, logs and backups too**. The answer
  normally is **No**: keeping them makes a later reinstall quick.
- IDS Charting, its data and the database engine stay, and the charts keep the prices already
  written.

If you delete the downloaded prices and install again later, IDS Price Service refuses to write
to IDS data it no longer recognises. Then use *Start again from the original IDS data* (section
6).

## 8. Troubleshooting

| Problem | What to do |
|---|---|
| `Runtime error 217` when IDS Charting starts | The database engine is not set up: run `IDS Setup.exe` again and click **Repair**. |
| Charts open but are completely blank | Run `IDS Setup.exe` again and click **Repair**: it puts back the *Price Tails* setting. Without IDS Price Service, *Display Upto* may be after October 2003 (see [section 10](#10-using-ids-charting-without-ids-price-service)). |
| "An error occurred while attempting to initialize the Borland Database Engine (error $2501)" | Run `IDS Setup.exe` again, click **Repair**, then restart the PC. |
| "Network initialization failed" or `PDOXUSRS.NET` errors | Run `IDS Setup.exe` again and click **Repair**. If setup says to set NET DIR in BDE Administrator, follow its steps. |
| "Directory is controlled by other .NET file" | Close IDS Charting, then delete the `*.NET` and `*.LCK` files in `C:\IDSWin\NetDir`, `C:\IDSWin\Shared` and `C:\IDSWin\Private.V20`. |
| The window and text are tiny on a high-resolution screen | Right-click the shortcut → Properties → Compatibility → Change high DPI settings → tick *Override* → choose *System*. |
| Setup says "Windows did not give permission" | The permission question was answered No, or not in time. Nothing was changed: click **Install** again and answer **Yes**. |
| Setup says "Close IDS Charting first" | Close IDS Charting, then click Install again. |
| The dot stays amber: "Close IDS Charting to finish the update" | Close IDS Charting. The update carries on within a minute, and the dot turns green when it is done. |
| The dot is red | Hover over it for the reason. Run *Self-test*, then *Export logs*, and send the zip. |
| No bar for today, or the *Today* panel is empty | Today's bar only shows on weekdays, from the 08:00 open until the evening update. Check that *View → DDE Setup → Enable DCOM Price Server* is ticked; *Self-test* checks the link. |
| Nothing happens when IDS Price Service is started | It is already running: its dot is by the clock, perhaps under the ^ arrow. |
| *Open charts* says IDS Charts is not running | IDS Charts uses the first free port from 18732 to 18751 (each Windows user on the PC gets their own). If other programs use all of them, put a free port in `%LOCALAPPDATA%\IDS Price Service\settings.json`, e.g. `{ "WebPort": 18800 }`, then *Exit* and start IDS Price Service again. |
| A chart has one very long bar | Yahoo sometimes sends a bad price. The large ones are trimmed or held back (see [About the prices](#5-about-the-prices)), but smaller ones can get through. Please report the instrument and the date. |
| Hovering over the dot shows "N suspicious days held back" | A day moved more than 50% and is waiting for the next day to confirm it. Usually this clears by itself the next day. |

The quickest thing to send whenever something goes wrong is the zip from **Export logs**. A
phone photo of the screen is fine for anything else.

## 9. Where things are

| Place | What is there |
|---|---|
| `C:\IDSWin` | IDS Charting. `Shared` holds the prices; `Private.V20` holds your folders, saved analyses and settings. |
| `%LOCALAPPDATA%\Programs\IDS Price Service` | The IDS Price Service program, `mapping.csv` and this manual (`manual.html`, also under **Manual** in the dot's menu). |
| `C:\Program Files (x86)\Borland\Common Files\BDE` | The database engine IDS Charting needs. |
| `%LOCALAPPDATA%\IDS Price Service` | `prices.db`: every price downloaded. `drawings.db`: your IDS Charts drawings. `etfs.txt`: the ETF list. `logs`, `backups`, and `settings.json`. |

To open `%LOCALAPPDATA%`, type it in the File Explorer address bar.

## 10. Using IDS Charting without IDS Price Service

Without IDS Price Service, the prices stop on **3 October 2003**. A chart opens on today's date,
so a newly drawn chart looks empty until you set **Display Upto** (top toolbar) to
`03/10/2003` or earlier and click **Draw Chart**. Saved analyses in the left panel open at their
saved dates.

The message *"Failed to get data for 'Price Tails'"* is then harmless: Price Tails used to fetch
live prices from an IDS server that no longer exists.
