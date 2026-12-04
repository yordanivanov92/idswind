using Ids.Core.Model;
using Ids.Core.Store;

namespace Ids.Core.Tests;

public sealed class PriceStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"prices-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) File.Delete(f);
    }

    private static DailyBar Bar(int m, int d, decimal low, decimal high) =>
        new(new DateOnly(2026, m, d), low + 1, high, low, high - 1, 1000);

    [Fact]
    public void Instruments_round_trip_and_upsert_by_symbol()
    {
        using var s = new PriceStore(_path);
        var barc = new Instrument("BARC.L", "Barclays", "Stock", "GBp", "LO,0001", new DateOnly(2003, 9, 1), true);
        s.UpsertInstrument(barc);
        s.UpsertInstrument(new Instrument("ISF.L", "iShares Core FTSE 100", "ETF", "GBp", null, null, true));
        s.UpsertInstrument(barc with { Name = "Barclays PLC", Active = false });
        Assert.Equal(new[]
        {
            barc with { Name = "Barclays PLC", Active = false },
            new Instrument("ISF.L", "iShares Core FTSE 100", "ETF", "GBp", null, null, true),
        }, s.GetInstruments());
    }

    [Fact]
    public void Daily_bars_round_trip_with_exact_decimals()
    {
        using var s = new PriceStore(_path);
        var bars = new[] { Bar(12, 1, 410.45m, 416.6m), new DailyBar(new(2026, 12, 2), null, 0.0001m, 0.00005m, null, null) };
        s.UpsertDailyBars("BARC.L", bars);
        Assert.Equal(bars, s.GetDailyBars("BARC.L"));
        Assert.Empty(s.GetDailyBars("OTHER.L"));
    }

    [Fact]
    public void Upsert_overwrites_same_date()
    {
        using var s = new PriceStore(_path);
        s.UpsertDailyBars("BARC.L", new[] { Bar(12, 1, 1, 2), Bar(12, 2, 3, 4) });
        s.UpsertDailyBars("BARC.L", new[] { Bar(12, 2, 5, 6), Bar(12, 3, 7, 8) });
        Assert.Equal(new[] { Bar(12, 1, 1, 2), Bar(12, 2, 5, 6), Bar(12, 3, 7, 8) }, s.GetDailyBars("BARC.L"));
    }

    [Fact]
    public void Get_daily_bars_filters_by_range_in_date_order()
    {
        using var s = new PriceStore(_path);
        s.UpsertDailyBars("BARC.L", new[] { Bar(12, 3, 7, 8), Bar(12, 1, 1, 2), Bar(12, 2, 3, 4) });
        Assert.Equal(new[] { Bar(12, 2, 3, 4), Bar(12, 3, 7, 8) }, s.GetDailyBars("BARC.L", from: new DateOnly(2026, 12, 2)));
        Assert.Equal(new[] { Bar(12, 1, 1, 2), Bar(12, 2, 3, 4) }, s.GetDailyBars("BARC.L", to: new DateOnly(2026, 12, 2)));
        Assert.Equal(new DateOnly(2026, 12, 3), s.GetLastDailyDate("BARC.L"));
        Assert.Null(s.GetLastDailyDate("NONE.L"));
    }

    [Fact]
    public void Replace_removes_old_rows()
    {
        using var s = new PriceStore(_path);
        s.UpsertDailyBars("BARC.L", new[] { Bar(12, 1, 1, 2), Bar(12, 2, 3, 4) });
        s.UpsertDailyBars("ISF.L", new[] { Bar(12, 1, 9, 9) });
        s.ReplaceDailyBars("BARC.L", new[] { Bar(12, 2, 0.5m, 1) });
        Assert.Equal(new[] { Bar(12, 2, 0.5m, 1) }, s.GetDailyBars("BARC.L"));
        Assert.Single(s.GetDailyBars("ISF.L"));
    }

    [Fact]
    public void Splits_round_trip_without_duplicates()
    {
        using var s = new PriceStore(_path);
        var split = new SplitEvent(new DateOnly(2020, 8, 31), 4, 1);
        s.UpsertSplits("AAPL", new[] { split });
        s.UpsertSplits("AAPL", new[] { split, new SplitEvent(new DateOnly(2024, 6, 10), 10, 1) });
        Assert.Equal(new[] { split, new SplitEvent(new DateOnly(2024, 6, 10), 10, 1) }, s.GetSplits("AAPL"));
    }

    [Fact]
    public void Intraday_is_replaced_per_symbol()
    {
        using var s = new PriceStore(_path);
        var t0 = new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);
        s.ReplaceIntraday("BARC.L", new[] { new IntradayBar(t0, 1, 2, 0.5m, 1.5m), new IntradayBar(t0.AddMinutes(15), 1.5m, 2, 1, 1.75m) });
        s.ReplaceIntraday("BARC.L", new[] { new IntradayBar(t0.AddMinutes(30), 3, 4, 2, 3.5m) });
        Assert.Equal(new[] { new IntradayBar(t0.AddMinutes(30), 3, 4, 2, 3.5m) }, s.GetIntraday("BARC.L"));
    }

    [Fact]
    public void Held_days_add_list_and_clear()
    {
        using var s = new PriceStore(_path);
        s.AddHeldDay("BARC.L", new DateOnly(2026, 12, 3), "move of -99% without split");
        s.AddHeldDay("BARC.L", new DateOnly(2026, 12, 3), "move of -99% without split (again)");
        s.AddHeldDay("BARC.L", new DateOnly(2026, 12, 2), "first");
        Assert.Equal(new[] { (new DateOnly(2026, 12, 2), "first"), (new DateOnly(2026, 12, 3), "move of -99% without split (again)") },
            s.GetHeldDays("BARC.L"));
        s.ClearHeldDays("BARC.L");
        Assert.Empty(s.GetHeldDays("BARC.L"));
    }

    [Fact]
    public void Meta_round_trips_and_overwrites()
    {
        using var s = new PriceStore(_path);
        Assert.Null(s.GetMeta("daily.lastSession"));
        s.SetMeta("daily.lastSession", "2026-12-03");
        s.SetMeta("daily.lastSession", "2026-12-04");
        Assert.Equal("2026-12-04", s.GetMeta("daily.lastSession"));
    }

    [Fact]
    public void Survives_reopen()
    {
        using (var s = new PriceStore(_path))
        {
            s.UpsertInstrument(new Instrument("^FTSE", "FTSE 100 Index", "Index", "GBP", "MS,0002", new DateOnly(2003, 9, 1), true));
            s.UpsertDailyBars("^FTSE", new[] { Bar(12, 4, 10900.5m, 11021.58m) });
            s.SetMeta("classic.initialized", "2026-12-04");
        }
        using (var s = new PriceStore(_path))
        {
            Assert.Equal("MS,0002", s.GetInstruments().Single().IdsKey);
            Assert.Equal(11021.58m, s.GetDailyBars("^FTSE").Single().High);
            Assert.Equal("2026-12-04", s.GetMeta("classic.initialized"));
        }
    }
}
