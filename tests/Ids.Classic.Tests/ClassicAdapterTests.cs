using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ids.Classic.Tests;

public sealed class ClassicAdapterTests
{
    private static readonly DateOnly Started = new(2003, 1, 1), OldLast = new(2003, 10, 3), StoreFirst = new(2003, 9, 1);

    private readonly FakeClassicDatabase _db = new();
    private readonly List<(string Symbol, string Key)> _registered = new();

    private ClassicAdapter Adapter() => new(_db, NullLogger.Instance, (s, k) => _registered.Add((s, k)));

    private static List<HighLow> Weekdays(DateOnly from, DateOnly to, decimal low, decimal high) =>
        LondonCalendar.Weekdays(from, to).Select(d => new HighLow(d, low, high)).ToList();

    private static List<DailyBar> Bars(DateOnly from, DateOnly to, decimal low, decimal high) =>
        LondonCalendar.Weekdays(from, to).Select(d => new DailyBar(d, null, high, low, null, null)).ToList();

    /// <summary>Barclays-like prices that change every day (mid around 467).</summary>
    private static decimal Low(DateOnly d) => 460m + d.DayNumber % 7;

    private static List<HighLow> Old(DateOnly from, DateOnly to) =>
        LondonCalendar.Weekdays(from, to).Select(d => new HighLow(d, Low(d), Low(d) + 10)).ToList();

    private static List<DailyBar> Store(DateOnly from, DateOnly to, decimal ratio) =>
        LondonCalendar.Weekdays(from, to).Select(d => new DailyBar(d, null, (Low(d) + 10) * ratio, Low(d) * ratio, null, null)).ToList();

    private static decimal Mid(HighLow p) => (p.Low + p.High) / 2;

    private static Instrument Linked(string key = "LO,0001") =>
        new("BARC.L", "Barclays", "Stock", "GBp", key, StoreFirst, true);

    private void AddBarclays() => _db.AddOriginal("LO,0001", "Barclays Bank PLC (TO)", Started, Old(Started, OldLast));

    private List<HighLow> Series(string key) => ClassicLayout.ReadSeries(_db.GetData(key)!, _db.GetHistory(key)!);

    [Fact]
    public void Linked_update_joins_scaled_old_history_with_store()
    {
        AddBarclays();
        var aug29 = new DateOnly(2003, 8, 29);
        var store = Store(StoreFirst, new DateOnly(2003, 12, 31), 0.92m);

        Adapter().Apply(Linked(), store);

        var s = Series("LO,0001");
        Assert.Equal(LondonCalendar.Weekdays(Started, new DateOnly(2003, 12, 31)), s.Select(p => p.Date));   // contiguous
        Assert.Equal(Math.Round((Low(aug29) + 5) * 0.92m, 4), Mid(s.Single(p => p.Date == aug29)));        // old day, scaled
        Assert.Equal(new HighLow(new DateOnly(2003, 12, 31), store[^1].Low, store[^1].High), s[^1]);     // store day, as is
        Assert.Equal(new DateOnly(2003, 12, 31), _db.GetHistory("LO,0001")!.Updated);
        Assert.Equal("Barclays Bank PLC (TO)", _db.GetHistory("LO,0001")!.Title);
    }

    [Fact]
    public void Join_ratio_within_half_a_percent_leaves_the_original_prices_alone()
    {
        // Yahoo's 2003 prices a little off IDS's: rescaling 20 years by that noise would move saved analyses.
        AddBarclays();
        var aug29 = new DateOnly(2003, 8, 29);

        Adapter().Apply(Linked(), Store(StoreFirst, new DateOnly(2003, 12, 31), 0.996m));

        Assert.Equal(Low(aug29) + 5, Mid(Series("LO,0001").Single(p => p.Date == aug29)));
    }

    [Fact]
    public void Weekly_and_monthly_prices_before_the_download_stay_as_ids_had_them()
    {
        // Travis Perkins, 1995-97: IDS's weekly and monthly lows sit a little above its daily ones, and saved
        // analyses are drawn on them. Weeks and months that end before the download are kept (scaled with the days).
        var march3 = new DateOnly(2003, 3, 3);
        var march = LondonCalendar.MonthKey(march3);
        var r = ClassicLayout.Build(Started, Old(Started, OldLast), [new HighLow(march3, 470m, 480m)], [new HighLow(march, 465m, 485m)]);
        _db.History["LO,0001"] = ClassicRowFactory.NewHistory("LO,0001", 1, "Barclays Bank PLC (TO)", Started, r);
        _db.Data["LO,0001"] = r.Data with { Market = "LO,0001" };
        var store = Store(StoreFirst, new DateOnly(2003, 12, 31), 0.92m);

        Adapter().Apply(Linked(), store);

        var (h, d) = (_db.GetHistory("LO,0001")!, _db.GetData("LO,0001")!);
        var weeks = ClassicLayout.ReadWeeks(d, h).ToDictionary(p => p.Date);
        var months = ClassicLayout.ReadMonths(d, h).ToDictionary(p => p.Date);
        Assert.Equal(new HighLow(march3, 432.4m, 441.6m), weeks[march3]);
        Assert.Equal(new HighLow(march, 427.8m, 446.2m), months[march]);
        // the week and month the download starts in are made from the days
        var firstWeek = store.Where(b => b.Date < StoreFirst.AddDays(7)).ToList();
        Assert.Equal(new HighLow(StoreFirst, firstWeek.Min(b => b.Low), firstWeek.Max(b => b.High)), weeks[StoreFirst]);
        Assert.Equal(new DateOnly(2003, 12, 29), weeks.Keys.Max());
    }

    [Fact]
    public void Second_apply_is_idempotent()
    {
        AddBarclays();
        var store = Store(StoreFirst, new DateOnly(2003, 12, 31), 0.92m);
        Adapter().Apply(Linked(), store);
        var first = Series("LO,0001");

        Adapter().Apply(Linked(), store);

        Assert.Equal(1, _db.Updates);   // nothing changed, nothing written
        Assert.Equal(first, Series("LO,0001"));
    }

    [Fact]
    public void Daily_apply_extends_without_rescaling_again()
    {
        AddBarclays();
        var aug29 = new DateOnly(2003, 8, 29);
        var store = Store(StoreFirst, new DateOnly(2003, 12, 31), 0.92m);
        Adapter().Apply(Linked(), store);
        store.Add(new DailyBar(new DateOnly(2004, 1, 2), null, 440m, 430m, null, null));

        Adapter().Apply(Linked(), store);

        var s = Series("LO,0001");
        Assert.Equal(Math.Round((Low(aug29) + 5) * 0.92m, 4), Mid(s.Single(p => p.Date == aug29)));
        Assert.Equal(new HighLow(new DateOnly(2004, 1, 2), 430m, 440m), s[^1]);
    }

    [Fact]
    public void Resync_after_a_split_rescales_the_part_before_the_store()
    {
        AddBarclays();
        var aug29 = new DateOnly(2003, 8, 29);
        Adapter().Apply(Linked(), Store(StoreFirst, new DateOnly(2003, 12, 31), 0.92m));

        // 2-for-1 split: the store's whole history is halved
        Adapter().Apply(Linked(), Store(StoreFirst, new DateOnly(2004, 1, 2), 0.46m));

        Assert.Equal(Math.Round((Low(aug29) + 5) * 0.46m, 3), Math.Round(Mid(Series("LO,0001").Single(x => x.Date == aug29)), 3));
    }

    [Fact]
    public void Inconsistent_overlap_is_never_written()
    {
        AddBarclays();
        var store = Store(StoreFirst, new DateOnly(2003, 12, 31), 1m);
        for (int i = 0; i < store.Count; i += 2) store[i] = store[i] with { Low = 300m, High = 330m };   // a different price path

        var e = Assert.Throws<InvalidOperationException>(() => Adapter().Apply(Linked(), store));

        Assert.Contains("LO,0001", e.Message);
        Assert.Equal(0, _db.Updates);
    }

    [Fact]
    public void New_instrument_gets_unique_key_and_all_rows()
    {
        AddBarclays();
        _db.ItemList["LO,0002"] = "TAKEN IN ITEMLIST ONLY";
        _db.Symbols.Add(new ClassicSymbolRow("LO,0003", null, "OLD.L", null));
        var rr = new Instrument("RR.L", "Rolls-Royce Holdings", "Stock", "GBp", null, new DateOnly(2025, 12, 4), true);

        Adapter().Apply(rr, Bars(new DateOnly(2025, 12, 4), new DateOnly(2026, 12, 4), 990m, 1010m));

        var (symbol, key) = Assert.Single(_registered);
        Assert.Equal(("RR.L", "LO,0004"), (symbol, key));
        var h = _db.GetHistory(key)!;
        Assert.Equal(("Rolls-Royce Holdings", new DateOnly(2025, 12, 4), new DateOnly(2026, 12, 4), 10.0), (h.Title, h.Started, h.Updated, h.Factor));
        Assert.Equal(2.0, h.Slot);
        Assert.Equal(new ClassicCategoryRow(key, 10, 1, 1, 0, 0, 0, 1), _db.GetCategory(key));
        Assert.Equal("ROLLS-ROYCE HOLDINGS", _db.ItemList[key]);
        Assert.Contains(new ClassicSymbolRow(key, null, "RR.L", null), _db.Symbols);
        Assert.Equal(LondonCalendar.Weekdays(new DateOnly(2025, 12, 4), new DateOnly(2026, 12, 4)), Series(key).Select(p => p.Date));
    }

    [Theory]
    [InlineData("ETF", "GBp", 14, 1)]
    [InlineData("ETF", "USD", 14, 2)]
    [InlineData("Index", "GBP", 20, 1)]
    public void New_instrument_category_and_currency(string kind, string currency, short category, short currencyCode)
    {
        var i = new Instrument("X.L", "Some fund", kind, currency, null, new DateOnly(2025, 12, 4), true);
        Adapter().Apply(i, Bars(new DateOnly(2025, 12, 4), new DateOnly(2026, 1, 30), 10m, 11m));
        var c = _db.Categories.Values.Single();
        Assert.Equal((category, currencyCode), (c.Category, c.Currency));
    }

    [Fact]
    public void Instrument_registered_earlier_is_found_again_when_the_store_lost_its_key()
    {
        var rr = new Instrument("RR.L", "Rolls-Royce Holdings", "Stock", "GBp", null, new DateOnly(2025, 12, 4), true);
        var bars = Bars(new DateOnly(2025, 12, 4), new DateOnly(2026, 12, 4), 990m, 1010m);
        Adapter().Apply(rr, bars);
        bars.Add(new DailyBar(new DateOnly(2026, 12, 7), null, 1020m, 1000m, null, null));

        Adapter().Apply(rr, bars);   // IdsKey still null: the callback's store write was lost

        Assert.Equal(1, _db.Inserts);
        Assert.Equal(2, _registered.Count);
        Assert.Equal(_registered[0].Key, _registered[1].Key);
        Assert.Equal(new DateOnly(2026, 12, 7), _db.GetHistory(_registered[0].Key)!.Updated);
    }

    [Fact]
    public void An_original_instrument_with_the_same_reuters_symbol_is_not_adopted()
    {
        var twStarted = new DateOnly(2000, 1, 3);
        _db.AddOriginal("LO,1072", "Thames Water Plc (To) *", twStarted, Weekdays(twStarted, new DateOnly(2001, 6, 1), 500m, 510m));
        _db.Symbols.Add(new ClassicSymbolRow("LO,1072", null, "TW.L", null));
        var tw = new Instrument("TW.L", "Taylor Wimpey", "Stock", "GBp", null, new DateOnly(2025, 12, 4), true);

        Adapter().Apply(tw, Bars(new DateOnly(2025, 12, 4), new DateOnly(2026, 12, 4), 100m, 110m));

        Assert.NotEqual("LO,1072", Assert.Single(_registered).Key);
        Assert.Equal(new DateOnly(2001, 6, 1), _db.GetHistory("LO,1072")!.Updated);
    }

    [Fact]
    public void Unknown_ids_key_is_an_error()
    {
        Assert.Throws<InvalidOperationException>(() => Adapter().Apply(Linked("LO,9998"), Bars(StoreFirst, OldLast, 1m, 2m)));
    }
}
