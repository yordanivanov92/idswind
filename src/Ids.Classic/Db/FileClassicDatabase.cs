using Ids.Classic.Paradox;

namespace Ids.Classic.Db;

/// <summary>Read-only access to the classic tables by parsing the Paradox files directly (no BDE).</summary>
public sealed class FileClassicDatabase(string idsRoot) : IClassicDatabase
{
    private List<ClassicHistoryRow>? _history;
    private readonly Dictionary<string, Dictionary<string, ClassicDataRow>> _data = new();
    private Dictionary<string, ClassicCategoryRow>? _categories;

    public string Root { get; } = idsRoot;

    public ClassicHistoryRow? GetHistory(string market) => AllHistory().FirstOrDefault(h => h.Market == market);

    public IReadOnlyList<ClassicHistoryRow> AllHistory() =>
        _history ??= ParadoxTable.Open(ClassicPaths.Shared(Root, "History.DB")).Records().Select(ToHistory).ToList();

    public ClassicDataRow? GetData(string market) => DataRows(ClassicPaths.DataTable(market)).GetValueOrDefault(market);

    public IReadOnlyCollection<string> AllDataKeys(string marketCode) => DataRows(ClassicPaths.DataTable(marketCode)).Keys;

    public IReadOnlyCollection<string> AllCategoryKeys() => Categories().Keys;

    private Dictionary<string, ClassicDataRow> DataRows(string table)
    {
        if (!_data.TryGetValue(table, out var rows))
        {
            var path = ClassicPaths.Shared(Root, table + ".DB");
            rows = File.Exists(path)
                ? ParadoxTable.Open(path).Records()
                    .Select(r => new ClassicDataRow(S(r["Market"]), B(r["Days"]), B(r["Weeks"]), B(r["Months"])))
                    .ToDictionary(r => r.Market)
                : new();
            _data[table] = rows;
        }
        return rows;
    }

    private List<ClassicSymbolRow>? _symbols;
    private HashSet<string>? _itemKeys;

    public IReadOnlyList<ClassicSymbolRow> AllSymbols() => _symbols ??= LoadSymbols();

    private List<ClassicSymbolRow> LoadSymbols() =>
        ParadoxTable.Open(ClassicPaths.Private(Root, "symbols.DB")).Records()
            .Select(r => new ClassicSymbolRow(S(r["IDSKey"]), (string?)r["Bridge Symbol"], S(r["Reuters Symbol"]),
                r["Multiplier"] is int m ? (short)m : null))
            .ToList();

    public ClassicCategoryRow? GetCategory(string market) => Categories().GetValueOrDefault(market);

    private Dictionary<string, ClassicCategoryRow> Categories() =>
        _categories ??= ParadoxTable.Open(ClassicPaths.Shared(Root, "Category.DB")).Records()
            .Select(r => new ClassicCategoryRow(S(r["Market"]), Sh(r["Category"]), Sh(r["Area"]), Sh(r["Type"]),
                Sh(r["Sub group"]), Sh(r["Life company"]), Sh(r["Country"]), Sh(r["Currency"])))
            .GroupBy(c => c.Market).ToDictionary(g => g.Key, g => g.First());

    public IReadOnlySet<string> AllItemListKeys() => _itemKeys ??= LoadItemKeys();

    private HashSet<string> LoadItemKeys() =>
        ParadoxTable.Open(ClassicPaths.Shared(Root, "ItemList.DB")).Records().Select(r => S(r["Market"])).ToHashSet();

    private List<ClassicAnalysisRow>? _analyses;

    public IReadOnlyList<ClassicAnalysisRow> AnalysesFor(string market) =>
        (_analyses ??= LoadAnalyses()).Where(a => a.IdsKey.Equals(market, StringComparison.OrdinalIgnoreCase)).ToList();

    private List<ClassicAnalysisRow> LoadAnalyses()
    {
        var path = ClassicPaths.Private(Root, "Analysis.DB");
        if (!File.Exists(path)) return [];
        return ParadoxTable.Open(path).Records()
            .Where(r => r["Window No."] is int && r["IDS Key"] is string)
            .Select(r => new ClassicAnalysisRow((int)r["Window No."]!, r["Folder Key"] is int f ? (short)f : (short)0,
                S(r["IDS Key"]), r["Modified"] as DateTime?, B(r["Analysis Stream"]), Memo(r["Discription"]), r["Title"] as string))
            .ToList();
    }

    private Dictionary<short, string>? _folders;

    public IReadOnlyDictionary<short, string> Folders() => _folders ??= LoadFolders();

    private Dictionary<short, string> LoadFolders()
    {
        var path = ClassicPaths.Private(Root, "folders.DB");
        if (!File.Exists(path)) return [];
        return ParadoxTable.Open(path).Records()
            .Where(r => r["Folder Key"] is int)
            .GroupBy(r => (short)(int)r["Folder Key"]!)
            .ToDictionary(g => g.Key, g => S(g.First()["Folder Name"]));
    }

    /// <summary>A memo field's text (cp1252), without trailing zeros.</summary>
    private static string? Memo(object? v) => v is byte[] { Length: > 0 } b
        ? System.Text.Encoding.GetEncoding(1252).GetString(b).TrimEnd('\0') : v as string;

    /// <summary>Keeps the cached rows in step with a write made through BDE.</summary>
    internal void ApplyAnalysis(ClassicAnalysisRow analysis, byte[] stream)
    {
        if (_analyses is null) return;
        var i = _analyses.FindIndex(a => a.WindowNo == analysis.WindowNo && a.FolderKey == analysis.FolderKey);
        if (i >= 0) _analyses[i] = _analyses[i] with { Stream = stream };
    }

    public bool UpdateAnalysis(ClassicAnalysisRow analysis, byte[] stream) =>
        throw new NotSupportedException("FileClassicDatabase is read-only; write through BdeClassicDatabase.");

    public IReadOnlyList<ClassicAnalysisRow> AllAnalyses() => (_analyses ??= LoadAnalyses()).ToList();

    /// <summary>Read from the file each time (BDE writes the header when it saves an insert).</summary>
    public int FolderCounter()
    {
        var path = ClassicPaths.Private(Root, "folders.DB");
        if (!File.Exists(path)) return 0;
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var header = new byte[0x4d];
        return f.Read(header, 0, header.Length) == header.Length ? BitConverter.ToInt32(header, 0x49) : 0;
    }

    public short InsertFolder(string name) =>
        throw new NotSupportedException("FileClassicDatabase is read-only; write through BdeClassicDatabase.");

    public int InsertAnalysis(ClassicAnalysisRow row) =>
        throw new NotSupportedException("FileClassicDatabase is read-only; write through BdeClassicDatabase.");

    public bool DeleteAnalysis(ClassicAnalysisRow row) =>
        throw new NotSupportedException("FileClassicDatabase is read-only; write through BdeClassicDatabase.");

    /// <summary>Keeps the cached rows in step with a folder added through BDE.</summary>
    internal void ApplyFolder(short key, string name)
    {
        if (_folders is not null) _folders[key] = name;
    }

    /// <summary>Keeps the cached rows in step with an entry added through BDE.</summary>
    internal void ApplyAnalysisInsert(ClassicAnalysisRow row) => _analyses?.Add(row);

    /// <summary>Keeps the cached rows in step with an entry deleted through BDE.</summary>
    internal void ApplyAnalysisDelete(ClassicAnalysisRow row) =>
        _analyses?.RemoveAll(a => a.WindowNo == row.WindowNo && a.FolderKey == row.FolderKey);

    public void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data) =>
        throw new NotSupportedException("FileClassicDatabase is read-only; write through BdeClassicDatabase.");

    public void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol) =>
        throw new NotSupportedException("FileClassicDatabase is read-only; write through BdeClassicDatabase.");

    public void Dispose() { }

    /// <summary>Forgets every cached table, so the next read comes from the files.</summary>
    internal void Reload()
    {
        _history = null;
        _data.Clear();
        _categories = null;
        _symbols = null;
        _itemKeys = null;
        _analyses = null;
        _folders = null;
    }

    /// <summary>Keeps the cached snapshot in step with a write made through BDE (which may not be on disk yet).</summary>
    internal void ApplyUpdate(ClassicHistoryRow history, ClassicDataRow data)
    {
        var all = (List<ClassicHistoryRow>)AllHistory();
        int i = all.FindIndex(h => h.Market == history.Market && h.Slot == history.Slot);
        if (i >= 0) all[i] = history; else all.Add(history);
        GetData(data.Market);
        _data[ClassicPaths.DataTable(data.Market)][data.Market] = data;
    }

    internal void ApplyInsert(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol)
    {
        ApplyUpdate(history, data);
        Categories()[category.Market] = category;
        (_itemKeys ??= LoadItemKeys()).Add(category.Market);
        (_symbols ??= LoadSymbols()).Add(symbol);
    }

    internal static ClassicHistoryRow ToHistory(IReadOnlyDictionary<string, object?> r) => new(
        S(r["Market"]), N(r["Slot"]), S(r["Title"]), (string?)r["Knight quote"], N(r["Factor"]), S(r["Bid prices"]),
        D(r["Started"]), D(r["Updated"]), N(r["Highest price"]), N(r["Lowest price"]), D(r["Highest date"]), D(r["Lowest date"]),
        S(r["Active"]), S(r["Lows"]), S(r["Highs"]), S(r["Closes"]), S(r["Opens"]), S(r["Volumes"]),
        D(r["Daily from"]), D(r["Daily upto"]), B(r["Days"]),
        D(r["Weekly from"]), D(r["Weekly upto"]), B(r["Weeks"]),
        D(r["Monthly from"]), D(r["Monthly upto"]), B(r["Months"]));

    private static string S(object? v) => v as string ?? "";
    private static double N(object? v) => v is double d ? d : 0;
    private static DateOnly D(object? v) => v is DateOnly d ? d : DateOnly.MinValue;
    private static byte[] B(object? v) => v as byte[] ?? [];
    private static short Sh(object? v) => v is int i ? (short)i : (short)0;
}
