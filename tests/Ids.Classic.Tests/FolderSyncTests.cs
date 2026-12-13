using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Classic.Folders;
using Ids.Core.Model;
using Ids.Core.Series;
using Ids.Core.Store;
using Ids.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Classic.Tests;

/// <summary>The folders "FTSE 100 now", "FTSE 250 now" and "ETFs", kept in step with the constituent list; the
/// client's own folders and entries are never touched (folder entries design).</summary>
public sealed class FolderSyncTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 11);
    private readonly string _dir = Directory.CreateTempSubdirectory("ids-folders-").FullName;
    private readonly PriceStore _store;
    private readonly FakeClassicDatabase _db = new();

    public FolderSyncTests() => _store = new PriceStore(Path.Combine(_dir, "prices.db"));

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>An instrument in the store (with a year of prices around <paramref name="price"/>) and in IDS.</summary>
    private void Member(string symbol, string name, string kind, string? key, double price = 100)
    {
        _store.UpsertInstrument(new Instrument(symbol, name, kind, "GBp", key, null, true));
        _store.UpsertDailyBars(symbol, LondonCalendar.Weekdays(Today.AddDays(-400), Today)
            .Select((d, i) => new DailyBar(d, (decimal)price, (decimal)price + 10 + i % 5, (decimal)price - 10, (decimal)price, 1000)).ToList());
        if (key is not null)
            _db.AddOriginal(key, name + " (title)", new DateOnly(2026, 1, 1),
                LondonCalendar.Weekdays(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 9)).Select(d => new HighLow(d, 1m, 2m)).ToList());
    }

    private void Universe(params (string Symbol, string Source)[] members) =>
        _store.SetMeta("universe.last", System.Text.Json.JsonSerializer.Serialize(
            members.Select(m => new { m.Symbol, Name = m.Symbol, Kind = "Stock", m.Source })));

    private FolderSyncReport Run() => FolderSync.Run(_db, _store, Today, NullLogger.Instance);

    private short Folder(string name) => _db.FolderNames.Single(f => f.Value == name).Key;
    private IEnumerable<string> KeysIn(string name) => _db.Analyses.Where(a => a.FolderKey == Folder(name)).Select(a => a.IdsKey).Order();

    private void Standard()
    {
        Member("BARC.L", "Barclays", "Stock", "LO,0001", 400);
        Member("HFD.L", "Halfords", "Stock", "LO,2589", 250);
        Member("ISF.L", "iShares Core FTSE 100", "ETF", "LO,2590", 1000);
        Universe(("BARC.L", "FTSE100"), ("HFD.L", "FTSE250"));
    }

    [Fact]
    public void Creates_three_folders_and_one_entry_per_member_with_an_ids_key()
    {
        Standard();
        var report = Run();

        Assert.Equal(["ETFs", "FTSE 100 now", "FTSE 250 now"], _db.FolderNames.Values.Order());
        Assert.Equal(["LO,0001"], KeysIn("FTSE 100 now"));
        Assert.Equal(["LO,2589"], KeysIn("FTSE 250 now"));
        Assert.Equal(["LO,2590"], KeysIn("ETFs"));
        Assert.Equal(new FolderSyncReport(3, 0), report);

        var e = _db.Analyses.Single(a => a.IdsKey == "LO,2589");
        Assert.True(FolderEntryStream.IsEntry(e.Stream));
        Assert.Equal(("Halfords (title)", FolderSync.Description), (e.Title, e.Description));
        Assert.Equal(250, AnalysisStream.Decode(e.Stream)!.ReferencePrice);   // centred on the last close
    }

    [Fact]
    public void The_scale_fits_the_year_s_range()
    {
        Standard();
        Run();
        var s = _db.Analyses.Single(a => a.IdsKey == "LO,2589").Stream;
        var scale = BitConverter.ToDouble(s, 15);
        Assert.Equal(FolderSync.NiceScale(24), scale);     // highs up to +14, lows −10: a range of 24
        Assert.Equal([1, 2, 2.5, 5, 10], new[] { 0.9, 1.8, 2.4, 4.2, 8.1 }.Select(x => FolderSync.NiceScale(x * 8)));
    }

    [Fact]
    public void Joiners_added_and_leavers_removed_on_the_next_run()
    {
        Standard();
        Run();
        Member("RR.L", "Rolls-Royce", "Stock", "LO,0748", 1400);
        Universe(("RR.L", "FTSE100"), ("HFD.L", "FTSE250"), ("BARC.L", "Former"));

        Assert.Equal(new FolderSyncReport(1, 1), Run());
        Assert.Equal(["LO,0748"], KeysIn("FTSE 100 now"));
    }

    [Fact]
    public void A_client_saved_entry_is_never_removed()
    {
        Standard();
        Run();
        var i = _db.Analyses.FindIndex(a => a.IdsKey == "LO,0001");
        _db.Analyses[i] = _db.Analyses[i] with { Stream = [.. _db.Analyses[i].Stream, 0x00] };   // saved over in IDS
        Universe(("HFD.L", "FTSE250"), ("BARC.L", "Former"));

        Run();
        Assert.Equal(["LO,0001"], KeysIn("FTSE 100 now"));
    }

    [Fact]
    public void A_client_moved_or_deleted_entry_is_not_re_added()
    {
        Standard();
        Run();
        var i = _db.Analyses.FindIndex(a => a.IdsKey == "LO,0001");
        _db.Analyses[i] = _db.Analyses[i] with { FolderKey = 99 };              // moved to the client's own folder
        _db.Analyses.RemoveAll(a => a.IdsKey == "LO,2589");                     // deleted

        Assert.Equal(new FolderSyncReport(0, 0), Run());
        Assert.Empty(KeysIn("FTSE 100 now"));
        Assert.Empty(KeysIn("FTSE 250 now"));
    }

    [Fact]
    public void A_deleted_entry_comes_back_once_the_share_leaves_and_joins_again()
    {
        Standard();
        Run();
        _db.Analyses.RemoveAll(a => a.IdsKey == "LO,2589");
        Run();
        Universe(("BARC.L", "FTSE100"));
        Run();
        Universe(("BARC.L", "FTSE100"), ("HFD.L", "FTSE250"));
        Run();
        Assert.Equal(["LO,2589"], KeysIn("FTSE 250 now"));
    }

    [Fact]
    public void A_deleted_folder_is_not_recreated()
    {
        Standard();
        Run();
        var etfs = Folder("ETFs");
        _db.FolderNames.Remove(etfs);
        _db.Analyses.RemoveAll(a => a.FolderKey == etfs);

        Run();
        Member("CSPX.L", "iShares S&P 500", "ETF", "LO,2591", 500);
        Run();
        Assert.DoesNotContain("ETFs", _db.FolderNames.Values);
        Assert.DoesNotContain(_db.Analyses, a => a.IdsKey == "LO,2591");
    }

    [Fact]
    public void A_renamed_folder_is_kept_by_key()
    {
        Standard();
        Run();
        var key = Folder("FTSE 250 now");
        _db.FolderNames[key] = "Mid caps";
        Member("FOUR.L", "4imprint", "Stock", "LO,2600", 4000);
        Universe(("BARC.L", "FTSE100"), ("HFD.L", "FTSE250"), ("FOUR.L", "FTSE250"));

        Run();
        Assert.DoesNotContain("FTSE 250 now", _db.FolderNames.Values);
        Assert.Equal(["LO,2589", "LO,2600"], KeysIn("Mid caps"));
    }

    [Fact]
    public void A_name_taken_by_a_client_folder_gets_the_suffix()
    {
        Standard();
        _db.FolderNames[5] = "FTSE 100 now";
        _db.Analyses.Add(new ClassicAnalysisRow(1, 5, "LO,0001", null, [1, 2, 3], "Daily Chart By XY", "Barclays"));

        Run();
        Assert.Equal(["LO,0001"], KeysIn("FTSE 100 now (Price Service)"));
        Assert.Single(_db.Analyses, a => a.FolderKey == 5);   // the client's folder is as it was
        Assert.All(_db.FolderNames.Values, n => Assert.True(n.Length <= 30, n));
    }

    [Fact]
    public void No_entry_for_a_share_the_client_already_has_in_that_folder()
    {
        Standard();
        Run();
        _db.Analyses.RemoveAll(a => a.IdsKey == "LO,0001");
        _db.Analyses.Add(new ClassicAnalysisRow(500, Folder("FTSE 100 now"), "LO,0001", null, [9, 9], "Daily Chart By XY", "Barclays"));
        Universe(("HFD.L", "FTSE250"));
        Run();
        Universe(("BARC.L", "FTSE100"), ("HFD.L", "FTSE250"));
        Run();
        Assert.Equal(["LO,0001"], KeysIn("FTSE 100 now"));   // only the client's
        Assert.Equal(500, _db.Analyses.Single(a => a.IdsKey == "LO,0001").WindowNo);
    }

    [Fact]
    public void Members_without_an_ids_key_wait()
    {
        Standard();
        Member("NEW.L", "New Plc", "Stock", null, 50);
        Universe(("BARC.L", "FTSE100"), ("HFD.L", "FTSE250"), ("NEW.L", "FTSE250"));
        Run();
        Assert.Equal(["LO,2589"], KeysIn("FTSE 250 now"));

        Member("NEW.L", "New Plc", "Stock", "LO,2601", 50);   // registered by a later run
        Assert.Equal(new FolderSyncReport(1, 0), Run());
        Assert.Equal(["LO,2589", "LO,2601"], KeysIn("FTSE 250 now"));
    }

    [Fact]
    public void An_untracked_service_entry_is_adopted_not_duplicated()
    {
        Standard();
        Run();
        _store.DeleteMeta(FolderSync.RecordKey);        // the run stopped before its record was saved

        Assert.Equal(new FolderSyncReport(0, 0), Run());
        Assert.Equal(3, _db.Analyses.Count);
        Assert.Equal(3, _db.FolderNames.Count);

        Universe(("HFD.L", "FTSE250"), ("BARC.L", "Former"));   // and they are the service's again: a leaver goes
        Run();
        Assert.Empty(KeysIn("FTSE 100 now"));
    }

    [Fact]
    public void An_entry_moved_into_another_service_folder_is_left_alone()
    {
        Standard();
        Run();
        var i = _db.Analyses.FindIndex(a => a.IdsKey == "LO,0001");
        _db.Analyses[i] = _db.Analyses[i] with { FolderKey = Folder("FTSE 250 now") };   // the client moved Barclays

        Run();
        Universe(("HFD.L", "FTSE250"), ("BARC.L", "Former"));
        Run();
        Assert.Equal(["LO,0001", "LO,2589"], KeysIn("FTSE 250 now"));   // still there, though Barclays is in neither
    }

    [Fact]
    public void A_stopped_insert_is_adopted_from_its_pending_mark()
    {
        Standard();
        Run();
        // as if the run stopped after inserting Halfords' entry and before recording it: only the pending mark is left
        var rec = System.Text.Json.JsonSerializer.Deserialize<FolderRecord>(_store.GetMeta(FolderSync.RecordKey)!)!;
        var e = rec.Entries.Single(x => x.IdsKey == "LO,2589");
        rec.Entries.Remove(e);
        rec.Pending.Add(new PendingEntry(e.Folder, e.IdsKey));
        _store.SetMeta(FolderSync.RecordKey, System.Text.Json.JsonSerializer.Serialize(rec));

        Assert.Equal(new FolderSyncReport(0, 0), Run());        // not added twice
        Universe(("BARC.L", "FTSE100"));
        Assert.Equal(new FolderSyncReport(0, 1), Run());        // and it is the service's: removed when Halfords leaves
    }

    [Fact]
    public void Start_again_brings_the_folders_back()
    {
        Standard();
        Run();
        RestoreOriginalTables();

        Assert.Equal(new FolderSyncReport(3, 0), Run());
        Assert.Equal(["ETFs", "FTSE 100 now", "FTSE 250 now"], _db.FolderNames.Values.Order());
    }

    [Fact]
    public void A_client_folder_made_after_start_again_is_not_taken_over()
    {
        Standard();
        Run();
        var recorded = Folder("FTSE 100 now");
        RestoreOriginalTables();
        _db.FolderNames[recorded] = "My shares";               // the restored counter hands out the old key again
        _db.FolderCounter = recorded;

        Run();
        Assert.DoesNotContain(_db.Analyses, a => a.FolderKey == recorded);
        Assert.Equal(["LO,0001"], KeysIn("FTSE 100 now"));
    }

    /// <summary>"Start again from the original IDS data": the 2003 tables come back, with their own counters.</summary>
    private void RestoreOriginalTables()
    {
        _db.FolderNames.Clear();
        _db.Analyses.Clear();
        _db.FolderCounter = 0;
    }

    [Fact]
    public void Lost_record_adopts_only_service_shaped_folders()
    {
        Standard();
        _db.FolderNames[7] = "FTSE 250 now";       // empty, as the service leaves it
        _db.FolderNames[8] = "FTSE 100 now";       // the client keeps an analysis in it
        _db.Analyses.Add(new ClassicAnalysisRow(1, 8, "LO,0748", null, [1, 2, 3], "Daily Chart By XY", "Rolls"));

        Run();
        Assert.Equal(7, Folder("FTSE 250 now"));
        Assert.Equal(["LO,0001"], KeysIn("FTSE 100 now (Price Service)"));
        Assert.Single(_db.Analyses, a => a.FolderKey == 8);
    }

    [Fact]
    public void Nothing_written_when_nothing_changed()
    {
        Standard();
        Run();
        var writes = _db.FolderWrites;
        Assert.Equal(new FolderSyncReport(0, 0), Run());
        Assert.Equal(writes, _db.FolderWrites);
    }

    [Fact]
    public void Entries_are_not_rewritten_when_prices_move()
    {
        Standard();
        Run();
        var before = _db.Analyses.Select(a => a.Stream).ToList();
        _store.UpsertDailyBars("HFD.L", [new DailyBar(Today, 300, 310, 290, 300, 1000)]);
        Run();
        Assert.Equal(before, _db.Analyses.Select(a => a.Stream));   // IDS opens them up to the last day anyway (S4)
    }

    [Fact]
    public void No_folder_without_members()
    {
        Member("BARC.L", "Barclays", "Stock", "LO,0001", 400);
        Universe(("BARC.L", "FTSE100"));
        Run();
        Assert.Equal(["FTSE 100 now"], _db.FolderNames.Values);
    }
}
