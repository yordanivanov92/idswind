using System.Globalization;
using Ids.Classic.Prices;

namespace Ids.Classic.Db;

/// <summary>Builds classic rows from a layout, using the conventions found in spike S1.</summary>
public static class ClassicRowFactory
{
    public const int TitleLength = 40;

    /// <summary>Largest power of 10 (1…10000) with highest × Factor ≤ 65 535, as IDS assigned it.</summary>
    public static double FactorFor(decimal highest)
    {
        double factor = 10000;
        while (factor > 1 && highest * (decimal)factor > 65535m) factor /= 10;
        return factor;
    }

    /// <summary>Every key of a market code the classic tables already use, in any table: a registration
    /// interrupted before History was written leaves rows under its key, which must not be handed out again.</summary>
    public static IEnumerable<string> KeysInUse(IClassicDatabase db, string marketCode) =>
        db.AllHistory().Select(h => h.Market)
            .Concat(db.AllItemListKeys())
            .Concat(db.AllSymbols().Select(s => s.IdsKey))
            .Concat(db.AllDataKeys(marketCode))
            .Concat(db.AllCategoryKeys());

    /// <summary>The next "CC,nnnn" key above every key in use for that market code.</summary>
    public static string NextKey(string marketCode, IEnumerable<string> keysInUse)
    {
        int max = 0;
        foreach (var k in keysInUse)
            if (k.Length == 7 && k.StartsWith(marketCode + ",", StringComparison.Ordinal)
                && int.TryParse(k.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                max = Math.Max(max, n);
        if (max >= 9999) throw new InvalidOperationException($"no free {marketCode} key left");
        return string.Create(CultureInfo.InvariantCulture, $"{marketCode},{max + 1:D4}");
    }

    public static double NextSlot(IClassicDatabase db) => db.AllHistory().Select(h => h.Slot).DefaultIfEmpty(0).Max() + 1;

    public static ClassicHistoryRow NewHistory(string market, double slot, string title, DateOnly started, ClassicLayoutResult r) =>
        WithLayout(new ClassicHistoryRow(market, slot, title.Length > TitleLength ? title[..TitleLength] : title, null,
                FactorFor(r.Stats.Highest), "No", started, r.Updated, 0, 0, r.Updated, r.Updated,
                "Yes", "Yes", "Yes", "No", "No", "No",
                r.DailyFrom, r.DailyUpto, r.DaysWindow, r.WeeklyFrom, r.WeeklyUpto, r.WeeksWindow,
                r.MonthlyFrom, r.MonthlyUpto, r.MonthsWindow), r);

    /// <summary>The same instrument with the prices, statistics and windows of a new layout.</summary>
    public static ClassicHistoryRow WithLayout(ClassicHistoryRow h, ClassicLayoutResult r) => h with
    {
        Updated = r.Updated,
        HighestPrice = (double)r.Stats.Highest, HighestDate = r.Stats.HighestDate,
        LowestPrice = (double)r.Stats.Lowest, LowestDate = r.Stats.LowestDate,
        Active = "Yes",
        DailyFrom = r.DailyFrom, DailyUpto = r.DailyUpto, Days = r.DaysWindow,
        WeeklyFrom = r.WeeklyFrom, WeeklyUpto = r.WeeklyUpto, Weeks = r.WeeksWindow,
        MonthlyFrom = r.MonthlyFrom, MonthlyUpto = r.MonthlyUpto, Months = r.MonthsWindow,
    };
}
