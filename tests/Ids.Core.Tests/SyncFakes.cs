using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Sync;

namespace Ids.Core.Tests;

/// <summary>Scripted daily histories per symbol; records every request.</summary>
public sealed class FakeProvider : IPriceProvider
{
    public Dictionary<string, List<DailyBar>> Bars { get; } = new();
    public Dictionary<string, List<SplitEvent>> Splits { get; } = new();
    /// <summary>Yahoo answers "not found" (HTTP 404) for these.</summary>
    public HashSet<string> Failing { get; } = new();
    /// <summary>Yahoo does not answer for these (the provider gave up after its retries).</summary>
    public HashSet<string> Unreachable { get; } = new();
    public List<(string Symbol, DateOnly From, DateOnly To)> Calls { get; } = new();

    public Task<DailyHistory> GetDailyAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct)
    {
        Calls.Add((symbol, from, to));
        if (Failing.Contains(symbol)) throw new ProviderException(symbol, "HTTP 404", notFound: true);
        if (Unreachable.Contains(symbol)) throw new ProviderException(symbol, "gave up after 4 attempts: timeout");
        var bars = Bars.GetValueOrDefault(symbol, []).Where(b => b.Date >= from && b.Date <= to).ToList();
        var splits = Splits.GetValueOrDefault(symbol, []).Where(s => s.Date >= from && s.Date <= to).ToList();
        return Task.FromResult(new DailyHistory(symbol, "GBp", bars, splits));
    }

    public Task<IReadOnlyList<IntradayBar>> GetIntraday15mAsync(string symbol, CancellationToken ct) => throw new NotSupportedException();
    public Task<Quote> GetQuoteAsync(string symbol, CancellationToken ct) => throw new NotSupportedException();

    /// <summary>One bar per weekday from..to; price(date) gives the mid price.</summary>
    public static List<DailyBar> Weekdays(DateOnly from, DateOnly to, Func<DateOnly, decimal> price)
    {
        var list = new List<DailyBar>();
        for (var d = from; d <= to; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) list.Add(Bar(d, price(d)));
        return list;
    }

    public static DailyBar Bar(DateOnly d, decimal p) => new(d, p, p * 1.01m, p * 0.99m, p, 1000);
}

public sealed class FakeClassicSink : IClassicSink
{
    public List<(Instrument Instrument, IReadOnlyList<DailyBar> History)> Calls { get; } = new();
    public int FailNext { get; set; }
    public int DeferNext { get; set; }

    public void Apply(Instrument instrument, IReadOnlyList<DailyBar> fullHistory)
    {
        if (FailNext > 0) { FailNext--; throw new IOException("table is locked"); }
        if (DeferNext > 0) { DeferNext--; throw new ClassicDeferredException("IDS Charting was opened"); }
        Calls.Add((instrument, fullHistory));
    }
}
