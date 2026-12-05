# Running IDS Charting (IdsWinV2) on Windows 10 / 11

> **Status:** Verified working under Wine (Windows compatibility layer) using
> exactly these steps: charts and saved Gann analyses display correctly.
> **Not yet tried on a real Windows 11 PC** - please report any error message.

## What you need

- `ids-win11-kit.zip`, unzipped anywhere: these notes, the `.bat` files and the
  `IdsPriceService` folder.
- The `idswin` program folder (from `idswin.zip`).
- `bde52.exe` - the "BDE Information Utility" installer, which contains the
  Borland Database Engine 5.2 (the same one used on the XP machine).

## Steps

1. **Copy the program folder to `C:\IDSWin`** so that `C:\IDSWin\IdsWinV2.exe`,
   `C:\IDSWin\Shared\` and `C:\IDSWin\Private.V20\` exist.
   It must be exactly this path (the program has it built in), and *not* under
   `C:\Program Files`.
2. **Install the database engine:** right-click `bde52.exe` -> *Run as administrator*.
   Leave **"Install BDE 5.2"** ticked and accept the default folder
   (`C:\Program Files (x86)\Borland\Common Files\BDE`). Next -> Next -> Next -> Finish.
3. **Run `setup-idswin.bat`** (right-click -> *Run as administrator*). It:
   - moves the 1997 database-engine files out of `C:\IDSWin` into `C:\IDSWin\_old_bde`
     (otherwise Windows loads those instead of the newly installed 5.2 engine),
   - creates `C:\IDSWin\NetDir` and gives normal users write access to `C:\IDSWin`,
   - turns on the **Price Tails** setting - *without it every chart is blank*,
   - applies the BDE shared-memory fix for modern PCs,
   - creates an **IDS Charting** shortcut on the desktop.
4. **Move the BDE lock file out of `C:\`** (Windows 11 doesn't let normal users
   write there):
   open `C:\Program Files (x86)\Borland\Common Files\BDE\BDEADMIN.EXE`
   (right-click -> *Run as administrator*) -> *Configuration* tab -> *Drivers* ->
   *Native* -> **PARADOX** -> set **NET DIR** to `C:\IDSWin\NetDir` ->
   menu *Object -> Apply* -> OK.
5. Start **IDS Charting** from the desktop shortcut.

## Daily prices: IDS Price Service

IDS Price Service keeps the charts up to date with free, about 15-minute-delayed prices from Yahoo
Finance. It covers the FTSE 100 and FTSE 250 indices, their current members and a list of ETFs.
It runs as a small coloured dot by the clock.

6. **Install it.** The `IdsPriceService` folder must be next to `install-price-service.bat`.
   Close IDS Charting, then right-click `install-price-service.bat` and choose *Run as
   administrator*. Do this signed in as the person who uses IDS Charting. It:
   - copies the program to `C:\Program Files (x86)\IDS Price Service`;
   - registers IDS's own price server (`ReutersPriceServer.exe`), which fetches the live prices
     for the charts;
   - points IDS Charting's *Price Tails* at IDS Price Service. The old settings are kept, and
     uninstalling puts them back;
   - starts it with Windows, and starts it now.
7. **Wait for the first update.** It downloads the price history (the instruments IDS already
   had, from October 2003; new ones, the last 12 months), which takes 10 to 20 minutes. Keep
   IDS Charting closed until the dot turns **green**.

After that, prices are updated every weekday at **17:30** (UK time), and when the PC is
started after missing an update. A backup of the IDS data is made before each update that
writes to it (the last 10 are kept, and the very first one, from before the service wrote
anything, is kept for good; in `%LOCALAPPDATA%\IDS Price Service\backups`).

**While IDS Charting is open**, the update only downloads. The charts are updated once
IDS Charting is closed (the dot is amber until then). New instruments appear in IDS Charting's
list the next time it is started.

**Today's prices.** While the market is open, each chart shows today's range as a bar after the
last day. The "Today" panel at the bottom shows the time, change and last price. These need
*View > DDE Setup > Enable DCOM Price Server* to be ticked, which IDS Charting forgets each time.
IDS Price Service ticks it about 10 seconds after IDS Charting starts (the DDE Setup window
flashes up briefly). If it cannot, it says so, and you can tick it yourself.

| Dot | Meaning |
|---|---|
| Green | Up to date |
| Amber | Updating; or waiting for IDS Charting to be closed; or some instruments failed (see the log) |
| Red | The last update failed, or the prices are more than a day behind (hover over the dot for the reason) |

Right-click the dot for:
- **Update now**: runs an update straight away.
- **Self-test**: checks the price store, Yahoo, the IDS tables, the live-price link and IDS
  Charting's settings.
- **Export logs**: puts a zip on the desktop to send when something goes wrong.
- **Edit ETF list**: one `SYMBOL, Name` per line, using Yahoo symbols such as `ISF.L`. The next
  update adds new ones with 12 months of history.
- **Open log** and **Exit**.

To remove it: choose Exit from the dot's menu, then run `uninstall-price-service.bat` as
administrator. The charts keep the prices already written. The downloaded data stays in
`%LOCALAPPDATA%\IDS Price Service` until you delete that folder.

## Using it without IDS Price Service

The original price data stops on **3 October 2003**. The chart opens on today's date, so a
newly drawn chart looks empty until you set **Display Upto** (top toolbar) to
`03/10/2003` (or earlier) and click **Draw Chart**. Saved analyses in the left
panel open at their saved dates.

Without IDS Price Service, the message *"Failed to get data for 'Price Tails'"* is harmless:
Price Tails fetched live prices from an IDS server that no longer exists.

## Troubleshooting

| Symptom | Fix |
|---|---|
| `Runtime error 217` at start-up | Database engine not installed, or old DLLs still in `C:\IDSWin` (steps 2-3) |
| Charts open but are completely blank | Price Tails setting missing (step 3), or Display Upto is after Oct 2003 |
| "An error occurred while attempting to initialize the Borland Database Engine (error $2501)" | Re-run step 3 and reboot |
| "Network initialization failed" / `PDOXUSRS.NET` errors | NET DIR (step 4) |
| "Directory is controlled by other .NET file" | Close the program, delete `*.NET` and `*.LCK` in `C:\IDSWin\NetDir`, `C:\IDSWin\Shared`, `C:\IDSWin\Private.V20` |
| Window/text tiny on a high-resolution screen | Shortcut -> Properties -> Compatibility -> Change high DPI settings -> Override -> *System* |
| The dot stays amber "Close IDS Charting to finish the update" | Close IDS Charting; the update carries on within a minute, and the dot turns green when it is done |
| The dot is red | Hover over it for the reason, run *Self-test*, then *Export logs* and send the zip |
| No bar for today / the "Today" panel is empty | Only while the market is open, on a chart whose last day is the previous weekday. Check *View > DDE Setup > Enable DCOM Price Server* is ticked; *Self-test* checks the live-price link |
| Nothing happens when IDS Price Service is started | It is already running: its dot is by the clock, perhaps hidden under the ^ arrow |
| A chart has one very long bar | Yahoo sometimes sends a bad price. The service trims a high or low far outside the day's open and close, and holds back a day that moves more than 50% unless the next day confirms it. Smaller errors get through: please report them |

## Building the IdsPriceService folder (developer)

The `IdsPriceService` folder next to `install-price-service.bat` is the published program,
not kept in git. From the repository root:

```
dotnet publish src/IdsPriceService -c Release -r win-x86 --self-contained -p:PublishSingleFile=false -o win11-setup/IdsPriceService
```

It needs no .NET installed on the PC. `mapping.csv` (which IDS instrument each Yahoo symbol
writes to) is copied in from `config/mapping.csv`.
