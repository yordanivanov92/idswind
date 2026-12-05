using System.Globalization;
using Ids.Core.Model;
using Ids.Core.Providers;
using Ids.Core.Store;

namespace Ids.Bridge.Tests;

public static class Fixtures
{
    public static string Path_(string relative) => Path.Combine(AppContext.BaseDirectory, "fixtures", relative);
    public static byte[] Bytes(string relative) => File.ReadAllBytes(Path_(relative));

    public static readonly CultureInfo EnGb = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>The quote behind tests/fixtures/pricetails/reply-ftse.http (12:30 London on Friday 4 Dec 2026).</summary>
    public static readonly Quote Ftse = new("^FTSE", 11050m, 11100m, 10850m, 10900m,
        new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero), 10939.70m, 0);
}

/// <summary>Quotes on demand; a call can be held open with Gate to test concurrent requests.</summary>
public sealed class FakeQuoteProvider : IPriceProvider
{
    public Func<string, Quote> Quote { get; set; } = s => Fixtures.Ftse with { Symbol = s };
    public Func<string, IReadOnlyList<IntradayBar>> Intraday { get; set; } = _ => [];
    public TaskCompletionSource? Gate { get; set; }
    public int QuoteCalls;
    public int IntradayCalls;

    public async Task<Quote> GetQuoteAsync(string symbol, CancellationToken ct)
    {
        Interlocked.Increment(ref QuoteCalls);
        if (Gate is { } g) await g.Task.WaitAsync(ct);
        return Quote(symbol);
    }

    public Task<IReadOnlyList<IntradayBar>> GetIntraday15mAsync(string symbol, CancellationToken ct)
    {
        Interlocked.Increment(ref IntradayCalls);
        return Task.FromResult(Intraday(symbol));
    }

    public Task<DailyHistory> GetDailyAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct) =>
        throw new NotSupportedException();
}

/// <summary>A price store in a temporary file, deleted on dispose.</summary>
public sealed class TempStore : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ids-bridge-").FullName;
    public PriceStore Store { get; }

    public TempStore() => Store = new PriceStore(Path.Combine(_dir, "prices.db"));

    public void Dispose()
    {
        Store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
