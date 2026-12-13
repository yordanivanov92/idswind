using System.IO.Compression;
using Ids.Classic.Db;
using Ids.Classic.Safety;
using Ids.Core.Mapping;
using Ids.Core.Model;
using Ids.Core.Store;
using Ids.Core.Sync;
using Ids.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Classic.Tests;

public sealed class SafetyTests : IDisposable
{
    private static readonly DateOnly Started = new(2003, 1, 1), OldLast = new(2003, 10, 3);
    private readonly string _dir = Directory.CreateTempSubdirectory("ids-safety-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static List<HighLow> Old(DateOnly from, DateOnly to) =>
        LondonCalendar.Weekdays(from, to).Select(d => new HighLow(d, 460m, 470m)).ToList();

    private static FakeClassicDatabase Original()
    {
        var db = new FakeClassicDatabase();
        db.AddOriginal("LO,0001", "Barclays Bank PLC (TO)", Started, Old(Started, OldLast));
        db.AddOriginal("LO,0210", "Tesco PLC", Started, Old(Started, new DateOnly(2003, 9, 30)));
        return db;
    }

    // ---- starting data check ----

    [Fact]
    public void Starting_check_fails_when_any_Updated_after_2003_10_03()
    {
        var db = Original();
        db.AddOriginal("LO,0210", "Tesco PLC", Started, Old(Started, new DateOnly(2003, 10, 6)));   // extended by someone else

        var (ok, problems) = StartingDataCheck.Run(db);

        Assert.False(ok);
        Assert.Contains(problems, p => p.Contains("LO,0210") && p.Contains("2003-10-06"));
    }

    [Fact]
    public void Starting_check_accepts_rows_the_service_wrote()
    {
        var db = Original();
        db.AddOriginal("LO,0001", "Barclays Bank PLC (TO)", Started, Old(Started, new DateOnly(2026, 12, 4)));   // linked, extended by us
        db.AddOriginal("LO,2001", "Rolls-Royce Holdings", new DateOnly(2025, 12, 4), Old(new DateOnly(2025, 12, 4), new DateOnly(2026, 12, 4)));

        Assert.False(StartingDataCheck.Run(db).Ok);   // LO,0001 is only ours if the store says so
        Assert.True(StartingDataCheck.Run(db, new HashSet<string> { "LO,0001" }).Ok);
    }

    [Fact]
    public void Starting_check_fails_on_unreadable_prices()
    {
        var db = Original();
        db.Data["LO,0001"] = db.Data["LO,0001"] with { Days = new byte[13] };
        db.History.Remove("LO,0210");
        db.AddOriginal("LO,0210", "Tesco PLC", Started, Old(Started, OldLast));
        db.Data.Remove("LO,0210");

        var (ok, problems) = StartingDataCheck.Run(db);

        Assert.False(ok);
        Assert.Contains(problems, p => p.Contains("LO,0001") && p.Contains("13 bytes"));
        Assert.Contains(problems, p => p.Contains("LO,0210") && p.Contains("LO_DATA"));
    }

    [Fact]
    public void Original_IDS_data_passes_the_starting_check()
    {
        TestData.RequireData();
        using var db = new FileClassicDatabase(TestData.Root);
        var (ok, problems) = StartingDataCheck.Run(db);
        Assert.True(ok, string.Join("\n", problems));
    }

    // ---- before a write session ----

    private PriceStore Store(params (Instrument I, string? Done)[] instruments)
    {
        var store = new PriceStore(Path.Combine(_dir, "prices.db"));
        foreach (var (i, done) in instruments)
        {
            store.UpsertInstrument(i);
            if (done is not null) store.SetMeta(SyncEngine.ClassicDoneKey(i.Symbol), done);
        }
        return store;
    }

    private static readonly Instrument Barclays = new("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", new DateOnly(2003, 9, 1), true);
    private static readonly Instrument RollsRoyce = new("RR.L", "Rolls-Royce Holdings", "Stock", "GBp", "LO,2001", new DateOnly(2025, 12, 4), true);
    private static readonly Dictionary<string, MappingEntry> Mapping = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BARC.L"] = new("BARC.L", "LO,0001", MappingFile.Link, 0.92m, ""),
        ["RR.L"] = new("RR.L", null, MappingFile.New, null, ""),
    };

    [Fact]
    public void Before_writes_on_an_original_folder_forgets_what_was_written_to_another_folder()
    {
        using var store = Store((Barclays, "2026-12-03"), (RollsRoyce, "2026-12-03"));

        var (ok, _) = StartingDataCheck.BeforeWrites(Original(), store, Mapping, NullLogger.Instance);

        Assert.True(ok);
        var byKey = store.GetInstruments().ToDictionary(i => i.Symbol, i => i.IdsKey);
        Assert.Equal("LO,0001", byKey["BARC.L"]);   // linked: the mapping's key
        Assert.Null(byKey["RR.L"]);                 // registered in the other folder: registered again
        Assert.All(new[] { "BARC.L", "RR.L" }, s =>
            Assert.False(DateOnly.TryParse(store.GetMeta(SyncEngine.ClassicDoneKey(s)), out _)));   // written in full again
    }

    [Fact]
    public void Before_writes_on_a_folder_the_service_wrote_keeps_the_store_state()
    {
        using var store = Store((Barclays, "2026-12-03"), (RollsRoyce, "2026-12-03"));
        var db = Original();
        db.AddOriginal("LO,0001", "Barclays Bank PLC (TO)", Started, Old(Started, new DateOnly(2026, 12, 3)));
        db.AddOriginal("LO,2001", "Rolls-Royce Holdings", new DateOnly(2025, 12, 4), Old(new DateOnly(2025, 12, 4), new DateOnly(2026, 12, 3)));

        var (ok, _) = StartingDataCheck.BeforeWrites(db, store, Mapping, NullLogger.Instance);

        Assert.True(ok);
        Assert.Equal("LO,2001", store.GetInstruments().Single(i => i.Symbol == "RR.L").IdsKey);
        Assert.Equal("2026-12-03", store.GetMeta(SyncEngine.ClassicDoneKey("RR.L")));
    }

    [Fact]
    public void Before_writes_on_an_edited_copy_stops_and_changes_nothing()
    {
        using var store = Store((RollsRoyce, "2026-12-03"));
        var db = Original();
        db.AddOriginal("LO,0210", "Tesco PLC", Started, Old(Started, new DateOnly(2025, 6, 30)));

        var (ok, problems) = StartingDataCheck.BeforeWrites(db, store, Mapping, NullLogger.Instance);

        Assert.False(ok);
        Assert.Contains(problems, p => p.Contains("LO,0210"));
        Assert.Equal("LO,2001", store.GetInstruments().Single().IdsKey);
    }

    // ---- backups ----

    private string IdsRoot()
    {
        var root = Path.Combine(_dir, "IDSWin");
        Directory.CreateDirectory(Path.Combine(root, "shared"));
        Directory.CreateDirectory(Path.Combine(root, "private.V20", "fixbackup"));
        File.WriteAllText(Path.Combine(root, "shared", "History.DB"), "history");
        File.WriteAllText(Path.Combine(root, "private.V20", "symbols.DB"), "symbols");
        File.WriteAllText(Path.Combine(root, "private.V20", "fixbackup", "old.DB"), "old");
        File.WriteAllText(Path.Combine(root, "shared", "PDOXUSRS.LCK"), "lock");
        File.WriteAllText(Path.Combine(root, "IdsWinV2.exe"), "program");
        return root;
    }

    [Fact]
    public void Backup_keeps_the_last_10_and_the_first_one()
    {
        var root = IdsRoot();
        var backups = Path.Combine(_dir, "backups");
        var t0 = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);

        var made = Enumerable.Range(0, 13).Select(i => BackupService.CreateZip(root, backups, 10, t0.AddDays(i))).ToList();

        // the first backup is of the tables as they were before the service wrote anything
        Assert.Equal(made.Skip(3).Reverse().Append(made[0]), BackupService.List(backups));
        Assert.False(File.Exists(made[1]));
        Assert.Empty(Directory.EnumerateFiles(backups, "*.partial"));
    }

    [Fact]
    public void Backup_holds_the_tables_but_not_lock_files_or_the_program()
    {
        var root = IdsRoot();
        using var held = new FileStream(Path.Combine(root, "shared", "History.DB"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        var zip = BackupService.CreateZip(root, Path.Combine(_dir, "backups"));

        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(["private.V20/fixbackup/old.DB", "private.V20/symbols.DB", "shared/History.DB"],
            archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        using var reader = new StreamReader(archive.GetEntry("shared/History.DB")!.Open());
        Assert.Equal("history", reader.ReadToEnd());
    }

    [Fact]
    public void Two_backups_in_the_same_second_are_both_kept_in_order()
    {
        var root = IdsRoot();
        var backups = Path.Combine(_dir, "backups");
        var t = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);

        var first = BackupService.CreateZip(root, backups, 10, t);
        var second = BackupService.CreateZip(root, backups, 10, t);

        Assert.Equal([second, first], BackupService.List(backups));
    }
}

public sealed class BackupOnFirstWriteTests
{
    private static readonly DateOnly Started = new(2003, 1, 1);

    private static (FakeClassicDatabase Db, ClassicHistoryRow H, ClassicDataRow D) Barclays()
    {
        var db = new FakeClassicDatabase();
        db.AddOriginal("LO,0001", "Barclays Bank PLC (TO)", Started,
            LondonCalendar.Weekdays(Started, new DateOnly(2003, 10, 3)).Select(d => new HighLow(d, 460m, 470m)).ToList());
        return (db, db.History["LO,0001"], db.Data["LO,0001"]);
    }

    [Fact]
    public void Reads_alone_make_no_backup_and_writes_make_one()
    {
        var (db, h, d) = Barclays();
        int backups = 0;
        var guarded = new BackupOnFirstWrite(db, () => $"backup{++backups}.zip", NullLogger.Instance);

        guarded.GetHistory("LO,0001");
        guarded.AllHistory();
        Assert.Equal(0, backups);

        guarded.UpdatePrices(h, d);
        guarded.UpdatePrices(h, d);
        Assert.Equal((1, "backup1.zip", 2), (backups, guarded.BackupPath, db.Updates));
    }

    [Fact]
    public void Folder_and_entry_writes_make_the_backup_first()
    {
        var (db, _, _) = Barclays();
        int backups = 0;
        var guarded = new BackupOnFirstWrite(db, () => $"backup{++backups}.zip", NullLogger.Instance);

        guarded.AllAnalyses();
        Assert.Equal(0, backups);

        var folder = guarded.InsertFolder("FTSE 250 now");
        var window = guarded.InsertAnalysis(new ClassicAnalysisRow(0, folder, "LO,0001", null, [1, 2, 3], "d", "t"));
        Assert.Equal(1, backups);
        Assert.Equal("FTSE 250 now", db.Folders()[folder]);
        var row = Assert.Single(guarded.AllAnalyses());
        Assert.Equal((window, folder), (row.WindowNo, row.FolderKey));
        Assert.True(guarded.DeleteAnalysis(row));
        Assert.Empty(guarded.AllAnalyses());
        Assert.Equal(1, backups);
    }

    [Fact]
    public void A_failed_backup_blocks_every_write_without_retrying()
    {
        var (db, h, d) = Barclays();
        int attempts = 0;
        var guarded = new BackupOnFirstWrite(db, () => { attempts++; throw new IOException("disk full"); }, NullLogger.Instance);

        Assert.Contains("disk full", Assert.Throws<InvalidOperationException>(() => guarded.UpdatePrices(h, d)).Message);
        Assert.Contains("disk full", Assert.Throws<InvalidOperationException>(() => guarded.UpdatePrices(h, d)).Message);
        Assert.Equal((1, 0), (attempts, db.Updates));
    }
}
