# Running IDS Charting (IdsWinV2) on Windows 10 / 11

> **Status:** Verified working under Wine (Windows compatibility layer) using
> exactly these steps: charts and saved Gann analyses display correctly.
> **Not yet tried on a real Windows 11 PC** - please report any error message.

## What you need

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

## Using it with the old data

The price data stops on **3 October 2003**. The chart opens on today's date, so a
newly drawn chart looks empty until you set **Display Upto** (top toolbar) to
`03/10/2003` (or earlier) and click **Draw Chart**. Saved analyses in the left
panel open at their saved dates.

The message *"Failed to get data for 'Price Tails'"* is harmless: Price Tails
fetched live prices from an IDS server that no longer exists.

## Troubleshooting

| Symptom | Fix |
|---|---|
| `Runtime error 217` at start-up | Database engine not installed, or old DLLs still in `C:\IDSWin` (steps 2-3) |
| Charts open but are completely blank | Price Tails setting missing (step 3), or Display Upto is after Oct 2003 |
| "An error occurred while attempting to initialize the Borland Database Engine (error $2501)" | Re-run step 3 and reboot |
| "Network initialization failed" / `PDOXUSRS.NET` errors | NET DIR (step 4) |
| "Directory is controlled by other .NET file" | Close the program, delete `*.NET` and `*.LCK` in `C:\IDSWin\NetDir`, `C:\IDSWin\Shared`, `C:\IDSWin\Private.V20` |
| Window/text tiny on a high-resolution screen | Shortcut -> Properties -> Compatibility -> Change high DPI settings -> Override -> *System* |
