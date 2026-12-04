using Ids.Classic.Db;
using Ids.Classic.Paradox;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Time;

namespace Ids.Classic.Tests;

public class ClassicLayoutTests
{
    // ---- helpers ----

    private static ClassicHistoryRow History(string market, DateOnly started, ClassicLayoutResult r) =>
        new(market, 1, "Test", null, 100, "No", started, r.Updated, (double)r.Stats.Highest, (double)r.Stats.Lowest,
            r.Stats.HighestDate, r.Stats.LowestDate, "Yes", "Yes", "Yes", "No", "No", "No",
            r.DailyFrom, r.DailyUpto, r.DaysWindow, r.WeeklyFrom, r.WeeklyUpto, r.WeeksWindow,
            r.MonthlyFrom, r.MonthlyUpto, r.MonthsWindow);

    private static (ClassicDataRow Data, ClassicHistoryRow History) Original(string market)
    {
        TestData.RequireData();
        var h = TestData.Row("shared/History.DB", "Market", market);
        var d = TestData.Row($"shared/{market[..2]}_DATA.DB", "Market", market);
        var hist = new ClassicHistoryRow(market, (double)h["Slot"]!, (string)h["Title"]!, (string?)h["Knight quote"],
            (double)h["Factor"]!, (string)h["Bid prices"]!, (DateOnly)h["Started"]!, (DateOnly)h["Updated"]!,
            (double)h["Highest price"]!, (double)h["Lowest price"]!, (DateOnly)h["Highest date"]!, (DateOnly)h["Lowest date"]!,
            (string)h["Active"]!, (string)h["Lows"]!, (string)h["Highs"]!, (string)h["Closes"]!, (string)h["Opens"]!,
            (string)h["Volumes"]!, (DateOnly)h["Daily from"]!, (DateOnly)h["Daily upto"]!, (byte[])h["Days"]!,
            (DateOnly)h["Weekly from"]!, (DateOnly)h["Weekly upto"]!, (byte[])h["Weeks"]!,
            (DateOnly)h["Monthly from"]!, (DateOnly)h["Monthly upto"]!, (byte[])h["Months"]!);
        return (new ClassicDataRow(market, (byte[])d["Days"]!, (byte[])d["Weeks"]!, (byte[])d["Months"]!), hist);
    }

    /// <summary>Weekly or monthly periods as stored: main block from the first key, then the window.</summary>
    private static List<(DateOnly Key, (int, int) Pair)> Periods(byte[] main, DateOnly firstKey, byte[] window, DateOnly windowFrom,
        Func<DateOnly, int, DateOnly> step)
    {
        var list = new List<(DateOnly, (int, int))>();
        var m = PriceBlob.Decode(main);
        for (int i = 0; i < m.Length && step(firstKey, i) < windowFrom; i++)
            if (m[i] != (0, 0)) list.Add((step(firstKey, i), m[i]));
        var w = PriceBlob.Decode(window);
        for (int i = 0; i < w.Length; i++)
            if (w[i] != (0, 0)) list.Add((step(windowFrom, i), w[i]));
        return list;
    }

    private static DateOnly Week(DateOnly d, int n) => d.AddDays(7 * n);
    private static DateOnly Month(DateOnly d, int n) => LondonCalendar.MonthKey(new DateOnly(d.Year, d.Month, 1).AddMonths(n));

    private static List<HighLow> Synthetic(DateOnly from, DateOnly to) =>
        LondonCalendar.Weekdays(from, to).Select((d, i) => new HighLow(d, 100 + i % 37 + 0.25m, 120 + i % 41 + 0.5m)).ToList();

    // ---- tests ----

    [Fact]
    public void Reads_FTSE_series_through_2003_10_03()
    {
        var (data, hist) = Original("MS,0002");
        var s = ClassicLayout.ReadSeries(data, hist);
        Assert.Equal(new DateOnly(1983, 1, 3), s[0].Date);
        Assert.Equal(new DateOnly(2003, 10, 3), s[^1].Date);
        Assert.Equal((4207m, 4285m), (s[^1].Low, s[^1].High));
        Assert.Equal(5404 + 11, s.Count);
        Assert.Equal(new DateOnly(2003, 9, 19), s[5404].Date); // first window slot
    }

    [Fact]
    public void Rebuilding_original_FTSE_keeps_every_old_daily_and_weekly_pair()
    {
        var (data, hist) = Original("MS,0002");
        var series = ClassicLayout.ReadSeries(data, hist);
        var r = ClassicLayout.Build(hist.Started, series);

        Assert.Equal(series, ClassicLayout.ReadSeries(r.Data, History("MS,0002", hist.Started, r)));
        var oldWeeks = Periods(data.Weeks, LondonCalendar.MondayOf(hist.Started), hist.Weeks, hist.WeeklyFrom, Week);
        var newWeeks = Periods(r.Data.Weeks, LondonCalendar.MondayOf(hist.Started), r.WeeksWindow, r.WeeklyFrom, Week);
        Assert.Equal(oldWeeks, newWeeks);
        var oldMonths = Periods(data.Months, LondonCalendar.MonthKey(hist.Started), hist.Months, hist.MonthlyFrom, Month);
        var newMonths = Periods(r.Data.Months, LondonCalendar.MonthKey(hist.Started), r.MonthsWindow, r.MonthlyFrom, Month);
        Assert.Equal(oldMonths, newMonths);
        Assert.Equal(new DateOnly(2003, 10, 3), r.Updated);
        Assert.Equal(new HighLowStats(6950.6m, new DateOnly(1999, 12, 30), 852.5m, new DateOnly(1983, 1, 3)), r.Stats);
    }

    [Fact]
    public void Build_then_read_is_identity()
    {
        var started = new DateOnly(1983, 1, 3);
        var series = Synthetic(started, new DateOnly(2026, 12, 4));
        var r = ClassicLayout.Build(started, series);
        Assert.Equal(series, ClassicLayout.ReadSeries(r.Data, History("X", started, r)));
    }

    [Fact]
    public void Build_keeps_holes_as_zero_slots()
    {
        var started = new DateOnly(2026, 1, 1);
        var series = Synthetic(started, new DateOnly(2026, 6, 30)).Where(x => x.Date.Month != 3).ToList();
        var r = ClassicLayout.Build(started, series);
        var days = PriceBlob.Decode(r.Data.Days);
        Assert.Contains((0, 0), days);
        Assert.Equal(series, ClassicLayout.ReadSeries(r.Data, History("X", started, r)));
    }

    [Fact]
    public void Window_holds_relayout_count_of_periods_then_zero_padding()
    {
        var started = new DateOnly(2025, 12, 1);
        var series = Synthetic(started, new DateOnly(2026, 12, 4));
        var r = ClassicLayout.Build(started, series);

        Assert.Equal(ClassicLayout.WindowSlots * 8, r.DaysWindow.Length);
        var days = PriceBlob.Decode(r.DaysWindow);
        Assert.All(days[..ClassicLayout.WindowKeep], p => Assert.NotEqual((0, 0), p));
        Assert.All(days[ClassicLayout.WindowKeep..], p => Assert.Equal((0, 0), p));
        Assert.Equal(new DateOnly(2026, 11, 23), r.DailyFrom);     // 10th weekday from the end
        Assert.Equal(new DateOnly(2027, 1, 1), r.DailyUpto);       // + 29 weekdays
        Assert.Equal(new DateOnly(2026, 11, 20), LondonCalendar.Weekdays(started, r.DailyFrom.AddDays(-1)).Last());
        Assert.Equal(PriceBlob.Decode(r.Data.Days).Length, LondonCalendar.Weekdays(started, new DateOnly(2026, 11, 20)).Count());

        Assert.Equal(new DateOnly(2026, 9, 28), r.WeeklyFrom);     // weeks: last 10 Mondays
        Assert.Equal(new DateOnly(2027, 4, 19), r.WeeklyUpto);
        Assert.Equal(new DateOnly(2026, 3, 2), r.MonthlyFrom);     // months: last 10 (Mar..Dec 2026)
        Assert.Equal(new DateOnly(2028, 8, 1), r.MonthlyUpto);
        Assert.Equal(10, PriceBlob.Decode(r.WeeksWindow).Count(p => p != (0, 0)));
        Assert.Equal(10, PriceBlob.Decode(r.MonthsWindow).Count(p => p != (0, 0)));
    }

    [Fact]
    public void Short_series_puts_everything_in_the_window()
    {
        var started = new DateOnly(2026, 12, 1);
        var r = ClassicLayout.Build(started, Synthetic(started, new DateOnly(2026, 12, 4)));
        Assert.Empty(r.Data.Days);
        Assert.Equal(started, r.DailyFrom);
        Assert.Equal(4, PriceBlob.Decode(r.DaysWindow).Count(p => p != (0, 0)));
        Assert.Equal(new DateOnly(2026, 11, 30), r.WeeklyFrom);
        Assert.Equal(new DateOnly(2026, 12, 1), r.MonthlyFrom);
    }

    [Fact]
    public void Stats_track_highest_and_lowest()
    {
        var started = new DateOnly(2026, 11, 2);
        var series = Synthetic(started, new DateOnly(2026, 12, 4));
        series[7] = series[7] with { High = 999.5m };
        series[12] = series[12] with { Low = 0.0001m };
        var r = ClassicLayout.Build(started, series);
        Assert.Equal(new HighLowStats(999.5m, series[7].Date, 0.0001m, series[12].Date), r.Stats);
        Assert.Equal(new DateOnly(2026, 12, 4), r.Updated);
    }

    [Fact]
    public void Weekly_and_monthly_are_min_low_max_high_of_days()
    {
        var started = new DateOnly(2026, 11, 2);
        var series = new List<HighLow>
        {
            new(new(2026, 11, 26), 10, 20), new(new(2026, 11, 27), 5, 15),
            new(new(2026, 11, 30), 30, 40), new(new(2026, 12, 1), 25, 50),
        };
        var r = ClassicLayout.Build(started, series);
        var weeks = Periods(r.Data.Weeks, LondonCalendar.MondayOf(started), r.WeeksWindow, r.WeeklyFrom, Week);
        Assert.Equal(new[] { (new DateOnly(2026, 11, 23), (50000, 200000)), (new DateOnly(2026, 11, 30), (250000, 500000)) }, weeks);
        var months = Periods(r.Data.Months, LondonCalendar.MonthKey(started), r.MonthsWindow, r.MonthlyFrom, Month);
        Assert.Equal(new[] { (new DateOnly(2026, 11, 2), (50000, 400000)), (new DateOnly(2026, 12, 1), (250000, 500000)) }, months);
    }

    [Fact]
    public void Relayout_after_three_week_gap_across_month_end_is_contiguous()
    {
        var started = new DateOnly(2026, 1, 1);
        var full = Synthetic(started, new DateOnly(2026, 12, 4));
        var first = ClassicLayout.Build(started, full.Where(x => x.Date <= new DateOnly(2026, 11, 13)).ToList());
        var before = ClassicLayout.ReadSeries(first.Data, History("X", started, first));

        var extended = before.Concat(full.Where(x => x.Date > new DateOnly(2026, 11, 13))).ToList();
        var r = ClassicLayout.Build(started, extended);
        var days = ClassicLayout.ReadSeries(r.Data, History("X", started, r));

        Assert.Equal(LondonCalendar.Weekdays(started, new DateOnly(2026, 12, 4)), days.Select(d => d.Date));
        var weeks = Periods(r.Data.Weeks, LondonCalendar.MondayOf(started), r.WeeksWindow, r.WeeklyFrom, Week).Select(w => w.Key).ToList();
        Assert.Equal(weeks.Distinct().Count(), weeks.Count);
        foreach (var k in new DateOnly[] { new(2026, 11, 16), new(2026, 11, 23), new(2026, 11, 30) }) Assert.Single(weeks, k);
        var months = Periods(r.Data.Months, LondonCalendar.MonthKey(started), r.MonthsWindow, r.MonthlyFrom, Month).Select(m => m.Key).ToList();
        Assert.Equal(12, months.Count);
        Assert.Single(months, new DateOnly(2026, 11, 2));
        Assert.Single(months, new DateOnly(2026, 12, 1));
    }
}
