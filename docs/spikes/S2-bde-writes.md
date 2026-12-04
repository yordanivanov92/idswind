# Spike S2: writing the classic database through BDE

**Result: works under Wine.** The service writes `History.DB`, `<CC>_DATA.DB`, `Category.DB`,
`ItemList.DB` and `Private.V20\symbols.DB` through BDE 5.2 itself (P/Invoke into `IDAPI32.DLL`
from x86 .NET), so primary and secondary indexes and locks stay BDE's business. The direct-write
fallback (`FileClassicDatabase` writes + `DbiRegenIndex`) is not needed.

Repeatable check: `tests/wine/bde-smoke.sh` (bench from `tests/wine/bench.sh`).

## Route

- `src/Ids.Classic.Bde`: `BdeNative` (P/Invoke, `stdcall`), `BdeTable` (one cursor on a table's
  primary index), `BdeClassicDatabase` (`IClassicDatabase`).
- The process must be **32-bit**: `IdsTool`/the service are published `win-x86`
  (self-contained, folder publish; single-file publish fails under Wine).
- `IDAPI32.DLL` is loaded from the BDE folder in the registry (`DLLPATH`, 32- and 64-bit views),
  then from `C:\Program Files (x86)\Borland\Common Files\BDE`.
- One STANDARD database (`DbiOpenDatabase`), tables opened read/write, shared, `xltFIELD`.
  - Update: seek by primary key (`DbiGetRecordForKey`), read with a write lock,
    `DbiPutField`/`DbiPutBlob`, then `DbiModifyRecord`.
  - Insert: `DbiInitRecord`, `DbiPutField`/`DbiPutBlob`, then `DbiInsertRecord`.
  - **`DbiSaveChanges` after every modify and insert.** See "Concurrency" for why.
- Insert order is `<CC>_DATA`, `Category`, `ItemList`, `symbols`, then `History` last. History is
  what makes an instrument visible, so a failure part-way leaves no half-visible chart.
- An update writes only the fields the feed owns (spec 7.4):
  - `Updated`, `Active`;
  - highest and lowest price and date;
  - the three windows: from, upto and blob.

  Title, Factor, flags and `Started` stay as IdsWinV2 or the user left them.
- Reads (`GetHistory`, `AllHistory`, ...) come from a file snapshot (`FileClassicDatabase`). It is
  kept in step with our own writes.

## BDE and runtime errors met

| Error | Cause | Fix |
|---|---|---|
| `EntryPointNotFoundException: DbiInit` | `DbiInit(env)` is a macro in `IDAPI.H` | call `DbiInitFn(DBIINTFVER, env)` |
| `0x2F01` Interface mismatch. Engine version different | `DBIINTFVER` is **decimal** 500 (BDE 5.x), not `0x0500` | `DbiInitFn(500)`, then 400. BDE 5.2.0.2 accepts every value up to `0x01FF`; it rejects `0x0200` and above. |
| `TimeZoneNotFoundException: Europe/London` | No ICU under Wine. On Windows, IANA ids also need ICU. | `LondonCalendar` tries `Europe/London`, then `GMT Standard Time`, then built-in UK rules (tested against the system zone 2003–2030). |
| `IOException`: file in use, `History.DB` | IdsWinV2 keeps the tables open read/write. `File.ReadAllBytes` asks for `FileShare.Read`. | `ParadoxTable` reads with `FileShare.ReadWrite \| FileShare.Delete`. |
| `0x2206` / `0x2202` | record not found / end of table on a seek | treated as "not found", not as errors |

`IdsTool bde-init-probe [hexVersion]` prints what `DbiInit` returns on a machine. It is the
first thing to run if BDE refuses to start on the client PC.

## Concurrency: writing while IdsWinV2 is open (under Wine)

- **The writes succeed.** No lock errors with IdsWinV2 showing a chart from the same tables.
- **Without `DbiSaveChanges` the writes are not safe:**
  - While another process (IdsWinV2) holds a table open, our changes stay in BDE's shared buffers.
    The running app sees them, but they reach the disk only when the *last* process closes the
    table.
  - Killing IdsWinV2 at that point lost every `History.DB` change. Meanwhile `History.PX/XG1/YG1`
    had already been rewritten, so data and indexes disagreed.
  - A crash or power cut on the client PC would do the same.
  - A graceful exit of IdsWinV2 did flush them.
- **With `DbiSaveChanges` after each record:**
  - The rows are on disk as soon as the call returns, while IdsWinV2 is still open.
  - They survive killing the app.
  - A fresh IdsWinV2 finds the new instrument by name through the title index.
  - `bde-smoke.sh` scenario 2 checks exactly this.
- **What the running app shows:**
  - An updated **existing** instrument draws with the new data on the next draw, with no restart.
    FTSE showed 4-Dec-2026 and "Updated Fri, 4-Dec-2026".
  - A **new** instrument is offered by the name box's autocomplete (ItemList) at once. The title
    drop-down did not list it until IdsWinV2 was restarted.
  - So after registering new instruments the tray app should say "restart IDS Charting to see
    the new instruments" (Task 13).
- **Not proven:**
  - real Windows 11, where BDE's shared memory and file locking are native, not Wine's;
  - a BDE `LOCAL SHARE` setting other than the default (FALSE).

  Until the user's real-Windows test confirms writes while the program is open, the rollout rule
  in spec §7.4 stands: the daily write waits until `IdsWinV2.exe` is closed.

## Verified on the bench

The run uses a throw-away copy of the client data.

**FTSE (`MS,0002`, slot 373)** is extended from 3-Oct-2003 to 4-Dec-2026:
- 5,415 old weekdays plus 6,045 new ones;
- main daily blob 91,600 bytes, which is the old and new days minus the 10 kept in the window;
- draws in the daily, weekly and monthly views; the monthly view is continuous 1991–2026.

**Rolls-Royce (`RR.L`)** is inserted as `LO,2589`, slot 1889:
- Category 10/1/1, GBP;
- the ItemList title is upper-cased;
- the `symbols` Reuters Symbol is `RR.L`;
- Factor 10, because its highest price is 1586;
- it is found by name and draws daily, weekly and monthly ("UK Equites", "Pound Sterling").

**Read-back** goes through BDE by primary key (`bde-smoke verify`) and on Linux with the
independent Python reader. Both give the same rows.

## Data-quality note (not a writer issue)

Yahoo's daily bars for LSE stocks contain bad prints, and the charts show them faithfully as long
bars. In the RR.L data:
- 2026-05-20: low 990.0 with open 1169.8 and close 1224.6;
- 2026-10-15: high 1567.2 with open 1325.2 and close 1362.8.

For Gann work on highs and lows these matter. A spike filter (for example, clamping a high or low
that lies more than N% outside both open and close and both neighbouring days) would be a new
rule. It is left for the user and client to decide; nothing filters bars today.
