using System.Net;
using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Core.Model;
using Ids.Core.Store;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Ids.Web;

/// <summary>IDS Charts: the page and its API, on 127.0.0.1 only (spec 6.1-6.2). Read-only on the price store and
/// IDS Charting's tables.</summary>
public static class IdsWebHost
{
    public const int MaxInstruments = 50;

    /// <summary>Starts on the first of <paramref name="ports"/> that is free (another Windows user's IDS Charts may
    /// have the one before); an IOException when none is.</summary>
    public static async Task<(WebApplication App, int Port)> StartOnFirstFreeAsync(WebOptions o, IReadOnlyList<int> ports,
        CancellationToken ct)
    {
        IOException? last = null;
        foreach (var port in ports)
        {
            try { return (await StartAsync(o with { Port = port }, ct), port); }
            catch (IOException e) { last = e; }   // Kestrel: "Failed to bind", the address is in use
        }
        throw last ?? new IOException("no port to start IDS Charts on");
    }

    public static async Task<WebApplication> StartAsync(WebOptions o, CancellationToken ct)
    {
        if (!File.Exists(o.StorePath)) throw new FileNotFoundException($"no price store at {o.StorePath}", o.StorePath);
        var log = o.Log ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, o.Port));
        builder.Services.ConfigureHttpJsonOptions(j => j.SerializerOptions.DefaultIgnoreCondition =
            System.Text.Json.Serialization.JsonIgnoreCondition.Never);
        var app = builder.Build();

        // Only this PC's own names: a page on another site that rebinds its DNS to 127.0.0.1 is refused.
        app.Use(async (ctx, next) =>
        {
            var host = ctx.Request.Host.Host;
            if (host is not ("127.0.0.1" or "localhost" or "[::1]"))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            await next();
        });
        // Anything unexpected is logged (Export logs then has it) and answered with 500.
        app.Use(async (ctx, next) =>
        {
            try { await next(); }
            catch (Exception e) when (!ctx.RequestAborted.IsCancellationRequested)
            {
                log.LogError(e, "IDS Charts: {Path} failed", ctx.Request.Path);
                if (!ctx.Response.HasStarted) ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            }
        });

        var store = new StoreAccess(o.StorePath);
        var ids = o.Classic is not null ? new ClassicAccess(o.Classic, log) : o.IdsFolder is { } folder ? new ClassicAccess(folder, log) : null;
        var drawings = new DrawingsStore(o.DrawingsPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.StorePath))!, "drawings.db"));
        app.Lifetime.ApplicationStopped.Register(() => { store.Dispose(); ids?.Dispose(); drawings.Dispose(); });

        var files = new ManifestEmbeddedFileProvider(typeof(IdsWebHost).Assembly, "wwwroot");
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });

        app.MapGet("/api/instance", () => Results.Ok(new { id = o.InstanceId ?? "" }));

        app.MapGet("/api/instruments", (string? q) => store.Use(s =>
        {
            var classic = ids?.Guard(c => { c.AllHistory(); return c; }, null);
            var sources = Groups.FromStore(s);
            return s.GetInstruments()
                .Where(i => string.IsNullOrWhiteSpace(q) || i.Symbol.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)
                    || i.Name.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => i.Kind switch { "Index" => 0, "Stock" => 1, _ => 2 }).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .Take(string.IsNullOrWhiteSpace(q) ? int.MaxValue : MaxInstruments)
                .Select(i => new InstrumentInfo(i.Symbol, i.Name, i.Kind, i.Currency, i.IdsKey,
                    PriceSeries.FirstDate(s, classic, i), s.GetLastDailyDate(i.Symbol), Groups.Of(i, sources)))
                .ToList();
        }));

        // The overview: computed from the last 420 days of every followed instrument's store prices, cached until the
        // price service next writes to the store (new days, corrections, held days, names or the constituent list).
        (long Version, List<SummaryRow> Rows)? summaryCache = null;
        app.MapGet("/api/summary", () => store.Use(s =>
        {
            var version = s.DataVersion();
            if (summaryCache is { } c && c.Version == version) return c.Rows;
            var instruments = s.GetInstruments().Where(i => i.Active).ToList();
            var sources = Groups.FromStore(s);
            var rows = instruments.Select(i =>
            {
                var from = (s.GetLastDailyDate(i.Symbol) ?? DateOnly.FromDateTime(DateTime.UtcNow)).AddDays(-420);
                return Summary.For(i, Groups.Of(i, sources), PriceSeries.Recent(s, i, from));
            }).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            summaryCache = (version, rows);
            return rows;
        }));

        app.MapGet("/api/bars/{symbol}", (string symbol, string? period) =>
        {
            var p = period?.ToLowerInvariant() switch { "week" => Period.Week, "month" => Period.Month, _ => Period.Day };
            return store.Use(s => Find(s, symbol) is not { } i
                ? Results.NotFound()
                : Results.Ok(PriceSeries.Aggregate(ids?.Guard(c => PriceSeries.Daily(s, c, i), null) ?? PriceSeries.Daily(s, null, i), p)));
        });

        app.MapGet("/api/analyses/{symbol}", (string symbol) => store.Use(s =>
        {
            if (Find(s, symbol) is not { } i) return Results.NotFound();
            if (i.IdsKey is not { } key || ids is null) return Results.Ok(Array.Empty<AnalysisItem>());
            return Results.Ok(ids.Guard(classic =>
            {
                var folders = classic.Folders();
                return classic.AnalysesFor(key)
                    .OrderBy(a => a.WindowNo)
                    .Select(a => new AnalysisItem(a.WindowNo, folders.GetValueOrDefault(a.FolderKey), a.Title, a.Description,
                        a.Modified is { } m ? DateOnly.FromDateTime(m) : null, AnalysisStream.Decode(a.Stream)))
                    .ToList();
            }, []) ?? []);
        }));

        app.MapGet("/api/drawings/{symbol}", (string symbol) =>
            store.Use(s => Find(s, symbol)) is null ? Results.NotFound() : Results.Text(drawings.Get(symbol), "application/json"));

        app.MapPut("/api/drawings/{symbol}", async (string symbol, HttpRequest request) =>
        {
            if (store.Use(s => Find(s, symbol)) is null) return Results.NotFound();
            if (request.ContentLength > DrawingsStore.MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var buffer = new byte[DrawingsStore.MaxBytes + 1];   // bytes of UTF-8, whatever the characters
            int read = 0, n;
            while (read < buffer.Length && (n = await request.Body.ReadAsync(buffer.AsMemory(read))) > 0) read += n;
            if (read > DrawingsStore.MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var json = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return Results.BadRequest("a list of drawings is expected");
            }
            catch (System.Text.Json.JsonException) { return Results.BadRequest("not JSON"); }
            drawings.Put(symbol, json);
            return Results.NoContent();
        });

        app.MapGet("/api/today/{symbol}", async (string symbol, CancellationToken token) =>
        {
            if (store.Use(s => Find(s, symbol)) is not { } i) return Results.NotFound();
            if (o.LiveQuote is null) return Results.NoContent();
            Quote? q;
            try { q = await o.LiveQuote(i.Symbol, token); }
            catch (Exception) when (!token.IsCancellationRequested) { return Results.NoContent(); }   // incl. the quote's own timeout
            var today = Ids.Core.Time.LondonCalendar.ToLondonDate(DateTimeOffset.UtcNow);
            if (q is null || Ids.Core.Time.LondonCalendar.ToLondonDate(q.Time) != today) return Results.NoContent();
            return Results.Ok(new TodayBar(today, q.DayOpen, q.DayHigh, q.DayLow, q.Last, q.PreviousClose, q.Volume, q.Time));
        });

        await app.StartAsync(ct);
        return app;
    }

    internal static Instrument? Find(PriceStore s, string symbol) =>
        s.GetInstruments().FirstOrDefault(i => i.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase));

    /// <summary>A saved IDS analysis; <c>Drawing</c> is null when it cannot be decoded (shown as "cannot be shown").</summary>
    public sealed record AnalysisItem(int Window, string? Folder, string? Title, string? Description, DateOnly? Saved, AnalysisDrawing? Drawing);

    /// <summary>Today's bar from the live quote (about 15 minutes delayed).</summary>
    public sealed record TodayBar(DateOnly Date, decimal? Open, decimal High, decimal Low, decimal Close, decimal? PreviousClose, long? Volume, DateTimeOffset Time);

    public sealed record InstrumentInfo(string Symbol, string Name, string Kind, string Currency, string? IdsKey, DateOnly? First, DateOnly? Last, string Group);
}

/// <summary>The price store, one request at a time (one SQLite connection).</summary>
internal sealed class StoreAccess(string path) : IDisposable
{
    private readonly PriceStore _store = new(path);
    private readonly Lock _lock = new();
    public T Use<T>(Func<PriceStore, T> f) { lock (_lock) return f(_store); }
    public void Dispose() => _store.Dispose();
}

/// <summary>
/// IDS Charting's tables, read again when they change: the price service writes History.DB, and the client saves
/// analyses (Analysis.DB) and folders (folders.DB) in IDS Charting. A read that fails (a file locked or half-written
/// during an update) is logged and the caller falls back: the store's prices alone, no analyses.
/// </summary>
internal sealed class ClassicAccess : IDisposable
{
    private readonly IClassicDatabase? _given;
    private readonly string? _folder;
    private readonly ILogger _log;
    private readonly Lock _lock = new();
    private FileClassicDatabase? _db;
    private DateTime _stamp;
    private DateTime _lastWarning;

    public ClassicAccess(IClassicDatabase given, ILogger log) { _given = given; _log = log; }
    public ClassicAccess(string folder, ILogger log) { _folder = folder; _log = log; }

    /// <summary>The newest write time of the tables IDS Charts reads (missing ones count as never).</summary>
    public static DateTime Stamp(string folder) => new[]
    {
        ClassicPaths.Shared(folder, "History.DB"), ClassicPaths.Private(folder, "Analysis.DB"), ClassicPaths.Private(folder, "folders.DB"),
    }.Select(f => File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue).Max();

    public IClassicDatabase? Current()
    {
        if (_given is not null) return _given;
        lock (_lock)
        {
            if (!File.Exists(ClassicPaths.Shared(_folder!, "History.DB"))) return null;
            var stamp = Stamp(_folder!);
            if (_db is null || stamp != _stamp)
            {
                _db = new FileClassicDatabase(_folder!);
                _stamp = stamp;
            }
            return _db;
        }
    }

    /// <summary>f on the current tables; <paramref name="fallback"/> when they cannot be read.</summary>
    public T? Guard<T>(Func<IClassicDatabase, T> f, T? fallback)
    {
        try
        {
            return Current() is { } db ? f(db) : fallback;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            lock (_lock)
            {
                _db = null;   // read again next time
                if (DateTime.UtcNow - _lastWarning > TimeSpan.FromMinutes(1))
                {
                    _log.LogWarning("IDS Charts: IDS Charting's tables could not be read ({Reason}); showing the downloaded prices only", e.Message);
                    _lastWarning = DateTime.UtcNow;
                }
            }
            return fallback;
        }
    }

    public void Dispose() { }
}
