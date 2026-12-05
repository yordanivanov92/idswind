using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Mapping;
using Ids.Core.Time;

namespace IdsTool;

/// <summary>
/// Read-only check of the IDS data: for the instruments the service rewrites (the mapping's links, or --all),
/// IDS's weekly and monthly values against the ones its daily prices give. Writes keep IDS's own values for the
/// weeks and months before the downloaded prices (ClassicAdapter), so a difference here shows where those
/// differ from the days (on the client's data: 9 instruments in 1995-97, and some first weeks in 1978-79).
/// </summary>
internal static class RebuildCheck
{
    public static int Run(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("usage: IdsTool rebuild-check <IDS folder> [--mapping config/mapping.csv] [--all | --key <IDS key>]");
        var o = Commands.Options(args[1..], "all");   // Options skips its first item: here the IDS folder
        using var db = new FileClassicDatabase(args[1]);
        var detail = o.GetValueOrDefault("key");
        var keys = detail is not null ? [detail] : o.ContainsKey("all")
            ? db.AllHistory().Select(h => h.Market).Distinct().ToList()
            : MappingFile.Load(o.GetValueOrDefault("mapping") ?? "config/mapping.csv").Values
                .Where(e => e.IsLink).Select(e => e.IdsKey!).Distinct().ToList();

        int same = 0, differ = 0, skipped = 0;
        var totals = new Counts();
        foreach (var key in keys.Order(StringComparer.Ordinal))
        {
            var h = db.GetHistory(key);
            var d = db.GetData(key);
            if (h is null || d is null) { Console.WriteLine($"{key}: no History or data row"); skipped++; continue; }
            var series = ClassicLayout.ReadSeries(d, h);
            if (series.Count == 0) { Console.WriteLine($"{key}: no daily prices"); skipped++; continue; }
            var r = ClassicLayout.Build(h.Started, series);

            var (week0, month0) = (LondonCalendar.MondayOf(h.Started), LondonCalendar.MonthKey(h.Started));
            var weeks = Compare(Slots(d.Weeks, week0, h.WeeklyFrom, h.Weeks, NextWeek),
                Slots(r.Data.Weeks, week0, r.WeeklyFrom, r.WeeksWindow, NextWeek), detail is null ? null : "week");
            var months = Compare(Slots(d.Months, month0, h.MonthlyFrom, h.Months, NextMonth),
                Slots(r.Data.Months, month0, r.MonthlyFrom, r.MonthsWindow, NextMonth), detail is null ? null : "month");
            var windows = (h.WeeklyFrom, h.MonthlyFrom) == (r.WeeklyFrom, r.MonthlyFrom) ? "" :
                $" windows: weekly {h.WeeklyFrom}->{r.WeeklyFrom}, monthly {h.MonthlyFrom}->{r.MonthlyFrom}";
            totals.Add(weeks); totals.Add(months);
            if (weeks.Changed == 0 && months.Changed == 0 && windows == "") { same++; continue; }
            differ++;
            Console.WriteLine($"{key} {h.Title.Trim()}: weekly {weeks}; monthly {months}{windows}");
        }
        Console.WriteLine($"{keys.Count} keys: {same} rebuilt exactly, {differ} differ, {skipped} skipped");
        Console.WriteLine($"slots: {totals}");
        return 0;
    }

    private static DateOnly NextWeek(DateOnly d) => d.AddDays(7);
    private static DateOnly NextMonth(DateOnly d) => LondonCalendar.MonthKey(new DateOnly(d.Year, d.Month, 1).AddMonths(1));

    /// <summary>The non-empty slots by date: the main block's before the window starts, then the window's
    /// (how IdsWinV2 reads them, as <see cref="ClassicLayout.ReadSeries"/> does for daily).</summary>
    private static Dictionary<DateOnly, (int Low, int High)> Slots(byte[] main, DateOnly first, DateOnly from, byte[] window,
        Func<DateOnly, DateOnly> next)
    {
        var slots = new Dictionary<DateOnly, (int, int)>();
        var day = first;
        foreach (var p in PriceBlob.Decode(main))
        {
            if (day >= from) break;
            if (p != (0, 0)) slots[day] = p;
            day = next(day);
        }
        day = from;
        foreach (var p in PriceBlob.Decode(window))
        {
            if (p != (0, 0)) slots[day] = p;
            day = next(day);
        }
        return slots;
    }

    /// <param name="print">"week" or "month": print each difference (low/high in IDS and in the rebuild).</param>
    private static Counts Compare(Dictionary<DateOnly, (int Low, int High)> ids, Dictionary<DateOnly, (int Low, int High)> rebuilt,
        string? print)
    {
        var c = new Counts();
        foreach (var date in ids.Keys.Union(rebuilt.Keys).Order())
        {
            var inIds = ids.TryGetValue(date, out var a);
            var inRebuild = rebuilt.TryGetValue(date, out var b);
            if (inIds && inRebuild && a == b) c.Same++;
            else if (!inRebuild) { c.Lost++; c.LostDates.Add(date); }
            else if (!inIds) c.Filled++;
            else c.Different++;
            if (print is not null && !(inIds && inRebuild && a == b))
                Console.WriteLine($"  {print} {date:yyyy-MM-dd}: IDS {Pair(inIds, a)}, rebuilt {Pair(inRebuild, b)}");
        }
        return c;
    }

    private static string Pair(bool present, (int Low, int High) p) =>
        present ? $"{PriceBlob.FromRaw(p.Low)}-{PriceBlob.FromRaw(p.High)}" : "none";

    private sealed class Counts
    {
        public int Same, Lost, Filled, Different;
        public readonly List<DateOnly> LostDates = [];
        public int Changed => Lost + Filled + Different;
        public void Add(Counts o)
        {
            Same += o.Same; Lost += o.Lost; Filled += o.Filled; Different += o.Different;
            LostDates.AddRange(o.LostDates);
        }
        public override string ToString() =>
            $"{Same} same, {Different} different, {Lost} only in IDS" +
            (LostDates.Count == 0 ? "" : $" [{LostDates.Min():yyyy-MM-dd}..{LostDates.Max():yyyy-MM-dd}]") +
            $", {Filled} only in the rebuild";
    }
}
