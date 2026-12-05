using Ids.Classic.Bde;
using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Mapping;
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
            case "churn" when a.Length == 5: return Churn(a[2], int.Parse(a[3]), a[4]);
            default:
                Console.Error.WriteLine("""
                    usage: IdsTool bde-smoke update <idsRoot> <market> <yahoo.json>
                           IdsTool bde-smoke insert <idsRoot> <yahooSymbol> <title> <yahoo.json>
                           IdsTool bde-smoke verify <idsRoot> <market> <slot> [<market> <slot> ...]
                           IdsTool bde-smoke churn <idsRoot> <rounds> <mapping.csv>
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

    /// <summary>
    /// Bench check of the table files' growth under nightly rewrites: round 1 extends every linked instrument
    /// (the mapping's links) to <c>rounds</c> weekdays before today, like the first write after the backfill;
    /// each later round adds one weekday, like a nightly update. Prints the .MB sizes and the time per round.
    /// The added days repeat the last price: only the sizes matter.
    /// </summary>
    private static int Churn(string root, int rounds, string mappingPath)
    {
        using var db = new BdeClassicDatabase(root);
        var keys = MappingFile.Load(mappingPath).Values.Where(e => e.IsLink).Select(e => e.IdsKey!).Distinct()
            .Where(k => db.GetHistory(k) is not null && db.GetData(k) is not null).ToList();
        var end = LondonCalendar.PreviousWeekday(DateOnly.FromDateTime(DateTime.Today));
        for (int i = 1; i < rounds; i++) end = LondonCalendar.PreviousWeekday(end);
        Console.WriteLine($"{keys.Count} instruments");
        Sizes(root, "before", TimeSpan.Zero);
        for (int round = 1; round <= rounds; round++, end = LondonCalendar.Weekdays(end.AddDays(1), end.AddDays(7)).First())
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var key in keys)
            {
                var h = db.GetHistory(key)!;
                var series = ClassicLayout.ReadSeries(db.GetData(key)!, h);
                var last = series[^1];
                series.AddRange(LondonCalendar.Weekdays(last.Date.AddDays(1), end).Select(d => last with { Date = d }));
                var r = ClassicLayout.Build(h.Started, series);
                db.UpdatePrices(ClassicRowFactory.WithLayout(h, r), r.Data with { Market = key });
            }
            Sizes(root, $"round {round} (to {end:yyyy-MM-dd})", clock.Elapsed);
        }
        return 0;
    }

    private static void Sizes(string root, string label, TimeSpan took)
    {
        long Size(string table) => new FileInfo(ClassicPaths.Shared(root, table)).Length;
        Console.WriteLine($"{label}: LO_DATA.MB {Size("LO_DATA.MB"):N0}, MS_DATA.MB {Size("MS_DATA.MB"):N0}, " +
            $"IT_DATA.MB {Size("IT_DATA.MB"):N0}, History.MB {Size("History.MB"):N0} bytes ({took.TotalSeconds:0.0} s)");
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
