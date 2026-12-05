using System.Text.RegularExpressions;
using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Mapping;
using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Series;
using Ids.Core.Universe;
using Microsoft.Extensions.Logging;

namespace Ids.Classic.Mapping;

/// <summary>An IDS instrument that might be the same security as a Yahoo symbol, and how it was found.</summary>
public sealed record MappingCandidate(string IdsKey, string Title, string Source /* seed | reuters | title */);

/// <summary>
/// Drafts <c>mapping.csv</c> (spec 7.3) for a human to review. Candidates come from fixed seeds, exact
/// <c>symbols.DB</c> Reuters matches (with rename seeds), then a History title search; a link is proposed
/// only when Yahoo's Sep-Oct 2003 prices agree with the IDS prices after one ratio (within 2%).
/// </summary>
public sealed partial class MappingBuilder(IClassicDatabase db, IPriceProvider provider, ILogger log)
{
    public static readonly DateOnly OverlapFrom = new(2003, 9, 1), OverlapTo = new(2003, 10, 3);

    /// <summary>Today's Yahoo symbol → the Reuters symbol the same business had in symbols.DB (2001).</summary>
    public static readonly IReadOnlyDictionary<string, string> RenameSeeds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["^FTSE"] = ".FTSE", ["BT-A.L"] = "BT.L", ["NG.L"] = "NGG.L", ["NWG.L"] = "RBOS.L", ["RKT.L"] = "RB.L",
        // renamed since 2001, same business and share line (checked against the overlap like every link)
        ["AV.L"] = "CGNU.L", ["IMB.L"] = "IMT.L", ["MGAM.L"] = "MGCR.L", ["DLN.L"] = "DWV.L", ["BKG.L"] = "BKL.L",
    };

    /// <summary>Yahoo symbols with no usable Reuters symbol, linked straight to an IDS key.</summary>
    public static readonly IReadOnlyDictionary<string, string> KeySeeds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["^FTMC"] = "MS,0441",
    };

    /// <summary>Decisions from the human review of the drafted file (2026-12-04), re-applied on every run.</summary>
    public static readonly IReadOnlyDictionary<string, (bool ForceNew, string Note)> Reviewed = new Dictionary<string, (bool, string)>(StringComparer.OrdinalIgnoreCase)
    {
        ["CLDN.L"] = (true, "reviewed: Yahoo's CLDN.L history before the July 2025 10:1 split is 100x too small " +
                            "(0.94 for 942.5p in 2003; a x49 monthly jump in 2025), so linking would carry that break into the chart"),
        ["CTY.L"] = (false, "reviewed: IDS title says 'Pfd' but its prices match the ordinary shares"),
    };

    /// <summary>Predecessors with a different share basis: never linked, whatever the prices say.</summary>
    public static readonly IReadOnlyList<string> NeverLinkTitles = ["Shell Transport"];

    private static readonly HashSet<string> StopWords =
        ["plc", "group", "holdings", "hldgs", "the", "and", "inc", "ltd", "limited", "co", "company", "to", "of", "uk"];

    private readonly Lazy<Dictionary<string, ClassicHistoryRow>> _history = new(() => db.AllHistory()
        .GroupBy(h => h.Market).ToDictionary(g => g.Key, g => g.MaxBy(h => h.Updated)!));

    public IReadOnlyList<MappingCandidate> Candidates(UniverseEntry entry)
    {
        var result = new List<MappingCandidate>();
        void Add(string key, string source)
        {
            if (_history.Value.TryGetValue(key, out var h) && !result.Any(c => c.IdsKey == key))
                result.Add(new MappingCandidate(key, h.Title, source));
        }

        if (KeySeeds.TryGetValue(entry.Symbol, out var seeded)) Add(seeded, "seed");
        var reuters = RenameSeeds.GetValueOrDefault(entry.Symbol, entry.Symbol);
        foreach (var s in db.AllSymbols().Where(s => s.ReutersSymbol.Equals(reuters, StringComparison.OrdinalIgnoreCase)))
            Add(s.IdsKey, "reuters");
        if (result.Count > 0 || entry.Kind != "Stock") return result;

        var name = Tokens(entry.Name);
        if (name.Count == 0) return result;
        foreach (var (h, score) in _history.Value.Values
                     .Where(h => h.Market.StartsWith("LO,", StringComparison.Ordinal) && h.Updated >= OverlapFrom)
                     .Select(h => (h, Tokens(h.Title)))
                     .Where(x => x.Item2.Count > 0 && x.Item2[0] == name[0] && name.All(x.Item2.Contains))
                     .Select(x => (x.h, Score: name.Count(x.Item2.Contains)))
                     .OrderByDescending(x => x.Score).ThenBy(x => x.h.Market).Take(3))
            Add(h.Market, "title");
        return result;
    }

    public async Task<MappingEntry> DecideAsync(UniverseEntry entry, CancellationToken ct) => (await DecideCoreAsync(entry, ct)).Entry;

    private async Task<(MappingEntry Entry, string? Source)> DecideCoreAsync(UniverseEntry entry, CancellationToken ct)
    {
        var (e, source) = await DecideByDataAsync(entry, ct);
        if (!Reviewed.TryGetValue(entry.Symbol, out var r)) return (e, source);
        return r.ForceNew
            ? (New(entry, Join(r.Note, $"draft was: {e.Decision} {e.IdsKey} {e.Ratio}")), null)
            : (e with { Note = Join(e.Note, r.Note) }, source);
    }

    private async Task<(MappingEntry Entry, string? Source)> DecideByDataAsync(UniverseEntry entry, CancellationToken ct)
    {
        var all = Candidates(entry);
        var excluded = all.Where(c => NeverLinkTitles.Any(t => c.Title.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
        var candidates = all.Except(excluded).ToList();
        string exclusion = excluded.Count == 0 ? "" :
            string.Join("; ", excluded.Select(c => $"never linked to {c.IdsKey} {c.Title} (predecessor, different share basis; spec 7.3)"));
        if (candidates.Count == 0)
            return (New(entry, Join(entry.Name, exclusion.Length > 0 ? exclusion : "no IDS match")), null);

        IReadOnlyList<HighLow> yahoo;
        try
        {
            var h = await provider.GetDailyAsync(entry.Symbol, OverlapFrom, OverlapTo, ct);
            yahoo = h.Bars.Select(b => new HighLow(b.Date, b.Low, b.High)).ToList();
        }
        catch (ProviderException e)
        {
            return (New(entry, Join(entry.Name, Join(exclusion, $"Yahoo: {e.Reason}; candidates {Describe(candidates)}"))), null);
        }
        if (yahoo.Count == 0)
            return (New(entry, Join(entry.Name, Join(exclusion, $"no Yahoo data for Sep-Oct 2003; candidates {Describe(candidates)}"))), null);

        var tried = new List<(MappingCandidate C, decimal Ratio, bool Consistent, int Days)>();
        foreach (var c in candidates)
        {
            var old = Observations(c.IdsKey);
            var (ratio, consistent, days) = SeriesMath.OverlapRatio(old, yahoo);
            tried.Add((c, ratio, consistent, days));
        }
        var best = tried.Where(t => t.Consistent).OrderBy(t => Math.Abs(Math.Log((double)t.Ratio))).FirstOrDefault();
        if (best.C is null)
        {
            var why = "overlap inconsistent: " +
                string.Join("; ", tried.Select(t => $"{t.C.IdsKey} {t.C.Title} ratio {t.Ratio:0.####} over {t.Days} days"));
            if (tried.Any(t => t.Days > 0))
                why += $"; REVIEW: likely the same company - compare with `IdsTool overlap <IDS folder> {entry.Symbol} <key>` and link by hand if only Yahoo's 2003 bars are bad";
            return (New(entry, Join(entry.Name, Join(exclusion, why))), null);
        }

        var note = $"{entry.Name} = {best.C.Title}; {best.C.Source}; {best.Days} days";
        if (best.C.Source == "title") note += "; REVIEW: matched by title";
        if (best.Ratio is < 0.5m or > 2m) note += $"; REVIEW: ratio {best.Ratio:0.####} (split or units?)";
        log.LogInformation("{Symbol} -> {Key} {Title} (ratio {Ratio:0.####})", entry.Symbol, best.C.IdsKey, best.C.Title, best.Ratio);
        return (new MappingEntry(entry.Symbol, best.C.IdsKey, MappingFile.Link, Math.Round(best.Ratio, 4), Join(exclusion, note)), best.C.Source);
    }

    /// <summary>Decides every universe entry; an IDS key is linked to one symbol only (seed, then reuters, then title, then the ratio nearest 1).</summary>
    public async Task<IReadOnlyList<MappingEntry>> BuildAsync(IReadOnlyList<UniverseEntry> universe, CancellationToken ct)
    {
        var entries = new List<MappingEntry>();
        var source = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in universe)
        {
            var (e, s) = await DecideCoreAsync(u, ct);
            entries.Add(e);
            source[e.Symbol] = s;
        }

        int Rank(MappingEntry e) => source[e.Symbol] switch { "seed" => 0, "reuters" => 1, _ => 2 };
        foreach (var group in entries.Where(e => e.IsLink).GroupBy(e => e.IdsKey).Where(g => g.Count() > 1).ToList())
        {
            var winner = group.OrderBy(Rank).ThenBy(e => Math.Abs(Math.Log((double)e.Ratio!.Value))).First();
            foreach (var loser in group.Where(e => e != winner))
                entries[entries.IndexOf(loser)] = loser with
                {
                    IdsKey = null, Decision = MappingFile.New, Ratio = null,
                    Note = $"IDS key {loser.IdsKey} already linked to {winner.Symbol}; was: {loser.Note}",
                };
        }
        return entries;
    }

    /// <summary>The IDS instrument's own Sep-Oct 2003 days, without the repeated pairs that pad its gaps.</summary>
    private List<HighLow> Observations(string market)
    {
        var data = db.GetData(market);
        if (data is null) return [];
        var series = ClassicLayout.ReadSeries(data, _history.Value[market]);
        var result = new List<HighLow>();
        HighLow? prev = null;
        foreach (var p in series)
        {
            bool repeat = prev is not null && prev.Low == p.Low && prev.High == p.High;
            if (p.Date >= OverlapFrom && p.Date <= OverlapTo && !repeat) result.Add(p);
            prev = p;
        }
        return result;
    }

    private static MappingEntry New(UniverseEntry e, string note) => new(e.Symbol, null, MappingFile.New, null, note);

    private static string Describe(IEnumerable<MappingCandidate> cs) => string.Join(", ", cs.Select(c => $"{c.IdsKey} {c.Title}"));

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "; " + b;

    private static List<string> Tokens(string s) =>
        NonWord().Split(s.ToLowerInvariant()).Where(t => t.Length > 0 && !StopWords.Contains(t)).ToList();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonWord();
}
