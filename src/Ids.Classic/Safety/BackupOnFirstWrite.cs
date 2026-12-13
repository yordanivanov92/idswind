using Ids.Classic.Db;
using Microsoft.Extensions.Logging;

namespace Ids.Classic.Safety;

/// <summary>
/// Makes the write session's backup just before its first write, so a run that changes nothing leaves no
/// backup behind (otherwise 10 quiet days would push out every useful one). A failed backup blocks every write
/// of the session, without being retried for each instrument.
/// </summary>
public sealed class BackupOnFirstWrite(IClassicDatabase inner, Func<string> backup, ILogger log) : IClassicDatabase
{
    private string? _path;
    private Exception? _failure;

    /// <summary>The session's backup, once made.</summary>
    public string? BackupPath => _path;

    public ClassicHistoryRow? GetHistory(string market) => inner.GetHistory(market);
    public ClassicDataRow? GetData(string market) => inner.GetData(market);
    public IReadOnlyList<ClassicHistoryRow> AllHistory() => inner.AllHistory();
    public IReadOnlyList<ClassicSymbolRow> AllSymbols() => inner.AllSymbols();
    public ClassicCategoryRow? GetCategory(string market) => inner.GetCategory(market);
    public IReadOnlySet<string> AllItemListKeys() => inner.AllItemListKeys();
    public IReadOnlyCollection<string> AllDataKeys(string marketCode) => inner.AllDataKeys(marketCode);
    public IReadOnlyCollection<string> AllCategoryKeys() => inner.AllCategoryKeys();

    public void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data)
    {
        EnsureBackup();
        inner.UpdatePrices(history, data);
    }

    public IReadOnlyList<ClassicAnalysisRow> AnalysesFor(string market) => inner.AnalysesFor(market);
    public IReadOnlyDictionary<short, string> Folders() => inner.Folders();

    public bool UpdateAnalysis(ClassicAnalysisRow analysis, byte[] stream)
    {
        EnsureBackup();
        return inner.UpdateAnalysis(analysis, stream);
    }

    public IReadOnlyList<ClassicAnalysisRow> AllAnalyses() => inner.AllAnalyses();
    public int FolderCounter() => inner.FolderCounter();

    public short InsertFolder(string name)
    {
        EnsureBackup();
        return inner.InsertFolder(name);
    }

    public int InsertAnalysis(ClassicAnalysisRow row)
    {
        EnsureBackup();
        return inner.InsertAnalysis(row);
    }

    public bool DeleteAnalysis(ClassicAnalysisRow row)
    {
        EnsureBackup();
        return inner.DeleteAnalysis(row);
    }

    public void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol)
    {
        EnsureBackup();
        inner.InsertInstrument(history, data, category, itemListTitle, symbol);
    }

    /// <summary>The inner database belongs to the caller.</summary>
    public void Dispose() { }

    private void EnsureBackup()
    {
        if (_path is not null) return;
        if (_failure is not null) throw new InvalidOperationException($"no backup, so nothing is written: {_failure.Message}", _failure);
        try
        {
            _path = backup();
            log.LogInformation("Backup of the IDS tables: {Path}", _path);
        }
        catch (Exception e)
        {
            _failure = e;
            log.LogError(e, "Backup of the IDS tables failed; the classic tables are not written this run");
            throw new InvalidOperationException($"no backup, so nothing is written: {e.Message}", e);
        }
    }
}
