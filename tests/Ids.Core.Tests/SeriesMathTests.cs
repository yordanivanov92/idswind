using Ids.Core.Model;
using Ids.Core.Series;

namespace Ids.Core.Tests;

public class SeriesMathTests
{
    private static DailyBar Bar(int y, int m, int d, decimal low, decimal high) =>
        new(new DateOnly(y, m, d), null, high, low, null, null);

    [Fact]
    public void Fill_repeats_previous_day_over_holidays()
    {
        var bars = new[] { Bar(2002, 12, 24, 3923, 3958), Bar(2002, 12, 27, 3822, 3944) };
        var s = SeriesMath.FillWeekdays(bars, new DateOnly(2002, 12, 24), new DateOnly(2002, 12, 30));
        Assert.Equal(new[]
        {
            new HighLow(new(2002, 12, 24), 3923, 3958),
            new HighLow(new(2002, 12, 25), 3923, 3958),
            new HighLow(new(2002, 12, 26), 3923, 3958),
            new HighLow(new(2002, 12, 27), 3822, 3944),
            new HighLow(new(2002, 12, 30), 3822, 3944),
        }, s);
    }

    [Fact]
    public void Fill_before_first_bar_uses_first_bar()
    {
        var s = SeriesMath.FillWeekdays(new[] { Bar(2026, 12, 3, 10, 12) }, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 3));
        Assert.All(s, x => Assert.Equal((10m, 12m), (x.Low, x.High)));
        Assert.Equal(3, s.Count);
    }

    [Fact]
    public void Fill_ignores_weekend_bars_and_bars_outside_range()
    {
        var bars = new[] { Bar(2026, 11, 27, 1, 2), Bar(2026, 11, 28, 50, 60), Bar(2026, 11, 30, 3, 4), Bar(2026, 12, 9, 7, 8) };
        var s = SeriesMath.FillWeekdays(bars, new DateOnly(2026, 11, 27), new DateOnly(2026, 12, 1));
        Assert.Equal(new[] { (1m, 2m), (3m, 4m), (3m, 4m) }, s.Select(x => (x.Low, x.High)));
    }

    [Fact]
    public void Weekly_and_monthly_take_min_low_max_high()
    {
        // Wed 2026-11-25 .. Fri 2026-12-04: weeks of 23 Nov and 30 Nov; months Nov and Dec
        var days = new List<HighLow>();
        decimal v = 100;
        foreach (var d in new[] { 25, 26, 27 }) days.Add(new(new(2026, 11, d), v - d, v + d));
        foreach (var d in new[] { 30 }) days.Add(new(new(2026, 11, d), 50, 60));
        foreach (var d in new[] { 1, 2, 3, 4 }) days.Add(new(new(2026, 12, d), 70 + d, 200 - d));

        Assert.Equal(new[]
        {
            new HighLow(new(2026, 11, 23), 73, 127),
            new HighLow(new(2026, 11, 30), 50, 199),
        }, SeriesMath.Weekly(days));
        Assert.Equal(new[]
        {
            new HighLow(new(2026, 11, 2), 50, 127),
            new HighLow(new(2026, 12, 1), 71, 199),
        }, SeriesMath.Monthly(days));
    }

    [Fact]
    public void Overlap_ratio_for_adjusted_stock()
    {
        var dates = Enumerable.Range(0, 10).Select(i => new DateOnly(2003, 9, 22).AddDays(i)).ToList();
        var old = dates.Select(d => new HighLow(d, 455, 465)).ToList();          // mid 460
        var yahoo = dates.Select(d => new HighLow(d, 418.2m, 428.2m)).ToList();  // mid 423.2
        var r = SeriesMath.OverlapRatio(old, yahoo);
        Assert.Equal(0.92m, Math.Round(r.Ratio, 6));
        Assert.True(r.Consistent);
        Assert.Equal(10, r.Days);

        // one stray Yahoo bar in ten is tolerated (75% rule) ...
        yahoo[4] = new HighLow(dates[4], 418.2m * 1.05m, 428.2m * 1.05m);
        Assert.True(SeriesMath.OverlapRatio(old, yahoo).Consistent);
        // ... three are not: a different price path
        yahoo[5] = new HighLow(dates[5], 418.2m * 0.95m, 428.2m * 0.95m);
        yahoo[6] = new HighLow(dates[6], 418.2m * 1.04m, 428.2m * 1.04m);
        Assert.False(SeriesMath.OverlapRatio(old, yahoo).Consistent);
    }

    [Fact]
    public void Overlap_ratio_needs_five_common_days()
    {
        var dates = Enumerable.Range(0, 4).Select(i => new DateOnly(2003, 9, 22).AddDays(i)).ToList();
        var r = SeriesMath.OverlapRatio(dates.Select(d => new HighLow(d, 1, 1)).ToList(),
                                        dates.Select(d => new HighLow(d, 1, 1)).ToList());
        Assert.Equal(4, r.Days);
        Assert.False(r.Consistent);
    }

    [Fact]
    public void Scale_multiplies_low_and_high()
    {
        var s = SeriesMath.Scale(new[] { new HighLow(new(2003, 1, 1), 100, 200) }, 0.5m);
        Assert.Equal(new HighLow(new(2003, 1, 1), 50, 100), s.Single());
    }
}
