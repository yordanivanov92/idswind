using Ids.Classic.Bde;
using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Series;
using Ids.Core.Time;

namespace IdsTool;

/// <summary>Spike S2 smoke test: write through BDE, then re-read through BDE by primary key.</summary>
internal static class BdeSmoke
{
    public static async Task<int> Run(string[] a)
    {
        switch (a.ElementAtOrDefault(1))
        {
            case "update" when a.Length == 5: return await Update(a[2], a[3], a[4]);
            case "insert" when a.Length == 6: return await Insert(a[2], a[3], a[4], a[5]);
            case "verify" when a.Length >= 5 && a.Length % 2 == 1: return Verify(a[2], a[3..]);
            default:
                Console.Error.WriteLine("""
                    usage: IdsTool bde-smoke update <idsRoot> <market> <yahoo.json>
                           IdsTool bde-smoke insert <idsRoot> <yahooSymbol> <title> <yahoo.json>
                           IdsTool bde-smoke verify <idsRoot> <market> <slot> [<market> <slot> ...]
                    """);
                return 2;
        }
    }

    private static async Task<IReadOnlyList<DailyBar>> Bars(string json, string symbol, DateOnly from) =>
        (await new YahooProvider(new HttpClient(new FileHttpHandler(json)), TimeProvider.System, TimeSpan.Zero)
            .GetDailyAsync(symbol, from, DateOnly.FromDateTime(DateTime.Today), CancellationToken.None)).Bars;

    private static async Task<int> Update(string root, string market, string json)
    {
        using var db = new BdeClassicDatabase(root);
        var h = db.GetHistory(market) ?? throw new InvalidOperationException($"{market} not found");
        var d = db.GetData(market)!;
        var old = ClassicLayout.ReadSeries(d, h);
        var bars = await Bars(json, market, old[^1].Date.AddDays(1));
        var added = SeriesMath.FillWeekdays(bars, LondonCalendar.Weekdays(old[^1].Date.AddDays(1), bars[^1].Date).First(), bars[^1].Date);
        var r = ClassicLayout.Build(h.Started, old.Concat(added).ToList());
        db.UpdatePrices(ClassicRowFactory.WithLayout(h, r), r.Data with { Market = market });
        Console.WriteLine($"updated {market}: {old.Count} + {added.Count} days, now to {r.Updated}");
        return 0;
    }

    private static async Task<int> Insert(string root, string symbol, string title, string json)
    {
        using var db = new BdeClassicDatabase(root);
        var bars = await Bars(json, symbol, new DateOnly(1900, 1, 1));
        var started = bars[0].Date;
        var series = SeriesMath.FillWeekdays(bars, started, bars[^1].Date);
        var r = ClassicLayout.Build(started, series);
        var key = ClassicRowFactory.NextKey("LO", ClassicRowFactory.KeysInUse(db, "LO"));
        var slot = ClassicRowFactory.NextSlot(db);
        var h = ClassicRowFactory.NewHistory(key, slot, title, started, r);
        db.InsertInstrument(h, r.Data with { Market = key }, new ClassicCategoryRow(key, 10, 1, 1, 0, 0, 0, 1),
            title.ToUpperInvariant(), new ClassicSymbolRow(key, null, symbol, null));
        Console.WriteLine($"inserted {symbol} as {key} slot {slot}: {series.Count} days {started}..{r.Updated}");
        return 0;
    }

    private static int Verify(string root, string[] pairs)
    {
        using var db = new BdeClassicDatabase(root);
        int failures = 0;
        for (int i = 0; i < pairs.Length; i += 2)
        {
            var market = pairs[i];
            var slot = double.Parse(pairs[i + 1], System.Globalization.CultureInfo.InvariantCulture);
            var back = db.ReadBack(market, slot);
            if (back is null) { Console.WriteLine($"MISSING {market}/{slot}"); failures++; continue; }
            Console.WriteLine($"found {market}/{slot}: updated {back.Value.Updated}, main {back.Value.DaysBytes} bytes, window {back.Value.WindowBytes} bytes");
        }
        return failures == 0 ? 0 : 1;
    }
}
