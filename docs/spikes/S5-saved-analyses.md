# Spike S5: saved Gann analyses after the update

Date: 2026-12-05. **Result:** problem confirmed, and two fixes were proven on the Wine bench. The
user chose **fix B** (prices and angles), which is now implemented (see "Implemented" at the end).

## Problem

Instruments that carry on with Yahoo prices have their old IDS prices multiplied by the join
ratio (`ClassicAdapter`). The ratio reflects Yahoo's adjustments since 2003 for splits,
consolidations and rights issues. A saved analysis keeps its drawings at absolute dates and
prices, so on those instruments the drawings no longer sit on the bars. The analysis opens with
its anchor points floating above or below the bars, often with the bars out of view.

How many are affected in the client's data:
- 629 saved analyses in total, all last saved between 2000 and 2003.
- **59 analyses on 47 instruments** have a ratio outside the 0.5% snap (`JoinSnap`): 21
  instruments by 0.5–15% and 26 by more than 15%.
- The other 570 are unchanged by the update.

## Analysis stream format

`Private.V20\Analysis.DB` holds one row per saved analysis: Window No. (autoinc), Folder Key,
IDS Key, Analysis Stream (blob), Modified, Discription, Title. Every field below is little-endian.
Dates are Delphi `TDateTime` doubles: days since 30 Dec 1899.

**Header**

| Offset | Type | Meaning |
|---|---|---|
| 0 | int16 | 300 in every stream |
| 7 | double | Display Upto date |
| 15 | double | vertical scale (price per grid line) |
| 24 | double | **price** of the view's reference marker |
| 32 | double | right-edge date |
| 40 | Pascal string | IDS key |

The bytes at offsets 2–6 and 23 are not needed here.

**Object list.** It starts with `c8 00`, then the int16 count, then two more int16s, then the
objects. Most objects start with a 15-byte prefix:
- the tag byte and `00`;
- three style bytes;
- a double end date (0 means the line runs on);
- two more bytes.

| Tag | Where | Layout after the prefix | Prices |
|---|---|---|---|
| `cc` anchor point | top level | *no prefix:* `cc 00 00 03` (or `…00`), double date, double **price**, its own object list, then `00` | the price |
| `ca` Gann angle | under an anchor | int32 periods, int32 points, byte time unit. Drawn as *points* of price per *periods* (in absolute price). Labelled "{points}x{periods}" | slope in price per period |
| `cd` percentage line | under an anchor | double percent | no |
| `ce` time cycle | under an anchor | int32, byte | no |
| `d6` retracement | under an anchor | double ratio, double **price**, double **price**, byte | both prices |
| `d5` text note | top level | *no prefix:* `d5 00`, double date, double **price**, int32, int32, byte *n*, *n* Pascal strings | the price |
| `d1` | top level | none | no |
| `d2`, `d4`, `da` | top level | 1 byte | no |

The stream ends with one `00` byte. With this grammar, **all 629 streams parse exactly to their
last byte**. Twelve anchor points in five analyses use the `…00` variant. None of those five is
on an affected instrument.

## Bench test

The test analysis was a real daily analysis on an affected instrument, with ratio 0.796, 20
anchor points, 20 angles and a retracement. The streams were patched in place: same length, in a
throw-away copy. The screenshots stay on the bench.

1. **Original data:** the anchor points sit on highs and lows. A 24x1 angle from one low runs
   exactly through a later low.
2. **After the update:** the bars are ×0.796 and the drawings stay at the old prices. The anchor
   points float above the bars, and most of the bars are out of view.
3. **Fix A, prices only:** the header price, anchor prices, retracement prices and note prices
   are ×0.796.
   - Every anchor point sits on its bar again, and the retracement is right.
   - The angles keep their labels (24x1 and so on). They are absolute points per period, though,
     so against the rescaled bars they run steeper than before by 1/ratio. The 24x1 passes about
     5% above the low it used to touch.
4. **Fix B, prices and angles:** as A, and each angle is also stored as points × ratio over ten
   periods (24x1 becomes 191x10).
   - The chart is the same as the original.
   - The labels read 191x10, -127x10 and so on.

Neither fix changes time cycles or percentage lines. The text of a note is not changed, even when
it quotes a price.

## Implemented (fix B)

- An `AnalysisStream` reader in `Ids.Classic` returns the price fields and angles. A stream that
  does not parse to its last byte is left untouched and logged.
- Rescale only analyses that meet all of these:
  - last saved before the original data's end (3 Oct 2003);
  - on an instrument whose old prices were scaled (ratio outside `JoinSnap`);
  - in the session that writes that instrument in full from the original data.

  Record the window number and the ratio in the store, so that a rerun never rescales twice.
- Write through BDE like the price tables. The backup before every write session already
  includes `Private.V20`.

**What was built:**

- `Ids.Classic/Analyses/AnalysisStream.Rescale` decodes the grammar above. It refuses any stream
  that does not decode exactly to its last byte, and the rare `cc 00 00 00` anchors.
- `ClassicAdapter` runs it whenever it scales an instrument's old prices (join ratio outside
  `JoinSnap`). That happens just before the prices are written and after the session's backup.
  It runs only for analyses saved by 3 Oct 2003.
- The store records, per window number, the ratio and a hash of the stream written
  (`classic.analysis.<window>`). This means:
  - a run interrupted between the analyses and the prices never rescales one twice;
  - original analyses put back by "start again" are rescaled again.
- `IdsTool analyses-check <IDS folder>` reports what the first update will do. On the client's
  data: 627 analyses with a key, of which 623 decode under the C# reader. The 4 others use the
  `cc 00 00 00` anchors that the C# reader refuses; the Python survey above counted 629 rows,
  including two without a key. 59 analyses on 47 instruments will be rescaled, with none left
  out.

**Decisions after review:**

- **Angles.** An angle keeps its slope within 0.5% against the rescaled bars. Its periods are
  multiplied by 10, 100, 1000 or 10000, whichever is first exact enough: 24x1 at 0.7963 gives
  191x10, and 1x1 at 0.1668 gives 167x1000. An angle that cannot be kept leaves the whole
  analysis untouched.
- **Only at the first join.** The rescale runs only while the instrument's History row is still
  IDS's original (Updated ≤ 3 Oct 2003). A later split, when Yahoo re-bases the history, scales
  the prices but leaves analyses alone, as IDS itself did after a split. This avoids mixing
  analyses saved before and after the update.
- **Record first.** The store record is written before the analysis, so a stop between the two
  never rescales one twice.
- **The client's save wins.** The BDE write locks the row and reads it again. If IDS Charting
  saved the analysis since the session read it, nothing is written and the log says so.
- On the bench, the test analysis opened in IDS Charting as it was originally drawn: anchors on
  their highs and lows, the 24x1 angle (now 191x10) through the same low, and the same view
  dates.
