using Ids.Classic;
using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Store;
using Ids.Core.Sync;

namespace Ids.Web;

public enum Period { Day, Week, Month }

/// <summary>One bar of a chart. Days from IDS's own history have only a high and low: open = close = midpoint.</summary>
public sealed record Bar(DateOnly Date, decimal? Open, decimal High, decimal Low, decimal? Close, long? Volume);

/// <summary>The series a chart shows (spec 6.3): IDS's own history, once joined, then the store's days.</summary>
public static class PriceSeries
{
    public static IReadOnlyList<Bar> Daily(PriceStore store, IClassicDatabase? ids, Instrument instrument)
    {
        var held = store.GetHeldDays(instrument.Symbol).Select(h => h.Date).ToHashSet();
        var stored = BadPrints.Clean(store.GetDailyBars(instrument.Symbol).Where(b => !held.Contains(b.Date)).ToList(), out _);
        var bars = stored.Select(b => new Bar(b.Date, b.Open, b.High, b.Low, b.Close, b.Volume)).ToList();
        var first = bars.Count > 0 ? bars[0].Date : DateOnly.MaxValue;
        return [.. IdsHistory(ids, instrument, first), .. bars];
    }

    /// <summary>The store's days from <paramref name="from"/> (held days left out, bad prints trimmed): the overview's input.</summary>
    public static IReadOnlyList<Bar> Recent(PriceStore store, Instrument instrument, DateOnly from)
    {
        var held = store.GetHeldDays(instrument.Symbol).Select(h => h.Date).ToHashSet();
        return BadPrints.Clean(store.GetDailyBars(instrument.Symbol, from).Where(b => !held.Contains(b.Date)).ToList(), out _)
            .Select(b => new Bar(b.Date, b.Open, b.High, b.Low, b.Close, b.Volume)).ToList();
    }

    /// <summary>IDS's high/low days before <paramref name="before"/>, once the service has joined them (History row
    /// updated after the original data's end: they are then at today's price level). Repeated padding days dropped.</summary>
    private static IEnumerable<Bar> IdsHistory(IClassicDatabase? ids, Instrument instrument, DateOnly before)
    {
        if (ids is null || instrument.IdsKey is not { } key || ids.GetHistory(key) is not { } h
            || h.Updated <= ClassicAdapter.OriginalDataEnd || ids.GetData(key) is not { } d)
            yield break;
        HighLow? prev = null;
        foreach (var p in ClassicLayout.ReadSeries(d, h))
        {
            if (p.Date >= before) yield break;
            bool repeat = prev is not null && prev.Low == p.Low && prev.High == p.High;
            prev = p;
            if (repeat || p.High <= 0) continue;
            var mid = (p.Low + p.High) / 2;
            yield return new Bar(p.Date, mid, Math.Max(p.High, p.Low), Math.Min(p.High, p.Low), mid, null);
        }
    }

    /// <summary>The first date a chart can show (without reading every price).</summary>
    public static DateOnly? FirstDate(PriceStore store, IClassicDatabase? ids, Instrument instrument)
    {
        if (ids is not null && instrument.IdsKey is { } key && ids.GetHistory(key) is { } h && h.Updated > ClassicAdapter.OriginalDataEnd)
            return h.Started;
        return store.GetFirstDailyDate(instrument.Symbol);
    }

    public static IReadOnlyList<Bar> Aggregate(IReadOnlyList<Bar> daily, Period period) => period switch
    {
        Period.Day => daily,
        _ => daily.GroupBy(b => period == Period.Week ? b.Date.AddDays(-(((int)b.Date.DayOfWeek + 6) % 7)) : new DateOnly(b.Date.Year, b.Date.Month, 1))
            .Select(g =>
            {
                var days = g.ToList();
                var volumes = days.Where(d => d.Volume is not null).Select(d => d.Volume!.Value).ToList();
                return new Bar(g.Key, days[0].Open, days.Max(d => d.High), days.Min(d => d.Low), days[^1].Close,
                    volumes.Count == 0 ? null : volumes.Sum());
            })
            .ToList(),
    };
}
