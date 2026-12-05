using System.Globalization;
using Ids.Classic;
using Ids.Classic.Bde;
using Ids.Classic.Db;
using Ids.Classic.Mapping;
using Ids.Classic.Safety;
using Ids.Core.Mapping;
using Ids.Core.Providers;
using Ids.Core.Store;
using Ids.Core.Sync;
using Ids.Core.Universe;

namespace IdsTool;

/// <summary>build-mapping and sync.</summary>
internal static class Commands
{
    /// <summary>--name value options; flags have no value.</summary>
    internal static Dictionary<string, string?> Options(string[] args, params string[] flags)
    {
        var o = new Dictionary<string, string?>();
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) throw new ArgumentException($"unexpected argument '{args[i]}'");
            var name = args[i][2..];
            o[name] = flags.Contains(name) ? null : i + 1 < args.Length ? args[++i] : throw new ArgumentException($"--{name} needs a value");
        }
        return o;
    }

    internal static string DefaultStore => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IDS Price Service", "prices.db");

    internal static YahooProvider Yahoo() => new(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, TimeProvider.System, TimeSpan.FromSeconds(1));

    public static async Task<int> BuildMapping(string[] args)
    {
        var o = Options(args);
        var ids = o.GetValueOrDefault("ids") ?? throw new ArgumentException("--ids <IDS folder> is required");
        var output = o.GetValueOrDefault("out") ?? "config/mapping.csv";
        var log = new ConsoleLogger();
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("IdsPriceService/1.0 (personal use; weekly index constituents)");
        var f100 = WikipediaConstituents.Parse(await http.GetStringAsync(UniverseProvider.Ftse100Url));
        var f250 = WikipediaConstituents.Parse(await http.GetStringAsync(UniverseProvider.Ftse250Url));
        if (f100.Count < UniverseProvider.Min100 || f250.Count < UniverseProvider.Min250)
            throw new InvalidDataException($"Wikipedia lists {f100.Count}/{f250.Count} names");
        var etfs = o.GetValueOrDefault("etfs") is { } etfPath
            ? EtfList.Load(etfPath)
            : EtfList.Defaults.Select(d => new UniverseEntry(d.Symbol, d.Name, "ETF", "ETF")).ToList();
        var universe = UniverseBuilder.Build(f100, f250, etfs, []);
        log.Log(Microsoft.Extensions.Logging.LogLevel.Information, 0, $"Universe: {universe.Count} symbols", null, (s, _) => s);

        using var db = new FileClassicDatabase(ids);
        var entries = await new MappingBuilder(db, Yahoo(), log).BuildAsync(universe, CancellationToken.None);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        MappingFile.Save(output, entries, $"""
            Yahoo symbol -> IDS key ("link") or a new IDS instrument ("new"). Spec 7.3.
            Drafted by `IdsTool build-mapping` on {DateTime.Now:yyyy-MM-dd} from the client's original data and Yahoo Sep-Oct 2003 prices.
            REVIEW every link before the first backfill; notes marked REVIEW need a human decision.
            """);
        Console.WriteLine($"{output}: {entries.Count(e => e.IsLink)} links, {entries.Count(e => !e.IsLink)} new, " +
            $"{entries.Count(e => e.Note.Contains("REVIEW"))} flagged for review");
        return 0;
    }

    /// <summary>An IDS instrument's daily series as the chart reads it (read-only; works while IdsWinV2 is open).</summary>
    public static int Series(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("usage: IdsTool series <IDS folder> <IDS key> [--from yyyy-mm-dd] [--to yyyy-mm-dd]");
        var o = Options(args[2..]);
        DateOnly? from = o.GetValueOrDefault("from") is { } f ? DateOnly.Parse(f, CultureInfo.InvariantCulture) : null;
        DateOnly? to = o.GetValueOrDefault("to") is { } t ? DateOnly.Parse(t, CultureInfo.InvariantCulture) : null;
        using var db = new FileClassicDatabase(args[1]);
        var h = db.GetHistory(args[2]) ?? throw new ArgumentException($"{args[2]} not in History.DB");
        var d = db.GetData(args[2]) ?? throw new ArgumentException($"{args[2]} has no price row");
        Console.WriteLine($"# {h.Market} {h.Title}: started {h.Started:yyyy-MM-dd}, updated {h.Updated:yyyy-MM-dd}, slot {h.Slot}, factor {h.Factor}");
        foreach (var p in Ids.Classic.Prices.ClassicLayout.ReadSeries(d, h).Where(p => (from is null || p.Date >= from) && (to is null || p.Date <= to)))
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{p.Date:yyyy-MM-dd} {p.Low} {p.High}"));
        return 0;
    }

    /// <summary>Day-by-day comparison of an IDS instrument and a Yahoo symbol over the Sep-Oct 2003 overlap (mapping review).</summary>
    public static async Task<int> Overlap(string[] args)
    {
        if (args.Length != 4) throw new ArgumentException("usage: IdsTool overlap <IDS folder> <yahoo symbol> <IDS key>");
        using var db = new FileClassicDatabase(args[1]);
        var h = db.GetHistory(args[3]) ?? throw new ArgumentException($"{args[3]} not in History.DB");
        var old = Ids.Classic.Prices.ClassicLayout.ReadSeries(db.GetData(args[3])!, h).ToDictionary(p => p.Date);
        var y = await Yahoo().GetDailyAsync(args[2], MappingBuilder.OverlapFrom.AddDays(-7), MappingBuilder.OverlapTo.AddDays(7), CancellationToken.None);
        Console.WriteLine($"{args[3]} {h.Title} vs {args[2]} ({y.Currency})");
        Console.WriteLine("date        ids low/high          yahoo low/high        mid ratio");
        foreach (var b in y.Bars)
        {
            old.TryGetValue(b.Date, out var o);
            var ratio = o is null ? "" : ((b.Low + b.High) / (o.Low + o.High)).ToString("0.0000");
            Console.WriteLine($"{b.Date:yyyy-MM-dd}  {o?.Low,9:0.##} {o?.High,9:0.##}   {b.Low,9:0.##} {b.High,9:0.##}   {ratio}");
        }
        return 0;
    }

    public static async Task<int> Sync(string[] args)
    {
        var o = Options(args, "backfill", "allow-open");
        var log = new ConsoleLogger();
        var mapping = MappingFile.Load(o.GetValueOrDefault("mapping") ?? "config/mapping.csv");
        using var store = new PriceStore(o.GetValueOrDefault("store") ?? DefaultStore);
        var etfs = o.GetValueOrDefault("etfs") ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.GetValueOrDefault("store") ?? DefaultStore))!, "etfs.txt");
        var universe = new UniverseProvider(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, store, etfs, TimeProvider.System, log);
        var limit = o.GetValueOrDefault("limit")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        async Task<IReadOnlyList<UniverseEntry>> Universe(CancellationToken ct)
        {
            var all = await universe.GetAsync(ct);
            return limit is null ? all : all.Where(e => limit.Contains(e.Symbol)).ToList();
        }

        // --ids: also write the classic tables (backup first, starting data check, IdsWinV2 closed)
        IClassicSink? classic = null;
        using var classicDb = o.GetValueOrDefault("ids") is { } ids ? OpenClassic(ids) : null;
        if (classicDb is not null)
        {
            var backups = o.GetValueOrDefault("backups")
                ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.GetValueOrDefault("store") ?? DefaultStore))!, "backups");
            (classic, var problems) = ClassicSession.Open(classicDb, classicDb.Root, backups, store, mapping, log);
            if (classic is null)
            {
                Console.Error.WriteLine("The IDS folder is not the original IDS data; nothing was written. Restore Shared and Private.V20 from idswin.zip.");
                foreach (var p in problems) Console.Error.WriteLine("  " + p);
                return 3;
            }
        }
        BdeClassicDatabase? OpenClassic(string ids)
        {
            if (ClassicProgram.IsRunning() && !o.ContainsKey("allow-open"))
                throw new InvalidOperationException("IDS Charting (IdsWinV2.exe) is open: close it first, or pass --allow-open");
            return new BdeClassicDatabase(ids);
        }

        var engine = new SyncEngine(Yahoo(), store, Universe, mapping, classic, TimeProvider.System, log);
        var report = await engine.RunAsync(o.ContainsKey("backfill") ? SyncMode.Backfill : SyncMode.Daily, CancellationToken.None);
        Console.WriteLine($"updated {report.Updated}, added {report.Added}, resynced {report.Resynced}, held {report.Held}, failed {report.Failed}");
        foreach (var e in report.Errors) Console.WriteLine("  " + e);
        return report.Failed == 0 ? 0 : 1;
    }
}
