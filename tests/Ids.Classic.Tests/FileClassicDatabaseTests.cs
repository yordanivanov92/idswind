using Ids.Classic.Db;

namespace Ids.Classic.Tests;

public class FileClassicDatabaseTests
{
    private static FileClassicDatabase Open()
    {
        TestData.RequireData();
        return new FileClassicDatabase(TestData.Root);
    }

    [Fact]
    public void Reads_Barclays_history()
    {
        using var db = Open();
        var h = db.GetHistory("LO,0001")!;
        Assert.Equal(("Barclays Bank PLC (TO)", 526.0, 100.0), (h.Title, h.Slot, h.Factor));
        Assert.Equal((new DateOnly(1980, 1, 1), new DateOnly(2003, 10, 3)), (h.Started, h.Updated));
        Assert.Equal((new DateOnly(2003, 9, 12), new DateOnly(2003, 10, 23)), (h.DailyFrom, h.DailyUpto));
        Assert.Equal(("Yes", "Yes", "Yes", "No"), (h.Active, h.Lows, h.Highs, h.Closes));
        Assert.Equal(240, h.Days.Length);
        Assert.Null(db.GetHistory("ZZ,9999"));
    }

    [Fact]
    public void Reads_FTSE_data()
    {
        using var db = Open();
        var d = db.GetData("MS,0002")!;
        Assert.Equal(43232, d.Days.Length);
        Assert.Equal(8616, d.Weeks.Length);
        Assert.Equal(2156, d.Months.Length);
        Assert.Null(db.GetData("MS,9999"));
    }

    [Fact]
    public void Lists_all_history_rows()
    {
        using var db = Open();
        var all = db.AllHistory();
        Assert.Equal(1858, all.Count);
        // History's primary key is (Market, Slot): six old commodity/US instruments appear twice
        Assert.Equal(1852, all.Select(h => h.Market).Distinct().Count());
        Assert.Equal(all.Count, all.Select(h => (h.Market, h.Slot)).Distinct().Count());
    }

    [Fact]
    public void Reads_symbols_and_categories_and_itemlist_keys()
    {
        using var db = Open();
        var symbols = db.AllSymbols();
        Assert.Equal(5523, symbols.Count);
        Assert.Contains(new ClassicSymbolRow("LO,0001", "GB;BARC", "BARC.L", null), symbols);
        Assert.Equal(new ClassicCategoryRow("LO,0001", 10, 1, 35, 11, 600, 0, 1), db.GetCategory("LO,0001"));
        Assert.Contains("LO,0001", db.AllItemListKeys());
        Assert.Equal(30292, db.AllItemListKeys().Count);
    }

    [Fact]
    public void Writes_are_not_supported()
    {
        using var db = Open();
        var h = db.GetHistory("MS,0002")!;
        Assert.Throws<NotSupportedException>(() => db.UpdatePrices(h, db.GetData("MS,0002")!));
    }
}
