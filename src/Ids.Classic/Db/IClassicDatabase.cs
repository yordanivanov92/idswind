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

    /// <summary>Every key in the price table of a market code (e.g. "LO" → LO_DATA).</summary>
    IReadOnlyCollection<string> AllDataKeys(string marketCode);

    /// <summary>Every key in Category.</summary>
    IReadOnlyCollection<string> AllCategoryKeys();

    /// <summary>Rewrites an existing instrument's History row and price blocks.</summary>
    void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data);

    /// <summary>The "Analysed" tree's folders (Private.V20\folders.DB): key → name.</summary>
    IReadOnlyDictionary<short, string> Folders();

    /// <summary>The saved analyses of one instrument (Private.V20\Analysis.DB).</summary>
    IReadOnlyList<ClassicAnalysisRow> AnalysesFor(string market);

    /// <summary>Replaces a saved analysis's stream (same length); nothing else in its row changes. False, and nothing
    /// written, when the row no longer holds <c>analysis.Stream</c> (saved again in IDS Charting since it was read).</summary>
    bool UpdateAnalysis(ClassicAnalysisRow analysis, byte[] stream);

    /// <summary>Every saved analysis and folder entry (Private.V20\Analysis.DB).</summary>
    IReadOnlyList<ClassicAnalysisRow> AllAnalyses();

    /// <summary>The last key folders.DB handed out (the auto-increment counter in its header). It goes back down only
    /// when the tables are restored from an older copy, such as "Start again from the original IDS data".</summary>
    int FolderCounter();

    /// <summary>Adds a folder to the Analysed tree; returns its new key.</summary>
    short InsertFolder(string name);

    /// <summary>Adds a saved analysis or folder entry (its WindowNo is ignored); returns its new window number.</summary>
    int InsertAnalysis(ClassicAnalysisRow row);

    /// <summary>Deletes a saved analysis or folder entry. False, and nothing deleted, when the row no longer holds
    /// <c>row.Stream</c> in <c>row.FolderKey</c> (the client saved or moved it since it was read).</summary>
    bool DeleteAnalysis(ClassicAnalysisRow row);

    /// <summary>Registers a new instrument in History, &lt;CC&gt;_DATA, Category, ItemList and symbols.</summary>
    void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol);
}
