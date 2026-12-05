using Ids.Core.Model;
using Ids.Core.Sync;

namespace Ids.Core.Tests;

public sealed class BadPrintsTests
{
    private static readonly DateOnly Start = new(2026, 3, 2);   // a Monday

    /// <summary>Weekday bars around 100: open 100, close 100.5, high/low ±halfRange % of 100.</summary>
    private static List<DailyBar> Calm(int count, decimal halfRange = 1m)
    {
        var bars = new List<DailyBar>();
        for (var d = Start; bars.Count < count; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                bars.Add(new DailyBar(d, 100m, 100m + halfRange, 100m - halfRange, 100.5m, 1000));
        return bars;
    }

    private static List<DailyBar> With(List<DailyBar> bars, int i, Func<DailyBar, DailyBar> change)
    {
        bars[i] = change(bars[i]);
        return bars;
    }

    [Fact]
    public void Isolated_spike_high_is_trimmed_to_the_open_close()
    {
        var bars = With(Calm(21), 10, b => b with { High = 150m });   // Barclays 23/03/2026: 507 on a 365-382 day

        var clean = BadPrints.Clean(bars, out var trims);

        Assert.Equal(100.5m, clean[10].High);
        Assert.Equal(99m, clean[10].Low);
        Assert.Equal([new BadPrints.Trim(bars[10].Date, "high", 150m, 100.5m)], trims);
        Assert.Equal(bars.Where((_, i) => i != 10), clean.Where((_, i) => i != 10));
    }

    [Fact]
    public void Isolated_spike_low_is_trimmed_to_the_open_close()
    {
        var bars = With(Calm(21), 10, b => b with { Low = 70m });

        var clean = BadPrints.Clean(bars, out var trims);

        Assert.Equal(100m, clean[10].Low);
        Assert.Equal(101m, clean[10].High);
        Assert.Equal([new BadPrints.Trim(bars[10].Date, "low", 70m, 100m)], trims);
    }

    [Fact]
    public void Wide_wick_among_wide_days_is_kept()
    {
        // A crash week (March 2020): the days around also move ~6%, so a 20% intraday low is believable.
        var bars = With(Calm(21, halfRange: 3m), 10, b => b with { Low = 80m });

        var clean = BadPrints.Clean(bars, out var trims);

        Assert.Equal(80m, clean[10].Low);
        Assert.Empty(trims);
    }

    [Fact]
    public void Wick_of_5_percent_or_less_is_kept_even_among_quiet_days()
    {
        var bars = Calm(21, halfRange: 0.25m);                    // 6 x the 0.5% range is only 3%
        bars = With(bars, 5, b => b with { High = 105.5m });     // 4.98% above the close
        bars = With(bars, 15, b => b with { High = 106.6m });    // 6.1% (iShares FTSE 100, 25/02/2026: 8.8%)

        var clean = BadPrints.Clean(bars, out var trims);

        Assert.Equal(105.5m, clean[5].High);
        Assert.Equal(100.5m, clean[15].High);
        Assert.Single(trims);
    }

    [Fact]
    public void Latest_day_is_judged_on_the_days_before_it()
    {
        var bars = With(Calm(11), 10, b => b with { High = 130m });

        var clean = BadPrints.Clean(bars, out _);

        Assert.Equal(100.5m, clean[10].High);
    }

    [Fact]
    public void Too_few_days_around_to_judge_leaves_the_bar_alone()
    {
        var bars = With(Calm(5), 4, b => b with { High = 130m });   // 4 neighbours

        var clean = BadPrints.Clean(bars, out var trims);

        Assert.Equal(130m, clean[4].High);
        Assert.Empty(trims);
    }

    [Fact]
    public void Bar_without_an_open_or_close_is_left_alone()
    {
        var bars = With(Calm(21), 10, b => b with { Open = null, High = 150m });

        var clean = BadPrints.Clean(bars, out var trims);

        Assert.Equal(150m, clean[10].High);
        Assert.Empty(trims);
    }

    [Fact]
    public void Spike_days_nearby_do_not_hide_each_other()
    {
        // The neighbours' typical range is a median, so a second bad day close by does not raise the bar.
        var bars = With(With(Calm(21), 9, b => b with { High = 140m }), 11, b => b with { High = 150m });

        var clean = BadPrints.Clean(bars, out var trims);

        Assert.Equal((100.5m, 100.5m), (clean[9].High, clean[11].High));
        Assert.Equal(2, trims.Count);
    }

    [Fact]
    public void Single_bar_is_trimmed_against_the_days_before_it()
    {
        var before = Calm(10);
        var today = new DailyBar(Start.AddDays(20), 100m, 130m, 99m, 100.5m, null);

        Assert.Equal(today with { High = 100.5m }, BadPrints.CleanBar(today, before, out var trim));
        Assert.Equal(new BadPrints.Trim(today.Date, "high", 130m, 100.5m), trim);
    }
}
