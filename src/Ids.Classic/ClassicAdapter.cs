using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Series;
using Ids.Core.Sync;
using Microsoft.Extensions.Logging;

namespace Ids.Classic;

/// <summary>
/// Writes an instrument's full store history into the classic tables (spec 7.4).
/// <list type="bullet">
/// <item><b>Existing IDS instrument</b> (linked, or registered by us earlier): the IDS days before the store's
///   first day are kept, scaled by the ratio between the two over their most recent common days (≤ 20, repeats
///   dropped); every day the store covers comes from the store. The ratio is re-derived on every call, so a
///   normal day gives 1 (idempotent) and a split resync re-scales the old part once. A doubtful join
///   (inconsistent overlap) is never written: it throws and the sync engine retries next run.</item>
/// <item><b>New instrument</b>: the next free LO key and slot, Category/ItemList/symbols rows, then
///   <c>registered(symbol, key)</c> so the store remembers the key. If that callback's write was lost, the
///   instrument is found again through its symbols row (only rows we created: Started after 2003-10-03).</item>
/// </list>
/// Nothing is written when the new layout equals what the tables already hold.
/// </summary>
public sealed class ClassicAdapter(IClassicDatabase db, ILogger log, Action<string, string>? registered = null,
    AnalysisRecord? analyses = null, Ids.Core.Store.PriceStore? store = null) : IClassicSink
{
    /// <summary>The folders "FTSE 100 now", "FTSE 250 now" and "ETFs" follow the instruments (folder entries design).</summary>
    public void Finish()
    {
        if (store is not null)
            Folders.FolderSync.Run(db, store, Ids.Core.Time.LondonCalendar.ToLondonDate(DateTimeOffset.UtcNow), log);
    }

    public const int JoinDays = 20;
    /// <summary>A join ratio this close to 1 is Yahoo-vs-IDS noise, not a split: the original prices (and the
    /// analyses saved on them) stay exactly as they were; the join shows a step of at most 0.5%.</summary>
    public const decimal JoinSnap = 0.005m;
    public static readonly DateOnly OriginalDataEnd = new(2003, 10, 3);

    public const short CategoryUkEquities = 10, CategoryOeic = 14, CategoryWorldMarket = 20;
    public const short AreaUk = 1, CurrencyGbp = 1, CurrencyUsd = 2;

    public void Apply(Instrument instrument, IReadOnlyList<DailyBar> fullHistory)
    {
        if (fullHistory.Count == 0) return;
        var bars = fullHistory.OrderBy(b => b.Date).ToList();
        var key = instrument.IdsKey ?? FindRegistered(instrument.Symbol);
        if (key is null)
        {
            Register(instrument, bars);
            return;
        }
        if (instrument.IdsKey is null)
        {
            log.LogWarning("{Symbol}: found again as {Key} (its registration was not saved in the store)", instrument.Symbol, key);
            registered?.Invoke(instrument.Symbol, key);
        }
        Update(instrument, key, bars);
    }

    private string? FindRegistered(string symbol) =>
        db.AllSymbols()
            .Where(s => s.ReutersSymbol.Equals(symbol, StringComparison.OrdinalIgnoreCase))
            .Select(s => s.IdsKey)
            .FirstOrDefault(k => db.GetHistory(k) is { } h && h.Started > OriginalDataEnd);

    private void Update(Instrument instrument, string key, List<DailyBar> bars)
    {
        var h = db.GetHistory(key) ?? throw new InvalidOperationException($"{instrument.Symbol}: IDS key {key} is not in History.DB");
        var d = db.GetData(key) ?? throw new InvalidOperationException($"{instrument.Symbol}: IDS key {key} has no price row");
        var classic = ClassicLayout.ReadSeries(d, h);
        var storeFirst = bars[0].Date;
        var before = classic.Where(p => p.Date < storeFirst).ToList();

        decimal ratio = 1;
        if (before.Count > 0)
        {
            var storeByDate = bars.ToDictionary(b => b.Date);
            var oldDays = RealObservations(classic).Where(p => storeByDate.ContainsKey(p.Date)).TakeLast(JoinDays).ToList();
            var newDays = oldDays.Select(p => storeByDate[p.Date]).Select(b => new HighLow(b.Date, b.Low, b.High)).ToList();
            var (r, consistent, days) = SeriesMath.OverlapRatio(oldDays, newDays);
            if (!consistent)
                throw new InvalidOperationException(
                    $"{instrument.Symbol}: IDS history of {key} and the store disagree over {days} common days (ratio {r:0.####}); classic tables not written");
            ratio = Math.Abs(r - 1) < JoinSnap ? 1 : r;
        }

        var series = SeriesMath.Scale(before, ratio).Concat(SeriesMath.FillWeekdays(bars, storeFirst, bars[^1].Date)).ToList();
        // IDS's own weekly and monthly values for the weeks and months that end before the store's prices: on a
        // few instruments they differ from what the days give (Travis Perkins 1995-97), and analyses are drawn on them
        var keptWeeks = SeriesMath.Scale(ClassicLayout.ReadWeeks(d, h).Where(w => w.Date.AddDays(7) <= storeFirst).ToList(), ratio);
        var keptMonths = SeriesMath.Scale(ClassicLayout.ReadMonths(d, h)
            .Where(m => new DateOnly(m.Date.Year, m.Date.Month, 1).AddMonths(1) <= storeFirst).ToList(), ratio);
        var layout = ClassicLayout.Build(h.Started, series, keptWeeks, keptMonths);
        var row = ClassicRowFactory.WithLayout(h, layout);
        var data = layout.Data with { Market = key };
        if (Same(h, d, row, data)) return;

        // the analyses first: a run interrupted after them finds them recorded and does not scale them twice.
        // Only while the old prices are still IDS's own (the first join): a later split resync leaves analyses as
        // they are, as IDS itself did after a split.
        if (ratio != 1 && h.Updated <= OriginalDataEnd) RescaleAnalyses(instrument, key, ratio);
        db.UpdatePrices(row, data);
        log.LogInformation("{Symbol}: {Key} written up to {Updated}{Join}", instrument.Symbol, key, layout.Updated,
            ratio == 1 ? "" : $" (IDS days before {storeFirst} scaled by {ratio:0.####})");
    }

    /// <summary>
    /// Fix B (spike S5): the saved analyses drawn on IDS's own prices (saved by 3 Oct 2003) follow the old prices
    /// when they are scaled at the join: their prices × ratio, their Gann angles as exact fractions. An analysis
    /// that does not decode completely, or was saved later (drawn on the new prices), is left as it is.
    /// </summary>
    private void RescaleAnalyses(Instrument instrument, string key, decimal ratio)
    {
        int done = 0;
        foreach (var a in db.AnalysesFor(key))
        {
            if (a.Modified is not { } saved || DateOnly.FromDateTime(saved) > OriginalDataEnd) continue;
            if (analyses?.Get(a.WindowNo) == AnalysisRecord.Value(ratio, a.Stream)) continue;   // already rescaled by this ratio
            if (AnalysisStream.Rescale(a.Stream, ratio) is not { } scaled)
            {
                log.LogWarning("{Symbol}: saved analysis {Window} could not be read completely; left as it was", instrument.Symbol, a.WindowNo);
                continue;
            }
            // recorded first: a run stopped between the two finds the record and never scales it twice
            analyses?.Set(a.WindowNo, AnalysisRecord.Value(ratio, scaled));
            if (db.UpdateAnalysis(a, scaled)) done++;
            else log.LogWarning("{Symbol}: saved analysis {Window} was saved again in IDS Charting during the update; left as it is",
                instrument.Symbol, a.WindowNo);
        }
        if (done > 0)
            log.LogInformation("{Symbol}: {Count} saved analyses rescaled by {Ratio:0.####} with the old prices", instrument.Symbol, done, ratio);
    }

    private void Register(Instrument instrument, List<DailyBar> bars)
    {
        var started = bars[0].Date;
        var layout = ClassicLayout.Build(started, SeriesMath.FillWeekdays(bars, started, bars[^1].Date));
        var key = ClassicRowFactory.NextKey("LO", ClassicRowFactory.KeysInUse(db, "LO"));
        var history = ClassicRowFactory.NewHistory(key, ClassicRowFactory.NextSlot(db), instrument.Name, started, layout);
        var category = new ClassicCategoryRow(key, CategoryFor(instrument.Kind), AreaUk, 1, 0, 0, 0, CurrencyCode(instrument));
        db.InsertInstrument(history, layout.Data with { Market = key }, category, history.Title.ToUpperInvariant(),
            new ClassicSymbolRow(key, null, instrument.Symbol, null));
        log.LogInformation("{Symbol}: registered as {Key} \"{Title}\" ({From} to {To})", instrument.Symbol, key, history.Title, started, layout.Updated);
        registered?.Invoke(instrument.Symbol, key);
    }

    private static short CategoryFor(string kind) => kind switch
    {
        "ETF" => CategoryOeic,
        "Index" => CategoryWorldMarket,
        _ => CategoryUkEquities,
    };

    private short CurrencyCode(Instrument i)
    {
        switch (i.Currency.ToUpperInvariant())
        {
            case "GBP" or "GBX" or "": return CurrencyGbp;   // GBp (pence) upper-cases to GBP
            case "USD": return CurrencyUsd;
            default:
                log.LogWarning("{Symbol}: currency {Currency} has no IDS code; recorded as GBP", i.Symbol, i.Currency);
                return CurrencyGbp;
        }
    }

    /// <summary>Drops days whose pair repeats the previous day's (how IDS and FillWeekdays pad gaps).</summary>
    private static IEnumerable<HighLow> RealObservations(IEnumerable<HighLow> series)
    {
        HighLow? prev = null;
        foreach (var p in series)
        {
            if (prev is null || prev.Low != p.Low || prev.High != p.High) yield return p;
            prev = p;
        }
    }

    private static bool Same(ClassicHistoryRow h, ClassicDataRow d, ClassicHistoryRow h2, ClassicDataRow d2) =>
        d.Days.AsSpan().SequenceEqual(d2.Days) && d.Weeks.AsSpan().SequenceEqual(d2.Weeks) && d.Months.AsSpan().SequenceEqual(d2.Months)
        && h.Days.AsSpan().SequenceEqual(h2.Days) && h.Weeks.AsSpan().SequenceEqual(h2.Weeks) && h.Months.AsSpan().SequenceEqual(h2.Months)
        && h.Updated == h2.Updated && h.Active == h2.Active
        && h.HighestPrice == h2.HighestPrice && h.HighestDate == h2.HighestDate
        && h.LowestPrice == h2.LowestPrice && h.LowestDate == h2.LowestDate
        && h.DailyFrom == h2.DailyFrom && h.DailyUpto == h2.DailyUpto
        && h.WeeklyFrom == h2.WeeklyFrom && h.WeeklyUpto == h2.WeeklyUpto
        && h.MonthlyFrom == h2.MonthlyFrom && h.MonthlyUpto == h2.MonthlyUpto;
}
