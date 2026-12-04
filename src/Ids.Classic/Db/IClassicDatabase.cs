namespace Ids.Classic.Db;

/// <summary>The classic program's tables (Shared\ and Private.V20\ under the IDS folder).</summary>
public interface IClassicDatabase : IDisposable
{
    ClassicHistoryRow? GetHistory(string market);
    ClassicDataRow? GetData(string market);
    IReadOnlyList<ClassicHistoryRow> AllHistory();
    IReadOnlyList<ClassicSymbolRow> AllSymbols();
    ClassicCategoryRow? GetCategory(string market);
    IReadOnlySet<string> AllItemListKeys();

    /// <summary>Rewrites an existing instrument's History row and price blocks.</summary>
    void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data);

    /// <summary>Registers a new instrument in History, &lt;CC&gt;_DATA, Category, ItemList and symbols.</summary>
    void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol);
}
