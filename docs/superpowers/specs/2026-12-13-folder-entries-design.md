# Folder entries for the current index lists: design

Date: 2026-12-13. Status: approved ("do the folder entries"; layout A, the builder's recommendation, accepted
with "sounds right"). This is spike S4 of `2026-12-04-price-feed-classic-app-design.md` §7.4.

## Intent

Shares that IDS Charting never had (new FTSE members, ETFs) can only be found by name, not in IDS's
*Analysed* folders, where the client browses. The folders should also show what is in each index today,
which the client's own 2002 "FTSE 100" folder does not.

## Goals

- Three folders, created by IDS Price Service and kept up to date after each update:
  - **FTSE 100 now**: every current FTSE 100 share;
  - **FTSE 250 now**: every current FTSE 250 share;
  - **ETFs**: every ETF in the ETF list.

  Membership comes from the constituent list (store meta `universe.last`; leavers have source `Former`).
- Each entry opens that instrument's daily chart in IDS Charting, with the latest prices.
- Joiners get an entry. A leaver's entry is removed.

## Anti-goals: the client's work is never touched

- An entry the client has saved an analysis into (its stream differs from what the service wrote) is the
  client's: it is never moved, changed or removed, and stops being tracked.
- The same goes for an entry the client moved to another folder. One the client deleted is not added back
  while the share stays in that index.
- A folder the client deleted is not created again.
- A folder the client renamed is kept, found by its key.
- No other folder or entry is ever written. The client's "FTSE 100" folder from 2002 stays as it is.
- If one of the names is already used by a folder the service did not create, the new folder gets
  " (IDS Price Service)" added to its name.
- No entry is added for a share the client already has in that folder.

## How

- **Entry stream.** Every entry is a saved analysis with no drawings, the same 57-byte shape as entries
  already in the client's data. It is built from the S5 header: IDS key, *Display Upto* and right-edge dates,
  vertical scale, and reference price. Title is the IDS title; description is "Daily chart (IDS Price Service)".
- **Tracking.** Store meta `classic.folders` (JSON) holds:
  - the folder key the service created for each folder name, or "declined" if the client deleted it;
  - each entry's Window No., folder key, IDS key and stream hash.

  An entry counts as the service's only while the row still has that window, folder and hash.
- **When.** Once per update run, after the instruments are written: same session, same backup-before-first-
  write, and only while IDS Charting is closed. Nothing is written when nothing changed.
- **Writes.** Through BDE, like every other classic write. Inserts into `folders.DB` and `Analysis.DB` (both
  have auto-increment keys), stream updates, and deletes of the service's own untouched rows.

## Open, settled by the first plan task (a bench test)

- Which header fields IDS honours when opening an entry: does an old *Display Upto* date show old prices?
- If it does, either find a value that means "latest", or refresh each untouched entry's dates when they are
  more than a week old. The refresh must stay small, because Analysis.MB grows on every blob write.

## Approaches considered

- **A (chosen): full current lists, kept in step.** Complete browsing inside IDS. Needs the tracking above.
- **B: one "New shares" folder.** Less upkeep, but no current index lists.
- **Ask the client to use *File → Save In*.** No work for us, but it is the problem we are solving.

## Left to the builder

The exact header values (from the bench test), names of the new types, and where the membership reader lives.
It is shared with IDS Charts' groups, so it moves to Ids.Core.
