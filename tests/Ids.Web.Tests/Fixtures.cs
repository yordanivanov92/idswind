using System.Net.Http.Json;
using Ids.Classic.Analyses;
using Ids.Classic.Db;
using Ids.Classic.Prices;
using Ids.Core.Model;
using Ids.Core.Store;
using Ids.Core.Time;
using Microsoft.AspNetCore.Builder;

namespace Ids.Web.Tests;

/// <summary>A temporary price store and drawings folder, and a host on a free port.</summary>
public sealed class Site : IAsyncDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("ids-web-").FullName;
    public string StorePath => Path.Combine(Dir, "prices.db");
    public FakeIds Ids { get; } = new();
    public Func<string, CancellationToken, Task<Quote?>>? LiveQuote { get; set; }
    private WebApplication? _app;
    public HttpClient Http { get; } = new();

    public PriceStore OpenStore() => new(StorePath);

    public async Task<HttpClient> StartAsync()
    {
        _app = await IdsWebHost.StartAsync(new WebOptions(StorePath, Port: 0, LiveQuote: LiveQuote, Classic: Ids), default);
        Http.BaseAddress = new Uri(_app.Urls.First());
        return Http;
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        if (_app is not null) await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, true); } catch (IOException) { }
    }

    /// <summary>A weekday series from..to with a low that changes daily and high = low + 10.</summary>
    public static List<DailyBar> Bars(DateOnly from, DateOnly to, decimal scale = 1, long volume = 1000) =>
        LondonCalendar.Weekdays(from, to)
            .Select(d => new DailyBar(d, (100 + d.DayNumber % 7) * scale, (110 + d.DayNumber % 7) * scale,
                (100 + d.DayNumber % 7) * scale, (105 + d.DayNumber % 7) * scale, volume))
            .ToList();
}

/// <summary>Just enough of IDS Charting's tables for the web host: History, prices, analyses, folders.</summary>
public sealed class FakeIds : IClassicDatabase
{
    public Dictionary<string, ClassicHistoryRow> History { get; } = new();
    public Dictionary<string, ClassicDataRow> Data { get; } = new();
    public List<ClassicAnalysisRow> Analyses { get; } = new();
    public Dictionary<short, string> FolderNames { get; } = new();

    /// <summary>An instrument laid out like IDS's tables; <paramref name="updated"/> after 3 Oct 2003 = written by the service.</summary>
    public void Add(string key, DateOnly started, IReadOnlyList<HighLow> series, DateOnly? updated = null)
    {
        var r = ClassicLayout.Build(started, series);
        var h = ClassicRowFactory.NewHistory(key, 1, key, started, r);
        History[key] = updated is { } u ? h with { Updated = u } : h;
        Data[key] = r.Data with { Market = key };
    }

    public ClassicHistoryRow? GetHistory(string market) => History.GetValueOrDefault(market);
    public ClassicDataRow? GetData(string market) => Data.GetValueOrDefault(market);
    public IReadOnlyList<ClassicHistoryRow> AllHistory() => History.Values.ToList();
    public IReadOnlyList<ClassicAnalysisRow> AnalysesFor(string market) => Analyses.Where(a => a.IdsKey == market).ToList();
    public IReadOnlyDictionary<short, string> Folders() => FolderNames;
    public IReadOnlyList<ClassicSymbolRow> AllSymbols() => [];
    public ClassicCategoryRow? GetCategory(string market) => null;
    public IReadOnlySet<string> AllItemListKeys() => new HashSet<string>();
    public IReadOnlyCollection<string> AllDataKeys(string marketCode) => [];
    public IReadOnlyCollection<string> AllCategoryKeys() => [];
    public void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data) => throw new NotSupportedException();
    public bool UpdateAnalysis(ClassicAnalysisRow analysis, byte[] stream) => throw new NotSupportedException();
    public void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol) => throw new NotSupportedException();
    public void Dispose() { }
}

public sealed record BarDto(string Date, decimal? Open, decimal High, decimal Low, decimal? Close, long? Volume);
public sealed record InstrumentDto(string Symbol, string Name, string Kind, string Currency, string? IdsKey, string? First, string? Last);
