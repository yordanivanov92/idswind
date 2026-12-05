using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Mapping;
using Ids.Core.Store;
using Ids.Core.Sync;
using Microsoft.Extensions.Logging;

namespace Ids.Classic.Safety;

/// <summary>
/// Spec 7.7: the classic tables must be the original IDS data (every History row updated on or before
/// 2003-10-03, every price blob decodes), apart from the rows this service wrote itself. Anything else, such as
/// the ChatGPT-edited copy in the client's notes, stops the service before its first write.
/// </summary>
public static class StartingDataCheck
{
    public static readonly DateOnly OriginalDataEnd = new(2003, 10, 3);
    public const int MaxProblemsListed = 20;

    /// <summary>
    /// A row is accepted when it is original (Updated ≤ 2003-10-03), one of <paramref name="ourKeys"/>, or registered
    /// by the service (Started after 2003-10-03: no original instrument starts that late).
    /// </summary>
    public static (bool Ok, IReadOnlyList<string> Problems) Run(IClassicDatabase db, IReadOnlySet<string>? ourKeys = null)
    {
        var problems = new List<string>();
        int foreign = 0, broken = 0;
        foreach (var h in db.AllHistory())
        {
            bool ours = h.Started > OriginalDataEnd || ourKeys?.Contains(h.Market) == true;
            if (!ours && h.Updated > OriginalDataEnd && foreign++ < MaxProblemsListed)
                problems.Add($"{h.Market} {h.Title}: updated {h.Updated:yyyy-MM-dd}, after the original data ends");
            if (BlobProblem(db, h) is { } p && broken++ < MaxProblemsListed)
                problems.Add($"{h.Market} {h.Title}: {p}");
        }
        if (foreign > MaxProblemsListed) problems.Add($"... {foreign} rows updated after {OriginalDataEnd:yyyy-MM-dd} in all");
        if (broken > MaxProblemsListed) problems.Add($"... {broken} rows with unreadable prices in all");
        return (problems.Count == 0, problems);
    }

    /// <summary>
    /// Runs before every write session. On an untouched original folder (a first run, or the folders restored
    /// from idswin.zip) the store forgets what it wrote to a previous folder: every instrument is written in full
    /// again, and instruments the service registered get new keys.
    /// </summary>
    public static (bool Ok, IReadOnlyList<string> Problems) BeforeWrites(
        IClassicDatabase db, PriceStore store, IReadOnlyDictionary<string, MappingEntry> mapping, ILogger log)
    {
        var instruments = store.GetInstruments();
        var ourKeys = instruments.Where(i => i.IdsKey is not null).Select(i => i.IdsKey!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (ok, problems) = Run(db, ourKeys);
        if (!ok) return (ok, problems);

        if (db.AllHistory().All(h => h.Updated <= OriginalDataEnd))
        {
            int forgotten = 0;
            foreach (var i in instruments)
            {
                var linked = mapping.TryGetValue(i.Symbol, out var m) && m.IsLink ? m.IdsKey : null;
                if (i.IdsKey is not null && !string.Equals(i.IdsKey, linked, StringComparison.OrdinalIgnoreCase))
                    store.UpsertInstrument(i with { IdsKey = null });
                if (store.GetMeta(SyncEngine.ClassicDoneKey(i.Symbol)) is not null)
                {
                    store.SetMeta(SyncEngine.ClassicDoneKey(i.Symbol), "original folder");
                    forgotten++;
                }
            }
            if (forgotten > 0)
                log.LogWarning("The IDS folder holds the original data only: {Count} instruments will be written in full again", forgotten);
        }
        return (true, problems);
    }

    private static string? BlobProblem(IClassicDatabase db, ClassicHistoryRow h)
    {
        var d = db.GetData(h.Market);
        if (d is null) return $"no row in {ClassicPaths.DataTable(h.Market)}";
        foreach (var (name, blob) in new[] { ("daily", d.Days), ("weekly", d.Weeks), ("monthly", d.Months),
                     ("daily window", h.Days), ("weekly window", h.Weeks), ("monthly window", h.Months) })
        {
            if (blob.Length % 8 is not (0 or 4)) return $"{name} prices are {blob.Length} bytes, not whole pairs";
            // structure only: 315 original rows hold inverted pairs (high below low), so prices are not judged
            foreach (var (low, high) in PriceBlob.Decode(blob))
                if (low < 0 || high < 0) return $"{name} prices hold a negative value ({low}, {high})";
        }
        return null;
    }
}
