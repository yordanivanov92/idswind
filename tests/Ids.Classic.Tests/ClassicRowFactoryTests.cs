using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Time;

namespace Ids.Classic.Tests;

public class ClassicRowFactoryTests
{
    [Theory]
    [InlineData("655.35", 100)] [InlineData("655.36", 10)] [InlineData("68", 100)] [InlineData("65.5", 1000)]
    [InlineData("6553", 10)] [InlineData("6554", 1)] [InlineData("11021.58", 1)] [InlineData("77400", 1)]
    [InlineData("5.1", 10000)] [InlineData("0.72", 10000)]
    public void Factor_follows_price_level(string highest, double factor) =>
        Assert.Equal(factor, ClassicRowFactory.FactorFor(decimal.Parse(highest, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Next_key_is_above_every_key_in_use()
    {
        Assert.Equal("LO,2589", ClassicRowFactory.NextKey("LO", new[] { "LO,0001", "LO,2588", "MS,9000", "LO,2544" }));
        Assert.Equal("LO,0001", ClassicRowFactory.NextKey("LO", Array.Empty<string>()));
        Assert.Throws<InvalidOperationException>(() => ClassicRowFactory.NextKey("LO", new[] { "LO,9999" }));
    }

    [Fact]
    public void Next_key_skips_keys_left_in_any_table_by_an_interrupted_registration()
    {
        var db = new FakeClassicDatabase();
        db.AddOriginal("LO,0003", "Barclays", new DateOnly(2003, 9, 1),
            [new HighLow(new DateOnly(2003, 9, 1), 400, 410)]);
        db.Data["LO,0005"] = new ClassicDataRow("LO,0005", [], [], []);   // died after the price row
        db.Categories["LO,0007"] = new ClassicCategoryRow("LO,0007", 10, 1, 1, 0, 0, 0, 1);
        db.Data["MS,0040"] = new ClassicDataRow("MS,0040", [], [], []);

        Assert.Equal("LO,0008", ClassicRowFactory.NextKey("LO", ClassicRowFactory.KeysInUse(db, "LO")));
    }

    [Fact]
    public void Next_key_on_client_data_skips_itemlist_and_symbol_keys()
    {
        TestData.RequireData();
        using var db = new FileClassicDatabase(TestData.Root);
        Assert.Equal("LO,2589", ClassicRowFactory.NextKey("LO", ClassicRowFactory.KeysInUse(db, "LO")));
        Assert.Equal(1889.0, ClassicRowFactory.NextSlot(db));
    }

    private static ClassicLayoutResult Layout(DateOnly from, DateOnly to) =>
        ClassicLayout.Build(from, LondonCalendar.Weekdays(from, to).Select((d, i) => new HighLow(d, 400 + i % 7, 410 + i % 9)).ToList());

    [Fact]
    public void New_history_row_is_complete()
    {
        var r = Layout(new DateOnly(2025, 12, 1), new DateOnly(2026, 12, 4));
        var h = ClassicRowFactory.NewHistory("LO,2589", 1889, "Rolls-Royce Holdings", new DateOnly(2025, 12, 1), r);
        Assert.Equal(("LO,2589", 1889.0, "Rolls-Royce Holdings", 100.0, "No"), (h.Market, h.Slot, h.Title, h.Factor, h.BidPrices));
        Assert.Equal(("Yes", "Yes", "Yes", "No", "No", "No"), (h.Active, h.Lows, h.Highs, h.Closes, h.Opens, h.Volumes));
        Assert.Equal((new DateOnly(2025, 12, 1), new DateOnly(2026, 12, 4)), (h.Started, h.Updated));
        Assert.Equal((418.0, 400.0), (h.HighestPrice, h.LowestPrice));
        Assert.Equal(100.0, ClassicRowFactory.FactorFor(418m));
        Assert.Equal((r.DailyFrom, r.DailyUpto, r.DaysWindow), (h.DailyFrom, h.DailyUpto, h.Days));
        Assert.Equal((r.MonthlyFrom, r.MonthlyUpto, r.MonthsWindow), (h.MonthlyFrom, h.MonthlyUpto, h.Months));
    }

    [Fact]
    public void Title_is_trimmed_to_40_characters()
    {
        var r = Layout(new DateOnly(2026, 11, 2), new DateOnly(2026, 12, 4));
        var h = ClassicRowFactory.NewHistory("LO,2589", 1, new string('x', 50), new DateOnly(2026, 11, 2), r);
        Assert.Equal(40, h.Title.Length);
    }

    [Fact]
    public void With_layout_keeps_identity_and_replaces_prices()
    {
        var r1 = Layout(new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 13));
        var old = ClassicRowFactory.NewHistory("MS,0002", 373, "FTSE 100 Index (TO)", new DateOnly(2026, 1, 1), r1) with { Factor = 1, KnightQuote = "FTSE", Active = "No" };
        var r2 = Layout(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 4));
        var h = ClassicRowFactory.WithLayout(old, r2);
        Assert.Equal(("MS,0002", 373.0, "FTSE 100 Index (TO)", "FTSE", 1.0), (h.Market, h.Slot, h.Title, h.KnightQuote, h.Factor));
        Assert.Equal(("Yes", new DateOnly(2026, 12, 4), r2.DailyFrom), (h.Active, h.Updated, h.DailyFrom));
        Assert.Same(r2.WeeksWindow, h.Weeks);
    }
}
