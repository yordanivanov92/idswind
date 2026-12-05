# Spike S1 — classic price format details

Date: 2026-12-04 · Result: **passed** (FTSE 100 extended to 4 Dec 2026 draws correctly in
IdsWinV2 on the Wine bench in daily, weekly and monthly views).

Method: `tools/paradox/s1probe.py` rewrote `MS,0002` (FTSE 100) in a throw-away copy of the
client's tables directly (no BDE), from the original data plus Yahoo `^FTSE` 2003-10-06 → 2026-12-04.
Charts were opened with `tests/wine/draw.sh` on the bench built by `tests/wine/bench.sh`.
Screenshots: `/tmp/claude-0/s/715349276973/scratchpad/s1/` (not committed).

## Answers

| Question | Answer | Evidence |
|---|---|---|
| Daily slot dates | one per weekday from `Started`; main block ends the weekday before `Daily from` | holds for every row checked (FTSE, Barclays) |
| Weekly slot dates | first slot = Monday of the `Started` week (Barclays: Started Tue 1980-01-01 → 1979-12-31) | 0 mismatches over 1,077 FTSE weeks |
| Monthly slot dates | first slot = month of `Started`; keys are the month's first weekday (`Monthly from` 2002-12-02) | 0 mismatches over 239 FTSE months |
| Weekly/monthly values | exactly min(low)/max(high) of the daily pairs → **recompute from daily** | FTSE: 0 mismatches; Barclays: 1 (a glitch in its first week, 1979) |
| Window size | 30 slots (240 bytes), stored **inline** in the `History.DB` record (leader 240 + 10-byte pointer, offset 0) | all rows |
| Window fill after a rewrite | **last 10 periods in the window, 20 empty** (mirrors the original). An empty window (all data in the main block) also draws | screenshots a_keep10, b_empty |
| Main-block padding / 4-byte tail | **not needed**: main blocks written without trailing zero slots or tail draw in all three views | a_keep10, a_weekly, a_monthly |
| `Factor` | no visible effect on drawing or tracking values. IDS chose it from the price level: the largest power of 10 (1…10000) with price × Factor ≤ 65,535, i.e. a 16-bit range (LO Factor 1000: highs 2.1–65.5; Factor 10: 656–6,550; Factor 100 highs up to 858 grew after listing) | c_track (Factor 1 vs 100 identical) |
| `Slot` | unique, 1…1888 over 1,858 rows; indexed (History.XG1) → new instruments use **max + 1** | — |
| `Active` | `Yes` for instruments we keep current | 1,682 Yes / 176 No |
| Name search ("Aprox. Name of Chart") | searches **`History.DB` Title** (History.XG0). `ItemList.DB` is the full IDS catalogue (30,292 titles, " *" = not held) and is not used by the search | "Cattles Hldgs Plc" (History only) is found; "Asda Group" (ItemList only) is not |
| Category codes | Currency 1 = Pound Sterling, 2 = US Dollar; Area 1 = UK; Category 10 = UK Equities, 14 = OEIC, 20 = World Market (shown as "Sector" in the status bar) | `CATNAMES.DB` |

## Values for the writer (Task 7 / Task 10)

- `ClassicLayout.WindowSlots = 30`, `WindowKeep = 10` (daily, weekly and monthly).
- No main-block padding, no tail bytes.
- Weekly and monthly are recomputed from the weekday series, except that a linked instrument keeps
  IDS's own values for the weeks and months that end before the downloaded prices (scaled with the
  days). Across the 111 linked instruments (`IdsTool rebuild-check`), 91 match the days exactly;
  11 differ only in their first week or month (1978-79); 9 mid-caps added later (Travis Perkins,
  Victrex, Rathbone, AG Barr...) have weekly/monthly lows 1-3% above their daily lows in 1995-97.
- New instruments:
  - `Factor` = largest power of 10 (1…10000) with highest price × Factor ≤ 65,535;
  - `Slot = max + 1`;
  - `Active = Yes`;
  - flags `Lows = Highs = Yes`, others `No`;
  - `Bid prices = No`.
- New `Category.DB` row:
  - stocks: Category 10, Area 1, Type 1 (Equity), Sub group 0, Life company 0, Country 0, Currency 1;
  - ETFs: Category 14 (OEIC), Currency 1 or 2 by quote currency.
- `ItemList.DB` row: optional (not used by search). Add it for catalogue consistency, without the " *" suffix.

## Storage details (for S2)

- `History.DB`: Paradox 7 (version 0x0C), 4 KB blocks, record 904 bytes, 2 keys.
  - Secondary indexes: `Title` (XG0/YG0) and `Slot` (XG1/YG1).
  - The window blobs are inline, so updating prices changes no index.
- `<CC>_DATA.DB`: version 0x09, 2 KB blocks, record 40 bytes.
  - Each blob field is 11 bytes: a 1-byte leader plus a 10-byte pointer (offset, length, modification number).
  - The `.MB` holds them as type-2 (single blob) blocks: 4 KB-aligned, 9-byte header (type, 4K-chunk count, length, modification number).
  - The direct-write probe appended new blocks and repointed the record. IdsWinV2 read them back correctly.
- Other secondary indexes: `ItemList.Title`, `Category.Currency`.
  - These are maintained by BDE on insert. Direct inserts would need index regeneration (S2).

## Data-quality finding

The client's original FTSE data has two padded gaps in 2003, where the last values were
repeated for weeks:
- 21 Apr – 3 Jun (32 days);
- 27 Aug – 16 Sep (15 days).

Other instruments may have the same gaps. Consequences:

- The overlap/join ratio (`SeriesMath.OverlapRatio`) must use only **real observations**
  from the old data: skip a day whose pair equals the previous day's pair. Otherwise the 2%
  consistency test fails on stale repeats.
- From 2003-09-01, the store's Yahoo data replaces the old values (it wins on every date it
  covers), so the September part of the second gap is repaired.
