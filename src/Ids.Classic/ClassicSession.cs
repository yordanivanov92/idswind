using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Classic.Safety;
using Ids.Core.Mapping;
using Ids.Core.Store;
using Ids.Core.Sync;
using Microsoft.Extensions.Logging;

namespace Ids.Classic;

/// <summary>
/// Opens a write session on the classic tables: the starting data check (spec 7.7), then a sink that backs the
/// tables up before its first write (keep 10) and records each key it registers in the store.
/// </summary>
public static class ClassicSession
{
    public const int KeepBackups = 10;

    /// <returns>The sink, or null with the problems that stop the session.</returns>
    public static (IClassicSink? Sink, IReadOnlyList<string> Problems) Open(
        IClassicDatabase db, string idsRoot, string backupDir, PriceStore store,
        IReadOnlyDictionary<string, MappingEntry> mapping, ILogger log)
    {
        var (ok, problems) = StartingDataCheck.BeforeWrites(db, store, mapping, log);
        if (!ok)
        {
            log.LogError("The IDS folder {Root} is not the original IDS data; nothing is written. Restore Shared and Private.V20 from idswin.zip. {Problems}",
                idsRoot, string.Join("; ", problems));
            return (null, problems);
        }
        var guarded = new BackupOnFirstWrite(db, () => BackupService.CreateZip(idsRoot, backupDir, KeepBackups), log);
        var analyses = new AnalysisRecord(w => store.GetMeta(AnalysisRecord.Key(w)), (w, v) => store.SetMeta(AnalysisRecord.Key(w), v));
        return (new ClassicAdapter(guarded, log, (symbol, key) => Remember(store, symbol, key), analyses, store), []);
    }

    private static void Remember(PriceStore store, string symbol, string key)
    {
        var i = store.GetInstruments().First(x => x.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase));
        store.UpsertInstrument(i with { IdsKey = key });
    }
}
