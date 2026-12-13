using Ids.Classic.Db;
using static Ids.Classic.Bde.BdeNative;

namespace Ids.Classic.Bde;

/// <summary>
/// Writes the classic tables through the Borland Database Engine so Paradox indexes and locks stay valid.
/// Must run in a 32-bit process with BDE 5 installed. Reads come from a file snapshot taken at open time,
/// kept in step with this instance's own writes.
/// </summary>
public sealed class BdeClassicDatabase : IClassicDatabase
{
    private static readonly object InitLock = new();
    private static int _initCount;

    private readonly FileClassicDatabase _snapshot;
    private IntPtr _db;

    public string Root { get; }

    public BdeClassicDatabase(string idsRoot)
    {
        if (Environment.Is64BitProcess) throw new PlatformNotSupportedException("BDE needs a 32-bit (x86) process.");
        Root = idsRoot;
        _snapshot = new FileClassicDatabase(idsRoot);
        lock (InitLock)
        {
            // Counted only once BDE is up, so a failed start is tried again by the next instance.
            if (_initCount == 0)
            {
                Check(DbiInit(IntPtr.Zero), "DbiInit");
                try
                {
                    var priv = Path.Combine(Path.GetTempPath(), "IDS Price Service", "bde");
                    Directory.CreateDirectory(priv);
                    Check(DbiSetPrivateDir(priv), "set the private directory");
                }
                catch
                {
                    DbiExit();
                    throw;
                }
            }
            _initCount++;
        }
        try
        {
            Check(DbiOpenDatabase(null, null, dbiREADWRITE, dbiOPENSHARED, null, 0, IntPtr.Zero, IntPtr.Zero, out _db), "open database");
        }
        catch
        {
            Release();
            throw;
        }
    }

    private static void Release()
    {
        lock (InitLock)
        {
            if (--_initCount == 0) DbiExit();
        }
    }

    public ClassicHistoryRow? GetHistory(string market) => _snapshot.GetHistory(market);
    public ClassicDataRow? GetData(string market) => _snapshot.GetData(market);
    public IReadOnlyList<ClassicHistoryRow> AllHistory() => _snapshot.AllHistory();
    public IReadOnlyList<ClassicSymbolRow> AllSymbols() => _snapshot.AllSymbols();
    public ClassicCategoryRow? GetCategory(string market) => _snapshot.GetCategory(market);
    public IReadOnlySet<string> AllItemListKeys() => _snapshot.AllItemListKeys();
    public IReadOnlyCollection<string> AllDataKeys(string marketCode) => _snapshot.AllDataKeys(marketCode);
    public IReadOnlyCollection<string> AllCategoryKeys() => _snapshot.AllCategoryKeys();

    public void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data)
    {
        // data first: until History changes, the program still reads the old window and only the old part of the main block
        using (var t = Open(ClassicPaths.Shared(Root, ClassicPaths.DataTable(data.Market) + ".DB")))
        {
            if (!t.SeekForUpdate(("Market", data.Market))) throw new InvalidOperationException($"{data.Market} not in {t.Path}");
            PutData(t, data, existing: true);
            t.Modify();
        }
        using (var t = Open(ClassicPaths.Shared(Root, "History.DB")))
        {
            if (!t.SeekForUpdate(("Market", history.Market), ("Slot", history.Slot)))
                throw new InvalidOperationException($"{history.Market}/{history.Slot} not in {t.Path}");
            PutHistory(t, history, existing: true);
            t.Modify();
        }
        _snapshot.ApplyUpdate(history, data);
    }

    public IReadOnlyList<ClassicAnalysisRow> AnalysesFor(string market) => _snapshot.AnalysesFor(market);
    public IReadOnlyDictionary<short, string> Folders() => _snapshot.Folders();

    /// <summary>Only the stream changes: Modified, title and description stay, so the client's analysis list looks
    /// as before.</summary>
    public bool UpdateAnalysis(ClassicAnalysisRow analysis, byte[] stream)
    {
        using (var t = Open(ClassicPaths.Private(Root, "Analysis.DB")))
        {
            if (!t.SeekForUpdate(("Window No.", analysis.WindowNo), ("Folder Key", analysis.FolderKey)))
                throw new InvalidOperationException($"saved analysis {analysis.WindowNo} not in {t.Path}");
            // locked and read again: if IDS Charting saved it since the session read it, the client's save wins
            if (t.GetBlob("Analysis Stream") is not { } now || !now.AsSpan().SequenceEqual(analysis.Stream))
                return false;   // closing the table releases the lock
            t.PutBlob("Analysis Stream", stream, existing: true);
            t.Modify();
        }
        _snapshot.ApplyAnalysis(analysis, stream);
        return true;
    }

    public IReadOnlyList<ClassicAnalysisRow> AllAnalyses() => _snapshot.AllAnalyses();
    public int FolderCounter() => _snapshot.FolderCounter();

    public short InsertFolder(string name)
    {
        short key;
        using (var t = Open(ClassicPaths.Private(Root, "folders.DB")))
        {
            t.NewRecord();
            t.Put("Folder Name", name);
            t.Insert();
            t.ReadCurrent();
            key = checked((short)(t.GetInt("Folder Key") ?? throw new InvalidOperationException($"no key for the new folder in {t.Path}")));
        }
        _snapshot.ApplyFolder(key, name);
        return key;
    }

    public int InsertAnalysis(ClassicAnalysisRow row)
    {
        int window;
        using (var t = Open(ClassicPaths.Private(Root, "Analysis.DB")))
        {
            t.NewRecord();
            t.Put("Folder Key", row.FolderKey);
            t.Put("IDS Key", row.IdsKey);
            t.PutBlob("Analysis Stream", row.Stream, existing: false);
            if (row.Modified is { } m) t.Put("Modified", m);
            if (row.Description is { } d) t.PutBlob("Discription", System.Text.Encoding.GetEncoding(1252).GetBytes(d), existing: false);
            if (row.Title is { } title) t.Put("Title", title);
            t.Insert();
            t.ReadCurrent();
            window = t.GetInt("Window No.") ?? throw new InvalidOperationException($"no window number for the new entry in {t.Path}");
        }
        _snapshot.ApplyAnalysisInsert(row with { WindowNo = window });
        return window;
    }

    public bool DeleteAnalysis(ClassicAnalysisRow row)
    {
        using (var t = Open(ClassicPaths.Private(Root, "Analysis.DB")))
        {
            if (!t.SeekForUpdate(("Window No.", row.WindowNo), ("Folder Key", row.FolderKey))) return false;
            // locked and read again: an entry the client saved an analysis into is theirs, and stays
            if (t.GetBlob("Analysis Stream") is not { } now || !now.AsSpan().SequenceEqual(row.Stream)) return false;
            t.Delete();
        }
        _snapshot.ApplyAnalysisDelete(row);
        return true;
    }

    public void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol)
    {
        // ItemList and History last: they make the instrument visible (name list, charts), so an interrupted
        // registration leaves only rows the program does not show. Their key is never handed out again
        // (ClassicRowFactory.KeysInUse); after a failure here the snapshot is re-read so this run sees them too.
        try
        {
            Insert(history, data, category, itemListTitle, symbol);
        }
        catch
        {
            _snapshot.Reload();
            throw;
        }
        _snapshot.ApplyInsert(history, data, category, itemListTitle, symbol);
    }

    private void Insert(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol)
    {
        using (var t = Open(ClassicPaths.Private(Root, "symbols.DB")))
        {
            t.NewRecord();
            t.Put("IDSKey", symbol.IdsKey); t.Put("Bridge Symbol", symbol.BridgeSymbol);
            t.Put("Reuters Symbol", symbol.ReutersSymbol); t.Put("Multiplier", symbol.Multiplier);
            t.Insert();
        }
        using (var t = Open(ClassicPaths.Shared(Root, ClassicPaths.DataTable(data.Market) + ".DB")))
        {
            t.NewRecord(); t.Put("Market", data.Market); PutData(t, data, existing: false); t.Insert();
        }
        using (var t = Open(ClassicPaths.Shared(Root, "Category.DB")))
        {
            t.NewRecord();
            t.Put("Market", category.Market); t.Put("Category", category.Category); t.Put("Area", category.Area);
            t.Put("Type", category.Type); t.Put("Sub group", category.SubGroup); t.Put("Life company", category.LifeCompany);
            t.Put("Country", category.Country); t.Put("Currency", category.Currency);
            t.Insert();
        }
        using (var t = Open(ClassicPaths.Shared(Root, "ItemList.DB")))
        {
            t.NewRecord(); t.Put("Market", history.Market); t.Put("Title", itemListTitle); t.Insert();
        }
        using (var t = Open(ClassicPaths.Shared(Root, "History.DB")))
        {
            t.NewRecord(); PutHistory(t, history, existing: false); t.Insert();
        }
    }

    /// <summary>Re-reads one instrument through BDE by primary key (verification).</summary>
    public (DateOnly? Updated, int DaysBytes, int WindowBytes)? ReadBack(string market, double slot)
    {
        using var h = Open(ClassicPaths.Shared(Root, "History.DB"));
        if (!h.Seek(("Market", market), ("Slot", slot))) return null;
        var updated = h.GetDate("Updated");
        var window = h.GetBlob("Days")?.Length ?? 0;
        using var d = Open(ClassicPaths.Shared(Root, ClassicPaths.DataTable(market) + ".DB"));
        if (!d.Seek(("Market", market))) return null;
        return (updated, d.GetBlob("Days")?.Length ?? 0, window);
    }

    private BdeTable Open(string path) => new(_db, path);

    private static void PutData(BdeTable t, ClassicDataRow d, bool existing)
    {
        t.PutBlob("Days", d.Days, existing);
        t.PutBlob("Weeks", d.Weeks, existing);
        t.PutBlob("Months", d.Months, existing);
    }

    /// <summary>An update writes only the fields the price feed owns (spec 7.4); title, flags, Factor
    /// and the rest stay as IdsWinV2 or the user left them. An insert writes every field.</summary>
    private static void PutHistory(BdeTable t, ClassicHistoryRow h, bool existing)
    {
        if (!existing)
        {
            t.Put("Market", h.Market); t.Put("Slot", h.Slot);
            t.Put("Title", h.Title); t.Put("Knight quote", h.KnightQuote); t.Put("Factor", h.Factor);
            t.Put("Bid prices", h.BidPrices); t.Put("Started", h.Started);
            t.Put("Lows", h.Lows); t.Put("Highs", h.Highs); t.Put("Closes", h.Closes);
            t.Put("Opens", h.Opens); t.Put("Volumes", h.Volumes);
        }
        t.Put("Updated", h.Updated); t.Put("Active", h.Active);
        t.Put("Highest price", h.HighestPrice); t.Put("Lowest price", h.LowestPrice);
        t.Put("Highest date", h.HighestDate); t.Put("Lowest date", h.LowestDate);
        t.Put("Daily from", h.DailyFrom); t.Put("Daily upto", h.DailyUpto); t.PutBlob("Days", h.Days, existing);
        t.Put("Weekly from", h.WeeklyFrom); t.Put("Weekly upto", h.WeeklyUpto); t.PutBlob("Weeks", h.Weeks, existing);
        t.Put("Monthly from", h.MonthlyFrom); t.Put("Monthly upto", h.MonthlyUpto); t.PutBlob("Months", h.Months, existing);
    }

    public void Dispose()
    {
        if (_db == IntPtr.Zero) return;
        DbiCloseDatabase(ref _db);
        _db = IntPtr.Zero;
        Release();
    }
}
