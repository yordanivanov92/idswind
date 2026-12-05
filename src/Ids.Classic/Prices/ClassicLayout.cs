using Ids.Classic.Db;
using Ids.Core.Model;
using Ids.Core.Series;
using Ids.Core.Time;

namespace Ids.Classic.Prices;

public sealed record HighLowStats(decimal Highest, DateOnly HighestDate, decimal Lowest, DateOnly LowestDate);

/// <summary>Data.Market is empty: the caller fills in the instrument key.</summary>
public sealed record ClassicLayoutResult(
    ClassicDataRow Data,
    DateOnly DailyFrom, DateOnly DailyUpto, byte[] DaysWindow,
    DateOnly WeeklyFrom, DateOnly WeeklyUpto, byte[] WeeksWindow,
    DateOnly MonthlyFrom, DateOnly MonthlyUpto, byte[] MonthsWindow,
    DateOnly Updated, HighLowStats Stats);

/// <summary>
/// Lays a weekday price series out the way IdsWinV2 stores it (see docs/spikes/S1-classic-format.md):
/// a contiguous main block in &lt;CC&gt;_DATA from <c>Started</c> (daily: one slot per weekday; weekly: per Monday
/// from the Started week; monthly: per month from the Started month) and a 30-slot window in History.DB that
/// holds the last <see cref="WindowKeep"/> periods followed by empty slots. Missing data is a zero pair.
/// Weekly and monthly values are min(low)/max(high) of the days.
/// </summary>
public static class ClassicLayout
{
    public const int WindowSlots = 30;
    public const int WindowKeep = 10;

    /// <param name="keptWeeks">Weekly values to store as they are instead of computing them from the days
    /// (keyed by Monday): IDS's own, for the weeks before the downloaded prices.</param>
    /// <param name="keptMonths">The same for months (keyed by <see cref="LondonCalendar.MonthKey"/>).</param>
    public static ClassicLayoutResult Build(DateOnly started, IReadOnlyList<HighLow> weekdaySeries,
        IReadOnlyList<HighLow>? keptWeeks = null, IReadOnlyList<HighLow>? keptMonths = null)
    {
        if (weekdaySeries.Count == 0) throw new ArgumentException("empty series", nameof(weekdaySeries));
        var series = weekdaySeries.Where(x => x.Date >= started).OrderBy(x => x.Date).ToList();
        var last = series[^1].Date;

        var (dMain, dFrom, dUpto, dWin) = Lay(Keys(FirstWeekday(started), last, NextWeekday), series, AddWeekdays);
        var weeks = Keep(SeriesMath.Weekly(series), keptWeeks);
        var (wMain, wFrom, wUpto, wWin) = Lay(Keys(LondonCalendar.MondayOf(started), weeks[^1].Date, NextWeek),
            weeks, (d, n) => d.AddDays(7 * n));
        var months = Keep(SeriesMath.Monthly(series), keptMonths);
        var (mMain, mFrom, mUpto, mWin) = Lay(Keys(LondonCalendar.MonthKey(started), months[^1].Date, NextMonth),
            months, AddMonths);

        var hi = series.MaxBy(x => x.High)!;   // first occurrence
        var lo = series.MinBy(x => x.Low)!;
        return new ClassicLayoutResult(new ClassicDataRow("", dMain, wMain, mMain),
            dFrom, dUpto, dWin, wFrom, wUpto, wWin, mFrom, mUpto, mWin,
            last, new HighLowStats(hi.High, hi.Date, lo.Low, lo.Date));
    }

    /// <summary>The stored daily series: main-block slots before the window, then the window; zero pairs skipped.</summary>
    public static List<HighLow> ReadSeries(ClassicDataRow data, ClassicHistoryRow history) =>
        Read(data.Days, FirstWeekday(history.Started), FirstWeekday(history.DailyFrom), history.Days, NextWeekday);

    /// <summary>The stored weekly values, keyed by Monday, read like <see cref="ReadSeries"/>.</summary>
    public static List<HighLow> ReadWeeks(ClassicDataRow data, ClassicHistoryRow history) =>
        Read(data.Weeks, LondonCalendar.MondayOf(history.Started), history.WeeklyFrom, history.Weeks, NextWeek);

    /// <summary>The stored monthly values, keyed by <see cref="LondonCalendar.MonthKey"/>, read like <see cref="ReadSeries"/>.</summary>
    public static List<HighLow> ReadMonths(ClassicDataRow data, ClassicHistoryRow history) =>
        Read(data.Months, LondonCalendar.MonthKey(history.Started), history.MonthlyFrom, history.Months, NextMonth);

    private static List<HighLow> Read(byte[] main, DateOnly first, DateOnly from, byte[] window, Func<DateOnly, DateOnly> next)
    {
        var result = new List<HighLow>();
        var key = first;
        foreach (var p in PriceBlob.Decode(main))
        {
            if (key >= from) break;
            Add(result, key, p);
            key = next(key);
        }
        key = from;
        foreach (var p in PriceBlob.Decode(window))
        {
            Add(result, key, p);
            key = next(key);
        }
        return result;
    }

    private static void Add(List<HighLow> list, DateOnly d, (int Low, int High) p)
    {
        if (p != (0, 0)) list.Add(new HighLow(d, PriceBlob.FromRaw(p.Low), PriceBlob.FromRaw(p.High)));
    }

    private static List<HighLow> Keep(List<HighLow> computed, IReadOnlyList<HighLow>? kept)
    {
        if (kept is null || kept.Count == 0) return computed;
        var byKey = computed.ToDictionary(p => p.Date);
        foreach (var p in kept) byKey[p.Date] = p;
        return byKey.Values.OrderBy(p => p.Date).ToList();
    }

    private static List<DateOnly> Keys(DateOnly first, DateOnly last, Func<DateOnly, DateOnly> next)
    {
        var keys = new List<DateOnly>();
        for (var k = first; k <= last; k = next(k)) keys.Add(k);
        return keys;
    }

    private static (byte[] Main, DateOnly From, DateOnly Upto, byte[] Window) Lay(
        List<DateOnly> keys, IReadOnlyList<HighLow> values, Func<DateOnly, int, DateOnly> step)
    {
        var byKey = values.ToDictionary(v => v.Date);
        (int, int) Pair(DateOnly k) => byKey.TryGetValue(k, out var v) ? (PriceBlob.ToRaw(v.Low), PriceBlob.ToRaw(v.High)) : (0, 0);

        int windowStart = Math.Max(0, keys.Count - WindowKeep);
        var from = keys[windowStart];
        var main = PriceBlob.Encode(keys.Take(windowStart).Select(Pair).ToList());
        var window = PriceBlob.Encode(Enumerable.Range(0, WindowSlots).Select(i => Pair(step(from, i))).ToList());
        return (main, from, step(from, WindowSlots - 1), window);
    }

    private static DateOnly FirstWeekday(DateOnly d) => LondonCalendar.IsWeekday(d) ? d : NextWeekday(d);

    private static DateOnly NextWeekday(DateOnly d)
    {
        do d = d.AddDays(1); while (!LondonCalendar.IsWeekday(d));
        return d;
    }

    private static DateOnly AddWeekdays(DateOnly d, int n)
    {
        for (int i = 0; i < n; i++) d = NextWeekday(d);
        return d;
    }

    private static DateOnly NextWeek(DateOnly monday) => monday.AddDays(7);

    private static DateOnly NextMonth(DateOnly monthKey) => AddMonths(monthKey, 1);

    private static DateOnly AddMonths(DateOnly monthKey, int n) =>
        LondonCalendar.MonthKey(new DateOnly(monthKey.Year, monthKey.Month, 1).AddMonths(n));
}
