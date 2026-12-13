# Folder Entries Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The service keeps three IDS Charting folders up to date ("FTSE 100 now", "FTSE 250 now", "ETFs").
Each holds one entry per current member that opens its daily chart, and the client's own entries and
folders are never touched.

**Architecture:**
- A pure planner (`FolderPlan`) turns three inputs into a list of writes: the members, the folders and
  entries in IDS, and what the service recorded. `FolderSync` applies those writes through four new
  `IClassicDatabase` methods (BDE in production, the fake in tests) and records the result in store meta
  `classic.folders`.
- It runs once per update, after the instruments are written, in the same guarded session.

**Tech Stack:** .NET 10, BDE 5.2 via P/Invoke (`Ids.Classic.Bde`), Paradox reader (`FileClassicDatabase`),
xUnit v3, the Wine bench (`tests/wine`).

**Spec:** `docs/superpowers/specs/2026-12-13-folder-entries-design.md` (with S5 stream format in
`docs/spikes/S5-saved-analyses.md`).

## Global Constraints

- Never write a folder or entry the service did not create and that is not unchanged since (window, folder
  key and stream hash).
- Never recreate a folder the client deleted. Never re-add an entry the client deleted while the share stays
  a member.
- Folder names: `FTSE 100 now`, `FTSE 250 now`, `ETFs`. If a name is taken by a folder the service did not
  create, add ` (IDS Price Service)`.
- Entry description: `Daily chart (IDS Price Service)`. Title: the instrument's IDS History title.
- Writes only inside the update's classic session (backup before the first write; deferred while IDS
  Charting is open).
- No client data in committed tests or docs: use made-up keys and names.

## Review Focus

1. **The client saves an analysis into a service entry, then the share leaves the index.** The entry stays
   where it is. Test: `A_client_saved_entry_is_never_removed` (Task 2).
2. **The client deletes "ETFs" in IDS.** It is not created again on the next run. Test:
   `A_deleted_folder_is_not_recreated` (Task 2).
3. **`classic.folders` meta is missing or corrupt** (start again from the original data, or a hand edit).
   Folders are found again by name only if they are empty or hold only service-shaped entries. Otherwise a
   new suffixed folder is made, so nothing of the client's is adopted. Test:
   `Lost_record_adopts_only_service_shaped_folders` (Task 2).
4. **An instrument without an IDS key yet** (registration deferred). It gets no entry this run, and one on a
   later run. Test: `Members_without_an_ids_key_wait` (Task 2).
5. **The run is stopped between an insert and saving the record.** The next run must not add a duplicate.
   Test: `An_untracked_service_entry_is_adopted_not_duplicated` (Task 2). An entry with the service's
   description and the member's key in a service folder is adopted.

---

### Task 1: Entry stream, database writes and the bench test

**Files:**
- Create: `src/Ids.Classic/Analyses/FolderEntryStream.cs`
- Modify: `src/Ids.Classic/Db/IClassicDatabase.cs`, `src/Ids.Classic/Db/FileClassicDatabase.cs` (snapshot
  apply methods), `src/Ids.Classic.Bde/BdeClassicDatabase.cs`, `src/Ids.Classic.Bde/BdeTable.cs`,
  `src/Ids.Classic.Bde/BdeNative.cs`, `src/Ids.Classic/Safety/BackupOnFirstWrite.cs`,
  `tests/Ids.Classic.Tests/FakeClassicDatabase.cs`, `tests/Ids.Web.Tests/Fixtures.cs` (FakeIds:
  throw `NotSupportedException` for writes)
- Modify: `src/IdsTool/` (new command `folder-entry`)
- Create: `docs/spikes/S4-folders.md`
- Test: `tests/Ids.Classic.Tests/FolderEntryStreamTests.cs`

**Interfaces:**
- Produces:
  - `FolderEntryStream.Build(string idsKey, DateOnly upto, double price, double scale) → byte[]`
    (57 bytes).
  - `FolderEntryStream.IsEntry(byte[] stream) → bool`: header only, no objects.
  - `IClassicDatabase`:
    - `IReadOnlyList<ClassicAnalysisRow> AllAnalyses()`;
    - `short InsertFolder(string name)` returns the new key;
    - `int InsertAnalysis(ClassicAnalysisRow row)` (WindowNo ignored) returns the new window number;
    - `bool DeleteAnalysis(ClassicAnalysisRow row)`: false, and nothing deleted, if the row's stream or
      folder changed since it was read.

- [ ] **Step 1: Write the failing tests.**
  - `Build_matches_the_shape_of_ids_own_empty_entries`. Take a made-up 57-byte stream laid out like the
    zero-object entries in S5. Assert three things:
    - `Build("LO,9001", …)` has length 57;
    - `AnalysisStream.Decode` gives 0 anchors and 0 notes;
    - the key is at offset 40 as a Pascal string, and the upto date is at offset 7 as a Delphi date.
  - `IsEntry_is_false_for_a_stream_with_drawings`. Use the fixture stream from `Ids.Web.Tests`
    (`AnalysisFixture`); copy its builder into the classic test project if needed.
- [ ] **Step 2:** Run `dotnet test tests/Ids.Classic.Tests --filter FolderEntryStream`. Expected: FAIL (no type).
- [ ] **Step 3: Implement `FolderEntryStream`.**
  - Header bytes 0–6 are fixed: `2c 01 01 2c 01 00 00` (daily, like IDS's own daily empty entries).
  - Offsets 7, 15, 24 and 32 are doubles; byte 23 is `01`.
  - The key is a Pascal string at 40, then the empty object list `c8 00 00 00 00 00 04 00 00 00`.
  - Check the exact tail bytes against S5's empty entries and `AnalysisStream.Decode`.
- [ ] **Step 4: Add the four database methods.**
  - **BDE:**
    - `BdeNative.DbiDeleteRecord` and `BdeTable.Delete()`.
    - Inserts leave the auto-increment field blank.
    - The new key is the highest key in the file after the insert, read with `ParadoxTable`. Only the
      service writes while IDS Charting is closed.
    - Each write updates the snapshot, like `ApplyAnalysis` does.
  - **Fake:** in-memory lists with incrementing keys.
  - **`BackupOnFirstWrite`:** passes reads through, and backs up before the first of the three writes.
- [ ] **Step 5:** Run `dotnet test`. Expected: all pass.
- [ ] **Step 6: Add `IdsTool folder-entry <IDS folder> <folder name> <IDS key> [upto yyyy-mm-dd]`.** It
  inserts the folder if missing, then one entry built with the key's last close and `suggestScale`'s
  equivalent: the scale is a nice number near the typical bar range. Windows x86 build.
- [ ] **Step 7: Bench test, under Wine, on a bench IDS folder after a sync.**
  1. Make an entry for a share the service registered (a `LO,27xx` key). Name the folder so it sorts high
     in the tree: test the tree order first; it is by key.
  2. Open IDS Charting and double-click the entry. Pass: the share's daily chart opens.
  3. Make a second entry with upto = 60 days ago. Record whether the chart opens at that date or at the
     latest day.
  4. If at that date, try upto = 0, and upto = a far-future date. Record which, if any, means "latest".
  5. Screenshots go in the scratchpad only (they show client data).
- [ ] **Step 8: Write `docs/spikes/S4-folders.md`.** Record:
  - the header values used;
  - what IDS honours;
  - the rule Task 2 uses for dates. Either a value that means "latest", or refresh untouched entries
    whose upto is over 7 days old.
- [ ] **Step 9: Commit:** "S4: folder entry stream and folder/entry writes (bench-tested)".

### Task 2: The plan and the sync, with the record

**Files:**
- Create: `src/Ids.Core/Universe/Membership.cs`. It moves the reading of `universe.last` out of
  `Ids.Web/Groups.cs`, and `Groups` then uses it.
- Create: `src/Ids.Classic/Folders/FolderPlan.cs`, `src/Ids.Classic/Folders/FolderSync.cs`,
  `src/Ids.Classic/Folders/FolderRecord.cs`
- Test: `tests/Ids.Classic.Tests/FolderSyncTests.cs`

**Interfaces:**
- Consumes: Task 1's `IClassicDatabase` methods and `FolderEntryStream`.
- Produces:
  - `Membership.FromStore(PriceStore) → IReadOnlyDictionary<string, string>`: symbol → `FTSE100` /
    `FTSE250` / `Former`.
  - `FolderRecord`, serialised as JSON in meta `classic.folders`:
    `{ Folders: { name → key, or -1 when declined }, Entries: [{ Window, Folder, IdsKey, Hash }] }`.
  - `FolderSync.Run(IClassicDatabase db, PriceStore store, DateOnly today, ILogger log) → FolderSyncReport(int Added, int Removed, int Refreshed)`.

- [ ] **Step 1: Write the failing tests**, on `FakeClassicDatabase` and a temporary store:
  - `Creates_three_folders_and_one_entry_per_member_with_an_ids_key`;
  - `Joiners_added_and_leavers_removed_on_the_next_run`;
  - `A_client_saved_entry_is_never_removed`: its stream changed, the share then leaves, and the row
    stays;
  - `A_client_moved_or_deleted_entry_is_not_re_added`;
  - `A_deleted_folder_is_not_recreated`;
  - `A_renamed_folder_is_kept_by_key`;
  - `A_name_taken_by_a_client_folder_gets_the_suffix`;
  - `No_entry_for_a_share_the_client_already_has_in_that_folder`;
  - `Members_without_an_ids_key_wait`;
  - `An_untracked_service_entry_is_adopted_not_duplicated`;
  - `Lost_record_adopts_only_service_shaped_folders`;
  - `Nothing_written_when_nothing_changed`: a second run gives a report of 0/0/0, and the fake counts no
    writes;
  - the date rule from S4-folders.md: either `Entries_open_on_the_latest_day` or
    `Untouched_entries_older_than_7_days_are_refreshed`.
- [ ] **Step 2:** Run `dotnet test tests/Ids.Classic.Tests --filter FolderSync`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - `FolderPlan` is pure. Inputs: members, folders, all analyses and the record. Output: a list of writes.
  - `FolderSync` applies the writes and saves the record after each write: an insert is recorded straight
    after it.
  - Ownership test: window present, same folder, same hash.
  - "Service-shaped" means `FolderEntryStream.IsEntry` and the service's description.
- [ ] **Step 4:** Run `dotnet test`. Expected: all pass, including `Ids.Web.Tests` after the `Groups` move.
- [ ] **Step 5: Commit:** "Folder entries: keep FTSE 100 now, FTSE 250 now and ETFs in step".

### Task 3: Run it after each update; bench; docs

**Files:**
- Modify:
  - `src/Ids.Core/Sync/SyncEngine.cs`: `IClassicSink` gets the default method `void Finish() { }`;
  - `src/Ids.Classic/ClassicAdapter.cs`: `Finish` calls `FolderSync.Run`. It needs the store, so pass it
    in through `ClassicSession.Open`;
  - `src/Ids.Service/UpdateRunner.cs`: after the engine, `sink?.Finish()`. `GuardedSink.Finish` skips
    while IDS Charting is open, and the error is logged, not fatal;
  - `tests/wine/setup.sh`: after the first update, check that the three folders exist and "FTSE 250 now"
    has entries;
  - `windows-setup/MANUAL.md`: a short "Folders" note;
  - `README.md`: drop the known issue;
  - `windows-setup/TESTING.md`: one step, double-click an entry in "FTSE 250 now".
- Test: `tests/Ids.Service.Tests/UpdateRunnerTests.cs`

- [ ] **Step 1: Write the failing tests:**
  - `Finish_runs_after_the_sync_when_the_classic_tables_are_open`;
  - `Finish_is_skipped_while_ids_charting_is_open`;
  - `A_failing_finish_is_logged_and_the_run_still_counts`.
- [ ] **Step 2:** Run `dotnet test tests/Ids.Service.Tests --filter Finish`. Expected: FAIL.
- [ ] **Step 3: Implement**, as in Files.
- [ ] **Step 4:** Run the full `dotnet test`. Then `tools/build-setup.sh && tests/wine/setup.sh`. Expected:
  PASS, with the folder check.
- [ ] **Step 5: Commit and push:** "Folder entries run after each update".
