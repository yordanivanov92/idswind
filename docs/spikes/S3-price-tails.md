# Spike S3: Price Tails protocol

**Result: the Internet route works.** IdsWinV2 draws today's bar and fills the "Today" status
panel from a local HTTP server that answers in the old `cod3.pl` format. Verified on the Wine
bench (2026-12-04) with a logging stub (`tests/wine/tails-stub.py`); captured bytes are in
`tests/fixtures/pricetails/`.

## How the program gets a live price

IdsWinV2 does no networking itself (no socket or WinINet imports). Live prices come through
**`ReutersPriceServer.exe`** ("IDS DCOM Price Server", shipped in the IDS folder), a Delphi COM
server (`ReutersPriceServer.PriceServer`, CLSID `{040EB72F-A3CA-494E-ACA3-BC17525358A6}`).

1. **View → DDE Setup → "Enable DCOM Price Server"** creates the server with
   `CoPriceServer.CreateRemote(<DCOM Server Machine Name>)`. A blank name means this PC.
   - The server must be COM-registered: `ReutersPriceServer.exe /regserver` (it was not on the
     bench; a Delphi server also registers itself whenever it runs).
   - **The tick is not saved.** `DCOM Server Machine` is saved, but the checkbox starts unticked
     in every session. Without it there are no tails at all, in Internet and in DDE mode.
   - The hidden `TDDEForm` window ("DDEForm") exists from startup, so a helper can tick the
     box with the checkbox's `BN_CLICKED` notification (to be proved in Task 12).
2. On every chart draw the program passes the settings to the server: Internet or DDE, host
   (`DDEServerHostAddress`), URL (`DDEServerURL`), post data (`DDEPostData`), the symbol and
   the items factor. The symbol is the chart's **`symbols.DB` Reuters Symbol** when
   "Symbols to Use" is Reuters (`Symbols Type`=`Reuters`); it is not the Yahoo symbol:
   `.FTSE` for the FTSE 100 (MS,0002) and `.FTMC` for the FTSE 250 (MS,0441). New instruments
   registered by the service have their Yahoo symbol there.
3. The server polls every 5 seconds ("Pole Internet every 5 Seconds") while it is enabled,
   whether or not the market is open.

## Request

```
POST /cgi-bin/cod3.pl HTTP/1.0
Host: 127.0.0.1
Accept: www/source, text/html, video/mpeg, image/jpeg, image/x-tiff
Accept: image/x-rgb, image/x-xbm, image/gif, */*, application/postscript
Content-type: application/x-www-form-urlencoded
Content-Length: 45

exchange%3Dyahoo%5Feurope%26symbol%3DBARC%2EL
```

- The **whole** post-data string is URL-encoded, `=` and `&` included, so the server must
  decode the body first and then split it into fields.
- **Port:** `DDEServerHostAddress` does not accept `host:port`; nothing was sent. The port
  can go at the start of the URL instead: host `127.0.0.1` with URL
  `:8080/cgi-bin/cod3.pl` reaches port 8080 with the path `/cgi-bin/cod3.pl`.

## Reply

```
HTTP/1.0 200 OK
Content-Type: text/html
Content-Length: 154

<html><body>Low  = 10850.00<br>High = 11100.00<br>Last = 11050.00<br>Close = 10939.70<br>Volume = 0<br>Date = 04/12/2026<br>Time = 12:30<br></body></html>
```

The parser is in `ReutersPriceServer.exe` at 0x451380, and its caller is at 0x451488.

- **Labels.** It looks for 7 labels, spelled exactly with their spaces: `Low  = ` (two
  spaces), `High = `, `Last = `, `Close = `, `Volume = `, `Date = ` and `Time = `.
- **Values.** Each value is the text after its label, up to the next `<`, at most 15
  characters. A value at the very end of the body loses its last character, so every value
  ends with `<br>`.
- **Numbers.** Low, High, Last, Close and Volume go through `StrToFloat`, which uses the
  Windows decimal separator; on a UK PC that is `.`. A missing label gives 0.
- **Change** is computed as Last − Close, so `Close` is the **previous session's close**.
- **The event.** The server fires `OnPriceRecieved(Low, High, Last, Close, Change, Date,
  Time)`, with Date and Time passed as text.

## What the program does with it

- **Status panel.** The "Today" panel shows `12:30, +110 at 11050. Low: 10850, High: 11100.
  (Delayed Price)` in red.
- **Chart ends before today** (the normal case during market hours): a **plain bar from Low
  to High** is drawn after the last stored day, with no open/close ticks.
- **Chart already holds today:** only a dot at Last.
- **Empty body** (no labels): no bar, and the panel stays blank. Use this for unknown
  symbols and for no data.
- **Server down** (connection refused): no message boxes. Tails just stop.

## Decisions for Task 12

- **Route:** Internet through the shipped `ReutersPriceServer.exe`. DDE is not needed.
- **Settings the installer sets:**
  - `Use DDE or Internet`=`Internet`;
  - `DDEServerHostAddress`=`127.0.0.1`;
  - `DDEServerURL`=`:<port>/cgi-bin/cod3.pl` (a private port, not 80);
  - `Symbols Type`=`Reuters`;
  - `DCOM Server Machine`=blank;
  - register the COM server.

  The uninstaller restores the old values.
- **Bridge:** it answers `POST /cgi-bin/cod3.pl` on `127.0.0.1:<port>`. It decodes the body,
  maps the symbol to a store instrument (Yahoo symbol first, then a `symbols.DB` Reuters
  Symbol → IDS key → instrument), and replies with today's Low, High and Last, the previous
  Close, Volume, Date (dd/mm/yyyy) and Time (HH:mm), each ending in `<br>`. Unknown
  symbols and missing data get an empty body.
- **Load:** expect a request every 5 s per open chart, so cache per symbol (spec: 5 minutes).
- **Every session:** the "Enable DCOM Price Server" tick. Task 12 tries to automate it (the
  hidden DDEForm). If that fails, the tray app tells the user to tick it once per session.
- **Instruments with no `symbols.DB` row**, or a blank Reuters Symbol, should send an empty
  symbol (the dialog shows the row's value; not tested), so they would get no tail. Task 12
  can resolve that by IDS key if the request carries none, or by adding symbols rows.
