using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Model;

namespace Ids.Classic.Tests;

/// <summary>In-memory classic tables: writes are applied, so later reads see them.</summary>
public sealed class FakeClassicDatabase : IClassicDatabase
{
    public Dictionary<string, ClassicHistoryRow> History { get; } = new();
    public Dictionary<string, ClassicDataRow> Data { get; } = new();
    public Dictionary<string, ClassicCategoryRow> Categories { get; } = new();
    public Dictionary<string, string> ItemList { get; } = new();
    public List<ClassicSymbolRow> Symbols { get; } = new();
    public int Updates { get; private set; }
    public int Inserts { get; private set; }
    public List<ClassicAnalysisRow> Analyses { get; } = new();
    public int AnalysisUpdates { get; private set; }
    public bool FailUpdatePrices { get; set; }
    public bool AnalysisChangedOnDisk { get; set; }

    /// <summary>An original-looking IDS instrument laid out from a weekday series.</summary>
    public void AddOriginal(string market, string title, DateOnly started, IReadOnlyList<HighLow> series, double slot = 1)
    {
        var r = ClassicLayout.Build(started, series);
        History[market] = ClassicRowFactory.NewHistory(market, slot, title, started, r);
        Data[market] = r.Data with { Market = market };
        ItemList[market] = title.ToUpperInvariant();
    }

    public ClassicHistoryRow? GetHistory(string market) => History.GetValueOrDefault(market);
    public ClassicDataRow? GetData(string market) => Data.GetValueOrDefault(market);
    public IReadOnlyList<ClassicHistoryRow> AllHistory() => History.Values.ToList();
    public IReadOnlyList<ClassicSymbolRow> AllSymbols() => Symbols;
    public ClassicCategoryRow? GetCategory(string market) => Categories.GetValueOrDefault(market);
    public IReadOnlySet<string> AllItemListKeys() => ItemList.Keys.ToHashSet();
    public IReadOnlyCollection<string> AllDataKeys(string marketCode) =>
        Data.Keys.Where(k => k.StartsWith(marketCode + ",", StringComparison.Ordinal)).ToList();
    public IReadOnlyCollection<string> AllCategoryKeys() => Categories.Keys.ToList();

    public void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data)
    {
        if (FailUpdatePrices) throw new IOException("write failed");
        if (!History.ContainsKey(history.Market)) throw new InvalidOperationException($"{history.Market} not found");
        History[history.Market] = history;
        Data[data.Market] = data;
        Updates++;
    }

    public void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol)
    {
        if (History.ContainsKey(history.Market)) throw new InvalidOperationException($"{history.Market} exists");
        History[history.Market] = history;
        Data[data.Market] = data;
        Categories[category.Market] = category;
        ItemList[history.Market] = itemListTitle;
        Symbols.Add(symbol);
        Inserts++;
    }

    public IReadOnlyDictionary<short, string> Folders() => new Dictionary<short, string>();

    public IReadOnlyList<ClassicAnalysisRow> AnalysesFor(string market) =>
        Analyses.Where(a => a.IdsKey.Equals(market, StringComparison.OrdinalIgnoreCase)).ToList();

    public bool UpdateAnalysis(ClassicAnalysisRow analysis, byte[] stream)
    {
        if (AnalysisChangedOnDisk) return false;
        var i = Analyses.FindIndex(a => a.WindowNo == analysis.WindowNo);
        if (i < 0) throw new InvalidOperationException($"analysis {analysis.WindowNo} not found");
        Analyses[i] = Analyses[i] with { Stream = stream };
        AnalysisUpdates++;
        return true;
    }

    public void Dispose() { }
}
