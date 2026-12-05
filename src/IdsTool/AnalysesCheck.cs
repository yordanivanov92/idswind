using Ids.Classic;
using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Core.Mapping;

namespace IdsTool;

/// <summary>
/// Read-only check of the saved analyses (fix B): how many decode completely, and how many the first update will
/// rescale (saved by 3 Oct 2003, on a linked instrument whose join ratio is outside the 0.5% snap).
/// </summary>
internal static class AnalysesCheck
{
    public static int Run(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("usage: IdsTool analyses-check <IDS folder> [--mapping config/mapping.csv]");
        var o = Commands.Options(args[1..]);
        using var db = new FileClassicDatabase(args[1]);
        var mapping = MappingFile.Load(o.GetValueOrDefault("mapping") ?? "config/mapping.csv");
        var ratios = mapping.Values.Where(e => e is { IsLink: true, Ratio: not null })
            .GroupBy(e => e.IdsKey!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Ratio!.Value, StringComparer.OrdinalIgnoreCase);
        var keys = db.AllHistory().Select(h => h.Market).Distinct().ToList();
        int total = 0, decode = 0, rescaled = 0, refused = 0;
        var instruments = new HashSet<string>();
        foreach (var key in keys)
            foreach (var a in db.AnalysesFor(key))
            {
                total++;
                bool ok = AnalysisStream.Rescale(a.Stream, 0.5m) is not null;
                if (ok) decode++;
                if (!ratios.TryGetValue(key, out var r) || Math.Abs(r - 1) < ClassicAdapter.JoinSnap) continue;
                if (a.Modified is not { } m || DateOnly.FromDateTime(m) > ClassicAdapter.OriginalDataEnd) continue;   // as the adapter
                if (ok) { rescaled++; instruments.Add(key); }
                else { refused++; Console.WriteLine($"  {key} window {a.WindowNo}: does not decode completely, would be left as it is"); }
            }
        Console.WriteLine($"{total} saved analyses, {decode} decode completely");
        Console.WriteLine($"the first update rescales {rescaled} of them on {instruments.Count} instruments; {refused} would be left as they are");
        return refused == 0 ? 0 : 1;
    }
}
