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
    public List<string> Logged { get; } = new();

    public Site() { using var store = OpenStore(); }   // the host opens an existing store only
    private WebApplication? _app;
    public HttpClient Http { get; } = new();

    public PriceStore OpenStore() => new(StorePath);

    public async Task<HttpClient> StartAsync()
    {
        _app = await IdsWebHost.StartAsync(new WebOptions(StorePath, Port: 0, LiveQuote: LiveQuote, Classic: Ids,
            Log: new ListLogger(Logged)), default);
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
    /// <summary>Every read throws, as a Paradox file locked or half-written during an update can.</summary>
    public bool Broken { get; set; }
    private T Check<T>(T value) => Broken ? throw new IOException("the file is in use") : value;

    /// <summary>An instrument laid out like IDS's tables; <paramref name="updated"/> after 3 Oct 2003 = written by the service.</summary>
    public void Add(string key, DateOnly started, IReadOnlyList<HighLow> series, DateOnly? updated = null)
    {
        var r = ClassicLayout.Build(started, series);
        var h = ClassicRowFactory.NewHistory(key, 1, key, started, r);
        History[key] = updated is { } u ? h with { Updated = u } : h;
        Data[key] = r.Data with { Market = key };
    }

    public ClassicHistoryRow? GetHistory(string market) => Check(History.GetValueOrDefault(market));
    public ClassicDataRow? GetData(string market) => Check(Data.GetValueOrDefault(market));
    public IReadOnlyList<ClassicHistoryRow> AllHistory() => Check(History.Values.ToList());
    public IReadOnlyList<ClassicAnalysisRow> AnalysesFor(string market) => Check(Analyses.Where(a => a.IdsKey == market).ToList());
    public IReadOnlyDictionary<short, string> Folders() => Check(FolderNames);
    public IReadOnlyList<ClassicSymbolRow> AllSymbols() => [];
    public ClassicCategoryRow? GetCategory(string market) => null;
    public IReadOnlySet<string> AllItemListKeys() => new HashSet<string>();
    public IReadOnlyCollection<string> AllDataKeys(string marketCode) => [];
    public IReadOnlyCollection<string> AllCategoryKeys() => [];
    public void UpdatePrices(ClassicHistoryRow history, ClassicDataRow data) => throw new NotSupportedException();
    public bool UpdateAnalysis(ClassicAnalysisRow analysis, byte[] stream) => throw new NotSupportedException();
    public IReadOnlyList<ClassicAnalysisRow> AllAnalyses() => Check(Analyses.ToList());
    public short InsertFolder(string name) => throw new NotSupportedException();
    public int FolderCounter() => 0;
    public int InsertAnalysis(ClassicAnalysisRow row) => throw new NotSupportedException();
    public bool DeleteAnalysis(ClassicAnalysisRow row) => throw new NotSupportedException();
    public void InsertInstrument(ClassicHistoryRow history, ClassicDataRow data, ClassicCategoryRow category,
        string itemListTitle, ClassicSymbolRow symbol) => throw new NotSupportedException();
    public void Dispose() { }
}

public sealed record BarDto(string Date, decimal? Open, decimal High, decimal Low, decimal? Close, long? Volume);
public sealed record InstrumentDto(string Symbol, string Name, string Kind, string Currency, string? IdsKey, string? First, string? Last);

/// <summary>A minimal saved-analysis stream (spike S5 layout): one anchor at <paramref name="price"/> with a 24x1 angle.</summary>
public static class StreamBuilder
{
    public static byte[] OneAnchor(double anchorDay, double price, bool broken = false)
    {
        var b = new List<byte>();
        void U8(int v) => b.Add((byte)v);
        void U16(int v) { U8(v); U8(v >> 8); }
        void I32(int v) => b.AddRange(BitConverter.GetBytes(v));
        void F64(double v) => b.AddRange(BitConverter.GetBytes(v));
        U16(300); U8(1); U16(200); U16(0); F64(37332); F64(25.0); U8(1); F64(price); F64(37428);
        U8(7); b.AddRange("LO,0001"u8.ToArray());
        U16(0xc8); U16(1); U16(8); U16(8);
        U8(0xcc); U8(0); U8(0); U8(broken ? 0 : 3); F64(anchorDay); F64(price);
        U16(0xc8); U16(1); U16(4); U16(4);
        U8(0xca); U8(0); U8(1); U8(1); U8(2); F64(0); U16(0); I32(1); I32(24); U8(3);
        U8(0);
        U8(0);
        return b.ToArray();
    }
}

public sealed record AnalysisDto(int Window, string? Folder, string? Title, string? Description, string? Saved, Ids.Classic.Analyses.AnalysisDrawing? Drawing);

/// <summary>Collects log lines for assertions.</summary>
public sealed class ListLogger(List<string> lines) : Microsoft.Extensions.Logging.ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state,
        Exception? e, Func<TState, Exception?, string> formatter)
    {
        lock (lines) lines.Add(formatter(state, e));
    }
}
