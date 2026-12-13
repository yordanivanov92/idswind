# Spike S4: folder entries

Date: 2026-12-13. Result: **pass**. Bench: IdsWinV2 + BDE 5.2 under Wine. The bench IDS folder was reset from
the original data; a sync registered two new instruments (a share and an ETF, as `LO,` keys).
`IdsTool folder-entry` then added entries for them.

## What an entry is

A row in `Private.V20\Analysis.DB`: Folder Key, IDS Key, the *Analysis Stream*, Modified, Discription (memo)
and Title. *Window No.* is auto-increment.

The stream is the 57-byte empty shape IDS itself saves (`FolderEntryStream`):

| Offset | Value |
|---|---|
| 0 | `2c 01 01 2c 01 00 00`: version 300, period 1 = daily (2 = weekly), 300 |
| 7 | *Display Upto* (Delphi date) |
| 15 | vertical scale: price per grid line |
| 23 | `01` |
| 24 | the price the view is centred on |
| 32 | right edge (Delphi date) |
| 40 | IDS key, Pascal string (7 characters) |
| 48 | `c8 00 00 00 00 00 04 00 00`: an empty object list, then the end byte |

Folders are rows in `Private.V20\folders.DB`: Folder Key (auto-increment) and Folder Name (30 characters).
The tree lists folders by key, and entries by title within a folder.

## What was seen

- A new folder, and entries in an existing folder, appear in the *Analysed* tree. Double-clicking an entry
  opens that instrument's daily chart, titled with the entry's Title.
- **The stream's dates are not used when an entry is opened.** An entry with *Display Upto* 60 days back
  opened up to the last day, like one dated today. The window comes from the toolbar's *Display Upto* and
  *Daily Period*.
  - So entries never go stale, and **no refresh is needed**.
- **The scale and the price are used:** the grid labels step by the entry's scale, and the view is centred on
  its price. Entries made by the service therefore use:
  - the last close as the price;
  - a nice number near (52-week high − 52-week low) ÷ 8 as the scale, so the last year's range fills the view.
- BDE writes:
  - Inserts leave *Window No.* and *Folder Key* blank; BDE assigns the next value. Reading the record back
    after the insert (`DbiGetRecord`) gives that key; it matched the files.
  - The *Modified* timestamp (`DbiTimeStampEncode`), the memo and the title were stored as given.
  - `DbiDeleteRecord` removed an entry, and IdsWinV2 kept working.
  - Auto-increment numbers are not reused after a delete.

## Rule for the folder sync

- Entries are written once, with the last close and a 52-week scale, and then left alone. They are never
  refreshed for dates.
- If a later close makes the price or scale less fitting, the chart still opens; the client can scroll.
