# Windows 10 / 11 test checklist

Everything here works in the test setup (Wine on Linux, which programs see as Windows 10), but
nothing has been tried on a real Windows PC yet. Please go through the steps in order. For each
one, note **OK** or what happened instead, and send what the **Send me** line asks for. Note
whether the PC runs **Windows 10 or 11**.

The quickest thing to send, whenever something goes wrong, is the zip from **Export logs**
(right-click the coloured dot by the clock). A phone photo of the screen is fine for anything
else.

All you need is `IDS Setup.exe`. Keep a copy of it: it also starts everything again if the IDS
data ever gets into a bad state (see the end of this page).

## A. Installing

1. **Start setup**: signed in as the person who uses IDS Charting, double-click `IDS Setup.exe`
   (not *Run as administrator*).
   - Windows may warn that the program is not recognised ("Windows protected your PC"). Choose
     *More info*, then *Run anyway*.
   - If Windows says **Smart App Control** blocked it, with no *Run anyway*: see section 3 of
     `MANUAL.md`, and tell me.
   - **Expected:** a window "IDS Charting and IDS Price Service" listing what it sets up, and
     "Windows will ask once for permission to change the computer".
   - **Send me:** a photo of the window.

2. **Install**: click **Install**.
   - First answer **No** to Windows' permission question. **Expected:** "Windows did not give
     permission. Nothing on the computer was changed." Click Install again and answer **Yes**.
   - If Windows asks for another (administrator) account's password, say so: see "Things I could
     not check" below.
   - **Expected:** each line gets a √, the window says "Done", and a coloured dot appears by the
     clock (perhaps under the ^ arrow; drag it next to the clock). There is an *IDS Charting*
     shortcut on the desktop, and *IDS Price Service* in *Settings → Apps*.
   - **Send me:** a photo of the window, especially if a line has a ×.

## B. Using it

3. **First update**: leave IDS Charting closed. Hover over the dot now and then.
   - **Expected:** amber "Updating prices…", then a message that the first update is done,
     and the dot turns **green** "Prices up to date (…)" within about 20 minutes. Some
     instruments may show "N suspicious days held back": that is fine (see below).
   - **Send me:** the Export logs zip if it ends red or amber, or takes over 45 minutes.

4. **Self-test**: right-click the dot and choose *Self-test*.
   - **Expected:** every line starts with `OK`. With IDS Charting closed, the last line says
     "IDS Charting is not running"; that is fine.
   - **Send me:** a photo of the result if any line starts with `FAIL`.

5. **Charts**: start IDS Charting. Leave *Display Upto* on today's date, then draw each of these
   (daily):
   - **FTSE 100 Index (TO)**
   - **Barclays Bank PLC (TO)**
   - **Halfords**, which is new since 2003, so it has only the last 12 months
   - **iShares Core FTSE 100**, an ETF
   - **Expected:** each one ends on the last weekday before today (or today, after 17:30).
     There is no big jump in October 2003, where the old data meets the new. Your saved analyses
     still open.
   - **Saved analyses on adjusted shares**: the log (*Open log*) lists them in lines ending
     "saved analyses rescaled by …". Open two or three of those. **Expected:** the
     anchor points sit on highs and lows as before, and the Gann angles carry labels such as
     "191x10". **Send me:** a photo of any analysis whose drawings are away from the bars.
   - **Send me:** a photo of any chart that looks wrong, and its name.

6. **Today's prices**: on a weekday between 08:00 and 16:30 (UK time), after a day on which the
   update ran.
   - Start IDS Charting. About 10 seconds later the DDE Setup window should flash up and close
     by itself.
   - Draw **FTSE 100 Index (TO)** to today.
   - **Expected:** a bar for today after the last day, which moves during the day. The "Today"
     panel at the bottom shows the time, the change and the last price.
   - If there is no bar, open *View > DDE Setup*: is *Enable DCOM Price Server* ticked? Tick it,
     close the window, wait 10 seconds and look again.
   - **Send me:** whether the box was ticked by itself, whether ticking it by hand helped, and the
     Export logs zip. The log line "Live prices in IDS Charting: …" says what the service saw.
   - The bar only appears when the chart's last day is the previous weekday, which is how
     IDS Charting was made. On a Monday it is Friday. So if the daily update has not run, there
     is a dot instead of a bar.

7. **An update while IDS Charting is open**: on a weekday after 17:30, with IDS Charting open,
   right-click the dot and choose *Update now*.
   - **Expected:** the dot turns amber "…Close IDS Charting to finish the update". Close
     IDS Charting. Within a few minutes the dot turns green. Start IDS Charting again: today's
     day is on the charts.
   - **Send me:** the Export logs zip if the dot does not turn green, or if IDS Charting shows an
     error while open or when started again.
   - For now the service never writes while IDS Charting is open, to be safe. Once this test
     passes, I can look at writing while it is open.

8. **Restart**: restart the PC and sign in.
   - **Expected:** the dot is back by itself. If the PC was off at 17:30 on a weekday, the
     missed update runs within a minute or two of signing in.
   - **Send me:** whether the dot came back.

9. **Export logs**: right-click the dot and choose *Export logs*.
   - **Expected:** a file `ids-price-service-logs-….zip` on the desktop. Inside are the log files
     and `store-summary.txt`.
   - **Send me:** the zip. Please send it after the tests even if all went well.

10. **ETF list**: right-click the dot and choose *Edit ETF list*. Add a line such as
    `VUSA.L, Vanguard S&P 500 UCITS ETF`, save, close Notepad, then choose *Update now* (with
    IDS Charting closed).
    - **Expected:** after the update, and after IDS Charting is started again, the new ETF is in
      its list with 12 months of prices.
    - **Send me:** whether it appeared.

11. **IDS Charts** (the new charts): double-click the dot. Your browser opens IDS Charts.
    - Open **FTSE 100 Index**, then a share IDS already had, such as Barclays. Try **Week** and
      **Month**, and **High–low**.
    - Tick one of the saved IDS analyses at the bottom left, and compare it with the same analysis
      in IDS Charting.
    - Draw an **Angle fan** on a low. Close the browser, open IDS Charts again: the fan is still
      there.
    - Click **Overview**. Click the **1 year** heading, then a line: its chart opens.
    - Type `FTSE 100 Index` in **Compare with** and tick **Relative strength**.
    - Click **Save picture** (a PNG in Downloads) and **Print** (print to PDF is fine).
    - In **Overview**, read the two *market health* lines and click **Rank**. On a share's chart,
      tick **ATR** and **Volatility stop** under *Indicators*, click **VWAP** then a low, and
      click **Size**.
    - **Expected:** the same prices as IDS Charting, back to IDS Charting's first year for shares
      IDS had, and the saved analysis drawn the same way. The overview's closes match the
      charts; the picture and the print have a white background.
    - **Send me:** screenshots of anything that looks different from IDS Charting, and what you
      would like IDS Charts to do next.

12. **Folders**: in IDS Charting's *Analysed* tab, open **FTSE 250 now** and double-click a
    name.
    - **Expected:** the folders *FTSE 100 now*, *FTSE 250 now* and *ETFs* are there, and the
      chart opens up to the last day.
    - **Send me:** a screenshot if a folder is missing or a chart does not open.

13. **Setup again**: with IDS Charting closed, double-click `IDS Setup.exe` again.
    - **Expected:** "IDS Price Service is already installed", with **Repair**. Click Repair:
      there is no permission question, the lines get a √, and the dot comes back.
    - **Send me:** a photo if anything else happens.

14. **Uninstall** (last): *Settings → Apps* → **IDS Price Service** → *Uninstall*. Answer **No**
    to "Also delete the downloaded prices, logs and backups?".
    - **Expected:** the dot is gone and does not come back after a restart. IDS Charting still
      starts, and its charts keep the prices written so far. *View > DDE Setup* shows the
      settings from before the install (not `127.0.0.1`).
    - **Send me:** a photo of DDE Setup after uninstalling.
    - To keep using the service, run `IDS Setup.exe` again afterwards. The prices already
      downloaded are reused, so it is quick.

## Things I could not check without Windows

- **Finding the DDE Setup menu (step 6).** On Windows the service reads IDS Charting's menu to
  find the command. In the test setup that is not possible, so a fixed number was used.
  - If the log says `MenuNotFound`, create `%LOCALAPPDATA%\IDS Price Service\settings.json`
    containing `{ "DdeSetupMenuId": 118 }`, then *Exit* and start IDS Price Service again.
- **The database engine called from a background task** (steps 3 and 7). This worked in the
  test setup.
- **The administrator's settings instead of yours (step 2).** If your Windows account is not an
  administrator, Windows asks for an administrator's password. Only the part that changes the
  computer (IDS folder, database engine, price helper) runs as that account; your own settings
  are written as you. Please tell me if the dot does not come back after a restart.
- **The permission question itself (step 2).** The test setup has no such question, so this is
  its first real test.

## Things to know

- **Suspicious days held back.** Yahoo sometimes sends a bad price, such as a single day 80%
  above the days around it.
  - A day that moves more than 50% and is not confirmed by the next day is left out of the
    charts. The dot's tooltip counts these days.
  - If Yahoo never corrects such a day, it stays held back, and the count never goes back to 0.
    This is harmless.
- **Bad highs and lows are trimmed.** Yahoo sometimes sends a day whose high or low is far
  outside that day's open and close (Barclays, 23 March 2026: open 365, close 382, high 507).
  - In the charts, such a high or low is cut back to the open or close. This applies when it is
    more than 5% away and more than 6 times the share's usual daily range in the surrounding
    weeks.
  - Genuine wild days, such as the March 2020 crash, are kept, because the days around them were
    wild too. Today's live bar is trimmed the same way.
  - The log lists each trim ("bad prices trimmed in the charts"). The downloaded prices
    themselves are kept as Yahoo sent them.
  - Smaller bad prices still get through as a long bar. Tell me if you see one that looks wrong.
- **Instruments that fail.** If Yahoo does not answer for one instrument, the update tries that
  instrument again 30 minutes later, up to 3 more times that evening; the dot stays amber
  meanwhile. If Yahoo stops answering altogether (5 instruments in a row), the update stops, the
  dot turns red, and it tries again 30 minutes later.
- **Symbols Yahoo no longer knows** (a company taken over or delisted) fail for a few days. After
  5 sessions the service stops updating them. The log says "no longer updated", and their
  charts keep the prices they have.
- **Exit during an update** waits up to a minute for the update to stop at a safe point, so the
  dot may take a moment to go.
- **Which IDS instrument a symbol updates** is fixed by `mapping.csv` when the service first
  runs. A few companies could not be matched for certain and were added as new instruments
  (the old ones keep their 2003 data): Big Yellow (BYG), Close Brothers (CBG), Great Portland
  Estates (GPE), Inchcape (INCH) and Workspace (WKP).
  - Changing this afterwards needs starting again from the original IDS data (below), so tell me first.
- **Backups.** Before each update that writes to the IDS data, a copy of `Shared` and
  `Private.V20` is put in `%LOCALAPPDATA%\IDS Price Service\backups`. The last 10 are kept, and
  so is the very first one, from before the service wrote anything.
  - Please don't restore these yourself. The service keeps its own record of what it wrote,
    and a restored backup no longer matches it.
  - Start again from the original IDS data instead (below), or send me the details.
- **Starting again from the original IDS data**, if the IDS data is damaged or the service
  says "not the original IDS data": close IDS Charting, double-click `IDS Setup.exe`, and click
  **Start again from the original IDS data**. This also removes anything saved in IDS Charting
  since the install, such as new analyses (a backup is made first). It then writes all the
  prices again from what it has already downloaded.
