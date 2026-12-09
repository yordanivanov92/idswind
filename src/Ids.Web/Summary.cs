using Ids.Core.Model;

namespace Ids.Web;

/// <summary>One row of the market overview (milestone 2 §2.1). Changes and distances are percentages; null where the
/// history is too short for them.</summary>
public sealed record SummaryRow(string Symbol, string Name, string Group, DateOnly? Date, decimal? Close,
    double? Day, double? Week, double? Month, double? Ytd, double? Year,
    decimal? High52, decimal? Low52, double? FromHigh, double? Rsi, double? VsSma50, double? VsSma200, double? VolumeRatio);

public static class Summary
{
    public const int RsiPeriod = 14;

    public static SummaryRow For(Instrument i, string group, IReadOnlyList<Bar> bars)
    {
        var closed = bars.Where(b => b.Close is not null).ToList();
        if (closed.Count == 0)
            return new SummaryRow(i.Symbol, i.Name, group, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
        var last = closed[^1];
        double close = (double)last.Close!.Value;
        double? Back(int n) => closed.Count > n ? Pct(close, (double)closed[^(n + 1)].Close!.Value) : null;
        var lastYearEnd = closed.LastOrDefault(b => b.Date.Year < last.Date.Year);
        var year = bars.Where(b => b.Date > last.Date.AddDays(-365) && b.Date <= last.Date).ToList();
        decimal high = year.Max(b => b.High), low = year.Min(b => b.Low);
        double? Sma(int n) => closed.Count >= n ? closed.TakeLast(n).Average(b => (double)b.Close!.Value) : null;
        var withVolume = bars.Where(b => b.Volume is > 0).ToList();
        double? volume = withVolume.Count > 20 && withVolume[^1].Date == last.Date
            ? withVolume[^1].Volume!.Value / withVolume.SkipLast(1).TakeLast(20).Average(b => (double)b.Volume!.Value)
            : null;
        return new SummaryRow(i.Symbol, i.Name, group, last.Date, last.Close,
            Back(1), Back(5), Back(21), lastYearEnd is null ? null : Pct(close, (double)lastYearEnd.Close!.Value), Back(252),
            high, low, Pct(close, (double)high), Rsi(closed.Select(b => (double)b.Close!.Value).ToList()),
            Sma(50) is { } s50 ? Pct(close, s50) : null, Sma(200) is { } s200 ? Pct(close, s200) : null, volume);
    }

    private static double? Pct(double now, double then) => then == 0 ? null : (now / then - 1) * 100;

    /// <summary>Wilder's RSI of the closes (the same as the page's indicators.js).</summary>
    public static double? Rsi(IReadOnlyList<double> closes, int n = RsiPeriod)
    {
        if (closes.Count <= n) return null;
        double gain = 0, loss = 0;
        for (int k = 1; k <= n; k++)
        {
            var c = closes[k] - closes[k - 1];
            if (c > 0) gain += c; else loss -= c;
        }
        gain /= n; loss /= n;
        for (int k = n + 1; k < closes.Count; k++)
        {
            var c = closes[k] - closes[k - 1];
            gain = (gain * (n - 1) + Math.Max(c, 0)) / n;
            loss = (loss * (n - 1) + Math.Max(-c, 0)) / n;
        }
        return loss == 0 ? 100 : 100 - 100 / (1 + gain / loss);
    }
}
