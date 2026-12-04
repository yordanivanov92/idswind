using Ids.Core.Model;
using Ids.Core.Time;

namespace Ids.Core.Series;

public static class SeriesMath
{
    /// <summary>
    /// One entry per weekday in [from, to]. A weekday without a bar repeats the previous entry
    /// (the classic program's holiday convention); weekdays before the first bar use the first bar.
    /// Weekend bars and bars outside the range only seed the fill.
    /// </summary>
    public static List<HighLow> FillWeekdays(IReadOnlyList<DailyBar> bars, DateOnly from, DateOnly to)
    {
        var byDate = new Dictionary<DateOnly, DailyBar>();
        foreach (var b in bars) byDate[b.Date] = b;
        var ordered = bars.OrderBy(b => b.Date).ToList();
        var result = new List<HighLow>();
        if (ordered.Count == 0) return result;

        // seed with the last bar before the range, else the first bar
        DailyBar? current = ordered.LastOrDefault(b => b.Date < from) ?? ordered[0];
        foreach (var d in LondonCalendar.Weekdays(from, to))
        {
            if (byDate.TryGetValue(d, out var bar)) current = bar;
            result.Add(new HighLow(d, current.Low, current.High));
        }
        return result;
    }

    public static List<HighLow> Weekly(IReadOnlyList<HighLow> weekdays) =>
        Aggregate(weekdays, LondonCalendar.MondayOf);

    public static List<HighLow> Monthly(IReadOnlyList<HighLow> weekdays) =>
        Aggregate(weekdays, LondonCalendar.MonthKey);

    private static List<HighLow> Aggregate(IReadOnlyList<HighLow> days, Func<DateOnly, DateOnly> key) =>
        days.GroupBy(d => key(d.Date))
            .OrderBy(g => g.Key)
            .Select(g => new HighLow(g.Key, g.Min(x => x.Low), g.Max(x => x.High)))
            .ToList();

    /// <summary>
    /// Median of new.mid / old.mid over common dates (mid = (low + high) / 2). Consistent when there
    /// are at least 5 common days and at least 75% of them are within 2% of the median: Yahoo's 2003
    /// London data has flat placeholder bars and stray highs on otherwise identical series (spike S1/T9).
    /// </summary>
    public const int OverlapMinDays = 5;
    public const decimal OverlapTolerance = 0.02m, OverlapMinAgreeing = 0.75m;

    public static (decimal Ratio, bool Consistent, int Days) OverlapRatio(
        IReadOnlyList<HighLow> oldSeries, IReadOnlyList<HighLow> newSeries)
    {
        var old = new Dictionary<DateOnly, HighLow>();
        foreach (var o in oldSeries) old[o.Date] = o;
        var ratios = new List<decimal>();
        foreach (var n in newSeries)
        {
            if (!old.TryGetValue(n.Date, out var o)) continue;
            decimal oldMid = (o.Low + o.High) / 2, newMid = (n.Low + n.High) / 2;
            if (oldMid <= 0 || newMid <= 0) continue;
            ratios.Add(newMid / oldMid);
        }
        if (ratios.Count == 0) return (1m, false, 0);
        ratios.Sort();
        int c = ratios.Count;
        decimal median = c % 2 == 1 ? ratios[c / 2] : (ratios[c / 2 - 1] + ratios[c / 2]) / 2;
        int agreeing = ratios.Count(r => Math.Abs(r / median - 1) <= OverlapTolerance);
        bool consistent = c >= OverlapMinDays && agreeing >= OverlapMinAgreeing * c;
        return (median, consistent, c);
    }

    public static List<HighLow> Scale(IReadOnlyList<HighLow> s, decimal ratio) =>
        s.Select(x => x with { Low = x.Low * ratio, High = x.High * ratio }).ToList();
}
