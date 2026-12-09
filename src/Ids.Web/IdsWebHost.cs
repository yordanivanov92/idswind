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

    public static async Task<WebApplication> StartAsync(WebOptions o, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, o.Port));
        builder.Services.ConfigureHttpJsonOptions(j => j.SerializerOptions.DefaultIgnoreCondition =
            System.Text.Json.Serialization.JsonIgnoreCondition.Never);
        var app = builder.Build();

        var store = new StoreAccess(o.StorePath);
        var ids = o.Classic is not null ? new ClassicAccess(o.Classic) : o.IdsFolder is { } folder ? new ClassicAccess(folder) : null;
        var drawings = new DrawingsStore(o.DrawingsPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.StorePath))!, "drawings.db"));
        app.Lifetime.ApplicationStopped.Register(() => { store.Dispose(); ids?.Dispose(); drawings.Dispose(); });

        var files = new ManifestEmbeddedFileProvider(typeof(IdsWebHost).Assembly, "wwwroot");
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });

        app.MapGet("/api/instruments", (string? q) => store.Use(s =>
        {
            var classic = ids?.Current();
            return s.GetInstruments()
                .Where(i => string.IsNullOrWhiteSpace(q) || i.Symbol.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)
                    || i.Name.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => i.Kind switch { "Index" => 0, "Stock" => 1, _ => 2 }).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .Take(string.IsNullOrWhiteSpace(q) ? int.MaxValue : MaxInstruments)
                .Select(i => new InstrumentInfo(i.Symbol, i.Name, i.Kind, i.Currency, i.IdsKey,
                    PriceSeries.FirstDate(s, classic, i), s.GetLastDailyDate(i.Symbol)))
                .ToList();
        }));

        app.MapGet("/api/bars/{symbol}", (string symbol, string? period) =>
        {
            var p = period?.ToLowerInvariant() switch { "week" => Period.Week, "month" => Period.Month, _ => Period.Day };
            return store.Use(s => Find(s, symbol) is not { } i
                ? Results.NotFound()
                : Results.Ok(PriceSeries.Aggregate(PriceSeries.Daily(s, ids?.Current(), i), p)));
        });

        app.MapGet("/api/analyses/{symbol}", (string symbol) => store.Use(s =>
        {
            if (Find(s, symbol) is not { } i) return Results.NotFound();
            if (i.IdsKey is not { } key || ids?.Current() is not { } classic) return Results.Ok(Array.Empty<AnalysisItem>());
            var folders = classic.Folders();
            return Results.Ok(classic.AnalysesFor(key)
                .OrderBy(a => a.WindowNo)
                .Select(a => new AnalysisItem(a.WindowNo, folders.GetValueOrDefault(a.FolderKey), a.Title, a.Description,
                    a.Modified is { } m ? DateOnly.FromDateTime(m) : null, AnalysisStream.Decode(a.Stream)))
                .ToList());
        }));

        app.MapGet("/api/drawings/{symbol}", (string symbol) =>
            store.Use(s => Find(s, symbol)) is null ? Results.NotFound() : Results.Text(drawings.Get(symbol), "application/json"));

        app.MapPut("/api/drawings/{symbol}", async (string symbol, HttpRequest request) =>
        {
            if (store.Use(s => Find(s, symbol)) is null) return Results.NotFound();
            if (request.ContentLength > DrawingsStore.MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            using var reader = new StreamReader(request.Body, System.Text.Encoding.UTF8);
            var buffer = new char[DrawingsStore.MaxBytes + 1];
            int read = 0, n;
            while (read < buffer.Length && (n = await reader.ReadAsync(buffer.AsMemory(read))) > 0) read += n;
            if (read > DrawingsStore.MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var json = new string(buffer, 0, read);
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
            catch (Exception e) when (e is not OperationCanceledException) { return Results.NoContent(); }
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

    public sealed record InstrumentInfo(string Symbol, string Name, string Kind, string Currency, string? IdsKey, DateOnly? First, DateOnly? Last);
}

/// <summary>The price store, one request at a time (one SQLite connection).</summary>
internal sealed class StoreAccess(string path) : IDisposable
{
    private readonly PriceStore _store = new(path);
    private readonly Lock _lock = new();
    public T Use<T>(Func<PriceStore, T> f) { lock (_lock) return f(_store); }
    public void Dispose() => _store.Dispose();
}

/// <summary>IDS Charting's tables, read again when the price service has written to them (History.DB changed).</summary>
internal sealed class ClassicAccess : IDisposable
{
    private readonly IClassicDatabase? _given;
    private readonly string? _folder;
    private readonly Lock _lock = new();
    private FileClassicDatabase? _db;
    private DateTime _stamp;

    public ClassicAccess(IClassicDatabase given) => _given = given;
    public ClassicAccess(string folder) => _folder = folder;

    public IClassicDatabase? Current()
    {
        if (_given is not null) return _given;
        lock (_lock)
        {
            var history = ClassicPaths.Shared(_folder!, "History.DB");
            if (!File.Exists(history)) return null;
            var stamp = File.GetLastWriteTimeUtc(history);
            if (_db is null || stamp != _stamp)
            {
                _db = new FileClassicDatabase(_folder!);
                _stamp = stamp;
            }
            return _db;
        }
    }

    public void Dispose() { }
}
