# IDS Charting with IDS Price Service: user manual

> **Status:** everything in this manual works on the test setup, a Windows compatibility layer
> on Linux. It has **not yet been tried on a real Windows 11 PC**. Please report any error
> message you see.

IDS Charting stopped receiving prices on **3 October 2003**, when the IDS data service closed.
This kit does two things:

1. It runs **IDS Charting** on Windows 10 and 11, with your charts, folders and saved Gann
   analyses.
2. It adds **IDS Price Service**, a small program that keeps the charts up to date with free
   prices from Yahoo Finance. It writes the day's prices every weekday evening and shows
   today's bar while the market is open.

IDS Charting itself is not changed in any way. IDS Price Service only adds prices to its data
and answers its requests for today's prices.

**Contents**

1. [What you need](#1-what-you-need)
2. [Installing IDS Charting](#2-installing-ids-charting) (steps 1–5)
3. [Installing IDS Price Service](#3-installing-ids-price-service) (steps 6–7)
4. [Everyday use](#4-everyday-use)
5. [About the prices](#5-about-the-prices)
6. [Backups and starting again](#6-backups-and-starting-again)
7. [Removing IDS Price Service](#7-removing-ids-price-service)
8. [Troubleshooting](#8-troubleshooting)
9. [Where things are](#9-where-things-are)
10. [Using IDS Charting without IDS Price Service](#10-using-ids-charting-without-ids-price-service)

## 1. What you need

- A Windows 10 or 11 PC with an internet connection, and the password of an administrator
  account for installing.
- `ids-win11-kit.zip`, unzipped anywhere. It holds this manual, the three `.bat` files and the
  `IdsPriceService` folder.
- `idswin.zip`: the IDS Charting program folder, with your data. **Keep a copy of it
  somewhere safe**, because [starting again](#6-backups-and-starting-again) uses it.
- `bde52.exe`: the installer for the Borland Database Engine 5.2, the database IDS Charting
  uses. It is the same one that was on the XP machine.

## 2. Installing IDS Charting

1. **Copy the program folder to `C:\IDSWin`**, so that `C:\IDSWin\IdsWinV2.exe`,
   `C:\IDSWin\Shared\` and `C:\IDSWin\Private.V20\` exist.
   It must be exactly this path, because the program has it built in. Do not put it under
   `C:\Program Files`.
2. **Install the database engine.** Right-click `bde52.exe` and choose *Run as administrator*.
   Leave **"Install BDE 5.2"** ticked and accept the default folder
   (`C:\Program Files (x86)\Borland\Common Files\BDE`). Click Next three times, then Finish.
3. **Run `setup-idswin.bat`**: right-click it and choose *Run as administrator*. It:
   - moves the 1997 database-engine files out of `C:\IDSWin` into `C:\IDSWin\_old_bde`.
     Otherwise Windows would load those instead of the newly installed engine;
   - creates `C:\IDSWin\NetDir` and lets normal users write to `C:\IDSWin`;
   - turns on the **Price Tails** setting. *Without it, every chart is blank*;
   - applies the database engine's shared-memory fix for modern PCs;
   - puts an **IDS Charting** shortcut on the desktop.
4. **Move the database engine's lock file out of `C:\`**, because Windows 11 does not let
   normal users write there:
   1. Right-click `C:\Program Files (x86)\Borland\Common Files\BDE\BDEADMIN.EXE` and choose
      *Run as administrator*.
   2. On the *Configuration* tab, open *Drivers*, then *Native*, then **PARADOX**.
   3. Set **NET DIR** to `C:\IDSWin\NetDir`.
   4. Choose *Object → Apply* from the menu, then OK.
5. **Start IDS Charting** from the desktop shortcut.

Windows may warn that a program "is not recognised" (*Windows protected your PC*). If it does,
choose *More info*, then *Run anyway*.

## 3. Installing IDS Price Service

6. **Install it.**
   1. Check that the `IdsPriceService` folder is next to `install-price-service.bat`.
   2. **Close IDS Charting.**
   3. Right-click `install-price-service.bat` and choose *Run as administrator*. Do this signed
      in as the person who uses IDS Charting.

   The script:
   - copies the program to `C:\Program Files (x86)\IDS Price Service`;
   - registers IDS's own price server (`ReutersPriceServer.exe`), which fetches today's prices
     for the charts;
   - points IDS Charting's *Price Tails* at IDS Price Service. The old settings are kept, and
     removing IDS Price Service puts them back;
   - makes IDS Price Service start with Windows, and starts it now.

   The window ends with "Done.", and a coloured **dot** appears by the clock. It may be hidden
   under the **^** arrow; drag it next to the clock to keep it in sight.
7. **Wait for the first update.**
   - It downloads the price history:
     - for instruments IDS already had, from October 2003 to today;
     - for new ones, the last 12 months.
   - This takes **10 to 20 minutes**. Hover over the dot to see how it is going.
   - **Keep IDS Charting closed until the dot turns green.**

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
| **Update now** | Runs an update straight away. |
| **Self-test** | Checks the price store, the connection to Yahoo, the IDS tables, the link for today's prices, and IDS Charting's settings. |
| **Export logs** | Puts a zip on the desktop. Send it when something goes wrong. |
| **Edit ETF list** | Opens the list of ETFs to follow (see below). |
| **Open log** | Shows today's log. |
| **Exit** | Stops IDS Price Service until you next sign in to Windows. |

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
  - They are not yet in the *Analysed* folders. To add one, open its chart, choose
    *File → Save In*, and pick a folder.
- **Instruments that are not kept up to date** still open, but their prices stop on
  3 October 2003. This is everything else in IDS's old data: commodities, currencies, US
  stocks, and UK shares that are not in today's FTSE 100 or FTSE 250 (for example, companies
  taken over since 2003).

### Saved analyses

Saved analyses open as before.

**Known, not fixed yet:** for about 47 shares, the old prices were adjusted to match the new
ones (see [About the prices](#5-about-the-prices)). On those shares, saved analyses open with
their drawings away from the bars. A fix is planned.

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
wrote, and a restored backup no longer matches it. Use a fresh start instead, or ask for help.

**Fresh start**, if the IDS data is damaged, or the dot says "not the original IDS data":

1. Choose *Exit* from the dot's menu, and close IDS Charting.
2. Replace `C:\IDSWin\Shared` and `C:\IDSWin\Private.V20` with the folders from `idswin.zip`.
   This also removes anything saved in IDS Charting since the install, such as new analyses.
3. Start IDS Price Service again: sign out and back in, or double-click `IdsPriceService.exe`
   in `C:\Program Files (x86)\IDS Price Service`. It writes all the prices again from what it
   has already downloaded.

## 7. Removing IDS Price Service

1. Choose *Exit* from the dot's menu.
2. Right-click `uninstall-price-service.bat` and choose *Run as administrator*.

IDS Charting's old *Price Tails* settings are put back, and IDS Price Service no longer starts
with Windows. The charts keep the prices already written. The downloaded prices, logs and
backups stay in `%LOCALAPPDATA%\IDS Price Service` until you delete that folder.

## 8. Troubleshooting

| Problem | What to do |
|---|---|
| `Runtime error 217` when IDS Charting starts | The database engine is not installed, or the old engine files are still in `C:\IDSWin`: repeat steps 2 and 3. |
| Charts open but are completely blank | The Price Tails setting is missing (step 3). Without IDS Price Service, *Display Upto* may be after October 2003 (see [section 10](#10-using-ids-charting-without-ids-price-service)). |
| "An error occurred while attempting to initialize the Borland Database Engine (error $2501)" | Repeat step 3 and restart the PC. |
| "Network initialization failed" or `PDOXUSRS.NET` errors | Set NET DIR (step 4). |
| "Directory is controlled by other .NET file" | Close IDS Charting, then delete the `*.NET` and `*.LCK` files in `C:\IDSWin\NetDir`, `C:\IDSWin\Shared` and `C:\IDSWin\Private.V20`. |
| The window and text are tiny on a high-resolution screen | Right-click the shortcut → Properties → Compatibility → Change high DPI settings → tick *Override* → choose *System*. |
| The dot stays amber: "Close IDS Charting to finish the update" | Close IDS Charting. The update carries on within a minute, and the dot turns green when it is done. |
| The dot is red | Hover over it for the reason. Run *Self-test*, then *Export logs*, and send the zip. |
| No bar for today, or the *Today* panel is empty | Today's bar only shows on weekdays, from the 08:00 open until the evening update. Check that *View → DDE Setup → Enable DCOM Price Server* is ticked; *Self-test* checks the link. |
| Nothing happens when IDS Price Service is started | It is already running: its dot is by the clock, perhaps under the ^ arrow. |
| A chart has one very long bar | Yahoo sometimes sends a bad price. The large ones are trimmed or held back (see [About the prices](#5-about-the-prices)), but smaller ones can get through. Please report the instrument and the date. |
| Hovering over the dot shows "N suspicious days held back" | A day moved more than 50% and is waiting for the next day to confirm it. Usually this clears by itself the next day. |

The quickest thing to send whenever something goes wrong is the zip from **Export logs**. A
phone photo of the screen is fine for anything else.

## 9. Where things are

| Place | What is there |
|---|---|
| `C:\IDSWin` | IDS Charting. `Shared` holds the prices; `Private.V20` holds your folders, saved analyses and settings. |
| `C:\Program Files (x86)\IDS Price Service` | The IDS Price Service program. |
| `%LOCALAPPDATA%\IDS Price Service` | `prices.db`: every price downloaded. `etfs.txt`: the ETF list. `logs`, `backups`, and `settings.json`. |

To open `%LOCALAPPDATA%`, type it in the File Explorer address bar.

## 10. Using IDS Charting without IDS Price Service

Without IDS Price Service, the prices stop on **3 October 2003**. A chart opens on today's date,
so a newly drawn chart looks empty until you set **Display Upto** (top toolbar) to
`03/10/2003` or earlier and click **Draw Chart**. Saved analyses in the left panel open at their
saved dates.

The message *"Failed to get data for 'Price Tails'"* is then harmless: Price Tails used to fetch
live prices from an IDS server that no longer exists.
